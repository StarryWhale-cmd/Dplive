using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace DeskPet.Story
{
    public enum StoryBackgroundSaveResult
    {
        Ok = 0,
        InvalidKey,
        SourceMissing,
        DecodeFailed,
        SaveFailed
    }

    [Serializable]
    internal sealed class StoryBackgroundEntry
    {
        public string storyId = string.Empty;
        public string chapterId = string.Empty;
        public string file = string.Empty;
        public long updatedAt;
    }

    [Serializable]
    internal sealed class StoryBackgroundFile
    {
        public int version = 1;
        public List<StoryBackgroundEntry> entries = new List<StoryBackgroundEntry>();
    }

    /// <summary>
    /// 剧情自定义背景独立存储：persistentDataPath/story/backgrounds/*.jpg + backgrounds.json。
    /// 按 storyId + chapterId 存；压缩到最长边 ≤1280 的 JPEG(0.82)；来源解码失败不改原背景。
    /// 不把图片写进 settings.json / PlayerPrefs，不记录图片内容日志。
    /// </summary>
    public static class StoryBackgroundStore
    {
        public const int MaxDimension = 1280;
        public const int JpegQuality = 82;
        private const int MaxSourceBytes = 25 * 1024 * 1024;

        public static string MetadataPath
        {
            get { return StoryStorage.BackgroundMetadataPath; }
        }

        public static string DataDir
        {
            get { return StoryStorage.BackgroundsDir; }
        }

        public static bool HasCustom(string storyId, string chapterId)
        {
            var entry = FindEntry(LoadMetadata(), storyId, chapterId);
            var path = entry != null ? ResolveEntryPath(entry) : null;
            return path != null && File.Exists(path);
        }

        public static string GetImagePath(string storyId, string chapterId)
        {
            var entry = FindEntry(LoadMetadata(), storyId, chapterId);
            return entry != null ? ResolveEntryPath(entry) ?? string.Empty : string.Empty;
        }

        public static StoryBackgroundSaveResult SaveFromFile(string storyId, string chapterId, string sourcePath)
        {
            if (string.IsNullOrEmpty(storyId) || string.IsNullOrEmpty(chapterId))
            {
                return StoryBackgroundSaveResult.InvalidKey;
            }

            if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath))
            {
                return StoryBackgroundSaveResult.SourceMissing;
            }

            byte[] sourceBytes;
            try
            {
                var info = new FileInfo(sourcePath);
                if (info.Length <= 0 || info.Length > MaxSourceBytes)
                {
                    return StoryBackgroundSaveResult.DecodeFailed;
                }

                sourceBytes = File.ReadAllBytes(sourcePath);
            }
            catch (Exception)
            {
                return StoryBackgroundSaveResult.SourceMissing;
            }

            byte[] jpeg;
            if (!TryProcessImage(sourceBytes, out jpeg))
            {
                return StoryBackgroundSaveResult.DecodeFailed;
            }

            var metadata = LoadMetadata();
            var oldEntry = FindEntry(metadata, storyId, chapterId);
            var oldPath = oldEntry != null ? ResolveEntryPath(oldEntry) : null;
            var key = KeyOf(storyId, chapterId);
            var fileName = "bg_" + StoryStorage.SafeFileToken(key)
                + "_" + DateTime.UtcNow.Ticks.ToString() + ".jpg";
            var finalPath = Path.Combine(DataDir, fileName);
            try
            {
                if (!StoryStorage.WriteBytesAtomic(finalPath, jpeg))
                {
                    return StoryBackgroundSaveResult.SaveFailed;
                }

                metadata.version = 1;
                if (metadata.entries == null)
                {
                    metadata.entries = new List<StoryBackgroundEntry>();
                }

                metadata.entries.RemoveAll(e => e != null && SameKey(e, storyId, chapterId));
                metadata.entries.Add(new StoryBackgroundEntry
                {
                    storyId = storyId,
                    chapterId = chapterId,
                    file = fileName,
                    updatedAt = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds
                });
                if (!WriteMetadata(metadata))
                {
                    StoryStorage.TryDelete(finalPath);
                    return StoryBackgroundSaveResult.SaveFailed;
                }

                if (!string.IsNullOrEmpty(oldPath)
                    && !string.Equals(oldPath, Path.GetFullPath(finalPath), StringComparison.OrdinalIgnoreCase))
                {
                    StoryStorage.TryDelete(oldPath);
                }

                return StoryBackgroundSaveResult.Ok;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[StoryBackgroundStore] 保存背景失败：" + e.GetType().Name + ": " + e.Message);
                StoryStorage.TryDelete(finalPath);
                return StoryBackgroundSaveResult.SaveFailed;
            }
        }

        public static bool Clear(string storyId, string chapterId)
        {
            if (string.IsNullOrEmpty(storyId) || string.IsNullOrEmpty(chapterId))
            {
                return false;
            }

            var metadata = LoadMetadata();
            var entry = FindEntry(metadata, storyId, chapterId);
            var oldPath = entry != null ? ResolveEntryPath(entry) : null;
            metadata.entries.RemoveAll(e => e != null && SameKey(e, storyId, chapterId));
            var wrote = WriteMetadata(metadata);
            if (!string.IsNullOrEmpty(oldPath))
            {
                StoryStorage.TryDelete(oldPath);
            }

            return wrote;
        }

        public static void DeleteStory(string storyId)
        {
            if (string.IsNullOrEmpty(storyId)
                || string.Equals(storyId, StoryLibraryConstants.BuiltinId, StringComparison.Ordinal))
            {
                return;
            }

            var metadata = LoadMetadata();
            var removed = new List<string>();
            for (var i = metadata.entries.Count - 1; i >= 0; i--)
            {
                var entry = metadata.entries[i];
                if (entry != null && string.Equals(entry.storyId, storyId, StringComparison.Ordinal))
                {
                    var path = ResolveEntryPath(entry);
                    if (!string.IsNullOrEmpty(path))
                    {
                        removed.Add(path);
                    }

                    metadata.entries.RemoveAt(i);
                }
            }

            if (removed.Count == 0)
            {
                return;
            }

            if (WriteMetadata(metadata))
            {
                for (var i = 0; i < removed.Count; i++)
                {
                    StoryStorage.TryDelete(removed[i]);
                }
            }
        }

        public static bool TryLoadTexture(string storyId, string chapterId, out Texture2D texture)
        {
            texture = null;
            var path = GetImagePath(storyId, chapterId);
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
                loaded.name = "StoryBackground";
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

        public static void ClearCache()
        {
            // 背景纹理由 StoryView 持有并释放，这里不需要缓存
        }

        private static string KeyOf(string storyId, string chapterId)
        {
            return (storyId ?? string.Empty) + "\n" + (chapterId ?? string.Empty);
        }

        private static bool SameKey(StoryBackgroundEntry entry, string storyId, string chapterId)
        {
            return entry != null
                && string.Equals(entry.storyId ?? string.Empty, storyId ?? string.Empty, StringComparison.Ordinal)
                && string.Equals(entry.chapterId ?? string.Empty, chapterId ?? string.Empty, StringComparison.Ordinal);
        }

        private static StoryBackgroundEntry FindEntry(StoryBackgroundFile metadata, string storyId, string chapterId)
        {
            if (metadata == null || metadata.entries == null)
            {
                return null;
            }

            for (var i = 0; i < metadata.entries.Count; i++)
            {
                var entry = metadata.entries[i];
                if (SameKey(entry, storyId, chapterId) && IsSafeFileName(entry.file))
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

        private static string ResolveEntryPath(StoryBackgroundEntry entry)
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

        private static StoryBackgroundFile LoadMetadata()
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
                    StoryStorage.WriteBytesAtomic(MetadataPath, File.ReadAllBytes(backup));
                }
                catch (Exception)
                {
                    // 主文件修复失败不影响本次从备份读取
                }

                return metadata;
            }

            return new StoryBackgroundFile();
        }

        private static StoryBackgroundFile TryReadMetadata(string path)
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

                var metadata = JsonUtility.FromJson<StoryBackgroundFile>(json);
                if (metadata == null)
                {
                    return null;
                }

                if (metadata.entries == null)
                {
                    metadata.entries = new List<StoryBackgroundEntry>();
                }
                else
                {
                    for (var i = metadata.entries.Count - 1; i >= 0; i--)
                    {
                        var entry = metadata.entries[i];
                        if (entry == null || string.IsNullOrEmpty(entry.storyId)
                            || string.IsNullOrEmpty(entry.chapterId)
                            || !IsSafeFileName(entry.file))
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

        private static bool WriteMetadata(StoryBackgroundFile metadata)
        {
            if (metadata == null || metadata.entries == null || metadata.entries.Count == 0)
            {
                StoryStorage.TryDelete(MetadataPath);
                StoryStorage.TryDelete(MetadataPath + ".bak");
                StoryStorage.TryDelete(MetadataPath + ".tmp");
                return true;
            }

            try
            {
                var json = JsonUtility.ToJson(metadata, true);
                var bytes = new UTF8Encoding(false).GetBytes(json);
                if (!StoryStorage.WriteBytesAtomic(MetadataPath, bytes))
                {
                    return false;
                }

                StoryStorage.WriteBytesAtomic(MetadataPath + ".bak", bytes);
                return true;
            }
            catch (Exception)
            {
                return false;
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
                if (source != null)
                {
                    DestroyObject(source);
                }

                if (output != null)
                {
                    DestroyObject(output);
                }
            }
        }

        private static void DestroyObject(UnityEngine.Object obj)
        {
            if (obj == null)
            {
                return;
            }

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
