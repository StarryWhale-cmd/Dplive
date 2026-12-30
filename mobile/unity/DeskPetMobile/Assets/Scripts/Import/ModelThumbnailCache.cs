using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace DeskPet.Import
{
    /// <summary>
    /// 皮套列表小缩略图缓存（128px PNG，独立目录，不改模型目录/meta/id）。
    /// 文件 IO 可在后台线程；Texture2D/Sprite 由设置面板在主线程创建。
    /// </summary>
    public static class ModelThumbnailCache
    {
        public const int ThumbMaxSize = 128;
        public const int ThumbMaxCacheBytes = 512 * 1024;
        public const int CacheFileLimit = 64;
        public const string CacheVersion = "v2";

        public sealed class ThumbnailJob
        {
            public string Id;
            public string CacheRoot;
            public string SourcePath;
            public string Key;
            public string CachePath;
            public string TempPath;
            public string DonePath;
        }

        public sealed class ThumbnailResult
        {
            public string Id;
            public string Key;
            public string CachePath;
            public bool Ok;
            public string Error;
            public double Ms;
        }

        public static string CacheRoot(string persistentDataPath)
        {
            return Path.Combine(persistentDataPath, "thumbs");
        }

        public static bool TryResolveSource(ModelLibraryEntry entry, out string sourcePath,
            out string relative, out string error)
        {
            sourcePath = string.Empty;
            relative = string.Empty;
            error = string.Empty;
            if (entry == null || entry.Meta == null || string.IsNullOrEmpty(entry.Directory))
            {
                error = "no entry";
                return false;
            }

            if (string.IsNullOrEmpty(entry.Meta.thumbnail))
            {
                error = "meta 无 thumbnail";
                return false;
            }

            relative = entry.Meta.thumbnail.Replace('\\', '/');
            try
            {
                var root = Path.GetFullPath(entry.Directory).TrimEnd(
                    Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                var full = Path.GetFullPath(Path.Combine(entry.Directory,
                    relative.Replace('/', Path.DirectorySeparatorChar)));
                if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                {
                    error = "thumbnail 路径越界";
                    return false;
                }

                if (!File.Exists(full))
                {
                    error = "thumbnail 源文件不存在";
                    return false;
                }

                sourcePath = full;
                return true;
            }
            catch (Exception e)
            {
                error = e.GetType().Name + ": " + e.Message;
                return false;
            }
        }

        public static bool TryGetKey(ModelLibraryEntry entry, out string key, out string sourcePath,
            out string relative, out string error)
        {
            key = string.Empty;
            if (!TryResolveSource(entry, out sourcePath, out relative, out error))
            {
                return false;
            }

            try
            {
                var info = new FileInfo(sourcePath);
                key = Sha256Hex(CacheVersion + "|" + entry.Id + "|" + relative + "|"
                    + info.Length + "|" + info.LastWriteTimeUtc.Ticks);
                return true;
            }
            catch (Exception e)
            {
                error = e.GetType().Name + ": " + e.Message;
                return false;
            }
        }

        public static string CacheFileName(string id, string key)
        {
            var idHash = Sha256Hex(id ?? string.Empty).Substring(0, 12);
            var keyHash = Sha256Hex(key ?? string.Empty).Substring(0, 24);
            return "thumb-" + idHash + "-" + keyHash + ".png";
        }

        public static bool TryGetCachedPath(string cacheRoot, ModelLibraryEntry entry, out string cachePath,
            out string key, out string sourcePath, out string relative, out string error)
        {
            cachePath = string.Empty;
            key = string.Empty;
            if (!TryGetKey(entry, out key, out sourcePath, out relative, out error))
            {
                return false;
            }

            var fileName = CacheFileName(entry.Id, key);
            cachePath = Path.Combine(cacheRoot, fileName);
            if (File.Exists(cachePath))
            {
                try
                {
                    if (new FileInfo(cachePath).Length > 0)
                    {
                        return true;
                    }
                }
                catch (Exception)
                {
                    // 读不到就当缓存缺失，后续重新生成
                }

                DeleteCacheFile(cachePath);
            }

            cachePath = string.Empty;
            error = "cache miss";
            return false;
        }

        public static bool TryCreateJob(string cacheRoot, ModelLibraryEntry entry, out ThumbnailJob job,
            out string error)
        {
            job = null;
            string key;
            string sourcePath;
            string relative;
            if (!TryGetKey(entry, out key, out sourcePath, out relative, out error))
            {
                return false;
            }

            return TryCreateJob(cacheRoot, entry, key, sourcePath, out job, out error);
        }

        public static bool TryCreateJob(string cacheRoot, ModelLibraryEntry entry, string key,
            string sourcePath, out ThumbnailJob job, out string error)
        {
            job = null;
            error = string.Empty;
            if (entry == null || string.IsNullOrEmpty(entry.Id) || string.IsNullOrEmpty(key)
                || string.IsNullOrEmpty(sourcePath))
            {
                error = "缩略图任务参数不完整";
                return false;
            }

            try
            {
                if (!Directory.Exists(cacheRoot)) Directory.CreateDirectory(cacheRoot);
            }
            catch (Exception e)
            {
                error = "创建缩略图缓存目录失败：" + e.Message;
                return false;
            }

            var fileName = CacheFileName(entry.Id, key);
            var tempPath = Path.Combine(cacheRoot, ".tmp-" + Guid.NewGuid().ToString("N") + ".png");
            job = new ThumbnailJob
            {
                Id = entry.Id,
                CacheRoot = cacheRoot,
                SourcePath = sourcePath,
                Key = key,
                CachePath = Path.Combine(cacheRoot, fileName),
                TempPath = tempPath,
                DonePath = tempPath + ".done"
            };
            return true;
        }

        public static bool CommitTemp(ThumbnailJob job, out string error)
        {
            error = string.Empty;
            try
            {
                if (!Directory.Exists(job.CacheRoot)) Directory.CreateDirectory(job.CacheRoot);
                if (!File.Exists(job.TempPath))
                {
                    error = "缩略图临时文件不存在";
                    return false;
                }

                if (new FileInfo(job.TempPath).Length <= 0)
                {
                    error = "缩略图临时文件为空";
                    DeleteCacheFile(job.TempPath);
                    return false;
                }

                if (File.Exists(job.CachePath))
                {
                    File.Delete(job.CachePath);
                }

                File.Move(job.TempPath, job.CachePath);
                Prune(job.CacheRoot);
                return true;
            }
            catch (Exception e)
            {
                error = e.GetType().Name + ": " + e.Message;
                DeleteCacheFile(job.TempPath);
                return false;
            }
        }

        public static void InvalidateModel(string cacheRoot, string id)
        {
            if (string.IsNullOrEmpty(cacheRoot) || string.IsNullOrEmpty(id))
            {
                return;
            }

            try
            {
                if (!Directory.Exists(cacheRoot))
                {
                    return;
                }

                var prefix = "thumb-" + Sha256Hex(id).Substring(0, 12) + "-";
                foreach (var file in Directory.GetFiles(cacheRoot, prefix + "*.png"))
                {
                    DeleteCacheFile(file);
                }
            }
            catch (Exception)
            {
                // 缓存清理失败不影响模型删除/使用
            }
        }

        public static void Prune(string cacheRoot, int maxFiles = CacheFileLimit)
        {
            try
            {
                if (!Directory.Exists(cacheRoot))
                {
                    return;
                }

                foreach (var pattern in new[] { ".tmp-*.png", ".tmp-*.done" })
                {
                    foreach (var tmp in Directory.GetFiles(cacheRoot, pattern))
                    {
                        try
                        {
                            if ((DateTime.UtcNow - File.GetLastWriteTimeUtc(tmp)).TotalMinutes > 10)
                            {
                                DeleteCacheFile(tmp);
                            }
                        }
                        catch (Exception)
                        {
                            // 读不到时间就留给下次清理
                        }
                    }
                }

                var files = new List<FileInfo>();
                foreach (var path in Directory.GetFiles(cacheRoot, "thumb-*.png"))
                {
                    var info = new FileInfo(path);
                    if (info.Length <= 0)
                    {
                        DeleteCacheFile(path);
                        continue;
                    }

                    files.Add(info);
                }

                if (files.Count <= maxFiles)
                {
                    return;
                }

                files.Sort((a, b) => b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc));
                for (var i = maxFiles; i < files.Count; i++)
                {
                    DeleteCacheFile(files[i].FullName);
                }
            }
            catch (Exception)
            {
                // 淘汰失败不影响后续读取
            }
        }

        public static void CleanupJobFiles(ThumbnailJob job)
        {
            if (job == null) return;
            DeleteCacheFile(job.TempPath);
            DeleteCacheFile(job.DonePath);
            DeleteCacheFile(job.DonePath + ".tmp");
        }

        public static void DeleteCacheFile(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception)
            {
                // 单文件删除失败留给下次淘汰
            }
        }

        public static string Sha256Hex(string text)
        {
            using (var sha = SHA256.Create())
            {
                var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(text ?? string.Empty));
                var builder = new StringBuilder(bytes.Length * 2);
                foreach (var b in bytes)
                {
                    builder.Append(b.ToString("x2"));
                }

                return builder.ToString();
            }
        }

        /// <summary>只读文件头拿尺寸；供编辑器回退避免解码大图与测试断言。</summary>
        public static bool TryReadImageDimensions(string path, out int width, out int height)
        {
            width = 0;
            height = 0;
            try
            {
                using (var stream = File.OpenRead(path))
                {
                    var header = new byte[24];
                    if (stream.Read(header, 0, header.Length) < 8) return false;
                    if (header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47)
                    {
                        if (header.Length < 24) return false;
                        width = (header[16] << 24) | (header[17] << 16) | (header[18] << 8) | header[19];
                        height = (header[20] << 24) | (header[21] << 16) | (header[22] << 8) | header[23];
                        return width > 0 && height > 0;
                    }

                    stream.Position = 0;
                    if (header[0] == 0xFF && header[1] == 0xD8)
                    {
                        var buffer = new byte[8192];
                        var read = stream.Read(buffer, 0, buffer.Length);
                        var i = 2;
                        while (i + 9 < read)
                        {
                            if (buffer[i] != 0xFF)
                            {
                                i++;
                                continue;
                            }

                            var marker = buffer[i + 1];
                            if (marker == 0xD8 || marker == 0xD9)
                            {
                                i += 2;
                                continue;
                            }

                            var length = (buffer[i + 2] << 8) | buffer[i + 3];
                            if (marker >= 0xC0 && marker <= 0xCF
                                && marker != 0xC4 && marker != 0xC8 && marker != 0xCC)
                            {
                                height = (buffer[i + 5] << 8) | buffer[i + 6];
                                width = (buffer[i + 7] << 8) | buffer[i + 8];
                                return width > 0 && height > 0;
                            }

                            if (length <= 0) return false;
                            i += 2 + length;
                        }
                    }
                }
            }
            catch (Exception)
            {
                // 文件损坏/不可读按未知尺寸处理
            }

            return false;
        }

        public static bool StartAndroidAsync(ThumbnailJob job, out string error)
        {
            error = string.Empty;
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var cls = new UnityEngine.AndroidJavaClass("com.deskpet.picker.Thumbnailer"))
                {
                    cls.CallStatic("MakeAsync", job.SourcePath, job.TempPath, job.DonePath, ThumbMaxSize);
                }
                return true;
            }
            catch (Exception e)
            {
                error = e.GetType().Name + ": " + e.Message;
                return false;
            }
#else
            error = "当前平台不支持 Java 缩略图生成";
            return false;
#endif
        }

        public static bool TryPollAndroidAsync(ThumbnailJob job, out bool done, out bool ok,
            out string error)
        {
            done = false;
            ok = false;
            error = string.Empty;
            if (job == null || string.IsNullOrEmpty(job.DonePath)) return true;
            try
            {
                if (!File.Exists(job.DonePath)) return true;
                var info = new FileInfo(job.DonePath);
                if (info.Length <= 0) return true;
                var text = File.ReadAllText(job.DonePath).Trim();
                DeleteCacheFile(job.DonePath);
                done = true;
                if (text == "OK")
                {
                    ok = CommitTemp(job, out error);
                }
                else
                {
                    error = text.StartsWith("ERR:", StringComparison.Ordinal)
                        ? text.Substring(4) : text;
                    DeleteCacheFile(job.TempPath);
                }
                return true;
            }
            catch (Exception e)
            {
                done = true;
                error = e.GetType().Name + ": " + e.Message;
                DeleteCacheFile(job.TempPath);
                DeleteCacheFile(job.DonePath);
                return true;
            }
        }

        public static bool TryGenerateWithAndroid(ThumbnailJob job, out string error)
        {
            error = string.Empty;
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var cls = new UnityEngine.AndroidJavaClass("com.deskpet.picker.Thumbnailer"))
                {
                    var result = cls.CallStatic<string>("Make", job.SourcePath, job.TempPath, ThumbMaxSize);
                    if (!string.IsNullOrEmpty(result))
                    {
                        error = result;
                        DeleteCacheFile(job.TempPath);
                        return false;
                    }
                }
            }
            catch (Exception e)
            {
                error = e.GetType().Name + ": " + e.Message;
                DeleteCacheFile(job.TempPath);
                return false;
            }

            return CommitTemp(job, out error);
#else
            error = "当前平台不支持 Java 缩略图生成";
            return false;
#endif
        }
    }
}
