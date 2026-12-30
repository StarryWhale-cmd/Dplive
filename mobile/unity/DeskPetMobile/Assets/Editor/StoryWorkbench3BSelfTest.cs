using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DeskPet.Story;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace DeskPet.EditorTools
{
    public static partial class StoryV2SelfTest
    {
        private static void RunWorkbench3BCases(Report report, string workDir, StoryBook builtin)
        {
            // ---------- 纯函数：3 模板校验/往返/结局流程 ----------
            var templateErrors = new List<string>();
            foreach (var t in StoryWorkbenchTemplates.All)
            {
                var draft = StoryWorkbenchTemplates.Build(t.Id);
                var val = StoryDraftValidator.Validate(draft);
                if (!val.Ok) { templateErrors.Add(t.Id + ":validate:" + val.Error); continue; }
                RoundtripDraft(val.Chapter, templateErrors, "template/" + t.Id);
                var json = StoryJson.SerializeChapter(val.Chapter);
                if (StoryImportValidator.Audit(json).Status == StoryImportAuditStatus.Invalid)
                    templateErrors.Add(t.Id + ":json");
                var dsl = StoryDsl.ToDsl(val.Chapter);
                if (StoryImportValidator.AuditDsl(dsl).Status == StoryImportAuditStatus.Invalid)
                    templateErrors.Add(t.Id + ":dsl");
            }
            var linearDraft = StoryWorkbenchTemplates.Build("linear");
            var branchDraft = StoryWorkbenchTemplates.Build("branch");
            var multiDraft = StoryWorkbenchTemplates.Build("multi");
            var linearCh = StoryDraftConverter.BuildChapter(linearDraft);
            var branchCh = StoryDraftConverter.BuildChapter(branchDraft);
            var multiCh = StoryDraftConverter.BuildChapter(multiDraft);
            var templateShapeOk = linearCh.NodeOrder.Count == 3
                && linearCh.GetNode("s1").GetPages().Length == 2
                && branchCh.GetNode("n2").Choices.Count == 2
                && branchCh.GetNode("n2").Choices[0].Expr == "脸红"
                && branchCh.GetNode("n2").Choices[0].Bond == 2
                && branchCh.GetNode("n2").Choices[1].Next == "end:normal"
                && branchCh.GetNode("n3").HasNext && branchCh.GetNode("n3").Next == "end:good"
                && multiCh.GoodAt == 4 && multiCh.GetNode("n1").Choices.Count == 3
                && multiCh.GetNode("n1").Choices[0].Next == "m2"
                && multiCh.GetNode("n1").Choices[2].Next == "end:secret"
                && multiCh.Endings.ContainsKey("good") && multiCh.Endings.ContainsKey("normal")
                && multiCh.Endings.ContainsKey("secret");
            var linearEnd = PlayTemplateEnding(linearCh, -1);
            var branchGood = PlayTemplateEnding(branchCh, 0);
            var branchNormal = PlayTemplateEnding(branchCh, 1);
            var multiGood = PlayTemplateEnding(multiCh, 0);
            var multiNormal = PlayTemplateEnding(multiCh, 1);
            var multiSecret = PlayTemplateEnding(multiCh, 2);
            Check(report, "workbench3b.templatesPure",
                templateErrors.Count == 0 && templateShapeOk
                && !string.IsNullOrEmpty(linearEnd)
                && branchGood == "good" && branchNormal == "normal"
                && multiGood == "good" && multiNormal == "normal" && multiSecret == "secret",
                "errors=" + string.Join(";", templateErrors.ToArray()) + " shape=" + templateShapeOk
                + " endings=" + linearEnd + "/" + branchGood + "/" + branchNormal
                + "/" + multiGood + "/" + multiNormal + "/" + multiSecret);

            SettingsStore.SetFilePathForTest(Path.Combine(workDir, "wb3b-settings.json"));
            SettingsStore.ResetToDefaults();
            SettingsStore.Save();
            StoryStorage.SetDataRootForTest(Path.Combine(workDir, "wb3b-story"));
            StoryStorage.TestFailStep = null;
            StoryProgressStore.SetFilePathForTest(Path.Combine(workDir, "wb3b-progress.json"));
            StoryProgressStore.Clear();
            StoryImageLibrary.SetRootForTest(Path.Combine(workDir, "wb3b-lib"));
            StoryImageLibrary.ClearCaches();
            StoryJsonPicker.ResetTestHooks();
            StoryBackgroundPicker.ResetTestHooks();
            StoryImagePicker.ResetTestHooks();
            StoryFonts.ClearCacheForTest();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            StoryView view = null;
            Text body = null;
            Font font = null;
            try
            {
                var library = StoryLibrary.Build(builtin, new List<UserStory>());
                view = BuildUiView(out body, out font);
                SetField(view, "_library", library);
                SetField(view, "_builtinBook", builtin);
                var evening = library.FindChapter(StoryLibraryConstants.BuiltinId, "evening");
                Invoke(view, "StartChapter", evening, 0, null, false);
                if (view.IsTyping) view.Advance();
                view.OpenWorkbenchForTest();

                // ---------- 新建 / 撤销重做 / 合并 / 50上限 / 滚动恢复 / 保存不清 ----------
                var undoStart = view.WorkbenchUndoCountForTest;
                view.ClickWorkbenchButtonForTest("WbNew");
                var newDraftOk = view.WorkbenchDraftForTest.Title == "我的章节"
                    && view.WorkbenchDraftForTest.Nodes.Count == 1
                    && view.WorkbenchDraftForTest.Endings.Count == 2
                    && !view.WorkbenchDirtyForTest && view.WorkbenchUndoCountForTest == 0
                    && !view.WorkbenchButtonForTest("WbUndo").interactable;
                Check(report, "workbench3b.newAndUndoDisabled", undoStart == 0 && newDraftOk,
                    "undoStart=" + undoStart + " new=" + newDraftOk);

                view.ClickWorkbenchButtonForTest("WbNodeToggle_0");
                var titleInput = view.WorkbenchInputForTest("WbTitleInput");
                titleInput.text = "A";
                titleInput.text = "AB";
                var coalescedOnce = view.WorkbenchUndoCountForTest == 1;
                view.EndWorkbenchTextBurstForTest();
                titleInput.text = "ABC";
                var separateBurst = view.WorkbenchUndoCountForTest == 2;
                var titleInput2 = view.WorkbenchInputForTest("WbTitleInput");
                titleInput2.onEndEdit.Invoke(titleInput2.text);
                var pageEdits = view.WorkbenchUndoCountForTest;
                view.WorkbenchSetInputForTest("WbPageInput_0_0", "正文");
                var afterPage = view.WorkbenchUndoCountForTest;
                view.ClickWorkbenchButtonForTest("WbAddPage_0_0");
                var afterAddPage = view.WorkbenchUndoCountForTest;
                var pagesAfterAdd = view.WorkbenchDraftForTest.Nodes[0].Pages.Count;
                view.WorkbenchUndoForTest();
                var undoPages = view.WorkbenchDraftForTest.Nodes[0].Pages.Count;
                var afterUndo = view.WorkbenchUndoCountForTest;
                var redoCount = view.WorkbenchRedoCountForTest;
                var redoEnabled = view.WorkbenchButtonForTest("WbRedo").interactable;
                var dirtyAfterUndo = view.WorkbenchDirtyForTest;
                view.WorkbenchRedoForTest();
                var redoPages = view.WorkbenchDraftForTest.Nodes[0].Pages.Count;
                Check(report, "workbench3b.undoRedoCoalesceAndButtons",
                    coalescedOnce && separateBurst && view.WorkbenchUndoCountForTest == afterAddPage
                    && pagesAfterAdd == 2 && undoPages == 1 && redoCount == 1 && redoEnabled
                    && dirtyAfterUndo && redoPages == 2 && view.WorkbenchRedoCountForTest == 0,
                    "coalesce=" + coalescedOnce + " bursts=" + separateBurst
                    + " pageEdits=" + pageEdits + "/" + afterPage + " add=" + afterAddPage
                    + " undo=" + afterUndo + " redo=" + redoCount + " pages=" + pagesAfterAdd
                    + "/" + undoPages + "/" + redoPages + " dirty=" + dirtyAfterUndo
                    + " redoEnabled=" + redoEnabled);

                // 50 步上限
                for (var i = 0; i < 55; i++) view.ClickWorkbenchButtonForTest("WbAddPage_0_0");
                var capOk = view.WorkbenchUndoCountForTest == 50;
                // 滚动恢复
                view.SetWorkbenchNormalizedScrollForTest(0.5f);
                var scrollBeforeUndo = view.WorkbenchNormalizedScrollForTest;
                view.ClickWorkbenchButtonForTest("WbUndo");
                var scrollAfterUndo = view.WorkbenchNormalizedScrollForTest;
                var scrollRestored = scrollBeforeUndo > 0.1f && Mathf.Abs(scrollAfterUndo - scrollBeforeUndo) < 0.08f;
                Check(report, "workbench3b.undoCapAndScrollRestore", capOk && scrollRestored,
                    "count=" + view.WorkbenchUndoCountForTest + " cap=" + capOk
                    + " scroll=" + scrollBeforeUndo.ToString("F2") + "/" + scrollAfterUndo.ToString("F2"));

                // 新建 dirty 确认 + 清栈
                view.ClickWorkbenchButtonForTest("WbNew");
                var newConfirm = view.WorkbenchConfirmOpenForTest;
                view.WorkbenchConfirmForTest(true);
                var clearOnNew = view.WorkbenchUndoCountForTest == 0 && view.WorkbenchRedoCountForTest == 0
                    && view.WorkbenchDraftForTest.Nodes.Count == 1
                    && view.WorkbenchDraftForTest.Nodes[0].Pages.Count == 1;
                Check(report, "workbench3b.newDirtyConfirmAndClearHistory", newConfirm && clearOnNew,
                    "confirm=" + newConfirm + " clear=" + clearOnNew);

                // 保存不清栈；撤销不影响已保存版本
                view.ClickWorkbenchButtonForTest("WbNodeToggle_0");
                view.WorkbenchSetInputForTest("WbTitleInput", "撤销保存测试");
                view.WorkbenchSetInputForTest("WbPageInput_0_0", "保存前正文");
                var undosBeforeSave = view.WorkbenchUndoCountForTest;
                view.ClickWorkbenchButtonForTest("WbSave");
                var savedUndoKept = undosBeforeSave > 0 && view.WorkbenchUndoCountForTest == undosBeforeSave
                    && !view.WorkbenchDirtyForTest;
                var savedOnDisk = StoryUserStore.LoadAll().Find(x => x.Title == "撤销保存测试");
                view.WorkbenchUndoForTest();
                var undoAfterSave = savedOnDisk != null && view.WorkbenchDirtyForTest
                    && StoryUserStore.LoadAll().Find(x => x.Title == "撤销保存测试") != null;
                Check(report, "workbench3b.saveKeepsUndoStack", savedUndoKept && undoAfterSave,
                    "before=" + undosBeforeSave + " kept=" + savedUndoKept + " afterSaveUndo=" + undoAfterSave
                    + " dirty=" + view.WorkbenchDirtyForTest);

                // ---------- 模板 UI / dirty 确认 / 保存为新故事 ----------
                view.WorkbenchNewDraftForTest();
                if (view.WorkbenchConfirmOpenForTest) view.WorkbenchConfirmForTest(true);
                view.ClickWorkbenchButtonForTest("WbTemplate");
                var sheetOk = view.WorkbenchSheetOpenForTest && view.WorkbenchSheetOptionCountForTest == 3
                    && view.WorkbenchSheetTitleForTest == "模板";
                var opt0 = view.WorkbenchButtonTextForTest("WbSheetOption_0");
                var opt1 = view.WorkbenchButtonTextForTest("WbSheetOption_1");
                var opt2 = view.WorkbenchButtonTextForTest("WbSheetOption_2");
                var textsOk = opt0.Contains("linear") && opt1.Contains("branch") && opt2.Contains("multi")
                    && opt0.Contains("用这个模板");
                view.WorkbenchSheetSelectForTest(0);
                var linearLoaded = view.WorkbenchDraftForTest.Title == "线性短篇"
                    && view.WorkbenchDraftForTest.Nodes.Count == 3
                    && !view.WorkbenchDirtyForTest && view.WorkbenchUndoCountForTest == 0
                    && view.WorkbenchStatusForTest.StartsWith("✓")
                    && view.WorkbenchInfoForTest.Contains("未保存");
                Check(report, "workbench3b.templateSheetAndLoad",
                    sheetOk && textsOk && linearLoaded,
                    "sheet=" + sheetOk + " texts=" + textsOk + " linear=" + linearLoaded
                    + " title=" + view.WorkbenchDraftForTest.Title);

                // 模板草稿不是当前剧情章节的编辑项：章节列表高亮应为 当前剧情 而非 编辑中
                view.ClickWorkbenchButtonForTest("WbChapters");
                var tplBuiltinRow = FindWorkbenchChapterRow(view, "内置 · " + builtin.GetChapter("evening").Title);
                var tplHighlightOk = tplBuiltinRow >= 0
                    && view.WorkbenchChapterRowTextForTest(tplBuiltinRow).Contains("当前剧情")
                    && !view.WorkbenchChapterRowTextForTest(tplBuiltinRow).Contains("编辑中");
                view.CloseWorkbenchChaptersForTest();
                Check(report, "workbench3b.templateDraftNotEditingActiveChapter", tplHighlightOk,
                    "idx=" + tplBuiltinRow + " text=" + (tplBuiltinRow >= 0 ? view.WorkbenchChapterRowTextForTest(tplBuiltinRow) : ""));

                // 下拉/步进各一步撤销；撤销恢复原值
                view.ClickWorkbenchButtonForTest("WbNodeToggle_0");
                var undoExpr = view.WorkbenchUndoCountForTest;
                view.ClickWorkbenchButtonForTest("WbNodeExpr_0");
                view.WorkbenchSheetSelectForTest(1); // 清除表情
                var exprCleared = view.WorkbenchDraftForTest.Nodes[0].HasExpr
                    && view.WorkbenchDraftForTest.Nodes[0].Expr == string.Empty
                    && view.WorkbenchUndoCountForTest == undoExpr + 1;
                view.WorkbenchUndoForTest();
                var exprRestored = !view.WorkbenchDraftForTest.Nodes[0].HasExpr;
                var goodAtBefore = view.WorkbenchDraftForTest.GoodAt;
                var undoStep = view.WorkbenchUndoCountForTest;
                view.ClickWorkbenchButtonForTest("WbGoodAtMinus");
                var stepOk = view.WorkbenchDraftForTest.GoodAt == goodAtBefore - 1
                    && view.WorkbenchUndoCountForTest == undoStep + 1;
                view.WorkbenchUndoForTest();
                var stepRestored = view.WorkbenchDraftForTest.GoodAt == goodAtBefore;
                Check(report, "workbench3b.dropdownAndStepperUndo",
                    exprCleared && exprRestored && stepOk && stepRestored,
                    "expr=" + exprCleared + "/" + exprRestored + " step=" + stepOk + "/" + stepRestored);

                view.WorkbenchSetInputForTest("WbTitleInput", "脏模板");
                view.ClickWorkbenchButtonForTest("WbTemplate");
                view.WorkbenchSheetSelectForTest(1);
                var templateConfirm = view.WorkbenchConfirmOpenForTest;
                view.WorkbenchConfirmForTest(false);
                var templateCancel = view.WorkbenchDraftForTest.Title == "脏模板" && view.IsWorkbenchOpen;
                view.ClickWorkbenchButtonForTest("WbTemplate");
                view.WorkbenchSheetSelectForTest(1);
                view.WorkbenchConfirmForTest(true);
                var branchLoaded = view.WorkbenchDraftForTest.Title == "两选项分支"
                    && view.WorkbenchDraftForTest.Nodes.Count == 3 && !view.WorkbenchDirtyForTest
                    && view.WorkbenchUndoCountForTest == 0 && view.WorkbenchRedoCountForTest == 0
                    && view.WorkbenchStatusForTest.StartsWith("✓");
                view.ClickWorkbenchButtonForTest("WbSave");
                var branchSaved = StoryUserStore.LoadAll().Find(x => x.Title == "两选项分支");
                var templateSaveNew = branchSaved != null && branchSaved.Book.Count == 1
                    && view.IsWorkbenchOpen && !view.WorkbenchDirtyForTest;
                Check(report, "workbench3b.templateDirtyConfirmAndSave",
                    templateConfirm && templateCancel && branchLoaded && templateSaveNew,
                    "confirm=" + templateConfirm + " cancel=" + templateCancel
                    + " loaded=" + branchLoaded + " saved=" + templateSaveNew);

                // ---------- 导出 md/json（当前草稿） ----------
                string exportName = null, exportContent = null;
                StoryJsonPicker.TestExportHandler = (name, content) => { exportName = name; exportContent = content; return "OK"; };
                view.ClickWorkbenchButtonForTest("WbExportMd");
                var mdOk = exportName == "剧情-两选项分支.md" && !string.IsNullOrEmpty(exportContent)
                    && exportContent.Contains("两选项分支")
                    && StoryImportValidator.AuditDsl(exportContent).Status != StoryImportAuditStatus.Invalid;
                exportName = null; exportContent = null;
                view.ClickWorkbenchButtonForTest("WbExportJson");
                var jsonOk = exportName == "剧情-两选项分支.json" && !string.IsNullOrEmpty(exportContent)
                    && StoryImportValidator.Audit(exportContent).Status != StoryImportAuditStatus.Invalid;
                var draftNotChanged = view.WorkbenchDraftForTest.Title == "两选项分支";
                view.WorkbenchSetInputForTest("WbTitleInput", "a/b:c*?\"<>|d");
                StoryJsonPicker.TestExportHandler = (name, content) => { exportName = name; return "OK"; };
                exportName = null;
                view.ClickWorkbenchButtonForTest("WbExportMd");
                var safeNameOk = exportName == "剧情-abcd.md";
                StoryJsonPicker.TestExportHandler = (name, content) => "CANCELLED";
                view.ClickWorkbenchButtonForTest("WbExportJson");
                var cancelOk = view.WorkbenchStatusForTest.Contains("已取消导出")
                    && view.WorkbenchDraftForTest.Title == "a/b:c*?\"<>|d";
                StoryJsonPicker.TestExportHandler = (name, content) => "FAILTEST";
                view.ClickWorkbenchButtonForTest("WbExportJson");
                var failOk = view.WorkbenchStatusForTest.Contains("导出失败")
                    && view.WorkbenchDraftForTest.Title == "a/b:c*?\"<>|d";
                StoryJsonPicker.ResetTestHooks();
                Check(report, "workbench3b.exportCurrentDraftRoundtrip",
                    mdOk && jsonOk && draftNotChanged && safeNameOk && cancelOk && failOk,
                    "md=" + mdOk + " json=" + jsonOk + " unchanged=" + draftNotChanged
                    + " name=" + safeNameOk + " cancel=" + cancelOk + " fail=" + failOk
                    + " title=" + view.WorkbenchDraftForTest.Title);

                // ---------- 粘贴导入 / 原文 / 剪贴板 ----------
                view.WorkbenchNewDraftImmediateForTest();
                view.ClickWorkbenchButtonForTest("WbPaste");
                var pasteOpen = view.WorkbenchTextPageOpenForTest;
                view.SetWorkbenchTextValueForTest("{bad");
                view.WorkbenchTextParseForTest();
                var badJsonKept = view.WorkbenchTextPageOpenForTest
                    && view.WorkbenchTextStatusForTest.StartsWith("✗")
                    && view.WorkbenchDraftForTest.Title == "我的章节"
                    && view.WorkbenchUndoCountForTest == 0;
                view.SetWorkbenchTextValueForTest(
                    "{\"title\":\"坏结局引用\",\"start\":\"s1\",\"nodes\":{\"s1\":{\"text\":\"x\",\"choices\":[{\"label\":\"a\",\"next\":\"end:missing\"}]}},\"endings\":{\"good\":{\"title\":\"好\",\"text\":\"\"}}}");
                view.WorkbenchTextParseForTest();
                var missingRefKept = view.WorkbenchTextStatusForTest.Contains("不存在")
                    && view.WorkbenchDraftForTest.Title == "我的章节";
                var validLinearJson = StoryJson.SerializeChapter(linearCh);
                view.SetWorkbenchTextValueForTest(validLinearJson);
                view.WorkbenchTextParseForTest();
                var pasteApplied = !view.WorkbenchTextPageOpenForTest
                    && view.WorkbenchDraftForTest.Title == "线性短篇"
                    && view.WorkbenchDirtyForTest && view.WorkbenchUndoCountForTest == 0
                    && view.WorkbenchRedoCountForTest == 0 && view.WorkbenchStatusForTest.StartsWith("✓")
                    && view.WorkbenchInfoForTest.Contains("新草稿");
                Check(report, "workbench3b.pasteBadKeepsAndGoodLoads",
                    pasteOpen && badJsonKept && missingRefKept && pasteApplied,
                    "open=" + pasteOpen + " bad=" + badJsonKept + " missing=" + missingRefKept
                    + " applied=" + pasteApplied + " status=" + view.WorkbenchTextStatusForTest);

                // 原文：dirty 确认；md/json 切换；改后解析载入；剪贴板失败与成功
                view.ClickWorkbenchButtonForTest("WbSource");
                var sourceConfirm = view.WorkbenchConfirmOpenForTest;
                view.WorkbenchConfirmForTest(false);
                var sourceCancel = !view.WorkbenchTextPageOpenForTest;
                view.ClickWorkbenchButtonForTest("WbSource");
                view.WorkbenchConfirmForTest(true);
                var sourceOpen = view.WorkbenchTextPageOpenForTest && view.WorkbenchTextFormatForTest == "md"
                    && view.WorkbenchTextValueForTest.Contains("线性短篇");
                view.WorkbenchTextToggleFormatForTest();
                var jsonFormat = view.WorkbenchTextFormatForTest == "json"
                    && view.WorkbenchTextValueForTest.Contains("\"title\"");
                view.SetWorkbenchTextValueForTest(view.WorkbenchTextValueForTest.Replace("线性短篇", "原文改名"));
                view.WorkbenchTextParseForTest();
                var sourceApplied = !view.WorkbenchTextPageOpenForTest
                    && view.WorkbenchDraftForTest.Title == "原文改名"
                    && view.WorkbenchDirtyForTest && view.WorkbenchUndoCountForTest == 0;
                Check(report, "workbench3b.sourceConfirmFormatAndLoad",
                    sourceConfirm && sourceCancel && sourceOpen && jsonFormat && sourceApplied,
                    "confirm=" + sourceConfirm + " cancel=" + sourceCancel + " open=" + sourceOpen
                    + " json=" + jsonFormat + " applied=" + sourceApplied);

                view.ClickWorkbenchButtonForTest("WbSource");
                view.WorkbenchConfirmForTest(true);
                view.SetWorkbenchClipboardFailForTest(true);
                view.WorkbenchTextCopyForTest();
                var copyFail = view.WorkbenchTextStatusForTest.Contains("复制失败");
                view.WorkbenchTextPasteForTest();
                var pasteFail = view.WorkbenchTextStatusForTest.Contains("读取剪贴板失败");
                view.SetWorkbenchClipboardFailForTest(false);
                view.WorkbenchTextFillForTest();
                view.WorkbenchTextCopyForTest();
                var copyOk = view.WorkbenchTextStatusForTest.Contains("已复制");
                var clip = GUIUtility.systemCopyBuffer ?? string.Empty;
                view.SetWorkbenchTextValueForTest(string.Empty);
                view.WorkbenchTextPasteForTest();
                var pasteOk = view.WorkbenchTextStatusForTest.Contains("已从剪贴板粘贴")
                    && view.WorkbenchTextValueForTest == clip && clip.Contains("原文改名");
                view.ClickWorkbenchButtonForTest("WbTextClose");
                var textClosed = !view.WorkbenchTextPageOpenForTest;
                Check(report, "workbench3b.clipboardFailPromptAndCopyPaste",
                    copyFail && pasteFail && copyOk && pasteOk && textClosed,
                    "copyFail=" + copyFail + " pasteFail=" + pasteFail + " copyOk=" + copyOk
                    + " pasteOk=" + pasteOk + " closed=" + textClosed);

                // ---------- 章节管理 ----------
                var singleDraft = StoryDraftConverter.NewDraft();
                singleDraft.Title = "章节测试单章";
                singleDraft.Nodes[0].Pages[0] = "单章正文";
                string singleId, singleChapterId, singleErr;
                StoryUserStore.SaveWorkbenchChapter(null, singleDraft.Title,
                    StoryDraftConverter.BuildChapter(singleDraft), out singleId, out singleChapterId, out singleErr);
                StoryProgressStore.Save(new StoryProgressEntry
                {
                    storyId = singleId, chapter = singleChapterId, node = "s1", page = 0
                });
                var multiBook = new StoryBook { Id = "multi3b", Title = "多章故事" };
                var m1 = StoryDraftConverter.BuildChapter(linearDraft); m1.Id = "ch1"; m1.Title = "多章一";
                var m2 = StoryDraftConverter.BuildChapter(branchDraft); m2.Id = "ch2"; m2.Title = "多章二";
                multiBook.Chapters["ch1"] = m1; multiBook.ChapterOrder.Add("ch1");
                multiBook.Chapters["ch2"] = m2; multiBook.ChapterOrder.Add("ch2");
                var multiJson = StoryJson.Serialize(multiBook, "multi3b", "多章故事");
                var multiAudit = StoryImportValidator.Audit(multiJson);
                var multiCommit = StoryUserStore.CommitImport(multiAudit);
                StoryProgressStore.Save(new StoryProgressEntry
                {
                    storyId = "multi3b", chapter = "ch2", node = "n1", page = 0
                });
                var sentinelPng = Path.Combine(workDir, "wb3b-src", "keep.png");
                Directory.CreateDirectory(Path.GetDirectoryName(sentinelPng));
                CreatePngFile(sentinelPng, 16, 16, false);
                var imgBefore = StoryImageLibrary.Import(new[] { sentinelPng });
                var indexBeforeDelete = File.ReadAllText(Path.Combine(workDir, "wb3b-lib", "index.json"), Encoding.UTF8);

                var libWithUsers = StoryLibrary.Build(builtin, StoryUserStore.LoadAll());
                SetField(view, "_library", libWithUsers);
                var singleRef = libWithUsers.FindChapter(singleId, singleChapterId);
                Invoke(view, "StartChapter", singleRef, 0, null, false);
                if (view.IsTyping) view.Advance();
                view.OpenWorkbenchForTest();
                view.ClickWorkbenchButtonForTest("WbMore");
                var moreSingleText = view.WorkbenchButtonTextForTest("WbSheetOption_1");
                var moreSingleOk = view.WorkbenchSheetOpenForTest && view.WorkbenchSheetTitleForTest == "更多"
                    && view.WorkbenchSheetOptionCountForTest == 2
                    && moreSingleText == "删除当前用户故事（共 1 章）…"
                    && !moreSingleText.Contains("删除当前章节");
                view.WorkbenchSheetSelectForTest(1);
                var moreConfirmOk = view.WorkbenchConfirmOpenForTest
                    && view.WorkbenchConfirmTitleForTest == "删除用户故事"
                    && view.WorkbenchConfirmBodyForTest.Contains("共 1 章")
                    && view.WorkbenchConfirmBodyForTest.Contains("删除整个用户故事及全部章节")
                    && view.WorkbenchButtonTextForTest("WbConfirmOk") == "删除用户故事";
                view.WorkbenchConfirmForTest(false);
                Check(report, "workbench3b.moreDeleteStoryCopy", moreSingleOk && moreConfirmOk,
                    "moreText=" + moreSingleText + " confirm=" + view.WorkbenchConfirmTitleForTest);

                view.ClickWorkbenchButtonForTest("WbChapters");
                var chaptersOpen = view.WorkbenchChaptersOpenForTest;
                var findSingle = FindWorkbenchChapterRow(view, "章节测试单章");
                var singleRowText = findSingle >= 0 ? view.WorkbenchChapterRowTextForTest(findSingle) : string.Empty;
                var highlightOk = singleRowText.Contains("编辑中") && singleRowText.Contains("当前剧情");
                var chapterHint = view.WorkbenchTextForTest("WbChapterPanelHint") != null
                    ? view.WorkbenchTextForTest("WbChapterPanelHint").text : string.Empty;
                var deleteBtnText = findSingle >= 0 ? view.WorkbenchButtonTextForTest("WbChapterDelete_" + findSingle) : string.Empty;
                var deleteCopyOk = chapterHint.Contains("删除用户故事会删除其全部章节；内置章节不可删除")
                    && deleteBtnText == "删除故事";
                Check(report, "workbench3b.chaptersListHighlight",
                    chaptersOpen && findSingle >= 0 && highlightOk && deleteCopyOk,
                    "open=" + chaptersOpen + " idx=" + findSingle + " text=" + singleRowText
                    + " hint=" + chapterHint + " deleteBtn=" + deleteBtnText);

                // 内置不可删、外部当前编辑为单章原地
                var builtinRow = FindWorkbenchChapterRow(view, "内置 · " + builtin.GetChapter("evening").Title);
                var builtinNoDelete = builtinRow >= 0
                    && view.WorkbenchButtonForTest("WbChapterDelete_" + builtinRow) == null;
                var singleInPlace = !view.WorkbenchDraftIsCopyForTest
                    && view.WorkbenchDraftForTest.Title == "章节测试单章";
                Check(report, "workbench3b.chapterBuiltinNoDeleteAndSingleInPlace",
                    builtinNoDelete && singleInPlace,
                    "builtinIdx=" + builtinRow + " noDelete=" + builtinNoDelete + " inPlace=" + singleInPlace);

                // 删除当前编辑且正在播放的单章：进度清理、图片库保留、草稿保留成新草稿、切回 evening
                var idxDelSingle = FindWorkbenchChapterRow(view, "章节测试单章");
                view.WorkbenchChapterDeleteForTest(idxDelSingle);
                var deleteConfirm = view.WorkbenchConfirmOpenForTest;
                var singleConfirmCopy = view.WorkbenchConfirmTitleForTest == "删除用户故事"
                    && view.WorkbenchConfirmBodyForTest.Contains("《章节测试单章》？共 1 章。")
                    && view.WorkbenchConfirmBodyForTest.Contains("将删除整个用户故事及全部章节的进度、自定义背景；图片库图片保留；不可恢复。")
                    && view.WorkbenchButtonTextForTest("WbConfirmOk") == "删除用户故事"
                    && view.WorkbenchButtonTextForTest("WbConfirmCancel") == "取消"
                    && !view.WorkbenchConfirmBodyForTest.Contains("删除当前章节");
                view.WorkbenchConfirmForTest(true);
                var singleDeleted = StoryUserStore.Find(singleId) == null
                    && StoryProgressStore.Load(singleId, singleChapterId) == null
                    && view.WorkbenchChaptersOpenForTest
                    && view.ActiveStoryId == StoryLibraryConstants.BuiltinId
                    && view.ActiveChapterId == "evening"
                    && view.IsWorkbenchOpen && view.WorkbenchDirtyForTest
                    && view.WorkbenchDraftForTest.Title == "章节测试单章"
                    && view.WorkbenchDraftIsCopyForTest
                    && view.WorkbenchUndoCountForTest == 0;
                Check(report, "workbench3b.deleteEditingActiveSingle",
                    deleteConfirm && singleConfirmCopy && singleDeleted,
                    "confirm=" + deleteConfirm + " copy=" + singleConfirmCopy + " deleted=" + singleDeleted
                    + " active=" + view.ActiveStoryId + "/" + view.ActiveChapterId
                    + " draft=" + view.WorkbenchDraftForTest.Title + " dirty=" + view.WorkbenchDirtyForTest);

                // 多章：载入为副本（不拆书），删除清理整故事且保留图片库
                var idxMultiLoad = FindWorkbenchChapterRow(view, "多章一");
                view.WorkbenchChapterLoadForTest(idxMultiLoad);
                if (view.WorkbenchConfirmOpenForTest) view.WorkbenchConfirmForTest(true);
                var multiCopy = view.WorkbenchDraftForTest.Title.EndsWith("（副本）", StringComparison.Ordinal)
                    && view.WorkbenchDraftIsCopyForTest && !view.WorkbenchDirtyForTest
                    && view.WorkbenchUndoCountForTest == 0;
                var multiStillTwo = StoryUserStore.Find("multi3b") != null
                    && StoryUserStore.Find("multi3b").Book.Count == 2;
                view.ClickWorkbenchButtonForTest("WbChapters");
                var idxMultiDel = FindWorkbenchChapterRow(view, "多章一");
                view.WorkbenchChapterDeleteForTest(idxMultiDel);
                var multiConfirmCopy = view.WorkbenchConfirmTitleForTest == "删除用户故事"
                    && view.WorkbenchConfirmBodyForTest.Contains("《多章故事》？共 2 章。")
                    && view.WorkbenchConfirmBodyForTest.Contains("将删除整个用户故事及全部章节的进度、自定义背景；图片库图片保留；不可恢复。")
                    && view.WorkbenchButtonTextForTest("WbConfirmOk") == "删除用户故事"
                    && !view.WorkbenchConfirmBodyForTest.Contains("删除当前章节")
                    && !view.WorkbenchConfirmBodyForTest.Contains("只删这一章");
                view.WorkbenchConfirmForTest(false);
                var deleteCancel = StoryUserStore.Find("multi3b") != null;
                view.WorkbenchChapterDeleteForTest(idxMultiDel);
                view.WorkbenchConfirmForTest(true);
                var indexAfterDelete = File.ReadAllText(Path.Combine(workDir, "wb3b-lib", "index.json"), Encoding.UTF8);
                var multiDeleted = StoryUserStore.Find("multi3b") == null
                    && StoryProgressStore.Load("multi3b", "ch2") == null
                    && indexBeforeDelete == indexAfterDelete && imgBefore.imported.Count == 1;
                Check(report, "workbench3b.chaptersMultiCopyAndDelete",
                    multiCopy && multiStillTwo && deleteCancel && multiConfirmCopy && multiDeleted,
                    "copy=" + multiCopy + " two=" + multiStillTwo + " cancel=" + deleteCancel
                    + " confirmCopy=" + multiConfirmCopy
                    + " deleted=" + multiDeleted);
                view.CloseWorkbenchChaptersForTest();
                view.WorkbenchChaptersNewForTest();
                var chaptersNewBlank = view.WorkbenchDraftForTest.Title == "我的章节"
                    && view.WorkbenchDraftForTest.Nodes.Count == 1
                    && view.WorkbenchDraftForTest.Endings.Count == 2
                    && !view.WorkbenchDirtyForTest && view.WorkbenchUndoCountForTest == 0;
                Check(report, "workbench3b.chaptersNewBlank", chaptersNewBlank,
                    "title=" + view.WorkbenchDraftForTest.Title + " dirty=" + view.WorkbenchDirtyForTest
                    + " undo=" + view.WorkbenchUndoCountForTest);
                view.ClickWorkbenchButtonForTest("WbChapters");
                var idxBuiltinLoad = FindWorkbenchChapterRow(view, "内置 · " + builtin.GetChapter("evening").Title);
                view.WorkbenchChapterLoadForTest(idxBuiltinLoad);
                if (view.WorkbenchConfirmOpenForTest) view.WorkbenchConfirmForTest(true);
                var builtinCopyLoad = view.WorkbenchDraftIsCopyForTest
                    && view.WorkbenchDraftForTest.Title.EndsWith("（副本）", StringComparison.Ordinal)
                    && !view.WorkbenchDirtyForTest && view.WorkbenchUndoCountForTest == 0
                    && view.WorkbenchInfoForTest.Contains("基于内置");
                Check(report, "workbench3b.chapterLoadBuiltinCopy", builtinCopyLoad,
                    "title=" + view.WorkbenchDraftForTest.Title + " copy=" + view.WorkbenchDraftIsCopyForTest
                    + " info=" + view.WorkbenchInfoForTest);

                // ---------- 长按拖动排序（顺序/引用/一次撤销/↑↓保留） ----------
                view.ApplyTemplateForTest("branch");
                view.ClickWorkbenchButtonForTest("WbNodeToggle_1"); // n2 choices
                var handlesOk = view.WorkbenchObjectForTest("WbNodeDrag_0") != null
                    && view.WorkbenchObjectForTest("WbEndingDrag_0") != null
                    && view.WorkbenchObjectForTest("WbChoiceDrag_1_0") != null
                    && view.WorkbenchObjectForTest("WbChoiceDrag_1_1") != null;
                var beforeOrder = string.Join(",", view.WorkbenchDraftForTest.Nodes.Select(n => n.Id).ToArray());
                var undoBeforeDrag = view.WorkbenchUndoCountForTest;
                view.WorkbenchDragDropForTest(0, 0, -1, 2, true);
                var afterNodeOrder = string.Join(",", view.WorkbenchDraftForTest.Nodes.Select(n => n.Id).ToArray());
                var nodeRefsOk = view.WorkbenchDraftForTest.Start == "n1"
                    && view.WorkbenchDraftForTest.Nodes.Find(n => n.Id == "n2").Choices[0].Next == "n3"
                    && view.WorkbenchDraftForTest.Nodes.Find(n => n.Id == "n2").Choices[1].Next == "end:normal";
                var nodeDragUndo = view.WorkbenchUndoCountForTest == undoBeforeDrag + 1;
                view.WorkbenchUndoForTest();
                var nodeUndoOrder = string.Join(",", view.WorkbenchDraftForTest.Nodes.Select(n => n.Id).ToArray());
                view.WorkbenchRedoForTest();
                var nodeRedoOrder = string.Join(",", view.WorkbenchDraftForTest.Nodes.Select(n => n.Id).ToArray());
                view.WorkbenchUndoForTest();
                Check(report, "workbench3b.dragNodeReorderUndo",
                    handlesOk && beforeOrder == "n1,n2,n3" && afterNodeOrder == "n2,n3,n1"
                    && nodeRefsOk && nodeDragUndo && nodeUndoOrder == "n1,n2,n3"
                    && nodeRedoOrder == "n2,n3,n1",
                    "handles=" + handlesOk + " orders=" + beforeOrder + "/" + afterNodeOrder
                    + "/" + nodeUndoOrder + "/" + nodeRedoOrder + " refs=" + nodeRefsOk);

                // 选项拖动
                var n2Draft = view.WorkbenchDraftForTest.Nodes.Find(n => n.Id == "n2");
                var choiceLabelsBefore = string.Join("|", n2Draft.Choices.Select(c => c.Label).ToArray());
                var undoChoice = view.WorkbenchUndoCountForTest;
                view.WorkbenchDragDropForTest(1, 0, 1, 1, true);
                n2Draft = view.WorkbenchDraftForTest.Nodes.Find(n => n.Id == "n2");
                var choiceLabelsAfter = string.Join("|", n2Draft.Choices.Select(c => c.Label).ToArray());
                var choiceDragUndo = view.WorkbenchUndoCountForTest == undoChoice + 1;
                view.WorkbenchUndoForTest();
                n2Draft = view.WorkbenchDraftForTest.Nodes.Find(n => n.Id == "n2");
                var choiceLabelsRestored = string.Join("|", n2Draft.Choices.Select(c => c.Label).ToArray());
                Check(report, "workbench3b.dragChoiceReorderUndo",
                    choiceLabelsBefore != choiceLabelsAfter && choiceLabelsRestored == choiceLabelsBefore
                    && choiceDragUndo,
                    "before=" + choiceLabelsBefore + " after=" + choiceLabelsAfter
                    + " restored=" + choiceLabelsRestored);

                // 结局拖动
                var endingsBefore = string.Join(",", view.WorkbenchDraftForTest.Endings.Select(e => e.Id).ToArray());
                var undoEnding = view.WorkbenchUndoCountForTest;
                view.WorkbenchDragDropForTest(2, 0, -1, 1, true);
                var endingsAfter = string.Join(",", view.WorkbenchDraftForTest.Endings.Select(e => e.Id).ToArray());
                var endingUndo = view.WorkbenchUndoCountForTest == undoEnding + 1;
                view.WorkbenchUndoForTest();
                var endingsRestored = string.Join(",", view.WorkbenchDraftForTest.Endings.Select(e => e.Id).ToArray());
                // no-op
                var undoNoop = view.WorkbenchUndoCountForTest;
                view.WorkbenchDragDropForTest(0, 1, -1, 1, true);
                var noopOk = view.WorkbenchUndoCountForTest == undoNoop;
                // ↑↓ still works
                var undoUp = view.WorkbenchUndoCountForTest;
                view.ClickWorkbenchButtonForTest("WbNodeUp_1");
                var upOk = view.WorkbenchDraftForTest.Nodes[0].Id == "n2" && view.WorkbenchUndoCountForTest == undoUp + 1;
                Check(report, "workbench3b.dragEndingNoopAndUpDown",
                    endingsBefore == "good,normal" && endingsAfter == "normal,good"
                    && endingsRestored == endingsBefore && endingUndo && noopOk && upOk,
                    "endings=" + endingsBefore + "/" + endingsAfter + "/" + endingsRestored
                    + " undo=" + endingUndo + " noop=" + noopOk + " up=" + upOk);
                // B3 边缘自动滚动：顶部/底部边缘滚动、目标保持有效、结束/取消停止
                view.ApplyTemplateForTest("multi");
                for (var n = 0; n < 4; n++)
                {
                    if (view.WorkbenchObjectForTest("WbNodeToggle_" + n) != null)
                        view.ClickWorkbenchButtonForTest("WbNodeToggle_" + n);
                }
                Canvas.ForceUpdateCanvases();
                var scrollable = view.WorkbenchScrollableForTest;
                view.SetWorkbenchNormalizedScrollForTest(0.5f);
                var midScroll = view.WorkbenchNormalizedScrollForTest;
                var topPoint = view.WorkbenchDragScreenPointForTest(0.97f);
                view.BeginWorkbenchDrag(0, -1, 0, topPoint);
                view.WorkbenchDragEdgeScrollForTest(0.12f);
                var upScroll = view.WorkbenchNormalizedScrollForTest;
                var upActive = view.WorkbenchDragActiveForTest;
                view.EndWorkbenchDrag(false);
                view.WorkbenchDragEdgeScrollForTest(0.12f);
                var stoppedUp = Mathf.Abs(view.WorkbenchNormalizedScrollForTest - upScroll) < 0.0001f;
                view.SetWorkbenchNormalizedScrollForTest(0.5f);
                var bottomPoint = view.WorkbenchDragScreenPointForTest(0.03f);
                view.BeginWorkbenchDrag(0, -1, 0, bottomPoint);
                view.WorkbenchDragEdgeScrollForTest(0.12f);
                var downScroll = view.WorkbenchNormalizedScrollForTest;
                view.CancelWorkbenchDrag();
                view.WorkbenchDragEdgeScrollForTest(0.12f);
                var stoppedDown = Mathf.Abs(view.WorkbenchNormalizedScrollForTest - downScroll) < 0.0001f;
                Check(report, "workbench3b.dragEdgeAutoScroll",
                    scrollable && upActive && upScroll > midScroll + 0.005f
                    && downScroll < midScroll - 0.005f && stoppedUp && stoppedDown
                    && !view.WorkbenchDragActiveForTest,
                    "scrollable=" + scrollable + " mid=" + midScroll.ToString("F3")
                    + " up=" + upScroll.ToString("F3") + " down=" + downScroll.ToString("F3")
                    + " active=" + upActive + " stop=" + stoppedUp + "/" + stoppedDown);
            }
            finally
            {
                StoryJsonPicker.ResetTestHooks();
                if (view != null && view.IsWorkbenchOpen)
                {
                    if (view.WorkbenchConfirmOpenForTest) view.WorkbenchConfirmForTest(true);
                    view.RequestCloseWorkbenchForTest();
                    if (view.WorkbenchConfirmOpenForTest) view.WorkbenchConfirmForTest(true);
                }
                StoryImageLibrary.ClearCaches();
            }
        }

        private static string PlayTemplateEnding(StoryChapter chapter, int choice)
        {
            var runner = new StoryRunner();
            runner.Start(chapter, 0, null);
            for (var i = 0; i < 200 && !runner.IsFinished; i++)
            {
                if (runner.Node != null && runner.Node.Choices.Count > 0 && runner.IsLastPage)
                {
                    runner.Choose(choice < 0 ? 0 : choice);
                }
                else
                {
                    runner.Advance();
                }
            }
            return runner.Ending != null ? runner.Ending.Id : string.Empty;
        }

        private static int FindWorkbenchChapterRow(StoryView view, string text)
        {
            for (var i = 0; i < view.WorkbenchChapterCountForTest; i++)
            {
                if (view.WorkbenchChapterRowTextForTest(i).Contains(text)) return i;
            }
            return -1;
        }
    }
}
