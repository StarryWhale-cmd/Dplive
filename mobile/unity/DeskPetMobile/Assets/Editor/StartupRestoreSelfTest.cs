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

namespace DeskPet.EditorTools
{
    /// <summary>
    /// P1-3 / P2-1：启动手动恢复、首次空态清 pending、旧残留清洗、切模型对齐、Toggle/Set 写回与 PetChatter。
    /// </summary>
    public static class StartupRestoreSelfTest
    {
        [Serializable]
        private sealed class CaseResult
        {
            public string name;
            public bool pass;
            public string detail;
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

        private const string ScenePath = "Assets/Scenes/Release/PetPortraitRelease.unity";

        public static void Run()
        {
            var outDir = Path.Combine(Application.dataPath, "..", "Logs", "ci");
            Directory.CreateDirectory(outDir);
            var workDir = Path.Combine(outDir, "startup-restore-tests");
            if (Directory.Exists(workDir)) Directory.Delete(workDir, true);
            Directory.CreateDirectory(workDir);

            var report = new TestReport { startedAt = DateTime.UtcNow.ToString("o"), workDir = workDir };
            var qualityPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..",
                "ProjectSettings", "QualitySettings.asset"));
            var qualityBytes = File.Exists(qualityPath) ? File.ReadAllBytes(qualityPath) : null;
            var originalAa = QualitySettings.antiAliasing;
            var originalMip = QualitySettings.globalTextureMipmapLimit;
            var originalVSync = QualitySettings.vSyncCount;
            var originalTarget = Application.targetFrameRate;
            try
            {
                RunCases(report, workDir);
            }
            catch (Exception e)
            {
                Check(report, "exception", false, e.GetType().Name + ": " + e.Message + "\n" + e.StackTrace);
            }
            finally
            {
                SettingsStore.ResetTestHooks();
                SettingsStore.ClearFilePathForTest();
                foreach (var model in UnityEngine.Object.FindObjectsOfType<Live2D.Cubism.Core.CubismModel>())
                {
                    if (model != null) UnityEngine.Object.DestroyImmediate(model.gameObject);
                }
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                Application.targetFrameRate = originalTarget;
                QualitySettings.antiAliasing = originalAa;
                QualitySettings.globalTextureMipmapLimit = originalMip;
                QualitySettings.vSyncCount = originalVSync;
                if (qualityBytes != null)
                {
                    try
                    {
                        File.WriteAllBytes(qualityPath, qualityBytes);
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning("[StartupRestoreSelfTest] 恢复 QualitySettings.asset 失败：" + e.Message);
                    }
                }
                foreach (var quality in Resources.FindObjectsOfTypeAll<QualitySettings>())
                {
                    if (quality != null) EditorUtility.ClearDirty(quality);
                }
            }

            report.finishedAt = DateTime.UtcNow.ToString("o");
            report.total = report.cases.Count;
            report.passed = report.cases.Count(c => c.pass);
            report.failed = report.cases.Count(c => !c.pass);
            var jsonPath = Path.Combine(outDir, "startup-restore-selftest.json");
            File.WriteAllText(jsonPath, JsonUtility.ToJson(report, true), new UTF8Encoding(false));
            Debug.Log("CI_STARTUP_RESTORE_RESULT ok=" + (report.failed == 0)
                + " total=" + report.total
                + " passed=" + report.passed
                + " failed=" + report.failed
                + " json=" + jsonPath);
            if (report.failed > 0)
            {
                foreach (var item in report.cases)
                {
                    if (!item.pass) Debug.LogError("CI_STARTUP_RESTORE_FAIL " + item.name + " " + item.detail);
                }

                if (Application.isBatchMode) EditorApplication.Exit(2);
                return;
            }

            if (Application.isBatchMode) EditorApplication.Exit(0);
        }

        private static void RunCases(TestReport report, string workDir)
        {
            var root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            var dafeiyu = ResolvePackage("DESKPET_M5_DAFEIYU", Path.Combine(root,
                "Logs", "ci", "m5-model", "dafeiyu", "DeepSeek免费公皮", "DeepSeek"));
            var weian = ResolvePackage("DESKPET_M5_WEIAN", Path.Combine(root,
                "Logs", "ci", "m5-model", "weian", "薇薇安"));
            var dafeiyuModel3 = Directory.Exists(dafeiyu)
                ? Directory.GetFiles(dafeiyu, "*.model3.json", SearchOption.AllDirectories).FirstOrDefault()
                : null;
            var weianModel3 = Directory.Exists(weian)
                ? Directory.GetFiles(weian, "*.model3.json", SearchOption.AllDirectories).FirstOrDefault()
                : null;
            if (string.IsNullOrEmpty(dafeiyuModel3) || string.IsNullOrEmpty(weianModel3))
            {
                Check(report, "packages", false, "dafeiyu=" + dafeiyu + " weian=" + weian);
                return;
            }

            StartBeforeBindRestoreCase(report, workDir, dafeiyu, dafeiyuModel3, weian, weianModel3);
            AlreadyBoundRestoreCase(report, workDir, dafeiyu, dafeiyuModel3);
            FirstEmptyClearsPendingCase(report, workDir, dafeiyu, dafeiyuModel3);
            VivianStaleCleanupCase(report, workDir, weian, weianModel3, dafeiyu, dafeiyuModel3);
            VivianStaleExpressionOnlyCleanupCase(report, workDir, weian, weianModel3);
            ToggleExpressionRewriteCase(report, workDir, dafeiyu, dafeiyuModel3);
            QualityReloadKeepsManualCase(report, workDir, dafeiyu, dafeiyuModel3, weian, weianModel3);
            QualityReloadFailureKeepsSettingsCase(report, workDir, dafeiyu, dafeiyuModel3, weian, weianModel3);
            SetManualWritebackAndChatterCase(report, workDir, dafeiyu, dafeiyuModel3);
        }

        private static void StartBeforeBindRestoreCase(TestReport report, string workDir,
            string dafeiyu, string dafeiyuModel3, string weian, string weianModel3)
        {
            var path = Path.Combine(workDir, "startup-before-bind.json");
            var settings = SettingsStore.CreateDefaults();
            settings.autoMode = false;
            settings.manualExpressions = new List<string> { "爱心眼" };
            settings.manualMotion = "脱捕";
            SetupSettings(path, settings);

            OpenRelease(out var host, out var panel);
            if (host == null || panel == null)
            {
                Check(report, "startup.beforeBind.panel", false, "host/panel missing");
                return;
            }

            InvokePrivate(panel, "Awake");
            var logs = new List<string>();
            CaptureLogs(logs, () => InvokePrivate(panel, "Start"));
            var expressions = host.GetComponent<PetExpressions>();
            var idleMotion = host.GetComponent<PetIdleMotion>();
            var pendingBefore = GetBool(panel, "_startupManualRestorePending");
            var noPremature = expressions != null && expressions.ManualNames.Count == 0
                && idleMotion != null && !idleMotion.IsManualAction;
            var beforeOk = pendingBefore && noPremature;
            Check(report, "startup.beforeBind.waitsForModel", beforeOk,
                "pending=" + pendingBefore + " runtimeManual="
                + (expressions != null ? expressions.ManualNames.Count : -1)
                + " manualMotion=" + (idleMotion != null && idleMotion.IsManualAction));

            logs.Clear();
            var loadOk = false;
            CaptureLogs(logs, () =>
            {
                loadOk = host.LoadForTest(dafeiyu, dafeiyuModel3, "startup-bigfish", "StartupBigfish");
            });
            var manualCsv = expressions != null ? string.Join("+", expressions.ManualNames) : "null";
            var settingsList = SettingsStore.Current.manualExpressions != null
                ? string.Join("+", SettingsStore.Current.manualExpressions) : "null";
            var restored = loadOk && !GetBool(panel, "_startupManualRestorePending")
                && manualCsv == "爱心眼" && expressions.IsManualSelected("爱心眼")
                && settingsList == "爱心眼"
                && idleMotion != null && idleMotion.IsManualAction && idleMotion.CurrentAction == "脱捕"
                && SettingsStore.Current.manualMotion == "脱捕"
                && logs.Any(l => l.Contains("CI_STARTUP_MANUAL_RESTORE expr=[爱心眼] motion=[脱捕]"));
            var restoredLogs = logs.Count(l => l.Contains("CI_STARTUP_MANUAL_RESTORE"));
            var disk = SettingsStore.LoadFrom(path);
            var diskOk = disk != null && disk.manualExpressions != null
                && disk.manualExpressions.Count == 1 && disk.manualExpressions[0] == "爱心眼"
                && disk.manualMotion == "脱捕";
            Check(report, "startup.beforeBind.restoreValid", restored && diskOk,
                "load=" + loadOk + " pending=" + GetBool(panel, "_startupManualRestorePending")
                + " manual=[" + manualCsv + "] settingsManual=[" + settingsList + "]"
                + " motion=" + (idleMotion != null ? idleMotion.CurrentAction : "null")
                + " settingsMotion=[" + SettingsStore.Current.manualMotion + "]"
                + " restoreLogs=" + restoredLogs + " diskOk=" + diskOk);

            // 普通切模型不恢复 manual，并把 settings 与运行时对齐
            logs.Clear();
            var switch1 = false;
            CaptureLogs(logs, () =>
            {
                switch1 = host.LoadForTest(weian, weianModel3, "startup-vivian-switch", "StartupVivianSwitch");
            });
            var afterSwitch1 = expressions.ManualNames.Count == 0
                && SettingsStore.Current.manualExpressions.Count == 0
                && SettingsStore.Current.manualMotion == string.Empty
                && !idleMotion.IsManualAction;
            var switch2 = false;
            CaptureLogs(logs, () =>
            {
                switch2 = host.LoadForTest(dafeiyu, dafeiyuModel3, "startup-bigfish-again", "StartupBigfishAgain");
            });
            var afterSwitch2 = expressions.ManualNames.Count == 0
                && !idleMotion.IsManualAction
                && SettingsStore.Current.manualExpressions.Count == 0
                && SettingsStore.Current.manualMotion == string.Empty;
            var diskAfter = SettingsStore.LoadFrom(path);
            var diskAfterOk = diskAfter != null && diskAfter.manualExpressions != null
                && diskAfter.manualExpressions.Count == 0 && diskAfter.manualMotion == string.Empty;
            var restoreOnce = !logs.Any(l => l.Contains("CI_STARTUP_MANUAL_RESTORE"));
            Check(report, "switch.noReplayAndAlign",
                switch1 && switch2 && afterSwitch1 && afterSwitch2 && diskAfterOk && restoreOnce,
                "switch1=" + switch1 + " switch2=" + switch2
                + " after1=" + afterSwitch1 + " after2=" + afterSwitch2
                + " diskEmpty=" + diskAfterOk + " restoreLogsInSwitch=" + !restoreOnce);
            host.DestroyLoadedModel();
        }

        private static void AlreadyBoundRestoreCase(TestReport report, string workDir,
            string dafeiyu, string dafeiyuModel3)
        {
            var path = Path.Combine(workDir, "already-bound.json");
            var settings = SettingsStore.CreateDefaults();
            settings.autoMode = false;
            settings.manualExpressions = new List<string> { "爱心眼" };
            settings.manualMotion = "脱捕";
            SetupSettings(path, settings);

            OpenRelease(out var host, out var panel);
            if (host == null || panel == null)
            {
                Check(report, "startup.alreadyBound.panel", false, "host/panel missing");
                return;
            }

            InvokePrivate(panel, "Awake");
            var loadOk = host.LoadForTest(dafeiyu, dafeiyuModel3, "startup-bound-first", "StartupBoundFirst");
            var logs = new List<string>();
            CaptureLogs(logs, () => InvokePrivate(panel, "Start"));
            var expressions = host.GetComponent<PetExpressions>();
            var idleMotion = host.GetComponent<PetIdleMotion>();
            var ok = loadOk && !GetBool(panel, "_startupManualRestorePending")
                && expressions != null && expressions.IsManualSelected("爱心眼")
                && expressions.ManualNames.Count == 1
                && SettingsStore.Current.manualExpressions.Count == 1
                && SettingsStore.Current.manualExpressions[0] == "爱心眼"
                && idleMotion != null && idleMotion.IsManualAction && idleMotion.CurrentAction == "脱捕"
                && SettingsStore.Current.manualMotion == "脱捕"
                && logs.Any(l => l.Contains("CI_STARTUP_MANUAL_RESTORE expr=[爱心眼] motion=[脱捕]"));
            Check(report, "startup.alreadyBound.restoreImmediate", ok,
                "load=" + loadOk + " pending=" + GetBool(panel, "_startupManualRestorePending")
                + " manual=" + (expressions != null ? string.Join("+", expressions.ManualNames) : "null")
                + " motion=" + (idleMotion != null ? idleMotion.CurrentAction : "null"));
            host.DestroyLoadedModel();
        }

        private static void FirstEmptyClearsPendingCase(TestReport report, string workDir,
            string dafeiyu, string dafeiyuModel3)
        {
            var path = Path.Combine(workDir, "first-empty.json");
            var settings = SettingsStore.CreateDefaults();
            settings.autoMode = false;
            settings.manualExpressions = new List<string> { "爱心眼" };
            settings.manualMotion = "脱捕";
            SetupSettings(path, settings);

            OpenRelease(out var host, out var panel);
            if (host == null || panel == null)
            {
                Check(report, "startup.firstEmpty.panel", false, "host/panel missing");
                return;
            }

            InvokePrivate(panel, "Awake");
            InvokePrivate(panel, "Start");
            var pendingBefore = GetBool(panel, "_startupManualRestorePending");
            host.SwitchToBuiltIn();
            var expressions = host.GetComponent<PetExpressions>();
            var idleMotion = host.GetComponent<PetIdleMotion>();
            var cleared = !GetBool(panel, "_startupManualRestorePending")
                && SettingsStore.Current.manualExpressions.Count == 0
                && SettingsStore.Current.manualMotion == string.Empty;
            var disk = SettingsStore.LoadFrom(path);
            var diskCleared = disk != null && disk.manualExpressions.Count == 0
                && disk.manualMotion == string.Empty;
            Check(report, "startup.firstEmpty.clearPending", pendingBefore && cleared && diskCleared,
                "pendingBefore=" + pendingBefore + " cleared=" + cleared + " diskCleared=" + diskCleared
                + " display=[" + host.CurrentDisplayName + "]");

            var logs = new List<string>();
            CaptureLogs(logs, () => host.LoadForTest(dafeiyu, dafeiyuModel3, "startup-after-empty", "AfterEmpty"));
            var noLaterReplay = expressions.ManualNames.Count == 0
                && !idleMotion.IsManualAction
                && SettingsStore.Current.manualExpressions.Count == 0
                && SettingsStore.Current.manualMotion == string.Empty
                && !logs.Any(l => l.Contains("CI_STARTUP_MANUAL_RESTORE"));
            Check(report, "startup.firstEmpty.noLaterReplay", noLaterReplay,
                "manual=" + string.Join("+", expressions.ManualNames)
                + " motion=" + idleMotion.CurrentAction + " auto=" + SettingsStore.Current.autoMode
                + " restoreLog=" + logs.Any(l => l.Contains("CI_STARTUP_MANUAL_RESTORE")));
            host.DestroyLoadedModel();
        }

        private static void VivianStaleCleanupCase(TestReport report, string workDir,
            string weian, string weianModel3, string dafeiyu, string dafeiyuModel3)
        {
            var path = Path.Combine(workDir, "vivian-stale.json");
            var settings = SettingsStore.CreateDefaults();
            settings.autoMode = false;
            settings.manualExpressions = new List<string> { "体型2" };
            settings.manualMotion = "脱捕";
            SetupSettings(path, settings);

            OpenRelease(out var host, out var panel);
            if (host == null || panel == null)
            {
                Check(report, "startup.vivian.panel", false, "host/panel missing");
                return;
            }

            InvokePrivate(panel, "Awake");
            InvokePrivate(panel, "Start");
            var logs = new List<string>();
            CaptureLogs(logs, () =>
                host.LoadForTest(weian, weianModel3, "startup-vivian-stale", "StartupVivianStale"));
            var expressions = host.GetComponent<PetExpressions>();
            var idleMotion = host.GetComponent<PetIdleMotion>();
            var cleaned = expressions != null && expressions.ManualNames.Count == 0
                && idleMotion != null && !idleMotion.IsManualAction
                && SettingsStore.Current.manualExpressions.Count == 0
                && SettingsStore.Current.manualMotion == string.Empty
                && !GetBool(panel, "_startupManualRestorePending");
            var disk = SettingsStore.LoadFrom(path);
            var diskCleaned = disk != null && disk.manualExpressions.Count == 0
                && disk.manualMotion == string.Empty;
            var noStaleManual = !logs.Any(l => l.Contains("manual add name=体型2"));
            var restoreLog = logs.Any(l => l.Contains("CI_STARTUP_MANUAL_RESTORE expr=[] motion=[]"));
            Check(report, "startup.vivian.staleCleanup",
                cleaned && diskCleaned && noStaleManual && restoreLog,
                "manual=" + (expressions != null ? string.Join("+", expressions.ManualNames) : "null")
                + " motion=" + (idleMotion != null ? idleMotion.CurrentAction : "null")
                + " diskCleaned=" + diskCleaned + " noStaleManual=" + noStaleManual
                + " restoreLog=" + restoreLog);

            logs.Clear();
            CaptureLogs(logs, () =>
                host.LoadForTest(dafeiyu, dafeiyuModel3, "startup-vivian-to-bigfish", "AfterVivian"));
            var noReplay = expressions.ManualNames.Count == 0
                && idleMotion != null && !idleMotion.IsManualAction
                && SettingsStore.Current.manualExpressions.Count == 0
                && SettingsStore.Current.manualMotion == string.Empty
                && !logs.Any(l => l.Contains("manual add name=体型2")
                    || l.Contains("manual set=体型2"));
            var diskAfter = SettingsStore.LoadFrom(path);
            var diskAfterOk = diskAfter != null && diskAfter.manualExpressions.Count == 0
                && diskAfter.manualMotion == string.Empty;
            Check(report, "startup.vivian.switchNoReplay", noReplay && diskAfterOk,
                "manual=" + string.Join("+", expressions.ManualNames)
                + " motion=" + (idleMotion != null ? idleMotion.CurrentAction : "null")
                + " diskAfterOk=" + diskAfterOk);
            host.DestroyLoadedModel();
        }

        private static void VivianStaleExpressionOnlyCleanupCase(TestReport report, string workDir,
            string weian, string weianModel3)
        {
            var path = Path.Combine(workDir, "vivian-stale-expression-only.json");
            var settings = SettingsStore.CreateDefaults();
            settings.autoMode = false;
            settings.manualExpressions = new List<string> { "体型2" };
            settings.manualMotion = string.Empty;
            SetupSettings(path, settings);

            OpenRelease(out var host, out var panel);
            if (host == null || panel == null)
            {
                Check(report, "startup.vivianExprOnly.panel", false, "host/panel missing");
                return;
            }

            InvokePrivate(panel, "Awake");
            InvokePrivate(panel, "Start");
            var logs = new List<string>();
            CaptureLogs(logs, () =>
                host.LoadForTest(weian, weianModel3, "startup-vivian-expr-only", "VivianExprOnly"));
            var expressions = host.GetComponent<PetExpressions>();
            var idleMotion = host.GetComponent<PetIdleMotion>();
            var disk = SettingsStore.LoadFrom(path);
            var runtimeCleaned = expressions != null && expressions.ManualNames.Count == 0
                && idleMotion != null && !idleMotion.IsManualAction;
            var memoryCleaned = SettingsStore.Current.manualExpressions != null
                && SettingsStore.Current.manualExpressions.Count == 0
                && SettingsStore.Current.manualMotion == string.Empty;
            var diskCleaned = disk != null && disk.manualExpressions != null
                && disk.manualExpressions.Count == 0 && disk.manualMotion == string.Empty;
            var restoreLog = logs.Any(l => l.Contains("CI_STARTUP_MANUAL_RESTORE expr=[] motion=[]"));
            Check(report, "startup.vivianExprOnly.diskCleaned",
                runtimeCleaned && memoryCleaned && diskCleaned && restoreLog
                    && !GetBool(panel, "_startupManualRestorePending"),
                "runtime=" + (expressions != null ? string.Join("+", expressions.ManualNames) : "null")
                + " memory=[" + (SettingsStore.Current.manualExpressions != null
                    ? string.Join("+", SettingsStore.Current.manualExpressions) : "null")
                + "] disk=[" + (disk != null && disk.manualExpressions != null
                    ? string.Join("+", disk.manualExpressions) : "null")
                + "] diskMotion=[" + (disk != null ? disk.manualMotion : "null")
                + "] restoreLog=" + restoreLog);
            host.DestroyLoadedModel();
        }

        private static void ToggleExpressionRewriteCase(TestReport report, string workDir,
            string dafeiyu, string dafeiyuModel3)
        {
            var path = Path.Combine(workDir, "toggle-rewrite.json");
            var settings = SettingsStore.CreateDefaults();
            settings.autoMode = true;
            SetupSettings(path, settings);

            OpenRelease(out var host, out var panel);
            if (host == null || panel == null)
            {
                Check(report, "manual.toggle.panel", false, "host/panel missing");
                return;
            }

            InvokePrivate(panel, "Awake");
            InvokePrivate(panel, "Start");
            var loadOk = host.LoadForTest(dafeiyu, dafeiyuModel3, "toggle-bigfish", "ToggleBigfish");
            var expressions = host.GetComponent<PetExpressions>();
            if (!loadOk || expressions == null)
            {
                Check(report, "manual.toggle.load", false, "load=" + loadOk);
                return;
            }

            panel.Open();
            // 旧持久化脏名不应在 Toggle 时继续叠加
            SettingsStore.Current.autoMode = true;
            SettingsStore.Current.manualExpressions.Clear();
            SettingsStore.Current.manualExpressions.Add("体型2");
            SettingsStore.Current.manualMotion = string.Empty;
            var click1 = panel.ClickExpressionChip("爱心眼");
            var runtime1 = string.Join("+", expressions.ManualNames);
            var settings1 = string.Join("+", SettingsStore.Current.manualExpressions);
            var disk1 = SettingsStore.LoadFrom(path);
            var ok1 = click1 && runtime1 == "爱心眼" && settings1 == "爱心眼"
                && !SettingsStore.Current.autoMode
                && disk1 != null && string.Join("+", disk1.manualExpressions) == "爱心眼";
            Check(report, "manual.toggle.overwritesSettings", ok1,
                "clicked=" + click1 + " runtime=[" + runtime1 + "] settings=[" + settings1
                + "] auto=" + SettingsStore.Current.autoMode
                + " disk=[" + (disk1 != null ? string.Join("+", disk1.manualExpressions) : "null") + "]");

            var click2 = panel.ClickExpressionChip("爱心眼");
            var runtime2 = string.Join("+", expressions.ManualNames);
            var settings2 = string.Join("+", SettingsStore.Current.manualExpressions);
            var disk2 = SettingsStore.LoadFrom(path);
            var ok2 = click2 && runtime2 == string.Empty && settings2 == string.Empty
                && disk2 != null && disk2.manualExpressions.Count == 0;
            Check(report, "manual.toggle.unselectClears", ok2,
                "clicked=" + click2 + " runtime=[" + runtime2 + "] settings=[" + settings2 + "]");

            panel.ClickExpressionChip("体型2");
            panel.ClickExpressionChip("体型1");
            var runtime3 = string.Join("+", expressions.ManualNames);
            var settings3 = string.Join("+", SettingsStore.Current.manualExpressions);
            var ok3 = runtime3 == "体型1" && settings3 == "体型1";
            Check(report, "manual.toggle.mutexAligned", ok3,
                "runtime=[" + runtime3 + "] settings=[" + settings3 + "]");
            host.DestroyLoadedModel();
        }

        [Serializable]
        private sealed class QualityModelMeta
        {
            public string id;
            public string displayName;
            public string model3;
        }

        private static void QualityReloadKeepsManualCase(TestReport report, string workDir,
            string dafeiyu, string dafeiyuModel3, string weian, string weianModel3)
        {
            var path = Path.Combine(workDir, "quality-reload.json");
            var settings = SettingsStore.CreateDefaults();
            settings.autoMode = true;
            SetupSettings(path, settings);

            const string qualityId = "startupfix-quality-bigfish";
            var modelsRoot = Path.Combine(Application.persistentDataPath, "models");
            var hadModelsRoot = Directory.Exists(modelsRoot);
            var qualityDir = Path.Combine(modelsRoot, qualityId);
            ModelHost host = null;
            ModelHost restartHost = null;
            try
            {
                PrepareQualityModel(dafeiyu, dafeiyuModel3, qualityId, qualityDir);
                OpenRelease(out host, out var panel);
                if (host == null || panel == null)
                {
                    Check(report, "quality.reload.panel", false, "host/panel missing");
                    return;
                }

                InvokePrivate(panel, "Awake");
                InvokePrivate(panel, "Start");
                var loadOk = host.LoadForTest(dafeiyu, dafeiyuModel3, qualityId, "QualityBigfish");
                var expressions = host.GetComponent<PetExpressions>();
                var idleMotion = host.GetComponent<PetIdleMotion>();
                if (!loadOk || expressions == null || idleMotion == null)
                {
                    Check(report, "quality.reload.load", false, "load=" + loadOk);
                    return;
                }

                panel.Open();
                var chipOk = panel.ClickExpressionChip("爱心眼");
                panel.SelectAction("脱捕");
                var beforeDisk = SettingsStore.LoadFrom(path);
                Check(report, "quality.reload.manualPicked",
                    chipOk && string.Join("+", expressions.ManualNames) == "爱心眼"
                        && idleMotion.IsManualAction && idleMotion.CurrentAction == "脱捕"
                        && beforeDisk != null && beforeDisk.autoMode == false
                        && beforeDisk.manualExpressions != null
                        && string.Join("+", beforeDisk.manualExpressions) == "爱心眼"
                        && beforeDisk.manualMotion == "脱捕",
                    "chip=" + chipOk + " runtime=[" + string.Join("+", expressions.ManualNames)
                    + "] motion=" + idleMotion.CurrentAction
                    + " disk=[" + (beforeDisk != null && beforeDisk.manualExpressions != null
                        ? string.Join("+", beforeDisk.manualExpressions) : "null")
                    + "] diskMotion=[" + (beforeDisk != null ? beforeDisk.manualMotion : "null") + "]");

                var logs = new List<string>();
                var qualityClicked = false;
                CaptureLogs(logs, () => qualityClicked = ClickSegmentButton(panel, "画质", "高"));
                var afterQualityDisk = SettingsStore.LoadFrom(path);
                var afterQuality = SettingsStore.Current.quality == 2
                    && string.Join("+", expressions.ManualNames) == "爱心眼"
                    && expressions.IsManualSelected("爱心眼")
                    && idleMotion.IsManualAction && idleMotion.CurrentAction == "脱捕"
                    && SettingsStore.Current.autoMode == false
                    && SettingsStore.Current.manualExpressions != null
                    && string.Join("+", SettingsStore.Current.manualExpressions) == "爱心眼"
                    && SettingsStore.Current.manualMotion == "脱捕"
                    && afterQualityDisk != null && afterQualityDisk.quality == 2
                    && afterQualityDisk.autoMode == false
                    && afterQualityDisk.manualExpressions != null
                    && string.Join("+", afterQualityDisk.manualExpressions) == "爱心眼"
                    && afterQualityDisk.manualMotion == "脱捕"
                    && logs.Any(l => l.Contains("CI_INTERNAL_RELOAD_MANUAL expr=[爱心眼] motion=[脱捕]"))
                    && logs.Any(l => l.Contains("CI_M3HOST_SWITCH ok id=" + qualityId));
                Check(report, "quality.reload.keepsManualAndDisk", qualityClicked && afterQuality,
                    "clicked=" + qualityClicked
                    + " quality=" + SettingsStore.Current.quality
                    + " runtime=[" + string.Join("+", expressions.ManualNames) + "]"
                    + " motion=" + idleMotion.CurrentAction
                    + " settings=[" + (SettingsStore.Current.manualExpressions != null
                        ? string.Join("+", SettingsStore.Current.manualExpressions) : "null")
                    + "] disk=[" + (afterQualityDisk != null && afterQualityDisk.manualExpressions != null
                        ? string.Join("+", afterQualityDisk.manualExpressions) : "null")
                    + "] reloadLog=" + logs.Any(l => l.Contains("CI_INTERNAL_RELOAD_MANUAL"))
                    + " switchLog=" + logs.Any(l => l.Contains("CI_M3HOST_SWITCH ok id=" + qualityId)));

                OpenRelease(out restartHost, out var restartPanel);
                if (restartHost == null || restartPanel == null)
                {
                    Check(report, "quality.restart.panel", false, "host/panel missing");
                    return;
                }

                SettingsStore.SetFilePathForTest(path);
                SettingsStore.EnsureLoaded();
                InvokePrivate(restartPanel, "Awake");
                var restartLogs = new List<string>();
                CaptureLogs(restartLogs, () => InvokePrivate(restartPanel, "Start"));
                CaptureLogs(restartLogs, () =>
                    restartHost.LoadForTest(dafeiyu, dafeiyuModel3, qualityId, "QualityRestart"));
                var restartExpressions = restartHost.GetComponent<PetExpressions>();
                var restartIdle = restartHost.GetComponent<PetIdleMotion>();
                var restartOk = SettingsStore.Current.quality == 2
                    && restartExpressions != null && restartExpressions.IsManualSelected("爱心眼")
                    && restartIdle != null && restartIdle.IsManualAction
                    && restartIdle.CurrentAction == "脱捕"
                    && SettingsStore.Current.manualExpressions != null
                    && string.Join("+", SettingsStore.Current.manualExpressions) == "爱心眼"
                    && SettingsStore.Current.manualMotion == "脱捕"
                    && restartLogs.Any(l => l.Contains("CI_STARTUP_MANUAL_RESTORE expr=[爱心眼] motion=[脱捕]"));
                Check(report, "quality.reload.restartRestores", restartOk,
                    "quality=" + SettingsStore.Current.quality
                    + " runtime=[" + (restartExpressions != null
                        ? string.Join("+", restartExpressions.ManualNames) : "null")
                    + "] motion=" + (restartIdle != null ? restartIdle.CurrentAction : "null")
                    + " settings=[" + (SettingsStore.Current.manualExpressions != null
                        ? string.Join("+", SettingsStore.Current.manualExpressions) : "null")
                    + "] disk=[" + (SettingsStore.LoadFrom(path).manualExpressions != null
                        ? string.Join("+", SettingsStore.LoadFrom(path).manualExpressions) : "null")
                    + "] restoreLog=" + restartLogs.Any(l => l.Contains("CI_STARTUP_MANUAL_RESTORE")));

                var switchLogs = new List<string>();
                var switched = false;
                CaptureLogs(switchLogs, () =>
                    switched = restartHost.LoadForTest(weian, weianModel3, "quality-user-switch", "UserSwitch"));
                var diskAfterSwitch = SettingsStore.LoadFrom(path);
                var clearedAfterSwitch = switched
                    && restartExpressions.ManualNames.Count == 0
                    && restartIdle != null && !restartIdle.IsManualAction
                    && SettingsStore.Current.manualExpressions.Count == 0
                    && SettingsStore.Current.manualMotion == string.Empty
                    && diskAfterSwitch != null && diskAfterSwitch.manualExpressions.Count == 0
                    && diskAfterSwitch.manualMotion == string.Empty;
                var switchedBack = restartHost.LoadForTest(dafeiyu, dafeiyuModel3,
                    "quality-user-switch-back", "UserSwitchBack");
                var noReplay = switchedBack
                    && restartExpressions.ManualNames.Count == 0
                    && restartIdle != null && !restartIdle.IsManualAction
                    && SettingsStore.Current.manualExpressions.Count == 0
                    && SettingsStore.Current.manualMotion == string.Empty
                    && !switchLogs.Any(l => l.Contains("CI_STARTUP_MANUAL_RESTORE"));
                Check(report, "quality.reload.userSwitchStillClears", clearedAfterSwitch && noReplay,
                    "switched=" + switched + " cleared=" + clearedAfterSwitch
                    + " back=" + switchedBack + " noReplay=" + noReplay
                    + " manual=" + string.Join("+", restartExpressions.ManualNames)
                    + " motion=" + (restartIdle != null ? restartIdle.CurrentAction : "null"));
            }
            finally
            {
                if (restartHost != null) restartHost.DestroyLoadedModel();
                else if (host != null) host.DestroyLoadedModel();
                try
                {
                    if (Directory.Exists(qualityDir)) Directory.Delete(qualityDir, true);
                    if (!hadModelsRoot && Directory.Exists(modelsRoot)
                        && Directory.GetFileSystemEntries(modelsRoot).Length == 0)
                    {
                        Directory.Delete(modelsRoot);
                    }
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[StartupRestoreSelfTest] 清理临时模型失败：" + e.Message);
                }
            }
        }

        private static void PrepareQualityModel(string packageDir, string model3,
            string id, string dest)
        {
            if (Directory.Exists(dest)) Directory.Delete(dest, true);
            CopyDirectory(packageDir, dest);
            var meta = new QualityModelMeta
            {
                id = id,
                displayName = "QualityBigfish",
                model3 = Path.GetFileName(model3)
            };
            File.WriteAllText(Path.Combine(dest, "meta.json"),
                JsonUtility.ToJson(meta, true), new UTF8Encoding(false));
        }

        private static void CopyDirectory(string source, string dest)
        {
            Directory.CreateDirectory(dest);
            foreach (var file in Directory.GetFiles(source))
            {
                File.Copy(file, Path.Combine(dest, Path.GetFileName(file)), true);
            }

            foreach (var directory in Directory.GetDirectories(source))
            {
                CopyDirectory(directory, Path.Combine(dest, Path.GetFileName(directory)));
            }
        }

        private static void QualityReloadFailureKeepsSettingsCase(TestReport report, string workDir,
            string dafeiyu, string dafeiyuModel3, string weian, string weianModel3)
        {
            var path = Path.Combine(workDir, "quality-reload-failure.json");
            var settings = SettingsStore.CreateDefaults();
            settings.autoMode = true;
            SetupSettings(path, settings);

            OpenRelease(out var host, out var panel);
            if (host == null || panel == null)
            {
                Check(report, "quality.failure.panel", false, "host/panel missing");
                return;
            }

            InvokePrivate(panel, "Awake");
            InvokePrivate(panel, "Start");
            var loadOk = host.LoadForTest(dafeiyu, dafeiyuModel3,
                "quality-missing-id", "QualityMissing");
            var expressions = host.GetComponent<PetExpressions>();
            var idleMotion = host.GetComponent<PetIdleMotion>();
            if (!loadOk || expressions == null || idleMotion == null)
            {
                Check(report, "quality.failure.load", false, "load=" + loadOk);
                return;
            }

            panel.Open();
            panel.ClickExpressionChip("爱心眼");
            panel.SelectAction("脱捕");
            var logs = new List<string>();
            var clicked = false;
            CaptureLogs(logs, () => clicked = ClickSegmentButton(panel, "画质", "高"));
            var disk = SettingsStore.LoadFrom(path);
            var preserved = clicked
                && SettingsStore.Current.manualExpressions != null
                && string.Join("+", SettingsStore.Current.manualExpressions) == "爱心眼"
                && SettingsStore.Current.manualMotion == "脱捕"
                && SettingsStore.Current.autoMode == false
                && SettingsStore.Current.quality == 1
                && disk != null && disk.manualExpressions != null
                && string.Join("+", disk.manualExpressions) == "爱心眼"
                && disk.manualMotion == "脱捕"
                && disk.quality == 1
                && panel.SwitchErrorCardVisibleForTest
                && panel.SwitchErrorCardTextForTest.Contains("画质切换失败")
                && !logs.Any(l => l.Contains("CI_INTERNAL_RELOAD_MANUAL"))
                && logs.Any(l => l.Contains("CI_M3HOST_SWITCH fail id=quality-missing-id"));
            Check(report, "quality.reload.failureKeepsSettings", preserved,
                "clicked=" + clicked
                + " memory=[" + (SettingsStore.Current.manualExpressions != null
                    ? string.Join("+", SettingsStore.Current.manualExpressions) : "null")
                + "] memoryMotion=[" + SettingsStore.Current.manualMotion
                + "] autoMode=" + SettingsStore.Current.autoMode
                + " quality=" + SettingsStore.Current.quality
                + " disk=[" + (disk != null && disk.manualExpressions != null
                    ? string.Join("+", disk.manualExpressions) : "null")
                + "] diskMotion=[" + (disk != null ? disk.manualMotion : "null")
                + "] switchFail=" + logs.Any(l => l.Contains("CI_M3HOST_SWITCH fail"))
                + " reloadApplied=" + logs.Any(l => l.Contains("CI_INTERNAL_RELOAD_MANUAL")));
            panel.CloseSwitchErrorForTest();

            // 失败收尾后用户主动切模型仍按 B 清空，不被内部重载状态卡住
            var switchLogs = new List<string>();
            var switched = false;
            CaptureLogs(switchLogs, () =>
                switched = host.LoadForTest(weian, weianModel3, "quality-failure-switch", "FailureSwitch"));
            var diskAfter = SettingsStore.LoadFrom(path);
            var cleared = switched
                && expressions.ManualNames.Count == 0
                && !idleMotion.IsManualAction
                && SettingsStore.Current.manualExpressions.Count == 0
                && SettingsStore.Current.manualMotion == string.Empty
                && diskAfter != null && diskAfter.manualExpressions.Count == 0
                && diskAfter.manualMotion == string.Empty;
            Check(report, "quality.reload.failureThenUserSwitchClears", cleared,
                "switched=" + switched
                + " manual=" + string.Join("+", expressions.ManualNames)
                + " motion=" + idleMotion.CurrentAction
                + " disk=[" + (diskAfter != null && diskAfter.manualExpressions != null
                    ? string.Join("+", diskAfter.manualExpressions) : "null")
                + "] diskMotion=[" + (diskAfter != null ? diskAfter.manualMotion : "null") + "]");
            host.DestroyLoadedModel();
        }

        private static bool ClickSegmentButton(SettingsPanel panel, string title, string label)
        {
            var field = typeof(SettingsPanel).GetField("_segments",
                BindingFlags.Instance | BindingFlags.NonPublic);
            var list = field != null ? field.GetValue(panel) as System.Collections.IList : null;
            if (list == null)
            {
                return false;
            }

            foreach (var item in list)
            {
                if (item == null) continue;
                var type = item.GetType();
                var titleField = type.GetField("Title");
                if (titleField == null) continue;
                if ((titleField.GetValue(item) as string) != title) continue;
                var texts = type.GetField("Texts")?.GetValue(item) as UnityEngine.UI.Text[];
                var buttons = type.GetField("Buttons")?.GetValue(item) as UnityEngine.UI.Image[];
                if (texts == null || buttons == null || texts.Length != buttons.Length) return false;
                for (var i = 0; i < texts.Length; i++)
                {
                    if (texts[i] == null || buttons[i] == null || texts[i].text != label) continue;
                    var button = buttons[i].GetComponent<UnityEngine.UI.Button>();
                    if (button == null) return false;
                    button.onClick.Invoke();
                    return true;
                }
            }

            return false;
        }

        private static void SetManualWritebackAndChatterCase(TestReport report, string workDir,
            string dafeiyu, string dafeiyuModel3)
        {
            var path = Path.Combine(workDir, "set-manual-chatter.json");
            var settings = SettingsStore.CreateDefaults();
            settings.autoMode = true;
            SetupSettings(path, settings);

            OpenRelease(out var host, out var panel);
            if (host == null || panel == null)
            {
                Check(report, "manual.set.panel", false, "host/panel missing");
                return;
            }

            InvokePrivate(panel, "Awake");
            InvokePrivate(panel, "Start");
            var loadOk = host.LoadForTest(dafeiyu, dafeiyuModel3, "writeback-bigfish", "WritebackBigfish");
            var expressions = host.GetComponent<PetExpressions>();
            if (!loadOk || expressions == null)
            {
                Check(report, "manual.set.load", false, "load=" + loadOk);
                return;
            }

            expressions.SetManualExpressions(new[] { "体型2", "体型1", "不存在" });
            var runtime = string.Join("+", expressions.ManualNames);
            var settingsList = string.Join("+", SettingsStore.Current.manualExpressions);
            var ok = runtime == "体型1" && settingsList == "体型1";
            Check(report, "manual.set.writebackEffective", ok,
                "runtime=[" + runtime + "] settings=[" + settingsList + "]");

            SettingsStore.Save();
            var disk = SettingsStore.LoadFrom(path);
            var diskOk = disk != null && disk.manualExpressions != null
                && disk.manualExpressions.Count == 1 && disk.manualExpressions[0] == "体型1";
            Check(report, "manual.set.persistEffective", diskOk,
                "disk=[" + (disk != null ? string.Join("+", disk.manualExpressions) : "null") + "]");

            expressions.SetManualExpressions(new string[0]);
            var chatter = host.GetComponent<PetChatter>();
            if (chatter == null)
            {
                Check(report, "chatter.present", false, "missing PetChatter");
                host.DestroyLoadedModel();
                return;
            }

            var s = SettingsStore.Current;
            s.autoMode = true;
            s.bubbleEnabled = true;
            s.chatterEnabled = true;
            s.manualExpressions.Clear();
            s.manualExpressions.Add("体型2");
            var beforeCount = chatter.SayCount;
            var saidWithStaleSettings = chatter.SayOne();
            var staleOk = saidWithStaleSettings && chatter.SayCount == beforeCount + 1;

            expressions.AddManual("爱心眼");
            var saidWithManual = chatter.SayOne();
            var runtimeManualOk = !saidWithManual && chatter.SayCount == beforeCount + 1;
            expressions.RemoveManual("爱心眼");
            Check(report, "chatter.runtimeManualState", staleOk && runtimeManualOk,
                "staleSaid=" + saidWithStaleSettings + " staleCount=" + (chatter.SayCount - beforeCount)
                + " manualSaid=" + saidWithManual + " runtimeManual=" + expressions.ManualNames.Count);
            host.DestroyLoadedModel();
        }

        private static void SetupSettings(string path, PetSettings settings)
        {
            foreach (var suffix in new[] { "", ".bak", ".tmp", ".recover-old" })
            {
                var p = path + suffix;
                if (File.Exists(p)) File.Delete(p);
            }

            SettingsStore.ResetTestHooks();
            SettingsStore.SetFilePathForTest(path);
            SettingsStore.SaveTo(settings, path);
            SettingsStore.SetFilePathForTest(path);
            SettingsStore.EnsureLoaded();
        }

        private static void OpenRelease(out ModelHost host, out SettingsPanel panel)
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            host = UnityEngine.Object.FindObjectOfType<ModelHost>();
            panel = UnityEngine.Object.FindObjectOfType<SettingsPanel>();
        }

        private static string ResolvePackage(string envKey, string fallback)
        {
            var env = Environment.GetEnvironmentVariable(envKey);
            return !string.IsNullOrEmpty(env) && Directory.Exists(env) ? env : fallback;
        }

        private static void CaptureLogs(List<string> logs, Action action)
        {
            Application.LogCallback handler = (condition, stackTrace, type) =>
            {
                if (logs != null && condition != null) logs.Add(condition);
            };
            Application.logMessageReceived += handler;
            try
            {
                action();
            }
            finally
            {
                Application.logMessageReceived -= handler;
            }
        }

        private static bool GetBool(object target, string fieldName)
        {
            var field = target.GetType().GetField(fieldName,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            return field != null && (bool)field.GetValue(target);
        }

        private static void InvokePrivate(object target, string methodName)
        {
            var method = target.GetType().GetMethod(methodName,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (method == null) throw new MissingMethodException(target.GetType().Name, methodName);
            method.Invoke(target, null);
        }

        private static void Check(TestReport report, string name, bool pass, string detail)
        {
            report.cases.Add(new CaseResult { name = name, pass = pass, detail = detail });
            Debug.Log("CI_STARTUP_RESTORE_CASE " + name + " ok=" + pass + " " + detail);
        }
    }
}
