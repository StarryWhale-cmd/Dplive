using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.UI;

namespace DeskPet.Story
{
    public sealed partial class StoryView
    {
        // ------------------------------------------------------------------ 更多
        private void OpenWorkbenchMoreSheet()
        {
            var items = new List<WorkbenchSheetItem>
            {
                new WorkbenchSheetItem { Text = "重新载入", OnClick = RequestReloadWorkbench }
            };
            var activeUser = !string.IsNullOrEmpty(_activeStoryId)
                && _activeStoryId != StoryLibraryConstants.BuiltinId
                ? StoryUserStore.Find(_activeStoryId) : null;
            if (activeUser != null)
            {
                var activeCount = activeUser.Book != null ? Mathf.Max(1, activeUser.Book.Count) : 1;
                items.Add(new WorkbenchSheetItem
                {
                    Text = "删除当前用户故事（共 " + activeCount + " 章）…",
                    OnClick = RequestDeleteActiveUserStory
                });
            }
            ShowWorkbenchSheet("更多", items);
        }

        // ------------------------------------------------------------------ 章节管理
        private sealed class WorkbenchChapterRow
        {
            public string StoryId;
            public string ChapterId;
            public string StoryTitle;
            public string ChapterTitle;
            public string Label;
            public bool IsBuiltin;
            public bool IsSingleUserStory;
            public int ChapterCount;
        }

        private GameObject _workbenchChaptersRoot;
        private RectTransform _workbenchChaptersContent;
        private ScrollRect _workbenchChaptersScroll;
        private readonly List<WorkbenchChapterRow> _workbenchChapterRows = new List<WorkbenchChapterRow>();

        public bool WorkbenchChaptersOpenForTest { get { return _workbenchChaptersRoot != null && _workbenchChaptersRoot.activeSelf; } }
        public int WorkbenchChapterCountForTest { get { return _workbenchChapterRows.Count; } }
        public string WorkbenchChapterRowTextForTest(int index)
        {
            if (index < 0 || index >= _workbenchChapterRows.Count) return string.Empty;
            var r = _workbenchChapterRows[index];
            return r.Label + (IsWorkbenchRowEditing(r) ? " · 编辑中" : string.Empty)
                + (IsWorkbenchRowActive(r) ? " · 当前剧情" : string.Empty);
        }
        public void WorkbenchChapterLoadForTest(int index)
        {
            if (index < 0 || index >= _workbenchChapterRows.Count) return;
            RequestLoadWorkbenchChapter(_workbenchChapterRows[index]);
        }
        public void WorkbenchChapterDeleteForTest(int index)
        {
            if (index < 0 || index >= _workbenchChapterRows.Count) return;
            var row = _workbenchChapterRows[index];
            if (row == null || row.IsBuiltin) return;
            RequestDeleteUserStory(row.StoryId, row.StoryTitle, row.ChapterCount);
        }
        public void CloseWorkbenchChaptersForTest() { CloseWorkbenchChapters(); }
        public void WorkbenchChaptersNewForTest()
        {
            CloseWorkbenchChapters();
            RequestNewWorkbenchDraft();
        }

        private void OpenWorkbenchChapters()
        {
            if (!_workbenchOpen) return;
            EnsureWorkbenchChaptersRoot();
            if (_workbenchChaptersRoot == null) return;
            _workbenchChaptersRoot.SetActive(true);
            _workbenchChaptersRoot.transform.SetAsLastSibling();
            RebuildWorkbenchChapters();
            Debug.Log("CI_WORKBENCH chapters open count=" + _workbenchChapterRows.Count);
        }

        private void CloseWorkbenchChapters()
        {
            if (_workbenchChaptersRoot != null) _workbenchChaptersRoot.SetActive(false);
        }

        private void EnsureWorkbenchChaptersRoot()
        {
            if (_workbenchChaptersRoot != null || _workbenchRoot == null) return;
            var font = _workbenchFont();
            _workbenchChaptersRoot = new GameObject("WbChapters", typeof(RectTransform), typeof(Image));
            _workbenchChaptersRoot.transform.SetParent(_workbenchRoot.transform, false);
            var rootRect = (RectTransform)_workbenchChaptersRoot.transform;
            rootRect.anchorMin = Vector2.zero;
            rootRect.anchorMax = Vector2.one;
            rootRect.offsetMin = Vector2.zero;
            rootRect.offsetMax = Vector2.zero;
            var dim = _workbenchChaptersRoot.GetComponent<Image>();
            dim.color = new Color(0.02f, 0.03f, 0.05f, 0.82f);
            dim.raycastTarget = true;

            var panel = new GameObject("Panel", typeof(RectTransform), typeof(Image));
            panel.transform.SetParent(_workbenchChaptersRoot.transform, false);
            var panelRect = (RectTransform)panel.transform;
            panelRect.anchorMin = Vector2.zero;
            panelRect.anchorMax = Vector2.one;
            panelRect.offsetMin = new Vector2(20f, 20f);
            panelRect.offsetMax = new Vector2(-20f, -20f);
            var panelImage = panel.GetComponent<Image>();
            panelImage.sprite = UiSprites.RoundedRect(26, 2);
            panelImage.type = Image.Type.Sliced;
            panelImage.color = new Color(0.075f, 0.09f, 0.13f, 0.99f);
            panelImage.raycastTarget = true;

            var title = CreateLabel(panelRect, "章节管理", 32, font, new Vector2(0f, 1f),
                new Vector2(0f, 1f), new Vector2(400f, 52f), new Vector2(28f, -16f));
            title.color = new Color(0.93f, 0.96f, 1f, 1f);
            WbNeutralButtonRight(panelRect, "WbChapterClose", "✕", 20f, 10f, 70f, 66f,
                CloseWorkbenchChapters, 26);
            WbNeutralButtonRight(panelRect, "WbChapterNew", "＋ 新建空白", 100f, 10f, 180f, 66f,
                () => { CloseWorkbenchChapters(); RequestNewWorkbenchDraft(); }, 21);
            var hint = WbStretchLabel(panelRect, "WbChapterPanelHint",
                "删除用户故事会删除其全部章节；内置章节不可删除。\n内置章节载入为副本；单章自定义可原地编辑；多章自定义载入为副本（不拆书）。",
                17, font, 74f, 58f, 28f, 28f);
            hint.color = new Color(0.62f, 0.70f, 0.84f, 1f);

            var scrollGo = new GameObject("Scroll", typeof(RectTransform), typeof(ScrollRect));
            scrollGo.transform.SetParent(panelRect, false);
            var scrollRect = (RectTransform)scrollGo.transform;
            scrollRect.anchorMin = Vector2.zero;
            scrollRect.anchorMax = Vector2.one;
            scrollRect.offsetMin = new Vector2(14f, 16f);
            scrollRect.offsetMax = new Vector2(-14f, -142f);
            _workbenchChaptersScroll = scrollGo.GetComponent<ScrollRect>();
            _workbenchChaptersScroll.horizontal = false;
            _workbenchChaptersScroll.vertical = true;
            _workbenchChaptersScroll.movementType = ScrollRect.MovementType.Clamped;
            _workbenchChaptersScroll.scrollSensitivity = 48f;

            var viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(Image), typeof(RectMask2D));
            viewportGo.transform.SetParent(scrollGo.transform, false);
            var viewportRect = (RectTransform)viewportGo.transform;
            viewportRect.anchorMin = Vector2.zero;
            viewportRect.anchorMax = Vector2.one;
            viewportRect.offsetMin = Vector2.zero;
            viewportRect.offsetMax = new Vector2(-44f, 0f);
            var viewportImage = viewportGo.GetComponent<Image>();
            viewportImage.color = new Color(0f, 0f, 0f, 0.001f);
            viewportImage.raycastTarget = true;

            var contentGo = new GameObject("Content", typeof(RectTransform));
            contentGo.transform.SetParent(viewportGo.transform, false);
            _workbenchChaptersContent = (RectTransform)contentGo.transform;
            _workbenchChaptersContent.anchorMin = new Vector2(0f, 1f);
            _workbenchChaptersContent.anchorMax = new Vector2(1f, 1f);
            _workbenchChaptersContent.pivot = new Vector2(0.5f, 1f);
            _workbenchChaptersContent.anchoredPosition = Vector2.zero;
            _workbenchChaptersContent.sizeDelta = new Vector2(0f, 0f);
            _workbenchChaptersScroll.viewport = viewportRect;
            _workbenchChaptersScroll.content = _workbenchChaptersContent;
            CreateVerticalScrollbar(_workbenchChaptersScroll, scrollRect, 30f, 5f, 4f, 4f);
            _workbenchChaptersRoot.SetActive(false);
        }

        private void RebuildWorkbenchChapters()
        {
            if (_workbenchChaptersContent == null) return;
            for (var i = _workbenchChaptersContent.childCount - 1; i >= 0; i--)
            {
                DestroyObject(_workbenchChaptersContent.GetChild(i).gameObject);
            }
            _workbenchChapterRows.Clear();
            var users = StoryUserStore.LoadAll();
            var library = StoryLibrary.Build(_builtinBook, users);
            for (var i = 0; i < library.Chapters.Count; i++)
            {
                var chapterRef = library.Chapters[i];
                if (chapterRef == null || chapterRef.Chapter == null) continue;
                var story = library.FindStory(chapterRef.StoryId);
                var count = chapterRef.IsBuiltin ? 0 : (story != null && story.Book != null ? story.Book.Count : 1);
                var single = !chapterRef.IsBuiltin && count == 1;
                var row = new WorkbenchChapterRow
                {
                    StoryId = chapterRef.StoryId,
                    ChapterId = chapterRef.ChapterId,
                    StoryTitle = chapterRef.StoryTitle,
                    ChapterTitle = chapterRef.Chapter.Title,
                    IsBuiltin = chapterRef.IsBuiltin,
                    IsSingleUserStory = single,
                    ChapterCount = count,
                    Label = chapterRef.IsBuiltin
                        ? "内置 · " + chapterRef.Chapter.Title
                        : (single
                            ? "自定义 · " + chapterRef.Chapter.Title
                            : "自定义 · " + chapterRef.StoryTitle + " / " + chapterRef.Chapter.Title + "（多章·副本）")
                };
                _workbenchChapterRows.Add(row);
            }
            var y = 8f;
            for (var i = 0; i < _workbenchChapterRows.Count; i++)
            {
                var row = _workbenchChapterRows[i];
                var text = WorkbenchChapterRowTextForTest(i);
                var editing = IsWorkbenchRowEditing(row);
                var active = IsWorkbenchRowActive(row);
                var rowGo = new GameObject("WbChapterRow_" + i, typeof(RectTransform), typeof(Image));
                rowGo.transform.SetParent(_workbenchChaptersContent, false);
                var rowRect = (RectTransform)rowGo.transform;
                rowRect.anchorMin = new Vector2(0f, 1f);
                rowRect.anchorMax = new Vector2(1f, 1f);
                rowRect.pivot = new Vector2(0.5f, 1f);
                rowRect.offsetMin = new Vector2(6f, -(y + 86f));
                rowRect.offsetMax = new Vector2(-6f, -y);
                var rowImage = rowGo.GetComponent<Image>();
                rowImage.sprite = UiSprites.RoundedRect(16, 2);
                rowImage.type = Image.Type.Sliced;
                rowImage.color = editing ? new Color(0.16f, 0.23f, 0.36f, 0.98f) : new Color(1f, 1f, 1f, 0.07f);
                rowImage.raycastTarget = true;
                var load = WbStretchButton(rowRect, "WbChapterLoad_" + i, text, 8f, 70f, 10f, row.IsBuiltin ? 12f : 134f,
                    editing ? new Color(0.20f, 0.28f, 0.42f, 0.96f) : new Color(1f, 1f, 1f, 0.08f),
                    _workbenchFont(), () => RequestLoadWorkbenchChapter(row), TextAnchor.MiddleLeft, 21);
                if (!row.IsBuiltin)
                {
                    WbNeutralButtonRight(rowRect, "WbChapterDelete_" + i, "删除故事", 10f, 8f, 112f, 70f,
                        () => RequestDeleteUserStory(row.StoryId, row.StoryTitle, row.ChapterCount), 21);
                }
                if (active) rowImage.color = new Color(0.12f, 0.18f, 0.28f, 0.98f);
                y += 94f;
            }
            _workbenchChaptersContent.sizeDelta = new Vector2(0f, y + 8f);
            Canvas.ForceUpdateCanvases();
            RefreshVisibleScrollbar(_workbenchChaptersScroll);
            if (_workbenchChaptersScroll != null)
            {
                _workbenchChaptersScroll.verticalNormalizedPosition = 1f;
            }
        }

        private bool IsWorkbenchRowEditing(WorkbenchChapterRow row)
        {
            if (row == null) return false;
            if (_workbenchCopy)
            {
                return _workbenchCopySourceStoryId == row.StoryId
                    && _workbenchCopySourceChapterId == row.ChapterId;
            }
            return !string.IsNullOrEmpty(_workbenchSourceStoryId)
                && _workbenchSourceStoryId == row.StoryId && _workbenchSourceChapterId == row.ChapterId;
        }

        private bool IsWorkbenchRowActive(WorkbenchChapterRow row)
        {
            return row != null && _activeStoryId == row.StoryId && _chapterId == row.ChapterId;
        }

        private void RequestLoadWorkbenchChapter(WorkbenchChapterRow row)
        {
            if (row == null) return;
            if (_workbenchDirty)
            {
                ShowWorkbenchConfirm("切换章节", "当前有未保存的改动。\n确定放弃并载入「" + row.ChapterTitle + "」？",
                    "放弃并载入", () => ApplyLoadWorkbenchChapter(row));
                return;
            }
            ApplyLoadWorkbenchChapter(row);
        }

        private void ApplyLoadWorkbenchChapter(WorkbenchChapterRow row)
        {
            if (row == null) return;
            var library = StoryLibrary.Build(_builtinBook, StoryUserStore.LoadAll());
            var chapterRef = library.FindChapter(row.StoryId, row.ChapterId)
                ?? library.FindChapterAnyStory(row.ChapterId);
            if (chapterRef == null || chapterRef.Chapter == null)
            {
                _workbenchToastMessage = "载入失败：章节不存在";
                _workbenchToastUntil = Time.unscaledTime + 2.5f;
                RefreshWorkbenchStatus();
                return;
            }
            var chapter = chapterRef.Chapter;
            var single = !chapterRef.IsBuiltin && row.IsSingleUserStory;
            var draft = StoryDraftConverter.FromChapter(chapter);
            _workbenchCopy = !single;
            _workbenchFromBuiltin = chapterRef.IsBuiltin;
            _workbenchIsNewDraft = false;
            _workbenchSourceStoryId = single ? chapterRef.StoryId : string.Empty;
            _workbenchSourceChapterId = single ? chapterRef.ChapterId : string.Empty;
            _workbenchCopySourceStoryId = single ? string.Empty : chapterRef.StoryId;
            _workbenchCopySourceChapterId = single ? string.Empty : chapterRef.ChapterId;
            _workbenchSourceTitle = chapterRef.IsBuiltin
                ? chapter.Title
                : (single ? chapter.Title : chapterRef.StoryTitle + " · " + chapter.Title);
            if (!single) draft.Title = CopyTitle(draft.Title);
            else if (string.IsNullOrEmpty(draft.Title)) draft.Title = chapterRef.StoryTitle;
            _workbenchSavedStoryId = string.Empty;
            _workbenchSavedChapterId = string.Empty;
            _workbenchSavedThisSession = false;
            _workbenchDraft = draft;
            _workbenchInitialDraft = CloneWorkbenchDraft(draft);
            _workbenchDirty = false;
            _workbenchExpanded.Clear();
            _workbenchEndingExpanded.Clear();
            _workbenchToastMessage = string.Empty;
            CloseWorkbenchConfirm();
            CloseWorkbenchSheet();
            CloseWorkbenchChapters();
            CloseWorkbenchTextPage();
            CloseWorkbenchPageViewer();
            _workbenchPageReflowPending = false;
            ClearWorkbenchHistory();
            RebuildWorkbenchCards(false);
            ValidateWorkbenchNow();
            Debug.Log("CI_WORKBENCH loadChapter story=" + chapterRef.StoryId + " chapter=" + chapterRef.ChapterId
                + " single=" + single);
        }

        private void RequestDeleteActiveUserStory()
        {
            if (string.IsNullOrEmpty(_activeStoryId) || _activeStoryId == StoryLibraryConstants.BuiltinId) return;
            var user = StoryUserStore.Find(_activeStoryId);
            if (user == null) return;
            var count = user.Book != null ? user.Book.Count : 1;
            RequestDeleteUserStory(_activeStoryId, user.Title, count);
        }

        private void RequestDeleteUserStory(string storyId, string title, int chapterCount)
        {
            if (string.IsNullOrEmpty(storyId) || storyId == StoryLibraryConstants.BuiltinId) return;
            var count = Mathf.Max(1, chapterCount);
            ShowWorkbenchConfirm("删除用户故事",
                "确定删除用户故事《" + (title ?? storyId) + "》？共 " + count + " 章。\n"
                + "将删除整个用户故事及全部章节的进度、自定义背景；图片库图片保留；不可恢复。",
                "删除用户故事", () => ConfirmDeleteUserStory(storyId));
        }

        private void ConfirmDeleteUserStory(string storyId)
        {
            if (string.IsNullOrEmpty(storyId) || storyId == StoryLibraryConstants.BuiltinId) return;
            var wasEditing = (!string.IsNullOrEmpty(_workbenchSourceStoryId) && _workbenchSourceStoryId == storyId)
                || _workbenchSavedStoryId == storyId;
            var wasActive = _activeStoryId == storyId;
            if (!StoryUserStore.Delete(storyId))
            {
                _workbenchToastMessage = "删除失败：无法写入用户故事";
                _workbenchToastUntil = Time.unscaledTime + 3f;
                RefreshWorkbenchStatus();
                return;
            }
            ReloadLibraryKeepPlayback();
            if (wasEditing && _workbenchOpen)
            {
                _workbenchSourceStoryId = string.Empty;
                _workbenchSourceChapterId = string.Empty;
                _workbenchCopySourceStoryId = string.Empty;
                _workbenchCopySourceChapterId = string.Empty;
                _workbenchSavedStoryId = string.Empty;
                _workbenchSavedChapterId = string.Empty;
                _workbenchSavedThisSession = false;
                _workbenchCopy = true;
                _workbenchFromBuiltin = false;
                _workbenchIsNewDraft = true;
                _workbenchSourceTitle = string.Empty;
                _workbenchDirty = true;
                _workbenchInitialDraft = CloneWorkbenchDraft(_workbenchDraft);
                ClearWorkbenchHistory();
                RebuildWorkbenchCards(true);
                ValidateWorkbenchNow();
            }
            if (wasActive)
            {
                var fallback = _library != null
                    ? (_library.FindChapter(StoryLibraryConstants.BuiltinId, "evening") ?? _library.FirstChapter)
                    : null;
                if (fallback != null)
                {
                    PlayerPrefs.SetString(StoryFlow.StoryKey, fallback.StoryId);
                    PlayerPrefs.SetString(StoryFlow.ChapterKey, fallback.ChapterId);
                    PlayerPrefs.Save();
                    _chapterIndex = Mathf.Max(0, _library.IndexOf(fallback.StoryId, fallback.ChapterId));
                    StartChapter(fallback, 0, null, false);
                    RefreshMenuLabels();
                }
            }
            if (workbenchChaptersOpenSafe()) RebuildWorkbenchChapters();
            Debug.Log("CI_WORKBENCH delete story=" + storyId + " wasEditing=" + wasEditing + " wasActive=" + wasActive);
        }

        private bool workbenchChaptersOpenSafe()
        {
            return _workbenchChaptersRoot != null && _workbenchChaptersRoot.activeSelf;
        }

        // ------------------------------------------------------------------ 粘贴导入 / 原文
        private GameObject _workbenchTextRoot;
        private InputField _workbenchTextInput;
        private Text _workbenchTextStatus;
        private Text _workbenchTextTitle;
        private Text _workbenchTextFormatLabel;
        private bool _workbenchTextSourceMode;
        private string _workbenchTextFormat = "md";
        private string _workbenchTextBaseline = string.Empty;
        private bool _workbenchClipboardTestFail;

        public bool WorkbenchTextPageOpenForTest { get { return _workbenchTextRoot != null && _workbenchTextRoot.activeSelf; } }
        public bool WorkbenchTextDirtyForTest { get { return WorkbenchTextHasUnsavedEdits(); } }
        public string WorkbenchTextStatusForTest { get { return _workbenchTextStatus != null ? _workbenchTextStatus.text : string.Empty; } }
        public string WorkbenchTextValueForTest { get { return _workbenchTextInput != null ? _workbenchTextInput.text : string.Empty; } }
        public string WorkbenchTextFormatForTest { get { return _workbenchTextFormat; } }
        public void SetWorkbenchTextValueForTest(string text)
        {
            if (_workbenchTextInput != null) _workbenchTextInput.text = text ?? string.Empty;
        }
        public void SetWorkbenchClipboardFailForTest(bool fail) { _workbenchClipboardTestFail = fail; }
        public void WorkbenchTextFillForTest() { FillWorkbenchTextFromDraft(); }
        public void WorkbenchTextPasteForTest() { PasteWorkbenchTextFromClipboard(); }
        public void WorkbenchTextCopyForTest() { CopyWorkbenchTextDraft(); }
        public void WorkbenchTextToggleFormatForTest() { ToggleWorkbenchTextFormat(); }
        public void WorkbenchTextParseForTest() { ParseAndLoadWorkbenchText(); }
        public void OpenWorkbenchTextForTest(bool source) { OpenWorkbenchText(source); }
        public void RequestCloseWorkbenchTextPageForTest() { RequestCloseWorkbenchTextPage(); }

        private void RequestOpenWorkbenchText(bool source)
        {
            if (!_workbenchOpen) return;
            if (_workbenchDirty)
            {
                ShowWorkbenchConfirm(source ? "原文" : "粘贴导入",
                    "当前有未保存的改动。\n继续打开文本页？", "继续", () => OpenWorkbenchText(source));
                return;
            }
            OpenWorkbenchText(source);
        }

        private void OpenWorkbenchText(bool source)
        {
            if (!_workbenchOpen) return;
            CloseWorkbenchConfirm();
            CloseWorkbenchSheet();
            EnsureWorkbenchTextRoot();
            if (_workbenchTextRoot == null) return;
            _workbenchTextSourceMode = source;
            _workbenchTextFormat = "md";
            if (_workbenchTextTitle != null) _workbenchTextTitle.text = source ? "原文" : "粘贴导入";
            if (_workbenchTextFormatLabel != null) _workbenchTextFormatLabel.text = "格式：md";
            if (_workbenchTextInput != null)
            {
                _workbenchTextInput.text = source ? BuildWorkbenchTextFromDraft("md") : string.Empty;
                _workbenchTextBaseline = _workbenchTextInput.text ?? string.Empty;
            }
            SetWorkbenchTextStatus(source
                ? "当前草稿已填入；可切换 md/json、修改后点「解析并载入」。"
                : "粘贴 JSON 或剧本（自动识别）后点「解析并载入」。", false);
            _workbenchTextRoot.SetActive(true);
            _workbenchTextRoot.transform.SetAsLastSibling();
        }

        private bool WorkbenchTextHasUnsavedEdits()
        {
            if (_workbenchTextRoot == null || !_workbenchTextRoot.activeSelf || _workbenchTextInput == null)
            {
                return false;
            }
            return !string.Equals(_workbenchTextInput.text ?? string.Empty,
                _workbenchTextBaseline ?? string.Empty, StringComparison.Ordinal);
        }

        private void RequestCloseWorkbenchTextPage()
        {
            if (!WorkbenchTextPageOpenForTest) return;
            if (WorkbenchTextHasUnsavedEdits())
            {
                ShowWorkbenchConfirm("未解析文本", "有未解析文本，丢弃并关闭？", "丢弃并关闭", CloseWorkbenchTextPage);
                return;
            }
            CloseWorkbenchTextPage();
        }

        private void CloseWorkbenchTextPage()
        {
            if (_workbenchTextRoot != null) _workbenchTextRoot.SetActive(false);
            _workbenchTextBaseline = string.Empty;
        }

        private void EnsureWorkbenchTextRoot()
        {
            if (_workbenchTextRoot != null || _workbenchRoot == null) return;
            var font = _workbenchFont();
            _workbenchTextRoot = new GameObject("WbTextPage", typeof(RectTransform), typeof(Image));
            _workbenchTextRoot.transform.SetParent(_workbenchRoot.transform, false);
            var rootRect = (RectTransform)_workbenchTextRoot.transform;
            rootRect.anchorMin = Vector2.zero;
            rootRect.anchorMax = Vector2.one;
            rootRect.offsetMin = Vector2.zero;
            rootRect.offsetMax = Vector2.zero;
            var bg = _workbenchTextRoot.GetComponent<Image>();
            bg.color = new Color(0.045f, 0.055f, 0.075f, 1f);
            bg.raycastTarget = true;

            _workbenchTextTitle = CreateLabel(rootRect, "粘贴导入", 32, font, new Vector2(0f, 1f),
                new Vector2(0f, 1f), new Vector2(400f, 52f), new Vector2(28f, -16f));
            _workbenchTextTitle.color = new Color(0.94f, 0.97f, 1f, 1f);
            WbNeutralButtonRight(rootRect, "WbTextClose", "✕", 20f, 12f, 76f, 70f,
                RequestCloseWorkbenchTextPage, 26);

            var fmt = WbNeutralButtonAt(rootRect, "WbTextFormat", "格式：md", 24f, 94f, 160f, 64f,
                ToggleWorkbenchTextFormat, 21);
            _workbenchTextFormatLabel = fmt.GetComponentInChildren<Text>(true);
            WbNeutralButtonAt(rootRect, "WbTextPaste", "从剪贴板粘贴", 194f, 94f, 190f, 64f,
                PasteWorkbenchTextFromClipboard, 21);
            WbNeutralButtonAt(rootRect, "WbTextFill", "当前草稿", 394f, 94f, 150f, 64f,
                FillWorkbenchTextFromDraft, 21);
            WbNeutralButtonAt(rootRect, "WbTextCopy", "复制当前草稿", 24f, 168f, 190f, 64f,
                CopyWorkbenchTextDraft, 21);
            var parse = WbNeutralButtonAt(rootRect, "WbTextParse", "解析并载入", 224f, 168f, 170f, 64f,
                ParseAndLoadWorkbenchText, 21);
            AddWorkbenchOutline(parse, new Color(0.86f, 0.92f, 1f, 1f), new Color(0.40f, 0.58f, 0.86f, 1f));

            _workbenchTextStatus = WbStretchLabel(rootRect, "WbTextStatus", string.Empty, 20, font,
                242f, 80f, 24f, 24f);
            _workbenchTextStatus.alignment = TextAnchor.UpperLeft;
            _workbenchTextStatus.horizontalOverflow = HorizontalWrapMode.Wrap;
            _workbenchTextStatus.verticalOverflow = VerticalWrapMode.Overflow;

            _workbenchTextInput = WbInput(rootRect, "WbTextInput", string.Empty, 22, true,
                330f, 1000f, 24f, 24f, null, null);
            if (_workbenchTextInput != null)
            {
                _workbenchTextInput.shouldHideMobileInput = false;
                var rect = (RectTransform)_workbenchTextInput.transform;
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.pivot = new Vector2(0.5f, 0.5f);
                rect.offsetMin = new Vector2(24f, 24f);
                rect.offsetMax = new Vector2(-24f, -330f);
            }
            _workbenchTextRoot.SetActive(false);
        }

        private void SetWorkbenchTextStatus(string message, bool error)
        {
            if (_workbenchTextStatus == null) return;
            _workbenchTextStatus.text = message ?? string.Empty;
            _workbenchTextStatus.color = error
                ? new Color(0.96f, 0.52f, 0.46f, 1f)
                : new Color(0.68f, 0.82f, 0.96f, 1f);
        }

        private void ToggleWorkbenchTextFormat()
        {
            _workbenchTextFormat = _workbenchTextFormat == "md" ? "json" : "md";
            if (_workbenchTextFormatLabel != null) _workbenchTextFormatLabel.text = "格式：" + _workbenchTextFormat;
            if (_workbenchTextSourceMode)
            {
                FillWorkbenchTextFromDraft();
            }
        }

        private void FillWorkbenchTextFromDraft()
        {
            if (_workbenchDraft == null) return;
            if (_workbenchTextInput != null)
            {
                _workbenchTextInput.text = BuildWorkbenchTextFromDraft(_workbenchTextFormat);
                _workbenchTextBaseline = _workbenchTextInput.text ?? string.Empty;
            }
            SetWorkbenchTextStatus("已填入当前草稿（" + _workbenchTextFormat + "）。", false);
        }

        private string BuildWorkbenchTextFromDraft(string format)
        {
            if (_workbenchDraft == null) return string.Empty;
            var chapter = StoryDraftConverter.BuildChapter(_workbenchDraft);
            return string.Equals(format, "json", StringComparison.Ordinal)
                ? StoryJson.SerializeChapter(chapter)
                : StoryDsl.ToDsl(chapter);
        }

        private void CopyWorkbenchTextDraft()
        {
            var text = BuildWorkbenchTextFromDraft(_workbenchTextFormat);
            string error;
            if (!WriteClipboardText(text, out error))
            {
                SetWorkbenchTextStatus("复制失败：" + (string.IsNullOrEmpty(error) ? "剪贴板不可用" : error)
                    + "（可长按文本框手动复制）", true);
                return;
            }
            SetWorkbenchTextStatus("已复制当前草稿（" + _workbenchTextFormat + "）。", false);
        }

        private void PasteWorkbenchTextFromClipboard()
        {
            string text, error;
            if (!ReadClipboardText(out text, out error))
            {
                SetWorkbenchTextStatus("读取剪贴板失败：" + (string.IsNullOrEmpty(error) ? "不可用" : error)
                    + "（请长按文本框手动粘贴）", true);
                return;
            }
            if (string.IsNullOrEmpty(text))
            {
                SetWorkbenchTextStatus("剪贴板为空，请复制 JSON 或剧本文本后重试。", true);
                return;
            }
            if (_workbenchTextInput != null) _workbenchTextInput.text = text;
            SetWorkbenchTextStatus("已从剪贴板粘贴；点「解析并载入」应用。", false);
        }

        private void ParseAndLoadWorkbenchText()
        {
            var raw = _workbenchTextInput != null ? _workbenchTextInput.text : string.Empty;
            if (string.IsNullOrWhiteSpace(raw))
            {
                SetWorkbenchTextStatus("✗ 文本为空，请输入 JSON 或剧本。", true);
                return;
            }
            var audit = StoryImportValidator.AuditText(raw);
            if (audit.Status == StoryImportAuditStatus.Invalid || audit.Book == null || audit.Book.Count == 0)
            {
                SetWorkbenchTextStatus("✗ " + (audit.Message ?? "格式错误"), true);
                return;
            }
            if (audit.Book.Count != 1)
            {
                SetWorkbenchTextStatus("✗ 只支持单章 JSON / 剧本（当前 " + audit.Book.Count + " 章）。", true);
                return;
            }
            var chapter = audit.Book.FirstChapter;
            if (chapter == null)
            {
                SetWorkbenchTextStatus("✗ 未找到章节内容。", true);
                return;
            }
            var draft = StoryDraftConverter.FromChapter(chapter);
            var validation = StoryDraftValidator.Validate(draft);
            if (!validation.Ok)
            {
                SetWorkbenchTextStatus("✗ " + validation.Error, true);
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
            _workbenchDirty = true;
            _workbenchExpanded.Clear();
            _workbenchEndingExpanded.Clear();
            _workbenchToastMessage = string.Empty;
            CloseWorkbenchTextPage();
            CloseWorkbenchSheet();
            CloseWorkbenchPageViewer();
            _workbenchPageReflowPending = false;
            ClearWorkbenchHistory();
            RebuildWorkbenchCards(false);
            ValidateWorkbenchNow();
            Debug.Log("CI_WORKBENCH textLoad title=" + (_workbenchDraft != null ? _workbenchDraft.Title : "?"));
        }

        private bool ReadClipboardText(out string text, out string error)
        {
            text = string.Empty;
            error = string.Empty;
            if (_workbenchClipboardTestFail)
            {
                error = "剪贴板测试禁用";
                return false;
            }
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = unity.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var cm = activity.Call<AndroidJavaObject>("getSystemService", "clipboard"))
                {
                    if (cm == null) { error = "剪贴板服务不可用"; return false; }
                    using (var clip = cm.Call<AndroidJavaObject>("getPrimaryClip"))
                    {
                        if (clip == null || clip.Call<int>("getItemCount") <= 0) return true;
                        using (var item = clip.Call<AndroidJavaObject>("getItemAt", 0))
                        {
                            text = item != null ? item.Call<string>("getText") : string.Empty;
                            if (text == null) text = string.Empty;
                        }
                    }
                    return true;
                }
            }
            catch (Exception e)
            {
                error = e.GetType().Name + ": " + e.Message;
                return false;
            }
#else
            try
            {
                text = GUIUtility.systemCopyBuffer ?? string.Empty;
                return true;
            }
            catch (Exception e)
            {
                error = e.GetType().Name + ": " + e.Message;
                return false;
            }
#endif
        }

        private bool WriteClipboardText(string text, out string error)
        {
            error = string.Empty;
            if (_workbenchClipboardTestFail)
            {
                error = "剪贴板测试禁用";
                return false;
            }
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = unity.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var cm = activity.Call<AndroidJavaObject>("getSystemService", "clipboard"))
                using (var clip = new AndroidJavaClass("android.content.ClipData"))
                {
                    if (cm == null) { error = "剪贴板服务不可用"; return false; }
                    using (var data = clip.CallStatic<AndroidJavaObject>("newPlainText", "DeskPet", text ?? string.Empty))
                    {
                        cm.Call("setPrimaryClip", data);
                    }
                    return true;
                }
            }
            catch (Exception e)
            {
                error = e.GetType().Name + ": " + e.Message;
                return false;
            }
#else
            try
            {
                GUIUtility.systemCopyBuffer = text ?? string.Empty;
                return true;
            }
            catch (Exception e)
            {
                error = e.GetType().Name + ": " + e.Message;
                return false;
            }
#endif
        }

        // ------------------------------------------------------------------ 导出
        private void ExportWorkbenchDraft(string format)
        {
            if (!_workbenchOpen || _workbenchDraft == null) return;
            var validation = StoryDraftValidator.Validate(_workbenchDraft);
            _workbenchLastValidation = validation;
            if (!validation.Ok)
            {
                _workbenchToastMessage = "无法导出：" + validation.Error;
                _workbenchToastUntil = Time.unscaledTime + 3f;
                RefreshWorkbenchStatus();
                return;
            }
            var chapter = validation.Chapter;
            var isJson = string.Equals(format, "json", StringComparison.Ordinal);
            var content = isJson ? StoryJson.SerializeChapter(chapter) : StoryDsl.ToDsl(chapter);
            var safeTitle = SafeStoryFileName(string.IsNullOrWhiteSpace(_workbenchDraft.Title)
                ? "我的章节" : _workbenchDraft.Title);
            var fileName = "剧情-" + safeTitle + (isJson ? ".json" : ".md");
            var exportFormat = format;
            StoryJsonPicker.Export(fileName, content,
                path =>
                {
                    _workbenchToastMessage = "已导出：" + fileName;
                    _workbenchToastUntil = Time.unscaledTime + 2.4f;
                    RefreshWorkbenchStatus();
                    Debug.Log("CI_WORKBENCH export ok format=" + exportFormat + " name=" + fileName);
                },
                () =>
                {
                    _workbenchToastMessage = "已取消导出";
                    _workbenchToastUntil = Time.unscaledTime + 1.6f;
                    RefreshWorkbenchStatus();
                    Debug.Log("CI_WORKBENCH export cancel format=" + exportFormat);
                },
                error =>
                {
                    _workbenchToastMessage = "导出失败：" + error;
                    _workbenchToastUntil = Time.unscaledTime + 3f;
                    RefreshWorkbenchStatus();
                    Debug.LogWarning("CI_WORKBENCH export fail format=" + exportFormat + " error=" + error);
                });
        }

        private static string SafeStoryFileName(string title)
        {
            var raw = (title ?? string.Empty).Trim();
            var sb = new System.Text.StringBuilder();
            for (var i = 0; i < raw.Length; i++)
            {
                var c = raw[i];
                if (c < 32 || c == '|' || c == '\\' || c == '/' || c == ':' || c == '*' || c == '?'
                    || c == '"' || c == '<' || c == '>')
                {
                    continue;
                }
                sb.Append(c);
            }
            var result = sb.ToString().Trim().Trim('.');
            if (result.Length == 0) result = "我的章节";
            if (result.Length > 60) result = result.Substring(0, 60);
            return result;
        }
    }
}
