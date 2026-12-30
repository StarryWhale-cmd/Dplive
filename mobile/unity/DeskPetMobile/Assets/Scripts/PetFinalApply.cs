using Live2D.Cubism.Core;
using Live2D.Cubism.Framework;
using UnityEngine;

namespace DeskPet
{
    /// <summary>
    /// P0-1 唯一最终写入层：所有参数按固定顺序在物理之后统一 apply。
    /// 顺序：表情 → 眨眼 → 口型 → 笑容 → 视线 → rua/pose → 睡意 → 摇摆。
    /// 其他组件只计算状态，不再自己写 parameter.Value。
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(10000)]
    [AddComponentMenu("DeskPet/Pet Final Apply")]
    public sealed class PetFinalApply : MonoBehaviour, ICubismUpdatable
    {
        [SerializeField]
        private PetExpressions _expressions;

        [SerializeField]
        private MouthSync _mouth;

        [SerializeField]
        private PetGaze _gaze;

        [SerializeField]
        private PetIdleMotion _idleMotion;

        [SerializeField]
        private PetPokeFx _pokeFx;

        [SerializeField]
        private PetSleep _sleep;

        [SerializeField]
        private Dev.ModelIdlePreview _preview;

        [SerializeField]
        private PetIdleActions _idleActions;

        [SerializeField]
        private PetShadow _shadow;

        [SerializeField]
        private PetInteract _interact;

        [SerializeField]
        private PetPresetRunner _presets;

        public int ExecutionOrder
        {
            get { return 1000; }
        }

        public bool NeedsUpdateOnEditing
        {
            get { return false; }
        }

        public bool HasUpdateController { get; set; }

#if UNITY_EDITOR
        public static System.Action<string> StepObserverForTest;
#endif

        [System.Diagnostics.Conditional("UNITY_EDITOR")]
        private static void ObserveStep(string step)
        {
#if UNITY_EDITOR
            var observer = StepObserverForTest;
            if (observer != null) observer(step);
#endif
        }

        public int AppliedFrames { get; private set; }

        private CubismModel _boundModel;
        private ModelHost _host;
        private ParamBridge _bridge;
        private CubismParameter _rawAngleX;
        private CubismParameter _rawAngleY;
        private CubismParameter _rawAngleZ;
        private CubismParameter _rawPositionX;
        private CubismParameter _rawPositionZ;
        private bool _rawResolved;
        private bool _nanGuardLogged;
        public CubismModel BoundModel { get { return _boundModel; } }

        private bool IsExternalModel
        {
            get
            {
                return _boundModel != null && _host != null && _host.IsExternalLoaded
                    && _boundModel != _host.BuiltInModel;
            }
        }

        private void Start()
        {
            _host = GetComponent<ModelHost>();
            _bridge = GetComponent<ParamBridge>();
            if (_expressions == null) _expressions = GetComponent<PetExpressions>();
            if (_mouth == null) _mouth = GetComponent<MouthSync>();
            if (_gaze == null) _gaze = GetComponent<PetGaze>();
            if (_idleMotion == null) _idleMotion = GetComponent<PetIdleMotion>();
            if (_pokeFx == null) _pokeFx = GetComponent<PetPokeFx>();
            if (_sleep == null) _sleep = GetComponent<PetSleep>();
            if (_preview == null) _preview = GetComponent<Dev.ModelIdlePreview>();
            if (_idleActions == null) _idleActions = GetComponent<PetIdleActions>();
            if (_shadow == null) _shadow = GetComponent<PetShadow>();
            if (_interact == null) _interact = GetComponent<PetInteract>();

            if (_expressions == null) _expressions = GetComponentInChildren<PetExpressions>(true);
            if (_mouth == null) _mouth = GetComponentInChildren<MouthSync>(true);
            if (_gaze == null) _gaze = GetComponentInChildren<PetGaze>(true);
            if (_idleMotion == null) _idleMotion = GetComponentInChildren<PetIdleMotion>(true);
            if (_pokeFx == null) _pokeFx = GetComponentInChildren<PetPokeFx>(true);
            if (_sleep == null) _sleep = GetComponentInChildren<PetSleep>(true);
            if (_preview == null) _preview = GetComponentInChildren<Dev.ModelIdlePreview>(true);
            if (_idleActions == null) _idleActions = GetComponentInChildren<PetIdleActions>(true);
            if (_shadow == null) _shadow = GetComponentInChildren<PetShadow>(true);
            if (_interact == null) _interact = GetComponentInChildren<PetInteract>(true);
            ResolvePresetRunner(true);

            Debug.Log("CI_FINALAPPLY ready expr=" + (_expressions != null)
                + " mouth=" + (_mouth != null) + " gaze=" + (_gaze != null)
                + " pose=" + (_idleMotion != null) + " pokefx=" + (_pokeFx != null)
                + " sleep=" + (_sleep != null) + " sway=" + (_preview != null)
                + " idle=" + (_idleActions != null));
        }

        /// <summary>M3 ModelHost 重绑：八步引用全部对到新模型。</summary>
        public void BindModel(CubismModel model)
        {
            _boundModel = model;
            _host = GetComponent<ModelHost>();
            _bridge = GetComponent<ParamBridge>();
            _rawResolved = false;
            if (model == null)
            {
                _rawAngleX = null;
                _rawAngleY = null;
                _rawAngleZ = null;
                _rawPositionX = null;
                _rawPositionZ = null;
            }
            _expressions = GetComponent<PetExpressions>();
            if (_expressions == null) _expressions = GetComponentInChildren<PetExpressions>(true);
            _mouth = GetComponent<MouthSync>();
            if (_mouth == null) _mouth = GetComponentInChildren<MouthSync>(true);
            _gaze = GetComponent<PetGaze>();
            if (_gaze == null) _gaze = GetComponentInChildren<PetGaze>(true);
            _idleMotion = GetComponent<PetIdleMotion>();
            if (_idleMotion == null) _idleMotion = GetComponentInChildren<PetIdleMotion>(true);
            _pokeFx = GetComponent<PetPokeFx>();
            if (_pokeFx == null) _pokeFx = GetComponentInChildren<PetPokeFx>(true);
            _sleep = GetComponent<PetSleep>();
            if (_sleep == null) _sleep = GetComponentInChildren<PetSleep>(true);
            _preview = GetComponent<Dev.ModelIdlePreview>();
            if (_preview == null) _preview = GetComponentInChildren<Dev.ModelIdlePreview>(true);
            _idleActions = GetComponent<PetIdleActions>();
            if (_idleActions == null) _idleActions = GetComponentInChildren<PetIdleActions>(true);
            _shadow = GetComponent<PetShadow>();
            if (_shadow == null) _shadow = GetComponentInChildren<PetShadow>(true);
            if (_interact == null) _interact = GetComponent<PetInteract>();
            if (_interact == null) _interact = GetComponentInChildren<PetInteract>(true);
            ResolvePresetRunner(false);
        }

        public PetPresetRunner PresetRunner
        {
            get { return _presets; }
        }

        private void ResolvePresetRunner(bool createIfMissing)
        {
            _presets = GetComponent<PetPresetRunner>();
            if (_presets == null)
            {
                _presets = GetComponentInChildren<PetPresetRunner>(true);
            }

            if (_presets == null && createIfMissing)
            {
                _presets = gameObject.AddComponent<PetPresetRunner>();
            }
        }

        /// <summary>外部模型物理之后补一次待机/视线，避免头身被物理覆盖。</summary>
        public void ApplyExternalLateFrame()
        {
            if (!IsExternalModel) return;

            // 外部控制器的顺序是 blink(400) → physics(800) → 这里(1001)，root 控制器里的 sleep 步(1000)
            // 早于 blink/physics 跑，会被眨眼和物理输出盖掉；所以睡姿要在这儿最后再写一次。
            if (_sleep != null && _sleep.ActiveStage)
            {
                _sleep.ApplyFrame();
                ObserveStep("external:sleep");
                return;
            }

            if (_idleMotion != null) _idleMotion.ApplyFrame();
            ObserveStep("external:idleMotion");
            if (_gaze != null) _gaze.ApplyFrameExternal();
            ObserveStep("external:gaze");
            if (_idleActions != null) _idleActions.ApplyFrame();
            ObserveStep("external:idleActions");
            if (_preview != null)
            {
                _preview.ApplySwayFrame();
                ObserveStep("external:sway");
            }
            ApplyPresetFrame(true);
            if (_expressions != null) _expressions.ApplyStoryPresetFrame(StoryMouthBusy());
        }

        private bool StoryMouthBusy()
        {
            if (_mouth != null && _mouth.IsTalking) return true;
            if (_interact != null && _interact.RuaActive) return true;
            if (_expressions != null && _expressions.IsRuaReleasing) return true;
            return false;
        }

        /// <summary>最终覆盖层：只写预设 touched 参数；睡眠阶段由 Runner 统一跳过。</summary>
        public void ApplyPresetFrame()
        {
            ApplyPresetFrame(true);
        }

        private void ApplyPresetFrame(bool finalPass)
        {
            if (_presets == null)
            {
                return;
            }

            var observe = _presets.HasPresetLayer;
            _presets.ApplyPresetFrame(finalPass);
            if (observe)
            {
                ObserveStep("preset");
            }
        }

        /// <summary>
        /// 物理输入回灌。该模型的 physics3 是「原始控制参数 → 平滑成 ParamAngle*/ParamBodyAngle*/HipAngle*」：
        /// AngleX/Y/Z → ParamAngleX/Y/Z、PositionX → ParamBodyAngleX/HipAngleX、PositionZ → ParamBodyAngleZ/HipAngleZ。
        /// App 只写 Param*，物理就会把这些控制参数当 0 写回参数缓存，发丝/裙摆/尾巴组读到的角度恒为 0。
        /// 必须在视线与待机动作之前回灌：它们会写 AngleZ / PositionX 等同一个控制参数，放后面会把那一帧覆盖掉。
        /// </summary>
        private void FeedPhysicsInputs()
        {
            if (_bridge == null) return;
            if (!_rawResolved)
            {
                _rawResolved = true;
                _rawAngleX = _bridge.Find("AngleX");
                _rawAngleY = _bridge.Find("AngleY");
                _rawAngleZ = _bridge.Find("AngleZ");
                _rawPositionX = _bridge.Find("PositionX");
                _rawPositionZ = _bridge.Find("PositionZ");
            }

            CopyAngle("ParamAngleX", _rawAngleX);
            CopyAngle("ParamAngleY", _rawAngleY);
            CopyAngle("ParamAngleZ", _rawAngleZ);
            CopyAngle("ParamBodyAngleX", _rawPositionX);
            CopyAngle("ParamBodyAngleZ", _rawPositionZ);
        }

        private void CopyAngle(string sourceId, CubismParameter target)
        {
            if (target == null) return;
            var source = _bridge.Find(sourceId);
            if (source == null) return;
            var value = source.Value;
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                // 源参数异常时回退到目标默认值，不让 NaN 写进物理输入（没有 AngleX/PositionX 的模型会直接跳过，不会走到这里）
                value = target.DefaultValue;
                if (float.IsNaN(value) || float.IsInfinity(value))
                {
                    value = 0f;
                }

                if (!_nanGuardLogged)
                {
                    _nanGuardLogged = true;
                    Debug.Log("CI_PHYS_NAN_GUARD src=" + sourceId + " -> " + target.Id + "=" + value.ToString("F3"));
                }
            }

            _bridge.SetRaw(target, value);
        }

        public void OnLateUpdate()
        {
            FeedPhysicsInputs();
            ObserveStep("physicsInputs");

            if (_expressions != null) _expressions.ApplyExpressionFrame();
            ObserveStep("expression");

            if (_mouth != null) _mouth.ApplyFrame();
            ObserveStep("mouth");

            // 笑容最后写：表情的 MouthOpenY 不能被静音口型清回 0
            if (_expressions != null) _expressions.ApplySmileFrame();
            ObserveStep("smile");

            // 外部模型的待机/视线/动作只由 ExternalModelUpdater(1001) 写一次；
            // 这里再写会与 ApplyExternalLateFrame 同序重复。
            if (!IsExternalModel)
            {
                if (_gaze != null) _gaze.ApplyFrame();
                ObserveStep("gaze");
                if (_idleActions != null) _idleActions.ApplyFrame();
                ObserveStep("idleActions");
                if (_idleMotion != null) _idleMotion.ApplyFrame();
                ObserveStep("idleMotion");
            }
            if (_pokeFx != null) _pokeFx.ApplyFrame();
            ObserveStep("pokeFx");

            if (_sleep != null) _sleep.ApplyFrame();
            ObserveStep("sleep");

            if (_preview != null)
            {
                _preview.ApplyAmbientFrame();
                if (!IsExternalModel)
                {
                    _preview.ApplySwayFrame();
                }
            }
            ObserveStep("preview");
            // 外部模型 1001 还会在 idleActions 之后再写一次最终层；root 预写跳过眼开合乘法。
            ApplyPresetFrame(!IsExternalModel);
            if (!IsExternalModel && _expressions != null)
            {
                _expressions.ApplyStoryPresetFrame(StoryMouthBusy());
            }
            if (_shadow != null) _shadow.ApplyFrame();
            ObserveStep("shadow");

            AppliedFrames++;
        }
    }
}
