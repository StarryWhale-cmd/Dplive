using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DeskPet;
using DeskPet.Story;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DeskPet.EditorTools
{
    /// <summary>
    /// D-1 单人聊天自检：独立存储/提示词/传输/聊天服务 + 聊天 UI/设置弹层/分区线/守卫/动作预设执行。
    /// 覆盖：配置按模型隔离/原子写/历史 200·喂 49、OpenAI 兼容 mock 服务端、错误/超时/取消/空回复、
    /// IME/返回键/键盘/分页、聊天设置与密钥清除、状态守卫成对恢复、聊天动作与预设不写 manual settings。
    /// </summary>
    public static class D1ChatSelfTest
    {
        private const string PortraitScene = "Assets/Scenes/PetPortrait.unity";
        private const string ReleasePortraitScene = "Assets/Scenes/Release/PetPortraitRelease.unity";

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
            var workDir = Path.Combine(outDir, "d1-chat-tests");
            if (Directory.Exists(workDir)) Directory.Delete(workDir, true);
            Directory.CreateDirectory(workDir);
            Report.startedAt = DateTime.UtcNow.ToString("o");
            Report.workDir = workDir;
            Report.cases.Clear();

            try
            {
                RunPureCases(Report, workDir);
                RunHttpCases(Report, workDir);
                RunUiCases(Report, workDir);
                RunModeGuardCases(Report, workDir);
            }
            catch (Exception e)
            {
                AddCase(Report, "exception", "no exception",
                    e.GetType().Name + ": " + e.Message + "\n" + e.StackTrace, false);
                Debug.LogException(e);
            }
            finally
            {
                ChatSessionState.SetActive(false);
                ChatConfigStore.ResetTestHooks();
                ChatConfigStore.ResetDataRootForTest();
                ChatBackgroundStore.ResetTestHooks();
                ChatBackgroundStore.ResetDataRootForTest();
                ChatBackgroundPicker.ResetTestHooks();
                AiLabelStore.ResetTestHooks();
                AiLabelStore.ClearFilePathForTest();
                SettingsStore.ResetTestHooks();
                StoryTransition.ClearHooksForTest();
                CleanupStoryTransitions();
                PetModeGuard.Exit(PetModeGuardKind.Chat);
                PetModeGuard.Exit(PetModeGuardKind.Story);
                PetModeGuard.ClearPendingForTest();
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

            var jsonPath = Path.Combine(outDir, "d1-chat-selftest.json");
            File.WriteAllText(jsonPath, JsonUtility.ToJson(Report, true), new UTF8Encoding(false));
            Debug.Log("CI_D1_RESULT ok=" + (Report.failed == 0)
                + " total=" + Report.total
                + " passed=" + Report.passed
                + " failed=" + Report.failed
                + " json=" + jsonPath);
            if (Report.failed > 0)
            {
                foreach (var item in Report.cases)
                {
                    if (item.pass) continue;
                    Debug.LogError("CI_D1_FAIL " + item.name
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
            StoreCases(report, workDir);
            PromptCases(report, workDir);
            AvatarStoreCases(report, workDir);
            BackgroundStoreCases(report, workDir);
        }

        private static void BackgroundStoreCases(TestReport report, string workDir)
        {
            var root = Path.Combine(workDir, "bg-store", "chat");
            DeleteTree(Path.GetDirectoryName(root));
            ChatConfigStore.SetDataRootForTest(root);
            ChatBackgroundStore.ResetDataRootForTest();
            ChatBackgroundStore.ResetTestHooks();
            var settingsPath = Path.Combine(workDir, "bg-store", "settings.json");
            Directory.CreateDirectory(Path.GetDirectoryName(settingsPath));
            SettingsStore.SetFilePathForTest(settingsPath);
            SettingsStore.ResetToDefaults();
            SettingsStore.Save();
            var settingsBefore = File.ReadAllText(settingsPath);

            Check(report, "bg.preset.normalize", true,
                ChatBackgroundStore.NormalizeActivePreset("custom") == "custom"
                && ChatBackgroundStore.NormalizeActivePreset("day") == "day"
                && ChatBackgroundStore.NormalizeActivePreset("warm") == "day"
                && ChatBackgroundStore.NormalizeActivePreset("bogus") == "default"
                && ChatBackgroundStore.NormalizeBasePreset("custom") == "default"
                && ChatBackgroundStore.NormalizeBasePreset("warm") == "day"
                && ChatBackgroundStore.IsBasePreset("gradient") && !ChatBackgroundStore.IsBasePreset("custom"));

            var largePath = Path.Combine(workDir, "bg-large.png");
            var smallPath = Path.Combine(workDir, "bg-small.png");
            var badPath = Path.Combine(workDir, "bg-bad.txt");
            WriteRectPng(largePath, 2560, 1600, new Color32(30, 190, 120, 255));
            WriteRectPng(smallPath, 96, 64, new Color32(50, 90, 220, 255));
            File.WriteAllText(badPath, "not an image", new UTF8Encoding(false));

            var first = ChatBackgroundStore.SaveFromFile("bg-a", largePath);
            Check(report, "bg.store.save", ChatBackgroundSaveResult.Ok, first);
            var firstPath = ChatBackgroundStore.GetImagePath("bg-a");
            Check(report, "bg.store.files", true,
                ChatBackgroundStore.HasCustom("bg-a")
                && File.Exists(firstPath)
                && firstPath.StartsWith(Path.GetFullPath(Path.Combine(root, "backgrounds")),
                    StringComparison.OrdinalIgnoreCase)
                && File.Exists(ChatBackgroundStore.MetadataPath)
                && File.Exists(ChatBackgroundStore.MetadataPath + ".bak")
                && !File.Exists(ChatBackgroundStore.MetadataPath + ".tmp")
                && !File.Exists(firstPath + ".tmp")
                && !File.Exists(firstPath + ".old"));
            var firstBytes = File.ReadAllBytes(firstPath);
            Check(report, "bg.store.jpeg", true,
                firstBytes.Length > 2 && firstBytes[0] == 0xFF && firstBytes[1] == 0xD8);
            Texture2D tex;
            ChatBackgroundLoadStatus loadStatus;
            var loaded = ChatBackgroundStore.TryLoadTexture("bg-a", out tex, out loadStatus);
            Check(report, "bg.store.load", true, loaded && loadStatus == ChatBackgroundLoadStatus.Ok && tex != null);
            if (tex != null)
            {
                Check(report, "bg.store.max1280", true,
                    tex.width == 1280 && tex.height == 800);
                UnityEngine.Object.DestroyImmediate(tex);
            }
            Check(report, "bg.store.settingsUntouched", settingsBefore, File.ReadAllText(settingsPath));

            var second = ChatBackgroundStore.SaveFromFile("bg-a", smallPath);
            var secondPath = ChatBackgroundStore.GetImagePath("bg-a");
            Check(report, "bg.store.replace", true,
                second == ChatBackgroundSaveResult.Ok && secondPath != firstPath
                && File.Exists(secondPath) && !File.Exists(firstPath));
            var loadedSmall = ChatBackgroundStore.TryLoadTexture("bg-a", out tex, out loadStatus);
            Check(report, "bg.store.smallKeepsSize", true,
                loadedSmall && tex != null && tex.width == 96 && tex.height == 64);
            if (tex != null) UnityEngine.Object.DestroyImmediate(tex);

            var saveB = ChatBackgroundStore.SaveFromFile("bg-b", smallPath);
            var pathB = ChatBackgroundStore.GetImagePath("bg-b");
            Check(report, "bg.store.isolationSave", true,
                saveB == ChatBackgroundSaveResult.Ok && File.Exists(pathB)
                && ChatBackgroundStore.HasCustom("bg-a") && ChatBackgroundStore.HasCustom("bg-b"));
            Check(report, "bg.store.clearOne", true,
                ChatBackgroundStore.Clear("bg-a")
                && !ChatBackgroundStore.HasCustom("bg-a")
                && !File.Exists(secondPath)
                && ChatBackgroundStore.HasCustom("bg-b") && File.Exists(pathB));

            var corruptRes = ChatBackgroundStore.SaveFromFile("bg-b", badPath);
            Check(report, "bg.store.corruptRejected", ChatBackgroundSaveResult.DecodeFailed, corruptRes);
            Check(report, "bg.store.corruptKeeps", pathB, ChatBackgroundStore.GetImagePath("bg-b"));
            var missingRes = ChatBackgroundStore.SaveFromFile("bg-b",
                Path.Combine(workDir, "bg-missing.png"));
            Check(report, "bg.store.missingSource", ChatBackgroundSaveResult.SourceMissing, missingRes);
            Check(report, "bg.store.missingKeeps", pathB, ChatBackgroundStore.GetImagePath("bg-b"));

            ChatBackgroundStore.TestFailStep = step => step == "writeTmp";
            var failed = ChatBackgroundStore.SaveFromFile("bg-b", largePath);
            ChatBackgroundStore.TestFailStep = null;
            Check(report, "bg.store.atomicFail", ChatBackgroundSaveResult.SaveFailed, failed);
            Check(report, "bg.store.atomicKeepsOld", true,
                ChatBackgroundStore.GetImagePath("bg-b") == pathB && File.Exists(pathB)
                && !Directory.GetFiles(ChatBackgroundStore.DataDir, "*.tmp").Any());
            ChatBackgroundStore.TestFailStep = step => step == "replace" || step == "moveBak" || step == "moveMain";
            var failed2 = ChatBackgroundStore.SaveFromFile("bg-b", largePath);
            ChatBackgroundStore.TestFailStep = null;
            Check(report, "bg.store.atomicFallbackFail", ChatBackgroundSaveResult.SaveFailed, failed2);
            Check(report, "bg.store.atomicFallbackKeepsOld", true,
                ChatBackgroundStore.GetImagePath("bg-b") == pathB && File.Exists(pathB));

            var metaPath = ChatBackgroundStore.MetadataPath;
            Check(report, "bg.store.metaBackup", true, File.Exists(metaPath + ".bak"));
            File.WriteAllText(metaPath, "{ corrupt", new UTF8Encoding(false));
            var recoveredMeta = ChatBackgroundStore.TryLoadTexture("bg-b", out tex, out loadStatus);
            Check(report, "bg.store.metaRecover", true,
                recoveredMeta && loadStatus == ChatBackgroundLoadStatus.Ok
                && File.ReadAllText(metaPath).Contains("bg-b"));
            if (tex != null) UnityEngine.Object.DestroyImmediate(tex);

            File.WriteAllText(pathB, "corrupted image", new UTF8Encoding(false));
            var recoveredImg = ChatBackgroundStore.TryLoadTexture("bg-b", out tex, out loadStatus);
            Check(report, "bg.store.imageBackupRecover", true, recoveredImg && tex != null);
            if (tex != null) UnityEngine.Object.DestroyImmediate(tex);
            File.WriteAllText(pathB, "corrupted image", new UTF8Encoding(false));
            File.WriteAllText(pathB + ".bak", "corrupted bak", new UTF8Encoding(false));
            var bothBad = ChatBackgroundStore.TryLoadTexture("bg-b", out tex, out loadStatus);
            Check(report, "bg.store.imageCorrupt", true,
                !bothBad && loadStatus == ChatBackgroundLoadStatus.DecodeFailed && tex == null);
            File.Delete(pathB);
            File.Delete(pathB + ".bak");
            var gone = ChatBackgroundStore.TryLoadTexture("bg-b", out tex, out loadStatus);
            Check(report, "bg.store.imageMissing", true,
                !gone && loadStatus == ChatBackgroundLoadStatus.FileMissing && !ChatBackgroundStore.HasCustom("bg-b"));

            var oldCfgPath = ChatConfigStore.ModelConfigPath("bg-old");
            Directory.CreateDirectory(root);
            File.WriteAllText(oldCfgPath,
                "{\"modelId\":\"bg-old\",\"persona\":{\"name\":\"旧模型\"}}", new UTF8Encoding(false));
            var oldCfg = ChatConfigStore.LoadModelConfig("bg-old");
            Check(report, "bg.cfg.oldCompat", true,
                oldCfg.bgPreset == "default" && oldCfg.bgLastPreset == "default"
                && oldCfg.persona.freePrompt == string.Empty && !oldCfg.persona.freePromptEnabled);

            var cfgA = ChatConfigStore.LoadModelConfig("bg-a");
            cfgA.persona.freePrompt = "  自由提示  ";
            cfgA.persona.freePromptEnabled = true;
            cfgA.bgPreset = "custom";
            cfgA.bgLastPreset = "day";
            ChatConfigStore.SaveModelConfig(cfgA);
            var cfgALoaded = ChatConfigStore.LoadModelConfig("bg-a");
            Check(report, "bg.cfg.fieldsPersist", true,
                cfgALoaded.persona.freePrompt == "自由提示" && cfgALoaded.persona.freePromptEnabled
                && cfgALoaded.bgPreset == "custom" && cfgALoaded.bgLastPreset == "day");
            var cfgB = ChatConfigStore.LoadModelConfig("bg-b");
            cfgB.bgPreset = "dark";
            cfgB.bgLastPreset = "dark";
            cfgB.persona.freePrompt = "B 的提示";
            cfgB.persona.freePromptEnabled = true;
            ChatConfigStore.SaveModelConfig(cfgB);
            Check(report, "bg.cfg.isolation", true,
                ChatConfigStore.LoadModelConfig("bg-b").bgPreset == "dark"
                && ChatConfigStore.LoadModelConfig("bg-b").persona.freePrompt == "B 的提示"
                && ChatConfigStore.LoadModelConfig("bg-a").bgPreset == "custom"
                && ChatConfigStore.LoadModelConfig("bg-a").persona.freePrompt == "自由提示");
            var badCfg = ChatConfigStore.LoadModelConfig("bg-a");
            badCfg.bgPreset = "weird";
            badCfg.bgLastPreset = "custom";
            badCfg.persona.freePrompt = new string('x', ChatConfigStore.MaxFreePromptLength + 50);
            ChatConfigStore.SaveModelConfig(badCfg);
            var clamped = ChatConfigStore.LoadModelConfig("bg-a");
            Check(report, "bg.cfg.normalizeAndClamp", true,
                clamped.bgPreset == "default" && clamped.bgLastPreset == "default"
                && clamped.persona.freePrompt.Length == ChatConfigStore.MaxFreePromptLength);

            ChatConfigStore.SaveHistory("bg-a", new List<ChatMessage>
            {
                new ChatMessage("user", "导出测试"),
                new ChatMessage("assistant", "导出回复")
            });
            var exportJson = ChatRecordTransfer.BuildExportJson("bg-a", "BG");
            Check(report, "bg.export.noBackgroundOrFreePrompt", true,
                exportJson.Contains("导出测试") && exportJson.Contains("导出回复")
                && !exportJson.Contains("background") && !exportJson.Contains("freePrompt")
                && !exportJson.Contains("bgPreset") && !exportJson.Contains(".jpg")
                && !exportJson.Contains("聊天背景"));
            Check(report, "bg.settingsUntouchedFinal", settingsBefore, File.ReadAllText(settingsPath));
            ChatBackgroundStore.ResetTestHooks();
        }

        private static void AvatarStoreCases(TestReport report, string workDir)
        {
            var root = Path.Combine(workDir, "avatar-store");
            if (Directory.Exists(root)) Directory.Delete(root, true);
            ChatConfigStore.SetDataRootForTest(root);
            var settingsPath = Path.Combine(workDir, "avatar-settings.json");
            SettingsStore.SetFilePathForTest(settingsPath);
            SettingsStore.ResetToDefaults();
            SettingsStore.Save();
            var settingsBefore = File.ReadAllText(settingsPath);
            AvatarStore.ClearCache();

            Check(report, "avatar.store.keys", true,
                AvatarStore.KeyForCharacter("model-a") == "char:model-a"
                && AvatarStore.UserKey == "user"
                && AvatarStore.IsValidKey("char:model-a") && AvatarStore.IsValidKey("user")
                && !AvatarStore.IsValidKey("") && !AvatarStore.IsValidKey("char:"));
            Sprite sprite;
            Check(report, "avatar.store.default", true,
                !AvatarStore.HasCustom(AvatarStore.UserKey)
                && !AvatarStore.TryLoadSprite(AvatarStore.UserKey, out sprite));

            var redPath = Path.Combine(workDir, "avatar-red.png");
            var bluePath = Path.Combine(workDir, "avatar-blue.png");
            var greenPath = Path.Combine(workDir, "avatar-green.png");
            var cropPath = Path.Combine(workDir, "avatar-crop.png");
            WriteSolidPng(redPath, 24, new Color32(230, 40, 40, 255));
            WriteSolidPng(bluePath, 20, new Color32(40, 80, 230, 255));
            WriteSolidPng(greenPath, 24, new Color32(40, 200, 80, 255));
            WriteCenterCropPng(cropPath);

            var keyA = AvatarStore.KeyForCharacter("model-a");
            var keyB = AvatarStore.KeyForCharacter("model-b");
            var saveA = AvatarStore.SaveFromFile(keyA, redPath);
            Check(report, "avatar.store.saveChar", AvatarSaveResult.Ok, saveA);
            Check(report, "avatar.store.metadataFile", true,
                File.Exists(Path.Combine(root, "avatars", "avatars.json"))
                && File.ReadAllText(Path.Combine(root, "avatars", "avatars.json")).Contains("char:model-a"));
            Check(report, "avatar.store.noTmp", false,
                File.Exists(AvatarStore.MetadataPath + ".tmp"));
            Check(report, "avatar.store.hasCustom", true,
                AvatarStore.HasCustom(keyA) && File.Exists(AvatarStore.GetImagePath(keyA)));
            Check(report, "avatar.store.loadChar", true,
                AvatarStore.TryLoadSprite(keyA, out sprite) && sprite != null
                && sprite.texture != null && sprite.texture.width == AvatarStore.ImageSize
                && sprite.texture.height == AvatarStore.ImageSize);
            if (sprite != null && sprite.texture != null)
            {
                var center = sprite.texture.GetPixel(sprite.texture.width / 2, sprite.texture.height / 2);
                var corner = sprite.texture.GetPixel(0, 0);
                Check(report, "avatar.store.circularDisplay", true,
                    center.a > 0.8f && corner.a < 0.05f);
                Check(report, "avatar.store.saveColor", true,
                    center.r > 0.7f && center.g < 0.35f && center.b < 0.35f);
            }
            else
            {
                Check(report, "avatar.store.circularDisplay", true, false);
                Check(report, "avatar.store.saveColor", true, false);
            }
            Check(report, "avatar.store.settingsUntouched", settingsBefore, File.ReadAllText(settingsPath));

            Check(report, "avatar.store.saveUser", AvatarSaveResult.Ok,
                AvatarStore.SaveFromFile(AvatarStore.UserKey, greenPath));
            Check(report, "avatar.store.saveCharB", AvatarSaveResult.Ok,
                AvatarStore.SaveFromFile(keyB, bluePath));
            Check(report, "avatar.store.isolationKeys", true,
                AvatarStore.HasCustom(keyA) && AvatarStore.HasCustom(keyB)
                && AvatarStore.HasCustom(AvatarStore.UserKey));
            Sprite spriteA, spriteB, spriteUser;
            var loadedA = AvatarStore.TryLoadSprite(keyA, out spriteA);
            var loadedB = AvatarStore.TryLoadSprite(keyB, out spriteB);
            var loadedUser = AvatarStore.TryLoadSprite(AvatarStore.UserKey, out spriteUser);
            Check(report, "avatar.store.isolationColors", true,
                loadedA && loadedB && loadedUser
                && ColorDistance32(CenterColor(spriteA), new Color32(230, 40, 40, 255)) < 0.1f
                && ColorDistance32(CenterColor(spriteB), new Color32(40, 80, 230, 255)) < 0.1f
                && ColorDistance32(CenterColor(spriteUser), new Color32(40, 200, 80, 255)) < 0.1f);

            var cropKey = AvatarStore.KeyForCharacter("crop-model");
            Check(report, "avatar.store.centerCropSave", AvatarSaveResult.Ok,
                AvatarStore.SaveFromFile(cropKey, cropPath));
            Sprite cropSprite;
            var cropLoaded = AvatarStore.TryLoadSprite(cropKey, out cropSprite);
            var cropCenter = cropLoaded ? CenterColor(cropSprite) : new Color32(0, 0, 0, 0);
            Check(report, "avatar.store.centerCrop", true,
                cropLoaded && cropSprite.texture.width == AvatarStore.ImageSize
                && cropCenter.g > 140 && cropCenter.r < 90 && cropCenter.b < 90);

            var oldPathA = AvatarStore.GetImagePath(keyA);
            AvatarStore.InvalidateKey(keyA);
            Check(report, "avatar.store.clearOne", true,
                AvatarStore.ClearImage(keyA) && !AvatarStore.HasCustom(keyA)
                && !File.Exists(oldPathA)
                && AvatarStore.HasCustom(keyB) && AvatarStore.HasCustom(AvatarStore.UserKey)
                && !AvatarStore.TryLoadSprite(keyA, out sprite));
            Check(report, "avatar.store.clearKeepsOthers", true,
                AvatarStore.TryLoadSprite(keyB, out spriteB)
                && ColorDistance32(CenterColor(spriteB), new Color32(40, 80, 230, 255)) < 0.1f);

            var corruptSource = Path.Combine(workDir, "avatar-corrupt.png");
            File.WriteAllText(corruptSource, "not an image", new UTF8Encoding(false));
            var colorBeforeCorrupt = AvatarStore.GetImagePath(keyB);
            Check(report, "avatar.store.corruptSourceRejected", AvatarSaveResult.DecodeFailed,
                AvatarStore.SaveFromFile(keyB, corruptSource));
            Check(report, "avatar.store.corruptSourceKeeps", colorBeforeCorrupt,
                AvatarStore.GetImagePath(keyB));
            Check(report, "avatar.store.missingSource", AvatarSaveResult.SourceMissing,
                AvatarStore.SaveFromFile(keyB, Path.Combine(workDir, "avatar-missing.png")));

            var storedB = AvatarStore.GetImagePath(keyB);
            File.WriteAllText(storedB, "corrupted stored image", new UTF8Encoding(false));
            AvatarStore.ClearCache();
            Sprite broken;
            Check(report, "avatar.store.corruptImageFallback", true,
                AvatarStore.HasCustom(keyB) && !AvatarStore.TryLoadSprite(keyB, out broken));
            Check(report, "avatar.store.corruptImageRepair", AvatarSaveResult.Ok,
                AvatarStore.SaveFromFile(keyB, bluePath));
            Check(report, "avatar.store.corruptImageRepairedLoad", true,
                AvatarStore.TryLoadSprite(keyB, out spriteB)
                && ColorDistance32(CenterColor(spriteB), new Color32(40, 80, 230, 255)) < 0.1f);

            var metadataBackup = AvatarStore.MetadataPath + ".bak";
            Check(report, "avatar.store.metadataBackup", true, File.Exists(metadataBackup));
            File.WriteAllText(AvatarStore.MetadataPath, "{ broken", new UTF8Encoding(false));
            AvatarStore.ClearCache();
            Check(report, "avatar.store.corruptMetadataRecover", true,
                AvatarStore.HasCustom(AvatarStore.UserKey)
                && AvatarStore.TryLoadSprite(AvatarStore.UserKey, out spriteUser));
            File.WriteAllText(AvatarStore.MetadataPath, "{ broken", new UTF8Encoding(false));
            File.WriteAllText(metadataBackup, "{ broken too", new UTF8Encoding(false));
            AvatarStore.ClearCache();
            Check(report, "avatar.store.corruptMetadataTolerant", true,
                !AvatarStore.HasCustom(AvatarStore.UserKey)
                && !AvatarStore.TryLoadSprite(AvatarStore.UserKey, out spriteUser));
            Check(report, "avatar.store.corruptMetadataRewrite", AvatarSaveResult.Ok,
                AvatarStore.SaveFromFile(AvatarStore.UserKey, greenPath));

            var weirdKey = AvatarStore.KeyForCharacter("../A/B:C\\D");
            var weirdFile = AvatarStore.FileNameForKey(weirdKey);
            Check(report, "avatar.store.d2KeysAndSafeFile", true,
                weirdFile.Length > 0 && weirdFile.IndexOf('/') < 0 && weirdFile.IndexOf('\\') < 0
                && weirdFile.IndexOf("..", StringComparison.Ordinal) < 0);
            Check(report, "avatar.store.d2WeirdKeySave", AvatarSaveResult.Ok,
                AvatarStore.SaveFromFile(weirdKey, redPath));
            Check(report, "avatar.store.d2WeirdKeyHasCustom", true, AvatarStore.HasCustom(weirdKey));

            // 清除所有头像后元数据文件也应被清理，且 settings.json 不变
            foreach (var key in new[] { keyB, keyA, cropKey, AvatarStore.UserKey, weirdKey })
            {
                AvatarStore.ClearImage(key);
            }
            AvatarStore.ClearCache();
            Check(report, "avatar.store.clearAllMetadataGone", true,
                !File.Exists(AvatarStore.MetadataPath) && !File.Exists(metadataBackup)
                && !File.Exists(AvatarStore.MetadataPath + ".tmp"));
            Check(report, "avatar.store.settingsUntouchedFinal", settingsBefore, File.ReadAllText(settingsPath));
            ChatConfigStore.SetDataRootForTest(Path.Combine(workDir, "store", "chat"));
        }

        private static void StoreCases(TestReport report, string workDir)
        {
            var root = Path.Combine(workDir, "store", "chat");
            DeleteTree(Path.GetDirectoryName(root));
            ChatConfigStore.SetDataRootForTest(root);
            ChatConfigStore.ResetTestHooks();
            var settingsPath = Path.Combine(workDir, "store", "settings.json");
            Directory.CreateDirectory(Path.GetDirectoryName(settingsPath));
            SettingsStore.SetFilePathForTest(settingsPath);
            SettingsStore.ResetToDefaults();
            SettingsStore.Save();
            var settingsBefore = File.ReadAllText(settingsPath);

            var llm = ChatConfigStore.LoadLlm();
            Check(report, "store.llm.default", "||", llm.baseUrl + "|" + llm.apiKey + "|" + llm.model);
            llm.baseUrl = "  https://api.example.com/v1/  ";
            llm.apiKey = "  sk-secret-123  ";
            llm.model = "  deepseek-chat  ";
            ChatConfigStore.SaveLlm(llm);
            Check(report, "store.llm.file", true, File.Exists(Path.Combine(root, "llm.json")));
            Check(report, "store.llm.noTmp", false, File.Exists(Path.Combine(root, "llm.json.tmp")));
            var loaded = ChatConfigStore.LoadLlm();
            Check(report, "store.llm.baseTrim", "https://api.example.com/v1", loaded.baseUrl);
            Check(report, "store.llm.modelTrim", "deepseek-chat", loaded.model);
            Check(report, "store.llm.keyTrim", "sk-secret-123", loaded.apiKey);
            Check(report, "store.llm.settingsUntouched", settingsBefore, File.ReadAllText(settingsPath));

            ChatConfigStore.ClearApiKey();
            var cleared = ChatConfigStore.LoadLlm();
            Check(report, "store.llm.keyCleared", "", cleared.apiKey);
            Check(report, "store.llm.keyClearedPersist", "", ChatConfigStore.LoadLlm().apiKey);
            Check(report, "store.llm.clearKeepsBase", "https://api.example.com/v1", cleared.baseUrl);
            Check(report, "store.llm.clearKeepsModel", "deepseek-chat", cleared.model);
            Check(report, "store.llm.keyClearedNoResidue", true,
                !AnyFileContains(root, "llm.json", "sk-secret-123")
                && !File.Exists(ChatConfigStore.LlmPath + ".tmp")
                && !File.Exists(ChatConfigStore.LlmPath + ".recover-old"));
            Check(report, "store.llm.keyClearedBakNoKey", true,
                !File.Exists(ChatConfigStore.LlmPath + ".bak")
                || !File.ReadAllText(ChatConfigStore.LlmPath + ".bak").Contains("sk-secret-123"));
            File.WriteAllText(ChatConfigStore.LlmPath, "{ corrupt", new UTF8Encoding(false));
            var afterClearCorrupt = ChatConfigStore.LoadLlm();
            Check(report, "store.llm.keyClearedCorruptLoad", true,
                afterClearCorrupt.apiKey == string.Empty
                && afterClearCorrupt.baseUrl == "https://api.example.com/v1"
                && !AnyFileContains(root, "llm.json", "sk-secret-123"));

            var cfg = ChatConfigStore.LoadModelConfig("m1");
            Check(report, "store.cfg.defaults", true,
                cfg.exprControl && Mathf.Abs(cfg.splitRatio - 0.48f) < 0.001f);
            cfg.persona.name = "  薇薇安  ";
            cfg.persona.desc = "  温柔  ";
            cfg.persona.style = "  轻声  ";
            cfg.persona.greeting = "  你来啦  ";
            cfg.splitRatio = 0.33f;
            ChatConfigStore.SaveModelConfig(cfg);
            var cfg1 = ChatConfigStore.LoadModelConfig("m1");
            Check(report, "store.cfg.personaTrim", "薇薇安|温柔|轻声|你来啦",
                cfg1.persona.name + "|" + cfg1.persona.desc + "|" + cfg1.persona.style + "|" + cfg1.persona.greeting);
            Check(report, "store.cfg.ratio", 0.33f, cfg1.splitRatio);
            var cfg2 = ChatConfigStore.LoadModelConfig("m2");
            Check(report, "store.cfg.isolation", "|True|0.48",
                cfg2.persona.name + "|" + cfg2.exprControl + "|" + cfg2.splitRatio.ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
            ChatConfigStore.SaveSplitRatio("m1", 0.99f);
            Check(report, "store.cfg.ratioClampHigh", ChatConfigStore.MaxSplitRatio,
                ChatConfigStore.LoadModelConfig("m1").splitRatio);
            ChatConfigStore.SaveSplitRatio("m1", 0.01f);
            Check(report, "store.cfg.ratioClampLow", ChatConfigStore.MinSplitRatio,
                ChatConfigStore.LoadModelConfig("m1").splitRatio);
            Check(report, "store.cfg.ratioNaN", ChatConfigStore.DefaultSplitRatio,
                ChatConfigStore.ClampSplitRatio(float.NaN));
            var pathM1 = ChatConfigStore.ModelConfigPath("m1");
            var pathM2 = ChatConfigStore.ModelConfigPath("m2");
            Check(report, "store.cfg.keyIsolation", false, pathM1 == pathM2);

            var many = new List<ChatMessage>();
            for (var i = 0; i < 250; i++)
            {
                many.Add(new ChatMessage(i % 2 == 0 ? "user" : "assistant", "m" + i));
            }

            ChatConfigStore.SaveHistory("m1", many);
            var hist = ChatConfigStore.LoadHistory("m1");
            Check(report, "store.hist.cap200", 200, hist.Count);
            Check(report, "store.hist.keepLatest", "m249", hist[hist.Count - 1].content);
            Check(report, "store.hist.firstKept", "m50", hist[0].content);
            Check(report, "store.hist.fileExists", true,
                File.Exists(ChatConfigStore.HistoryPath("m1")));
            Check(report, "store.hist.isolation", 0, ChatConfigStore.LoadHistory("m2").Count);
            Check(report, "store.hist.settingsUntouched", settingsBefore, File.ReadAllText(settingsPath));

            var dirty = new List<ChatMessage>
            {
                new ChatMessage("system", "should drop"),
                new ChatMessage("tool", "drop"),
                null,
                new ChatMessage("user", "保留"),
                new ChatMessage("assistant", null)
            };
            var normalized = ChatConfigStore.NormalizeHistory(dirty);
            Check(report, "store.hist.normalize", 2, normalized.Count);
            Check(report, "store.hist.normalizeFirst", "user|保留",
                normalized[0].role + "|" + normalized[0].content);
            Check(report, "store.hist.normalizeNullContent", "", normalized[1].content);

            ChatConfigStore.ClearHistory("m1");
            Check(report, "store.hist.clear", 0, ChatConfigStore.LoadHistory("m1").Count);
            Check(report, "store.hist.clearFile", true,
                File.Exists(ChatConfigStore.HistoryPath("m1")));
            var histPathAfterClear = ChatConfigStore.HistoryPath("m1");
            Check(report, "store.hist.clearNoOldResidue", true,
                !AnyFileContains(root, Path.GetFileName(histPathAfterClear), "m249")
                && !File.Exists(histPathAfterClear + ".tmp")
                && !File.Exists(histPathAfterClear + ".recover-old"));
            File.WriteAllText(histPathAfterClear, "{ corrupt", new UTF8Encoding(false));
            Check(report, "store.hist.clearCorruptLoadEmpty", 0,
                ChatConfigStore.LoadHistory("m1").Count);
            Check(report, "store.cfg.personaSurvivesHistClear", "薇薇安",
                ChatConfigStore.LoadModelConfig("m1").persona.name);

            var tolerantPath = ChatConfigStore.ModelConfigPath("m3");
            Directory.CreateDirectory(root);
            File.WriteAllText(tolerantPath, "{\"modelId\":\"m3\",\"persona\":{\"name\":\" 甲 \"}}",
                new UTF8Encoding(false));
            var tolerant = ChatConfigStore.LoadModelConfig("m3");
            Check(report, "store.cfg.tolerantDefaults", true,
                tolerant.exprControl && Mathf.Abs(tolerant.splitRatio - 0.48f) < 0.001f);
            Check(report, "store.cfg.tolerantName", "甲", tolerant.persona.name);

            var badPath = ChatConfigStore.ModelConfigPath("m4");
            File.WriteAllText(badPath, "{ not json", new UTF8Encoding(false));
            var bad = ChatConfigStore.LoadModelConfig("m4");
            Check(report, "store.cfg.corruptSafe", "m4|True", bad.modelId + "|" + bad.exprControl);

            // 备份恢复：第二次写生成 .bak，主文件损坏后从备份读回
            ChatConfigStore.SaveLlm(new LlmConfig
            {
                baseUrl = "http://first.local/v1", apiKey = "k1", model = "first"
            });
            ChatConfigStore.SaveLlm(new LlmConfig
            {
                baseUrl = "http://second.local/v1", apiKey = "k2", model = "second"
            });
            Check(report, "store.backup.exists", true, File.Exists(ChatConfigStore.LlmPath + ".bak"));
            Check(report, "store.backup.llmNoPreviousKey", false,
                File.ReadAllText(ChatConfigStore.LlmPath + ".bak").Contains("k1")
                || File.ReadAllText(ChatConfigStore.LlmPath + ".bak").Contains("\"k1\""));
            File.WriteAllText(ChatConfigStore.LlmPath, "{ corrupt", new UTF8Encoding(false));
            var recovered = ChatConfigStore.LoadLlm();
            Check(report, "store.backup.recover", "http://second.local/v1", recovered.baseUrl);
            Check(report, "store.backup.recoverKeyLatest", "k2", recovered.apiKey);
            Check(report, "store.backup.repairMain", true,
                File.Exists(ChatConfigStore.LlmPath)
                && !File.ReadAllText(ChatConfigStore.LlmPath).StartsWith("{ corrupt", StringComparison.Ordinal));

            ChatConfigStore.SetDataRootForTest(Path.Combine(workDir, "store", "atomic"));
            ChatConfigStore.SaveLlm(new LlmConfig { baseUrl = "http://old.local/v1", model = "old" });
            ChatConfigStore.TestFailStep = step => step == "writeTmp";
            ChatConfigStore.SaveLlm(new LlmConfig { baseUrl = "http://new.local/v1", model = "new" });
            ChatConfigStore.TestFailStep = null;
            Check(report, "store.atomic.failKeepsOld", "http://old.local/v1", ChatConfigStore.LoadLlm().baseUrl);
            Check(report, "store.atomic.noTmp", false, File.Exists(ChatConfigStore.LlmPath + ".tmp"));

            // 清除密钥走原子写/回退失败路径时也不保留旧 Key
            var clearRoot = Path.Combine(workDir, "store", "clear-fallback");
            ChatConfigStore.SetDataRootForTest(clearRoot);
            ChatConfigStore.ResetTestHooks();
            var clearPath = ChatConfigStore.LlmPath;
            ChatConfigStore.SaveLlm(new LlmConfig { baseUrl = "http://clear.local/v1", apiKey = "sk-clear-1", model = "m" });
            ChatConfigStore.TestFailStep = step => step == "replace";
            ChatConfigStore.ClearApiKey();
            ChatConfigStore.TestFailStep = null;
            Check(report, "store.clear.replaceFallback", true,
                ChatConfigStore.LoadLlm().apiKey == string.Empty
                && !AnyFileContains(clearRoot, "llm.json", "sk-clear-1")
                && !File.Exists(clearPath + ".tmp"));

            ChatConfigStore.SaveLlm(new LlmConfig { baseUrl = "http://clear.local/v1", apiKey = "sk-clear-2", model = "m" });
            ChatConfigStore.TestFailStep = step => step == "writeTmp";
            ChatConfigStore.ClearApiKey();
            ChatConfigStore.TestFailStep = null;
            Check(report, "store.clear.writeTmpFallback", true,
                ChatConfigStore.LoadLlm().apiKey == string.Empty
                && !AnyFileContains(clearRoot, "llm.json", "sk-clear-2")
                && !File.Exists(clearPath + ".tmp"));

            ChatConfigStore.SaveLlm(new LlmConfig { baseUrl = "http://clear.local/v1", apiKey = "sk-clear-3", model = "m" });
            ChatConfigStore.TestFailStep = step => step == "replace" || step == "moveMain" || step == "rollback";
            ChatConfigStore.ClearApiKey();
            ChatConfigStore.TestFailStep = null;
            Check(report, "store.clear.rollbackFailSafe", true,
                ChatConfigStore.LoadLlm().apiKey == string.Empty
                && !AnyFileContains(clearRoot, "llm.json", "sk-clear-3")
                && !File.Exists(clearPath + ".tmp")
                && !File.Exists(clearPath + ".recover-old"));

            // 旧版本留下的 .bak/.tmp/.recover-old 残留带 Key：清除后全部无 Key
            ChatConfigStore.SaveLlm(new LlmConfig { baseUrl = "http://clear.local/v1", apiKey = "sk-clear-4", model = "m" });
            File.WriteAllText(clearPath + ".tmp", "{\"apiKey\":\"sk-clear-4\"}", new UTF8Encoding(false));
            File.WriteAllText(clearPath + ".recover-old", "{\"apiKey\":\"sk-clear-4\"}", new UTF8Encoding(false));
            File.WriteAllText(clearPath + ".bak", "{\"apiKey\":\"sk-clear-4\"}", new UTF8Encoding(false));
            ChatConfigStore.ClearApiKey();
            Check(report, "store.clear.residualFilesScrubbed", true,
                ChatConfigStore.LoadLlm().apiKey == string.Empty
                && !AnyFileContains(clearRoot, "llm.json", "sk-clear-4")
                && !File.Exists(clearPath + ".tmp")
                && !File.Exists(clearPath + ".recover-old"));

            // 清除前主文件损坏：仍能从备份读到并清除旧 Key，之后损坏加载为空
            ChatConfigStore.SaveLlm(new LlmConfig { baseUrl = "http://clear.local/v1", apiKey = "sk-clear-5", model = "m" });
            File.WriteAllText(clearPath, "{ corrupt", new UTF8Encoding(false));
            ChatConfigStore.ClearApiKey();
            File.WriteAllText(clearPath, "{ corrupt", new UTF8Encoding(false));
            var clearedFromCorrupt = ChatConfigStore.LoadLlm();
            Check(report, "store.clear.corruptBeforeAfter", true,
                clearedFromCorrupt.apiKey == string.Empty
                && !AnyFileContains(clearRoot, "llm.json", "sk-clear-5"));
            ChatConfigStore.TestFailStep = null;

            // 错误脱敏统一入口
            Check(report, "store.scrub.secret", "key=*** ok", LlmClient.ScrubSecret("key=sk-abc ok", "sk-abc"));
            Check(report, "store.scrub.emptyKey", "unchanged", LlmClient.ScrubSecret("unchanged", ""));
            Check(report, "store.compose.mixed", "big胆",
                ChatPanel.ComposeInputText("big", 3, "胆"));
            Check(report, "store.compose.emptyField", "big胆",
                ChatPanel.ComposeInputText("", 0, "big胆"));
            Check(report, "store.compose.alreadyInText", "big胆",
                ChatPanel.ComposeInputText("big胆", 3, "胆"));
            Check(report, "store.compose.alreadyAtEnd", "big胆",
                ChatPanel.ComposeInputText("big胆", 4, "胆"));
            Check(report, "store.compose.middle", "a胆bc",
                ChatPanel.ComposeInputText("abc", 1, "胆"));

            ChartKeyCases(report);
        }

        private static void ChartKeyCases(TestReport report)
        {
            var a = ChatConfigStore.ModelKey("模型/甲");
            var b = ChatConfigStore.ModelKey("模型/乙");
            Check(report, "store.key.distinct", false, a == b);
            Check(report, "store.key.empty", "default", ChatConfigStore.ModelKey(""));
            Check(report, "store.key.noSlash", -1, a.IndexOf('/'));
            Check(report, "store.key.stable", a, ChatConfigStore.ModelKey("模型/甲"));
        }

        private static void PromptCases(TestReport report, string workDir)
        {
            var root = Path.Combine(workDir, "prompt-chat");
            ChatConfigStore.SetDataRootForTest(root);
            AiLabelStore.SetFilePathForTest(Path.Combine(root, "ai-labels.json"));
            AiLabelStore.ResetTestHooks();
            AiLabelStore.SetLabel("m1", AiLabelKind.Expression, "脸红", "害羞");
            AiLabelStore.SetLabel("m1", AiLabelKind.Action, "挥手", "拜拜");

            var presets = new List<CustomPreset>
            {
                new CustomPreset { modelId = "m1", name = "开心预设", idleEnabled = false },
                new CustomPreset { modelId = "m1", name = "待机预设", idleEnabled = true },
                new CustomPreset { modelId = "m1", name = "开心预设", idleEnabled = true },
                new CustomPreset { modelId = "m2", name = "别的模型" },
                new CustomPreset { modelId = "m1", name = "  " }
            };
            var input = new ChatPromptInput
            {
                Persona = new ChatPersona { name = "薇薇安", desc = "温柔", style = "轻声" },
                ModelId = "m1",
                FallbackName = "D1A",
                ExprControl = true,
                ExpressionNames = new[] { "脸红", "smile01", "水印" },
                ActionNames = new[] { "挥手" },
                Presets = presets
            };
            var expected = "你是\"薇薇安\"。温柔\n"
                + "说话风格：轻声\n"
                + "规则：\n"
                + "1. 用中文回复，日常口语，每次 1~2 句（最多 3 句），不要列表/标题/代码块。\n"
                + "2. 可以用〔动作〕表达情绪，只能从这些里选：害羞、拜拜。也可以用〔预设:名字〕播放预设，只能从这些里选：开心预设、待机预设。括号里不要写别的东西。\n"
                + "3. 不要复述用户的话，不要解释自己是 AI。";
            Check(report, "prompt.exact", expected, PromptBuilder.BuildSystemPrompt(input));

            var freeInput = new ChatPromptInput
            {
                Persona = new ChatPersona { name = "薇薇安", desc = "温柔", style = "轻声" },
                ModelId = "m1",
                FallbackName = "D1A",
                ExprControl = true,
                ExpressionNames = new[] { "脸红" },
                ActionNames = new[] { "挥手" },
                Presets = presets,
                FreePrompt = "  只按自由设定回复\n第二行  ",
                FreePromptEnabled = true
            };
            var freeText = PromptBuilder.BuildSystemPrompt(freeInput);
            Check(report, "prompt.freeExact", "只按自由设定回复\n第二行", freeText);
            Check(report, "prompt.freeNoAutoParts", true,
                !freeText.Contains("薇薇安") && !freeText.Contains("规则：")
                && !freeText.Contains("害羞") && !freeText.Contains("开心预设")
                && !freeText.Contains("说话风格"));
            freeInput.FreePromptEnabled = false;
            var disabledText = PromptBuilder.BuildSystemPrompt(freeInput);
            Check(report, "prompt.freeDisabledAuto", true,
                disabledText.Contains("你是\"薇薇安\"。温柔")
                && disabledText.Contains("害羞") && disabledText.Contains("开心预设")
                && disabledText.Contains("规则：") && !disabledText.Contains("只按自由设定回复"));
            freeInput.FreePromptEnabled = true;
            freeInput.FreePrompt = "   \n  ";
            var blankText = PromptBuilder.BuildSystemPrompt(freeInput);
            Check(report, "prompt.freeBlankFallback", true,
                blankText.Length > 0 && blankText.Contains("你是\"薇薇安\"")
                && blankText.Contains("规则：") && blankText.Contains("害羞"));
            freeInput.FreePrompt = string.Empty;
            var emptyText = PromptBuilder.BuildSystemPrompt(freeInput);
            Check(report, "prompt.freeEmptyFallback", true,
                emptyText.Contains("你是\"薇薇安\"。温柔") && emptyText.Contains("规则："));
            var personaClone = new ChatPersona
            {
                freePrompt = "自由", freePromptEnabled = true
            }.Clone();
            Check(report, "prompt.personaCloneFreePrompt", true,
                personaClone.freePrompt == "自由" && personaClone.freePromptEnabled);

            input.ExprControl = false;
            Check(report, "prompt.exprOff",
                "你是\"薇薇安\"。温柔\n说话风格：轻声\n规则：\n1. 用中文回复，日常口语，每次 1~2 句（最多 3 句），不要列表/标题/代码块。\n2. 不要写〔动作〕，只说话。\n3. 不要复述用户的话，不要解释自己是 AI。",
                PromptBuilder.BuildSystemPrompt(input));

            input.ExprControl = true;
            input.ExpressionNames = new string[0];
            input.ActionNames = new string[0];
            input.Presets = null;
            Check(report, "prompt.noVocab", true,
                PromptBuilder.BuildSystemPrompt(input).Contains("2. 不要写〔动作〕，只说话。"));
            Check(report, "prompt.watermarkEnglishExcluded", false,
                PromptBuilder.BuildSystemPrompt(new ChatPromptInput
                {
                    Persona = new ChatPersona(),
                    ModelId = "m1",
                    ExprControl = true,
                    ExpressionNames = new[] { "smile01", "水印" },
                    ActionNames = new string[0]
                }).Contains("smile01") || PromptBuilder.BuildSystemPrompt(new ChatPromptInput
                {
                    Persona = new ChatPersona(),
                    ModelId = "m1",
                    ExprControl = true,
                    ExpressionNames = new[] { "smile01", "水印" },
                    ActionNames = new string[0]
                }).Contains("水印"));

            input.Persona = new ChatPersona();
            input.FallbackName = "D1A";
            input.Presets = null;
            var fallbackPrompt = PromptBuilder.BuildSystemPrompt(input);
            Check(report, "prompt.nameFallback", true, fallbackPrompt.StartsWith("你是\"D1A\"\n", StringComparison.Ordinal));
            input.FallbackName = "";
            Check(report, "prompt.nameDefault", true,
                PromptBuilder.BuildSystemPrompt(input).StartsWith("你是\"她\"\n", StringComparison.Ordinal));
            Check(report, "prompt.noDescStyleLines", false,
                fallbackPrompt.Contains("说话风格："));

            var history = new List<ChatMessage>();
            for (var i = 0; i < 60; i++)
            {
                history.Add(new ChatMessage(i % 2 == 0 ? "user" : "assistant", "h" + i));
            }

            history.Insert(0, new ChatMessage("system", "ignored"));
            var messages = PromptBuilder.BuildMessages("SYS", history);
            Check(report, "prompt.messages.total50", 50, messages.Count);
            Check(report, "prompt.messages.firstSystem", "system|SYS", messages[0].role + "|" + messages[0].content);
            Check(report, "prompt.messages.last", "assistant|h59",
                messages[messages.Count - 1].role + "|" + messages[messages.Count - 1].content);
            Check(report, "prompt.messages.startIndex", "assistant|h11", messages[1].role + "|" + messages[1].content);
            var small = PromptBuilder.BuildMessages("SYS", new List<ChatMessage> { new ChatMessage("user", "hi") });
            Check(report, "prompt.messages.small", 2, small.Count);

            Check(report, "prompt.talk.short", 600, PromptBuilder.TalkMsForAiReply("你好", false, 1.5f));
            Check(report, "prompt.talk.ten", 2222, PromptBuilder.TalkMsForAiReply("一二三四五六七八九十", false, 1.5f));
            Check(report, "prompt.talk.punctOnly", 0, PromptBuilder.TalkMsForAiReply("……！？", false, 1.5f));
            Check(report, "prompt.talk.clampMax", 8000, PromptBuilder.TalkMsForAiReply(new string('好', 100), false, 1.5f));
            Check(report, "prompt.talk.fixedShort", 1000, PromptBuilder.TalkMsForAiReply("你好", true, 1f));
            Check(report, "prompt.talk.fixedLong", 1000, PromptBuilder.TalkMsForAiReply(new string('好', 100), true, 1f));
            var emoji = string.Concat(Enumerable.Repeat("😀", 10));
            Check(report, "prompt.talk.codePoint", 2222, PromptBuilder.TalkMsForAiReply(emoji, false, 1.5f));

            var vocab = AiLabelVocab.BuildVocab("m1", new[] { "脸红" }, new[] { "挥手" });
            var parsed = ActionTokenParser.Parse("你好〔害羞〕〔挥手〕〔预设:开心预设〕", vocab);
            Check(report, "prompt.parser.actions", 2, parsed.Matches.Count);
            Check(report, "prompt.parser.presets", 1, parsed.PresetTokens.Count);
            Check(report, "prompt.parser.stripped", "你好", parsed.StrippedText);

            var chatVocab = AiLabelVocab.BuildChatVocab("m1",
                new[] { "伞关闭", "哭", "害羞" }, new[] { "挥手" }, out var chatSkipped);
            Check(report, "prompt.chatVocabIncludesUmbrella", true,
                chatVocab.Any(e => e != null && e.Name == "伞关闭")
                && chatVocab.Any(e => e != null && e.Name == "哭")
                && chatVocab.Any(e => e != null && e.Name == "害羞")
                && chatVocab.Any(e => e != null && e.Name == "挥手")
                && chatSkipped.Count == 0);
            var chatGenericVocab = AiLabelVocab.BuildChatVocab("m-umb",
                new[] { "伞关闭", "水印", "smile01", "哭" }, new string[0], out var chatGenericSkipped);
            Check(report, "prompt.chatVocabGenericSkipped", true,
                chatGenericVocab.Any(e => e != null && e.Name == "伞关闭")
                && chatGenericVocab.Any(e => e != null && e.Name == "哭")
                && !chatGenericVocab.Any(e => e != null && e.Name == "水印")
                && !chatGenericVocab.Any(e => e != null && e.Name == "smile01")
                && chatGenericSkipped.Contains("watermark:水印")
                && chatGenericSkipped.Contains("no-label:smile01")
                && !chatGenericSkipped.Any(s => s.Contains("伞关闭")));
            var chatParsed = ActionTokenParser.Parse("你好〔伞关闭〕〔害羞〕", chatVocab);
            Check(report, "prompt.chatParseRecognizesUmbrella", true,
                chatParsed.Matches.Count == 2
                && chatParsed.Matches.Any(m => m.Entry != null && m.Entry.Name == "伞关闭")
                && chatParsed.Matches.Any(m => m.Entry != null && m.Entry.Name == "害羞")
                && chatParsed.StrippedText == "你好"
                && chatParsed.Unknown.Count == 0);
            var chatPrompt = PromptBuilder.BuildSystemPrompt(new ChatPromptInput
            {
                Persona = new ChatPersona(),
                ModelId = "m-umb",
                ExprControl = true,
                ExpressionNames = new[] { "伞关闭", "哭" },
                ActionNames = new[] { "挥手" }
            });
            Check(report, "prompt.chatPromptIncludesUmbrella", true,
                chatPrompt.Contains("伞关闭") && chatPrompt.Contains("哭")
                && chatPrompt.Contains("挥手"));
        }

        // ------------------------------------------------------------------ HTTP / 服务

        private static void RunHttpCases(TestReport report, string workDir)
        {
            var root = Path.Combine(workDir, "http-chat");
            ChatConfigStore.SetDataRootForTest(root);
            ChatConfigStore.ResetTestHooks();
            AiLabelStore.SetFilePathForTest(Path.Combine(root, "ai-labels.json"));
            AiLabelStore.ResetTestHooks();
            var settingsPath = Path.Combine(workDir, "http-settings.json");
            SettingsStore.SetFilePathForTest(settingsPath);
            SettingsStore.ResetToDefaults();
            SettingsStore.Save();
            var settingsBefore = File.ReadAllText(settingsPath);
            AiLabelStore.SetLabel("svc-model", AiLabelKind.Expression, "脸红", "害羞");
            AiLabelStore.SetLabel("svc-model", AiLabelKind.Action, "挥手", "拜拜");

            using (var server = new MockLlmServer())
            {
                const string key = "sk-http-secret-xyz";
                var client = new LlmClient();
                MockResponse response = null;
                server.Handler = req => response ?? MockResponse.Json("{}");

                // /models data[].id + 去重
                response = MockResponse.Json("{\"data\":[{\"id\":\"m1\"},{\"id\":\"m2\"},{\"id\":\"m1\"}]}");
                var models = client.FetchModelsAsync(server.BaseUrl, "", CancellationToken.None)
                    .GetAwaiter().GetResult();
                var req = server.LastRequest;
                Check(report, "http.models.ok", true, models.Ok);
                Check(report, "http.models.list", "m1,m2", string.Join(",", models.Models));
                Check(report, "http.models.path", "GET /v1/models", req.Method + " " + req.Path);
                Check(report, "http.models.noAuthWithoutKey", false, req.HasHeader("Authorization"));

                // /models models[].name + Authorization
                response = MockResponse.Json("{\"models\":[{\"name\":\"n1\"},{\"name\":\"n2\"},{\"name\":\"n1\"}]}");
                models = client.FetchModelsAsync(server.BaseUrl, key, CancellationToken.None)
                    .GetAwaiter().GetResult();
                req = server.LastRequest;
                Check(report, "http.models.nameList", "n1,n2", string.Join(",", models.Models));
                Check(report, "http.models.auth", "Bearer " + key, req.Header("Authorization"));

                // 无效响应与 HTTP 错误
                response = MockResponse.Text("not json", 200);
                models = client.FetchModelsAsync(server.BaseUrl, key, CancellationToken.None)
                    .GetAwaiter().GetResult();
                Check(report, "http.models.invalidJson", ChatTexts.InvalidResponse, models.Error);

                response = MockResponse.Json("{\"error\":{\"message\":\"boom\"}}", 500);
                models = client.FetchModelsAsync(server.BaseUrl, key, CancellationToken.None)
                    .GetAwaiter().GetResult();
                Check(report, "http.models.500", true,
                    models.Error.StartsWith("HTTP 500: boom", StringComparison.Ordinal)
                    && models.Error.Contains(ChatTexts.ServerErrorHint));

                // /chat/completions 请求体与响应
                response = MockResponse.Json(
                    "{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\" 你好〔害羞〕 \"}}]}");
                var chatMessages = new List<ChatMessage>
                {
                    new ChatMessage("system", "系统\n规则"),
                    new ChatMessage("user", "你好")
                };
                var result = client.ChatAsync(server.BaseUrl, key, "model-x", chatMessages,
                    CancellationToken.None).GetAwaiter().GetResult();
                req = server.LastRequest;
                Check(report, "http.chat.ok", " 你好〔害羞〕 ", result.Content);
                Check(report, "http.chat.path", "POST /v1/chat/completions", req.Method + " " + req.Path);
                Check(report, "http.chat.auth", "Bearer " + key, req.Header("Authorization"));
                Check(report, "http.chat.body", true,
                    req.Body.Contains("\"model\":\"model-x\"")
                    && req.Body.Contains("\"temperature\":0.85")
                    && req.Body.Contains("\"max_tokens\":512")
                    && req.Body.Contains("\"stream\":false")
                    && req.Body.Contains("\"role\":\"system\"")
                    && req.Body.Contains("系统\\n规则")
                    && req.Body.Contains("\"role\":\"user\"")
                    && !req.Body.Contains(key));

                response = MockResponse.Json(
                    "{\"choices\":[{\"message\":{\"content\":\"ok\"}}]}");
                result = client.ChatAsync(server.BaseUrl, "", "model-x", chatMessages,
                    CancellationToken.None).GetAwaiter().GetResult();
                Check(report, "http.chat.noAuthWithoutKey", false, server.LastRequest.HasHeader("Authorization"));

                // 空 content
                response = MockResponse.Json("{\"choices\":[{\"message\":{\"content\":null}}]}");
                result = client.ChatAsync(server.BaseUrl, key, "model-x", chatMessages,
                    CancellationToken.None).GetAwaiter().GetResult();
                Check(report, "http.chat.nullContent", true, result.Ok && result.Content == "");

                // 结构异常
                response = MockResponse.Json("{\"choices\":[]}");
                result = client.ChatAsync(server.BaseUrl, key, "model-x", chatMessages,
                    CancellationToken.None).GetAwaiter().GetResult();
                Check(report, "http.chat.badShape", ChatTexts.InvalidResponse, result.Error);

                // 401 密钥脱敏
                response = MockResponse.Json(
                    "{\"error\":{\"message\":\"bad key " + key + "\"}}", 401);
                result = client.ChatAsync(server.BaseUrl, key, "model-x", chatMessages,
                    CancellationToken.None).GetAwaiter().GetResult();
                Check(report, "http.chat.401", true,
                    result.Error.StartsWith("HTTP 401:", StringComparison.Ordinal)
                    && result.Error.Contains("bad key ***")
                    && !result.Error.Contains(key)
                    && result.Error.Contains(ChatTexts.UnauthorizedHint));

                // 429 / 5xx 可读
                response = MockResponse.Json("{\"error\":{\"message\":\"slow\"}}", 429);
                result = client.ChatAsync(server.BaseUrl, key, "model-x", chatMessages,
                    CancellationToken.None).GetAwaiter().GetResult();
                Check(report, "http.chat.429", true,
                    result.Error.Contains("HTTP 429") && result.Error.Contains(ChatTexts.RateLimitHint));
                response = MockResponse.Json("{\"error\":{\"message\":\"oops\"}}", 503);
                result = client.ChatAsync(server.BaseUrl, key, "model-x", chatMessages,
                    CancellationToken.None).GetAwaiter().GetResult();
                Check(report, "http.chat.503", true,
                    result.Error.Contains("HTTP 503") && result.Error.Contains(ChatTexts.ServerErrorHint));

                // 超时（可配置 1s）
                var slowClient = new LlmClient { TimeoutSeconds = 1f };
                response = MockResponse.Json(
                    "{\"choices\":[{\"message\":{\"content\":\"迟到\"}}]}", 200, 1600);
                result = slowClient.ChatAsync(server.BaseUrl, key, "model-x", chatMessages,
                    CancellationToken.None).GetAwaiter().GetResult();
                Check(report, "http.chat.timeout", true,
                    result.Kind == LlmResultKind.Error && result.Error.Contains("请求超时（1 秒）"));

                // 取消
                response = MockResponse.Json(
                    "{\"choices\":[{\"message\":{\"content\":\"迟到\"}}]}", 200, 1600);
                using (var cts = new CancellationTokenSource())
                {
                    var task = client.ChatAsync(server.BaseUrl, key, "model-x", chatMessages, cts.Token);
                    Thread.Sleep(120);
                    cts.Cancel();
                    var cancelled = task.GetAwaiter().GetResult();
                    Check(report, "http.chat.cancelled", true, cancelled.Cancelled);
                }

                // 无网（连接关闭端口）
                int closedPort;
                var probeListener = new TcpListener(IPAddress.Loopback, 0);
                probeListener.Start();
                closedPort = ((IPEndPoint)probeListener.LocalEndpoint).Port;
                probeListener.Stop();

                response = null;
                result = client.ChatAsync("http://127.0.0.1:" + closedPort + "/v1", "", "model-x",
                    chatMessages, CancellationToken.None).GetAwaiter().GetResult();
                Check(report, "http.chat.network", true,
                    result.Kind == LlmResultKind.Error && result.Error.Contains("网络错误"));

                // 空 baseUrl / 空 model / 格式错误
                result = client.ChatAsync("", key, "m", chatMessages, CancellationToken.None)
                    .GetAwaiter().GetResult();
                Check(report, "http.chat.noBase", ChatTexts.NoBaseUrl, result.Error);
                result = client.ChatAsync(server.BaseUrl, key, "", chatMessages, CancellationToken.None)
                    .GetAwaiter().GetResult();
                Check(report, "http.chat.noModel", ChatTexts.NoModel, result.Error);
                result = client.ChatAsync("ftp://bad", key, "m", chatMessages, CancellationToken.None)
                    .GetAwaiter().GetResult();
                Check(report, "http.chat.badUrl", ChatTexts.InvalidBaseUrl, result.Error);

                ServiceCases(report, server, settingsBefore);
            }

            Check(report, "http.settingsUntouched", settingsBefore, File.ReadAllText(settingsPath));
            AiLabelStore.ClearFilePathForTest();
        }

        private static void ServiceCases(TestReport report, MockLlmServer server, string settingsBefore)
        {
            var service = new ChatService(new LlmClient { TimeoutSeconds = 3f });
            var ctx = new ChatRequestContext
            {
                ModelId = "svc-model",
                FallbackName = "D1S",
                ExpressionNames = new[] { "脸红" },
                ActionNames = new[] { "挥手" },
                Presets = new List<CustomPreset>
                {
                    new CustomPreset
                    {
                        id = "p1", name = "开心预设", modelId = "svc-model",
                        expressionNames = new List<string> { "脸红" }, duration = 5f
                    }
                },
                MouthRate = 4.5f
            };

            ChatConfigStore.SaveLlm(new LlmConfig
            {
                baseUrl = server.BaseUrl, apiKey = "sk-service-secret", model = "svc-model"
            });
            ChatConfigStore.SaveModelConfig(new ChatModelConfig
            {
                modelId = "svc-model",
                persona = new ChatPersona { name = "服务角色", desc = "测试", style = "简洁" },
                exprControl = true
            });
            ChatConfigStore.ClearHistory("svc-model");

            server.Handler = req => MockResponse.Json(
                "{\"choices\":[{\"message\":{\"content\":\"嗨〔害羞〕〔预设:开心预设〕\"}}]}");
            var outcome = service.SendAsync("你好", ctx, CancellationToken.None)
                .GetAwaiter().GetResult();
            Check(report, "svc.send.ok", true, outcome.Ok);
            Check(report, "svc.send.clean", "嗨", outcome.CleanReply);
            Check(report, "svc.send.actions", 1, outcome.Parsed != null ? outcome.Parsed.Matches.Count : -1);
            Check(report, "svc.send.presets", 1, outcome.Parsed != null ? outcome.Parsed.PresetTokens.Count : -1);
            Check(report, "svc.send.talkMs", 600, outcome.TalkingMs);
            var req = server.LastRequest;
            Check(report, "svc.request.system", true,
                req.Body.Contains("你是\\\"服务角色\\\"。测试")
                && req.Body.Contains("说话风格：简洁")
                && req.Body.Contains("害羞、拜拜")
                && req.Body.Contains("开心预设")
                && req.Body.Contains("\"role\":\"user\",\"content\":\"你好\""));
            var hist = ChatConfigStore.LoadHistory("svc-model");
            Check(report, "svc.hist.pair", "user:你好|assistant:嗨",
                hist.Count == 2 ? hist[0].role + ":" + hist[0].content + "|" + hist[1].role + ":" + hist[1].content : "count=" + hist.Count);
            Check(report, "svc.busy.released", false, service.Busy);

            ChatConfigStore.SaveModelConfig(new ChatModelConfig
            {
                modelId = "svc-fixed-model",
                persona = new ChatPersona { name = "固定时长", desc = "测试", style = "简洁" },
                exprControl = false
            });
            ChatConfigStore.ClearHistory("svc-fixed-model");
            server.Handler = req => MockResponse.Json(
                "{\"choices\":[{\"message\":{\"content\":\"嗨\"}}]}");
            var fixedCtx = new ChatRequestContext
            {
                ModelId = "svc-fixed-model",
                FallbackName = "SVCF",
                ExpressionNames = new string[0],
                ActionNames = new string[0],
                MouthRate = 8f,
                TalkFixedOn = true,
                TalkFixedSec = 1f
            };
            var fixedOutcome = service.SendAsync("你好", fixedCtx, CancellationToken.None)
                .GetAwaiter().GetResult();
            Check(report, "svc.fixed.talkMs", 1000, fixedOutcome.TalkingMs);
            ChatConfigStore.ClearHistory("svc-fixed-model");

            // busy 锁 + CancelSend 回滚
            server.Handler = req => MockResponse.Json(
                "{\"choices\":[{\"message\":{\"content\":\"慢\"}}]}", 200, 500);
            var start = service.StartSend("被取消", ctx);
            Check(report, "svc.busy.accepted", true, start.Accepted);
            Check(report, "svc.busy.locked", true, service.Busy);
            var second = service.StartSend("并发", ctx);
            Check(report, "svc.busy.secondRejected", true,
                !second.Accepted && second.ImmediateOutcome.Status == ChatSendStatus.Busy);
            service.CancelSend(start);
            Check(report, "svc.cancel.releasesBusy", false, service.Busy);
            hist = ChatConfigStore.LoadHistory("svc-model");
            Check(report, "svc.cancel.rollback", 2, hist.Count);
            Check(report, "svc.cancel.noErrorHist", false, hist.Any(m => m.content.Contains("出错")));

            // 错误入历史
            server.Handler = req => MockResponse.Json("{\"error\":{\"message\":\"boom\"}}", 500);
            outcome = service.SendAsync("错误请求", ctx, CancellationToken.None).GetAwaiter().GetResult();
            Check(report, "svc.error.status", ChatSendStatus.Error, outcome.Status);
            Check(report, "svc.error.readable", true,
                outcome.Error.Contains("HTTP 500") && outcome.StoredText.StartsWith("（出错了："));
            Check(report, "svc.error.noRestoreDraft", false, outcome.RestoreDraft);
            hist = ChatConfigStore.LoadHistory("svc-model");
            Check(report, "svc.error.inHistory", true,
                hist.Count >= 2 && hist[hist.Count - 1].role == "assistant"
                && hist[hist.Count - 1].content.StartsWith("（出错了：", StringComparison.Ordinal));

            // 下一次上下文包含错误历史
            server.Handler = req => MockResponse.Json(
                "{\"choices\":[{\"message\":{\"content\":\"继续\"}}]}");
            outcome = service.SendAsync("继续聊", ctx, CancellationToken.None).GetAwaiter().GetResult();
            Check(report, "svc.error.continuity", true,
                server.LastRequest.Body.Contains("出错了：HTTP 500"));
            Check(report, "svc.error.continuityOk", true, outcome.Ok);

            // 空回复兜底
            server.Handler = req => MockResponse.Json("{\"choices\":[{\"message\":{\"content\":\"\"}}]}");
            outcome = service.SendAsync("空回复", ctx, CancellationToken.None).GetAwaiter().GetResult();
            Check(report, "svc.emptyReply", "……", outcome.CleanReply);
            hist = ChatConfigStore.LoadHistory("svc-model");
            Check(report, "svc.emptyReplyStored", "……", hist[hist.Count - 1].content);

            // 验证错误：不写入用户消息、提示保留草稿、错误入历史
            ChatConfigStore.ClearHistory("svc-model");
            ChatConfigStore.SaveLlm(new LlmConfig { baseUrl = "", model = "svc-model" });
            var requestsBefore = server.RequestCount;
            start = service.StartSend("保留输入", ctx);
            Check(report, "svc.preflight.noBase", true,
                !start.Accepted && start.ImmediateOutcome.Status == ChatSendStatus.Error
                && start.ImmediateOutcome.Error == ChatTexts.NoBaseUrl
                && start.ImmediateOutcome.RestoreDraft);
            Check(report, "svc.preflight.noRequest", requestsBefore, server.RequestCount);
            hist = ChatConfigStore.LoadHistory("svc-model");
            Check(report, "svc.preflight.errorHist", 1, hist.Count);
            Check(report, "svc.preflight.errorOnly", true,
                hist[0].role == "assistant" && hist[0].content.Contains(ChatTexts.NoBaseUrl));
            ChatConfigStore.SaveLlm(new LlmConfig { baseUrl = server.BaseUrl, model = "" });
            start = service.StartSend("保留输入", ctx);
            Check(report, "svc.preflight.noModel", true,
                !start.Accepted && start.ImmediateOutcome.Error == ChatTexts.NoModel
                && start.ImmediateOutcome.RestoreDraft);
            ChatConfigStore.SaveLlm(new LlmConfig
            {
                baseUrl = server.BaseUrl, apiKey = "sk-service-secret", model = "svc-model"
            });

            // 历史存 200 / 喂 49
            ChatConfigStore.ClearHistory("svc-model");
            var seed = new List<ChatMessage>();
            for (var i = 0; i < 200; i++)
            {
                seed.Add(new ChatMessage(i % 2 == 0 ? "user" : "assistant", "seed" + i));
            }

            ChatConfigStore.SaveHistory("svc-model", seed);
            server.Handler = req => MockResponse.Json(
                "{\"choices\":[{\"message\":{\"content\":\"收到\"}}]}");
            outcome = service.SendAsync("最新一句", ctx, CancellationToken.None).GetAwaiter().GetResult();
            hist = ChatConfigStore.LoadHistory("svc-model");
            Check(report, "svc.hist.store200", 200, hist.Count);
            Check(report, "svc.hist.lastTwo", "user:最新一句|assistant:收到",
                hist[198].role + ":" + hist[198].content + "|" + hist[199].role + ":" + hist[199].content);
            var sent = server.LastRequest;
            var messagesCount = CountOccurrences(sent.Body, "\"role\":");
            Check(report, "svc.hist.feed50", 50, messagesCount);
            Check(report, "svc.hist.feedLastUser", true,
                sent.Body.Contains("\"role\":\"user\",\"content\":\"最新一句\""));

            // 外部取消 SendAsync
            ChatConfigStore.ClearHistory("svc-model");
            server.Handler = req => MockResponse.Json(
                "{\"choices\":[{\"message\":{\"content\":\"慢\"}}]}", 200, 600);
            using (var cts = new CancellationTokenSource())
            {
                var task = service.SendAsync("取消异步", ctx, cts.Token);
                Thread.Sleep(120);
                cts.Cancel();
                outcome = task.GetAwaiter().GetResult();
                Check(report, "svc.asyncCancel.status", ChatSendStatus.Cancelled, outcome.Status);
                Check(report, "svc.asyncCancel.release", false, service.Busy);
                Check(report, "svc.asyncCancel.rollback", 0, ChatConfigStore.LoadHistory("svc-model").Count);
            }

            // 自由 prompt：启用且非空时整体替换（无人设/规则/词表）；未启用/空回退自动拼装
            var cfg = ChatConfigStore.LoadModelConfig("svc-model");
            cfg.persona.freePrompt = "自由系统：只回一句话";
            cfg.persona.freePromptEnabled = true;
            ChatConfigStore.SaveModelConfig(cfg);
            ChatConfigStore.ClearHistory("svc-model");
            server.Handler = req => MockResponse.Json(
                "{\"choices\":[{\"message\":{\"content\":\"自由回复\"}}]}");
            outcome = service.SendAsync("自由请求", ctx, CancellationToken.None).GetAwaiter().GetResult();
            var freeReq = server.LastRequest;
            Check(report, "svc.free.ok", true, outcome.Ok && outcome.CleanReply == "自由回复");
            Check(report, "svc.free.systemExact", true,
                freeReq != null && freeReq.Body.Contains("\"role\":\"system\",\"content\":\"自由系统：只回一句话\"")
                && !freeReq.Body.Contains("服务角色") && !freeReq.Body.Contains("说话风格")
                && !freeReq.Body.Contains("害羞") && !freeReq.Body.Contains("开心预设")
                && !freeReq.Body.Contains("规则："));
            cfg = ChatConfigStore.LoadModelConfig("svc-model");
            cfg.persona.freePromptEnabled = false;
            ChatConfigStore.SaveModelConfig(cfg);
            ChatConfigStore.ClearHistory("svc-model");
            outcome = service.SendAsync("禁用自由", ctx, CancellationToken.None).GetAwaiter().GetResult();
            var disabledReq = server.LastRequest;
            Check(report, "svc.free.disabledAuto", true,
                disabledReq != null && disabledReq.Body.Contains("你是\\\"服务角色\\\"")
                && disabledReq.Body.Contains("害羞") && disabledReq.Body.Contains("开心预设")
                && !disabledReq.Body.Contains("自由系统：只回一句话"));
            cfg = ChatConfigStore.LoadModelConfig("svc-model");
            cfg.persona.freePrompt = string.Empty;
            cfg.persona.freePromptEnabled = true;
            ChatConfigStore.SaveModelConfig(cfg);
            ChatConfigStore.ClearHistory("svc-model");
            outcome = service.SendAsync("空自由", ctx, CancellationToken.None).GetAwaiter().GetResult();
            var emptyReq = server.LastRequest;
            Check(report, "svc.free.emptyAuto", true,
                emptyReq != null && emptyReq.Body.Contains("你是\\\"服务角色\\\"")
                && emptyReq.Body.Contains("规则：") && emptyReq.Body.Contains("害羞"));
            cfg = ChatConfigStore.LoadModelConfig("svc-model");
            cfg.persona.freePrompt = string.Empty;
            cfg.persona.freePromptEnabled = false;
            ChatConfigStore.SaveModelConfig(cfg);

            Check(report, "svc.settingsUntouched", settingsBefore, File.ReadAllText(SettingsStore.FilePath));
        }

        // ------------------------------------------------------------------ UI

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
            var chatRoot = Path.Combine(workDir, "ui-chat");
            ChatConfigStore.SetDataRootForTest(chatRoot);
            ChatConfigStore.ResetTestHooks();
            AiLabelStore.SetFilePathForTest(Path.Combine(chatRoot, "ai-labels.json"));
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
            var dafeiyuModel3 = Directory.GetFiles(dafeiyu, "*.model3.json", SearchOption.AllDirectories).First();
            var weianModel3 = Directory.GetFiles(weian, "*.model3.json", SearchOption.AllDirectories).First();
            var loadedA = host.LoadForTest(dafeiyu, dafeiyuModel3, "d1-ui-a", "D1A");
            Check(report, "ui.modelA.loaded", true, loadedA && host.CurrentModel != null);
            if (!loadedA || host.CurrentModel == null)
            {
                return;
            }

            var expressions = host.GetComponent<PetExpressions>();
            var motion = host.GetComponent<PetIdleMotion>();
            var presetRunner = host.GetComponent<PetPresetRunner>();
            if (presetRunner == null) presetRunner = host.gameObject.AddComponent<PetPresetRunner>();
            var sleep = host.GetComponent<PetSleep>();
            if (sleep == null) sleep = host.gameObject.AddComponent<PetSleep>();
            var bubble = UnityEngine.Object.FindObjectOfType<PetBubble>();
            var interact = host.GetComponent<PetInteract>();
            if (interact == null) interact = UnityEngine.Object.FindObjectOfType<PetInteract>();
            var chatter = host.GetComponent<PetChatter>();
            if (chatter == null) chatter = host.gameObject.AddComponent<PetChatter>();
            var idleActions = host.GetComponent<PetIdleActions>();
            if (idleActions == null) idleActions = host.gameObject.AddComponent<PetIdleActions>();
            var mouth = host.GetComponent<MouthSync>();
            if (mouth == null) mouth = UnityEngine.Object.FindObjectOfType<MouthSync>();
            Check(report, "ui.refs", true,
                expressions != null && expressions.Count > 0 && motion != null
                && bubble != null && interact != null && sleep != null && mouth != null);

            var exprName = expressions.NameAt(0);
            var actionName = motion.ActionCount > 1 ? motion.ActionNameAt(1) : motion.ActionNameAt(0);
            AiLabelStore.SetLabel("d1-ui-a", AiLabelKind.Expression, exprName, "害羞");
            AiLabelStore.SetLabel("d1-ui-a", AiLabelKind.Action, actionName, "拜拜");
            SettingsStore.Current.customPresets = new List<CustomPreset>
            {
                new CustomPreset
                {
                    id = "preset-chat", name = "开心预设", modelId = "d1-ui-a",
                    expressionNames = new List<string> { exprName },
                    motionName = actionName,
                    duration = 10f,
                    fade = 0.25f
                }
            };
            SettingsStore.Save();

            // 状态挂件占位对象，验证隐藏/恢复
            var statusWidget = new GameObject("StatusWidget");

            // 打开聊天入口：设置面板 → 互动 → 聊天；按钮与剧情同一蓝色主按钮样式
            panel.Open();
            panel.SelectGroup("互动");
            var talkDefault = !panel.GetSwitch("固定说话时长")
                && Mathf.Abs(SettingsStore.Current.talkFixedSec - 1.5f) < 0.001f
                && !panel.TalkFixedSliderInteractableForTest
                && Mathf.Abs(panel.TalkFixedSliderAlphaForTest - 0.42f) < 0.01f
                && !panel.TalkFixedSliderRouterEnabledForTest
                && Mathf.Abs(panel.TalkFixedSliderValueForTest - 1.5f) < 0.01f;
            panel.ToggleSwitch("固定说话时长");
            var talkOn = panel.GetSwitch("固定说话时长") && SettingsStore.Current.talkFixedOn
                && panel.TalkFixedSliderInteractableForTest
                && Mathf.Abs(panel.TalkFixedSliderAlphaForTest - 1f) < 0.01f
                && panel.TalkFixedSliderRouterEnabledForTest;
            panel.SetTalkFixedSliderForTest(1f);
            SettingsStore.Save();
            var talkFixed1 = Mathf.Abs(SettingsStore.Current.talkFixedSec - 1f) < 0.001f
                && Mathf.Abs(panel.TalkFixedSliderValueForTest - 1f) < 0.001f;
            var talkSaved = SettingsStore.LoadFrom(settingsPath);
            panel.SetTalkFixedSliderForTest(9f);
            var talkClampHigh = Mathf.Abs(SettingsStore.Current.talkFixedSec - 5f) < 0.001f
                && Mathf.Abs(panel.TalkFixedSliderValueForTest - 5f) < 0.001f;
            panel.SetTalkFixedSliderForTest(0.1f);
            var talkClampLow = Mathf.Abs(SettingsStore.Current.talkFixedSec - 0.5f) < 0.001f
                && Mathf.Abs(panel.TalkFixedSliderValueForTest - 0.5f) < 0.001f;
            panel.ToggleSwitch("固定说话时长");
            var talkOffDisabled = !SettingsStore.Current.talkFixedOn
                && !panel.TalkFixedSliderInteractableForTest
                && Mathf.Abs(panel.TalkFixedSliderAlphaForTest - 0.42f) < 0.01f
                && !panel.TalkFixedSliderRouterEnabledForTest;
            panel.Close();
            SettingsStore.Current.talkFixedOn = true;
            SettingsStore.Current.talkFixedSec = 2.5f;
            SettingsStore.Save();
            panel.Open();
            panel.SelectGroup("互动");
            var talkReopen = panel.GetSwitch("固定说话时长")
                && Mathf.Abs(panel.TalkFixedSliderValueForTest - 2.5f) < 0.01f
                && panel.TalkFixedSliderInteractableForTest;
            SettingsStore.Current.talkFixedOn = false;
            SettingsStore.Current.talkFixedSec = 1.5f;
            SettingsStore.Save();
            panel.Close();
            panel.Open();
            panel.SelectGroup("互动");
            var talkRefreshReset = !panel.GetSwitch("固定说话时长")
                && Mathf.Abs(panel.TalkFixedSliderValueForTest - 1.5f) < 0.01f
                && !panel.TalkFixedSliderInteractableForTest;
            Check(report, "ui.talkFixed.toggleSliderDisabledAndPersist", true,
                talkDefault && talkOn && talkFixed1 && talkSaved != null
                && talkSaved.talkFixedOn && Mathf.Abs(talkSaved.talkFixedSec - 1f) < 0.001f
                && talkClampHigh && talkClampLow && talkOffDisabled && talkReopen && talkRefreshReset);
            var chatEntryButton = FindButtonByLabel(null, ChatTexts.EntryButton);
            var storyButton = FindButtonByLabel(null, "剧情");
            var chatEntryImage = chatEntryButton != null ? chatEntryButton.GetComponent<Image>() : null;
            var storyImage = storyButton != null ? storyButton.GetComponent<Image>() : null;
            var chatEntryText = chatEntryButton != null
                ? chatEntryButton.GetComponentInChildren<Text>(true) : null;
            var storyText = storyButton != null
                ? storyButton.GetComponentInChildren<Text>(true) : null;
            Check(report, "ui.entry.primaryStyle", true,
                chatEntryButton != null && storyButton != null
                && chatEntryImage != null && storyImage != null
                && chatEntryText != null && storyText != null
                && ColorDistance(chatEntryImage.color, storyImage.color) < 0.001f
                && chatEntryImage.sprite == storyImage.sprite
                && chatEntryImage.color.b > chatEntryImage.color.r + 0.2f
                && chatEntryImage.color.a >= 0.9f
                && chatEntryText.fontSize == storyText.fontSize
                && ColorDistance(chatEntryText.color, storyText.color) < 0.001f);
            sleep.ForceStage("asleep");
            var entryClicked = panel.ClickChatEntryForTest();
            var chat = panel.ChatPanel;
            Check(report, "ui.entry.clicked", true, entryClicked && chat != null);
            if (chat == null)
            {
                return;
            }

            Check(report, "ui.open.settingsClosed", false, panel.IsOpen);
            Check(report, "ui.open.chatOpen", true, chat.IsOpen);
            Check(report, "ui.open.guardActive", true, ChatSessionState.Active);
            Check(report, "ui.open.titleFallback", "D1A", chat.TitleText);
            Check(report, "ui.open.sleepAwake", "awake", sleep.Stage);
            Check(report, "ui.open.statusWidgetHidden", false, statusWidget.activeSelf);
            Check(report, "ui.open.noBubble", true, bubbleCurrentText(bubble).Length == 0);
            Check(report, "ui.open.splitDefault", 0.48f, chat.SplitRatio);
            Check(report, "ui.open.ratioLayout", true, CheckSplitLayout(chat, 0.48f));
            Check(report, "ui.input.hideNativeBar", true, chat.ChatInputField.shouldHideMobileInput);
            var inputRect = chat.ChatInputField.GetComponent<RectTransform>();
            var inputTextRect = chat.ChatInputField.textComponent != null
                ? chat.ChatInputField.textComponent.rectTransform : null;
            Check(report, "ui.input.imeStripBelowSend", true,
                inputRect != null && inputRect.rect.height <= 12f
                && inputTextRect != null && inputTextRect.rect.height >= 60f
                && chat.InputBar.Find("InputField/Bg") != null
                && chat.InputBar.Find("InputField/Bg").GetComponent<ChatInputTouchHandler>() != null);
            var settingsAfterPreset = File.ReadAllText(settingsPath);

            // 尺寸/透明/点击热区
            var menuRect = chat.MenuButton.GetComponent<RectTransform>();
            var closeRect = chat.CloseButton.GetComponent<RectTransform>();
            var dividerRect = chat.Divider;
            Check(report, "ui.layout.hitTargets", true,
                menuRect.sizeDelta.x >= 121f && menuRect.sizeDelta.y >= 121f
                && closeRect.sizeDelta.x >= 121f && closeRect.sizeDelta.y >= 121f
                && dividerRect.sizeDelta.y >= 121f);
            var rootImage = chat.Root.GetComponent<Image>();
            Check(report, "ui.layout.rootBlocker", false,
                rootImage != null && rootImage.raycastTarget);
            var modelImages = chat.ModelArea.GetComponentsInChildren<Image>(true);
            Check(report, "ui.layout.modelTransparent", true,
                modelImages.All(img => img.color.a < 0.2f));

            // 顶栏：只显示角色名，按安全区贴左右上角；不改菜单/关闭热区
            chat.SetSafeInsetsForTest(30f, 40f, 96f, 20f);
            var safeTitleRect = chat.TitleText != null ? chat.TitleText : string.Empty;
            var titleRect = chat.Root.Find("TopBar/Title") as RectTransform;
            var menuRectSafe = chat.MenuButtonRect;
            var closeRectSafe = chat.CloseButtonRect;
            Check(report, "ui.topBar.safeInsets1080", true,
                chat.TitleText == "D1A"
                && chat.TopBar.anchoredPosition.y == -96f
                && titleRect != null
                && Mathf.Abs(titleRect.offsetMin.x - 54f) < 0.01f
                && Mathf.Abs(titleRect.offsetMax.x - (-(20f + 40f + 124f + 124f + 16f))) < 0.01f
                && menuRectSafe != null && closeRectSafe != null
                && Mathf.Abs(menuRectSafe.anchoredPosition.x - (-(20f + 40f + 124f + 16f))) < 0.01f
                && Mathf.Abs(closeRectSafe.anchoredPosition.x - (-(20f + 40f))) < 0.01f
                && Mathf.Abs(menuRectSafe.anchoredPosition.y) < 0.01f
                && Mathf.Abs(titleRect.offsetMin.y + 124f) < 0.01f
                && Mathf.Abs(titleRect.offsetMax.y) < 0.01f
                && menuRectSafe.sizeDelta.x >= 121f && closeRectSafe.sizeDelta.x >= 121f);
            chat.SetSafeInsetsForTest(24f, 28f, 132f, 32f);
            Check(report, "ui.topBar.safeInsets1200", true,
                chat.TopBar.anchoredPosition.y == -132f
                && titleRect != null
                && Mathf.Abs(titleRect.offsetMin.x - 48f) < 0.01f
                && Mathf.Abs(titleRect.offsetMax.x - (-(20f + 28f + 124f + 124f + 16f))) < 0.01f
                && menuRectSafe != null && closeRectSafe != null
                && Mathf.Abs(closeRectSafe.anchoredPosition.x - (-48f)) < 0.01f
                && chat.TitleText == safeTitleRect);
            chat.ClearSafeInsetsForTest();
            Check(report, "ui.topBar.flushNoCutout", true,
                chat.TopBar.anchoredPosition.y == 0f
                && titleRect != null && Mathf.Abs(titleRect.offsetMin.y + 124f) < 0.01f
                && Mathf.Abs(titleRect.offsetMax.y) < 0.01f
                && menuRectSafe != null && Mathf.Abs(menuRectSafe.anchoredPosition.y) < 0.01f
                && closeRectSafe != null && Mathf.Abs(closeRectSafe.anchoredPosition.y) < 0.01f
                && menuRectSafe.sizeDelta.x >= 121f && closeRectSafe.sizeDelta.x >= 121f);
            Check(report, "ui.topBar.nameOnly", false,
                chat.TitleText.StartsWith("和", StringComparison.Ordinal)
                && chat.TitleText.EndsWith("聊天", StringComparison.Ordinal));
            var messageCard = chat.MessageCardForTest;
            var messageCardOutline = chat.MessageCardOutlineForTest;
            Check(report, "ui.layout.messageCardRounded", true,
                messageCard != null && messageCard.sprite != null
                && messageCard.sprite.name.StartsWith("RoundedRect_", StringComparison.Ordinal)
                && messageCard.type == Image.Type.Sliced
                && messageCard.color.a <= 0.75f && !messageCard.raycastTarget
                && messageCardOutline != null && !messageCardOutline.raycastTarget);
            var cardTopOffset = messageCard != null ? messageCard.rectTransform.offsetMax.y : 0f;
            Check(report, "ui.layout.cardBelowTopBar", true,
                chat.TopBar != null && messageCard != null
                && messageCard.transform.parent == chat.Root
                && chat.TopBar.parent == chat.Root
                && !chat.TopBar.IsChildOf(messageCard.transform)
                && cardTopOffset < chat.Divider.anchoredPosition.y);
            var rootRectForCard = chat.Root.rect;
            var rootHForCard = rootRectForCard.height > 10f ? rootRectForCard.height : 1920f;
            var msgViewportRect = chat.MessageViewport;
            Check(report, "ui.layout.cardInsideViewport", true,
                msgViewportRect.rect.width > 0f && messageCard != null
                && messageCard.rectTransform.rect.width <= rootRectForCard.width + 1f
                && messageCard.rectTransform.rect.height > rootHForCard * 0.15f);

            // 守卫：不冒泡/不戳/不 rua/待机池滤掉加载
            var bubbleBefore = bubble != null ? bubble.CurrentText : string.Empty;
            if (bubble != null) bubble.Show("聊天气泡应被拦截", 4f);
            Check(report, "ui.guard.bubbleBlocked", bubbleBefore, bubbleCurrentText(bubble));
            Check(report, "ui.guard.chatterBlocked", false, chatter != null && chatter.SayOne());
            var bondBeforeGuard = SettingsStore.Current.bondPts;
            var bondSeenBeforeGuard = SettingsStore.Current.bondLevelSeen;
            Check(report, "ui.guard.chatInteractAllowed", true,
                interact != null && interact.IsInteractionAllowedForTest);
            if (interact != null)
            {
                interact.SimulateRua();
                Check(report, "ui.guard.chatRuaAllowed", true, !string.IsNullOrEmpty(interact.LastLine));
                interact.PokeZone(PetZone.Face);
                Check(report, "ui.guard.chatPokeAllowed", true,
                    interact.LastZone == PetZone.Face && !string.IsNullOrEmpty(interact.LastLine));
            }
            SettingsStore.Current.bondPts = bondBeforeGuard;
            SettingsStore.Current.bondLevelSeen = bondSeenBeforeGuard;
            SettingsStore.Save();
            if (expressions != null) expressions.CancelFlash();
            Check(report, "ui.guard.idleLoadingFiltered", false,
                PetIdleActions.IsIdleExpressionAllowed("加载中", true));
            Check(report, "ui.guard.idleLoadingRestored", true,
                PetIdleActions.IsIdleExpressionAllowed("加载中", false));
            Check(report, "ui.guard.idleOtherAllowed", true,
                PetIdleActions.IsIdleExpressionAllowed("脸红", true));

            // 聊天设置弹层：API / 人设 / 密钥密码样式 / 动作开关 / 清空历史
            chat.ClickMenuForTest();
            Check(report, "ui.settings.open", true, chat.IsSettingsOpen);
            Check(report, "ui.settings.cardSize", true,
                chat.SettingsCardForTest.sizeDelta.x <= 920f && chat.SettingsCardForTest.sizeDelta.y <= 1480f);
            var settingsCloseGlyph = chat.SettingsCloseButtonForTest != null
                ? chat.SettingsCloseButtonForTest.GetComponentInChildren<Text>(true) : null;
            Check(report, "ui.settings.closeGlyphCentered", true,
                settingsCloseGlyph != null
                && Mathf.Abs(settingsCloseGlyph.rectTransform.offsetMin.y - 8f) < 0.01f
                && Mathf.Abs(settingsCloseGlyph.rectTransform.offsetMax.y - 8f) < 0.01f);
            var clearKeyGlyph = chat.ClearKeyButtonForTest != null
                ? chat.ClearKeyButtonForTest.GetComponentInChildren<Text>(true) : null;
            Check(report, "ui.settings.clearKeyGlyphCentered", true,
                clearKeyGlyph != null
                && Mathf.Abs(clearKeyGlyph.rectTransform.offsetMin.y - 8f) < 0.01f
                && Mathf.Abs(clearKeyGlyph.rectTransform.offsetMax.y - 8f) < 0.01f);
            var dimChild = chat.Root.Find("ChatSettingsOverlay/Dim");
            var dimImage = dimChild != null ? dimChild.GetComponent<Image>() : null;
            Check(report, "ui.settings.dimSeparateFromCard", true,
                dimChild != null && dimChild.GetComponent<Button>() == null
                && dimImage != null && !dimImage.raycastTarget && !dimImage.enabled
                && chat.SettingsCardForTest.GetComponent<Button>() == null);
            Check(report, "ui.settings.keyStandard", true,
                chat.ApiKeyInputForTest != null
                && chat.ApiKeyInputForTest.contentType == InputField.ContentType.Standard
                && chat.ApiKeyInputForTest.keyboardType == TouchScreenKeyboardType.Default);

            using (var server = new MockLlmServer())
            {
                MockResponse chatResponse = MockResponse.Json(
                    "{\"choices\":[{\"message\":{\"content\":\"你好呀〔害羞〕〔预设:开心预设〕\"}}]}");
                var queue = new Queue<MockResponse>();
                var queueLock = new object();
                server.Handler = req =>
                {
                    if (req.Path.EndsWith("/models", StringComparison.Ordinal))
                    {
                        return MockResponse.Json("{\"data\":[{\"id\":\"model-a\"},{\"id\":\"model-b\"}]}");
                    }

                    lock (queueLock)
                    {
                        if (queue.Count > 0) return queue.Dequeue();
                    }

                    return chatResponse;
                };

                chat.ApiBaseInputForTest.text = server.BaseUrl;
                chat.ApiModelInputForTest.text = "svc-model";
                chat.SetApiKeyEditingForTest(true);
                chat.SetApiKeyTextForTest("sk-ui-secret-123");
                chat.PersonaNameInputForTest.text = "薇薇安";
                chat.PersonaDescInputForTest.text = "温柔的大姐姐";
                chat.PersonaStyleInputForTest.text = "轻声细语";
                chat.PersonaGreetingInputForTest.text = "你来啦";
                chat.ExprToggleButtonForTest.onClick.Invoke();
                Check(report, "ui.settings.toggleImmediate", false,
                    ChatConfigStore.LoadModelConfig("d1-ui-a").exprControl);
                chat.ExprToggleButtonForTest.onClick.Invoke();
                Check(report, "ui.settings.toggleBack", true,
                    ChatConfigStore.LoadModelConfig("d1-ui-a").exprControl);
                chat.SaveSettingsButtonForTest.onClick.Invoke();
                var savedLlm = ChatConfigStore.LoadLlm();
                var savedCfg = ChatConfigStore.LoadModelConfig("d1-ui-a");
                Check(report, "ui.settings.saveStatus", ChatTexts.SavedToast, chat.SettingsStatusForTest);
                Check(report, "ui.settings.saveLlm", server.BaseUrl + "|svc-model|sk-ui-secret-123",
                    savedLlm.baseUrl + "|" + savedLlm.model + "|" + savedLlm.apiKey);
                Check(report, "ui.settings.keyMaskedAfterSave", true,
                    chat.ApiKeyInputForTest.text == SecretKeyField.Mask
                    && chat.ApiKeyValueForTest == "sk-ui-secret-123"
                    && !chat.ApiKeyEditingForTest);
                chat.SetApiKeyEditingForTest(true);
                var keyFocusedShowsReal = chat.ApiKeyInputForTest.text == "sk-ui-secret-123"
                    && chat.ApiKeyEditingForTest;
                chat.SetApiKeyTextForTest("sk-ui-secret-edited");
                chat.SetApiKeyEditingForTest(false);
                var keyBlurHides = chat.ApiKeyInputForTest.text == SecretKeyField.Mask
                    && chat.ApiKeyValueForTest == "sk-ui-secret-edited";
                chat.SetApiKeyEditingForTest(true);
                chat.SetApiKeyTextForTest("sk-ui-secret-123");
                chat.SaveSettingsButtonForTest.onClick.Invoke();
                Check(report, "ui.settings.keyFocusEditBlurSave", true,
                    keyFocusedShowsReal && keyBlurHides
                    && chat.ApiKeyInputForTest.text == SecretKeyField.Mask
                    && chat.ApiKeyValueForTest == "sk-ui-secret-123"
                    && ChatConfigStore.LoadLlm().apiKey == "sk-ui-secret-123");
                chat.SaveSettingsButtonForTest.onClick.Invoke();
                Check(report, "ui.settings.keyMaskNotSaved", "sk-ui-secret-123",
                    ChatConfigStore.LoadLlm().apiKey);
                chat.SettingsCloseButtonForTest.onClick.Invoke();
                chat.ClickMenuForTest();
                Check(report, "ui.settings.keyReopenHidden", true,
                    chat.IsSettingsOpen && chat.ApiKeyInputForTest.text == SecretKeyField.Mask
                    && chat.ApiKeyValueForTest == "sk-ui-secret-123"
                    && !chat.ApiKeyEditingForTest);
                Check(report, "ui.settings.savePersona", "薇薇安|温柔的大姐姐|轻声细语|你来啦",
                    savedCfg.persona.name + "|" + savedCfg.persona.desc + "|"
                    + savedCfg.persona.style + "|" + savedCfg.persona.greeting);
                Check(report, "ui.settings.titleUpdated", "薇薇安", chat.TitleText);
                var afterSaveHist = ChatConfigStore.LoadHistory("d1-ui-a");
                Check(report, "ui.settings.greetingInserted", "assistant|你来啦",
                    afterSaveHist.Count == 1 ? afterSaveHist[0].role + "|" + afterSaveHist[0].content : "count=" + afterSaveHist.Count);
                Check(report, "ui.settings.greetingRendered", 1, chat.ShownMessageCount);
                var greetingRendered = chat.RenderedMessagesForTest();
                Check(report, "ui.bubble.greetingLeft", true,
                    greetingRendered.Count == 1 && greetingRendered[0].Left
                    && !greetingRendered[0].RichText
                    && greetingRendered[0].Alpha >= 0.88f && greetingRendered[0].Alpha <= 0.96f);
                Check(report, "ui.settings.noSettingsJson", settingsAfterPreset, File.ReadAllText(settingsPath));

                // 头像：默认/取消/损坏/选图立即生效/清除回默认/长按复制
                AvatarStore.ClearCache();
                var avatarHerPng = Path.Combine(workDir, "ui-avatar-her.png");
                var avatarUserPng = Path.Combine(workDir, "ui-avatar-user.png");
                var avatarBadPng = Path.Combine(workDir, "ui-avatar-bad.png");
                WriteSolidPng(avatarHerPng, 24, new Color32(230, 40, 40, 255));
                WriteSolidPng(avatarUserPng, 24, new Color32(40, 80, 230, 255));
                File.WriteAllText(avatarBadPng, "not an image", new UTF8Encoding(false));
                var herAvatarView = chat.CharacterAvatarPreviewForTest;
                var userAvatarView = chat.UserAvatarPreviewForTest;
                Check(report, "ui.avatar.settingsRows", true,
                    herAvatarView != null && userAvatarView != null
                    && chat.CharacterAvatarChooseButtonForTest != null
                    && chat.CharacterAvatarClearButtonForTest != null
                    && chat.UserAvatarChooseButtonForTest != null
                    && chat.UserAvatarClearButtonForTest != null);
                Check(report, "ui.avatar.defaults", true,
                    herAvatarView != null && userAvatarView != null
                    && !herAvatarView.IsCustomForTest && herAvatarView.GlyphForTest != null
                    && herAvatarView.GlyphForTest.text == "薇"
                    && !userAvatarView.IsCustomForTest && userAvatarView.GlyphForTest != null
                    && userAvatarView.GlyphForTest.text == ChatTexts.UserAvatarGlyph
                    && chat.CharacterAvatarStatusForTest == ChatTexts.AvatarDefaultStatus
                    && chat.UserAvatarStatusForTest == ChatTexts.AvatarDefaultStatus
                    && !chat.CharacterAvatarClearButtonForTest.interactable
                    && !chat.UserAvatarClearButtonForTest.interactable);
                var greetingAvatar = chat.MessageAvatarForTest(0);
                var greetingAvatarRect = greetingAvatar != null
                    ? (RectTransform)greetingAvatar.transform : null;
                Check(report, "ui.avatar.messageDefault", true,
                    greetingAvatar != null && !greetingAvatar.IsCustomForTest
                    && greetingAvatar.GlyphForTest != null && greetingAvatar.GlyphForTest.text == "薇"
                    && greetingAvatarRect != null
                    && Mathf.Abs(greetingAvatarRect.sizeDelta.x - 68f) < 0.01f
                    && Mathf.Abs(greetingAvatarRect.sizeDelta.y - 68f) < 0.01f
                    && Mathf.Abs(greetingAvatarRect.anchoredPosition.x - 6f) < 0.01f
                    && Mathf.Abs(greetingAvatarRect.anchorMin.x) < 0.01f);
                var avatarHasRaycast = false;
                if (greetingAvatar != null)
                {
                    var avatarGraphics = greetingAvatar.GetComponentsInChildren<Graphic>(true);
                    for (var gi = 0; gi < avatarGraphics.Length; gi++)
                    {
                        if (avatarGraphics[gi].raycastTarget) avatarHasRaycast = true;
                    }
                }
                Check(report, "ui.avatar.noRaycast", false, avatarHasRaycast);

                chat.CancelAvatarPickForTest(false);
                Check(report, "ui.avatar.cancelNoChange", true,
                    !chat.HasPendingAvatarPickForTest && !herAvatarView.IsCustomForTest
                    && !AvatarStore.HasCustom(AvatarStore.KeyForCharacter(chat.ModelId)));
                var badPick = chat.ApplyAvatarFileForTest(false, avatarBadPng);
                Check(report, "ui.avatar.corruptPickRejected", false, badPick);
                Check(report, "ui.avatar.corruptPickKeepsDefault", true,
                    !herAvatarView.IsCustomForTest
                    && chat.CharacterAvatarStatusForTest == ChatTexts.AvatarDefaultStatus);
                var herPicked = chat.ApplyAvatarFileForTest(false, avatarHerPng);
                var userPicked = chat.ApplyAvatarFileForTest(true, avatarUserPng);
                Check(report, "ui.avatar.pickHer", true, herPicked);
                Check(report, "ui.avatar.pickUser", true, userPicked);
                Check(report, "ui.avatar.settingsPreviewUpdated", true,
                    herAvatarView.IsCustomForTest && userAvatarView.IsCustomForTest
                    && herAvatarView.PhotoForTest != null && herAvatarView.PhotoForTest.enabled
                    && herAvatarView.GlyphForTest != null && !herAvatarView.GlyphForTest.enabled
                    && userAvatarView.PhotoForTest != null && userAvatarView.PhotoForTest.enabled
                    && chat.CharacterAvatarStatusForTest == ChatTexts.AvatarCustomStatus
                    && chat.UserAvatarStatusForTest == ChatTexts.AvatarCustomStatus
                    && chat.CharacterAvatarClearButtonForTest.interactable
                    && chat.UserAvatarClearButtonForTest.interactable);
                var greetingAvatarAfter = chat.MessageAvatarForTest(0);
                Check(report, "ui.avatar.existingRowImmediate", true,
                    greetingAvatarAfter != null && greetingAvatarAfter.IsCustomForTest
                    && greetingAvatarAfter.PhotoForTest != null && greetingAvatarAfter.PhotoForTest.enabled
                    && greetingAvatarAfter.KeyForTest == AvatarStore.KeyForCharacter(chat.ModelId));
                Check(report, "ui.avatar.settingsUntouched", settingsAfterPreset, File.ReadAllText(settingsPath));
                var avatarMetadataText = File.ReadAllText(Path.Combine(chatRoot, "avatars", "avatars.json"));
                Check(report, "ui.avatar.metadataKeys", true,
                    avatarMetadataText.Contains("char:" + chat.ModelId)
                    && avatarMetadataText.Contains("\"user\""));
                var avatarCopyText = greetingRendered.Count > 0 ? greetingRendered[0].Content : string.Empty;
                Check(report, "ui.avatar.copyStillWorks", true,
                    chat.CopyRenderedMessageForTest(0)
                    && UiClipboard.Paste() == avatarCopyText
                    && chat.IsToastVisibleForTest && chat.ToastTextForTest == ChatTexts.Copied);
                var herPathBeforeCancel = AvatarStore.GetImagePath(AvatarStore.KeyForCharacter(chat.ModelId));
                chat.CancelAvatarPickForTest(false);
                Check(report, "ui.avatar.cancelKeepsCustom", true,
                    herPathBeforeCancel == AvatarStore.GetImagePath(AvatarStore.KeyForCharacter(chat.ModelId))
                    && herAvatarView.IsCustomForTest && chat.MessageAvatarForTest(0).IsCustomForTest);

                var storedUserPath = AvatarStore.GetImagePath(AvatarStore.UserKey);
                File.WriteAllText(storedUserPath, "corrupted stored image", new UTF8Encoding(false));
                chat.RefreshAvatarsForTest();
                Check(report, "ui.avatar.storedCorruptFallback", true,
                    !userAvatarView.IsCustomForTest && userAvatarView.GlyphForTest.enabled
                    && chat.UserAvatarStatusForTest == ChatTexts.AvatarBrokenStatus
                    && chat.UserAvatarClearButtonForTest.interactable
                    && herAvatarView.IsCustomForTest);
                Check(report, "ui.avatar.storedCorruptRepair", true,
                    chat.ApplyAvatarFileForTest(true, avatarUserPng) && userAvatarView.IsCustomForTest);
                chat.UserAvatarClearButtonForTest.onClick.Invoke();
                Check(report, "ui.avatar.clearUser", true,
                    !userAvatarView.IsCustomForTest
                    && !AvatarStore.HasCustom(AvatarStore.UserKey)
                    && chat.UserAvatarStatusForTest == ChatTexts.AvatarDefaultStatus
                    && !chat.UserAvatarClearButtonForTest.interactable
                    && chat.IsToastVisibleForTest && chat.ToastTextForTest == ChatTexts.AvatarClearedToast);
                Check(report, "ui.avatar.clearKeepsHer", true,
                    herAvatarView.IsCustomForTest && AvatarStore.HasCustom(AvatarStore.KeyForCharacter(chat.ModelId)));
                Check(report, "ui.avatar.repickUser", true,
                    chat.ApplyAvatarFileForTest(true, avatarUserPng)
                    && userAvatarView.IsCustomForTest
                    && AvatarStore.HasCustom(AvatarStore.UserKey));

                // 聊天背景 V2：舞台区（角色背后）4 预设 + 默认 + 自定义图；消息区保持原样
                var bgCardAlphaBefore = chat.MessageCardForTest.color.a;
                var bgCustom = chat.Root.Find("ChatBackground");
                Check(report, "ui.bg.controls", true,
                    chat.BackgroundDefaultButtonForTest != null
                    && chat.BackgroundDarkButtonForTest != null
                    && chat.BackgroundDayButtonForTest != null
                    && chat.BackgroundGradientButtonForTest != null
                    && chat.BackgroundBlackButtonForTest != null
                    && chat.BackgroundPickButtonForTest != null
                    && chat.BackgroundStatusForTest == ChatTexts.BackgroundDefaultStatus
                    && !chat.IsStageBackgroundVisibleForTest
                    && bgCustom == null);
                var bgLarge = Path.Combine(workDir, "ui-bg-large.png");
                var bgSmall = Path.Combine(workDir, "ui-bg-small.png");
                var bgBad = Path.Combine(workDir, "ui-bg-bad.png");
                WriteRectPng(bgLarge, 2200, 1100, new Color32(120, 60, 200, 255));
                WriteRectPng(bgSmall, 80, 120, new Color32(40, 180, 90, 255));
                File.WriteAllText(bgBad, "not an image", new UTF8Encoding(false));

                chat.BackgroundDarkButtonForTest.onClick.Invoke();
                var bgDarkCfg = ChatConfigStore.LoadModelConfig("d1-ui-a");
                var bgDarkTex = chat.StageBackgroundMainTextureForTest as Texture2D;
                var bgDarkPixel = bgDarkTex != null ? bgDarkTex.GetPixel(0, 0) : Color.clear;
                var bgDarkViewport = StageBackgroundViewport(chat);
                var bgCam = Camera.main;
                var bgModel = host.CurrentModel;
                Check(report, "ui.bg.presetDark", true,
                    bgDarkCfg.bgPreset == "dark" && bgDarkCfg.bgLastPreset == "dark"
                    && chat.BackgroundStatusForTest == "当前：深色"
                    && chat.IsStageBackgroundVisibleForTest
                    && chat.StageBackgroundRendererForTest != null
                    && chat.StageBackgroundMaterialForTest != null
                    && chat.StageBackgroundMaterialForTest.renderQueue <= 2000
                    && bgDarkTex != null && bgDarkPixel.b > bgDarkPixel.r
                    && bgDarkViewport.xMin <= 0.02f && bgDarkViewport.xMax >= 0.98f
                    && bgDarkViewport.yMin <= 0.02f && bgDarkViewport.yMax >= 0.98f
                    && bgCam != null && bgModel != null
                    && Vector3.Distance(bgCam.transform.position,
                        chat.StageBackgroundTransformForTest.position)
                        > Vector3.Distance(bgCam.transform.position, bgModel.transform.position)
                    && chat.TitleOutlineEnabledForTest
                    && chat.MessageCardForTest.color.a == bgCardAlphaBefore
                    && chat.MessageViewport != null && chat.InputBar != null);
                chat.BackgroundDayButtonForTest.onClick.Invoke();
                var bgDayTex = chat.StageBackgroundMainTextureForTest as Texture2D;
                var bgDayPixel = bgDayTex != null ? bgDayTex.GetPixel(0, 0) : Color.clear;
                Check(report, "ui.bg.presetDay", true,
                    ChatConfigStore.LoadModelConfig("d1-ui-a").bgPreset == "day"
                    && chat.BackgroundStatusForTest == "当前：日光"
                    && chat.IsStageBackgroundVisibleForTest
                    && bgDayPixel.r > 0.99f && bgDayPixel.g > 0.99f && bgDayPixel.b > 0.99f
                    && chat.TitleOutlineEnabledForTest
                    && chat.MessageCardForTest.color.a == bgCardAlphaBefore);
                chat.BackgroundGradientButtonForTest.onClick.Invoke();
                var bgGradientTex = chat.StageBackgroundMainTextureForTest as Texture2D;
                Check(report, "ui.bg.presetGradient", true,
                    ChatConfigStore.LoadModelConfig("d1-ui-a").bgPreset == "gradient"
                    && chat.BackgroundStatusForTest == "当前：渐变"
                    && chat.IsStageBackgroundVisibleForTest
                    && bgGradientTex != null && bgGradientTex.name == "ChatStageBackgroundGradient"
                    && bgGradientTex.GetPixel(1, 0) != bgGradientTex.GetPixel(1, bgGradientTex.height - 1));
                chat.BackgroundBlackButtonForTest.onClick.Invoke();
                var bgBlackTex = chat.StageBackgroundMainTextureForTest as Texture2D;
                var bgBlackPixel = bgBlackTex != null ? bgBlackTex.GetPixel(0, 0) : Color.clear;
                Check(report, "ui.bg.presetBlack", true,
                    ChatConfigStore.LoadModelConfig("d1-ui-a").bgPreset == "black"
                    && chat.BackgroundStatusForTest == "当前：纯黑"
                    && chat.IsStageBackgroundVisibleForTest
                    && bgBlackPixel.r < 0.02f && bgBlackPixel.g < 0.02f && bgBlackPixel.b < 0.02f
                    && chat.MessageCardForTest.color.a == bgCardAlphaBefore);
                chat.BackgroundDefaultButtonForTest.onClick.Invoke();
                Check(report, "ui.bg.defaultButton", true,
                    ChatConfigStore.LoadModelConfig("d1-ui-a").bgPreset == "default"
                    && ChatConfigStore.LoadModelConfig("d1-ui-a").bgLastPreset == "default"
                    && !chat.IsStageBackgroundVisibleForTest
                    && !chat.TitleOutlineEnabledForTest
                    && chat.BackgroundStatusForTest == ChatTexts.BackgroundDefaultStatus
                    && chat.IsToastVisibleForTest && chat.ToastTextForTest == ChatTexts.BackgroundClearedToast
                    && chat.MessageCardForTest.color.a == bgCardAlphaBefore);
                Check(report, "ui.bg.settingsUntouched", settingsAfterPreset, File.ReadAllText(settingsPath));

                ChatBackgroundPicker.TestPickHandler = (p, c, e) => c();
                chat.PickBackgroundForTest();
                Check(report, "ui.bg.pickCancelNoChange", true,
                    !chat.HasPendingBackgroundPickForTest
                    && ChatConfigStore.LoadModelConfig("d1-ui-a").bgPreset == "default"
                    && !ChatBackgroundStore.HasCustom("d1-ui-a"));
                ChatBackgroundPicker.TestPickHandler = (p, c, e) => e("ERR");
                chat.PickBackgroundForTest();
                Check(report, "ui.bg.pickFailKeeps", true,
                    !chat.HasPendingBackgroundPickForTest
                    && ChatConfigStore.LoadModelConfig("d1-ui-a").bgPreset == "default"
                    && chat.IsToastVisibleForTest && chat.ToastTextForTest == ChatTexts.BackgroundPickFailed);
                ChatBackgroundPicker.TestPickHandler = (p, c, e) => p(bgLarge);
                chat.PickBackgroundForTest();
                var bgCustomCfg = ChatConfigStore.LoadModelConfig("d1-ui-a");
                var bgCustomPath = ChatBackgroundStore.GetImagePath("d1-ui-a");
                var bgTex = chat.BackgroundTextureForTest as Texture2D;
                var bgCustomUv = chat.StageBackgroundUvForTest;
                var bgCustomBounds = chat.StageBackgroundBoundsForTest;
                var bgStageAspect = bgCustomBounds.size.x / Mathf.Max(0.0001f, bgCustomBounds.size.y);
                var bgCanvasAspect = (bgCustomUv.width * bgTex.width)
                    / Mathf.Max(0.0001f, bgCustomUv.height * bgTex.height);
                Check(report, "ui.bg.pickSaved", true,
                    !chat.HasPendingBackgroundPickForTest
                    && bgCustomCfg.bgPreset == "custom"
                    && bgCustomCfg.bgLastPreset == "default"
                    && chat.BackgroundStatusForTest == ChatTexts.BackgroundCustomStatus
                    && !string.IsNullOrEmpty(bgCustomPath) && File.Exists(bgCustomPath)
                    && bgCustomPath.StartsWith(Path.GetFullPath(Path.Combine(chatRoot, "backgrounds")),
                        StringComparison.OrdinalIgnoreCase)
                    && bgTex != null && bgTex.width == 1280 && bgTex.height == 640
                    && chat.IsStageBackgroundVisibleForTest
                    && chat.StageBackgroundMainTextureForTest == bgTex
                    && bgCustomUv.x >= 0f && bgCustomUv.y >= 0f
                    && bgCustomUv.xMax <= 1.001f && bgCustomUv.yMax <= 1.001f
                    && (bgCustomUv.width < 0.999f || bgCustomUv.height < 0.999f)
                    && Mathf.Abs((bgCustomUv.x + bgCustomUv.width * 0.5f) - 0.5f) < 0.01f
                    && Mathf.Abs((bgCustomUv.y + bgCustomUv.height * 0.5f) - 0.5f) < 0.01f
                    && Mathf.Abs(bgCanvasAspect - bgStageAspect) < 0.02f
                    && chat.MessageCardForTest.color.a == bgCardAlphaBefore
                    && File.Exists(ChatBackgroundStore.MetadataPath)
                    && File.Exists(ChatBackgroundStore.MetadataPath + ".bak"));
                var bgCustomBytes = File.ReadAllBytes(bgCustomPath);
                var bgCfgJson = File.ReadAllText(ChatConfigStore.ModelConfigPath("d1-ui-a"));
                Check(report, "ui.bg.customStored", true,
                    bgCustomBytes.Length > 2 && bgCustomBytes[0] == 0xFF && bgCustomBytes[1] == 0xD8
                    && !bgCfgJson.Contains(".jpg") && !bgCfgJson.Contains("backgrounds")
                    && !bgCfgJson.Contains("base64")
                    && !File.Exists(bgLarge)
                    && !File.Exists(ChatBackgroundStore.MetadataPath + ".tmp"));
                Check(report, "ui.bg.settingsUntouchedCustom", settingsAfterPreset,
                    File.ReadAllText(settingsPath));

                var bgDecode = chat.ApplyBackgroundFileForTest(bgBad);
                Check(report, "ui.bg.decodeFailKeeps", true,
                    !bgDecode
                    && chat.IsToastVisibleForTest && chat.ToastTextForTest == ChatTexts.BackgroundDecodeFailed
                    && ChatConfigStore.LoadModelConfig("d1-ui-a").bgPreset == "custom"
                    && ChatBackgroundStore.GetImagePath("d1-ui-a") == bgCustomPath
                    && chat.BackgroundTextureForTest != null
                    && chat.IsStageBackgroundVisibleForTest);
                ChatBackgroundPicker.TestPickHandler = (p, c, e) => c();
                chat.PickBackgroundForTest();
                Check(report, "ui.bg.pickCancelKeepsCustom", true,
                    ChatConfigStore.LoadModelConfig("d1-ui-a").bgPreset == "custom"
                    && ChatBackgroundStore.GetImagePath("d1-ui-a") == bgCustomPath);
                chat.BackgroundDarkButtonForTest.onClick.Invoke();
                Check(report, "ui.bg.presetKeepsFile", true,
                    ChatConfigStore.LoadModelConfig("d1-ui-a").bgPreset == "dark"
                    && ChatBackgroundStore.HasCustom("d1-ui-a"));
                var bgCustomAgain = chat.ApplyBackgroundFileForTest(bgSmall);
                var bgSmallTex = chat.BackgroundTextureForTest as Texture2D;
                var bgSmallUv = chat.StageBackgroundUvForTest;
                var bgSmallBounds = chat.StageBackgroundBoundsForTest;
                var bgSmallAspect = bgSmallBounds.size.x / Mathf.Max(0.0001f, bgSmallBounds.size.y);
                var bgSmallCanvasAspect = (bgSmallUv.width * bgSmallTex.width)
                    / Mathf.Max(0.0001f, bgSmallUv.height * bgSmallTex.height);
                Check(report, "ui.bg.customAgainFromDark", true,
                    bgCustomAgain
                    && ChatConfigStore.LoadModelConfig("d1-ui-a").bgPreset == "custom"
                    && ChatConfigStore.LoadModelConfig("d1-ui-a").bgLastPreset == "dark"
                    && bgSmallTex != null && bgSmallTex.width == 80 && bgSmallTex.height == 120
                    && chat.IsStageBackgroundVisibleForTest
                    && Mathf.Abs(bgSmallCanvasAspect - bgSmallAspect) < 0.02f);
                var bgCorruptPath = ChatBackgroundStore.GetImagePath("d1-ui-a");
                File.WriteAllText(bgCorruptPath, "corrupt", new UTF8Encoding(false));
                File.WriteAllText(bgCorruptPath + ".bak", "corrupt", new UTF8Encoding(false));
                chat.Close();
                Check(report, "ui.bg.closeHidesStage", false, chat.IsStageBackgroundVisibleForTest);
                chat.Open();
                var bgFallbackCfg = ChatConfigStore.LoadModelConfig("d1-ui-a");
                var bgFallbackTex = chat.StageBackgroundMainTextureForTest as Texture2D;
                var bgFallbackPixel = bgFallbackTex != null ? bgFallbackTex.GetPixel(0, 0) : Color.clear;
                Check(report, "ui.bg.corruptFallback", true,
                    bgFallbackCfg.bgPreset == "dark" && bgFallbackCfg.bgLastPreset == "dark"
                    && chat.IsStageBackgroundVisibleForTest
                    && bgFallbackPixel.b > bgFallbackPixel.r
                    && chat.BackgroundStatusForTest == "当前：深色"
                    && chat.IsToastVisibleForTest
                    && chat.ToastTextForTest == ChatTexts.BackgroundBrokenFallback);
                chat.ClickMenuForTest();
                chat.BackgroundDefaultButtonForTest.onClick.Invoke();
                var bgAfterClearCfg = ChatConfigStore.LoadModelConfig("d1-ui-a");
                Check(report, "ui.bg.defaultClearsCustom", true,
                    bgAfterClearCfg.bgPreset == "default" && bgAfterClearCfg.bgLastPreset == "default"
                    && !ChatBackgroundStore.HasCustom("d1-ui-a")
                    && !File.Exists(bgCorruptPath)
                    && !chat.IsStageBackgroundVisibleForTest
                    && chat.BackgroundStatusForTest == ChatTexts.BackgroundDefaultStatus
                    && chat.MessageCardForTest.color.a == bgCardAlphaBefore);
                ChatBackgroundPicker.ResetTestHooks();

                // 自由 prompt UI：勾选+多行/提示/保存生效/空回退/未勾选回退
                var freePromptInput = chat.FreePromptInputForTest;
                var freePromptToggle = chat.FreePromptToggleButtonForTest;
                var freeHintFound = chat.SettingsCardForTest.GetComponentsInChildren<Text>(true)
                    .Any(t => t != null && t.text == ChatTexts.FreePromptHint);
                Check(report, "ui.freePrompt.controls", true,
                    freePromptInput != null && freePromptToggle != null
                    && freePromptInput.lineType == InputField.LineType.MultiLineNewline
                    && freeHintFound && ChatTexts.FreePromptHint.Contains("整体替换")
                    && freePromptInput.text == string.Empty
                    && !ChatConfigStore.LoadModelConfig("d1-ui-a").persona.freePromptEnabled);
                var freeHistBefore = ChatConfigStore.LoadHistory("d1-ui-a").Count;
                var freeSessionBefore = ChatConfigStore.CurrentSessionId("d1-ui-a");
                var freeTitleBefore = chat.TitleText;
                freePromptToggle.onClick.Invoke();
                freePromptInput.text = "自由系统提示\n不加规则";
                chat.SaveSettingsButtonForTest.onClick.Invoke();
                var freeSavedCfg = ChatConfigStore.LoadModelConfig("d1-ui-a");
                Check(report, "ui.freePrompt.saved", true,
                    freeSavedCfg.persona.freePrompt == "自由系统提示\n不加规则"
                    && freeSavedCfg.persona.freePromptEnabled
                    && chat.SettingsStatusForTest == ChatTexts.SavedToast
                    && ChatConfigStore.LoadHistory("d1-ui-a").Count == freeHistBefore
                    && ChatConfigStore.CurrentSessionId("d1-ui-a") == freeSessionBefore
                    && chat.TitleText == freeTitleBefore);
                Check(report, "ui.freePrompt.settingsUntouched", settingsAfterPreset,
                    File.ReadAllText(settingsPath));
                chat.SettingsCloseButtonForTest.onClick.Invoke();
                lock (queueLock) queue.Enqueue(MockResponse.Json(
                    "{\"choices\":[{\"message\":{\"content\":\"自由回复\"}}]}"));
                chat.SetInputTextForTest("自由测试");
                chat.ClickSendForTest();
                chat.PumpForTest(5000);
                Check(report, "ui.freePrompt.requestExact", true,
                    server.LastRequest != null
                    && server.LastRequest.Body.Contains(
                        "\"role\":\"system\",\"content\":\"自由系统提示\\n不加规则\"")
                    && !server.LastRequest.Body.Contains("薇薇安")
                    && !server.LastRequest.Body.Contains("规则：")
                    && !server.LastRequest.Body.Contains("害羞")
                    && !server.LastRequest.Body.Contains("开心预设")
                    && !server.LastRequest.Body.Contains("说话风格"));
                chat.ClickMenuForTest();
                chat.FreePromptInputForTest.text = string.Empty;
                chat.SaveSettingsButtonForTest.onClick.Invoke();
                var freeEmptyCfg = ChatConfigStore.LoadModelConfig("d1-ui-a");
                Check(report, "ui.freePrompt.emptySave", true,
                    freeEmptyCfg.persona.freePrompt == string.Empty
                    && freeEmptyCfg.persona.freePromptEnabled
                    && chat.SettingsStatusForTest == ChatTexts.FreePromptEmptyFallbackToast);
                chat.SettingsCloseButtonForTest.onClick.Invoke();
                lock (queueLock) queue.Enqueue(MockResponse.Json(
                    "{\"choices\":[{\"message\":{\"content\":\"回退回复\"}}]}"));
                chat.SetInputTextForTest("回退测试");
                chat.ClickSendForTest();
                chat.PumpForTest(5000);
                Check(report, "ui.freePrompt.emptyFallsBackAuto", true,
                    server.LastRequest != null
                    && server.LastRequest.Body.Contains("你是\\\"薇薇安\\\"")
                    && server.LastRequest.Body.Contains("规则：")
                    && server.LastRequest.Body.Contains("害羞")
                    && server.LastRequest.Body.Contains("开心预设")
                    && !server.LastRequest.Body.Contains("自由系统提示"));
                chat.ClickMenuForTest();
                chat.FreePromptInputForTest.text = string.Empty;
                chat.FreePromptToggleButtonForTest.onClick.Invoke();
                chat.SaveSettingsButtonForTest.onClick.Invoke();
                var freeOffCfg = ChatConfigStore.LoadModelConfig("d1-ui-a");
                Check(report, "ui.freePrompt.uncheckedSaved", true,
                    freeOffCfg.persona.freePrompt == string.Empty
                    && !freeOffCfg.persona.freePromptEnabled
                    && chat.SettingsStatusForTest == ChatTexts.SavedToast);

                // 密钥掩码 + 清除立即保存
                chat.SetApiKeyEditingForTest(true);
                chat.SetApiKeyTextForTest("sk-to-clear");
                chat.ClearKeyButtonForTest.onClick.Invoke();
                Check(report, "ui.settings.keyClearField", "", chat.ApiKeyInputForTest.text);
                Check(report, "ui.settings.keyClearValue", "", chat.ApiKeyValueForTest);
                Check(report, "ui.settings.keyClearStored", "", ChatConfigStore.LoadLlm().apiKey);
                Check(report, "ui.settings.keyClearStatus", ChatTexts.KeyClearedToast, chat.SettingsStatusForTest);
                chat.SetApiKeyEditingForTest(true);
                chat.SetApiKeyTextForTest("sk-ui-secret-123");
                chat.SaveSettingsButtonForTest.onClick.Invoke();
                Check(report, "ui.settings.keyMaskedBeforeFetch", true,
                    chat.ApiKeyInputForTest.text == SecretKeyField.Mask
                    && chat.ApiKeyValueForTest == "sk-ui-secret-123"
                    && ChatConfigStore.LoadLlm().apiKey == "sk-ui-secret-123");

                // 获取模型列表与失败可手填
                chat.FetchModelsButtonForTest.onClick.Invoke();
                chat.PumpForTest(4000);
                Check(report, "ui.models.fetched", "model-a,model-b",
                    string.Join(",", chat.FetchedModelsForTest()));
                Check(report, "ui.models.fetchUsesRealKey", "Bearer sk-ui-secret-123",
                    server.LastRequest != null ? server.LastRequest.Header("Authorization") : string.Empty);
                Check(report, "ui.models.fetchLeavesKeyMasked", true,
                    chat.ApiKeyInputForTest.text == SecretKeyField.Mask
                    && chat.ApiKeyValueForTest == "sk-ui-secret-123");
                Check(report, "ui.models.status", "可用模型 2 个", chat.ModelsStatusForTest);
                Check(report, "ui.models.listShown", true,
                    chat.ModelsListRootForTest.gameObject.activeSelf && chat.ModelChipCountForTest == 2);
                Check(report, "ui.models.chipClick", true,
                    chat.ClickModelChipForTest(1) && chat.ApiModelInputForTest.text == "model-b");
                chat.ApiModelInputForTest.text = "svc-model";
                var savedHandler = server.Handler;
                server.Handler = req => MockResponse.Json("{\"error\":{\"message\":\"down\"}}", 500);
                chat.FetchModelsButtonForTest.onClick.Invoke();
                chat.PumpForTest(4000);
                Check(report, "ui.models.failedCard", true,
                    chat.IsErrorCardVisible && chat.ModelsStatusForTest == string.Empty
                    && chat.ErrorCardTitleForTest == ChatTexts.FetchModelsErrorTitle
                    && chat.ErrorCardMessageForTest.Contains("HTTP 500"));
                Check(report, "ui.models.failedCardTop", true,
                    chat.ErrorCardRootForTest.GetSiblingIndex() == chat.Root.childCount - 1);
                chat.ErrorCardCloseButtonForTest.onClick.Invoke();
                Check(report, "ui.models.failedCardClosed", true,
                    !chat.IsErrorCardVisible && chat.IsSettingsOpen
                    && chat.SettingsCardForTest.gameObject.activeInHierarchy
                    && chat.FetchModelsButtonForTest.gameObject.activeInHierarchy);
                server.Handler = savedHandler;

                // 发送流程：输入清空/正在输入/发送禁用/剥离 token/气泡左右/请求体/动作执行
                chat.SettingsCloseButtonForTest.onClick.Invoke();
                Check(report, "ui.settings.closed", false, chat.IsSettingsOpen);
                var requestsBefore = server.RequestCount;
                chat.SetInputTextForTest("你好");
                chat.ClickSendForTest();
                Check(report, "ui.send.inputCleared", "", chat.CurrentInputText);
                Check(report, "ui.send.typing", true, chat.IsTypingVisible);
                Check(report, "ui.send.sendDisabled", false, chat.SendInteractable);
                var histDuring = ChatConfigStore.LoadHistory("d1-ui-a");
                Check(report, "ui.send.userStored", "user|你好",
                    histDuring.Last().role + "|" + histDuring.Last().content);
                chat.PumpForTest(5000);
                Check(report, "ui.send.requestSent", requestsBefore + 1, server.RequestCount);
                Check(report, "ui.send.requestSystem", true,
                    server.LastRequest.Body.Contains("你是\\\"薇薇安\\\"。温柔的大姐姐")
                    && server.LastRequest.Body.Contains("说话风格：轻声细语")
                    && server.LastRequest.Body.Contains("害羞")
                    && server.LastRequest.Body.Contains("拜拜")
                    && server.LastRequest.Body.Contains("开心预设")
                    && server.LastRequest.Header("Authorization") == "Bearer sk-ui-secret-123");
                Check(report, "ui.send.typingHidden", false, chat.IsTypingVisible);
                Check(report, "ui.send.sendEnabled", true, chat.SendInteractable);
                var histAfter = ChatConfigStore.LoadHistory("d1-ui-a");
                Check(report, "ui.send.assistantClean", "assistant|你好呀",
                    histAfter.Last().role + "|" + histAfter.Last().content);
                var rendered = chat.RenderedMessagesForTest();
                Check(report, "ui.send.bubbles", true, rendered.Count >= 3);
                var lastAssistant = rendered.LastOrDefault(r => r.Role == "assistant");
                var lastUser = rendered.LastOrDefault(r => r.Role == "user");
                Check(report, "ui.send.bubbleSides", true,
                    lastAssistant != null && lastAssistant.Left && lastAssistant.Content == "你好呀"
                    && lastUser != null && !lastUser.Left && lastUser.Content == "你好"
                    && !lastAssistant.RichText
                    && lastAssistant.Alpha >= 0.88f && lastAssistant.Alpha <= 0.96f
                    && lastUser.Alpha >= 0.88f && lastUser.Alpha <= 0.96f);
                var bubbleImages2 = chat.Root.GetComponentsInChildren<Image>(true)
                    .Where(i => i != null && i.name == "Bubble").ToList();
                var leftBubble = bubbleImages2.FirstOrDefault(i =>
                    i.transform.parent.name.EndsWith("Row", StringComparison.Ordinal)
                    && i.rectTransform.anchorMin.x < 0.5f);
                var rightBubble = bubbleImages2.FirstOrDefault(i =>
                    i.transform.parent.name.EndsWith("Row", StringComparison.Ordinal)
                    && i.rectTransform.anchorMin.x > 0.5f);
                Check(report, "ui.bubble.unifiedBlue", true,
                    leftBubble != null && rightBubble != null
                    && leftBubble.rectTransform.anchorMin.x == 0f
                    && rightBubble.rectTransform.anchorMin.x == 1f
                    && ColorDistance(leftBubble.color, rightBubble.color) < 0.001f
                    && leftBubble.color.b > leftBubble.color.r + 0.15f
                    && leftBubble.color.a >= 0.88f);
                Check(report, "ui.send.actions", true,
                    expressions != null && (expressions.IsFlashing || expressions.HasActiveExpression)
                    && presetRunner != null && presetRunner.IsActive);
                Check(report, "ui.send.noManualWrites", true,
                    SettingsStore.Current.manualExpressions.Count == 0
                    && string.IsNullOrEmpty(SettingsStore.Current.manualMotion)
                    && File.ReadAllText(settingsPath) == settingsAfterPreset);
                Check(report, "ui.send.mouthTalking", true, mouth != null && mouth.IsTalking);

                // 关闭恢复：动作/预设/mouth/守卫/挂件/气泡/戳
                chat.Close();
                Check(report, "ui.close.closed", false, chat.IsOpen);
                Check(report, "ui.close.guardOff", false, ChatSessionState.Active);
                Check(report, "ui.close.presetEnded", false, presetRunner != null && presetRunner.IsActive);
                Check(report, "ui.close.flashCancelled", false, expressions != null && expressions.IsFlashing);
                Check(report, "ui.close.mouthStopped", false, mouth != null && mouth.IsTalking);
                Check(report, "ui.close.statusWidgetRestored", true, statusWidget.activeSelf);
                if (bubble != null)
                {
                    bubble.Show("关闭后恢复气泡", 4f);
                    Check(report, "ui.close.bubbleRestored", "关闭后恢复气泡", bubble.CurrentText);
                    bubble.HideImmediate();
                }

                if (interact != null) interact.PokeZone(PetZone.Face);
                Check(report, "ui.close.pokeRestored", true,
                    interact != null && interact.LastZone == PetZone.Face
                    && !string.IsNullOrEmpty(interact.LastLine));
                Check(report, "ui.close.sleepAwake", "awake", sleep.Stage);

                // 重新打开：人设/历史/开场白/窗口
                panel.Open();
                panel.SelectGroup("互动");
                panel.ClickChatEntryForTest();
                Check(report, "ui.reopen.chatOpen", true, chat.IsOpen);
                Check(report, "ui.reopen.title", "薇薇安", chat.TitleText);
                Check(report, "ui.reopen.histKept", true,
                    ChatConfigStore.LoadHistory("d1-ui-a").Count == histAfter.Count);
                chat.Close();

                // 清空历史（只清历史不动人设）+ 重开插入开场白
                chat.Open();
                chat.ClickMenuForTest();
                chat.ClearHistoryButtonForTest.onClick.Invoke();
                chat.ConfirmForTest();
                Check(report, "ui.history.clearStatus", ChatTexts.HistoryClearedToast, chat.SettingsStatusForTest);
                Check(report, "ui.history.cleared", 0, ChatConfigStore.LoadHistory("d1-ui-a").Count);
                Check(report, "ui.history.personaKept", "薇薇安",
                    ChatConfigStore.LoadModelConfig("d1-ui-a").persona.name);
                chat.Close();
                chat.Open();
                Check(report, "ui.history.greetingAgain", "assistant|你来啦",
                    ChatConfigStore.LoadHistory("d1-ui-a").Count == 1
                        ? ChatConfigStore.LoadHistory("d1-ui-a")[0].role + "|"
                          + ChatConfigStore.LoadHistory("d1-ui-a")[0].content
                        : "count=" + ChatConfigStore.LoadHistory("d1-ui-a").Count);

                // 动作开关关：提示词不带词表且不执行，文字仍剥掉
                chat.ClickMenuForTest();
                chat.ExprToggleButtonForTest.onClick.Invoke();
                Check(report, "ui.exprOff.saved", false,
                    ChatConfigStore.LoadModelConfig("d1-ui-a").exprControl);
                chat.CloseSettings();
                var motionBeforeExprOff = motion.CurrentAction;
                var autoMotionBeforeExprOff = motion.IsAutoIdleAction;
                lock (queueLock) queue.Enqueue(MockResponse.Json(
                    "{\"choices\":[{\"message\":{\"content\":\"好啊〔害羞〕〔拜拜〕〔预设:开心预设〕\"}}]}"));
                chat.SetInputTextForTest("关开关");
                chat.ClickSendForTest();
                chat.PumpForTest(5000);
                Check(report, "ui.exprOff.stripped", "好啊",
                    ChatConfigStore.LoadHistory("d1-ui-a").Last().content);
                Check(report, "ui.exprOff.notExecuted", true,
                    expressions != null && !expressions.IsFlashing
                    && !expressions.HasActiveExpression && !presetRunner.IsActive
                    && motion.CurrentAction == motionBeforeExprOff
                    && motion.IsAutoIdleAction == autoMotionBeforeExprOff);
                chat.ClickMenuForTest();
                chat.ExprToggleButtonForTest.onClick.Invoke();
                Check(report, "ui.exprOn.saved", true,
                    ChatConfigStore.LoadModelConfig("d1-ui-a").exprControl);
                chat.CloseSettings();

                // 兼容〔原名（标签）〕+ 缺失预设跳过
                lock (queueLock) queue.Enqueue(MockResponse.Json(
                    "{\"choices\":[{\"message\":{\"content\":\"好〔" + exprName + "（害羞）〕〔预设:不存在〕\"}}]}"));
                chat.SetInputTextForTest("兼容标签");
                chat.ClickSendForTest();
                chat.PumpForTest(5000);
                var compatHist = ChatConfigStore.LoadHistory("d1-ui-a");
                Check(report, "ui.compat.stripped", "好", compatHist.Last().content);
                Check(report, "ui.compat.executed", true,
                    expressions != null && expressions.IsFlashing);
                Check(report, "ui.compat.missingPresetIgnored", false, presetRunner.IsActive);
                expressions.CancelFlash();
                chat.Close();
                chat.Open();

                // 待机池实际过滤「加载*」表情（聊天中不触发加载表情）
                var idlePrevExpr = new List<string>(SettingsStore.Current.idleExpressions);
                var idlePrevMotion = new List<string>(SettingsStore.Current.idleMotions);
                var idlePrevSmile = new List<string>(SettingsStore.Current.idleSmiles);
                SettingsStore.Current.idleExpressions = new List<string> { "加载中" };
                SettingsStore.Current.idleMotions = new List<string>();
                SettingsStore.Current.idleSmiles = new List<string>();
                SettingsStore.Current.autoMode = true;
                SettingsStore.Current.idleActionsEnabled = true;
                if (idleActions != null)
                {
                    idleActions.RequestNextActionForTest();
                    InvokePrivate(idleActions, "Update");
                }

                Check(report, "ui.guard.idlePoolNoLoading", true,
                    expressions.SelectedName != "加载中"
                    && (idleActions == null || idleActions.LastAction != "加载中"));
                SettingsStore.Current.idleExpressions = idlePrevExpr;
                SettingsStore.Current.idleMotions = idlePrevMotion;
                SettingsStore.Current.idleSmiles = idlePrevSmile;

                // 空回复
                lock (queueLock) queue.Enqueue(MockResponse.Json(
                    "{\"choices\":[{\"message\":{\"content\":\"\"}}]}"));
                chat.SetInputTextForTest("空回复");
                chat.ClickSendForTest();
                chat.PumpForTest(5000);
                Check(report, "ui.send.emptyReply", "……",
                    ChatConfigStore.LoadHistory("d1-ui-a").Last().content);

                // 401 错误进历史/可读气泡
                lock (queueLock) queue.Enqueue(MockResponse.Json(
                    "{\"error\":{\"message\":\"bad key\"}}", 401));
                chat.SetInputTextForTest("错误测试");
                chat.ClickSendForTest();
                chat.PumpForTest(5000);
                var errHist = ChatConfigStore.LoadHistory("d1-ui-a");
                Check(report, "ui.send.errorBubble", true,
                    errHist.Last().role == "assistant"
                    && errHist.Last().content.StartsWith("（出错了：HTTP 401:", StringComparison.Ordinal)
                    && chat.SendInteractable && !chat.IsTypingVisible);
                Check(report, "ui.send.errorClearsInput", "", chat.CurrentInputText);

                // 配置缺失：可读错误、输入不丢、不发请求
                ChatConfigStore.SaveLlm(new LlmConfig
                {
                    baseUrl = server.BaseUrl, apiKey = "sk-ui-secret-123", model = ""
                });
                var reqBeforeValidation = server.RequestCount;
                chat.SetInputTextForTest("保留我");
                chat.ClickSendForTest();
                Check(report, "ui.send.validationKeepsInput", "保留我", chat.CurrentInputText);
                Check(report, "ui.send.validationNoRequest", reqBeforeValidation, server.RequestCount);
                var valHist = ChatConfigStore.LoadHistory("d1-ui-a");
                Check(report, "ui.send.validationErrorHist", true,
                    valHist.Last().content.Contains(ChatTexts.NoModel));
                Check(report, "ui.send.validationErrorCard", true,
                    chat.IsErrorCardVisible
                    && chat.ErrorCardTitleForTest == ChatTexts.SendErrorTitle
                    && chat.ErrorCardMessageForTest == ChatTexts.NoModel
                    && chat.ErrorCardRootForTest.GetSiblingIndex() == chat.Root.childCount - 1);
                var kbForError = Mathf.Round((chat.Root.rect.height > 10f ? chat.Root.rect.height : 1920f) * 0.3f);
                chat.SetKeyboardInsetForTest(kbForError);
                Check(report, "ui.errorCard.avoidsKeyboard", true,
                    chat.ErrorCardBottomMarginForTest >= kbForError - 1f);
                chat.ClearKeyboardInsetForTest();
                chat.ErrorCardCloseButtonForTest.onClick.Invoke();
                Check(report, "ui.send.validationCardClosed", false, chat.IsErrorCardVisible);
                chat.ShowErrorCard(ChatTexts.SendErrorTitle, ChatTexts.NoBaseUrl);
                chat.ShowErrorCard(ChatTexts.FetchModelsErrorTitle, "替换内容");
                var cardRoots = chat.Root.Cast<Transform>()
                    .Select(t => t.name == "ErrorCardOverlay").ToList();
                Check(report, "ui.errorCard.reuseNoStack", true,
                    chat.IsErrorCardVisible && chat.ErrorCardTitleForTest == ChatTexts.FetchModelsErrorTitle
                    && chat.ErrorCardMessageForTest == "替换内容"
                    && cardRoots.Count(n => n) == 1
                    && chat.ErrorCardRootForTest.GetSiblingIndex() == chat.Root.childCount - 1);
                chat.CloseErrorCard();
                Check(report, "ui.errorCard.closeKeepsChat", true,
                    !chat.IsErrorCardVisible && chat.IsOpen && !chat.IsSettingsOpen
                    && chat.CurrentInputText == "保留我");
                ChatConfigStore.SaveLlm(new LlmConfig
                {
                    baseUrl = server.BaseUrl, apiKey = "sk-ui-secret-123", model = "svc-model"
                });
                chat.SetInputTextForTest(string.Empty);

                // IME 组合输入中不发送
                var histBeforeIme = ChatConfigStore.LoadHistory("d1-ui-a").Count;
                chat.SetImeComposingForTest(true);
                chat.SetInputTextForTest("组合中");
                chat.ChatInputField.onSubmit.Invoke("组合中");
                Check(report, "ui.ime.notSent", histBeforeIme,
                    ChatConfigStore.LoadHistory("d1-ui-a").Count);
                Check(report, "ui.ime.inputKept", "组合中", chat.CurrentInputText);
                chat.SetImeComposingForTest(false);
                chat.SetInputTextForTest(string.Empty);

                // 等待中取消：清 busy/还原草稿/回滚用户消息
                var baselineCount = ChatConfigStore.LoadHistory("d1-ui-a").Count;
                server.Handler = req => MockResponse.Json(
                    "{\"choices\":[{\"message\":{\"content\":\"迟到\"}}]}", 200, 1200);
                chat.SetInputTextForTest("取消我");
                chat.ClickSendForTest();
                Check(report, "ui.cancel.typing", true, chat.IsTypingVisible);
                chat.ClickCancelForTest();
                Check(report, "ui.cancel.typingHidden", false, chat.IsTypingVisible);
                Check(report, "ui.cancel.sendEnabled", true, chat.SendInteractable);
                Check(report, "ui.cancel.draftRestored", "取消我", chat.CurrentInputText);
                Check(report, "ui.cancel.histRollback", baselineCount,
                    ChatConfigStore.LoadHistory("d1-ui-a").Count);
                Check(report, "ui.cancel.busyReleased", false, chat.Service.Busy);
                Thread.Sleep(1400);

                // 等待中关闭：取消请求、保留草稿、清 busy
                server.Handler = req => MockResponse.Json(
                    "{\"choices\":[{\"message\":{\"content\":\"迟到\"}}]}", 200, 1200);
                chat.SetInputTextForTest("关闭我");
                chat.ClickSendForTest();
                chat.Close();
                Check(report, "ui.closeWhileWait.closed", false, chat.IsOpen);
                Check(report, "ui.closeWhileWait.draft", "关闭我", chat.CurrentInputText);
                Check(report, "ui.closeWhileWait.busy", false, chat.Service.Busy);
                Check(report, "ui.closeWhileWait.noUserHist", baselineCount,
                    ChatConfigStore.LoadHistory("d1-ui-a").Count);
                Thread.Sleep(1400);

                // 恢复默认 handler
                server.Handler = req =>
                {
                    if (req.Path.EndsWith("/models", StringComparison.Ordinal))
                    {
                        return MockResponse.Json("{\"data\":[{\"id\":\"model-a\"},{\"id\":\"model-b\"}]}");
                    }

                    lock (queueLock)
                    {
                        if (queue.Count > 0) return queue.Dequeue();
                    }

                    return MockResponse.Json(
                        "{\"choices\":[{\"message\":{\"content\":\"好的\"}}]}");
                };

                // 分区线拖动/钳制/持久化/双击恢复/键盘
                chat.Open();
                chat.SetInputTextForTest(string.Empty);
                var beforeModelH = chat.ModelArea.sizeDelta.y;
                var beforeDividerY = chat.Divider.anchoredPosition.y;
                chat.BeginDividerDragForTest();
                chat.DragDividerByForTest(180f);
                chat.EndDividerDragForTest();
                Check(report, "ui.divider.dragUpMovesUp", true,
                    chat.SplitRatio < 0.48f && chat.ModelArea.sizeDelta.y < beforeModelH
                    && chat.Divider.anchoredPosition.y > beforeDividerY);
                var savedRatio = ChatConfigStore.SplitRatioFor("d1-ui-a");
                Check(report, "ui.divider.saved", true, Mathf.Abs(savedRatio - chat.SplitRatio) < 0.002f);
                chat.BeginDividerDragForTest();
                chat.DragDividerByForTest(99999f);
                chat.EndDividerDragForTest();
                Check(report, "ui.divider.minClamp", ChatConfigStore.MinSplitRatio, chat.SplitRatio);
                chat.DoubleTapDividerForTest();
                Check(report, "ui.divider.doubleTapReset", ChatConfigStore.DefaultSplitRatio, chat.SplitRatio);
                var dragGo = new GameObject("D1DividerDragTest", typeof(RectTransform));
                var dragParent = dragGo.GetComponent<RectTransform>();
                dragParent.sizeDelta = new Vector2(400f, 400f);
                var drag = dragGo.AddComponent<ChatDividerDrag>();
                drag.Configure(dragParent);
                var doubleTaps = 0;
                drag.DoubleTap += () => doubleTaps++;
                var ped = new PointerEventData(EventSystem.current)
                {
                    position = RectTransformUtility.WorldToScreenPoint(null, dragParent.TransformPoint(Vector3.zero))
                };
                drag.OnPointerDown(ped);
                drag.OnPointerUp(ped);
                drag.OnPointerDown(ped);
                Check(report, "ui.divider.doubleTapPointer", 1, doubleTaps);
                UnityEngine.Object.DestroyImmediate(dragGo);
                Check(report, "ui.divider.resetSaved", ChatConfigStore.DefaultSplitRatio,
                    ChatConfigStore.SplitRatioFor("d1-ui-a"));
                chat.BeginDividerDragForTest();
                chat.DragDividerByForTest(-99999f);
                chat.EndDividerDragForTest();
                Check(report, "ui.divider.maxClamp", ChatConfigStore.MaxSplitRatio, chat.SplitRatio);
                chat.DoubleTapDividerForTest();
                var viewportBeforeKb = chat.MessageViewportHeight;
                var modelBeforeKb = chat.ModelArea.sizeDelta.y;
                var dividerBeforeKb = chat.Divider.anchoredPosition.y;
                var inputBeforeKb = chat.InputBottomOffset;
                var rootH = chat.Root.rect.height > 10f ? chat.Root.rect.height : 1920f;
                var kbHeight = Mathf.Round(rootH * 0.25f);
                chat.SetKeyboardInsetForTest(kbHeight);
                Check(report, "ui.keyboard.modelShrinks", true,
                    chat.ModelArea.sizeDelta.y < modelBeforeKb);
                Check(report, "ui.keyboard.viewportShrinks", true,
                    chat.MessageViewportHeight < viewportBeforeKb
                    && chat.MessageViewportHeight > 0f);
                Check(report, "ui.keyboard.dividerMovesUp", true,
                    chat.Divider.anchoredPosition.y > dividerBeforeKb);
                Check(report, "ui.keyboard.inputMovesUp", true,
                    chat.InputBottomOffset > inputBeforeKb + kbHeight - 1f);
                chat.ClearKeyboardInsetForTest();
                Check(report, "ui.keyboard.restored", true,
                    Mathf.Abs(chat.ModelArea.sizeDelta.y - modelBeforeKb) < 0.5f
                    && Mathf.Abs(chat.MessageViewportHeight - viewportBeforeKb) < 0.5f);

                // 返回键层级：键盘 → 错误卡 → 设置 → 聊天
                chat.ClickMenuForTest();
                chat.SetInputFocusedForTest(true);
                var back1 = chat.HandleBackForTest();
                Check(report, "ui.back.keyboardLayer", true,
                    back1 && chat.IsOpen && chat.IsSettingsOpen);
                chat.ShowErrorCard(ChatTexts.SendErrorTitle, ChatTexts.NoModel);
                var back2 = chat.HandleBackForTest();
                Check(report, "ui.back.errorCardLayer", true,
                    back2 && chat.IsOpen && chat.IsSettingsOpen && !chat.IsErrorCardVisible);
                var back3 = chat.HandleBackForTest();
                Check(report, "ui.back.settingsLayer", true,
                    back3 && chat.IsOpen && !chat.IsSettingsOpen);
                var back4 = chat.HandleBackForTest();
                Check(report, "ui.back.chatLayer", true, back4 && !chat.IsOpen);

                // 分页：200 条历史初始最新 40 + 加载更早，重启保持；分区比例持久化
                var seed = new List<ChatMessage>();
                for (var i = 0; i < 200; i++)
                {
                    seed.Add(new ChatMessage(i % 2 == 0 ? "user" : "assistant", "旧消息" + i));
                }

                ChatConfigStore.SaveHistory("d1-ui-a", seed);
                ChatConfigStore.SaveSplitRatio("d1-ui-a", 0.40f);
                chat.Open();
                Check(report, "ui.page.initial40", 40, chat.ShownMessageCount);
                var avatarLayoutOk = true;
                var avatarRaycastFlag = false;
                var avatarHerCount = 0;
                var avatarUserCount = 0;
                var avatarLayoutCheckCount = Mathf.Min(10, chat.ShownMessageCount);
                for (var ai = 0; ai < avatarLayoutCheckCount; ai++)
                {
                    var av = chat.MessageAvatarForTest(ai);
                    var renderedInfo = chat.RenderedMessagesForTest();
                    if (av == null || ai >= renderedInfo.Count)
                    {
                        avatarLayoutOk = false;
                        continue;
                    }
                    var avRect = (RectTransform)av.transform;
                    if (Mathf.Abs(avRect.sizeDelta.x - 68f) > 0.01f
                        || Mathf.Abs(avRect.sizeDelta.y - 68f) > 0.01f)
                    {
                        avatarLayoutOk = false;
                    }
                    var avGraphics = av.GetComponentsInChildren<Graphic>(true);
                    for (var gi = 0; gi < avGraphics.Length; gi++)
                    {
                        if (avGraphics[gi].raycastTarget) avatarRaycastFlag = true;
                    }
                    var bubbleTransform = av.transform.parent != null
                        ? av.transform.parent.Find("Bubble") : null;
                    var bubbleRect = bubbleTransform as RectTransform;
                    if (bubbleRect == null) { avatarLayoutOk = false; continue; }
                    if (renderedInfo[ai].Left)
                    {
                        avatarHerCount++;
                        if (avRect.anchorMin.x > 0.01f
                            || Mathf.Abs(avRect.anchoredPosition.x - 6f) > 0.01f
                            || Mathf.Abs(bubbleRect.anchoredPosition.x - 88f) > 0.01f
                            || avRect.anchoredPosition.x + avRect.sizeDelta.x > bubbleRect.anchoredPosition.x + 0.01f
                            || bubbleRect.anchoredPosition.x + bubbleRect.sizeDelta.x > chat.Root.rect.width + 0.01f)
                        {
                            avatarLayoutOk = false;
                        }
                    }
                    else
                    {
                        avatarUserCount++;
                        if (avRect.anchorMin.x < 0.99f
                            || Mathf.Abs(avRect.anchoredPosition.x + 6f) > 0.01f
                            || Mathf.Abs(bubbleRect.anchoredPosition.x + 88f) > 0.01f
                            || bubbleRect.anchoredPosition.x > avRect.anchoredPosition.x - avRect.sizeDelta.x + 0.01f)
                        {
                            avatarLayoutOk = false;
                        }
                    }
                }
                Check(report, "ui.avatar.rowsLayout", true,
                    avatarLayoutOk && avatarHerCount >= 2 && avatarUserCount >= 2);
                Check(report, "ui.avatar.rowsNoRaycast", false, avatarRaycastFlag);
                Check(report, "ui.avatar.rowsCustom", true,
                    chat.MessageAvatarForTest(0) != null && chat.MessageAvatarForTest(0).IsCustomForTest
                    && chat.MessageAvatarForTest(1) != null && chat.MessageAvatarForTest(1).IsCustomForTest);
                Check(report, "ui.avatar.rowCopyAfterLayout", true,
                    chat.CopyRenderedMessageForTest(0) && chat.IsToastVisibleForTest);
                Check(report, "ui.page.loadOlderShown", true, chat.HasLoadOlderButton);
                Check(report, "ui.page.newestShown", "旧消息160",
                    chat.RenderedMessagesForTest()[0].Content);
                chat.LoadOlderPage();
                Check(report, "ui.page.next80", 80, chat.ShownMessageCount);
                for (var p = 0; p < 3; p++) chat.LoadOlderPage();
                Check(report, "ui.page.all200", 200, chat.ShownMessageCount);
                Check(report, "ui.page.loadOlderHidden", false, chat.HasLoadOlderButton);
                Check(report, "ui.page.splitRestored", 0.40f, chat.SplitRatio);
                chat.SelectBackgroundPresetForTest(ChatBackgroundStore.PresetDay);
                chat.Close();

                // 切模型隔离：人设/历史/比例/背景按 modelId；切回保持
                host.LoadForTest(weian, weianModel3, "d1-ui-b", "D1B");
                chat.Open();
                chat.ClickMenuForTest();
                Check(report, "ui.modelB.keyHiddenAfterSwitch", true,
                    chat.IsSettingsOpen && chat.ApiKeyInputForTest.text == SecretKeyField.Mask
                    && chat.ApiKeyValueForTest == "sk-ui-secret-123"
                    && !chat.ApiKeyEditingForTest);
                chat.SettingsCloseButtonForTest.onClick.Invoke();
                Check(report, "ui.modelB.id", "d1-ui-b", chat.ModelId);
                Check(report, "ui.modelB.titleFallback", "D1B", chat.TitleText);
                Check(report, "ui.modelB.historyEmpty", 0, chat.ShownMessageCount);
                Check(report, "ui.modelB.splitDefault", 0.48f, chat.SplitRatio);
                Check(report, "ui.bg.modelB.default", true,
                    ChatConfigStore.LoadModelConfig("d1-ui-b").bgPreset == "default"
                    && !chat.IsStageBackgroundVisibleForTest);
                chat.SelectBackgroundPresetForTest(ChatBackgroundStore.PresetDark);
                var bgModelBTex = chat.StageBackgroundMainTextureForTest as Texture2D;
                var bgModelBPixel = bgModelBTex != null ? bgModelBTex.GetPixel(0, 0) : Color.clear;
                Check(report, "ui.bg.modelB.darkSaved", true,
                    ChatConfigStore.LoadModelConfig("d1-ui-b").bgPreset == "dark"
                    && chat.IsStageBackgroundVisibleForTest
                    && bgModelBPixel.b > bgModelBPixel.r);
                Check(report, "ui.avatar.modelB.isolation", true,
                    chat.CharacterAvatarPreviewForTest != null
                    && !chat.CharacterAvatarPreviewForTest.IsCustomForTest
                    && chat.CharacterAvatarPreviewForTest.GlyphForTest.text == "D"
                    && chat.UserAvatarPreviewForTest != null
                    && chat.UserAvatarPreviewForTest.IsCustomForTest
                    && AvatarStore.HasCustom(AvatarStore.UserKey)
                    && !AvatarStore.HasCustom(AvatarStore.KeyForCharacter("d1-ui-b")));

                // 薇薇安：伞关闭在聊天词表且可触发 Param140，取消后恢复；普通表情仍可闪
                var umbBridge = host.GetComponent<ParamBridge>();
                var param140 = umbBridge != null ? umbBridge.Find("Param140") : null;
                var p140Before = param140 != null ? param140.Value : -999f;
                var p140Default = param140 != null ? param140.DefaultValue : -999f;
                var p140FlashTarget = param140 != null
                    ? Mathf.Clamp(param140.DefaultValue + 1f, param140.MinimumValue, param140.MaximumValue)
                    : -999f;
                var reqUmbBefore = server.RequestCount;
                lock (queueLock) queue.Enqueue(MockResponse.Json(
                    "{\"choices\":[{\"message\":{\"content\":\"〔伞关闭〕你好呀\"}}]}"));
                chat.SetInputTextForTest("伞测试");
                chat.ClickSendForTest();
                chat.PumpForTest(5000);
                var umbPromptOk = server.LastRequest != null
                    && server.LastRequest.Body.Contains("伞关闭")
                    && (server.LastRequest.Body.Contains("哭") || server.LastRequest.Body.Contains("害羞"));
                var umbHistory = ChatConfigStore.LoadHistory("d1-ui-b");
                var umbFlashOk = expressions != null && expressions.IsFlashing
                    && expressions.FlashName == "伞关闭"
                    && expressions.FlashTargetIds.Contains("Param140");
                if (expressions != null) expressions.ApplyExpressionFrame();
                var p140During = param140 != null ? param140.Value : -999f;
                if (expressions != null) expressions.CancelFlash();
                var p140AfterCancel = param140 != null ? param140.Value : -999f;
                Check(report, "ui.modelB.umbrellaTokenExecutes",
                    server.RequestCount == reqUmbBefore + 1 && umbPromptOk && umbFlashOk
                    && umbHistory.Count > 0 && umbHistory.Last().content == "你好呀"
                    && param140 != null
                    && Mathf.Abs(p140During - p140FlashTarget) < 0.001f
                    && Mathf.Abs(p140AfterCancel - p140Before) < 0.001f
                    && Mathf.Abs(p140AfterCancel - p140Default) < 0.001f
                    && expressions != null && !expressions.IsFlashing,
                    "prompt=" + umbPromptOk + " flash=" + umbFlashOk
                    + " p140=" + p140Before.ToString("F2") + "->" + p140During.ToString("F2")
                    + "->" + p140AfterCancel.ToString("F2"));
                lock (queueLock) queue.Enqueue(MockResponse.Json(
                    "{\"choices\":[{\"message\":{\"content\":\"好〔害羞〕\"}}]}"));
                chat.SetInputTextForTest("害羞测试");
                chat.ClickSendForTest();
                chat.PumpForTest(5000);
                Check(report, "ui.modelB.otherExpressionStillFlashes",
                    expressions != null && expressions.IsFlashing
                    && expressions.FlashName == "害羞"
                    && expressions.FlashTargetIds.Contains("Param149")
                    && param140 != null && Mathf.Abs(param140.Value - p140Before) < 0.001f,
                    "flash=" + (expressions != null ? expressions.FlashName : "-")
                    + " p140=" + (param140 != null ? param140.Value.ToString("F2") : "n/a"));
                if (expressions != null) expressions.CancelFlash();
                chat.Close();
                host.LoadForTest(dafeiyu, dafeiyuModel3, "d1-ui-a", "D1A");
                chat.Open();
                Check(report, "ui.modelA.titleKept", "薇薇安", chat.TitleText);
                Check(report, "ui.modelA.historyKept", 40, chat.ShownMessageCount);
                Check(report, "ui.modelA.historyOlderShown", true, chat.HasLoadOlderButton);
                Check(report, "ui.modelA.splitKept", 0.40f, chat.SplitRatio);
                var bgModelATex = chat.StageBackgroundMainTextureForTest as Texture2D;
                var bgModelAPixel = bgModelATex != null ? bgModelATex.GetPixel(0, 0) : Color.clear;
                Check(report, "ui.bg.modelA.kept", true,
                    ChatConfigStore.LoadModelConfig("d1-ui-a").bgPreset == "day"
                    && ChatConfigStore.LoadModelConfig("d1-ui-b").bgPreset == "dark"
                    && chat.IsStageBackgroundVisibleForTest
                    && bgModelAPixel.r > 0.99f && bgModelAPixel.g > 0.99f
                    && bgModelAPixel.b > 0.99f);
                chat.SelectBackgroundPresetForTest(ChatBackgroundStore.PresetDefault);
                Check(report, "ui.avatar.modelA.kept", true,
                    chat.CharacterAvatarPreviewForTest != null
                    && chat.CharacterAvatarPreviewForTest.IsCustomForTest
                    && chat.UserAvatarPreviewForTest != null
                    && chat.UserAvatarPreviewForTest.IsCustomForTest
                    && chat.MessageAvatarForTest(0) != null
                    && chat.MessageAvatarForTest(0).IsCustomForTest);
                chat.Close();

                // 发送按钮真实 pointer/raycast：中文+中英混合、键盘开/关、pending 禁用/完成再发
                chat.Open();
                chat.SetInputFocusedForTest(true);
                chat.SetInputTextForTest("big胆");
                var rootHForSend = chat.Root.rect.height > 10f ? chat.Root.rect.height : 1920f;
                chat.SetKeyboardInsetForTest(Mathf.Round(rootHForSend * 0.30f));
                Canvas.ForceUpdateCanvases();
                Check(report, "ui.send.pointerComponent", true,
                    chat.SendButton != null
                    && chat.SendButton.GetComponent<ChatSendPointer>() != null
                    && chat.SendButton.GetComponent<Button>() != null);
                Check(report, "ui.send.raycastKeyboardOpen", true, SendButtonUnobstructed(chat));
                var userBigBefore = ChatConfigStore.LoadHistory("d1-ui-a")
                    .Count(m => m.role == "user" && m.content == "big胆");
                var reqPointerBefore = server.RequestCount;
                lock (queueLock) queue.Enqueue(MockResponse.Json(
                    "{\"choices\":[{\"message\":{\"content\":\"收到\"}}]}"));
                chat.PointerDownSendForTest();
                Check(report, "ui.send.pointerDownImmediate", true,
                    chat.CurrentInputText == "" && chat.IsTypingVisible && !chat.SendInteractable);
                chat.ClickSendForTest();
                chat.PointerDownSendForTest();
                chat.ChatInputField.onSubmit.Invoke("big胆");
                chat.PumpForTest(5000);
                var afterBig = ChatConfigStore.LoadHistory("d1-ui-a");
                Check(report, "ui.send.pointerOneRequest", reqPointerBefore + 1, server.RequestCount);
                Check(report, "ui.send.pointerOneUser", userBigBefore + 1,
                    afterBig.Count(m => m.role == "user" && m.content == "big胆"));
                Check(report, "ui.send.pointerReply", true,
                    afterBig.Last().role == "assistant" && afterBig.Last().content == "收到"
                    && chat.SendInteractable && !chat.IsTypingVisible);
                chat.ClearKeyboardInsetForTest();
                chat.SetInputFocusedForTest(false);
                var reqClosedBefore = server.RequestCount;
                lock (queueLock) queue.Enqueue(MockResponse.Json(
                    "{\"choices\":[{\"message\":{\"content\":\"好\"}}]}"));
                chat.SetInputTextForTest("键盘关闭");
                Canvas.ForceUpdateCanvases();
                Check(report, "ui.send.raycastKeyboardClosed", true, SendButtonUnobstructed(chat));
                chat.PointerDownSendForTest();
                chat.PumpForTest(5000);
                Check(report, "ui.send.keyboardClosedClick", true,
                    server.RequestCount == reqClosedBefore + 1 && chat.SendInteractable
                    && ChatConfigStore.LoadHistory("d1-ui-a")
                        .Any(m => m.role == "user" && m.content == "键盘关闭"));
                var reqEnterBefore = server.RequestCount;
                lock (queueLock) queue.Enqueue(MockResponse.Json(
                    "{\"choices\":[{\"message\":{\"content\":\"回车回复\"}}]}"));
                chat.SetInputTextForTest("回车发送");
                chat.ChatInputField.onSubmit.Invoke("回车发送");
                Check(report, "ui.send.enterStarted", true, chat.IsTypingVisible);
                chat.PumpForTest(5000);
                Check(report, "ui.send.enterSent", true,
                    server.RequestCount == reqEnterBefore + 1 && chat.SendInteractable
                    && ChatConfigStore.LoadHistory("d1-ui-a")
                        .Any(m => m.role == "user" && m.content == "回车发送"));
                var longInput = string.Concat(Enumerable.Repeat("big胆长文本abc", 15));
                lock (queueLock) queue.Enqueue(MockResponse.Json(
                    "{\"choices\":[{\"message\":{\"content\":\"长文本收到\"}}]}"));
                chat.SetInputTextForTest(longInput);
                chat.PointerDownSendForTest();
                chat.PumpForTest(5000);
                Check(report, "ui.send.longMixedText", true,
                    ChatConfigStore.LoadHistory("d1-ui-a")
                        .Any(m => m.role == "user" && m.content == longInput)
                    && server.LastRequest != null
                    && server.LastRequest.Body.Contains("big胆长文本abc"));

                // 输入编辑 / 光标 / 选区 / 复制粘贴 / 气泡复制 / 空消息不复制
                var clipboardBefore = UiClipboard.Paste();
                var inputBg = chat.InputBar.Find("InputField/Bg");
                Check(report, "ui.input.pointerHandler", true,
                    inputBg != null && inputBg.GetComponent<ChatInputTouchHandler>() != null);
                Action<Vector2> inputDown = pos =>
                {
                    var data = new PointerEventData(EventSystem.current)
                    {
                        position = pos, button = PointerEventData.InputButton.Left
                    };
                    ExecuteEvents.Execute(inputBg.gameObject, data, ExecuteEvents.pointerDownHandler);
                    ExecuteEvents.Execute(inputBg.gameObject, data, ExecuteEvents.pointerUpHandler);
                };
                Action<Vector2> inputDrag = pos =>
                {
                    var data = new PointerEventData(EventSystem.current)
                    {
                        position = pos, button = PointerEventData.InputButton.Left
                    };
                    ExecuteEvents.Execute(inputBg.gameObject, data, ExecuteEvents.dragHandler);
                    ExecuteEvents.Execute(inputBg.gameObject, data, ExecuteEvents.endDragHandler);
                };
                chat.SetInputTextForTest("我看");
                Canvas.ForceUpdateCanvases();
                inputDown(chat.GetInputCaretScreenPositionForTest(1));
                Check(report, "ui.input.tapCaretMiddle", 1, chat.InputCaretPositionForTest);
                chat.ReplaceInputSelection("想");
                Check(report, "ui.input.insertMiddle", "我想看", chat.CurrentInputText);
                Check(report, "ui.input.insertCaret", 2, chat.InputCaretPositionForTest);

                chat.SetInputTextForTest("我看");
                Canvas.ForceUpdateCanvases();
                inputDown(chat.GetInputCaretScreenPositionForTest(1));
                inputDrag(chat.GetInputCaretScreenPositionForTest(2));
                Check(report, "ui.input.dragSelection", true,
                    chat.InputSelectionAnchorForTest == 1 && chat.InputSelectionFocusForTest == 2);
                chat.ReplaceInputSelection("想");
                Check(report, "ui.input.replaceSelection", "我想", chat.CurrentInputText);

                chat.SetInputTextForTest("我看");
                Canvas.ForceUpdateCanvases();
                inputDown(chat.GetInputCaretScreenPositionForTest(1));
                inputDrag(chat.GetInputCaretScreenPositionForTest(2));
                Check(report, "ui.input.copySelection", true, chat.CopyInputSelection());
                Check(report, "ui.input.copiedText", "看", UiClipboard.Paste());
                Check(report, "ui.input.copiedToast", true,
                    chat.IsToastVisibleForTest && chat.ToastTextForTest == ChatTexts.Copied);
                inputDown(chat.GetInputCaretScreenPositionForTest(2));
                Check(report, "ui.input.pasteIntoInput", true, chat.PasteIntoInput());
                Check(report, "ui.input.pasteResult", "我看看", chat.CurrentInputText);

                chat.HideInputEditingForTest();
                chat.SetInputTextForTest("删掉我");
                Canvas.ForceUpdateCanvases();
                inputDown(chat.GetInputCaretScreenPositionForTest(0));
                inputDrag(chat.GetInputCaretScreenPositionForTest(2));
                Check(report, "ui.input.cutSelection", true, chat.CutInputSelection());
                Check(report, "ui.input.cutResult", "我", chat.CurrentInputText);
                Check(report, "ui.input.cutClipboard", "删掉", UiClipboard.Paste());
                Check(report, "ui.input.cutToast", true,
                    chat.IsToastVisibleForTest && chat.ToastTextForTest == ChatTexts.CutDone);
                inputDown(chat.GetInputCaretScreenPositionForTest(1));
                Check(report, "ui.input.pasteAfterCut", true, chat.PasteIntoInput());
                Check(report, "ui.input.pasteAfterCutResult", "我删掉", chat.CurrentInputText);

                chat.SetInputTextForTest("我看");
                Canvas.ForceUpdateCanvases();
                inputDown(chat.GetInputCaretScreenPositionForTest(0));
                inputDrag(chat.GetInputCaretScreenPositionForTest(1));
                chat.HideInputEditingForTest();
                chat.ShowInputContextMenu();
                Check(report, "ui.input.contextMenu", true,
                    chat.IsInputMenuVisibleForTest
                    && chat.InputMenuCopyButtonForTest.interactable
                    && chat.InputMenuCutButtonForTest.interactable
                    && chat.InputMenuPasteButtonForTest.interactable);
                chat.InputMenuCopyButtonForTest.onClick.Invoke();
                Check(report, "ui.input.menuCopy", "我", UiClipboard.Paste());
                Check(report, "ui.input.menuClosed", false, chat.IsInputMenuVisibleForTest);
                chat.HideInputEditingForTest();

                var renderedForCopy = chat.RenderedMessagesForTest();
                var copyIndex = -1;
                for (var i = 0; i < renderedForCopy.Count; i++)
                {
                    if (!string.IsNullOrWhiteSpace(renderedForCopy[i].Content))
                    {
                        copyIndex = i;
                        break;
                    }
                }
                Check(report, "ui.bubble.longPressComponent", true,
                    copyIndex >= 0
                    && chat.Root.Find("MessageScroll") != null);
                var bubbleCopied = copyIndex >= 0 && chat.LongPressBubbleForTest(copyIndex);
                Check(report, "ui.bubble.copy", true,
                    bubbleCopied && UiClipboard.Paste() == renderedForCopy[copyIndex].Content
                    && chat.IsToastVisibleForTest && chat.ToastTextForTest == ChatTexts.Copied);
                chat.HideInputEditingForTest();
                Check(report, "ui.bubble.emptyNoCopy", false, chat.CopyMessageContentForTest(""));
                Check(report, "ui.bubble.emptyNoToast", false, chat.IsToastVisibleForTest);
                Check(report, "ui.bubble.blankNoCopy", false, chat.CopyMessageContentForTest("   "));

                try { GUIUtility.systemCopyBuffer = clipboardBefore ?? string.Empty; } catch (Exception) { }
                chat.Close();
                Check(report, "ui.input.closeHidesMenuToast", true,
                    !chat.IsOpen && !chat.IsInputMenuVisibleForTest && !chat.IsToastVisibleForTest);

                // Action token 实际执行 + 关闭回 IDLE
                lock (queueLock) queue.Enqueue(MockResponse.Json(
                    "{\"choices\":[{\"message\":{\"content\":\"拜拜啦〔拜拜〕\"}}]}"));
                chat.Open();
                chat.SetInputTextForTest("挥手测试");
                chat.ClickSendForTest();
                chat.PumpForTest(5000);
                var actionHist = ChatConfigStore.LoadHistory("d1-ui-a");
                Check(report, "ui.action.clean", "拜拜啦", actionHist.Last().content);
                Check(report, "ui.action.executed", true,
                    motion.CurrentAction == actionName && motion.IsAutoIdleAction
                    && !string.IsNullOrEmpty(actionName));
                chat.Close();
                Check(report, "ui.action.closeIdle", true,
                    motion.CurrentAction == motion.ActionNameAt(0) && !motion.IsAutoIdleAction);

                // 长人设名（上限 64）：顶栏截断/自适应，不压到 ⋯/✕
                chat.Open();
                chat.ClickMenuForTest();
                var longName = new string('长', 80);
                var expectedLongName = new string('长', ChatConfigStore.MaxNameLength);
                chat.PersonaNameInputForTest.text = longName;
                chat.SaveSettingsButtonForTest.onClick.Invoke();
                var titleObj = chat.TopBar != null ? chat.TopBar.Find("Title") : null;
                var titleComp = titleObj != null ? titleObj.GetComponent<Text>() : null;
                if (titleComp != null) Canvas.ForceUpdateCanvases();
                Check(report, "ui.topBar.longNameText", expectedLongName, chat.TitleText);
                Check(report, "ui.topBar.longNameFit", true,
                    titleComp != null && titleComp.resizeTextForBestFit
                    && titleComp.horizontalOverflow == HorizontalWrapMode.Wrap
                    && titleComp.verticalOverflow == VerticalWrapMode.Truncate
                    && titleComp.resizeTextMinSize >= 18 && titleComp.resizeTextMaxSize <= 40
                    && titleObj is RectTransform
                    && ((RectTransform)titleObj).offsetMax.x <= -(124f + 124f)
                    && titleComp.fontSize <= 40);
                chat.PersonaNameInputForTest.text = "薇薇安";
                chat.SaveSettingsButtonForTest.onClick.Invoke();
                chat.CloseSettings();
                chat.Close();

                // 模式守卫：进入聊天先结束 active 待机预设；4 种原开关组合恢复且临时关闭不写入 settings
                SettingsStore.Current.autoMode = true;
                SettingsStore.Current.idleActionsEnabled = true;
                SettingsStore.Save();
                if (presetRunner.IsActive)
                {
                    presetRunner.EndImmediate("testCleanup");
                }

                var idlePreset = new CustomPreset
                {
                    id = "d1-idle-guard", name = "待机守卫测试", modelId = "d1-ui-a",
                    expressionNames = new List<string> { exprName }, duration = 30f
                };
                var idleApplied = presetRunner.ApplyForIdle(idlePreset);
                Check(report, "ui.modeGuard.idlePresetApplied", true,
                    idleApplied && presetRunner.IsIdleApplied && presetRunner.IsActive);
                chat.Open();
                Check(report, "ui.modeGuard.idlePresetEnded", false,
                    presetRunner.IsActive || presetRunner.IsIdleApplied);
                chat.Close();

                // 进入剧情同样先结束 active 待机预设（真实 preset runner + 转场取消恢复）
                if (presetRunner.IsActive)
                {
                    presetRunner.EndImmediate("testCleanup");
                }

                SettingsStore.Current.autoMode = true;
                SettingsStore.Current.idleActionsEnabled = true;
                SettingsStore.Save();
                var storyIdlePreset = new CustomPreset
                {
                    id = "d1-story-idle-guard", name = "剧情待机守卫", modelId = "d1-ui-a",
                    expressionNames = new List<string> { exprName }, duration = 30f
                };
                var storyIdleApplied = presetRunner.ApplyForIdle(storyIdlePreset);
                var storyIdleScene = StoryFlow.ResolvePortraitSceneName();
                StoryTransition.SetHooksForTest(
                    scene => { storyIdleScene = scene; },
                    value => { },
                    scene => storyIdleScene == scene,
                    () => false,
                    scene => true);
                StoryFlow.EnterStory("d1-ui-story-idle-guard");
                Check(report, "ui.modeGuard.storyIdlePresetEnded", true,
                    storyIdleApplied && PetModeGuard.IsActive
                    && PetModeGuard.ActiveKind == PetModeGuardKind.Story
                    && !presetRunner.IsActive && !presetRunner.IsIdleApplied);
                StoryTransition.Current.Cancel();
                StoryTransition.ClearHooksForTest();
                Check(report, "ui.modeGuard.storyIdleGuardRestored", true,
                    !PetModeGuard.IsActive && SettingsStore.Current.autoMode
                    && SettingsStore.Current.idleActionsEnabled && !PetModeGuard.PendingFileExists);

                var combos = new[]
                {
                    new[] { true, true },
                    new[] { true, false },
                    new[] { false, true },
                    new[] { false, false }
                };
                for (var ci = 0; ci < combos.Length; ci++)
                {
                    var combo = combos[ci];
                    var tag = (combo[0] ? "1" : "0") + (combo[1] ? "1" : "0");
                    SettingsStore.Current.autoMode = combo[0];
                    SettingsStore.Current.idleActionsEnabled = combo[1];
                    SettingsStore.Save();
                    chat.Open();
                    Check(report, "ui.modeGuard.chat.enter." + tag, true,
                        PetModeGuard.IsActive && PetModeGuard.ActiveKind == PetModeGuardKind.Chat
                        && !SettingsStore.Current.autoMode && !SettingsStore.Current.idleActionsEnabled
                        && PetModeGuard.PendingFileExists
                        && File.Exists(PetModeGuard.PendingPath));
                    SettingsStore.Save();
                    var duringKill = JsonUtility.FromJson<PetSettings>(File.ReadAllText(settingsPath));
                    Check(report, "ui.modeGuard.chat.saveProtect." + tag, true,
                        duringKill.autoMode == combo[0]
                        && duringKill.idleActionsEnabled == combo[1]);
                    chat.Close();
                    var afterRestore = JsonUtility.FromJson<PetSettings>(File.ReadAllText(settingsPath));
                    Check(report, "ui.modeGuard.chat.restore." + tag, true,
                        !PetModeGuard.IsActive
                        && SettingsStore.Current.autoMode == combo[0]
                        && SettingsStore.Current.idleActionsEnabled == combo[1]
                        && !PetModeGuard.PendingFileExists
                        && afterRestore.autoMode == combo[0]
                        && afterRestore.idleActionsEnabled == combo[1]);
                }
            }

                // 交互按触摸区域：聊天/设置/错误卡/预设弹层内不穿透，舞台/面板外可视线与戳
                var gaze = host.GetComponent<PetGaze>();
                if (gaze == null) gaze = UnityEngine.Object.FindObjectOfType<PetGaze>();
                var bridge = host.GetComponent<ParamBridge>();
                if (bridge == null) bridge = UnityEngine.Object.FindObjectOfType<ParamBridge>();
                if (gaze != null && gaze.BoundModel == null) gaze.BindModel(host.CurrentModel);
                Check(report, "ui.gaze.hooks", true, gaze != null && bridge != null);
                if (gaze != null && bridge != null)
                {
                    chat.Close();
                    panel.Close();
                    ChatSessionState.SetActive(false);

                    Action resetGaze = () =>
                    {
                        bridge.TrySet("ParamEyeBallX", 0f);
                        bridge.TrySet("ParamEyeBallY", 0f);
                        bridge.TrySet("ParamAngleX", 0f);
                        bridge.TrySet("ParamAngleY", 0f);
                        bridge.TrySet("ParamAngleZ", 0f);
                        bridge.TrySet("ParamBodyAngleX", 0f);
                        bridge.TrySet("ParamBodyAngleY", 0f);
                        gaze.ResetTrackingForTest();
                    };

                    Action<string, Vector2, bool> assertGazeTouch = (name, pos, blocked) =>
                    {
                        resetGaze();
                        gaze.TestPress(pos);
                        var blockedNow = gaze.IsInputBlockedByUi();
                        gaze.StepForTest(0.2f, 1000f);
                        gaze.ApplyFrameExternalForTest(1000.2f);
                        var eye = bridge.Get("ParamEyeBallX");
                        var angle = bridge.Get("ParamAngleX");
                        if (blocked)
                        {
                            Check(report, name, true,
                                blockedNow && Mathf.Abs(eye) < 0.001f && Mathf.Abs(angle) < 0.001f);
                        }
                        else
                        {
                            Check(report, name, true,
                                !blockedNow
                                && (Mathf.Abs(eye) > 0.001f || Mathf.Abs(angle) > 0.001f));
                        }

                        gaze.TestRelease();
                        resetGaze();
                    };

                    var canvas = chat.Root.GetComponentInParent<Canvas>();
                    var canvasRect = canvas != null ? (RectTransform)canvas.transform : null;
                    var outsideModelPoint = ScreenPointInRect(canvasRect, 0.03f, 0.92f);
                    resetGaze();
                    Check(report, "ui.gaze.normalNotBlocked", false, gaze.IsInputBlockedByUi());
                    assertGazeTouch("ui.gaze.normalTouchWrites", outsideModelPoint, false);

                    chat.Open();
                    var chatStagePoint = ScreenPointInRect(chat.ModelArea, 0.03f, 0.80f);
                    var sendPoint = ScreenCenter((RectTransform)chat.SendButton.transform);
                    var messagePoint = ScreenCenter(chat.MessageViewport);
                    var inputPoint = ScreenCenter(chat.InputBar);
                    var topbarPoint = ScreenPointInRect(chat.TopBar, 0.30f, 0.50f);
                    Check(report, "ui.gaze.chatActive", true, chat.IsOpen && ChatSessionState.Active);
                    Check(report, "ui.region.chatStageUnblocked", false,
                        UiPointerGuard.IsPointerOverBlockingUi(chatStagePoint));
                    Check(report, "ui.region.uiAreasBlocked", true,
                        UiPointerGuard.IsPointerOverBlockingUi(sendPoint)
                        && UiPointerGuard.IsPointerOverBlockingUi(messagePoint)
                        && UiPointerGuard.IsPointerOverBlockingUi(inputPoint)
                        && UiPointerGuard.IsPointerOverBlockingUi(topbarPoint));
                    assertGazeTouch("ui.gaze.pass.chatModelStage", chatStagePoint, false);
                    assertGazeTouch("ui.gaze.block.sendButton", sendPoint, true);
                    assertGazeTouch("ui.gaze.block.messageCard", messagePoint, true);
                    assertGazeTouch("ui.gaze.block.inputBar", inputPoint, true);
                    assertGazeTouch("ui.gaze.block.topBar", topbarPoint, true);
                    Check(report, "ui.region.petAllowedWhileChat", true,
                        interact != null && interact.IsInteractionAllowedForTest);
                    if (interact != null)
                    {
                        var lineBeforeBlocked = interact.LastLine;
                        Check(report, "ui.region.uiPokeBlocked", false, interact.TryPokeScreen(sendPoint));
                        Check(report, "ui.region.uiPokeNoLine", lineBeforeBlocked, interact.LastLine);
                        var bondBeforeRegion = SettingsStore.Current.bondPts;
                        var bondSeenBeforeRegion = SettingsStore.Current.bondLevelSeen;
                        interact.PokeZone(PetZone.Face);
                        Check(report, "ui.region.chatModelPokeWorks", true,
                            interact.LastZone == PetZone.Face && !string.IsNullOrEmpty(interact.LastLine));
                        Check(report, "ui.region.stagePointerAllowed", false,
                            interact.IsPointerOverBlockingUiForTest(chatStagePoint));
                        var pointerSettings = SettingsStore.Current;
                        var oldSwingEnabled = pointerSettings.swingEnabled;
                        var oldRuaEnabled = pointerSettings.ruaEnabled;
                        pointerSettings.swingEnabled = true;
                        pointerSettings.ruaEnabled = true;
                        SettingsStore.Save();
                        if (interact.Pet != null) interact.Pet.SetState(PetState.Idle);
                        if (interact.Bubble != null) interact.Bubble.HideImmediate();
                        if (expressions != null) expressions.CancelFlash();
                        interact.ResetPointerTestState();
                        var lineBeforeUiSwipe = interact.LastLine;
                        var swingBeforeUiSwipe = interact.LastSwingLine;
                        var bubbleBeforeUiSwipe = interact.Bubble != null && interact.Bubble.IsVisible;
                        var stateBeforeUiSwipe = interact.Pet != null ? interact.Pet.State : PetState.Idle;
                        interact.SimulatePointerDownForTest(messagePoint);
                        Check(report, "ui.p1.uiDownNotDragging", false, interact.Dragging);
                        interact.SimulatePointerMoveForTest(messagePoint + new Vector2(180f, 0f));
                        interact.SimulatePointerMoveForTest(messagePoint + new Vector2(-180f, 0f));
                        interact.SimulatePointerUpForTest();
                        var bubbleAfterUiSwipe = interact.Bubble != null && interact.Bubble.IsVisible;
                        var stateAfterUiSwipe = interact.Pet != null ? interact.Pet.State : PetState.Idle;
                        Check(report, "ui.p1.uiSwipeNoSwing", swingBeforeUiSwipe, interact.LastSwingLine);
                        Check(report, "ui.p1.uiSwipeNoLine", lineBeforeUiSwipe, interact.LastLine);
                        Check(report, "ui.p1.uiSwipeNoBubble", bubbleBeforeUiSwipe, bubbleAfterUiSwipe);
                        Check(report, "ui.p1.uiSwipeNoTalk", true, stateBeforeUiSwipe == stateAfterUiSwipe);

                        interact.ResetPointerTestState();
                        if (interact.Pet != null) interact.Pet.SetState(PetState.Idle);
                        if (interact.Bubble != null) interact.Bubble.HideImmediate();
                        interact.SimulatePointerDownForTest(chatStagePoint);
                        Check(report, "ui.p1.stageDownDragging", true, interact.Dragging);
                        InvokePrivate(interact, "StartRua");
                        Check(report, "ui.p1.stageRuaActive", true, interact.RuaActive);
                        var swingBeforeStageToUi = interact.LastSwingLine;
                        interact.SimulatePointerMoveForTest(inputPoint);
                        Check(report, "ui.p1.stageToUiStopsRua", false, interact.RuaActive);
                        Check(report, "ui.p1.stageToUiNoDrag", false, interact.Dragging);
                        Check(report, "ui.p1.stageToUiNoSwing", swingBeforeStageToUi, interact.LastSwingLine);
                        interact.SimulatePointerUpForTest();

                        interact.ResetPointerTestState();
                        if (interact.Pet != null) interact.Pet.SetState(PetState.Idle);
                        interact.SimulatePointerDownForTest(chatStagePoint);
                        Check(report, "ui.p1.stageSwingDownDragging", true, interact.Dragging);
                        var swingBeforeStageMove = interact.LastSwingLine;
                        interact.SimulatePointerMoveForTest(inputPoint);
                        Check(report, "ui.p1.stageToUiNoSwing2", swingBeforeStageMove, interact.LastSwingLine);
                        interact.SimulatePointerUpForTest();

                        interact.ResetPointerTestState();
                        interact.SimulatePointerDownForTest(messagePoint);
                        Check(report, "ui.p1.uiThenStageUiIgnored", false, interact.Dragging);
                        interact.SimulatePointerMoveForTest(chatStagePoint);
                        interact.SimulatePointerUpForTest();
                        interact.ResetPointerTestState();
                        if (interact.Pet != null) interact.Pet.SetState(PetState.Idle);
                        if (interact.Bubble != null) interact.Bubble.HideImmediate();
                        var swingBeforeUiThenStage = interact.LastSwingLine;
                        var stageSwipeEnd = chatStagePoint + new Vector2(-150f, 0f);
                        if (UiPointerGuard.IsPointerOverBlockingUi(stageSwipeEnd))
                        {
                            stageSwipeEnd = outsideModelPoint + new Vector2(-150f, 0f);
                        }
                        interact.SimulatePointerDownForTest(chatStagePoint);
                        Check(report, "ui.p1.uiThenStageStarts", true, interact.Dragging);
                        interact.SimulatePointerMoveForTest(stageSwipeEnd);
                        interact.SimulatePointerUpForTest();
                        Check(report, "ui.p1.uiThenStageSwingWorks",
                            swingBeforeUiThenStage != interact.LastSwingLine,
                            "before=[" + swingBeforeUiThenStage + "] after=[" + interact.LastSwingLine
                            + "] dragging=" + interact.Dragging
                            + " pending=" + interact.PendingStartForTest
                            + " ui=" + UiPointerGuard.IsPointerOverBlockingUi(stageSwipeEnd)
                            + " swingEnabled=" + SettingsStore.Current.swingEnabled
                            + " end=" + stageSwipeEnd.x.ToString("F0") + "," + stageSwipeEnd.y.ToString("F0"));

                        interact.ResetPointerTestState();
                        pointerSettings.swingEnabled = oldSwingEnabled;
                        pointerSettings.ruaEnabled = oldRuaEnabled;
                        if (interact.Pet != null) interact.Pet.SetState(PetState.Idle);
                        if (interact.Bubble != null) interact.Bubble.HideImmediate();
                        if (expressions != null) expressions.CancelFlash();
                        SettingsStore.Current.bondPts = bondBeforeRegion;
                        SettingsStore.Current.bondLevelSeen = bondSeenBeforeRegion;
                        SettingsStore.Save();
                    }

                    chat.ClickMenuForTest();
                    Check(report, "ui.gaze.chatSettingsOpen", true, chat.IsSettingsOpen);
                    assertGazeTouch("ui.gaze.block.chatMenuSettings",
                        ScreenCenter(chat.SettingsCardForTest), true);
                    assertGazeTouch("ui.gaze.pass.outsideChatSettings", chatStagePoint, false);

                    chat.ShowErrorCard(ChatTexts.SendErrorTitle, ChatTexts.NoModel);
                    Check(report, "ui.gaze.errorCardOpen", true, chat.IsErrorCardVisible);
                    assertGazeTouch("ui.gaze.block.errorCard",
                        ScreenCenter(chat.ErrorCardForTest), true);
                    assertGazeTouch("ui.gaze.pass.outsideErrorCard", chatStagePoint, false);
                    chat.CloseErrorCard();
                    chat.CloseSettings();
                    chat.Close();

                    panel.Open();
                    Check(report, "ui.gaze.settingsOpen", true, SettingsPanel.Blocking);
                    assertGazeTouch("ui.gaze.block.settingsPanel",
                        ScreenCenter(panel.PanelRootForTest), true);
                    assertGazeTouch("ui.gaze.pass.outsideSettingsPanel", outsideModelPoint, false);

                    panel.SelectGroup(PresetTexts.GroupName);
                    var wizardOpened = panel.ClickPresetEntryForTest(PresetTexts.NewPreset);
                    Check(report, "ui.gaze.presetPopupOpen", true,
                        wizardOpened && panel.PresetWizardOpenForTest);
                    assertGazeTouch("ui.gaze.block.presetPopup",
                        ScreenCenter(panel.PresetWizardSheetForTest), true);
                    assertGazeTouch("ui.gaze.pass.outsidePresetPopup", outsideModelPoint, false);
                    panel.Close();

                    Check(report, "ui.gaze.closedUnblocked", false, gaze.IsInputBlockedByUi());
                    assertGazeTouch("ui.gaze.closedTouchWrites", outsideModelPoint, false);
                }

            // Release 场景聊天入口冒烟：运行时创建的 ChatPanel 仍能打开/关闭
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ReleasePortraitScene) != null)
            {
                EditorSceneManager.OpenScene(ReleasePortraitScene, OpenSceneMode.Single);
                var releaseHost = UnityEngine.Object.FindObjectOfType<ModelHost>();
                var releasePanel = UnityEngine.Object.FindObjectOfType<SettingsPanel>();
                if (releaseHost != null && releasePanel != null)
                {
                    InvokePrivate(releasePanel, "Awake");
                    var releaseBubble = UnityEngine.Object.FindObjectOfType<PetBubble>();
                    if (releaseBubble != null) InvokePrivate(releaseBubble, "Awake");
                    InvokePrivate(releaseHost, "Start");
                    InvokePrivate(releasePanel, "Start");
                    var releaseLoaded = releaseHost.LoadForTest(dafeiyu, dafeiyuModel3,
                        "d1-release-a", "D1R");
                    InvokePrivate(releasePanel, "OnModelChanged");
                    releasePanel.Open();
                    releasePanel.SelectGroup("互动");
                    var releaseClicked = releasePanel.ClickChatEntryForTest();
                    var releaseChat = releasePanel.ChatPanel;
                    Check(report, "ui.release.open", true,
                        releaseLoaded && releaseClicked && releaseChat != null && releaseChat.IsOpen);
                    if (releaseChat != null)
                    {
                        Check(report, "ui.release.title", "D1R", releaseChat.TitleText);
                        Check(report, "ui.release.guard", true, ChatSessionState.Active);
                        releaseChat.Close();
                        Check(report, "ui.release.closed", false, releaseChat.IsOpen);
                    }
                }
            }
        }

        // ------------------------------------------------------------------ 模式守卫 / 剧情转场

        private static void RunModeGuardCases(TestReport report, string workDir)
        {
            var guardSettings = Path.Combine(workDir, "modeguard-settings.json");
            var hadChapter = PlayerPrefs.HasKey(StoryFlow.ChapterKey);
            var oldChapter = PlayerPrefs.GetString(StoryFlow.ChapterKey, string.Empty);
            SettingsStore.SetFilePathForTest(guardSettings);
            PetModeGuard.ClearPendingForTest();
            SettingsStore.ResetToDefaults();
            var storyScene = StoryFlow.ResolveStorySceneName();
            var portraitScene = StoryFlow.ResolvePortraitSceneName();
            try
            {
                var combos = new[]
                {
                    new[] { true, true },
                    new[] { true, false },
                    new[] { false, true },
                    new[] { false, false }
                };
                for (var ci = 0; ci < combos.Length; ci++)
                {
                    var combo = combos[ci];
                    var tag = (combo[0] ? "1" : "0") + (combo[1] ? "1" : "0");
                    SettingsStore.Current.autoMode = combo[0];
                    SettingsStore.Current.idleActionsEnabled = combo[1];
                    SettingsStore.Save();
                    var activeScene = portraitScene;
                    var landscape = false;
                    StoryTransition.SetHooksForTest(
                        scene => { activeScene = scene; },
                        value => { landscape = value; },
                        scene => activeScene == scene,
                        () => landscape,
                        scene => true);
                    StoryFlow.EnterStory("d1-guard-" + tag);
                    Check(report, "modeGuard.story.enter." + tag, true,
                        PetModeGuard.IsActive && PetModeGuard.ActiveKind == PetModeGuardKind.Story
                        && !SettingsStore.Current.autoMode && !SettingsStore.Current.idleActionsEnabled
                        && PetModeGuard.PendingFileExists);
                    SettingsStore.Save();
                    var duringStory = JsonUtility.FromJson<PetSettings>(File.ReadAllText(guardSettings));
                    Check(report, "modeGuard.story.saveProtect." + tag, true,
                        duringStory.autoMode == combo[0]
                        && duringStory.idleActionsEnabled == combo[1]);
                    AdvanceStoryTransition();
                    Check(report, "modeGuard.story.active." + tag, true,
                        StoryTransition.Current == null && PetModeGuard.IsActive
                        && PetModeGuard.ActiveKind == PetModeGuardKind.Story
                        && !SettingsStore.Current.autoMode && !SettingsStore.Current.idleActionsEnabled);
                    StoryFlow.ExitStory();
                    AdvanceStoryTransition();
                    var afterStory = JsonUtility.FromJson<PetSettings>(File.ReadAllText(guardSettings));
                    Check(report, "modeGuard.story.restore." + tag, true,
                        StoryTransition.Current == null && !PetModeGuard.IsActive
                        && SettingsStore.Current.autoMode == combo[0]
                        && SettingsStore.Current.idleActionsEnabled == combo[1]
                        && !PetModeGuard.PendingFileExists
                        && afterStory.autoMode == combo[0]
                        && afterStory.idleActionsEnabled == combo[1]);
                    CleanupStoryTransitions();
                    StoryTransition.ClearHooksForTest();
                }

                // B-1：无效场景（TryStart 失败）不进入守卫、不写 pending
                SettingsStore.Current.autoMode = true;
                SettingsStore.Current.idleActionsEnabled = false;
                SettingsStore.Save();
                StoryTransition.SetHooksForTest(
                    scene => { },
                    value => { },
                    scene => false,
                    () => false,
                    scene => false);
                StoryFlow.EnterStory("d1-guard-invalid");
                Check(report, "modeGuard.story.invalidScene", true,
                    !PetModeGuard.IsActive && StoryTransition.Current == null
                    && SettingsStore.Current.autoMode && !SettingsStore.Current.idleActionsEnabled
                    && !PetModeGuard.PendingFileExists);
                StoryTransition.ClearHooksForTest();

                // B-1：加载失败（仍竖屏）→ 守卫恢复
                SettingsStore.Current.autoMode = true;
                SettingsStore.Current.idleActionsEnabled = true;
                SettingsStore.Save();
                var failActiveScene = portraitScene;
                StoryTransition.SetHooksForTest(
                    scene => { throw new InvalidOperationException("d1 load fail"); },
                    value => { },
                    scene => failActiveScene == scene,
                    () => false,
                    scene => true);
                StoryFlow.EnterStory("d1-guard-loadfail");
                Check(report, "modeGuard.story.loadFailEntered", true,
                    PetModeGuard.IsActive && PetModeGuard.ActiveKind == PetModeGuardKind.Story);
                AdvanceStoryTransition();
                Check(report, "modeGuard.story.loadFailRestore", true,
                    StoryTransition.Current == null && !PetModeGuard.IsActive
                    && SettingsStore.Current.autoMode && SettingsStore.Current.idleActionsEnabled
                    && !PetModeGuard.PendingFileExists);
                StoryTransition.ClearHooksForTest();
                CleanupStoryTransitions();

                // B-1：方向失败但目标场景已切到剧情 → 仍在剧情，守卫保持；退出后恢复
                SettingsStore.Current.autoMode = true;
                SettingsStore.Current.idleActionsEnabled = false;
                SettingsStore.Save();
                var orientScene = portraitScene;
                StoryTransition.SetHooksForTest(
                    scene => { orientScene = scene; },
                    value => { throw new InvalidOperationException("d1 orientation fail"); },
                    scene => orientScene == scene,
                    () => true,
                    scene => true);
                StoryFlow.EnterStory("d1-guard-orientfail");
                AdvanceStoryTransition();
                Check(report, "modeGuard.story.orientationFailKeepsStory", true,
                    StoryTransition.Current == null && PetModeGuard.IsActive
                    && PetModeGuard.ActiveKind == PetModeGuardKind.Story
                    && !SettingsStore.Current.autoMode && !SettingsStore.Current.idleActionsEnabled);
                StoryFlow.ExitStory();
                AdvanceStoryTransition();
                Check(report, "modeGuard.story.orientationFailExitRestore", true,
                    !PetModeGuard.IsActive
                    && SettingsStore.Current.autoMode && !SettingsStore.Current.idleActionsEnabled);
                StoryTransition.ClearHooksForTest();
                CleanupStoryTransitions();

                // B-1：转场被取消/销毁（未加载剧情）→ 恢复
                SettingsStore.Current.autoMode = true;
                SettingsStore.Current.idleActionsEnabled = true;
                SettingsStore.Save();
                var cancelScene = portraitScene;
                StoryTransition.SetHooksForTest(
                    scene => { cancelScene = scene; },
                    value => { },
                    scene => cancelScene == scene,
                    () => false,
                    scene => true);
                StoryFlow.EnterStory("d1-guard-cancel");
                Check(report, "modeGuard.story.cancelEntered", true,
                    PetModeGuard.IsActive && StoryTransition.Current != null);
                StoryTransition.Current.Cancel();
                Check(report, "modeGuard.story.cancelRestore", true,
                    StoryTransition.Current == null && !PetModeGuard.IsActive
                    && SettingsStore.Current.autoMode && SettingsStore.Current.idleActionsEnabled
                    && !PetModeGuard.PendingFileExists);
                StoryTransition.ClearHooksForTest();
                CleanupStoryTransitions();

                // B-1：退出剧情加载失败 → 仍在剧情保持；再次退出成功 → 恢复
                SettingsStore.Current.autoMode = true;
                SettingsStore.Current.idleActionsEnabled = false;
                SettingsStore.Save();
                var exitScene = portraitScene;
                var exitLandscape = false;
                StoryTransition.SetHooksForTest(
                    scene => { exitScene = scene; },
                    value => { exitLandscape = value; },
                    scene => exitScene == scene,
                    () => exitLandscape,
                    scene => true);
                StoryFlow.EnterStory("d1-guard-exitfail");
                AdvanceStoryTransition();
                Check(report, "modeGuard.story.exitFailEntered", true,
                    PetModeGuard.IsActive && exitScene == storyScene);
                StoryTransition.SetHooksForTest(
                    scene => { throw new InvalidOperationException("d1 exit load fail"); },
                    value => { exitLandscape = value; },
                    scene => exitScene == scene,
                    () => exitLandscape,
                    scene => true);
                StoryFlow.ExitStory();
                AdvanceStoryTransition();
                Check(report, "modeGuard.story.exitFailKeepsGuard", true,
                    StoryTransition.Current == null && PetModeGuard.IsActive
                    && PetModeGuard.ActiveKind == PetModeGuardKind.Story
                    && !SettingsStore.Current.autoMode && !SettingsStore.Current.idleActionsEnabled);
                StoryTransition.SetHooksForTest(
                    scene => { exitScene = scene; },
                    value => { exitLandscape = value; },
                    scene => exitScene == scene,
                    () => exitLandscape,
                    scene => true);
                StoryFlow.ExitStory();
                AdvanceStoryTransition();
                Check(report, "modeGuard.story.exitRetryRestore", true,
                    StoryTransition.Current == null && !PetModeGuard.IsActive
                    && SettingsStore.Current.autoMode && !SettingsStore.Current.idleActionsEnabled
                    && !PetModeGuard.PendingFileExists);
                StoryTransition.ClearHooksForTest();
                CleanupStoryTransitions();

                // B-1：重复 enter/exit 不覆盖原值、不双重恢复
                SettingsStore.Current.autoMode = false;
                SettingsStore.Current.idleActionsEnabled = true;
                SettingsStore.Save();
                var dupScene = portraitScene;
                var dupLandscape = false;
                StoryTransition.SetHooksForTest(
                    scene => { dupScene = scene; },
                    value => { dupLandscape = value; },
                    scene => dupScene == scene,
                    () => dupLandscape,
                    scene => true);
                StoryFlow.EnterStory("d1-guard-dup");
                StoryFlow.EnterStory("d1-guard-dup2");
                StoryFlow.ExitStory();
                Check(report, "modeGuard.story.duplicateEnterExit", true,
                    PetModeGuard.IsActive && PetModeGuard.ActiveKind == PetModeGuardKind.Story
                    && PetModeGuard.OriginalAutoMode == false
                    && PetModeGuard.OriginalIdleActionsEnabled
                    && !SettingsStore.Current.autoMode && !SettingsStore.Current.idleActionsEnabled
                    && StoryTransition.Current != null);
                AdvanceStoryTransition();
                Check(report, "modeGuard.story.duplicateAfterEnter", true,
                    PetModeGuard.IsActive && PetModeGuard.ActiveKind == PetModeGuardKind.Story
                    && !SettingsStore.Current.autoMode && !SettingsStore.Current.idleActionsEnabled);
                StoryFlow.ExitStory();
                AdvanceStoryTransition();
                Check(report, "modeGuard.story.duplicateRestore", true,
                    !PetModeGuard.IsActive && !SettingsStore.Current.autoMode
                    && SettingsStore.Current.idleActionsEnabled
                    && !PetModeGuard.PendingFileExists);
                StoryTransition.ClearHooksForTest();
                CleanupStoryTransitions();

                // 进程被杀：pending 原值落盘；下次 SettingsStore 加载恢复原值并清 pending
                var kinds = new[] { PetModeGuardKind.Chat, PetModeGuardKind.Story };
                for (var ki = 0; ki < kinds.Length; ki++)
                {
                    var kind = kinds[ki];
                    var kindName = kind == PetModeGuardKind.Chat ? "chat" : "story";
                    SettingsStore.Current.autoMode = true;
                    SettingsStore.Current.idleActionsEnabled = false;
                    SettingsStore.Save();
                    PetModeGuard.Enter(kind);
                    Check(report, "modeGuard.kill.pending." + kindName, true,
                        PetModeGuard.IsActive && PetModeGuard.PendingFileExists
                        && !SettingsStore.Current.autoMode && !SettingsStore.Current.idleActionsEnabled);
                    var tempPersisted = SettingsStore.Current;
                    PetModeGuard.ResetRuntimeStateForTest();
                    SettingsStore.SaveTo(tempPersisted, guardSettings);
                    var persistedTemp = JsonUtility.FromJson<PetSettings>(File.ReadAllText(guardSettings));
                    Check(report, "modeGuard.kill.tempOnDisk." + kindName, true,
                        !persistedTemp.autoMode && !persistedTemp.idleActionsEnabled);
                    SettingsStore.SetFilePathForTest(guardSettings);
                    var recovered = SettingsStore.Current;
                    var recoveredFile = JsonUtility.FromJson<PetSettings>(File.ReadAllText(guardSettings));
                    Check(report, "modeGuard.kill.recovered." + kindName, true,
                        !PetModeGuard.IsActive && recovered.autoMode
                        && !recovered.idleActionsEnabled
                        && recoveredFile.autoMode && !recoveredFile.idleActionsEnabled
                        && !PetModeGuard.PendingFileExists);
                }
            }
            finally
            {
                StoryTransition.ClearHooksForTest();
                CleanupStoryTransitions();
                PetModeGuard.Exit(PetModeGuardKind.Chat);
                PetModeGuard.Exit(PetModeGuardKind.Story);
                PetModeGuard.ClearPendingForTest();
                if (hadChapter) PlayerPrefs.SetString(StoryFlow.ChapterKey, oldChapter);
                else PlayerPrefs.DeleteKey(StoryFlow.ChapterKey);
            }
        }

        private static void AdvanceStoryTransition()
        {
            if (StoryTransition.Current == null) return;
            var t0 = Time.unscaledTime;
            var f0 = Time.frameCount;
            for (var i = 1; i <= 40 && StoryTransition.Current != null; i++)
            {
                StoryTransition.Current.StepForTest(t0 + 0.02f + (i * 0.05f), f0 + i + 2);
            }
        }

        private static void CleanupStoryTransitions()
        {
            while (StoryTransition.Current != null)
            {
                UnityEngine.Object.DestroyImmediate(StoryTransition.Current.gameObject);
            }

            var leftovers = UnityEngine.Object.FindObjectsOfType<StoryTransition>();
            for (var i = 0; i < leftovers.Length; i++)
            {
                if (leftovers[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(leftovers[i].gameObject);
                }
            }
        }

        private static bool CheckSplitLayout(ChatPanel chat, float expectedRatio)
        {
            if (chat == null || chat.ModelArea == null) return false;
            var rootRect = chat.Root != null ? chat.Root.rect : new Rect();
            var rootH = rootRect.height > 10f ? rootRect.height : 1920f;
            var expected = (rootH - 150f) * expectedRatio;
            return Mathf.Abs(chat.ModelArea.sizeDelta.y - expected) <= Mathf.Max(2f, expected * 0.03f);
        }

        private static string bubbleCurrentText(PetBubble bubble)
        {
            return bubble != null ? (bubble.CurrentText ?? string.Empty) : string.Empty;
        }

        private static bool SendButtonUnobstructed(ChatPanel chat)
        {
            if (chat == null || chat.SendButton == null || chat.InputBar == null)
            {
                return false;
            }

            var image = chat.SendButton.GetComponent<Image>();
            var sendTransform = chat.SendButton.transform;
            var scroll = chat.Root.Find("MessageScroll");
            var fieldBg = chat.InputBar.Find("InputField/Bg");
            var fieldImage = fieldBg != null ? fieldBg.GetComponent<Image>() : null;
            return image != null && image.raycastTarget
                && chat.SendButton.gameObject.activeInHierarchy
                && sendTransform.parent == chat.InputBar
                && sendTransform.GetSiblingIndex() == chat.InputBar.childCount - 1
                && scroll != null
                && chat.InputBar.GetSiblingIndex() > scroll.GetSiblingIndex()
                && fieldImage != null && fieldImage.raycastTarget
                && chat.ChatInputField.transform.GetSiblingIndex() < sendTransform.GetSiblingIndex()
                && !chat.IsSettingsOpen && !chat.IsErrorCardVisible;
        }

        private static bool AnyFileContains(string directory, string filePattern, string needle)
        {
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory)) return false;
            var files = Directory.GetFiles(directory, filePattern + "*");
            for (var i = 0; i < files.Length; i++)
            {
                try
                {
                    if (File.ReadAllText(files[i]).Contains(needle)) return true;
                }
                catch (Exception)
                {
                    // 单个残留文件读取失败不阻断其它文件扫描
                }
            }

            return false;
        }

        private static float ColorDistance(Color a, Color b)
        {
            return Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b) + Mathf.Abs(a.a - b.a);
        }

        private static Vector2 ScreenCenter(RectTransform rect)
        {
            return ScreenPointInRect(rect, 0.5f, 0.5f);
        }

        private static Vector2 ScreenPointInRect(RectTransform rect, float xFraction, float yFraction)
        {
            if (rect == null) return Vector2.zero;
            Canvas.ForceUpdateCanvases();
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            var bottom = Vector3.Lerp(corners[0], corners[3], Mathf.Clamp01(xFraction));
            var top = Vector3.Lerp(corners[1], corners[2], Mathf.Clamp01(xFraction));
            var world = Vector3.Lerp(bottom, top, Mathf.Clamp01(yFraction));
            var canvas = rect.GetComponentInParent<Canvas>();
            var camera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? canvas.worldCamera : null;
            return RectTransformUtility.WorldToScreenPoint(camera, world);
        }

        private static Button FindButtonByLabel(Transform root, string label)
        {
            var buttons = root != null
                ? root.GetComponentsInChildren<Button>(true)
                : UnityEngine.Object.FindObjectsOfType<Button>(true);
            for (var i = 0; i < buttons.Length; i++)
            {
                var text = buttons[i].GetComponentInChildren<Text>(true);
                if (text != null && text.text == label) return buttons[i];
            }

            return null;
        }

        // ------------------------------------------------------------------ 测试工具

        private sealed class MockRequest
        {
            public string Method = string.Empty;
            public string Path = string.Empty;
            public readonly Dictionary<string, string> Headers =
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public string Body = string.Empty;

            public bool HasHeader(string name)
            {
                return Headers.ContainsKey(name ?? string.Empty);
            }

            public string Header(string name)
            {
                string value;
                return name != null && Headers.TryGetValue(name, out value) ? value : string.Empty;
            }
        }

        private sealed class MockResponse
        {
            public int Status = 200;
            public string Body = "{}";
            public int DelayMs;

            public static MockResponse Json(string body, int status = 200, int delayMs = 0)
            {
                return new MockResponse { Status = status, Body = body ?? "{}", DelayMs = delayMs };
            }

            public static MockResponse Text(string body, int status = 200)
            {
                return new MockResponse { Status = status, Body = body ?? string.Empty };
            }
        }

        private sealed class MockLlmServer : IDisposable
        {
            private readonly TcpListener _listener;
            private readonly Thread _thread;
            private volatile bool _stop;
            private readonly object _lock = new object();
            private int _requestCount;
            private MockRequest _lastRequest;
            public Func<MockRequest, MockResponse> Handler;

            public MockLlmServer()
            {
                _listener = new TcpListener(IPAddress.Loopback, 0);
                _listener.Start();
                var port = ((IPEndPoint)_listener.LocalEndpoint).Port;
                BaseUrl = "http://127.0.0.1:" + port + "/v1";
                _thread = new Thread(AcceptLoop) { IsBackground = true };
                _thread.Start();
            }

            public string BaseUrl { get; private set; }

            public int RequestCount
            {
                get { lock (_lock) return _requestCount; }
            }

            public MockRequest LastRequest
            {
                get { lock (_lock) return _lastRequest; }
            }

            private void AcceptLoop()
            {
                while (!_stop)
                {
                    try
                    {
                        var client = _listener.AcceptTcpClient();
                        ThreadPool.QueueUserWorkItem(_ => HandleClient(client));
                    }
                    catch (Exception)
                    {
                        if (_stop) return;
                    }
                }
            }

            private void HandleClient(TcpClient client)
            {
                try
                {
                    using (client)
                    using (var stream = client.GetStream())
                    {
                        var buffer = new MemoryStream();
                        var chunk = new byte[4096];
                        var headerEnd = -1;
                        while (headerEnd < 0)
                        {
                            var n = stream.Read(chunk, 0, chunk.Length);
                            if (n <= 0) return;
                            buffer.Write(chunk, 0, n);
                            headerEnd = FindHeaderEnd(buffer.GetBuffer(), (int)buffer.Length);
                        }

                        var all = buffer.ToArray();
                        var headerText = Encoding.ASCII.GetString(all, 0, headerEnd);
                        var lines = headerText.Split(new[] { "\r\n" }, StringSplitOptions.None);
                        var request = new MockRequest();
                        if (lines.Length > 0)
                        {
                            var parts = lines[0].Split(' ');
                            if (parts.Length >= 2)
                            {
                                request.Method = parts[0];
                                request.Path = parts[1];
                            }
                        }

                        for (var i = 1; i < lines.Length; i++)
                        {
                            var idx = lines[i].IndexOf(':');
                            if (idx <= 0) continue;
                            request.Headers[lines[i].Substring(0, idx).Trim()] =
                                lines[i].Substring(idx + 1).Trim();
                        }

                        int contentLength;
                        int.TryParse(request.Header("Content-Length"), out contentLength);
                        var bodyStart = headerEnd + 4;
                        var available = all.Length - bodyStart;
                        while (available < contentLength)
                        {
                            var n = stream.Read(chunk, 0, chunk.Length);
                            if (n <= 0) break;
                            buffer.Write(chunk, 0, n);
                            all = buffer.ToArray();
                            available = all.Length - bodyStart;
                        }

                        if (contentLength > 0 && available > 0)
                        {
                            request.Body = Encoding.UTF8.GetString(all, bodyStart,
                                Math.Min(contentLength, available));
                        }

                        lock (_lock)
                        {
                            _requestCount++;
                            _lastRequest = request;
                        }

                        var handler = Handler;
                        var response = handler != null ? handler(request) : MockResponse.Json("{}", 500);
                        if (response == null) response = MockResponse.Json("{}", 500);
                        if (response.DelayMs > 0)
                        {
                            Thread.Sleep(response.DelayMs);
                        }

                        var bodyBytes = Encoding.UTF8.GetBytes(response.Body ?? string.Empty);
                        var reason = response.Status == 200 ? "OK"
                            : response.Status == 401 ? "Unauthorized"
                            : response.Status == 404 ? "Not Found"
                            : response.Status == 429 ? "Too Many Requests"
                            : response.Status >= 500 ? "Server Error" : "Error";
                        var head = "HTTP/1.1 " + response.Status + " " + reason + "\r\n"
                            + "Content-Type: application/json; charset=utf-8\r\n"
                            + "Content-Length: " + bodyBytes.Length + "\r\n"
                            + "Connection: close\r\n\r\n";
                        var headBytes = Encoding.ASCII.GetBytes(head);
                        stream.Write(headBytes, 0, headBytes.Length);
                        stream.Write(bodyBytes, 0, bodyBytes.Length);
                        stream.Flush();
                    }
                }
                catch (Exception)
                {
                    // 客户端取消/提前断开：测试 mock 服务忽略该连接
                }
            }

            private static int FindHeaderEnd(byte[] bytes, int length)
            {
                for (var i = 0; i + 3 < length; i++)
                {
                    if (bytes[i] == '\r' && bytes[i + 1] == '\n'
                        && bytes[i + 2] == '\r' && bytes[i + 3] == '\n')
                    {
                        return i;
                    }
                }

                return -1;
            }

            public void Dispose()
            {
                _stop = true;
                try
                {
                    _listener.Stop();
                }
                catch (Exception)
                {
                    // 停止监听失败忽略
                }
            }
        }

        private static int CountOccurrences(string text, string needle)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(needle)) return 0;
            var count = 0;
            var index = 0;
            while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += needle.Length;
            }

            return count;
        }

        private static void DeleteTree(string dir)
        {
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }

        private static Rect StageBackgroundViewport(ChatPanel chat)
        {
            var cam = Camera.main;
            if (cam == null || chat == null) return new Rect();
            var bounds = chat.StageBackgroundBoundsForTest;
            var z = bounds.center.z;
            var min = cam.WorldToViewportPoint(new Vector3(bounds.min.x, bounds.min.y, z));
            var max = cam.WorldToViewportPoint(new Vector3(bounds.max.x, bounds.max.y, z));
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        private static void WriteSolidPng(string path, int size, Color32 color)
        {
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color32[size * size];
            for (var i = 0; i < pixels.Length; i++) pixels[i] = color;
            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            File.WriteAllBytes(path, texture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(texture);
        }

        private static void WriteRectPng(string path, int width, int height, Color32 color)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            var pixels = new Color32[width * height];
            for (var i = 0; i < pixels.Length; i++) pixels[i] = color;
            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            File.WriteAllBytes(path, texture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(texture);
        }

        private static void WriteCenterCropPng(string path)
        {
            const int width = 8, height = 4;
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            var pixels = new Color32[width * height];
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    Color32 color;
                    if (x < 2) color = new Color32(230, 40, 40, 255);
                    else if (x < 6) color = new Color32(40, 200, 80, 255);
                    else color = new Color32(40, 80, 230, 255);
                    pixels[(y * width) + x] = color;
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            File.WriteAllBytes(path, texture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(texture);
        }

        private static Color32 CenterColor(Sprite sprite)
        {
            if (sprite == null || sprite.texture == null) return new Color32(0, 0, 0, 0);
            return sprite.texture.GetPixel(sprite.texture.width / 2, sprite.texture.height / 2);
        }

        private static float ColorDistance32(Color32 a, Color32 b)
        {
            var dr = (a.r - b.r) / 255f;
            var dg = (a.g - b.g) / 255f;
            var db = (a.b - b.b) / 255f;
            return Mathf.Sqrt((dr * dr) + (dg * dg) + (db * db));
        }

        private static void InvokePrivate(object target, string method)
        {
            if (target == null) return;
            var info = target.GetType().GetMethod(method,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (info != null) info.Invoke(target, null);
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

        private static void Check(TestReport report, string name, float expected, float actual)
        {
            var pass = Mathf.Abs(expected - actual) < 0.001f;
            AddCase(report, name, expected.ToString("F4"), actual.ToString("F4"), pass);
        }

        private static void Check(TestReport report, string name, InputField.ContentType expected,
            InputField.ContentType actual)
        {
            var pass = expected == actual;
            AddCase(report, name, expected.ToString(), actual.ToString(), pass);
        }

        private static void Check(TestReport report, string name, AvatarSaveResult expected,
            AvatarSaveResult actual)
        {
            AddCase(report, name, expected.ToString(), actual.ToString(), expected == actual);
        }

        private static void Check(TestReport report, string name, ChatBackgroundSaveResult expected,
            ChatBackgroundSaveResult actual)
        {
            AddCase(report, name, expected.ToString(), actual.ToString(), expected == actual);
        }

        private static void Check(TestReport report, string name, ChatSendStatus expected,
            ChatSendStatus actual)
        {
            var pass = expected == actual;
            AddCase(report, name, expected.ToString(), actual.ToString(), pass);
        }

        private static void Check(TestReport report, string name, LlmResultKind expected,
            LlmResultKind actual)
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
