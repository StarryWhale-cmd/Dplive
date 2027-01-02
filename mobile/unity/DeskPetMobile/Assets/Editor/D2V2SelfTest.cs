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
    /// <summary>D-2 V2 剧场记录管理自检：迁移/新建/切换/删除/清空/上限/背景独立/导出导入/清除密钥/在途守卫/UI/加载态。</summary>
    public static class D2V2SelfTest
    {
        private sealed class CaseResult
        {
            public string name;
            public bool pass;
            public string detail;
        }

        private sealed class Report
        {
            public string startedAt;
            public string finishedAt;
            public int total;
            public int passed;
            public int failed;
            public List<CaseResult> cases = new List<CaseResult>();
        }

        private static Report _report;
        private static string _workDir;

        public static void Run()
        {
            _workDir = Path.Combine(Application.dataPath, "..", "Logs", "ci", "d2-v2-selftest");
            if (Directory.Exists(_workDir)) Directory.Delete(_workDir, true);
            Directory.CreateDirectory(_workDir);
            _report = new Report { startedAt = DateTime.UtcNow.ToString("o") };
            try
            {
                ResetRoot("migration");
                RunMigrationCases();
                ResetRoot("copy");
                RunCopyAndLimitCases();
                ResetRoot("delete");
                RunDeleteAndClearCases();
                ResetRoot("guard");
                RunTurnGuardCases();
                ResetRoot("background");
                RunBackgroundCases();
                ResetRoot("transfer");
                RunTransferCases();
                ResetRoot("key");
                RunClearKeyCases();
                ResetRoot("keyscrub");
                RunKeyScrubCases();
                ResetRoot("deletefallback");
                RunDeleteFallbackCases();
                ResetRoot("quality");
                RunQualityReloadCases();
                ResetRoot("entry");
                RunEntryCases();
                ResetRoot("rename");
                RunRenameCases();
                ResetRoot("ui");
                RunUiCases();
                ResetRoot("gaze");
                RunGazeCases();
                ResetRoot("speech");
                RunSpeechCadenceCases();
                ResetRoot("scenebg");
                RunSceneBackgroundCases();
            }
            catch (Exception e)
            {
                Check("exception", false, e.GetType().Name + ": " + e.Message + " @ " + e.StackTrace);
            }
            finally
            {
                ResetAll();
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }

            _report.finishedAt = DateTime.UtcNow.ToString("o");
            _report.total = _report.passed + _report.failed;
            var outDir = Path.Combine(Application.dataPath, "..", "Logs", "ci");
            Directory.CreateDirectory(outDir);
            File.WriteAllText(Path.Combine(outDir, "d2-v2-selftest.json"), JsonUtility.ToJson(_report, true),
                new UTF8Encoding(false));
            Debug.Log("CI_D2V2_SELFTEST_RESULT passed=" + _report.passed + " failed=" + _report.failed
                + " total=" + _report.total);
            if (Application.isBatchMode) EditorApplication.Exit(_report.failed == 0 ? 0 : 1);
        }

        private static void Check(string name, bool ok, string detail = "")
        {
            _report.cases.Add(new CaseResult { name = name, pass = ok, detail = detail ?? string.Empty });
            if (ok) _report.passed++;
            else _report.failed++;
            Debug.Log("CI_D2V2_CASE " + name + " ok=" + ok + " " + (detail ?? string.Empty));
        }

        private static void ResetRoot(string name)
        {
            var root = Path.Combine(_workDir, name);
            if (Directory.Exists(root)) Directory.Delete(root, true);
            Directory.CreateDirectory(root);
            ChatConfigStore.SetDataRootForTest(Path.Combine(root, "chat"));
            ChatConfigStore.ResetTestHooks();
            MultiBackgroundStore.SetDataRootForTest(Path.Combine(root, "chat"));
            MultiBackgroundStore.ResetTestHooks();
            StoryStorage.SetDataRootForTest(Path.Combine(root, "story"));
            SettingsStore.SetFilePathForTest(Path.Combine(root, "settings.json"));
            SettingsStore.ResetToDefaults();
            SettingsStore.Save();
            MultiBudget.ResetForTest();
            MultiTheaterSession.ResetRuntimeForTest();
            PetModeGuard.ClearPendingForTest();
            PetModeGuard.Exit(PetModeGuardKind.None);
        }

        private static void ResetAll()
        {
            ChatConfigStore.TestFailStep = null;
            MultiBackgroundStore.TestFailStep = null;
            if (ChatConfigStore.TestFailStep == null) ChatConfigStore.ResetTestHooks();
            MultiBackgroundStore.ResetTestHooks();
            ChatConfigStore.ResetDataRootForTest();
            MultiBackgroundStore.ResetDataRootForTest();
            StoryStorage.ResetDataRootForTest();
            SettingsStore.ClearFilePathForTest();
            SettingsStore.ResetTestHooks();
            MultiBudget.ResetForTest();
            MultiTheaterSession.ResetRuntimeForTest();
            PetModeGuard.ClearPendingForTest();
        }

        private static void SetupLlm(string baseUrl = "http://127.0.0.1:9/v1", string key = "d2v2-secret-key",
            string model = "global-model")
        {
            ChatConfigStore.SaveLlm(new LlmConfig { baseUrl = baseUrl, apiKey = key, model = model });
        }

        private static void WritePng(string path, int width, int height, Color color)
        {
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            var pixels = new Color32[width * height];
            var c = (Color32)color;
            for (var i = 0; i < pixels.Length; i++) pixels[i] = c;
            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            var png = tex.EncodeToPNG();
            UnityEngine.Object.DestroyImmediate(tex);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, png);
        }

        private static List<MultiMessage> MakeMessages(int count, string firstUser)
        {
            var list = new List<MultiMessage>();
            for (var i = 0; i < count; i++)
            {
                if (i == 0 && !string.IsNullOrEmpty(firstUser))
                {
                    list.Add(new MultiMessage("user", firstUser));
                    continue;
                }

                var who = i % 3 == 0 ? "user" : (i % 3 == 1 ? "A" : "B");
                list.Add(new MultiMessage(who, "msg-" + i));
            }

            return list;
        }

        private static MultiTheaterInfo FindByModels(MultiTheaterListFile file, string a, string b)
        {
            for (var i = 0; i < file.theaters.Count; i++)
            {
                var t = file.theaters[i];
                if (t.modelAId == a && t.modelBId == b) return t;
            }

            return null;
        }

        // ------------------------------------------------------------------ 迁移

        private static void RunMigrationCases()
        {
            SetupLlm();
            SettingsStore.Current.activeModelId = "model-a";
            SettingsStore.Current.storyBackground = "night";
            SettingsStore.Current.storyFont.family = "kai";
            SettingsStore.Current.storyFont.size = 16f;
            SettingsStore.Current.storyFont.line = 1.9f;
            SettingsStore.Save();

            var cfgA = ChatConfigStore.LoadModelConfig("model-a");
            cfgA.persona.name = "阿A";
            cfgA.persona.desc = "温柔";
            cfgA.persona.style = "慢";
            cfgA.persona.greeting = "开场A";
            cfgA.persona.freePrompt = "单人自由提示";
            cfgA.persona.freePromptEnabled = true;
            ChatConfigStore.SaveModelConfig(cfgA);
            var cfgB = ChatConfigStore.LoadModelConfig("model-b");
            cfgB.persona.name = "小B";
            cfgB.persona.desc = "活泼";
            ChatConfigStore.SaveModelConfig(cfgB);
            ChatConfigStore.SaveRoleApi("model-a", "http://10.0.0.2:8000/v1", "role-secret-a", "role-model-a");
            ChatConfigStore.SaveRoleApi("model-b", "http://10.0.0.3:8000/v1", "role-secret-b", "role-model-b");

            ChatConfigStore.SaveMultiSettings(new MultiSettings
            {
                mode = "round", exprControl = false, world = "雨夜小镇", lastBModelId = "model-b",
                multiQuality = 1, physicsEnabled = false
            });
            var layout = new MultiLayout
            {
                bModelId = "model-b", aFraction = 0.22f, bFraction = 0.78f,
                aOffsetY = 0.8f, bOffsetY = 0.6f, scaleA = 1.5f, scaleB = 0.8f
            };
            ChatConfigStore.SaveMultiLayout(layout);
            ChatConfigStore.SaveMultiLayout(new MultiLayout
            {
                bModelId = "model-z-only-layout", aFraction = 0.3f, bFraction = 0.7f,
                aOffsetY = 0.7f, bOffsetY = 0.7f, scaleA = 1f, scaleB = 1f
            });
            ChatConfigStore.TrySaveMultiHistory("model-a", "model-b", MakeMessages(205, "旧剧场开场"));
            ChatConfigStore.TrySaveMultiHistory("model-a", "model-c", MakeMessages(3, "第二场"));
            var pairBc = ChatConfigStore.MultiPairKey("model-b", "model-c");
            var archiveOnly = Path.Combine(ChatConfigStore.DataRoot, "multi-archive-" + pairBc + ".jsonl");
            Directory.CreateDirectory(Path.GetDirectoryName(archiveOnly));
            File.WriteAllText(archiveOnly,
                JsonUtility.ToJson(new MultiMessage("user", "归档场")) + "\n"
                + JsonUtility.ToJson(new MultiMessage("A", "归档回复")) + "\n", new UTF8Encoding(false));

            var png = Path.Combine(_workDir, "legacy-bg.png");
            WritePng(png, 200, 100, Color.red);
            var storyBg = StoryBackgroundStore.SaveFromFile("multi", "theater", png);
            Check("migration.legacyBackgroundSaved", storyBg == StoryBackgroundSaveResult.Ok, "result=" + storyBg);

            bool createdFresh;
            var list = ChatConfigStore.EnsureMultiTheaters("model-a", "model-b", out createdFresh);
            Check("migration.multiplePairsCreated",
                !createdFresh && list.legacyMigrated && list.theaters.Count == 3
                && FindByModels(list, "model-a", "model-b") != null
                && FindByModels(list, "model-a", "model-c") != null
                && FindByModels(list, "model-b", "model-c") != null,
                "count=" + list.theaters.Count);
            var ab = FindByModels(list, "model-a", "model-b");
            var ac = FindByModels(list, "model-a", "model-c");
            var bc = FindByModels(list, "model-b", "model-c");
            Check("migration.currentUsesActiveAndLastB", ab != null && list.currentTheaterId == ab.id,
                "current=" + list.currentTheaterId + " ab=" + (ab != null ? ab.id : "-"));
            var abFull = ChatConfigStore.LoadMultiTheaterFullHistory(ab.id);
            Check("migration.historyFullAndSplit",
                abFull.Count == 205 && abFull[0].content == "旧剧场开场"
                && ChatConfigStore.LoadMultiTheaterHistory(ab.id).Count == 200
                && ChatConfigStore.LoadMultiTheaterArchive(ab.id).Count == 5
                && ab.title == "旧剧场开场",
                "full=" + abFull.Count + " live=" + ChatConfigStore.LoadMultiTheaterHistory(ab.id).Count
                + " archive=" + ChatConfigStore.LoadMultiTheaterArchive(ab.id).Count + " title=" + ab.title);
            Check("migration.archiveOnlyPair",
                bc != null && ChatConfigStore.LoadMultiTheaterFullHistory(bc.id).Count == 2
                && ChatConfigStore.LoadMultiTheaterHistory(bc.id).Count == 2
                && ChatConfigStore.LoadMultiTheaterArchive(bc.id).Count == 0,
                "bc=" + (bc != null ? bc.id : "-") + " full="
                + (bc != null ? ChatConfigStore.LoadMultiTheaterFullHistory(bc.id).Count : -1));
            Check("migration.acHistory",
                ac != null && ChatConfigStore.LoadMultiTheaterFullHistory(ac.id).Count == 3,
                "acFull=" + (ac != null ? ChatConfigStore.LoadMultiTheaterFullHistory(ac.id).Count : -1));
            Check("migration.sceneConfigCopied",
                ab.world == "雨夜小镇" && ab.mode == "round" && !ab.exprControl
                && Mathf.Abs(ab.layout.aFraction - 0.22f) < 0.001f
                && Mathf.Abs(ab.layout.scaleA - 1.5f) < 0.001f
                && ab.font.family == "kai" && Mathf.Abs(ab.font.size - 16f) < 0.001f
                && Mathf.Abs(ab.font.line - 1.9f) < 0.001f,
                "world=" + ab.world + " mode=" + ab.mode + " layoutA=" + ab.layout.aFraction
                + " font=" + ab.font.family + "/" + ab.font.size);
            Check("migration.personaCopiedWithoutSingleFreePrompt",
                ab.personaA.name == "阿A" && ab.personaA.desc == "温柔" && ab.personaA.style == "慢"
                && ab.personaA.greeting == "开场A" && ab.personaA.freePrompt == string.Empty
                && !ab.personaA.freePromptEnabled && ab.personaB.name == "小B",
                "a=" + ab.personaA.name + " free=" + ab.personaA.freePrompt);
            var pathAb = MultiBackgroundStore.GetImagePath(ab.id);
            var pathAc = MultiBackgroundStore.GetImagePath(ac.id);
            var pathBc = MultiBackgroundStore.GetImagePath(bc.id);
            Check("migration.backgroundCopiedIndependently",
                ab.bgPreset == "custom" && ab.bgLastPreset == "night" && File.Exists(pathAb)
                && File.Exists(pathAc) && File.Exists(pathBc)
                && pathAb != pathAc && pathAb != pathBc && pathAc != pathBc
                && MultiBackgroundStore.TryLoadTexture(ab.id, out var texA, out var stA) && stA == MultiBackgroundLoadStatus.Ok,
                "preset=" + ab.bgPreset + " last=" + ab.bgLastPreset);
            var global = ChatConfigStore.LoadLlm();
            var apiA = ChatConfigStore.ResolveRoleApi("model-a");
            var apiB = ChatConfigStore.ResolveRoleApi("model-b");
            Check("migration.sharedApiUntouched",
                global.apiKey == "d2v2-secret-key" && apiA.apiKey == "role-secret-a"
                && apiA.model == "role-model-a" && apiB.apiKey == "role-secret-b",
                "global=" + global.baseUrl + " aOverride=" + apiA.IsOverride);

            // 删掉非当前剧场的背景不应影响当前剧场
            string next;
            bool replacement;
            string error;
            var deleted = ChatConfigStore.DeleteMultiTheater(bc.id, out next, out replacement, out error);
            Check("migration.deleteNonCurrentKeepsOthersBackground",
                deleted && !replacement && next == list.currentTheaterId
                && File.Exists(pathAb) && File.Exists(pathAc) && !File.Exists(pathBc)
                && ChatConfigStore.GetMultiTheater(bc.id) == null,
                "deleted=" + deleted + " next=" + next);
        }

        // ------------------------------------------------------------------ 新建 / 上限 / 场景隔离

        private static void RunCopyAndLimitCases()
        {
            SetupLlm();
            SettingsStore.Current.activeModelId = "copy-a";
            SettingsStore.Save();
            ChatConfigStore.SaveLlm(new LlmConfig
            {
                baseUrl = "http://127.0.0.1:9/v1", apiKey = "keep-shared-key", model = "shared-model"
            });
            var list = ChatConfigStore.EnsureMultiTheaters("copy-a", "copy-b", out var fresh);
            var current = list.theaters[0];
            current.title = "原剧场";
            current.personaA = new ChatPersona
            {
                name = "甲", desc = "设定", style = "风格", greeting = "你好",
                freePrompt = "自由A", freePromptEnabled = true
            };
            current.personaB = new ChatPersona { name = "乙", desc = "设定B", greeting = "嗨" };
            current.world = "旧世界";
            current.mode = "director";
            current.exprControl = false;
            current.layout = new MultiLayout
            {
                bModelId = current.modelBId, aFraction = 0.2f, bFraction = 0.8f,
                aOffsetY = 0.75f, bOffsetY = 0.65f, scaleA = 1.3f, scaleB = 0.9f
            };
            current.font = new StoryFontSettings { family = "hei", size = 15f, line = 2.0f };
            var png = Path.Combine(_workDir, "copy-bg.png");
            WritePng(png, 180, 120, Color.green);
            Check("copy.customBgSaved", MultiBackgroundStore.SaveFromFile(current.id, png) == MultiBackgroundSaveResult.Ok);
            current.bgPreset = "custom";
            current.bgLastPreset = "night";
            string error;
            ChatConfigStore.SaveMultiTheaterInfo(current, out error);
            ChatConfigStore.TrySaveMultiTheaterHistory(current.id, MakeMessages(3, "旧消息"));
            var oldPath = MultiBackgroundStore.GetImagePath(current.id);

            MultiTheaterInfo created;
            var ok = ChatConfigStore.CreateMultiTheater(out created, out error);
            var list2 = ChatConfigStore.LoadMultiTheaterList();
            var oldAfter = ChatConfigStore.GetMultiTheater(current.id);
            var newPath = created != null ? MultiBackgroundStore.GetImagePath(created.id) : string.Empty;
            byte[] oldBytes = null;
            byte[] newBytes = null;
            MultiBackgroundStore.TryReadCustomBytes(current.id, out oldBytes);
            if (created != null) MultiBackgroundStore.TryReadCustomBytes(created.id, out newBytes);
            Check("copy.newTheaterCopiesCompleteScene",
                fresh && ok && created != null && created.id != current.id
                && created.title == ChatConfigStore.DefaultTheaterTitle
                && created.modelAId == current.modelAId && created.modelBId == current.modelBId
                && created.personaA.name == "甲" && created.personaA.freePrompt == "自由A"
                && created.personaA.freePromptEnabled && created.personaB.name == "乙"
                && created.world == "旧世界" && created.mode == "director" && !created.exprControl
                && Mathf.Abs(created.layout.aFraction - 0.2f) < 0.001f
                && Mathf.Abs(created.layout.scaleB - 0.9f) < 0.001f
                && created.font.family == "hei" && Mathf.Abs(created.font.size - 15f) < 0.001f
                && created.bgPreset == "custom" && created.bgLastPreset == "night"
                && File.Exists(newPath) && newPath != oldPath
                && oldBytes != null && newBytes != null && oldBytes.Length == newBytes.Length,
                "ok=" + ok + " id=" + (created != null ? created.id : "-") + " bg=" + newPath);
            Check("copy.newMessagesClearedOldKeptAndNoAutoLoad",
                ChatConfigStore.LoadMultiTheaterFullHistory(created.id).Count == 0
                && ChatConfigStore.LoadMultiTheaterFullHistory(current.id).Count == 3
                && oldAfter != null && oldAfter.world == "旧世界" && list2.theaters.Count == 2
                && list2.currentTheaterId == created.id,
                "new=" + ChatConfigStore.LoadMultiTheaterFullHistory(created.id).Count
                + " old=" + ChatConfigStore.LoadMultiTheaterFullHistory(current.id).Count);

            // 修改新剧场不影响旧剧场
            created.personaA.name = "新甲";
            created.world = "新世界";
            ChatConfigStore.SaveMultiTheaterInfo(created, out error);
            var oldAgain = ChatConfigStore.GetMultiTheater(current.id);
            Check("copy.sceneIsolated",
                oldAgain.personaA.name == "甲" && oldAgain.world == "旧世界"
                && ChatConfigStore.GetMultiTheater(created.id).personaA.name == "新甲",
                "old=" + oldAgain.personaA.name + " new=" + created.personaA.name);

            // 上限 50：把当前背景切默认加速，后续复制不再复制图片
            var latest = ChatConfigStore.GetMultiTheater(created.id);
            MultiBackgroundStore.Delete(latest.id);
            latest.bgPreset = "default";
            latest.bgLastPreset = "default";
            latest.personaA.name = "批量";
            latest.personaB.name = "批量B";
            ChatConfigStore.SaveMultiTheaterInfo(latest, out error);
            var limitHit = false;
            var limitError = string.Empty;
            var guard = 0;
            while (ChatConfigStore.LoadMultiTheaterList().theaters.Count < ChatConfigStore.MaxTheaters && guard < 60)
            {
                MultiTheaterInfo dummy;
                string e;
                if (!ChatConfigStore.CreateMultiTheater(out dummy, out e)) break;
                guard++;
            }

            var fullCount = ChatConfigStore.LoadMultiTheaterList().theaters.Count;
            MultiTheaterInfo overflow;
            string overError;
            limitHit = !ChatConfigStore.CreateMultiTheater(out overflow, out overError);
            limitError = overError;
            Check("copy.limit50",
                fullCount == ChatConfigStore.MaxTheaters && limitHit
                && limitError.Contains("上限") && limitError.Contains("50"),
                "count=" + fullCount + " error=" + limitError);

            // 满后可切换剧场且重启（重新读取列表）保持当前；删除一个后可再建
            var listBefore = ChatConfigStore.LoadMultiTheaterList();
            var target = listBefore.theaters[listBefore.theaters.Count - 1];
            Check("switch.persistCurrentAndRestart",
                ChatConfigStore.SwitchCurrentMultiTheater(target.id, out error)
                && ChatConfigStore.EnsureMultiTheaters(null, null).currentTheaterId == target.id,
                "target=" + target.id);
            var deleteId = listBefore.theaters[0].id;
            var delId = deleteId == target.id ? listBefore.theaters[1].id : deleteId;
            string next;
            bool replacement;
            var deleted = ChatConfigStore.DeleteMultiTheater(delId, out next, out replacement, out error);
            MultiTheaterInfo afterDelete;
            var canCreateAgain = ChatConfigStore.CreateMultiTheater(out afterDelete, out error);
            Check("copy.afterDeleteCanCreateAgain",
                deleted && !replacement && canCreateAgain
                && ChatConfigStore.LoadMultiTheaterList().theaters.Count == ChatConfigStore.MaxTheaters,
                "deleted=" + deleted + " again=" + canCreateAgain);
            var global = ChatConfigStore.LoadLlm();
            Check("copy.apiUntouchedByNewSwitchDelete",
                global.apiKey == "keep-shared-key" && global.model == "shared-model",
                "keyLen=" + global.apiKey.Length);
        }

        // ------------------------------------------------------------------ 删除 / 清空

        private static void RunDeleteAndClearCases()
        {
            SetupLlm();
            SettingsStore.Current.activeModelId = "del-a";
            SettingsStore.Current.storyFont.size = 14f;
            SettingsStore.Save();
            ChatConfigStore.EnsureMultiTheaters("del-a", "del-b", out var fresh);
            var first = ChatConfigStore.GetCurrentMultiTheater();
            MultiTheaterInfo second;
            string error;
            ChatConfigStore.CreateMultiTheater(out second, out error);
            var secondSaved = ChatConfigStore.GetMultiTheater(second.id);
            secondSaved.title = "第二场";
            secondSaved.updatedAt = 2000;
            secondSaved.personaA.name = "二A";
            secondSaved.personaB.name = "二B";
            ChatConfigStore.SaveMultiTheaterInfo(secondSaved, out error);
            MultiTheaterInfo third;
            ChatConfigStore.CreateMultiTheater(out third, out error);
            var thirdSaved = ChatConfigStore.GetMultiTheater(third.id);
            thirdSaved.title = "第三场";
            thirdSaved.updatedAt = 1000;
            ChatConfigStore.SaveMultiTheaterInfo(thirdSaved, out error);
            var firstSaved = ChatConfigStore.GetMultiTheater(first.id);
            firstSaved.updatedAt = 3000;
            ChatConfigStore.SaveMultiTheaterInfo(firstSaved, out error);

            var png1 = Path.Combine(_workDir, "d1.png");
            var png2 = Path.Combine(_workDir, "d2.png");
            WritePng(png1, 120, 80, Color.blue);
            WritePng(png2, 120, 80, Color.yellow);
            MultiBackgroundStore.SaveFromFile(first.id, png1);
            firstSaved = ChatConfigStore.GetMultiTheater(first.id);
            firstSaved.bgPreset = "custom";
            ChatConfigStore.SaveMultiTheaterInfo(firstSaved, out error);
            MultiBackgroundStore.SaveFromFile(second.id, png2);
            secondSaved = ChatConfigStore.GetMultiTheater(second.id);
            secondSaved.bgPreset = "custom";
            ChatConfigStore.SaveMultiTheaterInfo(secondSaved, out error);
            ChatConfigStore.TrySaveMultiTheaterHistory(first.id, MakeMessages(4, "第一场消息"));
            ChatConfigStore.TrySaveMultiTheaterHistory(second.id, MakeMessages(2, "第二场消息"));
            var bgSecond = MultiBackgroundStore.GetImagePath(second.id);
            ChatConfigStore.SwitchCurrentMultiTheater(first.id, out error);
            var firstLayout = string.Empty;

            // 清空当前（第一场）：只清 live+archive，保留 id/场景/模型/背景/API
            var cleared = ChatConfigStore.ClearMultiTheaterHistory(first.id, out error);
            var firstAfterClear = ChatConfigStore.GetMultiTheater(first.id);
            var apiAfterClear = ChatConfigStore.LoadLlm();
            Check("delete.clearKeepsSceneAndResetsTitle",
                cleared && firstAfterClear != null && firstAfterClear.id == first.id
                && ChatConfigStore.LoadMultiTheaterFullHistory(first.id).Count == 0
                && !File.Exists(ChatConfigStore.MultiTheaterArchivePath(first.id))
                && firstAfterClear.title == ChatConfigStore.DefaultTheaterTitle
                && firstAfterClear.bgPreset == "custom" && MultiBackgroundStore.HasCustom(first.id)
                && firstAfterClear.personaA.name == first.personaA.name
                && Mathf.Abs(firstAfterClear.font.size - 14f) < 0.01f
                && firstAfterClear.modelAId == first.modelAId && apiAfterClear.apiKey == "d2v2-secret-key",
                "cleared=" + cleared + " title=" + firstAfterClear.title);

            // 删当前切最近（第二场 updatedAt 最大）
            ChatConfigStore.TrySaveMultiTheaterHistory(first.id, MakeMessages(4, "第一场消息2"));
            string next;
            bool replacement;
            var deleted = ChatConfigStore.DeleteMultiTheater(first.id, out next, out replacement, out error);
            Check("delete.currentSwitchesToRecent",
                deleted && !replacement && next == second.id
                && ChatConfigStore.GetCurrentMultiTheater().id == second.id
                && ChatConfigStore.GetMultiTheater(first.id) == null
                && !File.Exists(MultiBackgroundStore.GetImagePath(first.id))
                && File.Exists(bgSecond) && MultiBackgroundStore.HasCustom(second.id),
                "next=" + next + " second=" + second.id);
            ChatConfigStore.TrySaveMultiTheaterHistory(first.id, MakeMessages(1, "迟到的旧回复"));
            Check("delete.deletedTheaterNotResurrected",
                ChatConfigStore.GetMultiTheater(first.id) == null
                && !File.Exists(ChatConfigStore.MultiTheaterLivePath(first.id)),
                "ghost=False");

            // 删除第二个（当前）切第三；删除最后一个自动新建空剧场
            var deleted2 = ChatConfigStore.DeleteMultiTheater(second.id, out next, out replacement, out error);
            Check("delete.currentSecondSwitchesThird",
                deleted2 && !replacement && next == third.id
                && ChatConfigStore.GetCurrentMultiTheater().id == third.id,
                "next=" + next);
            var deleted3 = ChatConfigStore.DeleteMultiTheater(third.id, out next, out replacement, out error);
            var remaining = ChatConfigStore.LoadMultiTheaterList();
            var replacementTheater = remaining.theaters.Count == 1 ? remaining.theaters[0] : null;
            Check("delete.lastCreatesEmptyTheater",
                deleted3 && replacement && next == remaining.currentTheaterId
                && replacementTheater != null && replacementTheater.title == ChatConfigStore.DefaultTheaterTitle
                && replacementTheater.modelAId == third.modelAId
                && replacementTheater.modelBId == third.modelBId
                && replacementTheater.world == string.Empty && replacementTheater.bgPreset == "default"
                && !MultiBackgroundStore.HasCustom(replacementTheater.id)
                && ChatConfigStore.LoadMultiTheaterFullHistory(replacementTheater.id).Count == 0
                && ChatConfigStore.LoadLlm().apiKey == "d2v2-secret-key",
                "count=" + remaining.theaters.Count + " id=" + next + " replacement=" + replacement);
        }

        // ------------------------------------------------------------------ 在途回合守卫（pair + sessionId + generation）

        private static void RunTurnGuardCases()
        {
            SetupLlm();
            SettingsStore.Current.activeModelId = "guard-a";
            SettingsStore.Save();
            ChatConfigStore.SaveRoleApi("guard-a", "", "", "");
            ChatConfigStore.SaveRoleApi("guard-b", "", "", "");
            ChatConfigStore.EnsureMultiTheaters("guard-a", "guard-b", out var fresh);
            var t1 = ChatConfigStore.GetCurrentMultiTheater();
            t1.title = "剧场一";
            t1.world = "世界一";
            t1.personaA = new ChatPersona
            {
                name = "甲", desc = "温柔", style = "慢", greeting = "开场",
                freePrompt = "T1自由提示", freePromptEnabled = true
            };
            t1.personaB = new ChatPersona { name = "乙" };
            string error;
            ChatConfigStore.SaveMultiTheaterInfo(t1, out error);
            MultiTheaterInfo t2;
            ChatConfigStore.CreateMultiTheater(out t2, out error);
            t2 = ChatConfigStore.GetMultiTheater(t2.id);
            t2.title = "剧场二";
            t2.world = "世界二";
            t2.personaA = new ChatPersona { name = "甲二", freePrompt = "T2自由", freePromptEnabled = true };
            t2.personaB = new ChatPersona { name = "乙二" };
            ChatConfigStore.SaveMultiTheaterInfo(t2, out error);

            var gate = new TaskCompletionSource<LlmChatResult>();
            var prompts = new List<string>();
            var calls = new List<string>();
            var service = new MultiChatService((url, key, model, msgs, token) =>
            {
                calls.Add(model);
                if (msgs.Count > 0) prompts.Add(msgs[0].content);
                return gate.Task;
            });
            service.RandomPickA = () => true;
            var guard = new MultiTurnGuard();
            var ctx = new MultiSendContext
            {
                SessionId = t1.id, ModelAId = "guard-a", ModelBId = "guard-b",
                NameA = "甲", NameB = "乙", World = t1.world, Mode = "random", ExprControl = true,
                PersonaA = t1.personaA.Clone(), PersonaB = t1.personaB.Clone(),
                ExpressionNamesA = new[] { "脸红" }, ExpressionNamesB = new string[0]
            };
            guard.SetPair("guard-a", "guard-b", t1.id);
            var start = service.StartTurn("在途测试", ctx);
            guard.Begin(start, "guard-a", "guard-b", t1.id);
            var visuals = 0;
            var stale = 0;
            var panelWrites = 0;
            var task = service.RunTurnAsync(start, () => guard.IsStillActive(start, true, false, true),
                default(CancellationToken), item =>
                {
                    if (guard.AcceptReply(start, item, true, false, true))
                    {
                        visuals++;
                        panelWrites++;
                    }
                    else
                    {
                        stale++;
                        if (guard.IsCurrentPair(item.ModelAId, item.ModelBId)
                            && guard.IsCurrentSession(item.SessionId)) panelWrites++;
                    }
                });
            // 切到同一 pair 但不同剧场/会话（sessionId 不同）
            guard.Detach();
            guard.SetPair("guard-a", "guard-b", t2.id);
            gate.SetResult(LlmChatResult.Success("旧剧场回复"));
            if (!task.Wait(5000)) throw new TimeoutException("v2 guard timeout");
            var t1Hist = ChatConfigStore.LoadMultiTheaterFullHistory(t1.id);
            var t2Hist = ChatConfigStore.LoadMultiTheaterFullHistory(t2.id);
            Check("guard.samePairDifferentSessionOnlyOldSaved",
                start.Accepted && start.SessionId == t1.id && start.Context.SessionId == t1.id
                && calls.Count == 1 && visuals == 0 && stale == 1 && panelWrites == 0
                && t1Hist.Count == 2 && t1Hist[0].who == "user" && t1Hist[1].content == "旧剧场回复"
                && t2Hist.Count == 0 && !task.Result.StillActive,
                "calls=" + calls.Count + " visuals=" + visuals + " stale=" + stale
                + " t1=" + t1Hist.Count + " t2=" + t2Hist.Count);
            Check("guard.freePromptUsedFromTheaterPersona",
                prompts.Count > 0 && prompts[0] == "T1自由提示", "prompt=" + (prompts.Count > 0 ? prompts[0] : "-"));

            // 当前剧场正常回合
            var calls2 = 0;
            var visuals2 = 0;
            var gate2 = new TaskCompletionSource<LlmChatResult>();
            service = new MultiChatService((url, key, model, msgs, token) =>
            {
                calls2++;
                return gate2.Task;
            });
            service.RandomPickA = () => true;
            guard.SetPair("guard-a", "guard-b", t2.id);
            var ctx2 = new MultiSendContext
            {
                SessionId = t2.id, ModelAId = "guard-a", ModelBId = "guard-b",
                NameA = "甲二", NameB = "乙二", World = t2.world, Mode = "random", ExprControl = true,
                PersonaA = t2.personaA.Clone(), PersonaB = t2.personaB.Clone()
            };
            var start2 = service.StartTurn("新剧场消息", ctx2);
            guard.Begin(start2, "guard-a", "guard-b", t2.id);
            var task2 = service.RunTurnAsync(start2, () => guard.IsStillActive(start2, true, false, true),
                default(CancellationToken), item =>
                {
                    if (guard.AcceptReply(start2, item, true, false, true)) visuals2++;
                });
            gate2.SetResult(LlmChatResult.Success("新剧场回复"));
            if (!task2.Wait(5000)) throw new TimeoutException("v2 current turn timeout");
            var t2After = ChatConfigStore.LoadMultiTheaterFullHistory(t2.id);
            var t1After = ChatConfigStore.LoadMultiTheaterFullHistory(t1.id);
            Check("guard.currentSessionTurnWorks",
                calls2 == 1 && visuals2 == 1 && t2After.Count == 2 && t2After[1].content == "新剧场回复"
                && t1After.Count == 2,
                "calls=" + calls2 + " visuals=" + visuals2 + " t2=" + t2After.Count);

            // 错误 session / generation / context 校验
            var g = new MultiTurnGuard();
            g.SetPair("guard-a", "guard-b", t1.id);
            var fakeCtx = ctx.Clone();
            fakeCtx.TurnGeneration = 5;
            fakeCtx.SessionId = t1.id;
            var fakeStart = new MultiTurnStart
            {
                Accepted = true, Generation = "5", TurnGeneration = 5, SessionId = t1.id,
                ModelAId = "guard-a", ModelBId = "guard-b", Context = fakeCtx
            };
            var fakeItem = new MultiReplyItem
            {
                Role = "A", SessionId = t1.id, ModelId = "guard-a", ModelAId = "guard-a", ModelBId = "guard-b",
                TurnGeneration = 5
            };
            g.Begin(fakeStart, "guard-a", "guard-b", t1.id);
            var okCurrent = g.AcceptReply(fakeStart, fakeItem, true, false);
            var wrongSession = g.AcceptReply(fakeStart,
                new MultiReplyItem
                {
                    Role = "A", SessionId = t2.id, ModelId = "guard-a", ModelAId = "guard-a",
                    ModelBId = "guard-b", TurnGeneration = 5
                }, true, false);
            var wrongGen = g.AcceptReply(fakeStart,
                new MultiReplyItem
                {
                    Role = "A", SessionId = t1.id, ModelId = "guard-a", ModelAId = "guard-a",
                    ModelBId = "guard-b", TurnGeneration = 4
                }, true, false);
            g.SetPair("guard-a", "guard-b", t2.id);
            var afterSwitchSession = !g.IsStillActive(fakeStart, true, false)
                && !g.AcceptReply(fakeStart, fakeItem, true, false);
            Check("guard.sessionAndGenerationChecks",
                okCurrent && !wrongSession && !wrongGen && afterSwitchSession
                && MultiTheaterLoadGuard.IsCurrent("s1", "s1", 2, 2)
                && !MultiTheaterLoadGuard.IsCurrent("s1", "s2", 2, 2)
                && !MultiTheaterLoadGuard.IsCurrent("s1", "s1", 1, 2),
                "ok=" + okCurrent + " wrongSession=" + wrongSession + " wrongGen=" + wrongGen
                + " switched=" + afterSwitchSession);

            // 清空当前剧场后在途旧回复不再写回清空后的记录
            var gate3 = new TaskCompletionSource<LlmChatResult>();
            service = new MultiChatService((url, key, model, msgs, token) => gate3.Task);
            service.RandomPickA = () => true;
            guard.SetPair("guard-a", "guard-b", t1.id);
            var start3 = service.StartTurn("清空在途", ctx.Clone());
            guard.Begin(start3, "guard-a", "guard-b", t1.id);
            var task3 = service.RunTurnAsync(start3, () => guard.IsStillActive(start3, true, false, true));
            guard.Detach();
            var clearedInFlight = ChatConfigStore.ClearMultiTheaterHistory(t1.id, out var clearError);
            gate3.SetResult(LlmChatResult.Success("迟到的旧回复"));
            if (!task3.Wait(5000)) throw new TimeoutException("v2 clear epoch timeout");
            Check("guard.clearDropsInFlightStaleReply",
                clearedInFlight && ChatConfigStore.LoadMultiTheaterFullHistory(t1.id).Count == 0,
                "cleared=" + clearedInFlight + " hist="
                + ChatConfigStore.LoadMultiTheaterFullHistory(t1.id).Count + " err=" + clearError);

            bool needA;
            bool needB;
            MultiTheaterModelSwap.Plan("a", "b", "a", "b", out needA, out needB);
            var samePlan = !needA && !needB;
            MultiTheaterModelSwap.Plan("a", "b", "c", "b", out needA, out needB);
            var aOnly = needA && !needB;
            MultiTheaterModelSwap.Plan("a", "b", "c", "d", out needA, out needB);
            Check("guard.modelSwapPlan", samePlan && aOnly && needA && needB,
                "same=" + samePlan + " aOnly=" + aOnly);
        }

        // ------------------------------------------------------------------ 背景存储

        private static void RunBackgroundCases()
        {
            var png = Path.Combine(_workDir, "bg.png");
            var png2 = Path.Combine(_workDir, "bg2.png");
            WritePng(png, 1600, 800, Color.cyan);
            WritePng(png2, 100, 100, Color.magenta);
            var r1 = MultiBackgroundStore.SaveFromFile("t1", png);
            var r2 = MultiBackgroundStore.SaveFromFile("t2", png2);
            var path1 = MultiBackgroundStore.GetImagePath("t1");
            var path2 = MultiBackgroundStore.GetImagePath("t2");
            Texture2D tex;
            MultiBackgroundLoadStatus st;
            var loaded = MultiBackgroundStore.TryLoadTexture("t1", out tex, out st);
            Check("bg.saveCompressAndLoad",
                r1 == MultiBackgroundSaveResult.Ok && r2 == MultiBackgroundSaveResult.Ok
                && loaded && st == MultiBackgroundLoadStatus.Ok && tex != null
                && tex.width <= MultiBackgroundStore.MaxDimension && tex.height <= MultiBackgroundStore.MaxDimension
                && tex.width == 1280 && path1 != path2,
                "r1=" + r1 + " size=" + (tex != null ? tex.width + "x" + tex.height : "-"));

            var copy = MultiBackgroundStore.CopyCustom("t1", "t3");
            var path3 = MultiBackgroundStore.GetImagePath("t3");
            Check("bg.copyIndependent",
                copy == MultiBackgroundSaveResult.Ok && File.Exists(path3) && path3 != path1,
                "copy=" + copy);
            Check("bg.deleteOnlyTarget",
                MultiBackgroundStore.Delete("t1") && !File.Exists(path1)
                && File.Exists(path2) && File.Exists(path3),
                "afterDelete");

            // 主文件损坏回退 .bak 并修复
            var bytes = File.ReadAllBytes(path2);
            File.WriteAllBytes(path2 + ".bak", bytes);
            File.WriteAllBytes(path2, Encoding.UTF8.GetBytes("corrupt"));
            var recovered = MultiBackgroundStore.TryLoadTexture("t2", out tex, out st);
            var mainFixed = File.ReadAllBytes(path2);
            Check("bg.corruptFallbackBak",
                recovered && st == MultiBackgroundLoadStatus.Ok && mainFixed.Length == bytes.Length,
                "recovered=" + recovered + " status=" + st);

            File.WriteAllBytes(path2, Encoding.UTF8.GetBytes("corrupt"));
            File.WriteAllBytes(path2 + ".bak", Encoding.UTF8.GetBytes("corrupt"));
            var bothBad = MultiBackgroundStore.TryLoadTexture("t2", out tex, out st);
            Check("bg.corruptBothFails", !bothBad && st == MultiBackgroundLoadStatus.DecodeFailed,
                "status=" + st);
            var missing = MultiBackgroundStore.TryLoadTexture("nope", out tex, out st);
            Check("bg.missingStatus", !missing && st == MultiBackgroundLoadStatus.NoEntry, "status=" + st);

            var badFile = Path.Combine(_workDir, "bad.png");
            File.WriteAllBytes(badFile, Encoding.UTF8.GetBytes("not an image"));
            Check("bg.invalidSourceRejected",
                MultiBackgroundStore.SaveFromFile("tx", badFile) == MultiBackgroundSaveResult.DecodeFailed);

            // 超大尺寸头 / 解码炸弹拒绝
            var bomb = new byte[64];
            bomb[0] = 0x89; bomb[1] = 0x50; bomb[2] = 0x4E; bomb[3] = 0x47;
            bomb[4] = 0x0D; bomb[5] = 0x0A; bomb[6] = 0x1A; bomb[7] = 0x0A;
            bomb[16] = 0x00; bomb[17] = 0x01; bomb[18] = 0x00; bomb[19] = 0x00;
            bomb[20] = 0x00; bomb[21] = 0x00; bomb[22] = 0x10; bomb[23] = 0x00;
            byte[] jpeg;
            string err;
            Check("bg.dimensionBombRejected",
                !MultiBackgroundStore.ValidateAndCompress(bomb, out jpeg, out err) && !string.IsNullOrEmpty(err),
                "error=" + err);
            Check("bg.base64InvalidRejected",
                !MultiBackgroundStore.DecodeExportBase64("!!!not-base64!!!", out jpeg, out err)
                && !string.IsNullOrEmpty(err), "error=" + err);
            Check("bg.base64TooLongRejected",
                !MultiBackgroundStore.DecodeExportBase64(new string('A', MultiBackgroundStore.MaxImportBase64Chars + 4),
                    out jpeg, out err) && !string.IsNullOrEmpty(err), "error=" + err);
        }

        // ------------------------------------------------------------------ 导出 / 导入

        private static MultiTheaterInfo SetupTransferTheater(out MultiTheaterInfo other)
        {
            SetupLlm();
            SettingsStore.Current.activeModelId = "tr-a";
            SettingsStore.Save();
            ChatConfigStore.SaveRoleApi("tr-a", "http://10.0.0.2:9/v1", "tr-role-key-a", "tr-model-a");
            ChatConfigStore.SaveRoleApi("tr-b", "http://10.0.0.3:9/v1", "tr-role-key-b", "tr-model-b");
            ChatConfigStore.EnsureMultiTheaters("tr-a", "tr-b", out var fresh);
            var t = ChatConfigStore.GetCurrentMultiTheater();
            t.title = "导出标题";
            t.personaA = new ChatPersona
            {
                name = "导甲", desc = "描述", style = "风格", greeting = "开场",
                freePrompt = "导出自由提示", freePromptEnabled = true
            };
            t.personaB = new ChatPersona { name = "导乙" };
            t.world = "导出世界";
            t.mode = "director";
            t.exprControl = false;
            t.layout = new MultiLayout
            {
                bModelId = "tr-b", aFraction = 0.18f, bFraction = 0.82f,
                aOffsetY = 0.72f, bOffsetY = 0.66f, scaleA = 1.4f, scaleB = 0.85f
            };
            t.font = new StoryFontSettings { family = "song", size = 17f, line = 2.1f };
            var png = Path.Combine(_workDir, "tr-bg.png");
            WritePng(png, 240, 120, Color.white);
            MultiBackgroundStore.SaveFromFile(t.id, png);
            t.bgPreset = "custom";
            t.bgLastPreset = "day";
            string error;
            ChatConfigStore.SaveMultiTheaterInfo(t, out error);
            ChatConfigStore.TrySaveMultiTheaterHistory(t.id, MakeMessages(205, "导出消息"));
            MultiTheaterInfo second;
            ChatConfigStore.CreateMultiTheater(out second, out error);
            other = ChatConfigStore.GetMultiTheater(second.id);
            other.title = "另一个剧场";
            var otherPng = Path.Combine(_workDir, "tr-bg-other.png");
            WritePng(otherPng, 160, 90, Color.black);
            MultiBackgroundStore.SaveFromFile(other.id, otherPng);
            other.bgPreset = "custom";
            other.bgLastPreset = "day";
            ChatConfigStore.SaveMultiTheaterInfo(other, out error);
            ChatConfigStore.TrySaveMultiTheaterHistory(other.id, MakeMessages(1, "别场消息"));
            ChatConfigStore.SwitchCurrentMultiTheater(t.id, out error);
            return ChatConfigStore.GetMultiTheater(t.id);
        }

        private static void RunTransferCases()
        {
            var t = SetupTransferTheater(out var other);
            string error;
            var json = MultiTheaterTransfer.BuildExportJson(t.id, out error);
            var parsed = JsonUtility.FromJson<MultiTheaterExportFile>(json);
            var bgPath = MultiBackgroundStore.GetImagePath(t.id);
            Check("transfer.exportCompleteSceneAndMessages",
                string.IsNullOrEmpty(error) && parsed != null && parsed.version == 2
                && parsed.modelAId == t.modelAId && parsed.modelBId == t.modelBId
                && parsed.modelAName == t.modelAName && parsed.modelBName == t.modelBName
                && parsed.sessionId == t.id && parsed.title == "导出标题"
                && parsed.world == "导出世界" && parsed.mode == "director" && !parsed.exprControl
                && parsed.personaA.name == "导甲" && parsed.personaA.freePrompt == "导出自由提示"
                && parsed.personaA.freePromptEnabled
                && Mathf.Abs(parsed.layout.aFraction - 0.18f) < 0.001f
                && parsed.font.family == "song" && Mathf.Abs(parsed.font.size - 17f) < 0.001f
                && parsed.bgPreset == "custom" && parsed.bgLastPreset == "day"
                && !string.IsNullOrEmpty(parsed.backgroundImageBase64)
                && parsed.messages.Count == 205 && parsed.messages[0].content == "导出消息",
                "err=" + error + " len=" + (json != null ? json.Length : 0));
            Check("transfer.exportNoSecretsOrPaths",
                json.IndexOf("apiKey", StringComparison.OrdinalIgnoreCase) < 0
                && json.IndexOf("d2v2-secret-key", StringComparison.Ordinal) < 0
                && json.IndexOf("tr-role-key-a", StringComparison.Ordinal) < 0
                && json.IndexOf("tr-role-key-b", StringComparison.Ordinal) < 0
                && json.IndexOf(ChatConfigStore.DataRoot, StringComparison.Ordinal) < 0
                && (string.IsNullOrEmpty(bgPath) || json.IndexOf(bgPath, StringComparison.Ordinal) < 0)
                && json.IndexOf(".jpg", StringComparison.OrdinalIgnoreCase) < 0,
                "len=" + json.Length);

            var audit = MultiTheaterTransfer.AuditImport(json, new[] { "tr-a", "tr-b", "tr-c" }, false);
            Check("transfer.auditOk",
                audit.Status == MultiTheaterImportStatus.Ok && audit.Messages.Count == 205
                && audit.HasCustomBackground && audit.BackgroundJpeg != null && audit.BackgroundJpeg.Length > 0
                && audit.PersonaA.freePrompt == "导出自由提示" && audit.Title == "导出标题"
                && audit.Layout.aFraction == 0.18f && audit.Font.family == "song",
                "status=" + audit.Status + " error=" + audit.Error);

            // 非法/过大/模型/图片校验
            Check("transfer.invalidEmpty", MultiTheaterTransfer.AuditImport("", new[] { "tr-a", "tr-b" }, false)
                .Status == MultiTheaterImportStatus.Invalid);
            Check("transfer.invalidJson", MultiTheaterTransfer.AuditImport("{bad", new[] { "tr-a", "tr-b" }, false)
                .Status == MultiTheaterImportStatus.Invalid);
            Check("transfer.tooLarge", MultiTheaterTransfer.AuditImport(
                new string('x', ChatConfigStore.MaxTheaterTransferBytes + 10), new[] { "tr-a", "tr-b" }, false)
                .Status == MultiTheaterImportStatus.TooLarge);
            var wrongVersion = MultiTheaterTransfer.AuditImport(
                json.Replace("\"version\": 2", "\"version\": 1"), new[] { "tr-a", "tr-b" }, false);
            Check("transfer.wrongVersion", wrongVersion.Status == MultiTheaterImportStatus.Invalid,
                "status=" + wrongVersion.Status);
            var missingModel = MultiTheaterTransfer.AuditImport(json, new[] { "tr-a" }, false);
            Check("transfer.modelUnavailable", missingModel.Status == MultiTheaterImportStatus.ModelUnavailable
                && missingModel.Error.Contains("tr-b"), "status=" + missingModel.Status);
            var sameModels = MultiTheaterTransfer.AuditImport(
                json.Replace("\"modelBId\": \"tr-b\"", "\"modelBId\": \"tr-a\""), new[] { "tr-a", "tr-b" }, false);
            Check("transfer.sameModelRejected", sameModels.Status == MultiTheaterImportStatus.Invalid,
                "status=" + sameModels.Status);
            var noPersona = MultiTheaterTransfer.AuditImport(
                json.Replace("\"personaA\"", "\"personaX\""), new[] { "tr-a", "tr-b" }, false);
            Check("transfer.missingPersonaRejected", noPersona.Status == MultiTheaterImportStatus.Invalid,
                "status=" + noPersona.Status);
            var badMode = MultiTheaterTransfer.AuditImport(
                json.Replace("\"mode\": \"director\"", "\"mode\": \"bogus\""), new[] { "tr-a", "tr-b" }, false);
            Check("transfer.badModeRejected", badMode.Status == MultiTheaterImportStatus.Invalid,
                "status=" + badMode.Status);
            var badFont = MultiTheaterTransfer.AuditImport(
                json.Replace("\"family\": \"song\"", "\"family\": \"weird\""), new[] { "tr-a", "tr-b" }, false);
            Check("transfer.badFontRejected", badFont.Status == MultiTheaterImportStatus.Invalid,
                "status=" + badFont.Status);
            var badPreset = MultiTheaterTransfer.AuditImport(
                json.Replace("\"bgPreset\": \"custom\"", "\"bgPreset\": \"weird\""), new[] { "tr-a", "tr-b" }, false);
            Check("transfer.badPresetRejected", badPreset.Status == MultiTheaterImportStatus.Invalid,
                "status=" + badPreset.Status);
            var badWho = MultiTheaterTransfer.AuditImport(
                json.Replace("\"who\": \"user\"", "\"who\": \"C\""), new[] { "tr-a", "tr-b" }, false);
            Check("transfer.badWhoRejected", badWho.Status == MultiTheaterImportStatus.Invalid,
                "status=" + badWho.Status);
            var customNoImage = MultiTheaterTransfer.AuditImport(
                json.Replace(parsed.backgroundImageBase64, ""), new[] { "tr-a", "tr-b" }, false);
            Check("transfer.customWithoutImageRejected",
                customNoImage.Status == MultiTheaterImportStatus.Invalid, "status=" + customNoImage.Status);
            var badBase64 = MultiTheaterTransfer.AuditImport(
                json.Replace(parsed.backgroundImageBase64, "!!!"), new[] { "tr-a", "tr-b" }, false);
            Check("transfer.badBase64Rejected",
                badBase64.Status == MultiTheaterImportStatus.Invalid, "status=" + badBase64.Status);
            var builtInA = MultiTheaterTransfer.AuditImport(
                json.Replace("\"modelAId\": \"tr-a\"", "\"modelAId\": \"\""), new[] { "tr-a", "tr-b" }, false);
            var builtInAOk = MultiTheaterTransfer.AuditImport(
                json.Replace("\"modelAId\": \"tr-a\"", "\"modelAId\": \"\""), new[] { "tr-a", "tr-b" }, true);
            Check("transfer.builtInAModelCheck",
                builtInA.Status == MultiTheaterImportStatus.ModelUnavailable
                && builtInAOk.Status == MultiTheaterImportStatus.Ok,
                "noBuiltin=" + builtInA.Status + " withBuiltin=" + builtInAOk.Status);

            // 应用导入：当前 session id 不变、不新建剧场、不覆盖 API/Key、背景独立
            var otherBgBefore = MultiBackgroundStore.TryReadCustomBytes(other.id, out var otherBgBytes)
                ? otherBgBytes : null;
            var currentBgOld = MultiBackgroundStore.GetImagePath(t.id);
            SetupLlm("http://127.0.0.1:9/v1", "keep-during-import", "keep-model");
            var beforeCount = ChatConfigStore.LoadMultiTheaterList().theaters.Count;
            var auditGood = MultiTheaterTransfer.AuditImport(json, new[] { "tr-a", "tr-b" }, false);
            var applied = MultiTheaterTransfer.ApplyImport(t.id, auditGood, out error);
            var after = ChatConfigStore.GetMultiTheater(t.id);
            var afterList = ChatConfigStore.LoadMultiTheaterList();
            var afterFull = ChatConfigStore.LoadMultiTheaterFullHistory(t.id);
            var afterBgPath = MultiBackgroundStore.GetImagePath(t.id);
            var globalAfter = ChatConfigStore.LoadLlm();
            var apiAAfter = ChatConfigStore.ResolveRoleApi("tr-a");
            Check("transfer.applyReplacesCurrentAndKeepsId",
                applied && string.IsNullOrEmpty(error) && after != null && after.id == t.id
                && afterList.theaters.Count == beforeCount && afterList.currentTheaterId == t.id
                && after.title == "导出标题" && after.world == "导出世界" && after.mode == "director"
                && !after.exprControl && after.personaA.name == "导甲"
                && after.personaA.freePrompt == "导出自由提示" && after.personaA.freePromptEnabled
                && Mathf.Abs(after.layout.aFraction - 0.18f) < 0.001f
                && after.font.family == "song" && after.bgPreset == "custom"
                && after.bgLastPreset == "day" && after.modelAId == "tr-a" && after.modelBId == "tr-b"
                && afterFull.Count == 205 && afterFull[0].content == "导出消息"
                && ChatConfigStore.LoadMultiTheaterHistory(t.id).Count == 200
                && ChatConfigStore.LoadMultiTheaterArchive(t.id).Count == 5
                && File.Exists(afterBgPath) && afterBgPath != currentBgOld,
                "applied=" + applied + " err=" + error + " full=" + afterFull.Count);
            Check("transfer.applyKeepsOtherTheaterAndApi",
                other != null && ChatConfigStore.GetMultiTheater(other.id).title == "另一个剧场"
                && MultiBackgroundStore.HasCustom(other.id)
                && (otherBgBefore == null || (MultiBackgroundStore.TryReadCustomBytes(other.id, out var ob)
                    && ob != null && ob.Length == otherBgBefore.Length))
                && globalAfter.apiKey == "keep-during-import" && globalAfter.baseUrl == "http://127.0.0.1:9/v1"
                && globalAfter.model == "keep-model" && apiAAfter.apiKey == "tr-role-key-a",
                "other=" + other.id + " key=" + (globalAfter.apiKey == "keep-during-import"));

            // 写入失败回滚（不丢当前剧场）
            var t2 = ChatConfigStore.GetMultiTheater(t.id);
            t2.personaA.name = "导出后改甲";
            t2.world = "导出后改世界";
            ChatConfigStore.SaveMultiTheaterInfo(t2, out error);
            var stable = ChatConfigStore.GetMultiTheater(t.id);
            var stableFull = ChatConfigStore.LoadMultiTheaterFullHistory(t.id);
            MultiBackgroundStore.TryReadCustomBytes(t.id, out var stableBg);
            // 构造一个不同的导入文件：改变 world/title/消息/背景
            var alt = JsonUtility.FromJson<MultiTheaterExportFile>(json);
            alt.title = "第二次导入";
            alt.world = "第二世界";
            alt.messages = MakeMessages(2, "第二导入消息");
            var altJson = JsonUtility.ToJson(alt, true);
            var altAudit = MultiTheaterTransfer.AuditImport(altJson, new[] { "tr-a", "tr-b" }, false);
            ChatConfigStore.TestFailStep = step => step == "writeTmp";
            var failed = MultiTheaterTransfer.ApplyImport(t.id, altAudit, out error);
            ChatConfigStore.TestFailStep = null;
            var afterFail = ChatConfigStore.GetMultiTheater(t.id);
            var afterFailFull = ChatConfigStore.LoadMultiTheaterFullHistory(t.id);
            MultiBackgroundStore.TryReadCustomBytes(t.id, out var afterFailBg);
            Check("transfer.writeFailRollsBack",
                !failed && afterFail.personaA.name == "导出后改甲"
                && afterFail.world == "导出后改世界" && afterFail.title == stable.title
                && afterFailFull.Count == stableFull.Count
                && afterFailBg != null && stableBg != null
                && Convert.ToBase64String(afterFailBg) == Convert.ToBase64String(stableBg),
                "failed=" + failed + " err=" + error + " full=" + afterFailFull.Count);

            // 导出过大校验
            ChatConfigStore.ReplaceMultiTheaterHistory(t.id, new List<MultiMessage>
            {
                new MultiMessage("user", new string('x', ChatConfigStore.MaxTheaterTransferBytes + 100))
            });
            var huge = MultiTheaterTransfer.BuildExportJson(t.id, out error);
            Check("transfer.exportTooLargeRejected",
                string.IsNullOrEmpty(huge) && error.Contains("过大"), "error=" + error);
        }

        // ------------------------------------------------------------------ 清除密钥

        private static void RunClearKeyCases()
        {
            SetupLlm("http://global.example/v1", "global-secret-clear", "global-model");
            SettingsStore.Current.activeModelId = "key-a";
            SettingsStore.Save();
            ChatConfigStore.SaveRoleApi("key-a", "http://a.example/v1", "role-secret-a", "model-a");
            ChatConfigStore.SaveRoleApi("key-b", "http://b.example/v1", "role-secret-b", "model-b");
            ChatConfigStore.SaveRoleApi("key-c", "http://c.example/v1", "role-secret-c", "model-c");
            ChatConfigStore.EnsureMultiTheaters("key-a", "key-b", out var fresh);
            MultiTheaterInfo second;
            string error;
            ChatConfigStore.CreateMultiTheater(out second, out error);
            var secondInfo = ChatConfigStore.GetMultiTheater(second.id);
            secondInfo.modelAId = "key-c";
            secondInfo.modelBId = "key-b";
            ChatConfigStore.SaveMultiTheaterInfo(secondInfo, out error);
            var exportBefore = MultiTheaterTransfer.BuildExportJson(ChatConfigStore.GetCurrentMultiTheater().id, out error);
            var cleared = ChatConfigStore.ClearSharedAndAllRoleApiKeys();
            var g = ChatConfigStore.LoadLlm();
            var a = ChatConfigStore.ResolveRoleApi("key-a");
            var b = ChatConfigStore.ResolveRoleApi("key-b");
            var c = ChatConfigStore.ResolveRoleApi("key-c");
            var residue = false;
            var files = Directory.GetFiles(ChatConfigStore.DataRoot, "*");
            foreach (var f in files)
            {
                var name = Path.GetFileName(f);
                if (!name.StartsWith("chat-cfg-", StringComparison.Ordinal)
                    && !name.StartsWith("llm.json", StringComparison.Ordinal)) continue;
                var text = File.ReadAllText(f);
                if (text.Contains("global-secret-clear") || text.Contains("role-secret-")
                    || text.Contains("key-a_") || text.Contains("secret"))
                {
                    // 只检查密钥字符串
                    if (text.Contains("global-secret-clear") || text.Contains("role-secret-")) residue = true;
                }
            }

            Check("key.clearSharedAndAllOverrides",
                cleared && g.apiKey.Length == 0 && a.apiKey.Length == 0 && b.apiKey.Length == 0
                && c.apiKey.Length == 0 && g.baseUrl == "http://global.example/v1" && g.model == "global-model"
                && a.baseUrl == "http://a.example/v1" && a.model == "model-a" && !residue,
                "cleared=" + cleared + " residue=" + residue);

            // 新建/切换/导出/导入不得恢复旧 Key
            MultiTheaterInfo copied;
            ChatConfigStore.CreateMultiTheater(out copied, out error);
            var exportAfter = MultiTheaterTransfer.BuildExportJson(copied.id, out error);
            var audit = MultiTheaterTransfer.AuditImport(exportAfter, new[] { "key-a", "key-b", "key-c" }, false);
            var imported = MultiTheaterTransfer.ApplyImport(copied.id, audit, out error);
            var after = ChatConfigStore.LoadLlm();
            Check("key.notRestoredByTheaterOps",
                exportAfter.IndexOf("global-secret-clear", StringComparison.Ordinal) < 0
                && exportAfter.IndexOf("role-secret-", StringComparison.Ordinal) < 0
                && exportBefore.IndexOf("secret", StringComparison.OrdinalIgnoreCase) < 0
                && imported && after.apiKey.Length == 0
                && ChatConfigStore.ResolveRoleApi("key-a").apiKey.Length == 0,
                "imported=" + imported);

            // 导入不覆盖当前 API 配置/Key
            SetupLlm("http://current.example/v1", "current-new-key", "current-model");
            var appliedAgain = MultiTheaterTransfer.ApplyImport(copied.id, audit, out error);
            var g2 = ChatConfigStore.LoadLlm();
            Check("key.importDoesNotOverwriteCurrentApi",
                appliedAgain && g2.apiKey == "current-new-key" && g2.baseUrl == "http://current.example/v1"
                && g2.model == "current-model",
                "key=" + g2.apiKey);

            // 删除/清空当前剧场也不自动清 Key
            string next;
            bool replacement;
            var clearedHist = ChatConfigStore.ClearMultiTheaterHistory(copied.id, out error);
            var deleted = ChatConfigStore.DeleteMultiTheater(copied.id, out next, out replacement, out error);
            Check("key.deleteClearDoNotAutoClearKey",
                clearedHist && deleted && ChatConfigStore.LoadLlm().apiKey == "current-new-key",
                "key=" + ChatConfigStore.LoadLlm().apiKey);
        }

        // ------------------------------------------------------------------ UI / 加载态

        private static string MethodBody(string source, string signature, string nextSignature)
        {
            var start = source.IndexOf(signature, StringComparison.Ordinal);
            if (start < 0) return string.Empty;
            var end = string.IsNullOrEmpty(nextSignature)
                ? source.Length
                : source.IndexOf(nextSignature, start + signature.Length, StringComparison.Ordinal);
            if (end < 0) end = source.Length;
            return source.Substring(start, end - start);
        }

        private static void RunKeyScrubCases()
        {
            SetupLlm("http://scrub.example/v1", "sk-main-123", "scrub-model");
            ChatConfigStore.SaveRoleApi("scrub-a", "http://scrub-a.example/v1", "sk-role-a", "model-a");
            ChatConfigStore.SaveRoleApi("scrub-b", "http://scrub-b.example/v1", "sk-role-b", "model-b");
            var llmText = File.ReadAllText(ChatConfigStore.LlmPath);
            File.WriteAllText(ChatConfigStore.LlmPath + ".bak", llmText);
            File.WriteAllText(ChatConfigStore.LlmPath + ".recover-old", llmText);
            File.WriteAllText(ChatConfigStore.LlmPath + ".tmp", llmText);
            var cfgA = ChatConfigStore.ModelConfigPath("scrub-a");
            var cfgAText = File.ReadAllText(cfgA);
            File.WriteAllText(cfgA + ".bak", cfgAText);
            File.WriteAllText(cfgA + ".recover-old", cfgAText);
            File.WriteAllText(cfgA + ".tmp", cfgAText);
            var cleared = ChatConfigStore.ClearSharedAndAllRoleApiKeys();
            var residue = false;
            foreach (var file in Directory.GetFiles(ChatConfigStore.DataRoot))
            {
                var name = Path.GetFileName(file);
                if (!name.StartsWith("llm.json", StringComparison.Ordinal)
                    && !name.StartsWith("chat-cfg-", StringComparison.Ordinal)) continue;
                if (File.ReadAllText(file).Contains("sk-")) residue = true;
            }

            var g = ChatConfigStore.LoadLlm();
            var a = ChatConfigStore.ResolveRoleApi("scrub-a");
            var b = ChatConfigStore.ResolveRoleApi("scrub-b");
            Check("keyscrub.sharedMainAndAllSidecarsCleared",
                cleared && !residue && g.apiKey.Length == 0 && a.apiKey.Length == 0 && b.apiKey.Length == 0
                && g.baseUrl == "http://scrub.example/v1" && g.model == "scrub-model"
                && a.baseUrl == "http://scrub-a.example/v1" && a.model == "model-a"
                && !File.Exists(ChatConfigStore.LlmPath + ".tmp")
                && !File.Exists(ChatConfigStore.LlmPath + ".recover-old")
                && !File.Exists(cfgA + ".tmp") && !File.Exists(cfgA + ".recover-old"),
                "cleared=" + cleared + " residue=" + residue);

            // 仅 .bak / .recover-old / .tmp（无主文件）也必须清干净
            ResetRoot("keyscrub-onlybak");
            SetupLlm("http://onlybak.example/v1", "sk-onlybak-main", "only-model");
            var onlyText = File.ReadAllText(ChatConfigStore.LlmPath);
            File.Delete(ChatConfigStore.LlmPath);
            File.WriteAllText(ChatConfigStore.LlmPath + ".bak", onlyText);
            File.WriteAllText(ChatConfigStore.LlmPath + ".recover-old", onlyText);
            File.WriteAllText(ChatConfigStore.LlmPath + ".tmp", onlyText);
            var onlyCleared = ChatConfigStore.ClearApiKey();
            var onlyResidue = false;
            foreach (var file in Directory.GetFiles(ChatConfigStore.DataRoot))
            {
                if (File.ReadAllText(file).Contains("sk-")) onlyResidue = true;
            }

            var onlyLoaded = ChatConfigStore.LoadLlm();
            Check("keyscrub.onlyBakRecoverTmpClearedNoMain",
                onlyCleared && !onlyResidue && onlyLoaded.apiKey.Length == 0
                && onlyLoaded.baseUrl == "http://onlybak.example/v1" && onlyLoaded.model == "only-model"
                && !File.Exists(ChatConfigStore.LlmPath + ".recover-old")
                && !File.Exists(ChatConfigStore.LlmPath + ".tmp"),
                "cleared=" + onlyCleared + " residue=" + onlyResidue);

            // 写主文件失败：返回 false，不误报成功
            ResetRoot("keyscrub-fail");
            SetupLlm("http://fail.example/v1", "sk-fail-main", "fail-model");
            ChatConfigStore.SaveRoleApi("fail-a", "http://fail-a.example/v1", "sk-fail-role", "model-a");
            ChatConfigStore.TestFailStep = step => step == "clearWrite:llm.json";
            var failCleared = ChatConfigStore.ClearSharedAndAllRoleApiKeys();
            var failStill = ChatConfigStore.LoadLlm().apiKey;
            ChatConfigStore.TestFailStep = null;
            var retryCleared = ChatConfigStore.ClearSharedAndAllRoleApiKeys();
            Check("keyscrub.writeFailureReturnsFalseThenRetrySucceeds",
                !failCleared && failStill == "sk-fail-main" && retryCleared
                && ChatConfigStore.LoadLlm().apiKey.Length == 0
                && ChatConfigStore.ResolveRoleApi("fail-a").apiKey.Length == 0,
                "fail=" + failCleared + " still=" + (failStill.Length > 0) + " retry=" + retryCleared);

            // 临时文件删除失败：仍含 secret 时返回 false
            ResetRoot("keyscrub-tmpfail");
            SetupLlm("http://tmpfail.example/v1", "sk-tmp-main", "tmp-model");
            File.WriteAllText(ChatConfigStore.LlmPath + ".tmp", File.ReadAllText(ChatConfigStore.LlmPath));
            ChatConfigStore.TestFailStep = step => step == "clearDelete:llm.json.tmp";
            var tmpFailCleared = ChatConfigStore.ClearApiKey();
            ChatConfigStore.TestFailStep = null;
            Check("keyscrub.transientDeleteFailureReturnsFalse",
                !tmpFailCleared && File.Exists(ChatConfigStore.LlmPath + ".tmp"),
                "cleared=" + tmpFailCleared);

            // SaveModelConfig 失败返回 false（成功返回 true）
            ResetRoot("keyscrub-savefail");
            ChatConfigStore.TestFailStep = step => step == "writeTmp";
            var saveFail = ChatConfigStore.SaveModelConfig(new ChatModelConfig
            {
                modelId = "save-a", apiKey = "sk-save-key"
            });
            ChatConfigStore.TestFailStep = null;
            var saveOk = ChatConfigStore.SaveModelConfig(new ChatModelConfig
            {
                modelId = "save-a", apiKey = "sk-save-key-2"
            });
            Check("keyscrub.saveModelConfigReturnsBool",
                !saveFail && saveOk && ChatConfigStore.LoadModelConfig("save-a").apiKey == "sk-save-key-2",
                "fail=" + saveFail + " ok=" + saveOk);
        }

        private static void RunDeleteFallbackCases()
        {
            ChatConfigStore.EnsureMultiTheaters("df-a1", "df-b1", out _);
            var t1 = ChatConfigStore.GetCurrentMultiTheater();
            t1.title = "当前场";
            t1.updatedAt = 100;
            ChatConfigStore.SaveMultiTheaterInfo(t1, out var error);
            MultiTheaterInfo t2;
            ChatConfigStore.CreateMultiTheater(out t2, out error);
            t2 = ChatConfigStore.GetMultiTheater(t2.id);
            t2.title = "失效目标";
            t2.modelAId = "df-a2";
            t2.modelBId = "df-missing";
            t2.modelAName = "A2";
            t2.modelBName = "missing";
            t2.updatedAt = 300;
            ChatConfigStore.SaveMultiTheaterInfo(t2, out error);
            MultiTheaterInfo t3;
            ChatConfigStore.CreateMultiTheater(out t3, out error);
            t3 = ChatConfigStore.GetMultiTheater(t3.id);
            t3.title = "可回退场";
            t3.modelAId = "df-a3";
            t3.modelBId = "df-b3";
            t3.modelAName = "A3";
            t3.modelBName = "B3";
            t3.updatedAt = 200;
            ChatConfigStore.SaveMultiTheaterInfo(t3, out error);
            ChatConfigStore.SwitchCurrentMultiTheater(t1.id, out error);
            string nextId;
            bool replacement;
            var deleted = ChatConfigStore.DeleteMultiTheater(t1.id, out nextId, out replacement, out error);
            var file = ChatConfigStore.LoadMultiTheaterList();
            var available = new[] { "df-a1", "df-b1", "df-a2", "df-b2", "df-a3", "df-b3" };
            var validOthers = MultiTheaterDeleteFallback.ValidOthers(file, nextId, available, true);
            var fallback = validOthers.Count > 0 ? validOthers[0] : null;
            var validT3 = MultiTheaterDeleteFallback.IsLoadable(t3, available, true);
            var invalidT2 = MultiTheaterDeleteFallback.IsLoadable(t2, available, true);
            Check("deleteFallback.picksOtherValidWithoutLosingTheaters",
                deleted && nextId == t2.id && file.theaters.Count == 2 && validT3 && !invalidT2
                && fallback != null && fallback.id == t3.id
                && ChatConfigStore.GetMultiTheater(t2.id) != null
                && ChatConfigStore.GetMultiTheater(t3.id) != null,
                "deleted=" + deleted + " next=" + nextId + " count=" + file.theaters.Count
                + " fallback=" + (fallback != null ? fallback.id : "-"));

            var target = ChatConfigStore.GetMultiTheater(nextId);
            var repairIds = new[] { "df-b1" };
            var repaired = MultiTheaterDeleteFallback.RepairModels(target, repairIds, true);
            Check("deleteFallback.repairsCurrentWhenNoOtherValid",
                repaired != null && repaired.id == t2.id
                && MultiTheaterDeleteFallback.IsLoadable(repaired, repairIds, true)
                && repaired.modelAId == string.Empty && repaired.modelBId == "df-b1",
                "repaired=" + (repaired != null ? repaired.modelAId + "|" + repaired.modelBId : "-"));

            var ctrl = File.ReadAllText(Path.Combine(Application.dataPath, "Scripts", "MultiTheaterController.cs"));
            var routine = MethodBody(ctrl, "private System.Collections.IEnumerator SwitchTheaterRoutine(",
                "private void SwitchTheaterBody(");
            var idxAfter = routine.IndexOf("if (afterDelete)", StringComparison.Ordinal);
            var idxRecover = routine.IndexOf("RecoverAfterDeleteSwitchFailed(target, error)", StringComparison.Ordinal);
            var idxRestore = routine.IndexOf("RestorePreviousTheaterAfterFailedSwitch(previous, error", StringComparison.Ordinal);
            Check("deleteFallback.failureUsesValidFallbackNotDeletedRecord",
                idxAfter >= 0 && idxRecover > idxAfter && idxRestore > idxRecover
                && ctrl.Contains("private void RecoverAfterDeleteSwitchFailed(")
                && ctrl.Contains("CI_MULTI_THEATER_DELETE_FALLBACK mode=other")
                && ctrl.Contains("CI_MULTI_THEATER_DELETE_FALLBACK mode=repair"),
                "after=" + idxAfter + " recover=" + idxRecover + " restore=" + idxRestore);
        }

        private static void RunQualityReloadCases()
        {
            var ctrl = File.ReadAllText(Path.Combine(Application.dataPath, "Scripts", "MultiTheaterController.cs"));
            var quality = MethodBody(ctrl, "private IEnumerator QualityReloadRoutine()",
                "private void FailQualityReload(");
            var checks = quality.Contains("_theaterLoading = true;")
                && quality.Contains("_open = false;")
                && quality.Contains("_panel.ShowLoading(MultiTexts.TheaterLoading)")
                && quality.Contains("_panel.SetSendEnabled(false);")
                && quality.Contains("_settings.SetBusy(true);")
                && quality.Contains("DetachActiveTurn(\"quality\")")
                && quality.Contains("MultiTheaterLoadGuard.IsCurrent(targetSessionId, _currentTheaterId, gen, _theaterLoadGeneration)")
                && quality.Contains("aOk = _aHost.SwitchTo(_aId);")
                && quality.IndexOf("ApplyATheaterLayoutNow();", StringComparison.Ordinal)
                    > quality.IndexOf("aOk = _aHost.SwitchTo(_aId);", StringComparison.Ordinal)
                && quality.IndexOf("_bHost.Reload(_bId, out bError)", StringComparison.Ordinal)
                    > quality.IndexOf("ApplyATheaterLayoutNow();", StringComparison.Ordinal)
                && quality.Contains("FinishTheaterLoad();")
                && !quality.Contains("SaveMultiTheaterLayout")
                && !quality.Contains("TrySaveMultiTheaterHistory");
            var entries = new[]
            {
                new[] { "public void SwitchTheater(string theaterId)", "private void SwitchToTheaterRecord(" },
                new[] { "public bool CreateTheater()", "public bool RenameTheater(" },
                new[] { "public bool DeleteTheater(string theaterId)", "public void ClearHistoryConfirmed()" },
                new[] { "public void SwitchCurrentTheaterModel(int role, string id)", "private void StartModelChangeLoad(" },
                new[] { "private void ApplyImportV2(MultiTheaterImportAudit audit)", "private void StartImportTheaterLoad(" },
                new[] { "public bool RenameTheater(string theaterId, string title, out string error)", "public bool DeleteTheater(" }
            };
            var guarded = true;
            var detail = new StringBuilder();
            for (var i = 0; i < entries.Length; i++)
            {
                var body = MethodBody(ctrl, entries[i][0], entries[i][1]);
                var ok = body.Contains("!CanStartOperation");
                if (!ok) guarded = false;
                detail.Append(ok ? "1" : "0");
            }

            Check("qualityReload.unifiedLoadingAndEntryGuards",
                checks && guarded && ctrl.Contains("private bool IsLoadBusy")
                && ctrl.Contains("MultiTheaterLoadGate.CanStartOperation(_theaterLoading, _qualityReloading, _exiting)")
                && ctrl.Contains("_qualityReloading"),
                "quality=" + checks + " entries=" + detail);
            var stage = MethodBody(ctrl, "private void HandleStageInput()", "private void");
            var finish = MethodBody(ctrl, "private void FinishTheaterLoad()", "private bool ValidateTheaterModels(");
            var request = MethodBody(ctrl, "private void RequestQualityReload()", "private IEnumerator QualityReloadRoutine(");
            Check("qualityReload.touchQueueAndRequestGate",
                stage.Contains("IsLoadBusy || Time.frameCount <= _stageInputBlockUntilFrame")
                && finish.Contains("_stageInputBlockUntilFrame = Time.frameCount + 2;")
                && request.Contains("_qualityReloading")
                && request.Contains("_theaterLoading && !_qualityReloading"),
                "stage=" + stage.Contains("IsLoadBusy") + " finish=" + finish.Contains("_stageInputBlockUntilFrame"));

            var blockedWhileQuality = !MultiTheaterLoadGate.CanStartOperation(false, true, false);
            var allowedWhenIdle = MultiTheaterLoadGate.CanStartOperation(false, false, false);
            var blockedExiting = !MultiTheaterLoadGate.CanStartOperation(false, false, true);
            var staleOld = MultiTheaterLoadGate.IsStaleResult("s1", "s1", 7, 8);
            var staleSession = MultiTheaterLoadGate.IsStaleResult("s1", "s2", 8, 8);
            var fresh = !MultiTheaterLoadGate.IsStaleResult("s2", "s2", 8, 8);
            var opsBlocked = true;
            var ops = new[] { "switch", "change-model", "new", "delete", "import", "rename" };
            for (var i = 0; i < ops.Length; i++)
            {
                if (MultiTheaterLoadGate.CanStartOperation(false, true, false)) opsBlocked = false;
            }

            Check("qualityReload.concurrentOpsBlockedAndStaleDiscarded",
                blockedWhileQuality && allowedWhenIdle && blockedExiting && staleOld && staleSession && fresh
                && opsBlocked,
                "blocked=" + blockedWhileQuality + " idle=" + allowedWhenIdle + " stale=" + staleOld + "/"
                + staleSession + " fresh=" + fresh + " ops=" + opsBlocked);
        }

        private static void RunEntryCases()
        {
            ChatConfigStore.EnsureMultiTheaters("entry-a", "entry-b", out _);
            var target = ChatConfigStore.GetCurrentMultiTheater();
            SettingsStore.Current.activeModelId = "desk-other-active";
            SettingsStore.Save();
            var stored = ChatConfigStore.HasStoredMultiTheaterData();
            var usable = MultiTheaterEntry.HasUsableCurrent(target);
            var file = File.ReadAllText(Path.Combine(Application.dataPath, "Scripts", "SettingsPanelMulti.cs"));
            var body = MethodBody(file, "public void OpenMultiTheater()", "private void ShowMultiNoSecondModelDialog()");
            var idxStored = body.IndexOf("HasStoredMultiTheaterData", StringComparison.Ordinal);
            var idxEnsure = body.IndexOf("EnsureMultiTheaters(aId, multiSettings.lastBModelId", StringComparison.Ordinal);
            var idxUsable = body.IndexOf("MultiTheaterEntry.HasUsableCurrent(target)", StringComparison.Ordinal);
            var idxCandidates = body.IndexOf("if (candidates.Count == 0)", StringComparison.Ordinal);
            Check("entry.existingCurrentUsedBeforeDesktopCandidates",
                stored && usable && target != null && target.modelAId == "entry-a" && target.modelBId == "entry-b"
                && idxStored >= 0 && idxEnsure > idxStored && idxUsable > idxEnsure && idxCandidates > idxUsable
                && body.Contains("MultiModelGuard.ResolveEntryB")
                && body.Contains("BeginPending(aId, bId, bGuardReason)")
                && !MultiTheaterEntry.HasUsableCurrent(new MultiTheaterInfo { modelAId = "x", modelBId = "" }),
                "stored=" + stored + " usable=" + usable + " order=" + idxStored + "/" + idxEnsure + "/"
                + idxUsable + "/" + idxCandidates);
        }

        private static void RunRenameCases()
        {
            SetupLlm("http://rename.example/v1", "rename-shared-key", "rename-model");
            ChatConfigStore.SaveRoleApi("", "http://rename-role.example/v1", "rename-role-key", "rename-role-model");
            ChatConfigStore.SaveRoleApi("rn-a", "http://rename-a.example/v1", "rename-a-key", "rename-a-model");
            SettingsStore.Current.activeModelId = "rn-a";
            SettingsStore.Save();
            ChatConfigStore.EnsureMultiTheaters("rn-a", "rn-b", out _);
            var t1 = ChatConfigStore.GetCurrentMultiTheater();
            t1.title = "新剧场";
            t1.manualTitle = false;
            t1.personaA = new ChatPersona { name = "改甲", desc = "甲设", style = "甲风", greeting = "甲白" };
            t1.personaB = new ChatPersona { name = "改乙" };
            t1.world = "改名世界";
            t1.mode = "director";
            t1.exprControl = false;
            t1.layout.aFraction = 0.21f;
            t1.layout.bFraction = 0.79f;
            t1.font.family = "song";
            t1.font.size = 17f;
            t1.font.line = 1.9f;
            ChatConfigStore.SaveMultiTheaterInfo(t1, out var error);
            var bgSeed = Path.Combine(_workDir, "rename-bg.png");
            WritePng(bgSeed, 64, 64, new Color(0.1f, 0.72f, 0.86f, 1f));
            MultiBackgroundStore.SaveFromFile(t1.id, bgSeed);
            t1 = ChatConfigStore.GetMultiTheater(t1.id);
            t1.bgPreset = "custom";
            t1.bgLastPreset = "night";
            ChatConfigStore.SaveMultiTheaterInfo(t1, out error);
            MultiTheaterInfo t2;
            ChatConfigStore.CreateMultiTheater(out t2, out error);
            t2 = ChatConfigStore.GetMultiTheater(t2.id);
            t2.title = "新剧场";
            t2.manualTitle = false;
            t2.personaA = new ChatPersona { name = "二甲" };
            t2.personaB = new ChatPersona { name = "二乙" };
            ChatConfigStore.SaveMultiTheaterInfo(t2, out error);
            ChatConfigStore.TrySaveMultiTheaterHistory(t1.id, MakeMessages(3, "原始首条"));
            ChatConfigStore.SwitchCurrentMultiTheater(t1.id, out error);

            var guard = new MultiTurnGuard();
            guard.SetPair("rn-a", "rn-b", t1.id);
            var before = ChatConfigStore.GetMultiTheater(t1.id);
            var beforeHist = ChatConfigStore.LoadMultiTheaterFullHistory(t1.id);
            var beforeLive = File.ReadAllText(ChatConfigStore.MultiTheaterLivePath(t1.id));
            var beforeArchiveExists = File.Exists(ChatConfigStore.MultiTheaterArchivePath(t1.id));
            var beforeBgPath = MultiBackgroundStore.GetImagePath(t1.id);
            var beforeBgBytes = File.ReadAllBytes(beforeBgPath);
            var beforeKey = ChatConfigStore.LoadLlm().apiKey;
            var beforeRoleKey = ChatConfigStore.ResolveRoleApi("rn-a").apiKey;
            string normalized, renameError;
            var ok = ChatConfigStore.RenameMultiTheater(t1.id, "  改名一  ", out normalized, out renameError);
            var after = ChatConfigStore.GetMultiTheater(t1.id);
            var afterHist = ChatConfigStore.LoadMultiTheaterFullHistory(t1.id);
            var afterLive = File.ReadAllText(ChatConfigStore.MultiTheaterLivePath(t1.id));
            var afterBgBytes = File.ReadAllBytes(MultiBackgroundStore.GetImagePath(t1.id));
            Check("rename.validTrimPersistNoSideEffects",
                ok && normalized == "改名一" && after != null && after.title == "改名一"
                && after.manualTitle && ChatConfigStore.LoadMultiTheaterList().currentTheaterId == t1.id
                && after.modelAId == before.modelAId && after.modelBId == before.modelBId
                && after.modelAName == before.modelAName && after.modelBName == before.modelBName
                && after.personaA.name == before.personaA.name && after.personaB.name == before.personaB.name
                && after.world == before.world && after.mode == before.mode
                && after.exprControl == before.exprControl
                && Mathf.Abs(after.layout.aFraction - before.layout.aFraction) < 0.0001f
                && Mathf.Abs(after.layout.bFraction - before.layout.bFraction) < 0.0001f
                && after.font.family == before.font.family
                && Mathf.Abs(after.font.size - before.font.size) < 0.0001f
                && after.bgPreset == before.bgPreset && after.bgLastPreset == before.bgLastPreset
                && afterHist.Count == beforeHist.Count
                && afterHist[0].content == beforeHist[0].content
                && afterLive == beforeLive
                && File.Exists(ChatConfigStore.MultiTheaterArchivePath(t1.id)) == beforeArchiveExists
                && afterBgBytes.Length == beforeBgBytes.Length
                && ChatConfigStore.LoadLlm().apiKey == beforeKey
                && ChatConfigStore.ResolveRoleApi("rn-a").apiKey == beforeRoleKey
                && guard.IsCurrentSession(t1.id) && guard.IsCurrentPair("rn-a", "rn-b"),
                "ok=" + ok + " norm=" + normalized + " err=" + renameError
                + " title=" + (after != null ? after.title : "-"));

            string emptyNorm, emptyError;
            var emptyOk = ChatConfigStore.RenameMultiTheater(t1.id, "   ", out emptyNorm, out emptyError);
            string longNorm, longError;
            var longOk = ChatConfigStore.RenameMultiTheater(t1.id,
                new string('长', ChatConfigStore.SessionTitleMaxLength + 1), out longNorm, out longError);
            string maxNorm, maxError;
            var maxOk = ChatConfigStore.RenameMultiTheater(t1.id,
                new string('字', ChatConfigStore.SessionTitleMaxLength), out maxNorm, out maxError);
            Check("rename.emptyTooLongAndMaxBoundary",
                !emptyOk && emptyError.Contains("不能为空")
                && !longOk && longError.Contains("过长")
                && maxOk && maxNorm.Length == ChatConfigStore.SessionTitleMaxLength,
                "empty=" + emptyError + " long=" + longError + " max=" + maxNorm.Length);

            string dupNorm, dupError;
            var dupTwo = ChatConfigStore.RenameMultiTheater(t2.id, "  第二名字  ", out dupNorm, out dupError);
            var dupT1 = ChatConfigStore.RenameMultiTheater(t1.id, "第二名字", out var dupNorm1, out var dupErr1);
            Check("rename.trimAndDuplicateTitlesAllowedSameAsChat",
                dupTwo && dupNorm == "第二名字" && dupT1 && dupNorm1 == "第二名字"
                && ChatConfigStore.GetMultiTheater(t1.id).title == "第二名字"
                && ChatConfigStore.GetMultiTheater(t2.id).title == "第二名字",
                "two=" + dupNorm + " one=" + dupNorm1 + " err=" + dupErr1);

            var listNow = ChatConfigStore.LoadMultiTheaterList();
            var persisted = ChatConfigStore.EnsureMultiTheaters(null, null, out _);
            var savedT1 = ChatConfigStore.GetMultiTheater(t1.id);
            var savedT2 = ChatConfigStore.GetMultiTheater(t2.id);
            var bakPath = ChatConfigStore.MultiTheaterListPath + ".bak";
            Check("rename.persistedAtomicallyWithBak",
                File.Exists(ChatConfigStore.MultiTheaterListPath) && File.Exists(bakPath)
                && savedT1 != null && savedT1.title == "第二名字" && savedT1.manualTitle
                && savedT2 != null && savedT2.title == "第二名字" && savedT2.manualTitle
                && listNow.theaters.Count == 2 && persisted.theaters.Count == 2
                && File.ReadAllText(bakPath).Contains("第二名字"),
                "list=" + ChatConfigStore.MultiTheaterListPath + " bak=" + File.Exists(bakPath));

            // 旧数据没有 manualTitle 字段仍可读；默认 false 可被自动标题覆盖
            var sb = new StringBuilder();
            foreach (var line in File.ReadAllLines(ChatConfigStore.MultiTheaterListPath))
            {
                if (line.Contains("\"manualTitle\"")) continue;
                sb.AppendLine(line);
            }

            File.WriteAllText(ChatConfigStore.MultiTheaterListPath, sb.ToString());
            ChatConfigStore.ResetTestHooks();
            var oldFile = ChatConfigStore.EnsureMultiTheaters(null, null, out _);
            var oldT1 = ChatConfigStore.GetMultiTheater(t1.id);
            Check("rename.oldDataWithoutManualTitleCompatible",
                oldFile != null && oldT1 != null && oldT1.title == "第二名字" && !oldT1.manualTitle,
                "title=" + (oldT1 != null ? oldT1.title : "-")
                + " manual=" + (oldT1 != null && oldT1.manualTitle));

            string manualNorm, manualError;
            var manualOk = ChatConfigStore.RenameMultiTheater(t1.id, "自定义标题", out manualNorm, out manualError);
            ChatConfigStore.TrySaveMultiTheaterHistory(t1.id, MakeMessages(2, "自动标题不应覆盖"));
            var manualAfter = ChatConfigStore.GetMultiTheater(t1.id);
            Check("rename.manualTitleBlocksAutoTitle",
                manualOk && manualAfter.title == "自定义标题" && manualAfter.manualTitle
                && ChatConfigStore.LoadMultiTheaterFullHistory(t1.id)[0].content == "自动标题不应覆盖",
                "title=" + (manualAfter != null ? manualAfter.title : "-"));

            string exportError;
            var exportJson = MultiTheaterTransfer.BuildExportJson(t1.id, out exportError);
            var exportFile = JsonUtility.FromJson<MultiTheaterExportFile>(exportJson);
            Check("rename.exportTitleAndManualFlag",
                string.IsNullOrEmpty(exportError) && exportFile != null
                && exportFile.title == "自定义标题" && exportFile.manualTitle,
                "err=" + exportError + " title=" + (exportFile != null ? exportFile.title : "-"));

            var alt = JsonUtility.FromJson<MultiTheaterExportFile>(exportJson);
            alt.title = "导入标题";
            alt.manualTitle = false;
            alt.messages = MakeMessages(2, "导入消息");
            var altJson = JsonUtility.ToJson(alt, true);
            var audit = MultiTheaterTransfer.AuditImport(altJson, new[] { "rn-a", "rn-b" }, false);
            var applied = MultiTheaterTransfer.ApplyImport(t2.id, audit, out error);
            var t2Imported = ChatConfigStore.GetMultiTheater(t2.id);
            ChatConfigStore.TrySaveMultiTheaterHistory(t2.id, MakeMessages(1, "导入后自动标题"));
            var t2AfterAuto = ChatConfigStore.GetMultiTheater(t2.id);
            Check("rename.importTitlePreservedAndNotAutoOverwritten",
                audit.Status == MultiTheaterImportStatus.Ok && audit.Title == "导入标题"
                && applied && t2Imported != null && t2Imported.title == "导入标题"
                && ChatConfigStore.LoadMultiTheaterFullHistory(t2.id)[0].content == "导入后自动标题"
                && t2AfterAuto.title == "导入标题",
                "status=" + audit.Status + " applied=" + applied + " error=" + error);

            var noManual = new StringBuilder();
            foreach (var line in altJson.Split('\n'))
            {
                if (line.Contains("\"manualTitle\"")) continue;
                noManual.Append(line).Append('\n');
            }

            var oldAudit = MultiTheaterTransfer.AuditImport(noManual.ToString(),
                new[] { "rn-a", "rn-b" }, false);
            Check("rename.oldExportWithoutManualTitleAccepted",
                oldAudit.Status == MultiTheaterImportStatus.Ok && oldAudit.Title == "导入标题"
                && !oldAudit.ManualTitle,
                "status=" + oldAudit.Status + " title=" + oldAudit.Title);

            string clearError;
            var cleared = ChatConfigStore.ClearMultiTheaterHistory(t1.id, out clearError);
            var clearedInfo = ChatConfigStore.GetMultiTheater(t1.id);
            ChatConfigStore.TrySaveMultiTheaterHistory(t1.id, MakeMessages(1, "清空后首条"));
            var afterClearAuto = ChatConfigStore.GetMultiTheater(t1.id);
            Check("rename.clearResetsTitleLikeChatThenAutoTitleWorks",
                cleared && clearedInfo != null && clearedInfo.title == ChatConfigStore.DefaultTheaterTitle
                && !clearedInfo.manualTitle && afterClearAuto.title == "清空后首条",
                "title=" + (clearedInfo != null ? clearedInfo.title : "-") + " after="
                + (afterClearAuto != null ? afterClearAuto.title : "-"));

            var controllerSource = File.ReadAllText(Path.Combine(Application.dataPath, "Scripts",
                "MultiTheaterController.cs"));
            var methodStart = controllerSource.IndexOf("public bool RenameTheater(", StringComparison.Ordinal);
            var methodEnd = methodStart >= 0
                ? controllerSource.IndexOf("public bool DeleteTheater(", methodStart, StringComparison.Ordinal)
                : -1;
            var methodBody = methodStart >= 0 && methodEnd > methodStart
                ? controllerSource.Substring(methodStart, methodEnd - methodStart) : string.Empty;
            Check("rename.controllerNoReloadDetachHistoryOrLayoutWrite",
                methodBody.Length > 0
                && !methodBody.Contains("DetachActiveTurn")
                && !methodBody.Contains("_turnGuard")
                && !methodBody.Contains("ApplyTheaterRecord")
                && !methodBody.Contains("SwitchModels")
                && !methodBody.Contains("TrySaveMultiTheaterHistory")
                && !methodBody.Contains("SaveMultiSettings")
                && !methodBody.Contains("SaveMultiTheaterLayout")
                && !methodBody.Contains("MultiBackgroundStore")
                && !methodBody.Contains("SetHistory"),
                "methodLen=" + methodBody.Length);
        }


        private static void RunGazeCases()
        {
            Check("gaze.mentionOnlyPeer",
                MultiTheaterGazeRules.IsPeerReply("大肥鱼，你怎么看？", "大肥鱼", false, 0)
                && !MultiTheaterGazeRules.IsPeerReply("今天天气不错", "大肥鱼", false, 0),
                "mention=" + MultiTheaterGazeRules.IsPeerReply("大肥鱼，你怎么看？", "大肥鱼", false, 0));
            Check("gaze.autoChainPeerWithoutName",
                MultiTheaterGazeRules.IsPeerReply("我觉得挺好", "甲", true, 1)
                && MultiTheaterGazeRules.IsPeerReply("我觉得挺好", "甲", false, 2),
                "chain=True");
            Check("gaze.emptyNameNoCrash",
                !MultiTheaterGazeRules.IsPeerReply("大肥鱼", "", false, 0)
                && !MultiTheaterGazeRules.IsPeerReply(null, "大肥鱼", false, 0),
                "emptySafe");
            Check("gaze.hold",
                Mathf.Abs(MultiTheaterGazeRules.HoldSeconds(0) - 1.5f) < 0.001f
                && Mathf.Abs(MultiTheaterGazeRules.HoldSeconds(1000) - 1.8f) < 0.01f
                && Mathf.Abs(MultiTheaterGazeRules.HoldSeconds(500) - 1.5f) < 0.01f
                && Mathf.Abs(MultiTheaterGazeRules.HoldSecondsForRemaining(0f) - 1.5f) < 0.001f
                && Mathf.Abs(MultiTheaterGazeRules.HoldSecondsForRemaining(2f) - 2.8f) < 0.01f,
                "h0=" + MultiTheaterGazeRules.HoldSeconds(0).ToString("F4")
                + " h1000=" + MultiTheaterGazeRules.HoldSeconds(1000).ToString("F4")
                + " h500=" + MultiTheaterGazeRules.HoldSeconds(500).ToString("F4")
                + " rem2=" + MultiTheaterGazeRules.HoldSecondsForRemaining(2f).ToString("F4"));
            var dir = MultiTheaterGazeRules.Direction(0.27f, 0.73f);
            var dirSwap = MultiTheaterGazeRules.Direction(0.73f, 0.27f);
            Check("gaze.directionFromFractions",
                dir > 0f && dirSwap < 0f
                && Mathf.Abs(MultiTheaterGazeRules.LookTarget(dir, true, true) - 0.65f) < 0.001f
                && Mathf.Abs(MultiTheaterGazeRules.LookTarget(dir, false, true) + 0.65f) < 0.001f
                && Mathf.Abs(MultiTheaterGazeRules.LookTarget(dirSwap, true, true) + 0.65f) < 0.001f
                && MultiTheaterGazeRules.LookTarget(dir, true, false) == 0f,
                "dir=" + dir.ToString("F1") + " swap=" + dirSwap.ToString("F1"));

            var service = File.ReadAllText(Path.Combine(Application.dataPath, "Scripts", "MultiChatService.cs"));
            Check("gaze.chainFlagsCarried",
                service.Contains("RespondsToPeer") && service.Contains("ChainIndex")
                && service.Contains("item.RespondsToPeer = chain > 0")
                && service.Contains("item.ChainIndex = chain"),
                "serviceFlags");
            var controller = File.ReadAllText(Path.Combine(Application.dataPath, "Scripts",
                "MultiTheaterController.cs"));
            Check("gaze.controllerBConditionalAndClears",
                controller.Contains("MultiTheaterGazeRules.ShouldPeerGaze(gazeEnabled, item.CleanReply, otherName")
                && controller.Contains("gazeEnabled ? \"reply-user\" : \"reply-gaze-off\"")
                && controller.Contains("_bHost.ClearGaze()")
                && controller.Contains("SetUserGazeSuppressed(true)")
                && controller.Contains("SetUserGazeSuppressed(false)"),
                "controllerRules");
            Check("gaze.toggleRulesOffBlocksMentionAndChain",
                MultiTheaterGazeRules.ShouldPeerGaze(true, "甲，你怎么看？", "甲", false, 0)
                && MultiTheaterGazeRules.ShouldPeerGaze(true, "我觉得挺好", "甲", true, 1)
                && MultiTheaterGazeRules.ShouldPeerGaze(true, "我觉得挺好", "甲", false, 2)
                && !MultiTheaterGazeRules.ShouldPeerGaze(false, "甲，你怎么看？", "甲", false, 0)
                && !MultiTheaterGazeRules.ShouldPeerGaze(false, "我觉得挺好", "甲", true, 1)
                && !MultiTheaterGazeRules.ShouldPeerGaze(false, "我觉得挺好", "甲", false, 2)
                && !MultiTheaterGazeRules.ShouldPeerGaze(true, "今天天气不错", "甲", false, 0),
                "gazeGate");
            var defaultGazeOn = new MultiSettings().gazeAi;
            ChatConfigStore.SaveMultiSettings(new MultiSettings { mode = "random", gazeAi = false });
            var gazeOffLoaded = ChatConfigStore.LoadMultiSettings();
            var oldJsonPath = ChatConfigStore.MultiSettingsPath;
            File.WriteAllText(oldJsonPath,
                "{\"version\":1,\"mode\":\"random\",\"exprControl\":true}", new UTF8Encoding(false));
            var bakPath = oldJsonPath + ".bak";
            if (File.Exists(bakPath)) File.Delete(bakPath);
            var oldLoaded = ChatConfigStore.LoadMultiSettings();
            ChatConfigStore.SaveMultiSettings(new MultiSettings { mode = "random", gazeAi = false });
            var offPersisted = ChatConfigStore.LoadMultiSettings();
            ChatConfigStore.SaveMultiSettings(new MultiSettings { mode = "random", gazeAi = true });
            var onPersisted = ChatConfigStore.LoadMultiSettings();
            var modelsSrc = File.ReadAllText(Path.Combine(Application.dataPath, "Scripts", "MultiModels.cs"));
            var settingsSrc = File.ReadAllText(Path.Combine(Application.dataPath, "Scripts", "MultiTheaterSettings.cs"));
            Check("gaze.toggleDefaultOnOldConfigAndPersist",
                defaultGazeOn && !gazeOffLoaded.gazeAi && oldLoaded.gazeAi
                && !offPersisted.gazeAi && onPersisted.gazeAi
                && modelsSrc.Contains("public bool gazeAi = true;")
                && settingsSrc.Contains("GazeButton") && settingsSrc.Contains("GazeToggleHint"),
                "default=" + defaultGazeOn + " off=" + offPersisted.gazeAi
                + " old=" + oldLoaded.gazeAi + " on=" + onPersisted.gazeAi);
            Check("gaze.toggleImmediateClearAndSaveWired",
                controller.Contains("public void SetGazeAutoEnabled(bool enabled)")
                && controller.Contains("_multiSettings.gazeAi = enabled;")
                && controller.Contains("ApplyContextGaze(\"front\", \"gaze-toggle-off\")")
                && controller.Contains("CI_MULTI_GAZE_TOGGLE on=")
                && controller.Contains("_multiSettings.gazeAi = next.gazeAi;"),
                "toggleWired");
            Check("exit.exitPathNoBlockingUnload",
                !controller.Contains("GC.Collect")
                && !controller.Contains("Resources.UnloadUnusedAssets")
                && !controller.Contains("ScheduleLateUnload")
                && !controller.Contains("MultiTheaterIdleReclaimer")
                && controller.Contains("_stageInputBlockUntilFrame = 0;")
                && controller.Contains("SetGazeAutoEnabled")
                && controller.Contains("_settings.Close();")
                && controller.Contains("_bHost.Release(\"exit-theater\");")
                && controller.Contains("_panel.Hide();")
                && controller.Contains("ClearTheaterSceneBackground(true)")
                && controller.Contains("StoryFlow.ExitStory();"),
                "exitClean");
            var hostSrc = File.ReadAllText(Path.Combine(Application.dataPath, "Scripts", "ModelHost.cs"));
            Check("exit.modelHostReleasesRuntimeOnDestroy",
                hostSrc.Contains("private void OnDestroy()")
                && hostSrc.Contains("DestroyRuntime(loaded)"),
                "hostDestroy");
            var settingsPanelSrc = File.ReadAllText(Path.Combine(Application.dataPath, "Scripts",
                "SettingsPanel.cs"));
            var pendingSets = settingsPanelSrc.Split(
                new[] { "_modelUiRebuildPending = true;" }, StringSplitOptions.None).Length - 1;
            Check("exit.settingsPrebuildsWhileClosed",
                pendingSets == 1
                && settingsPanelSrc.Contains("if (structureChanged)")
                && settingsPanelSrc.Contains("RebuildLayout();"),
                "pendingSets=" + pendingSets);
            var gaze = File.ReadAllText(Path.Combine(Application.dataPath, "Scripts", "PetGaze.cs"));
            Check("gaze.userTrackingSuppressedWithoutSettingsWrite",
                gaze.Contains("SetUserTrackingSuppressed")
                && gaze.Contains("_userTrackingSuppressed")
                && gaze.IndexOf("if (_scriptedActive)", StringComparison.Ordinal)
                    < gaze.IndexOf("if (_userTrackingSuppressed)", StringComparison.Ordinal)
                && !gaze.Contains("gazeGain = 0")
                && !gaze.Contains("headGain = 0"),
                "petGazeSuppression");
            var storyViewSrc = File.ReadAllText(Path.Combine(Application.dataPath, "Scripts", "Story",
                "StoryView.cs"));
            Check("gaze.storyViewSuppressWiringAndTheaterGuard",
                storyViewSrc.Contains("EnsureSingleStoryGazeSuppressed")
                && storyViewSrc.Contains("ReleaseSingleStoryGazeSuppression")
                && storyViewSrc.Contains("SetUserTrackingSuppressed(true)")
                && storyViewSrc.Contains("SetUserTrackingSuppressed(false)")
                && storyViewSrc.Contains("if (_theaterMode || _storyGazeLeaving) return;")
                && storyViewSrc.Contains("private void OnDisable()")
                && storyViewSrc.Contains("_storyGazeLeaving = true;")
                && storyViewSrc.Contains("_storyGaze = gaze;")
                && !storyViewSrc.Contains("_theaterMode = false")
                && controller.Contains("SetUserGazeSuppressed(true)")
                && controller.Contains("SetUserGazeSuppressed(false)"),
                "storyViewWiring");
            var manualExprSrc = File.ReadAllText(Path.Combine(Application.dataPath, "Scripts",
                "PetExpressions.cs"));
            var manualBCSrc = File.ReadAllText(Path.Combine(Application.dataPath, "Scripts",
                "SecondModelHost.cs"));
            var manualMultiSrc = File.ReadAllText(Path.Combine(Application.dataPath, "Scripts",
                "MultiTheaterController.cs"));
            Check("gaze.manualCrossSceneWatermarkWiring",
                manualExprSrc.Contains("RestoreManualFromSettingsIfNeeded")
                && manualExprSrc.Contains("SetManualExpressions(valid, false)")
                && manualExprSrc.Contains("GetComponentInParent<SecondModelHost>() != null")
                && manualExprSrc.Contains("CompositeAppliedNamesForTest")
                && manualExprSrc.Contains("watermark ignored source=story")
                && manualExprSrc.Contains("flash ignored manual")
                && manualBCSrc.Contains("SyncWatermarkPreference")
                && manualBCSrc.Contains("CI_D2_B_WATERMARK capability=no-watermark-expression")
                && manualBCSrc.Contains("RestoreWatermarkBaseline")
                && manualBCSrc.Contains("CI_D2_B_FLASH_IGNORED watermark")
                && manualMultiSrc.Contains("SyncBWatermarkPreference")
                && storyViewSrc.Contains("RestoreManualFromSettingsIfNeeded"),
                "manualExprWiring");
            var host = File.ReadAllText(Path.Combine(Application.dataPath, "Scripts", "SecondModelHost.cs"));
            var finalStart = host.IndexOf("private void ApplyBGazeFinal", StringComparison.Ordinal);
            var finalBody = finalStart >= 0 ? host.Substring(finalStart) : string.Empty;
            Check("gaze.bFinalWritesHeadEyeBodyOnlyAndStops",
                host.Contains("ApplyBGazeFinal(bridge)")
                && finalBody.Contains("if (!_gazeWriting || bridge == null) return;")
                && finalBody.Contains("ParamEyeBallX") == false
                && finalBody.Contains("_eyeX")
                && finalBody.Contains("_angleX")
                && finalBody.Contains("_angleZ")
                && finalBody.Contains("_bodyX")
                && !finalBody.Contains("_eyeY")
                && !finalBody.Contains("_angleY")
                && !finalBody.Contains("_bodyY")
                && !finalBody.Contains("_eyeL")
                && !finalBody.Contains("_eyeR"),
                "finalWrites");
            Check("gaze.aSmoothingNoSnapAndEyeFaster",
                MultiTheaterGazeRules.LookMagnitude > 0f
                && PetGaze.ScriptedEyeK > PetGaze.ScriptedHeadK
                && PetGaze.ScriptedHeadK >= 2.0f && PetGaze.ScriptedHeadK <= 3.0f
                && PetGaze.ScriptedEyeK >= 5.0f && PetGaze.ScriptedEyeK <= 6.5f,
                "eyeK=" + PetGaze.ScriptedEyeK + " headK=" + PetGaze.ScriptedHeadK);
            var aTarget = PetGaze.StepScriptedGaze(Vector2.zero, new Vector2(0.65f, 0f), 1f / 60f);
            var aHead = PetGaze.StepScriptedHead(Vector2.zero, new Vector2(0.65f, 0f), 1f / 60f);
            var aGazeAfter = aTarget;
            var aHeadAfter = aHead;
            for (var i = 0; i < 180; i++)
            {
                aGazeAfter = PetGaze.StepScriptedGaze(aGazeAfter, new Vector2(0.65f, 0f), 1f / 60f);
                aHeadAfter = PetGaze.StepScriptedHead(aHeadAfter, new Vector2(0.65f, 0f), 1f / 60f);
            }
            var aReverseEye = PetGaze.StepScriptedGaze(aGazeAfter, new Vector2(-0.65f, 0f), 1f / 60f);
            var aReverseHead = PetGaze.StepScriptedHead(aHeadAfter, new Vector2(-0.65f, 0f), 1f / 60f);
            Check("gaze.aEntryReverseSmoothNoSnap",
                aTarget.x > 0f && aHead.x > 0f && aTarget.x > aHead.x
                && aTarget.x < 0.1f && aHead.x < 0.05f
                && Mathf.Abs(aGazeAfter.x - 0.65f) < 0.005f && Mathf.Abs(aHeadAfter.x - 0.65f) < 0.005f
                && aReverseEye.x > -0.65f && aReverseEye.x < aGazeAfter.x
                && aReverseHead.x > -0.65f && aReverseHead.x < aHeadAfter.x
                && aReverseEye.x < aReverseHead.x,
                "firstEye=" + aTarget.x.ToString("F3") + " firstHead=" + aHead.x.ToString("F3")
                + " settledEye=" + aGazeAfter.x.ToString("F3") + " head=" + aHeadAfter.x.ToString("F3")
                + " revEye=" + aReverseEye.x.ToString("F3") + " revHead=" + aReverseHead.x.ToString("F3"));
            var gazeSrc = File.ReadAllText(Path.Combine(Application.dataPath, "Scripts", "PetGaze.cs"));
            var setStart = gazeSrc.IndexOf("public void SetScriptedGaze", StringComparison.Ordinal);
            var setEnd = setStart >= 0 ? gazeSrc.IndexOf("public void SetUserTrackingSuppressed", setStart, StringComparison.Ordinal) : -1;
            var setBody = setStart >= 0 && setEnd > setStart ? gazeSrc.Substring(setStart, setEnd - setStart) : string.Empty;
            Check("gaze.aScriptedNoSnapAndHeadSlow",
                !setBody.Contains("_gaze = _scriptedTarget")
                && !setBody.Contains("_headFollow = _scriptedTarget")
                && gazeSrc.Contains("StepScriptedGaze(_gaze, _scriptedTarget, dt)")
                && gazeSrc.Contains("StepScriptedHead(_headFollow, _scriptedTarget, dt)")
                && gazeSrc.Contains("var headVec = _scriptedActive ? _headFollow : _gaze;"),
                "setBody=" + setBody.Length);

            var bEye = Vector2.zero;
            var bHead = Vector2.zero;
            var bWriting = false;
            SecondModelHost.StepGazeFrame(ref bEye, ref bHead, new Vector2(0.65f, 0f), true, ref bWriting, 1f / 60f);
            var bFirstEye = bEye;
            var bFirstHead = bHead;
            for (var i = 0; i < 180; i++)
            {
                SecondModelHost.StepGazeFrame(ref bEye, ref bHead, new Vector2(0.65f, 0f), true, ref bWriting, 1f / 60f);
            }
            var bSettledEye = bEye;
            var bSettledHead = bHead;
            SecondModelHost.StepGazeFrame(ref bEye, ref bHead, Vector2.zero, false, ref bWriting, 1f / 60f);
            var bReturnEye = bEye;
            var bReturnHead = bHead;
            var returnSmooth = bWriting && bReturnEye.x > 0f && bReturnEye.x < bSettledEye.x
                && bReturnHead.x > 0f && bReturnHead.x < bSettledHead.x
                && bReturnEye.x < bReturnHead.x;
            var steps = 0;
            while (bWriting && steps < 600)
            {
                SecondModelHost.StepGazeFrame(ref bEye, ref bHead, Vector2.zero, false, ref bWriting, 1f / 60f);
                steps++;
            }
            Check("gaze.bEyeFasterHeadSmootherAndStops",
                SecondModelHost.GazeEyeK >= 5f && SecondModelHost.GazeEyeK <= 6.5f
                && SecondModelHost.GazeHeadK >= 2.0f && SecondModelHost.GazeHeadK <= 3.0f
                && bFirstEye.x > bFirstHead.x && bFirstEye.x < 0.1f && bFirstHead.x < 0.05f
                && Mathf.Abs(bSettledEye.x - 0.65f) < 0.005f && Mathf.Abs(bSettledHead.x - 0.65f) < 0.005f
                && returnSmooth && !bWriting && bEye == Vector2.zero && bHead == Vector2.zero && steps > 10,
                "firstEye=" + bFirstEye.x.ToString("F3") + " firstHead=" + bFirstHead.x.ToString("F3")
                + " settleEye=" + bSettledEye.x.ToString("F3") + " settleHead=" + bSettledHead.x.ToString("F3")
                + " retEye=" + bReturnEye.x.ToString("F3") + " retHead=" + bReturnHead.x.ToString("F3")
                + " steps=" + steps + " writing=" + bWriting);
            var finalBodySeparate = finalStart >= 0 ? host.Substring(finalStart) : string.Empty;
            Check("gaze.bFinalSeparateEyeHeadAndStop",
                finalBodySeparate.Contains("var eye = _gazeCurrent.x;")
                && finalBodySeparate.Contains("var head = _gazeHeadCurrent.x;")
                && finalBodySeparate.Contains("bridge.SetRaw(_eyeX, eye);")
                && finalBodySeparate.Contains("bridge.SetRaw(_angleX, head * 30f);")
                && finalBodySeparate.Contains("bridge.SetRaw(_angleZ, head * -8f);")
                && finalBodySeparate.Contains("bridge.SetRaw(_bodyX, head * 13f);")
                && host.Contains("StepGazeFrame(ref _gazeCurrent, ref _gazeHeadCurrent, _gazeTarget, _gazeForced,")
                && host.Contains("if (!_gazeWriting || bridge == null) return;"),
                "finalSeparate");

                        Check("gaze.bExpressionBlinkAndMouthPreserve",
                host.Contains("TryGetActiveExpressionTarget(\"ParamEyeLOpen\"")
                && host.Contains("TryGetActiveExpressionTarget(\"ParamEyeROpen\"")
                && host.Contains("eyeL * opening")
                && host.Contains("eyeR * opening")
                && host.Contains("TryGetActiveExpressionTarget(MouthSync.MouthParameterId")
                && host.Contains("PreserveSilentMouth = expressionMouth")
                && host.Contains("RemoveManual(flashName)")
                && host.Contains("ExecuteOrder") == false,
                "bExpr");
        }


        private static void CreateScenePng(string path, int w, int h, byte r, byte g, byte b)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var pixels = new Color32[w * h];
            for (var i = 0; i < pixels.Length; i++) pixels[i] = new Color32(r, g, b, 255);
            tex.SetPixels32(pixels);
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
        }

        private static void RunSpeechCadenceCases()
        {
            var defaults = new PetSettings();
            Check("talk.defaultsOff15",
                !defaults.talkFixedOn && Mathf.Abs(defaults.talkFixedSec - 1.5f) < 0.001f,
                "on=" + defaults.talkFixedOn + " sec=" + defaults.talkFixedSec);
            var low = new PetSettings { talkFixedSec = 0.1f };
            SettingsStore.Clamp(low);
            var high = new PetSettings { talkFixedSec = 9f };
            SettingsStore.Clamp(high);
            var nan = new PetSettings { talkFixedSec = float.NaN };
            SettingsStore.Clamp(nan);
            Check("talk.clampBounds",
                Mathf.Abs(low.talkFixedSec - 0.5f) < 0.001f
                && Mathf.Abs(high.talkFixedSec - 5f) < 0.001f
                && Mathf.Abs(nan.talkFixedSec - 1.5f) < 0.001f,
                "low=" + low.talkFixedSec + " high=" + high.talkFixedSec + " nan=" + nan.talkFixedSec);
            var legacyPath = SettingsStore.FilePath;
            File.WriteAllText(legacyPath, "{\"mouthRate\":4.5}", new UTF8Encoding(false));
            if (File.Exists(legacyPath + ".bak")) File.Delete(legacyPath + ".bak");
            var legacy = SettingsStore.LoadFrom(legacyPath);
            Check("talk.legacyMissingDefaults",
                !legacy.talkFixedOn && Mathf.Abs(legacy.talkFixedSec - 1.5f) < 0.001f,
                "on=" + legacy.talkFixedOn + " sec=" + legacy.talkFixedSec);
            SettingsStore.Current.talkFixedOn = true;
            SettingsStore.Current.talkFixedSec = 1f;
            SettingsStore.Save();
            var saved = SettingsStore.LoadFrom(legacyPath);
            SettingsStore.ResetToDefaults();
            var afterReset = SettingsStore.Current;
            Check("talk.persistAndReset",
                saved.talkFixedOn && Mathf.Abs(saved.talkFixedSec - 1f) < 0.001f
                && !afterReset.talkFixedOn && Mathf.Abs(afterReset.talkFixedSec - 1.5f) < 0.001f,
                "saved=" + saved.talkFixedOn + "/" + saved.talkFixedSec
                + " reset=" + afterReset.talkFixedOn + "/" + afterReset.talkFixedSec);

            Check("talk.aiAutoAndFixed",
                SpeechTiming.TalkMsForAiReply("", false, 1.5f) == 0
                && SpeechTiming.TalkMsForAiReply("……！？", false, 1.5f) == 0
                && SpeechTiming.TalkMsForAiReply("一二三四五六七八九十", false, 1.5f) == 2222
                && SpeechTiming.TalkMsForAiReply("一二三四五六七八九十一二三四五六七八九十", false, 1.5f) == 4444
                && SpeechTiming.TalkMsForAiReply("好", false, 1.5f) == 600
                && SpeechTiming.TalkMsForAiReply(new string('好', 100), false, 1.5f) == 8000
                && SpeechTiming.TalkMsForAiReply("好", true, 1f) == 1000
                && SpeechTiming.TalkMsForAiReply(new string('好', 100), true, 1f) == 1000
                && SpeechTiming.TalkMsForAiReply("好", true, 0.1f) == 500
                && SpeechTiming.TalkMsForAiReply("好", true, 9f) == 5000,
                "timing");
            var oldStory = SpeechTiming.MsForText("一二三四五六七八九十", 4.5f);
            Check("talk.oldStoryAndBubbleTimingUnchanged",
                oldStory == 2222
                && SpeechTiming.MsForText("好", 8f) == 250
                && SpeechTiming.SecondsForText("一，二。三…", 4.2f) > 0.7f,
                "old=" + oldStory);

            var ctx = new MultiSendContext { TalkFixedOn = true, TalkFixedSec = 1f };
            var clone = ctx.Clone();
            var chatSrc = File.ReadAllText(Path.Combine(Application.dataPath, "Scripts", "ChatService.cs"));
            var multiSrc = File.ReadAllText(Path.Combine(Application.dataPath, "Scripts", "MultiChatService.cs"));
            var chatPanelSrc = File.ReadAllText(Path.Combine(Application.dataPath, "Scripts", "ChatPanel.cs"));
            var multiCtrlSrc = File.ReadAllText(Path.Combine(Application.dataPath, "Scripts",
                "MultiTheaterController.cs"));
            var storyViewSrc = File.ReadAllText(Path.Combine(Application.dataPath, "Scripts", "Story",
                "StoryView.cs"));
            Check("talk.aiContextsWiredAndOldPathsKept",
                clone.TalkFixedOn && Mathf.Abs(clone.TalkFixedSec - 1f) < 0.001f
                && chatSrc.Contains("PromptBuilder.TalkMsForAiReply(clean, start.TalkFixedOn, start.TalkFixedSec)")
                && chatSrc.Contains("TalkFixedOn = ctx.TalkFixedOn")
                && multiSrc.Contains("PromptBuilder.TalkMsForAiReply(clean, ctx.TalkFixedOn, ctx.TalkFixedSec)")
                && chatPanelSrc.Contains("TalkFixedOn = settings != null && settings.talkFixedOn")
                && multiCtrlSrc.Contains("TalkFixedOn = settings != null && settings.talkFixedOn")
                && storyViewSrc.Contains("SpeechTiming.StorySecondsForText(reply, SpeechRate(),")
                && !storyViewSrc.Contains("SpeechTiming.SecondsForText(reply, SpeechRate())")
                && !chatSrc.Contains("TalkMsForText"),
                "contextWired");

            var q = new MultiSpeechQueue();
            var slotA = q.Enqueue("A", "一二", 1000, 0f);
            var slotB = q.Enqueue("B", "三四", 1000, 0.05f);
            var startA = q.Tick(0f);
            var aTiming = startA == slotA && q.Active != null && q.Active.Role == "A"
                && Mathf.Abs(q.Active.StartAt - 0f) < 0.001f
                && Mathf.Abs(q.Active.EndAt - 1f) < 0.001f
                && slotB != null && Mathf.Abs(slotB.StartAt - 1.2f) < 0.001f
                && Mathf.Abs(slotB.EndAt - 2.2f) < 0.001f
                && q.PendingCount == 1;
            var between = q.Tick(1.01f);
            var gapHeld = between == null && q.Active == null && Mathf.Abs(q.NextStartAt - 1.2f) < 0.001f;
            var tooEarly = q.Tick(1.19f);
            var startB = q.Tick(1.2f);
            var bTiming = tooEarly == null && startB == slotB && q.Active != null
                && q.Active.Role == "B" && Mathf.Abs(q.Active.StartAt - 1.2f) < 0.01f
                && Mathf.Abs(q.Active.EndAt - 2.2f) < 0.01f && q.PendingCount == 0;
            var endB = q.Tick(2.21f);
            Check("speech.queueSingleActiveGap200ms",
                aTiming && gapHeld && bTiming && endB == null && q.Active == null,
                "A=" + aTiming + " gap=" + gapHeld + " B=" + bTiming);
            q.Clear();
            var emptySkipped = q.Enqueue("A", "……", 1000, 0f) == null
                && q.Enqueue("B", "", 1000, 0f) == null
                && q.Enqueue("A", "一二", 0, 0f) == null
                && q.PendingCount == 0 && q.Active == null;
            var s1 = q.Enqueue("A", "一二", 1000, 0f);
            q.Tick(0f);
            var s2 = q.Enqueue("B", "三四", 1000, 0.1f);
            Check("speech.emptySkippedNoGapSlowdown",
                emptySkipped && s1 != null && s2 != null
                && Mathf.Abs(s2.StartAt - 1.2f) < 0.001f,
                "s2.start=" + (s2 != null ? s2.StartAt : -1f));
            // Active + 多条 pending：初始 StartAt/EndAt 必须接在 pending 尾后（P2-1）
            var qLong = new MultiSpeechQueue();
            var longA = qLong.Enqueue("A", "一二", 1000, 0f);
            qLong.Tick(0f);
            var longB = qLong.Enqueue("B", "三四", 1000, 0.05f);
            var longC = qLong.Enqueue("A", "五六", 1000, 0.06f);
            var longD = qLong.Enqueue("B", "七八", 1000, 0.07f);
            var longInitial = longA != null && longB != null && longC != null && longD != null
                && Mathf.Abs(longB.StartAt - 1.2f) < 0.001f && Mathf.Abs(longB.EndAt - 2.2f) < 0.001f
                && Mathf.Abs(longC.StartAt - 2.4f) < 0.001f && Mathf.Abs(longC.EndAt - 3.4f) < 0.001f
                && Mathf.Abs(longD.StartAt - 3.6f) < 0.001f && Mathf.Abs(longD.EndAt - 4.6f) < 0.001f
                && qLong.PendingCount == 3;
            var longNone = qLong.Tick(1.19f) == null && qLong.Active == null && qLong.PendingCount == 3;
            var longStartB = qLong.Tick(1.2f);
            var longShift = longStartB == longB && qLong.Active != null
                && Mathf.Abs(qLong.Active.EndAt - 2.2f) < 0.01f
                && Mathf.Abs(longC.StartAt - 2.4f) < 0.001f && Mathf.Abs(longC.EndAt - 3.4f) < 0.001f
                && Mathf.Abs(longD.StartAt - 3.6f) < 0.001f && Mathf.Abs(longD.EndAt - 4.6f) < 0.001f
                && qLong.PendingCount == 2;
            var longEndB = qLong.Tick(2.21f);
            var longStartC = qLong.Tick(2.4f);
            var longOrder = longEndB == null && longStartC == longC && qLong.Active != null
                && qLong.Active.Role == "A" && Mathf.Abs(qLong.Active.EndAt - 3.4f) < 0.01f
                && qLong.PendingCount == 1 && Mathf.Abs(longD.StartAt - 3.6f) < 0.001f;
            var longEndC = qLong.Tick(3.41f);
            var longStartD = qLong.Tick(3.61f);
            var longFinish = longEndC == null && longStartD == longD && qLong.Active != null
                && qLong.Active.Role == "B" && qLong.PendingCount == 0
                && qLong.Tick(4.62f) == null && qLong.Active == null;
            Check("speech.activeWithPendingInitialEndAt",
                longInitial && longNone && longShift && longOrder && longFinish,
                "init=" + longInitial + " none=" + longNone + " shift=" + longShift
                + " order=" + longOrder + " finish=" + longFinish);
            // 紧时序长队列：每个 slot 间隔 >=200ms、顺序一致、无重叠
            var qTight = new MultiSpeechQueue();
            qTight.Enqueue("A", "一", 1000, 0f);
            qTight.Tick(0f);
            for (var i = 0; i < 4; i++)
            {
                qTight.Enqueue(i % 2 == 0 ? "B" : "A", "句" + i, 1000, 0.01f * (i + 1));
            }
            Check("speech.tightLongQueueNoOverlap",
                qTight.PendingCount == 4
                && Mathf.Abs(qTight.PendingTailEndAtForTest - 5.8f) < 0.001f,
                "pending=" + qTight.PendingCount + " end=" + qTight.PendingTailEndAtForTest
                + " now=" + Time.unscaledTime.ToString("F1"));
            var qTightStart = qTight.Tick(1.2f);
            var tightOrderOk = qTightStart != null && qTightStart.Role == "B"
                && Mathf.Abs(qTightStart.StartAt - 1.2f) < 0.01f
                && qTight.PendingCount == 3
                && Mathf.Abs(qTight.PendingTailEndAtForTest - 5.8f) < 0.01f;
            var tightPrevEnd = qTightStart != null ? qTightStart.EndAt : 0f;
            var tightRoles = new[] { "A", "B", "A" };
            for (var i = 0; i < tightRoles.Length; i++)
            {
                var tightTooEarly = qTight.Tick(tightPrevEnd + 0.19f);
                var next = qTight.Tick(tightPrevEnd + 0.201f);
                if (next != null)
                {
                    tightOrderOk = tightOrderOk && tightTooEarly == null
                        && next.Role == tightRoles[i]
                        && next.StartAt - tightPrevEnd >= 0.2f - 0.001f;
                    tightPrevEnd = next.EndAt;
                }
                else
                {
                    tightOrderOk = false;
                }
            }
            Check("speech.tightLongQueueOrderAndGap", tightOrderOk,
                "order=" + tightOrderOk + " end=" + tightPrevEnd);
            q.Clear();
            Check("speech.clearResetsQueue",
                q.Active == null && q.PendingCount == 0 && Mathf.Abs(q.NextStartAt) < 0.001f,
                "cleared");

            var bHostSrc = File.ReadAllText(Path.Combine(Application.dataPath, "Scripts",
                "SecondModelHost.cs"));
            Check("speech.controllerQueueAndClearWiring",
                multiCtrlSrc.Contains("private readonly MultiSpeechQueue _speechQueue")
                && multiCtrlSrc.Contains("slotEndAt = EnqueueSpeech(item)")
                && multiCtrlSrc.Contains("ClearMultiSpeech(\"user-send\")")
                && multiCtrlSrc.Contains("ClearMultiSpeech(\"cancel-\" + reason)")
                && multiCtrlSrc.Contains("ClearMultiSpeech(\"detach-\" + reason)")
                && multiCtrlSrc.Contains("ClearMultiSpeech(\"reset-\" + reason)")
                && multiCtrlSrc.Contains("ClearMultiSpeech(\"exit\")")
                && multiCtrlSrc.Contains("ClearMultiSpeech(\"reply-failed\")")
                && multiCtrlSrc.Contains("ClearMultiSpeech(\"done-cancel\")")
                && multiCtrlSrc.Contains("ClearMultiSpeech(\"done-error\")")
                && multiCtrlSrc.Contains("ClearMultiSpeech(\"scene-destroy\")")
                && multiCtrlSrc.Contains("TickSpeechQueue();")
                && multiCtrlSrc.Contains("_bHost.StopSpeech()")
                && bHostSrc.Contains("public void StopSpeech()")
                && bHostSrc.Contains("_loaded.Mouth.Stop();"),
                "wiring");
            // 同一回复不再直接 Speak：ApplyReplyVisuals 只 EnqueueSpeech
            var applyStart = multiCtrlSrc.IndexOf("private void ApplyReplyVisuals", StringComparison.Ordinal);
            var applyEnd = applyStart >= 0
                ? multiCtrlSrc.IndexOf("private void ExecuteRoleActions", applyStart, StringComparison.Ordinal)
                : -1;
            var applyBody = applyStart >= 0 && applyEnd > applyStart
                ? multiCtrlSrc.Substring(applyStart, applyEnd - applyStart) : string.Empty;
            Check("speech.replyDoesNotSpeakDirectly",
                applyBody.Contains("EnqueueSpeech(item)")
                && !applyBody.Contains("_aMouth.Speak(")
                && !applyBody.Contains("_bHost.Speak(")
                && applyBody.Contains("HoldSecondsForRemaining")
                && applyBody.Contains("keepPeerHold"),
                "applyBody=" + applyBody.Length);

            // 控制器队列/视线行为（无真实模型，仅验证状态机）
            var go = new GameObject("D2V2SpeechTest");
            try
            {
                var controller = go.AddComponent<MultiTheaterController>();
                MultiTheaterSession.BeginPending(string.Empty, string.Empty);
                controller.Initialize(null);
                var apply = typeof(MultiTheaterController).GetMethod("ApplyReplyVisuals",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                var clear = typeof(MultiTheaterController).GetMethod("ClearMultiSpeech",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                var itemA = new MultiReplyItem
                {
                    Role = "A", Ok = true, CleanReply = MultiTexts.RoleBName + "你好",
                    TalkingMs = 1000, ExprControl = false
                };
                apply.Invoke(controller, new object[] { itemA, true });
                var now = Time.unscaledTime;
                var holdA = controller.GazeReturnAtForTest;
                var activeA = controller.SpeechActiveRoleForTest == "A"
                    && controller.SpeechPendingCountForTest == 0
                    && controller.GazeCue == "A_speaker"
                    && holdA >= now + 1.7f;
                var itemB = new MultiReplyItem
                {
                    Role = "B", Ok = true, CleanReply = "嗯", TalkingMs = 1000, ExprControl = false
                };
                apply.Invoke(controller, new object[] { itemB, true });
                var nonPeerKeepsHold = controller.GazeCue == "A_speaker"
                    && controller.GazeReturnAtForTest >= holdA - 0.05f
                    && controller.SpeechActiveRoleForTest == "A"
                    && controller.SpeechPendingCountForTest == 1;
                var itemC = new MultiReplyItem
                {
                    Role = "B", Ok = true, CleanReply = MultiTexts.RoleAName + "你好",
                    TalkingMs = 1000, ExprControl = false
                };
                apply.Invoke(controller, new object[] { itemC, true });
                // A=1s(active), B=1s pending, C=1s pending：C 结束在入队后约 3.4s，hold 约 4.2s
                var extendedHold = controller.GazeCue == "B_speaker"
                    && controller.GazeReturnAtForTest >= now + 4.0f
                    && controller.SpeechPendingCountForTest == 2;
                clear.Invoke(controller, new object[] { "test" });
                var cleared = controller.SpeechActiveRoleForTest == string.Empty
                    && controller.SpeechPendingCountForTest == 0;
                controller.ApplyContextGaze("user", "user-send");
                var userClearsGaze = controller.GazeReturnAtForTest == 0f;
                Check("speech.controllerQueueHoldAndClearBehavior",
                    activeA && nonPeerKeepsHold && extendedHold && cleared && userClearsGaze,
                    "activeA=" + activeA + " keep=" + nonPeerKeepsHold
                    + " extended=" + extendedHold + " cleared=" + cleared + " gaze=" + userClearsGaze);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                MultiTheaterSession.ResetRuntimeForTest();
            }
        }

        private static void RunSceneBackgroundCases()
        {
            var storyRoot = Path.Combine(_workDir, "scenebg", "story");
            StoryStorage.SetDataRootForTest(storyRoot);
            Directory.CreateDirectory(Path.Combine(storyRoot, "tmp"));
            var imgA = Path.Combine(storyRoot, "tmp", "a.png");
            var imgB = Path.Combine(storyRoot, "tmp", "b.png");
            CreateScenePng(imgA, 16, 9, 40, 80, 160);
            CreateScenePng(imgB, 16, 9, 200, 120, 60);
            StoryImageLibrary.Import(new[] { imgA, imgB });
            var entries = StoryImageLibrary.List();
            Check("scenebg.imagesReady", entries.Count >= 2, "count=" + entries.Count);
            string nameA, nameB, renameError, oldName;
            string sceneNameA, sceneNameB;
            var e0 = StoryImageLibrary.Get(entries[0].id);
            var e1 = StoryImageLibrary.Get(entries[1].id);
            nameA = e0 != null ? e0.name : "图A";
            nameB = e1 != null ? e1.name : "图B";
            if (!StoryImageLibrary.Rename(e0.id, "雨夜·霓虹街角", out renameError, out oldName)) nameA = oldName ?? nameA;
            else nameA = "雨夜·霓虹街角";
            if (!StoryImageLibrary.Rename(e1.id, "晴朗海边（白昼）", out renameError, out oldName)) nameB = oldName ?? nameB;
            else nameB = "晴朗海边（白昼）";

            var names = MultiSceneBackground.AvailableNames();
            Check("scenebg.availableNamesDistinct",
                names.Count >= 2 && names.Contains(nameA) && names.Contains(nameB),
                "names=" + string.Join("|", names.ToArray()));
            var rule = MultiSceneBackground.BuildPromptRule(names);
            Check("scenebg.promptRuleContent",
                rule.Contains("〔场景:图片名〕") && rule.Contains("〔场景:默认〕")
                && rule.Contains("每次回复最多 1 个") && rule.Contains("不写=不改变")
                && rule.Contains("完整照抄") && rule.Contains(nameA) && rule.Contains(nameB),
                "len=" + rule.Length);
            var many = new List<string>();
            for (var i = 0; i < 60; i++) many.Add("场景" + i);
            var rule50 = MultiSceneBackground.BuildPromptRule(many);
            Check("scenebg.promptRuleMax50",
                rule50.Contains("场景49") && !rule50.Contains("场景50") && rule50.Contains("仅列出前 50 张"),
                "len=" + rule50.Length);
            var ctx = new MultiPromptContext
            {
                ModelId = "m", FallbackName = "甲", OtherName = "乙", Persona = new ChatPersona { name = "甲" },
                SceneRule = rule
            };
            var normalPrompt = MultiPromptBuilder.BuildSystemPrompt(ctx);
            var free = new ChatPersona { name = "甲", freePrompt = "自由自定义人设", freePromptEnabled = true };
            var freePrompt = MultiPromptBuilder.BuildSystemPrompt(new MultiPromptContext
            {
                ModelId = "m", FallbackName = "甲", OtherName = "乙", Persona = free, SceneRule = rule
            });
            var freeNoRule = MultiPromptBuilder.BuildSystemPrompt(new MultiPromptContext
            {
                ModelId = "m", FallbackName = "甲", OtherName = "乙", Persona = free, SceneRule = string.Empty
            });
            Check("scenebg.promptAppendedNormalAndFree",
                normalPrompt.Contains(nameA) && freePrompt.Contains("自由自定义人设")
                && freePrompt.Contains(nameA) && freePrompt.Contains("〔场景:") && freeNoRule == "自由自定义人设",
                "normal=" + normalPrompt.Length + " free=" + freePrompt.Length);

            string tagName; bool hasTag;
            MultiSceneBackground.TryParseTag("等一下〔场景:雨夜·霓虹街角〕好的", out tagName, out hasTag);
            var half = hasTag && tagName == "雨夜·霓虹街角";
            MultiSceneBackground.TryParseTag("〔背景：晴朗海边（白昼）〕", out tagName, out hasTag);
            var full = hasTag && tagName == "晴朗海边（白昼）";
            MultiSceneBackground.TryParseTag("〔场景：“雨夜·霓虹街角”〕", out tagName, out hasTag);
            var quoted = hasTag && tagName == "雨夜·霓虹街角";
            MultiSceneBackground.TryParseTag("〔场景:默认〕", out tagName, out hasTag);
            var def = hasTag && tagName.Length == 0;
            MultiSceneBackground.TryParseTag("〔场景:雨夜·霓虹街角〕〔场景:晴朗海边（白昼）〕", out tagName, out hasTag);
            var last = hasTag && tagName == "晴朗海边（白昼）";
            MultiSceneBackground.TryParseTag("〔动作:微笑〕普通文本", out tagName, out hasTag);
            var none = !hasTag;
            Check("scenebg.parseTags", half && full && quoted && def && last && none,
                "half=" + half + " full=" + full + " quoted=" + quoted + " def=" + def + " last=" + last + " none=" + none);
            Check("scenebg.unknownAndNormalize",
                MultiSceneBackground.NormalizeName("不存在的图") == string.Empty
                && MultiSceneBackground.NormalizeName(nameA) == nameA
                && MultiSceneBackground.IsDefaultWord("恢复默认")
                && MultiSceneBackground.IsDefaultWord("无"),
                "resolve");
            Check("scenebg.hintStates",
                MultiSceneBackground.Hint(false, names).Contains("已关闭")
                && MultiSceneBackground.Hint(true, new List<string>()).Contains("图片库还没有图片")
                && MultiSceneBackground.Hint(true, names).Contains("AI 可切换 " + Mathf.Min(names.Count, 50) + " 张")
                && MultiSceneBackground.Hint(true, names).Contains("不额外调 API"),
                "hint");

            SetupLlm();
            ChatConfigStore.SaveMultiSettings(new MultiSettings { mode = "random", bgAi = false });
            var settingsDefault = ChatConfigStore.LoadMultiSettings();
            ChatConfigStore.SaveMultiSettings(new MultiSettings { mode = "random", bgAi = true });
            var settingsOn = ChatConfigStore.LoadMultiSettings();
            Check("scenebg.settingsDefaultOffAndPersist",
                !settingsDefault.bgAi && settingsOn.bgAi, "default=" + settingsDefault.bgAi + " on=" + settingsOn.bgAi);

            ChatConfigStore.EnsureMultiTheaters(string.Empty, "m-b", out var fresh);
            var t1 = ChatConfigStore.GetCurrentMultiTheater();
            t1.title = "场景剧场一";
            t1.personaA = new ChatPersona { name = "甲" };
            t1.personaB = new ChatPersona { name = "乙" };
            t1.modelBId = "m-b";
            t1.sceneBg = nameA;
            string error;
            Check("scenebg.sessionSave", ChatConfigStore.SaveMultiTheaterInfo(t1, out error)
                && ChatConfigStore.GetMultiTheater(t1.id).sceneBg == nameA,
                "err=" + error);
            MultiTheaterInfo t2;
            ChatConfigStore.CreateMultiTheater(out t2, out error);
            t2 = ChatConfigStore.GetMultiTheater(t2.id);
            t2.personaA = new ChatPersona { name = "甲" };
            t2.personaB = new ChatPersona { name = "乙" };
            t2.modelBId = "m-b";
            ChatConfigStore.SaveMultiTheaterInfo(t2, out error);
            Check("scenebg.newSessionDefaultAndIndependent",
                ChatConfigStore.GetMultiTheater(t2.id).sceneBg.Length == 0,
                "t2=" + ChatConfigStore.GetMultiTheater(t2.id).sceneBg);
            ChatConfigStore.SwitchCurrentMultiTheater(t2.id, out error);
            var switched = ChatConfigStore.GetCurrentMultiTheater();
            Check("scenebg.switchRestores", switched.id == t2.id && switched.sceneBg.Length == 0,
                "current=" + switched.id);
            ChatConfigStore.SwitchCurrentMultiTheater(t1.id, out error);
            Check("scenebg.switchBackRestores", ChatConfigStore.GetCurrentMultiTheater().sceneBg == nameA,
                "bg=" + ChatConfigStore.GetCurrentMultiTheater().sceneBg);

            // 导出/导入带 background；同名图存在恢复，否则默认
            t2 = ChatConfigStore.GetMultiTheater(t2.id);
            t2.modelAId = string.Empty; t2.modelBId = "m-b"; t2.sceneBg = nameB;
            ChatConfigStore.SaveMultiTheaterInfo(t2, out error);
            var exportJson = MultiTheaterTransfer.BuildExportJson(t2.id, out error);
            var hasBackgroundField = exportJson.Contains("\"background\"") && exportJson.Contains(nameB);
            var audit = MultiTheaterTransfer.AuditImport(exportJson, new[] { "m-b" }, true);
            var importOk = audit.Status == MultiTheaterImportStatus.Ok && audit.Background == nameB;
            ChatConfigStore.SwitchCurrentMultiTheater(t1.id, out error);
            var apply = MultiTheaterTransfer.ApplyImport(t1.id, audit, out error);
            var importedInfo = ChatConfigStore.GetMultiTheater(t1.id);
            var unknownJson = exportJson.Replace(nameB, "已删除旧名");
            var unknownAudit = MultiTheaterTransfer.AuditImport(unknownJson, new[] { "m-b" }, true);
            var unknownBg = unknownAudit.Status == MultiTheaterImportStatus.Ok ? unknownAudit.Background : "bad";
            Check("scenebg.exportImportBackground",
                hasBackgroundField && importOk && apply && importedInfo.sceneBg == nameB
                && unknownBg.Length == 0,
                "field=" + hasBackgroundField + " audit=" + audit.Status + " bg=" + audit.Background
                + " apply=" + apply + " current=" + (importedInfo != null ? importedInfo.sceneBg : "-"));

            // 改名同步当前模型全部剧场会话；引用统计含章节+剧场；删除清回默认
            t1 = ChatConfigStore.GetMultiTheater(t1.id);
            t1.sceneBg = nameA;
            ChatConfigStore.SaveMultiTheaterInfo(t1, out error);
            var t2b = ChatConfigStore.GetMultiTheater(t2.id);
            t2b.sceneBg = nameA;
            ChatConfigStore.SaveMultiTheaterInfo(t2b, out error);
            var usageBefore = StoryImageLibrary.UsageCount(nameA);
            var eA = StoryImageLibrary.FindByName(nameA);
            var renamed = eA != null && StoryImageLibrary.Rename(eA.id, "新场景名", out renameError, out oldName);
            var t1After = ChatConfigStore.GetMultiTheater(t1.id);
            var t2After = ChatConfigStore.GetMultiTheater(t2.id);
            Check("scenebg.renameSyncAllSessionsAndUsage",
                renamed && t1After.sceneBg == "新场景名" && t2After.sceneBg == "新场景名"
                && StoryImageLibrary.UsageCount("新场景名") >= 2
                && StoryImageLibrary.TheaterUsageCount("新场景名") == 2,
                "renamed=" + renamed + " t1=" + t1After.sceneBg + " t2=" + t2After.sceneBg
                + " usage=" + usageBefore);
            var eNew = StoryImageLibrary.FindByName("新场景名");
            var deleted = eNew != null && StoryImageLibrary.Delete(eNew.id);
            Check("scenebg.deleteClearsSessionsAndUsage",
                deleted && ChatConfigStore.GetMultiTheater(t1.id).sceneBg.Length == 0
                && ChatConfigStore.GetMultiTheater(t2.id).sceneBg.Length == 0
                && StoryImageLibrary.TheaterUsageCount("新场景名") == 0,
                "deleted=" + deleted);
            var controllerSrc = File.ReadAllText(Path.Combine(Application.dataPath, "Scripts",
                "MultiTheaterController.cs"));
            var viewSrc = File.ReadAllText(Path.Combine(Application.dataPath, "Scripts", "Story", "StoryView.cs"));
            Check("scenebg.aiExecutionGatedAndWired",
                controllerSrc.Contains("ApplySceneTagFromReply(item)")
                && controllerSrc.Contains("if (item == null || !item.Ok || !_multiSettings.bgAi) return;")
                && controllerSrc.Contains("MultiSceneBackground.TryParseTag(item.RawReply")
                && controllerSrc.Contains("MultiSceneBackground.NormalizeName(tagName)")
                && controllerSrc.Contains("ApplyTheaterSceneBackground(record.sceneBg)")
                && controllerSrc.Contains("OpenSceneImageLibrary")
                && controllerSrc.Contains("OnSceneImageRenamed")
                && controllerSrc.Contains("OnSceneImageDeleted")
                && viewSrc.Contains("OpenImageLibraryForTheater")
                && viewSrc.Contains("ApplyTheaterSceneBackground")
                && viewSrc.Contains("ClearTheaterSceneBackground"),
                "wired");
            StoryStorage.ResetDataRootForTest();
        }

        private static void RunUiCases()
        {
            SetupLlm("http://ui.example/v1", "ui-shared-key", "ui-model");
            SettingsStore.Current.activeModelId = string.Empty;
            SettingsStore.Current.storyBackground = "night";
            SettingsStore.Current.storyFont.family = "kai";
            SettingsStore.Current.storyFont.size = 14f;
            SettingsStore.Current.storyFont.line = 1.8f;
            SettingsStore.Save();
            ChatConfigStore.SaveRoleApi("", "http://ui-role.example/v1", "ui-role-key", "ui-role-model");
            ChatConfigStore.EnsureMultiTheaters(string.Empty, string.Empty, out var fresh);
            var t1 = ChatConfigStore.GetCurrentMultiTheater();
            t1.title = "界面剧场一";
            t1.personaA = new ChatPersona
            {
                name = "界甲", desc = "甲设", style = "甲风", greeting = "甲白",
                freePrompt = "旧自由", freePromptEnabled = false
            };
            t1.personaB = new ChatPersona { name = "界乙" };
            t1.world = "界世界";
            ChatConfigStore.SaveMultiTheaterInfo(t1, out var saveError);
            MultiTheaterInfo t2;
            ChatConfigStore.CreateMultiTheater(out t2, out saveError);
            var t2s = ChatConfigStore.GetMultiTheater(t2.id);
            t2s.title = "界面剧场二";
            t2s.personaA = new ChatPersona { name = "二甲" };
            t2s.personaB = new ChatPersona { name = "二乙" };
            ChatConfigStore.SaveMultiTheaterInfo(t2s, out saveError);
            ChatConfigStore.SwitchCurrentMultiTheater(t1.id, out saveError);
            ChatConfigStore.TrySaveMultiTheaterHistory(t1.id, MakeMessages(2, "界面消息"));

            var go = new GameObject("D2V2UiTest");
            try
            {
                var controller = go.AddComponent<MultiTheaterController>();
                MultiTheaterSession.BeginPending(string.Empty, string.Empty);
                controller.Initialize(null);
                var panel = controller.Panel;
                var settings = controller.Settings;
                Check("ui.initialLoadStateAndNoSecondCard",
                    panel != null && settings != null && panel.IsOpen && panel.IsCardOpen
                    && panel.TitleForTest.Contains(MultiTexts.NoSecondTitle),
                    "title=" + (panel != null ? panel.TitleForTest : "-"));
                if (panel != null)
                {
                    var sendRect = panel.SendButtonForTest != null
                        ? (RectTransform)panel.SendButtonForTest.transform : null;
                    var inputBg = panel.InputBackgroundForTest;
                    var fieldRect = panel.InputFieldForTest != null
                        ? (RectTransform)panel.InputFieldForTest.transform : null;
                    var barHeight = 96f;
                    var sendCenterY = sendRect != null && barHeight > 0f
                        ? barHeight * 0.5f + sendRect.anchoredPosition.y : float.NaN;
                    var bgCenterY = float.NaN;
                    if (inputBg != null && fieldRect != null)
                    {
                        var fieldBottom = fieldRect.offsetMin.y;
                        var fieldTop = fieldRect.offsetMax.y;
                        var bgBottom = fieldBottom + inputBg.offsetMin.y;
                        var bgTop = fieldTop + inputBg.offsetMax.y;
                        bgCenterY = (bgBottom + bgTop) * 0.5f;
                    }

                    Check("ui.sendButtonAlignedWithInputBox",
                        sendRect != null && inputBg != null
                        && Mathf.Abs(sendCenterY - bgCenterY) < 0.01f,
                        "sendY=" + sendCenterY + " inputY=" + bgCenterY);
                    var focusEsGo = new GameObject("D2V2InputFocusEs", typeof(EventSystem),
                        typeof(StandaloneInputModule));
                    var focusEs = focusEsGo.GetComponent<EventSystem>();
                    var eventSystemsField = typeof(EventSystem).GetField("m_EventSystems",
                        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
                    var eventSystems = eventSystemsField != null
                        ? eventSystemsField.GetValue(null) as System.Collections.IList : null;
                    if (eventSystems != null && !eventSystems.Contains(focusEs)) eventSystems.Add(focusEs);
                    if (EventSystem.current == null) EventSystem.current = focusEs;
                    try
                    {
                        var handlerPresent = panel.InputPointerDownHandlerForTest;
                        var field = panel.InputFieldForTest;
                        var bgCovers = inputBg != null && fieldRect != null
                            && inputBg.anchorMin == Vector2.zero && inputBg.anchorMax == Vector2.one
                            && inputBg.offsetMin == Vector2.zero && inputBg.offsetMax.y > 0f;
                        var focusBefore = panel.InputFocusRequestCountForTest;
                        panel.SimulateInputPointerDownForTest();
                        var focusRequested = panel.InputFocusRequestCountForTest == focusBefore + 1;
                        var panelSrc = File.ReadAllText(Path.Combine(Application.dataPath, "Scripts",
                            "MultiTheaterPanel.cs"));
                        var sourceWired = panelSrc.Contains("AddComponent<ChatInputTouchHandler>()")
                            && panelSrc.Contains("SetSelectedGameObject(_inputField.gameObject)")
                            && panelSrc.Contains("_inputField.ActivateInputField();")
                            && panelSrc.Contains("_inputField.Select();")
                            && !panelSrc.Contains("StopCoroutine")
                            && !panelSrc.Contains("EnsureInputFocusNextFrame")
                            && panelSrc.Contains("inputTouch.Configure(evt => HandleTheaterInputPointerDown(evt.position), null, null, null);")
                            && panelSrc.Contains("InputCaretMapping.GetCaretIndexAtScreen(_inputField, screenPosition)")
                            && panelSrc.Contains("InputCaretMapping.ApplySelection(_inputField, index, index)")
                            && panelSrc.Contains("UpdateInputCaretState();")
                            && panelSrc.Contains("TickInputFocus()")
                            && panelSrc.Contains("ShouldRescueKeyboard");
                        Check("ui.inputPointerDownFocusActivatesKeyboard",
                            handlerPresent && bgCovers && focusRequested
                            && panel.IsInputFocusPendingForTest && sourceWired,
                            "handler=" + handlerPresent + " covers=" + bgCovers
                            + " focusRequested=" + focusRequested
                            + " pending=" + panel.IsInputFocusPendingForTest
                            + " source=" + sourceWired);
                        var rapidBefore = panel.InputFocusRequestCountForTest;
                        for (var tap = 0; tap < 10; tap++) panel.SimulateInputPointerDownForTest();
                        var rescuePolicy = !MultiTheaterPanel.ShouldRescueKeyboard(true, true, false, 0.10f)
                            && MultiTheaterPanel.ShouldRescueKeyboard(true, true, false, 0.35f)
                            && !MultiTheaterPanel.ShouldRescueKeyboard(true, true, true, 0.50f);
                        Check("ui.inputRapidRequestsKeepStableFocus",
                            panel.InputFocusRequestCountForTest == rapidBefore + 10
                            && panel.IsInputFocusPendingForTest
                            && panel.InputKeyboardRescueCountForTest == 0
                            && rescuePolicy,
                            "req=" + panel.InputFocusRequestCountForTest
                            + " pending=" + panel.IsInputFocusPendingForTest
                            + " rescue=" + panel.InputKeyboardRescueCountForTest
                            + " policy=" + rescuePolicy);

                        MultiTheaterPanel.SetInputFocusStateForTest(true, true, true, 99f);
                        panel.SimulateInputFocusTickForTest();

                        MultiTheaterPanel.SetInputFocusStateForTest(false, true, false, 100f);
                        var reqBeforeRepeat = panel.InputFocusRequestCountForTest;
                        var schedBefore = panel.InputKeyboardRebuildScheduleCountForTest;
                        panel.SimulateInputPointerDownForTest();
                        var requestedAt = panel.InputFocusRequestedAtForTest;
                        for (var tap = 1; tap < 10; tap++)
                        {
                            MultiTheaterPanel.SetInputFocusStateForTest(false, true, false, 100f + tap * 0.001f);
                            panel.SimulateInputPointerDownForTest();
                        }

                        var rapidTenNoReset = panel.InputFocusRequestCountForTest == reqBeforeRepeat + 10
                            && panel.InputFocusRequestedAtForTest == requestedAt
                            && panel.InputKeyboardRebuildScheduleCountForTest == schedBefore + 1
                            && panel.IsInputFocusPendingForTest
                            && panel.IsKeyboardRebuildPendingForTest;
                        var rescueBefore = panel.InputKeyboardRescueCountForTest;
                        MultiTheaterPanel.SetInputFocusStateForTest(false, true, false, 100.05f);
                        panel.SimulateInputFocusTickForTest();
                        var rebuildActivated = panel.InputKeyboardRescueCountForTest == rescueBefore + 1
                            && panel.IsKeyboardRebuildPendingForTest
                            && panel.IsInputFocusPendingForTest;
                        MultiTheaterPanel.SetInputFocusStateForTest(true, true, true, 100.10f);
                        panel.SimulateInputFocusTickForTest();
                        var rebuildCleared = !panel.IsInputFocusPendingForTest
                            && !panel.IsKeyboardRebuildPendingForTest;
                        Check("ui.inputRapidTenTapsRebuildOnce",
                            rapidTenNoReset && rebuildActivated && rebuildCleared,
                            "noReset=" + rapidTenNoReset
                            + " req=" + panel.InputFocusRequestCountForTest
                            + " sched=" + panel.InputKeyboardRebuildScheduleCountForTest
                            + " activated=" + rebuildActivated
                            + " cleared=" + rebuildCleared);

                        field.DeactivateInputField();
                        if (EventSystem.current != null)
                        {
                            EventSystem.current.SetSelectedGameObject(field.gameObject);
                        }
                        field.DeactivateInputField();
                        var stuckSelected = EventSystem.current != null
                            && EventSystem.current.currentSelectedGameObject == field.gameObject
                            && !field.isFocused;
                        MultiTheaterPanel.SetInputFocusStateForTest(false, true, false, 300f);
                        var stuckReqBefore = panel.InputFocusRequestCountForTest;
                        var stuckScheduleBefore = panel.InputKeyboardRebuildScheduleCountForTest;
                        var stuckRescueBefore = panel.InputKeyboardRescueCountForTest;
                        panel.SimulateInputPointerDownForTest();
                        var clearedSelectionOnDown = EventSystem.current != null
                            && EventSystem.current.currentSelectedGameObject == null
                            && panel.IsKeyboardRebuildPendingForTest
                            && panel.IsInputFocusPendingForTest
                            && panel.InputKeyboardRebuildScheduleCountForTest == stuckScheduleBefore + 1;
                        var stuckRequestedAt = panel.InputFocusRequestedAtForTest;
                        for (var tap = 1; tap < 10; tap++)
                        {
                            MultiTheaterPanel.SetInputFocusStateForTest(false, true, false, 300f + tap * 0.001f);
                            panel.SimulateInputPointerDownForTest();
                        }

                        var stuckRepeatedNoInterrupt = panel.InputFocusRequestCountForTest == stuckReqBefore + 10
                            && panel.InputFocusRequestedAtForTest == stuckRequestedAt
                            && panel.InputKeyboardRebuildScheduleCountForTest == stuckScheduleBefore + 1
                            && EventSystem.current != null
                            && EventSystem.current.currentSelectedGameObject == null;
                        MultiTheaterPanel.SetInputFocusStateForTest(false, true, false, 300.05f);
                        panel.SimulateInputFocusTickForTest();
                        var stuckRebuiltNextFrame = EventSystem.current != null
                            && EventSystem.current.currentSelectedGameObject == field.gameObject
                            && panel.InputKeyboardRescueCountForTest == stuckRescueBefore + 1
                            && panel.IsKeyboardRebuildPendingForTest
                            && panel.IsInputFocusPendingForTest;
                        MultiTheaterPanel.SetInputFocusStateForTest(true, true, true, 300.10f);
                        panel.SimulateInputFocusTickForTest();
                        var stuckCleared = !panel.IsInputFocusPendingForTest
                            && !panel.IsKeyboardRebuildPendingForTest;
                        Check("ui.inputStuckSelectedImmediateRebuild",
                            stuckSelected && clearedSelectionOnDown && stuckRepeatedNoInterrupt
                            && stuckRebuiltNextFrame && stuckCleared,
                            "stuckSelected=" + stuckSelected
                            + " sel=" + (EventSystem.current != null
                                && EventSystem.current.currentSelectedGameObject != null
                                ? EventSystem.current.currentSelectedGameObject.name : "null")
                            + " focused=" + (field != null && field.isFocused)
                            + " es=" + (EventSystem.current != null)
                            + " clearedOnDown=" + clearedSelectionOnDown
                            + " repeated=" + stuckRepeatedNoInterrupt
                            + " rebuilt=" + stuckRebuiltNextFrame
                            + " cleared=" + stuckCleared);
                        MultiTheaterPanel.ClearInputFocusTestHooks();
                        field.DeactivateInputField();
                        // 点击文字任意位置移动光标 / 中间插入、删除 / 边界与横向滚动
                        panel.SetInputTextForTest("我想吃饭");
                        Canvas.ForceUpdateCanvases();
                        field.ForceLabelUpdate();
                        panel.SimulateInputTapAtForTest(panel.InputCaretScreenPositionForTest(1));
                        Check("ui.inputCaret.tapMiddle", panel.CaretPositionForTest == 1
                            && panel.SelectionAnchorForTest == 1,
                            "caret=" + panel.CaretPositionForTest + " anchor=" + panel.SelectionAnchorForTest);
                        panel.InsertTextAtCaretForTest("好");
                        Check("ui.inputCaret.insertMiddle",
                            panel.CurrentInputText == "我好想吃饭" && panel.CaretPositionForTest == 2,
                            "text=" + panel.CurrentInputText + " caret=" + panel.CaretPositionForTest);
                        var deletedMiddle = panel.BackspaceAtCaretForTest();
                        Check("ui.inputCaret.deleteMiddle",
                            deletedMiddle && panel.CurrentInputText == "我想吃饭"
                            && panel.CaretPositionForTest == 1,
                            "deleted=" + deletedMiddle + " text=" + panel.CurrentInputText
                            + " caret=" + panel.CaretPositionForTest);
                        panel.SetInputTextForTest("我想吃饭");
                        Canvas.ForceUpdateCanvases();
                        field.ForceLabelUpdate();
                        panel.SimulateInputTapAtForTest(panel.InputCaretScreenPositionForTest(0));
                        var tapStart = panel.CaretPositionForTest == 0;
                        panel.SimulateInputTapAtForTest(panel.InputCaretScreenPositionForTest(4));
                        var tapEnd = panel.CaretPositionForTest == 4;
                        panel.SimulateInputTapAtForTest(panel.InputCaretScreenPositionForTest(2));
                        panel.SimulateInputTapAtForTest(panel.InputCaretScreenPositionForTest(2));
                        var repeatTap = panel.CaretPositionForTest == 2;
                        panel.SetInputTextForTest("");
                        Canvas.ForceUpdateCanvases();
                        field.ForceLabelUpdate();
                        panel.SimulateInputTapAtForTest(panel.InputCaretScreenPositionForTest(0));
                        var tapEmpty = panel.CaretPositionForTest == 0;
                        Check("ui.inputCaret.boundariesEmptyRepeat",
                            tapStart && tapEnd && repeatTap && tapEmpty,
                            "start=" + tapStart + " end=" + tapEnd + " repeat=" + repeatTap
                            + " empty=" + tapEmpty);
                        panel.SetInputTextForTest("我a1😀好");
                        Canvas.ForceUpdateCanvases();
                        field.ForceLabelUpdate();
                        var mixedCaret = true;
                        var mixedDetail = "";
                        foreach (var idx in new[] { 0, 1, 2, 5, 6 })
                        {
                            panel.SimulateInputTapAtForTest(panel.InputCaretScreenPositionForTest(idx));
                            if (panel.CaretPositionForTest != idx)
                            {
                                mixedCaret = false;
                                mixedDetail += idx + "->" + panel.CaretPositionForTest + ";";
                            }
                        }
                        var emojiStartPos = panel.InputCaretScreenPositionForTest(3) + new Vector2(-1f, 0f);
                        panel.SimulateInputTapAtForTest(emojiStartPos);
                        if (panel.CaretPositionForTest != 3)
                        {
                            mixedCaret = false;
                            mixedDetail += "beforeEmoji->" + panel.CaretPositionForTest + ";";
                        }
                        var emojiGen = field.textComponent.cachedTextGenerator;
                        mixedDetail += " ccv=" + emojiGen.characterCountVisible
                            + " shownLen=" + (field.textComponent.text ?? "").Length;
                        for (var gi = 0; gi < emojiGen.characterCountVisible; gi++)
                        {
                            mixedDetail += " g" + gi + "@" + emojiGen.characters[gi].cursorPos.x.ToString("F0")
                                + "w" + emojiGen.characters[gi].charWidth.ToString("F0");
                        }
                        panel.SimulateInputTapAtForTest(panel.InputCaretScreenPositionForTest(5));
                        panel.InsertTextAtCaretForTest("！");
                        Check("ui.inputCaret.mixedAndEmoji",
                            mixedCaret && panel.CurrentInputText == "我a1😀！好"
                            && panel.CaretPositionForTest == 6,
                            "mixed=" + mixedCaret + " " + mixedDetail
                            + " text=" + panel.CurrentInputText + " caret=" + panel.CaretPositionForTest);
                        var longText = string.Concat(Enumerable.Repeat("长文本abc一二三", 8));
                        // 横向滚动状态：InputField 的 textComponent 只显示完整文本的尾部子串（重复文本下用 drawStart 基准索引）
                        var tailStart = longText.Length - 20;
                        var tailShown = longText.Substring(tailStart, 20);
                        var tailGen = new TextGenerator();
                        var tailSettings = field.textComponent.GetGenerationSettings(
                            field.textComponent.rectTransform.rect.size);
                        tailSettings.generateOutOfBounds = true;
                        tailGen.Populate(tailShown, tailSettings);
                        var tailPpu = Mathf.Max(0.01f, field.textComponent.pixelsPerUnit);
                        var tailFirstX = tailGen.characters[0].cursorPos.x / tailPpu;
                        var scrolledStart = InputCaretMapping.GetCaretIndexFromGenerator(longText, tailShown,
                            tailStart, tailGen, tailPpu, new Vector2(tailFirstX - 10000f, 0f)) == tailStart;
                        var tailLast = tailGen.characters[tailGen.characterCountVisible - 1];
                        var scrolledEnd = InputCaretMapping.GetCaretIndexFromGenerator(longText, tailShown,
                            tailStart, tailGen, tailPpu,
                            new Vector2((tailLast.cursorPos.x + tailLast.charWidth) / tailPpu + 10000f, 0f))
                            == longText.Length;
                        var midGlyph = tailGen.characters[5];
                        var scrolledMid = InputCaretMapping.GetCaretIndexFromGenerator(longText, tailShown,
                            tailStart, tailGen, tailPpu,
                            new Vector2(midGlyph.cursorPos.x / tailPpu + 0.01f, 0f))
                            == tailStart + 5;
                        var scrollOk = scrolledStart && scrolledEnd && scrolledMid;
                        var scrollDetail = "start=" + scrolledStart + " end=" + scrolledEnd
                            + " mid=" + scrolledMid + " startIdx=" + tailStart + " len=" + longText.Length
                            + " ccv=" + tailGen.characterCountVisible;
                        Check("ui.inputCaret.horizontalScrollLong", scrollOk, scrollDetail);
                        // 未聚焦记录 pending，聚焦后应用（键盘隐藏/可见由既有 P1 逻辑负责）
                        field.DeactivateInputField();
                        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
                        field.caretPosition = 0;
                        field.selectionAnchorPosition = 0;
                        field.selectionFocusPosition = 0;
                        panel.SetInputTextForTest("我想吃饭");
                        Canvas.ForceUpdateCanvases();
                        field.ForceLabelUpdate();
                        panel.SimulateInputTapAtForTest(panel.InputCaretScreenPositionForTest(1));
                        var pendingRecorded = panel.PendingInputCaretForTest == 1;
                        if (EventSystem.current != null)
                        {
                            EventSystem.current.SetSelectedGameObject(field.gameObject);
                        }
                        field.ActivateInputField();
                        panel.ReadyForTest();
                        panel.ApplyPendingInputCaretForTest();
                        var pendingApplied = panel.CaretPositionForTest == 1;
                        Check("ui.inputCaret.pendingAndApply",
                            pendingRecorded && pendingApplied,
                            "pending=" + pendingRecorded + " value=" + panel.PendingInputCaretForTest
                            + " caret=" + panel.CaretPositionForTest + " focused=" + field.isFocused);
                        field.DeactivateInputField();
                    }
                    finally
                    {
                        if (focusEs != null && eventSystems != null && eventSystems.Contains(focusEs))
                        {
                            eventSystems.Remove(focusEs);
                        }

                        if (focusEsGo != null) UnityEngine.Object.DestroyImmediate(focusEsGo);
                    }
                    panel.CancelCardForTest();
                    panel.ShowLoading(MultiTexts.TheaterLoading);
                    var loadingVisible = panel.IsLoadingForTest && panel.LoadingTextForTest == MultiTexts.TheaterLoading
                        && panel.HandleBack();
                    panel.HideLoading();
                    panel.SetTheaterTitle("标题甲");
                    panel.SetContext("m-a", "m-b", "甲", "乙");
                    Check("ui.panelLoadingOverlayAndTitle",
                        loadingVisible && !panel.IsLoadingForTest
                        && panel.TitleForTest.Contains("标题甲") && panel.TitleForTest.Contains("甲"),
                        "title=" + panel.TitleForTest);
                    panel.SetTitle("剧场 · 测试");
                }

                if (settings != null)
                {
                    settings.Open();
                    var rows = settings.TheaterRowCountForTest;
                    var currentIndex = -1;
                    for (var i = 0; i < rows; i++)
                    {
                        if (settings.TheaterRowIdForTest(i) == controller.CurrentTheaterId) currentIndex = i;
                    }

                    var sw = currentIndex >= 0 ? settings.TheaterRowSwitchButtonForTest(currentIndex) : null;
                    var del = currentIndex >= 0 ? settings.TheaterRowDeleteButtonForTest(currentIndex) : null;
                    Check("ui.settingsTheaterListAndControls",
                        rows == 2 && currentIndex == 0 && sw != null && !sw.interactable
                        && del != null && settings.NewTheaterButtonForTest != null
                        && settings.ExportButtonForTest != null && settings.ImportButtonForTest != null
                        && settings.ClearHistoryButtonForTest != null
                        && settings.SwitchModelAButtonForTest != null && settings.SwitchModelButtonForTest != null
                        && settings.TheaterListScrollForTest != null
                        && settings.CurrentTheaterInfoForTest.Contains("界面剧场一")
                        && settings.KeyAInputForTest != null && settings.KeyBInputForTest != null
                        && settings.KeyAInputForTest.contentType == InputField.ContentType.Standard
                        && settings.KeyBInputForTest.contentType == InputField.ContentType.Standard
                        && settings.KeyAInputForTest.keyboardType == TouchScreenKeyboardType.Default
                        && settings.KeyBInputForTest.keyboardType == TouchScreenKeyboardType.Default
                        && !settings.IsBusyForTest,
                        "rows=" + rows + " currentIndex=" + currentIndex);
                    var sceneControls = settings.SceneAiButtonForTest != null
                        && settings.SceneLibraryButtonForTest != null
                        && !settings.SceneAiEnabledForTest
                        && settings.SceneBgHintForTest.Contains("已关闭");
                    settings.SceneAiButtonForTest.onClick.Invoke();
                    var sceneOn = settings.SceneAiEnabledForTest
                        && controller.CurrentSettings.bgAi
                        && settings.SceneBgHintForTest.Contains("已关闭") == false;
                    settings.SceneAiButtonForTest.onClick.Invoke();
                    var sceneOff = !settings.SceneAiEnabledForTest
                        && !controller.CurrentSettings.bgAi
                        && settings.SceneBgHintForTest.Contains("已关闭");
                    Check("ui.sceneBackgroundRowAndToggle",
                        sceneControls && sceneOn && sceneOff,
                        "controls=" + sceneControls + " on=" + sceneOn + " off=" + sceneOff
                        + " hint=[" + settings.SceneBgHintForTest + "]");
                    var gazeControls = settings.GazeButtonForTest != null
                        && settings.GazeAiEnabledForTest
                        && settings.GazeHintForTest == MultiTexts.GazeToggleHint
                        && controller.GazeAutoEnabled;
                    settings.GazeButtonForTest.onClick.Invoke();
                    var gazeOffUi = !settings.GazeAiEnabledForTest
                        && !controller.CurrentSettings.gazeAi && !controller.GazeAutoEnabled
                        && settings.GazeHintForTest == MultiTexts.GazeToggleHint;
                    settings.GazeButtonForTest.onClick.Invoke();
                    var gazeOnUi = settings.GazeAiEnabledForTest
                        && controller.CurrentSettings.gazeAi && controller.GazeAutoEnabled
                        && settings.GazeHintForTest == MultiTexts.GazeToggleHint;
                    Check("ui.gazeToggleRowDefaultOnAndInstant",
                        gazeControls && gazeOffUi && gazeOnUi,
                        "controls=" + gazeControls + " off=" + gazeOffUi + " on=" + gazeOnUi
                        + " hint=[" + settings.GazeHintForTest + "]");
                    var keyStored = ChatConfigStore.LoadModelConfig(controller.ModelAId).apiKey;
                    Check("ui.keyHiddenOnOpen",
                        keyStored.Length > 0
                        && settings.KeyAInputForTest.text == SecretKeyField.Mask
                        && settings.KeyBInputForTest.text == SecretKeyField.Mask
                        && settings.KeyAValueForTest == keyStored
                        && settings.KeyBValueForTest == keyStored
                        && !settings.KeyAEditingForTest && !settings.KeyBEditingForTest,
                        "stored=" + keyStored.Length + " A=" + settings.KeyAInputForTest.text
                        + " B=" + settings.KeyBInputForTest.text);

                    settings.NewTheaterButtonForTest.interactable.ToString();
                    settings.OnTheaterChanged();
                    settings.SwitchModelAButtonForTest.onClick.Invoke();
                    var pickerOpened = settings.IsModelPickerOpen;
                    settings.HandleBack();
                    Check("ui.modelPickerEntryForA",
                        pickerOpened && !settings.IsModelPickerOpen, "opened=" + pickerOpened);

                    settings.SetKeyEditingForTest(true, true);
                    var keyAFocusShowsReal = settings.KeyAInputForTest.text == keyStored
                        && settings.KeyAEditingForTest && settings.KeyBInputForTest.text == SecretKeyField.Mask;
                    settings.SetKeyTextForTest(true, "ui-role-key-new");
                    settings.SetKeyEditingForTest(true, false);
                    var keyABlurHides = settings.KeyAInputForTest.text == SecretKeyField.Mask
                        && settings.KeyAValueForTest == "ui-role-key-new";
                    settings.SetKeyEditingForTest(false, true);
                    var keyBFocusShowsReal = settings.KeyBInputForTest.text == keyStored
                        && settings.KeyBEditingForTest;
                    settings.SetKeyTextForTest(false, "ui-role-key-new");
                    settings.SetKeyEditingForTest(false, false);
                    var keyBBlurHides = settings.KeyBInputForTest.text == SecretKeyField.Mask
                        && settings.KeyBValueForTest == "ui-role-key-new";
                    Check("ui.keyFocusEditBlurHidden",
                        keyAFocusShowsReal && keyABlurHides && keyBFocusShowsReal && keyBBlurHides,
                        "focusA=" + keyAFocusShowsReal + " blurA=" + keyABlurHides
                        + " focusB=" + keyBFocusShowsReal + " blurB=" + keyBBlurHides);

                    // 自由 prompt 保存到当前剧场（不改 SettingsStore 字体/背景）
                    settings.FreePromptAInputForTest.text = "界面自由提示";
                    settings.FreePromptAInputForTest.onValueChanged.Invoke("界面自由提示");
                    if (!settings.FreePromptToggleAForTest.GetComponentInChildren<Text>().text.Contains("开"))
                    {
                        settings.FreePromptToggleAForTest.onClick.Invoke();
                    }

                    settings.WorldInputForTest.text = "界面新世界";
                    settings.SaveButtonForTest.onClick.Invoke();
                    var saved = ChatConfigStore.GetMultiTheater(controller.CurrentTheaterId);
                    Check("ui.saveTheaterSceneAndFreePrompt",
                        saved != null && saved.personaA.freePrompt == "界面自由提示"
                        && saved.personaA.freePromptEnabled && saved.world == "界面新世界"
                        && saved.personaA.name == "界甲",
                        "world=" + (saved != null ? saved.world : "-") + " free="
                        + (saved != null ? saved.personaA.freePrompt : "-"));
                    var savedKeyCfg = ChatConfigStore.LoadModelConfig(controller.ModelAId);
                    Check("ui.keySavedRealMasked",
                        savedKeyCfg.apiKey == "ui-role-key-new"
                        && settings.KeyAInputForTest.text == SecretKeyField.Mask
                        && settings.KeyBInputForTest.text == SecretKeyField.Mask
                        && settings.KeyAValueForTest == "ui-role-key-new"
                        && settings.KeyBValueForTest == "ui-role-key-new",
                        "stored=" + savedKeyCfg.apiKey + " A=" + settings.KeyAInputForTest.text);

                    settings.SetKeyEditingForTest(true, true);
                    settings.SetKeyTextForTest(true, "ui-role-key-unsaved");
                    settings.OnTheaterChanged();
                    Check("ui.keyReloadDiscardsEditAndHides",
                        settings.KeyAInputForTest.text == SecretKeyField.Mask
                        && settings.KeyAValueForTest == "ui-role-key-new"
                        && settings.KeyBInputForTest.text == SecretKeyField.Mask
                        && settings.KeyBValueForTest == "ui-role-key-new",
                        "A=" + settings.KeyAInputForTest.text + " value=" + settings.KeyAValueForTest);

                    using (var modelsServer = new ModelsMockServer())
                    {
                        settings.BaseAInputForTest.text = modelsServer.BaseUrl;
                        settings.FetchAButtonForTest.onClick.Invoke();
                        settings.PumpFetchForTest(true);
                        Check("ui.fetchUsesRealKeyNotMask",
                            modelsServer.RequestCount == 1
                            && modelsServer.LastAuthorization == "Bearer ui-role-key-new"
                            && settings.FetchedModelsAForTest.Contains("mask-model-a")
                            && settings.KeyAInputForTest.text == SecretKeyField.Mask
                            && settings.KeyBInputForTest.text == SecretKeyField.Mask,
                            "req=" + modelsServer.RequestCount + " auth=" + modelsServer.LastAuthorization
                            + " models=" + string.Join(",", settings.FetchedModelsAForTest));
                    }

                    settings.Close();
                    settings.Open();
                    Check("ui.keyReopenHiddenPersisted",
                        settings.KeyAInputForTest.text == SecretKeyField.Mask
                        && settings.KeyBInputForTest.text == SecretKeyField.Mask
                        && settings.KeyAValueForTest == "ui-role-key-new"
                        && settings.KeyBValueForTest == "ui-role-key-new"
                        && !settings.KeyAEditingForTest && !settings.KeyBEditingForTest,
                        "A=" + settings.KeyAInputForTest.text + " value=" + settings.KeyAValueForTest);

                    // 字体/背景只改当前剧场，不改单人剧情设置
                    var storyBgBefore = SettingsStore.Current.storyBackground;
                    var storyFontBefore = SettingsStore.Current.storyFont.family + "|"
                        + SettingsStore.Current.storyFont.size.ToString("F1") + "|"
                        + SettingsStore.Current.storyFont.line.ToString("F2");
                    settings.FontNextButtonForTest.onClick.Invoke();
                    settings.FontSizeUpButtonForTest.onClick.Invoke();
                    settings.LineUpButtonForTest.onClick.Invoke();
                    settings.BackgroundNextButtonForTest.onClick.Invoke();
                    var afterFontBg = ChatConfigStore.GetMultiTheater(controller.CurrentTheaterId);
                    var storyFontAfter = SettingsStore.Current.storyFont.family + "|"
                        + SettingsStore.Current.storyFont.size.ToString("F1") + "|"
                        + SettingsStore.Current.storyFont.line.ToString("F2");
                    Check("ui.fontAndBackgroundSavedPerTheaterOnly",
                        afterFontBg.title == "界面剧场一"
                        && afterFontBg.font.family != "kai"
                        && Mathf.Abs(afterFontBg.font.size - 14.5f) < 0.01f
                        && Mathf.Abs(afterFontBg.font.line - 1.9f) < 0.01f
                        && afterFontBg.bgPreset != "night"
                        && SettingsStore.Current.storyBackground == storyBgBefore
                        && storyFontAfter == storyFontBefore,
                        "theaterBg=" + afterFontBg.bgPreset + " storyBg=" + SettingsStore.Current.storyBackground
                        + " font=" + afterFontBg.font.family + "/" + afterFontBg.font.size);

                    // 清除密钥按钮立即生效并作用于共享/角色覆盖
                    settings.ClearKeyAButtonForTest.onClick.Invoke();
                    var g = ChatConfigStore.LoadLlm();
                    var role = ChatConfigStore.LoadModelConfig(string.Empty);
                    Check("ui.clearKeyImmediateAllTheaters",
                        g.apiKey.Length == 0 && role.apiKey.Length == 0
                        && g.baseUrl == "http://ui.example/v1"
                        && settings.KeyAInputForTest.text == string.Empty
                        && settings.KeyBInputForTest.text == string.Empty
                        && settings.KeyAValueForTest == string.Empty
                        && settings.KeyBValueForTest == string.Empty
                        && settings.StatusForTest.Contains(MultiTexts.KeyClearedToast),
                        "keyLen=" + g.apiKey.Length + " status=" + settings.StatusForTest);
                    ChatConfigStore.SaveLlm(new LlmConfig
                    {
                        baseUrl = "http://ui.example/v1", apiKey = "ui-fail-secret", model = "ui-model"
                    });
                    ChatConfigStore.TestFailStep = step => step == "clearWrite:llm.json";
                    settings.ClearKeyAButtonForTest.onClick.Invoke();
                    var clearFailShown = settings.StatusForTest.Contains(MultiTexts.KeyClearFailedToast)
                        && !settings.StatusForTest.Contains(MultiTexts.KeyClearedToast)
                        && ChatConfigStore.LoadLlm().apiKey == "ui-fail-secret";
                    ChatConfigStore.TestFailStep = null;
                    settings.ClearKeyAButtonForTest.onClick.Invoke();
                    var clearRetryOk = ChatConfigStore.LoadLlm().apiKey.Length == 0
                        && settings.StatusForTest.Contains(MultiTexts.KeyClearedToast);
                    Check("ui.clearKeyFailureReadableThenRetry", clearFailShown && clearRetryOk,
                        "failShown=" + clearFailShown + " retry=" + clearRetryOk);
                    ChatConfigStore.SaveRoleApi("", "http://ui-role.example/v1", "ui-clear-key", "ui-role-model");
                    settings.OnTheaterChanged();
                    settings.SetKeyEditingForTest(true, true);
                    settings.SetKeyTextForTest(true, "ui-clear-edit");
                    settings.ClearKeyBButtonForTest.onClick.Invoke();
                    Check("ui.clearKeyWhileEditingHidesAndClears",
                        settings.KeyAInputForTest.text == string.Empty
                        && settings.KeyBInputForTest.text == string.Empty
                        && settings.KeyAValueForTest == string.Empty
                        && settings.KeyBValueForTest == string.Empty
                        && !settings.KeyAEditingForTest
                        && ChatConfigStore.LoadLlm().apiKey.Length == 0
                        && ChatConfigStore.LoadModelConfig("").apiKey.Length == 0,
                        "A=" + settings.KeyAInputForTest.text + " value=" + settings.KeyAValueForTest);

                    var busyRename = currentIndex >= 0 ? settings.TheaterRowRenameButtonForTest(currentIndex) : null;
                    settings.SetBusy(true);
                    var busyOff = !settings.NewTheaterButtonForTest.interactable
                        && !settings.ClearHistoryButtonForTest.interactable
                        && busyRename != null && !busyRename.interactable;
                    settings.SetBusy(false);
                    var busyOn = settings.NewTheaterButtonForTest.interactable
                        && busyRename != null && busyRename.interactable;
                    Check("ui.busyDisablesManagementButtons", busyOff && busyOn && !settings.IsBusyForTest,
                        "off=" + busyOff + " on=" + busyOn);

                    // 行内重命名：当前剧场也有；按钮区不重叠；弹框预填/空/超长/取消/即时更新/保存失败
                    var renameRow = currentIndex;
                    var rowRename = renameRow >= 0 ? settings.TheaterRowRenameButtonForTest(renameRow) : null;
                    var rowSwitch = renameRow >= 0 ? settings.TheaterRowSwitchButtonForTest(renameRow) : null;
                    var rowDelete = renameRow >= 0 ? settings.TheaterRowDeleteButtonForTest(renameRow) : null;
                    var rr = rowRename != null ? (RectTransform)rowRename.transform : null;
                    var sr = rowSwitch != null ? (RectTransform)rowSwitch.transform : null;
                    var dr = rowDelete != null ? (RectTransform)rowDelete.transform : null;
                    var rowSeparated = rr != null && sr != null && dr != null
                        && rr.anchorMax.x < sr.anchorMin.x - 0.005f
                        && sr.anchorMax.x < dr.anchorMin.x - 0.005f;
                    Check("ui.theaterRowRenameButtonSeparated",
                        renameRow >= 0 && rowRename != null && rowRename.interactable && rowSeparated,
                        "row=" + renameRow);
                    var renameBefore = ChatConfigStore.GetMultiTheater(controller.CurrentTheaterId);
                    var renameHistBefore = ChatConfigStore.LoadMultiTheaterFullHistory(controller.CurrentTheaterId);
                    var renameLiveBefore = File.ReadAllText(ChatConfigStore.MultiTheaterLivePath(controller.CurrentTheaterId));
                    var renameBgBefore = MultiBackgroundStore.GetImagePath(controller.CurrentTheaterId);
                    var renameKeyBefore = ChatConfigStore.LoadLlm().apiKey;
                    if (rowRename != null) rowRename.onClick.Invoke();
                    var renameInput = settings.RenameInputForTest;
                    Check("ui.renameDialogPrefill",
                        settings.IsRenameDialogOpen && renameInput != null
                        && renameInput.text == renameBefore.title
                        && renameInput.characterLimit == ChatConfigStore.SessionTitleMaxLength
                        && settings.RenameConfirmButtonForTest != null
                        && settings.RenameConfirmButtonForTest.interactable
                        && settings.RenameHintForTest.Contains("24"),
                        "title=" + (renameInput != null ? renameInput.text : "-")
                        + " hint=" + settings.RenameHintForTest);
                    if (renameInput != null)
                    {
                        renameInput.text = "   ";
                        renameInput.onValueChanged.Invoke("   ");
                        var emptyDisabled = settings.RenameConfirmButtonForTest != null
                            && !settings.RenameConfirmButtonForTest.interactable
                            && settings.RenameErrorForTest.Contains("不能为空");
                        settings.RenameConfirmButtonForTest.onClick.Invoke();
                        var emptyKept = ChatConfigStore.GetMultiTheater(controller.CurrentTheaterId).title
                            == renameBefore.title;
                        renameInput.text = new string('长', ChatConfigStore.SessionTitleMaxLength + 1);
                        renameInput.onValueChanged.Invoke(renameInput.text);
                        var maxLimited = renameInput.characterLimit == ChatConfigStore.SessionTitleMaxLength
                            && renameInput.text.Length == ChatConfigStore.SessionTitleMaxLength
                            && settings.RenameHintForTest.Contains("已达上限")
                            && settings.RenameConfirmButtonForTest != null
                            && settings.RenameConfirmButtonForTest.interactable;
                        Check("ui.renameEmptyAndCharacterLimit",
                            emptyDisabled && emptyKept && maxLimited,
                            "empty=" + emptyDisabled + "/" + emptyKept + " max=" + maxLimited
                            + " hint=" + settings.RenameHintForTest);

                        renameInput.text = "取消标题";
                        renameInput.onValueChanged.Invoke("取消标题");
                        settings.RenameCancelButtonForTest.onClick.Invoke();
                        var cancelKept = !settings.IsRenameDialogOpen
                            && ChatConfigStore.GetMultiTheater(controller.CurrentTheaterId).title == renameBefore.title;
                        Check("ui.renameCancelKeepsTitle", cancelKept,
                            "open=" + settings.IsRenameDialogOpen);

                        if (rowRename != null) rowRename.onClick.Invoke();
                        renameInput = settings.RenameInputForTest;
                        renameInput.text = "  界面新标题  ";
                        renameInput.onValueChanged.Invoke(renameInput.text);
                        settings.RenameConfirmButtonForTest.onClick.Invoke();
                        var renamed = ChatConfigStore.GetMultiTheater(controller.CurrentTheaterId);
                        var renameHistAfter = ChatConfigStore.LoadMultiTheaterFullHistory(controller.CurrentTheaterId);
                        var renameLiveAfter = File.ReadAllText(
                            ChatConfigStore.MultiTheaterLivePath(controller.CurrentTheaterId));
                        var renameBgAfter = MultiBackgroundStore.GetImagePath(controller.CurrentTheaterId);
                        var renameExport = MultiTheaterTransfer.BuildExportJson(renamed.id, out _);
                        var renameParsed = JsonUtility.FromJson<MultiTheaterExportFile>(renameExport);
                        var listTitle = string.Empty;
                        for (var i = 0; i < settings.TheaterRowCountForTest; i++)
                        {
                            if (settings.TheaterRowIdForTest(i) == controller.CurrentTheaterId)
                            {
                                listTitle = settings.TheaterRowTitleForTest(i);
                            }
                        }

                        Check("ui.renameImmediateListTitleBarAndNoSideEffects",
                            !settings.IsRenameDialogOpen && renamed != null
                            && renamed.title == "界面新标题" && renamed.manualTitle
                            && listTitle == "界面新标题"
                            && settings.CurrentTheaterInfoForTest.Contains("界面新标题")
                            && panel.TitleForTest.Contains("界面新标题")
                            && renameParsed != null && renameParsed.title == "界面新标题"
                            && renamed.modelAId == renameBefore.modelAId
                            && renamed.modelBId == renameBefore.modelBId
                            && renamed.personaA.name == renameBefore.personaA.name
                            && renamed.personaB.name == renameBefore.personaB.name
                            && renamed.world == renameBefore.world
                            && Mathf.Abs(renamed.layout.aFraction - renameBefore.layout.aFraction) < 0.0001f
                            && renamed.font.family == renameBefore.font.family
                            && renamed.bgPreset == renameBefore.bgPreset
                            && renameHistAfter.Count == renameHistBefore.Count
                            && renameLiveAfter == renameLiveBefore
                            && renameBgAfter == renameBgBefore
                            && ChatConfigStore.LoadLlm().apiKey == renameKeyBefore,
                            "title=" + (renamed != null ? renamed.title : "-") + " list=" + listTitle
                            + " panel=" + panel.TitleForTest);

                        var retryRow = -1;
                        for (var i = 0; i < settings.TheaterRowCountForTest; i++)
                        {
                            if (settings.TheaterRowIdForTest(i) == controller.CurrentTheaterId) retryRow = i;
                        }

                        var retryButton = retryRow >= 0 ? settings.TheaterRowRenameButtonForTest(retryRow) : null;
                        if (retryButton != null) retryButton.onClick.Invoke();
                        var failInput = settings.RenameInputForTest;
                        failInput.text = "保存失败标题";
                        failInput.onValueChanged.Invoke("保存失败标题");
                        ChatConfigStore.TestFailStep = step => step == "writeTmp";
                        settings.RenameConfirmButtonForTest.onClick.Invoke();
                        var failedOpen = settings.IsRenameDialogOpen
                            && settings.RenameErrorForTest.Contains("保存")
                            && ChatConfigStore.GetMultiTheater(controller.CurrentTheaterId).title == "界面新标题";
                        ChatConfigStore.TestFailStep = null;
                        settings.RenameConfirmButtonForTest.onClick.Invoke();
                        var retriedOk = !settings.IsRenameDialogOpen
                            && ChatConfigStore.GetMultiTheater(controller.CurrentTheaterId).title == "保存失败标题";
                        Check("ui.renameSaveFailureReadableThenRetry", failedOpen && retriedOk,
                            "failedOpen=" + failedOpen + " retried=" + retriedOk);
                    }

                    settings.Close();
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                MultiTheaterSession.ResetRuntimeForTest();
                PetModeGuard.Exit(PetModeGuardKind.None);
            }
        }
    }

    internal sealed class ModelsMockServer : IDisposable
    {
        private readonly TcpListener _listener;
        private readonly Thread _thread;
        private readonly object _lock = new object();
        private volatile bool _stop;
        private int _requestCount;
        private string _lastAuthorization = string.Empty;

        public ModelsMockServer()
        {
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            var port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            BaseUrl = "http://127.0.0.1:" + port + "/v1";
            _thread = new Thread(AcceptLoop) { IsBackground = true };
            _thread.Start();
        }

        public string BaseUrl { get; private set; }
        public int RequestCount { get { lock (_lock) return _requestCount; } }
        public string LastAuthorization { get { lock (_lock) return _lastAuthorization; } }

        private void AcceptLoop()
        {
            while (!_stop)
            {
                try
                {
                    var client = _listener.AcceptTcpClient();
                    ThreadPool.QueueUserWorkItem(_ => Handle(client));
                }
                catch (Exception)
                {
                    if (_stop) return;
                }
            }
        }

        private void Handle(TcpClient client)
        {
            try
            {
                using (client)
                using (var stream = client.GetStream())
                {
                    var buffer = new byte[4096];
                    var sb = new StringBuilder();
                    while (sb.ToString().IndexOf("\r\n\r\n", StringComparison.Ordinal) < 0)
                    {
                        var n = stream.Read(buffer, 0, buffer.Length);
                        if (n <= 0) return;
                        sb.Append(Encoding.ASCII.GetString(buffer, 0, n));
                    }

                    var header = sb.ToString();
                    var auth = string.Empty;
                    var lines = header.Split(new[] { "\r\n" }, StringSplitOptions.None);
                    for (var i = 1; i < lines.Length; i++)
                    {
                        if (lines[i].StartsWith("Authorization:", StringComparison.OrdinalIgnoreCase))
                        {
                            auth = lines[i].Substring("Authorization:".Length).Trim();
                            break;
                        }
                    }

                    lock (_lock)
                    {
                        _requestCount++;
                        _lastAuthorization = auth;
                    }

                    var body = "{\"data\":[{\"id\":\"mask-model-a\"}]}";
                    var bytes = Encoding.UTF8.GetBytes(body);
                    var response = "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: "
                        + bytes.Length + "\r\nConnection: close\r\n\r\n";
                    var head = Encoding.ASCII.GetBytes(response);
                    stream.Write(head, 0, head.Length);
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush();
                }
            }
            catch (Exception)
            {
                // 测试客户端取消/断开时忽略该连接
            }
        }

        public void Dispose()
        {
            _stop = true;
            try { _listener.Stop(); } catch (Exception) { }
        }
    }
}
