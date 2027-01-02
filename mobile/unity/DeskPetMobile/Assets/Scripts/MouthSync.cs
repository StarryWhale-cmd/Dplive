using System.Text;
using Live2D.Cubism.Core;
using Live2D.Cubism.Framework;
using UnityEngine;

namespace DeskPet
{
    /// <summary>
    /// 口型同步：每帧写 ParamMouthOpenY。
    ///
    /// 规则照抄桌面版（reference/desktop-renderer/app.js）：
    ///   - 频率 mouthRate = 4.5 次/秒（可调 0.5~10）；
    ///   - 开合曲线 v = min(1, 0.16 + 0.48 * |sin(phase)| + rand * 0.1)；
    ///   - isSilentText()：纯标点 / 省略号 / Zzz… 不出声也不动嘴；
    ///   - 剧情台词只对「」里的内容开口，旁白不动嘴（交接说明 §6 第 3 条）。
    ///
    /// 时机（交接说明 §6 第 1 条）：实现 ICubismUpdatable，由 CubismUpdateController 在
    /// CubismMouthController(500) 这个位置驱动 —— 在参数存档(150)之后、物理(800)与渲染(10000)之前，
    /// 也就是写完这一帧就被模型求值，不会被回读/恢复冲掉。没有更新控制器时退回 LateUpdate。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("DeskPet/Mouth Sync")]
    public sealed class MouthSync : MonoBehaviour
    {
        public const string MouthParameterId = "ParamMouthOpenY";

        private bool _hasFinalApply;

        [Header("开合曲线（对齐桌面版）")]
        [Tooltip("每秒张合次数（桌面版 4.5）；同时决定说话时长")]
        [SerializeField, Range(1.5f, 8f)]
        private float _rate = 4.5f;

        [Tooltip("基础张开量（桌面版 0.16）")]
        [SerializeField, Range(0f, 1f)]
        private float _baseOpen = 0.16f;

        [Tooltip("正弦摆幅（桌面版 0.48）")]
        [SerializeField, Range(0f, 1f)]
        private float _swing = 0.48f;

        [Tooltip("随机抖动上限（桌面版 0.1）")]
        [SerializeField, Range(0f, 0.3f)]
        private float _jitter = 0.1f;

        [SerializeField]
        private bool _jitterEnabled = true;

        private ParamBridge _bridge;
        private float _phase;
        private float _talkingUntil;
#if UNITY_EDITOR
        private bool _testTalkForced;
        private float _testTalkOpen;
#endif

        /// <summary>模型有没有 ParamMouthOpenY；没有就只警告不动嘴。</summary>
        public bool Supported { get; private set; }

        /// <summary>最近一帧口型写入的开口量；静音为 0，供预设做“静音值 + 说话口型”叠加。</summary>
        public float CurrentOpen { get; private set; }

        /// <summary>第二模型用：表情占用 ParamMouthOpenY 且当前静音时跳过写 0，避免覆盖表情张嘴目标。</summary>
        public bool PreserveSilentMouth { get; set; }

        /// <summary>只由 _talkingUntil 判定，时间到了自动结束（旧实现 _talking 置 true 后永不清零）。</summary>
        public bool IsTalking
        {
            get
            {
#if UNITY_EDITOR
                if (_testTalkForced) return true;
#endif
                return Time.unscaledTime < _talkingUntil;
            }
        }

        public float Rate
        {
            get { return _rate; }
            set { _rate = SpeechTiming.ClampRate(value); }
        }

        /// <summary>最近一次有效说话时长（秒）；静音/停止为 0，供气泡与验收对齐。</summary>
        public float LastSpokenSeconds { get; private set; }

        private void Awake()
        {
            _bridge = GetComponent<ParamBridge>();
            if (_bridge == null)
            {
                _bridge = GetComponentInParent<ParamBridge>();
            }
        }

        private void Start()
        {
            // 桌面版设置里的「说话口型」次数/秒（ui-store.js mouthRate，范围 1.5~8）
            var settings = SettingsStore.Current;
            if (settings != null)
            {
                _rate = SpeechTiming.ClampRate(settings.mouthRate);
            }

            _hasFinalApply = GetComponentInParent<PetFinalApply>() != null;
            Supported = _bridge != null && _bridge.Supports(MouthParameterId);
            if (!Supported)
            {
                Debug.LogWarning("[MouthSync] 模型没有 " + MouthParameterId + "，口型不会动");
            }

        }

        /// <summary>M3 ModelHost 重绑：跟随新 ParamBridge。</summary>
        public void BindModel(CubismModel model)
        {
            _bridge = GetComponent<ParamBridge>();
            if (_bridge == null) _bridge = GetComponentInParent<ParamBridge>();
            Supported = _bridge != null && _bridge.Supports(MouthParameterId);
            _hasFinalApply = GetComponentInParent<PetFinalApply>() != null;
            var settings = SettingsStore.Current;
            if (settings != null)
            {
                _rate = SpeechTiming.ClampRate(settings.mouthRate);
            }
        }

        /// <summary>通用说话（气泡 / 互动台词）。返回实际张嘴时长，静音文本返回 0。</summary>
        public float Speak(string text, float seconds)
        {
            if (seconds <= 0f || IsSilentText(text))
            {
                Stop();
                return 0f;
            }

            _talkingUntil = Time.unscaledTime + seconds;
            LastSpokenSeconds = seconds;
            Debug.Log("CI_SPEECH mouth seconds=" + seconds.ToString("F2")
                + " chars=" + SpeechTiming.VisibleCharCount(text)
                + " rate=" + _rate.ToString("F1"));
            return seconds;
        }

        /// <summary>
        /// 剧情台词：只对「」里的内容开口，旁白静音；张嘴时长按字数估算。
        /// 返回张嘴时长（0 = 这句不动嘴）。
        /// </summary>
        public float SpeakStory(string text)
        {
            string quoted;
            if (!TryGetQuotedText(text, out quoted) || IsSilentText(quoted))
            {
                Stop();
                return 0f;
            }

            var settings = SettingsStore.Current;
            var seconds = SpeechTiming.StorySecondsForText(quoted, _rate,
                settings != null && settings.talkFixedOn,
                settings != null ? settings.talkFixedSec : SpeechTiming.TalkFixedDefaultSec);
            return Speak(quoted, seconds);
        }

        public void Stop()
        {
            _talkingUntil = 0f;
            _phase = 0f;
            CurrentOpen = 0f;
            LastSpokenSeconds = 0f;
        }

#if UNITY_EDITOR
        public void ForceTalkForTest(float open)
        {
            _testTalkForced = true;
            _testTalkOpen = Mathf.Clamp01(open);
            CurrentOpen = _testTalkOpen;
        }

        public void ClearTalkForTest()
        {
            _testTalkForced = false;
            _testTalkOpen = 0f;
            Stop();
        }
#endif

        /// <summary>由 PetFinalApply 固定顺序调用（唯一写入层）。</summary>
        public void ApplyFrame()
        {
            ApplyMouth();
                }

        /// <summary>检查场景没有 PetFinalApply 时兜底；正式场景仍只由最终层写。</summary>
        private void LateUpdate()
        {
            if (!_hasFinalApply)
            {
                ApplyMouth();
            }
        }

        private void ApplyMouth()
        {
            if (_bridge == null || !_bridge.IsReady)
            {
                return;
            }

            var open = 0f;
            if (IsTalking)
            {
#if UNITY_EDITOR
                if (_testTalkForced)
                {
                    open = _testTalkOpen;
                }
                else
#endif
                {
                    _phase += Mathf.PI * 2f * SpeechTiming.ClampRate(_rate) * Time.unscaledDeltaTime;
                    open = _baseOpen + _swing * Mathf.Abs(Mathf.Sin(_phase));
                    if (_jitterEnabled)
                    {
                        open += Random.value * _jitter;
                    }

                    open = Mathf.Clamp01(open);
                }
            }
            else
            {
                _phase = 0f;
                if (PreserveSilentMouth)
                {
                    CurrentOpen = 0f;
                    return;
                }
            }

            CurrentOpen = Mathf.Clamp01(open);
            _bridge.TrySet(MouthParameterId, open);

            if (IsTalking && Time.unscaledTime - _lastMouthLog > 1f)
            {
                _lastMouthLog = Time.unscaledTime;
                var readback = _bridge.Find(MouthParameterId);
                Debug.Log("CI_MOUTH talk open=" + open.ToString("F2")
                    + " readback=" + (readback != null ? readback.Value.ToString("F2") : "n/a"));
            }
        }

        private float _lastMouthLog;

        // ------------------------------------------------------------------ 文本规则

        private const string ZzzChars = "Zzｚ";
        private const string ZzzTrailChars = ".．。…⋯";

        /// <summary>纯标点 / 省略号 / Zzz… → 不出声也不动嘴（对齐 app.js isSilentText）。</summary>
        public static bool IsSilentText(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return true;
            }

            var trimmed = text.Trim();
            if (trimmed.Length == 0)
            {
                return true;
            }

            if (IsZzzOnly(trimmed))
            {
                return true;
            }

            return SpeechTiming.VisibleCharCount(trimmed) == 0;
        }

        /// <summary>取出「」/『』里的内容（可多段）。没有引号内容返回 false。</summary>
        public static bool TryGetQuotedText(string text, out string quoted)
        {
            quoted = string.Empty;
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }

            var builder = new StringBuilder(text.Length);
            var depth = 0;
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (c == '「' || c == '『')
                {
                    depth++;
                    continue;
                }

                if (c == '」' || c == '』')
                {
                    if (depth > 0)
                    {
                        depth--;
                    }

                    continue;
                }

                if (depth > 0)
                {
                    builder.Append(c);
                }
            }

            quoted = builder.ToString();
            return quoted.Length > 0;
        }

        /// <summary>可发音字数（与 SpeechTiming 同一口径：去标点与空白、code point 计数）。</summary>
        public static int CountSpeakableChars(string text)
        {
            return SpeechTiming.VisibleCharCount(text);
        }

        private static bool IsZzzOnly(string text)
        {
            var index = 0;
            var sawZ = false;

            while (index < text.Length)
            {
                var groupStart = index;
                while (index < text.Length && ZzzChars.IndexOf(text[index]) >= 0)
                {
                    index++;
                }

                if (index == groupStart)
                {
                    return false;
                }

                sawZ = true;

                while (index < text.Length &&
                       (char.IsWhiteSpace(text[index]) || ZzzTrailChars.IndexOf(text[index]) >= 0))
                {
                    index++;
                }
            }

            return sawZ;
        }
    }
}
