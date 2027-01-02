using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DeskPet;
using DeskPet.Story;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEditor.SceneManagement;

namespace DeskPet.EditorTools
{
    /// <summary>剧情 v2 阶段 1 纯逻辑回归：数据/DSL/引擎/回顾/回退/进度/表情/旧章/fixture。</summary>
    public static partial class StoryV2SelfTest
    {
        [Serializable]
        private sealed class CaseResult
        {
            public string name;
            public bool pass;
            public string detail;
        }

        [Serializable]
        private sealed class Report
        {
            public string startedAt;
            public string finishedAt;
            public string workDir;
            public int total;
            public int passed;
            public int failed;
            public List<CaseResult> cases = new List<CaseResult>();
        }

        public static void Run()
        {
            var outDir = Path.Combine(Application.dataPath, "..", "Logs", "ci");
            Directory.CreateDirectory(outDir);
            var workDir = Path.Combine(outDir, "story-v2-selftest");
            if (Directory.Exists(workDir)) Directory.Delete(workDir, true);
            Directory.CreateDirectory(workDir);
            var report = new Report { startedAt = DateTime.UtcNow.ToString("o"), workDir = workDir };
            var settingsPath = Path.Combine(workDir, "settings.json");
            try
            {
                SettingsStore.SetFilePathForTest(settingsPath);
                SettingsStore.ResetToDefaults();
                SettingsStore.Save();
                RunDataCases(report, workDir);
                RunSessionCases(report, workDir);
                RunProgressCases(report, workDir);
                RunExpressionCases(report, workDir);
                RunStoryModeExpressionCases(report, workDir);
                RunUiCases(report, workDir);
                RunImageUiCases(report, workDir);
                RunWorkbenchCases(report, workDir);
                RunStoryTalkTimingCases(report);
                RunGazeSuppressionCases(report);
                RunManualExpressionCases(report, workDir);
                RunWatermarkSyncCases(report, workDir);
            }
            catch (Exception e)
            {
                Check(report, "exception", false, e.GetType().Name + ": " + e.Message + "\n" + e.StackTrace);
            }
            finally
            {
                StoryProgressStore.ResetFilePathForTest();
                StoryStorage.ResetDataRootForTest();
                StoryJsonPicker.ResetTestHooks();
                StoryBackgroundPicker.ResetTestHooks();
                StoryFonts.ClearCacheForTest();
                SettingsStore.ResetTestHooks();
                SettingsStore.ClearFilePathForTest();
            }

            report.finishedAt = DateTime.UtcNow.ToString("o");
            report.total = report.cases.Count;
            report.passed = report.cases.Count(c => c.pass);
            report.failed = report.cases.Count(c => !c.pass);
            var jsonPath = Path.Combine(outDir, "story-v2-selftest.json");
            File.WriteAllText(jsonPath, JsonUtility.ToJson(report, true), new UTF8Encoding(false));
            Debug.Log("CI_STORY_V2_RESULT ok=" + (report.failed == 0)
                + " total=" + report.total + " passed=" + report.passed
                + " failed=" + report.failed + " json=" + jsonPath);
            if (report.failed > 0)
            {
                foreach (var item in report.cases)
                {
                    if (!item.pass) Debug.LogError("CI_STORY_V2_FAIL " + item.name + " detail=" + item.detail);
                }
                if (Application.isBatchMode) EditorApplication.Exit(2);
                return;
            }
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }

        private static void RunDataCases(Report report, string workDir)
        {
            var fixtureDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..",
                "docs", "fixtures", "story"));
            var fixtureJson = File.ReadAllText(Path.Combine(fixtureDir, "剧情-星期天的姜茶.json"), Encoding.UTF8);
            var fixtureMd = File.ReadAllText(Path.Combine(fixtureDir, "剧情-星期天的姜茶.md"), Encoding.UTF8);

            var jsonAudit = StoryImportValidator.Audit(fixtureJson);
            var jsonChapter = jsonAudit.Book != null ? jsonAudit.Book.GetChapter("ch1") : null;
            var nodeOrder = jsonChapter != null ? string.Join(",", jsonChapter.NodeOrder.ToArray()) : string.Empty;
            var pagesTotal = 0;
            if (jsonChapter != null)
            {
                foreach (var id in jsonChapter.NodeOrder) pagesTotal += jsonChapter.GetNode(id).GetPages().Length;
            }
            var jsonOk = jsonAudit.Status == StoryImportAuditStatus.New
                && jsonAudit.Book != null && jsonAudit.Book.Count == 1
                && jsonChapter != null && jsonChapter.Title == "星期天的姜茶"
                && jsonChapter.Start == "s1" && jsonChapter.GoodAt == 6
                && jsonChapter.NodeOrder.Count == 18 && pagesTotal == 36
                && jsonChapter.Endings.Count == 4
                && jsonChapter.GetNode("s2").HasExpr && jsonChapter.GetNode("s2").Expr == "＞＜"
                && jsonChapter.GetNode("m1").HasExpr && jsonChapter.GetNode("m1").Expr == "脸红"
                && jsonChapter.GetNode("n2").HasExpr && jsonChapter.GetNode("n2").Expr == string.Empty
                && !jsonChapter.GetNode("s1").HasExpr
                && !jsonChapter.GetNode("s1").HasBg
                && jsonChapter.GetNode("s1").Choices.Count == 0
                && jsonChapter.GetNode("s3").Choices.Count == 3
                && jsonChapter.GetNode("g2").HasNext && jsonChapter.GetNode("g2").Next == "end:good"
                && jsonChapter.GetNode("s3").GetPages().Length == 2
                && jsonChapter.GetNode("m2").GetPages().Length == 2;
            Check(report, "fixture.json", jsonOk,
                "status=" + jsonAudit.Status + " id=" + jsonAudit.Id + " nodes=" + nodeOrder
                + " pages=" + pagesTotal + " msg=" + jsonAudit.Message);

            var mdAudit = StoryImportValidator.AuditDsl(fixtureMd);
            var mdChapter = mdAudit.Book != null ? mdAudit.Book.GetChapter("ch1") : null;
            var mdDiff = string.Empty;
            var mdOk = mdAudit.Status == StoryImportAuditStatus.New
                && mdAudit.Title == "星期天的姜茶"
                && mdChapter != null && ChapterEqual(jsonChapter, mdChapter, out mdDiff);
            Check(report, "fixture.mdEqualsJson", mdOk,
                "status=" + mdAudit.Status + " title=" + mdAudit.Title + " diff=" + mdDiff + " msg=" + mdAudit.Message);

            var dsl = StoryDsl.ToDsl(jsonChapter);
            StoryChapter reparsed;
            string parseError;
            var parseOk = StoryDsl.TryParse(dsl, out reparsed, out parseError);
            var roundDiff = string.Empty;
            var roundOk = parseOk && ChapterEqual(jsonChapter, reparsed, out roundDiff);
            Check(report, "fixture.dslRoundTrip", roundOk,
                "parse=" + parseOk + " diff=" + roundDiff + " err=" + parseError);

            var jsonTemplate = StoryTemplates.Json();
            var tplJsonAudit = StoryImportValidator.Audit(jsonTemplate);
            var mdTemplate = StoryTemplates.Markdown();
            var tplMdAudit = StoryImportValidator.AuditDsl(mdTemplate);
            var tplJsonOk = tplJsonAudit.Status == StoryImportAuditStatus.New
                && !tplJsonAudit.NormalizedJson.Contains("_说明")
                && jsonTemplate.Contains("_说明")
                && jsonTemplate.Contains("expr") && jsonTemplate.Contains("bg");
            var tplMdOk = tplMdAudit.Status == StoryImportAuditStatus.New
                && mdTemplate.Contains("//") && mdTemplate.Contains("#expr")
                && mdTemplate.Contains("#bg") && mdTemplate.Contains("---")
                && mdTemplate.Contains("->") && mdTemplate.Contains("#ending");
            var prompt = StoryTemplates.AiPrompt("脸红 / ＞＜");
            Check(report, "templates.valid", tplJsonOk && tplMdOk && prompt.Contains("bg") && prompt.Contains("expr")
                && prompt.Contains("bg") && prompt.Contains("good") && prompt.Contains("normal"),
                "json=" + tplJsonAudit.Status + " md=" + tplMdAudit.Status + " promptLen=" + prompt.Length);

            // 旧整本格式 + 内置四章往返
            var builtin = StoryDataLoader.LoadSync();
            var builtinOk = builtin != null && builtin.Count == 4
                && builtin.GetChapter("evening") != null && builtin.GetChapter("night") != null
                && builtin.GetChapter("rain") != null && builtin.GetChapter("sunday") != null
                && builtin.GetChapter("sunday").NodeOrder.Count == 18
                && builtin.GetChapter("sunday").Endings.Count == 4;
            var roundtripDetail = new StringBuilder();
            var builtinRoundOk = builtinOk;
            foreach (var id in new[] { "evening", "night", "rain", "sunday" })
            {
                var chapter = builtin != null ? builtin.GetChapter(id) : null;
                if (chapter == null) { builtinRoundOk = false; continue; }
                var text = StoryDsl.ToDsl(chapter);
                StoryChapter parsed;
                string err;
                var ok = StoryDsl.TryParse(text, out parsed, out err) && ChapterEqual(chapter, parsed, out var diff);
                if (!ok)
                {
                    builtinRoundOk = false;
                    roundtripDetail.Append(id).Append("=").Append(err ?? "diff").Append(";");
                }
            }
            Check(report, "builtin.fourChaptersAndDslRoundTrip", builtinRoundOk,
                "builtin=" + builtinOk + " detail=" + roundtripDetail);

            // 自定义字段语义：字段缺失=沿用，空=清除
            var customJson = "{\"title\":\"字段测试\",\"start\":\"a\",\"nodes\":{"
                + "\"a\":{\"text\":[\"p1\",\"p2\"],\"expr\":\"\",\"bg\":\"雨夜\",\"next\":\"b\",\"_说明\":\"ignore\"},"
                + "\"b\":{\"text\":\"单屏\",\"bg\":\"\",\"choices\":[{\"label\":\"去c\",\"bond\":-2,\"next\":\"c\",\"_x\":1}]},"
                + "\"c\":{\"text\":\"终\",\"expr\":\"脸红\"}},"
                + "\"endings\":{\"good\":{\"title\":\"好\",\"text\":\"\"},\"normal\":{\"title\":\"普通\",\"text\":\"完\"}}}";
            var customAudit = StoryImportValidator.Audit(customJson);
            var c = customAudit.Book != null ? customAudit.Book.GetChapter("ch1") : null;
            var customOk = customAudit.Status == StoryImportAuditStatus.New && c != null
                && c.GetNode("a").HasExpr && c.GetNode("a").Expr == string.Empty
                && c.GetNode("a").HasBg && c.GetNode("a").Bg == "雨夜"
                && c.GetNode("a").HasNext && c.GetNode("a").Choices.Count == 0
                && c.GetNode("a").GetPages().Length == 2
                && c.GetNode("b").HasExpr == false && c.GetNode("b").HasBg && c.GetNode("b").Bg == string.Empty
                && c.GetNode("b").Choices.Count == 1 && c.GetNode("b").Choices[0].Bond == -2
                && c.GetNode("b").HasNext == false && c.GetNode("c").HasNext == false
                && !customAudit.NormalizedJson.Contains("_说明")
                && c.Start == "a" && c.Endings["good"].Text == string.Empty;
            Check(report, "data.fieldPresenceAndUnknownIgnored", customOk,
                "status=" + customAudit.Status + " msg=" + customAudit.Message);

            // 校验错误样例（带节点 id/原因）
            var invalid = new List<KeyValuePair<string, string>>
            {
                Pair("notObject", "[]"),
                Pair("noNodes", "{\"title\":\"x\",\"endings\":{\"e\":{\"title\":\"E\",\"text\":\"T\"}}}"),
                Pair("emptyNodes", "{\"title\":\"x\",\"nodes\":{},\"endings\":{\"e\":{\"title\":\"E\",\"text\":\"T\"}}}"),
                Pair("nodeTextNumber", "{\"title\":\"x\",\"nodes\":{\"n1\":{\"text\":1}},\"endings\":{\"e\":{\"title\":\"E\",\"text\":\"T\"}}}"),
                Pair("nodeTextArrayMixed", "{\"title\":\"x\",\"nodes\":{\"n1\":{\"text\":[\"a\",1]}},\"endings\":{\"e\":{\"title\":\"E\",\"text\":\"T\"}}}"),
                Pair("nodeTextArrayEmpty", "{\"title\":\"x\",\"nodes\":{\"n1\":{\"text\":[]}},\"endings\":{\"e\":{\"title\":\"E\",\"text\":\"T\"}}}"),
                Pair("choicesNotArray", "{\"title\":\"x\",\"nodes\":{\"n1\":{\"text\":\"T\",\"choices\":{}}},\"endings\":{\"e\":{\"title\":\"E\",\"text\":\"T\"}}}"),
                Pair("choiceNoLabel", "{\"title\":\"x\",\"nodes\":{\"n1\":{\"text\":\"T\",\"choices\":[{\"next\":\"end\"}]}},\"endings\":{\"e\":{\"title\":\"E\",\"text\":\"T\"}}}"),
                Pair("choiceNoNext", "{\"title\":\"x\",\"nodes\":{\"n1\":{\"text\":\"T\",\"choices\":[{\"label\":\"L\"}]}},\"endings\":{\"e\":{\"title\":\"E\",\"text\":\"T\"}}}"),
                Pair("choiceEndMissing", "{\"title\":\"x\",\"nodes\":{\"n1\":{\"text\":\"T\",\"choices\":[{\"label\":\"L\",\"next\":\"end:nope\"}]}},\"endings\":{\"e\":{\"title\":\"E\",\"text\":\"T\"}}}"),
                Pair("nodeEndMissing", "{\"title\":\"x\",\"nodes\":{\"n1\":{\"text\":\"T\",\"next\":\"end:nope\"}},\"endings\":{\"e\":{\"title\":\"E\",\"text\":\"T\"}}}"),
                Pair("nextMissing", "{\"title\":\"x\",\"nodes\":{\"n1\":{\"text\":\"T\",\"next\":\"nope\"}},\"endings\":{\"e\":{\"title\":\"E\",\"text\":\"T\"}}}"),
                Pair("startMissing", "{\"title\":\"x\",\"start\":\"nope\",\"nodes\":{\"n1\":{\"text\":\"T\"}},\"endings\":{\"e\":{\"title\":\"E\",\"text\":\"T\"}}}"),
                Pair("noEndings", "{\"title\":\"x\",\"nodes\":{\"n1\":{\"text\":\"T\"}}}"),
                Pair("emptyEndings", "{\"title\":\"x\",\"nodes\":{\"n1\":{\"text\":\"T\"}},\"endings\":{}}"),
                Pair("exprNotString", "{\"title\":\"x\",\"nodes\":{\"n1\":{\"text\":\"T\",\"expr\":1}},\"endings\":{\"e\":{\"title\":\"E\",\"text\":\"T\"}}}"),
                Pair("bgNotString", "{\"title\":\"x\",\"nodes\":{\"n1\":{\"text\":\"T\",\"bg\":[]}},\"endings\":{\"e\":{\"title\":\"E\",\"text\":\"T\"}}}"),
                Pair("nextNotString", "{\"title\":\"x\",\"nodes\":{\"n1\":{\"text\":\"T\",\"next\":1}},\"endings\":{\"e\":{\"title\":\"E\",\"text\":\"T\"}}}"),
                Pair("endingTextNotString", "{\"title\":\"x\",\"nodes\":{\"n1\":{\"text\":\"T\"}},\"endings\":{\"e\":{\"title\":\"E\",\"text\":1}}}"),
                Pair("choiceBondNotNumber", "{\"title\":\"x\",\"nodes\":{\"n1\":{\"text\":\"T\",\"choices\":[{\"label\":\"L\",\"bond\":\"2\",\"next\":\"end\"}]}},\"endings\":{\"e\":{\"title\":\"E\",\"text\":\"T\"}}}"),
            };
            var invalidOk = true;
            var invalidDetail = new StringBuilder();
            foreach (var pair in invalid)
            {
                var audit = StoryImportValidator.Audit(pair.Value);
                if (audit.Status != StoryImportAuditStatus.Invalid || string.IsNullOrEmpty(audit.Message))
                {
                    invalidOk = false;
                    invalidDetail.Append(pair.Key).Append("=").Append(audit.Status).Append(";");
                }
            }
            var nodeIdErrors = StoryImportValidator.Audit("{\"title\":\"x\",\"nodes\":{\"abc\":{\"text\":\"T\",\"choices\":[{\"label\":\"L\",\"next\":\"end:missing\"}]}},\"endings\":{\"e\":{\"title\":\"E\",\"text\":\"T\"}}}");
            var nodeIdMsgOk = nodeIdErrors.Message.Contains("abc") && nodeIdErrors.Message.Contains("结局");
            Check(report, "validate.invalidRejectedWithNodeInfo", invalidOk && nodeIdMsgOk,
                invalidOk ? "all=" + invalid.Count + " nodeMsg=" + nodeIdErrors.Message : invalidDetail.ToString());

            // 旧整本兼容 + DSL 特殊语法/转义容错
            var oldBook = "{\"id\":\"old-book\",\"title\":\"旧书\",\"chapters\":{\"c1\":{\"title\":\"第一章\",\"start\":\"n1\",\"nodes\":{\"n1\":{\"text\":\"T\",\"choices\":[{\"label\":\"L\",\"bond\":2,\"next\":\"end\"}]}},\"endings\":{\"normal\":{\"title\":\"N\",\"text\":\"end\"}}}}}";
            var oldAudit = StoryImportValidator.Audit(oldBook);
            var oldOk = oldAudit.Status == StoryImportAuditStatus.New && oldAudit.Id == "old-book"
                && oldAudit.Book.Count == 1;
            Check(report, "legacy.bookStillValid", oldOk,
                "status=" + oldAudit.Status + " msg=" + oldAudit.Message);

            var specialDsl = string.Join("\n", new[]
            {
                "// comment",
                "\\#title 转义标题",
                "#start",
                "#goodAt nope",
                "",
                "@s1",
                "\\#bg 测试一",
                "#expr",
                "第一行 // 中间不是注释",
                "---",
                "第二屏",
                "\\#这行是正文",
                "\u200b@不是节点",
                "> 选项一 | 2 | 脸红 | 台词 | end:good",
                "",
                "@s2",
                "#expr ＞＜",
                "#bg",
                "正文",
                "-> end",
                "",
                "#ending good 好结局 | 脸红 | 好",
                "结束",
                "",
                "#ending normal 普通结局 |  | ",
                "结束2"
            });
            var specialAudit = StoryImportValidator.AuditText(specialDsl);
            var sc = specialAudit.Book != null ? specialAudit.Book.GetChapter("ch1") : null;
            var specialOk = specialAudit.Status == StoryImportAuditStatus.New && sc != null
                && sc.Title == "转义标题" && sc.Start == "s1" && sc.GoodAt == 9
                && sc.GetNode("s1").HasBg && sc.GetNode("s1").Bg == "测试一"
                && sc.GetNode("s1").GetPages().Length == 2
                && sc.GetNode("s1").GetPages()[0] == "第一行 // 中间不是注释"
                && sc.GetNode("s1").GetPages()[1].Contains("#这行是正文")
                && sc.GetNode("s1").GetPages()[1].Contains("@不是节点")
                && sc.GetNode("s1").HasNext == false && sc.GetNode("s1").Choices.Count == 1
                && sc.GetNode("s2").HasExpr && sc.GetNode("s2").Expr == "＞＜"
                && sc.GetNode("s2").HasBg && sc.GetNode("s2").Bg == string.Empty
                && sc.GetNode("s2").Next == "end";
            Check(report, "dsl.escapesSpecialAndDefaults", specialOk,
                "status=" + specialAudit.Status + " title=" + (sc != null ? sc.Title : "null")
                + " msg=" + specialAudit.Message);

            var dslMissingNext = "@s1\ntext\n> label\n#ending good 好 | | \ntext\n";
            var dslBad = StoryImportValidator.AuditText(dslMissingNext);
            var dslInvalidOk = dslBad.Status == StoryImportAuditStatus.Invalid
                && dslBad.Message.Contains("s1") && dslBad.Message.Contains("next");
            var dslNoEndings = StoryImportValidator.AuditDsl("@s1\n正文\n");
            var dslNoEndingsOk = dslNoEndings.Status == StoryImportAuditStatus.Invalid
                && dslNoEndings.Message.Contains("endings");
            Check(report, "dsl.invalidClearErrors", dslInvalidOk && dslNoEndingsOk,
                "missingNext=" + dslBad.Message + " | noEndings=" + dslNoEndings.Message);

            // 导出格式设置持久化/钳制
            SettingsStore.Current.storyExportFormat = "md";
            SettingsStore.Save();
            var reloaded = SettingsStore.Load();
            var formatOk = reloaded != null && reloaded.storyExportFormat == "md";
            reloaded.storyExportFormat = "bogus";
            SettingsStore.Clamp(reloaded);
            formatOk &= reloaded.storyExportFormat == "json";
            Check(report, "settings.exportFormatPersistClamp", formatOk,
                "format=" + (reloaded != null ? reloaded.storyExportFormat : "null"));
        }

        private static void RunSessionCases(Report report, string workDir)
        {
            var fixtureDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..",
                "docs", "fixtures", "story"));
            var fixtureJson = File.ReadAllText(Path.Combine(fixtureDir, "剧情-星期天的姜茶.json"), Encoding.UTF8);
            var fixtureAudit = StoryImportValidator.Audit(fixtureJson);
            var chapter = fixtureAudit.Book.GetChapter("ch1");
            var runner = new StoryRunner();
            runner.Start(chapter);
            var startOk = runner.Node != null && runner.Node.Id == "s1" && runner.Page == 0
                && runner.PageCount == 2 && !runner.IsLastPage && runner.LogCount == 1
                && !runner.CanGoBack && !runner.IsFinished && !runner.HasExpr && !runner.HasBg;
            var pageOk = runner.Advance() && runner.Page == 1 && runner.IsLastPage && runner.PastCount == 1
                && runner.LogCount == 2;
            var s2Ok = runner.Advance() && runner.Node.Id == "s2" && runner.Page == 0
                && runner.HasExpr && runner.Expr == "＞＜" && runner.LogCount == 3;
            // s1 第 2 屏是最后一屏但无 choices，应继续走顺序下一段；s2 第 1 屏不是最后一屏，不能提前选。
            Check(report, "engine.pagesLinearAndPersistentExpr", startOk && pageOk && s2Ok,
                "start=" + startOk + " page=" + pageOk + " s2=" + s2Ok);

            // 多屏 + choices：前屏不拦 Advance，也不允许 Choose；最后一屏才出选项
            var toS3 = AdvanceToNode(runner, "s3");
            var s3First = toS3 && runner.Node.Id == "s3" && runner.Page == 0 && !runner.IsLastPage
                && runner.Node.Choices.Count == 3;
            var earlyChoose = runner.Choose(0);
            var firstPageStill = runner.Node != null && runner.Node.Id == "s3" && runner.Page == 0;
            var s3Last = runner.Advance() && runner.Node.Id == "s3" && runner.Page == 1
                && runner.IsLastPage && runner.Node.Choices.Count == 3;
            var chooseBlocked = !runner.Advance() && runner.Node.Id == "s3" && runner.Score == 0;
            var s3Log = runner.LogCount == 6;
            Check(report, "engine.choicesOnlyOnLastPage", s3First && !earlyChoose && firstPageStill
                && s3Last && chooseBlocked && s3Log,
                "s3First=" + s3First + " early=" + earlyChoose + " firstStill=" + firstPageStill
                + " s3Last=" + s3Last + " blocked=" + chooseBlocked + " log=" + runner.LogCount);

            // 路线 good（姜茶 + 故事）、sweet（姜茶 + 拉钩）、nap（药 + 陪睡）
            var routeGood = CopyRunner(chapter);
            AdvanceToNode(routeGood, "s3");
            Advance(routeGood);
            routeGood.Choose(0); // 姜茶 +2
            AdvanceToNode(routeGood, "m2");
            Advance(routeGood);
            routeGood.Choose(0); // 故事 +2
            AdvanceUntilEnding(routeGood);
            var goodEnding = routeGood.IsFinished && routeGood.Ending != null && routeGood.Ending.Id == "good"
                && routeGood.Ending.Title == "一碗热面" && routeGood.Score == 4;

            var routeSweet = CopyRunner(chapter);
            AdvanceToNode(routeSweet, "s3");
            Advance(routeSweet);
            routeSweet.Choose(0); // 姜茶 +2
            AdvanceToNode(routeSweet, "m2");
            Advance(routeSweet);
            routeSweet.Choose(1); // 拉钩 +3
            AdvanceUntilEnding(routeSweet);
            var sweetEnding = routeSweet.IsFinished && routeSweet.Ending != null
                && routeSweet.Ending.Id == "sweet" && routeSweet.Ending.Title == "拉钩之约"
                && routeSweet.Score == 5;

            var routeNap = CopyRunner(chapter);
            AdvanceToNode(routeNap, "s3");
            Advance(routeNap);
            routeNap.Choose(2); // 药 +1
            AdvanceToNode(routeNap, "m2");
            Advance(routeNap);
            routeNap.Choose(2); // 陪睡 +2
            AdvanceUntilEnding(routeNap);
            var napEnding = routeNap.IsFinished && routeNap.Ending != null && routeNap.Ending.Id == "nap"
                && routeNap.Ending.Title == "十分钟" && routeNap.Score == 3;
            Check(report, "engine.threeRoutesEndings", goodEnding && sweetEnding && napEnding,
                "good=" + goodEnding + " sweet=" + sweetEnding + " nap=" + napEnding);

            // n2 节点 expr="" 清除持续表情；走 nap 路线检查
            var exprRunner = CopyRunner(chapter);
            AdvanceToNode(exprRunner, "s3");
            Advance(exprRunner);
            exprRunner.Choose(2);
            AdvanceToNode(exprRunner, "m1");
            var m1Expr = exprRunner.HasExpr && exprRunner.Expr == "脸红";
            AdvanceToNode(exprRunner, "m2");
            var m2Inherit = exprRunner.HasExpr && exprRunner.Expr == "脸红";
            Advance(exprRunner);
            exprRunner.Choose(2);
            AdvanceToNode(exprRunner, "n2");
            var n2Clear = exprRunner.HasExpr && exprRunner.Expr == string.Empty;
            AdvanceUntilEnding(exprRunner);
            var endingKeepsClear = exprRunner.IsFinished && exprRunner.HasExpr && exprRunner.Expr == string.Empty;
            Check(report, "engine.persistentExprSetInheritClear", m1Expr && m2Inherit && n2Clear && endingKeepsClear,
                "m1=" + m1Expr + " m2=" + m2Inherit + " n2=" + n2Clear + " ending=" + endingKeepsClear);

            // 自定义章节：next 优先/顺序/最后默认结局/goodAt/结局兜底/负羁绊/ending expr 不主动清
            var custom = MakeCustomChapter();
            var rCustom = new StoryRunner();
            rCustom.Start(custom);
            var orderOk = rCustom.Node.Id == "a" && rCustom.Advance() && rCustom.Node.Id == "c";
            Advance(rCustom); // c -> explicit end:good
            var explicitOk = rCustom.IsFinished && rCustom.Ending.Id == "good" && rCustom.Score == 0;
            var rDefault = new StoryRunner();
            rDefault.Start(custom, 1, "d");
            rDefault.Advance(); // d no next, last -> default normal (score1<goodAt3)
            var defaultNormal = rDefault.IsFinished && rDefault.Ending.Id == "normal";
            var rDefaultGood = new StoryRunner();
            rDefaultGood.Start(custom, 5, "d");
            rDefaultGood.Advance();
            var defaultGood = rDefaultGood.IsFinished && rDefaultGood.Ending.Id == "good";
            var rFallback = new StoryRunner();
            rFallback.Start(custom, 0, "d");
            rFallback.Finish("missing-id");
            var fallbackNormal = rFallback.IsFinished && rFallback.Ending != null && rFallback.Ending.Id == "normal";
            var emptyChapter = new StoryChapter { Id = "empty", Title = "无结局", GoodAt = 9 };
            var n1 = new StoryNode { Id = "n1" };
            n1.SetPages(new[] { "T" });
            emptyChapter.Nodes["n1"] = n1;
            emptyChapter.NodeOrder.Add("n1");
            emptyChapter.Start = "n1";
            var rEmpty = new StoryRunner();
            rEmpty.Start(emptyChapter);
            rEmpty.Advance();
            var emptyFallback = rEmpty.IsFinished && rEmpty.Ending != null
                && rEmpty.Ending.Title == "结局" && rEmpty.Ending.Text == string.Empty;
            var neg = new StoryRunner();
            neg.Start(custom, 5, "e");
            neg.Choose(0); // bond -2
            var negativeScore = neg.Score == 3 && neg.Node != null && neg.Node.Id == "c";
            Check(report, "engine.nextDefaultEndingFallbackNegativeBond",
                orderOk && explicitOk && defaultNormal && defaultGood && fallbackNormal && emptyFallback && negativeScore,
                "order=" + orderOk + " explicit=" + explicitOk + " normal=" + defaultNormal
                + " good=" + defaultGood + " fallback=" + fallbackNormal + " empty=" + emptyFallback
                + " neg=" + negativeScore);

            // bg/expr 状态：沿用/设置/清除/回退；结局保持
            var bgRunner = new StoryRunner();
            bgRunner.Start(custom);
            var bgA = bgRunner.HasExpr && bgRunner.Expr == "脸红" && bgRunner.HasBg && bgRunner.Bg == "雨夜";
            bgRunner.Advance(); // a -> c (c expr="", bg="")
            var bgC = bgRunner.HasExpr && bgRunner.Expr == string.Empty
                && bgRunner.HasBg && bgRunner.Bg == string.Empty;
            var backOk = bgRunner.GoBack() && bgRunner.Node.Id == "a" && bgRunner.Page == 0
                && bgRunner.HasExpr && bgRunner.Expr == "脸红" && bgRunner.HasBg && bgRunner.Bg == "雨夜"
                && !bgRunner.CanGoBack;
            Check(report, "engine.exprBgBackAndClear", bgA && bgC && backOk,
                "a=" + bgA + " c=" + bgC + " back=" + backOk);

            // 回退跨选择恢复 score/expr/bg，结局回退；不重复 log
            var backRunner = CopyRunner(chapter);
            AdvanceToNode(backRunner, "s3");
            Advance(backRunner);
            var logBeforeChoice = backRunner.LogCount;
            backRunner.Choose(2); // 药 +1 -> v1a (expr still ＞＜ from s2)
            var afterChoiceScore = backRunner.Score;
            var afterChoiceLog = backRunner.LogCount;
            var crossBack = backRunner.GoBack() && backRunner.Node != null && backRunner.Node.Id == "s3"
                && backRunner.IsLastPage && backRunner.Score == 0
                && backRunner.LogCount == logBeforeChoice
                && backRunner.Expr == "＞＜";
            var noDupLog = backRunner.LogCount == logBeforeChoice && afterChoiceLog == logBeforeChoice + 1;
            // 再走到结局后回退
            backRunner.Choose(0); // 姜茶 +2 -> t1a
            AdvanceToNode(backRunner, "m2");
            Advance(backRunner);
            backRunner.Choose(1); // 拉钩 +3 -> w1
            AdvanceUntilEnding(backRunner);
            var ending = backRunner.Ending != null ? backRunner.Ending.Id : "?";
            var endingLog = backRunner.LogCount;
            var endingBack = backRunner.GoBack() && !backRunner.IsFinished && backRunner.Ending == null
                && backRunner.Node != null && backRunner.Node.Id == "w2"
                && backRunner.LogCount == endingLog - 1 && backRunner.Score == 5;
            backRunner.Advance();
            var endingAgain = backRunner.IsFinished && backRunner.Ending != null && backRunner.Ending.Id == "sweet";
            Check(report, "engine.backCrossChoiceAndEnding", afterChoiceScore == 1 && crossBack && noDupLog
                && ending == "sweet" && endingBack && endingAgain,
                "choiceScore=" + afterChoiceScore + " cross=" + crossBack + " noDup=" + noDupLog
                + " ending=" + ending + " endingBack=" + endingBack + " again=" + endingAgain);

            // 回顾：同屏去重/上限/随进度保存；进入节点顺序/结局
            var logRunner = new StoryRunner();
            logRunner.Start(chapter);
            var logOne = logRunner.LogCount == 1 && logRunner.Log[0].kind == "node"
                && logRunner.Log[0].node == "s1" && logRunner.Log[0].page == 0
                && logRunner.Log[0].total == 2;
            logRunner.Advance();
            var logTwo = logRunner.LogCount == 2 && logRunner.Log[1].page == 1;
            var savedEntry = logRunner.ToProgressEntry("builtin");
            var restored = new StoryRunner();
            restored.Restore(chapter, savedEntry);
            var dedupeRestore = restored.Node != null && restored.Node.Id == "s1"
                && restored.Page == 1 && restored.LogCount == 2;
            var restart = new StoryRunner();
            restart.Start(chapter);
            restart.Advance();
            restart.Choose(0);
            restart.Restart();
            var restartOk = restart.Node != null && restart.Node.Id == "s1" && restart.Page == 0
                && restart.Score == 0 && restart.LogCount == 1 && !restart.CanGoBack
                && !restart.HasExpr && !restart.HasBg;
            var longChapter = MakeLongChapter(130, 1);
            var logCap = new StoryRunner();
            logCap.Start(longChapter);
            for (var i = 0; i < 125; i++) logCap.Advance();
            var capOk = logCap.LogCount == StoryRunner.MaxLog
                && logCap.Log[logCap.LogCount - 1].node == "n125"
                && logCap.Log[0].node == "n6";
            Check(report, "engine.reviewLogDedupeCapRestart", logOne && logTwo && dedupeRestore && restartOk && capOk,
                "one=" + logOne + " two=" + logTwo + " restore=" + dedupeRestore
                + " restart=" + restartOk + " cap=" + capOk + " first=" + (logCap.Log.Count > 0 ? logCap.Log[0].page : -1));

            // 回退上限 200
            var pagesRunner = new StoryRunner();
            pagesRunner.Start(MakeLongChapter(1, 210));
            for (var i = 0; i < 205; i++) pagesRunner.Advance();
            var pastCap = pagesRunner.PastCount == StoryRunner.MaxPast
                && pagesRunner.Page == 205 && pagesRunner.GoBack() && pagesRunner.Page == 204;
            Check(report, "engine.pastCapAndBack", pastCap,
                "past=" + pagesRunner.PastCount + " page=" + pagesRunner.Page);
        }

        private static void RunProgressCases(Report report, string workDir)
        {
            var path = Path.Combine(workDir, "story-v2-progress.json");
            StoryProgressStore.SetFilePathForTest(path);
            StoryProgressStore.Clear();

            // 旧档缺 page/expr/bg/log 也必须可读
            File.WriteAllText(path,
                @"{""entries"":[{""chapter"":""evening"",""node"":""s3"",""score"":5,""done"":false,""ending"":"""",""updatedAt"":""2026-01-01""}]}",
                new UTF8Encoding(false));
            var legacy = StoryProgressStore.Load("builtin", "evening");
            var legacyOk = legacy != null && legacy.node == "s3" && legacy.page == 0
                && !legacy.hasExpr && !legacy.hasBg && legacy.log != null && legacy.log.Count == 0;
            Check(report, "progress.legacyDefaults", legacyOk,
                "node=" + (legacy != null ? legacy.node : "null") + " page=" + (legacy != null ? legacy.page : -1));

            var fixtureDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..",
                "docs", "fixtures", "story"));
            var chapter = StoryImportValidator.Audit(File.ReadAllText(
                Path.Combine(fixtureDir, "剧情-星期天的姜茶.json"), Encoding.UTF8)).Book.GetChapter("ch1");
            var runner = new StoryRunner();
            runner.Start(chapter, 0, "m1");
            runner.Advance();
            var logCount = runner.LogCount;
            var entry = runner.ToProgressEntry("builtin");
            entry.log = ToPlainLog(runner);
            StoryProgressStore.Save(entry);
            var loaded = StoryProgressStore.Load("builtin", chapter.Id);
            var restore = new StoryRunner();
            restore.Restore(chapter, loaded);
            var restoreOk = loaded != null && loaded.page == 1 && loaded.hasExpr && loaded.expr == "脸红"
                && loaded.log != null && loaded.log.Count == logCount
                && restore.Node != null && restore.Node.Id == "m1" && restore.Page == 1
                && restore.HasExpr && restore.Expr == "脸红" && restore.LogCount == logCount
                && restore.Score == 0;
            var isolated = StoryProgressStore.Load("user-story", chapter.Id) == null;
            Check(report, "progress.saveRestoreAndIsolation", restoreOk && isolated,
                "entryPage=" + (loaded != null ? loaded.page : -1)
                + " restoreNode=" + (restore.Node != null ? restore.Node.Id : "null")
                + " log=" + restore.LogCount);

            // 结局存档恢复（done=true -> 直接进结局；不重复加结局 log）
            var endingRunner = new StoryRunner();
            endingRunner.Start(chapter);
            AdvanceToNode(endingRunner, "s3");
            Advance(endingRunner);
            endingRunner.Choose(2);
            AdvanceToNode(endingRunner, "m2");
            Advance(endingRunner);
            endingRunner.Choose(2);
            AdvanceUntilEnding(endingRunner);
            var endingEntry = endingRunner.ToProgressEntry("builtin");
            endingEntry.log = ToPlainLog(endingRunner);
            StoryProgressStore.Save(endingEntry);
            var endingLoaded = StoryProgressStore.Load("builtin", chapter.Id);
            var restoredEnding = new StoryRunner();
            restoredEnding.Restore(chapter, endingLoaded);
            var doneOk = restoredEnding.IsFinished && restoredEnding.Ending != null
                && restoredEnding.Ending.Id == "nap" && restoredEnding.LogCount == endingLoaded.log.Count
                && restoredEnding.Log[restoredEnding.LogCount - 1].kind == "ending";
            // 旧 done 存档无 log 也能恢复
            var oldDone = new StoryProgressEntry { storyId = "builtin", chapter = chapter.Id, node = "end", score = 9, done = true, ending = "good" };
            var oldDoneRunner = new StoryRunner();
            oldDoneRunner.Restore(chapter, oldDone);
            var oldDoneOk = oldDoneRunner.IsFinished && oldDoneRunner.Ending != null
                && oldDoneRunner.Ending.Id == "good" && oldDoneRunner.LogCount == 1;
            Check(report, "progress.endingRestoreAndLegacyDone", doneOk && oldDoneOk,
                "done=" + doneOk + " oldDone=" + oldDoneOk);
            StoryProgressStore.ResetFilePathForTest();
        }

        private static void RunStoryModeExpressionCases(Report report, string workDir)
        {
            var package = Path.Combine(Application.dataPath, "Live2D", "Model", "DaFeiYu");
            if (!Directory.Exists(package)) package = ResolvePackage();
            var model3Path = !string.IsNullOrEmpty(package) && Directory.Exists(package)
                ? Directory.GetFiles(package, "*.model3.json", SearchOption.AllDirectories).FirstOrDefault()
                : null;
            if (string.IsNullOrEmpty(model3Path))
            {
                Check(report, "expr.storyGuardFixture", false, "no model3 in " + package);
                return;
            }

            var scene = EditorSceneManager.OpenScene("Assets/Scenes/PetPortrait.unity");
            var host = UnityEngine.Object.FindObjectOfType<ModelHost>();
            if (host == null || !host.LoadForTest(package, model3Path, "story-v2-guard", "StoryV2Guard"))
            {
                Check(report, "expr.storyGuardFixture", false, "load failed package=" + package);
                return;
            }

            var exp = host.GetComponent<PetExpressions>();
            if (exp == null) exp = host.GetComponentInChildren<PetExpressions>(true);
            if (exp == null || exp.Names == null || exp.Names.Count < 2)
            {
                Check(report, "expr.storyGuardFixture", false, "expressions missing");
                return;
            }

            var idleName = exp.Names.Contains("屑屑眼") ? "屑屑眼" : exp.NameAt(0);
            var storyName = exp.Names.Contains("＞＜") ? "＞＜" : exp.NameAt(exp.Names.Count - 1);
            if (storyName == idleName)
            {
                storyName = exp.NameAt(0) == idleName ? exp.NameAt(1) : exp.NameAt(0);
            }

            var otherName = exp.Names.FirstOrDefault(n => n != idleName && n != storyName);
            if (string.IsNullOrEmpty(otherName)) otherName = storyName;

            var idleActions = host.GetComponent<PetIdleActions>();
            if (idleActions == null) idleActions = host.gameObject.AddComponent<PetIdleActions>();
            var presetRunner = host.GetComponent<PetPresetRunner>();
            if (presetRunner == null) presetRunner = host.gameObject.AddComponent<PetPresetRunner>();
            Invoke(presetRunner, "EnsureInit");
            Invoke(idleActions, "Awake");

            var settings = SettingsStore.Current;
            var prevAuto = settings.autoMode;
            var prevIdleEnabled = settings.idleActionsEnabled;
            var prevIdleExpressions = settings.idleExpressions != null
                ? new List<string>(settings.idleExpressions) : new List<string>();
            var prevIdleMotions = settings.idleMotions != null
                ? new List<string>(settings.idleMotions) : new List<string>();
            var prevIdleSmiles = settings.idleSmiles != null
                ? new List<string>(settings.idleSmiles) : new List<string>();
            var prevManual = settings.manualExpressions != null
                ? new List<string>(settings.manualExpressions) : new List<string>();
            var prevPresets = settings.customPresets != null
                ? new List<CustomPreset>(settings.customPresets) : new List<CustomPreset>();
            StoryView view = null;
            GameObject viewGo = null;
            try
            {
                PetModeGuard.ResetRuntimeStateForTest();
                PetModeGuard.ClearPendingForTest();
                settings.autoMode = true;
                settings.idleActionsEnabled = true;
                settings.idleExpressions = new List<string> { idleName };
                settings.idleMotions = new List<string>();
                settings.idleSmiles = new List<string>();
                settings.manualExpressions = new List<string>();
                settings.customPresets = new List<CustomPreset>();

                exp.ClearExpression();
                exp.ClearStoryExpression();
                exp.SetManualExpressions(new List<string>(), false);

                var now = 100f;
                idleActions.SetClockForTest(() => now);
                Invoke(idleActions, "Start");
                idleActions.RequestNextActionForTest();
                Invoke(idleActions, "Update");
                var idleStarted = exp.SelectedName == idleName && !exp.IsManualSelected(idleName);

                var entered = PetModeGuard.Enter(PetModeGuardKind.Story);
                viewGo = new GameObject("StoryV2GuardView");
                view = viewGo.AddComponent<StoryView>();
                SetField(view, "_modelHost", host);
                var chapter = new StoryChapter { Id = "sunday", Title = "星期天的姜茶", Start = "s2", GoodAt = 9 };
                var node = new StoryNode { Id = "s2", HasExpr = true, Expr = storyName };
                node.SetPages(new[] { "节点 expr 测试" });
                chapter.Nodes["s2"] = node;
                chapter.NodeOrder.Add("s2");
                chapter.Endings["good"] = new StoryEnding { Id = "good", Title = "好", Text = "g" };
                var runner = new StoryRunner();
                runner.Start(chapter);
                SetField(view, "_runner", runner);

                Invoke(view, "PrepareStoryExpressions");
                Invoke(view, "ApplyPersistentStoryExpression");
                var entryOk = idleStarted && entered && PetModeGuard.IsActive
                    && PetModeGuard.ActiveKind == PetModeGuardKind.Story
                    && !settings.autoMode && !settings.idleActionsEnabled
                    && exp.StoryExpressionName == storyName && exp.HasActiveExpression
                    && exp.ManualNames.Count == 0 && string.IsNullOrEmpty(exp.AutoName)
                    && exp.SelectedName != idleName && !exp.IsFlashing && !exp.ControllerEnabled;

                var playCountBefore = idleActions.PlayCount;
                settings.autoMode = true;
                settings.idleActionsEnabled = true;
                idleActions.RequestNextActionForTest();
                Invoke(idleActions, "Update");
                var guardBlockedIdle = idleActions.PlayCount == playCountBefore
                    && exp.StoryExpressionName == storyName && exp.SelectedName != idleName
                    && exp.ManualNames.Count == 0;

                Invoke(view, "LeaveStoryExpressions");
                PetModeGuard.Exit(PetModeGuardKind.Story);
                var restoreTrue = settings.autoMode && settings.idleActionsEnabled
                    && !PetModeGuard.IsActive && !exp.HasStoryExpression && !exp.IsFlashing;

                Check(report, "expr.storyGuardEntryClearsIdleGuardBlocksAndRestores",
                    entryOk && guardBlockedIdle && restoreTrue,
                    "idle=" + idleStarted + " enter=" + entryOk + " blocked=" + guardBlockedIdle
                    + " restoreTrue=" + restoreTrue + " names=" + idleName + "/" + storyName);

                settings.autoMode = false;
                settings.idleActionsEnabled = false;
                PetModeGuard.Enter(PetModeGuardKind.Story);
                var falseDuring = !settings.autoMode && !settings.idleActionsEnabled;
                PetModeGuard.Exit(PetModeGuardKind.Story);
                var restoreFalse = !settings.autoMode && !settings.idleActionsEnabled
                    && !PetModeGuard.IsActive && !PetModeGuard.PendingFileExists;
                Check(report, "expr.storyGuardOriginalFalseStaysFalse",
                    falseDuring && restoreFalse, "during=" + falseDuring + " after=" + restoreFalse);

                // 待机预设活跃时进入剧情：结束预设、恢复预设前手动层、只留 story 层。
                settings.autoMode = true;
                settings.idleActionsEnabled = true;
                PetModeGuard.ResetRuntimeStateForTest();
                PetModeGuard.ClearPendingForTest();
                exp.ClearExpression();
                exp.ClearStoryExpression();
                exp.SetManualExpressions(new List<string>(), false);
                var preset = new CustomPreset
                {
                    id = "guard_idle",
                    name = "guard idle",
                    modelId = host.CurrentId,
                    idleEnabled = true,
                    duration = 30f,
                    fade = 0.2f,
                    expressionNames = new List<string> { idleName }
                };
                var presetApplied = presetRunner.ApplyForIdle(preset);
                var presetActive = presetApplied && presetRunner.IsIdleApplied
                    && presetRunner.IsActive && exp.IsManualSelected(idleName);
                Invoke(view, "PrepareStoryExpressions");
                Invoke(view, "ApplyPersistentStoryExpression");
                var presetEnded = !presetRunner.IsIdleApplied && !presetRunner.IsActive
                    && exp.ManualNames.Count == 0 && exp.StoryExpressionName == storyName
                    && string.IsNullOrEmpty(exp.AutoName) && !exp.IsFlashing
                    && !exp.ControllerEnabled && PetModeGuard.IsActive;
                Invoke(view, "LeaveStoryExpressions");
                PetModeGuard.Exit(PetModeGuardKind.Story);
                var presetRestore = settings.autoMode && settings.idleActionsEnabled;

                // 自动表情 + flash 在换章/重玩式 Prepare 中被清理。
                PetModeGuard.ResetRuntimeStateForTest();
                PetModeGuard.ClearPendingForTest();
                exp.ClearExpression();
                exp.ClearStoryExpression();
                exp.SetManualExpressions(new List<string>(), false);
                settings.autoMode = true;
                settings.idleActionsEnabled = true;
                var autoStarted = exp.Play(otherName) && exp.SelectedName == otherName;
                Invoke(view, "PrepareStoryExpressions");
                Invoke(view, "ApplyPersistentStoryExpression");
                var autoCleared = autoStarted && string.IsNullOrEmpty(exp.AutoName)
                    && exp.SelectedName != otherName && !exp.ControllerEnabled
                    && exp.StoryExpressionName == storyName && !exp.IsFlashing;
                exp.Flash(otherName, 2.5f);
                var flashing = exp.IsFlashing;
                Invoke(view, "PrepareStoryExpressions");
                Invoke(view, "ApplyPersistentStoryExpression");
                var flashCleared = flashing && !exp.IsFlashing && exp.StoryExpressionName == storyName
                    && string.IsNullOrEmpty(exp.AutoName) && exp.ManualNames.Count == 0;
                Invoke(view, "LeaveStoryExpressions");
                PetModeGuard.Exit(PetModeGuardKind.Story);

                // 用户手动层在剧情准备时不被清掉。
                PetModeGuard.ResetRuntimeStateForTest();
                PetModeGuard.ClearPendingForTest();
                exp.ClearExpression();
                exp.ClearStoryExpression();
                exp.SetManualExpressions(new[] { otherName }, false);
                Invoke(view, "PrepareStoryExpressions");
                Invoke(view, "ApplyPersistentStoryExpression");
                var manualPreserved = exp.ManualNames.Count == 1 && exp.IsManualSelected(otherName)
                    && exp.StoryExpressionName == storyName;
                Invoke(view, "LeaveStoryExpressions");
                exp.ClearManualExpressions();
                PetModeGuard.Exit(PetModeGuardKind.Story);

                Check(report, "expr.storyGuardClearsPresetAutoFlashKeepsManual",
                    presetActive && presetEnded && presetRestore && autoCleared && flashCleared
                        && manualPreserved,
                    "preset=" + presetActive + " ended=" + presetEnded + " restore=" + presetRestore
                    + " autoClean=" + autoCleared + " flashClean=" + flashCleared
                    + " manual=" + manualPreserved);
            }
            finally
            {
                if (viewGo != null) UnityEngine.Object.DestroyImmediate(viewGo);
                PetModeGuard.ResetRuntimeStateForTest();
                PetModeGuard.ClearPendingForTest();
                idleActions.ClearClockForTest();
                settings.autoMode = prevAuto;
                settings.idleActionsEnabled = prevIdleEnabled;
                settings.idleExpressions = prevIdleExpressions;
                settings.idleMotions = prevIdleMotions;
                settings.idleSmiles = prevIdleSmiles;
                settings.manualExpressions = prevManual;
                settings.customPresets = prevPresets;
                exp.ClearExpression();
                exp.SetManualExpressions(new List<string>(), false);
            }
        }

        private static void RunImageUiCases(Report report, string workDir)
        {
            var srcDir = Path.Combine(workDir, "image-ui-src");
            Directory.CreateDirectory(srcDir);
            SettingsStore.SetFilePathForTest(Path.Combine(workDir, "image-ui-settings.json"));
            SettingsStore.ResetToDefaults();
            SettingsStore.Save();
            StoryStorage.SetDataRootForTest(Path.Combine(workDir, "image-ui-story"));
            StoryStorage.TestFailStep = null;
            StoryProgressStore.SetFilePathForTest(Path.Combine(workDir, "image-ui-progress.json"));
            StoryProgressStore.Clear();
            StoryJsonPicker.ResetTestHooks();
            StoryBackgroundPicker.ResetTestHooks();
            StoryImagePicker.ResetTestHooks();
            StoryImageLibrary.SetRootForTest(Path.Combine(workDir, "image-ui-lib"));
            StoryImageLibrary.ClearCaches();
            StoryFonts.ClearCacheForTest();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            StoryView view = null;
            Text body = null;
            Font font = null;
            try
            {
                var builtin = StoryDataLoader.LoadSync();
                var library = StoryLibrary.Build(builtin, new List<UserStory>());
                view = BuildUiView(out body, out font);
                SetField(view, "_library", library);
                SetField(view, "_builtinBook", builtin);
                view.OpenMenu();
                var libBtn = view.FindMenuButtonForTest("ImageLibrary");
                var menuHasLibrary = libBtn != null && view.HasImageLibraryButtonForTest();
                libBtn.onClick.Invoke();
                var emptyOk = view.IsImageLibraryOpen && view.ImageLibraryRowCountForTest == 0
                    && view.ImageLibraryEmptyVisibleForTest && view.ImageLibraryOverlayBlockingForTest;
                Check(report, "imageUi.emptyAndEntry", menuHasLibrary && emptyOk,
                    "button=" + menuHasLibrary + " open=" + view.IsImageLibraryOpen
                    + " rows=" + view.ImageLibraryRowCountForTest + " empty=" + view.ImageLibraryEmptyVisibleForTest
                    + " block=" + view.ImageLibraryOverlayBlockingForTest);

                // 多选导入（测试钩子模拟系统 picker 返回 4 个临时文件）
                var pick = new[]
                {
                    Path.Combine(srcDir, "雨夜.png"), Path.Combine(srcDir, "晴天.png"),
                    Path.Combine(srcDir, "缺失缩略.png"), Path.Combine(srcDir, "待删.png")
                };
                CreatePngFile(pick[0], 64, 48, false);
                CreatePngFile(pick[1], 48, 64, false);
                CreatePngFile(pick[2], 32, 32, false);
                CreatePngFile(pick[3], 32, 32, false);
                StoryImagePicker.TestPickHandler = (picked, cancel, error) => picked(new List<string>(pick));
                view.ClickImageLibraryImportForTest();
                var importedRows = view.ImageLibraryRowCountForTest;
                var tempDeleted = pick.All(p => !File.Exists(p));
                var infoOk = view.ImageLibraryRowInfoForTest(0).Contains("×")
                    && view.ImageLibraryRowInfoForTest(0).Contains("章节/剧场");
                var importOk = importedRows == 4 && tempDeleted && infoOk
                    && StoryImageLibrary.FindByName("雨夜") != null;
                Check(report, "imageUi.multiImportAndInfo", importOk,
                    "rows=" + importedRows + " tempDeleted=" + tempDeleted + " info=" + infoOk);

                // 错误/取消提示，不改库
                StoryImagePicker.TestPickHandler = (picked, cancel, error) => error("TOO_LARGE:1");
                view.ClickImageLibraryImportForTest();
                var tooLargeMsg = view.ImageLibraryStatusForTest.Contains("30MB")
                    && view.ImageLibraryRowCountForTest == 4;
                StoryImagePicker.TestPickHandler = (picked, cancel, error) => cancel();
                view.ClickImageLibraryImportForTest();
                var cancelMsg = view.ImageLibraryStatusForTest.Contains("取消")
                    && view.ImageLibraryRowCountForTest == 4;
                Check(report, "imageUi.importErrorCancel", tooLargeMsg && cancelMsg,
                    "tooLarge=" + tooLargeMsg + " cancel=" + cancelMsg);
                // picker 超时兜底 / 防重复 / 重试
                StoryImagePicker.TestPickHandler = (picked, cancel, error) => { };
                view.ClickImageLibraryImportForTest();
                var timeoutPending = view.ImageImportPendingForTest;
                view.ClickImageLibraryImportForTest();
                var stillPending = view.ImageImportPendingForTest;
                view.ExpireImageImportForTest();
                var timeoutCleared = !view.ImageImportPendingForTest
                    && view.ImageLibraryStatusForTest.Contains("超时");
                StoryImagePicker.TestPickHandler = (picked, cancel, error) => cancel();
                view.ClickImageLibraryImportForTest();
                var retryCancel = !view.ImageImportPendingForTest
                    && view.ImageLibraryStatusForTest.Contains("取消")
                    && view.ImageLibraryRowCountForTest == 4;
                Check(report, "imageUi.importPendingTimeoutRetry",
                    timeoutPending && stillPending && timeoutCleared && retryCancel,
                    "pending=" + timeoutPending + "/" + stillPending
                    + " cleared=" + timeoutCleared + " retry=" + retryCancel
                    + " status=" + view.ImageLibraryStatusForTest);
                StoryImagePicker.ResetTestHooks();
                view.CloseImageLibraryForTest();

                // 真实输入框路径：onEndEdit 保存；重名失败保留输入；不点保存直接关闭仍提交。
                view.OpenMenu();
                view.FindMenuButtonForTest("ImageLibrary").onClick.Invoke();
                var rainyIndex = FindImageRowIndex(view, "雨夜");
                var rainyInput = view.ImageLibraryNameInputForTest(rainyIndex);
                rainyInput.text = "雨夜改";
                view.InvokeImageLibraryNameEndEditForTest(rainyIndex);
                var endEditSaved = StoryImageLibrary.FindByName("雨夜改") != null;
                var afterSaveIndex = FindImageRowIndex(view, "雨夜改");
                var dupInput = view.ImageLibraryNameInputForTest(afterSaveIndex);
                dupInput.text = "晴天";
                view.InvokeImageLibraryNameEndEditForTest(afterSaveIndex);
                var dupRejected = StoryImageLibrary.Get(view.ImageLibraryEntryForTest(afterSaveIndex).id).name == "雨夜改"
                    && dupInput.text == "晴天" && view.ImageLibraryStatusForTest.Contains("失败");
                var closeInput = view.ImageLibraryNameInputForTest(afterSaveIndex);
                closeInput.text = "关闭名";
                view.RequestCloseImageLibraryForTest();
                var closeFlushSaved = !view.IsImageLibraryOpen && StoryImageLibrary.FindByName("关闭名") != null
                    && StoryImageLibrary.FindByName("雨夜改") == null;
                view.OpenMenu();
                view.FindMenuButtonForTest("ImageLibrary").onClick.Invoke();
                var reopenedName = view.ImageLibraryEntryForTest(FindImageRowIndex(view, "关闭名")) != null;
                Check(report, "imageUi.renameEndEditDupCloseFlush",
                    endEditSaved && dupRejected && closeFlushSaved && reopenedName,
                    "endEdit=" + endEditSaved + " dup=" + dupRejected + " closeFlush=" + closeFlushSaved
                    + " reopen=" + reopenedName);

                // 导入前兜底提交：改完名字直接点导入，旧改名仍保存。
                var renameIdx = FindImageRowIndex(view, "关闭名");
                var importInput = view.ImageLibraryNameInputForTest(renameIdx);
                importInput.text = "导入前名";
                var pick2 = Path.Combine(srcDir, "新增.png");
                CreatePngFile(pick2, 24, 24, false);
                StoryImagePicker.TestPickHandler = (picked, cancel, error) =>
                    picked(new List<string> { pick2 });
                view.ClickImageLibraryImportForTest();
                StoryImagePicker.ResetTestHooks();
                var flushBeforeImport = StoryImageLibrary.FindByName("导入前名") != null
                    && StoryImageLibrary.FindByName("新增") != null
                    && view.ImageLibraryRowCountForTest == 5;
                Check(report, "imageUi.importFlushPendingRename", flushBeforeImport,
                    "renamed=" + (StoryImageLibrary.FindByName("导入前名") != null)
                    + " imported=" + (StoryImageLibrary.FindByName("新增") != null)
                    + " rows=" + view.ImageLibraryRowCountForTest);

                // 缩略图缺失占位
                var missingThumb = StoryImageLibrary.FindByName("缺失缩略");
                if (missingThumb != null)
                {
                    var thumb = StoryImageLibrary.ResolveThumbPathById(missingThumb.id);
                    if (File.Exists(thumb)) File.Delete(thumb);
                    StoryImageLibrary.ClearThumbnailCache();
                    view.CloseImageLibraryForTest();
                    view.OpenMenu();
                    view.FindMenuButtonForTest("ImageLibrary").onClick.Invoke();
                    var idx = FindImageRowIndex(view, "缺失缩略");
                    var placeholderOk = idx >= 0 && view.ImageLibraryRowPlaceholderActiveForTest(idx);
                    Check(report, "imageUi.missingThumbPlaceholder", placeholderOk, "index=" + idx);
                }

                // 删除未引用：直接删；删除被引用：先确认，删后当前场景回退。
                var delIdx = FindImageRowIndex(view, "待删");
                view.ClickImageLibraryDeleteForTest(delIdx);
                var unrefDeleted = StoryImageLibrary.FindByName("待删") == null
                    && !view.IsCardOpen && view.ImageLibraryRowCountForTest == 4;
                var storyJson = "{\"id\":\"imgref\",\"title\":\"图引用\",\"chapters\":{\"ch1\":{\"title\":\"章\",\"start\":\"a\",\"goodAt\":3,\"nodes\":{\"a\":{\"text\":\"A\",\"bg\":\"导入前名\"}},\"endings\":{\"good\":{\"title\":\"好\",\"text\":\"G\"},\"normal\":{\"title\":\"普通\",\"text\":\"N\"}}}}}";
                StoryUserStore.CommitImport(StoryImportValidator.Audit(storyJson));
                var refIdx = FindImageRowIndex(view, "导入前名");
                view.ClickImageLibraryDeleteForTest(refIdx);
                var confirmShown = view.IsCardOpen && view.IsImageLibraryOpen
                    && view.CardTitleForTest.Contains("删除");
                view.ConfirmCardForTest();
                var refDeleted = StoryImageLibrary.FindByName("导入前名") == null
                    && !view.IsCardOpen && view.ImageLibraryRowCountForTest == 3;
                Check(report, "imageUi.deleteUnrefAndConfirmRef",
                    unrefDeleted && confirmShown && refDeleted,
                    "unref=" + unrefDeleted + " confirm=" + confirmShown + " ref=" + refDeleted);

                // 返回键先关图片库
                var backClosed = view.HandleBackForTest() && !view.IsImageLibraryOpen;
                Check(report, "imageUi.backClosesLibrary", backClosed, "closed=" + backClosed);

                // 场景图状态：设/沿用/切/清除/回退/存档恢复/缺图/同图不淡入/换章隐藏/预加载。
                var chapter = BuildImageTestChapter();
                var refChapter = new StoryChapterRef
                {
                    StoryId = StoryLibraryConstants.BuiltinId, StoryTitle = "内置剧情",
                    IsBuiltin = true, ChapterId = "imgtest", Chapter = chapter
                };
                Invoke(view, "StartChapter", refChapter, 0, null, false);
                if (view.IsTyping) view.Advance();
                var apply0 = view.SceneApplyCountForTest;
                view.AdvanceSceneBackgroundForTest(0.4f);
                var aScene = view.SceneBackgroundNameForTest == "晴天"
                    && view.SceneBackgroundVisibleForTest && !view.SceneFadeRunningForTest;
                view.Advance();
                if (view.IsTyping) view.Advance();
                view.AdvanceSceneBackgroundForTest(0.4f);
                var bScene = view.SceneBackgroundNameForTest == "晴天"
                    && view.SceneApplyCountForTest == apply0
                    && view.SceneBackgroundVisibleForTest;
                view.GoBackForTest();
                if (view.IsTyping) view.Advance();
                var restoreScene = view.SceneBackgroundNameForTest == "晴天";
                Invoke(view, "ApplySceneBackground");
                var noRepeatFade = view.SceneApplyCountForTest == apply0;
                // 切到另一节点 bg：清空
                view.OpenMenu();
                // 回到场景测试章节前先关闭图片库目录/菜单
                view.CloseMenu();
                var saved = new StoryProgressEntry
                {
                    storyId = StoryLibraryConstants.BuiltinId, chapter = "imgtest", node = "a", page = 0,
                    score = 0, hasBg = true, bg = "晴天"
                };
                Invoke(view, "StartChapterWithProgress", refChapter, saved, false);
                if (view.IsTyping) view.Advance();
                view.AdvanceSceneBackgroundForTest(0.4f);
                var restoredScene = view.SceneBackgroundNameForTest == "晴天"
                    && view.SceneBackgroundVisibleForTest;
                Check(report, "imageUi.sceneStateAndRestore",
                    aScene && bScene && restoreScene && noRepeatFade && restoredScene,
                    "a=" + aScene + " b=" + bScene + " back=" + restoreScene
                    + " noRepeat=" + noRepeatFade + " restored=" + restoredScene + " apply=" + apply0);

                // 换章隐藏 & 缺图回退
                var noBgChapter = new StoryChapter { Id = "nobg", Title = "无bg", Start = "a", GoodAt = 3 };
                var nb = new StoryNode { Id = "a" };
                nb.SetPages(new[] { "无 bg" });
                noBgChapter.Nodes["a"] = nb;
                noBgChapter.NodeOrder.Add("a");
                noBgChapter.Endings["good"] = new StoryEnding { Id = "good", Title = "好", Text = "G" };
                noBgChapter.Endings["normal"] = new StoryEnding { Id = "normal", Title = "普通", Text = "N" };
                var noBgRef = new StoryChapterRef
                {
                    StoryId = StoryLibraryConstants.BuiltinId, StoryTitle = "内置剧情",
                    IsBuiltin = true, ChapterId = "nobg", Chapter = noBgChapter
                };
                Invoke(view, "StartChapter", noBgRef, 0, null, false);
                if (view.IsTyping) view.Advance();
                view.AdvanceSceneBackgroundForTest(0.4f);
                var hiddenOnSwitch = !view.SceneBackgroundVisibleForTest
                    && view.SceneBackgroundNameForTest == string.Empty;

                var missingRef = new StoryChapterRef
                {
                    StoryId = StoryLibraryConstants.BuiltinId, StoryTitle = "内置剧情",
                    IsBuiltin = true, ChapterId = "missingbg",
                    Chapter = BuildMissingBgChapter()
                };
                Invoke(view, "StartChapter", missingRef, 0, null, false);
                if (view.IsTyping) view.Advance();
                view.AdvanceSceneBackgroundForTest(0.4f);
                var missingOk = !view.SceneBackgroundVisibleForTest
                    && view.SceneBackgroundNameForTest == string.Empty;
                Check(report, "imageUi.switchHideAndMissingFallback",
                    hiddenOnSwitch && missingOk,
                    "hidden=" + hiddenOnSwitch + " missing=" + missingOk);

                // 预加载当前/下一节点/选项目标
                StoryImageLibrary.ClearSceneCache();
                var preloadRef = new StoryChapterRef
                {
                    StoryId = StoryLibraryConstants.BuiltinId, StoryTitle = "内置剧情",
                    IsBuiltin = true, ChapterId = "preload", Chapter = BuildPreloadChapter()
                };
                Invoke(view, "StartChapter", preloadRef, 0, null, false);
                if (view.IsTyping) view.Advance();
                var names = view.PreloadSceneBackgroundsNowForTest();
                var preloadOk = names.Length == 2 && names.Contains("晴天") && names.Contains("新增")
                    && StoryImageLibrary.SceneCacheCountForTest >= 2;
                Check(report, "imageUi.preloadReachable", preloadOk,
                    "names=" + string.Join(",", names) + " cache=" + StoryImageLibrary.SceneCacheCountForTest);

                // 当前场景图改名同步（文件不变，不重淡入）
                Invoke(view, "StartChapter", refChapter, 0, null, false);
                if (view.IsTyping) view.Advance();
                view.AdvanceSceneBackgroundForTest(0.4f);
                var beforeRenameApply = view.SceneApplyCountForTest;
                view.OpenMenu();
                view.FindMenuButtonForTest("ImageLibrary").onClick.Invoke();
                var warmIdx = FindImageRowIndex(view, "晴天");
                var warmInput = view.ImageLibraryNameInputForTest(warmIdx);
                warmInput.text = "夜雨";
                view.InvokeImageLibraryNameEndEditForTest(warmIdx);
                var tieOk = view.Runner.Bg == "夜雨" && view.SceneBackgroundNameForTest == "夜雨"
                    && view.SceneApplyCountForTest == beforeRenameApply && view.SceneBackgroundVisibleForTest;
                Check(report, "imageUi.renameSyncCurrentSceneNoRefade", tieOk,
                    "bg=" + view.Runner.Bg + " scene=" + view.SceneBackgroundNameForTest
                    + " apply=" + beforeRenameApply + "/" + view.SceneApplyCountForTest);
                // P2-2：场景图显示中切换默认/预设/自选/清自定义，场景图仍保持，不重淡入不闪回。
                var p22Apply = view.SceneApplyCountForTest;
                var p22Layer = view.SceneActiveLayerForTest;
                var p22Path = view.SceneBackgroundPathForTest;
                var p22Name = view.SceneBackgroundNameForTest;
                Invoke(view, "CycleBackground", 1);
                var afterCycleBg = view.SceneApplyCountForTest == p22Apply
                    && view.SceneActiveLayerForTest == p22Layer
                    && view.SceneBackgroundPathForTest == p22Path
                    && view.SceneBackgroundNameForTest == p22Name
                    && view.SceneBackgroundVisibleForTest && !view.SceneFadeRunningForTest;
                Invoke(view, "SetBackgroundDefault");
                var afterDefaultBg = view.SceneApplyCountForTest == p22Apply
                    && view.SceneActiveLayerForTest == p22Layer
                    && view.SceneBackgroundNameForTest == p22Name
                    && view.SceneBackgroundVisibleForTest && !view.SceneFadeRunningForTest;
                var tempBg = new Texture2D(8, 8, TextureFormat.RGBA32, false);
                tempBg.SetPixels32(new Color32[64]);
                tempBg.Apply(false, false);
                Invoke(view, "ApplyCustomBackground", tempBg, view.ViewCamera);
                var afterCustomBg = view.SceneApplyCountForTest == p22Apply
                    && view.SceneActiveLayerForTest == p22Layer
                    && view.SceneBackgroundNameForTest == p22Name
                    && view.SceneBackgroundVisibleForTest && !view.SceneFadeRunningForTest;
                Invoke(view, "ApplyChapterBackground");
                var afterClearCustomBg = view.SceneApplyCountForTest == p22Apply
                    && view.SceneActiveLayerForTest == p22Layer
                    && view.SceneBackgroundPathForTest == p22Path
                    && view.SceneBackgroundNameForTest == p22Name
                    && view.SceneBackgroundVisibleForTest && !view.SceneFadeRunningForTest
                    && StoryImageLibrary.SceneCacheContainsForTest(p22Path);
                Check(report, "imageUi.sceneBgSurvivesChapterBackgroundChange",
                    afterCycleBg && afterDefaultBg && afterCustomBg && afterClearCustomBg,
                    "cycle=" + afterCycleBg + " default=" + afterDefaultBg
                    + " custom=" + afterCustomBg + " clearCustom=" + afterClearCustomBg
                    + " apply=" + p22Apply + "/" + view.SceneApplyCountForTest
                    + " layer=" + p22Layer + "/" + view.SceneActiveLayerForTest
                    + " visible=" + view.SceneBackgroundVisibleForTest);

                // bg="" 仍淡出回退默认
                var clearChapter = new StoryChapter { Id = "clearbg", Title = "清场景", Start = "a", GoodAt = 3 };
                var ca = new StoryNode { Id = "a", HasBg = true, Bg = "新增", HasNext = true, Next = "b" };
                ca.SetPages(new[] { "C1" });
                var cb = new StoryNode { Id = "b", HasBg = true, Bg = "" };
                cb.SetPages(new[] { "C2" });
                clearChapter.Nodes["a"] = ca; clearChapter.Nodes["b"] = cb;
                clearChapter.NodeOrder.Add("a"); clearChapter.NodeOrder.Add("b");
                clearChapter.Endings["good"] = new StoryEnding { Id = "good", Title = "好", Text = "G" };
                clearChapter.Endings["normal"] = new StoryEnding { Id = "normal", Title = "普通", Text = "N" };
                var clearRef = new StoryChapterRef
                {
                    StoryId = StoryLibraryConstants.BuiltinId, StoryTitle = "内置剧情",
                    IsBuiltin = true, ChapterId = "clearbg", Chapter = clearChapter
                };
                Invoke(view, "StartChapter", clearRef, 0, null, false);
                if (view.IsTyping) view.Advance();
                view.AdvanceSceneBackgroundForTest(0.4f);
                var clearBefore = view.SceneBackgroundVisibleForTest && view.SceneBackgroundNameForTest == "新增";
                view.Advance();
                if (view.IsTyping) view.Advance();
                view.AdvanceSceneBackgroundForTest(0.4f);
                var clearEmpty = !view.SceneBackgroundVisibleForTest
                    && view.SceneBackgroundNameForTest == string.Empty;
                Check(report, "imageUi.bgEmptyClears", clearBefore && clearEmpty,
                    "before=" + clearBefore + " empty=" + clearEmpty);

                // 恢复当前图场景以验证删除当前图回退
                Invoke(view, "StartChapter", refChapter, 0, null, false);
                if (view.IsTyping) view.Advance();
                var awaitRename = StoryImageLibrary.FindByName("夜雨") != null;
                if (awaitRename)
                {
                    view.AdvanceSceneBackgroundForTest(0.4f);
                }

                var nowIdx = FindImageRowIndex(view, "夜雨");
                view.ClickImageLibraryDeleteForTest(nowIdx);
                view.AdvanceSceneBackgroundForTest(0.4f);
                var deleteCurrentOk = StoryImageLibrary.FindByName("夜雨") == null
                    && !view.SceneBackgroundVisibleForTest
                    && view.SceneBackgroundNameForTest == string.Empty;
                Check(report, "imageUi.deleteCurrentSceneFallback", deleteCurrentOk,
                    "entryGone=" + (StoryImageLibrary.FindByName("夜雨") == null)
                    + " visible=" + view.SceneBackgroundVisibleForTest
                    + " name=[" + view.SceneBackgroundNameForTest + "]");
                view.CloseImageLibraryForTest();
            }
            finally
            {
                StoryImagePicker.ResetTestHooks();
                StoryJsonPicker.ResetTestHooks();
                StoryBackgroundPicker.ResetTestHooks();
                if (view != null && view.gameObject != null) UnityEngine.Object.DestroyImmediate(view.gameObject);
                if (body != null && body.transform.root != null)
                {
                    UnityEngine.Object.DestroyImmediate(body.transform.root.gameObject);
                }
                StoryImageLibrary.ResetRootForTest();
                StoryImageLibrary.ClearCaches();
                StoryProgressStore.ResetFilePathForTest();
                StoryStorage.ResetDataRootForTest();
                StoryStorage.ResetTestHooks();
                StoryFonts.ClearCacheForTest();
                StorySettingsSelfTestCleanupTransitions();
            }
        }

        private static int FindImageRowIndex(StoryView view, string name)
        {
            for (var i = 0; i < view.ImageLibraryRowCountForTest; i++)
            {
                var e = view.ImageLibraryEntryForTest(i);
                if (e != null && e.name == name) return i;
            }

            return -1;
        }

        private static StoryChapter BuildBackEdgeChapter()
        {
            var ch = new StoryChapter { Id = "backedge", Title = "回退边界", Start = "a", GoodAt = 3 };
            var a = new StoryNode { Id = "a", HasNext = true, Next = "b" };
            a.SetPages(new[] { "A" });
            var b = new StoryNode { Id = "b", HasNext = true, Next = "end" };
            b.SetPages(new[] { "B" });
            ch.Nodes["a"] = a; ch.Nodes["b"] = b;
            ch.NodeOrder.Add("a"); ch.NodeOrder.Add("b");
            ch.Endings["good"] = new StoryEnding { Id = "good", Title = "好", Text = "G" };
            ch.Endings["normal"] = new StoryEnding { Id = "normal", Title = "普通", Text = "N" };
            return ch;
        }

        private static StoryChapter BuildImageTestChapter()
        {
            var ch = new StoryChapter { Id = "imgtest", Title = "场景图测试", Start = "a", GoodAt = 3 };
            var a = new StoryNode { Id = "a", HasBg = true, Bg = "晴天", HasNext = true, Next = "b" };
            a.SetPages(new[] { "A" });
            var b = new StoryNode { Id = "b", HasNext = true, Next = "c" };
            b.SetPages(new[] { "B" });
            var c = new StoryNode { Id = "c", HasBg = true, Bg = "新增" };
            c.SetPages(new[] { "C" });
            ch.Nodes["a"] = a; ch.Nodes["b"] = b; ch.Nodes["c"] = c;
            ch.NodeOrder.Add("a"); ch.NodeOrder.Add("b"); ch.NodeOrder.Add("c");
            ch.Endings["good"] = new StoryEnding { Id = "good", Title = "好", Text = "G" };
            ch.Endings["normal"] = new StoryEnding { Id = "normal", Title = "普通", Text = "N" };
            return ch;
        }

        private static StoryChapter BuildMissingBgChapter()
        {
            var ch = new StoryChapter { Id = "missingbg", Title = "缺图", Start = "a", GoodAt = 3 };
            var a = new StoryNode { Id = "a", HasBg = true, Bg = "不存在的图" };
            a.SetPages(new[] { "缺图" });
            ch.Nodes["a"] = a;
            ch.NodeOrder.Add("a");
            ch.Endings["good"] = new StoryEnding { Id = "good", Title = "好", Text = "G" };
            ch.Endings["normal"] = new StoryEnding { Id = "normal", Title = "普通", Text = "N" };
            return ch;
        }

        private static StoryChapter BuildPreloadChapter()
        {
            var ch = new StoryChapter { Id = "preload", Title = "预加载", Start = "a", GoodAt = 3 };
            var a = new StoryNode { Id = "a", HasBg = true, Bg = "晴天", HasNext = true, Next = "b" };
            a.SetPages(new[] { "A" });
            var b = new StoryNode { Id = "b", HasBg = true, Bg = "新增" };
            b.SetPages(new[] { "B" });
            ch.Nodes["a"] = a; ch.Nodes["b"] = b;
            ch.NodeOrder.Add("a"); ch.NodeOrder.Add("b");
            ch.Endings["good"] = new StoryEnding { Id = "good", Title = "好", Text = "G" };
            ch.Endings["normal"] = new StoryEnding { Id = "normal", Title = "普通", Text = "N" };
            return ch;
        }

        private static void CreatePngFile(string path, int width, int height, bool transparent)
        {
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            var px = new Color32[width * height];
            for (var i = 0; i < px.Length; i++)
            {
                px[i] = new Color32(90, 140, 210, (byte)(transparent && i % 2 == 0 ? 0 : 255));
            }

            tex.SetPixels32(px);
            tex.Apply(false, false);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
        }

        private static void RunUiCases(Report report, string workDir)
        {
            SettingsStore.SetFilePathForTest(Path.Combine(workDir, "ui-settings.json"));
            SettingsStore.ResetToDefaults();
            SettingsStore.Save();
            StoryStorage.SetDataRootForTest(Path.Combine(workDir, "ui-story"));
            StoryStorage.TestFailStep = null;
            StoryProgressStore.SetFilePathForTest(Path.Combine(workDir, "ui-progress.json"));
            StoryProgressStore.Clear();
            StoryJsonPicker.ResetTestHooks();
            StoryBackgroundPicker.ResetTestHooks();
            StoryFonts.ClearCacheForTest();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            StoryView view = null;
            Text body = null;
            Font font = null;
            try
            {
                var builtin = StoryDataLoader.LoadSync();
                var library = StoryLibrary.Build(builtin, new List<UserStory>());
                view = BuildUiView(out body, out font);
                SetField(view, "_library", library);
                SetField(view, "_builtinBook", builtin);
                var sunday = library.FindChapter("builtin", "sunday");
                var evening = library.FindChapter("builtin", "evening");

                Invoke(view, "StartChapter", sunday, 0, null, false);
                var s1Start = view.Runner != null && view.Runner.Node != null && view.Runner.Node.Id == "s1"
                    && view.CurrentPageForTest == 0 && view.CurrentPageCountForTest == 2
                    && view.ChoiceCount == 0 && view.ReviewCountForTest == 1 && !view.CanGoBackForTest
                    && view.HasReadingButtonForTest("ReviewButton")
                    && view.HasReadingButtonForTest("BackButton");
                var reviewRect = view.ReadingButtonRectForTest("ReviewButton");
                var backRect = view.ReadingButtonRectForTest("BackButton");
                var continueRect = view.ReadingButtonRectForTest("ContinueButton");
                var layoutOk = reviewRect != null && backRect != null && continueRect != null
                    && Mathf.Approximately(reviewRect.sizeDelta.x, 160f)
                    && Mathf.Approximately(backRect.sizeDelta.x, 160f)
                    && Mathf.Approximately(continueRect.sizeDelta.x, 160f)
                    && Mathf.Approximately(reviewRect.sizeDelta.y, 56f)
                    && Mathf.Approximately(backRect.sizeDelta.y, 56f)
                    && Mathf.Approximately(continueRect.sizeDelta.y, 56f)
                    && Mathf.Approximately(reviewRect.anchoredPosition.y, backRect.anchoredPosition.y)
                    && Mathf.Approximately(backRect.anchoredPosition.y, continueRect.anchoredPosition.y);
                var gap1 = layoutOk ? backRect.anchoredPosition.x - 160f - reviewRect.anchoredPosition.x : -1f;
                var gap2 = layoutOk ? continueRect.anchoredPosition.x - 160f - backRect.anchoredPosition.x : -1f;
                var rightMargin = layoutOk ? -continueRect.anchoredPosition.x : -1f;
                layoutOk = layoutOk && Mathf.Abs(gap1 - 20f) < 0.01f && Mathf.Abs(gap2 - 20f) < 0.01f
                    && Mathf.Abs(rightMargin - 40f) < 0.01f;
                Check(report, "ui.readingButtonsUniformGap", layoutOk,
                    layoutOk ? ("w=160 gap=" + gap1.ToString("0.##") + "/" + gap2.ToString("0.##")
                        + " right=" + rightMargin.ToString("0.##"))
                    : "missing=" + (reviewRect == null) + (backRect == null) + (continueRect == null)
                        + " w=" + (reviewRect != null ? reviewRect.sizeDelta.x : -1f)
                        + " gap=" + gap1.ToString("0.##") + "/" + gap2.ToString("0.##")
                        + " right=" + rightMargin.ToString("0.##"));
                view.Advance(); // 完成第 1 屏打字
                var s1Text = view.DialogText.Contains("星期天早上") && !view.DialogText.Contains("\n\n");
                view.Advance();
                var page1 = view.CurrentPageForTest == 1
                    && view.CurrentPageCountForTest == 2 && view.ReviewCountForTest == 2
                    && view.CanGoBackForTest;
                view.Advance(); // 完成第 2 屏
                view.Advance();
                var toS2 = view.Runner.Node != null && view.Runner.Node.Id == "s2"
                    && view.RunnerHasExprForTest && view.RunnerExprForTest == "＞＜";
                Check(report, "ui.pagesReviewBackGate", s1Start && s1Text && page1 && toS2,
                    "start=" + s1Start + " text=" + s1Text + " page=" + page1 + " s2=" + toS2);

                var gotS3 = AdvanceUiToNodePage(view, "s3", 0);
                if (view.IsTyping) view.Advance();
                var s3FirstNoChoices = gotS3 && view.ChoiceCount == 0 && view.CurrentPageForTest == 0;
                view.Advance();
                var s3SecondTyping = view.CurrentPageForTest == 1 && view.CurrentPageCountForTest == 2;
                if (view.IsTyping) view.Advance();
                var s3Choices = s3SecondTyping && view.ChoiceCount == 3
                    && view.DialogText.Contains("你什么都没听见") && view.ReviewCountForTest == 6;
                view.OpenReviewForTest();
                var reviewOpen = view.IsReviewOpen && view.ReviewTextForTest.Contains("第 3 / 18 段 · 2/2")
                    && view.ReviewTextForTest.Contains("第 1 / 18 段 · 1/2");
                var nodeBefore = view.Runner.Node != null ? view.Runner.Node.Id : string.Empty;
                var pageBefore = view.CurrentPageForTest;
                view.Advance();
                var reviewBlocksAdvance = view.CurrentPageForTest == pageBefore
                    && view.Runner.Node != null && view.Runner.Node.Id == nodeBefore;
                view.CloseReviewForTest();
                Check(report, "ui.choicesOnlyLastPageAndReview", s3FirstNoChoices && s3Choices
                    && reviewOpen && reviewBlocksAdvance,
                    "first=" + s3FirstNoChoices + " choices=" + s3Choices + " review=" + reviewOpen
                    + " blocked=" + reviewBlocksAdvance);

                view.ChooseOption(0);
                var replyOk = view.ReplyText.Contains("红糖") && view.Runner.Score == 2;
                view.Advance(); // 应用选项后的节点
                if (view.IsTyping) view.Advance();
                var t1aOk = view.Runner.Node != null && view.Runner.Node.Id == "t1a"
                    && view.RunnerHasExprForTest && view.RunnerExprForTest == "＞＜";
                view.GoBackForTest();
                if (view.IsTyping) view.Advance();
                var backOk = view.Runner.Node != null && view.Runner.Node.Id == "s3"
                    && view.CurrentPageForTest == 1 && view.Runner.Score == 0
                    && view.ChoiceCount == 3 && view.ReviewCountForTest == 6
                    && view.RunnerHasExprForTest && view.RunnerExprForTest == "＞＜";
                Check(report, "ui.chooseBackRestoresScoreExprLog", replyOk && t1aOk && backOk,
                    "reply=" + replyOk + " t1a=" + t1aOk + " back=" + backOk);

                // 姜茶 + 故事 -> good；结局回退；再玩清空
                view.ChooseOption(0);
                view.Advance();
                var gotM2 = AdvanceUiToChoice(view, "m2");
                var m2Choices = gotM2 && view.ChoiceCount == 3 && view.Runner.Score == 2;
                view.ChooseOption(0); // 故事 +2
                view.Advance();
                var endingGood = AdvanceUiUntilEnding(view);
                var endingTitle = endingGood && view.Runner.Ending != null ? view.Runner.Ending.Title : "?";
                view.OpenReviewForTest();
                var endingReview = view.IsReviewOpen && view.ReviewTextForTest.Contains("结局：一碗热面");
                view.CloseReviewForTest();
                view.GoBackForTest();
                var endingBack = !view.Runner.IsFinished && view.Runner.Node != null
                    && view.Runner.Node.Id == "g2" && view.Runner.Score == 4
                    && view.CurrentPageForTest == view.Runner.Page && view.Runner.Page == 1;
                if (view.IsTyping) view.Advance();
                view.Advance(); // g2 last -> good
                if (view.IsTyping) view.Advance();
                var endingAgain = view.Runner.IsFinished && view.Runner.Ending != null
                    && view.Runner.Ending.Id == "good";
                view.RestartChapter();
                var restartOk = view.Runner.Node != null && view.Runner.Node.Id == "s1"
                    && view.CurrentPageForTest == 0 && view.Runner.Score == 0
                    && view.ReviewCountForTest == 1 && !view.CanGoBackForTest
                    && !view.RunnerHasExprForTest && view.ChoiceCount == 0;
                Check(report, "ui.routeGoodEndingBackRestart",
                    m2Choices && endingGood && endingTitle == "一碗热面" && endingReview
                    && endingBack && endingAgain && restartOk,
                    "m2=" + m2Choices + " ending=" + endingGood + "/" + endingTitle
                    + " review=" + endingReview + " back=" + endingBack + " again=" + endingAgain
                    + " restart=" + restartOk);

                // 菜单导出/模板/AI 提示/导入 MD/旧整本
                view.OpenMenu();
                var newButtons = new[] { "ExportFormatPrev", "ExportFormatNext",
                    "ExportChapter", "ExportTemplate", "AiPrompt" };
                var missingNew = newButtons.Where(n => view.FindMenuButtonForTest(n) == null).ToArray();
                if (view.FindMenuTextForTest("ExportFormatLabel") == null)
                {
                    missingNew = missingNew.Concat(new[] { "ExportFormatLabel" }).ToArray();
                }
                var menuTexts = view.OpenMenuRootTextsForTest();
                var noPhase23 = view.HasImageLibraryButtonForTest()
                    && menuTexts.Any(t => t == "图片库")
                    && view.HasWorkbenchButtonForTest()
                    && menuTexts.Any(t => t == "工作台");
                string expName = null, expContent = null;
                StoryJsonPicker.TestExportHandler = (name, content) =>
                {
                    expName = name; expContent = content; return "OK";
                };
                view.FindMenuButtonForTest("ExportFormatNext").onClick.Invoke();
                var formatMd = SettingsStore.Current.storyExportFormat == "md"
                    && view.ExportFormatLabelForTest == ".md 剧本";
                view.FindMenuButtonForTest("ExportChapter").onClick.Invoke();
                var chapterMdName = expName;
                var chapterMdContent = expContent;
                var chapterMdAudit = StoryImportValidator.AuditDsl(chapterMdContent ?? string.Empty);
                var exportMdOk = chapterMdName == "剧情-星期天的姜茶.md"
                    && chapterMdContent != null && chapterMdContent.Contains("#title 星期天的姜茶")
                    && chapterMdContent.Contains("---") && chapterMdContent.Contains("#expr")
                    && chapterMdAudit.Status == StoryImportAuditStatus.New
                    && chapterMdAudit.Book.GetChapter("ch1").NodeOrder.Count == 18;
                view.FindMenuButtonForTest("ExportFormatNext").onClick.Invoke(); // back to json
                var formatJson = SettingsStore.Current.storyExportFormat == "json"
                    && view.ExportFormatLabelForTest == ".json";
                view.FindMenuButtonForTest("ExportChapter").onClick.Invoke();
                var chapterJsonName = expName;
                var chapterJsonContent = expContent;
                var chapterJsonAudit = StoryImportValidator.Audit(chapterJsonContent ?? string.Empty);
                var exportJsonOk = chapterJsonName == "剧情-星期天的姜茶.json"
                    && chapterJsonContent != null && !chapterJsonContent.Contains("\"chapters\"")
                    && chapterJsonAudit.Status == StoryImportAuditStatus.New
                    && chapterJsonAudit.Book.GetChapter("ch1").NodeOrder.Count == 18;
                view.FindMenuButtonForTest("ExportTemplate").onClick.Invoke();
                var tplJsonName = expName;
                var tplJsonContent = expContent;
                var tplJsonAudit = StoryImportValidator.Audit(tplJsonContent ?? string.Empty);
                view.FindMenuButtonForTest("ExportFormatNext").onClick.Invoke();
                view.FindMenuButtonForTest("ExportTemplate").onClick.Invoke();
                var tplMdName = expName;
                var tplMdContent = expContent;
                var tplMdAudit = StoryImportValidator.AuditDsl(tplMdContent ?? string.Empty);
                view.FindMenuButtonForTest("AiPrompt").onClick.Invoke();
                var promptName = expName;
                var promptContent = expContent;
                var exportsOk = formatMd && exportMdOk && formatJson && exportJsonOk
                    && tplJsonName == "剧情模板.json" && tplJsonAudit.Status == StoryImportAuditStatus.New
                    && tplMdName == "剧情模板.md" && tplMdAudit.Status == StoryImportAuditStatus.New
                    && promptName == "剧情AI提示词.txt" && promptContent != null
                    && promptContent.Contains("bg") && promptContent.Contains("expr");
                var formatPersisted = SettingsStore.Load().storyExportFormat == "md";
                Check(report, "ui.menuExportFormatChapterTemplatePrompt",
                    missingNew.Length == 0 && noPhase23 && exportsOk && formatPersisted,
                    "missing=" + string.Join(",", missingNew) + " noWorkbenchAndHasImageLibrary=" + noPhase23
                    + " exports=" + exportsOk + " persist=" + formatPersisted
                    + " md=" + exportMdOk + " json=" + exportJsonOk);

                var fixtureDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..",
                    "docs", "fixtures", "story"));
                var mdPath = Path.Combine(workDir, "import-md.md");
                File.WriteAllText(mdPath, File.ReadAllText(
                    Path.Combine(fixtureDir, "剧情-星期天的姜茶.md"), Encoding.UTF8), new UTF8Encoding(false));
                StoryJsonPicker.TestImportHandler = (picked, cancel, error) => picked(mdPath);
                view.FindMenuButtonForTest("ImportStory").onClick.Invoke();
                var imported = StoryUserStore.Find("user-ch1");
                var importOk = imported != null && imported.Book != null
                    && imported.Book.GetChapter("ch1") != null
                    && imported.Book.GetChapter("ch1").NodeOrder.Count == 18
                    && view.ActiveStoryId == "user-ch1" && view.ActiveChapterId == "ch1"
                    && !File.Exists(mdPath) && !view.IsCardOpen
                    && view.StatusTextForTest.Contains("已导入");
                view.Advance();
                var importPlay = view.DialogText.Contains("星期天早上");
                Check(report, "ui.importMarkdownContent", importOk && importPlay,
                    "import=" + importOk + " play=" + importPlay);

                // 旧整本导出仍可用
                StoryJsonPicker.TestExportHandler = (name, content) =>
                {
                    expName = name; expContent = content; return "OK";
                };
                view.FindMenuButtonForTest("ExportStory").onClick.Invoke();
                var oldBook = expContent != null ? StoryBook.Parse(expContent) : null;
                var oldExportOk = expName == "story-user-ch1.json"
                    && expContent != null && expContent.Contains("\"chapters\"")
                    && oldBook != null && oldBook.Count == 1;
                Check(report, "ui.oldWholeBookExportRetained", oldExportOk,
                    "name=" + expName + " count=" + (oldBook != null ? oldBook.Count : -1));

                // 章节 ‹ › 换章保留设置菜单与滚动位置；位置/字体切换仍保持菜单。
                Invoke(view, "StartChapter", sunday, 0, null, false);
                view.OpenMenu();
                var menuScrollable = view.MenuScrollContentHeightForTest
                    > view.MenuScrollViewportHeightForTest;
                view.SetMenuScrollPositionForTest(0.25f);
                var scrollBefore = view.MenuScrollPositionForTest;
                var chapterBefore = view.ActiveChapterId;
                view.FindMenuButtonForTest("ChapterPrev").onClick.Invoke();
                var prevChapter = view.ActiveChapterId;
                var prevLabel = view.FindMenuTextForTest("ChapterLabel");
                var prevLabelText = prevLabel != null ? prevLabel.text : "null";
                var prevStatus = view.StatusTextForTest;
                var prevMenuOpen = view.IsMenuOpen;
                var prevScroll = view.MenuScrollPositionForTest;
                var rainTitle = library.FindChapter("builtin", "rain").Chapter.Title;
                view.FindMenuButtonForTest("ChapterNext").onClick.Invoke();
                var nextChapter = view.ActiveChapterId;
                var nextLabel = view.FindMenuTextForTest("ChapterLabel");
                var nextLabelText = nextLabel != null ? nextLabel.text : "null";
                var nextMenuOpen = view.IsMenuOpen;
                var nextScroll = view.MenuScrollPositionForTest;
                var positionBefore = SettingsStore.Current.storyPosition;
                var fontBefore = SettingsStore.Current.storyFont.family;
                view.FindMenuButtonForTest("PositionNext").onClick.Invoke();
                view.FindMenuButtonForTest("FontNext").onClick.Invoke();
                var positionFontMenuOpen = view.IsMenuOpen
                    && view.StatusTextForTest != null
                    && view.FindMenuTextForTest("PositionLabel") != null
                    && view.FindMenuTextForTest("FontFamilyLabel") != null;
                SettingsStore.Current.storyPosition = positionBefore;
                SettingsStore.Current.storyFont.family = fontBefore;
                Invoke(view, "RefreshMenuLabels");
                var cycleOk = prevChapter != chapterBefore && prevChapter == "rain"
                    && prevLabelText == rainTitle
                    && prevStatus.Contains("已切换章节")
                    && prevMenuOpen && nextChapter == chapterBefore
                    && nextLabelText == (chapterBefore == "sunday" ? "星期天的姜茶" : string.Empty)
                    && nextMenuOpen && menuScrollable
                    && Mathf.Abs(scrollBefore - nextScroll) < 0.02f
                    && Mathf.Abs(scrollBefore - prevScroll) < 0.02f
                    && positionFontMenuOpen;
                Check(report, "ui.chapterCycleKeepsMenuOpenAndScroll",
                    cycleOk,
                    "prev=" + prevChapter + "/" + prevLabelText
                    + " next=" + nextChapter + "/" + nextLabelText
                    + " expectedPrev=" + rainTitle
                    + " open=" + prevMenuOpen + "/" + nextMenuOpen
                    + " scroll=" + scrollBefore.ToString("0.00") + "->"
                    + prevScroll.ToString("0.00") + "/" + nextScroll.ToString("0.00")
                    + " scrollable=" + menuScrollable
                    + " posFontOpen=" + positionFontMenuOpen);
                view.CloseMenu();

                // P2-1：按钮/选项上触摸不触发 Advance；最后一段下一目标为结局时点回退只 GoBack 一次。
                var backEdge = BuildBackEdgeChapter();
                var backEdgeRef = new StoryChapterRef
                {
                    StoryId = StoryLibraryConstants.BuiltinId, StoryTitle = "内置剧情",
                    IsBuiltin = true, ChapterId = "backedge", Chapter = backEdge
                };
                Invoke(view, "StartChapter", backEdgeRef, 0, null, false);
                if (view.IsTyping) view.Advance();
                view.Advance(); // a -> b（最后一段，下一目标为结局）
                if (view.IsTyping) view.Advance();
                var pastBeforeBack = view.Runner.PastCount;
                var logBeforeBack = view.ReviewCountForTest;
                var backPoint = view.ReadingButtonScreenPointForTest("BackButton");
                var continuePoint = view.ReadingButtonScreenPointForTest("ContinueButton");
                view.HandlePointerForTest(backPoint, true, 7);
                view.HandlePointerForTest(backPoint, false, -1);
                view.HandlePointerForTest(continuePoint, true, 8);
                var pointerOverUiSafe = view.Runner.Node != null && view.Runner.Node.Id == "b"
                    && !view.Runner.IsFinished && view.Runner.PastCount == pastBeforeBack
                    && view.ReviewCountForTest == logBeforeBack;
                view.FindReadingButtonClickForTest("BackButton");
                var backOnce = view.Runner.Node != null && view.Runner.Node.Id == "a"
                    && !view.Runner.IsFinished && view.Runner.Ending == null
                    && view.Runner.PastCount == pastBeforeBack - 1
                    && view.ReviewCountForTest == logBeforeBack - 1;
                var typingBefore = view.IsTyping;
                var blankPoint = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
                view.HandlePointerForTest(blankPoint, true, 9);
                var typingComplete = typingBefore ? view.Runner.Node != null && view.Runner.Node.Id == "a" && !view.IsTyping : true;
                view.HandlePointerForTest(blankPoint, true, 9);
                if (view.IsTyping) view.Advance();
                var blankAdvance = view.Runner.Node != null && view.Runner.Node.Id == "b" && !view.Runner.IsFinished;
                Check(report, "ui.backOnLastNodeDoesNotAdvance",
                    pointerOverUiSafe && backOnce && typingComplete && blankAdvance,
                    "overUi=" + pointerOverUiSafe + " backOnce=" + backOnce
                    + " typingComplete=" + typingComplete + " blankAdvance=" + blankAdvance
                    + " node=" + (view.Runner.Node != null ? view.Runner.Node.Id : "?")
                    + " past=" + view.Runner.PastCount + " log=" + view.ReviewCountForTest);

                // 进度恢复：page/score/expr/log；done 直接进结局；旧三章仍可玩
                var saved = new StoryProgressEntry
                {
                    storyId = "builtin", chapter = "sunday", node = "m1", page = 1, score = 2,
                    hasExpr = true, expr = "脸红", hasBg = true, bg = "雨夜",
                    log = new List<StoryLogEntry>
                    {
                        new StoryLogEntry { kind = "node", node = "s1", page = 0, total = 2, text = "一" },
                        new StoryLogEntry { kind = "node", node = "s1", page = 1, total = 2, text = "二" },
                        new StoryLogEntry { kind = "node", node = "m1", page = 1, total = 2, text = "三" }
                    }
                };
                Invoke(view, "StartChapterWithProgress", sunday, saved, false);
                var restoredOk = view.Runner.Node != null && view.Runner.Node.Id == "m1"
                    && view.CurrentPageForTest == 1 && view.Runner.Score == 2
                    && view.RunnerHasExprForTest && view.RunnerExprForTest == "脸红"
                    && view.RunnerHasBgForTest && view.RunnerBgForTest == "雨夜"
                    && view.ReviewCountForTest == 3;
                var doneEntry = new StoryProgressEntry
                {
                    storyId = "builtin", chapter = "sunday", node = "end", page = 0, score = 3,
                    done = true, ending = "nap"
                };
                Invoke(view, "StartChapterWithProgress", sunday, doneEntry, false);
                if (view.IsTyping) view.Advance();
                var doneOk = view.Runner.IsFinished && view.Runner.Ending != null
                    && view.Runner.Ending.Id == "nap" && view.ChoiceCount == 2
                    && view.DialogText.Contains("十分钟");
                Invoke(view, "StartChapter", evening, 0, null, false);
                view.Advance();
                var oldChapterOk = view.Runner != null && view.Runner.Node != null
                    && view.Runner.Node.Id == "s1" && view.ChoiceCount == 3
                    && view.DialogText.Contains("你回来啦");
                Check(report, "ui.progressRestoreDoneAndOldChapter",
                    restoredOk && doneOk && oldChapterOk,
                    "restore=" + restoredOk + " done=" + doneOk + " old=" + oldChapterOk);
            }
            finally
            {
                StoryJsonPicker.ResetTestHooks();
                StoryBackgroundPicker.ResetTestHooks();
                if (view != null && view.gameObject != null) UnityEngine.Object.DestroyImmediate(view.gameObject);
                if (body != null && body.transform.root != null)
                {
                    UnityEngine.Object.DestroyImmediate(body.transform.root.gameObject);
                }
                StoryProgressStore.ResetFilePathForTest();
                StoryStorage.ResetDataRootForTest();
                StoryStorage.ResetTestHooks();
                StorySettingsSelfTestCleanupTransitions();
            }
        }

        private static bool AdvanceUiToNodePage(StoryView view, string nodeId, int page)
        {
            for (var i = 0; i < 80; i++)
            {
                if (view.Runner == null || view.Runner.IsFinished) return false;
                if (view.Runner.Node != null && view.Runner.Node.Id == nodeId && view.Runner.Page == page)
                {
                    if (view.IsTyping) view.Advance();
                    return true;
                }
                if (view.IsTyping) { view.Advance(); continue; }
                if (view.ChoiceCount > 0) return false;
                view.Advance();
            }
            return false;
        }

        private static bool AdvanceUiToChoice(StoryView view, string nodeId)
        {
            for (var i = 0; i < 120; i++)
            {
                if (view.Runner == null || view.Runner.IsFinished) return false;
                if (view.IsTyping) { view.Advance(); continue; }
                if (view.ChoiceCount > 0)
                {
                    return view.Runner.Node != null && view.Runner.Node.Id == nodeId;
                }
                view.Advance();
            }
            return false;
        }

        private static bool AdvanceUiUntilEnding(StoryView view)
        {
            for (var i = 0; i < 160; i++)
            {
                if (view.Runner == null) return false;
                if (view.Runner.IsFinished)
                {
                    if (view.IsTyping) view.Advance();
                    return true;
                }
                if (view.IsTyping) { view.Advance(); continue; }
                if (view.ChoiceCount > 0) return false;
                view.Advance();
            }
            return false;
        }

        private static void StorySettingsSelfTestCleanupTransitions()
        {
            foreach (var transition in UnityEngine.Object.FindObjectsOfType<StoryTransition>())
            {
                if (transition != null) UnityEngine.Object.DestroyImmediate(transition.gameObject);
            }
            var leftover = GameObject.Find("StoryTransition");
            if (leftover != null) UnityEngine.Object.DestroyImmediate(leftover);
        }

        private static StoryView BuildUiView(out Text body, out Font systemFont)
        {
            var root = new GameObject("StoryV2TestCanvas", typeof(RectTransform), typeof(Canvas),
                typeof(CanvasScaler), typeof(GraphicRaycaster));
            if (UnityEngine.Object.FindObjectOfType<EventSystem>() == null)
            {
                var esGo = new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
                esGo.transform.SetParent(root.transform, false);
            }
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            ((RectTransform)root.transform).sizeDelta = new Vector2(1920f, 1080f);
            var testScaler = root.GetComponent<CanvasScaler>();
            testScaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            testScaler.referenceResolution = new Vector2(1920f, 1080f);
            testScaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            testScaler.matchWidthOrHeight = 0.5f;
            var camGo = new GameObject("StoryV2TestCamera", typeof(Camera));
            camGo.transform.SetParent(root.transform, false);
            var cam = camGo.GetComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = 1f;
            cam.nearClipPlane = 0.01f;
            cam.farClipPlane = 100f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            camGo.transform.position = new Vector3(0f, 0f, -10f);
            camGo.tag = "MainCamera";
            systemFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var topBar = new GameObject("TopBar", typeof(RectTransform));
            topBar.transform.SetParent(root.transform, false);
            var topBarRect = (RectTransform)topBar.transform;
            topBarRect.anchorMin = new Vector2(0f, 1f);
            topBarRect.anchorMax = new Vector2(1f, 1f);
            topBarRect.pivot = new Vector2(0.5f, 1f);
            topBarRect.sizeDelta = new Vector2(0f, 92f);
            var title = CreateUiText(topBar.transform, "Title", systemFont, "章节");
            var step = CreateUiText(topBar.transform, "Step", systemFont, string.Empty);
            var bond = CreateUiText(topBar.transform, "Bond", systemFont, "羁绊 +0");
            var dialog = new GameObject("Dialog", typeof(RectTransform), typeof(Image));
            dialog.transform.SetParent(root.transform, false);
            var dialogRect = (RectTransform)dialog.transform;
            dialogRect.anchorMin = new Vector2(0f, 0f);
            dialogRect.anchorMax = new Vector2(1f, 0f);
            dialogRect.anchoredPosition = new Vector2(0f, 36f);
            dialogRect.sizeDelta = new Vector2(-120f, 340f);
            dialog.GetComponent<Image>().raycastTarget = false;
            CreateUiText(dialog.transform, "Speaker", systemFont, "她");
            var reply = CreateUiText(dialog.transform, "Reply", systemFont, string.Empty);
            body = CreateUiText(dialog.transform, "Body", systemFont, string.Empty);
            var choicesGo = new GameObject("Choices", typeof(RectTransform));
            choicesGo.transform.SetParent(dialog.transform, false);
            var choicesRect = (RectTransform)choicesGo.transform;
            var viewGo = new GameObject("TestStoryView");
            viewGo.transform.SetParent(root.transform, false);
            var view = viewGo.AddComponent<StoryView>();
            SetField(view, "_titleText", title);
            SetField(view, "_stepText", step);
            SetField(view, "_bondText", bond);
            SetField(view, "_replyText", reply);
            SetField(view, "_dialogText", body);
            SetField(view, "_choiceRoot", choicesRect);
            SetField(view, "_camera", cam);
            Invoke(view, "Awake");
            Canvas.ForceUpdateCanvases();
            return view;
        }

        private static Text CreateUiText(Transform parent, string name, Font font, string text)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var t = go.GetComponent<Text>();
            t.font = font;
            t.fontSize = 24;
            t.text = text;
            return t;
        }

        private static void SetField(object target, string name, object value)
        {
            if (target == null) throw new ArgumentNullException("target");
            var field = target.GetType().GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            if (field == null) throw new MissingFieldException(target.GetType().Name, name);
            field.SetValue(target, value);
        }

        private static void Invoke(object target, string name, params object[] args)
        {
            if (target == null) throw new ArgumentNullException("target");
            var method = target.GetType().GetMethod(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            if (method == null) throw new MissingMethodException(target.GetType().Name, name);
            method.Invoke(target, args);
        }

        private static void RunExpressionCases(Report report, string workDir)
        {
            // 在真实模型上验证剧情持续层不冲手动层、闪一下可取消、未知表情静默跳过。
            var package = ResolvePackage();
            var model3Path = Directory.GetFiles(package, "*.model3.json", SearchOption.AllDirectories).FirstOrDefault();
            if (string.IsNullOrEmpty(model3Path))
            {
                Check(report, "expr.modelFixture", false, "no model3 in " + package);
                return;
            }
            var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenScene("Assets/Scenes/PetPortrait.unity");
            var host = UnityEngine.Object.FindObjectOfType<ModelHost>();
            if (host == null || !host.LoadForTest(package, model3Path, "story-v2-expr", "StoryV2Expr"))
            {
                Check(report, "expr.modelFixture", false, "load failed");
                return;
            }
            var exp = host.GetComponent<PetExpressions>();
            if (exp == null) exp = host.GetComponentInChildren<PetExpressions>(true);
            if (exp == null || exp.Names == null || exp.Names.Count < 2)
            {
                Check(report, "expr.modelFixture", false, "expressions missing count=" + (exp != null && exp.Names != null ? exp.Names.Count : -1));
                return;
            }
            var manualName = exp.Names[0];
            var storyName = exp.Names[1];
            exp.SetManualExpressions(new[] { manualName }, false);
            var setStory = exp.SetStoryExpression(storyName);
            var setOk = setStory && exp.HasStoryExpression && exp.StoryExpressionName == storyName
                && exp.ManualNames.Count == 1 && exp.IsManualSelected(manualName)
                && exp.ActiveExpressionParameterIds.Count > 0;
            var clearOk = exp.SetStoryExpression(string.Empty) && !exp.HasStoryExpression
                && exp.ManualNames.Count == 1 && exp.IsManualSelected(manualName);
            var setAgain = exp.SetStoryExpression(storyName);
            var unknownOk = !exp.SetStoryExpression("不存在的剧情表情xyz")
                && !exp.HasStoryExpression && exp.ManualNames.Count == 1
                && exp.IsManualSelected(manualName);
            var flashUnknown = !exp.FlashStoryExpression("不存在的剧情表情xyz", 2.5f);
            var flashOk = exp.FlashStoryExpression(storyName, 2.5f) && exp.IsFlashing
                && exp.FlashName == storyName;
            exp.CancelFlash();
            var cancelOk = !exp.IsFlashing && exp.ManualNames.Count == 1 && exp.IsManualSelected(manualName);
            exp.SetStoryExpression(storyName);
            exp.ClearStoryExpression();
            var exitOk = !exp.HasStoryExpression && !exp.IsFlashing
                && exp.ManualNames.Count == 1 && exp.IsManualSelected(manualName);
            RunStoryPresetCases(report, host, exp, manualName, storyName);
            RunStoryFlashPresetCases(report, host, exp, manualName, storyName);
            exp.ClearManualExpressions();
            RunStoryFlashPresetTransitionCases(report, host, exp, storyName);
            RunStoryFlashReplacementCases(report, host, exp, storyName);
            RunStoryFlashPresetSharedParamCases(report, host, exp, storyName);
            RunStoryFlashPresetCancelHoldCases(report, host, exp);
            Check(report, "expr.storyLayerManualPreservedUnknownSafeFlashCancel",
                setOk && clearOk && setAgain && unknownOk && flashUnknown && flashOk && cancelOk && exitOk,
                "set=" + setOk + " clear=" + clearOk + " again=" + setAgain + " unknown=" + unknownOk
                + " flashUnknown=" + flashUnknown + " flash=" + flashOk + " cancel=" + cancelOk + " exit=" + exitOk);
        }

        private static string ResolveManualWatermarkPackage()
        {
            var env = Environment.GetEnvironmentVariable("DESKPET_WATERMARK_MODEL");
            if (!string.IsNullOrEmpty(env) && Directory.Exists(env)) return env;
            var miku = "D:/其他Live2D/miku/miku";
            if (Directory.Exists(miku)) return miku;
            return string.Empty;
        }

        private static string ResolveManualDafeiyuPackage()
        {
            var env = Environment.GetEnvironmentVariable("DESKPET_M5_DAFEIYU");
            if (!string.IsNullOrEmpty(env) && Directory.Exists(env)) return env;
            var root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            return Path.Combine(root, "Logs", "ci", "m5-model", "dafeiyu",
                "DeepSeek免费公皮", "DeepSeek");
        }

        private static float ReadManualParam(ModelHost host, string id)
        {
            var bridge = host != null ? host.GetComponent<ParamBridge>() : null;
            return bridge != null ? bridge.Get(id, float.NaN) : float.NaN;
        }

        private static bool NearManualValue(float actual, float expected)
        {
            return !float.IsNaN(actual) && !float.IsNaN(expected)
                && Mathf.Abs(actual - expected) < 0.02f;
        }

        private static float DefaultModelParam(ModelHost host, string id)
        {
            if (host == null || host.CurrentModel == null || host.CurrentModel.Parameters == null)
            {
                return float.NaN;
            }

            var parameters = host.CurrentModel.Parameters;
            for (var i = 0; i < parameters.Length; i++)
            {
                if (parameters[i] != null && parameters[i].Id == id)
                {
                    return parameters[i].DefaultValue;
                }
            }

            return float.NaN;
        }

        private static void CopyManualTestDir(string source, string target)
        {
            Directory.CreateDirectory(target);
            foreach (var file in Directory.GetFiles(source))
            {
                File.Copy(file, Path.Combine(target, Path.GetFileName(file)), true);
            }

            foreach (var dir in Directory.GetDirectories(source))
            {
                CopyManualTestDir(dir, Path.Combine(target, Path.GetFileName(dir)));
            }
        }

        private static void RunManualExpressionCases(Report report, string workDir)
        {
            var package = ResolveManualWatermarkPackage();
            var dafeiyu = ResolveManualDafeiyuPackage();
            var model3 = !string.IsNullOrEmpty(package)
                ? Directory.GetFiles(package, "*.model3.json", SearchOption.AllDirectories).FirstOrDefault()
                : null;
            var dafeiyuModel3 = Directory.Exists(dafeiyu)
                ? Directory.GetFiles(dafeiyu, "*.model3.json", SearchOption.AllDirectories).FirstOrDefault()
                : null;
            if (string.IsNullOrEmpty(model3) || string.IsNullOrEmpty(dafeiyuModel3))
            {
                Check(report, "manual.fixture", false, "miku=" + package + " dafeiyu=" + dafeiyu);
                return;
            }

            var settings = SettingsStore.Current;
            var oldManual = settings.manualExpressions != null
                ? new List<string>(settings.manualExpressions) : new List<string>();
            var labelPath = Path.Combine(workDir, "manual-ai-labels.json");
            AiLabelStore.SetFilePathForTest(labelPath);
            AiLabelStore.ResetTestHooks();
            try
            {
                EditorSceneManager.OpenScene("Assets/Scenes/PetPortrait.unity");
                var host = UnityEngine.Object.FindObjectOfType<ModelHost>();
                if (host == null)
                {
                    Check(report, "manual.fixture", false, "no ModelHost");
                    return;
                }

                settings.manualExpressions = new List<string>();
                if (!host.LoadForTest(package, model3, "mx-manual-base", "ManualBase"))
                {
                    Check(report, "manual.fixture", false, "load failed " + host.LastError);
                    return;
                }

                var base137 = ReadManualParam(host, "Param137");
                var base130 = ReadManualParam(host, "Param130");
                var base132 = ReadManualParam(host, "Param132");
                var baseDefaults = DefaultModelParam(host, "Param130");
                settings.manualExpressions = new List<string> { "水印", "脸红", "旧模型残留", "水印" };
                var rawBefore = string.Join("|", settings.manualExpressions);
                var loadedA = host.LoadForTest(package, model3, "mx-manual-a", "ManualA");
                var exp = host.GetComponent<PetExpressions>();
                var manualA = exp != null ? string.Join("+", exp.ManualNames) : "null";
                var restoreOk = loadedA && exp != null
                    && manualA == "水印+脸红"
                    && NearManualValue(ReadManualParam(host, "Param137"), base137 + 1f)
                    && NearManualValue(ReadManualParam(host, "Param130"), base130 + 1f)
                    && string.Join("|", settings.manualExpressions) == rawBefore;
                Check(report, "manual.bindRestoreFiltersAndNoWriteback", restoreOk,
                    "loaded=" + loadedA + " manual=" + manualA
                    + " p137=" + ReadManualParam(host, "Param137").ToString("F2")
                    + " p130=" + ReadManualParam(host, "Param130").ToString("F2")
                    + " raw=" + string.Join("|", settings.manualExpressions));

                // 旧模型名字过滤；切到当前模型重新评估；＞＜/脸红恢复，水印旧残留忽略
                settings.manualExpressions = new List<string> { "＞＜", "水印", "脸红" };
                var loadedDfy = host.LoadForTest(dafeiyu, dafeiyuModel3, "mx-manual-dfy", "ManualDfy");
                exp = host.GetComponent<PetExpressions>();
                var manualDfy = exp != null ? string.Join("+", exp.ManualNames) : "null";
                var key5Default = DefaultModelParam(host, "key5");
                var key7Default = DefaultModelParam(host, "key7");
                var dfyOk = loadedDfy && exp != null && manualDfy == "＞＜+脸红"
                    && NearManualValue(ReadManualParam(host, "key5"), key5Default + 1f)
                    && NearManualValue(ReadManualParam(host, "key7"), key7Default + 1f)
                    && string.Join("|", settings.manualExpressions) == "＞＜|水印|脸红";
                Check(report, "manual.switchModelFiltersOldAndRestoresCurrent", dfyOk,
                    "loaded=" + loadedDfy + " manual=" + manualDfy
                    + " key5=" + ReadManualParam(host, "key5").ToString("F2")
                    + " key7=" + ReadManualParam(host, "key7").ToString("F2"));

                // 清空手动 → 新场景/重绑为空
                settings.manualExpressions = new List<string>();
                var loadedClear = host.LoadForTest(package, model3, "mx-manual-clear", "ManualClear");
                exp = host.GetComponent<PetExpressions>();
                var bindBase130 = DefaultModelParam(host, "Param130");
                var bindBase137 = DefaultModelParam(host, "Param137");
                var clearOk = loadedClear && exp != null && exp.ManualNames.Count == 0
                    && NearManualValue(ReadManualParam(host, "Param130"), bindBase130)
                    && NearManualValue(ReadManualParam(host, "Param137"), bindBase137);
                Check(report, "manual.clearMeansEmptyOnNextBind", clearOk,
                    "manual=" + (exp != null ? string.Join("+", exp.ManualNames) : "null"));

                // 模拟剧情/多人 A 准备处补调用：模型已绑但运行时手动层被清后重新恢复
                settings.manualExpressions = new List<string> { "水印", "脸红" };
                loadedA = host.LoadForTest(package, model3, "mx-manual-story", "ManualStory");
                exp = host.GetComponent<PetExpressions>();
                exp.ClearManualExpressions();
                var clearedRuntime = exp.ManualNames.Count == 0;
                var restoredRuntime = exp.RestoreManualFromSettingsIfNeeded();
                var storyReadyOk = loadedA && clearedRuntime && restoredRuntime
                    && exp.ManualNames.Count == 2 && exp.IsManualSelected("水印")
                    && exp.IsManualSelected("脸红")
                    && NearManualValue(ReadManualParam(host, "Param137"), base137 + 1f)
                    && NearManualValue(ReadManualParam(host, "Param130"), base130 + 1f);
                Check(report, "manual.storyMultiReadyRestore", storyReadyOk,
                    "cleared=" + clearedRuntime + " restored=" + restoredRuntime
                    + " manual=" + string.Join("+", exp.ManualNames));

                // 同名去重：手动脸红 + 剧情 expr 脸红只应用一次，清剧情后手动仍在
                var readFace = string.Empty;
                exp.SetStoryExpression("脸红");
                var storySameName = exp.StoryExpressionName == "脸红"
                    && exp.CompositeAppliedNamesForTest == "脸红+水印"
                    && exp.IsManualSelected("脸红")
                    && NearManualValue(ReadManualParam(host, "Param130"), base130 + 1f);
                readFace = exp.CompositeAppliedNamesForTest;
                exp.ClearStoryExpression();
                var storySameAfterClear = exp.ManualNames.Count == 2
                    && exp.IsManualSelected("脸红") && exp.IsManualSelected("水印")
                    && exp.CompositeAppliedNamesForTest == "水印+脸红"
                    && NearManualValue(ReadManualParam(host, "Param130"), base130 + 1f);
                Check(report, "manual.sameNameStoryDedupAndManualStays",
                    storySameName && storySameAfterClear,
                    "applied=" + readFace + " p130=" + ReadManualParam(host, "Param130").ToString("F2"));

                // 手动水印 + 剧情/AI 同名水印：临时层忽略，不重复；水印偏好不变
                var beforeWater = ReadManualParam(host, "Param137");
                var waterStory = exp.SetStoryExpression("水印");
                var waterStoryName = exp.StoryExpressionName;
                var waterStoryFlash = exp.FlashStoryExpression("水印", 2.5f);
                exp.Flash("水印", 2.5f);
                var waterFlash = exp.IsFlashing;
                var waterPlay = exp.Play("水印");
                var waterTempOk = !waterStory && string.IsNullOrEmpty(waterStoryName)
                    && !waterStoryFlash && !waterFlash && !waterPlay
                    && exp.ManualNames.Count == 2 && exp.IsManualSelected("水印")
                    && NearManualValue(ReadManualParam(host, "Param137"), beforeWater)
                    && exp.CompositeAppliedNamesForTest == "水印+脸红";
                Check(report, "manual.watermarkTempIgnoredStaysManual", waterTempOk,
                    "story=" + waterStory + "/" + waterStoryName
                    + " flash=" + waterFlash + " play=" + waterPlay
                    + " water=" + ReadManualParam(host, "Param137").ToString("F2")
                    + " applied=" + exp.CompositeAppliedNamesForTest);

                // 不同表情层叠：手动脸红 + 剧情 前倾 / 临时 Flash 前倾，临时结束回手动
                var storyOther = exp.SetStoryExpression("前倾");
                var otherActive = exp.StoryExpressionName == "前倾"
                    && NearManualValue(ReadManualParam(host, "Param132"), base132 + 1f)
                    && NearManualValue(ReadManualParam(host, "Param130"), base130 + 1f);
                exp.ClearStoryExpression();
                var otherCleared = NearManualValue(ReadManualParam(host, "Param132"), base132)
                    && NearManualValue(ReadManualParam(host, "Param130"), base130 + 1f)
                    && exp.IsManualSelected("脸红") && exp.IsManualSelected("水印");
                var sameFlash = exp.FlashStoryExpression("脸红", 2.5f);
                var flashIgnoredSame = !sameFlash && !exp.IsFlashing
                    && exp.IsManualSelected("脸红");
                exp.Flash("前倾", 10f);
                var diffFlashActive = exp.IsFlashing;
                exp.ApplyExpressionFrame();
                var diffFlashValues = NearManualValue(ReadManualParam(host, "Param132"), base132 + 1f)
                    && NearManualValue(ReadManualParam(host, "Param130"), base130 + 1f);
                exp.CancelFlash();
                exp.ApplyExpressionFrame();
                var diffFlashCleared = NearManualValue(ReadManualParam(host, "Param132"), base132)
                    && NearManualValue(ReadManualParam(host, "Param130"), base130 + 1f)
                    && exp.ManualNames.Count == 2;
                Check(report, "manual.layerDifferentAndFlashReturnsManual",
                    storyOther && otherActive && otherCleared && flashIgnoredSame
                    && diffFlashActive && diffFlashValues && diffFlashCleared,
                    "story=" + storyOther + "/" + otherActive + "/" + otherCleared
                    + " sameFlash=" + flashIgnoredSame
                    + " diffFlash=" + diffFlashActive + "/" + diffFlashValues + "/" + diffFlashCleared
                    + " p132=" + ReadManualParam(host, "Param132").ToString("F2")
                    + " p130=" + ReadManualParam(host, "Param130").ToString("F2"));

                // 自定义标签「水印」：不规则名算水印类，不进剧情/AI 临时层；手动层仍可保留
                AiLabelStore.SetLabel("mx-manual-label", AiLabelKind.Expression, "前倾", "水印");
                settings.manualExpressions = new List<string> { "前倾", "脸红" };
                var loadedLabel = host.LoadForTest(package, model3, "mx-manual-label", "ManualLabel");
                exp = host.GetComponent<PetExpressions>();
                var labelManual = exp != null ? exp.IsManualSelected("前倾") && exp.IsManualSelected("脸红") : false;
                var labelDetected = exp != null && exp.IsWatermarkExpression("前倾")
                    && !exp.IsWatermarkExpression("脸红");
                var labelStory = exp.SetStoryExpression("前倾");
                var labelFlash = exp.FlashStoryExpression("前倾", 2f);
                exp.Flash("前倾", 2f);
                var labelTempIgnored = !labelStory && !labelFlash && !exp.IsFlashing
                    && exp.StoryExpressionName.Length == 0
                    && exp.IsManualSelected("前倾")
                    && NearManualValue(ReadManualParam(host, "Param132"), base132 + 1f);
                var labelVocab = AiLabelVocab.BuildVocab("mx-manual-label", exp.Names,
                    new List<string>());
                var labelOutOfVocab = !labelVocab.Any(e => e.Name == "前倾" || e.Label == "水印");
                Check(report, "manual.labelWatermarkRecognizedAndIgnoredAsTemp",
                    loadedLabel && labelManual && labelDetected && labelTempIgnored && labelOutOfVocab,
                    "loaded=" + loadedLabel + " manual=" + labelManual + " detected=" + labelDetected
                    + " temp=" + labelTempIgnored + " vocab=" + labelOutOfVocab);
            }
            finally
            {
                settings.manualExpressions = oldManual;
                SettingsStore.Save();
                AiLabelStore.ResetTestHooks();
                AiLabelStore.ClearFilePathForTest();
                PetModeGuard.Exit(PetModeGuardKind.Story);
                PetModeGuard.ResetRuntimeStateForTest();
                PetModeGuard.ClearPendingForTest();
            }
        }

        private static void RunWatermarkSyncCases(Report report, string workDir)
        {
            var package = ResolveManualWatermarkPackage();
            var model3 = !string.IsNullOrEmpty(package)
                ? Directory.GetFiles(package, "*.model3.json", SearchOption.AllDirectories).FirstOrDefault()
                : null;
            if (string.IsNullOrEmpty(model3))
            {
                Check(report, "bwater.fixture", false, "miku=" + package);
                return;
            }

            var settings = SettingsStore.Current;
            var oldManual = settings.manualExpressions != null
                ? new List<string>(settings.manualExpressions) : new List<string>();
            var modelsRoot = Path.Combine(workDir, "b-watermark-models");
            GameObject bGo = null;
            SecondModelHost bHost = null;
            AiLabelStore.SetFilePathForTest(Path.Combine(workDir, "sync-ai-labels.json"));
            AiLabelStore.ResetTestHooks();
            try
            {
                if (Directory.Exists(modelsRoot)) Directory.Delete(modelsRoot, true);
                var bWaterDir = Path.Combine(modelsRoot, "b-watermark");
                CopyManualTestDir(package, bWaterDir);
                File.WriteAllText(Path.Combine(bWaterDir, "meta.json"),
                    "{\"id\":\"b-watermark\",\"displayName\":\"BWater\",\"model3\":\"" + Path.GetFileName(model3) + "\"}");
                var bLabelDir = Path.Combine(modelsRoot, "b-label");
                CopyManualTestDir(package, bLabelDir);
                var watermarkFile = Path.Combine(bLabelDir, "水印.exp3.json");
                if (File.Exists(watermarkFile))
                {
                    File.Move(watermarkFile, Path.Combine(bLabelDir, "遮罩.exp3.json"));
                }

                File.WriteAllText(Path.Combine(bLabelDir, "meta.json"),
                    "{\"id\":\"b-label\",\"displayName\":\"BLabel\",\"model3\":\"" + Path.GetFileName(model3) + "\"}");
                SecondModelHost.SetModelsRootForTest(modelsRoot);

                EditorSceneManager.OpenScene("Assets/Scenes/PetPortrait.unity");
                var host = UnityEngine.Object.FindObjectOfType<ModelHost>();
                if (host == null)
                {
                    Check(report, "bwater.fixture", false, "no ModelHost");
                    return;
                }

                settings.manualExpressions = new List<string> { "水印", "脸红" };
                if (!host.LoadForTest(package, model3, "mx-sync-a", "SyncA"))
                {
                    Check(report, "bwater.fixture", false, "A load failed " + host.LastError);
                    return;
                }

                var aExp = host.GetComponent<PetExpressions>();
                bGo = new GameObject("ManualSyncBHost");
                bHost = bGo.AddComponent<SecondModelHost>();
                string error;
                var bLoaded = bHost.Load("b-watermark", out error);
                var bExp = bHost.Expressions;
                var synced = bHost.SyncWatermarkPreference(aExp, "mx-sync-a");
                var sameNameOk = bLoaded && bExp != null && synced
                    && bHost.SyncedWatermarkNameForTest == "水印"
                    && bExp.IsManualSelected("水印") && !bExp.IsManualSelected("脸红")
                    && bExp.CompositeAppliedNamesForTest == "水印";
                Check(report, "bwater.sameNameSyncWatermarkOnly", sameNameOk,
                    "loaded=" + bLoaded + "/" + error + " sync=" + synced
                    + " status=" + bHost.WatermarkStatusForTest
                    + " manual=" + (bExp != null ? string.Join("+", bExp.ManualNames) : "null"));

                // B 其它手动状态保留；A 无偏好只清 B 水印；B 水印不被 AI Flash 永久清掉
                bExp.AddManual("前倾");
                aExp.RemoveManual("水印");
                bHost.SyncWatermarkPreference(aExp, "mx-sync-a");
                var clearOnlyWater = bExp.IsManualSelected("前倾") && !bExp.IsManualSelected("水印")
                    && bHost.SyncedWatermarkNameForTest.Length == 0;
                aExp.AddManual("水印");
                bHost.SyncWatermarkPreference(aExp, "mx-sync-a");
                var flashWater = bHost.FlashExpression("水印", 2f);
                var flashOther = bHost.FlashExpression("前倾", 0.2f);
                var flashManual = bExp.IsManualSelected("水印") && bExp.IsManualSelected("前倾")
                    && bExp.CompositeAppliedNamesForTest == "水印+前倾";
                bHost.ExpireFlashForTest();
                var flashEndKeepsWater = bExp.IsManualSelected("水印") && !bExp.IsManualSelected("前倾")
                    && bHost.SyncedWatermarkNameForTest == "水印";
                var flashEndDetail = "water=" + bExp.IsManualSelected("水印")
                    + " qian=" + bExp.IsManualSelected("前倾")
                    + " synced=" + bHost.SyncedWatermarkNameForTest
                    + " manual=" + string.Join("+", bExp.ManualNames);
                Check(report, "bwater.aOffKeepsOtherAndFlashKeepsWatermark",
                    clearOnlyWater && !flashWater && flashOther && flashManual && flashEndKeepsWater,
                    "clearOnly=" + clearOnlyWater + " flashWater=" + flashWater
                    + " flashOther=" + flashOther + " during=" + flashManual
                    + " after=" + flashEndKeepsWater + " " + flashEndDetail);

                // B 无水印表情：能力限制日志/状态，不伪造；不规则名打标签「水印」后可同步
                string labelError;
                var switched = bHost.SwitchTo("b-label", out labelError);
                bExp = bHost.Expressions;
                var capabilitySync = bHost.SyncWatermarkPreference(aExp, "mx-sync-a");
                var capabilityOk = switched && !capabilitySync
                    && bHost.WatermarkStatusForTest == "capability:no-watermark-expression"
                    && bHost.SyncedWatermarkNameForTest.Length == 0
                    && bExp != null && !bExp.IsManualSelected("遮罩") && !bExp.IsManualSelected("水印");
                AiLabelStore.SetLabel("b-label", AiLabelKind.Expression, "遮罩", "水印");
                var labelSync = bHost.SyncWatermarkPreference(aExp, "mx-sync-a");
                var labelOk = labelSync && bHost.SyncedWatermarkNameForTest == "遮罩"
                    && bExp != null && bExp.IsManualSelected("遮罩")
                    && !bExp.IsManualSelected("脸红")
                    && AiLabelVocab.IsWatermark("b-label", AiLabelKind.Expression, "遮罩");
                var bVocab = AiLabelVocab.BuildVocab("b-label", bExp.Names, new List<string>());
                var labelVocabOk = !bVocab.Any(e => e.Name == "遮罩" || e.Label == "水印");
                aExp.RemoveManual("水印");
                bHost.SyncWatermarkPreference(aExp, "mx-sync-a");
                var labelCleared = bExp != null && !bExp.IsManualSelected("遮罩")
                    && bHost.SyncedWatermarkNameForTest.Length == 0;
                Check(report, "bwater.capabilityAndCustomLabelSync",
                    capabilityOk && labelOk && labelVocabOk && labelCleared,
                    "capability=" + capabilityOk + "/" + bHost.WatermarkStatusForTest
                    + " label=" + labelOk + "/" + labelSync + " vocab=" + labelVocabOk
                    + " cleared=" + labelCleared);
            }
            finally
            {
                if (bHost != null)
                {
                    try { bHost.Release("test"); } catch (Exception) { /* ignore cleanup */ }
                }

                if (bGo != null) UnityEngine.Object.DestroyImmediate(bGo);
                SecondModelHost.SetModelsRootForTest(string.Empty);
                settings.manualExpressions = oldManual;
                SettingsStore.Save();
                AiLabelStore.ResetTestHooks();
                AiLabelStore.ClearFilePathForTest();
            }
        }

        private static string ResolvePackage()
        {
            var env = Environment.GetEnvironmentVariable("DESKPET_M4_MODEL");
            if (!string.IsNullOrEmpty(env) && Directory.Exists(env)) return env;
            var weian = "D:/其他Live2D/薇薇安+(3)/薇薇安";
            if (Directory.Exists(weian)) return weian;
            var fixture = Path.GetFullPath(Path.Combine(Application.dataPath, "..",
                "Logs", "ci", "m4-model", "import-m4test"));
            if (Directory.Exists(fixture)) return fixture;
            return string.Empty;
        }

        private static List<StoryLogEntry> ToPlainLog(StoryRunner runner)
        {
            var list = new List<StoryLogEntry>();
            foreach (var item in runner.Log)
            {
                list.Add(new StoryLogEntry
                {
                    kind = item.kind, node = item.node, page = item.page, total = item.total,
                    text = item.text, ending = item.ending, title = item.title
                });
            }
            return list;
        }

        private static StoryRunner CopyRunner(StoryChapter chapter)
        {
            var runner = new StoryRunner();
            runner.Start(chapter);
            return runner;
        }

        private static void Advance(StoryRunner runner)
        {
            runner.Advance();
        }

        private static bool AdvanceToNode(StoryRunner runner, string nodeId)
        {
            for (var i = 0; i < 60 && !runner.IsFinished; i++)
            {
                if (runner.Node != null && runner.Node.Id == nodeId) return true;
                if (!runner.IsLastPage)
                {
                    if (!runner.Advance()) return false;
                    continue;
                }
                if (runner.Node != null && runner.Node.Choices.Count > 0) return false;
                if (!runner.Advance()) return false;
            }
            return runner.Node != null && runner.Node.Id == nodeId;
        }

        private static void AdvanceUntilEnding(StoryRunner runner)
        {
            for (var i = 0; i < 80 && !runner.IsFinished; i++)
            {
                if (!runner.IsLastPage)
                {
                    if (!runner.Advance()) return;
                    continue;
                }
                if (runner.Node != null && runner.Node.Choices.Count > 0) return;
                if (!runner.Advance()) return;
            }
        }

        private static StoryChapter MakeCustomChapter()
        {
            var chapter = new StoryChapter { Id = "custom", Title = "自定义", Start = "a", GoodAt = 3 };
            var a = new StoryNode { Id = "a", HasExpr = true, Expr = "脸红", HasBg = true, Bg = "雨夜", HasNext = true, Next = "c" };
            a.SetPages(new[] { "A" });
            var b = new StoryNode { Id = "b" };
            b.SetPages(new[] { "B" });
            var e = new StoryNode { Id = "e" };
            e.SetPages(new[] { "E" });
            e.Choices.Add(new StoryChoice { Label = "去C", Bond = -2, Next = "c" });
            var c = new StoryNode { Id = "c", HasExpr = true, Expr = "", HasBg = true, Bg = "", HasNext = true, Next = "end:good" };
            c.SetPages(new[] { "C" });
            var d = new StoryNode { Id = "d" };
            d.SetPages(new[] { "D" });
            chapter.Nodes["a"] = a; chapter.NodeOrder.Add("a");
            chapter.Nodes["b"] = b; chapter.NodeOrder.Add("b");
            chapter.Nodes["e"] = e; chapter.NodeOrder.Add("e");
            chapter.Nodes["c"] = c; chapter.NodeOrder.Add("c");
            chapter.Nodes["d"] = d; chapter.NodeOrder.Add("d");
            chapter.Endings["good"] = new StoryEnding { Id = "good", Title = "好", Text = "G" };
            chapter.Endings["normal"] = new StoryEnding { Id = "normal", Title = "普通", Text = "N" };
            return chapter;
        }

        private static StoryChapter MakeLongChapter(int nodes, int pages)
        {
            var chapter = new StoryChapter { Id = "long", Title = "长", GoodAt = 9 };
            for (var n = 0; n < nodes; n++)
            {
                var node = new StoryNode { Id = "n" + n };
                var list = new List<string>();
                for (var p = 0; p < pages; p++) list.Add("页" + n + "-" + p);
                node.SetPages(list);
                chapter.Nodes[node.Id] = node;
                chapter.NodeOrder.Add(node.Id);
            }
            chapter.Start = "n0";
            chapter.Endings["good"] = new StoryEnding { Id = "good", Title = "好", Text = "G" };
            chapter.Endings["normal"] = new StoryEnding { Id = "normal", Title = "普通", Text = "N" };
            return chapter;
        }

        private static bool ChapterEqual(StoryChapter left, StoryChapter right, out string diff)
        {
            diff = string.Empty;
            if (left == null || right == null) { if (left != right) diff = "null"; return left == right; }
            if (left.Title != right.Title) { diff = "title:" + left.Title + "/" + right.Title; return false; }
            if (left.Start != right.Start) { diff = "start"; return false; }
            if (left.GoodAt != right.GoodAt) { diff = "goodAt:" + left.GoodAt + "/" + right.GoodAt; return false; }
            if (!left.NodeOrder.SequenceEqual(right.NodeOrder)) { diff = "order"; return false; }
            foreach (var id in left.NodeOrder)
            {
                var a = left.GetNode(id);
                var b = right.GetNode(id);
                if (!a.GetPages().SequenceEqual(b.GetPages())) { diff = "pages:" + id; return false; }
                if (a.HasExpr != b.HasExpr || (a.HasExpr && a.Expr != b.Expr)) { diff = "expr:" + id; return false; }
                if (a.HasBg != b.HasBg || (a.HasBg && a.Bg != b.Bg)) { diff = "bg:" + id; return false; }
                if (a.HasNext != b.HasNext || (a.HasNext && a.Next != b.Next)) { diff = "next:" + id; return false; }
                if (a.Choices.Count != b.Choices.Count) { diff = "choicesCount:" + id; return false; }
                for (var i = 0; i < a.Choices.Count; i++)
                {
                    var x = a.Choices[i];
                    var y = b.Choices[i];
                    if (x.Label != y.Label || x.Bond != y.Bond || x.Expr != y.Expr
                        || x.Say != y.Say || x.Next != y.Next)
                    {
                        diff = "choice:" + id + "#" + i; return false;
                    }
                }
            }
            if (left.Endings.Count != right.Endings.Count) { diff = "endingsCount"; return false; }
            foreach (var pair in left.Endings)
            {
                StoryEnding b;
                if (!right.Endings.TryGetValue(pair.Key, out b))
                {
                    diff = "ending:" + pair.Key; return false;
                }
                var a = pair.Value;
                if (a.Title != b.Title || a.Text != b.Text || a.Expr != b.Expr || a.Say != b.Say)
                {
                    diff = "endingFields:" + pair.Key; return false;
                }
            }
            return true;
        }

        private static KeyValuePair<string, string> Pair(string key, string value)
        {
            return new KeyValuePair<string, string>(key, value);
        }

        private static void RunStoryTalkTimingCases(Report report)
        {
            var view = BuildUiView(out Text body, out Font font);
            GameObject mouthGo = null;
            var settings = SettingsStore.Current;
            var oldFixedOn = settings != null && settings.talkFixedOn;
            var oldFixedSec = settings != null ? settings.talkFixedSec : SpeechTiming.TalkFixedDefaultSec;
            var oldBond = settings != null ? settings.bondPts : 0;
            var oldBondSeen = settings != null ? settings.bondLevelSeen : 0;
            var oldReply = view.ReplySeconds;
            try
            {
                mouthGo = new GameObject("story-talk-mouth");
                var mouth = mouthGo.AddComponent<MouthSync>();
                mouth.Rate = 4.5f;
                SetField(view, "_mouth", mouth);
                if (settings == null)
                {
                    Check(report, "storyTalk.settings", false, "SettingsStore.Current is null");
                    return;
                }

                settings.talkFixedOn = true;
                settings.talkFixedSec = 1.5f;
                Invoke(view, "OnChoiceApplied", new StoryChoice { Say = "一二三四五六七八九十" }, 0);
                var choiceFixed15 = Mathf.Abs(mouth.LastSpokenSeconds - 1.5f) < 0.001f;

                settings.talkFixedSec = 3f;
                mouth.Stop();
                Invoke(view, "OnChoiceApplied", new StoryChoice { Say = "好" }, 0);
                var choiceFixed3 = Mathf.Abs(mouth.LastSpokenSeconds - 3f) < 0.001f;

                settings.talkFixedSec = 1f;
                mouth.Stop();
                Invoke(view, "OnChoiceApplied", new StoryChoice { Say = "一二三" }, 0);
                var choiceFixed1 = Mathf.Abs(mouth.LastSpokenSeconds - 1f) < 0.001f;

                settings.talkFixedSec = 0.1f;
                mouth.Stop();
                Invoke(view, "OnChoiceApplied", new StoryChoice { Say = "好" }, 0);
                var choiceClampLow = Mathf.Abs(mouth.LastSpokenSeconds - 0.5f) < 0.001f;
                settings.talkFixedSec = 9f;
                mouth.Stop();
                Invoke(view, "OnChoiceApplied", new StoryChoice { Say = "好" }, 0);
                var choiceClampHigh = Mathf.Abs(mouth.LastSpokenSeconds - 5f) < 0.001f;

                settings.talkFixedOn = false;
                mouth.Stop();
                Invoke(view, "OnChoiceApplied", new StoryChoice { Say = "一二三四五六七八九十" }, 0);
                var choiceOffExpected = SpeechTiming.SecondsForText("一二三四五六七八九十", 4.5f);
                var choiceOff = Mathf.Abs(mouth.LastSpokenSeconds - choiceOffExpected) < 0.001f;
                mouth.Rate = 2f;
                mouth.Stop();
                Invoke(view, "OnChoiceApplied", new StoryChoice { Say = "一二三四五六七八九十" }, 0);
                var choiceOffRate = Mathf.Abs(mouth.LastSpokenSeconds - 5f) < 0.001f;
                mouth.Rate = 4.5f;

                mouth.Stop();
                Invoke(view, "OnChoiceApplied", new StoryChoice { Say = "……！？，。" }, 0);
                var choicePunctSilent = Mathf.Abs(mouth.LastSpokenSeconds) < 0.001f && !mouth.IsTalking;

                mouth.Stop();
                Invoke(view, "OnChoiceApplied", new StoryChoice { Say = string.Empty }, 0);
                var choiceEmptySilent = Mathf.Abs(mouth.LastSpokenSeconds) < 0.001f && !mouth.IsTalking;

                settings.talkFixedOn = true;
                settings.talkFixedSec = 3f;
                view.ReplySeconds = 0.4f;
                mouth.Stop();
                Invoke(view, "OnChoiceApplied", new StoryChoice { Say = "一二三四五六七八九十" }, 0);
                var choiceOverride = Mathf.Abs(mouth.LastSpokenSeconds - 0.4f) < 0.001f;
                view.ReplySeconds = -1f;

                settings.talkFixedSec = 1.5f;
                mouth.Rate = 4.5f;
                var nodeFixed = mouth.SpeakStory("旁白。\n「一二三」");
                var endingFixed = mouth.SpeakStory("「一二三四五六七八九十」");
                var narrationFixed = mouth.SpeakStory("只有旁白。");
                var silentFixed = mouth.SpeakStory("「……」");
                var fixedNodeOk = Mathf.Abs(nodeFixed - 1.5f) < 0.001f;
                var fixedEndingOk = Mathf.Abs(endingFixed - 1.5f) < 0.001f;
                var silentOk = Mathf.Abs(narrationFixed) < 0.001f && Mathf.Abs(silentFixed) < 0.001f;

                settings.talkFixedOn = false;
                var nodeOff = mouth.SpeakStory("旁白。\n「一二三」");
                var endingOff = mouth.SpeakStory("「一二三四五六七八九十」");
                var offNodeExpected = SpeechTiming.SecondsForText("一二三", 4.5f);
                var offEndingExpected = SpeechTiming.SecondsForText("一二三四五六七八九十", 4.5f);
                var storyOffOk = Mathf.Abs(nodeOff - offNodeExpected) < 0.001f
                    && Mathf.Abs(endingOff - offEndingExpected) < 0.001f;

                settings.talkFixedOn = true;
                settings.talkFixedSec = 3f;
                mouth.Rate = 4.5f;
                var rateKept = Mathf.Abs(mouth.Rate - 4.5f) < 0.001f;
                Check(report, "storyTalk.fixedTiming",
                    choiceFixed15 && choiceFixed3 && choiceFixed1 && choiceClampLow && choiceClampHigh
                    && choiceOff && choiceOffRate && choicePunctSilent && choiceEmptySilent
                    && choiceOverride && fixedNodeOk && fixedEndingOk && silentOk && storyOffOk && rateKept,
                    "choice=" + choiceFixed15 + "/" + choiceFixed3 + "/" + choiceFixed1
                    + " clamp=" + choiceClampLow + "/" + choiceClampHigh
                    + " off=" + choiceOff + "/" + choiceOffRate
                    + " silent=" + choicePunctSilent + "/" + choiceEmptySilent
                    + " override=" + choiceOverride
                    + " node=" + fixedNodeOk + "/" + nodeFixed.ToString("F2")
                    + " ending=" + fixedEndingOk + "/" + endingFixed.ToString("F2")
                    + " narration=" + silentOk + " off=" + storyOffOk
                    + " rate=" + mouth.Rate.ToString("F2"));
            }
            finally
            {
                if (settings != null)
                {
                    settings.talkFixedOn = oldFixedOn;
                    settings.talkFixedSec = oldFixedSec;
                    settings.bondPts = oldBond;
                    settings.bondLevelSeen = oldBondSeen;
                }
                if (view != null)
                {
                    view.ReplySeconds = oldReply;
                    if (view.gameObject != null) UnityEngine.Object.DestroyImmediate(view.gameObject);
                }
                if (body != null) UnityEngine.Object.DestroyImmediate(body.transform.root.gameObject);
                if (mouthGo != null) UnityEngine.Object.DestroyImmediate(mouthGo);
            }
        }

        private static void RunGazeSuppressionCases(Report report)
        {
            var package = ResolvePackage();
            var model3Path = !string.IsNullOrEmpty(package)
                ? Directory.GetFiles(package, "*.model3.json", SearchOption.AllDirectories).FirstOrDefault()
                : null;
            if (string.IsNullOrEmpty(model3Path))
            {
                Check(report, "gaze.storyFixture", false, "no package=" + package);
                return;
            }

            var settings = SettingsStore.Current;
            var oldGain = settings.gazeGain;
            var oldHead = settings.headGain;
            var oldWanderAmp = settings.wanderAmp;
            var oldWanderDelay = settings.wanderDelay;
            GameObject viewGo = null;
            GameObject theaterGo = null;
            PetGaze gaze = null;
            try
            {
                EditorSceneManager.OpenScene("Assets/Scenes/PetPortrait.unity");
                MultiTheaterSession.Leave();
                var host = UnityEngine.Object.FindObjectOfType<ModelHost>();
                if (host == null || !host.LoadForTest(package, model3Path, "story-gaze-a", "StoryGazeA"))
                {
                    Check(report, "gaze.storyFixture", false, "host/model load failed");
                    return;
                }

                gaze = host.GetComponent<PetGaze>();
                if (gaze == null) gaze = host.gameObject.AddComponent<PetGaze>();
                if (gaze.BoundModel == null) gaze.BindModel(host.CurrentModel);
                settings.gazeGain = 0.47f;
                settings.headGain = 1.25f;
                settings.wanderAmp = 0.5f;
                settings.wanderDelay = 1000;
                SettingsStore.Save();
                var savedGain = settings.gazeGain;
                var savedHead = settings.headGain;
                viewGo = new GameObject("StoryGazeSuppressView");
                var view = viewGo.AddComponent<StoryView>();
                SetField(view, "_modelHost", host);
                SetField(view, "_camera", Camera.main);
                Invoke(view, "Awake");
                var enteredOk = !view.IsTheaterMode && gaze.UserTrackingSuppressed
                    && view.IsStoryGazeSuppressedForTest && view.StoryGazeForTest == gaze;
                Check(report, "gaze.storyEnterSuppressesUserTracking", enteredOk,
                    "gaze=" + gaze.UserTrackingSuppressed + " flag=" + view.IsStoryGazeSuppressedForTest);

                // 模拟触摸/鼠标(测试按下)/待机漫游：抑制有效值保持 0/front
                gaze.ResetTrackingForTest();
                gaze.TestPress(new Vector2(Screen.width * 0.85f, Screen.height * 0.25f));
                gaze.StepForTest(0.5f, 1000f);
                var touchZero = gaze.CurrentGaze.sqrMagnitude < 0.000001f
                    && gaze.HeadFollowForTest.sqrMagnitude < 0.000001f;
                gaze.TestRelease();
                gaze.SetGazeForTest(new Vector2(0.8f, 0.3f));
                for (var i = 0; i < 180; i++)
                {
                    gaze.StepForTest(1f / 60f, 1001f + i / 60f);
                }

                var decayed = gaze.CurrentGaze.sqrMagnitude < 0.0001f
                    && gaze.HeadFollowForTest.sqrMagnitude < 0.0001f;
                gaze.SetGazeForTest(Vector2.zero);
                for (var i = 0; i < 60; i++)
                {
                    gaze.StepForTest(1f / 60f, 2000f + i / 60f);
                }

                var wanderZero = gaze.CurrentGaze.sqrMagnitude < 0.000001f
                    && gaze.HeadFollowForTest.sqrMagnitude < 0.000001f;
                Check(report, "gaze.storyInputMouseWanderSuppressed",
                    touchZero && decayed && wanderZero,
                    "touch=" + touchZero + " decay=" + decayed + " wander=" + wanderZero);

                // 既有脚本视线不受抑制影响；清脚本后恢复 0
                gaze.SetScriptedGaze(new Vector2(0.65f, 0f), true);
                for (var i = 0; i < 120; i++) gaze.StepForTest(1f / 60f, 3000f + i / 60f);
                var scriptedOk = gaze.ScriptedGazeActive && gaze.CurrentGaze.x > 0.6f
                    && gaze.HeadFollowForTest.x > 0.6f;
                gaze.ClearScriptedGaze();
                for (var i = 0; i < 180; i++) gaze.StepForTest(1f / 60f, 4000f + i / 60f);
                var scriptedThenSuppressed = gaze.CurrentGaze.sqrMagnitude < 0.0001f
                    && gaze.HeadFollowForTest.sqrMagnitude < 0.0001f;
                var valuesUnchanged = settings.gazeGain == savedGain
                    && settings.headGain == savedHead
                    && Mathf.Abs(settings.gazeGain - 0.47f) < 0.001f
                    && Mathf.Abs(settings.headGain - 1.25f) < 0.001f;
                Check(report, "gaze.storyScriptedKeptAndSlidersUnchanged",
                    scriptedOk && scriptedThenSuppressed && valuesUnchanged
                    && gaze.UserTrackingSuppressed,
                    "scripted=" + scriptedOk + " thenSuppressed=" + scriptedThenSuppressed
                    + " values=" + valuesUnchanged + " suppressed=" + gaze.UserTrackingSuppressed);

                // 剧情内模型切换/重绑后仍抑制；PetGaze 组件重建后重新取得并抑制
                var rebuilt = gaze;
                UnityEngine.Object.DestroyImmediate(gaze);
                rebuilt = host.gameObject.AddComponent<PetGaze>();
                if (rebuilt.BoundModel == null) rebuilt.BindModel(host.CurrentModel);
                Invoke(view, "EnsureSingleStoryGazeSuppressed");
                var rebuiltOk = rebuilt.UserTrackingSuppressed
                    && view.StoryGazeForTest == rebuilt && view.IsStoryGazeSuppressedForTest;
                var reloadedOk = host.LoadForTest(package, model3Path, "story-gaze-b", "StoryGazeB");
                Invoke(view, "EnsureSingleStoryGazeSuppressed");
                var afterModelChange = reloadedOk && rebuilt.UserTrackingSuppressed
                    && view.StoryGazeForTest == rebuilt;
                Check(report, "gaze.storyRebindAndPetGazeRebuildResuppress",
                    rebuiltOk && afterModelChange,
                    "rebuilt=" + rebuiltOk + " model=" + afterModelChange
                    + " suppressed=" + rebuilt.UserTrackingSuppressed);
                gaze = rebuilt;

                // 销毁单人剧情 → 恢复 false；多剧场模式 StoryView 不覆盖开关
                // 编辑器编辑态 DestroyImmediate 不触发 OnDestroy，按仓库既有测试方式显式调用。
                Invoke(view, "OnDestroy");
                var released = !gaze.UserTrackingSuppressed;
                UnityEngine.Object.DestroyImmediate(viewGo);
                viewGo = null;
                theaterGo = new GameObject("StoryGazeTheaterView");
                var theaterView = theaterGo.AddComponent<StoryView>();
                SetField(theaterView, "_theaterMode", true);
                SetField(theaterView, "_modelHost", host);
                SetField(theaterView, "_camera", Camera.main);
                Invoke(theaterView, "Awake");
                var theaterUntouched = !theaterView.IsStoryGazeSuppressedForTest
                    && !gaze.UserTrackingSuppressed;
                Invoke(theaterView, "OnDestroy");
                var theaterStillUntouched = !gaze.UserTrackingSuppressed;
                UnityEngine.Object.DestroyImmediate(theaterGo);
                theaterGo = null;
                Check(report, "gaze.storyExitRestoresAndTheaterUntouched",
                    released && theaterUntouched && theaterStillUntouched && !gaze.UserTrackingSuppressed,
                    "released=" + released + " theaterUntouched=" + theaterUntouched
                    + " afterTheater=" + theaterStillUntouched
                    + " suppressed=" + gaze.UserTrackingSuppressed);
                var storySrc = File.ReadAllText(Path.Combine(Application.dataPath, "Scripts", "Story",
                    "StoryView.cs"));
                Check(report, "gaze.storyExitSourceWiring",
                    storySrc.Contains("private void OnDestroy()")
                    && storySrc.Contains("ReleaseSingleStoryGazeSuppression();")
                    && storySrc.Contains("private void OnDisable()")
                    && storySrc.Contains("_storyGazeLeaving = true;")
                    && storySrc.Contains("EnsureSingleStoryGazeSuppressed();")
                    && storySrc.Contains("if (_theaterMode || _storyGazeLeaving) return;")
                    && !storySrc.Contains("_theaterMode = false"),
                    "sourceExitWiring");
            }
            finally
            {
                if (viewGo != null) UnityEngine.Object.DestroyImmediate(viewGo);
                if (theaterGo != null) UnityEngine.Object.DestroyImmediate(theaterGo);
                settings.gazeGain = oldGain;
                settings.headGain = oldHead;
                settings.wanderAmp = oldWanderAmp;
                settings.wanderDelay = oldWanderDelay;
                SettingsStore.Save();
                PetModeGuard.Exit(PetModeGuardKind.Story);
                PetModeGuard.ResetRuntimeStateForTest();
                PetModeGuard.ClearPendingForTest();
            }
        }

        private static void Check(Report report, string name, bool ok, string detail)
        {
            report.cases.Add(new CaseResult { name = name, pass = ok, detail = detail });
            Debug.Log("CI_STORY_V2_CASE " + name + " ok=" + ok + " " + detail);
        }
    }
}
