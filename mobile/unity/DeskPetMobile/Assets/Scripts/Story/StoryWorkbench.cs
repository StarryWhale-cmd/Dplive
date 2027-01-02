using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using DeskPet.UI;

namespace DeskPet.Story
{
    /// <summary>竖屏工作台 MVP：单章草稿编辑，复用 StoryImageLibrary 图片库页。</summary>
    public sealed partial class StoryView
    {
        private const float WbTopBarHeight = 292f;
        private const float WbBottomBarHeight = 124f;
        private const float WbCardGap = 18f;
        private const float WbKeyboardBarHeight = 104f;

        private bool _workbenchOpen;
        private GameObject _workbenchRoot;
        private RectTransform _workbenchContent;
        private ScrollRect _workbenchScroll;
        private RectTransform _workbenchViewport;
        private Text _workbenchInfoText;
        private Text _workbenchStatusText;
        private InputField _workbenchTitleInput;
        private InputField _workbenchGoodAtValue;
        private StoryDraft _workbenchDraft;
        private StoryDraft _workbenchInitialDraft;
        private StoryDraftValidation _workbenchLastValidation;
        private bool _workbenchDirty;
        private bool _workbenchSavedThisSession;
        private bool _workbenchCopy;
        private bool _workbenchFromBuiltin;
        private string _workbenchCopySourceStoryId = string.Empty;
        private string _workbenchCopySourceChapterId = string.Empty;
        private bool _workbenchIsNewDraft;
        private string _workbenchSourceTitle = string.Empty;
        private ScrollRect _workbenchToolScroll;
        private RectTransform _workbenchToolContent;
        private string _workbenchSourceStoryId = string.Empty;
        private string _workbenchSourceChapterId = string.Empty;
        private string _workbenchSavedStoryId = string.Empty;
        private string _workbenchSavedChapterId = string.Empty;
        private readonly HashSet<string> _workbenchExpanded = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _workbenchEndingExpanded = new HashSet<string>(StringComparer.Ordinal);
        private float _workbenchValidationAt;
        private bool _workbenchValidationPending;
        private string _workbenchToastMessage = string.Empty;
        private float _workbenchToastUntil;
        private GameObject _workbenchSheetRoot;
        private RectTransform _workbenchSheetContent;
        private ScrollRect _workbenchSheetScroll;
        private Text _workbenchSheetTitle;
        private readonly List<WorkbenchSheetItem> _workbenchSheetItems = new List<WorkbenchSheetItem>();
        private GameObject _workbenchConfirmRoot;
        private Text _workbenchConfirmTitle;
        private Text _workbenchConfirmBody;
        private Action _workbenchConfirmAction;
        private InputField _workbenchLastFocusedInput;
        private float _workbenchLastKeyboardHeight = -1f;
        private readonly Dictionary<string, float> _workbenchCardTops = new Dictionary<string, float>(StringComparer.Ordinal);
        private GameObject _workbenchKeyboardBar;
        private RectTransform _workbenchKeyboardBarRect;
        private InputField _workbenchToolbarInput;
        private readonly HashSet<InputField> _workbenchTextInputs = new HashSet<InputField>();
        private readonly Dictionary<InputField, WorkbenchInputSelection> _workbenchInputSelections =
            new Dictionary<InputField, WorkbenchInputSelection>();
        private float _workbenchImeHeightPx;
        private float _workbenchNextImeProbeAt;
        private float _workbenchTestImeHeight = -1f;
        private float _workbenchLastToolbarLoggedY = -1f;
        private StoryWorkbenchKeyboardHitArea _workbenchKeyboardHitArea;
        private int _workbenchLastInputCaret = -1;
        private int _workbenchLastInputAnchor = -1;
        private int _workbenchLastInputFocus = -1;
        private string _workbenchLastInputText;
        private bool _workbenchLastToolbarActive;
        private bool _workbenchFollowRequested;
        private float _workbenchLastObservedContentY = -1f;

        private struct WorkbenchInputSelection
        {
            public int Anchor;
            public int Focus;
            public int Caret;
        }

        private void RememberWorkbenchInputSelection(InputField input)
        {
            if (input == null) return;
            var length = input.text != null ? input.text.Length : 0;
            _workbenchInputSelections[input] = new WorkbenchInputSelection
            {
                Anchor = Mathf.Clamp(input.selectionAnchorPosition, 0, length),
                Focus = Mathf.Clamp(input.selectionFocusPosition, 0, length),
                Caret = Mathf.Clamp(input.caretPosition, 0, length)
            };
        }

        private void RememberWorkbenchInputSelection(InputField input, int anchor, int focus, int caret)
        {
            if (input == null) return;
            var length = input.text != null ? input.text.Length : 0;
            _workbenchInputSelections[input] = new WorkbenchInputSelection
            {
                Anchor = Mathf.Clamp(anchor, 0, length),
                Focus = Mathf.Clamp(focus, 0, length),
                Caret = Mathf.Clamp(caret, 0, length)
            };
        }

        private InputField RegisterWorkbenchTextInput(InputField input)
        {
            if (input == null) return null;
            _workbenchTextInputs.Add(input);
            var watcher = input.GetComponent<StoryWorkbenchInputWatcher>();
            if (watcher == null) watcher = input.gameObject.AddComponent<StoryWorkbenchInputWatcher>();
            watcher.Configure(input, RememberWorkbenchInputSelection, RequestWorkbenchInputFollow);
            input.onValueChanged.AddListener(_ =>
            {
                if (input.isFocused) RememberWorkbenchInputSelection(input);
                _workbenchFollowRequested = true;
            });
            return input;
        }

        private void RequestWorkbenchInputFollow(InputField input)
        {
            if (input == null || !_workbenchTextInputs.Contains(input)) return;
            _workbenchFollowRequested = true;
        }

        private void ResetWorkbenchInputFollowState()
        {
            _workbenchLastFocusedInput = null;
            _workbenchLastInputCaret = -1;
            _workbenchLastInputAnchor = -1;
            _workbenchLastInputFocus = -1;
            _workbenchLastInputText = null;
            _workbenchLastToolbarActive = false;
            _workbenchFollowRequested = false;
            _workbenchLastObservedContentY = -1f;
        }

        private bool IsWorkbenchTextInput(InputField input)
        {
            return input != null && _workbenchTextInputs.Contains(input);
        }

        public bool WorkbenchKeyboardBarVisibleForTest
        {
            get { return _workbenchKeyboardBar != null && _workbenchKeyboardBar.activeSelf; }
        }

        public RectTransform WorkbenchKeyboardBarForTest { get { return _workbenchKeyboardBarRect; } }

        public void WorkbenchSetKeyboardHeightForTest(float pixels)
        {
            _workbenchTestImeHeight = pixels;
            _workbenchImeHeightPx = pixels;
        }

        public float WorkbenchKeyboardBarYForTest
        {
            get { return _workbenchKeyboardBarRect != null ? _workbenchKeyboardBarRect.offsetMin.y : -1f; }
        }

        public string WorkbenchKeyboardBarTextForTest(string name)
        {
            if (_workbenchKeyboardBar == null || string.IsNullOrEmpty(name)) return string.Empty;
            var texts = _workbenchKeyboardBar.GetComponentsInChildren<Text>(true);
            for (var i = 0; i < texts.Length; i++)
            {
                if (texts[i] != null && texts[i].transform.parent != null
                    && texts[i].transform.parent.name == name) return texts[i].text;
            }
            return string.Empty;
        }

        public bool WorkbenchKeyboardButtonExistsForTest(string name)
        {
            return FindWorkbenchKeyboardButton(name) != null;
        }

        public void ClickWorkbenchKeyboardButtonForTest(string name)
        {
            var button = FindWorkbenchKeyboardButton(name);
            if (button != null) button.InvokeForTest();
        }

        public void WorkbenchFocusTextInputForTest(string name)
        {
            var input = FindWorkbenchInput(name);
            if (input == null || !_workbenchTextInputs.Contains(input)) return;
            _workbenchToolbarInput = input;
            RememberWorkbenchInputSelection(input);
            UpdateWorkbenchToolbarVisual();
        }

        public void WorkbenchFollowInputForTest(string name, float keyboardPixels)
        {
            WorkbenchSetKeyboardHeightForTest(keyboardPixels);
            _workbenchImeHeightPx = keyboardPixels;
            TryApplyWorkbenchPageReflow(false);
            var input = FindWorkbenchInput(name);
            if (input == null) return;
            _workbenchToolbarInput = input;
            RememberWorkbenchInputSelection(input);
            UpdateWorkbenchToolbarVisual();
            ResetWorkbenchInputFollowState();
            UpdateWorkbenchInputFollow(input, true);
        }

        public bool WorkbenchCaretVisibleForTest(string name)
        {
            var input = FindWorkbenchInput(name);
            return IsWorkbenchCaretVisible(input);
        }

        public int WorkbenchCachedSelectionCountForTest
        {
            get { return _workbenchInputSelections.Count; }
        }

        public int WorkbenchTextInputCountForTest
        {
            get { return _workbenchTextInputs.Count; }
        }

        public float WorkbenchContentYForTest
        {
            get { return _workbenchContent != null ? _workbenchContent.anchoredPosition.y : -1f; }
        }

        public void WorkbenchBlurTextInputForTest()
        {
            _workbenchToolbarInput = null;
            UpdateWorkbenchToolbarVisual();
        }

        private StoryWorkbenchKeyboardButton FindWorkbenchKeyboardButton(string name)
        {
            if (_workbenchKeyboardBar == null || string.IsNullOrEmpty(name)) return null;
            var buttons = _workbenchKeyboardBar.GetComponentsInChildren<StoryWorkbenchKeyboardButton>(true);
            for (var i = 0; i < buttons.Length; i++)
            {
                if (buttons[i] != null && buttons[i].name == name) return buttons[i];
            }
            return null;
        }

        private sealed class WorkbenchSheetItem
        {
            public string Text;
            public string ThumbId;
            public Action OnClick;
            public float Height;
            public int FontSize;
        }

        public bool IsWorkbenchOpen { get { return _workbenchOpen; } }
        public StoryDraft WorkbenchDraftForTest { get { return _workbenchDraft; } }
        public bool WorkbenchDirtyForTest { get { return _workbenchDirty; } }
        public bool WorkbenchSheetOpenForTest { get { return _workbenchSheetRoot != null && _workbenchSheetRoot.activeSelf; } }
        public bool WorkbenchConfirmOpenForTest { get { return _workbenchConfirmRoot != null && _workbenchConfirmRoot.activeSelf; } }
        public string WorkbenchStatusForTest { get { return _workbenchStatusText != null ? _workbenchStatusText.text : string.Empty; } }
        public string WorkbenchInfoForTest { get { return _workbenchInfoText != null ? _workbenchInfoText.text : string.Empty; } }
        public string WorkbenchConfirmTitleForTest { get { return _workbenchConfirmTitle != null ? _workbenchConfirmTitle.text : string.Empty; } }
        public string WorkbenchConfirmBodyForTest { get { return _workbenchConfirmBody != null ? _workbenchConfirmBody.text : string.Empty; } }
        public int WorkbenchSheetOptionCountForTest { get { return _workbenchSheetItems.Count; } }
        public string WorkbenchSheetTitleForTest { get { return _workbenchSheetTitle != null ? _workbenchSheetTitle.text : string.Empty; } }
        public bool WorkbenchDraftIsCopyForTest { get { return _workbenchCopy; } }
        public int WorkbenchExpandedCountForTest { get { return _workbenchExpanded.Count; } }
        public int WorkbenchEndingExpandedCountForTest { get { return _workbenchEndingExpanded.Count; } }
        public bool IsWorkbenchEndingExpandedForTest(string id)
        {
            return !string.IsNullOrEmpty(id) && _workbenchEndingExpanded.Contains(id);
        }
        public float WorkbenchEndingHeightForTest(int index)
        {
            return index >= 0 && index < _workbenchEndingHeights.Count ? _workbenchEndingHeights[index] : -1f;
        }
        public float WorkbenchEndingTopForTest(int index)
        {
            return index >= 0 && index < _workbenchEndingTops.Count ? _workbenchEndingTops[index] : -1f;
        }
        public Scrollbar WorkbenchScrollbarForTest { get { return _workbenchScroll != null ? _workbenchScroll.verticalScrollbar : null; } }
        public Scrollbar MenuScrollbarForTest { get { return _menuScroll != null ? _menuScroll.verticalScrollbar : null; } }
        public ScrollRect WorkbenchToolScrollForTest { get { return _workbenchToolScroll; } }
        public bool WorkbenchScrollableForTest
        {
            get
            {
                return _workbenchScroll != null && _workbenchContent != null
                    && _workbenchScroll.viewport != null
                    && _workbenchContent.rect.height > _workbenchScroll.viewport.rect.height + 1f;
            }
        }

        public float WorkbenchNormalizedScrollForTest
        {
            get { return _workbenchScroll != null ? _workbenchScroll.verticalNormalizedPosition : -1f; }
        }
        public void SetWorkbenchNormalizedScrollForTest(float value)
        {
            if (_workbenchScroll != null) _workbenchScroll.verticalNormalizedPosition = Mathf.Clamp01(value);
        }
        public void ApplyTemplateForTest(string id) { ApplyWorkbenchTemplate(id); }

        public string WorkbenchButtonTextForTest(string name)
        {
            var button = FindWorkbenchButton(name);
            if (button == null) return string.Empty;
            var label = button.GetComponentInChildren<Text>(true);
            return label != null ? label.text : string.Empty;
        }

        public void RequestReloadWorkbenchForTest()
        {
            RequestReloadWorkbench();
        }

        public bool HasWorkbenchButtonForTest()
        {
            return FindMenuButtonForTest("Workbench") != null;
        }

        public void OpenWorkbenchForTest()
        {
            OpenWorkbench();
        }

        public void RequestCloseWorkbenchForTest()
        {
            RequestCloseWorkbench();
        }

        public Button WorkbenchButtonForTest(string name)
        {
            return FindWorkbenchButton(name);
        }

        public InputField WorkbenchInputForTest(string name)
        {
            return FindWorkbenchInput(name);
        }

        public Text WorkbenchTextForTest(string name)
        {
            return FindWorkbenchText(name);
        }

        public void ClickWorkbenchButtonForTest(string name)
        {
            var button = FindWorkbenchButton(name);
            if (button != null) button.onClick.Invoke();
        }

        public void WorkbenchSetInputForTest(string name, string text)
        {
            var input = FindWorkbenchInput(name);
            if (input == null) return;
            input.text = text ?? string.Empty;
            input.onEndEdit.Invoke(input.text);
        }

        public void WorkbenchSetInputSelectionForTest(string name, int anchor, int focus)
        {
            var input = FindWorkbenchInput(name);
            if (input == null) return;
            var length = input.text != null ? input.text.Length : 0;
            input.caretPosition = Mathf.Clamp(focus, 0, length);
            input.selectionAnchorPosition = Mathf.Clamp(anchor, 0, length);
            input.selectionFocusPosition = Mathf.Clamp(focus, 0, length);
            RememberWorkbenchInputSelection(input);
        }

        public int WorkbenchInputSelectionStartForTest(string name)
        {
            var input = FindWorkbenchInput(name);
            return input != null ? Mathf.Min(input.selectionAnchorPosition, input.selectionFocusPosition) : -1;
        }

        public int WorkbenchInputSelectionEndForTest(string name)
        {
            var input = FindWorkbenchInput(name);
            return input != null ? Mathf.Max(input.selectionAnchorPosition, input.selectionFocusPosition) : -1;
        }

        public int WorkbenchInputCaretForTest(string name)
        {
            var input = FindWorkbenchInput(name);
            return input != null ? input.caretPosition : -1;
        }

        public void WorkbenchSheetSelectForTest(int index)
        {
            if (index < 0 || index >= _workbenchSheetItems.Count) return;
            var button = FindWorkbenchButton("WbSheetOption_" + index);
            if (button != null) button.onClick.Invoke();
        }

        public void WorkbenchConfirmForTest(bool confirm)
        {
            if (!WorkbenchConfirmOpenForTest) return;
            if (confirm) ConfirmWorkbenchConfirm(); else CloseWorkbenchConfirm();
        }

        public void WorkbenchNewDraftForTest()
        {
            if (!_workbenchOpen) return;
            RequestNewWorkbenchDraft();
        }

        public void WorkbenchNewDraftImmediateForTest()
        {
            if (!_workbenchOpen) return;
            StartNewWorkbenchDraft();
        }

        public void RebuildWorkbenchAfterImageLibraryForTest()
        {
            if (!_workbenchOpen) return;
            RebuildWorkbenchCards(true);
            ValidateWorkbenchNow();
        }

        private Button FindWorkbenchButton(string name)
        {
            if (_workbenchRoot == null || string.IsNullOrEmpty(name)) return null;
            var buttons = _workbenchRoot.GetComponentsInChildren<Button>(true);
            for (var i = 0; i < buttons.Length; i++)
            {
                if (buttons[i] != null && buttons[i].name == name) return buttons[i];
            }
            return null;
        }

        private InputField FindWorkbenchInput(string name)
        {
            if (_workbenchRoot == null || string.IsNullOrEmpty(name)) return null;
            var inputs = _workbenchRoot.GetComponentsInChildren<InputField>(true);
            for (var i = 0; i < inputs.Length; i++)
            {
                if (inputs[i] != null && inputs[i].name == name) return inputs[i];
            }
            return null;
        }

        private Text FindWorkbenchText(string name)
        {
            if (_workbenchRoot == null || string.IsNullOrEmpty(name)) return null;
            var texts = _workbenchRoot.GetComponentsInChildren<Text>(true);
            for (var i = 0; i < texts.Length; i++)
            {
                if (texts[i] != null && texts[i].name == name) return texts[i];
            }
            return null;
        }

        private void OpenWorkbench()
        {
            if (_theaterMode || _dialogText == null || _dialogText.canvas == null) return;
            CloseReview();
            CloseCard();
            CloseMenu();
            CloseWorkbenchConfirm();
            CloseWorkbenchSheet();
            CloseWorkbenchChapters();
            CloseWorkbenchTextPage();
            CloseWorkbenchPageViewer();
            EnsureWorkbenchRoot();
            if (_workbenchRoot == null) return;

            var single = _activeChapter != null
                && !string.IsNullOrEmpty(_activeStoryId)
                && _activeStoryId != StoryLibraryConstants.BuiltinId
                && IsSingleChapterUserStory(_activeStoryId, _chapterId);
            _workbenchCopy = !single;
            _workbenchFromBuiltin = single == false && _activeStoryId == StoryLibraryConstants.BuiltinId;
            _workbenchSourceTitle = _activeChapter != null
                ? (_activeChapter.Title ?? string.Empty) : StoryDraftConverter.DefaultTitle;
            _workbenchSourceStoryId = single ? _activeStoryId : string.Empty;
            _workbenchSourceChapterId = single ? _chapterId : string.Empty;
            _workbenchCopySourceStoryId = !single ? _activeStoryId : string.Empty;
            _workbenchCopySourceChapterId = !single ? _chapterId : string.Empty;
            _workbenchSavedStoryId = string.Empty;
            _workbenchSavedChapterId = string.Empty;
            _workbenchSavedThisSession = false;
            _workbenchDirty = false;
            _workbenchIsNewDraft = false;
            _workbenchExpanded.Clear();
            _workbenchEndingExpanded.Clear();
            _workbenchToastMessage = string.Empty;
            _workbenchToastUntil = 0f;
            _workbenchValidationPending = false;

            var source = _activeChapter != null ? _activeChapter : StoryDraftConverter.BuildChapter(StoryDraftConverter.NewDraft());
            ClearWorkbenchHistory();
            _workbenchDraft = StoryDraftConverter.FromChapter(source);
            if (_workbenchCopy && _activeChapter != null)
            {
                _workbenchDraft.Title = CopyTitle(_workbenchDraft.Title);
            }
            else if (_workbenchCopy)
            {
                _workbenchDraft.Title = CopyTitle(StoryDraftConverter.DefaultTitle);
            }
            _workbenchInitialDraft = CloneWorkbenchDraft(_workbenchDraft);

            _workbenchOpen = true;
            _workbenchRoot.SetActive(true);
            _workbenchRoot.transform.SetAsLastSibling();
            StoryFlow.ApplyOrientation(false);
            _workbenchLastFocusedInput = null;
            _workbenchLastKeyboardHeight = -1f;
            _workbenchInputSelections.Clear();
            _workbenchTextInputs.Clear();
            _workbenchToolbarInput = null;
            _workbenchImeHeightPx = 0f;
            _workbenchNextImeProbeAt = 0f;
            ResetWorkbenchInputFollowState();
            RebuildWorkbenchCards(false);
            ValidateWorkbenchNow();
            Debug.Log("CI_WORKBENCH open single=" + single + " copy=" + _workbenchCopy
                + " story=" + _workbenchSourceStoryId + " chapter=" + _workbenchSourceChapterId);
        }

        private bool IsSingleChapterUserStory(string storyId, string chapterId)
        {
            if (string.IsNullOrEmpty(storyId) || storyId == StoryLibraryConstants.BuiltinId) return false;
            var user = StoryUserStore.Find(storyId);
            if (user == null || user.Book == null || user.Book.Count != 1) return false;
            return string.IsNullOrEmpty(chapterId) || user.Book.GetChapter(chapterId) != null;
        }

        private static string CopyTitle(string title)
        {
            var value = string.IsNullOrWhiteSpace(title) ? StoryDraftConverter.DefaultTitle : title.Trim();
            return value.EndsWith("（副本）", StringComparison.Ordinal) ? value : value + "（副本）";
        }

        private StoryDraft CloneWorkbenchDraft(StoryDraft source)
        {
            if (source == null) return StoryDraftConverter.NewDraft();
            var copy = new StoryDraft
            {
                Title = source.Title,
                Start = source.Start,
                HasGoodAt = source.HasGoodAt,
                GoodAt = source.GoodAt
            };
            for (var i = 0; i < source.Nodes.Count; i++)
            {
                copy.Nodes.Add(StoryDraftConverter.CopyNode(source.Nodes[i],
                    source.Nodes[i] != null ? source.Nodes[i].Id : string.Empty));
            }
            for (var i = 0; i < source.Endings.Count; i++)
            {
                var e = source.Endings[i] ?? new StoryDraftEnding();
                copy.Endings.Add(new StoryDraftEnding
                {
                    Id = e.Id ?? string.Empty,
                    Title = e.Title ?? string.Empty,
                    Text = e.Text ?? string.Empty,
                    Expr = e.Expr ?? string.Empty,
                    Say = e.Say ?? string.Empty
                });
            }
            return copy;
        }

        private void RequestCloseWorkbench()
        {
            if (!_workbenchOpen) return;
            if (IsWorkbenchSheetOpen())
            {
                CloseWorkbenchSheet();
                return;
            }
            if (WorkbenchConfirmOpenForTest)
            {
                CloseWorkbenchConfirm();
                return;
            }
            if (_workbenchDirty)
            {
                ShowWorkbenchConfirm("关闭工作台", "当前有未保存的改动。\n确定放弃并关闭？", "放弃并关闭", PerformCloseWorkbench);
                return;
            }
            PerformCloseWorkbench();
        }

        private void PerformCloseWorkbench()
        {
            CloseWorkbenchConfirm();
            CloseWorkbenchSheet();
            _workbenchOpen = false;
            CloseWorkbenchPageViewer();
            _workbenchPageReflowPending = false;
            ClearWorkbenchHistory();
            if (_workbenchKeyboardHitArea != null)
            {
                DestroyObject(_workbenchKeyboardHitArea.gameObject);
                _workbenchKeyboardHitArea = null;
            }
            _workbenchInputSelections.Clear();
            _workbenchTextInputs.Clear();
            _workbenchToolbarInput = null;
            ResetWorkbenchInputFollowState();
            UpdateWorkbenchToolbarVisual();
            if (_workbenchRoot != null) _workbenchRoot.SetActive(false);
            StoryFlow.ApplyOrientation(true);
            Debug.Log("CI_WORKBENCH close savedThisSession=" + _workbenchSavedThisSession
                + " savedStory=" + _workbenchSavedStoryId);
            if (_workbenchSavedThisSession && !string.IsNullOrEmpty(_workbenchSavedStoryId))
            {
                StartWorkbenchSavedChapter(true);
            }
        }

        private void StartWorkbenchSavedChapter(bool clearProgress)
        {
            if (_library == null || string.IsNullOrEmpty(_workbenchSavedStoryId)) return;
            var chapterRef = _library.FindChapter(_workbenchSavedStoryId, _workbenchSavedChapterId);
            if (chapterRef == null) chapterRef = _library.FirstChapterOfStory(_workbenchSavedStoryId);
            if (chapterRef == null || chapterRef.Chapter == null) return;
            if (clearProgress)
            {
                StoryProgressStore.DeleteChapter(chapterRef.StoryId, chapterRef.ChapterId);
            }
            PlayerPrefs.SetString(StoryFlow.StoryKey, chapterRef.StoryId);
            PlayerPrefs.SetString(StoryFlow.ChapterKey, chapterRef.ChapterId);
            PlayerPrefs.Save();
            _chapterIndex = Mathf.Max(0, _library.IndexOf(chapterRef.StoryId, chapterRef.ChapterId));
            StartChapter(chapterRef, 0, null, false);
            RefreshMenuLabels();
        }

        private void RequestNewWorkbenchDraft()
        {
            if (_workbenchDirty)
            {
                ShowWorkbenchConfirm("新建空白草稿", "当前有未保存的改动。\n确定放弃并新建？", "放弃并新建", StartNewWorkbenchDraft);
                return;
            }
            StartNewWorkbenchDraft();
        }

        private void StartNewWorkbenchDraft()
        {
            if (!_workbenchOpen) return;
            CloseWorkbenchPageViewer();
            _workbenchPageReflowPending = false;
            _workbenchCopy = true;
            _workbenchSourceStoryId = string.Empty;
            _workbenchSourceChapterId = string.Empty;
            _workbenchCopySourceStoryId = string.Empty;
            _workbenchCopySourceChapterId = string.Empty;
            _workbenchSavedThisSession = false;
            _workbenchSavedStoryId = string.Empty;
            _workbenchSavedChapterId = string.Empty;
            _workbenchDirty = false;
            _workbenchIsNewDraft = true;
            _workbenchFromBuiltin = false;
            _workbenchSourceTitle = string.Empty;
            _workbenchExpanded.Clear();
            _workbenchEndingExpanded.Clear();
            _workbenchToastMessage = string.Empty;
            _workbenchDraft = StoryDraftConverter.NewDraft();
            _workbenchInitialDraft = CloneWorkbenchDraft(_workbenchDraft);
            ClearWorkbenchHistory();
            CloseWorkbenchConfirm();
            CloseWorkbenchSheet();
            RebuildWorkbenchCards(false);
            ValidateWorkbenchNow();
            Debug.Log("CI_WORKBENCH new");
        }

        private void RequestReloadWorkbench()
        {
            if (!_workbenchOpen) return;
            if (_workbenchDirty)
            {
                ShowWorkbenchConfirm("重新载入", "当前有未保存的改动。\n确定丢弃并重新载入？", "丢弃并重新载入", ReloadWorkbenchNow);
                return;
            }
            ReloadWorkbenchNow();
        }

        private void ReloadWorkbenchNow()
        {
            if (!_workbenchOpen) return;
            CloseWorkbenchConfirm();
            CloseWorkbenchSheet();
            CloseWorkbenchChapters();
            CloseWorkbenchTextPage();
            CloseWorkbenchPageViewer();
            _workbenchPageReflowPending = false;
            StoryDraft reload = null;
            if (!_workbenchCopy && !string.IsNullOrEmpty(_workbenchSourceStoryId))
            {
                var user = StoryUserStore.Find(_workbenchSourceStoryId);
                var chapter = user != null && user.Book != null
                    ? (user.Book.GetChapter(_workbenchSourceChapterId) ?? user.Book.FirstChapter)
                    : null;
                if (chapter != null) reload = StoryDraftConverter.FromChapter(chapter);
            }
            if (reload == null && !string.IsNullOrEmpty(_workbenchSavedStoryId))
            {
                var user = StoryUserStore.Find(_workbenchSavedStoryId);
                var chapter = user != null && user.Book != null
                    ? (user.Book.GetChapter(_workbenchSavedChapterId) ?? user.Book.FirstChapter)
                    : null;
                if (chapter != null) reload = StoryDraftConverter.FromChapter(chapter);
            }
            if (reload == null) reload = CloneWorkbenchDraft(_workbenchInitialDraft);
            _workbenchDraft = reload;
            _workbenchDirty = false;
            _workbenchIsNewDraft = false;
            _workbenchExpanded.Clear();
            _workbenchEndingExpanded.Clear();
            _workbenchToastMessage = string.Empty;
            ClearWorkbenchHistory();
            RebuildWorkbenchCards(false);
            ValidateWorkbenchNow();
            Debug.Log("CI_WORKBENCH reload");
        }

        private bool SaveWorkbench(bool forPlay)
        {
            if (!_workbenchOpen || _workbenchDraft == null) return false;
            var validation = StoryDraftValidator.Validate(_workbenchDraft);
            _workbenchLastValidation = validation;
            if (!validation.Ok)
            {
                _workbenchToastMessage = "无法保存：" + validation.Error;
                _workbenchToastUntil = Time.unscaledTime + 3.0f;
                RefreshWorkbenchStatus();
                Debug.Log("CI_WORKBENCH save rejected error=" + validation.Error);
                return false;
            }

            var chapter = validation.Chapter;
            string savedId, savedChapterId, error;
            var updateExisting = !_workbenchCopy && !string.IsNullOrEmpty(_workbenchSourceStoryId);
            if (!StoryUserStore.SaveWorkbenchChapter(
                    updateExisting ? _workbenchSourceStoryId : null,
                    _workbenchDraft.Title, chapter, out savedId, out savedChapterId, out error))
            {
                _workbenchToastMessage = "保存失败：" + (string.IsNullOrEmpty(error) ? "写入失败" : error);
                _workbenchToastUntil = Time.unscaledTime + 3.0f;
                RefreshWorkbenchStatus();
                Debug.LogWarning("CI_WORKBENCH save failed error=" + error);
                return false;
            }

            _workbenchSavedThisSession = true;
            _workbenchSavedStoryId = savedId;
            _workbenchSavedChapterId = savedChapterId;
            _workbenchSourceStoryId = savedId;
            _workbenchSourceChapterId = savedChapterId;
            _workbenchCopySourceStoryId = string.Empty;
            _workbenchCopySourceChapterId = string.Empty;
            _workbenchCopy = false;
            _workbenchIsNewDraft = false;
            _workbenchDirty = false;
            _workbenchDraft.Title = chapter.Title;
            _workbenchToastMessage = "已保存：" + chapter.Title;
            _workbenchToastUntil = Time.unscaledTime + 2.0f;
            ReloadLibraryKeepPlayback();
            RefreshWorkbenchHeaderInfo();
            RefreshWorkbenchStatus();
            Debug.Log("CI_WORKBENCH save ok story=" + savedId + " chapter=" + savedChapterId
                + " update=" + updateExisting + " play=" + forPlay);
            return true;
        }

        private void ReloadLibraryKeepPlayback()
        {
            if (_builtinBook == null) return;
            List<UserStory> users;
            try
            {
                users = StoryUserStore.LoadAll();
            }
            catch (Exception)
            {
                users = new List<UserStory>();
            }
            _library = StoryLibrary.Build(_builtinBook, users);
            _builtinBook = _library.Builtin;
            _chapterIndex = Mathf.Max(0, _library.IndexOf(_activeStoryId, _chapterId));
            RefreshMenuLabels();
        }

        private void SaveAndPlayWorkbench()
        {
            if (!SaveWorkbench(true)) return;
            CloseWorkbenchConfirm();
            CloseWorkbenchSheet();
            _workbenchOpen = false;
            ClearWorkbenchHistory();
            if (_workbenchRoot != null) _workbenchRoot.SetActive(false);
            StoryFlow.ApplyOrientation(true);
            StartWorkbenchSavedChapter(true);
            Debug.Log("CI_WORKBENCH play savedStory=" + _workbenchSavedStoryId);
        }

        private void ShowWorkbenchTemplates()
        {
            var items = new List<WorkbenchSheetItem>();
            for (var i = 0; i < StoryWorkbenchTemplates.All.Length; i++)
            {
                var t = StoryWorkbenchTemplates.All[i];
                var id = t.Id;
                items.Add(new WorkbenchSheetItem
                {
                    Text = t.Name + "（" + t.Id + "）\n" + t.Description + "\n用这个模板",
                    Height = 118f,
                    FontSize = 21,
                    OnClick = () => RequestUseWorkbenchTemplate(id)
                });
            }
            ShowWorkbenchSheet("模板", items);
        }

        private void RequestUseWorkbenchTemplate(string id)
        {
            if (_workbenchDirty)
            {
                ShowWorkbenchConfirm("使用模板", "当前有未保存的改动。\n确定用模板替换当前草稿？", "替换并加载",
                    () => ApplyWorkbenchTemplate(id));
                return;
            }
            ApplyWorkbenchTemplate(id);
        }

        private void ApplyWorkbenchTemplate(string id)
        {
            var draft = StoryWorkbenchTemplates.Build(id);
            var validation = StoryDraftValidator.Validate(draft);
            if (!validation.Ok)
            {
                _workbenchToastMessage = "模板校验失败：" + validation.Error;
                _workbenchToastUntil = Time.unscaledTime + 3f;
                RefreshWorkbenchStatus();
                return;
            }
            _workbenchDraft = draft;
            _workbenchInitialDraft = CloneWorkbenchDraft(draft);
            _workbenchCopy = true;
            _workbenchFromBuiltin = false;
            _workbenchIsNewDraft = true;
            _workbenchSourceStoryId = string.Empty;
            _workbenchSourceChapterId = string.Empty;
            _workbenchCopySourceStoryId = string.Empty;
            _workbenchCopySourceChapterId = string.Empty;
            _workbenchSourceTitle = string.Empty;
            _workbenchSavedStoryId = string.Empty;
            _workbenchSavedChapterId = string.Empty;
            _workbenchSavedThisSession = false;
            _workbenchDirty = false;
            _workbenchExpanded.Clear();
            _workbenchEndingExpanded.Clear();
            _workbenchToastMessage = string.Empty;
            CloseWorkbenchConfirm();
            CloseWorkbenchSheet();
            CloseWorkbenchPageViewer();
            _workbenchPageReflowPending = false;
            ClearWorkbenchHistory();
            RebuildWorkbenchCards(false);
            ValidateWorkbenchNow();
            Debug.Log("CI_WORKBENCH template id=" + id);
        }

        private void OpenWorkbenchImageLibrary()
        {
            if (!_workbenchOpen) return;
            OpenImageLibrary();
        }

        private void EnsureWorkbenchRoot()
        {
            if (_workbenchRoot != null || _dialogText == null || _dialogText.canvas == null) return;
            var canvas = (RectTransform)_dialogText.canvas.transform;
            var font = _workbenchFont();
            _workbenchRoot = new GameObject("StoryWorkbench", typeof(RectTransform), typeof(Image));
            _workbenchRoot.transform.SetParent(canvas, false);
            var rootRect = (RectTransform)_workbenchRoot.transform;
            rootRect.anchorMin = Vector2.zero;
            rootRect.anchorMax = Vector2.one;
            rootRect.offsetMin = Vector2.zero;
            rootRect.offsetMax = Vector2.zero;
            var rootImage = _workbenchRoot.GetComponent<Image>();
            rootImage.color = new Color(0.045f, 0.055f, 0.075f, 1f);
            rootImage.raycastTarget = true;

            float safeTop, safeBottom;
            ComputeWorkbenchInsets(out safeTop, out safeBottom);

            var top = new GameObject("WbTopBar", typeof(RectTransform), typeof(Image));
            top.transform.SetParent(_workbenchRoot.transform, false);
            var topRect = (RectTransform)top.transform;
            topRect.anchorMin = new Vector2(0f, 1f);
            topRect.anchorMax = new Vector2(1f, 1f);
            topRect.pivot = new Vector2(0.5f, 1f);
            topRect.offsetMin = new Vector2(0f, -(WbTopBarHeight + safeTop));
            topRect.offsetMax = new Vector2(0f, -safeTop);
            top.GetComponent<Image>().color = new Color(0.075f, 0.09f, 0.125f, 1f);
            top.GetComponent<Image>().raycastTarget = true;

            WbButtonAt(topRect, "WbClose", "✕", 24f, 10f, 80f, 78f,
                new Color(1f, 1f, 1f, 0.10f), font, RequestCloseWorkbench, null);
            var title = WbStretchLabel(topRect, "WbTitle", "剧情工作台", 32, font,
                2f, 42f, 116f, 426f);
            title.color = new Color(0.95f, 0.97f, 1f, 1f);
            _workbenchInfoText = WbStretchLabel(topRect, "WbInfo", string.Empty, 16, font,
                44f, 48f, 116f, 426f);
            _workbenchInfoText.color = new Color(0.66f, 0.75f, 0.90f, 1f);
            _workbenchInfoText.alignment = TextAnchor.UpperLeft;
            _workbenchInfoText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _workbenchInfoText.verticalOverflow = VerticalWrapMode.Truncate;

            var save = WbButtonRight(topRect, "WbSave", "保存", 302f, 12f, 116f, 74f,
                new Color(0.20f, 0.48f, 0.82f, 1f), font, () => { SaveWorkbench(false); });
            var savePlay = WbButtonRight(topRect, "WbSavePlay", "保存并试玩", 118f, 12f, 176f, 74f,
                new Color(0.09f, 0.15f, 0.24f, 1f), font, SaveAndPlayWorkbench);
            AddWorkbenchOutline(savePlay, new Color(0.62f, 0.82f, 1f, 1f), new Color(0.34f, 0.60f, 0.94f, 1f));
            var more = WbButtonRight(topRect, "WbMore", "更多 ▾", 16f, 12f, 94f, 74f,
                new Color(0.11f, 0.14f, 0.20f, 0.96f), font, OpenWorkbenchMoreSheet);
            StyleWorkbenchNeutral(more);
            var moreLabel = more.GetComponentInChildren<Text>(true);
            if (moreLabel != null) moreLabel.fontSize = 20;

            // 3A 工具行容器：横向可滚/可扩展；3B 按钮按顺序追加到同一 Content。
            var toolsGo = new GameObject("WbTools", typeof(RectTransform), typeof(ScrollRect));
            toolsGo.transform.SetParent(topRect, false);
            var toolsRect = (RectTransform)toolsGo.transform;
            toolsRect.anchorMin = new Vector2(0f, 1f);
            toolsRect.anchorMax = new Vector2(1f, 1f);
            toolsRect.pivot = new Vector2(0.5f, 1f);
            toolsRect.offsetMin = new Vector2(20f, -(104f + 68f));
            toolsRect.offsetMax = new Vector2(-20f, -104f);
            _workbenchToolScroll = toolsGo.GetComponent<ScrollRect>();
            _workbenchToolScroll.horizontal = true;
            _workbenchToolScroll.vertical = false;
            _workbenchToolScroll.movementType = ScrollRect.MovementType.Clamped;
            _workbenchToolScroll.scrollSensitivity = 32f;

            var toolsViewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(Image), typeof(RectMask2D));
            toolsViewportGo.transform.SetParent(toolsGo.transform, false);
            var toolsViewportRect = (RectTransform)toolsViewportGo.transform;
            toolsViewportRect.anchorMin = Vector2.zero;
            toolsViewportRect.anchorMax = Vector2.one;
            toolsViewportRect.offsetMin = Vector2.zero;
            toolsViewportRect.offsetMax = Vector2.zero;
            var toolsViewportImage = toolsViewportGo.GetComponent<Image>();
            toolsViewportImage.color = new Color(0f, 0f, 0f, 0.001f);
            toolsViewportImage.raycastTarget = true;

            var toolsContentGo = new GameObject("Content", typeof(RectTransform));
            toolsContentGo.transform.SetParent(toolsViewportGo.transform, false);
            _workbenchToolContent = (RectTransform)toolsContentGo.transform;
            _workbenchToolContent.anchorMin = new Vector2(0f, 1f);
            _workbenchToolContent.anchorMax = new Vector2(0f, 1f);
            _workbenchToolContent.pivot = new Vector2(0f, 1f);
            _workbenchToolContent.anchoredPosition = Vector2.zero;
            _workbenchToolContent.sizeDelta = new Vector2(392f, 68f);
            _workbenchToolScroll.viewport = toolsViewportRect;
            _workbenchToolScroll.content = _workbenchToolContent;

            float toolX = 0f;
            Button AddTool(string name, string text, float width, Action onClick)
            {
                var btn = WbButtonAt(_workbenchToolContent, name, text, toolX, 3f, width, 62f,
                    new Color(0.11f, 0.14f, 0.20f, 0.96f), font, onClick, null);
                StyleWorkbenchNeutral(btn);
                var lbl = btn.GetComponentInChildren<Text>(true);
                if (lbl != null) lbl.fontSize = 21;
                toolX += width + 10f;
                return btn;
            }
            AddTool("WbUndo", "↶ 撤销", 158f, UndoWorkbench);
            AddTool("WbRedo", "↷ 重做", 158f, RedoWorkbench);
            toolX += 6f;
            AddTool("WbNew", "新建", 118f, RequestNewWorkbenchDraft);
            AddTool("WbTemplate", "模板…", 146f, ShowWorkbenchTemplates);
            AddTool("WbChapters", "章节…", 146f, OpenWorkbenchChapters);
            AddTool("WbReload", "重新载入", 152f, RequestReloadWorkbench);
            toolX += 6f;
            AddTool("WbPaste", "粘贴导入…", 170f, () => RequestOpenWorkbenchText(false));
            AddTool("WbSource", "原文…", 124f, () => RequestOpenWorkbenchText(true));
            AddTool("WbImageLibrary", "图片库…", 166f, OpenWorkbenchImageLibrary);
            toolX += 6f;
            AddTool("WbExportMd", "导出md", 144f, () => ExportWorkbenchDraft("md"));
            AddTool("WbExportJson", "导出json", 156f, () => ExportWorkbenchDraft("json"));
            toolX += 6f;
            AddTool("WbToggleAll", "折叠全部", 172f, ToggleWorkbenchExpandAll);
            _workbenchToolContent.sizeDelta = new Vector2(Mathf.Max(392f, toolX), 68f);

            _workbenchStatusText = WbStretchLabel(topRect, "WbStatus", string.Empty, 21, font,
                178f, 106f, 24f, 24f);
            _workbenchStatusText.alignment = TextAnchor.UpperLeft;
            _workbenchStatusText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _workbenchStatusText.verticalOverflow = VerticalWrapMode.Overflow;

            var bottom = new GameObject("WbBottomBar", typeof(RectTransform), typeof(Image));
            bottom.transform.SetParent(_workbenchRoot.transform, false);
            var bottomRect = (RectTransform)bottom.transform;
            bottomRect.anchorMin = new Vector2(0f, 0f);
            bottomRect.anchorMax = new Vector2(1f, 0f);
            bottomRect.pivot = new Vector2(0.5f, 0f);
            bottomRect.offsetMin = new Vector2(0f, safeBottom);
            bottomRect.offsetMax = new Vector2(0f, safeBottom + WbBottomBarHeight);
            bottom.GetComponent<Image>().color = new Color(0.075f, 0.09f, 0.125f, 1f);
            bottom.GetComponent<Image>().raycastTarget = true;

            WbHalfButton(bottomRect, "WbAddNode", "＋ 添加段落", 20f, 84f, 24f, 10f, false,
                new Color(0.20f, 0.48f, 0.82f, 1f), font, AddWorkbenchNode);
            WbHalfButton(bottomRect, "WbAddEnding", "＋ 添加结局", 20f, 84f, 10f, 24f, true,
                new Color(0.20f, 0.48f, 0.82f, 1f), font, AddWorkbenchEnding);

            var scrollGo = new GameObject("WbScroll", typeof(RectTransform), typeof(ScrollRect));
            scrollGo.transform.SetParent(_workbenchRoot.transform, false);
            var scrollRect = (RectTransform)scrollGo.transform;
            scrollRect.anchorMin = Vector2.zero;
            scrollRect.anchorMax = Vector2.one;
            scrollRect.offsetMin = new Vector2(0f, WbBottomBarHeight + safeBottom);
            scrollRect.offsetMax = new Vector2(0f, -(WbTopBarHeight + safeTop));
            _workbenchScroll = scrollGo.GetComponent<ScrollRect>();
            _workbenchScroll.horizontal = false;
            _workbenchScroll.vertical = true;
            _workbenchScroll.movementType = ScrollRect.MovementType.Clamped;
            _workbenchScroll.scrollSensitivity = 48f;

            var viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(Image), typeof(RectMask2D));
            viewportGo.transform.SetParent(scrollGo.transform, false);
            var viewportRect = (RectTransform)viewportGo.transform;
            viewportRect.anchorMin = Vector2.zero;
            viewportRect.anchorMax = Vector2.one;
            viewportRect.offsetMin = new Vector2(0f, 0f);
            viewportRect.offsetMax = new Vector2(-48f, 0f);
            var viewportImage = viewportGo.GetComponent<Image>();
            viewportImage.color = new Color(0f, 0f, 0f, 0.001f);
            viewportImage.raycastTarget = true;
            _workbenchViewport = viewportRect;

            var contentGo = new GameObject("Content", typeof(RectTransform));
            contentGo.transform.SetParent(viewportGo.transform, false);
            _workbenchContent = (RectTransform)contentGo.transform;
            _workbenchContent.anchorMin = new Vector2(0f, 1f);
            _workbenchContent.anchorMax = new Vector2(1f, 1f);
            _workbenchContent.pivot = new Vector2(0.5f, 1f);
            _workbenchContent.anchoredPosition = Vector2.zero;
            _workbenchContent.sizeDelta = new Vector2(0f, 0f);
            _workbenchScroll.viewport = viewportRect;
            _workbenchScroll.content = _workbenchContent;
            CreateVerticalScrollbar(_workbenchScroll, scrollRect, 32f, 6f, 8f, 8f);
            EnsureWorkbenchKeyboardBar();

            _workbenchRoot.SetActive(false);
        }

        private void EnsureWorkbenchKeyboardBar()
        {
            if (_workbenchKeyboardBar != null || _workbenchRoot == null) return;
            var go = new GameObject("WbKeyboardBar", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(_workbenchRoot.transform, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = new Vector2(0f, 0f);
            rect.anchorMax = new Vector2(1f, 0f);
            rect.pivot = new Vector2(0.5f, 0f);
            rect.offsetMin = new Vector2(16f, WbBottomBarHeight + 8f);
            rect.offsetMax = new Vector2(-16f, WbBottomBarHeight + 8f + WbKeyboardBarHeight);
            var image = go.GetComponent<Image>();
            image.sprite = UiSprites.RoundedRect(20, 2);
            image.type = Image.Type.Sliced;
            image.color = new Color(0.075f, 0.09f, 0.125f, 0.98f);
            image.raycastTarget = false;
            _workbenchKeyboardBar = go;
            _workbenchKeyboardBarRect = rect;

            CreateWorkbenchKeyboardButton("WbKbQuote", "「」", 0f, 0.24f, true,
                () => InsertWorkbenchQuoteAtToolbar());
            CreateWorkbenchKeyboardButton("WbKbCopy", "复制", 0.25f, 0.42f, false,
                () => CopyWorkbenchToolbarSelection());
            CreateWorkbenchKeyboardButton("WbKbCut", "剪切", 0.43f, 0.60f, false,
                () => CutWorkbenchToolbarSelection());
            CreateWorkbenchKeyboardButton("WbKbPaste", "粘贴", 0.61f, 0.78f, false,
                () => PasteWorkbenchToolbarSelection());
            CreateWorkbenchKeyboardButton("WbKbDone", "完成", 0.79f, 1f, false,
                () => DismissWorkbenchKeyboard());
            go.SetActive(false);
        }

        private void CreateWorkbenchKeyboardButton(string name, string text, float xMin, float xMax,
            bool primary, Action onClick)
        {
            if (_workbenchKeyboardBarRect == null) return;
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(_workbenchKeyboardBarRect, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = new Vector2(xMin, 0f);
            rect.anchorMax = new Vector2(xMax, 1f);
            rect.offsetMin = new Vector2(4f, 10f);
            rect.offsetMax = new Vector2(-4f, -10f);
            var image = go.GetComponent<Image>();
            image.sprite = UiSprites.RoundedRect(18, 2);
            image.type = Image.Type.Sliced;
            image.raycastTarget = false;
            var normal = primary
                ? new Color(0.20f, 0.48f, 0.82f, 1f)
                : new Color(1f, 1f, 1f, 0.10f);
            var pressed = primary
                ? new Color(0.16f, 0.39f, 0.68f, 1f)
                : new Color(1f, 1f, 1f, 0.20f);
            image.color = normal;
            var label = CreateLabel(rect, text, primary ? 26 : 24, _workbenchFont(),
                Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            label.alignment = TextAnchor.MiddleCenter;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.verticalOverflow = VerticalWrapMode.Truncate;
            label.raycastTarget = false;
            var button = go.AddComponent<StoryWorkbenchKeyboardButton>();
            button.Configure(image, normal, pressed, onClick);
        }

        private void UpdateWorkbenchToolbarVisual()
        {
            if (_workbenchKeyboardBar == null) return;
            var show = _workbenchOpen && _workbenchToolbarInput != null
                && !(_workbenchTextRoot != null && _workbenchTextRoot.activeSelf)
                && !WorkbenchSheetOpenForTest && !WorkbenchConfirmOpenForTest;
            if (!show)
            {
                if (_workbenchKeyboardBar.activeSelf) _workbenchKeyboardBar.SetActive(false);
                if (_workbenchKeyboardHitArea != null) _workbenchKeyboardHitArea.gameObject.SetActive(false);
                return;
            }
            var keyboardPx = WorkbenchKeyboardHeightPixels();
            var rootRect = _workbenchRoot != null ? (RectTransform)_workbenchRoot.transform : null;
            var rootH = rootRect != null ? rootRect.rect.height : 0f;
            var keyboardCanvas = keyboardPx > 1f && Screen.height > 0 && rootH > 0f
                ? keyboardPx * (rootH / Screen.height) : 0f;
            float safeBottom;
            float safeTop;
            ComputeWorkbenchInsets(out safeTop, out safeBottom);
            var baseY = keyboardCanvas > 1f
                ? keyboardCanvas + 8f
                : WbBottomBarHeight + safeBottom + 8f;
            var wasActive = _workbenchKeyboardBar.activeSelf;
            _workbenchKeyboardBarRect.offsetMin = new Vector2(16f, baseY);
            _workbenchKeyboardBarRect.offsetMax = new Vector2(-16f, baseY + WbKeyboardBarHeight);
            if (!wasActive) _workbenchKeyboardBar.SetActive(true);
            _workbenchKeyboardBar.transform.SetAsLastSibling();
            EnsureWorkbenchKeyboardHitArea(_workbenchToolbarInput);
            if (!wasActive || Mathf.Abs(_workbenchLastToolbarLoggedY - baseY) > 1f)
            {
                _workbenchLastToolbarLoggedY = baseY;
                Debug.Log("CI_WORKBENCH_KB show px=" + keyboardPx.ToString("F0")
                    + " canvas=" + keyboardCanvas.ToString("F0") + " y=" + baseY.ToString("F0")
                    + " rootH=" + rootH.ToString("F0") + " screen=" + Screen.width + "x" + Screen.height);
            }
        }

        private void EnsureWorkbenchKeyboardHitArea(InputField target)
        {
            if (target == null || _workbenchKeyboardBarRect == null) return;
            if (_workbenchKeyboardHitArea == null
                || _workbenchKeyboardHitArea.transform.parent != target.transform)
            {
                if (_workbenchKeyboardHitArea != null)
                {
                    DestroyObject(_workbenchKeyboardHitArea.gameObject);
                    _workbenchKeyboardHitArea = null;
                }
                var go = new GameObject("WbKeyboardHitArea", typeof(RectTransform), typeof(Canvas),
                    typeof(GraphicRaycaster), typeof(Image));
                go.transform.SetParent(target.transform, false);
                var canvas = go.GetComponent<Canvas>();
                canvas.overrideSorting = true;
                canvas.sortingOrder = 1000;
                var image = go.GetComponent<Image>();
                image.color = new Color(0f, 0f, 0f, 0.001f);
                image.raycastTarget = true;
                var hit = go.AddComponent<StoryWorkbenchKeyboardHitArea>();
                hit.OnClick = OnWorkbenchKeyboardHitAreaClick;
                _workbenchKeyboardHitArea = hit;
            }
            var rect = (RectTransform)_workbenchKeyboardHitArea.transform;
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(_workbenchKeyboardBarRect.rect.width, WbKeyboardBarHeight);
            rect.position = _workbenchKeyboardBarRect.TransformPoint(_workbenchKeyboardBarRect.rect.center);
            rect.SetAsLastSibling();
            if (!_workbenchKeyboardHitArea.gameObject.activeSelf)
            {
                _workbenchKeyboardHitArea.gameObject.SetActive(true);
            }
        }

        private void OnWorkbenchKeyboardHitAreaClick(PointerEventData eventData)
        {
            if (_workbenchKeyboardBar == null || !_workbenchKeyboardBar.activeSelf) return;
            var names = new[] { "WbKbQuote", "WbKbCopy", "WbKbCut", "WbKbPaste", "WbKbDone" };
            for (var i = 0; i < names.Length; i++)
            {
                var button = FindWorkbenchKeyboardButton(names[i]);
                if (button == null) continue;
                var rect = (RectTransform)button.transform;
                if (RectTransformUtility.RectangleContainsScreenPoint(rect, eventData.position,
                        eventData.pressEventCamera))
                {
                    button.InvokeForTest();
                    return;
                }
            }
        }

        private float WorkbenchKeyboardHeightPixels()
        {
            if (_workbenchTestImeHeight >= 0f) return _workbenchTestImeHeight;
            var now = Time.unscaledTime;
            var wanted = TouchScreenKeyboard.visible || _workbenchImeHeightPx > 0.5f
                || _workbenchToolbarInput != null;
            if (now >= _workbenchNextImeProbeAt && wanted)
            {
                _workbenchNextImeProbeAt = now + 0.12f;
                var px = AndroidImeHeightPixels();
                if (px < 0f)
                {
                    var area = TouchScreenKeyboard.area;
                    px = area.height > 1f ? area.height : 0f;
                }
                _workbenchImeHeightPx = px > 0.5f ? px : 0f;
            }
            return _workbenchImeHeightPx > 0.5f ? _workbenchImeHeightPx : 0f;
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
                        using (var imeInsets = insets.Call<AndroidJavaObject>("getInsets", imeType))
                        {
                            if (imeInsets == null) return 0f;
                            var imeBottom = imeInsets.Get<int>("bottom");
                            var navType = type.CallStatic<int>("navigationBars");
                            using (var navInsets = insets.Call<AndroidJavaObject>("getInsets", navType))
                            {
                                if (navInsets != null) imeBottom += navInsets.Get<int>("bottom");
                            }
                            return imeBottom;
                        }
                    }
                }
            }
            catch (Exception)
            {
                return -1f;
            }
#else
            return -1f;
#endif
        }

        private void AddWorkbenchOutline(Button button, Color labelColor, Color borderColor)
        {
            if (button == null) return;
            var outline = button.gameObject.AddComponent<Outline>();
            outline.effectColor = borderColor;
            outline.effectDistance = new Vector2(1.6f, -1.6f);
            var label = button.GetComponentInChildren<Text>(true);
            if (label != null) label.color = labelColor;
        }

        private void StyleWorkbenchNeutral(Button button)
        {
            AddWorkbenchOutline(button, new Color(0.82f, 0.89f, 0.98f, 1f), new Color(0.34f, 0.44f, 0.60f, 0.95f));
        }

        private void ComputeWorkbenchInsets(out float safeTop, out float safeBottom)
        {
            safeTop = 0f;
            safeBottom = 0f;
            if (_workbenchRoot == null) return;
            var rootRect = (RectTransform)_workbenchRoot.transform;
            if (rootRect.rect.height <= 0f || Screen.height <= 0) return;
            var safe = Screen.safeArea;
            var scale = rootRect.rect.height / Screen.height;
            safeTop = Mathf.Max(0f, (Screen.height - safe.yMax)) * scale;
            safeBottom = Mathf.Max(0f, safe.yMin) * scale;
        }

        private void RebuildWorkbenchCards(bool preserveScroll)
        {
            if (_workbenchRoot == null || _workbenchContent == null || _workbenchDraft == null) return;
            var scroll = preserveScroll && _workbenchScroll != null
                ? _workbenchScroll.verticalNormalizedPosition : 1f;
            if (_workbenchKeyboardHitArea != null)
            {
                DestroyObject(_workbenchKeyboardHitArea.gameObject);
                _workbenchKeyboardHitArea = null;
            }
            _workbenchInputSelections.Clear();
            ResetWorkbenchInputFollowState();
            for (var i = _workbenchContent.childCount - 1; i >= 0; i--)
            {
                DestroyObject(_workbenchContent.GetChild(i).gameObject);
            }
            _workbenchCardTops.Clear();
            _workbenchNodeRects.Clear();
            _workbenchNodeHeights.Clear();
            _workbenchEndingRects.Clear();
            _workbenchEndingTops.Clear();
            _workbenchEndingHeights.Clear();
            _workbenchChoiceBands.Clear();
            _workbenchDragLine = null;
            _workbenchDragHighlightImage = null;
            _workbenchDragHighlightGo = null;
            _workbenchTitleInput = null;
            _workbenchGoodAtValue = null;
            _workbenchTextInputs.Clear();
            _workbenchToolbarInput = null;
            UpdateWorkbenchToolbarVisual();

            var y = 16f;
            y = BuildWorkbenchChapterCard(y);
            for (var i = 0; i < _workbenchDraft.Nodes.Count; i++)
            {
                y = BuildWorkbenchNodeCard(i, y);
            }
            y += 10f;
            var endingsTitle = WbStretchLabel(_workbenchContent, "WbEndingsTitle", "结局", 26,
                _workbenchFont(), y, 52f, 24f, 24f);
            endingsTitle.color = new Color(0.75f, 0.84f, 0.98f, 1f);
            y += 52f + 10f;
            for (var i = 0; i < _workbenchDraft.Endings.Count; i++)
            {
                y = BuildWorkbenchEndingCard(i, y);
            }
            y += 40f;
            _workbenchContent.sizeDelta = new Vector2(0f, y);
            Canvas.ForceUpdateCanvases();
            if (_workbenchScroll != null)
            {
                _workbenchScroll.verticalNormalizedPosition = Mathf.Clamp01(scroll);
            }
            RefreshWorkbenchStatus();
            RefreshWorkbenchHeaderInfo();
            RefreshWorkbenchHistoryButtons();
            RefreshVisibleScrollbar(_workbenchScroll);
        }

        private Font _workbenchFont()
        {
            return _menuFont != null ? _menuFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }

        private RectTransform WbCreateCard(RectTransform parent, string name, float y, float height, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.offsetMin = new Vector2(24f, -(y + height));
            rect.offsetMax = new Vector2(-24f, -y);
            var image = go.GetComponent<Image>();
            image.sprite = UiSprites.RoundedRect(24, 2);
            image.type = Image.Type.Sliced;
            image.color = color;
            image.raycastTarget = true;
            return rect;
        }

        private InputField WbInput(RectTransform parent, string name, string value, int fontSize, bool multiline,
            float top, float height, float left, float right, Action<string> onChanged, Action<string> onEnd)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(InputField));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.offsetMin = new Vector2(left, -(top + height));
            rect.offsetMax = new Vector2(-right, -top);
            var image = go.GetComponent<Image>();
            image.sprite = UiSprites.RoundedRect(14, 2);
            image.type = Image.Type.Sliced;
            image.color = new Color(0.12f, 0.14f, 0.19f, 1f);
            image.raycastTarget = true;

            var input = go.GetComponent<InputField>();
            input.targetGraphic = image;
            input.transition = Selectable.Transition.None;
            input.lineType = multiline ? InputField.LineType.MultiLineNewline : InputField.LineType.SingleLine;
            input.contentType = InputField.ContentType.Standard;
            input.characterLimit = 8000;
            input.caretWidth = 2;
            input.customCaretColor = true;
            input.caretColor = new Color(0.85f, 0.92f, 1f, 1f);
            // 使用 Unity 行内输入框（系统键盘保留、不显示原生全屏副本），光标/选区留在原文本框内。
            input.shouldHideMobileInput = true;

            var textGo = new GameObject("Text", typeof(RectTransform), typeof(Text));
            textGo.transform.SetParent(go.transform, false);
            var textRect = (RectTransform)textGo.transform;
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(12f, 6f);
            textRect.offsetMax = new Vector2(-12f, -6f);
            var text = textGo.GetComponent<Text>();
            text.font = _workbenchFont();
            text.fontSize = fontSize;
            text.color = new Color(0.92f, 0.95f, 1f, 1f);
            text.alignment = multiline ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft;
            text.supportRichText = false;
            text.raycastTarget = false;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            input.textComponent = text;

            var placeholderGo = new GameObject("Placeholder", typeof(RectTransform), typeof(Text));
            placeholderGo.transform.SetParent(go.transform, false);
            var placeholderRect = (RectTransform)placeholderGo.transform;
            placeholderRect.anchorMin = Vector2.zero;
            placeholderRect.anchorMax = Vector2.one;
            placeholderRect.offsetMin = new Vector2(12f, 6f);
            placeholderRect.offsetMax = new Vector2(-12f, -6f);
            var placeholder = placeholderGo.GetComponent<Text>();
            placeholder.font = _workbenchFont();
            placeholder.fontSize = fontSize;
            placeholder.color = new Color(0.48f, 0.55f, 0.68f, 1f);
            placeholder.alignment = text.alignment;
            placeholder.supportRichText = false;
            placeholder.raycastTarget = false;
            placeholder.horizontalOverflow = HorizontalWrapMode.Wrap;
            placeholder.verticalOverflow = VerticalWrapMode.Truncate;
            placeholder.text = "请输入…";
            input.placeholder = placeholder;

            input.text = value ?? string.Empty;
            var editKey = name ?? string.Empty;
            input.onValueChanged.AddListener(v => BeforeWorkbenchTextEdit(editKey));
            if (onChanged != null)
            {
                input.onValueChanged.AddListener(v => onChanged(v));
            }
            input.onEndEdit.AddListener(v =>
            {
                EndWorkbenchTextBurst();
                if (onEnd != null) onEnd(v);
                if (string.IsNullOrEmpty(Input.compositionString)) ValidateWorkbenchNow();
            });
            input.onValueChanged.AddListener(v =>
            {
                if (string.IsNullOrEmpty(Input.compositionString)) ScheduleWorkbenchValidation();
            });
            return input;
        }

        private static bool IsWorkbenchSymbolText(string text)
        {
            return text == "✕" || text == "‹" || text == "›" || text == "↑" || text == "↓" || text == "≡";
        }

        private void CenterWorkbenchSymbolLabel(Text label, string text)
        {
            if (label == null || !IsWorkbenchSymbolText(text)) return;
            if (_layout == null) _layout = SettingsLayout.Load();
            label.alignByGeometry = _layout.symbolAlignByGeometry;
            label.rectTransform.anchoredPosition = new Vector2(0f, _layout.symbolTextOffsetY);
        }

        private Button WbButtonAt(RectTransform parent, string name, string text, float x, float top,
            float width, float height, Color color, Font font, Action onClick, string labelName)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.sizeDelta = new Vector2(width, height);
            rect.anchoredPosition = new Vector2(x, -top);
            var image = go.GetComponent<Image>();
            image.sprite = UiSprites.RoundedRect(18, 2);
            image.type = Image.Type.Sliced;
            image.color = color;
            var button = go.GetComponent<Button>();
            button.targetGraphic = image;
            var label = CreateLabel(rect, text, 24, font, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            label.name = labelName ?? "Label";
            label.alignment = TextAnchor.MiddleCenter;
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Truncate;
            CenterWorkbenchSymbolLabel(label, text);
            if (onClick != null) button.onClick.AddListener(() => onClick());
            return button;
        }

        private Button WbButtonRight(RectTransform parent, string name, string text, float xFromRight, float top,
            float width, float height, Color color, Font font, Action onClick)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = new Vector2(1f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(1f, 1f);
            rect.sizeDelta = new Vector2(width, height);
            rect.anchoredPosition = new Vector2(-xFromRight, -top);
            var image = go.GetComponent<Image>();
            image.sprite = UiSprites.RoundedRect(18, 2);
            image.type = Image.Type.Sliced;
            image.color = color;
            var button = go.GetComponent<Button>();
            button.targetGraphic = image;
            var label = CreateLabel(rect, text, 24, font, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            label.alignment = TextAnchor.MiddleCenter;
            CenterWorkbenchSymbolLabel(label, text);
            if (onClick != null) button.onClick.AddListener(() => onClick());
            return button;
        }

        private Button WbStretchButton(RectTransform parent, string name, string text, float top, float height,
            float left, float right, Color color, Font font, Action onClick)
        {
            return WbStretchButton(parent, name, text, top, height, left, right, color, font, onClick,
                TextAnchor.MiddleCenter, 24);
        }

        private Button WbStretchButton(RectTransform parent, string name, string text, float top, float height,
            float left, float right, Color color, Font font, Action onClick,
            TextAnchor alignment, int fontSize)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.offsetMin = new Vector2(left, -(top + height));
            rect.offsetMax = new Vector2(-right, -top);
            var image = go.GetComponent<Image>();
            image.sprite = UiSprites.RoundedRect(18, 2);
            image.type = Image.Type.Sliced;
            image.color = color;
            var button = go.GetComponent<Button>();
            button.targetGraphic = image;
            var label = CreateLabel(rect, text, fontSize, font, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            label.alignment = alignment;
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Truncate;
            label.raycastTarget = false;
            var labelRect = label.rectTransform;
            labelRect.offsetMin = new Vector2(14f, 4f);
            labelRect.offsetMax = new Vector2(-14f, -4f);
            CenterWorkbenchSymbolLabel(label, text);
            if (onClick != null) button.onClick.AddListener(() => onClick());
            return button;
        }

        private Button WbHalfButton(RectTransform parent, string name, string text, float top, float height,
            float left, float right, bool rightHalf, Color color, Font font, Action onClick)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = new Vector2(rightHalf ? 0.5f : 0f, 1f);
            rect.anchorMax = new Vector2(rightHalf ? 1f : 0.5f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.offsetMin = new Vector2(left, -(top + height));
            rect.offsetMax = new Vector2(-right, -top);
            var image = go.GetComponent<Image>();
            image.sprite = UiSprites.RoundedRect(18, 2);
            image.type = Image.Type.Sliced;
            image.color = color;
            var button = go.GetComponent<Button>();
            button.targetGraphic = image;
            var label = CreateLabel(rect, text, 24, font, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            label.alignment = TextAnchor.MiddleCenter;
            CenterWorkbenchSymbolLabel(label, text);
            if (onClick != null) button.onClick.AddListener(() => onClick());
            return button;
        }

        private Text WbStretchLabel(RectTransform parent, string name, string text, int fontSize, Font font,
            float top, float height, float left, float right)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.offsetMin = new Vector2(left, -(top + height));
            rect.offsetMax = new Vector2(-right, -top);
            var label = go.GetComponent<Text>();
            label.font = font != null ? font : _workbenchFont();
            label.fontSize = fontSize;
            label.color = new Color(0.75f, 0.83f, 0.96f, 1f);
            label.alignment = TextAnchor.MiddleLeft;
            label.supportRichText = false;
            label.text = text ?? string.Empty;
            label.raycastTarget = false;
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Truncate;
            return label;
        }

    }
}
