using System;
using System.Collections.Generic;
using System.Text;

namespace DeskPet
{
    public sealed class MultiPromptContext
    {
        public string ModelId = string.Empty;
        public string FallbackName = string.Empty;
        public string OtherName = string.Empty;
        public ChatPersona Persona;
        public string World = string.Empty;
        public bool ExprControl = true;
        public IReadOnlyList<string> ExpressionNames;
        public IReadOnlyList<string> ActionNames;
        public IReadOnlyList<CustomPreset> Presets;
        public string SceneRule = string.Empty;
    }

    /// <summary>多人剧场提示词/上下文转换/点名解析（对照桌面 multiSystemPrompt / multiHistoryFor / multiParseMention）。</summary>
    public static class MultiPromptBuilder
    {
        public const string DirectorPromptPrefix = "你是多人剧情的导演。在场角色：A=\"";

        public static string BuildSystemPrompt(MultiPromptContext input)
        {
            input = input ?? new MultiPromptContext();
            var persona = input.Persona ?? new ChatPersona();
            var freePrompt = (persona.freePrompt ?? string.Empty).Trim();
            if (persona.freePromptEnabled && freePrompt.Length > 0)
            {
                var freeRule = (input.SceneRule ?? string.Empty).Trim();
                return freeRule.Length > 0 ? freePrompt + "\n" + freeRule : freePrompt;
            }

            var name = string.IsNullOrEmpty(input.FallbackName) ? MultiTexts.RoleAName : input.FallbackName.Trim();
            var sb = new StringBuilder();
            var world = (input.World ?? string.Empty).Trim();
            if (world.Length > 0)
            {
                sb.Append("【世界设定】").Append(world.Replace("\r", " ").Replace("\n", " ")).Append('\n');
            }

            sb.Append("你是\"").Append(name).Append('"');
            var desc = (persona.desc ?? string.Empty).Trim();
            if (desc.Length > 0)
            {
                sb.Append('。').Append(desc);
            }

            sb.Append('\n');
            var other = string.IsNullOrEmpty(input.OtherName) ? MultiTexts.RoleBName : input.OtherName.Trim();
            sb.Append("你正在和用户以及另一名角色\"").Append(other).Append("\"一起聊天（多人剧情）。\n");
            var style = (persona.style ?? string.Empty).Trim();
            if (style.Length > 0)
            {
                sb.Append("说话风格：").Append(style).Append('\n');
            }

            sb.Append("规则：\n");
            sb.Append("1. 用中文，日常口语，每次 1~2 句（最多 3 句），不要列表/标题/代码块。\n");

            var actionLabels = new List<string>();
            if (input.ExprControl)
            {
                var vocab = AiLabelVocab.BuildChatVocabSafe(input.ModelId, input.ExpressionNames,
                    input.ActionNames);
                var seen = new HashSet<string>(StringComparer.Ordinal);
                for (var i = 0; i < vocab.Count; i++)
                {
                    var label = vocab[i] != null ? (vocab[i].Label ?? string.Empty).Trim() : string.Empty;
                    if (label.Length > 0 && seen.Add(label)) actionLabels.Add(label);
                }
            }

            var presetNames = new List<string>();
            if (input.ExprControl)
            {
                PromptBuilder.CollectPresetNames(input.Presets, input.ModelId, presetNames);
            }

            sb.Append("2. ");
            if (actionLabels.Count == 0 && presetNames.Count == 0)
            {
                sb.Append("不要写〔动作〕，只说话。");
            }
            else
            {
                if (actionLabels.Count > 0)
                {
                    sb.Append("可以用〔动作〕表达情绪，只能从这些里选：");
                    sb.Append(string.Join("、", actionLabels.ToArray())).Append('。');
                }

                if (presetNames.Count > 0)
                {
                    sb.Append("也可以用〔预设:名字〕播放预设，只能从这些里选：");
                    sb.Append(string.Join("、", presetNames.ToArray())).Append('。');
                }

                sb.Append("括号里不要写别的东西。");
            }

            sb.Append('\n');
            sb.Append("3. 其它角色说话时你可以回应她，但别抢话；不要复述别人原话，不要解释自己是 AI。");
            var sceneRule = (input.SceneRule ?? string.Empty).Trim();
            if (sceneRule.Length > 0) sb.Append('\n').Append(sceneRule);
            return sb.ToString();
        }

        /// <summary>按角色视角转换最近 60 条：自己=assistant，用户=user 带「用户：」，另一角色=user 带【名字】：。</summary>
        public static List<ChatMessage> BuildPerspectiveMessages(string which, string systemPrompt,
            IReadOnlyList<MultiMessage> history, string nameA, string nameB)
        {
            var result = new List<ChatMessage>();
            result.Add(new ChatMessage("system", systemPrompt ?? string.Empty));
            if (history == null || history.Count == 0) return result;
            var role = string.Equals(which, "B", StringComparison.OrdinalIgnoreCase) ? "B" : "A";
            var other = role == "A" ? "B" : "A";
            var otherName = other == "A" ? (nameA ?? string.Empty) : (nameB ?? string.Empty);
            if (string.IsNullOrEmpty(otherName)) otherName = other == "A" ? MultiTexts.RoleAName : MultiTexts.RoleBName;
            var start = Math.Max(0, history.Count - ChatConfigStore.MultiFeedLimit);
            for (var i = start; i < history.Count; i++)
            {
                var m = history[i];
                if (m == null) continue;
                var content = m.content ?? string.Empty;
                var who = (m.who ?? string.Empty).Trim();
                if (string.Equals(who, "user", StringComparison.OrdinalIgnoreCase))
                {
                    result.Add(new ChatMessage("user", "用户：" + content));
                }
                else if (string.Equals(who, role, StringComparison.OrdinalIgnoreCase))
                {
                    result.Add(new ChatMessage("assistant", content));
                }
                else if (string.Equals(who, other, StringComparison.OrdinalIgnoreCase))
                {
                    result.Add(new ChatMessage("user", "【" + otherName + "】：" + content));
                }
            }

            return result;
        }

        /// <summary>点名优先：@名字 / ／名字 / /名字 显式点名先；再正文直接出现名字（A 先于 B）。</summary>
        public static string ResolveMention(string text, string nameA, string nameB)
        {
            var raw = text ?? string.Empty;
            if (raw.Trim().Length == 0) return string.Empty;
            var a = (nameA ?? string.Empty).Trim();
            var b = (nameB ?? string.Empty).Trim();
            var bestRole = string.Empty;
            var bestIndex = int.MaxValue;
            CheckExplicit(raw, a, "A", ref bestRole, ref bestIndex);
            CheckExplicit(raw, b, "B", ref bestRole, ref bestIndex);
            if (bestIndex != int.MaxValue) return bestRole;
            if (a.Length > 0 && raw.IndexOf(a, StringComparison.Ordinal) >= 0) return "A";
            if (b.Length > 0 && raw.IndexOf(b, StringComparison.Ordinal) >= 0) return "B";
            return string.Empty;
        }

        private static void CheckExplicit(string raw, string name, string role, ref string bestRole,
            ref int bestIndex)
        {
            if (name.Length == 0) return;
            var prefixes = new[] { "@", "/", "＠", "／" };
            for (var i = 0; i < prefixes.Length; i++)
            {
                var token = prefixes[i] + name;
                var index = raw.IndexOf(token, StringComparison.Ordinal);
                if (index < 0) continue;
                if (index < bestIndex || (index == bestIndex && role == "A"))
                {
                    bestIndex = index;
                    bestRole = role;
                }

                return;
            }
        }

        public static string BuildDirectorSystemPrompt(string nameA, string nameB)
        {
            return DirectorPromptPrefix + (nameA ?? string.Empty) + "\"，B=\"" + (nameB ?? string.Empty)
                + "\"。根据用户这句话，只输出应该回复的角色字母（A 或 B），不要输出别的。";
        }

        /// <summary>导演回复解析：只含 B 不含 A -> B；只含 A 不含 B -> A；都有/都没有 -> 回退随机。</summary>
        public static string ResolveDirectorChoice(string answer, bool randomPickA)
        {
            var text = answer ?? string.Empty;
            var hasA = text.IndexOf('A') >= 0;
            var hasB = text.IndexOf('B') >= 0;
            if (hasB && !hasA) return "B";
            if (hasA && !hasB) return "A";
            return randomPickA ? "A" : "B";
        }

        public static bool MentionsName(string cleanText, string otherName)
        {
            if (string.IsNullOrEmpty(cleanText) || string.IsNullOrEmpty(otherName)) return false;
            return cleanText.IndexOf(otherName.Trim(), StringComparison.Ordinal) >= 0;
        }
    }
}
