#if DEVELOPMENT_BUILD
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using DeskPet.Import;
using Live2D.Cubism.Core;
using Live2D.Cubism.Framework;
using Live2D.Cubism.Framework.Expression;
using Live2D.Cubism.Framework.Motion;
using Live2D.Cubism.Framework.MotionFade;
using Live2D.Cubism.Framework.Physics;
using Live2D.Cubism.Framework.Pose;
using Live2D.Cubism.Rendering;
using UnityEngine;
using UnityEngine.UI;

namespace DeskPet.Dev
{
    /// <summary>
    /// M5 P1-6 验收探针（Dev/Release 均编译；仅 persistentDataPath/probe_m5_accept 存在时启用）：
    /// 命令 release：导入大肥鱼/薇薇安/无动作包并跑动作+物理/表情/睡眠/视线/切模型/删除 active；
    /// 命令 builtin：Dev 内置 8 动作回归；命令 status：重启 active 状态读数。
    /// </summary>
    [DefaultExecutionOrder(20011)]
    public sealed class M5AcceptanceProbe : MonoBehaviour
    {
        private const string TriggerFile = "probe_m5_accept";
        private const string ResultFile = "motion-accept-result.txt";
        private const string StageFile = "motion-accept-stage.txt";
        private const string ExtraAction = "脱捕";
        private static readonly string[] IdleIds = { "ShockR", "ShockL", "SweatBurst1", "Param11" };
        private static readonly string[] PhysicsIds =
        {
            "SideHairX1", "SideHairX2", "FrontHairX1", "FrontHairX2",
            "SkirtX1", "SkirtX2", "Param_Angle_Rotation86", "Param_Angle_Rotation88"
        };
        private static readonly string[] ExtraIds =
        {
            "key3", "key8", "AngleX", "AngleY", "AngleZ", "PositionX", "PositionZ",
            "ParamEyeLOpen", "ParamMouthOpenY", "ParamAngleX", "ParamEyeBallX",
            "Param141", "Param142", "Param143", "Param145", "Param146",
            "ParamBreath", "ParamBodyAngleX"
        };
        private static readonly string[] VivianPhysicsIds =
        {
            "Param", "Param2", "Param3", "Param4", "Param5", "Param6", "Param13", "Param14"
        };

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

            public float Range { get { return HasBase ? Max - Min : 0f; } }
        }

        private ModelHost _host;
        private PetIdleMotion _motion;
        private PetGaze _gaze;
        private PetSleep _sleep;
        private PetExpressions _expressions;
        private ParamBridge _bridge;
        private MouthSync _mouth;
        private PetPresetRunner _presetRunner;
        private SettingsPanel _settings;
        private string _command = string.Empty;
        private string _firstError = string.Empty;
        private readonly List<string> _errors = new List<string>();
        private readonly List<string> _failures = new List<string>();
        private readonly List<string> _summary = new List<string>();
        private readonly List<Tracker> _trackers = new List<Tracker>();
        private bool _done;
        private bool _anyNan;

        private void Start()
        {
            var path = Path.Combine(Application.persistentDataPath, TriggerFile);
            if (!File.Exists(path))
            {
                enabled = false;
                return;
            }

            try
            {
                _command = File.ReadAllText(path).Trim();
                File.Delete(path);
            }
            catch (Exception e)
            {
                Debug.LogWarning("CI_M5_ACCEPT trigger fail " + e.GetType().Name);
                enabled = false;
                return;
            }

            _host = GetComponent<ModelHost>();
            _motion = GetComponent<PetIdleMotion>();
            _gaze = GetComponent<PetGaze>();
            _sleep = GetComponent<PetSleep>();
            _expressions = GetComponent<PetExpressions>();
            _settings = FindObjectOfType<SettingsPanel>();
            var idleActions = FindObjectOfType<PetIdleActions>();
            if (idleActions != null) idleActions.enabled = false;
            Application.logMessageReceived += OnLog;
            Debug.Log("CI_M5_ACCEPT armed cmd=" + _command + " host=" + (_host != null)
                + " motion=" + (_motion != null) + " panel=" + (_settings != null)
                + " builtin=" + (_host != null && _host.HasBuiltInModel));
            if (_host == null || _motion == null)
            {
                _failures.Add("components");
                Finish();
                return;
            }
            StartCoroutine(Run());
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

        private void Update()
        {
            if (_trackers.Count == 0) return;
            for (var i = 0; i < _trackers.Count; i++) _trackers[i].Sample();
        }

        private IEnumerator Run()
        {
            yield return WaitReal(1.5f);
            if (_command == "status")
            {
                yield return RunStatus();
            }
            else if (_command == "builtin")
            {
                yield return RunBuiltin();
            }
            else if (_command == "m6")
            {
                yield return RunM6();
            }
            else if (_command == "m6ui")
            {
                yield return RunM6Ui();
            }
            else if (_command == "m6tune")
            {
                yield return RunM6Tune();
            }
            else if (_command == "m6pixels")
            {
                yield return RunM6Pixels();
            }
            else if (_command == "m6sleep")
            {
                yield return RunM6Sleep();
            }
            else
            {
                yield return RunRelease();
            }
            Finish();
        }

        private IEnumerator RunStatus()
        {
            yield return WaitReal(1.0f);
            var data = _host.CurrentMotionData;
            var names = data != null ? MotionNames(data) : string.Empty;
            var rows = ReadActionRows(false);
            var active = SettingsStore.Current != null ? SettingsStore.Current.activeModelId : "?";
            if (!string.IsNullOrEmpty(active))
            {
                Check(_host.IsExternalLoaded && _host.CurrentId == active, "status.activeModel",
                    "id=" + _host.CurrentId + " active=" + active);
            }
            Check(_motion.IsPlaying || _motion.IsProceduralIdle, "status.idleActive",
                "playing=" + _motion.IsPlaying + " procedural=" + _motion.IsProceduralIdle);
            Summary("status id=" + _host.CurrentId + " active=" + active
                + " actions=" + _motion.ActionCount + " names=" + names
                + " sig=" + SettingsPanel.ActionSignature(_motion)
                + " rows=" + rows + " current=" + _motion.CurrentAction
                + " playing=" + _motion.IsPlaying
                + " procedural=" + _motion.IsProceduralIdle
                + " data=" + (data != null ? data.RealCount : -1));
            Capture("active-status");
            yield return WaitReal(0.4f);
        }

        private string PokePhysicsDetail()
        {
            var bridge = GetComponent<ParamBridge>();
            var pokeFx = GetComponent<PetPokeFx>();
            if (bridge == null || pokeFx == null) return "FAIL missing";
            var zones = new[] { PetZone.Face, PetZone.Skirt, PetZone.Tail, PetZone.Ear };
            var ids = new[] { "SideHairX1", "SkirtX1", "Param_Angle_Rotation86", "REar3" };
            var parts = new List<string>();
            for (var i = 0; i < zones.Length; i++)
            {
                if (bridge.Find(ids[i]) == null)
                {
                    parts.Add(ids[i] + ":skip");
                    continue;
                }
                pokeFx.Trigger(zones[i], 1f);
                pokeFx.ApplyFrameForTest(0.1f);
                var v1 = bridge.Get(ids[i]);
                pokeFx.ApplyFrameForTest(0.2f);
                var v2 = bridge.Get(ids[i]);
                var changed = Mathf.Abs(v1 - v2) > 0.0001f;
                parts.Add(ids[i] + ":" + F5(Mathf.Abs(v1 - v2)) + (changed ? "" : ":FAIL"));
            }
            return string.Join("|", parts.ToArray());
        }

        private IEnumerator RunBuiltin()
        {
            yield return WaitReal(1.5f);
            var count = _motion.ActionCount;
            var names = new List<string>();
            for (var i = 0; i < count; i++) names.Add(_motion.ActionNameAt(i));
            var namesText = string.Join(",", names.ToArray());
            Check(count == 8 && count > 0 && _motion.ActionNameAt(0) == "IDLE", "builtin.actions",
                "count=" + count + " names=" + namesText);
            Check(!_motion.IsProceduralIdle, "builtin.notProcedural", "procedural=" + _motion.IsProceduralIdle);
            var rows = ReadActionRows(true);
            Check(rows == namesText, "builtin.uiRows", "rows=" + rows);
            SetStage("builtin_ui");
            Capture("builtin-ui");
            yield return WaitReal(0.6f);
            CloseSettings();
            yield return WaitReal(0.3f);

            RebuildTrackers(_host.CurrentModel);
            ResetBases();
            SetStage("builtin_idle");
            Capture("builtin-idle");
            yield return WaitReal(1.6f);
            var idleRange = MaxRange(IdleIds);
            Check(idleRange > 0.01f, "builtin.idleRange", "range=" + F(idleRange));
            Check(_motion.CurrentAction == "IDLE" && _motion.IsPlaying, "builtin.idleState",
                "current=" + _motion.CurrentAction + " playing=" + _motion.IsPlaying);
            Summary("builtin.idle actions=" + count + " names=" + namesText
                + " uiRows=" + rows + " idleRange=" + F(idleRange)
                + " playing=" + _motion.IsPlaying + " procedural=" + _motion.IsProceduralIdle);

            var manual = _motion.HasAction(ExtraAction) ? ExtraAction : _motion.ActionNameAt(1);
            ResetBases();
            if (_settings != null) _settings.SelectAction(manual);
            else _motion.PlayAction(manual);
            Check(_motion.CurrentAction == manual, "builtin.manualStart", "current=" + _motion.CurrentAction);
            SetStage("builtin_manual");
            Capture("builtin-manual");
            yield return WaitReal(1.3f);
            var physicsRange = MaxRange(PhysicsIds);
            var manualPlaying = _motion.IsPlaying;
            var manualHold = _motion.IsHoldingPose;
            var manualStill = _motion.CurrentAction == manual || _motion.CurrentAction == "IDLE";
            Check(manualStill, "builtin.manualAlive", "current=" + _motion.CurrentAction
                + " playing=" + manualPlaying + " hold=" + manualHold);
            Summary("builtin.manual action=" + manual + " current=" + _motion.CurrentAction
                + " playing=" + manualPlaying + " hold=" + manualHold
                + " actionPhysicsRange=" + F5(physicsRange));

            if (_settings != null) _settings.SelectAction(manual);
            else _motion.PlayAction(manual);
            yield return WaitReal(0.6f);
            var cancelCurrent = _motion.CurrentAction;
            var cancelPlaying = _motion.IsPlaying;
            Check(cancelCurrent == "IDLE" && cancelPlaying, "builtin.cancel",
                "current=" + cancelCurrent + " playing=" + cancelPlaying);
            var pokeDetail = PokePhysicsDetail();
            var pokeOk = !string.IsNullOrEmpty(pokeDetail) && !pokeDetail.Contains("FAIL");
            Check(pokeOk, "builtin.physics", "poke=" + pokeDetail);
            Summary("builtin.cancel current=" + cancelCurrent + " playing=" + cancelPlaying);
            Summary("builtin.physics poke=" + pokeDetail);
            var settings = SettingsStore.Current;
            var pool = settings != null && settings.idleMotions != null
                ? settings.idleMotions : new List<string>();
            var valid = new List<string>();
            for (var i = 0; i < pool.Count; i++)
            {
                if (_motion.HasAction(pool[i])) valid.Add(pool[i]);
            }
            var autoOk = valid.Count > 0 && _motion.PlayAutoAction(valid[0], 0.5f);
            Check(valid.Count == pool.Count && pool.Count > 0 && autoOk, "builtin.idlePool",
                "pool=" + string.Join(",", pool.ToArray())
                + " valid=" + string.Join(",", valid.ToArray()) + " auto=" + autoOk);
            Summary("builtin.pool pool=" + string.Join(",", pool.ToArray())
                + " valid=" + valid.Count + " auto=" + autoOk);
            _motion.PlayIdle();
            yield return WaitReal(0.2f);
        }

        private IEnumerator RunRelease()
        {
            var modelsRoot = Path.Combine(Application.persistentDataPath, "models");
            Directory.CreateDirectory(modelsRoot);
            var bigId = ImportZip("test-bigfish.zip", modelsRoot);
            var vivId = ImportZip("test-vivian.zip", modelsRoot);
            var noId = ImportZip("test-nomotion.zip", modelsRoot);
            Summary("import big=" + bigId + " vivian=" + vivId + " nomotion=" + noId);

            if (!string.IsNullOrEmpty(bigId)) yield return RunBigFish(bigId);
            if (!string.IsNullOrEmpty(vivId)) yield return RunVivian(vivId);
            if (!string.IsNullOrEmpty(noId)) yield return RunNoMotion(noId);

            if (!string.IsNullOrEmpty(noId))
            {
                if (_settings != null)
                {
                    _settings.ConfirmDeleteForTest(noId);
                }
                yield return WaitReal(0.5f);
                var dirGone = !Directory.Exists(Path.Combine(modelsRoot, noId));
                var active = SettingsStore.Current != null ? SettingsStore.Current.activeModelId : "?";
                Check(_host.IsEmptyState && _host.CurrentModel == null && active == string.Empty && dirGone,
                    "release.deleteActive",
                    "empty=" + _host.IsEmptyState + " model=" + (_host.CurrentModel == null)
                    + " active=" + active + " dirGone=" + dirGone);
                Summary("delete id=" + noId + " empty=" + _host.IsEmptyState
                    + " active=" + active + " dirGone=" + dirGone);
                SetStage("deleted_empty");
                Capture("deleted-empty");
                yield return WaitReal(0.7f);
            }

            if (!string.IsNullOrEmpty(bigId) && SettingsStore.Current != null)
            {
                SettingsStore.Current.activeModelId = bigId;
                SettingsStore.Save();
                Debug.Log("CI_M5_ACCEPT_ACTIVE_SET id=" + bigId);
            }
            SetStage("release_done");
            yield return WaitReal(0.3f);
        }

        private IEnumerator RunBigFish(string id)
        {
            yield return SwitchModel(id, "bigfish");
            if (!_host.IsExternalLoaded || _host.CurrentId != id)
            {
                Check(false, "bigfish.switch", "id=" + id + " lastError=" + _host.LastError);
                yield break;
            }
            var data = _host.CurrentMotionData;
            var names = data != null ? MotionNames(data) : string.Empty;
            Check(data != null && data.RealCount == 8 && data.Count == 8
                && data.HasRealIdle && !data.SyntheticIdle && data.NameAt(0) == "IDLE",
                "bigfish.data", "real=" + (data != null ? data.RealCount : -1)
                + " names=" + names);
            var uiRows = ReadActionRows(true);
            Check(uiRows == names && UiRowCount(uiRows) == 8, "bigfish.uiRows",
                "rows=" + uiRows + " names=" + names);
            SetStage("bigfish_ui");
            Capture("bigfish-ui");
            yield return WaitReal(0.6f);
            CloseSettings();
            yield return WaitReal(0.3f);

            RebuildTrackers(_host.CurrentModel);
            ResetBases();
            SetStage("bigfish_idle");
            Capture("bigfish-idle");
            yield return WaitReal(2.0f);
            var idleRange = MaxRange(IdleIds);
            Check(idleRange > 0.01f, "bigfish.idleRange", "range=" + F(idleRange));
            Check(_motion.CurrentAction == "IDLE" && _motion.IsPlaying, "bigfish.idleState",
                "current=" + _motion.CurrentAction + " playing=" + _motion.IsPlaying);
            Summary("bigfish.idle actions=" + _motion.ActionCount + " names=" + names
                + " uiRows=" + uiRows + " idleRange=" + F(idleRange)
                + " physicsIdle=" + F5(MaxRange(PhysicsIds)));

            ResetBases();
            if (_settings != null) _settings.SelectAction(ExtraAction);
            else _motion.PlayAction(ExtraAction);
            Check(_motion.CurrentAction == ExtraAction && _motion.IsPlaying, "bigfish.extraStart",
                "current=" + _motion.CurrentAction + " playing=" + _motion.IsPlaying);
            yield return WaitReal(0.35f);
            var fadeMid = _motion.RuntimeSampler != null && _motion.RuntimeSampler.IsFading
                && _motion.RuntimeSampler.ActiveLayerCount == 2;
            yield return WaitReal(1.05f);
            var fadeEnd = _motion.RuntimeSampler != null && !_motion.RuntimeSampler.IsFading
                && _motion.RuntimeSampler.ActiveLayerCount == 1;
            Check(fadeMid && fadeEnd, "bigfish.fade", "mid=" + fadeMid + " end=" + fadeEnd);
            SetStage("bigfish_extra");
            Capture("bigfish-extra");
            var deadline = Time.unscaledTime + 16f;
            while (Time.unscaledTime < deadline && !(_motion.IsHoldingPose && !_motion.IsPlaying))
            {
                yield return null;
            }
            var hold = _motion.IsHoldingPose && !_motion.IsPlaying;
            var extraRange = MaxRange(ExtraIds);
            var actionPhysics = MaxRange(PhysicsIds);
            var actionNan = _anyNan;
            Check(hold, "bigfish.hold", "hold=" + _motion.IsHoldingPose + " playing=" + _motion.IsPlaying
                + " current=" + _motion.CurrentAction);
            Check(extraRange > 0.01f, "bigfish.actionRange", "range=" + F(extraRange)
                + " physics=" + F5(actionPhysics));
            Check(actionPhysics > 0.0001f, "bigfish.physics", "range=" + F5(actionPhysics));
            Summary("bigfish.extra current=" + _motion.CurrentAction + " hold=" + hold
                + " range=" + F(extraRange) + " physics=" + F5(actionPhysics)
                + " fade=" + fadeMid + "/" + fadeEnd + " nan=" + actionNan
                + " physicsDetail=" + PhysicsLine());

            if (_expressions != null)
            {
                var key7 = _host.CurrentModel.Parameters.FindById("key7");
                _anyNan = false;
                _expressions.Flash("脸红", 0.8f);
                yield return WaitReal(0.45f);
                Check(_expressions.Count == 23 && key7 != null && key7.Value > 0.2f,
                    "bigfish.expression", "count=" + _expressions.Count
                    + " key7=" + (key7 != null ? F3(key7.Value) : "null"));
                Summary("bigfish.expr count=" + _expressions.Count
                    + " key7=" + (key7 != null ? F3(key7.Value) : "null"));
                _expressions.CancelFlash();
            }

            if (_sleep != null)
            {
                var eyeL = _host.CurrentModel.Parameters.FindById("ParamEyeLOpen");
                _sleep.ForceStage("asleep");
                yield return WaitReal(2.1f);
                var asleep = eyeL != null ? eyeL.Value : -1f;
                _sleep.NoteInteraction();
                yield return WaitReal(0.5f);
                var wakeMax = 0f;
                var wakeUntil = Time.unscaledTime + 0.9f;
                while (Time.unscaledTime < wakeUntil)
                {
                    if (eyeL != null) wakeMax = Mathf.Max(wakeMax, eyeL.Value);
                    yield return null;
                }
                yield return WaitReal(0.5f);
                Check(eyeL != null && asleep < 0.2f && wakeMax > 0.7f && _sleep.IsAwake,
                    "bigfish.sleep", "asleep=" + F3(asleep) + " wakeMax=" + F3(wakeMax)
                    + " awake=" + _sleep.IsAwake);
                Summary("bigfish.sleep asleep=" + F3(asleep) + " wakeMax=" + F3(wakeMax)
                    + " awake=" + _sleep.IsAwake);
                _sleep.ForceStage("awake");
            }

            ResetBases();
            if (_gaze != null)
            {
                _gaze.TestPress(new Vector2(Screen.width * 0.85f, Screen.height * 0.35f));
            }
            yield return WaitReal(0.9f);
            var angle = FindValue("ParamAngleX");
            var eyeX = FindValue("ParamEyeBallX");
            var gazePhysics = MaxRange(PhysicsIds);
            Check(Mathf.Abs(eyeX) > 0.2f || Mathf.Abs(angle) > 1f, "bigfish.gaze",
                "angleX=" + F2(angle) + " eyeX=" + F3(eyeX));
            Check(gazePhysics > 0.0001f, "bigfish.gazePhysics", "range=" + F5(gazePhysics));
            Summary("bigfish.gaze angleX=" + F2(angle) + " eyeX=" + F3(eyeX)
                + " physics=" + F5(gazePhysics));
            if (_gaze != null) _gaze.TestRelease();
            yield return WaitReal(0.5f);

            ResetBases();
            if (_settings != null) _settings.SelectAction("IDLE");
            else _motion.PlayIdle();
            yield return WaitReal(1.4f);
            var backIdle = MaxRange(IdleIds);
            Check(_motion.CurrentAction == "IDLE" && _motion.IsPlaying
                && !_motion.IsHoldingPose && _motion.RuntimeSampler != null
                && !_motion.RuntimeSampler.IsFading, "bigfish.backIdle",
                "current=" + _motion.CurrentAction + " playing=" + _motion.IsPlaying
                + " hold=" + _motion.IsHoldingPose + " layers="
                + (_motion.RuntimeSampler != null ? _motion.RuntimeSampler.ActiveLayerCount : -1));
            Check(backIdle > 0.01f, "bigfish.backIdleRange", "range=" + F(backIdle));
            SetStage("bigfish_back_idle");
            Capture("bigfish-back-idle");
            Summary("bigfish.backIdle current=" + _motion.CurrentAction
                + " playing=" + _motion.IsPlaying + " hold=" + _motion.IsHoldingPose
                + " range=" + F(backIdle));
            yield return WaitReal(0.3f);
        }

        private IEnumerator RunVivian(string id)
        {
            yield return SwitchModel(id, "vivian");
            if (!_host.IsExternalLoaded || _host.CurrentId != id)
            {
                Check(false, "vivian.switch", "id=" + id + " lastError=" + _host.LastError);
                yield break;
            }
            var data = _host.CurrentMotionData;
            var names = new List<string>();
            for (var i = 0; i < _motion.ActionCount; i++) names.Add(_motion.ActionNameAt(i));
            var namesText = string.Join(",", names.ToArray());
            Check(_motion.ActionCount == 2 && namesText == "IDLE,Scene1"
                && data != null && data.SyntheticIdle && data.RealCount == 1,
                "vivian.actions", "count=" + _motion.ActionCount + " names=" + namesText
                + " synthetic=" + (data != null && data.SyntheticIdle));
            Check(!names.Contains(ExtraAction) && !names.Contains("默认手切举手"),
                "vivian.noBuiltinNames", "names=" + namesText);
            var uiRows = ReadActionRows(true);
            Check(uiRows == "IDLE,Scene1", "vivian.uiRows", "rows=" + uiRows);
            SetStage("vivian_ui");
            Capture("vivian-ui");
            yield return WaitReal(0.6f);
            CloseSettings();
            yield return WaitReal(0.3f);
            Check(_motion.IsProceduralIdle && _motion.CurrentAction == "IDLE"
                && !_motion.IsPlaying, "vivian.idleState", "procedural=" + _motion.IsProceduralIdle
                + " current=" + _motion.CurrentAction + " playing=" + _motion.IsPlaying);

            RebuildTrackers(_host.CurrentModel);
            ResetBases();
            if (_settings != null) _settings.SelectAction("Scene1");
            else _motion.PlayAction("Scene1");
            Check(_motion.CurrentAction == "Scene1" && _motion.IsPlaying, "vivian.sceneStart",
                "current=" + _motion.CurrentAction + " playing=" + _motion.IsPlaying);
            SetStage("vivian_scene1");
            Capture("vivian-scene1");
            yield return WaitReal(0.55f);
            var sceneRange = MaxRange(new[] { "Param141", "Param142", "Param143", "Param145", "Param146" });
            yield return WaitReal(0.6f);
            Check(sceneRange > 0.01f, "vivian.sceneRange", "range=" + F(sceneRange));
            RebuildTrackers(_host.CurrentModel);
            ResetBases();
            if (_gaze != null)
            {
                _gaze.TestPress(new Vector2(Screen.width * 0.85f, Screen.height * 0.35f));
            }
            yield return WaitReal(0.7f);
            var gazePhysics = MaxRange(VivianPhysicsIds);
            Check(gazePhysics > 0.0001f, "vivian.actionPhysics",
                "gazePhysics=" + F5(gazePhysics) + " current=" + _motion.CurrentAction);
            if (_gaze != null) _gaze.TestRelease();
            Summary("vivian.scene current=" + _motion.CurrentAction + " playing=" + _motion.IsPlaying
                + " range=" + F(sceneRange) + " gazePhysics=" + F5(gazePhysics)
                + " physics=" + PhysicsLine(VivianPhysicsIds));
            yield return WaitReal(0.3f);

            if (_settings != null) _settings.SelectAction("IDLE");
            else _motion.PlayAction("IDLE");
            yield return WaitReal(1.4f);
            var layers = _motion.RuntimeSampler != null ? _motion.RuntimeSampler.ActiveLayerCount : -1;
            Check(_motion.CurrentAction == "IDLE" && _motion.IsProceduralIdle
                && (layers == 0 || layers == -1), "vivian.backIdle",
                "current=" + _motion.CurrentAction + " procedural=" + _motion.IsProceduralIdle
                + " layers=" + layers);
            RebuildTrackers(_host.CurrentModel);
            ResetBases();
            yield return WaitReal(1.0f);
            var procRange = Mathf.Max(RangeOf("ParamBreath"), RangeOf("ParamBodyAngleX"));
            Check(procRange > 0.01f, "vivian.proceduralIdle", "range=" + F(procRange));
            SetStage("vivian_procedural");
            Capture("vivian-procedural");
            Summary("vivian.backIdle current=" + _motion.CurrentAction
                + " procedural=" + _motion.IsProceduralIdle + " layers=" + layers
                + " procRange=" + F(procRange));

            if (_expressions != null && _expressions.Count > 0)
            {
                var exprName = _expressions.NameAt(0);
                var played = _expressions.Play(exprName);
                yield return WaitReal(0.3f);
                Check(played && _expressions.SelectedName == exprName, "vivian.expression",
                    "count=" + _expressions.Count + " name=" + exprName
                    + " played=" + played + " selected=" + _expressions.SelectedName);
                Summary("vivian.expr count=" + _expressions.Count + " name=" + exprName
                    + " played=" + played + " selected=" + _expressions.SelectedName);
                _expressions.ClearExpression();
            }
            if (_sleep != null)
            {
                var eyeL = _host.CurrentModel.Parameters.FindById("ParamEyeLOpen");
                if (eyeL != null)
                {
                    _sleep.ForceStage("asleep");
                    yield return WaitReal(2.1f);
                    var asleep = eyeL.Value;
                    _sleep.NoteInteraction();
                    yield return WaitReal(0.5f);
                    var wakeMax = 0f;
                    var wakeUntil = Time.unscaledTime + 0.9f;
                    while (Time.unscaledTime < wakeUntil)
                    {
                        wakeMax = Mathf.Max(wakeMax, eyeL.Value);
                        yield return null;
                    }
                    yield return WaitReal(0.5f);
                    Check(asleep < 0.2f && wakeMax > 0.7f && _sleep.IsAwake, "vivian.sleep",
                        "asleep=" + F3(asleep) + " wakeMax=" + F3(wakeMax)
                        + " awake=" + _sleep.IsAwake);
                    Summary("vivian.sleep asleep=" + F3(asleep) + " wakeMax=" + F3(wakeMax)
                        + " awake=" + _sleep.IsAwake);
                    _sleep.ForceStage("awake");
                }
            }
            yield return WaitReal(0.2f);
        }

        private IEnumerator RunNoMotion(string id)
        {
            yield return SwitchModel(id, "nomotion");
            if (!_host.IsExternalLoaded || _host.CurrentId != id)
            {
                Check(false, "nomotion.switch", "id=" + id + " lastError=" + _host.LastError);
                yield break;
            }
            Check(_host.CurrentMotionData == null && _motion.ActionCount == 0
                && _motion.CurrentAction == "IDLE" && _motion.IsProceduralIdle
                && _motion.RuntimeSampler == null, "nomotion.state",
                "data=" + (_host.CurrentMotionData != null) + " actions=" + _motion.ActionCount
                + " current=" + _motion.CurrentAction + " procedural=" + _motion.IsProceduralIdle);
            var uiRows = ReadActionRows(true);
            Check(uiRows == string.Empty, "nomotion.uiRows", "rows=" + uiRows);
            SetStage("nomotion_ui");
            Capture("nomotion-ui");
            yield return WaitReal(0.6f);
            CloseSettings();
            yield return WaitReal(0.3f);
            RebuildTrackers(_host.CurrentModel);
            ResetBases();
            yield return WaitReal(1.2f);
            var procRange = Mathf.Max(RangeOf("ParamBreath"), RangeOf("ParamBodyAngleX"));
            Check(procRange > 0.01f, "nomotion.proceduralIdle", "range=" + F(procRange));
            Summary("nomotion actions=0 rows=" + uiRows + " procedural=" + _motion.IsProceduralIdle
                + " procRange=" + F(procRange));
        }

        private IEnumerator RunM6()
        {
            var modelsRoot = Path.Combine(Application.persistentDataPath, "models");
            Directory.CreateDirectory(modelsRoot);
            var bigId = ImportZip("test-bigfish.zip", modelsRoot);
            var vivId = ImportZip("test-vivian.zip", modelsRoot);
            Summary("m6.import big=" + bigId + " vivian=" + vivId);
            if (string.IsNullOrEmpty(bigId) || string.IsNullOrEmpty(vivId))
            {
                Check(false, "m6.import", "big=" + bigId + " vivian=" + vivId);
                yield break;
            }

            _bridge = GetComponent<ParamBridge>();
            _mouth = GetComponent<MouthSync>();
            yield return WaitM6Runner();
            if (_presetRunner == null || _bridge == null || _mouth == null)
            {
                Check(false, "m6.components", "runner=" + (_presetRunner != null)
                    + " bridge=" + (_bridge != null) + " mouth=" + (_mouth != null));
                yield break;
            }

            yield return RunM6BigFish(bigId);
            yield return RunM6Vivian(vivId);
            Summary("m6.done errors=" + _errors.Count + " nan=" + _anyNan);
        }

        private IEnumerator WaitM6Runner()
        {
            var deadline = Time.unscaledTime + 3f;
            while (Time.unscaledTime < deadline && _presetRunner == null)
            {
                _presetRunner = GetComponent<PetPresetRunner>();
                if (_presetRunner == null) _presetRunner = FindObjectOfType<PetPresetRunner>();
                yield return null;
            }

            if (_presetRunner == null) _presetRunner = gameObject.AddComponent<PetPresetRunner>();
        }

        private IEnumerator RunM6BigFish(string id)
        {
            yield return SwitchModel(id, "m6_bigfish");
            if (!_host.IsExternalLoaded || _host.CurrentId != id)
            {
                Check(false, "m6.bigfish.switch", "id=" + id + " err=" + _host.LastError);
                yield break;
            }
            CloseSettings();
            yield return WaitReal(0.25f);
            if (_expressions == null || _expressions.Count < 3 || _motion.ActionCount < 3)
            {
                Check(false, "m6.bigfish.capabilities",
                    "expr=" + (_expressions != null ? _expressions.Count : -1)
                    + " actions=" + _motion.ActionCount);
                yield break;
            }

            var exprNames = new List<string>();
            for (var i = 0; i < _expressions.Count; i++) exprNames.Add(_expressions.NameAt(i));
            var actionNames = new List<string>();
            for (var i = 1; i < _motion.ActionCount; i++) actionNames.Add(_motion.ActionNameAt(i));
            var prevExpr = exprNames[0];
            var presetExpr = exprNames[1];
            var presetExprB = exprNames[2];
            var prevMotion = actionNames[1 < actionNames.Count ? 1 : 0];
            var presetMotion = actionNames[0] == prevMotion && actionNames.Count > 2
                ? actionNames[2] : actionNames[0];
            var motionB = actionNames.Count > 2 ? actionNames[2] : actionNames[0];
            if (motionB == presetMotion && actionNames.Count > 3) motionB = actionNames[3];
            var settingsBefore = M6SettingsSnapshot();
            yield return WaitReal(0.2f);

            // 1) 应用 → 过期自动恢复
            _expressions.SetManualExpressions(new[] { prevExpr }, false);
            _motion.PlayAction(prevMotion);
            yield return WaitReal(0.25f);
            var baseMouth = _bridge.Get("ParamMouthForm");
            var baseBrow = _bridge.Get("ParamBrowLY");
            var p1 = MakeM6Preset("p_m6_expire", "过期恢复", id, 2.5f, 0.25f,
                new List<string> { presetExpr }, presetMotion,
                new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "ParamMouthForm", value = 0.42f },
                    new CustomPresetParam { id = "ParamBrowLY", value = 0.30f }
                });
            var applied = _presetRunner.Apply(p1);
            Check(applied && _presetRunner.IsActive, "m6.bigfish.apply",
                "ok=" + applied + " stage=" + _presetRunner.StageName);
            yield return WaitReal(0.55f);
            var mouthActive = _bridge.Get("ParamMouthForm");
            var browActive = _bridge.Get("ParamBrowLY");
            Check(_expressions.IsManualSelected(presetExpr), "m6.bigfish.activeExpr",
                "want=" + presetExpr + " manual=" + M6ManualNames());
            Check(_motion.CurrentAction == presetMotion, "m6.bigfish.activeMotion",
                "want=" + presetMotion + " current=" + _motion.CurrentAction);
            Check(Mathf.Abs(mouthActive - 0.42f) < 0.04f && Mathf.Abs(browActive - 0.30f) < 0.04f,
                "m6.bigfish.activeParams",
                "mouth=" + F3(mouthActive) + " brow=" + F3(browActive));
            Check(M6SettingsSnapshot() == settingsBefore, "m6.bigfish.settingsActive",
                "before=" + settingsBefore + " now=" + M6SettingsSnapshot());

            if (_mouth != null)
            {
                _mouth.Speak("「测试」", 0.7f);
                var maxOpen = 0f;
                var talkUntil = Time.unscaledTime + 0.65f;
                while (Time.unscaledTime < talkUntil)
                {
                    maxOpen = Mathf.Max(maxOpen, _bridge.Get("ParamMouthOpenY"));
                    yield return null;
                }
                yield return WaitReal(0.5f);
                var silentOpen = _bridge.Get("ParamMouthOpenY");
                Check(maxOpen > 0.1f && silentOpen < 0.05f, "m6.bigfish.mouth",
                    "maxOpen=" + F3(maxOpen) + " silent=" + F3(silentOpen));
            }
            Capture("m6-bigfish-active");

            yield return WaitM6Idle(true, 7f);
            Check(_expressions.IsManualSelected(prevExpr), "m6.bigfish.expireExpr",
                "wantPrev=" + prevExpr + " manual=" + M6ManualNames());
            Check(_motion.CurrentAction == prevMotion, "m6.bigfish.expireMotion",
                "wantPrev=" + prevMotion + " current=" + _motion.CurrentAction);
            var mouthRestored = _bridge.Get("ParamMouthForm");
            var browRestored = _bridge.Get("ParamBrowLY");
            Check(Mathf.Abs(mouthRestored - baseMouth) < 0.04f
                && Mathf.Abs(browRestored - baseBrow) < 0.04f,
                "m6.bigfish.expireParams",
                "mouth=" + F3(mouthRestored) + "/" + F3(baseMouth)
                + " brow=" + F3(browRestored) + "/" + F3(baseBrow));
            var residueMouth = _bridge.Get("ParamMouthForm");
            var residueBrow = _bridge.Get("ParamBrowLY");
            yield return WaitReal(0.6f);
            Check(Mathf.Abs(_bridge.Get("ParamMouthForm") - residueMouth) < 0.03f
                && Mathf.Abs(_bridge.Get("ParamBrowLY") - residueBrow) < 0.03f,
                "m6.bigfish.cleanupStable",
                "mouth=" + F3(residueMouth) + "->" + F3(_bridge.Get("ParamMouthForm"))
                + " brow=" + F3(residueBrow) + "->" + F3(_bridge.Get("ParamBrowLY")));
            Check(M6SettingsSnapshot() == settingsBefore, "m6.bigfish.settingsEnd",
                "before=" + settingsBefore + " now=" + M6SettingsSnapshot());
            Summary("m6.bigfish.expire stage=" + _presetRunner.StageName
                + " mouth=" + F3(mouthRestored) + "/" + F3(baseMouth)
                + " expr=" + prevExpr + " motion=" + _motion.CurrentAction);

            // 2) 手动结束（duration=0）
            _expressions.ClearManualExpressions();
            _motion.Play(0);
            yield return WaitReal(0.25f);
            baseMouth = _bridge.Get("ParamMouthForm");
            var pManual = MakeM6Preset("p_m6_manual", "手动结束", id, 0f, 0.25f,
                new List<string>(), string.Empty,
                new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "ParamMouthForm", value = 0.60f }
                });
            _presetRunner.Apply(pManual);
            yield return WaitReal(0.5f);
            Check(_presetRunner.IsActive && Mathf.Abs(_bridge.Get("ParamMouthForm") - 0.60f) < 0.04f,
                "m6.bigfish.manualHold",
                "stage=" + _presetRunner.StageName + " mouth=" + F3(_bridge.Get("ParamMouthForm")));
            _presetRunner.End("manual");
            yield return WaitReal(0.45f);
            Check(!_presetRunner.IsActive && Mathf.Abs(_bridge.Get("ParamMouthForm") - baseMouth) < 0.04f,
                "m6.bigfish.manualRestore",
                "stage=" + _presetRunner.StageName + " mouth=" + F3(_bridge.Get("ParamMouthForm"))
                + "/" + F3(baseMouth));
            yield return WaitM6Idle(true, 4f);
            Summary("m6.bigfish.manual base=" + F3(baseMouth) + " stage=" + _presetRunner.StageName);

            // 3) 替换 A→B，再以删除 active 结束并恢复最初快照
            _expressions.SetManualExpressions(new[] { prevExpr }, false);
            _motion.PlayAction(prevMotion);
            yield return WaitReal(0.3f);
            baseMouth = _bridge.Get("ParamMouthForm");
            baseBrow = _bridge.Get("ParamBrowLY");
            var pA = MakeM6Preset("p_m6_a", "替换A", id, 30f, 0.25f,
                new List<string> { presetExpr }, presetMotion,
                new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "ParamMouthForm", value = 0.25f },
                    new CustomPresetParam { id = "ParamBrowRY", value = -0.2f }
                });
            var pB = MakeM6Preset("p_m6_b", "替换B", id, 30f, 0.25f,
                new List<string> { presetExprB }, motionB,
                new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "ParamMouthForm", value = 0.55f },
                    new CustomPresetParam { id = "ParamBrowRY", value = 0.2f }
                });
            _presetRunner.Apply(pA);
            yield return WaitReal(0.5f);
            Check(_presetRunner.ActivePresetId == "p_m6_a"
                && Mathf.Abs(_bridge.Get("ParamMouthForm") - 0.25f) < 0.04f,
                "m6.bigfish.replaceA",
                "id=" + _presetRunner.ActivePresetId + " mouth=" + F3(_bridge.Get("ParamMouthForm")));
            _presetRunner.Apply(pB);
            yield return WaitReal(0.5f);
            Check(_presetRunner.ActivePresetId == "p_m6_b"
                && _expressions.IsManualSelected(presetExprB)
                && _motion.CurrentAction == motionB
                && Mathf.Abs(_bridge.Get("ParamMouthForm") - 0.55f) < 0.04f
                && Mathf.Abs(_bridge.Get("ParamBrowRY") - 0.20f) < 0.04f,
                "m6.bigfish.replaceB",
                "id=" + _presetRunner.ActivePresetId + " expr=" + presetExprB
                + " motion=" + _motion.CurrentAction + " mouth=" + F3(_bridge.Get("ParamMouthForm"))
                + " browRY=" + F3(_bridge.Get("ParamBrowRY")));
            Capture("m6-bigfish-replaced");
            _presetRunner.End("delete");
            yield return WaitReal(0.5f);
            Check(!_presetRunner.IsActive
                && _expressions.IsManualSelected(prevExpr)
                && _motion.CurrentAction == prevMotion
                && Mathf.Abs(_bridge.Get("ParamMouthForm") - baseMouth) < 0.04f,
                "m6.bigfish.deleteRestore",
                "stage=" + _presetRunner.StageName + " manual=" + M6ManualNames()
                + " motion=" + _motion.CurrentAction + " mouth=" + F3(_bridge.Get("ParamMouthForm"))
                + "/" + F3(baseMouth));
            yield return WaitM6Idle(true, 4f);
            Check(M6SettingsSnapshot() == settingsBefore, "m6.bigfish.settingsReplace",
                "before=" + settingsBefore + " now=" + M6SettingsSnapshot());
            Summary("m6.bigfish.replace stage=" + _presetRunner.StageName
                + " mouth=" + F3(_bridge.Get("ParamMouthForm")) + "/" + F3(baseMouth));

            // 4) 睡眠优先 + 睡姿回归
            var pSleep = MakeM6Preset("p_m6_sleep", "睡眠优先", id, 30f, 0.25f,
                new List<string>(), string.Empty,
                new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "ParamMouthForm", value = 0.70f },
                    new CustomPresetParam { id = "ParamEyeLOpen", value = 0.20f }
                });
            _presetRunner.Apply(pSleep);
            yield return WaitReal(0.5f);
            var presetMouth = _bridge.Get("ParamMouthForm");
            _sleep.ForceStage("dozing");
            yield return WaitReal(0.25f);
            var dozeMouth = _bridge.Get("ParamMouthForm");
            _sleep.ForceStage("awake");
            yield return WaitReal(0.25f);
            var wakeMouth = _bridge.Get("ParamMouthForm");
            Check(Mathf.Abs(presetMouth - 0.70f) < 0.04f && Mathf.Abs(dozeMouth - 0.05f) < 0.04f
                && Mathf.Abs(wakeMouth - 0.70f) < 0.04f,
                "m6.bigfish.sleepPriority",
                "active=" + F3(presetMouth) + " doze=" + F3(dozeMouth)
                + " wake=" + F3(wakeMouth));
            _presetRunner.End("sleep_test");
            yield return WaitM6Idle(true, 4f);

            var eyeL = _host.CurrentModel.Parameters.FindById("ParamEyeLOpen");
            _sleep.ForceStage("asleep");
            yield return WaitReal(2.1f);
            var asleep = eyeL != null ? eyeL.Value : -1f;
            _sleep.NoteInteraction();
            yield return WaitReal(0.5f);
            var wakeMax = 0f;
            var wakeUntil = Time.unscaledTime + 0.9f;
            while (Time.unscaledTime < wakeUntil)
            {
                if (eyeL != null) wakeMax = Mathf.Max(wakeMax, eyeL.Value);
                yield return null;
            }
            yield return WaitReal(0.5f);
            Check(eyeL != null && asleep < 0.2f && wakeMax > 0.7f && _sleep.IsAwake,
                "m6.bigfish.sleepRegression",
                "asleep=" + F3(asleep) + " wakeMax=" + F3(wakeMax) + " awake=" + _sleep.IsAwake);
            _sleep.ForceStage("awake");
            Summary("m6.bigfish.sleep asleep=" + F3(asleep) + " wakeMax=" + F3(wakeMax)
                + " priority=" + F3(presetMouth) + "/" + F3(dozeMouth) + "/" + F3(wakeMouth));

            // 5) 笑容优先与口型：笑容开启时 smile 步覆盖嘴型，关掉后预设恢复
            _expressions.ClearManualExpressions();
            _motion.Play(0);
            yield return WaitReal(0.25f);
            var pSmile = MakeM6Preset("p_m6_smile", "笑容优先", id, 30f, 0.25f,
                new List<string>(), string.Empty,
                new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "ParamMouthForm", value = 0.80f }
                });
            _expressions.ConfigureSmile(true, -0.5f, 0f, 0f);
            _presetRunner.Apply(pSmile);
            yield return WaitReal(0.5f);
            var smileMouth = _bridge.Get("ParamMouthForm");
            _expressions.ConfigureSmile(false, 0f, 0f, 0f);
            yield return WaitReal(0.25f);
            var presetAgain = _bridge.Get("ParamMouthForm");
            Check(Mathf.Abs(smileMouth + 0.5f) < 0.05f && Mathf.Abs(presetAgain - 0.80f) < 0.04f,
                "m6.bigfish.smilePriority",
                "smile=" + F3(smileMouth) + " preset=" + F3(presetAgain));
            _presetRunner.End("smile_test");
            yield return WaitM6Idle(true, 4f);

            // 6) 视线/物理/戳反馈回归
            RebuildTrackers(_host.CurrentModel);
            ResetBases();
            if (_gaze != null)
            {
                _gaze.TestPress(new Vector2(Screen.width * 0.85f, Screen.height * 0.35f));
            }
            yield return WaitReal(0.9f);
            var angle = FindValue("ParamAngleX");
            var eyeX = FindValue("ParamEyeBallX");
            var gazePhysics = MaxRange(PhysicsIds);
            Check(Mathf.Abs(eyeX) > 0.2f || Mathf.Abs(angle) > 1f, "m6.bigfish.gaze",
                "angleX=" + F2(angle) + " eyeX=" + F3(eyeX));
            Check(gazePhysics > 0.0001f, "m6.bigfish.gazePhysics", "range=" + F5(gazePhysics));
            if (_gaze != null) _gaze.TestRelease();
            yield return WaitReal(0.4f);
            var pokeDetail = PokePhysicsDetail();
            Check(!string.IsNullOrEmpty(pokeDetail) && !pokeDetail.Contains("FAIL"),
                "m6.bigfish.physics", pokeDetail);
            Check(M6SettingsSnapshot() == settingsBefore, "m6.bigfish.settingsFinal",
                "before=" + settingsBefore + " now=" + M6SettingsSnapshot());
            Capture("m6-bigfish-restored");
            Summary("m6.bigfish.gaze angleX=" + F2(angle) + " eyeX=" + F3(eyeX)
                + " physics=" + F5(gazePhysics) + " poke=" + pokeDetail);
        }

        private IEnumerator RunM6Vivian(string id)
        {
            yield return SwitchModel(id, "m6_vivian");
            if (!_host.IsExternalLoaded || _host.CurrentId != id)
            {
                Check(false, "m6.vivian.switch", "id=" + id + " err=" + _host.LastError);
                yield break;
            }
            CloseSettings();
            yield return WaitReal(0.25f);
            if (_expressions == null || _expressions.Count < 2 || _motion.ActionCount < 2)
            {
                Check(false, "m6.vivian.capabilities",
                    "expr=" + (_expressions != null ? _expressions.Count : -1)
                    + " actions=" + _motion.ActionCount);
                yield break;
            }

            var exprNames = new List<string>();
            for (var i = 0; i < _expressions.Count; i++) exprNames.Add(_expressions.NameAt(i));
            var actionNames = new List<string>();
            for (var i = 1; i < _motion.ActionCount; i++) actionNames.Add(_motion.ActionNameAt(i));
            var prevExpr = exprNames[0];
            var presetExpr = exprNames[1];
            var motionName = actionNames[0];
            var settingsBefore = M6SettingsSnapshot();
            _expressions.SetManualExpressions(new[] { prevExpr }, false);
            _motion.Play(0);
            yield return WaitReal(0.25f);
            var baseMouth = _bridge.Get("ParamMouthForm");
            var baseBrow = _bridge.Get("ParamBrowLY");
            var preset = MakeM6Preset("p_m6_viv", "薇薇安预设", id, 2.5f, 0.25f,
                new List<string> { presetExpr }, motionName,
                new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "ParamMouthForm", value = 0.40f },
                    new CustomPresetParam { id = "ParamBrowLY", value = 0.25f }
                });
            var applied = _presetRunner.Apply(preset);
            Check(applied && _presetRunner.IsActive, "m6.vivian.apply",
                "ok=" + applied + " stage=" + _presetRunner.StageName);
            yield return WaitReal(0.6f);
            var activeMouth = _bridge.Get("ParamMouthForm");
            var activeBrow = _bridge.Get("ParamBrowLY");
            Check(_expressions.IsManualSelected(presetExpr), "m6.vivian.activeExpr",
                "want=" + presetExpr + " manual=" + M6ManualNames());
            Check(_motion.CurrentAction == motionName, "m6.vivian.activeMotion",
                "want=" + motionName + " current=" + _motion.CurrentAction);
            Check(Mathf.Abs(activeMouth - 0.40f) < 0.04f && Mathf.Abs(activeBrow - 0.25f) < 0.04f,
                "m6.vivian.activeParams",
                "mouth=" + F3(activeMouth) + " brow=" + F3(activeBrow));
            Check(M6SettingsSnapshot() == settingsBefore, "m6.vivian.settingsActive",
                "before=" + settingsBefore + " now=" + M6SettingsSnapshot());
            Capture("m6-vivian-active");

            yield return WaitM6Idle(true, 7f);
            Check(_expressions.IsManualSelected(prevExpr), "m6.vivian.expireExpr",
                "wantPrev=" + prevExpr + " manual=" + M6ManualNames());
            Check(_motion.CurrentAction == "IDLE" && _motion.IsProceduralIdle, "m6.vivian.expireMotion",
                "current=" + _motion.CurrentAction + " procedural=" + _motion.IsProceduralIdle);
            Check(Mathf.Abs(_bridge.Get("ParamMouthForm") - baseMouth) < 0.04f
                && Mathf.Abs(_bridge.Get("ParamBrowLY") - baseBrow) < 0.04f,
                "m6.vivian.expireParams",
                "mouth=" + F3(_bridge.Get("ParamMouthForm")) + "/" + F3(baseMouth)
                + " brow=" + F3(_bridge.Get("ParamBrowLY")) + "/" + F3(baseBrow));
            var residue = _bridge.Get("ParamMouthForm");
            yield return WaitReal(0.6f);
            Check(Mathf.Abs(_bridge.Get("ParamMouthForm") - residue) < 0.03f,
                "m6.vivian.cleanupStable",
                "mouth=" + F3(residue) + "->" + F3(_bridge.Get("ParamMouthForm")));
            Check(M6SettingsSnapshot() == settingsBefore, "m6.vivian.settingsEnd",
                "before=" + settingsBefore + " now=" + M6SettingsSnapshot());
            Summary("m6.vivian.expire stage=" + _presetRunner.StageName
                + " mouth=" + F3(_bridge.Get("ParamMouthForm")) + "/" + F3(baseMouth)
                + " expr=" + prevExpr + " motion=" + _motion.CurrentAction);

            // 缺失项：薇薇安没有 ＞＜/脱捕，只应用有效参数
            var missingPreset = new CustomPreset
            {
                id = "p_m6_viv_missing",
                name = "缺失跳过",
                modelId = id,
                expressionNames = new List<string> { "＞＜" },
                motionName = "脱捕",
                duration = 2.5f,
                fade = 0.25f,
                @params = new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "ParamMouthForm", value = 0.45f }
                }
            };
            var appliedMissing = _presetRunner.Apply(missingPreset);
            yield return WaitReal(0.5f);
            Check(appliedMissing && _presetRunner.IsActive
                && _expressions.IsManualSelected(prevExpr)
                && _motion.CurrentAction == "IDLE"
                && Mathf.Abs(_bridge.Get("ParamMouthForm") - 0.45f) < 0.04f,
                "m6.vivian.missingOnly",
                "ok=" + appliedMissing + " stage=" + _presetRunner.StageName
                + " manual=" + M6ManualNames() + " motion=" + _motion.CurrentAction
                + " mouth=" + F3(_bridge.Get("ParamMouthForm")));
            _presetRunner.End("missing_test");
            yield return WaitM6Idle(true, 4f);
            Check(M6SettingsSnapshot() == settingsBefore, "m6.vivian.settingsMissing",
                "before=" + settingsBefore + " now=" + M6SettingsSnapshot());
            Summary("m6.vivian.missing stage=" + _presetRunner.StageName
                + " mouth=" + F3(_bridge.Get("ParamMouthForm")) + "/" + F3(baseMouth));
        }

        private IEnumerator RunM6Ui()
        {
            if (_settings == null)
            {
                Check(false, "m6ui.panel", "missing SettingsPanel");
                yield break;
            }

            _bridge = GetComponent<ParamBridge>();
            _mouth = GetComponent<MouthSync>();
            if (_presetRunner == null) _presetRunner = GetComponent<PetPresetRunner>();
            if (_presetRunner == null) _presetRunner = FindObjectOfType<PetPresetRunner>();
            if (_presetRunner == null || _bridge == null)
            {
                Check(false, "m6ui.components", "runner=" + (_presetRunner != null)
                    + " bridge=" + (_bridge != null));
                yield break;
            }

            var modelsRoot = Path.Combine(Application.persistentDataPath, "models");
            Directory.CreateDirectory(modelsRoot);
            var bigId = ImportZip("test-bigfish.zip", modelsRoot);
            var vivId = ImportZip("test-vivian.zip", modelsRoot);
            if (string.IsNullOrEmpty(bigId) || string.IsNullOrEmpty(vivId))
            {
                Check(false, "m6ui.import", "big=" + bigId + " viv=" + vivId);
                yield break;
            }

            SettingsStore.Current.customPresets.Clear();
            SettingsStore.Current.smileEnabled = false;
            SettingsStore.Save();
            yield return SwitchModel(bigId, "m6ui_bigfish");
            if (!_host.IsExternalLoaded || _host.CurrentId != bigId
                || _expressions == null || _expressions.Count < 2 || _motion.ActionCount < 2)
            {
                Check(false, "m6ui.bigfish.capabilities",
                    "id=" + _host.CurrentId + " expr=" + (_expressions != null ? _expressions.Count : -1)
                    + " actions=" + _motion.ActionCount);
                yield break;
            }

            _settings.SelectGroup("显示");
            _settings.RebuildLayout();
            _settings.Open();
            _settings.SelectGroup(PresetTexts.GroupName);
            yield return WaitReal(0.3f);
            Check(_settings.PresetGroupExistsForTest, "m6ui.group", "exists");
            var emptyRows = _settings.PresetGroupRowTextsForTest();
            Check(emptyRows.Any(t => t.Contains(PresetTexts.EmptyTitle)), "m6ui.empty",
                string.Join(";", emptyRows.ToArray()));
            Capture("m6ui-bigfish-empty");
            yield return WaitReal(0.3f);

            // 向导：从当前状态保存 → 表情/参数/动作/时长/命名
            var exprName = _expressions.NameAt(_expressions.Count > 1 ? 1 : 0);
            var exprPick = _expressions.NameAt(_expressions.Count > 2 ? 2 : 0);
            _expressions.SetManualExpressions(new[] { exprName }, false);
            if (_motion.ActionCount > 1) _motion.PlayAction(_motion.ActionNameAt(1));
            var manualSettings = M6ManualSnapshot();
            Check(_settings.ClickPresetEntryForTest(PresetTexts.FromCurrentSave), "m6ui.wizardOpen",
                "click");
            yield return WaitReal(0.25f);
            Check(_settings.PresetWizardOpenForTest && _settings.PresetWizardStepForTest == 0,
                "m6ui.wizardStep0", "step=" + _settings.PresetWizardStepForTest);
            Capture("m6ui-wizard-expr");
            yield return WaitReal(0.3f);
            Check(_settings.ClickPresetWizardExpressionForTest(exprPick), "m6ui.wizardExpr", exprPick);
            yield return WaitReal(0.2f);
            Check(_settings.ClickPresetWizardButtonForTest(PresetTexts.Next), "m6ui.wizardNext1", "next");
            yield return WaitReal(0.25f);
            Check(_settings.HasPresetWizardSliderForTest("嘴型")
                && _settings.HasPresetWizardSliderForTest("左眼开")
                && _settings.HasPresetWizardSliderForTest("右眼开")
                && _settings.HasPresetWizardSliderForTest("左眉 Y")
                && _settings.HasPresetWizardSliderForTest("右眉 Y")
                && _settings.HasPresetWizardSliderForTest("头 X（左右）")
                && _settings.PresetSliderRoutersReadyForTest(), "m6ui.wizardSliders", "present");
            _settings.SetPresetWizardSliderForTest("ParamMouthForm", 0.5f);
            yield return null;
            _settings.SetPresetWizardSliderForTest("ParamEyeLOpen", 0.4f);
            yield return null;
            _settings.ClickPresetWizardSliderClearForTest("ParamEyeLOpen");
            yield return null;
            _settings.SetPresetWizardSliderForTest("ParamMouthForm", 0.5f);
            yield return null;
            _settings.SetPresetWizardSliderForTest("ParamBrowLY", -0.3f);
            yield return WaitReal(0.2f);
            Capture("m6ui-wizard-params");
            yield return WaitReal(0.3f);
            Check(_settings.ClickPresetWizardButtonForTest(PresetTexts.Next), "m6ui.wizardNext2", "next");
            yield return WaitReal(0.2f);
            var motionPick = _motion.ActionNameAt(_motion.ActionCount > 2 ? 2 : 1);
            Check(_settings.ClickPresetWizardActionForTest(motionPick), "m6ui.wizardMotion", motionPick);
            yield return WaitReal(0.2f);
            Check(_settings.ClickPresetWizardButtonForTest(PresetTexts.Next), "m6ui.wizardNext3", "next");
            yield return WaitReal(0.2f);
            Check(_settings.ClickPresetWizardChoiceForTest(true, PresetTexts.Duration20)
                && _settings.ClickPresetWizardChoiceForTest(false, PresetTexts.Fade05),
                "m6ui.wizardTiming", "20s/0.5s");
            yield return WaitReal(0.2f);
            Check(_settings.ClickPresetWizardButtonForTest(PresetTexts.Next), "m6ui.wizardNext4", "next");
            yield return WaitReal(0.25f);
            _settings.SetPresetWizardNameForTest("中文预设");
            yield return WaitReal(0.15f);
            Check(_settings.PresetWizardNameValueForTest == "中文预设"
                && string.IsNullOrEmpty(_settings.PresetNameErrorForTest), "m6ui.wizardName",
                "name=" + _settings.PresetWizardNameValueForTest + " err=" + _settings.PresetNameErrorForTest);
            Capture("m6ui-wizard-name");
            yield return WaitReal(0.3f);

            // 预览不落盘 + 结束预览回步骤 5
            var countBeforePreview = SettingsStore.Current.customPresets.Count;
            Check(_settings.ClickPresetWizardPreviewForTest(), "m6ui.previewClick", "click");
            yield return WaitReal(0.35f);
            Check(_settings.PresetPreviewActiveForTest && _settings.PresetPreviewBarVisibleForTest
                && SettingsStore.Current.customPresets.Count == countBeforePreview,
                "m6ui.previewState", "active=" + _settings.PresetPreviewActiveForTest
                + " bar=" + _settings.PresetPreviewBarVisibleForTest
                + " count=" + SettingsStore.Current.customPresets.Count);
            yield return WaitReal(0.6f);
            Check(Mathf.Abs(_bridge.Get("ParamMouthForm") - 0.5f) < 0.1f, "m6ui.previewParam",
                "mouth=" + F3(_bridge.Get("ParamMouthForm")));
            Capture("m6ui-preview-bar");
            yield return WaitReal(0.3f);
            Check(_settings.ClickPresetPreviewEndForTest(), "m6ui.previewEndClick", "click");
            yield return WaitReal(0.6f);
            Check(!_settings.PresetPreviewActiveForTest && _settings.PresetWizardOpenForTest
                && _settings.PresetWizardStepForTest == 4, "m6ui.previewReturn",
                "active=" + _settings.PresetPreviewActiveForTest
                + " step=" + _settings.PresetWizardStepForTest);
            yield return WaitM6Idle(true, 4f);

            // 保存并应用
            Check(_settings.ClickPresetWizardButtonForTest(PresetTexts.SaveAndApply),
                "m6ui.saveApplyClick", "click");
            yield return WaitReal(0.8f);
            var settings = SettingsStore.Current;
            var saved = settings.customPresets.FirstOrDefault(p => p.name == "中文预设");
            Check(saved != null && settings.customPresets.Count == 1, "m6ui.saved",
                "count=" + settings.customPresets.Count);
            if (saved == null) yield break;
            Check(saved.modelId == bigId && saved.expressionNames.Contains(exprPick)
                && saved.motionName == motionPick && Mathf.Abs(saved.duration - 20f) < 0.01f
                && Mathf.Abs(saved.fade - 0.5f) < 0.01f
                && saved.@params.Count == 2, "m6ui.savedFields",
                "model=" + saved.modelId + " expr=" + string.Join("+", saved.expressionNames.ToArray())
                + " motion=" + saved.motionName + " dur=" + saved.duration + " fade=" + saved.fade
                + " params=" + saved.@params.Count);
            Check(_presetRunner.IsActive && _presetRunner.ActivePresetId == saved.id, "m6ui.saveApplyActive",
                "active=" + _presetRunner.IsActive + " id=" + _presetRunner.ActivePresetId);
            Check(M6ManualSnapshot() == manualSettings, "m6ui.manualUntouched",
                M6ManualSnapshot());
            yield return WaitReal(0.5f);
            Check(Mathf.Abs(_bridge.Get("ParamMouthForm") - 0.5f) < 0.1f, "m6ui.saveApplyParam",
                "mouth=" + F3(_bridge.Get("ParamMouthForm")));
            var activeRows = _settings.PresetGroupRowTextsForTest();
            Check(activeRows.Any(t => t.Contains("正在应用：中文预设")), "m6ui.activeBanner",
                string.Join(";", activeRows.ToArray()));
            Capture("m6ui-bigfish-active");
            yield return WaitReal(0.3f);

            // 结束 active
            Check(_settings.ClickPresetActiveEndForTest(), "m6ui.endClick", "click");
            yield return WaitReal(0.7f);
            yield return WaitM6Idle(true, 4f);
            Check(!_presetRunner.IsActive, "m6ui.ended", "stage=" + _presetRunner.StageName);
            Capture("m6ui-bigfish-ended");
            yield return WaitReal(0.3f);

            // 应用 → 删除确认（取消/确认）active 恢复 + 空态
            _expressions.SetManualExpressions(new[] { exprName }, false);
            _motion.Play(0);
            yield return WaitReal(0.3f);
            var baseMouth = _bridge.Get("ParamMouthForm");
            Check(_settings.ClickPresetRowActionForTest(saved.id, PresetTexts.RowApply),
                "m6ui.applyRow", "click");
            yield return WaitReal(0.7f);
            Check(_presetRunner.IsActive, "m6ui.rowActive", "stage=" + _presetRunner.StageName);
            Check(_settings.ClickPresetRowActionForTest(saved.id, PresetTexts.RowDelete),
                "m6ui.deleteClick", "click");
            yield return WaitReal(0.25f);
            Check(_settings.PresetDeleteConfirmOpenForTest, "m6ui.deleteConfirmOpen", "open");
            Capture("m6ui-delete-confirm");
            yield return WaitReal(0.3f);
            Check(_settings.ClickPresetDeleteConfirmForTest(false), "m6ui.deleteCancel", "cancel");
            yield return WaitReal(0.15f);
            Check(!_settings.PresetDeleteConfirmOpenForTest, "m6ui.deleteCancelClosed", "closed");
            _settings.ClickPresetRowActionForTest(saved.id, PresetTexts.RowDelete);
            yield return WaitReal(0.15f);
            Check(_settings.ClickPresetDeleteConfirmForTest(true), "m6ui.deleteConfirm", "confirm");
            yield return WaitReal(0.8f);
            yield return WaitM6Idle(true, 4f);
            Check(SettingsStore.Current.customPresets.Count == 0 && !_presetRunner.IsActive
                && Mathf.Abs(_bridge.Get("ParamMouthForm") - baseMouth) < 0.08f,
                "m6ui.deleteActiveRestore",
                "count=" + SettingsStore.Current.customPresets.Count
                + " active=" + _presetRunner.IsActive
                + " mouth=" + F3(_bridge.Get("ParamMouthForm")) + "/" + F3(baseMouth));
            yield return WaitReal(0.25f);
            var afterDelete = _settings.PresetGroupRowTextsForTest();
            Check(afterDelete.Any(t => t.Contains(PresetTexts.EmptyTitle)), "m6ui.emptyAfterDelete",
                string.Join(";", afterDelete.ToArray()));
            Capture("m6ui-bigfish-empty-delete");
            yield return WaitReal(0.3f);

            // 切模型取消 active + 按新模型过滤
            SettingsStore.Current.customPresets.Add(MakeM6Preset("p_m6ui_switch", "切换取消", bigId, 30f, 0.25f,
                new List<string>(), string.Empty,
                new List<CustomPresetParam> { new CustomPresetParam { id = "ParamMouthForm", value = 0.8f } }));
            SettingsStore.Save();
            _settings.SelectGroup("显示");
            _settings.RebuildLayout();
            _settings.Open();
            _settings.SelectGroup(PresetTexts.GroupName);
            yield return WaitReal(0.25f);
            _settings.ClickPresetRowActionForTest("p_m6ui_switch", PresetTexts.RowApply);
            yield return WaitReal(0.6f);
            Check(_presetRunner.IsActive, "m6ui.switchBefore", "active");
            yield return SwitchModel(vivId, "m6ui_vivian");
            Check(!_presetRunner.IsActive && _host.CurrentId == vivId, "m6ui.switchCancel",
                "active=" + _presetRunner.IsActive + " id=" + _host.CurrentId);
            _settings.SelectGroup("显示");
            _settings.RebuildLayout();
            _settings.Open();
            _settings.SelectGroup(PresetTexts.GroupName);
            yield return WaitReal(0.3f);
            var vivEmpty = _settings.PresetGroupRowTextsForTest();
            Check(_settings.PresetRowTextsForTest().Count == 0
                && vivEmpty.Any(t => t.Contains(PresetTexts.EmptyTitle)),
                "m6ui.switchFiltered", string.Join(";", vivEmpty.ToArray()));
            Capture("m6ui-vivian-empty");
            yield return WaitReal(0.3f);

            // 薇薇安缺失提示 + 应用/结束
            SettingsStore.Current.customPresets.Add(new CustomPreset
            {
                id = "p_m6ui_viv",
                name = "薇薇安缺失",
                modelId = vivId,
                expressionNames = new List<string> { "＞＜" },
                motionName = "脱捕",
                duration = 30f,
                fade = 0.25f,
                createdAt = 1765800010000L,
                @params = new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "ParamMouthForm", value = 0.4f }
                }
            });
            SettingsStore.Save();
            _settings.SelectGroup("显示");
            _settings.RebuildLayout();
            _settings.Open();
            _settings.SelectGroup(PresetTexts.GroupName);
            yield return WaitReal(0.3f);
            var missingRows = _settings.PresetRowTextsForTest();
            Check(missingRows.Any(t => t.Contains("缺失：") && t.Contains("＞＜") && t.Contains("脱捕")),
                "m6ui.vivianMissing", string.Join(";", missingRows.ToArray()));
            Capture("m6ui-vivian-missing");
            yield return WaitReal(0.3f);
            Check(_settings.ClickPresetRowActionForTest("p_m6ui_viv", PresetTexts.RowApply),
                "m6ui.vivianApplyClick", "click");
            yield return WaitReal(0.7f);
            Check(_presetRunner.IsActive && Mathf.Abs(_bridge.Get("ParamMouthForm") - 0.4f) < 0.05f,
                "m6ui.vivianApply",
                "active=" + _presetRunner.IsActive + " mouth=" + F3(_bridge.Get("ParamMouthForm")));
            Capture("m6ui-vivian-active");
            yield return WaitReal(0.3f);

            // 画质重载：取消 active / 面板与列表仍可用
            _settings.SelectGroup("显示");
            yield return WaitReal(0.25f);
            var qualityClicked = ClickQualitySegment();
            Check(qualityClicked, "m6ui.qualityClick", "clicked");
            var reloadDeadline = Time.unscaledTime + 15f;
            while (Time.unscaledTime < reloadDeadline
                && (_presetRunner.IsActive || _host.CurrentId != vivId))
            {
                yield return null;
            }
            yield return WaitReal(1.2f);
            Check(!_presetRunner.IsActive && _host.CurrentId == vivId, "m6ui.qualityCancel",
                "active=" + _presetRunner.IsActive + " id=" + _host.CurrentId
                + " quality=" + SettingsStore.Current.quality);
            _settings.SelectGroup(PresetTexts.GroupName);
            yield return WaitReal(0.3f);
            Check(_settings.PresetGroupExistsForTest, "m6ui.afterQualityGroup", "exists");
            Capture("m6ui-quality-reloaded");
            yield return WaitReal(0.3f);

            _settings.SelectGroup("显示");
            _settings.Close();
            yield return WaitReal(0.3f);
            Summary("m6ui.done presets=" + SettingsStore.Current.customPresets.Count
                + " quality=" + SettingsStore.Current.quality + " errors=" + _errors.Count);
        }

        private bool ClickQualitySegment()
        {
            if (_settings == null) return false;
            var field = typeof(SettingsPanel).GetField("_segments",
                BindingFlags.Instance | BindingFlags.NonPublic);
            var segments = field != null ? field.GetValue(_settings) as IList : null;
            if (segments == null) return false;
            for (var i = 0; i < segments.Count; i++)
            {
                var row = segments[i];
                if (row == null) continue;
                var type = row.GetType();
                var titleField = type.GetField("Title",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var title = titleField != null ? titleField.GetValue(row) as string : null;
                if (title != "画质") continue;
                var buttonsField = type.GetField("Buttons",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var buttons = buttonsField != null ? buttonsField.GetValue(row) as Image[] : null;
                if (buttons == null || buttons.Length < 2) return false;
                var target = SettingsStore.Current.quality == 0 ? 1 : 0;
                if (target < 0 || target >= buttons.Length || buttons[target] == null) return false;
                var button = buttons[target].GetComponent<Button>();
                if (button == null) return false;
                button.onClick.Invoke();
                return true;
            }

            return false;
        }

        private IEnumerator RunM6Tune()
        {
            var modelsRoot = Path.Combine(Application.persistentDataPath, "models");
            Directory.CreateDirectory(modelsRoot);
            var bigId = ImportZip("test-bigfish.zip", modelsRoot);
            var vivId = ImportZip("test-vivian.zip", modelsRoot);
            Summary("m6tune.import big=" + bigId + " vivian=" + vivId);
            if (string.IsNullOrEmpty(bigId) || string.IsNullOrEmpty(vivId))
            {
                Check(false, "m6tune.import", "big=" + bigId + " viv=" + vivId);
                yield break;
            }

            _bridge = GetComponent<ParamBridge>();
            _mouth = GetComponent<MouthSync>();
            yield return WaitM6Runner();
            if (_presetRunner == null || _bridge == null || _mouth == null
                || _expressions == null || _motion == null || _sleep == null || _gaze == null)
            {
                Check(false, "m6tune.components",
                    "runner=" + (_presetRunner != null) + " bridge=" + (_bridge != null)
                    + " mouth=" + (_mouth != null) + " expr=" + (_expressions != null)
                    + " motion=" + (_motion != null) + " sleep=" + (_sleep != null)
                    + " gaze=" + (_gaze != null));
                yield break;
            }

            SettingsStore.Current.customPresets.Clear();
            SettingsStore.Current.autoMode = true;
            SettingsStore.Current.manualExpressions = new List<string>();
            SettingsStore.Current.manualMotion = string.Empty;
            SettingsStore.Current.smileEnabled = false;
            SettingsStore.Current.smileMouth = 0f;
            SettingsStore.Current.smileEyes = 0f;
            SettingsStore.Current.smileBrow = 0f;
            SettingsStore.Save();
            CloseSettings();

            yield return SwitchModel(bigId, "m6tune_bigfish");
            if (!_host.IsExternalLoaded || _host.CurrentId != bigId)
            {
                Check(false, "m6tune.bigfish.switch", "err=" + _host.LastError);
                yield break;
            }
            yield return RunTuneCapability("bigfish", bigId, 31);
            yield return RunTuneReadback("bigfish", bigId);
            yield return RunTunePriority("bigfish", bigId);
            yield return RunTuneMotionBaseline("bigfish", bigId);

            // active 时切模型：旧 touched 不写新模型。
            var settingsBefore = M6SettingsSnapshot();
            _bridge.TrySet("ParamMouthForm", 0.02f);
            _bridge.TrySet("ParamAngleX", 0f);
            var switchPreset = MakeM6Preset("p_tune_switch", "切模型", bigId, 30f, 0f,
                new List<string>(), string.Empty,
                new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "TongueOut", value = 0.7f },
                    new CustomPresetParam { id = "ParamAngleX", value = 17f },
                    new CustomPresetParam { id = "ParamEyeBallX", value = -0.45f }
                });
            var switchApplied = _presetRunner.Apply(switchPreset);
            yield return WaitReal(0.25f);
            var switchActive = switchApplied && _presetRunner.IsActive
                && Mathf.Abs(_bridge.Get("ParamAngleX") - 17f) < 0.6f;
            yield return SwitchModel(vivId, "m6tune_vivian");
            yield return null;
            yield return null;
            var switchOk = !_presetRunner.IsActive && !_presetRunner.HasPresetLayer
                && Mathf.Abs(_bridge.Get("ParamAngleX") - 17f) > 1f
                && settingsBefore == M6SettingsSnapshot();
            Check(switchActive && switchOk && _host.CurrentId == vivId,
                "m6tune.switchActive", "active=" + switchActive + " ok=" + switchOk
                + " id=" + _host.CurrentId + " angle=" + F3(_bridge.Get("ParamAngleX")));
            Summary("m6tune.switch active=" + switchActive + " ok=" + switchOk);

            yield return RunTuneCapability("vivian", vivId, 13);
            yield return RunTuneReadback("vivian", vivId);
            yield return RunTuneMissing(vivId);
            yield return ResetTuneParams();
            Summary("m6tune.done errors=" + _errors.Count + " nan=" + _anyNan
                + " quality=" + SettingsStore.Current.quality);
        }

        private IEnumerator RunTuneCapability(string tag, string modelId, int expected)
        {
            var supported = new List<string>();
            var missing = new List<string>();
            for (var i = 0; i < CustomPresetCatalog.ParamSpecs.Length; i++)
            {
                var spec = CustomPresetCatalog.ParamSpecs[i];
                if (_bridge.Find(spec.Id) != null) supported.Add(spec.Id);
                else missing.Add(spec.Id);
            }
            Check(supported.Count == expected && missing.Count == 31 - expected,
                "m6tune.cap." + tag, "supported=" + supported.Count + " missing=" + missing.Count);
            Summary("m6tune.cap." + tag + " supported=" + supported.Count
                + " missing=" + missing.Count + " model=" + modelId);
            yield return null;
        }

        private IEnumerator RunTuneReadback(string tag, string modelId)
        {
            var ratios = new[] { -1f, 0f, 1f };
            for (var s = 0; s < CustomPresetCatalog.ParamSpecs.Length; s++)
            {
                var spec = CustomPresetCatalog.ParamSpecs[s];
                var parameter = _bridge.Find(spec.Id);
                if (parameter == null) continue;
                var detail = new List<string>();
                var paramOk = true;
                for (var r = 0; r < ratios.Length; r++)
                {
                    if (_presetRunner.HasPresetLayer) _presetRunner.End("rb");
                    _bridge.TrySet(spec.Id, parameter.DefaultValue);
                    var requested = CustomPresetCatalog.RatioToValue(ratios[r],
                        parameter.MinimumValue, parameter.DefaultValue, parameter.MaximumValue);
                    var expected = Mathf.Clamp(requested,
                        parameter.MinimumValue, parameter.MaximumValue);
                    var preset = MakeM6Preset("p_tune_rb_" + spec.Id + "_" + r, "rb", modelId,
                        30f, 0f, new List<string>(), string.Empty,
                        new List<CustomPresetParam>
                        {
                            new CustomPresetParam { id = spec.Id, value = requested }
                        });
                    var applied = _presetRunner.Apply(preset);
                    yield return null;
                    var immediate = _bridge.Get(spec.Id);
                    yield return null;
                    var next = _bridge.Get(spec.Id);
                    for (var f = 0; f < 3; f++) yield return null;
                    var later = _bridge.Get(spec.Id);
                    var near = Mathf.Abs(immediate - expected) <= 0.006f
                        && Mathf.Abs(next - expected) <= 0.006f
                        && Mathf.Abs(later - expected) <= 0.006f;
                    if (!applied || !near) paramOk = false;
                    detail.Add(ratios[r].ToString("0") + ":" + requested.ToString("0.000")
                        + "/" + immediate.ToString("0.000") + "/" + next.ToString("0.000")
                        + "/" + later.ToString("0.000") + (applied ? "" : "/applyFalse"));
                    _presetRunner.End("rb");
                    _bridge.TrySet(spec.Id, parameter.DefaultValue);
                }
                Check(paramOk, "m6tune.readback." + tag + "." + spec.Id,
                    string.Join(";", detail.ToArray()));
                Debug.Log("CI_TUNE_READBACK model=" + tag + " id=" + spec.Id
                    + " owner=preset skip=none ok=" + paramOk + " "
                    + string.Join(";", detail.ToArray()));
            }
            yield return WaitPresetClean(2.5f);
            yield return ResetTuneParams();
            yield return null;
        }

        private IEnumerator RunTunePriority(string tag, string modelId)
        {
            var settingsBefore = M6SettingsSnapshot();
            // 口型：未 touched 继续动，touched 由预设接管；释放不盲写。
            _mouth.Speak("你好呀", 4f);
            var pMouthUntouched = MakeM6Preset("p_tune_mu", "口型", modelId, 30f, 0f,
                new List<string>(), string.Empty,
                new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "ParamMouthForm", value = 0.62f }
                });
            _presetRunner.Apply(pMouthUntouched);
            yield return WaitReal(0.25f);
            Check(Mathf.Abs(_bridge.Get("ParamMouthOpenY")) > 0.03f
                && Mathf.Abs(_bridge.Get("ParamMouthForm") - 0.62f) < 0.04f,
                "m6tune.prio.mouthUntouched", "open=" + F3(_bridge.Get("ParamMouthOpenY"))
                + " form=" + F3(_bridge.Get("ParamMouthForm")));
            _mouth.Stop();
            _presetRunner.End("mu");
            yield return WaitPresetClean(2.5f);

            _mouth.Speak("你好呀", 4f);
            var pMouthOpen = MakeM6Preset("p_tune_mo", "张口", modelId, 30f, 0f,
                new List<string>(), string.Empty,
                new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "ParamMouthOpenY", value = 0.85f }
                });
            _presetRunner.Apply(pMouthOpen);
            yield return WaitReal(0.25f);
            var heldMouth = Mathf.Abs(_bridge.Get("ParamMouthOpenY") - 0.85f) < 0.04f;
            _presetRunner.End("mo");
            yield return WaitReal(0.2f);
            var mouthAfter = _bridge.Get("ParamMouthOpenY");
            Check(heldMouth && Mathf.Abs(mouthAfter - 0.85f) > 0.02f,
                "m6tune.prio.mouthTouched", "held=" + heldMouth + " after=" + F3(mouthAfter));
            _mouth.Stop();
            yield return WaitPresetClean(2.5f);

            // 笑容：预设 touched 优先；释放交回 smile。
            _expressions.ConfigureSmile(true, -0.5f, 0.5f, 0.2f);
            var pSmile = MakeM6Preset("p_tune_smile", "笑容", modelId, 30f, 0f,
                new List<string>(), string.Empty,
                new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "ParamMouthForm", value = 0.8f },
                    new CustomPresetParam { id = "ParamEyeLOpen", value = 0.85f }
                });
            _presetRunner.Apply(pSmile);
            yield return WaitReal(0.25f);
            var smileHeld = Mathf.Abs(_bridge.Get("ParamMouthForm") - 0.8f) < 0.04f
                && Mathf.Abs(_bridge.Get("ParamEyeLOpen") - 0.85f) < 0.04f;
            _presetRunner.End("smile");
            yield return WaitReal(0.2f);
            var smileTakeover = Mathf.Abs(_bridge.Get("ParamMouthForm") - (-0.5f)) < 0.16f
                && Mathf.Abs(_bridge.Get("EyeSmile") - 0.5f) < 0.16f;
            Check(smileHeld && smileTakeover, "m6tune.prio.smile",
                "held=" + smileHeld + " takeover=" + smileTakeover
                + " mouth=" + F3(_bridge.Get("ParamMouthForm"))
                + " eyeSmile=" + F3(_bridge.Get("EyeSmile"))
                + " eyeL=" + F3(_bridge.Get("ParamEyeLOpen")));
            _expressions.ConfigureSmile(false, 0f, 0f, 0f);
            yield return WaitPresetClean(2.5f);

            // 视线/头：touched 保持、未 touched 跟随；释放交回 gaze。
            _gaze.SetGazeForTest(new Vector2(0.8f, 0.5f), true);
            _gaze.StepFollowForTest(1f);
            var pGaze = MakeM6Preset("p_tune_gaze", "视线", modelId, 30f, 0f,
                new List<string>(), string.Empty,
                new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "ParamEyeBallX", value = -0.6f },
                    new CustomPresetParam { id = "ParamAngleX", value = -20f }
                });
            _presetRunner.Apply(pGaze);
            yield return WaitReal(0.25f);
            var gazeHeld = Mathf.Abs(_bridge.Get("ParamEyeBallX") - (-0.6f)) < 0.06f
                && Mathf.Abs(_bridge.Get("ParamAngleX") - (-20f)) < 0.8f;
            var gazeUntouched = Mathf.Abs(_bridge.Get("ParamEyeBallY")) > 0.05f
                && Mathf.Abs(_bridge.Get("ParamAngleY")) > 0.2f;
            _presetRunner.End("gaze");
            yield return WaitReal(0.25f);
            var gazeAfterX = _bridge.Get("ParamEyeBallX");
            var gazeAfterAngle = _bridge.Get("ParamAngleX");
            var gazeTakeover = Mathf.Abs(gazeAfterX - (-0.6f)) > 0.05f
                && Mathf.Abs(gazeAfterAngle - (-20f)) > 1f;
            Check(gazeHeld && gazeUntouched && gazeTakeover, "m6tune.prio.gaze",
                "held=" + gazeHeld + " untouched=" + gazeUntouched
                + " takeover=" + gazeTakeover + " after=" + F3(gazeAfterX)
                + "/" + F3(gazeAfterAngle));
            _gaze.SetGazeForTest(Vector2.zero, false);
            _gaze.StepFollowForTest(1f);
            yield return WaitPresetClean(2.5f);

            // 睡眠/唤醒：ActiveStage 整体跳过，醒后恢复。
            var pSleep = MakeM6Preset("p_tune_sleep", "睡眠", modelId, 30f, 0f,
                new List<string>(), string.Empty,
                new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "ParamMouthForm", value = 0.65f },
                    new CustomPresetParam { id = "ParamBrowLY", value = 0.4f },
                    new CustomPresetParam { id = "TongueOut", value = 0.66f }
                });
            _bridge.TrySet("TongueOut", 0.12f);
            _presetRunner.Apply(pSleep);
            yield return WaitReal(0.25f);
            var sleepActive = Mathf.Abs(_bridge.Get("ParamMouthForm") - 0.65f) < 0.04f
                && Mathf.Abs(_bridge.Get("TongueOut") - 0.66f) < 0.04f;
            _sleep.ForceStage("asleep");
            _bridge.TrySet("ParamMouthForm", 0.02f);
            _bridge.TrySet("ParamBrowLY", -0.3f);
            _bridge.TrySet("TongueOut", 0.12f);
            yield return WaitReal(0.25f);
            var sleepSkip = Mathf.Abs(_bridge.Get("TongueOut") - 0.12f) < 0.04f
                && Mathf.Abs(_bridge.Get("ParamMouthForm") - 0.65f) > 0.03f
                && Mathf.Abs(_bridge.Get("ParamBrowLY") - 0.4f) > 0.03f;
            _sleep.ForceStage("awake");
            yield return WaitReal(0.3f);
            var wakeResume = Mathf.Abs(_bridge.Get("ParamMouthForm") - 0.65f) < 0.04f
                && Mathf.Abs(_bridge.Get("ParamBrowLY") - 0.4f) < 0.04f
                && Mathf.Abs(_bridge.Get("TongueOut") - 0.66f) < 0.04f;
            Check(sleepActive && sleepSkip && wakeResume, "m6tune.prio.sleep",
                "active=" + sleepActive + " skip=" + sleepSkip + " wake=" + wakeResume
                + " tongue=" + F3(_bridge.Get("TongueOut")));
            _presetRunner.End("sleep");
            yield return WaitPresetClean(3f);
            Check(settingsBefore == M6SettingsSnapshot(), "m6tune.prio.settings",
                M6SettingsSnapshot());
            yield return ResetTuneParams();
            Summary("m6tune.prio done");
        }

        private IEnumerator RunTuneMotionBaseline(string tag, string modelId)
        {
            if (_motion == null || !_motion.HasAction("脱捕") || _motion.RuntimeSampler == null)
            {
                Check(false, "m6tune.motion.setup", "sampler=" + (_motion != null && _motion.RuntimeSampler != null));
                yield break;
            }
            yield return ResetTuneParams();
            _bridge.TrySet("ParamMouthForm", 0.11f);
            _bridge.TrySet("ParamMouthOpenY", 0.09f);
            var preset = MakeM6Preset("p_tune_action", "动作", modelId, 30f, 0f,
                new List<string>(), string.Empty,
                new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "ParamMouthForm", value = 0.72f },
                    new CustomPresetParam { id = "ParamMouthOpenY", value = 0.62f }
                });
            _presetRunner.Apply(preset);
            _motion.PlayAction("脱捕");
            yield return WaitReal(0.3f);
            var held = Mathf.Abs(_bridge.Get("ParamMouthForm") - 0.72f) < 0.04f
                && Mathf.Abs(_bridge.Get("ParamMouthOpenY") - 0.62f) < 0.04f;
            var sampler = _motion.RuntimeSampler;
            var baseField = typeof(RuntimeMotionSampler).GetField("_baseline",
                BindingFlags.Instance | BindingFlags.NonPublic);
            var baseline = baseField != null ? baseField.GetValue(sampler) as Dictionary<string, float> : null;
            var formBase = baseline != null && baseline.ContainsKey("ParamMouthForm")
                ? baseline["ParamMouthForm"] : -999f;
            var openBase = baseline != null && baseline.ContainsKey("ParamMouthOpenY")
                ? baseline["ParamMouthOpenY"] : -999f;
            var baseOk = Mathf.Abs(formBase - 0.11f) < 0.05f && Mathf.Abs(openBase - 0.09f) < 0.05f;
            Check(held && baseOk, "m6tune.motion.baseline",
                "held=" + held + " base=" + F3(formBase) + "/" + F3(openBase));
            _presetRunner.End("action");
            yield return WaitReal(0.35f);
            var after = _bridge.Get("ParamMouthForm");
            Check(Mathf.Abs(after - 0.72f) > 0.02f, "m6tune.motion.release",
                "mouth=" + F3(after) + " action=" + _motion.CurrentAction);
            _motion.Play(0);
            yield return WaitReal(0.35f);
            yield return WaitPresetClean(3f);
            yield return ResetTuneParams();
            Summary("m6tune.motion baseline=" + F3(formBase) + "/" + F3(openBase)
                + " held=" + held);
        }

        private IEnumerator RunTuneMissing(string modelId)
        {
            var onlyMissing = MakeM6Preset("p_tune_missing_only", "缺参", modelId, 30f, 0f,
                new List<string>(), string.Empty,
                new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "TongueOut", value = 0.8f },
                    new CustomPresetParam { id = "ShockL", value = 0.6f }
                });
            var rejected = !_presetRunner.Apply(onlyMissing) && !_presetRunner.IsActive;
            var mixed = MakeM6Preset("p_tune_missing_mix", "混合缺参", modelId, 30f, 0f,
                new List<string>(), string.Empty,
                new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "TongueOut", value = 0.8f },
                    new CustomPresetParam { id = "ParamMouthForm", value = 0.42f }
                });
            var applied = _presetRunner.Apply(mixed);
            yield return null;
            yield return null;
            var mouth = _bridge.Get("ParamMouthForm");
            Check(rejected && applied && Mathf.Abs(mouth - 0.42f) < 0.04f,
                "m6tune.vivian.missing", "rejected=" + rejected + " applied=" + applied
                + " mouth=" + F3(mouth));
            _presetRunner.End("missing");
            yield return WaitPresetClean(3f);
            yield return ResetTuneParams();
        }

        private IEnumerator RunM6Sleep()
        {
            var modelsRoot = Path.Combine(Application.persistentDataPath, "models");
            Directory.CreateDirectory(modelsRoot);
            var bigId = ImportZip("test-bigfish.zip", modelsRoot);
            var vivId = ImportZip("test-vivian.zip", modelsRoot);
            Summary("m6sleep.import big=" + bigId + " vivian=" + vivId);
            if (string.IsNullOrEmpty(bigId) || string.IsNullOrEmpty(vivId))
            {
                Check(false, "m6sleep.import", "big=" + bigId + " viv=" + vivId);
                yield break;
            }
            _bridge = GetComponent<ParamBridge>();
            _mouth = GetComponent<MouthSync>();
            yield return WaitM6Runner();
            if (_presetRunner == null || _bridge == null || _mouth == null || _gaze == null
                || _motion == null || _expressions == null || _sleep == null)
            {
                Check(false, "m6sleep.components", "missing components");
                yield break;
            }
            CloseSettings();
            SettingsStore.Current.autoMode = false;
            SettingsStore.Current.manualExpressions = new List<string>();
            SettingsStore.Current.manualMotion = string.Empty;
            SettingsStore.Current.smileEnabled = false;
            SettingsStore.Current.smileMouth = 0f;
            SettingsStore.Current.smileEyes = 0f;
            SettingsStore.Current.smileBrow = 0f;
            SettingsStore.Save();
            _mouth.Stop();
            _gaze.SetGazeForTest(Vector2.zero, false);
            _expressions.ConfigureSmile(false, 0f, 0f, 0f);
            _expressions.ClearManualExpressions();
            _motion.Play(0);
            yield return SwitchModel(bigId, "m6sleep_bigfish");
            yield return RunSleepDeviceCase("bigfish", bigId);
            yield return SwitchModel(vivId, "m6sleep_vivian");
            yield return RunSleepDeviceCase("vivian", vivId);
            yield return ResetTuneParams();
            Summary("m6sleep.done errors=" + _errors.Count + " nan=" + _anyNan);
        }

        private IEnumerator RunSleepDeviceCase(string tag, string modelId)
        {
            _sleep.ForceStage("awake");
            _bridge.TrySet("ParamBrowLY", 0.03f);
            yield return WaitReal(0.2f);
            var preset = MakeM6Preset("p_sleepdev_" + tag, "sleepdev", modelId, 1.5f, 0.25f,
                new List<string>(), string.Empty,
                new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "ParamBrowLY", value = 0.7f }
                });
            var applied = _presetRunner.Apply(preset);
            yield return WaitReal(0.55f);
            var active = applied && _presetRunner.IsActive
                && Mathf.Abs(_bridge.Get("ParamBrowLY") - 0.7f) < 0.05f;

            // P2-1：drowsy 跳过预设，醒来恢复。
            _sleep.ForceStage("drowsy");
            yield return WaitReal(0.1f);
            _bridge.TrySet("ParamBrowLY", 0.22f);
            yield return WaitReal(0.25f);
            var drowsySkip = Mathf.Abs(_bridge.Get("ParamBrowLY") - 0.22f) < 0.05f
                && Mathf.Abs(_bridge.Get("ParamBrowLY") - 0.7f) > 0.1f;
            _sleep.ForceStage("awake");
            yield return WaitReal(0.3f);
            var drowsyResume = Mathf.Abs(_bridge.Get("ParamBrowLY") - 0.7f) < 0.05f;

            // P2-2：睡眠中到期，cleanup 不冻结；睡眠帧不写 cleanup，醒来补完整 1.2s。
            _sleep.ForceStage("asleep");
            yield return WaitReal(0.1f);
            _bridge.TrySet("ParamBrowLY", 0.42f);
            yield return WaitReal(2.2f);
            var sleepHold = !_presetRunner.IsActive && _presetRunner.IsCleaningUp
                && Mathf.Abs(_bridge.Get("ParamBrowLY") - 0.42f) < 0.05f;
            _sleep.ForceStage("awake");
            yield return WaitReal(0.2f);
            var wakeCleaning = _presetRunner.IsCleaningUp
                && Mathf.Abs(_bridge.Get("ParamBrowLY") - 0.03f) < 0.06f;
            yield return WaitReal(0.75f);
            var stillCleaning = _presetRunner.IsCleaningUp
                && Mathf.Abs(_bridge.Get("ParamBrowLY") - 0.03f) < 0.06f;
            yield return WaitReal(0.75f);
            var cleanupDone = !_presetRunner.IsCleaningUp
                && Mathf.Abs(_bridge.Get("ParamBrowLY") - 0.03f) < 0.06f;
            yield return WaitReal(0.5f);
            var noResidue = !_presetRunner.IsCleaningUp && !_presetRunner.HasPresetLayer
                && Mathf.Abs(_bridge.Get("ParamBrowLY") - 0.03f) < 0.06f;
            Check(active && drowsySkip && drowsyResume && sleepHold && wakeCleaning
                && stillCleaning && cleanupDone && noResidue, "m6sleep." + tag,
                "active=" + active + " drowsySkip=" + drowsySkip + " resume=" + drowsyResume
                + " sleepHold=" + sleepHold + " wakeClean=" + wakeCleaning
                + " stillClean=" + stillCleaning + " done=" + cleanupDone
                + " residue=" + !noResidue);
            Debug.Log("CI_SLEEP_DEV model=" + tag + " active=" + active
                + " drowsySkip=" + drowsySkip + " drowsyResume=" + drowsyResume
                + " sleepHold=" + sleepHold + " wakeClean=" + wakeCleaning
                + " stillClean=" + stillCleaning + " cleanupDone=" + cleanupDone
                + " noResidue=" + noResidue);
            if (_presetRunner.IsActive) _presetRunner.End("sleepdev");
            yield return WaitPresetClean(3f);
            _bridge.ResetToDefault("ParamBrowLY");
            _sleep.ForceStage("awake");
            yield return null;
        }

        private IEnumerator RunM6Pixels()
        {
            var modelsRoot = Path.Combine(Application.persistentDataPath, "models");
            Directory.CreateDirectory(modelsRoot);
            var bigId = ImportZip("test-bigfish.zip", modelsRoot);
            var vivId = ImportZip("test-vivian.zip", modelsRoot);
            Summary("m6pixels.import big=" + bigId + " vivian=" + vivId);
            if (string.IsNullOrEmpty(bigId) || string.IsNullOrEmpty(vivId))
            {
                Check(false, "m6pixels.import", "big=" + bigId + " viv=" + vivId);
                yield break;
            }
            _bridge = GetComponent<ParamBridge>();
            _mouth = GetComponent<MouthSync>();
            yield return WaitM6Runner();
            if (_presetRunner == null || _bridge == null || _mouth == null || _gaze == null
                || _motion == null || _expressions == null)
            {
                Check(false, "m6pixels.components", "missing components");
                yield break;
            }
            CloseSettings();
            SettingsStore.Current.autoMode = true;
            SettingsStore.Current.smileEnabled = false;
            SettingsStore.Current.swayEnabled = false;
            SettingsStore.Current.blinkEnabled = false;
            SettingsStore.Save();
            _mouth.Stop();
            _gaze.SetGazeForTest(Vector2.zero, false);
            _expressions.ConfigureSmile(false, 0f, 0f, 0f);
            _expressions.ClearManualExpressions();
            _motion.Play(0);
            var canvases = FindObjectsOfType<Canvas>(true);
            var canvasStates = new List<bool>();
            for (var i = 0; i < canvases.Length; i++)
            {
                canvasStates.Add(canvases[i] != null && canvases[i].enabled);
                if (canvases[i] != null) canvases[i].enabled = false;
            }
            yield return WaitReal(0.35f);

            var oracleId = _host.CurrentId ?? string.Empty;
            Summary("m6pixels.oracle id=" + oracleId + " model=" + (_host.CurrentModel != null));
            if (_host.CurrentModel != null)
            {
                yield return RunPixelModel("oracle", oracleId);
            }
            yield return SwitchModel(bigId, "m6pixels_bigfish");
            yield return RunPixelModel("bigfish", bigId);
            yield return SwitchModel(vivId, "m6pixels_vivian");
            yield return RunPixelModel("vivian", vivId);

            for (var i = 0; i < canvases.Length && i < canvasStates.Count; i++)
            {
                if (canvases[i] != null) canvases[i].enabled = canvasStates[i];
            }
            yield return ResetTuneParams();
            Summary("m6pixels.done errors=" + _errors.Count + " nan=" + _anyNan);
        }

        // 像素验证：脸部 ROI（屏幕归一化，y 从顶部算）覆盖大肥鱼/薇薇安/oracle 的脸部区域；
        // 所有阈值按 ROI 面积与基线噪声归一，不用整帧/绝对像素数。
        private static readonly Rect PixelFaceRoi = new Rect(0.30f, 0.08f, 0.40f, 0.38f);
        private const float PixelMinEffectFraction = 0.0008f;
        private const float PixelMinEffectMean = 0.0005f;
        private const int PixelTrials = 2;

        private sealed class PixelTrialResult
        {
            public int Trial;
            public int EffectPixels;
            public int RoiPixels;
            public int BasePixels;
            public int HighBasePixels;
            public int CrossBasePixels;
            public float EffectMean;
            public float BaseMean;
            public float HighBaseMean;
            public float CrossBaseMean;
            public float EffectRatio;
            public bool StableLow;
            public bool StableHigh;
            public int LowFrames;
            public int HighFrames;
            public float LowReadback;
            public float HighReadback;
            public bool Visual;
            public Texture2D LowTexture;
            public Texture2D HighTexture;
        }

        private IEnumerator RunPixelModel(string tag, string modelId)
        {
            SetupPixelFreeze();
            yield return null;
            foreach (var ctrl in FindObjectsOfType<CubismUpdateController>())
            {
                if (ctrl != null) ctrl.Refresh();
            }
            yield return ResetTuneParams();
            // 先等整个画面在模型切换/冻结后稳定，避免首轮 trial 把入场过渡当噪声。
            yield return CaptureStableFace((tex, bp, bm, frames, stable) =>
            {
                if (tex != null) Destroy(tex);
            }, 90);
            var total = 0;
            var visualCount = 0;
            var invalid = new List<string>();
            for (var s = 0; s < CustomPresetCatalog.ParamSpecs.Length; s++)
            {
                var spec = CustomPresetCatalog.ParamSpecs[s];
                var parameter = _bridge.Find(spec.Id);
                if (parameter == null) continue;
                total++;
                if (_presetRunner.HasPresetLayer) _presetRunner.End("pix");
                _bridge.TrySet(spec.Id, parameter.DefaultValue);
                yield return null;

                var needOpenMouth = spec.Group == "嘴" && spec.Id != "ParamMouthOpenY";
                var trials = new List<PixelTrialResult>();
                PixelTrialResult firstTrial = null;
                var attempt = 0;
                while (trials.Count < PixelTrials && attempt < 4)
                {
                    attempt++;
                    var t = trials.Count;
                    var result = new PixelTrialResult { Trial = attempt };
                    if (_presetRunner.HasPresetLayer) _presetRunner.End("pix");
                    var lowPreset = MakePixelPreset(modelId, "p_pix_lo_" + spec.Id + "_" + t,
                        spec.Id, RatioForPixel(parameter, -1f), needOpenMouth);
                    _presetRunner.Apply(lowPreset);
                    yield return null;
                    yield return null;
                    yield return null;
                    Texture2D low = null;
                    int lowBasePixels = 0;
                    float lowBaseMean = 0f;
                    int lowFrames = 0;
                    var lowStable = false;
                    yield return CaptureStableFace((tex, bp, bm, frames, stable) =>
                    {
                        low = tex;
                        lowBasePixels = bp;
                        lowBaseMean = bm;
                        lowFrames = frames;
                        lowStable = stable;
                    });
                    result.LowReadback = _bridge.Get(spec.Id);

                    if (_presetRunner.HasPresetLayer) _presetRunner.End("pix");
                    var highPreset = MakePixelPreset(modelId, "p_pix_hi_" + spec.Id + "_" + t,
                        spec.Id, RatioForPixel(parameter, 1f), needOpenMouth);
                    _presetRunner.Apply(highPreset);
                    yield return null;
                    yield return null;
                    yield return null;
                    Texture2D high = null;
                    int highBasePixels = 0;
                    float highBaseMean = 0f;
                    int highFrames = 0;
                    var highStable = false;
                    yield return CaptureStableFace((tex, bp, bm, frames, stable) =>
                    {
                        high = tex;
                        highBasePixels = bp;
                        highBaseMean = bm;
                        highFrames = frames;
                        highStable = stable;
                    });
                    result.HighReadback = _bridge.Get(spec.Id);
                    if (low == null || high == null)
                    {
                        if (low != null) Destroy(low);
                        if (high != null) Destroy(high);
                        continue;
                    }

                    int effectPixels, roiPixels;
                    float effectMean;
                    CompareFaceRoi(low, high, out effectPixels, out effectMean, out roiPixels);
                    result.EffectPixels = effectPixels;
                    result.RoiPixels = roiPixels;
                    result.EffectMean = effectMean;
                    result.EffectRatio = roiPixels > 0 ? effectPixels / (float)roiPixels : 0f;
                    result.BasePixels = lowBasePixels;
                    result.BaseMean = lowBaseMean;
                    result.HighBasePixels = highBasePixels;
                    result.HighBaseMean = highBaseMean;
                    result.StableLow = lowStable;
                    result.StableHigh = highStable;
                    result.LowFrames = lowFrames;
                    result.HighFrames = highFrames;
                    if (t == 0) firstTrial = result;
                    else if (firstTrial != null && firstTrial.LowTexture != null)
                    {
                        // 两次 trial 的基线回看（应稳定为 0/0），用于记录跨次噪声。
                        int crossPixels, crossRoi;
                        float crossMean;
                        CompareFaceRoi(firstTrial.LowTexture, low, out crossPixels,
                            out crossMean, out crossRoi);
                        result.CrossBasePixels = crossPixels;
                        result.CrossBaseMean = crossMean;
                    }
                    var noisePixels = Mathf.Max(Mathf.Max(lowBasePixels, highBasePixels),
                        result.CrossBasePixels);
                    var noiseMean = Mathf.Max(Mathf.Max(lowBaseMean, highBaseMean),
                        result.CrossBaseMean);
                    result.Visual = lowStable && highStable
                        && effectPixels > noisePixels
                        && result.EffectRatio >= PixelMinEffectFraction
                        && effectMean > noiseMean * 2f + PixelMinEffectMean;
                    result.LowTexture = low;
                    result.HighTexture = high;
                    Debug.Log("CI_TUNE_PIXEL_TRIAL model=" + tag + " id=" + spec.Id
                        + " trial=" + attempt
                        + " low=" + result.LowReadback.ToString("0.000")
                        + " high=" + result.HighReadback.ToString("0.000")
                        + " effectPixels=" + effectPixels + " roiPixels=" + roiPixels
                        + " effectRatio=" + result.EffectRatio.ToString("0.000000")
                        + " effectMean=" + effectMean.ToString("0.000000")
                        + " basePixels=" + result.BasePixels + " baseMean=" + result.BaseMean.ToString("0.000000")
                        + " highBasePixels=" + result.HighBasePixels
                        + " highBaseMean=" + result.HighBaseMean.ToString("0.000000")
                        + " crossBasePixels=" + result.CrossBasePixels
                        + " crossBaseMean=" + result.CrossBaseMean.ToString("0.000000")
                        + " stableLow=" + result.StableLow + " stableHigh=" + result.StableHigh
                        + " lowFrames=" + lowFrames + " highFrames=" + highFrames
                        + " openMouth=" + needOpenMouth + " visual=" + result.Visual);
                    if (!result.StableLow || !result.StableHigh)
                    {
                        // 基线未稳定不算一次有效重复；丢弃并重试，避免把入场/抖动当结论。
                        if (low != null) Destroy(low);
                        if (high != null) Destroy(high);
                        continue;
                    }
                    trials.Add(result);
                }

                if (trials.Count == 0)
                {
                    invalid.Add(spec.Id);
                    continue;
                }
                var votes = 0;
                var ratioMin = float.MaxValue;
                var ratioSum = 0f;
                var meanSum = 0f;
                for (var i = 0; i < trials.Count; i++)
                {
                    if (trials[i].Visual) votes++;
                    ratioMin = Mathf.Min(ratioMin, trials[i].EffectRatio);
                    ratioSum += trials[i].EffectRatio;
                    meanSum += trials[i].EffectMean;
                }
                var visual = votes == trials.Count;
                if (visual) visualCount++;
                else invalid.Add(spec.Id);
                var ratioAvg = ratioSum / trials.Count;
                var meanAvg = meanSum / trials.Count;
                Debug.Log("CI_TUNE_PIXEL model=" + tag + " id=" + spec.Id
                    + " trials=" + trials.Count + " visualVotes=" + votes
                    + " visual=" + visual
                    + " roiPixels=" + trials[0].RoiPixels
                    + " effectRatioMin=" + ratioMin.ToString("0.000000")
                    + " effectRatioAvg=" + ratioAvg.ToString("0.000000")
                    + " effectMeanAvg=" + meanAvg.ToString("0.000000")
                    + " basePixelsMax=" + MaxTrialBase(trials)
                    + " baseMeanMax=" + MaxTrialBaseMean(trials).ToString("0.000000")
                    + " crossBasePixelsMax=" + MaxTrialCross(trials)
                    + " openMouth=" + needOpenMouth
                    + " roi=" + PixelFaceRoi.xMin.ToString("0.00") + ","
                    + PixelFaceRoi.yMin.ToString("0.00") + ","
                    + PixelFaceRoi.width.ToString("0.00") + ","
                    + PixelFaceRoi.height.ToString("0.00"));
                var last = trials[trials.Count - 1];
                TrySavePixel("pix-" + tag + "-" + spec.Id + "-0.png", last.LowTexture);
                TrySavePixel("pix-" + tag + "-" + spec.Id + "-1.png", last.HighTexture);
                for (var i = 0; i < trials.Count; i++)
                {
                    if (trials[i].LowTexture != null) Destroy(trials[i].LowTexture);
                    if (trials[i].HighTexture != null) Destroy(trials[i].HighTexture);
                }
                _presetRunner.End("pix");
                _bridge.TrySet(spec.Id, parameter.DefaultValue);
            }
            yield return WaitPresetClean(3f);
            yield return ResetTuneParams();
            Summary("m6pixels." + tag + " total=" + total + " visual=" + visualCount
                + " invalid=" + (invalid.Count > 0 ? string.Join(",", invalid.ToArray()) : "none"));
        }

        private static int MaxTrialBase(List<PixelTrialResult> trials)
        {
            var max = 0;
            for (var i = 0; i < trials.Count; i++)
            {
                if (trials[i].BasePixels > max) max = trials[i].BasePixels;
                if (trials[i].HighBasePixels > max) max = trials[i].HighBasePixels;
            }
            return max;
        }

        private static float MaxTrialBaseMean(List<PixelTrialResult> trials)
        {
            var max = 0f;
            for (var i = 0; i < trials.Count; i++)
            {
                if (trials[i].BaseMean > max) max = trials[i].BaseMean;
                if (trials[i].HighBaseMean > max) max = trials[i].HighBaseMean;
            }
            return max;
        }

        private static int MaxTrialCross(List<PixelTrialResult> trials)
        {
            var max = 0;
            for (var i = 0; i < trials.Count; i++)
            {
                if (trials[i].CrossBasePixels > max) max = trials[i].CrossBasePixels;
            }
            return max;
        }

        private IEnumerator CaptureStableFace(System.Action<Texture2D, int, float, int, bool> onStable,
            int maxFrames = 45)
        {
            Texture2D prev = null;
            var lastDiffPixels = 0;
            var lastDiffMean = 0f;
            var frames = 0;
            while (frames < maxFrames)
            {
                yield return new WaitForEndOfFrame();
                var cur = ScreenCapture.CaptureScreenshotAsTexture();
                frames++;
                if (cur == null) continue;
                if (prev != null && cur.width == prev.width && cur.height == prev.height)
                {
                    int dp, roi;
                    float dm;
                    CompareFaceRoi(prev, cur, out dp, out dm, out roi);
                    lastDiffPixels = dp;
                    lastDiffMean = dm;
                    if (dp == 0 && dm <= 0.0005f)
                    {
                        Destroy(prev);
                        onStable(cur, dp, dm, frames, true);
                        yield break;
                    }
                }
                if (prev != null) Destroy(prev);
                prev = cur;
            }
            onStable(prev, lastDiffPixels, lastDiffMean, frames, false);
        }

        private void SetupPixelFreeze()
        {
            _mouth.Stop();
            _gaze.SetGazeForTest(Vector2.zero, false);
            _expressions.ConfigureSmile(false, 0f, 0f, 0f);
            _expressions.ClearManualExpressions();
            _motion.Stop();
            _sleep.ForceStage("awake");
            _sleep.enabled = false;
            var preview = FindObjectOfType<DeskPet.Dev.ModelIdlePreview>();
            if (preview != null)
            {
                preview.SetBreathing(false);
                preview.SetBlinking(false);
                preview.SetSway(false);
            }
            // 宿主上只留模型搬运/桥/最终写入层/预设状态机，其它组件（含互动、气泡、自动待机等）
            // 在像素验证期间全部停掉，避免后台 Update 改变模型。
            foreach (var mb in _host.GetComponents<MonoBehaviour>())
            {
                if (mb == null) continue;
                var typeName = mb.GetType().Name;
                if (typeName == "ModelHost" || typeName == "ParamBridge"
                    || typeName == "PetFinalApply" || typeName == "PetPresetRunner"
                    || typeName == "ModelHostUpdateDriver" || typeName == "M5AcceptanceProbe"
                    || typeName.StartsWith("Cubism", StringComparison.Ordinal))
                {
                    continue;
                }

                mb.enabled = false;
            }
            if (_host.CurrentModel != null)
            {
                var model = _host.CurrentModel;
                var toRemove = new List<Component>();
                foreach (var comp in model.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (comp == null) continue;
                    var typeName = comp.GetType().Name;
                    if (comp is PetFinalApply || comp is ExternalModelUpdater
                        || comp is CubismRenderController || comp is CubismParameterStore
                        || comp is CubismModel)
                    {
                        continue;
                    }

                    if (typeName == "CubismEyeBlinkController"
                        || typeName == "CubismAutoEyeBlinkInput"
                        || typeName == "CubismPhysicsController"
                        || typeName == "CubismPoseController"
                        || typeName == "CubismExpressionController"
                        || typeName == "CubismFadeController"
                        || typeName == "CubismMotionController"
                        || typeName == "CubismMouthController"
                        || typeName == "CubismLookController"
                        || typeName == "CubismLookParameter")
                    {
                        toRemove.Add(comp);
                    }
                }
                for (var i = 0; i < toRemove.Count; i++)
                {
                    if (toRemove[i] != null) Destroy(toRemove[i]);
                }
                foreach (var anim in model.GetComponentsInChildren<Animator>(true))
                {
                    if (anim != null) anim.enabled = false;
                }
                foreach (var anim in model.GetComponentsInChildren<Animation>(true))
                {
                    if (anim != null) anim.enabled = false;
                }
                foreach (var anim in _host.GetComponents<Animator>())
                {
                    if (anim != null) anim.enabled = false;
                }
            }
            // 像素模式下只保留预设最终写入层，其它系统不再调用 ApplyFrame；
            // 各参数变量保持静止，0%/100% 的差异只来自预设目标。
            var finalApply = GetComponent<PetFinalApply>();
            if (finalApply != null)
            {
                var flags = BindingFlags.Instance | BindingFlags.NonPublic;
                foreach (var fieldName in new[]
                {
                    "_expressions", "_mouth", "_gaze", "_idleMotion", "_pokeFx",
                    "_sleep", "_preview", "_idleActions", "_shadow", "_bridge"
                })
                {
                    var field = typeof(PetFinalApply).GetField(fieldName, flags);
                    if (field != null) field.SetValue(finalApply, null);
                }
            }
        }

        private static CustomPreset MakePixelPreset(string modelId, string id, string paramId,
            float value, bool openMouth)
        {
            var parameters = new List<CustomPresetParam>
            {
                new CustomPresetParam { id = paramId, value = value }
            };
            if (openMouth)
            {
                parameters.Add(new CustomPresetParam { id = "ParamMouthOpenY", value = 0.55f });
            }
            return MakeM6Preset(id, "pix", modelId, 30f, 0f,
                new List<string>(), string.Empty, parameters);
        }

        private static float RatioForPixel(CubismParameter parameter, float ratio)
        {
            return CustomPresetCatalog.RatioToValue(ratio, parameter.MinimumValue,
                parameter.DefaultValue, parameter.MaximumValue);
        }

        private static void CompareFaceRoi(Texture2D a, Texture2D b, out int diffPixels,
            out float meanAbs, out int roiPixels)
        {
            diffPixels = 0;
            meanAbs = 0f;
            roiPixels = 0;
            if (a == null || b == null || a.width != b.width || a.height != b.height)
            {
                return;
            }
            var pa = a.GetPixels32();
            var pb = b.GetPixels32();
            var w = a.width;
            var h = a.height;
            var x0 = Mathf.Clamp(Mathf.RoundToInt(PixelFaceRoi.xMin * w), 0, w - 1);
            var x1 = Mathf.Clamp(Mathf.RoundToInt(PixelFaceRoi.xMax * w), x0 + 1, w);
            // Rect 的 y 以屏幕顶部为 0；Texture2D 像素数组以底部为 0。
            var y0 = Mathf.Clamp(Mathf.RoundToInt((1f - PixelFaceRoi.yMax) * h), 0, h - 1);
            var y1 = Mathf.Clamp(Mathf.RoundToInt((1f - PixelFaceRoi.yMin) * h), y0 + 1, h);
            long sum = 0;
            var count = 0;
            for (var y = y0; y < y1; y++)
            {
                var row = y * w;
                for (var x = x0; x < x1; x++)
                {
                    var i = row + x;
                    var dr = Mathf.Abs(pa[i].r - pb[i].r);
                    var dg = Mathf.Abs(pa[i].g - pb[i].g);
                    var db = Mathf.Abs(pa[i].b - pb[i].b);
                    var d = dr + dg + db;
                    if (d > 24) diffPixels++;
                    sum += d;
                    count++;
                }
            }
            roiPixels = count;
            meanAbs = count > 0 ? (float)sum / (count * 3f) : 0f;
        }

        private static void TrySavePixel(string fileName, Texture2D texture)
        {
            if (texture == null) return;
            try
            {
                var png = texture.EncodeToPNG();
                if (png != null && png.Length > 0)
                {
                    File.WriteAllBytes(Path.Combine(Application.persistentDataPath, fileName), png);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("CI_TUNE_PIXEL save fail " + fileName + " " + e.GetType().Name);
            }
        }

        private IEnumerator WaitPresetClean(float timeoutSeconds)
        {
            if (_presetRunner == null) yield break;
            if (_presetRunner.IsActive) _presetRunner.End("clear");
            var deadline = Time.unscaledTime + timeoutSeconds;
            while (Time.unscaledTime < deadline && _presetRunner.HasPresetLayer)
            {
                yield return null;
            }
            yield return null;
        }

        private IEnumerator ResetTuneParams()
        {
            for (var i = 0; i < CustomPresetCatalog.ParamSpecs.Length; i++)
            {
                var spec = CustomPresetCatalog.ParamSpecs[i];
                var parameter = _bridge.Find(spec.Id);
                if (parameter != null) _bridge.TrySet(spec.Id, parameter.DefaultValue);
            }
            yield return null;
        }

        private IEnumerator WaitM6Idle(bool waitCleanup, float timeoutSeconds)
        {
            var deadline = Time.unscaledTime + timeoutSeconds;
            while (Time.unscaledTime < deadline)
            {
                if (!_presetRunner.IsActive
                    && (!waitCleanup || !_presetRunner.IsCleaningUp))
                {
                    break;
                }
                yield return null;
            }

            if (waitCleanup)
            {
                var cleanupDeadline = Time.unscaledTime + 2f;
                while (Time.unscaledTime < cleanupDeadline && _presetRunner.IsCleaningUp)
                {
                    yield return null;
                }
            }
            yield return WaitReal(0.55f);
        }

        private static CustomPreset MakeM6Preset(string id, string name, string modelId,
            float duration, float fade, List<string> expressions, string motion,
            List<CustomPresetParam> parameters)
        {
            return new CustomPreset
            {
                id = id,
                name = name,
                modelId = modelId,
                expressionNames = expressions ?? new List<string>(),
                motionName = motion ?? string.Empty,
                duration = duration,
                fade = fade,
                createdAt = 1765800000000L,
                @params = parameters ?? new List<CustomPresetParam>()
            };
        }

        private string M6ManualNames()
        {
            if (_expressions == null || _expressions.ManualNames == null)
            {
                return "null";
            }
            var names = new List<string>();
            for (var i = 0; i < _expressions.ManualNames.Count; i++)
            {
                names.Add(_expressions.ManualNames[i]);
            }
            return string.Join("+", names.ToArray());
        }

        private static string M6SettingsSnapshot()
        {
            var s = SettingsStore.Current;
            if (s == null) return "null";
            return s.autoMode + "|"
                + (s.manualExpressions != null ? string.Join("+", s.manualExpressions.ToArray()) : "null")
                + "|" + s.manualMotion + "|" + s.customPresets.Count;
        }

        private static string M6ManualSnapshot()
        {
            var s = SettingsStore.Current;
            if (s == null) return "null";
            return s.autoMode + "|"
                + (s.manualExpressions != null ? string.Join("+", s.manualExpressions.ToArray()) : "null")
                + "|" + s.manualMotion;
        }

        private IEnumerator SwitchModel(string id, string tag)
        {
            _trackers.Clear();
            var ok = _host.SwitchTo(id);
            Debug.Log("CI_M5_ACCEPT_SWITCH tag=" + tag + " id=" + id + " ok=" + ok
                + " error=" + _host.LastError);
            Check(ok, tag + ".switchOk", "ok=" + ok + " error=" + _host.LastError);
            var deadline = Time.unscaledTime + 12f;
            while (Time.unscaledTime < deadline
                && (!_host.IsExternalLoaded || _host.CurrentId != id))
            {
                yield return null;
            }
            yield return WaitReal(0.45f);
        }

        private string ImportZip(string fileName, string modelsRoot)
        {
            var zip = Path.Combine(Application.persistentDataPath, fileName);
            if (!File.Exists(zip))
            {
                Debug.LogError("CI_M5_ACCEPT_IMPORT missing " + fileName);
                Check(false, "import." + fileName, "missing");
                return string.Empty;
            }
            var result = ModelPackageExtractor.Import(zip, modelsRoot);
            var ok = result != null && result.ok && result.package != null;
            var id = ok ? result.package.id : string.Empty;
            Debug.Log("CI_M5_ACCEPT_IMPORT zip=" + fileName + " ok=" + ok
                + " code=" + (result != null ? result.code.ToString() : "null")
                + " id=" + id + " msg=" + (result != null ? result.message : "null"));
            Check(ok, "import." + fileName, "code=" + (result != null ? result.code.ToString() : "null")
                + " msg=" + (result != null ? result.message : "null"));
            return id;
        }

        private string ReadActionRows(bool openAndSelect)
        {
            if (_settings == null) return "no-panel";
            if (openAndSelect)
            {
                _settings.Open();
                _settings.SelectGroup("动作控制");
            }
            var names = new List<string>();
            try
            {
                var field = typeof(SettingsPanel).GetField("_actionRows",
                    BindingFlags.NonPublic | BindingFlags.Instance);
                var list = field != null ? field.GetValue(_settings) as IList : null;
                if (list != null)
                {
                    for (var i = 0; i < list.Count; i++)
                    {
                        var row = list[i];
                        if (row == null) continue;
                        var nameField = row.GetType().GetField("Name",
                            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                        if (nameField != null)
                        {
                            var value = nameField.GetValue(row) as string;
                            if (!string.IsNullOrEmpty(value)) names.Add(value);
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("CI_M5_ACCEPT uiRead fail " + e.GetType().Name);
            }
            return string.Join(",", names.ToArray());
        }

        private void CloseSettings()
        {
            if (_settings != null) _settings.Close();
        }

        private void RebuildTrackers(CubismModel model)
        {
            _trackers.Clear();
            if (model == null || model.Parameters == null) return;
            var ids = new List<string>();
            ids.AddRange(IdleIds);
            ids.AddRange(PhysicsIds);
            ids.AddRange(VivianPhysicsIds);
            ids.AddRange(ExtraIds);
            var seen = new HashSet<string>();
            for (var i = 0; i < ids.Count; i++)
            {
                if (!seen.Add(ids[i])) continue;
                var p = model.Parameters.FindById(ids[i]);
                if (p == null) continue;
                _trackers.Add(new Tracker { Id = ids[i], Param = p });
            }
            Debug.Log("CI_M5_ACCEPT_TRACKERS count=" + _trackers.Count
                + " ids=" + string.Join(",", _trackers.ConvertAll(t => t.Id).ToArray()));
        }

        private void ResetBases()
        {
            for (var i = 0; i < _trackers.Count; i++) _trackers[i].ResetBase();
        }

        private float RangeOf(string id)
        {
            for (var i = 0; i < _trackers.Count; i++)
            {
                if (_trackers[i].Id == id) return _trackers[i].Range;
            }
            return 0f;
        }

        private float FindValue(string id)
        {
            for (var i = 0; i < _trackers.Count; i++)
            {
                if (_trackers[i].Id == id && _trackers[i].Param != null)
                {
                    return _trackers[i].Param.Value;
                }
            }
            return 0f;
        }

        private float MaxRange(string[] ids)
        {
            var max = 0f;
            for (var i = 0; i < _trackers.Count; i++)
            {
                var t = _trackers[i];
                for (var j = 0; j < ids.Length; j++)
                {
                    if (t.Id == ids[j] && t.Range > max) max = t.Range;
                }
            }
            return max;
        }

        private string PhysicsLine()
        {
            return PhysicsLine(PhysicsIds);
        }

        private string PhysicsLine(string[] ids)
        {
            var parts = new List<string>();
            for (var i = 0; i < _trackers.Count; i++)
            {
                var t = _trackers[i];
                if (Array.IndexOf(ids, t.Id) < 0) continue;
                parts.Add(t.Id + ":" + F5(t.Range));
            }
            return string.Join("|", parts.ToArray());
        }

        private string MotionNames(RuntimeMotionData data)
        {
            var names = new List<string>();
            for (var i = 0; i < data.Count; i++) names.Add(data.NameAt(i));
            return string.Join(",", names.ToArray());
        }

        private static int UiRowCount(string joined)
        {
            if (string.IsNullOrEmpty(joined)) return 0;
            return joined.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Length;
        }

        private void Check(bool ok, string name, string detail)
        {
            if (ok) return;
            _failures.Add(name + "(" + detail + ")");
            Debug.LogError("CI_M5_ACCEPT_FAIL " + name + " " + detail);
        }

        private void Summary(string line)
        {
            _summary.Add(line);
            Debug.Log("CI_M5_ACCEPT_SUM " + line);
        }

        private void Capture(string name)
        {
            try
            {
                ScreenCapture.CaptureScreenshot("shot-" + name + ".png");
                Debug.Log("CI_M5_ACCEPT_SHOT " + name);
            }
            catch (Exception e)
            {
                Debug.LogWarning("CI_M5_ACCEPT_SHOT fail " + name + " " + e.GetType().Name);
            }
        }

        private void SetStage(string stage)
        {
            try
            {
                File.WriteAllText(Path.Combine(Application.persistentDataPath, StageFile), stage,
                    new UTF8Encoding(false));
            }
            catch (Exception)
            {
                // 截图阶段文件写入失败不影响验收
            }
            Debug.Log("CI_M5_ACCEPT_STAGE " + stage);
        }

        private void Finish()
        {
            if (_done) return;
            _done = true;
            for (var i = 0; i < _trackers.Count; i++)
            {
                if (_trackers[i].Nan) _anyNan = true;
            }
            if (_anyNan) _failures.Add("nan");
            var ok = _failures.Count == 0 && _errors.Count == 0;
            var sb = new StringBuilder();
            sb.AppendLine("cmd=" + _command + " ok=" + ok + " failures=" + _failures.Count
                + " errors=" + _errors.Count + " nan=" + _anyNan);
            sb.AppendLine("firstError=" + _firstError);
            sb.AppendLine("failures=" + string.Join(" | ", _failures.ToArray()));
            for (var i = 0; i < _summary.Count; i++) sb.AppendLine(_summary[i]);
            sb.AppendLine("errors=" + string.Join(" | ", _errors.ToArray()));
            try
            {
                File.WriteAllText(Path.Combine(Application.persistentDataPath, ResultFile),
                    sb.ToString(), new UTF8Encoding(false));
            }
            catch (Exception)
            {
                // 结果文件写失败不影响日志
            }
            Debug.Log("CI_M5_ACCEPT_RESULT cmd=" + _command + " ok=" + ok
                + " failures=" + _failures.Count + " errors=" + _errors.Count
                + " nan=" + _anyNan
                + (string.IsNullOrEmpty(_firstError) ? string.Empty : " firstError=" + _firstError));
            SetStage("done");
            Debug.Log("CI_M5_ACCEPT_DONE");
        }

        private static IEnumerator WaitReal(float seconds)
        {
            var deadline = Time.unscaledTime + seconds;
            while (Time.unscaledTime < deadline) yield return null;
        }

        private static string F(float v) { return v.ToString("F4"); }
        private static string F2(float v) { return v.ToString("F2"); }
        private static string F3(float v) { return v.ToString("F3"); }
        private static string F5(float v) { return v.ToString("F5"); }
    }
}

#endif
