using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using DeskPet.Story;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace DeskPet.EditorTools
{
    public static partial class StoryV2SelfTest
    {
        private static object GetFieldValue(object target, string name)
        {
            var field = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            return field != null ? field.GetValue(target) : null;
        }

        private static void RunWorkbenchP2Cases(Report report, string workDir, StoryBook builtin)
        {
            SettingsStore.SetFilePathForTest(Path.Combine(workDir, "p2-settings.json"));
            SettingsStore.ResetToDefaults();
            SettingsStore.Save();
            StoryStorage.SetDataRootForTest(Path.Combine(workDir, "p2-story"));
            StoryStorage.TestFailStep = null;
            StoryProgressStore.SetFilePathForTest(Path.Combine(workDir, "p2-progress.json"));
            StoryProgressStore.Clear();
            StoryImageLibrary.SetRootForTest(Path.Combine(workDir, "p2-lib"));
            StoryImageLibrary.ClearCaches();
            StoryJsonPicker.ResetTestHooks();
            StoryBackgroundPicker.ResetTestHooks();
            StoryImagePicker.ResetTestHooks();
            StoryFonts.ClearCacheForTest();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var single = StoryDraftConverter.NewDraft();
            single.Title = "P2单章";
            single.Nodes[0].Pages[0] = "单章正文";
            string singleId, singleChapter, singleErr;
            StoryUserStore.SaveWorkbenchChapter(null, single.Title,
                StoryDraftConverter.BuildChapter(single), out singleId, out singleChapter, out singleErr);

            StoryView view = null;
            Text body = null;
            Font font = null;
            try
            {
                var library = StoryLibrary.Build(builtin, StoryUserStore.LoadAll());
                view = BuildUiView(out body, out font);
                SetField(view, "_library", library);
                SetField(view, "_builtinBook", builtin);
                var evening = library.FindChapter(StoryLibraryConstants.BuiltinId, "evening");
                Invoke(view, "StartChapter", evening, 0, null, false);
                if (view.IsTyping) view.Advance();
                view.OpenWorkbenchForTest();

                // P2-2: confirm before chapters/textPage/sheet/image/workbench
                view.ClickWorkbenchButtonForTest("WbChapters");
                var chRow = FindWorkbenchChapterRow(view, "P2单章");
                view.WorkbenchChapterDeleteForTest(chRow);
                var confirmFromChapters = view.WorkbenchConfirmOpenForTest;
                var back1 = view.HandleBackForTest();
                var confirmClosedOnly = back1 && !view.WorkbenchConfirmOpenForTest && view.WorkbenchChaptersOpenForTest;
                var back2 = view.HandleBackForTest();
                var chaptersClosedNext = back2 && !view.WorkbenchChaptersOpenForTest && view.IsWorkbenchOpen;
                Check(report, "workbenchP2.backConfirmBeforeChapters",
                    confirmFromChapters && confirmClosedOnly && chaptersClosedNext,
                    "confirm=" + confirmFromChapters + " back1=" + confirmClosedOnly + " back2=" + chaptersClosedNext);

                // chapter switch confirm: back closes confirm only, chapters remain
                view.WorkbenchSetInputForTest("WbTitleInput", "P2改标题");
                view.ClickWorkbenchButtonForTest("WbChapters");
                var builtinRow = FindWorkbenchChapterRow(view, "内置 · " + builtin.GetChapter("evening").Title);
                view.WorkbenchChapterLoadForTest(builtinRow);
                var switchConfirm = view.WorkbenchConfirmOpenForTest;
                view.HandleBackForTest();
                var switchBackOk = !view.WorkbenchConfirmOpenForTest && view.WorkbenchChaptersOpenForTest
                    && view.WorkbenchDraftForTest.Title == "P2改标题";
                view.HandleBackForTest();
                var switchPanelOk = !view.WorkbenchChaptersOpenForTest && view.IsWorkbenchOpen
                    && view.WorkbenchDraftForTest.Title == "P2改标题";
                Check(report, "workbenchP2.backSwitchConfirmKeepsChapters",
                    switchConfirm && switchBackOk && switchPanelOk,
                    "confirm=" + switchConfirm + " back=" + switchBackOk + " panel=" + switchPanelOk);

                // workbench close confirm: back closes confirm only, workbench remains
                view.RequestCloseWorkbenchForTest();
                var closeConfirm = view.WorkbenchConfirmOpenForTest;
                view.HandleBackForTest();
                var closeBackOk = !view.WorkbenchConfirmOpenForTest && view.IsWorkbenchOpen;
                Check(report, "workbenchP2.backWorkbenchCloseConfirmOnce",
                    closeConfirm && closeBackOk,
                    "confirm=" + closeConfirm + " back=" + closeBackOk);
                view.RequestCloseWorkbenchForTest();
                if (view.WorkbenchConfirmOpenForTest) view.WorkbenchConfirmForTest(true);

                // reopen clean and test text page close confirm
                view.OpenWorkbenchForTest();
                view.OpenWorkbenchTextForTest(false);
                view.SetWorkbenchTextValueForTest("未解析文本abc");
                view.ClickWorkbenchButtonForTest("WbTextClose");
                var textConfirm = view.WorkbenchConfirmOpenForTest
                    && view.WorkbenchConfirmTitleForTest == "未解析文本"
                    && view.WorkbenchConfirmBodyForTest.Contains("丢弃");
                view.HandleBackForTest();
                var textBackKeeps = !view.WorkbenchConfirmOpenForTest && view.WorkbenchTextPageOpenForTest
                    && view.WorkbenchTextValueForTest == "未解析文本abc";
                view.RequestCloseWorkbenchTextPageForTest();
                view.WorkbenchConfirmForTest(false);
                var textCancelKeeps = view.WorkbenchTextPageOpenForTest && view.WorkbenchTextValueForTest == "未解析文本abc";
                view.RequestCloseWorkbenchTextPageForTest();
                view.WorkbenchConfirmForTest(true);
                var textDiscard = !view.WorkbenchTextPageOpenForTest
                    && view.WorkbenchDraftForTest.Title == "和她的傍晚（副本）";
                // unmodified direct close; parse success close without confirm
                view.OpenWorkbenchTextForTest(false);
                view.ClickWorkbenchButtonForTest("WbTextClose");
                var textDirect = !view.WorkbenchTextPageOpenForTest && !view.WorkbenchConfirmOpenForTest;
                view.OpenWorkbenchTextForTest(false);
                view.SetWorkbenchTextValueForTest(StoryJson.SerializeChapter(StoryDraftConverter.BuildChapter(single)));
                view.WorkbenchTextParseForTest();
                var textParsed = !view.WorkbenchTextPageOpenForTest && !view.WorkbenchConfirmOpenForTest;
                Check(report, "workbenchP2.textPageCloseConfirm",
                    textConfirm && textBackKeeps && textCancelKeeps && textDiscard && textDirect && textParsed,
                    "confirm=" + textConfirm + " back=" + textBackKeeps + " cancel=" + textCancelKeeps
                    + " discard=" + textDiscard + " direct=" + textDirect + " parsed=" + textParsed);

                // current-draft refill updates baseline; copy does not
                view.OpenWorkbenchTextForTest(true);
                view.SetWorkbenchTextValueForTest("changed");
                view.WorkbenchTextCopyForTest();
                var copyKeepsDirty = view.WorkbenchTextDirtyForTest;
                view.WorkbenchTextFillForTest();
                var fillClearsDirty = !view.WorkbenchTextDirtyForTest;
                view.ClickWorkbenchButtonForTest("WbTextClose");
                var fillDirectClose = !view.WorkbenchTextPageOpenForTest && !view.WorkbenchConfirmOpenForTest;
                Check(report, "workbenchP2.textBaselineCopyVsRefill",
                    copyKeepsDirty && fillClearsDirty && fillDirectClose,
                    "copyDirty=" + copyKeepsDirty + " fillClean=" + fillClearsDirty + " close=" + fillDirectClose);

                // sheet/viewer back regression: close overlay only
                view.RequestReloadWorkbenchForTest();
                if (view.WorkbenchConfirmOpenForTest) view.WorkbenchConfirmForTest(true);
                view.ClickWorkbenchButtonForTest("WbMore");
                view.HandleBackForTest();
                var sheetBackOk = !view.WorkbenchSheetOpenForTest && view.IsWorkbenchOpen;
                view.ApplyTemplateForTest("linear");
                view.ClickWorkbenchButtonForTest("WbNodeToggle_0");
                view.WorkbenchSetInputForTest("WbPageInput_0_0", new string('长', 8000));
                view.WorkbenchApplyDeferredReflowForTest();
                view.ClickWorkbenchButtonForTest("WbPageFull_0_0");
                var viewerOpened = view.WorkbenchPageViewerOpenForTest;
                view.HandleBackForTest();
                var viewerBackOk = viewerOpened && !view.WorkbenchPageViewerOpenForTest && view.IsWorkbenchOpen;
                Check(report, "workbenchP2.backSheetAndViewerRegression",
                    sheetBackOk && viewerBackOk,
                    "sheet=" + sheetBackOk + " viewer=" + viewerOpened + "/" + viewerBackOk);

                // P2-3: illegal/unchanged numeric inputs do not push undo; legal changes do
                view.OpenWorkbenchForTest();
                view.ClickWorkbenchButtonForTest("WbNodeToggle_0");
                var undo0 = view.WorkbenchUndoCountForTest;
                view.WorkbenchSetInputForTest("WbGoodAtInput", "abc");
                var invalidNoUndo = view.WorkbenchUndoCountForTest == undo0 && view.WorkbenchDraftForTest.GoodAt == 9;
                view.WorkbenchSetInputForTest("WbGoodAtInput", "9");
                var sameNoUndo = view.WorkbenchUndoCountForTest == undo0;
                view.WorkbenchSetInputForTest("WbGoodAtInput", "");
                var clearChanged = !view.WorkbenchDraftForTest.HasGoodAt
                    && view.WorkbenchUndoCountForTest == undo0 + 1;
                view.WorkbenchSetInputForTest("WbGoodAtInput", "");
                var emptyAgainNoUndo = view.WorkbenchUndoCountForTest == undo0 + 1;
                view.WorkbenchSetInputForTest("WbGoodAtInput", "abc");
                var invalidAgainNoUndo = view.WorkbenchUndoCountForTest == undo0 + 1;
                view.EndWorkbenchNumericBurstForTest();
                view.WorkbenchSetInputForTest("WbGoodAtInput", "7");
                var legalOne = view.WorkbenchDraftForTest.HasGoodAt
                    && view.WorkbenchDraftForTest.GoodAt == 7
                    && view.WorkbenchUndoCountForTest == undo0 + 2;
                view.EndWorkbenchNumericBurstForTest();
                view.WorkbenchSetInputForTest("WbGoodAtInput", "8");
                view.WorkbenchSetInputForTest("WbGoodAtInput", "9");
                var numericCoalesced = view.WorkbenchDraftForTest.GoodAt == 9
                    && view.WorkbenchUndoCountForTest == undo0 + 3;
                view.WorkbenchUndoForTest();
                var numericUndoRestored = view.WorkbenchDraftForTest.GoodAt == 7;
                Check(report, "workbenchP2.invalidNumericNoOpUndo",
                    invalidNoUndo && sameNoUndo && clearChanged && emptyAgainNoUndo
                    && invalidAgainNoUndo && legalOne && numericCoalesced && numericUndoRestored,
                    "invalid=" + invalidNoUndo + " same=" + sameNoUndo + " clear=" + clearChanged
                    + " empty2=" + emptyAgainNoUndo + " invalid2=" + invalidAgainNoUndo
                    + " legal=" + legalOne + " coalesce=" + numericCoalesced + " undo=" + numericUndoRestored
                    + " count=" + view.WorkbenchUndoCountForTest);

                // bond numeric no-op/legal
                var bondBefore = view.WorkbenchDraftForTest.Nodes[0].Choices[0].Bond;
                var undoBond = view.WorkbenchUndoCountForTest;
                view.WorkbenchSetInputForTest("WbChoiceBond_0_0", "abc");
                var bondInvalid = view.WorkbenchUndoCountForTest == undoBond;
                view.WorkbenchSetInputForTest("WbChoiceBond_0_0", bondBefore.ToString());
                var bondSame = view.WorkbenchUndoCountForTest == undoBond && view.WorkbenchDraftForTest.Nodes[0].Choices[0].Bond == bondBefore;
                view.WorkbenchSetInputForTest("WbChoiceBond_0_0", "");
                var bondEmpty = view.WorkbenchUndoCountForTest == undoBond;
                view.EndWorkbenchNumericBurstForTest();
                view.WorkbenchSetInputForTest("WbChoiceBond_0_0", (bondBefore + 2).ToString());
                var bondLegal = view.WorkbenchDraftForTest.Nodes[0].Choices[0].Bond == bondBefore + 2
                    && view.WorkbenchUndoCountForTest == undoBond + 1;
                Check(report, "workbenchP2.invalidBondNoOpUndo",
                    bondInvalid && bondSame && bondEmpty && bondLegal,
                    "invalid=" + bondInvalid + " same=" + bondSame + " empty=" + bondEmpty + " legal=" + bondLegal);

                // P2-6: workbench pauses typewriter/reply/auto progression; close resumes
                view.RequestReloadWorkbenchForTest();
                if (view.WorkbenchConfirmOpenForTest) view.WorkbenchConfirmForTest(true);
                view.RequestCloseWorkbenchForTest();
                if (view.WorkbenchConfirmOpenForTest) view.WorkbenchConfirmForTest(true);
                Invoke(view, "StartChapter", evening, 0, null, false);
                SetField(view, "_charactersPerSecond", 10000f);
                var nodeBefore = view.Runner.Node.Id;
                var scoreBefore = view.Runner.Score;
                var typingBefore = view.IsTyping;
                var shownBefore = (float)GetFieldValue(view, "_shownChars");
                SetField(view, "_replyPending", true);
                SetField(view, "_pendingScreen", true);
                SetField(view, "_replyUntil", -1f);
                view.OpenWorkbenchForTest();
                for (var i = 0; i < 5; i++) Invoke(view, "Update");
                var shownDuring = (float)GetFieldValue(view, "_shownChars");
                var replyDuring = (bool)GetFieldValue(view, "_replyPending");
                var pausedOk = typingBefore && view.IsTyping
                    && Mathf.Abs(shownDuring - shownBefore) < 0.001f
                    && replyDuring && view.Runner.Node.Id == nodeBefore && view.Runner.Score == scoreBefore;
                view.RequestCloseWorkbenchForTest();
                if (view.WorkbenchConfirmOpenForTest) view.WorkbenchConfirmForTest(true);
                Invoke(view, "Update");
                var replyAfter = (bool)GetFieldValue(view, "_replyPending");
                Invoke(view, "Update");
                var shownAfter = (float)GetFieldValue(view, "_shownChars");
                var resumedOk = !replyAfter && (!view.IsTyping || shownAfter > shownBefore);
                Check(report, "workbenchP2.workbenchPausesStoryUpdates",
                    pausedOk && resumedOk,
                    "typing=" + typingBefore + "/" + view.IsTyping + " shown=" + shownBefore.ToString("F2")
                    + "/" + shownDuring.ToString("F2") + " reply=" + replyDuring + "/" + replyAfter
                    + " node=" + view.Runner.Node.Id + " shownAfter=" + shownAfter.ToString("F2"));

                // P2-6: OnDestroy while workbench open restores target orientation
                view.OpenWorkbenchForTest();
                view.SetWorkbenchDestroyOrientationForTest(false);
                Invoke(view, "OnDestroy");
                UnityEngine.Object.DestroyImmediate(view.gameObject);
                view = null;
                var portraitOk = !StoryFlow.LastAppliedLandscape;
                var view2 = BuildUiView(out body, out font);
                SetField(view2, "_library", library);
                SetField(view2, "_builtinBook", builtin);
                Invoke(view2, "StartChapter", evening, 0, null, false);
                if (view2.IsTyping) view2.Advance();
                view2.OpenWorkbenchForTest();
                var v2Open = view2.IsWorkbenchOpen;
                view2.SetWorkbenchDestroyOrientationForTest(true);
                Invoke(view2, "OnDestroy");
                UnityEngine.Object.DestroyImmediate(view2.gameObject);
                var landscapeOk = StoryFlow.LastAppliedLandscape;
                StoryFlow.ApplyOrientation(true);
                Check(report, "workbenchP2.onDestroyRestoresTargetOrientation",
                    portraitOk && landscapeOk,
                    "portrait=" + portraitOk + " landscape=" + landscapeOk + " v2Open=" + v2Open);
            }
            finally
            {
                if (view != null && view.IsWorkbenchOpen)
                {
                    if (view.WorkbenchConfirmOpenForTest) view.WorkbenchConfirmForTest(true);
                    view.RequestCloseWorkbenchForTest();
                    if (view.WorkbenchConfirmOpenForTest) view.WorkbenchConfirmForTest(true);
                }
                StoryFlow.ApplyOrientation(true);
                StoryImageLibrary.ClearCaches();
            }
        }
    }
}
