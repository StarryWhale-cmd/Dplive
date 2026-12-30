using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace DeskPet.Story
{
    public sealed class StoryFontOption
    {
        public string Id;
        public string DisplayName;
        public string ResourceName;
    }

    /// <summary>
    /// 剧情字体选项：沿用桌面端 7 项名称，实际映射到项目内开源等效字体（OFL）。
    /// 缺资源/非法 id/当前文本缺字时回退系统默认字体，保证可读。
    /// </summary>
    public static class StoryFonts
    {
        private static readonly StoryFontOption[] OptionTable =
        {
            new StoryFontOption { Id = string.Empty, DisplayName = "系统默认", ResourceName = string.Empty },
            new StoryFontOption { Id = "yahei", DisplayName = "微软雅黑", ResourceName = "StoryFonts/NotoSansSC-Regular" },
            new StoryFontOption { Id = "song", DisplayName = "宋体", ResourceName = "StoryFonts/NotoSerifSC-Regular" },
            new StoryFontOption { Id = "kai", DisplayName = "楷体", ResourceName = "StoryFonts/StoryKai-Regular" },
            new StoryFontOption { Id = "deng", DisplayName = "等线", ResourceName = "StoryFonts/NotoSansSC-Light" },
            new StoryFontOption { Id = "hei", DisplayName = "黑体", ResourceName = "StoryFonts/NotoSansSC-Bold" },
            new StoryFontOption { Id = "serif", DisplayName = "衬线（阅读感）", ResourceName = "StoryFonts/NotoSerifSC-Regular" }
        };

        private static readonly Dictionary<string, Font> ResourceCache =
            new Dictionary<string, Font>(StringComparer.Ordinal);
        private static readonly HashSet<string> MissingResources =
            new HashSet<string>(StringComparer.Ordinal);

        public static IReadOnlyList<StoryFontOption> Options
        {
            get { return OptionTable; }
        }

        public static int Count
        {
            get { return OptionTable.Length; }
        }

        public static string Normalize(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return string.Empty;
            }

            var trimmed = id.Trim();
            for (var i = 0; i < OptionTable.Length; i++)
            {
                if (string.Equals(OptionTable[i].Id, trimmed, StringComparison.Ordinal))
                {
                    return OptionTable[i].Id;
                }
            }

            return string.Empty;
        }

        public static bool IsKnown(string id)
        {
            return Normalize(id).Length > 0 || string.IsNullOrEmpty(id);
        }

        public static string LabelFor(string id)
        {
            var normalized = Normalize(id);
            for (var i = 0; i < OptionTable.Length; i++)
            {
                if (string.Equals(OptionTable[i].Id, normalized, StringComparison.Ordinal))
                {
                    return OptionTable[i].DisplayName;
                }
            }

            return OptionTable[0].DisplayName;
        }

        public static int IndexOf(string id)
        {
            var normalized = Normalize(id);
            for (var i = 0; i < OptionTable.Length; i++)
            {
                if (string.Equals(OptionTable[i].Id, normalized, StringComparison.Ordinal))
                {
                    return i;
                }
            }

            return 0;
        }

        public static string Next(string id, int delta)
        {
            var index = IndexOf(id);
            var count = OptionTable.Length;
            var next = ((index + delta) % count + count) % count;
            return OptionTable[next].Id;
        }

        public static string ResourceNameFor(string id)
        {
            var normalized = Normalize(id);
            for (var i = 0; i < OptionTable.Length; i++)
            {
                if (string.Equals(OptionTable[i].Id, normalized, StringComparison.Ordinal))
                {
                    return OptionTable[i].ResourceName;
                }
            }

            return string.Empty;
        }

        public static Font LoadResource(string id)
        {
            var resource = ResourceNameFor(id);
            if (resource.Length == 0)
            {
                return null;
            }

            Font cached;
            if (ResourceCache.TryGetValue(resource, out cached) && cached != null)
            {
                return cached;
            }

            if (MissingResources.Contains(resource))
            {
                return null;
            }

            Font loaded = null;
            try
            {
                loaded = Resources.Load<Font>(resource);
            }
            catch (Exception)
            {
                loaded = null;
            }

            if (loaded == null)
            {
                MissingResources.Add(resource);
                Debug.LogWarning("[StoryFonts] 字体资源缺失，回退系统默认：" + resource);
                return null;
            }

            ResourceCache[resource] = loaded;
            return loaded;
        }

        public static bool HasAllGlyphs(Font font, string text)
        {
            if (font == null)
            {
                return false;
            }

            if (string.IsNullOrEmpty(text))
            {
                return true;
            }

            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (c == '\n' || c == '\r' || c == '\t')
                {
                    continue;
                }

                // 内置子集只覆盖 BMP；代理对/非 BMP 字符直接回退系统默认字体
                if (char.IsSurrogate(c))
                {
                    return false;
                }
            }

            try
            {
                const int checkSize = 32;
                font.RequestCharactersInTexture(text, checkSize, FontStyle.Normal);
                for (var i = 0; i < text.Length; i++)
                {
                    var c = text[i];
                    if (c == '\n' || c == '\r' || c == '\t')
                    {
                        continue;
                    }

                    CharacterInfo info;
                    if (!font.GetCharacterInfo(c, out info, checkSize, FontStyle.Normal))
                    {
                        return false;
                    }

                    // 缺字/未定义字形在动态字体里仍可能返回 true，但宽高与步进为 0
                    if (info.width <= 0f && info.advance <= 0f)
                    {
                        return false;
                    }
                }
            }
            catch (Exception)
            {
                return false;
            }

            return true;
        }

        public static Font Resolve(string family, string text, Font systemDefault)
        {
            var fallback = systemDefault != null
                ? systemDefault
                : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var normalized = Normalize(family);
            if (normalized.Length == 0)
            {
                return fallback;
            }

            var font = LoadResource(normalized);
            if (font == null)
            {
                return fallback;
            }

            if (!HasAllGlyphs(font, text))
            {
                return fallback;
            }

            return font;
        }

        public static Font Apply(Text text, string family, string content, Font systemDefault)
        {
            if (text == null)
            {
                return null;
            }

            var resolved = Resolve(family, content, systemDefault);
            text.font = resolved;
            return resolved;
        }

        public static void ClearCacheForTest()
        {
            ResourceCache.Clear();
            MissingResources.Clear();
        }
    }
}
