using System;
using System.Collections.Generic;
using System.IO;
using Live2D.Cubism;
using Live2D.Cubism.Core;
using Live2D.Cubism.Framework.Expression;
using Live2D.Cubism.Framework.Json;
using Live2D.Cubism.Framework.Physics;
using Live2D.Cubism.Framework.Raycasting;
using Live2D.Cubism.Rendering;
using Live2D.Cubism.Rendering.Masking;
using UnityEngine;

namespace DeskPet.Import
{
    /// <summary>M3-1 spike 的加载结果；只负责模型本体，不绑定 DeskPet 组件。</summary>
    public sealed class RuntimeLoadedModel
    {
        public CubismModel Model;
        public GameObject Root;
        public readonly List<Texture2D> Textures = new List<Texture2D>();
        public CubismMaskTexture MaskTexture;
        public string PackageDir;
        public int MaskDrawableCount;
        public int PhysicsParameterCount;
        public CubismRaycaster Raycaster;
        public CubismExpressionList ExpressionList;
        public readonly List<CubismExpressionData> ExpressionData = new List<CubismExpressionData>();
        public ExpressionScanResult ExpressionScan;
        public RuntimeMotionData MotionData;
        public int TextureBudgetOverride;
    }

    /// <summary>
    /// 从 persistentDataPath/models/&lt;id&gt;/ 读取外部模型的自定义资源加载器。
    /// 不依赖 Resources；所有相对路径必须留在 packageDir 内。
    /// </summary>
    public static class RuntimeModelLoader
    {
        public static RuntimeLoadedModel Load(string packageDir, string model3Path, Transform parent, Transform transformSource = null, int textureBudgetOverride = 0)
        {
            if (string.IsNullOrEmpty(packageDir) || !Directory.Exists(packageDir))
            {
                throw new DirectoryNotFoundException("皮套目录不存在：" + packageDir);
            }

            var rootDir = Path.GetFullPath(packageDir).TrimEnd(
                Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var jsonPath = Path.GetFullPath(model3Path);
            if (!IsInside(rootDir, jsonPath))
            {
                throw new UnauthorizedAccessException("model3 路径越界：" + model3Path);
            }

            if (!File.Exists(jsonPath))
            {
                throw new FileNotFoundException("model3 不存在：" + jsonPath);
            }

            var loaded = new RuntimeLoadedModel { PackageDir = rootDir, TextureBudgetOverride = textureBudgetOverride };
            Func<Type, string, object> handler = (type, path) => LoadAsset(rootDir, type, path, loaded);
            var model3 = CubismModel3Json.LoadAtPath(jsonPath, (type, path) => handler(type, path));
            if (model3 == null)
            {
                throw new InvalidOperationException("model3.json 解析失败");
            }

            var model = model3.ToModel(
                CubismBuiltinPickers.MaterialPicker,
                CubismBuiltinPickers.TexturePicker,
                true);
            if (model == null)
            {
                throw new InvalidOperationException("ToModel 返回空模型");
            }

            var modelName = Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(jsonPath));
            EyeBlinkFilter.Apply(model, modelName);
            EyeBlinkFilter.ApplyFallback(model, modelName);

            loaded.Model = model;
            loaded.Root = new GameObject("M3SpikeModelRoot");
            if (parent != null)
            {
                loaded.Root.transform.SetParent(parent, false);
            }

            if (transformSource != null)
            {
                loaded.Root.transform.localPosition = transformSource.localPosition;
                loaded.Root.transform.localRotation = transformSource.localRotation;
                loaded.Root.transform.localScale = transformSource.localScale;
            }
            else
            {
                loaded.Root.transform.localPosition = Vector3.zero;
                loaded.Root.transform.localRotation = Quaternion.identity;
                loaded.Root.transform.localScale = Vector3.one;
            }
            model.transform.SetParent(loaded.Root.transform, false);
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            model.transform.localScale = Vector3.one;

            var maskController = model.GetComponent<CubismMaskController>();
            var drawables = model.Drawables;
            if (drawables != null)
            {
                foreach (var drawable in drawables)
                {
                    if (drawable != null && drawable.IsMasked)
                    {
                        loaded.MaskDrawableCount++;
                    }
                }
            }

            if (maskController != null)
            {
                var maskTexture = ScriptableObject.CreateInstance<CubismMaskTexture>();
                maskTexture.name = "M3SpikeMaskTexture";
                maskTexture.Size = 2048;
                maskController.MaskTexture = maskTexture;
                // 编辑模式不会走 Start，手动注册 mask source 并初始化 RT。
                maskTexture.AddSource(maskController);
                var renderTextures = maskTexture.RenderTextures;
                maskController.OnLateUpdate();
                loaded.MaskTexture = maskTexture;
            }

            var raycastables = model.GetComponentsInChildren<CubismRaycastable>(true);
            if (raycastables.Length > 0 && model.GetComponent<CubismRaycaster>() == null)
            {
                var raycaster = model.gameObject.AddComponent<CubismRaycaster>();
                raycaster.SendMessage("Refresh", SendMessageOptions.DontRequireReceiver);
                loaded.Raycaster = raycaster;
            }

            var physics = model.GetComponent<CubismPhysicsController>();
            if (physics != null && physics.Parameters != null)
            {
                loaded.PhysicsParameterCount = physics.Parameters.Length;
            }

            BuildExpressions(model3, model, loaded, rootDir);
            BuildMotions(model3, model, loaded, rootDir);
            LogTextureMemory(loaded);
            return loaded;
        }

        /// <summary>
        /// 扫包内 exp3 并挂到模型控制器。表情坏掉只降级成"无表情"，不拦模型加载：
        /// 缺 exp3 的作者包本来就要能用（M3 行为），不能因为一个坏文件把整个皮套打回内置。
        /// </summary>
        private static void BuildExpressions(CubismModel3Json model3, CubismModel model,
            RuntimeLoadedModel loaded, string rootDir)
        {
            ExpressionScanResult scan;
            try
            {
                scan = RuntimeExpressionScanner.Scan(model3, rootDir);
            }
            catch (Exception e)
            {
                Debug.LogError("CI_EXPR_SCAN fail=1 reason=" + e.GetType().Name + ": " + e.Message);
                return;
            }

            loaded.ExpressionScan = scan;
            var controller = model.GetComponent<CubismExpressionController>();
            if (scan.Expressions.Count == 0)
            {
                LogExpressionScan(scan, 0);
                return;
            }

            if (controller == null)
            {
                Debug.LogWarning("CI_EXPR_SCAN fail=1 reason=模型无 CubismExpressionController");
                return;
            }

            CubismExpressionList list;
            try
            {
                list = RuntimeExpressionScanner.BuildExpressionList(
                    scan.Expressions, model, loaded.ExpressionData, scan);
            }
            catch (Exception e)
            {
                Debug.LogError("CI_EXPR_SCAN fail=1 reason=构造失败 " + e.GetType().Name + ": " + e.Message);
                return;
            }

            if (list == null)
            {
                LogExpressionScan(scan, 0);
                return;
            }

            controller.ExpressionsList = list;
            loaded.ExpressionList = list;
            LogExpressionScan(scan, list.CubismExpressionObjects.Length);
        }

        private static void LogExpressionScan(ExpressionScanResult scan, int count)
        {
            Debug.Log("CI_EXPR_SCAN source=" + scan.Source + " count=" + count
                + " skip=" + scan.SkippedFiles + " truncated=" + scan.Truncated
                + " dropped=" + scan.DroppedExpressions + " droppedParams=" + scan.DroppedParameters);
            foreach (var reason in scan.SkipReasons)
            {
                Debug.Log("CI_EXPR_SCAN_REASON " + reason);
            }
        }

        /// <summary>
        /// 扫包内 motion3 并构建运行时采样数据（不创建 AnimationClip/Playables/FadeMotionList）。
        /// 动作坏掉只降级成"无动作/程序化待机"，不拦模型加载。
        /// </summary>
        private static void BuildMotions(CubismModel3Json model3, CubismModel model,
            RuntimeLoadedModel loaded, string rootDir)
        {
            HashSet<string> parameterIds = null;
            if (model != null && model.Parameters != null)
            {
                parameterIds = new HashSet<string>();
                foreach (var parameter in model.Parameters)
                {
                    if (parameter != null) parameterIds.Add(parameter.Id);
                }
            }

            MotionScanResult scan;
            try
            {
                scan = RuntimeMotionScanner.Scan(model3, rootDir, parameterIds);
            }
            catch (Exception e)
            {
                Debug.LogError("CI_MOTION_SCAN fail=1 reason=" + e.GetType().Name + ": " + e.Message);
                return;
            }

            LogMotionScan(scan);
            if (!scan.HasMotions)
            {
                return;
            }

            RuntimeMotionData data;
            try
            {
                data = RuntimeMotionDataBuilder.Build(scan, parameterIds);
            }
            catch (Exception e)
            {
                Debug.LogError("CI_MOTION_SCAN fail=1 reason=build " + e.GetType().Name + ": " + e.Message);
                return;
            }

            if (data == null || !data.HasMotions)
            {
                Debug.LogWarning("CI_MOTION_SCAN degrade=1 reason=采样数据为空");
                return;
            }

            try
            {
                var binding = model.GetComponent<RuntimeMotionBinding>();
                if (binding == null)
                {
                    binding = model.gameObject.AddComponent<RuntimeMotionBinding>();
                }
                binding.Init(data);
                loaded.MotionData = data;
                var paramCurves = 0;
                for (var i = 0; i < data.Clips.Count; i++)
                {
                    var clip = data.Clips[i];
                    if (clip != null) paramCurves += clip.Curves.Count;
                }
                Debug.Log("CI_MOTION_ATTACH runtime=Sampler binding=" + (binding != null)
                    + " clips=" + data.RealCount
                    + " names=" + data.Count
                    + " idleIndex=" + data.IdleIndex
                    + " realIdle=" + data.HasRealIdle
                    + " syntheticIdle=" + data.SyntheticIdle
                    + " curves=" + paramCurves
                    + " missing=" + data.MissingParameters
                    + " unsupported=" + data.UnsupportedCurves);
            }
            catch (Exception e)
            {
                loaded.MotionData = null;
                Debug.LogError("CI_MOTION_SCAN fail=1 reason=attach " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static void LogMotionScan(MotionScanResult scan)
        {
            Debug.Log("CI_MOTION_SCAN source=" + scan.Source
                + " count=" + scan.Motions.Count
                + " real=" + scan.RealCount
                + " skip=" + scan.SkippedFiles
                + " truncated=" + scan.Truncated
                + " missing=" + scan.MissingParameters
                + " realIdle=" + scan.HasRealIdle
                + " syntheticIdle=" + scan.SyntheticIdle);
            foreach (var reason in scan.SkipReasons)
            {
                Debug.Log("CI_MOTION_SCAN_REASON " + reason);
            }
        }

        private static object LoadAsset(string rootDir, Type type, string assetPath, RuntimeLoadedModel loaded)
        {
            var fullPath = Path.GetFullPath(assetPath);
            if (!IsInside(rootDir, fullPath))
            {
                throw new UnauthorizedAccessException("资源路径越界：" + assetPath);
            }

            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException("资源不存在：" + fullPath);
            }

            if (type == typeof(string))
            {
                return File.ReadAllText(fullPath);
            }

            if (type == typeof(byte[]))
            {
                return File.ReadAllBytes(fullPath);
            }

            if (type == typeof(Texture2D))
            {
                var bytes = File.ReadAllBytes(fullPath);
                var decoded = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!ImageConversion.LoadImage(decoded, bytes, false))
                {
                    UnityEngine.Object.DestroyImmediate(decoded);
                    throw new InvalidDataException("纹理解码失败：" + fullPath);
                }

                var limit = loaded.TextureBudgetOverride > 0 ? loaded.TextureBudgetOverride : GetTextureBudget();
                var sourceWidth = decoded.width;
                var sourceHeight = decoded.height;
                var fit = FitTextureDimensions(sourceWidth, sourceHeight, limit);
                var texture = Resample(decoded, fit.x, fit.y);
                texture.name = Path.GetFileNameWithoutExtension(fullPath);
                UnityEngine.Object.DestroyImmediate(decoded);

                loaded.Textures.Add(texture);
                Debug.Log("CI_M3_TEXTURE file=" + texture.name
                    + " source=" + sourceWidth + "x" + sourceHeight
                    + " size=" + texture.width + "x" + texture.height
                    + " mips=" + texture.mipmapCount
                    + " budget=" + limit);
                return texture;
            }

            throw new NotSupportedException("不支持的资源类型：" + type.FullName);
        }

        /// <summary>单模型/普通模式高画质 4096 只在 10GB 以上设备启用；8GB 级（systemMemorySize 约 7.2~7.8GB）回退 2048。</summary>
        private const int HighMemoryThresholdMb = 10 * 1024;

        /// <summary>按画质档位选外部贴图最长边预算（单模型/普通模式）：0 低 1024 / 1 中 2048 / 2 高 4096（≥10GB 才给 4096）。
        /// 多人剧场内 MultiBudget.Active 时由 GetTextureBudget 走双模型预算（高封顶 2048）。</summary>
        public static int BudgetFor(int quality, int systemMemoryMb)
        {
            if (quality <= 0)
            {
                return 1024;
            }

            if (quality >= 2)
            {
                return systemMemoryMb >= HighMemoryThresholdMb ? 4096 : 2048;
            }

            return 2048;
        }

        public static int GetTextureBudget()
        {
            if (MultiBudget.Active)
            {
                return Mathf.Clamp(MultiBudget.Budget, MultiBudget.LowBudget, MultiBudget.DualModelHighCap);
            }

            var settings = SettingsStore.Current;
            var quality = settings != null ? Mathf.Clamp(settings.quality, 0, 2) : 1;
            return BudgetFor(quality, EffectiveMemoryMb());
        }

        private static int EffectiveMemoryMb()
        {
#if DEVELOPMENT_BUILD
            // 真机验收用：写 probe_tex_mem_mb（数字，单位 MB）可模拟低内存设备的预算分档
            try
            {
                var path = Path.Combine(Application.persistentDataPath, "probe_tex_mem_mb");
                if (File.Exists(path))
                {
                    int faked;
                    if (int.TryParse(File.ReadAllText(path).Trim(), out faked) && faked > 0)
                    {
                        return faked;
                    }
                }
            }
            catch (Exception)
            {
                // 探针文件读不到就按真实内存走，不影响加载
            }
#endif
            return SystemInfo.systemMemorySize;
        }

        /// <summary>等比缩到最长边不超过 limit；limit<=0 表示不限制。</summary>
        public static Vector2Int FitTextureDimensions(int width, int height, int limit)
        {
            if (width <= 0 || height <= 0 || limit <= 0 || Mathf.Max(width, height) <= limit)
            {
                return new Vector2Int(width, height);
            }

            var scale = (float)limit / Mathf.Max(width, height);
            return new Vector2Int(
                Mathf.Max(1, Mathf.RoundToInt(width * scale)),
                Mathf.Max(1, Mathf.RoundToInt(height * scale)));
        }

        /// <summary>
        /// 降到目标尺寸并生成 mipmap 链：每步最多减半（8192→4096→2048→1024）用双线性 Blit，
        /// 避免一次大倍率抽样的锯齿；末级落到精确目标尺寸后 Apply(true) 生成 mips。
        /// </summary>
        private static Texture2D Resample(Texture2D source, int targetWidth, int targetHeight)
        {
            var current = source;
            var owned = false;
            var width = source.width;
            var height = source.height;
            var targetMax = Mathf.Max(targetWidth, targetHeight);

            while (Mathf.Max(width, height) > targetMax * 2)
            {
                var nextWidth = Mathf.Max(targetWidth, width / 2);
                var nextHeight = Mathf.Max(targetHeight, height / 2);
                if (nextWidth == width && nextHeight == height)
                {
                    break;
                }

                var step = BlitTo(current, nextWidth, nextHeight, false);
                if (owned)
                {
                    UnityEngine.Object.DestroyImmediate(current);
                }

                current = step;
                owned = true;
                width = nextWidth;
                height = nextHeight;
            }

            var result = BlitTo(current, targetWidth, targetHeight, true);
            if (owned)
            {
                UnityEngine.Object.DestroyImmediate(current);
            }

            return result;
        }

        private static void LogTextureMemory(RuntimeLoadedModel loaded)
        {
            long basePixels = 0;
            var count = 0;
            for (var i = 0; i < loaded.Textures.Count; i++)
            {
                var texture = loaded.Textures[i];
                if (texture == null)
                {
                    continue;
                }

                count++;
                basePixels += (long)texture.width * texture.height;
            }

            // RGBA32：基级 4 字节/像素；完整 mip 链约多 1/3
            var baseBytes = basePixels * 4L;
            var totalMb = (baseBytes + baseBytes / 3L) / (1024L * 1024L);
            var quality = SettingsStore.Current != null ? SettingsStore.Current.quality : 1;
            var budget = loaded.TextureBudgetOverride > 0 ? loaded.TextureBudgetOverride : GetTextureBudget();
            Debug.Log("CI_M3_TEXTURE_TOTAL count=" + count
                + " baseMb=" + (baseBytes / (1024L * 1024L))
                + " totalMb=" + totalMb
                + " quality=" + quality
                + " budget=" + budget
                + " memoryMb=" + SystemInfo.systemMemorySize);
        }

        private static Texture2D BlitTo(Texture2D source, int width, int height, bool mipChain)
        {
            var rt = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
            rt.filterMode = FilterMode.Bilinear;
            var previous = RenderTexture.active;
            try
            {
                Graphics.Blit(source, rt);
                RenderTexture.active = rt;
                var result = new Texture2D(width, height, TextureFormat.RGBA32, mipChain);
                result.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                result.Apply(mipChain, false);
                result.name = source.name + "_" + width + "x" + height;
                return result;
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        /// <summary>验收用：判断路径是否留在皮套目录内（拒绝 ../ 与目录外绝对路径）。</summary>
        public static bool IsPathInsidePackage(string packageDir, string path)
        {
            return IsInside(packageDir, path);
        }

        private static bool IsInside(string rootDir, string path)
        {
            var root = rootDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            var full = Path.GetFullPath(path);
            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }
    }
}
