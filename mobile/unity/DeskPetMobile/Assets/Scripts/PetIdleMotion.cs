using DeskPet.Import;
using Live2D.Cubism.Core;
using Live2D.Cubism.Framework;
using Live2D.Cubism.Framework.Motion;
using UnityEngine;

namespace DeskPet
{
    /// <summary>
    /// 播放模型作者的 IDLE 待机动作（motion3 导入的 AnimationClip）。
    /// 桌面版加载后同样跑 model.motion('Idle')：reference/desktop-renderer/app.js:449。
    /// 这条动作会驱动 PositionX / AngleZ / LeanInput 等物理输入，尾巴、头发、裙摆才有摆动；
    /// 只写 ParamBreath 的话物理会很快静止，看起来就是「尾巴被定住」。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("DeskPet/Pet Idle Motion")]
    public sealed class PetIdleMotion : MonoBehaviour
    {
        [SerializeField]
        private AnimationClip _idleClip;

        [Tooltip("全部动作（含 IDLE，索引 0 必须是 IDLE）")]
        [SerializeField]
        private AnimationClip[] _actionClips;

        [SerializeField]
        private string[] _actionNames;

        [SerializeField]
        private CubismMotionController _controller;

        [SerializeField]
        private ParamBridge _bridge;

        private CubismModel _model;
        private PetPresetRunner _presetRunner;
        private float[] _lastPose;
        private bool _holdPose;
        private bool[] _holdSkip;
        private float _autoIdleAt;
        private bool _autoActionActive;
        private bool _presetIdleActionActive;
        private bool _controlActionHeadIdle;
        private RuntimeMotionBinding _runtimeBinding;
        private RuntimeMotionSampler _runtimeSampler;
        private bool _externalBound;
        private ModelHost _host;

        private bool HasRuntimeMotion
        {
            get
            {
                return _runtimeBinding != null && _runtimeBinding.Data != null
                    && _runtimeBinding.Data.HasMotions && _runtimeSampler != null;
            }
        }

        /// <summary>当前播放的动作名（"IDLE" = 待机）。</summary>
        public string CurrentAction { get; private set; } = "IDLE";

        /// <summary>待机动作池/互动触发的自动动作：不是手动动作，头部程序化待机在播放与 hold 期间应继续。</summary>
        public bool IsAutoIdleAction
        {
            get { return _autoActionActive || _presetIdleActionActive; }
        }

        public bool IsPresetIdleAction
        {
            get { return _presetIdleActionActive; }
        }

        /// <summary>仅动作控制按钮选择的非 IDLE 动作允许程序化头部待机；手动预设/自动待机不走此标志。</summary>
        public bool IsControlActionHeadIdle
        {
            get { return _controlActionHeadIdle; }
        }

        public bool IsManualAction
        {
            get
            {
                return !_autoActionActive && !_presetIdleActionActive
                    && ActionCount > 0 && !string.IsNullOrEmpty(CurrentAction)
                    && CurrentAction != ActionNameAt(0);
            }
        }

        public int ActionCount
        {
            get
            {
                if (HasRuntimeMotion)
                {
                    return _runtimeBinding.Data.Count;
                }
                if (_externalBound)
                {
                    return 0;
                }
                return _actionNames != null ? _actionNames.Length : 0;
            }
        }

        public string ActionNameAt(int index)
        {
            if (HasRuntimeMotion)
            {
                return _runtimeBinding.Data.NameAt(index);
            }
            if (_externalBound)
            {
                return string.Empty;
            }
            return _actionNames != null && index >= 0 && index < _actionNames.Length
                ? _actionNames[index]
                : string.Empty;
        }

        public bool HasAction(string name)
        {
            return FindActionIndex(name) > 0;
        }

        public bool IsHoldingPose
        {
            get
            {
                if (HasRuntimeMotion)
                {
                    return _runtimeSampler.IsHolding;
                }
                return _holdPose;
            }
        }

        public bool IsPlaying
        {
            get
            {
                if (HasRuntimeMotion)
                {
                    return _runtimeSampler.IsPlaying;
                }
                return _controller != null && _controller.IsPlayingAnimation(0);
            }
        }

        /// <summary>外部模型无 motion3 时走程序化待机；无真实 IDLE 的外部模型回退程序化；内置必须为 false。</summary>
        public bool IsProceduralIdle
        {
            get
            {
                if (HasRuntimeMotion)
                {
                    return !_runtimeBinding.Data.HasRealIdle;
                }
                if (_externalBound)
                {
                    return true;
                }
                return _controller == null;
            }
        }

        public RuntimeMotionSampler RuntimeSampler
        {
            get { return HasRuntimeMotion ? _runtimeSampler : null; }
        }

        public CubismModel BoundModel { get { return _model; } }

        private void Start()
        {
            if (_externalBound || HasRuntimeMotion)
            {
                _bridge = GetComponent<ParamBridge>();
                if (_bridge == null) _bridge = GetComponentInParent<ParamBridge>();
                return;
            }

            if (_controller == null)
            {
                _controller = GetComponent<CubismMotionController>();
            }

            _bridge = GetComponent<ParamBridge>();
            if (_bridge == null)
            {
                _bridge = GetComponentInParent<ParamBridge>();
            }

            _model = GetComponent<CubismModel>();
            if (_model == null)
            {
                _model = GetComponentInChildren<CubismModel>(true);
            }

            if (_controller == null || _idleClip == null)
            {
                Debug.LogWarning("[PetIdleMotion] 缺少动作控制器或 IDLE 片段，待机动作不会播放");
                return;
            }

            var idle = _actionClips != null && _actionClips.Length > 0 ? _actionClips[0] : _idleClip;
            if (idle != null)
            {
                _controller.PlayAnimation(idle, 0, CubismMotionPriority.PriorityIdle, true, 1f);
            }

            CurrentAction = _actionNames != null && _actionNames.Length > 0 ? _actionNames[0] : "IDLE";
            Debug.Log("CI_MOTION idle clip=" + (idle != null ? idle.name : "?")
                + " actions=" + ActionCount
                + " playing=" + _controller.IsPlayingAnimation(0));
        }

        /// <summary>M3 ModelHost 重绑：外部有采样数据时走运行时采样层，否则保持内置/程序化路径。</summary>
        public void BindModel(CubismModel model, bool external = false)
        {
            _model = model;
            _bridge = GetComponent<ParamBridge>();
            if (_bridge == null) _bridge = GetComponentInParent<ParamBridge>();
            _externalBound = model != null && external;
            _runtimeBinding = model != null ? model.GetComponent<RuntimeMotionBinding>() : null;
            _runtimeSampler = _runtimeBinding != null && _runtimeBinding.Sampler != null
                && _runtimeBinding.Data != null && _runtimeBinding.Data.HasMotions
                ? _runtimeBinding.Sampler : null;
            _controller = !_externalBound && model != null
                ? model.GetComponent<CubismMotionController>() : null;
            _lastPose = null;
            _holdPose = false;
            _holdSkip = null;
            _autoIdleAt = 0f;
            _autoActionActive = false;
            _presetIdleActionActive = false;
            _controlActionHeadIdle = false;
            _presetRunner = null;

            if (HasRuntimeMotion)
            {
                _runtimeSampler.HoldSkipParameter = IsExternalHoldSkip;
                _runtimeSampler.BaselineOverride = PresetBaseOverride;
                _runtimeSampler.StopImmediate();
                var idleIndex = _runtimeBinding.Data.IdleIndex;
                if (_runtimeBinding.Data.HasRealIdle && idleIndex >= 0
                    && idleIndex < _runtimeBinding.Data.Count
                    && _runtimeBinding.Data.Clips[idleIndex].HasParameterCurves)
                {
                    _runtimeSampler.PlayIdle();
                }
                CurrentAction = _runtimeBinding.Data.NameAt(idleIndex);
                return;
            }

            if (_externalBound)
            {
                CurrentAction = "IDLE";
                return;
            }

            CurrentAction = _actionNames != null && _actionNames.Length > 0 ? _actionNames[0] : "IDLE";
        }

        private int FindActionIndex(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return -1;
            }
            var count = ActionCount;
            for (var i = 0; i < count; i++)
            {
                if (ActionNameAt(i) == name)
                {
                    return i;
                }
            }
            return -1;
        }

        /// <summary>播放第 index 个动作；index 0 = IDLE。</summary>
        public void Play(int index)
        {
            _controlActionHeadIdle = false;
            if (HasRuntimeMotion)
            {
                var data = _runtimeBinding.Data;
                if (index < 0 || index >= data.Count)
                {
                    return;
                }
                var clip = data.Clips[index];
                if (clip == null)
                {
                    return;
                }
                _holdPose = false;
                _lastPose = null;
                _autoIdleAt = 0f;
                _autoActionActive = false;
                _presetIdleActionActive = false;
                if (clip.IsSyntheticIdle)
                {
                    _runtimeSampler.PlayIdle();
                    CurrentAction = data.NameAt(index);
                    Debug.Log("CI_MOTION action=" + CurrentAction + " loop=True runtime=1 syntheticIdle=1");
                    return;
                }
                if (!clip.HasParameterCurves)
                {
                    return;
                }
                var loop = index == data.IdleIndex;
                _runtimeSampler.Play(index, loop);
                CurrentAction = data.NameAt(index);
                Debug.Log("CI_MOTION action=" + CurrentAction + " loop=" + loop + " runtime=1");
                return;
            }

            if (_controller == null || _actionClips == null
                || index < 0 || index >= _actionClips.Length || _actionClips[index] == null)
            {
                return;
            }

            _controller.StopAllAnimation();
            _holdPose = false;
            _lastPose = null;
            _autoIdleAt = 0f;
            _autoActionActive = false;
            _presetIdleActionActive = false;

            // 动作只播一次，结束时保持最后一帧；再点一次才回 IDLE
            var innerLoop = index == 0;
            _controller.PlayAnimation(_actionClips[index], 0,
                CubismMotionPriority.PriorityForce, innerLoop, 1f);
            CurrentAction = ActionNameAt(index);
            Debug.Log("CI_MOTION action=" + CurrentAction + " loop=" + innerLoop);
        }

        /// <summary>点动作列表：同一个动作再点一次 = 取消并回 IDLE；否则互斥切过去。</summary>
        public void PlayAction(string name)
        {
            var index = FindActionIndex(name);
            if (index < 0)
            {
                return;
            }

            if (index == 0 || name == CurrentAction)
            {
                Play(0);
                return;
            }

            Play(index);
        }

        /// <summary>动作控制按钮专用：手动播放非 IDLE 动作并允许程序化头部待机；其他 PlayAction 路径保持原语义。</summary>
        public void PlayActionForControl(string name)
        {
            PlayAction(name);
            _controlActionHeadIdle = IsManualAction;
        }

        public void ClearControlActionHeadIdle()
        {
            _controlActionHeadIdle = false;
        }

        public void RestoreControlActionHeadIdle()
        {
            _controlActionHeadIdle = IsManualAction;
        }

        public void PlayIdle()
        {
            Play(0);
        }

        /// <summary>预设待机动作：按自动待机语义播放，不锁头/脸，也不走手动动作 hold 语义。</summary>
        public bool PlayPresetIdleAction(string name)
        {
            var index = FindActionIndex(name);
            if (index <= 0)
            {
                return false;
            }

            if (CurrentAction != name)
            {
                Play(index);
            }
            else
            {
                _autoIdleAt = 0f;
                _autoActionActive = false;
            }

            _controlActionHeadIdle = false;
            _presetIdleActionActive = true;
            return true;
        }

        /// <summary>待机动作池用：播一次，保持一会儿后自动回 IDLE；不存在/无控制器返回 false。</summary>
        public bool PlayAutoAction(string name, float holdSeconds)
        {
            var index = FindActionIndex(name);
            if (index <= 0)
            {
                return false;
            }

            float duration;
            if (HasRuntimeMotion)
            {
                var clipData = _runtimeBinding.Data.ClipAt(index);
                if (clipData == null || !clipData.HasParameterCurves)
                {
                    return false;
                }
                Play(index);
                duration = clipData.Duration;
            }
            else
            {
                if (_externalBound || _controller == null || _actionClips == null
                    || index >= _actionClips.Length || _actionClips[index] == null)
                {
                    return false;
                }
                Play(index);
                duration = _actionClips[index].length;
            }

            _controlActionHeadIdle = false;
            _autoActionActive = true;
            _autoIdleAt = Time.unscaledTime + duration + Mathf.Max(0.2f, holdSeconds);
            Debug.Log("CI_IDLE motion=" + name + " autoIdleAt=" + _autoIdleAt.ToString("F2")
                + " auto=1");
            return true;
        }

        /// <summary>M3 无 motion3 时的程序化待机：呼吸 + 身体轻摆，不依赖动作控制器。</summary>
        public void ApplyProceduralIdleForTest(float time)
        {
            ApplyProceduralIdle(time);
        }

        private void ApplyProceduralIdle(float time)
        {
            if (_bridge == null) _bridge = GetComponent<ParamBridge>();
            if (_bridge == null) return;
            var settings = SettingsStore.Current;
            if (settings == null || settings.breathingEnabled)
            {
                var breath = _model != null ? _model.Parameters.FindById("ParamBreath") : null;
                var rawBreath = 0.5f + 0.5f * Mathf.Sin(time * 1.4f);
                if (breath != null)
                {
                    if (_host == null) _host = GetComponent<ModelHost>();
                    var modelId = _host != null ? _host.CurrentId : string.Empty;
                    _bridge.SetRaw(breath, PetBreath.ScaleValue(breath, rawBreath,
                        PetBreath.ScaleOf(settings, modelId)));
                }
                else
                {
                    _bridge.TrySet("ParamBreath", rawBreath);
                }
            }
            _bridge.TrySet("ParamBodyAngleX", Mathf.Sin(time * 0.8f) * 0.35f);
            _bridge.TrySet("ParamBodyAngleZ", Mathf.Sin(time * 0.6f) * 0.15f);
            ApplyProceduralHead(time);
        }

        private void ApplyProceduralHead(float time)
        {
            if (_bridge == null) _bridge = GetComponent<ParamBridge>();
            if (_bridge == null) return;
            _bridge.TrySet("ParamAngleX", Mathf.Sin(time * 0.65f) * 3f);
            _bridge.TrySet("ParamAngleY", Mathf.Sin(time * 0.55f + 0.7f) * 1.8f);
            _bridge.TrySet("ParamAngleZ", Mathf.Sin(time * 0.5f) * 0.12f);
        }

        private void Update()
        {
            if (_model == null)
            {
                return;
            }

            if (_autoIdleAt > 0f && Time.unscaledTime >= _autoIdleAt)
            {
                _autoIdleAt = 0f;
                PlayIdle();
            }
        }

        public void Stop()
        {
            _holdPose = false;
            _lastPose = null;
            _autoIdleAt = 0f;
            _autoActionActive = false;
            _presetIdleActionActive = false;
            _controlActionHeadIdle = false;

            if (HasRuntimeMotion)
            {
                _runtimeSampler.StopImmediate();
                return;
            }

            if (_controller != null)
            {
                _controller.StopAllAnimation();
            }
        }

        public void ApplyFrame()
        {
            if (_model == null)
            {
                return;
            }

            if (HasRuntimeMotion)
            {
                if (_bridge == null)
                {
                    _bridge = GetComponent<ParamBridge>();
                    if (_bridge == null) _bridge = GetComponentInParent<ParamBridge>();
                }
                if (_bridge != null)
                {
                    // 真实 IDLE（如大肥鱼）曲线不含头身/呼吸参数；非手动动作（含自动待机动作与 hold）
                    // 保留程序化待机；motion3 曲线在动作播放期间随后写入，仍以动作曲线优先。
                    if (!IsManualAction)
                    {
                        ApplyProceduralIdle(Time.unscaledTime);
                    }
                    else if (_controlActionHeadIdle)
                    {
                        ApplyProceduralHead(Time.unscaledTime);
                    }

                    _runtimeSampler.ApplyFrame(_bridge, Time.deltaTime);
                    var current = _runtimeSampler.CurrentActionName;
                    if (!string.IsNullOrEmpty(current))
                    {
                        CurrentAction = current;
                    }
                }
                return;
            }

            if (_controller == null)
            {
                ApplyProceduralIdle(Time.unscaledTime);
                return;
            }

            if (!IsManualAction)
            {
                _holdPose = false;
                _lastPose = null;
                if (IsAutoIdleAction && _controller != null && !_controller.IsPlayingAnimation(0))
                {
                    ApplyProceduralIdle(Time.unscaledTime);
                }
                return;
            }

            var parameters = _model.Parameters;
            if (parameters == null || parameters.Length == 0)
            {
                return;
            }

            if (_holdSkip == null || _holdSkip.Length != parameters.Length)
            {
                _holdSkip = new bool[parameters.Length];
                for (var i = 0; i < parameters.Length; i++)
                {
                    _holdSkip[i] = IsFaceParameter(parameters[i].Id);
                }
            }

            if (_controller.IsPlayingAnimation(0))
            {
                // 每帧记最后一帧，动作播完（含淡出）后用它把姿势按住
                if (_lastPose == null || _lastPose.Length != parameters.Length)
                {
                    _lastPose = new float[parameters.Length];
                }

                for (var i = 0; i < parameters.Length; i++)
                {
                    if (!_holdSkip[i])
                    {
                        _lastPose[i] = PrePresetValue(parameters[i].Id, parameters[i].Value);
                    }
                }

                return;
            }

            if (!_holdPose && _lastPose != null)
            {
                _holdPose = true;
                Debug.Log("CI_MOTION hold action=" + CurrentAction);
            }

            if (!_holdPose || _lastPose == null)
            {
                return;
            }

            for (var i = 0; i < parameters.Length; i++)
            {
                if (!_holdSkip[i] && _bridge != null)
                {
                    _bridge.SetRaw(parameters[i], _lastPose[i]);
                }
            }

            if (_controlActionHeadIdle)
            {
                ApplyProceduralHead(Time.unscaledTime);
            }
        }

        /// <summary>当前动作/hold 是否正在持续写该参数（释放预设时交回动作，不盲写清理基线）。</summary>
        public bool IsParameterDrivenByMotion(string id)
        {
            if (_model == null || string.IsNullOrEmpty(id))
            {
                return false;
            }

            if (HasRuntimeMotion)
            {
                if (_runtimeSampler == null || !_runtimeSampler.UsesParameter(id))
                {
                    return false;
                }

                return !(_runtimeSampler.IsHolding && IsExternalHoldSkip(id));
            }

            if (_controller != null && IsManualAction && _holdPose && !IsFaceParameter(id))
            {
                return true;
            }

            return false;
        }

        private PetPresetRunner ResolvePresetRunner()
        {
            if (_presetRunner == null)
            {
                _presetRunner = GetComponent<PetPresetRunner>();
                if (_presetRunner == null)
                {
                    _presetRunner = GetComponentInParent<PetPresetRunner>();
                }
            }

            return _presetRunner;
        }

        private float PrePresetValue(string id, float current)
        {
            var runner = ResolvePresetRunner();
            float baseValue;
            if (runner != null && runner.TryGetPrePresetBaseValue(id, out baseValue))
            {
                return baseValue;
            }

            return current;
        }

        private float? PresetBaseOverride(string id)
        {
            var runner = ResolvePresetRunner();
            float baseValue;
            if (runner != null && runner.TryGetPrePresetBaseValue(id, out baseValue))
            {
                return baseValue;
            }

            return null;
        }

        /// <summary>
        /// 外部动作 hold 时跳过宿主/物理拥有的原始输入（AngleX/Y/Z、PositionX/Y/Z）与脸部参数；
        /// 否则脱捕结束后会一直压住视线/物理输入，出现头停在最后位置。
        /// </summary>
        private static bool IsExternalHoldSkip(string id)
        {
            if (IsFaceParameter(id)) return true;
            switch (id)
            {
                case "AngleX":
                case "AngleY":
                case "AngleZ":
                case "PositionX":
                case "PositionY":
                case "PositionZ":
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>表情/眨眼/笑容/视线驱动的脸部参数不进 hold，否则动作结束后脸会被冻住。</summary>
        private static bool IsFaceParameter(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return false;
            }

            if (id.StartsWith("key", System.StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            switch (id)
            {
                case "ParamEyeLOpen":
                case "ParamEyeROpen":
                case "ParamEyeBallX":
                case "ParamEyeBallY":
                case "EyeSmile":
                case "ParamMouthForm":
                case "ParamMouthOpenY":
                case "MouthSmile_L":
                case "MouthSmile_R":
                case "ParamBrowLY":
                case "ParamBrowRY":
                case "ParamBrowLAngle":
                case "ParamBrowRAngle":
                case "BrowInnerUp":
                case "TongueOut":
                case "JawOpen":
                case "ParamAngleX":
                case "ParamAngleY":
                case "ParamAngleZ":
                case "ParamBodyAngleX":
                case "ParamBodyAngleY":
                case "ParamBodyAngleZ":
                case "ShoulderY":
                case "ShoulderZ":
                    return true;
                default:
                    return false;
            }
        }
    }
}
