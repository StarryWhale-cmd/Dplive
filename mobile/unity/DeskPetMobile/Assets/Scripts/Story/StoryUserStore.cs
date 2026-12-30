using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace DeskPet.Story
{
    public sealed class UserStory
    {
        public string Id = string.Empty;
        public string Title = string.Empty;
        public string Json = string.Empty;
        public long UpdatedAt;
        public StoryBook Book;
    }

    [Serializable]
    internal sealed class UserStoryRecordDto
    {
        public string id = string.Empty;
        public string title = string.Empty;
        public string json = string.Empty;
        public long updatedAt;
    }

    [Serializable]
    internal sealed class UserStoryFileDto
    {
        public int version = 1;
        public List<UserStoryRecordDto> stories = new List<UserStoryRecordDto>();
    }

    /// <summary>
    /// 用户导入剧情独立存储：persistentDataPath/story/user-stories.json。
    /// 内置 StreamingAssets/stories.json 只读；用户故事按 id 隔离，原子写 + .bak + 宽容读。
    /// 删除用户故事时一并清理其自定义背景与进度。
    /// </summary>
    public static class StoryUserStore
    {
        public static string FilePath
        {
            get { return StoryStorage.UserStoriesPath; }
        }

        public static List<UserStory> LoadAll()
        {
            var file = LoadDtoFile();
            var result = new List<UserStory>();
            if (file == null || file.stories == null)
            {
                return result;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var dto in file.stories)
            {
                if (dto == null)
                {
                    continue;
                }

                var id = (dto.id ?? string.Empty).Trim();
                if (id.Length == 0
                    || string.Equals(id, StoryLibraryConstants.BuiltinId, StringComparison.Ordinal)
                    || !seen.Add(id))
                {
                    continue;
                }

                StoryBook book;
                try
                {
                    book = StoryBook.Parse(dto.json ?? string.Empty);
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[StoryUserStore] 跳过损坏的用户故事 id=" + id
                        + "：" + e.GetType().Name + ": " + e.Message);
                    continue;
                }

                if (book == null || book.Count == 0)
                {
                    continue;
                }

                var title = (dto.title ?? string.Empty).Trim();
                if (title.Length == 0)
                {
                    title = id;
                }

                book.Id = id;
                book.Title = title;
                result.Add(new UserStory
                {
                    Id = id,
                    Title = title,
                    Json = dto.json ?? string.Empty,
                    UpdatedAt = dto.updatedAt,
                    Book = book
                });
            }

            return result;
        }

        public static UserStory Find(string storyId)
        {
            if (string.IsNullOrEmpty(storyId)
                || string.Equals(storyId, StoryLibraryConstants.BuiltinId, StringComparison.Ordinal))
            {
                return null;
            }

            var all = LoadAll();
            for (var i = 0; i < all.Count; i++)
            {
                if (string.Equals(all[i].Id, storyId, StringComparison.Ordinal))
                {
                    return all[i];
                }
            }

            return null;
        }

        public static StoryImportAudit AuditImport(string content)
        {
            var audit = StoryImportValidator.AuditText(content);
            if (audit.Status != StoryImportAuditStatus.New)
            {
                return audit;
            }

            var existing = Find(audit.Id);
            if (existing != null)
            {
                audit.Status = StoryImportAuditStatus.OverwriteUserStory;
                audit.Message = "已存在同 id 的用户故事《" + existing.Title + "》，确认后覆盖";
            }

            return audit;
        }

        public static StoryImportResult CommitImport(StoryImportAudit audit)
        {
            if (audit == null)
            {
                return StoryImportResult.Invalid;
            }

            if (audit.Status == StoryImportAuditStatus.ConflictBuiltin)
            {
                return StoryImportResult.ConflictBuiltin;
            }

            if (audit.Status == StoryImportAuditStatus.Invalid
                || audit.Status == StoryImportAuditStatus.OverwriteUserStory
                    && string.IsNullOrEmpty(audit.NormalizedJson))
            {
                return StoryImportResult.Invalid;
            }

            var id = audit.Id;
            if (string.IsNullOrEmpty(id)
                || string.Equals(id, StoryLibraryConstants.BuiltinId, StringComparison.Ordinal))
            {
                return StoryImportResult.ConflictBuiltin;
            }

            var file = LoadDtoFile() ?? new UserStoryFileDto();
            if (file.stories == null)
            {
                file.stories = new List<UserStoryRecordDto>();
            }

            var now = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds;
            var existingIndex = -1;
            for (var i = 0; i < file.stories.Count; i++)
            {
                var item = file.stories[i];
                if (item != null && string.Equals(item.id, id, StringComparison.Ordinal))
                {
                    existingIndex = i;
                    break;
                }
            }

            var dto = new UserStoryRecordDto
            {
                id = id,
                title = audit.Title,
                json = audit.NormalizedJson,
                updatedAt = now
            };
            var overwritten = existingIndex >= 0;
            if (overwritten)
            {
                file.stories[existingIndex] = dto;
            }
            else
            {
                file.stories.Add(dto);
            }

            file.version = 1;
            if (!SaveDtoFile(file))
            {
                return StoryImportResult.WriteFailed;
            }

            return overwritten ? StoryImportResult.Overwritten : StoryImportResult.Imported;
        }

        public static bool Delete(string storyId)
        {
            if (string.IsNullOrEmpty(storyId)
                || string.Equals(storyId, StoryLibraryConstants.BuiltinId, StringComparison.Ordinal))
            {
                return false;
            }

            var file = LoadDtoFile() ?? new UserStoryFileDto();
            if (file.stories == null)
            {
                return false;
            }

            var removed = file.stories.RemoveAll(item =>
                item != null && string.Equals(item.id, storyId, StringComparison.Ordinal)) > 0;
            if (!removed)
            {
                return false;
            }

            if (!SaveDtoFile(file, true))
            {
                return false;
            }

            StoryBackgroundStore.DeleteStory(storyId);
            StoryProgressStore.DeleteStory(storyId);
            return true;
        }

        /// <summary>图片改名时同步所有用户故事节点 bg 旧名→新名（内置只读不改）。</summary>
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

            var file = LoadDtoFile();
            if (file == null || file.stories == null) return true;
            var now = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds;
            for (var i = 0; i < file.stories.Count; i++)
            {
                var dto = file.stories[i];
                if (dto == null || string.IsNullOrEmpty(dto.json)) continue;
                StoryBook book;
                try
                {
                    book = StoryBook.Parse(dto.json);
                }
                catch (Exception)
                {
                    continue;
                }

                if (book == null) continue;
                var storyChanged = 0;
                for (var c = 0; c < book.ChapterOrder.Count; c++)
                {
                    var chapter = book.GetChapter(book.ChapterOrder[c]);
                    if (chapter == null) continue;
                    for (var n = 0; n < chapter.NodeOrder.Count; n++)
                    {
                        var node = chapter.GetNode(chapter.NodeOrder[n]);
                        if (node != null && node.HasBg
                            && string.Equals(node.Bg ?? string.Empty, oldName, StringComparison.Ordinal))
                        {
                            node.Bg = newName;
                            storyChanged++;
                        }
                    }
                }

                if (storyChanged > 0)
                {
                    dto.json = StoryJson.Serialize(book, dto.id, dto.title);
                    dto.updatedAt = now;
                    changed += storyChanged;
                }
            }

            if (changed > 0)
            {
                file.version = 1;
                if (!SaveDtoFile(file))
                {
                    changed = 0;
                    error = "写入用户故事失败";
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// 工作台保存单章用户故事：updateStoryId 非空且存在时原地更新并保留 storyId/chapterId；
        /// 否则创建全新单章故事（唯一 id，章节 ch1）。不修改其他故事/进度/图片库。
        /// </summary>
        public static bool SaveWorkbenchChapter(string updateStoryId, string title, StoryChapter chapter,
            out string savedStoryId, out string savedChapterId, out string error)
        {
            savedStoryId = string.Empty;
            savedChapterId = string.Empty;
            error = string.Empty;
            if (chapter == null)
            {
                error = "章节为空";
                return false;
            }

            var cleanTitle = string.IsNullOrWhiteSpace(title)
                ? StoryImportValidator.DefaultChapterTitle : title.Trim();
            if (cleanTitle.Length > StoryImportValidator.MaxTitleLength)
            {
                error = "标题过长（上限 " + StoryImportValidator.MaxTitleLength + " 字）";
                return false;
            }

            var file = LoadDtoFile() ?? new UserStoryFileDto();
            if (file.stories == null) file.stories = new List<UserStoryRecordDto>();
            var now = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds;

            var updateIndex = -1;
            if (!string.IsNullOrEmpty(updateStoryId)
                && !string.Equals(updateStoryId, StoryLibraryConstants.BuiltinId, StringComparison.Ordinal))
            {
                for (var i = 0; i < file.stories.Count; i++)
                {
                    if (file.stories[i] != null
                        && string.Equals(file.stories[i].id, updateStoryId, StringComparison.Ordinal))
                    {
                        updateIndex = i;
                        break;
                    }
                }
                if (updateIndex < 0)
                {
                    error = "找不到要更新的用户故事：" + updateStoryId;
                    return false;
                }
            }

            string storyId;
            string chapterId;
            if (updateIndex >= 0)
            {
                storyId = updateStoryId;
                var existing = file.stories[updateIndex];
                StoryBook existingBook = null;
                try
                {
                    existingBook = StoryBook.Parse(existing.json ?? string.Empty);
                }
                catch (Exception) { /* 旧记录损坏时按单章 ch1 重建 */ }
                chapterId = existingBook != null && existingBook.ChapterOrder.Count > 0
                    ? existingBook.ChapterOrder[0] : (string.IsNullOrEmpty(chapter.Id) ? "ch1" : chapter.Id);
            }
            else
            {
                var baseId = "user-wb-" + DateTime.UtcNow.Ticks.ToString("x");
                storyId = baseId;
                var suffix = 1;
                while (StoryIdExists(file, storyId)
                    || string.Equals(storyId, StoryLibraryConstants.BuiltinId, StringComparison.Ordinal))
                {
                    storyId = baseId + "-" + suffix.ToString();
                    suffix++;
                }
                chapterId = string.IsNullOrEmpty(chapter.Id) ? "ch1" : chapter.Id;
            }

            chapter.Id = chapterId;
            chapter.Title = cleanTitle;
            var book = new StoryBook
            {
                Id = storyId,
                Title = cleanTitle
            };
            book.Chapters[chapter.Id] = chapter;
            book.ChapterOrder.Add(chapter.Id);
            var json = StoryJson.Serialize(book, storyId, cleanTitle);
            var dto = new UserStoryRecordDto
            {
                id = storyId,
                title = cleanTitle,
                json = json,
                updatedAt = now
            };

            if (updateIndex >= 0) file.stories[updateIndex] = dto;
            else file.stories.Add(dto);
            file.version = 1;
            if (!SaveDtoFile(file))
            {
                error = "写入用户故事失败";
                return false;
            }

            savedStoryId = storyId;
            savedChapterId = chapter.Id;
            return true;
        }

        private static bool StoryIdExists(UserStoryFileDto file, string storyId)
        {
            if (file == null || file.stories == null) return false;
            for (var i = 0; i < file.stories.Count; i++)
            {
                if (file.stories[i] != null
                    && string.Equals(file.stories[i].id, storyId, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        private static UserStoryFileDto LoadDtoFile()
        {
            var file = TryReadFile(FilePath);
            if (file != null)
            {
                return file;
            }

            var backup = FilePath + ".bak";
            file = TryReadFile(backup);
            if (file != null)
            {
                var bytes = TryReadBytes(backup);
                if (bytes != null)
                {
                    StoryStorage.WriteBytesAtomic(FilePath, bytes);
                }

                return file;
            }

            return new UserStoryFileDto();
        }

        private static UserStoryFileDto TryReadFile(string path)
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

                var file = JsonUtility.FromJson<UserStoryFileDto>(json);
                if (file == null)
                {
                    return null;
                }

                if (file.stories == null)
                {
                    file.stories = new List<UserStoryRecordDto>();
                }

                return file;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[StoryUserStore] 读取用户故事失败："
                    + e.GetType().Name + ": " + e.Message);
                return null;
            }
        }

        private static byte[] TryReadBytes(string path)
        {
            try
            {
                return File.Exists(path) ? File.ReadAllBytes(path) : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static bool SaveDtoFile(UserStoryFileDto file, bool allowEmptyDelete = false)
        {
            try
            {
                if (allowEmptyDelete && (file.stories == null || file.stories.Count == 0))
                {
                    StoryStorage.TryDelete(FilePath);
                    StoryStorage.TryDelete(FilePath + ".bak");
                    StoryStorage.TryDelete(FilePath + ".tmp");
                    return true;
                }

                var json = JsonUtility.ToJson(file, true);
                var bytes = new UTF8Encoding(false).GetBytes(json);
                if (!StoryStorage.WriteBytesAtomic(FilePath, bytes))
                {
                    return false;
                }

                StoryStorage.WriteBytesAtomic(FilePath + ".bak", bytes);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[StoryUserStore] 写入用户故事失败："
                    + e.GetType().Name + ": " + e.Message);
                return false;
            }
        }
    }
}
