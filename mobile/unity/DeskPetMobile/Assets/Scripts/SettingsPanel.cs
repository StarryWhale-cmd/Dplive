using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using DeskPet.Import;
using DeskPet.Story;
using DeskPet.UI;
using Live2D.Cubism.Core;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

namespace DeskPet
{
    /// <summary>
    /// 设置面板（手机端）：圆环分组导航 + 点圆弹出独立功能卡片。
    /// 控制中心式的圆环入口参照用户手绘稿；卡片/控件规格沿用桌面 buildPanel：
    /// reference/desktop-renderer/index.html:44-96、app.js:1162-1388。
    /// 分组取舍见 docs/设置面板-功能对照.md「移动端最小可行面板」。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("DeskPet/Settings Panel")]
    public sealed partial class SettingsPanel : MonoBehaviour
    {
        // 1080 画布 ≈ 393dp，dp → 画布单位 ×2.75
        private const float Dp = 2.75f;

        private static readonly Color TextMain = new Color(0.851f, 0.910f, 0.969f);
        private static readonly Color TextSub = new Color(0.620f, 0.705f, 0.816f);
        private static readonly Color TitleBlue = new Color(0.498f, 0.698f, 0.910f);
        private static readonly Color AccentBlue = new Color(0.498f, 0.831f, 1f);
        private static readonly Color SwitchOnColor = new Color(0.29f, 0.62f, 0.95f, 1f);
        private static readonly Color SwitchOffColor = new Color(1f, 1f, 1f, 0.16f);
        private static readonly Color CircleIdle = new Color(0.431f, 0.667f, 0.910f, 0.18f);
        private static readonly Color CircleActive = new Color(0.290f, 0.580f, 0.960f, 0.75f);

        [Header("引用（场景构建时连好）")]
        [SerializeField]
        private RectTransform _panelRoot;

        [SerializeField]
        private GameObject _backdrop;

        [SerializeField]
        private Button _openButton;

        [SerializeField]
        private Font _font;

        [SerializeField]
        private PetInteract _interact;

        [SerializeField]
        private PetBubble _bubble;

        [SerializeField]
        private Dev.ModelIdlePreview _idle;

        [SerializeField]
        private MouthSync _mouth;

        [SerializeField]
        private PetExpressions _expressions;

        [SerializeField]
        private PetIdleMotion _idleMotion;
        private PetIdleActions _idleActions;

        [SerializeField]
        private PetChatter _chatter;

        [SerializeField]
        private PetModelZoom _modelZoom;

        [SerializeField]
        private Transform _modelRoot;

        [SerializeField]
        private string _modelFile = string.Empty;

        [SerializeField]
        private int _motionCount = 8;

        [SerializeField]
        private string _chapterId = "evening";

        private readonly List<Row> _rows = new List<Row>();
        private readonly List<GroupInfo> _groups = new List<GroupInfo>();
        private readonly List<SegmentRow> _segments = new List<SegmentRow>();

        private RectTransform _panelContent;
        private RectTransform _circleRowRoot;
        private RectTransform _circleContent;
        private ScrollRect _circleScroll;
        private Button _pager;
        private RectTransform _popupRoot;
        private RectTransform _popupCard;
        private RectTransform _popupContent;
        private Text _popupTitle;
        private ScrollRect _popupScroll;
        private Text _pifuCurrent;
        private Text _pifuCounts;
        private Text _pifuReady;
        private Text _importHint;
        private GameObject _restoreButton;
        private GameObject _quitButton;
        private GameObject _helpRoot;
        private ScrollRect _helpScroll;
        private Scrollbar _helpScrollbar;
        private RectTransform _helpContent;
        private Button _helpRowButton;
        private bool _helpLoaded;
        private Coroutine _helpLoadRoutine;
        private Text _bondValue;
        private Image _bondFill;
        private Slider _talkFixedSlider;
        private CanvasGroup _talkFixedSliderGroup;
        private SliderDragRouter _talkFixedSliderRouter;
        private CropEditOverlay _cropOverlay;
        private GameObject _quitConfirm;
        private string _cropPrevFraming;
        private float _cropPrevZoom;
        private float _cropPrevCrop;
        private string _selected = string.Empty;
        private IModelFilePicker _filePicker;
        private bool _zipFlowDone;
        private ModelLibrary _modelLibrary;
        private RectTransform _modelListRoot;
        private ScrollRect _modelListScroll;
        private GameObject _modelListScrollbar;
        private RectTransform _modelListContent;
        private Text _modelListEmpty;
        private readonly List<ModelListRow> _modelListRows = new List<ModelListRow>();
        private bool _modelListOpen;
        private bool _modelListBuilt;
        private string _modelListSignature = string.Empty;
        private double _lastModelListRowsMs;
        private int _libraryMutationVersion;
        private Thread _modelRefreshThread;
        private bool _modelRefreshInFlight;
        private bool _modelRefreshDone;
        private int _modelRefreshRequestVersion;
        private List<ModelLibraryEntry> _modelRefreshScanned;
        private string _modelRefreshError;
        private readonly object _modelRefreshLock = new object();
        private bool _modelUiDirty;
        private bool _modelUiRebuildPending;
        private bool _aiLabelsDirty;
        private bool _switching;
        private float _switchCooldownUntil;
        private int _qualityReloadCount;
        private int _rebuildCount;
        private GameObject _switchOverlay;
        private Text _switchOverlayText;
        private GameObject _switchErrorCard;
        private Text _switchErrorCardText;
        private GameObject _modelDeleteConfirm;
        private GameObject _importChoiceRoot;
        private string _pendingDeleteId = string.Empty;
        private ModelHost _modelHost;
        private string _switchErrorId = string.Empty;
        private string _switchError = string.Empty;
        private bool _skipModelHostSwitchForTest;
        private readonly Dictionary<GameObject, string> _modelRowGroups =
            new Dictionary<GameObject, string>();
        private readonly HashSet<GameObject> _modelGateRows = new HashSet<GameObject>();
        private readonly Dictionary<GameObject, string> _emptyModelRowGroups =
            new Dictionary<GameObject, string>();
        private readonly Dictionary<GameObject, string> _emptyPlaceholderGroups =
            new Dictionary<GameObject, string>();
        private readonly List<GameObject> _emptyDisabledRows = new List<GameObject>();
        private GameObject _emptyRoot;
        private Text _emptyReason;
        private Text _emptyTitle;
        private Text _emptyBody;
        private Button _emptyImportButton;
        private Button _emptyHelpButton;
        private bool _importHintIsStatus;
        private const string EmptyTitleText = "还没有皮套";
        private const string EmptyBodyText = "请导入作者发布的 zip 皮套包（也支持 rar / 7z 与已解压文件夹）";
        private const string EmptyPlaceholderText = "请先导入皮套";
        private const string PifuEmptyHintText = "还没有皮套，请导入作者发布的 zip / rar / 7z 或解压后的文件夹";

        /// <summary>随「当前模型有没有 exp3」显隐的行（值=true 有表情时显示，false 无表情时显示占位）。</summary>
        private readonly List<KeyValuePair<GameObject, bool>> _expressionRows =
            new List<KeyValuePair<GameObject, bool>>();
        private GameObject _bondExpressionRow;
        private Button _importButton;
        private Button _listButton;
        private bool _importBusy;
        private Thread _importThread;
        private volatile float _importProgress;
        private volatile bool _importDone;
        private volatile bool _importCancelRequested;
        private ImportResult _importResult;
        private string _importZipPath = string.Empty;
        private readonly Dictionary<string, ThumbTextureEntry> _thumbTextureCache =
            new Dictionary<string, ThumbTextureEntry>();
        private readonly Queue<ThumbRequest> _thumbQueue = new Queue<ThumbRequest>();
        private readonly Queue<ModelListRow> _thumbPrepareQueue = new Queue<ModelListRow>();
        private readonly HashSet<ModelListRow> _thumbPrepareQueued = new HashSet<ModelListRow>();
        private readonly HashSet<string> _thumbQueuedKeys = new HashSet<string>();
        private readonly HashSet<string> _thumbGenPendingKeys = new HashSet<string>();
        private readonly Queue<ThumbGenJob> _androidThumbQueue = new Queue<ThumbGenJob>();
        private readonly Queue<ThumbGenJob> _editorThumbJobs = new Queue<ThumbGenJob>();
        private ThumbGenJob _androidThumbActive;
        private double _androidThumbStartMs;
        private const double ThumbnailGenerationTimeoutMs = 30000.0;
        private string _thumbCacheRoot;
        private long _thumbAccessCounter;
        private const int ThumbTextureCacheLimit = 24;
        private int _thumbLoadsThisFrame;
        private bool _saveDirty;
        private float _lastSaveAt;
        private int _smilePresetIndex = -1;
        private bool _smilePresetInitialized;
        private enum InternalReloadState
        {
            None,
            InProgress,
            AwaitingModel
        }

        private bool _startupManualRestorePending;
        private InternalReloadState _internalReloadState = InternalReloadState.None;
        private List<string> _internalReloadExpressions = new List<string>();
        private string _internalReloadMotion = string.Empty;
        private string _internalReloadTargetId = string.Empty;
        private CubismModel _internalReloadOldModel;
        private bool _internalReloadApplied;

        /// <summary>可调布局参数（Editor 窗口实时修改）。</summary>
        public static SettingsLayout Layout = SettingsLayout.CreateDefault();

        public bool IsOpen
        {
            get { return _panelRoot != null && _panelRoot.gameObject.activeSelf; }
        }

        public string SelectedGroup
        {
            get { return _selected; }
        }

        public int GroupCount
        {
            get { return _groups.Count; }
        }

        public int RowCount
        {
            get { return _rows.Count; }
        }

        public int SwitchCount
        {
            get
            {
                var count = 0;
                foreach (var row in _rows)
                {
                    if (row.Kind == RowKind.Switch)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        public string PifuSummary
        {
            get
            {
                return (_pifuCurrent != null ? _pifuCurrent.text : "?")
                    + " | " + (_pifuCounts != null ? _pifuCounts.text : "?")
                    + " | " + (_pifuReady != null ? _pifuReady.text : "?");
            }
        }

        public string PopupScrollInfo
        {
            get
            {
                if (_popupContent == null || _popupScroll == null || _popupScroll.viewport == null)
                {
                    return "none";
                }

                var viewport = _popupScroll.viewport.rect.height;
                return _popupContent.rect.height.ToString("F0") + "/" + viewport.ToString("F0")
                    + "/" + _popupScroll.verticalNormalizedPosition.ToString("F2");
            }
        }

        public string BondText
        {
            get { return _bondValue != null ? _bondValue.text : string.Empty; }
        }

        public bool IsEmptyStateVisible
        {
            get { return _emptyRoot != null && _emptyRoot.activeInHierarchy; }
        }

        public string EmptyStateText
        {
            get
            {
                if (_emptyRoot == null) return string.Empty;
                var texts = _emptyRoot.GetComponentsInChildren<Text>(true);
                return string.Join(" | ", texts.Select(t => t.text));
            }
        }

        public bool IsHelpOpen
        {
            get { return _helpRoot != null && _helpRoot.activeSelf; }
        }

        public RectTransform PanelRootForTest
        {
            get { return _panelRoot; }
        }

        private void Awake()
        {
            Layout = SettingsLayout.Load();

            if (_openButton != null)
            {
                _openButton.onClick.AddListener(Open);
            }

            if (_backdrop != null)
            {
                var backdropImage = _backdrop.GetComponent<Image>();
                if (backdropImage != null)
                {
                    backdropImage.raycastTarget = false;
                    backdropImage.enabled = false;
                }

                var backdropButton = _backdrop.GetComponent<Button>();
                if (backdropButton != null)
                {
                    backdropButton.onClick.RemoveAllListeners();
                    backdropButton.enabled = false;
                }

                _backdrop.SetActive(false);
            }

            if (_panelRoot != null)
            {
                _panelRoot.gameObject.SetActive(false);
                BuildPanel();
                BuildEmptyStateOverlay();
            }

            ApplySettings();
            RefreshEmptyState();
        }

        private void OnDestroy()
        {
            if (_subscribedHost != null)
            {
                _subscribedHost.ModelChanged -= OnModelChanged;
            }

            CleanupPresetUiOnDestroy();
            ClearThumbnailCaches();
            if (_switchOverlay != null) Destroy(_switchOverlay);
            if (_switchErrorCard != null) Destroy(_switchErrorCard);
            _switchOverlay = null;
            _switchErrorCard = null;
        }

        /// <summary>模型变化后按真实能力重建：表情数或动作签名（数量+名字）变了才整块重建，否则只刷状态。</summary>
        private void OnModelChanged()
        {
            if (_expressions == null)
            {
                _expressions = FindObjectOfType<PetExpressions>();
            }
            if (_idleMotion == null)
            {
                _idleMotion = FindObjectOfType<PetIdleMotion>();
            }

            var host = FindModelHost();
            if (_internalReloadState == InternalReloadState.InProgress)
            {
                // 内部重载进行中：保持 suppress，重载结束由 finally 收尾
            }
            else if (_internalReloadState == InternalReloadState.AwaitingModel)
            {
                if (CanApplyInternalReloadManual(host))
                {
                    ApplyInternalReloadManual(host);
                    ResetInternalReloadState();
                }
                else if (IsInternalReloadSettledFailureOrOther(host))
                {
                    // 重载失败/空态/回退内置或别的模型：只收尾状态，保留 settings 且不套用
                    ResetInternalReloadState();
                }
            }
            else if (_startupManualRestorePending)
            {
                if (host == null || host.CurrentModel == null
                    || (!string.IsNullOrEmpty(host.LastError) && host.CurrentModel == host.BuiltInModel))
                {
                    _startupManualRestorePending = false;
                    SyncManualSettingsWithRuntime();
                }
                else if (IsStartupManualRestoreReady(host))
                {
                    ApplyStartupManualRestore();
                }
            }
            else
            {
                SyncManualSettingsWithRuntime();
            }

            if (_startupManualRestorePending)
            {
                RefreshEmptyState();
                return;
            }

            var presetChanged = SyncPresetModelContext();
            if (presetChanged && _internalReloadState == InternalReloadState.InProgress)
            {
                RefreshPresetCardState();
            }

            var count = _expressions != null ? _expressions.Count : 0;
            var structureChanged = _internalReloadState != InternalReloadState.InProgress
                && (presetChanged
                    || count != _builtExpressionCount
                    || ActionSignature(_idleMotion) != _builtActionSignature);
            _aiLabelsDirty = true;
            if (!IsOpen || _panelRoot == null || !_panelRoot.gameObject.activeInHierarchy)
            {
                // 关闭时直接重建，避免用户退出场景后首次点开会话面板时在主线程同步重建吞掉下一击。
                if (structureChanged)
                {
                    _modelUiDirty = false;
                    _modelUiRebuildPending = false;
                    RebuildLayout();
                }
                else
                {
                    _modelUiDirty = true;
                }

                RefreshEmptyState();
                return;
            }

            if (_switching)
            {
                _modelUiDirty = true;
                if (structureChanged) _modelUiRebuildPending = true;
                return;
            }

            if (structureChanged)
            {
                _modelUiDirty = false;
                _modelUiRebuildPending = false;
                RebuildLayout();
                RefreshEmptyState();
                return;
            }

            if (!_modelListOpen && !string.IsNullOrEmpty(_selected)
                && _popupRoot != null && _popupRoot.gameObject.activeSelf)
            {
                RefreshVisibleGroup(_selected);
            }
            RefreshPifuInfo();
            RefreshEmptyState();
            _modelUiDirty = false;
        }

        private bool IsStartupManualRestoreReady(ModelHost host)
        {
            if (host == null || host.CurrentModel == null)
            {
                return false;
            }

            if (_expressions != null && _expressions.BoundModel != host.CurrentModel)
            {
                return false;
            }

            if (_idleMotion != null && _idleMotion.BoundModel != host.CurrentModel)
            {
                return false;
            }

            return true;
        }

        private void TryRestoreStartupManual()
        {
            if (!_startupManualRestorePending)
            {
                return;
            }

            if (_expressions == null)
            {
                _expressions = FindObjectOfType<PetExpressions>();
            }
            if (_idleMotion == null)
            {
                _idleMotion = FindObjectOfType<PetIdleMotion>();
            }

            var host = FindModelHost();
            if (host == null)
            {
                return;
            }

            if (host.CurrentModel == null)
            {
                // ModelHost 尚未 Start 时 CurrentDisplayName 为空；已进入空态/失败才会写入原因或“无模型”
                if (!string.IsNullOrEmpty(host.CurrentDisplayName) || !string.IsNullOrEmpty(host.LastError))
                {
                    _startupManualRestorePending = false;
                    SyncManualSettingsWithRuntime();
                }
                return;
            }

            if (!string.IsNullOrEmpty(host.LastError) && host.CurrentModel == host.BuiltInModel)
            {
                _startupManualRestorePending = false;
                SyncManualSettingsWithRuntime();
                return;
            }

            if (!IsStartupManualRestoreReady(host))
            {
                return;
            }

            ApplyStartupManualRestore();
        }

        private void ApplyStartupManualRestore()
        {
            var settings = SettingsStore.Current;
            if (settings == null)
            {
                _startupManualRestorePending = false;
                return;
            }

            var beforeExpressions = SnapshotManualExpressions(settings);
            var beforeMotion = settings.manualMotion ?? string.Empty;
            if (_expressions != null && settings.manualExpressions != null
                && settings.manualExpressions.Count > 0)
            {
                _expressions.SetManualExpressions(settings.manualExpressions);
                _selectedExpression = _expressions.SelectedName;
            }

            if (_idleMotion != null && !string.IsNullOrEmpty(settings.manualMotion))
            {
                _idleMotion.PlayAction(settings.manualMotion);
            }

            _startupManualRestorePending = false;
            SyncManualSettingsWithRuntime(false);
            var afterExpressions = SnapshotManualExpressions(settings);
            var afterMotion = settings.manualMotion ?? string.Empty;
            if (!SameStringList(beforeExpressions, afterExpressions) || beforeMotion != afterMotion)
            {
                // 只需在启动恢复发现磁盘旧内容与运行时生效值不一致时保存一次
                SettingsStore.Save();
                Debug.Log("CI_STARTUP_MANUAL_CLEANUP_SAVE expr=["
                    + string.Join("+", beforeExpressions) + "]->[" + string.Join("+", afterExpressions)
                    + "] motion=[" + beforeMotion + "]->[" + afterMotion + "]");
            }

            RefreshExpressionChips();
            RefreshActionRows();
            Debug.Log("CI_STARTUP_MANUAL_RESTORE expr=["
                + (settings.manualExpressions != null ? string.Join("+", settings.manualExpressions) : string.Empty)
                + "] motion=[" + settings.manualMotion + "]");
        }

        private List<string> RuntimeManualExpressionNames()
        {
            var names = new List<string>();
            if (_expressions == null)
            {
                return names;
            }

            var manual = _expressions.ManualNames;
            if (manual != null)
            {
                for (var i = 0; i < manual.Count; i++)
                {
                    if (!string.IsNullOrEmpty(manual[i]))
                    {
                        names.Add(manual[i]);
                    }
                }
            }

            return names;
        }

        private static List<string> SnapshotManualExpressions(PetSettings settings)
        {
            return settings != null && settings.manualExpressions != null
                ? new List<string>(settings.manualExpressions)
                : new List<string>();
        }

        private static bool SameStringList(List<string> left, List<string> right)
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

        private void SyncManualExpressionsWithRuntime()
        {
            var settings = SettingsStore.Current;
            if (settings == null || _expressions == null)
            {
                return;
            }

            var runtime = RuntimeManualExpressionNames();
            if (settings.manualExpressions == null)
            {
                settings.manualExpressions = new List<string>();
            }

            settings.manualExpressions.Clear();
            settings.manualExpressions.AddRange(runtime);
            _selectedExpression = _expressions.SelectedName;
        }

        private bool SyncManualSettingsWithRuntime(bool persist = true)
        {
            var settings = SettingsStore.Current;
            if (settings == null)
            {
                return false;
            }

            var changed = false;
            if (_expressions != null)
            {
                var runtime = RuntimeManualExpressionNames();
                if (settings.manualExpressions == null)
                {
                    settings.manualExpressions = new List<string>();
                }

                if (!SameStringList(settings.manualExpressions, runtime))
                {
                    settings.manualExpressions.Clear();
                    settings.manualExpressions.AddRange(runtime);
                    changed = true;
                }

                _selectedExpression = _expressions.SelectedName;
            }

            if (_idleMotion != null)
            {
                var runtimeMotion = _idleMotion.IsManualAction ? _idleMotion.CurrentAction : string.Empty;
                if (settings.manualMotion != runtimeMotion)
                {
                    settings.manualMotion = runtimeMotion;
                    changed = true;
                }
            }

            if (changed && persist)
            {
                SettingsStore.Save();
            }

            return changed;
        }

        public static string ActionSignature(PetIdleMotion motion)
        {
            if (motion == null)
            {
                return "0";
            }

            var count = motion.ActionCount;
            var signature = count.ToString();
            for (var i = 0; i < count; i++)
            {
                signature += "|" + motion.ActionNameAt(i);
            }
            return signature;
        }

        private void HandleBackKey()
        {
            if (!Input.GetKeyDown(KeyCode.Escape))
            {
                return;
            }

            HandleBackRequest();
        }

        public bool HandleBackForTest()
        {
            return HandleBackRequest();
        }

        private bool HandleBackRequest()
        {
            if (_switching)
            {
                return false;
            }

            if (IsHelpOpen)
            {
                CloseHelp();
                return true;
            }

            if (_switchErrorCard != null && _switchErrorCard.activeSelf)
            {
                HideSwitchErrorCard();
                return true;
            }

            if (HandlePresetBackLayer())
            {
                return true;
            }

            if (HandleAiLabelBackLayer())
            {
                return true;
            }

            if (_modelDeleteConfirm != null && _modelDeleteConfirm.activeSelf)
            {
                CloseModelDeleteConfirm();
                return true;
            }

            if (_pickerOpen)
            {
                CloseExpressionPicker();
                return true;
            }

            if (_modelListOpen || (_popupRoot != null && _popupRoot.gameObject.activeSelf))
            {
                ClosePopup();
                return true;
            }

            if (IsOpen)
            {
                Close();
                return true;
            }

            return false;
        }

        private void Update()
        {
            HandleBackKey();
            UpdatePresetCardRuntime();
            if (_internalReloadState == InternalReloadState.AwaitingModel)
            {
                TryFinishDelayedInternalReload();
            }
            if (_startupManualRestorePending)
            {
                TryRestoreStartupManual();
            }

            ProcessThumbnailPrepareStep();
            _thumbLoadsThisFrame = 0;
            while (_thumbQueue.Count > 0 && _thumbLoadsThisFrame < 1)
            {
                var request = _thumbQueue.Dequeue();
                _thumbLoadsThisFrame++;
                LoadThumbnail(request);
            }
            PollThumbnailGeneration();
            PollModelLibraryRefresh();

            PollImport();

            if (!_saveDirty || Time.unscaledTime - _lastSaveAt < 0.4f)
            {
                return;
            }

            _saveDirty = false;
            _lastSaveAt = Time.unscaledTime;
            SettingsStore.Save();
        }

        // ------------------------------------------------------------------ 打开 / 关闭

        private void Start()
        {
            _idleActions = UnityEngine.Object.FindObjectOfType<PetIdleActions>();

            var modelHost = FindModelHost();
            if (modelHost != null)
            {
                _subscribedHost = modelHost;
                modelHost.ModelChanged += OnModelChanged;
            }

            // SettingsPanel 可能比 PetExpressions/ModelHost 先 Awake，表情名/动作还没加载；Start 时补一次重建
            if (!_expressionRebuilt)
            {
                _expressionRebuilt = true;
                if ((_expressions != null && _expressions.Count > 0
                        && _expressions.Count != _builtExpressionCount)
                    || ActionSignature(_idleMotion) != _builtActionSignature)
                {
                    RebuildLayout();
                }
            }

            // 桌面 restoreManualSelection 只在首次模型绑定后恢复一次，不能每次切模型重放旧名
            var settings = SettingsStore.Current;
            _startupManualRestorePending = settings != null && !settings.autoMode
                && ((settings.manualExpressions != null && settings.manualExpressions.Count > 0)
                    || !string.IsNullOrEmpty(settings.manualMotion));
            if (_startupManualRestorePending)
            {
                TryRestoreStartupManual();
            }

            RefreshModelFeatureGating();
            RefreshPifuInfo();
            RefreshEmptyState();
        }

        public void Open()
        {
            if (_switching) return;
            if (PetSleep.Instance != null)
            {
                PetSleep.Instance.NoteInteraction();
            }

            _blocking = true;

            if (_backdrop != null)
            {
                _backdrop.SetActive(true);
            }

            if (_panelRoot != null)
            {
                _panelRoot.gameObject.SetActive(true);
            }

            ClosePopup();
            HideSwitchErrorCard();
            if (_modelUiRebuildPending)
            {
                _modelUiRebuildPending = false;
                _modelUiDirty = false;
                RebuildLayout();
            }
            else
            {
                _modelUiDirty = false;
                RefreshAll();
            }
            ApplySettings();
            RefreshEmptyState();
            if (_switching)
            {
                ShowSwitchOverlay();
            }

            if (_circleScroll != null)
            {
                _circleScroll.horizontalNormalizedPosition = 0f;
            }

            UpdatePagerVisibility();
        }

        public void Close()
        {
            if (_switching) return;
            _blocking = false;
            CommitAndDeactivateAiLabelInputs();
            CloseHelp();
            ClosePopup();
            HideSwitchErrorCard();

            if (_panelRoot != null)
            {
                _panelRoot.gameObject.SetActive(false);
            }

            if (_backdrop != null)
            {
                _backdrop.SetActive(false);
            }

            SettingsStore.Save();
            RefreshEmptyState();
        }

        public void ToggleOpen()
        {
            if (_switching || Time.unscaledTime < _switchCooldownUntil) return;
            if (IsOpen)
            {
                Close();
            }
            else
            {
                Open();
            }
        }

        /// <summary>点圆环：弹出该分组的卡片；再点同一个圆收起卡片。</summary>
        public void SelectGroup(string name)
        {
            if (_switching || Time.unscaledTime < _switchCooldownUntil) return;
            var group = FindGroup(name);
            if (group == null)
            {
                return;
            }

            if (_selected == name)
            {
                ClosePopup();
                return;
            }

            _selected = name;

            foreach (var other in _groups)
            {
                var active = other == group;
                other.Circle.color = CircleColor(active);
                foreach (var row in other.Rows)
                {
                    row.SetActive(active);
                }
            }
            RefreshModelFeatureGating();

            if (_popupTitle != null)
            {
                _popupTitle.text = name;
            }

            var perfGroup = System.Diagnostics.Stopwatch.StartNew();
            var perfPopup = System.Diagnostics.Stopwatch.StartNew();
            OpenPopup();
            var popupMs = perfPopup.Elapsed.TotalMilliseconds;
            var perfRefresh = System.Diagnostics.Stopwatch.StartNew();
            RefreshVisibleGroup(name);
            var refreshMs = perfRefresh.Elapsed.TotalMilliseconds;
            Debug.Log("CI_UI_GROUP group=" + name + " total=" + perfGroup.Elapsed.TotalMilliseconds.ToString("F1")
                + " refreshAll=" + refreshMs.ToString("F1") + " openPopup=" + popupMs.ToString("F1")
                + " layout=" + popupMs.ToString("F1"));
        }

        public void ClosePopup()
        {
            CommitAndDeactivateAiLabelInputs();
            ClosePresetOverlaysForPopupClose();
            HideSwitchErrorCard();
            _selected = string.Empty;
            if (_pickerOpen)
            {
                HideExpressionPicker();
            }

            foreach (var group in _groups)
            {
                group.Circle.color = CircleColor(false);
                foreach (var row in group.Rows)
                {
                    row.SetActive(false);
                }
            }

            if (_importChoiceRoot != null)
            {
                _importChoiceRoot.SetActive(false);
            }

            if (_modelListRoot != null)
            {
                _modelListRoot.gameObject.SetActive(false);
            }

            if (_modelListScrollbar != null) _modelListScrollbar.SetActive(false);

            if (_modelListOpen)
            {
                _modelListOpen = false;
                if (_popupScroll != null) _popupScroll.gameObject.SetActive(true);
            }

            if (_panelScroll != null) _panelScroll.enabled = true;
            if (_popupScrollbar != null) _popupScrollbar.SetActive(true);
            if (_panelScrollbar != null) _panelScrollbar.SetActive(true);

            if (_popupRoot != null)
            {
                _popupRoot.gameObject.SetActive(false);
            }

            if (_restoreButton != null)
            {
                _restoreButton.SetActive(true);
            }

            if (_quitButton != null)
            {
                _quitButton.SetActive(true);
            }
        }

        public bool GetSwitch(string label)
        {
            var row = FindSwitch(label);
            return row != null && row.Get();
        }

        public void ToggleSwitch(string label)
        {
            var row = FindSwitch(label);
            if (row == null)
            {
                return;
            }

            SetSwitch(row, !row.Get());
        }

        /// <summary>验收用：滑杆的交互前置条件与当前填充宽度。</summary>
        public string DescribeSlider(string label)
        {
            foreach (var row in _rows)
            {
                if (row.Kind != RowKind.Slider || row.Label != label || row.Slider == null)
                {
                    continue;
                }

                var background = row.Slider.transform.Find("Background");
                var backgroundColor = background != null ? background.GetComponent<Image>() : null;
                var handleImage = row.Slider.handleRect != null
                    ? row.Slider.handleRect.GetComponent<Image>()
                    : null;
                var fill = row.Slider.fillRect;
                var fillWidth = fill != null ? fill.rect.width : 0f;
                var trackWidth = fill != null && fill.parent != null
                    ? ((RectTransform)fill.parent).rect.width
                    : 0f;

                return "value=" + row.Slider.value.ToString("F2")
                    + " bgRaycast=" + (backgroundColor != null && backgroundColor.raycastTarget)
                    + " handleRaycast=" + (handleImage != null && handleImage.raycastTarget)
                    + " fill=" + fillWidth.ToString("F0") + "/" + trackWidth.ToString("F0");
            }

            return "none";
        }

        private void RefreshTalkFixedUi()
        {
            var enabled = SettingsStore.Current.talkFixedOn;
            if (_talkFixedSlider != null) _talkFixedSlider.interactable = enabled;
            if (_talkFixedSliderRouter != null) _talkFixedSliderRouter.enabled = enabled;
            if (_talkFixedSliderGroup != null)
            {
                _talkFixedSliderGroup.alpha = enabled ? 1f : 0.42f;
                _talkFixedSliderGroup.interactable = enabled;
            }
        }

        public bool TalkFixedSliderInteractableForTest
        {
            get { return _talkFixedSlider != null && _talkFixedSlider.interactable; }
        }

        public float TalkFixedSliderAlphaForTest
        {
            get { return _talkFixedSliderGroup != null ? _talkFixedSliderGroup.alpha : -1f; }
        }

        public bool TalkFixedSliderRouterEnabledForTest
        {
            get { return _talkFixedSliderRouter != null && _talkFixedSliderRouter.enabled; }
        }

        public float TalkFixedSliderValueForTest
        {
            get { return _talkFixedSlider != null ? _talkFixedSlider.value : -1f; }
        }

        public void SetTalkFixedSliderForTest(float value)
        {
            if (_talkFixedSlider != null) _talkFixedSlider.value = value;
        }

        /// <summary>验收用：按名字播放表情。</summary>
        public void PlayExpression(string name)
        {
            EndIdlePresetForManualControl("manualExpr");
            if (_expressions != null && _expressions.Play(name))
            {
                _selectedExpression = name;
                RefreshExpressionChips();
                Debug.Log("CI_EXPR settings play=" + name + " ok=True");
            }
        }

        /// <summary>设置面板/帮助/浮层打开时，桌宠输入应被屏蔽。</summary>
        public static bool Blocking
        {
            get { return _blocking; }
        }

        private static bool _blocking;

        private Color CircleColor(bool active)
        {
            if (Layout.glassStyle == 2)
            {
                return active
                    ? new Color(0.17f, 0.18f, 0.19f, 0.88f)
                    : new Color(0.12f, 0.125f, 0.135f, 0.55f);
            }

            return active ? CircleActive : CircleIdle;
        }

        public void EnterStory()
        {
            if (IsEmptyModelState())
            {
                RefreshEmptyState();
                return;
            }

            Close();
            StoryFlow.EnterStory(_chapterId, StoryLibraryConstants.BuiltinId);
        }

        public void RestoreDefaults()
        {
            SettingsStore.ResetToDefaults();
            if (_modelLibrary != null) _modelLibrary.Refresh();
            ApplySettings();
            RefreshAll();
            SettingsStore.Save();
        }

        public void QuitApp()
        {
            Debug.Log("CI_QUIT app requested");
            ShowQuitConfirm();
        }

        public void BeginCropEdit()
        {
            if (_cropOverlay != null || IsEmptyModelState())
            {
                return;
            }

            var settings = SettingsStore.Current;
            var prevFraming = settings.framing;
            var prevZoom = settings.zoom;
            var prevCrop = settings.bustCrop;
            _cropPrevFraming = prevFraming;
            _cropPrevZoom = prevZoom;
            _cropPrevCrop = prevCrop;

            settings.framing = "full";
            settings.zoom = 1f;
            ApplyFraming();
            _panelRoot.gameObject.SetActive(false);

            _cropOverlay = CropEditOverlay.Create((RectTransform)_panelRoot.parent, prevCrop, null,
                (confirmed, crop) =>
                {
                    _cropOverlay = null;
                    var current = SettingsStore.Current;
                    if (confirmed)
                    {
                        current.bustCrop = Mathf.Clamp(crop, 0.05f, 0.78f);
                        current.framing = "bust";
                    }
                    else
                    {
                        current.framing = prevFraming;
                        current.zoom = prevZoom;
                        current.bustCrop = prevCrop;
                    }

                    ApplyFraming();
                    SettingsStore.Save();
                    _panelRoot.gameObject.SetActive(true);
                    RefreshAll();
                });
        }

        public void CancelCropEdit()
        {
            if (_cropOverlay == null)
            {
                return;
            }

            Destroy(_cropOverlay.gameObject);
            _cropOverlay = null;

            var settings = SettingsStore.Current;
            settings.framing = _cropPrevFraming;
            settings.zoom = _cropPrevZoom;
            settings.bustCrop = _cropPrevCrop;
            ApplyFraming();
            SettingsStore.Save();
            _panelRoot.gameObject.SetActive(true);
            RefreshAll();
        }

        public bool IsQuitConfirmOpen
        {
            get { return _quitConfirm != null; }
        }

        public void CancelQuitConfirm()
        {
            if (_quitConfirm != null)
            {
                _quitConfirm.SetActive(false);
                Destroy(_quitConfirm);
                _quitConfirm = null;
            }
        }

        private void ShowQuitConfirm()
        {            if (_quitConfirm != null)
            {
                return;
            }

            var canvas = (RectTransform)_panelRoot.parent;
            var root = CreateRect(canvas, "QuitConfirm");
            Stretch(root, 0f, 0f, 0f, 0f);
            var dim = root.gameObject.AddComponent<Image>();
            dim.color = new Color(0f, 0f, 0f, 0.55f);
            dim.raycastTarget = true;
            root.SetAsLastSibling();

            var card = CreateImage(root, "Card", UiSprites.RoundedRect(40, 2));
            card.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
            card.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            card.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            card.rectTransform.sizeDelta = new Vector2(780f, 380f);
            card.color = new Color(0.08f, 0.10f, 0.14f, 0.98f);

            var title = CreateText(card.transform, "Title", "退出桌宠？", 44, TextMain,
                TextAnchor.MiddleCenter);
            title.rectTransform.anchorMin = new Vector2(0f, 1f);
            title.rectTransform.anchorMax = new Vector2(1f, 1f);
            title.rectTransform.pivot = new Vector2(0.5f, 1f);
            title.rectTransform.sizeDelta = new Vector2(0f, 100f);
            title.rectTransform.anchoredPosition = new Vector2(0f, -30f);

            var body = CreateText(card.transform, "Body", "会关闭桌宠，确定吗？", 30, TextSub,
                TextAnchor.MiddleCenter);
            body.rectTransform.anchorMin = new Vector2(0f, 1f);
            body.rectTransform.anchorMax = new Vector2(1f, 1f);
            body.rectTransform.pivot = new Vector2(0.5f, 1f);
            body.rectTransform.sizeDelta = new Vector2(0f, 60f);
            body.rectTransform.anchoredPosition = new Vector2(0f, -130f);

            var cancel = CreateButton(card.transform, "Cancel", "取消", 32,
                new Color(1f, 1f, 1f, 0.12f));
            var cancelRect = cancel.GetComponent<RectTransform>();
            cancelRect.anchorMin = new Vector2(0f, 0f);
            cancelRect.anchorMax = new Vector2(0f, 0f);
            cancelRect.pivot = new Vector2(0f, 0f);
            cancelRect.sizeDelta = new Vector2(300f, 92f);
            cancelRect.anchoredPosition = new Vector2(40f, 40f);
            cancel.onClick.AddListener(() =>
            {
                Destroy(_quitConfirm);
                _quitConfirm = null;
            });

            var confirm = CreateButton(card.transform, "Confirm", "退出", 32,
                new Color(0.62f, 0.20f, 0.20f, 0.95f));
            var confirmRect = confirm.GetComponent<RectTransform>();
            confirmRect.anchorMin = new Vector2(1f, 0f);
            confirmRect.anchorMax = new Vector2(1f, 0f);
            confirmRect.pivot = new Vector2(1f, 0f);
            confirmRect.sizeDelta = new Vector2(300f, 92f);
            confirmRect.anchoredPosition = new Vector2(-40f, 40f);
            confirm.onClick.AddListener(() =>
            {
                Debug.Log("CI_QUIT confirmed");
                Application.Quit();
#if UNITY_EDITOR
                UnityEditor.EditorApplication.isPlaying = false;
#endif
            });

            _quitConfirm = root.gameObject;
        }

        public void SetFraming(string framing)
        {
            var settings = SettingsStore.Current;
            settings.framing = framing == "bust" ? "bust" : "full";
            ApplyFraming();
            RefreshAll();
            SettingsStore.Save();
        }

        /// <summary>「显示」→「重置位置」：主界面双指拖动 offset 归零并立即保存/应用。</summary>
        public void ResetPosition()
        {
            if (IsEmptyModelState())
            {
                return;
            }

            var settings = SettingsStore.Current;
            settings.positionOffsetX = 0f;
            settings.positionOffsetY = 0f;
            ApplyFraming();
            RefreshAll();
            SettingsStore.Save();
            Debug.Log("CI_POSITION reset");
        }

        // ------------------------------------------------------------------ 空状态 / 空模型门控

        private bool HasBuiltInHost(ModelHost host)
        {
            if (host == null) return false;
            host.EnsureBuiltInModel();
            return host.HasBuiltInModel;
        }

        private bool IsEmptyModelState()
        {
            var host = FindModelHost();
            if (host == null) return false;
            if (HasBuiltInHost(host)) return false;
            return host.CurrentModel == null;
        }

        private void BuildEmptyStateOverlay()
        {
            var canvas = _panelRoot != null ? _panelRoot.parent as RectTransform : null;
            if (canvas == null) return;

            var root = CreateRect(canvas, "EmptyStateOverlay");
            root.anchorMin = Vector2.zero;
            root.anchorMax = Vector2.one;
            root.offsetMin = Vector2.zero;
            root.offsetMax = Vector2.zero;
            _emptyRoot = root.gameObject;

            var card = CreateImage(root, "Card", UiSprites.RoundedRect(40, 2));
            card.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
            card.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            card.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            card.rectTransform.sizeDelta = new Vector2(860f, 620f);
            card.rectTransform.anchoredPosition = new Vector2(0f, 80f);
            card.color = new Color(14f / 255f, 20f / 255f, 28f / 255f, 0.96f);
            card.raycastTarget = true;
            AddGlassShadow(card, root, 40);
            AddGlassEmboss(card, 40);

            var title = CreateText(card.transform, "Title", EmptyTitleText, 42, TextMain,
                TextAnchor.MiddleCenter);
            _emptyTitle = title;
            title.rectTransform.anchorMin = new Vector2(0.5f, 1f);
            title.rectTransform.anchorMax = new Vector2(0.5f, 1f);
            title.rectTransform.pivot = new Vector2(0.5f, 1f);
            title.rectTransform.sizeDelta = new Vector2(720f, 72f);
            title.rectTransform.anchoredPosition = new Vector2(0f, -48f);

            var body = CreateText(card.transform, "Body", EmptyBodyText, 28, TextSub,
                TextAnchor.MiddleCenter);
            _emptyBody = body;
            body.rectTransform.anchorMin = new Vector2(0.5f, 1f);
            body.rectTransform.anchorMax = new Vector2(0.5f, 1f);
            body.rectTransform.pivot = new Vector2(0.5f, 1f);
            body.rectTransform.sizeDelta = new Vector2(760f, 88f);
            body.rectTransform.anchoredPosition = new Vector2(0f, -132f);

            _emptyReason = CreateText(card.transform, "Reason", string.Empty, 24, TextSub,
                TextAnchor.MiddleCenter);
            _emptyReason.rectTransform.anchorMin = new Vector2(0.5f, 1f);
            _emptyReason.rectTransform.anchorMax = new Vector2(0.5f, 1f);
            _emptyReason.rectTransform.pivot = new Vector2(0.5f, 1f);
            _emptyReason.rectTransform.sizeDelta = new Vector2(760f, 96f);
            _emptyReason.rectTransform.anchoredPosition = new Vector2(0f, -228f);

            _emptyImportButton = CreateButton(card.transform, "ImportButton", "导入皮套", 34,
                new Color(0.20f, 0.45f, 0.78f, 0.95f));
            var importRect = _emptyImportButton.GetComponent<RectTransform>();
            importRect.anchorMin = new Vector2(0.5f, 0f);
            importRect.anchorMax = new Vector2(0.5f, 0f);
            importRect.pivot = new Vector2(0.5f, 0f);
            importRect.sizeDelta = new Vector2(300f, 86f);
            importRect.anchoredPosition = new Vector2(-160f, 86f);
            _emptyImportButton.onClick.AddListener(OnEmptyPrimaryClicked);

            _emptyHelpButton = CreateButton(card.transform, "HelpButton", "使用说明", 30,
                new Color(1f, 1f, 1f, 0.10f));
            var helpRect = _emptyHelpButton.GetComponent<RectTransform>();
            helpRect.anchorMin = new Vector2(0.5f, 0f);
            helpRect.anchorMax = new Vector2(0.5f, 0f);
            helpRect.pivot = new Vector2(0.5f, 0f);
            helpRect.sizeDelta = new Vector2(240f, 78f);
            helpRect.anchoredPosition = new Vector2(180f, 90f);
            _emptyHelpButton.onClick.AddListener(OpenHelp);

            var note = CreateText(card.transform, "Note", "程序不附带任何模型；请使用作者授权发布的 zip / rar / 7z 或文件夹",
                22, TextSub, TextAnchor.MiddleCenter);
            note.rectTransform.anchorMin = new Vector2(0.5f, 0f);
            note.rectTransform.anchorMax = new Vector2(0.5f, 0f);
            note.rectTransform.pivot = new Vector2(0.5f, 0f);
            note.rectTransform.sizeDelta = new Vector2(780f, 40f);
            note.rectTransform.anchoredPosition = new Vector2(0f, 24f);

            _emptyRoot.SetActive(false);
        }

        public bool ClickEmptyButtonForTest(string label)
        {
            var button = label == "导入皮套" ? _emptyImportButton : _emptyHelpButton;
            if (button == null) return false;
            button.onClick.Invoke();
            return true;
        }

        private int CountModelDirectories()
        {
            try
            {
                var root = Path.Combine(Application.persistentDataPath, "models");
                if (!Directory.Exists(root)) return 0;
                var dirs = Directory.GetDirectories(root);
                var n = 0;
                for (var i = 0; i < dirs.Length; i++)
                {
                    var name = Path.GetFileName(dirs[i]);
                    if (string.IsNullOrEmpty(name) || name.StartsWith(".", StringComparison.Ordinal)) continue;
                    n++;
                }
                return n;
            }
            catch (Exception)
            {
                return 0;
            }
        }

        private void OnEmptyPrimaryClicked()
        {
            EnsureModelLibrary();
            if (_modelLibrary != null && _modelLibrary.Entries.Count > 0)
            {
                OpenModelList();
            }
            else
            {
                ImportModel();
            }
        }

        private void RefreshEmptyState()
        {
            if (_emptyRoot == null) return;
            var host = FindModelHost();
            var empty = IsEmptyModelState();
            var show = empty && !IsOpen;
            if (_emptyRoot.activeSelf != show)
            {
                _emptyRoot.SetActive(show);
            }

            if (!empty || _emptyReason == null) return;
            // 不要在这里 EnsureModelLibrary：它会刷新并在 ModelHost.Awake 之前清掉非法 active，
            // 破坏启动原因快照；只读目录计数。
            var imported = _modelLibrary != null
                ? _modelLibrary.Entries.Count
                : CountModelDirectories();
            var hasModels = imported > 0;
            if (_emptyTitle != null)
            {
                _emptyTitle.text = hasModels ? "还没有选择皮套" : EmptyTitleText;
            }
            if (_emptyBody != null)
            {
                _emptyBody.text = hasModels
                    ? "已导入 " + imported + " 套皮套，请到皮套列表选择一套"
                    : EmptyBodyText;
            }
            if (_emptyImportButton != null)
            {
                var label = _emptyImportButton.GetComponentInChildren<Text>();
                if (label != null) label.text = hasModels ? "皮套列表" : "导入皮套";
            }
            var hostError = host != null ? host.LastError : string.Empty;
            if (!string.IsNullOrEmpty(hostError))
            {
                _emptyReason.color = new Color(1f, 0.66f, 0.66f, 1f);
                _emptyReason.text = "原因：" + hostError;
            }
            else if (_importHintIsStatus && _importHint != null && !string.IsNullOrEmpty(_importHint.text))
            {
                _emptyReason.color = TextSub;
                _emptyReason.text = _importHint.text;
            }
            else
            {
                _emptyReason.color = TextSub;
                _emptyReason.text = string.Empty;
            }
        }

        private void TrackGroupForEmptyModel(GroupInfo parent)
        {
            if (parent == null) return;
            foreach (var row in parent.Rows)
            {
                if (row == null) continue;
                if (_modelRowGroups.ContainsKey(row)) continue;
                if (_emptyModelRowGroups.ContainsKey(row)) continue;
                _emptyModelRowGroups[row] = parent.Name;
            }

            var placeholder = AddRow(parent, Layout.infoRowHeight);
            var text = CreateText(placeholder, "EmptyPlaceholder", EmptyPlaceholderText,
                Layout.ValueFont, TextSub, TextAnchor.MiddleCenter);
            Stretch(text.rectTransform, 24f, -24f, 0f, 0f);
            _emptyPlaceholderGroups[placeholder.gameObject] = parent.Name;
            placeholder.gameObject.SetActive(false);
        }

        private void MarkEmptyDisabledRow(GameObject row)
        {
            if (row == null) return;
            if (!_emptyDisabledRows.Contains(row)) _emptyDisabledRows.Add(row);
            if (row.GetComponent<CanvasGroup>() == null) row.AddComponent<CanvasGroup>();
        }

        private void RefreshEmptyDisabledRows(bool empty)
        {
            foreach (var row in _emptyDisabledRows)
            {
                if (row == null) continue;
                var group = row.GetComponent<CanvasGroup>();
                if (group != null)
                {
                    group.alpha = empty ? 0.38f : 1f;
                    group.interactable = !empty;
                }

                foreach (var selectable in row.GetComponentsInChildren<Selectable>(true))
                {
                    if (selectable != null) selectable.interactable = !empty;
                }

                foreach (var router in row.GetComponentsInChildren<SliderDragRouter>(true))
                {
                    if (router != null) router.enabled = !empty;
                }
            }
        }

        // ------------------------------------------------------------------ 面板骨架

        private void BuildPanel()
        {
            var canvas = _panelRoot.parent as RectTransform;
            var scaler = canvas != null ? canvas.GetComponentInParent<CanvasScaler>() : null;
            // 竖屏设计宽度取 CanvasScaler 的参考分辨率（Awake 时 canvas.rect 可能还没算好）
            var canvasWidth = scaler != null && scaler.referenceResolution.x > 1f
                ? scaler.referenceResolution.x
                : 1080f;
            var canvasHeight = scaler != null && scaler.referenceResolution.y > 1f
                ? scaler.referenceResolution.y
                : 1920f;

            _panelRoot.anchorMin = new Vector2(0.5f, 0.5f);
            _panelRoot.anchorMax = new Vector2(0.5f, 0.5f);
            _panelRoot.pivot = new Vector2(0.5f, 0.5f);
            // batch/编辑器预览时 canvas.rect 可能不是竖屏尺寸，按设计高度兜底
            var panelHeight = Layout.panelHeight;
            _panelRoot.sizeDelta = new Vector2(canvasWidth * Layout.panelWidthRatio, panelHeight);
            _panelRoot.anchoredPosition = new Vector2(0f, 20f);

            var shadow = CreateImage(_panelRoot, "Shadow", UiSprites.RoundedRect(64, 18));
            Stretch(shadow.rectTransform, -18f, 18f, -18f, 18f);
            shadow.color = new Color(0f, 0f, 0f, Layout.panelShadowAlpha);

            var border = CreateImage(_panelRoot, "Border", UiSprites.RoundedOutline(44, 2));
            Stretch(border.rectTransform, 0f, 0f, 0f, 0f);
            border.color = Layout.glassStyle == 2
                ? new Color(1f, 1f, 1f, Layout.phoneRimAlpha)
                : new Color(110f / 255f, 170f / 255f, 255f / 255f, Layout.glassBorderAlpha);

            var background = CreateImage(_panelRoot, "Background", UiSprites.RoundedRect(43, 2));
            Stretch(background.rectTransform, 3f, -3f, -3f, 3f);
            background.color = Layout.glassStyle == 3
                ? new Color(14f / 255f, 20f / 255f, 28f / 255f, Layout.panelAlpha)
                : new Color(18f / 255f, 19f / 255f, 22f / 255f, Layout.panelAlpha);
            background.raycastTarget = true;

            var sheen = CreateImage(_panelRoot, "GlassSheen", UiSprites.FrostedRect(43, 2));
            Stretch(sheen.rectTransform, 3f, -3f, -3f, 3f);
            sheen.color = Layout.glassStyle == 3
                ? new Color(160f / 255f, 200f / 255f, 255f / 255f, Layout.glassHighlightAlpha)
                : new Color(1f, 1f, 1f, Layout.glassHighlightAlpha);
            sheen.raycastTarget = false;

            // 标题栏：拖动整块面板
            // 标题下移或关闭按钮变大时，标题栏要跟着长高，避免压住下面的「使用说明」
            var titleBarHeight = Mathf.Max(Layout.titleBarHeight,
                Mathf.Max(Layout.titleY + 84f + 8f,
                    Layout.closeSize + Layout.closeMargin * 2f));

            var titleBar = CreateRect(_panelRoot, "TitleBar");
            titleBar.anchorMin = new Vector2(0f, 1f);
            titleBar.anchorMax = new Vector2(1f, 1f);
            titleBar.pivot = new Vector2(0.5f, 1f);
            titleBar.sizeDelta = new Vector2(0f, titleBarHeight);
            titleBar.anchoredPosition = Vector2.zero;

            var titleHit = CreateImage(titleBar, "Hit", null);
            Stretch(titleHit.rectTransform, 0f, 0f, 0f, 0f);
            titleHit.color = new Color(1f, 1f, 1f, 0.001f);
            titleHit.raycastTarget = true;

            var drag = titleBar.gameObject.AddComponent<WindowDrag>();
            drag.Configure(_panelRoot, canvas);

            var title = CreateText(titleBar, "Title", "桌宠设置", Layout.TitleFont, TextMain,
                TextAnchor.MiddleLeft);
            title.rectTransform.anchorMin = new Vector2(0f, 1f);
            title.rectTransform.anchorMax = new Vector2(0f, 1f);
            title.rectTransform.pivot = new Vector2(0f, 1f);
            title.rectTransform.sizeDelta = new Vector2(520f, 84f);
            title.rectTransform.anchoredPosition = new Vector2(Layout.titleX, -Layout.titleY);

            var close = CreateButton(titleBar, "CloseButton", "✕", Layout.CloseFont,
                new Color(1f, 1f, 1f, 0.08f));
            var closeRect = close.GetComponent<RectTransform>();
            closeRect.anchorMin = new Vector2(1f, 1f);
            closeRect.anchorMax = new Vector2(1f, 1f);
            closeRect.pivot = new Vector2(1f, 1f);
            closeRect.sizeDelta = new Vector2(Layout.closeSize, Layout.closeSize);
            closeRect.anchoredPosition = new Vector2(
                -(Layout.closeMargin + Layout.closeOffsetX),
                -(Layout.closeMargin + Layout.closeOffsetY));
            close.onClick.AddListener(Close);

            // 面板内容：固定高度，内部上下滚动
            var scrollGo = CreateRect(_panelRoot, "Scroll");
            Stretch(scrollGo, 0f, 0f, titleBarHeight, 0f);

            var scroll = scrollGo.gameObject.AddComponent<ScrollRect>();
            _panelScroll = scroll;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 40f;

            var viewport = CreateRect(scrollGo, "Viewport");
            Stretch(viewport, 0f, 0f, 0f, 0f);
            viewport.gameObject.AddComponent<RectMask2D>();
            AddViewportRaycast(viewport);

            _panelContent = CreateRect(viewport, "Content");
            _panelContent.anchorMin = new Vector2(0f, 1f);
            _panelContent.anchorMax = new Vector2(1f, 1f);
            _panelContent.pivot = new Vector2(0.5f, 1f);
            _panelContent.anchoredPosition = Vector2.zero;
            _panelContent.sizeDelta = Vector2.zero;

            var contentLayout = _panelContent.gameObject.AddComponent<VerticalLayoutGroup>();
            contentLayout.spacing = 18f;
            contentLayout.childControlWidth = true;
            contentLayout.childControlHeight = true;
            contentLayout.childForceExpandWidth = true;
            contentLayout.childForceExpandHeight = false;
            contentLayout.childAlignment = TextAnchor.UpperCenter;
            contentLayout.padding = new RectOffset(28, 28, 16, 28);

            var fitter = _panelContent.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            scroll.viewport = viewport;
            scroll.content = _panelContent;
            _panelScrollbar = AddVerticalScrollbar(scroll, _panelRoot, Layout.titleBarHeight);

            BuildHelpRow();
            BuildCircleRow();
            BuildPifuRow();

            // 右下角缩放把手
            var resize = CreateImage(_panelRoot, "ResizeHandle", UiSprites.RoundedRect(18, 2));
            resize.rectTransform.anchorMin = new Vector2(1f, 0f);
            resize.rectTransform.anchorMax = new Vector2(1f, 0f);
            resize.rectTransform.pivot = new Vector2(1f, 0f);
            resize.rectTransform.sizeDelta = new Vector2(74f, 74f);
            resize.rectTransform.anchoredPosition = new Vector2(-12f, 12f);
            resize.color = new Color(1f, 1f, 1f, 0.10f);
            resize.raycastTarget = true;

            var resizeControl = resize.gameObject.AddComponent<WindowResize>();
            resizeControl.Configure(_panelRoot, 0.75f, 1.2f);

            var glyph = CreateText(resize.transform, "Glyph", "⤢", 30, TextSub, TextAnchor.MiddleCenter);
            Stretch(glyph.rectTransform, 0f, 0f, 0f, 0f);

            BuildPopup();
            BuildHelpOverlay();
        }

        private void BuildHelpRow()
        {
            var row = CreateRect(_panelContent, "HelpRow");
            var element = row.gameObject.AddComponent<LayoutElement>();
            element.preferredHeight = Layout.helpRowHeight;
            element.minHeight = Layout.helpRowHeight;

            var help = CreateButton(row, "HelpButton", "使用说明", Layout.HelpFont,
                new Color(110f / 255f, 170f / 255f, 255f / 255f, 0.16f));
            var rect = help.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0f, 0.5f);
            rect.anchorMax = new Vector2(0f, 0.5f);
            rect.pivot = new Vector2(0f, 0.5f);
            rect.sizeDelta = new Vector2(Layout.helpWidth, Layout.helpHeight);
            rect.anchoredPosition = new Vector2(Layout.helpOffsetX, Layout.helpOffsetY);
            help.GetComponentInChildren<Text>().color = TitleBlue;
            help.onClick.AddListener(OpenHelp);
            _helpRowButton = help;
        }

        private void BuildCircleRow()
        {
            _circleRowRoot = CreateRect(_panelContent, "CircleRow");
            var element = _circleRowRoot.gameObject.AddComponent<LayoutElement>();
            element.preferredHeight = Layout.circleRowHeight;
            element.minHeight = Layout.circleRowHeight;

            var scrollGo = CreateRect(_circleRowRoot, "CircleScroll");
            Stretch(scrollGo, 0f, 0f, 0f, 0f);

            _circleScroll = scrollGo.gameObject.AddComponent<ScrollRect>();
            _circleScroll.horizontal = true;
            _circleScroll.vertical = false;
            _circleScroll.movementType = ScrollRect.MovementType.Clamped;
            _circleScroll.scrollSensitivity = 30f;
            _circleScroll.inertia = true;

            var viewport = CreateRect(scrollGo, "Viewport");
            Stretch(viewport, 0f, 0f, 0f, 0f);
            viewport.gameObject.AddComponent<RectMask2D>();

            _circleContent = CreateRect(viewport, "Content");
            _circleContent.anchorMin = new Vector2(0f, 0.5f);
            _circleContent.anchorMax = new Vector2(0f, 0.5f);
            _circleContent.pivot = new Vector2(0f, 0.5f);
            _circleContent.anchoredPosition = Vector2.zero;

            var layout = _circleContent.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = Layout.circleSpacing;
            layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlWidth = false;
            layout.childControlHeight = false;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;
            layout.padding = new RectOffset(8, 8, 0, 0);

            var fitter = _circleContent.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;

            _circleScroll.viewport = viewport;
            _circleScroll.content = _circleContent;

            CreateGroup("互动", "互");
            CreateGroup("表情控制", "表");
            CreateGroup("动作控制", "动");
            CreateGroup(PresetTexts.GroupName, PresetTexts.GroupGlyph);
            CreateGroup("待机动作", "待");
            CreateGroup("显示", "显");

            BuildCirclePager();
        }

        private void BuildPifuRow()
        {
            var row = CreateRect(_panelContent, "PifuRow");
            var element = row.gameObject.AddComponent<LayoutElement>();
            element.preferredHeight = Layout.pifuRowHeight;
            element.minHeight = Layout.pifuRowHeight;

            var pifu = CreateImage(row, "PifuBlock", UiSprites.FrostedRect(28, 2));
            pifu.rectTransform.anchorMin = new Vector2(0f, 0f);
            pifu.rectTransform.anchorMax = new Vector2(1f, 1f);
            pifu.rectTransform.offsetMin = new Vector2(0f, 0f);
            pifu.rectTransform.offsetMax = new Vector2(-Layout.pifuRightGap, 0f);
            pifu.rectTransform.anchoredPosition = new Vector2(Layout.pifuOffsetX, Layout.pifuOffsetY);
            pifu.color = new Color(1f, 1f, 1f, Layout.pifuAlpha);

            AddGlassShadow(pifu, row, 28);
            AddGlassEmboss(pifu, 28);

            var caption = CreateText(pifu.transform, "Caption", "皮套（模型）", Layout.PifuCaptionFont,
                TitleBlue, TextAnchor.UpperLeft);
            caption.rectTransform.anchorMin = new Vector2(0f, 1f);
            caption.rectTransform.anchorMax = new Vector2(0f, 1f);
            caption.rectTransform.pivot = new Vector2(0f, 1f);
            caption.rectTransform.sizeDelta = new Vector2(300f, 48f);
            caption.rectTransform.anchoredPosition = new Vector2(24f, -18f);

            var note = CreateText(pifu.transform, "Note", "不随程序附带", Layout.PifuNoteFont, TextSub,
                TextAnchor.UpperRight);
            note.rectTransform.anchorMin = new Vector2(1f, 1f);
            note.rectTransform.anchorMax = new Vector2(1f, 1f);
            note.rectTransform.pivot = new Vector2(1f, 1f);
            note.rectTransform.sizeDelta = new Vector2(260f, 48f);
            note.rectTransform.anchoredPosition = new Vector2(-18f, -20f);

            _pifuCurrent = CreateInfoLine(pifu.transform, 24f, -74f);
            _pifuCounts = CreateInfoLine(pifu.transform, 24f, -112f);
            _pifuReady = CreateInfoLine(pifu.transform, 24f, -150f);
            _pifuReady.color = new Color(0.49f, 0.85f, 0.55f, 1f);

            var import = CreateButton(pifu.transform, "ImportButton", "导入皮套", Layout.PifuButtonFont,
                new Color(0.20f, 0.45f, 0.78f, 0.85f));
            var importRect = import.GetComponent<RectTransform>();
            importRect.anchorMin = new Vector2(0f, 0f);
            importRect.anchorMax = new Vector2(0f, 0f);
            importRect.pivot = new Vector2(0f, 0f);
            importRect.sizeDelta = new Vector2(Layout.pifuButtonWidth, Layout.pifuButtonHeight);
            importRect.anchoredPosition = new Vector2(24f, 74f);
            _importButton = import;
            import.onClick.AddListener(ImportModel);

            var rescan = CreateButton(pifu.transform, "RescanButton", "皮套列表", Layout.PifuButtonFont,
                new Color(1f, 1f, 1f, 0.10f));
            var rescanRect = rescan.GetComponent<RectTransform>();
            rescanRect.anchorMin = new Vector2(0f, 0f);
            rescanRect.anchorMax = new Vector2(0f, 0f);
            rescanRect.pivot = new Vector2(0f, 0f);
            rescanRect.sizeDelta = new Vector2(Layout.pifuButtonWidth, Layout.pifuButtonHeight);
            rescanRect.anchoredPosition = new Vector2(24f + Layout.pifuButtonWidth + 12f, 74f);
            _listButton = rescan;
            rescan.onClick.AddListener(OpenModelList);

            _importHint = CreateText(pifu.transform, "Hint",
                "支持 zip / rar / 7z（单卷未加密）或已解压文件夹", Layout.PifuHintFont, TextSub,
                TextAnchor.UpperLeft);
            _importHint.rectTransform.anchorMin = new Vector2(0f, 0f);
            _importHint.rectTransform.anchorMax = new Vector2(1f, 0f);
            _importHint.rectTransform.pivot = new Vector2(0f, 0f);
            _importHint.rectTransform.sizeDelta = new Vector2(-48f, 56f);
            _importHint.rectTransform.anchoredPosition = new Vector2(24f, 12f);

            var restore = CreateButton(row, "RestoreButton", "恢复默认设置", Layout.SideButtonFont,
                new Color(1f, 1f, 1f, 0.10f));
            var restoreRect = restore.GetComponent<RectTransform>();
            restoreRect.anchorMin = new Vector2(1f, 1f);
            restoreRect.anchorMax = new Vector2(1f, 1f);
            restoreRect.pivot = new Vector2(1f, 1f);
            restoreRect.sizeDelta = new Vector2(Layout.sideButtonWidth, Layout.sideButtonHeight);
            restoreRect.anchoredPosition = new Vector2(Layout.restoreOffsetX, Layout.restoreOffsetY);
            restore.onClick.AddListener(RestoreDefaults);
            _restoreButton = restore.gameObject;

            AddGlassShadow(restore.GetComponent<Image>(), row, 24);
            AddGlassEmboss(restore.GetComponent<Image>(), 24);

            var quit = CreateButton(row, "QuitButton", "退出桌宠", Layout.SideButtonFont,
                new Color(0.42f, 0.16f, 0.16f, 0.85f));
            var quitRect = quit.GetComponent<RectTransform>();
            quitRect.anchorMin = new Vector2(1f, 1f);
            quitRect.anchorMax = new Vector2(1f, 1f);
            quitRect.pivot = new Vector2(1f, 1f);
            quitRect.sizeDelta = new Vector2(Layout.sideButtonWidth, Layout.sideButtonHeight);
            quitRect.anchoredPosition = new Vector2(
                Layout.quitOffsetX, -130f + Layout.quitOffsetY);
            quit.onClick.AddListener(QuitApp);
            _quitButton = quit.gameObject;

            AddGlassShadow(quit.GetComponent<Image>(), row, 24);
            AddGlassEmboss(quit.GetComponent<Image>(), 24);
        }

        private void OpenModelList()
        {
            if (_switching || Time.unscaledTime < _switchCooldownUntil) return;
            OpenModelListCore();
        }

        private void OpenModelListCore()
        {
            var perfTotal = System.Diagnostics.Stopwatch.StartNew();
            EnsureModelLibrary();
            var perfRefresh = System.Diagnostics.Stopwatch.StartNew();
            StartBackgroundModelRefresh();
            var refreshMs = perfRefresh.Elapsed.TotalMilliseconds;
            _modelListOpen = true;
            HideSwitchErrorCard();
            if (_popupRoot != null)
            {
                _popupRoot.gameObject.SetActive(true);
                _popupRoot.SetAsLastSibling();
            }

            if (_popupScroll != null) _popupScroll.gameObject.SetActive(false);
            if (_popupScrollbar != null) _popupScrollbar.SetActive(false);
            if (_panelScroll != null)
            {
                _panelScroll.StopMovement();
                _panelScroll.enabled = false;
            }
            if (_panelScrollbar != null) _panelScrollbar.SetActive(false);
            if (_modelListRoot != null) _modelListRoot.gameObject.SetActive(true);
            if (_popupTitle != null) _popupTitle.text = "皮套列表";
            RefreshModelList(false);
            var perfCanvas = System.Diagnostics.Stopwatch.StartNew();
            Canvas.ForceUpdateCanvases();
            UpdateModelListScrollbar();
            var canvasMs = perfCanvas.Elapsed.TotalMilliseconds;
            Debug.Log("CI_UI_MODEL_LIST action=open total=" + perfTotal.Elapsed.TotalMilliseconds.ToString("F1")
                + " refresh=" + refreshMs.ToString("F1")
                + " rows=" + _lastModelListRowsMs.ToString("F1")
                + " canvas=" + canvasMs.ToString("F1") + " count=" + _modelLibrary.Entries.Count);
        }

        private void BuildModelList()
        {
            _modelListRoot = CreateRect(_popupCard, "ModelList");
            Stretch(_modelListRoot, 18f, -18f, Layout.popupTitleHeight, 18f);

            var scrollGo = CreateRect(_modelListRoot, "Scroll");
            Stretch(scrollGo, 0f, -60f, 0f, 0f);
            _modelListScroll = scrollGo.gameObject.AddComponent<ScrollRect>();
            _modelListScroll.horizontal = false;
            _modelListScroll.vertical = true;
            _modelListScroll.movementType = ScrollRect.MovementType.Clamped;

            var viewport = CreateRect(scrollGo, "Viewport");
            Stretch(viewport, 0f, 0f, 0f, 0f);
            viewport.gameObject.AddComponent<RectMask2D>();

            _modelListContent = CreateRect(viewport, "Content");
            _modelListContent.anchorMin = new Vector2(0f, 1f);
            _modelListContent.anchorMax = new Vector2(1f, 1f);
            _modelListContent.pivot = new Vector2(0.5f, 1f);
            _modelListContent.anchoredPosition = Vector2.zero;
            _modelListContent.sizeDelta = Vector2.zero;
            var layout = _modelListContent.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 12f;
            layout.childControlHeight = true;
            layout.childControlWidth = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            var fitter = _modelListContent.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            _modelListScroll.viewport = viewport;
            _modelListScroll.content = _modelListContent;
            _modelListScrollbar = AddVerticalScrollbar(_modelListScroll, _modelListRoot, 0f);

            _modelListEmpty = CreateText(_modelListRoot, "Empty", "还没有导入皮套", 28, TextSub,
                TextAnchor.MiddleCenter);
            Stretch(_modelListEmpty.rectTransform, 0f, 0f, 0f, 0f);
            _modelListEmpty.raycastTarget = false;
            _modelListEmpty.gameObject.SetActive(false);

            _modelListRoot.gameObject.SetActive(false);
        }

        private void RefreshModelList()
        {
            RefreshModelList(true);
        }

        private void RefreshModelList(bool preserveScroll)
        {
            var perf = System.Diagnostics.Stopwatch.StartNew();
            EnsureModelLibrary();
            var host = FindModelHost();
            string signature;
            var descriptors = BuildModelListDescriptors(host, out signature);
            var sameOrder = _modelListBuilt && _modelListRows.Count == descriptors.Count;
            if (sameOrder)
            {
                for (var i = 0; i < descriptors.Count; i++)
                {
                    if (_modelListRows[i] == null || _modelListRows[i].Id != descriptors[i].Id)
                    {
                        sameOrder = false;
                        break;
                    }
                }
            }

            var rebuilt = false;
            var updated = false;
            if (!sameOrder)
            {
                ClearModelListRows();
                foreach (var d in descriptors)
                {
                    AddModelListRow(d.Id, d.Label, d.Info, d.Valid, d.Active, d.Running);
                }
                rebuilt = true;
            }
            else if (signature != _modelListSignature)
            {
                for (var i = 0; i < descriptors.Count; i++)
                {
                    UpdateModelListRow(_modelListRows[i], descriptors[i]);
                }
                updated = true;
            }

            _modelListBuilt = true;
            _modelListSignature = signature;
            var perfLayout = System.Diagnostics.Stopwatch.StartNew();
            var didLayout = rebuilt || updated;
            if (didLayout)
            {
                if (_modelListContent != null)
                {
                    LayoutRebuilder.ForceRebuildLayoutImmediate(_modelListContent);
                }
                if (_modelListRoot != null)
                {
                    LayoutRebuilder.ForceRebuildLayoutImmediate(_modelListRoot);
                }
            }
            var layoutMs = perfLayout.Elapsed.TotalMilliseconds;
            var perfCanvas = System.Diagnostics.Stopwatch.StartNew();
            if (didLayout)
            {
                Canvas.ForceUpdateCanvases();
            }
            if (!preserveScroll && _modelListScroll != null)
            {
                _modelListScroll.verticalNormalizedPosition = 1f;
            }
            if (!preserveScroll && didLayout)
            {
                Canvas.ForceUpdateCanvases();
            }
            if (!preserveScroll)
            {
                QueueAllModelListThumbnailPrep();
            }
            if (_modelListEmpty != null)
            {
                _modelListEmpty.gameObject.SetActive(_modelListRows.Count == 0);
            }
            UpdateModelListScrollbar();
            _lastModelListRowsMs = perf.Elapsed.TotalMilliseconds;
            Debug.Log("CI_UI_MODEL_LIST action=rows total=" + perf.Elapsed.TotalMilliseconds.ToString("F1")
                + " layout=" + layoutMs.ToString("F1") + " canvas=" + perfCanvas.Elapsed.TotalMilliseconds.ToString("F1")
                + " rows=" + _modelListRows.Count + " rebuilt=" + rebuilt + " updated=" + updated);
        }

        private sealed class ModelListDescriptor
        {
            public string Id;
            public string Label;
            public string Info;
            public bool Valid;
            public bool Active;
            public bool Running;
        }

        private List<ModelListDescriptor> BuildModelListDescriptors(ModelHost host, out string signature)
        {
            var descriptors = new List<ModelListDescriptor>();
            var hasBuiltIn = HasBuiltInHost(host);
            if (hasBuiltIn)
            {
                var builtInRunning = host == null || string.IsNullOrEmpty(host.CurrentId);
                descriptors.Add(new ModelListDescriptor
                {
                    Id = string.Empty,
                    Label = "内置模型",
                    Info = builtInRunning ? "内置运行中" : "内置已切走",
                    Valid = true,
                    Active = true,
                    Running = builtInRunning
                });
            }

            var nameCounts = new Dictionary<string, int>();
            foreach (var entry in _modelLibrary.Entries)
            {
                var key = entry.DisplayName ?? string.Empty;
                int count;
                nameCounts.TryGetValue(key, out count);
                nameCounts[key] = count + 1;
            }

            foreach (var entry in _modelLibrary.Entries)
            {
                var meta = entry.Meta;
                var info = entry.IsValid
                    ? "文件 " + (meta != null ? meta.fileCount : 0)
                        + " · " + ((meta != null ? meta.totalBytes : 0) / (1024f * 1024f)).ToString("F1") + " MB"
                        + (meta != null && meta.ignored != null && meta.ignored.Length > 0
                            ? " · 忽略 " + meta.ignored.Length : string.Empty)
                    : "无效：" + entry.InvalidReason;
                if (!string.IsNullOrEmpty(_switchErrorId) && _switchErrorId == entry.Id)
                {
                    info += " · " + _switchError;
                }
                var label = entry.DisplayName;
                var duplicate = !string.IsNullOrEmpty(label)
                    && nameCounts.ContainsKey(label) && nameCounts[label] > 1;
                if (duplicate)
                {
                    var shortId = entry.Id.Length > 8 ? entry.Id.Substring(entry.Id.Length - 8) : entry.Id;
                    label = label + " #" + shortId;
                    if (meta != null && !string.IsNullOrEmpty(meta.importedAt) && meta.importedAt.Length >= 16)
                    {
                        info += " · 导入 " + meta.importedAt.Substring(5, 11);
                    }
                }

                var running = host != null && host.CurrentId == entry.Id;
                descriptors.Add(new ModelListDescriptor
                {
                    Id = entry.Id,
                    Label = label,
                    Info = info,
                    Valid = entry.IsValid,
                    Active = _modelLibrary.ActiveId == entry.Id,
                    Running = running
                });
            }

            var builder = new StringBuilder(descriptors.Count * 64);
            builder.Append(_modelLibrary.ActiveId ?? string.Empty);
            builder.Append('|').Append(_switchErrorId ?? string.Empty).Append('|').Append(_switchError ?? string.Empty);
            foreach (var d in descriptors)
            {
                builder.Append('\n').Append(d.Id).Append('\t').Append(d.Label).Append('\t').Append(d.Info)
                    .Append('\t').Append(d.Valid ? '1' : '0')
                    .Append(d.Active ? '1' : '0').Append(d.Running ? '1' : '0');
            }
            signature = builder.ToString();
            return descriptors;
        }

        private void UpdateModelListRow(ModelListRow row, ModelListDescriptor d)
        {
            if (row == null || d == null) return;
            if (row.Name != null) row.Name.text = d.Label;
            if (row.Info != null) row.Info.text = d.Info;
            if (row.Background != null)
            {
                row.Background.color = d.Active
                    ? new Color(0.20f, 0.45f, 0.78f, 0.55f)
                    : new Color(1f, 1f, 1f, 0.10f);
            }
            if (row.Status != null)
            {
                var failed = !string.IsNullOrEmpty(_switchErrorId) && _switchErrorId == d.Id;
                var statusText = !d.Valid ? "无效"
                    : failed ? "加载失败"
                        : string.IsNullOrEmpty(d.Id)
                            ? (d.Running ? "内置（运行中）" : "内置（未运行）")
                            : (d.Active
                                ? (d.Running ? "已选（运行中）" : "已选（未加载）")
                                : "待加载");
                row.Status.text = statusText;
                row.Status.color = !d.Valid
                    ? new Color(1f, 0.55f, 0.55f, 1f)
                    : TextSub;
            }
            if (row.Delete != null)
            {
                row.Delete.gameObject.SetActive(!string.IsNullOrEmpty(d.Id));
            }
        }

        private void ClearModelListRows()
        {
            foreach (var row in _modelListRows)
            {
                ReleaseModelRowThumbnail(row);
                if (row.Background != null && row.Background.transform.parent != null)
                {
                    var old = row.Background.transform.parent.gameObject;
                    old.SetActive(false);
                    Destroy(old);
                }
            }

            _modelListRows.Clear();
            _thumbPrepareQueue.Clear();
            _thumbPrepareQueued.Clear();
        }

        private void UpdateModelListScrollbar()
        {
            if (_modelListScroll == null || _modelListScrollbar == null)
            {
                return;
            }

            var viewport = _modelListScroll.viewport;
            var content = _modelListScroll.content;
            var viewportHeight = viewport != null ? viewport.rect.height : 0f;
            var contentHeight = content != null ? content.rect.height : 0f;
            var visible = _modelListRoot != null && _modelListRoot.gameObject.activeSelf;
            var scrollable = visible && viewportHeight > 0f && contentHeight > viewportHeight + 0.5f;
            _modelListScrollbar.SetActive(scrollable);
            var bar = _modelListScroll.verticalScrollbar;
            if (bar != null && scrollable)
            {
                bar.size = Mathf.Clamp01(viewportHeight / contentHeight);
                bar.value = _modelListScroll.verticalNormalizedPosition;
            }
        }

        private void AddModelListRow(string id, string displayName, string info, bool valid,
            bool active, bool running)
        {
            var row = CreateRect(_modelListContent, "Model_" + (string.IsNullOrEmpty(id) ? "builtin" : id));
            row.gameObject.AddComponent<LayoutElement>().preferredHeight = 150f;
            var background = CreateImage(row, "Background", UiSprites.RoundedRect(22, 2));
            Stretch(background.rectTransform, 0f, 0f, 0f, 0f);
            background.color = active
                ? new Color(0.20f, 0.45f, 0.78f, 0.55f)
                : new Color(1f, 1f, 1f, 0.10f);
            background.raycastTarget = true;
            var select = background.gameObject.AddComponent<Button>();
            select.targetGraphic = background;
            select.onClick.AddListener(() => SelectModel(id));

            var thumb = CreateImage(background.transform, "Thumb",
                UiSprites.RoundedRect(18, 2));
            var thumbRect = thumb.rectTransform;
            thumbRect.anchorMin = new Vector2(0f, 0.5f);
            thumbRect.anchorMax = new Vector2(0f, 0.5f);
            thumbRect.pivot = new Vector2(0f, 0.5f);
            thumbRect.sizeDelta = new Vector2(104f, 104f);
            thumbRect.anchoredPosition = new Vector2(18f, 0f);
            thumb.color = new Color(0.42f, 0.60f, 0.82f, 0.85f);
            thumb.preserveAspect = true;
            var placeholder = CreateText(thumb.transform, "Placeholder", "皮", 40, TextMain,
                TextAnchor.MiddleCenter);
            Stretch(placeholder.rectTransform, 0f, 0f, 0f, 0f);

            var entry = !string.IsNullOrEmpty(id) ? _modelLibrary.Get(id) : null;

            var name = CreateText(background.transform, "Name", displayName, 28, TextMain,
                TextAnchor.UpperLeft);
            name.rectTransform.anchorMin = new Vector2(0f, 1f);
            name.rectTransform.anchorMax = new Vector2(1f, 1f);
            name.rectTransform.pivot = new Vector2(0f, 1f);
            name.rectTransform.sizeDelta = new Vector2(-320f, 34f);
            name.rectTransform.anchoredPosition = new Vector2(140f, -18f);

            var detail = CreateText(background.transform, "Info", info, 22, TextSub,
                TextAnchor.UpperLeft);
            detail.rectTransform.anchorMin = new Vector2(0f, 0f);
            detail.rectTransform.anchorMax = new Vector2(1f, 0f);
            detail.rectTransform.pivot = new Vector2(0f, 0f);
            detail.rectTransform.sizeDelta = new Vector2(-320f, 42f);
            detail.rectTransform.anchoredPosition = new Vector2(140f, 20f);

            var failed = !string.IsNullOrEmpty(_switchErrorId) && _switchErrorId == id;
            var statusText = !valid ? "无效"
                : failed ? "加载失败"
                    : string.IsNullOrEmpty(id)
                        ? (running ? "内置（运行中）" : "内置（未运行）")
                        : (active
                            ? (running ? "已选（运行中）" : "已选（未加载）")
                            : "待加载");
            var status = CreateText(background.transform, "Status",
                statusText, 22,
                !valid ? new Color(1f, 0.55f, 0.55f, 1f) : TextSub,
                TextAnchor.MiddleRight);
            status.rectTransform.anchorMin = new Vector2(1f, 1f);
            status.rectTransform.anchorMax = new Vector2(1f, 1f);
            status.rectTransform.pivot = new Vector2(1f, 1f);
            status.rectTransform.sizeDelta = new Vector2(160f, 34f);
            status.rectTransform.anchoredPosition = new Vector2(-160f, -18f);

            var delete = CreateButton(background.transform, "Delete", "删除", 24,
                new Color(0.42f, 0.16f, 0.16f, 0.85f));
            var deleteRect = delete.GetComponent<RectTransform>();
            deleteRect.anchorMin = new Vector2(1f, 0.5f);
            deleteRect.anchorMax = new Vector2(1f, 0.5f);
            deleteRect.pivot = new Vector2(1f, 0.5f);
            deleteRect.sizeDelta = new Vector2(130f, 66f);
            deleteRect.anchoredPosition = new Vector2(-20f, 0f);
            delete.gameObject.SetActive(!string.IsNullOrEmpty(id));
            delete.onClick.AddListener(() => RequestDeleteModel(id));

            var rowData = new ModelListRow
            {
                Id = id,
                Root = row.gameObject,
                Background = background,
                Thumb = thumb,
                Placeholder = placeholder,
                Name = name,
                Info = detail,
                Status = status,
                Select = select,
                Delete = delete
            };
            rowData.ThumbState = entry != null && entry.IsValid ? "pending" : "none";
            _modelListRows.Add(rowData);
            if (entry != null && entry.IsValid) QueueThumbnailPrepare(rowData);
        }

        private string ThumbCacheRoot
        {
            get
            {
                if (string.IsNullOrEmpty(_thumbCacheRoot))
                {
                    _thumbCacheRoot = ModelThumbnailCache.CacheRoot(Application.persistentDataPath);
                    try
                    {
                        if (!Directory.Exists(_thumbCacheRoot)) Directory.CreateDirectory(_thumbCacheRoot);
                    }
                    catch (Exception)
                    {
                        // 目录创建失败时后续生成会回退占位
                    }
                }

                return _thumbCacheRoot;
            }
        }

        private static bool UseThumbnailWorker
        {
            get
            {
#if UNITY_ANDROID && !UNITY_EDITOR
                return true;
#else
                return false;
#endif
            }
        }

        private void QueueThumbnailPrepare(ModelListRow row)
        {
            if (row == null || row.Root == null || string.IsNullOrEmpty(row.Id)) return;
            if (_thumbPrepareQueued.Add(row)) _thumbPrepareQueue.Enqueue(row);
        }

        private void ProcessThumbnailPrepareStep()
        {
            if (_thumbPrepareQueue.Count == 0) return;
            var row = _thumbPrepareQueue.Dequeue();
            _thumbPrepareQueued.Remove(row);
            if (row == null || row.Root == null || _modelLibrary == null) return;
            if (!_modelListRows.Contains(row)) return;
            var entry = _modelLibrary.Get(row.Id);
            if (entry != null && entry.IsValid) PrepareModelRowThumbnail(row, entry);
        }

        private void PrepareModelRowThumbnail(ModelListRow row, ModelLibraryEntry entry)
        {
            if (row == null || row.Thumb == null || row.Placeholder == null
                || entry == null || !entry.IsValid)
            {
                return;
            }

            string key;
            string sourcePath;
            string relative;
            string error;
            if (!ModelThumbnailCache.TryGetKey(entry, out key, out sourcePath, out relative, out error))
            {
                if (row.ThumbState == "loaded") ReleaseModelRowThumbnail(row);
                row.ThumbState = "none";
                return;
            }

            if (row.ThumbState == "loaded" && row.ThumbKey == key)
            {
                return;
            }
            if (row.ThumbState == "loading" && row.ThumbKey == key)
            {
                return;
            }

            if (row.ThumbState == "loaded" || row.ThumbSprite != null)
            {
                ReleaseModelRowThumbnail(row);
            }
            if (Application.isPlaying)
            {
                row.Thumb.color = new Color(0.42f, 0.60f, 0.82f, 0.85f);
                row.Placeholder.gameObject.SetActive(true);
            }

            row.ThumbKey = key;
            var fileName = ModelThumbnailCache.CacheFileName(entry.Id, key);
            var cachePath = Path.Combine(ThumbCacheRoot, fileName);
            if (File.Exists(cachePath))
            {
                try
                {
                    if (new FileInfo(cachePath).Length > 0)
                    {
                        row.ThumbState = "loading";
                        QueueThumbnailLoad(entry.Id, key, cachePath);
                        return;
                    }
                }
                catch (Exception)
                {
                    // 缓存文件读不到就删掉重建
                }

                ModelThumbnailCache.DeleteCacheFile(cachePath);
            }

            row.ThumbState = "placeholder";
            QueueThumbnailGeneration(entry, key, sourcePath);
        }

        private void QueueAllModelListThumbnailPrep()
        {
            if (!_modelListOpen || _modelLibrary == null) return;
            foreach (var row in _modelListRows)
            {
                if (row != null && row.Root != null && !string.IsNullOrEmpty(row.Id))
                {
                    QueueThumbnailPrepare(row);
                }
            }
        }

        private void QueueThumbnailLoad(string id, string key, string cachePath)
        {
            if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(cachePath))
            {
                return;
            }

            ThumbTextureEntry cached;
            if (_thumbTextureCache.TryGetValue(key, out cached) && cached.Texture != null)
            {
                cached.LastUse = ++_thumbAccessCounter;
                BindThumbnailToRows(key, cached.Texture);
                return;
            }

            if (!_thumbQueuedKeys.Add(key))
            {
                return;
            }

            _thumbQueue.Enqueue(new ThumbRequest
            {
                Id = id,
                Key = key,
                CachePath = cachePath
            });
        }

        private void BindThumbnailToRows(string key, Texture2D texture)
        {
            if (texture == null || string.IsNullOrEmpty(key))
            {
                return;
            }

            foreach (var row in _modelListRows)
            {
                if (row != null && row.Root != null && row.ThumbKey == key)
                {
                    BindRowThumbnail(row, key, texture);
                }
            }
        }

        private void BindRowThumbnail(ModelListRow row, string key, Texture2D texture)
        {
            if (row == null || row.Thumb == null || texture == null)
            {
                return;
            }

            if (row.ThumbState == "loaded" && row.ThumbKey == key)
            {
                return;
            }

            if (row.ThumbSprite != null)
            {
                DestroyThumbObject(row.ThumbSprite);
                row.ThumbSprite = null;
            }

            if (row.ThumbState == "loaded")
            {
                ReleaseThumbnailRef(row.ThumbKey);
            }

            var entry = GetOrAddThumbEntry(key, row.Id, texture);
            entry.Refs++;
            row.ThumbKey = key;
            row.ThumbSprite = Sprite.Create(texture,
                new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f));
            row.Thumb.sprite = row.ThumbSprite;
            row.Thumb.color = Color.white;
            if (row.Placeholder != null) row.Placeholder.gameObject.SetActive(false);
            row.ThumbState = "loaded";
        }

        private ThumbTextureEntry GetOrAddThumbEntry(string key, string id, Texture2D texture)
        {
            ThumbTextureEntry entry;
            if (_thumbTextureCache.TryGetValue(key, out entry) && entry.Texture != null)
            {
                entry.LastUse = ++_thumbAccessCounter;
                return entry;
            }

            entry = new ThumbTextureEntry
            {
                Key = key,
                Id = id,
                Texture = texture,
                Refs = 0,
                LastUse = ++_thumbAccessCounter
            };
            _thumbTextureCache[key] = entry;
            return entry;
        }

        private void ReleaseThumbnailRef(string key)
        {
            if (string.IsNullOrEmpty(key)) return;
            ThumbTextureEntry entry;
            if (_thumbTextureCache.TryGetValue(key, out entry) && entry != null)
            {
                if (entry.Refs > 0) entry.Refs--;
            }
            TrimThumbTextureCache();
        }

        private void TrimThumbTextureCache()
        {
            while (_thumbTextureCache.Count > ThumbTextureCacheLimit)
            {
                string oldestKey = null;
                ThumbTextureEntry oldest = null;
                foreach (var pair in _thumbTextureCache)
                {
                    if (pair.Value == null) continue;
                    if (oldest == null
                        || (oldest.Refs > 0 && pair.Value.Refs == 0)
                        || (oldest.Refs == pair.Value.Refs && pair.Value.LastUse < oldest.LastUse))
                    {
                        oldest = pair.Value;
                        oldestKey = pair.Key;
                    }
                }

                if (oldest == null || string.IsNullOrEmpty(oldestKey))
                {
                    break;
                }

                _thumbTextureCache.Remove(oldestKey);
                foreach (var row in _modelListRows)
                {
                    if (row == null || row.ThumbKey != oldestKey || row.ThumbState != "loaded")
                    {
                        continue;
                    }
                    if (row.ThumbSprite != null)
                    {
                        DestroyThumbObject(row.ThumbSprite);
                        row.ThumbSprite = null;
                    }
                    if (row.Thumb != null)
                    {
                        row.Thumb.sprite = null;
                        row.Thumb.color = new Color(0.42f, 0.60f, 0.82f, 0.85f);
                    }
                    if (row.Placeholder != null) row.Placeholder.gameObject.SetActive(true);
                    row.ThumbState = "placeholder";
                }
                if (oldest.Texture != null)
                {
                    DestroyThumbObject(oldest.Texture);
                    oldest.Texture = null;
                }
            }
        }

        private void DestroyThumbObject(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
        }

        private void ReleaseModelRowThumbnail(ModelListRow row)
        {
            if (row == null) return;
            if (row.ThumbSprite != null)
            {
                DestroyThumbObject(row.ThumbSprite);
                row.ThumbSprite = null;
            }

            if (row.ThumbState == "loaded")
            {
                ReleaseThumbnailRef(row.ThumbKey);
            }

            if (row.Thumb != null)
            {
                row.Thumb.sprite = null;
                row.Thumb.color = new Color(0.42f, 0.60f, 0.82f, 0.85f);
            }
            if (row.Placeholder != null) row.Placeholder.gameObject.SetActive(true);
            row.ThumbState = "released";
            row.ThumbKey = string.Empty;
        }

        private void ClearThumbnailCaches()
        {
            foreach (var row in _modelListRows)
            {
                ReleaseModelRowThumbnail(row);
            }

            foreach (var pair in _thumbTextureCache)
            {
                if (pair.Value != null && pair.Value.Texture != null)
                {
                    DestroyThumbObject(pair.Value.Texture);
                    pair.Value.Texture = null;
                }
            }

            _thumbTextureCache.Clear();
            _thumbQueuedKeys.Clear();
            _thumbQueue.Clear();
            _thumbPrepareQueue.Clear();
            _thumbPrepareQueued.Clear();
            _thumbGenPendingKeys.Clear();
            _androidThumbQueue.Clear();
            if (_androidThumbActive != null)
            {
                ModelThumbnailCache.CleanupJobFiles(_androidThumbActive.Job);
                _androidThumbActive = null;
            }
            _editorThumbJobs.Clear();
        }

        private void QueueThumbnailGeneration(ModelLibraryEntry entry)
        {
            if (entry == null || !entry.IsValid || string.IsNullOrEmpty(entry.Id)) return;
            string key;
            string sourcePath;
            string relative;
            string error;
            if (!ModelThumbnailCache.TryGetKey(entry, out key, out sourcePath, out relative, out error))
            {
                return;
            }
            QueueThumbnailGeneration(entry, key, sourcePath);
        }

        private void QueueThumbnailGeneration(ModelLibraryEntry entry, string key, string sourcePath)
        {
            if (entry == null || !entry.IsValid || string.IsNullOrEmpty(entry.Id))
            {
                return;
            }

            ModelThumbnailCache.ThumbnailJob job;
            string error;
            if (!ModelThumbnailCache.TryCreateJob(ThumbCacheRoot, entry, key, sourcePath, out job, out error))
            {
                return;
            }

            if (_thumbGenPendingKeys.Contains(job.Key))
            {
                return;
            }

            if (File.Exists(job.CachePath))
            {
                try
                {
                    if (new FileInfo(job.CachePath).Length > 0)
                    {
                        QueueThumbnailLoad(entry.Id, job.Key, job.CachePath);
                        return;
                    }
                }
                catch (Exception)
                {
                    // 读不到就继续重建
                }

                ModelThumbnailCache.DeleteCacheFile(job.CachePath);
            }

            _thumbGenPendingKeys.Add(job.Key);
            var wrapper = new ThumbGenJob { Entry = entry, Job = job };
            if (UseThumbnailWorker)
            {
                _androidThumbQueue.Enqueue(wrapper);
            }
            else
            {
                _editorThumbJobs.Enqueue(wrapper);
            }
        }

        private void InvalidateThumbnailCacheForModel(string id)
        {
            if (string.IsNullOrEmpty(id)) return;
            ModelThumbnailCache.InvalidateModel(ThumbCacheRoot, id);
            var remove = new List<string>();
            foreach (var pair in _thumbTextureCache)
            {
                if (pair.Value != null && pair.Value.Id == id && pair.Value.Refs == 0)
                {
                    remove.Add(pair.Key);
                }
            }

            foreach (var key in remove)
            {
                ThumbTextureEntry entry;
                if (_thumbTextureCache.TryGetValue(key, out entry))
                {
                    _thumbTextureCache.Remove(key);
                    if (entry.Texture != null)
                    {
                        DestroyThumbObject(entry.Texture);
                        entry.Texture = null;
                    }
                }
            }
        }

        private void EnsureThumbnailGeneratedForEntry(ModelLibraryEntry entry)
        {
            if (entry == null || !entry.IsValid) return;
            string key;
            string sourcePath;
            string relative;
            string error;
            if (!ModelThumbnailCache.TryGetKey(entry, out key, out sourcePath, out relative, out error))
            {
                return;
            }

            var cachePath = Path.Combine(ThumbCacheRoot,
                ModelThumbnailCache.CacheFileName(entry.Id, key));
            if (File.Exists(cachePath))
            {
                try
                {
                    if (new FileInfo(cachePath).Length > 0) return;
                }
                catch (Exception)
                {
                    // 读不到就重新生成
                }

                ModelThumbnailCache.DeleteCacheFile(cachePath);
            }

            QueueThumbnailGeneration(entry);
        }

        private void PollThumbnailGeneration()
        {
            if (UseThumbnailWorker)
            {
                if (_androidThumbActive != null)
                {
                    bool done;
                    bool ok;
                    string error;
                    ModelThumbnailCache.TryPollAndroidAsync(_androidThumbActive.Job, out done, out ok, out error);
                    var ms = (System.Diagnostics.Stopwatch.GetTimestamp() * 1000.0
                        / System.Diagnostics.Stopwatch.Frequency) - _androidThumbStartMs;
                    if (!done && ms > ThumbnailGenerationTimeoutMs)
                    {
                        done = true;
                        ok = false;
                        error = "缩略图生成超时";
                    }
                    if (done)
                    {
                        var active = _androidThumbActive;
                        _androidThumbActive = null;
                        ApplyThumbnailGenerationResult(new ThumbGenResult
                        {
                            Id = active.Entry != null ? active.Entry.Id : string.Empty,
                            Key = active.Job.Key,
                            CachePath = active.Job.CachePath,
                            Job = active.Job,
                            Ok = ok,
                            Error = error,
                            Ms = ms
                        });
                    }
                }

                if (_androidThumbActive == null && _androidThumbQueue.Count > 0)
                {
                    var job = _androidThumbQueue.Dequeue();
                    string startError;
                    _androidThumbStartMs = System.Diagnostics.Stopwatch.GetTimestamp() * 1000.0
                        / System.Diagnostics.Stopwatch.Frequency;
                    if (ModelThumbnailCache.StartAndroidAsync(job.Job, out startError))
                    {
                        _androidThumbActive = job;
                    }
                    else
                    {
                        ApplyThumbnailGenerationResult(new ThumbGenResult
                        {
                            Id = job.Entry != null ? job.Entry.Id : string.Empty,
                            Key = job.Job.Key,
                            CachePath = job.Job.CachePath,
                            Job = job.Job,
                            Ok = false,
                            Error = startError,
                            Ms = 0
                        });
                    }
                }
            }
            else if (_editorThumbJobs.Count > 0)
            {
                ProcessEditorThumbnailJob(_editorThumbJobs.Dequeue());
            }
        }

        private void ApplyThumbnailGenerationResult(ThumbGenResult result)
        {
            if (result == null) return;
            _thumbGenPendingKeys.Remove(result.Key);
            ModelLibraryEntry entry = _modelLibrary != null ? _modelLibrary.Get(result.Id) : null;
            if (!result.Ok)
            {
                Debug.LogWarning("[SettingsPanel] 缩略图生成失败 id=" + result.Id
                    + " ms=" + result.Ms.ToString("F1") + " reason=" + result.Error);
                if (!string.IsNullOrEmpty(result.CachePath))
                {
                    ModelThumbnailCache.DeleteCacheFile(result.CachePath);
                }
                if (result.Job != null)
                {
                    ModelThumbnailCache.CleanupJobFiles(result.Job);
                }
                MarkThumbnailRowsPlaceholder(result.Key);
                return;
            }

            Debug.Log("CI_UI_MODEL_LIST action=thumbgen id=" + result.Id
                + " ms=" + result.Ms.ToString("F1") + " ok=True");
            if (entry == null || !entry.IsValid || !Directory.Exists(entry.Directory))
            {
                ModelThumbnailCache.DeleteCacheFile(result.CachePath);
                return;
            }

            if (_modelListOpen && _modelListRows.Any(r => r != null && r.ThumbKey == result.Key))
            {
                QueueThumbnailLoad(result.Id, result.Key, result.CachePath);
            }
        }

        private void ProcessEditorThumbnailJob(ThumbGenJob job)
        {
            if (job == null || job.Job == null) return;
            var perf = System.Diagnostics.Stopwatch.StartNew();
            string error = string.Empty;
            var ok = false;
            Texture2D source = null;
            Texture2D small = null;
            RenderTexture rt = null;
            try
            {
                int width;
                int height;
                if (!ModelThumbnailCache.TryReadImageDimensions(job.Job.SourcePath, out width, out height))
                {
                    error = "读取源图尺寸失败";
                }
                else if (Math.Max(width, height) > 512)
                {
                    error = "编辑器跳过解码大图";
                }
                else
                {
                    var bytes = File.ReadAllBytes(job.Job.SourcePath);
                    source = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    if (!source.LoadImage(bytes))
                    {
                        error = "源图解码失败";
                    }
                    else
                    {
                        var scale = Mathf.Min(1f, (float)ModelThumbnailCache.ThumbMaxSize
                            / Mathf.Max(source.width, source.height));
                        var tw = Mathf.Max(1, Mathf.RoundToInt(source.width * scale));
                        var th = Mathf.Max(1, Mathf.RoundToInt(source.height * scale));
                        rt = RenderTexture.GetTemporary(tw, th, 0, RenderTextureFormat.ARGB32);
                        Graphics.Blit(source, rt);
                        var previous = RenderTexture.active;
                        RenderTexture.active = rt;
                        small = new Texture2D(tw, th, TextureFormat.RGBA32, false);
                        small.ReadPixels(new Rect(0, 0, tw, th), 0, 0);
                        small.Apply(false);
                        RenderTexture.active = previous;
                        var png = small.EncodeToPNG();
                        var tempDir = Path.GetDirectoryName(job.Job.TempPath);
                        if (!string.IsNullOrEmpty(tempDir)) Directory.CreateDirectory(tempDir);
                        File.WriteAllBytes(job.Job.TempPath, png);
                        ok = ModelThumbnailCache.CommitTemp(job.Job, out error);
                    }
                }
            }
            catch (Exception e)
            {
                error = e.GetType().Name + ": " + e.Message;
                ModelThumbnailCache.DeleteCacheFile(job.Job.TempPath);
            }
            finally
            {
                if (source != null) DestroyThumbObject(source);
                if (small != null) DestroyThumbObject(small);
                if (rt != null) RenderTexture.ReleaseTemporary(rt);
            }

            ApplyThumbnailGenerationResult(new ThumbGenResult
            {
                Id = job.Entry != null ? job.Entry.Id : string.Empty,
                Key = job.Job.Key,
                CachePath = job.Job.CachePath,
                Job = job.Job,
                Ok = ok,
                Error = error,
                Ms = perf.Elapsed.TotalMilliseconds
            });
        }

        private void LoadThumbnail(ThumbRequest request)
        {
            if (request == null || string.IsNullOrEmpty(request.Key))
            {
                return;
            }

            var perfThumb = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                ThumbTextureEntry cached;
                if (_thumbTextureCache.TryGetValue(request.Key, out cached) && cached.Texture != null)
                {
                    cached.LastUse = ++_thumbAccessCounter;
                    BindThumbnailToRows(request.Key, cached.Texture);
                    return;
                }

                var fileInfo = new FileInfo(request.CachePath);
                if (fileInfo.Length <= 0
                    || fileInfo.Length > ModelThumbnailCache.ThumbMaxCacheBytes)
                {
                    ModelThumbnailCache.DeleteCacheFile(request.CachePath);
                    Debug.LogWarning("[SettingsPanel] 缩略图缓存大小非法，已删除：" + request.Key
                        + " bytes=" + fileInfo.Length);
                    MarkThumbnailRowsPlaceholder(request.Key);
                    var sizeEntry = _modelLibrary != null ? _modelLibrary.Get(request.Id) : null;
                    if (sizeEntry != null && sizeEntry.IsValid)
                    {
                        QueueThumbnailGeneration(sizeEntry);
                    }
                    return;
                }

                var bytes = File.ReadAllBytes(request.CachePath);
                var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!texture.LoadImage(bytes))
                {
                    DestroyThumbObject(texture);
                    ModelThumbnailCache.DeleteCacheFile(request.CachePath);
                    Debug.LogWarning("[SettingsPanel] 缩略图缓存损坏，已删除：" + request.Key);
                    MarkThumbnailRowsPlaceholder(request.Key);
                    var failedEntry = _modelLibrary != null ? _modelLibrary.Get(request.Id) : null;
                    if (failedEntry != null && failedEntry.IsValid)
                    {
                        QueueThumbnailGeneration(failedEntry);
                    }
                    return;
                }

                if (texture.width <= 0 || texture.height <= 0
                    || texture.width > ModelThumbnailCache.ThumbMaxSize
                    || texture.height > ModelThumbnailCache.ThumbMaxSize)
                {
                    DestroyThumbObject(texture);
                    ModelThumbnailCache.DeleteCacheFile(request.CachePath);
                    Debug.LogWarning("[SettingsPanel] 缩略图缓存尺寸非法，已删除：" + request.Key);
                    MarkThumbnailRowsPlaceholder(request.Key);
                    var dimEntry = _modelLibrary != null ? _modelLibrary.Get(request.Id) : null;
                    if (dimEntry != null && dimEntry.IsValid)
                    {
                        QueueThumbnailGeneration(dimEntry);
                    }
                    return;
                }

                var entry = GetOrAddThumbEntry(request.Key, request.Id, texture);
                entry.LastUse = ++_thumbAccessCounter;
                BindThumbnailToRows(request.Key, texture);
                TrimThumbTextureCache();
                Debug.Log("CI_UI_MODEL_LIST action=thumb id=" + request.Id + " cached=False ms="
                    + perfThumb.Elapsed.TotalMilliseconds.ToString("F1") + " size="
                    + texture.width + "x" + texture.height + " bytes=" + bytes.Length);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[SettingsPanel] 缩略图读取失败：" + e.Message);
                MarkThumbnailRowsPlaceholder(request.Key);
            }
            finally
            {
                _thumbQueuedKeys.Remove(request.Key);
            }
        }

        private void MarkThumbnailRowsPlaceholder(string key)
        {
            foreach (var row in _modelListRows)
            {
                if (row != null && row.ThumbKey == key && row.ThumbState != "loaded")
                {
                    row.ThumbState = "placeholder";
                }
            }
        }

        public void UseModelRootForTest(string modelsRoot, PetSettings settings, Action persist)
        {
            _modelLibrary = new ModelLibrary(modelsRoot, settings, persist);
            _modelListBuilt = false;
            _modelListSignature = string.Empty;
            _libraryMutationVersion++;
            _skipModelHostSwitchForTest = true;
        }

        public void ResetModelLibraryForTest()
        {
            _modelLibrary = null;
            _modelListBuilt = false;
            _modelListSignature = string.Empty;
            _libraryMutationVersion++;
            ClearThumbnailCaches();
        }

        public bool ClickPifuButton(string label)
        {
            var button = label == "导入皮套" ? _importButton : _listButton;
            if (button == null) return false;
            button.onClick.Invoke();
            return true;
        }

        public bool ClickModelRowForTest(string id)
        {
            foreach (var row in _modelListRows)
            {
                if (row.Id == id && row.Select != null)
                {
                    row.Select.onClick.Invoke();
                    return true;
                }
            }
            return false;
        }

        public bool ClickModelDeleteForTest(string id)
        {
            foreach (var row in _modelListRows)
            {
                if (row.Id == id && row.Delete != null)
                {
                    row.Delete.onClick.Invoke();
                    return true;
                }
            }
            return false;
        }

        public bool ConfirmModelDeleteForTest()
        {
            if (_modelDeleteConfirm == null) return false;
            foreach (var button in _modelDeleteConfirm.GetComponentsInChildren<Button>(true))
            {
                var text = button.GetComponentInChildren<Text>();
                if (text != null && text.text == "删除")
                {
                    button.onClick.Invoke();
                    return true;
                }
            }
            return false;
        }

        public bool ModelListOpenForTest => _modelListOpen;
        public int ModelRowCountForTest => _modelListRows.Count;
        public ScrollRect ModelListScrollForTest => _modelListScroll;
        public Scrollbar ModelListScrollbarForTest => _modelListScroll != null ? _modelListScroll.verticalScrollbar : null;
        public GameObject ModelListScrollbarObjectForTest => _modelListScrollbar;
        public GameObject PopupScrollbarObjectForTest => _popupScrollbar;
        public GameObject PanelScrollbarObjectForTest => _panelScrollbar;
        public bool PopupScrollVisibleForTest => _popupScroll != null && _popupScroll.gameObject.activeSelf;
        public RectTransform ModelListContentViewportForTest => _modelListScroll != null ? _modelListScroll.viewport : null;

        private void SelectModel(string id)
        {
            EnsureModelLibrary();
            if (_switching || Time.unscaledTime < _switchCooldownUntil)
            {
                Debug.Log("CI_UI_SWITCH id=" + id + " ignored=True");
                return;
            }

            var entry = _modelLibrary.Get(id);
            if (entry == null || !entry.IsValid)
            {
                return;
            }

            var host = FindModelHost();
            if (Application.isPlaying && !_skipModelHostSwitchForTest && host != null)
            {
                StartCoroutine(ManualSwitchRoutine(id, false,
                    System.Diagnostics.Stopwatch.StartNew()));
                return;
            }

            var perfSwitch = System.Diagnostics.Stopwatch.StartNew();
            string detail;
            var ok = PerformModelSwitch(id, false, out detail);
            if (!ok)
            {
                ShowSwitchErrorCard(detail);
            }
            Debug.Log("CI_UI_SWITCH id=" + id + " ok=" + (ok ? "True" : "False")
                + " total=" + perfSwitch.Elapsed.TotalMilliseconds.ToString("F1")
                + (ok ? string.Empty : " detail=" + detail));
        }

        private IEnumerator ManualSwitchRoutine(string id, bool failForTest,
            System.Diagnostics.Stopwatch perfSwitch)
        {
            if (_switching)
            {
                yield break;
            }

            _switching = true;
            _switchErrorId = string.Empty;
            _switchError = string.Empty;
            SetImportHint("正在切换中......");
            ShowSwitchOverlay();
            Canvas.ForceUpdateCanvases();
            yield return null;

            string detail;
            var ok = false;
            try
            {
                ok = PerformModelSwitch(id, failForTest, out detail);
            }
            catch (Exception e)
            {
                detail = e.GetType().Name + ": " + e.Message;
            }

            // 同步加载期间输入事件可能排队；多留一帧遮罩吞掉排队点击，再进入短暂冷却。
            yield return null;
            HideSwitchOverlay();
            _switching = false;
            _switchCooldownUntil = Application.isPlaying ? Time.unscaledTime + 0.5f : 0f;
            if (!ok)
            {
                ShowSwitchErrorCard(detail);
            }
            else if (IsOpen && !_modelUiRebuildPending && _modelUiDirty)
            {
                RefreshPifuInfo();
                RefreshEmptyState();
                _modelUiDirty = false;
            }

            Debug.Log("CI_UI_SWITCH id=" + id + " ok=" + (ok ? "True" : "False")
                + " total=" + perfSwitch.Elapsed.TotalMilliseconds.ToString("F1")
                + (ok ? string.Empty : " detail=" + detail));
        }

        private bool PerformModelSwitch(string id, bool failForTest, out string detail)
        {
            detail = string.Empty;
            EnsureModelLibrary();
            var previous = _modelLibrary.ActiveId;
            if (!_modelLibrary.SetActive(id))
            {
                detail = "模型无效";
                return false;
            }

            var host = FindModelHost();
            var hostSwitchFailed = false;
            if (failForTest)
            {
                hostSwitchFailed = true;
            }
            else if (!_skipModelHostSwitchForTest && host != null)
            {
                try
                {
                    hostSwitchFailed = !host.SwitchTo(id);
                }
                catch (Exception e)
                {
                    hostSwitchFailed = true;
                    detail = e.GetType().Name + ": " + e.Message;
                }
            }

            if (hostSwitchFailed)
            {
                if (string.IsNullOrEmpty(detail))
                {
                    detail = failForTest ? "切换失败（测试模拟）"
                        : (host != null && !string.IsNullOrEmpty(host.LastError)
                            ? host.LastError : "加载失败");
                }

                _switchErrorId = id;
                _switchError = detail;
                if (!string.IsNullOrEmpty(previous)) _modelLibrary.SetActive(previous);
                else _modelLibrary.SetActive(string.Empty);
                SetImportHint("加载失败：" + detail);
                if (IsOpen)
                {
                    RefreshPifuInfo();
                    RefreshModelList();
                    RefreshModelFeatureGating();
                    RefreshEmptyState();
                    if (!_modelListOpen && !string.IsNullOrEmpty(_selected)
                        && _popupRoot != null && _popupRoot.gameObject.activeSelf)
                    {
                        RefreshVisibleGroup(_selected);
                    }
                }
                return false;
            }

            _switchErrorId = string.Empty;
            _switchError = string.Empty;
            SetImportHint("已切换：" + (host != null ? host.CurrentDisplayName : "内置模型"));
            if (IsOpen)
            {
                if (_modelUiRebuildPending)
                {
                    _modelUiRebuildPending = false;
                    _modelUiDirty = false;
                    RebuildLayout();
                }
                else
                {
                    _modelUiDirty = false;
                    RefreshPifuInfo();
                    RefreshModelList();
                    RefreshModelFeatureGating();
                    RefreshEmptyState();
                    if (!_modelListOpen && !string.IsNullOrEmpty(_selected)
                        && _popupRoot != null && _popupRoot.gameObject.activeSelf)
                    {
                        RefreshVisibleGroup(_selected);
                    }
                }
            }

            return true;
        }

        private void EnsureSwitchOverlay()
        {
            if (_switchOverlay != null || _panelRoot == null) return;
            var overlayParent = _panelRoot.parent != null ? _panelRoot.parent : _panelRoot;
            var root = CreateRect(overlayParent, "SwitchOverlay");
            Stretch(root, 0f, 0f, 0f, 0f);
            var dim = CreateImage(root, "Dim", null);
            Stretch(dim.rectTransform, 0f, 0f, 0f, 0f);
            dim.color = new Color(0f, 0f, 0f, 0.55f);
            dim.raycastTarget = true;
            var text = CreateText(root, "Text", "正在切换中......", 32, TextMain, TextAnchor.MiddleCenter);
            Stretch(text.rectTransform, 40f, -40f, 40f, -40f);
            text.raycastTarget = false;
            _switchOverlay = root.gameObject;
            _switchOverlayText = text;
            _switchOverlay.SetActive(false);
        }

        private void ShowSwitchOverlay()
        {
            EnsureSwitchOverlay();
            if (_switchOverlay == null) return;
            if (_switchOverlayText != null) _switchOverlayText.text = "正在切换中......";
            _switchOverlay.SetActive(true);
            _switchOverlay.transform.SetAsLastSibling();
        }

        private void HideSwitchOverlay()
        {
            if (_switchOverlay != null) _switchOverlay.SetActive(false);
        }

        private void EnsureSwitchErrorCard()
        {
            if (_switchErrorCard != null || _panelRoot == null) return;
            var cardParent = _panelRoot.parent != null ? _panelRoot.parent : _panelRoot;
            var root = CreateRect(cardParent, "SwitchErrorCard");
            Stretch(root, 0f, 0f, 0f, 0f);
            var dim = CreateImage(root, "Dim", null);
            Stretch(dim.rectTransform, 0f, 0f, 0f, 0f);
            dim.color = new Color(0f, 0f, 0f, 0.55f);
            dim.raycastTarget = true;
            var card = CreateImage(root, "Card", UiSprites.RoundedRect(32, 2));
            card.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
            card.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            card.rectTransform.sizeDelta = new Vector2(640f, 300f);
            card.color = new Color(18f / 255f, 23f / 255f, 30f / 255f, 0.98f);
            card.raycastTarget = true;
            var text = CreateText(card.transform, "Text", string.Empty, 26, TextMain,
                TextAnchor.MiddleCenter);
            text.rectTransform.anchorMin = Vector2.zero;
            text.rectTransform.anchorMax = Vector2.one;
            text.rectTransform.offsetMin = new Vector2(30f, 100f);
            text.rectTransform.offsetMax = new Vector2(-30f, -30f);
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            text.raycastTarget = false;
            var button = CreateButton(card.transform, "Ok", "知道了", 26,
                new Color(0.20f, 0.45f, 0.78f, 0.95f));
            var buttonRect = button.GetComponent<RectTransform>();
            buttonRect.anchorMin = new Vector2(0f, 0f);
            buttonRect.anchorMax = new Vector2(1f, 0f);
            buttonRect.offsetMin = new Vector2(30f, 26f);
            buttonRect.offsetMax = new Vector2(-30f, 92f);
            button.onClick.AddListener(HideSwitchErrorCard);
            _switchErrorCard = root.gameObject;
            _switchErrorCardText = text;
            root.gameObject.SetActive(false);
        }

        private void ShowSwitchErrorCard(string detail)
        {
            ShowSwitchErrorCard(detail, "切换失败：");
        }

        private void ShowSwitchErrorCard(string detail, string prefix)
        {
            if (_panelRoot == null) return;
            EnsureSwitchErrorCard();
            if (_switchErrorCard == null) return;
            if (_switchErrorCardText != null)
            {
                _switchErrorCardText.text = (prefix ?? string.Empty)
                    + (string.IsNullOrEmpty(detail) ? "未知错误" : detail);
            }
            _switchErrorCard.SetActive(true);
            _switchErrorCard.transform.SetAsLastSibling();
        }

        private void HideSwitchErrorCard()
        {
            if (_switchErrorCard != null) _switchErrorCard.SetActive(false);
        }

        public bool SwitchOverlayVisibleForTest =>
            _switchOverlay != null && _switchOverlay.activeInHierarchy;

        public string SwitchOverlayTextForTest =>
            _switchOverlayText != null ? _switchOverlayText.text : string.Empty;

        public bool SwitchErrorCardVisibleForTest =>
            _switchErrorCard != null && _switchErrorCard.activeInHierarchy;

        public string SwitchErrorCardTextForTest =>
            _switchErrorCardText != null ? _switchErrorCardText.text : string.Empty;

        public bool IsSwitchingForTest => _switching;

        public void CloseSwitchErrorForTest()
        {
            HideSwitchErrorCard();
        }

        public IEnumerator ManualSwitchForTest(string id, bool failForTest = false)
        {
            if (_switching) return EmptyRoutineForTest();
            return ManualSwitchRoutine(id, failForTest,
                System.Diagnostics.Stopwatch.StartNew());
        }

        public int QualityReloadCountForTest => _qualityReloadCount;

        public IEnumerator QualitySwitchForTest(int quality, bool failForTest = false)
        {
            if (_switching || Time.unscaledTime < _switchCooldownUntil)
            {
                return EmptyRoutineForTest();
            }

            quality = Mathf.Clamp(quality, 0, 2);
            var settings = SettingsStore.Current;
            if (settings == null) return EmptyRoutineForTest();
            var oldQuality = settings.quality;
            var host = FindModelHost();
            var external = host != null && host.IsExternalLoaded && !string.IsNullOrEmpty(host.CurrentId);
            if (!external || oldQuality == quality)
            {
                ApplyQualityValue(quality);
                if (IsOpen)
                {
                    RefreshAll();
                    RefreshModelFeatureGating();
                }
                Debug.Log("CI_UI_QUALITY old=" + oldQuality + " new=" + quality
                    + " ok=True total=0.0 overlay=False reload=False");
                return EmptyRoutineForTest();
            }
            if (_internalReloadState != InternalReloadState.None)
            {
                return EmptyRoutineForTest();
            }
            return QualitySwitchRoutine(quality, oldQuality, failForTest,
                System.Diagnostics.Stopwatch.StartNew());
        }

        private static IEnumerator EmptyRoutineForTest()
        {
            yield break;
        }

        public string ThumbnailCacheRootForTest => ThumbCacheRoot;

        public int ThumbnailTextureCacheCountForTest => _thumbTextureCache.Count;

        public int ThumbnailLoadedRowCountForTest
        {
            get
            {
                var count = 0;
                foreach (var row in _modelListRows)
                {
                    if (row != null && row.ThumbState == "loaded" && row.ThumbSprite != null) count++;
                }

                return count;
            }
        }

        public bool ModelRowThumbnailLoadedForTest(string id)
        {
            foreach (var row in _modelListRows)
            {
                if (row != null && row.Id == id)
                {
                    return row.ThumbState == "loaded" && row.ThumbSprite != null
                        && row.Thumb != null && row.Thumb.sprite != null
                        && row.Placeholder != null && !row.Placeholder.gameObject.activeSelf;
                }
            }

            return false;
        }

        public string ModelRowThumbnailKeyForTest(string id)
        {
            foreach (var row in _modelListRows)
            {
                if (row != null && row.Id == id) return row.ThumbKey;
            }

            return string.Empty;
        }

        public bool ModelRowThumbnailPlaceholderForTest(string id)
        {
            foreach (var row in _modelListRows)
            {
                if (row != null && row.Id == id)
                {
                    return row.ThumbSprite == null
                        && row.Placeholder != null && row.Placeholder.gameObject.activeSelf;
                }
            }

            return false;
        }

        public int RebuildCountForTest => _rebuildCount;

        public bool ModelUiDirtyForTest => _modelUiDirty;

        public bool ModelUiRebuildPendingForTest => _modelUiRebuildPending;

        public bool RefreshModelLibraryNowForTest()
        {
            EnsureModelLibrary();
            _modelLibrary.Refresh();
            _libraryMutationVersion++;
            _modelListSignature = string.Empty;
            if (_modelListOpen)
            {
                RefreshModelList(true);
                QueueAllModelListThumbnailPrep();
            }
            return true;
        }

        public bool PumpThumbnailForTest()
        {
            ProcessThumbnailPrepareStep();
            PollThumbnailGeneration();
            if (_thumbQueue.Count > 0)
            {
                LoadThumbnail(_thumbQueue.Dequeue());
            }
            return true;
        }

        private ModelHost FindModelHost()
        {
            if (_modelHost == null) _modelHost = FindObjectOfType<ModelHost>();
            return _modelHost;
        }

        private void RequestDeleteModel(string id)
        {
            if (_switching || Time.unscaledTime < _switchCooldownUntil) return;
            if (string.IsNullOrEmpty(id)) return;
            _pendingDeleteId = id;
            ShowModelDeleteConfirm();
        }

        private void ShowModelDeleteConfirm()
        {
            if (_modelDeleteConfirm == null)
            {
                var root = CreateRect(_popupRoot, "DeleteConfirm");
                Stretch(root, 0f, 0f, 0f, 0f);
                var dim = CreateImage(root, "Dim", null);
                Stretch(dim.rectTransform, 0f, 0f, 0f, 0f);
                dim.color = new Color(0f, 0f, 0f, 0.55f);
                dim.raycastTarget = false;
                dim.enabled = false;
                var card = CreateImage(root, "Card", UiSprites.RoundedRect(32, 2));
                card.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
                card.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
                card.rectTransform.sizeDelta = new Vector2(620f, 300f);
                card.color = new Color(18f / 255f, 23f / 255f, 30f / 255f, 0.98f);
                var text = CreateText(card.transform, "Text", "删除这个皮套？", 30, TextMain,
                    TextAnchor.MiddleCenter);
                Stretch(text.rectTransform, 20f, -20f, 80f, -20f);
                var cancel = CreateButton(card.transform, "Cancel", "取消", 26,
                    new Color(1f, 1f, 1f, 0.12f));
                var cancelRect = cancel.GetComponent<RectTransform>();
                cancelRect.anchorMin = new Vector2(0f, 0f);
                cancelRect.anchorMax = new Vector2(0.45f, 0f);
                cancelRect.offsetMin = new Vector2(20f, 20f);
                cancelRect.offsetMax = new Vector2(-8f, 86f);
                cancel.onClick.AddListener(CloseModelDeleteConfirm);
                var confirm = CreateButton(card.transform, "Confirm", "删除", 26,
                    new Color(0.55f, 0.18f, 0.18f, 0.95f));
                var confirmRect = confirm.GetComponent<RectTransform>();
                confirmRect.anchorMin = new Vector2(0.55f, 0f);
                confirmRect.anchorMax = new Vector2(1f, 0f);
                confirmRect.offsetMin = new Vector2(8f, 20f);
                confirmRect.offsetMax = new Vector2(-20f, 86f);
                confirm.onClick.AddListener(ConfirmDeleteModel);
                _modelDeleteConfirm = root.gameObject;
            }

            _modelDeleteConfirm.SetActive(true);
            _modelDeleteConfirm.transform.SetAsLastSibling();
        }

        private void CloseModelDeleteConfirm()
        {
            _pendingDeleteId = string.Empty;
            if (_modelDeleteConfirm != null) _modelDeleteConfirm.SetActive(false);
        }

        /// <summary>验收用：按真实删除确认路径执行。</summary>
        public void ConfirmDeleteForTest(string id)
        {
            _pendingDeleteId = id;
            EnsureModelLibrary();
            ConfirmDeleteModel();
        }

        private void ConfirmDeleteModel()
        {
            if (_switching) return;
            var id = _pendingDeleteId;
            if (!string.IsNullOrEmpty(id))
            {
                EnsureModelLibrary();
                var host = FindModelHost();
                if (host != null && host.CurrentId == id)
                {
                    if (!host.SwitchToBuiltIn())
                    {
                        SetImportHint("删除失败：切回内置失败，皮套未删除");
                        CloseModelDeleteConfirm();
                        RefreshPifuInfo();
                        RefreshModelList();
                        return;
                    }
                }

                var deleted = _modelLibrary.Delete(id);
                if (deleted)
                {
                    _libraryMutationVersion++;
                    _modelListSignature = string.Empty;
                    InvalidateThumbnailCacheForModel(id);
                }
                SetImportHint(deleted ? "已删除皮套" : "删除失败：目录被占用或没有权限");
            }

            CloseModelDeleteConfirm();
            RefreshPifuInfo();
            RefreshModelList();
            RefreshModelFeatureGating();
            RefreshEmptyState();
        }

        private Text CreateInfoLine(Transform parent, float x, float y)
        {
            var text = CreateText(parent, "Info", string.Empty, Layout.PifuInfoFont, TextMain,
                TextAnchor.UpperLeft);
            text.rectTransform.anchorMin = new Vector2(0f, 1f);
            text.rectTransform.anchorMax = new Vector2(1f, 1f);
            text.rectTransform.pivot = new Vector2(0f, 1f);
            text.rectTransform.sizeDelta = new Vector2(-48f, 36f);
            text.rectTransform.anchoredPosition = new Vector2(x, y);
            return text;
        }

        private void ImportModel()
        {
            if (_switching || Time.unscaledTime < _switchCooldownUntil) return;
            if (_importBusy)
            {
                _importCancelRequested = true;
                SetImportHint("取消中…");
                return;
            }

            ShowImportChoice();
        }

        private void StartPickFileImport()
        {
            if (_filePicker == null)
            {
                _filePicker = ModelFilePickerFactory.Create();
            }

            _zipFlowDone = false;
            AppendImportLog("ImportModel: picker=" + _filePicker.GetType().Name + " mode=file");
            SetImportHint("请选择模型压缩包（zip / rar / 7z，单卷未加密）");
            _filePicker.PickZip(OnZipPicked, OnZipPickerError, OnZipProgress);
        }

        private void StartPickFolderImport()
        {
            if (_filePicker == null)
            {
                _filePicker = ModelFilePickerFactory.Create();
            }

            _zipFlowDone = false;
            AppendImportLog("ImportModel: picker=" + _filePicker.GetType().Name + " mode=folder");
            SetImportHint("请选择已解压的模型文件夹（含 *.model3.json）");
            _filePicker.PickFolder(OnZipPicked, OnZipPickerError, OnZipProgress);
        }

        private void ShowImportChoice()
        {
            if (_importChoiceRoot == null)
            {
                BuildImportChoice();
            }

            if (_importChoiceRoot == null) return;
            _importChoiceRoot.SetActive(true);
            _importChoiceRoot.transform.SetAsLastSibling();
        }

        private void CloseImportChoice()
        {
            if (_importChoiceRoot != null) _importChoiceRoot.SetActive(false);
        }

        private void BuildImportChoice()
        {
            var parent = _popupRoot != null ? _popupRoot.parent as RectTransform : null;
            if (parent == null) return;
            var root = CreateRect(parent, "ImportChoice");
            Stretch(root, 0f, 0f, 0f, 0f);
            var dim = CreateImage(root, "Dim", null);
            Stretch(dim.rectTransform, 0f, 0f, 0f, 0f);
            dim.color = new Color(0f, 0f, 0f, 0.55f);
            dim.raycastTarget = true;
            var card = CreateImage(root, "Card", UiSprites.RoundedRect(32, 2));
            card.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
            card.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            card.rectTransform.sizeDelta = new Vector2(760f, 420f);
            card.color = new Color(18f / 255f, 23f / 255f, 30f / 255f, 0.98f);
            card.raycastTarget = true;
            var title = CreateText(card.transform, "Title", "导入皮套", 34, TextMain, TextAnchor.MiddleCenter);
            title.rectTransform.anchorMin = new Vector2(0f, 1f);
            title.rectTransform.anchorMax = new Vector2(1f, 1f);
            title.rectTransform.pivot = new Vector2(0.5f, 1f);
            title.rectTransform.sizeDelta = new Vector2(-40f, 64f);
            title.rectTransform.anchoredPosition = new Vector2(0f, -16f);
            var body = CreateText(card.transform, "Body",
                "压缩包：zip / rar / 7z（单卷、未加密）\n" +
                "文件夹：已解压的皮套文件夹（含 .model3.json）\n" +
                "不执行 exe；加密/分卷请先解压后用文件夹导入",
                26, TextSub, TextAnchor.MiddleCenter);
            body.rectTransform.anchorMin = new Vector2(0f, 0f);
            body.rectTransform.anchorMax = new Vector2(1f, 1f);
            body.rectTransform.offsetMin = new Vector2(28f, 100f);
            body.rectTransform.offsetMax = new Vector2(-28f, -86f);
            var file = CreateButton(card.transform, "PickFile", "选择压缩包", 26,
                new Color(0.20f, 0.45f, 0.78f, 0.95f));
            var fileRect = file.GetComponent<RectTransform>();
            fileRect.anchorMin = new Vector2(0f, 0f);
            fileRect.anchorMax = new Vector2(0.32f, 0f);
            fileRect.offsetMin = new Vector2(20f, 22f);
            fileRect.offsetMax = new Vector2(-8f, 94f);
            file.onClick.AddListener(() => { CloseImportChoice(); StartPickFileImport(); });
            var folder = CreateButton(card.transform, "PickFolder", "选择文件夹", 26,
                new Color(0.20f, 0.45f, 0.78f, 0.80f));
            var folderRect = folder.GetComponent<RectTransform>();
            folderRect.anchorMin = new Vector2(0.34f, 0f);
            folderRect.anchorMax = new Vector2(0.66f, 0f);
            folderRect.offsetMin = new Vector2(8f, 22f);
            folderRect.offsetMax = new Vector2(-8f, 94f);
            folder.onClick.AddListener(() => { CloseImportChoice(); StartPickFolderImport(); });
            var cancel = CreateButton(card.transform, "Cancel", "取消", 26,
                new Color(1f, 1f, 1f, 0.12f));
            var cancelRect = cancel.GetComponent<RectTransform>();
            cancelRect.anchorMin = new Vector2(0.68f, 0f);
            cancelRect.anchorMax = new Vector2(1f, 0f);
            cancelRect.offsetMin = new Vector2(8f, 22f);
            cancelRect.offsetMax = new Vector2(-20f, 94f);
            cancel.onClick.AddListener(CloseImportChoice);
            _importChoiceRoot = root.gameObject;
            _importChoiceRoot.SetActive(false);
        }

        public bool IsImportChoiceVisibleForTest => _importChoiceRoot != null && _importChoiceRoot.activeSelf;

        public string ImportChoiceTextForTest
        {
            get
            {
                if (_importChoiceRoot == null) return string.Empty;
                var parts = new List<string>();
                foreach (var text in _importChoiceRoot.GetComponentsInChildren<Text>(true))
                {
                    if (text != null && !string.IsNullOrEmpty(text.text)) parts.Add(text.text);
                }
                return string.Join(" | ", parts.ToArray());
            }
        }

        public bool ClickImportChoiceForTest(string label)
        {
            if (_importChoiceRoot == null || !_importChoiceRoot.activeSelf) return false;
            foreach (var button in _importChoiceRoot.GetComponentsInChildren<Button>(true))
            {
                var text = button.GetComponentInChildren<Text>(true);
                if (text != null && text.text == label)
                {
                    button.onClick.Invoke();
                    return true;
                }
            }
            return false;
        }

        private void StartImport(string path)
        {
            if (_importBusy)
            {
                AppendImportLog("StartImport ignored: busy");
                return;
            }

            _importBusy = true;
            _importProgress = 0f;
            _importCancelRequested = false;
            _importDone = false;
            _importResult = null;
            _importZipPath = path;
            if (_importButton != null)
            {
                var label = _importButton.GetComponentInChildren<Text>();
                if (label != null) label.text = "取消导入";
            }

            SetImportHint("校验中…");
            AppendImportLog("StartImport path=" + path);
            var modelsRoot = Path.Combine(Application.persistentDataPath, "models");
            _importThread = new Thread(() =>
            {
                try
                {
                    _importResult = ModelPackageExtractor.Import(path, modelsRoot, null,
                        progress => _importProgress = progress,
                        () => _importCancelRequested);
                }
                catch (Exception e)
                {
                    _importResult = new ImportResult
                    {
                        ok = false,
                        code = ImportErrorCode.ExtractFailed,
                        message = e.Message
                    };
                }
                finally
                {
                    _importDone = true;
                }
            });
            _importThread.IsBackground = true;
            _importThread.Start();
        }

        private void PollImport()
        {
            if (!_importBusy)
            {
                return;
            }

            if (!_importDone)
            {
                SetImportHint("导入中 " + Mathf.RoundToInt(_importProgress * 100f) + "%");
                return;
            }

            _importBusy = false;
            var result = _importResult;
            _importThread = null;
            if (_importButton != null)
            {
                var label = _importButton.GetComponentInChildren<Text>();
                if (label != null) label.text = "导入皮套";
            }

            DeleteImportCache();
            var wasEmpty = IsEmptyModelState();
            if (result != null && result.ok)
            {
                EnsureModelLibrary();
                _modelLibrary.Refresh();
                _libraryMutationVersion++;
                _modelListSignature = string.Empty;
                var importedId = result.package != null ? result.package.id : string.Empty;
                if (!string.IsNullOrEmpty(importedId))
                {
                    InvalidateThumbnailCacheForModel(importedId);
                    EnsureThumbnailGeneratedForEntry(_modelLibrary.Get(importedId));
                }
                SetImportHint("已导入：" + (result.package != null ? result.package.meta.displayName : "模型")
                    + "；请在列表中选择使用（不会自动切换）");
                AppendImportLog("Import ok id=" + (result.package != null ? result.package.id : "?"));
                RefreshPifuInfo();
                if (wasEmpty)
                {
                    if (!IsOpen) Open();
                    OpenModelList();
                }
                else if (_modelListOpen)
                {
                    RefreshModelList();
                }
            }
            else
            {
                SetImportHint("导入失败：" + (result != null
                    ? result.code + " · " + result.message : "未知错误"));
                AppendImportLog("Import fail " + (result != null ? result.code + " " + result.message : "?"));
                RefreshPifuInfo();
                if (_modelListOpen) RefreshModelList();
            }

            RefreshModelFeatureGating();
            RefreshEmptyState();
        }

        private void DeleteImportCache()
        {
            if (string.IsNullOrEmpty(_importZipPath))
            {
                return;
            }

            try
            {
                var cacheRoot = Path.Combine(Application.persistentDataPath, "cache");
                var full = Path.GetFullPath(_importZipPath);
                var fileName = Path.GetFileName(full);
                if (full.StartsWith(Path.GetFullPath(cacheRoot), StringComparison.OrdinalIgnoreCase)
                    || string.Equals(fileName, "import.zip", StringComparison.OrdinalIgnoreCase)
                    || fileName.StartsWith("import.", StringComparison.OrdinalIgnoreCase))
                {
                    if (Directory.Exists(full)) Directory.Delete(full, true);
                    else if (File.Exists(full)) File.Delete(full);
                    var parent = Path.GetDirectoryName(full);
                    var cachePrefix = Path.GetFullPath(cacheRoot).TrimEnd(
                        Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                    if (!string.IsNullOrEmpty(parent)
                        && parent.StartsWith(cachePrefix, StringComparison.OrdinalIgnoreCase)
                        && Path.GetFileName(parent).StartsWith("import-", StringComparison.OrdinalIgnoreCase)
                        && Directory.Exists(parent))
                    {
                        Directory.Delete(parent, true);
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[SettingsPanel] 清理导入缓存失败：" + e.Message);
            }
            finally
            {
                _importZipPath = string.Empty;
            }
        }

        private void OnZipPicked(string path)
        {
            _zipFlowDone = true;
            Debug.Log("CI_IMPORT picked=" + path + " folder=" + Directory.Exists(path));
            AppendImportLog("OnZipPicked path=" + path + " folder=" + Directory.Exists(path));
            if (string.IsNullOrEmpty(path))
            {
                SetImportHint("没有拿到文件路径");
                return;
            }

            StartImport(path);
        }

        private void OnZipPickerError(ModelPickerError code, string detail)
        {
            _zipFlowDone = true;
            Debug.Log("CI_IMPORT error=" + code + " detail=" + detail);
            AppendImportLog("OnZipError code=" + code + " detail=" + detail);
            SetImportHint(PickerErrorText(code, detail));
        }

        private static string PickerErrorText(ModelPickerError code, string detail)
        {
            switch (code)
            {
                case ModelPickerError.Cancelled:
                    return "已取消选择";
                case ModelPickerError.TooLarge:
                    return "选择失败：文件/文件夹超过 700MB 上限";
                case ModelPickerError.TooManyFiles:
                    return "选择失败：文件数超过上限（最多 2000 个）";
                case ModelPickerError.UnsafePath:
                    return "选择失败：文件夹路径或名称不安全";
                case ModelPickerError.NotZip:
                    return "选择失败：不支持的文件格式，请选择 zip / rar / 7z 或使用「导入文件夹」";
                default:
                    return "选择失败：" + code + (string.IsNullOrEmpty(detail) ? string.Empty : " · " + detail);
            }
        }

        private void OnZipProgress(float progress)
        {
            if (_zipFlowDone)
            {
                return;
            }

            SetImportHint("复制中 " + Mathf.RoundToInt(progress * 100f) + "%");
        }

        /// <summary>真机排查用：选包/校验流程写本地日志（persistentDataPath/import-debug.log）。</summary>
        private static void AppendImportLog(string text)
        {
            try
            {
                var path = Path.Combine(Application.persistentDataPath, "import-debug.log");
                File.AppendAllText(path, DateTime.Now.ToString("HH:mm:ss.fff") + " " + text + "\n");
            }
            catch (Exception)
            {
                // 日志失败不影响导入流程
            }
        }

        private void SetImportHint(string text)
        {
            _importHintIsStatus = true;
            if (_importHint != null)
            {
                _importHint.text = text;
            }
            RefreshEmptyState();
        }

        private void RescanModel()
        {
            StartBackgroundModelRefresh();
            RefreshPifuInfo();
            SettingsStore.Save();
        }

        private void RefreshPifuInfo()
        {
            EnsureModelLibrary();
            var model = _modelRoot != null ? _modelRoot.GetComponent<CubismModel>() : null;
            var parameterCount = model != null ? model.Parameters.Length : 0;
            var expressionCount = _expressions != null ? _expressions.Count : 0;
            var invalid = 0;
            long totalBytes = 0;
            foreach (var entry in _modelLibrary.Entries)
            {
                if (!entry.IsValid) invalid++;
                if (entry.Meta != null) totalBytes += entry.Meta.totalBytes;
            }

            var active = _modelLibrary.GetActive();
            var host = FindModelHost();
            var empty = IsEmptyModelState();
            if (_pifuCurrent != null)
            {
                if (empty)
                {
                    _pifuCurrent.text = "当前运行：无模型";
                }
                else
                {
                    var running = host != null && !string.IsNullOrEmpty(host.CurrentDisplayName)
                        ? host.CurrentDisplayName : "内置模型";
                    _pifuCurrent.text = "当前运行：" + running;
                }
            }

            if (_pifuCounts != null)
            {
                if (empty && _modelLibrary.Entries.Count == 0)
                {
                    _pifuCounts.text = "已导入：0 套";
                }
                else
                {
                    _pifuCounts.text = "已导入：" + _modelLibrary.Entries.Count + " 套"
                        + (invalid > 0 ? "（" + invalid + " 无效）" : string.Empty)
                        + " · 总 " + (totalBytes / (1024f * 1024f)).ToString("F1") + " MB";
                }
            }

            if (_pifuReady != null)
            {
                var runningExternal = host != null && !string.IsNullOrEmpty(host.CurrentId);
                if (empty)
                {
                    if (_modelLibrary.Entries.Count == 0)
                    {
                        _pifuReady.text = PifuEmptyHintText;
                    }
                    else if (!active.IsBuiltIn)
                    {
                        _pifuReady.text = "已选：" + active.DisplayName + "（未加载）";
                    }
                    else
                    {
                        _pifuReady.text = "请到皮套列表选择";
                    }
                }
                else if (active.IsBuiltIn)
                {
                    _pifuReady.text = runningExternal
                        ? "内置未运行"
                        : "表情 " + expressionCount + " · 参数 " + parameterCount;
                }
                else if (host != null && host.CurrentId == active.Id)
                {
                    _pifuReady.text = "已选：" + active.DisplayName;
                }
                else
                {
                    _pifuReady.text = "已选：" + active.DisplayName + "（未加载）";
                }

                _pifuReady.color = empty
                    ? TextSub
                    : new Color(0.49f, 0.85f, 0.55f, 1f);
            }

            if (_modelListOpen) RefreshModelList();
            RefreshModelFeatureGating();
            RefreshEmptyState();
        }

        private void EnsureModelLibrary()
        {
            if (_modelLibrary == null)
            {
                _modelLibrary = new ModelLibrary(
                    Path.Combine(Application.persistentDataPath, "models"),
                    () => SettingsStore.Current,
                    SettingsStore.Save);
                _modelListBuilt = false;
                _modelListSignature = string.Empty;
            }
        }

        private string CurrentBreathModelId()
        {
            var host = FindModelHost();
            return PetBreath.ResolveModelId(SettingsStore.Current,
                host != null ? host.CurrentId : string.Empty,
                _modelLibrary != null ? _modelLibrary.ActiveId : string.Empty);
        }

        private void StartBackgroundModelRefresh()
        {
            if (_modelRefreshInFlight)
            {
                return;
            }

            var modelsRoot = Path.Combine(Application.persistentDataPath, "models");
            _modelRefreshRequestVersion = _libraryMutationVersion;
            _modelRefreshInFlight = true;
            _modelRefreshDone = false;
            lock (_modelRefreshLock)
            {
                _modelRefreshScanned = null;
                _modelRefreshError = null;
            }

            _modelRefreshThread = new Thread(() =>
            {
                try
                {
                    var scanned = ModelLibrary.Scan(modelsRoot);
                    lock (_modelRefreshLock)
                    {
                        _modelRefreshScanned = scanned;
                        _modelRefreshError = null;
                    }
                }
                catch (Exception e)
                {
                    lock (_modelRefreshLock)
                    {
                        _modelRefreshScanned = null;
                        _modelRefreshError = e.GetType().Name + ": " + e.Message;
                    }
                }
                finally
                {
                    _modelRefreshDone = true;
                }
            });
            _modelRefreshThread.IsBackground = true;
            _modelRefreshThread.Priority = System.Threading.ThreadPriority.BelowNormal;
            _modelRefreshThread.Start();
        }

        private void PollModelLibraryRefresh()
        {
            if (!_modelRefreshInFlight || !_modelRefreshDone)
            {
                return;
            }

            List<ModelLibraryEntry> scanned;
            string error;
            lock (_modelRefreshLock)
            {
                scanned = _modelRefreshScanned;
                error = _modelRefreshError;
            }

            _modelRefreshInFlight = false;
            _modelRefreshDone = false;
            _modelRefreshThread = null;
            if (_modelRefreshRequestVersion != _libraryMutationVersion)
            {
                return;
            }

            if (!string.IsNullOrEmpty(error))
            {
                Debug.LogWarning("[SettingsPanel] 后台刷新模型库失败：" + error);
                return;
            }

            if (_modelLibrary == null || scanned == null || EntriesSame(_modelLibrary.Entries, scanned))
            {
                return;
            }

            _modelLibrary.ApplyScanResult(scanned);
            _libraryMutationVersion++;
            _modelListSignature = string.Empty;
            if (_modelListOpen && IsOpen && _modelListRoot != null)
            {
                RefreshModelList(true);
            }
        }

        private static bool EntriesSame(IReadOnlyList<ModelLibraryEntry> a, IReadOnlyList<ModelLibraryEntry> b)
        {
            if (a == null || b == null || a.Count != b.Count) return false;
            for (var i = 0; i < a.Count; i++)
            {
                var x = a[i];
                var y = b[i];
                if (x == null || y == null
                    || x.Id != y.Id || x.Directory != y.Directory || x.DisplayName != y.DisplayName
                    || x.IsValid != y.IsValid || x.InvalidReason != y.InvalidReason)
                {
                    return false;
                }

                var xm = x.Meta;
                var ym = y.Meta;
                if ((xm == null) != (ym == null)) return false;
                if (xm != null && (xm.model3 != ym.model3 || xm.thumbnail != ym.thumbnail
                    || xm.fileCount != ym.fileCount || xm.totalBytes != ym.totalBytes
                    || xm.importedAt != ym.importedAt || xm.displayName != ym.displayName))
                {
                    return false;
                }
            }

            return true;
        }

        private void CreateGroup(string name, string glyph)
        {
            var item = CreateRect(_circleContent, "Circle_" + name);
            item.sizeDelta = new Vector2(Layout.circleItemWidth, Layout.circleItemHeight);

            var circle = CreateImage(item, "Circle",
                UiSprites.RoundedRect(Mathf.RoundToInt(Layout.circleRadius), 2));
            circle.rectTransform.anchorMin = new Vector2(0.5f, 1f);
            circle.rectTransform.anchorMax = new Vector2(0.5f, 1f);
            circle.rectTransform.pivot = new Vector2(0.5f, 1f);
            circle.rectTransform.sizeDelta = new Vector2(Layout.circleSize, Layout.circleSize);
            circle.rectTransform.anchoredPosition = Vector2.zero;
            circle.color = CircleColor(false);
            circle.raycastTarget = true;

            var button = circle.gameObject.AddComponent<Button>();
            button.targetGraphic = circle;

            AddGlassShadow(circle, item, 100);
            AddGlassEmboss(circle, 100);

            var glyphText = CreateText(circle.transform, "Glyph", glyph, Layout.CircleGlyphFont,
                TitleBlue, TextAnchor.MiddleCenter);
            glyphText.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
            glyphText.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            glyphText.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            glyphText.rectTransform.sizeDelta = new Vector2(Layout.circleSize, Layout.circleSize);
            glyphText.rectTransform.anchoredPosition = new Vector2(Layout.circleGlyphX, -Layout.circleGlyphY);

            var label = CreateText(item, "Name", name, Layout.CircleLabelFont, TextMain,
                TextAnchor.MiddleCenter);
            label.rectTransform.anchorMin = new Vector2(0f, 0f);
            label.rectTransform.anchorMax = new Vector2(1f, 0f);
            label.rectTransform.pivot = new Vector2(0.5f, 1f);
            label.rectTransform.sizeDelta = new Vector2(0f, 60f);
            label.rectTransform.anchoredPosition = new Vector2(Layout.circleLabelX, Layout.circleLabelY);

            var captured = name;
            button.onClick.AddListener(() => SelectGroup(captured));

            _groups.Add(new GroupInfo { Name = name, Circle = circle });
        }

        private void BuildCirclePager()
        {
            var parent = _circleRowRoot != null ? _circleRowRoot : _panelRoot;
            var pager = CreateButton(parent, "CirclePager", "›", Layout.PagerFont,
                new Color(1f, 1f, 1f, 0.10f));
            var rect = pager.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(1f, 0.5f);
            rect.anchorMax = new Vector2(1f, 0.5f);
            rect.pivot = new Vector2(1f, 0.5f);
            rect.sizeDelta = new Vector2(Layout.pagerWidth, Layout.pagerHeight);
            rect.anchoredPosition = new Vector2(
                -Layout.pagerOffsetX + Layout.pagerPosX,
                Layout.pagerOffsetY + Layout.pagerPosY);
            var pagerText = pager.GetComponentInChildren<Text>();
            if (pagerText != null)
            {
                pagerText.rectTransform.anchoredPosition += new Vector2(0f, Layout.pagerGlyphOffsetY);
            }

            _pager = pager;
            pager.onClick.AddListener(NextCirclePage);
        }

        /// <summary>圆环一页放不下时才显示右侧「›」翻页按钮。</summary>
        private void UpdatePagerVisibility()
        {
            if (_pager == null || _circleScroll == null || _circleScroll.viewport == null
                || _circleScroll.content == null)
            {
                return;
            }

            LayoutRebuilder.ForceRebuildLayoutImmediate(_circleScroll.content);
            var fits = _circleScroll.content.rect.width <= _circleScroll.viewport.rect.width + 1f;
            _pager.gameObject.SetActive(!fits);
        }

        private void NextCirclePage()
        {
            if (_circleScroll == null || _circleContent == null)
            {
                return;
            }

            var viewport = _circleScroll.viewport.rect.width;
            var content = _circleContent.rect.width;
            if (content <= viewport + 1f)
            {
                return;
            }

            var pageSize = viewport / content;
            var next = _circleScroll.horizontalNormalizedPosition + pageSize;
            if (next > 0.999f)
            {
                next = 0f;
            }

            _circleScroll.horizontalNormalizedPosition = next;
        }

        // ------------------------------------------------------------------ 弹出卡片

        private void BuildPopup()
        {
            var canvas = _panelRoot.parent;
            _popupRoot = CreateRect(canvas, "GroupPopup");
            Stretch(_popupRoot, 0f, 0f, 0f, 0f);

            var dim = CreateImage(_popupRoot, "Dim", null);
            Stretch(dim.rectTransform, 0f, 0f, 0f, 0f);
            dim.color = new Color(0f, 0f, 0f, 0.45f);
            dim.raycastTarget = false;
            dim.enabled = false;

            var card = CreateImage(_popupRoot, "Card", UiSprites.RoundedRect(44, 2));
            _popupCard = card.rectTransform;
            _popupCard.anchorMin = new Vector2(0.5f, 0.5f);
            _popupCard.anchorMax = new Vector2(0.5f, 0.5f);
            _popupCard.pivot = new Vector2(0.5f, 0.5f);
            _popupCard.sizeDelta = new Vector2(Layout.popupWidth, 820f);
            _popupCard.anchoredPosition = new Vector2(Layout.popupOffsetX, Layout.popupOffsetY);
            card.color = new Color(14f / 255f, 20f / 255f, 28f / 255f, 0.995f);
            card.raycastTarget = true;

            var cardBorder = CreateImage(card.transform, "Border", UiSprites.RoundedOutline(44, 2));
            Stretch(cardBorder.rectTransform, 0f, 0f, 0f, 0f);
            cardBorder.color = Layout.glassStyle == 2
                ? new Color(1f, 1f, 1f, Layout.phoneRimAlpha)
                : new Color(110f / 255f, 170f / 255f, 255f / 255f, 0.34f);
            cardBorder.transform.SetAsFirstSibling();

            var cardFill = CreateImage(card.transform, "Fill", UiSprites.RoundedRect(42, 2));
            Stretch(cardFill.rectTransform, 3f, -3f, -3f, 3f);
            cardFill.color = Layout.glassStyle == 3
                ? new Color(18f / 255f, 25f / 255f, 35f / 255f, Layout.cardAlpha)
                : new Color(22f / 255f, 23f / 255f, 27f / 255f, Layout.cardAlpha);

            var cardSheen = CreateImage(card.transform, "GlassSheen", UiSprites.FrostedRect(42, 2));
            Stretch(cardSheen.rectTransform, 3f, -3f, -3f, 3f);
            cardSheen.color = Layout.glassStyle == 3
                ? new Color(160f / 255f, 200f / 255f, 255f / 255f, Layout.glassHighlightAlpha)
                : new Color(1f, 1f, 1f, Layout.glassHighlightAlpha);
            cardSheen.raycastTarget = false;

            // 标题栏：拖动整张卡片
            var titleBar = CreateRect(card.transform, "TitleBar");
            titleBar.anchorMin = new Vector2(0f, 1f);
            titleBar.anchorMax = new Vector2(1f, 1f);
            titleBar.pivot = new Vector2(0.5f, 1f);
            titleBar.sizeDelta = new Vector2(0f, Layout.popupTitleHeight);
            titleBar.anchoredPosition = Vector2.zero;

            var titleHit = CreateImage(titleBar, "Hit", null);
            Stretch(titleHit.rectTransform, 0f, 0f, 0f, 0f);
            titleHit.color = new Color(1f, 1f, 1f, 0.001f);
            titleHit.raycastTarget = true;

            var drag = titleBar.gameObject.AddComponent<WindowDrag>();
            drag.Configure(_popupCard, (RectTransform)_panelRoot.parent);

            _popupTitle = CreateText(titleBar, "Title", string.Empty, Layout.PopupTitleFont, TextMain,
                TextAnchor.MiddleLeft);
            _popupTitle.rectTransform.anchorMin = new Vector2(0f, 0f);
            _popupTitle.rectTransform.anchorMax = new Vector2(0f, 1f);
            _popupTitle.rectTransform.pivot = new Vector2(0f, 0.5f);
            _popupTitle.rectTransform.sizeDelta = new Vector2(600f, 0f);
            _popupTitle.rectTransform.anchoredPosition = new Vector2(36f, 0f);

            var close = CreateButton(titleBar, "CloseButton", "✕", 36, new Color(1f, 1f, 1f, 0.08f));
            var closeRect = close.GetComponent<RectTransform>();
            closeRect.anchorMin = new Vector2(1f, 0.5f);
            closeRect.anchorMax = new Vector2(1f, 0.5f);
            closeRect.pivot = new Vector2(1f, 0.5f);
            closeRect.sizeDelta = new Vector2(Layout.popupCloseSize, Layout.popupCloseSize);
            closeRect.anchoredPosition = new Vector2(-16f, 0f);
            close.onClick.AddListener(ClosePopup);

            var scrollGo = CreateRect(card.transform, "Scroll");
            Stretch(scrollGo, 18f, -18f, Layout.popupTitleHeight, 18f);

            _popupScroll = scrollGo.gameObject.AddComponent<ScrollRect>();
            _popupScroll.horizontal = false;
            _popupScroll.vertical = true;
            _popupScroll.movementType = ScrollRect.MovementType.Clamped;
            _popupScroll.scrollSensitivity = 40f;

            var viewport = CreateRect(scrollGo, "Viewport");
            Stretch(viewport, 0f, 0f, 0f, 0f);
            viewport.gameObject.AddComponent<RectMask2D>();
            AddViewportRaycast(viewport);

            _popupContent = CreateRect(viewport, "Content");
            _popupContent.anchorMin = new Vector2(0f, 1f);
            _popupContent.anchorMax = new Vector2(1f, 1f);
            _popupContent.pivot = new Vector2(0.5f, 1f);
            _popupContent.anchoredPosition = Vector2.zero;
            _popupContent.sizeDelta = Vector2.zero;

            var layout = _popupContent.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = Layout.popupSpacing;
            layout.childControlHeight = true;
            layout.childControlWidth = true;
            layout.childForceExpandHeight = false;
            layout.childForceExpandWidth = true;
            layout.childAlignment = TextAnchor.UpperCenter;
            layout.padding = new RectOffset((int)Layout.popupPadding, (int)Layout.popupPadding, 8, 16);

            var fitter = _popupContent.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            _popupScroll.viewport = viewport;
            _popupScroll.content = _popupContent;
            _popupScrollbar = AddVerticalScrollbar(_popupScroll, (RectTransform)card.transform,
                Layout.popupTitleHeight);

            // 右下角缩放把手
            var resize = CreateImage(card.transform, "ResizeHandle", UiSprites.RoundedRect(18, 2));
            resize.rectTransform.anchorMin = new Vector2(1f, 0f);
            resize.rectTransform.anchorMax = new Vector2(1f, 0f);
            resize.rectTransform.pivot = new Vector2(1f, 0f);
            resize.rectTransform.sizeDelta = new Vector2(64f, 64f);
            resize.rectTransform.anchoredPosition = new Vector2(-12f, 12f);
            resize.color = new Color(1f, 1f, 1f, 0.10f);
            resize.raycastTarget = true;

            var resizeControl = resize.gameObject.AddComponent<WindowResize>();
            resizeControl.Configure(_popupCard, 0.8f, 1.25f);

            var glyph = CreateText(resize.transform, "Glyph", "⤢", 26, TextSub, TextAnchor.MiddleCenter);
            Stretch(glyph.rectTransform, 0f, 0f, 0f, 0f);

            BuildGroupRows();
            BuildModelList();
            BuildExpressionPicker();
            BuildPresetWizardOverlay();

            _popupRoot.gameObject.SetActive(false);
        }

        private void BuildGroupRows()
        {
            BuildInteractionCard();
            BuildExpressionCard();
            BuildActionCard();
            BuildPresetCard();
            BuildIdleCard();
            BuildDisplayCard();
            RefreshModelFeatureGating();
        }

        private void OpenPopup()
        {
            if (_popupRoot == null)
            {
                return;
            }

            _popupRoot.gameObject.SetActive(true);
            _popupRoot.SetAsLastSibling();
            if (_modelListRoot != null) _modelListRoot.gameObject.SetActive(false);
            if (_modelListScrollbar != null) _modelListScrollbar.SetActive(false);
            if (_popupScroll != null) _popupScroll.gameObject.SetActive(true);
            if (_popupScrollbar != null) _popupScrollbar.SetActive(true);
            if (_panelScroll != null) _panelScroll.enabled = true;
            if (_panelScrollbar != null) _panelScrollbar.SetActive(true);
            _modelListOpen = false;

            // 卡片高度随内容收口；超过上限就在卡片内部滚动
            LayoutRebuilder.ForceRebuildLayoutImmediate(_popupContent);
            var height = Mathf.Clamp(_popupContent.rect.height + 140f,
                Layout.popupMinHeight, Layout.popupMaxHeight);
            _popupCard.sizeDelta = new Vector2(Layout.popupWidth, height);
            LayoutRebuilder.ForceRebuildLayoutImmediate(_popupCard);
            Canvas.ForceUpdateCanvases();

            if (_popupScroll != null)
            {
                _popupScroll.verticalNormalizedPosition = 1f;
            }
        }

        // ------------------------------------------------------------------ 各分组内容

        /// <summary>按当前模型真实能力门控：表情/动作各看自己的 Count，不写死内置或外部。</summary>
        private bool HasModelFeature(string group)
        {
            switch (group)
            {
                case "表情控制":
                    return _expressions != null && _expressions.Count > 0;
                case "互动":
                    // 戳/rua/口型/剧情不依赖 exp3；羁绊表情在无表情时只列「无」。
                    return true;
                case "动作控制":
                    return _idleMotion != null && _idleMotion.ActionCount > 0;
                case "待机动作":
                    return (_idleMotion != null && _idleMotion.ActionCount > 0)
                        || (_expressions != null && _expressions.Count > 0);
                default:
                    throw new ArgumentOutOfRangeException(nameof(group), group, "未配置能力门控的分组");
            }
        }

        public static bool ShouldShowModelFeatureRow(bool hasFeature, string selectedGroup,
            string rowGroup, bool gate)
        {
            return selectedGroup == rowGroup && (gate ? !hasFeature : hasFeature);
        }

        private void TrackModelRow(GameObject row, string group, bool gate)
        {
            if (row == null) return;
            _modelRowGroups[row] = group;
            if (gate) _modelGateRows.Add(row);
        }

        private GameObject AddModelGateRow(GroupInfo parent, string label, string value)
        {
            var text = AddInfoRow(parent, label, () => value);
            var row = text.transform.parent.gameObject;
            TrackModelRow(row, parent.Name, true);
            return row;
        }

        private void RefreshModelFeatureGating()
        {
            var empty = IsEmptyModelState();
            foreach (var entry in _modelRowGroups)
            {
                if (entry.Key == null)
                {
                    continue;
                }

                bool show;
                if (empty)
                {
                    show = false;
                }
                else
                {
                    var gate = _modelGateRows.Contains(entry.Key);
                    show = ShouldShowModelFeatureRow(
                        HasModelFeature(entry.Value), _selected, entry.Value, gate);
                }

                entry.Key.SetActive(show);
            }

            foreach (var entry in _emptyModelRowGroups)
            {
                if (entry.Key != null)
                {
                    entry.Key.SetActive(!empty && _selected == entry.Value);
                }
            }

            foreach (var entry in _emptyPlaceholderGroups)
            {
                if (entry.Key != null)
                {
                    entry.Key.SetActive(empty && _selected == entry.Value);
                }
            }

            var hasExpressions = _expressions != null && _expressions.Count > 0;
            foreach (var pair in _expressionRows)
            {
                if (pair.Key == null)
                {
                    continue;
                }

                string group;
                var inGroup = _modelRowGroups.TryGetValue(pair.Key, out group) && group == _selected;
                pair.Key.SetActive(!empty && inGroup && (pair.Value ? hasExpressions : !hasExpressions));
            }

            RefreshEmptyDisabledRows(empty);
            RefreshPresetCardState();
        }

        /// <summary>面板里 _interact 从未解析，导致「戳一戳」开关只改了存档、没同步到 PetInteract。</summary>
        private PetInteract FindInteract()
        {
            if (_interact == null)
            {
                _interact = FindObjectOfType<PetInteract>();
            }

            return _interact;
        }

        private void BuildInteractionCard()
        {
            var parent = FindGroup("互动");

            AddBondRow(parent);

            AddSwitchRow(parent, "戳一戳",
                () => SettingsStore.Current.pokeEnabled,
                value =>
                {
                    SettingsStore.Current.pokeEnabled = value;
                    var interact = FindInteract();
                    if (interact != null)
                    {
                        interact.InputEnabled = value;
                    }

                    if (!value)
                    {
                        CancelPokeFlash();
                    }
                });

            AddPokeExpressionRow(parent, "头部表情", false);
            AddPokeExpressionRow(parent, "身体表情", true);
            AddPokeExpressionPlaceholder(parent);

            AddSwitchRow(parent, "甩动会头晕",
                () => SettingsStore.Current.swingEnabled,
                value => SettingsStore.Current.swingEnabled = value);

            AddSwitchRow(parent, "随风摇摆",
                () => SettingsStore.Current.swayEnabled,
                value =>
                {
                    SettingsStore.Current.swayEnabled = value;
                    if (_idle != null)
                    {
                        _idle.SetSway(value);
                    }
                });

            var breathScaleRow = AddSliderRow(parent, "呼吸幅度", 10f, 150f,
                () => SettingsStore.Current.GetBreathScale(CurrentBreathModelId()) * 100f,
                value =>
                {
                    SettingsStore.Current.SetBreathScale(CurrentBreathModelId(), value / 100f);
                    _saveDirty = true;
                },
                "F0", "%");
            MarkEmptyDisabledRow(breathScaleRow);

            AddSliderRow(parent, "说话口型", 1.5f, 8f,
                () => SettingsStore.Current.mouthRate,
                value =>
                {
                    SettingsStore.Current.mouthRate = value;
                    if (_mouth != null)
                    {
                        _mouth.Rate = value;
                    }
                },
                "F1", " 次/秒");

            AddSwitchRow(parent, "固定说话时长",
                () => SettingsStore.Current.talkFixedOn,
                value =>
                {
                    SettingsStore.Current.talkFixedOn = value;
                    RefreshTalkFixedUi();
                });

            var talkFixedRow = AddSliderRow(parent, "说话时长", 0.5f, 5f,
                () => SettingsStore.Current.talkFixedSec,
                value =>
                {
                    SettingsStore.Current.talkFixedSec = Mathf.Clamp(value, 0.5f, 5f);
                    _saveDirty = true;
                },
                "F1", " 秒");
            _talkFixedSlider = talkFixedRow != null ? talkFixedRow.GetComponentInChildren<Slider>(true) : null;
            _talkFixedSliderGroup = talkFixedRow != null ? talkFixedRow.GetComponent<CanvasGroup>() : null;
            if (_talkFixedSliderGroup == null && talkFixedRow != null)
            {
                _talkFixedSliderGroup = talkFixedRow.AddComponent<CanvasGroup>();
            }
            _talkFixedSliderRouter = talkFixedRow != null
                ? talkFixedRow.GetComponentInChildren<SliderDragRouter>(true) : null;

            _bondExpressionRow = AddCycleRow(parent, "羁绊表情",
                () => SettingsStore.Current.bondExpr,
                value =>
                {
                    SettingsStore.Current.bondExpr = value;
                    SettingsStore.Save();
                });
            AddModelGateRow(parent, "羁绊表情", "当前皮套无表情");

            AddButtonRow(parent, ChatTexts.EntryButton, OpenChat, true);
            AddButtonRow(parent, InteractionProfileTexts.EntryButton, OpenProfileEditor, true);
            AddButtonRow(parent, "剧情", EnterStory, true);
            AddButtonRow(parent, MultiTexts.EntryButton, OpenMultiTheater, true);
            TrackGroupForEmptyModel(parent);
        }

        private void AddBondRow(GroupInfo parent)
        {
            var row = AddRow(parent, 190f);

            var label = CreateText(row, "Label", "羁绊", Layout.LabelFont, TextMain, TextAnchor.MiddleLeft);
            label.rectTransform.anchorMin = new Vector2(0f, 1f);
            label.rectTransform.anchorMax = new Vector2(0f, 1f);
            label.rectTransform.pivot = new Vector2(0f, 1f);
            label.rectTransform.sizeDelta = new Vector2(220f, 60f);
            label.rectTransform.anchoredPosition = new Vector2(24f, -8f);

            _bondValue = CreateText(row, "Value", string.Empty, Layout.ValueFont, AccentBlue,
                TextAnchor.MiddleRight);
            _bondValue.rectTransform.anchorMin = new Vector2(1f, 1f);
            _bondValue.rectTransform.anchorMax = new Vector2(1f, 1f);
            _bondValue.rectTransform.pivot = new Vector2(1f, 1f);
            _bondValue.rectTransform.sizeDelta = new Vector2(420f, 60f);
            _bondValue.rectTransform.anchoredPosition = new Vector2(-24f, -8f);

            var track = CreateImage(row, "BondBar", UiSprites.RoundedRect(10, 2));
            track.rectTransform.anchorMin = new Vector2(0f, 0f);
            track.rectTransform.anchorMax = new Vector2(1f, 0f);
            track.rectTransform.pivot = new Vector2(0.5f, 0f);
            track.rectTransform.sizeDelta = new Vector2(-48f, 18f);
            track.rectTransform.anchoredPosition = new Vector2(0f, 30f);
            track.color = new Color(1f, 1f, 1f, 0.14f);
            track.raycastTarget = false;

            _bondFill = CreateImage(track.transform, "Fill", UiSprites.RoundedRect(10, 2));
            _bondFill.rectTransform.anchorMin = new Vector2(0f, 0f);
            _bondFill.rectTransform.anchorMax = new Vector2(1f, 1f);
            _bondFill.rectTransform.offsetMin = Vector2.zero;
            _bondFill.rectTransform.offsetMax = Vector2.zero;
            _bondFill.color = new Color(1f, 0.56f, 0.75f, 0.9f);
            _bondFill.raycastTarget = false;

            RefreshBondUi();
        }

        private void RefreshBondUi()
        {
            if (_bondValue != null)
            {
                _bondValue.text = PetBond.Summary;
            }

            if (_bondFill != null)
            {
                var progress = PetBond.Progress01;
                _bondFill.rectTransform.anchorMax = new Vector2(progress, 1f);
                _bondFill.enabled = progress > 0.001f;
            }
        }

        private GameObject AddCycleRow(GroupInfo parent, string label, Func<string> get, Action<string> set)
        {
            var row = AddRow(parent, 132f);

            var text = CreateText(row, "Label", label, Layout.LabelFont, TextMain, TextAnchor.MiddleLeft);
            text.rectTransform.anchorMin = new Vector2(0f, 0.5f);
            text.rectTransform.anchorMax = new Vector2(0f, 0.5f);
            text.rectTransform.pivot = new Vector2(0f, 0.5f);
            text.rectTransform.sizeDelta = new Vector2(220f, 60f);
            text.rectTransform.anchoredPosition = new Vector2(24f, 0f);

            var value = CreateText(row, "Value", string.Empty, Layout.ValueFont, AccentBlue,
                TextAnchor.MiddleCenter);
            value.rectTransform.anchorMin = new Vector2(1f, 0.5f);
            value.rectTransform.anchorMax = new Vector2(1f, 0.5f);
            value.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            value.rectTransform.sizeDelta = new Vector2(160f, 60f);
            value.rectTransform.anchoredPosition = new Vector2(-183f, 0f);

            var options = BuildBondExpressionOptions();
            var index = Mathf.Max(0, Array.IndexOf(options, get()));

            void Refresh()
            {
                value.text = options[Mathf.Clamp(index, 0, options.Length - 1)];
            }

            var prev = CreateButton(row, "Prev", "‹", 32, new Color(1f, 1f, 1f, 0.12f));
            var prevRect = prev.GetComponent<RectTransform>();
            prevRect.anchorMin = new Vector2(1f, 0.5f);
            prevRect.anchorMax = new Vector2(1f, 0.5f);
            prevRect.pivot = new Vector2(1f, 0.5f);
            prevRect.sizeDelta = new Vector2(72f, 72f);
            prevRect.anchoredPosition = new Vector2(-270f, 0f);
            prev.onClick.AddListener(() =>
            {
                index = (index - 1 + options.Length) % options.Length;
                Refresh();
                set(options[index]);
            });

            var next = CreateButton(row, "Next", "›", 32, new Color(1f, 1f, 1f, 0.12f));
            var nextRect = next.GetComponent<RectTransform>();
            nextRect.anchorMin = new Vector2(1f, 0.5f);
            nextRect.anchorMax = new Vector2(1f, 0.5f);
            nextRect.pivot = new Vector2(1f, 0.5f);
            nextRect.sizeDelta = new Vector2(72f, 72f);
            nextRect.anchoredPosition = new Vector2(-24f, 0f);
            next.onClick.AddListener(() =>
            {
                index = (index + 1) % options.Length;
                Refresh();
                set(options[index]);
            });

            Refresh();
            TrackModelRow(row.gameObject, parent.Name, false);
            return row.gameObject;
        }

        private string[] BuildBondExpressionOptions()
        {
            var count = _expressions != null ? _expressions.Count : 0;
            var options = new string[count + 1];
            options[0] = PetBond.NoExpression;
            for (var i = 0; i < count; i++)
            {
                options[i + 1] = _expressions.NameAt(i);
            }

            return options;
        }

        private void BuildExpressionCard()
        {
            var parent = FindGroup("表情控制");

            var count = _expressions != null ? _expressions.Count : 0;
            var names = new string[count];
            for (var i = 0; i < count; i++)
            {
                names[i] = _expressions.NameAt(i);
            }

            _builtExpressionCount = count;
            AddAiLabelHintRow(parent, AiLabelKind.Expression);
            for (var i = 0; i < names.Length; i++)
            {
                AddExpressionRow(parent, names[i]);
            }

            AddModelGateRow(parent, "表情", "当前皮套无表情");

            // TODO(M4): 外部模型是否置灰笑容/视线/阴影，待真实表情能力接入后统一决定。
            AddSwitchRow(parent, "笑容", () => SettingsStore.Current.smileEnabled, on =>
            {
                CancelIdleSmileForUserEdit();
                var smileSettings = SettingsStore.Current;
                smileSettings.idleSmileUserDisabled = !on;
                smileSettings.smileEnabled = on;
                ApplySmile();
            });

            AddButtonRow(parent, "保存参数", SaveSmileParameters);

            if (!_smilePresetInitialized)
            {
                _smilePresetInitialized = true;
                _smilePresetIndex = CurrentSmilePresetIndex();
            }

            AddSegmentRow(parent, "笑容预设", SmilePresets.Names,
                () => _smilePresetIndex,
                index => ApplySmilePreset(SmilePresets.Names[index]));

            AddSliderRow(parent, "嘴角", -100f, 100f,
                () => SettingsStore.Current.smileMouth * 100f,
                value =>
                {
                    CancelIdleSmileForUserEdit();
                    SettingsStore.Current.idleSmileUserDisabled = false;
                    SettingsStore.Current.smileMouth = value / 100f;
                    SettingsStore.Current.smileEnabled = true;
                    ApplySmile();
                    SettingsStore.Save();
                },
                "F0", "%");

            AddSliderRow(parent, "眼睛  -100 睁 · 0 正常 · +100 闭", -100f, 100f,
                () => SettingsStore.Current.smileEyes * 100f,
                value =>
                {
                    CancelIdleSmileForUserEdit();
                    SettingsStore.Current.idleSmileUserDisabled = false;
                    SettingsStore.Current.smileEyes = value / 100f;
                    SettingsStore.Current.smileEnabled = true;
                    ApplySmile();
                    SettingsStore.Save();
                },
                "F0", "%");

            AddSliderRow(parent, "眉毛", -100f, 100f,
                () => SettingsStore.Current.smileBrow * 100f,
                value =>
                {
                    CancelIdleSmileForUserEdit();
                    SettingsStore.Current.idleSmileUserDisabled = false;
                    SettingsStore.Current.smileBrow = value / 100f;
                    SettingsStore.Current.smileEnabled = true;
                    ApplySmile();
                    SettingsStore.Save();
                },
                "F0", "%");

            AddSliderRow(parent, "视线强度", 10f, 100f,
                () => SettingsStore.Current.gazeGain * 100f,
                value => SettingsStore.Current.gazeGain = value / 100f,
                "F0", "%");

            AddSliderRow(parent, "头部跟随", 0f, 150f,
                () => SettingsStore.Current.headGain * 100f,
                value => SettingsStore.Current.headGain = value / 100f,
                "F0", "%");

            AddSliderRow(parent, "前倾阴影", 0f, 100f,
                () => SettingsStore.Current.shadowOpacity * 100f,
                value => SettingsStore.Current.shadowOpacity = value / 100f,
                "F0", "%");

            AddButtonRow(parent, "重置表情", () =>
            {
                EndIdlePresetForManualControl("resetExpr");
                _selectedExpression = string.Empty;
                SettingsStore.Current.manualExpressions.Clear();
                RefreshExpressionChips();

                if (_expressions != null)
                {
                    _expressions.ClearExpression();
                }

                SettingsStore.Save();
            });
            TrackGroupForEmptyModel(parent);
        }

        private void ApplySmile()
        {
            if (_expressions == null)
            {
                _expressions = FindObjectOfType<PetExpressions>();
            }
            if (_expressions == null)
            {
                return;
            }

            var s = SettingsStore.Current;
            _expressions.ConfigureSmile(s.smileEnabled, s.smileMouth, s.smileEyes, s.smileBrow);
        }

        private void CancelIdleSmileForUserEdit()
        {
            if (_idleActions == null) _idleActions = FindObjectOfType<PetIdleActions>();
            if (_idleActions != null) _idleActions.CancelIdleSmile();
        }

        private void BuildActionCard()
        {
            var parent = FindGroup("动作控制");
            _builtActionSignature = ActionSignature(_idleMotion);
            AddAiLabelHintRow(parent, AiLabelKind.Action);

            if (_idleMotion != null && _idleMotion.ActionCount > 0)
            {
                for (var i = 0; i < _idleMotion.ActionCount; i++)
                {
                    AddActionRow(parent, _idleMotion.ActionNameAt(i));
                }
            }
            AddModelGateRow(parent, "动作", "当前皮套无动作");
            TrackGroupForEmptyModel(parent);
        }

        private void AddActionRow(GroupInfo group, string name)
        {
            var watermark = AiLabelVocab.IsWatermark(CurrentAiLabelModelId(),
                AiLabelKind.Action, name);
            var row = AddRow(group, Layout.actionRowHeight + Layout.actionSpacing);
            TrackModelRow(row.gameObject, group.Name, false);
            var image = CreateImage(row, "Action_" + name, UiSprites.RoundedRect(22, 2));
            var imageRect = image.rectTransform;
            imageRect.anchorMin = Vector2.zero;
            imageRect.anchorMax = new Vector2(watermark ? 1f : AiLabelSplitAnchor, 1f);
            imageRect.offsetMin = new Vector2(AiLabelOuterMargin, Layout.actionSpacing);
            imageRect.offsetMax = new Vector2(watermark ? -AiLabelOuterMargin : -AiLabelGapHalf, 0f);
            image.raycastTarget = true;

            var button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;

            var label = CreateText(image.transform, "Label", name, Layout.ActionFont, TextMain,
                TextAnchor.MiddleLeft);
            label.rectTransform.anchorMin = Vector2.zero;
            label.rectTransform.anchorMax = Vector2.one;
            label.rectTransform.offsetMin = new Vector2(20f, 0f);
            label.rectTransform.offsetMax = new Vector2(watermark ? -90f : -54f, 0f);
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Truncate;
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 18;
            label.resizeTextMaxSize = Mathf.RoundToInt(Layout.ActionFont);

            var mark = CreateText(image.transform, "Mark", "●", 28, AccentBlue, TextAnchor.MiddleCenter);
            mark.rectTransform.anchorMin = new Vector2(1f, 0f);
            mark.rectTransform.anchorMax = new Vector2(1f, 1f);
            mark.rectTransform.pivot = new Vector2(1f, 0.5f);
            mark.rectTransform.sizeDelta = new Vector2(watermark ? 64f : 44f, 0f);
            mark.rectTransform.anchoredPosition = new Vector2(watermark ? -16f : -10f, 0f);

            var captured = name;
            button.onClick.AddListener(() => SelectAction(captured));

            _actionRows.Add(new ActionRow { Name = name, Background = image, Mark = mark });
            AttachAiLabelInput(row, AiLabelKind.Action, name, label);
            RefreshActionRows();
        }

        private sealed class ActionRow
        {
            public string Name;
            public Image Background;
            public Text Mark;
        }

        private readonly List<ActionRow> _actionRows = new List<ActionRow>();
        private readonly List<ExpressionChip> _expressionChips = new List<ExpressionChip>();
        private string _selectedExpression = string.Empty;
        private int _builtExpressionCount = -1;
        private string _builtActionSignature = "0";
        private bool _expressionRebuilt;

        private sealed class ExpressionChip
        {
            public string Name;
            public Image Background;
            public Text Label;
        }

        private RectTransform _pickerRoot;
        private RectTransform _pickerContent;
        private ScrollRect _pickerScroll;
        private readonly List<GameObject> _pickerRows = new List<GameObject>();
        private bool _pickerOpen;
        private Action<string> _pickerOnPick;
        private Text _pokeHeadValue;
        private Text _pokeBodyValue;
        private GameObject _pickerScrollbar;
        private GameObject _popupScrollbar;
        private GameObject _panelScrollbar;
        private ScrollRect _panelScroll;
        private ModelHost _subscribedHost;
        private static readonly IReadOnlyList<string> NoExpressionNames = new string[0];

        /// <summary>动作列表：互斥；同一个再点一次取消回 IDLE。</summary>
        public void SelectAction(string name)
        {
            if (_idleMotion == null)
            {
                return;
            }

            EndIdlePresetForManualControl("manualAction");
            _idleMotion.PlayActionForControl(name);
            var settings = SettingsStore.Current;
            var idle = _idleMotion.CurrentAction == "IDLE" || _idleMotion.CurrentAction == _idleMotion.ActionNameAt(0);
            if (idle)
            {
                settings.manualMotion = string.Empty;
            }
            else
            {
                settings.manualMotion = name;
                settings.autoMode = false;
            }

            RefreshActionRows();
            SettingsStore.Save();
        }

        private void RefreshActionRows()
        {
            if (_idleMotion == null)
            {
                return;
            }

            var current = _idleMotion.CurrentAction;
            foreach (var row in _actionRows)
            {
                var selected = row.Name == current;
                row.Background.color = selected
                    ? new Color(0.20f, 0.45f, 0.78f, 0.95f)
                    : new Color(1f, 1f, 1f, 0.08f);
                row.Mark.gameObject.SetActive(selected);
            }
        }

        private void BuildIdleCard()
        {
            var parent = FindGroup("待机动作");

            AddSwitchRow(parent, "自动模式",
                () => SettingsStore.Current.autoMode,
                SetAutoMode);

            AddSwitchRow(parent, "待机动作",
                () => SettingsStore.Current.idleActionsEnabled,
                value =>
                {
                    if (!value)
                    {
                        EndIdlePresetForManualControl("idleActions");
                    }

                    SettingsStore.Current.idleActionsEnabled = value;
                });

            AddInfoRow(parent, "状态",
                () => PetSleep.Instance != null ? PetSleep.Instance.StageLabel : "清醒");

            AddSwitchRow(parent, "rua鱼交互",
                () => SettingsStore.Current.ruaEnabled,
                value => SettingsStore.Current.ruaEnabled = value);
            AddModelGateRow(parent, "动作/表情", "当前皮套无动作/表情");

            if (_idleMotion != null)
            {
                var count = _idleMotion.ActionCount;
                var motions = new string[Mathf.Max(0, count - 1)];
                for (var i = 1; i < count; i++)
                {
                    motions[i - 1] = _idleMotion.ActionNameAt(i);
                }

                AddPoolChipRow(parent, "动作池", motions,
                    name => SettingsStore.Current.idleMotions.Contains(name),
                    (name, on) =>
                    {
                        var pool = SettingsStore.Current.idleMotions;
                        if (on && !pool.Contains(name)) pool.Add(name);
                        if (!on) pool.Remove(name);
                    }, true);
            }

            if (_expressions != null && _expressions.Count > 0)
            {
                var expressions = new string[_expressions.Count];
                for (var i = 0; i < expressions.Length; i++)
                {
                    expressions[i] = _expressions.NameAt(i);
                }

                AddPoolChipRow(parent, "表情池", expressions,
                    name => SettingsStore.Current.idleExpressions.Contains(name),
                    (name, on) =>
                    {
                        var pool = SettingsStore.Current.idleExpressions;
                        if (on && !pool.Contains(name)) pool.Add(name);
                        if (!on) pool.Remove(name);
                    }, true);
            }

            AddPoolChipRow(parent, "笑容池", SmilePresets.Names,
                name => SettingsStore.Current.idleSmiles.Contains(name),
                (name, on) =>
                {
                    var pool = SettingsStore.Current.idleSmiles;
                    if (on && !pool.Contains(name)) pool.Add(name);
                    if (!on) pool.Remove(name);
                });

            AddSwitchRow(parent, "气泡",
                () => SettingsStore.Current.bubbleEnabled,
                value =>
                {
                    SettingsStore.Current.bubbleEnabled = value;
                    if (_bubble != null)
                    {
                        if (!value)
                        {
                            _bubble.HideImmediate();
                        }

                        _bubble.enabled = value;
                    }
                });

            AddSwitchRow(parent, "闲聊气泡",
                () => SettingsStore.Current.chatterEnabled,
                value => { SettingsStore.Current.chatterEnabled = value; });

            AddSliderRow(parent, "气泡间隔", 60f, 600f,
                () => SettingsStore.Current.bubblePeriod,
                value =>
                {
                    SettingsStore.Current.bubblePeriod = Mathf.RoundToInt(value);
                    if (_chatter != null)
                    {
                        _chatter.Period = value;
                    }
                },
                "F0", " 秒");

            AddSliderRow(parent, "眼神飘幅度", 0f, 100f,
                () => SettingsStore.Current.wanderAmp * 100f,
                value =>
                {
                    SettingsStore.Current.wanderAmp = value / 100f;
                    SettingsStore.Save();
                },
                "F0", "%");

            AddSliderRow(parent, "发呆触发时间", 2f, 20f,
                () => SettingsStore.Current.wanderDelay / 1000f,
                value =>
                {
                    SettingsStore.Current.wanderDelay = Mathf.RoundToInt(value) * 1000;
                    SettingsStore.Save();
                },
                "F0", " 秒");
            TrackGroupForEmptyModel(parent);
        }

        private void SetAutoMode(bool on)
        {
            EndIdlePresetForManualControl("autoMode");
            var settings = SettingsStore.Current;
            settings.autoMode = on;
            if (on)
            {
                settings.manualExpressions.Clear();
                settings.manualMotion = string.Empty;
                _selectedExpression = string.Empty;
                if (_expressions != null)
                {
                    _expressions.ClearExpression();
                }

                if (_idleMotion != null)
                {
                    _idleMotion.Play(0);
                }
            }

            SettingsStore.Save();
            RefreshExpressionChips();
            RefreshActionRows();
            RefreshAll();
        }

        public void SaveSmileParametersForTest()
        {
            SaveSmileParameters();
        }

        private void SaveSmileParameters()
        {
            var settings = SettingsStore.Current;
            if (_smilePresetIndex >= 0 && _smilePresetIndex < SmilePresets.Names.Length)
            {
                var name = SmilePresets.Names[_smilePresetIndex];
                var preset = settings.smilePresets.Find(v => v != null && v.name == name);
                if (preset == null)
                {
                    preset = new SmilePresetValues { name = name };
                    settings.smilePresets.Add(preset);
                }

                preset.mouth = settings.smileMouth;
                preset.eyes = settings.smileEyes;
                preset.brow = settings.smileBrow;
            }

            SettingsStore.Save();
            _saveDirty = false;
            Debug.Log("CI_SMILE_SAVE preset=" + (_smilePresetIndex >= 0
                    ? SmilePresets.Names[_smilePresetIndex] : "none")
                + " mouth=" + settings.smileMouth.ToString("F2")
                + " eyes=" + settings.smileEyes.ToString("F2")
                + " brow=" + settings.smileBrow.ToString("F2")
                + " enabled=" + settings.smileEnabled);
        }

        private bool TryGetSmilePreset(string name, out float mouth, out float eyes, out float brow)
        {
            var settings = SettingsStore.Current;
            if (settings != null && settings.smilePresets != null)
            {
                foreach (var preset in settings.smilePresets)
                {
                    if (preset != null && preset.name == name)
                    {
                        mouth = preset.mouth;
                        eyes = preset.eyes;
                        brow = preset.brow;
                        return true;
                    }
                }
            }

            return SmilePresets.TryGet(name, out mouth, out eyes, out brow);
        }

        public void ApplySmilePreset(string name)
        {
            CancelIdleSmileForUserEdit();
            var presetIndex = System.Array.IndexOf(SmilePresets.Names, name);
            var settings = SettingsStore.Current;
            if (presetIndex >= 0 && presetIndex == _smilePresetIndex && settings != null
                && settings.smileEnabled && !settings.idleSmileUserDisabled)
            {
                Debug.Log("CI_SMILE_UI noop name=" + name + " index=" + presetIndex);
                return;
            }

            Debug.Log("CI_SMILE_UI name=" + name);
            float mouth, eyes, brow;
            if (!TryGetSmilePreset(name, out mouth, out eyes, out brow))
            {
                return;
            }

            _smilePresetIndex = presetIndex;

            settings.idleSmileUserDisabled = false;
            settings.smileMouth = mouth;
            settings.smileEyes = eyes;
            settings.smileBrow = brow;
            settings.smileEnabled = true;
            ApplySmile();
            SettingsStore.Save();
            RefreshAll();
        }

        /// <summary>验收用：走真实 segment 按钮的 onClick，不直接调 ApplySmilePreset。</summary>
        public bool ClickSmilePreset(string name)
        {
            for (var i = 0; i < _segments.Count; i++)
            {
                var row = _segments[i];
                if (row.Title != "笑容预设" || row.Buttons == null)
                {
                    continue;
                }

                for (var j = 0; j < row.Buttons.Length; j++)
                {
                    if (row.Texts[j] == null || row.Texts[j].text != name || row.Buttons[j] == null)
                    {
                        continue;
                    }

                    var button = row.Buttons[j].GetComponent<Button>();
                    if (button == null)
                    {
                        return false;
                    }

                    button.onClick.Invoke();
                    return true;
                }
            }

            return false;
        }

        private int CurrentSmilePresetIndex()
        {
            var settings = SettingsStore.Current;
            for (var i = 0; i < SmilePresets.Names.Length; i++)
            {
                float mouth, eyes, brow;
                if (TryGetSmilePreset(SmilePresets.Names[i], out mouth, out eyes, out brow)
                    && Mathf.Abs(settings.smileMouth - mouth) < 0.001f
                    && Mathf.Abs(settings.smileEyes - eyes) < 0.001f
                    && Mathf.Abs(settings.smileBrow - brow) < 0.001f)
                {
                    return i;
                }
            }

            return -1;
        }

        private void AddPoolChipRow(GroupInfo parent, string title, string[] labels,
            Func<string, bool> isOn, Action<string, bool> set, bool modelSpecific = false)
        {
            var titleRow = AddRow(parent, 60f);
            if (modelSpecific) TrackModelRow(titleRow.gameObject, parent.Name, false);
            var titleText = CreateText(titleRow, "Title", title, Layout.LabelFont, TextSub,
                TextAnchor.MiddleLeft);
            Stretch(titleText.rectTransform, 24f, -24f, 0f, 0f);

            var columns = 3;
            var rowCount = (labels.Length + columns - 1) / columns;
            var row = AddRow(parent, (rowCount * 104f) + 8f);
            if (modelSpecific) TrackModelRow(row.gameObject, parent.Name, false);

            var grid = row.gameObject.AddComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(268f, 92f);
            grid.spacing = new Vector2(12f, 12f);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = columns;
            grid.childAlignment = TextAnchor.MiddleLeft;
            grid.padding = new RectOffset(16, 16, 6, 6);

            foreach (var label in labels)
            {
                var chip = CreateImage(row, "Pool_" + label, UiSprites.RoundedRect(22, 2));
                chip.color = isOn(label)
                    ? new Color(0.20f, 0.45f, 0.78f, 0.95f)
                    : new Color(1f, 1f, 1f, 0.10f);
                chip.raycastTarget = true;

                var button = chip.gameObject.AddComponent<Button>();
                button.targetGraphic = chip;

                var text = CreateText(chip.transform, "Text", label, Layout.ActionFont, TextMain,
                    TextAnchor.MiddleCenter);
                Stretch(text.rectTransform, 6f, -6f, 0f, 0f);

                var captured = label;
                button.onClick.AddListener(() =>
                {
                    var nowOn = !isOn(captured);
                    set(captured, nowOn);
                    chip.color = nowOn
                        ? new Color(0.20f, 0.45f, 0.78f, 0.95f)
                        : new Color(1f, 1f, 1f, 0.10f);
                    SettingsStore.Save();
                });
            }
        }

        private GameObject AddVerticalScrollbar(ScrollRect scroll, RectTransform parent, float topInset)
        {
            var barGo = CreateRect(parent, "Scrollbar");
            var barRect = barGo;
            barRect.anchorMin = new Vector2(1f, 0f);
            barRect.anchorMax = new Vector2(1f, 1f);
            barRect.pivot = new Vector2(1f, 0.5f);
            barRect.sizeDelta = new Vector2(36f, -(topInset + 36f));
            barRect.anchoredPosition = new Vector2(-18f, -topInset * 0.5f);

            var track = CreateImage(barGo, "Track", UiSprites.RoundedRect(16, 2));
            Stretch(track.rectTransform, 0f, 0f, 0f, 0f);
            track.color = new Color(1f, 1f, 1f, 0.08f);
            track.raycastTarget = true;

            var handle = CreateImage(track.transform, "Handle", UiSprites.RoundedRect(16, 2));
            handle.rectTransform.anchorMin = new Vector2(0f, 0f);
            handle.rectTransform.anchorMax = new Vector2(1f, 1f);
            handle.rectTransform.offsetMin = Vector2.zero;
            handle.rectTransform.offsetMax = Vector2.zero;
            handle.color = new Color(1f, 1f, 1f, 0.42f);

            var bar = barGo.gameObject.AddComponent<Scrollbar>();
            bar.handleRect = handle.rectTransform;
            bar.targetGraphic = handle;
            bar.direction = Scrollbar.Direction.BottomToTop;
            bar.size = 0.4f;

            scroll.verticalScrollbar = bar;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            return barGo.gameObject;
        }

        private void BuildDisplayCard()
        {
            var parent = FindGroup("显示");

            var framingRow = AddSegmentRow(parent, "取景", new[] { "全身", "半身", "调整半身范围" },
                () => SettingsStore.Current.framing == "bust" ? 1 : 0,
                index =>
                {
                    if (IsEmptyModelState())
                    {
                        return;
                    }

                    if (index == 2)
                    {
                        BeginCropEdit();
                        return;
                    }

                    SettingsStore.Current.framing = index == 0 ? "full" : "bust";
                    ApplyFraming();
                    RefreshAll();
                    SettingsStore.Save();
                });
            MarkEmptyDisabledRow(framingRow);

            var bustRow = AddSliderRow(parent, "半身范围", 0.05f, 0.78f,
                () => SettingsStore.Current.bustCrop,
                value =>
                {
                    if (IsEmptyModelState())
                    {
                        return;
                    }

                    SettingsStore.Current.bustCrop = value;
                    SettingsStore.Current.framing = "bust";
                    ApplyFraming();
                    _saveDirty = true;
                },
                "F2");
            MarkEmptyDisabledRow(bustRow);

            var zoomRow = AddSliderRow(parent, "人物大小", 45f, 260f,
                () => SettingsStore.Current.zoom * 100f,
                value =>
                {
                    if (IsEmptyModelState())
                    {
                        return;
                    }

                    SettingsStore.Current.zoom = value / 100f;
                    ApplyFraming();
                    _saveDirty = true;
                },
                "F0", "%");
            MarkEmptyDisabledRow(zoomRow);

            var gestureHint = AddInfoRow(parent, "手势提示", () => "主界面双指捏合缩放，双指拖动移动");
            if (gestureHint != null)
            {
                gestureHint.fontSize = 24;
                gestureHint.horizontalOverflow = HorizontalWrapMode.Wrap;
                gestureHint.verticalOverflow = VerticalWrapMode.Overflow;
            }

            var resetPositionRow = AddButtonRow(parent, "重置位置", ResetPosition, false, 100f);
            MarkEmptyDisabledRow(resetPositionRow);

            AddSegmentRow(parent, "帧率", new[] { "30", "45", "60" },
                () => SettingsStore.Current.fps == 30 ? 0 : (SettingsStore.Current.fps == 60 ? 2 : 1),
                index =>
                {
                    SettingsStore.Current.fps = index == 0 ? 30 : (index == 2 ? 60 : 45);
                    DisplayQuality.Apply(SettingsStore.Current);
                    SettingsStore.Save();
                    RefreshAll();
                });

            AddSegmentRow(parent, "画质", new[] { "低", "中", "高" },
                () => SettingsStore.Current.quality,
                OnQualityPicked);
        }

        private void OnQualityPicked(int index)
        {
            if (_switching || Time.unscaledTime < _switchCooldownUntil) return;
            index = Mathf.Clamp(index, 0, 2);
            var settings = SettingsStore.Current;
            if (settings == null) return;
            var oldQuality = settings.quality;
            var changed = oldQuality != index;
            var host = FindModelHost();
            var external = host != null && host.IsExternalLoaded && !string.IsNullOrEmpty(host.CurrentId);
            if (changed && external && _internalReloadState != InternalReloadState.None) return;

            if (changed && external)
            {
                if (Application.isPlaying && !_skipModelHostSwitchForTest && host != null)
                {
                    StartCoroutine(QualitySwitchRoutine(index, oldQuality, false,
                        System.Diagnostics.Stopwatch.StartNew()));
                    return;
                }

                var perf = System.Diagnostics.Stopwatch.StartNew();
                ApplyQualityValue(index);
                string detail;
                var ok = ReloadExternalForQualityWithDetail(out detail);
                if (!ok)
                {
                    if (string.IsNullOrEmpty(detail)) detail = "画质重载失败";
                    RestoreQualityValue(oldQuality);
                    ShowSwitchErrorCard(detail, "画质切换失败：");
                }
                RefreshAll();
                RefreshModelFeatureGating();
                RefreshEmptyState();
                Debug.Log("CI_UI_QUALITY old=" + oldQuality + " new=" + index
                    + " ok=" + (ok ? "True" : "False")
                    + " total=" + perf.Elapsed.TotalMilliseconds.ToString("F1")
                    + " overlay=False reload=True");
                return;
            }

            ApplyQualityValue(index);
            RefreshAll();
            Debug.Log("CI_UI_QUALITY old=" + oldQuality + " new=" + index
                + " ok=True total=0.0 overlay=False reload=False");
        }

        private static string QualityDisplayName(int quality)
        {
            return quality <= 0 ? "低" : (quality == 1 ? "中" : "高");
        }

        private void ApplyQualityValue(int quality)
        {
            SettingsStore.Current.quality = Mathf.Clamp(quality, 0, 2);
            DisplayQuality.Apply(SettingsStore.Current);
            SettingsStore.Save();
        }

        private void RestoreQualityValue(int oldQuality)
        {
            if (SettingsStore.Current == null) return;
            SettingsStore.Current.quality = Mathf.Clamp(oldQuality, 0, 2);
            DisplayQuality.Apply(SettingsStore.Current);
            SettingsStore.Save();
        }

        private IEnumerator QualitySwitchRoutine(int quality, int oldQuality, bool failForTest,
            System.Diagnostics.Stopwatch perf)
        {
            if (_switching) yield break;
            _switching = true;
            _switchErrorId = string.Empty;
            _switchError = string.Empty;
            SetImportHint("正在切换中......");
            ShowSwitchOverlay();
            Canvas.ForceUpdateCanvases();
            yield return null;

            var ok = false;
            string detail = string.Empty;
            try
            {
                ApplyQualityValue(quality);
                if (failForTest)
                {
                    detail = "画质重载失败（测试模拟）";
                    ok = false;
                }
                else
                {
                    ok = ReloadExternalForQualityWithDetail(out detail);
                }
                if (!ok)
                {
                    if (string.IsNullOrEmpty(detail)) detail = "画质重载失败";
                    RestoreQualityValue(oldQuality);
                }
            }
            catch (Exception e)
            {
                detail = e.GetType().Name + ": " + e.Message;
                ok = false;
                RestoreQualityValue(oldQuality);
            }

            // 与模型切换一致：同步加载后多留一帧遮罩吞掉排队输入，再进入短暂冷却。
            yield return null;
            HideSwitchOverlay();
            _switching = false;
            _switchCooldownUntil = Application.isPlaying ? Time.unscaledTime + 0.5f : 0f;
            if (IsOpen)
            {
                _modelUiDirty = false;
                if (_modelUiRebuildPending)
                {
                    _modelUiRebuildPending = false;
                    RebuildLayout();
                }
                else
                {
                    RefreshAll();
                    RefreshModelFeatureGating();
                }
                RefreshEmptyState();
            }
            else
            {
                _modelUiDirty = true;
            }
            if (!ok)
            {
                SetImportHint("画质切换失败：" + detail);
                ShowSwitchErrorCard(detail, "画质切换失败：");
            }
            else
            {
                SetImportHint("已切换画质：" + QualityDisplayName(quality));
            }
            Debug.Log("CI_UI_QUALITY old=" + oldQuality + " new=" + quality
                + " ok=" + (ok ? "True" : "False")
                + " total=" + perf.Elapsed.TotalMilliseconds.ToString("F1")
                + " overlay=True reload=" + (failForTest ? "False" : "True")
                + (ok ? string.Empty : " detail=" + detail));
        }

        private bool ReloadExternalForQuality()
        {
            string detail;
            return ReloadExternalForQualityWithDetail(out detail);
        }

        private bool ReloadExternalForQualityWithDetail(out string detail)
        {
            detail = string.Empty;
            var host = FindModelHost();
            if (host == null || !host.IsExternalLoaded || string.IsNullOrEmpty(host.CurrentId))
            {
                return true;
            }

            if (_internalReloadState != InternalReloadState.None)
            {
                detail = "内部重载正在进行";
                return false;
            }

            _qualityReloadCount++;
            var targetId = host.CurrentId;
            var oldModel = host.CurrentModel;
            var settings = SettingsStore.Current;
            var keepManual = settings != null && !settings.autoMode
                && ((settings.manualExpressions != null && settings.manualExpressions.Count > 0)
                    || !string.IsNullOrEmpty(settings.manualMotion));
            ResetInternalReloadState();
            _internalReloadTargetId = targetId;
            _internalReloadOldModel = oldModel;
            _internalReloadExpressions = keepManual && settings.manualExpressions != null
                ? new List<string>(settings.manualExpressions)
                : new List<string>();
            _internalReloadMotion = keepManual ? settings.manualMotion : string.Empty;
            _internalReloadState = InternalReloadState.InProgress;
            var succeeded = false;
            try
            {
                succeeded = host.SwitchTo(targetId);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[SettingsPanel] 画质内部重载异常："
                    + e.GetType().Name + ": " + e.Message);
                succeeded = false;
            }
            finally
            {
                CompleteInternalReload(host, succeeded);
            }
            if (!succeeded)
            {
                detail = host != null && !string.IsNullOrEmpty(host.LastError)
                    ? host.LastError : "画质重载失败";
            }
            return succeeded;
        }

        private void CompleteInternalReload(ModelHost host, bool succeeded)
        {
            if (_internalReloadState != InternalReloadState.InProgress)
            {
                return;
            }

            if (succeeded && host != null && host.CurrentModel != null
                && host.CurrentModel != host.BuiltInModel
                && host.CurrentId == _internalReloadTargetId
                && host.CurrentModel != _internalReloadOldModel)
            {
                if (CanApplyInternalReloadManual(host))
                {
                    ApplyInternalReloadManual(host);
                    ResetInternalReloadState();
                }
                else
                {
                    _internalReloadState = InternalReloadState.AwaitingModel;
                }
                return;
            }

            if (succeeded && host != null && host.CurrentModel != null
                && host.CurrentModel == _internalReloadOldModel)
            {
                // SwitchTo 返回但模型事件可能延后：保持 suppress，等新模型到达后再套用一次
                _internalReloadState = InternalReloadState.AwaitingModel;
                return;
            }

            // 重载失败/空态/回退内置或别的模型：保留 settings，不套用手动状态
            ResetInternalReloadState();
            RefreshExpressionChips();
            RefreshActionRows();
        }

        private void TryFinishDelayedInternalReload()
        {
            if (_internalReloadState != InternalReloadState.AwaitingModel)
            {
                return;
            }

            var host = FindModelHost();
            if (CanApplyInternalReloadManual(host))
            {
                ApplyInternalReloadManual(host);
                ResetInternalReloadState();
                RefreshExpressionChips();
                RefreshActionRows();
                return;
            }

            if (IsInternalReloadSettledFailureOrOther(host))
            {
                ResetInternalReloadState();
                RefreshExpressionChips();
                RefreshActionRows();
            }
        }

        private bool IsInternalReloadSettledFailureOrOther(ModelHost host)
        {
            if (host == null)
            {
                return true;
            }
            if (host.CurrentModel == null || host.CurrentModel == host.BuiltInModel)
            {
                return true;
            }
            return host.CurrentModel != _internalReloadOldModel
                && host.CurrentId != _internalReloadTargetId;
        }

        private bool CanApplyInternalReloadManual(ModelHost host)
        {
            if (host == null || host.CurrentModel == null || host.CurrentModel == host.BuiltInModel)
            {
                return false;
            }
            if (host.CurrentId != _internalReloadTargetId
                || host.CurrentModel == _internalReloadOldModel)
            {
                return false;
            }
            if (_expressions != null && _expressions.BoundModel != host.CurrentModel)
            {
                return false;
            }
            if (_idleMotion != null && _idleMotion.BoundModel != host.CurrentModel)
            {
                return false;
            }
            return true;
        }

        private void ApplyInternalReloadManual(ModelHost host)
        {
            if (_internalReloadApplied)
            {
                return;
            }
            var settings = SettingsStore.Current;
            if (settings == null)
            {
                _internalReloadApplied = true;
                return;
            }
            _internalReloadApplied = true;
            var expressionsSnapshot = new List<string>(_internalReloadExpressions);
            var motionSnapshot = _internalReloadMotion;
            if (expressionsSnapshot.Count == 0 && string.IsNullOrEmpty(motionSnapshot))
            {
                return;
            }

            if (_expressions == null)
            {
                _expressions = FindObjectOfType<PetExpressions>();
            }
            if (_idleMotion == null)
            {
                _idleMotion = FindObjectOfType<PetIdleMotion>();
            }

            if (_expressions != null && expressionsSnapshot.Count > 0
                && _expressions.BoundModel == host.CurrentModel)
            {
                _expressions.SetManualExpressions(expressionsSnapshot);
                _selectedExpression = _expressions.SelectedName;
            }

            if (_idleMotion != null && !string.IsNullOrEmpty(motionSnapshot)
                && _idleMotion.BoundModel == host.CurrentModel)
            {
                _idleMotion.PlayAction(motionSnapshot);
            }

            SyncManualSettingsWithRuntime();
            RefreshExpressionChips();
            RefreshActionRows();
            Debug.Log("CI_INTERNAL_RELOAD_MANUAL expr=["
                + (settings.manualExpressions != null ? string.Join("+", settings.manualExpressions) : string.Empty)
                + "] motion=[" + settings.manualMotion + "]");
        }

        private void ResetInternalReloadState()
        {
            _internalReloadState = InternalReloadState.None;
            _internalReloadExpressions.Clear();
            _internalReloadMotion = string.Empty;
            _internalReloadTargetId = string.Empty;
            _internalReloadOldModel = null;
            _internalReloadApplied = false;
        }

        // ------------------------------------------------------------------ 行控件

        private sealed class ThumbRequest
        {
            public string Id;
            public string Key;
            public string CachePath;
        }

        private sealed class ThumbTextureEntry
        {
            public string Key;
            public string Id;
            public Texture2D Texture;
            public int Refs;
            public long LastUse;
        }

        private sealed class ThumbGenJob
        {
            public ModelLibraryEntry Entry;
            public ModelThumbnailCache.ThumbnailJob Job;
            public double Ms;
        }

        private sealed class ThumbGenResult
        {
            public string Id;
            public string Key;
            public string CachePath;
            public ModelThumbnailCache.ThumbnailJob Job;
            public bool Ok;
            public bool MainThreadFallback;
            public string Error;
            public double Ms;
        }

        private sealed class ModelListRow
        {
            public string Id;
            public GameObject Root;
            public Image Background;
            public Image Thumb;
            public Text Placeholder;
            public Text Name;
            public Text Info;
            public Text Status;
            public Button Select;
            public Button Delete;
            public string ThumbKey = string.Empty;
            public Sprite ThumbSprite;
            public string ThumbState = "none";
        }

        private sealed class Row
        {
            public string Group;
            public string Label;
            public RowKind Kind;
            public Func<bool> Get;
            public Action<bool> Set;
            public Text ValueText;
            public Image Track;
            public RectTransform Knob;
            public Slider Slider;
            public Func<float> SliderGet;
            public Action<float> SliderSet;
            public string SliderFormat = "F0";
            public string SliderSuffix = string.Empty;
        }

        private enum RowKind
        {
            Switch,
            Slider
        }

        private sealed class GroupInfo
        {
            public string Name;
            public Image Circle;
            public readonly List<GameObject> Rows = new List<GameObject>();
        }

        private sealed class SegmentRow
        {
            public string Group;
            public string Title;
            public Func<int> GetSelected;
            public Image[] Buttons;
            public Text[] Texts;
        }

        private RectTransform AddRow(GroupInfo group, float height)
        {
            var row = CreateRect(_popupContent, "Row");
            var element = row.gameObject.AddComponent<LayoutElement>();
            element.preferredHeight = height;
            element.minHeight = height;

            group.Rows.Add(row.gameObject);
            row.gameObject.SetActive(false);
            return row;
        }

        private void AddSwitchRow(GroupInfo parent, string label, Func<bool> get, Action<bool> set)
        {
            var row = AddRow(parent, Layout.switchRowHeight);

            var text = CreateText(row, "Label", label, Layout.LabelFont, TextMain, TextAnchor.MiddleLeft);
            Stretch(text.rectTransform, 24f, -(44f * Dp + 60f), 0f, 0f);

            var track = CreateImage(row, "Switch", UiSprites.RoundedRect(33, 2));
            var trackRect = track.rectTransform;
            trackRect.anchorMin = new Vector2(1f, 0.5f);
            trackRect.anchorMax = new Vector2(1f, 0.5f);
            trackRect.pivot = new Vector2(1f, 0.5f);
            trackRect.sizeDelta = new Vector2(44f * Dp, 24f * Dp);
            trackRect.anchoredPosition = new Vector2(-24f, 0f);
            track.raycastTarget = true;

            var button = track.gameObject.AddComponent<Button>();
            button.targetGraphic = track;

            var knob = CreateImage(trackRect, "Knob", UiSprites.RoundedRect(27, 2));
            var knobRect = knob.rectTransform;
            knobRect.anchorMin = new Vector2(0f, 0.5f);
            knobRect.anchorMax = new Vector2(0f, 0.5f);
            knobRect.pivot = new Vector2(0f, 0.5f);
            knobRect.sizeDelta = new Vector2(20f * Dp, 20f * Dp);
            knob.color = new Color(0.95f, 0.97f, 1f, 1f);

            var rowData = new Row
            {
                Group = parent.Name,
                Label = label,
                Kind = RowKind.Switch,
                Get = get,
                Set = set,
                Track = track,
                Knob = knobRect
            };

            button.onClick.AddListener(() => SetSwitch(rowData, !rowData.Get()));

            _rows.Add(rowData);
            RefreshSwitch(rowData);
        }

        private GameObject AddSliderRow(GroupInfo parent, string label, float min, float max,
            Func<float> get, Action<float> set, string format, string suffix = "", float height = 190f)
        {
            var row = AddRow(parent, height > 0f ? height : Layout.sliderRowHeight);

            var text = CreateText(row, "Label", label, Layout.LabelFont, TextMain, TextAnchor.MiddleLeft);
            text.rectTransform.anchorMin = new Vector2(0f, 1f);
            text.rectTransform.anchorMax = new Vector2(0f, 1f);
            text.rectTransform.pivot = new Vector2(0f, 1f);
            text.rectTransform.sizeDelta = new Vector2(Layout.sliderLabelWidth, Layout.sliderLabelHeight);
            text.rectTransform.anchoredPosition = new Vector2(Layout.sliderSidePadding, -Layout.sliderLabelY);

            var valueText = CreateText(row, "Value", string.Empty, Layout.ValueFont, AccentBlue,
                TextAnchor.MiddleRight);
            valueText.rectTransform.anchorMin = new Vector2(1f, 1f);
            valueText.rectTransform.anchorMax = new Vector2(1f, 1f);
            valueText.rectTransform.pivot = new Vector2(1f, 1f);
            valueText.rectTransform.sizeDelta = new Vector2(Layout.sliderValueWidth, Layout.sliderLabelHeight);
            valueText.rectTransform.anchoredPosition = new Vector2(-Layout.sliderSidePadding, -Layout.sliderLabelY);

            var sliderGo = CreateRect(row, "Slider");
            Stretch(sliderGo, Layout.sliderSidePadding, -Layout.sliderSidePadding,
                Layout.sliderTop, -Layout.sliderBottom);

            var background = CreateImage(sliderGo, "Background", UiSprites.RoundedRect(10, 2));
            Stretch(background.rectTransform, 0f, 0f, 0f, 0f);
            background.color = new Color(1f, 1f, 1f, 0.14f);
            background.raycastTarget = true;

            var fillArea = CreateRect(sliderGo, "Fill Area");
            Stretch(fillArea, 0f, 0f, 0f, 0f);

            var fill = CreateImage(fillArea, "Fill", UiSprites.RoundedRect(8, 2));
            Stretch(fill.rectTransform, 0f, 0f, 0f, 0f);
            fill.color = AccentBlue;

            var handleArea = CreateRect(sliderGo, "Handle Slide Area");
            Stretch(handleArea, 22f, -22f, 0f, 0f);

            var handle = CreateImage(handleArea, "Handle", UiSprites.RoundedRect(22, 2));
            handle.rectTransform.sizeDelta = new Vector2(Layout.sliderHandleSize, Layout.sliderHandleSize);
            handle.color = new Color(0.95f, 0.97f, 1f, 1f);
            handle.raycastTarget = true;

            var slider = sliderGo.gameObject.AddComponent<Slider>();
            slider.direction = Slider.Direction.LeftToRight;
            slider.fillRect = fill.rectTransform;
            slider.handleRect = handle.rectTransform;
            slider.targetGraphic = handle;
            slider.minValue = min;
            slider.maxValue = max;

            var rowData = new Row
            {
                Group = parent.Name,
                Label = label,
                Kind = RowKind.Slider,
                Slider = slider,
                SliderGet = get,
                SliderSet = set,
                ValueText = valueText,
                SliderFormat = format,
                SliderSuffix = suffix
            };

            slider.onValueChanged.AddListener(value =>
            {
                rowData.SliderSet(value);
                rowData.ValueText.text = value.ToString(rowData.SliderFormat) + rowData.SliderSuffix;
                _saveDirty = true;
            });

            _rows.Add(rowData);

            slider.SetValueWithoutNotify(get());
            valueText.text = get().ToString(format) + suffix;

            // 透明手势路由：横向拖调值，纵向拖滚卡片
            var routerGo = CreateRect(sliderGo, "DragRouter");
            Stretch(routerGo, 0f, 0f, 0f, 0f);
            var routerImage = routerGo.gameObject.AddComponent<Image>();
            routerImage.color = new Color(1f, 1f, 1f, 0f);
            routerImage.raycastTarget = true;
            var router = routerGo.gameObject.AddComponent<SliderDragRouter>();
            router.Configure(slider, sliderGo.GetComponentInParent<ScrollRect>());
            return row.gameObject;
        }

        private GameObject AddButtonRow(GroupInfo parent, string label, Action onClick, bool primary = false,
            float height = -1f)
        {
            var row = AddRow(parent, height > 0f ? height : Layout.buttonRowHeight);

            var buttonImage = CreateImage(row, "Button", UiSprites.RoundedRect(26, 2));
            Stretch(buttonImage.rectTransform, 16f, -16f, 8f, -8f);
            buttonImage.color = primary
                ? new Color(0.20f, 0.45f, 0.78f, 0.95f)
                : new Color(1f, 1f, 1f, 0.10f);
            buttonImage.raycastTarget = true;

            var button = buttonImage.gameObject.AddComponent<Button>();
            button.targetGraphic = buttonImage;
            button.onClick.AddListener(() => onClick());

            var text = CreateText(buttonImage.transform, "Text", label, Layout.ButtonFont,
                primary ? Color.white : TextMain, TextAnchor.MiddleCenter);
            Stretch(text.rectTransform, 18f, -18f, 0f, 0f);
            return row.gameObject;
        }

        private Text AddInfoRow(GroupInfo parent, string label, Func<string> value)
        {
            var row = AddRow(parent, Layout.infoRowHeight);

            var text = CreateText(row, "Label", label, Layout.ValueFont, TextSub, TextAnchor.MiddleLeft);
            text.rectTransform.anchorMin = new Vector2(0f, 0f);
            text.rectTransform.anchorMax = new Vector2(0.4f, 1f);
            text.rectTransform.offsetMin = new Vector2(24f, 0f);
            text.rectTransform.offsetMax = Vector2.zero;

            var valueText = CreateText(row, "Value", string.Empty, Layout.ValueFont, TextMain,
                TextAnchor.MiddleRight);
            valueText.rectTransform.anchorMin = new Vector2(0.4f, 0f);
            valueText.rectTransform.anchorMax = new Vector2(1f, 1f);
            valueText.rectTransform.offsetMin = Vector2.zero;
            valueText.rectTransform.offsetMax = new Vector2(-24f, 0f);
            valueText.text = value();
            return valueText;
        }

        private void AddExpressionRow(GroupInfo parent, string name)
        {
            var watermark = AiLabelVocab.IsWatermark(CurrentAiLabelModelId(),
                AiLabelKind.Expression, name);
            var row = AddRow(parent, Layout.actionRowHeight + Layout.actionSpacing);
            TrackModelRow(row.gameObject, parent.Name, false);
            var chipImage = CreateImage(row, "Expression_" + name, UiSprites.RoundedRect(22, 2));
            var chipRect = chipImage.rectTransform;
            chipRect.anchorMin = Vector2.zero;
            chipRect.anchorMax = new Vector2(watermark ? 1f : AiLabelSplitAnchor, 1f);
            chipRect.offsetMin = new Vector2(AiLabelOuterMargin, Layout.actionSpacing);
            chipRect.offsetMax = new Vector2(watermark ? -AiLabelOuterMargin : -AiLabelGapHalf, 0f);
            chipImage.color = new Color(1f, 1f, 1f, 0.10f);
            chipImage.raycastTarget = true;

            var chipButton = chipImage.gameObject.AddComponent<Button>();
            chipButton.targetGraphic = chipImage;

            var chipText = CreateText(chipImage.transform, "Text", name, Layout.ActionFont,
                TextMain, TextAnchor.MiddleCenter);
            chipText.rectTransform.anchorMin = Vector2.zero;
            chipText.rectTransform.anchorMax = Vector2.one;
            chipText.rectTransform.offsetMin = new Vector2(8f, 0f);
            chipText.rectTransform.offsetMax = new Vector2(-8f, 0f);
            chipText.horizontalOverflow = HorizontalWrapMode.Wrap;
            chipText.verticalOverflow = VerticalWrapMode.Truncate;
            chipText.resizeTextForBestFit = true;
            chipText.resizeTextMinSize = 18;
            chipText.resizeTextMaxSize = Mathf.RoundToInt(Layout.ActionFont);

            var captured = name;
            chipButton.onClick.AddListener(() => ToggleExpression(captured));

            _expressionChips.Add(new ExpressionChip
            {
                Name = name,
                Background = chipImage,
                Label = chipText
            });
            AttachAiLabelInput(row, AiLabelKind.Expression, name, chipText);
            RefreshExpressionChips();
        }

        public void SelectExpression(string name)
        {
            if (_expressions == null || string.IsNullOrEmpty(name))
            {
                return;
            }

            EndIdlePresetForManualControl("manualExpr");
            _expressions.SetManualExpressions(new[] { name });
            _selectedExpression = _expressions.SelectedName;
            var settings = SettingsStore.Current;
            if (!string.IsNullOrEmpty(_selectedExpression))
            {
                settings.autoMode = false;
            }

            SyncManualExpressionsWithRuntime();
            SettingsStore.Save();
            RefreshExpressionChips();
        }

        /// <summary>验收用：走真实 chip 的 Button.onClick，不直接调内部方法。</summary>
        public bool ClickExpressionChip(string name)
        {
            for (var i = 0; i < _expressionChips.Count; i++)
            {
                if (_expressionChips[i].Name != name || _expressionChips[i].Background == null)
                {
                    continue;
                }

                var button = _expressionChips[i].Background.GetComponent<Button>();
                if (button == null)
                {
                    return false;
                }

                button.onClick.Invoke();
                return true;
            }

            return false;
        }

        private void ToggleExpression(string name)
        {
            if (_expressions == null)
            {
                return;
            }

            EndIdlePresetForManualControl("manualExpr");
            var settings = SettingsStore.Current;
            if (_expressions.IsManualSelected(name))
            {
                _expressions.RemoveManual(name);
            }
            else if (_expressions.AddManual(name))
            {
                settings.autoMode = false;
            }

            SyncManualExpressionsWithRuntime();
            SettingsStore.Save();
            RefreshExpressionChips();
        }

        private void RefreshExpressionChips()
        {
            foreach (var chip in _expressionChips)
            {
                var selected = _expressions != null
                    ? _expressions.IsManualSelected(chip.Name)
                    : SettingsStore.Current.manualExpressions.Contains(chip.Name);
                chip.Background.color = selected
                    ? new Color(0.20f, 0.45f, 0.78f, 0.95f)
                    : new Color(1f, 1f, 1f, 0.10f);
                chip.Label.color = selected ? Color.white : TextMain;
            }
        }

        private GameObject AddSegmentRow(GroupInfo parent, string title, string[] labels,
            Func<int> getSelected, Action<int> onPick)
        {
            var row = AddRow(parent, 170f);

            var rowData = new SegmentRow
            {
                Group = parent.Name,
                Title = title,
                GetSelected = getSelected,
                Buttons = new Image[labels.Length],
                Texts = new Text[labels.Length]
            };

            var titleText = CreateText(row, "Label", title, 34, TextSub, TextAnchor.MiddleLeft);
            titleText.rectTransform.anchorMin = new Vector2(0f, 1f);
            titleText.rectTransform.anchorMax = new Vector2(0f, 1f);
            titleText.rectTransform.pivot = new Vector2(0f, 1f);
            titleText.rectTransform.sizeDelta = new Vector2(400f, 54f);
            titleText.rectTransform.anchoredPosition = new Vector2(24f, -4f);

            var container = CreateRect(row, "Segments");
            container.anchorMin = new Vector2(0f, 0f);
            container.anchorMax = new Vector2(1f, 0f);
            container.pivot = new Vector2(0.5f, 0f);
            container.sizeDelta = new Vector2(-36f, 96f);
            container.anchoredPosition = new Vector2(0f, 12f);

            var layout = container.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = 12f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = true;

            for (var i = 0; i < labels.Length; i++)
            {
                var index = i;
                var image = CreateImage(container, "Seg_" + labels[i], UiSprites.RoundedRect(24, 2));
                image.color = new Color(1f, 1f, 1f, 0.08f);
                image.raycastTarget = true;

                var button = image.gameObject.AddComponent<Button>();
                button.targetGraphic = image;
                button.onClick.AddListener(() =>
                {
                    onPick(index);
                    RefreshSegments(rowData);
                    SettingsStore.Save();
                });

                var text = CreateText(image.transform, "Text", labels[i], 28, TextMain, TextAnchor.MiddleCenter);
                Stretch(text.rectTransform, 4f, -4f, 0f, 0f);

                rowData.Buttons[i] = image;
                rowData.Texts[i] = text;
            }

            _segments.Add(rowData);
            RefreshSegments(rowData);
            return row.gameObject;
        }

        private void RefreshSegments(SegmentRow row)
        {
            var selected = row.GetSelected();
            for (var i = 0; i < row.Buttons.Length; i++)
            {
                row.Buttons[i].color = i == selected
                    ? new Color(0.20f, 0.45f, 0.78f, 0.95f)
                    : new Color(1f, 1f, 1f, 0.08f);
                row.Texts[i].color = i == selected ? Color.white : TextMain;
            }
        }

        // ------------------------------------------------------------------ 戳表情槽位

        private void TrackExpressionRow(GameObject row, bool showWhenExpressionsAvailable)
        {
            _expressionRows.Add(new KeyValuePair<GameObject, bool>(row, showWhenExpressionsAvailable));
        }

        private void AddPokeExpressionRow(GroupInfo parent, string label, bool bodyZone)
        {
            var row = AddRow(parent, 132f);

            var labelText = CreateText(row, "Label", label, Layout.LabelFont, TextMain, TextAnchor.MiddleLeft);
            labelText.rectTransform.anchorMin = new Vector2(0f, 0.5f);
            labelText.rectTransform.anchorMax = new Vector2(0f, 0.5f);
            labelText.rectTransform.pivot = new Vector2(0f, 0.5f);
            labelText.rectTransform.sizeDelta = new Vector2(220f, 60f);
            labelText.rectTransform.anchoredPosition = new Vector2(24f, 0f);

            var value = CreateText(row, "Value", string.Empty, Layout.ValueFont, AccentBlue,
                TextAnchor.MiddleRight);
            value.rectTransform.anchorMin = new Vector2(1f, 0.5f);
            value.rectTransform.anchorMax = new Vector2(1f, 0.5f);
            value.rectTransform.pivot = new Vector2(1f, 0.5f);
            value.rectTransform.sizeDelta = new Vector2(520f, 60f);
            value.rectTransform.anchoredPosition = new Vector2(-110f, 0f);

            var button = CreateButton(row, "Pick", "›", 32, new Color(1f, 1f, 1f, 0.12f));
            var buttonRect = button.GetComponent<RectTransform>();
            buttonRect.anchorMin = new Vector2(1f, 0.5f);
            buttonRect.anchorMax = new Vector2(1f, 0.5f);
            buttonRect.pivot = new Vector2(1f, 0.5f);
            buttonRect.sizeDelta = new Vector2(72f, 72f);
            buttonRect.anchoredPosition = new Vector2(-24f, 0f);

            var capturedBody = bodyZone;
            if (bodyZone) _pokeBodyValue = value;
            else _pokeHeadValue = value;
            button.onClick.AddListener(() => OpenPokeExpressionPicker(capturedBody));
            value.text = DescribePokeExpression(capturedBody);
            TrackModelRow(row.gameObject, parent.Name, false);
            TrackExpressionRow(row.gameObject, true);
        }

        private void AddPokeExpressionPlaceholder(GroupInfo parent)
        {
            var text = AddInfoRow(parent, "戳表情", () => "当前皮套无表情");
            var row = text.transform.parent.gameObject;
            TrackModelRow(row, parent.Name, false);
            TrackExpressionRow(row, false);
        }

        private void RefreshPokeExpressionRows()
        {
            if (_pokeHeadValue != null) _pokeHeadValue.text = DescribePokeExpression(false);
            if (_pokeBodyValue != null) _pokeBodyValue.text = DescribePokeExpression(true);
        }

        /// <summary>值文案：不触发 / 具体名 / 自动（别名命中时标「近似」）。</summary>
        private string DescribePokeExpression(bool bodyZone)
        {
            var names = _expressions != null ? _expressions.Names : NoExpressionNames;
            var host = FindModelHost();
            var modelId = host != null ? host.CurrentId : string.Empty;
            var slot = PokeExpressionResolver.FindSlot(SettingsStore.Current, modelId);
            var configured = slot == null ? PokeExpressionResolver.Auto : (bodyZone ? slot.body : slot.head);
            if (configured == PokeExpressionResolver.None)
            {
                return "不触发";
            }

            if (configured != PokeExpressionResolver.Auto
                && ExpressionNames.Find(configured, names) != null)
            {
                return configured;
            }

            var target = bodyZone ? PokeExpressionResolver.BodyTarget : PokeExpressionResolver.HeadTarget;
            bool aliased;
            var resolved = ExpressionNames.Resolve(target, names, out aliased);
            if (resolved == null)
            {
                return "自动";
            }

            return aliased ? "自动（近似：" + resolved + "）" : "自动";
        }

        private void OpenPokeExpressionPicker(bool bodyZone)
        {
            var host = FindModelHost();
            var modelId = host != null ? host.CurrentId : string.Empty;
            var slot = PokeExpressionResolver.FindSlot(SettingsStore.Current, modelId);
            var configured = slot == null ? PokeExpressionResolver.Auto : (bodyZone ? slot.body : slot.head);

            var options = new List<string> { "自动", "不触发" };
            var values = new List<string> { PokeExpressionResolver.Auto, PokeExpressionResolver.None };
            if (_expressions != null)
            {
                for (var i = 0; i < _expressions.Count; i++)
                {
                    var name = _expressions.NameAt(i);
                    options.Add(name);
                    values.Add(name);
                }
            }

            var selected = 0;
            var key = ExpressionNames.Normalize(configured);
            for (var i = 0; i < values.Count; i++)
            {
                if (ExpressionNames.Normalize(values[i]) == key)
                {
                    selected = i;
                    break;
                }
            }

            ShowExpressionPicker(bodyZone ? "身体表情" : "头部表情", options.ToArray(), selected, picked =>
            {
                var index = options.IndexOf(picked);
                if (index >= 0)
                {
                    SetPokeExpression(modelId, bodyZone, values[index]);
                }

                RefreshPokeExpressionRows();
            });
        }

        /// <summary>改槽位/关戳开关后，正在闪的戳表情要立刻取消（否则残留表情会挡住口型）。</summary>
        private void CancelPokeFlash()
        {
            var expressions = _expressions;
            if (expressions == null)
            {
                expressions = FindObjectOfType<PetExpressions>();
            }

            if (expressions != null)
            {
                expressions.CancelFlash();
            }
        }

        /// <summary>验收用：走真实槽位写入路径（含取消 flash）。</summary>
        public void SetPokeExpressionForTest(bool bodyZone, string value)
        {
            var host = FindModelHost();
            var modelId = host != null ? host.CurrentId : string.Empty;
            SetPokeExpression(modelId, bodyZone, value);
        }

        private void SetPokeExpression(string modelId, bool bodyZone, string value)
        {
            CancelPokeFlash();
            var settings = SettingsStore.Current;
            var slot = PokeExpressionResolver.FindSlot(settings, modelId);
            if (slot == null)
            {
                if (value == PokeExpressionResolver.Auto)
                {
                    return;
                }

                slot = new PokeExpressionSlot { modelId = modelId };
                settings.pokeExpressions.Add(slot);
            }

            if (bodyZone) slot.body = value;
            else slot.head = value;
            SettingsStore.Save();
            Debug.Log("CI_POKE_SLOT model=[" + modelId + "] body=" + bodyZone + " set=" + value);
        }

        // ------------------------------------------------------------------ 表情选择弹层

        private void BuildExpressionPicker()
        {
            _pickerRoot = CreateRect(_popupCard, "ExpressionPicker");
            Stretch(_pickerRoot, 18f, -18f, Layout.popupTitleHeight, 18f);

            var scrollGo = CreateRect(_pickerRoot, "Scroll");
            Stretch(scrollGo, 0f, 0f, 0f, 0f);
            _pickerScroll = scrollGo.gameObject.AddComponent<ScrollRect>();
            _pickerScroll.horizontal = false;
            _pickerScroll.vertical = true;
            _pickerScroll.movementType = ScrollRect.MovementType.Clamped;

            var viewport = CreateRect(scrollGo, "Viewport");
            Stretch(viewport, 0f, 0f, 0f, 0f);
            viewport.gameObject.AddComponent<RectMask2D>();

            _pickerContent = CreateRect(viewport, "Content");
            _pickerContent.anchorMin = new Vector2(0f, 1f);
            _pickerContent.anchorMax = new Vector2(1f, 1f);
            _pickerContent.pivot = new Vector2(0.5f, 1f);
            _pickerContent.anchoredPosition = Vector2.zero;
            _pickerContent.sizeDelta = Vector2.zero;
            var layout = _pickerContent.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 12f;
            layout.childControlHeight = true;
            layout.childControlWidth = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            var fitter = _pickerContent.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            _pickerScroll.viewport = viewport;
            _pickerScroll.content = _pickerContent;
            _pickerScroll.scrollSensitivity = 40f;
            _pickerScrollbar = AddVerticalScrollbar(_pickerScroll, _pickerRoot, 0f);

            _pickerRoot.gameObject.SetActive(false);
        }

        private void ShowExpressionPicker(string title, string[] options, int selectedIndex,
            Action<string> onPick)
        {
            if (_pickerRoot == null || options == null || options.Length == 0)
            {
                return;
            }

            _pickerOnPick = onPick;
            _pickerOpen = true;
            if (_popupRoot != null)
            {
                _popupRoot.gameObject.SetActive(true);
                _popupRoot.SetAsLastSibling();
            }

            if (_popupScroll != null) _popupScroll.gameObject.SetActive(false);
            if (_modelListRoot != null) _modelListRoot.gameObject.SetActive(false);
            if (_modelListScrollbar != null) _modelListScrollbar.SetActive(false);
            if (_popupScrollbar != null) _popupScrollbar.SetActive(false);
            if (_panelScrollbar != null) _panelScrollbar.SetActive(false);
            _pickerRoot.gameObject.SetActive(true);
            if (_popupTitle != null) _popupTitle.text = title;

            foreach (var row in _pickerRows)
            {
                if (row != null) Destroy(row);
            }

            _pickerRows.Clear();
            for (var i = 0; i < options.Length; i++)
            {
                var selected = i == selectedIndex;
                var rowGo = CreateRect(_pickerContent, "Picker_" + i);
                rowGo.gameObject.AddComponent<LayoutElement>().preferredHeight = 110f;
                var background = CreateImage(rowGo, "Background", UiSprites.RoundedRect(22, 2));
                Stretch(background.rectTransform, 0f, 0f, 0f, 0f);
                background.color = selected
                    ? new Color(0.20f, 0.45f, 0.78f, 0.95f)
                    : new Color(1f, 1f, 1f, 0.08f);
                background.raycastTarget = true;

                var button = background.gameObject.AddComponent<Button>();
                button.targetGraphic = background;
                var text = CreateText(background.transform, "Text", options[i], 30,
                    selected ? Color.white : TextMain, TextAnchor.MiddleLeft);
                Stretch(text.rectTransform, 28f, -28f, 0f, 0f);

                var captured = options[i];
                button.onClick.AddListener(() =>
                {
                    var pick = _pickerOnPick;
                    HideExpressionPicker();
                    if (pick != null) pick(captured);
                });
                _pickerRows.Add(rowGo.gameObject);
            }

            Canvas.ForceUpdateCanvases();
            if (_pickerScroll != null) _pickerScroll.verticalNormalizedPosition = 1f;
        }

        /// <summary>关掉 picker 并回到分组面板（不关整个设置弹层）。</summary>
        private void CloseExpressionPicker()
        {
            HideExpressionPicker();
        }

        private void HideExpressionPicker()
        {
            _pickerOpen = false;
            _pickerOnPick = null;
            if (_pickerRoot != null) _pickerRoot.gameObject.SetActive(false);
            foreach (var row in _pickerRows)
            {
                if (row != null) Destroy(row);
            }

            _pickerRows.Clear();
            if (_popupRoot != null && _popupRoot.gameObject.activeSelf && !_modelListOpen)
            {
                if (_popupScrollbar != null) _popupScrollbar.SetActive(true);
                if (_panelScrollbar != null) _panelScrollbar.SetActive(true);
                if (_popupScroll != null)
                {
                    _popupScroll.gameObject.SetActive(true);
                }

                if (_popupTitle != null) _popupTitle.text = _selected;
            }
        }

        // ------------------------------------------------------------------ 使用说明浮层

        private void BuildHelpOverlay()
        {
            var root = CreateRect(_panelRoot.parent, "HelpOverlay");
            root.anchorMin = Vector2.zero;
            root.anchorMax = Vector2.one;
            root.offsetMin = Vector2.zero;
            root.offsetMax = Vector2.zero;
            _helpRoot = root.gameObject;

            var dim = CreateImage(root, "Dim", null);
            Stretch(dim.rectTransform, 0f, 0f, 0f, 0f);
            dim.color = new Color(0f, 0f, 0f, 0.62f);
            dim.raycastTarget = false;
            dim.enabled = false;

            var panel = CreateImage(root, "HelpCard", UiSprites.RoundedRect(40, 2));
            panel.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
            panel.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            panel.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            panel.rectTransform.sizeDelta = new Vector2(880f, 1280f);
            panel.color = new Color(110f / 255f, 170f / 255f, 255f / 255f, 0.34f);

            var cardFill = CreateImage(panel.transform, "Fill", UiSprites.RoundedRect(38, 2));
            Stretch(cardFill.rectTransform, 3f, -3f, -3f, 3f);
            cardFill.color = new Color(14f / 255f, 20f / 255f, 28f / 255f, 0.995f);

            var title = CreateText(panel.transform, "Title", "使用说明", 44, TextMain, TextAnchor.MiddleLeft);
            title.rectTransform.anchorMin = new Vector2(0f, 1f);
            title.rectTransform.anchorMax = new Vector2(0f, 1f);
            title.rectTransform.pivot = new Vector2(0f, 1f);
            title.rectTransform.sizeDelta = new Vector2(400f, 80f);
            title.rectTransform.anchoredPosition = new Vector2(36f, -24f);

            var close = CreateButton(panel.transform, "Close", "✕", 36, new Color(1f, 1f, 1f, 0.08f));
            var closeRect = close.GetComponent<RectTransform>();
            closeRect.anchorMin = new Vector2(1f, 1f);
            closeRect.anchorMax = new Vector2(1f, 1f);
            closeRect.pivot = new Vector2(1f, 1f);
            closeRect.sizeDelta = new Vector2(80f, 80f);
            closeRect.anchoredPosition = new Vector2(-20f, -20f);
            close.onClick.AddListener(CloseHelp);

            var scrollGo = CreateRect(panel.transform, "Scroll");
            Stretch(scrollGo, 30f, -72f, 108f, 30f);

            var scroll = scrollGo.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 40f;

            var viewport = CreateRect(scrollGo, "Viewport");
            Stretch(viewport, 0f, 0f, 0f, 0f);
            viewport.gameObject.AddComponent<RectMask2D>();
            // 空白处也可拖动；否则手指落在说明文字空白区时 ScrollRect 收不到事件
            var viewportHit = viewport.gameObject.AddComponent<Image>();
            viewportHit.color = new Color(1f, 1f, 1f, 0f);
            viewportHit.raycastTarget = true;

            var content = CreateRect(viewport, "Content");
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.anchoredPosition = Vector2.zero;
            content.sizeDelta = Vector2.zero;

            var layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 18f;
            layout.childControlHeight = true;
            layout.childControlWidth = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            layout.padding = new RectOffset(24, 24, 12, 24);

            var fitter = content.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            scroll.viewport = viewport;
            scroll.content = content;
            var helpBarGo = AddVerticalScrollbar(scroll, panel.rectTransform, 108f);
            _helpScrollbar = helpBarGo != null ? helpBarGo.GetComponent<Scrollbar>() : null;

            _helpScroll = scroll;
            _helpContent = content;
            _helpLoaded = false;
            _helpLoadRoutine = null;
            AddHelpText("Body", "正在加载使用说明…", 32, TextMain);
            LoadHelpGuide();

            _helpRoot.SetActive(false);
        }

        private const float HelpBodyWrapWidth = 728f;

        private sealed class HelpWrapPiece
        {
            public string Text;
            public bool Space;
        }

        private sealed class HelpWrapAtom
        {
            public string Text;
            public bool Space;
            public bool Opening;
            public bool Closing;
            public bool Bullet;
        }

        private void AddHelpText(string name, string text, int fontSize, Color color)
        {
            if (_helpContent == null) return;
            var label = CreateText(_helpContent, name, text, fontSize, color, TextAnchor.UpperLeft);
            label.lineSpacing = 1.35f;
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.supportRichText = false;
            label.raycastTarget = false;
            if (name == "Body" || name.StartsWith("HelpBody_", StringComparison.Ordinal))
            {
                label.text = WrapHelpBodyText(label, text, HelpBodyWrapWidth);
            }
        }

        private static bool IsHelpSpace(char c)
        {
            return c == '\u00A0' || c == '\t' || char.IsWhiteSpace(c);
        }

        private static bool IsHelpOpeningPunct(char c)
        {
            return "（《「『【〔〈“‘".IndexOf(c) >= 0;
        }

        private static bool IsHelpClosingPunct(char c)
        {
            return "，。；：、！？）》」』】〕〉”’".IndexOf(c) >= 0;
        }

        private static bool IsHelpTokenChar(char c)
        {
            if (c == '\u2013') return true;
            if (c >= 0x2E80) return false;
            return !IsHelpSpace(c) && !IsHelpOpeningPunct(c) && !IsHelpClosingPunct(c);
        }

        private static bool IsHelpGlueMarker(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            var end = text.EndsWith("/", StringComparison.Ordinal)
                ? text.EndsWith("GB/", StringComparison.Ordinal) ? text.Length - 3 : -1
                : text.EndsWith("GB", StringComparison.Ordinal) ? text.Length - 2
                : text.EndsWith(".", StringComparison.Ordinal) ? text.Length - 1 : -1;
            if (end <= 0) return false;
            for (var i = 0; i < end; i++)
            {
                if (text[i] < '0' || text[i] > '9') return false;
            }
            return true;
        }

        private static void AddHelpTextPiece(List<HelpWrapPiece> pieces, string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            pieces.Add(new HelpWrapPiece { Text = text, Space = false });
        }

        private static void AddHelpSpacePiece(List<HelpWrapPiece> pieces, string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (pieces.Count > 0 && pieces[pieces.Count - 1].Space)
            {
                pieces[pieces.Count - 1].Text += text;
                return;
            }
            pieces.Add(new HelpWrapPiece { Text = text, Space = true });
        }

        private static void AppendHelpClosingPunct(List<HelpWrapPiece> pieces, ref StringBuilder pending, string closing)
        {
            if (pending.Length > 0)
            {
                pending.Append(closing);
                AddHelpTextPiece(pieces, pending.ToString());
                pending.Clear();
                return;
            }
            if (pieces.Count > 0 && !pieces[pieces.Count - 1].Space)
            {
                pieces[pieces.Count - 1].Text += closing;
                return;
            }
            pending.Append(closing);
        }

        private static List<HelpWrapPiece> TokenizeHelpLine(string line, out string indent)
        {
            var pieces = new List<HelpWrapPiece>();
            var start = 0;
            while (start < line.Length && IsHelpSpace(line[start])) start++;
            indent = line.Substring(0, start);
            var pending = new StringBuilder();
            var i = start;
            while (i < line.Length)
            {
                var c = line[i];
                if (IsHelpSpace(c))
                {
                    var j = i + 1;
                    while (j < line.Length && IsHelpSpace(line[j])) j++;
                    var space = line.Substring(i, j - i);
                    if (pending.Length > 0) pending.Append(space);
                    else AddHelpSpacePiece(pieces, space);
                    i = j;
                    continue;
                }
                if (c == '·')
                {
                    if (i == start)
                    {
                        pending.Append(c);
                    }
                    else if (pending.Length > 0)
                    {
                        pending.Append(c);
                    }
                    else
                    {
                        var lastText = pieces.Count - 1;
                        while (lastText >= 0 && pieces[lastText].Space) lastText--;
                        if (lastText >= 0) pieces[lastText].Text += c;
                        else pending.Append(c);
                    }
                    i++;
                    continue;
                }
                if (IsHelpOpeningPunct(c))
                {
                    pending.Append(c);
                    i++;
                    continue;
                }
                if (IsHelpClosingPunct(c))
                {
                    AppendHelpClosingPunct(pieces, ref pending, c.ToString());
                    i++;
                    continue;
                }
                if (IsHelpTokenChar(c))
                {
                    var j = i + 1;
                    while (j < line.Length && line[j] != '·' && IsHelpTokenChar(line[j])) j++;
                    var token = line.Substring(i, j - i);
                    if (pending.Length > 0)
                    {
                        pending.Append(token);
                        AddHelpTextPiece(pieces, pending.ToString());
                        pending.Clear();
                    }
                    else if (IsHelpGlueMarker(token))
                    {
                        pending.Append(token);
                    }
                    else
                    {
                        AddHelpTextPiece(pieces, token);
                    }
                    i = j;
                    continue;
                }
                if (pending.Length > 0)
                {
                    pending.Append(c);
                    AddHelpTextPiece(pieces, pending.ToString());
                    pending.Clear();
                }
                else
                {
                    AddHelpTextPiece(pieces, c.ToString());
                }
                i++;
            }
            if (pending.Length > 0) AddHelpTextPiece(pieces, pending.ToString());
            return pieces;
        }

        private static List<HelpWrapPiece> SplitHelpLongPieces(List<HelpWrapPiece> pieces, float maxWidth,
            Func<string, float> measure)
        {
            var result = new List<HelpWrapPiece>();
            foreach (var piece in pieces)
            {
                if (piece.Space || measure(piece.Text) <= maxWidth)
                {
                    result.Add(piece);
                    continue;
                }
                var text = piece.Text;
                var start = 0;
                while (start < text.Length)
                {
                    var maxEnd = start;
                    for (var e = start + 1; e <= text.Length; e++)
                    {
                        if (measure(text.Substring(start, e - start)) <= maxWidth) maxEnd = e;
                        else break;
                    }
                    if (maxEnd <= start) maxEnd = start + 1;
                    if (maxEnd < text.Length)
                    {
                        for (var k = maxEnd; k > start + 1; k--)
                        {
                            var prev = text[k - 1];
                            if (prev == '/' || prev == '-' || prev == '_' || prev == '.'
                                || prev == '?' || prev == '&' || prev == '=' || prev == '#')
                            {
                                maxEnd = k;
                                break;
                            }
                        }
                    }
                    result.Add(new HelpWrapPiece { Text = text.Substring(start, maxEnd - start), Space = false });
                    start = maxEnd;
                }
            }
            return result;
        }

        private static string WrapHelpBodyText(Text label, string raw, float width)
        {
            if (string.IsNullOrEmpty(raw)) return raw;
            var settings = label.GetGenerationSettings(new Vector2(width, 0f));
            var measureSettings = settings;
            measureSettings.horizontalOverflow = HorizontalWrapMode.Overflow;
            measureSettings.verticalOverflow = VerticalWrapMode.Overflow;
            measureSettings.generationExtents = new Vector2(0f, 0f);
            var generator = new TextGenerator();
            var cache = new Dictionary<string, float>();
            Func<string, float> measure = s =>
            {
                if (string.IsNullOrEmpty(s)) return 0f;
                if (cache.TryGetValue(s, out var cached)) return cached;
                var w = generator.GetPreferredWidth(s, measureSettings);
                cache[s] = w;
                return w;
            };
            var scale = label.canvas != null ? Mathf.Max(0.01f, label.canvas.scaleFactor) : 1f;
            var limit = Mathf.Max(80f, (width - 12f) * scale);
            var sourceLines = raw.Split('\n');
            var sb = new StringBuilder();
            for (var lineIndex = 0; lineIndex < sourceLines.Length; lineIndex++)
            {
                if (lineIndex > 0) sb.Append('\n');
                var line = sourceLines[lineIndex];
                if (line.Length == 0) continue;
                var pieces = TokenizeHelpLine(line, out var indent);
                if (pieces.Count == 0)
                {
                    sb.Append(indent);
                    continue;
                }
                pieces = SplitHelpLongPieces(pieces, limit, measure);
                sb.Append(indent);
                var lineWidth = measure(indent);
                var hasContent = false;
                var pendingSpace = string.Empty;
                foreach (var piece in pieces)
                {
                    if (piece.Space)
                    {
                        pendingSpace += piece.Text;
                        continue;
                    }
                    var unitWidth = measure(piece.Text);
                    var spaceWidth = pendingSpace.Length > 0 ? measure(pendingSpace) : 0f;
                    if (hasContent && lineWidth + spaceWidth + unitWidth > limit)
                    {
                        if (pendingSpace.Length > 0) sb.Append(pendingSpace);
                        sb.Append('\n');
                        lineWidth = 0f;
                        hasContent = false;
                        pendingSpace = string.Empty;
                        spaceWidth = 0f;
                    }
                    if (hasContent && pendingSpace.Length > 0)
                    {
                        sb.Append(pendingSpace);
                        lineWidth += spaceWidth;
                    }
                    sb.Append(piece.Text);
                    lineWidth += unitWidth;
                    hasContent = true;
                    pendingSpace = string.Empty;
                }
            }
            return sb.ToString();
        }

        private void LoadHelpGuide()
        {
            if (_helpLoaded) return;
            var path = Path.Combine(Application.streamingAssetsPath, "help-user-guide.txt");
            if (path.Contains("://"))
            {
                if (_helpLoadRoutine == null) _helpLoadRoutine = StartCoroutine(LoadHelpGuideRoutine(path));
                return;
            }
            try
            {
                ApplyHelpGuide(File.ReadAllText(path, Encoding.UTF8));
            }
            catch (Exception e)
            {
                Debug.LogError("CI_HELP load fail=" + e.Message);
                ApplyHelpGuideFallback();
            }
        }

        private IEnumerator LoadHelpGuideRoutine(string path)
        {
            using (var request = UnityWebRequest.Get(path))
            {
                yield return request.SendWebRequest();
                _helpLoadRoutine = null;
                if (request.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogError("CI_HELP load fail=" + request.error);
                    ApplyHelpGuideFallback();
                    yield break;
                }
                ApplyHelpGuide(request.downloadHandler.text);
            }
        }

        private void ApplyHelpGuideFallback()
        {
            ApplyHelpGuide("使用说明加载失败，请重新打开设置重试。\n\n【参考与致谢】\n" +
                "本程序的互动玩法参考了 Rockau/DeepFish-desktop-pet：PolyForm Noncommercial License 1.0.0（源码公开、非商业使用；不是 OSI 定义的开源）。" +
                "本项目不包含其源代码、可执行文件或资源文件，相关功能为独立实现、仅作非商业用途；其许可要求保留：" +
                "Required Notice: Copyright (c) 2026 Rockau。");
        }

        private void ApplyHelpGuide(string raw)
        {
            ApplyHelpGuide(raw, null);
        }

        private void ApplyHelpGuide(string raw, Action<GameObject> beforeDestroy)
        {
            _helpLoaded = true;
            if (_helpContent == null) return;
            for (var i = _helpContent.childCount - 1; i >= 0; i--)
            {
                var child = _helpContent.GetChild(i).gameObject;
                // Destroy 在运行时延迟到帧末；先立刻隐藏并从布局剔除，避免新旧文本同帧残留。
                child.SetActive(false);
                if (beforeDestroy != null) beforeDestroy(child);
                if (Application.isPlaying) Destroy(child); else DestroyImmediate(child);
            }
            var text = (raw ?? string.Empty).Replace("\r\n", "\n").Replace("\r", "\n");
            if (string.IsNullOrWhiteSpace(text))
            {
                AddHelpText("HelpBody_0", "使用说明暂不可用，请重新打开设置重试。", 32, TextMain);
                return;
            }
            var lines = text.Split('\n');
            var body = new List<string>();
            var bodyIndex = 0;
            var headingIndex = 0;
            var subIndex = 0;
            var firstContent = true;
            Action flush = () =>
            {
                while (body.Count > 0 && body[body.Count - 1] == string.Empty) body.RemoveAt(body.Count - 1);
                if (body.Count == 0) return;
                AddHelpText("HelpBody_" + bodyIndex++, string.Join("\n", body), 32, TextMain);
                body.Clear();
            };
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i].TrimEnd();
                var trimmed = line.Trim();
                if (firstContent && trimmed.Length > 0)
                {
                    firstContent = false;
                    if (trimmed == "手机端使用说明") continue;
                }
                if (trimmed.Length == 0)
                {
                    if (body.Count > 0 && body[body.Count - 1] != string.Empty) body.Add(string.Empty);
                    continue;
                }
                if (trimmed.StartsWith("【", StringComparison.Ordinal) && trimmed.EndsWith("】", StringComparison.Ordinal))
                {
                    flush();
                    AddHelpText("HelpHeading_" + headingIndex++, trimmed, 40, new Color(0.62f, 0.84f, 1f, 1f));
                    continue;
                }
                if (trimmed.StartsWith("〔", StringComparison.Ordinal) && trimmed.EndsWith("〕", StringComparison.Ordinal))
                {
                    flush();
                    AddHelpText("HelpSubHeading_" + subIndex++, trimmed, 34, new Color(0.60f, 0.76f, 0.96f, 1f));
                    continue;
                }
                body.Add(line);
            }
            flush();
            Canvas.ForceUpdateCanvases();
            ResetHelpScrollTop();
        }

        private void ResetHelpScrollTop()
        {
            if (_helpScroll == null) return;
            _helpScroll.verticalNormalizedPosition = 1f;
            if (_helpScrollbar != null) _helpScrollbar.value = 1f;
        }

        public void OpenHelp()
        {
            if (_helpRoot != null)
            {
                LoadHelpGuide();
                _helpRoot.SetActive(true);
                _helpRoot.transform.SetAsLastSibling();
                if (_helpContent != null) LayoutRebuilder.ForceRebuildLayoutImmediate(_helpContent);
                Canvas.ForceUpdateCanvases();
                ResetHelpScrollTop();
            }
        }

        public void CloseHelp()
        {
            if (_helpRoot != null)
            {
                _helpRoot.SetActive(false);
            }
        }

        public ScrollRect HelpScrollForTest
        {
            get { return _helpScroll; }
        }

        public RectTransform HelpContentForTest
        {
            get { return _helpContent; }
        }

        public Scrollbar HelpScrollbarForTest
        {
            get { return _helpScrollbar; }
        }

        public void ApplyHelpGuideForTest(string raw, out int oldChildCount, out bool allOldInactive)
        {
            oldChildCount = _helpContent != null ? _helpContent.childCount : 0;
            var inactive = true;
            ApplyHelpGuide(raw, child =>
            {
                if (child != null && child.activeSelf) inactive = false;
            });
            allOldInactive = inactive;
        }

        public bool ClickHelpCloseButtonForTest()
        {
            if (_helpRoot == null) return false;
            var close = _helpRoot.transform.Find("HelpCard/Close");
            var button = close != null ? close.GetComponent<Button>() : null;
            if (button == null) return false;
            button.onClick.Invoke();
            return true;
        }

        public bool ClickHelpButtonForTest(bool emptyState)
        {
            var button = emptyState ? _emptyHelpButton : _helpRowButton;
            if (button == null) return false;
            button.onClick.Invoke();
            return true;
        }

        /// <summary>Editor 布局调参：销毁运行时构建的 UI，按当前 Layout 重建。</summary>
        public void RebuildLayout()
        {
            if (_panelRoot == null)
            {
                return;
            }

            var perfRebuild = System.Diagnostics.Stopwatch.StartNew();
            _rebuildCount++;
            var wasOpen = IsOpen;
            var selected = _selected;
            var listWasOpen = _modelListOpen;
            var popupWasOpen = _popupRoot != null && _popupRoot.gameObject.activeInHierarchy;
            CommitAndDeactivateAiLabelInputs();

            for (var i = _panelRoot.childCount - 1; i >= 0; i--)
            {
                UnityEngine.Object.DestroyImmediate(_panelRoot.GetChild(i).gameObject);
            }

            if (_popupRoot != null)
            {
                UnityEngine.Object.DestroyImmediate(_popupRoot.gameObject);
            }

            if (_helpRoot != null)
            {
                UnityEngine.Object.DestroyImmediate(_helpRoot.gameObject);
            }

            ResetPresetUiState();
            ResetAiLabelUiState();
            _rows.Clear();
            _groups.Clear();
            _segments.Clear();
            _actionRows.Clear();
            _expressionChips.Clear();
            _selectedExpression = string.Empty;
            _pickerRows.Clear();
            _expressionRows.Clear();
            _modelRowGroups.Clear();
            _modelGateRows.Clear();
            ClearThumbnailCaches();
            _modelListRows.Clear();
            _modelListBuilt = false;
            _modelListSignature = string.Empty;
            if (_switchOverlay != null) DestroyImmediate(_switchOverlay);
            if (_switchErrorCard != null) DestroyImmediate(_switchErrorCard);
            _switchOverlay = null;
            _switchOverlayText = null;
            _switchErrorCard = null;
            _switchErrorCardText = null;
            _aiLabelsDirty = true;
            _emptyModelRowGroups.Clear();
            _emptyPlaceholderGroups.Clear();
            _emptyDisabledRows.Clear();
            _pickerScrollbar = null;
            _popupScrollbar = null;
            _panelScrollbar = null;
            _panelScroll = null;
            _modelListScrollbar = null;
            _pickerOpen = false;
            _pickerOnPick = null;
            _pickerRoot = null;
            _pickerContent = null;
            _pickerScroll = null;
            _pokeHeadValue = null;
            _pokeBodyValue = null;

            _panelContent = null;
            _circleRowRoot = null;
            _circleContent = null;
            _circleScroll = null;
            _pager = null;
            _popupRoot = null;
            _popupCard = null;
            _popupContent = null;
            _popupTitle = null;
            _popupScroll = null;
            _helpRoot = null;
            _helpScroll = null;
            _helpScrollbar = null;
            _helpContent = null;
            _helpRowButton = null;
            _helpLoaded = false;
            _helpLoadRoutine = null;
            _restoreButton = null;
            _quitButton = null;
            _bondValue = null;
            _pifuCurrent = null;
            _pifuCounts = null;
            _pifuReady = null;
            _importHint = null;
            _selected = string.Empty;

            BuildPanel();

            if (wasOpen)
            {
                _panelRoot.gameObject.SetActive(true);
                RefreshAll();
                if (listWasOpen && _modelListRoot != null)
                {
                    _modelListOpen = true;
                    OpenModelListCore();
                }
                else if (popupWasOpen && !string.IsNullOrEmpty(selected))
                {
                    SelectGroup(selected);
                }
            }
            _modelUiDirty = false;
            _modelUiRebuildPending = false;
            if (_switching) ShowSwitchOverlay();
            Debug.Log("CI_UI_REBUILD total=" + perfRebuild.Elapsed.TotalMilliseconds.ToString("F1")
                + " wasOpen=" + wasOpen + " listWasOpen=" + listWasOpen
                + " selected=" + (string.IsNullOrEmpty(selected) ? "-" : selected));
        }

        // ------------------------------------------------------------------ 状态刷新

        private Row FindSwitch(string label)
        {
            foreach (var row in _rows)
            {
                if (row.Kind == RowKind.Switch && row.Label == label)
                {
                    return row;
                }
            }

            return null;
        }

        private GroupInfo FindGroup(string name)
        {
            foreach (var group in _groups)
            {
                if (group.Name == name)
                {
                    return group;
                }
            }

            return null;
        }

        private void SetSwitch(Row row, bool value)
        {
            row.Set(value);
            _saveDirty = true;
            RefreshSwitch(row);
            SettingsStore.Save();
        }

        private void RefreshSwitch(Row row)
        {
            var on = row.Get();
            if (row.Track != null)
            {
                row.Track.color = on ? SwitchOnColor : SwitchOffColor;
            }

            if (row.Knob != null)
            {
                var width = 44f * Dp;
                var knob = 20f * Dp;
                row.Knob.anchoredPosition = new Vector2(on ? width - knob - 3f : 3f, 0f);
            }
        }

        private void RefreshVisibleGroup(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return;
            }

            foreach (var row in _rows)
            {
                if (row.Group != name) continue;
                switch (row.Kind)
                {
                    case RowKind.Switch:
                        RefreshSwitch(row);
                        break;
                    case RowKind.Slider:
                        if (row.SliderGet != null && row.Slider != null)
                        {
                            var value = row.SliderGet();
                            row.Slider.SetValueWithoutNotify(value);
                            if (row.ValueText != null)
                            {
                                row.ValueText.text = value.ToString(row.SliderFormat) + row.SliderSuffix;
                            }
                        }

                        break;
                    default:
                        throw new ArgumentOutOfRangeException();
                }
            }

            foreach (var segment in _segments)
            {
                if (segment.Group == name) RefreshSegments(segment);
            }

            switch (name)
            {
                case "互动":
                    RefreshBondUi();
                    RefreshPifuInfo();
                    RefreshPokeExpressionRows();
                    RefreshTalkFixedUi();
                    break;
                case "表情控制":
                    RefreshExpressionChips();
                    EnsureAiLabelInputsForGroup(name);
                    if (_aiLabelsDirty || _aiLabelModelId != CurrentAiLabelModelId())
                    {
                        RefreshAiLabelRows();
                        _aiLabelsDirty = false;
                    }
                    break;
                case "动作控制":
                    RefreshActionRows();
                    EnsureAiLabelInputsForGroup(name);
                    if (_aiLabelsDirty || _aiLabelModelId != CurrentAiLabelModelId())
                    {
                        RefreshAiLabelRows();
                        _aiLabelsDirty = false;
                    }
                    break;
                case PresetTexts.GroupName:
                    RefreshPresetCardState();
                    break;
                case "待机动作":
                    RefreshModelFeatureGating();
                    break;
                case "显示":
                    RefreshModelFeatureGating();
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(name), name, "未配置刷新逻辑的分组");
            }
        }

        private void RefreshAll()
        {
            foreach (var row in _rows)
            {
                switch (row.Kind)
                {
                    case RowKind.Switch:
                        RefreshSwitch(row);
                        break;
                    case RowKind.Slider:
                        if (row.SliderGet != null && row.Slider != null)
                        {
                            var value = row.SliderGet();
                            row.Slider.SetValueWithoutNotify(value);
                            if (row.ValueText != null)
                            {
                                row.ValueText.text = value.ToString(row.SliderFormat) + row.SliderSuffix;
                            }
                        }

                        break;
                    default:
                        throw new ArgumentOutOfRangeException();
                }
            }

            foreach (var segment in _segments)
            {
                RefreshSegments(segment);
            }

            RefreshBondUi();

            RefreshPifuInfo();
            RefreshBondUi();
            RefreshActionRows();
            RefreshExpressionChips();
            RefreshAiLabelRows();
            RefreshPokeExpressionRows();
            RefreshPresetCardState();
        }

        private void ApplySettings()
        {
            var settings = SettingsStore.Current;
            if (settings == null)
            {
                return;
            }

            var interact = FindInteract();
            if (interact != null)
            {
                interact.InputEnabled = settings.pokeEnabled;
            }

            if (_bubble != null)
            {
                _bubble.enabled = settings.bubbleEnabled;
            }

            if (_idle != null)
            {
                _idle.SetSway(settings.swayEnabled);
                _idle.SetBreathing(settings.breathingEnabled);
                _idle.SetBlinking(settings.blinkEnabled);
            }

            var blinkHost = FindModelHost();
            if (blinkHost != null)
            {
                blinkHost.SetExternalBlinking(settings.blinkEnabled);
            }

            if (_mouth != null)
            {
                _mouth.Rate = settings.mouthRate;
            }

            if (_chatter != null)
            {
                _chatter.Period = settings.bubblePeriod;
            }

            ApplyFraming();
        }

        private void ApplyFraming()
        {
            if (_modelZoom != null)
            {
                _modelZoom.ApplyFromSettings();
            }
        }

        // ------------------------------------------------------------------ 工具

        private RectTransform CreateRect(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        private static void AddViewportRaycast(RectTransform viewport)
        {
            var hit = viewport.gameObject.AddComponent<Image>();
            hit.color = new Color(0f, 0f, 0f, 0f);
            hit.raycastTarget = true;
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
            text.text = content;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;

            var shadow = go.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, Layout.textShadowAlpha);
            shadow.effectDistance = new Vector2(0f, -2f);
            return text;
        }

        /// <summary>给玻璃块加立体感：底阴影 + 顶部高光 + 底部内阴影 + 细亮边。</summary>
        private void AddGlassEmboss(Image target, int radius)
        {
            if (Layout.glassStyle == 3)
            {
                var blueRim = CreateImage(target.transform, "BlueGlassRim",
                    UiSprites.RoundedOutline(radius, 1));
                Stretch(blueRim.rectTransform, 0.5f, -0.5f, 0.5f, -0.5f);
                blueRim.color = new Color(110f / 255f, 170f / 255f, 255f / 255f, 0.35f);
                blueRim.raycastTarget = false;
                blueRim.rectTransform.SetSiblingIndex(0);
                return;
            }

            if (Layout.glassStyle == 2)
            {
                var phoneRim = CreateImage(target.transform, "PhoneRim",
                    UiSprites.RoundedOutline(radius, Mathf.RoundToInt(Layout.liquidRimThickness)));
                Stretch(phoneRim.rectTransform, 0.5f, -0.5f, 0.5f, -0.5f);
                phoneRim.color = new Color(1f, 1f, 1f, Layout.phoneRimAlpha);
                phoneRim.raycastTarget = false;
                phoneRim.rectTransform.SetSiblingIndex(0);
                return;
            }

            if (Layout.glassStyle == 1)
            {
                var glow = CreateImage(target.transform, "GlassGlow", UiSprites.GlassGlow(radius));
                Stretch(glow.rectTransform, 0f, 0f, 0f, 0f);
                glow.color = new Color(1f, 1f, 1f, Layout.liquidGlowAlpha);
                glow.raycastTarget = false;
                glow.rectTransform.SetSiblingIndex(0);

                var glassRim = CreateImage(target.transform, "GlassRim",
                    UiSprites.RoundedOutline(radius, Mathf.RoundToInt(Layout.liquidRimThickness)));
                Stretch(glassRim.rectTransform, 0.5f, -0.5f, 0.5f, -0.5f);
                glassRim.color = new Color(1f, 1f, 1f, Layout.liquidRimAlpha);
                glassRim.raycastTarget = false;
                glassRim.rectTransform.SetSiblingIndex(1);
                return;
            }

            var shade = CreateImage(target.transform, "EmbossShade", UiSprites.FrostedRect(radius, 2, false));
            Stretch(shade.rectTransform, 2f, -2f, 2f, -2f);
            shade.color = new Color(0f, 0f, 0f, Layout.embossShadeAlpha);
            shade.raycastTarget = false;
            shade.rectTransform.SetSiblingIndex(0);

            var highlight = CreateImage(target.transform, "EmbossHighlight",
                UiSprites.FrostedRect(radius, 2, true));
            Stretch(highlight.rectTransform, 2f, -2f, 2f, -2f);
            highlight.color = new Color(1f, 1f, 1f, Layout.embossHighlightAlpha);
            highlight.raycastTarget = false;
            highlight.rectTransform.SetSiblingIndex(1);

            var rim = CreateImage(target.transform, "EmbossRim", UiSprites.RoundedOutline(radius, 2));
            Stretch(rim.rectTransform, 1f, -1f, 1f, -1f);
            rim.color = new Color(1f, 1f, 1f, Layout.embossRimAlpha);
            rim.raycastTarget = false;
            rim.rectTransform.SetSiblingIndex(2);
        }

        private void AddGlassShadow(Image target, RectTransform parent, int radius)
        {
            var rect = target.rectTransform;
            var shadow = CreateImage(parent, rect.name + "_Shadow", UiSprites.RoundedRect(radius, 2));
            var shadowRect = shadow.rectTransform;
            shadowRect.anchorMin = rect.anchorMin;
            shadowRect.anchorMax = rect.anchorMax;
            shadowRect.pivot = rect.pivot;
            shadowRect.sizeDelta = rect.sizeDelta + new Vector2(12f, 12f);
            var liquid = Layout.glassStyle == 1;
            var phone = Layout.glassStyle == 2;
            var blue = Layout.glassStyle == 3;
            shadowRect.anchoredPosition = rect.anchoredPosition + new Vector2(0f,
                -(phone || blue ? Layout.phoneShadowOffsetY
                    : liquid ? Layout.liquidShadowOffsetY : Layout.embossShadowOffsetY));
            shadowRect.SetSiblingIndex(rect.GetSiblingIndex());
            shadow.color = new Color(0f, 0f, 0f, phone || blue ? Layout.phoneShadowAlpha
                : liquid ? Layout.liquidShadowAlpha : Layout.embossShadowAlpha);
            shadow.raycastTarget = false;
        }

        private static bool IsSymbolGlyph(string label)
        {
            return label == "✕" || label == "‹" || label == "›";
        }

        private Button CreateButton(Transform parent, string name, string label, int size, Color color)
        {
            var image = CreateImage(parent, name, UiSprites.RoundedRect(24, 2));
            image.color = color;
            image.raycastTarget = true;

            var button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;

            var text = CreateText(image.transform, "Text", label, size, TextMain, TextAnchor.MiddleCenter);
            Stretch(text.rectTransform, 0f, 0f, 0f, 0f);
            text.alignByGeometry = Layout.symbolAlignByGeometry;
            var symbolOffset = IsSymbolGlyph(label) ? Layout.symbolTextOffsetY : 0f;
            text.rectTransform.anchoredPosition = new Vector2(0f, Layout.buttonTextOffsetY + symbolOffset);
            return button;
        }

        private static void AddMask(RectTransform rect)
        {
            var image = rect.gameObject.AddComponent<Image>();
            image.color = Color.white;
            image.raycastTarget = false;

            var mask = rect.gameObject.AddComponent<Mask>();
            mask.showMaskGraphic = false;
        }

        private static void Stretch(RectTransform rect, float left, float right, float top, float bottom)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(left, bottom);
            rect.offsetMax = new Vector2(right, -top);
        }
    }
}
