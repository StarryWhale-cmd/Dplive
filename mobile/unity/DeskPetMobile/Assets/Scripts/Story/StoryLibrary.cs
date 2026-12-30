using System;
using System.Collections;
using System.Collections.Generic;

namespace DeskPet.Story
{
    public static class StoryLibraryConstants
    {
        public const string BuiltinId = "builtin";
        public const string BuiltinTitle = "内置剧情";
    }

    public sealed class StoryEntry
    {
        public string Id = string.Empty;
        public string Title = string.Empty;
        public bool IsBuiltin;
        public StoryBook Book;
    }

    public sealed class StoryChapterRef
    {
        public string StoryId = string.Empty;
        public string StoryTitle = string.Empty;
        public bool IsBuiltin;
        public string ChapterId = string.Empty;
        public StoryChapter Chapter;
    }

    /// <summary>内置 stories.json + 用户导入故事合并视图；章节按内置优先、用户按导入顺序排列。</summary>
    public sealed class StoryLibrary
    {
        public StoryBook Builtin;
        public readonly List<StoryEntry> Stories = new List<StoryEntry>();
        public readonly List<StoryChapterRef> Chapters = new List<StoryChapterRef>();

        public static StoryLibrary Build(StoryBook builtin, List<UserStory> users)
        {
            var library = new StoryLibrary();
            library.Builtin = builtin;
            if (builtin == null)
            {
                return library;
            }

            builtin.Id = StoryLibraryConstants.BuiltinId;
            if (string.IsNullOrEmpty(builtin.Title))
            {
                builtin.Title = StoryLibraryConstants.BuiltinTitle;
            }

            AddBook(library, builtin, StoryLibraryConstants.BuiltinId, builtin.Title, true);
            if (users != null)
            {
                for (var i = 0; i < users.Count; i++)
                {
                    var item = users[i];
                    if (item == null || item.Book == null
                        || string.Equals(item.Id, StoryLibraryConstants.BuiltinId, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    item.Book.Id = item.Id;
                    item.Book.Title = item.Title;
                    AddBook(library, item.Book, item.Id, item.Title, false);
                }
            }

            return library;
        }

        private static void AddBook(StoryLibrary library, StoryBook book, string id, string title, bool isBuiltin)
        {
            var entry = new StoryEntry
            {
                Id = id,
                Title = title,
                IsBuiltin = isBuiltin,
                Book = book
            };
            library.Stories.Add(entry);
            for (var i = 0; i < book.ChapterOrder.Count; i++)
            {
                var chapter = book.GetChapter(book.ChapterOrder[i]);
                if (chapter == null)
                {
                    continue;
                }

                library.Chapters.Add(new StoryChapterRef
                {
                    StoryId = id,
                    StoryTitle = title,
                    IsBuiltin = isBuiltin,
                    ChapterId = chapter.Id,
                    Chapter = chapter
                });
            }
        }

        public static IEnumerator LoadRoutine(Action<StoryLibrary> onDone, Action<string> onError)
        {
            StoryBook builtin = null;
            string error = null;
            yield return StoryDataLoader.LoadRoutine(
                book => builtin = book,
                message => error = message);
            if (builtin == null)
            {
                onError?.Invoke(error ?? "未知错误");
                yield break;
            }

            List<UserStory> users;
            try
            {
                users = StoryUserStore.LoadAll();
            }
            catch (Exception e)
            {
                // 用户故事文件损坏不能挡住内置剧情
                UnityEngine.Debug.LogWarning("[StoryLibrary] 读取用户故事失败，仅加载内置："
                    + e.GetType().Name + ": " + e.Message);
                users = new List<UserStory>();
            }

            onDone?.Invoke(Build(builtin, users));
        }

        public StoryEntry FindStory(string storyId)
        {
            for (var i = 0; i < Stories.Count; i++)
            {
                if (string.Equals(Stories[i].Id, storyId, StringComparison.Ordinal))
                {
                    return Stories[i];
                }
            }

            return null;
        }

        public StoryChapterRef FindChapter(string storyId, string chapterId)
        {
            for (var i = 0; i < Chapters.Count; i++)
            {
                var item = Chapters[i];
                if (string.Equals(item.StoryId, storyId, StringComparison.Ordinal)
                    && string.Equals(item.ChapterId, chapterId, StringComparison.Ordinal))
                {
                    return item;
                }
            }

            return null;
        }

        public StoryChapterRef FindChapterAnyStory(string chapterId)
        {
            if (string.IsNullOrEmpty(chapterId))
            {
                return null;
            }

            for (var i = 0; i < Chapters.Count; i++)
            {
                if (string.Equals(Chapters[i].ChapterId, chapterId, StringComparison.Ordinal))
                {
                    return Chapters[i];
                }
            }

            return null;
        }

        public int IndexOf(string storyId, string chapterId)
        {
            for (var i = 0; i < Chapters.Count; i++)
            {
                if (string.Equals(Chapters[i].StoryId, storyId, StringComparison.Ordinal)
                    && string.Equals(Chapters[i].ChapterId, chapterId, StringComparison.Ordinal))
                {
                    return i;
                }
            }

            return -1;
        }

        public StoryChapterRef FirstChapter
        {
            get { return Chapters.Count > 0 ? Chapters[0] : null; }
        }

        public StoryChapterRef FirstChapterOfStory(string storyId)
        {
            for (var i = 0; i < Chapters.Count; i++)
            {
                if (string.Equals(Chapters[i].StoryId, storyId, StringComparison.Ordinal))
                {
                    return Chapters[i];
                }
            }

            return null;
        }
    }
}
