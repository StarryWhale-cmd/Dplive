using Live2D.Cubism.Core;
using Live2D.Cubism.Framework;
using UnityEngine;

namespace DeskPet.Dev
{
    /// <summary>
    /// 让模型「活着」：呼吸 + 极轻的物理输入摆动，保证头发/裙摆/尾巴一直有次级运动。
    /// 必须跑在物理（ExecutionOrder 800）之前，所以实现 ICubismUpdatable、排在 600；
    /// 只在 LateUpdate 里写的话，时序不保证，物理会在同帧覆盖、尾巴很快静止（用户反馈「被定住」）。
    /// 参考：reference/desktop-renderer/app.js:203-206（呼吸在物理之前跑）、app.js:3400-3430。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("DeskPet/Dev/Model Idle Preview")]
    public sealed class ModelIdlePreview : MonoBehaviour
    {
        [Header("呼吸")]
        [Tooltip("每秒呼吸几次（人正常 0.25~0.4）")]
        [Range(0.05f, 2f)]
        public float BreathHz = 0.35f;

        [Tooltip("呼吸幅度 0~1，0 = 关闭")]
        [Range(0f, 1f)]
        public float BreathDepth = 1f;

        [Header("生理摆动（物理输入）")]
        [Tooltip("物理输入的微动幅度（占参数范围的比例），让尾巴/头发/裙摆持续有动感")]
        [Range(0f, 0.08f)]
        public float AmbientAmount = 0.02f;

        [Header("眨眼")]
        [Tooltip("关掉就完全不动眼")]
        public bool EnableBlink = true;

        [Tooltip("平均眨眼间隔（秒）")]
        [Range(0.5f, 10f)]
        public float BlinkMeanSeconds = 2.5f;

        private ParamBridge _bridge;

        private CubismModel _model;
        private ModelHost _host;
        private CubismParameter _breath;
        private CubismParameter _positionX;
        private CubismParameter _positionY;
        private CubismParameter _positionZ;
        private CubismParameter _leanInput;
        private CubismParameter _bodyX;
        private CubismParameter _angleX;
        private CubismParameter _angleZ;
        private CubismParameter[] _hair;
        private CubismParameter[] _skirt;
        private CubismParameter _skirtY;
        private PetSleep _sleep;
        private PetInteract _interact;
        private PetExpressions _expressions;
        private float _breathPhase;
        private float _swayPhase;
        private bool _swayApplied;
        private float _lastSway;
        private bool _swayEnabled;
        private CubismAutoEyeBlinkInput _blinkInput;
        private float _breathDepthDefault = 1f;
        private bool _modelBound;

        private void Start()
        {
            if (!_modelBound)
            {
                var model = GetComponent<CubismModel>();
                if (model == null) model = GetComponentInChildren<CubismModel>(true);
                BindModel(model);
            }

            if (_model != null && _breath == null)
            {
                Debug.LogWarning("[ModelIdlePreview] 模型没有 ParamBreath，呼吸预览关闭");
            }
            else if (_model == null)
            {
                Debug.LogWarning("[ModelIdlePreview] 找不到 CubismModel，呼吸/眨眼都不会动");
            }

            var settings = SettingsStore.Current;
            _breathDepthDefault = BreathDepth > 0f ? BreathDepth : 1f;
            SetBreathing(settings == null || settings.breathingEnabled);
            SetBlinking(settings == null || settings.blinkEnabled);
            SetSway(settings != null && settings.swayEnabled);
        }

        /// <summary>M3/M5：切到外部模型时重绑呼吸/摇摆参数，不能继续写内置模型或空引用。</summary>
        public void BindModel(CubismModel model)
        {
            _model = model;
            _modelBound = true;
            _host = GetComponent<ModelHost>();
            _bridge = GetComponent<ParamBridge>();
            if (_bridge == null) _bridge = GetComponentInParent<ParamBridge>();
            _sleep = GetComponent<PetSleep>() ?? GetComponentInParent<PetSleep>();
            _interact = GetComponent<PetInteract>() ?? GetComponentInParent<PetInteract>();
            _expressions = GetComponent<PetExpressions>() ?? GetComponentInParent<PetExpressions>();

            _breath = null;
            _positionX = _positionY = _positionZ = null;
            _leanInput = _bodyX = _angleX = _angleZ = _skirtY = null;
            _hair = null;
            _skirt = null;
            _swayApplied = false;
            _lastSway = 0f;
            _swayPhase = 0f;

            if (_model == null) return;
            _breath = _model.Parameters.FindById("ParamBreath");
            _positionX = _model.Parameters.FindById("PositionX");
            _positionY = _model.Parameters.FindById("PositionY");
            _positionZ = _model.Parameters.FindById("PositionZ");
            _leanInput = _model.Parameters.FindById("LeanInput");
            _bodyX = _model.Parameters.FindById("ParamBodyAngleX");
            _angleX = _model.Parameters.FindById("ParamAngleX");
            _angleZ = _model.Parameters.FindById("ParamAngleZ");
            _hair = new[]
            {
                _model.Parameters.FindById("SideHairX1"),
                _model.Parameters.FindById("SideHairX2"),
                _model.Parameters.FindById("SideHairX3"),
                _model.Parameters.FindById("SideHairX4")
            };
            _skirt = new[]
            {
                _model.Parameters.FindById("SkirtX1"),
                _model.Parameters.FindById("SkirtX2"),
                _model.Parameters.FindById("SkirtX3")
            };
            _skirtY = _model.Parameters.FindById("SkirtY");
        }

        /// <summary>随风摇摆：缓慢左右摆（对照 ui-store.js swayEnabled，默认关）。</summary>
        public void SetSway(bool on)
        {
            _swayEnabled = on;
        }

        /// <summary>呼吸开关：关掉时把 ParamBreath 放回默认值，模型不再起伏。</summary>
        public void SetBreathing(bool on)
        {
            BreathDepth = on ? _breathDepthDefault : 0f;

            if (!on && _breath != null && _bridge != null)
            {
                _bridge.SetRaw(_breath, _breath.DefaultValue);
            }
        }

        /// <summary>眨眼开关：关掉时把眼睛还原成全开，避免恰好停在半闭状态。</summary>
        public void SetBlinking(bool on)
        {
            EnableBlink = on;

            if (on)
            {
                if (_model == null)
                {
                    return;
                }

                if (_blinkInput == null)
                {
                    _blinkInput = GetComponent<CubismAutoEyeBlinkInput>();
                    if (_blinkInput == null)
                    {
                        _blinkInput = gameObject.AddComponent<CubismAutoEyeBlinkInput>();
                    }
                }

                // 必须在 CubismAutoEyeBlinkInput.Start 之前写 Mean，
                // 它的 Start 才会用这个间隔来排第一次眨眼。
                _blinkInput.Mean = Mathf.Max(0.5f, BlinkMeanSeconds);
                _blinkInput.MaximumDeviation = Mathf.Min(_blinkInput.Mean * 0.5f, 1.5f);
                _blinkInput.enabled = true;
                return;
            }

            if (_blinkInput != null)
            {
                _blinkInput.enabled = false;
            }

            var eyeBlink = GetComponent<CubismEyeBlinkController>();
            if (eyeBlink != null)
            {
                eyeBlink.EyeOpening = 1f;
            }
        }

        /// <summary>1000 主流程：呼吸 + 相位/清理 + ambient；外部模型 root 只调用这一半，不写 sway。</summary>
        public void ApplyAmbientFrame()
        {
            var settings = SettingsStore.Current;
            _swayEnabled = settings != null && settings.swayEnabled;
            var dt = Time.deltaTime;
            _breathPhase += dt * BreathHz * Mathf.PI * 2f;
            _swayPhase += dt * 0.55f;

            var canSway = CanSway();
            if (canSway && _bridge != null)
            {
                _swayPhase += dt * 1.35f;
            }
            else
            {
                ClearSway();
                _swayPhase = 0f;
            }

            if (_breath != null && BreathDepth > 0f && !IsAmbientBlocked(_breath))
            {
                var k = (Mathf.Sin(_breathPhase) + 1f) * 0.5f * BreathDepth;
                if (_bridge != null)
                {
                    var rawBreath = Mathf.Lerp(_breath.DefaultValue, _breath.MaximumValue, k);
                    var modelId = _host != null ? _host.CurrentId : string.Empty;
                    _bridge.SetRaw(_breath, PetBreath.ScaleValue(_breath, rawBreath,
                        PetBreath.ScaleOf(settings, modelId)));
                }
            }

            if (AmbientAmount <= 0f)
            {
                return;
            }

            var swayBoost = _swayEnabled ? 2.2f : 1f;
            WriteAmbient(_positionX, _swayPhase * 0.67f, AmbientAmount * swayBoost);
            WriteAmbient(_positionY, _breathPhase * 0.43f, AmbientAmount);
            WriteAmbient(_positionZ, _breathPhase * 0.31f + Mathf.PI * 0.5f, AmbientAmount * swayBoost);
            WriteAmbient(_leanInput, _swayPhase * 0.51f + Mathf.PI * 0.3f, AmbientAmount * 0.8f);
        }

        /// <summary>只写随风摇摆的 body/angle/hair/skirt；外部模型在 1001 晚帧调用。</summary>
        public void ApplySwayFrame()
        {
            var settings = SettingsStore.Current;
            _swayEnabled = settings != null && settings.swayEnabled;
            if (!CanSway() || _bridge == null)
            {
                ClearSway();
                return;
            }

            var sw = Mathf.Sin(_swayPhase) * 9f;
            _swayApplied = true;
            _lastSway = sw;
            _bridge.AddRaw(_bodyX, sw);
            _bridge.AddRaw(_angleZ, -sw * 0.42f);
            _bridge.AddRaw(_angleX, sw * 0.12f);

            var h = Mathf.Sin(_swayPhase - 0.5f) * 9f * 0.012f;
            if (_hair != null)
            {
                foreach (var parameter in _hair)
                {
                    _bridge.SetRaw(parameter, h);
                }
            }

            if (_skirt != null)
            {
                foreach (var parameter in _skirt)
                {
                    _bridge.SetRaw(parameter, h * 1.05f);
                }
            }

            _bridge.SetRaw(_skirtY, Mathf.Abs(h) * 0.3f);
        }

        /// <summary>测试包装：保持旧的呼吸 + ambient + sway 一次调用语义。</summary>
        public void ApplyFrame()
        {
            ApplyAmbientFrame();
            ApplySwayFrame();
        }

        private bool CanSway()
        {
            return _swayEnabled
                && (_sleep == null || _sleep.IsAwake)
                && (_interact == null || !_interact.RuaActive)
                && (_interact == null || !_interact.Dragging)
                && !SettingsPanel.Blocking;
        }

        private void ClearSway()
        {
            if (_swayApplied && _bridge != null)
            {
                _bridge.AddRaw(_bodyX, -_lastSway);
                _bridge.AddRaw(_angleZ, _lastSway * 0.42f);
                _bridge.AddRaw(_angleX, -_lastSway * 0.12f);
                if (_hair != null)
                {
                    foreach (var parameter in _hair) _bridge.SetRaw(parameter, 0f);
                }
                if (_skirt != null)
                {
                    foreach (var parameter in _skirt) _bridge.SetRaw(parameter, 0f);
                }
                _bridge.SetRaw(_skirtY, 0f);
                _swayApplied = false;
            }
        }

        private bool IsAmbientBlocked(CubismParameter parameter)
        {
            return parameter != null && _expressions != null
                && _expressions.IsExpressionControlled(parameter.Id);
        }

        private void WriteAmbient(CubismParameter parameter, float phase, float amount)
        {
            if (parameter == null || IsAmbientBlocked(parameter))
            {
                return;
            }

            var range = parameter.MaximumValue - parameter.MinimumValue;
            if (range <= 0.0001f)
            {
                return;
            }

            if (_bridge == null)
            {
                return;
            }

            _bridge.SetRaw(parameter, Mathf.Clamp(
                parameter.DefaultValue + (Mathf.Sin(phase) * range * amount),
                parameter.MinimumValue,
                parameter.MaximumValue));
        }
    }
}
