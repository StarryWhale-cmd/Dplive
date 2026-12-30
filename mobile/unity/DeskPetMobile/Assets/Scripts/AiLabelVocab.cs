using System;
using System.Collections.Generic;

namespace DeskPet
{
    public sealed class AiLabelVocabEntry
    {
        public string Label;
        public string Name;
        public AiLabelKind Kind;
    }

    /// <summary>
    /// 由模型真实表情/动作名 + 自定义标签生成 AI 可用的词表。
    /// 水印永不进词表；英文/编号名无标签不进词表；中文名可作默认标签；同名标签去重（先出现的优先）。
    /// </summary>
    public static class AiLabelVocab
    {
        public static bool IsWatermarkName(string name)
        {
            return IsWatermarkText(name);
        }

        public static bool IsWatermarkLabel(string label)
        {
            return IsWatermarkText(label);
        }

        private static bool IsWatermarkText(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }

            return value.IndexOf("水印", StringComparison.OrdinalIgnoreCase) >= 0
                || value.IndexOf("watermark", StringComparison.OrdinalIgnoreCase) >= 0
                || value.IndexOf("water", StringComparison.OrdinalIgnoreCase) >= 0
                || value.IndexOf("shuiyin", StringComparison.OrdinalIgnoreCase) >= 0
                || value.IndexOf("shuiying", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>名称或用户自定义标签任一命中水印规则即视为水印类。</summary>
        public static bool IsWatermark(string modelId, AiLabelKind kind, string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return false;
            }

            if (IsWatermarkName(name))
            {
                return true;
            }

            return IsWatermarkLabel(AiLabelStore.GetLabel(modelId, kind, name));
        }

        public static bool ContainsChinese(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }

            foreach (var c in value)
            {
                if ((c >= '\u4e00' && c <= '\u9fff') || (c >= '\u3400' && c <= '\u4dbf'))
                {
                    return true;
                }
            }

            return false;
        }

        public static string DefaultLabel(string name)
        {
            if (string.IsNullOrEmpty(name) || IsWatermarkName(name))
            {
                return string.Empty;
            }

            return ContainsChinese(name) ? name : string.Empty;
        }

        /// <summary>自定义标签优先；否则中文原名可作默认标签；水印/英文无标签返回空串。</summary>
        public static string EffectiveLabel(string modelId, AiLabelKind kind, string name)
        {
            if (string.IsNullOrEmpty(name) || IsWatermark(modelId, kind, name))
            {
                return string.Empty;
            }

            var custom = AiLabelStore.GetLabel(modelId, kind, name);
            if (!string.IsNullOrEmpty(custom))
            {
                return custom;
            }

            return DefaultLabel(name);
        }

        public static List<AiLabelVocabEntry> BuildVocab(string modelId,
            IReadOnlyList<string> expressionNames, IReadOnlyList<string> actionNames)
        {
            List<string> skipped;
            return BuildVocab(modelId, expressionNames, actionNames, out skipped);
        }

        public static List<AiLabelVocabEntry> BuildVocab(string modelId,
            IReadOnlyList<string> expressionNames, IReadOnlyList<string> actionNames,
            out List<string> skipped)
        {
            skipped = new List<string>();
            var entries = new List<AiLabelVocabEntry>();
            var seenLabels = new HashSet<string>(StringComparer.Ordinal);
            AppendKind(modelId, AiLabelKind.Expression, expressionNames, entries, seenLabels, skipped);
            AppendKind(modelId, AiLabelKind.Action, actionNames, entries, seenLabels, skipped);
            return entries;
        }

        public static List<AiLabelVocabEntry> BuildChatVocab(string modelId,
            IReadOnlyList<string> expressionNames, IReadOnlyList<string> actionNames,
            out List<string> skipped)
        {
            return BuildVocab(modelId, expressionNames, actionNames, out skipped);
        }

        /// <summary>聊天/剧场词表入口：与 BuildVocab 一致（不按表情名排除），解析异常/无模型时回退空词表。</summary>
        public static List<AiLabelVocabEntry> BuildChatVocabSafe(string modelId,
            IReadOnlyList<string> expressionNames, IReadOnlyList<string> actionNames)
        {
            try
            {
                return BuildChatVocab(modelId, expressionNames, actionNames, out _);
            }
            catch (Exception)
            {
                // 词表构建失败不能打断调用方，按空词表处理
                return new List<AiLabelVocabEntry>();
            }
        }

        private static void AppendKind(string modelId, AiLabelKind kind, IReadOnlyList<string> names,
            List<AiLabelVocabEntry> entries, HashSet<string> seenLabels, List<string> skipped)
        {
            if (names == null)
            {
                return;
            }

            for (var i = 0; i < names.Count; i++)
            {
                var name = names[i];
                if (string.IsNullOrEmpty(name))
                {
                    skipped.Add("empty-name");
                    continue;
                }

                if (IsWatermark(modelId, kind, name))
                {
                    skipped.Add("watermark:" + name);
                    continue;
                }

                var label = EffectiveLabel(modelId, kind, name);
                if (label.Length == 0)
                {
                    skipped.Add("no-label:" + name);
                    continue;
                }

                if (!seenLabels.Add(label))
                {
                    skipped.Add("duplicate-label:" + label + ":" + name);
                    continue;
                }

                entries.Add(new AiLabelVocabEntry { Label = label, Name = name, Kind = kind });
            }
        }

        /// <summary>解析异常/无模型/缺项时返回空词表，不抛异常。</summary>
        public static List<AiLabelVocabEntry> BuildVocabSafe(string modelId,
            IReadOnlyList<string> expressionNames, IReadOnlyList<string> actionNames)
        {
            try
            {
                return BuildVocab(modelId, expressionNames, actionNames);
            }
            catch (Exception)
            {
                // 词表构建失败不能打断调用方，按空词表处理
                return new List<AiLabelVocabEntry>();
            }
        }

        /// <summary>检查候选标签是否与同一 modelId 内其他表情/动作的有效标签冲突。</summary>
        public static bool TryFindDuplicateLabel(string modelId, AiLabelKind kind, string name,
            string rawLabel, IReadOnlyList<string> expressionNames, IReadOnlyList<string> actionNames,
            out AiLabelKind otherKind, out string otherName)
        {
            otherKind = kind;
            otherName = string.Empty;
            var candidate = AiLabelStore.SanitizeLabel(rawLabel);
            if (candidate.Length == 0)
            {
                return false;
            }

            if (FindConflict(modelId, kind, name, candidate, AiLabelKind.Expression,
                    expressionNames, out otherKind, out otherName))
            {
                return true;
            }

            return FindConflict(modelId, kind, name, candidate, AiLabelKind.Action,
                actionNames, out otherKind, out otherName);
        }

        private static bool FindConflict(string modelId, AiLabelKind candidateKind, string candidateName,
            string candidateLabel, AiLabelKind otherKind, IReadOnlyList<string> names,
            out AiLabelKind conflictKind, out string conflictName)
        {
            conflictKind = otherKind;
            conflictName = string.Empty;
            if (names == null)
            {
                return false;
            }

            for (var i = 0; i < names.Count; i++)
            {
                var other = names[i];
                if (string.IsNullOrEmpty(other))
                {
                    continue;
                }

                if (candidateKind == otherKind && candidateName == other)
                {
                    continue;
                }

                if (IsWatermark(modelId, otherKind, other))
                {
                    continue;
                }

                var otherLabel = EffectiveLabel(modelId, otherKind, other);
                if (otherLabel.Length > 0
                    && string.Equals(otherLabel, candidateLabel, StringComparison.Ordinal))
                {
                    conflictKind = otherKind;
                    conflictName = other;
                    return true;
                }
            }

            return false;
        }
    }
}
