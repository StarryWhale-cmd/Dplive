using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using DeskPet.Import;
using DeskPet.Story;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DeskPet
{
    /// <summary>
    /// D-2 V1 多人剧场控制器：横屏双模型（A 主模型 + B 第二模型）+ 剧场聊天 UI + 语境视线 +
    /// 布局/设置/历史/切 B/退出释放。仅在 StoryLandscape 剧场会话内由 StoryView 创建。
    /// </summary>
    public sealed class MultiTheaterController : MonoBehaviour
    {
        private const float ActionFlashSeconds = 3.2f;
        private const float ActionMotionHoldSeconds = 2.6f;

        private StoryView _view;
        private ModelHost _aHost;
        private SecondModelHost _bHost;
        private MultiTheaterPanel _panel;
        private MultiTheaterSettings _settings;
        private MultiChatService _service = new MultiChatService();
        private MultiSettings _multiSettings = new MultiSettings();
        private MultiLayout _layout = new MultiLayout();

        private string _aId = string.Empty;
        private string _bId = string.Empty;
        private string _aName = MultiTexts.RoleAName;
        private string _bName = MultiTexts.RoleBName;

        private PetGaze _aGaze;
        private MouthSync _aMouth;
        private PetExpressions _aExpr;
        private PetIdleMotion _aMotion;
        private PetPresetRunner _aPresets;
        private ParamBridge _aBridge;

        private bool _initialized;
        private bool _open;
        private bool _exiting;
        private bool _loadingB;
        private bool _qualityReloading;
        private bool _qualityReloadPending;
        private bool _aChatFlashActive;
        private bool _aChatPresetActive;

        private Task<MultiTurnResult> _turnTask;
        private MultiTurnStart _turnStart;
        private bool _turnActive;
        private readonly MultiTurnGuard _turnGuard = new MultiTurnGuard();
        private bool _lastSendEnabled;
        private string _lastTypingRole = "__none";

        private float _gazeReturnAt;
        private bool _userGazeSuppressed;
        private bool _sceneLibrarySettingsWasOpen;
        private float _gazeReadbackAt;
        private string _gazeCue = "front";
        private readonly MultiSpeechQueue _speechQueue = new MultiSpeechQueue();

        private Vector3 _aBaseScale = Vector3.one;
        private Vector3 _bBaseScale = Vector3.one;
        private bool _aBaseSaved;
        private bool _layoutPending;
        private int _lastScreenW;
        private int _lastScreenH;
        private string _lastLayoutLog = string.Empty;
        private Rect _lastVpA;
        private Rect _lastVpB;

        private int _selectedRole;
        private bool _dragging;
        private int _dragRole;
        private Vector2 _dragStartViewport;
        private float _dragStartFraction;
        private float _dragStartOffset;
        private bool _dragMoved;
        private bool _pinching;
        private float _pinchStartDist = 1f;
        private float _pinchStartScale = 1f;
        private int _pinchRole;

        private bool _avatarPending;
        private bool _importPending;
        private bool _exportPending;
        private bool _backgroundPickPending;
        private bool _theaterLoading;
        private string _loadingTargetId = string.Empty;
        private int _theaterLoadGeneration;
        private int _stageInputBlockUntilFrame;
        private string _currentTheaterId = string.Empty;
        private MultiTheaterInfo _theaterRecord = new MultiTheaterInfo();
        private string _desktopActiveModelId = string.Empty;

        public bool IsTheaterActive { get { return _open; } }
        public string ModelAId { get { return _aId; } }
        public string ModelBId { get { return _bId; } }
        public string NameA { get { return _aName; } }
        public string NameB { get { return _bName; } }
        public MultiSettings CurrentSettings { get { return _multiSettings; } }
        public MultiLayout CurrentLayout { get { return _layout; } }
        public MultiTheaterPanel Panel { get { return _panel; } }
        public MultiTheaterSettings Settings { get { return _settings; } }
        public SecondModelHost SecondHost { get { return _bHost; } }
        public MultiChatService ChatService { get { return _service; } }
        public bool IsLoadingSecondModel { get { return _loadingB; } }
        private bool IsLoadBusy { get { return _theaterLoading || _qualityReloading; } }
        private bool CanStartOperation
        {
            get { return MultiTheaterLoadGate.CanStartOperation(_theaterLoading, _qualityReloading, _exiting); }
        }
        public bool IsTheaterLoading { get { return IsLoadBusy; } }
        public MultiTheaterInfo CurrentTheater { get { return _theaterRecord != null ? _theaterRecord.Clone() : null; } }
        public StoryFontSettings CurrentFonts
        {
            get
            {
                if (_theaterRecord != null && _theaterRecord.font != null)
                {
                    return new StoryFontSettings
                    {
                        family = _theaterRecord.font.family,
                        size = _theaterRecord.font.size,
                        line = _theaterRecord.font.line
                    };
                }

                return new StoryFontSettings();
            }
        }
        public string CurrentTheaterId { get { return _currentTheaterId; } }
        public string BackgroundLabel
        {
            get
            {
                if (_theaterRecord == null) return "默认";
                if (string.Equals(_theaterRecord.bgPreset, MultiBackgroundStore.PresetCustom,
                        StringComparison.Ordinal))
                {
                    return MultiTexts.TheaterBackgroundLabelCustom;
                }

                return BackgroundPresetName(_theaterRecord.bgPreset);
            }
        }
        public bool HasBuiltInModel { get { return _aHost != null && _aHost.HasBuiltInModel; } }
        public bool IsTurnActive { get { return _turnActive; } }
        public string GazeCue { get { return _gazeCue; } }
        public string SpeechActiveRoleForTest { get { return _speechQueue.Active != null ? _speechQueue.Active.Role : string.Empty; } }
        public int SpeechPendingCountForTest { get { return _speechQueue.PendingCount; } }
        public float SpeechActiveEndAtForTest { get { return _speechQueue.Active != null ? _speechQueue.Active.EndAt : 0f; } }
        public float GazeReturnAtForTest { get { return _gazeReturnAt; } }
        public int SelectedRole { get { return _selectedRole; } }
        public Rect LastViewportA { get { return _lastVpA; } }
        public Rect LastViewportB { get { return _lastVpB; } }
        public PetGaze AGazeForTest { get { return _aGaze; } }

        public void Initialize(StoryView view)
        {
            if (_initialized) return;
            _initialized = true;
            _view = view;
            _aHost = view != null ? view.Host : null;
            if (_aHost == null) _aHost = FindObjectOfType<ModelHost>();
            _aId = _aHost != null ? (_aHost.CurrentId ?? string.Empty) : string.Empty;
            _desktopActiveModelId = SettingsStore.Current != null ? SettingsStore.Current.activeModelId ?? string.Empty : string.Empty;
            _aGaze = _aHost != null ? _aHost.GetComponent<PetGaze>() : null;
            if (_aGaze == null) _aGaze = FindObjectOfType<PetGaze>();
            SetUserGazeSuppressed(true);
            _aMouth = _aHost != null ? _aHost.GetComponent<MouthSync>() : null;
            if (_aMouth == null) _aMouth = FindObjectOfType<MouthSync>();
            _aExpr = _aHost != null ? _aHost.GetComponent<PetExpressions>() : null;
            if (_aExpr == null) _aExpr = FindObjectOfType<PetExpressions>();
            _aMotion = _aHost != null ? _aHost.GetComponent<PetIdleMotion>() : null;
            if (_aMotion == null) _aMotion = FindObjectOfType<PetIdleMotion>();
            _aPresets = _aHost != null ? _aHost.GetComponent<PetPresetRunner>() : null;
            if (_aPresets == null) _aPresets = FindObjectOfType<PetPresetRunner>();
            _aBridge = _aHost != null ? _aHost.GetComponent<ParamBridge>() : null;
            if (_aBridge == null && _aMouth != null) _aBridge = _aMouth.GetComponent<ParamBridge>();

            _multiSettings = ChatConfigStore.LoadMultiSettings();
            if (!MultiBudget.Active)
            {
                MultiBudget.Activate(_multiSettings.multiQuality, SystemInfo.systemMemorySize);
            }

            if (!MultiTheaterSession.Active)
            {
                MultiTheaterSession.Entered();
            }

            var hostGo = new GameObject("SecondModelHostRoot");
            hostGo.transform.SetParent(transform, false);
            _bHost = hostGo.AddComponent<SecondModelHost>();

            var pendingA = MultiTheaterSession.PendingAModelId;
            var pendingB = MultiTheaterSession.PendingBModelId;
            ChatConfigStore.EnsureMultiTheaters(string.IsNullOrEmpty(pendingA) ? _aId : pendingA, pendingB);
            var target = ChatConfigStore.GetCurrentMultiTheater();
            if (target == null)
            {
                target = new MultiTheaterInfo
                {
                    id = "s1",
                    title = ChatConfigStore.DefaultTheaterTitle,
                    modelAId = _aId,
                    modelAName = ChatConfigStore.MultiModelDisplayName(_aId),
                    modelBId = pendingB,
                    modelBName = ChatConfigStore.MultiModelDisplayName(pendingB)
                };
            }

            _theaterRecord = target.Clone();
            _currentTheaterId = target.id;

            var panelGo = new GameObject("MultiTheaterPanel");
            panelGo.transform.SetParent(transform, false);
            _panel = panelGo.AddComponent<MultiTheaterPanel>();
            _panel.Initialize(view != null ? view.UiFont : null, this);
            _panel.SendHandler = TrySendFromPanel;
            _panel.CancelHandler = CancelTurn;
            _panel.SettingsHandler = OpenSettings;
            _panel.ExitHandler = () => ExitTheater("exit-button");

            var settingsGo = new GameObject("MultiTheaterSettings", typeof(RectTransform));
            settingsGo.transform.SetParent(_panel.RootForTest, false);
            _settings = settingsGo.AddComponent<MultiTheaterSettings>();
            _settings.Initialize(_panel, view, this);

            _panel.Show();
            _panel.SetTitle(MultiTexts.TheaterTitle + " · " + MultiTexts.TheaterLoading);
            _panel.SetSendEnabled(false);
            if (string.IsNullOrEmpty(target.modelBId))
            {
                _panel.SetTitle(MultiTexts.TheaterTitle + " · " + MultiTexts.NoSecondTitle);
                Debug.LogWarning("CI_MULTI_B_GUARD fail reason=" + MultiModelGuard.ReasonEmpty
                    + " a=[" + target.modelAId + "]");
                _panel.ShowConfirmCard(MultiTexts.NoSecondTitle, MultiTexts.NoSecondMessage, "返回主界面",
                    () => ExitTheater("no-second-model"), backConfirms: true);
                return;
            }

            Debug.Log("CI_MULTI init a=[" + target.modelAId + "] b=[" + target.modelBId
                + "] theater=[" + target.id + "] budget=" + MultiBudget.Budget
                + " (multiQuality=" + _multiSettings.multiQuality + ")");
            StartInitialTheaterLoad(target);
        }

        // ------------------------------------------------------------------ B 生命周期

        // ------------------------------------------------------------------ V2 剧场加载 / 模型切换

        private void StartInitialTheaterLoad(MultiTheaterInfo target)
        {
            if (target == null) return;
            _theaterLoadGeneration++;
            var gen = _theaterLoadGeneration;
            _loadingTargetId = target.id;
            _theaterLoading = true;
            _open = false;
            if (_panel != null)
            {
                _panel.SetTitle(MultiTexts.TheaterTitle + " · " + MultiTexts.TheaterLoading);
                _panel.SetSendEnabled(false);
                _panel.ShowLoading(MultiTexts.TheaterLoading);
            }

            if (_settings != null) _settings.SetBusy(true);
            if (isActiveAndEnabled) StartCoroutine(InitialTheaterLoadRoutine(target.Clone(), gen));
            else InitialTheaterLoadBody(target.Clone(), gen);
        }

        private System.Collections.IEnumerator InitialTheaterLoadRoutine(MultiTheaterInfo target, int gen)
        {
            yield return null;
            if (!MultiTheaterLoadGuard.IsCurrent(target.id, _loadingTargetId, gen, _theaterLoadGeneration))
            {
                Debug.Log("CI_MULTI_LOAD stale kind=initial target=[" + target.id + "] gen=" + gen + "/"
                    + _theaterLoadGeneration);
                yield break;
            }

            string error;
            if (!ValidateTheaterModels(target, out error))
            {
                InitialTheaterLoadFailed(target, error);
                yield break;
            }

            if (!SwitchModelsForTarget(target, out error))
            {
                // 模型加载可能阻塞主线程：先保持遮罩一帧，吞掉加载期间排队的触摸
                yield return null;
                if (!MultiTheaterLoadGuard.IsCurrent(target.id, _loadingTargetId, gen, _theaterLoadGeneration))
                {
                    yield break;
                }

                InitialTheaterLoadFailed(target, error);
                yield break;
            }

            yield return null;
            if (!MultiTheaterLoadGuard.IsCurrent(target.id, _loadingTargetId, gen, _theaterLoadGeneration))
            {
                yield break;
            }

            CommitInitialTheaterLoad(target);
        }

        private void InitialTheaterLoadBody(MultiTheaterInfo target, int gen)
        {
            if (!MultiTheaterLoadGuard.IsCurrent(target.id, _loadingTargetId, gen, _theaterLoadGeneration)) return;
            string error;
            if (!ValidateTheaterModels(target, out error))
            {
                InitialTheaterLoadFailed(target, error);
                return;
            }

            string switchError;
            if (!SwitchModelsForTarget(target, out switchError))
            {
                InitialTheaterLoadFailed(target, switchError);
                return;
            }

            CommitInitialTheaterLoad(target);
        }

        private void CommitInitialTheaterLoad(MultiTheaterInfo target)
        {
            var prevA = _aId;
            if (!string.Equals(prevA ?? string.Empty, target.modelAId ?? string.Empty, StringComparison.Ordinal))
            {
                _aBaseSaved = false;
                _aBaseScale = Vector3.one;
            }

            _aId = target.modelAId ?? string.Empty;
            _bId = target.modelBId ?? string.Empty;
            _bBaseScale = _bHost != null && _bHost.ModelRoot != null ? _bHost.ModelRoot.localScale : Vector3.one;
            _multiSettings.lastBModelId = _bId;
            ChatConfigStore.SaveMultiSettings(_multiSettings);
            SeedGreetingsIfEmpty(target);
            ResetTheaterVisuals("enter");
            ApplyTheaterRecord(target, true);
            FinishTheaterLoad();
            ShowPendingGuardToast();
            var history = ChatConfigStore.LoadMultiTheaterHistory(_currentTheaterId);
            Debug.Log("CI_MULTI_B_READY a=[" + _aId + "] b=[" + _bId + "] theater=[" + _currentTheaterId
                + "] budget=" + (_bHost != null ? _bHost.TextureBudget : 0)
                + " loadMs=" + (_bHost != null ? _bHost.LastLoadMs : 0) + " history=" + history.Count);
            Debug.Log("CI_MULTI_THEATER_LOADED id=[" + _currentTheaterId + "] a=[" + _aId + "] b=[" + _bId
                + "] desktopActive=[" + _desktopActiveModelId + "]");
        }

        private void InitialTheaterLoadFailed(MultiTheaterInfo target, string error)
        {
            _theaterLoading = false;
            _qualityReloading = false;
            _qualityReloadPending = false;
            _loadingB = false;
            _loadingTargetId = string.Empty;
            _open = false;
            if (_panel != null)
            {
                _panel.HideLoading();
                _panel.SetTitle(MultiTexts.TheaterTitle + " · 加载失败");
                _panel.SetSendEnabled(false);
            }

            if (_settings != null) _settings.SetBusy(false);
            if (_view != null) _view.ConfigureSingleStageFallback();
            Debug.LogError("CI_MULTI_B_FAIL id=[" + (target != null ? target.modelBId : string.Empty)
                + "] theater=[" + (target != null ? target.id : string.Empty) + "] error=[" + error + "]");
            _turnGuard.Detach();
            if (_panel != null)
            {
                _panel.ShowConfirmCard(MultiTexts.TheaterLoadFailedTitle,
                    "剧场「" + (target != null ? target.title : string.Empty) + "」加载失败：" + error
                    + "\n当前数据未丢失；请检查模型是否完整，或返回主界面重试。",
                    "返回主界面", () => ExitTheater("load-failed"), backConfirms: true);
            }
        }

        private void ShowPendingGuardToast()
        {
            var reason = MultiTheaterSession.PendingBGuardReason;
            if (string.IsNullOrEmpty(reason) || _panel == null)
            {
                if (!string.IsNullOrEmpty(reason)) MultiTheaterSession.PendingBGuardReason = string.Empty;
                return;
            }

            var toast = MultiModelGuard.GuardToast(reason, _bName);
            if (!string.IsNullOrEmpty(toast)) _panel.ShowToast(toast, 4f);
            MultiTheaterSession.PendingBGuardReason = string.Empty;
        }

        private void FinishTheaterLoad()
        {
            _theaterLoading = false;
            _loadingB = false;
            _loadingTargetId = string.Empty;
            _stageInputBlockUntilFrame = Time.frameCount + 2;
            if (_panel != null)
            {
                _panel.HideLoading();
                var canSend = _open && !_exiting && _bHost != null && _bHost.IsLoaded && !_loadingB;
                _panel.SetSendEnabled(canSend);
                _lastSendEnabled = canSend;
            }

            if (_settings != null)
            {
                _settings.SetBusy(false);
                if (_settings.IsOpen) _settings.RefreshAll();
            }
        }

        private bool ValidateTheaterModels(MultiTheaterInfo info, out string error)
        {
            error = string.Empty;
            if (info == null)
            {
                error = "剧场不存在";
                return false;
            }

            if (string.Equals(info.modelAId ?? string.Empty, info.modelBId ?? string.Empty,
                    StringComparison.Ordinal))
            {
                error = MultiTexts.TheaterModelsInvalid;
                return false;
            }

            var ids = _bHost != null ? _bHost.AllModelIds() : new string[0];
            if (string.IsNullOrEmpty(info.modelAId))
            {
                if (!HasBuiltInModel)
                {
                    error = "角色 A 内置模型不存在或不可用";
                    return false;
                }
            }
            else if (!ContainsId(ids, info.modelAId))
            {
                error = "角色 A 模型不存在或不可用：" + info.modelAId;
                return false;
            }

            if (string.IsNullOrEmpty(info.modelBId) || !ContainsId(ids, info.modelBId))
            {
                error = "角色 B 模型不存在或不可用：" + info.modelBId;
                return false;
            }

            return true;
        }

        private static bool ContainsId(string[] ids, string id)
        {
            if (ids == null) return false;
            for (var i = 0; i < ids.Length; i++)
            {
                if (string.Equals(ids[i] ?? string.Empty, id ?? string.Empty, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private void ReleaseCurrentAForSwitch()
        {
            if (_aHost != null && _aHost.IsExternalLoaded)
            {
                Debug.Log("CI_MULTI_THEATER_RELEASE_A id=[" + (_aHost.CurrentId ?? string.Empty) + "]");
                _aHost.DestroyLoadedModel();
            }

            _aBaseSaved = false;
            _aBaseScale = Vector3.one;
        }

        /// <summary>
        /// 只切换 A/B 模型（不改变剧场记录）：模型相同直接返回；旧 B 先释放再载新 B，A 旧模型先释放再载新 A；
        /// 失败回滚旧模型并返回 false（不静默替换）。
        /// </summary>
        private bool SwitchModelsForTarget(MultiTheaterInfo target, out string error)
        {
            error = string.Empty;
            if (!ValidateTheaterModels(target, out error)) return false;
            var prevA = _aHost != null ? (_aHost.CurrentId ?? string.Empty) : string.Empty;
            var prevB = _bHost != null && _bHost.IsLoaded ? (_bHost.CurrentId ?? string.Empty) : string.Empty;
            var prevALoaded = _aHost != null && _aHost.CurrentModel != null;
            var prevBLoaded = _bHost != null && _bHost.IsLoaded;
            bool needA;
            bool needB;
            MultiTheaterModelSwap.Plan(prevA, prevB, target.modelAId, target.modelBId, out needA, out needB);
            if (!needA && !needB)
            {
                Debug.Log("CI_MULTI_THEATER_MODELS same a=[" + prevA + "] b=[" + prevB + "]");
                return true;
            }

            Debug.Log("CI_MULTI_THEATER_MODELS_SWITCH needA=" + needA + " needB=" + needB
                + " prevA=[" + prevA + "] prevB=[" + prevB + "] targetA=[" + target.modelAId
                + "] targetB=[" + target.modelBId + "]");
            if (needA && needB)
            {
                if (prevBLoaded) _bHost.Release("switch-theater");
                ReleaseCurrentAForSwitch();
                if (!_aHost.SwitchTo(target.modelAId))
                {
                    var aError = string.IsNullOrEmpty(_aHost.LastError) ? MultiTexts.UnknownError : _aHost.LastError;
                    error = "角色 A 模型加载失败：" + aError;
                    RollbackModels(prevA, prevB, prevALoaded, prevBLoaded, needA, needB);
                    return false;
                }

                string bError;
                if (!_bHost.SwitchTo(target.modelBId, out bError))
                {
                    error = "角色 B 模型加载失败：" + (string.IsNullOrEmpty(bError) ? MultiTexts.UnknownError : bError);
                    _bHost.Release("rollback");
                    RollbackModels(prevA, prevB, prevALoaded, prevBLoaded, needA, needB);
                    return false;
                }

                return true;
            }

            if (needA)
            {
                ReleaseCurrentAForSwitch();
                if (!_aHost.SwitchTo(target.modelAId))
                {
                    var aError = string.IsNullOrEmpty(_aHost.LastError) ? MultiTexts.UnknownError : _aHost.LastError;
                    error = "角色 A 模型加载失败：" + aError;
                    RollbackModels(prevA, prevB, prevALoaded, prevBLoaded, needA, needB);
                    return false;
                }

                return true;
            }

            string bErr;
            if (!_bHost.SwitchTo(target.modelBId, out bErr))
            {
                error = "角色 B 模型加载失败：" + (string.IsNullOrEmpty(bErr) ? MultiTexts.UnknownError : bErr);
                RollbackModels(prevA, prevB, prevALoaded, prevBLoaded, needA, needB);
                return false;
            }

            return true;
        }

        private void RollbackModels(string prevA, string prevB, bool prevALoaded, bool prevBLoaded,
            bool needA, bool needB)
        {
            if (needB && _bHost != null)
            {
                if (prevBLoaded && !string.IsNullOrEmpty(prevB))
                {
                    string bErr;
                    if (!_bHost.SwitchTo(prevB, out bErr))
                    {
                        Debug.LogError("CI_MULTI_THEATER_ROLLBACK_B_FAIL id=[" + prevB + "] error=["
                            + bErr + "]");
                    }
                }
                else
                {
                    _bHost.Release("rollback");
                }
            }

            if (needA && _aHost != null)
            {
                ReleaseCurrentAForSwitch();
                if (prevALoaded)
                {
                    if (!_aHost.SwitchTo(prevA))
                    {
                        Debug.LogError("CI_MULTI_THEATER_ROLLBACK_A_FAIL id=[" + prevA + "] error=["
                            + _aHost.LastError + "]");
                    }
                }
            }

            if (_bHost != null && _bHost.IsLoaded)
            {
                _bBaseScale = _bHost.ModelRoot != null ? _bHost.ModelRoot.localScale : Vector3.one;
            }

            _aBaseSaved = false;
            _layoutPending = true;
            _lastLayoutLog = string.Empty;
            if (_view != null && _bHost != null && _bHost.IsLoaded)
            {
                ApplyLayout();
            }
        }

        private void SeedGreetingsIfEmpty(MultiTheaterInfo record)
        {
            if (record == null) return;
            var history = ChatConfigStore.LoadMultiTheaterHistory(record.id);
            if (history.Count > 0) return;
            var changed = false;
            var greetingA = record.personaA != null ? (record.personaA.greeting ?? string.Empty).Trim() : string.Empty;
            if (greetingA.Length > 0)
            {
                history.Add(new MultiMessage("A", greetingA));
                changed = true;
            }

            var greetingB = record.personaB != null ? (record.personaB.greeting ?? string.Empty).Trim() : string.Empty;
            if (greetingB.Length > 0)
            {
                history.Add(new MultiMessage("B", greetingB));
                changed = true;
            }

            if (changed)
            {
                ChatConfigStore.TrySaveMultiTheaterHistory(record.id, history);
                Debug.Log("CI_MULTI greeting seed count=" + history.Count + " theater=[" + record.id + "]");
            }
        }

        /// <summary>选择模型的列表：与外部桌宠列表同源同序（含当前模型，供标记/置灰）。</summary>
        public string[] CandidateBModelIds()
        {
            return _bHost != null ? _bHost.AllModelIds() : new string[0];
        }

        public void SwitchSecondModel(string id)
        {
            SwitchCurrentTheaterModel(1, id);
        }

        public void SwitchFirstModel(string id)
        {
            SwitchCurrentTheaterModel(0, id);
        }

        /// <summary>V2：在当前剧场内更换 A 或 B 模型；先校验，再走加载等待态/回滚，成功后才保存剧场记录。</summary>
        public void SwitchCurrentTheaterModel(int role, string id)
        {
            if (!CanStartOperation)
            {
                Debug.Log("CI_MULTI_MODEL_SKIP reason=loading role=" + role + " id=[" + id + "]");
                if (_settings != null) _settings.SetStatus(MultiTexts.TheaterLoading, false);
                return;
            }

            var value = id ?? string.Empty;
            if (role == 1)
            {
                if (string.Equals(value, _aId, StringComparison.Ordinal))
                {
                    Debug.Log("CI_MULTI_B_GUARD reason=switchSameAsA id=" + value);
                    if (_settings != null) _settings.SetStatus("主模型不能同时作为第二模型", true);
                    return;
                }

                if (value.Length == 0 || value == _bId)
                {
                    Debug.Log("CI_MULTI_B_SKIP reason=same id=" + value);
                    return;
                }
            }
            else
            {
                if (string.Equals(value, _bId, StringComparison.Ordinal))
                {
                    Debug.Log("CI_MULTI_MODEL_GUARD reason=sameAsB role=A id=[" + value + "]");
                    if (_settings != null) _settings.SetStatus(MultiTexts.TheaterModelsInvalid, true);
                    return;
                }

                if (value == _aId) return;
            }

            var ids = _bHost != null ? _bHost.AllModelIds() : new string[0];
            if (role == 0 && value.Length == 0)
            {
                if (!HasBuiltInModel)
                {
                    if (_settings != null) _settings.SetStatus(MultiTexts.TheaterModelUnavailable, true);
                    return;
                }
            }
            else if (!ContainsId(ids, value))
            {
                if (_panel != null)
                {
                    _panel.ShowErrorCard(MultiTexts.TheaterSwitchFailedTitle,
                        MultiTexts.TheaterModelUnavailable + "：" + value + "\n当前剧场未修改。");
                }

                if (_settings != null) _settings.SetStatus(MultiTexts.TheaterModelUnavailable, true);
                Debug.Log("CI_MULTI_MODEL_MISSING role=" + role + " id=[" + value + "]");
                return;
            }

            if (_settings != null && _settings.IsOpen) _settings.Close();
            var target = _theaterRecord.Clone();
            if (role == 0)
            {
                target.modelAId = value;
                target.modelAName = ChatConfigStore.MultiModelDisplayName(value);
            }
            else
            {
                target.modelBId = value;
                target.modelBName = ChatConfigStore.MultiModelDisplayName(value);
            }

            target.updatedAt = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds;
            DetachActiveTurn("change-model");
            ResetTheaterVisuals("change-model");
            StartModelChangeLoad(target);
        }

        private void StartModelChangeLoad(MultiTheaterInfo target)
        {
            _theaterLoadGeneration++;
            var gen = _theaterLoadGeneration;
            _loadingTargetId = _currentTheaterId;
            _theaterLoading = true;
            _open = false;
            if (_panel != null)
            {
                _panel.SetTitle(MultiTexts.TheaterTitle + " · " + MultiTexts.TheaterLoading);
                _panel.SetSendEnabled(false);
                _panel.ShowLoading(MultiTexts.TheaterLoading);
            }

            if (_settings != null) _settings.SetBusy(true);
            var sessionId = _currentTheaterId;
            if (isActiveAndEnabled) StartCoroutine(ModelChangeLoadRoutine(target.Clone(), gen, sessionId));
            else ModelChangeLoadBody(target.Clone(), gen, sessionId);
        }

        private System.Collections.IEnumerator ModelChangeLoadRoutine(MultiTheaterInfo target, int gen, string sessionId)
        {
            yield return null;
            if (!MultiTheaterLoadGuard.IsCurrent(sessionId, _currentTheaterId, gen, _theaterLoadGeneration))
            {
                Debug.Log("CI_MULTI_LOAD stale kind=change-model target=[" + sessionId + "] gen=" + gen + "/"
                    + _theaterLoadGeneration);
                yield break;
            }

            var oldRecord = _theaterRecord.Clone();
            var prevA = _aId;
            var prevB = _bId;
            string error;
            if (!SwitchModelsForTarget(target, out error))
            {
                yield return null;
                if (!MultiTheaterLoadGuard.IsCurrent(sessionId, _currentTheaterId, gen, _theaterLoadGeneration))
                {
                    yield break;
                }

                ApplyTheaterRecord(oldRecord, false);
                FinishTheaterLoad();
                if (_panel != null)
                {
                    _panel.ShowErrorCard(MultiTexts.TheaterSwitchFailedTitle,
                        error + "\n当前模型未修改，记录未丢失。");
                }

                Debug.Log("CI_MULTI_MODEL_CHANGE_FAIL roleTarget=[" + target.modelAId + "|" + target.modelBId
                    + "] error=[" + error + "]");
                yield break;
            }

            if (!ChatConfigStore.SaveMultiTheaterInfo(target, out error))
            {
                SwitchModelsForTarget(oldRecord, out error);
                yield return null;
                if (!MultiTheaterLoadGuard.IsCurrent(sessionId, _currentTheaterId, gen, _theaterLoadGeneration))
                {
                    yield break;
                }

                ApplyTheaterRecord(oldRecord, false);
                FinishTheaterLoad();
                if (_panel != null)
                {
                    _panel.ShowErrorCard(MultiTexts.TheaterSwitchFailedTitle,
                        "保存剧场模型失败，已保留原模型。");
                }

                yield break;
            }

            yield return null;
            if (!MultiTheaterLoadGuard.IsCurrent(sessionId, _currentTheaterId, gen, _theaterLoadGeneration))
            {
                yield break;
            }

            CommitModelChange(target, prevA, prevB);
        }

        private void ModelChangeLoadBody(MultiTheaterInfo target, int gen, string sessionId)
        {
            if (!MultiTheaterLoadGuard.IsCurrent(sessionId, _currentTheaterId, gen, _theaterLoadGeneration))
            {
                Debug.Log("CI_MULTI_LOAD stale kind=change-model target=[" + sessionId + "] gen=" + gen
                    + "/" + _theaterLoadGeneration);
                return;
            }

            var oldRecord = _theaterRecord.Clone();
            var prevA = _aId;
            var prevB = _bId;
            string error;
            if (!SwitchModelsForTarget(target, out error))
            {
                ApplyTheaterRecord(oldRecord, false);
                FinishTheaterLoad();
                if (_panel != null)
                {
                    _panel.ShowErrorCard(MultiTexts.TheaterSwitchFailedTitle,
                        error + "\n当前模型未修改，记录未丢失。");
                }

                Debug.Log("CI_MULTI_MODEL_CHANGE_FAIL roleTarget=[" + target.modelAId + "|" + target.modelBId
                    + "] error=[" + error + "]");
                return;
            }

            if (!ChatConfigStore.SaveMultiTheaterInfo(target, out error))
            {
                SwitchModelsForTarget(oldRecord, out error);
                ApplyTheaterRecord(oldRecord, false);
                FinishTheaterLoad();
                if (_panel != null)
                {
                    _panel.ShowErrorCard(MultiTexts.TheaterSwitchFailedTitle,
                        "保存剧场模型失败，已保留原模型。");
                }

                return;
            }

            CommitModelChange(target, prevA, prevB);
        }

        private void CommitModelChange(MultiTheaterInfo target, string prevA, string prevB)
        {
            if (!string.Equals(prevA ?? string.Empty, target.modelAId ?? string.Empty, StringComparison.Ordinal))
            {
                _aBaseSaved = false;
                _aBaseScale = Vector3.one;
            }

            if (!string.Equals(prevB ?? string.Empty, target.modelBId ?? string.Empty, StringComparison.Ordinal))
            {
                _bBaseScale = _bHost != null && _bHost.ModelRoot != null ? _bHost.ModelRoot.localScale : Vector3.one;
            }

            _aId = target.modelAId ?? string.Empty;
            _bId = target.modelBId ?? string.Empty;
            _multiSettings.lastBModelId = _bId;
            ChatConfigStore.SaveMultiSettings(_multiSettings);
            ResetTheaterVisuals("change-model");
            ApplyTheaterRecord(target, false);
            FinishTheaterLoad();
            if (_panel != null) _panel.ShowToast(MultiTexts.SavedToast);
            Debug.Log("CI_MULTI_MODEL_CHANGED a=[" + _aId + "] b=[" + _bId + "] theater=[" + _currentTheaterId + "]");
        }

        public void SwitchTheater(string theaterId)
        {
            if (!CanStartOperation)
            {
                Debug.Log("CI_MULTI_THEATER_SKIP reason=loading target=[" + theaterId + "]");
                if (_settings != null) _settings.SetStatus(MultiTexts.TheaterLoading, false);
                return;
            }

            if (string.Equals(theaterId ?? string.Empty, _currentTheaterId, StringComparison.Ordinal))
            {
                return;
            }

            var target = ChatConfigStore.GetMultiTheater(theaterId);
            if (target == null)
            {
                if (_panel != null)
                {
                    _panel.ShowErrorCard(MultiTexts.TheaterSwitchFailedTitle, "剧场不存在\n当前剧场未修改。");
                }

                return;
            }

            SwitchToTheaterRecord(target, "switch-theater", false);
        }

        private void SwitchToTheaterRecord(MultiTheaterInfo target, string reason, bool afterDelete)
        {
            if (target == null) return;
            var sameModels = MultiTheaterModelSwap.SameModels(_aId, _bId, target.modelAId, target.modelBId);
            if (sameModels)
            {
                DetachActiveTurn(reason);
                ResetTheaterVisuals(reason);
                string error;
                if (!ChatConfigStore.SwitchCurrentMultiTheater(target.id, out error))
                {
                    if (_panel != null)
                    {
                        _panel.ShowErrorCard(MultiTexts.TheaterSwitchFailedTitle,
                            "切换剧场保存失败，当前剧场未修改。");
                    }

                    return;
                }

                ApplyTheaterRecord(target, true);
                if (_panel != null) _panel.ShowToast(afterDelete ? MultiTexts.TheaterDeletedToast : MultiTexts.TheaterSwitchedToast);
                Debug.Log("CI_MULTI_THEATER_SWITCH_OK reason=" + reason + " target=[" + target.id
                    + "] sameModels=True a=[" + _aId + "] b=[" + _bId + "]");
                return;
            }

            StartSwitchTheaterLoad(target, reason, afterDelete);
        }

        private void StartSwitchTheaterLoad(MultiTheaterInfo target, string reason, bool afterDelete)
        {
            _theaterLoadGeneration++;
            var gen = _theaterLoadGeneration;
            _loadingTargetId = target.id;
            _theaterLoading = true;
            _open = false;
            if (_panel != null)
            {
                _panel.SetTitle(MultiTexts.TheaterTitle + " · " + MultiTexts.TheaterLoading);
                _panel.SetSendEnabled(false);
                _panel.ShowLoading(MultiTexts.TheaterLoading);
            }

            if (_settings != null) _settings.SetBusy(true);
            DetachActiveTurn(reason);
            ResetTheaterVisuals(reason);
            var previous = _theaterRecord.Clone();
            if (isActiveAndEnabled) StartCoroutine(SwitchTheaterRoutine(target.Clone(), gen, reason, previous, afterDelete));
            else SwitchTheaterBody(target.Clone(), gen, reason, previous, afterDelete);
        }

        private System.Collections.IEnumerator SwitchTheaterRoutine(MultiTheaterInfo target, int gen, string reason,
            MultiTheaterInfo previous, bool afterDelete)
        {
            yield return null;
            if (!MultiTheaterLoadGuard.IsCurrent(target.id, _loadingTargetId, gen, _theaterLoadGeneration))
            {
                Debug.Log("CI_MULTI_LOAD stale kind=switch target=[" + target.id + "] gen=" + gen + "/"
                    + _theaterLoadGeneration);
                yield break;
            }

            var prevA = _aId;
            var prevB = _bId;
            string error;
            if (!SwitchModelsForTarget(target, out error))
            {
                yield return null;
                if (!MultiTheaterLoadGuard.IsCurrent(target.id, _loadingTargetId, gen, _theaterLoadGeneration))
                {
                    yield break;
                }

                if (afterDelete)
                {
                    RecoverAfterDeleteSwitchFailed(target, error);
                    yield break;
                }

                RestorePreviousTheaterAfterFailedSwitch(previous, error, "switch-failed");
                yield break;
            }

            if (!ChatConfigStore.SwitchCurrentMultiTheater(target.id, out error))
            {
                if (afterDelete)
                {
                    RecoverAfterDeleteSwitchFailed(target, "切换剧场保存失败");
                    yield break;
                }

                SwitchModelsForTarget(previous, out error);
                yield return null;
                if (!MultiTheaterLoadGuard.IsCurrent(target.id, _loadingTargetId, gen, _theaterLoadGeneration))
                {
                    yield break;
                }

                RestorePreviousTheaterAfterFailedSwitch(previous, "切换剧场保存失败", "switch-save-failed");
                yield break;
            }

            yield return null;
            if (!MultiTheaterLoadGuard.IsCurrent(target.id, _loadingTargetId, gen, _theaterLoadGeneration))
            {
                yield break;
            }

            CommitSwitchTheater(target, reason, afterDelete, prevA, prevB);
        }

        private void SwitchTheaterBody(MultiTheaterInfo target, int gen, string reason, MultiTheaterInfo previous,
            bool afterDelete)
        {
            if (!MultiTheaterLoadGuard.IsCurrent(target.id, _loadingTargetId, gen, _theaterLoadGeneration))
            {
                Debug.Log("CI_MULTI_LOAD stale kind=switch target=[" + target.id + "] gen=" + gen + "/"
                    + _theaterLoadGeneration);
                return;
            }

            var prevA = _aId;
            var prevB = _bId;
            string error;
            if (!SwitchModelsForTarget(target, out error))
            {
                if (afterDelete)
                {
                    RecoverAfterDeleteSwitchFailed(target, error);
                    return;
                }

                RestorePreviousTheaterAfterFailedSwitch(previous, error, "switch-failed");
                return;
            }

            if (!ChatConfigStore.SwitchCurrentMultiTheater(target.id, out error))
            {
                if (afterDelete)
                {
                    RecoverAfterDeleteSwitchFailed(target, "切换剧场保存失败");
                    return;
                }

                SwitchModelsForTarget(previous, out error);
                RestorePreviousTheaterAfterFailedSwitch(previous, "切换剧场保存失败", "switch-save-failed");
                return;
            }

            CommitSwitchTheater(target, reason, afterDelete, prevA, prevB);
        }

        private void CommitSwitchTheater(MultiTheaterInfo target, string reason, bool afterDelete, string prevA,
            string prevB)
        {
            if (!string.Equals(prevA ?? string.Empty, target.modelAId ?? string.Empty, StringComparison.Ordinal))
            {
                _aBaseSaved = false;
                _aBaseScale = Vector3.one;
            }

            if (!string.Equals(prevB ?? string.Empty, target.modelBId ?? string.Empty, StringComparison.Ordinal))
            {
                _bBaseScale = _bHost != null && _bHost.ModelRoot != null ? _bHost.ModelRoot.localScale : Vector3.one;
            }

            _aId = target.modelAId ?? string.Empty;
            _bId = target.modelBId ?? string.Empty;
            _multiSettings.lastBModelId = _bId;
            ChatConfigStore.SaveMultiSettings(_multiSettings);
            ResetTheaterVisuals(reason);
            ApplyTheaterRecord(target, true);
            FinishTheaterLoad();
            if (_panel != null) _panel.ShowToast(afterDelete ? MultiTexts.TheaterDeletedToast : MultiTexts.TheaterSwitchedToast);
            Debug.Log("CI_MULTI_THEATER_SWITCH_OK reason=" + reason + " target=[" + target.id
                + "] sameModels=False a=[" + _aId + "] b=[" + _bId + "]");
        }

        private void RecoverAfterDeleteSwitchFailed(MultiTheaterInfo failedTarget, string error)
        {
            var available = _bHost != null ? _bHost.AllModelIds() : new string[0];
            var file = ChatConfigStore.LoadMultiTheaterList();
            var failedId = failedTarget != null ? failedTarget.id : string.Empty;
            var prevA = _aId;
            var prevB = _bId;
            var candidates = MultiTheaterDeleteFallback.ValidOthers(file, failedId, available, HasBuiltInModel);
            for (var i = 0; i < candidates.Count; i++)
            {
                var fallback = candidates[i];
                string switchError;
                if (!SwitchModelsForTarget(fallback, out switchError)) continue;
                if (!ChatConfigStore.SwitchCurrentMultiTheater(fallback.id, out switchError)) continue;
                CommitSwitchTheater(fallback, "delete-fallback", true, prevA, prevB);
                if (_panel != null)
                {
                    _panel.ShowErrorCard(MultiTexts.TheaterSwitchFailedTitle,
                        "原当前剧场已删除；目标剧场模型不可用（" + error + "）。已回退到「"
                        + fallback.title + "」，其它剧场记录未丢失。");
                }

                Debug.Log("CI_MULTI_THEATER_DELETE_FALLBACK mode=other target=[" + fallback.id
                    + "] error=[" + error + "]");
                return;
            }

            var currentId = failedTarget != null ? failedTarget.id : file.currentTheaterId;
            var current = ChatConfigStore.GetMultiTheater(currentId);
            if (current != null)
            {
                var repaired = MultiTheaterDeleteFallback.RepairModels(current, available, HasBuiltInModel);
                if (repaired != null)
                {
                    string saveError;
                    if (ChatConfigStore.SaveMultiTheaterInfo(repaired, out saveError)
                        && ChatConfigStore.SwitchCurrentMultiTheater(repaired.id, out saveError))
                    {
                        string modelError;
                        if (SwitchModelsForTarget(repaired, out modelError))
                        {
                            CommitSwitchTheater(repaired, "delete-fallback", true, prevA, prevB);
                            if (_panel != null)
                            {
                                _panel.ShowErrorCard(MultiTexts.TheaterSwitchFailedTitle,
                                    "原当前剧场已删除；目标剧场模型不可用（" + error
                                    + "）。已回退到当前剧场的可用模型配置，其它剧场记录未丢失。");
                            }

                            Debug.Log("CI_MULTI_THEATER_DELETE_FALLBACK mode=repair target=[" + repaired.id
                                + "] a=[" + repaired.modelAId + "] b=[" + repaired.modelBId
                                + "] error=[" + error + "]");
                            return;
                        }
                    }
                }
            }

            var latest = current ?? failedTarget ?? ChatConfigStore.GetCurrentMultiTheater();
            if (latest != null)
            {
                _theaterRecord = latest.Clone();
                _currentTheaterId = _theaterRecord.id;
                _turnGuard.Detach();
            }

            FinishTheaterLoad();
            if (_panel != null)
            {
                _panel.SetTitle(MultiTexts.TheaterTitle + " · 加载失败");
                _panel.SetSendEnabled(false);
                _panel.ShowErrorCard(MultiTexts.TheaterSwitchFailedTitle,
                    "原当前剧场已删除，但目标剧场模型不可用（" + error
                    + "），且没有可用的回退模型。其它剧场记录未丢失；请返回主界面修复模型。");
            }

            Debug.LogError("CI_MULTI_THEATER_DELETE_FALLBACK mode=none failed=[" + failedId
                + "] error=[" + error + "]");
        }

        private void RestorePreviousTheaterAfterFailedSwitch(MultiTheaterInfo previous, string error, string reason)
        {
            ApplyTheaterRecord(previous, false);
            FinishTheaterLoad();
            Debug.Log("CI_MULTI_THEATER_SWITCH_FAIL reason=" + reason + " error=[" + error + "]");
            if (_panel != null)
            {
                _panel.ShowErrorCard(MultiTexts.TheaterSwitchFailedTitle,
                    error + "\n当前剧场未切换，记录未修改。");
            }
        }

        private void ApplyTheaterRecord(MultiTheaterInfo record, bool scrollToBottom)
        {
            if (record == null) return;
            _theaterRecord = record.Clone();
            _currentTheaterId = _theaterRecord.id;
            _aId = _theaterRecord.modelAId ?? string.Empty;
            _bId = _theaterRecord.modelBId ?? string.Empty;
            ResolveTheaterNames(_theaterRecord, out _aName, out _bName);
            _layout = NormalizeTheaterLayout(_theaterRecord.layout, _bId);
            _multiSettings.mode = NormalizeMode(_theaterRecord.mode);
            _multiSettings.world = _theaterRecord.world ?? string.Empty;
            _multiSettings.exprControl = _theaterRecord.exprControl;
            _turnGuard.SetPair(_aId, _bId, _currentTheaterId);
            if (_bHost != null && _bHost.IsLoaded)
            {
                if (_bHost.HasPhysicsController) _bHost.SetPhysics(_multiSettings.physicsEnabled);
            }

            if (_panel != null)
            {
                _panel.SetContext(_aId, _bId, _aName, _bName);
                _panel.SetTheaterTitle(_theaterRecord.title);
                _panel.SetHistory(ChatConfigStore.LoadMultiTheaterHistory(_currentTheaterId), scrollToBottom);
            }

            ApplyTheaterBackgroundForRecord(_theaterRecord);
            if (_panel != null) _panel.RefreshFonts();
            _layoutPending = true;
            _lastLayoutLog = string.Empty;
            if (_bHost != null && _bHost.IsLoaded) ApplyLayout();
            ApplyContextGaze("front", "theater");
            _stageInputBlockUntilFrame = Mathf.Max(_stageInputBlockUntilFrame, Time.frameCount + 1);
            _open = true;
            SetUserGazeSuppressed(true);
            SyncBWatermarkPreference();
            if (_settings != null && _settings.IsOpen) _settings.OnTheaterChanged();
        }

        private void SyncBWatermarkPreference()
        {
            if (_bHost == null || !_bHost.IsLoaded || _aExpr == null) return;
            _aExpr.RestoreManualFromSettingsIfNeeded();
            _bHost.SyncWatermarkPreference(_aExpr, _aId);
        }

        private void RefreshTheaterTitleFromStore()
        {
            if (string.IsNullOrEmpty(_currentTheaterId) || _panel == null) return;
            var latest = ChatConfigStore.GetMultiTheater(_currentTheaterId);
            if (latest == null) return;
            _theaterRecord.title = latest.title;
            _theaterRecord.updatedAt = latest.updatedAt;
            _panel.SetTheaterTitle(_theaterRecord.title);
        }

        private static MultiLayout NormalizeTheaterLayout(MultiLayout source, string bId)
        {
            var layout = MultiTheaterInfo.CloneLayout(source);
            layout.aFraction = MultiLayoutMath.ClampFraction(layout.aFraction);
            layout.bFraction = MultiLayoutMath.ClampFraction(layout.bFraction);
            layout.aOffsetY = MultiLayoutMath.ClampCenterY(layout.aOffsetY);
            layout.bOffsetY = MultiLayoutMath.ClampCenterY(layout.bOffsetY);
            layout.scaleA = MultiLayoutMath.ClampScaleA(layout.scaleA);
            layout.scaleB = MultiLayoutMath.ClampScaleB(layout.scaleB);
            layout.bModelId = bId ?? string.Empty;
            return layout;
        }

        private static void ResolveTheaterNames(MultiTheaterInfo record, out string nameA, out string nameB)
        {
            nameA = record != null && record.personaA != null ? (record.personaA.name ?? string.Empty).Trim() : string.Empty;
            nameB = record != null && record.personaB != null ? (record.personaB.name ?? string.Empty).Trim() : string.Empty;
            if (nameA.Length == 0) nameA = MultiTexts.RoleAName;
            if (nameB.Length == 0) nameB = MultiTexts.RoleBName;
            if (string.Equals(nameA, nameB, StringComparison.Ordinal))
            {
                nameA += "A";
                nameB += "B";
            }
        }

        private void ApplyTheaterBackgroundForRecord(MultiTheaterInfo record)
        {
            if (_view == null || record == null) return;
            bool custom;
            bool corrupt;
            _view.ApplyTheaterBackground(record.bgPreset, record.bgLastPreset, record.id, out custom, out corrupt);
            _view.ApplyTheaterSceneBackground(record.sceneBg);
            if (corrupt)
            {
                if (_settings != null) _settings.SetStatus(MultiTexts.TheaterBackgroundCorrupt, true);
                Debug.LogWarning("CI_MULTI_BG corrupt theater=[" + record.id + "] fallback=[" + record.bgLastPreset + "]");
            }
        }

        private static string BackgroundPresetName(string preset)
        {
            var normalized = MultiBackgroundStore.NormalizeBasePreset(preset);
            if (normalized == MultiBackgroundStore.PresetNight) return "夜色";
            if (normalized == MultiBackgroundStore.PresetDay) return "日光";
            return "默认";
        }

        private void ResetTheaterVisuals(string reason)
        {
            ClearMultiSpeech("reset-" + reason);
            if (_aChatFlashActive && _aExpr != null) _aExpr.CancelFlash();
            _aChatFlashActive = false;
            if (_aChatPresetActive && _aPresets != null) _aPresets.EndImmediate(reason);
            _aChatPresetActive = false;
            if (_aMouth != null) _aMouth.Stop();
            if (_bHost != null && _bHost.IsLoaded)
            {
                _bHost.EndPresetImmediate(reason);
                _bHost.ClearExpression();
            }

            ClearTheaterGaze();
        }

        // ------------------------------------------------------------------ 设置保存 / 布局 / 操作

        public bool SaveAllSettings(MultiSettings settings, ChatPersona personaA, string apiBaseA,
            string apiKeyA, string apiModelA, ChatPersona personaB, string apiBaseB, string apiKeyB,
            string apiModelB, out string error)
        {
            error = string.Empty;
            if (personaA == null) personaA = new ChatPersona();
            if (personaB == null) personaB = new ChatPersona();
            var nameA = (personaA.name ?? string.Empty).Trim();
            var nameB = (personaB.name ?? string.Empty).Trim();
            if (nameA.Length == 0 || nameB.Length == 0)
            {
                error = MultiTexts.NameEmptyError;
                return false;
            }

            if (string.Equals(nameA, nameB, StringComparison.Ordinal))
            {
                error = MultiTexts.NameDuplicateError;
                return false;
            }

            var next = settings ?? new MultiSettings();
            var record = _theaterRecord.Clone();
            record.mode = NormalizeMode(next.mode);
            record.exprControl = next.exprControl;
            record.world = ChatConfigStore.TrimText(next.world, ChatConfigStore.MaxTextLength * 2);
            personaA.name = nameA;
            personaB.name = nameB;
            personaA.desc = ChatConfigStore.TrimText(personaA.desc, ChatConfigStore.MaxTextLength);
            personaA.style = ChatConfigStore.TrimText(personaA.style, ChatConfigStore.MaxTextLength);
            personaA.greeting = ChatConfigStore.TrimText(personaA.greeting, ChatConfigStore.MaxTextLength);
            personaA.freePrompt = ChatConfigStore.TrimText(personaA.freePrompt, ChatConfigStore.MaxFreePromptLength);
            personaB.desc = ChatConfigStore.TrimText(personaB.desc, ChatConfigStore.MaxTextLength);
            personaB.style = ChatConfigStore.TrimText(personaB.style, ChatConfigStore.MaxTextLength);
            personaB.greeting = ChatConfigStore.TrimText(personaB.greeting, ChatConfigStore.MaxTextLength);
            personaB.freePrompt = ChatConfigStore.TrimText(personaB.freePrompt, ChatConfigStore.MaxFreePromptLength);
            record.personaA = personaA.Clone();
            record.personaB = personaB.Clone();
            record.updatedAt = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds;
            if (!ChatConfigStore.SaveMultiTheaterInfo(record, out error))
            {
                if (string.IsNullOrEmpty(error)) error = "保存失败";
                return false;
            }

            _theaterRecord = record.Clone();
            _multiSettings.mode = record.mode;
            _multiSettings.exprControl = record.exprControl;
            _multiSettings.world = record.world;
            var previousQuality = _multiSettings.multiQuality;
            _multiSettings.multiQuality = Mathf.Clamp(next.multiQuality, 0, 2);
            _multiSettings.physicsEnabled = next.physicsEnabled;
            _multiSettings.bgAi = next.bgAi;
            _multiSettings.gazeAi = next.gazeAi;
            _multiSettings.lastBModelId = _bId;
            ChatConfigStore.SaveRoleApi(_aId, apiBaseA, apiKeyA, apiModelA);
            ChatConfigStore.SaveRoleApi(_bId, apiBaseB, apiKeyB, apiModelB);
            ChatConfigStore.SaveMultiSettings(_multiSettings);

            _aName = nameA;
            _bName = nameB;
            if (_panel != null)
            {
                _panel.SetContext(_aId, _bId, _aName, _bName);
                _panel.SetTheaterTitle(_theaterRecord.title);
            }

            if (_bHost != null && _bHost.IsLoaded)
            {
                _bHost.SetPhysics(_multiSettings.physicsEnabled);
            }

            if (_multiSettings.multiQuality != previousQuality)
            {
                MultiBudget.Budget = MultiBudget.ResolveBudget(_multiSettings.multiQuality, SystemInfo.systemMemorySize);
                Debug.Log("CI_MULTI_BUDGET quality=" + _multiSettings.multiQuality + " budget=" + MultiBudget.Budget
                    + " note=reload");
                RequestQualityReload();
            }

            if (_settings != null) _settings.RefreshAll();
            if (_panel != null) _panel.RefreshFonts();
            Debug.Log("CI_MULTI settings saved a=[" + _aName + "] b=[" + _bName + "] mode=" + _multiSettings.mode
                + " expr=" + _multiSettings.exprControl + " bgAi=" + _multiSettings.bgAi
                + " gazeAi=" + _multiSettings.gazeAi
                + " quality=" + _multiSettings.multiQuality
                + " physics=" + _multiSettings.physicsEnabled + " worldLen=" + _multiSettings.world.Length
                + " apiOverrideA=" + (!string.IsNullOrEmpty(apiBaseA)) + " apiOverrideB=" + (!string.IsNullOrEmpty(apiBaseB)));
            return true;
        }

        private static string NormalizeMode(string mode)
        {
            var value = (mode ?? string.Empty).Trim().ToLowerInvariant();
            return value == "round" || value == "director" ? value : "random";
        }

        public void SetSelectedRole(int role)
        {
            var next = role == 1 ? 1 : 0;
            var changed = next != _selectedRole;
            _selectedRole = next;
            var settingsOpen = _settings != null && _settings.IsOpen;
            if (!settingsOpen && _panel != null)
            {
                _panel.ShowToast("选中：" + (_selectedRole == 0 ? _aName : _bName));
            }

            if (settingsOpen && changed) _settings.RefreshAll();
            if (changed)
            {
                Debug.Log("CI_MULTI_SELECT role=" + (_selectedRole == 0 ? "A" : "B"));
            }
        }

        public void MoveSelectedRoleToSlot(int slot)
        {
            if (_layout == null) _layout = NormalizeTheaterLayout(_theaterRecord.layout, _bId);
            bool swapped;
            MultiLayoutMath.ApplySlotMove(_layout, _selectedRole, slot, out swapped);
            SaveLayoutAndRelayout();
            if (_settings != null && _settings.IsOpen) _settings.RefreshAll();
            Debug.Log("CI_MULTI_POS role=" + (_selectedRole == 0 ? "A" : "B") + " slot=" + slot
                + " swapped=" + swapped + " aFrac=" + _layout.aFraction.ToString("F2")
                + " bFrac=" + _layout.bFraction.ToString("F2"));
        }

        public void AdjustSelectedScale(float delta)
        {
            if (_layout == null) _layout = new MultiLayout();
            if (_selectedRole == 0) _layout.scaleA = MultiLayoutMath.ClampScaleA(_layout.scaleA + delta);
            else _layout.scaleB = MultiLayoutMath.ClampScaleB(_layout.scaleB + delta);
            SaveLayoutAndRelayout();
            if (_settings != null && _settings.IsOpen) _settings.RefreshAll();
            Debug.Log("CI_MULTI_SCALE role=" + (_selectedRole == 0 ? "A" : "B")
                + " a=" + _layout.scaleA.ToString("F2") + " b=" + _layout.scaleB.ToString("F2"));
        }

        /// <summary>缩放按钮/双指共用：按倍率缩放选中角色（0.2x~9.0x），保持中心位置不变。</summary>
        public void ZoomSelectedRole(float factor)
        {
            if (_layout == null) _layout = new MultiLayout();
            var f = factor > 0.0001f ? factor : 1f;
            if (_selectedRole == 0) _layout.scaleA = MultiLayoutMath.ClampScaleA(_layout.scaleA * f);
            else _layout.scaleB = MultiLayoutMath.ClampScaleB(_layout.scaleB * f);
            SaveLayoutAndRelayout();
            if (_settings != null && _settings.IsOpen) _settings.RefreshAll();
            Debug.Log("CI_MULTI_SCALE role=" + (_selectedRole == 0 ? "A" : "B")
                + " a=" + _layout.scaleA.ToString("F2") + " b=" + _layout.scaleB.ToString("F2"));
        }

        public void AdjustOffsetY(int role, float delta)
        {
            if (_layout == null) _layout = new MultiLayout();
            if (role == 0) _layout.aOffsetY = MultiLayoutMath.ClampCenterY(_layout.aOffsetY + delta);
            else _layout.bOffsetY = MultiLayoutMath.ClampCenterY(_layout.bOffsetY + delta);
            SaveLayoutAndRelayout();
            if (_settings != null && _settings.IsOpen) _settings.RefreshAll();
            var centerY = role == 0 ? _layout.aOffsetY : _layout.bOffsetY;
            Debug.Log("CI_MULTI_OFFSET role=" + (role == 0 ? "A" : "B")
                + " dy=" + (centerY - MultiLayoutMath.DefaultCenterY).ToString("+0.00;-0.00")
                + " cy=" + centerY.ToString("F2"));
        }

        private void SaveLayoutAndRelayout()
        {
            if (_layout == null) _layout = new MultiLayout();
            PersistCurrentLayout();
            _layoutPending = true;
            _lastLayoutLog = string.Empty;
            ApplyLayout();
        }

        private void PersistCurrentLayout()
        {
            if (string.IsNullOrEmpty(_currentTheaterId) || _layout == null) return;
            _layout.bModelId = _bId;
            _theaterRecord.layout = MultiTheaterInfo.CloneLayout(_layout);
            _theaterRecord.layout.bModelId = _bId;
            string error;
            if (!ChatConfigStore.SaveMultiTheaterLayout(_currentTheaterId, _layout, out error))
            {
                Debug.LogWarning("[MultiTheater] 保存布局失败：" + error);
            }
        }

        public void ApplyFonts()
        {
            if (_panel != null) _panel.RefreshFonts();
            if (_settings != null) _settings.RefreshAll();
        }

        public void AdjustTheaterFont(int delta)
        {
            if (!CanStartOperation) return;
            var record = _theaterRecord.Clone();
            if (record.font == null) record.font = new StoryFontSettings();
            record.font.family = StoryFonts.Next(record.font.family, delta);
            SaveTheaterFont(record);
            if (_settings != null) _settings.SetStatus("字体：" + StoryFonts.LabelFor(record.font.family), false);
            Debug.Log("CI_MULTI font family=" + record.font.family);
        }

        public void AdjustTheaterFontSize(float delta)
        {
            if (!CanStartOperation) return;
            var record = _theaterRecord.Clone();
            if (record.font == null) record.font = new StoryFontSettings();
            record.font.size = Mathf.Clamp(record.font.size + delta, 11f, 24f);
            SaveTheaterFont(record);
            Debug.Log("CI_MULTI fontSize=" + record.font.size.ToString("F1"));
        }

        public void AdjustTheaterLine(float delta)
        {
            if (!CanStartOperation) return;
            var record = _theaterRecord.Clone();
            if (record.font == null) record.font = new StoryFontSettings();
            record.font.line = Mathf.Clamp(record.font.line + delta, 1.2f, 2.6f);
            SaveTheaterFont(record);
            Debug.Log("CI_MULTI line=" + record.font.line.ToString("F2"));
        }

        private void SaveTheaterFont(MultiTheaterInfo record)
        {
            record.updatedAt = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds;
            string error;
            if (!ChatConfigStore.SaveMultiTheaterInfo(record, out error))
            {
                if (_settings != null) _settings.SetStatus("保存字体失败", true);
                return;
            }

            _theaterRecord = record.Clone();
            if (_panel != null) _panel.RefreshFonts();
            if (_settings != null) _settings.RefreshAll();
        }

        public void CycleTheaterBackground(int delta)
        {
            if (!CanStartOperation) return;
            var record = _theaterRecord.Clone();
            var basePreset = record.bgPreset == MultiBackgroundStore.PresetCustom
                ? MultiBackgroundStore.NormalizeBasePreset(record.bgLastPreset)
                : MultiBackgroundStore.NormalizeBasePreset(record.bgPreset);
            var order = new[] { MultiBackgroundStore.PresetDefault, MultiBackgroundStore.PresetNight,
                MultiBackgroundStore.PresetDay };
            var index = 0;
            for (var i = 0; i < order.Length; i++)
            {
                if (order[i] == basePreset) { index = i; break; }
            }

            index = ((index + delta) % order.Length + order.Length) % order.Length;
            var nextPreset = order[index];
            var oldRecord = _theaterRecord.Clone();
            byte[] oldBg = null;
            var hadBg = MultiBackgroundStore.TryReadCustomBytes(_currentTheaterId, out oldBg);
            if (!MultiBackgroundStore.Delete(_currentTheaterId))
            {
                if (_settings != null) _settings.SetStatus(MultiTexts.TheaterBackgroundFailed, true);
                return;
            }

            record.bgPreset = nextPreset;
            record.bgLastPreset = nextPreset;
            record.sceneBg = string.Empty;
            record.updatedAt = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds;
            string error;
            if (!ChatConfigStore.SaveMultiTheaterInfo(record, out error))
            {
                RestoreTheaterBackground(hadBg, oldBg);
                if (_settings != null) _settings.SetStatus("保存背景失败", true);
                return;
            }

            _theaterRecord = record.Clone();
            ApplyTheaterBackgroundForRecord(_theaterRecord);
            if (_settings != null)
            {
                _settings.RefreshAll();
                _settings.SetStatus("背景：" + BackgroundPresetName(nextPreset), false);
            }

            Debug.Log("CI_MULTI_BG preset=" + nextPreset + " theater=[" + _currentTheaterId + "]");
        }

        public void SetTheaterBackgroundDefault()
        {
            if (!CanStartOperation) return;
            var record = _theaterRecord.Clone();
            var oldRecord = _theaterRecord.Clone();
            byte[] oldBg = null;
            var hadBg = MultiBackgroundStore.TryReadCustomBytes(_currentTheaterId, out oldBg);
            if (!MultiBackgroundStore.Delete(_currentTheaterId))
            {
                if (_settings != null) _settings.SetStatus(MultiTexts.TheaterBackgroundFailed, true);
                return;
            }

            record.bgPreset = MultiBackgroundStore.PresetDefault;
            record.bgLastPreset = MultiBackgroundStore.PresetDefault;
            record.sceneBg = string.Empty;
            record.updatedAt = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds;
            string error;
            if (!ChatConfigStore.SaveMultiTheaterInfo(record, out error))
            {
                RestoreTheaterBackground(hadBg, oldBg);
                if (_settings != null) _settings.SetStatus("保存背景失败", true);
                return;
            }

            _theaterRecord = record.Clone();
            ApplyTheaterBackgroundForRecord(_theaterRecord);
            if (_settings != null)
            {
                _settings.RefreshAll();
                _settings.SetStatus("已恢复默认背景", false);
            }

            Debug.Log("CI_MULTI_BG preset=default theater=[" + _currentTheaterId + "]");
        }

        public void PickTheaterBackground()
        {
            if (!CanStartOperation || _backgroundPickPending) return;
            _backgroundPickPending = true;
            if (_settings != null) _settings.SetStatus("请选择背景图片…", false);
            StoryBackgroundPicker.PickImage(OnTheaterBackgroundPicked, OnTheaterBackgroundPickCancelled,
                OnTheaterBackgroundPickError);
        }

        private void OnTheaterBackgroundPicked(string path)
        {
            _backgroundPickPending = false;
            if (string.IsNullOrEmpty(path))
            {
                if (_settings != null) _settings.SetStatus("选图失败：未返回文件", true);
                return;
            }

            if (!CanStartOperation)
            {
                StoryStorage.TryDelete(path);
                return;
            }

            var oldRecord = _theaterRecord.Clone();
            byte[] oldBg = null;
            var hadBg = MultiBackgroundStore.TryReadCustomBytes(_currentTheaterId, out oldBg);
            var result = MultiBackgroundStore.SaveFromFile(_currentTheaterId, path);
            StoryStorage.TryDelete(path);
            if (result != MultiBackgroundSaveResult.Ok)
            {
                if (_settings != null) _settings.SetStatus("图片解码失败，已保留原背景", true);
                Debug.LogWarning("CI_MULTI_BG save=" + result + " theater=[" + _currentTheaterId + "]");
                return;
            }

            var record = _theaterRecord.Clone();
            record.bgLastPreset = MultiBackgroundStore.NormalizeBasePreset(
                record.bgPreset == MultiBackgroundStore.PresetCustom ? record.bgLastPreset : record.bgPreset);
            record.bgPreset = MultiBackgroundStore.PresetCustom;
            record.sceneBg = string.Empty;
            record.updatedAt = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds;
            string error;
            if (!ChatConfigStore.SaveMultiTheaterInfo(record, out error))
            {
                RestoreTheaterBackground(hadBg, oldBg);
                _theaterRecord = oldRecord;
                ApplyTheaterBackgroundForRecord(_theaterRecord);
                if (_settings != null) _settings.SetStatus("保存背景失败", true);
                return;
            }

            _theaterRecord = record.Clone();
            ApplyTheaterBackgroundForRecord(_theaterRecord);
            if (_settings != null)
            {
                _settings.RefreshAll();
                _settings.SetStatus("已应用自定义背景（当前剧场）", false);
            }

            Debug.Log("CI_MULTI_BG save=Ok theater=[" + _currentTheaterId + "]");
        }

        private void OnTheaterBackgroundPickCancelled()
        {
            _backgroundPickPending = false;
            if (_settings != null) _settings.SetStatus("已取消选图", false);
        }

        private void OnTheaterBackgroundPickError(string code)
        {
            _backgroundPickPending = false;
            if (_settings != null) _settings.SetStatus("选图失败：" + (code ?? "未知错误"), true);
        }

        private void RestoreTheaterBackground(bool hadBg, byte[] oldBytes)
        {
            if (hadBg && oldBytes != null && oldBytes.Length > 0)
            {
                MultiBackgroundStore.SaveJpegBytes(_currentTheaterId, oldBytes);
            }
            else
            {
                MultiBackgroundStore.Delete(_currentTheaterId);
            }
        }

        public void OpenSettings()
        {
            if (!CanStartOperation) return;
            if (_settings == null) return;
            _settings.Open();
        }

        public bool GazeAutoEnabled { get { return _multiSettings == null || _multiSettings.gazeAi; } }

        public void SetGazeAutoEnabled(bool enabled)
        {
            if (_multiSettings == null) _multiSettings = ChatConfigStore.LoadMultiSettings();
            _multiSettings.gazeAi = enabled;
            ChatConfigStore.SaveMultiSettings(_multiSettings);
            if (!enabled) ApplyContextGaze("front", "gaze-toggle-off");
            if (_settings != null && _settings.IsOpen) _settings.RefreshAll();
            Debug.Log("CI_MULTI_GAZE_TOGGLE on=" + enabled);
        }

        public bool SceneAiEnabled { get { return _multiSettings != null && _multiSettings.bgAi; } }

        public void SetSceneAiEnabled(bool enabled)
        {
            if (_multiSettings == null) _multiSettings = ChatConfigStore.LoadMultiSettings();
            _multiSettings.bgAi = enabled;
            ChatConfigStore.SaveMultiSettings(_multiSettings);
            if (_settings != null && _settings.IsOpen) _settings.RefreshAll();
            Debug.Log("CI_MULTI_BG_AI toggle on=" + enabled + " names=" + MultiSceneBackground.AvailableNames().Count);
        }

        public void OpenSceneImageLibrary()
        {
            if (!CanStartOperation || _view == null) return;
            _sceneLibrarySettingsWasOpen = _settings != null && _settings.IsOpen;
            if (_sceneLibrarySettingsWasOpen) _settings.Close();
            _view.OpenImageLibraryForTheater();
            Debug.Log("CI_MULTI_BG_LIB open theater=[" + _currentTheaterId
                + "] fromSettings=" + _sceneLibrarySettingsWasOpen);
        }

        public void OnSceneImageLibraryClosed()
        {
            if (string.IsNullOrEmpty(_currentTheaterId)) return;
            var latest = ChatConfigStore.GetMultiTheater(_currentTheaterId);
            if (latest == null) return;
            _theaterRecord.sceneBg = latest.sceneBg ?? string.Empty;
            if (_view != null) _view.ApplyTheaterSceneBackground(_theaterRecord.sceneBg);
            if (_settings != null)
            {
                if (_sceneLibrarySettingsWasOpen && !_settings.IsOpen) _settings.Open();
                if (_settings.IsOpen) _settings.RefreshAll();
            }
            _sceneLibrarySettingsWasOpen = false;
            Debug.Log("CI_MULTI_BG_LIB closed scene=[" + _theaterRecord.sceneBg + "]");
        }

        public void OnSceneImageRenamed(string oldName, string newName)
        {
            if (string.IsNullOrEmpty(_currentTheaterId)) return;
            var latest = ChatConfigStore.GetMultiTheater(_currentTheaterId);
            if (latest != null) _theaterRecord.sceneBg = latest.sceneBg ?? string.Empty;
            else if (string.Equals(_theaterRecord.sceneBg ?? string.Empty, oldName, StringComparison.Ordinal))
                _theaterRecord.sceneBg = newName ?? string.Empty;
            if (_view != null) _view.ApplyTheaterSceneBackground(_theaterRecord.sceneBg);
            if (_settings != null && _settings.IsOpen) _settings.RefreshAll();
            Debug.Log("CI_MULTI_BG_RENAME old=[" + oldName + "] new=[" + newName + "] scene=["
                + _theaterRecord.sceneBg + "]");
        }

        public void OnSceneImageDeleted(string name)
        {
            if (string.IsNullOrEmpty(_currentTheaterId)) return;
            var latest = ChatConfigStore.GetMultiTheater(_currentTheaterId);
            _theaterRecord.sceneBg = latest != null ? (latest.sceneBg ?? string.Empty) : string.Empty;
            if (_view != null) _view.ApplyTheaterSceneBackground(_theaterRecord.sceneBg);
            if (_settings != null && _settings.IsOpen) _settings.RefreshAll();
            Debug.Log("CI_MULTI_BG_DELETE name=[" + name + "] scene=[" + _theaterRecord.sceneBg + "]");
        }

        private void ApplySceneTagFromReply(MultiReplyItem item)
        {
            if (item == null || !item.Ok || !_multiSettings.bgAi) return;
            string tagName;
            bool hasTag;
            if (!MultiSceneBackground.TryParseTag(item.RawReply, out tagName, out hasTag) || !hasTag) return;
            var names = MultiSceneBackground.AvailableNames();
            if (names.Count == 0) return;
            string newName;
            if (MultiSceneBackground.IsDefaultWord(tagName)) newName = string.Empty;
            else
            {
                newName = MultiSceneBackground.NormalizeName(tagName);
                if (newName.Length == 0)
                {
                    Debug.Log("CI_MULTI_BG_AI ignore unknown=[" + tagName + "] role=" + item.Role);
                    return;
                }
            }
            if (string.Equals((_theaterRecord.sceneBg ?? string.Empty).Trim(), newName, StringComparison.Ordinal)) return;
            var record = _theaterRecord.Clone();
            record.sceneBg = newName;
            record.updatedAt = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds;
            string error;
            if (!ChatConfigStore.SaveMultiTheaterInfo(record, out error))
            {
                Debug.LogWarning("CI_MULTI_BG_AI save fail error=[" + error + "]");
                return;
            }
            _theaterRecord = record.Clone();
            if (_view != null) _view.ApplyTheaterSceneBackground(newName);
            if (_settings != null && _settings.IsOpen) _settings.RefreshAll();
            Debug.Log("CI_MULTI_BG_AI apply role=" + item.Role + " name=[" + newName
                + "] theater=[" + _currentTheaterId + "]");
        }

        // ------------------------------------------------------------------ 发送 / 回复 / 取消 / 关闭

        public bool TrySendFromPanel(string rawText)
        {
            if (!_open || !CanStartOperation || _bHost == null || !_bHost.IsLoaded)
            {
                Debug.Log("CI_MULTI_SEND_SKIP reason=" + (IsLoadBusy ? "loading" : "notReady"));
                return false;
            }

            if (_turnActive || _service.Busy)
            {
                Debug.Log("CI_MULTI_SEND_SKIP reason=busy");
                return false;
            }

            if (string.IsNullOrWhiteSpace(rawText))
            {
                return false;
            }

            var ctx = BuildSendContext();
            var start = _service.StartTurn(rawText, ctx);
            if (!start.Accepted)
            {
                if (start.ImmediateStatus == ChatSendStatus.Error && _panel != null)
                {
                    _panel.ShowErrorCard("无法发送", start.ImmediateError);
                }

                Debug.Log("CI_MULTI_SEND_REJECT status=" + start.ImmediateStatus + " error=[" + start.ImmediateError + "]");
                return false;
            }

            _turnStart = start;
            _turnActive = true;
            _turnGuard.Begin(start, _aId, _bId, _currentTheaterId);
            _lastTypingRole = "__none";
            RefreshTheaterTitleFromStore();
            if (_panel != null)
            {
                _panel.SetHistory(ChatConfigStore.LoadMultiTheaterHistory(_currentTheaterId), true);
                _panel.SetTyping(string.Empty, string.Empty);
                _panel.SetSendEnabled(false);
            }

            ClearMultiSpeech("user-send");
            ApplyContextGaze("user", "user-send");
            var gen = start.Generation;
            Debug.Log("CI_MULTI_SEND accepted len=" + start.UserText.Length + " mode=" + _multiSettings.mode
                + " gen=" + gen + " pair=[" + start.ModelAId + "|" + start.ModelBId + "]");
            _turnTask = _service.RunTurnAsync(start, () => IsTurnStillActive(start),
                default(System.Threading.CancellationToken), item => OnReplyReceived(start, item));
            return true;
        }

        private bool IsTurnStillActive(MultiTurnStart start)
        {
            return _turnGuard.IsStillActive(start, _open, _exiting, _initialized);
        }

        private void OnReplyReceived(MultiTurnStart start, MultiReplyItem item)
        {
            if (item == null) return;
            var active = _turnGuard.AcceptReply(start, item, _open, _exiting, _initialized);
            if (active && _panel != null)
            {
                RefreshTheaterTitleFromStore();
                _panel.SetHistory(ChatConfigStore.LoadMultiTheaterHistory(_currentTheaterId), false);
                ApplySceneTagFromReply(item);
                ApplyReplyVisuals(item, true);
                return;
            }

            // 旧回合：服务已把回复写进它捕获的旧剧场历史；这里只允许刷新同一剧场/会话的聊天列表，
            // 绝不改视觉/口型/表情/预设/视线/自动接话。
            if (item != null && _panel != null && _open && !_exiting
                && _turnGuard.IsCurrentPair(item.ModelAId, item.ModelBId)
                && _turnGuard.IsCurrentSession(item.SessionId))
            {
                _panel.SetHistory(ChatConfigStore.LoadMultiTheaterHistory(_currentTheaterId), false);
            }

            Debug.Log("CI_MULTI reply stale role=" + item.Role
                + " itemPair=[" + item.ModelAId + "|" + item.ModelBId + "]"
                + " currentPair=[" + _turnGuard.CurrentAId + "|" + _turnGuard.CurrentBId + "]"
                + " itemSession=[" + item.SessionId + "] currentSession=[" + _turnGuard.CurrentSessionId + "]"
                + " gen=" + item.TurnGeneration + "/" + (start != null ? start.TurnGeneration : 0)
                + " saved=" + !string.IsNullOrEmpty(item.StoredText));
        }

        private void ApplyReplyVisuals(MultiReplyItem item, bool active)
        {
            if (!active || item == null) return;
            if (item.Ok)
            {
                var slotEndAt = 0f;
                if (item.TalkingMs > 0)
                {
                    slotEndAt = EnqueueSpeech(item);
                }

                var otherName = item.Role == "A" ? _bName : _aName;
                var gazeEnabled = _multiSettings == null || _multiSettings.gazeAi;
                var peer = MultiTheaterGazeRules.ShouldPeerGaze(gazeEnabled, item.CleanReply, otherName,
                    item.RespondsToPeer, item.ChainIndex);
                if (peer)
                {
                    var remaining = Mathf.Max(0f, slotEndAt - Time.unscaledTime);
                    var hold = MultiTheaterGazeRules.HoldSecondsForRemaining(remaining);
                    var reason = item.RespondsToPeer || item.ChainIndex > 0 ? "reply-chain" : "reply-mention";
                    ApplyContextGaze(item.Role == "A" ? "A_speaker" : "B_speaker", reason, hold);
                }
                else
                {
                    var keepPeerHold = gazeEnabled && IsPeerGazeCue(_gazeCue)
                        && _gazeReturnAt > Time.unscaledTime;
                    if (!keepPeerHold)
                    {
                        ApplyContextGaze("front", gazeEnabled ? "reply-user" : "reply-gaze-off", 0f);
                    }
                }

                if (item.ExprControl && item.Parsed != null)
                {
                    ExecuteRoleActions(item);
                }
            }
            else
            {
                ClearMultiSpeech("reply-failed");
                ApplyContextGaze("front", "reply-failed", 0f);
            }

            Debug.Log("CI_MULTI_VISUAL role=" + item.Role + " ok=" + item.Ok + " talkMs=" + item.TalkingMs
                + " gaze=" + _gazeCue);
        }

        private void ExecuteRoleActions(MultiReplyItem item)
        {
            var isA = item.Role == "A";
            var modelId = isA ? _aId : _bId;
            var parsed = item.Parsed;
            for (var i = 0; i < parsed.Matches.Count; i++)
            {
                var match = parsed.Matches[i];
                if (match == null || match.Entry == null) continue;
                try
                {
                    if (isA) ExecuteActionA(match.Entry);
                    else ExecuteActionB(match.Entry);
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[MultiTheater] 执行角色动作失败：" + match.Entry.Name + " " + e.Message);
                }
            }

            for (var i = 0; i < parsed.PresetTokens.Count; i++)
            {
                try
                {
                    ExecutePresetToken(parsed.PresetTokens[i], modelId, isA);
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[MultiTheater] 执行角色预设失败：" + parsed.PresetTokens[i] + " " + e.Message);
                }
            }
        }

        private void ExecuteActionA(AiLabelVocabEntry entry)
        {
            if (entry.Kind == AiLabelKind.Expression)
            {
                if (_aExpr != null && _aExpr.Count > 0)
                {
                    _aExpr.Flash(entry.Name, ActionFlashSeconds);
                    _aChatFlashActive = true;
                    Debug.Log("CI_MULTI_ACTION role=A kind=Expression name=[" + entry.Name + "] ok=True");
                }
            }
            else if (entry.Kind == AiLabelKind.Action)
            {
                if (_aMotion != null && _aMotion.HasAction(entry.Name))
                {
                    var ok = _aMotion.PlayAutoAction(entry.Name, ActionMotionHoldSeconds);
                    Debug.Log("CI_MULTI_ACTION role=A kind=Action name=[" + entry.Name + "] ok=" + ok);
                }
            }
        }

        private void ExecuteActionB(AiLabelVocabEntry entry)
        {
            if (_bHost == null || !_bHost.IsLoaded) return;
            if (entry.Kind == AiLabelKind.Expression)
            {
                var ok = _bHost.FlashExpression(entry.Name, ActionFlashSeconds);
                Debug.Log("CI_MULTI_ACTION role=B kind=Expression name=[" + entry.Name + "] ok=" + ok);
            }
            else if (entry.Kind == AiLabelKind.Action)
            {
                var ok = _bHost.PlayMotion(entry.Name, ActionMotionHoldSeconds);
                Debug.Log("CI_MULTI_ACTION role=B kind=Action name=[" + entry.Name + "] ok=" + ok);
            }
        }

        private void ExecutePresetToken(string tokenContent, string modelId, bool isA)
        {
            var name = PresetNameFromToken(tokenContent);
            if (name.Length == 0) return;
            var settings = SettingsStore.Current;
            CustomPreset match = null;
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

            if (match == null)
            {
                Debug.Log("CI_MULTI_ACTION role=" + (isA ? "A" : "B") + " preset notFound name=[" + name + "]");
                return;
            }

            var copy = CopyPresetForPlay(match);
            if (isA)
            {
                if (_aPresets == null)
                {
                    Debug.Log("CI_MULTI_ACTION role=A preset skip runnerNull name=[" + name + "]");
                    return;
                }

                var ok = _aPresets.Apply(copy);
                if (ok) _aChatPresetActive = true;
                Debug.Log("CI_MULTI_ACTION role=A preset name=[" + name + "] ok=" + ok);
            }
            else if (_bHost != null)
            {
                var ok = _bHost.ApplyPreset(copy);
                Debug.Log("CI_MULTI_ACTION role=B preset name=[" + name + "] ok=" + ok);
            }
        }

        private static string PresetNameFromToken(string content)
        {
            var trimmed = (content ?? string.Empty).Trim();
            if (trimmed.StartsWith("预设:", StringComparison.Ordinal)) return trimmed.Substring(3).Trim();
            if (trimmed.StartsWith("预设：", StringComparison.Ordinal)) return trimmed.Substring(3).Trim();
            return string.Empty;
        }

        public static CustomPreset CopyPresetForPlay(CustomPreset preset)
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
            if (preset.expressionNames != null) copy.expressionNames.AddRange(preset.expressionNames);
            if (preset.@params != null)
            {
                for (var i = 0; i < preset.@params.Count; i++)
                {
                    var p = preset.@params[i];
                    if (p != null) copy.@params.Add(new CustomPresetParam { id = p.id, value = p.value });
                }
            }

            return copy;
        }

        private MultiSendContext BuildSendContext()
        {
            var settings = SettingsStore.Current;
            var mouthRate = settings != null ? settings.mouthRate : 4.5f;
            var exprA = new List<string>();
            if (_aExpr != null && _aExpr.Names != null)
            {
                for (var i = 0; i < _aExpr.Names.Count; i++) exprA.Add(_aExpr.Names[i]);
            }

            var actionsA = new List<string>();
            if (_aMotion != null)
            {
                for (var i = 0; i < _aMotion.ActionCount; i++) actionsA.Add(_aMotion.ActionNameAt(i));
            }

            var exprB = new List<string>();
            var actionsB = new List<string>();
            if (_bHost != null)
            {
                var names = _bHost.ExpressionNames;
                for (var i = 0; i < names.Count; i++) exprB.Add(names[i]);
                var motions = _bHost.MotionNames;
                for (var i = 0; i < motions.Count; i++) actionsB.Add(motions[i]);
            }

            return new MultiSendContext
            {
                SessionId = _currentTheaterId,
                ModelAId = _aId,
                ModelBId = _bId,
                NameA = _aName,
                NameB = _bName,
                PersonaA = _theaterRecord.personaA != null ? _theaterRecord.personaA.Clone() : null,
                PersonaB = _theaterRecord.personaB != null ? _theaterRecord.personaB.Clone() : null,
                World = _theaterRecord.world,
                Mode = _theaterRecord.mode,
                ExprControl = _theaterRecord.exprControl,
                ExpressionNamesA = exprA,
                ActionNamesA = actionsA,
                ExpressionNamesB = exprB,
                ActionNamesB = actionsB,
                Presets = settings != null ? settings.customPresets : null,
                MouthRateA = mouthRate,
                MouthRateB = mouthRate,
                TalkFixedOn = settings != null && settings.talkFixedOn,
                TalkFixedSec = settings != null ? settings.talkFixedSec : SpeechTiming.TalkFixedDefaultSec,
                SceneRule = _multiSettings.bgAi
                    ? MultiSceneBackground.BuildPromptRule(MultiSceneBackground.AvailableNames())
                    : string.Empty
            };
        }

        public void CancelTurn()
        {
            CancelTurnInternal("ui-cancel");
        }

        private void CancelTurnInternal(string reason)
        {
            if (!_turnActive && !_service.Busy) return;
            _service.CancelTurn();
            _turnGuard.Detach();
            _turnTask = null;
            _turnStart = null;
            _turnActive = false;
            _lastTypingRole = "__none";
            if (_panel != null && _open)
            {
                _panel.SetTyping(string.Empty, string.Empty);
                _panel.SetHistory(ChatConfigStore.LoadMultiTheaterHistory(_currentTheaterId), false);
            }

            ClearMultiSpeech("cancel-" + reason);
            ApplyContextGaze("front", "cancel");
            Debug.Log("CI_MULTI cancel reason=" + reason);
        }

        /// <summary>关闭/切 B/离开剧场时脱离当前回合：不取消请求，回复仍由服务写入历史；不再改表情/口型/自动接话。</summary>
        private void DetachActiveTurn(string reason)
        {
            ClearMultiSpeech("detach-" + reason);
            if (!_turnActive && _turnTask == null)
            {
                _turnGuard.Detach();
                return;
            }

            _turnGuard.Detach();
            _turnTask = null;
            _turnStart = null;
            _turnActive = false;
            _lastTypingRole = "__none";
            if (_panel != null) _panel.SetTyping(string.Empty, string.Empty);
            Debug.Log("CI_MULTI turn detached reason=" + reason + " serviceBusy=" + _service.Busy
                + " pair=[" + _turnGuard.CurrentAId + "|" + _turnGuard.CurrentBId + "]"
                + " session=[" + _turnGuard.CurrentSessionId + "]");
        }

        private void ProcessTurnCompletion()
        {
            if (_turnTask == null || !_turnTask.IsCompleted) return;
            var task = _turnTask;
            _turnTask = null;
            var start = _turnStart;
            _turnStart = null;
            _turnActive = false;
            _turnGuard.Detach();
            _lastTypingRole = "__none";
            MultiTurnResult result;
            if (task.IsFaulted)
            {
                var ex = task.Exception != null ? task.Exception.GetBaseException() : null;
                result = new MultiTurnResult
                {
                    Status = ChatSendStatus.Error,
                    Error = ex != null ? LlmClient.ScrubSecret(ex.Message, string.Empty) : MultiTexts.UnknownError
                };
            }
            else if (task.IsCanceled)
            {
                result = new MultiTurnResult { Status = ChatSendStatus.Cancelled, Cancelled = true };
            }
            else
            {
                result = task.Result ?? new MultiTurnResult { Status = ChatSendStatus.Error, Error = MultiTexts.UnknownError };
            }

            var pairOk = start != null && _turnGuard.IsCurrentPair(start.ModelAId, start.ModelBId)
                && _turnGuard.IsCurrentSession(start.SessionId);
            var active = _open && !_exiting && !IsLoadBusy && pairOk;
            if (!active)
            {
                Debug.Log("CI_MULTI turn done stale status=" + result.Status
                    + " replies=" + result.Replies.Count
                    + " pair=[" + (start != null ? start.ModelAId + "|" + start.ModelBId : "-") + "]"
                    + " currentPair=[" + _turnGuard.CurrentAId + "|" + _turnGuard.CurrentBId + "]");
                return;
            }

            if (_panel != null)
            {
                RefreshTheaterTitleFromStore();
                _panel.SetTyping(string.Empty, string.Empty);
                _panel.SetHistory(ChatConfigStore.LoadMultiTheaterHistory(_currentTheaterId), false);
                _panel.SetSendEnabled(true);
                if (result.Status == ChatSendStatus.Error && result.Replies.Count == 0)
                {
                    _panel.ShowErrorCard("发送失败", string.IsNullOrEmpty(result.Error) ? MultiTexts.UnknownError : result.Error);
                }
            }

            if (result.Cancelled)
            {
                ClearMultiSpeech("done-cancel");
                ApplyContextGaze("front", "cancelled");
            }
            else if (start != null && result.Replies.Count == 0 && result.Status != ChatSendStatus.Ok)
            {
                ClearMultiSpeech("done-error");
                ApplyContextGaze("front", "done-empty");
            }

            Debug.Log("CI_MULTI turn done status=" + result.Status + " replies=" + result.Replies.Count
                + " cancelled=" + result.Cancelled);
        }

        // ------------------------------------------------------------------ 说话队列

        private string ActiveSpeechRole { get { return _speechQueue.Active != null ? _speechQueue.Active.Role : string.Empty; } }

        private float EnqueueSpeech(MultiReplyItem item)
        {
            if (item == null || item.TalkingMs <= 0) return 0f;
            if (SpeechTiming.VisibleCharCount(item.CleanReply) <= 0) return 0f;
            var now = Time.unscaledTime;
            var slot = _speechQueue.Enqueue(item.Role, item.CleanReply, item.TalkingMs, now);
            if (slot == null) return 0f;
            Debug.Log("CI_MULTI_SPEECH enqueue role=" + slot.Role + " ms=" + slot.DurationMs
                + " startAt=" + slot.StartAt.ToString("F2") + " endAt=" + slot.EndAt.ToString("F2")
                + " activeRole=" + ActiveSpeechRole);
            TickSpeechQueue();
            return slot.EndAt;
        }

        private void TickSpeechQueue()
        {
            var now = Time.unscaledTime;
            var previous = _speechQueue.Active;
            var started = _speechQueue.Tick(now);
            if (previous != null && !ReferenceEquals(previous, _speechQueue.Active))
            {
                StopSpeechRole(previous.Role);
                Debug.Log("CI_MULTI_SPEECH end role=" + previous.Role + " at=" + now.ToString("F2")
                    + " activeRole=" + ActiveSpeechRole);
            }

            if (started != null)
            {
                var seconds = started.DurationMs / 1000f;
                if (started.Role == "A")
                {
                    if (_aMouth != null) _aMouth.Speak(started.Text, seconds);
                }
                else if (started.Role == "B")
                {
                    if (_bHost != null) _bHost.Speak(started.Text, seconds);
                }

                ExtendPeerGazeHold(started.EndAt);
                Debug.Log("CI_MULTI_SPEECH start role=" + started.Role + " ms=" + started.DurationMs
                    + " endAt=" + started.EndAt.ToString("F2") + " activeRole=" + ActiveSpeechRole);
            }
        }

        private void StopSpeechRole(string role)
        {
            if (role == "A")
            {
                if (_aMouth != null) _aMouth.Stop();
            }
            else if (role == "B")
            {
                if (_bHost != null) _bHost.StopSpeech();
            }
        }

        private void ClearMultiSpeech(string reason)
        {
            var active = ActiveSpeechRole;
            var pending = _speechQueue.PendingCount;
            var had = _speechQueue.Active != null || pending > 0;
            _speechQueue.Clear();
            if (_aMouth != null) _aMouth.Stop();
            if (_bHost != null) _bHost.StopSpeech();
            if (had || _open)
            {
                Debug.Log("CI_MULTI_SPEECH clear reason=" + reason + " activeRole=" + active
                    + " pending=" + pending + " activeRoleAfter=" + ActiveSpeechRole);
            }
        }

        // ------------------------------------------------------------------ 语境视线

        private static bool IsPeerGazeCue(string cue)
        {
            return cue == "A_speaker" || cue == "B_speaker" || cue == "A_listener" || cue == "B_listener";
        }

        private void ExtendPeerGazeHold(float slotEndAt)
        {
            var now = Time.unscaledTime;
            if (!IsPeerGazeCue(_gazeCue) || _gazeReturnAt <= now) return;
            var candidate = Mathf.Max(now + MultiTheaterGazeRules.HoldMin,
                slotEndAt + MultiTheaterGazeRules.HoldTail);
            if (candidate > _gazeReturnAt) _gazeReturnAt = candidate;
        }

        public void ApplyContextGaze(string cue, string reason, float holdSeconds = 0f)
        {
            var now = Time.unscaledTime;
            var previousCue = _gazeCue;
            var previousReturn = _gazeReturnAt;
            _gazeCue = string.IsNullOrEmpty(cue) ? "front" : cue;
            var aFrac = _layout != null ? _layout.aFraction : 0.27f;
            var bFrac = _layout != null ? _layout.bFraction : 0.73f;
            var dir = MultiTheaterGazeRules.Direction(aFrac, bFrac);
            var peerCue = IsPeerGazeCue(_gazeCue);
            var lookA = MultiTheaterGazeRules.LookTarget(dir, true, peerCue);
            var lookB = MultiTheaterGazeRules.LookTarget(dir, false, peerCue);

            var targetA = new Vector2(lookA, 0f);
            var targetB = new Vector2(lookB, 0f);
            if (_aGaze != null) _aGaze.SetScriptedGaze(targetA, true);
            if (_bHost != null && _bHost.IsLoaded)
            {
                if (Mathf.Abs(lookB) > 0.001f) _bHost.SetGaze(targetB);
                else _bHost.ClearGaze();
            }

            var newReturn = holdSeconds > 0f ? now + holdSeconds : 0f;
            if (peerCue && holdSeconds > 0f && IsPeerGazeCue(previousCue) && previousReturn > now)
            {
                newReturn = Mathf.Max(newReturn, previousReturn);
            }

            _gazeReturnAt = newReturn;
            _gazeReadbackAt = now + 0.25f;
            Debug.Log("CI_MULTI_GAZE cue=" + _gazeCue + " reason=" + reason
                + " a=" + lookA.ToString("F2") + " b=" + lookB.ToString("F2")
                + " hold=" + holdSeconds.ToString("F2"));
        }

        private void LogGazeReadback()
        {
            var aAngle = float.NaN;
            if (_aBridge != null)
            {
                var p = _aBridge.Find("ParamAngleX");
                if (p != null) aAngle = p.Value;
            }

            var aEye = float.NaN;
            if (_aBridge != null)
            {
                var ap = _aBridge.Find("ParamEyeBallX");
                if (ap != null) aEye = ap.Value;
            }

            var bAngle = float.NaN;
            var bBody = float.NaN;
            var bEye = float.NaN;
            if (_bHost != null && _bHost.IsLoaded)
            {
                bAngle = _bHost.ReadParam("ParamAngleX");
                bBody = _bHost.ReadParam("ParamBodyAngleX");
                bEye = _bHost.ReadParam("ParamEyeBallX");
            }

            var aTarget = _aGaze != null ? _aGaze.ScriptedTarget : Vector2.zero;
            var bTarget = _bHost != null ? _bHost.GazeTarget : Vector2.zero;
            Debug.Log("CI_MULTI_GAZE_READBACK cue=" + _gazeCue
                + " aActive=" + (_aGaze != null && _aGaze.ScriptedGazeActive)
                + " aTarget=" + aTarget.x.ToString("F2")
                + " aAngleX=" + aAngle.ToString("F2")
                + " aEyeX=" + aEye.ToString("F2")
                + " bTarget=" + bTarget.x.ToString("F2")
                + " bAngleX=" + bAngle.ToString("F2")
                + " bBodyX=" + bBody.ToString("F2")
                + " bEyeX=" + bEye.ToString("F2"));
        }

        private void SetUserGazeSuppressed(bool suppressed)
        {
            if (_userGazeSuppressed == suppressed && _aGaze != null
                && _aGaze.UserTrackingSuppressed == suppressed) return;
            _userGazeSuppressed = suppressed;
            if (_aGaze != null) _aGaze.SetUserTrackingSuppressed(suppressed);
        }

        private void ClearTheaterGaze()
        {
            _gazeCue = "front";
            _gazeReturnAt = 0f;
            if (_aGaze != null) _aGaze.ClearScriptedGaze();
            if (_bHost != null) _bHost.ClearGaze();
        }

        // ------------------------------------------------------------------ 布局

        private void ApplyLayout()
        {
            if (!_initialized || _view == null || _bHost == null || !_bHost.IsLoaded) return;
            var aRoot = _view.StageModelRoot;
            var bRoot = _bHost.ModelRoot;
            var cam = _view.ViewCamera;
            if (aRoot == null || bRoot == null || cam == null)
            {
                _layoutPending = true;
                return;
            }

            if (!_aBaseSaved)
            {
                _aBaseScale = aRoot.localScale;
                _aBaseSaved = true;
            }

            if (_layout == null) _layout = new MultiLayout { bModelId = _bId };
            var viewportAspect = (float)Screen.width / Mathf.Max(1, Screen.height);
            var aspectA = ModelAspect(aRoot);
            var aspectB = ModelAspect(bRoot);
            Rect vpTargetA;
            Rect vpTargetB;
            MultiLayoutMath.ComputeRoleRect(_layout.aFraction, _layout.aOffsetY, _layout.scaleA, aspectA,
                viewportAspect, _view.TopBarFraction, MultiTheaterPanel.ChatTopFraction, out vpTargetA);
            MultiLayoutMath.ComputeRoleRect(_layout.bFraction, _layout.bOffsetY, _layout.scaleB, aspectB,
                viewportAspect, _view.TopBarFraction, MultiTheaterPanel.ChatTopFraction, out vpTargetB);
            var worldA = ViewportToWorldRect(cam, vpTargetA);
            var worldB = ViewportToWorldRect(cam, vpTargetB);

            aRoot.localScale = _aBaseScale;
            bRoot.localScale = _bBaseScale;
            Bounds boundsA;
            Bounds boundsB;
            if (!FitRootToRectHeight(aRoot, worldA, out boundsA)
                || !FitRootToRectHeight(bRoot, worldB, out boundsB))
            {
                _layoutPending = true;
                return;
            }

            _layoutPending = false;
            _lastScreenW = Screen.width;
            _lastScreenH = Screen.height;
            Rect vpA;
            Rect vpB;
            if (!BoundsToViewport(cam, boundsA, out vpA) || !BoundsToViewport(cam, boundsB, out vpB))
            {
                return;
            }

            _lastVpA = vpA;
            _lastVpB = vpB;
            var onA = MultiLayoutMath.IsOnScreen(vpA, 0.01f);
            var onB = MultiLayoutMath.IsOnScreen(vpB, 0.01f);
            var screenRect = new Rect(0f, 0f, 1f, 1f);
            var visibleA = vpA.Overlaps(screenRect);
            var visibleB = vpB.Overlaps(screenRect);
            var overlap = vpA.Overlaps(vpB);
            var key = Screen.width + "x" + Screen.height + "|" + _layout.aFraction + "|" + _layout.bFraction
                + "|" + _layout.aOffsetY + "|" + _layout.bOffsetY + "|" + _layout.scaleA + "|" + _layout.scaleB
                + "|" + vpA + "|" + vpB;
            if (key != _lastLayoutLog)
            {
                _lastLayoutLog = key;
                Debug.Log("CI_MULTI_LAYOUT screen=" + Screen.width + "x" + Screen.height
                    + " sel=" + (_selectedRole == 0 ? "A" : "B")
                    + " aFrac=" + _layout.aFraction.ToString("F2") + " bFrac=" + _layout.bFraction.ToString("F2")
                    + " aY=" + _layout.aOffsetY.ToString("F2") + " bY=" + _layout.bOffsetY.ToString("F2")
                    + " scaleA=" + _layout.scaleA.ToString("F2") + " scaleB=" + _layout.scaleB.ToString("F2")
                    + " vpA=" + FmtRect(vpA) + " vpB=" + FmtRect(vpB)
                    + " onScreenA=" + onA + " onScreenB=" + onB
                    + " visibleA=" + visibleA + " visibleB=" + visibleB + " overlap=" + overlap
                    + " ok=" + (visibleA && visibleB));
            }
        }

        /// <summary>画质重载 A 后立即恢复 A 的剧场槽位/缩放/偏移（不等 B 重载完成），不写布局文件。</summary>
        private void ApplyATheaterLayoutNow()
        {
            if (!_initialized || _view == null) return;
            var aRoot = _view.StageModelRoot;
            var cam = _view.ViewCamera;
            if (aRoot == null || cam == null) return;
            if (!_aBaseSaved)
            {
                _aBaseScale = aRoot.localScale;
                _aBaseSaved = true;
            }

            if (_layout == null) _layout = new MultiLayout { bModelId = _bId };
            var viewportAspect = (float)Screen.width / Mathf.Max(1, Screen.height);
            var aspectA = ModelAspect(aRoot);
            Rect targetA;
            MultiLayoutMath.ComputeRoleRect(_layout.aFraction, _layout.aOffsetY, _layout.scaleA, aspectA,
                viewportAspect, _view.TopBarFraction, MultiTheaterPanel.ChatTopFraction, out targetA);
            var worldA = ViewportToWorldRect(cam, targetA);
            aRoot.localScale = _aBaseScale;
            Bounds boundsA;
            if (!FitRootToRectHeight(aRoot, worldA, out boundsA)) return;
            Rect vpA = default(Rect);
            if (BoundsToViewport(cam, boundsA, out vpA)) _lastVpA = vpA;
            _layoutPending = false;
            Debug.Log("CI_MULTI_LAYOUT_A_EARLY screen=" + Screen.width + "x" + Screen.height
                + " aFrac=" + _layout.aFraction.ToString("F2") + " aY=" + _layout.aOffsetY.ToString("F2")
                + " scaleA=" + _layout.scaleA.ToString("F2") + " vpA=" + FmtRect(vpA));
        }

        private static float ModelAspect(Transform root)
        {
            var bounds = ComputeModelBounds(root);
            return bounds.size.y > 0.0001f ? bounds.size.x / bounds.size.y : 0.5f;
        }

        private static bool FitRootToRectHeight(Transform root, Rect worldRect, out Bounds fitted)
        {
            fitted = new Bounds();
            var bounds = ComputeModelBounds(root);
            if (bounds.size.x <= 0.0001f || bounds.size.y <= 0.0001f || worldRect.height <= 0.0001f) return false;
            var scale = worldRect.height / bounds.size.y;
            root.localScale = root.localScale * scale;
            var scaled = ComputeModelBounds(root);
            if (scaled.size.x <= 0.0001f || scaled.size.y <= 0.0001f) return false;
            var delta = new Vector3(worldRect.center.x - scaled.center.x, worldRect.yMin - scaled.min.y, 0f);
            root.position = root.position + delta;
            fitted = ComputeModelBounds(root);
            return fitted.size.x > 0.0001f && fitted.size.y > 0.0001f;
        }

        private static Rect ViewportToWorldRect(Camera cam, Rect viewportRect)
        {
            var min = cam.ViewportToWorldPoint(new Vector3(viewportRect.xMin, viewportRect.yMin, 0f));
            var max = cam.ViewportToWorldPoint(new Vector3(viewportRect.xMax, viewportRect.yMax, 0f));
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        private static Bounds ComputeModelBounds(Transform root)
        {
            if (root == null) return new Bounds();
            var has = false;
            var bounds = new Bounds();
            var renderers = root.GetComponentsInChildren<MeshRenderer>(true);
            for (var i = 0; i < renderers.Length; i++)
            {
                var renderer = renderers[i];
                if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
                if (renderer.sharedMaterial == null) continue;
                var filter = renderer.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null) continue;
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

        private static bool BoundsToViewport(Camera cam, Bounds bounds, out Rect rect)
        {
            rect = new Rect();
            if (cam == null || bounds.size.x <= 0.0001f || bounds.size.y <= 0.0001f) return false;
            var z = bounds.center.z;
            var min = cam.WorldToViewportPoint(new Vector3(bounds.min.x, bounds.min.y, z));
            var max = cam.WorldToViewportPoint(new Vector3(bounds.max.x, bounds.max.y, z));
            rect = Rect.MinMaxRect(Mathf.Min(min.x, max.x), Mathf.Min(min.y, max.y),
                Mathf.Max(min.x, max.x), Mathf.Max(min.y, max.y));
            return true;
        }

        private static string FmtRect(Rect r)
        {
            return "[" + r.xMin.ToString("F3") + "," + r.yMin.ToString("F3") + ","
                + r.xMax.ToString("F3") + "," + r.yMax.ToString("F3") + "]";
        }

        // ------------------------------------------------------------------ 舞台拖动 / 选中

        private void HandleStageInput()
        {
            if (IsLoadBusy || Time.frameCount <= _stageInputBlockUntilFrame) return;
            if (!_open || _panel == null || _panel.IsCardOpen) return;
            if (_view == null || _view.ViewCamera == null || _layout == null) return;
            var settingsOpen = _settings != null && _settings.IsOpen;
            var cam = _view.ViewCamera;

            // 双指缩放：对选中（或双指中点命中）的角色实时缩放，松手保存
            if (Input.touchCount >= 2)
            {
                var t0 = Input.GetTouch(0);
                var t1 = Input.GetTouch(1);
                if (settingsOpen && (_settings.IsPointerOverPanel(t0.position) || _settings.IsPointerOverPanel(t1.position)))
                {
                    return;
                }

                var mid = (t0.position + t1.position) * 0.5f;
                var midVp3 = cam.ScreenToViewportPoint(mid);
                var midVp = new Vector2(midVp3.x, midVp3.y);
                if (!_pinching)
                {
                    _pinching = true;
                    _dragging = false;
                    _pinchRole = HitTestRole(midVp);
                    _selectedRole = _pinchRole;
                    _pinchStartDist = Mathf.Max(1f, Vector2.Distance(t0.position, t1.position));
                    _pinchStartScale = _pinchRole == 0 ? _layout.scaleA : _layout.scaleB;
                    Debug.Log("CI_MULTI_PINCH start role=" + (_pinchRole == 0 ? "A" : "B")
                        + " scale=" + _pinchStartScale.ToString("F2"));
                }

                var dist = Vector2.Distance(t0.position, t1.position);
                var newScale = MultiLayoutMath.ClampScale(_pinchStartScale * (dist / _pinchStartDist));
                if (_pinchRole == 0) _layout.scaleA = newScale;
                else _layout.scaleB = newScale;
                ApplyLayout();
                if (settingsOpen) _settings.RefreshAll();
                return;
            }

            if (_pinching)
            {
                _pinching = false;
                PersistCurrentLayout();
                if (settingsOpen) _settings.RefreshAll();
                Debug.Log("CI_MULTI_PINCH end role=" + (_pinchRole == 0 ? "A" : "B")
                    + " a=" + _layout.scaleA.ToString("F2") + " b=" + _layout.scaleB.ToString("F2"));
                return;
            }

            var pointerDown = false;
            var pointerHeld = false;
            var pointerUp = false;
            var pointer = Vector2.zero;
            if (Input.touchCount > 0)
            {
                var touch = Input.GetTouch(0);
                pointer = touch.position;
                pointerDown = touch.phase == TouchPhase.Began;
                pointerHeld = touch.phase == TouchPhase.Moved || touch.phase == TouchPhase.Stationary;
                pointerUp = touch.phase == TouchPhase.Ended || touch.phase == TouchPhase.Canceled;
            }
            else
            {
                pointer = Input.mousePosition;
                pointerDown = Input.GetMouseButtonDown(0);
                pointerHeld = Input.GetMouseButton(0) && !pointerDown;
                pointerUp = Input.GetMouseButtonUp(0);
            }

            var overUi = settingsOpen
                ? _settings.IsPointerOverPanel(pointer)
                : (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject());
            if (pointerDown && !overUi)
            {
                var vp3 = cam.ScreenToViewportPoint(pointer);
                var vp = new Vector2(vp3.x, vp3.y);
                if (vp.y >= MultiTheaterPanel.ChatTopFraction - 0.02f
                    && vp.y <= 1f - _view.TopBarFraction + 0.01f)
                {
                    var role = HitTestRole(vp);
                    if (settingsOpen)
                    {
                        _selectedRole = role;
                        if (_settings != null) _settings.RefreshAll();
                    }
                    else
                    {
                        SetSelectedRole(role);
                    }

                    _dragging = true;
                    _dragRole = role;
                    _dragMoved = false;
                    _dragStartViewport = vp;
                    _dragStartFraction = role == 0 ? _layout.aFraction : _layout.bFraction;
                    _dragStartOffset = role == 0 ? _layout.aOffsetY : _layout.bOffsetY;
                }
            }

            if (_dragging && (pointerHeld || pointerDown))
            {
                var vp3 = cam.ScreenToViewportPoint(pointer);
                var vp = new Vector2(vp3.x, vp3.y);
                var delta = vp - _dragStartViewport;
                if (Mathf.Abs(delta.x) > 0.001f || Mathf.Abs(delta.y) > 0.001f) _dragMoved = true;
                if (_dragMoved)
                {
                    var newFrac = MultiLayoutMath.ClampFraction(_dragStartFraction + delta.x);
                    var newOff = MultiLayoutMath.ClampCenterY(_dragStartOffset + delta.y);
                    if (_dragRole == 0)
                    {
                        _layout.aFraction = newFrac;
                        _layout.aOffsetY = newOff;
                    }
                    else
                    {
                        _layout.bFraction = newFrac;
                        _layout.bOffsetY = newOff;
                    }

                    ApplyLayout();
                }
            }

            if (_dragging && pointerUp)
            {
                _dragging = false;
                if (_dragMoved)
                {
                    PersistCurrentLayout();
                    Debug.Log("CI_MULTI_DRAG role=" + (_dragRole == 0 ? "A" : "B")
                        + " aFrac=" + _layout.aFraction.ToString("F2")
                        + " bFrac=" + _layout.bFraction.ToString("F2")
                        + " aOff=" + _layout.aOffsetY.ToString("F2")
                        + " bOff=" + _layout.bOffsetY.ToString("F2")
                        + " aScale=" + _layout.scaleA.ToString("F2")
                        + " bScale=" + _layout.scaleB.ToString("F2"));
                    if (_settings != null) _settings.RefreshAll();
                }
            }
        }

        private int HitTestRole(Vector2 viewportPoint)
        {
            if (_lastVpA.width > 0.001f && _lastVpA.Contains(viewportPoint)) return 0;
            if (_lastVpB.width > 0.001f && _lastVpB.Contains(viewportPoint)) return 1;
            var da = Mathf.Abs(viewportPoint.x - _layout.aFraction);
            var db = Mathf.Abs(viewportPoint.x - _layout.bFraction);
            return da <= db ? 0 : 1;
        }

        // ------------------------------------------------------------------ 历史/导出导入/头像

        public bool CreateTheater()
        {
            if (!CanStartOperation)
            {
                Debug.Log("CI_MULTI_THEATER_NEW skip reason=loading");
                if (_settings != null) _settings.SetStatus(MultiTexts.TheaterLoading, false);
                return false;
            }

            DetachActiveTurn("new-theater");
            ResetTheaterVisuals("new-theater");
            MultiTheaterInfo created;
            string error;
            if (!ChatConfigStore.CreateMultiTheater(out created, out error) || created == null)
            {
                if (_panel != null)
                {
                    _panel.ShowErrorCard(MultiTexts.TheaterCreateFailedTitle,
                        (string.IsNullOrEmpty(error) ? "新建剧场失败" : error) + "\n当前剧场未修改。");
                }

                if (_settings != null) _settings.SetStatus(error, true);
                Debug.Log("CI_MULTI_THEATER_NEW fail error=[" + error + "]");
                return false;
            }

            if (!MultiTheaterModelSwap.SameModels(_aId, _bId, created.modelAId, created.modelBId))
            {
                SwitchToTheaterRecord(created, "new-theater", false);
            }
            else
            {
                ApplyTheaterRecord(created, true);
            }

            if (_panel != null)
            {
                _panel.ClearInput();
                _panel.ShowToast(MultiTexts.TheaterCreatedToast);
            }

            if (_settings != null) _settings.SetStatus(MultiTexts.TheaterCreatedToast, false);
            Debug.Log("CI_MULTI_THEATER_NEW id=[" + created.id + "] a=[" + created.modelAId + "] b=["
                + created.modelBId + "]");
            return true;
        }

        public bool RenameTheater(string theaterId, string title, out string error)
        {
            error = string.Empty;
            if (!CanStartOperation)
            {
                error = MultiTexts.RenameTheaterLoading;
                Debug.Log("CI_MULTI_THEATER_RENAME skip reason=loading id=[" + theaterId + "]");
                return false;
            }

            string normalized;
            if (!ChatConfigStore.RenameMultiTheater(theaterId, title, out normalized, out error))
            {
                Debug.Log("CI_MULTI_THEATER_RENAME fail id=[" + theaterId + "] error=[" + error + "]");
                return false;
            }

            if (string.Equals(theaterId ?? string.Empty, _currentTheaterId, StringComparison.Ordinal))
            {
                var latest = ChatConfigStore.GetMultiTheater(theaterId);
                if (latest != null)
                {
                    _theaterRecord = latest;
                }
                else
                {
                    _theaterRecord.title = normalized;
                    _theaterRecord.manualTitle = true;
                }

                if (_panel != null) _panel.SetTheaterTitle(_theaterRecord.title);
            }

            Debug.Log("CI_MULTI_THEATER_RENAME id=[" + theaterId + "] title=[" + normalized + "] current="
                + string.Equals(theaterId ?? string.Empty, _currentTheaterId, StringComparison.Ordinal));
            return true;
        }

        public bool DeleteTheater(string theaterId)
        {
            if (!CanStartOperation)
            {
                Debug.Log("CI_MULTI_THEATER_DELETE skip reason=loading");
                if (_settings != null) _settings.SetStatus(MultiTexts.TheaterLoading, false);
                return false;
            }

            var deletingCurrent = string.Equals(theaterId ?? string.Empty, _currentTheaterId,
                StringComparison.Ordinal);
            DetachActiveTurn("delete-theater");
            if (deletingCurrent) ResetTheaterVisuals("delete-theater");
            string nextId;
            bool replacement;
            string error;
            if (!ChatConfigStore.DeleteMultiTheater(theaterId, out nextId, out replacement, out error))
            {
                if (_panel != null)
                {
                    _panel.ShowErrorCard(MultiTexts.TheaterDeleteFailedTitle,
                        (string.IsNullOrEmpty(error) ? "删除剧场失败" : error) + "\n当前剧场未修改。");
                }

                if (_settings != null) _settings.SetStatus(error, true);
                Debug.Log("CI_MULTI_THEATER_DELETE fail id=[" + theaterId + "] error=[" + error + "]");
                return false;
            }

            if (deletingCurrent)
            {
                var target = ChatConfigStore.GetMultiTheater(nextId);
                if (target == null)
                {
                    RecoverAfterDeleteSwitchFailed(null, "目标剧场不存在");
                    return false;
                }

                SwitchToTheaterRecord(target, "delete-theater", true);
            }
            else
            {
                if (_settings != null)
                {
                    if (_settings.IsOpen) _settings.OnTheaterChanged();
                    _settings.SetStatus(MultiTexts.TheaterDeletedToast, false);
                }

                if (_panel != null) _panel.ShowToast(MultiTexts.TheaterDeletedToast);
                Debug.Log("CI_MULTI_THEATER_DELETE id=[" + theaterId + "] replacement=" + replacement
                    + " current=[" + _currentTheaterId + "]");
            }

            return true;
        }

        public void ClearHistoryConfirmed()
        {
            if (!CanStartOperation)
            {
                Debug.Log("CI_MULTI history clear skip reason=loading");
                return;
            }

            DetachActiveTurn("clear-history");
            string error;
            if (!ChatConfigStore.ClearMultiTheaterHistory(_currentTheaterId, out error))
            {
                if (_panel != null)
                {
                    _panel.ShowErrorCard(MultiTexts.ClearConfirmTitle,
                        (string.IsNullOrEmpty(error) ? "清空剧场记录失败" : error) + "\n当前记录未修改。");
                }

                if (_settings != null) _settings.SetStatus(error, true);
                return;
            }

            var latest = ChatConfigStore.GetMultiTheater(_currentTheaterId);
            if (latest != null) _theaterRecord = latest.Clone();
            if (_panel != null)
            {
                _panel.SetHistory(ChatConfigStore.LoadMultiTheaterHistory(_currentTheaterId), true);
                _panel.SetTheaterTitle(_theaterRecord.title);
                _panel.ShowToast(ChatTexts.HistoryClearedToast);
            }

            if (_settings != null)
            {
                _settings.SetStatus(ChatTexts.HistoryClearedToast, false);
                if (_settings.IsOpen) _settings.OnTheaterChanged();
            }

            Debug.Log("CI_MULTI history cleared theater=[" + _currentTheaterId + "]");
        }

        public void ExportHistory()
        {
            if (!CanStartOperation || _exportPending) return;
            _exportPending = true;
            string error;
            var json = MultiTheaterTransfer.BuildExportJson(_currentTheaterId, out error);
            if (string.IsNullOrEmpty(json) || !string.IsNullOrEmpty(error))
            {
                _exportPending = false;
                if (_panel != null)
                {
                    _panel.ShowErrorCard(MultiTexts.ExportErrorTitle,
                        "导出失败：" + (string.IsNullOrEmpty(error) ? MultiTexts.UnknownError : error));
                }

                if (_settings != null) _settings.SetStatus(MultiTexts.ExportErrorTitle, true);
                Debug.Log("CI_MULTI export error=[" + (error ?? string.Empty) + "]");
                return;
            }

            var fileName = MultiTheaterTransfer.BuildFileName(_theaterRecord.title, DateTime.Now);
            ChatRecordTransfer.ExportRecord(fileName, json,
                uri =>
                {
                    _exportPending = false;
                    if (_panel != null) _panel.ShowToast(MultiTexts.ExportDoneToast);
                    if (_settings != null) _settings.SetStatus(MultiTexts.ExportDoneToast, false);
                    Debug.Log("CI_MULTI export done bytes=" + json.Length);
                },
                () =>
                {
                    _exportPending = false;
                    if (_settings != null) _settings.SetStatus(MultiTexts.ExportCancelledToast, false);
                },
                err =>
                {
                    _exportPending = false;
                    if (_panel != null)
                    {
                        _panel.ShowErrorCard(MultiTexts.ExportErrorTitle,
                            "导出失败：" + (string.IsNullOrEmpty(err) ? MultiTexts.UnknownError : err));
                    }

                    Debug.Log("CI_MULTI export error=[" + (err ?? string.Empty) + "]");
                });
        }

        public void PickImportHistory()
        {
            if (!CanStartOperation || _importPending) return;
            _importPending = true;
            ChatRecordTransfer.PickImport(OnImportPicked, OnImportCancelled, OnImportPickerError);
        }

        private void OnImportCancelled()
        {
            _importPending = false;
            if (_settings != null) _settings.SetStatus(MultiTexts.ImportCancelledToast, false);
        }

        private void OnImportPickerError(string code)
        {
            _importPending = false;
            var detail = MapImportError(code);
            if (_panel != null)
            {
                _panel.ShowErrorCard(MultiTexts.ImportErrorTitle, detail + "\n当前记录未修改。");
            }
        }

        private static string MapImportError(string code)
        {
            switch (code ?? string.Empty)
            {
                case "NO_ACTIVITY":
                case "ATTACH_FAILED":
                    return "无法打开文件选择器，请重试";
                case "TOO_LARGE":
                    return "文件过大（上限 4MB）";
                case "EMPTY":
                    return "文件为空";
                case "OPEN_STREAM_FAILED":
                case "COPY_FAILED":
                    return "读取所选文件失败，请重试";
                case "CANCELLED":
                    return "已取消选择";
                default:
                    return "选择文件失败：" + (!string.IsNullOrEmpty(code) ? code : MultiTexts.UnknownError);
            }
        }

        private void OnImportPicked(string path)
        {
            _importPending = false;
            string json;
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    if (_panel != null) _panel.ShowErrorCard(MultiTexts.ImportErrorTitle, "读取所选文件失败\n当前记录未修改。");
                    return;
                }

                if (new FileInfo(path).Length > ChatConfigStore.MaxTheaterTransferBytes)
                {
                    if (_panel != null) _panel.ShowErrorCard(MultiTexts.ImportErrorTitle, "文件过大（上限 4MB）\n当前记录未修改。");
                    return;
                }

                json = File.ReadAllText(path);
            }
            catch (Exception e)
            {
                if (_panel != null) _panel.ShowErrorCard(MultiTexts.ImportErrorTitle, "读取失败：" + e.Message + "\n当前记录未修改。");
                return;
            }
            finally
            {
                try { if (!string.IsNullOrEmpty(path) && File.Exists(path)) File.Delete(path); }
                catch (Exception) { }
            }

            var ids = _bHost != null ? _bHost.AllModelIds() : new string[0];
            var audit = MultiTheaterTransfer.AuditImport(json, ids, HasBuiltInModel);
            if (audit.Status != MultiTheaterImportStatus.Ok)
            {
                if (_panel != null)
                {
                    _panel.ShowErrorCard(MultiTexts.ImportErrorTitle,
                        (string.IsNullOrEmpty(audit.Error) ? "剧场记录格式非法" : audit.Error)
                        + "\n当前剧场未修改。");
                }

                Debug.Log("CI_MULTI import audit fail status=" + audit.Status + " error=[" + audit.Error + "]");
                return;
            }

            if (_panel != null)
            {
                _panel.ShowConfirmCard(MultiTexts.ImportConfirmTitle, MultiTexts.ImportConfirmBody,
                    MultiTexts.ImportConfirmOk, () => ApplyImportV2(audit));
            }
        }

        private void ApplyImportV2(MultiTheaterImportAudit audit)
        {
            if (audit == null || audit.Status != MultiTheaterImportStatus.Ok) return;
            if (!CanStartOperation)
            {
                if (_settings != null) _settings.SetStatus(MultiTexts.TheaterLoading, false);
                return;
            }

            DetachActiveTurn("import");
            var oldRecord = _theaterRecord.Clone();
            var target = oldRecord.Clone();
            target.modelAId = audit.ModelAId;
            target.modelAName = string.IsNullOrEmpty(audit.ModelAName) ? audit.ModelAId : audit.ModelAName;
            target.modelBId = audit.ModelBId;
            target.modelBName = string.IsNullOrEmpty(audit.ModelBName) ? audit.ModelBId : audit.ModelBName;
            if (MultiTheaterModelSwap.SameModels(_aId, _bId, target.modelAId, target.modelBId))
            {
                ResetTheaterVisuals("import");
                string error;
                if (!MultiTheaterTransfer.ApplyImport(_currentTheaterId, audit, out error))
                {
                    if (_panel != null)
                    {
                        _panel.ShowErrorCard(MultiTexts.ImportErrorTitle,
                            (string.IsNullOrEmpty(error) ? "写入失败" : error) + "\n当前剧场未修改。");
                    }

                    Debug.Log("CI_MULTI import fail error=[" + error + "]");
                    return;
                }

                var updated = ChatConfigStore.GetMultiTheater(_currentTheaterId);
                if (updated != null)
                {
                    _aId = updated.modelAId ?? string.Empty;
                    _bId = updated.modelBId ?? string.Empty;
                    _multiSettings.lastBModelId = _bId;
                    ChatConfigStore.SaveMultiSettings(_multiSettings);
                    ApplyTheaterRecord(updated, true);
                }

                if (_panel != null) _panel.ShowToast(MultiTexts.ImportDoneToast);
                if (_settings != null) _settings.SetStatus(MultiTexts.ImportDoneToast, false);
                Debug.Log("CI_MULTI import applied count=" + audit.Messages.Count + " modelsSame=True theater=["
                    + _currentTheaterId + "]");
                return;
            }

            StartImportTheaterLoad(target, audit, oldRecord);
        }

        private void StartImportTheaterLoad(MultiTheaterInfo target, MultiTheaterImportAudit audit,
            MultiTheaterInfo oldRecord)
        {
            _theaterLoadGeneration++;
            var gen = _theaterLoadGeneration;
            _loadingTargetId = _currentTheaterId;
            _theaterLoading = true;
            _open = false;
            if (_panel != null)
            {
                _panel.SetTitle(MultiTexts.TheaterTitle + " · " + MultiTexts.TheaterLoading);
                _panel.SetSendEnabled(false);
                _panel.ShowLoading(MultiTexts.TheaterLoading);
            }

            if (_settings != null) _settings.SetBusy(true);
            ResetTheaterVisuals("import");
            var sessionId = _currentTheaterId;
            if (isActiveAndEnabled)
            {
                StartCoroutine(ImportTheaterRoutine(target.Clone(), audit, oldRecord.Clone(), gen, sessionId));
            }
            else
            {
                ImportTheaterBody(target.Clone(), audit, oldRecord.Clone(), gen, sessionId);
            }
        }

        private System.Collections.IEnumerator ImportTheaterRoutine(MultiTheaterInfo target,
            MultiTheaterImportAudit audit, MultiTheaterInfo oldRecord, int gen, string sessionId)
        {
            yield return null;
            if (!MultiTheaterLoadGuard.IsCurrent(sessionId, _currentTheaterId, gen, _theaterLoadGeneration))
            {
                Debug.Log("CI_MULTI_LOAD stale kind=import target=[" + sessionId + "] gen=" + gen + "/"
                    + _theaterLoadGeneration);
                yield break;
            }

            var prevA = _aId;
            var prevB = _bId;
            string error;
            if (!SwitchModelsForTarget(target, out error))
            {
                yield return null;
                if (!MultiTheaterLoadGuard.IsCurrent(sessionId, _currentTheaterId, gen, _theaterLoadGeneration))
                {
                    yield break;
                }

                ApplyTheaterRecord(oldRecord, false);
                FinishTheaterLoad();
                if (_panel != null)
                {
                    _panel.ShowErrorCard(MultiTexts.ImportErrorTitle,
                        error + "\n当前剧场未修改，记录未丢失。");
                }

                Debug.Log("CI_MULTI import fail models error=[" + error + "]");
                yield break;
            }

            if (!MultiTheaterTransfer.ApplyImport(_currentTheaterId, audit, out error))
            {
                var writeError = error;
                SwitchModelsForTarget(oldRecord, out error);
                yield return null;
                if (!MultiTheaterLoadGuard.IsCurrent(sessionId, _currentTheaterId, gen, _theaterLoadGeneration))
                {
                    yield break;
                }

                ApplyTheaterRecord(oldRecord, false);
                FinishTheaterLoad();
                if (_panel != null)
                {
                    _panel.ShowErrorCard(MultiTexts.ImportErrorTitle,
                        (string.IsNullOrEmpty(writeError) ? "写入失败" : writeError) + "\n已回滚，当前剧场未修改。");
                }

                Debug.Log("CI_MULTI import fail write error=[" + writeError + "]");
                yield break;
            }

            yield return null;
            if (!MultiTheaterLoadGuard.IsCurrent(sessionId, _currentTheaterId, gen, _theaterLoadGeneration))
            {
                yield break;
            }

            CommitImportTheater(target, audit, prevA, prevB);
        }

        private void ImportTheaterBody(MultiTheaterInfo target, MultiTheaterImportAudit audit,
            MultiTheaterInfo oldRecord, int gen, string sessionId)
        {
            if (!MultiTheaterLoadGuard.IsCurrent(sessionId, _currentTheaterId, gen, _theaterLoadGeneration))
            {
                Debug.Log("CI_MULTI_LOAD stale kind=import target=[" + sessionId + "] gen=" + gen + "/"
                    + _theaterLoadGeneration);
                return;
            }

            var prevA = _aId;
            var prevB = _bId;
            string error;
            if (!SwitchModelsForTarget(target, out error))
            {
                ApplyTheaterRecord(oldRecord, false);
                FinishTheaterLoad();
                if (_panel != null)
                {
                    _panel.ShowErrorCard(MultiTexts.ImportErrorTitle,
                        error + "\n当前剧场未修改，记录未丢失。");
                }

                Debug.Log("CI_MULTI import fail models error=[" + error + "]");
                return;
            }

            if (!MultiTheaterTransfer.ApplyImport(_currentTheaterId, audit, out error))
            {
                var writeError = error;
                SwitchModelsForTarget(oldRecord, out error);
                ApplyTheaterRecord(oldRecord, false);
                FinishTheaterLoad();
                if (_panel != null)
                {
                    _panel.ShowErrorCard(MultiTexts.ImportErrorTitle,
                        (string.IsNullOrEmpty(writeError) ? "写入失败" : writeError) + "\n已回滚，当前剧场未修改。");
                }

                Debug.Log("CI_MULTI import fail write error=[" + writeError + "]");
                return;
            }

            CommitImportTheater(target, audit, prevA, prevB);
        }

        private void CommitImportTheater(MultiTheaterInfo target, MultiTheaterImportAudit audit, string prevA,
            string prevB)
        {
            if (!string.Equals(prevA ?? string.Empty, target.modelAId ?? string.Empty, StringComparison.Ordinal))
            {
                _aBaseSaved = false;
                _aBaseScale = Vector3.one;
            }

            if (!string.Equals(prevB ?? string.Empty, target.modelBId ?? string.Empty, StringComparison.Ordinal))
            {
                _bBaseScale = _bHost != null && _bHost.ModelRoot != null ? _bHost.ModelRoot.localScale : Vector3.one;
            }

            _aId = target.modelAId ?? string.Empty;
            _bId = target.modelBId ?? string.Empty;
            _multiSettings.lastBModelId = _bId;
            ChatConfigStore.SaveMultiSettings(_multiSettings);
            var updated = ChatConfigStore.GetMultiTheater(_currentTheaterId);
            ResetTheaterVisuals("import");
            ApplyTheaterRecord(updated != null ? updated : target, true);
            FinishTheaterLoad();
            if (_panel != null) _panel.ShowToast(MultiTexts.ImportDoneToast);
            if (_settings != null) _settings.SetStatus(MultiTexts.ImportDoneToast, false);
            Debug.Log("CI_MULTI import applied count=" + audit.Messages.Count + " modelsSame=False theater=["
                + _currentTheaterId + "]");
        }

        private string AvatarKeyForRole(int role)
        {
            if (role == 0) return AvatarStore.KeyForCharacter(_aId);
            if (role == 1) return AvatarStore.KeyForCharacter(_bId);
            return AvatarStore.UserKey;
        }

        private string AvatarGlyphForRole(int role)
        {
            if (role == 0) return FirstChar(_aName);
            if (role == 1) return FirstChar(_bName);
            return ChatTexts.UserAvatarGlyph;
        }

        private static string FirstChar(string value)
        {
            var trimmed = (value ?? string.Empty).Trim();
            return trimmed.Length > 0 ? trimmed.Substring(0, 1) : "?";
        }

        public void PickAvatar(int role)
        {
            if (_avatarPending) return;
            _avatarPending = true;
            var key = AvatarKeyForRole(role);
            AvatarPicker.Pick(key,
                (pickedKey, path) =>
                {
                    _avatarPending = false;
                    var result = AvatarStore.SaveFromFile(pickedKey, path);
                    try { if (!string.IsNullOrEmpty(path) && File.Exists(path)) File.Delete(path); }
                    catch (Exception) { }
                    if (result != AvatarSaveResult.Ok)
                    {
                        if (_panel != null) _panel.ShowToast(ChatTexts.AvatarDecodeFailed);
                        return;
                    }

                    if (_panel != null)
                    {
                        _panel.RefreshFonts();
                        _panel.ShowToast(ChatTexts.AvatarCustomStatus);
                    }

                    if (_settings != null) _settings.RefreshAll();
                    Debug.Log("CI_MULTI avatar saved role=" + role);
                },
                pickedKey => { _avatarPending = false; },
                (pickedKey, code) =>
                {
                    _avatarPending = false;
                    if (_panel != null) _panel.ShowToast(ChatTexts.AvatarPickFailed);
                });
        }

        public void ClearAvatar(int role)
        {
            var key = AvatarKeyForRole(role);
            if (!AvatarStore.HasCustom(key)) return;
            AvatarStore.ClearImage(key);
            if (_panel != null)
            {
                _panel.RefreshFonts();
                _panel.ShowToast(ChatTexts.AvatarClearedToast);
            }

            if (_settings != null) _settings.RefreshAll();
            Debug.Log("CI_MULTI avatar cleared role=" + role);
        }

        // ------------------------------------------------------------------ 返回 / 退出 / 每帧

        public bool HandleBack()
        {
            if (IsLoadBusy)
            {
                Debug.Log("CI_MULTI_LOADING back ignored");
                return true;
            }

            if (_settings != null && _settings.IsOpen && _settings.IsRenameDialogOpen)
            {
                _settings.HandleBack();
                return true;
            }

            if (_panel != null && _panel.HandleBack())
            {
                return true;
            }

            if (_settings != null && _settings.IsOpen)
            {
                if (_settings.HandleBack()) return true;
                _settings.Close();
                return true;
            }

            ExitTheater("back");
            return true;
        }

        private void RequestQualityReload()
        {
            if (_exiting) return;
            if (_theaterLoading && !_qualityReloading) return;
            _qualityReloadPending = true;
            if (!_qualityReloading && isActiveAndEnabled) StartCoroutine(QualityReloadRoutine());
        }

        private IEnumerator QualityReloadRoutine()
        {
            _qualityReloading = true;
            while (_qualityReloadPending && !_exiting)
            {
                _qualityReloadPending = false;
                var quality = _multiSettings.multiQuality;
                var target = _theaterRecord.Clone();
                var targetSessionId = target.id ?? string.Empty;
                var targetA = target.modelAId ?? string.Empty;
                var targetB = target.modelBId ?? string.Empty;
                var targetTitle = target.title ?? string.Empty;
                var gen = ++_theaterLoadGeneration;
                _loadingTargetId = targetSessionId;
                _theaterLoading = true;
                _open = false;
                _loadingB = false;
                DetachActiveTurn("quality");
                ResetTheaterVisuals("quality");
                if (_settings != null && _settings.IsOpen)
                {
                    _settings.SetStatus("正在按新画质重新加载模型（" + MultiBudget.Budget + "）…", false);
                }

                if (_panel != null)
                {
                    _panel.SetTitle(MultiTexts.TheaterTitle + " · " + MultiTexts.TheaterLoading);
                    _panel.SetSendEnabled(false);
                    _panel.ShowLoading(MultiTexts.TheaterLoading);
                }

                if (_settings != null) _settings.SetBusy(true);
                Debug.Log("CI_MULTI_QUALITY_RELOAD start quality=" + quality + " budget=" + MultiBudget.Budget
                    + " a=[" + targetA + "] b=[" + targetB + "] theater=[" + targetSessionId + "]");

                yield return null;
                if (!MultiTheaterLoadGuard.IsCurrent(targetSessionId, _currentTheaterId, gen, _theaterLoadGeneration)
                    || !string.Equals(_loadingTargetId, targetSessionId, StringComparison.Ordinal))
                {
                    _qualityReloading = false;
                    _qualityReloadPending = false;
                    _loadingB = false;
                    Debug.Log("CI_MULTI_QUALITY_RELOAD stale target=[" + targetSessionId + "] gen=" + gen + "/"
                        + _theaterLoadGeneration);
                    yield break;
                }

                var willReloadB = _bHost != null && !string.IsNullOrEmpty(_bId) && _bHost.IsLoaded;
                if (willReloadB)
                {
                    _loadingB = true;
                    _open = false;
                    if (_panel != null)
                    {
                        _panel.SetTitle(MultiTexts.TheaterTitle + " · " + MultiTexts.LoadingSecond);
                        _panel.SetSendEnabled(false);
                    }
                }

                var aOk = true;
                if (_aHost != null && !string.IsNullOrEmpty(_aId))
                {
                    var prevBase = _aBaseScale;
                    var hadBase = _aBaseSaved;
                    _aBaseSaved = false;
                    _aBaseScale = Vector3.one;
                    aOk = _aHost.SwitchTo(_aId);
                    if (!aOk)
                    {
                        _aBaseScale = prevBase;
                        _aBaseSaved = hadBase;
                    }

                    Debug.Log("CI_MULTI_QUALITY_RELOAD role=A id=" + _aId + " ok=" + aOk
                        + " budget=" + MultiBudget.Budget);
                    _lastLayoutLog = string.Empty;
                    ApplyATheaterLayoutNow();
                    yield return null;
                    if (!MultiTheaterLoadGuard.IsCurrent(targetSessionId, _currentTheaterId, gen,
                            _theaterLoadGeneration))
                    {
                        _qualityReloading = false;
                        _qualityReloadPending = false;
                        _loadingB = false;
                        Debug.Log("CI_MULTI_QUALITY_RELOAD stale-after-a target=[" + targetSessionId + "] gen=" + gen
                            + "/" + _theaterLoadGeneration);
                        yield break;
                    }
                }

                if (!aOk)
                {
                    FailQualityReload("角色 A 模型重载失败：" + (_aHost != null && !string.IsNullOrEmpty(_aHost.LastError)
                        ? _aHost.LastError : MultiTexts.UnknownError));
                    yield break;
                }

                var bOk = true;
                string bError = string.Empty;
                if (willReloadB)
                {
                    bOk = _bHost.Reload(_bId, out bError);
                    _loadingB = false;
                    Debug.Log("CI_MULTI_QUALITY_RELOAD role=B id=" + _bId + " ok=" + bOk
                        + " budget=" + MultiBudget.Budget + " error=[" + bError + "]");
                    if (!bOk)
                    {
                        _qualityReloading = false;
                        _qualityReloadPending = false;
                        OnSecondModelLoadFailed(_bId, string.IsNullOrEmpty(bError) ? MultiTexts.UnknownError : bError);
                        yield break;
                    }

                    _bBaseScale = _bHost.ModelRoot != null ? _bHost.ModelRoot.localScale : Vector3.one;
                    if (_bHost.HasPhysicsController) _bHost.SetPhysics(_multiSettings.physicsEnabled);
                }

                if (!MultiTheaterLoadGuard.IsCurrent(targetSessionId, _currentTheaterId, gen,
                        _theaterLoadGeneration))
                {
                    _qualityReloading = false;
                    _qualityReloadPending = false;
                    _loadingB = false;
                    Debug.Log("CI_MULTI_QUALITY_RELOAD stale-before-commit target=[" + targetSessionId + "] gen="
                        + gen + "/" + _theaterLoadGeneration);
                    yield break;
                }

                _aId = targetA;
                _bId = targetB;
                _theaterRecord = target.Clone();
                _layout = NormalizeTheaterLayout(target.layout, _bId);
                SyncBWatermarkPreference();
                _multiSettings.lastBModelId = _bId;
                _turnGuard.SetPair(_aId, _bId, _currentTheaterId);
                if (_panel != null)
                {
                    _panel.SetContext(_aId, _bId, _aName, _bName);
                    _panel.SetTheaterTitle(targetTitle);
                    _panel.SetSendEnabled(true);
                    _panel.SetHistory(ChatConfigStore.LoadMultiTheaterHistory(_currentTheaterId), true);
                }

                _open = true;
                _layoutPending = true;
                _lastLayoutLog = string.Empty;
                ApplyLayout();
                ApplyContextGaze("front", "quality");
                FinishTheaterLoad();
                Debug.Log("CI_MULTI_QUALITY_RELOAD_DONE quality=" + _multiSettings.multiQuality
                    + " budget=" + MultiBudget.Budget + " aOk=" + aOk + " bOk=" + bOk
                    + " bBudget=" + (_bHost != null ? _bHost.TextureBudget : 0));
                if (_settings != null && _settings.IsOpen)
                {
                    _settings.SetStatus("画质已切换（" + MultiBudget.Budget + "），模型已重新加载", false);
                    _settings.RefreshAll();
                }
            }

            _qualityReloading = false;
        }

        private void FailQualityReload(string error)
        {
            _qualityReloading = false;
            _qualityReloadPending = false;
            _loadingB = false;
            _theaterLoading = false;
            _loadingTargetId = string.Empty;
            _open = false;
            if (_panel != null)
            {
                _panel.HideLoading();
                _panel.SetTitle(MultiTexts.TheaterTitle + " · 加载失败");
                _panel.SetSendEnabled(false);
                _panel.ShowConfirmCard("画质重载失败",
                    (string.IsNullOrEmpty(error) ? MultiTexts.UnknownError : error)
                    + "\n当前剧场记录未丢失；请重试或返回主界面。",
                    "返回主界面", () => ExitTheater("quality-failed"), backConfirms: true);
            }

            if (_settings != null)
            {
                _settings.SetBusy(false);
                if (_settings.IsOpen) _settings.SetStatus(error, true);
            }

            if (_view != null) _view.ConfigureSingleStageFallback();
            _turnGuard.Detach();
            Debug.LogError("CI_MULTI_QUALITY_RELOAD_FAIL error=[" + error + "]");
        }

        private void OnSecondModelLoadFailed(string id, string error)
        {
            _open = false;
            _theaterLoading = false;
            _qualityReloading = false;
            _qualityReloadPending = false;
            _loadingB = false;
            _loadingTargetId = string.Empty;
            if (_panel != null)
            {
                _panel.HideLoading();
                _panel.SetTitle(MultiTexts.TheaterTitle + " · 加载失败");
                _panel.SetSendEnabled(false);
            }

            if (_settings != null) _settings.SetBusy(false);
            if (_view != null) _view.ConfigureSingleStageFallback();
            Debug.LogError("CI_MULTI_B_FAIL id=[" + id + "] error=[" + error + "]");
            if (_settings != null && _settings.IsOpen) _settings.Close();
            _turnGuard.Detach();
            if (_panel != null)
            {
                _panel.ShowConfirmCard(MultiTexts.LoadBFailed,
                    "第二模型「" + id + "」加载失败：" + error + "\n请检查模型是否完整，或返回主界面重新选择。",
                    "返回主界面", () => ExitTheater("load-failed"), backConfirms: true);
            }
        }

        public void ExitTheater(string reason)
        {
            if (_exiting) return;
            _exiting = true;
            _theaterLoadGeneration++;
            _theaterLoading = false;
            _loadingTargetId = string.Empty;
            _backgroundPickPending = false;
            _importPending = false;
            _exportPending = false;
            _qualityReloadPending = false;
            _qualityReloading = false;
            _stageInputBlockUntilFrame = 0;
            _sceneLibrarySettingsWasOpen = false;
            StopAllCoroutines();
            _open = false;
            DetachActiveTurn("exit");
            if (_panel != null) _panel.HideLoading();
            if (_settings != null)
            {
                _settings.CancelPendingFetch();
                _settings.SetBusy(false);
                _settings.Close();
            }

            if (_aChatFlashActive && _aExpr != null) _aExpr.CancelFlash();
            _aChatFlashActive = false;
            if (_aChatPresetActive && _aPresets != null) _aPresets.EndImmediate("multiExit");
            _aChatPresetActive = false;
            if (_aMotion != null && _aMotion.IsAutoIdleAction) _aMotion.PlayIdle();
            if (_aMouth != null) _aMouth.Stop();
            ClearMultiSpeech("exit");
            ClearTheaterGaze();
            SetUserGazeSuppressed(false);
            if (_bHost != null) _bHost.Release("exit-theater");
            if (_panel != null) _panel.Hide();
            MultiTheaterSession.Leave();
            MultiBudget.Deactivate();
            PetModeGuard.Exit(PetModeGuardKind.Multi);
            Debug.Log("CI_MULTI_EXIT reason=" + reason + " theater=[" + _currentTheaterId
                + "] desktopActive=[" + _desktopActiveModelId + "]");
            if (_view != null) _view.ClearTheaterSceneBackground(true);
            StoryFlow.ExitStory();
        }

        public void PumpForTest()
        {
            Tick();
        }

        private void Update()
        {
            if (!_initialized) return;
            HandleStageInput();
            Tick();
        }

        private void Tick()
        {
            if (_turnTask != null && _turnTask.IsCompleted)
            {
                ProcessTurnCompletion();
            }

            if (_turnActive && _service.Busy)
            {
                var role = _service.TypingRole;
                if (role != _lastTypingRole)
                {
                    _lastTypingRole = role;
                    var name = role == "A" ? _aName : (role == "B" ? _bName : (role == "director" ? "导演" : string.Empty));
                    if (_panel != null) _panel.SetTyping(role, name);
                }
            }

            if (_panel != null)
            {
                var canSend = _open && !_exiting && !IsLoadBusy && !_service.Busy
                    && _bHost != null && _bHost.IsLoaded && !_loadingB;
                if (canSend != _lastSendEnabled)
                {
                    _lastSendEnabled = canSend;
                    _panel.SetSendEnabled(canSend);
                }
            }

            if (Screen.width != _lastScreenW || Screen.height != _lastScreenH)
            {
                _layoutPending = true;
            }

            if (_layoutPending)
            {
                ApplyLayout();
            }

            TickSpeechQueue();
            if (_gazeReadbackAt > 0f && Time.unscaledTime >= _gazeReadbackAt)
            {
                _gazeReadbackAt = 0f;
                LogGazeReadback();
            }

            if (_gazeReturnAt > 0f && Time.unscaledTime >= _gazeReturnAt && _gazeCue != "front")
            {
                ApplyContextGaze("front", "speak-end");
            }
        }

        private void OnDestroy()
        {
            _theaterLoadGeneration++;
            _theaterLoading = false;
            _qualityReloading = false;
            _qualityReloadPending = false;
            _loadingB = false;
            _loadingTargetId = string.Empty;
            ClearMultiSpeech("scene-destroy");
            ClearTheaterGaze();
            SetUserGazeSuppressed(false);
            if (_view != null) _view.ClearTheaterSceneBackground(true);
            if (_aChatFlashActive && _aExpr != null) _aExpr.CancelFlash();
            _aChatFlashActive = false;
            if (_aChatPresetActive && _aPresets != null) _aPresets.EndImmediate("multiDestroy");
            _aChatPresetActive = false;
            if (_service != null && _turnActive) DetachActiveTurn("scene-destroy");
            _turnGuard.Detach();
            if (_bHost != null)
            {
                _bHost.ClearGaze();
                _bHost.Release("scene-destroy");
            }

            MultiTheaterSession.Leave();
            MultiBudget.Deactivate();
            PetModeGuard.Exit(PetModeGuardKind.Multi);
        }
    }
}
