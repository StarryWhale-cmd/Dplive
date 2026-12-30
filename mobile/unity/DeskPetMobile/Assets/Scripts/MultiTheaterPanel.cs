using System;
using System.Collections.Generic;
using DeskPet.Story;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DeskPet
{
    /// <summary>剧场横屏聊天 UI：顶部栏 + 底部聊天卡片（头像/发言者名/气泡/长按复制/输入/正在输入/取消/错误卡/确认卡/剪贴板）。</summary>
    public sealed class MultiTheaterPanel : MonoBehaviour
    {
        public const float ChatTopFraction = 0.48f;
        private const int PageSize = 60;
        private const float InputBarHeight = 96f;

        private sealed class RowInfo
        {
            public string Who;
            public string Content;
            public ChatAvatarView Avatar;
            public Text Text;
            public string Speaker;
        }

        private MultiTheaterController _controller;
        private Font _font;
        private GameObject _canvasGo;
        private RectTransform _root;
        private RectTransform _topBar;
        private RectTransform _chatCard;
        private RectTransform _messageViewport;
        private RectTransform _messageContent;
        private ScrollRect _messageScroll;
        private InputField _inputField;
        private Button _sendButton;
        private Image _sendImage;
        private Text _sendText;
        private Button _settingsButton;
        private Button _exitButton;
        private Text _titleText;
        private GameObject _typingRow;
        private Text _typingText;
        private Button _typingCancel;

        private RectTransform _errorRoot;
        private RectTransform _errorCard;
        private Text _errorTitle;
        private Text _errorBody;
        private Button _errorClose;

        private RectTransform _confirmRoot;
        private RectTransform _confirmCard;
        private Text _confirmTitle;
        private Text _confirmBody;
        private Button _confirmOk;
        private Button _confirmCancel;
        private Action _confirmAction;
        private bool _confirmBackConfirms;

        private RectTransform _toastRoot;
        private Text _toastText;
        private float _toastUntil;

        private RectTransform _loadingRoot;
        private Text _loadingText;

        private string _modelAId = string.Empty;
        private string _modelBId = string.Empty;
        private string _nameA = MultiTexts.RoleAName;
        private string _nameB = MultiTexts.RoleBName;
        private string _theaterTitle = string.Empty;
        private List<MultiMessage> _messages = new List<MultiMessage>();
        private readonly List<RowInfo> _rows = new List<RowInfo>();
        private string _typingRole = string.Empty;
        private string _typingName = string.Empty;
        private int _page = 1;
        private bool _open;
        private string _inputDraft = string.Empty;

        private float _imeHeightPx;
        private float _nextImeProbeAt;
        private bool _imeWarned;
        private Vector2 _lastRootSize = new Vector2(-1f, -1f);
        private float _lastKeyboardInset = -1f;
        private bool _layoutDirty = true;

        public Func<string, bool> SendHandler;
        public Action CancelHandler;
        public Action SettingsHandler;
        public Action ExitHandler;

        public bool IsOpen { get { return _open; } }
        public bool IsCardOpen { get { return (_errorRoot != null && _errorRoot.gameObject.activeSelf) || (_confirmRoot != null && _confirmRoot.gameObject.activeSelf); } }
        public string CurrentInputText { get { return _inputField != null ? (_inputField.text ?? string.Empty) : string.Empty; } }
        public InputField InputFieldForTest { get { return _inputField; } }
        public bool InputPointerDownHandlerForTest
        {
            get
            {
                var bg = InputBackgroundForTest;
                return bg != null && bg.GetComponent<ChatInputTouchHandler>() != null
                    && bg.GetComponent<Image>() != null && bg.GetComponent<Image>().raycastTarget;
            }
        }
        public RectTransform InputBackgroundForTest
        {
            get
            {
                if (_inputField == null) return null;
                var bg = _inputField.transform.Find("Bg");
                return bg != null ? bg as RectTransform : null;
            }
        }
        public Button SendButtonForTest { get { return _sendButton; } }
        public Button SettingsButtonForTest { get { return _settingsButton; } }
        public Button ExitButtonForTest { get { return _exitButton; } }
        public int RenderedCountForTest { get { return _rows.Count; } }
        public string ErrorTitleForTest { get { return _errorTitle != null ? _errorTitle.text : string.Empty; } }
        public string ErrorBodyForTest { get { return _errorBody != null ? _errorBody.text : string.Empty; } }
        public string ConfirmTitleForTest { get { return _confirmTitle != null ? _confirmTitle.text : string.Empty; } }
        public string TitleForTest { get { return _titleText != null ? _titleText.text : string.Empty; } }
        public RectTransform ChatCardForTest { get { return _chatCard; } }
        public RectTransform RootForTest { get { return _root; } }
        public bool HasTypingRow { get { return _typingRow != null && _typingRow.activeSelf; } }
        public bool SendInteractableForTest { get { return _sendButton != null && _sendButton.interactable; } }
        public bool ToastActiveForTest { get { return _toastRoot != null && _toastRoot.gameObject.activeSelf; } }
        public string ToastTextForTest { get { return _toastText != null ? _toastText.text : string.Empty; } }
        public bool IsLoadingForTest { get { return _loadingRoot != null && _loadingRoot.gameObject.activeSelf; } }
        public string LoadingTextForTest { get { return _loadingText != null ? _loadingText.text : string.Empty; } }

        public void Initialize(Font font, MultiTheaterController controller)
        {
            _controller = controller;
            _font = font != null ? font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _canvasGo = new GameObject("MultiTheaterCanvas", typeof(RectTransform), typeof(Canvas),
                typeof(CanvasScaler), typeof(GraphicRaycaster));
            _canvasGo.transform.SetParent(transform, false);
            var canvas = _canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 800;
            var scaler = _canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            scaler.referencePixelsPerUnit = 100f;
            _root = (RectTransform)_canvasGo.transform;
            MultiUi.Stretch(_root, 0f, 0f, 0f, 0f);
            BuildTopBar();
            BuildChatCard();
            BuildCards();
            BuildToast();
            BuildLoadingOverlay();
            _canvasGo.SetActive(false);
        }

        private void BuildTopBar()
        {
            _topBar = MultiUi.CreateRect(_root, "TopBar");
            _topBar.anchorMin = new Vector2(0f, 1f);
            _topBar.anchorMax = new Vector2(1f, 1f);
            _topBar.pivot = new Vector2(0.5f, 1f);
            _topBar.sizeDelta = new Vector2(0f, 92f);
            _topBar.anchoredPosition = Vector2.zero;
            var bg = _topBar.gameObject.AddComponent<Image>();
            bg.color = new Color(0.05f, 0.06f, 0.09f, 0.72f);
            bg.raycastTarget = false;

            _titleText = MultiUi.CreateText(_topBar, "Title", MultiTexts.TheaterTitle, 34, MultiUi.TextMain,
                TextAnchor.MiddleLeft);
            _titleText.rectTransform.anchorMin = new Vector2(0f, 0f);
            _titleText.rectTransform.anchorMax = new Vector2(1f, 1f);
            _titleText.rectTransform.offsetMin = new Vector2(56f, 0f);
            _titleText.rectTransform.offsetMax = new Vector2(-380f, 0f);
            _titleText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _titleText.verticalOverflow = VerticalWrapMode.Truncate;
            _titleText.resizeTextForBestFit = true;
            _titleText.resizeTextMinSize = 18;
            _titleText.resizeTextMaxSize = 34;

            _settingsButton = MultiUi.CreateButton(_topBar, "SettingsButton", MultiTexts.SettingsGlyph, 32,
                new Color(0.16f, 0.19f, 0.27f, 0.96f), Color.white);
            var settingsRect = (RectTransform)_settingsButton.transform;
            settingsRect.anchorMin = new Vector2(1f, 0.5f);
            settingsRect.anchorMax = new Vector2(1f, 0.5f);
            settingsRect.pivot = new Vector2(1f, 0.5f);
            settingsRect.sizeDelta = new Vector2(86f, 58f);
            settingsRect.anchoredPosition = new Vector2(-234f, 0f);
            _settingsButton.onClick.AddListener(() => { if (SettingsHandler != null) SettingsHandler(); });

            _exitButton = MultiUi.CreateButton(_topBar, "ExitButton", MultiTexts.ExitButton, 26,
                new Color(0.16f, 0.19f, 0.27f, 0.96f), new Color(0.92f, 0.95f, 1f, 1f));
            var exitRect = (RectTransform)_exitButton.transform;
            exitRect.anchorMin = new Vector2(1f, 0.5f);
            exitRect.anchorMax = new Vector2(1f, 0.5f);
            exitRect.pivot = new Vector2(1f, 0.5f);
            exitRect.sizeDelta = new Vector2(150f, 58f);
            exitRect.anchoredPosition = new Vector2(-62f, 0f);
            _exitButton.onClick.AddListener(() => { if (ExitHandler != null) ExitHandler(); });
        }

        private void BuildChatCard()
        {
            _chatCard = MultiUi.CreateRect(_root, "ChatCard");
            _chatCard.anchorMin = new Vector2(0.03f, 0.015f);
            _chatCard.anchorMax = new Vector2(0.97f, ChatTopFraction);
            _chatCard.offsetMin = Vector2.zero;
            _chatCard.offsetMax = Vector2.zero;
            var cardImage = _chatCard.gameObject.AddComponent<Image>();
            cardImage.sprite = UiSprites.RoundedRect(36, 2);
            cardImage.type = Image.Type.Sliced;
            cardImage.color = MultiUi.CardColor;
            cardImage.raycastTarget = true;

            var scrollGo = MultiUi.CreateRect(_chatCard, "MessageScroll");
            scrollGo.anchorMin = Vector2.zero;
            scrollGo.anchorMax = Vector2.one;
            scrollGo.offsetMin = new Vector2(16f, InputBarHeight + 14f);
            scrollGo.offsetMax = new Vector2(-16f, -14f);
            _messageScroll = scrollGo.gameObject.AddComponent<ScrollRect>();
            _messageScroll.horizontal = false;
            _messageScroll.vertical = true;
            _messageScroll.movementType = ScrollRect.MovementType.Clamped;
            _messageScroll.scrollSensitivity = 36f;
            _messageScroll.inertia = true;

            _messageViewport = MultiUi.CreateRect(scrollGo, "Viewport");
            MultiUi.Stretch(_messageViewport, 0f, 0f, 0f, 0f);
            _messageViewport.gameObject.AddComponent<RectMask2D>();
            var viewportHit = _messageViewport.gameObject.AddComponent<Image>();
            viewportHit.color = new Color(0f, 0f, 0f, 0f);
            viewportHit.raycastTarget = true;

            _messageContent = MultiUi.CreateRect(_messageViewport, "Content");
            _messageContent.anchorMin = new Vector2(0f, 1f);
            _messageContent.anchorMax = new Vector2(1f, 1f);
            _messageContent.pivot = new Vector2(0.5f, 1f);
            _messageContent.anchoredPosition = Vector2.zero;
            _messageContent.sizeDelta = Vector2.zero;
            var layout = _messageContent.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 10f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            layout.childAlignment = TextAnchor.UpperCenter;
            layout.padding = new RectOffset(14, 14, 10, 10);
            var fitter = _messageContent.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            _messageScroll.viewport = _messageViewport;
            _messageScroll.content = _messageContent;

            var bar = MultiUi.CreateRect(_chatCard, "InputBar");
            bar.anchorMin = new Vector2(0f, 0f);
            bar.anchorMax = new Vector2(1f, 0f);
            bar.pivot = new Vector2(0.5f, 0f);
            bar.sizeDelta = new Vector2(-28f, InputBarHeight);
            bar.anchoredPosition = new Vector2(0f, 10f);

            var fieldGo = MultiUi.CreateRect(bar, "InputField");
            fieldGo.anchorMin = new Vector2(0f, 0f);
            fieldGo.anchorMax = new Vector2(1f, 0f);
            fieldGo.pivot = new Vector2(0.5f, 0f);
            fieldGo.offsetMin = new Vector2(8f, 12f);
            fieldGo.offsetMax = new Vector2(-(8f + 140f + 10f), 20f);
            var fieldRootImage = fieldGo.gameObject.AddComponent<Image>();
            fieldRootImage.color = new Color(0f, 0f, 0f, 0f);
            fieldRootImage.raycastTarget = false;

            var visualGo = MultiUi.CreateRect(fieldGo, "Bg");
            visualGo.anchorMin = Vector2.zero;
            visualGo.anchorMax = Vector2.one;
            visualGo.offsetMin = Vector2.zero;
            visualGo.offsetMax = new Vector2(0f, 80f);
            var visual = visualGo.gameObject.AddComponent<Image>();
            visual.sprite = UiSprites.RoundedRect(28, 2);
            visual.type = Image.Type.Sliced;
            visual.color = new Color(1f, 1f, 1f, 0.10f);
            visual.raycastTarget = true;
            var inputTouch = visualGo.gameObject.AddComponent<ChatInputTouchHandler>();
            inputTouch.Configure(evt => HandleTheaterInputPointerDown(evt.position), null, null, null);

            var fieldText = MultiUi.CreateText(fieldGo, "Text", string.Empty, 28, MultiUi.TextMain,
                TextAnchor.MiddleLeft);
            fieldText.rectTransform.anchorMin = new Vector2(0f, 0f);
            fieldText.rectTransform.anchorMax = new Vector2(1f, 1f);
            fieldText.rectTransform.offsetMin = new Vector2(20f, 6f);
            fieldText.rectTransform.offsetMax = new Vector2(-20f, 72f);
            fieldText.horizontalOverflow = HorizontalWrapMode.Overflow;
            fieldText.verticalOverflow = VerticalWrapMode.Truncate;

            var placeholder = MultiUi.CreateText(fieldGo, "Placeholder", MultiTexts.InputPlaceholder, 26,
                new Color(MultiUi.TextSub.r, MultiUi.TextSub.g, MultiUi.TextSub.b, 0.70f), TextAnchor.MiddleLeft);
            placeholder.rectTransform.anchorMin = new Vector2(0f, 0f);
            placeholder.rectTransform.anchorMax = new Vector2(1f, 1f);
            placeholder.rectTransform.offsetMin = new Vector2(20f, 6f);
            placeholder.rectTransform.offsetMax = new Vector2(-20f, 72f);
            placeholder.horizontalOverflow = HorizontalWrapMode.Overflow;
            placeholder.verticalOverflow = VerticalWrapMode.Truncate;

            _inputField = fieldGo.gameObject.AddComponent<InputField>();
            _inputField.targetGraphic = fieldRootImage;
            _inputField.textComponent = fieldText;
            _inputField.placeholder = placeholder;
            _inputField.contentType = InputField.ContentType.Standard;
            _inputField.lineType = InputField.LineType.SingleLine;
            _inputField.shouldHideMobileInput = true;
            _inputField.characterLimit = 2000;
            _inputField.caretColor = MultiUi.TextMain;
            _inputField.selectionColor = new Color(0.29f, 0.58f, 0.96f, 0.5f);
            _inputField.onSubmit.AddListener(OnInputSubmit);
            _inputField.onEndEdit.AddListener(OnInputEndEdit);

            _sendButton = MultiUi.CreateButton(bar, "SendButton", MultiTexts.Send, 28, MultiUi.SendColor,
                Color.white);
            var sendRect = (RectTransform)_sendButton.transform;
            sendRect.anchorMin = new Vector2(1f, 0.5f);
            sendRect.anchorMax = new Vector2(1f, 0.5f);
            sendRect.pivot = new Vector2(1f, 0.5f);
            sendRect.sizeDelta = new Vector2(138f, 76f);
            sendRect.anchoredPosition = new Vector2(-10f, 8f);
            _sendImage = _sendButton.GetComponent<Image>();
            _sendText = _sendButton.GetComponentInChildren<Text>();
            var pointer = _sendButton.gameObject.AddComponent<ChatSendPointer>();
            pointer.Configure(_sendButton, SubmitCurrentInput);
        }

        private void BuildCards()
        {
            _errorRoot = MultiUi.CreateRect(_root, "ErrorOverlay");
            MultiUi.Stretch(_errorRoot, 0f, 0f, 0f, 0f);
            var dim = _errorRoot.gameObject.AddComponent<Image>();
            dim.color = new Color(0f, 0f, 0f, 0.5f);
            dim.raycastTarget = true;
            _errorCard = MultiUi.CreateRect(_errorRoot, "ErrorCard");
            _errorCard.anchorMin = new Vector2(0.5f, 0.5f);
            _errorCard.anchorMax = new Vector2(0.5f, 0.5f);
            _errorCard.pivot = new Vector2(0.5f, 0.5f);
            _errorCard.sizeDelta = new Vector2(760f, 340f);
            _errorCard.anchoredPosition = Vector2.zero;
            var errorImage = _errorCard.gameObject.AddComponent<Image>();
            errorImage.sprite = UiSprites.RoundedRect(36, 2);
            errorImage.type = Image.Type.Sliced;
            errorImage.color = MultiUi.PanelColor;
            errorImage.raycastTarget = true;
            _errorTitle = MultiUi.CreateText(_errorCard, "Title", string.Empty, 32, MultiUi.TextMain,
                TextAnchor.MiddleLeft);
            _errorTitle.rectTransform.anchorMin = new Vector2(0f, 1f);
            _errorTitle.rectTransform.anchorMax = new Vector2(1f, 1f);
            _errorTitle.rectTransform.offsetMin = new Vector2(32f, -76f);
            _errorTitle.rectTransform.offsetMax = new Vector2(-32f, -18f);
            _errorBody = MultiUi.CreateText(_errorCard, "Body", string.Empty, 25,
                new Color(0.93f, 0.91f, 0.90f, 1f), TextAnchor.UpperLeft);
            _errorBody.rectTransform.anchorMin = new Vector2(0f, 0f);
            _errorBody.rectTransform.anchorMax = new Vector2(1f, 1f);
            _errorBody.rectTransform.offsetMin = new Vector2(32f, 108f);
            _errorBody.rectTransform.offsetMax = new Vector2(-32f, -84f);
            _errorClose = MultiUi.CreateButton(_errorCard, "Close", ChatTexts.ErrorCardClose, 26,
                MultiUi.SendColor, Color.white);
            var ecRect = (RectTransform)_errorClose.transform;
            ecRect.anchorMin = new Vector2(0.5f, 0f);
            ecRect.anchorMax = new Vector2(0.5f, 0f);
            ecRect.pivot = new Vector2(0.5f, 0f);
            ecRect.sizeDelta = new Vector2(220f, 72f);
            ecRect.anchoredPosition = new Vector2(0f, 24f);
            _errorClose.onClick.AddListener(CloseErrorCard);
            _errorRoot.gameObject.SetActive(false);

            _confirmRoot = MultiUi.CreateRect(_root, "ConfirmOverlay");
            MultiUi.Stretch(_confirmRoot, 0f, 0f, 0f, 0f);
            var cdim = _confirmRoot.gameObject.AddComponent<Image>();
            cdim.color = new Color(0f, 0f, 0f, 0.56f);
            cdim.raycastTarget = true;
            _confirmCard = MultiUi.CreateRect(_confirmRoot, "ConfirmCard");
            _confirmCard.anchorMin = new Vector2(0.5f, 0.5f);
            _confirmCard.anchorMax = new Vector2(0.5f, 0.5f);
            _confirmCard.pivot = new Vector2(0.5f, 0.5f);
            _confirmCard.sizeDelta = new Vector2(780f, 340f);
            _confirmCard.anchoredPosition = Vector2.zero;
            var confirmImage = _confirmCard.gameObject.AddComponent<Image>();
            confirmImage.sprite = UiSprites.RoundedRect(36, 2);
            confirmImage.type = Image.Type.Sliced;
            confirmImage.color = MultiUi.PanelColor;
            confirmImage.raycastTarget = true;
            _confirmTitle = MultiUi.CreateText(_confirmCard, "Title", string.Empty, 32, MultiUi.TextMain,
                TextAnchor.MiddleLeft);
            _confirmTitle.rectTransform.anchorMin = new Vector2(0f, 1f);
            _confirmTitle.rectTransform.anchorMax = new Vector2(1f, 1f);
            _confirmTitle.rectTransform.offsetMin = new Vector2(32f, -76f);
            _confirmTitle.rectTransform.offsetMax = new Vector2(-32f, -18f);
            _confirmBody = MultiUi.CreateText(_confirmCard, "Body", string.Empty, 25,
                new Color(0.86f, 0.91f, 0.98f, 1f), TextAnchor.UpperLeft);
            _confirmBody.rectTransform.anchorMin = new Vector2(0f, 0f);
            _confirmBody.rectTransform.anchorMax = new Vector2(1f, 1f);
            _confirmBody.rectTransform.offsetMin = new Vector2(32f, 108f);
            _confirmBody.rectTransform.offsetMax = new Vector2(-32f, -84f);
            _confirmCancel = MultiUi.CreateButton(_confirmCard, "Cancel", MultiTexts.ConfirmCancel, 26,
                MultiUi.SecondaryButton, MultiUi.TextMain);
            var ccRect = (RectTransform)_confirmCancel.transform;
            ccRect.anchorMin = new Vector2(0f, 0f);
            ccRect.anchorMax = new Vector2(0f, 0f);
            ccRect.pivot = new Vector2(0f, 0f);
            ccRect.sizeDelta = new Vector2(240f, 72f);
            ccRect.anchoredPosition = new Vector2(32f, 24f);
            _confirmCancel.onClick.AddListener(CloseConfirmCard);
            _confirmOk = MultiUi.CreateButton(_confirmCard, "Ok", MultiTexts.ConfirmOk, 26,
                MultiUi.SendColor, Color.white);
            var coRect = (RectTransform)_confirmOk.transform;
            coRect.anchorMin = new Vector2(1f, 0f);
            coRect.anchorMax = new Vector2(1f, 0f);
            coRect.pivot = new Vector2(1f, 0f);
            coRect.sizeDelta = new Vector2(240f, 72f);
            coRect.anchoredPosition = new Vector2(-32f, 24f);
            _confirmOk.onClick.AddListener(ConfirmCard);
            _confirmRoot.gameObject.SetActive(false);
        }

        private void BuildToast()
        {
            _toastRoot = MultiUi.CreateRect(_root, "Toast");
            _toastRoot.anchorMin = new Vector2(0.5f, 0.52f);
            _toastRoot.anchorMax = new Vector2(0.5f, 0.52f);
            _toastRoot.pivot = new Vector2(0.5f, 0.5f);
            _toastRoot.sizeDelta = new Vector2(520f, 62f);
            _toastRoot.anchoredPosition = Vector2.zero;
            var bg = _toastRoot.gameObject.AddComponent<Image>();
            bg.sprite = UiSprites.RoundedRect(24, 2);
            bg.type = Image.Type.Sliced;
            bg.color = new Color(0.04f, 0.06f, 0.10f, 0.94f);
            bg.raycastTarget = false;
            _toastText = MultiUi.CreateText(_toastRoot, "Text", string.Empty, 26, MultiUi.TextMain,
                TextAnchor.MiddleCenter);
            MultiUi.Stretch(_toastText.rectTransform, 12f, 12f, 6f, 6f);
            _toastRoot.gameObject.SetActive(false);
        }

        private void BuildLoadingOverlay()
        {
            _loadingRoot = MultiUi.CreateRect(_root, "LoadingOverlay");
            MultiUi.Stretch(_loadingRoot, 0f, 0f, 0f, 0f);
            var dim = _loadingRoot.gameObject.AddComponent<Image>();
            dim.color = new Color(0f, 0f, 0f, 0.58f);
            dim.raycastTarget = true;
            var card = MultiUi.CreateRect(_loadingRoot, "LoadingCard");
            card.anchorMin = new Vector2(0.5f, 0.5f);
            card.anchorMax = new Vector2(0.5f, 0.5f);
            card.pivot = new Vector2(0.5f, 0.5f);
            card.sizeDelta = new Vector2(680f, 160f);
            card.anchoredPosition = Vector2.zero;
            var cardImage = card.gameObject.AddComponent<Image>();
            cardImage.sprite = UiSprites.RoundedRect(30, 2);
            cardImage.type = Image.Type.Sliced;
            cardImage.color = MultiUi.PanelColor;
            cardImage.raycastTarget = true;
            _loadingText = MultiUi.CreateText(card, "LoadingText", MultiTexts.TheaterLoading, 30,
                MultiUi.TextMain, TextAnchor.MiddleCenter);
            MultiUi.Stretch(_loadingText.rectTransform, 20f, 20f, 10f, 10f);
            _loadingRoot.gameObject.SetActive(false);
        }

        public void ShowLoading(string message)
        {
            if (_loadingRoot == null) return;
            if (_loadingText != null)
            {
                _loadingText.text = string.IsNullOrEmpty(message) ? MultiTexts.TheaterLoading : message;
            }

            CancelInputFocusPending();
            _pendingInputCaret = -1;
            if (_inputField != null) _inputField.DeactivateInputField();
            _loadingRoot.gameObject.SetActive(true);
            _loadingRoot.SetAsLastSibling();
            Debug.Log("CI_MULTI_LOADING show text=[" + (_loadingText != null ? _loadingText.text : string.Empty) + "]");
        }

        public void HideLoading()
        {
            if (_loadingRoot != null && _loadingRoot.gameObject.activeSelf)
            {
                _loadingRoot.gameObject.SetActive(false);
                Debug.Log("CI_MULTI_LOADING hide");
            }
        }

        public void SetTheaterTitle(string title)
        {
            _theaterTitle = title ?? string.Empty;
            RefreshTitleText();
        }

        public void Show()
        {
            if (_canvasGo != null) _canvasGo.SetActive(true);
            _open = true;
            _layoutDirty = true;
            ApplyLayout(true);
            RenderMessages(true);
        }

        public void Hide()
        {
            HideLoading();
            CloseErrorCard();
            CloseConfirmCard();
            HideToast();
            CancelInputFocusPending();
            _pendingInputCaret = -1;
            if (_inputField != null) _inputField.DeactivateInputField();
            _open = false;
            if (_canvasGo != null) _canvasGo.SetActive(false);
            SetTyping(string.Empty, string.Empty);
        }

        public void SetContext(string modelAId, string modelBId, string nameA, string nameB)
        {
            _modelAId = modelAId ?? string.Empty;
            _modelBId = modelBId ?? string.Empty;
            _nameA = string.IsNullOrEmpty(nameA) ? MultiTexts.RoleAName : nameA;
            _nameB = string.IsNullOrEmpty(nameB) ? MultiTexts.RoleBName : nameB;
            RefreshTitleText();
        }

        private void RefreshTitleText()
        {
            if (_titleText == null) return;
            _titleText.text = string.IsNullOrEmpty(_theaterTitle)
                ? MultiTexts.TheaterTitle + " · " + _nameA + " × " + _nameB
                : string.Format(MultiTexts.TheaterTitleFormat, _theaterTitle, _nameA, _nameB);
        }

        public void SetTitle(string title)
        {
            if (_titleText != null) _titleText.text = title ?? MultiTexts.TheaterTitle;
        }

        public void SetHistory(List<MultiMessage> history, bool scrollToBottom)
        {
            _messages = history ?? new List<MultiMessage>();
            _page = Mathf.Max(1, _page);
            RenderMessages(scrollToBottom);
        }

        public void SetTyping(string role, string name)
        {
            _typingRole = role ?? string.Empty;
            _typingName = string.IsNullOrEmpty(name) ? _typingRole : name;
            if (_open)
            {
                var stick = IsNearBottom(40f) || _messages.Count == 0;
                RenderMessages(stick);
            }
        }

        public void SetSendEnabled(bool enabled)
        {
            if (_sendButton != null) _sendButton.interactable = enabled;
            if (_sendImage != null) _sendImage.color = enabled ? MultiUi.SendColor : MultiUi.SendDisabled;
            if (_sendText != null) _sendText.color = enabled ? Color.white : new Color(1f, 1f, 1f, 0.55f);
        }

        public void ClearInput()
        {
            _inputDraft = string.Empty;
            _pendingInputCaret = -1;
            if (_inputField != null) _inputField.SetTextWithoutNotify(string.Empty);
        }

        public void SetInputTextForTest(string text)
        {
            _pendingInputCaret = -1;
            if (_inputField != null) _inputField.SetTextWithoutNotify(text ?? string.Empty);
        }

        public int CaretPositionForTest
        {
            get { return _inputField != null ? _inputField.caretPosition : -1; }
        }

        public int SelectionAnchorForTest
        {
            get { return _inputField != null ? _inputField.selectionAnchorPosition : -1; }
        }

        public int PendingInputCaretForTest { get { return _pendingInputCaret; } }

        public Vector2 InputCaretScreenPositionForTest(int index)
        {
            return InputCaretMapping.GetCaretScreenPosition(_inputField, index);
        }

        public void SimulateInputTapAtForTest(Vector2 screenPosition)
        {
            HandleTheaterInputPointerDown(screenPosition);
        }

        public bool ApplyPendingInputCaretForTest()
        {
            UpdateInputCaretState();
            return _pendingInputCaret < 0;
        }

#if UNITY_EDITOR
        public void InsertTextAtCaretForTest(string value)
        {
            if (_inputField == null) return;
            var add = value ?? string.Empty;
            var text = _inputField.text ?? string.Empty;
            var caret = Mathf.Clamp(_inputField.caretPosition, 0, text.Length);
            var next = text.Insert(caret, add);
            _inputField.SetTextWithoutNotify(next);
            _inputDraft = next;
            InputCaretMapping.ApplySelection(_inputField, caret + add.Length, caret + add.Length);
        }

        public bool BackspaceAtCaretForTest()
        {
            if (_inputField == null) return false;
            var text = _inputField.text ?? string.Empty;
            var caret = Mathf.Clamp(_inputField.caretPosition, 0, text.Length);
            if (caret <= 0) return false;
            var drop = 1;
            if (caret >= 2 && char.IsLowSurrogate(text[caret - 1]) && char.IsHighSurrogate(text[caret - 2]))
                drop = 2;
            var next = text.Remove(caret - drop, drop);
            _inputField.SetTextWithoutNotify(next);
            _inputDraft = next;
            InputCaretMapping.ApplySelection(_inputField, caret - drop, caret - drop);
            return true;
        }
#endif

        public void ClickSendForTest()
        {
            SubmitCurrentInput();
        }

        public void ClickCancelForTest()
        {
            if (CancelHandler != null) CancelHandler();
        }

        public void ReadyForTest()
        {
            if (_controller != null) _controller.PumpForTest();
        }

        public void RefreshFonts()
        {
            if (_open) RenderMessages(false);
        }

        private void OnInputSubmit(string value)
        {
            if (!_open) return;
            if (IsComposing()) return;
            SubmitCurrentInput();
        }

        private void OnInputEndEdit(string value)
        {
            if (!_open || _inputField == null) return;
            if (string.IsNullOrEmpty(_inputField.text) && !string.IsNullOrEmpty(_inputDraft))
            {
                _inputField.SetTextWithoutNotify(_inputDraft);
            }
        }

        private bool IsComposing()
        {
            try
            {
                return !string.IsNullOrEmpty(Input.compositionString);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private const float InputFocusRetryInterval = 0.10f;
        private const float KeyboardRevealGrace = 0.35f;
        private const float InputFocusMaxSeconds = 1.50f;
        private bool _inputFocusPending;
        private bool _inputKeyboardRebuildPending;
        private bool _inputKeyboardRebuildScheduled;
        private float _inputKeyboardRebuildScheduledAt;
        private float _inputFocusRequestedAt;
        private float _lastInputFocusAttemptAt;
        private int _inputKeyboardRescueCount;
        private int _inputKeyboardRebuildScheduleCount;
        private int _pendingInputCaret = -1;
#if UNITY_EDITOR
        private static bool _testInputFocusState;
        private static bool _testInputFocused;
        private static bool _testInputSupported;
        private static bool _testInputVisible;
        private static float _testInputNow;
#endif

        private void HandleTheaterInputPointerDown(Vector2 screenPosition)
        {
            if (_inputField == null || !_open) return;
            var index = InputCaretMapping.GetCaretIndexAtScreen(_inputField, screenPosition);
            _pendingInputCaret = index;
            InputCaretMapping.ApplySelection(_inputField, index, index);
            FocusTheaterInput();
            UpdateInputCaretState();
        }

        private void UpdateInputCaretState()
        {
            if (_pendingInputCaret < 0 || _inputField == null) return;
            if (!_inputField.isFocused) return;
            var caret = _pendingInputCaret;
            _pendingInputCaret = -1;
            InputCaretMapping.ApplySelection(_inputField, caret, caret);
        }

        public void SimulateInputPointerDownForTest()
        {
            FocusTheaterInput();
        }

        public bool IsInputFocusPendingForTest { get { return _inputFocusPending; } }
        public bool IsKeyboardRebuildPendingForTest { get { return _inputKeyboardRebuildPending; } }
        public int InputFocusRequestCountForTest { get; private set; }
        public int InputKeyboardRescueCountForTest { get { return _inputKeyboardRescueCount; } }
        public int InputKeyboardRebuildScheduleCountForTest { get { return _inputKeyboardRebuildScheduleCount; } }
        public float InputFocusRequestedAtForTest { get { return _inputFocusRequestedAt; } }

        public static bool ShouldRescueKeyboard(bool focused, bool supported, bool visible, float sinceRequest)
        {
            return focused && supported && !visible && sinceRequest >= KeyboardRevealGrace;
        }

#if UNITY_EDITOR
        public static void SetInputFocusStateForTest(bool focused, bool supported, bool visible, float now)
        {
            _testInputFocusState = true;
            _testInputFocused = focused;
            _testInputSupported = supported;
            _testInputVisible = visible;
            _testInputNow = now;
        }

        public static void ClearInputFocusTestHooks()
        {
            _testInputFocusState = false;
        }

        public void SimulateInputFocusTickForTest()
        {
            TickInputFocus();
        }
#endif

        private void ReadInputFocusState(out bool focused, out bool supported, out bool visible, out float now)
        {
#if UNITY_EDITOR
            if (_testInputFocusState)
            {
                focused = _testInputFocused;
                supported = _testInputSupported;
                visible = _testInputVisible;
                now = _testInputNow;
                return;
            }
#endif
            focused = _inputField != null && _inputField.isFocused;
            supported = TouchScreenKeyboard.isSupported;
            visible = TouchScreenKeyboard.visible;
            now = Time.unscaledTime;
        }

        private void FocusTheaterInput()
        {
            if (_inputField == null || !_open || !_inputField.gameObject.activeInHierarchy) return;
            InputFocusRequestCountForTest++;
            bool focused, supported, visible;
            float now;
            ReadInputFocusState(out focused, out supported, out visible, out now);
            LogInputFocus("down");

            if (supported && !visible)
            {
                // 键盘不可见时，无论 isFocused/currentSelected 处于何种状态，都强制清选中并下一帧重建；
                // 避免“EventSystem 已选中 InputField 但 InputField 未聚焦”时 ActivateInputField 拉不起键盘。
                if (!_inputKeyboardRebuildPending) BeginKeyboardRebuild(now, true);
                return;
            }

            if (focused)
            {
                // 已聚焦且键盘可见（或无软键盘需求）：不抖动、不重建。
                ClearInputFocusPendingState();
                return;
            }

            if (_inputKeyboardRebuildPending)
            {
                // 重建进行中（已失活等下一帧激活）：连续点击不打断。
                return;
            }

            if (!_inputFocusPending)
            {
                _inputFocusPending = true;
                _inputFocusRequestedAt = now;
                _lastInputFocusAttemptAt = now;
                ActivateInputFocus();
                LogInputFocus("focus");
            }
            // 已有待完成聚焦请求：连续点击不重置救援窗口，交给 TickInputFocus 重试。
        }

        private void TickInputFocus()
        {
            if (!_inputFocusPending && !_inputKeyboardRebuildPending) return;
            if (!_open || _inputField == null || !_inputField.gameObject.activeInHierarchy)
            {
                ClearInputFocusPendingState();
                return;
            }

            bool focused, supported, visible;
            float now;
            ReadInputFocusState(out focused, out supported, out visible, out now);
            if (focused && (!supported || visible))
            {
                ClearInputFocusPendingState();
                return;
            }

            if (now - _inputFocusRequestedAt > InputFocusMaxSeconds)
            {
                ClearInputFocusPendingState();
                LogInputFocus("timeout");
                return;
            }

            if (_inputKeyboardRebuildPending)
            {
                if (_inputKeyboardRebuildScheduled)
                {
                    if (now <= _inputKeyboardRebuildScheduledAt) return;
                    _inputKeyboardRebuildScheduled = false;
                    _lastInputFocusAttemptAt = now;
                    ActivateInputFocus();
                    _inputKeyboardRescueCount++;
                    LogInputFocus("rescue");
                    return;
                }

                if (!focused && now - _lastInputFocusAttemptAt >= InputFocusRetryInterval)
                {
                    _lastInputFocusAttemptAt = now;
                    ActivateInputFocus();
                    LogInputFocus("retry");
                    return;
                }

                if (focused && supported && !visible && now - _lastInputFocusAttemptAt >= KeyboardRevealGrace)
                {
                    _inputKeyboardRebuildPending = false;
                    BeginKeyboardRebuild(now, false);
                }

                return;
            }

            if (!focused)
            {
                if (now - _lastInputFocusAttemptAt >= InputFocusRetryInterval)
                {
                    _lastInputFocusAttemptAt = now;
                    ActivateInputFocus();
                    LogInputFocus("retry");
                }

                return;
            }

            if (ShouldRescueKeyboard(focused, supported, visible, now - _lastInputFocusAttemptAt))
            {
                BeginKeyboardRebuild(now, false);
            }
        }

        private void ActivateInputFocus()
        {
            if (_inputField == null) return;
            if (EventSystem.current != null)
            {
                if (EventSystem.current.currentSelectedGameObject == _inputField.gameObject
                    && !_inputField.isFocused)
                {
                    EventSystem.current.SetSelectedGameObject(null);
                }

                if (EventSystem.current.currentSelectedGameObject != _inputField.gameObject)
                {
                    EventSystem.current.SetSelectedGameObject(_inputField.gameObject);
                }
            }

            _inputField.ActivateInputField();
            _inputField.Select();
        }

        private void BeginKeyboardRebuild(float now, bool resetRequestWindow)
        {
            if (_inputField == null || !_open) return;
            if (_inputKeyboardRebuildPending) return;
            _inputKeyboardRebuildPending = true;
            _inputKeyboardRebuildScheduled = true;
            _inputKeyboardRebuildScheduledAt = now;
            _inputFocusPending = true;
            if (resetRequestWindow) _inputFocusRequestedAt = now;
            _lastInputFocusAttemptAt = now;
            _inputKeyboardRebuildScheduleCount++;
            _inputField.DeactivateInputField();
            if (EventSystem.current != null)
            {
                EventSystem.current.SetSelectedGameObject(null);
            }

            LogInputFocus("rescue-schedule");
        }

        private void ClearInputFocusPendingState()
        {
            _inputFocusPending = false;
            _inputKeyboardRebuildPending = false;
            _inputKeyboardRebuildScheduled = false;
        }

        private void CancelInputFocusPending()
        {
            ClearInputFocusPendingState();
        }

        private void LogInputFocus(string stage)
        {
            if (_inputField == null) return;
            var selected = EventSystem.current != null
                && EventSystem.current.currentSelectedGameObject != null
                ? EventSystem.current.currentSelectedGameObject.name : "none";
            bool focused, supported, visible;
            float now;
            ReadInputFocusState(out focused, out supported, out visible, out now);
            Debug.Log("CI_MULTI_INPUT_FOCUS stage=" + stage
                + " req=" + InputFocusRequestCountForTest
                + " sel=" + selected
                + " focused=" + focused
                + " supported=" + supported
                + " visible=" + visible
                + " status=" + (_inputField.touchScreenKeyboard != null
                    ? _inputField.touchScreenKeyboard.status.ToString() : "none")
                + " pending=" + _inputFocusPending
                + " rebuildPending=" + _inputKeyboardRebuildPending
                + " scheduled=" + _inputKeyboardRebuildScheduled
                + " rescue=" + _inputKeyboardRescueCount);
        }

        private string GetInputTextWithComposition()
        {
            var text = _inputField != null ? (_inputField.text ?? string.Empty) : string.Empty;
            if (_inputField == null || !_inputField.isFocused) return text;
            var composition = string.Empty;
            try { composition = Input.compositionString ?? string.Empty; }
            catch (Exception) { return text; }
            if (composition.Length == 0) return text;
            if (text.EndsWith(composition, StringComparison.Ordinal)) return text;
            var caret = Mathf.Clamp(_inputField.caretPosition, 0, text.Length);
            return text.Insert(caret, composition);
        }

        public void SubmitCurrentInput()
        {
            if (!_open) return;
            var text = GetInputTextWithComposition().Trim();
            if (text.Length == 0) return;
            if (SendHandler == null) return;
            var accepted = SendHandler(text);
            if (!accepted) return;
            ClearInput();
            CancelInputFocusPending();
            if (_inputField != null) _inputField.DeactivateInputField();
        }

        public bool HandleBack()
        {
            if (IsLoadingForTest) return true;
            if (IsCardOpen)
            {
                if (_confirmRoot != null && _confirmRoot.gameObject.activeSelf && _confirmBackConfirms)
                {
                    ConfirmCard();
                    return true;
                }

                CloseErrorCard();
                CloseConfirmCard();
                return true;
            }
            if (_inputField != null && _inputField.isFocused)
            {
                CancelInputFocusPending();
                _pendingInputCaret = -1;
                _inputField.DeactivateInputField();
                return true;
            }
            if (TouchScreenKeyboard.visible)
            {
                CancelInputFocusPending();
                _pendingInputCaret = -1;
                if (_inputField != null) _inputField.DeactivateInputField();
                return true;
            }
            return false;
        }

        public void ShowErrorCard(string title, string message)
        {
            if (_errorRoot == null) return;
            if (_errorTitle != null) _errorTitle.text = title ?? ChatTexts.ErrorCardTitleDefault;
            if (_errorBody != null) _errorBody.text = message ?? MultiTexts.UnknownError;
            if (_errorClose != null)
            {
                var t = _errorClose.GetComponentInChildren<Text>();
                if (t != null) t.text = MultiTexts.CloseAction;
            }
            CancelInputFocusPending();
            _pendingInputCaret = -1;
            if (_inputField != null) _inputField.DeactivateInputField();
            _errorRoot.gameObject.SetActive(true);
            _errorRoot.SetAsLastSibling();
            Debug.Log("CI_MULTI errorCard title=[" + (title ?? string.Empty) + "]");
        }

        public void CloseErrorCard()
        {
            if (_errorRoot != null && _errorRoot.gameObject.activeSelf)
            {
                _errorRoot.gameObject.SetActive(false);
            }
        }

        public void ShowConfirmCard(string title, string message, string okLabel, Action onConfirm,
            bool backConfirms = false)
        {
            if (_confirmRoot == null) return;
            if (_confirmTitle != null) _confirmTitle.text = title ?? string.Empty;
            if (_confirmBody != null) _confirmBody.text = message ?? string.Empty;
            var okText = _confirmOk != null ? _confirmOk.GetComponentInChildren<Text>() : null;
            if (okText != null) okText.text = string.IsNullOrEmpty(okLabel) ? MultiTexts.ConfirmOk : okLabel;
            _confirmAction = onConfirm;
            _confirmBackConfirms = backConfirms;
            CancelInputFocusPending();
            _pendingInputCaret = -1;
            if (_inputField != null) _inputField.DeactivateInputField();
            _confirmRoot.gameObject.SetActive(true);
            _confirmRoot.SetAsLastSibling();
        }

        public void ConfirmForTest()
        {
            ConfirmCard();
        }

        public void CancelCardForTest()
        {
            CloseConfirmCard();
        }

        private void ConfirmCard()
        {
            var action = _confirmAction;
            CloseConfirmCard();
            if (action != null) action();
        }

        private void CloseConfirmCard()
        {
            _confirmAction = null;
            _confirmBackConfirms = false;
            if (_confirmRoot != null && _confirmRoot.gameObject.activeSelf)
            {
                _confirmRoot.gameObject.SetActive(false);
            }
        }

        public void ShowToast(string message, float duration = 1.6f)
        {
            if (_toastRoot == null) return;
            if (_toastText != null) _toastText.text = message ?? string.Empty;
            _toastRoot.gameObject.SetActive(true);
            _toastRoot.SetAsLastSibling();
            _toastUntil = Time.unscaledTime + Mathf.Max(0.5f, duration);
        }

        public void HideToast()
        {
            if (_toastRoot != null && _toastRoot.gameObject.activeSelf) _toastRoot.gameObject.SetActive(false);
        }

        private void Update()
        {
            if (!_open) return;
            if (_toastRoot != null && _toastRoot.gameObject.activeSelf && Time.unscaledTime >= _toastUntil)
            {
                HideToast();
            }

            TickInputFocus();
            UpdateInputCaretState();
            if (_inputField != null && _inputField.isFocused)
            {
                _inputDraft = GetInputTextWithComposition();
            }

            var rootSize = _root != null ? _root.rect.size : Vector2.zero;
            var keyboard = EffectiveKeyboardHeight(rootSize.y > 1f ? rootSize.y : 1080f);
            if (_layoutDirty || rootSize != _lastRootSize || Mathf.Abs(keyboard - _lastKeyboardInset) > 0.5f)
            {
                ApplyLayout(false);
            }
        }

        private void ApplyLayout(bool force)
        {
            if (_root == null || _chatCard == null) return;
            Canvas.ForceUpdateCanvases();
            var size = _root.rect.size;
            if (size.x < 10f || size.y < 10f) size = new Vector2(1920f, 1080f);
            _lastRootSize = size;
            var safeTop = SafeTop(size.y);
            var safeBottom = SafeBottom(size.y);
            var safeLeft = SafeLeft(size.x);
            var safeRight = SafeRight(size.x);
            var keyboard = EffectiveKeyboardHeight(size.y);
            _lastKeyboardInset = keyboard;
            var compact = keyboard > 0.5f;
            if (_topBar != null)
            {
                if (_topBar.gameObject.activeSelf == compact) _topBar.gameObject.SetActive(!compact);
                _topBar.anchoredPosition = new Vector2(0f, -safeTop);
            }

            if (compact)
            {
                var bottomY = keyboard + safeBottom + 4f;
                var topMargin = safeTop + 8f;
                var availH = Mathf.Max(180f, size.y - bottomY - topMargin);
                _chatCard.anchorMin = new Vector2(0.03f, 0f);
                _chatCard.anchorMax = new Vector2(0.97f, 0f);
                _chatCard.pivot = new Vector2(0.5f, 0f);
                _chatCard.offsetMin = new Vector2(0f, bottomY);
                _chatCard.offsetMax = new Vector2(0f, bottomY + availH);
            }
            else
            {
                _chatCard.anchorMin = new Vector2(0.03f, 0.015f);
                _chatCard.anchorMax = new Vector2(0.97f, ChatTopFraction);
                _chatCard.pivot = new Vector2(0.5f, 0.5f);
                _chatCard.offsetMin = Vector2.zero;
                _chatCard.offsetMax = Vector2.zero;
            }
            if (_titleText != null)
            {
                _titleText.rectTransform.offsetMin = new Vector2(48f + safeLeft, 0f);
                _titleText.rectTransform.offsetMax = new Vector2(-(360f + safeRight), 0f);
            }

            if (_settingsButton != null)
            {
                ((RectTransform)_settingsButton.transform).anchoredPosition = new Vector2(-(224f + safeRight), 0f);
            }

            if (_exitButton != null)
            {
                ((RectTransform)_exitButton.transform).anchoredPosition = new Vector2(-(52f + safeRight), 0f);
            }

            _layoutDirty = false;
        }

        private float SafeTop(float rootH)
        {
            if (Screen.height <= 0) return 0f;
            var area = Screen.safeArea;
            if (area.height <= 0) return 0f;
            return Mathf.Clamp((Screen.height - area.yMax) / Screen.height * rootH, 0f, rootH * 0.2f);
        }

        private float SafeBottom(float rootH)
        {
            if (Screen.height <= 0) return 0f;
            var area = Screen.safeArea;
            if (area.height <= 0) return 0f;
            return Mathf.Clamp(area.yMin / Screen.height * rootH, 0f, rootH * 0.2f);
        }

        private float SafeLeft(float rootW)
        {
            if (Screen.width <= 0) return 0f;
            var area = Screen.safeArea;
            if (area.width <= 0) return 0f;
            return Mathf.Clamp(area.xMin / Screen.width * rootW, 0f, rootW * 0.2f);
        }

        private float SafeRight(float rootW)
        {
            if (Screen.width <= 0) return 0f;
            var area = Screen.safeArea;
            if (area.width <= 0) return 0f;
            return Mathf.Clamp((Screen.width - area.xMax) / Screen.width * rootW, 0f, rootW * 0.2f);
        }

        private float EffectiveKeyboardHeight(float rootH)
        {
            var now = Time.unscaledTime;
            var wanted = TouchScreenKeyboard.visible || _imeHeightPx > 0.5f
                || (_inputField != null && _inputField.isFocused);
            if (wanted && now >= _nextImeProbeAt)
            {
                _nextImeProbeAt = now + 0.12f;
                var px = AndroidImeHeightPixels();
                if (px < 0f)
                {
                    var area = TouchScreenKeyboard.area;
                    px = area.height > 1f ? area.height : 0f;
                }

                _imeHeightPx = px > 0.5f ? px : 0f;
            }

            if (_imeHeightPx > 1f && Screen.height > 0)
            {
                return Mathf.Clamp(_imeHeightPx * (rootH / Screen.height), 0f, rootH * 0.72f);
            }

            return 0f;
        }

        private float AndroidImeHeightPixels()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var version = new AndroidJavaClass("android.os.Build$VERSION"))
                {
                    if (version.GetStatic<int>("SDK_INT") < 30) return -1f;
                }

                using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var window = activity.Call<AndroidJavaObject>("getWindow"))
                using (var decor = window.Call<AndroidJavaObject>("getDecorView"))
                using (var insets = decor.Call<AndroidJavaObject>("getRootWindowInsets"))
                {
                    if (insets == null) return -1f;
                    using (var type = new AndroidJavaClass("android.view.WindowInsets$Type"))
                    {
                        var imeType = type.CallStatic<int>("ime");
                        using (var ime = insets.Call<AndroidJavaObject>("getInsets", imeType))
                        {
                            if (ime == null) return 0f;
                            return ime.Get<int>("bottom");
                        }
                    }
                }
            }
            catch (Exception e)
            {
                if (!_imeWarned)
                {
                    _imeWarned = true;
                    Debug.LogWarning("[MultiTheaterPanel] 读取输入法高度失败：" + e.Message);
                }

                return -1f;
            }
#else
            return -1f;
#endif
        }

        // ------------------------------------------------------------------ 消息渲染

        private void RenderMessages(bool forceScrollBottom)
        {
            if (_messageContent == null) return;
            var prevNorm = _messageScroll != null ? _messageScroll.verticalNormalizedPosition : 0f;
            var near = IsNearBottom(40f);
            MultiUi.DestroyChildren(_messageContent);
            _rows.Clear();
            _typingRow = null;
            _typingText = null;
            _typingCancel = null;

            var vpWidth = _messageViewport != null && _messageViewport.rect.width > 10f
                ? _messageViewport.rect.width : 1400f;
            var total = _messages.Count;
            var max = PageSize * Mathf.Max(1, _page);
            var start = Mathf.Max(0, total - max);
            if (start > 0) BuildLoadOlderRow();
            for (var i = start; i < total; i++) BuildMessageRow(_messages[i], vpWidth);
            if (!string.IsNullOrEmpty(_typingRole)) BuildTypingRow();
            else if (total == 0) BuildEmptyHintRow();

            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(_messageContent);
            Canvas.ForceUpdateCanvases();
            if (_messageScroll != null)
            {
                if (forceScrollBottom || near)
                {
                    _messageScroll.verticalNormalizedPosition = 0f;
                }
                else
                {
                    _messageScroll.verticalNormalizedPosition = prevNorm;
                }
            }
        }

        private bool IsNearBottom(float threshold)
        {
            if (_messageScroll == null || _messageContent == null || _messageViewport == null) return true;
            var contentH = _messageContent.rect.height;
            if (contentH <= _messageViewport.rect.height + 1f) return true;
            return _messageScroll.verticalNormalizedPosition <= 0.02f || threshold <= 0f;
        }

        private StoryFontSettings CurrentFonts()
        {
            if (_controller != null && _controller.CurrentFonts != null) return _controller.CurrentFonts;
            var settings = SettingsStore.Current;
            return settings != null && settings.storyFont != null ? settings.storyFont : new StoryFontSettings();
        }

        private int BubbleFontSize()
        {
            var baseSize = CurrentFonts().size;
            return Mathf.Clamp(Mathf.RoundToInt(baseSize * 1.85f), 18, 36);
        }

        private Font ResolveFont(string content)
        {
            return _font != null ? _font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }

        private void ApplyStoryFont(Text text, string content)
        {
            if (text == null) return;
            var fonts = CurrentFonts();
            StoryFonts.Apply(text, fonts.family, content ?? text.text, _font);
        }

        private string NameForWho(string who)
        {
            if (string.Equals(who, "user", StringComparison.OrdinalIgnoreCase)) return MultiTexts.SpeakerUser;
            if (string.Equals(who, "A", StringComparison.OrdinalIgnoreCase)) return _nameA;
            return _nameB;
        }

        private string AvatarGlyph(string who)
        {
            var name = NameForWho(who);
            return !string.IsNullOrEmpty(name) ? name.Substring(0, 1) : "?";
        }

        private string AvatarKeyForWho(string who)
        {
            if (string.Equals(who, "user", StringComparison.OrdinalIgnoreCase)) return AvatarStore.UserKey;
            var id = string.Equals(who, "A", StringComparison.OrdinalIgnoreCase) ? _modelAId : _modelBId;
            return AvatarStore.KeyForCharacter(id);
        }

        private void BuildMessageRow(MultiMessage message, float viewportWidth)
        {
            var who = message != null ? (message.who ?? "user") : "user";
            var isUser = string.Equals(who, "user", StringComparison.OrdinalIgnoreCase);
            var isB = string.Equals(who, "B", StringComparison.OrdinalIgnoreCase);
            var content = message != null ? (message.content ?? string.Empty) : string.Empty;
            var row = MultiUi.CreateRect(_messageContent, isUser ? "UserRow" : ("Row_" + who));
            var element = row.gameObject.AddComponent<LayoutElement>();
            element.preferredHeight = 80f;
            element.minHeight = 80f;

            const float avatarSize = 48f;
            const float avatarPad = 4f;
            const float avatarGap = 10f;
            const float nameHeight = 26f;
            const float bubblePadX = 18f;
            const float bubblePadY = 10f;
            const float side = avatarPad * 2f + avatarSize + avatarGap;

            var avatar = ChatAvatarView.Create(row, "Avatar", avatarSize, ResolveFont(content),
                AvatarKeyForWho(who), AvatarGlyph(who), isUser);
            var avatarRect = (RectTransform)avatar.transform;
            avatarRect.anchorMin = isUser ? new Vector2(1f, 1f) : new Vector2(0f, 1f);
            avatarRect.anchorMax = avatarRect.anchorMin;
            avatarRect.pivot = avatarRect.anchorMin;
            avatarRect.sizeDelta = new Vector2(avatarSize, avatarSize);
            avatarRect.anchoredPosition = new Vector2(isUser ? -avatarPad : avatarPad, 0f);

            var nameText = MultiUi.CreateText(row, "Speaker", NameForWho(who), 21,
                isUser ? MultiUi.AccentBlue : (isB ? new Color(0.82f, 0.74f, 1f) : MultiUi.AccentBlue),
                isUser ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft);
            var nameRect = nameText.rectTransform;
            nameRect.anchorMin = new Vector2(isUser ? 1f : 0f, 1f);
            nameRect.anchorMax = nameRect.anchorMin;
            nameRect.pivot = nameRect.anchorMin;
            nameRect.sizeDelta = new Vector2(420f, nameHeight);
            nameRect.anchoredPosition = new Vector2(isUser ? -side : side, 0f);
            ApplyStoryFont(nameText, nameText.text);

            var bubble = MultiUi.CreateImage(row, "Bubble", UiSprites.RoundedRect(24, 2));
            bubble.type = Image.Type.Sliced;
            bubble.color = isUser ? MultiUi.BubbleUser : (isB ? MultiUi.BubbleB : MultiUi.BubbleA);
            bubble.raycastTarget = true;
            var copyContent = content;
            var copy = bubble.gameObject.AddComponent<ChatBubbleCopy>();
            copy.Configure(pos => CopyMessage(copyContent));
            var bubbleRect = bubble.rectTransform;
            bubbleRect.anchorMin = new Vector2(isUser ? 1f : 0f, 1f);
            bubbleRect.anchorMax = bubbleRect.anchorMin;
            bubbleRect.pivot = bubbleRect.anchorMin;
            bubbleRect.anchoredPosition = new Vector2(isUser ? -side : side, -nameHeight);

            var text = MultiUi.CreateText(bubble.transform, "Text", content, BubbleFontSize(),
                MultiUi.TextMain, TextAnchor.UpperLeft);
            MultiUi.Stretch(text.rectTransform, bubblePadX, bubblePadX, bubblePadY, bubblePadY);
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.lineSpacing = Mathf.Clamp(CurrentFonts().line, 1f, 2.6f);

            ApplyStoryFont(text, content);
            float width, height;
            MeasureBubble(text, content, viewportWidth, side, bubblePadX, bubblePadY, out width, out height);
            bubbleRect.sizeDelta = new Vector2(width, height);
            var rowHeight = Mathf.Max(avatarSize, nameHeight + height) + 6f;
            element.preferredHeight = rowHeight;
            element.minHeight = rowHeight;
            _rows.Add(new RowInfo
            {
                Who = who,
                Content = content,
                Avatar = avatar,
                Text = text,
                Speaker = NameForWho(who)
            });
        }

        private void MeasureBubble(Text text, string content, float viewportWidth, float reservedSide,
            float padX, float padY, out float width, out float height)
        {
            var fontSize = text.fontSize;
            var maxBubbleWidth = Mathf.Max(160f, Mathf.Min(viewportWidth * 0.72f,
                Mathf.Max(160f, viewportWidth - reservedSide - 12f)));
            var wrapWidth = Mathf.Max(60f, maxBubbleWidth - padX * 2f);
            var generator = text.cachedTextGeneratorForLayout;
            var ppu = text.pixelsPerUnit > 0.0001f ? text.pixelsPerUnit : 1f;
            float natural = 0f;
            if (!string.IsNullOrEmpty(content))
            {
                try
                {
                    var settings = text.GetGenerationSettings(new Vector2(wrapWidth, 0f));
                    settings.horizontalOverflow = HorizontalWrapMode.Overflow;
                    natural = generator.GetPreferredWidth(content, settings) / ppu;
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

            width = Mathf.Clamp(natural + padX * 2f, 90f, maxBubbleWidth);
            var textWidth = Mathf.Max(40f, width - padX * 2f);
            float measured = 0f;
            try
            {
                var wrap = text.GetGenerationSettings(new Vector2(textWidth, 0f));
                wrap.horizontalOverflow = HorizontalWrapMode.Wrap;
                wrap.verticalOverflow = VerticalWrapMode.Overflow;
                measured = generator.GetPreferredHeight(content, wrap) / ppu;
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

            height = Mathf.Ceil(Mathf.Max(fontSize * 1.35f, measured) + padY * 2f);
            width = Mathf.Ceil(width);
        }

        private void BuildLoadOlderRow()
        {
            var row = MultiUi.CreateRect(_messageContent, "LoadOlderRow");
            var element = row.gameObject.AddComponent<LayoutElement>();
            element.preferredHeight = 48f;
            element.minHeight = 48f;
            var button = MultiUi.CreateButton(row, "LoadOlderButton", MultiTexts.LoadOlder, 22,
                new Color(1f, 1f, 1f, 0.10f), MultiUi.TextMain);
            var rect = (RectTransform)button.transform;
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(300f, 40f);
            rect.anchoredPosition = Vector2.zero;
            button.onClick.AddListener(() =>
            {
                _page++;
                RenderMessages(false);
            });
        }

        private void BuildTypingRow()
        {
            _typingRow = MultiUi.CreateRect(_messageContent, "TypingRow").gameObject;
            var element = _typingRow.AddComponent<LayoutElement>();
            element.preferredHeight = 52f;
            element.minHeight = 52f;
            _typingText = MultiUi.CreateText(_typingRow.transform, "TypingText",
                string.Format(MultiTexts.TypingFormat, _typingName), 23,
                new Color(MultiUi.TextSub.r, MultiUi.TextSub.g, MultiUi.TextSub.b, 0.9f), TextAnchor.MiddleLeft);
            _typingText.fontStyle = FontStyle.Italic;
            _typingText.rectTransform.anchorMin = Vector2.zero;
            _typingText.rectTransform.anchorMax = Vector2.one;
            _typingText.rectTransform.offsetMin = new Vector2(64f, 0f);
            _typingText.rectTransform.offsetMax = new Vector2(-150f, 0f);
            _typingCancel = MultiUi.CreateButton(_typingRow.transform, "CancelButton", MultiTexts.Cancel, 22,
                new Color(1f, 1f, 1f, 0.12f), MultiUi.TextMain);
            var cancelRect = (RectTransform)_typingCancel.transform;
            cancelRect.anchorMin = new Vector2(1f, 0.5f);
            cancelRect.anchorMax = new Vector2(1f, 0.5f);
            cancelRect.pivot = new Vector2(1f, 0.5f);
            cancelRect.sizeDelta = new Vector2(126f, 44f);
            cancelRect.anchoredPosition = new Vector2(-6f, 0f);
            _typingCancel.onClick.AddListener(() => { if (CancelHandler != null) CancelHandler(); });
        }

        private void BuildEmptyHintRow()
        {
            var row = MultiUi.CreateRect(_messageContent, "EmptyHintRow");
            var element = row.gameObject.AddComponent<LayoutElement>();
            element.preferredHeight = 90f;
            element.minHeight = 90f;
            var text = MultiUi.CreateText(row, "EmptyHint", MultiTexts.EmptyHint, 25,
                new Color(MultiUi.TextSub.r, MultiUi.TextSub.g, MultiUi.TextSub.b, 0.75f),
                TextAnchor.MiddleCenter);
            MultiUi.Stretch(text.rectTransform, 24f, 24f, 0f, 0f);
        }

        private void CopyMessage(string content)
        {
            if (string.IsNullOrEmpty(content)) return;
            UiClipboard.Copy(content);
            ShowToast(ChatTexts.Copied);
            Debug.Log("CI_MULTI copy len=" + content.Length);
        }

        private void OnDestroy()
        {
            if (_canvasGo != null)
            {
                MultiUi.DestroyObject(_canvasGo);
                _canvasGo = null;
            }
        }
    }
}
