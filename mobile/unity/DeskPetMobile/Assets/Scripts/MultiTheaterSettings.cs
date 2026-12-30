using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using DeskPet.Import;
using DeskPet.Story;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DeskPet
{
    /// <summary>剧场设置视图（multi-only）：紧凑可拖动浮层面板，底部默认覆盖聊天区、上方模型始终可见；
    /// 位置/缩放/偏移、背景、字体/字号/行距、回复方式、第二模型列表、三档画质/B 物理、A/B 人设+独立 API、
    /// 世界设定/动作、头像、历史、模型选择弹窗。</summary>
    [DefaultExecutionOrder(-1000)]
    public sealed class MultiTheaterSettings : MonoBehaviour
    {
        private const int LabelFontSize = 28;
        private const float LabelColumn = 0.145f;
        private const float ControlLeft = 0.15f;
        private const float ControlRight = 0.985f;
        private const float CardWidth = 940f;
        private const float CardHeight = 780f;
        private const float TitleHeight = 100f;
        private const float FooterHeight = 66f;

        private MultiTheaterPanel _panel;
        private StoryView _view;
        private MultiTheaterController _controller;
        private RectTransform _root;
        private RectTransform _card;
        private RectTransform _titleBar;
        private Text _titleText;
        private Button _closeButton;
        private RectTransform _scrollRect;
        private ScrollRect _scroll;
        private RectTransform _scrollBarRect;
        private RectTransform _content;
        private Text _statusText;
        private Button _saveButton;

        private InputField _worldInput;
        private InputField _nameA, _descA, _styleA, _greetingA, _freePromptA, _baseA, _modelA, _keyA;
        private InputField _nameB, _descB, _styleB, _greetingB, _freePromptB, _baseB, _modelB, _keyB;
        private SecretKeyField _keyStateA, _keyStateB;
        private Button _freePromptToggleA, _freePromptToggleB;
        private bool _freePromptEnabledA, _freePromptEnabledB;
        private Text _modeLabel, _secondLabel, _modelALabel, _qualityLabel, _physicsLabel, _scaleLabel, _roleLabel;
        private Text _backgroundLabel, _fontLabel, _sizeLabel, _lineLabel, _positionLabel;
        private Text _globalApiLabel;
        private Text _modelsStatusA, _modelsStatusB;
        private Text[] _avatarStatus = new Text[3];
        private ChatAvatarView[] _avatars = new ChatAvatarView[3];
        private Button[] _avatarClear = new Button[3];
        private Button _modeRandom, _modeRound, _modeDirector;
        private Button _qualityLow, _qualityMid, _qualityHigh, _physicsButton, _exprButton;
        private Button _gazeButton;
        private Text _gazeHint;
        private bool _gazeAi;
        private Button _roleAButton, _roleBButton, _posLeft, _posCenter, _posRight;
        private Button _scaleDown, _scaleUp, _offsetUp, _offsetDown;
        private Button _bgPrev, _bgNext, _bgPick, _bgDefault;
        private Button _sceneLibraryButton, _sceneAiButton;
        private Text _sceneBgHint;
        private bool _bgAi;
        private Button _fontPrev, _fontNext, _fontSizeDown, _fontSizeUp, _lineDown, _lineUp;
        private Button _clearKeyA, _clearKeyB;
        private Button _fetchA, _fetchB;
        private Button _nextModelA, _nextModelB;
        private Button _switchModelAButton, _switchModelButton, _clearHistoryButton, _exportButton, _importButton;
        private Button _newTheaterButton;
        private RectTransform _theatersListRoot;
        private RectTransform _theatersContent;
        private ScrollRect _theatersScroll;
        private Text _currentTheaterInfo;
        private readonly List<string> _theaterRowIds = new List<string>();
        private readonly List<Button> _theaterSwitchButtons = new List<Button>();
        private readonly List<Button> _theaterDeleteButtons = new List<Button>();
        private readonly List<Button> _theaterRenameButtons = new List<Button>();
        private readonly List<Text> _theaterRowTitles = new List<Text>();
        private RectTransform _renameRoot;
        private RectTransform _renameCard;
        private InputField _renameInput;
        private Text _renameHint;
        private Text _renameError;
        private Button _renameOk;
        private Button _renameCancel;
        private string _renameTheaterId = string.Empty;
        private bool _renameSaving;
        private bool _renameSelectAllPending;
        private bool _theaterBusy;
        private int _pickerRole;
        private Text _pickerTitle;

        private RectTransform _modelPickerRoot;
        private RectTransform _pickerCard;
        private RectTransform _pickerContent;
        private Text _pickerEmpty;
        private Button _pickerClose;
        private Button _pickerCancel;
        private readonly Dictionary<string, Sprite> _pickerThumbs = new Dictionary<string, Sprite>();

        private int _modeIndex;
        private bool _exprControl;
        private int _quality;
        private bool _physics;
        private int _selectedRole;
        private string _lastStatus = string.Empty;
        private float _statusUntil;
        private float _imeHeightPx;
        private float _nextImeProbeAt;
        private bool _imeWarned;
        private Vector2 _lastRootSize = new Vector2(-1f, -1f);
        private float _lastKeyboard = -1f;
        private Vector2 _normalPos;
        private bool _hasNormalPos;
        private bool _compact;
        private float _lastFieldActiveAt = -10f;
        private int _suppressBackFrame = -1;
        private InputField _lastFocusedField;
        private InputField _pendingScrollField;
        private float _scrollToFieldAt;
        private InputField[] _fieldsCache;
        private readonly Dictionary<InputField, string> _liveText = new Dictionary<InputField, string>();

        private readonly LlmClient _fetchClient = new LlmClient();
        private bool _fetchPendingA, _fetchPendingB;
        private Task<LlmModelsResult> _fetchTaskA, _fetchTaskB;
        private CancellationTokenSource _fetchCtsA, _fetchCtsB;
        private string _fetchKeyA = string.Empty, _fetchKeyB = string.Empty;
        private List<string> _modelsA = new List<string>();
        private List<string> _modelsB = new List<string>();
        private int _modelIndexA, _modelIndexB;

        public bool IsOpen { get { return _root != null && _root.gameObject.activeSelf; } }
        public bool SceneAiEnabledForTest { get { return _bgAi; } }
        public Button SceneLibraryButtonForTest { get { return _sceneLibraryButton; } }
        public Button SceneAiButtonForTest { get { return _sceneAiButton; } }
        public string SceneBgHintForTest { get { return _sceneBgHint != null ? _sceneBgHint.text : string.Empty; } }
        public string StatusForTest { get { return _statusText != null ? _statusText.text : string.Empty; } }
        public bool IsModelPickerOpen { get { return _modelPickerRoot != null && _modelPickerRoot.gameObject.activeSelf; } }
        public bool IsCompactForTest { get { return _compact; } }
        public RectTransform CardForTest { get { return _card; } }
        public InputField WorldInputForTest { get { return _worldInput; } }
        public InputField NameAInputForTest { get { return _nameA; } }
        public InputField NameBInputForTest { get { return _nameB; } }
        public InputField BaseAInputForTest { get { return _baseA; } }
        public InputField ModelAInputForTest { get { return _modelA; } }
        public InputField KeyAInputForTest { get { return _keyA; } }
        public InputField BaseBInputForTest { get { return _baseB; } }
        public InputField ModelBInputForTest { get { return _modelB; } }
        public InputField KeyBInputForTest { get { return _keyB; } }
        public string KeyAValueForTest { get { return _keyStateA != null ? _keyStateA.Value : string.Empty; } }
        public string KeyBValueForTest { get { return _keyStateB != null ? _keyStateB.Value : string.Empty; } }
        public bool KeyAEditingForTest { get { return _keyStateA != null && _keyStateA.IsEditing; } }
        public bool KeyBEditingForTest { get { return _keyStateB != null && _keyStateB.IsEditing; } }
        public Button FetchAButtonForTest { get { return _fetchA; } }
        public Button FetchBButtonForTest { get { return _fetchB; } }
        public Button SaveButtonForTest { get { return _saveButton; } }
        public Button SwitchModelButtonForTest { get { return _switchModelButton; } }
        public Button SwitchModelAButtonForTest { get { return _switchModelAButton; } }
        public Button NewTheaterButtonForTest { get { return _newTheaterButton; } }
        public Button ClearHistoryButtonForTest { get { return _clearHistoryButton; } }
        public Button ExportButtonForTest { get { return _exportButton; } }
        public Button ImportButtonForTest { get { return _importButton; } }
        public InputField FreePromptAInputForTest { get { return _freePromptA; } }
        public InputField FreePromptBInputForTest { get { return _freePromptB; } }
        public Button FreePromptToggleAForTest { get { return _freePromptToggleA; } }
        public Button FreePromptToggleBForTest { get { return _freePromptToggleB; } }
        public Button ClearKeyAButtonForTest { get { return _clearKeyA; } }
        public Button ClearKeyBButtonForTest { get { return _clearKeyB; } }
        public ScrollRect TheaterListScrollForTest { get { return _theatersScroll; } }
        public RectTransform TheaterListRootForTest { get { return _theatersListRoot; } }
        public int TheaterRowCountForTest { get { return _theaterRowIds.Count; } }
        public string TheaterRowIdForTest(int index)
        {
            return index >= 0 && index < _theaterRowIds.Count ? _theaterRowIds[index] : string.Empty;
        }
        public Button TheaterRowSwitchButtonForTest(int index)
        {
            return index >= 0 && index < _theaterSwitchButtons.Count ? _theaterSwitchButtons[index] : null;
        }
        public Button TheaterRowDeleteButtonForTest(int index)
        {
            return index >= 0 && index < _theaterDeleteButtons.Count ? _theaterDeleteButtons[index] : null;
        }
        public Button TheaterRowRenameButtonForTest(int index)
        {
            return index >= 0 && index < _theaterRenameButtons.Count ? _theaterRenameButtons[index] : null;
        }
        public string TheaterRowTitleForTest(int index)
        {
            return index >= 0 && index < _theaterRowTitles.Count && _theaterRowTitles[index] != null
                ? _theaterRowTitles[index].text : string.Empty;
        }
        public bool IsRenameDialogOpen { get { return _renameRoot != null && _renameRoot.gameObject.activeSelf; } }
        public InputField RenameInputForTest { get { return _renameInput; } }
        public Button RenameConfirmButtonForTest { get { return _renameOk; } }
        public Button RenameCancelButtonForTest { get { return _renameCancel; } }
        public string RenameErrorForTest { get { return _renameError != null ? _renameError.text : string.Empty; } }
        public string RenameHintForTest { get { return _renameHint != null ? _renameHint.text : string.Empty; } }
        public bool IsBusyForTest { get { return _theaterBusy; } }
        public string CurrentTheaterInfoForTest { get { return _currentTheaterInfo != null ? _currentTheaterInfo.text : string.Empty; } }
        public Button ModeRoundButtonForTest { get { return _modeRound; } }
        public Button ModeDirectorButtonForTest { get { return _modeDirector; } }
        public Button PhysicsButtonForTest { get { return _physicsButton; } }
        public Button ExprButtonForTest { get { return _exprButton; } }
        public Button GazeButtonForTest { get { return _gazeButton; } }
        public bool GazeAiEnabledForTest { get { return _gazeAi; } }
        public string GazeHintForTest { get { return _gazeHint != null ? _gazeHint.text : string.Empty; } }
        public Button RoleAButtonForTest { get { return _roleAButton; } }
        public Button RoleBButtonForTest { get { return _roleBButton; } }
        public Button PositionLeftButtonForTest { get { return _posLeft; } }
        public Button PositionCenterButtonForTest { get { return _posCenter; } }
        public Button PositionRightButtonForTest { get { return _posRight; } }
        public Button ScaleUpButtonForTest { get { return _scaleUp; } }
        public Button ScaleDownButtonForTest { get { return _scaleDown; } }
        public Button OffsetUpButtonForTest { get { return _offsetUp; } }
        public Button OffsetDownButtonForTest { get { return _offsetDown; } }
        public Button BackgroundNextButtonForTest { get { return _bgNext; } }
        public Button FontNextButtonForTest { get { return _fontNext; } }
        public Button FontSizeUpButtonForTest { get { return _fontSizeUp; } }
        public Button LineUpButtonForTest { get { return _lineUp; } }
        public Button QualityLowButtonForTest { get { return _qualityLow; } }
        public Button QualityMidButtonForTest { get { return _qualityMid; } }
        public Button QualityHighButtonForTest { get { return _qualityHigh; } }
        public ChatAvatarView AvatarAForTest { get { return _avatars[0]; } }
        public ChatAvatarView AvatarBForTest { get { return _avatars[1]; } }
        public ChatAvatarView AvatarUserForTest { get { return _avatars[2]; } }
        public string SecondModelLabelForTest { get { return _secondLabel != null ? _secondLabel.text : string.Empty; } }
        public string PositionLabelForTest { get { return _positionLabel != null ? _positionLabel.text : string.Empty; } }
        public string ScaleLabelForTest { get { return _scaleLabel != null ? _scaleLabel.text : string.Empty; } }
        public string FontLabelForTest { get { return _fontLabel != null ? _fontLabel.text : string.Empty; } }
        public string BackgroundLabelForTest { get { return _backgroundLabel != null ? _backgroundLabel.text : string.Empty; } }
        public string QualityLabelForTest { get { return _qualityLabel != null ? _qualityLabel.text : string.Empty; } }
        public string PhysicsLabelForTest { get { return _physicsLabel != null ? _physicsLabel.text : string.Empty; } }
        public List<string> FetchedModelsAForTest { get { return _modelsA; } }
        public List<string> FetchedModelsBForTest { get { return _modelsB; } }
        public string ModelsStatusAForTest { get { return _modelsStatusA != null ? _modelsStatusA.text : string.Empty; } }
        public string ModelsStatusBForTest { get { return _modelsStatusB != null ? _modelsStatusB.text : string.Empty; } }

        public void SetKeyEditingForTest(bool isA, bool editing)
        {
            var state = KeyState(isA);
            if (state != null) state.SetEditingForTest(editing);
        }

        public void SetKeyTextForTest(bool isA, string text)
        {
            var state = KeyState(isA);
            if (state != null) state.SetEditingTextForTest(text);
        }

        public void PumpFetchForTest(bool isA, int timeoutMs = 4000)
        {
            var task = isA ? _fetchTaskA : _fetchTaskB;
            if (task == null) return;
            try
            {
                task.Wait(timeoutMs);
            }
            catch (AggregateException)
            {
                // 任务异常由 ProcessFetch 读取结果处理
            }

            ProcessFetch(isA);
        }

        public void Initialize(MultiTheaterPanel panel, StoryView view, MultiTheaterController controller)
        {
            _panel = panel;
            _view = view;
            _controller = controller;
            var rootRect = (RectTransform)transform;
            rootRect.anchorMin = Vector2.zero;
            rootRect.anchorMax = Vector2.one;
            rootRect.offsetMin = Vector2.zero;
            rootRect.offsetMax = Vector2.zero;
            _root = rootRect;
            BuildUi();
            HookFieldTracking();
            _root.gameObject.SetActive(false);
        }

        private void BuildUi()
        {
            var dim = _root.gameObject.AddComponent<Image>();
            dim.color = new Color(0f, 0f, 0f, 0f);
            dim.raycastTarget = true;

            _card = MultiUi.CreateRect(_root, "SettingsCard");
            _card.anchorMin = new Vector2(0.5f, 0.5f);
            _card.anchorMax = new Vector2(0.5f, 0.5f);
            _card.pivot = new Vector2(0.5f, 0.5f);
            _card.sizeDelta = new Vector2(CardWidth, CardHeight);
            _card.anchoredPosition = Vector2.zero;
            var cardImage = _card.gameObject.AddComponent<Image>();
            cardImage.sprite = UiSprites.RoundedRect(36, 2);
            cardImage.type = Image.Type.Sliced;
            cardImage.color = new Color(0.05f, 0.07f, 0.10f, 0.98f);
            cardImage.raycastTarget = true;

            _titleBar = MultiUi.CreateRect(_card, "TitleBar");
            _titleBar.anchorMin = new Vector2(0f, 1f);
            _titleBar.anchorMax = new Vector2(1f, 1f);
            _titleBar.pivot = new Vector2(0.5f, 1f);
            _titleBar.sizeDelta = new Vector2(0f, TitleHeight);
            _titleBar.anchoredPosition = Vector2.zero;
            var titleHit = _titleBar.gameObject.AddComponent<Image>();
            titleHit.color = new Color(0f, 0f, 0f, 0f);
            titleHit.raycastTarget = true;
            var drag = _titleBar.gameObject.AddComponent<SettingsDragHandle>();
            drag.target = _card;
            drag.canvas = GetComponentInParent<Canvas>();
            drag.onMoved = OnCardDragged;

            _titleText = MultiUi.CreateText(_titleBar, "Title", MultiTexts.SettingsTitle, 36, MultiUi.TextMain,
                TextAnchor.MiddleLeft);
            _titleText.rectTransform.anchorMin = new Vector2(0f, 1f);
            _titleText.rectTransform.anchorMax = new Vector2(1f, 1f);
            _titleText.rectTransform.offsetMin = new Vector2(36f, -82f);
            _titleText.rectTransform.offsetMax = new Vector2(-140f, -22f);
            var hint = MultiUi.CreateText(_titleBar, "DragHint", "（" + MultiTexts.SettingsDragHint + "）", 18,
                new Color(MultiUi.TextSub.r, MultiUi.TextSub.g, MultiUi.TextSub.b, 0.78f), TextAnchor.MiddleLeft);
            hint.rectTransform.anchorMin = new Vector2(0f, 1f);
            hint.rectTransform.anchorMax = new Vector2(1f, 1f);
            hint.rectTransform.offsetMin = new Vector2(230f, -68f);
            hint.rectTransform.offsetMax = new Vector2(-110f, -36f);
            _closeButton = MultiUi.CreateButton(_titleBar, "Close", MultiTexts.BackGlyph, 30,
                new Color(1f, 1f, 1f, 0.10f), MultiUi.TextMain);
            var closeRect = (RectTransform)_closeButton.transform;
            closeRect.anchorMin = new Vector2(1f, 1f);
            closeRect.anchorMax = new Vector2(1f, 1f);
            closeRect.pivot = new Vector2(1f, 1f);
            closeRect.sizeDelta = new Vector2(76f, 76f);
            closeRect.anchoredPosition = new Vector2(-24f, -24f);
            _closeButton.onClick.AddListener(Close);

            _scroll = BuildScroll(_card, TitleHeight, FooterHeight);
            _scrollRect = _scroll.GetComponent<RectTransform>();
            _content = _scroll.content as RectTransform;

            BuildPositionSection();
            BuildAppearanceSection();
            BuildModeModelSection();
            BuildRoleSection(true);
            BuildRoleSection(false);
            BuildWorldSection();
            BuildAvatarSection();
            BuildHistorySection();

            var footer = MultiUi.CreateRect(_card, "Footer");
            footer.anchorMin = new Vector2(0f, 0f);
            footer.anchorMax = new Vector2(1f, 0f);
            footer.pivot = new Vector2(0.5f, 0f);
            footer.sizeDelta = new Vector2(0f, FooterHeight);
            footer.anchoredPosition = Vector2.zero;
            _statusText = MultiUi.CreateText(footer, "Status", string.Empty, 20,
                new Color(0.72f, 0.84f, 0.98f, 1f), TextAnchor.MiddleLeft);
            _statusText.rectTransform.anchorMin = new Vector2(0f, 0f);
            _statusText.rectTransform.anchorMax = new Vector2(0.70f, 1f);
            _statusText.rectTransform.offsetMin = new Vector2(24f, 0f);
            _statusText.rectTransform.offsetMax = new Vector2(-8f, 0f);
            _statusText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _statusText.verticalOverflow = VerticalWrapMode.Truncate;
            _saveButton = MultiUi.CreateButton(footer, "SaveButton", MultiTexts.SaveSettings, 24,
                MultiUi.PrimaryButton, Color.white);
            var saveRect = (RectTransform)_saveButton.transform;
            saveRect.anchorMin = new Vector2(1f, 0.5f);
            saveRect.anchorMax = new Vector2(1f, 0.5f);
            saveRect.pivot = new Vector2(1f, 0.5f);
            saveRect.sizeDelta = new Vector2(220f, 46f);
            saveRect.anchoredPosition = new Vector2(-24f, 0f);
            _saveButton.onClick.AddListener(() => SaveFromUi(false));

            BuildModelPicker();
            BuildRenameDialog();
        }

        private ScrollRect BuildScroll(Transform parent, float top, float bottom)
        {
            var scrollGo = MultiUi.CreateRect(parent, "Scroll");
            scrollGo.anchorMin = Vector2.zero;
            scrollGo.anchorMax = Vector2.one;
            scrollGo.offsetMin = new Vector2(10f, bottom);
            scrollGo.offsetMax = new Vector2(-10f, -top);
            var scroll = scrollGo.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 32f;
            scroll.inertia = true;

            var viewport = MultiUi.CreateRect(scrollGo, "Viewport");
            MultiUi.Stretch(viewport, 0f, 0f, 0f, 0f);
            viewport.gameObject.AddComponent<RectMask2D>();
            var hit = viewport.gameObject.AddComponent<Image>();
            hit.color = new Color(0f, 0f, 0f, 0f);
            hit.raycastTarget = true;

            var content = MultiUi.CreateRect(viewport, "Content");
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.anchoredPosition = Vector2.zero;
            content.sizeDelta = Vector2.zero;
            var layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 8f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            layout.padding = new RectOffset(14, 18, 6, 14);
            var fitter = content.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll.viewport = viewport;
            scroll.content = content;
            var bar = AddVerticalScrollbar(parent, scroll, top, bottom, 8f);
            _scrollBarRect = (RectTransform)bar.transform;
            return scroll;
        }

        private static Scrollbar AddVerticalScrollbar(Transform parent, ScrollRect scroll, float top, float bottom,
            float right)
        {
            var track = MultiUi.CreateRect(parent, "Scrollbar");
            track.anchorMin = new Vector2(1f, 0f);
            track.anchorMax = new Vector2(1f, 1f);
            track.pivot = new Vector2(1f, 0.5f);
            track.offsetMin = new Vector2(-right - 12f, bottom + 6f);
            track.offsetMax = new Vector2(-right, -(top + 6f));
            var trackImage = track.gameObject.AddComponent<Image>();
            trackImage.sprite = UiSprites.RoundedRect(10, 2);
            trackImage.type = Image.Type.Sliced;
            trackImage.color = new Color(1f, 1f, 1f, 0.07f);
            trackImage.raycastTarget = true;
            var bar = track.gameObject.AddComponent<Scrollbar>();
            bar.direction = Scrollbar.Direction.BottomToTop;
            bar.transition = Selectable.Transition.None;
            bar.navigation = new Navigation { mode = Navigation.Mode.None };
            var slide = MultiUi.CreateRect(track, "SlidingArea");
            MultiUi.Stretch(slide, 0f, 0f, 0f, 0f);
            var handle = MultiUi.CreateRect(slide, "Handle");
            handle.anchorMin = Vector2.zero;
            handle.anchorMax = Vector2.one;
            handle.offsetMin = Vector2.zero;
            handle.offsetMax = Vector2.zero;
            var handleImage = handle.gameObject.AddComponent<Image>();
            handleImage.sprite = UiSprites.RoundedRect(10, 2);
            handleImage.type = Image.Type.Sliced;
            handleImage.color = new Color(0.62f, 0.72f, 0.86f, 0.62f);
            handleImage.raycastTarget = true;
            bar.handleRect = handle;
            bar.targetGraphic = handleImage;
            bar.value = 1f;
            scroll.verticalScrollbar = bar;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            return bar;
        }

        private RectTransform AddRow(float height, string name = "Row")
        {
            var row = MultiUi.CreateRect(_content, name);
            var element = row.gameObject.AddComponent<LayoutElement>();
            element.preferredHeight = height;
            element.minHeight = height;
            return row;
        }

        private void AddSection(string title)
        {
            var row = AddRow(40f, "Section_" + title);
            var text = MultiUi.CreateText(row, "Title", title, 28, MultiUi.AccentBlue, TextAnchor.MiddleLeft);
            MultiUi.Stretch(text.rectTransform, 8f, 4f, 0f, 0f);
        }

        private Text AddLabel(Transform row, string label)
        {
            var text = MultiUi.CreateText(row, "Label_" + label, label, LabelFontSize, MultiUi.TextMain,
                TextAnchor.MiddleLeft);
            var rect = text.rectTransform;
            rect.anchorMin = new Vector2(0f, 0f);
            rect.anchorMax = new Vector2(LabelColumn, 1f);
            rect.offsetMin = new Vector2(8f, 0f);
            rect.offsetMax = new Vector2(-1f, 0f);
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            return text;
        }

        private Button AddBtn(Transform row, string name, string label, float xMin, float xMax, int size = 24,
            Color? color = null, Color? textColor = null)
        {
            var button = MultiUi.CreateButton(row, name, label, size,
                color ?? MultiUi.SecondaryButton, textColor ?? MultiUi.TextMain);
            var rect = (RectTransform)button.transform;
            rect.anchorMin = new Vector2(xMin, 0f);
            rect.anchorMax = new Vector2(xMax, 1f);
            rect.offsetMin = new Vector2(3f, 4f);
            rect.offsetMax = new Vector2(-3f, -4f);
            var text = button.GetComponentInChildren<Text>();
            if (text != null) text.resizeTextForBestFit = false;
            return button;
        }

        private Text AddVal(Transform row, string name, float xMin, float xMax, TextAnchor align = TextAnchor.MiddleCenter)
        {
            var text = MultiUi.CreateText(row, name, string.Empty, 26, MultiUi.TextMain, align);
            var rect = text.rectTransform;
            rect.anchorMin = new Vector2(xMin, 0f);
            rect.anchorMax = new Vector2(xMax, 1f);
            rect.offsetMin = new Vector2(4f, 0f);
            rect.offsetMax = new Vector2(-4f, 0f);
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            return text;
        }

        private InputField AddFieldRow(string label, string placeholder, string value, bool multiline,
            float height, int charLimit, out RectTransform row)
        {
            return AddFieldRowCore(label, placeholder, value, multiline, height, charLimit, out row, ControlRight);
        }

        private InputField AddFieldRow(string label, string placeholder, string value, bool multiline,
            float height, int charLimit, float fieldMax, out RectTransform row)
        {
            return AddFieldRowCore(label, placeholder, value, multiline, height, charLimit, out row, fieldMax);
        }

        private InputField AddFieldRowCore(string label, string placeholder, string value, bool multiline,
            float height, int charLimit, out RectTransform row, float fieldMax)
        {
            row = AddRow(height, "Field_" + label);
            AddLabel(row, label);
            var field = MultiUi.CreateInputField(row, "Input", placeholder, 24, multiline, charLimit);
            var rect = (RectTransform)field.transform;
            rect.anchorMin = new Vector2(ControlLeft, 0f);
            rect.anchorMax = new Vector2(fieldMax, 1f);
            rect.offsetMin = new Vector2(3f, 3f);
            rect.offsetMax = new Vector2(-3f, -3f);
            if (field.textComponent != null)
            {
                field.textComponent.alignment = multiline ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft;
                field.textComponent.rectTransform.offsetMin = new Vector2(14f, 4f);
                field.textComponent.rectTransform.offsetMax = new Vector2(-14f, -4f);
            }

            if (field.placeholder is Text ph)
            {
                ph.alignment = multiline ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft;
                ph.rectTransform.offsetMin = new Vector2(14f, 4f);
                ph.rectTransform.offsetMax = new Vector2(-14f, -4f);
            }

            field.text = value ?? string.Empty;
            field.contentType = InputField.ContentType.Standard;
            field.keyboardType = TouchScreenKeyboardType.Default;
            return field;
        }

        // ------------------------------------------------------------------ 各区块

        private void BuildPositionSection()
        {
            AddSection("位置 / 缩放");
            var roleRow = AddRow(56f, "RoleRow");
            AddLabel(roleRow, MultiTexts.RoleLabel);
            _roleAButton = AddBtn(roleRow, "RoleA", MultiTexts.RoleAButton, 0.15f, 0.27f);
            _roleBButton = AddBtn(roleRow, "RoleB", MultiTexts.RoleBButton, 0.28f, 0.40f);
            _roleAButton.onClick.AddListener(() => { _controller.SetSelectedRole(0); RefreshAll(); });
            _roleBButton.onClick.AddListener(() => { _controller.SetSelectedRole(1); RefreshAll(); });
            _roleLabel = AddVal(roleRow, "RoleSummary", 0.42f, 0.98f, TextAnchor.MiddleLeft);

            var posRow = AddRow(56f, "PositionRow");
            AddLabel(posRow, MultiTexts.PositionLabel);
            _posLeft = AddBtn(posRow, "PosLeft", MultiTexts.PosLeft, 0.15f, 0.22f);
            _posCenter = AddBtn(posRow, "PosCenter", MultiTexts.PosCenter, 0.225f, 0.295f);
            _posRight = AddBtn(posRow, "PosRight", MultiTexts.PosRight, 0.30f, 0.37f);
            _posLeft.onClick.AddListener(() => { _controller.MoveSelectedRoleToSlot(0); RefreshAll(); });
            _posCenter.onClick.AddListener(() => { _controller.MoveSelectedRoleToSlot(1); RefreshAll(); });
            _posRight.onClick.AddListener(() => { _controller.MoveSelectedRoleToSlot(2); RefreshAll(); });
            _positionLabel = AddVal(posRow, "PosSummary", 0.39f, 0.98f, TextAnchor.MiddleLeft);

            var scaleRow = AddRow(56f, "ScaleRow");
            AddLabel(scaleRow, MultiTexts.ScaleLabel);
            _scaleDown = AddBtn(scaleRow, "ScaleDown", "−", 0.15f, 0.22f, 30);
            _scaleLabel = AddVal(scaleRow, "ScaleValue", 0.23f, 0.38f);
            _scaleUp = AddBtn(scaleRow, "ScaleUp", "+", 0.39f, 0.46f, 30);
            _scaleDown.onClick.AddListener(() => { _controller.ZoomSelectedRole(1f / 1.15f); RefreshAll(); });
            _scaleUp.onClick.AddListener(() => { _controller.ZoomSelectedRole(1.15f); RefreshAll(); });
            var scaleHint = AddVal(scaleRow, "ScaleHint", 0.48f, 0.98f, TextAnchor.MiddleLeft);
            scaleHint.text = "0.20x~9.00x；双指捏合或拖动角色";
            scaleHint.fontSize = 19;
            scaleHint.color = MultiUi.TextSub;

            var offRow = AddRow(56f, "OffsetRow");
            AddLabel(offRow, MultiTexts.OffsetLabel);
            _offsetUp = AddBtn(offRow, "OffsetUp", "↑ 上移", 0.15f, 0.28f);
            _offsetDown = AddBtn(offRow, "OffsetDown", "↓ 下移", 0.29f, 0.42f);
            _offsetUp.onClick.AddListener(() => { _controller.AdjustOffsetY(_selectedRole, 0.05f); RefreshAll(); });
            _offsetDown.onClick.AddListener(() => { _controller.AdjustOffsetY(_selectedRole, -0.05f); RefreshAll(); });
            var offHint = AddVal(offRow, "OffsetHint", 0.44f, 0.98f, TextAnchor.MiddleLeft);
            offHint.text = MultiTexts.OffsetHint + "（左右用左/中/右或拖动）";
            offHint.fontSize = 19;
            offHint.color = MultiUi.TextSub;
        }

        private void BuildAppearanceSection()
        {
            AddSection("背景 / 字体");
            var bgRow = AddRow(56f, "BackgroundRow");
            AddLabel(bgRow, MultiTexts.BackgroundLabel);
            _bgPrev = AddBtn(bgRow, "BgPrev", "‹", 0.15f, 0.22f, 30);
            _backgroundLabel = AddVal(bgRow, "BgValue", 0.225f, 0.40f);
            _bgNext = AddBtn(bgRow, "BgNext", "›", 0.405f, 0.475f, 30);
            _bgPick = AddBtn(bgRow, "BgPick", "选图", 0.50f, 0.63f);
            _bgDefault = AddBtn(bgRow, "BgDefault", "默认", 0.64f, 0.77f);
            _bgPrev.onClick.AddListener(() => { _controller.CycleTheaterBackground(-1); RefreshAll(); });
            _bgNext.onClick.AddListener(() => { _controller.CycleTheaterBackground(1); RefreshAll(); });
            _bgPick.onClick.AddListener(() => { _controller.PickTheaterBackground(); StartCoroutine(RefreshBgLater()); });
            _bgDefault.onClick.AddListener(() => { _controller.SetTheaterBackgroundDefault(); RefreshAll(); });

            var sceneRow = AddRow(56f, "SceneBgRow");
            AddLabel(sceneRow, MultiTexts.SceneBgLabel);
            _sceneLibraryButton = AddBtn(sceneRow, "SceneLibrary", MultiTexts.SceneBgImageLibrary, 0.15f, 0.29f);
            _sceneLibraryButton.onClick.AddListener(() =>
            {
                _controller.OpenSceneImageLibrary();
            });
            _sceneAiButton = AddBtn(sceneRow, "SceneAiToggle",
                MultiTexts.SceneBgAiToggle + "：关", 0.31f, 0.80f, 22);
            _sceneAiButton.onClick.AddListener(() =>
            {
                _bgAi = !_bgAi;
                _controller.SetSceneAiEnabled(_bgAi);
                RefreshAll();
            });
            var sceneHintRow = AddRow(52f, "SceneBgHintRow");
            _sceneBgHint = AddVal(sceneHintRow, "SceneBgHint", 0.02f, 0.98f, TextAnchor.MiddleLeft);
            _sceneBgHint.fontSize = 18;
            _sceneBgHint.color = MultiUi.TextSub;
            _sceneBgHint.horizontalOverflow = HorizontalWrapMode.Wrap;
            _sceneBgHint.verticalOverflow = VerticalWrapMode.Overflow;

            var fontRow = AddRow(56f, "FontRow");
            AddLabel(fontRow, MultiTexts.FontLabel);
            _fontPrev = AddBtn(fontRow, "FontPrev", "‹", 0.15f, 0.22f, 30);
            _fontLabel = AddVal(fontRow, "FontValue", 0.225f, 0.45f);
            _fontNext = AddBtn(fontRow, "FontNext", "›", 0.455f, 0.525f, 30);
            _fontPrev.onClick.AddListener(() => AdjustFont(-1));
            _fontNext.onClick.AddListener(() => AdjustFont(1));

            var sizeRow = AddRow(56f, "FontSizeRow");
            AddLabel(sizeRow, MultiTexts.FontSizeLabel);
            _fontSizeDown = AddBtn(sizeRow, "FontSizeDown", "−", 0.15f, 0.22f, 30);
            _sizeLabel = AddVal(sizeRow, "FontSizeValue", 0.225f, 0.45f);
            _fontSizeUp = AddBtn(sizeRow, "FontSizeUp", "+", 0.455f, 0.525f, 30);
            _fontSizeDown.onClick.AddListener(() => AdjustFontSize(-0.5f));
            _fontSizeUp.onClick.AddListener(() => AdjustFontSize(0.5f));

            var lineRow = AddRow(56f, "LineRow");
            AddLabel(lineRow, MultiTexts.LineLabel);
            _lineDown = AddBtn(lineRow, "LineDown", "−", 0.15f, 0.22f, 30);
            _lineLabel = AddVal(lineRow, "LineValue", 0.225f, 0.45f);
            _lineUp = AddBtn(lineRow, "LineUp", "+", 0.455f, 0.525f, 30);
            _lineDown.onClick.AddListener(() => AdjustLine(-0.1f));
            _lineUp.onClick.AddListener(() => AdjustLine(0.1f));
        }

        private System.Collections.IEnumerator RefreshBgLater()
        {
            yield return new WaitForSecondsRealtime(1.2f);
            if (IsOpen) RefreshAll();
        }

        private void BuildModeModelSection()
        {
            AddSection("回复方式 / 第二模型 / 画质");
            var modeRow = AddRow(56f, "ModeRow");
            AddLabel(modeRow, MultiTexts.ModeLabel);
            _modeRandom = AddBtn(modeRow, "ModeRandom", MultiTexts.ModeRandom, 0.15f, 0.27f);
            _modeRound = AddBtn(modeRow, "ModeRound", MultiTexts.ModeRound, 0.28f, 0.40f);
            _modeDirector = AddBtn(modeRow, "ModeDirector", MultiTexts.ModeDirector, 0.41f, 0.53f);
            _modeRandom.onClick.AddListener(() => { _modeIndex = 0; RefreshAll(); });
            _modeRound.onClick.AddListener(() => { _modeIndex = 1; RefreshAll(); });
            _modeDirector.onClick.AddListener(() => { _modeIndex = 2; RefreshAll(); });
            _modeLabel = AddVal(modeRow, "ModeValue", 0.55f, 0.98f, TextAnchor.MiddleLeft);

            var modeHintRow = AddRow(34f, "ModeHintRow");
            var modeHint = MultiUi.CreateText(modeHintRow, "ModeHint", MultiTexts.ModeDirectorHint, 19,
                MultiUi.TextSub, TextAnchor.MiddleLeft);
            MultiUi.Stretch(modeHint.rectTransform, 8f, 4f, 0f, 0f);

            var modelARow = AddRow(56f, "ModelARow");
            AddLabel(modelARow, MultiTexts.ModelALabel);
            _modelALabel = AddVal(modelARow, "ModelAValue", 0.15f, 0.57f, TextAnchor.MiddleLeft);
            _switchModelAButton = AddBtn(modelARow, "SwitchModelA", MultiTexts.SelectModelButton, 0.59f, 0.77f);
            _switchModelAButton.onClick.AddListener(() => OpenModelPicker(0));
            var modelAHint = AddVal(modelARow, "ModelAHint", 0.79f, 0.98f, TextAnchor.MiddleLeft);
            modelAHint.text = "按剧场保存";
            modelAHint.fontSize = 18;
            modelAHint.color = MultiUi.TextSub;

            var secondRow = AddRow(56f, "SecondModelRow");
            AddLabel(secondRow, MultiTexts.ModelBLabel);
            _secondLabel = AddVal(secondRow, "SecondValue", 0.15f, 0.57f, TextAnchor.MiddleLeft);
            _switchModelButton = AddBtn(secondRow, "SwitchModel", MultiTexts.SelectModelButton, 0.59f, 0.77f);
            _switchModelButton.onClick.AddListener(() => OpenModelPicker(1));
            var secondHint = AddVal(secondRow, "SecondHint", 0.79f, 0.98f, TextAnchor.MiddleLeft);
            secondHint.text = "先放旧 B 再载新 B";
            secondHint.fontSize = 18;
            secondHint.color = MultiUi.TextSub;

            var qRow = AddRow(56f, "QualityRow");
            AddLabel(qRow, MultiTexts.QualityLabel);
            _qualityLow = AddBtn(qRow, "QualityLow", MultiTexts.QualityLow, 0.15f, 0.23f);
            _qualityMid = AddBtn(qRow, "QualityMid", MultiTexts.QualityMid, 0.24f, 0.32f);
            _qualityHigh = AddBtn(qRow, "QualityHigh", MultiTexts.QualityHigh, 0.33f, 0.41f);
            _qualityLow.onClick.AddListener(() => SelectQuality(0));
            _qualityMid.onClick.AddListener(() => SelectQuality(1));
            _qualityHigh.onClick.AddListener(() => SelectQuality(2));
            _qualityLabel = AddVal(qRow, "QualityValue", 0.42f, 0.65f, TextAnchor.MiddleLeft);
            _physicsButton = AddBtn(qRow, "Physics", "B 物理：开", 0.66f, 0.84f);
            _physicsButton.onClick.AddListener(() => { _physics = !_physics; RefreshAll(); });
            _physicsLabel = AddVal(qRow, "PhysicsValue", 0.85f, 0.98f, TextAnchor.MiddleLeft);
        }

        private void BuildRoleSection(bool isA)
        {
            AddSection(isA ? MultiTexts.RoleASection : MultiTexts.RoleBSection);
            RectTransform row;
            if (isA)
            {
                _nameA = AddFieldRow(MultiTexts.PersonaNameLabel, MultiTexts.PersonaNamePlaceholder, string.Empty,
                    false, 54f, ChatConfigStore.MaxNameLength, ControlRight, out row);
                _descA = AddFieldRow(MultiTexts.PersonaDescLabel, MultiTexts.PersonaDescPlaceholder, string.Empty,
                    true, 78f, ChatConfigStore.MaxTextLength, ControlRight, out row);
                _styleA = AddFieldRow(MultiTexts.PersonaStyleLabel, MultiTexts.PersonaStylePlaceholder, string.Empty,
                    true, 70f, ChatConfigStore.MaxTextLength, ControlRight, out row);
                _greetingA = AddFieldRow(MultiTexts.PersonaGreetingLabel, MultiTexts.PersonaGreetingPlaceholder,
                    string.Empty, true, 70f, ChatConfigStore.MaxTextLength, ControlRight, out row);
                var freeToggleRowA = AddRow(52f, "FreePromptToggleRowA");
                AddLabel(freeToggleRowA, MultiTexts.PersonaFreePromptLabel);
                _freePromptToggleA = AddBtn(freeToggleRowA, "FreePromptToggleA",
                    MultiTexts.PersonaFreePromptToggle + "：关", 0.15f, 0.62f, 22);
                _freePromptToggleA.onClick.AddListener(() =>
                {
                    _freePromptEnabledA = !_freePromptEnabledA;
                    RefreshAll();
                });
                _freePromptA = AddFieldRow("提示词", MultiTexts.PersonaFreePromptPlaceholder, string.Empty,
                    true, 84f, ChatConfigStore.MaxFreePromptLength, ControlRight, out row);
                _globalApiLabel = AddVal(AddRow(32f, "GlobalApiRow"), "GlobalApiInfo", 0.02f, 0.98f, TextAnchor.MiddleLeft);
                _globalApiLabel.fontSize = 19;
                _globalApiLabel.color = MultiUi.TextSub;
                _baseA = AddFieldRow(MultiTexts.ApiBaseLabel, MultiTexts.ApiBasePlaceholder, string.Empty,
                    false, 54f, 512, ControlRight, out row);
                _modelA = AddFieldRow(MultiTexts.ApiModelLabel, MultiTexts.ApiModelPlaceholder, string.Empty,
                    false, 54f, 256, ControlRight, out row);
                var fetchRowA = AddRow(56f, "FetchRowA");
                AddLabel(fetchRowA, "拉取");
                _fetchA = AddBtn(fetchRowA, "FetchA", MultiTexts.ApiFetchModels, 0.15f, 0.29f);
                _fetchA.onClick.AddListener(() => FetchModels(true));
                _modelsStatusA = AddVal(fetchRowA, "ModelsStatusA", 0.30f, 0.68f, TextAnchor.MiddleLeft);
                _nextModelA = AddBtn(fetchRowA, "NextModelA", "用下一个", 0.69f, 0.83f);
                _nextModelA.onClick.AddListener(() => CycleFetchedModel(true));
                _nextModelA.gameObject.SetActive(false);
                _keyA = AddFieldRow(MultiTexts.ApiKeyLabel, MultiTexts.ApiKeyPlaceholder, string.Empty,
                    false, 54f, 512, 0.82f, out row);
                _keyStateA = new SecretKeyField(_keyA);
                _clearKeyA = AddBtn(row, "ClearKeyA", "清除", 0.84f, 0.93f, 22);
                _clearKeyA.onClick.AddListener(() => ClearRoleKey(true));
            }
            else
            {
                _nameB = AddFieldRow(MultiTexts.PersonaNameLabel, MultiTexts.PersonaNamePlaceholder, string.Empty,
                    false, 54f, ChatConfigStore.MaxNameLength, ControlRight, out row);
                _descB = AddFieldRow(MultiTexts.PersonaDescLabel, MultiTexts.PersonaDescPlaceholder, string.Empty,
                    true, 78f, ChatConfigStore.MaxTextLength, ControlRight, out row);
                _styleB = AddFieldRow(MultiTexts.PersonaStyleLabel, MultiTexts.PersonaStylePlaceholder, string.Empty,
                    true, 70f, ChatConfigStore.MaxTextLength, ControlRight, out row);
                _greetingB = AddFieldRow(MultiTexts.PersonaGreetingLabel, MultiTexts.PersonaGreetingPlaceholder,
                    string.Empty, true, 70f, ChatConfigStore.MaxTextLength, ControlRight, out row);
                var freeToggleRowB = AddRow(52f, "FreePromptToggleRowB");
                AddLabel(freeToggleRowB, MultiTexts.PersonaFreePromptLabel);
                _freePromptToggleB = AddBtn(freeToggleRowB, "FreePromptToggleB",
                    MultiTexts.PersonaFreePromptToggle + "：关", 0.15f, 0.62f, 22);
                _freePromptToggleB.onClick.AddListener(() =>
                {
                    _freePromptEnabledB = !_freePromptEnabledB;
                    RefreshAll();
                });
                _freePromptB = AddFieldRow("提示词", MultiTexts.PersonaFreePromptPlaceholder, string.Empty,
                    true, 84f, ChatConfigStore.MaxFreePromptLength, ControlRight, out row);
                _baseB = AddFieldRow(MultiTexts.ApiBaseLabel, MultiTexts.ApiBasePlaceholder, string.Empty,
                    false, 54f, 512, ControlRight, out row);
                _modelB = AddFieldRow(MultiTexts.ApiModelLabel, MultiTexts.ApiModelPlaceholder, string.Empty,
                    false, 54f, 256, ControlRight, out row);
                var fetchRowB = AddRow(56f, "FetchRowB");
                AddLabel(fetchRowB, "拉取");
                _fetchB = AddBtn(fetchRowB, "FetchB", MultiTexts.ApiFetchModels, 0.15f, 0.29f);
                _fetchB.onClick.AddListener(() => FetchModels(false));
                _modelsStatusB = AddVal(fetchRowB, "ModelsStatusB", 0.30f, 0.68f, TextAnchor.MiddleLeft);
                _nextModelB = AddBtn(fetchRowB, "NextModelB", "用下一个", 0.69f, 0.83f);
                _nextModelB.onClick.AddListener(() => CycleFetchedModel(false));
                _nextModelB.gameObject.SetActive(false);
                _keyB = AddFieldRow(MultiTexts.ApiKeyLabel, MultiTexts.ApiKeyPlaceholder, string.Empty,
                    false, 54f, 512, 0.82f, out row);
                _keyStateB = new SecretKeyField(_keyB);
                _clearKeyB = AddBtn(row, "ClearKeyB", "清除", 0.84f, 0.93f, 22);
                _clearKeyB.onClick.AddListener(() => ClearRoleKey(false));
            }
        }

        private void BuildWorldSection()
        {
            AddSection("世界设定 / 动作");
            RectTransform row;
            _worldInput = AddFieldRow(MultiTexts.WorldLabel, MultiTexts.WorldPlaceholder, string.Empty,
                true, 100f, ChatConfigStore.MaxTextLength * 2, ControlRight, out row);
            var exprRow = AddRow(56f, "ExprRow");
            AddLabel(exprRow, "动作");
            _exprButton = AddBtn(exprRow, "ExprButton", MultiTexts.ExprToggleLabel + "：开", 0.15f, 0.72f);
            _exprButton.onClick.AddListener(() => { _exprControl = !_exprControl; RefreshAll(); });

            var gazeRow = AddRow(56f, "GazeRow");
            AddLabel(gazeRow, "对话");
            _gazeButton = AddBtn(gazeRow, "GazeButton", MultiTexts.GazeToggleLabel + "：开", 0.15f, 0.72f);
            _gazeButton.onClick.AddListener(() =>
            {
                _gazeAi = !_gazeAi;
                _controller.SetGazeAutoEnabled(_gazeAi);
                RefreshAll();
            });
            var gazeHintRow = AddRow(64f, "GazeHintRow");
            _gazeHint = AddVal(gazeHintRow, "GazeHint", 0.02f, 0.98f, TextAnchor.MiddleLeft);
            _gazeHint.fontSize = 18;
            _gazeHint.color = MultiUi.TextSub;
            _gazeHint.horizontalOverflow = HorizontalWrapMode.Wrap;
            _gazeHint.verticalOverflow = VerticalWrapMode.Overflow;
            _gazeHint.text = MultiTexts.GazeToggleHint;
        }

        private void BuildAvatarSection()
        {
            AddSection(MultiTexts.AvatarSection);
            BuildAvatarRow(0, MultiTexts.AvatarA);
            BuildAvatarRow(1, MultiTexts.AvatarB);
            BuildAvatarRow(2, MultiTexts.AvatarUser);
        }

        private void BuildAvatarRow(int role, string label)
        {
            var row = AddRow(68f, "AvatarRow_" + role);
            AddLabel(row, label);
            var previewRect = MultiUi.CreateRect(row, "Preview");
            previewRect.anchorMin = new Vector2(0.15f, 0.5f);
            previewRect.anchorMax = new Vector2(0.15f, 0.5f);
            previewRect.pivot = new Vector2(0f, 0.5f);
            previewRect.sizeDelta = new Vector2(56f, 56f);
            previewRect.anchoredPosition = new Vector2(4f, 0f);
            _avatars[role] = ChatAvatarView.Create(previewRect, "Avatar", 56f,
                Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"), string.Empty, "?", role == 2);
            var previewChild = (RectTransform)_avatars[role].transform;
            previewChild.anchorMin = Vector2.zero;
            previewChild.anchorMax = Vector2.one;
            previewChild.offsetMin = Vector2.zero;
            previewChild.offsetMax = Vector2.zero;
            var status = AddVal(row, "AvatarStatus_" + role, 0.23f, 0.62f, TextAnchor.MiddleLeft);
            _avatarStatus[role] = status;
            var choose = AddBtn(row, "AvatarChoose_" + role, MultiTexts.AvatarChoose, 0.68f, 0.82f);
            choose.onClick.AddListener(() => _controller.PickAvatar(role));
            _avatarClear[role] = AddBtn(row, "AvatarClear_" + role, MultiTexts.AvatarClear, 0.83f, 0.97f);
            var r = role;
            _avatarClear[role].onClick.AddListener(() => _controller.ClearAvatar(r));
        }

        private void BuildHistorySection()
        {
            AddSection(MultiTexts.HistorySection);
            _currentTheaterInfo = AddVal(AddRow(32f, "CurrentTheaterInfoRow"), "CurrentTheaterInfo",
                0.02f, 0.98f, TextAnchor.MiddleLeft);
            _currentTheaterInfo.fontSize = 18;
            _currentTheaterInfo.color = MultiUi.TextSub;

            var row = AddRow(56f, "HistoryButtons");
            AddLabel(row, "记录");
            _newTheaterButton = AddBtn(row, "NewTheater", MultiTexts.NewTheater, 0.15f, 0.34f, 22,
                new Color(0.20f, 0.45f, 0.78f, 0.95f), Color.white);
            _newTheaterButton.onClick.AddListener(OnNewTheaterClicked);
            _exportButton = AddBtn(row, "ExportHistory", MultiTexts.ExportRecord, 0.345f, 0.53f, 22);
            _exportButton.onClick.AddListener(() => _controller.ExportHistory());
            _importButton = AddBtn(row, "ImportHistory", MultiTexts.ImportRecord, 0.535f, 0.72f, 22);
            _importButton.onClick.AddListener(() => _controller.PickImportHistory());
            _clearHistoryButton = AddBtn(row, "ClearHistory", MultiTexts.ClearHistory, 0.725f, 0.91f, 22,
                new Color(0.58f, 0.20f, 0.20f, 0.9f), Color.white);
            _clearHistoryButton.onClick.AddListener(ConfirmClearHistory);

            _theatersListRoot = AddRow(340f, "TheatersList");
            var listBg = _theatersListRoot.gameObject.AddComponent<Image>();
            listBg.sprite = UiSprites.RoundedRect(22, 2);
            listBg.type = Image.Type.Sliced;
            listBg.color = new Color(1f, 1f, 1f, 0.05f);
            listBg.raycastTarget = true;

            var scrollGo = MultiUi.CreateRect(_theatersListRoot, "Scroll");
            MultiUi.Stretch(scrollGo, 4f, -4f, 4f, -4f);
            _theatersScroll = scrollGo.gameObject.AddComponent<ScrollRect>();
            _theatersScroll.horizontal = false;
            _theatersScroll.vertical = true;
            _theatersScroll.movementType = ScrollRect.MovementType.Clamped;
            _theatersScroll.scrollSensitivity = 30f;
            _theatersScroll.inertia = true;

            var viewport = MultiUi.CreateRect(scrollGo, "Viewport");
            MultiUi.Stretch(viewport, 0f, 0f, 0f, 0f);
            viewport.gameObject.AddComponent<RectMask2D>();
            var viewportHit = viewport.gameObject.AddComponent<Image>();
            viewportHit.color = new Color(0f, 0f, 0f, 0f);
            viewportHit.raycastTarget = true;

            _theatersContent = MultiUi.CreateRect(viewport, "Content");
            _theatersContent.anchorMin = new Vector2(0f, 1f);
            _theatersContent.anchorMax = new Vector2(1f, 1f);
            _theatersContent.pivot = new Vector2(0.5f, 1f);
            _theatersContent.anchoredPosition = Vector2.zero;
            _theatersContent.sizeDelta = Vector2.zero;
            var layout = _theatersContent.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 8f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            layout.padding = new RectOffset(8, 8, 8, 8);
            var fitter = _theatersContent.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            _theatersScroll.viewport = viewport;
            _theatersScroll.content = _theatersContent;
            AddVerticalScrollbar(_theatersListRoot, _theatersScroll, 6f, 6f, 4f);
        }

        private void RefreshTheaterList()
        {
            if (_theatersContent == null) return;
            MultiUi.DestroyChildren(_theatersContent);
            _theaterRowIds.Clear();
            _theaterSwitchButtons.Clear();
            _theaterDeleteButtons.Clear();
            _theaterRenameButtons.Clear();
            _theaterRowTitles.Clear();
            var list = ChatConfigStore.EnsureMultiTheaters(null, null);
            var currentId = list.currentTheaterId;
            var theaters = new List<MultiTheaterInfo>(list.theaters);
            theaters.Sort((a, b) =>
            {
                var aCurrent = string.Equals(a.id, currentId, StringComparison.Ordinal);
                var bCurrent = string.Equals(b.id, currentId, StringComparison.Ordinal);
                if (aCurrent != bCurrent) return aCurrent ? -1 : 1;
                var cmp = b.updatedAt.CompareTo(a.updatedAt);
                if (cmp != 0) return cmp;
                return string.CompareOrdinal(a.id, b.id);
            });

            for (var i = 0; i < theaters.Count; i++)
            {
                var theater = theaters[i];
                var isCurrent = string.Equals(theater.id, currentId, StringComparison.Ordinal);
                var row = MultiUi.CreateRect(_theatersContent, "TheaterRow_" + theater.id);
                var le = row.gameObject.AddComponent<LayoutElement>();
                le.preferredHeight = 96f;
                le.minHeight = 96f;
                var rowBg = row.gameObject.AddComponent<Image>();
                rowBg.sprite = UiSprites.RoundedRect(18, 2);
                rowBg.type = Image.Type.Sliced;
                rowBg.color = isCurrent ? new Color(0.20f, 0.45f, 0.78f, 0.34f)
                    : new Color(1f, 1f, 1f, 0.06f);
                rowBg.raycastTarget = false;

                var title = MultiUi.CreateText(row, "TheaterTitle", theater.title, 26,
                    isCurrent ? MultiUi.TextMain : new Color(0.86f, 0.91f, 0.98f, 1f), TextAnchor.MiddleLeft);
                var titleRect = title.rectTransform;
                titleRect.anchorMin = new Vector2(0f, 0.42f);
                titleRect.anchorMax = new Vector2(1f, 1f);
                titleRect.offsetMin = new Vector2(16f, 0f);
                titleRect.offsetMax = new Vector2(-360f, -4f);
                title.horizontalOverflow = HorizontalWrapMode.Wrap;
                title.verticalOverflow = VerticalWrapMode.Truncate;
                title.resizeTextForBestFit = true;
                title.resizeTextMinSize = 16;
                title.resizeTextMaxSize = 26;

                var sub = MultiUi.CreateText(row, "TheaterSub",
                    ShortModelId(theater.modelAId) + " × " + ShortModelId(theater.modelBId)
                    + " · " + theater.modelAName + " × " + theater.modelBName, 17, MultiUi.TextSub,
                    TextAnchor.MiddleLeft);
                var subRect = sub.rectTransform;
                subRect.anchorMin = new Vector2(0f, 0f);
                subRect.anchorMax = new Vector2(1f, 0.42f);
                subRect.offsetMin = new Vector2(16f, 6f);
                subRect.offsetMax = new Vector2(-360f, 0f);
                sub.horizontalOverflow = HorizontalWrapMode.Wrap;
                sub.verticalOverflow = VerticalWrapMode.Truncate;

                var renameButton = AddBtn(row, "RenameButton", MultiTexts.RenameTheater,
                    0.60f, 0.72f, 21);
                renameButton.interactable = !_theaterBusy;
                var renameId = theater.id;
                var renameTitle = theater.title;
                renameButton.onClick.AddListener(() => RequestRenameTheater(renameId, renameTitle));

                var switchButton = AddBtn(row, "SwitchButton",
                    isCurrent ? MultiTexts.CurrentTheaterTag : MultiTexts.SwitchTheater, 0.73f, 0.845f, 21,
                    isCurrent ? new Color(1f, 1f, 1f, 0.10f) : new Color(0.20f, 0.45f, 0.78f, 0.86f));
                switchButton.interactable = !isCurrent && !_theaterBusy;
                var switchId = theater.id;
                switchButton.onClick.AddListener(() => OnSwitchTheaterRow(switchId));

                var deleteButton = AddBtn(row, "DeleteButton", MultiTexts.DeleteTheater, 0.855f, 0.97f, 21,
                    new Color(0.55f, 0.20f, 0.20f, 0.82f), Color.white);
                deleteButton.interactable = !_theaterBusy;
                var deleteId = theater.id;
                var deleteTitle = theater.title;
                deleteButton.onClick.AddListener(() => RequestDeleteTheater(deleteId, deleteTitle));

                _theaterRowIds.Add(theater.id);
                _theaterSwitchButtons.Add(switchButton);
                _theaterDeleteButtons.Add(deleteButton);
                _theaterRenameButtons.Add(renameButton);
                _theaterRowTitles.Add(title);
            }

            Canvas.ForceUpdateCanvases();
            if (_theatersScroll != null && _theatersContent != null)
            {
                var viewport = _theatersScroll.viewport;
                var fits = viewport == null || _theatersContent.rect.height <= viewport.rect.height + 1f;
                _theatersScroll.enabled = !fits;
                if (!fits) _theatersScroll.verticalNormalizedPosition = 1f;
            }
        }

        private static string ShortModelId(string id)
        {
            var value = id ?? string.Empty;
            if (value.Length == 0) return "内置";
            return value.Length > 8 ? value.Substring(value.Length - 8) : value;
        }

        private void OnNewTheaterClicked()
        {
            if (_theaterBusy || _controller == null) return;
            _controller.CreateTheater();
            if (IsOpen) RefreshAll();
        }

        private void OnSwitchTheaterRow(string id)
        {
            if (_theaterBusy || _controller == null) return;
            if (string.Equals(id, _controller.CurrentTheaterId, StringComparison.Ordinal)) return;
            _controller.SwitchTheater(id);
            if (IsOpen) RefreshAll();
        }

        private void RequestDeleteTheater(string id, string title)
        {
            if (_theaterBusy || _panel == null || _controller == null) return;
            var deleteId = id;
            _panel.ShowConfirmCard(MultiTexts.DeleteTheaterConfirmTitle,
                string.Format(MultiTexts.DeleteTheaterConfirmBodyFormat, title ?? string.Empty),
                MultiTexts.DeleteTheaterConfirmOk, () =>
                {
                    if (_theaterBusy || _controller == null) return;
                    _controller.DeleteTheater(deleteId);
                    if (IsOpen) RefreshAll();
                });
        }

        private void BuildRenameDialog()
        {
            _renameRoot = MultiUi.CreateRect(_root, "RenameOverlay");
            MultiUi.Stretch(_renameRoot, 0f, 0f, 0f, 0f);
            var dim = _renameRoot.gameObject.AddComponent<Image>();
            dim.color = new Color(0f, 0f, 0f, 0.56f);
            dim.raycastTarget = true;
            _renameRoot.gameObject.SetActive(false);

            _renameCard = MultiUi.CreateRect(_renameRoot, "RenameCard");
            _renameCard.anchorMin = new Vector2(0.5f, 0.5f);
            _renameCard.anchorMax = new Vector2(0.5f, 0.5f);
            _renameCard.pivot = new Vector2(0.5f, 0.5f);
            _renameCard.sizeDelta = new Vector2(760f, 320f);
            _renameCard.anchoredPosition = Vector2.zero;
            var bg = _renameCard.gameObject.AddComponent<Image>();
            bg.sprite = UiSprites.RoundedRect(28, 2);
            bg.type = Image.Type.Sliced;
            bg.color = MultiUi.PanelColor;
            bg.raycastTarget = true;

            var title = MultiUi.CreateText(_renameCard, "Title", MultiTexts.RenameTheaterTitle, 30,
                MultiUi.TextMain, TextAnchor.MiddleLeft);
            title.rectTransform.anchorMin = new Vector2(0f, 1f);
            title.rectTransform.anchorMax = new Vector2(1f, 1f);
            title.rectTransform.offsetMin = new Vector2(28f, -64f);
            title.rectTransform.offsetMax = new Vector2(-28f, -12f);

            _renameInput = MultiUi.CreateInputField(_renameCard, "RenameInput",
                MultiTexts.RenameTheaterPlaceholder, 28, false, ChatConfigStore.SessionTitleMaxLength);
            var inputRect = (RectTransform)_renameInput.transform;
            inputRect.anchorMin = new Vector2(0f, 1f);
            inputRect.anchorMax = new Vector2(1f, 1f);
            inputRect.pivot = new Vector2(0.5f, 1f);
            inputRect.offsetMin = new Vector2(28f, -146f);
            inputRect.offsetMax = new Vector2(-28f, -78f);
            if (_renameInput.textComponent != null)
            {
                _renameInput.textComponent.alignment = TextAnchor.MiddleLeft;
                MultiUi.Stretch(_renameInput.textComponent.rectTransform, 16f, 16f, 4f, 4f);
            }

            if (_renameInput.placeholder != null)
            {
                var placeholderText = _renameInput.placeholder as Text;
                if (placeholderText != null)
                {
                    placeholderText.alignment = TextAnchor.MiddleLeft;
                    MultiUi.Stretch(placeholderText.rectTransform, 16f, 16f, 4f, 4f);
                }
            }

            _renameInput.onValueChanged.AddListener(OnRenameInputChanged);

            _renameHint = MultiUi.CreateText(_renameCard, "Hint", string.Empty, 19, MultiUi.TextSub,
                TextAnchor.MiddleLeft);
            _renameHint.rectTransform.anchorMin = new Vector2(0f, 1f);
            _renameHint.rectTransform.anchorMax = new Vector2(1f, 1f);
            _renameHint.rectTransform.offsetMin = new Vector2(30f, -178f);
            _renameHint.rectTransform.offsetMax = new Vector2(-30f, -150f);

            _renameError = MultiUi.CreateText(_renameCard, "Error", string.Empty, 19,
                new Color(1f, 0.62f, 0.58f, 1f), TextAnchor.MiddleLeft);
            _renameError.rectTransform.anchorMin = new Vector2(0f, 0f);
            _renameError.rectTransform.anchorMax = new Vector2(1f, 0f);
            _renameError.rectTransform.offsetMin = new Vector2(30f, 70f);
            _renameError.rectTransform.offsetMax = new Vector2(-30f, 98f);

            _renameCancel = MultiUi.CreateButton(_renameCard, "Cancel", MultiTexts.RenameTheaterCancel, 24,
                MultiUi.SecondaryButton, MultiUi.TextMain);
            var cancelRect = (RectTransform)_renameCancel.transform;
            cancelRect.anchorMin = new Vector2(0f, 0f);
            cancelRect.anchorMax = new Vector2(0f, 0f);
            cancelRect.pivot = new Vector2(0f, 0f);
            cancelRect.sizeDelta = new Vector2(200f, 48f);
            cancelRect.anchoredPosition = new Vector2(24f, 14f);
            _renameCancel.onClick.AddListener(CancelRenameTheater);

            _renameOk = MultiUi.CreateButton(_renameCard, "Ok", MultiTexts.RenameTheaterConfirm, 24,
                MultiUi.PrimaryButton, Color.white);
            var okRect = (RectTransform)_renameOk.transform;
            okRect.anchorMin = new Vector2(1f, 0f);
            okRect.anchorMax = new Vector2(1f, 0f);
            okRect.pivot = new Vector2(1f, 0f);
            okRect.sizeDelta = new Vector2(200f, 48f);
            okRect.anchoredPosition = new Vector2(-24f, 14f);
            _renameOk.onClick.AddListener(ConfirmRenameTheater);
        }

        private void ApplyRenameLayout(Vector2 rootSize, float keyboard)
        {
            if (_renameCard == null) return;
            var width = Mathf.Min(760f, Mathf.Max(260f, rootSize.x * 0.90f));
            var height = Mathf.Min(320f, Mathf.Max(260f, rootSize.y - keyboard - 16f));
            _renameCard.sizeDelta = new Vector2(width, height);
            _renameCard.anchoredPosition = new Vector2(0f, keyboard * 0.5f);
        }

        private void RequestRenameTheater(string id, string title)
        {
            if (_renameRoot == null || _theaterBusy || _controller == null || _controller.IsTheaterLoading) return;
            if (IsModelPickerOpen) CloseModelPicker();
            _renameTheaterId = id ?? string.Empty;
            _renameSaving = false;
            _renameSelectAllPending = true;
            var initial = title ?? string.Empty;
            _renameInput.SetTextWithoutNotify(initial);
            _liveText[_renameInput] = initial;
            _renameRoot.gameObject.SetActive(true);
            _renameRoot.SetAsLastSibling();
            ValidateRenameInput();
            ApplyCardLayout();
            _renameInput.ActivateInputField();
            _renameInput.Select();
            SelectAllRenameInput();
            if (isActiveAndEnabled && Application.isPlaying) StartCoroutine(FocusRenameNextFrame());
            Debug.Log("CI_MULTI_THEATER_RENAME_OPEN id=[" + _renameTheaterId + "]");
        }

        private System.Collections.IEnumerator FocusRenameNextFrame()
        {
            yield return null;
            if (_renameInput != null && IsRenameDialogOpen)
            {
                _renameInput.ActivateInputField();
                _renameInput.Select();
                SelectAllRenameInput();
                yield return null;
                if (_renameInput != null && IsRenameDialogOpen && _renameInput.isFocused)
                {
                    SelectAllRenameInput();
                }
            }
        }

        private void SelectAllRenameInput()
        {
            if (!Application.isPlaying || _renameInput == null) return;
            var length = _renameInput.text != null ? _renameInput.text.Length : 0;
            _renameInput.caretPosition = length;
            _renameInput.selectionAnchorPosition = 0;
            _renameInput.selectionFocusPosition = length;
        }

        private void OnRenameInputChanged(string value)
        {
            if (_renameInput != null) _liveText[_renameInput] = value ?? string.Empty;
            _renameSelectAllPending = false;
            ValidateRenameInput();
        }

        private bool ValidateRenameInput()
        {
            if (_renameInput == null) return false;
            var raw = _renameInput.text ?? string.Empty;
            var singleLine = raw.Replace('\r', ' ').Replace('\n', ' ').Trim();
            var length = singleLine.Length;
            var max = ChatConfigStore.SessionTitleMaxLength;
            var error = string.Empty;
            if (length == 0) error = MultiTexts.RenameTheaterEmpty;
            else if (length > max) error = string.Format(MultiTexts.RenameTheaterTooLongFormat, max);
            if (_renameHint != null)
            {
                _renameHint.text = string.Format(MultiTexts.RenameTheaterHintFormat, max, length);
                if (length >= max) _renameHint.text += "，已达上限";
            }

            if (_renameError != null) _renameError.text = error;
            var valid = error.Length == 0 && !_renameSaving;
            if (_renameOk != null) _renameOk.interactable = valid;
            return valid;
        }

        private void ConfirmRenameTheater()
        {
            if (_theaterBusy || _controller == null || _controller.IsTheaterLoading || _renameSaving) return;
            if (!ValidateRenameInput()) return;
            var id = _renameTheaterId;
            var raw = _renameInput != null ? (_renameInput.text ?? string.Empty) : string.Empty;
            var title = raw.Replace('\r', ' ').Replace('\n', ' ').Trim();
            _renameSaving = true;
            if (_renameOk != null) _renameOk.interactable = false;
            string error;
            var ok = _controller.RenameTheater(id, title, out error);
            _renameSaving = false;
            if (!ok)
            {
                var message = string.IsNullOrEmpty(error) ? MultiTexts.RenameTheaterSaveFailed : error;
                if (_renameError != null) _renameError.text = message;
                if (_renameOk != null) _renameOk.interactable = true;
                SetStatus(message, true);
                Debug.Log("CI_MULTI_THEATER_RENAME_FAIL id=[" + id + "] error=[" + message + "]");
                return;
            }

            CloseRenameDialog();
            if (IsOpen)
            {
                RefreshTheaterList();
                RefreshAll();
            }

            SetStatus(MultiTexts.RenameTheaterDoneToast, false);
            Debug.Log("CI_MULTI_THEATER_RENAME_UI_DONE id=[" + id + "] title=[" + title + "]");
        }

        private void CancelRenameTheater()
        {
            if (!IsRenameDialogOpen) return;
            var id = _renameTheaterId;
            CloseRenameDialog();
            SetStatus(MultiTexts.RenameTheaterCancelledToast, false);
            Debug.Log("CI_MULTI_THEATER_RENAME_CANCEL id=[" + id + "]");
        }

        private void CloseRenameDialog()
        {
            if (_renameRoot == null) return;
            if (_renameInput != null) _renameInput.DeactivateInputField();
            if (_renameRoot.gameObject.activeSelf)
            {
                _renameRoot.gameObject.SetActive(false);
                DeactivateAllFields();
            }

            _renameTheaterId = string.Empty;
            _renameSaving = false;
            _renameSelectAllPending = false;
            if (_renameError != null) _renameError.text = string.Empty;
        }

        private void BuildModelPicker()
        {
            _modelPickerRoot = MultiUi.CreateRect(_root, "ModelPickerOverlay");
            MultiUi.Stretch(_modelPickerRoot, 0f, 0f, 0f, 0f);
            var dim = _modelPickerRoot.gameObject.AddComponent<Image>();
            dim.color = new Color(0f, 0f, 0f, 0.55f);
            dim.raycastTarget = true;
            _modelPickerRoot.gameObject.SetActive(false);

            _pickerCard = MultiUi.CreateRect(_modelPickerRoot, "PickerCard");
            _pickerCard.anchorMin = new Vector2(0.5f, 0.5f);
            _pickerCard.anchorMax = new Vector2(0.5f, 0.5f);
            _pickerCard.pivot = new Vector2(0.5f, 0.5f);
            _pickerCard.sizeDelta = new Vector2(820f, 560f);
            var bg = _pickerCard.gameObject.AddComponent<Image>();
            bg.sprite = UiSprites.RoundedRect(34, 2);
            bg.type = Image.Type.Sliced;
            bg.color = MultiUi.PanelColor;
            bg.raycastTarget = true;

            var title = MultiUi.CreateText(_pickerCard, "Title", MultiTexts.ModelPickerTitle, 30,
                MultiUi.TextMain, TextAnchor.MiddleLeft);
            _pickerTitle = title;
            title.rectTransform.anchorMin = new Vector2(0f, 1f);
            title.rectTransform.anchorMax = new Vector2(1f, 1f);
            title.rectTransform.offsetMin = new Vector2(24f, -58f);
            title.rectTransform.offsetMax = new Vector2(-76f, -12f);
            _pickerClose = MultiUi.CreateButton(_pickerCard, "Close", MultiTexts.BackGlyph, 26,
                new Color(1f, 1f, 1f, 0.10f), MultiUi.TextMain);
            var closeRect = (RectTransform)_pickerClose.transform;
            closeRect.anchorMin = new Vector2(1f, 1f);
            closeRect.anchorMax = new Vector2(1f, 1f);
            closeRect.pivot = new Vector2(1f, 1f);
            closeRect.sizeDelta = new Vector2(58f, 44f);
            closeRect.anchoredPosition = new Vector2(-14f, -10f);
            _pickerClose.onClick.AddListener(CloseModelPicker);

            var scrollGo = MultiUi.CreateRect(_pickerCard, "Scroll");
            scrollGo.anchorMin = Vector2.zero;
            scrollGo.anchorMax = Vector2.one;
            scrollGo.offsetMin = new Vector2(14f, 62f);
            scrollGo.offsetMax = new Vector2(-14f, -60f);
            var scroll = scrollGo.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 32f;
            var viewport = MultiUi.CreateRect(scrollGo, "Viewport");
            MultiUi.Stretch(viewport, 0f, 0f, 0f, 0f);
            viewport.gameObject.AddComponent<RectMask2D>();
            var hit = viewport.gameObject.AddComponent<Image>();
            hit.color = new Color(0f, 0f, 0f, 0f);
            hit.raycastTarget = true;
            _pickerContent = MultiUi.CreateRect(viewport, "Content");
            _pickerContent.anchorMin = new Vector2(0f, 1f);
            _pickerContent.anchorMax = new Vector2(1f, 1f);
            _pickerContent.pivot = new Vector2(0.5f, 1f);
            _pickerContent.anchoredPosition = Vector2.zero;
            _pickerContent.sizeDelta = Vector2.zero;
            var layout = _pickerContent.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 8f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            layout.padding = new RectOffset(12, 12, 6, 12);
            var fitter = _pickerContent.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll.viewport = viewport;
            scroll.content = _pickerContent;
            AddVerticalScrollbar(_pickerCard, scroll, 60f, 62f, 6f);

            _pickerCancel = MultiUi.CreateButton(_pickerCard, "Cancel", MultiTexts.ConfirmCancel, 24,
                new Color(1f, 1f, 1f, 0.12f), MultiUi.TextMain);
            var cancelRect = (RectTransform)_pickerCancel.transform;
            cancelRect.anchorMin = new Vector2(0.5f, 0f);
            cancelRect.anchorMax = new Vector2(0.5f, 0f);
            cancelRect.pivot = new Vector2(0.5f, 0f);
            cancelRect.sizeDelta = new Vector2(220f, 46f);
            cancelRect.anchoredPosition = new Vector2(0f, 8f);
            _pickerCancel.onClick.AddListener(CloseModelPicker);

            _pickerEmpty = MultiUi.CreateText(viewport, "PickerEmpty", MultiTexts.ModelPickerEmpty, 21,
                MultiUi.TextSub, TextAnchor.MiddleCenter);
            _pickerEmpty.rectTransform.anchorMin = Vector2.zero;
            _pickerEmpty.rectTransform.anchorMax = Vector2.one;
            _pickerEmpty.rectTransform.offsetMin = new Vector2(8f, 8f);
            _pickerEmpty.rectTransform.offsetMax = new Vector2(-8f, -8f);
            _pickerEmpty.gameObject.SetActive(false);
        }

        // ------------------------------------------------------------------ 打开 / 关闭 / 数据装载

        public void Open()
        {
            if (_root == null) return;
            _root.gameObject.SetActive(true);
            _root.SetAsLastSibling();
            CloseModelPicker();
            CloseRenameDialog();
            _hasNormalPos = false;
            _lastRootSize = new Vector2(-1f, -1f);
            _lastKeyboard = -1f;
            LoadFromStore();
            RefreshAll();
            Canvas.ForceUpdateCanvases();
            ApplyCardLayout();
            if (_scroll != null) _scroll.verticalNormalizedPosition = 1f;
            Debug.Log("CI_MULTI_SETTINGS open");
        }

        public void Close()
        {
            var wasOpen = IsOpen;
            CancelPendingFetch();
            DeactivateAllFields();
            CloseModelPicker();
            CloseRenameDialog();
            if (_root != null && _root.gameObject.activeSelf) _root.gameObject.SetActive(false);
            if (wasOpen) Debug.Log("CI_MULTI_SETTINGS close");
        }

        public void OnSecondModelChanged()
        {
            OnTheaterChanged();
        }

        public void OnTheaterChanged()
        {
            if (!IsOpen) return;
            CloseRenameDialog();
            CancelPendingFetch();
            LoadFromStore();
            SyncLiveText();
            RefreshAll();
        }

        public void SetBusy(bool busy)
        {
            _theaterBusy = busy;
            if (busy)
            {
                CloseModelPicker();
                CloseRenameDialog();
            }

            if (IsOpen) RefreshAll();
        }

        public void CancelPendingFetch()
        {
            _fetchPendingA = false;
            _fetchPendingB = false;
            CancelCts(ref _fetchCtsA);
            CancelCts(ref _fetchCtsB);
            _fetchTaskA = null;
            _fetchTaskB = null;
        }

        private static void CancelCts(ref CancellationTokenSource cts)
        {
            if (cts == null) return;
            try { cts.Cancel(); } catch (Exception) { }
            try { cts.Dispose(); } catch (Exception) { }
            cts = null;
        }

        private InputField[] AllFields()
        {
            if (_fieldsCache == null)
            {
                _fieldsCache = new[]
                {
                    _worldInput, _nameA, _descA, _styleA, _greetingA, _freePromptA, _baseA, _modelA, _keyA,
                    _nameB, _descB, _styleB, _greetingB, _freePromptB, _baseB, _modelB, _keyB
                };
            }

            return _fieldsCache;
        }

        private bool IsSecretKeyField(InputField field)
        {
            return field != null && (field == _keyA || field == _keyB);
        }

        private SecretKeyField KeyState(bool isA)
        {
            return isA ? _keyStateA : _keyStateB;
        }

        private void SyncKeyFocus()
        {
            if (_keyStateA != null) _keyStateA.SyncFocus();
            if (_keyStateB != null) _keyStateB.SyncFocus();
        }

        private string CommitKeyForAction(bool isA)
        {
            var state = KeyState(isA);
            if (state != null) return state.CommitForAction();
            var field = isA ? _keyA : _keyB;
            return field != null ? field.text.Trim() : string.Empty;
        }

        private void HookFieldTracking()
        {
            _fieldsCache = null;
            var fields = AllFields();
            for (var i = 0; i < fields.Length; i++)
            {
                var field = fields[i];
                if (field == null || IsSecretKeyField(field) || _liveText.ContainsKey(field)) continue;
                _liveText[field] = field.text ?? string.Empty;
            }
        }

        private void SyncLiveText()
        {
            var fields = AllFields();
            for (var i = 0; i < fields.Length; i++)
            {
                if (fields[i] != null && !IsSecretKeyField(fields[i]))
                {
                    _liveText[fields[i]] = fields[i].text ?? string.Empty;
                }
            }
        }

        private void ReconcileLiveText()
        {
            var fields = AllFields();
            var kbVisible = TouchScreenKeyboard.visible || _imeHeightPx > 0.5f;
            for (var i = 0; i < fields.Length; i++)
            {
                var field = fields[i];
                if (field == null || IsSecretKeyField(field)) continue;
                string live;
                if (!_liveText.TryGetValue(field, out live)) continue;
                if (live == null) live = string.Empty;
                var current = field.text ?? string.Empty;
                if (string.Equals(current, live, StringComparison.Ordinal)) continue;
                if (field.isFocused && (kbVisible || current.Length > 0))
                {
                    _liveText[field] = current;
                }
                else
                {
                    field.SetTextWithoutNotify(live);
                }
            }
        }

        private void LoadFromStore()
        {
            var settings = _controller.CurrentSettings ?? new MultiSettings();
            var scene = _controller.CurrentTheater ?? new MultiTheaterInfo();
            _modeIndex = scene.mode == "round" ? 1 : (scene.mode == "director" ? 2 : 0);
            _exprControl = scene.exprControl;
            _quality = Mathf.Clamp(settings.multiQuality, 0, 2);
            if (LowMemoryLocked()) _quality = 0;
            _physics = settings.physicsEnabled;
            _bgAi = settings.bgAi;
            _gazeAi = settings.gazeAi;
            _selectedRole = _controller.SelectedRole;
            if (_worldInput != null) _worldInput.SetTextWithoutNotify(scene.world ?? string.Empty);
            LoadRoleFromStore(true);
            LoadRoleFromStore(false);
            LoadSecondModelFields();
            _modelsA.Clear();
            _modelsB.Clear();
            _modelIndexA = 0;
            _modelIndexB = 0;
            RefreshModelsUi(true);
            RefreshModelsUi(false);
            var global = ChatConfigStore.LoadLlm();
            if (_globalApiLabel != null)
            {
                _globalApiLabel.text = string.Format(MultiTexts.GlobalApiFormat,
                    string.IsNullOrEmpty(global.baseUrl) ? "未配置" : global.baseUrl,
                    string.IsNullOrEmpty(global.model) ? "未配置" : global.model);
            }

            RefreshTheaterList();
            SyncLiveText();
        }

        private void LoadRoleFromStore(bool isA)
        {
            var scene = _controller.CurrentTheater ?? new MultiTheaterInfo();
            var persona = (isA ? scene.personaA : scene.personaB) ?? new ChatPersona();
            var name = (persona.name ?? string.Empty).Trim();
            if (name.Length == 0) name = isA ? MultiTexts.RoleAName : MultiTexts.RoleBName;
            var modelId = isA ? _controller.ModelAId : _controller.ModelBId;
            var cfg = ChatConfigStore.LoadModelConfig(modelId);
            if (isA)
            {
                if (_nameA != null) _nameA.SetTextWithoutNotify(name);
                if (_descA != null) _descA.SetTextWithoutNotify(persona.desc ?? string.Empty);
                if (_styleA != null) _styleA.SetTextWithoutNotify(persona.style ?? string.Empty);
                if (_greetingA != null) _greetingA.SetTextWithoutNotify(persona.greeting ?? string.Empty);
                if (_freePromptA != null) _freePromptA.SetTextWithoutNotify(persona.freePrompt ?? string.Empty);
                _freePromptEnabledA = persona.freePromptEnabled;
                if (_baseA != null) _baseA.SetTextWithoutNotify(cfg.apiBaseUrl ?? string.Empty);
                if (_modelA != null) _modelA.SetTextWithoutNotify(cfg.apiModel ?? string.Empty);
                if (_keyStateA != null) _keyStateA.Load(cfg.apiKey ?? string.Empty);
                else if (_keyA != null) _keyA.SetTextWithoutNotify(cfg.apiKey ?? string.Empty);
            }
            else
            {
                if (_nameB != null) _nameB.SetTextWithoutNotify(name);
                if (_descB != null) _descB.SetTextWithoutNotify(persona.desc ?? string.Empty);
                if (_styleB != null) _styleB.SetTextWithoutNotify(persona.style ?? string.Empty);
                if (_greetingB != null) _greetingB.SetTextWithoutNotify(persona.greeting ?? string.Empty);
                if (_freePromptB != null) _freePromptB.SetTextWithoutNotify(persona.freePrompt ?? string.Empty);
                _freePromptEnabledB = persona.freePromptEnabled;
                if (_baseB != null) _baseB.SetTextWithoutNotify(cfg.apiBaseUrl ?? string.Empty);
                if (_modelB != null) _modelB.SetTextWithoutNotify(cfg.apiModel ?? string.Empty);
                if (_keyStateB != null) _keyStateB.Load(cfg.apiKey ?? string.Empty);
                else if (_keyB != null) _keyB.SetTextWithoutNotify(cfg.apiKey ?? string.Empty);
            }
        }

        private void LoadSecondModelFields()
        {
            var settings = _controller.CurrentSettings ?? new MultiSettings();
            _quality = Mathf.Clamp(settings.multiQuality, 0, 2);
            if (LowMemoryLocked()) _quality = 0;
            _physics = settings.physicsEnabled;
            var scene = _controller.CurrentTheater ?? new MultiTheaterInfo();
            if (_secondLabel != null) _secondLabel.text = ModelLabel(scene.modelBName, scene.modelBId);
            if (_modelALabel != null) _modelALabel.text = ModelLabel(scene.modelAName, scene.modelAId);
        }

        private static string ModelLabel(string displayName, string modelId)
        {
            var id = modelId ?? string.Empty;
            if (id.Length == 0) return MultiTexts.ModelPickerBuiltIn;
            var name = (displayName ?? string.Empty).Trim();
            if (name.Length == 0 || string.Equals(name, id, StringComparison.Ordinal)) return id;
            return name + " (" + id + ")";
        }

        private bool LowMemoryLocked()
        {
            return MultiBudget.IsLowMemoryDevice(SystemInfo.systemMemorySize);
        }

        private bool HighQualitySupported()
        {
            return !LowMemoryLocked();
        }

        private string EffectiveQualityLabel()
        {
            var isLowMem = LowMemoryLocked();
            if (isLowMem) return "低（1024，8GB 锁低）";
            if (_quality <= 0) return MultiTexts.QualityLowDetail;
            if (_quality == 1) return MultiTexts.QualityMidDetail;
            return MultiTexts.QualityHighDetail;
        }

        public void RefreshAll()
        {
            if (_root == null) return;
            _selectedRole = _controller.SelectedRole;
            var layout = _controller.CurrentLayout ?? new MultiLayout();
            var isLowMem = LowMemoryLocked();
            if (isLowMem) _quality = 0;
            var mode = _modeIndex == 1 ? "round" : (_modeIndex == 2 ? "director" : "random");
            _modeLabel.text = "当前：" + (mode == "round" ? MultiTexts.ModeRound : (mode == "director" ? MultiTexts.ModeDirector : MultiTexts.ModeRandom));
            Tint(_modeRandom, _modeIndex == 0);
            Tint(_modeRound, _modeIndex == 1);
            Tint(_modeDirector, _modeIndex == 2);
            var selName = _selectedRole == 0 ? _controller.NameA : _controller.NameB;
            _roleLabel.text = "选中：" + selName;
            Tint(_roleAButton, _selectedRole == 0);
            Tint(_roleBButton, _selectedRole == 1);
            _positionLabel.text = string.Format("A={0}({1:0.00})  B={2}({3:0.00})",
                SlotName(layout.aFraction), layout.aFraction, SlotName(layout.bFraction), layout.bFraction);
            var selScale = _selectedRole == 0 ? layout.scaleA : layout.scaleB;
            _scaleLabel.text = selScale.ToString("0.00") + "x";

            _qualityLabel.text = EffectiveQualityLabel();
            Tint(_qualityLow, _quality == 0);
            Tint(_qualityMid, _quality == 1);
            Tint(_qualityHigh, _quality == 2 && HighQualitySupported());
            _qualityLow.interactable = !isLowMem;
            _qualityMid.interactable = !isLowMem;
            _qualityHigh.interactable = !isLowMem;
            _physicsLabel.text = _physics ? "已开启" : "已关闭";
            _physicsButton.GetComponentInChildren<Text>().text = "B 物理：" + (_physics ? MultiTexts.On : MultiTexts.Off);
            Tint(_physicsButton, _physics);
            _exprButton.GetComponentInChildren<Text>().text = MultiTexts.ExprToggleLabel + "：" + (_exprControl ? MultiTexts.On : MultiTexts.Off);
            Tint(_exprButton, _exprControl);
            if (_gazeButton != null)
            {
                _gazeButton.GetComponentInChildren<Text>().text =
                    MultiTexts.GazeToggleLabel + "：" + (_gazeAi ? MultiTexts.On : MultiTexts.Off);
                Tint(_gazeButton, _gazeAi);
            }
            if (_gazeHint != null) _gazeHint.text = MultiTexts.GazeToggleHint;
            var scene = _controller.CurrentTheater ?? new MultiTheaterInfo();
            if (_secondLabel != null) _secondLabel.text = ModelLabel(scene.modelBName, scene.modelBId);
            if (_modelALabel != null) _modelALabel.text = ModelLabel(scene.modelAName, scene.modelAId);
            _backgroundLabel.text = _controller.BackgroundLabel;
            if (_sceneAiButton != null)
            {
                _sceneAiButton.GetComponentInChildren<Text>().text =
                    MultiTexts.SceneBgAiToggle + "：" + (_bgAi ? MultiTexts.On : MultiTexts.Off);
                Tint(_sceneAiButton, _bgAi);
            }
            if (_sceneBgHint != null)
            {
                _sceneBgHint.text = MultiSceneBackground.Hint(_bgAi, MultiSceneBackground.AvailableNames());
            }
            var fonts = _controller.CurrentFonts ?? new StoryFontSettings();
            _fontLabel.text = StoryFonts.LabelFor(fonts.family);
            _sizeLabel.text = fonts.size.ToString("F1");
            _lineLabel.text = fonts.line.ToString("F2");
            if (_freePromptToggleA != null)
            {
                _freePromptToggleA.GetComponentInChildren<Text>().text =
                    MultiTexts.PersonaFreePromptToggle + "：" + (_freePromptEnabledA ? MultiTexts.On : MultiTexts.Off);
                Tint(_freePromptToggleA, _freePromptEnabledA);
            }

            if (_freePromptToggleB != null)
            {
                _freePromptToggleB.GetComponentInChildren<Text>().text =
                    MultiTexts.PersonaFreePromptToggle + "：" + (_freePromptEnabledB ? MultiTexts.On : MultiTexts.Off);
                Tint(_freePromptToggleB, _freePromptEnabledB);
            }

            if (_currentTheaterInfo != null)
            {
                _currentTheaterInfo.text = string.Format(MultiTexts.CurrentTheaterInfoFormat,
                    scene.title ?? string.Empty, _controller.NameA, _controller.NameB);
            }

            var disabled = _theaterBusy || (_controller != null && _controller.IsTheaterLoading);
            if (_newTheaterButton != null) _newTheaterButton.interactable = !disabled;
            if (_exportButton != null) _exportButton.interactable = !disabled;
            if (_importButton != null) _importButton.interactable = !disabled;
            if (_clearHistoryButton != null) _clearHistoryButton.interactable = !disabled;
            if (_switchModelAButton != null) _switchModelAButton.interactable = !disabled;
            if (_switchModelButton != null) _switchModelButton.interactable = !disabled;
            if (_saveButton != null) _saveButton.interactable = !disabled;
            for (var i = 0; i < _theaterSwitchButtons.Count; i++)
            {
                if (_theaterSwitchButtons[i] != null)
                {
                    var id = i < _theaterRowIds.Count ? _theaterRowIds[i] : string.Empty;
                    _theaterSwitchButtons[i].interactable = !disabled
                        && !string.Equals(id, _controller.CurrentTheaterId, StringComparison.Ordinal);
                }
            }

            for (var i = 0; i < _theaterDeleteButtons.Count; i++)
            {
                if (_theaterDeleteButtons[i] != null) _theaterDeleteButtons[i].interactable = !disabled;
            }

            for (var i = 0; i < _theaterRenameButtons.Count; i++)
            {
                if (_theaterRenameButtons[i] != null) _theaterRenameButtons[i].interactable = !disabled;
            }

            RefreshAvatarRows();
        }

        private static void Tint(Button button, bool active)
        {
            if (button == null) return;
            var image = button.GetComponent<Image>();
            if (image != null) image.color = active ? MultiUi.PrimaryButton : MultiUi.SecondaryButton;
        }

        private static string SlotName(float fraction)
        {
            if (Mathf.Abs(fraction - MultiLayoutMath.LeftAnchor) <= MultiLayoutMath.AnchorSwapTolerance)
                return MultiTexts.PosLeft;
            if (Mathf.Abs(fraction - MultiLayoutMath.CenterAnchor) <= MultiLayoutMath.AnchorSwapTolerance)
                return MultiTexts.PosCenter;
            if (Mathf.Abs(fraction - MultiLayoutMath.RightAnchor) <= MultiLayoutMath.AnchorSwapTolerance)
                return MultiTexts.PosRight;
            return "自由";
        }

        private void RefreshAvatarRows()
        {
            for (var role = 0; role < 3; role++)
            {
                if (_avatars[role] == null) continue;
                var key = role == 0 ? AvatarStore.KeyForCharacter(_controller.ModelAId)
                    : (role == 1 ? AvatarStore.KeyForCharacter(_controller.ModelBId) : AvatarStore.UserKey);
                var glyph = role == 0 ? FirstChar(_controller.NameA)
                    : (role == 1 ? FirstChar(_controller.NameB) : ChatTexts.UserAvatarGlyph);
                _avatars[role].Configure(key, glyph, role == 2);
                var hasEntry = AvatarStore.HasCustom(key);
                Sprite sprite;
                var hasImage = hasEntry && AvatarStore.TryLoadSprite(key, out sprite) && sprite != null;
                if (_avatarStatus[role] != null)
                {
                    _avatarStatus[role].text = !hasEntry ? MultiTexts.AvatarDefault
                        : (hasImage ? MultiTexts.AvatarCustom : MultiTexts.AvatarBroken);
                }

                if (_avatarClear[role] != null) _avatarClear[role].interactable = hasEntry;
            }
        }

        private static string FirstChar(string value)
        {
            var t = (value ?? string.Empty).Trim();
            return t.Length > 0 ? t.Substring(0, 1) : "?";
        }

        // ------------------------------------------------------------------ 交互

        public bool IsPointerOverPanel(Vector2 screenPos)
        {
            if (_root == null || !_root.gameObject.activeSelf) return false;
            if (IsModelPickerOpen) return true;
            return _card != null && RectTransformUtility.RectangleContainsScreenPoint(_card, screenPos, null);
        }

        private void SelectRole(int role)
        {
            _selectedRole = role == 1 ? 1 : 0;
            _controller.SetSelectedRole(_selectedRole);
            RefreshAll();
        }

        private void AdjustFont(int delta)
        {
            if (_controller == null) return;
            _controller.AdjustTheaterFont(delta);
            if (IsOpen) RefreshAll();
            var fonts = _controller.CurrentFonts;
            SetStatus("字体：" + StoryFonts.LabelFor(fonts != null ? fonts.family : string.Empty), false);
        }

        private void AdjustFontSize(float delta)
        {
            if (_controller == null) return;
            _controller.AdjustTheaterFontSize(delta);
            if (IsOpen) RefreshAll();
        }

        private void AdjustLine(float delta)
        {
            if (_controller == null) return;
            _controller.AdjustTheaterLine(delta);
            if (IsOpen) RefreshAll();
        }

        private void ClearRoleKey(bool isA)
        {
            if (_controller == null) return;
            var ok = ChatConfigStore.ClearSharedAndAllRoleApiKeys();
            if (!ok)
            {
                SetStatus(MultiTexts.KeyClearFailedToast, true);
                Debug.Log("CI_MULTI key clear failed role=" + (isA ? "A" : "B"));
                return;
            }

            if (_keyStateA != null) _keyStateA.Clear();
            else if (_keyA != null) _keyA.SetTextWithoutNotify(string.Empty);
            if (_keyStateB != null) _keyStateB.Clear();
            else if (_keyB != null) _keyB.SetTextWithoutNotify(string.Empty);
            SyncLiveText();
            SetStatus((isA ? "A " : "B ") + MultiTexts.KeyClearedToast, false);
            Debug.Log("CI_MULTI key cleared role=" + (isA ? "A" : "B") + " allCleared=True");
        }

        private void FetchModels(bool isA)
        {
            if ((isA && _fetchPendingA) || (!isA && _fetchPendingB)) return;
            var baseField = isA ? _baseA : _baseB;
            var global = ChatConfigStore.LoadLlm();
            var baseUrl = baseField != null ? baseField.text.Trim() : string.Empty;
            var key = CommitKeyForAction(isA);
            if (string.IsNullOrEmpty(baseUrl))
            {
                baseUrl = global.baseUrl ?? string.Empty;
                key = global.apiKey ?? string.Empty;
            }

            if (!LlmClient.IsValidBaseUrl(baseUrl))
            {
                SetStatus(MultiTexts.FetchFailedFormat.Replace("{0}", ChatTexts.InvalidBaseUrl), true);
                return;
            }

            var cts = new CancellationTokenSource();
            if (isA)
            {
                _fetchPendingA = true;
                _fetchCtsA = cts;
                _fetchKeyA = key;
                _modelsA.Clear();
                _modelsStatusA.text = MultiTexts.FetchingModels;
                _fetchTaskA = _fetchClient.FetchModelsAsync(baseUrl, key, cts.Token);
            }
            else
            {
                _fetchPendingB = true;
                _fetchCtsB = cts;
                _fetchKeyB = key;
                _modelsB.Clear();
                _modelsStatusB.text = MultiTexts.FetchingModels;
                _fetchTaskB = _fetchClient.FetchModelsAsync(baseUrl, key, cts.Token);
            }

            Debug.Log("CI_MULTI fetch start role=" + (isA ? "A" : "B"));
        }

        private void CycleFetchedModel(bool isA)
        {
            var models = isA ? _modelsA : _modelsB;
            if (models.Count == 0) return;
            var index = isA ? _modelIndexA : _modelIndexB;
            index = (index + 1) % models.Count;
            if (isA) _modelIndexA = index;
            else _modelIndexB = index;
            var field = isA ? _modelA : _modelB;
            if (field != null)
            {
                field.text = models[index];
                _liveText[field] = field.text ?? string.Empty;
            }

            RefreshModelsUi(isA);
        }

        private void ProcessFetch(bool isA)
        {
            var task = isA ? _fetchTaskA : _fetchTaskB;
            if (task == null || !task.IsCompleted) return;
            var pending = isA ? _fetchPendingA : _fetchPendingB;
            if (!pending) return;
            var key = isA ? _fetchKeyA : _fetchKeyB;
            if (isA)
            {
                _fetchPendingA = false;
                _fetchTaskA = null;
                CancelCts(ref _fetchCtsA);
                _fetchKeyA = string.Empty;
            }
            else
            {
                _fetchPendingB = false;
                _fetchTaskB = null;
                CancelCts(ref _fetchCtsB);
                _fetchKeyB = string.Empty;
            }

            LlmModelsResult result;
            if (task.IsFaulted)
            {
                var ex = task.Exception != null ? task.Exception.GetBaseException() : null;
                result = LlmModelsResult.Fail(ex != null ? LlmClient.ScrubSecret(ex.Message, key) : MultiTexts.UnknownError);
            }
            else if (task.IsCanceled)
            {
                result = LlmModelsResult.Cancel();
            }
            else
            {
                result = task.Result;
            }

            if (result.Kind == LlmResultKind.Ok && result.Models != null && result.Models.Count > 0)
            {
                var list = isA ? _modelsA : _modelsB;
                list.Clear();
                list.AddRange(result.Models);
                if (isA) _modelIndexA = 0;
                else _modelIndexB = 0;
                var field = isA ? _modelA : _modelB;
                if (field != null)
                {
                    field.text = list[0];
                    _liveText[field] = field.text ?? string.Empty;
                }

                RefreshModelsUi(isA);
                Debug.Log("CI_MULTI fetch ok role=" + (isA ? "A" : "B") + " count=" + list.Count);
            }
            else if (result.Kind == LlmResultKind.Error)
            {
                var text = MultiTexts.FetchFailedFormat.Replace("{0}",
                    string.IsNullOrEmpty(result.Error) ? MultiTexts.UnknownError : result.Error);
                if (isA && _modelsStatusA != null) _modelsStatusA.text = text;
                if (!isA && _modelsStatusB != null) _modelsStatusB.text = text;
                SetStatus((isA ? "A " : "B ") + text, true);
                Debug.Log("CI_MULTI fetch fail role=" + (isA ? "A" : "B"));
            }
            else
            {
                if (isA && _modelsStatusA != null) _modelsStatusA.text = "已取消";
                if (!isA && _modelsStatusB != null) _modelsStatusB.text = "已取消";
            }
        }

        private void RefreshModelsUi(bool isA)
        {
            var list = isA ? _modelsA : _modelsB;
            var status = isA ? _modelsStatusA : _modelsStatusB;
            var next = isA ? _nextModelA : _nextModelB;
            if (status == null) return;
            if (list.Count == 0)
            {
                if (!(isA ? _fetchPendingA : _fetchPendingB)) status.text = "未获取模型（可手动填写）";
                if (next != null) next.gameObject.SetActive(false);
                return;
            }

            var idx = (isA ? _modelIndexA : _modelIndexB) + 1;
            status.text = string.Format(MultiTexts.ModelsCountFormat, list.Count) + "（" + idx + "/" + list.Count + "）";
            if (next != null) next.gameObject.SetActive(true);
        }

        private void SaveFromUi()
        {
            SaveFromUi(false);
        }

        private void SelectQuality(int quality)
        {
            if (LowMemoryLocked()) return;
            quality = Mathf.Clamp(quality, 0, 2);
            if (_quality == quality) return;
            var previous = _quality;
            _quality = quality;
            RefreshAll();
            if (!SaveFromUi(true))
            {
                _quality = previous;
                RefreshAll();
                return;
            }

            SetStatus("画质：" + EffectiveQualityLabel() + "，正在重新加载模型…", false);
        }

        private bool SaveFromUi(bool silent)
        {
            if (_theaterBusy || (_controller != null && _controller.IsTheaterLoading)) return false;
            var settings = new MultiSettings
            {
                mode = _modeIndex == 1 ? "round" : (_modeIndex == 2 ? "director" : "random"),
                exprControl = _exprControl,
                world = _worldInput != null ? _worldInput.text : string.Empty,
                multiQuality = Mathf.Clamp(_quality, 0, 2),
                physicsEnabled = _physics,
                bgAi = _bgAi,
                gazeAi = _gazeAi
            };
            var personaA = new ChatPersona
            {
                name = _nameA != null ? _nameA.text : string.Empty,
                desc = _descA != null ? _descA.text : string.Empty,
                style = _styleA != null ? _styleA.text : string.Empty,
                greeting = _greetingA != null ? _greetingA.text : string.Empty,
                freePrompt = _freePromptA != null ? _freePromptA.text : string.Empty,
                freePromptEnabled = _freePromptEnabledA
            };
            var personaB = new ChatPersona
            {
                name = _nameB != null ? _nameB.text : string.Empty,
                desc = _descB != null ? _descB.text : string.Empty,
                style = _styleB != null ? _styleB.text : string.Empty,
                greeting = _greetingB != null ? _greetingB.text : string.Empty,
                freePrompt = _freePromptB != null ? _freePromptB.text : string.Empty,
                freePromptEnabled = _freePromptEnabledB
            };
            string error;
            var keyA = CommitKeyForAction(true);
            var keyB = CommitKeyForAction(false);
            var ok = _controller.SaveAllSettings(settings, personaA,
                _baseA != null ? _baseA.text : string.Empty,
                keyA,
                _modelA != null ? _modelA.text : string.Empty,
                personaB,
                _baseB != null ? _baseB.text : string.Empty,
                keyB,
                _modelB != null ? _modelB.text : string.Empty,
                out error);
            if (!ok)
            {
                SetStatus(string.IsNullOrEmpty(error) ? "保存失败" : error, true);
                Debug.Log("CI_MULTI settings save fail=[" + error + "]");
                return false;
            }

            if (!silent)
            {
                SetStatus(MultiTexts.SavedToast, false);
                if (_panel != null) _panel.ShowToast(MultiTexts.SavedToast);
            }

            return true;
        }

        private void ConfirmClearHistory()
        {
            if (_panel == null || _theaterBusy || _controller == null) return;
            _panel.ShowConfirmCard(MultiTexts.ClearConfirmTitle, MultiTexts.ClearConfirmBody,
                MultiTexts.ConfirmOk, () =>
                {
                    if (_theaterBusy || _controller == null) return;
                    _controller.ClearHistoryConfirmed();
                });
        }

        public void SetStatus(string message, bool isError)
        {
            if (_statusText == null) return;
            _lastStatus = message ?? string.Empty;
            _statusText.text = _lastStatus;
            _statusText.color = isError ? new Color(1f, 0.62f, 0.58f, 1f) : new Color(0.72f, 0.84f, 0.98f, 1f);
            _statusUntil = Time.unscaledTime + (isError ? 4.5f : 2.2f);
        }

        // ------------------------------------------------------------------ 第二模型列表

        private void OpenModelPicker()
        {
            OpenModelPicker(1);
        }

        private void OpenModelPicker(int role)
        {
            if (_modelPickerRoot == null || _theaterBusy || _controller == null) return;
            _pickerRole = role == 0 ? 0 : 1;
            if (_pickerTitle != null)
            {
                _pickerTitle.text = _pickerRole == 0 ? MultiTexts.ModelPickerATitle : MultiTexts.ModelPickerBTitle;
            }

            var rootSize = _root.rect.size;
            if (rootSize.x > 10f)
            {
                _pickerCard.sizeDelta = new Vector2(Mathf.Min(820f, rootSize.x * 0.52f), Mathf.Min(560f, rootSize.y * 0.72f));
            }

            MultiUi.DestroyChildren(_pickerContent);
            var ids = _controller.CandidateBModelIds();
            var current = _pickerRole == 0 ? _controller.ModelAId : _controller.ModelBId;
            var other = _pickerRole == 0 ? _controller.ModelBId : _controller.ModelAId;
            var mainId = _controller.ModelAId;
            var count = 0;
            ModelLibrary library = null;
            try
            {
                library = new ModelLibrary(Path.Combine(Application.persistentDataPath, "models"));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[MultiTheaterSettings] 模型列表读取失败：" + e.Message);
            }

            var idList = new List<string>();
            if (_pickerRole == 0 && _controller.HasBuiltInModel) idList.Add(string.Empty);
            if (ids != null)
            {
                for (var i = 0; i < ids.Length; i++)
                {
                    if (!string.IsNullOrEmpty(ids[i])) idList.Add(ids[i]);
                }
            }

            for (var i = 0; i < idList.Count; i++)
            {
                var id = idList[i];
                var isBuiltIn = id.Length == 0;
                var name = isBuiltIn ? MultiTexts.ModelPickerBuiltIn : ChatConfigStore.MultiModelDisplayName(id);
                if (name.Length == 0) name = id;
                var row = MultiUi.CreateRect(_pickerContent, "Model_" + (isBuiltIn ? "builtin" : id));
                var le = row.gameObject.AddComponent<LayoutElement>();
                le.preferredHeight = 68f;
                le.minHeight = 68f;
                var isCurrent = string.Equals(id, current, StringComparison.Ordinal);
                var isMain = _pickerRole == 1 && string.Equals(id, mainId, StringComparison.Ordinal);
                var selectable = _pickerRole == 1
                    ? MultiModelGuard.IsSelectableAsB(id, mainId)
                    : (isBuiltIn ? _controller.HasBuiltInModel
                        : !string.Equals(id, other, StringComparison.Ordinal));
                var shortId = id.Length > 8 ? id.Substring(id.Length - 8) : id;
                var button = MultiUi.CreateButton(row, "Pick", string.Empty, 22,
                    isCurrent
                        ? new Color(0.18f, 0.34f, 0.56f, 0.9f)
                        : (selectable ? MultiUi.SecondaryButton : new Color(1f, 1f, 1f, 0.05f)), MultiUi.TextMain);
                button.interactable = selectable;
                var brect = (RectTransform)button.transform;
                MultiUi.Stretch(brect, 0f, 0f, 0f, 0f);
                var thumb = MultiUi.CreateImage(row, "Thumb", UiSprites.RoundedRect(18, 2));
                var thumbRect = thumb.rectTransform;
                thumbRect.anchorMin = new Vector2(0f, 0.5f);
                thumbRect.anchorMax = new Vector2(0f, 0.5f);
                thumbRect.pivot = new Vector2(0f, 0.5f);
                thumbRect.sizeDelta = new Vector2(52f, 52f);
                thumbRect.anchoredPosition = new Vector2(12f, 0f);
                thumb.color = new Color(0.42f, 0.60f, 0.82f, 0.85f);
                thumb.preserveAspect = true;
                thumb.raycastTarget = false;
                var placeholder = MultiUi.CreateText(thumb.transform, "Placeholder", "皮", 24,
                    MultiUi.TextMain, TextAnchor.MiddleCenter);
                MultiUi.Stretch(placeholder.rectTransform, 0f, 0f, 0f, 0f);
                placeholder.raycastTarget = false;
                var entry = library != null && !isBuiltIn ? library.Get(id) : null;
                if (entry != null && entry.IsValid && entry.Meta != null
                    && !string.IsNullOrEmpty(entry.Meta.thumbnail))
                {
                    var thumbPath = Path.Combine(entry.Directory,
                        entry.Meta.thumbnail.Replace('/', Path.DirectorySeparatorChar));
                    var sprite = LoadPickerThumb(id, thumbPath);
                    if (sprite != null)
                    {
                        thumb.sprite = sprite;
                        thumb.type = Image.Type.Simple;
                        thumb.color = Color.white;
                        placeholder.gameObject.SetActive(false);
                    }
                }

                var labelText = name
                    + (isCurrent ? "  ·  " + MultiTexts.ModelPickerCurrent : string.Empty)
                    + (isMain ? "  ·  主模型" : string.Empty);
                var label = MultiUi.CreateText(row, "Label", labelText,
                    24, isMain ? MultiUi.TextSub : MultiUi.TextMain, TextAnchor.MiddleLeft);
                label.rectTransform.anchorMin = new Vector2(0f, 0.45f);
                label.rectTransform.anchorMax = new Vector2(1f, 1f);
                label.rectTransform.offsetMin = new Vector2(76f, 0f);
                label.rectTransform.offsetMax = new Vector2(-16f, -2f);
                label.raycastTarget = false;
                var subText = isBuiltIn ? "内置模型（空 id）" : "import #" + shortId;
                if (!selectable)
                {
                    subText += _pickerRole == 1
                        ? "  ·  角色 A（主模型）正在使用，不可选为 B"
                        : "  ·  角色 B 正在使用，不可选为 A";
                }

                var sub = MultiUi.CreateText(row, "Id", subText, 17, MultiUi.TextSub, TextAnchor.MiddleLeft);
                sub.rectTransform.anchorMin = new Vector2(0f, 0f);
                sub.rectTransform.anchorMax = new Vector2(1f, 0.45f);
                sub.rectTransform.offsetMin = new Vector2(76f, 2f);
                sub.rectTransform.offsetMax = new Vector2(-16f, 0f);
                sub.raycastTarget = false;
                var picked = id;
                var pickRole = _pickerRole;
                if (selectable) button.onClick.AddListener(() => PickRoleModel(pickRole, picked));
                count++;
            }

            _pickerEmpty.gameObject.SetActive(count == 0);
            _pickerRootSetActive(true);
            _modelPickerRoot.SetAsLastSibling();
            Debug.Log("CI_MULTI_MODEL_PICKER open role=" + (_pickerRole == 0 ? "A" : "B")
                + " count=" + count + " current=" + current + " main=" + mainId);
        }

        private void _pickerRootSetActive(bool active)
        {
            if (_modelPickerRoot != null) _modelPickerRoot.gameObject.SetActive(active);
        }

        private Sprite LoadPickerThumb(string id, string path)
        {
            if (id.Length > 0 && _pickerThumbs.TryGetValue(id, out var cached) && cached != null) return cached;
            if (!File.Exists(path)) return null;
            try
            {
                var bytes = File.ReadAllBytes(path);
                var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!texture.LoadImage(bytes))
                {
                    Destroy(texture);
                    return null;
                }

                var sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height),
                    new Vector2(0.5f, 0.5f));
                if (id.Length > 0) _pickerThumbs[id] = sprite;
                return sprite;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[MultiTheaterSettings] 模型缩略图读取失败：" + id + " " + e.Message);
                return null;
            }
        }

        private void CloseModelPicker()
        {
            if (_modelPickerRoot != null && _modelPickerRoot.gameObject.activeSelf)
            {
                _modelPickerRoot.gameObject.SetActive(false);
                Debug.Log("CI_MULTI_MODEL_PICKER close");
            }
        }

        private void PickRoleModel(int role, string id)
        {
            if (_theaterBusy || _controller == null)
            {
                CloseModelPicker();
                return;
            }

            var current = role == 0 ? _controller.ModelAId : _controller.ModelBId;
            if (string.Equals(id ?? string.Empty, current ?? string.Empty, StringComparison.Ordinal))
            {
                CloseModelPicker();
                return;
            }

            var saved = SaveFromUi(true);
            CloseModelPicker();
            if (!saved) return;
            Debug.Log("CI_MULTI_MODEL_PICK role=" + (role == 0 ? "A" : "B") + " picked=" + (id ?? string.Empty));
            if (role == 0) _controller.SwitchFirstModel(id);
            else _controller.SwitchSecondModel(id);
        }

        // ------------------------------------------------------------------ 拖动 / 卡片布局

        private void OnCardDragged()
        {
            if (_compact || _card == null) return;
            var clamped = ClampCardPosition(_card.anchoredPosition);
            _card.anchoredPosition = clamped;
            _normalPos = clamped;
            _hasNormalPos = true;
        }

        private Vector2 ClampCardPosition(Vector2 pos)
        {
            if (_root == null || _card == null) return pos;
            var rootSize = _root.rect.size;
            var cardSize = _card.sizeDelta;
            var maxX = Mathf.Max(0f, (rootSize.x - cardSize.x) * 0.5f);
            var maxY = Mathf.Max(0f, (rootSize.y - cardSize.y) * 0.5f);
            return new Vector2(Mathf.Clamp(pos.x, -maxX, maxX), Mathf.Clamp(pos.y, -maxY, maxY));
        }

        private void ResetNormalPosition()
        {
            _normalPos = Vector2.zero;
            _hasNormalPos = true;
        }

        private void ApplyCardLayout()
        {
            if (_root == null || _card == null) return;
            var rootSize = _root.rect.size;
            if (rootSize.x < 10f || rootSize.y < 10f) return;
            var keyboard = ComputeKeyboardInset(rootSize.y);
            ApplyRenameLayout(rootSize, keyboard);
            var sizeChanged = rootSize != _lastRootSize;
            if (!sizeChanged && Mathf.Abs(keyboard - _lastKeyboard) < 0.5f) return;
            _lastRootSize = rootSize;
            _lastKeyboard = keyboard;
            _compact = keyboard > 0.5f;
            if (_titleBar != null) _titleBar.gameObject.SetActive(!_compact);
            if (_scrollRect != null)
            {
                _scrollRect.offsetMin = new Vector2(10f, FooterHeight);
                _scrollRect.offsetMax = new Vector2(-10f, _compact ? -6f : -TitleHeight);
            }

            if (_scrollBarRect != null)
            {
                _scrollBarRect.offsetMin = new Vector2(-20f, FooterHeight + 6f);
                _scrollBarRect.offsetMax = new Vector2(-8f, -((_compact ? 6f : TitleHeight) + 6f));
            }

            if (_compact)
            {
                var w = rootSize.x * 0.92f;
                var h = Mathf.Max(220f, rootSize.y - keyboard - 12f);
                _card.sizeDelta = new Vector2(w, h);
                _card.anchoredPosition = new Vector2(0f, keyboard * 0.5f);
            }
            else
            {
                var w = Mathf.Min(CardWidth, rootSize.x * 0.94f);
                var h = Mathf.Min(CardHeight, rootSize.y * 0.94f);
                _card.sizeDelta = new Vector2(w, h);
                if (!_hasNormalPos || sizeChanged) ResetNormalPosition();
                _card.anchoredPosition = ClampCardPosition(_normalPos);
                _normalPos = _card.anchoredPosition;
            }
        }

        // ------------------------------------------------------------------ 每帧 / 返回

        public bool HandleBack()
        {
            if (!IsOpen) return false;
            if (IsRenameDialogOpen)
            {
                CancelRenameTheater();
                return true;
            }

            if (IsModelPickerOpen)
            {
                CloseModelPicker();
                return true;
            }

            if (Time.frameCount <= _suppressBackFrame) return true;
            var kbVisible = TouchScreenKeyboard.visible || _imeHeightPx > 0.5f;
            var recentlyEditing = Time.unscaledTime - _lastFieldActiveAt < 0.8f;
            if (kbVisible || recentlyEditing)
            {
                DeactivateAllFields();
                return true;
            }

            if (AnyFieldFocused())
            {
                DeactivateAllFields();
            }

            return false;
        }

        private InputField FocusedField()
        {
            var fields = AllFields();
            for (var i = 0; i < fields.Length; i++)
            {
                if (fields[i] != null && fields[i].isFocused) return fields[i];
            }

            return null;
        }

        private bool AnyFieldFocused()
        {
            return FocusedField() != null
                || (IsRenameDialogOpen && _renameInput != null && _renameInput.isFocused);
        }

        private void DeactivateAllFields()
        {
            if (_keyStateA != null) _keyStateA.CommitCurrentText();
            if (_keyStateB != null) _keyStateB.CommitCurrentText();
            var fields = AllFields();
            for (var i = 0; i < fields.Length; i++)
            {
                if (fields[i] != null) fields[i].DeactivateInputField();
            }

            if (_keyStateA != null) _keyStateA.HideCommitted();
            if (_keyStateB != null) _keyStateB.HideCommitted();

            if (_renameInput != null) _renameInput.DeactivateInputField();
            if (_root != null && EventSystem.current != null)
            {
                EventSystem.current.SetSelectedGameObject(null);
            }

            _imeHeightPx = 0f;
            _lastFocusedField = null;
            _pendingScrollField = null;
            _lastFieldActiveAt = -10f;
        }

        private void CommitAndCloseKeyboardByBack()
        {
            var fields = AllFields();
            var snapshot = new string[fields.Length];
            for (var i = 0; i < fields.Length; i++)
            {
                snapshot[i] = fields[i] != null ? fields[i].text : string.Empty;
            }

            _suppressBackFrame = Time.frameCount + 1;
            DeactivateAllFields();
            for (var i = 0; i < fields.Length; i++)
            {
                if (fields[i] != null && !IsSecretKeyField(fields[i]) && fields[i].text != snapshot[i])
                {
                    fields[i].SetTextWithoutNotify(snapshot[i]);
                }
            }

            Debug.Log("CI_MULTI_SETTINGS keyboardCloseByBack");
        }

        private void EnsureFieldVisible(InputField field)
        {
            if (field == null || _content == null || _scroll == null || _scroll.viewport == null) return;
            Canvas.ForceUpdateCanvases();
            var row = field.transform.parent as RectTransform;
            if (row == null) return;
            var corners = new Vector3[4];
            row.GetWorldCorners(corners);
            var topLocal = _content.InverseTransformPoint(corners[1]);
            var topAbs = -topLocal.y;
            var viewportH = _scroll.viewport.rect.height;
            var contentH = _content.rect.height;
            var target = Mathf.Clamp(topAbs - 6f, 0f, Mathf.Max(0f, contentH - viewportH));
            _content.anchoredPosition = new Vector2(_content.anchoredPosition.x, target);
            Canvas.ForceUpdateCanvases();
        }

        private void Update()
        {
            if (!IsOpen) return;
            if (AnyFieldFocused() || TouchScreenKeyboard.visible || _imeHeightPx > 0.5f)
            {
                _lastFieldActiveAt = Time.unscaledTime;
            }

            if (Input.GetKeyDown(KeyCode.Escape) && (AnyFieldFocused() || TouchScreenKeyboard.visible))
            {
                CommitAndCloseKeyboardByBack();
            }

            var focused = FocusedField();
            if (focused != _lastFocusedField)
            {
                _lastFocusedField = focused;
                if (focused != null)
                {
                    _pendingScrollField = focused;
                    _scrollToFieldAt = Time.unscaledTime + 0.15f;
                }
            }

            if (_pendingScrollField != null && Time.unscaledTime >= _scrollToFieldAt)
            {
                EnsureFieldVisible(_pendingScrollField);
                _pendingScrollField = null;
            }

            SyncKeyFocus();
            ReconcileLiveText();
            ProcessFetch(true);
            ProcessFetch(false);
            if (_statusText != null && _lastStatus.Length > 0 && Time.unscaledTime >= _statusUntil)
            {
                _lastStatus = string.Empty;
                _statusText.text = string.Empty;
            }

            if (IsRenameDialogOpen && _renameSelectAllPending && _renameInput != null
                && _renameInput.isFocused && (TouchScreenKeyboard.visible || _imeHeightPx > 0.5f))
            {
                SelectAllRenameInput();
                _renameSelectAllPending = false;
                Debug.Log("CI_MULTI_THEATER_RENAME_SELECT_ALL anchor="
                    + _renameInput.selectionAnchorPosition + " focus=" + _renameInput.selectionFocusPosition
                    + " caret=" + _renameInput.caretPosition);
            }

            ApplyCardLayout();
        }

        private float ComputeKeyboardInset(float rootH)
        {
            var now = Time.unscaledTime;
            var wanted = TouchScreenKeyboard.visible || _imeHeightPx > 0.5f || AnyFieldFocused();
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
                    Debug.LogWarning("[MultiTheaterSettings] 读取输入法高度失败：" + e.Message);
                }

                return -1f;
            }
#else
            return -1f;
#endif
        }

        private void OnDestroy()
        {
            CancelPendingFetch();
            foreach (var pair in _pickerThumbs)
            {
                var sprite = pair.Value;
                if (sprite == null) continue;
                if (sprite.texture != null) Destroy(sprite.texture);
                Destroy(sprite);
            }

            _pickerThumbs.Clear();
        }
    }
}
