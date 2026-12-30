using Live2D.Cubism.Core;
using Live2D.Cubism.Framework;
using UnityEngine;

namespace DeskPet
{
    /// <summary>
    /// 睡意/唤醒：对照 app.js:2538-2620 updateSleepStage + 3370-3405 睡姿覆盖。
    /// awake → drowsy(60s) → dozing(150s) → asleep(240s)；交互时从睡姿过渡到「惊」。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("DeskPet/Pet Sleep")]
    public sealed class PetSleep : MonoBehaviour, ICubismUpdatable
    {
        public static PetSleep Instance { get; private set; }

        private const float DrowsyAfter = 60f;
        private const float DozeAfter = 150f;
        private const float AsleepAfter = 240f;
        private const float AsleepClose = 1.8f;
        private const float WakeIn = 0.42f;
        private const float WakeHold = 0.90f;
        private const float WakeOut = 0.42f;

        [SerializeField]
        private ParamBridge _bridge;

        private CubismModel _model;
        private MouthSync _mouth;
        private bool _modelBound;
        private CubismParameter _eyeL;
        private CubismParameter _eyeR;
        private CubismParameter _mouthForm;
        private CubismParameter _eyeSmile;
        private CubismParameter _angleX;
        private CubismParameter _angleY;
        private CubismParameter _angleZ;
        private CubismParameter _browL;
        private CubismParameter _browR;
        private CubismParameter _browInner;
        private CubismParameter _eyeBallX;
        private CubismParameter _eyeBallY;

        private float _lastInteraction;
        private float _stageEnteredAt;
        private bool _asleepEyeFromSet;
        private float _asleepEyeFromL = 1f;
        private float _asleepEyeFromR = 1f;
        private float _wakeEyeFromL = 0.02f;
        private float _wakeEyeFromR = 0.02f;
        private float _drowsyBlinkAt = -1f;
        private float _drowsyNextBlink;
        private float _zzzAt;
        private bool _waking;
        private float _wakeStart;
        private PetExpressions _expressions;
        private bool _wakeLineSaid;

        public string Stage { get; private set; } = "awake";

        public int ExecutionOrder
        {
            // 睡姿/唤醒要在物理(800)与视线(910)之后写，对照桌面 overlay 最后写入
            get { return 920; }
        }

        public bool NeedsUpdateOnEditing
        {
            get { return false; }
        }

        public bool HasUpdateController { get; set; }

        public bool IsAwake
        {
            get { return Stage == "awake"; }
        }

        public bool IsWaking
        {
            get { return _waking; }
        }

        /// <summary>打盹/熟睡/唤醒中：这一步在写睡姿。</summary>
        public bool ActiveStage
        {
            get { return _waking || Stage == "dozing" || Stage == "asleep"; }
        }

        public string StageLabel
        {
            get
            {
                switch (Stage)
                {
                    case "drowsy": return "犯困";
                    case "dozing": return "打盹";
                    case "asleep": return "熟睡";
                    default: return _waking ? "刚醒" : "清醒";
                }
            }
        }

        private void Awake()
        {
            Instance = this;
            _lastInteraction = Time.unscaledTime;
            _stageEnteredAt = Time.unscaledTime;
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
        }

        public CubismModel BoundModel { get { return _model; } }

        private void Start()
        {
            if (!_modelBound)
            {
                var model = GetComponent<CubismModel>();
                if (model == null)
                {
                    model = GetComponentInChildren<CubismModel>(true);
                }
                BindModel(model);
            }

            if (_model == null)
            {
                return;
            }

            Debug.Log("CI_SLEEP ready stage=" + Stage);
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

        public void NoteInteraction()
        {
            if (_model == null) return;
            _lastInteraction = Time.unscaledTime;

            if (Stage == "dozing" || Stage == "asleep")
            {
                StartWake();
            }
        }

        /// <summary>进入聊天时强制保持清醒并重置睡意计时；关闭聊天后从当前时刻重新累计。</summary>
        public void ForceAwakeForChat()
        {
            _waking = false;
            Stage = "awake";
            _lastInteraction = Time.unscaledTime;
            _stageEnteredAt = Time.unscaledTime;
        }

        public void ForceStage(string stage)
        {
            Stage = stage;
            _stageEnteredAt = Time.unscaledTime;
            _waking = false;
            _asleepEyeFromSet = false;

            // 让 Update 的 idle 计算与强制阶段一致，否则下一帧会被算回 awake
            _lastInteraction = Time.unscaledTime - (stage == "asleep" ? 241f
                : stage == "dozing" ? 151f
                    : stage == "drowsy" ? 61f : 0f);

            if (stage == "asleep")
            {
                _zzzAt = Time.unscaledTime + AsleepClose;
            }

            if ((stage == "dozing" || stage == "asleep") && _expressions != null)
            {
                _expressions.ClearAutoExpression(true);
                _expressions.LogDiagnostics("sleep.force:" + stage);
            }

            Debug.Log("CI_SLEEP force stage=" + Stage + " label=" + StageLabel);
        }

        private float _lastTick;

        private void Update()
        {
            if (_model == null)
            {
                return;
            }

            if (ChatSessionState.Active)
            {
                _lastInteraction = Time.unscaledTime;
                if (Stage != "awake" || _waking)
                {
                    _waking = false;
                    Stage = "awake";
                    _stageEnteredAt = Time.unscaledTime;
                }

                return;
            }

            if (Time.unscaledTime - _lastTick > 2f)
            {
                _lastTick = Time.unscaledTime;
                Debug.Log("CI_SLEEP tick stage=" + Stage + " waking=" + _waking
                    + " touches=" + Input.touchCount);
            }

            if (SettingsPanel.Blocking)
            {
                NoteInteraction();
            }
            else if (Input.touchCount > 0 || Input.GetMouseButton(0)
                || Input.GetMouseButtonDown(0) || Input.anyKeyDown)
            {
                NoteInteraction();
            }

            if (_waking)
            {
                var t = Time.unscaledTime - _wakeStart;
                if (t >= WakeIn + WakeHold + WakeOut)
                {
                    _waking = false;
                    Stage = "awake";
                }

                if (!_wakeLineSaid && t >= 0.9f)
                {
                    _wakeLineSaid = true;
                    Say(PetLines.Pick("wakeLine"));
                }

                return;
            }

            if (SettingsPanel.Blocking)
            {
                return;
            }

            var idle = Time.unscaledTime - _lastInteraction;
            var next = idle >= AsleepAfter ? "asleep"
                : (idle >= DozeAfter ? "dozing"
                    : (idle >= DrowsyAfter ? "drowsy" : "awake"));

            if (next == Stage)
            {
                return;
            }

            Stage = next;
            _stageEnteredAt = Time.unscaledTime;

            switch (next)
            {
                case "drowsy":
                    Say(PetLines.Pick("sleepYawn"));
                    break;
                case "dozing":
                    if (_expressions != null)
                    {
                        _expressions.ClearAutoExpression(true);
                        _expressions.LogDiagnostics("sleep.enter:dozing");
                    }
                    Say("……");
                    break;
                case "asleep":
                    if (_expressions != null)
                    {
                        _expressions.ClearAutoExpression(true);
                        _expressions.LogDiagnostics("sleep.enter:asleep");
                    }
                    _asleepEyeFromSet = false;
                    _zzzAt = Time.unscaledTime + AsleepClose;
                    break;
            }

            Debug.Log("CI_SLEEP stage=" + Stage + " idle=" + idle.ToString("F1"));
        }

        /// <summary>M3 ModelHost 重绑：重找睡眠/唤醒涉及的参数。</summary>
        public void BindModel(CubismModel model)
        {
            _model = model;
            _modelBound = true;
            _bridge = GetComponent<ParamBridge>();
            if (_bridge == null) _bridge = GetComponentInParent<ParamBridge>();
            _expressions = GetComponent<PetExpressions>();
            if (_expressions == null) _expressions = GetComponentInParent<PetExpressions>();
            _eyeL = null;
            _eyeR = null;
            _mouthForm = null;
            _eyeSmile = null;
            _angleX = null;
            _angleY = null;
            _angleZ = null;
            _browL = null;
            _browR = null;
            _browInner = null;
            _eyeBallX = null;
            _eyeBallY = null;
            _waking = false;
            _wakeStart = 0f;
            _wakeLineSaid = false;
            _asleepEyeFromSet = false;
            if (_model == null)
            {
                Stage = "awake";
                _lastInteraction = Time.unscaledTime;
                _stageEnteredAt = Time.unscaledTime;
                _drowsyBlinkAt = -1f;
                _zzzAt = 0f;
                return;
            }
            _eyeL = Find("ParamEyeLOpen");
            _eyeR = Find("ParamEyeROpen");
            _mouthForm = Find("ParamMouthForm");
            _eyeSmile = Find("EyeSmile");
            _angleX = Find("ParamAngleX");
            _angleY = Find("ParamAngleY");
            _angleZ = Find("ParamAngleZ");
            _browL = Find("ParamBrowLY");
            _browR = Find("ParamBrowRY");
            _browInner = Find("BrowInnerUp");
            _eyeBallX = Find("ParamEyeBallX");
            _eyeBallY = Find("ParamEyeBallY");
        }

        private void StartWake()
        {
            _wakeEyeFromL = _eyeL != null ? Mathf.Clamp01(_eyeL.Value) : 0.02f;
            _wakeEyeFromR = _eyeR != null ? Mathf.Clamp01(_eyeR.Value) : 0.02f;
            _waking = true;
            _wakeStart = Time.unscaledTime;
            _wakeLineSaid = false;
            Stage = "awake";
            Debug.Log("CI_SLEEP wake");
        }

        public void OnLateUpdate()
        {
            // P0-1：写入统一由 PetFinalApply 调度
        }

        public void ApplyFrame()
        {
            if (_model == null)
            {
                return;
            }

            if (_waking)
            {
                var t = Time.unscaledTime - _wakeStart;
                var eyeWeight = t < WakeIn
                    ? Mathf.SmoothStep(0f, 1f, t / WakeIn)
                    : 1f;
                var bodyWeight = t < WakeIn
                    ? Mathf.SmoothStep(0f, 1f, t / WakeIn)
                    : (t < WakeIn + WakeHold ? 1f : 1f - Mathf.SmoothStep(0f, 1f,
                        (t - WakeIn - WakeHold) / WakeOut));

                // 唤醒结束时眼睛必须停在睁开值；桌面 wakeTargetPose EyeOpen=1
                Set(_eyeL, Mathf.Lerp(_wakeEyeFromL, 1f, eyeWeight));
                Set(_eyeR, Mathf.Lerp(_wakeEyeFromR, 1f, eyeWeight));
                Set(_mouthForm, Mathf.Lerp(0.08f, -0.15f, bodyWeight));
                Set(_eyeSmile, 0f);
                Set(_browL, Mathf.Lerp(0f, 0.45f, bodyWeight));
                Set(_browR, Mathf.Lerp(0f, 0.45f, bodyWeight));
                Set(_browInner, Mathf.Lerp(0f, 0.5f, bodyWeight));
                Set(_eyeBallX, 0f);
                Set(_eyeBallY, 0f);
                Set(_angleX, 0f);
                Set(_angleY, Mathf.Lerp(-11f, 0f, bodyWeight));
                Set(_angleZ, Mathf.Lerp(3.5f, 0f, bodyWeight));
                return;
            }

            if (Stage == "awake")
            {
                return;
            }

            if (Stage == "asleep")
            {
                if (!_asleepEyeFromSet)
                {
                    _asleepEyeFromSet = true;
                    _asleepEyeFromL = _eyeL != null ? Mathf.Clamp01(_eyeL.Value) : 1f;
                    _asleepEyeFromR = _eyeR != null ? Mathf.Clamp01(_eyeR.Value) : 1f;
                }

                var close = Mathf.SmoothStep(0f, 1f,
                    Mathf.Clamp01((Time.unscaledTime - _stageEnteredAt) / AsleepClose));
                Set(_eyeL, Mathf.Lerp(_asleepEyeFromL, 0.02f, close));
                Set(_eyeR, Mathf.Lerp(_asleepEyeFromR, 0.02f, close));
                Set(_mouthForm, 0.08f);
                Set(_eyeSmile, 0f);
                Set(_angleX, 0f);
                Set(_angleY, -11f);
                Set(_angleZ, 3.5f);

                if (Time.unscaledTime >= _zzzAt)
                {
                    _zzzAt = Time.unscaledTime + 9f;
                    Say(PetLines.Pick("sleepZzz"));
                }

                return;
            }

            if (Stage == "dozing")
            {
                // 半眯眼去掉：dozing 不写眼睑，保持正常眨眼/自然眼；
                var nod = Mathf.Sin(Time.unscaledTime * 1.7f) * 1.8f;
                Set(_mouthForm, 0.05f);
                Set(_eyeSmile, 0f);
                Set(_angleX, 0f);
                Set(_angleY, -7f + nod);
                Set(_angleZ, 2f);
                return;
            }

            if (Stage == "drowsy")
            {
                if (_drowsyBlinkAt < 0f && Time.unscaledTime >= _drowsyNextBlink)
                {
                    _drowsyBlinkAt = Time.unscaledTime;
                    _drowsyNextBlink = Time.unscaledTime + 2.2f + Random.value * 2.2f;
                }

                if (_drowsyBlinkAt >= 0f)
                {
                    var t = Time.unscaledTime - _drowsyBlinkAt;
                    var shape = 1f;
                    if (t < 0.26f)
                    {
                        shape = 1f - t / 0.26f;
                    }
                    else if (t < 0.42f)
                    {
                        shape = 0.02f;
                    }
                    else if (t < 1.1f)
                    {
                        shape = Mathf.Min(1f, (t - 0.42f) / 0.68f);
                    }
                    else
                    {
                        _drowsyBlinkAt = -1f;
                    }

                    if (shape < 0.98f)
                    {
                        Set(_eyeL, shape);
                        Set(_eyeR, shape);
                    }
                }
            }
                }

        private void Say(string line)
        {
            if (string.IsNullOrEmpty(line))
            {
                return;
            }

            if (_mouth == null)
            {
                _mouth = GetComponent<MouthSync>();
                if (_mouth == null) _mouth = GetComponentInChildren<MouthSync>(true);
            }

            var settings = SettingsStore.Current;
            var rate = _mouth != null
                ? _mouth.Rate
                : (settings != null ? settings.mouthRate : SpeechTiming.DefaultRate);
            var seconds = SpeechTiming.SecondsForText(line, rate);
            if (_mouth != null)
            {
                _mouth.Speak(line, seconds);
            }

            var bubble = GetComponent<PetBubble>();
            if (bubble == null)
            {
                bubble = GetComponentInChildren<PetBubble>(true);
            }

            if (bubble == null)
            {
                bubble = Object.FindObjectOfType<PetBubble>();
            }

            if (bubble != null)
            {
                bubble.Show(line, seconds);
            }

            Debug.Log("CI_SLEEP say line=[" + line + "] seconds=" + seconds.ToString("F2"));
        }

        private void Set(CubismParameter parameter, float value)
        {
            if (parameter != null)
            {
                if (_bridge != null)
                {
                    _bridge.SetRaw(parameter, value);
                }
            }
        }
    }
}
