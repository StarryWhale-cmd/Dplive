using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DeskPet;
using UnityEditor;
using UnityEngine;

namespace DeskPet.EditorTools
{
    /// <summary>
    /// P2-2：SettingsStore 原子写、备份失败、临时文件清理与损坏备份恢复自检。
    /// </summary>
    public static class SettingsStoreSelfTest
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

        public static void Run()
        {
            var outDir = Path.Combine(Application.dataPath, "..", "Logs", "ci");
            Directory.CreateDirectory(outDir);
            var workDir = Path.Combine(outDir, "settings-store-tests");
            if (Directory.Exists(workDir)) Directory.Delete(workDir, true);
            Directory.CreateDirectory(workDir);

            var report = new TestReport { startedAt = DateTime.UtcNow.ToString("o"), workDir = workDir };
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
                if (Directory.Exists(workDir))
                {
                    Directory.Delete(workDir, true);
                }
            }

            report.finishedAt = DateTime.UtcNow.ToString("o");
            report.total = report.cases.Count;
            report.passed = 0;
            report.failed = 0;
            foreach (var item in report.cases)
            {
                if (item.pass) report.passed++;
                else report.failed++;
            }

            var jsonPath = Path.Combine(outDir, "settings-store-selftest.json");
            File.WriteAllText(jsonPath, JsonUtility.ToJson(report, true), new UTF8Encoding(false));
            Debug.Log("CI_SETTINGS_STORE_RESULT ok=" + (report.failed == 0)
                + " total=" + report.total
                + " passed=" + report.passed
                + " failed=" + report.failed
                + " json=" + jsonPath);
            if (report.failed > 0)
            {
                foreach (var item in report.cases)
                {
                    if (!item.pass) Debug.LogError("CI_SETTINGS_STORE_FAIL " + item.name + " " + item.detail);
                }

                if (Application.isBatchMode) EditorApplication.Exit(2);
                return;
            }

            if (Application.isBatchMode) EditorApplication.Exit(0);
        }

        private static void RunCases(TestReport report, string workDir)
        {
            NormalSaveSaveCase(report, workDir);
            ReplaceFailFallbackCase(report, workDir);
            DeleteBackupFailCase(report, workDir);
            MoveBackupFailCase(report, workDir);
            MoveMainFailRollbackCase(report, workDir);
            RollbackFailRecoverCase(report, workDir);
            CorruptMainRecoverCase(report, workDir);
            RecoveryWriteFailCase(report, workDir);
            RecoveryMoveFailCase(report, workDir);
            LegacyAlarmsIgnoredCase(report, workDir);
            IdleSmileSuppressionCase(report, workDir);
            PositionOffsetCase(report, workDir);
            StageGestureMathCase(report);
        }

        private static PetSettings Make(string active, int quality, string motion, params string[] expressions)
        {
            var settings = SettingsStore.CreateDefaults();
            settings.activeModelId = active;
            settings.quality = quality;
            settings.manualMotion = motion;
            settings.manualExpressions = new List<string>(expressions ?? new string[0]);
            return settings;
        }

        private static string ResetPath(string workDir, string name)
        {
            var path = Path.Combine(workDir, name + ".json");
            DeleteIfExists(path);
            DeleteIfExists(path + ".bak");
            DeleteIfExists(path + ".tmp");
            DeleteIfExists(path + ".recover-old");
            SettingsStore.ResetTestHooks();
            return path;
        }

        private static void DeleteIfExists(string path)
        {
            if (File.Exists(path)) File.Delete(path);
        }

        private static bool NoTemp(string path)
        {
            return !File.Exists(path + ".tmp") && !File.Exists(path + ".recover-old");
        }

        private static int QualityOf(string path)
        {
            return SettingsStore.LoadFrom(path).quality;
        }

        private static void NormalSaveSaveCase(TestReport report, string workDir)
        {
            var path = ResetPath(workDir, "normal");
            SettingsStore.SaveTo(Make("", 0, "m1"), path);
            SettingsStore.SaveTo(Make("", 1, "m2"), path);
            var ok = File.Exists(path) && File.Exists(path + ".bak")
                && QualityOf(path) == 1 && QualityOf(path + ".bak") == 0 && NoTemp(path);
            Check(report, "normal.save", ok,
                "main=" + (File.Exists(path) ? QualityOf(path).ToString() : "missing")
                + " bak=" + (File.Exists(path + ".bak") ? QualityOf(path + ".bak").ToString() : "missing")
                + " tmp=" + File.Exists(path + ".tmp"));
        }

        private static void ReplaceFailFallbackCase(TestReport report, string workDir)
        {
            var path = ResetPath(workDir, "replace-fail");
            SettingsStore.SaveTo(Make("", 0, "before"), path);
            var replaceAttempted = false;
            SettingsStore.TestFailStep = step =>
            {
                if (step == "replace")
                {
                    replaceAttempted = true;
                    return true;
                }
                return false;
            };
            SettingsStore.SaveTo(Make("", 2, "after"), path);
            var ok = replaceAttempted && File.Exists(path) && File.Exists(path + ".bak")
                && QualityOf(path) == 2 && QualityOf(path + ".bak") == 0 && NoTemp(path);
            Check(report, "replace.failFallback", ok,
                "replaceAttempted=" + replaceAttempted
                + " main=" + (File.Exists(path) ? QualityOf(path).ToString() : "missing")
                + " bak=" + (File.Exists(path + ".bak") ? QualityOf(path + ".bak").ToString() : "missing")
                + " tmp=" + File.Exists(path + ".tmp"));
        }

        private static void DeleteBackupFailCase(TestReport report, string workDir)
        {
            var path = ResetPath(workDir, "delete-bak-fail");
            SettingsStore.SaveTo(Make("", 0, "old"), path);
            SettingsStore.TestFailStep = step => step == "replace";
            SettingsStore.SaveTo(Make("", 1, "current"), path);
            SettingsStore.TestFailStep = step => step == "replace" || step == "deleteBak";
            var warnings = new List<string>();
            CaptureWarnings(warnings, () => SettingsStore.SaveTo(Make("", 2, "new"), path));
            var ok = File.Exists(path) && File.Exists(path + ".bak")
                && QualityOf(path) == 1 && QualityOf(path + ".bak") == 0 && NoTemp(path)
                && WarningsContain(warnings, "原子写回退失败");
            Check(report, "backup.deleteFail", ok,
                "main=" + (File.Exists(path) ? QualityOf(path).ToString() : "missing")
                + " bak=" + (File.Exists(path + ".bak") ? QualityOf(path + ".bak").ToString() : "missing")
                + " tmp=" + File.Exists(path + ".tmp") + " warned=" + WarningsContain(warnings, "原子写回退失败"));
        }

        private static void MoveBackupFailCase(TestReport report, string workDir)
        {
            var path = ResetPath(workDir, "move-bak-fail");
            SettingsStore.SaveTo(Make("", 0, "old"), path);
            SettingsStore.TestFailStep = step => step == "replace" || step == "moveBak";
            var warnings = new List<string>();
            CaptureWarnings(warnings, () => SettingsStore.SaveTo(Make("", 2, "new"), path));
            var ok = File.Exists(path) && QualityOf(path) == 0 && !File.Exists(path + ".bak")
                && NoTemp(path) && WarningsContain(warnings, "原子写回退失败");
            Check(report, "backup.moveFailKeepsMain", ok,
                "mainExists=" + File.Exists(path)
                + " main=" + (File.Exists(path) ? QualityOf(path).ToString() : "missing")
                + " bakExists=" + File.Exists(path + ".bak")
                + " tmp=" + File.Exists(path + ".tmp") + " warned=" + WarningsContain(warnings, "原子写回退失败"));
        }

        private static void MoveMainFailRollbackCase(TestReport report, string workDir)
        {
            var path = ResetPath(workDir, "move-main-fail");
            SettingsStore.SaveTo(Make("", 0, "old"), path);
            SettingsStore.TestFailStep = step => step == "replace" || step == "moveMain";
            var warnings = new List<string>();
            CaptureWarnings(warnings, () => SettingsStore.SaveTo(Make("", 2, "new"), path));
            var ok = File.Exists(path) && QualityOf(path) == 0 && NoTemp(path)
                && WarningsContain(warnings, "原子写回退失败");
            Check(report, "state.moveMainFailRollback", ok,
                "mainExists=" + File.Exists(path)
                + " main=" + (File.Exists(path) ? QualityOf(path).ToString() : "missing")
                + " tmp=" + File.Exists(path + ".tmp") + " warned=" + WarningsContain(warnings, "原子写回退失败"));
        }

        private static void RollbackFailRecoverCase(TestReport report, string workDir)
        {
            var path = ResetPath(workDir, "rollback-fail");
            SettingsStore.SaveTo(Make("", 0, "old"), path);
            SettingsStore.TestFailStep = step => step == "replace" || step == "moveMain" || step == "rollback";
            var warnings = new List<string>();
            CaptureWarnings(warnings, () => SettingsStore.SaveTo(Make("", 2, "new"), path));
            var mainMissing = !File.Exists(path);
            var bakOk = File.Exists(path + ".bak") && QualityOf(path + ".bak") == 0;
            var warned = WarningsContain(warnings, "回退恢复主文件失败");
            SettingsStore.TestFailStep = null;
            var recovered = SettingsStore.LoadFrom(path);
            var ok = mainMissing && bakOk && NoTemp(path) && warned
                && recovered.quality == 0 && File.Exists(path) && QualityOf(path) == 0
                && File.Exists(path + ".bak") && QualityOf(path + ".bak") == 0;
            Check(report, "state.rollbackFailKeepsBakThenRecovers", ok,
                "mainMissing=" + mainMissing + " bakOk=" + bakOk
                + " warned=" + warned + " recovered=" + recovered.quality
                + " mainExists=" + File.Exists(path) + " tmp=" + File.Exists(path + ".tmp"));
        }

        private static void CorruptMainRecoverCase(TestReport report, string workDir)
        {
            var path = ResetPath(workDir, "corrupt-recover");
            SettingsStore.SaveTo(Make("", 0, "old"), path);
            SettingsStore.TestFailStep = step => step == "replace";
            SettingsStore.SaveTo(Make("", 2, "current"), path);
            SettingsStore.TestFailStep = null;
            File.WriteAllText(path, "{ broken json");
            var warnings = new List<string>();
            PetSettings loaded = null;
            CaptureWarnings(warnings, () => loaded = SettingsStore.LoadFrom(path));
            var mainRecovered = File.Exists(path) && QualityOf(path) == 0;
            var backupStill = File.Exists(path + ".bak") && QualityOf(path + ".bak") == 0;
            var ok = loaded != null && loaded.quality == 0 && mainRecovered && backupStill
                && NoTemp(path) && WarningsContain(warnings, "主设置损坏，已从备份恢复");
            Check(report, "corrupt.recoverFromBackup", ok,
                "loaded=" + (loaded != null ? loaded.quality.ToString() : "null")
                + " main=" + (File.Exists(path) ? QualityOf(path).ToString() : "missing")
                + " bak=" + (File.Exists(path + ".bak") ? QualityOf(path + ".bak").ToString() : "missing")
                + " tmp=" + File.Exists(path + ".tmp") + " recoverOld=" + File.Exists(path + ".recover-old")
                + " warned=" + WarningsContain(warnings, "主设置损坏，已从备份恢复"));
        }

        private static void RecoveryWriteFailCase(TestReport report, string workDir)
        {
            var path = ResetPath(workDir, "recovery-write-fail");
            SettingsStore.SaveTo(Make("", 0, "old"), path);
            SettingsStore.TestFailStep = step => step == "replace";
            SettingsStore.SaveTo(Make("", 2, "current"), path);
            SettingsStore.TestFailStep = null;
            File.WriteAllText(path, "{ broken json");
            SettingsStore.TestFailStep = step => step == "recoveryWriteTmp";
            var warnings = new List<string>();
            PetSettings loaded = null;
            CaptureWarnings(warnings, () => loaded = SettingsStore.LoadFrom(path));
            var ok = loaded != null && loaded.quality == 0
                && File.Exists(path) && File.ReadAllText(path) == "{ broken json"
                && File.Exists(path + ".bak") && QualityOf(path + ".bak") == 0
                && NoTemp(path) && WarningsContain(warnings, "从备份恢复主文件失败");
            Check(report, "recovery.writeFailKeepsMainAndBak", ok,
                "loaded=" + (loaded != null ? loaded.quality.ToString() : "null")
                + " mainCorrupt=" + (File.Exists(path) && File.ReadAllText(path) == "{ broken json")
                + " bakOk=" + (File.Exists(path + ".bak") && QualityOf(path + ".bak") == 0)
                + " tmp=" + File.Exists(path + ".tmp")
                + " warned=" + WarningsContain(warnings, "从备份恢复主文件失败"));
        }

        private static void RecoveryMoveFailCase(TestReport report, string workDir)
        {
            var path = ResetPath(workDir, "recovery-move-fail");
            SettingsStore.SaveTo(Make("", 0, "old"), path);
            SettingsStore.TestFailStep = step => step == "replace";
            SettingsStore.SaveTo(Make("", 2, "current"), path);
            SettingsStore.TestFailStep = null;
            File.WriteAllText(path, "{ broken json");
            SettingsStore.TestFailStep = step => step == "recoveryMoveMain";
            var warnings = new List<string>();
            PetSettings loaded = null;
            CaptureWarnings(warnings, () => loaded = SettingsStore.LoadFrom(path));
            var ok = loaded != null && loaded.quality == 0
                && File.Exists(path) && File.ReadAllText(path) == "{ broken json"
                && File.Exists(path + ".bak") && QualityOf(path + ".bak") == 0
                && NoTemp(path) && WarningsContain(warnings, "备份恢复替换主文件失败");
            Check(report, "recovery.moveFailRollsBack", ok,
                "loaded=" + (loaded != null ? loaded.quality.ToString() : "null")
                + " mainCorrupt=" + (File.Exists(path) && File.ReadAllText(path) == "{ broken json")
                + " bakOk=" + (File.Exists(path + ".bak") && QualityOf(path + ".bak") == 0)
                + " tmp=" + File.Exists(path + ".tmp") + " recoverOld=" + File.Exists(path + ".recover-old")
                + " warned=" + WarningsContain(warnings, "备份恢复替换主文件失败"));
        }

        private static void LegacyAlarmsIgnoredCase(TestReport report, string workDir)
        {
            var path = ResetPath(workDir, "legacy-alarms");
            var legacyJson = "{\n"
                + "  \"autoMode\": false,\n"
                + "  \"activeModelId\": \"legacy-model\",\n"
                + "  \"quality\": 2,\n"
                + "  \"manualMotion\": \"legacy-motion\",\n"
                + "  \"bubbleEnabled\": false,\n"
                + "  \"alarmsEnabled\": true,\n"
                + "  \"alarmsDone\": [\"lunch\", \"late\"]\n"
                + "}";
            File.WriteAllText(path, legacyJson, new UTF8Encoding(false));
            var loaded = SettingsStore.LoadFrom(path);
            var loadedOk = loaded != null
                && loaded.activeModelId == "legacy-model"
                && loaded.quality == 2
                && loaded.manualMotion == "legacy-motion"
                && !loaded.bubbleEnabled
                && !loaded.autoMode;
            SettingsStore.SaveTo(loaded, path);
            var saved = File.ReadAllText(path, Encoding.UTF8);
            var noFields = saved.IndexOf("\"alarmsEnabled\"", StringComparison.Ordinal) < 0
                && saved.IndexOf("\"alarmsDone\"", StringComparison.Ordinal) < 0;
            var reloaded = SettingsStore.LoadFrom(path);
            var preserved = reloaded != null
                && reloaded.activeModelId == "legacy-model"
                && reloaded.quality == 2
                && reloaded.manualMotion == "legacy-motion"
                && !reloaded.bubbleEnabled
                && !reloaded.autoMode;
            Check(report, "legacy.alarmsIgnored", loadedOk && noFields && preserved,
                "loaded=" + loadedOk + " savedNoAlarmFields=" + noFields
                + " preserved=" + preserved);

            var freshPath = ResetPath(workDir, "fresh-no-alarms");
            SettingsStore.SaveTo(Make("fresh-model", 1, "fresh-motion"), freshPath);
            var fresh = File.ReadAllText(freshPath, Encoding.UTF8);
            var freshClean = fresh.IndexOf("\"alarmsEnabled\"", StringComparison.Ordinal) < 0
                && fresh.IndexOf("\"alarmsDone\"", StringComparison.Ordinal) < 0
                && SettingsStore.LoadFrom(freshPath).activeModelId == "fresh-model";
            Check(report, "fresh.noAlarmFields", freshClean,
                "hasAlarms=" + (fresh.IndexOf("\"alarms", StringComparison.Ordinal) >= 0));
        }

        private static void IdleSmileSuppressionCase(TestReport report, string workDir)
        {
            var path = ResetPath(workDir, "legacy-idle-smile");
            var legacyJson = "{\"autoMode\":false,\"smileEnabled\":false,\"idleSmiles\":[\"尬笑\"]}";
            File.WriteAllText(path, legacyJson, new UTF8Encoding(false));
            var legacy = SettingsStore.LoadFrom(path);
            var legacyDefaultFalse = legacy != null && !legacy.idleSmileUserDisabled
                && !legacy.smileEnabled;
            SettingsStore.SaveTo(legacy, path);
            var savedJson = File.ReadAllText(path, Encoding.UTF8);
            var fieldWritten = savedJson.IndexOf("\"idleSmileUserDisabled\"", StringComparison.Ordinal) >= 0;
            var persisted = SettingsStore.LoadFrom(path);
            legacy.idleSmileUserDisabled = true;
            SettingsStore.SaveTo(legacy, path);
            var reloaded = SettingsStore.LoadFrom(path);
            var ok = legacyDefaultFalse && fieldWritten && persisted != null
                && !persisted.idleSmileUserDisabled
                && reloaded != null && reloaded.idleSmileUserDisabled;
            Check(report, "idleSmile.userDisabledLegacyAndPersist", ok,
                "legacyDefaultFalse=" + legacyDefaultFalse
                + " fieldWritten=" + fieldWritten
                + " reloaded=" + (reloaded != null && reloaded.idleSmileUserDisabled));
        }


        private static void PositionOffsetCase(TestReport report, string workDir)
        {
            var path = ResetPath(workDir, "position-offset");
            var defaults = SettingsStore.CreateDefaults();
            var defaultOk = Mathf.Abs(defaults.positionOffsetX) < 0.0001f
                && Mathf.Abs(defaults.positionOffsetY) < 0.0001f;

            var legacyJson = "{\"activeModelId\":\"legacy-offset\",\"zoom\":1.2}";
            File.WriteAllText(path, legacyJson, new UTF8Encoding(false));
            var legacy = SettingsStore.LoadFrom(path);
            var legacyOk = legacy != null
                && Mathf.Abs(legacy.positionOffsetX) < 0.0001f
                && Mathf.Abs(legacy.positionOffsetY) < 0.0001f
                && Mathf.Abs(legacy.zoom - 1.2f) < 0.0001f;

            var clamped = SettingsStore.CreateDefaults();
            clamped.positionOffsetX = 99f;
            clamped.positionOffsetY = -99f;
            clamped.zoom = 9f;
            SettingsStore.SaveTo(clamped, path);
            var clampedLoaded = SettingsStore.LoadFrom(path);
            var clampOk = clampedLoaded != null
                && Mathf.Abs(clampedLoaded.positionOffsetX - SettingsStore.PositionOffsetLimit) < 0.0001f
                && Mathf.Abs(clampedLoaded.positionOffsetY + SettingsStore.PositionOffsetLimit) < 0.0001f
                && Mathf.Abs(clampedLoaded.zoom - 2.6f) < 0.0001f;

            var roundTrip = SettingsStore.CreateDefaults();
            roundTrip.positionOffsetX = 0.35f;
            roundTrip.positionOffsetY = -0.2f;
            roundTrip.zoom = 1.75f;
            SettingsStore.SaveTo(roundTrip, path);
            var reloaded = SettingsStore.LoadFrom(path);
            var roundTripOk = reloaded != null
                && Mathf.Abs(reloaded.positionOffsetX - 0.35f) < 0.0001f
                && Mathf.Abs(reloaded.positionOffsetY + 0.2f) < 0.0001f
                && Mathf.Abs(reloaded.zoom - 1.75f) < 0.0001f;

            Check(report, "positionOffset.defaultAndLegacyZero", defaultOk && legacyOk,
                "default=" + defaultOk + " legacy=" + legacyOk);
            Check(report, "positionOffset.clampAndRoundTrip", clampOk && roundTripOk,
                "clamp=" + clampOk + " roundTrip=" + roundTripOk
                + " x=" + (reloaded != null ? reloaded.positionOffsetX.ToString("F3") : "?")
                + " y=" + (reloaded != null ? reloaded.positionOffsetY.ToString("F3") : "?"));

            var legacyBreathPath = Path.Combine(workDir, "breath-scale-legacy.json");
            var legacyBreath = SettingsStore.CreateDefaults();
            legacyBreath.breathScales = new List<ModelBreathScale>
            {
                new ModelBreathScale { modelId = string.Empty, scale = 0.1f },
                new ModelBreathScale { modelId = "model-a", scale = 0.3f }
            };
            SettingsStore.SaveTo(legacyBreath, legacyBreathPath);
            var legacyBreathLoaded = SettingsStore.LoadFrom(legacyBreathPath);
            var legacyKept = legacyBreathLoaded != null && legacyBreathLoaded.breathScales != null
                && legacyBreathLoaded.breathScales.Count == 2
                && Mathf.Abs(legacyBreathLoaded.GetBreathScale(string.Empty) - 0.1f) < 0.0001f
                && Mathf.Abs(legacyBreathLoaded.GetBreathScale("model-a") - 0.3f) < 0.0001f;
            if (legacyBreathLoaded != null)
            {
                legacyBreathLoaded.SetBreathScale("model-a", 1f);
                legacyKept = legacyKept && legacyBreathLoaded.breathScales.Count == 1
                    && Mathf.Abs(legacyBreathLoaded.GetBreathScale(string.Empty) - 0.1f) < 0.0001f
                    && Mathf.Abs(legacyBreathLoaded.GetBreathScale("model-a") - 1f) < 0.0001f;
            }
            Check(report, "breath.scale.keepLegacyEmptyEntry", legacyKept,
                "loaded=" + (legacyBreathLoaded != null && legacyBreathLoaded.breathScales != null
                    ? legacyBreathLoaded.breathScales.Count : -1));

            var breathPath = Path.Combine(workDir, "breath-scale.json");
            var breathSettings = SettingsStore.CreateDefaults();
            var breathDefault = Mathf.Abs(breathSettings.GetBreathScale("model-a") - 1f) < 0.0001f;
            breathSettings.SetBreathScale("model-a", 0.35f);
            breathSettings.SetBreathScale("model-b", 1.2f);
            breathSettings.SetBreathScale("model-c", 0.01f);
            var breathSetOk = Mathf.Abs(breathSettings.GetBreathScale("model-a") - 0.35f) < 0.0001f
                && Mathf.Abs(breathSettings.GetBreathScale("model-b") - 1.2f) < 0.0001f
                && Mathf.Abs(breathSettings.GetBreathScale("model-c") - PetBreath.MinScale) < 0.0001f
                && Mathf.Abs(breathSettings.GetBreathScale("model-d") - 1f) < 0.0001f;
            breathSettings.activeModelId = "model-b";
            SettingsStore.SaveTo(breathSettings, breathPath);
            var breathReloaded = SettingsStore.LoadFrom(breathPath);
            var breathReloadOk = breathReloaded != null
                && Mathf.Abs(breathReloaded.GetBreathScale("model-a") - 0.35f) < 0.0001f
                && Mathf.Abs(breathReloaded.GetBreathScale("model-b") - 1.2f) < 0.0001f
                && Mathf.Abs(breathReloaded.GetBreathScale("model-c") - PetBreath.MinScale) < 0.0001f
                && Mathf.Abs(breathReloaded.GetBreathScale("model-d") - 1f) < 0.0001f;
            if (breathReloaded != null)
            {
                breathReloaded.SetBreathScale("model-a", 1f);
                var breathReset = Mathf.Abs(breathReloaded.GetBreathScale("model-a") - 1f) < 0.0001f
                    && Mathf.Abs(breathReloaded.GetBreathScale("model-b") - 1.2f) < 0.0001f
                    && breathReloaded.breathScales != null && breathReloaded.breathScales.Count == 2;
                Check(report, "breath.scale.defaultClampPersistIsolation",
                    breathDefault && breathSetOk && breathReloadOk && breathReset,
                    "default=" + breathDefault + " set=" + breathSetOk + " reload=" + breathReloadOk
                    + " reset=" + breathReset);
            }
            else
            {
                Check(report, "breath.scale.defaultClampPersistIsolation", false, "reload=null");
            }
        }

        private static void StageGestureMathCase(TestReport report)
        {
            var view = new Rect(-5f, -10f, 10f, 20f);
            var model = new Bounds(Vector3.zero, new Vector3(4f, 12f, 0f));
            var zero = StageGestureMath.ClampOffsetNormalized(model, view, Vector2.zero);
            var zeroOk = Mathf.Abs(zero.x) < 0.0001f && Mathf.Abs(zero.y) < 0.0001f;

            var far = StageGestureMath.ClampOffsetNormalized(model, view, new Vector2(9f, -9f));
            var moved = new Bounds(
                model.center + new Vector3(far.x * view.width, far.y * view.height, 0f), model.size);
            var interW = Mathf.Min(moved.max.x, view.xMax) - Mathf.Max(moved.min.x, view.xMin);
            var interH = Mathf.Min(moved.max.y, view.yMax) - Mathf.Max(moved.min.y, view.yMin);
            var minW = Mathf.Min(model.size.x * StageGestureMath.MinVisibleFraction,
                view.width * StageGestureMath.MaxVisibleViewFraction);
            var minH = Mathf.Min(model.size.y * StageGestureMath.MinVisibleFraction,
                view.height * StageGestureMath.MaxVisibleViewFraction);
            var keepVisible = interW >= minW - 0.001f && interH >= minH - 0.001f
                && Mathf.Abs(far.x) < 9f && Mathf.Abs(far.y) < 9f
                && Mathf.Abs(far.x) <= StageGestureMath.OffsetLimit + 0.0001f
                && Mathf.Abs(far.y) <= StageGestureMath.OffsetLimit + 0.0001f;
            var mid = StageGestureMath.ClampOffsetNormalized(model, view, new Vector2(0.05f, -0.03f));
            var midOk = Mathf.Abs(mid.x - 0.05f) < 0.0001f && Mathf.Abs(mid.y + 0.03f) < 0.0001f;
            Check(report, "gestureMath.clampKeepsVisibleHitArea", zeroOk && keepVisible && midOk,
                "zero=" + zeroOk + " keep=" + keepVisible + " mid=" + midOk
                + " far=" + far.x.ToString("F3") + "," + far.y.ToString("F3")
                + " inter=" + interW.ToString("F2") + "x" + interH.ToString("F2")
                + " min=" + minW.ToString("F2") + "x" + minH.ToString("F2"));
        }

        private static void CaptureWarnings(List<string> warnings, Action action)
        {
            Application.LogCallback handler = (condition, stackTrace, type) =>
            {
                if (type == LogType.Warning || type == LogType.Error || type == LogType.Exception)
                {
                    warnings.Add(condition);
                }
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

        private static bool WarningsContain(List<string> warnings, string token)
        {
            if (warnings == null) return false;
            foreach (var warning in warnings)
            {
                if (warning != null && warning.IndexOf(token, StringComparison.Ordinal) >= 0)
                {
                    return true;
                }
            }
            return false;
        }

        private static void Check(TestReport report, string name, bool pass, string detail)
        {
            report.cases.Add(new CaseResult { name = name, pass = pass, detail = detail });
            Debug.Log("CI_SETTINGS_STORE_CASE " + name + " ok=" + pass + " " + detail);
        }
    }
}
