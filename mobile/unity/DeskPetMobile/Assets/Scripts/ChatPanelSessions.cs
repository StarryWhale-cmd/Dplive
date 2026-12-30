using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace DeskPet
{
    public sealed partial class ChatPanel
    {
        private RectTransform _sessionsListRoot;
        private RectTransform _sessionsContent;
        private ScrollRect _sessionsScroll;
        private Button _newChatButton;
        private Button _exportChatButton;
        private Button _importChatButton;
        private readonly List<string> _sessionRowIds = new List<string>();
        private readonly List<Text> _sessionTitleTexts = new List<Text>();
        private readonly List<Button> _sessionSwitchButtons = new List<Button>();
        private readonly List<Button> _sessionDeleteButtons = new List<Button>();
        private readonly List<Button> _sessionRenameButtons = new List<Button>();
        private readonly Dictionary<string, string> _sessionDrafts =
            new Dictionary<string, string>(StringComparer.Ordinal);
        private string _currentSessionId = string.Empty;
        private bool _importPickPending;
        private bool _exportPickPending;

        private RectTransform _renameRoot;
        private RectTransform _renameCard;
        private InputField _renameInput;
        private Text _renameHint;
        private Text _renameError;
        private Button _renameConfirm;
        private Button _renameCancel;
        private string _renameSessionId = string.Empty;
        private string _renamePrefillText = string.Empty;
        private bool _renameSaving;
        private bool _renameSelectAllPending;

        private RectTransform _confirmRoot;
        private RectTransform _confirmCard;
        private Text _confirmTitleText;
        private Text _confirmMessageText;
        private Button _confirmOkButton;
        private Button _confirmCancelButton;
        private Text _confirmOkLabel;
        private Text _confirmCancelLabel;
        private Action _confirmAction;

        public Button NewChatButtonForTest { get { return _newChatButton; } }
        public Button ExportChatButtonForTest { get { return _exportChatButton; } }
        public Button ImportChatButtonForTest { get { return _importChatButton; } }
        public RectTransform SessionsListRootForTest { get { return _sessionsListRoot; } }
        public ScrollRect SessionsScrollForTest { get { return _sessionsScroll; } }
        public int SessionRowCountForTest { get { return _sessionRowIds.Count; } }
        public string CurrentSessionIdForTest { get { return _currentSessionId; } }
        public bool IsConfirmOpen
        {
            get { return _confirmRoot != null && _confirmRoot.gameObject.activeSelf; }
        }

        public string ConfirmTitleForTest
        {
            get { return _confirmTitleText != null ? _confirmTitleText.text : string.Empty; }
        }

        public string ConfirmMessageForTest
        {
            get { return _confirmMessageText != null ? _confirmMessageText.text : string.Empty; }
        }

        public Button ConfirmOkButtonForTest { get { return _confirmOkButton; } }
        public Button ConfirmCancelButtonForTest { get { return _confirmCancelButton; } }

        public string SessionRowIdForTest(int index)
        {
            return index >= 0 && index < _sessionRowIds.Count ? _sessionRowIds[index] : string.Empty;
        }

        public string SessionRowTitleForTest(int index)
        {
            return index >= 0 && index < _sessionTitleTexts.Count && _sessionTitleTexts[index] != null
                ? _sessionTitleTexts[index].text : string.Empty;
        }

        public bool SessionRowIsCurrentForTest(int index)
        {
            return index >= 0 && index < _sessionRowIds.Count
                && string.Equals(_sessionRowIds[index], _currentSessionId, StringComparison.Ordinal);
        }

        public Button SessionRowSwitchButtonForTest(int index)
        {
            return index >= 0 && index < _sessionSwitchButtons.Count ? _sessionSwitchButtons[index] : null;
        }

        public Button SessionRowDeleteButtonForTest(int index)
        {
            return index >= 0 && index < _sessionDeleteButtons.Count ? _sessionDeleteButtons[index] : null;
        }

        public Button SessionRowRenameButtonForTest(int index)
        {
            return index >= 0 && index < _sessionRenameButtons.Count ? _sessionRenameButtons[index] : null;
        }

        public bool IsRenameDialogOpen
        {
            get { return _renameRoot != null && _renameRoot.gameObject.activeSelf; }
        }

        public InputField RenameInputForTest { get { return _renameInput; } }
        public Button RenameConfirmButtonForTest { get { return _renameConfirm; } }
        public Button RenameCancelButtonForTest { get { return _renameCancel; } }
        public string RenameHintForTest { get { return _renameHint != null ? _renameHint.text : string.Empty; } }
        public string RenameErrorForTest { get { return _renameError != null ? _renameError.text : string.Empty; } }
        public RectTransform RenameCardForTest { get { return _renameCard; } }
        public bool RenameSelectAllPendingForTest { get { return _renameSelectAllPending; } }

        public int SessionRowIndexForTest(string sessionId)
        {
            for (var i = 0; i < _sessionRowIds.Count; i++)
            {
                if (string.Equals(_sessionRowIds[i], sessionId, StringComparison.Ordinal))
                {
                    return i;
                }
            }

            return -1;
        }

        public void ConfirmForTest()
        {
            ConfirmCardOk();
        }

        public void CancelConfirmForTest()
        {
            ConfirmCardCancel();
        }

        // ------------------------------------------------------------------ 设置区「聊天记录」

        private void AddChatHistorySection()
        {
            AddSettingsSection(ChatTexts.HistorySection);

            var actions = CreateRect(_settingsContent, "HistoryActions");
            var actionsLe = actions.gameObject.AddComponent<LayoutElement>();
            actionsLe.preferredHeight = 116f;
            actionsLe.minHeight = 116f;
            _newChatButton = CreateHistoryActionButton(actions, "NewChatButton", ChatTexts.NewChat,
                0f, 0.333f, true);
            _newChatButton.onClick.AddListener(NewChatFromUi);
            _exportChatButton = CreateHistoryActionButton(actions, "ExportChatButton", ChatTexts.ExportRecord,
                0.333f, 0.666f, false);
            _exportChatButton.onClick.AddListener(ExportCurrentChatFromUi);
            _importChatButton = CreateHistoryActionButton(actions, "ImportChatButton", ChatTexts.ImportRecord,
                0.666f, 1f, false);
            _importChatButton.onClick.AddListener(ImportChatFromUi);

            _sessionsListRoot = CreateRect(_settingsContent, "SessionsList");
            var listLe = _sessionsListRoot.gameObject.AddComponent<LayoutElement>();
            listLe.preferredHeight = 420f;
            listLe.minHeight = 420f;
            var bg = _sessionsListRoot.gameObject.AddComponent<Image>();
            bg.sprite = UiSprites.RoundedRect(22, 2);
            bg.type = Image.Type.Sliced;
            bg.color = new Color(1f, 1f, 1f, 0.05f);
            bg.raycastTarget = true;

            var scrollGo = CreateRect(_sessionsListRoot, "Scroll");
            Stretch(scrollGo, 4f, -4f, 4f, -4f);
            _sessionsScroll = scrollGo.gameObject.AddComponent<ScrollRect>();
            _sessionsScroll.horizontal = false;
            _sessionsScroll.vertical = true;
            _sessionsScroll.movementType = ScrollRect.MovementType.Clamped;
            _sessionsScroll.scrollSensitivity = 30f;

            var viewport = CreateRect(scrollGo, "Viewport");
            Stretch(viewport, 0f, 0f, 0f, 0f);
            viewport.gameObject.AddComponent<RectMask2D>();
            var viewportHit = viewport.gameObject.AddComponent<Image>();
            viewportHit.color = new Color(0f, 0f, 0f, 0f);
            viewportHit.raycastTarget = true;

            _sessionsContent = CreateRect(viewport, "Content");
            _sessionsContent.anchorMin = new Vector2(0f, 1f);
            _sessionsContent.anchorMax = new Vector2(1f, 1f);
            _sessionsContent.pivot = new Vector2(0.5f, 1f);
            _sessionsContent.anchoredPosition = Vector2.zero;
            _sessionsContent.sizeDelta = Vector2.zero;
            var layout = _sessionsContent.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 8f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            layout.padding = new RectOffset(8, 8, 8, 8);
            var fitter = _sessionsContent.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            _sessionsScroll.viewport = viewport;
            _sessionsScroll.content = _sessionsContent;

            _clearHistoryButton = AddSettingsButtonRow(ChatTexts.ClearHistory, ClearHistoryFromUi, false);
        }

        private Button CreateHistoryActionButton(Transform parent, string name, string label,
            float anchorMinX, float anchorMaxX, bool primary)
        {
            var button = CreateUiButton(parent, name, label, 28,
                primary ? new Color(0.20f, 0.45f, 0.78f, 0.95f) : new Color(1f, 1f, 1f, 0.10f));
            var rect = button.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(anchorMinX, 0f);
            rect.anchorMax = new Vector2(anchorMaxX, 1f);
            rect.offsetMin = new Vector2(6f, 8f);
            rect.offsetMax = new Vector2(-6f, -8f);
            var text = button.GetComponentInChildren<Text>(true);
            if (text != null)
            {
                text.resizeTextForBestFit = true;
                text.resizeTextMinSize = 20;
                text.resizeTextMaxSize = 28;
            }

            return button;
        }

        private void RefreshSessionsList()
        {
            if (_sessionsContent == null)
            {
                return;
            }

            for (var i = _sessionsContent.childCount - 1; i >= 0; i--)
            {
                DestroyObject(_sessionsContent.GetChild(i).gameObject);
            }

            _sessionRowIds.Clear();
            _sessionTitleTexts.Clear();
            _sessionSwitchButtons.Clear();
            _sessionDeleteButtons.Clear();
            _sessionRenameButtons.Clear();
            if (string.IsNullOrEmpty(_modelId))
            {
                return;
            }

            var currentId = ChatConfigStore.CurrentSessionId(_modelId);
            _currentSessionId = currentId;
            var loadedSessions = ChatConfigStore.ListSessions(_modelId);
            var sessions = new List<ChatSessionInfo>();
            for (var i = 0; i < loadedSessions.Count; i++)
            {
                if (string.Equals(loadedSessions[i].id, currentId, StringComparison.Ordinal))
                {
                    sessions.Add(loadedSessions[i]);
                }
            }

            for (var i = 0; i < loadedSessions.Count; i++)
            {
                if (!string.Equals(loadedSessions[i].id, currentId, StringComparison.Ordinal))
                {
                    sessions.Add(loadedSessions[i]);
                }
            }

            for (var i = 0; i < sessions.Count; i++)
            {
                var session = sessions[i];
                var isCurrent = string.Equals(session.id, currentId, StringComparison.Ordinal);
                var row = CreateRect(_sessionsContent, "SessionRow_" + session.id);
                var le = row.gameObject.AddComponent<LayoutElement>();
                le.preferredHeight = 100f;
                le.minHeight = 100f;
                var rowBg = row.gameObject.AddComponent<Image>();
                rowBg.sprite = UiSprites.RoundedRect(18, 2);
                rowBg.type = Image.Type.Sliced;
                rowBg.color = isCurrent
                    ? new Color(0.20f, 0.45f, 0.78f, 0.34f)
                    : new Color(1f, 1f, 1f, 0.06f);
                rowBg.raycastTarget = false;

                var title = CreateUiText(row, "SessionTitle", session.title, 28,
                    isCurrent ? TextMain : new Color(0.86f, 0.91f, 0.98f, 1f), TextAnchor.MiddleLeft);
                var titleRect = title.rectTransform;
                titleRect.anchorMin = new Vector2(0f, 0f);
                titleRect.anchorMax = new Vector2(1f, 1f);
                titleRect.offsetMin = new Vector2(16f, 8f);
                titleRect.offsetMax = new Vector2(-368f, -8f);
                title.horizontalOverflow = HorizontalWrapMode.Wrap;
                title.verticalOverflow = VerticalWrapMode.Truncate;
                title.resizeTextForBestFit = true;
                title.resizeTextMinSize = 18;
                title.resizeTextMaxSize = 28;

                var renameButton = CreateUiButton(row, "RenameButton", ChatTexts.RenameSession, 22,
                    new Color(1f, 1f, 1f, 0.12f));
                var renameRect = renameButton.GetComponent<RectTransform>();
                renameRect.anchorMin = new Vector2(1f, 0.5f);
                renameRect.anchorMax = new Vector2(1f, 0.5f);
                renameRect.pivot = new Vector2(1f, 0.5f);
                renameRect.sizeDelta = new Vector2(112f, 76f);
                renameRect.anchoredPosition = new Vector2(-248f, 0f);
                var renameId = session.id;
                renameButton.onClick.AddListener(() => RequestRenameSession(renameId));

                var switchButton = CreateUiButton(row, "SwitchButton",
                    isCurrent ? ChatTexts.CurrentSessionTag : ChatTexts.SwitchSession, 24,
                    isCurrent ? new Color(1f, 1f, 1f, 0.10f) : new Color(0.20f, 0.45f, 0.78f, 0.86f));
                var switchRect = switchButton.GetComponent<RectTransform>();
                switchRect.anchorMin = new Vector2(1f, 0.5f);
                switchRect.anchorMax = new Vector2(1f, 0.5f);
                switchRect.pivot = new Vector2(1f, 0.5f);
                switchRect.sizeDelta = new Vector2(112f, 76f);
                switchRect.anchoredPosition = new Vector2(-126f, 0f);
                switchButton.interactable = !isCurrent;
                var switchId = session.id;
                switchButton.onClick.AddListener(() => SwitchSessionFromUi(switchId));

                var deleteButton = CreateUiButton(row, "DeleteButton", ChatTexts.DeleteSession, 24,
                    new Color(0.55f, 0.20f, 0.20f, 0.82f));
                var deleteRect = deleteButton.GetComponent<RectTransform>();
                deleteRect.anchorMin = new Vector2(1f, 0.5f);
                deleteRect.anchorMax = new Vector2(1f, 0.5f);
                deleteRect.pivot = new Vector2(1f, 0.5f);
                deleteRect.sizeDelta = new Vector2(104f, 76f);
                deleteRect.anchoredPosition = new Vector2(-12f, 0f);
                var deleteId = session.id;
                deleteButton.onClick.AddListener(() => RequestDeleteSessionFromUi(deleteId));

                _sessionRowIds.Add(session.id);
                _sessionTitleTexts.Add(title);
                _sessionRenameButtons.Add(renameButton);
                _sessionSwitchButtons.Add(switchButton);
                _sessionDeleteButtons.Add(deleteButton);
            }

            UpdateSessionRenameButtons();
            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(_sessionsContent);
            Canvas.ForceUpdateCanvases();
            if (_sessionsScroll != null)
            {
                var viewport = _sessionsScroll.viewport;
                var fits = viewport == null
                    || _sessionsContent.rect.height <= viewport.rect.height + 1f;
                _sessionsScroll.enabled = !fits;
                if (!fits)
                {
                    _sessionsScroll.verticalNormalizedPosition = 1f;
                }
            }

            if (_settingsScrollRail != null)
            {
                _settingsScrollRail.RefreshHandle();
            }
        }

        private void SaveSessionDraft(string sessionId)
        {
            if (string.IsNullOrEmpty(sessionId))
            {
                return;
            }

            var draft = _inputField != null ? (_inputField.text ?? string.Empty) : (_inputDraft ?? string.Empty);
            _sessionDrafts[sessionId] = draft;
        }

        private void RestoreSessionDraft(string sessionId)
        {
            string draft = null;
            if (!string.IsNullOrEmpty(sessionId))
            {
                _sessionDrafts.TryGetValue(sessionId, out draft);
            }

            draft = draft ?? string.Empty;
            _inputDraft = draft;
            if (_inputField != null)
            {
                _inputField.SetTextWithoutNotify(draft);
            }
        }

        private void NewChatFromUi()
        {
            if (!_open)
            {
                return;
            }

            if (_pendingStart != null)
            {
                CancelActiveRequest(false);
            }

            var previous = ChatConfigStore.CurrentSessionId(_modelId);
            SaveSessionDraft(previous);
            ChatSessionInfo created;
            string error;
            var result = ChatConfigStore.CreateSession(_modelId, out created, out error);
            if (result != ChatSessionOpResult.Ok || created == null)
            {
                SetSettingsStatus(result == ChatSessionOpResult.LimitReached
                    ? string.Format(ChatTexts.SessionLimitFormat, ChatConfigStore.MaxSessionsPerModel)
                    : (!string.IsNullOrEmpty(error) ? error : "新建会话失败"), true);
                return;
            }

            _currentSessionId = created.id;
            _pageCount = 1;
            SyncHistoryFromStore();
            RestoreSessionDraft(_currentSessionId);
            RenderMessages(true);
            RefreshSessionsList();
            SetSettingsStatus(ChatTexts.SessionCreatedToast, false);
            Debug.Log("CI_CHAT session new id=" + created.id);
        }

        private void SwitchSessionFromUi(string sessionId)
        {
            if (!_open || string.IsNullOrEmpty(sessionId))
            {
                return;
            }

            var current = ChatConfigStore.CurrentSessionId(_modelId);
            if (string.Equals(current, sessionId, StringComparison.Ordinal))
            {
                return;
            }

            if (_pendingStart != null)
            {
                CancelActiveRequest(false);
            }

            SaveSessionDraft(current);
            var result = ChatConfigStore.SwitchSession(_modelId, sessionId);
            if (result != ChatSessionOpResult.Ok)
            {
                SetSettingsStatus("切换会话失败", true);
                return;
            }

            _currentSessionId = ChatConfigStore.CurrentSessionId(_modelId);
            _pageCount = 1;
            SyncHistoryFromStore();
            RestoreSessionDraft(_currentSessionId);
            RenderMessages(true);
            RefreshSessionsList();
            SetSettingsStatus(ChatTexts.SessionSwitchedToast, false);
            Debug.Log("CI_CHAT session switch id=" + _currentSessionId);
        }

        private void RequestDeleteSessionFromUi(string sessionId)
        {
            if (!_open || string.IsNullOrEmpty(sessionId))
            {
                return;
            }

            ChatSessionInfo target = null;
            var sessions = ChatConfigStore.ListSessions(_modelId);
            for (var i = 0; i < sessions.Count; i++)
            {
                if (string.Equals(sessions[i].id, sessionId, StringComparison.Ordinal))
                {
                    target = sessions[i];
                    break;
                }
            }

            if (target == null)
            {
                return;
            }

            ShowConfirmCard(ChatTexts.DeleteSessionConfirmTitle,
                string.Format(ChatTexts.DeleteSessionConfirmMessageFormat, target.title),
                ChatTexts.DeleteConfirmOk, () => ConfirmDeleteSession(sessionId));
        }

        private void ConfirmDeleteSession(string sessionId)
        {
            if (!_open)
            {
                return;
            }

            if (_pendingStart != null)
            {
                CancelActiveRequest(false);
            }

            var current = ChatConfigStore.CurrentSessionId(_modelId);
            var deletingCurrent = string.Equals(current, sessionId, StringComparison.Ordinal);
            var result = ChatConfigStore.DeleteSession(_modelId, sessionId);
            if (result != ChatSessionOpResult.Ok)
            {
                ShowErrorCard(ChatTexts.DeleteSessionConfirmTitle, "删除会话失败，现有记录未修改。");
                return;
            }

            _sessionDrafts.Remove(sessionId);
            if (deletingCurrent)
            {
                _currentSessionId = ChatConfigStore.CurrentSessionId(_modelId);
                _pageCount = 1;
                SyncHistoryFromStore();
                RestoreSessionDraft(_currentSessionId);
                RenderMessages(true);
            }

            RefreshSessionsList();
            SetSettingsStatus(ChatTexts.SessionDeletedToast, false);
            Debug.Log("CI_CHAT session delete id=" + sessionId + " current=" + _currentSessionId);
        }

        private void ClearHistoryFromUi()
        {
            if (!_open)
            {
                return;
            }

            ShowConfirmCard(ChatTexts.ClearConfirmTitle, ChatTexts.ClearConfirmMessage,
                ChatTexts.ClearConfirmOk, ClearCurrentSessionConfirmed);
        }

        private void ClearCurrentSessionConfirmed()
        {
            if (!_open)
            {
                return;
            }

            if (_pendingStart != null)
            {
                CancelActiveRequest(false);
            }

            if (!ChatConfigStore.ClearCurrentSession(_modelId))
            {
                ShowErrorCard(ChatTexts.ClearConfirmTitle, "清空聊天记录失败，现有记录未修改。");
                return;
            }

            _pageCount = 1;
            SyncHistoryFromStore();
            RenderMessages(true);
            RefreshSessionsList();
            SetSettingsStatus(ChatTexts.HistoryClearedToast, false);
            Debug.Log("CI_CHAT history cleared model=[" + _modelId + "]");
        }

        private void ExportCurrentChatFromUi()
        {
            if (!_open || _exportPickPending)
            {
                return;
            }

            _exportPickPending = true;
            UpdateSessionRenameButtons();
            var session = ChatConfigStore.CurrentSessionInfo(_modelId);
            var modelName = FallbackDisplayName();
            var json = ChatRecordTransfer.BuildExportJson(_modelId, modelName);
            var fileName = ChatRecordTransfer.BuildFileName(modelName, session.title, DateTime.Now);
            ChatRecordTransfer.ExportRecord(fileName, json,
                uri =>
                {
                    _exportPickPending = false;
                    UpdateSessionRenameButtons();
                    SetSettingsStatus(ChatTexts.ExportDoneToast, false);
                    Debug.Log("CI_CHAT export done session=" + session.id + " bytes=" + json.Length);
                },
                () =>
                {
                    _exportPickPending = false;
                    UpdateSessionRenameButtons();
                    SetSettingsStatus(ChatTexts.ExportCancelledToast, false);
                },
                error =>
                {
                    _exportPickPending = false;
                    UpdateSessionRenameButtons();
                    if (IsSettingsOpen)
                    {
                        ShowErrorCard(ChatTexts.ExportErrorTitle,
                            string.Format(ChatTexts.ExportFailedFormat, error ?? ChatTexts.UnknownError));
                    }

                    Debug.Log("CI_CHAT export error=[" + (error ?? string.Empty) + "]");
                });
        }

        private void ImportChatFromUi()
        {
            if (!_open || _importPickPending)
            {
                return;
            }

            _importPickPending = true;
            UpdateSessionRenameButtons();
            ChatRecordTransfer.PickImport(OnChatImportPicked, OnChatImportCancelled, OnChatImportError);
        }

        private void OnChatImportCancelled()
        {
            _importPickPending = false;
            UpdateSessionRenameButtons();
            SetSettingsStatus(ChatTexts.ImportCancelledToast, false);
        }

        private void OnChatImportError(string code)
        {
            _importPickPending = false;
            UpdateSessionRenameButtons();
            var detail = MapImportPickerError(code);
            ShowErrorCard(ChatTexts.ImportErrorTitle, detail + "\n当前记录未修改。");
        }

        private static string MapImportPickerError(string code)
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
                    return "选择文件失败：" + (!string.IsNullOrEmpty(code) ? code : ChatTexts.UnknownError);
            }
        }

        private void OnChatImportPicked(string path)
        {
            _importPickPending = false;
            UpdateSessionRenameButtons();
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                ShowErrorCard(ChatTexts.ImportErrorTitle,
                    ChatTexts.ImportUnreadable + "\n当前记录未修改。");
                return;
            }

            string json;
            try
            {
                var info = new FileInfo(path);
                if (info.Length <= 0)
                {
                    TryDeletePickedFile(path);
                    ShowErrorCard(ChatTexts.ImportErrorTitle, "文件为空\n当前记录未修改。");
                    return;
                }

                if (info.Length > ChatConfigStore.MaxImportBytes)
                {
                    TryDeletePickedFile(path);
                    ShowErrorCard(ChatTexts.ImportErrorTitle,
                        "文件过大（上限 4MB）\n当前记录未修改。");
                    return;
                }

                json = File.ReadAllText(path, Encoding.UTF8);
            }
            catch (Exception e)
            {
                TryDeletePickedFile(path);
                ShowErrorCard(ChatTexts.ImportErrorTitle,
                    "读取文件失败：" + e.Message + "\n当前记录未修改。");
                return;
            }

            TryDeletePickedFile(path);
            var audit = ChatRecordTransfer.AuditImport(json, _modelId);
            if (audit.Status == ChatRecordImportStatus.ModelMismatch)
            {
                ShowErrorCard(ChatTexts.ImportModelMismatchTitle, audit.Error);
                Debug.Log("CI_CHAT import result=modelMismatch");
                return;
            }

            if (audit.Status != ChatRecordImportStatus.Ok)
            {
                ShowErrorCard(ChatTexts.ImportErrorTitle,
                    (audit.Error ?? "JSON 校验失败") + "\n当前记录未修改。");
                Debug.Log("CI_CHAT import result=invalid");
                return;
            }

            var current = ChatConfigStore.CurrentSessionInfo(_modelId);
            var pendingAudit = audit;
            ShowConfirmCard(ChatTexts.ImportConfirmTitle,
                string.Format(ChatTexts.ImportConfirmMessageFormat, current.title),
                ChatTexts.ImportConfirmOk, () => ConfirmImportCurrent(pendingAudit));
        }

        private void ConfirmImportCurrent(ChatRecordImportAudit audit)
        {
            if (!_open || audit == null)
            {
                return;
            }

            if (_pendingStart != null)
            {
                CancelActiveRequest(false);
            }

            if (!ChatRecordTransfer.ApplyImport(_modelId, audit))
            {
                ShowErrorCard(ChatTexts.ImportErrorTitle,
                    "导入写入失败，当前记录未修改。");
                return;
            }

            _currentSessionId = ChatConfigStore.CurrentSessionId(_modelId);
            _pageCount = 1;
            SyncHistoryFromStore();
            RenderMessages(true);
            RefreshSessionsList();
            SetSettingsStatus(ChatTexts.ImportDoneToast, false);
            Debug.Log("CI_CHAT import result=imported count=" + _history.Count);
        }

        // ------------------------------------------------------------------ 重命名卡片

        private void BuildRenameUi()
        {
            _renameRoot = CreateRect(_uiRoot, "RenameOverlay");
            Stretch(_renameRoot, 0f, 0f, 0f, 0f);
            var dim = _renameRoot.gameObject.AddComponent<Image>();
            dim.color = new Color(0f, 0f, 0f, 0.56f);
            dim.raycastTarget = true;
            _renameRoot.gameObject.SetActive(false);

            _renameCard = CreateRect(_renameRoot, "RenameCard");
            _renameCard.anchorMin = new Vector2(0.5f, 0.5f);
            _renameCard.anchorMax = new Vector2(0.5f, 0.5f);
            _renameCard.pivot = new Vector2(0.5f, 0.5f);
            _renameCard.sizeDelta = new Vector2(760f, 340f);
            _renameCard.anchoredPosition = Vector2.zero;
            var cardImage = _renameCard.gameObject.AddComponent<Image>();
            cardImage.sprite = UiSprites.RoundedRect(40, 2);
            cardImage.type = Image.Type.Sliced;
            cardImage.color = new Color(0.045f, 0.060f, 0.085f, 0.99f);
            cardImage.raycastTarget = true;

            var title = CreateUiText(_renameCard, "Title", ChatTexts.RenameSessionTitle, 32, TextMain,
                TextAnchor.MiddleLeft);
            title.rectTransform.anchorMin = new Vector2(0f, 1f);
            title.rectTransform.anchorMax = new Vector2(1f, 1f);
            title.rectTransform.pivot = new Vector2(0.5f, 1f);
            title.rectTransform.offsetMin = new Vector2(28f, -72f);
            title.rectTransform.offsetMax = new Vector2(-28f, -16f);

            Image inputBg;
            Text inputText;
            Text inputPlaceholder;
            _renameInput = CreateUiInputField(_renameCard, "RenameInput",
                ChatTexts.RenameSessionPlaceholder, 28, false,
                ChatConfigStore.SessionTitleMaxLength, out inputBg, out inputText, out inputPlaceholder);
            _renameInput.shouldHideMobileInput = true;
            var inputRect = (RectTransform)_renameInput.transform;
            inputRect.anchorMin = new Vector2(0f, 1f);
            inputRect.anchorMax = new Vector2(1f, 1f);
            inputRect.pivot = new Vector2(0.5f, 1f);
            inputRect.offsetMin = new Vector2(28f, -158f);
            inputRect.offsetMax = new Vector2(-28f, -80f);
            if (_renameInput.textComponent != null)
            {
                _renameInput.textComponent.alignment = TextAnchor.MiddleLeft;
                Stretch(_renameInput.textComponent.rectTransform, 16f, 16f, 4f, 4f);
            }

            if (_renameInput.placeholder != null)
            {
                var placeholderText = _renameInput.placeholder as Text;
                if (placeholderText != null)
                {
                    placeholderText.alignment = TextAnchor.MiddleLeft;
                    Stretch(placeholderText.rectTransform, 16f, 16f, 4f, 4f);
                }
            }

            _renameInput.onValueChanged.AddListener(OnRenameInputChanged);

            _renameHint = CreateUiText(_renameCard, "Hint", string.Empty, 21, TextSub,
                TextAnchor.MiddleLeft);
            _renameHint.rectTransform.anchorMin = new Vector2(0f, 1f);
            _renameHint.rectTransform.anchorMax = new Vector2(1f, 1f);
            _renameHint.rectTransform.offsetMin = new Vector2(30f, -194f);
            _renameHint.rectTransform.offsetMax = new Vector2(-30f, -166f);

            _renameError = CreateUiText(_renameCard, "Error", string.Empty, 21,
                new Color(1f, 0.62f, 0.58f, 1f), TextAnchor.MiddleLeft);
            _renameError.rectTransform.anchorMin = new Vector2(0f, 0f);
            _renameError.rectTransform.anchorMax = new Vector2(1f, 0f);
            _renameError.rectTransform.offsetMin = new Vector2(30f, 78f);
            _renameError.rectTransform.offsetMax = new Vector2(-30f, 106f);

            _renameCancel = CreateUiButton(_renameCard, "Cancel", ChatTexts.RenameSessionCancel, 26,
                new Color(1f, 1f, 1f, 0.10f));
            var cancelRect = _renameCancel.GetComponent<RectTransform>();
            cancelRect.anchorMin = new Vector2(0f, 0f);
            cancelRect.anchorMax = new Vector2(0f, 0f);
            cancelRect.pivot = new Vector2(0f, 0f);
            cancelRect.sizeDelta = new Vector2(220f, 60f);
            cancelRect.anchoredPosition = new Vector2(28f, 18f);
            _renameCancel.onClick.AddListener(CancelRenameSession);

            _renameConfirm = CreateUiButton(_renameCard, "Confirm", ChatTexts.RenameSessionConfirm, 26,
                SendButtonColor);
            var confirmRect = _renameConfirm.GetComponent<RectTransform>();
            confirmRect.anchorMin = new Vector2(1f, 0f);
            confirmRect.anchorMax = new Vector2(1f, 0f);
            confirmRect.pivot = new Vector2(1f, 0f);
            confirmRect.sizeDelta = new Vector2(220f, 60f);
            confirmRect.anchoredPosition = new Vector2(-28f, 18f);
            _renameConfirm.onClick.AddListener(ConfirmRenameSession);
        }

        private bool IsSessionRenameBusy()
        {
            return _pendingStart != null || _fetchPending || _importPickPending || _exportPickPending
                || _renameSaving || IsConfirmOpen || IsErrorCardVisible;
        }

        private bool IsSessionRenameBlockedForRow()
        {
            return IsSessionRenameBusy() || IsRenameDialogOpen;
        }

        private void UpdateSessionRenameButtons()
        {
            var blocked = IsSessionRenameBlockedForRow();
            for (var i = 0; i < _sessionRenameButtons.Count; i++)
            {
                if (_sessionRenameButtons[i] != null)
                {
                    _sessionRenameButtons[i].interactable = !blocked;
                }
            }
        }

        private void RequestRenameSession(string sessionId)
        {
            if (_renameRoot == null || string.IsNullOrEmpty(sessionId)) return;
            if (!_open || !IsSettingsOpen || IsSessionRenameBusy() || IsRenameDialogOpen) return;
            var title = ChatConfigStore.DefaultSessionTitle;
            var sessions = ChatConfigStore.ListSessions(_modelId);
            for (var i = 0; i < sessions.Count; i++)
            {
                if (string.Equals(sessions[i].id, sessionId, StringComparison.Ordinal))
                {
                    title = sessions[i].title;
                    break;
                }
            }

            _renameSessionId = sessionId;
            _renameSaving = false;
            _renamePrefillText = title ?? string.Empty;
            _renameSelectAllPending = true;
            _renameInput.SetTextWithoutNotify(_renamePrefillText);
            _renameRoot.gameObject.SetActive(true);
            _renameRoot.SetAsLastSibling();
            ValidateRenameInput();
            UpdateRenameDialogLayout();
            UpdateSessionRenameButtons();
            _renameInput.ActivateInputField();
            _renameInput.Select();
            SelectAllRenameInput();
            if (isActiveAndEnabled && Application.isPlaying) StartCoroutine(FocusRenameNextFrame());
            Debug.Log("CI_CHAT session rename open id=[" + _renameSessionId + "]");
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
            var text = value ?? string.Empty;
            if (_renameSelectAllPending && string.Equals(text, _renamePrefillText, StringComparison.Ordinal))
            {
                ValidateRenameInput();
                return;
            }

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
            if (length == 0) error = ChatTexts.RenameSessionEmpty;
            else if (length > max) error = string.Format(ChatTexts.RenameSessionTooLongFormat, max);
            if (_renameHint != null)
            {
                _renameHint.text = string.Format(ChatTexts.RenameSessionHintFormat, max, length);
                if (length >= max) _renameHint.text += ChatTexts.RenameSessionAtLimit;
            }

            if (_renameError != null) _renameError.text = error;
            var valid = error.Length == 0 && !_renameSaving;
            if (_renameConfirm != null) _renameConfirm.interactable = valid;
            return valid;
        }

        private void ConfirmRenameSession()
        {
            if (!IsRenameDialogOpen || _renameSaving) return;
            if (IsConfirmOpen || IsErrorCardVisible) return;
            if (!ValidateRenameInput()) return;
            var id = _renameSessionId;
            if (string.IsNullOrEmpty(id)) return;
            var raw = _renameInput != null ? (_renameInput.text ?? string.Empty) : string.Empty;
            var title = raw.Replace('\r', ' ').Replace('\n', ' ').Trim();
            _renameSaving = true;
            if (_renameConfirm != null) _renameConfirm.interactable = false;
            string normalized;
            string error;
            var ok = ChatConfigStore.RenameSession(_modelId, id, title, out normalized, out error);
            _renameSaving = false;
            if (!ok)
            {
                var message = string.IsNullOrEmpty(error) ? ChatTexts.RenameSessionSaveFailed : error;
                if (_renameError != null) _renameError.text = message;
                if (_renameConfirm != null) _renameConfirm.interactable = true;
                SetSettingsStatus(message, true);
                UpdateSessionRenameButtons();
                Debug.Log("CI_CHAT session rename fail id=[" + id + "] error=[" + message + "]");
                return;
            }

            CloseRenameDialog();
            UpdateSessionRowTitle(id, normalized);
            SetSettingsStatus(ChatTexts.RenameSessionDoneToast, false);
            Debug.Log("CI_CHAT session rename done id=[" + id + "] title=[" + normalized + "]");
        }

        private void CancelRenameSession()
        {
            if (!IsRenameDialogOpen) return;
            var id = _renameSessionId;
            CloseRenameDialog();
            SetSettingsStatus(ChatTexts.RenameSessionCancelledToast, false);
            Debug.Log("CI_CHAT session rename cancel id=[" + id + "]");
        }

        private void CloseRenameDialog()
        {
            if (_renameRoot == null) return;
            if (_renameInput != null) _renameInput.DeactivateInputField();
            if (_renameRoot.gameObject.activeSelf)
            {
                _renameRoot.gameObject.SetActive(false);
            }

            _renameSessionId = string.Empty;
            _renamePrefillText = string.Empty;
            _renameSaving = false;
            _renameSelectAllPending = false;
            if (_renameError != null) _renameError.text = string.Empty;
            UpdateSessionRenameButtons();
        }

        private void UpdateSessionRowTitle(string sessionId, string title)
        {
            var index = SessionRowIndexForTest(sessionId);
            if (index >= 0 && index < _sessionTitleTexts.Count && _sessionTitleTexts[index] != null)
            {
                _sessionTitleTexts[index].text = title ?? string.Empty;
                return;
            }

            RefreshSessionsList();
        }

        private void UpdateRenameDialogLayout()
        {
            if (_renameCard == null || _renameRoot == null || !_renameRoot.gameObject.activeSelf) return;
            var rootW = _uiRoot != null && _uiRoot.rect.width > 1f ? _uiRoot.rect.width : 1080f;
            var rootH = _uiRoot != null && _uiRoot.rect.height > 1f ? _uiRoot.rect.height : 1920f;
            var safeTop = ComputeSafeTop(rootH);
            var safeBottom = ComputeSafeBottom(rootH);
            var safeLeft = ComputeSafeLeft(rootW);
            var safeRight = ComputeSafeRight(rootW);
            var keyboard = EffectiveKeyboardHeight(rootH);
            var width = Mathf.Min(760f, Mathf.Max(320f, rootW - safeLeft - safeRight - 80f));
            var height = Mathf.Min(340f, Mathf.Max(280f, rootH - safeTop - safeBottom - keyboard - 24f));
            _renameCard.sizeDelta = new Vector2(width, height);
            _renameCard.anchoredPosition = new Vector2((safeLeft - safeRight) * 0.5f, keyboard * 0.5f);
        }

        // ------------------------------------------------------------------ 确认弹层

        private void BuildConfirmUi()
        {
            _confirmRoot = CreateRect(_uiRoot, "ConfirmOverlay");
            Stretch(_confirmRoot, 0f, 0f, 0f, 0f);
            var dim = _confirmRoot.gameObject.AddComponent<Image>();
            dim.color = new Color(0f, 0f, 0f, 0.56f);
            dim.raycastTarget = true;

            _confirmCard = CreateRect(_confirmRoot, "ConfirmCard");
            _confirmCard.anchorMin = new Vector2(0.5f, 0.5f);
            _confirmCard.anchorMax = new Vector2(0.5f, 0.5f);
            _confirmCard.pivot = new Vector2(0.5f, 0.5f);
            _confirmCard.sizeDelta = new Vector2(860f, 420f);
            _confirmCard.anchoredPosition = Vector2.zero;
            var cardImage = _confirmCard.gameObject.AddComponent<Image>();
            cardImage.sprite = UiSprites.RoundedRect(44, 2);
            cardImage.type = Image.Type.Sliced;
            cardImage.color = new Color(0.055f, 0.075f, 0.115f, 0.99f);
            cardImage.raycastTarget = true;

            _confirmTitleText = CreateUiText(_confirmCard, "Title", string.Empty, 36, TextMain,
                TextAnchor.MiddleLeft);
            _confirmTitleText.rectTransform.anchorMin = new Vector2(0f, 1f);
            _confirmTitleText.rectTransform.anchorMax = new Vector2(1f, 1f);
            _confirmTitleText.rectTransform.pivot = new Vector2(0.5f, 1f);
            _confirmTitleText.rectTransform.offsetMin = new Vector2(36f, -108f);
            _confirmTitleText.rectTransform.offsetMax = new Vector2(-36f, -28f);
            _confirmTitleText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _confirmTitleText.verticalOverflow = VerticalWrapMode.Truncate;

            _confirmMessageText = CreateUiText(_confirmCard, "Message", string.Empty, 27,
                new Color(0.86f, 0.91f, 0.98f, 1f), TextAnchor.UpperLeft);
            _confirmMessageText.rectTransform.anchorMin = new Vector2(0f, 0f);
            _confirmMessageText.rectTransform.anchorMax = new Vector2(1f, 1f);
            _confirmMessageText.rectTransform.offsetMin = new Vector2(36f, 136f);
            _confirmMessageText.rectTransform.offsetMax = new Vector2(-36f, -116f);
            _confirmMessageText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _confirmMessageText.verticalOverflow = VerticalWrapMode.Truncate;

            _confirmCancelButton = CreateUiButton(_confirmCard, "CancelButton", ChatTexts.ConfirmCancel, 30,
                new Color(1f, 1f, 1f, 0.10f));
            var cancelRect = _confirmCancelButton.GetComponent<RectTransform>();
            cancelRect.anchorMin = new Vector2(0.5f, 0f);
            cancelRect.anchorMax = new Vector2(0.5f, 0f);
            cancelRect.pivot = new Vector2(0.5f, 0f);
            cancelRect.sizeDelta = new Vector2(240f, 84f);
            cancelRect.anchoredPosition = new Vector2(-140f, 32f);
            _confirmCancelButton.onClick.AddListener(ConfirmCardCancel);
            _confirmCancelLabel = _confirmCancelButton.GetComponentInChildren<Text>(true);

            _confirmOkButton = CreateUiButton(_confirmCard, "OkButton", ChatTexts.ClearConfirmOk, 30,
                SendButtonColor);
            var okRect = _confirmOkButton.GetComponent<RectTransform>();
            okRect.anchorMin = new Vector2(0.5f, 0f);
            okRect.anchorMax = new Vector2(0.5f, 0f);
            okRect.pivot = new Vector2(0.5f, 0f);
            okRect.sizeDelta = new Vector2(240f, 84f);
            okRect.anchoredPosition = new Vector2(140f, 32f);
            _confirmOkButton.onClick.AddListener(ConfirmCardOk);
            _confirmOkLabel = _confirmOkButton.GetComponentInChildren<Text>(true);

            _confirmRoot.gameObject.SetActive(false);
        }

        private void ShowConfirmCard(string title, string message, string okLabel, Action onConfirm)
        {
            if (_confirmRoot == null)
            {
                return;
            }

            _confirmTitleText.text = title ?? string.Empty;
            _confirmMessageText.text = message ?? string.Empty;
            if (_confirmOkLabel != null)
            {
                _confirmOkLabel.text = string.IsNullOrEmpty(okLabel) ? ChatTexts.ClearConfirmOk : okLabel;
            }

            if (_confirmCancelLabel != null)
            {
                _confirmCancelLabel.text = ChatTexts.ConfirmCancel;
            }

            _confirmAction = onConfirm;
            _confirmRoot.gameObject.SetActive(true);
            _confirmRoot.SetAsLastSibling();
            UpdateSessionRenameButtons();
        }

        private void ConfirmCardOk()
        {
            var action = _confirmAction;
            CloseConfirmCard();
            action?.Invoke();
        }

        private void ConfirmCardCancel()
        {
            CloseConfirmCard();
        }

        private void CloseConfirmCard()
        {
            _confirmAction = null;
            if (_confirmRoot != null)
            {
                _confirmRoot.gameObject.SetActive(false);
            }

            UpdateSessionRenameButtons();
        }
    }
}
