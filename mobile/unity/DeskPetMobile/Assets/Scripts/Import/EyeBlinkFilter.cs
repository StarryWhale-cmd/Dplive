using System;
using System.Collections.Generic;
using System.Linq;
using Live2D.Cubism.Core;
using Live2D.Cubism.Framework;
using UnityEngine;

namespace DeskPet.Import
{
    /// <summary>
    /// 只允许 SDK 自动眨眼写真正的左右眼开合参数；模型 EyeBlink 组混入动作/物理参数时在运行时内存过滤。
    /// </summary>
    public static class EyeBlinkFilter
    {
        private static readonly string[] AllowedIds = { "ParamEyeLOpen", "ParamEyeROpen" };

        public static bool IsAllowedId(string id)
        {
            return id == "ParamEyeLOpen" || id == "ParamEyeROpen";
        }

        /// <summary>过滤后为空时保留原组并返回原 ids（不让模型不眨眼）。</summary>
        public static string[] FilterIds(IEnumerable<string> ids, Func<string, bool> exists, out bool preservedOriginal)
        {
            var source = ids != null ? ids.Where(id => !string.IsNullOrEmpty(id)).Distinct().ToArray() : Array.Empty<string>();
            var allowed = source.Where(id => IsAllowedId(id) && (exists == null || exists(id))).ToArray();
            if (allowed.Length == 0)
            {
                preservedOriginal = true;
                return source;
            }

            preservedOriginal = false;
            return allowed;
        }

        public static string[] ResolveFallbackIds(IEnumerable<string> parameterIds)
        {
            if (parameterIds == null) return Array.Empty<string>();
            return parameterIds.Where(IsAllowedId).Distinct().ToArray();
        }

        /// <summary>EyeBlink 组为空/缺失（没有任何 blink 标签）但有左右眼开合参数时，运行时补标签并启用 SDK 眨眼。</summary>
        public static List<string> ApplyFallback(CubismModel model, string modelName)
        {
            var added = new List<string>();
            if (model == null) return added;

            foreach (var parameter in model.Parameters)
            {
                var tags = parameter.GetComponents<CubismEyeBlinkParameter>();
                if (tags != null && tags.Length > 0) return added;
            }

            var fallbackIds = ResolveFallbackIds(model.Parameters.Select(p => p.Id));
            if (fallbackIds.Length == 0) return added;

            var controller = model.GetComponent<CubismEyeBlinkController>();
            if (controller == null)
            {
                controller = model.gameObject.AddComponent<CubismEyeBlinkController>();
            }

            var allowed = new HashSet<string>(fallbackIds);
            foreach (var parameter in model.Parameters)
            {
                if (!allowed.Contains(parameter.Id)) continue;
                parameter.gameObject.AddComponent<CubismEyeBlinkParameter>();
                added.Add(parameter.Id);
            }

            if (added.Count == 0) return added;
            controller.Refresh();
            Debug.Log("[EYEBLINK_FALLBACK] model=" + modelName + " added=" + string.Join(",", added));
            return added;
        }

        public static List<string> Apply(CubismModel model, string modelName)
        {
            var removed = new List<string>();
            if (model == null) return removed;
            var controller = model.GetComponent<CubismEyeBlinkController>();
            if (controller == null) return removed;

            var tagged = new List<CubismParameter>();
            var ids = new List<string>();
            foreach (var parameter in model.Parameters)
            {
                var tags = parameter.GetComponents<CubismEyeBlinkParameter>();
                if (tags == null || tags.Length == 0) continue;
                tagged.Add(parameter);
                ids.Add(parameter.Id);
            }

            if (tagged.Count == 0) return removed;
            var allowed = FilterIds(ids, id => true, out var preservedOriginal);
            if (preservedOriginal)
            {
                Debug.Log("[EYEBLINK_FILTER] model=" + modelName + " keptOriginal=empty removed=none");
                return removed;
            }

            var allowedSet = new HashSet<string>(allowed);
            foreach (var parameter in tagged)
            {
                if (allowedSet.Contains(parameter.Id)) continue;
                removed.Add(parameter.Id);
                foreach (var tag in parameter.GetComponents<CubismEyeBlinkParameter>())
                {
                    UnityEngine.Object.DestroyImmediate(tag);
                }
            }

            if (removed.Count == 0) return removed;
            controller.Refresh();
            Debug.Log("[EYEBLINK_FILTER] model=" + modelName + " removed=" + string.Join(",", removed));
            return removed;
        }
    }
}
