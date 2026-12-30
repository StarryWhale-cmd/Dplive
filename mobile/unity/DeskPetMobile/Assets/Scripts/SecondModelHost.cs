using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using DeskPet.Import;
using Live2D.Cubism.Core;
using Live2D.Cubism.Framework;
using Live2D.Cubism.Framework.Expression;
using Live2D.Cubism.Framework.Physics;
using Live2D.Cubism.Rendering;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace DeskPet
{
    /// <summary>
    /// 第二模型（B）独立宿主：懒加载/切换/释放 + 完整活模型（口型/眨眼/呼吸/表情/动作/视线/物理），
    /// 不接 poke/rua/待机池/预设池；加载切换去重；换模型先释放旧再载新避免双份并存。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SecondModelHost : MonoBehaviour
    {
        public const int DualTextureCap = MultiBudget.DualModelHighCap;

        private sealed class LoadedState
        {
            public RuntimeLoadedModel Runtime;
            public GameObject HostRoot;
            public ParamBridge Bridge;
            public MouthSync Mouth;
            public PetExpressions Expressions;
            public CubismModel Model;
            public string Id;
            public string DisplayName;
            public int TextureBudget;
            public long LoadMs;
            public bool HasPhysics;
            public bool HasBlink;
            public CubismEyeBlinkController EyeBlink;
            public RuntimeMotionBinding MotionBinding;
            public RuntimeMotionSampler Sampler;
            public List<string> MotionNames = new List<string>();
        }

        private LoadedState _loaded;
        private bool _loading;
        private string _loadingId = string.Empty;
        private string _lastError = string.Empty;
        private int _bindCount;
        private bool _physicsEnabled = true;
        private Vector2 _gazeTarget;
        private Vector2 _gazeCurrent;
        private Vector2 _gazeHeadCurrent;
        private bool _gazeForced;
        private bool _gazeWriting;
        public const float GazeEyeK = 6f;
        public const float GazeHeadK = 2.6f;
        private float _breathPhase;
        private CubismParameter _breath;
        private CubismParameter _eyeX;
        private CubismParameter _eyeY;
        private CubismParameter _eyeL;
        private CubismParameter _eyeR;
        private CubismParameter _angleX;
        private CubismParameter _angleY;
        private CubismParameter _angleZ;
        private CubismParameter _bodyX;
        private CubismParameter _bodyY;
        private CubismParameter _rawAngleX;
        private CubismParameter _rawAngleY;
        private CubismParameter _rawAngleZ;
        private CubismParameter _rawPositionX;
        private CubismParameter _rawPositionZ;
        private bool _rawResolved;
        private float _motionHoldUntil;
        private float _flashUntil;
        private string _flashName = string.Empty;
        private bool _presetActive;
        private float _presetUntil;
        private bool _presetMotionStarted;
        private readonly List<KeyValuePair<CubismParameter, float>> _presetBaseline =
            new List<KeyValuePair<CubismParameter, float>>();
        private string _syncedWatermarkName = string.Empty;
        private string _watermarkStatus = string.Empty;
        private static string _modelsRootForTest = string.Empty;

        public static void SetModelsRootForTest(string modelsRoot)
        {
            _modelsRootForTest = modelsRoot ?? string.Empty;
        }

        private static string ResolveModelsRoot()
        {
            return string.IsNullOrEmpty(_modelsRootForTest)
                ? Path.Combine(Application.persistentDataPath, "models")
                : _modelsRootForTest;
        }

        public bool IsLoaded { get { return _loaded != null && _loaded.Model != null; } }
        public bool IsLoading { get { return _loading; } }
        public string CurrentId { get { return _loaded != null ? _loaded.Id : string.Empty; } }
        public string CurrentDisplayName { get { return _loaded != null ? _loaded.DisplayName : string.Empty; } }
        public string LastError { get { return _lastError; } }
        public int TextureBudget { get { return _loaded != null ? _loaded.TextureBudget : 0; } }
        public long LastLoadMs { get { return _loaded != null ? _loaded.LoadMs : 0L; } }
        public int BindCount { get { return _bindCount; } }
        public bool PhysicsEnabled { get { return _physicsEnabled; } }
        public bool HasPhysicsController { get { return _loaded != null && _loaded.HasPhysics; } }
        public bool HasBlinkController { get { return _loaded != null && _loaded.HasBlink; } }
        public bool HasMotion { get { return _loaded != null && _loaded.Sampler != null; } }
        public IReadOnlyList<string> MotionNames
        {
            get
            {
                return _loaded != null ? (IReadOnlyList<string>)_loaded.MotionNames : new string[0];
            }
        }

        public Vector2 GazeTarget { get { return _gazeTarget; } }
        public Transform ModelRoot { get { return _loaded != null && _loaded.Runtime != null && _loaded.Runtime.Root != null ? _loaded.Runtime.Root.transform : null; } }
        public CubismModel Model { get { return _loaded != null ? _loaded.Model : null; } }
        public ParamBridge Bridge { get { return _loaded != null ? _loaded.Bridge : null; } }
        public MouthSync Mouth { get { return _loaded != null ? _loaded.Mouth : null; } }
        public PetExpressions Expressions { get { return _loaded != null ? _loaded.Expressions : null; } }
        public int ExpressionCount { get { return _loaded != null && _loaded.Expressions != null ? _loaded.Expressions.Count : 0; } }
        public string SyncedWatermarkNameForTest { get { return _syncedWatermarkName; } }
        public string WatermarkStatusForTest { get { return _watermarkStatus; } }

        public IReadOnlyList<string> ExpressionNames
        {
            get
            {
                return _loaded != null && _loaded.Expressions != null
                    ? _loaded.Expressions.Names
                    : (IReadOnlyList<string>)new string[0];
            }
        }

        /// <summary>双模型贴图预算：跟随 MultiBudget（低 1024 / 中 2048 / 高封顶 2048；8GB 锁低档），B 自身硬上限 2048。</summary>
        public static int EffectiveTextureBudget(int quality, int systemMemoryMb)
        {
            if (MultiBudget.Active)
            {
                return Mathf.Clamp(MultiBudget.Budget, MultiBudget.LowBudget, DualTextureCap);
            }

            var budget = RuntimeModelLoader.BudgetFor(Mathf.Clamp(quality, 0, 2), systemMemoryMb);
            return Mathf.Clamp(budget, MultiBudget.LowBudget, DualTextureCap);
        }

        public string[] AllModelIds()
        {
            var ids = new List<string>();
            var library = new ModelLibrary(ResolveModelsRoot());
            for (var i = 0; i < library.Entries.Count; i++)
            {
                var entry = library.Entries[i];
                if (entry == null || !entry.IsValid || entry.IsBuiltIn) continue;
                ids.Add(entry.Id);
            }

            return ids.ToArray();
        }

        public string[] ValidModelIds(string excludeId)
        {
            var ids = AllModelIds();
            if (string.IsNullOrEmpty(excludeId)) return ids;
            var list = new List<string>(ids.Length);
            for (var i = 0; i < ids.Length; i++)
            {
                if (ids[i] != excludeId) list.Add(ids[i]);
            }

            return list.ToArray();
        }

        public string PickModelId(string excludeId, string afterId)
        {
            var ids = ValidModelIds(excludeId);
            if (ids.Length == 0) return string.Empty;
            if (string.IsNullOrEmpty(afterId)) return ids[0];
            var index = Array.IndexOf(ids, afterId);
            return ids[(index + 1 + ids.Length) % ids.Length];
        }

        public bool Load(string modelId, out string error)
        {
            return LoadOrSwitch(modelId, false, out error);
        }

        public bool SwitchTo(string modelId, out string error)
        {
            return LoadOrSwitch(modelId, true, out error);
        }

        /// <summary>同一模型按当前贴图预算强制重新加载（切换画质时用）。</summary>
        public bool Reload(string modelId, out string error)
        {
            return LoadOrSwitch(modelId, true, out error, true);
        }

        public bool TryLoadFirstAvailable(string excludeId, out string error)
        {
            var ids = ValidModelIds(excludeId);
            if (ids.Length == 0)
            {
                error = "无可用第二模型（需至少导入 2 个外部模型）";
                _lastError = error;
                Debug.LogWarning("CI_D2_B_FAIL reason=" + error);
                return false;
            }

            return LoadOrSwitch(ids[0], true, out error);
        }

        private bool LoadOrSwitch(string modelId, bool isSwitch, out string error, bool forceReload = false)
        {
            error = string.Empty;
            if (_loading)
            {
                error = "加载/切换进行中";
                Debug.Log("CI_D2_B_SKIP reason=busy id=" + modelId + " loadingId=" + _loadingId);
                return false;
            }

            if (string.IsNullOrEmpty(modelId))
            {
                error = "modelId 为空";
                _lastError = error;
                Debug.LogWarning("CI_D2_B_FAIL reason=" + error);
                return false;
            }

            if (!forceReload && _loaded != null && _loaded.Id == modelId)
            {
                Debug.Log("CI_D2_B_SKIP reason=alreadyLoaded id=" + modelId);
                return true;
            }

            var oldId = _loaded != null ? _loaded.Id : string.Empty;
            if (_loaded != null)
            {
                // 切 B 先释放旧模型，避免旧+新同时占用内存
                var old = _loaded;
                _loaded = null;
                EndPresetInternal("switch", false);
                DestroyState(old);
                ResetFrameState(null);
                Debug.Log("CI_D2_B_SWITCH_RELEASE old=" + oldId + " new=" + modelId);
            }

            _syncedWatermarkName = string.Empty;
            _watermarkStatus = string.Empty;
            LoadedState candidate;
            if (!LoadCandidate(modelId, out candidate, out error))
            {
                _lastError = error;
                return false;
            }

            _loaded = candidate;
            _bindCount++;
            _lastError = string.Empty;
            ResetFrameState(candidate);
            _motionHoldUntil = 0f;
            _flashUntil = 0f;
            var action = forceReload ? "reloaded" : (isSwitch && !string.IsNullOrEmpty(oldId) ? "switched" : "loaded");
            Debug.Log("CI_D2_B_" + action.ToUpperInvariant()
                + " id=" + candidate.Id
                + " display=" + candidate.DisplayName
                + " ms=" + candidate.LoadMs
                + " budget=" + candidate.TextureBudget
                + " physics=" + candidate.HasPhysics + ":" + _physicsEnabled
                + " blink=" + candidate.HasBlink
                + " expr=" + candidate.Expressions.Count
                + " motion=" + candidate.Sampler != null + ":" + candidate.MotionNames.Count
                + " bind=" + _bindCount
                + " old=" + (oldId.Length > 0 ? oldId : "none"));
            return true;
        }

        private bool LoadCandidate(string modelId, out LoadedState candidate, out string error)
        {
            candidate = null;
            error = string.Empty;
            _loading = true;
            _loadingId = modelId;
            GameObject hostGo = null;
            RuntimeLoadedModel runtime = null;
            try
            {
                var library = new ModelLibrary(ResolveModelsRoot());
                var entry = library.Get(modelId);
                if (entry == null || entry.IsBuiltIn)
                {
                    error = "第二模型不存在：" + modelId;
                    Debug.LogWarning("CI_D2_B_FAIL reason=" + error);
                    return false;
                }

                if (!entry.IsValid || entry.Meta == null)
                {
                    error = "第二模型无效：" + modelId + " " + entry.InvalidReason;
                    Debug.LogWarning("CI_D2_B_FAIL reason=" + error);
                    return false;
                }

                var model3 = Path.Combine(entry.Directory, entry.Meta.model3.Replace('/', Path.DirectorySeparatorChar));
                var settings = SettingsStore.Current;
                var quality = settings != null ? settings.quality : 1;
                var memoryMb = SystemInfo.systemMemorySize;
                var budget = MultiBudget.Active
                    ? Mathf.Clamp(MultiBudget.Budget, 1024, DualTextureCap)
                    : EffectiveTextureBudget(quality, memoryMb);
                var sw = Stopwatch.StartNew();

                hostGo = new GameObject("SecondModelHost_" + modelId);
                hostGo.transform.SetParent(transform, false);
                var bridge = hostGo.AddComponent<ParamBridge>();

                runtime = RuntimeModelLoader.Load(entry.Directory, model3, hostGo.transform, null, budget);
                var model = runtime.Model;
                if (model == null)
                {
                    throw new InvalidOperationException("RuntimeModelLoader 未返回 CubismModel");
                }

                bridge.BindModel(model);
                var mouth = hostGo.AddComponent<MouthSync>();
                mouth.BindModel(model);
                var expressions = hostGo.AddComponent<PetExpressions>();
                expressions.BindModel(model);
                var hasBlink = ConfigureBlink(model, settings);
                var eyeBlink = model.GetComponent<CubismEyeBlinkController>();

                var updater = model.gameObject.AddComponent<SecondModelUpdater>();
                updater.Target = this;
                var input = model.gameObject.AddComponent<SecondModelPhysicsUpdater>();
                input.Target = this;
                var updateController = model.GetComponent<CubismUpdateController>();
                if (updateController != null) updateController.Refresh();

                var physics = model.GetComponent<CubismPhysicsController>();
                if (physics != null) physics.enabled = _physicsEnabled;

                var binding = model.GetComponent<RuntimeMotionBinding>();
                var sampler = binding != null ? binding.Sampler : null;
                if (sampler != null)
                {
                    sampler.PlayIdle();
                }

                ModelHost.SetRendererVisible(model, true);
                sw.Stop();

                var state = new LoadedState
                {
                    Runtime = runtime,
                    HostRoot = hostGo,
                    Bridge = bridge,
                    Mouth = mouth,
                    Expressions = expressions,
                    Model = model,
                    Id = entry.Id,
                    DisplayName = string.IsNullOrEmpty(entry.DisplayName) ? entry.Id : entry.DisplayName,
                    TextureBudget = budget,
                    LoadMs = sw.ElapsedMilliseconds,
                    HasPhysics = physics != null,
                    HasBlink = hasBlink,
                    EyeBlink = eyeBlink,
                    MotionBinding = binding,
                    Sampler = sampler
                };
                if (binding != null && binding.Data != null)
                {
                    for (var i = 0; i < binding.Data.Count; i++)
                    {
                        var n = binding.Data.NameAt(i);
                        if (!string.IsNullOrEmpty(n)) state.MotionNames.Add(n);
                    }
                }

                runtime = null;
                hostGo = null;
                candidate = state;
                return true;
            }
            catch (Exception e)
            {
                error = e.GetType().Name + ": " + e.Message;
                Debug.LogError("CI_D2_B_FAIL id=" + modelId + " reason=" + error);
                if (runtime != null) DestroyRuntime(runtime);
                if (hostGo != null) DestroyObject(hostGo);
                return false;
            }
            finally
            {
                _loading = false;
                _loadingId = string.Empty;
            }
        }

        private static bool ConfigureBlink(CubismModel model, PetSettings settings)
        {
            if (model == null) return false;
            var controller = model.GetComponent<CubismEyeBlinkController>();
            if (controller == null) return false;
            controller.BlendMode = CubismParameterBlendMode.Override;
            var input = model.GetComponent<CubismAutoEyeBlinkInput>();
            if (input == null) input = model.gameObject.AddComponent<CubismAutoEyeBlinkInput>();
            input.Mean = 2.5f;
            input.MaximumDeviation = 1.25f;
            input.enabled = settings == null || settings.blinkEnabled;
            return true;
        }

        private void ResetFrameState(LoadedState state)
        {
            _gazeTarget = Vector2.zero;
            _gazeCurrent = Vector2.zero;
            _gazeHeadCurrent = Vector2.zero;
            _gazeForced = false;
            _gazeWriting = false;
            _breathPhase = 0f;
            _rawResolved = false;
            _motionHoldUntil = 0f;
            _flashUntil = 0f;
            _flashName = string.Empty;
            _presetActive = false;
            _presetUntil = 0f;
            _presetMotionStarted = false;
            _presetBaseline.Clear();
            _rawAngleX = _rawAngleY = _rawAngleZ = _rawPositionX = _rawPositionZ = null;
            _breath = _eyeX = _eyeY = _angleX = _angleY = _angleZ = _bodyX = _bodyY = null;
            _eyeL = _eyeR = null;
            if (state == null || state.Model == null || state.Bridge == null) return;
            var parameters = state.Model.Parameters;
            if (parameters != null)
            {
                _breath = parameters.FindById("ParamBreath");
                _eyeX = parameters.FindById("ParamEyeBallX");
                _eyeY = parameters.FindById("ParamEyeBallY");
                _eyeL = parameters.FindById("ParamEyeLOpen");
                _eyeR = parameters.FindById("ParamEyeROpen");
                _angleX = parameters.FindById("ParamAngleX");
                _angleY = parameters.FindById("ParamAngleY");
                _angleZ = parameters.FindById("ParamAngleZ");
                _bodyX = parameters.FindById("ParamBodyAngleX");
                _bodyY = parameters.FindById("ParamBodyAngleY");
            }
        }

        public void Speak(string text, float seconds)
        {
            if (_loaded == null || _loaded.Mouth == null) return;
            var actual = _loaded.Mouth.Speak(text, seconds);
            Debug.Log("CI_D2_B_SPEAK id=" + _loaded.Id + " seconds=" + actual.ToString("F2")
                + " rate=" + _loaded.Mouth.Rate.ToString("F1"));
        }

        public void StopSpeech()
        {
            if (_loaded == null || _loaded.Mouth == null) return;
            _loaded.Mouth.Stop();
            Debug.Log("CI_D2_B_STOP_SPEECH id=" + _loaded.Id);
        }

        /// <summary>语境视线：目标为归一化注视向量（x 正=右、y 正=上）；零向量=看正前。持续写入直到 ClearGaze。</summary>
        public void SetGaze(Vector2 target)
        {
            _gazeTarget = new Vector2(Mathf.Clamp(target.x, -1f, 1f), Mathf.Clamp(target.y, -1f, 1f));
            _gazeForced = true;
            Debug.Log("CI_D2_B_GAZE id=" + CurrentId
                + " x=" + _gazeTarget.x.ToString("F2") + " y=" + _gazeTarget.y.ToString("F2"));
        }

        /// <summary>释放强制视线：平滑回正后交给待机动作/物理控制。</summary>
        public void ClearGaze()
        {
            _gazeForced = false;
            _gazeTarget = Vector2.zero;
        }

        public void SetGazeImmediateForTest(Vector2 target)
        {
            _gazeTarget = new Vector2(Mathf.Clamp(target.x, -1f, 1f), Mathf.Clamp(target.y, -1f, 1f));
            _gazeCurrent = _gazeTarget;
            _gazeHeadCurrent = _gazeTarget;
            _gazeForced = true;
            _gazeWriting = true;
        }

        public Vector2 GazeCurrentForTest { get { return _gazeCurrent; } }
        public Vector2 GazeHeadCurrentForTest { get { return _gazeHeadCurrent; } }
        public bool GazeWritingForTest { get { return _gazeWriting; } }

        /// <summary>B 语境视线平滑：眼珠快、头/身慢；强制时持续跟目标，释放/回正时平滑归零后停止写。</summary>
        public static void StepGazeFrame(ref Vector2 eyeCurrent, ref Vector2 headCurrent, Vector2 target,
            bool forced, ref bool writing, float dt)
        {
            var step = Mathf.Max(0f, dt);
            if (forced)
            {
                writing = true;
                eyeCurrent = Vector2.Lerp(eyeCurrent, target, 1f - Mathf.Exp(-GazeEyeK * step));
                headCurrent = Vector2.Lerp(headCurrent, target, 1f - Mathf.Exp(-GazeHeadK * step));
                return;
            }
            if (!writing) return;
            eyeCurrent = Vector2.Lerp(eyeCurrent, Vector2.zero, 1f - Mathf.Exp(-GazeEyeK * step));
            headCurrent = Vector2.Lerp(headCurrent, Vector2.zero, 1f - Mathf.Exp(-GazeHeadK * step));
            if (eyeCurrent.sqrMagnitude < 0.0004f && headCurrent.sqrMagnitude < 0.0004f)
            {
                eyeCurrent = Vector2.zero;
                headCurrent = Vector2.zero;
                writing = false;
            }
        }

        private static bool LoadedHasExpression(PetExpressions expressions, string name)
        {
            if (expressions == null || string.IsNullOrEmpty(name)) return false;
            var names = expressions.Names;
            if (names == null) return false;
            for (var i = 0; i < names.Count; i++)
            {
                if (names[i] == name) return true;
            }

            return false;
        }

        private bool IsLoadedWatermarkExpression(string name)
        {
            if (_loaded == null || _loaded.Expressions == null) return false;
            if (!LoadedHasExpression(_loaded.Expressions, name)) return false;
            return AiLabelVocab.IsWatermark(_loaded.Id ?? string.Empty,
                AiLabelKind.Expression, name);
        }

        /// <summary>模型列表初始化/重绑/进入多人时，把 A 有效手动层里的水印偏好同步到 B；只 Add/Remove 水印名。</summary>
        public bool SyncWatermarkPreference(PetExpressions aExpressions, string aModelId)
        {
            if (_loaded == null || _loaded.Expressions == null || _loaded.Model == null)
            {
                _watermarkStatus = "skip:b-not-ready";
                return false;
            }

            if (aExpressions == null || aExpressions.Names == null || aExpressions.ManualNames == null)
            {
                _watermarkStatus = "skip:a-not-ready";
                return false;
            }

            var aWatermark = string.Empty;
            var aManual = aExpressions.ManualNames;
            var aNames = aExpressions.Names;
            for (var i = 0; i < aManual.Count; i++)
            {
                var name = aManual[i];
                if (string.IsNullOrEmpty(name)) continue;
                var valid = false;
                for (var j = 0; j < aNames.Count; j++)
                {
                    if (aNames[j] == name)
                    {
                        valid = true;
                        break;
                    }
                }

                if (!valid) continue;
                if (AiLabelVocab.IsWatermark(aModelId ?? string.Empty,
                        AiLabelKind.Expression, name))
                {
                    aWatermark = name;
                    break;
                }
            }

            var bExpressions = _loaded.Expressions;
            var bNames = bExpressions.Names;
            var candidate = string.Empty;
            if (!string.IsNullOrEmpty(aWatermark))
            {
                if (LoadedHasExpression(bExpressions, aWatermark))
                {
                    candidate = aWatermark;
                }
                else if (bNames != null)
                {
                    for (var i = 0; i < bNames.Count; i++)
                    {
                        var name = bNames[i];
                        if (string.IsNullOrEmpty(name)) continue;
                        if (AiLabelVocab.IsWatermark(_loaded.Id ?? string.Empty,
                                AiLabelKind.Expression, name))
                        {
                            candidate = name;
                            break;
                        }
                    }
                }
            }

            var previous = _syncedWatermarkName;
            if (!string.IsNullOrEmpty(aWatermark) && string.IsNullOrEmpty(candidate))
            {
                if (!string.IsNullOrEmpty(previous) && bExpressions.IsManualSelected(previous))
                {
                    bExpressions.RemoveManual(previous);
                }

                _syncedWatermarkName = string.Empty;
                _watermarkStatus = "capability:no-watermark-expression";
                Debug.Log("CI_D2_B_WATERMARK capability=no-watermark-expression a=["
                    + aWatermark + "] b=[" + _loaded.Id + "] (B 无水印表情/参数开关，或水印在贴图内)");
                return false;
            }

            if (!string.IsNullOrEmpty(candidate))
            {
                if (!string.IsNullOrEmpty(previous) && previous != candidate
                    && bExpressions.IsManualSelected(previous))
                {
                    bExpressions.RemoveManual(previous);
                }

                if (!bExpressions.IsManualSelected(candidate))
                {
                    bExpressions.AddManual(candidate);
                }

                _syncedWatermarkName = candidate;
                _watermarkStatus = "synced:" + candidate;
                Debug.Log("CI_D2_B_WATERMARK sync preferred=True a=[" + aWatermark
                    + "] b=[" + candidate + "] manual=["
                    + string.Join("+", bExpressions.ManualNames) + "]");
                return true;
            }

            if (!string.IsNullOrEmpty(previous) && bExpressions.IsManualSelected(previous))
            {
                bExpressions.RemoveManual(previous);
            }

            _syncedWatermarkName = string.Empty;
            _watermarkStatus = "cleared";
            Debug.Log("CI_D2_B_WATERMARK sync preferred=False a=[" + (aWatermark ?? string.Empty)
                + "] b=[" + _loaded.Id + "] manual=["
                + string.Join("+", bExpressions.ManualNames) + "]");
            return false;
        }

        private void RestoreWatermarkBaseline(PetExpressions expressions)
        {
            if (expressions == null) return;
            if (!string.IsNullOrEmpty(_syncedWatermarkName)
                && LoadedHasExpression(expressions, _syncedWatermarkName))
            {
                if (expressions.ManualNames.Count == 1
                    && expressions.IsManualSelected(_syncedWatermarkName))
                {
                    return;
                }

                expressions.SetManualExpressions(new[] { _syncedWatermarkName }, false);
                return;
            }

            expressions.ClearManualExpressions();
        }

        public bool SetExpression(string name)
        {
            if (_loaded == null || _loaded.Expressions == null) return false;
            _flashUntil = 0f;
            _flashName = string.Empty;
            if (string.IsNullOrEmpty(name))
            {
                RestoreWatermarkBaseline(_loaded.Expressions);
                Debug.Log("CI_D2_B_EXPR id=" + _loaded.Id + " name=none");
                return true;
            }

            var names = _loaded.Expressions.Names;
            var found = false;
            for (var i = 0; i < names.Count; i++)
            {
                if (names[i] == name)
                {
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                Debug.Log("CI_D2_B_EXPR id=" + _loaded.Id + " name=" + name + " ok=False reason=missing");
                return false;
            }

            var manual = new List<string>();
            if (!string.IsNullOrEmpty(_syncedWatermarkName) && _syncedWatermarkName != name
                && LoadedHasExpression(_loaded.Expressions, _syncedWatermarkName))
            {
                manual.Add(_syncedWatermarkName);
            }

            manual.Add(name);
            _loaded.Expressions.SetManualExpressions(manual, false);
            Debug.Log("CI_D2_B_EXPR id=" + _loaded.Id + " name=" + name + " ok=True count=" + names.Count
                + " manual=[" + string.Join("+", manual) + "]");
            return true;
        }

        /// <summary>表情临时触发（不写手动设置），seconds 后自动清除。</summary>
        public bool FlashExpression(string name, float seconds)
        {
            if (IsLoadedWatermarkExpression(name))
            {
                Debug.Log("CI_D2_B_FLASH_IGNORED watermark name=[" + name + "]");
                return false;
            }

            if (!SetExpression(name)) return false;
            _flashName = name ?? string.Empty;
            if (seconds > 0f)
            {
                _flashUntil = Time.unscaledTime + Mathf.Max(0.2f, seconds);
            }

            return true;
        }

        public void ClearExpression()
        {
            _flashUntil = 0f;
            _flashName = string.Empty;
            if (_loaded != null && _loaded.Expressions != null)
            {
                RestoreWatermarkBaseline(_loaded.Expressions);
            }
        }

        public bool HasMotionName(string name)
        {
            if (_loaded == null || string.IsNullOrEmpty(name)) return false;
            for (var i = 0; i < _loaded.MotionNames.Count; i++)
            {
                if (_loaded.MotionNames[i] == name) return true;
            }

            return false;
        }

        public bool PlayMotion(string name, float holdSeconds)
        {
            if (_loaded == null || _loaded.Sampler == null || string.IsNullOrEmpty(name)) return false;
            var ok = _loaded.Sampler.PlayAction(name, false);
            if (!ok)
            {
                Debug.Log("CI_D2_B_MOTION name=" + name + " ok=False");
                return false;
            }

            _motionHoldUntil = holdSeconds > 0f ? Time.unscaledTime + holdSeconds : 0f;
            Debug.Log("CI_D2_B_MOTION name=" + name + " ok=True hold=" + holdSeconds.ToString("F2"));
            return true;
        }

        /// <summary>执行 B 的预设（由剧场动作 token 触发，仅本次播放，不写手动设置/待机池）。</summary>
        public bool ApplyPreset(CustomPreset preset)
        {
            if (_loaded == null || preset == null) return false;
            EndPresetInternal("replace", false);
            var duration = preset.duration > 0f ? preset.duration : CustomPresetCatalog.IdleManualDuration;
            var expressions = new List<string>();
            if (preset.expressionNames != null && _loaded.Expressions != null)
            {
                var valid = _loaded.Expressions.Names;
                for (var i = 0; i < preset.expressionNames.Count; i++)
                {
                    var n = preset.expressionNames[i];
                    if (string.IsNullOrEmpty(n)) continue;
                    var exists = false;
                    for (var j = 0; j < valid.Count; j++)
                    {
                        if (valid[j] == n)
                        {
                            exists = true;
                            break;
                        }
                    }

                    if (!exists) continue;
                    if (IsLoadedWatermarkExpression(n))
                    {
                        Debug.Log("CI_MULTI_B_PRESET_WATERMARK_IGNORED name=[" + n + "]");
                        continue;
                    }

                    if (!expressions.Contains(n)) expressions.Add(n);
                }

                var combined = new List<string>();
                if (!string.IsNullOrEmpty(_syncedWatermarkName)
                    && LoadedHasExpression(_loaded.Expressions, _syncedWatermarkName))
                {
                    combined.Add(_syncedWatermarkName);
                }

                for (var i = 0; i < expressions.Count; i++)
                {
                    if (!combined.Contains(expressions[i])) combined.Add(expressions[i]);
                }

                if (combined.Count > 0)
                {
                    _loaded.Expressions.SetManualExpressions(combined, false);
                }
            }

            if (preset.@params != null && _loaded.Bridge != null)
            {
                for (var i = 0; i < preset.@params.Count; i++)
                {
                    var p = preset.@params[i];
                    if (p == null || string.IsNullOrEmpty(p.id)) continue;
                    var param = _loaded.Bridge.Find(p.id);
                    if (param == null) continue;
                    _presetBaseline.Add(new KeyValuePair<CubismParameter, float>(param, param.Value));
                    _loaded.Bridge.SetRaw(param, p.value);
                }
            }

            _presetMotionStarted = false;
            if (!string.IsNullOrEmpty(preset.motionName) && HasMotionName(preset.motionName))
            {
                _presetMotionStarted = PlayMotion(preset.motionName, duration + 0.1f);
            }

            _presetActive = true;
            _presetUntil = Time.unscaledTime + duration;
            Debug.Log("CI_MULTI_B_PRESET apply name=" + (preset.name ?? string.Empty)
                + " duration=" + duration.ToString("F2") + " expr=" + expressions.Count
                + " params=" + _presetBaseline.Count + " motion=" + _presetMotionStarted);
            return true;
        }

        public void EndPresetImmediate(string reason)
        {
            EndPresetInternal(reason, true);
        }

        private void EndPresetInternal(string reason, bool log)
        {
            if (!_presetActive)
            {
                _presetBaseline.Clear();
                return;
            }

            _presetActive = false;
            _presetUntil = 0f;
            var state = _loaded;
            if (state != null && state.Bridge != null)
            {
                for (var i = 0; i < _presetBaseline.Count; i++)
                {
                    var entry = _presetBaseline[i];
                    if (entry.Key != null) state.Bridge.SetRaw(entry.Key, entry.Value);
                }
            }

            _presetBaseline.Clear();
            if (state != null && state.Expressions != null && _flashUntil <= 0f)
            {
                RestoreWatermarkBaseline(state.Expressions);
            }

            if (_presetMotionStarted && state != null && state.Sampler != null)
            {
                state.Sampler.PlayIdle();
            }

            _presetMotionStarted = false;
            if (log) Debug.Log("CI_MULTI_B_PRESET end reason=" + reason);
        }

        public bool SetPhysics(bool on)
        {
            _physicsEnabled = on;
            var modified = false;
            if (_loaded != null && _loaded.Model != null)
            {
                var physics = _loaded.Model.GetComponent<CubismPhysicsController>();
                if (physics != null)
                {
                    physics.enabled = on;
                    modified = true;
                }
            }

            Debug.Log("CI_D2_B_PHYSICS on=" + on + " controller=" + modified + " id=" + CurrentId);
            return modified;
        }

        public bool TryGetParam(string id, out float value)
        {
            value = 0f;
            if (_loaded == null || _loaded.Bridge == null) return false;
            return _loaded.Bridge.TryGet(id, out value);
        }

        public float ReadParam(string id)
        {
            float value;
            return TryGetParam(id, out value) ? value : float.NaN;
        }

        public void Release(string reason)
        {
            if (_loading)
            {
                Debug.Log("CI_D2_B_RELEASE_SKIP reason=busy");
                return;
            }

            var old = _loaded;
            if (old == null)
            {
                Debug.Log("CI_D2_B_RELEASED reason=" + reason + " wasLoaded=False");
                return;
            }

            _loaded = null;
            EndPresetInternal("release", false);
            _flashUntil = 0f;
            DestroyState(old);
            ResetFrameState(null);
            _syncedWatermarkName = string.Empty;
            _watermarkStatus = string.Empty;
            Debug.Log("CI_D2_B_RELEASED reason=" + reason + " id=" + old.Id);
        }

        private void DestroyState(LoadedState state)
        {
            if (state == null) return;
            if (state.Expressions != null)
            {
                state.Expressions.ClearManualExpressions();
            }

            DestroyRuntime(state.Runtime);
            state.Runtime = null;
            if (state.Model != null)
            {
                var expressionController = state.Model.GetComponent<CubismExpressionController>();
                if (expressionController != null) expressionController.ExpressionsList = null;
            }

            if (state.HostRoot != null)
            {
                DestroyObject(state.HostRoot);
                state.HostRoot = null;
            }
        }

        private static void DestroyRuntime(RuntimeLoadedModel loaded)
        {
            if (loaded == null) return;
            if (loaded.Model != null)
            {
                var expressionController = loaded.Model.GetComponent<CubismExpressionController>();
                if (expressionController != null) expressionController.ExpressionsList = null;
                var motionBinding = loaded.Model.GetComponent<RuntimeMotionBinding>();
                if (motionBinding != null) motionBinding.Dispose();
            }

            if (loaded.ExpressionList != null)
            {
                DestroyObject(loaded.ExpressionList);
                loaded.ExpressionList = null;
            }

            for (var i = 0; i < loaded.ExpressionData.Count; i++)
            {
                if (loaded.ExpressionData[i] != null) DestroyObject(loaded.ExpressionData[i]);
            }

            loaded.ExpressionData.Clear();
            loaded.MotionData = null;
            if (loaded.MaskTexture != null)
            {
                var mask = loaded.MaskTexture;
                loaded.MaskTexture = null;
                var single = (Texture)mask as RenderTexture;
                if (single != null) DestroyObject(single);
                var array = mask.RenderTextures;
                if (array != null)
                {
                    for (var i = 0; i < array.Length; i++)
                    {
                        if (array[i] != null) DestroyObject(array[i]);
                    }
                }

                DestroyObject(mask);
            }

            if (loaded.Root != null) DestroyObject(loaded.Root);
            for (var i = 0; i < loaded.Textures.Count; i++)
            {
                if (loaded.Textures[i] != null) DestroyObject(loaded.Textures[i]);
            }

            loaded.Textures.Clear();
        }

        private static void DestroyObject(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
            else UnityEngine.Object.DestroyImmediate(obj);
        }

        // ------------------------------------------------------------ B 独立更新（物理前回灌 + 物理后最终写入）

        internal void FeedPhysicsInputs()
        {
            var state = _loaded;
            if (state == null || state.Bridge == null) return;
            if (!_rawResolved)
            {
                _rawResolved = true;
                _rawAngleX = state.Bridge.Find("AngleX");
                _rawAngleY = state.Bridge.Find("AngleY");
                _rawAngleZ = state.Bridge.Find("AngleZ");
                _rawPositionX = state.Bridge.Find("PositionX");
                _rawPositionZ = state.Bridge.Find("PositionZ");
            }

            CopyAngle(state.Bridge, "ParamAngleX", _rawAngleX);
            CopyAngle(state.Bridge, "ParamAngleY", _rawAngleY);
            CopyAngle(state.Bridge, "ParamAngleZ", _rawAngleZ);
            CopyAngle(state.Bridge, "ParamBodyAngleX", _rawPositionX);
            CopyAngle(state.Bridge, "ParamBodyAngleZ", _rawPositionZ);
        }

        private static void CopyAngle(ParamBridge bridge, string sourceId, CubismParameter target)
        {
            if (bridge == null || target == null) return;
            var source = bridge.Find(sourceId);
            if (source == null) return;
            var value = source.Value;
            if (float.IsNaN(value) || float.IsInfinity(value)) value = target.DefaultValue;
            bridge.SetRaw(target, value);
        }

        public void ExpireFlashForTest()
        {
            ExpireFlashExpression();
        }

        private void ExpireFlashExpression()
        {
            _flashUntil = 0f;
            var flashName = _flashName;
            _flashName = string.Empty;
            var state = _loaded;
            if (state == null || state.Expressions == null || _presetActive) return;
            if (!string.IsNullOrEmpty(flashName) && state.Expressions.IsManualSelected(flashName))
            {
                state.Expressions.RemoveManual(flashName);
            }
            else
            {
                RestoreWatermarkBaseline(state.Expressions);
            }
        }

        internal void DriveLateFrame()
        {
            var state = _loaded;
            if (state == null || state.Model == null || state.Bridge == null) return;
            var bridge = state.Bridge;
            var now = Time.unscaledTime;

            if (state.Sampler != null)
            {
                if (_motionHoldUntil > 0f && now >= _motionHoldUntil)
                {
                    _motionHoldUntil = 0f;
                    state.Sampler.PlayIdle();
                }

                state.Sampler.ApplyFrame(bridge, Time.deltaTime);
            }

            if (_presetActive && now >= _presetUntil)
            {
                EndPresetInternal("timeout", true);
            }

            if (_flashUntil > 0f && now >= _flashUntil)
            {
                ExpireFlashExpression();
            }

            if (state.Expressions != null) state.Expressions.ApplyExpressionFrame();
            // B 表情眼睛目标 × 眨眼（CubismEyeBlinkController 在 400，表情在最终层覆盖；此处按目标乘回眨眼）。
            if (state.Expressions != null && state.EyeBlink != null)
            {
                var opening = Mathf.Clamp01(state.EyeBlink.EyeOpening);
                if (state.Expressions.TryGetActiveExpressionTarget("ParamEyeLOpen", out var eyeL))
                {
                    bridge.SetRaw(_eyeL, eyeL * opening);
                }
                if (state.Expressions.TryGetActiveExpressionTarget("ParamEyeROpen", out var eyeR))
                {
                    bridge.SetRaw(_eyeR, eyeR * opening);
                }
            }
            if (state.Mouth != null)
            {
                var expressionMouth = state.Expressions != null
                    && state.Expressions.TryGetActiveExpressionTarget(MouthSync.MouthParameterId, out _);
                state.Mouth.PreserveSilentMouth = expressionMouth;
                state.Mouth.ApplyFrame();
            }

            var settings = SettingsStore.Current;
            if (_breath != null)
            {
                if (settings == null || settings.breathingEnabled)
                {
                    _breathPhase += Time.deltaTime * 0.35f * Mathf.PI * 2f;
                    var k = (Mathf.Sin(_breathPhase) + 1f) * 0.5f;
                    var rawBreath = Mathf.Lerp(_breath.DefaultValue, _breath.MaximumValue, k);
                    bridge.SetRaw(_breath, PetBreath.ScaleValue(_breath, rawBreath,
                        PetBreath.ScaleOf(settings, state.Id)));
                }
                else
                {
                    bridge.SetRaw(_breath, _breath.DefaultValue);
                }
            }

            StepGazeFrame(ref _gazeCurrent, ref _gazeHeadCurrent, _gazeTarget, _gazeForced,
                ref _gazeWriting, Time.deltaTime);
            ApplyBGazeFinal(bridge);
        }

        /// <summary>B 语境视线最终写入点（顺序 1001，晚于物理 800）：只写头/眼珠/身体朝向，回正后停止写不写 0。</summary>
        private void ApplyBGazeFinal(ParamBridge bridge)
        {
            if (!_gazeWriting || bridge == null) return;
            var eye = _gazeCurrent.x;
            var head = _gazeHeadCurrent.x;
            bridge.SetRaw(_eyeX, eye);
            bridge.SetRaw(_angleX, head * 30f);
            bridge.SetRaw(_angleZ, head * -8f);
            bridge.SetRaw(_bodyX, head * 13f);
        }
    }

    [DisallowMultipleComponent]
    public sealed class SecondModelUpdater : MonoBehaviour, ICubismUpdatable
    {
        public SecondModelHost Target;

        public int ExecutionOrder { get { return 1001; } }
        public bool NeedsUpdateOnEditing { get { return false; } }
        public bool HasUpdateController { get; set; }

        public void OnLateUpdate()
        {
            if (Target != null) Target.DriveLateFrame();
        }
    }

    [DisallowMultipleComponent]
    public sealed class SecondModelPhysicsUpdater : MonoBehaviour, ICubismUpdatable
    {
        public SecondModelHost Target;

        public int ExecutionOrder { get { return 600; } }
        public bool NeedsUpdateOnEditing { get { return false; } }
        public bool HasUpdateController { get; set; }

        public void OnLateUpdate()
        {
            if (Target != null) Target.FeedPhysicsInputs();
        }
    }
}
