using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace DeskPet
{
    public enum MultiBackgroundSaveResult
    {
        Ok = 0,
        InvalidKey,
        SourceMissing,
        DecodeFailed,
        SaveFailed
    }

    public enum MultiBackgroundLoadStatus
    {
        Ok = 0,
        NoEntry,
        FileMissing,
        DecodeFailed
    }

    [Serializable]
    internal sealed class MultiBackgroundEntry
    {
        public string theaterId = string.Empty;
        public string file = string.Empty;
        public long updatedAt;
    }

    [Serializable]
    internal sealed class MultiBackgroundMetadataFile
    {
        public int version = 1;
        public List<MultiBackgroundEntry> entries = new List<MultiBackgroundEntry>();
    }

    /// <summary>
    /// D-2 V2 剧场自定义背景独立存储：chat/multi-backgrounds/*.jpg + backgrounds.json。
    /// 每个剧场独立文件（复制/导入/迁移都会生成新的独立文件，删除某剧场不影响其它剧场）；
    /// 压缩到最长边 ≤1280 的 JPEG(0.82)；原子写 + .bak/损坏回退；不写本地路径进导出 JSON。
    /// </summary>
    public static class MultiBackgroundStore
    {
        public const int MaxDimension = 1280;
        public const int JpegQuality = 82;
        public const int MaxSourceBytes = 25 * 1024 * 1024;
        public const int MaxImportBase64Chars = 3 * 1024 * 1024;
        public const int MaxImageDimension = 8192;
        public const long MaxImagePixels = 40000000L;
        private const string MetadataFileName = "backgrounds.json";

        public const string PresetDefault = "default";
        public const string PresetNight = "night";
        public const string PresetDay = "day";
        public const string PresetCustom = "custom";

        private static string _rootOverride;
#if UNITY_EDITOR
        public static Func<string, bool> TestFailStep;

        public static void ResetTestHooks()
        {
            TestFailStep = null;
        }

        private static void MaybeFailStep(string step)
        {
            var hook = TestFailStep;
            if (hook != null && hook(step))
            {
                throw new IOException("MultiBackgroundStore 注入失败: " + step);
            }
        }
#else
        private static void MaybeFailStep(string step)
        {
        }
#endif

        public static string DataDir
        {
            get
            {
                var root = string.IsNullOrEmpty(_rootOverride) ? ChatConfigStore.DataRoot : _rootOverride;
                return Path.Combine(root, "multi-backgrounds");
            }
        }

        public static string MetadataPath
        {
            get { return Path.Combine(DataDir, MetadataFileName); }
        }

        public static void SetDataRootForTest(string root)
        {
            _rootOverride = root;
        }

        public static void ResetDataRootForTest()
        {
            _rootOverride = null;
        }

        public static bool IsBasePreset(string value)
        {
            return string.Equals(value, PresetDefault, StringComparison.Ordinal)
                || string.Equals(value, PresetNight, StringComparison.Ordinal)
                || string.Equals(value, PresetDay, StringComparison.Ordinal);
        }

        public static string NormalizeBasePreset(string value)
        {
            if (string.Equals(value, "warm", StringComparison.Ordinal)) return PresetDay;
            return IsBasePreset(value) ? value : PresetDefault;
        }

        public static string NormalizeActivePreset(string value)
        {
            if (string.Equals(value, PresetCustom, StringComparison.Ordinal)) return PresetCustom;
            return NormalizeBasePreset(value);
        }

        public static bool HasCustom(string theaterId)
        {
            var entry = FindEntry(LoadMetadata(), theaterId ?? string.Empty);
            var path = entry != null ? ResolveEntryPath(entry) : null;
            return path != null && File.Exists(path);
        }

        public static string GetImagePath(string theaterId)
        {
            var entry = FindEntry(LoadMetadata(), theaterId ?? string.Empty);
            return entry != null ? ResolveEntryPath(entry) ?? string.Empty : string.Empty;
        }

        public static bool TryReadCustomBytes(string theaterId, out byte[] bytes)
        {
            bytes = null;
            var path = GetImagePath(theaterId);
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
            try
            {
                var info = new FileInfo(path);
                if (info.Length <= 0 || info.Length > MaxSourceBytes) return false;
                bytes = File.ReadAllBytes(path);
                return bytes != null && bytes.Length > 0;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static MultiBackgroundSaveResult SaveFromFile(string theaterId, string sourcePath)
        {
            var id = (theaterId ?? string.Empty).Trim();
            if (id.Length == 0) return MultiBackgroundSaveResult.InvalidKey;
            if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath))
            {
                return MultiBackgroundSaveResult.SourceMissing;
            }

            byte[] sourceBytes;
            try
            {
                var info = new FileInfo(sourcePath);
                if (info.Length <= 0 || info.Length > MaxSourceBytes)
                {
                    return MultiBackgroundSaveResult.DecodeFailed;
                }

                sourceBytes = File.ReadAllBytes(sourcePath);
            }
            catch (Exception)
            {
                return MultiBackgroundSaveResult.SourceMissing;
            }

            return SaveFromSourceBytes(id, sourceBytes);
        }

        public static MultiBackgroundSaveResult SaveFromSourceBytes(string theaterId, byte[] sourceBytes)
        {
            var id = (theaterId ?? string.Empty).Trim();
            if (id.Length == 0) return MultiBackgroundSaveResult.InvalidKey;
            byte[] jpeg;
            string error;
            if (sourceBytes == null || sourceBytes.Length <= 0 || sourceBytes.Length > MaxSourceBytes
                || !ValidateAndCompress(sourceBytes, out jpeg, out error))
            {
                return MultiBackgroundSaveResult.DecodeFailed;
            }

            return SaveJpegBytes(id, jpeg);
        }

        public static MultiBackgroundSaveResult SaveJpegBytes(string theaterId, byte[] jpeg)
        {
            var id = (theaterId ?? string.Empty).Trim();
            if (id.Length == 0) return MultiBackgroundSaveResult.InvalidKey;
            if (jpeg == null || jpeg.Length <= 0) return MultiBackgroundSaveResult.DecodeFailed;

            var metadata = LoadMetadata();
            var oldEntry = FindEntry(metadata, id);
            var oldPath = oldEntry != null ? ResolveEntryPath(oldEntry) : null;
            var fileName = "bg_" + ChatConfigStore.ModelKey(id) + "_" + DateTime.UtcNow.Ticks.ToString() + ".jpg";
            var finalPath = Path.Combine(DataDir, fileName);
            try
            {
                if (!WriteBytesAtomic(finalPath, jpeg))
                {
                    return MultiBackgroundSaveResult.SaveFailed;
                }

                metadata.version = 1;
                if (metadata.entries == null) metadata.entries = new List<MultiBackgroundEntry>();
                metadata.entries.RemoveAll(e => e != null
                    && string.Equals(e.theaterId ?? string.Empty, id, StringComparison.Ordinal));
                metadata.entries.Add(new MultiBackgroundEntry
                {
                    theaterId = id,
                    file = fileName,
                    updatedAt = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds
                });
                if (!WriteMetadata(metadata))
                {
                    DeleteFileSet(finalPath);
                    return MultiBackgroundSaveResult.SaveFailed;
                }

                if (!string.IsNullOrEmpty(oldPath)
                    && !string.Equals(oldPath, Path.GetFullPath(finalPath), StringComparison.OrdinalIgnoreCase))
                {
                    DeleteFileSet(oldPath);
                }

                return MultiBackgroundSaveResult.Ok;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[MultiBackgroundStore] 保存背景失败：" + e.GetType().Name + ": " + e.Message);
                DeleteFileSet(finalPath);
                return MultiBackgroundSaveResult.SaveFailed;
            }
        }

        public static bool Delete(string theaterId)
        {
            var id = (theaterId ?? string.Empty).Trim();
            if (id.Length == 0) return true;
            var metadata = LoadMetadata();
            var removed = new List<string>();
            for (var i = metadata.entries.Count - 1; i >= 0; i--)
            {
                var entry = metadata.entries[i];
                if (entry != null && string.Equals(entry.theaterId ?? string.Empty, id, StringComparison.Ordinal))
                {
                    var path = ResolveEntryPath(entry);
                    if (!string.IsNullOrEmpty(path)) removed.Add(path);
                    metadata.entries.RemoveAt(i);
                }
            }

            if (!WriteMetadata(metadata)) return false;
            for (var i = 0; i < removed.Count; i++) DeleteFileSet(removed[i]);
            return true;
        }

        public static MultiBackgroundSaveResult CopyCustom(string fromTheaterId, string toTheaterId)
        {
            var from = (fromTheaterId ?? string.Empty).Trim();
            var to = (toTheaterId ?? string.Empty).Trim();
            if (from.Length == 0 || to.Length == 0 || string.Equals(from, to, StringComparison.Ordinal))
            {
                return MultiBackgroundSaveResult.InvalidKey;
            }

            byte[] source;
            if (!TryReadCustomBytes(from, out source))
            {
                return MultiBackgroundSaveResult.SourceMissing;
            }

            return SaveFromSourceBytes(to, source);
        }

        public static bool TryLoadTexture(string theaterId, out Texture2D texture,
            out MultiBackgroundLoadStatus status)
        {
            texture = null;
            var entry = FindEntry(LoadMetadata(), theaterId ?? string.Empty);
            if (entry == null)
            {
                status = MultiBackgroundLoadStatus.NoEntry;
                return false;
            }

            var path = ResolveEntryPath(entry);
            if (string.IsNullOrEmpty(path))
            {
                status = MultiBackgroundLoadStatus.NoEntry;
                return false;
            }

            if (TryReadTextureFile(path, out texture))
            {
                status = MultiBackgroundLoadStatus.Ok;
                return true;
            }

            var backup = path + ".bak";
            if (File.Exists(backup) && TryReadTextureFile(backup, out texture))
            {
                try
                {
                    var bytes = File.ReadAllBytes(backup);
                    if (WriteBytesAtomic(path, bytes, false)) WriteBytesAtomic(path + ".bak", bytes, false);
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[MultiBackgroundStore] 修复背景主文件失败：" + e.Message);
                }

                status = MultiBackgroundLoadStatus.Ok;
                return true;
            }

            status = File.Exists(path) ? MultiBackgroundLoadStatus.DecodeFailed
                : MultiBackgroundLoadStatus.FileMissing;
            return false;
        }

        private static bool TryReadTextureFile(string path, out Texture2D texture)
        {
            texture = null;
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
            try
            {
                var info = new FileInfo(path);
                if (info.Length <= 0 || info.Length > MaxSourceBytes) return false;
                var bytes = File.ReadAllBytes(path);
                int width;
                int height;
                if (TryReadImageDimensions(bytes, out width, out height)
                    && !DimensionsAllowed(width, height))
                {
                    return false;
                }

                var loaded = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!loaded.LoadImage(bytes, false) || loaded.width <= 0 || loaded.height <= 0)
                {
                    DestroyObject(loaded);
                    return false;
                }

                if (!DimensionsAllowed(loaded.width, loaded.height))
                {
                    DestroyObject(loaded);
                    return false;
                }

                loaded.wrapMode = TextureWrapMode.Clamp;
                loaded.filterMode = FilterMode.Bilinear;
                loaded.name = "MultiBackground";
                texture = loaded;
                return true;
            }
            catch (Exception)
            {
                if (texture != null)
                {
                    DestroyObject(texture);
                    texture = null;
                }

                return false;
            }
        }

        public static bool ValidateAndCompress(byte[] bytes, out byte[] jpeg, out string error)
        {
            jpeg = null;
            error = string.Empty;
            if (bytes == null || bytes.Length <= 0)
            {
                error = "图片为空";
                return false;
            }

            if (bytes.Length > MaxSourceBytes)
            {
                error = "图片过大";
                return false;
            }

            int width;
            int height;
            if (TryReadImageDimensions(bytes, out width, out height) && !DimensionsAllowed(width, height))
            {
                error = "图片尺寸过大";
                return false;
            }

            Texture2D source = null;
            Texture2D output = null;
            try
            {
                source = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!source.LoadImage(bytes, false))
                {
                    error = "图片解码失败";
                    return false;
                }

                var sourceWidth = source.width;
                var sourceHeight = source.height;
                if (sourceWidth <= 0 || sourceHeight <= 0)
                {
                    error = "图片尺寸非法";
                    return false;
                }

                if (!DimensionsAllowed(sourceWidth, sourceHeight))
                {
                    error = "图片尺寸过大";
                    return false;
                }

                var scale = Mathf.Min(1f, MaxDimension / (float)Mathf.Max(sourceWidth, sourceHeight));
                var outWidth = Mathf.Max(1, Mathf.RoundToInt(sourceWidth * scale));
                var outHeight = Mathf.Max(1, Mathf.RoundToInt(sourceHeight * scale));
                output = new Texture2D(outWidth, outHeight, TextureFormat.RGBA32, false);
                if (outWidth == sourceWidth && outHeight == sourceHeight)
                {
                    output.SetPixels32(source.GetPixels32());
                }
                else
                {
                    var pixels = new Color32[outWidth * outHeight];
                    for (var y = 0; y < outHeight; y++)
                    {
                        var v = outHeight > 1 ? y / (float)(outHeight - 1) : 0f;
                        for (var x = 0; x < outWidth; x++)
                        {
                            var u = outWidth > 1 ? x / (float)(outWidth - 1) : 0f;
                            pixels[(y * outWidth) + x] = source.GetPixelBilinear(u, v);
                        }
                    }

                    output.SetPixels32(pixels);
                }

                output.Apply(false, false);
                jpeg = output.EncodeToJPG(JpegQuality);
                if (jpeg == null || jpeg.Length <= 0)
                {
                    error = "图片编码失败";
                    return false;
                }

                return true;
            }
            catch (Exception e)
            {
                error = "图片解码失败：" + e.Message;
                return false;
            }
            finally
            {
                if (source != null) DestroyObject(source);
                if (output != null) DestroyObject(output);
            }
        }

        public static bool DecodeExportBase64(string base64, out byte[] jpeg, out string error)
        {
            jpeg = null;
            error = string.Empty;
            var text = (base64 ?? string.Empty).Trim();
            if (text.Length == 0)
            {
                return true;
            }

            if (text.Length > MaxImportBase64Chars)
            {
                error = "背景图片过大";
                return false;
            }

            byte[] raw;
            try
            {
                raw = Convert.FromBase64String(text);
            }
            catch (Exception)
            {
                error = "背景图片 base64 损坏";
                return false;
            }

            if (raw == null || raw.Length <= 0)
            {
                error = "背景图片为空";
                return false;
            }

            byte[] compressed;
            if (!ValidateAndCompress(raw, out compressed, out error))
            {
                return false;
            }

            jpeg = compressed;
            return true;
        }

        private static bool DimensionsAllowed(int width, int height)
        {
            if (width <= 0 || height <= 0) return false;
            if (width > MaxImageDimension || height > MaxImageDimension) return false;
            return (long)width * height <= MaxImagePixels;
        }

        /// <summary>避免解码炸弹：在 Texture2D.LoadImage 前从 PNG/JPEG 头读取尺寸并限制上限。</summary>
        public static bool TryReadImageDimensions(byte[] data, out int width, out int height)
        {
            width = 0;
            height = 0;
            if (data == null || data.Length < 16) return false;
            if (data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47
                && data[4] == 0x0D && data[5] == 0x0A && data[6] == 0x1A && data[7] == 0x0A)
            {
                if (data.Length < 24) return false;
                width = (data[16] << 24) | (data[17] << 16) | (data[18] << 8) | data[19];
                height = (data[20] << 24) | (data[21] << 16) | (data[22] << 8) | data[23];
                return width > 0 && height > 0;
            }

            if (data[0] == 0xFF && data[1] == 0xD8)
            {
                var offset = 2;
                while (offset + 9 < data.Length)
                {
                    if (data[offset] != 0xFF)
                    {
                        offset++;
                        continue;
                    }

                    while (offset < data.Length && data[offset] == 0xFF) offset++;
                    if (offset >= data.Length) break;
                    var marker = data[offset];
                    offset++;
                    if (marker == 0xD8 || marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7))
                    {
                        continue;
                    }

                    if (marker == 0xD9 || marker == 0xDA) break;
                    if (offset + 1 >= data.Length) break;
                    var length = (data[offset] << 8) | data[offset + 1];
                    if (length < 2 || offset + length > data.Length) break;
                    var isSof = marker == 0xC0 || marker == 0xC1 || marker == 0xC2 || marker == 0xC3
                        || marker == 0xC5 || marker == 0xC6 || marker == 0xC7 || marker == 0xC9
                        || marker == 0xCA || marker == 0xCB || marker == 0xCD || marker == 0xCE || marker == 0xCF;
                    if (isSof && length >= 7)
                    {
                        height = (data[offset + 3] << 8) | data[offset + 4];
                        width = (data[offset + 5] << 8) | data[offset + 6];
                        return width > 0 && height > 0;
                    }

                    offset += length;
                }
            }

            return false;
        }

        private static MultiBackgroundEntry FindEntry(MultiBackgroundMetadataFile metadata, string theaterId)
        {
            if (metadata == null || metadata.entries == null) return null;
            for (var i = 0; i < metadata.entries.Count; i++)
            {
                var entry = metadata.entries[i];
                if (entry != null && IsSafeFileName(entry.file)
                    && string.Equals(entry.theaterId ?? string.Empty, theaterId ?? string.Empty,
                        StringComparison.Ordinal))
                {
                    return entry;
                }
            }

            return null;
        }

        private static bool IsSafeFileName(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return false;
            if (fileName == "." || fileName == "..") return false;
            if (fileName.IndexOf('/') >= 0 || fileName.IndexOf('\\') >= 0) return false;
            return fileName.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
        }

        private static string ResolveEntryPath(MultiBackgroundEntry entry)
        {
            if (entry == null || !IsSafeFileName(entry.file)) return null;
            try
            {
                var dir = Path.GetFullPath(DataDir);
                var full = Path.GetFullPath(Path.Combine(dir, entry.file));
                var prefix = dir.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
                    ? dir : dir + Path.DirectorySeparatorChar;
                if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    && !full.StartsWith(prefix, StringComparison.Ordinal))
                {
                    return null;
                }

                return full;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static MultiBackgroundMetadataFile LoadMetadata()
        {
            var metadata = TryReadMetadata(MetadataPath);
            if (metadata != null) return metadata;
            var backup = MetadataPath + ".bak";
            metadata = TryReadMetadata(backup);
            if (metadata != null)
            {
                try
                {
                    var bytes = File.ReadAllBytes(backup);
                    if (WriteBytesAtomic(MetadataPath, bytes, false))
                    {
                        WriteBytesAtomic(MetadataPath + ".bak", bytes, false);
                    }
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[MultiBackgroundStore] 修复背景元数据失败：" + e.Message);
                }

                return metadata;
            }

            return new MultiBackgroundMetadataFile();
        }

        private static MultiBackgroundMetadataFile TryReadMetadata(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                var json = File.ReadAllText(path, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(json)) return null;
                var metadata = JsonUtility.FromJson<MultiBackgroundMetadataFile>(json);
                if (metadata == null) return null;
                if (metadata.entries == null)
                {
                    metadata.entries = new List<MultiBackgroundEntry>();
                }
                else
                {
                    for (var i = metadata.entries.Count - 1; i >= 0; i--)
                    {
                        var entry = metadata.entries[i];
                        if (entry == null || entry.theaterId == null || !IsSafeFileName(entry.file))
                        {
                            metadata.entries.RemoveAt(i);
                        }
                    }
                }

                return metadata;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static bool WriteMetadata(MultiBackgroundMetadataFile metadata)
        {
            if (metadata == null || metadata.entries == null || metadata.entries.Count == 0)
            {
                TryDelete(MetadataPath);
                TryDelete(MetadataPath + ".tmp");
                TryDelete(MetadataPath + ".old");
                TryDelete(MetadataPath + ".bak");
                return true;
            }

            try
            {
                var json = JsonUtility.ToJson(metadata, true);
                var bytes = new UTF8Encoding(false).GetBytes(json);
                if (!WriteBytesAtomic(MetadataPath, bytes)) return false;
                WriteBytesAtomic(MetadataPath + ".bak", bytes, false);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[MultiBackgroundStore] 写背景元数据失败：" + e.Message);
                return false;
            }
        }

        private static bool WriteBytesAtomic(string path, byte[] bytes)
        {
            return WriteBytesAtomic(path, bytes, true);
        }

        private static bool WriteBytesAtomic(string path, byte[] bytes, bool mirrorBak)
        {
            if (string.IsNullOrEmpty(path) || bytes == null) return false;
            var tmp = path + ".tmp";
            var old = path + ".old";
            try
            {
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                MaybeFailStep("writeTmp");
                using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }

                if (!File.Exists(path))
                {
                    MaybeFailStep("moveFirst");
                    File.Move(tmp, path);
                }
                else
                {
                    TryDelete(old);
                    var replaced = false;
                    try
                    {
                        MaybeFailStep("replace");
                        File.Replace(tmp, path, old, true);
                        replaced = true;
                    }
                    catch (Exception)
                    {
                        // 部分文件系统不支持 File.Replace：回退为同目录改名
                    }

                    if (!replaced)
                    {
                        try
                        {
                            MaybeFailStep("moveBak");
                            File.Move(path, old);
                            MaybeFailStep("moveMain");
                            File.Move(tmp, path);
                        }
                        catch (Exception e)
                        {
                            if (!File.Exists(path) && File.Exists(old))
                            {
                                try { File.Move(old, path); }
                                catch (Exception rollbackException)
                                {
                                    Debug.LogWarning("[MultiBackgroundStore] 回滚背景文件失败："
                                        + rollbackException.Message);
                                }
                            }

                            TryDelete(tmp);
                            Debug.LogWarning("[MultiBackgroundStore] 原子写背景失败：" + e.Message);
                            return false;
                        }
                    }

                    TryDelete(old);
                }

                if (mirrorBak) WriteBytesAtomic(path + ".bak", bytes, false);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[MultiBackgroundStore] 写背景文件失败：" + e.Message);
                TryDelete(tmp);
                return false;
            }
        }

        private static void DeleteFileSet(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            TryDelete(path);
            TryDelete(path + ".bak");
            TryDelete(path + ".tmp");
            TryDelete(path + ".old");
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path)) File.Delete(path);
            }
            catch (Exception)
            {
                // 清理失败不阻断背景保存/清除主流程
            }
        }

        private static void DestroyObject(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
            else UnityEngine.Object.DestroyImmediate(obj);
        }
    }
}
