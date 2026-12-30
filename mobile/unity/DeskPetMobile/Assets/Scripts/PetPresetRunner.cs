using System;
using System.Collections.Generic;
using Live2D.Cubism.Core;
using Live2D.Cubism.Framework;
using UnityEngine;

namespace DeskPet
{
    /// <summary>
    /// M6 自定义预设运行态：只持有快照/计时/淡出/cleanup，不直接写 parameter.Value。
    /// 参数写入由 PetFinalApply 在现有 expression 步调用 ApplyParamFrame，经 ParamBridge 完成。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("DeskPet/Pet Preset Runner")]
    public sealed class PetPresetRunner : MonoBehaviour
    {
        private enum Stage
        {
            Idle,
            Active,
            Ending,
            Cleanup
        }

        private sealed class ParamTarget
        {
            public string Id;
            public CubismParameter Parameter;
            public float Baseline;
            public float Target;
        }

        private sealed class CleanupItem
        {
            public string Id;
            public CubismParameter Parameter;
            public float Baseline;
        }

        private sealed class Snapshot
        {
            public List<string> ManualExpressions = new List<string>();
            public string SelectedExpression = string.Empty;
            public bool HadManualMotion;
            public string ManualMotionName = string.Empty;
            public bool HadControlActionHeadIdle;
        }

        private ModelHost _host;
        private ModelHost _subscribedHost;
        private ParamBridge _bridge;
        private PetExpressions _expressions;
        private PetIdleMotion _motion;
        private PetSleep _sleep;
        private MouthSync _mouth;
        private bool _subscribed;

        private Stage _stage = Stage.Idle;
        private Snapshot _snapshot;
        private readonly Dictionary<string, float> _modelBaselines =
            new Dictionary<string, float>(StringComparer.Ordinal);
        private readonly Dictionary<string, float> _entryModelValues =
            new Dictionary<string, float>(StringComparer.Ordinal);
        private readonly List<string> _pendingExprCleanupIds = new List<string>();
        private readonly Dictionary<string, float> _pendingExprCleanupBaselines =
            new Dictionary<string, float>(StringComparer.Ordinal);
        private readonly List<ParamTarget> _targets = new List<ParamTarget>();
        private readonly List<CleanupItem> _cleanup = new List<CleanupItem>();
        private float _applyAt;
        private float _endAt;
        private float _endingAt;
        private float _cleanupUntil;
        private float _lastActiveLogAt;
        private float _fade;
        private string _activePresetId = string.Empty;
        private string _activePresetName = string.Empty;
        private string _endReason = string.Empty;
        private bool _appliedExpressions;
        private bool _appliedMotion;
        private bool _deferredRestore;
        private bool _wasSleepBlocked;
        private bool _previewSession;
        private bool _previewTimed;
        private CubismModel _previewModel;
        private string _previewModelId = string.Empty;
        private readonly HashSet<string> _previewTouchedIds = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _previewExprTouchedIds = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, float> _previewEntryValues =
            new Dictionary<string, float>(StringComparer.Ordinal);
        private readonly List<string> _previewLastExprNames = new List<string>();
        private string _previewLastMotionName = string.Empty;
        private bool _previewExprTouched;
        private bool _previewMotionTouched;
        private bool _idleApplied;
#if UNITY_EDITOR
        private Func<float> _testClock;
#endif

        public bool IsActive
        {
            get { return _stage == Stage.Active || _stage == Stage.Ending; }
        }

        public bool IsEnding
        {
            get { return _stage == Stage.Ending; }
        }

        public bool IsCleaningUp
        {
            get { return _stage == Stage.Cleanup || _cleanup.Count > 0; }
        }

        public string StageName
        {
            get
            {
                switch (_stage)
                {
                    case Stage.Idle:
                        return "idle";
                    case Stage.Active:
                        return "active";
                    case Stage.Ending:
                        return "ending";
                    case Stage.Cleanup:
                        return "cleanup";
                    default:
                        throw new ArgumentOutOfRangeException();
                }
            }
        }

        public string ActivePresetId
        {
            get { return _activePresetId; }
        }

        public string ActivePresetName
        {
            get { return _activePresetName; }
        }

        public float RemainingSeconds
        {
            get
            {
                if (_stage != Stage.Active || _endAt <= 0f)
                {
                    return 0f;
                }

                return Mathf.Max(0f, _endAt - Now);
            }
        }

        public event Action StateChanged;

        /// <summary>当前预设层是否占用该参数（含清理窗口），ambient 据此跳过。</summary>
        public bool IsParameterDriven(string id)
        {
            if (string.IsNullOrEmpty(id) || !HasPresetLayer)
            {
                return false;
            }

            for (var i = 0; i < _targets.Count; i++)
            {
                if (_targets[i].Id == id)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>预设接管前的底层值；供表情/动作/poke 捕获基线时避免把预设值当原值。</summary>
        public bool TryGetPrePresetBaseValue(string id, out float value)
        {
            value = 0f;
            if (string.IsNullOrEmpty(id))
            {
                return false;
            }

            for (var i = 0; i < _targets.Count; i++)
            {
                if (_targets[i].Id == id)
                {
                    value = _targets[i].Baseline;
                    return true;
                }
            }

            for (var i = 0; i < _cleanup.Count; i++)
            {
                if (_cleanup[i].Id == id)
                {
                    value = _cleanup[i].Baseline;
                    return true;
                }
            }

            return false;
        }

        public bool IsPreviewSessionActive
        {
            get { return _previewSession; }
        }

        public bool IsIdleApplied
        {
            get { return _idleApplied; }
        }

        /// <summary>向导第 5 步的按时长预览运行中；实时草稿预览为 false。</summary>
        public bool IsPreviewTimed
        {
            get { return _previewSession && _previewTimed && (_stage == Stage.Active || _stage == Stage.Ending); }
        }

        public bool HasPresetLayer
        {
            get { return _stage != Stage.Idle || _cleanup.Count > 0; }
        }

        private float Now
        {
            get
            {
#if UNITY_EDITOR
                if (_testClock != null)
                {
                    return _testClock();
                }
#endif
                return Time.unscaledTime;
            }
        }

#if UNITY_EDITOR
        public void SetClockForTest(Func<float> clock)
        {
            _testClock = clock;
        }

        public void ClearClockForTest()
        {
            _testClock = null;
        }
#endif

        private void Awake()
        {
            EnsureInit();
        }

        private void Start()
        {
            EnsureInit();
        }

        private void OnDestroy()
        {
            if (_subscribedHost != null)
            {
                _subscribedHost.ModelChanged -= OnModelChanged;
            }

            _subscribedHost = null;
            _subscribed = false;
        }

        private void EnsureInit()
        {
            if (_host == null)
            {
                _host = GetComponent<ModelHost>();
            }
            if (_bridge == null)
            {
                _bridge = GetComponent<ParamBridge>();
                if (_bridge == null)
                {
                    _bridge = GetComponentInParent<ParamBridge>();
                }
            }
            if (_expressions == null)
            {
                _expressions = GetComponent<PetExpressions>();
                if (_expressions == null)
                {
                    _expressions = GetComponentInParent<PetExpressions>();
                }
            }
            if (_motion == null)
            {
                _motion = GetComponent<PetIdleMotion>();
                if (_motion == null)
                {
                    _motion = GetComponentInParent<PetIdleMotion>();
                }
            }
            if (_sleep == null)
            {
                _sleep = GetComponent<PetSleep>();
                if (_sleep == null)
                {
                    _sleep = GetComponentInParent<PetSleep>();
                }
            }
            if (_mouth == null)
            {
                _mouth = GetComponent<MouthSync>();
                if (_mouth == null)
                {
                    _mouth = GetComponentInParent<MouthSync>();
                }
            }

            if (_host != null && (!_subscribed || _subscribedHost != _host))
            {
                if (_subscribedHost != null)
                {
                    _subscribedHost.ModelChanged -= OnModelChanged;
                }

                _subscribedHost = _host;
                _subscribedHost.ModelChanged += OnModelChanged;
                _subscribed = true;
            }
        }

        /// <summary>进入向导时捕获一次进入前快照；实时预览只改运行态，不写 settings。</summary>
        public bool BeginPreviewSession()
        {
            EnsureInit();
            if (_bridge == null || !_bridge.IsReady)
            {
                return false;
            }

            // 预览快照绝不能覆盖 active/Ending 的旧快照：先同步完成旧预设的结束恢复。
            if (_stage == Stage.Active || _stage == Stage.Ending)
            {
                if (!EndImmediate("wizard"))
                {
                    return false;
                }
            }

            if (_deferredRestore)
            {
                FlushDeferredRestore();
            }

            var model = _host != null ? _host.CurrentModel : null;
            var modelId = _host != null ? _host.CurrentId : string.Empty;
            if (_previewSession)
            {
                if (_previewModel == model && string.Equals(_previewModelId, modelId,
                        StringComparison.Ordinal))
                {
                    return true;
                }

                EndPreviewSession(false);
            }

            _snapshot = CaptureSnapshot();
            CaptureModelBaselines();
            _previewEntryValues.Clear();
            var entryModel = _host != null ? _host.CurrentModel : null;
            if (entryModel != null && entryModel.Parameters != null)
            {
                for (var i = 0; i < entryModel.Parameters.Length; i++)
                {
                    var parameter = entryModel.Parameters[i];
                    if (parameter == null || string.IsNullOrEmpty(parameter.Id)) continue;
                    _previewEntryValues[parameter.Id] = Finite(parameter.Value, parameter.DefaultValue);
                }
            }

            _targets.Clear();
            _applyAt = 0f;
            _endAt = 0f;
            _endingAt = 0f;
            _endReason = string.Empty;
            _fade = 0f;
            _stage = Stage.Idle;
            _activePresetId = string.Empty;
            _activePresetName = string.Empty;
            _idleApplied = false;
            _appliedExpressions = false;
            _appliedMotion = false;
            _deferredRestore = false;
            _wasSleepBlocked = false;
            _lastActiveLogAt = 0f;
            _previewTimed = false;
            _previewSession = true;
            _previewModel = model;
            _previewModelId = modelId;
            _previewTouchedIds.Clear();
            _previewExprTouchedIds.Clear();
            _previewLastExprNames.Clear();
            _previewLastMotionName = string.Empty;
            _previewExprTouched = false;
            _previewMotionTouched = false;
            Debug.Log("CI_PRESET preview enter model=[" + modelId + "] expr="
                + (_expressions != null ? Join(new List<string>(_expressions.ManualNames)) : "none")
                + " motion=" + (_motion != null ? _motion.CurrentAction : "none"));
            RaiseStateChanged();
            return true;
        }

        /// <summary>按当前草稿刷新实时预览；timed=false 不自动到期，timed=true 用于第 5 步按时长/淡出预览。</summary>
        public bool ApplyPreviewDraft(CustomPreset preset, bool timed)
        {
            EnsureInit();
            if (_bridge == null || !_bridge.IsReady)
            {
                return false;
            }

            if (preset == null)
            {
                if (_previewSession) ClearPreviewDraft();
                return false;
            }

            if (!_previewSession && !BeginPreviewSession())
            {
                return false;
            }

            var modelId = _host != null ? _host.CurrentId : string.Empty;
            if (!string.Equals(preset.modelId ?? string.Empty, modelId, StringComparison.Ordinal))
            {
                return false;
            }

            var expressionNames = _expressions != null ? _expressions.Names : null;
            var motionNames = BuildSelectableMotionNames();
            var paramIds = BuildAvailableParamIds();
            var resolution = CustomPresetCatalog.Resolve(preset, expressionNames, motionNames, paramIds);
            if (!resolution.HasApplicable && timed)
            {
                return false;
            }

            var exprChanged = !SameNameList(_previewLastExprNames, resolution.Expressions);
            var desiredMotion = resolution.MotionName ?? string.Empty;
            var motionChanged = !string.Equals(_previewLastMotionName, desiredMotion,
                StringComparison.Ordinal);
            if (exprChanged)
            {
                _previewExprTouched = true;
                var oldExprIds = _expressions != null
                    ? new List<string>(_expressions.ActiveExpressionParameterIds)
                    : new List<string>();
                for (var i = 0; i < oldExprIds.Count; i++)
                {
                    _previewExprTouchedIds.Add(oldExprIds[i]);
                }

                if (resolution.Expressions.Count > 0 && _expressions != null)
                {
                    _expressions.CancelFlash();
                    _expressions.SetManualExpressions(resolution.Expressions, false);
                    _expressions.LogDiagnostics("preset.preview:" + preset.id);
                    for (var i = 0; i < _expressions.ActiveExpressionParameterIds.Count; i++)
                    {
                        _previewExprTouchedIds.Add(_expressions.ActiveExpressionParameterIds[i]);
                    }

                    if (_snapshot != null && _snapshot.ManualExpressions.Count == 0
                        && string.IsNullOrEmpty(_snapshot.SelectedExpression))
                    {
                        _expressions.SchedulePreviewManualCleanup(oldExprIds, _previewEntryValues);
                    }

                    _appliedExpressions = true;
                }
                else
                {
                    if (_expressions != null)
                    {
                        _expressions.RestorePreviewExpressionState(
                            _snapshot != null ? _snapshot.ManualExpressions : null,
                            _snapshot != null ? _snapshot.SelectedExpression : string.Empty,
                            oldExprIds, _previewEntryValues);
                    }

                    _appliedExpressions = false;
                }

                _previewLastExprNames.Clear();
                _previewLastExprNames.AddRange(resolution.Expressions);
            }

            if (motionChanged)
            {
                _previewMotionTouched = true;
                if (!string.IsNullOrEmpty(desiredMotion) && _motion != null
                    && _motion.HasAction(desiredMotion))
                {
                    if (_motion.CurrentAction != desiredMotion)
                    {
                        _motion.PlayAction(desiredMotion);
                    }

                    _appliedMotion = true;
                }
                else
                {
                    if (_appliedMotion)
                    {
                        RestoreMotionFromSnapshot();
                    }

                    _appliedMotion = false;
                }

                _previewLastMotionName = desiredMotion;
            }

            var nextTargets = new List<ParamTarget>();
            for (var i = 0; i < resolution.Params.Count; i++)
            {
                var item = resolution.Params[i];
                var parameter = _bridge.Find(item.id);
                if (parameter == null)
                {
                    continue;
                }

                float baseline;
                if (!_modelBaselines.TryGetValue(item.id, out baseline))
                {
                    baseline = Finite(parameter.Value, parameter.DefaultValue);
                    _modelBaselines[item.id] = baseline;
                }

                nextTargets.Add(new ParamTarget
                {
                    Id = item.id,
                    Parameter = parameter,
                    Baseline = baseline,
                    Target = Mathf.Clamp(item.value, parameter.MinimumValue, parameter.MaximumValue)
                });
                _previewTouchedIds.Add(item.id);
            }

            var oldTargets = new List<ParamTarget>(_targets);
            _targets.Clear();
            _targets.AddRange(nextTargets);
            var now = Now;
            for (var i = 0; i < oldTargets.Count; i++)
            {
                var old = oldTargets[i];
                var stillTargeted = false;
                for (var j = 0; j < nextTargets.Count; j++)
                {
                    if (nextTargets[j].Id == old.Id)
                    {
                        stillTargeted = true;
                        break;
                    }
                }

                if (!stillTargeted && !IsPreviewOwnedByCurrentDraft(old.Id))
                {
                    if (NeedsReleaseFallback(old.Id) && old.Parameter != null)
                    {
                        AddCleanup(old.Id, old.Parameter, old.Baseline);
                        _cleanupUntil = now + CustomPresetCatalog.CleanupSeconds;
                    }
                    else
                    {
                        _bridge.SetRaw(old.Parameter, old.Baseline);
                    }
                }
            }

            if (_cleanup.Count > 0)
            {
                WriteCleanupNow();
            }

            if (!resolution.HasApplicable)
            {
                _applyAt = now;
                _endAt = 0f;
                _endingAt = 0f;
                _endReason = string.Empty;
                _fade = 0f;
                _previewTimed = false;
                _stage = _cleanup.Count > 0 ? Stage.Cleanup : Stage.Idle;
                _activePresetId = string.Empty;
                _activePresetName = string.Empty;
                _lastActiveLogAt = 0f;
                Debug.Log("CI_PRESET preview clear restore=1");
                Debug.Log("CI_TUNE preview id= timed=0 touched=none missing=none");
                RaiseStateChanged();
                return true;
            }

            _applyAt = now;
            _endingAt = 0f;
            _endReason = string.Empty;
            _stage = Stage.Active;
            _activePresetId = preset.id ?? string.Empty;
            _activePresetName = preset.name ?? string.Empty;
            _idleApplied = false;
            _lastActiveLogAt = 0f;
            if (timed)
            {
                _fade = CustomPresetCatalog.IsFinite(preset.fade)
                    ? Mathf.Clamp(preset.fade, 0f, CustomPresetCatalog.MaxFade)
                    : CustomPresetCatalog.DefaultFade;
                _endAt = preset.duration > 0f ? now + preset.duration : 0f;
                _previewTimed = true;
                Debug.Log("CI_PRESET preview timed start name=" + _activePresetName
                    + " expr=" + Join(resolution.Expressions)
                    + " motion=" + (string.IsNullOrEmpty(desiredMotion) ? "none" : desiredMotion)
                    + " params=" + _targets.Count
                    + " duration=" + preset.duration.ToString("F2")
                    + " fade=" + _fade.ToString("F2")
                    + " missing=" + MissingText(resolution));
            }
            else
            {
                _fade = 0f;
                _endAt = 0f;
                _previewTimed = false;
                Debug.Log("CI_PRESET preview apply mode=live name=" + _activePresetName
                    + " expr=" + Join(resolution.Expressions)
                    + " motion=" + (string.IsNullOrEmpty(desiredMotion) ? "none" : desiredMotion)
                    + " params=" + _targets.Count
                    + " missing=" + MissingText(resolution));
            }

            Debug.Log("CI_TUNE preview id=" + _activePresetId + " timed=" + (timed ? 1 : 0)
                + " touched=" + TargetsText() + " missing=" + MissingText(resolution));
            RaiseStateChanged();
            return true;
        }

        /// <summary>取消/关闭/保存/切换：恢复进入前快照并清理实时预览态。</summary>
        public void EndPreviewSession(bool restoreEntryState = true)
        {
            EnsureInit();
            if (!_previewSession)
            {
                return;
            }

            var model = _host != null ? _host.CurrentModel : null;
            var modelId = _host != null ? _host.CurrentId : string.Empty;
            var modelChanged = model != _previewModel
                || !string.Equals(modelId, _previewModelId ?? string.Empty, StringComparison.Ordinal);
            var sleepBlocked = SleepBlocksWrites();
            var canRestore = restoreEntryState && !modelChanged && !sleepBlocked
                && _bridge != null && _bridge.IsReady;
            var touched = _previewTouchedIds.Count;
            var now = Now;
            if (canRestore)
            {
                if (_previewExprTouched || _appliedExpressions)
                {
                    if (_expressions != null)
                    {
                        var releasedIds = new List<string>(_previewExprTouchedIds);
                        for (var i = 0; i < _expressions.ActiveExpressionParameterIds.Count; i++)
                        {
                            releasedIds.Add(_expressions.ActiveExpressionParameterIds[i]);
                        }

                        _expressions.RestorePreviewExpressionState(
                            _snapshot != null ? _snapshot.ManualExpressions : null,
                            _snapshot != null ? _snapshot.SelectedExpression : string.Empty,
                            releasedIds, _previewEntryValues);
                    }
                    else
                    {
                        RestoreExpressionsFromSnapshot();
                    }
                }

                if (_previewMotionTouched || _appliedMotion)
                {
                    RestoreMotionFromSnapshot();
                }

                _targets.Clear();
                QueuePreviewRestoreCleanup(now);
                _cleanupUntil = _cleanup.Count > 0
                    ? now + CustomPresetCatalog.CleanupSeconds
                    : 0f;
            }
            else
            {
                _targets.Clear();
                _cleanup.Clear();
                _cleanupUntil = 0f;
            }

            _applyAt = 0f;
            _endAt = 0f;
            _endingAt = 0f;
            _endReason = string.Empty;
            _fade = 0f;
            _stage = _cleanup.Count > 0 ? Stage.Cleanup : Stage.Idle;
            _activePresetId = string.Empty;
            _activePresetName = string.Empty;
            _idleApplied = false;
            _appliedExpressions = false;
            _appliedMotion = false;
            _deferredRestore = false;
            _wasSleepBlocked = false;
            _lastActiveLogAt = 0f;
            _snapshot = null;
            _modelBaselines.Clear();
            _previewSession = false;
            _previewTimed = false;
            _previewModel = null;
            _previewModelId = string.Empty;
            _previewTouchedIds.Clear();
            _previewExprTouchedIds.Clear();
            _previewEntryValues.Clear();
            _previewLastExprNames.Clear();
            _previewLastMotionName = string.Empty;
            _previewExprTouched = false;
            _previewMotionTouched = false;
            Debug.Log("CI_PRESET preview end restore=" + (canRestore ? 1 : 0)
                + " sleep=" + (sleepBlocked ? 1 : 0)
                + " modelChanged=" + (modelChanged ? 1 : 0)
                + " touched=" + touched);
            RaiseStateChanged();
        }

        public bool ResumePreviewLive()
        {
            if (!_previewSession)
            {
                return false;
            }

            if (_stage != Stage.Active && _stage != Stage.Ending)
            {
                return false;
            }

            _stage = Stage.Active;
            _fade = 0f;
            _applyAt = Now;
            _endAt = 0f;
            _endingAt = 0f;
            _endReason = string.Empty;
            _previewTimed = false;
            _lastActiveLogAt = 0f;
            Debug.Log("CI_PRESET preview timed end mode=live");
            RaiseStateChanged();
            return true;
        }

        private void ClearPreviewDraft()
        {
            if (!_previewSession)
            {
                return;
            }

            if (_appliedExpressions || _appliedMotion)
            {
                RestoreAppliedDimensions();
            }

            _targets.Clear();
            QueuePreviewRestoreCleanup(Now);
            _activePresetId = string.Empty;
            _activePresetName = string.Empty;
            _idleApplied = false;
            _stage = _cleanup.Count > 0 ? Stage.Cleanup : Stage.Idle;
            _endAt = 0f;
            _endingAt = 0f;
            _endReason = string.Empty;
            _fade = 0f;
            _previewTimed = false;
            _lastActiveLogAt = 0f;
            _previewLastExprNames.Clear();
            _previewLastMotionName = string.Empty;
            Debug.Log("CI_PRESET preview clear restore=1");
            RaiseStateChanged();
        }

        private void QueuePreviewRestoreCleanup(float now)
        {
            if (_bridge == null)
            {
                return;
            }

            foreach (var id in _previewTouchedIds)
            {
                if (!NeedsReleaseFallback(id)) continue;
                float baseline;
                if (!_modelBaselines.TryGetValue(id, out baseline)) continue;
                var parameter = _bridge.Find(id);
                if (parameter != null)
                {
                    AddCleanup(id, parameter, baseline);
                }
            }

            if (_cleanup.Count > 0)
            {
                _cleanupUntil = now + CustomPresetCatalog.CleanupSeconds;
                WriteCleanupNow();
            }
        }

        private bool IsPreviewOwnedByCurrentDraft(string id)
        {
            if (IsOwnedByActiveExpressionOrFlash(id)) return true;
            if (_motion != null && _motion.IsParameterDrivenByMotion(id)) return true;
            if (_expressions != null && _expressions.SmileOn && IsSmileOwnedParam(id)) return true;
            return false;
        }

        private static bool SameNameList(List<string> left, List<string> right)
        {
            if (left == null || right == null) return left == right;
            if (left.Count != right.Count) return false;
            for (var i = 0; i < left.Count; i++)
            {
                if (!string.Equals(left[i], right[i], StringComparison.Ordinal)) return false;
            }

            return true;
        }

        public bool Apply(CustomPreset preset)
        {
            return ApplyInternal(preset, false);
        }

        /// <summary>待机池自动应用：duration=0 的预设用固定短时长，避免永久 active。</summary>
        public bool ApplyForIdle(CustomPreset preset)
        {
            return ApplyInternal(preset, true);
        }

        private bool ApplyInternal(CustomPreset preset, bool idlePool)
        {
            EnsureInit();
            if (preset == null)
            {
                LogApplyReject(preset, "presetNull");
                return false;
            }

            if (_bridge == null || !_bridge.IsReady)
            {
                LogApplyReject(preset, "noBridge");
                return false;
            }

            var modelId = _host != null ? _host.CurrentId : string.Empty;
            if (!string.Equals(preset.modelId ?? string.Empty, modelId, StringComparison.Ordinal))
            {
                LogApplyReject(preset, "modelMismatch");
                return false;
            }

            var expressionNames = _expressions != null ? _expressions.Names : null;
            var motionNames = BuildSelectableMotionNames();
            var paramIds = BuildAvailableParamIds();
            var resolution = CustomPresetCatalog.Resolve(preset, expressionNames, motionNames, paramIds);
            if (!resolution.HasApplicable)
            {
                LogApplyReject(preset, "noApplicableContent");
                return false;
            }

            if (_previewSession)
            {
                EndPreviewSession(true);
            }

            var now = Now;
            var replacing = _stage == Stage.Active || _stage == Stage.Ending;
            if (replacing)
            {
                RestoreDimensionsForReplace();
            }
            else
            {
                if (_cleanup.Count > 0)
                {
                    WriteCleanupNow();
                }

                _cleanup.Clear();
                _cleanupUntil = 0f;
                _stage = Stage.Idle;
                CaptureSnapshotAndBaselines();
            }

            _appliedExpressions = false;
            if (resolution.Expressions.Count > 0 && _expressions != null)
            {
                _expressions.CancelFlash();
                _expressions.SetManualExpressions(resolution.Expressions, false);
                _expressions.LogDiagnostics("preset.apply:" + preset.id);
                _appliedExpressions = true;
            }

            _appliedMotion = false;
            if (!string.IsNullOrEmpty(resolution.MotionName) && _motion != null
                && _motion.HasAction(resolution.MotionName))
            {
                if (idlePool)
                {
                    _motion.PlayPresetIdleAction(resolution.MotionName);
                }
                else
                {
                    if (_motion.CurrentAction != resolution.MotionName)
                    {
                        _motion.PlayAction(resolution.MotionName);
                    }
                    _motion.ClearControlActionHeadIdle();
                }

                _appliedMotion = true;
            }

            _targets.Clear();
            foreach (var item in resolution.Params)
            {
                var parameter = _bridge.Find(item.id);
                if (parameter == null)
                {
                    continue;
                }

                float baseline;
                if (!_modelBaselines.TryGetValue(item.id, out baseline))
                {
                    baseline = Finite(parameter.Value, parameter.DefaultValue);
                    _modelBaselines[item.id] = baseline;
                }

                _targets.Add(new ParamTarget
                {
                    Id = item.id,
                    Parameter = parameter,
                    Baseline = baseline,
                    Target = Mathf.Clamp(item.value, parameter.MinimumValue, parameter.MaximumValue)
                });
            }

            _fade = CustomPresetCatalog.IsFinite(preset.fade)
                ? Mathf.Clamp(preset.fade, 0f, CustomPresetCatalog.MaxFade)
                : CustomPresetCatalog.DefaultFade;
            var effectiveDuration = preset.duration > 0f ? preset.duration : 0f;
            if (effectiveDuration <= 0f && idlePool)
            {
                effectiveDuration = CustomPresetCatalog.IdleManualDuration;
            }

            _applyAt = now;
            _endAt = effectiveDuration > 0f ? now + effectiveDuration : 0f;
            _endingAt = 0f;
            _endReason = string.Empty;
            _activePresetId = preset.id ?? string.Empty;
            _activePresetName = preset.name ?? string.Empty;
            _idleApplied = idlePool;
            _stage = Stage.Active;
            _lastActiveLogAt = now;
            Debug.Log("CI_PRESET apply ok=True name=" + _activePresetName
                + " model=[" + modelId + "] expr=" + Join(resolution.Expressions)
                + " motion=" + (string.IsNullOrEmpty(resolution.MotionName) ? "none" : resolution.MotionName)
                + " params=" + _targets.Count + " duration=" + effectiveDuration.ToString("F2")
                + " fade=" + _fade.ToString("F2")
                + " idle=" + (idlePool ? 1 : 0)
                + " missing=" + MissingText(resolution));
            Debug.Log("CI_TUNE apply id=" + _activePresetId + " model=[" + modelId
                + "] touched=" + TargetsText() + " missing=" + MissingText(resolution));
            RaiseStateChanged();
            return true;
        }

        public void End(string reason = "manual")
        {
            EnsureInit();
            if (_previewSession)
            {
                EndPreviewSession(true);
                return;
            }

            if (_stage == Stage.Active)
            {
                BeginEnd(Now, string.IsNullOrEmpty(reason) ? "manual" : reason);
            }
        }

        /// <summary>同步结束 active/Ending 并立即完成恢复（进入向导前用，不等淡出）。</summary>
        public bool EndImmediate(string reason = "manual")
        {
            EnsureInit();
            if (_previewSession)
            {
                EndPreviewSession(true);
                return !IsActive;
            }

            if (_stage != Stage.Active && _stage != Stage.Ending)
            {
                return false;
            }

            var resolved = string.IsNullOrEmpty(reason) ? "manual" : reason;
            var entryValues = new Dictionary<string, float>(_entryModelValues, StringComparer.Ordinal);
            CompleteEnd(Now, resolved, true);
            RestoreEntryModelValues(entryValues);
            WriteCleanupNow();
            return !IsActive;
        }

        private void RestoreEntryModelValues(Dictionary<string, float> values)
        {
            if (_bridge == null || !_bridge.IsReady || values == null)
            {
                return;
            }

            foreach (var pair in values)
            {
                var parameter = _bridge.Find(pair.Key);
                if (parameter == null) continue;
                _bridge.SetRaw(parameter, Finite(pair.Value, parameter.DefaultValue));
            }
        }

        /// <summary>由 PetFinalApply 在最终层调用：只写 touched 参数，每帧幂等；睡眠/唤醒阶段整体跳过。</summary>
        public void ApplyPresetFrame()
        {
            ApplyPresetFrame(true);
        }

        /// <summary>
        /// finalPass=false 仅用于外部模型在 root 1000 的预写：跳过乘法类眼开合，避免外部 1001 再写一次时重复相乘。
        /// </summary>
        public void ApplyPresetFrame(bool finalPass)
        {
            EnsureInit();
            var now = Now;
            var sleepBlocked = SleepBlocksWrites();
            if (!sleepBlocked && _wasSleepBlocked && _cleanup.Count > 0)
            {
                _cleanupUntil = now + CustomPresetCatalog.CleanupSeconds;
            }
            _wasSleepBlocked = sleepBlocked;
            AdvanceState(now);
            if (_bridge == null || !_bridge.IsReady)
            {
                return;
            }

            if (sleepBlocked)
            {
                HoldCleanupThroughSleep(now);
                return;
            }

            FlushDeferredRestore();
            StepCleanup(now);
            if (_stage == Stage.Active || _stage == Stage.Ending)
            {
                WriteOverlay(now, finalPass);
                if (_stage == Stage.Active && now - _lastActiveLogAt >= 2f && _targets.Count > 0)
                {
                    _lastActiveLogAt = now;
                    var sample = _targets[0];
                    var readback = sample.Parameter != null ? sample.Parameter.Value : float.NaN;
                    Debug.Log("CI_TUNE active id=" + _activePresetId + " stage=active"
                        + " sample=" + sample.Id + "=" + readback.ToString("0.###")
                        + " targets=" + _targets.Count);
                }
            }
        }

        private void AdvanceState(float now)
        {
            if (_stage == Stage.Active && _endAt > 0f && now >= _endAt)
            {
                BeginEnd(now, "timeout");
            }

            if (_stage == Stage.Ending && now >= _endingAt)
            {
                if (_previewSession && _previewTimed)
                {
                    ResumePreviewLive();
                    return;
                }

                CompleteEnd(now, _endReason);
            }
        }

        private void BeginEnd(float now, string reason)
        {
            if (_stage != Stage.Active)
            {
                return;
            }

            if (_previewSession && _previewTimed)
            {
                if (_fade <= 0f || _targets.Count == 0)
                {
                    ResumePreviewLive();
                    return;
                }

                _stage = Stage.Ending;
                _endingAt = now + _fade;
                _endReason = reason;
                Debug.Log("CI_PRESET preview timed ending name=" + _activePresetName
                    + " reason=" + reason + " fade=" + _fade.ToString("F2"));
                RaiseStateChanged();
                return;
            }

            if (_fade <= 0f || _targets.Count == 0)
            {
                CompleteEnd(now, reason);
                return;
            }

            _stage = Stage.Ending;
            _endingAt = now + _fade;
            _endReason = reason;
            Debug.Log("CI_PRESET end start id=" + _activePresetId + " name=" + _activePresetName
                + " reason=" + reason + " fade=" + _fade.ToString("F2"));
            RaiseStateChanged();
        }

        private void CompleteEnd(float now, string reason, bool forceImmediateRestore = false)
        {
            var sleepBlocked = SleepBlocksWrites();
            var cleanupBaselines = new Dictionary<string, float>(_entryModelValues,
                StringComparer.Ordinal);
            var releasedIds = new List<string>();
            var releasedSeen = new HashSet<string>(StringComparer.Ordinal);
            if (_expressions != null)
            {
                var activeIds = _expressions.ActiveExpressionParameterIds;
                if (activeIds != null)
                {
                    for (var i = 0; i < activeIds.Count; i++)
                    {
                        var id = activeIds[i];
                        if (!string.IsNullOrEmpty(id) && releasedSeen.Add(id))
                        {
                            releasedIds.Add(id);
                        }
                    }
                }
            }

            var hadAppliedMotion = _appliedMotion;
            var motionDrivenIds = new List<string>();
            var model = _host != null ? _host.CurrentModel : null;
            if (hadAppliedMotion && _motion != null && model != null && model.Parameters != null)
            {
                for (var i = 0; i < model.Parameters.Length; i++)
                {
                    var parameter = model.Parameters[i];
                    if (parameter == null || string.IsNullOrEmpty(parameter.Id)) continue;
                    if (_motion.IsParameterDrivenByMotion(parameter.Id))
                    {
                        motionDrivenIds.Add(parameter.Id);
                    }
                }
            }

            var preHadManualMotion = _snapshot != null && _snapshot.HadManualMotion;

            if (sleepBlocked && !forceImmediateRestore && (_appliedExpressions || _appliedMotion))
            {
                // 睡眠帧不恢复表情/动作快照，醒来第一帧再恢复。
                _deferredRestore = true;
            }
            else
            {
                RestoreAppliedDimensions();
                _deferredRestore = false;
                _snapshot = null;
            }

            var fallbackIds = new List<string>();
            var handoffIds = new List<string>();
            foreach (var target in _targets)
            {
                if (NeedsReleaseFallback(target.Id))
                {
                    AddCleanup(target.Id, target.Parameter, target.Baseline);
                    fallbackIds.Add(target.Id);
                }
                else
                {
                    handoffIds.Add(target.Id);
                }
            }

            for (var i = 0; i < motionDrivenIds.Count; i++)
            {
                var id = motionDrivenIds[i];
                float baseline;
                if (!cleanupBaselines.TryGetValue(id, out baseline)) continue;
                if (IsContinuouslyDrivenParam(id)) continue;
                if (IsOwnedByActiveExpressionOrFlash(id)) continue;
                if (_expressions != null && _expressions.SmileOn && IsSmileOwnedParam(id)) continue;
                if (preHadManualMotion && _motion != null
                    && _motion.IsParameterDrivenByMotion(id))
                {
                    continue;
                }

                var parameter = _bridge != null ? _bridge.Find(id) : null;
                if (parameter == null) continue;
                AddCleanup(id, parameter, baseline);
                if (!fallbackIds.Contains(id)) fallbackIds.Add(id);
                if (releasedSeen.Add(id))
                {
                    releasedIds.Add(id);
                }
            }

            if (_deferredRestore)
            {
                _pendingExprCleanupIds.Clear();
                _pendingExprCleanupIds.AddRange(releasedIds);
                _pendingExprCleanupBaselines.Clear();
                for (var i = 0; i < releasedIds.Count; i++)
                {
                    float baseline;
                    if (cleanupBaselines.TryGetValue(releasedIds[i], out baseline))
                    {
                        _pendingExprCleanupBaselines[releasedIds[i]] = baseline;
                    }
                }
            }
            else if (_expressions != null && releasedIds.Count > 0)
            {
                _expressions.SchedulePreviewManualCleanup(releasedIds, cleanupBaselines);
            }

            _targets.Clear();
            _cleanupUntil = _cleanup.Count > 0 ? now + CustomPresetCatalog.CleanupSeconds : 0f;
            var endedId = _activePresetId;
            var endedName = _activePresetName;
            var cleanupCount = _cleanup.Count;
            _activePresetId = string.Empty;
            _activePresetName = string.Empty;
            _idleApplied = false;
            if (!sleepBlocked || !_deferredRestore)
            {
                _snapshot = null;
            }
            _modelBaselines.Clear();
            _entryModelValues.Clear();
            _endAt = 0f;
            _endingAt = 0f;
            _endReason = string.Empty;
            _stage = _cleanup.Count > 0 ? Stage.Cleanup : Stage.Idle;
            Debug.Log("CI_PRESET end id=" + endedId + " name=" + endedName + " reason=" + reason
                + " cleanup=" + cleanupCount);
            if (sleepBlocked)
            {
                Debug.Log("CI_PRESET sleepEnd id=" + endedId + " reason=" + reason
                    + " deferredRestore=" + _deferredRestore + " cleanup=" + cleanupCount);
            }
            Debug.Log("CI_TUNE release id=" + endedId + " reason=" + reason
                + " fallback=" + (fallbackIds.Count > 0 ? string.Join(",", fallbackIds.ToArray()) : "none")
                + " handoff=" + (handoffIds.Count > 0 ? string.Join(",", handoffIds.ToArray()) : "none")
                + " cleanup=" + cleanupCount);
            RaiseStateChanged();
        }

        private void RestoreDimensionsForReplace()
        {
            RestoreAppliedDimensions();
            _deferredRestore = false;

            if (_targets.Count > 0)
            {
                foreach (var target in _targets)
                {
                    if (NeedsReleaseFallback(target.Id))
                    {
                        AddCleanup(target.Id, target.Parameter, target.Baseline);
                    }
                }

                _targets.Clear();
                _cleanupUntil = _cleanup.Count > 0 ? Now + CustomPresetCatalog.CleanupSeconds : 0f;
            }

            _endAt = 0f;
            _endingAt = 0f;
            _endReason = string.Empty;
            _stage = Stage.Idle;
        }

        private void CaptureSnapshotAndBaselines()
        {
            _snapshot = CaptureSnapshot();
            CaptureModelBaselines();
            _targets.Clear();
        }

        private Snapshot CaptureSnapshot()
        {
            var snapshot = new Snapshot();
            if (_expressions != null)
            {
                var manual = _expressions.ManualNames;
                if (manual != null)
                {
                    for (var i = 0; i < manual.Count; i++)
                    {
                        if (!string.IsNullOrEmpty(manual[i]))
                        {
                            snapshot.ManualExpressions.Add(manual[i]);
                        }
                    }
                }

                snapshot.SelectedExpression = _expressions.SelectedName ?? string.Empty;
            }

            if (_motion != null)
            {
                snapshot.HadManualMotion = _motion.IsManualAction;
                snapshot.ManualMotionName = _motion.CurrentAction ?? string.Empty;
                snapshot.HadControlActionHeadIdle = _motion.IsControlActionHeadIdle;
            }

            return snapshot;
        }

        private void CaptureModelBaselines()
        {
            _modelBaselines.Clear();
            _entryModelValues.Clear();
            if (_bridge != null)
            {
                for (var i = 0; i < CustomPresetCatalog.AllowedParamIds.Length; i++)
                {
                    var id = CustomPresetCatalog.AllowedParamIds[i];
                    var parameter = _bridge.Find(id);
                    if (parameter != null)
                    {
                        _modelBaselines[id] = Finite(parameter.Value, parameter.DefaultValue);
                    }
                }
            }

            var model = _host != null ? _host.CurrentModel : null;
            if (model != null && model.Parameters != null)
            {
                for (var i = 0; i < model.Parameters.Length; i++)
                {
                    var parameter = model.Parameters[i];
                    if (parameter == null || string.IsNullOrEmpty(parameter.Id)) continue;
                    _entryModelValues[parameter.Id] =
                        Finite(parameter.Value, parameter.DefaultValue);
                }
            }
        }

        private void RestoreExpressionsFromSnapshot()
        {
            if (_expressions == null || _snapshot == null)
            {
                return;
            }

            if (_snapshot.ManualExpressions.Count > 0)
            {
                _expressions.SetManualExpressions(_snapshot.ManualExpressions, false);
                return;
            }

            _expressions.ClearManualExpressions();
            if (!string.IsNullOrEmpty(_snapshot.SelectedExpression)
                && ExpressionNames.Find(_snapshot.SelectedExpression, _expressions.Names) != null)
            {
                _expressions.Play(_snapshot.SelectedExpression);
            }
        }

        private void RestoreMotionFromSnapshot()
        {
            if (_motion == null || _snapshot == null)
            {
                return;
            }

            if (_snapshot.HadManualMotion && _motion.HasAction(_snapshot.ManualMotionName))
            {
                if (_motion.CurrentAction != _snapshot.ManualMotionName)
                {
                    if (_snapshot.HadControlActionHeadIdle)
                    {
                        _motion.PlayActionForControl(_snapshot.ManualMotionName);
                    }
                    else
                    {
                        _motion.PlayAction(_snapshot.ManualMotionName);
                    }
                }
                else if (_snapshot.HadControlActionHeadIdle)
                {
                    _motion.RestoreControlActionHeadIdle();
                }
                else
                {
                    _motion.ClearControlActionHeadIdle();
                }

                return;
            }

            var idleName = _motion.ActionCount > 0 ? _motion.ActionNameAt(0) : "IDLE";
            if (_motion.CurrentAction != idleName)
            {
                _motion.Play(0);
            }
        }

        private void RestoreAppliedDimensions()
        {
            if (_appliedExpressions)
            {
                RestoreExpressionsFromSnapshot();
                _appliedExpressions = false;
            }

            if (_appliedMotion)
            {
                RestoreMotionFromSnapshot();
                _appliedMotion = false;
            }
        }

        private void FlushDeferredRestore()
        {
            if (!_deferredRestore)
            {
                return;
            }

            RestoreAppliedDimensions();
            _deferredRestore = false;
            _snapshot = null;
            if (_expressions != null && _pendingExprCleanupIds.Count > 0)
            {
                _expressions.SchedulePreviewManualCleanup(
                    _pendingExprCleanupIds, _pendingExprCleanupBaselines);
            }
            _pendingExprCleanupIds.Clear();
            _pendingExprCleanupBaselines.Clear();
            Debug.Log("CI_PRESET restore deferred=1 wake=1");
        }

        private void HoldCleanupThroughSleep(float now)
        {
            if (_cleanup.Count == 0)
            {
                return;
            }

            // 睡眠期间不写 cleanup，但保持窗口未过期；醒来重新给完整 1.2s 兜底。
            _cleanupUntil = now + CustomPresetCatalog.CleanupSeconds;
        }

        private void OnModelChanged()
        {
            EnsureInit();
            var hadState = _previewSession || _stage != Stage.Idle || _snapshot != null
                || _targets.Count > 0 || _cleanup.Count > 0 || _appliedExpressions || _appliedMotion;
            if (!hadState)
            {
                return;
            }

            var id = _activePresetId;
            var name = _activePresetName;
            var preview = _previewSession;
            ResetState();
            Debug.Log("CI_PRESET cancel id=" + id + " name=" + name + " reason=modelChanged"
                + (preview ? " preview=1" : string.Empty));
            RaiseStateChanged();
        }

        private void ResetState()
        {
            _stage = Stage.Idle;
            _snapshot = null;
            _targets.Clear();
            _cleanup.Clear();
            _modelBaselines.Clear();
            _entryModelValues.Clear();
            _pendingExprCleanupIds.Clear();
            _pendingExprCleanupBaselines.Clear();
            _cleanupUntil = 0f;
            _endAt = 0f;
            _endingAt = 0f;
            _endReason = string.Empty;
            _activePresetId = string.Empty;
            _activePresetName = string.Empty;
            _idleApplied = false;
            _lastActiveLogAt = 0f;
            _appliedExpressions = false;
            _appliedMotion = false;
            _deferredRestore = false;
            _wasSleepBlocked = false;
            _previewSession = false;
            _previewTimed = false;
            _previewModel = null;
            _previewModelId = string.Empty;
            _previewTouchedIds.Clear();
            _previewExprTouchedIds.Clear();
            _previewEntryValues.Clear();
            _previewLastExprNames.Clear();
            _previewLastMotionName = string.Empty;
            _previewExprTouched = false;
            _previewMotionTouched = false;
        }

        private void StepCleanup(float now)
        {
            if (_cleanup.Count == 0)
            {
                if (_stage == Stage.Cleanup)
                {
                    _stage = Stage.Idle;
                    Debug.Log("CI_PRESET cleanup done");
                    RaiseStateChanged();
                }

                return;
            }

            if (now >= _cleanupUntil)
            {
                WriteCleanupNow();
                _cleanup.Clear();
                _cleanupUntil = 0f;
                if (_stage == Stage.Cleanup)
                {
                    _stage = Stage.Idle;
                    Debug.Log("CI_PRESET cleanup done");
                    RaiseStateChanged();
                }

                return;
            }

            WriteCleanupNow();
        }

        private void WriteCleanupNow()
        {
            if (_bridge == null)
            {
                return;
            }

            for (var i = 0; i < _cleanup.Count; i++)
            {
                var item = _cleanup[i];
                if (item.Parameter == null || IsActiveTarget(item.Id)
                    || IsOwnedByActiveExpressionOrFlash(item.Id)
                    || !NeedsReleaseFallback(item.Id))
                {
                    continue;
                }

                _bridge.SetRaw(item.Parameter, item.Baseline);
            }
        }

        private void WriteOverlay(float now, bool finalPass)
        {
            if (_targets.Count == 0)
            {
                return;
            }

            float weight;
            if (_stage == Stage.Ending)
            {
                var begin = _endingAt - _fade;
                var t = _fade <= 0.0001f ? 1f : Mathf.Clamp01((now - begin) / _fade);
                weight = 1f - Mathf.SmoothStep(0f, 1f, t);
            }
            else
            {
                weight = _fade <= 0.0001f
                    ? 1f
                    : Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((now - _applyAt) / _fade));
            }

            for (var i = 0; i < _targets.Count; i++)
            {
                var target = _targets[i];
                if (target.Parameter == null)
                {
                    continue;
                }

                var value = Mathf.Lerp(target.Baseline, target.Target, weight);
                if (!CustomPresetCatalog.IsFinite(value))
                {
                    continue;
                }

                if (target.Id == "ParamEyeLOpen" || target.Id == "ParamEyeROpen")
                {
                    if (!finalPass)
                    {
                        continue;
                    }

                    var defaultEye = target.Parameter.DefaultValue;
                    var ratio = Mathf.Abs(defaultEye) > 0.0001f ? value / defaultEye : value;
                    var combinedEye = target.Parameter.Value * ratio;
                    if (!CustomPresetCatalog.IsFinite(combinedEye))
                    {
                        continue;
                    }

                    _bridge.SetRaw(target.Parameter, Mathf.Clamp(combinedEye,
                        target.Parameter.MinimumValue, target.Parameter.MaximumValue));
                    continue;
                }

                if (target.Id == "ParamMouthOpenY")
                {
                    // 静默预设值 + 口型叠加：说话时仍开合，停说回到预设值。
                    var talk = _mouth != null ? Mathf.Clamp01(_mouth.CurrentOpen) : 0f;
                    var combinedMouth = Mathf.Clamp01(value + (1f - value) * talk);
                    _bridge.SetRaw(target.Parameter, combinedMouth);
                    continue;
                }

                _bridge.SetRaw(target.Parameter, value);
            }
        }

        private bool SleepBlocksWrites()
        {
            var sleep = _sleep != null ? _sleep : PetSleep.Instance;
            return sleep != null && (!sleep.IsAwake || sleep.IsWaking);
        }

        private bool IsActiveTarget(string id)
        {
            if (_stage != Stage.Active && _stage != Stage.Ending)
            {
                return false;
            }

            for (var i = 0; i < _targets.Count; i++)
            {
                if (_targets[i].Id == id)
                {
                    return true;
                }
            }

            return false;
        }

        private bool NeedsReleaseFallback(string id)
        {
            if (string.IsNullOrEmpty(id) || IsContinuouslyDrivenParam(id))
            {
                return false;
            }

            if (IsOwnedByActiveExpressionOrFlash(id))
            {
                return false;
            }

            if (_expressions != null && _expressions.SmileOn && IsSmileOwnedParam(id))
            {
                return false;
            }

            if (_motion != null && _motion.IsParameterDrivenByMotion(id))
            {
                return false;
            }

            return true;
        }

        private static bool IsContinuouslyDrivenParam(string id)
        {
            switch (id)
            {
                case "ParamMouthOpenY":
                case "ParamEyeLOpen":
                case "ParamEyeROpen":
                case "ParamEyeBallX":
                case "ParamEyeBallY":
                case "ParamAngleX":
                case "ParamAngleY":
                case "ParamAngleZ":
                    return true;
                default:
                    return false;
            }
        }

        private static bool IsSmileOwnedParam(string id)
        {
            switch (id)
            {
                case "ParamMouthForm":
                case "EyeSmile":
                case "ParamBrowLY":
                case "ParamBrowRY":
                case "ParamBrowLAngle":
                case "ParamBrowRAngle":
                    return true;
                default:
                    return false;
            }
        }

        private bool IsOwnedByActiveExpressionOrFlash(string id)
        {
            if (_expressions == null)
            {
                return false;
            }

            var active = _expressions.ActiveExpressionParameterIds;
            if (active != null)
            {
                for (var i = 0; i < active.Count; i++)
                {
                    if (active[i] == id)
                    {
                        return true;
                    }
                }
            }

            if (_expressions.IsFlashing)
            {
                var flash = _expressions.FlashTargetIds;
                if (flash != null)
                {
                    for (var i = 0; i < flash.Count; i++)
                    {
                        if (flash[i] == id)
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        private void AddCleanup(string id, CubismParameter parameter, float baseline)
        {
            if (string.IsNullOrEmpty(id) || parameter == null)
            {
                return;
            }

            for (var i = 0; i < _cleanup.Count; i++)
            {
                if (_cleanup[i].Id == id)
                {
                    _cleanup[i].Parameter = parameter;
                    _cleanup[i].Baseline = baseline;
                    return;
                }
            }

            _cleanup.Add(new CleanupItem
            {
                Id = id,
                Parameter = parameter,
                Baseline = baseline
            });
        }

        private List<string> BuildSelectableMotionNames()
        {
            var names = new List<string>();
            if (_motion == null)
            {
                return names;
            }

            var count = _motion.ActionCount;
            for (var i = 1; i < count; i++)
            {
                var name = _motion.ActionNameAt(i);
                if (!string.IsNullOrEmpty(name) && !string.Equals(name, "IDLE", StringComparison.Ordinal))
                {
                    names.Add(name);
                }
            }

            return names;
        }

        private List<string> BuildAvailableParamIds()
        {
            var ids = new List<string>();
            if (_bridge == null)
            {
                return ids;
            }

            for (var i = 0; i < CustomPresetCatalog.AllowedParamIds.Length; i++)
            {
                var id = CustomPresetCatalog.AllowedParamIds[i];
                if (_bridge.Find(id) != null)
                {
                    ids.Add(id);
                }
            }

            return ids;
        }

        private void LogApplyReject(CustomPreset preset, string reason)
        {
            Debug.Log("CI_PRESET apply ok=False name="
                + (preset != null ? (preset.name ?? string.Empty) : "null")
                + " model=[" + (_host != null ? _host.CurrentId : "?") + "] reason=" + reason);
        }

        private string TargetsText()
        {
            if (_targets.Count == 0)
            {
                return "none";
            }

            var parts = new List<string>(_targets.Count);
            for (var i = 0; i < _targets.Count; i++)
            {
                var target = _targets[i];
                parts.Add(target.Id + ":" + target.Target.ToString("0.###")
                    + "<" + target.Baseline.ToString("0.###"));
            }

            return string.Join(",", parts.ToArray());
        }

        private static string Join(List<string> values)
        {
            return values != null && values.Count > 0 ? string.Join("+", values.ToArray()) : "none";
        }

        private static string MissingText(CustomPresetResolution resolution)
        {
            var parts = new List<string>();
            if (resolution.MissingExpressions.Count > 0)
            {
                parts.Add("expr=" + string.Join(",", resolution.MissingExpressions.ToArray()));
            }
            if (!string.IsNullOrEmpty(resolution.MissingMotion))
            {
                parts.Add("motion=" + resolution.MissingMotion);
            }
            if (resolution.MissingParams.Count > 0)
            {
                parts.Add("param=" + string.Join(",", resolution.MissingParams.ToArray()));
            }

            return parts.Count > 0 ? string.Join("|", parts.ToArray()) : "none";
        }

        private static float Finite(float value, float fallback)
        {
            if (!CustomPresetCatalog.IsFinite(value))
            {
                return CustomPresetCatalog.IsFinite(fallback) ? fallback : 0f;
            }

            return value;
        }

        private void RaiseStateChanged()
        {
            var handler = StateChanged;
            if (handler != null)
            {
                handler();
            }
        }
    }
}
