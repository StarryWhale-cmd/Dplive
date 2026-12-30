using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace DeskPet.Story
{
    [Serializable]
    public sealed class StoryLogEntry
    {
        public string kind = string.Empty;
        public string node = string.Empty;
        public int page;
        public int total;
        public string text = string.Empty;
        public string ending = string.Empty;
        public string title = string.Empty;
    }

    /// <summary>单章进度（按 storyId + chapterId 存，旧存档缺 storyId 按内置剧情兼容）。</summary>
    [Serializable]
    public sealed class StoryProgressEntry
    {
        public string storyId = string.Empty;
        public string chapter = string.Empty;
        public string node = string.Empty;
        public int page;
        public int score;
        public bool done;
        public string ending = string.Empty;
        public string updatedAt = string.Empty;
        public bool hasExpr;
        public string expr = string.Empty;
        public bool hasBg;
        public string bg = string.Empty;
        public List<StoryLogEntry> log = new List<StoryLogEntry>();
    }

    [Serializable]
    internal sealed class StoryProgressFile
    {
        public List<StoryProgressEntry> entries = new List<StoryProgressEntry>();
    }

    /// <summary>
    /// 剧情存档：Application.persistentDataPath/storyProgress.json（沿用旧路径）。
    /// 进度键 = storyId + chapterId，避免用户故事与内置章节同 id 串档；旧条目缺 storyId 视作 builtin。
    /// </summary>
    public static class StoryProgressStore
    {
        private static string _filePathOverride;

        public static string FilePath
        {
            get
            {
                return string.IsNullOrEmpty(_filePathOverride)
                    ? Path.Combine(Application.persistentDataPath, "storyProgress.json")
                    : _filePathOverride;
            }
        }

        public static void SetFilePathForTest(string path)
        {
            _filePathOverride = path;
        }

        public static void ResetFilePathForTest()
        {
            _filePathOverride = null;
        }

        public static StoryProgressEntry Load(string chapterId)
        {
            return Load(StoryLibraryConstants.BuiltinId, chapterId);
        }

        public static StoryProgressEntry Load(string storyId, string chapterId)
        {
            if (string.IsNullOrEmpty(chapterId))
            {
                return null;
            }

            var normalizedStory = NormalizeStoryId(storyId);
            var file = ReadFile();
            if (file == null)
            {
                return null;
            }

            foreach (var entry in file.entries)
            {
                if (entry != null
                    && entry.chapter == chapterId
                    && NormalizeStoryId(entry.storyId) == normalizedStory)
                {
                    if (entry.log == null) entry.log = new List<StoryLogEntry>();
                    return entry;
                }
            }

            return null;
        }

        public static void Save(StoryProgressEntry entry)
        {
            if (entry == null || string.IsNullOrEmpty(entry.chapter))
            {
                return;
            }

            entry.storyId = NormalizeStoryId(entry.storyId);
            if (entry.log == null) entry.log = new List<StoryLogEntry>();
            entry.updatedAt = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss");

            var file = ReadFile() ?? new StoryProgressFile();
            var replaced = false;

            for (var i = 0; i < file.entries.Count; i++)
            {
                var item = file.entries[i];
                if (item != null
                    && item.chapter == entry.chapter
                    && NormalizeStoryId(item.storyId) == entry.storyId)
                {
                    file.entries[i] = entry;
                    replaced = true;
                    break;
                }
            }

            if (!replaced)
            {
                file.entries.Add(entry);
            }

            WriteFile(file);
        }

        public static void DeleteStory(string storyId)
        {
            if (string.IsNullOrEmpty(storyId)
                || string.Equals(storyId, StoryLibraryConstants.BuiltinId, StringComparison.Ordinal))
            {
                return;
            }

            var file = ReadFile();
            if (file == null || file.entries == null)
            {
                return;
            }

            var removed = file.entries.RemoveAll(entry =>
                entry != null && NormalizeStoryId(entry.storyId) == storyId) > 0;
            if (removed)
            {
                WriteFile(file);
            }
        }

        public static void DeleteChapter(string storyId, string chapterId)
        {
            if (string.IsNullOrEmpty(chapterId)) return;
            var normalizedStory = NormalizeStoryId(storyId);
            var file = ReadFile();
            if (file == null || file.entries == null) return;
            var removed = file.entries.RemoveAll(entry => entry != null
                && entry.chapter == chapterId
                && NormalizeStoryId(entry.storyId) == normalizedStory) > 0;
            if (removed) WriteFile(file);
        }

        public static int RenameBackgroundReference(string oldName, string newName)
        {
            int changed;
            string error;
            TryRenameBackgroundReference(oldName, newName, out changed, out error);
            return changed;
        }

        public static bool TryRenameBackgroundReference(string oldName, string newName,
            out int changed, out string error)
        {
            changed = 0;
            error = null;
            if (string.IsNullOrEmpty(oldName) || string.IsNullOrEmpty(newName)
                || string.Equals(oldName, newName, StringComparison.Ordinal))
            {
                return true;
            }

            var file = ReadFile();
            if (file == null || file.entries == null) return true;
            for (var i = 0; i < file.entries.Count; i++)
            {
                var entry = file.entries[i];
                if (entry != null && string.Equals(entry.bg ?? string.Empty, oldName, StringComparison.Ordinal))
                {
                    entry.bg = newName;
                    changed++;
                }
            }

            if (changed > 0 && !WriteFileChecked(file, out error))
            {
                changed = 0;
                return false;
            }

            return true;
        }

        private static bool WriteFileChecked(StoryProgressFile file, out string error)
        {
            error = null;
            try
            {
                var dir = Path.GetDirectoryName(FilePath);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                var bytes = new UTF8Encoding(false).GetBytes(JsonUtility.ToJson(file, true));
                if (!StoryStorage.WriteBytesAtomic(FilePath, bytes))
                {
                    error = "写存档失败";
                    Debug.LogWarning("[StoryProgressStore] 写存档失败");
                    return false;
                }
                return true;
            }
            catch (Exception e)
            {
                error = e.Message;
                Debug.LogWarning("[StoryProgressStore] 写存档失败：" + e.Message);
                return false;
            }
        }

        public static void Clear()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    File.Delete(FilePath);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[StoryProgressStore] 删存档失败：" + e.Message);
            }
        }

        private static string NormalizeStoryId(string storyId)
        {
            return string.IsNullOrEmpty(storyId) ? StoryLibraryConstants.BuiltinId : storyId;
        }

        private static void WriteFile(StoryProgressFile file)
        {
            try
            {
                var dir = Path.GetDirectoryName(FilePath);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                var bytes = new UTF8Encoding(false).GetBytes(JsonUtility.ToJson(file, true));
                if (!StoryStorage.WriteBytesAtomic(FilePath, bytes))
                {
                    Debug.LogWarning("[StoryProgressStore] 写存档失败");
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[StoryProgressStore] 写存档失败：" + e.Message);
            }
        }

        private static StoryProgressFile ReadFile()
        {
            try
            {
                if (!File.Exists(FilePath))
                {
                    return null;
                }

                var json = File.ReadAllText(FilePath, Encoding.UTF8);
                if (string.IsNullOrEmpty(json))
                {
                    return null;
                }

                var file = JsonUtility.FromJson<StoryProgressFile>(json);
                if (file != null && file.entries == null)
                {
                    file.entries = new List<StoryProgressEntry>();
                }

                return file;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[StoryProgressStore] 读存档失败：" + e.Message);
                return null;
            }
        }
    }
}
