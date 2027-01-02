using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Live2D.Cubism.Core;
using Live2D.Cubism.Framework;
using Live2D.Cubism.Framework.Expression;
using UnityEngine;
using DeskPet.Story;

namespace DeskPet
{
    /// <summary>
    /// 表情：用模型自带的 exp3 表达式（SDK CubismExpressionController），
    /// 笑容用参数组直接写（对照 reference/desktop-renderer/app.js:703-768 SMILE_PARAMS / SMILE_PRESETS / applySmile）。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("DeskPet/Pet Expressions")]
    public sealed class PetExpressions : MonoBehaviour
    {
        private const string ExpressionListHint = "[PetExpressions] 模型没有表情列表";

        private static readonly string[][] MutexGroups =
        {
            new[] { "体型1", "体型2" }
        };

        /// <summary>从列表移除与 name 互斥的表情；唯一互斥策略来源。</summary>
        public static void RemoveMutexPeers(List<string> names, string name)
        {
            if (names == null || string.IsNullOrEmpty(name))
            {
                return;
            }

            foreach (var group in MutexGroups)
            {
                var contains = false;
                foreach (var item in group)
                {
                    if (item == name)
                    {
                        contains = true;
                        break;
                    }
                }

                if (!contains)
                {
                    continue;
                }

                foreach (var item in group)
                {
                    if (item != name)
                    {
                        names.Remove(item);
                    }
                }
            }
        }

        private static readonly string[] MouthParams = { "ParamMouthForm", "MouthSmile_L", "MouthSmile_R" };
        private static readonly string[] MouthOpenParams = { "ParamMouthOpenY" };
        private static readonly string[] EyeParams = { "EyeSmile" };
        private static readonly string[] BrowParams = { "ParamBrowLY", "ParamBrowRY", "ParamBrowLAngle", "ParamBrowRAngle" };

        [SerializeField]
        private ParamBridge _bridge;
        private CubismEyeBlinkController _eyeBlink;

        private CubismExpressionController _controller;
        private readonly List<string> _names = new List<string>();
        private readonly List<int> _indices = new List<int>();
        private readonly List<string> _activeExpressionIds = new List<string>();
        private int _pendingIndex = -1;
        private static readonly FieldInfo PlayingExpressionsField =
            typeof(CubismExpressionController).GetField("_playingExpressions", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo LastExpressionIndexField =
            typeof(CubismExpressionController).GetField("_lastExpressionIndex", BindingFlags.Instance | BindingFlags.NonPublic);

        public int Count
        {
            get { return _names.Count; }
        }

        public IReadOnlyList<string> Names
        {
            get { return _names; }
        }

        private float _flashUntil;
        private float _cleanupUntil;
        private float _manualCleanupUntil;
        private readonly List<KeyValuePair<string, float>> _manualCleanup =
            new List<KeyValuePair<string, float>>();
        private string _flashName = string.Empty;
        private readonly List<CubismParameter> _flashTargets = new List<CubismParameter>();
        private readonly List<float> _flashTargetValues = new List<float>();
        private readonly List<float> _flashBaselines = new List<float>();
        private string _flashPrev = string.Empty;
        private float _autoUntil;
        private CubismModel _model;
        private PetPresetRunner _presetRunner;

        private readonly List<string> _manualNames = new List<string>();
#if UNITY_EDITOR
        private Func<float> _cleanupClock;
#endif
        private readonly Dictionary<string, List<ExprParam>> _exprCache =
            new Dictionary<string, List<ExprParam>>();
        private readonly Dictionary<string, float> _compositeBaseline =
            new Dictionary<string, float>();
        private readonly HashSet<string> _compositeLastIds = new HashSet<string>();
        private string _autoName = string.Empty;
        private string _storyExprName = string.Empty;
        private string _storyExprRaw = string.Empty;
        private string _storyPresetName = string.Empty;
        private sealed class StoryPresetWrite
        {
            public float Baseline;
            public float Last;
        }
        private readonly Dictionary<string, StoryPresetWrite> _storyPresetWrites =
            new Dictionary<string, StoryPresetWrite>();
        private sealed class StoryPresetHold
        {
            public float Baseline;
            public float Stale;
        }
        private readonly Dictionary<string, StoryPresetHold> _storyPresetCleanup =
            new Dictionary<string, StoryPresetHold>();
        private float _storyPresetCleanupUntil;
        private bool _storyPresetMouthBusy;
        private string _storyFlashPresetName = string.Empty;
        private float _storyFlashPresetUntil;
        private bool _storyFlashReplaceStoryExpr;

        public string StoryExpressionName { get { return _storyExprName; } }
        public string AutoName { get { return _autoName; } }
        public string StoryExpressionRaw { get { return _storyExprRaw; } }
        public string StoryPresetName { get { return _storyPresetName; } }
        public bool HasStoryExpression
        {
            get { return !string.IsNullOrEmpty(_storyExprName) || !string.IsNullOrEmpty(_storyPresetName); }
        }
        public bool HasStoryPreset { get { return !string.IsNullOrEmpty(_storyPresetName); } }
        public bool HasStoryFlashPreset
        {
            get { return !string.IsNullOrEmpty(_storyFlashPresetName) && ManualCleanupNow < _storyFlashPresetUntil; }
        }
        public string StoryFlashPresetNameForTest { get { return _storyFlashPresetName; } }
        public bool HasStoryFlashPresetForTest { get { return HasStoryFlashPreset; } }
        public bool IsRuaReleasing { get { return _releasing; } }

        private sealed class ExprParam
        {
            public string Id;
            public CubismParameter Parameter;
            public float Value;
            public CubismParameterBlendMode Blend;
        }

        private sealed class ExprAgg
        {
            public CubismParameter Parameter;
            public float Add;
            public float Multiply = 1f;
            public float? Override;
        }

        private bool _smileOn;
        private float _smileMouth;
        private float _smileEyes;
        private float _smileBrow;
        private bool _releasing;
        private float _releaseStart;
        private float _releaseDuration = 0.5f;
        private float _releaseMouth;
        private float _releaseEyes;
        private float _releaseBrow;

        public bool SmileOn
        {
            get { return _smileOn; }
        }

        public string SelectedName { get; private set; } = string.Empty;
        private string _compositeAppliedNames = string.Empty;
        public string CompositeAppliedNamesForTest { get { return _compositeAppliedNames; } }

        public IReadOnlyList<string> ActiveExpressionParameterIds
        {
            get { return _activeExpressionIds; }
        }

        public IReadOnlyList<string> ManualNames
        {
            get { return _manualNames; }
        }

        public bool IsManualSelected(string name)
        {
            return !string.IsNullOrEmpty(name) && _manualNames.Contains(name);
        }

        /// <summary>手动表情当前实际写入的参数目标（仅被表情占用的参数返回 true）；供第二模型眨眼相乘/口型让位使用。</summary>
        public bool TryGetActiveExpressionTarget(string id, out float value)
        {
            value = 0f;
            if (string.IsNullOrEmpty(id) || _bridge == null || !_activeExpressionIds.Contains(id)) return false;
            return _bridge.TryGet(id, out value);
        }

        /// <summary>当前参数是否由手动/自动/flash/预设表达式层控制；ambient 只跳过实际被占用的参数 ID。</summary>
        public bool IsExpressionControlled(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return false;
            }

            for (var i = 0; i < _activeExpressionIds.Count; i++)
            {
                if (_activeExpressionIds[i] == id)
                {
                    return true;
                }
            }

            if (_flashUntil > 0f)
            {
                for (var i = 0; i < _flashTargets.Count; i++)
                {
                    if (_flashTargets[i] != null && _flashTargets[i].Id == id)
                    {
                        return true;
                    }
                }
            }

            if (_presetRunner == null)
            {
                _presetRunner = GetComponent<PetPresetRunner>();
                if (_presetRunner == null)
                {
                    _presetRunner = GetComponentInParent<PetPresetRunner>();
                }
            }

            return _presetRunner != null && _presetRunner.IsParameterDriven(id);
        }

        /// <summary>诊断：一次输出表情残留排查所需的全部状态与关键参数值。</summary>
        public void LogDiagnostics(string source)
        {
            var cleanup = new List<string>();
            for (var i = 0; i < _manualCleanup.Count; i++)
            {
                cleanup.Add(_manualCleanup[i].Key + "=" + _manualCleanup[i].Value.ToString("F3"));
            }

            Debug.Log("CI_EXPR_STATE src=" + source
                + " key7=" + FaceValue("key7").ToString("F3")
                + " lean=" + FaceValue("LeanInput").ToString("F2")
                + " selected=[" + SelectedName + "]"
                + " manual=[" + string.Join("+", _manualNames) + "]"
                + " flash=[" + _flashName + "] flashUntil=" + _flashUntil.ToString("F3")
                + " flashTargets=[" + string.Join(",", FlashTargetIds) + "]"
                + " cleanupUntil=" + _cleanupUntil.ToString("F3")
                + " manualCleanup=[" + string.Join(",", cleanup) + "] manualCleanupUntil="
                + _manualCleanupUntil.ToString("F3")
                + " active=[" + string.Join(",", _activeExpressionIds) + "]"
                + " ctrlIndex=" + (_controller != null ? _controller.CurrentExpressionIndex : -99)
                + " ctrlEnabled=" + (_controller != null && _controller.enabled)
                + " storyPreset=[" + _storyPresetName + "] flashPreset=[" + _storyFlashPresetName + "]"
                + " flashPresetUntil=" + _storyFlashPresetUntil.ToString("F3")
                + " flashReplaceStory=" + _storyFlashReplaceStoryExpr
                + " auto=[" + _autoName + "] autoUntil=" + _autoUntil.ToString("F3"));
        }

        private float ManualCleanupNow
        {
            get
            {
#if UNITY_EDITOR
                if (_cleanupClock != null)
                {
                    return _cleanupClock();
                }
#endif
                return Time.unscaledTime;
            }
        }

#if UNITY_EDITOR
        public void SetClockForTest(Func<float> clock)
        {
            _cleanupClock = clock;
        }

        public void ClearClockForTest()
        {
            _cleanupClock = null;
        }

        public bool SetExpressionParamsForTest(string expressionName, string[] ids, float[] values,
            CubismParameterBlendMode[] blends)
        {
            if (_model == null || string.IsNullOrEmpty(expressionName) || !_names.Contains(expressionName)) return false;
            if (ids == null || values == null || blends == null
                || ids.Length != values.Length || ids.Length != blends.Length) return false;
            var list = new List<ExprParam>();
            for (var i = 0; i < ids.Length; i++)
            {
                var parameter = _model.Parameters.FindById(ids[i]);
                if (parameter == null) return false;
                list.Add(new ExprParam
                {
                    Id = ids[i],
                    Parameter = parameter,
                    Value = values[i],
                    Blend = blends[i]
                });
            }
            _exprCache[expressionName] = list;
            return true;
        }

        public void ResetExpressionCacheForTest(string expressionName)
        {
            if (!string.IsNullOrEmpty(expressionName)) _exprCache.Remove(expressionName);
        }
#endif

        public int CurrentExpressionIndex
        {
            get { return _controller != null ? _controller.CurrentExpressionIndex : -1; }
        }

        public bool ControllerEnabled
        {
            get { return _controller != null && _controller.enabled; }
        }

        public bool HasActiveExpression
        {
            get
            {
                return _manualNames.Count > 0 || !string.IsNullOrEmpty(_storyExprName)
                    || !string.IsNullOrEmpty(_storyPresetName)
                    || !string.IsNullOrEmpty(_storyFlashPresetName)
                    || _flashUntil > 0f
                    || (_controller != null && _controller.CurrentExpressionIndex >= 0);
            }
        }

        /// <summary>当前是否正在闪表情（不含结束/取消后的基线兜底窗口）。</summary>
        public bool IsFlashing
        {
            get { return _flashUntil > 0f; }
        }

        public string FlashName { get { return _flashName; } }

        public int FlashTargetCount { get { return _flashTargets.Count; } }

        public IReadOnlyList<string> FlashTargetIds
        {
            get
            {
                var ids = new List<string>(_flashTargets.Count);
                for (var i = 0; i < _flashTargets.Count; i++)
                {
                    if (_flashTargets[i] != null) ids.Add(_flashTargets[i].Id);
                }

                return ids;
            }
        }

        public CubismModel BoundModel { get { return _model; } }

        private void Awake()
        {
            if (_bridge == null)
            {
                _bridge = GetComponent<ParamBridge>();
            }

            _model = GetComponent<CubismModel>();
            if (_model == null)
            {
                _model = GetComponentInChildren<CubismModel>(true);
            }

            _controller = GetComponent<CubismExpressionController>();
            if (_controller == null)
            {
                _controller = GetComponentInChildren<CubismExpressionController>(true);
            }

            if (_controller == null || _controller.ExpressionsList == null
                || _controller.ExpressionsList.CubismExpressionObjects == null)
            {
                Debug.LogWarning(ExpressionListHint);
                return;
            }

            for (var i = 0; i < _controller.ExpressionsList.CubismExpressionObjects.Length; i++)
            {
                var expression = _controller.ExpressionsList.CubismExpressionObjects[i];
                if (expression == null)
                {
                    continue;
                }

                // 资产名是「脸红.exp3」，UI 用干净名字「脸红」
                var displayName = expression.name;
                if (displayName.EndsWith(".exp3", StringComparison.Ordinal))
                {
                    displayName = displayName.Substring(0, displayName.Length - ".exp3".Length);
                }

                _names.Add(displayName);
                _indices.Add(i);
            }

            Debug.Log("CI_EXPR loaded count=" + _names.Count
                + " first=" + NameAt(0) + " last=" + NameAt(_names.Count - 1));

            var settings = SettingsStore.Current;
            if (settings != null)
            {
                ConfigureSmile(settings.smileEnabled, settings.smileMouth,
                    settings.smileEyes, settings.smileBrow);
            }
        }

        /// <summary>M3 ModelHost 重绑：外部模型没有 Expressions 时 Count=0，手动合成器保留。</summary>
        public void BindModel(CubismModel model)
        {
            CancelInvoke("EndFlash");
            CancelRelease();
            ReleaseStoryPresetWrites();
            _storyPresetWrites.Clear();
            ClearStoryPresetCleanupHold();
            _flashTargets.Clear();
            _flashTargetValues.Clear();
            _flashBaselines.Clear();
            _autoUntil = 0f;
            _model = model;
            _bridge = GetComponent<ParamBridge>();
            if (_bridge == null) _bridge = GetComponentInParent<ParamBridge>();
            _controller = model != null ? model.GetComponent<CubismExpressionController>() : null;
            if (_controller == null && model != null)
            {
                _controller = model.GetComponentInChildren<CubismExpressionController>(true);
            }

            _names.Clear();
            _indices.Clear();
            _activeExpressionIds.Clear();
            _manualNames.Clear();
            _exprCache.Clear();
            _presetRunner = null;
            _compositeBaseline.Clear();
            _compositeLastIds.Clear();
            _pendingIndex = -1;
            _flashUntil = 0f;
            _cleanupUntil = 0f;
            _manualCleanupUntil = 0f;
            _manualCleanup.Clear();
            _flashName = string.Empty;
            _flashPrev = string.Empty;
            _autoName = string.Empty;
            _storyExprName = string.Empty;
            _storyExprRaw = string.Empty;
            _storyPresetName = string.Empty;
            _storyFlashPresetName = string.Empty;
            _storyFlashPresetUntil = 0f;
            _storyFlashReplaceStoryExpr = false;
            _smileOn = false;
            SelectedName = string.Empty;
            LogDiagnostics("bind");
            if (_controller != null && _controller.ExpressionsList != null
                && _controller.ExpressionsList.CubismExpressionObjects != null)
            {
                for (var i = 0; i < _controller.ExpressionsList.CubismExpressionObjects.Length; i++)
                {
                    var expression = _controller.ExpressionsList.CubismExpressionObjects[i];
                    if (expression == null) continue;
                    var displayName = expression.name;
                    if (displayName.EndsWith(".exp3", StringComparison.Ordinal))
                    {
                        displayName = displayName.Substring(0, displayName.Length - ".exp3".Length);
                    }
                    _names.Add(displayName);
                    _indices.Add(i);
                }
            }

            RestoreManualFromSettingsIfNeeded();
        }

        /// <summary>
        /// 模型就绪时按当前模型有效表情名过滤并恢复主界面持久化手动层；B（SecondModelHost）不继承 A 手动层。
        /// 只在绑定/模型准备处调用，不在每帧或 flash 清理里回放；persistSettings=false 不反写 settings。
        /// </summary>
        public bool RestoreManualFromSettingsIfNeeded()
        {
            if (GetComponentInParent<SecondModelHost>() != null)
            {
                return false;
            }

            if (_names == null || _names.Count == 0)
            {
                return false;
            }

            var settings = SettingsStore.Current;
            if (settings == null || settings.manualExpressions == null)
            {
                return false;
            }

            var valid = new List<string>();
            for (var i = 0; i < settings.manualExpressions.Count; i++)
            {
                var name = settings.manualExpressions[i];
                if (string.IsNullOrEmpty(name)) continue;
                if (_names.IndexOf(name) < 0) continue;
                if (valid.Contains(name)) continue;
                valid.Add(name);
            }

            if (SameNameList(_manualNames, valid))
            {
                return false;
            }

            SetManualExpressions(valid, false);
            Debug.Log("CI_EXPR manual restore valid=[" + string.Join("+", valid)
                + "] raw=[" + string.Join("+", settings.manualExpressions) + "]");
            return true;
        }

        private string ResolveExpressionModelId()
        {
            var host = GetComponent<ModelHost>();
            if (host == null) host = GetComponentInParent<ModelHost>();
            if (host != null)
            {
                return host.CurrentId ?? string.Empty;
            }

            var second = GetComponentInParent<SecondModelHost>();
            if (second != null)
            {
                return second.CurrentId ?? string.Empty;
            }

            var settings = SettingsStore.Current;
            return settings != null ? (settings.activeModelId ?? string.Empty) : string.Empty;
        }

        /// <summary>水印类（名称或用户标签「水印」）统一由手动层管理，不接临时表情。</summary>
        public bool IsWatermarkExpression(string name)
        {
            if (string.IsNullOrEmpty(name) || _names.IndexOf(name) < 0)
            {
                return false;
            }

            return AiLabelVocab.IsWatermark(ResolveExpressionModelId(),
                AiLabelKind.Expression, name);
        }

        public string NameAt(int index)
        {
            return index >= 0 && index < _names.Count ? _names[index] : string.Empty;
        }

        /// <summary>播放一个 exp3 表情；同名连点也能重播（先复位再置位）。</summary>
        public bool Play(string name)
        {
            CancelRelease();
            if (_controller == null)
            {
                return false;
            }

            if (IsWatermarkExpression(name))
            {
                Debug.Log("CI_EXPR watermark ignored source=play name=[" + name + "]");
                return false;
            }

            if (_manualNames.Count > 0)
            {
                Debug.Log("CI_EXPR auto ignored; manual active=" + string.Join("+", _manualNames));
                return false;
            }

            var index = _names.IndexOf(name);
            if (index < 0)
            {
                return false;
            }

            _controller.enabled = true;
            _activeExpressionIds.Clear();
            var data = _controller.ExpressionsList.CubismExpressionObjects[_indices[index]];
            if (data != null && data.Parameters != null)
            {
                foreach (var parameter in data.Parameters)
                {
                    _activeExpressionIds.Add(parameter.Id);
                }
            }

            _controller.CurrentExpressionIndex = -1;
            _pendingIndex = _indices[index];
            SelectedName = name;
            _autoUntil = 0f;
            _autoName = string.Empty;
            Debug.Log("CI_EXPR play name=" + name + " index=" + _pendingIndex);
            LogDiagnostics("play:" + name);
            return true;
        }

        /// <summary>一次性自动表情：到时清控制器与参数，避免羁绊等 Play 调用永久停留。</summary>
        public bool PlayFor(string name, float seconds)
        {
            if (!Play(name))
            {
                return false;
            }

            _autoName = name;
            _autoUntil = ManualCleanupNow + Mathf.Max(0.2f, seconds);
            Debug.Log("CI_EXPR playFor name=" + name + " dur=" + seconds.ToString("F2"));
            LogDiagnostics("playFor:" + name);
            return true;
        }

        public bool AddManual(string name)
        {
            if (_controller == null || string.IsNullOrEmpty(name))
            {
                return false;
            }

            var index = _names.IndexOf(name);
            if (index < 0)
            {
                return false;
            }

            if (_manualNames.Contains(name))
            {
                return true;
            }

            _manualCleanupUntil = 0f;
            _manualCleanup.Clear();
            RestoreComposite();
            RemoveMutex(name);

            _manualNames.Add(name);
            EnsureExpressionLoaded(name);
            StopExpressionController();
            ApplyManualComposite();
            SelectedName = name;
            Debug.Log("CI_EXPR manual add name=" + name
                + " manual=" + string.Join("+", _manualNames));
            LogDiagnostics("manual.add:" + name);
            return true;
        }

        public bool RemoveManual(string name)
        {
            if (!_manualNames.Remove(name))
            {
                return false;
            }

            // 外部模型的 CubismParameterStore 会把只写一次的恢复值回滚；
            // 取消手动表情时像 CancelFlash 一样保留 1.2s 基线兜底，避免画面残留。
            var cleanup = new List<KeyValuePair<string, float>>(_compositeBaseline);
            RestoreComposite();
            if (_manualNames.Count == 0)
            {
                StopExpressionController();
                SelectedName = string.Empty;
                if (!string.IsNullOrEmpty(_storyExprName)) ApplyManualComposite();
            }
            else
            {
                StopExpressionController();
                SelectedName = _manualNames[_manualNames.Count - 1];
                ApplyManualComposite();
            }

            if (cleanup.Count > 0)
            {
                _manualCleanup.Clear();
                _manualCleanup.AddRange(cleanup);
                _manualCleanupUntil = ManualCleanupNow + 1.2f;
            }

            Debug.Log("CI_EXPR manual remove name=" + name
                + " manual=" + string.Join("+", _manualNames));
            LogDiagnostics("manual.remove:" + name);
            return true;
        }

        public bool SetManualExpressions(IEnumerable<string> names, bool persistSettings = true)
        {
            _manualCleanupUntil = 0f;
            _manualCleanup.Clear();
            RestoreComposite();
            _manualNames.Clear();
            StopExpressionController();
            _activeExpressionIds.Clear();
            SelectedName = string.Empty;

            if (names != null)
            {
                foreach (var name in names)
                {
                    if (string.IsNullOrEmpty(name) || _names.IndexOf(name) < 0
                        || _manualNames.Contains(name))
                    {
                        continue;
                    }

                    RemoveMutex(name);
                    _manualNames.Add(name);
                    EnsureExpressionLoaded(name);
                    SelectedName = name;
                }
            }

            if (_manualNames.Count > 0 || !string.IsNullOrEmpty(_storyExprName))
            {
                StopExpressionController();
                ApplyManualComposite();
            }

            var changed = false;
            if (persistSettings)
            {
                var settings = SettingsStore.Current;
                if (settings != null)
                {
                    if (settings.manualExpressions == null)
                    {
                        settings.manualExpressions = new List<string>();
                        changed = _manualNames.Count > 0;
                    }
                    else if (!SameNameList(settings.manualExpressions, _manualNames))
                    {
                        changed = true;
                    }

                    settings.manualExpressions.Clear();
                    settings.manualExpressions.AddRange(_manualNames);
                }
            }

            Debug.Log("CI_EXPR manual set=" + string.Join("+", _manualNames)
                + " persist=" + persistSettings);
            LogDiagnostics("manual.set");
            return changed;
        }

        private static bool SameNameList(List<string> left, List<string> right)
        {
            if (left == null || right == null)
            {
                return left == right;
            }

            if (left.Count != right.Count)
            {
                return false;
            }

            for (var i = 0; i < left.Count; i++)
            {
                if (left[i] != right[i])
                {
                    return false;
                }
            }

            return true;
        }

        public void ClearManualExpressions()
        {
            RestoreComposite();
            _manualNames.Clear();
            SelectedName = string.Empty;
            StopExpressionController();
            if (!string.IsNullOrEmpty(_storyExprName)) ApplyManualComposite();
            LogDiagnostics("manual.clear");
        }

        /// <summary>向导实时预览：恢复进入前表情快照，并把被取消表情驱动的参数在 1.2s 内持续写回进入前值。</summary>
        public void RestorePreviewExpressionState(IEnumerable<string> manualNames, string selectedName,
            IList<string> releasedIds, IDictionary<string, float> baselineValues)
        {
            var names = new List<string>();
            if (manualNames != null)
            {
                foreach (var name in manualNames)
                {
                    if (!string.IsNullOrEmpty(name)) names.Add(name);
                }
            }

            if (names.Count > 0)
            {
                SetManualExpressions(names, false);
            }
            else
            {
                ClearManualExpressions();
                if (!string.IsNullOrEmpty(selectedName) && _names.IndexOf(selectedName) >= 0)
                {
                    Play(selectedName);
                }
            }

            SchedulePreviewManualCleanup(releasedIds, baselineValues);
        }

        /// <summary>复用踩坑手册 §2.7/§2.9 的 1.2s 手动取消基线兜底，避免外部 CubismParameterStore 回滚。</summary>
        public void SchedulePreviewManualCleanup(IList<string> releasedIds,
            IDictionary<string, float> baselineValues)
        {
            if (releasedIds == null || releasedIds.Count == 0 || baselineValues == null)
            {
                return;
            }

            var cleanup = new List<KeyValuePair<string, float>>();
            for (var i = 0; i < releasedIds.Count; i++)
            {
                var id = releasedIds[i];
                if (string.IsNullOrEmpty(id)) continue;
                if (_activeExpressionIds.Contains(id)) continue;
                float baseline;
                if (!baselineValues.TryGetValue(id, out baseline)) continue;
                cleanup.Add(new KeyValuePair<string, float>(id, baseline));
            }

            if (cleanup.Count == 0)
            {
                return;
            }

            _manualCleanup.Clear();
            _manualCleanup.AddRange(cleanup);
            _manualCleanupUntil = ManualCleanupNow + 1.2f;
        }

#if UNITY_EDITOR
        public bool HasManualCleanupForTest
        {
            get { return _manualCleanup.Count > 0 && ManualCleanupNow < _manualCleanupUntil; }
        }
#endif

        private void RemoveMutex(string name)
        {
            RemoveMutexPeers(_manualNames, name);
        }

        private void EnsureExpressionLoaded(string name)
        {
            if (_exprCache.ContainsKey(name))
            {
                return;
            }

            var list = new List<ExprParam>();
            var index = _names.IndexOf(name);
            if (index < 0 || _model == null || _controller == null
                || _controller.ExpressionsList == null)
            {
                _exprCache[name] = list;
                return;
            }

            var data = _controller.ExpressionsList.CubismExpressionObjects[_indices[index]];
            if (data != null && data.Parameters != null)
            {
                foreach (var item in data.Parameters)
                {
                    var parameter = _model.Parameters.FindById(item.Id);
                    if (parameter == null)
                    {
                        continue;
                    }

                    list.Add(new ExprParam
                    {
                        Id = item.Id,
                        Parameter = parameter,
                        Value = item.Value,
                        Blend = item.Blend
                    });
                }
            }

            _exprCache[name] = list;
        }

        private float PrePresetBaseline(string id, float current)
        {
            if (string.IsNullOrEmpty(id))
            {
                return current;
            }

            if (_presetRunner == null)
            {
                _presetRunner = GetComponent<PetPresetRunner>();
                if (_presetRunner == null)
                {
                    _presetRunner = GetComponentInParent<PetPresetRunner>();
                }
            }

            float baseValue;
            if (_presetRunner != null && _presetRunner.TryGetPrePresetBaseValue(id, out baseValue))
            {
                return baseValue;
            }

            for (var i = 0; i < _flashTargets.Count; i++)
            {
                if (_flashTargets[i] != null && _flashTargets[i].Id == id && i < _flashBaselines.Count)
                {
                    return _flashBaselines[i];
                }
            }

            StoryPresetHold hold;
            if (_storyPresetCleanup.TryGetValue(id, out hold) && hold != null
                && _storyPresetCleanupUntil > 0f && ManualCleanupNow < _storyPresetCleanupUntil
                && !float.IsNaN(hold.Baseline) && !float.IsInfinity(hold.Baseline))
            {
                return hold.Baseline;
            }

            return current;
        }

        private void RestoreComposite()
        {
            if (_bridge != null)
            {
                foreach (var pair in _compositeBaseline)
                {
                    var parameter = _model != null ? _model.Parameters.FindById(pair.Key) : null;
                    if (parameter != null)
                    {
                        _bridge.SetRaw(parameter, pair.Value);
                    }
                }
            }

            _compositeBaseline.Clear();
            _compositeLastIds.Clear();
            _activeExpressionIds.Clear();
        }

        private void AccumulateExpression(Dictionary<string, ExprAgg> agg, string name)
        {
            if (agg == null || string.IsNullOrEmpty(name)) return;
            EnsureExpressionLoaded(name);
            List<ExprParam> list;
            if (!_exprCache.TryGetValue(name, out list)) return;
            foreach (var item in list)
            {
                ExprAgg entry;
                if (!agg.TryGetValue(item.Id, out entry))
                {
                    entry = new ExprAgg { Parameter = item.Parameter };
                    agg[item.Id] = entry;
                }

                switch (item.Blend)
                {
                    case CubismParameterBlendMode.Multiply:
                        entry.Multiply *= item.Value;
                        break;
                    case CubismParameterBlendMode.Override:
                        entry.Override = item.Value;
                        break;
                    default:
                        entry.Add += item.Value;
                        break;
                }
            }
        }

        private void ApplyManualComposite()
        {
            _compositeAppliedNames = string.Empty;
            if ((_manualNames.Count == 0 && string.IsNullOrEmpty(_storyExprName))
                || _bridge == null || _model == null)
            {
                return;
            }

            var agg = new Dictionary<string, ExprAgg>();
            var applied = new HashSet<string>(StringComparer.Ordinal);
            var appliedOrder = new List<string>();
            if (!string.IsNullOrEmpty(_storyExprName) && !_storyFlashReplaceStoryExpr
                && applied.Add(_storyExprName))
            {
                appliedOrder.Add(_storyExprName);
                AccumulateExpression(agg, _storyExprName);
            }
            foreach (var name in _manualNames)
            {
                if (string.IsNullOrEmpty(name) || !applied.Add(name)) continue;
                appliedOrder.Add(name);
                AccumulateExpression(agg, name);
            }

            _compositeAppliedNames = string.Join("+", appliedOrder);

            _activeExpressionIds.Clear();
            foreach (var pair in agg)
            {
                if (!_compositeBaseline.ContainsKey(pair.Key))
                {
                    _compositeBaseline[pair.Key] = PrePresetBaseline(pair.Key, pair.Value.Parameter.Value);
                }

                var entry = pair.Value;
                var value = entry.Override ?? (_compositeBaseline[pair.Key] * entry.Multiply + entry.Add);
                value = Mathf.Clamp(value, entry.Parameter.MinimumValue, entry.Parameter.MaximumValue);
                _bridge.SetRaw(entry.Parameter, value);
                _activeExpressionIds.Add(pair.Key);
            }

            var stale = new List<string>();
            foreach (var id in _compositeLastIds)
            {
                if (!agg.ContainsKey(id))
                {
                    stale.Add(id);
                }
            }

            foreach (var id in stale)
            {
                var parameter = _model.Parameters.FindById(id);
                if (parameter != null && _compositeBaseline.TryGetValue(id, out var old))
                {
                    _bridge.SetRaw(parameter, old);
                }

                _compositeBaseline.Remove(id);
            }

            _compositeLastIds.Clear();
            foreach (var id in agg.Keys)
            {
                _compositeLastIds.Add(id);
            }
        }

        private bool TryResolveStoryPresetParams(string name, out List<CustomPresetParam> values)
        {
            values = null;
            if (string.IsNullOrEmpty(name) || _model == null) return false;
            var host = GetComponent<ModelHost>();
            if (host == null) host = GetComponentInParent<ModelHost>();
            var modelId = StoryPresetSupport.CurrentModelId(host);
            var paramIds = StoryPresetSupport.CurrentParamIds(host);
            if (paramIds == null || paramIds.Count == 0) paramIds = StoryPresetSupport.ParamIdsFromModel(_model);
            return StoryPresetSupport.TryResolveParams(name, modelId, paramIds, out values);
        }

        private bool HasStoryPresetParams(string name)
        {
            List<CustomPresetParam> values;
            return TryResolveStoryPresetParams(name, out values);
        }

        private bool StoryFlashPresetStateActive()
        {
            return !string.IsNullOrEmpty(_storyFlashPresetName) || _storyFlashPresetUntil > 0f;
        }

        /// <summary>剧情持续表情层：独立于手动层；空字符串=清除，未知名字静默跳过；节点 expr 也支持 preset:名字。</summary>
        public bool SetStoryExpression(string raw)
        {
            var wanted = (raw ?? string.Empty).Trim();
            if (wanted.Length == 0)
            {
                if (_storyExprRaw.Length == 0 && string.IsNullOrEmpty(_storyExprName)
                    && string.IsNullOrEmpty(_storyPresetName)) return true;
                if (!StoryFlashPresetStateActive()) ReleaseStoryPresetWrites();
                _storyExprRaw = string.Empty;
                _storyExprName = string.Empty;
                _storyPresetName = string.Empty;
                RefreshStoryComposite();
                Debug.Log("CI_EXPR story clear");
                return true;
            }

            if (StoryPresetSupport.IsPresetRaw(wanted))
            {
                var explicitName = StoryPresetSupport.NameFromRaw(wanted);
                if (IsWatermarkExpression(explicitName) || AiLabelVocab.IsWatermarkLabel(explicitName))
                {
                    IgnoreStoryWatermark(wanted, explicitName);
                    return false;
                }
                if (HasStoryPresetParams(explicitName))
                {
                    if (_storyExprRaw == wanted && string.IsNullOrEmpty(_storyExprName)
                        && _storyPresetName == explicitName) return true;
                    if (!StoryFlashPresetStateActive())
                    {
                        ReleaseStoryPresetWrites();
                        ClearStoryPresetCleanupHold();
                    }
                    _storyExprRaw = wanted;
                    _storyExprName = string.Empty;
                    _storyPresetName = explicitName;
                    RefreshStoryComposite();
                    Debug.Log("CI_EXPR story preset=" + explicitName + " explicit=true");
                    return true;
                }
                var hadPreset = !string.IsNullOrEmpty(_storyPresetName);
                if (!StoryFlashPresetStateActive())
                {
                    ReleaseStoryPresetWrites();
                    ClearStoryPresetCleanupHold();
                }
                if (_storyExprRaw != wanted || hadPreset)
                {
                    Debug.Log("CI_STORY_EXPR unknown=" + wanted);
                }
                _storyExprRaw = wanted;
                _storyExprName = string.Empty;
                _storyPresetName = string.Empty;
                RefreshStoryComposite();
                return false;
            }

            bool aliased;
            var resolved = ExpressionNames.Resolve(wanted, _names, out aliased);
            if (resolved != null && IsWatermarkExpression(resolved))
            {
                IgnoreStoryWatermark(wanted, resolved);
                return false;
            }
            if (resolved == null)
            {
                if (AiLabelVocab.IsWatermarkLabel(wanted))
                {
                    IgnoreStoryWatermark(wanted, wanted);
                    return false;
                }
                if (HasStoryPresetParams(wanted))
                {
                    if (_storyExprRaw == wanted && string.IsNullOrEmpty(_storyExprName)
                        && _storyPresetName == wanted) return true;
                    if (!StoryFlashPresetStateActive())
                    {
                        ReleaseStoryPresetWrites();
                        ClearStoryPresetCleanupHold();
                    }
                    _storyExprRaw = wanted;
                    _storyExprName = string.Empty;
                    _storyPresetName = wanted;
                    RefreshStoryComposite();
                    Debug.Log("CI_EXPR story preset=" + wanted + " fallback=true");
                    return true;
                }
                var hadPreset = !string.IsNullOrEmpty(_storyPresetName);
                if (!StoryFlashPresetStateActive())
                {
                    ReleaseStoryPresetWrites();
                    ClearStoryPresetCleanupHold();
                }
                if (_storyExprRaw != wanted || hadPreset)
                {
                    Debug.Log("CI_STORY_EXPR unknown=" + wanted);
                }
                _storyExprRaw = wanted;
                _storyExprName = string.Empty;
                _storyPresetName = string.Empty;
                RefreshStoryComposite();
                return false;
            }

            if (_storyExprName == resolved && _storyExprRaw == wanted
                && string.IsNullOrEmpty(_storyPresetName)) return true;
            if (!StoryFlashPresetStateActive())
            {
                ReleaseStoryPresetWrites();
                ClearStoryPresetCleanupHold();
            }
            _storyExprRaw = wanted;
            _storyExprName = resolved;
            _storyPresetName = string.Empty;
            RefreshStoryComposite();
            Debug.Log("CI_EXPR story set=" + resolved + (aliased ? " want=" + wanted : string.Empty));
            LogDiagnostics("story.set:" + resolved);
            return true;
        }

        private void IgnoreStoryWatermark(string raw, string name)
        {
            if (!StoryFlashPresetStateActive())
            {
                ReleaseStoryPresetWrites();
                ClearStoryPresetCleanupHold();
            }
            _storyExprRaw = raw ?? string.Empty;
            _storyExprName = string.Empty;
            _storyPresetName = string.Empty;
            RefreshStoryComposite();
            Debug.Log("CI_EXPR watermark ignored source=story name=[" + (name ?? string.Empty) + "]");
        }

        public void ClearStoryExpression()
        {
            ClearStoryExpression(true);
        }

        /// <summary>clearFlashPreset=false 只清节点保持层，保留选项/结局正在闪的临时预设。</summary>
        public void ClearStoryExpression(bool clearFlashPreset)
        {
            var hadTemp = !string.IsNullOrEmpty(_storyFlashPresetName) || _storyFlashPresetUntil > 0f;
            var hadStory = !string.IsNullOrEmpty(_storyExprRaw) || !string.IsNullOrEmpty(_storyExprName)
                || !string.IsNullOrEmpty(_storyPresetName) || (clearFlashPreset && hadTemp);
            if (clearFlashPreset)
            {
                if (hadTemp)
                {
                    Debug.Log("CI_EXPR story flash preset clear name=[" + _storyFlashPresetName + "]");
                }
                _storyFlashPresetName = string.Empty;
                _storyFlashPresetUntil = 0f;
                _storyFlashReplaceStoryExpr = false;
            }
            if (clearFlashPreset || !StoryFlashPresetStateActive()) ReleaseStoryPresetWrites();
            _storyExprRaw = string.Empty;
            _storyExprName = string.Empty;
            _storyPresetName = string.Empty;
            RefreshStoryComposite();
            Debug.Log("CI_EXPR story clear");
            if (hadStory)
            {
                LogDiagnostics("story.clear");
            }
        }

        private void ClearStoryPresetCleanupHold()
        {
            _storyPresetCleanup.Clear();
            _storyPresetCleanupUntil = 0f;
        }

        private void AddStoryPresetCleanupHold(string id, float baseline, float stale)
        {
            if (string.IsNullOrEmpty(id)) return;
            if (float.IsNaN(baseline) || float.IsInfinity(baseline)) return;
            StoryPresetHold hold;
            if (!_storyPresetCleanup.TryGetValue(id, out hold) || hold == null)
            {
                hold = new StoryPresetHold();
                _storyPresetCleanup[id] = hold;
            }
            hold.Baseline = baseline;
            hold.Stale = stale;
            _storyPresetCleanupUntil = ManualCleanupNow + 1.2f;
        }

        private bool StoryPresetHoldOwnedByOtherLayer(string id)
        {
            if (_activeExpressionIds.Contains(id)) return true;
            if (_compositeBaseline.ContainsKey(id)) return true;
            if (_flashTargets.Count > 0)
            {
                for (var i = 0; i < _flashTargets.Count; i++)
                {
                    if (_flashTargets[i] != null && _flashTargets[i].Id == id) return true;
                }
            }
            return false;
        }

        private void ApplyStoryPresetCleanupHold(bool mouthBusy)
        {
            if (_storyPresetCleanupUntil <= 0f) return;
            if (ManualCleanupNow >= _storyPresetCleanupUntil)
            {
                ClearStoryPresetCleanupHold();
                return;
            }
            if (_storyPresetCleanup.Count == 0 || _bridge == null || _model == null) return;
            var blink = StoryBlinkDrivingEye();
            foreach (var pair in _storyPresetCleanup)
            {
                var hold = pair.Value;
                if (hold == null) continue;
                if (StoryPresetHoldOwnedByOtherLayer(pair.Key)) continue;
                if (IsStoryEyeParam(pair.Key) && blink) continue;
                if ((pair.Key == "ParamMouthOpenY" || pair.Key == "ParamMouthForm") && mouthBusy) continue;
                var parameter = _model.Parameters.FindById(pair.Key);
                if (parameter == null) continue;
                // 只抵消 CubismParameterStore 把预设旧值回写；其他层改出的第三值不覆盖。
                if (Mathf.Abs(parameter.Value - hold.Baseline) <= 0.0001f) continue;
                if (Mathf.Abs(parameter.Value - hold.Stale) > 0.0001f) continue;
                _bridge.SetRaw(parameter, hold.Baseline);
            }
        }

        public bool HasStoryPresetCleanupForTest
        {
            get { return _storyPresetCleanup.Count > 0 && ManualCleanupNow < _storyPresetCleanupUntil; }
        }

        private bool IsStoryEyeParam(string id)
        {
            return id == "ParamEyeLOpen" || id == "ParamEyeROpen";
        }

        private bool StoryBlinkDrivingEye()
        {
            if (_eyeBlink == null)
            {
                _eyeBlink = GetComponent<CubismEyeBlinkController>();
                if (_eyeBlink == null && _model != null)
                {
                    _eyeBlink = _model.GetComponent<CubismEyeBlinkController>();
                }
            }
            return _eyeBlink != null && _eyeBlink.EyeOpening < 0.999f;
        }

        /// <summary>释放剧情预设写入过的参数：只恢复仍保持我们最后写入值的参数，避免残留也不覆盖其他层已改的值。</summary>
        private void ReleaseStoryPresetWrites()
        {
            if (_storyPresetWrites.Count == 0) return;
            if (_model != null && _bridge != null)
            {
                foreach (var pair in _storyPresetWrites)
                {
                    var write = pair.Value;
                    if (write == null) continue;
                    var parameter = _model.Parameters.FindById(pair.Key);
                    if (parameter == null) continue;
                    var current = parameter.Value;
                    if (Mathf.Abs(current - write.Last) > 0.0001f)
                    {
                        Debug.Log("CI_EXPR story preset release skip=" + pair.Key + " cur=" + current.ToString("F3")
                            + " last=" + write.Last.ToString("F3") + " base=" + write.Baseline.ToString("F3"));
                        continue;
                    }
                    var restore = write.Baseline;
                    if (float.IsNaN(restore) || float.IsInfinity(restore)) continue;
                    if (IsStoryEyeParam(pair.Key) && StoryBlinkDrivingEye())
                    {
                        AddStoryPresetCleanupHold(pair.Key, restore, write.Last);
                        Debug.Log("CI_EXPR story preset release skip=" + pair.Key + " blink cur=" + current.ToString("F3"));
                        continue;
                    }
                    if ((pair.Key == "ParamMouthOpenY" || pair.Key == "ParamMouthForm") && _storyPresetMouthBusy)
                    {
                        AddStoryPresetCleanupHold(pair.Key, restore, write.Last);
                        Debug.Log("CI_EXPR story preset release skip=" + pair.Key + " mouthbusy");
                        continue;
                    }
                    if (_bridge != null) _bridge.SetRaw(parameter, restore);
                    else parameter.Value = Mathf.Clamp(restore, parameter.MinimumValue, parameter.MaximumValue);
                    AddStoryPresetCleanupHold(pair.Key, restore, write.Last);
                    Debug.Log("CI_EXPR story preset release restore=" + pair.Key + " cur=" + current.ToString("F3")
                        + " base=" + restore.ToString("F3") + " last=" + write.Last.ToString("F3"));
                }
            }
            _storyPresetWrites.Clear();
        }

        /// <summary>剧情节点 preset:名字 的最终覆盖层：只写数值参数；眼睛乘以当前值，口型忙碌时跳过嘴部两个参数。</summary>
        private StoryPresetWrite TrackStoryPresetWrite(string id, CubismParameter parameter, float? baselineOverride = null)
        {
            StoryPresetWrite record;
            if (_storyPresetWrites.TryGetValue(id, out record) && record != null)
            {
                return record;
            }
            var baseline = baselineOverride.HasValue
                && !float.IsNaN(baselineOverride.Value) && !float.IsInfinity(baselineOverride.Value)
                ? baselineOverride.Value
                : parameter.Value;
            if (float.IsNaN(baseline) || float.IsInfinity(baseline))
            {
                baseline = parameter.DefaultValue;
            }
            record = new StoryPresetWrite { Baseline = baseline, Last = baseline };
            _storyPresetWrites[id] = record;
            Debug.Log("CI_EXPR story preset track id=" + id + " base=" + baseline.ToString("F3"));
            return record;
        }

        public void ApplyStoryPresetFrame(bool mouthBusy)
        {
            _storyPresetMouthBusy = mouthBusy;
            var tempEnded = false;
            if (!string.IsNullOrEmpty(_storyFlashPresetName) && ManualCleanupNow >= _storyFlashPresetUntil)
            {
                var expired = _storyFlashPresetName;
                _storyFlashPresetName = string.Empty;
                _storyFlashPresetUntil = 0f;
                tempEnded = true;
                Debug.Log("CI_EXPR story flash preset end name=[" + expired + "]");
            }
            if (_model == null || _bridge == null)
            {
                ReleaseStoryPresetWrites();
                ApplyStoryPresetCleanupHold(mouthBusy);
                return;
            }
            List<CustomPresetParam> nodeValues = null;
            if (!string.IsNullOrEmpty(_storyPresetName))
            {
                TryResolveStoryPresetParams(_storyPresetName, out nodeValues);
            }
            List<CustomPresetParam> flashValues = null;
            if (!string.IsNullOrEmpty(_storyFlashPresetName))
            {
                if (!TryResolveStoryPresetParams(_storyFlashPresetName, out flashValues))
                {
                    var missing = _storyFlashPresetName;
                    _storyFlashPresetName = string.Empty;
                    _storyFlashPresetUntil = 0f;
                    tempEnded = true;
                    Debug.Log("CI_EXPR story flash preset missing name=[" + missing + "]");
                }
            }
            if (tempEnded)
            {
                // 先释放本轮剧情预设写入并恢复基线，再重新套节点普通表情，避免把临时预设值记成 composite 基线。
                ReleaseStoryPresetWrites();
                if (_storyFlashReplaceStoryExpr && _flashUntil <= 0f)
                {
                    _storyFlashReplaceStoryExpr = false;
                    RefreshStoryComposite();
                }
            }
            var merged = new List<CustomPresetParam>();
            var mergedIndex = new Dictionary<string, int>(StringComparer.Ordinal);
            MergeStoryPresetParams(merged, mergedIndex, nodeValues);
            MergeStoryPresetParams(merged, mergedIndex, flashValues);
            if (merged.Count == 0)
            {
                ReleaseStoryPresetWrites();
                ApplyStoryPresetCleanupHold(mouthBusy);
                return;
            }
            var keep = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < merged.Count; i++)
            {
                if (merged[i] != null && !string.IsNullOrEmpty(merged[i].id)) keep.Add(merged[i].id);
            }
            var keptBaselines = new Dictionary<string, float>(StringComparer.Ordinal);
            if (_storyPresetCleanup.Count > 0 && _storyPresetCleanupUntil > 0f
                && ManualCleanupNow < _storyPresetCleanupUntil)
            {
                foreach (var pair in _storyPresetCleanup)
                {
                    if (!keep.Contains(pair.Key) || pair.Value == null) continue;
                    if (float.IsNaN(pair.Value.Baseline) || float.IsInfinity(pair.Value.Baseline)) continue;
                    keptBaselines[pair.Key] = pair.Value.Baseline;
                }
            }
            var stale = new List<string>();
            foreach (var pair in _storyPresetWrites)
            {
                if (!keep.Contains(pair.Key)) stale.Add(pair.Key);
            }
            for (var i = 0; i < stale.Count; i++)
            {
                var key = stale[i];
                StoryPresetWrite write;
                if (_storyPresetWrites.TryGetValue(key, out write) && write != null)
                {
                    var p = _model.Parameters.FindById(key);
                    if (p != null && Mathf.Abs(p.Value - write.Last) <= 0.0001f
                        && !float.IsNaN(write.Baseline) && !float.IsInfinity(write.Baseline))
                    {
                        if (IsStoryEyeParam(key) && StoryBlinkDrivingEye())
                        {
                            AddStoryPresetCleanupHold(key, write.Baseline, write.Last);
                        }
                        else
                        {
                            _bridge.SetRaw(p, write.Baseline);
                            AddStoryPresetCleanupHold(key, write.Baseline, write.Last);
                        }
                    }
                }
                _storyPresetWrites.Remove(key);
            }
            var writtenKeep = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < merged.Count; i++)
            {
                var item = merged[i];
                if (item == null || string.IsNullOrEmpty(item.id)) continue;
                var value = item.value;
                if (float.IsNaN(value) || float.IsInfinity(value)) continue;
                var parameter = _model.Parameters.FindById(item.id);
                if (parameter == null) continue;
                float keptBaseline;
                var hasKeptBaseline = keptBaselines.TryGetValue(item.id, out keptBaseline);
                var hadWrite = _storyPresetWrites.ContainsKey(item.id);
                float? baselineOverride = hasKeptBaseline && !hadWrite ? (float?)keptBaseline : null;
                if (item.id == "ParamMouthOpenY" || item.id == "ParamMouthForm")
                {
                    if (mouthBusy)
                    {
                        StoryPresetWrite tracked;
                        if (_storyPresetWrites.TryGetValue(item.id, out tracked) && tracked != null)
                        {
                            if (Mathf.Abs(parameter.Value - tracked.Last) <= 0.0001f
                                && !float.IsNaN(tracked.Baseline) && !float.IsInfinity(tracked.Baseline))
                            {
                                _bridge.SetRaw(parameter, tracked.Baseline);
                                AddStoryPresetCleanupHold(item.id, tracked.Baseline, tracked.Last);
                            }
                            _storyPresetWrites.Remove(item.id);
                        }
                        continue;
                    }
                    var mouthWrite = TrackStoryPresetWrite(item.id, parameter, baselineOverride);
                    var mouthValue = Mathf.Clamp(value, parameter.MinimumValue, parameter.MaximumValue);
                    _bridge.SetRaw(parameter, mouthValue);
                    mouthWrite.Last = mouthValue;
                    writtenKeep.Add(item.id);
                    continue;
                }
                var write = TrackStoryPresetWrite(item.id, parameter, baselineOverride);
                if (item.id == "ParamEyeLOpen" || item.id == "ParamEyeROpen")
                {
                    var defaultEye = parameter.DefaultValue;
                    var ratio = Mathf.Abs(defaultEye) > 0.0001f ? value / defaultEye : value;
                    var eyeBase = hasKeptBaseline && !hadWrite ? keptBaseline : parameter.Value;
                    var combined = eyeBase * ratio;
                    if (float.IsNaN(combined) || float.IsInfinity(combined)) continue;
                    var eyeValue = Mathf.Clamp(combined, parameter.MinimumValue, parameter.MaximumValue);
                    _bridge.SetRaw(parameter, eyeValue);
                    write.Last = eyeValue;
                    writtenKeep.Add(item.id);
                    continue;
                }
                var absolute = Mathf.Clamp(value, parameter.MinimumValue, parameter.MaximumValue);
                _bridge.SetRaw(parameter, absolute);
                write.Last = absolute;
                writtenKeep.Add(item.id);
            }
            if (_storyPresetCleanup.Count > 0)
            {
                var owned = new List<string>();
                foreach (var key in _storyPresetCleanup.Keys)
                {
                    if (writtenKeep.Contains(key)) owned.Add(key);
                }
                for (var i = 0; i < owned.Count; i++) _storyPresetCleanup.Remove(owned[i]);
                if (_storyPresetCleanup.Count == 0) _storyPresetCleanupUntil = 0f;
            }
            ApplyStoryPresetCleanupHold(mouthBusy);
        }

        private static void MergeStoryPresetParams(List<CustomPresetParam> merged, Dictionary<string, int> index,
            List<CustomPresetParam> source)
        {
            if (source == null) return;
            for (var i = 0; i < source.Count; i++)
            {
                var item = source[i];
                if (item == null || string.IsNullOrEmpty(item.id)) continue;
                var value = item.value;
                if (float.IsNaN(value) || float.IsInfinity(value)) continue;
                int existing;
                if (index.TryGetValue(item.id, out existing))
                {
                    merged[existing].value = value;
                }
                else
                {
                    index[item.id] = merged.Count;
                    merged.Add(new CustomPresetParam { id = item.id, value = value });
                }
            }
        }

        private void ClearStoryFlashPresetBeforeFlash()
        {
            if (string.IsNullOrEmpty(_storyFlashPresetName) && _storyFlashPresetUntil <= 0f) return;
            var name = _storyFlashPresetName;
            _storyFlashPresetName = string.Empty;
            _storyFlashPresetUntil = 0f;
            Debug.Log("CI_EXPR story flash preset clear name=[" + name + "]");
            // 先释放写入/恢复基线，再重套节点普通表情，避免把临时预设值记成 composite 基线。
            ReleaseStoryPresetWrites();
            if (_storyFlashReplaceStoryExpr && _flashUntil <= 0f)
            {
                _storyFlashReplaceStoryExpr = false;
                RefreshStoryComposite();
            }
            if (_model != null && _bridge != null)
            {
                ApplyStoryPresetFrame(_storyPresetMouthBusy);
            }
            else
            {
                ReleaseStoryPresetWrites();
            }
        }

        /// <summary>选项/结局闪表情：普通表情优先；否则 preset:名字/同名预设走临时预设参数层；未知名字静默跳过，不抛异常。</summary>
        public bool FlashStoryExpression(string raw, float seconds)
        {
            var wanted = (raw ?? string.Empty).Trim();
            if (wanted.Length == 0) return false;
            bool aliased;
            var resolved = ExpressionNames.Resolve(wanted, _names, out aliased);
            if (resolved != null)
            {
                ClearStoryFlashPresetBeforeFlash();
                if (IsWatermarkExpression(resolved))
                {
                    Debug.Log("CI_EXPR watermark ignored source=storyFlash name=[" + resolved + "]");
                    return false;
                }
                if (_manualNames.Contains(resolved))
                {
                    Debug.Log("CI_EXPR flash ignored manual name=[" + resolved + "]");
                    return false;
                }
                _storyFlashReplaceStoryExpr = true;
                RefreshStoryComposite();
                Flash(resolved, seconds);
                return true;
            }
            var explicitPreset = StoryPresetSupport.IsPresetRaw(wanted);
            var presetName = explicitPreset ? StoryPresetSupport.NameFromRaw(wanted) : wanted;
            if (explicitPreset)
            {
                if (IsWatermarkExpression(presetName) || AiLabelVocab.IsWatermarkLabel(presetName))
                {
                    ClearStoryFlashPresetBeforeFlash();
                    Debug.Log("CI_EXPR watermark ignored source=storyFlash name=[" + presetName + "]");
                    return false;
                }
            }
            else if (AiLabelVocab.IsWatermarkLabel(wanted))
            {
                ClearStoryFlashPresetBeforeFlash();
                Debug.Log("CI_EXPR watermark ignored source=storyFlash name=[" + wanted + "]");
                return false;
            }
            List<CustomPresetParam> values;
            if (!TryResolveStoryPresetParams(presetName, out values))
            {
                if (explicitPreset)
                {
                    Debug.Log("CI_EXPR story flash preset=" + presetName + " unknown explicit=true");
                }
                else
                {
                    Debug.Log("CI_STORY_EXPR unknown=" + wanted);
                }
                return false;
            }
            CancelFlash();
            _storyFlashPresetName = presetName;
            _storyFlashPresetUntil = ManualCleanupNow + Mathf.Max(0.2f, seconds);
            _storyFlashReplaceStoryExpr = true;
            RefreshStoryComposite();
            Debug.Log("CI_EXPR story flash preset=" + presetName + " dur=" + Mathf.Max(0.2f, seconds).ToString("F2")
                + (explicitPreset ? " explicit=true" : " fallback=true"));
            return true;
        }

        private void RefreshStoryComposite()
        {
            var released = new Dictionary<string, float>(_compositeBaseline);
            RestoreComposite();
            StopExpressionController();
            if (_manualNames.Count > 0 || !string.IsNullOrEmpty(_storyExprName))
            {
                ApplyManualComposite();
            }

            if (released.Count > 0)
            {
                var hold = new Dictionary<string, float>();
                foreach (var pair in released)
                {
                    if (!_activeExpressionIds.Contains(pair.Key)) hold[pair.Key] = pair.Value;
                }
                if (hold.Count > 0) HoldResetCleanup(hold);
            }
        }

        public void Flash(string name, float seconds)
        {
            ClearStoryFlashPresetBeforeFlash();
            var wanted = name ?? string.Empty;
            bool aliased;
            var resolved = ExpressionNames.Resolve(wanted, _names, out aliased);
            if (resolved != null && IsWatermarkExpression(resolved))
            {
                Debug.Log("CI_EXPR watermark ignored source=flash name=[" + resolved + "]");
                return;
            }
            if (resolved != null && _manualNames.Contains(resolved))
            {
                Debug.Log("CI_EXPR flash ignored manual name=[" + resolved + "]");
                return;
            }

            CancelRelease();
            var previousBaselines = new Dictionary<string, float>();
            for (var i = 0; i < _flashTargets.Count; i++)
            {
                var oldTarget = _flashTargets[i];
                if (oldTarget != null && i < _flashBaselines.Count)
                {
                    previousBaselines[oldTarget.Id] = _flashBaselines[i];
                }
            }

            if (_flashTargets.Count > 0)
            {
                RestoreFlashTargetsNow();
            }

            if (_flashUntil <= 0f)
            {
                _flashPrev = SelectedName;
            }

            if (resolved == null)
            {
                Debug.Log("CI_EXPR flash want=" + wanted + " use=none count=" + _names.Count);
                resolved = wanted;
            }
            else if (aliased)
            {
                Debug.Log("CI_EXPR alias want=" + wanted + " use=" + resolved + " count=" + _names.Count);
            }

            _flashName = resolved;
            _flashUntil = Time.unscaledTime + Mathf.Max(0.2f, seconds);
            BuildFlashTargets(_flashName, previousBaselines);
            Debug.Log("CI_EXPR flash name=[" + _flashName + "] targets=["
                + string.Join(",", FlashTargetIds) + "] dur=" + seconds.ToString("F2"));
            LogDiagnostics("flash:" + _flashName);
            // 闪表情由最后一步直接写参数，不让控制器再插一脚（否则动作会盖掉/残留下一次）
            if (_controller != null)
            {
                _controller.CurrentExpressionIndex = -1;
            }
            _pendingIndex = -1;
            CancelInvoke("EndFlash");
            Invoke("EndFlash", Mathf.Max(0.2f, seconds));
        }

        private void BuildFlashTargets(string name, Dictionary<string, float> previousBaselines)
        {
            _flashTargets.Clear();
            _flashTargetValues.Clear();
            _flashBaselines.Clear();
            if (_controller == null || _controller.ExpressionsList == null
                || _controller.ExpressionsList.CubismExpressionObjects == null || _model == null)
            {
                return;
            }

            var index = _names.IndexOf(name);
            if (index < 0)
            {
                return;
            }

            var data = _controller.ExpressionsList.CubismExpressionObjects[_indices[index]];
            if (data == null || data.Parameters == null)
            {
                return;
            }

            foreach (var target in data.Parameters)
            {
                foreach (var parameter in _model.Parameters)
                {
                    if (parameter.Id == target.Id)
                    {
                        _flashTargets.Add(parameter);
                        _flashTargetValues.Add(target.Value);
                        float baseline;
                        if (previousBaselines != null && previousBaselines.TryGetValue(parameter.Id, out baseline))
                        {
                            _flashBaselines.Add(baseline);
                            break;
                        }

                        if (_compositeBaseline.TryGetValue(parameter.Id, out baseline))
                        {
                            _flashBaselines.Add(baseline);
                            break;
                        }

                        if (_presetRunner == null)
                        {
                            _presetRunner = GetComponent<PetPresetRunner>();
                            if (_presetRunner == null)
                            {
                                _presetRunner = GetComponentInParent<PetPresetRunner>();
                            }
                        }

                        if (_presetRunner != null
                            && _presetRunner.TryGetPrePresetBaseValue(parameter.Id, out baseline))
                        {
                            _flashBaselines.Add(baseline);
                            break;
                        }

                        _flashBaselines.Add(parameter.DefaultValue);
                        break;
                    }
                }
            }
        }

        private void Update()
        {
            if (_autoUntil > 0f && ManualCleanupNow >= _autoUntil)
            {
                var autoName = _autoName;
                _autoUntil = 0f;
                _autoName = string.Empty;
                if (_manualNames.Count == 0 && SelectedName == autoName)
                {
                    // 只清自动层；正在进行的 flash 不能被自动表情到期顺手取消（P2-6）。
                    ClearAutoExpression(false);
                }
                else if (_manualNames.Count > 0)
                {
                    // 手动接手后自动计时只收尾，不能清手动（P1/P2-2）。
                    LogDiagnostics("auto.end.preserveManual:" + autoName);
                }

                Debug.Log("CI_EXPR auto end name=[" + autoName + "]");
                LogDiagnostics("auto.end:" + autoName);
            }

            if (_flashUntil > 0f && Time.unscaledTime >= _flashUntil)
            {
                EndFlash();
            }
        }

        private void EndFlash()
        {
            _flashUntil = 0f;
            if (_storyFlashReplaceStoryExpr)
            {
                _storyFlashReplaceStoryExpr = false;
                RefreshStoryComposite();
            }
            if (_controller != null)
            {
                _controller.CurrentExpressionIndex = -1;
            }
            _pendingIndex = -1;
            if (!_manualNames.Contains(_flashName) && SelectedName == _flashName)
            {
                SelectedName = string.Empty;
            }

            RestoreFlashTargetsNow();
            _cleanupUntil = Time.unscaledTime + 1.2f;

            Debug.Log("CI_EXPR flash end name=" + _flashName
                + " selected=" + SelectedName + " key3=" + FaceValue("key3").ToString("F2"));
            LogDiagnostics("flash.end:" + _flashName);
        }

        private float FaceValue(string id)
        {
            if (_model == null)
            {
                return -999f;
            }

            foreach (var parameter in _model.Parameters)
            {
                if (parameter.Id == id)
                {
                    return parameter.Value;
                }
            }

            return -999f;
        }

        /// <summary>
        /// 立即取消闪表情：目标参数马上回基线并清空状态，不重播上一个表情，也不留清理窗口。
        /// 关闭戳开关 / 改槽位 / 切模型时调用，避免旧戳表情残留挡住口型。
        /// </summary>
        public void CancelFlash()
        {
            var hadNormal = !(_flashUntil <= 0f && string.IsNullOrEmpty(_flashName));
            var hadTemp = !string.IsNullOrEmpty(_storyFlashPresetName) || _storyFlashPresetUntil > 0f;
            var hadReplace = _storyFlashReplaceStoryExpr;
            if (!hadNormal && !hadTemp && !hadReplace)
            {
                return;
            }

            if (hadNormal)
            {
                CancelInvoke("EndFlash");
                RestoreFlashTargetsNow();
                var cancelled = _flashName;
                _flashUntil = 0f;
                _flashName = string.Empty;
                // 不重播上一个表情（这次是用户主动取消）；但仍保留 1.2s 基线兜底窗口：
                // 外部模型的参数存档会在下一帧回滚，只写一次会被拉回残留值，必须连续写几帧。
                _flashPrev = string.Empty;
                _cleanupUntil = Time.unscaledTime + 1.2f;
                if (_controller != null)
                {
                    _controller.CurrentExpressionIndex = -1;
                }

                _pendingIndex = -1;
                if (!_manualNames.Contains(cancelled) && SelectedName == cancelled)
                {
                    SelectedName = string.Empty;
                }

                Debug.Log("CI_EXPR flash cancel name=" + cancelled);
                LogDiagnostics("flash.cancel:" + cancelled);
            }

            if (hadTemp)
            {
                var tempName = _storyFlashPresetName;
                _storyFlashPresetName = string.Empty;
                _storyFlashPresetUntil = 0f;
                Debug.Log("CI_EXPR story flash preset clear name=[" + tempName + "]");
                // 先释放写入/恢复基线（并保留产生的 1.2s cleanup hold），再重套节点普通表情。
                ReleaseStoryPresetWrites();
            }
            if (hadReplace)
            {
                _storyFlashReplaceStoryExpr = false;
                RefreshStoryComposite();
            }
            if (hadTemp)
            {
                if (_model != null && _bridge != null)
                {
                    ApplyStoryPresetFrame(_storyPresetMouthBusy);
                }
                else
                {
                    ReleaseStoryPresetWrites();
                }
            }
        }

        private void RestoreFlashTargetsNow()
        {
            if (_bridge == null)
            {
                return;
            }

            for (var i = 0; i < _flashTargets.Count; i++)
            {
                var target = _flashTargets[i];
                if (target == null)
                {
                    continue;
                }

                _bridge.SetRaw(target, i < _flashBaselines.Count
                    ? _flashBaselines[i]
                    : target.DefaultValue);
            }
        }

        private static bool IsFaceParameter(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return false;
            }

            if (id.StartsWith("key", StringComparison.OrdinalIgnoreCase))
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
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>rua 结束：笑容/脸红/眯眼在 duration 内淡出，不硬切。</summary>
        public void BeginRuaRelease(float duration)
        {
            if (_bridge == null)
            {
                return;
            }

            _releasing = true;
            _releaseStart = Time.unscaledTime;
            _releaseDuration = Mathf.Max(0.15f, duration);
            _releaseMouth = _smileMouth;
            _releaseEyes = _smileEyes;
            _releaseBrow = _smileBrow;
            _smileOn = true;
            Debug.Log("CI_RUA fade begin duration=" + _releaseDuration.ToString("F2"));
        }

        private void CancelRelease()
        {
            _releasing = false;
        }

        private void EndRelease()
        {
            var hadFlash = _flashUntil > 0f || _flashTargets.Count > 0;
            _releasing = false;
            _smileOn = false;
            if (hadFlash)
            {
                // rua 常在 4s 身体 flash 结束前收尾；不能直接丢弃目标，否则 key7 等 Add 参数留 1。
                CancelFlash();
            }
            else
            {
                CancelInvoke("EndFlash");
                _flashUntil = 0f;
                _cleanupUntil = 0f;
                _flashTargets.Clear();
                _flashTargetValues.Clear();
                _flashBaselines.Clear();
            }

            _pendingIndex = -1;
            if (_controller != null)
            {
                _controller.CurrentExpressionIndex = -1;
            }

            SetSmile(false);
            LogDiagnostics("rua.endRelease");
            Debug.Log("CI_RUA fade end");
        }

        private float DefaultValueOf(string id)
        {
            if (_model == null || string.IsNullOrEmpty(id))
            {
                return 0f;
            }

            var parameter = _model.Parameters.FindById(id);
            return parameter != null ? parameter.DefaultValue : 0f;
        }

        private void HoldResetCleanup(Dictionary<string, float> values)
        {
            if (values == null || values.Count == 0)
            {
                return;
            }

            _manualCleanup.Clear();
            foreach (var pair in values)
            {
                _manualCleanup.Add(new KeyValuePair<string, float>(pair.Key, pair.Value));
            }

            _manualCleanupUntil = ManualCleanupNow + 1.2f;
        }

        /// <summary>按来源清自动/羁绊表情层，保留手动表情；cancelFlash 仅睡眠/聊天进入时使用。</summary>
        public void ClearAutoExpression(bool cancelFlash)
        {
            if (cancelFlash)
            {
                CancelFlash();
            }

            var autoIds = new List<string>(_activeExpressionIds);
            _autoName = string.Empty;
            _autoUntil = 0f;
            if (_manualNames.Count > 0 || !string.IsNullOrEmpty(_storyExprName))
            {
                LogDiagnostics("auto.clear.preserveManualOrStory");
                if (_manualNames.Count == 0 && !string.IsNullOrEmpty(_storyExprName))
                {
                    StopExpressionController();
                    ApplyManualComposite();
                }
                return;
            }

            StopExpressionController();
            var hold = new Dictionary<string, float>();
            if (_bridge != null)
            {
                for (var i = 0; i < autoIds.Count; i++)
                {
                    _bridge.ResetToDefault(autoIds[i]);
                    hold[autoIds[i]] = DefaultValueOf(autoIds[i]);
                }
            }

            // 外部模型 CubismParameterStore 会在下一帧回滚只写一次的默认值；1.2s 内继续写默认，避免自动到期后 key7 回弹。
            HoldResetCleanup(hold);
            _activeExpressionIds.Clear();
            _pendingIndex = -1;
            if (_manualNames.Count == 0)
            {
                SelectedName = string.Empty;
            }

            Debug.Log("CI_EXPR auto clear cancelFlash=" + cancelFlash + " ids=" + autoIds.Count);
            LogDiagnostics("auto.clear");
        }

        public void ClearExpression()
        {
            CancelRelease();
            CancelFlash();
            ReleaseStoryPresetWrites();
            // RestoreComposite 会清空 _activeExpressionIds；先留副本，automatic Play/PlayFor 参数才能在停控制器后复位。
            var activeIds = new List<string>(_activeExpressionIds);
            var manualBaselines = new Dictionary<string, float>(_compositeBaseline);
            _manualCleanupUntil = 0f;
            _manualCleanup.Clear();
            RestoreComposite();
            _manualNames.Clear();
            _storyExprName = string.Empty;
            _storyExprRaw = string.Empty;
            _storyPresetName = string.Empty;
            _storyFlashPresetName = string.Empty;
            _storyFlashPresetUntil = 0f;
            _storyFlashReplaceStoryExpr = false;
            ClearStoryPresetCleanupHold();
            _autoName = string.Empty;
            _autoUntil = 0f;
            StopExpressionController();
            ClearSmile();
            var hold = new Dictionary<string, float>();
            if (_bridge != null)
            {
                for (var i = 0; i < activeIds.Count; i++)
                {
                    if (manualBaselines.ContainsKey(activeIds[i]))
                    {
                        // 手动参数已由 RestoreComposite 写回预设/基线；再写默认会盖掉预设底层值。
                        continue;
                    }

                    _bridge.ResetToDefault(activeIds[i]);
                }
            }

            foreach (var pair in activeIds)
            {
                hold[pair] = manualBaselines.ContainsKey(pair)
                    ? manualBaselines[pair]
                    : DefaultValueOf(pair);
            }

            foreach (var pair in manualBaselines)
            {
                hold[pair.Key] = pair.Value;
            }

            // 外部模型参数存档会回滚单次恢复；与手动/flash 一样保留 1.2s 兜底窗口。
            HoldResetCleanup(hold);
            _activeExpressionIds.Clear();
            _pendingIndex = -1;
            SelectedName = string.Empty;
            LogDiagnostics("clear");
        }

        private void StopExpressionController()
        {
            if (_controller == null)
            {
                return;
            }

            _controller.CurrentExpressionIndex = -1;
            var playing = PlayingExpressionsField != null
                ? PlayingExpressionsField.GetValue(_controller) as IList
                : null;
            if (playing != null)
            {
                playing.Clear();
            }

            // 控制器清空播放列表后仍保留 _lastExpressionIndex；同名表情再次 Play 时不会重新 StartExpression。
            if (LastExpressionIndexField != null)
            {
                LastExpressionIndexField.SetValue(_controller, -1);
            }

            _controller.enabled = false;
        }

        /// <summary>笑容：嘴/眼/眉三条滑杆，每帧写入，避免被动作/眨眼盖掉。</summary>
        public void SetSmile(bool on)
        {
            _smileOn = on;
            if (!on)
            {
                _releasing = false;
            }

            if (!on && _bridge != null)
            {
                // 不能 ResetToDefault：本模型 EyeSmile 默认值就是闭眼笑，会“关笑=闭眼”
                _bridge.TrySet("ParamMouthForm", 0f);
                _bridge.TrySet("MouthSmile_L", 0f);
                _bridge.TrySet("MouthSmile_R", 0f);
                _bridge.TrySet("EyeSmile", 0f);
                _bridge.TrySet("ParamBrowLY", 0f);
                _bridge.TrySet("ParamBrowRY", 0f);
                _bridge.TrySet("ParamBrowLAngle", 0f);
                _bridge.TrySet("ParamBrowRAngle", 0f);
                _bridge.TrySet("ParamEyeLOpen", 1f);
                _bridge.TrySet("ParamEyeROpen", 1f);
            }
        }

        public void ConfigureSmile(bool on, float mouth, float eyes, float brow)
        {
            _smileMouth = Mathf.Clamp(mouth, -1f, 1f);
            _smileEyes = Mathf.Clamp(eyes, -1f, 1f);
            _smileBrow = Mathf.Clamp(brow, -1f, 1f);
            SetSmile(on);
        }

        public void ClearSmile()
        {
            SetSmile(false);
        }

        public void ApplyExpressionFrame()
        {
            if (_bridge != null)
            {
                ApplyFlashTargets();
                ApplyManualComposite();
                ApplyManualCleanup();
            }
        }

        private void ApplyManualCleanup()
        {
            if (_manualCleanupUntil <= 0f) return;
            if (ManualCleanupNow >= _manualCleanupUntil)
            {
                _manualCleanupUntil = 0f;
                _manualCleanup.Clear();
                return;
            }
            if (_manualCleanup.Count == 0 || _bridge == null || _model == null) return;

            for (var i = 0; i < _manualCleanup.Count; i++)
            {
                var pair = _manualCleanup[i];
                if (string.IsNullOrEmpty(pair.Key)) continue;
                // 仍被手动表情/闪表情占用的参数不恢复，避免盖掉当前表情
                if (_activeExpressionIds.Contains(pair.Key)) continue;
                if (_flashTargets.Count > 0)
                {
                    var flashOwned = false;
                    for (var j = 0; j < _flashTargets.Count; j++)
                    {
                        if (_flashTargets[j] != null && _flashTargets[j].Id == pair.Key)
                        {
                            flashOwned = true;
                            break;
                        }
                    }
                    if (flashOwned) continue;
                }
                var parameter = _model.Parameters.FindById(pair.Key);
                if (parameter != null)
                {
                    _bridge.SetRaw(parameter, pair.Value);
                }
            }
        }

        public void ApplySmileFrame()
        {
            if (_bridge == null || !_smileOn)
            {
                return;
            }

            if (_releasing)
            {
                ApplyReleaseFrame();
                return;
            }

            WriteRatio(MouthParams, _smileMouth);

            var open = _smileMouth > 0.55f
                ? Mathf.Min(1f, (_smileMouth - 0.55f) / 0.45f) * 0.75f
                : 0f;
            WriteRatio(MouthOpenParams, open);
            WriteRatio(EyeParams, Mathf.Max(0f, _smileEyes));

            // 眼睛滑杆直接控制眼睑：负值睁大，0 正常（交给眨眼），正值眯/闭
            if (Mathf.Abs(_smileEyes) > 0.001f)
            {
                var eyeOpen = _smileEyes >= 0f
                    ? Mathf.Lerp(1f, 0.02f, _smileEyes)
                    : Mathf.Lerp(1f, 1.5f, -_smileEyes);
                if (_eyeBlink == null)
                {
                    _eyeBlink = GetComponent<CubismEyeBlinkController>();
                }

                // 真正的眨眼进行中时让位；闭眼目标本身已闭合，不需要让
                var blinkOpening = _eyeBlink != null ? _eyeBlink.EyeOpening : 1f;
                var blinkActive = blinkOpening < 0.999f && eyeOpen > 0.1f;
                if (!blinkActive)
                {
                    _bridge.TrySet("ParamEyeLOpen", eyeOpen);
                    _bridge.TrySet("ParamEyeROpen", eyeOpen);
                }
            }

            WriteRatio(BrowParams, _smileBrow);
        }

        private void ApplyReleaseFrame()
        {
            var t = (Time.unscaledTime - _releaseStart) / _releaseDuration;
            if (t >= 1f)
            {
                EndRelease();
                return;
            }

            var fade = 1f - Mathf.Clamp01(t);
            WriteRatio(MouthParams, _releaseMouth * fade);

            var open = _releaseMouth > 0.55f
                ? Mathf.Min(1f, (_releaseMouth - 0.55f) / 0.45f) * 0.75f
                : 0f;
            WriteRatio(MouthOpenParams, open * fade);
            WriteRatio(EyeParams, Mathf.Max(0f, _releaseEyes) * fade);

            if (Mathf.Abs(_releaseEyes) > 0.001f)
            {
                var target = _releaseEyes >= 0f
                    ? Mathf.Lerp(1f, 0.02f, _releaseEyes)
                    : Mathf.Lerp(1f, 1.5f, -_releaseEyes);
                var eyeOpen = Mathf.Lerp(1f, target, fade);
                if (_eyeBlink == null)
                {
                    _eyeBlink = GetComponent<CubismEyeBlinkController>();
                }

                var blinkOpening = _eyeBlink != null ? _eyeBlink.EyeOpening : 1f;
                if (blinkOpening >= 0.999f)
                {
                    _bridge.TrySet("ParamEyeLOpen", eyeOpen);
                    _bridge.TrySet("ParamEyeROpen", eyeOpen);
                }
            }

            WriteRatio(BrowParams, _releaseBrow * fade);
        }

        private void ApplyFlashTargets()
        {
            if (_flashTargets.Count == 0)
            {
                return;
            }

            if (_flashUntil > 0f)
            {
                var fade = 1f;
                if (_releasing)
                {
                    fade = 1f - Mathf.Clamp01(
                        (Time.unscaledTime - _releaseStart) / _releaseDuration);
                }

                for (var i = 0; i < _flashTargets.Count; i++)
                {
                    var baseline = i < _flashBaselines.Count
                        ? _flashBaselines[i]
                        : _flashTargets[i].DefaultValue;
                    _bridge.SetRaw(_flashTargets[i], baseline + _flashTargetValues[i] * fade);
                }

                return;
            }

            if (_cleanupUntil > 0f)
            {
                if (Time.unscaledTime < _cleanupUntil)
                {
                    for (var i = 0; i < _flashTargets.Count; i++)
                    {
                        _bridge.SetRaw(_flashTargets[i], i < _flashBaselines.Count
                            ? _flashBaselines[i]
                            : _flashTargets[i].DefaultValue);
                    }
                }
                else
                {
                    _cleanupUntil = 0f;
                    _flashTargets.Clear();
                    _flashTargetValues.Clear();
                    _flashBaselines.Clear();
                    RestoreAfterFlashCleanup();
                }
            }
        }

        private void RestoreAfterFlashCleanup()
        {
            if (_manualNames.Count > 0)
            {
                return;
            }

            // 剧情层（节点保持/选项结局临时预设）仍在时不要被 flash 清理清掉。
            if (!string.IsNullOrEmpty(_storyExprName) || !string.IsNullOrEmpty(_storyPresetName)
                || !string.IsNullOrEmpty(_storyFlashPresetName))
            {
                return;
            }

            // 手动表情由 _manualNames 经 ApplyManualComposite 逐帧恢复，不能从
            // settings.manualExpressions 回放：切模型后运行时已清空，旧持久化名是
            // 上一个模型的残留（例如体型2），回放会把它当成自动表情写回。
            var settings = SettingsStore.Current;
            if (settings != null && !settings.autoMode)
            {
                ClearExpression();
            }
            else if (!string.IsNullOrEmpty(_flashPrev) && _flashPrev != _flashName)
            {
                Play(_flashPrev);
            }
        }

        private void WriteRatio(string[] ids, float ratio)
        {
            foreach (var id in ids)
            {
                var parameter = _bridge.Find(id);
                if (parameter == null)
                {
                    continue;
                }

                var target = ratio >= 0f
                    ? Mathf.Lerp(parameter.DefaultValue, parameter.MaximumValue, ratio)
                    : Mathf.Lerp(parameter.DefaultValue, parameter.MinimumValue, -ratio);

                _bridge.TrySet(id, target);
            }
        }

        private void ResetRatio(string[] ids)
        {
            foreach (var id in ids)
            {
                _bridge.ResetToDefault(id);
            }
        }

        private void LateUpdate()
        {
            if (_flashUntil > 0f && Time.unscaledTime >= _flashUntil)
            {
                _flashUntil = 0f;
                if (!_manualNames.Contains(_flashName) && SelectedName == _flashName)
                {
                    ClearExpression();
                }
            }

            if (_controller == null || _pendingIndex < 0)
            {
                return;
            }

            _controller.CurrentExpressionIndex = _pendingIndex;
            Debug.Log("CI_EXPR apply index=" + _pendingIndex);
            _pendingIndex = -1;
        }

        private void OnDestroy()
        {
            _storyFlashPresetName = string.Empty;
            _storyFlashPresetUntil = 0f;
            _storyFlashReplaceStoryExpr = false;
            _storyPresetCleanup.Clear();
            _storyPresetCleanupUntil = 0f;
            _storyPresetWrites.Clear();
        }
    }
}
