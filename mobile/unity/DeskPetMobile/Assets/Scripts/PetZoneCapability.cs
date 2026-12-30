using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using Live2D.Cubism.Core;
using Live2D.Cubism.Framework;
using Live2D.Cubism.Rendering;
using UnityEngine;

namespace DeskPet
{
    /// <summary>
    /// 当前模型的部位能力：按 cdi3 部件名 / ArtMesh 名的明确 token（独立词、camelCase、下划线/数字分隔）
    /// 或中文部位词识别，并要求同名 drawable 实际可见（MeshRenderer.enabled、非隐藏、透明度 > 0）
    /// 且绘制几何采样落在对应 zone；无模型或探测失败保守返回空 zone。
    /// </summary>
    public sealed class PetZoneCapability
    {
        public static readonly string[] ReservedKeyList =
        {
            "hover", "petShort", "petMid", "petLong", "wakeSurprise", "wakeYawn"
        };

        private const float MinVisibleOpacity = 0.01f;

        private static readonly PetZone[] ZoneOrder =
        {
            PetZone.Ear, PetZone.Hair, PetZone.Face, PetZone.Head, PetZone.Chest,
            PetZone.Skirt, PetZone.Body, PetZone.Tail, PetZone.Leg
        };

        private static bool _opacityAccessorReady;
        private static PropertyInfo _taskableModelProp;
        private static PropertyInfo _unmanagedModelProp;
        private static PropertyInfo _unmanagedDrawablesProp;
        private static PropertyInfo _unmanagedOpacitiesProp;
        private static PropertyInfo _floatViewIndexerProp;
        private static FieldInfo _rendererOpacityField;
        private static FieldInfo _drawableIndexField;

        private readonly HashSet<PetZone> _zones;
        private readonly bool _probeOk;
        private readonly string _modelId;
        private readonly string _detail;

        private PetZoneCapability(string modelId, bool probeOk, HashSet<PetZone> zones, string detail)
        {
            _modelId = modelId ?? string.Empty;
            _probeOk = probeOk;
            _zones = zones ?? new HashSet<PetZone>();
            _detail = detail ?? string.Empty;
        }

        public static IReadOnlyList<string> ReservedKeys
        {
            get { return ReservedKeyList; }
        }

        public string ModelId
        {
            get { return _modelId; }
        }

        public bool ProbeOk
        {
            get { return _probeOk; }
        }

        public IReadOnlyList<PetZone> AvailableZones
        {
            get
            {
                var result = new List<PetZone>();
                for (var i = 0; i < ZoneOrder.Length; i++)
                {
                    if (_zones.Contains(ZoneOrder[i]))
                    {
                        result.Add(ZoneOrder[i]);
                    }
                }

                return result;
            }
        }

        /// <summary>当前模型由 zone 映射出的可用戳键（去重保序）。</summary>
        public IReadOnlyList<string> AvailablePokeKeys
        {
            get
            {
                var result = new List<string>();
                for (var i = 0; i < ZoneOrder.Length; i++)
                {
                    var zone = ZoneOrder[i];
                    if (!_zones.Contains(zone)) continue;
                    var key = PetZones.LineKey(zone);
                    if (!result.Contains(key))
                    {
                        result.Add(key);
                    }
                }

                return result;
            }
        }

        public string DetailForLog()
        {
            var sb = new StringBuilder();
            sb.Append("ok=").Append(_probeOk ? "True" : "False");
            sb.Append(" model=[").Append(_modelId).Append("]");
            sb.Append(" zones=[");
            var first = true;
            for (var i = 0; i < ZoneOrder.Length; i++)
            {
                if (!_zones.Contains(ZoneOrder[i])) continue;
                if (!first) sb.Append(",");
                first = false;
                sb.Append(ZoneOrder[i]);
            }

            sb.Append("] keys=[");
            var keys = AvailablePokeKeys;
            for (var i = 0; i < keys.Count; i++)
            {
                if (i > 0) sb.Append(",");
                sb.Append(keys[i]);
            }

            sb.Append("] ").Append(_detail);
            return sb.ToString();
        }

        public bool IsZoneAvailable(PetZone zone)
        {
            return zone != PetZone.None && _zones.Contains(zone);
        }

        public static bool IsReservedKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            for (var i = 0; i < ReservedKeyList.Length; i++)
            {
                if (ReservedKeyList[i] == key) return true;
            }

            return false;
        }

        public bool IsKeyAvailable(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            if (key == InteractionProfileStore.IdleChatKey) return true;
            if (IsReservedKey(key)) return false;
            switch (key)
            {
                case "pokeHead": return IsAnyZone(PetZone.Face, PetZone.Head);
                case "pokeBody": return IsAnyZone(PetZone.Chest, PetZone.Body);
                case "pokeLow": return IsZoneAvailable(PetZone.Leg);
                case "ruaStart":
                case "ruaEnd":
                    return IsAnyZone(PetZone.Ear, PetZone.Hair, PetZone.Face, PetZone.Head);
                case "pokeEar": return IsZoneAvailable(PetZone.Ear);
                case "pokeHair": return IsZoneAvailable(PetZone.Hair);
                case "pokeSkirt": return IsZoneAvailable(PetZone.Skirt);
                case "pokeTail": return IsZoneAvailable(PetZone.Tail);
                case "swing":
                case "sleepYawn":
                case "sleepZzz":
                case "wakeLine":
                    return true;
                default:
                    return false;
            }
        }

        public string ReasonFor(string key)
        {
            if (string.IsNullOrEmpty(key) || key == InteractionProfileStore.IdleChatKey)
            {
                return string.Empty;
            }

            if (IsReservedKey(key))
            {
                return InteractionProfileTexts.DisabledReserved;
            }

            if (IsKeyAvailable(key))
            {
                return string.Empty;
            }

            return _probeOk
                ? InteractionProfileTexts.DisabledNoPart
                : InteractionProfileTexts.DisabledProbeFailed;
        }

        private bool IsAnyZone(params PetZone[] zones)
        {
            for (var i = 0; i < zones.Length; i++)
            {
                if (_zones.Contains(zones[i]))
                {
                    return true;
                }
            }

            return false;
        }

        public static PetZoneCapability Probe(CubismModel model, string modelId)
        {
            var safeId = modelId ?? string.Empty;
            if (model == null)
            {
                return new PetZoneCapability(safeId, false, new HashSet<PetZone>(),
                    "reason=no-model");
            }

            try
            {
                var id = string.IsNullOrEmpty(safeId) ? model.name : safeId;
                var parts = model.Parts ?? new CubismPart[0];
                var drawables = model.Drawables ?? new CubismDrawable[0];
                var partById = new Dictionary<int, CubismPart>();
                for (var i = 0; i < parts.Length; i++)
                {
                    var part = parts[i];
                    if (part == null) continue;
                    partById[part.UnmanagedIndex] = part;
                }

                var namedZones = new HashSet<PetZone>();
                var visibleNamedZones = new HashSet<PetZone>();
                var opaqueZones = new HashSet<PetZone>();
                var mismatchedZones = new HashSet<PetZone>();
                var available = new HashSet<PetZone>();
                for (var i = 0; i < parts.Length; i++)
                {
                    var part = parts[i];
                    if (part == null) continue;
                    AddNameZones(namedZones, CollectPartNames(part));
                }

                Rect canvasRect;
                var hasCanvasRect = TryGetCanvasRect(model, out canvasRect);
                for (var i = 0; i < drawables.Length; i++)
                {
                    var drawable = drawables[i];
                    if (drawable == null) continue;
                    var names = CollectDrawableNames(drawable, partById);
                    var drawableNamed = new HashSet<PetZone>();
                    AddNameZones(drawableNamed, names);
                    namedZones.UnionWith(drawableNamed);

                    CubismPart parent;
                    partById.TryGetValue(drawable.ParentPartIndex, out parent);
                    MeshRenderer renderer;
                    float opacity;
                    if (drawableNamed.Count == 0) continue;
                    if (!IsDrawableVisible(model, drawable, parent, out renderer, out opacity))
                    {
                        continue;
                    }

                    visibleNamedZones.UnionWith(drawableNamed);
                    var geometryZones = new HashSet<PetZone>();
                    if (hasCanvasRect)
                    {
                        SampleOpaqueZones(drawable, renderer, canvasRect, geometryZones);
                    }

                    opaqueZones.UnionWith(geometryZones);
                    var matched = false;
                    foreach (var zone in drawableNamed)
                    {
                        if (geometryZones.Contains(zone))
                        {
                            available.Add(zone);
                            matched = true;
                        }
                    }

                    if (!matched)
                    {
                        mismatchedZones.UnionWith(drawableNamed);
                    }
                }

                var probeOk = namedZones.Count > 0;
                var detail = "named=[" + JoinZones(namedZones) + "] visible=["
                    + JoinZones(visibleNamedZones) + "] opaque=[" + JoinZones(opaqueZones)
                    + "] mismatched=[" + JoinZones(mismatchedZones) + "]";
                return new PetZoneCapability(id, probeOk, available, detail);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[PetZoneCapability] 探测失败 model=[" + safeId + "]："
                    + e.GetType().Name + ": " + e.Message);
                return new PetZoneCapability(safeId, false, new HashSet<PetZone>(),
                    "reason=exception:" + e.GetType().Name);
            }
        }

        /// <summary>测试用：只按名称/给定不透明 zone 生成能力，不依赖真实模型。</summary>
        public static PetZoneCapability FromNamesForTest(string modelId, IEnumerable<string> names,
            IEnumerable<PetZone> opaqueZones = null)
        {
            var named = new HashSet<PetZone>();
            if (names != null)
            {
                foreach (var name in names)
                {
                    AddNameZones(named, name);
                }
            }

            var geometry = opaqueZones != null
                ? new HashSet<PetZone>(opaqueZones)
                : new HashSet<PetZone>(named);
            var available = new HashSet<PetZone>();
            foreach (var zone in named)
            {
                if (geometry.Contains(zone))
                {
                    available.Add(zone);
                }
            }

            return new PetZoneCapability(modelId, named.Count > 0, available,
                "mock named=[" + JoinZones(named) + "] geometry=[" + JoinZones(geometry) + "]");
        }

        /// <summary>测试用：模拟单个 drawable 的名称命中的 zone 与其实际几何采样 zone 的交集。</summary>
        public static PetZoneCapability FromSamplesForTest(string modelId,
            IEnumerable<string> drawableNames, IEnumerable<PetZone> geometryZones)
        {
            var named = new HashSet<PetZone>();
            if (drawableNames != null)
            {
                foreach (var name in drawableNames)
                {
                    AddNameZones(named, name);
                }
            }

            var geometry = new HashSet<PetZone>();
            if (geometryZones != null)
            {
                foreach (var zone in geometryZones)
                {
                    geometry.Add(zone);
                }
            }

            var available = new HashSet<PetZone>();
            foreach (var zone in named)
            {
                if (geometry.Contains(zone))
                {
                    available.Add(zone);
                }
            }

            return new PetZoneCapability(modelId, named.Count > 0, available,
                "samples named=[" + JoinZones(named) + "] geometry=["
                + JoinZones(geometry) + "]");
        }

        private static string JoinZones(HashSet<PetZone> zones)
        {
            var sb = new StringBuilder();
            for (var i = 0; i < ZoneOrder.Length; i++)
            {
                var zone = ZoneOrder[i];
                if (!zones.Contains(zone)) continue;
                if (sb.Length > 0) sb.Append(",");
                sb.Append(zone);
            }

            return sb.ToString();
        }

        private static List<string> CollectPartNames(CubismPart part)
        {
            var names = new List<string>();
            AddName(names, part.Id);
            AddName(names, part.name);
            var info = part.GetComponent<CubismDisplayInfoPartName>();
            if (info != null)
            {
                AddName(names, info.Name);
                AddName(names, info.DisplayName);
            }

            return names;
        }

        private static List<string> CollectDrawableNames(CubismDrawable drawable,
            Dictionary<int, CubismPart> partById)
        {
            var names = new List<string>();
            AddName(names, drawable.Id);
            AddName(names, drawable.name);
            CubismPart parent;
            if (partById.TryGetValue(drawable.ParentPartIndex, out parent) && parent != null)
            {
                names.AddRange(CollectPartNames(parent));
            }

            return names;
        }

        private static void AddName(List<string> names, string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            var trimmed = value.Trim();
            if (!names.Contains(trimmed))
            {
                names.Add(trimmed);
            }
        }

        private static void AddNameZones(HashSet<PetZone> zones, string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            var text = name.Trim();
            var lower = text.ToLowerInvariant();

            // 中文部位词按词义匹配（部件名里常见「耳朵→」「头顶头发」等复合名）。
            if (lower.IndexOf("耳", StringComparison.Ordinal) >= 0) zones.Add(PetZone.Ear);
            if (ContainsAny(lower, "发", "刘海", "呆毛", "鬓")) zones.Add(PetZone.Hair);
            if (ContainsAny(lower, "脸", "五官", "眼", "嘴", "鼻", "眉", "面部"))
            {
                zones.Add(PetZone.Face);
            }

            if (lower.IndexOf("头", StringComparison.Ordinal) >= 0) zones.Add(PetZone.Head);
            if (ContainsAny(lower, "胸", "上衣", "胸衣", "衣领", "领子", "领口"))
            {
                zones.Add(PetZone.Chest);
            }

            if (lower.IndexOf("裙", StringComparison.Ordinal) >= 0) zones.Add(PetZone.Skirt);
            if (ContainsAny(lower, "身体", "身", "腰", "手", "臂", "脖子", "肩"))
            {
                zones.Add(PetZone.Body);
            }

            if (lower.IndexOf("尾", StringComparison.Ordinal) >= 0) zones.Add(PetZone.Tail);
            if (ContainsAny(lower, "腿", "脚", "靴", "鞋", "膝", "大腿"))
            {
                zones.Add(PetZone.Leg);
            }

            // 英文按 token 边界匹配，避免 Surface/Heart/Wear/Warm/Legacy/FaceDetail(Detail) 等子串误命中。
            var tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            TokenizeName(text, tokens);
            if (tokens.Contains("ear")) zones.Add(PetZone.Ear);
            if (ContainsToken(tokens, "hair", "bangs", "ahoge")) zones.Add(PetZone.Hair);
            if (ContainsToken(tokens, "face", "eye", "eyes", "mouth", "brow", "eyebrow",
                "nose", "cheek", "forehead"))
            {
                zones.Add(PetZone.Face);
            }

            if (tokens.Contains("head")) zones.Add(PetZone.Head);
            if (ContainsToken(tokens, "chest", "bust", "breast", "collar")) zones.Add(PetZone.Chest);
            if (tokens.Contains("skirt")) zones.Add(PetZone.Skirt);
            if (ContainsToken(tokens, "body", "arm", "arms", "hand", "hands", "neck", "waist",
                "shoulder", "torso"))
            {
                zones.Add(PetZone.Body);
            }

            if (tokens.Contains("tail")) zones.Add(PetZone.Tail);
            if (ContainsToken(tokens, "leg", "legs", "foot", "feet", "shoe", "shoes", "boot",
                "boots", "thigh", "knee"))
            {
                zones.Add(PetZone.Leg);
            }
        }

        private static void AddNameZones(HashSet<PetZone> zones, List<string> names)
        {
            for (var i = 0; i < names.Count; i++)
            {
                AddNameZones(zones, names[i]);
            }
        }

        private static void TokenizeName(string raw, HashSet<string> tokens)
        {
            if (string.IsNullOrEmpty(raw)) return;
            var current = new StringBuilder();
            for (var i = 0; i < raw.Length; i++)
            {
                var c = raw[i];
                if (char.IsLetter(c))
                {
                    if (current.Length > 0 && char.IsUpper(c) && i > 0)
                    {
                        var prev = raw[i - 1];
                        var nextIsLower = i + 1 < raw.Length && char.IsLower(raw[i + 1]);
                        if (char.IsLower(prev) || char.IsDigit(prev)
                            || (char.IsUpper(prev) && nextIsLower))
                        {
                            AddToken(tokens, current);
                            current.Length = 0;
                        }
                    }

                    current.Append(c);
                }
                else
                {
                    AddToken(tokens, current);
                    current.Length = 0;
                }
            }

            AddToken(tokens, current);
        }

        private static void AddToken(HashSet<string> tokens, StringBuilder builder)
        {
            if (builder == null || builder.Length == 0) return;
            var token = builder.ToString();
            builder.Length = 0;
            if (token.Length >= 2)
            {
                tokens.Add(token);
            }
        }

        private static bool ContainsToken(HashSet<string> tokens, params string[] values)
        {
            for (var i = 0; i < values.Length; i++)
            {
                if (tokens.Contains(values[i]))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool ContainsAny(string text, params string[] needles)
        {
            for (var i = 0; i < needles.Length; i++)
            {
                if (!string.IsNullOrEmpty(needles[i]) && text.IndexOf(needles[i], StringComparison.Ordinal) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        private static void EnsureOpacityAccessor()
        {
            if (_opacityAccessorReady) return;
            _opacityAccessorReady = true;
            try
            {
                _taskableModelProp = typeof(CubismModel).GetProperty("TaskableModel",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                _rendererOpacityField = typeof(CubismRenderer).GetField("_opacity",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                _drawableIndexField = typeof(CubismDrawable).GetField("_unmanagedIndex",
                    BindingFlags.Instance | BindingFlags.NonPublic);
            }
            catch (Exception)
            {
                // 反射不可用时走默认值，不阻断探测
            }
        }

        private static bool TryResolveUnmanagedDrawables(CubismModel model,
            out object unmanagedDrawables)
        {
            unmanagedDrawables = null;
            EnsureOpacityAccessor();
            try
            {
                if (_taskableModelProp == null) return false;
                var taskable = _taskableModelProp.GetValue(model);
                if (taskable == null) return false;
                var taskableType = taskable.GetType();
                if (_unmanagedModelProp == null || _unmanagedModelProp.DeclaringType != taskableType)
                {
                    _unmanagedModelProp = taskableType.GetProperty("UnmanagedModel",
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                }

                var unmanaged = _unmanagedModelProp != null ? _unmanagedModelProp.GetValue(taskable) : null;
                if (unmanaged == null) return false;
                var unmanagedType = unmanaged.GetType();
                if (_unmanagedDrawablesProp == null || _unmanagedDrawablesProp.DeclaringType != unmanagedType)
                {
                    _unmanagedDrawablesProp = unmanagedType.GetProperty("Drawables",
                        BindingFlags.Instance | BindingFlags.Public);
                }

                unmanagedDrawables = _unmanagedDrawablesProp != null
                    ? _unmanagedDrawablesProp.GetValue(unmanaged)
                    : null;
                return unmanagedDrawables != null;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static int GetDrawableUnmanagedIndex(CubismDrawable drawable)
        {
            EnsureOpacityAccessor();
            try
            {
                if (_drawableIndexField != null)
                {
                    return (int)_drawableIndexField.GetValue(drawable);
                }
            }
            catch (Exception)
            {
                // 反射读取失败返回 -1，由调用方回退
            }

            return -1;
        }

        private static float ReadDrawableOpacity(CubismModel model, CubismDrawable drawable,
            CubismRenderer renderer)
        {
            var drawableIndex = GetDrawableUnmanagedIndex(drawable);
            try
            {
                object unmanagedDrawables;
                if (drawableIndex >= 0 && TryResolveUnmanagedDrawables(model, out unmanagedDrawables))
                {
                    if (_unmanagedOpacitiesProp == null)
                    {
                        _unmanagedOpacitiesProp = unmanagedDrawables.GetType().GetProperty("Opacities",
                            BindingFlags.Instance | BindingFlags.Public);
                    }

                    var opacities = _unmanagedOpacitiesProp != null
                        ? _unmanagedOpacitiesProp.GetValue(unmanagedDrawables)
                        : null;
                    if (opacities != null)
                    {
                        if (_floatViewIndexerProp == null)
                        {
                            _floatViewIndexerProp = opacities.GetType().GetProperty("Item");
                        }

                        var value = _floatViewIndexerProp != null
                            ? _floatViewIndexerProp.GetValue(opacities, new object[] { drawableIndex })
                            : null;
                        if (value is float) return (float)value;
                        if (value != null) return Convert.ToSingle(value);
                    }
                }
            }
            catch (Exception)
            {
                // 读取核心透明度失败时回退 renderer 缓存透明度
            }

            try
            {
                if (_rendererOpacityField != null && renderer != null)
                {
                    var value = _rendererOpacityField.GetValue(renderer);
                    if (value is float) return (float)value;
                }
            }
            catch (Exception)
            {
                // 读取 renderer 透明度失败时按不透明处理
            }

            return 1f;
        }

#if UNITY_EDITOR
        public static bool TrySetDrawableOpacityForTest(CubismModel model, CubismDrawable drawable,
            float opacity)
        {
            try
            {
                var drawableIndex = GetDrawableUnmanagedIndex(drawable);
                if (drawableIndex < 0) return false;
                object unmanagedDrawables;
                if (!TryResolveUnmanagedDrawables(model, out unmanagedDrawables)) return false;
                if (_unmanagedOpacitiesProp == null)
                {
                    _unmanagedOpacitiesProp = unmanagedDrawables.GetType().GetProperty("Opacities",
                        BindingFlags.Instance | BindingFlags.Public);
                }

                var opacities = _unmanagedOpacitiesProp != null
                    ? _unmanagedOpacitiesProp.GetValue(unmanagedDrawables)
                    : null;
                if (opacities == null) return false;
                if (_floatViewIndexerProp == null)
                {
                    _floatViewIndexerProp = opacities.GetType().GetProperty("Item");
                }

                if (_floatViewIndexerProp == null || !_floatViewIndexerProp.CanWrite) return false;
                _floatViewIndexerProp.SetValue(opacities, opacity, new object[] { drawableIndex });
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
#endif

        private static bool IsDrawableVisible(CubismModel model, CubismDrawable drawable,
            CubismPart parent, out MeshRenderer renderer, out float opacity)
        {
            renderer = RendererOf(drawable);
            opacity = 0f;
            if (renderer == null || !renderer.enabled) return false;
            if (!renderer.gameObject.activeInHierarchy || !drawable.gameObject.activeInHierarchy)
            {
                return false;
            }

            if (parent != null && parent.Opacity <= MinVisibleOpacity) return false;
            var vertices = drawable.VertexPositions;
            var indices = drawable.Indices;
            if (vertices == null || indices == null || vertices.Length < 3 || indices.Length < 3)
            {
                return false;
            }

            var cubismRenderer = drawable.GetComponent<CubismRenderer>();
            opacity = ReadDrawableOpacity(model, drawable, cubismRenderer);
            return opacity > MinVisibleOpacity;
        }

        private static MeshRenderer RendererOf(CubismDrawable drawable)
        {
            var cubism = drawable.GetComponent<CubismRenderer>();
            if (cubism != null && cubism.MeshRenderer != null)
            {
                return cubism.MeshRenderer;
            }

            return drawable.GetComponent<MeshRenderer>();
        }

        private static void SampleOpaqueZones(CubismDrawable drawable, MeshRenderer renderer,
            Rect canvasRect, HashSet<PetZone> opaqueZones)
        {
            var vertices = drawable.VertexPositions;
            var indices = drawable.Indices;
            if (vertices == null || indices == null || vertices.Length < 3 || indices.Length < 3)
            {
                return;
            }

            var tr = renderer != null ? renderer.transform : drawable.transform;
            var triangleCount = indices.Length / 3;
            var triStride = Mathf.Max(1, triangleCount / 64);
            for (var t = 0; t < triangleCount; t += triStride)
            {
                var i0 = indices[t * 3];
                var i1 = indices[(t * 3) + 1];
                var i2 = indices[(t * 3) + 2];
                if (i0 >= vertices.Length || i1 >= vertices.Length || i2 >= vertices.Length) continue;
                var world = tr.TransformPoint((vertices[i0] + vertices[i1] + vertices[i2]) / 3f);
                Vector2 uv;
                if (!TryWorldToUv(world, canvasRect, out uv)) continue;
                var zone = PetZones.Classify(uv.x, uv.y);
                if (zone != PetZone.None) opaqueZones.Add(zone);
            }

            var vertexStride = Mathf.Max(1, vertices.Length / 32);
            for (var i = 0; i < vertices.Length; i += vertexStride)
            {
                var world = tr.TransformPoint(vertices[i]);
                Vector2 uv;
                if (!TryWorldToUv(world, canvasRect, out uv)) continue;
                var zone = PetZones.Classify(uv.x, uv.y);
                if (zone != PetZone.None) opaqueZones.Add(zone);
            }
        }

        private static bool TryGetCanvasRect(CubismModel model, out Rect rect)
        {
            rect = new Rect();
            if (model == null) return false;
            var info = model.CanvasInformation;
            if (info == null || info.PixelsPerUnit < 0.0001f) return false;
            var ppu = info.PixelsPerUnit;
            var left = -info.CanvasOriginX / ppu;
            var right = (info.CanvasWidth - info.CanvasOriginX) / ppu;
            var bottom = -info.CanvasOriginY / ppu;
            var top = (info.CanvasHeight - info.CanvasOriginY) / ppu;
            var tr = model.transform;
            var bl = tr.TransformPoint(new Vector3(left, bottom, 0f));
            var trp = tr.TransformPoint(new Vector3(right, top, 0f));
            rect = Rect.MinMaxRect(
                Mathf.Min(bl.x, trp.x), Mathf.Min(bl.y, trp.y),
                Mathf.Max(bl.x, trp.x), Mathf.Max(bl.y, trp.y));
            return rect.width > 0.0001f && rect.height > 0.0001f;
        }

        private static bool TryWorldToUv(Vector3 world, Rect canvasRect, out Vector2 uv)
        {
            uv = default(Vector2);
            if (canvasRect.width < 0.0001f || canvasRect.height < 0.0001f) return false;
            uv = new Vector2(
                (world.x - canvasRect.center.x) / canvasRect.width,
                (canvasRect.max.y - world.y) / canvasRect.height);
            return !float.IsNaN(uv.x) && !float.IsNaN(uv.y);
        }
    }
}
