using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace DeskPet.Story
{
    public enum StoryImportAuditStatus
    {
        Invalid = 0,
        New = 1,
        OverwriteUserStory = 2,
        ConflictBuiltin = 3
    }

    public sealed class StoryImportAudit
    {
        public StoryImportAuditStatus Status;
        public string Message = string.Empty;
        public string Id = string.Empty;
        public string Title = string.Empty;
        public string NormalizedJson = string.Empty;
        public StoryBook Book;
    }

    public enum StoryImportResult
    {
        Imported = 0,
        Overwritten = 1,
        Invalid = 2,
        ConflictBuiltin = 3,
        WriteFailed = 4
    }

    /// <summary>
    /// 用户剧情校验：旧整本 book（chapters）与桌面单章节格式都接收；同时支持 DSL 文本。
    /// 全部检查在写入前完成，失败不改动现有数据。
    /// </summary>
    public static class StoryImportValidator
    {
        public const int MaxJsonBytes = 2 * 1024 * 1024;
        public const int MaxChapters = 32;
        public const int MaxNodesPerChapter = 200;
        public const int MaxTotalNodes = 500;
        public const int MaxChoicesPerNode = 20;
        public const int MaxEndingsPerChapter = 32;
        public const int MaxIdLength = 64;
        public const int MaxTitleLength = 120;
        public const int MaxTextLength = 8000;
        public const int MaxLabelLength = 300;
        public const int MaxSayLength = 1000;
        public const int MaxExprLength = 64;
        public const int MaxBgLength = 128;
        public const int MaxNextLength = 128;
        public const string DefaultChapterTitle = "未命名章节";

        public static StoryImportAudit Audit(string json)
        {
            var audit = new StoryImportAudit();
            if (string.IsNullOrWhiteSpace(json))
            {
                return Fail(audit, "JSON 为空");
            }

            if (Encoding.UTF8.GetByteCount(json) > MaxJsonBytes)
            {
                return Fail(audit, "JSON 文件过大（上限 2MB）");
            }

            object parsed;
            try
            {
                parsed = MiniJson.Parse(json);
            }
            catch (Exception e)
            {
                return Fail(audit, "JSON 格式错误：" + e.Message);
            }

            var root = MiniJson.AsObject(parsed);
            if (root == null)
            {
                return Fail(audit, "根节点必须是 JSON 对象");
            }

            object chaptersValue;
            if (root.TryGetValue("chapters", out chaptersValue))
            {
                return AuditBook(audit, root, chaptersValue);
            }

            if (root.ContainsKey("nodes"))
            {
                return AuditSingleChapter(audit, root);
            }

            return Fail(audit, "缺少 chapters");
        }

        /// <summary>按内容识别：以 { 开头按 JSON，否则按 DSL 剧本。文件扩展名不参与判断。</summary>
        public static StoryImportAudit AuditText(string text)
        {
            var audit = new StoryImportAudit();
            if (string.IsNullOrWhiteSpace(text))
            {
                return Fail(audit, "文本为空");
            }

            if (Encoding.UTF8.GetByteCount(text) > MaxJsonBytes)
            {
                return Fail(audit, "文件过大（上限 2MB）");
            }

            var trimmed = text.TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
            if (trimmed.StartsWith("{", StringComparison.Ordinal))
            {
                return Audit(text);
            }

            return AuditDsl(text);
        }

        public static StoryImportAudit AuditDsl(string dsl)
        {
            var audit = new StoryImportAudit();
            if (string.IsNullOrWhiteSpace(dsl))
            {
                return Fail(audit, "剧本为空");
            }

            if (Encoding.UTF8.GetByteCount(dsl) > MaxJsonBytes)
            {
                return Fail(audit, "文件过大（上限 2MB）");
            }

            StoryChapter chapter;
            string parseError;
            if (!StoryDsl.TryParse(dsl, out chapter, out parseError))
            {
                return Fail(audit, parseError ?? "剧本格式错误");
            }

            var json = StoryJson.SerializeChapter(chapter);
            return Audit(json);
        }

        private static StoryImportAudit AuditSingleChapter(StoryImportAudit audit, Dictionary<string, object> root)
        {
            string error;
            var chapter = BuildChapter(root, "ch1", DefaultChapterTitle, out error);
            if (chapter == null)
            {
                return Fail(audit, error ?? "章节校验失败");
            }

            var rootTitle = root.ContainsKey("title") && root["title"] is string
                ? ((string)root["title"]).Trim() : string.Empty;
            var rawId = DeriveStoryId(chapter.Id);
            var title = rootTitle.Length > 0 ? rootTitle : rawId;
            if (title.Length > MaxTitleLength)
            {
                return Fail(audit, "title 过长（上限 " + MaxTitleLength + " 字）");
            }

            var book = new StoryBook { Id = rawId, Title = title };
            book.Chapters[chapter.Id] = chapter;
            book.ChapterOrder.Add(chapter.Id);
            return FinishAudit(audit, book, rawId, title);
        }

        private static StoryImportAudit AuditBook(StoryImportAudit audit, Dictionary<string, object> root, object chaptersValue)
        {
            var chaptersObject = MiniJson.AsObject(chaptersValue);
            if (chaptersObject == null)
            {
                return Fail(audit, "chapters 必须是对象");
            }

            if (chaptersObject.Count == 0)
            {
                return Fail(audit, "chapters 不能为空");
            }

            if (chaptersObject.Count > MaxChapters)
            {
                return Fail(audit, "章节过多（上限 " + MaxChapters + " 章）");
            }

            string rawId;
            object idValue;
            if (root.TryGetValue("id", out idValue))
            {
                if (!(idValue is string))
                {
                    return Fail(audit, "id 必须是字符串");
                }

                rawId = ((string)idValue).Trim();
                if (rawId.Length == 0)
                {
                    return Fail(audit, "id 不能为空字符串");
                }

                var idError = ValidateId(rawId, "故事 id");
                if (idError != null)
                {
                    return Fail(audit, idError);
                }
            }
            else
            {
                rawId = string.Empty;
            }

            if (root.ContainsKey("title") && !(root["title"] is string))
            {
                return Fail(audit, "title 必须是字符串");
            }

            var title = GetString(root, "title", string.Empty).Trim();
            if (title.Length > MaxTitleLength)
            {
                return Fail(audit, "title 过长（上限 " + MaxTitleLength + " 字）");
            }

            var book = new StoryBook();
            var totalNodes = 0;
            var chapterIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var pair in chaptersObject)
            {
                var chapterId = (pair.Key ?? string.Empty).Trim();
                var chapterIdError = ValidateId(chapterId, "章节 id");
                if (chapterIdError != null)
                {
                    return Fail(audit, chapterIdError);
                }

                if (!chapterIds.Add(chapterId))
                {
                    return Fail(audit, "章节 id 重复：" + chapterId);
                }

                var chapterObject = MiniJson.AsObject(pair.Value);
                if (chapterObject == null)
                {
                    return Fail(audit, "章节「" + chapterId + "」不是对象");
                }

                string error;
                var chapter = BuildChapter(chapterObject, chapterId, chapterId, out error);
                if (chapter == null)
                {
                    return Fail(audit, error ?? ("章节「" + chapterId + "」校验失败"));
                }

                totalNodes += chapter.Nodes.Count;
                if (totalNodes > MaxTotalNodes)
                {
                    return Fail(audit, "节点总数过多（上限 " + MaxTotalNodes + " 个）");
                }

                book.Chapters[chapter.Id] = chapter;
                book.ChapterOrder.Add(chapter.Id);
            }

            if (rawId.Length == 0)
            {
                rawId = DeriveStoryId(book.ChapterOrder[0]);
            }

            if (title.Length == 0)
            {
                title = rawId;
            }

            return FinishAudit(audit, book, rawId, title);
        }

        private static StoryImportAudit FinishAudit(StoryImportAudit audit, StoryBook book, string rawId, string title)
        {
            if (string.Equals(rawId, StoryLibraryConstants.BuiltinId, StringComparison.Ordinal))
            {
                audit.Status = StoryImportAuditStatus.ConflictBuiltin;
                audit.Id = rawId;
                audit.Title = title.Length > 0 ? title : rawId;
                audit.Message = "故事 id「" + rawId + "」与内置剧情冲突，请修改 id 后再导入";
                return audit;
            }

            book.Id = rawId;
            book.Title = title;
            audit.Status = StoryImportAuditStatus.New;
            audit.Id = rawId;
            audit.Title = title;
            audit.Book = book;
            audit.NormalizedJson = StoryJson.Serialize(book, rawId, title);
            return audit;
        }

        private static StoryChapter BuildChapter(Dictionary<string, object> chapterObject, string chapterId,
            string defaultTitle, out string error)
        {
            error = null;
            object titleValue;
            if (chapterObject.TryGetValue("title", out titleValue) && !(titleValue is string))
            {
                error = "章节「" + chapterId + "」title 必须是字符串";
                return null;
            }

            var chapter = new StoryChapter
            {
                Id = chapterId,
                Title = GetString(chapterObject, "title", string.Empty).Trim(),
                HasGoodAt = chapterObject.ContainsKey("goodAt"),
                GoodAt = GetInt(chapterObject, "goodAt", 9)
            };
            if (chapter.Title.Length == 0) chapter.Title = defaultTitle;
            if (chapter.Title.Length > MaxTitleLength)
            {
                error = "章节「" + chapterId + "」title 过长";
                return null;
            }

            object startValue;
            if (chapterObject.TryGetValue("start", out startValue))
            {
                if (!(startValue is string))
                {
                    error = "章节「" + chapterId + "」start 必须是字符串";
                    return null;
                }
                chapter.Start = ((string)startValue).Trim();
                if (chapter.Start.Length > 0)
                {
                    var startError = ValidateId(chapter.Start, "章节「" + chapterId + "」start");
                    if (startError != null)
                    {
                        error = startError;
                        return null;
                    }
                }
            }

            object nodesValue;
            if (!chapterObject.TryGetValue("nodes", out nodesValue))
            {
                error = "章节「" + chapterId + "」缺少 nodes";
                return null;
            }

            var nodesObject = MiniJson.AsObject(nodesValue);
            if (nodesObject == null)
            {
                error = "章节「" + chapterId + "」nodes 必须是对象";
                return null;
            }

            if (nodesObject.Count == 0)
            {
                error = "章节「" + chapterId + "」没有节点";
                return null;
            }

            if (nodesObject.Count > MaxNodesPerChapter)
            {
                error = "章节「" + chapterId + "」节点过多（上限 " + MaxNodesPerChapter + " 个）";
                return null;
            }

            object endingsValue;
            if (!chapterObject.TryGetValue("endings", out endingsValue))
            {
                error = "章节「" + chapterId + "」缺少 endings（至少 1 个结局）";
                return null;
            }

            var endingsObject = MiniJson.AsObject(endingsValue);
            if (endingsObject == null)
            {
                error = "章节「" + chapterId + "」endings 必须是对象";
                return null;
            }

            if (endingsObject.Count == 0)
            {
                error = "章节「" + chapterId + "」缺少 endings（至少 1 个结局）";
                return null;
            }

            if (endingsObject.Count > MaxEndingsPerChapter)
            {
                error = "章节「" + chapterId + "」结局过多（上限 " + MaxEndingsPerChapter + " 个）";
                return null;
            }

            var endingIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var endingPair in endingsObject)
            {
                var endingId = (endingPair.Key ?? string.Empty).Trim();
                var endingIdError = ValidateId(endingId, "章节「" + chapterId + "」结局 id");
                if (endingIdError != null) { error = endingIdError; return null; }
                if (!endingIds.Add(endingId))
                {
                    error = "章节「" + chapterId + "」结局 id 重复：" + endingId;
                    return null;
                }

                var endingObject = MiniJson.AsObject(endingPair.Value);
                if (endingObject == null)
                {
                    error = "结局「" + endingId + "」不是对象";
                    return null;
                }

                object endingTitleValue;
                if (endingObject.TryGetValue("title", out endingTitleValue) && !(endingTitleValue is string))
                {
                    error = "结局「" + endingId + "」title 必须是字符串";
                    return null;
                }

                var ending = new StoryEnding
                {
                    Id = endingId,
                    Title = GetString(endingObject, "title", endingId).Trim(),
                    Expr = string.Empty,
                    Say = string.Empty
                };
                if (ending.Title.Length == 0) ending.Title = endingId;
                var textError = ValidateText(ending.Title, "结局「" + endingId + "」title", MaxTitleLength, true);
                if (textError != null) { error = textError; return null; }

                object endingTextValue;
                if (!endingObject.TryGetValue("text", out endingTextValue) || !(endingTextValue is string))
                {
                    error = "结局「" + endingId + "」text 必须是字符串";
                    return null;
                }
                ending.Text = (string)endingTextValue;
                if (ending.Text.Length > MaxTextLength)
                {
                    error = "结局「" + endingId + "」text 过长（上限 " + MaxTextLength + " 字）";
                    return null;
                }

                object endingExprValue;
                if (endingObject.TryGetValue("expr", out endingExprValue))
                {
                    if (!(endingExprValue is string))
                    {
                        error = "结局「" + endingId + "」expr 必须是字符串";
                        return null;
                    }
                    ending.Expr = (string)endingExprValue;
                }
                var endingExprError = ValidateText(ending.Expr, "结局「" + endingId + "」expr", MaxExprLength, false);
                if (endingExprError != null) { error = endingExprError; return null; }

                object endingSayValue;
                if (endingObject.TryGetValue("say", out endingSayValue))
                {
                    if (!(endingSayValue is string))
                    {
                        error = "结局「" + endingId + "」say 必须是字符串";
                        return null;
                    }
                    ending.Say = (string)endingSayValue;
                }
                var endingSayError = ValidateText(ending.Say, "结局「" + endingId + "」say", MaxSayLength, false);
                if (endingSayError != null) { error = endingSayError; return null; }

                chapter.Endings[ending.Id] = ending;
            }

            var nodeIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var nodePair in nodesObject)
            {
                var nodeId = (nodePair.Key ?? string.Empty).Trim();
                var nodeIdError = ValidateId(nodeId, "章节「" + chapterId + "」节点 id");
                if (nodeIdError != null) { error = nodeIdError; return null; }
                if (!nodeIds.Add(nodeId))
                {
                    error = "章节「" + chapterId + "」节点 id 重复：" + nodeId;
                    return null;
                }

                var nodeObject = MiniJson.AsObject(nodePair.Value);
                if (nodeObject == null)
                {
                    error = "节点「" + nodeId + "」不是对象";
                    return null;
                }

                var node = new StoryNode { Id = nodeId };
                object textValue;
                if (!nodeObject.TryGetValue("text", out textValue))
                {
                    error = "节点「" + nodeId + "」缺少 text";
                    return null;
                }

                if (textValue is string)
                {
                    var text = (string)textValue;
                    if (text.Length > MaxTextLength)
                    {
                        error = "节点「" + nodeId + "」text 过长（上限 " + MaxTextLength + " 字）";
                        return null;
                    }
                    if (text.Trim().Length == 0)
                    {
                        error = "节点「" + nodeId + "」text 不能为空";
                        return null;
                    }
                    node.SetPages(new[] { text });
                }
                else
                {
                    var textArray = MiniJson.AsArray(textValue);
                    if (textArray == null)
                    {
                        error = "节点「" + nodeId + "」text 必须是字符串或字符串数组";
                        return null;
                    }
                    if (textArray.Count == 0)
                    {
                        error = "节点「" + nodeId + "」text 数组不能为空";
                        return null;
                    }
                    var pages = new List<string>();
                    var anyText = false;
                    for (var i = 0; i < textArray.Count; i++)
                    {
                        var page = textArray[i] as string;
                        if (page == null)
                        {
                            error = "节点「" + nodeId + "」text 数组第 " + (i + 1) + " 项必须是字符串";
                            return null;
                        }
                        if (page.Length > MaxTextLength)
                        {
                            error = "节点「" + nodeId + "」text 第 " + (i + 1) + " 屏过长（上限 " + MaxTextLength + " 字）";
                            return null;
                        }
                        if (page.Trim().Length > 0) anyText = true;
                        pages.Add(page);
                    }
                    if (!anyText)
                    {
                        error = "节点「" + nodeId + "」text 不能为空";
                        return null;
                    }
                    node.SetPages(pages);
                }

                object exprValue;
                if (nodeObject.TryGetValue("expr", out exprValue))
                {
                    if (!(exprValue is string))
                    {
                        error = "节点「" + nodeId + "」expr 必须是字符串";
                        return null;
                    }
                    node.HasExpr = true;
                    node.Expr = ((string)exprValue).Trim();
                    var exprError = ValidateText(node.Expr, "节点「" + nodeId + "」expr", MaxExprLength, false);
                    if (exprError != null) { error = exprError; return null; }
                }

                object bgValue;
                if (nodeObject.TryGetValue("bg", out bgValue))
                {
                    if (!(bgValue is string))
                    {
                        error = "节点「" + nodeId + "」bg 必须是字符串";
                        return null;
                    }
                    node.HasBg = true;
                    node.Bg = ((string)bgValue).Trim();
                    var bgError = ValidateText(node.Bg, "节点「" + nodeId + "」bg", MaxBgLength, false);
                    if (bgError != null) { error = bgError; return null; }
                }

                object nextValue;
                if (nodeObject.TryGetValue("next", out nextValue))
                {
                    if (!(nextValue is string))
                    {
                        error = "节点「" + nodeId + "」next 必须是字符串";
                        return null;
                    }
                    var next = ((string)nextValue).Trim();
                    if (next.Length == 0)
                    {
                        error = "节点「" + nodeId + "」next 不能为空";
                        return null;
                    }
                    if (next.Length > MaxNextLength)
                    {
                        error = "节点「" + nodeId + "」next 过长（上限 " + MaxNextLength + " 字）";
                        return null;
                    }
                    node.HasNext = true;
                    node.Next = next;
                }

                object choicesValue;
                if (nodeObject.TryGetValue("choices", out choicesValue))
                {
                    var choicesArray = MiniJson.AsArray(choicesValue);
                    if (choicesArray == null)
                    {
                        error = "节点「" + nodeId + "」choices 必须是数组";
                        return null;
                    }
                    if (choicesArray.Count > MaxChoicesPerNode)
                    {
                        error = "节点「" + nodeId + "」选项过多（上限 " + MaxChoicesPerNode + " 个）";
                        return null;
                    }

                    for (var i = 0; i < choicesArray.Count; i++)
                    {
                        var choiceObject = MiniJson.AsObject(choicesArray[i]);
                        if (choiceObject == null)
                        {
                            error = "节点「" + nodeId + "」选项 " + (i + 1) + " 不是对象";
                            return null;
                        }

                        object labelValue;
                        if (!choiceObject.TryGetValue("label", out labelValue) || !(labelValue is string))
                        {
                            error = "节点「" + nodeId + "」选项 " + (i + 1) + " label 必须是字符串";
                            return null;
                        }
                        var label = (string)labelValue;
                        var labelError = ValidateText(label, "节点「" + nodeId + "」选项 " + (i + 1) + " label",
                            MaxLabelLength, true);
                        if (labelError != null) { error = labelError; return null; }

                        object choiceExprValue;
                        if (choiceObject.TryGetValue("expr", out choiceExprValue) && !(choiceExprValue is string))
                        {
                            error = "节点「" + nodeId + "」选项 " + (i + 1) + " expr 必须是字符串";
                            return null;
                        }
                        var choiceExpr = GetString(choiceObject, "expr", string.Empty);
                        var choiceExprError = ValidateText(choiceExpr,
                            "节点「" + nodeId + "」选项 " + (i + 1) + " expr", MaxExprLength, false);
                        if (choiceExprError != null) { error = choiceExprError; return null; }

                        object choiceSayValue;
                        if (choiceObject.TryGetValue("say", out choiceSayValue) && !(choiceSayValue is string))
                        {
                            error = "节点「" + nodeId + "」选项 " + (i + 1) + " say 必须是字符串";
                            return null;
                        }
                        var choiceSay = GetString(choiceObject, "say", string.Empty);
                        var choiceSayError = ValidateText(choiceSay,
                            "节点「" + nodeId + "」选项 " + (i + 1) + " say", MaxSayLength, false);
                        if (choiceSayError != null) { error = choiceSayError; return null; }

                        object bondValue;
                        if (choiceObject.TryGetValue("bond", out bondValue) && !IsNumber(bondValue))
                        {
                            error = "节点「" + nodeId + "」选项 " + (i + 1) + " bond 必须是数字";
                            return null;
                        }
                        var bond = GetInt(choiceObject, "bond", 0);

                        object choiceNextValue;
                        if (!choiceObject.TryGetValue("next", out choiceNextValue) || !(choiceNextValue is string))
                        {
                            error = "节点「" + nodeId + "」选项 " + (i + 1) + " next 必须是字符串";
                            return null;
                        }
                        var choiceNext = ((string)choiceNextValue).Trim();
                        if (choiceNext.Length == 0)
                        {
                            error = "节点「" + nodeId + "」选项 " + (i + 1) + " 缺少 next";
                            return null;
                        }
                        if (choiceNext.Length > MaxNextLength)
                        {
                            error = "节点「" + nodeId + "」选项 " + (i + 1) + " next 过长";
                            return null;
                        }

                        node.Choices.Add(new StoryChoice
                        {
                            Label = label,
                            Bond = bond,
                            Expr = choiceExpr,
                            Say = choiceSay,
                            Next = choiceNext
                        });
                    }
                }

                chapter.Nodes[node.Id] = node;
                chapter.NodeOrder.Add(node.Id);
            }

            if (chapter.Start.Length == 0)
            {
                chapter.Start = chapter.NodeOrder[0];
            }
            else if (!chapter.Nodes.ContainsKey(chapter.Start))
            {
                error = "章节「" + chapterId + "」start 指向不存在的节点：" + chapter.Start;
                return null;
            }

            foreach (var node in chapter.Nodes.Values)
            {
                if (node.HasNext)
                {
                    var nextError = ValidateNext(node.Next, "节点「" + node.Id + "」", chapter);
                    if (nextError != null) { error = nextError; return null; }
                }

                for (var i = 0; i < node.Choices.Count; i++)
                {
                    var choiceError = ValidateNext(node.Choices[i].Next,
                        "节点「" + node.Id + "」选项 " + (i + 1) + " ", chapter);
                    if (choiceError != null) { error = choiceError; return null; }
                }
            }

            return chapter;
        }

        private static string ValidateNext(string next, string prefix, StoryChapter chapter)
        {
            if (next == "end") return null;
            if (next.StartsWith("end:", StringComparison.Ordinal))
            {
                var endingId = next.Substring(4).Trim();
                if (endingId.Length == 0 || !chapter.Endings.ContainsKey(endingId))
                {
                    return prefix + "指向了不存在的结局：" + next;
                }
                return null;
            }
            if (!chapter.Nodes.ContainsKey(next))
            {
                return prefix + "指向了不存在的节点：" + next;
            }
            return null;
        }

        private static bool IsNumber(object value)
        {
            return value is double || value is int || value is long || value is float;
        }

        public static string DeriveStoryId(string firstChapterId)
        {
            var sb = new StringBuilder("user-");
            var raw = firstChapterId ?? string.Empty;
            for (var i = 0; i < raw.Length && sb.Length < 32; i++)
            {
                var c = raw[i];
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')
                    || (c >= '0' && c <= '9') || c == '_' || c == '-')
                {
                    sb.Append(c);
                }
                else
                {
                    sb.Append('_');
                }
            }

            if (sb.Length == 5)
            {
                sb.Append("story");
            }

            return sb.ToString();
        }

        private static StoryImportAudit Fail(StoryImportAudit audit, string message)
        {
            audit.Status = StoryImportAuditStatus.Invalid;
            audit.Message = message;
            return audit;
        }

        private static string ValidateId(string value, string what)
        {
            if (string.IsNullOrEmpty(value))
            {
                return what + " 不能为空";
            }

            if (value.Length > MaxIdLength)
            {
                return what + " 过长（上限 " + MaxIdLength + " 字符）";
            }

            for (var i = 0; i < value.Length; i++)
            {
                if (char.IsControl(value[i]))
                {
                    return what + " 含非法控制字符";
                }
            }

            return null;
        }

        private static string ValidateText(string value, string what, int max, bool required)
        {
            var text = value ?? string.Empty;
            if (required && string.IsNullOrWhiteSpace(text))
            {
                return what + " 不能为空";
            }

            if (text.Length > max)
            {
                return what + " 过长（上限 " + max + " 字）";
            }

            return null;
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
}
