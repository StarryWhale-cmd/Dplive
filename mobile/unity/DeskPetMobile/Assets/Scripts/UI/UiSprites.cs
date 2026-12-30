using System.Collections.Generic;
using UnityEngine;

namespace DeskPet
{
    /// <summary>
    /// 运行时生成 UI 用的圆角九宫格 Sprite（工程里没有美术切图）。
    /// 参照桌面版气泡/面板的 CSS 圆角（reference/desktop-renderer/index.html:99-113）。
    /// </summary>
    public static class UiSprites
    {
        private static readonly Dictionary<int, Sprite> Cache = new Dictionary<int, Sprite>();

        /// <summary>玻璃质感圆角矩形：上亮下暗的纵向渐变 + 轻微颗粒，做半透明面板/卡片底。</summary>
        public static Sprite FrostedRect(int radius, int feather = 2, bool topBright = true)
        {
            var key = (radius * 100) + feather + 700000 + (topBright ? 0 : 1);
            Sprite cached;
            if (Cache.TryGetValue(key, out cached) && cached != null)
            {
                return cached;
            }

            var size = (radius * 2) + (feather * 2) + 4;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                name = "FrostedRect_" + radius
            };

            var pixels = new Color32[size * size];
            var half = size * 0.5f;

            for (var y = 0; y < size; y++)
            {
                var t = (y + 0.5f) / size;                 // 0 底 → 1 顶
                var sheen = topBright
                    ? 0.78f + (0.22f * t)                  // 顶部更亮
                    : 0.78f + (0.22f * (1f - t));          // 底部更亮（做内阴影）
                var grain = 1f + (Mathf.PerlinNoise(y * 0.37f, y * 0.11f) - 0.5f) * 0.06f;

                for (var x = 0; x < size; x++)
                {
                    var px = (x + 0.5f) - half;
                    var py = (y + 0.5f) - half;
                    var qx = Mathf.Abs(px) - half + radius;
                    var qy = Mathf.Abs(py) - half + radius;
                    var outside = new Vector2(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)).magnitude;
                    var inside = Mathf.Min(Mathf.Max(qx, qy), 0f);
                    var distance = outside + inside - radius;
                    var shape = Mathf.Clamp01(0.5f - (distance / Mathf.Max(1f, feather)));
                    var alpha = Mathf.Clamp01(shape * sheen * grain);
                    var value = (byte)(Mathf.Clamp01(1f - (0.06f * (1f - t))) * 255f);
                    pixels[(y * size) + x] = new Color32(value, value, value, (byte)(alpha * 255f));
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply(false, true);

            var border = new Vector4(radius + feather, radius + feather, radius + feather, radius + feather);
            cached = Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f, 0,
                SpriteMeshType.FullRect, border);
            cached.name = "FrostedRect_" + radius;
            Cache[key] = cached;
            return cached;
        }

        /// <summary>液态玻璃的左上柔光：圆角形状内、偏左上的一团柔和高光。</summary>
        public static Sprite GlassGlow(int radius, int feather = 2)
        {
            var key = (radius * 100) + feather + 900000;
            Sprite cached;
            if (Cache.TryGetValue(key, out cached) && cached != null)
            {
                return cached;
            }

            var size = (radius * 2) + (feather * 2) + 4;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                name = "GlassGlow_" + radius
            };

            var pixels = new Color32[size * size];
            var center = new Vector2(size * 0.30f, size * 0.72f);
            var maxDistance = size * 0.62f;

            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var shape = ShapeDistance((x + 0.5f) - (size * 0.5f), (y + 0.5f) - (size * 0.5f),
                        size * 0.5f, radius, feather);
                    var distance = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), center) / maxDistance;
                    var glow = Mathf.Clamp01(1f - distance);
                    glow = glow * glow;
                    pixels[(y * size) + x] = new Color32(255, 255, 255,
                        (byte)(Mathf.Clamp01(shape * glow) * 255f));
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply(false, true);

            var border = new Vector4(radius + feather, radius + feather, radius + feather, radius + feather);
            cached = Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f, 0,
                SpriteMeshType.FullRect, border);
            cached.name = "GlassGlow_" + radius;
            Cache[key] = cached;
            return cached;
        }

        /// <summary>只有描边的圆角矩形（玻璃边框用，中间全透明）。</summary>
        public static Sprite RoundedOutline(int radius, int thickness = 2, int feather = 2)
        {
            var key = (radius * 1000) + (thickness * 10) + feather + 800000;
            Sprite cached;
            if (Cache.TryGetValue(key, out cached) && cached != null)
            {
                return cached;
            }

            var size = (radius * 2) + (feather * 2) + 4;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                name = "RoundedOutline_" + radius
            };

            var pixels = new Color32[size * size];
            var half = size * 0.5f;
            var innerRadius = Mathf.Max(0, radius - thickness);

            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var px = (x + 0.5f) - half;
                    var py = (y + 0.5f) - half;

                    var outer = ShapeDistance(px, py, half, radius, feather);
                    var inner = ShapeDistance(px, py, half, innerRadius, feather);
                    var alpha = Mathf.Clamp01(outer - inner);
                    pixels[(y * size) + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply(false, true);

            var border = new Vector4(radius + feather, radius + feather, radius + feather, radius + feather);
            cached = Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f, 0,
                SpriteMeshType.FullRect, border);
            cached.name = "RoundedOutline_" + radius;
            Cache[key] = cached;
            return cached;
        }

        private static float ShapeDistance(float px, float py, float half, float radius, float feather)
        {
            var qx = Mathf.Abs(px) - half + radius;
            var qy = Mathf.Abs(py) - half + radius;
            var outside = new Vector2(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)).magnitude;
            var inside = Mathf.Min(Mathf.Max(qx, qy), 0f);
            var distance = outside + inside - radius;
            return Mathf.Clamp01(0.5f - (distance / Mathf.Max(1f, feather)));
        }

        /// <summary>圆角矩形；radius 圆角像素、feather 抗锯齿宽度（也用来做柔和阴影）。</summary>
        /// <summary>纯白抗锯齿圆片：聊天头像底/裁切显示用。</summary>
        public static Sprite Circle(int size = 128, int feather = 2)
        {
            var safeSize = Mathf.Max(8, size);
            var key = (safeSize * 100) + feather + 800000;
            Sprite cached;
            if (Cache.TryGetValue(key, out cached) && cached != null)
            {
                return cached;
            }

            var texture = new Texture2D(safeSize, safeSize, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                name = "Circle_" + safeSize
            };
            var pixels = new Color32[safeSize * safeSize];
            var half = safeSize * 0.5f;
            var radius = half - 0.5f;
            for (var y = 0; y < safeSize; y++)
            {
                for (var x = 0; x < safeSize; x++)
                {
                    var dist = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(half, half));
                    var alpha = Mathf.Clamp01((radius - dist) / Mathf.Max(1f, feather) + 0.5f);
                    pixels[(y * safeSize) + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            cached = Sprite.Create(texture, new Rect(0f, 0f, safeSize, safeSize),
                new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
            cached.name = "Circle_" + safeSize;
            Cache[key] = cached;
            return cached;
        }

        public static Sprite RoundedRect(int radius, int feather = 2)
        {
            var key = (radius * 100) + feather;
            Sprite cached;
            if (Cache.TryGetValue(key, out cached) && cached != null)
            {
                return cached;
            }

            var size = (radius * 2) + (feather * 2) + 4;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                name = "RoundedRect_" + radius + "_" + feather
            };

            var pixels = new Color32[size * size];
            var half = size * 0.5f;

            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var px = (x + 0.5f) - half;
                    var py = (y + 0.5f) - half;
                    var qx = Mathf.Abs(px) - half + radius;
                    var qy = Mathf.Abs(py) - half + radius;
                    var outside = new Vector2(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)).magnitude;
                    var inside = Mathf.Min(Mathf.Max(qx, qy), 0f);
                    var distance = outside + inside - radius;
                    var alpha = Mathf.Clamp01(0.5f - (distance / Mathf.Max(1f, feather)));
                    pixels[(y * size) + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply(false, true);

            var border = new Vector4(radius + feather, radius + feather, radius + feather, radius + feather);
            cached = Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f, 0,
                SpriteMeshType.FullRect, border);
            cached.name = "RoundedRect_" + radius;

            Cache[key] = cached;
            return cached;
        }
    }
}
