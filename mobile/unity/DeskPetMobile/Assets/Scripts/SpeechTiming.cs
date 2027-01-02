using System;
using System.Collections.Generic;
using System.Globalization;

namespace DeskPet
{
    /// <summary>
    /// 说话时长统一口径：可见字符数（Unicode code point，空白/标点/省略号不计，emoji 代理对算 1）
    /// ÷ clamp(mouthRate, 1.5, 8)；空/纯标点返回 0；有声文本夹 0.25~8 秒。
    /// </summary>
    public static class SpeechTiming
    {
        public const float MinRate = 1.5f;
        public const float MaxRate = 8f;
        public const float DefaultRate = 4.5f;
        public const float MinSeconds = 0.25f;
        public const float MaxSeconds = 8f;
        public const int MinMs = 250;
        public const int MaxMs = 8000;
        public const float AiAutoCharsPerSecond = 4.5f;
        public const int AiAutoMinMs = 600;
        public const int AiAutoMaxMs = 8000;
        public const float TalkFixedMinSec = 0.5f;
        public const float TalkFixedMaxSec = 5f;
        public const float TalkFixedDefaultSec = 1.5f;

        private static readonly HashSet<char> IgnoredChars = BuildIgnoredChars();

        public static int VisibleCharCount(string text)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            var count = 0;
            var i = 0;
            while (i < text.Length)
            {
                var c = text[i];
                if (char.IsHighSurrogate(c))
                {
                    if (i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                    {
                        var category = CharUnicodeInfo.GetUnicodeCategory(text, i);
                        i += 2;
                        if (!IsIgnoredCategory(category)) count++;
                        continue;
                    }

                    i++;
                    continue;
                }

                if (char.IsLowSurrogate(c))
                {
                    i++;
                    continue;
                }

                i++;
                if (char.IsWhiteSpace(c) || IgnoredChars.Contains(c)) continue;
                if (IsIgnoredCategory(CharUnicodeInfo.GetUnicodeCategory(c))) continue;
                count++;
            }

            return count;
        }

        public static float SecondsForText(string text, float mouthRate)
        {
            var count = VisibleCharCount(text);
            if (count <= 0) return 0f;
            var seconds = count / ClampRate(mouthRate);
            return Math.Min(MaxSeconds, Math.Max(MinSeconds, seconds));
        }

        public static int MsForText(string text, float mouthRate)
        {
            var seconds = SecondsForText(text, mouthRate);
            if (seconds <= 0f) return 0;
            return (int)Math.Round(seconds * 1000.0);
        }

        /// <summary>AI 回复专用时长：固定秒数或自动 4.5 字/秒（夹 0.6–8s），与 mouthRate 无关。</summary>
        public static int TalkMsForAiReply(string text, bool fixedOn, float fixedSec)
        {
            if (VisibleCharCount(text) <= 0) return 0;
            if (fixedOn)
            {
                var sec = float.IsNaN(fixedSec) || float.IsInfinity(fixedSec)
                    ? TalkFixedDefaultSec
                    : Math.Min(TalkFixedMaxSec, Math.Max(TalkFixedMinSec, fixedSec));
                return (int)Math.Round(sec * 1000.0);
            }

            var count = VisibleCharCount(text);
            var ms = Math.Round(count / AiAutoCharsPerSecond * 1000.0);
            return (int)Math.Min(AiAutoMaxMs, Math.Max(AiAutoMinMs, ms));
        }

        public static float ClampTalkFixedSec(float sec)
        {
            if (float.IsNaN(sec) || float.IsInfinity(sec)) return TalkFixedDefaultSec;
            return Math.Min(TalkFixedMaxSec, Math.Max(TalkFixedMinSec, sec));
        }

        /// <summary>剧情台词/选项 say 口型时长：固定秒数或字数÷口型频率；无可见字符返回 0。</summary>
        public static float StorySecondsForText(string text, float mouthRate, bool fixedOn, float fixedSec)
        {
            if (VisibleCharCount(text) <= 0) return 0f;
            if (fixedOn) return ClampTalkFixedSec(fixedSec);
            return SecondsForText(text, mouthRate);
        }

        public static float ClampRate(float mouthRate)
        {
            if (float.IsNaN(mouthRate) || float.IsInfinity(mouthRate))
            {
                return DefaultRate;
            }

            return Math.Min(MaxRate, Math.Max(MinRate, mouthRate));
        }

        private static bool IsIgnoredCategory(UnicodeCategory category)
        {
            switch (category)
            {
                case UnicodeCategory.SpaceSeparator:
                case UnicodeCategory.LineSeparator:
                case UnicodeCategory.ParagraphSeparator:
                case UnicodeCategory.Control:
                case UnicodeCategory.Format:
                case UnicodeCategory.NonSpacingMark:
                case UnicodeCategory.EnclosingMark:
                case UnicodeCategory.ConnectorPunctuation:
                case UnicodeCategory.DashPunctuation:
                case UnicodeCategory.OpenPunctuation:
                case UnicodeCategory.ClosePunctuation:
                case UnicodeCategory.InitialQuotePunctuation:
                case UnicodeCategory.FinalQuotePunctuation:
                case UnicodeCategory.OtherPunctuation:
                    return true;
                default:
                    return false;
            }
        }

        private static HashSet<char> BuildIgnoredChars()
        {
            return new HashSet<char>
            {
                '…', '⋯', '.', '。', ',', '，', '、', '!', '！', '?', '？', '~', '～', '—', '-', '–', '·',
                '「', '」', '『', '』', '“', '”', '‘', '’', '（', '）', '(', ')', '[', ']',
                '【', '】', '《', '》', '〈', '〉', '［', '］', '｛', '｝', '{', '}',
                ':', '：', ';', '；', '"', '\'', '`'
            };
        }
    }
}
