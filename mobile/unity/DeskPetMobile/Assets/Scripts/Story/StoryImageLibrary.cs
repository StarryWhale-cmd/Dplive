using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace DeskPet.Story
{
    [Serializable]
    public sealed class StoryImageEntry
    {
        public string id = string.Empty;
        public string name = string.Empty;
        public string file = string.Empty;
        public string thumb = string.Empty;
        public int w;
        public int h;
        public long size;
        public long addedAt;
    }

    [Serializable]
    internal sealed class StoryImageIndexDto
    {
        public List<StoryImageEntry> items = new List<StoryImageEntry>();
    }

    [Serializable]
    public sealed class StoryImageImportOutcome
    {
        public List<StoryImageEntry> imported = new List<StoryImageEntry>();
        public List<string> errors = new List<string>();
        public int rejected;
    }

    public sealed class StoryImageReference
    {
        public string storyId = string.Empty;
        public string chapterId = string.Empty;
        public string nodeId = string.Empty;
    }

    /// <summary>
    /// 剧情场景图图片库：persistentDataPath/story-img/ + index.json。
    /// 文件按不可变 id 命名（PNG，保留透明）；改名只改索引名并同步用户故事/进度引用。
    /// </summary>
    public static class StoryImageLibrary
    {
        public const int MaxEntries = 300;
        public const int MaxSourceBytes = 30 * 1024 * 1024;
        public const int MaxProcessedBytes = 12 * 1024 * 1024;
        public const int MaxSourceDimension = 1920;
        public const int ThumbnailMaxDimension = 320;
        public const int MaxCacheEntries = 40;
        public const int MaxNameLength = 40;
        public const string FallbackName = "未命名";

        private static string _rootOverride;
        private static readonly object WriteLock = new object();
        private static readonly Dictionary<string, Texture2D> SceneCache =
            new Dictionary<string, Texture2D>(StringComparer.Ordinal);
        private static readonly List<string> SceneCacheAge = new List<string>();
        private static readonly Dictionary<string, Texture2D> ThumbCache =
            new Dictionary<string, Texture2D>(StringComparer.Ordinal);
        private static readonly List<string> ThumbCacheAge = new List<string>();
        private static readonly List<Texture2D> RetiredSceneTextures = new List<Texture2D>();
        private static readonly List<Texture2D> RetiredThumbTextures = new List<Texture2D>();

        public static string DataDir
        {
            get
            {
                return string.IsNullOrEmpty(_rootOverride)
                    ? Path.Combine(Application.persistentDataPath, "story-img")
                    : _rootOverride;
            }
        }

        public static string IndexPath
        {
            get { return Path.Combine(DataDir, "index.json"); }
        }

        public static void SetRootForTest(string root)
        {
            _rootOverride = root;
            ClearCaches();
        }

        public static void ResetRootForTest()
        {
            _rootOverride = null;
            ClearCaches();
        }

        public static int SceneCacheCountForTest
        {
            get { return SceneCache.Count; }
        }

        public static int ThumbCacheCountForTest
        {
            get { return ThumbCache.Count; }
        }

        public static bool SceneCacheContainsForTest(string path)
        {
            return !string.IsNullOrEmpty(path) && SceneCache.ContainsKey(path);
        }

        public static string CleanName(string raw)
        {
            var source = (raw ?? string.Empty).Trim();
            var sb = new StringBuilder(source.Length);
            for (var i = 0; i < source.Length; i++)
            {
                var c = source[i];
                if (c == '|' || c == '\\' || c == '/' || c == ':' || c == '*' || c == '?'
                    || c == '"' || c == '<' || c == '>' || c == '\r' || c == '\n'
                    || c == '\t' || char.IsControl(c))
                {
                    continue;
                }

                sb.Append(c);
            }

            var name = sb.ToString().Trim();
            if (name.Length > MaxNameLength)
            {
                name = name.Substring(0, MaxNameLength).Trim();
            }

            return name.Length == 0 ? FallbackName : name;
        }

        public static List<StoryImageEntry> List()
        {
            var entries = LoadEntries();
            var result = new List<StoryImageEntry>();
            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (entry == null) continue;
                var path = ResolveEntryPath(entry.file);
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    Debug.LogWarning("[StoryImageLibrary] 跳过缺失图片 id=" + entry.id + " file=" + entry.file);
                    continue;
                }

                result.Add(CloneEntry(entry));
            }

            return result;
        }

        public static StoryImageEntry Get(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            var entries = LoadEntries();
            for (var i = 0; i < entries.Count; i++)
            {
                if (entries[i] != null && entries[i].id == id)
                {
                    var path = ResolveEntryPath(entries[i].file);
                    return !string.IsNullOrEmpty(path) && File.Exists(path) ? CloneEntry(entries[i]) : null;
                }
            }

            return null;
        }

        public static StoryImageEntry FindByName(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            var entries = LoadEntries();
            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (entry == null || !string.Equals(entry.name, name, StringComparison.Ordinal)) continue;
                var path = ResolveEntryPath(entry.file);
                if (!string.IsNullOrEmpty(path) && File.Exists(path)) return CloneEntry(entry);
            }

            return null;
        }

        public static string ResolveFilePath(string name)
        {
            var entry = FindByName(name);
            if (entry == null) return string.Empty;
            return ResolveEntryPath(entry.file) ?? string.Empty;
        }

        public static string ResolveFilePathById(string id)
        {
            var entry = Get(id);
            if (entry == null) return string.Empty;
            return ResolveEntryPath(entry.file) ?? string.Empty;
        }

        public static string ResolveThumbPathById(string id)
        {
            var entry = Get(id);
            if (entry == null) return string.Empty;
            return ResolveEntryPath(entry.thumb) ?? string.Empty;
        }

        public static List<StoryImageReference> References(string name)
        {
            var result = new List<StoryImageReference>();
            if (string.IsNullOrEmpty(name)) return result;
            List<UserStory> stories;
            try
            {
                stories = StoryUserStore.LoadAll();
            }
            catch (Exception)
            {
                return result;
            }

            for (var s = 0; s < stories.Count; s++)
            {
                var story = stories[s];
                if (story == null || story.Book == null) continue;
                for (var c = 0; c < story.Book.ChapterOrder.Count; c++)
                {
                    var chapter = story.Book.GetChapter(story.Book.ChapterOrder[c]);
                    if (chapter == null) continue;
                    for (var n = 0; n < chapter.NodeOrder.Count; n++)
                    {
                        var node = chapter.GetNode(chapter.NodeOrder[n]);
                        if (node != null && node.HasBg && string.Equals(node.Bg ?? string.Empty, name, StringComparison.Ordinal))
                        {
                            result.Add(new StoryImageReference
                            {
                                storyId = story.Id, chapterId = chapter.Id, nodeId = node.Id
                            });
                        }
                    }
                }
            }

            return result;
        }

        /// <summary>被引用的章节数（同一章节多个节点仍算 1 章）+ 剧场会话场景引用数。</summary>
        public static int UsageCount(string name)
        {
            var refs = References(name);
            var keys = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < refs.Count; i++)
            {
                keys.Add(refs[i].storyId + "\n" + refs[i].chapterId);
            }

            return keys.Count + TheaterUsageCount(name);
        }

        public static int TheaterUsageCount(string name)
        {
            try
            {
                return DeskPet.ChatConfigStore.MultiTheaterSceneUsageCount(name);
            }
            catch (Exception)
            {
                return 0;
            }
        }

        public static StoryImageImportOutcome Import(IEnumerable<string> sourcePaths)
        {
            var outcome = new StoryImageImportOutcome();
            if (sourcePaths == null) return outcome;
            lock (WriteLock)
            {
                foreach (var path in sourcePaths)
                {
                    if (string.IsNullOrEmpty(path))
                    {
                        outcome.rejected++;
                        outcome.errors.Add("空路径");
                        continue;
                    }

                    if (!File.Exists(path))
                    {
                        outcome.rejected++;
                        outcome.errors.Add("文件不存在：" + Path.GetFileName(path));
                        continue;
                    }

                    long sourceSize;
                    try
                    {
                        sourceSize = new FileInfo(path).Length;
                    }
                    catch (Exception)
                    {
                        outcome.rejected++;
                        outcome.errors.Add("读取失败：" + Path.GetFileName(path));
                        continue;
                    }

                    if (sourceSize <= 0 || sourceSize > MaxSourceBytes)
                    {
                        outcome.rejected++;
                        outcome.errors.Add("跳过（原图超过 30MB 或为空）：" + Path.GetFileName(path));
                        continue;
                    }

                    var entries = LoadEntries();
                    RemoveMissingEntries(entries);
                    if (entries.Count >= MaxEntries)
                    {
                        outcome.rejected++;
                        outcome.errors.Add("图库已达 300 张上限：" + Path.GetFileName(path));
                        continue;
                    }

                    StoryImageEntry entry;
                    string error;
                    if (!ImportOne(path, entries, out entry, out error))
                    {
                        outcome.rejected++;
                        outcome.errors.Add((error ?? "导入失败") + "：" + Path.GetFileName(path));
                        continue;
                    }

                    outcome.imported.Add(CloneEntry(entry));
                }
            }

            return outcome;
        }

        private static bool ImportOne(string sourcePath, List<StoryImageEntry> entries,
            out StoryImageEntry entry, out string error)
        {
            entry = null;
            error = null;
            byte[] sourceBytes;
            try
            {
                sourceBytes = File.ReadAllBytes(sourcePath);
            }
            catch (Exception)
            {
                error = "读取原图失败";
                return false;
            }

            if (sourceBytes.Length <= 0 || sourceBytes.Length > MaxSourceBytes)
            {
                error = "原图超过 30MB 或为空";
                return false;
            }

            byte[] originalPng;
            byte[] thumbPng;
            int width;
            int height;
            if (!TryProcessImages(sourceBytes, out originalPng, out thumbPng, out width, out height, out error))
            {
                return false;
            }

            if (originalPng.Length > MaxProcessedBytes)
            {
                error = "处理后超过 12MB，请缩小图片";
                return false;
            }

            var id = NewId();
            var fileName = id + ".png";
            var thumbName = "tn_" + id + ".png";
            var finalPath = Path.Combine(DataDir, fileName);
            var thumbPath = Path.Combine(DataDir, thumbName);
            try
            {
                Directory.CreateDirectory(DataDir);
                if (!StoryStorage.WriteBytesAtomic(finalPath, originalPng))
                {
                    error = "保存图片失败";
                    return false;
                }

                if (!StoryStorage.WriteBytesAtomic(thumbPath, thumbPng))
                {
                    StoryStorage.TryDelete(finalPath);
                    error = "保存缩略图失败";
                    return false;
                }

                var rawName = Path.GetFileNameWithoutExtension(sourcePath ?? string.Empty);
                var desired = CleanName(rawName);
                var unique = MakeUniqueName(desired, entries, null);
                entry = new StoryImageEntry
                {
                    id = id,
                    name = unique,
                    file = fileName,
                    thumb = thumbName,
                    w = width,
                    h = height,
                    size = originalPng.Length,
                    addedAt = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds
                };
                entries.Add(entry);
                if (!WriteEntries(entries))
                {
                    entries.Remove(entry);
                    StoryStorage.TryDelete(finalPath);
                    StoryStorage.TryDelete(thumbPath);
                    entry = null;
                    error = "写入图片索引失败";
                    return false;
                }

                return true;
            }
            catch (Exception e)
            {
                StoryStorage.TryDelete(finalPath);
                StoryStorage.TryDelete(thumbPath);
                error = "导入异常：" + e.GetType().Name;
                Debug.LogWarning("[StoryImageLibrary] import failed: " + e.Message);
                return false;
            }
        }

        public static bool Rename(string id, string rawNewName, out string error, out string oldName)
        {
            error = null;
            oldName = null;
            if (string.IsNullOrEmpty(id))
            {
                error = "找不到图片";
                return false;
            }

            lock (WriteLock)
            {
                var entries = LoadEntries();
                StoryImageEntry target = null;
                for (var i = 0; i < entries.Count; i++)
                {
                    if (entries[i] != null && entries[i].id == id)
                    {
                        target = entries[i];
                        break;
                    }
                }

                if (target == null)
                {
                    error = "找不到图片";
                    return false;
                }

                var trimmed = (rawNewName ?? string.Empty).Trim();
                if (trimmed.Length == 0)
                {
                    error = "名称不能为空";
                    return false;
                }

                var wanted = CleanName(trimmed);
                if (string.Equals(target.name, wanted, StringComparison.Ordinal))
                {
                    oldName = target.name;
                    return true;
                }

                for (var i = 0; i < entries.Count; i++)
                {
                    var other = entries[i];
                    if (other != null && other.id != id
                        && string.Equals(other.name, wanted, StringComparison.Ordinal))
                    {
                        error = "名称已被其他图片使用：" + wanted;
                        return false;
                    }
                }

                oldName = target.name;
                int storyChanged;
                int progressChanged;
                int theaterChanged;
                string syncError;
                if (!StoryUserStore.TryRenameBackgroundReference(oldName, wanted,
                        out storyChanged, out syncError)
                    || !StoryProgressStore.TryRenameBackgroundReference(oldName, wanted,
                        out progressChanged, out syncError)
                    || !DeskPet.ChatConfigStore.TryRenameMultiTheaterSceneBackground(oldName, wanted,
                        out theaterChanged, out syncError))
                {
                    // 先回滚已经改写的引用，保持“索引旧名 + 引用旧名”，不返回成功。
                    try
                    {
                        int ignored;
                        string ignoredError;
                        StoryUserStore.TryRenameBackgroundReference(wanted, oldName,
                            out ignored, out ignoredError);
                        StoryProgressStore.TryRenameBackgroundReference(wanted, oldName,
                            out ignored, out ignoredError);
                        DeskPet.ChatConfigStore.TryRenameMultiTheaterSceneBackground(wanted, oldName,
                            out ignored, out ignoredError);
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning("[StoryImageLibrary] 引用回滚失败：" + e.Message);
                    }

                    oldName = null;
                    error = "同步图片引用失败：" + (syncError ?? "未知错误");
                    return false;
                }

                target.name = wanted;
                if (!WriteEntries(entries))
                {
                    try
                    {
                        int ignored;
                        string ignoredError;
                        StoryUserStore.TryRenameBackgroundReference(wanted, oldName,
                            out ignored, out ignoredError);
                        StoryProgressStore.TryRenameBackgroundReference(wanted, oldName,
                            out ignored, out ignoredError);
                        DeskPet.ChatConfigStore.TryRenameMultiTheaterSceneBackground(wanted, oldName,
                            out ignored, out ignoredError);
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning("[StoryImageLibrary] 引用回滚失败：" + e.Message);
                    }

                    target.name = oldName;
                    oldName = null;
                    error = "写入图片索引失败";
                    return false;
                }

                return true;
            }
        }

        public static bool Delete(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            lock (WriteLock)
            {
                var entries = LoadEntries();
                StoryImageEntry target = null;
                for (var i = 0; i < entries.Count; i++)
                {
                    if (entries[i] != null && entries[i].id == id)
                    {
                        target = entries[i];
                        break;
                    }
                }

                if (target == null) return false;
                entries.Remove(target);
                if (!WriteEntries(entries))
                {
                    return false;
                }

                DeskPet.ChatConfigStore.ClearMultiTheaterSceneBackground(target.name);
                var path = ResolveEntryPath(target.file);
                var thumb = ResolveEntryPath(target.thumb);
                StoryStorage.TryDelete(path);
                StoryStorage.TryDelete(thumb);
                RemoveFromCache(SceneCache, SceneCacheAge, path);
                RemoveFromCache(ThumbCache, ThumbCacheAge, thumb);
                return true;
            }
        }

        public static bool TryLoadSceneTexture(string name, out Texture2D texture, out string path)
        {
            texture = null;
            path = ResolveFilePath(name);
            if (string.IsNullOrEmpty(path)) return false;
            return TryLoadCached(SceneCache, SceneCacheAge, RetiredSceneTextures, path, MaxCacheEntries, out texture);
        }

        public static bool TryLoadThumbnail(string id, out Texture2D texture)
        {
            texture = null;
            var path = ResolveThumbPathById(id);
            if (string.IsNullOrEmpty(path)) return false;
            return TryLoadCached(ThumbCache, ThumbCacheAge, RetiredThumbTextures, path, MaxCacheEntries, out texture);
        }

        public static void ClearSceneCache()
        {
            ClearCache(SceneCache, SceneCacheAge, RetiredSceneTextures);
        }

        public static void ClearThumbnailCache()
        {
            ClearCache(ThumbCache, ThumbCacheAge, RetiredThumbTextures);
        }

        public static void ClearCaches()
        {
            ClearSceneCache();
            ClearThumbnailCache();
        }

        private static bool TryLoadCached(Dictionary<string, Texture2D> cache, List<string> age,
            List<Texture2D> retired, string path, int limit, out Texture2D texture)
        {
            texture = null;
            if (cache.TryGetValue(path, out texture) && texture != null)
            {
                age.Remove(path);
                age.Add(path);
                return true;
            }

            if (cache.ContainsKey(path))
            {
                cache.Remove(path);
                age.Remove(path);
            }

            if (!File.Exists(path)) return false;
            try
            {
                var info = new FileInfo(path);
                if (info.Length <= 0 || info.Length > MaxSourceBytes) return false;
                var bytes = File.ReadAllBytes(path);
                var loaded = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!loaded.LoadImage(bytes, false) || loaded.width <= 0 || loaded.height <= 0)
                {
                    DestroyObject(loaded);
                    return false;
                }

                loaded.wrapMode = TextureWrapMode.Clamp;
                loaded.filterMode = FilterMode.Bilinear;
                loaded.name = "StoryImage";
                cache[path] = loaded;
                age.Add(path);
                while (age.Count > limit)
                {
                    var oldest = age[0];
                    age.RemoveAt(0);
                    Texture2D old;
                    if (cache.TryGetValue(oldest, out old))
                    {
                        cache.Remove(oldest);
                        // 不销毁仍可能被 UI/当前场景引用的旧纹理；延迟到清理缓存时统一释放。
                        if (old != null && !retired.Contains(old)) retired.Add(old);
                    }
                }

                texture = loaded;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static void ClearCache(Dictionary<string, Texture2D> cache, List<string> age,
            List<Texture2D> retired)
        {
            foreach (var pair in cache)
            {
                if (pair.Value != null) DestroyObject(pair.Value);
            }

            cache.Clear();
            age.Clear();
            for (var i = 0; i < retired.Count; i++)
            {
                if (retired[i] != null) DestroyObject(retired[i]);
            }
            retired.Clear();
        }

        private static void RemoveFromCache(Dictionary<string, Texture2D> cache, List<string> age, string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            Texture2D texture;
            if (cache.TryGetValue(path, out texture))
            {
                cache.Remove(path);
                if (texture != null) DestroyObject(texture);
            }

            age.Remove(path);
        }

        private static string NewId()
        {
            return "img_" + DateTime.UtcNow.Ticks.ToString() + "_"
                + Guid.NewGuid().ToString("N").Substring(0, 8);
        }

        private static string MakeUniqueName(string desired, List<StoryImageEntry> entries, string ignoreId)
        {
            var baseName = CleanName(desired);
            var candidate = baseName;
            var suffix = 2;
            while (NameExists(candidate, entries, ignoreId))
            {
                var tag = " (" + suffix + ")";
                var room = Mathf.Max(1, MaxNameLength - tag.Length);
                var stem = baseName.Length > room ? baseName.Substring(0, room).Trim() : baseName;
                candidate = stem + tag;
                suffix++;
            }

            return candidate;
        }

        private static bool NameExists(string name, List<StoryImageEntry> entries, string ignoreId)
        {
            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (entry == null) continue;
                if (!string.IsNullOrEmpty(ignoreId) && entry.id == ignoreId) continue;
                if (string.Equals(entry.name, name, StringComparison.Ordinal)) return true;
            }

            return false;
        }

        private static bool TryProcessImages(byte[] bytes, out byte[] originalPng, out byte[] thumbPng,
            out int width, out int height, out string error)
        {
            originalPng = null;
            thumbPng = null;
            width = 0;
            height = 0;
            error = null;
            Texture2D source = null;
            Texture2D resized = null;
            Texture2D thumb = null;
            try
            {
                source = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!source.LoadImage(bytes, false))
                {
                    error = "图片无法解码";
                    return false;
                }

                width = source.width;
                height = source.height;
                if (width <= 0 || height <= 0)
                {
                    error = "图片尺寸无效";
                    return false;
                }

                resized = ResizeTexture(source, MaxSourceDimension);
                originalPng = resized.EncodeToPNG();
                if (originalPng == null || originalPng.Length == 0)
                {
                    error = "图片编码失败";
                    return false;
                }

                thumb = ResizeTexture(resized, ThumbnailMaxDimension);
                thumbPng = thumb.EncodeToPNG();
                if (thumbPng == null || thumbPng.Length == 0)
                {
                    error = "缩略图编码失败";
                    return false;
                }

                width = resized.width;
                height = resized.height;
                return true;
            }
            catch (Exception)
            {
                error = "图片处理失败";
                return false;
            }
            finally
            {
                if (source != null) DestroyObject(source);
                if (resized != null) DestroyObject(resized);
                if (thumb != null) DestroyObject(thumb);
            }
        }

        private static Texture2D ResizeTexture(Texture2D source, int maxSide)
        {
            var width = source.width;
            var height = source.height;
            var scale = Mathf.Min(1f, maxSide / (float)Mathf.Max(width, height));
            var outW = Mathf.Max(1, Mathf.RoundToInt(width * scale));
            var outH = Mathf.Max(1, Mathf.RoundToInt(height * scale));
            var output = new Texture2D(outW, outH, TextureFormat.RGBA32, false);
            if (outW == width && outH == height)
            {
                output.SetPixels32(source.GetPixels32());
            }
            else
            {
                var pixels = new Color32[outW * outH];
                for (var y = 0; y < outH; y++)
                {
                    var v = outH > 1 ? y / (float)(outH - 1) : 0f;
                    for (var x = 0; x < outW; x++)
                    {
                        var u = outW > 1 ? x / (float)(outW - 1) : 0f;
                        pixels[(y * outW) + x] = source.GetPixelBilinear(u, v);
                    }
                }

                output.SetPixels32(pixels);
            }

            output.Apply(false, false);
            return output;
        }

        private static List<StoryImageEntry> LoadEntries()
        {
            var main = TryReadEntries(IndexPath);
            if (main != null) return ReconcileEntries(main);
            var backup = TryReadEntries(IndexPath + ".bak");
            if (backup != null)
            {
                try
                {
                    var bytes = File.ReadAllBytes(IndexPath + ".bak");
                    StoryStorage.WriteBytesAtomic(IndexPath, bytes);
                }
                catch (Exception)
                {
                    // 主索引修复失败仍使用备份内容
                }

                return ReconcileEntries(backup);
            }

            var orphan = ScanOrphanEntries();
            if (orphan.Count > 0)
            {
                WriteEntries(orphan);
                return orphan;
            }

            return new List<StoryImageEntry>();
        }

        private static List<StoryImageEntry> ReconcileEntries(List<StoryImageEntry> entries)
        {
            var before = entries.Count;
            RemoveMissingEntries(entries);
            var changed = entries.Count != before;
            if (entries.Count == 0)
            {
                var orphan = ScanOrphanEntries();
                if (orphan.Count > 0)
                {
                    WriteEntries(orphan);
                    return orphan;
                }
            }

            if (changed) WriteEntries(entries);
            return entries;
        }

        private static List<StoryImageEntry> ScanOrphanEntries()
        {
            var result = new List<StoryImageEntry>();
            try
            {
                if (!Directory.Exists(DataDir)) return result;
                var files = Directory.GetFiles(DataDir, "img_*.png");
                Array.Sort(files, StringComparer.Ordinal);
                for (var i = 0; i < files.Length && i < MaxEntries; i++)
                {
                    var file = Path.GetFileName(files[i]);
                    if (file.StartsWith("tn_", StringComparison.OrdinalIgnoreCase)) continue;
                    var id = Path.GetFileNameWithoutExtension(file);
                    if (string.IsNullOrEmpty(id)) continue;
                    var full = files[i];
                    var w = 0;
                    var h = 0;
                    try
                    {
                        var bytes = File.ReadAllBytes(full);
                        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                        if (tex.LoadImage(bytes, false))
                        {
                            w = tex.width;
                            h = tex.height;
                        }

                        DestroyObject(tex);
                    }
                    catch (Exception)
                    {
                        // 尺寸读取失败仍保留文件条目
                    }

                    var thumb = "tn_" + id + ".png";
                    var size = new FileInfo(full).Length;
                    var mtime = File.GetLastWriteTimeUtc(full);
                    result.Add(new StoryImageEntry
                    {
                        id = id, name = CleanName(id), file = file, thumb = thumb,
                        w = w, h = h, size = size,
                        addedAt = (long)(mtime - new DateTime(1970, 1, 1)).TotalSeconds
                    });
                }
            }
            catch (Exception)
            {
                return result;
            }

            return result;
        }

        private static List<StoryImageEntry> TryReadEntries(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                var text = File.ReadAllText(path, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(text)) return null;
                text = text.Trim();
                string json;
                if (text.StartsWith("[", StringComparison.Ordinal))
                {
                    json = "{\"items\":" + text + "}";
                }
                else
                {
                    json = text;
                }

                var dto = JsonUtility.FromJson<StoryImageIndexDto>(json);
                if (dto == null) return null;
                var list = dto.items ?? new List<StoryImageEntry>();
                var result = new List<StoryImageEntry>();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                for (var i = 0; i < list.Count; i++)
                {
                    var entry = list[i];
                    if (entry == null || string.IsNullOrEmpty(entry.id)
                        || string.IsNullOrEmpty(entry.name)
                        || !IsSafeFile(entry.file) || !IsSafeFile(entry.thumb)
                        || !seen.Add(entry.id))
                    {
                        continue;
                    }

                    entry.name = CleanName(entry.name);
                    result.Add(entry);
                }

                return result;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static bool WriteEntries(List<StoryImageEntry> entries)
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                var sb = new StringBuilder();
                sb.Append("[\n");
                for (var i = 0; i < entries.Count; i++)
                {
                    if (entries[i] == null) continue;
                    if (sb.Length > 2) sb.Append(",\n");
                    sb.Append("  ").Append(JsonUtility.ToJson(entries[i]));
                }

                sb.Append("\n]\n");
                var bytes = new UTF8Encoding(false).GetBytes(sb.ToString());
                var previous = File.Exists(IndexPath) ? File.ReadAllBytes(IndexPath) : null;
                if (!StoryStorage.WriteBytesAtomic(IndexPath, bytes)) return false;
                if (!StoryStorage.WriteBytesAtomic(IndexPath + ".bak", bytes))
                {
                    if (previous != null) StoryStorage.WriteBytesAtomic(IndexPath, previous);
                    else StoryStorage.TryDelete(IndexPath);
                    Debug.LogWarning("[StoryImageLibrary] 写入索引备份失败");
                    return false;
                }
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[StoryImageLibrary] 写入索引失败：" + e.GetType().Name + ": " + e.Message);
                return false;
            }
        }

        private static void RemoveMissingEntries(List<StoryImageEntry> entries)
        {
            for (var i = entries.Count - 1; i >= 0; i--)
            {
                var entry = entries[i];
                var path = entry != null ? ResolveEntryPath(entry.file) : null;
                if (entry == null || string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    entries.RemoveAt(i);
                }
            }
        }

        private static bool IsSafeFile(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return false;
            if (fileName == "." || fileName == "..") return false;
            if (fileName.IndexOf('/') >= 0 || fileName.IndexOf('\\') >= 0) return false;
            return fileName.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
        }

        private static string ResolveEntryPath(string fileName)
        {
            if (!IsSafeFile(fileName)) return null;
            try
            {
                var dir = Path.GetFullPath(DataDir);
                var full = Path.GetFullPath(Path.Combine(dir, fileName));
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

        private static StoryImageEntry CloneEntry(StoryImageEntry source)
        {
            return new StoryImageEntry
            {
                id = source.id, name = source.name, file = source.file, thumb = source.thumb,
                w = source.w, h = source.h, size = source.size, addedAt = source.addedAt
            };
        }

        private static void DestroyObject(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
            else UnityEngine.Object.DestroyImmediate(obj);
        }
    }
}
