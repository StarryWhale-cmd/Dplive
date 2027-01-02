using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Live2D.Cubism.Core;
using UnityEngine;
using DeskPet.UI;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DeskPet.Story
{
    /// <summary>
    /// 横屏剧情场景的 UI 驱动：加载内置 + 用户剧情 → 跑 StoryRunner → 打字机 / 选项 / 结局 / 羁绊，
    /// 以及剧情专用设置（字体/字号/行距/背景/章节/剧情导入导出删除）。
    /// 规则对应桌面版 app.js 的 story 区块（点一下跳字、再点显示选项、只对「」开口）。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("DeskPet/Story View")]
    public sealed partial class StoryView : MonoBehaviour
    {
        private const float BondRightOffsetX = -340f;
        private const float SelectorLeftX = 130f;
        private const float SelectorRightX = 430f;
        private const float SelectorWidth = 60f;
        private const float ValueX = SelectorLeftX + SelectorWidth;
        private const float ValueWidth = SelectorRightX - ValueX;

        [Header("顶部信息")]
        [SerializeField]
        private Text _titleText;

        [SerializeField]
        private Text _stepText;

        [SerializeField]
        private Text _bondText;

        [Header("对话")]
        [SerializeField]
        private Text _replyText;   // 她的回应（选项的 say）

        [SerializeField]
        private Text _dialogText;

        [SerializeField]
        private RectTransform _choiceRoot;

        [SerializeField]
        private Button _exitButton;

        private GameObject _menuRoot;
        private RectTransform _menuContent;
        private ScrollRect _menuScroll;
        private Text _chapterLabel;
        private Text _fontLabel;
        private Text _fontFamilyLabel;
        private Text _lineLabel;
        private Text _backgroundLabel;
        private Text _positionLabel;
        private Text _storyLabel;
        private Text _statusText;
        private Button _deleteButton;

        private GameObject _cardRoot;
        private Text _cardTitle;
        private Text _cardBody;
        private Button _cardConfirm;
        private Button _cardCancel;
        private Text _cardConfirmLabel;
        private Text _cardCancelLabel;
        private Action _cardConfirmAction;

        private StoryChapter _activeChapter;
        private StoryLibrary _library;
        private StoryBook _builtinBook;
        private string _activeStoryId = StoryLibraryConstants.BuiltinId;
        private int _chapterIndex;
        private Font _systemFont;
        private Font _menuFont;
        private static readonly string[] BackgroundNames = { "默认", "夜色", "日光" };

        private GameObject _backgroundObject;
        private MeshRenderer _backgroundRenderer;
        private Material _backgroundMaterial;
        private Texture2D _backgroundTexture;
        private Mesh _backgroundMesh;
        private bool _customBackgroundActive;

        private readonly GameObject[] _sceneLayers = new GameObject[2];
        private readonly MeshRenderer[] _sceneRenderers = new MeshRenderer[2];
        private readonly Material[] _sceneMaterials = new Material[2];
        private Mesh _sceneMesh;
        private readonly float[] _sceneAlpha = new float[2];
        private readonly float[] _sceneFromAlpha = new float[2];
        private readonly float[] _sceneTargetAlpha = new float[2];
        private string _sceneCurrentName = string.Empty;
        private string _sceneCurrentPath = string.Empty;
        private int _sceneActiveLayer = -1;
        private bool _sceneFadeRunning;
        private bool _sceneClearing;
        private float _sceneFadeElapsed;
        private const float SceneFadeDuration = 0.32f;
        private int _sceneApplyCount;
        private int _scenePreloadVersion;
        private bool _imageLibraryOpen;
        private GameObject _imageLibraryRoot;
        private RectTransform _imageLibraryContent;
        private ScrollRect _imageLibraryScroll;
        private Text _imageLibraryStatus;
        private Text _imageLibraryEmpty;
        private Button _imageLibraryImportButton;
        private readonly List<ImageLibraryRow> _imageLibraryRows = new List<ImageLibraryRow>();
        private bool _imageLibraryPortrait;
        private float _imageLibraryRowWidth = 1500f;
        private float _imageLibraryRowHeight = 116f;
        private float _imageLibraryRowStep = 124f;
        private bool _imageImportPending;
        private bool _imageImportBusy;
        private float _imageImportStartedAt;
        private const float ImageImportTimeoutSeconds = 60f;
        private bool _imageRenameDraining;
        private readonly Queue<ImageRenameRequest> _imageRenameQueue = new Queue<ImageRenameRequest>();

        private bool _backgroundPickPending;
        private bool _importPickPending;
        private bool _exportPickPending;

        [Header("模型")]
        [SerializeField]
        private Transform _modelRoot;

        [SerializeField]
        private MouthSync _mouth;

        [SerializeField]
        private Camera _camera;

        [Header("舞台分区")]
        [Tooltip("对话框顶边占屏高比例（模型不许压到这里以下）")]
        [SerializeField, Range(0f, 1f)]
        private float _dialogTopFraction = 0.348f;

        [Tooltip("顶部信息条高度占屏高比例")]
        [SerializeField, Range(0f, 1f)]
        private float _topBarFraction = 0.085f;

        [Header("节奏")]
        [Tooltip("打字机速度（字/秒）")]
        [SerializeField, Range(10f, 200f)]
        private float _charactersPerSecond = 45f;

        [Tooltip("章节 id；留空用 PlayerPrefs 里选的，再不然用第一本")]
        [SerializeField]
        private string _chapterId = string.Empty;

        private StoryRunner _runner;
        private StoryNode _pendingNode;
        private StoryNode _currentNode;
        private StoryEnding _pendingEnding;
        private bool _replyPending;
        private float _replyUntil;
        private float _replyTestOverrideSeconds = -1f;

        private bool _typing;
        private string _fullText = string.Empty;
        private float _shownChars;

        private readonly List<Button> _choiceButtons = new List<Button>();
        private bool _choicesBuilt;
        private Button _reviewButton;
        private Button _backButton;
        private Button _continueButton;
        private GameObject _reviewRoot;
        private Text _reviewBody;
        private ScrollRect _reviewScroll;
        private RectTransform _reviewContent;
        private bool _reviewOpen;
        private bool _reviewScrollPending;
        private bool _pendingScreen;
        private bool _suppressEndingFlash;
        private Text _exportFormatLabel;
        private float _modelX;
        private float _modelTargetX;
        private float _modelFraction = 0.5f;
        private SettingsLayout _layout;
        private ModelHost _modelHost;
        private bool _hostSubscribed;
        private bool _bootstrapped;
        private bool _dualStageOverride;
        private bool _theaterMode;
        private string _theaterSceneBg = string.Empty;
        private bool _theaterImageLibraryRequested;
        private MultiTheaterController _multiController;
        private PetGaze _storyGaze;
        private bool _storyGazeSuppressed;
        private bool _storyGazeLeaving;

        // 舞台布局：半身取景（bustCrop 取设置，默认 0.32；zoom 夹 1~1.15），底部裁出屏幕外

        private bool _stageReady;
        private float _stageRatio = 1f;
        private float _viewportWidth;
        private float _viewportHeight;
        private float _stageTopY;
        private float _stageBottomY;
        private float _boundsMinOffsetY;
        private float _boundsCenterOffsetX;
        private Vector3 _baseRootPosition;
        private Vector3 _baseLocalScale = Vector3.one;

        /// <summary>本次剧情实际用的 zoom（1~1.15）。</summary>
        public float Zoom { get; private set; } = 1f;

        /// <summary>本次剧情实际用的半身裁剪比例（来自设置）。</summary>
        public float Crop { get; private set; } = 0.32f;

        public StoryRunner Runner
        {
            get { return _runner; }
        }

        public string DialogText
        {
            get { return _dialogText != null ? _dialogText.text : string.Empty; }
        }

        public Transform StageModelRoot
        {
            get { return _modelRoot; }
        }

        public bool IsStageReady
        {
            get { return _stageReady; }
        }

        public float TopBarFraction
        {
            get { return _topBarFraction; }
        }

        public bool IsTheaterMode { get { return _theaterMode; } }
        public ModelHost Host { get { return _modelHost; } }
        public PetGaze StoryGazeForTest { get { return _storyGaze; } }
        public bool IsStoryGazeSuppressedForTest { get { return _storyGazeSuppressed; } }
        public Camera ViewCamera { get { return _camera != null ? _camera : Camera.main; } }
        public Font UiFont
        {
            get
            {
                return _menuFont != null ? _menuFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            }
        }

        public bool HasStageModelRoot { get { return _modelRoot != null; } }
        public Action<string> TheaterStatusChanged;

        /// <summary>剧场/B 加载失败回退单人：重新按单模型舞台布局 A。</summary>
        public void ConfigureSingleStageFallback()
        {
            _dualStageOverride = false;
            SetupStage();
            if (_stageReady) ApplyStoryPosition();
        }

        public string TheaterBackgroundLabel
        {
            get
            {
                var settings = SettingsStore.Current;
                return _customBackgroundActive ? "自定义" : BackgroundName(settings != null ? settings.storyBackground : "default");
            }
        }

        public void TheaterCycleBackground(int delta)
        {
            CycleBackground(delta);
        }

        public void TheaterPickBackground()
        {
            PickBackground();
        }

        public void TheaterSetBackgroundDefault()
        {
            SetBackgroundDefault();
        }

        /// <summary>D-2 V2：按当前剧场记录的预设/自定义图应用背景；自定义图损坏回退预设背景。</summary>
        public void ApplyTheaterBackground(string preset, string fallbackPreset, string theaterId,
            out bool customActive, out bool corrupt)
        {
            customActive = false;
            corrupt = false;
            var isCustom = string.Equals(preset, MultiBackgroundStore.PresetCustom, StringComparison.Ordinal);
            var fallback = MultiBackgroundStore.NormalizeBasePreset(fallbackPreset);
            var cam = _camera != null ? _camera : Camera.main;
            if (isCustom && !string.IsNullOrEmpty(theaterId) && MultiBackgroundStore.HasCustom(theaterId))
            {
                Texture2D texture;
                MultiBackgroundLoadStatus status;
                if (MultiBackgroundStore.TryLoadTexture(theaterId, out texture, out status) && texture != null)
                {
                    ApplyCustomBackground(texture, cam);
                    customActive = true;
                }
                else
                {
                    corrupt = true;
                    Debug.LogWarning("[StoryView] 剧场自定义背景损坏或缺失，回退预设 theater=" + theaterId
                        + " status=" + status);
                }
            }

            _customBackgroundActive = customActive;
            if (!customActive)
            {
                ReleaseBackgroundTexture();
                if (cam != null)
                {
                    cam.backgroundColor = BackgroundColor(isCustom ? fallback : preset);
                }
            }
        }

        /// <summary>D-2 spike：双模型舞台接管 A 的位置/缩放，退出时恢复单模型舞台。</summary>
        public void SetDualStageOverride(bool on)
        {
            _dualStageOverride = on;
            if (!on && _stageReady)
            {
                SetupStage();
                ApplyStoryPosition();
            }
        }

        public bool DualStageOverride
        {
            get { return _dualStageOverride; }
        }

        public string ReplyText
        {
            get { return _replyText != null ? _replyText.text : string.Empty; }
        }

        public bool IsTyping
        {
            get { return _typing; }
        }

        public int ChoiceCount
        {
            get { return _choiceButtons.Count; }
        }

        /// <summary>验收加速用：同时缩短选项气泡与口型时长；默认 -1 按 SpeechTiming 计算。</summary>
        public float ReplySeconds
        {
            get { return _replyTestOverrideSeconds; }
            set { _replyTestOverrideSeconds = Mathf.Clamp(value, 0.02f, 10f); }
        }

        public bool IsMenuOpen
        {
            get { return _menuRoot != null && _menuRoot.activeSelf; }
        }

        public bool IsCardOpen
        {
            get { return _cardRoot != null && _cardRoot.activeSelf; }
        }

        public bool IsReviewOpen
        {
            get { return _reviewOpen && _reviewRoot != null && _reviewRoot.activeSelf; }
        }

        public int ReviewCountForTest
        {
            get { return _runner != null ? _runner.LogCount : 0; }
        }

        public string ReviewTextForTest
        {
            get { return _reviewBody != null ? _reviewBody.text : string.Empty; }
        }

        public string CurrentPageTextForTest
        {
            get { return _runner != null ? _runner.CurrentPageText : string.Empty; }
        }

        public int CurrentPageForTest { get { return _runner != null ? _runner.Page : 0; } }
        public int CurrentPageCountForTest { get { return _runner != null ? _runner.PageCount : 0; } }
        public bool CanGoBackForTest { get { return _runner != null && _runner.CanGoBack; } }
        public bool RunnerHasExprForTest { get { return _runner != null && _runner.HasExpr; } }
        public string RunnerExprForTest { get { return _runner != null ? _runner.Expr : string.Empty; } }
        public bool RunnerHasBgForTest { get { return _runner != null && _runner.HasBg; } }
        public string RunnerBgForTest { get { return _runner != null ? _runner.Bg : string.Empty; } }

        public void OpenReviewForTest() { OpenReview(); }
        public void CloseReviewForTest() { CloseReview(); }
        public void GoBackForTest() { GoBack(); }
        public void FindReadingButtonClickForTest(string name)
        {
            var button = FindReadingButton(name);
            if (button != null) button.onClick.Invoke();
        }
        public bool HasReadingButtonForTest(string name) { return FindReadingButton(name) != null; }
        public float MenuScrollPositionForTest
        {
            get { return _menuScroll != null ? _menuScroll.verticalNormalizedPosition : -1f; }
        }
        public float MenuScrollContentHeightForTest
        {
            get { return _menuScroll != null && _menuScroll.content != null
                ? _menuScroll.content.rect.height : 0f; }
        }
        public float MenuScrollViewportHeightForTest
        {
            get { return _menuScroll != null && _menuScroll.viewport != null
                ? _menuScroll.viewport.rect.height : 0f; }
        }
        public void SetMenuScrollPositionForTest(float value)
        {
            if (_menuScroll == null) return;
            Canvas.ForceUpdateCanvases();
            _menuScroll.verticalNormalizedPosition = Mathf.Clamp01(value);
        }
        public RectTransform ReadingButtonRectForTest(string name)
        {
            var button = FindReadingButton(name);
            return button != null ? (RectTransform)button.transform : null;
        }
        public string ExportFormatLabelForTest
        {
            get { return _exportFormatLabel != null ? _exportFormatLabel.text : string.Empty; }
        }

        public string[] OpenMenuRootTextsForTest()
        {
            return _menuRoot != null
                ? _menuRoot.GetComponentsInChildren<Text>(true).Select(t => t.text).ToArray()
                : new string[0];
        }

        public RectTransform BondRectForTest
        {
            get { return _bondText != null ? _bondText.rectTransform : null; }
        }

        public bool DialogBestFitEnabledForTest
        {
            get { return _dialogText != null && _dialogText.resizeTextForBestFit; }
        }

        public int DialogBestFitMaxForTest
        {
            get { return _dialogText != null ? _dialogText.resizeTextMaxSize : 0; }
        }

        public bool DialogTruncateOverflowForTest
        {
            get { return _dialogText != null && _dialogText.verticalOverflow == VerticalWrapMode.Truncate; }
        }

        public string CardTitleForTest
        {
            get { return _cardTitle != null ? _cardTitle.text : string.Empty; }
        }

        public string CardBodyForTest
        {
            get { return _cardBody != null ? _cardBody.text : string.Empty; }
        }

        public string StatusTextForTest
        {
            get { return _statusText != null ? _statusText.text : string.Empty; }
        }

        public string CurrentFontFamily
        {
            get { return SettingsStore.Current.storyFont.family; }
        }

        public string CurrentFontDisplayName
        {
            get { return StoryFonts.LabelFor(SettingsStore.Current.storyFont.family); }
        }

        public string DialogFontNameForTest
        {
            get { return _dialogText != null && _dialogText.font != null ? _dialogText.font.name : string.Empty; }
        }

        public string ActiveStoryId
        {
            get { return _activeStoryId; }
        }

        public string ActiveChapterId
        {
            get { return _chapterId; }
        }

        public bool CustomBackgroundActive
        {
            get { return _customBackgroundActive; }
        }

        public int LibraryChapterCount
        {
            get { return _library != null ? _library.Chapters.Count : 0; }
        }

        public string MenuSummary
        {
            get
            {
                var settings = SettingsStore.Current;
                return (_activeChapter != null ? _activeChapter.Title : "-")
                    + "|" + settings.storyFont.size.ToString("F1")
                    + "|" + settings.storyFont.line.ToString("F2")
                    + "|" + settings.storyBackground
                    + "|pos=" + settings.storyPosition;
            }
        }

        public void OpenMenu()
        {
            if (_menuRoot == null)
            {
                BuildMenu();
            }

            if (_menuRoot != null)
            {
                CloseReview();
                _menuRoot.SetActive(true);
                _menuRoot.transform.SetAsLastSibling();
                RefreshMenuLabels();
                RefreshVisibleScrollbar(_menuScroll);
            }
        }

        public void CloseMenu()
        {
            CloseCard();
            if (_menuRoot != null)
            {
                _menuRoot.SetActive(false);
            }
        }

        private float SpeechRate()
        {
            if (_mouth != null) return _mouth.Rate;
            var settings = SettingsStore.Current;
            return settings != null ? settings.mouthRate : SpeechTiming.DefaultRate;
        }

        private void Awake()
        {
            if (MultiTheaterSession.Active || MultiTheaterSession.PendingEntry)
            {
                MultiTheaterSession.Entered();
                _theaterMode = true;
                _activeStoryId = "multi";
                _chapterId = "theater";
            }

            if (!PetModeGuard.IsActive)
            {
                if (_theaterMode)
                {
                    PetModeGuard.Enter(PetModeGuardKind.Multi);
                }
                else
                {
                    PetModeGuard.EndActiveIdlePreset("story");
                    PetModeGuard.Enter(PetModeGuardKind.Story);
                }
            }

            if (_camera == null)
            {
                _camera = Camera.main;
            }

            _menuFont = _dialogText != null ? _dialogText.font : null;
            if (_menuFont == null)
            {
                _menuFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            }

            _systemFont = _menuFont;
            if (_theaterMode)
            {
                if (_dialogText != null && _dialogText.transform.parent != null)
                {
                    _dialogText.transform.parent.gameObject.SetActive(false);
                }

                if (_titleText != null && _titleText.transform.parent != null)
                {
                    _titleText.transform.parent.gameObject.SetActive(false);
                }

                _multiController = gameObject.AddComponent<MultiTheaterController>();
            }

            if (_bondText != null)
            {
                var bondRect = _bondText.rectTransform;
                bondRect.anchoredPosition = new Vector2(BondRightOffsetX, bondRect.anchoredPosition.y);
            }

            ConfigureDialogTextFit();

            if (_exitButton != null)
            {
                _exitButton.onClick.AddListener(ExitStory);
            }

            BindModelHost();
            ApplyHostModel(false);
            EnsureSingleStoryGazeSuppressed();
        }

        private void ConfigureDialogTextFit()
        {
            if (_dialogText == null)
            {
                return;
            }

            _dialogText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _dialogText.verticalOverflow = VerticalWrapMode.Truncate;
            _dialogText.resizeTextForBestFit = true;
            _dialogText.resizeTextMinSize = 10;
            _dialogText.resizeTextMaxSize = Mathf.Max(10, _dialogText.fontSize);
        }

        private void Start()
        {
            BindModelHost();
            EnsureSingleStoryGazeSuppressed();
            StartCoroutine(Bootstrap());
        }

        private IEnumerator Bootstrap()
        {
            // 等两帧让 Cubism 把 mesh 生成出来，才量得到模型包围盒
            yield return null;
            yield return null;
            BindModelHost();
            ApplyHostModel(false);
            if (_theaterMode)
            {
                if (_multiController != null) _multiController.Initialize(this);
                _bootstrapped = true;
                yield break;
            }

            SetupStage();
            _bootstrapped = true;
            BuildMenu();
            ApplyStoryStyle();
            yield return StartCoroutine(LoadAndStart());
        }

        private void BindModelHost()
        {
            if (_modelHost == null)
            {
                _modelHost = FindObjectOfType<ModelHost>();
            }

            if (_modelHost == null)
            {
                return;
            }

            if (!_hostSubscribed)
            {
                _modelHost.ModelChanged += OnHostModelChanged;
                _hostSubscribed = true;
            }
        }

        private void OnHostModelChanged()
        {
            ApplyHostModel(true);
            EnsureSingleStoryGazeSuppressed();
            if (!_theaterMode && _runner != null && _runner.Chapter != null)
            {
                ApplyPersistentStoryExpression();
            }
        }

        /// <summary>Release 剧情场景：ModelHost 加载/切换当前外部模型后重绑舞台根与口型。</summary>
        private void ApplyHostModel(bool rebindStage)
        {
            EnsureSingleStoryGazeSuppressed();
            if (_modelHost == null)
            {
                return;
            }

            var hostExpressions = StoryExpressions();
            if (hostExpressions != null)
            {
                hostExpressions.RestoreManualFromSettingsIfNeeded();
            }

            var model = _modelHost.CurrentModel;
            if (model == null)
            {
                if (_modelRoot != null)
                {
                    _modelRoot = null;
                    _mouth = null;
                    _stageReady = false;
                }

                return;
            }

            var root = ResolveVisualRoot(model);
            if (root == _modelRoot)
            {
                if (_mouth == null)
                {
                    _mouth = _modelHost.GetComponent<MouthSync>();
                }

                return;
            }

            _modelRoot = root;
            _mouth = _modelHost.GetComponent<MouthSync>();
            _stageReady = false;
            Debug.Log("CI_STORY_MODEL_BOUND host=True model=" + model.name
                + " root=" + (root != null ? root.name : "null"));
            if (rebindStage && _bootstrapped && !_theaterMode)
            {
                SetupStage();
                if (_stageReady)
                {
                    ApplyStoryPosition();
                }
            }
        }

        /// <summary>单人剧情屏蔽用户触摸/鼠标/漫游/悬停视线（不改保存滑杆/脚本视线/表情/口型/物理）。</summary>
        private void EnsureSingleStoryGazeSuppressed()
        {
            if (_theaterMode || _storyGazeLeaving) return;
            var gaze = _modelHost != null ? _modelHost.GetComponent<PetGaze>() : null;
            if (gaze == null) gaze = FindObjectOfType<PetGaze>();
            if (gaze == null) return;
            if (_storyGaze != gaze)
            {
                if (_storyGaze != null && _storyGazeSuppressed)
                {
                    _storyGaze.SetUserTrackingSuppressed(false);
                }

                _storyGaze = gaze;
                _storyGazeSuppressed = false;
            }

            if (!_storyGazeSuppressed || !gaze.UserTrackingSuppressed)
            {
                gaze.SetUserTrackingSuppressed(true);
                _storyGazeSuppressed = true;
            }
        }

        private void ReleaseSingleStoryGazeSuppression()
        {
            if (_theaterMode) return;
            if (_storyGaze != null && _storyGazeSuppressed)
            {
                _storyGaze.SetUserTrackingSuppressed(false);
            }

            _storyGazeSuppressed = false;
            _storyGaze = null;
        }

        private static Transform ResolveVisualRoot(CubismModel model)
        {
            if (model == null)
            {
                return null;
            }

            var t = model.transform;
            if (t.parent != null && t.parent.name == "M3SpikeModelRoot")
            {
                return t.parent;
            }

            return t;
        }

        private IEnumerator LoadAndStart()
        {
            StoryLibrary loaded = null;
            string error = null;

            yield return StoryLibrary.LoadRoutine(
                library => loaded = library,
                message => error = message);

            if (loaded == null)
            {
                SetDialogText("剧情数据加载失败：" + (error ?? "未知错误"));
                Debug.LogError("[StoryView] 剧情数据加载失败：" + error);
                yield break;
            }

            _library = loaded;
            _builtinBook = _library.Builtin;

            var chapterPref = !string.IsNullOrEmpty(_chapterId)
                ? _chapterId
                : PlayerPrefs.GetString(StoryFlow.ChapterKey, string.Empty);
            var storyPref = PlayerPrefs.GetString(StoryFlow.StoryKey, StoryLibraryConstants.BuiltinId);
            var chapterRef = _library.FindChapter(storyPref, chapterPref);
            if (chapterRef == null && !string.IsNullOrEmpty(chapterPref))
            {
                chapterRef = _library.FindChapterAnyStory(chapterPref);
            }

            if (chapterRef == null)
            {
                chapterRef = _library.FirstChapter;
            }

            if (chapterRef == null)
            {
                SetDialogText("没有可用的章节");
                yield break;
            }

            var progress = StoryProgressStore.Load(chapterRef.StoryId, chapterRef.ChapterId);
            StartChapterWithProgress(chapterRef, progress);
        }

        private void StartChapterWithProgress(StoryChapterRef chapterRef, StoryProgressEntry progress,
            bool keepMenuOpen = false)
        {
            StartChapterCore(chapterRef, 0, null, progress, keepMenuOpen);
        }

        private void StartChapter(StoryChapterRef chapterRef, int startScore, string startNode,
            bool keepMenuOpen = false)
        {
            StartChapterCore(chapterRef, startScore, startNode, null, keepMenuOpen);
        }

        private void StartChapterCore(StoryChapterRef chapterRef, int startScore, string startNode,
            StoryProgressEntry progress, bool keepMenuOpen = false)
        {
            if (chapterRef == null || chapterRef.Chapter == null)
            {
                return;
            }

            var menuScroll = keepMenuOpen && _menuRoot != null && _menuRoot.activeSelf
                && _menuScroll != null ? _menuScroll.verticalNormalizedPosition : -1f;
            CloseReview();
            CloseCard();
            if (!keepMenuOpen)
            {
                CloseMenu();
            }

            HideSceneBackgroundImmediate();
            ClearChoices();
            HideReply();
            _replyPending = false;
            _pendingScreen = false;
            _pendingNode = null;
            _pendingEnding = null;

            _activeStoryId = chapterRef.StoryId;
            _chapterId = chapterRef.ChapterId;
            _activeChapter = chapterRef.Chapter;
            _chapterIndex = _library != null
                ? Mathf.Max(0, _library.IndexOf(_activeStoryId, _chapterId))
                : 0;

            if (_titleText != null)
            {
                _titleText.text = _activeChapter.Title;
            }

            if (_replyText != null)
            {
                _replyText.text = string.Empty;
                _replyText.enabled = false;
            }

            if (_runner != null)
            {
                _runner.NodeEntered -= OnNodeEntered;
                _runner.ChoiceApplied -= OnChoiceApplied;
                _runner.EndingReached -= OnEndingReached;
            }

            _runner = new StoryRunner();
            _runner.NodeEntered += OnNodeEntered;
            _runner.ChoiceApplied += OnChoiceApplied;
            _runner.EndingReached += OnEndingReached;
            EnsureReadingUi();
            PrepareStoryExpressions();
            if (progress != null)
            {
                _suppressEndingFlash = true;
                _runner.Restore(_activeChapter, progress);
                _suppressEndingFlash = false;
            }
            else
            {
                _runner.Start(_activeChapter, startScore, startNode);
            }

            ApplyStoryStyle();
            ApplyChapterBackground();
            ApplyStoryPosition();
            RefreshMenuLabels();
            ShowCurrentScreen();
            if (keepMenuOpen && menuScroll >= 0f && _menuRoot != null && _menuRoot.activeSelf
                && _menuScroll != null)
            {
                Canvas.ForceUpdateCanvases();
                _menuScroll.verticalNormalizedPosition = menuScroll;
            }
        }

        private PetExpressions StoryExpressions()
        {
            if (_modelHost == null) BindModelHost();
            return _modelHost != null ? _modelHost.GetComponent<PetExpressions>() : null;
        }

        private void PrepareStoryExpressions()
        {
            if (!_theaterMode)
            {
                PetModeGuard.EndActiveIdlePreset("storyPrepare");
                if (!PetModeGuard.IsActive)
                {
                    PetModeGuard.Enter(PetModeGuardKind.Story);
                }
            }

            var exp = StoryExpressions();
            if (exp == null) return;
            exp.ClearStoryExpression();
            exp.CancelFlash();
            exp.ClearAutoExpression(true);
        }

        private void LeaveStoryExpressions()
        {
            var exp = StoryExpressions();
            if (exp == null) return;
            exp.ClearStoryExpression();
            exp.CancelFlash();
        }

        private void ApplyPersistentStoryExpression()
        {
            if (_runner == null) return;
            var exp = StoryExpressions();
            if (exp == null) return;
            if (_runner.HasExpr) exp.SetStoryExpression(_runner.Expr);
            else exp.ClearStoryExpression(false);
        }

        private const float StoryChoiceEndingFlashSeconds = 2.5f;

        private void FlashStoryExpression(string expression)
        {
            if (string.IsNullOrEmpty(expression)) return;
            var exp = StoryExpressions();
            if (exp != null) exp.FlashStoryExpression(expression, StoryChoiceEndingFlashSeconds);
        }

        private void StopStorySpeech()
        {
            if (_mouth != null) _mouth.Stop();
        }

        // ------------------------------------------------------------------ 剧情 ⋯ 设置

        private void BuildMenu()
        {
            if (_dialogText == null || _dialogText.canvas == null)
            {
                return;
            }

            var canvas = (RectTransform)_dialogText.canvas.transform;
            var font = _menuFont != null
                ? _menuFont
                : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            // 顶栏「⋯」
            var topBar = _titleText != null ? _titleText.transform.parent : null;
            if (topBar != null)
            {
                var button = CreateButton((RectTransform)topBar, "StoryMenuBtn", "⋯", 32,
                    new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(90f, 60f),
                    new Vector2(-230f, -16f), new Color(0.16f, 0.19f, 0.27f, 0.96f), font);
                button.onClick.AddListener(OpenMenu);
            }

            var panel = new GameObject("StorySettings", typeof(RectTransform), typeof(Image));
            panel.transform.SetParent(canvas, false);
            var panelRect = (RectTransform)panel.transform;
            panelRect.anchorMin = new Vector2(0.5f, 0.5f);
            panelRect.anchorMax = new Vector2(0.5f, 0.5f);
            panelRect.pivot = new Vector2(0.5f, 0.5f);
            panelRect.sizeDelta = new Vector2(920f, 780f);
            panelRect.anchoredPosition = new Vector2(0f, 0f);
            var panelImage = panel.GetComponent<Image>();
            panelImage.sprite = UiSprites.RoundedRect(36, 2);
            panelImage.type = Image.Type.Sliced;
            panelImage.color = new Color(0.05f, 0.07f, 0.10f, 0.98f);
            _menuRoot = panel;

            var title = CreateLabel(panelRect, "剧情设置", 36, font, new Vector2(0f, 1f),
                new Vector2(0f, 1f), new Vector2(400f, 60f), new Vector2(40f, -26f));
            title.alignment = TextAnchor.MiddleLeft;
            title.color = new Color(0.93f, 0.96f, 1f, 1f);

            var close = CreateButton(panelRect, "Close", "✕", 30,
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(76f, 76f),
                new Vector2(-24f, -24f), new Color(1f, 1f, 1f, 0.10f), font);
            close.onClick.AddListener(CloseMenu);

            // 滚动容器：两个横屏分辨率的可用高度不同，设置内容始终可滚动
            var scrollGo = new GameObject("Scroll", typeof(RectTransform), typeof(ScrollRect));
            scrollGo.transform.SetParent(panelRect, false);
            var scrollRect = (RectTransform)scrollGo.transform;
            scrollRect.anchorMin = Vector2.zero;
            scrollRect.anchorMax = Vector2.one;
            scrollRect.offsetMin = new Vector2(20f, 20f);
            scrollRect.offsetMax = new Vector2(-20f, -108f);
            _menuScroll = scrollGo.GetComponent<ScrollRect>();
            _menuScroll.horizontal = false;
            _menuScroll.vertical = true;
            _menuScroll.movementType = ScrollRect.MovementType.Clamped;
            _menuScroll.scrollSensitivity = 40f;

            var viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(Image), typeof(RectMask2D));
            viewportGo.transform.SetParent(scrollGo.transform, false);
            var viewportRect = (RectTransform)viewportGo.transform;
            viewportRect.anchorMin = Vector2.zero;
            viewportRect.anchorMax = Vector2.one;
            viewportRect.offsetMin = Vector2.zero;
            viewportRect.offsetMax = new Vector2(-40f, 0f);
            var viewportImage = viewportGo.GetComponent<Image>();
            viewportImage.color = new Color(0f, 0f, 0f, 0f);
            viewportImage.raycastTarget = true;

            var contentGo = new GameObject("Content", typeof(RectTransform));
            contentGo.transform.SetParent(viewportGo.transform, false);
            _menuContent = (RectTransform)contentGo.transform;
            _menuContent.anchorMin = new Vector2(0f, 1f);
            _menuContent.anchorMax = new Vector2(1f, 1f);
            _menuContent.pivot = new Vector2(0.5f, 1f);
            _menuContent.anchoredPosition = Vector2.zero;
            _menuContent.sizeDelta = new Vector2(0f, 950f);

            _menuScroll.viewport = viewportRect;
            _menuScroll.content = _menuContent;
            CreateVerticalScrollbar(_menuScroll, scrollRect, 34f, 3f, 4f, 4f);

            // 章节
            CreateMenuLabel(_menuContent, "ChapterLabelTitle", "章节", 28, 16f, -8f, 100f, 56f,
                TextAnchor.MiddleLeft, font);
            var prev = CreateMenuButton(_menuContent, "ChapterPrev", "‹", 30, SelectorLeftX, -8f, SelectorWidth, 56f,
                new Color(1f, 1f, 1f, 0.10f), font, () => CycleChapter(-1));
            _chapterLabel = CreateMenuLabel(_menuContent, "ChapterLabel", "-", 28, ValueX, -8f, ValueWidth, 56f,
                TextAnchor.MiddleCenter, font);
            var next = CreateMenuButton(_menuContent, "ChapterNext", "›", 30, SelectorRightX, -8f, SelectorWidth, 56f,
                new Color(1f, 1f, 1f, 0.10f), font, () => CycleChapter(1));

            // 位置
            CreateMenuLabel(_menuContent, "PositionTitle", "位置", 28, 16f, -72f, 100f, 56f,
                TextAnchor.MiddleLeft, font);
            CreateMenuButton(_menuContent, "PositionPrev", "‹", 30, SelectorLeftX, -72f, SelectorWidth, 56f,
                new Color(1f, 1f, 1f, 0.10f), font, () => CyclePosition(-1));
            _positionLabel = CreateMenuLabel(_menuContent, "PositionLabel", "中", 28, ValueX, -72f,
                ValueWidth, 56f, TextAnchor.MiddleCenter, font);
            CreateMenuButton(_menuContent, "PositionNext", "›", 30, SelectorRightX, -72f, SelectorWidth, 56f,
                new Color(1f, 1f, 1f, 0.10f), font, () => CyclePosition(1));

            // 字体
            CreateMenuLabel(_menuContent, "FontFamilyTitle", "字体", 28, 16f, -136f, 100f, 56f,
                TextAnchor.MiddleLeft, font);
            CreateMenuButton(_menuContent, "FontPrev", "‹", 30, SelectorLeftX, -136f, SelectorWidth, 56f,
                new Color(1f, 1f, 1f, 0.10f), font, () => CycleFont(-1));
            _fontFamilyLabel = CreateMenuLabel(_menuContent, "FontFamilyLabel",
                StoryFonts.Options[0].DisplayName, 26, ValueX, -136f, ValueWidth, 56f,
                TextAnchor.MiddleCenter, font);
            CreateMenuButton(_menuContent, "FontNext", "›", 30, SelectorRightX, -136f, SelectorWidth, 56f,
                new Color(1f, 1f, 1f, 0.10f), font, () => CycleFont(1));

            // 字号
            CreateMenuLabel(_menuContent, "FontSizeTitle", "字号", 28, 16f, -200f, 100f, 56f,
                TextAnchor.MiddleLeft, font);
            CreateMenuButton(_menuContent, "FontSizeMinus", "-", 30, SelectorLeftX, -200f, SelectorWidth, 56f,
                new Color(1f, 1f, 1f, 0.10f), font, () => AdjustFont(-1f));
            _fontLabel = CreateMenuLabel(_menuContent, "FontSizeLabel", "-", 28, ValueX, -200f,
                ValueWidth, 56f, TextAnchor.MiddleCenter, font);
            CreateMenuButton(_menuContent, "FontSizePlus", "+", 30, SelectorRightX, -200f, SelectorWidth, 56f,
                new Color(1f, 1f, 1f, 0.10f), font, () => AdjustFont(1f));

            // 行距
            CreateMenuLabel(_menuContent, "LineTitle", "行距", 28, 16f, -264f, 100f, 56f,
                TextAnchor.MiddleLeft, font);
            CreateMenuButton(_menuContent, "LineMinus", "-", 30, SelectorLeftX, -264f, SelectorWidth, 56f,
                new Color(1f, 1f, 1f, 0.10f), font, () => AdjustLine(-0.05f));
            _lineLabel = CreateMenuLabel(_menuContent, "LineLabel", "-", 28, ValueX, -264f,
                ValueWidth, 56f, TextAnchor.MiddleCenter, font);
            CreateMenuButton(_menuContent, "LinePlus", "+", 30, SelectorRightX, -264f, SelectorWidth, 56f,
                new Color(1f, 1f, 1f, 0.10f), font, () => AdjustLine(0.05f));

            // 背景
            CreateMenuLabel(_menuContent, "BackgroundTitle", "背景", 28, 16f, -328f, 100f, 56f,
                TextAnchor.MiddleLeft, font);
            _backgroundLabel = CreateMenuLabel(_menuContent, "BackgroundLabel", "默认", 26, 130f,
                -328f, 160f, 56f, TextAnchor.MiddleLeft, font);
            CreateMenuButton(_menuContent, "BackgroundPrev", "预设", 24, 300f, -328f, 120f, 56f,
                new Color(1f, 1f, 1f, 0.10f), font, () => CycleBackground(1));
            CreateMenuButton(_menuContent, "BackgroundPick", "选图", 24, 430f, -328f, 120f, 56f,
                new Color(0.20f, 0.45f, 0.78f, 0.90f), font, PickBackground);
            CreateMenuButton(_menuContent, "BackgroundDefault", "默认", 24, 560f, -328f, 120f, 56f,
                new Color(1f, 1f, 1f, 0.10f), font, SetBackgroundDefault);

            // 故事管理
            CreateMenuLabel(_menuContent, "StoryTitle", "故事", 28, 16f, -392f, 100f, 56f,
                TextAnchor.MiddleLeft, font);
            _storyLabel = CreateMenuLabel(_menuContent, "StoryLabel", "内置剧情", 24, 130f, -392f,
                210f, 56f, TextAnchor.MiddleLeft, font);
            CreateMenuButton(_menuContent, "ImportStory", "导入剧情", 24, 350f, -392f, 150f, 56f,
                new Color(0.20f, 0.45f, 0.78f, 0.90f), font, OpenImportStory);
            CreateMenuButton(_menuContent, "ExportStory", "导出", 24, 510f, -392f, 110f, 56f,
                new Color(1f, 1f, 1f, 0.10f), font, ExportCurrentStory);
            _deleteButton = CreateMenuButton(_menuContent, "DeleteStory", "删除", 24, 630f, -392f,
                110f, 56f, new Color(0.55f, 0.20f, 0.20f, 0.85f), font, RequestDeleteCurrentStory);

            // 导出格式 / 导出当前章节 / 模板 / AI 提示（图片库与工作台属阶段 2/3，本阶段不显示）
            CreateMenuLabel(_menuContent, "ExportFormatTitle", "导出格式", 28, 16f, -456f, 118f, 56f,
                TextAnchor.MiddleLeft, font);
            CreateMenuButton(_menuContent, "ExportFormatPrev", "‹", 30, SelectorLeftX, -456f, SelectorWidth, 56f,
                new Color(1f, 1f, 1f, 0.10f), font, () => CycleExportFormat(-1));
            _exportFormatLabel = CreateMenuLabel(_menuContent, "ExportFormatLabel", ".json", 26, ValueX, -456f,
                ValueWidth, 56f, TextAnchor.MiddleCenter, font);
            CreateMenuButton(_menuContent, "ExportFormatNext", "›", 30, SelectorRightX, -456f, SelectorWidth, 56f,
                new Color(1f, 1f, 1f, 0.10f), font, () => CycleExportFormat(1));
            CreateMenuButton(_menuContent, "ExportChapter", "导出当前", 24, 130f, -520f, 170f, 56f,
                new Color(0.20f, 0.45f, 0.78f, 0.90f), font, ExportCurrentChapter);
            CreateMenuButton(_menuContent, "ExportTemplate", "模板", 24, 320f, -520f, 140f, 56f,
                new Color(1f, 1f, 1f, 0.10f), font, ExportTemplate);
            CreateMenuButton(_menuContent, "AiPrompt", "AI 提示词", 24, 480f, -520f, 160f, 56f,
                new Color(1f, 1f, 1f, 0.10f), font, ExportAiPrompt);

            CreateMenuLabel(_menuContent, "ImageLibraryTitle", "场景图", 28, 16f, -594f, 100f, 56f,
                TextAnchor.MiddleLeft, font);
            CreateMenuButton(_menuContent, "ImageLibrary", "图片库", 24, 130f, -594f, 170f, 56f,
                new Color(0.20f, 0.45f, 0.78f, 0.90f), font, OpenImageLibrary);

            CreateMenuLabel(_menuContent, "WorkbenchTitle", "编辑", 28, 16f, -658f, 100f, 56f,
                TextAnchor.MiddleLeft, font);
            CreateMenuButton(_menuContent, "Workbench", "工作台", 24, 130f, -658f, 170f, 56f,
                new Color(0.30f, 0.52f, 0.78f, 0.95f), font, OpenWorkbench);

            _statusText = CreateMenuLabel(_menuContent, "StatusText", string.Empty, 22, 16f, -726f,
                800f, 130f, TextAnchor.UpperLeft, font);
            _statusText.color = new Color(0.70f, 0.78f, 0.92f, 1f);
            _statusText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _statusText.verticalOverflow = VerticalWrapMode.Overflow;

            _statusText.text = "内置剧情只读；导入用户故事后可在章节中切换游玩。";
            RefreshMenuLabels();
            CloseMenu();
        }

        private Text CreateMenuLabel(RectTransform parent, string name, string text, int size, float x, float y,
            float width, float height, TextAnchor alignment, Font font)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(width, height);

            var label = go.GetComponent<Text>();
            label.font = font != null ? font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            label.fontSize = size;
            label.color = new Color(0.85f, 0.90f, 1f, 1f);
            label.alignment = alignment;
            label.text = text;
            label.raycastTarget = false;
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            return label;
        }

        private Button CreateMenuButton(RectTransform parent, string name, string text, int size, float x, float y,
            float width, float height, Color color, Font font, UnityEngine.Events.UnityAction onClick)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(width, height);

            var image = go.GetComponent<Image>();
            image.sprite = UiSprites.RoundedRect(18, 2);
            image.type = Image.Type.Sliced;
            image.color = color;

            var button = go.GetComponent<Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(onClick);

            var labelGo = new GameObject("Text", typeof(RectTransform), typeof(Text));
            labelGo.transform.SetParent(rect, false);
            var labelRect = (RectTransform)labelGo.transform;
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = new Vector2(4f, 2f);
            labelRect.offsetMax = new Vector2(-4f, -2f);

            var label = labelGo.GetComponent<Text>();
            label.font = font != null ? font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            label.fontSize = size;
            label.alignment = TextAnchor.MiddleCenter;
            label.color = new Color(0.92f, 0.95f, 1f, 1f);
            label.text = text;
            label.raycastTarget = false;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.verticalOverflow = VerticalWrapMode.Overflow;

            if (_layout == null)
            {
                _layout = SettingsLayout.Load();
            }

            label.alignByGeometry = _layout.symbolAlignByGeometry;
            if (text == "✕" || text == "‹" || text == "›")
            {
                label.rectTransform.anchoredPosition = new Vector2(0f, _layout.symbolTextOffsetY);
            }

            return button;
        }

        private void CycleChapter(int delta)
        {
            if (_library == null || _library.Chapters.Count == 0)
            {
                return;
            }

            var count = _library.Chapters.Count;
            var index = _library.IndexOf(_activeStoryId, _chapterId);
            if (index < 0)
            {
                index = _chapterIndex;
            }

            index = ((index + delta) % count + count) % count;
            var chapterRef = _library.Chapters[index];
            if (chapterRef == null || chapterRef.Chapter == null)
            {
                return;
            }

            var scroll = _menuScroll != null ? _menuScroll.verticalNormalizedPosition : -1f;
            _chapterIndex = index;
            PlayerPrefs.SetString(StoryFlow.StoryKey, chapterRef.StoryId);
            PlayerPrefs.SetString(StoryFlow.ChapterKey, chapterRef.ChapterId);
            PlayerPrefs.Save();
            StartChapter(chapterRef, 0, null, true);
            RefreshMenuLabels();
            SetStatus("已切换章节：" + chapterRef.Chapter.Title);
            if (scroll >= 0f && _menuScroll != null)
            {
                Canvas.ForceUpdateCanvases();
                _menuScroll.verticalNormalizedPosition = scroll;
            }
        }

        private void AdjustFont(float delta)
        {
            var settings = SettingsStore.Current;
            settings.storyFont.size = Mathf.Clamp(settings.storyFont.size + delta, 11f, 24f);
            ApplyStoryStyle();
            SettingsStore.Save();
            RefreshMenuLabels();
        }

        private void AdjustLine(float delta)
        {
            var settings = SettingsStore.Current;
            settings.storyFont.line = Mathf.Clamp(settings.storyFont.line + delta, 1.2f, 2.6f);
            ApplyStoryStyle();
            SettingsStore.Save();
            RefreshMenuLabels();
        }

        private void CycleFont(int delta)
        {
            var settings = SettingsStore.Current;
            settings.storyFont.family = StoryFonts.Next(settings.storyFont.family, delta);
            SettingsStore.Save();
            ApplyStoryStyle();
            RefreshMenuLabels();
            SetStatus("字体：" + StoryFonts.LabelFor(settings.storyFont.family));
        }

        private void CycleBackground(int delta)
        {
            var settings = SettingsStore.Current;
            var currentName = BackgroundName(settings.storyBackground);
            var index = Mathf.Max(0, Array.IndexOf(BackgroundNames, currentName));
            index = (index + delta + BackgroundNames.Length) % BackgroundNames.Length;
            var id = BackgroundNames[index] == "夜色" ? "night"
                : BackgroundNames[index] == "日光" ? "day" : "default";
            ClearCurrentChapterBackground();
            settings.storyBackground = id;
            SettingsStore.Save();
            ApplyChapterBackground();
            RefreshMenuLabels();
            SetStatus("背景：" + BackgroundNames[index]);
        }

        private void SetBackgroundDefault()
        {
            ClearCurrentChapterBackground();
            var settings = SettingsStore.Current;
            settings.storyBackground = "default";
            SettingsStore.Save();
            ApplyChapterBackground();
            RefreshMenuLabels();
            SetStatus("已恢复默认背景");
        }

        private void ClearCurrentChapterBackground()
        {
            if (!string.IsNullOrEmpty(_activeStoryId) && !string.IsNullOrEmpty(_chapterId))
            {
                StoryBackgroundStore.Clear(_activeStoryId, _chapterId);
            }
        }

        private void PickBackground()
        {
            if (_backgroundPickPending)
            {
                return;
            }

            _backgroundPickPending = true;
            SetStatus("请选择背景图片…");
            StoryBackgroundPicker.PickImage(OnBackgroundPicked, OnBackgroundPickCancelled,
                OnBackgroundPickError);
        }

        private void OnBackgroundPicked(string path)
        {
            _backgroundPickPending = false;
            if (string.IsNullOrEmpty(path))
            {
                SetStatus("选图失败：未返回文件");
                return;
            }

            if (string.IsNullOrEmpty(_activeStoryId) || string.IsNullOrEmpty(_chapterId))
            {
                StoryStorage.TryDelete(path);
                SetStatus("当前没有可用章节");
                return;
            }

            var result = StoryBackgroundStore.SaveFromFile(_activeStoryId, _chapterId, path);
            StoryStorage.TryDelete(path);
            if (result == StoryBackgroundSaveResult.Ok)
            {
                ApplyChapterBackground();
                RefreshMenuLabels();
                SetStatus("已应用自定义背景（当前章节）");
                Debug.Log("CI_STORY_BG save=Ok story=" + _activeStoryId + " chapter=" + _chapterId);
            }
            else
            {
                Debug.LogWarning("CI_STORY_BG save=" + result + " story=" + _activeStoryId
                    + " chapter=" + _chapterId);
                SetStatus("图片解码失败，已保留原背景");
            }
        }

        private void OnBackgroundPickCancelled()
        {
            _backgroundPickPending = false;
            SetStatus("已取消选图");
        }

        private void OnBackgroundPickError(string code)
        {
            _backgroundPickPending = false;
            SetStatus("选图失败：" + (code ?? "未知错误"));
        }

        private void RefreshMenuLabels()
        {
            if (_chapterLabel != null)
            {
                _chapterLabel.text = _activeChapter != null ? _activeChapter.Title : "-";
            }

            if (_storyLabel != null)
            {
                if (_library != null)
                {
                    var story = _library.FindStory(_activeStoryId);
                    if (story != null)
                    {
                        _storyLabel.text = story.IsBuiltin ? "内置剧情" : story.Title + "（用户）";
                    }
                }
            }

            var settings = SettingsStore.Current;
            if (_exportFormatLabel != null)
            {
                _exportFormatLabel.text = settings.storyExportFormat == "md" ? ".md 剧本" : ".json";
            }

            if (_fontLabel != null)
            {
                _fontLabel.text = settings.storyFont.size.ToString("F1");
            }

            if (_fontFamilyLabel != null)
            {
                _fontFamilyLabel.text = StoryFonts.LabelFor(settings.storyFont.family);
            }

            if (_lineLabel != null)
            {
                _lineLabel.text = settings.storyFont.line.ToString("F2");
            }

            if (_backgroundLabel != null)
            {
                _backgroundLabel.text = _customBackgroundActive
                    ? "自定义" : BackgroundName(settings.storyBackground);
            }

            if (_positionLabel != null)
            {
                _positionLabel.text = settings.storyPosition == 0 ? "左"
                    : settings.storyPosition == 2 ? "右" : "中";
            }

            if (_deleteButton != null)
            {
                _deleteButton.interactable = _activeStoryId != StoryLibraryConstants.BuiltinId;
            }
        }

        private static string BackgroundName(string id)
        {
            return id == "night" ? "夜色" : id == "day" ? "日光" : "默认";
        }

        private void SetStatus(string message)
        {
            if (_statusText != null)
            {
                _statusText.text = message ?? string.Empty;
            }

            if (_theaterMode && TheaterStatusChanged != null)
            {
                TheaterStatusChanged(message ?? string.Empty);
            }
        }

        private void ApplyStoryStyle()
        {
            var settings = SettingsStore.Current;
            var family = settings.storyFont.family;
            if (_dialogText != null)
            {
                _dialogText.fontSize = Mathf.RoundToInt(settings.storyFont.size * 2.2f);
                _dialogText.lineSpacing = Mathf.Clamp(settings.storyFont.line, 1f, 2.6f);
                ConfigureDialogTextFit();
                var content = !string.IsNullOrEmpty(_fullText) ? _fullText : _dialogText.text;
                StoryFonts.Apply(_dialogText, family, content, _systemFont);
            }

            if (_replyText != null)
            {
                _replyText.fontSize = Mathf.RoundToInt(settings.storyFont.size * 1.8f);
                StoryFonts.Apply(_replyText, family, _replyText.text, _systemFont);
            }

            if (_dialogText != null && _dialogText.transform.parent != null)
            {
                var speaker = _dialogText.transform.parent.Find("Speaker");
                if (speaker != null)
                {
                    var speakerText = speaker.GetComponent<Text>();
                    if (speakerText != null)
                    {
                        StoryFonts.Apply(speakerText, family, speakerText.text, _systemFont);
                    }
                }
            }

            ApplyHudFonts();
            ApplyChoicesFont();
        }

        private void ApplyFontTo(Text text, string content)
        {
            if (text == null)
            {
                return;
            }

            StoryFonts.Apply(text, SettingsStore.Current.storyFont.family,
                content ?? text.text, _systemFont);
        }

        private void ApplyHudFonts()
        {
            ApplyFontTo(_titleText, _titleText != null ? _titleText.text : string.Empty);
            ApplyFontTo(_stepText, _stepText != null ? _stepText.text : string.Empty);
            ApplyFontTo(_bondText, _bondText != null ? _bondText.text : string.Empty);
        }

        private void ApplyChoicesFont()
        {
            for (var i = 0; i < _choiceButtons.Count; i++)
            {
                var button = _choiceButtons[i];
                if (button == null)
                {
                    continue;
                }

                var text = button.GetComponentInChildren<Text>(true);
                if (text != null)
                {
                    ApplyFontTo(text, text.text);
                }
            }
        }

        private void ApplyChapterBackground()
        {
            var settings = SettingsStore.Current;
            var cam = _camera != null ? _camera : Camera.main;
            var custom = false;
            if (!string.IsNullOrEmpty(_activeStoryId) && !string.IsNullOrEmpty(_chapterId)
                && StoryBackgroundStore.HasCustom(_activeStoryId, _chapterId))
            {
                Texture2D texture;
                if (StoryBackgroundStore.TryLoadTexture(_activeStoryId, _chapterId, out texture)
                    && texture != null)
                {
                    ApplyCustomBackground(texture, cam);
                    custom = true;
                }
                else
                {
                    Debug.LogWarning("[StoryView] 自定义背景损坏，回退预设背景 story="
                        + _activeStoryId + " chapter=" + _chapterId);
                    SetStatus("背景图损坏，已回退默认背景");
                }
            }

            _customBackgroundActive = custom;
            if (!custom)
            {
                ReleaseBackgroundTexture();
                if (cam != null)
                {
                    cam.backgroundColor = BackgroundColor(settings.storyBackground);
                }
            }
        }

        private static Color BackgroundColor(string id)
        {
            return id == "night"
                ? new Color(0.03f, 0.04f, 0.08f, 1f)
                : id == "day"
                    ? Color.white
                    : new Color(0.09f, 0.10f, 0.14f, 1f);
        }

        private void ApplyCustomBackground(Texture2D texture, Camera cam)
        {
            if (_backgroundTexture != null && _backgroundTexture != texture)
            {
                DestroyObject(_backgroundTexture);
            }

            _backgroundTexture = texture;
            _customBackgroundActive = true;
            if (cam == null)
            {
                return;
            }

            EnsureBackgroundObject();
            if (_backgroundMaterial == null)
            {
                var shader = Resources.Load<Shader>("StoryBackground");
                if (shader == null)
                {
                    shader = Shader.Find("Unlit/Texture");
                }

                if (shader == null)
                {
                    shader = Shader.Find("Sprites/Default");
                }

                _backgroundMaterial = new Material(shader);
                _backgroundMaterial.name = "StoryBackgroundMaterial";
            }

            _backgroundMaterial.mainTexture = texture;
            _backgroundRenderer.sharedMaterial = _backgroundMaterial;

            var height = cam.orthographicSize * 2f;
            var width = height * Mathf.Max(0.01f, cam.aspect);
            var aspect = texture.width / (float)Mathf.Max(1, texture.height);
            float planeWidth;
            float planeHeight;
            if (aspect > width / Mathf.Max(0.01f, height))
            {
                planeHeight = height;
                planeWidth = height * aspect;
            }
            else
            {
                planeWidth = width;
                planeHeight = width / aspect;
            }

            var distance = cam.nearClipPlane + (cam.farClipPlane - cam.nearClipPlane) * 0.75f;
            _backgroundObject.transform.SetPositionAndRotation(
                cam.transform.position + cam.transform.forward * distance,
                cam.transform.rotation);
            _backgroundObject.transform.localScale = new Vector3(planeWidth, planeHeight, 1f);
            _backgroundObject.SetActive(true);
        }

        private void EnsureBackgroundObject()
        {
            if (_backgroundObject != null)
            {
                return;
            }

            _backgroundObject = new GameObject("StoryBackground", typeof(MeshFilter), typeof(MeshRenderer));
            if (_backgroundMesh == null)
            {
                _backgroundMesh = new Mesh { name = "StoryBackgroundQuad" };
                _backgroundMesh.vertices = new[]
                {
                    new Vector3(-0.5f, -0.5f, 0f),
                    new Vector3(0.5f, -0.5f, 0f),
                    new Vector3(0.5f, 0.5f, 0f),
                    new Vector3(-0.5f, 0.5f, 0f)
                };
                _backgroundMesh.uv = new[]
                {
                    new Vector2(0f, 0f), new Vector2(1f, 0f),
                    new Vector2(1f, 1f), new Vector2(0f, 1f)
                };
                _backgroundMesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
                _backgroundMesh.RecalculateBounds();
            }

            var filter = _backgroundObject.GetComponent<MeshFilter>();
            filter.sharedMesh = _backgroundMesh;
            _backgroundRenderer = _backgroundObject.GetComponent<MeshRenderer>();
            _backgroundRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _backgroundRenderer.receiveShadows = false;
            _backgroundRenderer.enabled = true;
        }

        private void ReleaseBackgroundTexture()
        {
            if (_backgroundTexture != null)
            {
                DestroyObject(_backgroundTexture);
                _backgroundTexture = null;
            }

            if (_backgroundMaterial != null)
            {
                _backgroundMaterial.mainTexture = null;
            }

            if (_backgroundObject != null)
            {
                _backgroundObject.SetActive(false);
            }
        }

        // ------------------------------------------------------------------ 场景图（阶段2）

        public string SceneBackgroundNameForTest { get { return _sceneCurrentName; } }
        public string SceneBackgroundPathForTest { get { return _sceneCurrentPath; } }
        public bool SceneBackgroundVisibleForTest
        {
            get
            {
                for (var i = 0; i < 2; i++)
                {
                    if (_sceneLayers[i] != null && _sceneLayers[i].activeSelf && _sceneAlpha[i] > 0.001f)
                        return true;
                }

                return false;
            }
        }

        public int SceneActiveLayerForTest { get { return _sceneActiveLayer; } }
        public float SceneLayerAlphaForTest(int index)
        {
            return index >= 0 && index < 2 ? _sceneAlpha[index] : 0f;
        }
        public bool SceneFadeRunningForTest { get { return _sceneFadeRunning; } }
        public int SceneApplyCountForTest { get { return _sceneApplyCount; } }
        public bool IsImageLibraryOpen { get { return _imageLibraryOpen; } }

        public void AdvanceSceneBackgroundForTest(float seconds)
        {
            UpdateSceneBackground(seconds);
        }

        /// <summary>§4.10：剧场景层复用同一双图层；空名回默认；只在变化时切。</summary>
        public void ApplyTheaterSceneBackground(string name)
        {
            _theaterSceneBg = (name ?? string.Empty).Trim();
            if (_theaterMode) ApplySceneBackground();
        }

        /// <summary>退出/切换/静态背景默认时清理 AI 场景层。</summary>
        public void ClearTheaterSceneBackground(bool immediate = false)
        {
            _theaterSceneBg = string.Empty;
            if (!_theaterMode) return;
            if (immediate) HideSceneBackgroundImmediate();
            else FadeOutSceneBackground();
        }

        public string TheaterSceneNameForTest { get { return _theaterSceneBg; } }

        public string[] PreloadSceneBackgroundsNowForTest()
        {
            if (_runner == null) return new string[0];
            var names = _runner.CollectReachableBackgroundNames();
            for (var i = 0; i < names.Count; i++)
            {
                Texture2D texture;
                string path;
                StoryImageLibrary.TryLoadSceneTexture(names[i], out texture, out path);
            }

            return names.ToArray();
        }

        private void ApplySceneBackground()
        {
            if (!_theaterMode && _runner == null)
            {
                return;
            }

            var name = _theaterMode ? (_theaterSceneBg ?? string.Empty).Trim()
                : (_runner.Bg ?? string.Empty).Trim();
            if (name.Length == 0)
            {
                FadeOutSceneBackground();
                return;
            }

            Texture2D texture;
            string path;
            if (!StoryImageLibrary.TryLoadSceneTexture(name, out texture, out path)
                || texture == null || string.IsNullOrEmpty(path))
            {
                Debug.LogWarning("CI_STORY_BG missing name=" + name);
                if (SceneBackgroundVisibleForTest || _sceneFadeRunning)
                {
                    FadeOutSceneBackground();
                }

                return;
            }

            if (!_sceneClearing && !string.IsNullOrEmpty(_sceneCurrentPath)
                && string.Equals(_sceneCurrentPath, path, StringComparison.OrdinalIgnoreCase))
            {
                if (_sceneActiveLayer >= 0 && _sceneActiveLayer < 2
                    && _sceneMaterials[_sceneActiveLayer] != null
                    && _sceneMaterials[_sceneActiveLayer].mainTexture != texture)
                {
                    _sceneMaterials[_sceneActiveLayer].mainTexture = texture;
                }
                _sceneCurrentName = name;
                return;
            }

            ApplySceneTexture(texture, name, path);
        }

        private void ApplySceneTexture(Texture2D texture, string name, string path)
        {
            var cam = _camera != null ? _camera : Camera.main;
            if (cam == null || texture == null) return;
            var nextIndex = _sceneActiveLayer == 0 ? 1 : 0;
            EnsureSceneLayer(nextIndex, cam, texture);
            var oldIndex = _sceneActiveLayer;
            for (var i = 0; i < 2; i++)
            {
                _sceneFromAlpha[i] = _sceneAlpha[i];
            }

            _sceneTargetAlpha[0] = 0f;
            _sceneTargetAlpha[1] = 0f;
            _sceneTargetAlpha[nextIndex] = 1f;
            _sceneActiveLayer = nextIndex;
            _sceneCurrentName = name;
            _sceneCurrentPath = path;
            _sceneClearing = false;
            _sceneFadeRunning = true;
            _sceneFadeElapsed = 0f;
            _sceneApplyCount++;
            ApplySceneFade(0f);
            Debug.Log("CI_STORY_BG apply name=" + name + " path=" + Path.GetFileName(path)
                + " layer=" + nextIndex);
            StartSceneBackgroundPreload();
        }

        private void FadeOutSceneBackground()
        {
            if (!SceneBackgroundVisibleForTest && !_sceneFadeRunning)
            {
                _sceneCurrentName = string.Empty;
                _sceneCurrentPath = string.Empty;
                return;
            }

            for (var i = 0; i < 2; i++)
            {
                _sceneFromAlpha[i] = _sceneAlpha[i];
                _sceneTargetAlpha[i] = 0f;
            }

            _sceneClearing = true;
            _sceneFadeRunning = true;
            _sceneFadeElapsed = 0f;
            _sceneCurrentName = string.Empty;
            _sceneCurrentPath = string.Empty;
            Debug.Log("CI_STORY_BG clear fade=1");
        }

        private void HideSceneBackgroundImmediate()
        {
            for (var i = 0; i < 2; i++)
            {
                _sceneAlpha[i] = 0f;
                _sceneTargetAlpha[i] = 0f;
                _sceneFromAlpha[i] = 0f;
                if (_sceneLayers[i] != null) _sceneLayers[i].SetActive(false);
            }

            _sceneActiveLayer = -1;
            _sceneFadeRunning = false;
            _sceneClearing = false;
            _sceneFadeElapsed = 0f;
            _sceneCurrentName = string.Empty;
            _sceneCurrentPath = string.Empty;
            _scenePreloadVersion++;
            StoryImageLibrary.ClearSceneCache();
        }

        private void UpdateSceneBackground(float deltaSeconds)
        {
            if (!_sceneFadeRunning) return;
            _sceneFadeElapsed += Mathf.Max(0f, deltaSeconds);
            var t = Mathf.Clamp01(_sceneFadeElapsed / SceneFadeDuration);
            ApplySceneFade(t);
            if (t >= 1f)
            {
                _sceneFadeRunning = false;
                if (_sceneClearing)
                {
                    for (var i = 0; i < 2; i++)
                    {
                        _sceneAlpha[i] = 0f;
                        if (_sceneLayers[i] != null) _sceneLayers[i].SetActive(false);
                    }

                    _sceneActiveLayer = -1;
                    _sceneClearing = false;
                }
                else
                {
                    for (var i = 0; i < 2; i++)
                    {
                        _sceneAlpha[i] = _sceneTargetAlpha[i];
                        if (_sceneLayers[i] != null)
                        {
                            if (_sceneAlpha[i] <= 0.001f) _sceneLayers[i].SetActive(false);
                            else SetSceneLayerAlpha(i, _sceneAlpha[i]);
                        }
                    }
                }
            }
        }

        private void ApplySceneFade(float t)
        {
            for (var i = 0; i < 2; i++)
            {
                _sceneAlpha[i] = Mathf.Lerp(_sceneFromAlpha[i], _sceneTargetAlpha[i], t);
                if (_sceneLayers[i] != null && _sceneLayers[i].activeSelf)
                {
                    SetSceneLayerAlpha(i, _sceneAlpha[i]);
                }
            }
        }

        private void SetSceneLayerAlpha(int index, float alpha)
        {
            var material = _sceneMaterials[index];
            if (material != null) material.SetFloat("_Alpha", Mathf.Clamp01(alpha));
        }

        private void EnsureSceneLayer(int index, Camera cam, Texture2D texture)
        {
            if (_sceneMesh == null)
            {
                _sceneMesh = new Mesh { name = "StorySceneQuad" };
                _sceneMesh.vertices = new[]
                {
                    new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f),
                    new Vector3(0.5f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f)
                };
                _sceneMesh.uv = new[]
                {
                    new Vector2(0f, 0f), new Vector2(1f, 0f),
                    new Vector2(1f, 1f), new Vector2(0f, 1f)
                };
                _sceneMesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
                _sceneMesh.RecalculateBounds();
            }

            if (_sceneLayers[index] == null)
            {
                var go = new GameObject("StorySceneImage_" + index, typeof(MeshFilter), typeof(MeshRenderer));
                go.GetComponent<MeshFilter>().sharedMesh = _sceneMesh;
                _sceneLayers[index] = go;
                _sceneRenderers[index] = go.GetComponent<MeshRenderer>();
                _sceneRenderers[index].shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _sceneRenderers[index].receiveShadows = false;
            }

            if (_sceneMaterials[index] == null)
            {
                var shader = Resources.Load<Shader>("StorySceneImage");
                if (shader == null) shader = Shader.Find("Unlit/Texture");
                if (shader == null) shader = Shader.Find("Sprites/Default");
                _sceneMaterials[index] = new Material(shader);
                _sceneMaterials[index].name = "StorySceneImageMaterial_" + index;
                _sceneRenderers[index].sharedMaterial = _sceneMaterials[index];
            }

            _sceneMaterials[index].mainTexture = texture;
            _sceneMaterials[index].SetFloat("_Alpha", 0f);
            _sceneAlpha[index] = 0f;
            _sceneFromAlpha[index] = 0f;

            var height = cam.orthographicSize * 2f;
            var width = height * Mathf.Max(0.01f, cam.aspect);
            var aspect = texture.width / (float)Mathf.Max(1, texture.height);
            float planeWidth;
            float planeHeight;
            if (aspect > width / Mathf.Max(0.01f, height))
            {
                planeHeight = height;
                planeWidth = height * aspect;
            }
            else
            {
                planeWidth = width;
                planeHeight = width / aspect;
            }

            var distance = cam.nearClipPlane + (cam.farClipPlane - cam.nearClipPlane) * 0.55f;
            _sceneLayers[index].transform.SetPositionAndRotation(
                cam.transform.position + cam.transform.forward * distance, cam.transform.rotation);
            _sceneLayers[index].transform.localScale = new Vector3(planeWidth, planeHeight, 1f);
            _sceneLayers[index].SetActive(true);
        }

        private void StartSceneBackgroundPreload()
        {
            if (_runner == null || _theaterMode) return;
            var names = _runner.CollectReachableBackgroundNames();
            if (names.Count == 0) return;
            _scenePreloadVersion++;
            StartCoroutine(PreloadSceneBackgroundsRoutine(names, _scenePreloadVersion));
        }

        private IEnumerator PreloadSceneBackgroundsRoutine(List<string> names, int version)
        {
            for (var i = 0; i < names.Count; i++)
            {
                if (version != _scenePreloadVersion || _theaterMode) yield break;
                yield return null;
                if (version != _scenePreloadVersion || _theaterMode) yield break;
                Texture2D texture;
                string path;
                StoryImageLibrary.TryLoadSceneTexture(names[i], out texture, out path);
            }
        }

        private void ReleaseSceneResources()
        {
            for (var i = 0; i < 2; i++)
            {
                if (_sceneMaterials[i] != null)
                {
                    DestroyObject(_sceneMaterials[i]);
                    _sceneMaterials[i] = null;
                }

                if (_sceneLayers[i] != null)
                {
                    DestroyObject(_sceneLayers[i]);
                    _sceneLayers[i] = null;
                }

                _sceneRenderers[i] = null;
                _sceneAlpha[i] = 0f;
            }

            if (_sceneMesh != null)
            {
                DestroyObject(_sceneMesh);
                _sceneMesh = null;
            }
        }

        private void OnDisable()
        {
            ReleaseSingleStoryGazeSuppression();
        }

        private bool _workbenchDestroyOrientationOverrideSet;
        private bool _workbenchDestroyOrientationOverride;

        public void SetWorkbenchDestroyOrientationForTest(bool landscape)
        {
            _workbenchDestroyOrientationOverrideSet = true;
            _workbenchDestroyOrientationOverride = landscape;
        }

        private void OnDestroy()
        {
            _storyGazeLeaving = true;
            ReleaseSingleStoryGazeSuppression();
            if (_workbenchOpen)
            {
                var targetLandscape = true;
                if (_workbenchDestroyOrientationOverrideSet)
                {
                    targetLandscape = _workbenchDestroyOrientationOverride;
                }
                else if (!StoryTransition.TryGetTargetLandscape(out targetLandscape))
                {
                    var orientation = FindObjectOfType<DeskPet.SceneOrientation>();
                    targetLandscape = orientation != null ? orientation.IsLandscape : true;
                }
                StoryFlow.ApplyOrientation(targetLandscape);
                _workbenchOpen = false;
            }

            if (!_theaterMode)
            {
                LeaveStoryExpressions();
            }
            PetModeGuard.Exit(PetModeGuardKind.Story);
            if (_hostSubscribed && _modelHost != null)
            {
                _modelHost.ModelChanged -= OnHostModelChanged;
                _hostSubscribed = false;
            }

            if (_runner != null)
            {
                _runner.NodeEntered -= OnNodeEntered;
                _runner.ChoiceApplied -= OnChoiceApplied;
                _runner.EndingReached -= OnEndingReached;
            }

            HideSceneBackgroundImmediate();
            ReleaseSceneResources();
            StoryImageLibrary.ClearSceneCache();
            StoryImageLibrary.ClearThumbnailCache();

            if (_backgroundTexture != null)
            {
                DestroyObject(_backgroundTexture);
                _backgroundTexture = null;
            }

            if (_backgroundMaterial != null)
            {
                DestroyObject(_backgroundMaterial);
                _backgroundMaterial = null;
            }

            if (_backgroundMesh != null)
            {
                DestroyObject(_backgroundMesh);
                _backgroundMesh = null;
            }

            if (_backgroundObject != null)
            {
                DestroyObject(_backgroundObject);
                _backgroundObject = null;
            }
        }

        // ------------------------------------------------------------------ 剧情导入 / 导出 / 删除

        private void OpenImportStory()
        {
            if (_importPickPending)
            {
                return;
            }

            _importPickPending = true;
            SetStatus("请选择剧情文件（.json / .md / .txt）…");
            StoryJsonPicker.PickImport(OnImportPicked, OnImportPickCancelled, OnImportPickError);
        }

        private void OnImportPickCancelled()
        {
            _importPickPending = false;
            SetStatus("已取消导入");
        }

        private void OnImportPickError(string code)
        {
            _importPickPending = false;
            ShowErrorCard("导入剧情失败", "选择文件失败：" + (code ?? "未知错误")
                + "\n现有剧情未修改。");
        }

        private void OnImportPicked(string path)
        {
            _importPickPending = false;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                ShowErrorCard("导入剧情失败", "读取所选文件失败。\n现有剧情未修改。");
                return;
            }

            string json;
            try
            {
                var info = new FileInfo(path);
                if (info.Length <= 0 || info.Length > StoryImportValidator.MaxJsonBytes)
                {
                    StoryStorage.TryDelete(path);
                    ShowErrorCard("导入剧情失败", "文件为空或过大（上限 2MB）。\n现有剧情未修改。");
                    return;
                }

                json = File.ReadAllText(path, Encoding.UTF8);
            }
            catch (Exception e)
            {
                StoryStorage.TryDelete(path);
                ShowErrorCard("导入剧情失败", "读取文件失败：" + e.Message + "\n现有剧情未修改。");
                return;
            }

            StoryStorage.TryDelete(path);
            ImportAuditedJson(json);
        }

        private void ImportAuditedJson(string json)
        {
            var audit = StoryUserStore.AuditImport(json);
            if (audit.Status == StoryImportAuditStatus.Invalid)
            {
                ShowErrorCard("导入剧情失败", (audit.Message ?? "内容校验失败")
                    + "\n现有剧情未修改。");
                return;
            }

            if (audit.Status == StoryImportAuditStatus.ConflictBuiltin)
            {
                ShowErrorCard("导入剧情失败", audit.Message + "\n现有剧情未修改。");
                return;
            }

            if (audit.Status == StoryImportAuditStatus.OverwriteUserStory)
            {
                ShowConfirmCard("覆盖用户故事",
                    "已存在 id 为「" + audit.Id + "」的用户故事。\n" + audit.Message
                    + "。\n覆盖后原故事将被替换。",
                    "覆盖", () => CommitImport(audit));
                return;
            }

            CommitImport(audit);
        }

        private void CommitImport(StoryImportAudit audit)
        {
            var result = StoryUserStore.CommitImport(audit);
            if (result == StoryImportResult.WriteFailed || result == StoryImportResult.Invalid
                || result == StoryImportResult.ConflictBuiltin)
            {
                ShowErrorCard("导入剧情失败", result == StoryImportResult.ConflictBuiltin
                    ? "不能覆盖内置剧情。\n现有剧情未修改。"
                    : "保存用户故事失败：" + result + "\n现有剧情未修改。");
                return;
            }

            ReloadLibrary();
            var chapterRef = _library != null ? _library.FirstChapterOfStory(audit.Id) : null;
            if (chapterRef == null && _library != null)
            {
                chapterRef = _library.FirstChapter;
            }

            if (chapterRef != null)
            {
                StartChapter(chapterRef, 0, null);
                RefreshMenuLabels();
            }

            var verb = result == StoryImportResult.Overwritten ? "已覆盖" : "已导入";
            SetStatus(verb + "《" + audit.Title + "》，已切到该故事第一章。");
            Debug.Log("CI_STORY_IMPORT result=" + result + " id=" + audit.Id
                + " chapters=" + (audit.Book != null ? audit.Book.Count : 0));
        }

        private void CycleExportFormat(int delta)
        {
            var settings = SettingsStore.Current;
            settings.storyExportFormat = settings.storyExportFormat == "md" ? "json" : "md";
            SettingsStore.Save();
            RefreshMenuLabels();
            SetStatus("导出格式：" + (settings.storyExportFormat == "md" ? ".md 剧本" : ".json"));
        }

        private void ExportCurrentChapter()
        {
            if (_exportPickPending || _activeChapter == null)
            {
                return;
            }

            var format = SettingsStore.Current.storyExportFormat == "md" ? "md" : "json";
            var content = format == "md"
                ? StoryDsl.ToDsl(_activeChapter)
                : StoryJson.SerializeChapter(_activeChapter);
            var title = string.IsNullOrEmpty(_activeChapter.Title) ? "未命名章节" : _activeChapter.Title;
            var fileName = "剧情-" + SafeFileTitle(title) + (format == "md" ? ".md" : ".json");
            _exportPickPending = true;
            StoryJsonPicker.Export(fileName, content,
                uri =>
                {
                    _exportPickPending = false;
                    SetStatus("已导出当前章节（" + (format == "md" ? ".md 剧本" : ".json") + "）");
                    Debug.Log("CI_STORY_EXPORT_CHAPTER done format=" + format
                        + " title=" + title + " bytes=" + content.Length);
                },
                () =>
                {
                    _exportPickPending = false;
                    SetStatus("已取消导出");
                },
                error =>
                {
                    _exportPickPending = false;
                    ShowErrorCard("导出当前章节失败", "导出失败：" + (error ?? "未知错误"));
                });
        }

        private void ExportTemplate()
        {
            if (_exportPickPending)
            {
                return;
            }

            var format = SettingsStore.Current.storyExportFormat == "md" ? "md" : "json";
            var content = format == "md" ? StoryTemplates.Markdown() : StoryTemplates.Json();
            var fileName = format == "md" ? StoryTemplates.MarkdownFileName : StoryTemplates.JsonFileName;
            _exportPickPending = true;
            StoryJsonPicker.Export(fileName, content,
                uri =>
                {
                    _exportPickPending = false;
                    SetStatus("已导出剧情模板（" + (format == "md" ? ".md 剧本" : ".json") + "）");
                    Debug.Log("CI_STORY_EXPORT_TEMPLATE done format=" + format + " bytes=" + content.Length);
                },
                () =>
                {
                    _exportPickPending = false;
                    SetStatus("已取消导出");
                },
                error =>
                {
                    _exportPickPending = false;
                    ShowErrorCard("导出模板失败", "导出失败：" + (error ?? "未知错误"));
                });
        }

        private void ExportAiPrompt()
        {
            if (_exportPickPending)
            {
                return;
            }

            var exp = StoryExpressions();
            var names = exp != null && exp.Names != null ? string.Join("、", exp.Names) : string.Empty;
            var presetNames = WorkbenchPresetNames();
            var prompt = StoryTemplates.AiPrompt(names, presetNames);
            _exportPickPending = true;
            StoryJsonPicker.Export("剧情AI提示词.txt", prompt,
                uri =>
                {
                    _exportPickPending = false;
                    SetStatus("已导出 AI 提示词");
                    Debug.Log("CI_STORY_EXPORT_PROMPT done bytes=" + prompt.Length);
                },
                () =>
                {
                    _exportPickPending = false;
                    SetStatus("已取消导出");
                },
                error =>
                {
                    _exportPickPending = false;
                    ShowErrorCard("导出 AI 提示词失败", "导出失败：" + (error ?? "未知错误"));
                });
        }

        private static string SafeFileTitle(string value)
        {
            var raw = value ?? string.Empty;
            var sb = new StringBuilder();
            for (var i = 0; i < raw.Length && sb.Length < 60; i++)
            {
                var c = raw[i];
                if (c == '\\' || c == '/' || c == ':' || c == '*' || c == '?' || c == '"'
                    || c == '<' || c == '>' || c == '|' || char.IsControl(c))
                {
                    continue;
                }
                sb.Append(c);
            }

            var result = sb.ToString().Trim();
            return result.Length > 0 ? result : "未命名章节";
        }

        private void ExportCurrentStory()
        {
            if (_exportPickPending || _library == null || _builtinBook == null)
            {
                return;
            }

            string storyId;
            string title;
            StoryBook book;
            if (_activeStoryId == StoryLibraryConstants.BuiltinId)
            {
                storyId = StoryLibraryConstants.BuiltinId;
                title = _library.Builtin.Title;
                book = _library.Builtin;
            }
            else
            {
                var user = StoryUserStore.Find(_activeStoryId);
                if (user == null || user.Book == null)
                {
                    ShowErrorCard("导出剧情失败", "找不到当前用户故事，未导出。");
                    return;
                }

                storyId = user.Id;
                title = user.Title;
                book = user.Book;
            }

            var json = StoryJson.Serialize(book, storyId, title);
            var fileName = "story-" + SafeExportName(storyId) + ".json";
            _exportPickPending = true;
            StoryJsonPicker.Export(fileName, json,
                uri =>
                {
                    _exportPickPending = false;
                    SetStatus("已导出剧情 JSON（不含本地背景与设置）");
                    Debug.Log("CI_STORY_EXPORT done id=" + storyId + " bytes=" + json.Length);
                },
                () =>
                {
                    _exportPickPending = false;
                    SetStatus("已取消导出");
                },
                error =>
                {
                    _exportPickPending = false;
                    ShowErrorCard("导出剧情失败", "导出失败：" + (error ?? "未知错误"));
                });
        }

        private static string SafeExportName(string value)
        {
            var raw = value ?? string.Empty;
            var sb = new StringBuilder();
            for (var i = 0; i < raw.Length && sb.Length < 32; i++)
            {
                var c = raw[i];
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')
                    || (c >= '0' && c <= '9') || c == '-' || c == '_')
                {
                    sb.Append(c);
                }
                else
                {
                    sb.Append('_');
                }
            }

            return sb.Length > 0 ? sb.ToString() : "story";
        }

        private void RequestDeleteCurrentStory()
        {
            if (string.IsNullOrEmpty(_activeStoryId)
                || _activeStoryId == StoryLibraryConstants.BuiltinId)
            {
                ShowErrorCard("无法删除内置剧情", "内置剧情为只读，不能删除。");
                return;
            }

            var user = StoryUserStore.Find(_activeStoryId);
            var title = user != null ? user.Title : _activeStoryId;
            ShowConfirmCard("删除用户故事",
                "确定删除《" + title + "》？\n该故事的自定义背景与进度会一并清理，内置剧情不受影响。",
                "删除", ConfirmDeleteCurrentStory);
        }

        private void ConfirmDeleteCurrentStory()
        {
            var id = _activeStoryId;
            if (!StoryUserStore.Delete(id))
            {
                ShowErrorCard("删除失败", "删除用户故事失败，现有数据未修改。");
                return;
            }

            ReloadLibrary();
            var chapterRef = _library != null ? _library.FirstChapter : null;
            if (chapterRef != null)
            {
                StartChapter(chapterRef, 0, null);
                RefreshMenuLabels();
            }

            SetStatus("已删除用户故事，已切回内置剧情");
            Debug.Log("CI_STORY_DELETE done id=" + id);
        }

        private void ReloadLibrary()
        {
            var users = StoryUserStore.LoadAll();
            _library = StoryLibrary.Build(_builtinBook, users);
            _builtinBook = _library.Builtin;
        }

        // ------------------------------------------------------------------ 错误卡 / 确认卡

        private void EnsureCard()
        {
            if (_cardRoot != null || _dialogText == null || _dialogText.canvas == null)
            {
                return;
            }

            var canvas = (RectTransform)_dialogText.canvas.transform;
            var font = _menuFont != null
                ? _menuFont
                : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            _cardRoot = new GameObject("StoryCard", typeof(RectTransform), typeof(Image));
            _cardRoot.transform.SetParent(canvas, false);
            var rootRect = (RectTransform)_cardRoot.transform;
            rootRect.anchorMin = Vector2.zero;
            rootRect.anchorMax = Vector2.one;
            rootRect.offsetMin = Vector2.zero;
            rootRect.offsetMax = Vector2.zero;
            var rootImage = _cardRoot.GetComponent<Image>();
            rootImage.color = new Color(0f, 0f, 0f, 0.55f);
            rootImage.raycastTarget = true;

            var card = new GameObject("Card", typeof(RectTransform), typeof(Image));
            card.transform.SetParent(_cardRoot.transform, false);
            var cardRect = (RectTransform)card.transform;
            cardRect.anchorMin = new Vector2(0.5f, 0.5f);
            cardRect.anchorMax = new Vector2(0.5f, 0.5f);
            cardRect.pivot = new Vector2(0.5f, 0.5f);
            cardRect.sizeDelta = new Vector2(860f, 380f);
            cardRect.anchoredPosition = Vector2.zero;
            var cardImage = card.GetComponent<Image>();
            cardImage.sprite = UiSprites.RoundedRect(36, 2);
            cardImage.type = Image.Type.Sliced;
            cardImage.color = new Color(0.07f, 0.09f, 0.13f, 0.99f);

            _cardTitle = CreateMenuLabel(cardRect, "CardTitle", string.Empty, 32, 36f, -28f,
                788f, 56f, TextAnchor.MiddleLeft, font);
            _cardTitle.color = new Color(0.93f, 0.96f, 1f, 1f);
            _cardBody = CreateMenuLabel(cardRect, "CardBody", string.Empty, 26, 36f, -96f,
                788f, 170f, TextAnchor.UpperLeft, font);
            _cardBody.color = new Color(0.82f, 0.88f, 0.98f, 1f);

            _cardCancel = CreateMenuButton(cardRect, "CardCancel", "取消", 26, 440f, -292f,
                170f, 60f, new Color(1f, 1f, 1f, 0.10f), font, CancelCard);
            _cardCancelLabel = _cardCancel.GetComponentInChildren<Text>(true);
            _cardConfirm = CreateMenuButton(cardRect, "CardConfirm", "知道了", 26, 630f, -292f,
                170f, 60f, new Color(0.20f, 0.45f, 0.78f, 0.90f), font, ConfirmCard);
            _cardConfirmLabel = _cardConfirm.GetComponentInChildren<Text>(true);
            _cardRoot.SetActive(false);
        }

        public void ShowErrorCard(string title, string message)
        {
            EnsureCard();
            if (_cardRoot == null)
            {
                return;
            }

            _cardTitle.text = title ?? string.Empty;
            _cardBody.text = message ?? string.Empty;
            _cardConfirmLabel.text = "知道了";
            _cardCancel.gameObject.SetActive(false);
            _cardConfirmAction = null;
            _cardRoot.SetActive(true);
            _cardRoot.transform.SetAsLastSibling();
        }

        public void ShowConfirmCard(string title, string message, string confirmLabel, Action onConfirm)
        {
            EnsureCard();
            if (_cardRoot == null)
            {
                return;
            }

            _cardTitle.text = title ?? string.Empty;
            _cardBody.text = message ?? string.Empty;
            _cardConfirmLabel.text = string.IsNullOrEmpty(confirmLabel) ? "确认" : confirmLabel;
            _cardCancelLabel.text = "取消";
            _cardCancel.gameObject.SetActive(true);
            _cardConfirmAction = onConfirm;
            _cardRoot.SetActive(true);
            _cardRoot.transform.SetAsLastSibling();
        }

        private void ConfirmCard()
        {
            var action = _cardConfirmAction;
            CloseCard();
            action?.Invoke();
        }

        private void CancelCard()
        {
            CloseCard();
        }

        private void CloseCard()
        {
            _cardConfirmAction = null;
            if (_cardRoot != null)
            {
                _cardRoot.SetActive(false);
            }
        }

        public void ConfirmCardForTest()
        {
            ConfirmCard();
        }

        public void CancelCardForTest()
        {
            CancelCard();
        }

        public void ImportPickedPathForTest(string path)
        {
            OnImportPicked(path);
        }

        public Button FindMenuButtonForTest(string name)
        {
            if (_menuRoot == null)
            {
                return null;
            }

            var found = FindDeep(_menuRoot.transform, name);
            return found != null ? found.GetComponent<Button>() : null;
        }

        public Text FindMenuTextForTest(string name)
        {
            if (_menuRoot == null)
            {
                return null;
            }

            var found = FindDeep(_menuRoot.transform, name);
            return found != null ? found.GetComponent<Text>() : null;
        }

        private static Transform FindDeep(Transform root, string name)
        {
            if (root == null)
            {
                return null;
            }

            if (root.name == name)
            {
                return root;
            }

            for (var i = 0; i < root.childCount; i++)
            {
                var found = FindDeep(root.GetChild(i), name);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }

        private bool HandleBack()
        {
            if (_theaterMode)
            {
                return _multiController != null && _multiController.HandleBack();
            }

            if (WorkbenchPageViewerOpenForTest)
            {
                CloseWorkbenchPageViewer();
                return true;
            }

            if (WorkbenchConfirmOpenForTest)
            {
                CloseWorkbenchConfirm();
                return true;
            }

            if (workbenchChaptersOpenSafe())
            {
                CloseWorkbenchChapters();
                return true;
            }

            if (WorkbenchTextPageOpenForTest)
            {
                RequestCloseWorkbenchTextPage();
                return true;
            }

            if (IsWorkbenchSheetOpen())
            {
                CloseWorkbenchSheet();
                return true;
            }

            if (IsImageLibraryOpen)
            {
                RequestCloseImageLibrary();
                return true;
            }

            if (IsWorkbenchOpen)
            {
                RequestCloseWorkbench();
                return true;
            }

            if (IsCardOpen)
            {
                CloseCard();
                return true;
            }

            if (IsReviewOpen)
            {
                CloseReview();
                return true;
            }

            if (IsMenuOpen)
            {
                CloseMenu();
                return true;
            }

            return false;
        }

        public bool HandleBackForTest()
        {
            return HandleBack();
        }

        private Text CreateLabel(RectTransform parent, string text, int size, Font font,
            Vector2 anchorMin, Vector2 anchorMax, Vector2 sizeDelta, Vector2 position)
        {
            var go = new GameObject("Label", typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.pivot = new Vector2(0f, 1f);
            rect.sizeDelta = sizeDelta;
            rect.anchoredPosition = position;

            var label = go.GetComponent<Text>();
            label.font = font != null ? font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            label.fontSize = size;
            label.color = new Color(0.85f, 0.90f, 1f, 1f);
            label.alignment = TextAnchor.MiddleLeft;
            label.text = text;
            label.raycastTarget = false;
            return label;
        }

        private Button CreateButton(RectTransform parent, string name, string text, int size,
            Vector2 anchorMin, Vector2 anchorMax, Vector2 sizeDelta, Vector2 position, Color color,
            Font font)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.sizeDelta = sizeDelta;
            rect.anchoredPosition = position;
            rect.pivot = new Vector2(anchorMin.x == 1f ? 1f : 0.5f, 1f);

            var image = go.GetComponent<Image>();
            image.sprite = UiSprites.RoundedRect(18, 2);
            image.type = Image.Type.Sliced;
            image.color = color;

            var button = go.GetComponent<Button>();
            button.targetGraphic = image;

            var label = CreateLabel(rect, text, size, font, Vector2.zero, Vector2.one,
                Vector2.zero, Vector2.zero);
            label.alignment = TextAnchor.MiddleCenter;
            if (_layout == null)
            {
                _layout = SettingsLayout.Load();
            }

            label.alignByGeometry = _layout.symbolAlignByGeometry;
            if (text == "✕" || text == "‹" || text == "›")
            {
                label.rectTransform.anchoredPosition = new Vector2(0f, _layout.symbolTextOffsetY);
            }

            return button;
        }

        // ------------------------------------------------------------------ 事件

        private void OnNodeEntered(StoryNode node)
        {
            _pendingNode = node;
            _pendingEnding = null;
        }

        private void OnChoiceApplied(StoryChoice choice, int score)
        {
            UpdateHud(_runner != null ? _runner.Chapter : null, score);

            // 剧情选项只加不减（SettingsStore 忽略负值）；会话内 Score 允许负值参与阈值/结局。
            SettingsStore.AddBond(choice.Bond);
            FlashStoryExpression(choice.Expr);

            var reply = NormalizeStoryText(choice.Say);
            if (!string.IsNullOrEmpty(reply) && _replyText != null)
            {
                _replyText.text = reply;
                _replyText.enabled = true;
                ApplyFontTo(_replyText, reply);
                var settings = SettingsStore.Current;
                var seconds = SpeechTiming.StorySecondsForText(reply, SpeechRate(),
                    settings != null && settings.talkFixedOn,
                    settings != null ? settings.talkFixedSec : SpeechTiming.TalkFixedDefaultSec);
                if (_replyTestOverrideSeconds > 0f)
                {
                    seconds = _replyTestOverrideSeconds;
                }

                _replyUntil = Time.unscaledTime + Mathf.Max(0.02f, seconds);
                _replyPending = true;
                _pendingScreen = true;

                if (_mouth != null)
                {
                    _mouth.Speak(reply, seconds);
                }

                Debug.Log("CI_STORY speech choice chars=" + SpeechTiming.VisibleCharCount(reply)
                    + " seconds=" + seconds.ToString("F2"));
            }
        }

        private void OnEndingReached(StoryEnding ending)
        {
            _pendingEnding = ending;
            _pendingNode = null;
            if (!_suppressEndingFlash)
            {
                FlashStoryExpression(ending != null ? ending.Expr : string.Empty);
            }
        }

        private void HideReply()
        {
            if (_replyText != null) _replyText.enabled = false;
        }

        private void ApplyPending()
        {
            _replyPending = false;
            _pendingScreen = false;
            _pendingNode = null;
            _pendingEnding = null;
            HideReply();
            if (_runner != null) ShowCurrentScreen();
        }

        private void ShowCurrentScreen()
        {
            if (_runner == null) return;
            HideReply();
            _replyPending = false;
            _pendingScreen = false;
            ClearChoices();
            _currentNode = _runner.Node;
            ApplyPersistentStoryExpression();
            ApplySceneBackground();
            if (_runner.IsFinished)
            {
                ShowEnding(_runner.Ending);
                return;
            }

            if (_runner.Node == null) return;
            ShowNode(_runner.Node);
        }

        private void ShowNode(StoryNode node)
        {
            ClearChoices();
            _currentNode = node;
            UpdateHud(_runner.Chapter, _runner.Score);
            if (_titleText != null && _activeChapter != null)
            {
                _titleText.text = _activeChapter.Title;
            }

            if (_stepText != null)
            {
                _stepText.text = "第 " + _runner.NodeIndex + " / " + _runner.NodeCount + " 段 · "
                    + (_runner.Page + 1) + "/" + _runner.PageCount;
            }

            ApplyHudFonts();
            var displayText = NormalizeStoryText(_runner.CurrentPageText);
            StartTyping(displayText);
            _pendingNode = null;
            _pendingEnding = null;
            SaveProgress();
            UpdateReadingControls();

            var nodeSeconds = 0f;
            if (_mouth != null)
            {
                nodeSeconds = _mouth.SpeakStory(displayText);
            }

            Debug.Log("CI_STORY speech node seconds=" + nodeSeconds.ToString("F2")
                + " node=" + node.Id + " page=" + (_runner.Page + 1) + "/" + _runner.PageCount);
        }

        private void ShowEnding(StoryEnding ending)
        {
            ClearChoices();
            _currentNode = null;

            if (_titleText != null)
            {
                _titleText.text = "结局：" + ending.Title;
            }

            if (_stepText != null)
            {
                _stepText.text = ending.Title;
            }

            UpdateHud(_runner.Chapter, _runner.Score);
            ApplyHudFonts();
            var displayText = NormalizeStoryText(ending.Text);
            StartTyping(displayText);
            _pendingEnding = null;

            var endingSeconds = 0f;
            if (_mouth != null)
            {
                endingSeconds = _mouth.SpeakStory(displayText);
            }

            Debug.Log("CI_STORY speech ending seconds=" + endingSeconds.ToString("F2")
                + " ending=" + ending.Id);

            CreateChoiceButton("再玩一次", () => RestartChapter());
            CreateChoiceButton("退出剧情", ExitStory);
            _choicesBuilt = true;
            UpdateReadingControls();
            SaveProgress();
        }

        private void UpdateHud(StoryChapter chapter, int score)
        {
            if (_bondText != null)
            {
                _bondText.text = "羁绊 " + (score >= 0 ? "+" : string.Empty) + score;
            }

            if (chapter != null && _titleText != null && _runner != null && !_runner.IsFinished)
            {
                _titleText.text = chapter.Title;
            }
        }

        /// <summary>剧情正文展示前去掉空白行与行首尾空白，避免 galgame 文本框里出现大段空行。</summary>
        public static string NormalizeStoryText(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            var normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
            var lines = normalized.Split('\n');
            var builder = new StringBuilder(normalized.Length);
            var wrote = false;
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i].Trim();
                if (line.Length == 0)
                {
                    continue;
                }

                if (wrote)
                {
                    builder.Append('\n');
                }

                builder.Append(line);
                wrote = true;
            }

            return builder.ToString();
        }

        private void SetDialogText(string text)
        {
            _typing = false;
            _fullText = text ?? string.Empty;
            if (_dialogText != null)
            {
                ApplyFontTo(_dialogText, _fullText);
                _dialogText.text = _fullText;
            }
        }

        // ------------------------------------------------------------------ 打字机

        private void StartTyping(string text)
        {
            _fullText = NormalizeStoryText(text);
            _shownChars = 0f;
            _typing = _fullText.Length > 0;
            _choicesBuilt = false;

            if (_dialogText != null)
            {
                ApplyFontTo(_dialogText, _fullText);
                _dialogText.text = string.Empty;
            }
        }

        private void CompleteTyping()
        {
            _typing = false;
            _shownChars = _fullText.Length;
            StopStorySpeech();
            if (_dialogText != null)
            {
                ApplyFontTo(_dialogText, _fullText);
                _dialogText.text = _fullText;
            }

            OnTypingComplete();
        }

        private void OnTypingComplete()
        {
            if (_choicesBuilt)
            {
                UpdateReadingControls();
                return;
            }

            if (_runner != null && !_runner.IsFinished && _currentNode != null
                && _runner.IsLastPage && _currentNode.Choices.Count > 0)
            {
                BuildChoices(_currentNode);
                return;
            }

            UpdateReadingControls();
        }

        private void BuildChoices(StoryNode node)
        {
            ClearChoices();

            for (var i = 0; i < node.Choices.Count; i++)
            {
                var index = i;
                var choice = node.Choices[i];
                CreateChoiceButton(choice.Label, () => ChooseOption(index));
            }

            _choicesBuilt = true;
            UpdateReadingControls();
        }

        private void CreateChoiceButton(string label, UnityEngine.Events.UnityAction onClick)
        {
            if (_choiceRoot == null)
            {
                return;
            }

            var go = new GameObject("Choice_" + _choiceButtons.Count, typeof(RectTransform), typeof(Image), typeof(Button), typeof(Outline));
            go.transform.SetParent(_choiceRoot, false);

            var rect = (RectTransform)go.transform;
            rect.sizeDelta = new Vector2(0f, 84f);

            var image = go.GetComponent<Image>();
            image.color = new Color(0.14f, 0.17f, 0.25f, 0.96f);

            var outline = go.GetComponent<Outline>();
            outline.effectColor = new Color(1f, 1f, 1f, 0.14f);
            outline.effectDistance = new Vector2(1.5f, -1.5f);

            var button = go.GetComponent<Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(onClick);

            var textGo = new GameObject("Text", typeof(RectTransform), typeof(Text));
            textGo.transform.SetParent(go.transform, false);
            var textRect = (RectTransform)textGo.transform;
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(14f, 6f);
            textRect.offsetMax = new Vector2(-14f, -6f);

            var text = textGo.GetComponent<Text>();
            text.font = _dialogText != null ? _dialogText.font : null;
            text.fontSize = 30;
            text.color = new Color(0.92f, 0.95f, 1f, 1f);
            text.alignment = TextAnchor.MiddleLeft;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = 16;
            text.resizeTextMaxSize = 30;
            text.text = label;
            text.raycastTarget = false;
            ApplyFontTo(text, label);

            _choiceButtons.Add(button);
        }

        private void ClearChoices()
        {
            for (var i = 0; i < _choiceButtons.Count; i++)
            {
                if (_choiceButtons[i] != null)
                {
                    Destroy(_choiceButtons[i].gameObject);
                }
            }

            _choiceButtons.Clear();
            _choicesBuilt = false;
        }

        // ------------------------------------------------------------------ 交互

        public void ChooseOption(int index)
        {
            if (_runner == null || _runner.IsFinished || _runner.Node == null)
            {
                return;
            }

            if (_typing)
            {
                CompleteTyping();
                return;
            }

            if (!_runner.IsLastPage || index < 0 || index >= _runner.Node.Choices.Count)
            {
                return;
            }

            ClearChoices();

            var applied = _runner.Choose(index);
            if (!applied)
            {
                return;
            }

            if (_replyPending || _pendingScreen)
            {
                _pendingScreen = true;
                SaveProgress();
                UpdateReadingControls();
                return;
            }

            ShowCurrentScreen();
        }

        /// <summary>点一下：先跳字，再往下（测试里也用它推进）。</summary>
        public void Advance()
        {
            if (_typing)
            {
                CompleteTyping();
                return;
            }

            if (_replyPending || _pendingScreen)
            {
                ApplyPending();
                return;
            }

            if (IsMenuOpen || IsCardOpen || IsReviewOpen)
            {
                return;
            }

            if (_runner == null || _runner.IsFinished || _runner.Node == null)
            {
                return;
            }

            if (!_runner.IsLastPage)
            {
                if (_runner.Advance()) ShowCurrentScreen();
                return;
            }

            if (_runner.Node.Choices.Count > 0)
            {
                if (!_choicesBuilt) BuildChoices(_runner.Node);
                return;
            }

            if (_runner.Advance()) ShowCurrentScreen();
        }

        public void GoBack()
        {
            if (_runner == null || _theaterMode) return;
            if (_menuRoot != null && _menuRoot.activeSelf) CloseMenu();
            CloseCard();
            CloseReview();
            var exp = StoryExpressions();
            if (exp != null) exp.CancelFlash();
            HideReply();
            _replyPending = false;
            _pendingScreen = false;
            _typing = false;
            StopStorySpeech();
            if (_runner.GoBack())
            {
                ShowCurrentScreen();
                Debug.Log("CI_STORY back node=" + (_runner.Node != null ? _runner.Node.Id : "?")
                    + " page=" + (_runner.Page + 1) + " score=" + _runner.Score);
            }
        }

        public void ExitStory()
        {
            if (_theaterMode)
            {
                if (_multiController != null) _multiController.ExitTheater("exit-button");
                else StoryFlow.ExitStory();
                return;
            }

            _storyGazeLeaving = true;
            ReleaseSingleStoryGazeSuppression();
            CloseReview();
            CloseCard();
            CloseMenu();
            CloseImageLibrary();
            HideSceneBackgroundImmediate();
            StopStorySpeech();
            SaveProgress();
            LeaveStoryExpressions();
            StoryFlow.ExitStory();
        }

        public void RestartChapter()
        {
            if (_runner == null || _runner.Chapter == null)
            {
                return;
            }

            CloseReview();
            CloseCard();
            CloseMenu();
            HideReply();
            _replyPending = false;
            _pendingScreen = false;
            _typing = false;
            StopStorySpeech();
            PrepareStoryExpressions();
            HideSceneBackgroundImmediate();
            ClearChoices();
            _runner.Restart();
            ShowCurrentScreen();
            Debug.Log("CI_STORY restart chapter=" + _activeChapter.Title);
        }

        // ------------------------------------------------------------------ 回顾 / 阅读导航

        // ------------------------------------------------------------------ 图片库（阶段2）

        public bool HasImageLibraryButtonForTest()
        {
            return FindMenuButtonForTest("ImageLibrary") != null;
        }

        public void OpenImageLibraryForTest() { OpenImageLibrary(); }
        public void RequestCloseImageLibraryForTest() { RequestCloseImageLibrary(); }
        public void CloseImageLibraryForTest() { CloseImageLibrary(); }
        public int ImageLibraryRowCountForTest { get { return _imageLibraryRows.Count; } }
        public string ImageLibraryStatusForTest
        {
            get { return _imageLibraryStatus != null ? _imageLibraryStatus.text : string.Empty; }
        }
        public StoryImageEntry ImageLibraryEntryForTest(int index)
        {
            if (index < 0 || index >= _imageLibraryRows.Count) return null;
            return StoryImageLibrary.Get(_imageLibraryRows[index].id);
        }
        public InputField ImageLibraryNameInputForTest(int index)
        {
            return index >= 0 && index < _imageLibraryRows.Count ? _imageLibraryRows[index].input : null;
        }
        public string ImageLibraryRowInfoForTest(int index)
        {
            return index >= 0 && index < _imageLibraryRows.Count && _imageLibraryRows[index].info != null
                ? _imageLibraryRows[index].info.text : string.Empty;
        }
        public bool ImageLibraryRowPlaceholderActiveForTest(int index)
        {
            return index >= 0 && index < _imageLibraryRows.Count
                && _imageLibraryRows[index].placeholder != null
                && _imageLibraryRows[index].placeholder.gameObject.activeSelf;
        }
        public bool ImageLibraryEmptyVisibleForTest
        {
            get { return _imageLibraryEmpty != null && _imageLibraryEmpty.gameObject.activeSelf; }
        }
        public bool ImageLibraryOverlayBlockingForTest
        {
            get
            {
                if (_imageLibraryRoot == null) return false;
                var image = _imageLibraryRoot.GetComponent<Image>();
                return image != null && image.raycastTarget && _imageLibraryRoot.activeSelf;
            }
        }
        public void SetImageLibraryNameInputTextForTest(int index, string text)
        {
            if (index < 0 || index >= _imageLibraryRows.Count) return;
            var input = _imageLibraryRows[index].input;
            if (input != null) input.text = text ?? string.Empty;
        }
        public void InvokeImageLibraryNameEndEditForTest(int index)
        {
            if (index < 0 || index >= _imageLibraryRows.Count) return;
            var input = _imageLibraryRows[index].input;
            if (input != null) input.onEndEdit.Invoke(input.text);
        }
        public void ClickImageLibraryImportForTest()
        {
            if (_imageLibraryImportButton != null) _imageLibraryImportButton.onClick.Invoke();
        }
        public void ClickImageLibrarySaveForTest(int index)
        {
            if (index < 0 || index >= _imageLibraryRows.Count) return;
            var row = _imageLibraryRows[index];
            if (row.input == null) return;
            EnqueueImageRename(row.id, row.input.text);
        }
        public void ClickImageLibraryDeleteForTest(int index)
        {
            if (index < 0 || index >= _imageLibraryRows.Count) return;
            RequestDeleteImage(_imageLibraryRows[index].id);
        }

        public void OpenImageLibraryForTheater()
        {
            _theaterImageLibraryRequested = true;
            OpenImageLibrary();
        }

        private void OpenImageLibrary()
        {
            if ((_theaterMode && !_theaterImageLibraryRequested) || _dialogText == null
                || _dialogText.canvas == null) return;
            CloseReview();
            CloseCard();
            CloseMenu();
            if (_imageLibraryRoot != null && _dialogText != null && _dialogText.canvas != null)
            {
                Canvas.ForceUpdateCanvases();
                var cr = ((RectTransform)_dialogText.canvas.transform).rect;
                var wantPortrait = _workbenchOpen || cr.height > cr.width;
                if (wantPortrait != _imageLibraryPortrait)
                {
                    DestroyObject(_imageLibraryRoot);
                    _imageLibraryRoot = null;
                    _imageLibraryRows.Clear();
                    _imageLibraryScroll = null;
                    _imageLibraryContent = null;
                    _imageLibraryEmpty = null;
                    _imageLibraryStatus = null;
                    _imageLibraryImportButton = null;
                }
            }
            EnsureImageLibraryOverlay();
            if (_imageLibraryRoot == null) return;
            _imageLibraryOpen = true;
            _imageLibraryRoot.SetActive(true);
            _imageLibraryRoot.transform.SetAsLastSibling();
            RefreshImageLibraryList();
            SetImageLibraryStatus("点导入添加场景图；改完名字自动保存");
        }

        private void RequestCloseImageLibrary()
        {
            if (_imageImportPending || _imageImportBusy)
            {
                SetImageLibraryStatus("正在导入图片，请稍候…");
                return;
            }

            if (!FlushImageRenames()) return;
            CloseImageLibrary();
        }

        private void CloseImageLibrary()
        {
            _imageLibraryOpen = false;
            CloseCard();
            if (_imageLibraryRoot != null) _imageLibraryRoot.SetActive(false);
            for (var i = 0; i < _imageLibraryRows.Count; i++)
            {
                if (_imageLibraryRows[i].root != null) DestroyObject(_imageLibraryRows[i].root);
            }

            _imageLibraryRows.Clear();
            StoryImageLibrary.ClearThumbnailCache();
            if (_theaterMode)
            {
                _theaterImageLibraryRequested = false;
                if (_multiController != null) _multiController.OnSceneImageLibraryClosed();
            }
            if (_workbenchOpen) OnImageLibraryClosedFromWorkbench();
        }

        private void EnsureImageLibraryOverlay()
        {
            if (_imageLibraryRoot != null || _dialogText == null || _dialogText.canvas == null) return;
            var canvas = (RectTransform)_dialogText.canvas.transform;
            var font = _menuFont != null ? _menuFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _imageLibraryRoot = new GameObject("StoryImageLibrary", typeof(RectTransform), typeof(Image));
            _imageLibraryRoot.transform.SetParent(canvas, false);
            var rootRect = (RectTransform)_imageLibraryRoot.transform;
            rootRect.anchorMin = Vector2.zero;
            rootRect.anchorMax = Vector2.one;
            rootRect.offsetMin = Vector2.zero;
            rootRect.offsetMax = Vector2.zero;
            var rootImage = _imageLibraryRoot.GetComponent<Image>();
            rootImage.color = new Color(0f, 0f, 0f, 0.80f);
            rootImage.raycastTarget = true;

            var panel = new GameObject("Panel", typeof(RectTransform), typeof(Image));
            panel.transform.SetParent(_imageLibraryRoot.transform, false);
            var panelRect = (RectTransform)panel.transform;
            panelRect.anchorMin = new Vector2(0.5f, 0.5f);
            panelRect.anchorMax = new Vector2(0.5f, 0.5f);
            panelRect.pivot = new Vector2(0.5f, 0.5f);
            panelRect.sizeDelta = new Vector2(1600f, 880f);
            panelRect.anchoredPosition = Vector2.zero;
            Canvas.ForceUpdateCanvases();
            var canvasRect = (RectTransform)canvas;
            _imageLibraryPortrait = _workbenchOpen || canvasRect.rect.height > canvasRect.rect.width;
            if (_imageLibraryPortrait)
            {
                var panelWidth = Mathf.Max(360f, canvasRect.rect.width - 48f);
                var panelHeight = Mathf.Max(420f, canvasRect.rect.height - 260f);
                panelRect.sizeDelta = new Vector2(panelWidth, panelHeight);
                _imageLibraryRowWidth = panelWidth - 48f - 8f;
                _imageLibraryRowHeight = 176f;
                _imageLibraryRowStep = 184f;
            }
            else
            {
                _imageLibraryRowWidth = 1500f;
                _imageLibraryRowHeight = 116f;
                _imageLibraryRowStep = 124f;
            }
            var panelImage = panel.GetComponent<Image>();
            panelImage.sprite = UiSprites.RoundedRect(36, 2);
            panelImage.type = Image.Type.Sliced;
            panelImage.color = new Color(0.06f, 0.08f, 0.12f, 0.99f);
            panelImage.raycastTarget = true;

            var title = CreateLabel(panelRect, "图片库", 36, font, new Vector2(0f, 1f),
                new Vector2(0f, 1f), new Vector2(300f, 60f), new Vector2(36f, -22f));
            title.name = "Title";
            title.color = new Color(0.93f, 0.96f, 1f, 1f);
            var hint = CreateLabel(panelRect, _imageLibraryPortrait ? "改完自动保存" : "改完名字自动保存", 22, font,
                new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(_imageLibraryPortrait ? 230f : 420f, 40f), new Vector2(360f, -32f));
            hint.name = "Hint";
            hint.color = new Color(0.65f, 0.73f, 0.86f, 1f);

            _imageLibraryImportButton = CreateButton(panelRect, "ImportButton", "导入", 26,
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(150f, 64f),
                new Vector2(-116f, -22f), new Color(0.20f, 0.45f, 0.78f, 0.95f), font);
            _imageLibraryImportButton.onClick.AddListener(OpenImageImport);
            var close = CreateButton(panelRect, "Close", "✕", 30, new Vector2(1f, 1f),
                new Vector2(1f, 1f), new Vector2(72f, 64f), new Vector2(-24f, -22f),
                new Color(1f, 1f, 1f, 0.10f), font);
            close.onClick.AddListener(RequestCloseImageLibrary);

            _imageLibraryStatus = CreateLabel(panelRect, string.Empty, 22, font,
                new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(_imageLibraryPortrait ? Mathf.Max(300f, _imageLibraryRowWidth) : 1528f, 46f),
                new Vector2(36f, -92f));
            _imageLibraryStatus.name = "LibStatus";
            _imageLibraryStatus.color = new Color(0.72f, 0.80f, 0.93f, 1f);
            _imageLibraryStatus.alignment = TextAnchor.UpperLeft;
            _imageLibraryStatus.horizontalOverflow = HorizontalWrapMode.Wrap;
            _imageLibraryStatus.verticalOverflow = VerticalWrapMode.Truncate;

            var scrollGo = new GameObject("Scroll", typeof(RectTransform), typeof(ScrollRect));
            scrollGo.transform.SetParent(panelRect, false);
            var scrollRect = (RectTransform)scrollGo.transform;
            scrollRect.anchorMin = Vector2.zero;
            scrollRect.anchorMax = Vector2.one;
            scrollRect.offsetMin = new Vector2(24f, 24f);
            scrollRect.offsetMax = new Vector2(-24f, -150f);
            _imageLibraryScroll = scrollGo.GetComponent<ScrollRect>();
            _imageLibraryScroll.horizontal = false;
            _imageLibraryScroll.vertical = true;
            _imageLibraryScroll.movementType = ScrollRect.MovementType.Clamped;
            _imageLibraryScroll.scrollSensitivity = 48f;

            var viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(Image), typeof(RectMask2D));
            viewportGo.transform.SetParent(scrollGo.transform, false);
            var viewportRect = (RectTransform)viewportGo.transform;
            viewportRect.anchorMin = Vector2.zero;
            viewportRect.anchorMax = Vector2.one;
            viewportRect.offsetMin = Vector2.zero;
            viewportRect.offsetMax = Vector2.zero;
            var viewportImage = viewportGo.GetComponent<Image>();
            viewportImage.color = new Color(0f, 0f, 0f, 0.001f);
            viewportImage.raycastTarget = true;

            var emptyWidth = _imageLibraryPortrait ? Mathf.Max(300f, _imageLibraryRowWidth - 40f) : 900f;
            _imageLibraryEmpty = CreateLabel(viewportRect, "图片库为空，点导入添加场景图", 28,
                font, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(emptyWidth, 80f),
                new Vector2(-emptyWidth * 0.5f, 40f));
            _imageLibraryEmpty.name = "LibEmpty";
            _imageLibraryEmpty.alignment = TextAnchor.MiddleCenter;
            _imageLibraryEmpty.color = new Color(0.66f, 0.74f, 0.88f, 1f);
            _imageLibraryEmpty.raycastTarget = false;

            var contentGo = new GameObject("Content", typeof(RectTransform));
            contentGo.transform.SetParent(viewportGo.transform, false);
            _imageLibraryContent = (RectTransform)contentGo.transform;
            _imageLibraryContent.anchorMin = new Vector2(0f, 1f);
            _imageLibraryContent.anchorMax = new Vector2(1f, 1f);
            _imageLibraryContent.pivot = new Vector2(0.5f, 1f);
            _imageLibraryContent.anchoredPosition = Vector2.zero;
            _imageLibraryContent.sizeDelta = new Vector2(0f, 0f);
            _imageLibraryScroll.viewport = viewportRect;
            _imageLibraryScroll.content = _imageLibraryContent;
            _imageLibraryRoot.SetActive(false);
        }

        private void RefreshImageLibraryList()
        {
            if (_imageLibraryRoot == null || !_imageLibraryRoot.activeSelf) return;
            for (var i = 0; i < _imageLibraryRows.Count; i++)
            {
                if (_imageLibraryRows[i].root != null) DestroyObject(_imageLibraryRows[i].root);
            }

            _imageLibraryRows.Clear();
            var entries = StoryImageLibrary.List();
            var font = _menuFont != null ? _menuFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            for (var i = 0; i < entries.Count; i++)
            {
                CreateImageLibraryRow(entries[i], i, font);
            }

            var height = entries.Count > 0 ? 8f + entries.Count * _imageLibraryRowStep : 0f;
            _imageLibraryContent.sizeDelta = new Vector2(0f, height);
            if (_imageLibraryEmpty != null)
            {
                _imageLibraryEmpty.gameObject.SetActive(entries.Count == 0);
            }

            Canvas.ForceUpdateCanvases();
            _imageLibraryScroll.verticalNormalizedPosition = 1f;
        }

        private void CreateImageLibraryRow(StoryImageEntry entry, int index, Font font)
        {
            var row = new ImageLibraryRow { id = entry.id, lastSavedName = entry.name };
            var rowGo = new GameObject("ImageRow_" + index, typeof(RectTransform), typeof(Image));
            rowGo.transform.SetParent(_imageLibraryContent, false);
            var rowRect = (RectTransform)rowGo.transform;
            rowRect.anchorMin = new Vector2(0f, 1f);
            rowRect.anchorMax = new Vector2(1f, 1f);
            rowRect.pivot = new Vector2(0.5f, 1f);
            rowRect.sizeDelta = new Vector2(-8f, _imageLibraryRowHeight);
            rowRect.anchoredPosition = new Vector2(0f, -8f - index * _imageLibraryRowStep);
            var rowImage = rowGo.GetComponent<Image>();
            rowImage.color = new Color(1f, 1f, 1f, 0.055f);
            rowImage.raycastTarget = true;
            row.root = rowGo;

            var thumbBg = new GameObject("ThumbBg", typeof(RectTransform), typeof(Image));
            thumbBg.transform.SetParent(rowRect, false);
            var thumbRect = (RectTransform)thumbBg.transform;
            thumbRect.anchorMin = new Vector2(0f, 1f);
            thumbRect.anchorMax = new Vector2(0f, 1f);
            thumbRect.pivot = new Vector2(0f, 1f);
            thumbRect.anchoredPosition = new Vector2(12f, -10f);
            thumbRect.sizeDelta = new Vector2(96f, 96f);
            thumbBg.GetComponent<Image>().color = new Color(0.02f, 0.03f, 0.05f, 0.9f);
            thumbBg.GetComponent<Image>().raycastTarget = false;
            var thumbGo = new GameObject("Thumb", typeof(RectTransform), typeof(RawImage));
            thumbGo.transform.SetParent(thumbRect, false);
            var thumbRawRect = (RectTransform)thumbGo.transform;
            thumbRawRect.anchorMin = Vector2.zero;
            thumbRawRect.anchorMax = Vector2.one;
            thumbRawRect.offsetMin = Vector2.zero;
            thumbRawRect.offsetMax = Vector2.zero;
            row.thumb = thumbGo.GetComponent<RawImage>();
            row.thumb.raycastTarget = false;
            Texture2D thumbTex;
            if (StoryImageLibrary.TryLoadThumbnail(entry.id, out thumbTex) && thumbTex != null)
            {
                row.thumb.texture = thumbTex;
                row.thumb.color = Color.white;
            }
            else
            {
                row.thumb.color = new Color(0f, 0f, 0f, 0f);
            }

            var ph = CreateLabel(thumbRect, "缺图", 20, font, Vector2.zero, Vector2.one,
                Vector2.zero, Vector2.zero);
            ph.name = "Placeholder";
            ph.alignment = TextAnchor.MiddleCenter;
            ph.color = new Color(0.75f, 0.80f, 0.90f, 0.9f);
            row.placeholder = ph;
            row.placeholder.gameObject.SetActive(row.thumb.texture == null);

            var inputGo = new GameObject("NameInput", typeof(RectTransform), typeof(Image), typeof(InputField));
            inputGo.transform.SetParent(rowRect, false);
            var inputRect = (RectTransform)inputGo.transform;
            inputRect.anchorMin = new Vector2(0f, 1f);
            inputRect.anchorMax = new Vector2(0f, 1f);
            inputRect.pivot = new Vector2(0f, 1f);
            inputRect.anchoredPosition = new Vector2(124f, -16f);
            var inputWidth = _imageLibraryPortrait
                ? Mathf.Max(180f, _imageLibraryRowWidth - 124f - 236f) : 460f;
            inputRect.sizeDelta = new Vector2(inputWidth, 64f);
            var inputBg = inputGo.GetComponent<Image>();
            inputBg.color = new Color(0.03f, 0.04f, 0.07f, 0.95f);
            var textGo = new GameObject("Text", typeof(RectTransform), typeof(Text));
            textGo.transform.SetParent(inputRect, false);
            var textRect = (RectTransform)textGo.transform;
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(10f, 4f);
            textRect.offsetMax = new Vector2(-10f, -4f);
            var textComp = textGo.GetComponent<Text>();
            textComp.font = font;
            textComp.fontSize = 26;
            textComp.color = new Color(0.93f, 0.96f, 1f, 1f);
            textComp.alignment = TextAnchor.MiddleLeft;
            textComp.supportRichText = false;
            textComp.raycastTarget = false;
            textComp.horizontalOverflow = HorizontalWrapMode.Overflow;
            var phGo = new GameObject("Placeholder", typeof(RectTransform), typeof(Text));
            phGo.transform.SetParent(inputRect, false);
            var phRect = (RectTransform)phGo.transform;
            phRect.anchorMin = Vector2.zero;
            phRect.anchorMax = Vector2.one;
            phRect.offsetMin = new Vector2(10f, 4f);
            phRect.offsetMax = new Vector2(-10f, -4f);
            var phText = phGo.GetComponent<Text>();
            phText.font = font;
            phText.fontSize = 24;
            phText.color = new Color(0.55f, 0.62f, 0.75f, 0.8f);
            phText.text = "图片名";
            phText.alignment = TextAnchor.MiddleLeft;
            phText.raycastTarget = false;
            var input = inputGo.GetComponent<InputField>();
            input.targetGraphic = inputBg;
            input.textComponent = textComp;
            input.placeholder = phText;
            input.text = entry.name;
            input.characterLimit = StoryImageLibrary.MaxNameLength;
            input.lineType = InputField.LineType.SingleLine;
            input.contentType = InputField.ContentType.Standard;
            input.shouldHideMobileInput = false;
            row.input = input;
            var capturedId = entry.id;
            input.onEndEdit.AddListener(value => OnImageNameEndEdit(capturedId, value));

            var saveX = _imageLibraryPortrait ? _imageLibraryRowWidth - 224f : 600f;
            var deleteX = _imageLibraryPortrait ? _imageLibraryRowWidth - 112f : 712f;
            var save = CreateMenuButton(rowRect, "SaveName", "保存", 24, saveX, -16f, 100f, 64f,
                new Color(0.20f, 0.45f, 0.78f, 0.92f), font,
                () => EnqueueImageRename(capturedId, row.input != null ? row.input.text : string.Empty));
            var del = CreateMenuButton(rowRect, "DeleteImage", "删除", 24, deleteX, -16f, 100f, 64f,
                new Color(0.55f, 0.20f, 0.20f, 0.88f), font, () => RequestDeleteImage(capturedId));

            row.info = _imageLibraryPortrait
                ? CreateLabel(rowRect, string.Empty, 21, font, new Vector2(0f, 1f),
                    new Vector2(0f, 1f), new Vector2(Mathf.Max(200f, _imageLibraryRowWidth - 140f), 66f),
                    new Vector2(124f, -94f))
                : CreateLabel(rowRect, string.Empty, 22, font, new Vector2(0f, 1f),
                    new Vector2(0f, 1f), new Vector2(620f, 70f), new Vector2(826f, -22f));
            row.info.name = "Info";
            row.info.color = new Color(0.78f, 0.84f, 0.95f, 1f);
            row.info.alignment = TextAnchor.MiddleLeft;
            row.info.horizontalOverflow = HorizontalWrapMode.Wrap;
            row.info.verticalOverflow = VerticalWrapMode.Truncate;
            _imageLibraryRows.Add(row);
            UpdateImageRowInfo(row, entry);
        }

        private void UpdateImageRowInfo(ImageLibraryRow row, StoryImageEntry entry)
        {
            if (row == null || row.info == null || entry == null) return;
            row.info.text = entry.w + "×" + entry.h + " · " + FormatImageSize(entry.size)
                + " · 被引用 " + StoryImageLibrary.UsageCount(entry.name) + " 处（章节/剧场）";
        }

        private static string FormatImageSize(long bytes)
        {
            if (bytes >= 1024 * 1024)
            {
                return (bytes / (1024f * 1024f)).ToString("0.00") + " MB";
            }

            return Mathf.Max(1f, bytes / 1024f).ToString("0") + " KB";
        }

        private static bool IsImeComposing()
        {
            return !string.IsNullOrEmpty(Input.compositionString);
        }

        private void OnImageNameEndEdit(string id, string value)
        {
            if (IsImeComposing()) return;
            var row = FindImageLibraryRow(id);
            if (row == null || row.input == null) return;
            if (string.Equals(value ?? string.Empty, row.lastSavedName, StringComparison.Ordinal)) return;
            EnqueueImageRename(id, value);
        }

        private ImageLibraryRow FindImageLibraryRow(string id)
        {
            for (var i = 0; i < _imageLibraryRows.Count; i++)
            {
                if (_imageLibraryRows[i].id == id) return _imageLibraryRows[i];
            }

            return null;
        }

        private bool EnqueueImageRename(string id, string name)
        {
            _imageRenameQueue.Enqueue(new ImageRenameRequest { id = id, name = name ?? string.Empty });
            return DrainImageRenameQueue();
        }

        private bool DrainImageRenameQueue()
        {
            if (_imageRenameDraining) return true;
            _imageRenameDraining = true;
            var allOk = true;
            try
            {
                while (_imageRenameQueue.Count > 0)
                {
                    var req = _imageRenameQueue.Dequeue();
                    if (!ApplyImageRename(req.id, req.name)) allOk = false;
                }
            }
            finally
            {
                _imageRenameDraining = false;
            }

            return allOk;
        }

        private bool ApplyImageRename(string id, string rawName)
        {
            var row = FindImageLibraryRow(id);
            var current = StoryImageLibrary.Get(id);
            if (current == null)
            {
                SetImageLibraryStatus("改名失败：图片不存在");
                return false;
            }

            if (string.Equals((rawName ?? string.Empty).Trim(), current.name, StringComparison.Ordinal))
            {
                if (row != null) row.lastSavedName = current.name;
                return true;
            }

            string error;
            string oldName;
            if (!StoryImageLibrary.Rename(id, rawName, out error, out oldName))
            {
                SetImageLibraryStatus("改名失败：" + (error ?? "未知错误"));
                Debug.LogWarning("[StoryView] image rename failed id=" + id + " error=" + error);
                return false;
            }

            var renamed = StoryImageLibrary.Get(id);
            if (renamed == null)
            {
                SetImageLibraryStatus("改名失败：图片不存在");
                return false;
            }

            if (row != null)
            {
                row.lastSavedName = renamed.name;
                if (row.input != null && !string.Equals(row.input.text, renamed.name, StringComparison.Ordinal))
                {
                    row.input.text = renamed.name;
                }

                UpdateImageRowInfo(row, renamed);
            }

            if (!string.IsNullOrEmpty(oldName))
            {
                OnImageRenamedInStory(oldName, renamed.name);
            }

            SetImageLibraryStatus("已保存名称：" + renamed.name);
            return true;
        }

        private void OnImageRenamedInStory(string oldName, string newName)
        {
            if (string.IsNullOrEmpty(oldName) || string.IsNullOrEmpty(newName)
                || string.Equals(oldName, newName, StringComparison.Ordinal))
            {
                return;
            }

            if (_runner != null) _runner.RenameBackgroundReference(oldName, newName);
            if (_library != null)
            {
                for (var i = 0; i < _library.Stories.Count; i++)
                {
                    var story = _library.Stories[i];
                    if (story == null || story.IsBuiltin || story.Book == null) continue;
                    RenameBookBackground(story.Book, oldName, newName);
                }
            }

            if (_activeChapter != null && _activeStoryId != StoryLibraryConstants.BuiltinId)
            {
                RenameChapterBackground(_activeChapter, oldName, newName);
            }

            if (string.Equals(_sceneCurrentName, oldName, StringComparison.Ordinal))
            {
                _sceneCurrentName = newName;
                _sceneCurrentPath = StoryImageLibrary.ResolveFilePath(newName);
            }

            if (_runner != null && string.Equals((_runner.Bg ?? string.Empty).Trim(), newName, StringComparison.Ordinal))
            {
                ApplySceneBackground();
            }

            if (_theaterMode && _multiController != null)
            {
                _multiController.OnSceneImageRenamed(oldName, newName);
            }
        }

        private static void RenameBookBackground(StoryBook book, string oldName, string newName)
        {
            if (book == null) return;
            for (var i = 0; i < book.ChapterOrder.Count; i++)
            {
                var chapter = book.GetChapter(book.ChapterOrder[i]);
                RenameChapterBackground(chapter, oldName, newName);
            }
        }

        private static void RenameChapterBackground(StoryChapter chapter, string oldName, string newName)
        {
            if (chapter == null) return;
            for (var i = 0; i < chapter.NodeOrder.Count; i++)
            {
                var node = chapter.GetNode(chapter.NodeOrder[i]);
                if (node != null && node.HasBg
                    && string.Equals(node.Bg ?? string.Empty, oldName, StringComparison.Ordinal))
                {
                    node.Bg = newName;
                }
            }
        }

        private void SetImageLibraryStatus(string message)
        {
            if (_imageLibraryStatus != null) _imageLibraryStatus.text = message ?? string.Empty;
        }

        private void OpenImageImport()
        {
            if (_imageImportPending || _imageImportBusy) return;
            if (!FlushImageRenames()) return;
            _imageImportPending = true;
            _imageImportStartedAt = Time.unscaledTime;
            SetImageLibraryStatus("请选择一张或多张图片（可多选）…");
            StoryImagePicker.PickImages(OnImagesPicked, OnImagesCancelled, OnImagesError);
        }

        private bool FlushImageRenames()
        {
            for (var i = 0; i < _imageLibraryRows.Count; i++)
            {
                var row = _imageLibraryRows[i];
                if (row.input == null) continue;
                if (string.Equals(row.input.text ?? string.Empty, row.lastSavedName, StringComparison.Ordinal))
                    continue;
                _imageRenameQueue.Enqueue(new ImageRenameRequest
                {
                    id = row.id, name = row.input.text ?? string.Empty
                });
            }

            return DrainImageRenameQueue();
        }

        private void UpdateImageImportTimeout()
        {
            if (!_imageImportPending) return;
            if (Time.unscaledTime - _imageImportStartedAt < ImageImportTimeoutSeconds) return;
            TimeoutImageImport();
        }

        private void TimeoutImageImport()
        {
            if (!_imageImportPending) return;
            _imageImportPending = false;
            SetImageLibraryStatus("选择图片超时，请重试");
            Debug.LogWarning("[StoryView] image import timeout");
        }

        public bool ImageImportPendingForTest { get { return _imageImportPending; } }

        public void ExpireImageImportForTest()
        {
            _imageImportStartedAt = Time.unscaledTime - ImageImportTimeoutSeconds - 1f;
            UpdateImageImportTimeout();
        }

        private void OnImagesPicked(List<string> paths)
        {
            _imageImportPending = false;
            if (paths == null || paths.Count == 0)
            {
                SetImageLibraryStatus("未选择图片");
                return;
            }

            if (Application.isPlaying)
            {
                StartCoroutine(ImportImagesRoutine(new List<string>(paths)));
                return;
            }
            RunImageImport(new List<string>(paths));
        }

        private IEnumerator ImportImagesRoutine(List<string> paths)
        {
            _imageImportBusy = true;
            var outcome = new StoryImageImportOutcome();
            try
            {
                for (var i = 0; i < paths.Count; i++)
                {
                    SetImageLibraryStatus("正在导入 " + (i + 1) + "/" + paths.Count + "…");
                    var one = StoryImageLibrary.Import(new[] { paths[i] });
                    MergeImageImportOutcome(outcome, one);
                    if (i + 1 < paths.Count) yield return null;
                }
            }
            finally
            {
                _imageImportBusy = false;
            }
            FinishImageImport(paths, outcome);
        }

        private void RunImageImport(List<string> paths)
        {
            _imageImportBusy = true;
            var outcome = new StoryImageImportOutcome();
            try
            {
                for (var i = 0; i < paths.Count; i++)
                {
                    SetImageLibraryStatus("正在导入 " + (i + 1) + "/" + paths.Count + "…");
                    MergeImageImportOutcome(outcome, StoryImageLibrary.Import(new[] { paths[i] }));
                }
            }
            finally
            {
                _imageImportBusy = false;
            }
            FinishImageImport(paths, outcome);
        }

        private static void MergeImageImportOutcome(StoryImageImportOutcome target, StoryImageImportOutcome one)
        {
            if (target == null || one == null) return;
            if (one.imported != null) target.imported.AddRange(one.imported);
            if (one.errors != null) target.errors.AddRange(one.errors);
            target.rejected += one.rejected;
        }

        private void FinishImageImport(List<string> paths, StoryImageImportOutcome outcome)
        {
            DeleteTempPickPaths(paths);
            var msg = "已导入 " + outcome.imported.Count + " 张";
            if (outcome.errors != null && outcome.errors.Count > 0)
            {
                msg += "；" + outcome.errors[0];
                if (outcome.errors.Count > 1) msg += "（另有 " + (outcome.errors.Count - 1) + " 个失败）";
            }

            if (outcome.imported.Count == 0 && outcome.errors != null && outcome.errors.Count > 0)
            {
                msg = "导入失败：" + outcome.errors[0];
            }

            SetImageLibraryStatus(msg);
            Debug.Log("CI_STORY_IMG import ok=" + outcome.imported.Count + " rejected=" + outcome.rejected);
            RefreshImageLibraryList();
            if (_runner != null && !string.IsNullOrEmpty(_runner.Bg)) ApplySceneBackground();
        }

        public bool ImageImportBusyForTest { get { return _imageImportBusy; } }

        private static void DeleteTempPickPaths(List<string> paths)
        {
            if (paths == null) return;
            for (var i = 0; i < paths.Count; i++)
            {
                var path = paths[i];
                if (string.IsNullOrEmpty(path)) continue;
                try
                {
                    if (File.Exists(path)) File.Delete(path);
                    var dir = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)
                        && (Path.GetFileName(dir).StartsWith("pick_", StringComparison.Ordinal)
                            || Path.GetFileName(dir).StartsWith("session_", StringComparison.Ordinal))
                        && Directory.GetFileSystemEntries(dir).Length == 0)
                    {
                        Directory.Delete(dir);
                    }
                }
                catch (Exception)
                {
                    // 临时文件删除失败不阻断导入结果
                }
            }
        }

        private void OnImagesCancelled()
        {
            _imageImportPending = false;
            SetImageLibraryStatus("已取消导入");
        }

        private void OnImagesError(string code)
        {
            _imageImportPending = false;
            string msg;
            if (code != null && code.StartsWith("TOO_LARGE", StringComparison.Ordinal))
                msg = "导入失败：有图片超过 30MB 上限";
            else if (code == "EMPTY")
                msg = "导入失败：未读取到图片";
            else
                msg = "导入失败：" + (code ?? "未知错误");
            SetImageLibraryStatus(msg);
            Debug.LogWarning("[StoryView] image import failed: " + code);
        }

        private void RequestDeleteImage(string id)
        {
            if (!FlushImageRenames()) return;
            var entry = StoryImageLibrary.Get(id);
            if (entry == null)
            {
                RefreshImageLibraryList();
                SetImageLibraryStatus("图片不存在");
                return;
            }

            var refs = StoryImageLibrary.UsageCount(entry.name);
            if (refs > 0)
            {
                ShowConfirmCard("删除被引用图片",
                    "图片「" + entry.name + "」被引用 " + refs + " 处（章节/剧场）。\n删除后这些引用将回退默认背景。",
                    "删除", () => DeleteImageNow(id));
                return;
            }

            DeleteImageNow(id);
        }

        private void DeleteImageNow(string id)
        {
            var entry = StoryImageLibrary.Get(id);
            if (entry == null)
            {
                RefreshImageLibraryList();
                return;
            }

            var name = entry.name;
            var wasCurrent = _runner != null
                && string.Equals((_runner.Bg ?? string.Empty).Trim(), name, StringComparison.Ordinal);
            if (!StoryImageLibrary.Delete(id))
            {
                SetImageLibraryStatus("删除失败：无法写入索引");
                return;
            }

            CloseCard();
            RefreshImageLibraryList();
            if (wasCurrent) HideSceneBackgroundImmediate();
            if (_theaterMode && _multiController != null) _multiController.OnSceneImageDeleted(name);
            SetImageLibraryStatus("已删除图片：" + name);
            Debug.Log("CI_STORY_IMG delete name=" + name);
        }

        private void EnsureReadingUi()
        {
            if (_dialogText == null || _dialogText.canvas == null) return;
            var canvas = (RectTransform)_dialogText.canvas.transform;
            var font = _menuFont != null ? _menuFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            const float readingButtonWidth = 160f;
            const float readingButtonGap = 20f;
            const float readingButtonRightMargin = 40f;
            var continueX = -readingButtonRightMargin;
            var backX = continueX - readingButtonWidth - readingButtonGap;
            var reviewX = backX - readingButtonWidth - readingButtonGap;
            if (_reviewButton == null)
            {
                _reviewButton = CreateButton(canvas, "ReviewButton", "回顾", 26,
                    new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(readingButtonWidth, 56f),
                    new Vector2(reviewX, 452f), new Color(1f, 1f, 1f, 0.14f), font);
                _reviewButton.onClick.AddListener(OpenReview);
            }
            if (_backButton == null)
            {
                _backButton = CreateButton(canvas, "BackButton", "回退", 26,
                    new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(readingButtonWidth, 56f),
                    new Vector2(backX, 452f), new Color(1f, 1f, 1f, 0.14f), font);
                _backButton.onClick.AddListener(GoBack);
            }
            if (_continueButton == null)
            {
                _continueButton = CreateButton(canvas, "ContinueButton", "继续 ▸", 26,
                    new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(readingButtonWidth, 56f),
                    new Vector2(continueX, 452f), new Color(0.20f, 0.45f, 0.78f, 0.92f), font);
                _continueButton.onClick.AddListener(Advance);
            }
        }

        private Button FindReadingButton(string name)
        {
            if (name == "ReviewButton") return _reviewButton;
            if (name == "BackButton") return _backButton;
            if (name == "ContinueButton") return _continueButton;
            return null;
        }

        private void UpdateReadingControls()
        {
            EnsureReadingUi();
            if (_reviewButton != null)
            {
                _reviewButton.gameObject.SetActive(true);
                _reviewButton.interactable = _runner != null && _runner.LogCount > 0;
            }
            if (_backButton != null)
            {
                _backButton.gameObject.SetActive(true);
                _backButton.interactable = _runner != null && _runner.CanGoBack && !_theaterMode;
            }
            if (_continueButton != null)
            {
                var show = _runner != null && !_runner.IsFinished && _runner.Node != null
                    && (!_runner.IsLastPage
                        || (_runner.Node != null && _runner.Node.Choices.Count == 0));
                _continueButton.gameObject.SetActive(show);
                _continueButton.interactable = show;
            }
        }

        private void EnsureReviewOverlay()
        {
            if (_reviewRoot != null || _dialogText == null || _dialogText.canvas == null) return;
            var canvas = (RectTransform)_dialogText.canvas.transform;
            var font = _menuFont != null ? _menuFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _reviewRoot = new GameObject("StoryReview", typeof(RectTransform), typeof(Image));
            _reviewRoot.transform.SetParent(canvas, false);
            var rootRect = (RectTransform)_reviewRoot.transform;
            rootRect.anchorMin = Vector2.zero;
            rootRect.anchorMax = Vector2.one;
            rootRect.offsetMin = Vector2.zero;
            rootRect.offsetMax = Vector2.zero;
            var rootImage = _reviewRoot.GetComponent<Image>();
            rootImage.color = new Color(0f, 0f, 0f, 0.72f);
            rootImage.raycastTarget = true;

            var panel = new GameObject("Panel", typeof(RectTransform), typeof(Image));
            panel.transform.SetParent(_reviewRoot.transform, false);
            var panelRect = (RectTransform)panel.transform;
            panelRect.anchorMin = new Vector2(0.5f, 0.5f);
            panelRect.anchorMax = new Vector2(0.5f, 0.5f);
            panelRect.pivot = new Vector2(0.5f, 0.5f);
            panelRect.sizeDelta = new Vector2(1080f, 760f);
            panelRect.anchoredPosition = Vector2.zero;
            var panelImage = panel.GetComponent<Image>();
            panelImage.sprite = UiSprites.RoundedRect(36, 2);
            panelImage.type = Image.Type.Sliced;
            panelImage.color = new Color(0.06f, 0.08f, 0.12f, 0.99f);
            panelImage.raycastTarget = true;

            var title = CreateLabel(panelRect, "回顾", 34, font, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(420f, 60f), new Vector2(36f, -24f));
            title.alignment = TextAnchor.MiddleLeft;
            title.text = "回顾";
            title.color = new Color(0.93f, 0.96f, 1f, 1f);
            var close = CreateButton(panelRect, "Close", "✕", 30, new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(72f, 72f), new Vector2(-24f, -24f), new Color(1f, 1f, 1f, 0.10f), font);
            close.onClick.AddListener(CloseReview);

            var scrollGo = new GameObject("Scroll", typeof(RectTransform), typeof(ScrollRect));
            scrollGo.transform.SetParent(panelRect, false);
            var scrollRect = (RectTransform)scrollGo.transform;
            scrollRect.anchorMin = Vector2.zero;
            scrollRect.anchorMax = Vector2.one;
            scrollRect.offsetMin = new Vector2(24f, 24f);
            scrollRect.offsetMax = new Vector2(-24f, -100f);
            _reviewScroll = scrollGo.GetComponent<ScrollRect>();
            _reviewScroll.horizontal = false;
            _reviewScroll.vertical = true;
            _reviewScroll.movementType = ScrollRect.MovementType.Clamped;
            _reviewScroll.scrollSensitivity = 48f;

            var viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(Image), typeof(RectMask2D));
            viewportGo.transform.SetParent(scrollGo.transform, false);
            var viewportRect = (RectTransform)viewportGo.transform;
            viewportRect.anchorMin = Vector2.zero;
            viewportRect.anchorMax = Vector2.one;
            viewportRect.offsetMin = Vector2.zero;
            viewportRect.offsetMax = Vector2.zero;
            var viewportImage = viewportGo.GetComponent<Image>();
            viewportImage.color = new Color(0f, 0f, 0f, 0.001f);
            viewportImage.raycastTarget = true;

            var contentGo = new GameObject("Content", typeof(RectTransform));
            contentGo.transform.SetParent(viewportGo.transform, false);
            var contentRect = (RectTransform)contentGo.transform;
            _reviewContent = contentRect;
            contentRect.anchorMin = new Vector2(0f, 1f);
            contentRect.anchorMax = new Vector2(1f, 1f);
            contentRect.pivot = new Vector2(0.5f, 1f);
            contentRect.anchoredPosition = Vector2.zero;
            contentRect.sizeDelta = new Vector2(0f, 300f);
            var fitter = contentGo.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var bodyGo = new GameObject("Body", typeof(RectTransform), typeof(Text));
            bodyGo.transform.SetParent(contentGo.transform, false);
            _reviewBody = bodyGo.GetComponent<Text>();
            _reviewBody.font = font;
            _reviewBody.fontSize = 26;
            _reviewBody.color = new Color(0.88f, 0.92f, 0.98f, 1f);
            _reviewBody.alignment = TextAnchor.UpperLeft;
            _reviewBody.horizontalOverflow = HorizontalWrapMode.Wrap;
            _reviewBody.verticalOverflow = VerticalWrapMode.Overflow;
            _reviewBody.raycastTarget = false;
            _reviewBody.supportRichText = false;
            var bodyRect = (RectTransform)bodyGo.transform;
            bodyRect.anchorMin = new Vector2(0f, 1f);
            bodyRect.anchorMax = new Vector2(1f, 1f);
            bodyRect.pivot = new Vector2(0.5f, 1f);
            bodyRect.anchoredPosition = Vector2.zero;
            bodyRect.sizeDelta = new Vector2(0f, 300f);
            var bodyFitter = bodyGo.AddComponent<ContentSizeFitter>();
            bodyFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            _reviewScroll.viewport = viewportRect;
            _reviewScroll.content = contentRect;
            _reviewRoot.SetActive(false);
        }

        private void OpenReview()
        {
            if (_runner == null || _theaterMode) return;
            EnsureReviewOverlay();
            if (_reviewRoot == null) return;
            CloseMenu();
            CloseCard();
            _reviewOpen = true;
            _reviewRoot.SetActive(true);
            _reviewRoot.transform.SetAsLastSibling();
            RefreshReview();
            _reviewScrollPending = true;
        }

        private void CloseReview()
        {
            _reviewOpen = false;
            if (_reviewRoot != null) _reviewRoot.SetActive(false);
        }

        private void RefreshReview()
        {
            if (_reviewBody == null || _runner == null) return;
            var sb = new StringBuilder();
            var chapter = _runner.Chapter;
            for (var i = 0; i < _runner.Log.Count; i++)
            {
                var entry = _runner.Log[i];
                if (entry == null) continue;
                if (sb.Length > 0) sb.Append("\n\n");
                if (entry.kind == "ending")
                {
                    sb.Append("结局：").Append(entry.title ?? string.Empty).Append('\n')
                        .Append(NormalizeStoryText(entry.text));
                }
                else
                {
                    var nodeIndex = chapter != null ? chapter.NodeOrder.IndexOf(entry.node) + 1 : 0;
                    var total = chapter != null ? chapter.NodeOrder.Count : 0;
                    sb.Append("第 ").Append(nodeIndex).Append(" / ").Append(total)
                        .Append(" 段 · ").Append(entry.page + 1).Append('/').Append(entry.total)
                        .Append('\n').Append(NormalizeStoryText(entry.text));
                }
            }

            _reviewBody.text = sb.ToString();
            Canvas.ForceUpdateCanvases();
            var height = Mathf.Max(300f, _reviewBody.preferredHeight + 8f);
            _reviewBody.rectTransform.sizeDelta = new Vector2(0f, height);
            if (_reviewContent != null) _reviewContent.sizeDelta = new Vector2(0f, height);
            _reviewScrollPending = true;
        }

        // ------------------------------------------------------------------ 模型站位

        /// <summary>
        /// 舞台：剧情用「半身取景」——照桌面 layout() 的 bustCrop/zoom 把模型放大到
        /// 1/(1-0.32) 屏高、底部裁出屏幕外、顶部再上移 7% 屏高。
        /// 对照：reference/desktop-renderer/app.js:147-161 layout()、app.js:4259-4260 startStoryMode
        /// （framing='bust'、bustCrop=0.32、zoom 夹到 1~1.15）。
        /// 水平仍按屏宽 30% / 50% / 70% 三档。
        /// </summary>
        private void SetupStage()
        {
            var cam = _camera != null ? _camera : Camera.main;
            if (cam == null || _modelRoot == null)
            {
                return;
            }

            var bounds = ComputeModelBounds();
            if (bounds.size.y < 0.001f)
            {
                Debug.LogWarning("[StoryView] 量不到模型包围盒，舞台布局跳过");
                return;
            }

            _baseRootPosition = _modelRoot.position;
            _baseLocalScale = _modelRoot.localScale;
            _boundsMinOffsetY = bounds.min.y - _baseRootPosition.y;
            _boundsCenterOffsetX = bounds.center.x - _baseRootPosition.x;

            _viewportHeight = cam.orthographicSize * 2f;
            _viewportWidth = _viewportHeight * cam.aspect;

            var settings = SettingsStore.Current;
            var zoom = settings != null ? Mathf.Clamp(settings.zoom, 1f, 1.15f) : 1f;

            var settingsCrop = settings != null ? Mathf.Clamp(settings.bustCrop, 0.05f, 0.78f) : 0.32f;
            Crop = settingsCrop;
            var worldHeight = _viewportHeight * zoom / (1f - settingsCrop);
            _stageRatio = worldHeight / bounds.size.y;
            // 桌面再上移 7% 是因为它的 model.height 含画布留白；我们用 drawable 包围盒，顶部对齐屏幕即可
            _stageTopY = _viewportHeight * 0.5f;
            _stageBottomY = _stageTopY - (bounds.size.y * _stageRatio);

            _modelRoot.localScale = _baseLocalScale * _stageRatio;
            _modelX = _modelRoot.position.x;
            _stageReady = true;
            Zoom = zoom;

            SetModelPosition(settings != null ? settings.storyPosition : 1);
            ApplyModelTransform(1f);

            Debug.Log("CI_STAGE ratio=" + _stageRatio.ToString("F3")
                + " zoom=" + zoom.ToString("F3")
                + " crop=" + Crop.ToString("F2")
                + " top=" + _stageTopY.ToString("F3")
                + " bottom=" + _stageBottomY.ToString("F3"));
        }

        public void ApplyStoryPosition()
        {
            if (!_stageReady)
            {
                return;
            }

            var settings = SettingsStore.Current;
            SetModelPosition(settings != null ? settings.storyPosition : 1);
        }

        private void CyclePosition(int delta)
        {
            var settings = SettingsStore.Current;
            settings.storyPosition = (settings.storyPosition + delta + 3) % 3;
            SettingsStore.Save();
            ApplyStoryPosition();
            RefreshMenuLabels();
        }

        public void SetModelPosition(int slot)
        {
            var fraction = slot == 0 ? 0.3f : (slot == 2 ? 0.7f : 0.5f);
            var cam = _camera != null ? _camera : Camera.main;
            if (cam == null || _modelRoot == null)
            {
                return;
            }

            _modelFraction = fraction;
            var targetCenterX = (fraction - 0.5f) * _viewportWidth;
            _modelTargetX = targetCenterX - _boundsCenterOffsetX * _stageRatio;
        }

        private void ApplyModelTransform(float t)
        {
            if (_modelRoot == null)
            {
                return;
            }

            _modelX = Mathf.Lerp(_modelX, _modelTargetX, t);
            var y = _stageBottomY - (_boundsMinOffsetY * _stageRatio);
            var z = _modelRoot.position.z;
            _modelRoot.position = new Vector3(_modelX, y, z);
        }

        private Bounds ComputeModelBounds()
        {
            if (_modelRoot == null)
            {
                return new Bounds();
            }

            var has = false;
            var bounds = new Bounds();

            foreach (var renderer in _modelRoot.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!renderer.enabled || renderer.sharedMaterial == null)
                {
                    continue;
                }

                var filter = renderer.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null)
                {
                    continue;
                }

                if (!has)
                {
                    bounds = renderer.bounds;
                    has = true;
                }
                else
                {
                    bounds.Encapsulate(renderer.bounds);
                }
            }

            return bounds;
        }

        public float ModelPositionFraction
        {
            get { return _modelFraction; }
        }

        /// <summary>选项容器（验收时检查它是不是挂在对话框下面）。</summary>
        public Transform ChoiceRoot
        {
            get { return _choiceRoot; }
        }

        /// <summary>对话框顶边占屏高比例。</summary>
        public float DialogTopFraction
        {
            get { return _dialogTopFraction; }
        }

        /// <summary>模型在屏幕里的最高点（0=屏幕底，1=屏幕顶），验收用。</summary>
        public float ModelTopViewportY
        {
            get
            {
                var cam = _camera != null ? _camera : Camera.main;
                if (cam == null || _modelRoot == null)
                {
                    return 0f;
                }

                var bounds = ComputeModelBounds();
                return cam.WorldToViewportPoint(new Vector3(bounds.center.x, bounds.max.y, bounds.center.z)).y;
            }
        }

        /// <summary>模型在屏幕里的最低点（0=屏幕底，1=屏幕顶），验收用。</summary>
        public float ModelBottomViewportY
        {
            get
            {
                var cam = _camera != null ? _camera : Camera.main;
                if (cam == null || _modelRoot == null)
                {
                    return 0f;
                }

                var bounds = ComputeModelBounds();
                return cam.WorldToViewportPoint(new Vector3(bounds.center.x, bounds.min.y, bounds.center.z)).y;
            }
        }

        // ------------------------------------------------------------------ 每帧

        private void Update()
        {
            EnsureSingleStoryGazeSuppressed();
            if (_theaterMode)
            {
                UpdateImageImportTimeout();
                UpdateSceneBackground(Time.unscaledDeltaTime);
                if (Input.GetKeyDown(KeyCode.Escape) && _multiController != null)
                {
                    _multiController.HandleBack();
                }

                return;
            }

            UpdateImageImportTimeout();
            if (IsWorkbenchOpen)
            {
                UpdateWorkbench(Time.unscaledDeltaTime);
                HandleInput();
                return;
            }

            UpdateTypewriter();
            UpdateReply();
            UpdateSceneBackground(Time.unscaledDeltaTime);
            if (_reviewScrollPending && IsReviewOpen)
            {
                _reviewScrollPending = false;
                Canvas.ForceUpdateCanvases();
                if (_reviewBody != null)
                {
                    var height = Mathf.Max(300f, _reviewBody.preferredHeight + 8f);
                    _reviewBody.rectTransform.sizeDelta = new Vector2(0f, height);
                    if (_reviewContent != null) _reviewContent.sizeDelta = new Vector2(0f, height);
                    Canvas.ForceUpdateCanvases();
                }
                if (_reviewScroll != null) _reviewScroll.verticalNormalizedPosition = 0f;
            }
            UpdateModelMove();
            UpdateWorkbench(Time.unscaledDeltaTime);
            HandleInput();
        }

        private void UpdateTypewriter()
        {
            if (!_typing)
            {
                return;
            }

            _shownChars += Time.unscaledDeltaTime * _charactersPerSecond;
            var count = Mathf.Clamp(Mathf.FloorToInt(_shownChars), 0, _fullText.Length);

            if (_dialogText != null)
            {
                _dialogText.text = _fullText.Substring(0, count);
            }

            if (count >= _fullText.Length)
            {
                CompleteTyping();
            }
        }

        private void UpdateReply()
        {
            if (!_replyPending || Time.unscaledTime < _replyUntil)
            {
                return;
            }

            ApplyPending();
        }

        private void UpdateModelMove()
        {
            if (_modelRoot == null || !_stageReady || _dualStageOverride)
            {
                return;
            }

            ApplyModelTransform(1f - Mathf.Exp(-8f * Time.unscaledDeltaTime));
        }

        private void HandleInput()
        {
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                if (HandleBack())
                {
                    return;
                }

                ExitStory();
                return;
            }

            // 设置/确认/错误卡/图片库打开时是模态层，点面板外不推进剧情
            if (IsMenuOpen || IsCardOpen || IsReviewOpen || IsImageLibraryOpen || IsWorkbenchOpen)
            {
                return;
            }

            // 交接说明 §13.1：Touch 优先，只有没触摸时才看鼠标，避免编辑器双触发
            Vector2 pointerPosition;
            int fingerId;
            if (Input.touchCount > 0)
            {
                var touch = Input.GetTouch(0);
                if (touch.phase != TouchPhase.Began)
                {
                    return;
                }

                pointerPosition = touch.position;
                fingerId = touch.fingerId;
            }
            else if (Input.GetMouseButtonDown(0))
            {
                pointerPosition = Input.mousePosition;
                fingerId = -1;
            }
            else
            {
                return;
            }

            HandlePointerInput(pointerPosition, fingerId);
        }

        /// <summary>按钮/选项等 UGUI 元素上不推进；直接射线检查避免 EventSystem 更新顺序影响。</summary>
        private void HandlePointerInput(Vector2 screenPosition, int fingerId)
        {
            if (IsPointerOverUi(screenPosition, fingerId))
            {
                return;
            }

            Advance();
        }

        private bool IsPointerOverUi(Vector2 screenPosition, int fingerId)
        {
            var eventSystem = EventSystem.current;
            if (eventSystem == null) eventSystem = FindObjectOfType<EventSystem>();
            if (eventSystem == null) return false;
            if (fingerId >= 0)
            {
                if (eventSystem.IsPointerOverGameObject(fingerId)) return true;
            }
            else if (eventSystem.IsPointerOverGameObject())
            {
                return true;
            }

            var data = new PointerEventData(eventSystem) { position = screenPosition };
            var results = new List<RaycastResult>();
            eventSystem.RaycastAll(data, results);
            if (results.Count > 0) return true;

            // 编辑态/EventSystem 尚未刷新时 RaycasterManager 可能为空，按同一套 UI 射线条件兜底。
            var graphics = FindObjectsOfType<Graphic>();
            for (var i = 0; i < graphics.Length; i++)
            {
                var graphic = graphics[i];
                if (graphic == null || !graphic.isActiveAndEnabled || !graphic.raycastTarget) continue;
                var canvas = graphic.canvas;
                var cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
                    ? canvas.worldCamera : null;
                if (!RectTransformUtility.RectangleContainsScreenPoint((RectTransform)graphic.transform,
                    screenPosition, cam)) continue;
                return true;
            }
            return false;
        }

        public void HandlePointerForTest(Vector2 screenPosition, bool touch, int fingerId)
        {
            HandlePointerInput(screenPosition, touch ? fingerId : -1);
        }

        public Vector2 ReadingButtonScreenPointForTest(string name)
        {
            var button = FindReadingButton(name);
            if (button == null || button.transform == null) return new Vector2(-1f, -1f);
            Canvas.ForceUpdateCanvases();
            var rect = (RectTransform)button.transform;
            var canvas = rect.GetComponentInParent<Canvas>();
            var cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            return RectTransformUtility.WorldToScreenPoint(cam, rect.TransformPoint(rect.rect.center));
        }

        // ------------------------------------------------------------------ 存档

        private void SaveProgress()
        {
            if (_theaterMode || _runner == null || _runner.Chapter == null)
            {
                return;
            }

            StoryProgressStore.Save(_runner.ToProgressEntry(_activeStoryId));
        }

        private sealed class ImageLibraryRow
        {
            public string id = string.Empty;
            public string lastSavedName = string.Empty;
            public InputField input;
            public Text info;
            public RawImage thumb;
            public GameObject root;
            public Text placeholder;
        }

        private sealed class ImageRenameRequest
        {
            public string id = string.Empty;
            public string name = string.Empty;
        }

        private static void DestroyObject(UnityEngine.Object obj)
        {
            if (obj == null)
            {
                return;
            }

            if (Application.isPlaying)
            {
                Destroy(obj);
            }
            else
            {
                DestroyImmediate(obj);
            }
        }
    }
}
