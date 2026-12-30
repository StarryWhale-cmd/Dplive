using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeskPet
{
    public sealed class CustomPresetSlider
    {
        public readonly string Key;
        public readonly string Label;
        public readonly string[] ParamIds;

        public CustomPresetSlider(string key, string label, params string[] paramIds)
        {
            Key = key;
            Label = label;
            ParamIds = paramIds ?? new string[0];
        }
    }

    public sealed class CustomPresetParamSpec
    {
        public readonly string Id;
        public readonly string Label;
        public readonly string Group;
        public readonly bool IsCommon;
        public readonly float Min;
        public readonly float Max;
        public readonly float Step;
        public readonly float Def;

        public CustomPresetParamSpec(string id, string label, string group, bool isCommon,
            float min, float max, float step, float def)
        {
            Id = id;
            Label = label;
            Group = group;
            IsCommon = isCommon;
            Min = min;
            Max = max;
            Step = step;
            Def = def;
        }
    }

    /// <summary>
    /// 桌面 TUNE_SPEC 标准参数的移动端目录（模型驱动过滤）、比例↔原值映射与预设能力解析（纯逻辑）。
    /// key7/key9 属模型专属开关，v1 不纳入；其余标准项缺参时按当前模型隐藏/置灰。
    /// </summary>
    public static class CustomPresetCatalog
    {
        public const int MaxNameLength = 20;
        public const int MaxExpressionNames = 12;
        public const int MaxExpressionNameLength = 64;
        public const int MaxMotionNameLength = 64;
        public const float DefaultDuration = 10f;
        public const float MinAutoDuration = 2f;
        public const float MaxDuration = 60f;
        public const float DefaultFade = 0.25f;
        public const float MaxFade = 2f;
        public const float CleanupSeconds = 1.2f;
        public const float IdleManualDuration = 3f;

        public static readonly string[] ExcludedDesktopParamIds =
        {
            "key7",
            "key9"
        };

        public static readonly CustomPresetParamSpec[] ParamSpecs =
        {
            new CustomPresetParamSpec("ParamEyeLOpen", "左眼开", "眼睛", true, 0f, 1.5f, 0.01f, 1f),
            new CustomPresetParamSpec("ParamEyeROpen", "右眼开", "眼睛", true, 0f, 1.5f, 0.01f, 1f),
            new CustomPresetParamSpec("LEyeSquint", "左眼眯", "眼睛", false, 0f, 1f, 0.01f, 0f),
            new CustomPresetParamSpec("REyeSquint", "右眼眯", "眼睛", false, 0f, 1f, 0.01f, 0f),
            new CustomPresetParamSpec("EyeSmile", "笑眼", "眼睛", false, -1f, 1f, 0.01f, 0f),
            new CustomPresetParamSpec("ParamEyeBallX", "眼珠 X", "眼睛", true, -1f, 1f, 0.01f, 0f),
            new CustomPresetParamSpec("ParamEyeBallY", "眼珠 Y", "眼睛", true, -1f, 1f, 0.01f, 0f),
            new CustomPresetParamSpec("ParamBrowLY", "左眉 Y", "眉毛", true, -1f, 1f, 0.01f, 0f),
            new CustomPresetParamSpec("ParamBrowRY", "右眉 Y", "眉毛", true, -1f, 1f, 0.01f, 0f),
            new CustomPresetParamSpec("ParamBrowLAngle", "左眉角度", "眉毛", false, -1f, 1f, 0.01f, 0f),
            new CustomPresetParamSpec("ParamBrowRAngle", "右眉角度", "眉毛", false, -1f, 1f, 0.01f, 0f),
            new CustomPresetParamSpec("BrowInnerUp", "眉内抬", "眉毛", false, 0f, 1f, 0.01f, 0f),
            new CustomPresetParamSpec("ParamMouthForm", "嘴型", "嘴", true, -1f, 1f, 0.01f, 0f),
            new CustomPresetParamSpec("ParamMouthOpenY", "张嘴", "嘴", true, 0f, 1f, 0.01f, 0f),
            new CustomPresetParamSpec("TongueOut", "吐舌头", "嘴", false, 0f, 1f, 0.01f, 0f),
            new CustomPresetParamSpec("JawOpen", "下巴开合", "嘴", false, 0f, 1f, 0.01f, 0f),
            new CustomPresetParamSpec("ParamTongueUpDown", "舌头上下", "嘴", false, -1f, 1f, 0.01f, 0f),
            new CustomPresetParamSpec("ParamTongueWidth", "舌头宽窄", "嘴", false, -1f, 1f, 0.01f, 0f),
            new CustomPresetParamSpec("Mouthpucker", "撅嘴", "嘴", false, 0f, 1f, 0.01f, 0f),
            new CustomPresetParamSpec("MouthFunnel", "漏斗嘴", "嘴", false, 0f, 1f, 0.01f, 0f),
            new CustomPresetParamSpec("REyes1", "右眼眶 1（眼角上）", "眼睑/眼角", false, -1f, 1f, 0.01f, 0f),
            new CustomPresetParamSpec("REyes2", "右眼眶 2（眼角下）", "眼睑/眼角", false, -1f, 1f, 0.01f, 0f),
            new CustomPresetParamSpec("LEyes1", "左眼眶 1（眼角上）", "眼睑/眼角", false, -1f, 1f, 0.01f, 0f),
            new CustomPresetParamSpec("LEyes2", "左眼眶 2（眼角下）", "眼睑/眼角", false, -1f, 1f, 0.01f, 0f),
            new CustomPresetParamSpec("ShockL", "左眼皮变形（Shock）", "眼睑/眼角", false, -1f, 1f, 0.01f, 0f),
            new CustomPresetParamSpec("ShockR", "右眼皮变形（Shock）", "眼睑/眼角", false, -1f, 1f, 0.01f, 0f),
            new CustomPresetParamSpec("ParamBrowLAngleSmoothing", "左眉角度过渡", "眼睑/眼角", false, -1f, 1f, 0.01f, 0f),
            new CustomPresetParamSpec("ParamBrowRAngleSmoothing", "右眉角度过渡", "眼睑/眼角", false, -1f, 1f, 0.01f, 0f),
            new CustomPresetParamSpec("ParamAngleX", "头 X（左右）", "头", true, -30f, 30f, 1f, 0f),
            new CustomPresetParamSpec("ParamAngleY", "头 Y（上下）", "头", true, -30f, 30f, 1f, 0f),
            new CustomPresetParamSpec("ParamAngleZ", "头 Z（歪）", "头", true, -30f, 30f, 1f, 0f)
        };

        public static readonly string[] CommonParamIds =
        {
            "ParamMouthOpenY",
            "ParamMouthForm",
            "ParamEyeLOpen",
            "ParamEyeROpen",
            "ParamEyeBallX",
            "ParamEyeBallY",
            "ParamBrowLY",
            "ParamBrowRY",
            "ParamAngleX",
            "ParamAngleY",
            "ParamAngleZ"
        };

        // 视觉验证确认/疑似无效或低效的“更多参数”：UI 折叠进高级参数警示区；常用 11 项不进此表。
        public static readonly string[] AdvancedParamIds =
        {
            "LEyeSquint",
            "REyeSquint",
            "EyeSmile",
            "ParamBrowLAngle",
            "ParamBrowRAngle",
            "BrowInnerUp",
            "TongueOut",
            "JawOpen",
            "ParamTongueUpDown",
            "ParamTongueWidth",
            "Mouthpucker",
            "MouthFunnel",
            "ShockL",
            "ShockR",
            "ParamBrowLAngleSmoothing",
            "ParamBrowRAngleSmoothing"
        };

        // 常用 11 项中跨分辨率/模型视觉验证为低效或无效、但产品要求必须始终显示的项：
        // 仍留在顶部常用区，不隐藏/不折叠，只加可能无明显视觉变化的持续提示。
        public static readonly string[] CommonWarningParamIds =
        {
            "ParamMouthForm"
        };

        public static readonly string[] AllowedParamIds = BuildAllowedParamIds();

        public static readonly string[] GroupOrder =
        {
            "眼睛",
            "眉毛",
            "嘴",
            "眼睑/眼角",
            "头"
        };

        public static readonly CustomPresetSlider[] Sliders =
        {
            new CustomPresetSlider("mouth", "嘴型", "ParamMouthForm"),
            new CustomPresetSlider("eyes", "眼睛开合", "ParamEyeLOpen", "ParamEyeROpen"),
            new CustomPresetSlider("browY", "眉毛高低", "ParamBrowLY", "ParamBrowRY"),
            new CustomPresetSlider("browAngle", "眉毛角度", "ParamBrowLAngle", "ParamBrowRAngle")
        };

        private static string[] BuildAllowedParamIds()
        {
            var ids = new string[ParamSpecs.Length];
            for (var i = 0; i < ParamSpecs.Length; i++)
            {
                ids[i] = ParamSpecs[i].Id;
            }

            return ids;
        }

        public static CustomPresetParamSpec FindParamSpec(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return null;
            }

            for (var i = 0; i < ParamSpecs.Length; i++)
            {
                if (ParamSpecs[i].Id == id)
                {
                    return ParamSpecs[i];
                }
            }

            return null;
        }

        public static bool IsCommonParam(string id)
        {
            var spec = FindParamSpec(id);
            return spec != null && spec.IsCommon;
        }

        public static bool IsAdvancedParam(string id)
        {
            if (string.IsNullOrEmpty(id) || IsCommonParam(id))
            {
                return false;
            }

            for (var i = 0; i < AdvancedParamIds.Length; i++)
            {
                if (AdvancedParamIds[i] == id) return true;
            }

            return false;
        }

        public static bool IsCommonWarningParam(string id)
        {
            if (string.IsNullOrEmpty(id) || !IsCommonParam(id)) return false;
            for (var i = 0; i < CommonWarningParamIds.Length; i++)
            {
                if (CommonWarningParamIds[i] == id) return true;
            }

            return false;
        }

        public static bool IsVisualWarningParam(string id)
        {
            return IsAdvancedParam(id) || IsCommonWarningParam(id);
        }

        public static bool IsAllowedParamId(string id)
        {
            return FindParamSpec(id) != null;
        }

        public static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        /// <summary>-1..1 比例 → 参数原值（相对 DefaultValue，分别向 min/max 插值）。</summary>
        public static float RatioToValue(float ratio, float min, float def, float max)
        {
            if (!IsFinite(min) || !IsFinite(def) || !IsFinite(max))
            {
                return IsFinite(def) ? def : 0f;
            }

            if (max <= min)
            {
                return Mathf.Clamp(def, min, max);
            }

            var safeDef = Mathf.Clamp(def, min, max);
            if (!IsFinite(ratio))
            {
                ratio = 0f;
            }

            ratio = Mathf.Clamp(ratio, -1f, 1f);
            var value = ratio >= 0f
                ? Mathf.Lerp(safeDef, max, ratio)
                : Mathf.Lerp(safeDef, min, -ratio);
            return Mathf.Clamp(value, min, max);
        }

        /// <summary>参数原值 → -1..1 比例；反算与 RatioToValue 互逆（钳制到当前范围）。</summary>
        public static float ValueToRatio(float value, float min, float def, float max)
        {
            if (!IsFinite(min) || !IsFinite(def) || !IsFinite(max) || max <= min)
            {
                return 0f;
            }

            var safeDef = Mathf.Clamp(def, min, max);
            var safeValue = IsFinite(value) ? Mathf.Clamp(value, min, max) : safeDef;
            if (safeValue >= safeDef)
            {
                var span = max - safeDef;
                return span <= 0.000001f ? 0f : Mathf.Clamp01((safeValue - safeDef) / span);
            }

            var downSpan = safeDef - min;
            return downSpan <= 0.000001f ? 0f : -Mathf.Clamp01((safeDef - safeValue) / downSpan);
        }

        public static List<CustomPreset> ForModel(IReadOnlyList<CustomPreset> presets, string modelId)
        {
            var result = new List<CustomPreset>();
            if (presets == null)
            {
                return result;
            }

            var key = modelId ?? string.Empty;
            for (var i = 0; i < presets.Count; i++)
            {
                var preset = presets[i];
                if (preset != null && (preset.modelId ?? string.Empty) == key)
                {
                    result.Add(preset);
                }
            }

            return result;
        }

        /// <summary>待机池候选：当前模型且已加入待机，并且至少有一项当前皮套可应用内容。</summary>
        public static List<CustomPreset> GetIdleCandidates(IReadOnlyList<CustomPreset> presets,
            string modelId, IReadOnlyList<string> expressionNames,
            IReadOnlyList<string> motionNames, IReadOnlyList<string> paramIds)
        {
            var result = new List<CustomPreset>();
            if (presets == null)
            {
                return result;
            }

            var key = modelId ?? string.Empty;
            for (var i = 0; i < presets.Count; i++)
            {
                var preset = presets[i];
                if (preset == null || !preset.idleEnabled)
                {
                    continue;
                }

                if (!string.Equals(preset.modelId ?? string.Empty, key, StringComparison.Ordinal))
                {
                    continue;
                }

                var resolution = Resolve(preset, expressionNames, motionNames, paramIds);
                if (!resolution.HasApplicable)
                {
                    continue;
                }

                result.Add(preset);
            }

            return result;
        }

        /// <summary>按当前模型真实能力解析预设：缺失项单独列出，不假装可用，不走别名链。</summary>
        public static CustomPresetResolution Resolve(CustomPreset preset,
            IReadOnlyList<string> expressionNames,
            IReadOnlyList<string> motionNames,
            IReadOnlyList<string> paramIds)
        {
            var resolution = new CustomPresetResolution();
            if (preset == null)
            {
                return resolution;
            }

            if (preset.expressionNames != null && preset.expressionNames.Count > 0)
            {
                resolution.ExpressionsSpecified = true;
                foreach (var raw in preset.expressionNames)
                {
                    var name = (raw ?? string.Empty).Trim();
                    if (name.Length == 0)
                    {
                        continue;
                    }

                    var hit = ExpressionNames.Find(name, expressionNames);
                    if (hit == null)
                    {
                        if (!resolution.MissingExpressions.Contains(name))
                        {
                            resolution.MissingExpressions.Add(name);
                        }
                        continue;
                    }

                    if (!resolution.Expressions.Contains(hit))
                    {
                        resolution.Expressions.Add(hit);
                    }
                }
            }

            if (!string.IsNullOrEmpty(preset.motionName))
            {
                var motion = preset.motionName.Trim();
                if (motion.Length > 0 && !string.Equals(motion, "IDLE", StringComparison.Ordinal))
                {
                    resolution.MotionSpecified = true;
                    if (ContainsOrdinal(motionNames, motion))
                    {
                        resolution.MotionName = motion;
                    }
                    else
                    {
                        resolution.MissingMotion = motion;
                    }
                }
            }

            if (preset.@params != null && preset.@params.Count > 0)
            {
                resolution.ParamsSpecified = true;
                foreach (var raw in preset.@params)
                {
                    if (raw == null)
                    {
                        continue;
                    }

                    var id = (raw.id ?? string.Empty).Trim();
                    if (!IsAllowedParamId(id))
                    {
                        continue;
                    }

                    if (!ContainsOrdinal(paramIds, id))
                    {
                        if (!resolution.MissingParams.Contains(id))
                        {
                            resolution.MissingParams.Add(id);
                        }
                        continue;
                    }

                    if (!IsFinite(raw.value))
                    {
                        continue;
                    }

                    var existing = -1;
                    for (var i = 0; i < resolution.Params.Count; i++)
                    {
                        if (resolution.Params[i].id == id)
                        {
                            existing = i;
                            break;
                        }
                    }

                    if (existing >= 0)
                    {
                        resolution.Params[existing].value = raw.value;
                    }
                    else
                    {
                        resolution.Params.Add(new CustomPresetParam { id = id, value = raw.value });
                    }
                }
            }

            return resolution;
        }

        private static bool ContainsOrdinal(IReadOnlyList<string> values, string wanted)
        {
            if (values == null || string.IsNullOrEmpty(wanted))
            {
                return false;
            }

            for (var i = 0; i < values.Count; i++)
            {
                if (string.Equals(values[i], wanted, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }
    }

    public sealed class CustomPresetResolution
    {
        public bool ExpressionsSpecified;
        public bool MotionSpecified;
        public bool ParamsSpecified;
        public readonly List<string> Expressions = new List<string>();
        public readonly List<string> MissingExpressions = new List<string>();
        public string MotionName = string.Empty;
        public string MissingMotion = string.Empty;
        public readonly List<CustomPresetParam> Params = new List<CustomPresetParam>();
        public readonly List<string> MissingParams = new List<string>();

        public bool HasApplicable
        {
            get
            {
                return Expressions.Count > 0 || !string.IsNullOrEmpty(MotionName)
                    || Params.Count > 0;
            }
        }
    }
}
