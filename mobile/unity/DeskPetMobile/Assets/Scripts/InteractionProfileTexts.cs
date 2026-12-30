using System.Collections.Generic;

namespace DeskPet
{
    /// <summary>互动人设编辑器用户可见文案集中处（中文集中管理，便于后续本地化）。</summary>
    public static class InteractionProfileTexts
    {
        public const string EntryButton = "人设编辑器";
        public const string PanelTitle = "人设编辑器";
        public const string ModelFormat = "当前皮套：{0}";
        public const string FieldHint = "每行一句，随机候选";
        public const string FieldPlaceholder = "每行一句，随机抽取；留空恢复默认";
        public const string DisabledNoPart = "当前模型无此部位";
        public const string DisabledProbeFailed = "无法探测模型部位";
        public const string DisabledReserved = "未启用（预留）";
        public const string IdleChatSection = "待机闲聊（单独区）";
        public const string IdleChatLabel = "待机闲聊";
        public const string RestoreDefaults = "恢复默认";
        public const string Export = "导出 profile.json";
        public const string Close = "关闭";
        public const string Saved = "已保存";
        public const string SaveFailed = "保存失败，请重试";
        public const string Restored = "已恢复默认";
        public const string Exporting = "正在导出…";
        public const string Exported = "已导出 profile.json";
        public const string ExportCancelled = "已取消导出";
        public const string ExportFailedFormat = "导出失败：{0}";
        public const string BrowserFallbackModel = "模型";

        private static readonly Dictionary<string, string> Labels = new Dictionary<string, string>
        {
            { "pokeHead", "戳头" },
            { "pokeBody", "戳身" },
            { "pokeLow", "戳腿" },
            { "swing", "甩晕" },
            { "hover", "悬停" },
            { "ruaStart", "摸头开始" },
            { "ruaEnd", "摸头结束" },
            { "petShort", "短摸" },
            { "petMid", "中摸" },
            { "petLong", "长摸" },
            { "pokeEar", "戳耳" },
            { "pokeHair", "戳头发" },
            { "pokeSkirt", "戳裙" },
            { "pokeTail", "戳尾巴" },
            { "sleepYawn", "睡意哈欠" },
            { "sleepZzz", "睡着" },
            { "wakeSurprise", "惊醒" },
            { "wakeYawn", "醒来哈欠" },
            { "wakeLine", "醒来台词" },
            { "idleChat", "待机闲聊" }
        };

        public static string LabelFor(string key)
        {
            string label;
            return !string.IsNullOrEmpty(key) && Labels.TryGetValue(key, out label)
                ? label
                : string.Empty;
        }
    }
}
