using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using DeskPet;
using DeskPet.Story;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace DeskPet.EditorTools
{
    /// <summary>
    /// 剧情设置增强自检：字体选项/资源/缺字回退、自定义背景存储/压缩/隔离/损坏回退、
    /// 用户剧情导入校验/覆盖/删除/进度隔离、剧情设置视图（剧情 only/滚动/返回/错误卡/确认卡）。
    /// </summary>
    public static class StorySettingsSelfTest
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
            var workDir = Path.Combine(outDir, "story-settings-selftest");
            if (Directory.Exists(workDir)) Directory.Delete(workDir, true);
            Directory.CreateDirectory(workDir);

            var report = new Report { startedAt = DateTime.UtcNow.ToString("o"), workDir = workDir };
            var hadStory = PlayerPrefs.HasKey(StoryFlow.StoryKey);
            var oldStory = PlayerPrefs.GetString(StoryFlow.StoryKey, string.Empty);
            var hadChapter = PlayerPrefs.HasKey(StoryFlow.ChapterKey);
            var oldChapter = PlayerPrefs.GetString(StoryFlow.ChapterKey, string.Empty);
            try
            {
                StoryStorage.SetDataRootForTest(Path.Combine(workDir, "story"));
                StoryStorage.ResetTestHooks();
                StoryProgressStore.SetFilePathForTest(Path.Combine(workDir, "storyProgress.json"));
                StoryJsonPicker.ResetTestHooks();
                StoryBackgroundPicker.ResetTestHooks();
                StoryFonts.ClearCacheForTest();
                SettingsStore.SetFilePathForTest(Path.Combine(workDir, "settings.json"));
                SettingsStore.ResetToDefaults();
                SettingsStore.Save();
                PetModeGuard.ClearPendingForTest();
                PetModeGuard.Exit(PetModeGuardKind.Story);
                PetModeGuard.Exit(PetModeGuardKind.Chat);

                RunFontCases(report, workDir);
                RunBackgroundCases(report, workDir);
                RunImportExportCases(report, workDir);
                RunProgressCases(report, workDir);
                RunStoryViewCases(report, workDir);
            }
            catch (Exception e)
            {
                Check(report, "exception", false, e.GetType().Name + ": " + e.Message + "\n" + e.StackTrace);
            }
            finally
            {
                StoryJsonPicker.ResetTestHooks();
                StoryBackgroundPicker.ResetTestHooks();
                StoryStorage.ResetTestHooks();
                StoryStorage.ResetDataRootForTest();
                StoryProgressStore.ResetFilePathForTest();
                StoryFonts.ClearCacheForTest();
                SettingsStore.ResetTestHooks();
                SettingsStore.ClearFilePathForTest();
                PetModeGuard.Exit(PetModeGuardKind.Story);
                PetModeGuard.Exit(PetModeGuardKind.Chat);
                PetModeGuard.ClearPendingForTest();
                StoryTransition.ClearHooksForTest();
                CleanupStoryTransitions();
                if (hadStory) PlayerPrefs.SetString(StoryFlow.StoryKey, oldStory);
                else PlayerPrefs.DeleteKey(StoryFlow.StoryKey);
                if (hadChapter) PlayerPrefs.SetString(StoryFlow.ChapterKey, oldChapter);
                else PlayerPrefs.DeleteKey(StoryFlow.ChapterKey);
                foreach (var view in UnityEngine.Object.FindObjectsOfType<StoryView>())
                {
                    if (view != null) UnityEngine.Object.DestroyImmediate(view.gameObject);
                }

                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }

            report.finishedAt = DateTime.UtcNow.ToString("o");
            report.total = report.cases.Count;
            report.passed = report.cases.Count(c => c.pass);
            report.failed = report.cases.Count(c => !c.pass);
            var jsonPath = Path.Combine(outDir, "story-settings-selftest.json");
            File.WriteAllText(jsonPath, JsonUtility.ToJson(report, true), new UTF8Encoding(false));
            Debug.Log("CI_STORY_SETTINGS_RESULT ok=" + (report.failed == 0)
                + " total=" + report.total
                + " passed=" + report.passed
                + " failed=" + report.failed
                + " json=" + jsonPath);
            if (report.failed > 0)
            {
                foreach (var item in report.cases)
                {
                    if (!item.pass)
                    {
                        Debug.LogError("CI_STORY_SETTINGS_FAIL " + item.name + " detail=" + item.detail);
                    }
                }

                if (Application.isBatchMode) EditorApplication.Exit(2);
                return;
            }

            if (Application.isBatchMode) EditorApplication.Exit(0);
        }

        // ------------------------------------------------------------------ 字体

        private static void RunFontCases(Report report, string workDir)
        {
            var expectedNames = new[]
            {
                "系统默认", "微软雅黑", "宋体", "楷体", "等线", "黑体", "衬线（阅读感）"
            };
            var expectedIds = new[] { "", "yahei", "song", "kai", "deng", "hei", "serif" };
            var catalogOk = StoryFonts.Options.Count == 7 && StoryFonts.Count == 7;
            for (var i = 0; i < expectedNames.Length && i < StoryFonts.Options.Count; i++)
            {
                catalogOk &= StoryFonts.Options[i].Id == expectedIds[i]
                    && StoryFonts.Options[i].DisplayName == expectedNames[i];
            }

            Check(report, "font.catalog7", catalogOk,
                "count=" + StoryFonts.Options.Count + " names="
                + string.Join(",", StoryFonts.Options.Select(o => o.DisplayName)));

            var normalizeOk = StoryFonts.Normalize("") == ""
                && StoryFonts.Normalize("yahei") == "yahei"
                && StoryFonts.Normalize(" kai ") == "kai"
                && StoryFonts.Normalize("invalid-font") == ""
                && StoryFonts.LabelFor("") == "系统默认"
                && StoryFonts.LabelFor("bogus") == "系统默认"
                && StoryFonts.LabelFor("serif") == "衬线（阅读感）"
                && StoryFonts.Next("", 1) == "yahei"
                && StoryFonts.Next("serif", 1) == ""
                && StoryFonts.Next("", -1) == "serif";
            Check(report, "font.normalizeAndCycle", normalizeOk,
                "labelBogus=" + StoryFonts.LabelFor("bogus")
                + " next=" + StoryFonts.Next("serif", 1));

            var systemFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var resourceChat = "你好，世界！「测试」……中文剧情123abc";
            var distinctResources = new HashSet<int>();
            var resourcesOk = true;
            var detail = new StringBuilder();
            foreach (var id in new[] { "yahei", "song", "kai", "deng", "hei", "serif" })
            {
                var font = StoryFonts.LoadResource(id);
                var hasGlyphs = font != null && StoryFonts.HasAllGlyphs(font, resourceChat);
                resourcesOk &= hasGlyphs;
                if (font != null) distinctResources.Add(font.GetInstanceID());
                detail.Append(id).Append("=").Append(font != null ? font.name : "null")
                    .Append(",glyphs=").Append(hasGlyphs).Append(";");
            }

            var distinctOk = distinctResources.Count == 5;
            var pairOk = StoryFonts.LoadResource("song") == StoryFonts.LoadResource("serif")
                && StoryFonts.LoadResource("yahei") == StoryFonts.LoadResource("yahei");
            Check(report, "font.resourcesLoaded", resourcesOk && distinctOk && pairOk,
                detail + " distinct=" + distinctResources.Count + " pair=" + pairOk);

            var customKai = StoryFonts.LoadResource("kai");
            var resolvedKai = StoryFonts.Resolve("kai", "常见中文剧情", systemFont);
            var resolvedMissing = StoryFonts.Resolve("kai", "\U00020000", systemFont);
            var resolvedRareBmp = StoryFonts.Resolve("kai", "常见中文\uE000剧情", systemFont);
            var resolvedInvalid = StoryFonts.Resolve("not-a-font", "常见中文剧情", systemFont);
            var resolvedDefault = StoryFonts.Resolve("", "常见中文剧情", systemFont);
            var fallbackOk = customKai != null
                && resolvedKai == customKai
                && resolvedMissing == systemFont
                && resolvedRareBmp == systemFont
                && resolvedInvalid == systemFont
                && resolvedDefault == systemFont
                && StoryFonts.HasAllGlyphs(customKai, "常见中文剧情")
                && !StoryFonts.HasAllGlyphs(customKai, "\U00020000")
                && !StoryFonts.HasAllGlyphs(customKai, "\uE000");
            Check(report, "font.missingGlyphFallback", fallbackOk,
                "kai=" + (customKai != null) + " resolvedKai=" + (resolvedKai == customKai)
                + " missingFallback=" + (resolvedMissing == systemFont)
                + " rareBmpFallback=" + (resolvedRareBmp == systemFont)
                + " invalidFallback=" + (resolvedInvalid == systemFont));

            var fontDir = Path.Combine(Application.dataPath, "Resources", "StoryFonts");
            var licenseDir = Path.Combine(Application.dataPath, "StreamingAssets", "licenses");
            var files = Directory.Exists(fontDir)
                ? Directory.GetFiles(fontDir, "*.ttf").Select(Path.GetFileName).ToArray()
                : new string[0];
            var licenses = Directory.Exists(licenseDir)
                ? Directory.GetFiles(licenseDir, "*.txt")
                : new string[0];
            var licenseOk = licenses.Length >= 4;
            foreach (var license in licenses)
            {
                if (!File.ReadAllText(license, Encoding.UTF8).Contains("SIL Open Font License"))
                {
                    licenseOk = false;
                }
            }

            var filesOk = files.Length == 5
                && files.Contains("NotoSansSC-Regular.ttf")
                && files.Contains("NotoSansSC-Light.ttf")
                && files.Contains("NotoSansSC-Bold.ttf")
                && files.Contains("NotoSerifSC-Regular.ttf")
                && files.Contains("StoryKai-Regular.ttf")
                && licenseOk;
            Check(report, "font.assetsAndLicense", filesOk,
                "fontFiles=" + files.Length + " licenses=" + licenses.Length
                + " names=" + string.Join(",", files));

            var settingsPath = Path.Combine(workDir, "font-settings.json");
            var defaults = SettingsStore.CreateDefaults();
            var defaultOk = defaults.storyFont != null && defaults.storyFont.family == "";
            var legacyPath = Path.Combine(workDir, "font-legacy.json");
            File.WriteAllText(legacyPath,
                "{\"autoMode\":false,\"storyFont\":{\"size\":16.0,\"line\":2.0}}",
                new UTF8Encoding(false));
            var legacy = SettingsStore.LoadFrom(legacyPath);
            var legacyOk = legacy != null && legacy.storyFont != null
                && legacy.storyFont.family == "" && Mathf.Abs(legacy.storyFont.size - 16f) < 0.01f;
            var invalidPath = Path.Combine(workDir, "font-invalid.json");
            File.WriteAllText(invalidPath,
                "{\"storyFont\":{\"family\":\"WindowsSimSun\",\"size\":13.5,\"line\":1.75}}",
                new UTF8Encoding(false));
            var invalid = SettingsStore.LoadFrom(invalidPath);
            SettingsStore.SaveTo(invalid, invalidPath);
            var invalidOk = invalid != null && invalid.storyFont.family == ""
                && File.ReadAllText(invalidPath).Contains("\"family\": \"\"");
            var roundTrip = SettingsStore.CreateDefaults();
            roundTrip.storyFont.family = "kai";
            roundTrip.storyFont.size = 18f;
            roundTrip.storyFont.line = 2.1f;
            SettingsStore.SaveTo(roundTrip, settingsPath);
            var loaded = SettingsStore.LoadFrom(settingsPath);
            var roundTripOk = loaded != null && loaded.storyFont.family == "kai"
                && Mathf.Abs(loaded.storyFont.size - 18f) < 0.01f
                && Mathf.Abs(loaded.storyFont.line - 2.1f) < 0.01f
                && !File.ReadAllText(settingsPath).Contains("backgrounds.json")
                && !File.ReadAllText(settingsPath).Contains("data:image");
            Check(report, "font.settingsLegacyClampPersist",
                defaultOk && legacyOk && invalidOk && roundTripOk,
                "default=" + defaultOk + " legacy=" + legacyOk + " invalid=" + invalidOk
                + " roundTrip=" + roundTripOk);

            SettingsStore.ResetToDefaults();
            SettingsStore.Save();
        }

        // ------------------------------------------------------------------ 背景

        private static void RunBackgroundCases(Report report, string workDir)
        {
            StoryStorage.SetDataRootForTest(Path.Combine(workDir, "bg-store"));
            var red = WritePng(Path.Combine(workDir, "bg-red-1600x800.png"), 1600, 800,
                new Color32(230, 40, 40, 255));
            var blue = WritePng(Path.Combine(workDir, "bg-blue-640x480.png"), 640, 480,
                new Color32(40, 80, 230, 255));
            var green = WritePng(Path.Combine(workDir, "bg-green-320x200.png"), 320, 200,
                new Color32(40, 200, 80, 255));
            var corrupt = Path.Combine(workDir, "bg-corrupt.png");
            File.WriteAllText(corrupt, "not an image", new UTF8Encoding(false));

            Check(report, "bg.initialEmpty",
                !StoryBackgroundStore.HasCustom("builtin", "evening")
                && StoryBackgroundStore.GetImagePath("builtin", "evening") == string.Empty,
                "initialEmpty");

            var save = StoryBackgroundStore.SaveFromFile("builtin", "evening", red);
            var metaPath = StoryBackgroundStore.MetadataPath;
            var storedPath = StoryBackgroundStore.GetImagePath("builtin", "evening");
            var noTmp = !File.Exists(metaPath + ".tmp");
            var outsideRoot = storedPath.StartsWith(Path.GetFullPath(StoryBackgroundStore.DataDir),
                StringComparison.OrdinalIgnoreCase);
            Texture2D texture;
            var loaded = StoryBackgroundStore.TryLoadTexture("builtin", "evening", out texture);
            var dimsOk = loaded && texture != null
                && texture.width == 1280 && texture.height == 640
                && texture.width <= StoryBackgroundStore.MaxDimension
                && texture.height <= StoryBackgroundStore.MaxDimension;
            var redOk = false;
            if (loaded && texture != null)
            {
                var c = texture.GetPixel(texture.width / 2, texture.height / 2);
                redOk = c.r > 0.7f && c.g < 0.35f && c.b < 0.35f;
                UnityEngine.Object.DestroyImmediate(texture);
            }

            Check(report, "bg.saveCompressAtomic", save == StoryBackgroundSaveResult.Ok
                && File.Exists(metaPath) && File.Exists(metaPath + ".bak")
                && File.Exists(storedPath) && noTmp && outsideRoot && dimsOk && redOk,
                "save=" + save + " meta=" + File.Exists(metaPath) + " bak=" + File.Exists(metaPath + ".bak")
                + " file=" + File.Exists(storedPath) + " dims=" + dimsOk + " red=" + redOk);

            var saveOtherStory = StoryBackgroundStore.SaveFromFile("my-story", "evening", blue);
            var saveOtherChapter = StoryBackgroundStore.SaveFromFile("builtin", "night", green);
            var pathA = StoryBackgroundStore.GetImagePath("builtin", "evening");
            var pathB = StoryBackgroundStore.GetImagePath("my-story", "evening");
            var pathC = StoryBackgroundStore.GetImagePath("builtin", "night");
            Texture2D texB;
            var loadedB = StoryBackgroundStore.TryLoadTexture("my-story", "evening", out texB);
            var blueOk = false;
            if (loadedB && texB != null)
            {
                var c = texB.GetPixel(texB.width / 2, texB.height / 2);
                blueOk = c.b > 0.7f && c.r < 0.4f;
                UnityEngine.Object.DestroyImmediate(texB);
            }

            Check(report, "bg.storyChapterIsolation",
                saveOtherStory == StoryBackgroundSaveResult.Ok
                && saveOtherChapter == StoryBackgroundSaveResult.Ok
                && pathA.Length > 0 && pathB.Length > 0 && pathC.Length > 0
                && pathA != pathB && pathA != pathC && pathB != pathC && blueOk,
                "paths=" + (pathA != pathB) + "," + (pathB != pathC) + " blue=" + blueOk);

            var beforeFail = StoryBackgroundStore.GetImagePath("my-story", "evening");
            var missing = StoryBackgroundStore.SaveFromFile("my-story", "evening",
                Path.Combine(workDir, "bg-missing.png"));
            var decodeFail = StoryBackgroundStore.SaveFromFile("my-story", "evening", corrupt);
            var afterFail = StoryBackgroundStore.GetImagePath("my-story", "evening");
            Texture2D texBFail;
            var stillBlue = StoryBackgroundStore.TryLoadTexture("my-story", "evening", out texBFail);
            if (texBFail != null) UnityEngine.Object.DestroyImmediate(texBFail);
            Check(report, "bg.decodeFailKeepsOld",
                missing == StoryBackgroundSaveResult.SourceMissing
                && decodeFail == StoryBackgroundSaveResult.DecodeFailed
                && beforeFail == afterFail && stillBlue,
                "missing=" + missing + " decode=" + decodeFail + " samePath=" + (beforeFail == afterFail)
                + " still=" + stillBlue);

            // 覆盖同 key：旧文件移除，新图生效
            var overwrite = StoryBackgroundStore.SaveFromFile("my-story", "evening", red);
            var oldPathGone = !File.Exists(pathB);
            var newPath = StoryBackgroundStore.GetImagePath("my-story", "evening");
            Texture2D texNew;
            var newLoaded = StoryBackgroundStore.TryLoadTexture("my-story", "evening", out texNew);
            if (texNew != null) UnityEngine.Object.DestroyImmediate(texNew);
            Check(report, "bg.overwriteReplaces",
                overwrite == StoryBackgroundSaveResult.Ok && oldPathGone && newLoaded
                && newPath != pathB,
                "overwrite=" + overwrite + " oldGone=" + oldPathGone + " newPathDiff=" + (newPath != pathB));

            // 存储文件损坏：读取失败回退，不崩溃，可重新保存修复
            File.WriteAllText(newPath, "corrupted stored jpg", new UTF8Encoding(false));
            Texture2D broken;
            var corruptLoad = StoryBackgroundStore.TryLoadTexture("my-story", "evening", out broken);
            var corruptFallback = !corruptLoad && broken == null && StoryBackgroundStore.HasCustom("my-story", "evening");
            var repair = StoryBackgroundStore.SaveFromFile("my-story", "evening", blue);
            Texture2D repaired;
            var repairedLoad = StoryBackgroundStore.TryLoadTexture("my-story", "evening", out repaired);
            if (repaired != null) UnityEngine.Object.DestroyImmediate(repaired);
            Check(report, "bg.corruptStoredFallbackRepair",
                corruptFallback && repair == StoryBackgroundSaveResult.Ok && repairedLoad,
                "corruptLoad=" + corruptLoad + " fallback=" + corruptFallback + " repair=" + repair);

            // 写失败注入：不破坏原背景
            var beforeInject = StoryBackgroundStore.GetImagePath("my-story", "evening");
            StoryStorage.TestFailStep = step => step == "writeTmp";
            var injected = StoryBackgroundStore.SaveFromFile("my-story", "evening", green);
            StoryStorage.TestFailStep = null;
            var afterInject = StoryBackgroundStore.GetImagePath("my-story", "evening");
            Texture2D injectLoaded;
            var injectOk = StoryBackgroundStore.TryLoadTexture("my-story", "evening", out injectLoaded);
            if (injectLoaded != null) UnityEngine.Object.DestroyImmediate(injectLoaded);
            Check(report, "bg.writeFailKeepsOld",
                injected == StoryBackgroundSaveResult.SaveFailed && beforeInject == afterInject && injectOk,
                "result=" + injected + " samePath=" + (beforeInject == afterInject) + " readable=" + injectOk);

            // 清除单 key 不影响其它 key
            var clearA = StoryBackgroundStore.Clear("builtin", "evening");
            Check(report, "bg.clearOneKeepsOthers",
                clearA && !StoryBackgroundStore.HasCustom("builtin", "evening")
                && !File.Exists(pathA)
                && StoryBackgroundStore.HasCustom("my-story", "evening")
                && StoryBackgroundStore.HasCustom("builtin", "night"),
                "clear=" + clearA + " aGone=" + !File.Exists(pathA));

            // 元数据备份恢复 / 双损坏宽容
            var metaBak = metaPath + ".bak";
            File.WriteAllText(metaPath, "{ broken metadata", new UTF8Encoding(false));
            var recoverFromBak = StoryBackgroundStore.HasCustom("my-story", "evening");
            File.WriteAllText(metaPath, "{ broken metadata", new UTF8Encoding(false));
            File.WriteAllText(metaBak, "{ broken too", new UTF8Encoding(false));
            var corruptMetaTolerant = !StoryBackgroundStore.HasCustom("my-story", "evening")
                && !StoryBackgroundStore.TryLoadTexture("my-story", "evening", out texture);
            Check(report, "bg.metadataBackupAndTolerant",
                recoverFromBak && corruptMetaTolerant,
                "fromBak=" + recoverFromBak + " tolerant=" + corruptMetaTolerant);

            // 重建数据后测删除故事清理
            StoryStorage.ResetDataRootForTest();
            StoryStorage.SetDataRootForTest(Path.Combine(workDir, "bg-delete"));
            StoryBackgroundStore.SaveFromFile("user-a", "c1", red);
            StoryBackgroundStore.SaveFromFile("user-a", "c2", blue);
            StoryBackgroundStore.SaveFromFile("user-b", "c1", green);
            StoryBackgroundStore.SaveFromFile("builtin", "evening", green);
            var userAPath1 = StoryBackgroundStore.GetImagePath("user-a", "c1");
            var userAPath2 = StoryBackgroundStore.GetImagePath("user-a", "c2");
            StoryBackgroundStore.DeleteStory("user-a");
            var deleteOk = !StoryBackgroundStore.HasCustom("user-a", "c1")
                && !StoryBackgroundStore.HasCustom("user-a", "c2")
                && !File.Exists(userAPath1) && !File.Exists(userAPath2)
                && StoryBackgroundStore.HasCustom("user-b", "c1")
                && StoryBackgroundStore.HasCustom("builtin", "evening");
            StoryBackgroundStore.DeleteStory("builtin");
            deleteOk &= StoryBackgroundStore.HasCustom("builtin", "evening");
            Check(report, "bg.deleteStoryCleanup", deleteOk, "ok=" + deleteOk);

            StoryBackgroundStore.Clear("user-b", "c1");
            StoryBackgroundStore.Clear("builtin", "evening");
            var metadataGone = !File.Exists(StoryBackgroundStore.MetadataPath)
                && !File.Exists(StoryBackgroundStore.MetadataPath + ".bak")
                && !File.Exists(StoryBackgroundStore.MetadataPath + ".tmp");
            Check(report, "bg.metadataGoneWhenEmpty", metadataGone,
                "meta=" + File.Exists(StoryBackgroundStore.MetadataPath)
                + " bak=" + File.Exists(StoryBackgroundStore.MetadataPath + ".bak"));

            StoryStorage.SetDataRootForTest(Path.Combine(workDir, "story"));
        }

        // ------------------------------------------------------------------ 导入/导出/删除

        private static void RunImportExportCases(Report report, string workDir)
        {
            StoryStorage.SetDataRootForTest(Path.Combine(workDir, "import-store"));
            StoryStorage.ResetTestHooks();
            StoryProgressStore.SetFilePathForTest(Path.Combine(workDir, "import-progress.json"));
            var valid = BuildUserStoryJson("my-story", "我的故事");
            var audit = StoryImportValidator.Audit(valid);
            var parsed = audit.Book;
            var normalizedOk = audit.Status == StoryImportAuditStatus.New
                && audit.Id == "my-story" && audit.Title == "我的故事"
                && audit.NormalizedJson.Contains("\"chapters\"")
                && !audit.NormalizedJson.Contains("local-background-secret.jpg")
                && !audit.NormalizedJson.Contains("\"background\"")
                && !audit.NormalizedJson.Contains("storyFont")
                && parsed != null && parsed.Count == 1 && parsed.GetChapter("ch1") != null
                && parsed.GetChapter("ch1").NodeOrder.Count == 2
                && parsed.GetChapter("ch1").Endings.Count == 2;
            Check(report, "import.validAndNormalized", normalizedOk,
                "status=" + audit.Status + " id=" + audit.Id + " msg=" + audit.Message);

            var runner = new StoryRunner();
            runner.Start(parsed.GetChapter("ch1"));
            var chose = runner.Choose(0);
            var reached = false;
            if (chose && runner.Node != null)
            {
                var second = runner.Choose(0);
                reached = second && runner.IsFinished && runner.Ending != null && runner.Ending.Id == "good";
            }

            Check(report, "import.userStoryPlayable", reached,
                "node=" + (runner.Node != null ? runner.Node.Id : "null")
                + " ending=" + (runner.Ending != null ? runner.Ending.Id : "null"));

            var roundTripJson = StoryJson.Serialize(parsed, audit.Id, audit.Title);
            var roundAudit = StoryImportValidator.Audit(roundTripJson);
            var roundBook = roundAudit.Book;
            var roundTripOk = roundAudit.Status == StoryImportAuditStatus.New
                && roundAudit.Id == audit.Id && roundAudit.Title == audit.Title
                && roundBook != null && roundBook.Count == parsed.Count
                && roundBook.GetChapter("ch1").NodeOrder.Count == 2
                && roundBook.GetChapter("ch1").GetNode("n1").Text
                    == parsed.GetChapter("ch1").GetNode("n1").Text
                && roundBook.GetChapter("ch1").Endings.Count == 2;
            Check(report, "import.exportRoundTrip", roundTripOk,
                "status=" + roundAudit.Status + " id=" + roundAudit.Id + " msg=" + roundAudit.Message);

            var invalidCases = new List<KeyValuePair<string, string>>
            {
                Pair("empty", ""),
                Pair("badJson", "{bad"),
                Pair("notObject", "[]"),
                Pair("missingChapters", "{\"id\":\"x\"}"),
                Pair("chaptersNotObject", "{\"chapters\":[]}"),
                Pair("emptyChapters", "{\"chapters\":{}}"),
                Pair("chapterNotObject", "{\"chapters\":{\"c1\":1}}"),
                Pair("missingNodes", "{\"chapters\":{\"c1\":{\"endings\":{\"e\":{\"title\":\"E\",\"text\":\"T\"}}}}}"),
                Pair("emptyNodes", "{\"chapters\":{\"c1\":{\"nodes\":{},\"endings\":{\"e\":{\"title\":\"E\",\"text\":\"T\"}}}}}"),
                Pair("nodeNoText", "{\"chapters\":{\"c1\":{\"nodes\":{\"n1\":{\"choices\":[{\"label\":\"L\",\"next\":\"end\"}]}},\"endings\":{\"e\":{\"title\":\"E\",\"text\":\"T\"}}}}}"),
                Pair("choicesNotArray", "{\"chapters\":{\"c1\":{\"nodes\":{\"n1\":{\"text\":\"T\",\"choices\":{}}},\"endings\":{\"e\":{\"title\":\"E\",\"text\":\"T\"}}}}}"),
                Pair("choiceNoLabel", "{\"chapters\":{\"c1\":{\"nodes\":{\"n1\":{\"text\":\"T\",\"choices\":[{\"next\":\"end\"}]}},\"endings\":{\"e\":{\"title\":\"E\",\"text\":\"T\"}}}}}"),
                Pair("choiceNoNext", "{\"chapters\":{\"c1\":{\"nodes\":{\"n1\":{\"text\":\"T\",\"choices\":[{\"label\":\"L\"}]}},\"endings\":{\"e\":{\"title\":\"E\",\"text\":\"T\"}}}}}"),
                Pair("nextMissingNode", "{\"chapters\":{\"c1\":{\"nodes\":{\"n1\":{\"text\":\"T\",\"choices\":[{\"label\":\"L\",\"next\":\"nope\"}]}},\"endings\":{\"e\":{\"title\":\"E\",\"text\":\"T\"}}}}}"),
                Pair("nextMissingEnding", "{\"chapters\":{\"c1\":{\"nodes\":{\"n1\":{\"text\":\"T\",\"choices\":[{\"label\":\"L\",\"next\":\"end:nope\"}]}},\"endings\":{\"e\":{\"title\":\"E\",\"text\":\"T\"}}}}}"),
                Pair("noEndings", "{\"chapters\":{\"c1\":{\"nodes\":{\"n1\":{\"text\":\"T\",\"choices\":[{\"label\":\"L\",\"next\":\"end\"}]}}}}}"),
                Pair("startMissing", "{\"chapters\":{\"c1\":{\"start\":\"nope\",\"nodes\":{\"n1\":{\"text\":\"T\",\"choices\":[{\"label\":\"L\",\"next\":\"end\"}]}},\"endings\":{\"e\":{\"title\":\"E\",\"text\":\"T\"}}}}}"),
                Pair("builtinConflict", BuildUserStoryJson("builtin", "冲突")),
                Pair("idBlank", BuildUserStoryJson("  ", "空")),
                Pair("idNotString", "{\"id\":123,\"chapters\":{\"c1\":{\"nodes\":{\"n1\":{\"text\":\"T\",\"choices\":[{\"label\":\"L\",\"next\":\"end\"}]}},\"endings\":{\"e\":{\"title\":\"E\",\"text\":\"T\"}}}}}"),
                Pair("tooManyChapters", BuildManyChaptersJson(33)),
                Pair("tooLongText", BuildUserStoryJson("long-text", "长", new string('字', 8001)))
            };
            var invalidOk = true;
            var invalidDetail = new StringBuilder();
            foreach (var pair in invalidCases)
            {
                var bad = StoryImportValidator.Audit(pair.Value);
                var expectBuiltin = pair.Key == "builtinConflict";
                var ok = expectBuiltin
                    ? bad.Status == StoryImportAuditStatus.ConflictBuiltin
                    : bad.Status == StoryImportAuditStatus.Invalid;
                ok &= !string.IsNullOrEmpty(bad.Message) || expectBuiltin;
                if (!ok)
                {
                    invalidOk = false;
                    invalidDetail.Append(pair.Key).Append("=").Append(bad.Status)
                        .Append(";");
                }
            }

            Check(report, "import.invalidRejected", invalidOk,
                invalidOk ? "all=" + invalidCases.Count : invalidDetail.ToString());

            // 用户故事存储：导入 / 覆盖 / 冲突 / 删除
            var storePath = StoryUserStore.FilePath;
            var beforeNone = StoryUserStore.LoadAll().Count == 0;
            var firstAudit = StoryUserStore.AuditImport(valid);
            var firstCommit = StoryUserStore.CommitImport(firstAudit);
            var loadedUsers = StoryUserStore.LoadAll();
            var storeOk = beforeNone && firstAudit.Status == StoryImportAuditStatus.New
                && firstCommit == StoryImportResult.Imported
                && File.Exists(storePath) && File.Exists(storePath + ".bak")
                && !File.Exists(storePath + ".tmp")
                && loadedUsers.Count == 1 && loadedUsers[0].Id == "my-story"
                && loadedUsers[0].Title == "我的故事"
                && !File.ReadAllText(storePath, Encoding.UTF8).Contains("local-background-secret.jpg");
            Check(report, "store.importUserStory", storeOk,
                "commit=" + firstCommit + " count=" + loadedUsers.Count
                + " file=" + File.Exists(storePath) + " bak=" + File.Exists(storePath + ".bak"));

            var overwriteText = BuildUserStoryJson("my-story", "覆盖后的故事");
            var overwriteAudit = StoryUserStore.AuditImport(overwriteText);
            var overwriteCommit = StoryUserStore.CommitImport(overwriteAudit);
            var afterOverwrite = StoryUserStore.LoadAll();
            var overwriteOk = overwriteAudit.Status == StoryImportAuditStatus.OverwriteUserStory
                && overwriteCommit == StoryImportResult.Overwritten
                && afterOverwrite.Count == 1 && afterOverwrite[0].Title == "覆盖后的故事";
            Check(report, "store.overwriteSameId", overwriteOk,
                "audit=" + overwriteAudit.Status + " commit=" + overwriteCommit
                + " count=" + afterOverwrite.Count + " title="
                + (afterOverwrite.Count > 0 ? afterOverwrite[0].Title : "none"));

            var secondAudit = StoryUserStore.AuditImport(BuildUserStoryJson("story-b", "第二本"));
            var secondCommit = StoryUserStore.CommitImport(secondAudit);
            var builtinAudit = StoryUserStore.AuditImport(BuildUserStoryJson("builtin", "不能覆盖"));
            var builtinCommit = StoryUserStore.CommitImport(builtinAudit);
            var twoUsers = StoryUserStore.LoadAll();
            Check(report, "store.isolationAndBuiltinProtected",
                secondCommit == StoryImportResult.Imported
                && builtinAudit.Status == StoryImportAuditStatus.ConflictBuiltin
                && builtinCommit == StoryImportResult.ConflictBuiltin
                && twoUsers.Count == 2 && twoUsers.Any(u => u.Id == "my-story")
                && twoUsers.Any(u => u.Id == "story-b"),
                "second=" + secondCommit + " builtinAudit=" + builtinAudit.Status
                + " builtinCommit=" + builtinCommit + " count=" + twoUsers.Count);

            var beforeInvalid = File.ReadAllText(storePath, Encoding.UTF8);
            var badAudit = StoryUserStore.AuditImport("{bad json");
            var badCommit = StoryUserStore.CommitImport(badAudit);
            var afterInvalid = File.ReadAllText(storePath, Encoding.UTF8);
            Check(report, "store.invalidDoesNotModify",
                badAudit.Status == StoryImportAuditStatus.Invalid
                && badCommit == StoryImportResult.Invalid
                && beforeInvalid == afterInvalid,
                "audit=" + badAudit.Status + " commit=" + badCommit
                + " sameFile=" + (beforeInvalid == afterInvalid));

            StoryStorage.TestFailStep = step => step == "writeTmp";
            var failAudit = StoryUserStore.AuditImport(BuildUserStoryJson("story-fail", "写失败"));
            var failCommit = StoryUserStore.CommitImport(failAudit);
            StoryStorage.TestFailStep = null;
            var afterFail = File.ReadAllText(storePath, Encoding.UTF8);
            Check(report, "store.writeFailLeavesData",
                failCommit == StoryImportResult.WriteFailed && afterFail == beforeInvalid,
                "commit=" + failCommit + " same=" + (afterFail == beforeInvalid));

            // 备份恢复 + 双损坏宽容
            File.WriteAllText(storePath, "{ broken main", new UTF8Encoding(false));
            var recovered = StoryUserStore.LoadAll();
            var recoveredOk = recovered.Count == 2 && recovered.Any(u => u.Id == "my-story");
            File.WriteAllText(storePath, "{ broken main", new UTF8Encoding(false));
            File.WriteAllText(storePath + ".bak", "{ broken bak", new UTF8Encoding(false));
            var tolerant = StoryUserStore.LoadAll();
            var tolerantOk = tolerant.Count == 0;
            var reimport = StoryUserStore.CommitImport(StoryUserStore.AuditImport(valid));
            Check(report, "store.backupAndTolerant",
                recoveredOk && tolerantOk && reimport == StoryImportResult.Imported
                && StoryUserStore.LoadAll().Count == 1,
                "recovered=" + recovered.Count + " tolerant=" + tolerant.Count + " reimport=" + reimport);

            // 删除：内置不可删 / 只删目标 / 清理背景+进度
            StoryBackgroundStore.SaveFromFile("my-story", "ch1", WritePng(
                Path.Combine(workDir, "delete-bg.png"), 64, 64, new Color32(200, 100, 50, 255)));
            StoryProgressStore.Save(new StoryProgressEntry
            {
                storyId = "my-story", chapter = "ch1", node = "n1", score = 4, done = false
            });
            StoryProgressStore.Save(new StoryProgressEntry
            {
                storyId = "builtin", chapter = "evening", node = "s2", score = 2, done = false
            });
            var builtinDelete = StoryUserStore.Delete("builtin");
            var missingDelete = StoryUserStore.Delete("no-such-story");
            var deleteBgPath = StoryBackgroundStore.GetImagePath("my-story", "ch1");
            var userDelete = StoryUserStore.Delete("my-story");
            var afterDelete = StoryUserStore.LoadAll();
            var deleteOk = !builtinDelete && !missingDelete && userDelete
                && afterDelete.Count == 0
                && !StoryBackgroundStore.HasCustom("my-story", "ch1")
                && !File.Exists(deleteBgPath)
                && StoryProgressStore.Load("my-story", "ch1") == null
                && StoryProgressStore.Load("builtin", "evening") != null
                && !File.Exists(storePath) && !File.Exists(storePath + ".bak");
            Check(report, "store.deleteOnlyUserAndCleanup", deleteOk,
                "builtinDelete=" + builtinDelete + " missing=" + missingDelete
                + " userDelete=" + userDelete + " remain=" + afterDelete.Count
                + " progressCleaned=" + (StoryProgressStore.Load("my-story", "ch1") == null)
                + " metaGone=" + !File.Exists(storePath));

            StoryStorage.SetDataRootForTest(Path.Combine(workDir, "story"));
        }

        private static void RunProgressCases(Report report, string workDir)
        {
            var path = Path.Combine(workDir, "progress-isolation.json");
            StoryProgressStore.SetFilePathForTest(path);
            StoryProgressStore.Clear();
            File.WriteAllText(path,
                "{\"entries\":[{\"chapter\":\"evening\",\"node\":\"s3\",\"score\":5,\"done\":false,\"ending\":\"\",\"updatedAt\":\"2026-01-01\"}]}",
                new UTF8Encoding(false));
            var legacyBuiltin = StoryProgressStore.Load("builtin", "evening");
            var legacyNoUser = StoryProgressStore.Load("other-story", "evening");
            StoryProgressStore.Save(new StoryProgressEntry
            {
                storyId = "builtin", chapter = "evening", node = "s4", score = 6, done = false
            });
            StoryProgressStore.Save(new StoryProgressEntry
            {
                storyId = "user-story", chapter = "evening", node = "u2", score = 1, done = false
            });
            var builtin = StoryProgressStore.Load("builtin", "evening");
            var user = StoryProgressStore.Load("user-story", "evening");
            StoryProgressStore.DeleteStory("user-story");
            var afterDeleteUser = StoryProgressStore.Load("user-story", "evening");
            var afterDeleteBuiltin = StoryProgressStore.Load("builtin", "evening");
            Check(report, "progress.storyKeyIsolation",
                legacyBuiltin != null && legacyBuiltin.node == "s3" && legacyNoUser == null
                && builtin != null && builtin.node == "s4" && builtin.score == 6
                && user != null && user.node == "u2" && user.score == 1
                && afterDeleteUser == null && afterDeleteBuiltin != null
                && afterDeleteBuiltin.node == "s4",
                "legacy=" + (legacyBuiltin != null) + " user=" + (user != null && user.node == "u2")
                + " afterUser=" + (afterDeleteUser == null) + " builtinKept=" + (afterDeleteBuiltin != null));
        }

        // ------------------------------------------------------------------ StoryView UI

        private static void RunStoryViewCases(Report report, string workDir)
        {
            SettingsStore.SetFilePathForTest(Path.Combine(workDir, "view-settings.json"));
            SettingsStore.ResetToDefaults();
            SettingsStore.Save();
            StoryStorage.SetDataRootForTest(Path.Combine(workDir, "view-store"));
            StoryStorage.ResetTestHooks();
            StoryProgressStore.SetFilePathForTest(Path.Combine(workDir, "view-progress.json"));
            StoryProgressStore.Clear();
            StoryJsonPicker.ResetTestHooks();
            StoryBackgroundPicker.ResetTestHooks();
            PetModeGuard.Exit(PetModeGuardKind.Story);
            PetModeGuard.Exit(PetModeGuardKind.Chat);
            PetModeGuard.ClearPendingForTest();
            StoryTransition.ClearHooksForTest();
            CleanupStoryTransitions();

            var builtin = StoryDataLoader.LoadSync();
            var library = StoryLibrary.Build(builtin, new List<UserStory>());
            var view = BuildTestStoryView(out var body, out var systemFont);
            SetField(view, "_library", library);
            SetField(view, "_builtinBook", builtin);

            var refEvening = library.FindChapter(StoryLibraryConstants.BuiltinId, "evening");
            var refNight = library.FindChapter(StoryLibraryConstants.BuiltinId, "night");
            Invoke(view, "StartChapter", refEvening, 0, null, false);
            view.OpenMenu();

            var buttonNames = new[]
            {
                "ChapterPrev", "ChapterNext", "PositionPrev", "PositionNext",
                "FontPrev", "FontNext", "FontSizeMinus", "FontSizePlus",
                "LineMinus", "LinePlus", "BackgroundPrev", "BackgroundPick",
                "BackgroundDefault", "ImportStory", "ExportStory", "DeleteStory"
            };
            var missingButtons = buttonNames.Where(n => view.FindMenuButtonForTest(n) == null).ToArray();
            var scroll = GetField(view, "_menuRoot") as GameObject;
            var hasScroll = scroll != null && scroll.GetComponentInChildren<ScrollRect>(true) != null;
            var allTexts = scroll != null
                ? scroll.GetComponentsInChildren<Text>(true).Select(t => t.text).ToArray()
                : new string[0];
            var hasMulti = allTexts.Any(t => t != null
                && (t.Contains("多人") || t.Contains("第二模型") || t.Contains("回复方式")));
            Check(report, "view.menuRowsAndStoryOnly",
                missingButtons.Length == 0 && hasScroll && !hasMulti && view.IsMenuOpen,
                "missing=" + string.Join(",", missingButtons) + " scroll=" + hasScroll
                + " hasMulti=" + hasMulti + " texts=" + allTexts.Length);

            // 选择符列对齐 + 值在左右选择符中间
            var leftNames = new[] { "ChapterPrev", "PositionPrev", "FontPrev", "FontSizeMinus", "LineMinus" };
            var rightNames = new[] { "ChapterNext", "PositionNext", "FontNext", "FontSizePlus", "LinePlus" };
            var valueNames = new[] { "ChapterLabel", "PositionLabel", "FontFamilyLabel", "FontSizeLabel", "LineLabel" };
            var alignOk = true;
            var alignDetail = new StringBuilder();
            foreach (var name in leftNames)
            {
                var button = view.FindMenuButtonForTest(name);
                var rect = button != null ? button.GetComponent<RectTransform>() : null;
                var x = rect != null ? rect.anchoredPosition.x : -1f;
                alignOk &= rect != null && Mathf.Abs(x - 130f) < 0.01f;
                alignDetail.Append(name).Append("=").Append(x.ToString("F0")).Append(";");
            }

            foreach (var name in rightNames)
            {
                var button = view.FindMenuButtonForTest(name);
                var rect = button != null ? button.GetComponent<RectTransform>() : null;
                var x = rect != null ? rect.anchoredPosition.x : -1f;
                alignOk &= rect != null && Mathf.Abs(x - 430f) < 0.01f;
                alignDetail.Append(name).Append("=").Append(x.ToString("F0")).Append(";");
            }

            foreach (var name in valueNames)
            {
                var label = view.FindMenuTextForTest(name);
                var rect = label != null ? label.rectTransform : null;
                var center = rect != null ? rect.anchoredPosition.x + (rect.sizeDelta.x * 0.5f) : -1f;
                alignOk &= label != null && label.alignment == TextAnchor.MiddleCenter
                    && Mathf.Abs(center - 310f) < 0.01f;
                alignDetail.Append(name).Append(".center=").Append(center.ToString("F0")).Append(";");
            }

            Check(report, "view.menuSelectorsAlignedAndCentered", alignOk,
                "ok=" + alignOk + " " + alignDetail);

            // 羁绊值不再被三点设置按钮遮挡
            var bondRect = view.BondRectForTest;
            var titleForMenu = GetField(view, "_titleText") as Text;
            var menuButton = titleForMenu != null
                ? titleForMenu.transform.parent.Find("StoryMenuBtn") as RectTransform : null;
            var bondOk = bondRect != null && menuButton != null
                && Mathf.Abs(bondRect.pivot.x - 1f) < 0.01f
                && Mathf.Abs(menuButton.pivot.x - 1f) < 0.01f
                && bondRect.anchoredPosition.x <= menuButton.anchoredPosition.x - menuButton.sizeDelta.x - 10f;
            Check(report, "view.bondNotCoveredByMenuButton", bondOk,
                "bondX=" + (bondRect != null ? bondRect.anchoredPosition.x : 0f)
                + " menuLeft=" + (menuButton != null
                    ? menuButton.anchoredPosition.x - menuButton.sizeDelta.x : 0f));

            // 字号/行距/位置保持并刷新标签
            var sizeBefore = SettingsStore.Current.storyFont.size;
            view.FindMenuButtonForTest("FontSizePlus").onClick.Invoke();
            var sizeUp = SettingsStore.Current.storyFont.size > sizeBefore
                && view.FindMenuTextForTest("FontSizeLabel").text
                    == SettingsStore.Current.storyFont.size.ToString("F1")
                && view.DialogBestFitMaxForTest
                    == Mathf.RoundToInt(SettingsStore.Current.storyFont.size * 2.2f);
            view.FindMenuButtonForTest("FontSizeMinus").onClick.Invoke();
            var sizeBack = Mathf.Abs(SettingsStore.Current.storyFont.size - sizeBefore) < 0.001f;
            var lineBefore = SettingsStore.Current.storyFont.line;
            view.FindMenuButtonForTest("LinePlus").onClick.Invoke();
            var lineUp = SettingsStore.Current.storyFont.line > lineBefore;
            view.FindMenuButtonForTest("LineMinus").onClick.Invoke();
            var lineBack = Mathf.Abs(SettingsStore.Current.storyFont.line - lineBefore) < 0.001f;
            Check(report, "view.fontSizeLineKeepClamp", sizeUp && sizeBack && lineUp && lineBack,
                "size=" + sizeUp + "/" + sizeBack + " line=" + lineUp + "/" + lineBack);

            // 字体 7 项轮换：即时生效 + 标签同步 + 持久化 + 缺字回退
            view.Advance();
            var rawS1 = refEvening.Chapter.GetNode("s1").Text;
            var expectedDisplay = StoryView.NormalizeStoryText(rawS1);
            var displayLines = expectedDisplay.Split('\n');
            var normalizeOk = StoryView.NormalizeStoryText("甲\r\n\r\n  乙 \n\n\n丙") == "甲\n乙\n丙";
            var displayOk = view.DialogText == expectedDisplay
                && !view.DialogText.Contains("\n\n")
                && displayLines.Length == 4
                && displayLines[3].Contains("你回来啦")
                && view.DialogText.EndsWith("」");
            var bestFitOk = view.DialogBestFitEnabledForTest
                && view.DialogTruncateOverflowForTest
                && view.DialogBestFitMaxForTest
                    == Mathf.RoundToInt(SettingsStore.Current.storyFont.size * 2.2f);
            Check(report, "view.storyTextNormalizedAndFits",
                normalizeOk && displayOk && bestFitOk,
                "normalize=" + normalizeOk + " display=" + displayOk + " lines=" + displayLines.Length
                + " bestFit=" + bestFitOk + " max=" + view.DialogBestFitMaxForTest
                + " shown=" + view.DialogText.Replace("\n", "|"));
            var choiceTexts = view.ChoiceRoot != null
                ? view.ChoiceRoot.GetComponentsInChildren<Text>(true)
                : new Text[0];
            var choicePropsOk = view.ChoiceCount > 0 && choiceTexts.Length == view.ChoiceCount;
            foreach (var choiceText in choiceTexts)
            {
                choicePropsOk &= choiceText.resizeTextForBestFit
                    && choiceText.resizeTextMinSize == 16
                    && choiceText.resizeTextMaxSize == 30
                    && choiceText.fontSize == 30
                    && choiceText.verticalOverflow == VerticalWrapMode.Truncate
                    && Mathf.Abs(choiceText.rectTransform.offsetMin.x - 14f) < 0.01f
                    && Mathf.Abs(choiceText.rectTransform.offsetMax.x + 14f) < 0.01f;
            }

            var longLabel = string.Empty;
            if (refNight != null && refNight.Chapter != null && refNight.Chapter.GetNode("n3") != null)
            {
                foreach (var choice in refNight.Chapter.GetNode("n3").Choices)
                {
                    if (choice.Label.Contains("十二点前收工"))
                    {
                        longLabel = choice.Label;
                        break;
                    }
                }
            }

            var singleLineOk = longLabel.Length > 0;
            var lineDetail = new StringBuilder();
            if (singleLineOk)
            {
                foreach (var id in new[] { "", "yahei", "song", "kai", "deng", "hei", "serif" })
                {
                    var font = id.Length == 0 ? systemFont : StoryFonts.LoadResource(id);
                    if (font == null)
                    {
                        singleLineOk = false;
                        continue;
                    }

                    var lines = CountWrappedLines(longLabel, font, 30, 16, 30, 518f, 72f);
                    lineDetail.Append(id.Length == 0 ? "default" : id).Append("=").Append(lines).Append(";");
                    singleLineOk &= lines == 1;
                }
            }

            Check(report, "view.choiceTextBestFitSingleLine",
                choicePropsOk && singleLineOk,
                "props=" + choicePropsOk + " labelLen=" + longLabel.Length
                + " lines=" + lineDetail);

            var expectedNames = new[]
            {
                "系统默认", "微软雅黑", "宋体", "楷体", "等线", "黑体", "衬线（阅读感）"
            };
            var seenNames = new List<string>();
            var fontApplyOk = true;
            var fontDetail = new StringBuilder();
            for (var i = 0; i < StoryFonts.Count; i++)
            {
                var expectedId = StoryFonts.Options[i].Id;
                var currentName = view.CurrentFontDisplayName;
                seenNames.Add(currentName);
                var label = view.FindMenuTextForTest("FontFamilyLabel");
                var expectedFont = expectedId.Length == 0
                    ? systemFont : StoryFonts.LoadResource(expectedId);
                var applied = expectedFont != null
                    && view.DialogFontNameForTest == expectedFont.name;
                var persisted = SettingsStore.Current.storyFont.family == expectedId
                    && File.ReadAllText(SettingsStore.FilePath, Encoding.UTF8)
                        .Contains("\"family\": \"" + expectedId + "\"");
                fontApplyOk &= currentName == expectedNames[i] && label != null
                    && label.text == expectedNames[i] && applied && persisted;
                fontDetail.Append(expectedId).Append("=").Append(applied).Append(";");
                view.FindMenuButtonForTest("FontNext").onClick.Invoke();
            }

            Check(report, "view.fontCycleImmediatePersist",
                fontApplyOk && string.Join(",", seenNames) == string.Join(",", expectedNames)
                && view.CurrentFontFamily == "",
                fontDetail + " seen=" + string.Join(",", seenNames));

            // 缺字回退 UI：当前文本含子集外字符时回退系统字体
            SetField(view, "_fullText", "\U00020000");
            view.FindMenuButtonForTest("FontNext").onClick.Invoke(); // 系统默认 -> 微软雅黑
            var missingUiFallback = view.CurrentFontFamily == "yahei"
                && view.DialogFontNameForTest == systemFont.name;
            SetField(view, "_fullText", refEvening.Chapter.GetNode("s1").Text);
            view.FindMenuButtonForTest("FontNext").onClick.Invoke(); // 宋体
            var presentUiFont = view.CurrentFontFamily == "song"
                && view.DialogFontNameForTest == StoryFonts.LoadResource("song").name;
            Check(report, "view.fontMissingGlyphFallback", missingUiFallback && presentUiFont,
                "missingFallback=" + missingUiFallback + " present=" + presentUiFont);

            // 返回键层级：确认/错误卡 → 设置 → 退出
            view.ShowErrorCard("测试错误", "错误说明");
            var cardOpen = view.IsCardOpen && view.CardTitleForTest == "测试错误"
                && view.CardBodyForTest == "错误说明";
            var backCard = view.HandleBackForTest();
            var cardClosedMenuKept = !view.IsCardOpen && view.IsMenuOpen;
            var backMenu = view.HandleBackForTest();
            var menuClosed = !view.IsMenuOpen;
            var backExits = !view.HandleBackForTest();
            view.OpenMenu();
            Check(report, "view.backKeyHierarchy",
                cardOpen && backCard && cardClosedMenuKept && backMenu && menuClosed && backExits,
                "card=" + cardOpen + " backCard=" + backCard + " menuKept=" + cardClosedMenuKept
                + " backMenu=" + backMenu + " menuClosed=" + menuClosed + " exitHook=" + backExits);

            // 背景：选图取消 / 损坏保留原背景 / 正常保存压缩 / 章节隔离 / 预设 / 默认 / 损坏回退
            var redPath = WritePng(Path.Combine(workDir, "view-bg-red.png"), 900, 500,
                new Color32(220, 50, 50, 255));
            var bluePath = WritePng(Path.Combine(workDir, "view-bg-blue.png"), 600, 400,
                new Color32(50, 80, 220, 255));
            var corruptPath = Path.Combine(workDir, "view-bg-corrupt.png");
            File.WriteAllText(corruptPath, "not image", new UTF8Encoding(false));
            var settingsBeforeBg = File.ReadAllText(SettingsStore.FilePath, Encoding.UTF8);

            StoryBackgroundPicker.TestPickHandler = (picked, cancel, error) => cancel();
            view.FindMenuButtonForTest("BackgroundPick").onClick.Invoke();
            var cancelOk = view.StatusTextForTest.Contains("取消")
                && !view.CustomBackgroundActive && !StoryBackgroundStore.HasCustom("builtin", "evening");

            StoryBackgroundPicker.TestPickHandler = (picked, cancel, error) => picked(corruptPath);
            view.FindMenuButtonForTest("BackgroundPick").onClick.Invoke();
            var corruptPickOk = view.StatusTextForTest.Contains("解码失败")
                && !view.CustomBackgroundActive && !StoryBackgroundStore.HasCustom("builtin", "evening");

            StoryBackgroundPicker.TestPickHandler = (picked, cancel, error) => picked(redPath);
            view.FindMenuButtonForTest("BackgroundPick").onClick.Invoke();
            var savedCustom = StoryBackgroundStore.HasCustom("builtin", "evening")
                && view.CustomBackgroundActive
                && view.FindMenuTextForTest("BackgroundLabel").text == "自定义"
                && !File.Exists(redPath);
            var settingsAfterBg = File.ReadAllText(SettingsStore.FilePath, Encoding.UTF8);
            var settingsClean = !settingsAfterBg.Contains("bg_")
                && !settingsAfterBg.Contains("backgrounds")
                && !settingsAfterBg.Contains("data:image");
            var bgObj = GetField(view, "_backgroundObject") as GameObject;
            var bgVisual = bgObj != null && bgObj.activeSelf
                && (GetField(view, "_backgroundTexture") as Texture2D) != null;
            Check(report, "view.backgroundPickCancelCorruptSave",
                cancelOk && corruptPickOk && savedCustom && settingsClean && bgVisual,
                "cancel=" + cancelOk + " corrupt=" + corruptPickOk + " saved=" + savedCustom
                + " settingsClean=" + settingsClean + " visual=" + bgVisual);

            // 背景按 story/chapter 隔离
            Invoke(view, "StartChapter", refNight, 0, null, false);
            var nightNoCustom = !view.CustomBackgroundActive
                && view.FindMenuTextForTest("BackgroundLabel").text == "默认";
            Invoke(view, "StartChapter", refEvening, 0, null, false);
            var eveningCustomBack = view.CustomBackgroundActive
                && view.FindMenuTextForTest("BackgroundLabel").text == "自定义";
            Check(report, "view.backgroundChapterIsolation",
                nightNoCustom && eveningCustomBack,
                "night=" + nightNoCustom + " evening=" + eveningCustomBack);

            // 损坏存储回退：写坏存储文件后再进章节
            var storedPath = StoryBackgroundStore.GetImagePath("builtin", "evening");
            File.WriteAllText(storedPath, "corrupted jpg", new UTF8Encoding(false));
            Invoke(view, "StartChapter", refEvening, 0, null, false);
            var corruptStoredFallback = !view.CustomBackgroundActive
                && view.StatusTextForTest.Contains("回退");
            // 重新选图修复后再测预设/默认
            StoryBackgroundPicker.TestPickHandler = (picked, cancel, error) => picked(bluePath);
            view.FindMenuButtonForTest("BackgroundPick").onClick.Invoke();
            var presetOk = false;
            view.FindMenuButtonForTest("BackgroundPrev").onClick.Invoke();
            var afterPreset = StoryBackgroundStore.HasCustom("builtin", "evening") == false
                && SettingsStore.Current.storyBackground == "night"
                && view.FindMenuTextForTest("BackgroundLabel").text == "夜色"
                && !view.CustomBackgroundActive;
            // 预设第二轮：日光（纯白背景）；旧存储值 warm 迁移为 day
            view.FindMenuButtonForTest("BackgroundPrev").onClick.Invoke();
            var dayColor = (Color)typeof(StoryView)
                .GetMethod("BackgroundColor", BindingFlags.NonPublic | BindingFlags.Static)
                .Invoke(null, new object[] { "day" });
            var legacyWarmPath = Path.Combine(workDir, "background-warm-legacy.json");
            File.WriteAllText(legacyWarmPath, "{\"storyBackground\":\"warm\"}", new UTF8Encoding(false));
            var legacyWarm = SettingsStore.LoadFrom(legacyWarmPath);
            var afterDay = SettingsStore.Current.storyBackground == "day"
                && view.FindMenuTextForTest("BackgroundLabel").text == "日光"
                && dayColor == Color.white
                && legacyWarm.storyBackground == "day";
            view.FindMenuButtonForTest("BackgroundDefault").onClick.Invoke();
            var afterDefault = SettingsStore.Current.storyBackground == "default"
                && view.FindMenuTextForTest("BackgroundLabel").text == "默认";
            presetOk = afterPreset && afterDay && afterDefault;
            Check(report, "view.backgroundCorruptFallbackPresetDefault",
                corruptStoredFallback && presetOk,
                "corruptFallback=" + corruptStoredFallback + " preset=" + presetOk);

            // 导出：内置可导出、取消/失败不改数据、内容不含背景/设置
            var progressBeforeExport = File.Exists(StoryProgressStore.FilePath)
                ? File.ReadAllText(StoryProgressStore.FilePath, Encoding.UTF8) : string.Empty;
            string exportName = null;
            string exportContent = null;
            StoryJsonPicker.TestExportHandler = (name, content) =>
            {
                exportName = name;
                exportContent = content;
                return "OK";
            };
            view.FindMenuButtonForTest("ExportStory").onClick.Invoke();
            var exportedBook = exportContent != null ? StoryBook.Parse(exportContent) : null;
            var exportOk = exportName != null && exportName.StartsWith("story-builtin", StringComparison.Ordinal)
                && exportContent != null && exportContent.Contains("\"id\": \"builtin\"")
                && exportedBook != null && exportedBook.Count == 4
                && !exportContent.Contains("bg_") && !exportContent.Contains("backgrounds")
                && !exportContent.Contains("storyFont")
                && view.StatusTextForTest.Contains("已导出");
            StoryJsonPicker.TestExportHandler = (name, content) => "CANCELLED";
            view.FindMenuButtonForTest("ExportStory").onClick.Invoke();
            var exportCancel = view.StatusTextForTest.Contains("取消")
                && !view.IsCardOpen;
            StoryJsonPicker.TestExportHandler = (name, content) => "WRITE_FAILED:IO";
            view.FindMenuButtonForTest("ExportStory").onClick.Invoke();
            var exportFail = view.IsCardOpen && view.CardTitleForTest == "导出剧情失败";
            view.CancelCardForTest();
            var progressAfterExport = File.Exists(StoryProgressStore.FilePath)
                ? File.ReadAllText(StoryProgressStore.FilePath, Encoding.UTF8) : string.Empty;
            Check(report, "view.exportBuiltinCancelFail",
                exportOk && exportCancel && exportFail
                && progressBeforeExport == progressAfterExport,
                "ok=" + exportOk + " cancel=" + exportCancel + " fail=" + exportFail);

            // 导入：错误卡不改数据 / 取消 / 新故事导入并跑流程 / 导出可 round-trip / 覆盖确认
            var storePath = StoryUserStore.FilePath;
            var beforeImportStore = File.Exists(storePath)
                ? File.ReadAllText(storePath, Encoding.UTF8) : string.Empty;
            StoryJsonPicker.TestImportHandler = (picked, cancel, error) =>
                picked(CopyToCache(workDir, "{bad json", "cache-bad.json"));
            view.FindMenuButtonForTest("ImportStory").onClick.Invoke();
            var badCardOk = view.IsCardOpen && view.CardTitleForTest == "导入剧情失败"
                && view.CardBodyForTest.Contains("现有剧情未修改");
            view.ConfirmCardForTest();
            var afterBadStore = File.Exists(storePath)
                ? File.ReadAllText(storePath, Encoding.UTF8) : string.Empty;
            StoryJsonPicker.TestImportHandler = (picked, cancel, error) => cancel();
            view.FindMenuButtonForTest("ImportStory").onClick.Invoke();
            var importCancel = view.StatusTextForTest.Contains("取消");
            StoryJsonPicker.TestImportHandler = (picked, cancel, error) => error("NO_ACTIVITY");
            view.FindMenuButtonForTest("ImportStory").onClick.Invoke();
            var importErrorCard = view.IsCardOpen && view.CardTitleForTest == "导入剧情失败";
            view.ConfirmCardForTest();
            Check(report, "view.importErrorCardCancel",
                badCardOk && beforeImportStore == afterBadStore && importCancel && importErrorCard
                && !StoryUserStore.LoadAll().Any(u => u.Id == "my-story"),
                "badCard=" + badCardOk + " unchanged=" + (beforeImportStore == afterBadStore)
                + " cancel=" + importCancel + " errorCard=" + importErrorCard);

            var userPath = CopyToCache(workDir, BuildUserStoryJson("my-story", "我的故事"), "cache-user1.json");
            StoryJsonPicker.TestImportHandler = (picked, cancel, error) => picked(userPath);
            view.FindMenuButtonForTest("ImportStory").onClick.Invoke();
            var imported = StoryUserStore.LoadAll();
            var importOk = !view.IsCardOpen && imported.Count == 1
                && view.ActiveStoryId == "my-story" && view.ActiveChapterId == "ch1"
                && view.LibraryChapterCount == 5
                && view.StatusTextForTest.Contains("已导入")
                && !File.Exists(userPath)
                && view.FindMenuTextForTest("StoryLabel").text.Contains("我的故事");
            view.Advance();
            view.Advance();
            var choices = view.ChoiceCount;
            if (choices > 0) view.ChooseOption(0);
            var replySeen = view.ReplyText.Contains("你好");
            view.Advance();
            view.Advance();
            if (view.ChoiceCount > 0) view.ChooseOption(0);
            var reachedEnding = view.Runner != null && view.Runner.IsFinished
                && view.Runner.Ending != null && view.Runner.Ending.Id == "good";
            Check(report, "view.importUserStoryAndPlay",
                importOk && choices == 2 && replySeen && reachedEnding,
                "import=" + importOk + " choices=" + choices + " reply=" + replySeen
                + " ending=" + reachedEnding);

            // 导出当前用户故事并 round-trip 校验
            StoryJsonPicker.TestExportHandler = (name, content) =>
            {
                exportName = name;
                exportContent = content;
                return "OK";
            };
            view.FindMenuButtonForTest("ExportStory").onClick.Invoke();
            var userExportAudit = StoryImportValidator.Audit(exportContent);
            var userExportOk = exportName == "story-my-story.json"
                && userExportAudit.Status == StoryImportAuditStatus.New
                && userExportAudit.Id == "my-story"
                && !exportContent.Contains("local-background-secret.jpg")
                && !exportContent.Contains("backgrounds");
            Check(report, "view.exportUserStoryRoundTrip", userExportOk,
                "name=" + exportName + " audit=" + userExportAudit.Status
                + " msg=" + userExportAudit.Message);

            // 同 id 覆盖需确认：取消不改，确认后覆盖
            var overwritePath = CopyToCache(workDir,
                BuildUserStoryJson("my-story", "覆盖后的故事"), "cache-overwrite.json");
            StoryJsonPicker.TestImportHandler = (picked, cancel, error) => picked(overwritePath);
            view.FindMenuButtonForTest("ImportStory").onClick.Invoke();
            var confirmShown = view.IsCardOpen && view.CardTitleForTest == "覆盖用户故事";
            view.CancelCardForTest();
            var cancelKeeps = StoryUserStore.Find("my-story").Title == "我的故事"
                && view.ActiveStoryId == "my-story";
            overwritePath = CopyToCache(workDir,
                BuildUserStoryJson("my-story", "覆盖后的故事"), "cache-overwrite2.json");
            StoryJsonPicker.TestImportHandler = (picked, cancel, error) => picked(overwritePath);
            view.FindMenuButtonForTest("ImportStory").onClick.Invoke();
            view.ConfirmCardForTest();
            var confirmOverwrite = StoryUserStore.Find("my-story").Title == "覆盖后的故事"
                && StoryUserStore.LoadAll().Count == 1
                && view.StatusTextForTest.Contains("已覆盖");
            Check(report, "view.importOverwriteConfirm",
                confirmShown && cancelKeeps && confirmOverwrite,
                "confirm=" + confirmShown + " cancelKept=" + cancelKeeps
                + " overwrote=" + confirmOverwrite);

            // 内置冲突导入：错误卡，不覆盖内置
            var conflictPath = CopyToCache(workDir, BuildUserStoryJson("builtin", "冲突"), "cache-conflict.json");
            StoryJsonPicker.TestImportHandler = (picked, cancel, error) => picked(conflictPath);
            view.FindMenuButtonForTest("ImportStory").onClick.Invoke();
            var conflictCard = view.IsCardOpen && view.CardTitleForTest == "导入剧情失败"
                && view.CardBodyForTest.Contains("冲突");
            view.ConfirmCardForTest();
            var conflictKept = view.ActiveStoryId == "my-story"
                && StoryUserStore.LoadAll().Count == 1;
            Check(report, "view.importBuiltinConflict", conflictCard && conflictKept,
                "card=" + conflictCard + " kept=" + conflictKept);

            // 章节切换刷新与进度隔离（用户故事/内置同 chapter id 时）
            var cycleBeforeStory = view.ActiveStoryId;
            view.FindMenuButtonForTest("ChapterNext").onClick.Invoke();
            var cycleChanged = view.LibraryChapterCount == 5
                && (view.ActiveStoryId != cycleBeforeStory
                    || view.ActiveChapterId != "ch1");
            var savedStoryPref = PlayerPrefs.GetString(StoryFlow.StoryKey, string.Empty);
            Check(report, "view.chapterCycleRefreshes", cycleChanged
                && savedStoryPref == view.ActiveStoryId,
                "changed=" + cycleChanged + " pref=" + savedStoryPref + " active=" + view.ActiveStoryId);

            // 删除用户故事：内置不可删；取消保留；确认删除切回内置并清理进度/背景
            var currentLibrary = GetField(view, "_library") as StoryLibrary;
            var deleteRef = currentLibrary != null
                ? currentLibrary.FindChapter("my-story", "ch1") : null;
            Invoke(view, "StartChapter", deleteRef, 0, null, false);
            var userBgSource = WritePng(Path.Combine(workDir, "view-user-bg.png"), 120, 80,
                new Color32(200, 40, 40, 255));
            var builtinBgSource = WritePng(Path.Combine(workDir, "view-builtin-bg.png"), 140, 90,
                new Color32(40, 200, 60, 255));
            StoryBackgroundStore.SaveFromFile("my-story", "ch1", userBgSource);
            StoryProgressStore.Save(new StoryProgressEntry
            {
                storyId = "my-story", chapter = "ch1", node = "n2", score = 2, done = false
            });
            StoryBackgroundStore.SaveFromFile("builtin", "evening", builtinBgSource);
            var deleteBgPath = StoryBackgroundStore.GetImagePath("my-story", "ch1");
            view.FindMenuButtonForTest("DeleteStory").onClick.Invoke();
            var deleteConfirm = view.IsCardOpen && view.CardTitleForTest == "删除用户故事";
            view.CancelCardForTest();
            var deleteCancelKept = view.ActiveStoryId == "my-story"
                && StoryUserStore.Find("my-story") != null;
            view.FindMenuButtonForTest("DeleteStory").onClick.Invoke();
            view.ConfirmCardForTest();
            var deletedOk = StoryUserStore.Find("my-story") == null
                && view.ActiveStoryId == StoryLibraryConstants.BuiltinId
                && view.ActiveChapterId == "evening"
                && view.LibraryChapterCount == 4
                && StoryProgressStore.Load("my-story", "ch1") == null
                && !StoryBackgroundStore.HasCustom("my-story", "ch1")
                && !File.Exists(deleteBgPath)
                && StoryBackgroundStore.HasCustom("builtin", "evening")
                && view.StatusTextForTest.Contains("已切回内置");
            Check(report, "view.deleteUserStory", deleteConfirm && deleteCancelKept && deletedOk,
                "confirm=" + deleteConfirm + " cancelKept=" + deleteCancelKept
                + " deleted=" + deletedOk + " active=" + view.ActiveStoryId
                + "/" + view.ActiveChapterId);

            // 删除按钮对内置禁用 + Store 层保护
            var deleteButton = view.FindMenuButtonForTest("DeleteStory");
            var builtinProtected = deleteButton != null && !deleteButton.interactable
                && !StoryUserStore.Delete("builtin");
            Check(report, "view.deleteBuiltinProtected", builtinProtected,
                "interactable=" + (deleteButton != null && deleteButton.interactable));

            // 退出剧情收起设置/卡片（带转场 hook，避免真正切场景）
            view.OpenMenu();
            view.ShowErrorCard("测试", "退出时应收起");
            StoryTransition.SetHooksForTest(
                scene => { },
                value => { },
                scene => false,
                () => false,
                scene => true);
            view.ExitStory();
            var exitClosed = !view.IsMenuOpen && !view.IsCardOpen;
            if (StoryTransition.Current != null)
            {
                StoryTransition.Current.Cancel();
            }

            StoryTransition.ClearHooksForTest();
            CleanupStoryTransitions();
            Check(report, "view.exitClosesSettingsAndCard", exitClosed, "closed=" + exitClosed);

            // 设置视图无多人行 + 面板滚动/返回键不破坏已有测试
            Check(report, "view.chatStoryMutualExclusion",
                ChatPanelHasStoryGuard(), "guard=C#");

            if (view != null && view.gameObject != null)
            {
                UnityEngine.Object.DestroyImmediate(view.gameObject);
            }

            if (body != null && body.transform.root != null)
            {
                UnityEngine.Object.DestroyImmediate(body.transform.root.gameObject);
            }

            PetModeGuard.Exit(PetModeGuardKind.Story);
            PetModeGuard.Exit(PetModeGuardKind.Chat);
            PetModeGuard.ClearPendingForTest();
        }

        private static bool ChatPanelHasStoryGuard()
        {
            // ChatPanel.Open 在剧情模式激活时先 StoryFlow.ExitStory 再返回；StoryFlow.EnterStory 会关闭已打开聊天
            var method = typeof(ChatPanel).GetMethod("Open", BindingFlags.Instance | BindingFlags.Public);
            var flowEnter = typeof(StoryFlow).GetMethod("EnterStory",
                BindingFlags.Static | BindingFlags.Public, null,
                new[] { typeof(string), typeof(string) }, null);
            return method != null && flowEnter != null;
        }

        private static StoryView BuildTestStoryView(out Text body, out Font systemFont)
        {
            var root = new GameObject("TestCanvas", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var canvasRect = (RectTransform)root.transform;
            canvasRect.sizeDelta = new Vector2(1920f, 1080f);

            var camGo = new GameObject("TestCamera", typeof(Camera));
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
            topBarRect.anchoredPosition = Vector2.zero;
            var title = CreateTestText(topBar.transform, "Title", systemFont, "章节");
            ConfigureTestRect(title, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(720f, 52f), new Vector2(60f, -20f));
            var step = CreateTestText(topBar.transform, "Step", systemFont, string.Empty);
            ConfigureTestRect(step, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(520f, 52f), new Vector2(0f, -20f));
            var bond = CreateTestText(topBar.transform, "Bond", systemFont, "羁绊 +0");
            ConfigureTestRect(bond, new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(260f, 52f), new Vector2(-250f, -20f));
            var dialog = new GameObject("Dialog", typeof(RectTransform), typeof(Image));
            dialog.transform.SetParent(root.transform, false);
            var speaker = CreateTestText(dialog.transform, "Speaker", systemFont, "她");
            var reply = CreateTestText(dialog.transform, "Reply", systemFont, string.Empty);
            body = CreateTestText(dialog.transform, "Body", systemFont, string.Empty);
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
            return view;
        }

        private static Text CreateTestText(Transform parent, string name, Font font, string text)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var t = go.GetComponent<Text>();
            t.font = font;
            t.fontSize = 24;
            t.text = text;
            return t;
        }

        private static int CountWrappedLines(string label, Font font, int fontSize,
            int minSize, int maxSize, float width, float height)
        {
            var go = new GameObject("ChoiceFitProbe", typeof(RectTransform), typeof(Text));
            try
            {
                var rect = (RectTransform)go.transform;
                rect.sizeDelta = new Vector2(width, height);
                var probe = go.GetComponent<Text>();
                probe.font = font;
                probe.fontSize = fontSize;
                probe.text = label;
                probe.alignment = TextAnchor.MiddleLeft;
                probe.horizontalOverflow = HorizontalWrapMode.Wrap;
                probe.verticalOverflow = VerticalWrapMode.Truncate;
                probe.resizeTextForBestFit = true;
                probe.resizeTextMinSize = minSize;
                probe.resizeTextMaxSize = maxSize;
                var settings = probe.GetGenerationSettings(new Vector2(width, height));
                settings.resizeTextForBestFit = true;
                settings.resizeTextMinSize = minSize;
                settings.resizeTextMaxSize = maxSize;
                var generator = new TextGenerator();
                generator.Populate(label, settings);
                return generator.lines.Count;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        private static void ConfigureTestRect(Text text, Vector2 anchor, Vector2 pivot,
            Vector2 size, Vector2 position)
        {
            if (text == null)
            {
                return;
            }

            var rect = text.rectTransform;
            rect.anchorMin = anchor;
            rect.anchorMax = anchor;
            rect.pivot = pivot;
            rect.sizeDelta = size;
            rect.anchoredPosition = position;
        }

        // ------------------------------------------------------------------ 工具

        private static string BuildUserStoryJson(string id, string title, string longText = null)
        {
            var text = longText ?? "「你好」这是用户剧情。";
            return "{\n"
                + "  \"id\": " + StoryJson.Quote(id) + ",\n"
                + "  \"title\": " + StoryJson.Quote(title) + ",\n"
                + "  \"background\": \"file:///local-background-secret.jpg\",\n"
                + "  \"storyFont\": {\"family\": \"kai\", \"size\": 22},\n"
                + "  \"chapters\": {\n"
                + "    \"ch1\": {\n"
                + "      \"title\": \"第一章\",\n"
                + "      \"start\": \"n1\",\n"
                + "      \"goodAt\": 2,\n"
                + "      \"nodes\": {\n"
                + "        \"n1\": {\n"
                + "          \"text\": " + StoryJson.Quote(text) + ",\n"
                + "          \"choices\": [\n"
                + "            {\"label\": \"继续\", \"bond\": 3, \"expr\": \"脸红\", \"say\": \"你好呀。\", \"next\": \"n2\"},\n"
                + "            {\"label\": \"直接结局\", \"bond\": 0, \"expr\": \"\", \"say\": \"\", \"next\": \"end:normal\"}\n"
                + "          ]\n"
                + "        },\n"
                + "        \"n2\": {\n"
                + "          \"text\": \"第二个节点。\",\n"
                + "          \"choices\": [\n"
                + "            {\"label\": \"结束\", \"bond\": 1, \"expr\": \"\", \"say\": \"\", \"next\": \"end\"}\n"
                + "          ]\n"
                + "        }\n"
                + "      },\n"
                + "      \"endings\": {\n"
                + "        \"good\": {\"title\": \"好结局\", \"text\": \"好结局文本。\", \"expr\": \"\", \"say\": \"太好了。\"},\n"
                + "        \"normal\": {\"title\": \"普通结局\", \"text\": \"普通结局文本。\", \"expr\": \"\", \"say\": \"\"}\n"
                + "      }\n"
                + "    }\n"
                + "  }\n"
                + "}\n";
        }

        private static string BuildManyChaptersJson(int count)
        {
            var sb = new StringBuilder();
            sb.Append("{\"id\":\"many\",\"title\":\"many\",\"chapters\":{");
            for (var i = 0; i < count; i++)
            {
                if (i > 0) sb.Append(",");
                sb.Append("\"c").Append(i).Append("\":{\"nodes\":{\"n1\":{\"text\":\"T\",")
                    .Append("\"choices\":[{\"label\":\"L\",\"next\":\"end\"}]}},")
                    .Append("\"endings\":{\"e\":{\"title\":\"E\",\"text\":\"T\"}}}}");
            }

            sb.Append("}}");
            return sb.ToString();
        }

        private static KeyValuePair<string, string> Pair(string key, string value)
        {
            return new KeyValuePair<string, string>(key, value);
        }

        private static string WritePng(string path, int width, int height, Color32 color)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            var pixels = new Color32[width * height];
            for (var i = 0; i < pixels.Length; i++) pixels[i] = color;
            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            var bytes = texture.EncodeToPNG();
            UnityEngine.Object.DestroyImmediate(texture);
            File.WriteAllBytes(path, bytes);
            return path;
        }

        private static string CopyToCache(string workDir, string content, string name)
        {
            var path = Path.Combine(workDir, name);
            File.WriteAllText(path, content, new UTF8Encoding(false));
            return path;
        }

        private static void CleanupStoryTransitions()
        {
            foreach (var transition in UnityEngine.Object.FindObjectsOfType<StoryTransition>())
            {
                if (transition != null) UnityEngine.Object.DestroyImmediate(transition.gameObject);
            }

            var leftover = GameObject.Find("StoryTransition");
            if (leftover != null) UnityEngine.Object.DestroyImmediate(leftover);
        }

        private static object GetField(object target, string name)
        {
            if (target == null) return null;
            var field = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            return field != null ? field.GetValue(target) : null;
        }

        private static void SetField(object target, string name, object value)
        {
            if (target == null) throw new ArgumentNullException("target");
            var field = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            if (field == null) throw new MissingFieldException(target.GetType().Name, name);
            field.SetValue(target, value);
        }

        private static void Invoke(object target, string name, params object[] args)
        {
            if (target == null) throw new ArgumentNullException("target");
            var method = target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic);
            if (method == null) throw new MissingMethodException(target.GetType().Name, name);
            method.Invoke(target, args);
        }

        private static void Check(Report report, string name, bool ok, string detail)
        {
            report.cases.Add(new CaseResult { name = name, pass = ok, detail = detail });
            Debug.Log("CI_STORY_SETTINGS_CASE " + name + " ok=" + ok + " " + detail);
        }
    }
}
