using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DeskPet.Story;
using DeskPet.UI;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace DeskPet.EditorTools
{
    public static partial class StoryV2SelfTest
    {
        private static void RunWorkbenchPageLayoutCases(Report report, string workDir, StoryBook builtin)
        {
            SettingsStore.SetFilePathForTest(Path.Combine(workDir, "pagefix-settings.json"));
            SettingsStore.ResetToDefaults();
            SettingsStore.Save();
            StoryStorage.SetDataRootForTest(Path.Combine(workDir, "pagefix-story"));
            StoryStorage.TestFailStep = null;
            StoryProgressStore.SetFilePathForTest(Path.Combine(workDir, "pagefix-progress.json"));
            StoryProgressStore.Clear();
            StoryImageLibrary.SetRootForTest(Path.Combine(workDir, "pagefix-lib"));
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
                view.ClickWorkbenchButtonForTest("WbNodeToggle_0");

                var input0 = view.WorkbenchInputForTest("WbPageInput_0_0");
                var initialHeight = input0.GetComponent<RectTransform>().sizeDelta.y;
                var initialBuiltinHeightOk = initialHeight > 120f; // 内置 s1 第一屏长文不再锁死 150
                var exprBeforeY = view.WorkbenchObjectForTest("WbExprCol_0")
                    .GetComponent<RectTransform>().position.y;

                // 输入中不重建、不丢焦点引用；自动增高在失焦后应用
                var eightLines = string.Join("\n", Enumerable.Range(1, 8)
                    .Select(i => "第" + i + "行正文内容，用来验证输入框按内容自动增高。").ToArray());
                input0.text = eightLines;
                var sameInputRefWhileTyping = ReferenceEquals(input0,
                    view.WorkbenchInputForTest("WbPageInput_0_0"));
                var heightWhileTyping = input0.GetComponent<RectTransform>().sizeDelta.y;
                view.WorkbenchApplyDeferredReflowForTest();
                var inputAfter = view.WorkbenchInputForTest("WbPageInput_0_0");
                var grownHeight = inputAfter.GetComponent<RectTransform>().sizeDelta.y;
                var exprAfterY = view.WorkbenchObjectForTest("WbExprCol_0")
                    .GetComponent<RectTransform>().position.y;
                var grewNormal = grownHeight > initialHeight && grownHeight <= 460.5f
                    && exprAfterY < exprBeforeY - 20f && heightWhileTyping == initialHeight
                    && sameInputRefWhileTyping;
                Check(report, "workbenchUi.pageAutoGrowAndLiveInputStable",
                    initialBuiltinHeightOk && grewNormal,
                    "initial=" + initialHeight.ToString("F0") + " typing=" + heightWhileTyping.ToString("F0")
                    + " grown=" + grownHeight.ToString("F0") + " exprY=" + exprBeforeY.ToString("F0")
                    + "/" + exprAfterY.ToString("F0") + " sameRef=" + sameInputRefWhileTyping);

                // 滚动位置与辅助滑杆在自动增高后保持有效
                view.SetWorkbenchNormalizedScrollForTest(0.35f);
                var scrollBefore = view.WorkbenchNormalizedScrollForTest;
                var huge = new string('长', 8000);
                view.WorkbenchSetInputForTest("WbPageInput_0_0", huge);
                view.WorkbenchApplyDeferredReflowForTest();
                var scrollAfter = view.WorkbenchNormalizedScrollForTest;
                var wbBar = view.WorkbenchScrollbarForTest;
                var cappedHeight = view.WorkbenchInputForTest("WbPageInput_0_0")
                    .GetComponent<RectTransform>().sizeDelta.y;
                var scrollStable = Mathf.Abs(scrollAfter - scrollBefore) < 0.1f
                    && wbBar != null && wbBar.gameObject.activeSelf && wbBar.size > 0f && wbBar.size < 1f;

                // 超过上限：输入框封顶 + 查看全文入口；8000 字不撑爆布局且可滚动查看
                var fullButton = view.WorkbenchButtonForTest("WbPageFull_0_0");
                var buttonOk = fullButton != null && view.WorkbenchButtonTextForTest("WbPageFull_0_0") == "查看全文";
                if (fullButton != null) view.ClickWorkbenchButtonForTest("WbPageFull_0_0");
                var viewerOpen = view.WorkbenchPageViewerOpenForTest;
                var viewerTextOk = view.WorkbenchPageViewerTextForTest.Length == 8000;
                var viewerBar = view.WorkbenchPageViewerScrollbarForTest;
                var viewerScrollOk = viewerBar != null && viewerBar.gameObject.activeSelf
                    && viewerBar.size > 0f && viewerBar.size < 1f;
                view.ClickWorkbenchButtonForTest("WbPageViewerClose");
                var viewerClosed = !view.WorkbenchPageViewerOpenForTest;
                Check(report, "workbenchUi.pageLongCappedAndFullTextViewer",
                    cappedHeight <= 460.5f && cappedHeight >= 400f && buttonOk
                    && viewerOpen && viewerTextOk && viewerScrollOk && viewerClosed && scrollStable,
                    "capped=" + cappedHeight.ToString("F0") + " btn=" + buttonOk
                    + " viewer=" + viewerOpen + "/" + viewerTextOk + "/" + viewerScrollOk + "/" + viewerClosed
                    + " scroll=" + scrollBefore.ToString("F2") + "/" + scrollAfter.ToString("F2")
                    + " bar=" + (wbBar != null ? wbBar.size.ToString("F2") : "null"));

                // 符号按钮垂直居中（与 StoryView symbolTextOffsetY 一致）；普通文字按钮不动
                var layout = SettingsLayout.Load();
                var symbolOffset = layout.symbolTextOffsetY;
                Func<string, float> symbolY = name =>
                {
                    var b = view.WorkbenchButtonForTest(name);
                    if (b == null) return -999f;
                    var t = b.GetComponentInChildren<Text>(true);
                    return t != null ? t.rectTransform.anchoredPosition.y : -999f;
                };
                Func<string, bool> symbolGeometry = name =>
                {
                    var b = view.WorkbenchButtonForTest(name);
                    var t = b != null ? b.GetComponentInChildren<Text>(true) : null;
                    return t != null && t.alignByGeometry == layout.symbolAlignByGeometry;
                };
                var closeY = symbolY("WbClose");
                var saveY = symbolY("WbSave");
                var upY = symbolY("WbNodeUp_0");
                view.ClickWorkbenchButtonForTest("WbMore");
                var sheetCloseY = symbolY("WbSheetClose");
                view.ClickWorkbenchButtonForTest("WbSheetClose");
                view.ClickWorkbenchButtonForTest("WbChapters");
                var chapterCloseY = symbolY("WbChapterClose");
                view.ClickWorkbenchButtonForTest("WbChapterClose");
                view.OpenWorkbenchTextForTest(false);
                var textCloseY = symbolY("WbTextClose");
                view.ClickWorkbenchButtonForTest("WbTextClose");
                var symbolOk = Mathf.Abs(closeY - symbolOffset) < 0.1f
                    && Mathf.Abs(sheetCloseY - symbolOffset) < 0.1f
                    && Mathf.Abs(chapterCloseY - symbolOffset) < 0.1f
                    && Mathf.Abs(textCloseY - symbolOffset) < 0.1f
                    && Mathf.Abs(upY - symbolOffset) < 0.1f
                    && Mathf.Abs(saveY) < 0.01f
                    && symbolGeometry("WbClose") && symbolGeometry("WbSheetClose")
                    && symbolGeometry("WbChapterClose") && symbolGeometry("WbTextClose");
                Check(report, "workbenchUi.symbolButtonsCentered", symbolOk,
                    "offset=" + symbolOffset.ToString("F1") + " close=" + closeY.ToString("F1")
                    + " sheet=" + sheetCloseY.ToString("F1") + " chapter=" + chapterCloseY.ToString("F1")
                    + " text=" + textCloseY.ToString("F1") + " up=" + upY.ToString("F1")
                    + " save=" + saveY.ToString("F1"));
            }
            finally
            {
                if (view != null && view.IsWorkbenchOpen)
                {
                    if (view.WorkbenchConfirmOpenForTest) view.WorkbenchConfirmForTest(true);
                    view.RequestCloseWorkbenchForTest();
                    if (view.WorkbenchConfirmOpenForTest) view.WorkbenchConfirmForTest(true);
                }
                StoryImageLibrary.ClearCaches();
            }
        }
    }
}
