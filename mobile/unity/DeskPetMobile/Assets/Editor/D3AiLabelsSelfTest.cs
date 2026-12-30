using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using DeskPet;
using DeskPet.Import;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace DeskPet.EditorTools
{
    /// <summary>
    /// D-3 AI 表情/动作标签自检：存储/清洗/按模型隔离/原子写/备份恢复/
    /// 词表/解析/重复/水印/预设 token/设置面板标签输入与返回键层级。
    /// </summary>
    public static class D3AiLabelsSelfTest
    {
        private const string PortraitScene = "Assets/Scenes/PetPortrait.unity";

        [Serializable]
        private sealed class CaseResult
        {
            public string name;
            public string expected;
            public string actual;
            public bool pass;
        }

        [Serializable]
        private sealed class TestReport
        {
            public string startedAt;
            public string finishedAt;
            public string workDir;
            public int total;
            public int passed;
            public int failed;
            public List<CaseResult> cases = new List<CaseResult>();
        }

        private static readonly TestReport Report = new TestReport();

        public static void Run()
        {
            var outDir = Path.Combine(Application.dataPath, "..", "Logs", "ci");
            Directory.CreateDirectory(outDir);
            var workDir = Path.Combine(outDir, "d3-ai-label-tests");
            if (Directory.Exists(workDir)) Directory.Delete(workDir, true);
            Directory.CreateDirectory(workDir);
            Report.startedAt = DateTime.UtcNow.ToString("o");
            Report.workDir = workDir;
            Report.cases.Clear();

            try
            {
                RunPureCases(Report, workDir);
                RunUiCases(Report, workDir);
            }
            catch (Exception e)
            {
                AddCase(Report, "exception", "no exception",
                    e.GetType().Name + ": " + e.Message + "\n" + e.StackTrace, false);
                Debug.LogException(e);
            }
            finally
            {
                AiLabelStore.ResetTestHooks();
                AiLabelStore.ClearFilePathForTest();
                SettingsStore.ResetTestHooks();
                SettingsStore.ClearFilePathForTest();
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }

            Report.finishedAt = DateTime.UtcNow.ToString("o");
            Report.total = Report.cases.Count;
            Report.passed = 0;
            Report.failed = 0;
            foreach (var item in Report.cases)
            {
                if (item.pass) Report.passed++;
                else Report.failed++;
            }

            var jsonPath = Path.Combine(outDir, "d3-ai-labels-selftest.json");
            File.WriteAllText(jsonPath, JsonUtility.ToJson(Report, true), new UTF8Encoding(false));
            Debug.Log("CI_D3_RESULT ok=" + (Report.failed == 0)
                + " total=" + Report.total
                + " passed=" + Report.passed
                + " failed=" + Report.failed
                + " json=" + jsonPath);
            if (Report.failed > 0)
            {
                foreach (var item in Report.cases)
                {
                    if (item.pass) continue;
                    Debug.LogError("CI_D3_FAIL " + item.name
                        + " expected=" + item.expected + " actual=" + item.actual);
                }

                if (Application.isBatchMode) EditorApplication.Exit(2);
                return;
            }

            if (Application.isBatchMode) EditorApplication.Exit(0);
        }

        // ------------------------------------------------------------------ 纯逻辑

        private static void RunPureCases(TestReport report, string workDir)
        {
            SanitizeCases(report);
            StoreCases(report, workDir);
            AtomicCase(report, workDir);
            VocabCases(report, workDir);
            ParserCases(report, workDir);
        }

        private static void SanitizeCases(TestReport report)
        {
            Check(report, "sanitize.null", "", AiLabelStore.SanitizeLabel(null));
            Check(report, "sanitize.trim", "开心", AiLabelStore.SanitizeLabel("  开心  "));
            Check(report, "sanitize.illegal", "开心笑",
                AiLabelStore.SanitizeLabel(" 开\t心〔笑〕:：\n "));
            Check(report, "sanitize.max24", 24,
                AiLabelStore.SanitizeLabel(new string('好', 30)).Length);
            Check(report, "sanitize.empty", "", AiLabelStore.SanitizeLabel("〔〕:： \n"));
            var emoji = AiLabelStore.SanitizeLabel(string.Concat(Enumerable.Repeat("😀", 25)));
            Check(report, "sanitize.surrogateNotSplit", true,
                emoji.Length == AiLabelStore.SanitizeLabel(string.Concat(Enumerable.Repeat("😀", 24))).Length
                && !char.IsHighSurrogate(emoji[emoji.Length - 1]));
        }

        private static void StoreCases(TestReport report, string workDir)
        {
            var path = Path.Combine(workDir, "store", "ai-labels.json");
            DeleteTree(Path.GetDirectoryName(path));
            AiLabelStore.SetFilePathForTest(path);
            AiLabelStore.ResetTestHooks();

            Check(report, "store.empty.get", "", AiLabelStore.GetLabel("m1", AiLabelKind.Expression, "脸红"));
            AiLabelStore.SetLabel("m1", AiLabelKind.Expression, "脸红", "害羞");
            AiLabelStore.SetLabel("m1", AiLabelKind.Action, "挥手", "拜拜");
            AiLabelStore.SetLabel("m2", AiLabelKind.Expression, "脸红", "脸红2");

            Check(report, "store.expr.get", "害羞", AiLabelStore.GetLabel("m1", AiLabelKind.Expression, "脸红"));
            Check(report, "store.action.get", "拜拜", AiLabelStore.GetLabel("m1", AiLabelKind.Action, "挥手"));
            Check(report, "store.isolation.m2", "脸红2",
                AiLabelStore.GetLabel("m2", AiLabelKind.Expression, "脸红"));
            Check(report, "store.isolation.other", "",
                AiLabelStore.GetLabel("m1", AiLabelKind.Expression, "不存在"));
            Check(report, "store.fileExists", true, File.Exists(path));
            Check(report, "store.noTmp", false, File.Exists(path + ".tmp"));
            var json = File.Exists(path) ? File.ReadAllText(path) : string.Empty;
            Check(report, "store.jsonShape", true,
                json.Contains("\"models\"") && json.Contains("\"modelId\"")
                && json.Contains("\"expressions\"") && json.Contains("\"actions\"")
                && json.Contains("\"name\": \"脸红\"") && json.Contains("\"label\": \"害羞\""));

            AiLabelStore.SetLabel("m1", AiLabelKind.Expression, "脸红", "  〔害羞〕 : ");
            Check(report, "store.sanitizeOnWrite", "害羞",
                AiLabelStore.GetLabel("m1", AiLabelKind.Expression, "脸红"));
            AiLabelStore.SetLabel("m1", AiLabelKind.Expression, "脸红", "   ");
            Check(report, "store.clearLabel", "",
                AiLabelStore.GetLabel("m1", AiLabelKind.Expression, "脸红"));

            // 重新读盘保持
            AiLabelStore.Reload();
            Check(report, "store.reload.persist", "拜拜",
                AiLabelStore.GetLabel("m1", AiLabelKind.Action, "挥手"));
            Check(report, "store.reload.m2", "脸红2",
                AiLabelStore.GetLabel("m2", AiLabelKind.Expression, "脸红"));

            // 宽容读：旧文件/缺字段/空标签/超长/非法字符
            var tolerant = Path.Combine(workDir, "store", "tolerant.json");
            File.WriteAllText(tolerant,
                "{\"models\":[{\"modelId\":\"m3\",\"expressions\":["
                + "{\"name\":\"脸红\",\"label\":\" 开心〔笑〕 \"},"
                + "{\"name\":\"bad\\nname\",\"label\":\"x\"},"
                + "{\"name\":\"空\",\"label\":\"   \"},"
                + "{\"name\":\"长\",\"label\":\"" + new string('好', 30) + "\"}"
                + "],\"actions\":null}]}",
                new UTF8Encoding(false));
            AiLabelStore.SetFilePathForTest(tolerant);
            Check(report, "store.tolerant.label", "开心笑",
                AiLabelStore.GetLabel("m3", AiLabelKind.Expression, "脸红"));
            Check(report, "store.tolerant.badName", "",
                AiLabelStore.GetLabel("m3", AiLabelKind.Expression, "bad\nname"));
            Check(report, "store.tolerant.emptyLabel", "",
                AiLabelStore.GetLabel("m3", AiLabelKind.Expression, "空"));
            Check(report, "store.tolerant.clamp", 24,
                AiLabelStore.GetLabel("m3", AiLabelKind.Expression, "长").Length);
            Check(report, "store.tolerant.nullActions", "",
                AiLabelStore.GetLabel("m3", AiLabelKind.Action, "挥手"));

            var missingFields = Path.Combine(workDir, "store", "missing-fields.json");
            File.WriteAllText(missingFields, "{\"models\":[{\"modelId\":\"m4\"}]}", new UTF8Encoding(false));
            AiLabelStore.SetFilePathForTest(missingFields);
            Check(report, "store.missingFields.noThrow", "",
                AiLabelStore.GetLabel("m4", AiLabelKind.Action, "x"));

            var garbage = Path.Combine(workDir, "store", "garbage.json");
            File.WriteAllText(garbage, "{ not json", new UTF8Encoding(false));
            AiLabelStore.SetFilePathForTest(garbage);
            Check(report, "store.corrupt.noThrow", "",
                AiLabelStore.GetLabel("m5", AiLabelKind.Expression, "脸红"));

            // 损坏主文件从 .bak 恢复
            var backupPath = Path.Combine(workDir, "store", "backup.json");
            DeleteTree(Path.GetDirectoryName(backupPath));
            AiLabelStore.SetFilePathForTest(backupPath);
            AiLabelStore.SetLabel("mb", AiLabelKind.Expression, "脸红", "第一");
            AiLabelStore.SetLabel("mb", AiLabelKind.Expression, "脸红", "第二");
            Check(report, "store.backup.created", true, File.Exists(backupPath + ".bak"));
            File.WriteAllText(backupPath, "corrupt", new UTF8Encoding(false));
            AiLabelStore.SetFilePathForTest(backupPath);
            Check(report, "store.backup.recoveredMain", "第一",
                AiLabelStore.GetLabel("mb", AiLabelKind.Expression, "脸红"));
            Check(report, "store.backup.repaired", true,
                File.Exists(backupPath) && !File.ReadAllText(backupPath).StartsWith("corrupt",
                    StringComparison.Ordinal));

            // 损坏主文件 + 损坏备份：空表不抛
            var bothBad = Path.Combine(workDir, "store", "bothbad.json");
            File.WriteAllText(bothBad, "bad", new UTF8Encoding(false));
            File.WriteAllText(bothBad + ".bak", "bad", new UTF8Encoding(false));
            AiLabelStore.SetFilePathForTest(bothBad);
            Check(report, "store.bothCorrupt.empty", "",
                AiLabelStore.GetLabel("mx", AiLabelKind.Expression, "脸红"));

            // 不写 settings.json / 不改选择状态
            var settingsPath = Path.Combine(workDir, "store", "settings.json");
            SettingsStore.SetFilePathForTest(settingsPath);
            SettingsStore.ResetToDefaults();
            SettingsStore.Save();
            AiLabelStore.SetFilePathForTest(Path.Combine(workDir, "store", "isolated-labels.json"));
            var before = File.ReadAllText(settingsPath);
            var settings = SettingsStore.Current;
            settings.manualExpressions = new List<string> { "脸红" };
            settings.manualMotion = "挥手";
            AiLabelStore.SetLabel("m6", AiLabelKind.Expression, "脸红", "开心");
            Check(report, "store.notTouchSettings", before, File.ReadAllText(settingsPath));
            Check(report, "store.notTouchManual",
                "脸红|挥手", string.Join("|", SettingsStore.Current.manualExpressions)
                    + "|" + SettingsStore.Current.manualMotion);
            SettingsStore.ClearFilePathForTest();
        }

        private static void AtomicCase(TestReport report, string workDir)
        {
            var path = Path.Combine(workDir, "atomic", "ai-labels.json");
            DeleteTree(Path.GetDirectoryName(path));
            var first = new AiLabelsFile();
            first.models.Add(new AiLabelModelData
            {
                modelId = "m",
                expressions = new List<AiLabelEntry> { new AiLabelEntry { name = "脸红", label = "旧" } }
            });
            AiLabelStore.SaveTo(first, path);
            Check(report, "atomic.firstSave", "旧",
                ReadLabel(path, "m", AiLabelKind.Expression, "脸红"));

            var second = new AiLabelsFile();
            second.models.Add(new AiLabelModelData
            {
                modelId = "m",
                expressions = new List<AiLabelEntry> { new AiLabelEntry { name = "脸红", label = "新" } }
            });
            AiLabelStore.TestFailStep = step => step == "replace" || step == "moveMain";
            AiLabelStore.SaveTo(second, path);
            AiLabelStore.TestFailStep = null;
            Check(report, "atomic.failKeepsOld", "旧",
                ReadLabel(path, "m", AiLabelKind.Expression, "脸红"));
            Check(report, "atomic.failNoTmp", false, File.Exists(path + ".tmp"));

            AiLabelStore.TestFailStep = step => step == "writeTmp";
            AiLabelStore.SaveTo(second, path);
            AiLabelStore.TestFailStep = null;
            Check(report, "atomic.writeTmpKeepsOld", "旧",
                ReadLabel(path, "m", AiLabelKind.Expression, "脸红"));
            Check(report, "atomic.writeTmpNoTmp", false, File.Exists(path + ".tmp"));

            AiLabelStore.SaveTo(second, path);
            Check(report, "atomic.successNew", "新",
                ReadLabel(path, "m", AiLabelKind.Expression, "脸红"));
            Check(report, "atomic.successNoTmp", false, File.Exists(path + ".tmp"));
        }

        private static void VocabCases(TestReport report, string workDir)
        {
            var path = Path.Combine(workDir, "vocab", "ai-labels.json");
            DeleteTree(Path.GetDirectoryName(path));
            AiLabelStore.SetFilePathForTest(path);
            AiLabelStore.SetLabel("v1", AiLabelKind.Expression, "smile01", "微笑");
            AiLabelStore.SetLabel("v1", AiLabelKind.Expression, "水印", "秘密");
            AiLabelStore.SetLabel("v1", AiLabelKind.Expression, "watermark", "水印标签");
            AiLabelStore.SetLabel("v1", AiLabelKind.Action, "挥手", "拜拜");
            AiLabelStore.SetLabel("v1", AiLabelKind.Action, "别名冲突", "微笑");
            AiLabelStore.SetLabel("v1", AiLabelKind.Expression, "不规则名A", "水印");
            AiLabelStore.SetLabel("v1", AiLabelKind.Expression, "不规则名B", "watermark");
            AiLabelStore.SetLabel("v1", AiLabelKind.Expression, "不规则名C", "shuiyin");
            AiLabelStore.SetLabel("v1", AiLabelKind.Expression, "shuiying表情", "");
            AiLabelStore.SetLabel("v1", AiLabelKind.Action, "不规则动作", "水印");

            var exprs = new List<string> { "smile01", "脸红", "watermark", "水印", "idle01", "01", "exp03", "水印X",
                "不规则名A", "不规则名B", "不规则名C", "shuiying表情" };
            var actions = new List<string> { "挥手", "点头", "IDLE", "别名冲突", "", "不规则动作" };
            List<string> skipped;
            var vocab = AiLabelVocab.BuildVocab("v1", exprs, actions, out skipped);

            Check(report, "vocab.custom", "微笑|smile01|Expression", DescribeVocab(vocab, "微笑"));
            Check(report, "vocab.chineseFallback", "脸红|脸红|Expression", DescribeVocab(vocab, "脸红"));
            Check(report, "vocab.actionChineseFallback", "点头|点头|Action", DescribeVocab(vocab, "点头"));
            Check(report, "vocab.customOverrideChinese", "拜拜|挥手|Action", DescribeVocab(vocab, "拜拜"));
            Check(report, "vocab.englishNoLabelFiltered", false, ContainsName(vocab, "idle01"));
            Check(report, "vocab.numberNoLabelFiltered", false,
                ContainsName(vocab, "01") && ContainsName(vocab, "exp03"));
            Check(report, "vocab.watermarkFiltered", false,
                ContainsName(vocab, "水印") || ContainsName(vocab, "watermark") || ContainsName(vocab, "水印X"));
            Check(report, "vocab.watermarkLabelNotInVocab", false,
                vocab.Any(e => e.Label == "秘密" || e.Label == "水印标签"));
            Check(report, "vocab.duplicateCrossKindFiltered", 1,
                vocab.Count(e => e.Label == "微笑"));
            Check(report, "vocab.skippedReasons", true,
                skipped.Any(s => s.StartsWith("watermark:", StringComparison.Ordinal))
                && skipped.Any(s => s.StartsWith("no-label:", StringComparison.Ordinal))
                && skipped.Any(s => s.StartsWith("duplicate-label:", StringComparison.Ordinal))
                && skipped.Any(s => s == "empty-name"));

            // 空/缺项/无模型：不抛
            Check(report, "vocab.empty", 0, AiLabelVocab.BuildVocab("none", null, null).Count);
            Check(report, "vocab.noChineseEnglishDefault", false,
                AiLabelVocab.ContainsChinese("IDLE"));
            Check(report, "vocab.chineseDetect", true,
                AiLabelVocab.ContainsChinese("开心") && !AiLabelVocab.ContainsChinese("＞＜"));
            Check(report, "vocab.watermarkDetect", true,
                AiLabelVocab.IsWatermarkName("WaterMark") && AiLabelVocab.IsWatermarkName("水印2")
                && AiLabelVocab.IsWatermarkName("Water")
                && AiLabelVocab.IsWatermarkName("SHUIYIN") && AiLabelVocab.IsWatermarkName("shuiying开关")
                && !AiLabelVocab.IsWatermarkName("脸红"));
            Check(report, "vocab.watermarkCustomLabelDetect",
                AiLabelVocab.IsWatermarkLabel("水印") && AiLabelVocab.IsWatermarkLabel("WaterMark")
                && AiLabelVocab.IsWatermarkLabel("shuiyin") && AiLabelVocab.IsWatermarkLabel("shuiying")
                && !AiLabelVocab.IsWatermarkLabel("脸红")
                && AiLabelVocab.IsWatermark("v1", AiLabelKind.Expression, "不规则名A")
                && AiLabelVocab.IsWatermark("v1", AiLabelKind.Expression, "不规则名B")
                && AiLabelVocab.IsWatermark("v1", AiLabelKind.Expression, "不规则名C")
                && AiLabelVocab.IsWatermark("v1", AiLabelKind.Expression, "shuiying表情")
                && !AiLabelVocab.IsWatermark("v1", AiLabelKind.Expression, "脸红"),
                "labelWatermarkDetect");
            Check(report, "vocab.watermarkCustomLabelExcluded",
                !ContainsName(vocab, "不规则名A") && !ContainsName(vocab, "不规则名B")
                && !ContainsName(vocab, "不规则名C") && !ContainsName(vocab, "shuiying表情")
                && !ContainsName(vocab, "不规则动作")
                && !vocab.Any(e => e.Label == "水印" || e.Label == "watermark" || e.Label == "shuiyin"),
                "labels=" + DescribeVocab(vocab, "水印")
                + "|exprA=" + DescribeVocab(vocab, "不规则名A")
                + "|action=" + DescribeVocab(vocab, "不规则动作"));

            // 重复标签冲突检查
            AiLabelKind otherKind;
            string otherName;
            var dupCross = AiLabelVocab.TryFindDuplicateLabel("v1", AiLabelKind.Action, "动作B", "脸红",
                exprs, actions, out otherKind, out otherName);
            Check(report, "vocab.dupCheckDefault", true,
                dupCross && otherKind == AiLabelKind.Expression && otherName == "脸红");
            var dupCustom = AiLabelVocab.TryFindDuplicateLabel("v1", AiLabelKind.Expression, "脸红",
                "微笑", exprs, actions, out otherKind, out otherName);
            Check(report, "vocab.dupCheckCustom", true,
                dupCustom && otherKind == AiLabelKind.Expression && otherName == "smile01");
            var dupSelf = AiLabelVocab.TryFindDuplicateLabel("v1", AiLabelKind.Expression, "脸红",
                "脸红", exprs, actions, out otherKind, out otherName);
            Check(report, "vocab.dupCheckSelfAllowed", false, dupSelf);
            var dupWatermark = AiLabelVocab.TryFindDuplicateLabel("v1", AiLabelKind.Expression, "脸红",
                "秘密", exprs, actions, out otherKind, out otherName);
            Check(report, "vocab.dupCheckWatermarkIgnored", false, dupWatermark);
        }

        private static void ParserCases(TestReport report, string workDir)
        {
            var vocab = new List<AiLabelVocabEntry>
            {
                new AiLabelVocabEntry { Label = "开心", Name = "脸红", Kind = AiLabelKind.Expression },
                new AiLabelVocabEntry { Label = "挥手", Name = "狗尾草切换出来", Kind = AiLabelKind.Action },
                new AiLabelVocabEntry { Label = "微笑", Name = "smile01", Kind = AiLabelKind.Expression }
            };

            var result = ActionTokenParser.Parse("你好〔开心〕，请〔挥手〕！", vocab);
            Check(report, "parse.labelCount", 2, result.Matches.Count);
            Check(report, "parse.first", "Expression|脸红|开心", DescribeMatch(result.Matches, 0));
            Check(report, "parse.second", "Action|狗尾草切换出来|挥手", DescribeMatch(result.Matches, 1));
            Check(report, "parse.stripped", "你好，请！", result.StrippedText);
            Check(report, "parse.unknownEmpty", 0, result.Unknown.Count);

            var compat = ActionTokenParser.Parse("〔脸红（开心）〕〔挥手(拜拜)〕", vocab);
            Check(report, "parse.compatFullParen", "Expression|脸红|开心",
                compat.Matches.Count > 0 ? DescribeMatch(compat.Matches, 0) : "none");
            Check(report, "parse.compatHalfParen", "Action|狗尾草切换出来|挥手",
                compat.Matches.Count > 1 ? DescribeMatch(compat.Matches, 1) : "none");

            var nameToken = ActionTokenParser.Parse("〔脸红〕", vocab);
            Check(report, "parse.byOriginalName", "Expression|脸红|开心",
                nameToken.Matches.Count == 1 ? DescribeMatch(nameToken.Matches, 0) : "none");

            var customNameToken = ActionTokenParser.Parse("〔smile01〕", vocab);
            Check(report, "parse.byEnglishName", "Expression|smile01|微笑",
                customNameToken.Matches.Count == 1 ? DescribeMatch(customNameToken.Matches, 0) : "none");

            var unknown = ActionTokenParser.Parse("〔不存在〕〔开心〕〔〕", vocab);
            Check(report, "parse.unknownIgnored", 1, unknown.Matches.Count);
            Check(report, "parse.unknownRecorded", 2, unknown.Unknown.Count);

            var preset = ActionTokenParser.Parse("〔预设:开心〕〔预设：预设1〕〔开心〕", vocab);
            Check(report, "parse.presetNotAction", 1, preset.Matches.Count);
            Check(report, "parse.presetNotUnknown", 0, preset.Unknown.Count);
            Check(report, "parse.presetRecorded", 2, preset.PresetTokens.Count);
            Check(report, "parse.presetStripped", "", preset.StrippedText);

            AiLabelVocabEntry direct;
            Check(report, "parse.presetTryResolveFalse", false,
                ActionTokenParser.TryResolveToken("预设:开心", vocab, out direct));

            var empty = ActionTokenParser.Parse(null, vocab);
            Check(report, "parse.nullSafe", "0|0|0",
                empty.Matches.Count + "|" + empty.Unknown.Count + "|" + empty.PresetTokens.Count);
            var nullVocab = ActionTokenParser.Parse("〔开心〕", null);
            Check(report, "parse.nullVocabSafe", 1, nullVocab.Unknown.Count);

            var fromStore = ActionTokenParser.Parse("〔预设:甲〕", "x", null, null);
            Check(report, "parse.overloadSafe", 0, fromStore.Matches.Count);
            Check(report, "parse.overloadPreset", 1, fromStore.PresetTokens.Count);

            Check(report, "parse.stripWhitespace", "a b", ActionTokenParser.StripTokens(" a〔x〕  b "));
            Check(report, "parse.extractTokens", 2, ActionTokenParser.ExtractTokens("〔a〕b〔c〕").Count);
        }

        // ------------------------------------------------------------------ 设置面板

        private static void RunUiCases(TestReport report, string workDir)
        {
            var root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            var dafeiyu = ResolvePackage("DESKPET_M5_DAFEIYU", Path.Combine(root,
                "Logs", "ci", "m5-model", "dafeiyu", "DeepSeek免费公皮", "DeepSeek"));
            var weian = ResolvePackage("DESKPET_M5_WEIAN", Path.Combine(root,
                "Logs", "ci", "m5-model", "weian", "薇薇安"));
            if (!Directory.Exists(dafeiyu) || !Directory.Exists(weian))
            {
                AddCase(report, "ui.packages", "exists",
                    "dafeiyu=" + Directory.Exists(dafeiyu) + " weian=" + Directory.Exists(weian), false);
                return;
            }

            var settingsPath = Path.Combine(workDir, "ui-settings.json");
            SettingsStore.SetFilePathForTest(settingsPath);
            SettingsStore.ResetToDefaults();
            var labelsPath = Path.Combine(workDir, "chat", "ai-labels.json");
            AiLabelStore.SetFilePathForTest(labelsPath);
            AiLabelStore.ResetTestHooks();

            EditorSceneManager.OpenScene(PortraitScene, OpenSceneMode.Single);
            var host = UnityEngine.Object.FindObjectOfType<ModelHost>();
            var panel = UnityEngine.Object.FindObjectOfType<SettingsPanel>();
            if (host == null || panel == null)
            {
                AddCase(report, "ui.scene", "host+panel",
                    "host=" + (host != null) + " panel=" + (panel != null), false);
                return;
            }

            host.EnsureBuiltInModel();
            host.CaptureBuiltInControllers();
            InvokePrivate(panel, "Awake");
            InvokePrivate(panel, "Start");
            var expressions = host.GetComponent<PetExpressions>();
            var motion = host.GetComponent<PetIdleMotion>();
            var dafeiyuModel3 = Directory.GetFiles(dafeiyu, "*.model3.json", SearchOption.AllDirectories).First();
            var weianModel3 = Directory.GetFiles(weian, "*.model3.json", SearchOption.AllDirectories).First();
            var loadedA = host.LoadForTest(dafeiyu, dafeiyuModel3, "d3-ui-a", "D3A");
            Check(report, "ui.modelA.loaded", true, loadedA && host.CurrentModel != null);
            if (!loadedA || host.CurrentModel == null)
            {
                return;
            }

            if (expressions == null || expressions.Count < 3 || motion == null)
            {
                AddCase(report, "ui.modelA.content", "expr>=3+motion",
                    "expr=" + (expressions != null ? expressions.Count : -1)
                    + " motion=" + (motion != null), false);
                return;
            }

            // 注入英文/水印表达式名，验证 UI 过滤行为
            var namesField = GetField(expressions, "_names") as List<string>;
            if (namesField != null)
            {
                namesField.Add("watermark");
                namesField.Add("水印");
                namesField.Add("smile01");
            }

            panel.Open();
            InvokePrivate(panel, "OnModelChanged");
            EnsureGroup(panel, "表情控制");

            var exprName1 = expressions.NameAt(0);
            var exprName2 = expressions.NameAt(1);
            var exprInput1 = panel.GetAiLabelInputForTest(AiLabelKind.Expression, exprName1);
            Check(report, "ui.expr.inputExists", true, exprInput1 != null);
            Check(report, "ui.expr.displayInitial", exprName1,
                panel.GetAiLabelDisplayForTest(AiLabelKind.Expression, exprName1));
            Check(report, "ui.expr.placeholderDefault", "默认：" + exprName1,
                exprInput1 != null && exprInput1.placeholder != null
                    ? ((Text)exprInput1.placeholder).text : "none");
            Check(report, "ui.expr.watermarkNoInput", true,
                panel.GetAiLabelInputForTest(AiLabelKind.Expression, "水印") == null
                && panel.GetAiLabelInputForTest(AiLabelKind.Expression, "watermark") == null);
            Check(report, "ui.expr.watermarkDisplay", "水印",
                panel.GetAiLabelDisplayForTest(AiLabelKind.Expression, "水印"));
            Check(report, "ui.expr.englishPlaceholder", "标签",
                panel.GetAiLabelInputForTest(AiLabelKind.Expression, "smile01") != null
                    ? ((Text)panel.GetAiLabelInputForTest(AiLabelKind.Expression, "smile01").placeholder).text
                    : "none");
            Check(report, "ui.expr.hintDefault", true,
                panel.GetAiLabelHintForTest(AiLabelKind.Expression).Contains("AI 标签"));
            Check(report, "ui.expr.englishSubmit", true,
                panel.SubmitAiLabelForTest(AiLabelKind.Expression, "smile01", "微笑"));
            Check(report, "ui.expr.englishDisplay", "smile01（微笑）",
                panel.GetAiLabelDisplayForTest(AiLabelKind.Expression, "smile01"));
            var uiVocab = AiLabelVocab.BuildVocab("d3-ui-a", expressions.Names,
                Enumerable.Range(0, motion.ActionCount).Select(motion.ActionNameAt).ToList());
            Check(report, "ui.vocab.englishLabeled", true,
                uiVocab.Any(e => e.Kind == AiLabelKind.Expression && e.Name == "smile01"
                    && e.Label == "微笑"));
            Check(report, "ui.vocab.watermarkExcludedEarly", false,
                uiVocab.Any(e => e.Name == "水印" || e.Name == "watermark"));

            // InputField 结构：滚动容器内、可输入、不透明覆盖按钮
            Check(report, "ui.expr.inputInScroll", true, IsInsideScroll(exprInput1));
            var inputRect = exprInput1 != null ? (RectTransform)exprInput1.transform : null;
            Check(report, "ui.expr.inputRectLeft", true,
                inputRect != null && inputRect.anchorMin.x == 0.5f && inputRect.anchorMax.x == 1f);
            CheckSplitRow(report, "layout.expr", exprInput1, "Expression_" + exprName1, "Text", false);
            var watermarkDisplay = panel.GetAiLabelDisplayTextForTest(AiLabelKind.Expression, "水印");
            var watermarkButton = watermarkDisplay != null
                ? watermarkDisplay.transform.parent as RectTransform : null;
            Check(report, "layout.watermark.fullRow", true,
                watermarkButton != null && watermarkButton.anchorMin.x == 0f
                && watermarkButton.anchorMax.x == 1f && Mathf.Approximately(watermarkButton.offsetMax.x, -12f)
                && panel.GetAiLabelInputForTest(AiLabelKind.Expression, "水印") == null);

            // 标签保存：不改 settings/manual
            var settingsBefore = File.ReadAllText(settingsPath);
            var manualBefore = string.Join("+", SettingsStore.Current.manualExpressions)
                + "|" + SettingsStore.Current.manualMotion;
            Check(report, "ui.expr.submit", true,
                panel.SubmitAiLabelForTest(AiLabelKind.Expression, exprName1, " 快乐〔〕 "));
            Check(report, "ui.expr.inputSanitized", "快乐",
                exprInput1 != null ? exprInput1.text : "none");
            Check(report, "ui.expr.displayUpdated", exprName1 + "（快乐）",
                panel.GetAiLabelDisplayForTest(AiLabelKind.Expression, exprName1));
            Check(report, "ui.expr.storePersisted", "快乐",
                AiLabelStore.GetLabel("d3-ui-a", AiLabelKind.Expression, exprName1));
            Check(report, "ui.expr.settingsUntouched", settingsBefore, File.ReadAllText(settingsPath));
            Check(report, "ui.expr.manualUntouched", manualBefore,
                string.Join("+", SettingsStore.Current.manualExpressions)
                    + "|" + SettingsStore.Current.manualMotion);

            // 重复标签：同组/跨组/默认名冲突都要阻止并提示
            Check(report, "ui.dup.submit", true,
                panel.SubmitAiLabelForTest(AiLabelKind.Expression, exprName2, "快乐"));
            Check(report, "ui.dup.blocked", "",
                AiLabelStore.GetLabel("d3-ui-a", AiLabelKind.Expression, exprName2));
            Check(report, "ui.dup.inputReverted", "",
                panel.GetAiLabelInputForTest(AiLabelKind.Expression, exprName2).text);
            Check(report, "ui.dup.hintError", true,
                panel.GetAiLabelHintIsErrorForTest(AiLabelKind.Expression)
                && panel.GetAiLabelHintForTest(AiLabelKind.Expression).Contains("重复"));
            Check(report, "ui.dup.defaultConflictBlocked", true,
                panel.SubmitAiLabelForTest(AiLabelKind.Expression, exprName1, exprName2)
                && AiLabelStore.GetLabel("d3-ui-a", AiLabelKind.Expression, exprName1) == "快乐");
            Check(report, "ui.dup.fixClearsError", true,
                panel.SubmitAiLabelForTest(AiLabelKind.Expression, exprName2, "难过")
                && !panel.GetAiLabelHintIsErrorForTest(AiLabelKind.Expression)
                && AiLabelStore.GetLabel("d3-ui-a", AiLabelKind.Expression, exprName2) == "难过");

            // 动作标签与重复跨组
            EnsureGroup(panel, "动作控制");
            var actionName = motion.ActionCount > 1 ? motion.ActionNameAt(1) : motion.ActionNameAt(0);
            var actionInput = panel.GetAiLabelInputForTest(AiLabelKind.Action, actionName);
            Check(report, "ui.action.inputExists", true, actionInput != null);
            CheckSplitRow(report, "layout.action", actionInput, "Action_" + actionName, "Label", true);
            var longestAction = string.Empty;
            for (var i = 0; i < motion.ActionCount; i++)
            {
                var candidate = motion.ActionNameAt(i);
                if (candidate.Length > longestAction.Length)
                {
                    longestAction = candidate;
                }
            }

            var longestInput = panel.GetAiLabelInputForTest(AiLabelKind.Action, longestAction);
            CheckSplitRow(report, "layout.actionLongest", longestInput,
                "Action_" + longestAction, "Label", true);
            Check(report, "ui.action.submit", true,
                panel.SubmitAiLabelForTest(AiLabelKind.Action, actionName, "挥手"));
            Check(report, "ui.action.displayUpdated", actionName + "（挥手）",
                panel.GetAiLabelDisplayForTest(AiLabelKind.Action, actionName));
            Check(report, "ui.action.storePersisted", "挥手",
                AiLabelStore.GetLabel("d3-ui-a", AiLabelKind.Action, actionName));
            Check(report, "ui.action.crossKindDuplicateBlocked", true,
                panel.SubmitAiLabelForTest(AiLabelKind.Action, actionName, "快乐")
                && AiLabelStore.GetLabel("d3-ui-a", AiLabelKind.Action, actionName) == "挥手"
                && panel.GetAiLabelHintIsErrorForTest(AiLabelKind.Action));

            // 原动作播放/表情开关仍工作
            var idleName = motion.ActionNameAt(0);
            panel.SelectAction(actionName);
            Check(report, "ui.action.playStillWorks", actionName,
                motion.CurrentAction);
            panel.SelectAction(idleName);
            EnsureGroup(panel, "表情控制");
            var chipBefore = SettingsStore.Current.manualExpressions.Contains(exprName1);
            var clicked = panel.ClickExpressionChip(exprName1);
            var chipAfter = SettingsStore.Current.manualExpressions.Contains(exprName1);
            Check(report, "ui.expr.toggleStillWorks", true, clicked && chipBefore != chipAfter);
            panel.ClickExpressionChip(exprName1);
            SettingsStore.Current.manualExpressions = new List<string> { exprName1, "旧模型残留" };
            expressions.RestoreManualFromSettingsIfNeeded();
            var restoredRuntime = expressions.IsManualSelected(exprName1)
                && expressions.ManualNames.Count == 1;
            panel.ClickExpressionChip(exprName1);
            var chipSynced = restoredRuntime
                && !expressions.IsManualSelected(exprName1)
                && !SettingsStore.Current.manualExpressions.Contains(exprName1);
            Check(report, "ui.expr.restoreMatchesChip", true, chipSynced);
            panel.ClickExpressionChip(exprName1);
            SettingsStore.Current.manualExpressions.Clear();
            SettingsStore.Save();

            // 重启（重新读盘）后标签保持
            AiLabelStore.Reload();
            panel.Close();
            panel.Open();
            EnsureGroup(panel, "表情控制");
            Check(report, "ui.restart.exprKept", exprName1 + "（快乐）",
                panel.GetAiLabelDisplayForTest(AiLabelKind.Expression, exprName1));
            Check(report, "ui.restart.exprInputKept", "快乐",
                panel.GetAiLabelInputForTest(AiLabelKind.Expression, exprName1).text);
            EnsureGroup(panel, "动作控制");
            Check(report, "ui.restart.actionKept", actionName + "（挥手）",
                panel.GetAiLabelDisplayForTest(AiLabelKind.Action, actionName));

            // 切模型隔离
            var loadedB = host.LoadForTest(weian, weianModel3, "d3-ui-b", "D3B");
            Check(report, "ui.modelB.loaded", true, loadedB && host.CurrentModel != null);
            EnsureGroup(panel, "表情控制");
            var bName = expressions.Count > 0 ? expressions.NameAt(0) : string.Empty;
            var bInput = string.IsNullOrEmpty(bName)
                ? null : panel.GetAiLabelInputForTest(AiLabelKind.Expression, bName);
            Check(report, "ui.isolation.modelBEmpty", true,
                bInput == null || (bInput.text == string.Empty && AiLabelStore.GetLabel("d3-ui-b",
                    AiLabelKind.Expression, bName) == string.Empty));
            Check(report, "ui.isolation.modelAKeptInStore", "快乐",
                AiLabelStore.GetLabel("d3-ui-a", AiLabelKind.Expression, exprName1));
            if (!string.IsNullOrEmpty(bName) && bInput != null)
            {
                panel.SubmitAiLabelForTest(AiLabelKind.Expression, bName, "B标签");
            }

            var backA = host.LoadForTest(dafeiyu, dafeiyuModel3, "d3-ui-a", "D3A");
            Check(report, "ui.switchBack.loaded", true, backA && host.CurrentId == "d3-ui-a");
            EnsureGroup(panel, "表情控制");
            var namesFieldAfter = GetField(expressions, "_names") as List<string>;
            Check(report, "ui.switchBack.labelA", true,
                namesFieldAfter != null && namesFieldAfter.Count > 0
                && AiLabelStore.GetLabel("d3-ui-a", AiLabelKind.Expression, expressions.NameAt(0)) == "快乐");
            var backAInput = panel.GetAiLabelInputForTest(AiLabelKind.Expression, expressions.NameAt(0));
            Check(report, "ui.switchBack.inputSynced", true,
                backAInput != null && backAInput.text == "快乐");

            // 返回键层级：先收标签输入并提交，不关弹层
            var freshLabel = "未提交";
            backAInput.text = "未提交";
            panel.SetAiLabelFocusOverrideForTest(AiLabelKind.Expression, expressions.NameAt(0), true);
            var backHandled = panel.HandleAiLabelBackForTest();
            Check(report, "ui.back.consumesInputLayer", true, backHandled);
            Check(report, "ui.back.commitsOnBack", freshLabel,
                AiLabelStore.GetLabel("d3-ui-a", AiLabelKind.Expression, expressions.NameAt(0)));
            Check(report, "ui.back.popupStaysOpen", "表情控制", panel.SelectedGroup);
            Check(report, "ui.back.secondCallFalse", false, panel.HandleAiLabelBackForTest());
            Check(report, "ui.back.restoreLabel", true,
                panel.SubmitAiLabelForTest(AiLabelKind.Expression, expressions.NameAt(0), "快乐"));

            // 面板关闭提交
            backAInput.text = "关闭保存";
            panel.SetAiLabelFocusOverrideForTest(AiLabelKind.Expression, expressions.NameAt(0), true);
            panel.Close();
            Check(report, "ui.close.commitsInput", "关闭保存",
                AiLabelStore.GetLabel("d3-ui-a", AiLabelKind.Expression, expressions.NameAt(0)));

            // 词表来自 UI 标签 + 默认
            var vocab = AiLabelVocab.BuildVocab("d3-ui-a", expressions.Names,
                Enumerable.Range(0, motion.ActionCount).Select(motion.ActionNameAt).ToList());
            Check(report, "ui.vocab.customLabel", true,
                vocab.Any(e => e.Kind == AiLabelKind.Expression
                    && e.Name == expressions.NameAt(0) && e.Label == "关闭保存"));
            Check(report, "ui.vocab.watermarkExcluded", false,
                vocab.Any(e => e.Name == "水印" || e.Name == "watermark"));
        }

        // ------------------------------------------------------------------ 工具

        private static float RowLayoutWidth(RectTransform rect, float rowWidth = 1000f)
        {
            if (rect == null)
            {
                return -1f;
            }

            var left = rect.anchorMin.x * rowWidth + rect.offsetMin.x;
            var right = rect.anchorMax.x * rowWidth + rect.offsetMax.x;
            return right - left;
        }

        private static void CheckSplitRow(TestReport report, string prefix, InputField input,
            string buttonChildName, string textChildName, bool actionRow)
        {
            if (input == null)
            {
                AddCase(report, prefix + ".exists", "True", "input=null", false);
                return;
            }

            var inputRect = (RectTransform)input.transform;
            var row = input.transform.parent as RectTransform;
            var buttonTransform = row != null ? row.Find(buttonChildName) : null;
            var buttonRect = buttonTransform as RectTransform;
            var buttonWidth = RowLayoutWidth(buttonRect);
            var inputWidth = RowLayoutWidth(inputRect);
            Check(report, prefix + ".equalHalfWidth", true,
                Mathf.Abs(buttonWidth - inputWidth) < 0.01f
                && Mathf.Abs(buttonWidth - (0.5f * 1000f - 18f)) < 0.01f);
            Check(report, prefix + ".anchorHalf", true,
                buttonRect != null && Mathf.Approximately(buttonRect.anchorMax.x, 0.5f)
                && Mathf.Approximately(inputRect.anchorMin.x, 0.5f));
            if (!actionRow)
            {
                return;
            }

            var labelTransform = buttonTransform != null ? buttonTransform.Find(textChildName) : null;
            var labelRect = labelTransform as RectTransform;
            var labelText = labelTransform != null ? labelTransform.GetComponent<Text>() : null;
            var markTransform = buttonTransform != null ? buttonTransform.Find("Mark") : null;
            var markRect = markTransform as RectTransform;
            var labelRight = labelRect != null ? labelRect.offsetMax.x : 0f;
            var markLeft = markRect != null
                ? markRect.anchoredPosition.x - markRect.sizeDelta.x : 0f;
            Check(report, prefix + ".markNoOverlap", true,
                labelRect != null && markRect != null && labelRight <= markLeft + 0.01f
                && labelText != null && labelText.resizeTextForBestFit
                && labelText.resizeTextMinSize >= 18);
        }

        private static string ReadLabel(string path, string modelId, AiLabelKind kind, string name)
        {
            var file = AiLabelStore.LoadFromPath(path);
            if (file == null || file.models == null)
            {
                return string.Empty;
            }

            foreach (var model in file.models)
            {
                if (model == null || model.modelId != modelId)
                {
                    continue;
                }

                var list = kind == AiLabelKind.Expression ? model.expressions : model.actions;
                if (list == null)
                {
                    continue;
                }

                foreach (var entry in list)
                {
                    if (entry != null && entry.name == name)
                    {
                        return entry.label ?? string.Empty;
                    }
                }
            }

            return string.Empty;
        }

        private static void EnsureGroup(SettingsPanel panel, string name)
        {
            if (panel.SelectedGroup != name)
            {
                panel.SelectGroup(name);
            }
        }

        private static bool IsInsideScroll(InputField field)
        {
            if (field == null) return false;
            var scroll = field.GetComponentInParent<ScrollRect>();
            if (scroll == null || scroll.content == null) return false;
            return field.transform.IsChildOf(scroll.content)
                && scroll.viewport != null
                && scroll.viewport.GetComponent<RectMask2D>() != null;
        }

        private static string DescribeVocab(List<AiLabelVocabEntry> vocab, string label)
        {
            foreach (var entry in vocab)
            {
                if (entry.Label == label)
                {
                    return entry.Label + "|" + entry.Name + "|" + entry.Kind;
                }
            }

            return "none";
        }

        private static bool ContainsName(List<AiLabelVocabEntry> vocab, string name)
        {
            return vocab.Any(e => e.Name == name);
        }

        private static string DescribeMatch(List<ActionTokenMatch> matches, int index)
        {
            if (index < 0 || index >= matches.Count)
            {
                return "none";
            }

            var match = matches[index];
            return match.Entry.Kind + "|" + match.Entry.Name + "|" + match.Entry.Label;
        }

        private static void DeleteTree(string dir)
        {
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }

        private static void InvokePrivate(object target, string method)
        {
            if (target == null) return;
            var info = target.GetType().GetMethod(method,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (info != null) info.Invoke(target, null);
        }

        private static object GetField(object target, string name)
        {
            if (target == null) return null;
            var info = target.GetType().GetField(name,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            return info != null ? info.GetValue(target) : null;
        }

        private static string ResolvePackage(string envKey, string fallback)
        {
            var env = Environment.GetEnvironmentVariable(envKey);
            return !string.IsNullOrEmpty(env) && Directory.Exists(env) ? env : fallback;
        }

        private static void Check(TestReport report, string name, bool pass, string detail)
        {
            AddCase(report, name, "True", detail, pass);
        }

        private static void Check(TestReport report, string name, bool expected, bool actual)
        {
            var pass = expected == actual;
            AddCase(report, name, expected.ToString(), actual.ToString(), pass);
        }

        private static void Check(TestReport report, string name, string expected, string actual)
        {
            var pass = string.Equals(expected, actual, StringComparison.Ordinal);
            AddCase(report, name, expected, actual, pass);
        }

        private static void Check(TestReport report, string name, int expected, int actual)
        {
            var pass = expected == actual;
            AddCase(report, name, expected.ToString(), actual.ToString(), pass);
        }

        private static void AddCase(TestReport report, string name, string expected, string actual, bool pass)
        {
            report.cases.Add(new CaseResult { name = name, expected = expected, actual = actual, pass = pass });
        }
    }
}
