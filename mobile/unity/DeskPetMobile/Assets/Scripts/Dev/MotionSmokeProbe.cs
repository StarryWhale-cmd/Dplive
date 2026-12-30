#if DEVELOPMENT_BUILD
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DeskPet.Import;
using Live2D.Cubism.Core;
using Live2D.Cubism.Framework.Motion;
using Live2D.Cubism.Framework.MotionFade;
using UnityEngine;

namespace DeskPet.Dev
{
    /// <summary>
    /// M5 方案2 Dev 真机冒烟探针（仅 Development 构建，probe_motion_smoke 触发）：
    /// 大肥鱼 IDLE、手动脱捕/回 IDLE、切回内置/再切外部、物理四项、表情/睡眠/视线。
    /// </summary>
    [DefaultExecutionOrder(20010)]
    public sealed class MotionSmokeProbe : MonoBehaviour
    {
        private const string TriggerFile = "probe_motion_smoke";
        private const string ResultFile = "motion-smoke-result.txt";
        private const string ExtraActionName = "脱捕";

        private sealed class Tracker
        {
            public string Id;
            public CubismParameter Param;
            public float Base;
            public float Min;
            public float Max;
            public bool HasBase;
            public bool Nan;

            public void ResetBase()
            {
                if (Param == null) return;
                Base = Param.Value;
                Min = Base;
                Max = Base;
                HasBase = true;
            }

            public void Sample()
            {
                if (Param == null) return;
                var v = Param.Value;
                if (float.IsNaN(v) || float.IsInfinity(v)) Nan = true;
                if (!HasBase)
                {
                    Base = v;
                    Min = v;
                    Max = v;
                    HasBase = true;
                    return;
                }
                if (v < Min) Min = v;
                if (v > Max) Max = v;
            }

            public float Range
            {
                get { return HasBase ? Max - Min : 0f; }
            }
        }

        private ModelHost _host;
        private PetIdleMotion _motion;
        private PetGaze _gaze;
        private PetSleep _sleep;
        private PetExpressions _expressions;
        private CubismModel _model;
        private RuntimeMotionBinding _binding;
        private RuntimeMotionSampler _sampler;
        private string _modelId = string.Empty;
        private string _firstError = string.Empty;
        private readonly List<string> _errors = new List<string>();
        private readonly List<Tracker> _idleTrackers = new List<Tracker>();
        private readonly List<Tracker> _extraTrackers = new List<Tracker>();
        private readonly List<Tracker> _physicsTrackers = new List<Tracker>();
        private readonly Dictionary<string, float> _reads = new Dictionary<string, float>();
        private bool _active;
        private bool _done;
        private float _startAt;
        private float _phaseAt;
        private int _phase;
        private bool _midLogged;
        private bool _endLogged;
        private bool _sleepAsleepLogged;
        private bool _gazeLogged;
        private bool _builtinLogged;
        private float _idleRange;
        private float _extraRange;
        private float _extraPhysicsRange;
        private float _backIdleRange;
        private float _reswitchRange;
        private float _gazePhysicsRange;
        private float _exprKey7Max;
        private float _sleepAsleepEye = -1f;
        private float _sleepWakeEye = -1f;
        private float _gazeAngleX;
        private float _gazeEyeX;
        private bool _extraHold;
        private bool _backIdleOk;
        private bool _reswitchOk;
        private bool _featureExprOk;
        private bool _featureSleepOk;
        private bool _featureGazeOk;
        private int _fadeLayersMid = -1;
        private bool _fadeIsFadingMid;
        private bool _fadeIsFadingEnd;
        private int _fadeLayersEnd = -1;
        private bool _idleUpperOk;
        private bool _extraUpperOk;
        private bool _anyNan;
        private bool _startLogged;
        private bool _switchOk;
        private bool _builtinClean;
        private bool _structureOk;
        private bool _reswitchStarted;
        private readonly StringBuilder _result = new StringBuilder();

        private void Start()
        {
            var path = Path.Combine(Application.persistentDataPath, TriggerFile);
            if (!File.Exists(path))
            {
                enabled = false;
                return;
            }

            string command;
            try
            {
                command = File.ReadAllText(path).Trim();
                File.Delete(path);
            }
            catch (Exception e)
            {
                command = string.Empty;
                Debug.LogWarning("CI_M5_SMOKE trigger read fail " + e.GetType().Name);
            }

            var colon = command.IndexOf(':');
            _modelId = colon >= 0 && colon + 1 < command.Length
                ? command.Substring(colon + 1).Trim() : command;

            _host = GetComponent<ModelHost>();
            _motion = GetComponent<PetIdleMotion>();
            _gaze = GetComponent<PetGaze>();
            _sleep = GetComponent<PetSleep>();
            _expressions = GetComponent<PetExpressions>();
            _active = _host != null;
            _startAt = Time.unscaledTime;
            Application.logMessageReceived += OnLog;
            var idleActions = GetComponent<PetIdleActions>();
            if (idleActions != null) idleActions.enabled = false;
            Debug.Log("CI_M5_SMOKE armed modelId=" + _modelId + " host=" + (_host != null)
                + " motion=" + (_motion != null));
        }

        private void OnDestroy()
        {
            Application.logMessageReceived -= OnLog;
        }

        private void OnLog(string condition, string stackTrace, LogType type)
        {
            if (_done) return;
            if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
            _errors.Add(condition);
            if (string.IsNullOrEmpty(_firstError)) _firstError = condition;
        }

        private void BeginPhase(int phase)
        {
            _phase = phase;
            _phaseAt = 0f;
        }

        private void Update()
        {
            if (!_active || _done) return;
            var now = Time.unscaledTime;
            if (_phase == 0 && now - _startAt >= 1.5f)
            {
                BeginPhase(1);
                _switchOk = _host.SwitchTo(_modelId);
                Debug.Log("CI_M5_SMOKE_SWITCH id=" + _modelId + " ok=" + _switchOk
                    + " error=" + _host.LastError);
                if (!_switchOk)
                {
                    Finish("switchFailed");
                    return;
                }
            }

            if (_phase == 1)
            {
                if (_phaseAt <= 0f) _phaseAt = now;
                if (now - _phaseAt > 15f)
                {
                    Finish("loadTimeout");
                    return;
                }
                if (!_host.IsExternalLoaded || _host.CurrentModel == null) return;
                var data = _host.CurrentMotionData;
                if (data == null || _motion == null || _motion.RuntimeSampler == null) return;
                _model = _host.CurrentModel;
                _binding = _model.GetComponent<RuntimeMotionBinding>();
                _sampler = _motion.RuntimeSampler;
                var controller = _model.GetComponent<CubismMotionController>();
                var fade = _model.GetComponent<CubismFadeController>();
                _structureOk = controller == null && fade != null && fade.CubismFadeMotionList == null
                    && _binding != null && _binding.Data == data;
                BuildTrackers(_idleTrackers, new[] { "ShockR", "ShockL", "SweatBurst1", "Param11" });
                BuildTrackers(_extraTrackers, new[]
                {
                    "key3", "key8", "AngleX", "AngleY", "AngleZ", "PositionX", "PositionZ",
                    "ParamEyeLOpen", "ParamMouthOpenY"
                });
                BuildTrackers(_physicsTrackers, new[]
                {
                    "SideHairX1", "SideHairX2", "FrontHairX1", "FrontHairX2", "SkirtX1", "SkirtX2",
                    "Param_Angle_Rotation86", "Param_Angle_Rotation88"
                });
                Debug.Log("CI_M5_SMOKE_START id=" + _host.CurrentId
                    + " actions=" + data.Count
                    + " real=" + data.RealCount
                    + " idleFirst=" + data.NameAt(data.IdleIndex)
                    + " realIdle=" + data.HasRealIdle
                    + " syntheticIdle=" + data.SyntheticIdle
                    + " binding=" + (_binding != null)
                    + " sampler=" + (_sampler != null)
                    + " controllerNull=" + (controller == null)
                    + " fadeListNull=" + (fade != null && fade.CubismFadeMotionList == null)
                    + " motionCount=" + _motion.ActionCount
                    + " current=" + _motion.CurrentAction
                    + " playing=" + _motion.IsPlaying
                    + " physicsTrackers=" + _physicsTrackers.Count);
                _startLogged = true;
                foreach (var t in _idleTrackers) t.ResetBase();
                foreach (var t in _physicsTrackers) t.ResetBase();
                BeginPhase(2);
                return;
            }

            if (_phase == 2)
            {
                if (_phaseAt <= 0f) _phaseAt = now;
                Sample(_idleTrackers);
                Sample(_physicsTrackers);
                if (now - _phaseAt < 2.0f) return;
                _idleRange = MaxRange(_idleTrackers);
                _idleUpperOk = _motion.CurrentAction == "IDLE" && _motion.IsPlaying;
                _anyNan |= AnyNan(_idleTrackers) || AnyNan(_physicsTrackers);
                Debug.Log("CI_M5_SMOKE_IDLE range=" + _idleRange.ToString("F4")
                    + " physicsRange=" + MaxRange(_physicsTrackers).ToString("F5")
                    + " current=" + _motion.CurrentAction + " playing=" + _motion.IsPlaying
                    + " layers=" + _sampler.ActiveLayerCount + " nan=" + _anyNan
                    + " errors=" + _errors.Count);
                WriteResult("idle");
                foreach (var t in _extraTrackers) t.ResetBase();
                foreach (var t in _physicsTrackers) t.ResetBase();
                _motion.PlayAction(ExtraActionName);
                Debug.Log("CI_M5_SMOKE_PLAY_EXTRA current=" + _motion.CurrentAction
                    + " playing=" + _motion.IsPlaying
                    + " fade=" + _sampler.IsFading
                    + " layers=" + _sampler.ActiveLayerCount);
                BeginPhase(3);
                return;
            }

            if (_phase == 3)
            {
                if (_phaseAt <= 0f) _phaseAt = now;
                var elapsed = now - _phaseAt;
                Sample(_extraTrackers);
                Sample(_physicsTrackers);
                if (!_midLogged && elapsed >= 0.35f)
                {
                    _midLogged = true;
                    _fadeLayersMid = _sampler.ActiveLayerCount;
                    _fadeIsFadingMid = _sampler.IsFading;
                    Debug.Log("CI_M5_SMOKE_FADE_MID t=" + elapsed.ToString("F2")
                        + " layers=" + _fadeLayersMid + " fading=" + _fadeIsFadingMid);
                }
                if (!_endLogged && elapsed >= 1.4f)
                {
                    _endLogged = true;
                    _fadeLayersEnd = _sampler.ActiveLayerCount;
                    _fadeIsFadingEnd = _sampler.IsFading;
                    Debug.Log("CI_M5_SMOKE_FADE_END t=" + elapsed.ToString("F2")
                        + " layers=" + _fadeLayersEnd + " fading=" + _fadeIsFadingEnd);
                }
                if (elapsed > 17f)
                {
                    Finish("extraTimeout");
                    return;
                }
                if (_motion.IsHoldingPose && !_motion.IsPlaying)
                {
                    _extraHold = true;
                    _extraRange = MaxRange(_extraTrackers);
                    _extraPhysicsRange = MaxRange(_physicsTrackers);
                    _extraUpperOk = _motion.CurrentAction == ExtraActionName;
                    _anyNan |= AnyNan(_extraTrackers) || AnyNan(_physicsTrackers);
                    Debug.Log("CI_M5_SMOKE_EXTRA hold=True range=" + _extraRange.ToString("F4")
                        + " physicsRange=" + _extraPhysicsRange.ToString("F5")
                        + " current=" + _motion.CurrentAction
                        + " layers=" + _sampler.ActiveLayerCount
                        + " nan=" + _anyNan + " errors=" + _errors.Count);
                    WriteResult("extra");
                    foreach (var t in _idleTrackers) t.ResetBase();
                    _motion.PlayIdle();
                    Debug.Log("CI_M5_SMOKE_PLAY_IDLE current=" + _motion.CurrentAction
                        + " playing=" + _motion.IsPlaying + " fade=" + _sampler.IsFading
                        + " layers=" + _sampler.ActiveLayerCount);
                    BeginPhase(4);
                }
                return;
            }

            if (_phase == 4)
            {
                if (_phaseAt <= 0f) _phaseAt = now;
                Sample(_idleTrackers);
                if (now - _phaseAt < 1.4f) return;
                _backIdleRange = MaxRange(_idleTrackers);
                _backIdleOk = _motion.CurrentAction == "IDLE" && _motion.IsPlaying
                    && !_motion.IsHoldingPose && !_sampler.IsFading && _backIdleRange > 0.01f;
                _anyNan |= AnyNan(_idleTrackers);
                Debug.Log("CI_M5_SMOKE_BACK_IDLE current=" + _motion.CurrentAction
                    + " playing=" + _motion.IsPlaying
                    + " holding=" + _motion.IsHoldingPose
                    + " layers=" + _sampler.ActiveLayerCount
                    + " fading=" + _sampler.IsFading
                    + " range=" + _backIdleRange.ToString("F4")
                    + " ok=" + _backIdleOk + " errors=" + _errors.Count);
                WriteResult("backIdle");
                if (_expressions != null)
                {
                    _expressions.Flash("脸红", 0.8f);
                    var key7 = _model.Parameters.FindById("key7");
                    if (key7 != null) _reads["key7"] = key7.Value;
                }
                BeginPhase(5);
                return;
            }

            if (_phase == 5)
            {
                if (_phaseAt <= 0f)
                {
                    _phaseAt = now;
                    _exprKey7Max = 0f;
                }
                var key7 = _model.Parameters.FindById("key7");
                if (key7 != null) _exprKey7Max = Mathf.Max(_exprKey7Max, key7.Value);
                if (now - _phaseAt < 0.45f) return;
                _featureExprOk = _expressions != null && _expressions.Count == 23
                    && _exprKey7Max > 0.2f;
                Debug.Log("CI_M5_SMOKE_EXPR count=" + (_expressions != null ? _expressions.Count : -1)
                    + " key7Max=" + _exprKey7Max.ToString("F3") + " ok=" + _featureExprOk);
                if (_expressions != null) _expressions.CancelFlash();
                if (_sleep != null) _sleep.ForceStage("asleep");
                BeginPhase(6);
                return;
            }

            if (_phase == 6)
            {
                if (_phaseAt <= 0f) _phaseAt = now;
                if (!_sleepAsleepLogged && now - _phaseAt >= 2.1f)
                {
                    _sleepAsleepLogged = true;
                    var eyeL = _model.Parameters.FindById("ParamEyeLOpen");
                    _sleepAsleepEye = eyeL != null ? eyeL.Value : -1f;
                    Debug.Log("CI_M5_SMOKE_SLEEP asleep stage=" + (_sleep != null ? _sleep.Stage : "?")
                        + " eyeL=" + _sleepAsleepEye.ToString("F3"));
                    if (_sleep != null) _sleep.NoteInteraction();
                }
                if (_sleepAsleepLogged && now - _phaseAt >= 4.1f)
                {
                    var eyeL = _model.Parameters.FindById("ParamEyeLOpen");
                    _sleepWakeEye = eyeL != null ? eyeL.Value : -1f;
                    _featureSleepOk = _sleepAsleepEye >= 0f && _sleepAsleepEye < 0.2f
                        && _sleepWakeEye > 0.7f;
                    Debug.Log("CI_M5_SMOKE_SLEEP wake stage=" + (_sleep != null ? _sleep.Stage : "?")
                        + " eyeL=" + _sleepWakeEye.ToString("F3") + " ok=" + _featureSleepOk);
                    if (_sleep != null) _sleep.ForceStage("awake");
                    foreach (var t in _physicsTrackers) t.ResetBase();
                    if (_gaze != null) _gaze.SetGazeForTest(new Vector2(0.8f, 0.4f));
                    BeginPhase(7);
                }
                return;
            }

            if (_phase == 7)
            {
                if (_phaseAt <= 0f) _phaseAt = now;
                foreach (var t in _physicsTrackers) t.Sample();
                if (!_gazeLogged && now - _phaseAt >= 0.9f)
                {
                    _gazeLogged = true;
                    var angleX = _model.Parameters.FindById("ParamAngleX");
                    var eyeX = _model.Parameters.FindById("ParamEyeBallX");
                    _gazeAngleX = angleX != null ? angleX.Value : 0f;
                    _gazeEyeX = eyeX != null ? eyeX.Value : 0f;
                    _gazePhysicsRange = MaxRange(_physicsTrackers);
                    _featureGazeOk = Mathf.Abs(_gazeEyeX) > 0.2f
                        || Mathf.Abs(_gazeAngleX) > 1f;
                    Debug.Log("CI_M5_SMOKE_GAZE angleX=" + _gazeAngleX.ToString("F2")
                        + " eyeX=" + _gazeEyeX.ToString("F3")
                        + " physicsRange=" + _gazePhysicsRange.ToString("F5")
                        + " ok=" + _featureGazeOk);
                    if (_gaze != null) _gaze.SetGazeForTest(Vector2.zero);
                }
                if (now - _phaseAt < 1.5f) return;
                _host.SwitchToBuiltIn();
                Debug.Log("CI_M5_SMOKE_SWITCH_BACK id=" + _host.CurrentId
                    + " motionData=" + (_host.CurrentMotionData != null)
                    + " sampler=" + (_motion.RuntimeSampler != null)
                    + " actions=" + _motion.ActionCount);
                BeginPhase(8);
                return;
            }

            if (_phase == 8)
            {
                if (_phaseAt <= 0f) _phaseAt = now;
                if (now - _phaseAt < 0.5f) return;
                _builtinLogged = true;
                _builtinClean = _host.CurrentMotionData == null && _motion.RuntimeSampler == null
                    && !_host.IsExternalLoaded;
                var ok = _host.SwitchTo(_modelId);
                Debug.Log("CI_M5_SMOKE_SWITCH_FORWARD ok=" + ok + " id=" + _host.CurrentId
                    + " builtinClean=" + _builtinClean);
                if (!ok)
                {
                    Finish("reswitchFailed");
                    return;
                }
                BeginPhase(9);
                return;
            }

            if (_phase == 9)
            {
                if (_phaseAt <= 0f) _phaseAt = now;
                if (now - _phaseAt > 12f)
                {
                    Finish("reswitchTimeout");
                    return;
                }
                if (!_host.IsExternalLoaded || _host.CurrentMotionData == null
                    || _motion.RuntimeSampler == null) return;
                if (!_reswitchStarted)
                {
                    _reswitchStarted = true;
                    foreach (var t in _idleTrackers) t.ResetBase();
                    Debug.Log("CI_M5_SMOKE_RESWITCH_START data=" + _host.CurrentMotionData.Count
                        + " sampler=" + (_motion.RuntimeSampler != null)
                        + " current=" + _motion.CurrentAction + " playing=" + _motion.IsPlaying);
                }
                Sample(_idleTrackers);
                _reswitchRange = Mathf.Max(_reswitchRange, MaxRange(_idleTrackers));
                if (now - _phaseAt < 1.6f) return;
                _reswitchOk = _host.CurrentMotionData != null && _motion.RuntimeSampler != null
                    && _motion.CurrentAction == "IDLE" && _motion.IsPlaying
                    && _reswitchRange > 0.01f;
                _anyNan |= AnyNan(_idleTrackers);
                Debug.Log("CI_M5_SMOKE_RESWITCH range=" + _reswitchRange.ToString("F4")
                    + " ok=" + _reswitchOk + " errors=" + _errors.Count);
                Evaluate();
                Finish("done");
            }
        }

        private void Evaluate()
        {
            var fadeOk = _fadeIsFadingMid && _fadeLayersMid == 2
                && !_fadeIsFadingEnd && _fadeLayersEnd == 1;
            var physicsOk = _extraPhysicsRange > 0.0001f || _gazePhysicsRange > 0.0001f;
            var ok = _switchOk && _startLogged && _structureOk
                && _idleRange > 0.01f && _idleUpperOk
                && _extraRange > 0.01f && _extraUpperOk
                && fadeOk && _extraHold && _backIdleOk
                && _featureExprOk && _featureSleepOk && _featureGazeOk
                && _builtinLogged && _builtinClean && _reswitchOk
                && physicsOk && !_anyNan && _errors.Count == 0;
            Debug.Log("CI_M5_SMOKE_RESULT ok=" + ok
                + " structure=" + _structureOk
                + " idle=" + _idleRange.ToString("F4") + "/" + _idleUpperOk
                + " extra=" + _extraRange.ToString("F4") + "/" + _extraUpperOk
                + " physics=" + _extraPhysicsRange.ToString("F5")
                + " gazePhys=" + _gazePhysicsRange.ToString("F5")
                + " fade=" + _fadeIsFadingMid + "/" + _fadeLayersMid + "->"
                + _fadeIsFadingEnd + "/" + _fadeLayersEnd
                + " hold=" + _extraHold + " backIdle=" + _backIdleOk
                + "/" + _backIdleRange.ToString("F4")
                + " expr=" + _featureExprOk + "/" + _exprKey7Max.ToString("F2")
                + " sleep=" + _featureSleepOk + "/" + _sleepAsleepEye.ToString("F2")
                + "->" + _sleepWakeEye.ToString("F2")
                + " gaze=" + _featureGazeOk + "/" + _gazeAngleX.ToString("F2")
                + " builtinClean=" + _builtinClean
                + " reswitch=" + _reswitchOk + "/" + _reswitchRange.ToString("F4")
                + " nan=" + _anyNan
                + " errors=" + _errors.Count
                + (string.IsNullOrEmpty(_firstError) ? string.Empty : " firstError=" + _firstError));
        }

        private void Sample(List<Tracker> list)
        {
            for (var i = 0; i < list.Count; i++) list[i].Sample();
        }

        private static float MaxRange(List<Tracker> list)
        {
            var max = 0f;
            for (var i = 0; i < list.Count; i++)
            {
                if (list[i].Range > max) max = list[i].Range;
            }
            return max;
        }

        private static bool AnyNan(List<Tracker> list)
        {
            for (var i = 0; i < list.Count; i++)
            {
                if (list[i].Nan) return true;
            }
            return false;
        }

        private void BuildTrackers(List<Tracker> list, string[] ids)
        {
            if (_model == null) return;
            foreach (var id in ids)
            {
                var p = _model.Parameters.FindById(id);
                if (p == null) continue;
                list.Add(new Tracker { Id = id, Param = p });
            }
        }

        private string TrackerLine(List<Tracker> list)
        {
            var sb = new StringBuilder();
            foreach (var t in list)
            {
                if (sb.Length > 0) sb.Append(" ");
                sb.Append(t.Id).Append("=").Append(t.Base.ToString("F3"))
                    .Append("[").Append(t.Min.ToString("F3"))
                    .Append("..").Append(t.Max.ToString("F3")).Append("]");
            }
            return sb.ToString();
        }

        private void WriteResult(string stage)
        {
            var sb = new StringBuilder();
            sb.AppendLine("stage=" + stage + " id=" + (_host != null ? _host.CurrentId : "?"));
            sb.AppendLine("structure=" + _structureOk + " idle=" + _idleRange.ToString("F4")
                + " extra=" + _extraRange.ToString("F4")
                + " extraPhys=" + _extraPhysicsRange.ToString("F5")
                + " gazePhys=" + _gazePhysicsRange.ToString("F5"));
            sb.AppendLine("fade=" + _fadeIsFadingMid + "/" + _fadeLayersMid + "->"
                + _fadeIsFadingEnd + "/" + _fadeLayersEnd
                + " hold=" + _extraHold
                + " backIdle=" + _backIdleOk + "/" + _backIdleRange.ToString("F4"));
            sb.AppendLine("expr=" + _featureExprOk + " sleep=" + _featureSleepOk
                + " gaze=" + _featureGazeOk
                + " builtinClean=" + _builtinClean
                + " reswitch=" + _reswitchOk + "/" + _reswitchRange.ToString("F4"));
            sb.AppendLine("nan=" + _anyNan + " errors=" + _errors.Count
                + " firstError=" + _firstError);
            sb.AppendLine("idleTrackers: " + TrackerLine(_idleTrackers));
            sb.AppendLine("extraTrackers: " + TrackerLine(_extraTrackers));
            sb.AppendLine("physicsTrackers: " + TrackerLine(_physicsTrackers));
            try
            {
                File.WriteAllText(Path.Combine(Application.persistentDataPath, ResultFile),
                    sb.ToString(), new UTF8Encoding(false));
            }
            catch (Exception e)
            {
                Debug.LogWarning("CI_M5_SMOKE result write fail " + e.GetType().Name);
            }
        }

        private void Finish(string reason)
        {
            if (_done) return;
            _done = true;
            WriteResult("done:" + reason);
            Debug.Log("CI_M5_SMOKE_DONE reason=" + reason + " errors=" + _errors.Count);
            enabled = false;
        }
    }
}
#endif
