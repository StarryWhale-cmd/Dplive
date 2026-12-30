using System.Collections.Generic;
using UnityEngine;

namespace DeskPet
{
    /// <summary>
    /// 台词表：照抄桌面版 reference/desktop-renderer/app.js 的 PET_LINES（手机端不含到点提醒）。
    /// 键名保持一致，剧情 / 睡意 / 互动都从这里取。
    /// </summary>
    public static class PetLines
    {
        private static readonly string[] OrderedKeyList =
        {
            "pokeHead", "pokeBody", "pokeLow", "swing", "hover",
            "ruaStart", "ruaEnd", "petShort", "petMid", "petLong",
            "pokeEar", "pokeHair", "pokeSkirt", "pokeTail",
            "sleepYawn", "sleepZzz", "wakeSurprise", "wakeYawn", "wakeLine"
        };

        private static readonly Dictionary<string, string[]> Lines =
            new Dictionary<string, string[]>
            {
                { "pokeHead", new[] { "唔…别点脑袋啦", "敲傻了怎么办", "头会晕的呀" } },
                { "pokeBody", new[] { "呀！", "痒……", "干嘛突然戳我" } },
                { "pokeLow", new[] { "那里不能戳！", "喂喂喂——", "讨厌啦" } },
                { "swing", new[] { "晕…晕了…", "别甩啦我要吐了", "转得我眼冒金星" } },
                { "hover", new[] { "在看什么呀？", "需要帮忙吗？", "我在这儿呢" } },
                { "ruaStart", new[] { "呼…", "唔…好舒服", "再揉揉…" } },
                { "ruaEnd", new[] { "呼啊…", "好啦好啦～", "嘿嘿…" } },
                { "petShort", new[] { "嘿嘿…", "唔…谢谢", "就摸这么一下呀" } },
                { "petMid", new[] { "好舒服…", "再摸一会儿嘛", "嗯…喜欢" } },
                { "petLong", new[] { "呼…要化掉了", "别走嘛…", "这么喜欢我呀" } },
                { "pokeEar", new[] { "耳、耳朵！", "别捏耳朵啦", "抖——" } },
                { "pokeHair", new[] { "别弄乱头发嘛", "刚梳好的！", "发丝会翘起来的" } },
                { "pokeSkirt", new[] { "裙、裙子！", "呀！别掀", "下面不能看！" } },
                { "pokeTail", new[] { "尾巴不能拽！", "呀——尾巴！", "尾巴是敏感部位…" } },
                { "sleepYawn", new[] { "唔啊…好困", "困了…", "眼皮好重…" } },
                { "sleepZzz", new[] { "Zzz…", "呼…呼…" } },
                { "wakeSurprise", new[] { "！", "唔…！", "谁！" } },
                { "wakeYawn", new[] { "啊——欠…", "唔…睡得好香" } },
                { "wakeLine", new[] { "唔…你回来啦", "刚睡着呢…", "……我才没睡" } },
            };

        /// <summary>所有键（顺序与设置面板/人设编辑器一致）。</summary>
        public static IReadOnlyList<string> OrderedKeys
        {
            get { return OrderedKeyList; }
        }

        /// <summary>键是否存在（做能力检查，避免拼错键名静默失效）。</summary>
        public static bool Has(string key)
        {
            return !string.IsNullOrEmpty(key) && Lines.ContainsKey(key);
        }

        /// <summary>随机取一句；键不存在返回空串（不抛异常）。</summary>
        public static string Pick(string key)
        {
            if (!Has(key))
            {
                return string.Empty;
            }

            var arr = InteractionProfileStore.GetActiveLines(key);
            if (arr == null || arr.Length == 0)
            {
                return string.Empty;
            }

            return arr[Random.Range(0, arr.Length)];
        }

        /// <summary>取固定的一条（测试用，避免随机性）。</summary>
        public static string At(string key, int index)
        {
            if (!Has(key))
            {
                return string.Empty;
            }

            var arr = InteractionProfileStore.GetActiveLines(key);
            if (arr == null || arr.Length == 0)
            {
                return string.Empty;
            }

            var safe = ((index % arr.Length) + arr.Length) % arr.Length;
            return arr[safe];
        }

        /// <summary>内置默认台词副本。</summary>
        public static string[] DefaultFor(string key)
        {
            string[] arr;
            if (string.IsNullOrEmpty(key) || !Lines.TryGetValue(key, out arr) || arr == null)
            {
                return new string[0];
            }

            return (string[])arr.Clone();
        }

        /// <summary>所有键（调试 / 自检用）。</summary>
        public static IEnumerable<string> AllKeys
        {
            get { return OrderedKeyList; }
        }
    }
}
