using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace DeskPet
{
    public sealed class ActionTokenMatch
    {
        public string RawToken = string.Empty;
        public string Content = string.Empty;
        public bool IsPreset;
        public AiLabelVocabEntry Entry;
    }

    public sealed class ActionTokenParseResult
    {
        public readonly List<ActionTokenMatch> Matches = new List<ActionTokenMatch>();
        public readonly List<string> Unknown = new List<string>();
        public readonly List<string> PresetTokens = new List<string>();
        public string StrippedText = string.Empty;

        public IReadOnlyList<ActionTokenMatch> Actions
        {
            get { return Matches; }
        }
    }

    /// <summary>
    /// 解析模型输出里的〔标签〕：支持〔标签〕与兼容形式〔原名（标签）〕；
    /// 〔预设:名字〕留给 D-1，这里识别为预设 token 且绝不按表情/动作解析；未知 token 忽略并记录。
    /// </summary>
    public static class ActionTokenParser
    {
        private static readonly Regex TokenRegex = new Regex("〔([^〕]*)〕", RegexOptions.Singleline);
        private static readonly Regex ParenTokenRegex =
            new Regex("^(.*?)(?:（([^（）]*)）|\\(([^()]*)\\))$", RegexOptions.Singleline);

        public static List<string> ExtractTokens(string text)
        {
            var tokens = new List<string>();
            if (string.IsNullOrEmpty(text))
            {
                return tokens;
            }

            foreach (Match match in TokenRegex.Matches(text))
            {
                tokens.Add(match.Groups[1].Value);
            }

            return tokens;
        }

        /// <summary>去掉全部〔…〕并压缩空白（对齐桌面 chatStripActions 口径）。</summary>
        public static string StripTokens(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            var stripped = TokenRegex.Replace(text, string.Empty);
            var sb = new StringBuilder(stripped.Length);
            var lastSpace = false;
            foreach (var c in stripped)
            {
                if (char.IsWhiteSpace(c))
                {
                    if (!lastSpace && sb.Length > 0)
                    {
                        sb.Append(' ');
                    }

                    lastSpace = true;
                    continue;
                }

                sb.Append(c);
                lastSpace = false;
            }

            return sb.ToString().Trim();
        }

        public static bool IsPresetToken(string content)
        {
            if (string.IsNullOrEmpty(content))
            {
                return false;
            }

            var trimmed = content.Trim();
            return trimmed.StartsWith("预设:", StringComparison.Ordinal)
                || trimmed.StartsWith("预设：", StringComparison.Ordinal);
        }

        public static ActionTokenParseResult Parse(string text, string modelId,
            IReadOnlyList<string> expressionNames, IReadOnlyList<string> actionNames)
        {
            return Parse(text, AiLabelVocab.BuildVocabSafe(modelId, expressionNames, actionNames));
        }

        public static ActionTokenParseResult Parse(string text, IReadOnlyList<AiLabelVocabEntry> vocab)
        {
            var result = new ActionTokenParseResult { StrippedText = StripTokens(text) };
            if (string.IsNullOrEmpty(text))
            {
                return result;
            }

            foreach (Match match in TokenRegex.Matches(text))
            {
                var raw = match.Value;
                var content = (match.Groups[1].Value ?? string.Empty).Trim();
                var token = new ActionTokenMatch { RawToken = raw, Content = content };
                if (content.Length == 0)
                {
                    result.Unknown.Add(raw);
                    continue;
                }

                if (IsPresetToken(content))
                {
                    token.IsPreset = true;
                    result.PresetTokens.Add(content);
                    continue;
                }

                AiLabelVocabEntry entry;
                if (TryResolveToken(content, vocab, out entry))
                {
                    token.Entry = entry;
                    result.Matches.Add(token);
                }
                else
                {
                    result.Unknown.Add(content);
                }
            }

            return result;
        }

        public static bool TryResolveToken(string token, IReadOnlyList<AiLabelVocabEntry> vocab,
            out AiLabelVocabEntry entry)
        {
            entry = null;
            if (string.IsNullOrEmpty(token) || vocab == null)
            {
                return false;
            }

            var content = token.Trim();
            if (content.Length == 0)
            {
                return false;
            }

            if (IsPresetToken(content))
            {
                return false;
            }

            var direct = FindExact(content, vocab);
            if (direct != null)
            {
                entry = direct;
                return true;
            }

            var match = ParenTokenRegex.Match(content);
            if (!match.Success)
            {
                return false;
            }

            var original = (match.Groups[1].Value ?? string.Empty).Trim();
            var label = match.Groups[2].Success
                ? (match.Groups[2].Value ?? string.Empty).Trim()
                : (match.Groups[3].Value ?? string.Empty).Trim();

            // 兼容〔原名（标签）〕：优先按括号内标签匹配，其次按原名匹配
            if (label.Length > 0)
            {
                var byLabel = FindExact(label, vocab);
                if (byLabel != null)
                {
                    entry = byLabel;
                    return true;
                }
            }

            if (original.Length > 0)
            {
                var byOriginal = FindExact(original, vocab);
                if (byOriginal != null)
                {
                    entry = byOriginal;
                    return true;
                }
            }

            return false;
        }

        private static AiLabelVocabEntry FindExact(string value, IReadOnlyList<AiLabelVocabEntry> vocab)
        {
            for (var i = 0; i < vocab.Count; i++)
            {
                var item = vocab[i];
                if (item == null)
                {
                    continue;
                }

                if (string.Equals(item.Label, value, StringComparison.Ordinal))
                {
                    return item;
                }
            }

            for (var i = 0; i < vocab.Count; i++)
            {
                var item = vocab[i];
                if (item == null)
                {
                    continue;
                }

                if (string.Equals(item.Name, value, StringComparison.Ordinal))
                {
                    return item;
                }
            }

            return null;
        }
    }
}
