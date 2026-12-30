using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace DeskPet
{
    public enum ChatBackgroundSaveResult
    {
        Ok = 0,
        SourceMissing,
        DecodeFailed,
        SaveFailed
    }

    public enum ChatBackgroundLoadStatus
    {
        Ok = 0,
        NoEntry,
        FileMissing,
        DecodeFailed
    }

    [Serializable]
    public sealed class ChatBackgroundEntry
    {
        public string modelId = string.Empty;
        public string file = string.Empty;
        public long updatedAt;
    }

    [Serializable]
    internal sealed class ChatBackgroundMetadataFile
    {
        public int version = 1;
        public List<ChatBackgroundEntry> entries = new List<ChatBackgroundEntry>();
    }

    /// <summary>
    /// 单聊自定义背景独立存储：persistentDataPath/chat/backgrounds/*.jpg + backgrounds.json。
    /// 按 modelId 存；压缩到最长边 ≤1280 的 JPEG(0.82)；原子写 + .bak/宽容读；不动 settings/Preferences。
    /// </summary>
    public static class ChatBackgroundStore
    {
        public const int MaxDimension = 1280;
        public const int JpegQuality = 82;
        private const int MaxSourceBytes = 25 * 1024 * 1024;
        private const string MetadataFileName = "backgrounds.json";

        public const string PresetDefault = "default";
        public const string PresetDark = "dark";
        public const string PresetDay = "day";
        public const string PresetGradient = "gradient";
        public const string PresetBlack = "black";
        public const string PresetCustom = "custom";
        private const string LegacyWarmPreset = "warm";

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
                throw new IOException("ChatBackgroundStore 注入失败: " + step);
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
                return Path.Combine(root, "backgrounds");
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
                || string.Equals(value, PresetDark, StringComparison.Ordinal)
                || string.Equals(value, PresetDay, StringComparison.Ordinal)
                || string.Equals(value, PresetGradient, StringComparison.Ordinal)
                || string.Equals(value, PresetBlack, StringComparison.Ordinal);
        }

        public static string NormalizeBasePreset(string value)
        {
            if (string.Equals(value, LegacyWarmPreset, StringComparison.Ordinal))
            {
                return PresetDay;
            }

            return IsBasePreset(value) ? value : PresetDefault;
        }

        public static string NormalizeActivePreset(string value)
        {
            if (string.Equals(value, PresetCustom, StringComparison.Ordinal))
            {
                return PresetCustom;
            }

            return NormalizeBasePreset(value);
        }

        public static bool HasCustom(string modelId)
        {
            var entry = FindEntry(LoadMetadata(), modelId ?? string.Empty);
            var path = entry != null ? ResolveEntryPath(entry) : null;
            return path != null && File.Exists(path);
        }

        public static string GetImagePath(string modelId)
        {
            var entry = FindEntry(LoadMetadata(), modelId ?? string.Empty);
            return entry != null ? ResolveEntryPath(entry) ?? string.Empty : string.Empty;
        }

        public static ChatBackgroundSaveResult SaveFromFile(string modelId, string sourcePath)
        {
            var id = modelId ?? string.Empty;
            if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath))
            {
                return ChatBackgroundSaveResult.SourceMissing;
            }

            byte[] sourceBytes;
            try
            {
                var info = new FileInfo(sourcePath);
                if (info.Length <= 0 || info.Length > MaxSourceBytes)
                {
                    return ChatBackgroundSaveResult.DecodeFailed;
                }

                sourceBytes = File.ReadAllBytes(sourcePath);
            }
            catch (Exception)
            {
                return ChatBackgroundSaveResult.SourceMissing;
            }

            byte[] jpeg;
            if (!TryProcessImage(sourceBytes, out jpeg))
            {
                return ChatBackgroundSaveResult.DecodeFailed;
            }

            var metadata = LoadMetadata();
            var oldEntry = FindEntry(metadata, id);
            var oldPath = oldEntry != null ? ResolveEntryPath(oldEntry) : null;
            var fileName = "bg_" + ChatConfigStore.ModelKey(id) + "_"
                + DateTime.UtcNow.Ticks.ToString() + ".jpg";
            var finalPath = Path.Combine(DataDir, fileName);
            try
            {
                if (!WriteBytesAtomic(finalPath, jpeg))
                {
                    return ChatBackgroundSaveResult.SaveFailed;
                }

                metadata.version = 1;
                if (metadata.entries == null)
                {
                    metadata.entries = new List<ChatBackgroundEntry>();
                }

                metadata.entries.RemoveAll(e => e != null
                    && string.Equals(e.modelId ?? string.Empty, id, StringComparison.Ordinal));
                metadata.entries.Add(new ChatBackgroundEntry
                {
                    modelId = id,
                    file = fileName,
                    updatedAt = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds
                });
                if (!WriteMetadata(metadata))
                {
                    DeleteFileSet(finalPath);
                    return ChatBackgroundSaveResult.SaveFailed;
                }

                if (!string.IsNullOrEmpty(oldPath)
                    && !string.Equals(oldPath, Path.GetFullPath(finalPath), StringComparison.OrdinalIgnoreCase))
                {
                    DeleteFileSet(oldPath);
                }

                return ChatBackgroundSaveResult.Ok;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChatBackgroundStore] 保存背景失败：" + e.GetType().Name + ": " + e.Message);
                DeleteFileSet(finalPath);
                return ChatBackgroundSaveResult.SaveFailed;
            }
        }

        public static bool Clear(string modelId)
        {
            var id = modelId ?? string.Empty;
            var metadata = LoadMetadata();
            var removed = new List<string>();
            for (var i = metadata.entries.Count - 1; i >= 0; i--)
            {
                var entry = metadata.entries[i];
                if (entry != null && string.Equals(entry.modelId ?? string.Empty, id, StringComparison.Ordinal))
                {
                    var path = ResolveEntryPath(entry);
                    if (!string.IsNullOrEmpty(path))
                    {
                        removed.Add(path);
                    }

                    metadata.entries.RemoveAt(i);
                }
            }

            if (!WriteMetadata(metadata))
            {
                return false;
            }

            for (var i = 0; i < removed.Count; i++)
            {
                DeleteFileSet(removed[i]);
            }

            return true;
        }

        public static bool TryLoadTexture(string modelId, out Texture2D texture,
            out ChatBackgroundLoadStatus status)
        {
            texture = null;
            var entry = FindEntry(LoadMetadata(), modelId ?? string.Empty);
            if (entry == null)
            {
                status = ChatBackgroundLoadStatus.NoEntry;
                return false;
            }

            var path = ResolveEntryPath(entry);
            if (string.IsNullOrEmpty(path))
            {
                status = ChatBackgroundLoadStatus.NoEntry;
                return false;
            }

            if (TryReadTextureFile(path, out texture))
            {
                status = ChatBackgroundLoadStatus.Ok;
                return true;
            }

            var backup = path + ".bak";
            if (File.Exists(backup))
            {
                if (TryReadTextureFile(backup, out texture))
                {
                    try
                    {
                        WriteBytesAtomic(path, File.ReadAllBytes(backup));
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning("[ChatBackgroundStore] 修复背景主文件失败：" + e.Message);
                    }

                    status = ChatBackgroundLoadStatus.Ok;
                    return true;
                }
            }

            status = File.Exists(path) ? ChatBackgroundLoadStatus.DecodeFailed
                : ChatBackgroundLoadStatus.FileMissing;
            return false;
        }

        private static bool TryReadTextureFile(string path, out Texture2D texture)
        {
            texture = null;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return false;
            }

            try
            {
                var info = new FileInfo(path);
                if (info.Length <= 0 || info.Length > MaxSourceBytes)
                {
                    return false;
                }

                var bytes = File.ReadAllBytes(path);
                var loaded = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!loaded.LoadImage(bytes, false))
                {
                    DestroyObject(loaded);
                    return false;
                }

                if (loaded.width <= 0 || loaded.height <= 0)
                {
                    DestroyObject(loaded);
                    return false;
                }

                loaded.wrapMode = TextureWrapMode.Clamp;
                loaded.filterMode = FilterMode.Bilinear;
                loaded.name = "ChatBackground";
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

        private static ChatBackgroundEntry FindEntry(ChatBackgroundMetadataFile metadata, string modelId)
        {
            if (metadata == null || metadata.entries == null)
            {
                return null;
            }

            for (var i = 0; i < metadata.entries.Count; i++)
            {
                var entry = metadata.entries[i];
                if (entry != null && IsSafeFileName(entry.file)
                    && string.Equals(entry.modelId ?? string.Empty, modelId ?? string.Empty,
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

        private static string ResolveEntryPath(ChatBackgroundEntry entry)
        {
            if (entry == null || !IsSafeFileName(entry.file))
            {
                return null;
            }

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

        private static ChatBackgroundMetadataFile LoadMetadata()
        {
            var metadata = TryReadMetadata(MetadataPath);
            if (metadata != null)
            {
                return metadata;
            }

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
                    Debug.LogWarning("[ChatBackgroundStore] 修复背景元数据失败：" + e.Message);
                }

                return metadata;
            }

            return new ChatBackgroundMetadataFile();
        }

        private static ChatBackgroundMetadataFile TryReadMetadata(string path)
        {
            try
            {
                if (!File.Exists(path))
                {
                    return null;
                }

                var json = File.ReadAllText(path, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(json))
                {
                    return null;
                }

                var metadata = JsonUtility.FromJson<ChatBackgroundMetadataFile>(json);
                if (metadata == null)
                {
                    return null;
                }

                if (metadata.entries == null)
                {
                    metadata.entries = new List<ChatBackgroundEntry>();
                }
                else
                {
                    for (var i = metadata.entries.Count - 1; i >= 0; i--)
                    {
                        var entry = metadata.entries[i];
                        if (entry == null || entry.modelId == null || !IsSafeFileName(entry.file))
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

        private static bool WriteMetadata(ChatBackgroundMetadataFile metadata)
        {
            if (metadata == null || metadata.entries == null || metadata.entries.Count == 0)
            {
                TryDelete(MetadataPath);
                TryDelete(MetadataPath + ".bak");
                TryDelete(MetadataPath + ".tmp");
                return true;
            }

            try
            {
                var json = JsonUtility.ToJson(metadata, true);
                var bytes = new UTF8Encoding(false).GetBytes(json);
                if (!WriteBytesAtomic(MetadataPath, bytes))
                {
                    return false;
                }

                WriteBytesAtomic(MetadataPath + ".bak", bytes, false);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChatBackgroundStore] 写背景元数据失败：" + e.Message);
                return false;
            }
        }

        private static bool WriteBytesAtomic(string path, byte[] bytes)
        {
            return WriteBytesAtomic(path, bytes, true);
        }

        private static bool WriteBytesAtomic(string path, byte[] bytes, bool mirrorBak)
        {
            if (string.IsNullOrEmpty(path) || bytes == null)
            {
                return false;
            }

            var tmp = path + ".tmp";
            var old = path + ".old";
            try
            {
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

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
                                try
                                {
                                    File.Move(old, path);
                                }
                                catch (Exception rollbackException)
                                {
                                    Debug.LogWarning("[ChatBackgroundStore] 回滚背景文件失败："
                                        + rollbackException.Message);
                                }
                            }

                            TryDelete(tmp);
                            Debug.LogWarning("[ChatBackgroundStore] 原子写背景失败：" + e.Message);
                            return false;
                        }
                    }

                    TryDelete(old);
                }

                if (mirrorBak)
                {
                    WriteBytesAtomic(path + ".bak", bytes, false);
                }

                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChatBackgroundStore] 写背景文件失败：" + e.Message);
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
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception)
            {
                // 清理失败不阻断背景保存/清除主流程
            }
        }

        private static bool TryProcessImage(byte[] bytes, out byte[] jpeg)
        {
            jpeg = null;
            if (bytes == null || bytes.Length <= 0 || bytes.Length > MaxSourceBytes)
            {
                return false;
            }

            Texture2D source = null;
            Texture2D output = null;
            try
            {
                source = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!source.LoadImage(bytes, false))
                {
                    return false;
                }

                var width = source.width;
                var height = source.height;
                if (width <= 0 || height <= 0)
                {
                    return false;
                }

                var scale = Mathf.Min(1f, MaxDimension / (float)Mathf.Max(width, height));
                var outWidth = Mathf.Max(1, Mathf.RoundToInt(width * scale));
                var outHeight = Mathf.Max(1, Mathf.RoundToInt(height * scale));
                output = new Texture2D(outWidth, outHeight, TextureFormat.RGBA32, false);
                if (outWidth == width && outHeight == height)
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
                return jpeg != null && jpeg.Length > 0;
            }
            catch (Exception)
            {
                return false;
            }
            finally
            {
                if (source != null) DestroyObject(source);
                if (output != null) DestroyObject(output);
            }
        }

        private static void DestroyObject(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying)
            {
                UnityEngine.Object.Destroy(obj);
            }
            else
            {
                UnityEngine.Object.DestroyImmediate(obj);
            }
        }
    }
}
