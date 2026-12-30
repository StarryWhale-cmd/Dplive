using Live2D.Cubism.Core;
using UnityEngine;

namespace DeskPet
{
    /// <summary>ParamBreath 幅度缩放：按 modelId 可调，默认 1.0 保持原行为。</summary>
    public static class PetBreath
    {
        public const float MinScale = 0.1f;
        public const float MaxScale = 1.5f;

        public static string ResolveModelId(PetSettings settings, string hostId, string libraryActiveId)
        {
            if (!string.IsNullOrEmpty(hostId)) return hostId;
            if (!string.IsNullOrEmpty(libraryActiveId)) return libraryActiveId;
            return settings != null ? (settings.activeModelId ?? string.Empty) : string.Empty;
        }

        public static float ScaleOf(PetSettings settings, string modelId)
        {
            if (settings == null) return 1f;
            return settings.GetBreathScale(string.IsNullOrEmpty(modelId) ? settings.activeModelId : modelId);
        }

        public static float ScaleValue(CubismParameter parameter, float raw, float scale)
        {
            if (parameter == null) return raw;
            if (Mathf.Abs(scale - 1f) < 0.0001f) return raw;
            var center = (parameter.DefaultValue + parameter.MaximumValue) * 0.5f;
            return Mathf.Clamp(center + (raw - center) * scale, parameter.MinimumValue, parameter.MaximumValue);
        }
    }
}
