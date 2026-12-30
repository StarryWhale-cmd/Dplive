using System;
using System.Collections.Generic;
using System.Text;

namespace DeskPet
{
    /// <summary>
    /// 表情名解析：精确 → 别名链。作者包命名不统一（薇薇安没有 ＞＜/脸红），
    /// 别名只收录"明确列出的语义近似"，不做模糊匹配，避免戳一下随机命中黑脸/白眼。
    /// </summary>
    public static class ExpressionNames
    {
        /// <summary>目标名 → 候补（不含自身），首个在模型里存在的胜出。</summary>
        private static readonly Dictionary<string, string[]> Aliases =
            new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                { "脸红", new[] { "害羞", "blush", "红脸" } },
                { "＞＜", new[] { "慌张", "委屈", "害羞" } }
            };

        /// <summary>精确名 → 别名链 → null。</summary>
        public static string Resolve(string target, IReadOnlyList<string> names)
        {
            bool aliased;
            return Resolve(target, names, out aliased);
        }

        /// <summary>同上；aliased 表示命中的是别名链而不是精确名。</summary>
        public static string Resolve(string target, IReadOnlyList<string> names, out bool aliased)
        {
            aliased = false;
            if (string.IsNullOrEmpty(target) || names == null || names.Count == 0)
            {
                return null;
            }

            var exact = Find(target, names);
            if (exact != null)
            {
                return exact;
            }

            var chain = FindChain(target);
            if (chain == null)
            {
                return null;
            }

            foreach (var candidate in chain)
            {
                var hit = Find(candidate, names);
                if (hit != null)
                {
                    aliased = true;
                    return hit;
                }
            }

            return null;
        }

        /// <summary>在 names 里找等价名字；返回列表里的原名，找不到返回 null。</summary>
        public static string Find(string wanted, IReadOnlyList<string> names)
        {
            if (string.IsNullOrEmpty(wanted) || names == null)
            {
                return null;
            }

            var key = Normalize(wanted);
            foreach (var name in names)
            {
                if (name != null && Normalize(name) == key)
                {
                    return name;
                }
            }

            return null;
        }

        /// <summary>去空白、全角 ＞＜ 与半角 >&lt; 互认、忽略大小写。</summary>
        public static string Normalize(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            var trimmed = value.Trim();
            var builder = new StringBuilder(trimmed.Length);
            foreach (var c in trimmed)
            {
                if (c == '＞') builder.Append('>');
                else if (c == '＜') builder.Append('<');
                else builder.Append(char.ToLowerInvariant(c));
            }

            return builder.ToString();
        }

        private static string[] FindChain(string target)
        {
            var key = Normalize(target);
            foreach (var pair in Aliases)
            {
                if (Normalize(pair.Key) == key)
                {
                    return pair.Value;
                }
            }

            return null;
        }
    }
}
