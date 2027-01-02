using System.Collections.Generic;
using System.Text;

namespace DeskPet.Story
{
    /// <summary>剧情模板（.md/.json）与 AI 提示词；模板本身都必须通过校验。</summary>
    public static class StoryTemplates
    {
        public const string MarkdownFileName = "剧情模板.md";
        public const string JsonFileName = "剧情模板.json";

        public static string Markdown()
        {
            var sb = new StringBuilder(2048);
            sb.AppendLine("// 剧本格式速查：// 开头的行是注释；指令顶格、不要加反斜杠；文件保存为 UTF-8");
            sb.AppendLine("// @段名 开一段；--- 分屏；#expr 表情（空=清除、不写=沿用）；#bg 场景图（同语义）");
            sb.AppendLine("// 节点保持、选项/结局闪一下均可用 preset:预设名（只应用预设数值参数，不播放预设动作/表情）");
            sb.AppendLine("// > 选项文字 | 羁绊 | 表情 | 她的台词 | 下一段（后四段可省略，下一段必须填）");
            sb.AppendLine("// -> 下一段/end/end:结局id；#ending 结局id 标题 | 表情 | 台词；文本里的「」会驱动口型");
            sb.AppendLine("#title 我的章节");
            sb.AppendLine("#start s1");
            sb.AppendLine("#goodAt 9");
            sb.AppendLine();
            sb.AppendLine("@s1");
            sb.AppendLine("#expr 脸红");
            sb.AppendLine("#bg 雨夜");
            sb.AppendLine("第一屏：窗外下着雨，她靠在沙发边看你。");
            sb.AppendLine("「你回来啦。」");
            sb.AppendLine("---");
            sb.AppendLine("第二屏：讲完这一屏才会出现选项。");
            sb.AppendLine("> 坐到她身边 | 2 |  | 「好呀。」 | s2");
            sb.AppendLine("> 先去倒杯水 | 0 |  |  | s3");
            sb.AppendLine();
            sb.AppendLine("@s2");
            sb.AppendLine("她往旁边挪了挪，把毯子分给你一半。");
            sb.AppendLine("-> end:good");
            sb.AppendLine();
            sb.AppendLine("@s3");
            sb.AppendLine("#expr");
            sb.AppendLine("你端着水回来时，她已经把毯子裹好了。");
            sb.AppendLine("-> end");
            sb.AppendLine();
            sb.AppendLine("#ending good 好结局 | 脸红 | 说好了。");
            sb.AppendLine("「明天也要来。」");
            sb.AppendLine();
            sb.AppendLine("#ending normal 普通结局 |  | ");
            sb.AppendLine("雨停的时候，屋里很安静。");
            return sb.ToString();
        }

        public static string Json()
        {
            var sb = new StringBuilder(2048);
            sb.AppendLine("{");
            sb.AppendLine("  \"_说明\": [");
            sb.AppendLine("    \"text 可以是字符串或字符串数组（多屏，点完最后一屏才出选项/走 next）\",");
            sb.AppendLine("    \"choices 可选；bond 可负、缺省 0；next 必填，可写节点 id / end / end:结局id\",");
            sb.AppendLine("    \"node.next 可选：不写按节点书写顺序接下一段；最后节点不写按 goodAt 走 good/normal\",");
            sb.AppendLine("    \"node.expr 可选且持续保持：不写=沿用，空字符串=清除，非空=设置；可写 preset:预设名（只应用数值参数，不播放预设动作/表情）；选项/结局 expr 只闪一下，也可写 preset:预设名（同样只应用数值参数，不播放预设动作/表情）\",");
            sb.AppendLine("    \"node.bg 可选场景图名：不写=沿用，空字符串=清除，非空=切换（缺图回退默认背景）\",");
            sb.AppendLine("    \"endings 必填；建议保留 good/normal 作默认兜底；未知字段（例如 _说明）会被忽略\"");
            sb.AppendLine("  ],");
            sb.AppendLine("  \"title\": \"我的章节\",");
            sb.AppendLine("  \"start\": \"s1\",");
            sb.AppendLine("  \"goodAt\": 9,");
            sb.AppendLine("  \"nodes\": {");
            sb.AppendLine("    \"s1\": {");
            sb.AppendLine("      \"text\": [\"第一屏：窗外下着雨，她靠在沙发边看你。\\n「你回来啦。」\", \"第二屏：讲完这一屏才会出现选项。\"],");
            sb.AppendLine("      \"expr\": \"脸红\",");
            sb.AppendLine("      \"bg\": \"雨夜\",");
            sb.AppendLine("      \"choices\": [");
            sb.AppendLine("        {\"label\": \"坐到她身边\", \"bond\": 2, \"expr\": \"\", \"say\": \"好呀。\", \"next\": \"s2\"},");
            sb.AppendLine("        {\"label\": \"先去倒杯水\", \"bond\": 0, \"expr\": \"\", \"say\": \"\", \"next\": \"s3\"}");
            sb.AppendLine("      ]");
            sb.AppendLine("    },");
            sb.AppendLine("    \"s2\": {");
            sb.AppendLine("      \"text\": \"她往旁边挪了挪，把毯子分给你一半。\",");
            sb.AppendLine("      \"next\": \"end:good\"");
            sb.AppendLine("    },");
            sb.AppendLine("    \"s3\": {");
            sb.AppendLine("      \"text\": \"你端着水回来时，她已经把毯子裹好了。\",");
            sb.AppendLine("      \"expr\": \"\",");
            sb.AppendLine("      \"bg\": \"\",");
            sb.AppendLine("      \"next\": \"end\"");
            sb.AppendLine("    }");
            sb.AppendLine("  },");
            sb.AppendLine("  \"endings\": {");
            sb.AppendLine("    \"good\": {\"title\": \"好结局\", \"text\": \"「明天也要来。」\", \"expr\": \"脸红\", \"say\": \"说好了。\"},");
            sb.AppendLine("    \"normal\": {\"title\": \"普通结局\", \"text\": \"雨停的时候，屋里很安静。\", \"expr\": \"\", \"say\": \"\"}");
            sb.AppendLine("  }");
            sb.AppendLine("}");
            return sb.ToString();
        }

        public static string AiPrompt(string expressionList = "", IReadOnlyList<string> presetNames = null)
        {
            var sb = new StringBuilder(2048);
            sb.AppendLine("请写一个手机桌面宠物可导入的剧情章节，只输出一个 JSON 对象（或可直接导入的 .md 剧本）。");
            sb.AppendLine("要求：");
            sb.AppendLine("1. 8~14 个节点、2~4 个结局；大部分节点不要写 choices，只在 2~3 个关键时刻给 2~3 个选项，并给不同 bond。");
            sb.AppendLine("2. text 可以是字符串或字符串数组（多屏）；只有最后一屏讲完才出现选项。");
            sb.AppendLine("3. 有 choices 的节点不要依赖 node.next；没 choices 时 next 优先，否则按节点书写顺序推进；最后节点不写 next 按 goodAt 走 good/normal。");
            sb.AppendLine("4. next 用节点 id / end / end:<结局id>（结局 id 必须存在）；必须保留 good 和 normal 两个兜底结局，endings 中 text 必须是字符串。");
            sb.AppendLine("5. 节点 expr 持续保持表情：不写=沿用、\"\"=清除、非空=设置；choices/endings 的 expr 只会闪一下。");
            sb.AppendLine("6. 节点 bg 切换场景图：不写=沿用、\"\"=清除、非空=图片名（图片库按名字调用）。");
            sb.AppendLine("7. 「」中的台词会驱动口型；旁白直接写。字符串内不要写未转义的双引号。");
            sb.AppendLine("8. 顶层可加 \"_说明\" 字段作注释，导入时会忽略；不要写本地图片路径、字体或密钥。");
            sb.AppendLine("可用表情：" + (string.IsNullOrEmpty(expressionList) ? "（见模型表情列表，可写「标签 / 原名」）" : expressionList));
            if (presetNames != null && presetNames.Count > 0)
            {
                sb.AppendLine("节点保持、选项/结局闪一下均可用 preset:预设名（只应用预设数值参数，不播放预设动作/表情）："
                    + string.Join("、", presetNames));
            }
            return sb.ToString();
        }
    }
}
