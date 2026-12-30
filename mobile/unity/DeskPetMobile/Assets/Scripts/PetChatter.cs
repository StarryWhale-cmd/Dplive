using UnityEngine;

namespace DeskPet
{
    /// <summary>
    /// 待机闲聊：隔一段时间冒一句气泡（嘴也动）。
    /// 对照 reference/desktop-renderer/app.js:4777-4798（IDLE_LINES + scheduleChatter）。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("DeskPet/Pet Chatter")]
    public sealed class PetChatter : MonoBehaviour
    {
        private static readonly string[] Lines =
        {
            "……", "在忙吗", "喝口水吧", "这行代码谁写的", "眼睛酸了…",
            "摸会儿鱼", "要不要休息一下", "我在这儿呢", "盯~", "还没好吗"
        };

        /// <summary>内置默认待机闲聊副本（人设编辑器默认/恢复默认使用）。</summary>
        public static string[] GetDefaultLines()
        {
            return (string[])Lines.Clone();
        }

        [SerializeField]
        private PetBubble _bubble;

        [SerializeField]
        private MouthSync _mouth;

        [Tooltip("首次闲聊等待（秒）；桌面是 90~240s，验收要在 10s 内看到一次")]
        [SerializeField]
        private float _firstDelay = 10f;

        private float _nextAt;
        private PetSleep _sleep;
        private ModelHost _host;
        private ParamBridge _bridge;
        private PetExpressions _expressions;

        private bool HasModel()
        {
            if (_host == null)
            {
                _host = GetComponent<ModelHost>();
            }

            if (_host != null)
            {
                return _host.CurrentModel != null;
            }

            if (_bridge == null)
            {
                _bridge = GetComponent<ParamBridge>();
            }

            return _bridge != null && _bridge.IsReady;
        }

        private bool HasManualExpression()
        {
            if (_expressions == null)
            {
                _expressions = GetComponent<PetExpressions>();
                if (_expressions == null) _expressions = GetComponentInParent<PetExpressions>();
                if (_expressions == null) _expressions = FindObjectOfType<PetExpressions>();
            }

            return _expressions != null && _expressions.ManualNames != null
                && _expressions.ManualNames.Count > 0;
        }

        public float Period { get; set; } = 150f;

        public string LastLine { get; private set; } = string.Empty;

        public int SayCount { get; private set; }

        private void Start()
        {
            var settings = SettingsStore.Current;
            if (settings != null)
            {
                Period = Mathf.Max(10f, settings.bubblePeriod);
            }

            _sleep = UnityEngine.Object.FindObjectOfType<PetSleep>();
            _nextAt = Time.unscaledTime + _firstDelay;
        }

        private void Update()
        {
            if (!HasModel())
            {
                return;
            }

            var settings = SettingsStore.Current;
            if (settings != null)
            {
                Period = Mathf.Max(10f, settings.bubblePeriod);
            }

            if (Time.unscaledTime < _nextAt)
            {
                return;
            }

            if (SayOne())
            {
                Schedule();
            }
            else
            {
                _nextAt = Time.unscaledTime + 5f;
            }
        }

        /// <summary>立刻冒一句；气泡总开关或闲聊开关关着时返回 false。</summary>
        public bool SayOne()
        {
            if (ChatSessionState.Active)
            {
                return false;
            }

            if (!HasModel())
            {
                return false;
            }

            var settings = SettingsStore.Current;
            if (settings != null && (!settings.autoMode || !settings.bubbleEnabled || !settings.chatterEnabled))
            {
                return false;
            }

            if (HasManualExpression())
            {
                return false;
            }

            if (_sleep != null && !_sleep.IsAwake)
            {
                return false;
            }

            var lines = InteractionProfileStore.GetActiveIdleChat();
            var source = lines != null && lines.Length > 0 ? lines : Lines;
            var line = source[Random.Range(0, source.Length)];
            LastLine = line;
            SayCount++;

            var rate = _mouth != null
                ? _mouth.Rate
                : (settings != null ? settings.mouthRate : SpeechTiming.DefaultRate);
            var seconds = SpeechTiming.SecondsForText(line, rate);
            if (_bubble != null)
            {
                _bubble.Show(line, seconds);
            }

            if (_mouth != null)
            {
                _mouth.Speak(line, seconds);
            }

            Debug.Log("CI_CHATTER line=[" + line + "] count=" + SayCount
                + " seconds=" + seconds.ToString("F2"));
            return true;
        }

        private void Schedule()
        {
            _nextAt = Time.unscaledTime + Random.Range(0.6f, 1.4f) * Period;
        }
    }
}
