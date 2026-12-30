using System;
using System.Globalization;
using System.Text;

namespace DeskPet.Story
{
    /// <summary>
    /// 剧情 JSON 导出：保留旧整本结构，同时支持桌面单章节格式。
    /// 不写本地背景图路径、字体、字号、密钥等用户本机设置。
    /// </summary>
    public static class StoryJson
    {
        public static string Serialize(StoryBook book, string storyId, string storyTitle)
        {
            if (book == null)
            {
                return "{}";
            }

            var sb = new StringBuilder(4096);
            sb.Append("{\n");
            sb.Append("  \"id\": ").Append(Quote(storyId ?? string.Empty)).Append(",\n");
            sb.Append("  \"title\": ").Append(Quote(storyTitle ?? string.Empty)).Append(",\n");
            sb.Append("  \"chapters\": {\n");
            var chapterFirst = true;
            for (var ci = 0; ci < book.ChapterOrder.Count; ci++)
            {
                var chapter = book.GetChapter(book.ChapterOrder[ci]);
                if (chapter == null)
                {
                    continue;
                }

                if (!chapterFirst)
                {
                    sb.Append(",\n");
                }

                chapterFirst = false;
                sb.Append("    ").Append(Quote(chapter.Id)).Append(": ");
                WriteChapter(sb, chapter, "    ");
            }

            sb.Append("\n  }\n");
            sb.Append("}\n");
            return sb.ToString();
        }

        /// <summary>桌面单章节格式（title/start/goodAt/nodes/endings），无 id/chapters 包裹。</summary>
        public static string SerializeChapter(StoryChapter chapter)
        {
            if (chapter == null)
            {
                return "{}";
            }

            var sb = new StringBuilder(2048);
            WriteChapter(sb, chapter, string.Empty);
            sb.Append("\n");
            return sb.ToString();
        }

        private static void WriteChapter(StringBuilder sb, StoryChapter chapter, string indent)
        {
            var inner = indent + "  ";
            sb.Append("{\n");
            sb.Append(inner).Append("\"title\": ")
                .Append(Quote(string.IsNullOrEmpty(chapter.Title) ? "未命名章节" : chapter.Title)).Append(",\n");
            sb.Append(inner).Append("\"start\": ").Append(Quote(chapter.Start));
            if (chapter.HasGoodAt)
            {
                sb.Append(",\n").Append(inner).Append("\"goodAt\": ")
                    .Append(chapter.GoodAt.ToString(CultureInfo.InvariantCulture));
            }
            sb.Append(",\n").Append(inner).Append("\"nodes\": {\n");
            var nodeFirst = true;
            for (var ni = 0; ni < chapter.NodeOrder.Count; ni++)
            {
                var node = chapter.GetNode(chapter.NodeOrder[ni]);
                if (node == null)
                {
                    continue;
                }

                if (!nodeFirst)
                {
                    sb.Append(",\n");
                }

                nodeFirst = false;
                WriteNode(sb, node, inner);
            }

            sb.Append("\n").Append(inner).Append("},\n");
            sb.Append(inner).Append("\"endings\": {\n");
            var endingFirst = true;
            foreach (var ending in chapter.Endings.Values)
            {
                if (ending == null || string.IsNullOrEmpty(ending.Id))
                {
                    continue;
                }

                if (!endingFirst)
                {
                    sb.Append(",\n");
                }

                endingFirst = false;
                sb.Append(inner).Append("  ").Append(Quote(ending.Id)).Append(": {\n");
                sb.Append(inner).Append("    \"title\": ").Append(Quote(ending.Title)).Append(",\n");
                sb.Append(inner).Append("    \"text\": ").Append(Quote(ending.Text)).Append(",\n");
                sb.Append(inner).Append("    \"expr\": ").Append(Quote(ending.Expr)).Append(",\n");
                sb.Append(inner).Append("    \"say\": ").Append(Quote(ending.Say)).Append("\n");
                sb.Append(inner).Append("  }");
            }

            sb.Append("\n").Append(inner).Append("}\n");
            sb.Append(indent).Append("}");
        }

        private static void WriteNode(StringBuilder sb, StoryNode node, string indent)
        {
            var inner = indent + "  ";
            sb.Append(inner).Append(Quote(node.Id)).Append(": {\n");
            var pages = node.GetPages();
            sb.Append(inner).Append("  \"text\": ");
            if (pages.Length == 1)
            {
                sb.Append(Quote(pages[0] ?? string.Empty));
            }
            else
            {
                sb.Append("[");
                for (var i = 0; i < pages.Length; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append(Quote(pages[i] ?? string.Empty));
                }
                sb.Append("]");
            }

            if (node.HasExpr)
            {
                sb.Append(",\n").Append(inner).Append("  \"expr\": ").Append(Quote(node.Expr ?? string.Empty));
            }

            if (node.HasBg)
            {
                sb.Append(",\n").Append(inner).Append("  \"bg\": ").Append(Quote(node.Bg ?? string.Empty));
            }

            if (node.HasNext)
            {
                sb.Append(",\n").Append(inner).Append("  \"next\": ").Append(Quote(node.Next ?? string.Empty));
            }

            if (node.Choices.Count > 0)
            {
                sb.Append(",\n").Append(inner).Append("  \"choices\": [\n");
                for (var i = 0; i < node.Choices.Count; i++)
                {
                    var choice = node.Choices[i];
                    if (i > 0) sb.Append(",\n");
                    sb.Append(inner).Append("    {\n");
                    sb.Append(inner).Append("      \"label\": ").Append(Quote(choice.Label)).Append(",\n");
                    sb.Append(inner).Append("      \"bond\": ")
                        .Append(choice.Bond.ToString(CultureInfo.InvariantCulture)).Append(",\n");
                    sb.Append(inner).Append("      \"expr\": ").Append(Quote(choice.Expr)).Append(",\n");
                    sb.Append(inner).Append("      \"say\": ").Append(Quote(choice.Say)).Append(",\n");
                    sb.Append(inner).Append("      \"next\": ").Append(Quote(choice.Next)).Append("\n");
                    sb.Append(inner).Append("    }");
                }

                sb.Append("\n").Append(inner).Append("  ]");
            }

            sb.Append("\n").Append(inner).Append("}");
        }

        public static string Quote(string value)
        {
            var sb = new StringBuilder((value != null ? value.Length : 0) + 8);
            sb.Append('"');
            if (value != null)
            {
                for (var i = 0; i < value.Length; i++)
                {
                    var c = value[i];
                    switch (c)
                    {
                        case '"': sb.Append("\\\""); break;
                        case '\\': sb.Append("\\\\"); break;
                        case '\b': sb.Append("\\b"); break;
                        case '\f': sb.Append("\\f"); break;
                        case '\n': sb.Append("\\n"); break;
                        case '\r': sb.Append("\\r"); break;
                        case '\t': sb.Append("\\t"); break;
                        default:
                            if (c < 0x20)
                            {
                                sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                            }
                            else
                            {
                                sb.Append(c);
                            }
                            break;
                    }
                }
            }

            sb.Append('"');
            return sb.ToString();
        }
    }
}
