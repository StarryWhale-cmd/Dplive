using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace DeskPet.Story
{
    /// <summary>工作台草稿（单章）：字段与桌面工作台一致，转换时保留「不写=沿用」与 ""=清除。</summary>
    [Serializable]
    public sealed class StoryDraftChoice
    {
        public string Label = string.Empty;
        public int Bond;
        public string Expr = string.Empty;
        public string Say = string.Empty;
        public string Next = "end";
    }

    [Serializable]
    public sealed class StoryDraftNode
    {
        public string Id = string.Empty;
        public List<string> Pages = new List<string>();
        public bool HasExpr;
        public string Expr = string.Empty;
        public bool HasBg;
        public string Bg = string.Empty;
        public bool HasNext;
        public string Next = string.Empty;
        public List<StoryDraftChoice> Choices = new List<StoryDraftChoice>();
    }

    [Serializable]
    public sealed class StoryDraftEnding
    {
        public string Id = string.Empty;
        public string Title = string.Empty;
        public string Text = string.Empty;
        public string Expr = string.Empty;
        public string Say = string.Empty;
    }

    [Serializable]
    public sealed class StoryDraft
    {
        public string Title = "我的章节";
        public string Start = "s1";
        public bool HasGoodAt = true;
        public int GoodAt = 9;
        public List<StoryDraftNode> Nodes = new List<StoryDraftNode>();
        public List<StoryDraftEnding> Endings = new List<StoryDraftEnding>();
    }

    public sealed class StoryDraftValidation
    {
        public bool Ok;
        public string Error = string.Empty;
        public StoryChapter Chapter;
    }

    public static class StoryDraftConverter
    {
        public const string DefaultTitle = "我的章节";
        public const string DefaultStart = "s1";

        public static StoryDraft NewDraft()
        {
            var draft = new StoryDraft
            {
                Title = DefaultTitle,
                Start = DefaultStart,
                HasGoodAt = true,
                GoodAt = 9
            };
            draft.Nodes.Add(new StoryDraftNode { Id = DefaultStart, Pages = new List<string> { string.Empty } });
            draft.Endings.Add(new StoryDraftEnding { Id = "good", Title = "好结局", Text = string.Empty });
            draft.Endings.Add(new StoryDraftEnding { Id = "normal", Title = "普通结局", Text = string.Empty });
            return draft;
        }

        public static StoryDraft FromChapter(StoryChapter chapter)
        {
            var draft = new StoryDraft();
            if (chapter == null)
            {
                return NewDraft();
            }

            draft.Title = string.IsNullOrEmpty(chapter.Title) ? DefaultTitle : chapter.Title;
            draft.Start = chapter.Start ?? string.Empty;
            draft.HasGoodAt = chapter.HasGoodAt;
            draft.GoodAt = chapter.GoodAt;

            for (var i = 0; i < chapter.NodeOrder.Count; i++)
            {
                var node = chapter.GetNode(chapter.NodeOrder[i]);
                if (node == null) continue;
                var draftNode = new StoryDraftNode
                {
                    Id = node.Id ?? string.Empty,
                    HasExpr = node.HasExpr,
                    Expr = node.Expr ?? string.Empty,
                    HasBg = node.HasBg,
                    Bg = node.Bg ?? string.Empty,
                    HasNext = node.HasNext,
                    Next = node.Next ?? string.Empty
                };
                var pages = node.GetPages();
                for (var p = 0; p < pages.Length; p++)
                {
                    draftNode.Pages.Add(pages[p] ?? string.Empty);
                }
                if (draftNode.Pages.Count == 0) draftNode.Pages.Add(string.Empty);
                for (var c = 0; c < node.Choices.Count; c++)
                {
                    var choice = node.Choices[c] ?? new StoryChoice();
                    draftNode.Choices.Add(new StoryDraftChoice
                    {
                        Label = choice.Label ?? string.Empty,
                        Bond = choice.Bond,
                        Expr = choice.Expr ?? string.Empty,
                        Say = choice.Say ?? string.Empty,
                        Next = choice.Next ?? string.Empty
                    });
                }
                draft.Nodes.Add(draftNode);
            }

            foreach (var ending in chapter.Endings.Values)
            {
                if (ending == null || string.IsNullOrEmpty(ending.Id)) continue;
                draft.Endings.Add(new StoryDraftEnding
                {
                    Id = ending.Id,
                    Title = ending.Title ?? string.Empty,
                    Text = ending.Text ?? string.Empty,
                    Expr = ending.Expr ?? string.Empty,
                    Say = ending.Say ?? string.Empty
                });
            }

            return draft;
        }

        public static StoryChapter BuildChapter(StoryDraft draft)
        {
            var chapter = new StoryChapter
            {
                Id = "ch1",
                Title = string.IsNullOrWhiteSpace(draft != null ? draft.Title : null)
                    ? DefaultTitle : draft.Title.Trim(),
                HasGoodAt = draft != null && draft.HasGoodAt,
                GoodAt = draft != null ? draft.GoodAt : 9
            };
            if (draft == null) return chapter;

            for (var i = 0; i < draft.Nodes.Count; i++)
            {
                var source = draft.Nodes[i];
                if (source == null || string.IsNullOrEmpty(source.Id)) continue;
                var node = new StoryNode
                {
                    Id = source.Id,
                    HasExpr = source.HasExpr,
                    Expr = source.HasExpr ? (source.Expr ?? string.Empty) : string.Empty,
                    HasBg = source.HasBg,
                    Bg = source.HasBg ? (source.Bg ?? string.Empty) : string.Empty
                };
                if (source.Pages != null && source.Pages.Count > 0)
                {
                    node.SetPages(source.Pages);
                }
                else
                {
                    node.SetPages(new[] { string.Empty });
                }

                for (var c = 0; c < source.Choices.Count; c++)
                {
                    var choice = source.Choices[c];
                    if (choice == null) continue;
                    node.Choices.Add(new StoryChoice
                    {
                        Label = choice.Label ?? string.Empty,
                        Bond = choice.Bond,
                        Expr = choice.Expr ?? string.Empty,
                        Say = choice.Say ?? string.Empty,
                        Next = choice.Next ?? string.Empty
                    });
                }

                if (node.Choices.Count == 0 && source.HasNext && !string.IsNullOrEmpty(source.Next))
                {
                    node.HasNext = true;
                    node.Next = source.Next;
                }

                chapter.Nodes[node.Id] = node;
                chapter.NodeOrder.Add(node.Id);
            }

            for (var i = 0; i < draft.Endings.Count; i++)
            {
                var source = draft.Endings[i];
                if (source == null || string.IsNullOrEmpty(source.Id)) continue;
                chapter.Endings[source.Id] = new StoryEnding
                {
                    Id = source.Id,
                    Title = source.Title ?? string.Empty,
                    Text = source.Text ?? string.Empty,
                    Expr = source.Expr ?? string.Empty,
                    Say = source.Say ?? string.Empty
                };
            }

            if (string.IsNullOrWhiteSpace(draft.Start))
            {
                chapter.Start = chapter.NodeOrder.Count > 0 ? chapter.NodeOrder[0] : string.Empty;
            }
            else
            {
                chapter.Start = draft.Start.Trim();
            }

            return chapter;
        }

        public static string NextNodeId(StoryDraft draft)
        {
            var used = new HashSet<string>(StringComparer.Ordinal);
            if (draft != null)
            {
                for (var i = 0; i < draft.Nodes.Count; i++)
                {
                    if (draft.Nodes[i] != null) used.Add(draft.Nodes[i].Id ?? string.Empty);
                }
            }
            for (var n = 1; n < 100000; n++)
            {
                var id = "s" + n.ToString(CultureInfo.InvariantCulture);
                if (!used.Contains(id)) return id;
            }
            return "s" + Guid.NewGuid().ToString("N").Substring(0, 8);
        }

        public static string NextEndingId(StoryDraft draft)
        {
            var used = new HashSet<string>(StringComparer.Ordinal);
            if (draft != null)
            {
                for (var i = 0; i < draft.Endings.Count; i++)
                {
                    if (draft.Endings[i] != null) used.Add(draft.Endings[i].Id ?? string.Empty);
                }
            }
            for (var n = 1; n < 100000; n++)
            {
                var id = "ending" + n.ToString(CultureInfo.InvariantCulture);
                if (!used.Contains(id)) return id;
            }
            return "ending" + Guid.NewGuid().ToString("N").Substring(0, 8);
        }

        public static StoryDraftChoice NewChoice(StoryDraft draft, int nodeIndex, int choiceNumber)
        {
            var firstOther = string.Empty;
            if (draft != null && nodeIndex >= 0 && nodeIndex < draft.Nodes.Count)
            {
                for (var i = 0; i < draft.Nodes.Count; i++)
                {
                    if (i == nodeIndex) continue;
                    if (!string.IsNullOrEmpty(draft.Nodes[i].Id))
                    {
                        firstOther = draft.Nodes[i].Id;
                        break;
                    }
                }
            }
            var next = !string.IsNullOrEmpty(firstOther)
                ? firstOther
                : (draft != null && draft.Endings.Count > 0 && draft.Endings[0] != null
                    && !string.IsNullOrEmpty(draft.Endings[0].Id)
                    ? "end:" + draft.Endings[0].Id : "end");
            return new StoryDraftChoice
            {
                Label = "选项" + Mathf.Max(1, choiceNumber),
                Bond = 0,
                Expr = string.Empty,
                Say = string.Empty,
                Next = next
            };
        }

        public static StoryDraftNode CopyNode(StoryDraftNode source, string newId)
        {
            var copy = new StoryDraftNode
            {
                Id = newId,
                HasExpr = source != null && source.HasExpr,
                Expr = source != null ? (source.Expr ?? string.Empty) : string.Empty,
                HasBg = source != null && source.HasBg,
                Bg = source != null ? (source.Bg ?? string.Empty) : string.Empty,
                HasNext = source != null && source.HasNext,
                Next = source != null ? (source.Next ?? string.Empty) : string.Empty
            };
            if (source != null)
            {
                for (var i = 0; i < source.Pages.Count; i++) copy.Pages.Add(source.Pages[i] ?? string.Empty);
                if (copy.Pages.Count == 0) copy.Pages.Add(string.Empty);
                for (var i = 0; i < source.Choices.Count; i++)
                {
                    var c = source.Choices[i] ?? new StoryDraftChoice();
                    copy.Choices.Add(new StoryDraftChoice
                    {
                        Label = c.Label ?? string.Empty,
                        Bond = c.Bond,
                        Expr = c.Expr ?? string.Empty,
                        Say = c.Say ?? string.Empty,
                        Next = c.Next ?? string.Empty
                    });
                }
            }
            return copy;
        }
    }

    public static class StoryDraftValidator
    {
        public static StoryDraftValidation Validate(StoryDraft draft)
        {
            var result = new StoryDraftValidation();
            if (draft == null)
            {
                result.Error = "草稿为空";
                return result;
            }
            var chapter = StoryDraftConverter.BuildChapter(draft);
            result.Chapter = chapter;
            var json = StoryJson.SerializeChapter(chapter);
            var audit = StoryImportValidator.Audit(json);
            if (audit.Status == StoryImportAuditStatus.Invalid)
            {
                result.Error = audit.Message ?? "格式错误";
                return result;
            }
            result.Ok = true;
            return result;
        }
    }

    public static class StoryDraftQuotes
    {
        /// <summary>
        /// 有选区包「」；无选区插入「」并把光标放中间；已包不重复。
        /// 返回是否修改了文本。
        /// </summary>
        public static bool Apply(string text, int selectionStart, int selectionEnd,
            out string nextText, out int nextSelectionStart, out int nextSelectionEnd)
        {
            text = text ?? string.Empty;
            var start = Mathf.Clamp(Mathf.Min(selectionStart, selectionEnd), 0, text.Length);
            var end = Mathf.Clamp(Mathf.Max(selectionStart, selectionEnd), 0, text.Length);
            nextText = text;
            nextSelectionStart = start;
            nextSelectionEnd = end;
            if (end > start)
            {
                var selected = text.Substring(start, end - start);
                if (selected.Length >= 2 && selected[0] == '「' && selected[selected.Length - 1] == '」')
                {
                    return false;
                }
                nextText = text.Substring(0, start) + "「" + selected + "」" + text.Substring(end);
                nextSelectionStart = start + 1;
                nextSelectionEnd = end + 1;
                return true;
            }
            nextText = text.Insert(start, "「」");
            nextSelectionStart = start + 1;
            nextSelectionEnd = start + 1;
            return true;
        }
    }
}
