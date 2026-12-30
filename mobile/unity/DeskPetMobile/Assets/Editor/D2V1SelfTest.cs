using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DeskPet;
using DeskPet.Import;
using UnityEditor;
using UnityEngine;

namespace DeskPet.EditorTools
{
    /// <summary>D-2 V1 多人剧场自检：存储/布局/预算/提示词/调度/历史/导出导入/视线与守卫纯逻辑。</summary>
    public static class D2V1SelfTest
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
            _workDir = Path.Combine(Application.dataPath, "..", "Logs", "ci", "d2-v1-selftest");
            if (Directory.Exists(_workDir)) Directory.Delete(_workDir, true);
            Directory.CreateDirectory(_workDir);
            _report = new Report { startedAt = DateTime.UtcNow.ToString("o") };
            var oldDataRoot = ChatConfigStore.DataRoot;
            try
            {
                SettingsStore.SetFilePathForTest(Path.Combine(_workDir, "settings.json"));
                SettingsStore.ResetToDefaults();
                SettingsStore.Save();
                ChatConfigStore.SetDataRootForTest(Path.Combine(_workDir, "chat"));
                ChatRecordTransfer.ResetTestHooks();
                MultiBudget.ResetForTest();
                MultiTheaterSession.ResetRuntimeForTest();
                PetModeGuard.ClearPendingForTest();
                PetModeGuard.Exit(PetModeGuardKind.None);

                RunStoreCases();
                RunTransferCases();
                RunBudgetAndLayoutCases();
                RunModelGuardCases();
                RunPromptCases();
                RunServiceCases();
                RunControllerTurnGuardCases();
                RunPanelCases();
                RunGuardCases();
            }
            catch (Exception e)
            {
                Check("exception", false, e.GetType().Name + ": " + e.Message + " @ " + e.StackTrace);
            }
            finally
            {
                MultiBudget.ResetForTest();
                MultiTheaterSession.ResetRuntimeForTest();
                ChatRecordTransfer.ResetTestHooks();
                ChatConfigStore.ResetDataRootForTest();
                SettingsStore.ClearFilePathForTest();
                PetModeGuard.ClearPendingForTest();
            }

            _report.finishedAt = DateTime.UtcNow.ToString("o");
            _report.total = _report.passed + _report.failed;
            var json = JsonUtility.ToJson(_report, true);
            var outDir = Path.Combine(Application.dataPath, "..", "Logs", "ci");
            Directory.CreateDirectory(outDir);
            File.WriteAllText(Path.Combine(outDir, "d2-v1-selftest.json"), json);
            Debug.Log("CI_D2V1_SELFTEST_RESULT passed=" + _report.passed + " failed=" + _report.failed
                + " total=" + _report.total);
            if (Application.isBatchMode) EditorApplication.Exit(_report.failed == 0 ? 0 : 1);
        }

        private static void Check(string name, bool ok, string detail)
        {
            _report.cases.Add(new CaseResult { name = name, pass = ok, detail = detail ?? string.Empty });
            if (ok) _report.passed++;
            else _report.failed++;
            Debug.Log("CI_D2V1_CASE " + name + " ok=" + ok + " " + (detail ?? string.Empty));
        }

        // ------------------------------------------------------------------ 存储

        private static void RunStoreCases()
        {
            // 全局默认 + 覆盖 API（不影响单人聊天全局配置）
            ChatConfigStore.SaveLlm(new LlmConfig
            {
                baseUrl = "http://127.0.0.1:9/v1/",
                apiKey = "global-secret-key",
                model = "global-model"
            });
            var global = ChatConfigStore.LoadLlm();
            Check("store.globalApiNormalized", global.baseUrl == "http://127.0.0.1:9/v1" && global.model == "global-model",
                "baseUrl=" + global.baseUrl);
            var fallbackA = ChatConfigStore.ResolveRoleApi("model-a");
            Check("store.roleApiFallbackGlobal", !fallbackA.IsOverride && fallbackA.baseUrl == "http://127.0.0.1:9/v1"
                && fallbackA.apiKey == "global-secret-key" && fallbackA.model == "global-model",
                "override=" + fallbackA.IsOverride);
            ChatConfigStore.SaveRoleApi("model-a", "http://10.0.0.2:8000/v1/", "role-secret-key", "role-model");
            var overrideA = ChatConfigStore.ResolveRoleApi("model-a");
            Check("store.roleApiOverride", overrideA.IsOverride && overrideA.baseUrl == "http://10.0.0.2:8000/v1"
                && overrideA.apiKey == "role-secret-key" && overrideA.model == "role-model",
                "baseUrl=" + overrideA.baseUrl);
            var overrideB = ChatConfigStore.ResolveRoleApi("model-b");
            Check("store.roleApiIndependent", !overrideB.IsOverride && overrideB.apiKey == "global-secret-key",
                "bOverride=" + overrideB.IsOverride);
            ChatConfigStore.SaveRoleApi("model-a", "http://10.0.0.2:8000/v1", "", "role-model");
            var cleared = ChatConfigStore.ResolveRoleApi("model-a");
            Check("store.roleApiKeyClearPersist", cleared.IsOverride && cleared.apiKey.Length == 0,
                "keyLen=" + cleared.apiKey.Length);
            // 单人配置保存不丢独立 API 字段
            var cfgA = ChatConfigStore.LoadModelConfig("model-a");
            cfgA.persona.name = "阿A";
            cfgA.persona.desc = "温柔";
            cfgA.persona.style = "慢";
            cfgA.persona.greeting = "你好呀";
            ChatConfigStore.SaveModelConfig(cfgA);
            var cfgA2 = ChatConfigStore.LoadModelConfig("model-a");
            Check("store.modelConfigPreservesRoleApi",
                cfgA2.apiBaseUrl == "http://10.0.0.2:8000/v1" && cfgA2.apiModel == "role-model"
                && cfgA2.persona.name == "阿A" && cfgA2.persona.greeting == "你好呀",
                "baseUrl=" + cfgA2.apiBaseUrl);
            var cfgB = ChatConfigStore.LoadModelConfig("model-b");
            cfgB.persona.name = "小B";
            ChatConfigStore.SaveModelConfig(cfgB);

            // 剧场设置（on 不持久化）
            var settingsDefault = ChatConfigStore.LoadMultiSettings();
            Check("store.multiSettingsDefaults",
                settingsDefault.mode == "random" && settingsDefault.exprControl && settingsDefault.physicsEnabled
                && settingsDefault.multiQuality == 0 && settingsDefault.lastBModelId.Length == 0,
                "mode=" + settingsDefault.mode + " expr=" + settingsDefault.exprControl
                + " physics=" + settingsDefault.physicsEnabled + " q=" + settingsDefault.multiQuality);
            ChatConfigStore.SaveMultiSettings(new MultiSettings
            {
                mode = "director",
                exprControl = false,
                world = "雨夜小镇",
                lastBModelId = "model-b",
                multiQuality = 1,
                physicsEnabled = false
            });
            var settingsLoaded = ChatConfigStore.LoadMultiSettings();
            var settingsJson = File.ReadAllText(ChatConfigStore.MultiSettingsPath);
            Check("store.multiSettingsRoundtrip",
                settingsLoaded.mode == "director" && !settingsLoaded.exprControl && !settingsLoaded.physicsEnabled
                && settingsLoaded.world == "雨夜小镇" && settingsLoaded.lastBModelId == "model-b"
                && settingsLoaded.multiQuality == 1,
                "mode=" + settingsLoaded.mode + " world=" + settingsLoaded.world);
            Check("store.multiOnNotPersisted",
                settingsJson.IndexOf("\"on\"", StringComparison.Ordinal) < 0
                && !settingsJson.Contains("multiStory.on"),
                "jsonLen=" + settingsJson.Length);
            ChatConfigStore.SaveMultiSettings(new MultiSettings { mode = "bogus", exprControl = true, world = "" });
            Check("store.multiModeNormalized", ChatConfigStore.LoadMultiSettings().mode == "random", "mode=random");
            // 旧文件缺字段默认值
            File.WriteAllText(ChatConfigStore.MultiSettingsPath, "{}", new UTF8Encoding(false));
            var legacy = ChatConfigStore.LoadMultiSettings();
            Check("store.multiSettingsLegacyDefaults",
                legacy.mode == "random" && legacy.exprControl && legacy.physicsEnabled && legacy.multiQuality == 0,
                "mode=" + legacy.mode + " expr=" + legacy.exprControl);

            // 布局：默认 0.27/0.73，按 B 隔离，越界钳制
            var layoutB = ChatConfigStore.LoadMultiLayout("model-b");
            Check("store.layoutDefaults", Mathf.Abs(layoutB.aFraction - MultiLayoutMath.LeftAnchor) < 0.001f
                && Mathf.Abs(layoutB.bFraction - MultiLayoutMath.RightAnchor) < 0.001f
                && Mathf.Abs(layoutB.aOffsetY - MultiLayoutMath.DefaultCenterY) < 0.001f
                && Mathf.Abs(layoutB.bOffsetY - MultiLayoutMath.DefaultCenterY) < 0.001f
                && Mathf.Abs(layoutB.scaleA - 1f) < 0.001f && Mathf.Abs(layoutB.scaleB - 1f) < 0.001f,
                "a=" + layoutB.aFraction + " b=" + layoutB.bFraction + " centerA=" + layoutB.aOffsetY
                + " scaleA=" + layoutB.scaleA + " scaleB=" + layoutB.scaleB);
            layoutB.aFraction = 0.4f;
            layoutB.bFraction = 0.8f;
            layoutB.aOffsetY = 9f;
            layoutB.bOffsetY = -9f;
            layoutB.scaleA = 12f;
            layoutB.scaleB = 12f;
            ChatConfigStore.SaveMultiLayout(layoutB);
            var layoutB2 = ChatConfigStore.LoadMultiLayout("model-b");
            var layoutC = ChatConfigStore.LoadMultiLayout("model-c");
            Check("store.layoutClamped", Mathf.Abs(layoutB2.aFraction - 0.4f) < 0.001f
                && Mathf.Abs(layoutB2.aOffsetY - MultiLayoutMath.MaxCenterY) < 0.001f
                && Mathf.Abs(layoutB2.bOffsetY - MultiLayoutMath.MinCenterY) < 0.001f
                && Mathf.Abs(layoutB2.scaleA - MultiLayoutMath.MaxScaleA) < 0.001f
                && Mathf.Abs(layoutB2.scaleB - MultiLayoutMath.MaxScaleB) < 0.001f,
                "aY=" + layoutB2.aOffsetY + " bY=" + layoutB2.bOffsetY
                + " scaleA=" + layoutB2.scaleA + " scaleB=" + layoutB2.scaleB);
            // 旧版布局文件（version1：无 scaleA、Y 为相对偏移）迁移：scaleA=1，Y=默认中心+旧偏移
            File.WriteAllText(ChatConfigStore.MultiLayoutPath("model-legacy"),
                "{\"version\":1,\"bModelId\":\"model-legacy\",\"aFraction\":0.27,\"bFraction\":0.73,\"aOffsetY\":0.04,\"bOffsetY\":-0.04,\"scaleB\":1.1}",
                new UTF8Encoding(false));
            var legacyLayout = ChatConfigStore.LoadMultiLayout("model-legacy");
            Check("store.layoutLegacyMigrates", Mathf.Abs(legacyLayout.scaleA - 1f) < 0.001f
                && Mathf.Abs(legacyLayout.scaleB - 1.1f) < 0.001f
                && Mathf.Abs(legacyLayout.aOffsetY - (MultiLayoutMath.DefaultCenterY + 0.04f)) < 0.001f
                && Mathf.Abs(legacyLayout.bOffsetY - (MultiLayoutMath.DefaultCenterY - 0.04f)) < 0.001f,
                "scaleA=" + legacyLayout.scaleA + " scaleB=" + legacyLayout.scaleB
                + " aY=" + legacyLayout.aOffsetY + " bY=" + legacyLayout.bOffsetY);
            Check("store.layoutPerBIsolated", Mathf.Abs(layoutC.aFraction - MultiLayoutMath.LeftAnchor) < 0.001f
                && Mathf.Abs(layoutC.bFraction - MultiLayoutMath.RightAnchor) < 0.001f
                && Mathf.Abs(layoutC.aOffsetY - MultiLayoutMath.DefaultCenterY) < 0.001f,
                "cA=" + layoutC.aFraction + " cB=" + layoutC.bFraction + " cY=" + layoutC.aOffsetY);

            // 历史 live 200 + 归档
            var many = new List<MultiMessage>();
            for (var i = 0; i < 230; i++)
            {
                many.Add(new MultiMessage(i % 3 == 0 ? "user" : (i % 3 == 1 ? "A" : "B"), "m" + i));
            }

            var saved = ChatConfigStore.TrySaveMultiHistory("model-a", "model-b", many);
            var live = ChatConfigStore.LoadMultiHistory("model-a", "model-b");
            var archive = ChatConfigStore.LoadMultiArchive("model-a", "model-b");
            var full = ChatConfigStore.LoadMultiFullHistory("model-a", "model-b");
            Check("store.historyLive200Archive",
                saved && live.Count == 200 && archive.Count == 30 && full.Count == 230
                && full[0].content == "m0" && live[0].content == "m30" && live[live.Count - 1].content == "m229",
                "live=" + live.Count + " arch=" + archive.Count + " full=" + full.Count);
            Check("store.historyPairIsolated",
                ChatConfigStore.LoadMultiHistory("model-a", "model-c").Count == 0,
                "otherPair=0");
            var appended = new List<MultiMessage>(ChatConfigStore.LoadMultiHistory("model-a", "model-b"));
            appended.Add(new MultiMessage("user", "new1"));
            ChatConfigStore.TrySaveMultiHistory("model-a", "model-b", appended);
            var full2 = ChatConfigStore.LoadMultiFullHistory("model-a", "model-b");
            Check("store.historyAppendArchive",
                full2.Count == 231 && full2[full2.Count - 1].content == "new1"
                && ChatConfigStore.LoadMultiHistory("model-a", "model-b").Count == 200
                && ChatConfigStore.LoadMultiArchive("model-a", "model-b").Count == 31,
                "full=" + full2.Count);
            Check("store.historyClear",
                ChatConfigStore.ClearMultiHistory("model-a", "model-b")
                && ChatConfigStore.LoadMultiHistory("model-a", "model-b").Count == 0
                && ChatConfigStore.LoadMultiArchive("model-a", "model-b").Count == 0,
                "cleared=True");
            Check("store.historyClearKeepsConfig",
                ChatConfigStore.LoadModelConfig("model-a").persona.name == "阿A",
                "name=" + ChatConfigStore.LoadModelConfig("model-a").persona.name);
        }

        // ------------------------------------------------------------------ 导出/导入

        private static void RunTransferCases()
        {
            var msgs = new List<MultiMessage>
            {
                new MultiMessage("user", "你好"),
                new MultiMessage("A", "嗨〔脸红〕"),
                new MultiMessage("B", "……")
            };
            ChatConfigStore.TrySaveMultiHistory("pair-a", "pair-b", msgs);
            var json = MultiRecordTransfer.BuildExportJson("pair-a", "pair-b", "阿A", "小B");
            Check("transfer.exportFields",
                json.Contains("\"modelAId\": \"pair-a\"") && json.Contains("\"modelBId\": \"pair-b\"")
                && json.Contains("阿A") && json.Contains("小B") && json.Contains("messages"),
                "len=" + json.Length);
            Check("transfer.exportNoSecrets",
                json.IndexOf("role-secret-key", StringComparison.Ordinal) < 0
                && json.IndexOf("global-secret-key", StringComparison.Ordinal) < 0
                && json.IndexOf("apiKey", StringComparison.OrdinalIgnoreCase) < 0,
                "secrets=0");
            var audit = MultiRecordTransfer.AuditImport(json, "pair-a", "pair-b");
            Check("transfer.auditOk", audit.Status == MultiImportStatus.Ok && audit.Messages.Count == 3
                && audit.Messages[1].who == "A" && audit.Messages[1].content == "嗨〔脸红〕",
                "status=" + audit.Status + " count=" + audit.Messages.Count);
            var mismatch = MultiRecordTransfer.AuditImport(json, "pair-a", "pair-c");
            Check("transfer.auditPairMismatch",
                mismatch.Status == MultiImportStatus.ModelMismatch && mismatch.Error.Contains("当前角色对"),
                "status=" + mismatch.Status);
            var before = ChatConfigStore.LoadMultiHistory("pair-a", "pair-b").Count;
            var applyMismatch = MultiRecordTransfer.ApplyImport("pair-a", "pair-c", audit);
            Check("transfer.mismatchDoesNotModify",
                !applyMismatch && ChatConfigStore.LoadMultiHistory("pair-a", "pair-b").Count == before
                && ChatConfigStore.LoadMultiHistory("pair-a", "pair-c").Count == 0,
                "unchanged=True");
            Check("transfer.auditEmptyInvalid",
                MultiRecordTransfer.AuditImport("", "pair-a", "pair-b").Status == MultiImportStatus.Invalid,
                "empty=Invalid");
            Check("transfer.auditBadJson",
                MultiRecordTransfer.AuditImport("{bad", "pair-a", "pair-b").Status == MultiImportStatus.Invalid,
                "bad=Invalid");
            Check("transfer.auditBadWho",
                MultiRecordTransfer.AuditImport("{\"version\":1,\"modelAId\":\"pair-a\",\"modelBId\":\"pair-b\",\"messages\":[{\"who\":\"C\",\"content\":\"x\"}]}", "pair-a", "pair-b").Status == MultiImportStatus.Invalid,
                "whoC=Invalid");
            Check("transfer.auditTooLarge",
                MultiRecordTransfer.AuditImport(new string('x', ChatConfigStore.MaxImportBytes + 10), "pair-a", "pair-b").Status == MultiImportStatus.TooLarge,
                "tooLarge");
            var replaceMsgs = new List<MultiMessage> { new MultiMessage("user", "replace") };
            var replaceHistory = new List<MultiMessage>();
            for (var i = 0; i < 205; i++) replaceHistory.Add(new MultiMessage("A", "r" + i));
            var replaceAudit = new MultiImportAudit
            {
                Status = MultiImportStatus.Ok,
                ModelAId = "pair-a",
                ModelBId = "pair-b"
            };
            replaceAudit.Messages.AddRange(replaceHistory);
            var applied = MultiRecordTransfer.ApplyImport("pair-a", "pair-b", replaceAudit);
            var afterReplace = ChatConfigStore.LoadMultiFullHistory("pair-a", "pair-b");
            Check("transfer.applyReplaceSplitsArchive",
                applied && afterReplace.Count == 205 && afterReplace[0].content == "r0"
                && ChatConfigStore.LoadMultiHistory("pair-a", "pair-b").Count == 200
                && ChatConfigStore.LoadMultiArchive("pair-a", "pair-b").Count == 5,
                "full=" + afterReplace.Count);
            var mismatchApply = MultiRecordTransfer.ApplyImport("pair-a", "pair-c", audit);
            Check("transfer.applyRejectsMismatch", !mismatchApply, "rejected=True");
        }

        // ------------------------------------------------------------------ 预算 / 布局 / 守卫

        private static void RunBudgetAndLayoutCases()
        {
            MultiBudget.ResetForTest();
            Check("budget.low1024", MultiBudget.ResolveBudget(0, 12000) == 1024, "low=1024");
            Check("budget.mid2048", MultiBudget.ResolveBudget(1, 12000) == 2048, "mid=2048");
            Check("budget.dualHighCapped2048On12gb", MultiBudget.ResolveBudget(2, 12000) == 2048,
                "dualHigh=2048 cap=" + MultiBudget.DualModelHighCap);
            Check("budget.dualHigh2048On9gb", MultiBudget.ResolveBudget(2, 9000) == 2048, "9gb=2048");
            Check("budget.8gbForcesLow", MultiBudget.ResolveBudget(1, 7400) == 1024
                && MultiBudget.ResolveBudget(2, 8191) == 1024
                && MultiBudget.ResolveBudget(2, 7000) == 1024, "8gb=1024");
            Check("budget.singleModelHigh4096On12gb", RuntimeModelLoader.BudgetFor(2, 12000) == 4096
                && RuntimeModelLoader.BudgetFor(2, 10240) == 4096
                && RuntimeModelLoader.BudgetFor(2, 10176) == 2048
                && MultiBudget.SingleModelHighBudget == 4096
                && MultiBudget.DualModelHighCap == 2048,
                "singleHigh=" + RuntimeModelLoader.BudgetFor(2, 12000) + " dualCap=" + MultiBudget.DualModelHighCap);
            MultiBudget.Activate(2, 12000);
            Check("budget.activeDualHighCapped2048", MultiBudget.Active && MultiBudget.Budget == 2048
                && RuntimeModelLoader.GetTextureBudget() == 2048
                && SecondModelHost.EffectiveTextureBudget(2, 12000) == 2048,
                "loader=" + RuntimeModelLoader.GetTextureBudget());
            MultiBudget.Activate(2, 9000);
            Check("budget.activeDualHigh2048On9gb", MultiBudget.Budget == 2048
                && RuntimeModelLoader.GetTextureBudget() == 2048
                && SecondModelHost.EffectiveTextureBudget(2, 9000) == 2048,
                "loader=" + RuntimeModelLoader.GetTextureBudget());
            MultiBudget.Activate(1, 7500);
            Check("budget.activeLowMemLocksLow", MultiBudget.Budget == 1024
                && RuntimeModelLoader.GetTextureBudget() == 1024
                && SecondModelHost.EffectiveTextureBudget(1, 7500) == 1024,
                "loader=" + RuntimeModelLoader.GetTextureBudget());
            MultiBudget.Deactivate();
            Check("budget.deactivateRestores", !MultiBudget.Active, "inactive");
            var prevQuality = SettingsStore.Current.quality;
            SettingsStore.Current.quality = 2;
            Check("budget.singleModeLoaderUnchanged4096", RuntimeModelLoader.GetTextureBudget() == 4096
                && SecondModelHost.EffectiveTextureBudget(2, 12000) == 2048,
                "singleLoader=" + RuntimeModelLoader.GetTextureBudget()
                + " bCap=" + SecondModelHost.EffectiveTextureBudget(2, 12000));
            SettingsStore.Current.quality = prevQuality;

            // 左/中/右站位与冲突对换
            Check("layout.anchors", Mathf.Abs(MultiLayoutMath.FractionForSlot(0) - MultiLayoutMath.LeftAnchor) < 0.001f
                && Mathf.Abs(MultiLayoutMath.FractionForSlot(1) - MultiLayoutMath.CenterAnchor) < 0.001f
                && Mathf.Abs(MultiLayoutMath.FractionForSlot(2) - MultiLayoutMath.RightAnchor) < 0.001f
                && MultiLayoutMath.LeftAnchor <= 0.16f && MultiLayoutMath.RightAnchor >= 0.84f,
                "left=" + MultiLayoutMath.LeftAnchor + " center=0.50 right=" + MultiLayoutMath.RightAnchor);
            var move = new MultiLayout { aFraction = MultiLayoutMath.LeftAnchor, bFraction = MultiLayoutMath.RightAnchor };
            bool swapped;
            MultiLayoutMath.ApplySlotMove(move, 1, 0, out swapped);
            Check("layout.moveBLeftSwapsA", swapped
                && Mathf.Abs(move.bFraction - MultiLayoutMath.LeftAnchor) < 0.001f
                && Mathf.Abs(move.aFraction - MultiLayoutMath.RightAnchor) < 0.001f,
                "swapped=" + swapped + " a=" + move.aFraction + " b=" + move.bFraction);
            move = new MultiLayout { aFraction = 0.50f, bFraction = MultiLayoutMath.RightAnchor };
            MultiLayoutMath.ApplySlotMove(move, 1, 0, out swapped);
            Check("layout.moveBLeftNoSwapWhenAInCenter", !swapped
                && Mathf.Abs(move.bFraction - MultiLayoutMath.LeftAnchor) < 0.001f
                && Mathf.Abs(move.aFraction - 0.50f) < 0.001f,
                "swapped=" + swapped + " a=" + move.aFraction + " b=" + move.bFraction);
            move = new MultiLayout { aFraction = MultiLayoutMath.LeftAnchor, bFraction = MultiLayoutMath.RightAnchor };
            MultiLayoutMath.ApplySlotMove(move, 0, 2, out swapped);
            Check("layout.moveARightSwapsB", swapped
                && Mathf.Abs(move.aFraction - MultiLayoutMath.RightAnchor) < 0.001f
                && Mathf.Abs(move.bFraction - MultiLayoutMath.LeftAnchor) < 0.001f,
                "swapped=" + swapped + " a=" + move.aFraction + " b=" + move.bFraction);
            move = new MultiLayout { aFraction = 0.27f, bFraction = MultiLayoutMath.RightAnchor };
            MultiLayoutMath.ApplySlotMove(move, 0, 0, out swapped);
            Check("layout.moveALeftReachesScreenLeft", !swapped
                && Mathf.Abs(move.aFraction - MultiLayoutMath.LeftAnchor) < 0.001f
                && Mathf.Abs(move.bFraction - MultiLayoutMath.RightAnchor) < 0.001f,
                "swapped=" + swapped + " a=" + move.aFraction);
            // 自由移动后点左：另一角色不在左锚点 -> 不交换，选中角色仍到屏幕左锚点
            move = new MultiLayout { aFraction = 0.35f, bFraction = MultiLayoutMath.RightAnchor };
            MultiLayoutMath.ApplySlotMove(move, 1, 0, out swapped);
            Check("layout.freeMovedAThenBLeftStillGoesLeft", !swapped
                && Mathf.Abs(move.bFraction - MultiLayoutMath.LeftAnchor) < 0.001f
                && Mathf.Abs(move.aFraction - 0.35f) < 0.001f,
                "swapped=" + swapped + " a=" + move.aFraction + " b=" + move.bFraction);

            foreach (var res in new[] { "1200x2664", "1080x1920" })
            {
                var parts = res.Split('x');
                var shortSide = float.Parse(parts[0]);
                var longSide = float.Parse(parts[1]);
                var viewportAspect = longSide / shortSide;
                var aspectA = 0.45f;
                var aspectB = 0.85f;
                Rect vpA;
                Rect vpB;
                MultiLayoutMath.ComputeRoleRect(MultiLayoutMath.LeftAnchor, MultiLayoutMath.DefaultCenterY, 1f, aspectA, viewportAspect, 0.085f, 0.48f, out vpA);
                MultiLayoutMath.ComputeRoleRect(MultiLayoutMath.RightAnchor, MultiLayoutMath.DefaultCenterY, 1f, aspectB, viewportAspect, 0.085f, 0.48f, out vpB);
                var defaultOk = MultiLayoutMath.IsOnScreen(vpA) && MultiLayoutMath.IsOnScreen(vpB)
                    && !vpA.Overlaps(vpB) && vpA.yMin >= 0.48f && vpA.yMax <= 0.915f
                    && vpB.yMin >= 0.48f && vpB.yMax <= 0.915f && vpA.xMax < vpB.xMin;
                Check("layout.freeDefault." + res, defaultOk, "vpA=" + vpA + " vpB=" + vpB);
                // 上移/下移只改 Y 不改 X（防回归）
                Rect vpUp;
                MultiLayoutMath.ComputeRoleRect(0.3f, MultiLayoutMath.DefaultCenterY + 0.05f, 1f, aspectA, viewportAspect, 0.085f, 0.48f, out vpUp);
                Rect vpBase;
                MultiLayoutMath.ComputeRoleRect(0.3f, MultiLayoutMath.DefaultCenterY, 1f, aspectA, viewportAspect, 0.085f, 0.48f, out vpBase);
                Check("layout.verticalOnlyMovesY." + res,
                    Mathf.Abs(vpUp.xMin - vpBase.xMin) < 0.0001f && Mathf.Abs(vpUp.xMax - vpBase.xMax) < 0.0001f
                    && Mathf.Abs(vpUp.yMin - (vpBase.yMin + 0.05f)) < 0.001f,
                    "base=" + vpBase + " up=" + vpUp);
                // 缩放范围 0.20x~9.00x：倍数实际改变高度
                Rect vpSmall;
                Rect vpMid;
                Rect vpBig;
                MultiLayoutMath.ComputeRoleRect(MultiLayoutMath.RightAnchor, MultiLayoutMath.DefaultCenterY, 0.2f, aspectB, viewportAspect, 0.085f, 0.48f, out vpSmall);
                MultiLayoutMath.ComputeRoleRect(MultiLayoutMath.RightAnchor, MultiLayoutMath.DefaultCenterY, 1.0f, aspectB, viewportAspect, 0.085f, 0.48f, out vpMid);
                MultiLayoutMath.ComputeRoleRect(MultiLayoutMath.RightAnchor, MultiLayoutMath.DefaultCenterY, 9.0f, aspectB, viewportAspect, 0.085f, 0.48f, out vpBig);
                Check("layout.scaleRange." + res,
                    Mathf.Abs(vpBig.height / vpMid.height - 9f) < 0.02f
                    && Mathf.Abs(vpMid.height / vpSmall.height - 5f) < 0.05f
                    && vpBig.height > vpMid.height * 8.9f
                    && Mathf.Abs(MultiLayoutMath.MaxScaleA - 9f) < 0.001f
                    && Mathf.Abs(MultiLayoutMath.MaxScaleB - 9f) < 0.001f,
                    "small=" + vpSmall.height.ToString("F3") + " mid=" + vpMid.height.ToString("F3")
                    + " big=" + vpBig.height.ToString("F3") + " max=" + MultiLayoutMath.MaxScaleA);
                // 9x 放大后可拖到任意位置（中心=0.3/0.9），只要求部分可见
                Rect vpFree;
                MultiLayoutMath.ComputeRoleRect(0.3f, 0.9f, 9.0f, aspectB, viewportAspect, 0.085f, 0.48f, out vpFree);
                var screenRect = new Rect(0f, 0f, 1f, 1f);
                Check("layout.zoomPanVisible." + res,
                    vpFree.Overlaps(screenRect) && Mathf.Abs(vpFree.center.x - 0.3f) < 0.001f
                    && Mathf.Abs(vpFree.center.y - 0.9f) < 0.001f,
                    "vp=" + vpFree);
            }

            // 交互守卫：进入剧场关闭 auto/idle，退出恢复
            var st = SettingsStore.Current;
            st.autoMode = true;
            st.idleActionsEnabled = true;
            var entered = PetModeGuard.Enter(PetModeGuardKind.Multi);
            var during = SettingsStore.Current;
            Check("guard.enterMultiDisablesAutoIdle",
                entered && !during.autoMode && !during.idleActionsEnabled
                && PetModeGuard.ActiveKind == PetModeGuardKind.Multi,
                "auto=" + during.autoMode + " idle=" + during.idleActionsEnabled);
            var exited = PetModeGuard.Exit(PetModeGuardKind.Multi);
            Check("guard.exitMultiRestoresAutoIdle",
                exited && SettingsStore.Current.autoMode && SettingsStore.Current.idleActionsEnabled,
                "auto=" + SettingsStore.Current.autoMode + " idle=" + SettingsStore.Current.idleActionsEnabled);
            var sourceHost = File.Exists("Assets/Scripts/SecondModelHost.cs")
                ? File.ReadAllText("Assets/Scripts/SecondModelHost.cs") : string.Empty;
            var sourceDev = File.Exists("Assets/Scripts/Dev/DualModelSpike.cs")
                ? File.ReadAllText("Assets/Scripts/Dev/DualModelSpike.cs") : string.Empty;
            Check("guard.releaseCompilesSecondHost",
                sourceHost.Length > 0 && !sourceHost.TrimStart().StartsWith("#if")
                && sourceHost.Contains("MultiBudget") && sourceDev.TrimStart().StartsWith("#if UNITY_EDITOR || DEVELOPMENT_BUILD"),
                "hostNoDevGuard=True");
        }

        // ------------------------------------------------------------------ Prompt

        private static void RunPromptCases()
        {
            var persona = new ChatPersona { name = "阿A", desc = "温柔姐姐", style = "轻声细语" };
            var system = MultiPromptBuilder.BuildSystemPrompt(new MultiPromptContext
            {
                ModelId = "model-a",
                FallbackName = "阿A",
                OtherName = "小B",
                Persona = persona,
                World = "雨夜小镇",
                ExprControl = true,
                ExpressionNames = new[] { "伞关闭", "脸红" },
                ActionNames = new[] { "挥手" },
                Presets = new List<CustomPreset>
                {
                    new CustomPreset { modelId = "model-a", name = "打招呼" },
                    new CustomPreset { modelId = "model-b", name = "别人的预设" }
                }
            });
            Check("prompt.systemTemplate",
                system.StartsWith("【世界设定】雨夜小镇\n你是\"阿A\"。温柔姐姐\n你正在和用户以及另一名角色\"小B\"一起聊天（多人剧情）。\n说话风格：轻声细语\n")
                && system.Contains("1. 用中文，日常口语")
                && system.Contains("伞关闭")
                && system.Contains("可以用〔动作〕表达情绪，只能从这些里选：伞关闭、脸红、挥手。")
                && system.Contains("也可以用〔预设:名字〕播放预设，只能从这些里选：打招呼。")
                && !system.Contains("别人的预设")
                && system.Contains("3. 其它角色说话时你可以回应她"),
                "len=" + system.Length);
            var silent = MultiPromptBuilder.BuildSystemPrompt(new MultiPromptContext
            {
                FallbackName = "阿A",
                OtherName = "小B",
                Persona = new ChatPersona(),
                ExprControl = false,
                ExpressionNames = new[] { "脸红" }
            });
            Check("prompt.exprOffSilentRule", silent.Contains("不要写〔动作〕，只说话。")
                && !silent.Contains("脸红"), "silent=True");

            var history = new List<MultiMessage>();
            for (var i = 0; i < 65; i++)
            {
                history.Add(new MultiMessage(i % 3 == 0 ? "user" : (i % 3 == 1 ? "A" : "B"), "x" + i));
            }

            var msgsA = MultiPromptBuilder.BuildPerspectiveMessages("A", "SYS", history, "阿A", "小B");
            var last = msgsA[msgsA.Count - 1];
            var okA = msgsA.Count == 61 && msgsA[0].role == "system" && msgsA[0].content == "SYS"
                && last.role == "assistant" && last.content == "x64";
            var foundUser = false;
            var foundOther = false;
            for (var i = 1; i < msgsA.Count; i++)
            {
                if (msgsA[i].content == "用户：x63" && msgsA[i].role == "user") foundUser = true;
                if (msgsA[i].content == "【小B】：x62" && msgsA[i].role == "user") foundOther = true;
            }

            var msgsB = MultiPromptBuilder.BuildPerspectiveMessages("B", "SYS", history, "阿A", "小B");
            var foundForB = false;
            for (var i = 1; i < msgsB.Count; i++)
            {
                if (msgsB[i].content == "【阿A】：x64" && msgsB[i].role == "user") foundForB = true;
            }

            Check("prompt.perspectiveA", okA && foundUser && foundOther,
                "count=" + msgsA.Count + " user=" + foundUser + " other=" + foundOther);
            Check("prompt.perspectiveB", foundForB, "otherA=" + foundForB);

            Check("prompt.mentionExplicitB@OverridesAInBody",
                MultiPromptBuilder.ResolveMention("@小B 阿A 你好", "阿A", "小B") == "B", "b");
            Check("prompt.mentionExplicitA", MultiPromptBuilder.ResolveMention("/阿A 在吗", "阿A", "小B") == "A", "a");
            Check("prompt.mentionEarliestExplicit",
                MultiPromptBuilder.ResolveMention("@小B 然后 @阿A", "阿A", "小B") == "B", "earliestB");
            Check("prompt.mentionBodyNameAFirst",
                MultiPromptBuilder.ResolveMention("小B 和 阿A 都在", "阿A", "小B") == "A", "bodyAFirst");
            Check("prompt.mentionNone", MultiPromptBuilder.ResolveMention("大家好", "阿A", "小B") == "", "none");
            Check("prompt.directorParse",
                MultiPromptBuilder.ResolveDirectorChoice("B", true) == "B"
                && MultiPromptBuilder.ResolveDirectorChoice("A", false) == "A"
                && MultiPromptBuilder.ResolveDirectorChoice("AB", true) == "A"
                && MultiPromptBuilder.ResolveDirectorChoice("AB", false) == "B"
                && MultiPromptBuilder.ResolveDirectorChoice("C", true) == "A",
                "directorParse");
            Check("prompt.mentionsName",
                MultiPromptBuilder.MentionsName("小B 你好", "小B")
                && !MultiPromptBuilder.MentionsName("小B 你好", "阿A")
                && !MultiPromptBuilder.MentionsName("x", ""),
                "mentions");
        }

        // ------------------------------------------------------------------ 调度/服务

        private static MultiSendContext MakeContext(string mode = "random")
        {
            return new MultiSendContext
            {
                ModelAId = "model-a",
                ModelBId = "model-b",
                NameA = "阿A",
                NameB = "小B",
                World = "雨夜",
                Mode = mode,
                ExprControl = true,
                ExpressionNamesA = new[] { "伞关闭", "脸红" },
                ActionNamesA = new[] { "挥手" },
                ExpressionNamesB = new[] { "哭" },
                ActionNamesB = new string[0],
                Presets = new List<CustomPreset>(),
                MouthRateA = 5f,
                MouthRateB = 5f
            };
        }

        private static string ResetForService()
        {
            ChatConfigStore.SaveLlm(new LlmConfig
            {
                baseUrl = "http://127.0.0.1:9/v1",
                apiKey = "global-secret-key",
                model = "global-model"
            });
            ChatConfigStore.SaveRoleApi("model-a", "", "", "");
            ChatConfigStore.SaveRoleApi("model-b", "", "", "");
            var pa = ChatConfigStore.LoadModelConfig("model-a");
            pa.persona = new ChatPersona { name = "阿A", desc = "温柔", style = "轻声" };
            ChatConfigStore.SaveModelConfig(pa);
            var pb = ChatConfigStore.LoadModelConfig("model-b");
            pb.persona = new ChatPersona { name = "小B" };
            ChatConfigStore.SaveModelConfig(pb);
            ChatConfigStore.ClearMultiHistory("model-a", "model-b");
            ChatConfigStore.ClearMultiHistory("model-a", "model-b2");
            return "ok";
        }

        private static MultiTurnResult RunUntilDone(MultiChatService service, MultiTurnStart start,
            Func<bool> stillActive = null, Action<MultiReplyItem> onReply = null, int timeoutMs = 5000)
        {
            var task = service.RunTurnAsync(start, stillActive ?? (() => true),
                default(CancellationToken), onReply);
            if (!task.Wait(timeoutMs)) throw new TimeoutException("multi turn timeout");
            return task.Result;
        }

        private static void RunServiceCases()
        {
            ResetForService();
            var service = new MultiChatService((url, key, model, msgs, token) =>
                Task.FromResult(LlmChatResult.Success("好")));
            service.RandomPickA = () => false;

            // 点名
            var start = service.StartTurn("@小B 你好", MakeContext());
            var r = RunUntilDone(service, start);
            Check("service.mentionOnlyB", start.Accepted && r.Status == ChatSendStatus.Ok
                && r.Replies.Count == 1 && r.Replies[0].Role == "B",
                "replies=" + r.Replies.Count + " role=" + (r.Replies.Count > 0 ? r.Replies[0].Role : "-"));

            // random
            service.RandomPickA = () => false;
            start = service.StartTurn("随便聊", MakeContext("random"));
            r = RunUntilDone(service, start);
            Check("service.randomPicksB", r.Replies.Count == 1 && r.Replies[0].Role == "B", "role=B");

            // round：普通 A、B 各一次
            var calls = new List<string>();
            service = new MultiChatService((url, key, model, msgs, token) =>
            {
                var sys = msgs[0].content;
                var role = sys.Contains("你是\"阿A\"") ? "A" : "B";
                calls.Add(role);
                return Task.FromResult(LlmChatResult.Success(role == "A" ? "A说" : "B说"));
            });
            service.RandomPickA = () => true;
            ResetForService();
            start = service.StartTurn("轮流吧", MakeContext("round"));
            r = RunUntilDone(service, start);
            Check("service.roundOrderAB", r.Replies.Count == 2 && r.Replies[0].Role == "A"
                && r.Replies[1].Role == "B" && calls.Count == 2 && calls[0] == "A" && calls[1] == "B",
                "replies=" + r.Replies.Count + " calls=" + string.Join(",", calls.ToArray()));

            // round 模式 A 提到 B 不重复入队
            calls.Clear();
            service = new MultiChatService((url, key, model, msgs, token) =>
            {
                var sys = msgs[0].content;
                var role = sys.Contains("你是\"阿A\"") ? "A" : "B";
                calls.Add(role);
                return Task.FromResult(LlmChatResult.Success(role == "A" ? "小B 你觉得呢" : "我觉得好"));
            });
            service.RandomPickA = () => true;
            ResetForService();
            start = service.StartTurn("轮到你们", MakeContext("round"));
            r = RunUntilDone(service, start);
            var histRound = ChatConfigStore.LoadMultiHistory("model-a", "model-b");
            Check("service.roundNoDuplicateWhenMentionOther",
                r.Replies.Count == 2 && calls.Count == 2 && calls[0] == "A" && calls[1] == "B"
                && histRound.Count == 3 && histRound[1].who == "A" && histRound[2].who == "B",
                "replies=" + r.Replies.Count + " calls=" + calls.Count);

            // random + 自动接话最多 2 层（A→B，B 再提 A 不三连）
            calls.Clear();
            service = new MultiChatService((url, key, model, msgs, token) =>
            {
                var sys = msgs[0].content;
                var role = sys.Contains("你是\"阿A\"") ? "A" : "B";
                calls.Add(role);
                return Task.FromResult(LlmChatResult.Success(role == "A" ? "小B 你在吗" : "阿A 我在这"));
            });
            service.RandomPickA = () => true;
            ResetForService();
            start = service.StartTurn("说句话", MakeContext("random"));
            r = RunUntilDone(service, start);
            Check("service.autoChainMaxTwo",
                r.Replies.Count == 2 && r.Replies[0].Role == "A" && r.Replies[1].Role == "B"
                && calls.Count == 2,
                "replies=" + r.Replies.Count + " calls=" + calls.Count);

            // director：用 A API 先选人
            calls.Clear();
            var directorSeen = false;
            service = new MultiChatService((url, key, model, msgs, token) =>
            {
                if (msgs.Count == 2 && msgs[0].content.Contains("多人剧情的导演"))
                {
                    directorSeen = true;
                    return Task.FromResult(LlmChatResult.Success("B"));
                }

                var role = msgs[0].content.Contains("你是\"阿A\"") ? "A" : "B";
                calls.Add(role);
                return Task.FromResult(LlmChatResult.Success("好的"));
            });
            service.RandomPickA = () => true;
            ResetForService();
            start = service.StartTurn("导演选谁", MakeContext("director"));
            r = RunUntilDone(service, start);
            Check("service.directorCallsModelAndPicksB",
                directorSeen && calls.Count == 1 && calls[0] == "B" && r.Replies.Count == 1 && r.Replies[0].Role == "B",
                "director=" + directorSeen + " calls=" + string.Join(",", calls.ToArray()));

            // director 解析异常/失败回退 random
            calls.Clear();
            service = new MultiChatService((url, key, model, msgs, token) =>
            {
                if (msgs.Count == 2 && msgs[0].content.Contains("多人剧情的导演"))
                {
                    return Task.FromResult(LlmChatResult.Success("无法判断"));
                }

                var role = msgs[0].content.Contains("你是\"阿A\"") ? "A" : "B";
                calls.Add(role);
                return Task.FromResult(LlmChatResult.Success("好"));
            });
            service.RandomPickA = () => true;
            ResetForService();
            start = service.StartTurn("导演坏了", MakeContext("director"));
            r = RunUntilDone(service, start);
            Check("service.directorInvalidFallsBackRandomA",
                r.Replies.Count == 1 && r.Replies[0].Role == "A" && calls.Count == 1 && calls[0] == "A",
                "role=" + (r.Replies.Count > 0 ? r.Replies[0].Role : "-"));

            // director 请求失败也回退 random
            calls.Clear();
            service = new MultiChatService((url, key, model, msgs, token) =>
            {
                if (msgs.Count == 2 && msgs[0].content.Contains("多人剧情的导演"))
                {
                    return Task.FromResult(LlmChatResult.Fail("timeout"));
                }

                var role = msgs[0].content.Contains("你是\"阿A\"") ? "A" : "B";
                calls.Add(role);
                return Task.FromResult(LlmChatResult.Success("好"));
            });
            service.RandomPickA = () => false;
            ResetForService();
            start = service.StartTurn("导演超时", MakeContext("director"));
            r = RunUntilDone(service, start);
            Check("service.directorErrorFallsBackRandomB",
                r.Replies.Count == 1 && r.Replies[0].Role == "B" && calls.Count == 1 && calls[0] == "B",
                "role=" + (r.Replies.Count > 0 ? r.Replies[0].Role : "-"));

            // 视角/提示词内容 + 动作解析 + 空回复
            var capturedA = new List<ChatMessage>();
            service = new MultiChatService((url, key, model, msgs, token) =>
            {
                if (msgs[0].content.Contains("你是\"阿A\"")) capturedA.AddRange(msgs);
                return Task.FromResult(LlmChatResult.Success(
                    msgs[0].content.Contains("你是\"阿A\"") ? "   " : "嗯"));
            });
            service.RandomPickA = () => true;
            ResetForService();
            start = service.StartTurn("你好呀", MakeContext("random"));
            r = RunUntilDone(service, start);
            var histEmpty = ChatConfigStore.LoadMultiHistory("model-a", "model-b");
            var capturedUser = capturedA.Count >= 2 && capturedA[1].role == "user" && capturedA[1].content == "用户：你好呀";
            Check("service.perspectivePromptSent", capturedUser && capturedA[0].content.Contains("世界设定】雨夜")
                && capturedA[0].content.Contains("你是\"阿A\""),
                "msgs=" + capturedA.Count);
            Check("service.emptyReplyStoredAsEllipsis",
                r.Replies.Count == 1 && r.Replies[0].Ok && r.Replies[0].CleanReply == MultiTexts.EmptyReply
                && histEmpty.Count == 2 && histEmpty[1].who == "A" && histEmpty[1].content == MultiTexts.EmptyReply,
                "stored=" + (histEmpty.Count > 1 ? histEmpty[1].content : "-"));

            // 动作/预设解析（不执行，只验证解析结果）
            service = new MultiChatService((url, key, model, msgs, token) =>
                Task.FromResult(LlmChatResult.Success("好的〔伞关闭〕〔脸红〕〔预设:打招呼〕")));
            service.RandomPickA = () => true;
            ResetForService();
            start = service.StartTurn("表演", MakeContext("random"));
            r = RunUntilDone(service, start);
            var item = r.Replies[0];
            Check("service.actionAndPresetParsed",
                item.CleanReply == "好的" && item.Parsed != null
                && item.Parsed.Matches.Count == 2
                && item.Parsed.Matches.Any(m => m.Entry != null
                    && m.Entry.Kind == AiLabelKind.Expression && m.Entry.Name == "脸红")
                && item.Parsed.Matches.Any(m => m.Entry != null
                    && m.Entry.Kind == AiLabelKind.Expression && m.Entry.Name == "伞关闭")
                && item.Parsed.Unknown.Count == 0
                && item.Parsed.PresetTokens.Count == 1 && item.Parsed.PresetTokens[0].Contains("打招呼")
                && item.TalkingMs > 0 && item.ExprControl,
                "clean=[" + item.CleanReply + "] actions=" + (item.Parsed != null ? item.Parsed.Matches.Count : -1)
                + " presets=" + (item.Parsed != null ? item.Parsed.PresetTokens.Count : -1));

            // 错误入历史且可继续
            var failOnce = true;
            service = new MultiChatService((url, key, model, msgs, token) =>
            {
                if (failOnce)
                {
                    failOnce = false;
                    return Task.FromResult(LlmChatResult.Fail("429 限流"));
                }

                return Task.FromResult(LlmChatResult.Success("恢复了"));
            });
            service.RandomPickA = () => true;
            ResetForService();
            start = service.StartTurn("第一句", MakeContext("random"));
            r = RunUntilDone(service, start);
            var histErr = ChatConfigStore.LoadMultiHistory("model-a", "model-b");
            Check("service.errorStoredAsBubble",
                r.Replies.Count == 1 && !r.Replies[0].Ok && r.Replies[0].Error.Contains("429")
                && r.Replies[0].StoredText.Contains("出错了") && histErr.Count == 2
                && histErr[1].who == "A" && histErr[1].content.Contains("429"),
                "stored=" + (histErr.Count > 1 ? histErr[1].content : "-"));
            start = service.StartTurn("第二句", MakeContext("random"));
            r = RunUntilDone(service, start);
            Check("service.continueAfterError", r.Status == ChatSendStatus.Ok
                && r.Replies.Count == 1 && r.Replies[0].Ok && r.Replies[0].CleanReply == "恢复了",
                "status=" + r.Status);

            // API 未配置 -> 拒绝且不写历史
            ResetForService();
            ChatConfigStore.SaveLlm(new LlmConfig());
            var historyBefore = ChatConfigStore.LoadMultiHistory("model-a", "model-b").Count;
            service = new MultiChatService((url, key, model, msgs, token) =>
                Task.FromResult(LlmChatResult.Success("x")));
            start = service.StartTurn("发不出去", MakeContext("random"));
            Check("service.apiMissingRejectedKeepsInput",
                !start.Accepted && start.ImmediateStatus == ChatSendStatus.Error
                && start.RestoreDraft && start.ImmediateError.Contains("API")
                && ChatConfigStore.LoadMultiHistory("model-a", "model-b").Count == historyBefore,
                "error=" + start.ImmediateError);
            ResetForService();

            // busy 锁 + 取消
            var gate = new TaskCompletionSource<LlmChatResult>();
            service = new MultiChatService((url, key, model, msgs, token) => gate.Task);
            service.RandomPickA = () => true;
            ResetForService();
            start = service.StartTurn("慢慢来", MakeContext("random"));
            var pending = service.RunTurnAsync(start, () => true);
            var busyStart = service.StartTurn("插队", MakeContext("random"));
            Check("service.busyLock", busyStart.Accepted == false
                && busyStart.ImmediateStatus == ChatSendStatus.Busy && service.Busy,
                "busy=" + service.Busy);
            service.CancelTurn();
            gate.SetResult(LlmChatResult.Success("迟到的回复"));
            if (!pending.Wait(3000)) throw new TimeoutException("cancel task timeout");
            var cancelHist = ChatConfigStore.LoadMultiHistory("model-a", "model-b");
            Check("service.cancelStopsAndKeepsUser",
                pending.Result.Status == ChatSendStatus.Cancelled && !service.Busy
                && cancelHist.Count == 1 && cancelHist[0].who == "user",
                "status=" + pending.Result.Status + " hist=" + cancelHist.Count);

            // 关闭后（stillActive=false）回复仍写历史、不自动接话
            var alive = true;
            calls.Clear();
            service = new MultiChatService((url, key, model, msgs, token) =>
            {
                var role = msgs[0].content.Contains("你是\"阿A\"") ? "A" : "B";
                calls.Add(role);
                alive = false;
                return Task.FromResult(LlmChatResult.Success(role == "A" ? "小B 接话" : "不应出现"));
            });
            service.RandomPickA = () => true;
            ResetForService();
            start = service.StartTurn("发完就关", MakeContext("random"));
            r = RunUntilDone(service, start, () => alive);
            var closeHist = ChatConfigStore.LoadMultiHistory("model-a", "model-b");
            Check("service.closedAfterReplySavesAndSkipsAutoChain",
                r.Replies.Count == 1 && r.Replies[0].Role == "A" && calls.Count == 1
                && closeHist.Count == 2 && closeHist[1].who == "A" && closeHist[1].content == "小B 接话"
                && !r.StillActive,
                "calls=" + calls.Count + " hist=" + closeHist.Count);

            // 角色对历史隔离
            Check("service.pairHistoryIsolated",
                ChatConfigStore.LoadMultiHistory("model-a", "model-b2").Count == 0,
                "otherPair=0");
        }

        private static void RunControllerTurnGuardCases()
        {
            // 切 B：延迟 mock 在途 → 旧回合失效并切到新 pair → 旧回复到达
            ResetForService();
            var gate = new TaskCompletionSource<LlmChatResult>();
            var calls = new List<string>();
            var service = new MultiChatService((url, key, model, msgs, token) =>
            {
                calls.Add(msgs[0].content.Contains("你是\"阿A\"") ? "A" : "B");
                return gate.Task;
            });
            service.RandomPickA = () => true;
            var guard = new MultiTurnGuard();
            guard.SetPair("model-a", "model-b");
            var start = service.StartTurn("切B测试", MakeContext("random"));
            guard.Begin(start, "model-a", "model-b");
            var visuals = 0;
            var panelWrites = 0;
            var stale = 0;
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
                        if (guard.IsCurrentPair(item.ModelAId, item.ModelBId)) panelWrites++;
                    }
                });
            guard.Detach();
            guard.SetPair("model-a", "model-b2");
            gate.SetResult(LlmChatResult.Success("小B 你好"));
            if (!task.Wait(5000)) throw new TimeoutException("controller switch guard timeout");
            var oldHist = ChatConfigStore.LoadMultiHistory("model-a", "model-b");
            var newHist = ChatConfigStore.LoadMultiHistory("model-a", "model-b2");
            Check("controller.switchBStaleReply_oldPairSavedNoVisualsNoChain",
                start.Accepted && start.ModelAId == "model-a" && start.ModelBId == "model-b"
                && start.TurnGeneration > 0 && start.Context != null
                && start.Context.TurnGeneration == start.TurnGeneration
                && start.Context.ModelAId == "model-a" && start.Context.ModelBId == "model-b"
                && calls.Count == 1 && visuals == 0 && stale == 1 && panelWrites == 0
                && oldHist.Count == 2 && oldHist[0].who == "user" && oldHist[1].who == "A"
                && oldHist[1].content == "小B 你好" && newHist.Count == 0
                && task.Result.Replies.Count == 1 && task.Result.Replies[0].ModelAId == "model-a"
                && task.Result.Replies[0].ModelBId == "model-b" && !task.Result.StillActive,
                "calls=" + calls.Count + " visuals=" + visuals + " stale=" + stale + " panel=" + panelWrites
                + " old=" + oldHist.Count + " new=" + newHist.Count + " replies=" + task.Result.Replies.Count);

            // 画质重载：旧回合失效（pair 不变）→ 旧回复到达只写同 pair 历史、无视觉/自动接话
            ResetForService();
            var gate2 = new TaskCompletionSource<LlmChatResult>();
            var calls2 = new List<string>();
            service = new MultiChatService((url, key, model, msgs, token) =>
            {
                calls2.Add(msgs[0].content.Contains("你是\"阿A\"") ? "A" : "B");
                return gate2.Task;
            });
            service.RandomPickA = () => true;
            guard = new MultiTurnGuard();
            guard.SetPair("model-a", "model-b");
            start = service.StartTurn("画质重载测试", MakeContext("random"));
            guard.Begin(start, "model-a", "model-b");
            visuals = 0;
            panelWrites = 0;
            stale = 0;
            task = service.RunTurnAsync(start, () => guard.IsStillActive(start, true, false, true),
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
                        if (guard.IsCurrentPair(item.ModelAId, item.ModelBId)) panelWrites++;
                    }
                });
            guard.Detach();
            guard.SetPair("model-a", "model-b");
            gate2.SetResult(LlmChatResult.Success("小B 你好"));
            if (!task.Wait(5000)) throw new TimeoutException("controller quality guard timeout");
            var sameHist = ChatConfigStore.LoadMultiHistory("model-a", "model-b");
            Check("controller.qualityReloadStaleReply_samePairSavedNoVisualsNoChain",
                calls2.Count == 1 && visuals == 0 && stale == 1 && panelWrites == 1
                && sameHist.Count == 2 && sameHist[1].who == "A" && sameHist[1].content == "小B 你好"
                && task.Result.Replies.Count == 1,
                "calls=" + calls2.Count + " visuals=" + visuals + " stale=" + stale + " panel=" + panelWrites
                + " hist=" + sameHist.Count);

            // 正常当前回合不受影响
            ResetForService();
            var currentCalls = new List<string>();
            service = new MultiChatService((url, key, model, msgs, token) =>
            {
                currentCalls.Add(msgs[0].content.Contains("你是\"阿A\"") ? "A" : "B");
                return Task.FromResult(LlmChatResult.Success("好"));
            });
            service.RandomPickA = () => true;
            guard = new MultiTurnGuard();
            guard.SetPair("model-a", "model-b");
            start = service.StartTurn("正常回合", MakeContext("random"));
            guard.Begin(start, "model-a", "model-b");
            visuals = 0;
            panelWrites = 0;
            stale = 0;
            var current = service.RunTurnAsync(start, () => guard.IsStillActive(start, true, false, true),
                default(CancellationToken), item =>
                {
                    if (guard.AcceptReply(start, item, true, false, true))
                    {
                        visuals++;
                        panelWrites++;
                    }
                    else stale++;
                });
            if (!current.Wait(5000)) throw new TimeoutException("controller current turn timeout");
            var curHist = ChatConfigStore.LoadMultiHistory("model-a", "model-b");
            Check("controller.currentTurnStillApplies",
                currentCalls.Count == 1 && visuals == 1 && panelWrites == 1 && stale == 0
                && current.Result.Status == ChatSendStatus.Ok && current.Result.Replies.Count == 1
                && curHist.Count == 2 && curHist[1].content == "好",
                "calls=" + currentCalls.Count + " visuals=" + visuals + " stale=" + stale
                + " status=" + current.Result.Status + " hist=" + curHist.Count);

            // generation / pair / detach 单项校验
            var g2 = new MultiTurnGuard();
            g2.SetPair("a", "b");
            var fakeCtx = MakeContext();
            fakeCtx.ModelAId = "a";
            fakeCtx.ModelBId = "b";
            fakeCtx.TurnGeneration = 3;
            var fakeStart = new MultiTurnStart
            {
                Accepted = true,
                Generation = "3",
                TurnGeneration = 3,
                ModelAId = "a",
                ModelBId = "b",
                Context = fakeCtx
            };
            var fakeItem = new MultiReplyItem
            {
                Role = "A", ModelId = "a", ModelAId = "a", ModelBId = "b", TurnGeneration = 3
            };
            g2.Begin(fakeStart, "a", "b");
            var okCurrent = g2.AcceptReply(fakeStart, fakeItem, true, false);
            var wrongGen = g2.AcceptReply(fakeStart,
                new MultiReplyItem { Role = "A", ModelId = "a", ModelAId = "a", ModelBId = "b", TurnGeneration = 2 },
                true, false);
            var wrongPair = g2.AcceptReply(fakeStart,
                new MultiReplyItem { Role = "A", ModelId = "a", ModelAId = "a", ModelBId = "x", TurnGeneration = 3 },
                true, false);
            var mismatchCtx = MakeContext();
            mismatchCtx.ModelAId = "a";
            mismatchCtx.ModelBId = "b";
            mismatchCtx.TurnGeneration = 2;
            var mismatchStart = new MultiTurnStart
            {
                Accepted = true, Generation = "3", TurnGeneration = 3,
                ModelAId = "a", ModelBId = "b", Context = mismatchCtx
            };
            var g3 = new MultiTurnGuard();
            g3.SetPair("a", "b");
            g3.Begin(mismatchStart, "a", "b");
            var ctxGenMismatch = !g3.AcceptReply(mismatchStart, fakeItem, true, false);
            g2.Detach();
            var afterDetach = g2.AcceptReply(fakeStart, fakeItem, true, false);
            var afterExit = new MultiTurnGuard();
            afterExit.SetPair("a", "b");
            afterExit.Begin(fakeStart, "a", "b");
            var exitable = !afterExit.IsStillActive(fakeStart, false, false)
                && !afterExit.IsStillActive(fakeStart, true, true);
            Check("controller.turnGuardGenerationAndPair",
                okCurrent && !wrongGen && !wrongPair && ctxGenMismatch && !afterDetach
                && !g2.IsStillActive(fakeStart, true, false) && exitable,
                "ok=" + okCurrent + " wrongGen=" + wrongGen + " wrongPair=" + wrongPair
                + " ctxGen=" + ctxGenMismatch + " detach=" + afterDetach + " exit=" + exitable);
            var ctrlSrc = File.ReadAllText("Assets/Scripts/MultiTheaterController.cs");
            Check("controller.sourceUsesTurnGuard",
                ctrlSrc.Contains("_turnGuard.AcceptReply")
                && ctrlSrc.Contains("_turnGuard.IsStillActive")
                && ctrlSrc.Contains("_turnGuard.SetPair")
                && ctrlSrc.Contains("_turnGuard.Detach")
                && ctrlSrc.Contains("() => IsTurnStillActive(start)")
                && ctrlSrc.Contains("item => OnReplyReceived(start, item)")
                && ctrlSrc.Contains("CI_MULTI reply stale")
                && !ctrlSrc.Contains("IsStillActive()"),
                "guardSource=True");

            // 画质重载：A 重载后立刻恢复剧场槽位（在 B.Reload 之前），且不写布局文件
            var idxSwitch = ctrlSrc.IndexOf("aOk = _aHost.SwitchTo(_aId);", StringComparison.Ordinal);
            var idxEarly = idxSwitch >= 0
                ? ctrlSrc.IndexOf("ApplyATheaterLayoutNow();", idxSwitch, StringComparison.Ordinal) : -1;
            var idxBReload = idxSwitch >= 0
                ? ctrlSrc.IndexOf("_bHost.Reload(_bId, out bError)", idxSwitch, StringComparison.Ordinal) : -1;
            var methodStart = ctrlSrc.IndexOf("private void ApplyATheaterLayoutNow()", StringComparison.Ordinal);
            var methodEnd = methodStart >= 0
                ? ctrlSrc.IndexOf("private static float ModelAspect(", methodStart, StringComparison.Ordinal) : -1;
            var methodBody = methodStart >= 0 && methodEnd > methodStart
                ? ctrlSrc.Substring(methodStart, methodEnd - methodStart) : string.Empty;
            Check("controller.qualityReloadEarlyALayout",
                idxSwitch >= 0 && idxEarly > idxSwitch && idxBReload > idxEarly
                && methodBody.Contains("ComputeRoleRect(_layout.aFraction, _layout.aOffsetY, _layout.scaleA")
                && methodBody.Contains("FitRootToRectHeight")
                && methodBody.Contains("CI_MULTI_LAYOUT_A_EARLY")
                && !methodBody.Contains("SaveMultiLayout")
                && ctrlSrc.Contains("willReloadB = _bHost != null")
                && ctrlSrc.Contains("_loadingB = true;"),
                "switch=" + idxSwitch + " early=" + idxEarly + " bReload=" + idxBReload
                + " methodLen=" + methodBody.Length);

            // 早套 A 槽位与最终布局用同一组 layout 数值：A 位置/缩放不变、不居中
            var keepLayout = new MultiLayout
            {
                bModelId = "model-b", aFraction = 0.18f, bFraction = 0.84f,
                aOffsetY = 0.82f, bOffsetY = 0.62f, scaleA = 2.20f, scaleB = 0.70f
            };
            Rect earlyRect;
            Rect finalRect;
            MultiLayoutMath.ComputeRoleRect(keepLayout.aFraction, keepLayout.aOffsetY, keepLayout.scaleA,
                0.45f, 2.22f, 0.085f, 0.48f, out earlyRect);
            MultiLayoutMath.ComputeRoleRect(keepLayout.aFraction, keepLayout.aOffsetY, keepLayout.scaleA,
                0.45f, 2.22f, 0.085f, 0.48f, out finalRect);
            var same = Mathf.Abs(earlyRect.xMin - finalRect.xMin) < 0.0001f
                && Mathf.Abs(earlyRect.yMin - finalRect.yMin) < 0.0001f
                && Mathf.Abs(earlyRect.height - finalRect.height) < 0.0001f;
            Check("layout.earlyASlotSameAsFinal",
                same && earlyRect.center.x < 0.25f && Mathf.Abs(keepLayout.scaleA - 2.20f) < 0.001f
                && Mathf.Abs(keepLayout.aFraction - 0.18f) < 0.001f && Mathf.Abs(keepLayout.aOffsetY - 0.82f) < 0.001f,
                "rect=" + earlyRect + " same=" + same + " scaleA=" + keepLayout.scaleA);
        }

        private static void RunPanelCases()
        {
            var go = new GameObject("D2V1PanelTest");
            try
            {
                var panel = go.AddComponent<MultiTheaterPanel>();
                panel.Initialize(null, null);
                var fired = 0;
                panel.ShowConfirmCard("没有可用的第二模型", "msg", "返回主界面", () => fired++, backConfirms: true);
                var handled = panel.HandleBack();
                Check("panel.backOnBlockingConfirmRunsExit", handled && fired == 1 && !panel.IsCardOpen,
                    "handled=" + handled + " fired=" + fired);
                fired = 0;
                panel.ShowConfirmCard("清空记录", "msg", "清空", () => fired++);
                handled = panel.HandleBack();
                Check("panel.backOnNormalConfirmDismisses", handled && fired == 0 && !panel.IsCardOpen,
                    "handled=" + handled + " fired=" + fired);
                panel.ShowToast("提示文本", 4f);
                Check("panel.toastShowsText",
                    panel.ToastActiveForTest && panel.ToastTextForTest == "提示文本",
                    "active=" + panel.ToastActiveForTest + " text=" + panel.ToastTextForTest);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        private static void RunModelGuardCases()
        {
            var ids = new[] { "m1", "m2", "m3" };
            var same = MultiModelGuard.ResolveInitialB(ids, "m2", "m2", out var r1);
            Check("bguard.sameAsA_picksOther", same == "m1" && r1 == MultiModelGuard.ReasonSameAsA,
                "b=" + same + " reason=" + r1);
            var keep = MultiModelGuard.ResolveInitialB(ids, "m2", "m3", out var r2);
            Check("bguard.validOther_kept", keep == "m3" && string.IsNullOrEmpty(r2),
                "b=" + keep + " reason=" + r2);
            var empty = MultiModelGuard.ResolveInitialB(ids, "m2", string.Empty, out var r3);
            Check("bguard.empty_picksFirstOther", empty == "m1" && r3 == MultiModelGuard.ReasonEmpty,
                "b=" + empty + " reason=" + r3);
            var missing = MultiModelGuard.ResolveInitialB(ids, "m2", "gone", out var r4);
            Check("bguard.missing_picksOther", missing == "m1" && r4 == MultiModelGuard.ReasonMissing,
                "b=" + missing + " reason=" + r4);
            var onlyMain = MultiModelGuard.ResolveInitialB(new[] { "m2" }, "m2", "m2", out var r5);
            Check("bguard.onlyMain_noOther", string.IsNullOrEmpty(onlyMain) && r5 == MultiModelGuard.ReasonNoOther,
                "b=[" + onlyMain + "] reason=" + r5);
            var builtinMain = MultiModelGuard.ResolveInitialB(ids, string.Empty, "m3", out var r6);
            Check("bguard.builtinMain_keepsB", builtinMain == "m3" && string.IsNullOrEmpty(r6),
                "b=" + builtinMain + " reason=" + r6);
            var firstForBuiltin = MultiModelGuard.ResolveInitialB(ids, string.Empty, string.Empty, out var r7);
            Check("bguard.builtinMainEmptySaved_picksFirst", firstForBuiltin == "m1" && r7 == MultiModelGuard.ReasonEmpty,
                "b=" + firstForBuiltin + " reason=" + r7);

            // 入口层替换原因（SettingsPanelMulti.OpenMultiTheater 使用同一纯函数）
            var cand = new[] { "m1", "m3" };
            var e1 = MultiModelGuard.ResolveEntryB(cand, "m2", "m2", out var er1);
            var e2 = MultiModelGuard.ResolveEntryB(cand, "m2", "m3", out var er2);
            var e3 = MultiModelGuard.ResolveEntryB(cand, "m2", "gone", out var er3);
            var e4 = MultiModelGuard.ResolveEntryB(cand, "m2", string.Empty, out var er4);
            var e5 = MultiModelGuard.ResolveEntryB(new string[0], "m2", "m2", out var er5);
            Check("bguard.entrySameAsA_switchesFirst",
                e1 == "m1" && er1 == MultiModelGuard.ReasonSameAsA, "b=" + e1 + " reason=" + er1);
            Check("bguard.entryValidKept", e2 == "m3" && string.IsNullOrEmpty(er2), "b=" + e2 + " reason=" + er2);
            Check("bguard.entryMissing_switchesFirst",
                e3 == "m1" && er3 == MultiModelGuard.ReasonMissing, "b=" + e3 + " reason=" + er3);
            Check("bguard.entryEmpty_switchesFirst",
                e4 == "m1" && er4 == MultiModelGuard.ReasonEmpty, "b=" + e4 + " reason=" + er4);
            Check("bguard.entryNoCandidates_empty",
                string.IsNullOrEmpty(e5) && string.IsNullOrEmpty(er5), "b=[" + e5 + "] reason=" + er5);

            // UI 可选性 + toast 文案
            Check("bguard.pickerMainDisabled",
                MultiModelGuard.IsSelectableAsB("m1", "m2")
                && !MultiModelGuard.IsSelectableAsB("m2", "m2")
                && !MultiModelGuard.IsSelectableAsB(string.Empty, "m2"),
                "selectable=ok");
            var toastSame = MultiModelGuard.GuardToast(MultiModelGuard.ReasonSameAsA, "小B");
            var toastMissing = MultiModelGuard.GuardToast(MultiModelGuard.ReasonMissing, "小B");
            Check("bguard.toastTexts",
                toastSame == "第二模型不能与主模型相同，已自动切换为「小B」"
                && toastMissing == "原第二模型不可用，已自动切换为「小B」"
                && MultiModelGuard.GuardToast(MultiModelGuard.ReasonEmpty, "小B").Length == 0,
                "same=" + toastSame + " missing=" + toastMissing);

            // 入口 guard reason 透传 + lastB 保存/读取
            MultiTheaterSession.ResetRuntimeForTest();
            MultiTheaterSession.BeginPending("m2", "m1", MultiModelGuard.ReasonSameAsA);
            var pendingOk = MultiTheaterSession.PendingAModelId == "m2" && MultiTheaterSession.PendingBModelId == "m1"
                && MultiTheaterSession.PendingBGuardReason == MultiModelGuard.ReasonSameAsA;
            MultiTheaterSession.Leave();
            var cleared = MultiTheaterSession.PendingBGuardReason.Length == 0
                && MultiTheaterSession.PendingBModelId.Length == 0;
            ChatConfigStore.SaveMultiSettings(new MultiSettings
            {
                mode = "director", exprControl = true, physicsEnabled = true,
                multiQuality = 2, lastBModelId = "m1"
            });
            var savedB = ChatConfigStore.LoadMultiSettings().lastBModelId;
            Check("bguard.pendingReasonAndLastBUpdated",
                pendingOk && cleared && savedB == "m1",
                "pending=" + pendingOk + " cleared=" + cleared + " lastB=" + savedB);

            var ctrlSrc = File.ReadAllText("Assets/Scripts/MultiTheaterController.cs");
            var setSrc = File.ReadAllText("Assets/Scripts/MultiTheaterSettings.cs");
            var entrySrc = File.ReadAllText("Assets/Scripts/SettingsPanelMulti.cs");
            var confirmCalls = 0;
            var idx = 0;
            while ((idx = ctrlSrc.IndexOf("backConfirms: true", idx, StringComparison.Ordinal)) >= 0)
            {
                confirmCalls++;
                idx += 5;
            }

            Check("bguard.controllerSources",
                ctrlSrc.Contains("_multiSettings.lastBModelId = _bId;")
                && ctrlSrc.Contains("ChatConfigStore.SaveMultiSettings(_multiSettings);")
                && ctrlSrc.Contains("reason=switchSameAsA")
                && ctrlSrc.Contains("主模型不能同时作为第二模型")
                && ctrlSrc.Contains("_panel.ShowToast(toast, 4f)")
                && ctrlSrc.Contains("CI_MULTI_B_GUARD reason=")
                && ctrlSrc.Contains("backConfirms: true") && confirmCalls >= 2
                && setSrc.Contains("button.interactable = selectable")
                && setSrc.Contains("MultiModelGuard.IsSelectableAsB")
                && setSrc.Contains("主模型")
                && entrySrc.Contains("MultiModelGuard.ResolveEntryB")
                && entrySrc.Contains("BeginPending(aId, bId, bGuardReason)"),
                "ctrl=" + ctrlSrc.Length + " confirmCalls=" + confirmCalls);
        }

        private static void RunGuardCases()
        {
            var sourcePanel = File.Exists("Assets/Scripts/SettingsPanelMulti.cs")
                ? File.ReadAllText("Assets/Scripts/SettingsPanelMulti.cs") : string.Empty;
            var sourceFlow = File.Exists("Assets/Scripts/Story/StoryFlow.cs")
                ? File.ReadAllText("Assets/Scripts/Story/StoryFlow.cs") : string.Empty;
            Check("entry.buttonInInteractBelowStory",
                File.Exists("Assets/Scripts/SettingsPanel.cs")
                && File.ReadAllText("Assets/Scripts/SettingsPanel.cs")
                    .Contains("AddButtonRow(parent, \"剧情\", EnterStory, true);")
                && File.ReadAllText("Assets/Scripts/SettingsPanel.cs")
                    .Contains("AddButtonRow(parent, MultiTexts.EntryButton, OpenMultiTheater, true);"),
                "buttonBelowStory=True");
            Check("entry.multiFlowNoStoryPrefs",
                sourceFlow.Contains("EnterMultiTheater") && !sourceFlow.Contains("EnterMultiTheater")
                || sourceFlow.Contains("public static bool EnterMultiTheater")
                && sourceFlow.IndexOf("StoryKey", sourceFlow.IndexOf("EnterMultiTheater", StringComparison.Ordinal),
                    StringComparison.Ordinal) < 0,
                "noStoryPrefs=True");
            Check("ui.theaterPanelReusesD1Components",
                File.ReadAllText("Assets/Scripts/MultiTheaterPanel.cs").Contains("ChatAvatarView")
                && File.ReadAllText("Assets/Scripts/MultiTheaterPanel.cs").Contains("ChatBubbleCopy")
                && File.ReadAllText("Assets/Scripts/MultiTheaterPanel.cs").Contains("ChatSendPointer"),
                "reuse=True");
            Check("ui.settingsHasMultiOnlyControls",
                sourcePanel.Contains("OpenMultiTheater") && sourcePanel.Contains("ShowMultiNoSecondModelDialog")
                && !sourcePanel.Contains("多人剧情 关/开"),
                "controls=True");
        }
    }
}
