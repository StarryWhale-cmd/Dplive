using System;
using System.Collections.Generic;
using Live2D.Cubism.Core;

namespace DeskPet.Story
{
    /// <summary>剧情节点 preset:名字 的数值参数解析；只取自定义预设的 @params，不播放动作/表情。</summary>
    public static class StoryPresetSupport
    {
        public const string Prefix = "preset:";
        public static Func<string> ModelIdOverrideForTest;
        public static Func<List<string>> ParamIdsOverrideForTest;

        public static bool IsPresetRaw(string raw)
        {
            return !string.IsNullOrEmpty(raw) && raw.Trim().StartsWith(Prefix, StringComparison.Ordinal);
        }

        public static string NameFromRaw(string raw)
        {
            if (!IsPresetRaw(raw)) return string.Empty;
            return raw.Trim().Substring(Prefix.Length).Trim();
        }

        public static string RawFromName(string name)
        {
            return Prefix + (name ?? string.Empty).Trim();
        }

        public static string CurrentModelId(ModelHost host = null)
        {
            if (ModelIdOverrideForTest != null)
            {
                var overrideId = ModelIdOverrideForTest();
                if (!string.IsNullOrEmpty(overrideId)) return overrideId;
            }
            if (host == null) host = UnityEngine.Object.FindObjectOfType<ModelHost>();
            if (host != null && !string.IsNullOrEmpty(host.CurrentId)) return host.CurrentId;
            return SettingsStore.Current != null ? (SettingsStore.Current.activeModelId ?? string.Empty) : string.Empty;
        }

        public static List<string> ParamIdsFromModel(CubismModel model)
        {
            var result = new List<string>();
            if (model == null || model.Parameters == null) return result;
            for (var i = 0; i < model.Parameters.Length; i++)
            {
                var parameter = model.Parameters[i];
                if (parameter != null && !string.IsNullOrEmpty(parameter.Id) && !result.Contains(parameter.Id))
                {
                    result.Add(parameter.Id);
                }
            }
            return result;
        }

        public static List<string> CurrentParamIds(ModelHost host = null)
        {
            if (ParamIdsOverrideForTest != null)
            {
                var overrideIds = ParamIdsOverrideForTest();
                if (overrideIds != null) return overrideIds;
            }
            if (host == null) host = UnityEngine.Object.FindObjectOfType<ModelHost>();
            if (host != null && host.CurrentModel != null)
            {
                return ParamIdsFromModel(host.CurrentModel);
            }
            return new List<string>();
        }

        /// <summary>按当前模型取同名预设的数值参数；同名多个取第一个有有效数值参数的；不读取动作/表情名。</summary>
        public static bool TryResolveParams(string name, string modelId, IReadOnlyList<string> paramIds,
            out List<CustomPresetParam> values)
        {
            values = null;
            if (string.IsNullOrEmpty(name) || paramIds == null) return false;
            var settings = SettingsStore.Current;
            if (settings == null || settings.customPresets == null) return false;
            var list = CustomPresetCatalog.ForModel(settings.customPresets, modelId);
            var wanted = name.Trim();
            for (var i = 0; i < list.Count; i++)
            {
                var preset = list[i];
                if (preset == null || string.IsNullOrEmpty(preset.name)) continue;
                if (!string.Equals(preset.name.Trim(), wanted, StringComparison.Ordinal)) continue;
                var resolution = CustomPresetCatalog.Resolve(preset, Array.Empty<string>(), Array.Empty<string>(), paramIds);
                if (resolution.Params == null || resolution.Params.Count == 0) continue;
                values = new List<CustomPresetParam>(resolution.Params.Count);
                for (var p = 0; p < resolution.Params.Count; p++)
                {
                    var item = resolution.Params[p];
                    if (item == null || string.IsNullOrEmpty(item.id)) continue;
                    if (float.IsNaN(item.value) || float.IsInfinity(item.value)) continue;
                    values.Add(new CustomPresetParam { id = item.id, value = item.value });
                }
                if (values.Count > 0) return true;
                values = null;
            }
            return false;
        }

        /// <summary>工作台下拉可列出的当前模型预设名：按现有顺序去重，且至少有一个有效数值参数。</summary>
        public static List<string> AvailableNames(string modelId, IReadOnlyList<string> paramIds)
        {
            var result = new List<string>();
            if (paramIds == null) return result;
            var settings = SettingsStore.Current;
            if (settings == null || settings.customPresets == null) return result;
            var list = CustomPresetCatalog.ForModel(settings.customPresets, modelId);
            for (var i = 0; i < list.Count; i++)
            {
                var preset = list[i];
                if (preset == null || string.IsNullOrEmpty(preset.name)) continue;
                var name = preset.name.Trim();
                if (name.Length == 0 || result.Contains(name)) continue;
                var resolution = CustomPresetCatalog.Resolve(preset, Array.Empty<string>(), Array.Empty<string>(), paramIds);
                if (resolution.Params == null || resolution.Params.Count == 0) continue;
                result.Add(name);
            }
            return result;
        }

        public static void ResetTestOverrides()
        {
            ModelIdOverrideForTest = null;
            ParamIdsOverrideForTest = null;
        }
    }
}
