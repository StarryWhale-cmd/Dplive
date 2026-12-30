using System.Collections.Generic;

namespace DeskPet
{
    /// <summary>
    /// 戳表情槽位：头部/身体各一个，默认自动（精确 → 别名），也可指定具体表情或关闭。
    /// 槽位按 modelId 持久化；配置的名字在当前模型不存在时回退自动，不改写存档。
    /// </summary>
    public static class PokeExpressionResolver
    {
        public const string Auto = "auto";
        public const string None = "none";

        public const string HeadTarget = "＞＜";
        public const string BodyTarget = "脸红";

        public static bool IsBodyZone(PetZone zone)
        {
            return zone == PetZone.Chest || zone == PetZone.Skirt || zone == PetZone.Leg;
        }

        /// <summary>返回要播放的表情名；null 表示不播放。</summary>
        public static string Resolve(string slot, string target, IReadOnlyList<string> names)
        {
            if (slot == None)
            {
                return null;
            }

            if (!string.IsNullOrEmpty(slot) && slot != Auto)
            {
                var exact = ExpressionNames.Find(slot, names);
                if (exact != null)
                {
                    return exact;
                }

                // 配置的表情在当前模型不存在：回退自动，而不是静默不播
            }

            return ExpressionNames.Resolve(target, names);
        }

        public static string ResolveForModel(PetSettings settings, string modelId, bool bodyZone,
            IReadOnlyList<string> names)
        {
            var slot = FindSlot(settings, modelId);
            var configured = slot == null ? Auto : (bodyZone ? slot.body : slot.head);
            if (string.IsNullOrEmpty(configured))
            {
                configured = Auto;
            }

            return Resolve(configured, bodyZone ? BodyTarget : HeadTarget, names);
        }

        public static PokeExpressionSlot FindSlot(PetSettings settings, string modelId)
        {
            if (settings == null || settings.pokeExpressions == null)
            {
                return null;
            }

            var key = modelId ?? string.Empty;
            foreach (var slot in settings.pokeExpressions)
            {
                if (slot != null && slot.modelId == key)
                {
                    return slot;
                }
            }

            return null;
        }
    }
}
