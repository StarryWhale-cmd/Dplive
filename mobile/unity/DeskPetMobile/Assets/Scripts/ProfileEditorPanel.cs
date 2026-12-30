using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace DeskPet
{
    /// <summary>
    /// 互动人设编辑器独立面板：23 个气泡键 + idleChat 待机闲聊，按 modelId 读写 InteractionProfileStore。
    /// 编辑即时生效并防抖落盘；只导出 profile.json，不做导入；不设全局守卫、不挡舞台互动。
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-1000)]
    public sealed class ProfileEditorPanel : MonoBehaviour
    {
        private const float SaveDebounceSeconds = 0.45f;
        private const float CardHeaderHeight = 176f;
        private const float CardBottomHeight = 178f;
        private const float FieldHeight = 196f;

        private static readonly Color TextMain = new Color(0.922f, 0.957f, 1f);
        private static readonly Color TextSub = new Color(0.66f, 0.74f, 0.84f);
        private static readonly Color AccentBlue = new Color(0.498f, 0.831f, 1f);
        private static readonly Color ErrorColor = new Color(1f, 0.62f, 0.62f, 1f);
        private static readonly Color CardColor = new Color(0.045f, 0.060f, 0.085f, 0.98f);
        private static readonly Color InputColor = new Color(1f, 1f, 1f, 0.10f);
        private static readonly Color DisabledHintColor = new Color(0.86f, 0.70f, 0.48f, 1f);
        private static readonly Color PrimaryButtonColor = new Color(0.20f, 0.45f, 0.78f, 0.95f);
        private static readonly Color SecondaryButtonColor = new Color(1f, 1f, 1f, 0.10f);

        private Font _font;
        private SettingsPanel _owner;
        private ModelHost _subscribedHost;
        private PetZoneCapability _capability;
        private bool _built;
        private bool _open;
        private bool _loadingFields;
        private bool _dirty;
        private bool _exportPending;
        private float _saveDueAt;

        private RectTransform _uiRoot;
        private RectTransform _card;
        private RectTransform _scrollViewport;
        private ScrollRect _scroll;
        private RectTransform _content;
        private Text _titleText;
        private Text _subtitleText;
        private Text _statusText;
        private Text _idleHeaderText;
        private Button _restoreButton;
        private Button _exportButton;
        private Button _closeButton;

        private readonly Dictionary<string, InputField> _fields = new Dictionary<string, InputField>();
        private readonly Dictionary<string, Text> _labels = new Dictionary<string, Text>();
        private readonly Dictionary<string, Text> _hints = new Dictionary<string, Text>();
        private readonly Dictionary<string, RectTransform> _fieldRows = new Dictionary<string, RectTransform>();
        private readonly Dictionary<string, bool> _keyEditable = new Dictionary<string, bool>();
        private readonly Dictionary<string, string> _lastFieldTexts = new Dictionary<string, string>();
        private readonly List<InputField> _allFields = new List<InputField>();

        private InteractionProfileData _overrides = new InteractionProfileData();
        private string _modelId = string.Empty;
        private string _modelName = string.Empty;

        public bool IsOpen
        {
            get { return _open; }
        }

        public string ModelIdForTest
        {
            get { return _modelId; }
        }

        public string ModelNameForTest
        {
            get { return _modelName; }
        }

        public string PanelTitleForTest
        {
            get { return _titleText != null ? _titleText.text : string.Empty; }
        }

        public string SubtitleForTest
        {
            get { return _subtitleText != null ? _subtitleText.text : string.Empty; }
        }

        public string StatusTextForTest
        {
            get { return _statusText != null ? _statusText.text : string.Empty; }
        }

        public bool IsExportPendingForTest
        {
            get { return _exportPending; }
        }

        public int FieldCountForTest
        {
            get { return _fields.Count; }
        }

        public RectTransform RootForTest
        {
            get { return _uiRoot; }
        }

        public RectTransform CardForTest
        {
            get { return _card; }
        }

        public Button RestoreButtonForTest
        {
            get { return _restoreButton; }
        }

        public Button ExportButtonForTest
        {
            get { return _exportButton; }
        }

        public Button CloseButtonForTest
        {
            get { return _closeButton; }
        }

        public bool HasIdleChatSectionForTest
        {
            get { return _idleHeaderText != null && !string.IsNullOrEmpty(_idleHeaderText.text); }
        }

        public void Initialize(Font font)
        {
            _font = font;
            if (_owner == null) _owner = FindObjectOfType<SettingsPanel>();
            if (_font == null && _owner != null) _font = _owner.UiFontForChat;
            if (_font == null) _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            EnsureBuilt();
            SubscribeHost();
        }

        private void OnDestroy()
        {
            if (_subscribedHost != null)
            {
                _subscribedHost.ModelChanged -= OnHostModelChanged;
                _subscribedHost = null;
            }
        }

        private void SubscribeHost()
        {
            if (_subscribedHost != null) return;
            var host = FindObjectOfType<ModelHost>();
            if (host == null) return;
            _subscribedHost = host;
            _subscribedHost.ModelChanged += OnHostModelChanged;
        }

        private void OnHostModelChanged()
        {
            if (!_open) return;
            if (_dirty) SaveNow();
            ResolveModel();
            _overrides = InteractionProfileStore.Load(_modelId);
            FillFields(InteractionProfileStore.Effective(_overrides, _modelId));
            _dirty = false;
            if (_subtitleText != null)
            {
                _subtitleText.text = string.Format(InteractionProfileTexts.ModelFormat, _modelName);
            }

            RefreshCapabilityVisuals();
            Debug.Log("CI_PROFILE modelChanged model=[" + _modelId + "] name=[" + _modelName + "]");
        }

        private void EnsureBuilt()
        {
            if (_built) return;
            _built = true;

            var rootRect = transform as RectTransform;
            if (rootRect != null && transform.parent != null)
            {
                rootRect.anchorMin = Vector2.zero;
                rootRect.anchorMax = Vector2.one;
                rootRect.offsetMin = Vector2.zero;
                rootRect.offsetMax = Vector2.zero;
            }

            _uiRoot = CreateRect(transform, "ProfileEditorUiRoot");
            StretchRect(_uiRoot, 0f, 0f, 0f, 0f);

            _card = CreateRect(_uiRoot, "ProfileEditorCard");
            _card.anchorMin = new Vector2(0.5f, 0.5f);
            _card.anchorMax = new Vector2(0.5f, 0.5f);
            _card.pivot = new Vector2(0.5f, 0.5f);
            _card.sizeDelta = new Vector2(1000f, 1740f);
            _card.anchoredPosition = Vector2.zero;
            var cardImage = _card.gameObject.AddComponent<Image>();
            cardImage.sprite = UiSprites.RoundedRect(40, 2);
            cardImage.type = Image.Type.Sliced;
            cardImage.color = CardColor;
            cardImage.raycastTarget = true;

            BuildHeader();
            BuildScroll();
            BuildBottomBar();

            _uiRoot.gameObject.SetActive(false);
        }

        private void BuildHeader()
        {
            _titleText = CreateText(_card, "Title", InteractionProfileTexts.PanelTitle, 44, TextMain,
                TextAnchor.MiddleLeft);
            _titleText.rectTransform.anchorMin = new Vector2(0f, 1f);
            _titleText.rectTransform.anchorMax = new Vector2(0f, 1f);
            _titleText.rectTransform.pivot = new Vector2(0f, 1f);
            _titleText.rectTransform.sizeDelta = new Vector2(560f, 64f);
            _titleText.rectTransform.anchoredPosition = new Vector2(32f, -20f);

            _statusText = CreateText(_card, "Status", string.Empty, 26, AccentBlue,
                TextAnchor.MiddleRight);
            _statusText.rectTransform.anchorMin = new Vector2(1f, 1f);
            _statusText.rectTransform.anchorMax = new Vector2(1f, 1f);
            _statusText.rectTransform.pivot = new Vector2(1f, 1f);
            _statusText.rectTransform.sizeDelta = new Vector2(360f, 56f);
            _statusText.rectTransform.anchoredPosition = new Vector2(-32f, -24f);
            _statusText.horizontalOverflow = HorizontalWrapMode.Overflow;
            _statusText.verticalOverflow = VerticalWrapMode.Truncate;

            _subtitleText = CreateText(_card, "Subtitle", string.Empty, 26, TextSub,
                TextAnchor.MiddleLeft);
            _subtitleText.rectTransform.anchorMin = new Vector2(0f, 1f);
            _subtitleText.rectTransform.anchorMax = new Vector2(1f, 1f);
            _subtitleText.rectTransform.pivot = new Vector2(0.5f, 1f);
            _subtitleText.rectTransform.offsetMin = new Vector2(32f, -130f);
            _subtitleText.rectTransform.offsetMax = new Vector2(-32f, -84f);
            _subtitleText.horizontalOverflow = HorizontalWrapMode.Overflow;
            _subtitleText.verticalOverflow = VerticalWrapMode.Truncate;
        }

        private void BuildScroll()
        {
            var scrollGo = CreateRect(_card, "Scroll");
            scrollGo.anchorMin = Vector2.zero;
            scrollGo.anchorMax = Vector2.one;
            scrollGo.offsetMin = new Vector2(24f, CardBottomHeight);
            scrollGo.offsetMax = new Vector2(-24f, -CardHeaderHeight);
            _scroll = scrollGo.gameObject.AddComponent<ScrollRect>();
            _scroll.horizontal = false;
            _scroll.vertical = true;
            _scroll.movementType = ScrollRect.MovementType.Clamped;
            _scroll.scrollSensitivity = 40f;

            _scrollViewport = CreateRect(scrollGo, "Viewport");
            StretchRect(_scrollViewport, 0f, 0f, 0f, 0f);
            _scrollViewport.gameObject.AddComponent<RectMask2D>();
            var viewportHit = _scrollViewport.gameObject.AddComponent<Image>();
            viewportHit.color = new Color(1f, 1f, 1f, 0.001f);
            viewportHit.raycastTarget = true;

            _content = CreateRect(_scrollViewport, "Content");
            _content.anchorMin = new Vector2(0f, 1f);
            _content.anchorMax = new Vector2(1f, 1f);
            _content.pivot = new Vector2(0.5f, 1f);
            _content.anchoredPosition = Vector2.zero;
            _content.sizeDelta = Vector2.zero;
            var layout = _content.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 14f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            layout.childAlignment = TextAnchor.UpperCenter;
            layout.padding = new RectOffset(12, 12, 12, 24);
            var fitter = _content.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            _scroll.viewport = _scrollViewport;
            _scroll.content = _content;

            foreach (var key in PetLines.OrderedKeys)
            {
                AddFieldBlock(key, InteractionProfileTexts.LabelFor(key));
            }

            AddIdleChatSection();
            AddFieldBlock(InteractionProfileStore.IdleChatKey,
                InteractionProfileTexts.IdleChatLabel);
            AddScrollbar();
        }

        private void AddIdleChatSection()
        {
            var header = CreateRect(_content, "IdleChatSection");
            var le = header.gameObject.AddComponent<LayoutElement>();
            le.preferredHeight = 84f;
            le.minHeight = 84f;

            var line = CreateImage(header, "Line", UiSprites.RoundedRect(4, 2));
            line.rectTransform.anchorMin = new Vector2(0f, 0f);
            line.rectTransform.anchorMax = new Vector2(1f, 0f);
            line.rectTransform.pivot = new Vector2(0.5f, 0f);
            line.rectTransform.offsetMin = new Vector2(4f, 0f);
            line.rectTransform.offsetMax = new Vector2(-4f, 4f);
            line.color = new Color(1f, 1f, 1f, 0.14f);
            line.raycastTarget = false;

            _idleHeaderText = CreateText(header, "Header",
                InteractionProfileTexts.IdleChatSection, 32, AccentBlue, TextAnchor.MiddleLeft);
            _idleHeaderText.rectTransform.anchorMin = new Vector2(0f, 1f);
            _idleHeaderText.rectTransform.anchorMax = new Vector2(1f, 1f);
            _idleHeaderText.rectTransform.pivot = new Vector2(0.5f, 1f);
            _idleHeaderText.rectTransform.offsetMin = new Vector2(4f, -60f);
            _idleHeaderText.rectTransform.offsetMax = new Vector2(-4f, -6f);
        }

        private InputField AddFieldBlock(string key, string label)
        {
            var block = CreateRect(_content, "Row_" + key);
            var le = block.gameObject.AddComponent<LayoutElement>();
            le.preferredHeight = 46f + 8f + FieldHeight;
            le.minHeight = 46f + 8f + FieldHeight;
            var canvasGroup = block.gameObject.AddComponent<CanvasGroup>();
            canvasGroup.alpha = 1f;
            _fieldRows[key] = block;

            var labelText = CreateText(block, "Label", label, 30, TextMain,
                TextAnchor.MiddleLeft);
            _labels[key] = labelText;
            labelText.rectTransform.anchorMin = new Vector2(0f, 1f);
            labelText.rectTransform.anchorMax = new Vector2(1f, 1f);
            labelText.rectTransform.pivot = new Vector2(0.5f, 1f);
            labelText.rectTransform.offsetMin = new Vector2(4f, -46f);
            labelText.rectTransform.offsetMax = new Vector2(-4f, 0f);

            var hint = CreateText(block, "Hint", InteractionProfileTexts.FieldHint, 22, TextSub,
                TextAnchor.MiddleRight);
            hint.rectTransform.anchorMin = new Vector2(1f, 1f);
            hint.rectTransform.anchorMax = new Vector2(1f, 1f);
            hint.rectTransform.pivot = new Vector2(1f, 1f);
            hint.rectTransform.sizeDelta = new Vector2(340f, 46f);
            hint.rectTransform.anchoredPosition = new Vector2(-4f, 0f);
            _hints[key] = hint;

            var fieldGo = CreateRect(block, "Input");
            fieldGo.anchorMin = new Vector2(0f, 0f);
            fieldGo.anchorMax = new Vector2(1f, 0f);
            fieldGo.pivot = new Vector2(0.5f, 0f);
            fieldGo.offsetMin = Vector2.zero;
            fieldGo.offsetMax = new Vector2(0f, FieldHeight);
            var bg = fieldGo.gameObject.AddComponent<Image>();
            bg.sprite = UiSprites.RoundedRect(24, 2);
            bg.type = Image.Type.Sliced;
            bg.color = InputColor;
            bg.raycastTarget = true;

            var text = CreateText(fieldGo, "Text", string.Empty, 30, TextMain,
                TextAnchor.UpperLeft);
            StretchRect(text.rectTransform, 22f, 22f, 14f, 14f);
            text.supportRichText = false;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            text.lineSpacing = 1.1f;

            var placeholder = CreateText(fieldGo, "Placeholder",
                InteractionProfileTexts.FieldPlaceholder, 26,
                new Color(TextSub.r, TextSub.g, TextSub.b, 0.65f), TextAnchor.UpperLeft);
            StretchRect(placeholder.rectTransform, 22f, 22f, 14f, 14f);
            placeholder.supportRichText = false;
            placeholder.horizontalOverflow = HorizontalWrapMode.Wrap;
            placeholder.verticalOverflow = VerticalWrapMode.Truncate;

            var field = fieldGo.gameObject.AddComponent<InputField>();
            field.targetGraphic = bg;
            field.textComponent = text;
            field.placeholder = placeholder;
            field.contentType = InputField.ContentType.Standard;
            field.lineType = InputField.LineType.MultiLineNewline;
            field.characterLimit = InteractionProfileStore.MaxFieldChars;
            field.shouldHideMobileInput = true;
            field.caretColor = TextMain;
            field.selectionColor = new Color(0.29f, 0.58f, 0.96f, 0.5f);
            field.SetTextWithoutNotify(string.Empty);
            field.onValueChanged.AddListener(_ => OnFieldValueChanged(key));
            field.onEndEdit.AddListener(_ => OnFieldEndEdit(key));
            _fields[key] = field;
            _allFields.Add(field);
            return field;
        }

        private void AddScrollbar()
        {
            var barGo = CreateRect(_card, "Scrollbar");
            var barRect = barGo;
            barRect.anchorMin = new Vector2(1f, 0f);
            barRect.anchorMax = new Vector2(1f, 1f);
            barRect.pivot = new Vector2(1f, 0.5f);
            barRect.sizeDelta = new Vector2(28f, -(CardHeaderHeight + CardBottomHeight));
            barRect.anchoredPosition = new Vector2(-8f, (CardBottomHeight - CardHeaderHeight) * 0.5f);
            var track = CreateImage(barGo, "Track", UiSprites.RoundedRect(14, 2));
            StretchRect(track.rectTransform, 0f, 0f, 0f, 0f);
            track.color = new Color(1f, 1f, 1f, 0.08f);
            track.raycastTarget = true;
            var handle = CreateImage(track.transform, "Handle", UiSprites.RoundedRect(14, 2));
            handle.rectTransform.anchorMin = Vector2.zero;
            handle.rectTransform.anchorMax = Vector2.one;
            handle.rectTransform.offsetMin = Vector2.zero;
            handle.rectTransform.offsetMax = Vector2.zero;
            handle.color = new Color(1f, 1f, 1f, 0.42f);
            var bar = barGo.gameObject.AddComponent<Scrollbar>();
            bar.handleRect = handle.rectTransform;
            bar.targetGraphic = handle;
            bar.direction = Scrollbar.Direction.BottomToTop;
            bar.size = 0.4f;
            _scroll.verticalScrollbar = bar;
            _scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
        }

        private void BuildBottomBar()
        {
            var bar = CreateRect(_card, "BottomBar");
            bar.anchorMin = new Vector2(0f, 0f);
            bar.anchorMax = new Vector2(1f, 0f);
            bar.pivot = new Vector2(0.5f, 0f);
            bar.offsetMin = new Vector2(24f, 26f);
            bar.offsetMax = new Vector2(-24f, 26f + 112f);
            var layout = bar.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = 16f;
            layout.childAlignment = TextAnchor.MiddleCenter;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = true;
            layout.padding = new RectOffset(0, 0, 0, 0);

            _restoreButton = CreateLayoutButton(bar, "RestoreButton",
                InteractionProfileTexts.RestoreDefaults, 32, SecondaryButtonColor, 1f);
            _restoreButton.onClick.AddListener(RestoreDefaults);

            _exportButton = CreateLayoutButton(bar, "ExportButton",
                InteractionProfileTexts.Export, 32, PrimaryButtonColor, 1.25f);
            _exportButton.onClick.AddListener(ExportFromUi);

            _closeButton = CreateLayoutButton(bar, "CloseButton",
                InteractionProfileTexts.Close, 32, SecondaryButtonColor, 1f);
            _closeButton.onClick.AddListener(Close);
        }

        private Button CreateLayoutButton(Transform parent, string name, string label, int fontSize,
            Color color, float flexibleWidth)
        {
            var button = CreateButton(parent, name, label, fontSize, color);
            var le = button.gameObject.AddComponent<LayoutElement>();
            le.flexibleWidth = flexibleWidth;
            le.preferredHeight = 112f;
            le.minHeight = 112f;
            return button;
        }

        // ------------------------------------------------------------------ 打开 / 关闭

        public void Open()
        {
            if (_open) return;
            EnsureBuilt();
            SubscribeHost();
            ResolveModel();

            _overrides = InteractionProfileStore.Load(_modelId);
            var effective = InteractionProfileStore.Effective(_overrides, _modelId);
            FillFields(effective);
            RefreshCapabilityVisuals();

            _dirty = false;
            _exportPending = false;
            if (_statusText != null) _statusText.text = string.Empty;
            if (_subtitleText != null)
            {
                _subtitleText.text = string.Format(InteractionProfileTexts.ModelFormat, _modelName);
            }

            var rootSize = _uiRoot != null && _uiRoot.rect.width > 10f
                ? _uiRoot.rect.size
                : new Vector2(1080f, 1920f);
            if (_card != null)
            {
                _card.sizeDelta = new Vector2(Mathf.Min(1000f, rootSize.x - 48f),
                    Mathf.Min(1740f, rootSize.y - 96f));
            }

            _uiRoot.gameObject.SetActive(true);
            _uiRoot.SetAsLastSibling();
            _open = true;
            Canvas.ForceUpdateCanvases();
            if (_scroll != null)
            {
                _scroll.verticalNormalizedPosition = 1f;
            }

            Debug.Log("CI_PROFILE open model=[" + _modelId + "] name=[" + _modelName + "]");
        }

        public void Close()
        {
            if (!_open) return;
            BlurFocusedInputs();
            if (_dirty)
            {
                SaveNow();
            }

            _exportPending = false;
            if (_uiRoot != null)
            {
                _uiRoot.gameObject.SetActive(false);
            }

            _open = false;
            Debug.Log("CI_PROFILE close model=[" + _modelId + "]");
        }

        private void ResolveModel()
        {
            if (_owner == null) _owner = FindObjectOfType<SettingsPanel>();
            var host = FindObjectOfType<ModelHost>();
            if (host != null)
            {
                _modelId = host.CurrentId ?? string.Empty;
                _modelName = !string.IsNullOrWhiteSpace(host.CurrentDisplayName)
                    ? host.CurrentDisplayName
                    : (string.IsNullOrEmpty(_modelId) ? "内置模型" : _modelId);
                InteractionProfileStore.SetActiveModelId(_modelId);
            }
            else
            {
                _modelId = InteractionProfileStore.ActiveModelId ?? string.Empty;
                _modelName = string.IsNullOrEmpty(_modelId) ? "内置模型" : _modelId;
            }
        }

        private PetZoneCapability ResolveCapability()
        {
            var host = FindObjectOfType<ModelHost>();
            var interact = FindObjectOfType<PetInteract>();
            if (interact != null)
            {
                var bound = interact.BoundModel;
                if (host == null || bound == null || bound == host.CurrentModel)
                {
                    return interact.ZoneCapability;
                }
            }

            return PetZoneCapability.Probe(host != null ? host.CurrentModel : null, _modelId);
        }

        private void RefreshCapabilityVisuals()
        {
            _capability = ResolveCapability();
            foreach (var key in InteractionProfileStore.AllKeys)
            {
                var editable = key == InteractionProfileStore.IdleChatKey
                    || _capability.IsKeyAvailable(key);
                _keyEditable[key] = editable;
                InputField field;
                if (_fields.TryGetValue(key, out field) && field != null)
                {
                    if (!editable && field.isFocused)
                    {
                        field.DeactivateInputField();
                    }

                    field.interactable = editable;
                    if (field.targetGraphic != null)
                    {
                        field.targetGraphic.raycastTarget = editable;
                    }
                }

                Text hint;
                if (_hints.TryGetValue(key, out hint) && hint != null)
                {
                    hint.text = editable
                        ? InteractionProfileTexts.FieldHint
                        : _capability.ReasonFor(key);
                    hint.color = editable ? TextSub : DisabledHintColor;
                }

                RectTransform row;
                if (_fieldRows.TryGetValue(key, out row) && row != null)
                {
                    var group = row.GetComponent<CanvasGroup>();
                    if (group != null)
                    {
                        group.alpha = editable ? 1f : 0.62f;
                        group.interactable = editable;
                    }
                }
            }
        }

        private bool IsKeyEditable(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            if (key == InteractionProfileStore.IdleChatKey) return true;
            return _capability != null && _capability.IsKeyAvailable(key);
        }

        public bool IsKeyEditableForTest(string key)
        {
            return IsKeyEditable(key);
        }

        public string HintForTest(string key)
        {
            Text hint;
            return !string.IsNullOrEmpty(key) && _hints.TryGetValue(key, out hint) && hint != null
                ? hint.text
                : string.Empty;
        }

        public PetZoneCapability CapabilityForTest
        {
            get { return _capability; }
        }

        public void RefreshCapabilityForTest()
        {
            RefreshCapabilityVisuals();
        }

        private void FillFields(InteractionProfileData effective)
        {
            _loadingFields = true;
            try
            {
                foreach (var key in InteractionProfileStore.AllKeys)
                {
                    InputField field;
                    if (!_fields.TryGetValue(key, out field) || field == null) continue;
                    List<string> list;
                    if (key == InteractionProfileStore.IdleChatKey)
                    {
                        list = effective != null ? effective.idleChat : null;
                    }
                    else if (effective == null || !effective.lines.TryGetValue(key, out list))
                    {
                        list = null;
                    }

                    var text = InteractionProfileStore.JoinInput(list);
                    field.SetTextWithoutNotify(text);
                    _lastFieldTexts[key] = text;
                }
            }
            finally
            {
                _loadingFields = false;
            }
        }

        private void Update()
        {
            if (!_open) return;
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                if (HandleBack()) return;
            }

            if (_dirty && Time.unscaledTime >= _saveDueAt)
            {
                SaveNow();
            }
        }

        public bool HandleBackForTest()
        {
            return HandleBack();
        }

        private bool HandleBack()
        {
            if (!_open) return false;
            if (BlurFocusedInputs()) return true;
            Close();
            return true;
        }

        private bool BlurFocusedInputs()
        {
            var handled = false;
            foreach (var pair in _fields)
            {
                var field = pair.Value;
                if (field == null || !field.isFocused) continue;
                BlurFieldKeepingText(pair.Key, field);
                handled = true;
            }

            if (!handled && TouchScreenKeyboard.visible)
            {
                foreach (var pair in _fields)
                {
                    var field = pair.Value;
                    if (field == null) continue;
                    BlurFieldKeepingText(pair.Key, field);
                }

                handled = true;
            }

            return handled;
        }

        private void BlurFieldKeepingText(string key, InputField field)
        {
            var draft = field.text ?? string.Empty;
            field.DeactivateInputField();
            if (field.text != draft)
            {
                field.SetTextWithoutNotify(draft);
                OnFieldValueChanged(key);
            }
        }

        // ------------------------------------------------------------------ 编辑 / 保存 / 默认 / 导出

        private void OnFieldValueChanged(string key)
        {
            if (_loadingFields) return;
            if (!IsKeyEditable(key)) return;
            InputField field;
            if (!_fields.TryGetValue(key, out field) || field == null) return;
            if (IsKeyboardCanceling(field)) return;
            var text = field.text ?? string.Empty;
            _lastFieldTexts[key] = text;
            var lines = InteractionProfileStore.SplitInput(text);
            if (!ApplyOverride(key, lines)) return;
            _overrides = InteractionProfileStore.StageDraft(_modelId, _overrides);
            _dirty = true;
            _saveDueAt = Time.unscaledTime + SaveDebounceSeconds;
            if (_statusText != null) _statusText.text = string.Empty;
        }

        private void OnFieldEndEdit(string key)
        {
            if (_loadingFields) return;
            if (!IsKeyEditable(key)) return;
            InputField field;
            if (!_fields.TryGetValue(key, out field) || field == null) return;
            if (field.wasCanceled)
            {
                var draft = string.Empty;
                if (_lastFieldTexts.TryGetValue(key, out draft) && field.text != draft)
                {
                    field.SetTextWithoutNotify(draft);
                    var lines = InteractionProfileStore.SplitInput(draft);
                    if (ApplyOverride(key, lines))
                    {
                        _overrides = InteractionProfileStore.StageDraft(_modelId, _overrides);
                        _dirty = true;
                    }
                }

                if (_dirty) SaveNow();
                return;
            }

            if (_dirty) SaveNow();
        }

        /// <summary>Android 返回键收起软键盘时 TouchScreenKeyboard 为 Canceled，InputField 会回滚文本；保留最后草稿。</summary>
        private static bool IsKeyboardCanceling(InputField field)
        {
            if (field == null) return false;
            if (field.wasCanceled) return true;
            var keyboard = field.touchScreenKeyboard;
            return keyboard != null && keyboard.status == TouchScreenKeyboard.Status.Canceled;
        }

        private bool ApplyOverride(string key, List<string> lines)
        {
            var defaultLines = key == InteractionProfileStore.IdleChatKey
                ? new List<string>(PetChatter.GetDefaultLines())
                : new List<string>(PetLines.DefaultFor(key));
            var target = lines ?? new List<string>();
            var next = SameLines(target, defaultLines) ? new List<string>() : new List<string>(target);

            List<string> current = null;
            if (key == InteractionProfileStore.IdleChatKey)
            {
                current = _overrides.idleChat;
            }
            else if (!_overrides.lines.TryGetValue(key, out current))
            {
                current = null;
            }

            if (SameLines(current, next)) return false;
            if (key == InteractionProfileStore.IdleChatKey)
            {
                _overrides.idleChat = next;
            }
            else if (next.Count == 0)
            {
                _overrides.lines.Remove(key);
            }
            else
            {
                _overrides.lines[key] = next;
            }

            return true;
        }

        private static bool SameLines(IList<string> left, IList<string> right)
        {
            var leftCount = left != null ? left.Count : 0;
            var rightCount = right != null ? right.Count : 0;
            if (leftCount != rightCount) return false;
            for (var i = 0; i < leftCount; i++)
            {
                if (!string.Equals(left[i], right[i], StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        private bool SaveNow()
        {
            _dirty = false;
            var result = InteractionProfileStore.Save(_modelId, _overrides);
            _overrides = InteractionProfileStore.Load(_modelId);
            if (result == InteractionProfileSaveResult.Ok)
            {
                SetStatus(InteractionProfileTexts.Saved, false);
                Debug.Log("CI_PROFILE save ok model=[" + _modelId
                    + "] keys=" + _overrides.lines.Count
                    + " idle=" + (_overrides.idleChat != null && _overrides.idleChat.Count > 0));
                return true;
            }

            SetStatus(InteractionProfileTexts.SaveFailed, true);
            Debug.LogWarning("CI_PROFILE save failed model=[" + _modelId + "]");
            return false;
        }

        public bool CommitNowForTest()
        {
            return SaveNow();
        }

        public void RestoreDefaults()
        {
            if (!_open) return;
            var ok = InteractionProfileStore.ResetToDefaults(_modelId);
            _overrides = new InteractionProfileData { modelId = _modelId };
            var effective = InteractionProfileStore.Effective(_overrides, _modelId);
            FillFields(effective);
            RefreshCapabilityVisuals();
            _dirty = false;
            SetStatus(ok ? InteractionProfileTexts.Restored : InteractionProfileTexts.SaveFailed, !ok);
            Debug.Log("CI_PROFILE reset model=[" + _modelId + "] ok=" + ok);
        }

        public void RestoreDefaultsForTest()
        {
            RestoreDefaults();
        }

        public void ExportFromUi()
        {
            if (!_open || _exportPending) return;
            var effective = InteractionProfileStore.Effective(_overrides, _modelId);
            var json = InteractionProfileExporter.BuildJson(_modelId, _modelName, effective);
            var fileName = InteractionProfileExporter.BuildFileName(_modelName, DateTime.Now);
            _exportPending = true;
            SetStatus(InteractionProfileTexts.Exporting, false);
            Debug.Log("CI_PROFILE export start model=[" + _modelId + "]");
            InteractionProfileExporter.Export(fileName, json,
                uri => OnExportDone(fileName, uri),
                () => OnExportCancelled(fileName),
                code => OnExportFailed(fileName, code));
        }

        public void ExportForTest()
        {
            ExportFromUi();
        }

        private void OnExportDone(string fileName, string uri)
        {
            _exportPending = false;
            SetStatus(InteractionProfileTexts.Exported, false);
            Debug.Log("CI_PROFILE export ok model=[" + _modelId + "] file=[" + fileName + "]");
        }

        private void OnExportCancelled(string fileName)
        {
            _exportPending = false;
            SetStatus(InteractionProfileTexts.ExportCancelled, false);
            Debug.Log("CI_PROFILE export cancel model=[" + _modelId + "]");
        }

        private void OnExportFailed(string fileName, string code)
        {
            _exportPending = false;
            SetStatus(string.Format(InteractionProfileTexts.ExportFailedFormat,
                code ?? string.Empty), true);
            Debug.LogWarning("CI_PROFILE export failed model=[" + _modelId + "] code=[" + code + "]");
        }

        private void SetStatus(string text, bool error)
        {
            if (_statusText == null) return;
            _statusText.text = text ?? string.Empty;
            _statusText.color = error ? ErrorColor : AccentBlue;
        }

        public InputField FieldForTest(string key)
        {
            InputField field;
            return !string.IsNullOrEmpty(key) && _fields.TryGetValue(key, out field) ? field : null;
        }

        public string LabelForTest(string key)
        {
            Text label;
            return !string.IsNullOrEmpty(key) && _labels.TryGetValue(key, out label) && label != null
                ? label.text
                : string.Empty;
        }

        public bool AllFieldsMultilineForTest()
        {
            for (var i = 0; i < _allFields.Count; i++)
            {
                var field = _allFields[i];
                if (field == null || field.lineType != InputField.LineType.MultiLineNewline)
                {
                    return false;
                }
            }

            return _allFields.Count == InteractionProfileStore.AllKeys.Count;
        }

        // ------------------------------------------------------------------ UI 工具

        private RectTransform CreateRect(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        private Image CreateImage(Transform parent, string name, Sprite sprite)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var image = go.GetComponent<Image>();
            image.sprite = sprite;
            image.type = sprite != null ? Image.Type.Sliced : Image.Type.Simple;
            image.raycastTarget = false;
            return image;
        }

        private Text CreateText(Transform parent, string name, string content, int size, Color color,
            TextAnchor anchor)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var text = go.GetComponent<Text>();
            text.font = _font != null ? _font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = size;
            text.color = color;
            text.alignment = anchor;
            text.text = content ?? string.Empty;
            text.supportRichText = false;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;
            var shadow = go.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.30f);
            shadow.effectDistance = new Vector2(0f, -2f);
            return text;
        }

        private Button CreateButton(Transform parent, string name, string label, int fontSize, Color color)
        {
            var image = CreateImage(parent, name, UiSprites.RoundedRect(24, 2));
            image.color = color;
            image.raycastTarget = true;
            var button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            var text = CreateText(image.transform, "Text", label, fontSize, TextMain,
                TextAnchor.MiddleCenter);
            StretchRect(text.rectTransform, 0f, 0f, 0f, 0f);
            return button;
        }

        private static void StretchRect(RectTransform rect, float left, float right, float top,
            float bottom)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(left, bottom);
            rect.offsetMax = new Vector2(-right, -top);
        }
    }
}
