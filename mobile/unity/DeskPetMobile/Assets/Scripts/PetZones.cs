using UnityEngine;

namespace DeskPet
{
    /// <summary>点触部位（交接说明步骤 3：耳/发/脸/胸/裙/尾/腿，桌面版还细分了头顶与身体）。</summary>
    public enum PetZone
    {
        None = 0,
        Ear = 1,
        Hair = 2,
        Face = 3,
        Head = 4,
        Chest = 5,
        Skirt = 6,
        Body = 7,
        Tail = 8,
        Leg = 9
    }

    /// <summary>
    /// 部位判定：照抄桌面版 app.js 的 partAt()。
    /// 坐标定义：
    ///   u = (x - 模型中心) / 模型宽度，范围 -0.5 ~ 0.5（左负右正）
    ///   v = (模型顶部 - y) / 模型高度，范围 0（头顶）~ 1（脚底）
    /// </summary>
    public static class PetZones
    {
        public static PetZone Classify(float u, float v)
        {
            // 兽耳：最上面且偏离中线
            if (v >= 0f && v < 0.17f && Mathf.Abs(u) > 0.10f)
            {
                return PetZone.Ear;
            }

            if (v >= 0f && v < 0.34f)
            {
                if (Mathf.Abs(u) > 0.15f)
                {
                    return PetZone.Hair;   // 两侧头发
                }

                if (v < 0.17f)
                {
                    return PetZone.Hair;   // 头顶发
                }

                if (v < 0.29f)
                {
                    return PetZone.Face;
                }

                return PetZone.Head;
            }

            if (v < 0.42f)
            {
                return PetZone.Chest;
            }

            if (v < 0.58f)
            {
                return Mathf.Abs(u) < 0.30f ? PetZone.Skirt : PetZone.Body;
            }

            if (v < 0.94f && u > 0.12f)
            {
                return PetZone.Tail;       // 尾巴在右后方
            }

            return PetZone.Leg;
        }

        /// <summary>部位 → 台词键（和桌面版同一套 PET_LINES 键名）。</summary>
        public static string LineKey(PetZone zone)
        {
            switch (zone)
            {
                case PetZone.Ear: return "pokeEar";
                case PetZone.Hair: return "pokeHair";
                case PetZone.Face: return "pokeHead";
                case PetZone.Head: return "pokeHead";
                case PetZone.Chest: return "pokeBody";
                case PetZone.Skirt: return "pokeSkirt";
                case PetZone.Body: return "pokeBody";
                case PetZone.Tail: return "pokeTail";
                case PetZone.Leg: return "pokeLow";
                default: return "pokeBody";
            }
        }

        /// <summary>世界坐标 → 归一化 (u, v)。模型包围盒由调用方给。</summary>
        public static Vector2 ToNormalized(Vector3 world, Bounds bounds)
        {
            var u = bounds.size.x > 1e-6f ? (world.x - bounds.center.x) / bounds.size.x : 0f;
            var v = bounds.size.y > 1e-6f ? (bounds.max.y - world.y) / bounds.size.y : 0.5f;
            return new Vector2(u, v);
        }

        public static PetZone ClassifyWorld(Vector3 world, Bounds bounds)
        {
            var uv = ToNormalized(world, bounds);
            return Classify(uv.x, uv.y);
        }
    }
}
