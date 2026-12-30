using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace DeskPet
{
    public enum AvatarSaveResult
    {
        Ok = 0,
        InvalidKey,
        SourceMissing,
        DecodeFailed,
        SaveFailed
    }

    [Serializable]
    public sealed class AvatarEntry
    {
        public string key = string.Empty;
        public string file = string.Empty;
        public long updatedAt;
    }

    [Serializable]
    internal sealed class AvatarMetadataFile
    {
        public int version = 1;
        public List<AvatarEntry> entries = new List<AvatarEntry>();
    }

    /// <summary>
    /// 聊天头像独立存储：persistentDataPath/chat/avatars/{avatars.json, *.png}。
    /// 键约定：角色 = char:&lt;modelId&gt;，用户 = user（D-2 复用同一接口）。
    /// 元数据原子写 + .bak 恢复 + 宽容读；不写 settings.json/manual，不记录头像内容日志。
    /// </summary>
    public static class AvatarStore
    {
        public const string UserKey = "user";
        public const int ImageSize = 256;
        private const int MaxSourceBytes = 25 * 1024 * 1024;
        private const string MetadataFileName = "avatars.json";

        private static readonly Dictionary<string, Sprite> Cache = new Dictionary<string, Sprite>();

        public static string DataDir
        {
            get { return Path.Combine(ChatConfigStore.DataRoot, "avatars"); }
        }

        public static string MetadataPath
        {
            get { return Path.Combine(DataDir, MetadataFileName); }
        }

        public static string KeyForCharacter(string modelId)
        {
            return "char:" + (modelId ?? string.Empty);
        }

        public static bool IsValidKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            if (key == UserKey) return true;
            return key.StartsWith("char:", StringComparison.Ordinal) && key.Length > 5;
        }

        public static string FileNameForKey(string key)
        {
            if (!IsValidKey(key)) return string.Empty;
            if (key == UserKey) return "user.png";
            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(key));
                var sb = new StringBuilder(16);
                for (var i = 0; i < 8; i++) sb.Append(hash[i].ToString("x2"));
                return "char_" + sb + ".png";
            }
        }

        public static bool HasCustom(string key)
        {
            if (!IsValidKey(key)) return false;
            var entry = FindEntry(LoadMetadata(), key);
            if (entry == null) return false;
            var path = ResolveEntryPath(entry);
            return path != null && File.Exists(path);
        }

        /// <summary>返回当前条目对应的图片路径；没有条目或路径非法时返回空串。</summary>
        public static string GetImagePath(string key)
        {
            if (!IsValidKey(key)) return string.Empty;
            var entry = FindEntry(LoadMetadata(), key);
            if (entry == null) return string.Empty;
            return ResolveEntryPath(entry) ?? string.Empty;
        }

        public static AvatarSaveResult SaveFromFile(string key, string sourcePath)
        {
            if (!IsValidKey(key)) return AvatarSaveResult.InvalidKey;
            if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath))
            {
                return AvatarSaveResult.SourceMissing;
            }

            byte[] sourceBytes;
            try
            {
                var info = new FileInfo(sourcePath);
                if (info.Length <= 0 || info.Length > MaxSourceBytes) return AvatarSaveResult.DecodeFailed;
                sourceBytes = File.ReadAllBytes(sourcePath);
            }
            catch (Exception)
            {
                return AvatarSaveResult.SourceMissing;
            }

            byte[] png;
            if (!TryProcessImage(sourceBytes, out png)) return AvatarSaveResult.DecodeFailed;

            var oldEntry = FindEntry(LoadMetadata(), key);
            var oldPath = oldEntry != null ? ResolveEntryPath(oldEntry) : null;
            try
            {
                Directory.CreateDirectory(DataDir);
                var fileName = FileNameForKey(key);
                var finalPath = Path.Combine(DataDir, fileName);
                if (!WriteBytesAtomic(finalPath, png)) return AvatarSaveResult.SaveFailed;

                var metadata = LoadMetadata();
                metadata.version = 1;
                if (metadata.entries == null) metadata.entries = new List<AvatarEntry>();
                metadata.entries.RemoveAll(e => e != null && e.key == key);
                metadata.entries.Add(new AvatarEntry
                {
                    key = key,
                    file = fileName,
                    updatedAt = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds
                });
                if (!WriteMetadata(metadata)) return AvatarSaveResult.SaveFailed;

                var finalFull = Path.GetFullPath(finalPath);
                if (!string.IsNullOrEmpty(oldPath)
                    && !string.Equals(oldPath, finalFull, StringComparison.OrdinalIgnoreCase))
                {
                    TryDelete(oldPath);
                }

                DestroyCached(key);
                return AvatarSaveResult.Ok;
            }
            catch (Exception)
            {
                return AvatarSaveResult.SaveFailed;
            }
        }

        public static bool ClearImage(string key)
        {
            if (!IsValidKey(key)) return false;
            var metadata = LoadMetadata();
            var entry = FindEntry(metadata, key);
            var oldPath = entry != null ? ResolveEntryPath(entry) : null;
            var deterministicPath = Path.Combine(DataDir, FileNameForKey(key));
            metadata.entries.RemoveAll(e => e != null && e.key == key);
            var wrote = WriteMetadata(metadata);
            if (!string.IsNullOrEmpty(oldPath)) TryDelete(oldPath);
            TryDelete(deterministicPath);
            DestroyCached(key);
            return wrote;
        }

        public static void ClearCharacter(string modelId)
        {
            ClearImage(KeyForCharacter(modelId));
        }

        public static bool TryLoadSprite(string key, out Sprite sprite)
        {
            sprite = null;
            if (!IsValidKey(key)) return false;
            if (Cache.TryGetValue(key, out sprite) && sprite != null) return true;

            var entry = FindEntry(LoadMetadata(), key);
            if (entry == null) return false;
            var path = ResolveEntryPath(entry);
            if (path == null || !File.Exists(path)) return false;

            Texture2D texture = null;
            try
            {
                var bytes = File.ReadAllBytes(path);
                if (bytes.Length <= 0 || bytes.Length > MaxSourceBytes) return false;
                texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!texture.LoadImage(bytes, false))
                {
                    DestroyObject(texture);
                    texture = null;
                    return false;
                }
                var width = texture.width;
                var height = texture.height;
                if (width <= 0 || height <= 0 || width != height)
                {
                    DestroyObject(texture);
                    texture = null;
                    return false;
                }

                var pixels = texture.GetPixels32();
                var center = new Vector2(width * 0.5f, height * 0.5f);
                var radius = width * 0.5f - 0.5f;
                for (var y = 0; y < height; y++)
                {
                    for (var x = 0; x < width; x++)
                    {
                        var dist = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), center);
                        var circle = Mathf.Clamp01(radius - dist + 0.5f);
                        var index = (y * width) + x;
                        var color = pixels[index];
                        color.a = (byte)Mathf.RoundToInt(color.a * circle);
                        pixels[index] = color;
                    }
                }
                texture.SetPixels32(pixels);
                texture.Apply(false, false);
                texture.wrapMode = TextureWrapMode.Clamp;
                texture.filterMode = FilterMode.Bilinear;
                texture.name = "AvatarTexture";

                sprite = Sprite.Create(texture, new Rect(0f, 0f, width, height),
                    new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
                sprite.name = "ChatAvatar";
                Cache[key] = sprite;
                return true;
            }
            catch (Exception)
            {
                if (sprite != null) DestroyObject(sprite);
                sprite = null;
                if (texture != null) DestroyObject(texture);
                return false;
            }
        }

        public static void ClearCache()
        {
            foreach (var pair in Cache)
            {
                if (pair.Value != null) DestroyObject(pair.Value);
            }
            Cache.Clear();
        }

        public static void InvalidateKey(string key)
        {
            DestroyCached(key);
        }

        private static void DestroyCached(string key)
        {
            if (string.IsNullOrEmpty(key)) return;
            Sprite sprite;
            if (Cache.TryGetValue(key, out sprite))
            {
                if (sprite != null) DestroyObject(sprite);
                Cache.Remove(key);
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

        private static bool TryProcessImage(byte[] bytes, out byte[] png)
        {
            png = null;
            if (bytes == null || bytes.Length <= 0 || bytes.Length > MaxSourceBytes) return false;
            Texture2D source = null;
            Texture2D output = null;
            try
            {
                source = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!source.LoadImage(bytes, false)) return false;
                var width = source.width;
                var height = source.height;
                if (width <= 0 || height <= 0) return false;
                var side = Mathf.Min(width, height);
                var cropX = (width - side) / 2;
                var cropY = (height - side) / 2;

                output = new Texture2D(ImageSize, ImageSize, TextureFormat.RGBA32, false);
                var pixels = new Color32[ImageSize * ImageSize];
                for (var y = 0; y < ImageSize; y++)
                {
                    for (var x = 0; x < ImageSize; x++)
                    {
                        var fx = cropX + ((x + 0.5f) / ImageSize) * side - 0.5f;
                        var fy = cropY + ((y + 0.5f) / ImageSize) * side - 0.5f;
                        var u = width > 1 ? Mathf.Clamp01(fx / (width - 1)) : 0f;
                        var v = height > 1 ? Mathf.Clamp01(fy / (height - 1)) : 0f;
                        pixels[(y * ImageSize) + x] = source.GetPixelBilinear(u, v);
                    }
                }
                output.SetPixels32(pixels);
                output.Apply(false, false);
                output.wrapMode = TextureWrapMode.Clamp;
                output.filterMode = FilterMode.Bilinear;
                png = output.EncodeToPNG();
                return png != null && png.Length > 0;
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

        private static AvatarEntry FindEntry(AvatarMetadataFile metadata, string key)
        {
            if (metadata == null || metadata.entries == null) return null;
            for (var i = 0; i < metadata.entries.Count; i++)
            {
                var entry = metadata.entries[i];
                if (entry != null && entry.key == key && IsSafeFileName(entry.file)) return entry;
            }
            return null;
        }

        private static bool IsSafeFileName(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return false;
            if (fileName == "." || fileName == "..") return false;
            if (fileName.IndexOf('/') >= 0 || fileName.IndexOf('\\') >= 0) return false;
            if (fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return false;
            return true;
        }

        private static string ResolveEntryPath(AvatarEntry entry)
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

        private static AvatarMetadataFile LoadMetadata()
        {
            var metadata = TryReadMetadata(MetadataPath);
            if (metadata != null) return metadata;
            var backupPath = MetadataPath + ".bak";
            metadata = TryReadMetadata(backupPath);
            if (metadata != null)
            {
                try
                {
                    WriteBytesAtomic(MetadataPath, File.ReadAllBytes(backupPath));
                }
                catch (Exception)
                {
                    // 修复主文件失败不影响本次从备份读取
                }
                return metadata;
            }
            return new AvatarMetadataFile();
        }

        private static AvatarMetadataFile TryReadMetadata(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                var json = File.ReadAllText(path, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(json)) return null;
                var metadata = JsonUtility.FromJson<AvatarMetadataFile>(json);
                if (metadata == null) return null;
                if (metadata.entries == null)
                {
                    metadata.entries = new List<AvatarEntry>();
                }
                else
                {
                    for (var i = metadata.entries.Count - 1; i >= 0; i--)
                    {
                        var entry = metadata.entries[i];
                        if (entry == null || !IsValidKey(entry.key) || !IsSafeFileName(entry.file))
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

        private static bool WriteMetadata(AvatarMetadataFile metadata)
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
                Directory.CreateDirectory(DataDir);
                var json = JsonUtility.ToJson(metadata, true);
                var bytes = new UTF8Encoding(false).GetBytes(json);
                if (!WriteBytesAtomic(MetadataPath, bytes)) return false;
                WriteBytesAtomic(MetadataPath + ".bak", bytes);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool WriteBytesAtomic(string path, byte[] bytes)
        {
            if (string.IsNullOrEmpty(path) || bytes == null) return false;
            var tmp = path + ".tmp";
            var old = path + ".old";
            try
            {
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }

                if (!File.Exists(path))
                {
                    File.Move(tmp, path);
                    return true;
                }

                TryDelete(old);
                try
                {
                    File.Replace(tmp, path, old, true);
                }
                catch (Exception)
                {
                    File.Delete(path);
                    File.Move(tmp, path);
                }
                TryDelete(old);
                return true;
            }
            catch (Exception)
            {
                TryDelete(tmp);
                TryDelete(old);
                return false;
            }
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path)) File.Delete(path);
            }
            catch (Exception)
            {
                // 清理失败不阻断主流程
            }
        }
    }
}
