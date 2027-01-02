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
        private static void RunWorkbenchCases(Report report, string workDir)
        {
            var fixtureDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..",
                "docs", "fixtures", "story"));
            var fixtureJson = File.ReadAllText(Path.Combine(fixtureDir, "剧情-星期天的姜茶.json"), Encoding.UTF8);
            var builtin = StoryDataLoader.LoadSync();
            var fixtureChapter = StoryImportValidator.Audit(fixtureJson).Book.GetChapter("ch1");

            var roundtripErrors = new List<string>();
            foreach (var chapterId in new[] { "evening", "night", "rain", "sunday" })
            {
                RoundtripDraft(builtin.GetChapter(chapterId), roundtripErrors, "builtin/" + chapterId);
            }
            RoundtripDraft(fixtureChapter, roundtripErrors, "fixture");
            Check(report, "workbench.pureRoundtripBuiltinFixture",
                roundtripErrors.Count == 0, string.Join("; ", roundtripErrors.ToArray()));

            var edge = new StoryChapter { Id = "ch1", Title = "空白与清除", Start = "s1", HasGoodAt = false, GoodAt = 9 };
            var e1 = new StoryNode { Id = "s1", HasExpr = true, Expr = "", HasBg = true, Bg = "", HasNext = true, Next = "end:good" };
            e1.SetPages(new[] { "一屏", "二屏", "三屏" });
            var e2 = new StoryNode { Id = "s2", HasExpr = true, Expr = "脸红", HasBg = true, Bg = "图A", HasNext = true, Next = "s3" };
            e2.SetPages(new[] { "普通" });
            e2.Choices.Add(new StoryChoice { Label = "选", Bond = -2, Expr = "＞＜", Say = "台词", Next = "end:normal" });
            var e3 = new StoryNode { Id = "s3", HasNext = true, Next = "end" };
            e3.SetPages(new[] { "继续" });
            edge.Nodes["s1"] = e1; edge.Nodes["s2"] = e2; edge.Nodes["s3"] = e3;
            edge.NodeOrder.Add("s1"); edge.NodeOrder.Add("s2"); edge.NodeOrder.Add("s3");
            edge.Endings["good"] = new StoryEnding { Id = "good", Title = "好", Text = "" };
            edge.Endings["normal"] = new StoryEnding { Id = "normal", Title = "普通", Text = "N", Expr = "", Say = "S" };
            RoundtripDraft(edge, roundtripErrors, "edge");
            var edgeJson = StoryJson.SerializeChapter(StoryDraftConverter.BuildChapter(StoryDraftConverter.FromChapter(edge)));
            var edgeBuilt = StoryDraftConverter.BuildChapter(StoryDraftConverter.FromChapter(edge));
            var edgeOk = roundtripErrors.Count == 0
                && StoryImportValidator.Audit(edgeJson).Status == StoryImportAuditStatus.New
                && !edgeJson.Contains("\"goodAt\"")
                && !edgeBuilt.Nodes["s2"].HasNext && edgeBuilt.Nodes["s2"].Choices.Count == 1
                && edgeBuilt.Nodes["s1"].HasExpr && edgeBuilt.Nodes["s1"].Expr == string.Empty
                && edgeBuilt.Nodes["s1"].HasBg && edgeBuilt.Nodes["s1"].Bg == string.Empty
                && edgeBuilt.Nodes["s1"].GetPages().Length == 3;
            Check(report, "workbench.pureFieldPresenceAndChoices", edgeOk,
                "roundtrip=" + string.Join(";", roundtripErrors.ToArray()) + " jsonHasGoodAt=" + edgeJson.Contains("\"goodAt\""));

            var fallback = new StoryDraft
            {
                Title = "   ", Start = "", HasGoodAt = false, GoodAt = 9,
                Nodes = new List<StoryDraftNode>
                {
                    new StoryDraftNode { Id = "s1", Pages = new List<string> { "A" }, HasNext = true, Next = "end" },
                    new StoryDraftNode
                    {
                        Id = "s2", Pages = new List<string> { "B" }, HasNext = true, Next = "end",
                        Choices = new List<StoryDraftChoice>
                        {
                            new StoryDraftChoice { Label = "L", Next = "end", Bond = 1, Expr = "E", Say = "S" }
                        }
                    }
                },
                Endings = new List<StoryDraftEnding> { new StoryDraftEnding { Id = "good", Title = "好", Text = "" } }
            };
            var fbChapter = StoryDraftConverter.BuildChapter(fallback);
            var fbJson = StoryJson.SerializeChapter(fbChapter);
            var fbOk = fbChapter.Title == "我的章节" && fbChapter.Start == "s1" && !fbChapter.HasGoodAt
                && !fbJson.Contains("goodAt") && !fbChapter.Nodes["s2"].HasNext
                && StoryImportValidator.Audit(fbJson).Status == StoryImportAuditStatus.New;
            Check(report, "workbench.pureFallbacksAndJson", fbOk,
                "title=" + fbChapter.Title + " start=" + fbChapter.Start + " hasGoodAt=" + fbChapter.HasGoodAt);

            var idDraft = new StoryDraft
            {
                Nodes = new List<StoryDraftNode> { new StoryDraftNode { Id = "s1" }, new StoryDraftNode { Id = "s3" } },
                Endings = new List<StoryDraftEnding> { new StoryDraftEnding { Id = "good" }, new StoryDraftEnding { Id = "ending1" } }
            };
            string qText; int qs, qe;
            var qWrap = StoryDraftQuotes.Apply("abcd", 1, 3, out qText, out qs, out qe)
                && qText == "a「bc」d" && qs == 2 && qe == 4;
            var qInsert = StoryDraftQuotes.Apply("ab", 1, 1, out qText, out qs, out qe)
                && qText == "a「」b" && qs == 2 && qe == 2;
            var qDup = StoryDraftQuotes.Apply("「ab」c", 0, 4, out qText, out qs, out qe) == false
                && qText == "「ab」c";
            var idOk = StoryDraftConverter.NextNodeId(idDraft) == "s2"
                && StoryDraftConverter.NextEndingId(idDraft) == "ending2";
            Check(report, "workbench.pureIdsAndQuotes", idOk && qWrap && qInsert && qDup,
                "id=" + idOk + " wrap=" + qWrap + " insert=" + qInsert + " dup=" + qDup);

            var newDraft = StoryDraftConverter.NewDraft();
            var newValidate = StoryDraftValidator.Validate(newDraft);
            var newStructureOk = newDraft.Nodes.Count == 1 && newDraft.Nodes[0].Id == "s1"
                && newDraft.Endings.Count == 2 && newDraft.Endings[0].Id == "good"
                && newDraft.Endings[1].Id == "normal" && newDraft.GoodAt == 9
                && !newValidate.Ok && newValidate.Error.Contains("不能为空");
            var validDraft = StoryDraftConverter.NewDraft();
            validDraft.Nodes[0].Pages[0] = "正文";
            validDraft.Nodes[0].Choices.Add(new StoryDraftChoice { Label = "去好结局", Next = "end:good", Bond = 1, Say = "好" });
            var validateOk1 = StoryDraftValidator.Validate(validDraft).Ok;
            validDraft.Endings.RemoveAll(x => x.Id == "good");
            var validateMissing = StoryDraftValidator.Validate(validDraft);
            validDraft.Endings.Add(new StoryDraftEnding { Id = "good", Title = "好", Text = "" });
            var validateFixed = StoryDraftValidator.Validate(validDraft);
            Check(report, "workbench.pureValidation",
                newStructureOk && validateOk1 && !validateMissing.Ok
                && validateMissing.Error.Contains("end:good") && validateFixed.Ok,
                "new=" + newStructureOk + " first=" + validateOk1 + " err=" + validateMissing.Error
                + " fixed=" + validateFixed.Ok);

            StoryStorage.SetDataRootForTest(Path.Combine(workDir, "wb-pure-story"));
            StoryProgressStore.SetFilePathForTest(Path.Combine(workDir, "wb-pure-progress.json"));
            StoryProgressStore.Clear();
            StoryImageLibrary.SetRootForTest(Path.Combine(workDir, "wb-pure-lib"));
            StoryImageLibrary.ClearCaches();
            var srcPng = Path.Combine(workDir, "wb-pure-src", "source.png");
            Directory.CreateDirectory(Path.GetDirectoryName(srcPng));
            CreatePngFile(srcPng, 16, 16, false);
            var imgOutcome = StoryImageLibrary.Import(new[] { srcPng });
            var libIndexBefore = File.ReadAllText(Path.Combine(workDir, "wb-pure-lib", "index.json"), Encoding.UTF8);
            StoryProgressStore.Save(new StoryProgressEntry { storyId = "other-story", chapter = "ch1", node = "x" });
            StoryProgressStore.Save(new StoryProgressEntry { storyId = "user-old", chapter = "ch1", node = "s2" });
            var saveDraft = StoryDraftConverter.NewDraft();
            saveDraft.Title = "工作台故事";
            saveDraft.Nodes[0].Pages[0] = "第一段";
            string newId, newChapterId, saveErr;
            var created = StoryUserStore.SaveWorkbenchChapter(null, saveDraft.Title,
                StoryDraftConverter.BuildChapter(saveDraft), out newId, out newChapterId, out saveErr);
            var usersAfterCreate = StoryUserStore.LoadAll();
            var createdOk = created && !string.IsNullOrEmpty(newId) && newId != StoryLibraryConstants.BuiltinId
                && newChapterId == "ch1" && usersAfterCreate.Count == 1 && usersAfterCreate[0].Id == newId
                && usersAfterCreate[0].Title == "工作台故事" && usersAfterCreate[0].Book.Count == 1
                && usersAfterCreate[0].Book.GetChapter("ch1").GetNode("s1").GetPages()[0] == "第一段";
            var updateDraft = StoryDraftConverter.FromChapter(usersAfterCreate[0].Book.GetChapter("ch1"));
            updateDraft.Title = "工作台故事改";
            updateDraft.Nodes[0].Pages[0] = "改后的第一段";
            string updId, updChapterId, updErr;
            var updated = StoryUserStore.SaveWorkbenchChapter(newId, updateDraft.Title,
                StoryDraftConverter.BuildChapter(updateDraft), out updId, out updChapterId, out updErr);
            var usersAfterUpdate = StoryUserStore.LoadAll();
            var libIndexAfter = File.ReadAllText(Path.Combine(workDir, "wb-pure-lib", "index.json"), Encoding.UTF8);
            var updateOk = updated && updId == newId && updChapterId == newChapterId
                && usersAfterUpdate.Count == 1 && usersAfterUpdate[0].Title == "工作台故事改"
                && usersAfterUpdate[0].Book.GetChapter("ch1").GetNode("s1").GetPages()[0] == "改后的第一段"
                && libIndexBefore == libIndexAfter && StoryProgressStore.Load("other-story", "ch1") != null;
            string new2Id, new2Chapter, err2;
            var created2 = StoryUserStore.SaveWorkbenchChapter(null, "第二本",
                StoryDraftConverter.BuildChapter(saveDraft), out new2Id, out new2Chapter, out err2);
            var usersAfterSecond = StoryUserStore.LoadAll();
            var independentOk = created2 && new2Id != newId && usersAfterSecond.Count == 2
                && usersAfterSecond.Exists(x => x.Id == newId && x.Title == "工作台故事改")
                && usersAfterSecond.Exists(x => x.Id == new2Id && x.Title == "第二本");
            StoryProgressStore.Save(new StoryProgressEntry { storyId = newId, chapter = "ch1", node = "s1", page = 1 });
            StoryProgressStore.DeleteChapter(newId, "ch1");
            var progressOk = StoryProgressStore.Load(newId, "ch1") == null
                && StoryProgressStore.Load("other-story", "ch1") != null
                && StoryProgressStore.Load("user-old", "ch1") != null;
            Check(report, "workbench.pureSaveCopyUpdateIndependent",
                createdOk && updateOk && independentOk && progressOk,
                "create=" + createdOk + " update=" + updateOk + " independent=" + independentOk
                + " progress=" + progressOk + " err=" + saveErr + "/" + updErr + "/" + err2);

            RunWorkbenchUiCases(report, workDir, builtin);
            RunWorkbenchEndingCollapseCases(report, workDir, builtin);
            RunWorkbench3BCases(report, workDir, builtin);
            RunWorkbenchPageLayoutCases(report, workDir, builtin);
            RunWorkbenchP2Cases(report, workDir, builtin);
            RunWorkbenchOcclusionAndCacheCases(report, workDir, builtin);
            RunColorPresetUiCases(report, workDir, builtin);
        }

        private static void RunWorkbenchEndingCollapseCases(Report report, string workDir, StoryBook builtin)
        {
            SettingsStore.SetFilePathForTest(Path.Combine(workDir, "wb-ending-settings.json"));
            SettingsStore.ResetToDefaults();
            SettingsStore.Save();
            StoryStorage.SetDataRootForTest(Path.Combine(workDir, "wb-ending-story"));
            StoryStorage.TestFailStep = null;
            StoryProgressStore.SetFilePathForTest(Path.Combine(workDir, "wb-ending-progress.json"));
            StoryProgressStore.Clear();
            StoryImageLibrary.SetRootForTest(Path.Combine(workDir, "wb-ending-lib"));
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
                var draft = view.WorkbenchDraftForTest;
                var ending0 = draft.Endings[0].Id;
                var cardRect = view.WorkbenchObjectForTest("WbEndingCard_0") != null
                    ? view.WorkbenchObjectForTest("WbEndingCard_0").GetComponent<RectTransform>() : null;
                var defaultCollapsed = view.WorkbenchEndingExpandedCountForTest == 0
                    && !view.IsWorkbenchEndingExpandedForTest(ending0)
                    && view.WorkbenchInputForTest("WbEndingTitle_0") == null
                    && view.WorkbenchTextForTest("WbEndingIdLabel_0") != null
                    && view.WorkbenchTextForTest("WbEndingIdLabel_0").text.Contains("只读")
                    && view.WorkbenchButtonForTest("WbEndingToggle_0") != null
                    && view.WorkbenchButtonTextForTest("WbEndingToggle_0").StartsWith("▸")
                    && view.WorkbenchButtonTextForTest("WbEndingToggle_0").Contains("结局 " + ending0)
                    && view.WorkbenchEndingHeightForTest(0) >= 80f
                    && view.WorkbenchEndingHeightForTest(0) <= 100f
                    && cardRect != null
                    && Mathf.Abs(cardRect.rect.height - view.WorkbenchEndingHeightForTest(0)) < 1f;
                Check(report, "workbenchEnding.defaultCollapsed", defaultCollapsed,
                    "count=" + view.WorkbenchEndingExpandedCountForTest
                    + " toggle=" + view.WorkbenchButtonTextForTest("WbEndingToggle_0")
                    + " height=" + view.WorkbenchEndingHeightForTest(0).ToString("F1")
                    + " rect=" + (cardRect != null ? cardRect.rect.height.ToString("F1") : "null"));

                var undoBeforeToggle = view.WorkbenchUndoCountForTest;
                var dirtyBeforeToggle = view.WorkbenchDirtyForTest;
                view.ClickWorkbenchButtonForTest("WbEndingToggle_0");
                var expandedRect = view.WorkbenchObjectForTest("WbEndingCard_0") != null
                    ? view.WorkbenchObjectForTest("WbEndingCard_0").GetComponent<RectTransform>() : null;
                var expanded = view.IsWorkbenchEndingExpandedForTest(ending0)
                    && view.WorkbenchButtonTextForTest("WbEndingToggle_0").StartsWith("▾")
                    && view.WorkbenchInputForTest("WbEndingTitle_0") != null
                    && view.WorkbenchInputForTest("WbEndingText_0") != null
                    && view.WorkbenchEndingHeightForTest(0) > 400f
                    && expandedRect != null
                    && Mathf.Abs(expandedRect.rect.height - view.WorkbenchEndingHeightForTest(0)) < 1f
                    && !view.WorkbenchDragActiveForTest
                    && view.WorkbenchUndoCountForTest == undoBeforeToggle
                    && view.WorkbenchDirtyForTest == dirtyBeforeToggle;
                Check(report, "workbenchEnding.toggleExpandNoDrag", expanded,
                    "expanded=" + view.IsWorkbenchEndingExpandedForTest(ending0)
                    + " height=" + view.WorkbenchEndingHeightForTest(0).ToString("F1")
                    + " undo=" + view.WorkbenchUndoCountForTest);

                view.WorkbenchSetInputForTest("WbEndingTitle_0", "折叠改标题");
                view.WorkbenchSetInputForTest("WbEndingSay_0", "折叠改台词");
                view.WorkbenchSetInputForTest("WbEndingText_0", "折叠改正文");
                var edited = view.WorkbenchDraftForTest.Endings[0];
                var builtChapter = StoryDraftConverter.BuildChapter(view.WorkbenchDraftForTest);
                var builtEnding = builtChapter.GetEnding("good");
                var builtJson = StoryJson.SerializeChapter(builtChapter);
                var editOk = edited.Title == "折叠改标题" && edited.Say == "折叠改台词"
                    && edited.Text == "折叠改正文"
                    && builtEnding != null && builtEnding.Title == "折叠改标题"
                    && builtEnding.Say == "折叠改台词" && builtEnding.Text == "折叠改正文"
                    && StoryImportValidator.Audit(builtJson).Status != StoryImportAuditStatus.Invalid;
                Check(report, "workbenchEnding.expandedEditExportValidation", editOk,
                    "title=" + edited.Title + " built=" + (builtEnding != null ? builtEnding.Title : "null"));

                // 折叠再恢复后字段仍在；折叠不创建输入框
                view.ClickWorkbenchButtonForTest("WbEndingToggle_0");
                var collapsedAgain = !view.IsWorkbenchEndingExpandedForTest(ending0)
                    && view.WorkbenchInputForTest("WbEndingTitle_0") == null
                    && view.WorkbenchEndingHeightForTest(0) >= 80f
                    && view.WorkbenchEndingHeightForTest(0) <= 100f;
                view.ClickWorkbenchButtonForTest("WbEndingToggle_0");
                var fieldsKept = view.WorkbenchDraftForTest.Endings[0].Title == "折叠改标题"
                    && view.WorkbenchInputForTest("WbEndingTitle_0") != null;

                var noEndingQuoteButtons = view.WorkbenchButtonForTest("WbEndingTitleQuote_0") == null
                    && view.WorkbenchButtonForTest("WbEndingSayQuote_0") == null
                    && view.WorkbenchButtonForTest("WbEndingTextQuote_0") == null;
                view.WorkbenchSetInputForTest("WbEndingTitle_0", "标题测试");
                view.WorkbenchSetInputForTest("WbEndingSay_0", "台词测试");
                view.WorkbenchSetInputForTest("WbEndingText_0", "正文测试");
                view.WorkbenchFocusTextInputForTest("WbEndingTitle_0");
                view.WorkbenchSetInputSelectionForTest("WbEndingTitle_0", 2, 2);
                var endingTitleInput = view.WorkbenchInputForTest("WbEndingTitle_0");
                if (endingTitleInput != null)
                {
                    endingTitleInput.caretPosition = 0;
                    endingTitleInput.selectionAnchorPosition = 0;
                    endingTitleInput.selectionFocusPosition = 0;
                }
                view.ClickWorkbenchKeyboardButtonForTest("WbKbQuote");
                view.WorkbenchFocusTextInputForTest("WbEndingSay_0");
                view.WorkbenchSetInputSelectionForTest("WbEndingSay_0", 2, 2);
                var endingSayInput = view.WorkbenchInputForTest("WbEndingSay_0");
                if (endingSayInput != null)
                {
                    endingSayInput.caretPosition = 0;
                    endingSayInput.selectionAnchorPosition = 0;
                    endingSayInput.selectionFocusPosition = 0;
                }
                view.ClickWorkbenchKeyboardButtonForTest("WbKbQuote");
                view.WorkbenchFocusTextInputForTest("WbEndingText_0");
                view.WorkbenchSetInputSelectionForTest("WbEndingText_0", 2, 2);
                var endingTextInput = view.WorkbenchInputForTest("WbEndingText_0");
                if (endingTextInput != null)
                {
                    endingTextInput.caretPosition = 0;
                    endingTextInput.selectionAnchorPosition = 0;
                    endingTextInput.selectionFocusPosition = 0;
                }
                view.ClickWorkbenchKeyboardButtonForTest("WbKbQuote");
                var endingQuoteOk = noEndingQuoteButtons
                    && view.WorkbenchDraftForTest.Endings[0].Title == "标题「」测试"
                    && view.WorkbenchDraftForTest.Endings[0].Say == "台词「」测试"
                    && view.WorkbenchDraftForTest.Endings[0].Text == "正文「」测试"
                    && view.WorkbenchInputSelectionStartForTest("WbEndingTitle_0") == 3
                    && view.WorkbenchInputSelectionStartForTest("WbEndingSay_0") == 3
                    && view.WorkbenchInputSelectionStartForTest("WbEndingText_0") == 3;
                Check(report, "workbenchEnding.keyboardToolbarQuote", endingQuoteOk,
                    "noCardBtns=" + noEndingQuoteButtons
                    + " title=" + view.WorkbenchDraftForTest.Endings[0].Title
                    + " say=" + view.WorkbenchDraftForTest.Endings[0].Say
                    + " text=" + view.WorkbenchDraftForTest.Endings[0].Text
                    + " sel=" + view.WorkbenchInputSelectionStartForTest("WbEndingTitle_0")
                    + "/" + view.WorkbenchInputSelectionStartForTest("WbEndingSay_0")
                    + "/" + view.WorkbenchInputSelectionStartForTest("WbEndingText_0"));

                // WbToggleAll 同时控制段落与结局；都展开才算全展开
                var labelBeforeAll = view.WorkbenchButtonTextForTest("WbToggleAll");
                view.ClickWorkbenchButtonForTest("WbToggleAll");
                var allExpanded = view.WorkbenchExpandedCountForTest == view.WorkbenchDraftForTest.Nodes.Count
                    && view.WorkbenchEndingExpandedCountForTest == view.WorkbenchDraftForTest.Endings.Count
                    && view.WorkbenchButtonTextForTest("WbToggleAll") == "折叠全部"
                    && view.WorkbenchInputForTest("WbEndingTitle_0") != null
                    && view.WorkbenchInputForTest("WbEndingTitle_1") != null;
                view.ClickWorkbenchButtonForTest("WbToggleAll");
                var allCollapsed = view.WorkbenchExpandedCountForTest == 0
                    && view.WorkbenchEndingExpandedCountForTest == 0
                    && view.WorkbenchButtonTextForTest("WbToggleAll") == "展开全部"
                    && view.WorkbenchInputForTest("WbEndingTitle_0") == null
                    && view.WorkbenchInputForTest("WbEndingTitle_1") == null;
                Check(report, "workbenchEnding.toggleAllNodesAndEndings",
                    collapsedAgain && fieldsKept && labelBeforeAll == "展开全部"
                    && allExpanded && allCollapsed,
                    "label=" + labelBeforeAll + " expanded=" + allExpanded + " collapsed=" + allCollapsed
                    + " nodes=" + view.WorkbenchExpandedCountForTest
                    + " endings=" + view.WorkbenchEndingExpandedCountForTest);

                // 新增结局默认展开；删除清理状态
                var countBeforeAdd = view.WorkbenchDraftForTest.Endings.Count;
                view.ClickWorkbenchButtonForTest("WbAddEnding");
                var addedIndex = view.WorkbenchDraftForTest.Endings.Count - 1;
                var newId = view.WorkbenchDraftForTest.Endings[addedIndex].Id;
                var newExpanded = view.WorkbenchDraftForTest.Endings.Count == countBeforeAdd + 1
                    && view.IsWorkbenchEndingExpandedForTest(newId)
                    && view.WorkbenchInputForTest("WbEndingTitle_" + addedIndex) != null;
                view.ClickWorkbenchButtonForTest("WbEndingDelete_" + addedIndex);
                view.WorkbenchConfirmForTest(true);
                var deletedState = view.WorkbenchDraftForTest.Endings.Count == countBeforeAdd
                    && !view.IsWorkbenchEndingExpandedForTest(newId)
                    && view.WorkbenchEndingExpandedCountForTest == 0;
                Check(report, "workbenchEnding.addExpandedAndDeleteClears", newExpanded && deletedState,
                    "added=" + newExpanded + " deleted=" + deletedState
                    + " count=" + view.WorkbenchEndingExpandedCountForTest);

                // ↑↓ 与拖拽保持展开状态；折叠/展开高度与 rect/top 同步
                view.ClickWorkbenchButtonForTest("WbEndingToggle_0");
                view.ClickWorkbenchButtonForTest("WbEndingDown_0");
                var moved = view.WorkbenchDraftForTest.Endings[1].Id == ending0
                    && view.IsWorkbenchEndingExpandedForTest(ending0)
                    && view.WorkbenchInputForTest("WbEndingTitle_1") != null
                    && view.WorkbenchEndingHeightForTest(1) > 400f
                    && Mathf.Abs(view.WorkbenchEndingTopForTest(1) - view.WorkbenchEndingTopForTest(0)
                        - view.WorkbenchEndingHeightForTest(0) - 18f) < 1f;
                view.ClickWorkbenchButtonForTest("WbEndingUp_1");
                var movedBack = view.WorkbenchDraftForTest.Endings[0].Id == ending0
                    && view.IsWorkbenchEndingExpandedForTest(ending0)
                    && view.WorkbenchInputForTest("WbEndingTitle_0") != null;
                view.WorkbenchDragDropForTest(2, 0, -1, 1, true);
                var dragged = view.WorkbenchDraftForTest.Endings[1].Id == ending0
                    && view.IsWorkbenchEndingExpandedForTest(ending0)
                    && view.WorkbenchInputForTest("WbEndingTitle_1") != null;
                view.ClickWorkbenchButtonForTest("WbEndingToggle_1");
                var collapseAtNewIndex = !view.IsWorkbenchEndingExpandedForTest(ending0)
                    && view.WorkbenchInputForTest("WbEndingTitle_1") == null
                    && view.WorkbenchEndingHeightForTest(1) >= 80f
                    && view.WorkbenchEndingHeightForTest(1) <= 100f;
                Check(report, "workbenchEnding.moveDragPreserveStateAndRects",
                    moved && movedBack && dragged && collapseAtNewIndex,
                    "moved=" + moved + " back=" + movedBack + " dragged=" + dragged
                    + " collapse=" + collapseAtNewIndex);

                // 打开/新建/重建清空结局折叠状态；无结局时 ToggleAll 不崩
                view.WorkbenchNewDraftImmediateForTest();
                var newDraftCollapsed = view.WorkbenchEndingExpandedCountForTest == 0
                    && view.WorkbenchInputForTest("WbEndingTitle_0") == null
                    && view.WorkbenchButtonTextForTest("WbEndingToggle_0").StartsWith("▸");
                view.WorkbenchDraftForTest.Endings.Clear();
                Invoke(view, "RebuildWorkbenchCards", false);
                view.ClickWorkbenchButtonForTest("WbToggleAll");
                var noEndingExpanded = view.WorkbenchEndingExpandedCountForTest == 0
                    && view.WorkbenchExpandedCountForTest == view.WorkbenchDraftForTest.Nodes.Count;
                view.ClickWorkbenchButtonForTest("WbToggleAll");
                var noEndingCollapsed = view.WorkbenchEndingExpandedCountForTest == 0
                    && view.WorkbenchExpandedCountForTest == 0;
                Check(report, "workbenchEnding.clearAndNoEndingSafe",
                    newDraftCollapsed && noEndingExpanded && noEndingCollapsed,
                    "new=" + newDraftCollapsed + " expanded=" + noEndingExpanded
                    + " collapsed=" + noEndingCollapsed);
            }
            finally
            {
                if (view != null && view.IsWorkbenchOpen)
                {
                    view.RequestCloseWorkbenchForTest();
                    if (view.WorkbenchConfirmOpenForTest) view.WorkbenchConfirmForTest(true);
                }

                SettingsStore.ResetTestHooks();
                SettingsStore.ClearFilePathForTest();
                StoryStorage.ResetDataRootForTest();
                StoryStorage.TestFailStep = null;
                StoryProgressStore.ResetFilePathForTest();
                StoryImageLibrary.ClearCaches();
                StoryJsonPicker.ResetTestHooks();
                StoryBackgroundPicker.ResetTestHooks();
                StoryImagePicker.ResetTestHooks();
                StoryFonts.ClearCacheForTest();
                if (body != null) UnityEngine.Object.DestroyImmediate(body.gameObject);
                if (view != null) UnityEngine.Object.DestroyImmediate(view.gameObject);
            }
        }

        private static void RunWorkbenchUiCases(Report report, string workDir, StoryBook builtin)
        {
            SettingsStore.SetFilePathForTest(Path.Combine(workDir, "wb-ui-settings.json"));
            SettingsStore.ResetToDefaults();
            SettingsStore.Save();
            StoryStorage.SetDataRootForTest(Path.Combine(workDir, "wb-ui-story"));
            StoryStorage.TestFailStep = null;
            StoryProgressStore.SetFilePathForTest(Path.Combine(workDir, "wb-ui-progress.json"));
            StoryProgressStore.Clear();
            StoryImageLibrary.SetRootForTest(Path.Combine(workDir, "wb-ui-lib"));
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
                var nodeBefore = view.Runner.Node != null ? view.Runner.Node.Id : "?";
                view.OpenMenu();
                var wbButton = view.FindMenuButtonForTest("Workbench");
                var menuHasWorkbench = wbButton != null && view.HasWorkbenchButtonForTest();
                if (wbButton != null) wbButton.onClick.Invoke();
                var copyTitle = view.WorkbenchDraftForTest != null ? view.WorkbenchDraftForTest.Title : string.Empty;
                var opened = view.IsWorkbenchOpen && view.WorkbenchDraftIsCopyForTest
                    && copyTitle.EndsWith("（副本）", StringComparison.Ordinal)
                    && view.WorkbenchInfoForTest.Contains("副本")
                    && view.WorkbenchStatusForTest.StartsWith("✓")
                    && view.Runner != null && view.Runner.Node != null && view.Runner.Node.Id == nodeBefore;
                Check(report, "workbenchUi.openBuiltinCopyNoAdvance", menuHasWorkbench && opened,
                    "menu=" + menuHasWorkbench + " open=" + view.IsWorkbenchOpen + " copy=" + copyTitle
                    + " info=" + view.WorkbenchInfoForTest + " status=" + view.WorkbenchStatusForTest);

                // 3B 工具行/顶栏/卡片/滑杆。
                var requiredToolButtons = new[] { "WbUndo", "WbRedo", "WbNew", "WbTemplate", "WbChapters",
                    "WbReload", "WbPaste", "WbSource", "WbImageLibrary", "WbExportMd", "WbExportJson", "WbToggleAll" };
                var missing3b = requiredToolButtons.Where(n => view.WorkbenchButtonForTest(n) == null).ToArray();
                var saveBtn = view.WorkbenchButtonForTest("WbSave");
                var savePlayBtn = view.WorkbenchButtonForTest("WbSavePlay");
                var moreBtn = view.WorkbenchButtonForTest("WbMore");
                var libToolBtn = view.WorkbenchButtonForTest("WbImageLibrary");
                var toggleToolBtn = view.WorkbenchButtonForTest("WbToggleAll");
                var toolXs = requiredToolButtons.Select(n => view.WorkbenchButtonForTest(n) != null
                    ? view.WorkbenchButtonForTest(n).GetComponent<RectTransform>().anchoredPosition.x : -1f).ToArray();
                var toolOrderOk = true;
                for (var ti = 1; ti < toolXs.Length; ti++) if (toolXs[ti] <= toolXs[ti - 1]) toolOrderOk = false;
                var toolHeightsOk = requiredToolButtons.All(n => view.WorkbenchButtonForTest(n) != null
                    && Mathf.Abs(view.WorkbenchButtonForTest(n).GetComponent<RectTransform>().sizeDelta.y - 62f) < 1f);
                var nodeDragHandle = view.WorkbenchObjectForTest("WbNodeDrag_0");
                var endingDragHandle = view.WorkbenchObjectForTest("WbEndingDrag_0");
                var saveCol = saveBtn != null ? saveBtn.GetComponent<Image>().color : Color.clear;
                var toolCol = libToolBtn != null ? libToolBtn.GetComponent<Image>().color : Color.clear;
                var info = view.WorkbenchInfoForTest;
                var statusRect = view.WorkbenchTextForTest("WbStatus") != null
                    ? view.WorkbenchTextForTest("WbStatus").rectTransform : null;
                var toggleRect = toggleToolBtn != null ? (RectTransform)toggleToolBtn.transform : null;
                var toolScroll = view.WorkbenchToolScrollForTest;
                var chapterLabels = string.Join("|", view.WorkbenchButtonTextForTest("WbStartPicker"),
                    view.WorkbenchTextForTest("WbChapterHint") != null ? view.WorkbenchTextForTest("WbChapterHint").text : "");
                var endingIdInput = view.WorkbenchInputForTest("WbEndingId_0");
                var endingIdLabel = view.WorkbenchTextForTest("WbEndingIdLabel_0");
                var wbBar = view.WorkbenchScrollbarForTest;
                var menuBar = view.MenuScrollbarForTest;
                var layoutOk = missing3b.Length == 0 && saveBtn != null && savePlayBtn != null
                    && view.WorkbenchButtonTextForTest("WbSave") == "保存"
                    && view.WorkbenchButtonTextForTest("WbSavePlay") == "保存并试玩"
                    && saveCol.b > 0.6f && saveCol.g > 0.3f
                    && toolCol.b < 0.5f && toolCol.g < 0.3f
                    && moreBtn != null && view.WorkbenchButtonTextForTest("WbMore").Contains("更多")
                    && libToolBtn != null && toggleToolBtn != null
                    && libToolBtn.name == "WbImageLibrary" && toggleToolBtn.name == "WbToggleAll"
                    && toolOrderOk && toolHeightsOk
                    && nodeDragHandle != null && endingDragHandle != null
                    && toolScroll != null && toolScroll.horizontal && !toolScroll.vertical
                    && info.Contains("基于内置") && info.Contains("副本") && info.Contains("不改内置")
                    && info.Contains("未保存")
                    && statusRect != null && toggleRect != null && statusRect.position.y < toggleRect.position.y
                    && view.WorkbenchStatusForTest.StartsWith("✓")
                    && view.WorkbenchTextForTest("WbChapterHint") != null
                    && view.WorkbenchTextForTest("WbChapterHint").text == "没写结局的末段按羁绊走 good / normal"
                    && endingIdInput == null && endingIdLabel != null && endingIdLabel.text.Contains("只读")
                    && wbBar != null && wbBar.gameObject.activeSelf && wbBar.size > 0f && wbBar.size < 1f
                    && wbBar.handleRect != null
                    && menuBar != null && menuBar.gameObject.activeSelf;
                Check(report, "workbenchUi.layout3AAndScrollbars", layoutOk,
                    "missing3b=" + string.Join(",", missing3b) + " order=" + toolOrderOk
                    + " heights=" + toolHeightsOk + " info=" + info
                    + " saveCol=" + saveCol + " toolCol=" + toolCol
                    + " toolScroll=" + (toolScroll != null) + " statusY=" + (statusRect != null)
                    + " wbBar=" + (wbBar != null ? wbBar.size.ToString("F2") : "null")
                    + " menuBar=" + (menuBar != null) + " endingIdInput=" + (endingIdInput != null));

                // 重新载入 dirty 取消/确认（3A 不显示入口，走内部测试钩子，不回归语义）。
                view.WorkbenchSetInputForTest("WbTitleInput", "篡改标题");
                view.RequestReloadWorkbenchForTest();
                var reloadConfirm = view.WorkbenchConfirmOpenForTest;
                view.WorkbenchConfirmForTest(false);
                var cancelReloadOk = view.IsWorkbenchOpen && view.WorkbenchDraftForTest.Title == "篡改标题";
                view.RequestReloadWorkbenchForTest();
                view.WorkbenchConfirmForTest(true);
                var reloadOk = view.WorkbenchDraftForTest.Title == copyTitle
                    && !view.WorkbenchDirtyForTest && view.IsWorkbenchOpen
                    && view.WorkbenchUndoCountForTest == 0 && view.WorkbenchRedoCountForTest == 0;
                Check(report, "workbenchUi.internalReloadDirtyConfirm",
                    reloadConfirm && cancelReloadOk && reloadOk,
                    "confirm=" + reloadConfirm + " cancel=" + cancelReloadOk
                    + " reload=" + reloadOk + " title=" + view.WorkbenchDraftForTest.Title);

                // 新建空白草稿（3A 无 UI 入口，内部路径保留供 3B/测试）。
                view.WorkbenchNewDraftForTest();
                var draft = view.WorkbenchDraftForTest;
                var newOk = draft.Title == "我的章节" && draft.Nodes.Count == 1 && draft.Nodes[0].Id == "s1"
                    && draft.Endings.Count == 2 && draft.Endings[0].Id == "good"
                    && draft.Endings[1].Id == "normal" && draft.GoodAt == 9 && draft.HasGoodAt
                    && !view.WorkbenchDirtyForTest && view.WorkbenchDraftIsCopyForTest
                    && view.WorkbenchStatusForTest.StartsWith("✗");
                Check(report, "workbenchUi.newDraftEmptyInvalid", newOk,
                    "title=" + draft.Title + " nodes=" + draft.Nodes.Count + " endings=" + draft.Endings.Count
                    + " goodAt=" + draft.GoodAt + " status=" + view.WorkbenchStatusForTest);

                view.ClickWorkbenchButtonForTest("WbNodeToggle_0");
                view.WorkbenchSetInputForTest("WbTitleInput", "工作台测试");
                view.WorkbenchSetInputForTest("WbPageInput_0_0", "第一行\n第二行");
                var pageInput = view.WorkbenchInputForTest("WbPageInput_0_0");
                var multiLineOk = pageInput != null && pageInput.lineType == InputField.LineType.MultiLineNewline
                    && pageInput.shouldHideMobileInput && draft.Nodes[0].Pages[0].Contains("\n");
                view.ClickWorkbenchButtonForTest("WbAddPage_0_0");
                view.WorkbenchSetInputForTest("WbPageInput_0_1", "第二屏");
                view.WorkbenchSetKeyboardHeightForTest(360f);
                view.WorkbenchFocusTextInputForTest("WbPageInput_0_0");
                var barAt360 = view.WorkbenchKeyboardBarYForTest;
                var toolbarOk = view.WorkbenchKeyboardBarVisibleForTest
                    && view.WorkbenchKeyboardButtonExistsForTest("WbKbQuote")
                    && view.WorkbenchKeyboardButtonExistsForTest("WbKbCopy")
                    && view.WorkbenchKeyboardButtonExistsForTest("WbKbCut")
                    && view.WorkbenchKeyboardButtonExistsForTest("WbKbPaste")
                    && view.WorkbenchKeyboardButtonExistsForTest("WbKbDone")
                    && view.WorkbenchKeyboardBarTextForTest("WbKbQuote") == "「」"
                    && view.WorkbenchButtonForTest("WbQuote_0_0") == null;
                view.WorkbenchSetKeyboardHeightForTest(0f);
                view.WorkbenchFocusTextInputForTest("WbPageInput_0_0");
                var barAt0 = view.WorkbenchKeyboardBarYForTest;
                view.WorkbenchSetKeyboardHeightForTest(360f);
                view.WorkbenchFocusTextInputForTest("WbPageInput_0_0");
                view.WorkbenchSetInputSelectionForTest("WbPageInput_0_0", 0, 4);
                var pageInputLive = view.WorkbenchInputForTest("WbPageInput_0_0");
                if (pageInputLive != null)
                {
                    pageInputLive.caretPosition = 0;
                    pageInputLive.selectionAnchorPosition = 0;
                    pageInputLive.selectionFocusPosition = 0;
                }
                view.ClickWorkbenchKeyboardButtonForTest("WbKbQuote");
                var quoteText = draft.Nodes[0].Pages[0];
                var quoteOk = quoteText.StartsWith("「") && quoteText.Contains("」")
                    && draft.Nodes[0].Pages.Count == 2;
                view.WorkbenchSetInputForTest("WbPageInput_0_0", "第一行\n第二行");
                view.WorkbenchFocusTextInputForTest("WbPageInput_0_0");
                view.WorkbenchSetInputSelectionForTest("WbPageInput_0_0", 3, 3);
                var pageInputMid = view.WorkbenchInputForTest("WbPageInput_0_0");
                if (pageInputMid != null)
                {
                    pageInputMid.caretPosition = 0;
                    pageInputMid.selectionAnchorPosition = 0;
                    pageInputMid.selectionFocusPosition = 0;
                }
                var undoBeforeQuote = view.WorkbenchUndoCountForTest;
                view.ClickWorkbenchKeyboardButtonForTest("WbKbQuote");
                var midQuoteOk = draft.Nodes[0].Pages[0] == "第一行「」\n第二行"
                    && view.WorkbenchInputSelectionStartForTest("WbPageInput_0_0") == 4
                    && view.WorkbenchInputCaretForTest("WbPageInput_0_0") == 4
                    && view.WorkbenchUndoCountForTest == undoBeforeQuote + 1;
                view.WorkbenchUndoForTest();
                var undoQuoteOk = view.WorkbenchDraftForTest.Nodes[0].Pages[0] == "第一行\n第二行";
                view.WorkbenchRedoForTest();
                draft = view.WorkbenchDraftForTest;
                var redoQuoteOk = draft.Nodes[0].Pages[0] == "第一行「」\n第二行";
                var barAboveKeyboard = Screen.height <= 0 || barAt360 > barAt0;
                Check(report, "workbenchUi.pagesMultiLineAndQuote",
                    multiLineOk && toolbarOk && quoteOk && midQuoteOk && undoQuoteOk && redoQuoteOk && barAboveKeyboard,
                    "multi=" + multiLineOk + " toolbar=" + toolbarOk + " pages=" + draft.Nodes[0].Pages.Count
                    + " page0=" + quoteText + " mid=" + draft.Nodes[0].Pages[0] + " undo=" + undoQuoteOk
                    + " redo=" + redoQuoteOk + " bar=" + barAt0 + "/" + barAt360);

                // 选项：添加清 next、默认 end:good；label/bond/say。
                var nextBeforeChoice = view.WorkbenchButtonTextForTest("WbNodeNext_0");
                view.ClickWorkbenchButtonForTest("WbAddChoice_0");
                var choice = draft.Nodes[0].Choices[0];
                var choiceAddOk = !draft.Nodes[0].HasNext && choice.Next == "end:good" && choice.Label == "选项1";
                view.WorkbenchSetInputForTest("WbChoiceLabel_0_0", "选项A");
                view.WorkbenchSetInputForTest("WbChoiceSay_0_0", "她的台词");
                view.ClickWorkbenchButtonForTest("WbChoiceBondPlus_0_0");
                var choiceFieldsOk = choice.Bond == 1 && choice.Say == "她的台词" && choice.Label == "选项A";
                Check(report, "workbenchUi.choiceAddAndFields", choiceAddOk && choiceFieldsOk,
                    "add=" + choiceAddOk + " bond=" + choice.Bond + " next=" + choice.Next);
                var noChoiceQuoteButtons = view.WorkbenchButtonForTest("WbChoiceLabelQuote_0_0") == null
                    && view.WorkbenchButtonForTest("WbChoiceSayQuote_0_0") == null;
                view.WorkbenchFocusTextInputForTest("WbChoiceLabel_0_0");
                view.WorkbenchSetInputSelectionForTest("WbChoiceLabel_0_0", 2, 2);
                var choiceLabelInput = view.WorkbenchInputForTest("WbChoiceLabel_0_0");
                if (choiceLabelInput != null)
                {
                    choiceLabelInput.caretPosition = 0;
                    choiceLabelInput.selectionAnchorPosition = 0;
                    choiceLabelInput.selectionFocusPosition = 0;
                }
                view.ClickWorkbenchKeyboardButtonForTest("WbKbQuote");
                view.WorkbenchFocusTextInputForTest("WbChoiceSay_0_0");
                view.WorkbenchSetInputSelectionForTest("WbChoiceSay_0_0", 2, 2);
                var choiceSayInput = view.WorkbenchInputForTest("WbChoiceSay_0_0");
                if (choiceSayInput != null)
                {
                    choiceSayInput.caretPosition = 0;
                    choiceSayInput.selectionAnchorPosition = 0;
                    choiceSayInput.selectionFocusPosition = 0;
                }
                view.ClickWorkbenchKeyboardButtonForTest("WbKbQuote");
                var choiceQuoteOk = choice.Label == "选项「」A" && choice.Say == "她的「」台词"
                    && view.WorkbenchInputSelectionStartForTest("WbChoiceLabel_0_0") == 3
                    && view.WorkbenchInputSelectionStartForTest("WbChoiceSay_0_0") == 3;

                view.WorkbenchFocusTextInputForTest("WbChoiceSay_0_0");
                view.WorkbenchSetInputForTest("WbChoiceSay_0_0", "我看看");
                view.WorkbenchFocusTextInputForTest("WbChoiceSay_0_0");
                view.WorkbenchSetInputSelectionForTest("WbChoiceSay_0_0", 0, 1);
                view.ClickWorkbenchKeyboardButtonForTest("WbKbCopy");
                var copied = GUIUtility.systemCopyBuffer ?? string.Empty;
                view.WorkbenchFocusTextInputForTest("WbChoiceSay_0_0");
                view.WorkbenchSetInputSelectionForTest("WbChoiceSay_0_0", 3, 3);
                view.ClickWorkbenchKeyboardButtonForTest("WbKbPaste");
                var pasteToolbarOk = copied.Contains("我") && choice.Say == "我看看我";
                view.WorkbenchSetInputForTest("WbChoiceSay_0_0", "我看看");
                view.WorkbenchFocusTextInputForTest("WbChoiceSay_0_0");
                view.WorkbenchSetInputSelectionForTest("WbChoiceSay_0_0", 0, 1);
                view.ClickWorkbenchKeyboardButtonForTest("WbKbCut");
                var cutToolbarOk = choice.Say == "看看"
                    && (GUIUtility.systemCopyBuffer ?? string.Empty).Contains("我");
                view.WorkbenchBlurTextInputForTest();
                view.WorkbenchFocusTextInputForTest("WbChoiceBond_0_0");
                var numericToolbarHidden = !view.WorkbenchKeyboardBarVisibleForTest;
                view.WorkbenchFocusTextInputForTest("WbChoiceSay_0_0");
                view.ClickWorkbenchKeyboardButtonForTest("WbKbDone");
                var doneHidesToolbar = !view.WorkbenchKeyboardBarVisibleForTest;
                Check(report, "workbenchUi.keyboardToolbarQuoteClipboard",
                    noChoiceQuoteButtons && choiceQuoteOk && pasteToolbarOk && cutToolbarOk
                    && numericToolbarHidden && doneHidesToolbar,
                    "noCardBtns=" + noChoiceQuoteButtons + " quote=" + choiceQuoteOk
                    + " paste=" + pasteToolbarOk + " cut=" + cutToolbarOk
                    + " numericHidden=" + numericToolbarHidden + " done=" + doneHidesToolbar
                    + " label=" + choice.Label + " say=" + choice.Say + " clip=[" + copied + "]");

                Canvas.ForceUpdateCanvases();
                var exprBtn = view.WorkbenchButtonForTest("WbNodeExpr_0");
                var bgBtn = view.WorkbenchButtonForTest("WbNodeBg_0");
                var exprText = view.WorkbenchButtonTextForTest("WbNodeExpr_0");
                var bgText = view.WorkbenchButtonTextForTest("WbNodeBg_0");
                var nextBtnText = nextBeforeChoice;
                var deleteNodeImg = view.WorkbenchButtonForTest("WbNodeDelete_0");
                var deleteCol = deleteNodeImg != null ? deleteNodeImg.GetComponent<Image>().color : Color.red;
                var termsTexts = view.WorkbenchButtonForTest("WbNodeToggle_0") != null
                    ? view.WorkbenchButtonForTest("WbNodeToggle_0").transform.root
                        .GetComponentsInChildren<Text>(true).Select(t => t.text).ToArray()
                    : new string[0];
                var badTerms = string.IsNullOrEmpty(nextBtnText) || !nextBtnText.Contains("▾")
                    || !exprText.Contains("▾") || !bgText.Contains("▾")
                    || view.WorkbenchButtonForTest("WbNodeNext_0") != null
                    || !view.WorkbenchTextForTest("WbChoicesHint_0").text.Contains("以选项为准")
                    || !termsTexts.Any(t => t == "删除此屏") || !termsTexts.Any(t => t == "删除选项")
                    || termsTexts.Any(t => t == "章节标题" || t == "闪一下表情" || t == "删此屏");
                var twoCol = exprBtn != null && bgBtn != null
                    && Mathf.Abs(exprBtn.transform.position.y - bgBtn.transform.position.y) < 2f
                    && exprBtn.transform.position.x < bgBtn.transform.position.x;
                var neutralDelete = deleteCol.b < 0.5f && deleteCol.g < deleteCol.b && deleteCol.r < deleteCol.g;
                Check(report, "workbenchUi.expandedLayoutAndTerms",
                    !badTerms && twoCol && neutralDelete,
                    "badTerms=" + badTerms + " twoCol=" + twoCol + " neutralDelete=" + neutralDelete
                    + " next=" + nextBtnText + " expr=" + exprText + " bg=" + bgText
                    + " choicesHint=" + (view.WorkbenchTextForTest("WbChoicesHint_0") != null
                        ? view.WorkbenchTextForTest("WbChoicesHint_0").text : "null"));

                // 表情：空模型仅沿用/清除；缺失当前值；返回键只关选择器。
                view.ClickWorkbenchButtonForTest("WbNodeExpr_0");
                var exprSheetCount = view.WorkbenchSheetOptionCountForTest;
                view.WorkbenchSheetSelectForTest(1); // 清除
                var exprClearOk = draft.Nodes[0].HasExpr && draft.Nodes[0].Expr == string.Empty;
                draft.Nodes[0].HasExpr = true;
                draft.Nodes[0].Expr = "缺失表情";
                view.ClickWorkbenchButtonForTest("WbNodeToggle_0");
                view.ClickWorkbenchButtonForTest("WbNodeToggle_0");
                view.ClickWorkbenchButtonForTest("WbNodeExpr_0");
                var missingBtn = view.WorkbenchButtonForTest("WbSheetOption_2");
                var exprMissingOk = view.WorkbenchSheetOpenForTest && exprSheetCount >= 2
                    && missingBtn != null && missingBtn.GetComponentInChildren<Text>(true) != null
                    && missingBtn.GetComponentInChildren<Text>(true).text.Contains("缺失表情");
                view.HandleBackForTest();
                var exprBackOk = !view.WorkbenchSheetOpenForTest && view.IsWorkbenchOpen;
                view.ClickWorkbenchButtonForTest("WbNodeExpr_0");
                view.WorkbenchSheetSelectForTest(0); // 沿用
                var exprAlongOk = !draft.Nodes[0].HasExpr;
                Check(report, "workbenchUi.exprPickerAlongClearMissing",
                    exprClearOk && exprMissingOk && exprBackOk && exprAlongOk,
                    "sheetCount=" + exprSheetCount + " clear=" + exprClearOk + " missing=" + exprMissingOk
                    + " back=" + exprBackOk + " along=" + exprAlongOk);
                if (!view.WorkbenchSheetOpenForTest && !view.IsWorkbenchOpen)
                {
                    view.OpenWorkbenchForTest();
                }

                // 场景图：空库提示；图片库往返不重置草稿；选新图、缺失值、沿用。
                var emptyHint = view.WorkbenchTextForTest("WbEmptyLibraryHint_0") != null
                    && view.WorkbenchDraftForTest.Title == "工作台测试";
                view.ClickWorkbenchButtonForTest("WbImageLibrary");
                var libOpenFromWb = view.IsImageLibraryOpen && view.IsWorkbenchOpen
                    && view.WorkbenchDraftForTest.Title == "工作台测试";
                var bgPng = Path.Combine(workDir, "wb-ui-src", "bg.png");
                Directory.CreateDirectory(Path.GetDirectoryName(bgPng));
                CreatePngFile(bgPng, 24, 24, false);
                var bgOutcome = StoryImageLibrary.Import(new[] { bgPng });
                view.CloseImageLibraryForTest();
                var afterLibClose = !view.IsImageLibraryOpen && view.IsWorkbenchOpen
                    && view.WorkbenchDraftForTest.Title == "工作台测试"
                    && view.WorkbenchTextForTest("WbEmptyLibraryHint_0") == null;
                view.ClickWorkbenchButtonForTest("WbNodeBg_0");
                var bgSheetCount = view.WorkbenchSheetOptionCountForTest;
                var bgNameOption = -1;
                for (var i = 0; i < bgSheetCount; i++)
                {
                    var btn = view.WorkbenchButtonForTest("WbSheetOption_" + i);
                    var txt = btn != null ? btn.GetComponentInChildren<Text>(true) : null;
                    if (txt != null && txt.text == "bg") bgNameOption = i;
                }
                if (bgNameOption >= 0) view.WorkbenchSheetSelectForTest(bgNameOption);
                var bgSelectedOk = bgNameOption >= 0 && view.WorkbenchDraftForTest.Nodes[0].HasBg
                    && view.WorkbenchDraftForTest.Nodes[0].Bg == "bg";
                view.WorkbenchDraftForTest.Nodes[0].HasBg = true;
                view.WorkbenchDraftForTest.Nodes[0].Bg = "缺失图";
                view.ClickWorkbenchButtonForTest("WbNodeToggle_0");
                view.ClickWorkbenchButtonForTest("WbNodeToggle_0");
                view.ClickWorkbenchButtonForTest("WbNodeBg_0");
                var bgMissingOk = false;
                for (var i = 0; i < view.WorkbenchSheetOptionCountForTest; i++)
                {
                    var btn = view.WorkbenchButtonForTest("WbSheetOption_" + i);
                    var txt = btn != null ? btn.GetComponentInChildren<Text>(true) : null;
                    if (txt != null && txt.text.Contains("缺失图")) bgMissingOk = true;
                }
                view.HandleBackForTest();
                view.ClickWorkbenchButtonForTest("WbNodeBg_0");
                view.WorkbenchSheetSelectForTest(0);
                var bgAlongOk = !view.WorkbenchDraftForTest.Nodes[0].HasBg;
                Check(report, "workbenchUi.bgEmptyLibraryRoundtripMissing",
                    emptyHint && libOpenFromWb && afterLibClose && bgSheetCount >= 3
                    && bgSelectedOk && bgMissingOk && bgAlongOk,
                    "hint=" + emptyHint + " open=" + libOpenFromWb + " close=" + afterLibClose
                    + " sheet=" + bgSheetCount + " selected=" + bgSelectedOk
                    + " missing=" + bgMissingOk + " along=" + bgAlongOk);

                // 结局：新增/删除；删 good 报 end:good 缺失；改选项去往 normal 修回。
                view.ClickWorkbenchButtonForTest("WbAddEnding");
                var endingAdded = view.WorkbenchDraftForTest.Endings.Count == 3
                    && view.WorkbenchDraftForTest.Endings[2].Id == "ending1";
                view.WorkbenchSetInputForTest("WbEndingTitle_2", "隐藏结局");
                view.WorkbenchSetInputForTest("WbEndingText_2", "隐藏正文");
                view.ClickWorkbenchButtonForTest("WbEndingDelete_2");
                view.WorkbenchConfirmForTest(true);
                var endingDeleted = view.WorkbenchDraftForTest.Endings.Count == 2;
                view.ClickWorkbenchButtonForTest("WbEndingDelete_0");
                var confirmDeleteGood = view.WorkbenchConfirmOpenForTest;
                view.WorkbenchConfirmForTest(true);
                var missingEnding = view.WorkbenchDraftForTest.Endings.Count == 1
                    && view.WorkbenchDraftForTest.Endings[0].Id == "normal"
                    && view.WorkbenchStatusForTest.Contains("end:good");
                view.ClickWorkbenchButtonForTest("WbChoiceNext_0_0");
                var normalOption = -1;
                for (var i = 0; i < view.WorkbenchSheetOptionCountForTest; i++)
                {
                    var btn = view.WorkbenchButtonForTest("WbSheetOption_" + i);
                    var txt = btn != null ? btn.GetComponentInChildren<Text>(true) : null;
                    if (txt != null && txt.text.Contains("normal")) { normalOption = i; break; }
                }
                if (normalOption >= 0) view.WorkbenchSheetSelectForTest(normalOption);
                var fixedValidation = view.WorkbenchStatusForTest.StartsWith("✓")
                    && choice.Next == "end:normal";
                Check(report, "workbenchUi.endingsDeleteGoodErrorAndFix",
                    endingAdded && endingDeleted && confirmDeleteGood && missingEnding && fixedValidation,
                    "add=" + endingAdded + " del=" + endingDeleted + " confirm=" + confirmDeleteGood
                    + " missing=" + missingEnding + " fixed=" + fixedValidation
                    + " status=" + view.WorkbenchStatusForTest);

                // 保存：不关闭；新单章用户故事；再次保存原地更新。
                view.ClickWorkbenchButtonForTest("WbSave");
                var savedUsers = StoryUserStore.LoadAll();
                var savedStory = savedUsers.Find(x => x.Title == "工作台测试");
                var saveOk = view.IsWorkbenchOpen && !view.WorkbenchDirtyForTest
                    && savedStory != null && savedStory.Book.Count == 1
                    && savedStory.Book.GetChapter("ch1").GetNode("s1") != null
                    && savedStory.Book.GetChapter("ch1").GetNode("s1").GetPages().Length == 2
                    && savedStory.Book.GetChapter("ch1").GetNode("s1").Choices.Count == 1
                    && savedUsers.Count == 1;
                view.ClickWorkbenchButtonForTest("WbSave");
                var savedAgain = StoryUserStore.LoadAll();
                var updateSame = savedAgain.Count == 1 && savedAgain[0].Id == savedStory.Id;
                Check(report, "workbenchUi.saveNewAndUpdate", saveOk && updateSame,
                    "open=" + view.IsWorkbenchOpen + " dirty=" + view.WorkbenchDirtyForTest
                    + " saved=" + (savedStory != null ? savedStory.Id : "null") + " count=" + savedUsers.Count
                    + " again=" + savedAgain.Count + " same=" + updateSame + " status=" + view.WorkbenchStatusForTest);

                if (savedStory != null)
                {
                    StoryProgressStore.Save(new StoryProgressEntry
                    {
                        storyId = savedStory.Id, chapter = "ch1", node = "s1", page = 1, score = 5
                    });
                    view.ClickWorkbenchButtonForTest("WbSavePlay");
                    var playOk = !view.IsWorkbenchOpen && view.ActiveStoryId == savedStory.Id
                        && view.Runner != null && view.Runner.Node != null && view.Runner.Node.Id == "s1"
                        && view.Runner.Page == 0 && !view.Runner.IsFinished;
                    var progressAfter = StoryProgressStore.Load(savedStory.Id, "ch1");
                    var progressCleared = progressAfter == null
                        || (progressAfter.node == "s1" && progressAfter.page == 0 && progressAfter.score == 0);
                    Check(report, "workbenchUi.saveAndPlayFromStart", playOk && progressCleared,
                        "play=" + playOk + " node=" + (view.Runner != null && view.Runner.Node != null ? view.Runner.Node.Id : "?")
                        + " page=" + (view.Runner != null ? view.Runner.Page : -1)
                        + " progress=" + progressCleared);
                }
                else
                {
                    Check(report, "workbenchUi.saveAndPlayFromStart", false, "no saved story");
                }

                // 关闭：未保存 dirty 取消/确认返回原剧情；保存后关闭从头播；已保存再改确认后仍按保存版本。
                Invoke(view, "StartChapter", evening, 0, null, false);
                if (view.IsTyping) view.Advance();
                var origNode = view.Runner.Node != null ? view.Runner.Node.Id : "?";
                view.OpenWorkbenchForTest();
                view.WorkbenchSetInputForTest("WbTitleInput", "未保存标题");
                view.RequestCloseWorkbenchForTest();
                var dirtyConfirm = view.WorkbenchConfirmOpenForTest && view.IsWorkbenchOpen;
                view.WorkbenchConfirmForTest(false);
                var dirtyCancelOk = view.IsWorkbenchOpen && view.WorkbenchDraftForTest.Title == "未保存标题";
                view.RequestCloseWorkbenchForTest();
                view.WorkbenchConfirmForTest(true);
                var unsavedReturnOk = !view.IsWorkbenchOpen
                    && view.ActiveStoryId == StoryLibraryConstants.BuiltinId
                    && view.Runner != null && view.Runner.Node != null && view.Runner.Node.Id == origNode;
                Check(report, "workbenchUi.closeDirtyCancelAndReturn",
                    dirtyConfirm && dirtyCancelOk && unsavedReturnOk,
                    "confirm=" + dirtyConfirm + " cancel=" + dirtyCancelOk + " return=" + unsavedReturnOk);

                view.OpenWorkbenchForTest();
                view.WorkbenchSetInputForTest("WbTitleInput", "关闭保存测试");
                view.ClickWorkbenchButtonForTest("WbNodeToggle_0");
                view.WorkbenchSetInputForTest("WbPageInput_0_0", "保存后从头播");
                view.ClickWorkbenchButtonForTest("WbSave");
                var closeSaved = StoryUserStore.LoadAll().Find(x => x.Title == "关闭保存测试");
                view.RequestCloseWorkbenchForTest();
                var savedCloseOk = closeSaved != null && !view.IsWorkbenchOpen
                    && view.ActiveStoryId == closeSaved.Id && view.Runner != null
                    && view.Runner.Node != null
                    && view.Runner.Node.Id == closeSaved.Book.GetChapter("ch1").StartNodeId;
                Check(report, "workbenchUi.closeSavedStartsFromStart", savedCloseOk,
                    "saved=" + (closeSaved != null ? closeSaved.Id : "null")
                    + " open=" + view.IsWorkbenchOpen + " active=" + view.ActiveStoryId);

                if (closeSaved != null)
                {
                    view.OpenWorkbenchForTest();
                    var inPlace = view.IsWorkbenchOpen && !view.WorkbenchDraftIsCopyForTest
                        && view.WorkbenchDraftForTest.Title == "关闭保存测试"
                        && view.WorkbenchInfoForTest.Contains("自定义章节")
                        && view.WorkbenchInfoForTest.Contains("已保存");
                    view.WorkbenchSetInputForTest("WbTitleInput", "未保存改动");
                    view.RequestCloseWorkbenchForTest();
                    view.WorkbenchConfirmForTest(true);
                    var staleOk = !view.IsWorkbenchOpen
                        && view.Runner != null && view.Runner.Chapter != null
                        && view.Runner.Chapter.Title == "关闭保存测试";
                    Check(report, "workbenchUi.reopenSingleEditsInPlace", inPlace && staleOk,
                        "inPlace=" + inPlace + " active=" + (view.Runner != null && view.Runner.Chapter != null
                            ? view.Runner.Chapter.Title : "?"));
                    // 本次已保存过，随后又改脏：关闭确认后仍按保存版本从头播。
                    view.OpenWorkbenchForTest();
                    view.ClickWorkbenchButtonForTest("WbNodeToggle_0");
                    view.WorkbenchSetInputForTest("WbPageInput_0_0", "保存后从头播");
                    view.ClickWorkbenchButtonForTest("WbSave");
                    view.WorkbenchSetInputForTest("WbTitleInput", "已保存后的脏标题");
                    StoryProgressStore.Save(new StoryProgressEntry
                    {
                        storyId = closeSaved.Id, chapter = "ch1", node = "s1", page = 1, score = 7
                    });
                    view.RequestCloseWorkbenchForTest();
                    view.WorkbenchConfirmForTest(true);
                    var savedDirtyClose = !view.IsWorkbenchOpen
                        && view.ActiveStoryId == closeSaved.Id
                        && view.Runner != null && view.Runner.Node != null
                        && view.Runner.Node.Id == closeSaved.Book.GetChapter("ch1").StartNodeId
                        && view.Runner.Chapter != null && view.Runner.Chapter.Title == "关闭保存测试";
                    var savedDirtyProgress = StoryProgressStore.Load(closeSaved.Id, "ch1");
                    var savedDirtyCleared = savedDirtyProgress == null
                        || (savedDirtyProgress.node == "s1" && savedDirtyProgress.page == 0
                            && savedDirtyProgress.score == 0);
                    Check(report, "workbenchUi.closeSavedThenDirtyUsesSaved", savedDirtyClose && savedDirtyCleared,
                        "close=" + savedDirtyClose + " progress=" + savedDirtyCleared
                        + " active=" + view.ActiveStoryId);
                }
                else
                {
                    Check(report, "workbenchUi.reopenSingleEditsInPlace", false, "no closeSaved");
                    Check(report, "workbenchUi.closeSavedThenDirtyUsesSaved", false, "no closeSaved");
                }

                // 返回键层级：选择器 → 确认 → 图片库 → 工作台。
                Invoke(view, "StartChapter", evening, 0, null, false);
                if (view.IsTyping) view.Advance();
                view.OpenWorkbenchForTest();
                view.ClickWorkbenchButtonForTest("WbStartPicker");
                var backSheet = view.HandleBackForTest() && !view.WorkbenchSheetOpenForTest && view.IsWorkbenchOpen;
                view.RequestCloseWorkbenchForTest(); // clean, closes workbench; reopen for confirm/back test
                if (view.IsWorkbenchOpen) view.HandleBackForTest();
                view.OpenWorkbenchForTest();
                view.WorkbenchSetInputForTest("WbTitleInput", "脏");
                view.RequestCloseWorkbenchForTest();
                var backConfirm = view.WorkbenchConfirmOpenForTest
                    && view.HandleBackForTest() && !view.WorkbenchConfirmOpenForTest && view.IsWorkbenchOpen;
                view.HandleBackForTest(); // dirty confirm appears again
                view.WorkbenchConfirmForTest(true);
                view.OpenWorkbenchForTest();
                view.ClickWorkbenchButtonForTest("WbImageLibrary");
                var backLibrary = view.IsImageLibraryOpen
                    && view.HandleBackForTest() && !view.IsImageLibraryOpen && view.IsWorkbenchOpen;
                var backWorkbench = view.HandleBackForTest() && !view.IsWorkbenchOpen;
                Check(report, "workbenchUi.backHierarchy",
                    backSheet && backConfirm && backLibrary && backWorkbench,
                    "sheet=" + backSheet + " confirm=" + backConfirm + " library=" + backLibrary
                    + " workbench=" + backWorkbench);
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

        private static void RunWorkbenchOcclusionAndCacheCases(Report report, string workDir, StoryBook builtin)
        {
            SettingsStore.SetFilePathForTest(Path.Combine(workDir, "wb-occl-settings.json"));
            SettingsStore.ResetToDefaults();
            SettingsStore.Save();
            StoryStorage.SetDataRootForTest(Path.Combine(workDir, "wb-occl-story"));
            StoryStorage.TestFailStep = null;
            StoryProgressStore.SetFilePathForTest(Path.Combine(workDir, "wb-occl-progress.json"));
            StoryProgressStore.Clear();
            StoryImageLibrary.SetRootForTest(Path.Combine(workDir, "wb-occl-lib"));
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
                var pageLines = new string[30];
                for (var i = 0; i < pageLines.Length; i++) pageLines[i] = "第" + (i + 1) + "行内容" + (i % 3 == 0 ? "脚本" : "测试");
                var longText = string.Join("\n", pageLines);
                view.WorkbenchSetInputForTest("WbPageInput_0_0", longText);
                view.WorkbenchFollowInputForTest("WbPageInput_0_0", 120f);
                var topVisibleStart = view.WorkbenchCaretVisibleForTest("WbPageInput_0_0");
                view.WorkbenchSetInputSelectionForTest("WbPageInput_0_0", 0, 0);
                view.WorkbenchFollowInputForTest("WbPageInput_0_0", 120f);
                var topVisible = view.WorkbenchCaretVisibleForTest("WbPageInput_0_0");
                var topContentY = view.WorkbenchContentYForTest;
                var midIndex = 0;
                for (var i = 0; i < 15; i++) midIndex += pageLines[i].Length + 1;
                midIndex += 2;
                view.WorkbenchSetInputSelectionForTest("WbPageInput_0_0", midIndex, midIndex);
                view.WorkbenchFollowInputForTest("WbPageInput_0_0", 120f);
                var midVisible = view.WorkbenchCaretVisibleForTest("WbPageInput_0_0");
                var midContentY = view.WorkbenchContentYForTest;
                view.WorkbenchSetInputSelectionForTest("WbPageInput_0_0", longText.Length, longText.Length);
                view.WorkbenchFollowInputForTest("WbPageInput_0_0", 120f);
                var bottomVisible = view.WorkbenchCaretVisibleForTest("WbPageInput_0_0");
                var bottomContentY = view.WorkbenchContentYForTest;
                view.WorkbenchSetInputSelectionForTest("WbPageInput_0_0", midIndex, midIndex);
                view.WorkbenchFollowInputForTest("WbPageInput_0_0", 280f);
                var tallKeyboardVisible = view.WorkbenchCaretVisibleForTest("WbPageInput_0_0");
                view.WorkbenchSetInputSelectionForTest("WbPageInput_0_0", 0, 0);
                view.WorkbenchFollowInputForTest("WbPageInput_0_0", 280f);
                var tallTopVisible = view.WorkbenchCaretVisibleForTest("WbPageInput_0_0");
                view.WorkbenchFollowInputForTest("WbChoiceSay_0_0", 220f);
                var switchVisible = view.WorkbenchCaretVisibleForTest("WbChoiceSay_0_0");
                var occlusionOk = topVisibleStart && topVisible && midVisible && bottomVisible
                    && tallKeyboardVisible && tallTopVisible && switchVisible
                    && topContentY <= midContentY + 1f && midContentY <= bottomContentY + 1f;
                Check(report, "workbenchUi.caretSafeAreaFollow", occlusionOk,
                    "top=" + topVisibleStart + "/" + topVisible + " mid=" + midVisible
                    + " bottom=" + bottomVisible + " tall=" + tallKeyboardVisible + "/" + tallTopVisible
                    + " switch=" + switchVisible + " y=" + topContentY.ToString("F1") + "/"
                    + midContentY.ToString("F1") + "/" + bottomContentY.ToString("F1"));

                // 多行选区：点另一行但 X 落在旧选区范围时不应保留旧选区。
                view.WorkbenchSetInputForTest("WbPageInput_0_0", "第一行内容\n第二行内容\n第三行内容");
                view.SetWorkbenchNormalizedScrollForTest(1f);
                view.WorkbenchFollowInputForTest("WbPageInput_0_0", 120f);
                var pageInput = view.WorkbenchInputForTest("WbPageInput_0_0");
                var watcher = pageInput != null ? pageInput.GetComponent<StoryWorkbenchInputWatcher>() : null;
                var multiSelectOk = false;
                if (pageInput != null && watcher != null && pageInput.textComponent != null)
                {
                    var textComp = pageInput.textComponent;
                    float line0Top = 0f, line0Bottom = 0f, line0X = 0f, line1Top = 0f, line1Bottom = 0f, line1X = 0f;
                    var haveLines = InputCaretMapping.TryGetCaretLineLocal(pageInput, 2, out line0Top, out line0Bottom, out line0X)
                        && InputCaretMapping.TryGetCaretLineLocal(pageInput, 8, out line1Top, out line1Bottom, out line1X);
                    if (haveLines)
                    {
                        var textRect = textComp.rectTransform;
                        var canvas = textComp.canvas;
                        var camera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
                            ? canvas.worldCamera : null;
                        var line1Point = new Vector3(line1X, (line1Top + line1Bottom) * 0.5f, 0f);
                        var line1Screen = RectTransformUtility.WorldToScreenPoint(camera,
                            textRect.TransformPoint(line1Point));
                        float line0X2 = 0f;
                        InputCaretMapping.TryGetCaretLineLocal(pageInput, 2, out line0Top, out line0Bottom, out line0X2);
                        var line0Point = new Vector3(line0X2, (line0Top + line0Bottom) * 0.5f, 0f);
                        var line0Screen = RectTransformUtility.WorldToScreenPoint(camera,
                            textRect.TransformPoint(line0Point));
                        var line1Inside = watcher.IsPointInsideSelectionForTest(line1Screen, 0, 5);
                        var line0Inside = watcher.IsPointInsideSelectionForTest(line0Screen, 0, 5);
                        multiSelectOk = !line1Inside && line0Inside;
                        if (!multiSelectOk)
                        {
                            Check(report, "workbenchUi.multilineSelectionHitDetail", false,
                                "line1=" + line1Inside + " line0=" + line0Inside
                                + " x=" + line0X2.ToString("F1") + "/" + line1X.ToString("F1")
                                + " y=" + line0Top.ToString("F1") + "/" + line1Top.ToString("F1"));
                        }
                    }
                }
                Check(report, "workbenchUi.multilineSelectionHit", multiSelectOk,
                    "ok=" + multiSelectOk + " watcher=" + (watcher != null));

                // 重复重建后缓存/引用不累积；关闭清空。
                view.WorkbenchFocusTextInputForTest("WbPageInput_0_0");
                view.WorkbenchSetInputSelectionForTest("WbPageInput_0_0", 1, 3);
                var cacheBefore = view.WorkbenchCachedSelectionCountForTest;
                for (var i = 0; i < 6; i++) view.RebuildWorkbenchAfterImageLibraryForTest();
                var cacheAfter = view.WorkbenchCachedSelectionCountForTest;
                var inputsAfter = view.WorkbenchTextInputCountForTest;
                var rebuildOk = cacheBefore > 0 && cacheAfter == 0 && inputsAfter > 0
                    && view.WorkbenchInputForTest("WbPageInput_0_0") != null
                    && !view.WorkbenchKeyboardBarVisibleForTest;
                Check(report, "workbenchUi.rebuildClearsSelectionCache", rebuildOk,
                    "before=" + cacheBefore + " after=" + cacheAfter + " inputs=" + inputsAfter);

                view.WorkbenchFocusTextInputForTest("WbPageInput_0_0");
                view.WorkbenchSetInputSelectionForTest("WbPageInput_0_0", 0, 2);
                view.RequestCloseWorkbenchForTest();
                if (view.WorkbenchConfirmOpenForTest) view.WorkbenchConfirmForTest(true);
                var closeCacheOk = !view.IsWorkbenchOpen && view.WorkbenchCachedSelectionCountForTest == 0
                    && view.WorkbenchTextInputCountForTest == 0
                    && !view.WorkbenchKeyboardBarVisibleForTest;
                Check(report, "workbenchUi.closeClearsSelectionCache", closeCacheOk,
                    "open=" + view.IsWorkbenchOpen + " cache=" + view.WorkbenchCachedSelectionCountForTest
                    + " inputs=" + view.WorkbenchTextInputCountForTest);
            }
            finally
            {
                if (view != null && view.IsWorkbenchOpen)
                {
                    if (view.WorkbenchConfirmOpenForTest) view.WorkbenchConfirmForTest(true);
                    view.RequestCloseWorkbenchForTest();
                    if (view.WorkbenchConfirmOpenForTest) view.WorkbenchConfirmForTest(true);
                }
                if (view != null && view.gameObject != null) UnityEngine.Object.DestroyImmediate(view.gameObject);
                if (body != null) UnityEngine.Object.DestroyImmediate(body.transform.root.gameObject);
                StoryImageLibrary.ClearCaches();
            }
        }

        private static void RoundtripDraft(StoryChapter source, List<string> errors, string label)
        {
            if (source == null) { errors.Add(label + ":null"); return; }
            var draft = StoryDraftConverter.FromChapter(source);
            var built = StoryDraftConverter.BuildChapter(draft);
            var validation = StoryDraftValidator.Validate(draft);
            if (!validation.Ok) { errors.Add(label + ":validate:" + validation.Error); return; }
            if (built.Title != source.Title) errors.Add(label + ":title");
            if (built.Start != source.Start) errors.Add(label + ":start");
            if (built.GoodAt != source.GoodAt || built.HasGoodAt != source.HasGoodAt) errors.Add(label + ":goodAt");
            if (built.NodeOrder.Count != source.NodeOrder.Count) errors.Add(label + ":nodeCount");
            for (var i = 0; i < Math.Min(built.NodeOrder.Count, source.NodeOrder.Count); i++)
            {
                var a = source.GetNode(source.NodeOrder[i]);
                var b = built.GetNode(built.NodeOrder[i]);
                if (a == null || b == null) { errors.Add(label + ":nodeNull"); continue; }
                if (a.Id != b.Id) errors.Add(label + ":nodeId/" + a.Id);
                var pa = a.GetPages();
                var pb = b.GetPages();
                if (pa.Length != pb.Length) { errors.Add(label + ":pages/" + a.Id); continue; }
                for (var p = 0; p < pa.Length; p++)
                {
                    if ((pa[p] ?? string.Empty) != (pb[p] ?? string.Empty)) errors.Add(label + ":page/" + a.Id + "/" + p);
                }
                if (a.HasExpr != b.HasExpr || (a.HasExpr && (a.Expr ?? string.Empty) != (b.Expr ?? string.Empty)))
                    errors.Add(label + ":expr/" + a.Id);
                if (a.HasBg != b.HasBg || (a.HasBg && (a.Bg ?? string.Empty) != (b.Bg ?? string.Empty)))
                    errors.Add(label + ":bg/" + a.Id);
                if (a.Choices.Count != b.Choices.Count) { errors.Add(label + ":choiceCount/" + a.Id); continue; }
                for (var c = 0; c < a.Choices.Count; c++)
                {
                    var ca = a.Choices[c]; var cb = b.Choices[c];
                    if (ca.Label != cb.Label || ca.Bond != cb.Bond || ca.Expr != cb.Expr
                        || ca.Say != cb.Say || ca.Next != cb.Next)
                        errors.Add(label + ":choice/" + a.Id + "/" + c);
                }
                if (a.Choices.Count == 0 && (a.HasNext != b.HasNext || (a.HasNext && a.Next != b.Next)))
                    errors.Add(label + ":next/" + a.Id);
            }
            if (built.Endings.Count != source.Endings.Count) errors.Add(label + ":endingCount");
            foreach (var pair in source.Endings)
            {
                var b = built.GetEnding(pair.Key);
                if (b == null) { errors.Add(label + ":endingMissing/" + pair.Key); continue; }
                var a = pair.Value;
                if (a.Title != b.Title || a.Text != b.Text || a.Expr != b.Expr || a.Say != b.Say)
                    errors.Add(label + ":ending/" + pair.Key);
            }
        }
    }
}
