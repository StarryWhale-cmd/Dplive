using System;
using System.Collections.Generic;
using System.IO;
using DeskPet.Import;
using Live2D.Cubism.Core;
using Live2D.Cubism.Framework;
using Live2D.Cubism.Framework.Expression;
using Live2D.Cubism.Framework.MotionFade;
using Live2D.Cubism.Framework.Physics;
using Live2D.Cubism.Framework.Pose;
using Live2D.Cubism.Rendering;
using Live2D.Cubism.Rendering.Masking;
using UnityEngine;

namespace DeskPet
{
    /// <summary>
    /// M3-2a：常驻组件根上的模型宿主。启动时只负责加载/绑定，不接切换 UI。
    /// Assets/Scripts 不得引用 UnityEditor；基线控制器从已实例化内置模型读取。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("DeskPet/Model Host")]
    public sealed class ModelHost : MonoBehaviour
    {
        private static readonly string[] ControllerNames =
        {
            "Update", "Expression", "ParameterStore", "Pose", "Fade", "Mask", "Physics"
        };

        private const string BuiltInDisplayName = "内置模型";
        private const string EmptyDisplayName = "无模型";

        private static readonly bool[] ConstantControllerBaseline =
        {
            true, true, true, true, true, true, true
        };

        [SerializeField]
        private CubismModel _builtInModel;

        private bool[] _builtInControllers;
        private RuntimeLoadedModel _loaded;
        private string _lastError = string.Empty;
        private int _bindCount;
        private string _currentId = string.Empty;
        private string _currentDisplayName = string.Empty;
        private string _startupActiveId = string.Empty;
        private bool _startupActiveCaptured;

        public CubismModel BuiltInModel => _builtInModel;
        public CubismModel CurrentModel { get; private set; }
        public bool LastBindOk { get; private set; }
        public int BindCount => _bindCount;
        public string LastError => _lastError;
        public bool IsExternalLoaded => _loaded != null;
        public RuntimeMotionData CurrentMotionData => _loaded != null ? _loaded.MotionData : null;
        public bool HasBuiltInModel => _builtInModel != null;
        public bool IsEmptyState => CurrentModel == null;
        public string CurrentId => _currentId;
        public string CurrentDisplayName => _currentDisplayName;

        /// <summary>当前模型变化（加载/切换/回退内置/销毁）；UI 用它重建按模型变化的列表。</summary>
        public event Action ModelChanged;

        private void Awake()
        {
            // SettingsPanel.Start 会先刷新模型库并清掉非法 active，启动加载仍要用原始值报出原因。
            _startupActiveId = SettingsStore.Current != null ? SettingsStore.Current.activeModelId : string.Empty;
            _startupActiveCaptured = true;
        }

        private void Start()
        {
            EnsureBuiltInModel();
#if DEVELOPMENT_BUILD
            if (GetComponent<DeskPet.Dev.M5AcceptanceProbe>() == null)
            {
                gameObject.AddComponent<DeskPet.Dev.M5AcceptanceProbe>();
            }
            if (GetComponent<DeskPet.Dev.DebugParamProbe>() == null)
            {
                gameObject.AddComponent<DeskPet.Dev.DebugParamProbe>();
            }
            if (GetComponent<DeskPet.Dev.MotionSmokeProbe>() == null)
            {
                gameObject.AddComponent<DeskPet.Dev.MotionSmokeProbe>();
            }
#endif
            EnsureHostUpdateDriver();
            CaptureBuiltInControllers();
            TryLoadActive();
        }

        /// <summary>无内置 CubismUpdateController 时挂宿主驱动；Dev 有内置控制器则保持原驱动，不重复挂。</summary>
        public void EnsureHostUpdateDriver()
        {
            if (GetComponent<CubismUpdateController>() != null) return;
            var existing = GetComponent<ModelHostUpdateDriver>();
            if (existing != null)
            {
                existing.Resolve();
                return;
            }
            var driver = gameObject.AddComponent<ModelHostUpdateDriver>();
            driver.Resolve();
            Debug.Log("CI_HOSTDRIVER attached order=-100");
        }

        public void EnsureBuiltInModel()
        {
            if (_builtInModel != null) return;
            if (_loaded != null || CurrentModel != null) return;
            _builtInModel = GetComponent<CubismModel>();
            if (_builtInModel == null) _builtInModel = GetComponentInChildren<CubismModel>(true);
        }

        /// <summary>启动快照：有内置从内置读七项 enabled；无内置用常量七项基线。</summary>
        public bool CaptureBuiltInControllers()
        {
            EnsureBuiltInModel();
            if (_builtInModel == null)
            {
                _builtInControllers = (bool[])ConstantControllerBaseline.Clone();
                return true;
            }

            _builtInControllers = new[]
            {
                Enabled<CubismUpdateController>(_builtInModel.gameObject),
                Enabled<CubismExpressionController>(_builtInModel.gameObject),
                Enabled<CubismParameterStore>(_builtInModel.gameObject),
                Enabled<CubismPoseController>(_builtInModel.gameObject),
                Enabled<CubismFadeController>(_builtInModel.gameObject),
                Enabled<CubismMaskController>(_builtInModel.gameObject),
                Enabled<CubismPhysicsController>(_builtInModel.gameObject)
            };
            return true;
        }

        public bool ValidateControllers(CubismModel model)
        {
            if (model == null)
            {
                _lastError = "控制器比较缺少外部模型或内置基线";
                return false;
            }

            if (_builtInControllers == null)
            {
                CaptureBuiltInControllers();
            }

            var actual = new[]
            {
                Enabled<CubismUpdateController>(model.gameObject),
                Enabled<CubismExpressionController>(model.gameObject),
                Enabled<CubismParameterStore>(model.gameObject),
                Enabled<CubismPoseController>(model.gameObject),
                Enabled<CubismFadeController>(model.gameObject),
                Enabled<CubismMaskController>(model.gameObject),
                Enabled<CubismPhysicsController>(model.gameObject)
            };
            var ok = true;
            for (var i = 0; i < actual.Length; i++)
            {
                if (actual[i] == _builtInControllers[i]) continue;
                ok = false;
                _lastError += ControllerNames[i] + "=" + actual[i]
                    + "(builtIn=" + _builtInControllers[i] + ") ";
            }

            Debug.Log("CI_M3HOST_CONTROLLERS actual=" + string.Join(",", actual)
                + " builtIn=" + string.Join(",", _builtInControllers) + " ok=" + ok);
            return ok;
        }

        /// <summary>按 activeModelId 启动加载；失败回退内置（无内置进入空状态）。</summary>
        public bool TryLoadActive()
        {
            var active = _startupActiveCaptured
                ? _startupActiveId
                : (SettingsStore.Current != null ? SettingsStore.Current.activeModelId : string.Empty);
            _startupActiveCaptured = false;
            if (string.IsNullOrEmpty(active))
            {
                if (_builtInModel != null)
                {
                    CurrentModel = _builtInModel;
                    _currentId = string.Empty;
                    _currentDisplayName = BuiltInDisplayName;
                    InteractionProfileStore.SetActiveModelId(string.Empty);
                    return false;
                }

                EnterEmptyState(string.Empty);
                return false;
            }

            var modelsRoot = Path.Combine(Application.persistentDataPath, "models");
            var library = new ModelLibrary(modelsRoot);
            var entry = library.Get(active);
            var fallbackDir = entry != null && !string.IsNullOrEmpty(entry.Directory)
                ? entry.Directory : Path.Combine(modelsRoot, active);
            if (entry == null || entry.Meta == null)
            {
                _lastError = "meta.json 缺失/损坏，回退 glob：" + active;
                Debug.LogWarning("CI_M3HOST " + _lastError);
                return LoadGlob(fallbackDir, active, active);
            }

            if (!entry.IsValid)
            {
                LastBindOk = false;
                _lastError = "active 皮套无效：" + active + " " + entry.InvalidReason;
                FallbackToBuiltInOrEmpty("CI_M3HOST fallback");
                return false;
            }

            var dir = entry.Directory;
            var relative = entry.Meta.model3;
            if (string.IsNullOrEmpty(relative))
            {
                _lastError = "meta.model3 为空，回退 glob";
                Debug.LogWarning("CI_M3HOST " + _lastError);
                return LoadGlob(dir, active, active);
            }

            try
            {
                var model3 = Path.Combine(dir, relative.Replace('/', Path.DirectorySeparatorChar));
                return LoadForTest(dir, model3, active, string.IsNullOrEmpty(entry.Meta.displayName) ? active : entry.Meta.displayName);
            }
            catch (Exception e)
            {
                LastBindOk = false;
                _lastError = e.GetType().Name + ": " + e.Message;
                FallbackToBuiltInOrEmpty("CI_M3HOST fallback");
                return false;
            }
        }

        private bool LoadGlob(string dir, string id, string displayName)
        {
            if (!Directory.Exists(dir))
            {
                LastBindOk = false;
                _lastError += "；目录不存在";
                FallbackAfterLoadFailure();
                return false;
            }

            var glob = Directory.GetFiles(dir, "*.model3.json", SearchOption.AllDirectories);
            if (glob.Length == 0)
            {
                LastBindOk = false;
                _lastError += "；glob 未找到 model3.json";
                FallbackAfterLoadFailure();
                return false;
            }

            return LoadForTest(dir, glob[0], id, displayName);
        }

        /// <summary>加载并绑定；同一次模型连续 BindAll 两次必须幂等。</summary>
        public bool LoadForTest(string packageDir, string model3Path, string id = null, string displayName = null)
        {
            if (_builtInControllers == null && !CaptureBuiltInControllers())
            {
                return false;
            }

            try
            {
                _loaded = RuntimeModelLoader.Load(packageDir, model3Path, transform.parent, _builtInModel != null ? _builtInModel.transform : null);
                if (!ValidateControllers(_loaded.Model))
                {
                    DestroyLoadedModel();
                    return false;
                }

                if (!BindAll(_loaded.Model))
                {
                    DestroyLoadedModel();
                    return false;
                }
                AttachExternalUpdater(_loaded);
                AttachExternalEyeBlink(_loaded.Model);

                SetRendererVisible(_loaded.Model, true);
                CurrentModel = _loaded.Model;
                _currentId = id ?? string.Empty;
                _currentDisplayName = string.IsNullOrEmpty(displayName)
                    ? Path.GetFileName(packageDir.TrimEnd(
                        Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
                    : displayName;
                SetRendererVisible(_builtInModel, false);
                LastBindOk = true;
                NotifyModelChanged();
                return true;
            }
            catch (Exception e)
            {
                LastBindOk = false;
                _lastError = e.GetType().Name + ": " + e.Message;
                if (_loaded != null)
                {
                    DestroyLoadedModel();
                }
                else if (_builtInModel != null)
                {
                    CurrentModel = _builtInModel;
                    _currentDisplayName = BuiltInDisplayName;
                }
                else
                {
                    EnterEmptyState(_lastError);
                }
                Debug.LogError("CI_M3HOST load failed reason=" + _lastError);
                return false;
            }
        }

        /// <summary>M3-2b：列表点行立即切换；staging 成功才销毁旧模型。</summary>
        public bool SwitchTo(string id)
        {
            if (string.IsNullOrEmpty(id)) return SwitchToBuiltIn();
            var library = new ModelLibrary(Path.Combine(Application.persistentDataPath, "models"));
            var entry = library.Get(id);
            if (entry == null || !entry.IsValid || entry.Meta == null)
            {
                _lastError = "皮套无效：" + (entry != null ? entry.InvalidReason : "不存在");
                LastBindOk = false;
                if (_builtInModel == null && CurrentModel == null && _loaded == null)
                {
                    EnterEmptyState(_lastError);
                }
                Debug.LogWarning("CI_M3HOST_SWITCH fail id=" + id + " reason=" + _lastError);
                return false;
            }

            var model3 = Path.Combine(entry.Directory,
                entry.Meta.model3.Replace('/', Path.DirectorySeparatorChar));
            return SwitchToPackage(entry.Directory, model3, id,
                string.IsNullOrEmpty(entry.Meta.displayName) ? id : entry.Meta.displayName);
        }

        public bool SwitchToBuiltIn()
        {
            if (_builtInModel == null)
            {
                EnterEmptyState(string.Empty);
                Debug.Log("CI_M3HOST_SWITCH empty ok=True");
                return true;
            }

            var old = _loaded;
            _loaded = null;
            DestroyRuntime(old);
            SetRendererVisible(_builtInModel, true);
            if (!BindAll(_builtInModel))
            {
                LastBindOk = false;
                return false;
            }

            CurrentModel = _builtInModel;
            _currentId = string.Empty;
            _currentDisplayName = BuiltInDisplayName;
            LastBindOk = true;
            Debug.Log("CI_M3HOST_SWITCH builtIn ok=True");
            NotifyModelChanged();
            return true;
        }

        public bool SwitchToForTest(string packageDir, string model3Path, string id, string displayName)
        {
            return SwitchToPackage(packageDir, model3Path, id, displayName);
        }

        private bool SwitchToPackage(string packageDir, string model3Path, string id, string displayName)
        {
            if (_builtInControllers == null && !CaptureBuiltInControllers())
            {
                return false;
            }

            var oldLoaded = _loaded;
            var oldModel = CurrentModel;
            var oldId = _currentId;
            var oldDisplay = _currentDisplayName;
            RuntimeLoadedModel staged = null;
            try
            {
                staged = RuntimeModelLoader.Load(packageDir, model3Path, transform.parent, _builtInModel != null ? _builtInModel.transform : null);
                SetRendererVisible(staged.Model, false, false);
                if (staged.Root != null) staged.Root.SetActive(true);
                if (!ValidateControllers(staged.Model))
                {
                    throw new InvalidOperationException("控制器校验失败");
                }

                if (!BindAll(staged.Model))
                {
                    throw new InvalidOperationException("BindModel 失败");
                }
                AttachExternalUpdater(staged);
                AttachExternalEyeBlink(staged.Model);

                if (!AdvanceOneFrame(staged.Model))
                {
                    throw new InvalidOperationException("首帧校验失败");
                }
            }
            catch (Exception e)
            {
                _lastError = e.GetType().Name + ": " + e.Message;
                LastBindOk = false;
                DestroyRuntime(staged);
                if (oldModel != null)
                {
                    BindAll(oldModel);
                    CurrentModel = oldModel;
                    _currentId = oldId;
                    _currentDisplayName = oldDisplay;
                    if (oldLoaded != null && oldLoaded.Root != null)
                    {
                        oldLoaded.Root.SetActive(true);
                    }
                }
                else if (_builtInModel == null)
                {
                    EnterEmptyState(_lastError);
                }

                Debug.LogWarning("CI_M3HOST_SWITCH fail id=" + id + " reason=" + _lastError);
                return false;
            }

            SetRendererVisible(staged.Model, true);
            SetRendererVisible(_builtInModel, false);
            _loaded = staged;
            CurrentModel = staged.Model;
            _currentId = id ?? string.Empty;
            _currentDisplayName = string.IsNullOrEmpty(displayName) ? _currentId : displayName;
            LastBindOk = true;
            _lastError = string.Empty;
            DestroyRuntime(oldLoaded);
            Debug.Log("CI_M3HOST_SWITCH ok id=" + _currentId
                + " display=" + _currentDisplayName + " bind=" + _bindCount);
            NotifyModelChanged();
            return true;
        }

        /// <summary>真正控制可见性：CubismRenderer 更新开关 + 其 MeshRenderer。</summary>
        public static void SetRendererVisible(CubismModel model, bool visible)
        {
            SetRendererVisible(model, visible, true);
        }

        public static void SetRendererVisible(CubismModel model, bool visible, bool stopController)
        {
            if (model == null) return;
            // CubismRenderController 每帧会按 drawable 状态重开 MeshRenderer；
            // 隐藏时必须同时停掉控制器，否则下一帧又被打开。
            var controller = model.GetComponent<CubismRenderController>();
            if (controller != null && stopController) controller.enabled = visible;
            foreach (var renderer in model.GetComponentsInChildren<CubismRenderer>(true))
            {
                if (renderer == null) continue;
                renderer.enabled = visible;
                var meshRenderer = renderer.MeshRenderer;
                if (meshRenderer != null) meshRenderer.enabled = visible;
            }
        }

        private void AttachExternalUpdater(RuntimeLoadedModel loaded)
        {
            if (loaded == null || loaded.Model == null) return;
            var root = loaded.Model.gameObject;
            var updater = root.GetComponent<ExternalModelUpdater>();
            if (updater == null) updater = root.AddComponent<ExternalModelUpdater>();
            updater.Target = GetComponent<PetFinalApply>();
            var update = root.GetComponent<CubismUpdateController>();
            if (update != null) update.Refresh();
            var expressions = GetComponent<PetExpressions>();
            if (expressions != null) expressions.LogDiagnostics("externalStore.attach");
        }

        /// <summary>外部模型的眨眼输入：内置由 ModelIdlePreview 挂，外部必须在自己的根上挂一份。</summary>
        private static void AttachExternalEyeBlink(CubismModel model)
        {
            if (model == null) return;
            var go = model.gameObject;
            var controller = go.GetComponent<CubismEyeBlinkController>();
            if (controller == null) return;
            // 外部模型没有 CubismParameterStore 每帧回滚，Multiply 会逐帧相乘把眼睑衰减到 0（实测常闭），只能 Override。
            controller.BlendMode = CubismParameterBlendMode.Override;
            var input = go.GetComponent<CubismAutoEyeBlinkInput>();
            if (input == null) input = go.AddComponent<CubismAutoEyeBlinkInput>();
            input.Mean = 2.5f;
            input.MaximumDeviation = 1.25f;
            var settings = SettingsStore.Current;
            input.enabled = settings == null || settings.blinkEnabled;
        }

        /// <summary>设置面板开关眨眼时，外部模型同步开关。</summary>
        public void SetExternalBlinking(bool on)
        {
            if (_loaded == null || _loaded.Model == null) return;
            var input = _loaded.Model.gameObject.GetComponent<CubismAutoEyeBlinkInput>();
            if (input != null) input.enabled = on;
        }

        private static readonly string[] FirstFrameProbeParams =
        {
            "ParamAngleX", "ParamAngleY", "ParamAngleZ",
            "ParamBodyAngleX", "ParamBodyAngleY", "ParamBodyAngleZ",
            "ParamEyeBallX", "ParamEyeBallY", "ParamBreath"
        };

        private bool AdvanceOneFrame(CubismModel model)
        {
            var update = model.GetComponent<CubismUpdateController>();
            var bridge = GetComponent<ParamBridge>();
            if (update == null || bridge == null || bridge.Model != model) return false;
            update.Refresh();

            var tried = new List<string>();
            var best = new FrameProbeResult();
            var anyCandidate = false;
            var totalDrawables = model.Drawables != null ? model.Drawables.Length : 0;

            for (var i = 0; i < FirstFrameProbeParams.Length; i++)
            {
                var parameter = model.Parameters.FindById(FirstFrameProbeParams[i]);
                if (!IsUsableProbeParameter(parameter)) continue;
                anyCandidate = true;
                tried.Add(parameter.Id);
                var result = ProbeFirstFrameParameter(model, update, bridge, parameter, totalDrawables);
                if (result.BetterThan(best)) best = result;
                if (result.ok)
                {
                    Debug.Log("CI_M3HOST_STAGING_FRAMES frames=2 param=" + parameter.Id
                        + " drawables=" + result.validDrawables + "/" + totalDrawables
                        + " meshDelta=" + result.aggregateDelta.ToString("F5")
                        + " maxDrawableDelta=" + result.maxDrawableDelta.ToString("F5")
                        + " boundsDelta=" + result.boundsDelta.ToString("F5")
                        + " changed=" + result.changedDrawables + " ok=True");
                    return true;
                }

                Debug.Log("CI_M3HOST_STAGING_TRY param=" + parameter.Id
                    + " drawables=" + result.validDrawables + "/" + totalDrawables
                    + " meshDelta=" + result.aggregateDelta.ToString("F5")
                    + " maxDrawableDelta=" + result.maxDrawableDelta.ToString("F5")
                    + " boundsDelta=" + result.boundsDelta.ToString("F5")
                    + " changed=" + result.changedDrawables + " ok=False");
            }

            // 标准参数都不存在或全部不动时，再尝试少量有实际取值范围的参数，避免只认标准参数名。
            var fallback = 0;
            var parameters = model.Parameters;
            if (parameters != null)
            {
                for (var i = 0; i < parameters.Length && fallback < 8; i++)
                {
                    var parameter = parameters[i];
                    if (!IsUsableProbeParameter(parameter)) continue;
                    if (parameter.MaximumValue - parameter.MinimumValue < 0.01f) continue;
                    if (tried.Contains(parameter.Id)) continue;
                    anyCandidate = true;
                    fallback++;
                    tried.Add(parameter.Id);
                    var result = ProbeFirstFrameParameter(model, update, bridge, parameter, totalDrawables);
                    if (result.BetterThan(best)) best = result;
                    if (result.ok)
                    {
                        Debug.Log("CI_M3HOST_STAGING_FRAMES frames=2 param=" + parameter.Id
                            + " drawables=" + result.validDrawables + "/" + totalDrawables
                            + " meshDelta=" + result.aggregateDelta.ToString("F5")
                            + " maxDrawableDelta=" + result.maxDrawableDelta.ToString("F5")
                            + " boundsDelta=" + result.boundsDelta.ToString("F5")
                            + " changed=" + result.changedDrawables + " ok=True");
                        return true;
                    }

                    Debug.Log("CI_M3HOST_STAGING_TRY param=" + parameter.Id
                        + " drawables=" + result.validDrawables + "/" + totalDrawables
                        + " meshDelta=" + result.aggregateDelta.ToString("F5")
                        + " maxDrawableDelta=" + result.maxDrawableDelta.ToString("F5")
                        + " boundsDelta=" + result.boundsDelta.ToString("F5")
                        + " changed=" + result.changedDrawables + " ok=False");
                }
            }

            Debug.Log("CI_M3HOST_STAGING_FRAMES frames=2 param=none drawables="
                + best.validDrawables + "/" + totalDrawables
                + " meshDelta=" + best.aggregateDelta.ToString("F5")
                + " maxDrawableDelta=" + best.maxDrawableDelta.ToString("F5")
                + " boundsDelta=" + best.boundsDelta.ToString("F5")
                + " changed=" + best.changedDrawables
                + " tried=" + string.Join(",", tried.ToArray())
                + " anyCandidate=" + anyCandidate + " ok=False");
            return false;
        }

        private static bool IsUsableProbeParameter(CubismParameter parameter)
        {
            return parameter != null
                && parameter.MaximumValue - parameter.MinimumValue > 0.0001f;
        }

        private FrameProbeResult ProbeFirstFrameParameter(CubismModel model, CubismUpdateController update,
            ParamBridge bridge, CubismParameter parameter, int totalDrawables)
        {
            DrawableFrame first = default(DrawableFrame);
            DrawableFrame second = default(DrawableFrame);
            try
            {
                for (var frame = 0; frame < 2; frame++)
                {
                    var ratio = frame == 0 ? 0.25f : 0.75f;
                    bridge.SetRaw(parameter, Mathf.Lerp(parameter.MinimumValue,
                        parameter.MaximumValue, ratio));
                    model.ForceUpdateNow();
                    update.SendMessage("LateUpdate", SendMessageOptions.DontRequireReceiver);
                    if (frame == 0) first = CaptureDrawableFrame(model);
                    else second = CaptureDrawableFrame(model);
                }
            }
            finally
            {
                bridge.ResetToDefault(parameter.Id);
            }

            return CompareDrawableFrames(first, second, totalDrawables);
        }

        private struct DrawableSample
        {
            public bool valid;
            public Vector3 centroid;
            public Bounds bounds;
        }

        private struct DrawableFrame
        {
            public DrawableSample[] samples;
            public int validDrawables;
            public bool hasGeometry;
            public Vector3 aggregateCentroid;
            public Bounds aggregateBounds;
        }

        private struct FrameProbeResult
        {
            public bool ok;
            public int validDrawables;
            public float aggregateDelta;
            public float maxDrawableDelta;
            public float boundsDelta;
            public int changedDrawables;

            public bool BetterThan(FrameProbeResult other)
            {
                return aggregateDelta + maxDrawableDelta + boundsDelta
                    > other.aggregateDelta + other.maxDrawableDelta + other.boundsDelta;
            }
        }

        private static DrawableFrame CaptureDrawableFrame(CubismModel model)
        {
            var drawables = model.Drawables;
            var frame = new DrawableFrame();
            if (drawables == null)
            {
                frame.samples = new DrawableSample[0];
                return frame;
            }

            frame.samples = new DrawableSample[drawables.Length];
            var totalCentroid = Vector3.zero;
            long totalVertices = 0;
            var hasBounds = false;
            var union = new Bounds();
            for (var i = 0; i < drawables.Length; i++)
            {
                var drawable = drawables[i];
                if (drawable == null || !drawable.gameObject.activeInHierarchy)
                {
                    continue;
                }

                var renderer = drawable.GetComponent<CubismRenderer>();
                if (renderer == null || renderer.Mesh == null || renderer.Mesh.vertexCount == 0)
                {
                    continue;
                }

                var mesh = renderer.Mesh;
                var colors = mesh.colors;
                if (colors != null && colors.Length > 0)
                {
                    var maxAlpha = 0f;
                    for (var c = 0; c < colors.Length; c++)
                    {
                        if (colors[c].a > maxAlpha) maxAlpha = colors[c].a;
                    }
                    if (maxAlpha <= 0.001f)
                    {
                        continue;
                    }
                }

                var vertices = mesh.vertices;
                if (vertices == null || vertices.Length == 0)
                {
                    continue;
                }

                var sum = Vector3.zero;
                var bounds = new Bounds(vertices[0], Vector3.zero);
                for (var v = 0; v < vertices.Length; v++)
                {
                    sum += vertices[v];
                    bounds.Encapsulate(vertices[v]);
                }

                var sample = new DrawableSample
                {
                    valid = true,
                    centroid = sum / vertices.Length,
                    bounds = bounds
                };
                frame.samples[i] = sample;
                frame.validDrawables++;
                totalCentroid += sum;
                totalVertices += vertices.Length;
                if (!hasBounds)
                {
                    union = bounds;
                    hasBounds = true;
                }
                else
                {
                    union.Encapsulate(bounds);
                }
            }

            frame.hasGeometry = totalVertices > 0;
            if (frame.hasGeometry)
            {
                frame.aggregateCentroid = totalCentroid / totalVertices;
                frame.aggregateBounds = union;
            }

            return frame;
        }

        private static FrameProbeResult CompareDrawableFrames(DrawableFrame first, DrawableFrame second,
            int totalDrawables)
        {
            var result = new FrameProbeResult();
            result.validDrawables = Mathf.Min(first.validDrawables, second.validDrawables);
            if (!first.hasGeometry || !second.hasGeometry)
            {
                return result;
            }

            result.aggregateDelta = Vector3.Distance(first.aggregateCentroid, second.aggregateCentroid);
            result.boundsDelta = Mathf.Max(
                Vector3.Distance(first.aggregateBounds.min, second.aggregateBounds.min),
                Vector3.Distance(first.aggregateBounds.max, second.aggregateBounds.max));
            var count = Mathf.Min(first.samples.Length, second.samples.Length);
            for (var i = 0; i < count; i++)
            {
                var a = first.samples[i];
                var b = second.samples[i];
                if (!a.valid || !b.valid) continue;
                var centroidDelta = Vector3.Distance(a.centroid, b.centroid);
                var boundsDelta = Mathf.Max(
                    Vector3.Distance(a.bounds.min, b.bounds.min),
                    Vector3.Distance(a.bounds.max, b.bounds.max));
                var delta = Mathf.Max(centroidDelta, boundsDelta);
                if (delta > result.maxDrawableDelta) result.maxDrawableDelta = delta;
                if (delta > 0.0001f) result.changedDrawables++;
            }

            result.ok = FirstFrameDeltaAccepted(result.aggregateDelta, result.maxDrawableDelta,
                result.boundsDelta, result.validDrawables);
            return result;
        }

        private const float FirstFrameDeltaThreshold = 0.0001f;

        private static bool FirstFrameDeltaAccepted(float aggregateDelta, float maxDrawableDelta,
            float boundsDelta, int validDrawables)
        {
            return validDrawables > 0
                && (aggregateDelta > FirstFrameDeltaThreshold
                    || maxDrawableDelta > FirstFrameDeltaThreshold
                    || boundsDelta > FirstFrameDeltaThreshold);
        }

#if UNITY_EDITOR
        public static bool FirstFrameDeltaAcceptedForTest(float aggregateDelta, float maxDrawableDelta,
            float boundsDelta, int validDrawables)
        {
            return FirstFrameDeltaAccepted(aggregateDelta, maxDrawableDelta, boundsDelta, validDrawables);
        }
#endif

        private void DestroyRuntime(RuntimeLoadedModel loaded)
        {
            if (loaded == null) return;
            var destroy = Application.isPlaying
                ? (Action<UnityEngine.Object>)Destroy
                : (Action<UnityEngine.Object>)DestroyImmediate;
            var hadExpressions = loaded.ExpressionList != null || loaded.ExpressionData.Count > 0;
            var hadMotion = loaded.MotionData != null;
            if (loaded.Model != null)
            {
                var expressionController = loaded.Model.GetComponent<CubismExpressionController>();
                if (expressionController != null) expressionController.ExpressionsList = null;
                var motionBinding = loaded.Model.GetComponent<RuntimeMotionBinding>();
                if (motionBinding != null) motionBinding.Dispose();
            }

            if (loaded.ExpressionList != null)
            {
                destroy(loaded.ExpressionList);
                loaded.ExpressionList = null;
            }

            foreach (var expressionData in loaded.ExpressionData)
            {
                if (expressionData != null) destroy(expressionData);
            }

            loaded.ExpressionData.Clear();
            if (hadExpressions) Debug.Log("CI_M3HOST_DESTROY expr=1");
            loaded.MotionData = null;
            if (hadMotion) Debug.Log("CI_M3HOST_DESTROY motion=1");
            if (loaded.MaskTexture != null)
            {
                var mask = loaded.MaskTexture;
                loaded.MaskTexture = null;
                destroy(mask);
            }
            if (loaded.Root != null) destroy(loaded.Root);
            foreach (var texture in loaded.Textures)
            {
                if (texture != null) destroy(texture);
            }
            loaded.Textures.Clear();
        }

        public bool BindAll(CubismModel model)
        {
            if (model == null)
            {
                _lastError = "BindAll model=null";
                return false;
            }

            var bridge = GetComponent<ParamBridge>();
            var mouth = GetComponent<MouthSync>();
            var gaze = GetComponent<PetGaze>();
            var expressions = GetComponent<PetExpressions>();
            var motion = GetComponent<PetIdleMotion>();
            var poke = GetComponent<PetPokeFx>();
            var sleep = GetComponent<PetSleep>();
            var shadow = GetComponent<PetShadow>();
            var interact = GetComponent<PetInteract>();
            var finalApply = GetComponent<PetFinalApply>();
            var modelZoom = GetComponent<PetModelZoom>();
            var ok = bridge != null && mouth != null && gaze != null && expressions != null
                && motion != null && poke != null && sleep != null && shadow != null
                && interact != null && finalApply != null;
            if (!ok)
            {
                _lastError = "组件根缺少 BindModel 目标";
                Debug.LogError("CI_M3HOST bind missing bridge=" + (bridge != null)
                    + " mouth=" + (mouth != null) + " gaze=" + (gaze != null)
                    + " expr=" + (expressions != null) + " motion=" + (motion != null)
                    + " poke=" + (poke != null) + " sleep=" + (sleep != null)
                    + " shadow=" + (shadow != null) + " interact=" + (interact != null)
                    + " final=" + (finalApply != null));
                return false;
            }

            bridge.BindModel(model);
            mouth.BindModel(model);
            gaze.BindModel(model);
            expressions.BindModel(model);
            motion.BindModel(model, model != _builtInModel);
            var idlePreview = GetComponent<DeskPet.Dev.ModelIdlePreview>();
            if (idlePreview != null) idlePreview.BindModel(model);
            poke.BindModel(model);
            sleep.BindModel(model);
            shadow.BindModel(model);
            interact.BindModel(model);
            finalApply.BindModel(model);
            if (modelZoom != null) modelZoom.BindModel(model);
            if (!ValidateOwnership(model))
            {
                LastBindOk = false;
                return false;
            }
            _bindCount++;
            LastBindOk = true;
            Debug.Log("CI_M3HOST_BIND count=" + _bindCount
                + " params=" + bridge.CachedCount
                + " expressions=" + expressions.Count
                + " interactModel=" + (interact != null));
            return true;
        }

        public bool ValidateOwnership(CubismModel model)
        {
            var bridge = GetComponent<ParamBridge>();
            var gaze = GetComponent<PetGaze>();
            var expressions = GetComponent<PetExpressions>();
            var motion = GetComponent<PetIdleMotion>();
            var poke = GetComponent<PetPokeFx>();
            var sleep = GetComponent<PetSleep>();
            var shadow = GetComponent<PetShadow>();
            var interact = GetComponent<PetInteract>();
            var finalApply = GetComponent<PetFinalApply>();
            var parameter = model.Parameters.Length > 0 ? model.Parameters[0] : null;
            var bridgeParam = parameter != null ? bridge.Find(parameter.Id) : null;
            var ok = bridge.Model == model
                && bridgeParam == parameter
                && gaze.BoundModel == model
                && expressions.BoundModel == model
                && motion.BoundModel == model
                && poke.BoundModel == model
                && sleep.BoundModel == model
                && shadow.BoundModel == model
                && interact.BoundModel == model
                && finalApply.BoundModel == model;
            Debug.Log("CI_M3HOST_OWNERSHIP bridge=" + (bridge.Model == model)
                + " paramRef=" + (bridgeParam == parameter)
                + " gaze=" + (gaze.BoundModel == model)
                + " expr=" + (expressions.BoundModel == model)
                + " motion=" + (motion.BoundModel == model)
                + " poke=" + (poke.BoundModel == model)
                + " sleep=" + (sleep.BoundModel == model)
                + " shadow=" + (shadow.BoundModel == model)
                + " interact=" + (interact.BoundModel == model)
                + " final=" + (finalApply.BoundModel == model)
                + " ok=" + ok);
            return ok;
        }

        private void OnDestroy()
        {
            var loaded = _loaded;
            _loaded = null;
            if (loaded != null) DestroyRuntime(loaded);
        }

        public void DestroyLoadedModel()
        {
            if (_loaded == null) return;
            if (_builtInModel == null)
            {
                EnterEmptyState(_lastError);
                return;
            }

            var loaded = _loaded;
            _loaded = null;
            DestroyRuntime(loaded);
            SetRendererVisible(_builtInModel, true);
            CurrentModel = _builtInModel;
            _currentId = string.Empty;
            _currentDisplayName = BuiltInDisplayName;
            NotifyModelChanged();
        }

        private void FallbackToBuiltInOrEmpty(string logPrefix)
        {
            if (_builtInModel != null)
            {
                CurrentModel = _builtInModel;
                _currentDisplayName = BuiltInDisplayName;
                Debug.LogWarning(logPrefix + " builtIn reason=" + _lastError);
                return;
            }

            EnterEmptyState(_lastError);
            Debug.LogWarning(logPrefix + " empty reason=" + _lastError);
        }

        private void FallbackAfterLoadFailure()
        {
            if (_builtInModel != null)
            {
                CurrentModel = _builtInModel;
                _currentDisplayName = BuiltInDisplayName;
                return;
            }

            EnterEmptyState(_lastError);
        }

        private void EnterEmptyState(string reason)
        {
            var old = _loaded;
            _loaded = null;
            UnbindComponents();
            DestroyRuntime(old);
            CurrentModel = null;
            _currentId = string.Empty;
            _currentDisplayName = EmptyDisplayName;
            _lastError = reason ?? string.Empty;
            LastBindOk = false;
            Debug.Log("CI_M3HOST_EMPTY reason=" + _lastError);
            NotifyModelChanged();
        }

        private void UnbindComponents()
        {
            var bridge = GetComponent<ParamBridge>();
            if (bridge != null) bridge.BindModel(null);
            var mouth = GetComponent<MouthSync>();
            if (mouth != null) mouth.BindModel(null);
            var gaze = GetComponent<PetGaze>();
            if (gaze != null) gaze.BindModel(null);
            var expressions = GetComponent<PetExpressions>();
            if (expressions != null) expressions.BindModel(null);
            var motion = GetComponent<PetIdleMotion>();
            if (motion != null) motion.BindModel(null);
            var idlePreview = GetComponent<DeskPet.Dev.ModelIdlePreview>();
            if (idlePreview != null) idlePreview.BindModel(null);
            var poke = GetComponent<PetPokeFx>();
            if (poke != null) poke.BindModel(null);
            var sleep = GetComponent<PetSleep>();
            if (sleep != null) sleep.BindModel(null);
            var shadow = GetComponent<PetShadow>();
            if (shadow != null) shadow.BindModel(null);
            var interact = GetComponent<PetInteract>();
            if (interact != null) interact.BindModel(null);
            var finalApply = GetComponent<PetFinalApply>();
            if (finalApply != null) finalApply.BindModel(null);
            var modelZoom = GetComponent<PetModelZoom>();
            if (modelZoom != null) modelZoom.BindModel(null);
        }

        private void NotifyModelChanged()
        {
            InteractionProfileStore.SetActiveModelId(_currentId);
            var handler = ModelChanged;
            if (handler != null) handler();
        }

        private static bool Enabled<T>(GameObject root) where T : Behaviour
        {
            var component = root.GetComponentInChildren<T>(true);
            return component != null && component.enabled;
        }
    }
}
