using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEngine;

namespace DeskPet.Story
{
    /// <summary>桌面端剧情剧本格式（.md/.txt）的解析与输出。</summary>
    public static class StoryDsl
    {
        private const string ZeroWidthEscape = "\u200b";
        private const string DefaultTitle = "未命名章节";

        public static bool TryParse(string text, out StoryChapter parsedChapter, out string error)
        {
            var chapter = new StoryChapter { Title = DefaultTitle, GoodAt = 9 };
            parsedChapter = chapter;
            error = null;
            if (string.IsNullOrWhiteSpace(text))
            {
                error = "剧本为空";
                return false;
            }

            var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            StoryNode node = null;
            StoryEnding ending = null;
            var locked = false;
            var nodePages = new List<string>();
            var nodeLines = new List<string>();
            var endingLines = new List<string>();

            Action sealPage = () =>
            {
                if (node == null) return;
                var page = TrimBlock(nodeLines);
                nodeLines.Clear();
                if (page.Length > 0 || nodePages.Count > 0)
                {
                    nodePages.Add(page);
                }
            };

            Action finishNodeText = () =>
            {
                if (node == null || locked) return;
                sealPage();
                node.SetPages(nodePages.Count > 0 ? nodePages : new[] { string.Empty });
                nodePages.Clear();
                nodeLines.Clear();
                locked = true;
            };

            Action closeNode = () =>
            {
                if (node == null) return;
                finishNodeText();
                node = null;
                locked = false;
                nodePages.Clear();
                nodeLines.Clear();
            };

            Action closeEnding = () =>
            {
                if (ending == null) return;
                ending.Text = TrimBlock(endingLines);
                endingLines.Clear();
                chapter.Endings[ending.Id] = ending;
                ending = null;
            };

            for (var lineIndex = 0; lineIndex < lines.Length; lineIndex++)
            {
                var raw = lines[lineIndex];
                var trimmed = raw.Trim();
                if (trimmed.Length == 0)
                {
                    if (ending != null) endingLines.Add(string.Empty);
                    else if (node != null && !locked) nodeLines.Add(string.Empty);
                    continue;
                }

                if (trimmed.StartsWith("//", StringComparison.Ordinal)) continue;

                var literal = false;
                var rawForText = raw;
                if (trimmed.StartsWith(ZeroWidthEscape, StringComparison.Ordinal))
                {
                    literal = true;
                    var z = raw.IndexOf(ZeroWidthEscape, StringComparison.Ordinal);
                    rawForText = z >= 0 ? raw.Remove(z, 1) : raw;
                    trimmed = rawForText.Trim();
                }

                if (!literal && trimmed.Length >= 2 && trimmed[0] == '\\')
                {
                    var rest = trimmed.Substring(1);
                    if (rest.StartsWith("#", StringComparison.Ordinal)
                        || rest.StartsWith("@", StringComparison.Ordinal)
                        || rest.StartsWith(">", StringComparison.Ordinal)
                        || rest.StartsWith("->", StringComparison.Ordinal)
                        || rest.StartsWith("---", StringComparison.Ordinal))
                    {
                        Debug.Log("CI_STORY_DSL unescaped=" + rest.Length.ToString() + " line="
                            + (lineIndex + 1).ToString(CultureInfo.InvariantCulture));
                        trimmed = rest.TrimStart();
                    }
                }

                if (!literal)
                {
                    if (trimmed.StartsWith("#ending", StringComparison.Ordinal))
                    {
                        closeNode();
                        closeEnding();
                        var rest = trimmed.Substring("#ending".Length).Trim();
                        var barParts = rest.Split('|');
                        var head = barParts[0].Trim();
                        if (head.Length == 0)
                        {
                            error = "结局缺少 id（第 " + (lineIndex + 1) + " 行）";
                            return false;
                        }

                        string id;
                        string title;
                        var sep = -1;
                        for (var i = 0; i < head.Length; i++)
                        {
                            if (char.IsWhiteSpace(head[i])) { sep = i; break; }
                        }
                        if (sep < 0) { id = head; title = string.Empty; }
                        else { id = head.Substring(0, sep).Trim(); title = head.Substring(sep + 1).Trim(); }
                        if (id.Length == 0)
                        {
                            error = "结局缺少 id（第 " + (lineIndex + 1) + " 行）";
                            return false;
                        }
                        if (chapter.Endings.ContainsKey(id) || (ending != null && ending.Id == id))
                        {
                            error = "结局 id 重复：" + id;
                            return false;
                        }

                        ending = new StoryEnding
                        {
                            Id = id,
                            Title = title.Length > 0 ? title : id,
                            Expr = barParts.Length > 1 ? barParts[1].Trim() : string.Empty,
                            Say = barParts.Length > 2 ? string.Join("|", barParts.Skip(2)).Trim() : string.Empty
                        };
                        endingLines.Clear();
                        continue;
                    }

                    if (trimmed.StartsWith("@", StringComparison.Ordinal))
                    {
                        closeNode();
                        closeEnding();
                        var id = trimmed.Substring(1).Trim();
                        if (id.Length == 0)
                        {
                            error = "节点缺少 id（第 " + (lineIndex + 1) + " 行）";
                            return false;
                        }
                        if (chapter.Nodes.ContainsKey(id))
                        {
                            error = "节点 id 重复：" + id;
                            return false;
                        }
                        node = new StoryNode { Id = id };
                        chapter.Nodes[id] = node;
                        chapter.NodeOrder.Add(id);
                        locked = false;
                        nodePages.Clear();
                        nodeLines.Clear();
                        continue;
                    }

                    if (trimmed == "---")
                    {
                        if (ending != null) endingLines.Add(string.Empty);
                        else if (node != null && !locked) sealPage();
                        continue;
                    }

                    if (trimmed.StartsWith("->", StringComparison.Ordinal))
                    {
                        if (node != null && !locked)
                        {
                            finishNodeText();
                            var target = trimmed.Substring(2).Trim();
                            if (target.Length == 0)
                            {
                                error = "节点「" + node.Id + "」-> 缺少目标";
                                return false;
                            }
                            node.HasNext = true;
                            node.Next = target;
                        }
                        continue;
                    }

                    if (trimmed.StartsWith(">", StringComparison.Ordinal))
                    {
                        if (node != null)
                        {
                            finishNodeText();
                            var rest = trimmed.Substring(1).Trim();
                            var parts = rest.Split('|');
                            if (parts.Length > 5)
                            {
                                error = "节点「" + node.Id + "」选项字段过多（最多 5 段）";
                                return false;
                            }
                            var label = parts.Length > 0 ? parts[0].Trim() : string.Empty;
                            var bond = 0;
                            if (parts.Length > 1)
                            {
                                var bondText = parts[1].Trim();
                                if (bondText.Length > 0
                                    && !int.TryParse(bondText, NumberStyles.Integer, CultureInfo.InvariantCulture, out bond))
                                {
                                    error = "节点「" + node.Id + "」选项 " + (node.Choices.Count + 1)
                                        + " 的羁绊不是整数：" + bondText;
                                    return false;
                                }
                            }
                            node.Choices.Add(new StoryChoice
                            {
                                Label = label,
                                Bond = bond,
                                Expr = parts.Length > 2 ? parts[2].Trim() : string.Empty,
                                Say = parts.Length > 3 ? parts[3].Trim() : string.Empty,
                                Next = parts.Length > 4 ? parts[4].Trim() : string.Empty
                            });
                        }
                        continue;
                    }

                    if (trimmed.StartsWith("#expr", StringComparison.Ordinal)
                        || trimmed.StartsWith("#bg", StringComparison.Ordinal))
                    {
                        if (node != null && !locked)
                        {
                            if (trimmed.StartsWith("#expr", StringComparison.Ordinal))
                            {
                                node.HasExpr = true;
                                node.Expr = trimmed.Substring("#expr".Length).Trim();
                            }
                            else
                            {
                                node.HasBg = true;
                                node.Bg = trimmed.Substring("#bg".Length).Trim();
                            }
                        }
                        continue;
                    }

                    if (trimmed.StartsWith("#title", StringComparison.Ordinal))
                    {
                        closeNode();
                        closeEnding();
                        chapter.Title = trimmed.Substring("#title".Length).Trim();
                        continue;
                    }

                    if (trimmed.StartsWith("#start", StringComparison.Ordinal))
                    {
                        closeNode();
                        closeEnding();
                        chapter.Start = trimmed.Substring("#start".Length).Trim();
                        continue;
                    }

                    if (trimmed.StartsWith("#goodAt", StringComparison.Ordinal))
                    {
                        var value = trimmed.Substring("#goodAt".Length).Trim();
                        int parsed;
                        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                        {
                            chapter.GoodAt = parsed;
                        }
                        else
                        {
                            Debug.LogWarning("CI_STORY_DSL goodAt ignored=" + value);
                        }
                        continue;
                    }
                }

                if (ending != null)
                {
                    endingLines.Add(rawForText.TrimEnd());
                }
                else if (node != null)
                {
                    if (!locked) nodeLines.Add(rawForText.TrimEnd());
                }
                else
                {
                    error = "正文出现在 @ 节点或 #ending 之前（第 " + (lineIndex + 1) + " 行）";
                    return false;
                }
            }

            closeNode();
            closeEnding();
            if (chapter.Nodes.Count == 0)
            {
                error = "缺少 @ 节点";
                return false;
            }
            return true;
        }

        public static string ToDsl(StoryChapter chapter)
        {
            if (chapter == null) return string.Empty;
            var sb = new StringBuilder(2048);
            sb.AppendLine("// 由 Dplive 剧情导出（剧本格式；// 开头的行是注释，导入时忽略）");
            sb.AppendLine("// 指令顶格、不要加反斜杠；文件请保存为 UTF-8");
            sb.Append("#title ").AppendLine(EscapeField(string.IsNullOrEmpty(chapter.Title) ? DefaultTitle : chapter.Title));
            sb.Append("#start ").AppendLine(EscapeField(string.IsNullOrEmpty(chapter.Start) ? chapter.StartNodeId : chapter.Start));
            sb.Append("#goodAt ").AppendLine(chapter.GoodAt.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine();

            for (var ni = 0; ni < chapter.NodeOrder.Count; ni++)
            {
                var node = chapter.GetNode(chapter.NodeOrder[ni]);
                if (node == null) continue;
                sb.Append('@').AppendLine(node.Id);
                if (node.HasExpr)
                {
                    if (string.IsNullOrEmpty(node.Expr)) sb.AppendLine("#expr");
                    else sb.Append("#expr ").AppendLine(EscapeField(node.Expr));
                }
                if (node.HasBg)
                {
                    if (string.IsNullOrEmpty(node.Bg)) sb.AppendLine("#bg");
                    else sb.Append("#bg ").AppendLine(EscapeField(node.Bg));
                }

                var pages = node.GetPages();
                for (var pi = 0; pi < pages.Length; pi++)
                {
                    if (pi > 0) sb.AppendLine("---");
                    AppendTextBlock(sb, pages[pi]);
                }

                if (node.HasNext)
                {
                    sb.Append("-> ").AppendLine(EscapeField(node.Next));
                }

                for (var ci = 0; ci < node.Choices.Count; ci++)
                {
                    var c = node.Choices[ci];
                    sb.Append("> ").Append(EscapeField(c.Label))
                        .Append(" | ").Append(c.Bond.ToString(CultureInfo.InvariantCulture))
                        .Append(" | ").Append(EscapeField(c.Expr))
                        .Append(" | ").Append(EscapeField(c.Say))
                        .Append(" | ").AppendLine(EscapeField(c.Next));
                }
                sb.AppendLine();
            }

            foreach (var ending in chapter.Endings.Values)
            {
                if (ending == null || string.IsNullOrEmpty(ending.Id)) continue;
                sb.Append("#ending ").Append(ending.Id).Append(' ')
                    .Append(EscapeField(ending.Title))
                    .Append(" | ").Append(EscapeField(ending.Expr))
                    .Append(" | ").AppendLine(EscapeField(ending.Say));
                AppendTextBlock(sb, ending.Text);
                sb.AppendLine();
            }

            return sb.ToString();
        }

        private static string TrimBlock(List<string> lines)
        {
            if (lines == null || lines.Count == 0) return string.Empty;
            return string.Join("\n", lines.ToArray()).Trim();
        }

        private static void AppendTextBlock(StringBuilder sb, string text)
        {
            var normalized = (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Trim();
            if (normalized.Length == 0) return;
            var lines = normalized.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i].TrimEnd();
                if (line.Length == 0) sb.AppendLine();
                else sb.AppendLine(EscapeTextLine(line));
            }
        }

        private static string EscapeTextLine(string line)
        {
            if (string.IsNullOrEmpty(line)) return line;
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith(ZeroWidthEscape, StringComparison.Ordinal)) return line;
            var needs = trimmed.StartsWith("//", StringComparison.Ordinal)
                || trimmed.StartsWith("#", StringComparison.Ordinal)
                || trimmed.StartsWith("@", StringComparison.Ordinal)
                || trimmed.StartsWith(">", StringComparison.Ordinal)
                || trimmed.StartsWith("->", StringComparison.Ordinal)
                || trimmed.StartsWith("---", StringComparison.Ordinal)
                || trimmed.StartsWith("\\#", StringComparison.Ordinal)
                || trimmed.StartsWith("\\@", StringComparison.Ordinal)
                || trimmed.StartsWith("\\>", StringComparison.Ordinal)
                || trimmed.StartsWith("\\->", StringComparison.Ordinal)
                || trimmed.StartsWith("\\---", StringComparison.Ordinal);
            return needs ? ZeroWidthEscape + line : line;
        }

        private static string EscapeField(string value)
        {
            var raw = value ?? string.Empty;
            return raw.Replace("|", "｜").Replace("\r\n", " ").Replace("\r", " ").Replace("\n", " ").Trim();
        }
    }
}
