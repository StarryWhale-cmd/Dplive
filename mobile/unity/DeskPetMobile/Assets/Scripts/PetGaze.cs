using Live2D.Cubism.Core;
using Live2D.Cubism.Framework;
using UnityEngine;

namespace DeskPet
{
    /// <summary>
    /// 触摸视线/头部跟随：参照桌面 app.js:216-297 的 gaze 写入方式，
    /// 在物理之前写 ParamEyeBallX/Y、ParamAngleX/Y/Z、ParamBodyAngleX/Y。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("DeskPet/Pet Gaze")]
    public sealed class PetGaze : MonoBehaviour
    {
        [SerializeField]
        private ParamBridge _bridge;

        private CubismModel _model;
        private CubismParameter _eyeX;
        private CubismParameter _eyeY;
        private CubismParameter _angleX;
        private CubismParameter _angleY;
        private CubismParameter _angleZ;
        private CubismParameter _bodyX;
        private CubismParameter _bodyY;
        private Transform _modelRoot;
        private float _lastDiag;
        private Vector2 _gaze;
        private Vector2 _target;
        private float _holdUntil;
        private bool _ruaActive;
        private float _ruaUpdatedAt;
        private Vector2 _ruaTarget;
        private float _lastInputAt;
        private float _nextWanderAt;
        private bool _testDown;
        private Vector2 _testPos;
        private bool _headInput;
        private bool _modelBound;
        private bool _externalWasTracking;
        private float _externalReleaseAt;
        private float _lastEyeX;
        private float _lastEyeY;
        private float _lastAngleX;
        private float _lastAngleY;
        private float _lastAngleZ;
        private float _lastBodyX;
        private float _lastBodyY;
        private bool _externalEyeHold;
        private Vector2 _headFollow;
        private float _inputStartAt;
        private bool _wasInput;
        private float _headRamp = 1f;
        private bool _scriptedActive;
        private bool _scriptedHeadInput = true;
        public const float ScriptedEyeK = 6f;
        public const float ScriptedHeadK = 2.6f;
        private Vector2 _scriptedTarget;
        private bool _userTrackingSuppressed;

        public Vector2 CurrentGaze
        {
            get { return _gaze; }
        }

        public CubismModel BoundModel { get { return _model; } }
        public bool IsTracking { get { return _gaze.sqrMagnitude >= 0.0001f; } }

        private bool IsExternalModel
        {
            get
            {
                var host = GetComponent<ModelHost>();
                return host != null && host.IsExternalLoaded && _model == host.CurrentModel;
            }
        }

        /// <summary>验收用：注入视线目标，绕过屏幕输入。</summary>
        public void SetGazeForTest(Vector2 gaze, bool headInput = true)
        {
            _gaze = gaze;
            _target = gaze;
            if (!headInput)
            {
                _headFollow = Vector2.zero;
            }

            _headInput = headInput;
        }

        /// <summary>验收用：清空跟踪/释放状态，避免上一组 UI 状态测试互相污染。</summary>
        public void ResetTrackingForTest()
        {
            _gaze = Vector2.zero;
            _target = Vector2.zero;
            _headFollow = Vector2.zero;
            _headInput = false;
            _testDown = false;
            _ruaActive = false;
            _wasInput = false;
            _externalWasTracking = false;
            _externalEyeHold = false;
            _externalReleaseAt = 0f;
            _lastInputAt = Time.unscaledTime;
            _holdUntil = 0f;
            _scriptedActive = false;
            _headRamp = 1f;
        }

        public bool ScriptedGazeActive { get { return _scriptedActive; } }
        public Vector2 ScriptedTarget { get { return _scriptedTarget; } }
        public Vector2 HeadFollowForTest { get { return _headFollow; } }
        public float HeadRampForTest { get { return _headRamp; } }
        public bool UserTrackingSuppressed { get { return _userTrackingSuppressed; } }

        /// <summary>脚本视线平滑步进：眼珠快、头/身慢；进入/换向/回正当帧都不 snap。</summary>
        public static Vector2 StepScriptedGaze(Vector2 current, Vector2 target, float dt)
        {
            return Vector2.Lerp(current, target, 1f - Mathf.Exp(-ScriptedEyeK * Mathf.Max(0f, dt)));
        }

        public static Vector2 StepScriptedHead(Vector2 current, Vector2 target, float dt)
        {
            return Vector2.Lerp(current, target, 1f - Mathf.Exp(-ScriptedHeadK * Mathf.Max(0f, dt)));
        }

        /// <summary>多角色语境视线：脚本接管头/眼目标（零向量=看正前），不响应触摸/漫游直到 ClearScriptedGaze。</summary>
        public void SetScriptedGaze(Vector2 target, bool headInput = true)
        {
            _scriptedActive = true;
            _scriptedHeadInput = headInput;
            _scriptedTarget = new Vector2(Mathf.Clamp(target.x, -1f, 1f), Mathf.Clamp(target.y, -1f, 1f));
            _target = _scriptedTarget;
            _headInput = headInput;
            _ruaActive = false;
            _testDown = false;
            _wasInput = false;
            _nextWanderAt = 0f;
            _lastInputAt = Time.unscaledTime;
            _holdUntil = Time.unscaledTime + 2f;
        }


        /// <summary>多人剧场期间屏蔽用户鼠标/触摸/待机漫游（有效值 0），不改保存的滑杆值；退出恢复。AI 脚本视线不受影响。</summary>
        public void SetUserTrackingSuppressed(bool suppressed)
        {
            if (_userTrackingSuppressed == suppressed) return;
            _userTrackingSuppressed = suppressed;
            var now = Time.unscaledTime;
            _ruaActive = false;
            _testDown = false;
            _wasInput = false;
            _headInput = false;
            _nextWanderAt = 0f;
            _lastInputAt = now;
            _holdUntil = now + 2f;
            if (suppressed)
            {
                if (!_scriptedActive)
                {
                    _target = Vector2.zero;
                    _gaze = Vector2.zero;
                    _headFollow = Vector2.zero;
                }
                _externalWasTracking = false;
                _externalEyeHold = false;
                _externalReleaseAt = 0f;
                _lastEyeX = 0f;
                _lastEyeY = 0f;
                _lastAngleX = 0f;
                _lastAngleY = 0f;
                _lastAngleZ = 0f;
                _lastBodyX = 0f;
                _lastBodyY = 0f;
            }
            else
            {
                _nextWanderAt = 0f;
            }
        }

        public void ClearScriptedGaze()
        {
            if (!_scriptedActive) return;
            _scriptedActive = false;
            _target = Vector2.zero;
            _headInput = false;
            _holdUntil = Time.unscaledTime;
        }

        /// <summary>验收用：按 dt 推进头/身慢跟随（编辑器测试没有真实 Update 帧）。</summary>
        public void StepFollowForTest(float dt)
        {
            _headRamp = 1f;
            _headFollow = Vector2.Lerp(_headFollow, _target, 1f - Mathf.Exp(-2.7f * dt));
        }

        private void Start()
        {
            // 冷启动 active 外部模型时 ModelHost.Start 会先 BindModel 到外部模型；
            // 这里不能再按宿主根重新找模型，否则会把已绑定的外部模型覆盖成 null/内置。
            if (!_modelBound)
            {
                var model = GetComponent<CubismModel>();
                if (model == null) model = GetComponentInChildren<CubismModel>(true);
                BindModel(model);
            }

            if (_model == null)
            {
                return;
            }

            _bridge = GetComponent<ParamBridge>();
            if (_bridge == null)
            {
                _bridge = GetComponentInParent<ParamBridge>();
            }

            _lastInputAt = Time.unscaledTime;
            Debug.Log("CI_GAZE ready eye=" + (_eyeX != null) + " angle=" + (_angleX != null));
        }

        /// <summary>M3 ModelHost 重绑：重找眼/头/身参数。</summary>
        public void BindModel(CubismModel model)
        {
            _model = model;
            _modelBound = true;
            _bridge = GetComponent<ParamBridge>();
            if (_bridge == null) _bridge = GetComponentInParent<ParamBridge>();
            if (_model == null)
            {
                _eyeX = null;
                _eyeY = null;
                _angleX = null;
                _angleY = null;
                _angleZ = null;
                _bodyX = null;
                _bodyY = null;
                _modelRoot = null;
                _gaze = Vector2.zero;
                _target = Vector2.zero;
                _headFollow = Vector2.zero;
                _ruaActive = false;
                _headInput = false;
                _testDown = false;
                _externalWasTracking = false;
                _externalEyeHold = false;
                return;
            }
            _eyeX = Find("ParamEyeBallX");
            _eyeY = Find("ParamEyeBallY");
            _angleX = Find("ParamAngleX");
            _angleY = Find("ParamAngleY");
            _angleZ = Find("ParamAngleZ");
            _bodyX = Find("ParamBodyAngleX");
            _bodyY = Find("ParamBodyAngleY");
            _modelRoot = _model.transform;
            _lastInputAt = Time.unscaledTime;
        }

        private CubismParameter Find(string id)
        {
            var parameters = _model.Parameters;
            for (var i = 0; i < parameters.Length; i++)
            {
                if (parameters[i].Id == id)
                {
                    return parameters[i];
                }
            }

            return null;
        }

        public void SetRuaTarget(Vector2 screen)
        {
            _ruaActive = true;
            _ruaUpdatedAt = Time.unscaledTime;
            _ruaTarget = Normalize(screen);
        }

        public void ClearRuaTarget()
        {
            _ruaActive = false;
        }

        public void TestPress(Vector2 screen)
        {
            _testDown = true;
            _testPos = screen;
        }

        public void TestRelease()
        {
            _testDown = false;
            _lastInputAt = Time.unscaledTime;
            _holdUntil = Time.unscaledTime + 2f;
        }

        private void Update()
        {
            StepGaze(Time.deltaTime, Time.unscaledTime);
        }

        /// <summary>验收用：按固定 dt/时刻推进，绕过真实帧时钟。</summary>
        public void StepForTest(float dt, float now)
        {
            StepGaze(dt, now);
        }

        private void StepGaze(float dt, float now)
        {
            if (_model == null)
            {
                return;
            }

            if (_scriptedActive)
            {
                _ruaActive = false;
                _testDown = false;
                _wasInput = false;
                _headInput = _scriptedHeadInput;
                _nextWanderAt = 0f;
                _lastInputAt = now;
                _holdUntil = now + 2f;
                _target = _scriptedTarget;
                _gaze = StepScriptedGaze(_gaze, _scriptedTarget, dt);
                _headFollow = StepScriptedHead(_headFollow, _scriptedTarget, dt);
                _headRamp = Mathf.Lerp(_headRamp, 1f, 1f - Mathf.Exp(-ScriptedHeadK * Mathf.Max(0f, dt)));
                return;
            }

            if (_userTrackingSuppressed)
            {
                _ruaActive = false;
                _testDown = false;
                _wasInput = false;
                _headInput = false;
                _target = Vector2.zero;
                _nextWanderAt = 0f;
                _lastInputAt = now;
                _holdUntil = now + 2f;
                _headFollow = Vector2.Lerp(_headFollow, Vector2.zero, 1f - Mathf.Exp(-2.7f * dt));
                _gaze = Vector2.Lerp(_gaze, Vector2.zero, 1f - Mathf.Exp(-8f * dt));
                return;
            }

            var gain = SettingsStore.Current != null ? SettingsStore.Current.gazeGain : 0.42f;

            if (IsInputBlockedByUi())
            {
                _ruaActive = false;
                _testDown = false;
                _headInput = false;
                _wasInput = false;
                _target = Vector2.zero;
                _lastInputAt = now;
                _holdUntil = now + 2f;
                _nextWanderAt = 0f;
                _headFollow = Vector2.Lerp(_headFollow, Vector2.zero, 1f - Mathf.Exp(-2.7f * dt));
                _gaze = Vector2.Lerp(_gaze, Vector2.zero, 1f - Mathf.Exp(-8f * dt));
                return;
            }

            if (_ruaActive)
            {
                _headInput = true;
                if (Input.touchCount > 0 && Input.GetTouch(0).phase == TouchPhase.Began)
                {
                    _ruaActive = false;
                }
                else if (now - _ruaUpdatedAt > 0.4f)
                {
                    _ruaActive = false;
                }
                else
                {
                    _target = _ruaTarget * gain * 1.8f;
                    _holdUntil = now + 2f;
                    _gaze = Vector2.Lerp(_gaze, _target, 1f - Mathf.Exp(-9f * dt));
                    _headRamp = 1f;
                    _headFollow = Vector2.Lerp(_headFollow, _target, 1f - Mathf.Exp(-2.7f * dt));
                    return;
                }
            }

            var hasInput = false;

            if (_testDown)
            {
                hasInput = true;
                _headInput = true;
                _target = Normalize(_testPos) * gain;
                _lastInputAt = now;
                _holdUntil = now + 2f;
            }
            else if (Input.touchCount > 0)
            {
                var touch = Input.GetTouch(0);
                if (touch.phase == TouchPhase.Began || touch.phase == TouchPhase.Moved
                    || touch.phase == TouchPhase.Stationary)
                {
                    hasInput = true;
                    _headInput = true;
                    _target = Normalize(touch.position) * gain;
                    _lastInputAt = now;
                    _holdUntil = now + 2f;
                }
            }
            else if (Input.GetMouseButton(0))
            {
                hasInput = true;
                _headInput = true;
                _target = Normalize(Input.mousePosition) * gain;
                _lastInputAt = now;
                _holdUntil = now + 2f;
            }

            if (hasInput)
            {
                _nextWanderAt = 0f;
            }
            else if (now >= _holdUntil)
            {
                var settings = SettingsStore.Current;
                var wanderDelay = settings != null ? settings.wanderDelay * 0.001f : 5f;
                var wanderAmp = settings != null ? settings.wanderAmp : 0.5f;

                if (now - _lastInputAt >= wanderDelay)
                {
                    if (now >= _nextWanderAt)
                    {
                        _nextWanderAt = now + 2.2f;
                        _target = new Vector2(
                            Random.Range(-1f, 1f) * wanderAmp,
                            Random.Range(-1f, 1f) * wanderAmp * 0.9f) * gain;
                    }
                }
                else
                {
                    _target = Vector2.zero;
                }
            }

            if (!hasInput)
            {
                _headInput = false;
            }

            // 头/身慢跟随（约 2.7/s）：眼球仍由 _gaze 快速响应；
            // 每次按下前 100ms 只给 25% 幅度，短按轻看不拽，按住/拖动再补满。
            if (hasInput && !_wasInput)
            {
                _inputStartAt = now;
            }

            _wasInput = hasInput;
            _headRamp = hasInput
                ? Mathf.Lerp(0.25f, 1f, Mathf.Clamp01((now - _inputStartAt) / 0.1f))
                : 1f;
            _headFollow = Vector2.Lerp(_headFollow, _target, 1f - Mathf.Exp(-2.7f * dt));
            _gaze = Vector2.Lerp(_gaze, _target, 1f - Mathf.Exp(-8f * dt));
        }

        /// <summary>仅按指针所在 UI 区域判断是否拦截触摸视线；舞台与面板外空白仍可跟随。</summary>
        public bool IsInputBlockedByUi()
        {
            if (_testDown)
            {
                return UiPointerGuard.IsPointerOverBlockingUi(_testPos);
            }

            if (Input.touchCount > 0)
            {
                var touch = Input.GetTouch(0);
                if (touch.phase == TouchPhase.Began || touch.phase == TouchPhase.Moved
                    || touch.phase == TouchPhase.Stationary)
                {
                    return UiPointerGuard.IsPointerOverBlockingUi(touch.position);
                }

                return false;
            }

            if (Input.GetMouseButton(0))
            {
                return UiPointerGuard.IsPointerOverBlockingUi(Input.mousePosition);
            }

            return false;
        }

        private Vector2 Normalize(Vector2 screen)
        {
            var head = HeadCenterScreen();
            var width = Mathf.Max(1f, Screen.width * 0.30f);
            var height = Mathf.Max(1f, Screen.height * 0.22f);
            // 桌面 clientY 向下为正；Unity 屏幕坐标向上为正，这里取反，保证“手指在下方=低头”
            return new Vector2(
                Mathf.Clamp((screen.x - head.x) / width, -1f, 1f),
                Mathf.Clamp((head.y - screen.y) / height, -1f, 1f));
        }

        private Vector2 HeadCenterScreen()
        {
            if (_modelRoot == null)
            {
                return new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            }

            var has = false;
            var bounds = new Bounds();
            foreach (var renderer in _modelRoot.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!has) { bounds = renderer.bounds; has = true; }
                else { bounds.Encapsulate(renderer.bounds); }
            }

            if (!has)
            {
                return new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            }

            var cam = Camera.main;
            if (cam == null)
            {
                return new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            }

            // 不能用整模型包围盒中心（尾巴会拽偏），模型锚点也不等于视觉中心；
            // 竖屏桌宠水平居中，头部 x 直接用屏幕中心，y 用包围盒顶部下推。
            var headWorld = new Vector3(bounds.center.x,
                bounds.max.y - bounds.size.y * 0.22f, bounds.center.z);
            var screen = cam.WorldToScreenPoint(headWorld);
            screen.x = Screen.width * 0.5f;
            return screen;
        }

        /// <summary>外部模型：视线停止后用约 0.25s 从最后角度回落到待机值。</summary>
        public void ApplyFrameExternal()
        {
            ApplyFrameExternalAt(Time.unscaledTime);
        }

        public void ApplyFrameExternalForTest(float now)
        {
            ApplyFrameExternalAt(now);
        }

        private void ApplyFrameExternalAt(float now)
        {
            if (_model == null) return;
            if (_headInput)
            {
                _externalWasTracking = true;
                _externalReleaseAt = 0f;
                _externalEyeHold = false;
                ApplyFrame();
                _lastEyeX = _gaze.x;
                _lastEyeY = -_gaze.y;
                return;
            }

            if (_externalWasTracking)
            {
                _externalWasTracking = false;
                _externalReleaseAt = now;
                _externalEyeHold = true;
            }

            // 释放期：眼球只能从最后视线值单调收到 0，期间不再写 _gaze（残留的旧 target 会跳回去）。
            if (_externalEyeHold)
            {
                var k = _externalReleaseAt > 0f
                    ? 1f - Mathf.Clamp01((now - _externalReleaseAt) / 0.25f)
                    : 0f;
                Set(_eyeX, _lastEyeX * k);
                Set(_eyeY, _lastEyeY * k);
                // 释放期从最后角度明确回 0；不能 Lerp(current,last,k)，k->0 会保持最后值，
                // 真实 IDLE 不写 ParamAngle 时头会停在手指最后位置。
                Set(_angleX, _lastAngleX * k);
                Set(_angleY, _lastAngleY * k);
                Set(_angleZ, _lastAngleZ * k);
                Set(_bodyX, _lastBodyX * k);
                Set(_bodyY, _lastBodyY * k);

                // 0.25s 收尾后仍要等 _gaze 自己衰减完，否则会把残留写回眼球。
                if (k <= 0f && _gaze.sqrMagnitude < 0.0001f)
                {
                    _externalEyeHold = false;
                    _externalReleaseAt = 0f;
                }

                return;
            }

            // 非释放期：wander/注视才写眼球（applyFrame 已在跟踪时写过一次）。
            if (_gaze.sqrMagnitude >= 0.0001f)
            {
                Set(_eyeX, _gaze.x);
                Set(_eyeY, -_gaze.y);
            }
        }

        public void ApplyFrame()
        {
            if (_model == null)
            {
                return;
            }

            // 外部：wander 只写眼；触摸/rua 才写头身（头身走慢跟随）；无输入交给 idle。
            if (IsExternalModel)
            {
                if (_gaze.sqrMagnitude >= 0.0001f)
                {
                    Set(_eyeX, _gaze.x);
                    Set(_eyeY, -_gaze.y);
                }
                if (!_headInput) return;
                WriteHeadSlow();
                return;
            }

            if (_gaze.sqrMagnitude < 0.0001f)
            {
                return;
            }

            Set(_eyeX, _gaze.x);
            Set(_eyeY, -_gaze.y);

            var headVec = _scriptedActive ? _headFollow : _gaze;
            var head = SettingsStore.Current != null ? SettingsStore.Current.headGain : 1f;
            Set(_angleX, headVec.x * 50f * head);
            Set(_angleY, -headVec.y * 24f * head);
            Set(_angleZ, headVec.x * -8f * head);
            Set(_bodyX, headVec.x * 13f * head);
            Set(_bodyY, -headVec.y * 9f * head);

            if (Time.unscaledTime - _lastDiag > 1f)
            {
                _lastDiag = Time.unscaledTime;
                var touchPos = Input.touchCount > 0 ? Input.GetTouch(0).position : (Vector2)Input.mousePosition;
                Debug.Log("CI_GAZE diag gaze=" + _gaze.x.ToString("F2") + "," + _gaze.y.ToString("F2")
                    + " target=" + _target.x.ToString("F2") + "," + _target.y.ToString("F2")
                    + " touch=" + touchPos.x.ToString("F0") + "," + touchPos.y.ToString("F0")
                    + " ax=" + (_angleX != null ? _angleX.Value.ToString("F1") : "n/a")
                    + " ay=" + (_angleY != null ? _angleY.Value.ToString("F1") : "n/a"));
            }
                }

        /// <summary>外部模型头/身：按 _headFollow 慢跟随写，前 100ms 限幅，记下写值供松手 0.25s 回正。</summary>
        private void WriteHeadSlow()
        {
            var head = SettingsStore.Current != null ? SettingsStore.Current.headGain : 1f;
            var ramp = _headRamp;
            Set(_angleX, _headFollow.x * 50f * head * ramp);
            Set(_angleY, -_headFollow.y * 24f * head * ramp);
            Set(_angleZ, _headFollow.x * -8f * head * ramp);
            Set(_bodyX, _headFollow.x * 13f * head * ramp);
            Set(_bodyY, -_headFollow.y * 9f * head * ramp);

            _lastAngleX = _headFollow.x * 50f * head * ramp;
            _lastAngleY = -_headFollow.y * 24f * head * ramp;
            _lastAngleZ = _headFollow.x * -8f * head * ramp;
            _lastBodyX = _headFollow.x * 13f * head * ramp;
            _lastBodyY = -_headFollow.y * 9f * head * ramp;
        }

        private void Set(CubismParameter parameter, float value)
        {
            if (parameter != null && _bridge != null)
            {
                _bridge.SetRaw(parameter, value);
            }
        }
    }
}
