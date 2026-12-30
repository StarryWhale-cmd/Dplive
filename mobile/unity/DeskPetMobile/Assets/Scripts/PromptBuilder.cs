using System;
using System.Collections.Generic;
using System.Text;

namespace DeskPet
{
    public sealed class ChatPromptInput
    {
        public ChatPersona Persona;
        public string ModelId = string.Empty;
        public string FallbackName = string.Empty;
        public bool ExprControl = true;
        public IReadOnlyList<string> ExpressionNames;
        public IReadOnlyList<string> ActionNames;
        public IReadOnlyList<CustomPreset> Presets;
        public string FreePrompt = string.Empty;
        public bool FreePromptEnabled = true;
    }

    /// <summary>
    /// D-1 提示词拼装（对照桌面 chatSystemPrompt）：
    /// 自由 prompt 启用且非空时原样整体替换；否则人设 + 规则 + D-3 标签词表 + 当前模型全部预设词表。
    /// 历史喂最近 49 条（总 ≤ 50 条）。
    /// </summary>
    public static class PromptBuilder
    {
        private const string SilentSecondRule = "不要写〔动作〕，只说话。";

        public static string ResolveName(ChatPersona persona, string fallbackName)
        {
            if (persona != null && !string.IsNullOrEmpty(persona.name) && persona.name.Trim().Length > 0)
            {
                return persona.name.Trim();
            }

            if (!string.IsNullOrEmpty(fallbackName) && fallbackName.Trim().Length > 0)
            {
                return fallbackName.Trim();
            }

            return ChatTexts.DefaultName;
        }

        public static string BuildSystemPrompt(ChatPromptInput input)
        {
            input = input ?? new ChatPromptInput();
            var freePrompt = (input.FreePrompt ?? string.Empty).Trim();
            if (input.FreePromptEnabled && freePrompt.Length > 0)
            {
                return freePrompt;
            }

            var persona = input.Persona ?? new ChatPersona();
            var name = ResolveName(persona, input.FallbackName);
            var sb = new StringBuilder();
            sb.Append("你是\"").Append(name).Append('"');
            var desc = (persona.desc ?? string.Empty).Trim();
            if (desc.Length > 0)
            {
                sb.Append('。').Append(desc);
            }

            sb.Append('\n');
            var style = (persona.style ?? string.Empty).Trim();
            if (style.Length > 0)
            {
                sb.Append("说话风格：").Append(style).Append('\n');
            }

            sb.Append("规则：\n");
            sb.Append("1. 用中文回复，日常口语，每次 1~2 句（最多 3 句），不要列表/标题/代码块。\n");

            var actionLabels = new List<string>();
            if (input.ExprControl)
            {
                var vocab = AiLabelVocab.BuildChatVocabSafe(input.ModelId, input.ExpressionNames,
                    input.ActionNames);
                var seen = new HashSet<string>(StringComparer.Ordinal);
                for (var i = 0; i < vocab.Count; i++)
                {
                    var label = vocab[i] != null ? (vocab[i].Label ?? string.Empty).Trim() : string.Empty;
                    if (label.Length > 0 && seen.Add(label))
                    {
                        actionLabels.Add(label);
                    }
                }
            }

            var presetNames = new List<string>();
            if (input.ExprControl)
            {
                CollectPresetNames(input.Presets, input.ModelId, presetNames);
            }

            sb.Append("2. ");
            if (actionLabels.Count == 0 && presetNames.Count == 0)
            {
                sb.Append(SilentSecondRule);
            }
            else
            {
                if (actionLabels.Count > 0)
                {
                    sb.Append("可以用〔动作〕表达情绪，只能从这些里选：");
                    sb.Append(string.Join("、", actionLabels));
                    sb.Append('。');
                }

                if (presetNames.Count > 0)
                {
                    sb.Append("也可以用〔预设:名字〕播放预设，只能从这些里选：");
                    sb.Append(string.Join("、", presetNames));
                    sb.Append('。');
                }

                sb.Append("括号里不要写别的东西。");
            }

            sb.Append('\n');
            sb.Append("3. 不要复述用户的话，不要解释自己是 AI。");
            return sb.ToString();
        }

        /// <summary>预设词表：当前模型全部预设（不看 idleEnabled），名字去重；模型不匹配/空名跳过。</summary>
        public static void CollectPresetNames(IReadOnlyList<CustomPreset> presets, string modelId,
            List<string> output)
        {
            if (presets == null || output == null)
            {
                return;
            }

            var key = modelId ?? string.Empty;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < presets.Count; i++)
            {
                var preset = presets[i];
                if (preset == null || !string.Equals(preset.modelId ?? string.Empty, key, StringComparison.Ordinal))
                {
                    continue;
                }

                var name = (preset.name ?? string.Empty).Trim();
                if (name.Length > 0 && seen.Add(name))
                {
                    output.Add(name);
                }
            }
        }

        /// <summary>system + 最近 49 条有效 user/assistant 历史（总计 ≤ 50 条）。</summary>
        public static List<ChatMessage> BuildMessages(string systemPrompt, IReadOnlyList<ChatMessage> history)
        {
            var result = new List<ChatMessage>();
            result.Add(new ChatMessage("system", systemPrompt ?? string.Empty));
            if (history == null || history.Count == 0)
            {
                return result;
            }

            var valid = new List<ChatMessage>();
            for (var i = 0; i < history.Count; i++)
            {
                var message = history[i];
                if (message == null)
                {
                    continue;
                }

                var role = (message.role ?? string.Empty).Trim().ToLowerInvariant();
                if (role != "user" && role != "assistant")
                {
                    continue;
                }

                valid.Add(new ChatMessage(role, message.content ?? string.Empty));
            }

            var start = Math.Max(0, valid.Count - ChatConfigStore.PromptHistoryLimit);
            for (var i = start; i < valid.Count; i++)
            {
                result.Add(valid[i]);
            }

            return result;
        }

        /// <summary>AI 回复口型时长：固定说话时长或自动 4.5 字/秒（夹 0.6–8s），与 mouthRate 无关。</summary>
        public static int TalkMsForAiReply(string text, bool fixedOn, float fixedSec)
        {
            return SpeechTiming.TalkMsForAiReply(text, fixedOn, fixedSec);
        }
    }
}
