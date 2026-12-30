using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using DeskPet.Import;
using Live2D.Cubism.Core;
using Live2D.Cubism.Framework;
using Live2D.Cubism.Framework.Expression;
using Live2D.Cubism.Framework.MotionFade;
using Live2D.Cubism.Framework.Physics;
using Live2D.Cubism.Framework.Pose;
using Live2D.Cubism.Rendering;
using Live2D.Cubism.Rendering.Masking;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DeskPet.EditorTools
{
    /// <summary>
    /// M3-1 独立 spike：新建空场景，只加载并显示一个外部 model3，不接 UI/DeskPet 组件。
    /// </summary>
    public static class ModelRuntimeSpike
    {
        private const string OutputPath = "Logs/ci/m3-loader.png";
        private const string BuiltInPrefabPath = "Assets/Live2D/Model/DaFeiYu/大肥鱼.prefab";
        private const string FailPath = "Logs/ci/m3-loader-fail.png";

        [MenuItem("Mobile CI/M3-1 Runtime Loader Spike")]
        public static void Run()
        {
            Directory.CreateDirectory(Path.Combine(Application.dataPath, "..", "Logs", "ci"));
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var camera = CreateCamera();
            try
            {
                var package = FindPackage();
                var model3Path = Directory.GetFiles(package, "*.model3.json",
                    SearchOption.AllDirectories).FirstOrDefault();
                if (string.IsNullOrEmpty(model3Path))
                {
                    throw new FileNotFoundException("皮套内没有 model3.json：" + package);
                }

                var traversal = Path.GetFullPath(Path.Combine(package, "..", "outside.model3.json"));
                var absolute = Path.GetFullPath(Path.Combine(Environment.GetFolderPath(
                    Environment.SpecialFolder.Windows), "win.ini"));
                var guardOk = RuntimeModelLoader.IsPathInsidePackage(package, model3Path)
                    && !RuntimeModelLoader.IsPathInsidePackage(package, traversal)
                    && !RuntimeModelLoader.IsPathInsidePackage(package, absolute);
                Debug.Log("CI_M3_PATH_GUARD traversal=" + traversal + " absolute=" + absolute
                    + " ok=" + guardOk);
                if (!guardOk) throw new UnauthorizedAccessException("路径越界防护未生效");

                var loaded = RuntimeModelLoader.Load(package, model3Path, null);
                loaded.Model.ForceUpdateNow();
                FitCamera(camera, loaded);
                var update = loaded.Model.GetComponent<CubismUpdateController>();
                if (update == null)
                {
                    throw new InvalidOperationException("外部模型缺少 CubismUpdateController");
                }

                update.Refresh();
                ExecuteMaskCommandBuffer();
                AssertControllers(loaded);
                AssertTextureBudget(loaded);
                LogStats(loaded);
                RunMotionSequence(camera, loaded, update);
                Debug.Log("CI_M3_LOAD ok package=" + package + " model3=" + Path.GetFileName(model3Path)
                    + " shot=" + OutputPath);
            }
            catch (Exception e)
            {
                Debug.LogError("CI_M3_LOAD failed type=" + e.GetType().Name + " message=" + e.Message);
                Debug.LogException(e);
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                var failCamera = CreateCamera();
                Capture(failCamera, FailPath, 1080, 1920);
                if (Application.isBatchMode)
                {
                    EditorApplication.Exit(2);
                }
            }
        }

        /// <summary>batchmode 入口：按 activeModelId 找包；找不到或加载失败返回 2。</summary>
        public static void RunBatch()
        {
            Run();
            if (Application.isBatchMode)
            {
                EditorApplication.Exit(0);
            }
        }

        private static Camera CreateCamera()
        {
            var go = new GameObject("M3SpikeCamera");
            var camera = go.AddComponent<Camera>();
            camera.orthographic = true;
            camera.orthographicSize = 1f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.08f, 0.09f, 0.11f, 1f);
            camera.transform.position = new Vector3(0f, 0f, -10f);
            camera.transform.rotation = Quaternion.identity;
            camera.aspect = 1080f / 1920f;
            return camera;
        }

        private static string FindPackage()
        {
            var env = Environment.GetEnvironmentVariable("DESKPET_M3_MODEL");
            if (!string.IsNullOrEmpty(env) && Directory.Exists(env))
            {
                return env;
            }

            var active = SettingsStore.Current.activeModelId;
            var modelsRoot = Path.Combine(Application.persistentDataPath, "models");
            if (!string.IsNullOrEmpty(active))
            {
                var activeDir = Path.Combine(modelsRoot, active);
                if (Directory.Exists(activeDir)) return activeDir;
            }

            if (Directory.Exists(modelsRoot))
            {
                var first = Directory.GetDirectories(modelsRoot).FirstOrDefault();
                if (!string.IsNullOrEmpty(first)) return first;
            }

            var host = Path.GetFullPath(Path.Combine(Application.dataPath, "..",
                "Logs", "ci", "m3-model", "import-3a786f7d"));
            if (Directory.Exists(host)) return host;

            throw new DirectoryNotFoundException("找不到 models/<id> 皮套包");
        }

        private static void RunMotionSequence(Camera camera, RuntimeLoadedModel loaded,
            CubismUpdateController update)
        {
            var angle = loaded.Model.Parameters.FindById("ParamAngleX");
            if (angle == null)
            {
                throw new InvalidOperationException("模型缺少 ParamAngleX，无法验证跨帧运动");
            }

            var meshSamples = new List<Vector3>();
            var shots = new List<string>();
            for (var frame = 0; frame < 3; frame++)
            {
                angle.Value = frame == 0 ? -20f : (frame == 1 ? 20f : 0f);
                // batchmode 没有 PlayMode PlayerLoop；逐帧显式推进模型，再由 UpdateController 跑 updatables。
                loaded.Model.ForceUpdateNow();
                update.SendMessage("LateUpdate", SendMessageOptions.DontRequireReceiver);
                ExecuteMaskCommandBuffer();
                var mesh = SampleMesh(loaded.Model);
                meshSamples.Add(mesh);
                var shot = "Logs/ci/m3-loader-frame" + frame + ".png";
                Capture(camera, shot, 1080, 1920);
                shots.Add(shot);
                Debug.Log("CI_M3_FRAME index=" + frame + " angle=" + angle.Value.ToString("F2")
                    + " mesh=" + mesh.ToString("F4") + " shot=" + shot);
            }

            var meshDelta = Vector3.Distance(meshSamples[0], meshSamples[1]);
            var shot0 = File.ReadAllBytes(Path.GetFullPath(Path.Combine(
                Application.dataPath, "..", shots[0])));
            var shot1 = File.ReadAllBytes(Path.GetFullPath(Path.Combine(
                Application.dataPath, "..", shots[1])));
            var shotChanged = !shot0.SequenceEqual(shot1);
            var ok = meshDelta > 0.0001f && shotChanged;
            Debug.Log("CI_M3_MOTION frames=3 angleRange=40 meshDelta=" + meshDelta.ToString("F5")
                + " shotsChanged=" + shotChanged + " ok=" + ok);
            if (!ok)
            {
                throw new InvalidOperationException("跨帧运动证据不足");
            }

            Capture(camera, OutputPath, 1080, 1920);
        }

        private static Vector3 SampleMesh(CubismModel model)
        {
            foreach (var drawable in model.Drawables)
            {
                var renderer = drawable.GetComponent<CubismRenderer>();
                if (renderer == null || renderer.Mesh == null || renderer.Mesh.vertexCount == 0)
                {
                    continue;
                }

                var vertices = renderer.Mesh.vertices;
                var sum = Vector3.zero;
                foreach (var vertex in vertices)
                {
                    sum += vertex;
                }

                return sum / vertices.Length;
            }

            return Vector3.zero;
        }

        private static void FitCamera(Camera camera, RuntimeLoadedModel loaded)
        {
            var renderers = loaded.Model.GetComponentsInChildren<Renderer>();
            var hasBounds = false;
            var bounds = new Bounds();
            foreach (var renderer in renderers)
            {
                if (renderer == null) continue;
                if (!hasBounds)
                {
                    bounds = renderer.bounds;
                    hasBounds = true;
                }
                else
                {
                    bounds.Encapsulate(renderer.bounds);
                }
            }

            var canvas = loaded.Model.CanvasInformation;
            if (hasBounds && bounds.size.y > 0.001f)
            {
                loaded.Root.transform.position = -bounds.center;
                camera.orthographicSize = Mathf.Max(bounds.extents.y * 1.15f, 0.1f);
                Debug.Log("CI_M3_FIT source=bounds h=" + bounds.size.y.ToString("F3")
                    + " w=" + bounds.size.x.ToString("F3")
                    + " ortho=" + camera.orthographicSize.ToString("F3"));
            }
            else if (canvas != null && canvas.PixelsPerUnit > 0f)
            {
                camera.orthographicSize = Mathf.Max(canvas.CanvasHeight / canvas.PixelsPerUnit * 0.6f, 0.1f);
                Debug.Log("CI_M3_FIT source=canvas h=" + canvas.CanvasHeight.ToString("F1")
                    + " ppu=" + canvas.PixelsPerUnit.ToString("F3")
                    + " ortho=" + camera.orthographicSize.ToString("F3"));
            }

            loaded.Root.transform.localScale = Vector3.one;
            Debug.Log("CI_M3_PARENT root=" + loaded.Root.name
                + " parent=" + (loaded.Model.transform.parent != null
                    ? loaded.Model.transform.parent.name : "null")
                + " scale=" + loaded.Root.transform.localScale);
        }

        private static void AssertControllers(RuntimeLoadedModel loaded)
        {
            var model = loaded.Model;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(BuiltInPrefabPath);
            if (prefab == null)
            {
                throw new FileNotFoundException("内置 prefab 缺失：" + BuiltInPrefabPath);
            }

            var external = new[]
            {
                Enabled<CubismUpdateController>(model.gameObject),
                Enabled<CubismExpressionController>(model.gameObject),
                Enabled<CubismParameterStore>(model.gameObject),
                Enabled<CubismPoseController>(model.gameObject),
                Enabled<CubismFadeController>(model.gameObject),
                Enabled<CubismMaskController>(model.gameObject),
                Enabled<CubismPhysicsController>(model.gameObject)
            };
            var builtIn = new[]
            {
                Enabled<CubismUpdateController>(prefab),
                Enabled<CubismExpressionController>(prefab),
                Enabled<CubismParameterStore>(prefab),
                Enabled<CubismPoseController>(prefab),
                Enabled<CubismFadeController>(prefab),
                Enabled<CubismMaskController>(prefab),
                Enabled<CubismPhysicsController>(prefab)
            };
            var names = new[]
            {
                "Update", "Expression", "ParameterStore", "Pose", "Fade", "Mask", "Physics"
            };
            var mismatches = new List<string>();
            for (var i = 0; i < external.Length; i++)
            {
                if (external[i] != builtIn[i]) mismatches.Add(names[i]);
            }

            var ok = mismatches.Count == 0;
            Debug.Log("CI_M3_CONTROLLERS external=" + string.Join(",", external)
                + " builtIn=" + string.Join(",", builtIn)
                + " externalGated=" + string.Join(",",
                    new[] { external[0], external[1], external[2], external[3], external[4] })
                + " builtInGated=" + string.Join(",",
                    new[] { builtIn[0], builtIn[1], builtIn[2], builtIn[3], builtIn[4] })
                + " mismatch=" + string.Join(",", mismatches)
                + " ok=" + ok);
            if (!ok)
            {
                throw new InvalidOperationException("控制器集合与内置模型不一致");
            }
        }

        private static System.Collections.Generic.List<string> ControllerNames(GameObject root)
        {
            var names = new System.Collections.Generic.List<string>();
            foreach (var component in root.GetComponentsInChildren<MonoBehaviour>(true))
            {
                var type = component.GetType();
                if (type.Namespace != null && type.Namespace.StartsWith("Live2D.Cubism")
                    && (type.Name.EndsWith("Controller") || type.Name.EndsWith("ParameterStore")))
                {
                    names.Add(type.Name);
                }
            }

            return names;
        }

        private static bool Enabled<T>(GameObject root) where T : Behaviour
        {
            var component = root.GetComponentInChildren<T>(true);
            return component != null && component.enabled;
        }

        private static void AssertTextureBudget(RuntimeLoadedModel loaded)
        {
            var limit = RuntimeModelLoader.GetTextureBudget();
            var maxSeen = 0;
            foreach (var texture in loaded.Textures)
            {
                maxSeen = Mathf.Max(maxSeen, Mathf.Max(texture.width, texture.height));
            }

            var fitAtLimit = RuntimeModelLoader.FitTextureDimensions(8192, 8192, limit);
            var fitAt1024 = RuntimeModelLoader.FitTextureDimensions(8192, 8192, 1024);
            // 预算分档回归：低 1024 / 中 2048 / 高画质 8GB 机回退 2048、12GB 机 4096
            var budgetOk = RuntimeModelLoader.BudgetFor(0, 12288) == 1024
                && RuntimeModelLoader.BudgetFor(1, 12288) == 2048
                && RuntimeModelLoader.BudgetFor(2, 8192) == 2048
                && RuntimeModelLoader.BudgetFor(2, 10176) == 2048
                && RuntimeModelLoader.BudgetFor(2, 10240) == 4096
                && RuntimeModelLoader.BudgetFor(2, 12288) == 4096;
            var ok = maxSeen <= limit
                && fitAtLimit.x == limit && fitAtLimit.y == limit
                && fitAt1024.x == 1024 && fitAt1024.y == 1024
                && budgetOk;
            Debug.Log("CI_M3_TEXTURE_BUDGET memoryMb=" + SystemInfo.systemMemorySize
                + " limit=" + limit + " maxSeen=" + maxSeen
                + " fit8192AtLimit=" + fitAtLimit.x + "x" + fitAtLimit.y
                + " fit8192At1024=" + fitAt1024.x + "x" + fitAt1024.y
                + " table8g=" + RuntimeModelLoader.BudgetFor(2, 8192)
                + " table12g=" + RuntimeModelLoader.BudgetFor(2, 12288)
                + " budgetOk=" + budgetOk
                + " ok=" + ok);
            if (!ok)
            {
                throw new InvalidOperationException("贴图尺寸超过内存预算或分档回归失败");
            }
        }

        private static void LogStats(RuntimeLoadedModel loaded)
        {
            var model = loaded.Model;
            var physics = model.GetComponent<CubismPhysicsController>();
            var mask = model.GetComponent<CubismMaskController>();
            Debug.Log("CI_M3_STATS drawables=" + model.Drawables.Length
                + " parameters=" + model.Parameters.Length
                + " physicsParams=" + (physics != null && physics.Parameters != null
                    ? physics.Parameters.Length : 0)
                + " maskDrawables=" + loaded.MaskDrawableCount
                + " maskController=" + (mask != null)
                + " maskBuffer=" + (loaded.MaskTexture != null ? loaded.MaskTexture.Size : 0)
                + " textures=" + loaded.Textures.Count);
            for (var i = 0; i < loaded.Textures.Count; i++)
            {
                var texture = loaded.Textures[i];
                Debug.Log("CI_M3_TEXTURE index=" + i + " name=" + texture.name
                    + " size=" + texture.width + "x" + texture.height);
            }

            if (loaded.MaskTexture != null)
            {
                Debug.Log("CI_M3_MASK size=" + loaded.MaskTexture.Size
                    + " renderTextures=" + loaded.MaskTexture.RenderTextureCount);
            }
        }

        private static void ExecuteMaskCommandBuffer()
        {
            var proxy = GameObject.Find("cubism_MaskCommandBuffer");
            if (proxy == null)
            {
                Debug.LogWarning("CI_M3_MASK proxy missing");
                return;
            }

            proxy.SendMessage("LateUpdate", SendMessageOptions.DontRequireReceiver);
            Debug.Log("CI_M3_MASK commandBuffer=executed");
        }

        private static void Capture(Camera camera, string path, int width, int height)
        {
            var full = Path.GetFullPath(Path.Combine(Application.dataPath, "..", path));
            Directory.CreateDirectory(Path.GetDirectoryName(full));
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            var previous = camera.targetTexture;
            var previousActive = RenderTexture.active;
            try
            {
                camera.targetTexture = rt;
                camera.Render();
                RenderTexture.active = rt;
                var texture = new Texture2D(width, height, TextureFormat.RGB24, false);
                texture.ReadPixels(new Rect(0f, 0f, width, height), 0, 0);
                texture.Apply();
                File.WriteAllBytes(full, texture.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(texture);
                Debug.Log("CI_M3_SHOT path=" + full + " size=" + width + "x" + height);
            }
            finally
            {
                camera.targetTexture = previous;
                RenderTexture.active = previousActive;
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
            }
        }
    }
}
