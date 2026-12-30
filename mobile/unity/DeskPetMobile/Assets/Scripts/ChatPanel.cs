using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using DeskPet.Story;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DeskPet
{
    /// <summary>
    /// D-1 单人聊天 UI：上半模型 + 下半消息透明分区、顶栏角色名/⋯/✕、
    /// 消息气泡/输入栏/正在输入/可拖动分区线；逻辑全部委托 ChatService/ChatConfigStore。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed partial class ChatPanel : MonoBehaviour
    {
        public const int PageSize = 40;
        private const float TopBarHeight = 150f;
        private const float DividerHitHeight = 124f;
        private const float InputBarHeight = 132f;
        private const float BubblePadX = 28f;
        private const float BubblePadY = 18f;
        private const float MinBubbleWidth = 120f;
        private const float AvatarSize = 68f;
        private const float AvatarGap = 14f;
        private const float AvatarRowPad = 6f;
        private const float ActionFlashSeconds = 3.2f;
        private const float ActionMotionHoldSeconds = 2.6f;

        private static readonly Color TextMain = new Color(0.922f, 0.957f, 1f);
        private static readonly Color TextSub = new Color(0.66f, 0.74f, 0.84f);
        private static readonly Color AccentBlue = new Color(0.498f, 0.831f, 1f);
        private static readonly Color HerBubbleColor = new Color(0.16f, 0.34f, 0.64f, 0.92f);
        private static readonly Color MyBubbleColor = HerBubbleColor;
        private static readonly Color MessageCardColor = new Color(0.035f, 0.055f, 0.095f, 0.68f);
        private static readonly Color InputBarColor = new Color(0.045f, 0.060f, 0.090f, 0.72f);
        private static readonly Color InputFieldColor = new Color(1f, 1f, 1f, 0.10f);
        private static readonly Color SendButtonColor = new Color(0.20f, 0.45f, 0.78f, 0.95f);
        private static readonly Color SendButtonDisabledColor = new Color(0.25f, 0.30f, 0.38f, 0.55f);
        private static readonly Color TopButtonColor = new Color(0.04f, 0.06f, 0.10f, 0.50f);

        private sealed class RenderedMessage
        {
            public ChatMessage Message;
            public RectTransform Row;
            public Image Bubble;
            public ChatAvatarView Avatar;
            public Text Text;
            public bool IsUser;
        }

        public sealed class ChatRenderedMessageInfo
        {
            public string Role;
            public string Content;
            public bool Left;
            public float Alpha;
            public bool RichText;
        }

        private Font _font;
        private RectTransform _canvasRoot;
        private RectTransform _uiRoot;
        private RectTransform _topBar;
        private Text _titleText;
        private Outline _titleOutline;
        private Button _menuButton;
        private Button _closeButton;
        private Image _menuButtonImage;
        private Image _closeButtonImage;
        private RectTransform _modelArea;
        private RectTransform _divider;
        private Image _messageAreaBg;
        private Image _messageCardOutline;
        private RectTransform _messageScrollGo;
        private ScrollRect _messageScroll;
        private RectTransform _messageViewport;
        private RectTransform _messageContent;
        private RectTransform _inputBar;
        private InputField _inputField;
        private string _inputDraft = string.Empty;
        private Button _sendButton;
        private Image _sendButtonImage;
        private Text _sendButtonText;
        private ChatDividerDrag _dividerDrag;
        private Image _dividerTrack;
        private Image _dividerGrip;

        private SettingsPanel _ownerPanel;
        private ModelHost _host;
        private PetExpressions _expressions;
        private PetIdleMotion _idleMotion;
        private PetPresetRunner _presetRunner;
        private PetInteract _interact;
        private PetBubble _bubble;
        private PetSleep _sleep;
        private PetIdleActions _idleActions;
        private PetChatter _chatter;
        private MouthSync _mouth;

        private readonly ChatService _service = new ChatService();
        private readonly List<RenderedMessage> _rendered = new List<RenderedMessage>();
        private readonly List<ChatMessage> _history = new List<ChatMessage>();

        private bool _built;
        private bool _open;
        private string _modelId = string.Empty;
        private string _characterName = string.Empty;
        private ChatModelConfig _modelConfig = new ChatModelConfig();
        private int _pageCount = 1;
        private float _splitRatio = ChatConfigStore.DefaultSplitRatio;
        private float _dragStartRatio;
        private bool _dragDirty;
        private float _keyboardInsetForTest = -1f;
        private bool _imeComposingForTest;
        private bool _inputFocusedForTest;
        private RectTransform _pageRow;
        private Button _loadOlderButton;
        private RectTransform _typingRow;
        private Button _typingCancelButton;
        private RectTransform _emptyHintRow;

        private ChatSendStart _pendingStart;
        private Task<LlmChatResult> _pendingTask;
        private CancellationTokenSource _pendingCts;
        private bool _chatPresetActive;
        private string _chatActionName = string.Empty;
        private GameObject _statusWidget;
        private bool _statusWidgetWasActive;

        private Vector2 _lastRootSize = new Vector2(-1f, -1f);
        private float _lastKeyboardInset = -1f;
        private bool _layoutDirty = true;
        private float _lastViewportHeight;
        private float _lastContentHeight;
        private bool _stickToBottom = true;
        private int _fullRebuildCount;
        private float _imeHeightPx;
        private float _nextImeProbeAt;
        private bool _imeWarned;
        private float _safeLeftForTest = -1f;
        private float _safeRightForTest = -1f;
        private float _safeTopForTest = -1f;
        private float _safeBottomForTest = -1f;
        private float _lastTopInset = -1f;
        private float _safeTopPx = -1f;

        public bool IsOpen
        {
            get { return _open; }
        }

        public string ModelId
        {
            get { return _modelId; }
        }

        public string TitleText
        {
            get { return _titleText != null ? _titleText.text : string.Empty; }
        }

        public bool TitleOutlineEnabledForTest
        {
            get { return _titleOutline != null && _titleOutline.enabled; }
        }

        public string CharacterName
        {
            get { return _characterName; }
        }

        public float SplitRatio
        {
            get { return _splitRatio; }
        }

        public bool IsTypingVisible
        {
            get { return _open && _pendingStart != null && _typingRow != null && _typingRow.gameObject.activeSelf; }
        }

        public bool SendInteractable
        {
            get { return _sendButton != null && _sendButton.interactable; }
        }

        public string CurrentInputText
        {
            get { return _inputField != null ? _inputField.text : string.Empty; }
        }

        public ChatService Service
        {
            get { return _service; }
        }

        public InputField ChatInputField
        {
            get { return _inputField; }
        }

        public Button SendButton
        {
            get { return _sendButton; }
        }

        public Button MenuButton
        {
            get { return _menuButton; }
        }

        public Button CloseButton
        {
            get { return _closeButton; }
        }

        public RectTransform ModelArea
        {
            get { return _modelArea; }
        }

        public RectTransform Divider
        {
            get { return _divider; }
        }

        public RectTransform MessageViewport
        {
            get { return _messageViewport; }
        }

        public RectTransform InputBar
        {
            get { return _inputBar; }
        }

        public RectTransform Root
        {
            get { return _uiRoot; }
        }

        public Image MessageCardForTest
        {
            get { return _messageAreaBg; }
        }

        public Image MessageCardOutlineForTest
        {
            get { return _messageCardOutline; }
        }

        public RectTransform TopBar
        {
            get { return _topBar; }
        }

        public RectTransform MenuButtonRect
        {
            get { return _menuButton != null ? _menuButton.GetComponent<RectTransform>() : null; }
        }

        public RectTransform CloseButtonRect
        {
            get { return _closeButton != null ? _closeButton.GetComponent<RectTransform>() : null; }
        }

        public int ShownMessageCount
        {
            get { return _rendered.Count; }
        }

        public bool HasLoadOlderButton
        {
            get { return _pageRow != null && _pageRow.gameObject.activeSelf; }
        }

        public bool TypingCancelVisible
        {
            get { return _typingCancelButton != null && _typingCancelButton.gameObject.activeInHierarchy; }
        }

        public float MessageViewportHeight
        {
            get { return _lastViewportHeight; }
        }

        public int FullRebuildCountForTest
        {
            get { return _fullRebuildCount; }
        }

        public float MessageContentHeightForTest
        {
            get { return _messageContent != null ? _messageContent.rect.height : 0f; }
        }

        public float MessageScrollOffsetForTest
        {
            get { return _messageContent != null ? _messageContent.anchoredPosition.y : 0f; }
            set
            {
                if (_messageContent != null)
                {
                    _messageContent.anchoredPosition = new Vector2(_messageContent.anchoredPosition.x, value);
                }
            }
        }

        public bool IsScrollNearBottomForTest
        {
            get { return IsNearBottom(40f); }
        }

        public RectTransform MessageRowForTest(int index)
        {
            return index >= 0 && index < _rendered.Count ? _rendered[index].Row : null;
        }

        public float DividerTopY
        {
            get { return _divider != null ? _divider.anchoredPosition.y : 0f; }
        }

        public float InputBottomOffset
        {
            get { return _inputBar != null ? _inputBar.anchoredPosition.y : 0f; }
        }

        // ------------------------------------------------------------------ 初始化 / 骨架

        public void Initialize(Font font)
        {
            _font = font;
            ResolveReferences();
            EnsureBuilt();
        }

        private void ResolveReferences()
        {
            if (_host == null) _host = FindObjectOfType<ModelHost>();
            if (_expressions == null) _expressions = FindObjectOfType<PetExpressions>();
            if (_idleMotion == null) _idleMotion = FindObjectOfType<PetIdleMotion>();
            if (_presetRunner == null) _presetRunner = FindObjectOfType<PetPresetRunner>();
            if (_interact == null) _interact = FindObjectOfType<PetInteract>();
            if (_bubble == null) _bubble = FindObjectOfType<PetBubble>();
            if (_sleep == null) _sleep = PetSleep.Instance != null ? PetSleep.Instance : FindObjectOfType<PetSleep>();
            if (_idleActions == null) _idleActions = FindObjectOfType<PetIdleActions>();
            if (_chatter == null) _chatter = FindObjectOfType<PetChatter>();
            if (_mouth == null) _mouth = FindObjectOfType<MouthSync>();
            _canvasRoot = transform.parent as RectTransform;
            if (_ownerPanel == null) _ownerPanel = FindObjectOfType<SettingsPanel>();
            if (_font == null && _ownerPanel != null) _font = _ownerPanel.UiFontForChat;

            if (_font == null)
            {
                _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            }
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

            _uiRoot = CreateRect(transform, "ChatUiRoot");
            Stretch(_uiRoot, 0f, 0f, 0f, 0f);

            BuildTopBar();
            BuildModelArea();
            BuildDivider();
            BuildMessageArea();
            BuildInputBar();
            BuildSettingsUi();
            BuildErrorCard();
            BuildInputEditingUi();
            BuildConfirmUi();
            BuildRenameUi();
            _uiRoot.gameObject.SetActive(false);
        }

        private void BuildTopBar()
        {
            _topBar = CreateRect(_uiRoot, "TopBar");
            _topBar.anchorMin = new Vector2(0f, 1f);
            _topBar.anchorMax = new Vector2(1f, 1f);
            _topBar.pivot = new Vector2(0.5f, 1f);
            _topBar.sizeDelta = new Vector2(0f, TopBarHeight);
            _topBar.anchoredPosition = Vector2.zero;
            var topHit = _topBar.gameObject.AddComponent<Image>();
            topHit.color = new Color(0f, 0f, 0f, 0f);
            topHit.raycastTarget = true;

            _titleText = CreateUiText(_topBar, "Title", string.Empty, 40, TextMain, TextAnchor.MiddleLeft);
            _titleText.rectTransform.anchorMin = new Vector2(0f, 1f);
            _titleText.rectTransform.anchorMax = new Vector2(1f, 1f);
            _titleText.rectTransform.pivot = new Vector2(0.5f, 1f);
            _titleText.rectTransform.offsetMin = new Vector2(24f, -124f);
            _titleText.rectTransform.offsetMax = new Vector2(-(20f + 124f + 124f + 16f), 0f);
            _titleText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _titleText.verticalOverflow = VerticalWrapMode.Truncate;
            _titleText.resizeTextForBestFit = true;
            _titleText.resizeTextMinSize = 20;
            _titleText.resizeTextMaxSize = 40;
            _titleOutline = _titleText.gameObject.AddComponent<Outline>();
            _titleOutline.effectColor = new Color(0f, 0f, 0f, 0.55f);
            _titleOutline.effectDistance = new Vector2(2f, -2f);
            _titleOutline.enabled = false;

            _menuButton = CreateUiButton(_topBar, "MenuButton", ChatTexts.MenuGlyph, 44, TopButtonColor);
            _menuButtonImage = _menuButton.GetComponent<Image>();
            var menuRect = _menuButton.GetComponent<RectTransform>();
            menuRect.anchorMin = new Vector2(1f, 1f);
            menuRect.anchorMax = new Vector2(1f, 1f);
            menuRect.pivot = new Vector2(1f, 1f);
            menuRect.sizeDelta = new Vector2(124f, 124f);
            menuRect.anchoredPosition = new Vector2(-(20f + 124f + 16f), 0f);
            _menuButton.onClick.AddListener(OpenSettings);

            _closeButton = CreateUiButton(_topBar, "CloseButton", ChatTexts.CloseGlyph, 40, TopButtonColor);
            _closeButtonImage = _closeButton.GetComponent<Image>();
            var closeRect = _closeButton.GetComponent<RectTransform>();
            closeRect.anchorMin = new Vector2(1f, 1f);
            closeRect.anchorMax = new Vector2(1f, 1f);
            closeRect.pivot = new Vector2(1f, 1f);
            closeRect.sizeDelta = new Vector2(124f, 124f);
            closeRect.anchoredPosition = new Vector2(-20f, 0f);
            _closeButton.onClick.AddListener(Close);
        }

        private void BuildModelArea()
        {
            _modelArea = CreateRect(_uiRoot, "ModelArea");
            _modelArea.anchorMin = new Vector2(0f, 1f);
            _modelArea.anchorMax = new Vector2(1f, 1f);
            _modelArea.pivot = new Vector2(0.5f, 1f);
        }

        private void BuildDivider()
        {
            _divider = CreateRect(_uiRoot, "Divider");
            _divider.anchorMin = new Vector2(0f, 1f);
            _divider.anchorMax = new Vector2(1f, 1f);
            _divider.pivot = new Vector2(0.5f, 0.5f);
            _divider.sizeDelta = new Vector2(0f, DividerHitHeight);
            var hit = _divider.gameObject.AddComponent<Image>();
            hit.color = new Color(0f, 0f, 0f, 0f);
            hit.raycastTarget = true;
            _dividerDrag = _divider.gameObject.AddComponent<ChatDividerDrag>();
            _dividerDrag.Configure(_uiRoot);
            _dividerDrag.DragStart = BeginDividerDrag;
            _dividerDrag.DragDeltaY = DragDividerBy;
            _dividerDrag.DragEnd = EndDividerDrag;
            _dividerDrag.DoubleTap = ResetDivider;

            _dividerTrack = CreateUiImage(_divider, "Track", UiSprites.RoundedRect(10, 2));
            var trackRect = _dividerTrack.rectTransform;
            trackRect.anchorMin = new Vector2(0f, 0.5f);
            trackRect.anchorMax = new Vector2(1f, 0.5f);
            trackRect.pivot = new Vector2(0.5f, 0.5f);
            trackRect.sizeDelta = new Vector2(-72f, 10f);
            trackRect.anchoredPosition = Vector2.zero;
            _dividerTrack.color = new Color(0.70f, 0.82f, 1f, 0.42f);

            _dividerGrip = CreateUiImage(_divider, "Grip", UiSprites.RoundedRect(12, 2));
            var gripRect = _dividerGrip.rectTransform;
            gripRect.anchorMin = new Vector2(0.5f, 0.5f);
            gripRect.anchorMax = new Vector2(0.5f, 0.5f);
            gripRect.pivot = new Vector2(0.5f, 0.5f);
            gripRect.sizeDelta = new Vector2(220f, 16f);
            gripRect.anchoredPosition = Vector2.zero;
            _dividerGrip.color = new Color(0.88f, 0.93f, 1f, 0.80f);
        }

        private void BuildMessageArea()
        {
            _messageAreaBg = CreateUiImage(_uiRoot, "MessageCard", UiSprites.RoundedRect(64, 2));
            _messageAreaBg.type = Image.Type.Sliced;
            _messageAreaBg.color = MessageCardColor;
            _messageAreaBg.raycastTarget = false;
            _messageCardOutline = CreateUiImage(_uiRoot, "MessageCardOutline", UiSprites.RoundedOutline(64, 2));
            _messageCardOutline.type = Image.Type.Sliced;
            _messageCardOutline.color = new Color(1f, 1f, 1f, 0.10f);
            _messageCardOutline.raycastTarget = false;

            _messageScrollGo = CreateRect(_uiRoot, "MessageScroll");
            _messageScroll = _messageScrollGo.gameObject.AddComponent<ScrollRect>();
            _messageScroll.horizontal = false;
            _messageScroll.vertical = true;
            _messageScroll.movementType = ScrollRect.MovementType.Clamped;
            _messageScroll.scrollSensitivity = 36f;
            _messageScroll.inertia = true;

            _messageViewport = CreateRect(_messageScrollGo, "Viewport");
            Stretch(_messageViewport, 0f, 0f, 0f, 0f);
            _messageViewport.gameObject.AddComponent<RectMask2D>();
            var viewportHit = _messageViewport.gameObject.AddComponent<Image>();
            viewportHit.color = new Color(0f, 0f, 0f, 0f);
            viewportHit.raycastTarget = true;
            var viewportCopy = _messageViewport.gameObject.AddComponent<ChatBubbleCopy>();
            viewportCopy.Configure(pos => CopyBubbleAtScreen(pos));

            _messageContent = CreateRect(_messageViewport, "Content");
            _messageContent.anchorMin = new Vector2(0f, 1f);
            _messageContent.anchorMax = new Vector2(1f, 1f);
            _messageContent.pivot = new Vector2(0.5f, 1f);
            _messageContent.anchoredPosition = Vector2.zero;
            _messageContent.sizeDelta = Vector2.zero;

            var layout = _messageContent.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 16f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            layout.childAlignment = TextAnchor.UpperCenter;
            layout.padding = new RectOffset(24, 24, 18, 18);

            var fitter = _messageContent.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            _messageScroll.viewport = _messageViewport;
            _messageScroll.content = _messageContent;
        }

        private void BuildInputBar()
        {
            _inputBar = CreateRect(_uiRoot, "InputBar");
            _inputBar.anchorMin = new Vector2(0f, 0f);
            _inputBar.anchorMax = new Vector2(1f, 0f);
            _inputBar.pivot = new Vector2(0.5f, 0f);
            _inputBar.sizeDelta = new Vector2(-48f, InputBarHeight);
            _inputBar.anchoredPosition = new Vector2(0f, 20f);
            var barImage = _inputBar.gameObject.AddComponent<Image>();
            barImage.sprite = UiSprites.RoundedRect(40, 2);
            barImage.type = Image.Type.Sliced;
            barImage.color = InputBarColor;
            barImage.raycastTarget = true;

            // 真实 InputField 只保留底部窄条：Android 原生隐藏输入窗会盖住其顶部到键盘之间的整条区域，
            // 缩到左下角后发送按钮中心不再被原生输入窗吞掉；视觉输入框/文本/占位由子节点向上延伸。
            var fieldGo = CreateRect(_inputBar, "InputField");
            fieldGo.anchorMin = new Vector2(0f, 0f);
            fieldGo.anchorMax = new Vector2(1f, 0f);
            fieldGo.pivot = new Vector2(0.5f, 0f);
            fieldGo.offsetMin = new Vector2(16f, 16f);
            fieldGo.offsetMax = new Vector2(-(16f + 144f + 12f), 24f);
            var fieldBg = fieldGo.gameObject.AddComponent<Image>();
            fieldBg.color = new Color(0f, 0f, 0f, 0f);
            fieldBg.raycastTarget = false;

            var fieldVisualGo = CreateRect(fieldGo, "Bg");
            fieldVisualGo.anchorMin = new Vector2(0f, 0f);
            fieldVisualGo.anchorMax = new Vector2(1f, 1f);
            fieldVisualGo.offsetMin = new Vector2(0f, 0f);
            fieldVisualGo.offsetMax = new Vector2(0f, 92f);
            var fieldVisual = fieldVisualGo.gameObject.AddComponent<Image>();
            fieldVisual.sprite = UiSprites.RoundedRect(30, 2);
            fieldVisual.type = Image.Type.Sliced;
            fieldVisual.color = InputFieldColor;
            fieldVisual.raycastTarget = true;
            var fieldTouch = fieldVisualGo.gameObject.AddComponent<ChatInputTouchHandler>();
            fieldTouch.Configure(HandleInputPointerDown, HandleInputPointerDrag,
                HandleInputPointerUp, ShowInputContextMenu);

            var fieldText = CreateUiText(fieldGo, "Text", string.Empty, 34, TextMain, TextAnchor.MiddleLeft);
            fieldText.rectTransform.anchorMin = new Vector2(0f, 0f);
            fieldText.rectTransform.anchorMax = new Vector2(1f, 1f);
            fieldText.rectTransform.offsetMin = new Vector2(24f, 8f);
            fieldText.rectTransform.offsetMax = new Vector2(-24f, 84f);
            fieldText.supportRichText = false;
            fieldText.horizontalOverflow = HorizontalWrapMode.Overflow;
            fieldText.verticalOverflow = VerticalWrapMode.Truncate;

            var placeholder = CreateUiText(fieldGo, "Placeholder", ChatTexts.InputPlaceholder, 32,
                new Color(TextSub.r, TextSub.g, TextSub.b, 0.70f), TextAnchor.MiddleLeft);
            placeholder.rectTransform.anchorMin = new Vector2(0f, 0f);
            placeholder.rectTransform.anchorMax = new Vector2(1f, 1f);
            placeholder.rectTransform.offsetMin = new Vector2(24f, 8f);
            placeholder.rectTransform.offsetMax = new Vector2(-24f, 84f);
            placeholder.supportRichText = false;
            placeholder.horizontalOverflow = HorizontalWrapMode.Overflow;
            placeholder.verticalOverflow = VerticalWrapMode.Truncate;

            _inputField = fieldGo.gameObject.AddComponent<InputField>();
            _inputField.targetGraphic = fieldBg;
            _inputField.textComponent = fieldText;
            _inputField.placeholder = placeholder;
            _inputField.contentType = InputField.ContentType.Standard;
            _inputField.lineType = InputField.LineType.SingleLine;
            _inputField.shouldHideMobileInput = true;
            _inputField.characterLimit = 2000;
            _inputField.caretColor = TextMain;
            _inputField.selectionColor = new Color(0.29f, 0.58f, 0.96f, 0.5f);
            _inputField.text = string.Empty;
            _inputField.onSubmit.AddListener(OnInputSubmit);
            _inputField.onEndEdit.AddListener(OnInputEndEdit);

            _sendButton = CreateUiButton(_inputBar, "SendButton", ChatTexts.Send, 34, SendButtonColor);
            var sendRect = _sendButton.GetComponent<RectTransform>();
            sendRect.anchorMin = new Vector2(1f, 0.5f);
            sendRect.anchorMax = new Vector2(1f, 0.5f);
            sendRect.pivot = new Vector2(1f, 0.5f);
            sendRect.sizeDelta = new Vector2(144f, 100f);
            sendRect.anchoredPosition = new Vector2(-16f, 0f);
            _sendButtonImage = _sendButton.GetComponent<Image>();
            _sendButtonText = _sendButton.GetComponentInChildren<Text>();
            var sendPointer = _sendButton.gameObject.AddComponent<ChatSendPointer>();
            sendPointer.Configure(_sendButton, OnSendPointerDown);
            UpdateSendEnabled();
        }

        // ------------------------------------------------------------------ 打开 / 关闭

        public void Open()
        {
            if (_open) return;
            // 剧情与聊天互斥：聊天打开前若仍在剧情模式则先退出剧情
            if (PetModeGuard.IsActive && PetModeGuard.ActiveKind == PetModeGuardKind.Story)
            {
                StoryFlow.ExitStory();
                return;
            }

            if (PetModeGuard.IsActive && PetModeGuard.ActiveKind == PetModeGuardKind.Multi)
            {
                StoryFlow.ExitStory();
                return;
            }

            Initialize(_font);
            ResolveReferences();
            _modelId = _host != null ? (_host.CurrentId ?? string.Empty) : string.Empty;
            _modelConfig = ChatConfigStore.LoadModelConfig(_modelId);
            _splitRatio = ChatConfigStore.ClampSplitRatio(_modelConfig.splitRatio);
            _currentSessionId = ChatConfigStore.CurrentSessionId(_modelId);
            _inputDraft = _inputField != null ? (_inputField.text ?? string.Empty) : string.Empty;
            _history.Clear();
            _history.AddRange(ChatConfigStore.LoadHistory(_modelId));
            if (_history.Count == 0)
            {
                var greeting = _modelConfig.persona != null ? _modelConfig.persona.greeting : string.Empty;
                if (!string.IsNullOrWhiteSpace(greeting))
                {
                    var message = new ChatMessage("assistant", greeting.Trim());
                    _history.Add(message);
                    ChatConfigStore.SaveHistory(_modelId, _history);
                }
            }

            _pageCount = 1;
            _characterName = PromptBuilder.ResolveName(_modelConfig.persona, FallbackDisplayName());
            if (_titleText != null)
            {
                _titleText.text = _characterName;
            }

            PetModeGuard.EndActiveIdlePreset("chat");
            PetModeGuard.Enter(PetModeGuardKind.Chat);
            CloseSettingsInternal(false);
            CancelPendingFetch();
            if (_ownerPanel != null) _ownerPanel.SetMainUiHiddenForChat(true);
            _uiRoot.gameObject.SetActive(true);
            _open = true;
            ChatSessionState.SetActive(true);
            if (_sleep != null)
            {
                _sleep.ForceAwakeForChat();
            }

            if (_bubble != null)
            {
                _bubble.HideImmediate();
            }

            if (_mouth != null)
            {
                _mouth.Stop();
            }

            if (_expressions != null)
            {
                _expressions.ClearAutoExpression(true);
                _expressions.LogDiagnostics("chat.open");
            }

            HideStatusWidget();
            UpdateSendEnabled();
            ApplyChatBackgroundForOpen();
            ApplyLayout(true);
            RenderMessages(true);
            RefreshSessionsList();
            Debug.Log("CI_CHAT open model=[" + _modelId + "] session=" + _currentSessionId
                + " history=" + _history.Count
                + " ratio=" + _splitRatio.ToString("F2"));
        }

        public void Close()
        {
            if (!_open) return;
            CancelActiveRequest(true);
            CancelPendingFetch();
            CloseSettingsInternal(false);
            CloseConfirmCard();
            CloseErrorCard();
            HideInputContextMenu();
            HideToast();
            BlurFocusedInputs();
            StopChatVisualEffects();
            if (_mouth != null)
            {
                _mouth.Stop();
            }

            ReleaseChatBackgroundTexture();
            if (_uiRoot != null)
            {
                _uiRoot.gameObject.SetActive(false);
            }

            _open = false;
            ChatSessionState.SetActive(false);
            PetModeGuard.Exit(PetModeGuardKind.Chat);
            RestoreStatusWidget();
            if (_ownerPanel != null) _ownerPanel.SetMainUiHiddenForChat(false);
            if (_sleep != null)
            {
                _sleep.NoteInteraction();
            }

            Debug.Log("CI_CHAT close");
        }

        private void HideStatusWidget()
        {
            if (_statusWidget != null) return;
            var go = GameObject.Find("StatusWidget");
            if (go == null) go = GameObject.Find("PetStatusWidget");
            if (go == null) return;
            _statusWidget = go;
            _statusWidgetWasActive = go.activeSelf;
            if (_statusWidgetWasActive)
            {
                go.SetActive(false);
            }

            Debug.Log("CI_CHAT statusWidget hidden");
        }

        private void RestoreStatusWidget()
        {
            if (_statusWidget == null) return;
            if (_statusWidgetWasActive)
            {
                _statusWidget.SetActive(true);
            }

            _statusWidget = null;
            _statusWidgetWasActive = false;
            Debug.Log("CI_CHAT statusWidget restored");
        }

        private void StopChatVisualEffects()
        {
            if (_chatPresetActive && _presetRunner != null)
            {
                _presetRunner.EndImmediate("chatClose");
            }

            _chatPresetActive = false;

            if (_expressions != null)
            {
                _expressions.ClearAutoExpression(true);
                _expressions.LogDiagnostics("chat.close");
            }


            if (!string.IsNullOrEmpty(_chatActionName) && _idleMotion != null
                && _idleMotion.IsAutoIdleAction && _idleMotion.CurrentAction == _chatActionName)
            {
                _idleMotion.PlayIdle();
            }

            _chatActionName = string.Empty;
        }

        private void OnDestroy()
        {
            CancelActiveRequest(false);
            CancelPendingFetch();
            CloseConfirmCard();
            CloseRenameDialog();
            CloseErrorCard();
            ReleaseChatBackgroundTexture();
            DestroyBackgroundGradient();
            PetModeGuard.Exit(PetModeGuardKind.Chat);
            if (_ownerPanel != null) _ownerPanel.SetMainUiHiddenForChat(false);
            if (_open)
            {
                _open = false;
                ChatSessionState.SetActive(false);
            }
        }

        private string FallbackDisplayName()
        {
            if (_host == null)
            {
                return ChatTexts.DefaultName;
            }

            var display = (_host.CurrentDisplayName ?? string.Empty).Trim();
            if (display.Length > 0 && display != "无模型" && display != "内置模型")
            {
                return display;
            }

            var id = (_host.CurrentId ?? string.Empty).Trim();
            return id.Length > 0 ? id : ChatTexts.DefaultName;
        }

        // ------------------------------------------------------------------ 发送 / 取消 / 应用结果

        private ChatRequestContext BuildRequestContext()
        {
            var expressions = new List<string>();
            if (_expressions != null)
            {
                for (var i = 0; i < _expressions.Count; i++)
                {
                    expressions.Add(_expressions.NameAt(i));
                }
            }

            var actions = new List<string>();
            if (_idleMotion != null)
            {
                for (var i = 0; i < _idleMotion.ActionCount; i++)
                {
                    actions.Add(_idleMotion.ActionNameAt(i));
                }
            }

            var presets = new List<CustomPreset>();
            var settings = SettingsStore.Current;
            if (settings != null && settings.customPresets != null)
            {
                presets.AddRange(settings.customPresets);
            }

            return new ChatRequestContext
            {
                ModelId = _modelId,
                FallbackName = FallbackDisplayName(),
                ExpressionNames = expressions,
                ActionNames = actions,
                Presets = presets,
                MouthRate = settings != null ? settings.mouthRate : 4.5f,
                TalkFixedOn = settings != null && settings.talkFixedOn,
                TalkFixedSec = settings != null ? settings.talkFixedSec : SpeechTiming.TalkFixedDefaultSec
            };
        }

        private void FocusChatInput()
        {
            if (_inputField == null) return;
            if (EventSystem.current != null)
            {
                EventSystem.current.SetSelectedGameObject(_inputField.gameObject);
            }

            _inputField.ActivateInputField();
            _inputField.Select();
        }

        private void OnSendPointerDown()
        {
            if (!_open) return;
            if (_sendButton != null && !_sendButton.interactable) return;
            SendCurrentInput();
        }

        private void OnSendClicked()
        {
            if (!_open || _pendingStart != null) return;
            SendCurrentInput();
        }

        private void OnInputEndEdit(string value)
        {
            HideInputContextMenu();
            if (!_open || _inputField == null) return;
            if (string.IsNullOrEmpty(_inputField.text) && !string.IsNullOrEmpty(_inputDraft))
            {
                _inputField.SetTextWithoutNotify(_inputDraft);
                UpdateSendEnabled();
            }
        }

        private void OnInputSubmit(string value)
        {
            if (!_open || _pendingStart != null) return;
            if (IsImeComposing())
            {
                Debug.Log("CI_CHAT ime compose skip submit");
                return;
            }

            SendCurrentInput();
        }

        private string GetInputTextWithComposition()
        {
            var text = _inputField != null ? (_inputField.text ?? string.Empty) : string.Empty;
            if (_inputField == null || !_inputField.isFocused) return text;
            string composition = string.Empty;
            try
            {
                composition = Input.compositionString ?? string.Empty;
            }
            catch (Exception)
            {
                // 某些平台读取组合串不可用，按无组合处理
                return text;
            }

            if (composition.Length == 0) return text;
            var caret = Mathf.Clamp(_inputField.caretPosition, 0, text.Length);
            return ComposeInputText(text, caret, composition);
        }

        public static string ComposeInputText(string text, int caret, string composition)
        {
            text = text ?? string.Empty;
            composition = composition ?? string.Empty;
            if (composition.Length == 0) return text;
            caret = Mathf.Clamp(caret, 0, text.Length);
            if (caret + composition.Length <= text.Length
                && string.Equals(text.Substring(caret, composition.Length), composition,
                    StringComparison.Ordinal))
            {
                return text;
            }

            if (text.EndsWith(composition, StringComparison.Ordinal))
            {
                return text;
            }

            return text.Insert(caret, composition);
        }

        public void SendCurrentInput()
        {
            if (!_open || _pendingStart != null) return;
            var fieldText = _inputField != null ? (_inputField.text ?? string.Empty) : string.Empty;
            var text = GetInputTextWithComposition();
            if (text.Trim().Length == 0)
            {
                Debug.Log("CI_CHAT send skip empty fieldLen=" + fieldText.Length);
                return;
            }

            var start = _service.StartSend(text, BuildRequestContext());
            if (!start.Accepted)
            {
                var immediate = start.ImmediateOutcome;
                if (immediate != null && immediate.Status == ChatSendStatus.Error)
                {
                    ReconcileHistoryWithStore(true, true);
                    ShowErrorCard(ChatTexts.SendErrorTitle, immediate.Error);
                    Debug.Log("CI_CHAT send error=[" + immediate.Error + "]");
                }

                return;
            }

            _pendingStart = start;
            _inputDraft = string.Empty;
            HideInputContextMenu();
            _inputField.SetTextWithoutNotify(string.Empty);
            _inputField.DeactivateInputField();
            _pendingCts = new CancellationTokenSource();
            _pendingTask = _service.RequestAsync(start, _pendingCts.Token);
            UpdateSendEnabled();
            UpdateSessionRenameButtons();
            ReconcileHistoryWithStore(true, true);
            EnsureTypingRowIncremental(true);
            Debug.Log("CI_CHAT send start model=[" + start.ModelId + "] len=" + start.UserText.Length);
        }

        public bool CancelActiveRequest(bool restoreDraft)
        {
            if (_pendingStart == null)
            {
                return false;
            }

            var start = _pendingStart;
            var draft = start.UserText;
            var task = _pendingTask;
            var cts = _pendingCts;
            _pendingStart = null;
            _pendingTask = null;
            _pendingCts = null;
            UpdateSessionRenameButtons();
            if (cts != null)
            {
                try
                {
                    cts.Cancel();
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[ChatPanel] 取消请求失败：" + e.Message);
                }
            }

            _service.CancelSend(start);
            if (restoreDraft && !string.IsNullOrWhiteSpace(draft))
            {
                RestoreInputDraft(draft);
            }

            UpdateSendEnabled();
            RemoveTypingRowIncremental();
            if (_open)
            {
                ReconcileHistoryWithStore(false, true);
            }
            else
            {
                SyncHistoryFromStore();
            }

            Debug.Log("CI_CHAT cancel");
            return true;
        }

        private void RestoreInputDraft(string draft)
        {
            if (_inputField == null || string.IsNullOrEmpty(draft))
            {
                return;
            }

            if (!string.IsNullOrWhiteSpace(_inputField.text))
            {
                return;
            }

            _inputField.SetTextWithoutNotify(draft);
            var caret = _inputField.caretPosition;
            _inputField.caretPosition = Mathf.Clamp(caret, 0, draft.Length);
        }

        private void SyncHistoryFromStore()
        {
            _history.Clear();
            _history.AddRange(ChatConfigStore.LoadHistory(_modelId));
        }

        private void UpdateSendEnabled()
        {
            var enabled = _open && _pendingStart == null;
            if (_sendButton != null)
            {
                _sendButton.interactable = enabled;
            }

            if (_sendButtonImage != null)
            {
                _sendButtonImage.color = enabled ? SendButtonColor : SendButtonDisabledColor;
            }

            if (_sendButtonText != null)
            {
                _sendButtonText.color = enabled ? Color.white : new Color(1f, 1f, 1f, 0.55f);
            }
        }

        private void Update()
        {
            if (!_open)
            {
                return;
            }

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                HandleBack();
            }

            UpdateInputEditingState();
            if (_inputField != null && _inputField.isFocused)
            {
                _inputDraft = GetInputTextWithComposition();
            }

            if (_pendingTask != null && _pendingTask.IsCompleted)
            {
                ProcessPendingChat();
            }

            if (IsSettingsOpen)
            {
                if (_apiKeyState != null) _apiKeyState.SyncFocus();
                if (_fetchTask != null && _fetchTask.IsCompleted)
                {
                    ProcessPendingFetch();
                }

                UpdateSessionRenameButtons();
            }

            if (IsRenameDialogOpen && _renameSelectAllPending && _renameInput != null
                && _renameInput.isFocused)
            {
                SelectAllRenameInput();
                _renameSelectAllPending = false;
                Debug.Log("CI_CHAT session rename selectAll anchor="
                    + _renameInput.selectionAnchorPosition + " focus="
                    + _renameInput.selectionFocusPosition + " caret=" + _renameInput.caretPosition);
            }

            var rootSize = _uiRoot != null ? _uiRoot.rect.size : Vector2.zero;
            var keyboard = EffectiveKeyboardHeight(rootSize.y > 1f ? rootSize.y : 1920f);
            if (_layoutDirty || rootSize != _lastRootSize || Mathf.Abs(keyboard - _lastKeyboardInset) > 0.5f)
            {
                ApplyLayout(false);
            }
        }

        private void ProcessPendingChat()
        {
            if (_pendingStart == null || _pendingTask == null)
            {
                return;
            }

            if (!_pendingTask.IsCompleted)
            {
                return;
            }

            var start = _pendingStart;
            var task = _pendingTask;
            var cts = _pendingCts;
            _pendingStart = null;
            _pendingTask = null;
            _pendingCts = null;
            UpdateSessionRenameButtons();
            LlmChatResult result;
            if (task.IsFaulted)
            {
                var ex = task.Exception != null ? task.Exception.GetBaseException() : null;
                result = LlmChatResult.Fail(ex != null
                    ? LlmClient.ScrubSecret(ex.Message, start != null ? start.ApiKey : string.Empty)
                    : ChatTexts.UnknownError);
            }
            else if (task.IsCanceled)
            {
                result = LlmChatResult.Cancel();
            }
            else
            {
                result = task.Result;
            }

            if (cts != null)
            {
                try
                {
                    cts.Dispose();
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[ChatPanel] 释放取消令牌失败：" + e.Message);
                }
            }

            if (start.Cancelled)
            {
                UpdateSendEnabled();
                RemoveTypingRowIncremental();
                ReconcileHistoryWithStore(false, true);
                return;
            }

            var outcome = _service.CompleteSend(start, result ?? LlmChatResult.Fail(ChatTexts.UnknownError));
            ApplyOutcome(outcome);
        }

        private void ApplyOutcome(ChatSendOutcome outcome)
        {
            if (outcome == null) return;
            UpdateSendEnabled();
            RemoveTypingRowIncremental();
            ReconcileHistoryWithStore(false, true);
            if (outcome.Status == ChatSendStatus.Ok)
            {
                if (_mouth != null && outcome.TalkingMs > 0)
                {
                    _mouth.Speak(outcome.CleanReply, outcome.TalkingMs / 1000f);
                }

                if (outcome.ExprControl)
                {
                    ExecuteChatActions(outcome);
                }

                Debug.Log("CI_CHAT reply ok len=" + (outcome.CleanReply ?? string.Empty).Length
                    + " talkingMs=" + outcome.TalkingMs
                    + " actions=" + (outcome.Parsed != null ? outcome.Parsed.Matches.Count : 0)
                    + " presets=" + (outcome.Parsed != null ? outcome.Parsed.PresetTokens.Count : 0));
            }
            else if (outcome.Status == ChatSendStatus.Error)
            {
                if (outcome.RestoreDraft)
                {
                    RestoreInputDraft(outcome.UserText);
                }

                var errHistory = ChatConfigStore.LoadHistory(_modelId);
                var lastErr = errHistory.Count > 0 ? errHistory[errHistory.Count - 1] : null;
                var expectedStored = outcome.StoredText ?? string.Empty;
                if (expectedStored.Length == 0 || lastErr == null || lastErr.role != "assistant"
                    || !string.Equals(lastErr.content, expectedStored, StringComparison.Ordinal))
                {
                    ShowErrorCard(ChatTexts.SendErrorTitle,
                        !string.IsNullOrEmpty(outcome.Error) ? outcome.Error : ChatTexts.HistorySaveFailed);
                }

                Debug.Log("CI_CHAT reply error=[" + outcome.Error + "]");
            }
            else if (outcome.Status == ChatSendStatus.Cancelled)
            {
                if (outcome.RestoreDraft)
                {
                    RestoreInputDraft(outcome.UserText);
                }

                Debug.Log("CI_CHAT cancelled");
            }
        }

        private void ExecuteChatActions(ChatSendOutcome outcome)
        {
            var currentId = _host != null ? (_host.CurrentId ?? string.Empty) : string.Empty;
            if (!string.Equals(currentId ?? string.Empty, outcome.ModelId ?? string.Empty, StringComparison.Ordinal))
            {
                Debug.Log("CI_CHAT action skip modelMismatch current=[" + currentId + "] reply=["
                    + outcome.ModelId + "]");
                return;
            }

            var parsed = outcome.Parsed;
            if (parsed != null)
            {
                var tokens = ActionTokenParser.ExtractTokens(outcome.RawReply);
                Debug.Log("CI_CHAT tokens=[" + string.Join(",", tokens) + "] matched="
                    + parsed.Matches.Count + " unknown=[" + string.Join(",", parsed.Unknown) + "]");
                for (var i = 0; i < parsed.Matches.Count; i++)
                {
                    var match = parsed.Matches[i];
                    if (match == null || match.Entry == null) continue;
                    try
                    {
                        if (match.Entry.Kind == AiLabelKind.Expression)
                        {
                            if (_expressions != null && _expressions.Count > 0)
                            {
                                _expressions.Flash(match.Entry.Name, ActionFlashSeconds);
                                _expressions.LogDiagnostics("chat.flash:" + match.Entry.Name);
                                Debug.Log("CI_CHAT action kind=Expression name=[" + match.Entry.Name + "] ok=True");
                            }
                        }
                        else if (match.Entry.Kind == AiLabelKind.Action)
                        {
                            if (_idleMotion != null && _idleMotion.HasAction(match.Entry.Name))
                            {
                                var ok = _idleMotion.PlayAutoAction(match.Entry.Name, ActionMotionHoldSeconds);
                                if (ok) _chatActionName = match.Entry.Name;
                                Debug.Log("CI_CHAT action kind=Action name=[" + match.Entry.Name + "] ok=" + ok);
                            }
                        }
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning("[ChatPanel] 执行聊天动作失败：" + match.Entry.Name + " " + e.Message);
                    }
                }

                for (var i = 0; i < parsed.PresetTokens.Count; i++)
                {
                    try
                    {
                        ExecutePresetToken(parsed.PresetTokens[i], outcome.ModelId);
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning("[ChatPanel] 执行聊天预设失败：" + parsed.PresetTokens[i] + " " + e.Message);
                    }
                }
            }
        }

        private static string PresetNameFromToken(string content)
        {
            var trimmed = (content ?? string.Empty).Trim();
            if (trimmed.StartsWith("预设:", StringComparison.Ordinal))
            {
                return trimmed.Substring(3).Trim();
            }

            if (trimmed.StartsWith("预设：", StringComparison.Ordinal))
            {
                return trimmed.Substring(3).Trim();
            }

            return string.Empty;
        }

        private void ExecutePresetToken(string tokenContent, string modelId)
        {
            var name = PresetNameFromToken(tokenContent);
            if (name.Length == 0)
            {
                Debug.Log("CI_CHAT preset skip empty");
                return;
            }

            CustomPreset match = null;
            var settings = SettingsStore.Current;
            if (settings != null && settings.customPresets != null)
            {
                var key = modelId ?? string.Empty;
                for (var i = 0; i < settings.customPresets.Count; i++)
                {
                    var preset = settings.customPresets[i];
                    if (preset == null) continue;
                    if (!string.Equals(preset.modelId ?? string.Empty, key, StringComparison.Ordinal)) continue;
                    if (!string.Equals((preset.name ?? string.Empty).Trim(), name, StringComparison.Ordinal)) continue;
                    match = preset;
                    break;
                }
            }

            if (match == null || _presetRunner == null)
            {
                Debug.Log("CI_CHAT preset skip notFound name=[" + name + "]");
                return;
            }

            var copy = CopyPresetForChat(match);
            var ok = _presetRunner.Apply(copy);
            if (ok)
            {
                _chatPresetActive = true;
            }

            Debug.Log("CI_CHAT preset name=[" + name + "] ok=" + ok);
        }

        private static CustomPreset CopyPresetForChat(CustomPreset preset)
        {
            var copy = new CustomPreset
            {
                id = preset.id ?? string.Empty,
                name = preset.name ?? string.Empty,
                modelId = preset.modelId ?? string.Empty,
                motionName = preset.motionName ?? string.Empty,
                duration = preset.duration > 0f ? preset.duration : CustomPresetCatalog.IdleManualDuration,
                fade = preset.fade,
                createdAt = preset.createdAt,
                idleEnabled = preset.idleEnabled,
                expressionNames = new List<string>(),
                @params = new List<CustomPresetParam>()
            };
            if (preset.expressionNames != null)
            {
                copy.expressionNames.AddRange(preset.expressionNames);
            }

            if (preset.@params != null)
            {
                for (var i = 0; i < preset.@params.Count; i++)
                {
                    var p = preset.@params[i];
                    if (p != null)
                    {
                        copy.@params.Add(new CustomPresetParam { id = p.id, value = p.value });
                    }
                }
            }

            return copy;
        }

        // ------------------------------------------------------------------ 布局 / 分区线

        private bool IsImeComposing()
        {
            if (_imeComposingForTest) return true;
            try
            {
                return !string.IsNullOrEmpty(Input.compositionString);
            }
            catch (Exception)
            {
                // 某些平台读取输入法组合串不可用，按未组合处理
                return false;
            }
        }

        private float ComputeSafeTop(float rootH)
        {
            if (_safeTopForTest >= 0f) return Mathf.Clamp(_safeTopForTest, 0f, rootH * 0.2f);
            if (Screen.height <= 0) return 0f;
            var area = Screen.safeArea;
            if (area.height <= 0) return 0f;
            var px = Mathf.Max(0f, Screen.height - area.yMax);
            _safeTopPx = px;
            return Mathf.Clamp(px / Screen.height * rootH, 0f, rootH * 0.2f);
        }

        private float ComputeSafeBottom(float rootH)
        {
            if (_safeBottomForTest >= 0f) return Mathf.Clamp(_safeBottomForTest, 0f, rootH * 0.2f);
            if (Screen.height <= 0) return 0f;
            var area = Screen.safeArea;
            if (area.height <= 0) return 0f;
            return Mathf.Clamp(area.yMin / Screen.height * rootH, 0f, rootH * 0.15f);
        }

        private float ComputeSafeLeft(float rootW)
        {
            if (_safeLeftForTest >= 0f) return Mathf.Clamp(_safeLeftForTest, 0f, rootW * 0.2f);
            if (Screen.width <= 0) return 0f;
            var area = Screen.safeArea;
            if (area.width <= 0) return 0f;
            return Mathf.Clamp(area.xMin / Screen.width * rootW, 0f, rootW * 0.2f);
        }

        private float ComputeSafeRight(float rootW)
        {
            if (_safeRightForTest >= 0f) return Mathf.Clamp(_safeRightForTest, 0f, rootW * 0.2f);
            if (Screen.width <= 0) return 0f;
            var area = Screen.safeArea;
            if (area.width <= 0) return 0f;
            return Mathf.Clamp((Screen.width - area.xMax) / Screen.width * rootW, 0f, rootW * 0.2f);
        }

        private bool AnyInputFocused()
        {
            foreach (var field in AllInputFields())
            {
                if (field != null && field.isFocused) return true;
            }

            return false;
        }

        private float RuntimeKeyboardHeight(float rootH)
        {
            var now = Time.unscaledTime;
            var probeWanted = TouchScreenKeyboard.visible || _imeHeightPx > 0.5f || AnyInputFocused();
            if (now >= _nextImeProbeAt && probeWanted)
            {
                _nextImeProbeAt = now + 0.12f;
                var before = _imeHeightPx;
                var px = AndroidImeHeightPixels();
                if (px < 0f)
                {
                    var area = TouchScreenKeyboard.area;
                    px = area.height > 1f ? area.height : 0f;
                }

                _imeHeightPx = px > 0.5f ? px : 0f;
                if (Mathf.Abs(_imeHeightPx - before) > 0.5f)
                {
                    Debug.Log("CI_CHAT ime px=" + _imeHeightPx.ToString("F0")
                        + " visible=" + TouchScreenKeyboard.visible
                        + " focused=" + AnyInputFocused()
                        + " screen=" + Screen.width + "x" + Screen.height);
                }
            }

            if (_imeHeightPx > 1f && Screen.height > 0)
            {
                return Mathf.Clamp(_imeHeightPx * (rootH / Screen.height), 0f, rootH * 0.6f);
            }

            return 0f;
        }

        /// <summary>Android 11+ 从 WindowInsets.Type.ime() 读取输入法高度像素；不可用返回 -1。</summary>
        private float AndroidImeHeightPixels()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var version = new AndroidJavaClass("android.os.Build$VERSION"))
                {
                    var sdk = version.GetStatic<int>("SDK_INT");
                    if (sdk < 30)
                    {
                        return -1f;
                    }
                }

                using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var window = activity.Call<AndroidJavaObject>("getWindow"))
                using (var decor = window.Call<AndroidJavaObject>("getDecorView"))
                using (var insets = decor.Call<AndroidJavaObject>("getRootWindowInsets"))
                {
                    if (insets == null)
                    {
                        return -1f;
                    }

                    using (var type = new AndroidJavaClass("android.view.WindowInsets$Type"))
                    {
                        var imeType = type.CallStatic<int>("ime");
                        using (var imeInsets = insets.Call<AndroidJavaObject>("getInsets", imeType))
                        {
                            if (imeInsets == null)
                            {
                                return 0f;
                            }

                            return imeInsets.Get<int>("bottom");
                        }
                    }
                }
            }
            catch (Exception e)
            {
                if (!_imeWarned)
                {
                    _imeWarned = true;
                    Debug.LogWarning("[ChatPanel] 读取输入法高度失败：" + e.Message);
                }

                return -1f;
            }
#else
            return -1f;
#endif
        }

        private float EffectiveKeyboardHeight(float rootH)
        {
            if (_keyboardInsetForTest >= 0f)
            {
                return Mathf.Clamp(_keyboardInsetForTest, 0f, rootH * 0.6f);
            }

            return RuntimeKeyboardHeight(rootH);
        }

        private float CurrentAvailableHeight()
        {
            var rootH = _uiRoot != null && _uiRoot.rect.height > 1f ? _uiRoot.rect.height : 1920f;
            var safeTop = ComputeSafeTop(rootH);
            var keyboard = EffectiveKeyboardHeight(rootH);
            return Mathf.Max(260f, rootH - TopBarHeight - safeTop - keyboard);
        }

        private void ApplyLayout(bool force)
        {
            if (_uiRoot == null) return;
            var stickBeforeLayout = _stickToBottom && IsNearBottom(40f);
            Canvas.ForceUpdateCanvases();
            var size = _uiRoot.rect.size;
            if (size.x < 10f || size.y < 10f)
            {
                size = new Vector2(1080f, 1920f);
            }

            var rootW = size.x;
            var rootH = size.y;
            var safeTop = ComputeSafeTop(rootH);
            var safeBottom = ComputeSafeBottom(rootH);
            var safeLeft = ComputeSafeLeft(rootW);
            var safeRight = ComputeSafeRight(rootW);
            var keyboard = EffectiveKeyboardHeight(rootH);
            // Android 隐藏原生输入窗固定在键盘上方约 127px 高、整屏宽，发送按钮需整体抬到它上方
            var keyboardNativeGap = keyboard > 0.5f
                ? Mathf.Clamp(rootH * 0.06f, 120f, 170f)
                : 0f;
            var topH = TopBarHeight + safeTop;
            var available = Mathf.Max(260f, rootH - topH - keyboard);
            _splitRatio = ChatConfigStore.ClampSplitRatio(_splitRatio);
            var modelH = available * _splitRatio;
            var minViewport = 120f;
            var nonModelReserved = InputBarHeight + safeBottom + 24f + 20f + keyboardNativeGap;
            var maxModelH = available - nonModelReserved - minViewport;
            if (modelH > maxModelH)
            {
                modelH = Mathf.Max(available * 0.15f, maxModelH);
            }

            if (_topBar != null)
            {
                _topBar.anchoredPosition = new Vector2(0f, -safeTop);
            }

            if (_titleText != null)
            {
                _titleText.rectTransform.offsetMin = new Vector2(24f + safeLeft, -124f);
                _titleText.rectTransform.offsetMax = new Vector2(
                    -(20f + safeRight + 124f + 124f + 16f), 0f);
            }

            if (_menuButton != null)
            {
                _menuButton.GetComponent<RectTransform>().anchoredPosition =
                    new Vector2(-(20f + safeRight + 124f + 16f), 0f);
            }

            if (_closeButton != null)
            {
                _closeButton.GetComponent<RectTransform>().anchoredPosition =
                    new Vector2(-(20f + safeRight), 0f);
            }

            if (Mathf.Abs(safeTop - _lastTopInset) > 0.5f)
            {
                _lastTopInset = safeTop;
                Debug.Log("CI_CHAT topbar inset=" + safeTop.ToString("F0")
                    + " safeAreaTopPx=" + _safeTopPx.ToString("F0")
                    + " screen=" + Screen.width + "x" + Screen.height);
            }

            if (_modelArea != null)
            {
                _modelArea.anchoredPosition = new Vector2(0f, -topH);
                _modelArea.sizeDelta = new Vector2(0f, Mathf.Max(1f, modelH));
            }

            var boundaryFromTop = topH + modelH;
            LayoutChatBackground();
            if (_divider != null)
            {
                _divider.anchoredPosition = new Vector2(0f, -boundaryFromTop);
                _divider.sizeDelta = new Vector2(0f, DividerHitHeight);
            }

            var inputBottom = safeBottom + keyboard + 20f + keyboardNativeGap;
            if (_inputBar != null)
            {
                _inputBar.anchoredPosition = new Vector2(0f, inputBottom);
                _inputBar.sizeDelta = new Vector2(-48f, InputBarHeight);
            }

            var cardMarginLeft = 16f + safeLeft;
            var cardMarginRight = 16f + safeRight;
            var cardTop = boundaryFromTop + 10f;
            if (_messageAreaBg != null)
            {
                _messageAreaBg.rectTransform.anchorMin = Vector2.zero;
                _messageAreaBg.rectTransform.anchorMax = Vector2.one;
                // 底边伸出屏幕外，只露出顶部大圆角
                _messageAreaBg.rectTransform.offsetMin = new Vector2(cardMarginLeft, -72f);
                _messageAreaBg.rectTransform.offsetMax = new Vector2(-cardMarginRight, -cardTop);
            }

            if (_messageCardOutline != null)
            {
                _messageCardOutline.rectTransform.anchorMin = Vector2.zero;
                _messageCardOutline.rectTransform.anchorMax = Vector2.one;
                _messageCardOutline.rectTransform.offsetMin = new Vector2(cardMarginLeft, -72f);
                _messageCardOutline.rectTransform.offsetMax = new Vector2(-cardMarginRight, -cardTop);
            }

            var msgTop = cardTop + 16f;
            var msgBottom = inputBottom + InputBarHeight + 12f;
            if (_messageScrollGo != null)
            {
                _messageScrollGo.anchorMin = Vector2.zero;
                _messageScrollGo.anchorMax = Vector2.one;
                _messageScrollGo.offsetMin = new Vector2(cardMarginLeft + 8f, msgBottom);
                _messageScrollGo.offsetMax = new Vector2(-(cardMarginRight + 8f), -msgTop);
            }

            _lastViewportHeight = Mathf.Max(0f, rootH - msgTop - msgBottom);
            UpdateErrorCardLayout();
            UpdateRenameDialogLayout();
            UpdateInputEditingLayout();
            var keyboardChanged = Mathf.Abs(keyboard - _lastKeyboardInset) > 0.5f
                && _keyboardInsetForTest < 0f;
            _lastRootSize = size;
            _lastKeyboardInset = keyboard;
            _layoutDirty = false;
            _stickToBottom = stickBeforeLayout;
            ClampMessageScroll();
            if (force)
            {
                Canvas.ForceUpdateCanvases();
            }

            if (keyboardChanged)
            {
                Debug.Log("CI_CHAT keyboard height=" + keyboard.ToString("F0")
                    + " canvas viewport=" + _lastViewportHeight.ToString("F0"));
            }
        }

        private void ClampMessageScroll()
        {
            if (_messageContent == null || _messageScroll == null)
            {
                return;
            }

            var maxY = Mathf.Max(0f, _lastContentHeight - _lastViewportHeight);
            float target;
            if (_lastContentHeight <= _lastViewportHeight + 0.5f)
            {
                target = 0f;
            }
            else
            {
                target = _stickToBottom
                    ? maxY
                    : Mathf.Clamp(_messageContent.anchoredPosition.y, 0f, maxY);
            }

            _messageContent.anchoredPosition = new Vector2(_messageContent.anchoredPosition.x, target);
        }

        private void BeginDividerDrag()
        {
            if (!_open) return;
            _dragStartRatio = _splitRatio;
            _dragDirty = false;
        }

        private void DragDividerBy(float deltaY)
        {
            if (!_open) return;
            var available = CurrentAvailableHeight();
            if (available <= 1f) return;
            // 手指上移（deltaY > 0）分隔线上移，即模型区变小
            _splitRatio = ChatConfigStore.ClampSplitRatio(_splitRatio - deltaY / available);
            _dragDirty = true;
            ApplyLayout(false);
        }

        private void EndDividerDrag()
        {
            if (!_open) return;
            if (!_dragDirty) return;
            _dragDirty = false;
            ChatConfigStore.SaveSplitRatio(_modelId, _splitRatio);
            Debug.Log("CI_CHAT divider ratio=" + _splitRatio.ToString("F3")
                + " saved=1 model=[" + _modelId + "]");
        }

        private void ResetDivider()
        {
            if (!_open) return;
            _splitRatio = ChatConfigStore.DefaultSplitRatio;
            _dragDirty = false;
            ApplyLayout(false);
            ChatConfigStore.SaveSplitRatio(_modelId, _splitRatio);
            Debug.Log("CI_CHAT divider reset ratio=" + _splitRatio.ToString("F3"));
        }

        // ------------------------------------------------------------------ 返回键 / 输入聚焦

        private IEnumerable<InputField> AllInputFields()
        {
            if (_inputField != null) yield return _inputField;
            if (_apiBaseInput != null) yield return _apiBaseInput;
            if (_apiModelInput != null) yield return _apiModelInput;
            if (_apiKeyInput != null) yield return _apiKeyInput;
            if (_personaNameInput != null) yield return _personaNameInput;
            if (_personaDescInput != null) yield return _personaDescInput;
            if (_personaStyleInput != null) yield return _personaStyleInput;
            if (_personaGreetingInput != null) yield return _personaGreetingInput;
            if (_freePromptInput != null) yield return _freePromptInput;
            if (_renameInput != null) yield return _renameInput;
        }

        private bool BlurFocusedInputs()
        {
            if (_inputFocusedForTest)
            {
                _inputFocusedForTest = false;
                return true;
            }

            var handled = false;
            foreach (var field in AllInputFields())
            {
                if (field != null && field.isFocused)
                {
                    var draft = field == _inputField
                        ? GetInputTextWithComposition() : (field.text ?? string.Empty);
                    DeactivateInputKeepingText(field, draft);
                    handled = true;
                }
            }

            if (!handled && TouchScreenKeyboard.visible)
            {
                foreach (var field in AllInputFields())
                {
                    var draft = field == _inputField
                        ? GetInputTextWithComposition() : (field.text ?? string.Empty);
                    DeactivateInputKeepingText(field, draft);
                }

                handled = true;
            }

            if (_apiKeyState != null) _apiKeyState.SyncFocus();
            return handled;
        }

        private static void DeactivateInputKeepingText(InputField field, string draft)
        {
            if (field == null) return;
            field.DeactivateInputField();
            if (string.IsNullOrEmpty(field.text) && !string.IsNullOrEmpty(draft))
            {
                field.SetTextWithoutNotify(draft);
            }
        }

        /// <summary>返回键：收键盘/失焦 → 关错误卡 → 关聊天设置弹层 → 关聊天。</summary>
        public bool HandleBack()
        {
            if (!_open) return false;
            if (BlurFocusedInputs())
            {
                return true;
            }

            if (IsErrorCardVisible)
            {
                CloseErrorCard();
                return true;
            }

            if (IsConfirmOpen)
            {
                CloseConfirmCard();
                return true;
            }

            if (IsRenameDialogOpen)
            {
                CancelRenameSession();
                return true;
            }

            if (IsSettingsOpen)
            {
                CloseSettings();
                return true;
            }

            Close();
            return true;
        }

        // ------------------------------------------------------------------ 消息渲染

        private void RenderMessages(bool scrollToBottom)
        {
            if (_messageContent == null) return;
            _fullRebuildCount++;
            for (var i = _messageContent.childCount - 1; i >= 0; i--)
            {
                DestroyObject(_messageContent.GetChild(i).gameObject);
            }

            _rendered.Clear();
            _pageRow = null;
            _loadOlderButton = null;
            _typingRow = null;
            _typingCancelButton = null;
            _emptyHintRow = null;

            var vpWidth = _messageViewport != null && _messageViewport.rect.width > 10f
                ? _messageViewport.rect.width : 1032f;
            var total = _history.Count;
            var maxShown = PageSize * Mathf.Max(1, _pageCount);
            var start = Mathf.Max(0, total - maxShown);
            if (start > 0)
            {
                BuildLoadOlderRow();
            }

            for (var i = start; i < total; i++)
            {
                BuildMessageRow(_history[i], vpWidth);
            }

            if (_pendingStart != null)
            {
                BuildTypingRow();
            }
            else if (total == 0)
            {
                BuildEmptyHintRow();
            }

            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(_messageContent);
            Canvas.ForceUpdateCanvases();
            _lastContentHeight = _messageContent.rect.height;
            _stickToBottom = scrollToBottom;
            RefreshAllAvatars();
            ClampMessageScroll();
        }

        private static bool SameChatMessage(ChatMessage a, ChatMessage b)
        {
            if (a == null || b == null) return a == b;
            return string.Equals(a.role ?? string.Empty, b.role ?? string.Empty, StringComparison.Ordinal)
                && string.Equals(a.content ?? string.Empty, b.content ?? string.Empty, StringComparison.Ordinal);
        }

        private static bool IsHistoryPrefix(List<ChatMessage> shortList, List<ChatMessage> longList)
        {
            if (shortList == null || longList == null || shortList.Count > longList.Count)
            {
                return false;
            }

            for (var i = 0; i < shortList.Count; i++)
            {
                if (!SameChatMessage(shortList[i], longList[i]))
                {
                    return false;
                }
            }

            return true;
        }

        private bool IsNearBottom(float threshold)
        {
            if (_messageContent == null) return true;
            var viewH = _messageViewport != null && _messageViewport.rect.height > 1f
                ? _messageViewport.rect.height
                : _lastViewportHeight;
            var contentH = _messageContent.rect.height;
            if (contentH <= viewH + 0.5f)
            {
                return true;
            }

            var maxY = contentH - viewH;
            return maxY - _messageContent.anchoredPosition.y < threshold;
        }

        private void RemoveRenderedRowAt(int index)
        {
            if (index < 0 || index >= _rendered.Count) return;
            var item = _rendered[index];
            _rendered.RemoveAt(index);
            if (item != null && item.Row != null)
            {
                RemoveRowObject(item.Row);
            }
        }

        private void RemoveRowObject(RectTransform row)
        {
            if (row == null) return;
            var go = row.gameObject;
            go.SetActive(false);
            go.transform.SetParent(null, false);
            DestroyObject(go);
        }

        private void RemoveEmptyHintIfPresent()
        {
            if (_emptyHintRow != null)
            {
                RemoveRowObject(_emptyHintRow);
                _emptyHintRow = null;
            }
        }

        private void RemoveTypingRowIncremental()
        {
            if (_typingRow != null)
            {
                RemoveRowObject(_typingRow);
                _typingRow = null;
            }

            _typingCancelButton = null;
        }

        private void SyncPageRowForStart(bool needed)
        {
            if (needed)
            {
                if (_pageRow == null)
                {
                    BuildLoadOlderRow();
                    if (_pageRow != null)
                    {
                        _pageRow.SetAsFirstSibling();
                    }
                }
            }
            else if (_pageRow != null)
            {
                RemoveRowObject(_pageRow);
                _pageRow = null;
                _loadOlderButton = null;
            }
        }

        private void AppendRenderedMessage(ChatMessage message, float vpWidth)
        {
            BuildMessageRow(message, vpWidth);
            if (_typingRow != null && _rendered.Count > 0)
            {
                var row = _rendered[_rendered.Count - 1].Row;
                if (row != null)
                {
                    row.SetSiblingIndex(_typingRow.GetSiblingIndex());
                }
            }
        }

        private void FinalizeMessageLayout(bool stickBottom, bool refreshAvatars)
        {
            if (_messageContent == null) return;
            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(_messageContent);
            Canvas.ForceUpdateCanvases();
            _lastContentHeight = _messageContent.rect.height;
            _stickToBottom = stickBottom;
            if (refreshAvatars)
            {
                RefreshAllAvatars();
            }

            ClampMessageScroll();
        }

        private void EnsureTypingRowIncremental(bool scrollToBottom)
        {
            RemoveEmptyHintIfPresent();
            RemoveTypingRowIncremental();
            BuildTypingRow();
            FinalizeMessageLayout(scrollToBottom, false);
        }

        /// <summary>
        /// 收发增量更新：只处理 store 相对当前内存列表的新增尾部/取消回滚/200 条头部淘汰与归档，
        /// 不重建全部气泡；仅当原本贴近底部或 forceScroll 时滚到底。
        /// </summary>
        private void ReconcileHistoryWithStore(bool forceScroll, bool forceLayout = false)
        {
            if (_messageContent == null || _messageViewport == null)
            {
                SyncHistoryFromStore();
                return;
            }

            var next = ChatConfigStore.LoadHistory(_modelId);
            var old = _history;
            var same = old.Count == next.Count;
            if (same)
            {
                for (var i = 0; i < old.Count; i++)
                {
                    if (!SameChatMessage(old[i], next[i]))
                    {
                        same = false;
                        break;
                    }
                }
            }

            if (same)
            {
                if (forceLayout)
                {
                    FinalizeMessageLayout(forceScroll || IsNearBottom(40f), false);
                }

                return;
            }

            var wasNearBottom = IsNearBottom(40f);
            var vpWidth = _messageViewport.rect.width > 10f ? _messageViewport.rect.width : 1032f;
            var maxShown = PageSize * Mathf.Max(1, _pageCount);

            if (next.Count < old.Count && IsHistoryPrefix(next, old))
            {
                var removeCount = old.Count - next.Count;
                var removeRendered = Mathf.Min(removeCount, _rendered.Count);
                for (var i = 0; i < removeRendered; i++)
                {
                    RemoveRenderedRowAt(_rendered.Count - 1);
                }

                _history.Clear();
                _history.AddRange(next);
                var newStart = Mathf.Max(0, next.Count - maxShown);
                SyncPageRowForStart(newStart > 0);
                if (next.Count == 0 && _pendingStart == null && _emptyHintRow == null)
                {
                    BuildEmptyHintRow();
                }

                FinalizeMessageLayout(forceScroll || wasNearBottom, true);
                return;
            }

            if (next.Count >= old.Count)
            {
                var k = -1;
                var maxK = Mathf.Min(old.Count, next.Count);
                for (var cand = maxK; cand >= 0; cand--)
                {
                    var match = true;
                    for (var i = 0; i < cand; i++)
                    {
                        if (!SameChatMessage(old[old.Count - cand + i], next[i]))
                        {
                            match = false;
                            break;
                        }
                    }

                    if (match)
                    {
                        k = cand;
                        break;
                    }
                }

                if (k >= 0)
                {
                    var headTrim = old.Count - k;
                    var oldRendered = _rendered.Count;
                    var oldStart = old.Count - oldRendered;
                    var newStart = Mathf.Max(0, next.Count - maxShown);
                    var oldEquivalentStart = oldStart - headTrim;
                    var removeFront = Mathf.Clamp(newStart - oldEquivalentStart, 0, _rendered.Count);
                    for (var i = 0; i < removeFront; i++)
                    {
                        RemoveRenderedRowAt(0);
                    }

                    _history.Clear();
                    _history.AddRange(next);
                    RemoveEmptyHintIfPresent();
                    SyncPageRowForStart(newStart > 0);
                    var appendStart = newStart + _rendered.Count;
                    if (appendStart < 0)
                    {
                        appendStart = 0;
                    }

                    // 当前气泡窗口应与 store 尾部对齐；出现偏差时退回全量渲染保证正确
                    if (appendStart > next.Count || _rendered.Count > next.Count - newStart)
                    {
                        SyncHistoryFromStore();
                        RenderMessages(false);
                        return;
                    }

                    for (var i = appendStart; i < next.Count; i++)
                    {
                        AppendRenderedMessage(next[i], vpWidth);
                    }

                    if (next.Count == 0 && _pendingStart == null && _emptyHintRow == null)
                    {
                        BuildEmptyHintRow();
                    }

                    FinalizeMessageLayout(forceScroll || wasNearBottom, true);
                    return;
                }
            }

            SyncHistoryFromStore();
            RenderMessages(false);
        }

        private void BuildLoadOlderRow()
        {
            _pageRow = CreateRect(_messageContent, "LoadOlderRow");
            var element = _pageRow.gameObject.AddComponent<LayoutElement>();
            element.preferredHeight = 96f;
            element.minHeight = 96f;
            _loadOlderButton = CreateUiButton(_pageRow, "LoadOlderButton", ChatTexts.LoadOlder, 28,
                new Color(1f, 1f, 1f, 0.12f));
            var rect = _loadOlderButton.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(380f, 76f);
            rect.anchoredPosition = Vector2.zero;
            _loadOlderButton.onClick.AddListener(LoadOlderPage);
        }

        public void LoadOlderPage()
        {
            if (!_open) return;
            _pageCount++;
            RenderMessages(false);
            Debug.Log("CI_CHAT history page=" + _pageCount + " shown=" + _rendered.Count);
        }

        private void BuildMessageRow(ChatMessage message, float viewportWidth)
        {
            var isUser = message != null && message.role == "user";
            var content = message != null ? (message.content ?? string.Empty) : string.Empty;
            var row = CreateRect(_messageContent, isUser ? "UserRow" : "AssistantRow");
            var element = row.gameObject.AddComponent<LayoutElement>();
            element.preferredHeight = 80f;
            element.minHeight = 80f;

            var avatar = CreateAvatarView(row, isUser ? "MyAvatar" : "HerAvatar", AvatarSize, isUser);
            var avatarRect = (RectTransform)avatar.transform;
            if (isUser)
            {
                avatarRect.anchorMin = new Vector2(1f, 0.5f);
                avatarRect.anchorMax = new Vector2(1f, 0.5f);
                avatarRect.pivot = new Vector2(1f, 0.5f);
                avatarRect.anchoredPosition = new Vector2(-AvatarRowPad, 0f);
            }
            else
            {
                avatarRect.anchorMin = new Vector2(0f, 0.5f);
                avatarRect.anchorMax = new Vector2(0f, 0.5f);
                avatarRect.pivot = new Vector2(0f, 0.5f);
                avatarRect.anchoredPosition = new Vector2(AvatarRowPad, 0f);
            }
            avatarRect.sizeDelta = new Vector2(AvatarSize, AvatarSize);

            var bubble = CreateUiImage(row, "Bubble", UiSprites.RoundedRect(30, 2));
            bubble.color = isUser ? MyBubbleColor : HerBubbleColor;
            bubble.raycastTarget = true;
            var copyContent = content;
            var bubbleCopy = bubble.gameObject.AddComponent<ChatBubbleCopy>();
            bubbleCopy.Configure(pos => CopyMessageContent(copyContent));
            var bubbleRect = bubble.rectTransform;
            var sideOffset = AvatarRowPad + AvatarSize + AvatarGap;
            if (isUser)
            {
                bubbleRect.anchorMin = new Vector2(1f, 0.5f);
                bubbleRect.anchorMax = new Vector2(1f, 0.5f);
                bubbleRect.pivot = new Vector2(1f, 0.5f);
                bubbleRect.anchoredPosition = new Vector2(-sideOffset, 0f);
            }
            else
            {
                bubbleRect.anchorMin = new Vector2(0f, 0.5f);
                bubbleRect.anchorMax = new Vector2(0f, 0.5f);
                bubbleRect.pivot = new Vector2(0f, 0.5f);
                bubbleRect.anchoredPosition = new Vector2(sideOffset, 0f);
            }

            var text = CreateUiText(bubble.transform, "Text", content, 34, TextMain,
                TextAnchor.UpperLeft);
            Stretch(text.rectTransform, BubblePadX, -BubblePadX, BubblePadY, -BubblePadY);
            text.supportRichText = false;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;

            float width, height;
            var avatarReserve = (AvatarRowPad * 2f) + AvatarSize + AvatarGap;
            MeasureBubble(text, content, viewportWidth, out width, out height, avatarReserve);
            bubbleRect.sizeDelta = new Vector2(width, height);
            var rowHeight = Mathf.Max(height, AvatarSize);
            element.preferredHeight = rowHeight;
            element.minHeight = rowHeight;
            _rendered.Add(new RenderedMessage
            {
                Message = message != null ? new ChatMessage(message.role, content) : new ChatMessage("assistant", content),
                Row = row,
                Bubble = bubble,
                Avatar = avatar,
                Text = text,
                IsUser = isUser
            });
        }

        private void MeasureBubble(Text text, string content, float viewportWidth, out float width, out float height,
            float reservedWidth = 0f)
        {
            var fontSize = text.fontSize;
            var maxBubbleWidth = Mathf.Max(220f, Mathf.Min(viewportWidth * 0.78f,
                Mathf.Max(220f, viewportWidth - reservedWidth)));
            var wrapWidth = Mathf.Max(80f, maxBubbleWidth - BubblePadX * 2f);
            var generator = text.cachedTextGeneratorForLayout;
            var ppu = text.pixelsPerUnit > 0.0001f ? text.pixelsPerUnit : 1f;
            float natural = 0f;
            if (!string.IsNullOrEmpty(content))
            {
                var overflowSettings = text.GetGenerationSettings(new Vector2(wrapWidth, 0f));
                overflowSettings.horizontalOverflow = HorizontalWrapMode.Overflow;
                try
                {
                    natural = generator.GetPreferredWidth(content, overflowSettings) / ppu;
                }
                catch (Exception)
                {
                    natural = 0f;
                }
            }

            if (!(natural > 0.01f) && content.Length > 0)
            {
                natural = content.Length * fontSize * 0.82f;
            }

            width = Mathf.Clamp(natural + BubblePadX * 2f, MinBubbleWidth, maxBubbleWidth);
            var textWidth = Mathf.Max(40f, width - BubblePadX * 2f);
            var wrapSettings = text.GetGenerationSettings(new Vector2(textWidth, 0f));
            wrapSettings.horizontalOverflow = HorizontalWrapMode.Wrap;
            wrapSettings.verticalOverflow = VerticalWrapMode.Overflow;
            float measured = 0f;
            try
            {
                measured = generator.GetPreferredHeight(content, wrapSettings) / ppu;
            }
            catch (Exception)
            {
                measured = 0f;
            }

            if (!(measured > 0.01f))
            {
                var charsPerLine = Mathf.Max(1, Mathf.FloorToInt(textWidth / (fontSize * 0.92f)));
                var lines = string.IsNullOrEmpty(content) ? 1 : Mathf.CeilToInt(content.Length / (float)charsPerLine);
                measured = lines * fontSize * 1.35f;
            }

            height = Mathf.Ceil(Mathf.Max(fontSize * 1.35f, measured) + BubblePadY * 2f);
            width = Mathf.Ceil(width);
        }

        private void BuildTypingRow()
        {
            _typingRow = CreateRect(_messageContent, "TypingRow");
            var element = _typingRow.gameObject.AddComponent<LayoutElement>();
            element.preferredHeight = 92f;
            element.minHeight = 92f;

            var label = CreateUiText(_typingRow, "TypingText", ChatTexts.Typing, 30,
                new Color(TextSub.r, TextSub.g, TextSub.b, 0.85f), TextAnchor.MiddleLeft);
            label.rectTransform.anchorMin = new Vector2(0f, 0f);
            label.rectTransform.anchorMax = new Vector2(1f, 1f);
            label.rectTransform.offsetMin = new Vector2(12f, 0f);
            label.rectTransform.offsetMax = new Vector2(-190f, 0f);
            label.fontStyle = FontStyle.Italic;
            label.supportRichText = false;

            _typingCancelButton = CreateUiButton(_typingRow, "CancelButton", ChatTexts.Cancel, 28,
                new Color(1f, 1f, 1f, 0.12f));
            var cancelRect = _typingCancelButton.GetComponent<RectTransform>();
            cancelRect.anchorMin = new Vector2(1f, 0.5f);
            cancelRect.anchorMax = new Vector2(1f, 0.5f);
            cancelRect.pivot = new Vector2(1f, 0.5f);
            cancelRect.sizeDelta = new Vector2(160f, 78f);
            cancelRect.anchoredPosition = new Vector2(-8f, 0f);
            _typingCancelButton.onClick.AddListener(() => CancelActiveRequest(true));
        }

        private void BuildEmptyHintRow()
        {
            _emptyHintRow = CreateRect(_messageContent, "EmptyHintRow");
            var element = _emptyHintRow.gameObject.AddComponent<LayoutElement>();
            element.preferredHeight = 120f;
            element.minHeight = 120f;
            var text = CreateUiText(_emptyHintRow, "EmptyHint", ChatTexts.EmptyHistoryHint, 30,
                new Color(TextSub.r, TextSub.g, TextSub.b, 0.75f), TextAnchor.MiddleCenter);
            Stretch(text.rectTransform, 24f, -24f, 0f, 0f);
            text.supportRichText = false;
        }

        // ------------------------------------------------------------------ 测试钩子

        public bool PumpForTest(int timeoutMs = 5000)
        {
            var handled = false;
            if (_fetchTask != null)
            {
                handled = true;
                try
                {
                    _fetchTask.Wait(timeoutMs);
                }
                catch (AggregateException)
                {
                    // 任务异常由 ProcessPendingFetch 读取结果处理
                }

                ProcessPendingFetch();
            }

            if (_pendingTask != null)
            {
                handled = true;
                try
                {
                    _pendingTask.Wait(timeoutMs);
                }
                catch (AggregateException)
                {
                    // 任务异常由 ProcessPendingChat 读取结果处理
                }

                ProcessPendingChat();
            }

            return handled;
        }

        public bool HandleBackForTest()
        {
            return HandleBack();
        }

        public void SetImeComposingForTest(bool composing)
        {
            _imeComposingForTest = composing;
        }

        public void SetInputFocusedForTest(bool focused)
        {
            _inputFocusedForTest = focused;
        }

        public void SetKeyboardInsetForTest(float canvasHeight)
        {
            _keyboardInsetForTest = canvasHeight;
            _layoutDirty = true;
            ApplyLayout(true);
        }

        public void ClearKeyboardInsetForTest()
        {
            _keyboardInsetForTest = -1f;
            _layoutDirty = true;
            ApplyLayout(true);
        }

        public void SetSafeInsetsForTest(float left, float right, float top, float bottom)
        {
            _safeLeftForTest = left;
            _safeRightForTest = right;
            _safeTopForTest = top;
            _safeBottomForTest = bottom;
            _layoutDirty = true;
            ApplyLayout(true);
        }

        public void ClearSafeInsetsForTest()
        {
            _safeLeftForTest = -1f;
            _safeRightForTest = -1f;
            _safeTopForTest = -1f;
            _safeBottomForTest = -1f;
            _layoutDirty = true;
            ApplyLayout(true);
        }

        public void BeginDividerDragForTest()
        {
            BeginDividerDrag();
        }

        public void DragDividerByForTest(float deltaY)
        {
            DragDividerBy(deltaY);
        }

        public void EndDividerDragForTest()
        {
            EndDividerDrag();
        }

        public void DoubleTapDividerForTest()
        {
            ResetDivider();
        }

        public void SetInputTextForTest(string text)
        {
            if (_inputField != null)
            {
                _inputField.caretPosition = 0;
                _inputField.text = text ?? string.Empty;
                _inputField.caretPosition = (_inputField.text ?? string.Empty).Length;
                _inputDraft = _inputField.text ?? string.Empty;
            }
        }

        public void ClickSendForTest()
        {
            if (_sendButton != null)
            {
                OnSendClicked();
            }
        }

        public void PointerDownSendForTest()
        {
            if (_sendButton == null) return;
            var data = new PointerEventData(EventSystem.current);
            ExecuteEvents.Execute(_sendButton.gameObject, data, ExecuteEvents.pointerDownHandler);
        }

        public void ClickMenuForTest()
        {
            if (_menuButton != null)
            {
                _menuButton.onClick.Invoke();
            }
        }

        public void ClickCloseForTest()
        {
            if (_closeButton != null)
            {
                _closeButton.onClick.Invoke();
            }
        }

        public void ClickCancelForTest()
        {
            if (_typingCancelButton != null)
            {
                _typingCancelButton.onClick.Invoke();
            }
            else
            {
                CancelActiveRequest(true);
            }
        }

        public List<ChatMessage> HistoryForTest()
        {
            var copy = new List<ChatMessage>();
            for (var i = 0; i < _history.Count; i++)
            {
                copy.Add(new ChatMessage(_history[i].role, _history[i].content));
            }

            return copy;
        }

        public List<ChatMessage> StoredHistoryForTest()
        {
            return ChatConfigStore.LoadHistory(_modelId);
        }

        public List<ChatRenderedMessageInfo> RenderedMessagesForTest()
        {
            var list = new List<ChatRenderedMessageInfo>();
            for (var i = 0; i < _rendered.Count; i++)
            {
                var item = _rendered[i];
                list.Add(new ChatRenderedMessageInfo
                {
                    Role = item.Message.role,
                    Content = item.Message.content,
                    Left = !item.IsUser,
                    Alpha = item.Bubble != null ? item.Bubble.color.a : 0f,
                    RichText = item.Text != null && item.Text.supportRichText
                });
            }

            return list;
        }

        public void ReapplyLayoutForTest()
        {
            ApplyLayout(true);
        }

        // ------------------------------------------------------------------ UI 工具

        private RectTransform CreateRect(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        private Image CreateUiImage(Transform parent, string name, Sprite sprite)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var image = go.GetComponent<Image>();
            image.sprite = sprite;
            image.type = sprite != null ? Image.Type.Sliced : Image.Type.Simple;
            image.raycastTarget = false;
            return image;
        }

        private Text CreateUiText(Transform parent, string name, string content, int size, Color color,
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

        private Button CreateUiButton(Transform parent, string name, string label, int fontSize, Color color)
        {
            var image = CreateUiImage(parent, name, UiSprites.RoundedRect(24, 2));
            image.color = color;
            image.raycastTarget = true;
            var button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            var text = CreateUiText(image.transform, "Text", label, fontSize, TextMain,
                TextAnchor.MiddleCenter);
            Stretch(text.rectTransform, 0f, 0f, 0f, 0f);
            return button;
        }

        private InputField CreateUiInputField(Transform parent, string name, string placeholderText,
            int fontSize, bool multiline, int characterLimit, out Image bg, out Text text,
            out Text placeholder)
        {
            var go = CreateRect(parent, name);
            bg = go.gameObject.AddComponent<Image>();
            bg.sprite = UiSprites.RoundedRect(24, 2);
            bg.type = Image.Type.Sliced;
            bg.color = InputFieldColor;
            bg.raycastTarget = true;

            text = CreateUiText(go, "Text", string.Empty, fontSize, TextMain,
                multiline ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft);
            if (multiline)
            {
                Stretch(text.rectTransform, 22f, -22f, 14f, -14f);
                text.horizontalOverflow = HorizontalWrapMode.Wrap;
                text.verticalOverflow = VerticalWrapMode.Truncate;
            }
            else
            {
                Stretch(text.rectTransform, 22f, -22f, 8f, -8f);
                text.horizontalOverflow = HorizontalWrapMode.Overflow;
                text.verticalOverflow = VerticalWrapMode.Truncate;
            }

            placeholder = CreateUiText(go, "Placeholder", placeholderText, Mathf.Max(20, fontSize - 4),
                new Color(TextSub.r, TextSub.g, TextSub.b, 0.65f),
                multiline ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft);
            if (multiline)
            {
                Stretch(placeholder.rectTransform, 22f, -22f, 14f, -14f);
            }
            else
            {
                Stretch(placeholder.rectTransform, 22f, -22f, 8f, -8f);
            }

            var field = go.gameObject.AddComponent<InputField>();
            field.targetGraphic = bg;
            field.textComponent = text;
            field.placeholder = placeholder;
            field.contentType = InputField.ContentType.Standard;
            field.keyboardType = TouchScreenKeyboardType.Default;
            field.lineType = multiline ? InputField.LineType.MultiLineNewline : InputField.LineType.SingleLine;
            field.characterLimit = characterLimit;
            field.caretColor = TextMain;
            field.selectionColor = new Color(0.29f, 0.58f, 0.96f, 0.5f);
            field.text = string.Empty;
            return field;
        }

        private static readonly Sprite[] GradientCache = new Sprite[1];

        private static Sprite CreateGradientSprite()
        {
            if (GradientCache[0] != null)
            {
                return GradientCache[0];
            }

            const int height = 64;
            var texture = new Texture2D(2, height, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                name = "ChatBottomGradient"
            };
            var pixels = new Color32[2 * height];
            for (var y = 0; y < height; y++)
            {
                var t = (float)y / (height - 1);
                var alpha = (byte)(Mathf.Clamp01(t * t) * 255f);
                pixels[y * 2] = new Color32(255, 255, 255, alpha);
                pixels[y * 2 + 1] = new Color32(255, 255, 255, alpha);
            }

            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            var sprite = Sprite.Create(texture, new Rect(0f, 0f, 2f, height), new Vector2(0.5f, 0.5f), 100f);
            sprite.name = "ChatBottomGradient";
            GradientCache[0] = sprite;
            return sprite;
        }

        private static void Stretch(RectTransform rect, float left, float right, float top, float bottom)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(left, bottom);
            rect.offsetMax = new Vector2(right, -top);
        }

        private static void DestroyObject(GameObject go)
        {
            if (go == null) return;
            if (Application.isPlaying)
            {
                Destroy(go);
            }
            else
            {
                DestroyImmediate(go);
            }
        }
    }
}
