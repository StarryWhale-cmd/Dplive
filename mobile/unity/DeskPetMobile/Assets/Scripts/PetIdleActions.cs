using System.Collections.Generic;
using UnityEngine;

namespace DeskPet
{
    /// <summary>
    /// 待机动作：最小随机池，按桌面版 scheduleIdleAction 的思路每隔一段随机做个小动作，
    /// 保持一会儿再回原位（桌面 startPoseTween holdMs 2600）。
    /// 对照：reference/desktop-renderer/app.js:4840-4879 scheduleIdleAction()
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("DeskPet/Pet Idle Actions")]
    public sealed class PetIdleActions : MonoBehaviour
    {
        private const float ActionEnterSeconds = 0.45f;
        private const float ActionHoldSeconds = 0.10f;
        private const float ActionExitSeconds = 0.12f;
        private const float IdlePresetChance = 0.45f;
        private const float IdlePresetCooldownSeconds = 4f;

        private struct IdleAction
        {
            public readonly string Name;
            public readonly string ParameterId;
            public readonly float Ratio;

            public IdleAction(string name, string parameterId, float ratio)
            {
                Name = name;
                ParameterId = parameterId;
                Ratio = ratio;
            }
        }

        // 写物理输入（AngleZ/AngleY/PositionX），不是输出 ParamAngleZ ——
        // 写输出会被物理当帧覆盖，动作看起来没生效；写输入才会连带头发/尾巴的次级摆动。
        private static readonly IdleAction[] Pool =
        {
            new IdleAction("歪头左", "AngleZ", 0.20f),
            new IdleAction("歪头右", "AngleZ", -0.20f),
            new IdleAction("抬头", "AngleY", 0.18f),
            new IdleAction("低头", "AngleY", -0.18f),
            new IdleAction("侧身", "PositionX", 0.16f)
        };

        [SerializeField]
        private ParamBridge _bridge;
        private ModelHost _host;
        private PetIdleMotion _motion;
        private PetExpressions _expressions;
        private PetPresetRunner _presetRunner;
        private string _idleExpression = string.Empty;
        private float _idleExpressionEndAt;
        private bool _idleSmileActive;
        private float _idleSmileEndAt;
        private bool _smilePrevOn;
        private float _smilePrevMouth;
        private float _smilePrevEyes;
        private float _smilePrevBrow;
        private float _idleSmileMouth;
        private float _idleSmileEyes;
        private float _idleSmileBrow;

        [Tooltip("第一次触发的等待秒数（桌面 20~60s；验收要求 10s 内能看到一次）")]
        [SerializeField]
        private float _firstDelay = 6f;

        [SerializeField]
        private float _minInterval = 20f;

        [SerializeField]
        private float _maxInterval = 60f;

        [Tooltip("动作保持多久（桌面 holdMs 2600）")]
        [SerializeField]
        private float _holdSeconds = 2.6f;

        private float _nextAt;
        private float _startedAt;
        private float _endAt;
        private IdleAction _current;
        private float _baseValue;
        private float _targetValue;
        private bool _playing;
        private bool _restored = true;
#if UNITY_EDITOR
        private System.Func<float> _testClock;
        private System.Func<float> _testIdlePresetRoll;
#endif

        private float Now
        {
            get
            {
#if UNITY_EDITOR
                if (_testClock != null) return _testClock();
#endif
                return Time.unscaledTime;
            }
        }

#if UNITY_EDITOR
        public void SetClockForTest(System.Func<float> clock)
        {
            _testClock = clock;
        }

        public void ClearClockForTest()
        {
            _testClock = null;
        }

        public void SetIdlePresetRollForTest(System.Func<float> roll)
        {
            _testIdlePresetRoll = roll;
        }

        public void ClearIdlePresetRollForTest()
        {
            _testIdlePresetRoll = null;
        }
#endif

        public int PlayCount { get; private set; }

        public string LastAction { get; private set; } = string.Empty;

        private void Awake()
        {
            if (_bridge == null)
            {
                _bridge = GetComponent<ParamBridge>();
            }

            if (_bridge == null)
            {
                _bridge = GetComponentInChildren<ParamBridge>(true);
            }

            _host = GetComponent<ModelHost>();
            _motion = GetComponent<PetIdleMotion>();
            _expressions = GetComponent<PetExpressions>();
        }

        private void Start()
        {
            _nextAt = Now + _firstDelay;
        }

        /// <summary>验收用：把下一次自动反应提前到当前帧，避免随机间隔造成假红。</summary>
        public void RequestNextActionForTest()
        {
            _nextAt = Now;
        }

        private void Update()
        {
            if (_bridge == null || _bridge.Model == null || !_bridge.IsReady)
            {
                return;
            }

            if (_presetRunner == null)
            {
                _presetRunner = GetComponent<PetPresetRunner>();
            }

            if (PetModeGuard.IsActive)
            {
                StopForModeDisabled("guard");
                return;
            }

            var settings = SettingsStore.Current;
            if (settings != null && (!settings.autoMode || !settings.idleActionsEnabled))
            {
                StopForModeDisabled("idleDisabled");
                return;
            }

            if (_presetRunner != null && (_presetRunner.IsActive || _presetRunner.IsPreviewSessionActive))
            {
                StopCurrent();
                return;
            }

            if (PetSleep.Instance != null && (!PetSleep.Instance.IsAwake || PetSleep.Instance.IsWaking))
            {
                StopCurrent();
                return;
            }

            if (_motion != null && (_motion.IsManualAction || _motion.IsAutoIdleAction))
            {
                StopCurrent();
                return;
            }

            var now = Now;

            if (_idleExpressionEndAt > 0f && now >= _idleExpressionEndAt)
            {
                _idleExpressionEndAt = 0f;
                if (_expressions != null && _expressions.SelectedName == _idleExpression)
                {
                    _expressions.ClearAutoExpression(false);
                }

                if (_expressions != null)
                {
                    _expressions.LogDiagnostics("idle.expire:" + _idleExpression);
                }

                _idleExpression = string.Empty;
            }

            if (_idleSmileActive && now >= _idleSmileEndAt)
            {
                RestoreIdleSmile();
            }

            if (_playing)
            {
                if (now >= _endAt)
                {
                    RestoreCurrent();
                }

                return;
            }

            if (now < _nextAt)
            {
                return;
            }

            Trigger();
        }

        private void StopForModeDisabled(string reason)
        {
            if (_presetRunner != null && _presetRunner.IsIdleApplied
                && (_presetRunner.IsActive || _presetRunner.IsEnding))
            {
                _presetRunner.EndImmediate(reason);
            }

            StopCurrent();
            if (_idleExpressionEndAt > 0f)
            {
                _idleExpressionEndAt = 0f;
                if (_expressions != null && _expressions.SelectedName == _idleExpression)
                {
                    _expressions.ClearAutoExpression(false);
                }

                if (_expressions != null)
                {
                    _expressions.LogDiagnostics("idle.disabled:" + reason + ":" + _idleExpression);
                }

                _idleExpression = string.Empty;
            }
        }

        private void Trigger()
        {
            if (_bridge == null || !_bridge.IsReady)
            {
                _nextAt = Now + 2f;
                return;
            }

            var now = Now;

            // 待机预设池：与动作/表情/笑容/raw 池互斥，只触发一个。桌面 idlePosePool 45% 权重。
            if (TryStartIdlePreset(now))
            {
                return;
            }

            var settings = SettingsStore.Current;

            // 动作池：只从当前皮套真实存在的动作里挑；播放失败不记假 PlayCount
            if (settings != null && _motion != null && settings.idleMotions != null
                && settings.idleMotions.Count > 0 && Random.value < 0.55f)
            {
                var valid = new List<string>();
                for (var i = 0; i < settings.idleMotions.Count; i++)
                {
                    var candidate = settings.idleMotions[i];
                    if (_motion.HasAction(candidate)) valid.Add(candidate);
                }
                if (valid.Count > 0)
                {
                    var name = valid[Random.Range(0, valid.Count)];
                    if (_motion.PlayAutoAction(name, _holdSeconds))
                    {
                        _nextAt = now + _holdSeconds + 4f;
                        PlayCount++;
                        LastAction = name;
                        Debug.Log("CI_IDLE pool motion=" + name + " count=" + PlayCount);
                        return;
                    }
                }
            }

            // 表情池：没有手动表情时随机做一个，保持 3 秒；聊天中过滤「加载*」
            if (settings != null && _expressions != null && settings.idleExpressions != null
                && settings.idleExpressions.Count > 0 && !_expressions.HasActiveExpression)
            {
                var candidates = new List<string>();
                for (var i = 0; i < settings.idleExpressions.Count; i++)
                {
                    var candidate = settings.idleExpressions[i];
                    if (IsIdleExpressionAllowed(candidate, ChatSessionState.Active))
                    {
                        candidates.Add(candidate);
                    }
                }

                if (candidates.Count > 0)
                {
                    var name = candidates[Random.Range(0, candidates.Count)];
                    if (_expressions.Play(name))
                    {
                        _idleExpression = name;
                        _idleExpressionEndAt = now + 3f;
                        _nextAt = _idleExpressionEndAt + Random.Range(6f, 12f);
                        PlayCount++;
                        LastAction = name;
                        Debug.Log("CI_IDLE pool expression=" + name + " count=" + PlayCount);
                        _expressions.LogDiagnostics("idle.play:" + name);
                        return;
                    }
                }
            }

            // 桌面 idleSmilePool：35% 随机露一个预设笑容，3.2s 后收回
            if (settings != null && !settings.idleSmileUserDisabled
                && settings.idleSmiles != null && settings.idleSmiles.Count > 0
                && !_expressions.HasActiveExpression && Random.value < 0.35f)
            {
                var smile = settings.idleSmiles[Random.Range(0, settings.idleSmiles.Count)];
                if (PlayIdleSmile(smile))
                {
                    return;
                }
            }

            StartPoolAction(Pool[Random.Range(0, Pool.Length)], now);
        }

        private bool TryStartIdlePreset(float now)
        {
            if (SettingsPanel.Blocking)
            {
                return false;
            }

            if (_presetRunner == null || _presetRunner.IsPreviewSessionActive)
            {
                return false;
            }

            var sleep = PetSleep.Instance;
            if (sleep != null && (!sleep.IsAwake || sleep.IsWaking))
            {
                return false;
            }

            if (_motion != null && (_motion.IsManualAction || _motion.IsAutoIdleAction))
            {
                return false;
            }

            if (_expressions != null && _expressions.HasActiveExpression)
            {
                return false;
            }

            var roll = RollIdlePreset();
            if (roll >= IdlePresetChance)
            {
                return false;
            }

            var settings = SettingsStore.Current;
            if (settings == null || settings.customPresets == null || settings.customPresets.Count == 0)
            {
                return false;
            }

            if (_host == null)
            {
                _host = GetComponent<ModelHost>();
            }

            var modelId = _host != null ? (_host.CurrentId ?? string.Empty) : string.Empty;
            var exprNames = new List<string>();
            if (_expressions != null)
            {
                for (var i = 0; i < _expressions.Count; i++)
                {
                    var name = _expressions.NameAt(i);
                    if (!string.IsNullOrEmpty(name)) exprNames.Add(name);
                }
            }

            var motionNames = new List<string>();
            if (_motion != null)
            {
                for (var i = 1; i < _motion.ActionCount; i++)
                {
                    var name = _motion.ActionNameAt(i);
                    if (!string.IsNullOrEmpty(name) && name != "IDLE") motionNames.Add(name);
                }
            }

            var paramIds = new List<string>();
            if (_bridge != null)
            {
                for (var i = 0; i < CustomPresetCatalog.AllowedParamIds.Length; i++)
                {
                    var id = CustomPresetCatalog.AllowedParamIds[i];
                    if (_bridge.Find(id) != null) paramIds.Add(id);
                }
            }

            var candidates = CustomPresetCatalog.GetIdleCandidates(settings.customPresets,
                modelId, exprNames, motionNames, paramIds);
            if (candidates.Count == 0)
            {
                return false;
            }

            var preset = candidates[Random.Range(0, candidates.Count)];
            var duration = preset.duration > 0f ? preset.duration : CustomPresetCatalog.IdleManualDuration;
            if (!_presetRunner.ApplyForIdle(preset))
            {
                return false;
            }

            _nextAt = now + duration + IdlePresetCooldownSeconds;
            PlayCount++;
            LastAction = "预设:" + (preset.name ?? string.Empty);
            Debug.Log("CI_IDLE pool preset=" + preset.name + " id=" + preset.id
                + " duration=" + duration.ToString("F2") + " count=" + PlayCount);
            return true;
        }

        /// <summary>聊天中待机池过滤「加载*」表情，关闭聊天后恢复原池。</summary>
        public static bool IsIdleExpressionAllowed(string name, bool chatActive)
        {
            if (string.IsNullOrEmpty(name))
            {
                return false;
            }

            return !(chatActive && name.StartsWith("加载", System.StringComparison.Ordinal));
        }

        private float RollIdlePreset()
        {
#if UNITY_EDITOR
            if (_testIdlePresetRoll != null) return _testIdlePresetRoll();
#endif
            return Random.value;
        }

        /// <summary>验收用：按名字触发一个最小随机池动作，避免随机分支影响缓动断言。</summary>
        public bool TriggerPoolActionForTest(string name)
        {
            for (var i = 0; i < Pool.Length; i++)
            {
                if (Pool[i].Name == name)
                {
                    StartPoolAction(Pool[i], Now);
                    return true;
                }
            }

            return false;
        }

        private void StartPoolAction(IdleAction action, float now)
        {
            var parameter = _bridge.Find(action.ParameterId);
            if (parameter == null)
            {
                _nextAt = now + 2f;
                return;
            }

            var range = parameter.MaximumValue - parameter.MinimumValue;
            if (range <= 0.0001f)
            {
                _nextAt = now + 2f;
                return;
            }

            _current = action;
            _baseValue = parameter.Value;
            _targetValue = parameter.DefaultValue + (action.Ratio * range);
            _startedAt = now;
            _playing = true;
            _restored = false;
            _endAt = now + ActionEnterSeconds + ActionHoldSeconds + ActionExitSeconds;
            _nextAt = _endAt + Random.Range(_minInterval, _maxInterval);

            PlayCount++;
            LastAction = action.Name;
            Debug.Log("CI_IDLE action=" + action.Name + " param=" + action.ParameterId
                + " count=" + PlayCount + " t=" + now.ToString("F2")
                + " in=450 hold=100 out=120 ease=inout");
        }

        public void ApplyFrame()
        {
            if (_bridge == null || !_playing || _restored)
            {
                return;
            }

            var elapsed = Now - _startedAt;
            float value;
            if (elapsed < ActionEnterSeconds)
            {
                value = Mathf.Lerp(_baseValue, _targetValue,
                    Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / ActionEnterSeconds)));
            }
            else if (elapsed < ActionEnterSeconds + ActionHoldSeconds)
            {
                value = _targetValue;
            }
            else if (elapsed < ActionEnterSeconds + ActionHoldSeconds + ActionExitSeconds)
            {
                value = Mathf.Lerp(_targetValue, _baseValue,
                    Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(
                        (elapsed - ActionEnterSeconds - ActionHoldSeconds) / ActionExitSeconds)));
            }
            else
            {
                value = _baseValue;
            }

            _bridge.TrySet(_current.ParameterId, value);
        }

        /// <summary>验收用：从已配置的待机笑容池触发一次，验证池读取与计数。</summary>
        public bool TriggerSmileFromPoolForTest()
        {
            var pool = SettingsStore.Current != null ? SettingsStore.Current.idleSmiles : null;
            if (pool == null || pool.Count == 0)
            {
                return false;
            }

            return PlayIdleSmile(pool[0]);
        }

        private bool PlayIdleSmile(string name)
        {
            float mouth, eyes, brow;
            if (_expressions == null || !SmilePresets.TryGet(name, out mouth, out eyes, out brow))
            {
                return false;
            }

            var settings = SettingsStore.Current;
            if (settings == null || settings.idleSmileUserDisabled)
            {
                return false;
            }

            _smilePrevOn = settings.smileEnabled;
            _smilePrevMouth = settings.smileMouth;
            _smilePrevEyes = settings.smileEyes;
            _smilePrevBrow = settings.smileBrow;
            _idleSmileMouth = mouth;
            _idleSmileEyes = eyes;
            _idleSmileBrow = brow;
            settings.smileEnabled = true;
            settings.smileMouth = mouth;
            settings.smileEyes = eyes;
            settings.smileBrow = brow;
            SettingsStore.Save();
            _expressions.ConfigureSmile(true, mouth, eyes, brow);
            _idleSmileActive = true;
            _idleSmileEndAt = Now + 3.2f;
            _nextAt = _idleSmileEndAt + Random.Range(6f, 12f);
            PlayCount++;
            LastAction = "笑容:" + name;
            Debug.Log("CI_IDLE pool smile=" + name + " count=" + PlayCount);
            return true;
        }

        /// <summary>用户关闭笑容/改滑杆/选预设时取消待机笑容，避免 3.2s 后恢复旧值。</summary>
        public void CancelIdleSmile()
        {
            if (!_idleSmileActive)
            {
                return;
            }

            _idleSmileActive = false;
            Debug.Log("CI_IDLE smile cancel reason=userEdit");
        }

        private void RestoreIdleSmile()
        {
            if (!_idleSmileActive)
            {
                return;
            }

            _idleSmileActive = false;
            var settings = SettingsStore.Current;
            // 只有开关仍开、表情仍在笑且嘴/眼/眉都没被用户改过，才恢复待机前值。
            var untouched = settings != null
                && settings.smileEnabled
                && !settings.idleSmileUserDisabled
                && _expressions != null && _expressions.SmileOn
                && Mathf.Abs(settings.smileMouth - _idleSmileMouth) < 0.001f
                && Mathf.Abs(settings.smileEyes - _idleSmileEyes) < 0.001f
                && Mathf.Abs(settings.smileBrow - _idleSmileBrow) < 0.001f;
            if (!untouched)
            {
                Debug.Log("CI_IDLE smile restore skip reason=userEdited");
                return;
            }

            settings.smileEnabled = _smilePrevOn;
            settings.smileMouth = _smilePrevMouth;
            settings.smileEyes = _smilePrevEyes;
            settings.smileBrow = _smilePrevBrow;
            SettingsStore.Save();
            if (_expressions != null)
            {
                _expressions.ConfigureSmile(_smilePrevOn, _smilePrevMouth, _smilePrevEyes, _smilePrevBrow);
            }
        }

        private void RestoreCurrent()
        {
            if (_bridge != null && _playing && !_restored)
            {
                _bridge.TrySet(_current.ParameterId, _baseValue);
            }

            _playing = false;
            _restored = true;
        }

        private void StopCurrent()
        {
            if (_idleSmileActive)
            {
                RestoreIdleSmile();
            }

            if (_playing)
            {
                RestoreCurrent();
            }

            _playing = false;
        }
    }
}
