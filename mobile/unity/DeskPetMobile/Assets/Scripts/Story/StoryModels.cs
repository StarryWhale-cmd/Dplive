using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace DeskPet.Story
{
    /// <summary>一个选项。</summary>
    public sealed class StoryChoice
    {
        public string Label = string.Empty;
        public int Bond;
        public string Expr = string.Empty;
        public string Say = string.Empty;

        /// <summary>下一个节点 id，或 "end" / "end:结局id"。</summary>
        public string Next = string.Empty;
    }

    public sealed class StoryNode
    {
        public string Id = string.Empty;
        public string Text = string.Empty;
        public readonly List<string> Pages = new List<string>();
        public readonly List<StoryChoice> Choices = new List<StoryChoice>();
        public bool HasExpr;
        public string Expr = string.Empty;
        public bool HasBg;
        public string Bg = string.Empty;
        public bool HasNext;
        public string Next = string.Empty;

        public string[] GetPages()
        {
            if (Pages.Count == 0)
            {
                return new[] { Text ?? string.Empty };
            }

            return Pages.ToArray();
        }

        public void SetPages(IEnumerable<string> pages)
        {
            Pages.Clear();
            if (pages != null)
            {
                foreach (var page in pages)
                {
                    Pages.Add(page ?? string.Empty);
                }
            }

            if (Pages.Count == 0)
            {
                Pages.Add(string.Empty);
            }

            Text = Pages.Count == 1 ? Pages[0] : string.Join("\n", Pages.ToArray());
        }
    }

    public sealed class StoryEnding
    {
        public string Id = string.Empty;
        public string Title = string.Empty;
        public string Text = string.Empty;
        public string Expr = string.Empty;
        public string Say = string.Empty;
    }

    public sealed class StoryChapter
    {
        public string Id = string.Empty;
        public string Title = string.Empty;
        public string Start = string.Empty;
        public bool HasGoodAt = true;
        public int GoodAt = 9;
        public readonly Dictionary<string, StoryNode> Nodes = new Dictionary<string, StoryNode>(StringComparer.Ordinal);
        public readonly Dictionary<string, StoryEnding> Endings = new Dictionary<string, StoryEnding>(StringComparer.Ordinal);

        /// <summary>节点顺序（只用于「第 x / n 段」显示和回归测试）。</summary>
        public readonly List<string> NodeOrder = new List<string>();

        public StoryNode GetNode(string id)
        {
            StoryNode node;
            return !string.IsNullOrEmpty(id) && Nodes.TryGetValue(id, out node) ? node : null;
        }

        public StoryEnding GetEnding(string id)
        {
            StoryEnding ending;
            return !string.IsNullOrEmpty(id) && Endings.TryGetValue(id, out ending) ? ending : null;
        }

        public string StartNodeId
        {
            get
            {
                if (!string.IsNullOrEmpty(Start) && Nodes.ContainsKey(Start))
                {
                    return Start;
                }

                return NodeOrder.Count > 0 ? NodeOrder[0] : string.Empty;
            }
        }
    }

    /// <summary>整本剧情：chapters → nodes / choices / endings。</summary>
    public sealed class StoryBook
    {
        public string Id = string.Empty;
        public string Title = string.Empty;

        public readonly Dictionary<string, StoryChapter> Chapters =
            new Dictionary<string, StoryChapter>(StringComparer.Ordinal);

        public readonly List<string> ChapterOrder = new List<string>();

        public int Count
        {
            get { return Chapters.Count; }
        }

        public StoryChapter GetChapter(string id)
        {
            StoryChapter chapter;
            return !string.IsNullOrEmpty(id) && Chapters.TryGetValue(id, out chapter) ? chapter : null;
        }

        public StoryChapter FirstChapter
        {
            get { return ChapterOrder.Count > 0 ? Chapters[ChapterOrder[0]] : null; }
        }

        // ------------------------------------------------------------------ 解析

        public static StoryBook Parse(string json)
        {
            var root = MiniJson.ParseObject(json);
            if (root == null)
            {
                throw new FormatException("stories.json 不是 JSON 对象");
            }

            object chaptersValue;
            if (!root.TryGetValue("chapters", out chaptersValue))
            {
                throw new FormatException("stories.json 缺少 chapters");
            }

            var chaptersObject = MiniJson.AsObject(chaptersValue);
            if (chaptersObject == null)
            {
                throw new FormatException("chapters 不是对象");
            }

            var book = new StoryBook
            {
                Id = GetString(root, "id", string.Empty),
                Title = GetString(root, "title", string.Empty)
            };

            foreach (var pair in chaptersObject)
            {
                var chapterObject = MiniJson.AsObject(pair.Value);
                if (chapterObject == null)
                {
                    continue;
                }

                var chapter = new StoryChapter
                {
                    Id = pair.Key,
                    Title = GetString(chapterObject, "title", pair.Key),
                    Start = GetString(chapterObject, "start", string.Empty),
                    HasGoodAt = chapterObject.ContainsKey("goodAt"),
                    GoodAt = GetInt(chapterObject, "goodAt", 9)
                };

                object nodesValue;
                if (chapterObject.TryGetValue("nodes", out nodesValue))
                {
                    var nodesObject = MiniJson.AsObject(nodesValue);
                    if (nodesObject != null)
                    {
                        foreach (var nodePair in nodesObject)
                        {
                            var nodeObject = MiniJson.AsObject(nodePair.Value);
                            if (nodeObject == null)
                            {
                                continue;
                            }

                            var node = new StoryNode
                            {
                                Id = nodePair.Key
                            };
                            object textValue;
                            if (nodeObject.TryGetValue("text", out textValue))
                            {
                                var singleText = textValue as string;
                                if (singleText != null)
                                {
                                    node.SetPages(new[] { singleText });
                                }
                                else
                                {
                                    var textArray = MiniJson.AsArray(textValue);
                                    if (textArray != null)
                                    {
                                        var pages = new List<string>();
                                        foreach (var pageValue in textArray)
                                        {
                                            var pageText = pageValue as string;
                                            if (pageText != null) pages.Add(pageText);
                                        }

                                        node.SetPages(pages);
                                    }
                                    else
                                    {
                                        node.SetPages(new[] { string.Empty });
                                    }
                                }
                            }
                            else
                            {
                                node.SetPages(new[] { string.Empty });
                            }

                            object exprValue;
                            if (nodeObject.TryGetValue("expr", out exprValue) && exprValue is string)
                            {
                                node.HasExpr = true;
                                node.Expr = (string)exprValue;
                            }

                            object bgValue;
                            if (nodeObject.TryGetValue("bg", out bgValue) && bgValue is string)
                            {
                                node.HasBg = true;
                                node.Bg = (string)bgValue;
                            }

                            object nextValue;
                            if (nodeObject.TryGetValue("next", out nextValue) && nextValue is string)
                            {
                                node.HasNext = true;
                                node.Next = (string)nextValue;
                            }

                            object choicesValue;
                            if (nodeObject.TryGetValue("choices", out choicesValue))
                            {
                                var choicesArray = MiniJson.AsArray(choicesValue);
                                if (choicesArray != null)
                                {
                                    foreach (var choiceValue in choicesArray)
                                    {
                                        var choiceObject = MiniJson.AsObject(choiceValue);
                                        if (choiceObject == null)
                                        {
                                            continue;
                                        }

                                        node.Choices.Add(new StoryChoice
                                        {
                                            Label = GetString(choiceObject, "label", string.Empty),
                                            Bond = GetInt(choiceObject, "bond", 0),
                                            Expr = GetString(choiceObject, "expr", string.Empty),
                                            Say = GetString(choiceObject, "say", string.Empty),
                                            Next = GetString(choiceObject, "next", string.Empty)
                                        });
                                    }
                                }
                            }

                            chapter.Nodes[node.Id] = node;
                            chapter.NodeOrder.Add(node.Id);
                        }
                    }
                }

                object endingsValue;
                if (chapterObject.TryGetValue("endings", out endingsValue))
                {
                    var endingsObject = MiniJson.AsObject(endingsValue);
                    if (endingsObject != null)
                    {
                        foreach (var endingPair in endingsObject)
                        {
                            var endingObject = MiniJson.AsObject(endingPair.Value);
                            if (endingObject == null)
                            {
                                continue;
                            }

                            chapter.Endings[endingPair.Key] = new StoryEnding
                            {
                                Id = endingPair.Key,
                                Title = GetString(endingObject, "title", endingPair.Key),
                                Text = GetString(endingObject, "text", string.Empty),
                                Expr = GetString(endingObject, "expr", string.Empty),
                                Say = GetString(endingObject, "say", string.Empty)
                            };
                        }
                    }
                }

                book.Chapters[chapter.Id] = chapter;
                book.ChapterOrder.Add(chapter.Id);
            }

            return book;
        }

        private static string GetString(Dictionary<string, object> obj, string key, string fallback)
        {
            object value;
            return obj.TryGetValue(key, out value) ? MiniJson.AsString(value, fallback) : fallback;
        }

        private static int GetInt(Dictionary<string, object> obj, string key, int fallback)
        {
            object value;
            return obj.TryGetValue(key, out value) ? MiniJson.AsInt(value, fallback) : fallback;
        }
    }

    /// <summary>StreamingAssets/stories.json 的加载（Android 上在 apk 里，必须走 UnityWebRequest）。</summary>
    public static class StoryDataLoader
    {
        public const string FileName = "stories.json";

        public static string StreamingPath
        {
            get { return Path.Combine(Application.streamingAssetsPath, FileName); }
        }

        public static IEnumerator LoadRoutine(Action<StoryBook> onDone, Action<string> onError)
        {
            var path = StreamingPath;

            // Android 的 streamingAssetsPath 是 jar:file://...，不能 File.ReadAllText
            if (path.Contains("://"))
            {
                using (var request = UnityWebRequest.Get(path))
                {
                    yield return request.SendWebRequest();

                    if (request.result != UnityWebRequest.Result.Success)
                    {
                        if (onError != null)
                        {
                            onError(request.error);
                        }

                        yield break;
                    }

                    StoryBook book = null;
                    string error = null;
                    try
                    {
                        book = StoryBook.Parse(request.downloadHandler.text);
                    }
                    catch (Exception e)
                    {
                        error = e.Message;
                    }

                    if (book == null)
                    {
                        if (onError != null)
                        {
                            onError(error ?? "解析失败");
                        }

                        yield break;
                    }

                    onDone(book);
                }

                yield break;
            }

            var text = string.Empty;
            var readError = string.Empty;
            try
            {
                text = File.ReadAllText(path, Encoding.UTF8);
            }
            catch (Exception e)
            {
                readError = e.Message;
            }

            if (readError.Length > 0)
            {
                if (onError != null)
                {
                    onError(readError);
                }

                yield break;
            }

            StoryBook localBook = null;
            string parseError = null;
            try
            {
                localBook = StoryBook.Parse(text);
            }
            catch (Exception e)
            {
                parseError = e.Message;
            }

            if (localBook == null)
            {
                if (onError != null)
                {
                    onError(parseError ?? "解析失败");
                }

                yield break;
            }

            onDone(localBook);
        }

        /// <summary>同步加载（编辑器 / 测试 / PC）。Android 请用协程版。</summary>
        public static StoryBook LoadSync()
        {
            return StoryBook.Parse(File.ReadAllText(StreamingPath, Encoding.UTF8));
        }
    }
}
