using UnityEngine;
using UnityEngine.UI;

namespace DeskPet
{
    /// <summary>
    /// 台词气泡。样式对照桌面版：
    ///   reference/desktop-renderer/index.html:99-113
    ///   （top 7%、max-width 78%、圆角 14px、padding 7×13、13px/1.45、
    ///    背景 rgba(18,30,50,.90)、1px 蓝边 rgba(110,170,255,.45)、阴影 0 6 20 rgba(0,0,0,.38)、
    ///    fade .22s ease、show 时 scale .94→1 / translateY 6→0）
    /// 显示/时长逻辑对应 reference/desktop-renderer/app.js:4758 say()。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("DeskPet/Pet Bubble")]
    public sealed class PetBubble : MonoBehaviour
    {
        [Tooltip("文字；留空则用子节点上的 Text")]
        [SerializeField]
        private Text _text;

        [SerializeField]
        private CanvasGroup _group;

        [Tooltip("气泡本体（尺寸随文字变化）")]
        [SerializeField]
        private RectTransform _panel;

        [SerializeField]
        private RectTransform _shadow;

        [SerializeField]
        private RectTransform _border;

        [SerializeField]
        private RectTransform _fill;

        [Header("规格（对照 index.html:99-113）")]
        [SerializeField, Range(0.2f, 1f)]
        private float _maxWidthRatio = 0.78f;

        [SerializeField]
        private Vector2 _padding = new Vector2(36f, 19f);

        [SerializeField]
        private float _minWidth = 96f;

        [Tooltip("距屏幕顶部比例（桌面 top: 7%）")]
        [SerializeField, Range(0f, 0.4f)]
        private float _topRatio = 0.07f;

        [SerializeField, Range(0.05f, 1f)]
        private float _fadeSeconds = 0.22f;

        private float _hideAt;
        private float _appearAt;
        private float _topOffset;
        private bool _animating;

        public string CurrentText
        {
            get { return _text != null ? _text.text : string.Empty; }
        }

        /// <summary>最近一次 Show 的有效显示时长（秒，含 0.2s 最短显示）。</summary>
        public float LastShownSeconds { get; private set; }

        public bool IsVisible
        {
            get { return _group != null && _group.alpha > 0.01f; }
        }

        /// <summary>验收用：气泡当前尺寸（画布单位）。</summary>
        public Vector2 PanelSize
        {
            get { return _panel != null ? _panel.sizeDelta : Vector2.zero; }
        }

        /// <summary>验收用：气泡当前占屏宽比例。</summary>
        public float WidthRatio
        {
            get
            {
                var parent = _panel != null ? _panel.parent as RectTransform : null;
                if (parent == null || parent.rect.width < 1f)
                {
                    return 0f;
                }

                return _panel.rect.width / parent.rect.width;
            }
        }

        private void Awake()
        {
            if (_text == null)
            {
                _text = GetComponentInChildren<Text>(true);
            }

            if (_group == null)
            {
                _group = GetComponent<CanvasGroup>();
                if (_group == null)
                {
                    _group = gameObject.AddComponent<CanvasGroup>();
                }
            }

            ResolveLayers();
            ApplyVisuals();
            HideImmediate();

            var settings = SettingsStore.Current;
            if (settings != null && !settings.bubbleEnabled)
            {
                enabled = false;
            }
        }

        private void ResolveLayers()
        {
            if (_panel == null)
            {
                _panel = transform as RectTransform;
            }

            if (_shadow == null && _panel != null)
            {
                _shadow = _panel.Find("Shadow") as RectTransform;
            }

            if (_border == null && _panel != null)
            {
                _border = _panel.Find("Border") as RectTransform;
            }

            if (_fill == null && _panel != null)
            {
                _fill = _panel.Find("Fill") as RectTransform;
            }
        }

        /// <summary>
        /// 圆角 / 描边 / 阴影层在这里套 Sprite（场景里没法存运行时生成的贴图）。
        /// 桌面 CSS 值按 1080p ≈ 393dp 换算成画布单位（×2.75）：
        /// 圆角 14→38、padding 7×13→19×36、1px 蓝边→3、阴影 0 6 20 → 0 16 55。
        /// </summary>
        private void ApplyVisuals()
        {
            ApplyImage(_shadow, UiSprites.RoundedRect(48, 12), new Color(0f, 0f, 0f, 0.38f));
            ApplyImage(_border, UiSprites.RoundedRect(38, 2), new Color(110f / 255f, 170f / 255f, 255f / 255f, 0.45f));
            ApplyImage(_fill, UiSprites.RoundedRect(36, 2), new Color(18f / 255f, 30f / 255f, 50f / 255f, 0.90f));
        }

        private static void ApplyImage(RectTransform rect, Sprite sprite, Color color)
        {
            if (rect == null)
            {
                return;
            }

            var image = rect.GetComponent<Image>();
            if (image == null)
            {
                return;
            }

            image.sprite = sprite;
            image.type = Image.Type.Sliced;
            image.color = color;
            image.raycastTarget = false;
        }

        public void Show(string line, float seconds)
        {
            if (!enabled || _text == null || string.IsNullOrEmpty(line))
            {
                return;
            }

            if (ChatSessionState.Active)
            {
                HideImmediate();
                return;
            }

            var settings = SettingsStore.Current;
            if (settings != null && !settings.bubbleEnabled)
            {
                HideImmediate();
                return;
            }

            ResolveLayers();
            var now = Time.unscaledTime;

            _text.text = line;
            Layout(line);

            _topOffset = MeasureTopOffset();
            LastShownSeconds = Mathf.Max(0.2f, seconds);
            _hideAt = now + LastShownSeconds;
            _appearAt = now;
            _animating = true;

            if (_panel != null)
            {
                _panel.anchoredPosition = new Vector2(0f, _topOffset + 6f);
                _panel.localScale = new Vector3(0.94f, 0.94f, 1f);
            }

            if (_group != null)
            {
                _group.alpha = 0f;
            }
        }

        public void HideImmediate()
        {
            _hideAt = 0f;
            _animating = false;
            LastShownSeconds = 0f;

            if (_text != null)
            {
                _text.text = string.Empty;
            }

            if (_group != null)
            {
                _group.alpha = 0f;
            }

            if (_panel != null)
            {
                _panel.localScale = Vector3.one;
            }
        }

        private float MeasureTopOffset()
        {
            var parent = _panel != null ? _panel.parent as RectTransform : null;
            var height = parent != null ? parent.rect.height : 1920f;
            return -height * _topRatio;
        }

        private void Layout(string line)
        {
            if (_panel == null || _text == null)
            {
                return;
            }

            var parent = _panel.parent as RectTransform;
            var parentWidth = parent != null ? parent.rect.width : 1080f;
            var maxWidth = Mathf.Max(_minWidth, parentWidth * _maxWidthRatio);
            var generator = _text.cachedTextGeneratorForLayout;

            // 先按不换行量自然宽度，决定气泡是「贴合文字」还是「到 78% 才折行」
            var measure = _text.GetGenerationSettings(new Vector2(Mathf.Max(1f, maxWidth - (_padding.x * 2f)), 0f));
            measure.horizontalOverflow = HorizontalWrapMode.Overflow;
            var natural = generator.GetPreferredWidth(line, measure) / _text.pixelsPerUnit;
            var width = Mathf.Clamp(natural + (_padding.x * 2f), _minWidth, maxWidth);

            var settings = _text.GetGenerationSettings(new Vector2(Mathf.Max(1f, width - (_padding.x * 2f)), 0f));
            var height = generator.GetPreferredHeight(line, settings) / _text.pixelsPerUnit;
            height += _padding.y * 2f;

            _panel.sizeDelta = new Vector2(Mathf.Ceil(width), Mathf.Ceil(height));
        }

        private void Update()
        {
            if (_group == null)
            {
                return;
            }

            var now = Time.unscaledTime;

            if (_animating)
            {
                var t = Mathf.Clamp01((now - _appearAt) / _fadeSeconds);
                var eased = t * t * (3f - 2f * t);

                if (_group != null)
                {
                    _group.alpha = eased;
                }

                if (_panel != null)
                {
                    _panel.anchoredPosition = new Vector2(0f, Mathf.Lerp(_topOffset + 6f, _topOffset, eased));
                    var scale = Mathf.Lerp(0.94f, 1f, eased);
                    _panel.localScale = new Vector3(scale, scale, 1f);
                }

                if (t >= 1f)
                {
                    _animating = false;
                }
            }

            if (_hideAt <= 0f || _group.alpha <= 0f)
            {
                return;
            }

            var remaining = _hideAt - now;
            if (remaining <= 0f)
            {
                _group.alpha = 0f;
                _hideAt = 0f;
                _animating = false;
                if (_text != null)
                {
                    _text.text = string.Empty;
                }
            }
            else if (remaining < _fadeSeconds)
            {
                _group.alpha = Mathf.Clamp01(remaining / _fadeSeconds);
            }
        }
    }
}
