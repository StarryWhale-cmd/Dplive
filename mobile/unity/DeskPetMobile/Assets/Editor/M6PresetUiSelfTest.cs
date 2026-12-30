using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using DeskPet;
using DeskPet.Import;
using DeskPet.UI;
using Live2D.Cubism.Core;
using Live2D.Cubism.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace DeskPet.EditorTools
{
    /// <summary>
    /// M6 P1-3/P1-4 UI 自检：预设分组/列表/空态/缺失/5 步向导/预览不落盘/
    /// InputField 校验/返回键层级/编辑重命名/删除 active/切模型取消。
    /// </summary>
    public static class M6PresetUiSelfTest
    {
        private const string PortraitScene = "Assets/Scenes/PetPortrait.unity";
        private const string ReleasePortraitScene = "Assets/Scenes/Release/PetPortraitRelease.unity";

        [Serializable]
        private sealed class TestCase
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
            public int passed;
            public int failed;
            public List<TestCase> cases = new List<TestCase>();
        }

        private sealed class UiClock
        {
            public float Now = 100f;
        }

        private static readonly TestReport Report = new TestReport();
        private static readonly List<string> PresetLogs = new List<string>();

        private static void OnPresetLog(string condition, string stackTrace, LogType type)
        {
            if (!string.IsNullOrEmpty(condition) && condition.StartsWith("CI_PRESET", StringComparison.Ordinal))
            {
                PresetLogs.Add(condition);
            }
        }

        public static void Run()
        {
            var outDir = Path.Combine(Application.dataPath, "..", "Logs", "ci");
            Directory.CreateDirectory(outDir);
            var workDir = Path.Combine(outDir, "m6-preset-ui-tests");
            if (Directory.Exists(workDir)) Directory.Delete(workDir, true);
            Directory.CreateDirectory(workDir);
            Report.startedAt = DateTime.UtcNow.ToString("o");
            Report.workDir = workDir;
            Report.cases.Clear();
            PresetLogs.Clear();
            Application.logMessageReceived += OnPresetLog;

            var settingsPath = Path.Combine(workDir, "settings.json");
            SettingsStore.SetFilePathForTest(settingsPath);
            SettingsStore.ResetToDefaults();
            var root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            var dafeiyu = ResolvePackage("DESKPET_M5_DAFEIYU", Path.Combine(root,
                "Logs", "ci", "m5-model", "dafeiyu", "DeepSeek免费公皮", "DeepSeek"));
            var weian = ResolvePackage("DESKPET_M5_WEIAN", Path.Combine(root,
                "Logs", "ci", "m5-model", "weian", "薇薇安"));
            try
            {
                if (!Directory.Exists(dafeiyu) || !Directory.Exists(weian))
                {
                    AddCase(Report, "setup.packages", "exists",
                        "dafeiyu=" + Directory.Exists(dafeiyu) + " weian=" + Directory.Exists(weian), false);
                }
                else
                {
                    RunMainUiCases(Report, workDir, settingsPath, dafeiyu, weian);
                    RunReleaseEmptyCase(Report, workDir);
                }
            }
            catch (Exception e)
            {
                AddCase(Report, "exception", "no exception",
                    e.GetType().Name + ": " + e.Message + "\n" + e.StackTrace, false);
                Debug.LogException(e);
            }
            finally
            {
                var exprClock = UnityEngine.Object.FindObjectOfType<PetExpressions>();
                if (exprClock != null) exprClock.ClearClockForTest();
                Application.logMessageReceived -= OnPresetLog;
                PetFinalApply.StepObserverForTest = null;
                SettingsStore.ResetTestHooks();
                SettingsStore.ClearFilePathForTest();
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }

            Report.finishedAt = DateTime.UtcNow.ToString("o");
            Report.passed = 0;
            Report.failed = 0;
            foreach (var item in Report.cases)
            {
                if (item.pass) Report.passed++;
                else Report.failed++;
            }

            var jsonPath = Path.Combine(outDir, "m6-preset-ui-selftest.json");
            File.WriteAllText(jsonPath, JsonUtility.ToJson(Report, true), new UTF8Encoding(false));
            Debug.Log("CI_M6UI_SELFTEST json=" + jsonPath
                + " total=" + Report.cases.Count
                + " passed=" + Report.passed + " failed=" + Report.failed);
            if (Report.failed > 0)
            {
                foreach (var item in Report.cases)
                {
                    if (item.pass) continue;
                    Debug.LogError("CI_M6UI_FAIL " + item.name
                        + " expected=" + item.expected + " actual=" + item.actual);
                }

                if (Application.isBatchMode) EditorApplication.Exit(2);
                return;
            }

            Debug.Log("CI_M6UI_RESULT ok=True");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }

        private static void RunMainUiCases(TestReport report, string workDir, string settingsPath,
            string dafeiyu, string weian)
        {
            EditorSceneManager.OpenScene(PortraitScene, OpenSceneMode.Single);
            var host = UnityEngine.Object.FindObjectOfType<ModelHost>();
            var panel = UnityEngine.Object.FindObjectOfType<SettingsPanel>();
            if (host == null || panel == null)
            {
                AddCase(report, "setup.scene", "host+panel",
                    "host=" + (host != null) + " panel=" + (panel != null), false);
                return;
            }

            host.EnsureBuiltInModel();
            host.CaptureBuiltInControllers();
            var hostGo = host.gameObject;
            var runner = hostGo.GetComponent<PetPresetRunner>();
            if (runner == null) runner = hostGo.AddComponent<PetPresetRunner>();
            InvokePrivate(panel, "Awake");
            InvokePrivate(panel, "Start");
            var bridge = hostGo.GetComponent<ParamBridge>();
            var expressions = hostGo.GetComponent<PetExpressions>();
            var motion = hostGo.GetComponent<PetIdleMotion>();
            var finalApply = hostGo.GetComponent<PetFinalApply>();
            var dafeiyuModel3 = Directory.GetFiles(dafeiyu, "*.model3.json", SearchOption.AllDirectories).First();
            var loaded = host.LoadForTest(dafeiyu, dafeiyuModel3, "m6-ui-dafeiyu", "M6UIDaFeiYu");
            Check(report, "setup.modelLoaded", "True", loaded.ToString());
            Check(report, "setup.runnerWired", "True",
                (finalApply != null && finalApply.PresetRunner == runner).ToString());
            if (!loaded || host.CurrentModel == null)
            {
                return;
            }

            var idleActions = hostGo.GetComponent<PetIdleActions>();
            if (idleActions == null) idleActions = hostGo.AddComponent<PetIdleActions>();
            var clock = new UiClock();
            runner.SetClockForTest(() => clock.Now);
            expressions.SetClockForTest(() => clock.Now);
            panel.Open();
            panel.SelectGroup(PresetTexts.GroupName);

            RunSmileSwitchRegressionCases(report, panel, host, bridge, expressions, motion,
                finalApply, idleActions, clock, settingsPath);
            panel.SelectGroup(PresetTexts.GroupName);
            InvokePrivate(panel, "Update");

            Check(report, "ui.presetGroup", true, panel.PresetGroupExistsForTest.ToString());
            var groupNames = new List<string>();
            var groups = GetField(panel, "_groups") as System.Collections.IEnumerable;
            if (groups != null)
            {
                foreach (var group in groups)
                {
                    groupNames.Add(GetField(group, "Name") as string ?? string.Empty);
                }
            }

            var presetIndex = groupNames.IndexOf(PresetTexts.GroupName);
            var actionIndex = groupNames.IndexOf("动作控制");
            Check(report, "ui.groupOrder", presetIndex == actionIndex + 1 && actionIndex >= 0,
                "names=" + string.Join(",", groupNames.ToArray()));

            // 空态
            var emptyRows = panel.PresetGroupRowTextsForTest();
            Check(report, "ui.emptyState",
                panel.PresetRowTextsForTest().Count == 0
                    && emptyRows.Any(t => t.Contains(PresetTexts.EmptyTitle)),
                "rows=[" + string.Join(";", emptyRows.ToArray()) + "]");

            // 从当前状态打开向导，无改动返回关闭
            expressions.SetManualExpressions(new[] { expressions.NameAt(0) }, false);
            var presetExpr = expressions.NameAt(expressions.Count > 1 ? 1 : 0);
            var fromCurrentAction = motion.ActionCount > 1 ? motion.ActionNameAt(1) : "IDLE";
            if (fromCurrentAction != "IDLE") motion.PlayAction(fromCurrentAction);
            var manualSnapshot = SnapshotManualSettings();

            Check(report, "ui.openFromCurrent", "True",
                panel.ClickPresetEntryForTest(PresetTexts.FromCurrentSave).ToString());
            Check(report, "ui.wizardOpened", "True|0",
                panel.PresetWizardOpenForTest + "|" + panel.PresetWizardStepForTest);
            Check(report, "ui.closeWizardNoDirty", "True|True",
                panel.ClickPresetWizardButtonForTest("✕") + "|" + (!panel.PresetWizardOpenForTest));

            // 完整新建流程
            Check(report, "ui.openFromCurrent2", "True",
                panel.ClickPresetEntryForTest(PresetTexts.FromCurrentSave).ToString());
            Check(report, "ui.step0ExprChip", "True",
                panel.ClickPresetWizardExpressionForTest(presetExpr).ToString());
            Check(report, "ui.next1", "True",
                panel.ClickPresetWizardButtonForTest(PresetTexts.Next).ToString());
            Check(report, "ui.step1", "1", panel.PresetWizardStepForTest.ToString());
            Check(report, "ui.slidersPresent", "True|True|True|True|True|True",
                panel.HasPresetWizardSliderForTest("嘴型") + "|"
                + panel.HasPresetWizardSliderForTest("左眼开") + "|"
                + panel.HasPresetWizardSliderForTest("右眼开") + "|"
                + panel.HasPresetWizardSliderForTest("左眉 Y") + "|"
                + panel.HasPresetWizardSliderForTest("右眉 Y") + "|"
                + panel.HasPresetWizardSliderForTest("头 X（左右）"));
            var bigfishWizardIds = panel.PresetWizardSliderParamIdsForTest();
            var expectedNormalMore = CustomPresetCatalog.ParamSpecs
                .Where(s => !s.IsCommon && !CustomPresetCatalog.IsAdvancedParam(s.Id))
                .Select(s => s.Id).ToList();
            var expectedAdvanced = CustomPresetCatalog.ParamSpecs
                .Where(s => !s.IsCommon && CustomPresetCatalog.IsAdvancedParam(s.Id))
                .Select(s => s.Id).ToList();
            Check(report, "p17.commonFirst", "True",
                (bigfishWizardIds.Count == CustomPresetCatalog.CommonParamIds.Length
                        + expectedNormalMore.Count
                    && string.Join("+", bigfishWizardIds.Take(
                        CustomPresetCatalog.CommonParamIds.Length).ToArray())
                        == string.Join("+", CustomPresetCatalog.CommonParamIds)
                    && expectedAdvanced.Count > 0).ToString());
            Check(report, "p17.commonAlwaysNormal", "True",
                CustomPresetCatalog.CommonParamIds.All(id =>
                    !CustomPresetCatalog.IsAdvancedParam(id)
                    && bigfishWizardIds.Contains(id)).ToString());
            Check(report, "p17.advancedCollapsedByDefault", "True",
                (!panel.PresetWizardAdvancedExpandedForTest
                    && !bigfishWizardIds.Contains("TongueOut")
                    && !bigfishWizardIds.Contains("ShockL")
                    && bigfishWizardIds.Contains("ParamMouthForm")
                    && panel.PresetWizardTextForTest.Contains(PresetTexts.ParamAdvancedSection)
                    && panel.PresetWizardTextForTest.Contains(PresetTexts.ParamAdvancedRowWarning)
                    && panel.PresetWizardHasTextForTest(PresetTexts.ParamAdvancedWarning)).ToString());
            Check(report, "p17.headers", "True",
                (panel.PresetWizardHasTextForTest(PresetTexts.ParamCommonSection)
                    && panel.PresetWizardHasTextForTest(PresetTexts.ParamMoreSection)
                    && panel.PresetWizardHasTextForTest("眼睑/眼角")).ToString());
            panel.TogglePresetWizardAdvancedForTest();
            var expandedIds = panel.PresetWizardSliderParamIdsForTest();
            Check(report, "p17.advancedExpandsAll", "True",
                (panel.PresetWizardAdvancedExpandedForTest
                    && expandedIds.Count == 31
                    && expandedIds.Contains("TongueOut")
                    && expandedIds.Contains("ShockL")
                    && expandedIds.Contains("BrowInnerUp")
                    && expandedIds.Contains("ParamAngleZ")
                    && panel.PresetWizardTextForTest.Contains(PresetTexts.ParamAdvancedSection)
                    && panel.PresetWizardHasTextForTest(PresetTexts.ParamAdvancedWarning)
                    && panel.PresetWizardHasTextForTest("眼睛")
                    && panel.PresetWizardHasTextForTest("眉毛")
                    && panel.PresetWizardHasTextForTest("嘴")
                    && panel.PresetWizardTextForTest.Contains(PresetTexts.ParamAdvancedRowWarning)).ToString());
            panel.TogglePresetWizardAdvancedForTest();
            var afterCollapseCount = panel.PresetWizardSliderParamIdsForTest().Count;
            Check(report, "p17.advancedCollapseKeeps", "True",
                (!panel.PresetWizardAdvancedExpandedForTest
                    && afterCollapseCount == bigfishWizardIds.Count).ToString());
            panel.TogglePresetWizardAdvancedForTest();
            Check(report, "ui.sliderRouters", "True", panel.PresetSliderRoutersReadyForTest().ToString());
            var sliderScroll = GetField(panel, "_presetWizardScroll") as ScrollRect;
            if (sliderScroll != null)
            {
                if (sliderScroll.content != null)
                {
                    LayoutRebuilder.ForceRebuildLayoutImmediate(sliderScroll.content);
                }
                Canvas.ForceUpdateCanvases();
                sliderScroll.verticalNormalizedPosition = 0.5f;
                Canvas.ForceUpdateCanvases();
            }
            var scrollBefore = sliderScroll != null ? sliderScroll.verticalNormalizedPosition : float.NaN;
            var contentBefore = sliderScroll != null && sliderScroll.content != null
                ? sliderScroll.content.anchoredPosition.y : float.NaN;
            var valueBeforeVertical = panel.PresetWizardSliderValueForTest("ParamMouthOpenY");
            panel.SimulatePresetWizardSliderGestureForTest("ParamMouthOpenY", 0f, -260f, false);
            var scrollAfter = sliderScroll != null ? sliderScroll.verticalNormalizedPosition : float.NaN;
            var contentAfter = sliderScroll != null && sliderScroll.content != null
                ? sliderScroll.content.anchoredPosition.y : float.NaN;
            Check(report, "p17.verticalScrollNoValue", "True|True",
                (Mathf.Abs(panel.PresetWizardSliderValueForTest("ParamMouthOpenY") - valueBeforeVertical)
                    < 0.01f && !panel.PresetWizardParamTouchedForTest("ParamMouthOpenY")) + "|"
                + (!Mathf.Approximately(contentBefore, contentAfter)
                    || !Mathf.Approximately(scrollBefore, scrollAfter)).ToString());
            if (sliderScroll != null)
            {
                sliderScroll.verticalNormalizedPosition = 1f;
                Canvas.ForceUpdateCanvases();
            }
            panel.SimulatePresetWizardSliderGestureForTest("ParamMouthOpenY", 140f, 0f, false);
            var valueAfterHorizontal = panel.PresetWizardSliderValueForTest("ParamMouthOpenY");
            Check(report, "p17.horizontalDragSets", "True|True",
                (valueAfterHorizontal > 50f) + "|"
                + panel.PresetWizardParamTouchedForTest("ParamMouthOpenY"));
            panel.ClickPresetWizardSliderClearForTest("ParamMouthOpenY");
            panel.SimulatePresetWizardSliderGestureForTest("ParamMouthOpenY", 140f, 0f, true);
            Check(report, "p17.tapSets", "True|True",
                (panel.PresetWizardSliderValueForTest("ParamMouthOpenY") > 50f) + "|"
                + panel.PresetWizardParamTouchedForTest("ParamMouthOpenY"));
            panel.ClickPresetWizardSliderClearForTest("ParamMouthOpenY");
            var wizardRoot = GetField(panel, "_presetWizardRoot") as RectTransform;
            var forwarders = wizardRoot != null
                ? wizardRoot.GetComponentsInChildren<ScrollDragForwarder>(true).Length : -1;
            Check(report, "ui.noScrollDragForwarder", "0", forwarders.ToString());

            panel.SetPresetWizardSliderForTest("ParamMouthForm", 0.5f);
            var afterSetText = panel.PresetWizardTextForTest;
            panel.ClickPresetWizardSliderClearForTest("ParamMouthForm");
            var afterClearText = panel.PresetWizardTextForTest;
            Check(report, "ui.sliderTouchedThenClear", "True|True",
                afterSetText.Contains(PresetTexts.StepParamTouched) + "|"
                + (afterClearText.Contains(PresetTexts.StepParamUntouched)
                    || !afterClearText.Contains(PresetTexts.StepParamTouched)).ToString());
            panel.SetPresetWizardSliderForTest("ParamEyeLOpen", 0.4f);
            panel.ClickPresetWizardSliderClearForTest("ParamEyeLOpen");
            panel.SetPresetWizardSliderForTest("ParamMouthForm", 0.5f);
            panel.SetPresetWizardSliderForTest("ParamBrowLY", -0.3f);

            Check(report, "ui.next2", "True",
                panel.ClickPresetWizardButtonForTest(PresetTexts.Next).ToString());
            var presetMotion = motion.ActionCount > 2 ? motion.ActionNameAt(2)
                : (motion.ActionCount > 1 ? motion.ActionNameAt(1) : string.Empty);
            Check(report, "ui.step2ActionSelect", "True",
                panel.ClickPresetWizardActionForTest(presetMotion).ToString());
            Check(report, "ui.next3", "True",
                panel.ClickPresetWizardButtonForTest(PresetTexts.Next).ToString());
            Check(report, "ui.step3", "3", panel.PresetWizardStepForTest.ToString());
            Check(report, "ui.timingSelect", "True|True",
                panel.ClickPresetWizardChoiceForTest(true, PresetTexts.Duration20) + "|"
                + panel.ClickPresetWizardChoiceForTest(false, PresetTexts.Fade05));
            Check(report, "ui.next4", "True",
                panel.ClickPresetWizardButtonForTest(PresetTexts.Next).ToString());
            Check(report, "ui.step4", "4", panel.PresetWizardStepForTest.ToString());
            Check(report, "ui.nameInputPresent", "True",
                (!string.IsNullOrEmpty(panel.PresetWizardNameValueForTest)).ToString());

            panel.SetPresetWizardNameForTest("中文预设一");
            Check(report, "ui.nameValue", "中文预设一", panel.PresetWizardNameValueForTest);
            Check(report, "ui.nameValidNoError", "", panel.PresetNameErrorForTest);

            // 预览：不落盘，自动结束后回到向导第 5 步
            var countBeforePreview = SettingsStore.Current.customPresets.Count;
            Check(report, "ui.previewClick", "True",
                panel.ClickPresetWizardPreviewForTest().ToString());
            Check(report, "ui.previewActive", "True|True|0",
                panel.PresetPreviewActiveForTest + "|"
                + panel.PresetPreviewBarVisibleForTest + "|"
                + SettingsStore.Current.customPresets.Count);
            Check(report, "ui.previewRunnerActive", "True", runner.IsActive.ToString());
            Check(report, "ui.previewNotPersisted", "True",
                (SettingsStore.LoadFrom(settingsPath).customPresets.Count == countBeforePreview).ToString());
            ClearSmileForEditorTest(expressions);
            clock.Now += 0.7f;
            finalApply.OnLateUpdate();
            Check(report, "ui.previewParamApplied",
                Mathf.Abs(bridge.Get("ParamMouthForm") - 0.5f) < 0.12f,
                "mouth=" + bridge.Get("ParamMouthForm").ToString("0.00"));
            clock.Now += 5.1f;
            finalApply.OnLateUpdate();
            clock.Now += 0.7f;
            finalApply.OnLateUpdate();
            InvokePrivate(panel, "Update");
            Check(report, "ui.previewAutoReturn", "True|False|4",
                (!panel.PresetPreviewActiveForTest) + "|" + panel.PresetPreviewBarVisibleForTest
                + "|" + panel.PresetWizardStepForTest);
            Check(report, "ui.previewStillNotPersisted", "True",
                (SettingsStore.Current.customPresets.Count == countBeforePreview).ToString());

            Check(report, "ui.saveAndApply", "True",
                panel.ClickPresetWizardButtonForTest(PresetTexts.SaveAndApply).ToString());
            Check(report, "ui.wizardClosedAfterSave", "False",
                panel.PresetWizardOpenForTest.ToString());
            var settings = SettingsStore.Current;
            var saved = settings.customPresets.Count == 1 ? settings.customPresets[0] : null;
            Check(report, "ui.savedPreset", "True", (saved != null).ToString());
            if (saved != null)
            {
                Check(report, "ui.savedName", "中文预设一", saved.name);
                Check(report, "ui.savedModel", "m6-ui-dafeiyu", saved.modelId);
                Check(report, "ui.savedExpr", "True",
                    saved.expressionNames.Contains(presetExpr).ToString());
                Check(report, "ui.savedMotion", presetMotion, saved.motionName);
                Check(report, "ui.savedDuration", "20", saved.duration.ToString("0.##"));
                Check(report, "ui.savedFade", "0.5", saved.fade.ToString("0.##"));
                Check(report, "ui.savedParams", "2|ParamBrowLY+ParamMouthForm",
                    saved.@params.Count + "|" + string.Join("+",
                        saved.@params.Select(p => p.id).ToArray()));
                Check(report, "ui.savedParamsOnlyTouched", "True",
                    (saved.@params.Any(p => p.id == "ParamMouthForm")
                        && saved.@params.Any(p => p.id == "ParamBrowLY")
                        && !saved.@params.Any(p => p.id == "ParamEyeLOpen")).ToString());
                var disk = SettingsStore.LoadFrom(settingsPath);
                Check(report, "ui.settingsRoundtrip", "中文预设一|2",
                    (disk.customPresets.Count > 0 ? disk.customPresets[0].name : "null") + "|"
                    + (disk.customPresets.Count > 0 ? disk.customPresets[0].@params.Count : -1));
                SettingsStore.SetFilePathForTest(settingsPath);
                var reloaded = SettingsStore.Current;
                Check(report, "ui.saveRestartReload", "1|中文预设一|2",
                    reloaded.customPresets.Count + "|"
                    + (reloaded.customPresets.Count > 0 ? reloaded.customPresets[0].name : "null") + "|"
                    + (reloaded.customPresets.Count > 0 ? reloaded.customPresets[0].@params.Count : -1));
                Check(report, "ui.manualSettingsUntouched", manualSnapshot, SnapshotManualSettings());
                Check(report, "ui.saveApplyRunnerActive", "True|" + saved.id,
                    runner.IsActive + "|" + runner.ActivePresetId);
                clock.Now += 0.7f;
                finalApply.OnLateUpdate();
                InvokePrivate(panel, "Update");
                var rowTexts = panel.PresetGroupRowTextsForTest();
                Check(report, "ui.activeBanner", "True",
                    rowTexts.Any(t => t.Contains("正在应用：" + saved.name)).ToString());
                clock.Now += 2f;
                finalApply.OnLateUpdate();
                InvokePrivate(panel, "Update");
            }

            // 结束 active
            Check(report, "ui.endActiveClick", "True", panel.ClickPresetActiveEndForTest().ToString());
            clock.Now += 0.7f;
            finalApply.OnLateUpdate();
            InvokePrivate(panel, "Update");
            Check(report, "ui.endInactive", "False|False",
                runner.IsActive + "|"
                + panel.PresetGroupRowTextsForTest().Any(t => t.Contains("正在应用：")).ToString());
            clock.Now += 1.4f;
            finalApply.OnLateUpdate();

            // 编辑 active（先结束 active）→ 重命名 → 仅保存
            var editPreExpr = string.Join("+", expressions.ManualNames.ToArray());
            var editPreMotion = motion.CurrentAction;
            var editPreParams = SnapshotParamsForTest(bridge);
            var editPreManualSettings = SnapshotManualSettings();
            var savedId = saved != null ? saved.id : "missing";
            Check(report, "ui.applyFromList", "True",
                panel.ClickPresetRowActionForTest(savedId, PresetTexts.RowApply).ToString());
            clock.Now += 0.7f;
            finalApply.OnLateUpdate();
            InvokePrivate(panel, "Update");
            Check(report, "ui.applyRunnerActive", "True", runner.IsActive.ToString());
            PresetLogs.Clear();
            Check(report, "ui.editClick", "True",
                panel.ClickPresetRowActionForTest(savedId, PresetTexts.RowEdit).ToString());
            Check(report, "ui.editWizardOpen", "True",
                panel.PresetWizardOpenForTest.ToString());
            Check(report, "ui.editEndLog", "True",
                PresetLogs.Any(l => l.StartsWith("CI_PRESET end id=" + savedId + " ")
                    && l.Contains("reason=edit") && l.Contains("cleanup=")).ToString());
            clock.Now += 0.7f;
            finalApply.OnLateUpdate();
            var editBaseOk = runner.TryGetPrePresetBaseValue("ParamMouthForm", out var editBase)
                && Mathf.Abs(editBase - editPreParams["ParamMouthForm"]) < 0.03f;
            Check(report, "ui.editLivePreview", "True|True|True",
                runner.IsActive + "|" + runner.IsPreviewSessionActive + "|" + editBaseOk);
            // 到第 5 步改名
            for (var i = 0; i < 4; i++) panel.ClickPresetWizardButtonForTest(PresetTexts.Next);
            Check(report, "ui.editPrefillName", "中文预设一", panel.PresetWizardNameValueForTest);
            panel.SetPresetWizardNameForTest("改名预设");
            Check(report, "ui.renameSaveOnly", "True",
                panel.ClickPresetWizardButtonForTest(PresetTexts.SaveOnly).ToString());
            Check(report, "ui.renamedInSettings", "改名预设",
                SettingsStore.Current.customPresets.Count == 1
                    ? SettingsStore.Current.customPresets[0].name : "missing");
            Check(report, "ui.renamedNotActive", "False", runner.IsActive.ToString());
            clock.Now += 1.4f;
            finalApply.OnLateUpdate();
            InvokePrivate(panel, "Update");
            Check(report, "ui.editPreActiveExpr", editPreExpr,
                string.Join("+", expressions.ManualNames.ToArray()));
            Check(report, "ui.editPreActiveMotion", editPreMotion, motion.CurrentAction);
            Check(report, "ui.editPreActiveParams", "True",
                (MaxParamDeltaForTest(editPreParams, bridge) < 0.03f).ToString());
            Check(report, "ui.editPreActiveNoResidual", "False|False|False|False",
                runner.IsActive + "|" + runner.IsPreviewSessionActive + "|"
                + runner.IsCleaningUp + "|" + runner.HasPresetLayer);
            Check(report, "ui.editPreActiveManualSettings", editPreManualSettings,
                SnapshotManualSettings());

            // 新建第二个：重名校验 + 无内容校验 + 保存
            Check(report, "ui.newPresetClick", "True",
                panel.ClickPresetEntryForTest(PresetTexts.NewPreset).ToString());
            for (var i = 0; i < 4; i++) panel.ClickPresetWizardButtonForTest(PresetTexts.Next);
            Check(report, "ui.emptyContentError", PresetTexts.ContentError,
                panel.PresetNameErrorForTest);
            panel.SetPresetWizardNameForTest("改名预设");
            Check(report, "ui.duplicateNameError", PresetTexts.NameErrorDuplicate,
                panel.PresetNameErrorForTest);
            panel.SetPresetWizardNameForTest("   ");
            Check(report, "ui.emptyNameError", PresetTexts.NameErrorEmpty,
                panel.PresetNameErrorForTest);
            panel.SetPresetWizardNameForTest("第二预设");
            Check(report, "ui.validNameButNoContent", PresetTexts.ContentError,
                panel.PresetNameErrorForTest);
            for (var i = 0; i < 4; i++) panel.ClickPresetWizardButtonForTest(PresetTexts.Prev);
            panel.ClickPresetWizardExpressionForTest(expressions.NameAt(0));
            for (var i = 0; i < 4; i++) panel.ClickPresetWizardButtonForTest(PresetTexts.Next);
            Check(report, "ui.secondValid", "", panel.PresetNameErrorForTest);
            panel.ClickPresetWizardButtonForTest(PresetTexts.SaveOnly);
            Check(report, "ui.secondSaved", "2",
                SettingsStore.Current.customPresets.Count.ToString());
            var second = SettingsStore.Current.customPresets.FirstOrDefault(p => p.name == "第二预设");
            Check(report, "ui.secondExists", "True", (second != null).ToString());

            // 删除确认取消/确认
            var secondId = second != null ? second.id : "missing";
            Check(report, "ui.deleteClick", "True",
                panel.ClickPresetRowActionForTest(secondId, PresetTexts.RowDelete).ToString());
            Check(report, "ui.deleteConfirmOpen", "True",
                panel.PresetDeleteConfirmOpenForTest.ToString());
            Check(report, "ui.deleteCancel", "True|True",
                panel.ClickPresetDeleteConfirmForTest(false) + "|" + (!panel.PresetDeleteConfirmOpenForTest));
            panel.ClickPresetRowActionForTest(secondId, PresetTexts.RowDelete);
            Check(report, "ui.deleteConfirm", "True|True",
                panel.ClickPresetDeleteConfirmForTest(true) + "|" + (!panel.PresetDeleteConfirmOpenForTest));
            Check(report, "ui.deleteRemoved", "1",
                SettingsStore.Current.customPresets.Count.ToString());

            // 删除 active 预设恢复 + 空态
            expressions.SetManualExpressions(new[] { expressions.NameAt(0) }, false);
            motion.Play(0);
            clock.Now += 0.7f;
            finalApply.OnLateUpdate();
            var beforeDeleteMouth = bridge.Get("ParamMouthForm");
            panel.ClickPresetRowActionForTest(savedId, PresetTexts.RowApply);
            clock.Now += 0.7f;
            finalApply.OnLateUpdate();
            panel.ClickPresetRowActionForTest(savedId, PresetTexts.RowDelete);
            panel.ClickPresetDeleteConfirmForTest(true);
            Check(report, "ui.deleteActiveRemoved", "0",
                SettingsStore.Current.customPresets.Count.ToString());
            clock.Now += 0.7f;
            finalApply.OnLateUpdate();
            clock.Now += 1.4f;
            finalApply.OnLateUpdate();
            InvokePrivate(panel, "Update");
            Check(report, "ui.deleteActiveRunnerCleared", "False", runner.IsActive.ToString());
            Check(report, "ui.deleteActiveRestored",
                Mathf.Abs(bridge.Get("ParamMouthForm") - beforeDeleteMouth) < 0.08f,
                "mouth=" + bridge.Get("ParamMouthForm").ToString("0.00")
                + " base=" + beforeDeleteMouth.ToString("0.00"));
            var emptyAfterDelete = panel.PresetGroupRowTextsForTest();
            Check(report, "ui.emptyAfterDelete", "True",
                (panel.PresetRowTextsForTest().Count == 0
                    && emptyAfterDelete.Any(t => t.Contains(PresetTexts.EmptyTitle))).ToString());

            // 返回键层级/放弃确认
            panel.ClickPresetEntryForTest(PresetTexts.NewPreset);
            panel.ClickPresetWizardButtonForTest(PresetTexts.Next);
            Check(report, "ui.backStep", "True|0",
                panel.HandlePresetBackForTest() + "|" + panel.PresetWizardStepForTest);
            panel.ClickPresetWizardExpressionForTest(expressions.NameAt(0));
            panel.ClickPresetWizardButtonForTest(PresetTexts.Next);
            Check(report, "ui.backStep1To0", "True|0",
                panel.HandlePresetBackForTest() + "|" + panel.PresetWizardStepForTest);
            Check(report, "ui.backDirtyOpensDiscard", "True|True",
                panel.HandlePresetBackForTest() + "|" + panel.PresetDiscardConfirmOpenForTest);
            Check(report, "ui.discardCancel", "True|True",
                panel.ClickPresetDiscardConfirmForTest(false) + "|"
                + (!panel.PresetDiscardConfirmOpenForTest && panel.PresetWizardOpenForTest));
            panel.HandlePresetBackForTest();
            Check(report, "ui.discardConfirm", "True|False",
                panel.ClickPresetDiscardConfirmForTest(true) + "|" + panel.PresetWizardOpenForTest);

            // P1-9 向导实时预览：真实指针事件驱动，取消/关闭恢复进入前快照且不落盘
            panel.Open();
            panel.SelectGroup(PresetTexts.GroupName);
            expressions.ClearManualExpressions();
            expressions.SetManualExpressions(new[] { expressions.NameAt(0) }, false);
            motion.Play(motion.ActionCount > 1 ? 1 : 0);
            clock.Now += 0.5f;
            finalApply.OnLateUpdate();
            InvokePrivate(panel, "Update");
            var liveBaselineExpr = string.Join("+", expressions.ManualNames.ToArray());
            var liveBaselineMotion = motion.CurrentAction;
            var liveBaselineParams = SnapshotParamsForTest(bridge);
            var liveSettingsBefore = SnapshotLiveSettingsForTest();
            var liveSettingsRaw = File.Exists(settingsPath) ? File.ReadAllText(settingsPath) : string.Empty;
            Check(report, "p19.openEntry", "True|True|False",
                (panel.ClickPresetEntryForTest(PresetTexts.NewPreset) + "|"
                    + runner.IsPreviewSessionActive + "|" + runner.IsActive).ToString());
            Check(report, "p19.entrySettingsUntouched", "True",
                (SnapshotLiveSettingsForTest() == liveSettingsBefore
                    && (File.Exists(settingsPath) ? File.ReadAllText(settingsPath) : string.Empty)
                        == liveSettingsRaw).ToString());

            var liveExpr = expressions.NameAt(expressions.Count > 1 ? 1 : 0);
            if (liveExpr == expressions.NameAt(0) && expressions.Count > 2)
            {
                liveExpr = expressions.NameAt(2);
            }

            var beforeTouchExpr = SnapshotModelParamsForTest(host.CurrentModel);
            var touchExpr = panel.TouchPresetWizardExpressionForTest(liveExpr);
            finalApply.OnLateUpdate();
            InvokePrivate(panel, "Update");
            Check(report, "p19.exprTouch", "True|True|True|True",
                (touchExpr + "|" + expressions.ManualNames.Contains(liveExpr) + "|"
                    + runner.IsActive + "|"
                    + (MaxModelParamDeltaForTest(beforeTouchExpr, host.CurrentModel) > 0.001f)).ToString());
            var liveExprDrivenIds = new List<string>(expressions.ActiveExpressionParameterIds);
            Check(report, "p19.exprDrivenIds", "True",
                (liveExprDrivenIds.Count > 0).ToString());
            Check(report, "p19.exprSettingsUntouched", "True",
                (SnapshotLiveSettingsForTest() == liveSettingsBefore
                    && (File.Exists(settingsPath) ? File.ReadAllText(settingsPath) : string.Empty)
                        == liveSettingsRaw).ToString());
            var touchExprOff = panel.TouchPresetWizardExpressionForTest(liveExpr);
            finalApply.OnLateUpdate();
            finalApply.OnLateUpdate();
            InvokePrivate(panel, "Update");
            Check(report, "p19.exprTouchOff", "True|True|True|True",
                (touchExprOff + "|"
                    + (string.Join("+", expressions.ManualNames.ToArray()) == liveBaselineExpr) + "|"
                    + (MaxModelParamDeltaForTest(beforeTouchExpr, host.CurrentModel) < 0.03f) + "|"
                    + (!runner.IsActive)).ToString());
            panel.TouchPresetWizardExpressionForTest(liveExpr);
            finalApply.OnLateUpdate();
            InvokePrivate(panel, "Update");
            Check(report, "p19.exprTouchOnAgain", "True|True",
                (expressions.ManualNames.Contains(liveExpr) + "|" + runner.IsActive).ToString());

            Check(report, "p19.step1", "True|1",
                (panel.ClickPresetWizardButtonForTest(PresetTexts.Next) + "|"
                    + panel.PresetWizardStepForTest).ToString());
            var mouthBeforeDrag = bridge.Get("ParamMouthForm");
            var touchDrag = panel.TouchPresetWizardSliderDragForTest("ParamMouthForm", 180f, 0f);
            finalApply.OnLateUpdate();
            InvokePrivate(panel, "Update");
            var mouthAfterDrag = bridge.Get("ParamMouthForm");
            Check(report, "p19.sliderTouch", "True|True|True",
                (touchDrag + "|" + panel.PresetWizardParamTouchedForTest("ParamMouthForm") + "|"
                    + (Mathf.Abs(mouthAfterDrag - mouthBeforeDrag) > 0.02f)).ToString());
            Check(report, "p19.sliderText", "True",
                panel.PresetWizardTextForTest.Contains("已记录").ToString());
            Check(report, "p19.sliderSettingsUntouched", "True",
                (SnapshotLiveSettingsForTest() == liveSettingsBefore
                    && (File.Exists(settingsPath) ? File.ReadAllText(settingsPath) : string.Empty)
                        == liveSettingsRaw).ToString());

            var mouthAfterDragForClear = bridge.Get("ParamMouthForm");
            var touchClear = panel.TouchPresetWizardSliderClearForTest("ParamMouthForm");
            finalApply.OnLateUpdate();
            InvokePrivate(panel, "Update");
            var mouthAfterClear = bridge.Get("ParamMouthForm");
            Check(report, "p19.sliderClear", "True|True|True",
                (touchClear + "|" + (!panel.PresetWizardParamTouchedForTest("ParamMouthForm")) + "|"
                    + (Mathf.Abs(mouthAfterClear - mouthAfterDragForClear) > 0.02f)).ToString());
            Check(report, "p19.clearSettingsUntouched", "True",
                (SnapshotLiveSettingsForTest() == liveSettingsBefore
                    && (File.Exists(settingsPath) ? File.ReadAllText(settingsPath) : string.Empty)
                        == liveSettingsRaw).ToString());

            Check(report, "p19.step2", "True|2",
                (panel.ClickPresetWizardButtonForTest(PresetTexts.Next) + "|"
                    + panel.PresetWizardStepForTest).ToString());
            var liveMotion = motion.ActionCount > 2
                ? motion.ActionNameAt(2)
                : (motion.ActionCount > 1 ? motion.ActionNameAt(1) : string.Empty);
            var touchAction = panel.TouchPresetWizardActionForTest(liveMotion);
            finalApply.OnLateUpdate();
            InvokePrivate(panel, "Update");
            Check(report, "p19.actionTouch", "True|True|True",
                (touchAction + "|" + (motion.CurrentAction == liveMotion) + "|"
                    + runner.IsActive).ToString());
            Check(report, "p19.actionSettingsUntouched", "True",
                (SnapshotLiveSettingsForTest() == liveSettingsBefore
                    && (File.Exists(settingsPath) ? File.ReadAllText(settingsPath) : string.Empty)
                        == liveSettingsRaw).ToString());
            Check(report, "p19.actionClear", "True",
                (panel.TouchPresetWizardActionForTest(string.Empty)
                    && motion.CurrentAction == liveBaselineMotion).ToString());

            panel.TouchPresetWizardActionForTest(liveMotion);
            finalApply.OnLateUpdate();
            Check(report, "p19.stepSwitchNext", "True|True",
                ((panel.ClickPresetWizardButtonForTest(PresetTexts.Next)
                    && panel.PresetWizardStepForTest == 3) + "|" + runner.IsActive).ToString());
            Check(report, "p19.stepSwitchPrev", "True|True|True",
                (panel.HandlePresetBackForTest() + "|" + (panel.PresetWizardStepForTest == 2) + "|"
                    + (motion.CurrentAction == liveMotion)).ToString());
            Check(report, "p19.stepSwitchBack", "True|True|True",
                (panel.HandlePresetBackForTest() + "|" + (panel.PresetWizardStepForTest == 1) + "|"
                    + panel.PresetWizardTextForTest.Contains(PresetTexts.ParamCommonSection)).ToString());
            Check(report, "p19.liveNextAgain", "True|True|True",
                (panel.ClickPresetWizardButtonForTest(PresetTexts.Next) + "|"
                    + panel.ClickPresetWizardButtonForTest(PresetTexts.Next) + "|"
                    + (panel.PresetWizardStepForTest == 3)).ToString());

            Check(report, "p19.timingDraftOnly", "True|True|True",
                (panel.ClickPresetWizardChoiceForTest(true, PresetTexts.Duration5) + "|"
                    + panel.ClickPresetWizardChoiceForTest(false, PresetTexts.Fade05) + "|"
                    + (panel.PresetWizardStepForTest == 3)).ToString());
            clock.Now += 10f;
            finalApply.OnLateUpdate();
            InvokePrivate(panel, "Update");
            Check(report, "p19.liveNoAutoExpire", "True|False|True|False",
                (runner.IsActive + "|" + runner.IsPreviewTimed + "|"
                    + panel.PresetWizardOpenForTest + "|"
                    + panel.PresetPreviewActiveForTest).ToString());

            Check(report, "p19.closeDirty", "True|True",
                (panel.ClickPresetWizardButtonForTest("✕") + "|"
                    + panel.PresetDiscardConfirmOpenForTest).ToString());
            Check(report, "p19.cancelRestore", "True|False|False",
                (panel.ClickPresetDiscardConfirmForTest(true) + "|" + runner.IsActive + "|"
                    + runner.IsPreviewSessionActive).ToString());
            clock.Now += 0.5f;
            finalApply.OnLateUpdate();
            InvokePrivate(panel, "Update");
            Check(report, "p19.cancelExprRestore", liveBaselineExpr,
                string.Join("+", expressions.ManualNames.ToArray()));
            Check(report, "p19.cancelMotionRestore", liveBaselineMotion, motion.CurrentAction);
            Check(report, "p19.cancelParamRestore", "True",
                (MaxParamDeltaForTest(liveBaselineParams, bridge) < 0.03f).ToString());
            Check(report, "p19.cancelSettingsUntouched", "True",
                (SnapshotLiveSettingsForTest() == liveSettingsBefore
                    && (File.Exists(settingsPath) ? File.ReadAllText(settingsPath) : string.Empty)
                        == liveSettingsRaw).ToString());

            // 中性进入态：第二次点击取消表情后，该表情驱动参数回到进入前值并保留 1.2s 基线兜底
            expressions.ClearManualExpressions();
            motion.Play(0);
            clock.Now += 0.5f;
            finalApply.OnLateUpdate();
            InvokePrivate(panel, "Update");
            var neutralParams = SnapshotModelParamsForTest(host.CurrentModel);
            panel.ClickPresetEntryForTest(PresetTexts.NewPreset);
            panel.TouchPresetWizardExpressionForTest(liveExpr);
            finalApply.OnLateUpdate();
            var neutralDrivenIds = new List<string>(expressions.ActiveExpressionParameterIds);
            panel.TouchPresetWizardExpressionForTest(liveExpr);
            finalApply.OnLateUpdate();
            finalApply.OnLateUpdate();
            InvokePrivate(panel, "Update");
            Check(report, "p19.neutralExprOff", "True|True|True|True|True",
                ((expressions.ManualNames.Count == 0) + "|"
                    + (neutralDrivenIds.Count > 0) + "|"
                    + (MaxModelParamDeltaForIdsForTest(neutralDrivenIds, neutralParams,
                        host.CurrentModel) < 0.03f) + "|"
                    + expressions.HasManualCleanupForTest + "|" + (!runner.IsActive)).ToString());
            panel.ClickPresetWizardButtonForTest("✕");
            panel.ClickPresetDiscardConfirmForTest(true);
            clock.Now += 0.5f;
            finalApply.OnLateUpdate();
            InvokePrivate(panel, "Update");
            Check(report, "p19.neutralCloseRestore", "False|True",
                (runner.IsPreviewSessionActive + "|"
                    + (MaxModelParamDeltaForTest(neutralParams, host.CurrentModel) < 0.03f))
                    .ToString());

            // P1-1 永久回归：active 预设进入编辑/新建/从当前保存 → 取消/关闭/仅保存
            RunActiveWizardEntryCases(report, panel, runner, bridge, expressions, motion,
                finalApply, clock, settingsPath);
            RunBlankActiveWizardEntryCases(report, panel, runner, bridge, expressions, motion,
                finalApply, clock, settingsPath);
            RunIdlePresetUiCases(report, panel, host, runner, bridge, expressions, motion,
                finalApply, clock, settingsPath);
            RunIdlePresetLeakRegressionCases(report, panel, host, runner, bridge, expressions, motion,
                finalApply, clock, settingsPath);
            RunPreviewRegressionCases(report, panel, host, runner, bridge, expressions, motion,
                finalApply, clock, settingsPath);

            // 缺失项编辑移除 + 全缺失不可用
            var missingPreset = new CustomPreset
            {
                id = "p_ui_missing",
                name = "缺失项",
                modelId = "m6-ui-dafeiyu",
                expressionNames = new List<string> { "不存在的表情" },
                motionName = "不存在的动作",
                duration = 10f,
                fade = 0.25f,
                createdAt = 1765800001000L,
                @params = new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "ParamMouthForm", value = 0.4f }
                }
            };
            var allMissing = new CustomPreset
            {
                id = "p_ui_allmissing",
                name = "全缺失",
                modelId = "m6-ui-dafeiyu",
                expressionNames = new List<string> { "不存在的表情2" },
                motionName = string.Empty,
                duration = 10f,
                fade = 0.25f,
                createdAt = 1765800002000L,
                @params = new List<CustomPresetParam>()
            };
            SettingsStore.Current.customPresets.Add(missingPreset);
            SettingsStore.Current.customPresets.Add(allMissing);
            SettingsStore.Save();
            panel.RebuildLayout();
            panel.Open();
            panel.SelectGroup(PresetTexts.GroupName);
            var missingRows = panel.PresetRowTextsForTest();
            Check(report, "ui.missingHint", "True",
                missingRows.Any(t => t.Contains("缺失：") && t.Contains("不存在的表情")
                    && t.Contains("不存在的动作")).ToString());
            Check(report, "ui.allMissingDisabled", "False|True",
                panel.PresetApplyEnabledForTest("p_ui_allmissing") + "|"
                + missingRows.Any(t => t.Contains(PresetTexts.UnavailableAll)));
            Check(report, "ui.allMissingClickBlocked", "False",
                panel.ClickPresetRowActionForTest("p_ui_allmissing", PresetTexts.RowApply).ToString());
            Check(report, "ui.missingEditOpen", "True",
                panel.ClickPresetRowActionForTest("p_ui_missing", PresetTexts.RowEdit).ToString());
            Check(report, "ui.missingNotice", "True",
                (panel.PresetMissingNoticeForTest.Contains("不存在的表情")
                    && panel.PresetMissingNoticeForTest.Contains("不存在的动作")).ToString());
            for (var i = 0; i < 4; i++) panel.ClickPresetWizardButtonForTest(PresetTexts.Next);
            panel.ClickPresetWizardButtonForTest(PresetTexts.SaveOnly);
            var cleaned = SettingsStore.Current.customPresets.FirstOrDefault(p => p.id == "p_ui_missing");
            Check(report, "ui.missingRemovedOnSave", "0|0|1",
                (cleaned != null ? cleaned.expressionNames.Count : -1) + "|"
                + (cleaned != null ? cleaned.motionName.Length : -1) + "|"
                + (cleaned != null ? cleaned.@params.Count : -1));

            // 切模型：active 取消；列表按新模型过滤
            SettingsStore.Current.customPresets.Add(new CustomPreset
            {
                id = "p_ui_switch",
                name = "切换取消",
                modelId = "m6-ui-dafeiyu",
                expressionNames = new List<string>(),
                motionName = string.Empty,
                duration = 30f,
                fade = 0.25f,
                createdAt = 1765800003000L,
                @params = new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "ParamMouthForm", value = 0.8f }
                }
            });
            SettingsStore.Save();
            panel.RebuildLayout();
            panel.Open();
            panel.SelectGroup(PresetTexts.GroupName);
            panel.ClickPresetRowActionForTest("p_ui_switch", PresetTexts.RowApply);
            clock.Now += 0.7f;
            finalApply.OnLateUpdate();
            Check(report, "ui.switchBeforeActive", "True", runner.IsActive.ToString());
            var weianModel3 = Directory.GetFiles(weian, "*.model3.json", SearchOption.AllDirectories).First();
            host.SwitchToForTest(weian, weianModel3, "m6-ui-weian", "M6UIWeian");
            Check(report, "ui.switchCancelled", "False|m6-ui-weian",
                runner.IsActive + "|" + host.CurrentId);
            panel.Open();
            panel.SelectGroup(PresetTexts.GroupName);
            var weianEmpty = panel.PresetGroupRowTextsForTest();
            Check(report, "ui.switchFiltered", "0|True",
                panel.PresetRowTextsForTest().Count + "|"
                + weianEmpty.Any(t => t.Contains(PresetTexts.EmptyTitle)).ToString());

            // 薇薇安缺失提示 + UI 应用/结束
            SettingsStore.Current.customPresets.Add(new CustomPreset
            {
                id = "p_ui_vivian",
                name = "薇薇安缺失",
                modelId = "m6-ui-weian",
                expressionNames = new List<string> { "＞＜" },
                motionName = "脱捕",
                duration = 30f,
                fade = 0.25f,
                createdAt = 1765800004000L,
                @params = new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "ParamMouthForm", value = 0.4f }
                }
            });
            SettingsStore.Save();
            panel.RebuildLayout();
            panel.Open();
            panel.SelectGroup(PresetTexts.GroupName);
            var vivRows = panel.PresetRowTextsForTest();
            Check(report, "ui.vivianMissingHint", "True",
                vivRows.Any(t => t.Contains("缺失：") && t.Contains("＞＜")
                    && t.Contains("脱捕")).ToString());
            ClearSmileForEditorTest(expressions);
            Check(report, "ui.vivianApply", "True",
                panel.ClickPresetRowActionForTest("p_ui_vivian", PresetTexts.RowApply).ToString());
            clock.Now += 0.7f;
            finalApply.OnLateUpdate();
            InvokePrivate(panel, "Update");
            Check(report, "ui.vivianParamApplied",
                Mathf.Abs(bridge.Get("ParamMouthForm") - 0.4f) < 0.05f,
                "mouth=" + bridge.Get("ParamMouthForm").ToString("0.00"));
            panel.ClickPresetActiveEndForTest();
            clock.Now += 0.7f;
            finalApply.OnLateUpdate();
            clock.Now += 1.4f;
            finalApply.OnLateUpdate();
            InvokePrivate(panel, "Update");
            Check(report, "ui.vivianEnded", "False", runner.IsActive.ToString());

            // 切模型时向导/active 关闭（模拟画质重载/模型重绑）
            panel.ClickPresetEntryForTest(PresetTexts.NewPreset);
            if (expressions.Count > 0)
            {
                panel.TouchPresetWizardExpressionForTest(expressions.NameAt(0));
                finalApply.OnLateUpdate();
            }

            panel.ClickPresetWizardButtonForTest(PresetTexts.Next);
            var vivWizardIds = panel.PresetWizardSliderParamIdsForTest();
            var vivCollapsedOk = vivWizardIds.Count == CustomPresetCatalog.CommonParamIds.Length
                && !vivWizardIds.Contains("TongueOut")
                && !vivWizardIds.Contains("ParamBrowLAngle")
                && !panel.PresetWizardHasTextForTest("吐舌头")
                && panel.PresetWizardTextForTest.Contains(PresetTexts.ParamAdvancedSection)
                && panel.PresetWizardHasTextForTest(PresetTexts.ParamAdvancedWarning)
                && panel.PresetWizardHasTextForTest(
                    PresetTexts.Format(PresetTexts.ParamSupportFormat, 13, 31));
            panel.TogglePresetWizardAdvancedForTest();
            vivWizardIds = panel.PresetWizardSliderParamIdsForTest();
            Check(report, "p17.vivianFiltered", "True",
                (vivCollapsedOk
                    && panel.PresetWizardAdvancedExpandedForTest
                    && vivWizardIds.Count == 13
                    && string.Join("+", vivWizardIds.Take(
                        CustomPresetCatalog.CommonParamIds.Length).ToArray())
                        == string.Join("+", CustomPresetCatalog.CommonParamIds)
                    && vivWizardIds.Contains("ParamBrowLAngle")
                    && vivWizardIds.Contains("ParamBrowRAngle")
                    && !vivWizardIds.Contains("TongueOut")
                    && !vivWizardIds.Contains("ShockL")
                    && !panel.PresetWizardHasTextForTest("吐舌头")
                    && panel.PresetWizardTextForTest.Contains(PresetTexts.ParamAdvancedRowWarning)).ToString());
            host.SwitchToForTest(weian, weianModel3, "m6-ui-weian", "M6UIWeian");
            Check(report, "ui.modelChangeClosesWizard", "False|False|False",
                panel.PresetWizardOpenForTest + "|" + runner.IsActive + "|"
                + runner.IsPreviewSessionActive);
            runner.ClearClockForTest();
            if (expressions != null) expressions.ClearClockForTest();
        }

        private static void RunActiveWizardEntryCases(TestReport report, SettingsPanel panel,
            PetPresetRunner runner, ParamBridge bridge, PetExpressions expressions, PetIdleMotion motion,
            PetFinalApply finalApply, UiClock clock, string settingsPath)
        {
            var host = runner.GetComponent<ModelHost>();
            var modelId = host != null ? host.CurrentId : "m6-ui-dafeiyu";
            if (expressions == null || expressions.Count == 0 || motion == null || motion.ActionCount < 2)
            {
                Check(report, "p1101.setup", "True", "False");
                return;
            }

            var preExpr = expressions.NameAt(0);
            var presetExpr = expressions.Count > 1 ? expressions.NameAt(1) : preExpr;
            var actions = new List<string>();
            for (var i = 1; i < motion.ActionCount; i++)
            {
                var name = motion.ActionNameAt(i);
                if (!string.IsNullOrEmpty(name) && name != "IDLE" && motion.HasAction(name))
                {
                    actions.Add(name);
                }
            }

            var presetMotion = actions.Count > 0 ? actions[0] : string.Empty;
            var preMotion = actions.Count > 1 ? actions[1] : (actions.Count > 0 ? actions[0] : "IDLE");
            const string presetId = "p_p1101_active_entry";
            var settings = SettingsStore.Current;
            if (settings.customPresets == null) settings.customPresets = new List<CustomPreset>();
            settings.customPresets.RemoveAll(p => p != null && p.id == presetId);
            settings.customPresets.Add(new CustomPreset
            {
                id = presetId,
                name = "P1101入口预设",
                modelId = modelId,
                expressionNames = new List<string> { presetExpr },
                motionName = presetMotion,
                duration = 30f,
                fade = 0.3f,
                createdAt = 1765800100000L,
                @params = new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "ParamMouthForm", value = 0.87f },
                    new CustomPresetParam { id = "ParamBrowLY", value = 0.67f }
                }
            });
            SettingsStore.Save();

            foreach (var entry in new[] { "edit", "new", "fromCurrent" })
            {
                foreach (var exit in new[] { "cancel", "close", "saveOnly" })
                {
                    var tag = entry + "." + exit;
                    if (panel.PresetWizardOpenForTest) panel.ClickPresetWizardButtonForTest("✕");
                    if (panel.PresetDiscardConfirmOpenForTest)
                    {
                        panel.ClickPresetDiscardConfirmForTest(true);
                    }

                    expressions.CancelFlash();
                    expressions.ClearManualExpressions();
                    expressions.SetManualExpressions(new[] { preExpr }, false);
                    if (preMotion != "IDLE" && motion.HasAction(preMotion)) motion.PlayAction(preMotion);
                    else motion.Play(0);
                    clock.Now += 0.5f;
                    finalApply.OnLateUpdate();
                    InvokePrivate(panel, "Update");
                    var preExprText = string.Join("+", expressions.ManualNames.ToArray());
                    var preMotionName = motion.CurrentAction;
                    var preParams = SnapshotParamsForTest(bridge);
                    var preManualSettings = SnapshotManualSettings();
                    var preLiveSettings = SnapshotLiveSettingsForTest();
                    var preRaw = File.Exists(settingsPath) ? File.ReadAllText(settingsPath) : string.Empty;

                    var preset = settings.customPresets.FirstOrDefault(p => p != null && p.id == presetId);
                    if (preset == null)
                    {
                        Check(report, "p1101." + tag + ".preset", "True", "False");
                        continue;
                    }

                    panel.RebuildLayout();
                    panel.Open();
                    panel.SelectGroup(PresetTexts.GroupName);
                    InvokePrivate(panel, "Update");
                    var applyOk = panel.ClickPresetRowActionForTest(presetId, PresetTexts.RowApply);
                    clock.Now += 0.7f;
                    finalApply.OnLateUpdate();
                    InvokePrivate(panel, "Update");
                    var activeOk = applyOk && runner.IsActive && runner.ActivePresetId == presetId;
                    PresetLogs.Clear();
                    var openOk = false;
                    if (entry == "edit")
                    {
                        openOk = panel.ClickPresetRowActionForTest(presetId, PresetTexts.RowEdit);
                    }
                    else if (entry == "new")
                    {
                        openOk = panel.ClickPresetEntryForTest(PresetTexts.NewPreset);
                    }
                    else
                    {
                        openOk = panel.ClickPresetEntryForTest(PresetTexts.FromCurrentSave);
                    }

                    var reason = entry == "edit" ? "edit"
                        : (entry == "new" ? "new" : "fromCurrent");
                    var endLogOk = PresetLogs.Any(l =>
                        l.StartsWith("CI_PRESET end id=" + presetId + " ", StringComparison.Ordinal)
                        && l.Contains("reason=" + reason + " ")
                        && l.Contains("cleanup="));
                    Check(report, "p1101." + tag + ".open", "True|True|True",
                        activeOk + "|" + openOk + "|" + panel.PresetWizardOpenForTest);
                    Check(report, "p1101." + tag + ".endLog", "True", endLogOk.ToString());
                    Check(report, "p1101." + tag + ".preview", "True",
                        runner.IsPreviewSessionActive.ToString());

                    var countBefore = settings.customPresets.Count;
                    if (exit == "close")
                    {
                        var closed = panel.ClickPresetWizardButtonForTest("✕");
                        Check(report, "p1101." + tag + ".closeExit", "True|False",
                            closed + "|" + panel.PresetWizardOpenForTest);
                    }
                    else if (exit == "cancel")
                    {
                        var dirty = panel.ClickPresetWizardExpressionForTest(presetExpr);
                        if (!dirty) dirty = panel.ClickPresetWizardExpressionForTest(preExpr);
                        var clickedClose = panel.ClickPresetWizardButtonForTest("✕");
                        var confirmOpen = panel.PresetDiscardConfirmOpenForTest;
                        var confirmed = confirmOpen && panel.ClickPresetDiscardConfirmForTest(true);
                        Check(report, "p1101." + tag + ".cancelExit", "True|True|True|True|False",
                            dirty + "|" + clickedClose + "|" + confirmOpen + "|" + confirmed + "|"
                            + panel.PresetWizardOpenForTest);
                    }
                    else
                    {
                        if (entry == "new")
                        {
                            panel.ClickPresetWizardExpressionForTest(presetExpr);
                        }

                        var stepsOk = true;
                        for (var i = 0; i < 4; i++)
                        {
                            stepsOk = stepsOk && panel.ClickPresetWizardButtonForTest(PresetTexts.Next);
                        }

                        var saved = stepsOk
                            && panel.ClickPresetWizardButtonForTest(PresetTexts.SaveOnly);
                        Check(report, "p1101." + tag + ".saveOnlyExit", "True|False|False|True",
                            saved + "|" + panel.PresetWizardOpenForTest + "|"
                            + runner.IsPreviewSessionActive + "|" + stepsOk);
                    }

                    clock.Now += 1.4f;
                    finalApply.OnLateUpdate();
                    InvokePrivate(panel, "Update");
                    var exprRestored = string.Join("+", expressions.ManualNames.ToArray()) == preExprText;
                    var motionRestored = motion.CurrentAction == preMotionName;
                    var paramsRestored = MaxParamDeltaForTest(preParams, bridge) < 0.03f;
                    var stateClean = !runner.IsActive && !runner.IsPreviewSessionActive
                        && !runner.IsCleaningUp && !runner.HasPresetLayer;
                    Check(report, "p1101." + tag + ".restore", "True|True|True",
                        (exprRestored && motionRestored) + "|" + paramsRestored + "|" + stateClean);
                    Check(report, "p1101." + tag + ".manualSettings", preManualSettings,
                        SnapshotManualSettings());
                    if (exit == "saveOnly")
                    {
                        var countAfter = SettingsStore.Current.customPresets.Count;
                        var countOk = entry == "edit"
                            ? countAfter == countBefore
                            : countAfter == countBefore + 1;
                        Check(report, "p1101." + tag + ".savedPreset", "True",
                            countOk.ToString());
                    }
                    else
                    {
                        var liveSame = SnapshotLiveSettingsForTest() == preLiveSettings;
                        var rawSame = (File.Exists(settingsPath) ? File.ReadAllText(settingsPath) : string.Empty)
                            == preRaw;
                        Check(report, "p1101." + tag + ".settingsUntouched", "True|True",
                            liveSame + "|" + rawSame);
                    }
                }
            }

            if (panel.PresetWizardOpenForTest) panel.ClickPresetWizardButtonForTest("✕");
            if (panel.PresetDiscardConfirmOpenForTest) panel.ClickPresetDiscardConfirmForTest(true);
            panel.Open();
            panel.SelectGroup(PresetTexts.GroupName);
        }

        private static void RunBlankActiveWizardEntryCases(TestReport report, SettingsPanel panel,
            PetPresetRunner runner, ParamBridge bridge, PetExpressions expressions, PetIdleMotion motion,
            PetFinalApply finalApply, UiClock clock, string settingsPath)
        {
            var host = runner.GetComponent<ModelHost>();
            var modelId = host != null ? host.CurrentId : "m6-ui-dafeiyu";
            if (expressions == null || motion == null || motion.ActionCount < 2)
            {
                Check(report, "p1101blank.setup", "True", "False");
                return;
            }

            var expressionNames = new List<string>();
            for (var i = 0; i < expressions.Count; i++) expressionNames.Add(expressions.NameAt(i));
            if (!expressionNames.Contains("爱心眼"))
            {
                Check(report, "p1101blank.setup", "True", "False");
                return;
            }

            var actions = new List<string>();
            for (var i = 1; i < motion.ActionCount; i++)
            {
                var name = motion.ActionNameAt(i);
                if (!string.IsNullOrEmpty(name) && name != "IDLE" && motion.HasAction(name))
                {
                    actions.Add(name);
                }
            }

            var presetMotion = actions.Contains("狗尾草切换出来")
                ? "狗尾草切换出来"
                : (actions.Count > 0 ? actions[0] : string.Empty);
            const string presetId = "p_p1101_blank_entry";
            var settings = SettingsStore.Current;
            if (settings.customPresets == null) settings.customPresets = new List<CustomPreset>();
            settings.customPresets.RemoveAll(p => p != null && p.id == presetId);
            settings.customPresets.Add(new CustomPreset
            {
                id = presetId,
                name = "P1101空白入口预设",
                modelId = modelId,
                expressionNames = new List<string> { "爱心眼" },
                motionName = presetMotion,
                duration = 30f,
                fade = 0.3f,
                createdAt = 1765800200000L,
                @params = new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "ParamMouthForm", value = 0.87f },
                    new CustomPresetParam { id = "ParamBrowLY", value = 0.67f }
                }
            });
            settings.manualExpressions = new List<string>();
            settings.manualMotion = string.Empty;
            SettingsStore.Save();

            var store = host != null && host.CurrentModel != null
                ? host.CurrentModel.GetComponent<CubismParameterStore>() : null;
            Check(report, "p1101blank.store", "True",
                (store != null && store.enabled).ToString());

            foreach (var entry in new[] { "edit", "new", "fromCurrent" })
            {
                foreach (var exit in new[] { "cancel", "close", "saveOnly" })
                {
                    var tag = entry + "." + exit;
                    if (panel.PresetWizardOpenForTest) panel.ClickPresetWizardButtonForTest("✕");
                    if (panel.PresetDiscardConfirmOpenForTest)
                    {
                        panel.ClickPresetDiscardConfirmForTest(true);
                    }

                    expressions.CancelFlash();
                    expressions.SetManualExpressions(new string[0], false);
                    motion.Play(0);
                    var liveSettings = SettingsStore.Current;
                    if (liveSettings.manualExpressions == null)
                    {
                        liveSettings.manualExpressions = new List<string>();
                    }

                    liveSettings.manualExpressions.Clear();
                    liveSettings.manualMotion = string.Empty;
                    SettingsStore.Save();
                    panel.RebuildLayout();
                    panel.Open();
                    panel.SelectGroup(PresetTexts.GroupName);
                    clock.Now += 0.5f;
                    finalApply.OnLateUpdate();
                    InvokePrivate(panel, "Update");

                    var baseline = SnapshotModelParamsForTest(host.CurrentModel);
                    var preManualSettings = SnapshotManualSettings();
                    var preLiveSettings = SnapshotLiveSettingsForTest();
                    var preRaw = File.Exists(settingsPath) ? File.ReadAllText(settingsPath) : string.Empty;
                    var blankEntry = expressions.ManualNames.Count == 0
                        && motion.CurrentAction == "IDLE";

                    var applyOk = panel.ClickPresetRowActionForTest(presetId, PresetTexts.RowApply);
                    clock.Now += 0.7f;
                    finalApply.OnLateUpdate();
                    InvokePrivate(panel, "Update");
                    StepActiveMotionForTest(bridge, motion, 0.3f);
                    clock.Now += 0.05f;
                    finalApply.OnLateUpdate();
                    var activeOk = applyOk && runner.IsActive && runner.ActivePresetId == presetId;
                    var drivenIds = new List<string>(expressions.ActiveExpressionParameterIds);
                    var nonCommon = drivenIds.Any(id =>
                        !CustomPresetCatalog.CommonParamIds.Contains(id));
                    store.SaveParameters();
                    PresetLogs.Clear();

                    var openOk = false;
                    if (entry == "edit")
                    {
                        openOk = panel.ClickPresetRowActionForTest(presetId, PresetTexts.RowEdit);
                    }
                    else if (entry == "new")
                    {
                        openOk = panel.ClickPresetEntryForTest(PresetTexts.NewPreset);
                    }
                    else
                    {
                        openOk = panel.ClickPresetEntryForTest(PresetTexts.FromCurrentSave);
                    }

                    var reason = entry == "edit" ? "edit"
                        : (entry == "new" ? "new" : "fromCurrent");
                    var endLogOk = PresetLogs.Any(l =>
                        l.StartsWith("CI_PRESET end id=" + presetId + " ", StringComparison.Ordinal)
                        && l.Contains("reason=" + reason + " ")
                        && l.Contains("cleanup="));
                    Check(report, "p1101blank." + tag + ".open", "True|True|True|True|True",
                        (blankEntry + "|" + activeOk + "|" + openOk + "|"
                            + (drivenIds.Count > 0 && nonCommon) + "|" + endLogOk).ToString());

                    store.RestoreParameters();
                    ApplyBlinkForTest(host.CurrentModel);
                    clock.Now += 0.05f;
                    finalApply.OnLateUpdate();
                    InvokePrivate(panel, "Update");
                    var cleanupDuringPreview = expressions.HasManualCleanupForTest
                        || runner.IsCleaningUp;

                    var countBefore = settings.customPresets.Count;
                    if (exit == "close")
                    {
                        var closed = panel.ClickPresetWizardButtonForTest("✕");
                        Check(report, "p1101blank." + tag + ".closeExit", "True|False",
                            closed + "|" + panel.PresetWizardOpenForTest);
                    }
                    else if (exit == "cancel")
                    {
                        var stepped = panel.ClickPresetWizardButtonForTest(PresetTexts.Next)
                            && panel.ClickPresetWizardButtonForTest(PresetTexts.Next)
                            && panel.ClickPresetWizardButtonForTest(PresetTexts.Next);
                        var dirtied = stepped && panel.ClickPresetWizardChoiceForTest(
                            true, PresetTexts.Duration30);
                        var clickedClose = panel.ClickPresetWizardButtonForTest("✕");
                        var confirmOpen = panel.PresetDiscardConfirmOpenForTest;
                        var confirmed = confirmOpen && panel.ClickPresetDiscardConfirmForTest(true);
                        Check(report, "p1101blank." + tag + ".cancelExit",
                            "True|True|True|True|True|False",
                            (dirtied + "|" + clickedClose + "|" + confirmOpen + "|" + confirmed
                                + "|" + stepped + "|" + panel.PresetWizardOpenForTest).ToString());
                    }
                    else
                    {
                        var madeContent = true;
                        if (entry != "edit")
                        {
                            madeContent = panel.ClickPresetWizardButtonForTest(PresetTexts.Next)
                                && panel.SetPresetWizardSliderForTest("ParamMouthForm", 0.4f);
                        }

                        var stepsOk = madeContent;
                        var nextCount = entry == "edit" ? 4 : 3;
                        for (var i = 0; i < nextCount; i++)
                        {
                            stepsOk = stepsOk && panel.ClickPresetWizardButtonForTest(PresetTexts.Next);
                        }

                        var saved = stepsOk
                            && panel.ClickPresetWizardButtonForTest(PresetTexts.SaveOnly);
                        Check(report, "p1101blank." + tag + ".saveOnlyExit",
                            "True|True|False|False|True",
                            (saved + "|" + madeContent + "|" + panel.PresetWizardOpenForTest + "|"
                                + runner.IsPreviewSessionActive + "|" + stepsOk).ToString());
                    }

                    clock.Now += 0.1f;
                    finalApply.OnLateUpdate();
                    InvokePrivate(panel, "Update");
                    clock.Now += 1.4f;
                    ApplyBlinkForTest(host.CurrentModel);
                    finalApply.OnLateUpdate();
                    InvokePrivate(panel, "Update");
                    var fullDelta = MaxModelParamDeltaForTest(baseline, host.CurrentModel);
                    var drivenDelta = MaxModelParamDeltaForIdsForTest(drivenIds, baseline,
                        host.CurrentModel);
                    var stateClean = !runner.IsActive && !runner.IsPreviewSessionActive
                        && !runner.IsCleaningUp && !runner.HasPresetLayer
                        && !expressions.HasManualCleanupForTest;
                    var manualClean = expressions.ManualNames.Count == 0
                        && motion.CurrentAction == "IDLE";
                    Check(report, "p1101blank." + tag + ".restore",
                        "True|True|True|True|True",
                        ((fullDelta < 0.03f) + "|" + (drivenDelta < 0.03f) + "|"
                            + cleanupDuringPreview + "|" + (manualClean && stateClean) + "|"
                            + (SnapshotManualSettings() == preManualSettings)).ToString());
                    if (exit == "saveOnly")
                    {
                        var countAfter = SettingsStore.Current.customPresets.Count;
                        var countOk = entry == "edit"
                            ? countAfter == countBefore
                            : countAfter == countBefore + 1;
                        Check(report, "p1101blank." + tag + ".savedPreset", "True",
                            countOk.ToString());
                    }
                    else
                    {
                        var liveSame = SnapshotLiveSettingsForTest() == preLiveSettings;
                        var rawSame = (File.Exists(settingsPath) ? File.ReadAllText(settingsPath) : string.Empty)
                            == preRaw;
                        Check(report, "p1101blank." + tag + ".settingsUntouched", "True|True",
                            liveSame + "|" + rawSame);
                    }
                }
            }

            if (panel.PresetWizardOpenForTest) panel.ClickPresetWizardButtonForTest("✕");
            if (panel.PresetDiscardConfirmOpenForTest) panel.ClickPresetDiscardConfirmForTest(true);
            panel.Open();
            panel.SelectGroup(PresetTexts.GroupName);
        }

        private static void RunIdlePresetUiCases(TestReport report, SettingsPanel panel, ModelHost host,
            PetPresetRunner runner, ParamBridge bridge, PetExpressions expressions, PetIdleMotion motion,
            PetFinalApply finalApply, UiClock clock, string settingsPath)
        {
            if (host == null || bridge == null || expressions == null || motion == null)
            {
                Check(report, "p111ui.setup", "True", "False");
                return;
            }

            var modelId = host.CurrentId ?? string.Empty;
            const string toggleId = "p_ui_idle_toggle";
            const string activeId = "p_ui_idle_active";
            const string deleteId = "p_ui_idle_delete";
            var settings = SettingsStore.Current;
            if (settings.customPresets == null) settings.customPresets = new List<CustomPreset>();
            settings.customPresets.RemoveAll(p => p != null
                && (p.id == toggleId || p.id == activeId || p.id == deleteId));
            var savedAutoMode = settings.autoMode;
            var savedIdleActionsEnabled = settings.idleActionsEnabled;
            var savedIdleMotions = settings.idleMotions;
            var savedIdleExpressions = settings.idleExpressions;
            var savedIdleSmiles = settings.idleSmiles;
            var idleActions = host.GetComponent<PetIdleActions>();
            if (idleActions == null) idleActions = host.gameObject.AddComponent<PetIdleActions>();
            InvokePrivate(idleActions, "Awake");
            idleActions.SetClockForTest(() => clock.Now);
            idleActions.SetIdlePresetRollForTest(() => 0f);

            settings.customPresets.Add(new CustomPreset
            {
                id = toggleId,
                name = "待机开关预设",
                modelId = modelId,
                idleEnabled = false,
                duration = 20f,
                fade = 0.25f,
                createdAt = 1765800300000L,
                @params = new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "ParamMouthForm", value = 0.45f }
                }
            });
            SettingsStore.Save();
            panel.RebuildLayout();
            panel.Open();
            panel.SelectGroup(PresetTexts.GroupName);
            InvokePrivate(panel, "Update");
            var rowsOff = panel.PresetRowTextsForTest();
            Check(report, "p111ui.rowDefaultOff", "True|False",
                (rowsOff.Any(t => t.Contains(PresetTexts.IdleToggleOff)) + "|"
                    + rowsOff.Any(t => t.Contains(PresetTexts.IdleToggleOn))).ToString());

            var toggleOn = panel.ClickPresetRowIdleToggleForTest(toggleId);
            var afterOn = SettingsStore.Current.customPresets.FirstOrDefault(p => p.id == toggleId);
            var diskOn = SettingsStore.LoadFrom(settingsPath).customPresets
                .FirstOrDefault(p => p.id == toggleId);
            Check(report, "p111ui.rowToggleOn", "True|True|True|True",
                (toggleOn + "|" + (afterOn != null && afterOn.idleEnabled) + "|"
                    + (diskOn != null && diskOn.idleEnabled) + "|"
                    + panel.PresetRowIdleEnabledForTest(toggleId)).ToString());
            Check(report, "p111ui.rowOnText", "True",
                panel.PresetRowTextsForTest().Any(t => t.Contains(PresetTexts.IdleToggleOn)).ToString());

            var toggleOff = panel.ClickPresetRowIdleToggleForTest(toggleId);
            var afterOff = SettingsStore.Current.customPresets.FirstOrDefault(p => p.id == toggleId);
            var diskOff = SettingsStore.LoadFrom(settingsPath).customPresets
                .FirstOrDefault(p => p.id == toggleId);
            Check(report, "p111ui.rowToggleOff", "True|False|False|False",
                (toggleOff + "|" + (afterOff != null && afterOff.idleEnabled) + "|"
                    + (diskOff != null && diskOff.idleEnabled) + "|"
                    + panel.PresetRowIdleEnabledForTest(toggleId)).ToString());

            var opened = panel.ClickPresetRowActionForTest(toggleId, PresetTexts.RowEdit);
            var stepsOk = opened;
            for (var i = 0; i < 4; i++)
            {
                stepsOk = stepsOk && panel.ClickPresetWizardButtonForTest(PresetTexts.Next);
            }

            Check(report, "p111ui.wizardOffPrefill", "True|4|False|True",
                (stepsOk + "|" + panel.PresetWizardStepForTest + "|"
                    + panel.PresetWizardIdleEnabledForTest + "|"
                    + panel.PresetWizardTextForTest.Contains(PresetTexts.IdleToggleOff)).ToString());
            var wizardToggleOn = panel.ClickPresetWizardIdleToggleForTest();
            Check(report, "p111ui.wizardToggleOn", "True|True|True",
                (wizardToggleOn + "|" + panel.PresetWizardIdleEnabledForTest + "|"
                    + panel.PresetWizardTextForTest.Contains(PresetTexts.IdleToggleOn)).ToString());
            var wizardSavedOn = panel.ClickPresetWizardButtonForTest(PresetTexts.SaveOnly);
            var savedOn = SettingsStore.Current.customPresets.FirstOrDefault(p => p.id == toggleId);
            var savedOnDisk = SettingsStore.LoadFrom(settingsPath).customPresets
                .FirstOrDefault(p => p.id == toggleId);
            Check(report, "p111ui.wizardSaveOn", "True|True|True",
                (wizardSavedOn + "|" + (savedOn != null && savedOn.idleEnabled) + "|"
                    + (savedOnDisk != null && savedOnDisk.idleEnabled)).ToString());

            panel.Open();
            panel.SelectGroup(PresetTexts.GroupName);
            InvokePrivate(panel, "Update");
            var reopened = panel.ClickPresetRowActionForTest(toggleId, PresetTexts.RowEdit);
            for (var i = 0; i < 4; i++) panel.ClickPresetWizardButtonForTest(PresetTexts.Next);
            Check(report, "p111ui.wizardOnPrefill", "True|True",
                (reopened + "|" + (panel.PresetWizardIdleEnabledForTest
                    && panel.PresetWizardTextForTest.Contains(PresetTexts.IdleToggleOn))).ToString());
            var wizardToggleOff = panel.ClickPresetWizardIdleToggleForTest();
            var wizardSavedOff = panel.ClickPresetWizardButtonForTest(PresetTexts.SaveOnly);
            var savedOff = SettingsStore.Current.customPresets.FirstOrDefault(p => p.id == toggleId);
            var savedOffDisk = SettingsStore.LoadFrom(settingsPath).customPresets
                .FirstOrDefault(p => p.id == toggleId);
            Check(report, "p111ui.wizardSaveOff", "True|True|False|False",
                (wizardToggleOff + "|" + wizardSavedOff + "|"
                    + (savedOff != null && savedOff.idleEnabled) + "|"
                    + (savedOffDisk != null && savedOffDisk.idleEnabled)).ToString());

            settings.idleMotions = new List<string>();
            settings.idleExpressions = new List<string>();
            settings.idleSmiles = new List<string>();
            settings.autoMode = true;
            settings.idleActionsEnabled = true;
            expressions.ClearManualExpressions();
            motion.Play(0);
            bridge.TrySet("ParamMouthForm", 0.1f);
            clock.Now += 0.5f;
            finalApply.OnLateUpdate();
            var activeBaselineMouth = bridge.Get("ParamMouthForm");
            settings.customPresets.Add(new CustomPreset
            {
                id = activeId,
                name = "待机取消测试",
                modelId = modelId,
                idleEnabled = true,
                duration = 30f,
                fade = 0.25f,
                createdAt = 1765800301000L,
                @params = new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "ParamMouthForm", value = 0.77f }
                }
            });
            SettingsStore.Save();
            panel.RebuildLayout();
            panel.Open();
            panel.SelectGroup(PresetTexts.GroupName);
            InvokePrivate(panel, "Update");
            panel.Close();
            idleActions.RequestNextActionForTest();
            clock.Now += 0.1f;
            InvokePrivate(idleActions, "Update");
            clock.Now += 0.3f;
            finalApply.OnLateUpdate();
            panel.Open();
            panel.SelectGroup(PresetTexts.GroupName);
            InvokePrivate(panel, "Update");
            Check(report, "p111ui.idlePoolTriggerActive", "True|True|p_ui_idle_active",
                (runner.IsActive + "|" + runner.IsIdleApplied + "|" + runner.ActivePresetId).ToString());
            Check(report, "p111ui.idlePoolTriggeredParam", "0.77", F2(bridge.Get("ParamMouthForm")));

            PresetLogs.Clear();
            var activeToggleOff = panel.ClickPresetRowIdleToggleForTest(activeId);
            var activeAfterOff = SettingsStore.Current.customPresets
                .FirstOrDefault(p => p.id == activeId);
            var activeDiskOff = SettingsStore.LoadFrom(settingsPath).customPresets
                .FirstOrDefault(p => p.id == activeId);
            Check(report, "p111ui.activeToggleOffEnds", "True|False|False|False|False",
                (activeToggleOff + "|" + runner.IsActive + "|" + runner.IsIdleApplied + "|"
                    + (activeAfterOff != null && activeAfterOff.idleEnabled) + "|"
                    + (activeDiskOff != null && activeDiskOff.idleEnabled)).ToString());
            Check(report, "p111ui.activeToggleOffLog", "True",
                PresetLogs.Any(l => l.StartsWith("CI_PRESET end id=" + activeId + " ")
                    && l.Contains("reason=idleToggle")).ToString());
            clock.Now += 0.7f;
            finalApply.OnLateUpdate();
            clock.Now += 1.4f;
            finalApply.OnLateUpdate();
            InvokePrivate(panel, "Update");
            Check(report, "p111ui.activeToggleOffRestore", "True|True|False",
                ((Mathf.Abs(bridge.Get("ParamMouthForm") - activeBaselineMouth) < 0.03f) + "|"
                    + (!runner.IsCleaningUp) + "|" + runner.HasPresetLayer).ToString());

            var idleSwitchPreset = SettingsStore.Current.customPresets
                .FirstOrDefault(p => p.id == activeId);
            if (idleSwitchPreset != null)
            {
                idleSwitchPreset.idleEnabled = true;
                SettingsStore.Current.idleActionsEnabled = true;
                SettingsStore.Save();
                panel.RebuildLayout();
                panel.Open();
                panel.SelectGroup(PresetTexts.GroupName);
                InvokePrivate(panel, "Update");
                panel.Close();
                idleActions.RequestNextActionForTest();
                clock.Now += 0.1f;
                InvokePrivate(idleActions, "Update");
                clock.Now += 0.3f;
                finalApply.OnLateUpdate();
                var switchPresetActive = runner.IsActive && runner.ActivePresetId == activeId
                    && runner.IsIdleApplied;
                panel.Open();
                PresetLogs.Clear();
                panel.ToggleSwitch("待机动作");
                Check(report, "p111ui.idleActionsOffEnds", "True|False|False|True|True",
                    (switchPresetActive + "|" + runner.IsActive + "|" + runner.IsIdleApplied + "|"
                        + (!SettingsStore.Current.idleActionsEnabled) + "|"
                        + PresetLogs.Any(l => l.StartsWith("CI_PRESET end id=" + activeId + " ")
                            && l.Contains("reason=idleActions"))).ToString());
                clock.Now += 0.7f;
                finalApply.OnLateUpdate();
                clock.Now += 1.4f;
                finalApply.OnLateUpdate();
                InvokePrivate(panel, "Update");
                Check(report, "p111ui.idleActionsOffRestore", "True|True",
                    ((Mathf.Abs(bridge.Get("ParamMouthForm") - activeBaselineMouth) < 0.03f) + "|"
                        + (!runner.IsCleaningUp)).ToString());
                idleSwitchPreset.idleEnabled = false;
                SettingsStore.Current.idleActionsEnabled = true;
                motion.Play(0);
                expressions.ClearManualExpressions();
                SettingsStore.Save();
                panel.RebuildLayout();
                panel.Open();
                panel.SelectGroup(PresetTexts.GroupName);
                InvokePrivate(panel, "Update");
            }

            var manualTakeoverAction = motion.ActionCount > 1 ? motion.ActionNameAt(1) : string.Empty;
            var activePresetForTakeover = SettingsStore.Current.customPresets
                .FirstOrDefault(p => p.id == activeId);
            if (activePresetForTakeover != null && !string.IsNullOrEmpty(manualTakeoverAction))
            {
                var preManualMotion = SettingsStore.Current.manualMotion;
                activePresetForTakeover.idleEnabled = true;
                SettingsStore.Save();
                panel.RebuildLayout();
                panel.Open();
                panel.SelectGroup(PresetTexts.GroupName);
                InvokePrivate(panel, "Update");
                panel.Close();
                idleActions.RequestNextActionForTest();
                clock.Now += 0.1f;
                InvokePrivate(idleActions, "Update");
                clock.Now += 0.3f;
                finalApply.OnLateUpdate();
                var takeoverWasActive = runner.IsActive && runner.ActivePresetId == activeId
                    && runner.IsIdleApplied;
                panel.Open();
                panel.SelectGroup(PresetTexts.GroupName);
                InvokePrivate(panel, "Update");
                PresetLogs.Clear();
                panel.SelectAction(manualTakeoverAction);
                Check(report, "p111ui.manualTakeoverEnds", "True|True|False|True|" + manualTakeoverAction,
                    (takeoverWasActive + "|" + (!runner.IsActive) + "|"
                        + runner.IsIdleApplied + "|"
                        + PresetLogs.Any(l => l.StartsWith("CI_PRESET end id=" + activeId + " ")
                            && l.Contains("reason=manualAction")) + "|"
                        + motion.CurrentAction).ToString());
                clock.Now += 0.7f;
                finalApply.OnLateUpdate();
                clock.Now += 1.4f;
                finalApply.OnLateUpdate();
                InvokePrivate(panel, "Update");
                SettingsStore.Current.manualMotion = preManualMotion;
                SettingsStore.Current.autoMode = true;
                SettingsStore.Current.idleActionsEnabled = true;
                activePresetForTakeover.idleEnabled = false;
                motion.Play(0);
                expressions.ClearManualExpressions();
                SettingsStore.Save();
                panel.RebuildLayout();
                panel.Open();
                panel.SelectGroup(PresetTexts.GroupName);
                InvokePrivate(panel, "Update");
            }

            settings.customPresets.Add(new CustomPreset
            {
                id = deleteId,
                name = "待机删除测试",
                modelId = modelId,
                idleEnabled = true,
                duration = 30f,
                fade = 0.25f,
                createdAt = 1765800302000L,
                @params = new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "ParamMouthForm", value = 0.64f }
                }
            });
            SettingsStore.Save();
            panel.RebuildLayout();
            panel.Open();
            panel.SelectGroup(PresetTexts.GroupName);
            InvokePrivate(panel, "Update");
            panel.Close();
            idleActions.RequestNextActionForTest();
            clock.Now += 0.1f;
            InvokePrivate(idleActions, "Update");
            clock.Now += 0.3f;
            finalApply.OnLateUpdate();
            var deleteWasActive = runner.IsActive && runner.ActivePresetId == deleteId
                && runner.IsIdleApplied;
            panel.Open();
            panel.SelectGroup(PresetTexts.GroupName);
            InvokePrivate(panel, "Update");
            panel.ClickPresetRowActionForTest(deleteId, PresetTexts.RowDelete);
            var deleteConfirmed = panel.ClickPresetDeleteConfirmForTest(true);
            var deleteRemoved = SettingsStore.Current.customPresets
                .All(p => p == null || p.id != deleteId);
            clock.Now += 0.7f;
            finalApply.OnLateUpdate();
            clock.Now += 1.4f;
            finalApply.OnLateUpdate();
            InvokePrivate(panel, "Update");
            Check(report, "p111ui.idleDeleteActive", "True|True|True|False|True",
                (deleteWasActive + "|" + deleteConfirmed + "|" + deleteRemoved + "|"
                    + runner.IsActive + "|"
                    + (Mathf.Abs(bridge.Get("ParamMouthForm") - activeBaselineMouth) < 0.03f)).ToString());
            Check(report, "p111ui.idleDeleteGoneFromSettings", "True",
                SettingsStore.LoadFrom(settingsPath).customPresets
                    .All(p => p == null || p.id != deleteId).ToString());

            idleActions.ClearIdlePresetRollForTest();
            idleActions.ClearClockForTest();
            InvokePrivate(idleActions, "StopCurrent");
            settings.customPresets.RemoveAll(p => p != null
                && (p.id == toggleId || p.id == activeId || p.id == deleteId));
            settings.autoMode = savedAutoMode;
            settings.idleActionsEnabled = savedIdleActionsEnabled;
            settings.idleMotions = savedIdleMotions;
            settings.idleExpressions = savedIdleExpressions;
            settings.idleSmiles = savedIdleSmiles;
            SettingsStore.Save();
            panel.RebuildLayout();
            panel.Open();
            panel.SelectGroup(PresetTexts.GroupName);
            InvokePrivate(panel, "Update");
        }

        private static string FindPresetExpressionName(PetExpressions expressions, string preferred,
            int fallbackIndex, string avoid = null)
        {
            if (expressions != null)
            {
                for (var i = 0; i < expressions.Count; i++)
                {
                    if (expressions.NameAt(i) == preferred && preferred != avoid) return preferred;
                }

                for (var i = 0; i < expressions.Count; i++)
                {
                    var name = expressions.NameAt(i);
                    if (!string.IsNullOrEmpty(name) && name != avoid) return name;
                }
            }

            return string.Empty;
        }

        private static string FindPresetActionName(PetIdleMotion motion, string needle, int fallbackIndex)
        {
            if (motion != null)
            {
                for (var i = 1; i < motion.ActionCount; i++)
                {
                    var name = motion.ActionNameAt(i);
                    if (!string.IsNullOrEmpty(name) && name.Contains(needle)) return name;
                }

                if (motion.ActionCount > 1)
                {
                    var idx = Mathf.Clamp(fallbackIndex, 1, motion.ActionCount - 1);
                    return motion.ActionNameAt(idx);
                }
            }

            return string.Empty;
        }

        private static void ResetIdleRegressionBlankState(PetExpressions expressions,
            PetIdleMotion motion, PetFinalApply finalApply, UiClock clock)
        {
            expressions.CancelFlash();
            expressions.ClearManualExpressions();
            motion.Play(0);
            if (motion.RuntimeSampler != null) motion.RuntimeSampler.StopImmediate();
            clock.Now += 0.5f;
            finalApply.OnLateUpdate();
        }

        private static void SettleIdleRegression(PetFinalApply finalApply, SettingsPanel panel,
            UiClock clock, CubismModel model)
        {
            clock.Now += 0.1f;
            finalApply.OnLateUpdate();
            InvokePrivate(panel, "Update");
            clock.Now += 1.4f;
            ApplyBlinkForTest(model);
            finalApply.OnLateUpdate();
            InvokePrivate(panel, "Update");
        }

        private static bool TriggerIdlePresetFromClosedPanel(PetIdleActions idleActions,
            SettingsPanel panel, PetFinalApply finalApply, UiClock clock)
        {
            if (panel.IsOpen) panel.Close();
            idleActions.RequestNextActionForTest();
            clock.Now += 0.1f;
            InvokePrivate(idleActions, "Update");
            clock.Now += 0.3f;
            finalApply.OnLateUpdate();
            return true;
        }

        private static void OpenPresetGroupForTest(SettingsPanel panel)
        {
            panel.Open();
            panel.SelectGroup(PresetTexts.GroupName);
            InvokePrivate(panel, "Update");
        }

        private static void CheckIdleRegressionClean(TestReport report, string tag,
            PetPresetRunner runner, PetExpressions expressions, PetIdleMotion motion,
            string idleActionName, Dictionary<string, float> baseline, CubismModel model,
            string settingsPath, string presetId, string expectedExpr, string forbiddenExpr,
            string actionName, bool expectPreset)
        {
            var stateClean = !runner.IsActive && !runner.IsPreviewSessionActive
                && !runner.IsCleaningUp && !runner.HasPresetLayer
                && !expressions.HasManualCleanupForTest;
            var fullDelta = MaxModelParamDeltaForTest(baseline, model);
            var manualNames = string.Join("+", expressions.ManualNames.ToArray());
            var current = SettingsStore.Current;
            var preset = current.customPresets.FirstOrDefault(p => p != null && p.id == presetId);
            var disk = SettingsStore.LoadFrom(settingsPath).customPresets
                .FirstOrDefault(p => p != null && p.id == presetId);
            var oldAbsent = string.IsNullOrEmpty(forbiddenExpr)
                || current.customPresets.All(p => p == null || p.id != presetId
                    || p.expressionNames == null || !p.expressionNames.Contains(forbiddenExpr));
            var newOk = preset != null && preset.expressionNames != null
                && preset.expressionNames.Contains(expectedExpr)
                && (string.IsNullOrEmpty(forbiddenExpr)
                    || !preset.expressionNames.Contains(forbiddenExpr))
                && preset.motionName == actionName && preset.idleEnabled;
            var diskOk = disk == null
                ? !expectPreset
                : (disk.expressionNames != null && disk.expressionNames.Contains(expectedExpr)
                    && (string.IsNullOrEmpty(forbiddenExpr)
                        || !disk.expressionNames.Contains(forbiddenExpr))
                    && disk.motionName == actionName);
            var manualSettingsOk = (current.manualExpressions == null
                    || current.manualExpressions.Count == 0)
                && string.IsNullOrEmpty(current.manualMotion);
            var pass = fullDelta < 0.03f && manualNames.Length == 0
                && motion.CurrentAction == idleActionName && stateClean && oldAbsent
                && (expectPreset ? newOk : preset == null) && diskOk && manualSettingsOk;
            Check(report, tag, pass,
                "delta=" + fullDelta.ToString("0.000") + " manual=[" + manualNames
                + "] selected=[" + expressions.SelectedName + "] motion=" + motion.CurrentAction
                + " runner=(" + runner.IsActive + "," + runner.IsPreviewSessionActive + ","
                + runner.IsCleaningUp + "," + runner.HasPresetLayer + ") cleanupExpr="
                + expressions.HasManualCleanupForTest + " oldAbsent=" + oldAbsent
                + " preset=" + (preset != null) + " presetOk=" + newOk + " diskOk=" + diskOk
                + " manualSettingsOk=" + manualSettingsOk);
        }

        private static void RunIdlePresetLeakRegressionCases(TestReport report, SettingsPanel panel,
            ModelHost host, PetPresetRunner runner, ParamBridge bridge, PetExpressions expressions,
            PetIdleMotion motion, PetFinalApply finalApply, UiClock clock, string settingsPath)
        {
            if (host == null || host.CurrentModel == null || expressions == null
                || motion == null || bridge == null || motion.ActionCount < 2)
            {
                Check(report, "p111reg.setup", "True", "False");
                return;
            }

            var modelId = host.CurrentId ?? string.Empty;
            var oldExpr = FindPresetExpressionName(expressions, "爱心眼", 1);
            var newExpr = FindPresetExpressionName(expressions, "屑屑眼", 2, oldExpr);
            var action = FindPresetActionName(motion, "举手", 1);
            if (string.IsNullOrEmpty(oldExpr) || string.IsNullOrEmpty(newExpr)
                || string.IsNullOrEmpty(action) || oldExpr == newExpr)
            {
                Check(report, "p111reg.setup", "True",
                    "old=" + oldExpr + " new=" + newExpr + " action=" + action);
                return;
            }

            var idleActionName = motion.ActionNameAt(0);
            var idleActions = host.GetComponent<PetIdleActions>();
            if (idleActions == null) idleActions = host.gameObject.AddComponent<PetIdleActions>();
            InvokePrivate(idleActions, "Awake");
            idleActions.SetClockForTest(() => clock.Now);
            idleActions.SetIdlePresetRollForTest(() => 0f);

            var settings = SettingsStore.Current;
            if (settings.customPresets == null) settings.customPresets = new List<CustomPreset>();
            var savedAutoMode = settings.autoMode;
            var savedIdleEnabled = settings.idleActionsEnabled;
            var savedIdleMotions = settings.idleMotions;
            var savedIdleExpressions = settings.idleExpressions;
            var savedIdleSmiles = settings.idleSmiles;
            var savedManualExpressions = new List<string>(settings.manualExpressions ?? new List<string>());
            var savedManualMotion = settings.manualMotion ?? string.Empty;
            var savedSmileOn = settings.smileEnabled;
            var savedSway = settings.swayEnabled;
            var store = host.CurrentModel.GetComponent<CubismParameterStore>();
            var ids = new[]
            {
                "p_reg_saveonly", "p_reg_saveapply", "p_reg_auto_mode",
                "p_reg_idle_actions", "p_reg_selfheal_auto", "p_reg_selfheal_idle",
                "p_reg_blocking"
            };
            settings.customPresets.RemoveAll(p => p != null && ids.Contains(p.id));
            settings.smileEnabled = false;
            settings.swayEnabled = false;
            ClearSmileForEditorTest(expressions);
            settings.idleMotions = new List<string>();
            settings.idleExpressions = new List<string>();
            settings.idleSmiles = new List<string>();
            settings.autoMode = true;
            settings.idleActionsEnabled = true;
            settings.manualExpressions = new List<string>();
            settings.manualMotion = string.Empty;

            // 1) 待机预设 active（爱心眼+举手）→ 编辑为屑屑眼+举手 → 保存/仅保存 → 关自动模式 → 关待机动作 → 删除
            foreach (var applyAfter in new[] { false, true })
            {
                var tag = applyAfter ? "p111reg.saveApply" : "p111reg.saveOnly";
                var presetId = applyAfter ? "p_reg_saveapply" : "p_reg_saveonly";
                if (panel.PresetWizardOpenForTest) panel.ClickPresetWizardButtonForTest("✕");
                if (panel.PresetDiscardConfirmOpenForTest) panel.ClickPresetDiscardConfirmForTest(true);
                settings.customPresets.RemoveAll(p => p != null && p.id == presetId);
                ResetIdleRegressionBlankState(expressions, motion, finalApply, clock);
                settings.autoMode = true;
                settings.idleActionsEnabled = true;
                settings.manualExpressions = new List<string>();
                settings.manualMotion = string.Empty;
                settings.customPresets.Add(new CustomPreset
                {
                    id = presetId,
                    name = applyAfter ? "待机编辑保存应用" : "待机编辑仅保存",
                    modelId = modelId,
                    idleEnabled = true,
                    expressionNames = new List<string> { oldExpr },
                    motionName = action,
                    duration = 30f,
                    fade = 0.25f,
                    createdAt = 1765800400000L + (applyAfter ? 1 : 0),
                    @params = new List<CustomPresetParam>()
                });
                SettingsStore.Save();
                panel.RebuildLayout();
                OpenPresetGroupForTest(panel);
                finalApply.OnLateUpdate();
                var baseline = SnapshotModelParamsForTest(host.CurrentModel);

                var closedOk = TriggerIdlePresetFromClosedPanel(idleActions, panel, finalApply, clock);
                var activeIdle = runner.IsActive && runner.ActivePresetId == presetId
                    && runner.IsIdleApplied && expressions.IsManualSelected(oldExpr)
                    && motion.CurrentAction == action;
                Check(report, tag + ".idleActive", "True|True|True",
                    (closedOk + "|" + activeIdle + "|"
                        + (runner.IsActive && runner.IsIdleApplied)).ToString());
                if (store != null) store.SaveParameters();
                OpenPresetGroupForTest(panel);

                PresetLogs.Clear();
                var editClicked = panel.ClickPresetRowActionForTest(presetId, PresetTexts.RowEdit);
                var endEditIndex = PresetLogs.FindIndex(l =>
                    l.StartsWith("CI_PRESET end id=" + presetId + " ", StringComparison.Ordinal)
                    && l.Contains("reason=edit"));
                var previewEnterIndex = PresetLogs.FindIndex(l =>
                    l.StartsWith("CI_PRESET preview enter", StringComparison.Ordinal));
                var previewEnter = previewEnterIndex >= 0 ? PresetLogs[previewEnterIndex] : string.Empty;
                var blankSnapshot = previewEnter.Contains("expr=none") && previewEnter.Contains("motion=IDLE");
                Check(report, tag + ".editNoActiveSnapshot", "True|True|True|True|True",
                    (editClicked + "|" + panel.PresetWizardOpenForTest + "|"
                        + runner.IsPreviewSessionActive + "|" + (endEditIndex >= 0)
                        + "|" + (blankSnapshot && previewEnterIndex > endEditIndex)).ToString());

                var exprOff = panel.ClickPresetWizardExpressionForTest(oldExpr);
                var exprOn = panel.ClickPresetWizardExpressionForTest(newExpr);
                for (var i = 0; i < 4; i++) panel.ClickPresetWizardButtonForTest(PresetTexts.Next);
                if (store != null) store.RestoreParameters();
                ApplyBlinkForTest(host.CurrentModel);
                clock.Now += 0.05f;
                finalApply.OnLateUpdate();

                var saved = applyAfter
                    ? panel.ClickPresetWizardButtonForTest(PresetTexts.SaveAndApply)
                    : panel.ClickPresetWizardButtonForTest(PresetTexts.SaveOnly);
                Check(report, tag + ".editSave", "True|True|True|False",
                    (exprOff + "|" + exprOn + "|" + saved + "|" + panel.PresetWizardOpenForTest).ToString());
                if (applyAfter)
                {
                    var newActive = runner.IsActive && runner.ActivePresetId == presetId
                        && !runner.IsIdleApplied && expressions.IsManualSelected(newExpr)
                        && motion.CurrentAction == action;
                    Check(report, tag + ".saveApplyActive", "True", newActive.ToString());
                }

                SettleIdleRegression(finalApply, panel, clock, host.CurrentModel);
                if (applyAfter)
                {
                    var newSettledActive = runner.IsActive && runner.ActivePresetId == presetId
                        && !runner.IsIdleApplied && expressions.IsManualSelected(newExpr)
                        && !expressions.IsManualSelected(oldExpr)
                        && motion.CurrentAction == action;
                    Check(report, tag + ".saveApplySettled", "True", newSettledActive.ToString());
                }
                else
                {
                    CheckIdleRegressionClean(report, tag + ".afterSave", runner, expressions, motion,
                        idleActionName, baseline, host.CurrentModel, settingsPath, presetId,
                        newExpr, oldExpr, action, true);
                }

                OpenPresetGroupForTest(panel);
                PresetLogs.Clear();
                if (panel.GetSwitch("自动模式")) panel.ToggleSwitch("自动模式");
                SettleIdleRegression(finalApply, panel, clock, host.CurrentModel);
                var autoModeLog = PresetLogs.Any(l =>
                    l.StartsWith("CI_PRESET end id=" + presetId + " ", StringComparison.Ordinal)
                    && l.Contains("reason=autoMode"));
                if (!applyAfter)
                {
                    autoModeLog = true;
                }
                Check(report, tag + ".autoModeOff", "True|True|True",
                    ((!settings.autoMode) + "|" + autoModeLog + "|"
                        + (!runner.IsActive && !runner.IsIdleApplied)).ToString());
                CheckIdleRegressionClean(report, tag + ".afterAutoModeOff", runner, expressions, motion,
                    idleActionName, baseline, host.CurrentModel, settingsPath, presetId,
                    newExpr, oldExpr, action, true);

                OpenPresetGroupForTest(panel);
                if (panel.GetSwitch("待机动作")) panel.ToggleSwitch("待机动作");
                SettleIdleRegression(finalApply, panel, clock, host.CurrentModel);
                Check(report, tag + ".idleActionsOff", "True|True|True",
                    ((!settings.idleActionsEnabled) + "|" + (!runner.IsActive) + "|"
                        + (!runner.IsIdleApplied)).ToString());
                CheckIdleRegressionClean(report, tag + ".afterIdleActionsOff", runner, expressions, motion,
                    idleActionName, baseline, host.CurrentModel, settingsPath, presetId,
                    newExpr, oldExpr, action, true);

                OpenPresetGroupForTest(panel);
                PresetLogs.Clear();
                var deleteClick = panel.ClickPresetRowActionForTest(presetId, PresetTexts.RowDelete);
                var deleteConfirm = panel.ClickPresetDeleteConfirmForTest(true);
                var immediateClean = !runner.IsActive && !runner.IsEnding
                    && !runner.IsPreviewSessionActive && expressions.ManualNames.Count == 0
                    && motion.CurrentAction == idleActionName;
                var deleteLog = PresetLogs.Any(l =>
                    l.StartsWith("CI_PRESET_UI delete id=" + presetId, StringComparison.Ordinal));
                SettleIdleRegression(finalApply, panel, clock, host.CurrentModel);
                Check(report, tag + ".deleteImmediate", "True|True|True|True|True",
                    (deleteClick + "|" + deleteConfirm + "|" + immediateClean + "|"
                        + deleteLog + "|"
                        + SettingsStore.Current.customPresets.All(p => p == null || p.id != presetId))
                        .ToString());
                CheckIdleRegressionClean(report, tag + ".afterDelete", runner, expressions, motion,
                    idleActionName, baseline, host.CurrentModel, settingsPath, presetId,
                    newExpr, oldExpr, action, false);
            }

            // 2) 待机预设 active 时删除（ActivePresetId 即使不匹配也必须 EndImmediate("delete") 恢复）
            settings.autoMode = true;
            settings.idleActionsEnabled = true;
            ResetIdleRegressionBlankState(expressions, motion, finalApply, clock);
            settings.manualExpressions = new List<string>();
            settings.manualMotion = string.Empty;
            settings.customPresets.Add(new CustomPreset
            {
                id = "p_reg_auto_mode",
                name = "删除不匹配",
                modelId = modelId,
                idleEnabled = true,
                expressionNames = new List<string> { oldExpr },
                motionName = action,
                duration = 30f,
                fade = 0.25f,
                createdAt = 1765800400500L,
                @params = new List<CustomPresetParam>()
            });
            SettingsStore.Save();
            panel.RebuildLayout();
            OpenPresetGroupForTest(panel);
            finalApply.OnLateUpdate();
            var baselineDeleteMismatch = SnapshotModelParamsForTest(host.CurrentModel);
            TriggerIdlePresetFromClosedPanel(idleActions, panel, finalApply, clock);
            var mismatchWasActive = runner.IsActive && runner.IsIdleApplied
                && runner.ActivePresetId == "p_reg_auto_mode";
            if (store != null) store.SaveParameters();
            panel.Open();
            panel.SelectGroup(PresetTexts.GroupName);
            InvokePrivate(panel, "Update");
            var activeField = typeof(PetPresetRunner).GetField("_activePresetId",
                BindingFlags.Instance | BindingFlags.NonPublic);
            if (activeField != null) activeField.SetValue(runner, "mismatch-id");
            PresetLogs.Clear();
            var mismatchDeleteClick = panel.ClickPresetRowActionForTest("p_reg_auto_mode", PresetTexts.RowDelete);
            var mismatchDeleteConfirm = panel.ClickPresetDeleteConfirmForTest(true);
            var mismatchImmediate = !runner.IsActive && !runner.IsEnding
                && !runner.IsPreviewSessionActive && expressions.ManualNames.Count == 0
                && motion.CurrentAction == idleActionName;
            if (store != null) store.RestoreParameters();
            ApplyBlinkForTest(host.CurrentModel);
            SettleIdleRegression(finalApply, panel, clock, host.CurrentModel);
            Check(report, "p111reg.deleteActiveImmediate", "True|True|True|True|True|True",
                (mismatchWasActive + "|" + mismatchDeleteClick + "|" + mismatchDeleteConfirm + "|"
                    + mismatchImmediate + "|"
                    + PresetLogs.Any(l => l.StartsWith("CI_PRESET end id=")
                        && l.Contains("reason=delete")) + "|"
                    + SettingsStore.Current.customPresets.All(p => p == null
                        || p.id != "p_reg_auto_mode")).ToString());
            CheckIdleRegressionClean(report, "p111reg.deleteActiveImmediateClean", runner,
                expressions, motion, idleActionName, baselineDeleteMismatch, host.CurrentModel,
                settingsPath, "p_reg_auto_mode", newExpr, oldExpr, action, false);

            // 3) 待机预设 active（表情+动作）→ 关闭待机动作开关：同一结束恢复清理路径
            settings.autoMode = true;
            settings.idleActionsEnabled = true;
            ResetIdleRegressionBlankState(expressions, motion, finalApply, clock);
            settings.manualExpressions = new List<string>();
            settings.manualMotion = string.Empty;
            settings.customPresets.Add(new CustomPreset
            {
                id = "p_reg_idle_actions",
                name = "待机关待机动作",
                modelId = modelId,
                idleEnabled = true,
                expressionNames = new List<string> { oldExpr },
                motionName = action,
                duration = 30f,
                fade = 0.25f,
                createdAt = 1765800401000L,
                @params = new List<CustomPresetParam>()
            });
            SettingsStore.Save();
            panel.RebuildLayout();
            OpenPresetGroupForTest(panel);
            finalApply.OnLateUpdate();
            var baselineIdleSwitch = SnapshotModelParamsForTest(host.CurrentModel);
            TriggerIdlePresetFromClosedPanel(idleActions, panel, finalApply, clock);
            var idleSwitchActive = runner.IsActive && runner.IsIdleApplied
                && runner.ActivePresetId == "p_reg_idle_actions";
            if (store != null) store.SaveParameters();
            panel.Open();
            PresetLogs.Clear();
            if (panel.GetSwitch("待机动作")) panel.ToggleSwitch("待机动作");
            if (store != null) store.RestoreParameters();
            ApplyBlinkForTest(host.CurrentModel);
            SettleIdleRegression(finalApply, panel, clock, host.CurrentModel);
            Check(report, "p111reg.idleActionsOffActive", "True|True|True",
                (idleSwitchActive + "|" + (!runner.IsActive) + "|"
                    + PresetLogs.Any(l => l.StartsWith("CI_PRESET end id=p_reg_idle_actions ")
                        && l.Contains("reason=idleActions"))).ToString());
            CheckIdleRegressionClean(report, "p111reg.idleActionsOffActiveClean", runner,
                expressions, motion, idleActionName, baselineIdleSwitch, host.CurrentModel,
                settingsPath, "p_reg_idle_actions", oldExpr, string.Empty, action, true);
            settings.customPresets.RemoveAll(p => p != null && p.id == "p_reg_idle_actions");
            SettingsStore.Save();

            // 3) PetIdleActions.Update 自愈：settings 已关闭但 runner 仍 idle-applied active/ending
            foreach (var viaAutoMode in new[] { true, false })
            {
                var tag = viaAutoMode ? "p111reg.selfHealAutoMode" : "p111reg.selfHealIdleActions";
                var presetId = viaAutoMode ? "p_reg_selfheal_auto" : "p_reg_selfheal_idle";
                settings.autoMode = true;
                settings.idleActionsEnabled = true;
                ResetIdleRegressionBlankState(expressions, motion, finalApply, clock);
                settings.manualExpressions = new List<string>();
                settings.manualMotion = string.Empty;
                settings.customPresets.Add(new CustomPreset
                {
                    id = presetId,
                    name = "自愈测试",
                    modelId = modelId,
                    idleEnabled = true,
                    expressionNames = new List<string> { oldExpr },
                    motionName = action,
                    duration = viaAutoMode ? 2f : 30f,
                    fade = 0.25f,
                    createdAt = 1765800402000L,
                    @params = new List<CustomPresetParam>
                    {
                        new CustomPresetParam { id = "ParamMouthForm", value = 0.45f }
                    }
                });
                SettingsStore.Save();
                panel.RebuildLayout();
                OpenPresetGroupForTest(panel);
                finalApply.OnLateUpdate();
                var baselineHeal = SnapshotModelParamsForTest(host.CurrentModel);
                TriggerIdlePresetFromClosedPanel(idleActions, panel, finalApply, clock);
                if (viaAutoMode)
                {
                    clock.Now += 3.0f;
                    finalApply.OnLateUpdate();
                }

                var wasActive = runner.IsActive && runner.IsIdleApplied;
                if (viaAutoMode) settings.autoMode = false;
                else settings.idleActionsEnabled = false;
                PresetLogs.Clear();
                InvokePrivate(idleActions, "Update");
                var healedLog = PresetLogs.Any(l => l.StartsWith("CI_PRESET end id=" + presetId + " ")
                    && l.Contains("reason=idleDisabled"));
                var healedClean = !runner.IsActive && !runner.IsIdleApplied
                    && PresetLogs.Any(l => l.StartsWith("CI_PRESET end id=" + presetId + " "));
                SettleIdleRegression(finalApply, panel, clock, host.CurrentModel);
                Check(report, tag + ".selfHeal", "True|True|True|True",
                    (wasActive + "|" + healedLog + "|" + healedClean + "|"
                        + (PresetLogs.Any(l => l.StartsWith("CI_PRESET end id=" + presetId + " ")
                            && l.Contains("reason=idleDisabled")))).ToString());
                CheckIdleRegressionClean(report, tag + ".clean", runner, expressions, motion,
                    idleActionName, baselineHeal, host.CurrentModel, settingsPath, presetId,
                    oldExpr, string.Empty, action, true);
                settings.customPresets.RemoveAll(p => p != null && p.id == presetId);
                settings.autoMode = true;
                settings.idleActionsEnabled = true;
                SettingsStore.Save();
            }

            // 4) SettingsPanel.Blocking 打开时待机预设不触发；关闭面板后可触发
            ResetIdleRegressionBlankState(expressions, motion, finalApply, clock);
            settings.autoMode = true;
            settings.idleActionsEnabled = true;
            settings.manualExpressions = new List<string>();
            settings.manualMotion = string.Empty;
            settings.customPresets.Add(new CustomPreset
            {
                id = "p_reg_blocking",
                name = "设置打开不触发",
                modelId = modelId,
                idleEnabled = true,
                expressionNames = new List<string> { oldExpr },
                motionName = action,
                duration = 30f,
                fade = 0.25f,
                createdAt = 1765800403000L,
                @params = new List<CustomPresetParam>()
            });
            SettingsStore.Save();
            panel.RebuildLayout();
            OpenPresetGroupForTest(panel);
            finalApply.OnLateUpdate();
            var baselineBlocking = SnapshotModelParamsForTest(host.CurrentModel);
            PresetLogs.Clear();
            idleActions.SetIdlePresetRollForTest(() => 0f);
            idleActions.RequestNextActionForTest();
            clock.Now += 0.1f;
            InvokePrivate(idleActions, "Update");
            var blockingSkipped = SettingsPanel.Blocking && !runner.IsActive
                && !runner.IsIdleApplied && !idleActions.LastAction.StartsWith("预设:");
            InvokePrivate(idleActions, "StopCurrent");
            panel.Close();
            idleActions.RequestNextActionForTest();
            clock.Now += 0.1f;
            InvokePrivate(idleActions, "Update");
            clock.Now += 0.3f;
            finalApply.OnLateUpdate();
            var blockingResumed = runner.IsActive && runner.IsIdleApplied
                && runner.ActivePresetId == "p_reg_blocking";
            Check(report, "p111reg.blockingSkipsIdlePreset", "True|True",
                (blockingSkipped + "|" + blockingResumed).ToString());
            OpenPresetGroupForTest(panel);
            if (panel.GetSwitch("自动模式")) panel.ToggleSwitch("自动模式");
            SettleIdleRegression(finalApply, panel, clock, host.CurrentModel);
            CheckIdleRegressionClean(report, "p111reg.blockingClean", runner, expressions, motion,
                idleActionName, baselineBlocking, host.CurrentModel, settingsPath,
                "p_reg_blocking", oldExpr, string.Empty, action, true);

            idleActions.ClearIdlePresetRollForTest();
            idleActions.ClearClockForTest();
            InvokePrivate(idleActions, "StopCurrent");
            settings.customPresets.RemoveAll(p => p != null && ids.Contains(p.id));
            settings.autoMode = savedAutoMode;
            settings.idleActionsEnabled = savedIdleEnabled;
            settings.idleMotions = savedIdleMotions;
            settings.idleExpressions = savedIdleExpressions;
            settings.idleSmiles = savedIdleSmiles;
            settings.manualExpressions = savedManualExpressions;
            settings.manualMotion = savedManualMotion;
            settings.smileEnabled = savedSmileOn;
            settings.swayEnabled = savedSway;
            SettingsStore.Save();
            ResetIdleRegressionBlankState(expressions, motion, finalApply, clock);
            panel.RebuildLayout();
            OpenPresetGroupForTest(panel);
            InvokePrivate(panel, "Update");
        }

        private static void RunPreviewRegressionCases(TestReport report, SettingsPanel panel,
            ModelHost host, PetPresetRunner runner, ParamBridge bridge, PetExpressions expressions,
            PetIdleMotion motion, PetFinalApply finalApply, UiClock clock, string settingsPath)
        {
            if (host == null || host.CurrentModel == null || runner == null || bridge == null
                || expressions == null || motion == null || motion.ActionCount < 2)
            {
                Check(report, "p111b.setup", "True", "False");
                return;
            }

            var sleep = host.GetComponent<PetSleep>();
            if (sleep == null) sleep = host.gameObject.AddComponent<PetSleep>();
            InvokePrivate(sleep, "Awake");
            var settings = SettingsStore.Current;
            var savedAutoMode = settings.autoMode;
            var savedIdleEnabled = settings.idleActionsEnabled;
            var savedPresets = settings.customPresets;
            var savedIdleMotions = settings.idleMotions;
            var savedIdleExpressions = settings.idleExpressions;
            var savedIdleSmiles = settings.idleSmiles;
            var savedManualExpressions = settings.manualExpressions;
            var savedManualMotion = settings.manualMotion;
            var oldExpr = FindPresetExpressionName(expressions, "爱心眼", 1);
            var action = FindPresetActionName(motion, "举手", 1);
            var modelId = host.CurrentId ?? string.Empty;
            var idleActionName = motion.ActionCount > 0 ? motion.ActionNameAt(0) : "IDLE";
            if (string.IsNullOrEmpty(oldExpr) || string.IsNullOrEmpty(action))
            {
                Check(report, "p111b.setupFixtures", "True", "old=" + oldExpr + " action=" + action);
                return;
            }

            if (panel.IsOpen) panel.Close();
            runner.EndImmediate("p111b_setup");
            if (motion.RuntimeSampler != null) motion.RuntimeSampler.StopImmediate();
            motion.Play(0);
            expressions.ClearManualExpressions();
            sleep.ForceStage("awake");
            settings.customPresets = new List<CustomPreset>();
            settings.idleMotions = new List<string>();
            settings.idleExpressions = new List<string>();
            settings.idleSmiles = new List<string>();
            settings.manualExpressions = new List<string>();
            settings.manualMotion = string.Empty;
            settings.autoMode = true;
            settings.idleActionsEnabled = true;
            clock.Now += 0.5f;
            finalApply.OnLateUpdate();

            // B 根因回归：设置面板打开时唤醒计时也必须推进，否则外部模型一直停在 waking 跳过预设层
            sleep.ForceStage("dozing");
            panel.Open();
            SetField(sleep, "_wakeStart", Time.unscaledTime - 2.0f);
            InvokePrivate(sleep, "Update");
            var wakingCleared = !sleep.IsWaking && sleep.IsAwake;
            Check(report, "p111b.wakingClearsWhilePanelOpen", "True", wakingCleared.ToString());
            sleep.ForceStage("awake");

            // P1-11：待机预设 active 后进入新建向导，实时预览明显参数生效且关闭恢复进入前状态
            settings.customPresets.Add(new CustomPreset
            {
                id = "p111b_idle",
                name = "预览待机",
                modelId = modelId,
                idleEnabled = true,
                expressionNames = new List<string> { oldExpr },
                motionName = action,
                duration = 30f,
                fade = 0.25f,
                createdAt = 1765800500000L,
                @params = new List<CustomPresetParam>()
            });
            var idleActions = host.GetComponent<PetIdleActions>();
            if (idleActions == null) idleActions = host.gameObject.AddComponent<PetIdleActions>();
            InvokePrivate(idleActions, "Awake");
            idleActions.SetClockForTest(() => clock.Now);
            idleActions.SetIdlePresetRollForTest(() => 0f);
            TriggerIdlePresetFromClosedPanel(idleActions, panel, finalApply, clock);
            var idleActive = runner.IsActive && runner.IsIdleApplied
                && runner.ActivePresetId == "p111b_idle";
            panel.Open();
            panel.SelectGroup(PresetTexts.GroupName);
            InvokePrivate(panel, "Update");
            var openedNew = panel.ClickPresetEntryForTest(PresetTexts.NewPreset);
            var previewEnter = openedNew && runner.IsPreviewSessionActive && !runner.IsActive
                && !runner.IsIdleApplied && expressions.ManualNames.Count == 0
                && motion.CurrentAction == idleActionName;
            Check(report, "p111b.idleWizardPreviewEnter", "True|True",
                (idleActive + "|" + previewEnter).ToString());
            var stepOk = panel.ClickPresetWizardButtonForTest(PresetTexts.Next)
                && panel.PresetWizardStepForTest == 1;
            finalApply.OnLateUpdate();
            InvokePrivate(panel, "Update");
            var baseline = SnapshotModelParamsForTest(host.CurrentModel);
            var baseMouthOpen = baseline.ContainsKey("ParamMouthOpenY")
                ? baseline["ParamMouthOpenY"] : 0f;
            var baseEye = baseline.ContainsKey("ParamEyeLOpen")
                ? baseline["ParamEyeLOpen"] : bridge.Get("ParamEyeLOpen");
            var baseHead = baseline.ContainsKey("ParamAngleX")
                ? baseline["ParamAngleX"] : 0f;
            PresetLogs.Clear();
            var dragMouth = panel.TouchPresetWizardSliderDragForTest("ParamMouthOpenY", 300f, 0f);
            StepPreviewFrameForTest(finalApply, host);
            InvokePrivate(panel, "Update");
            var mouthPreview = bridge.Get("ParamMouthOpenY");
            var dragEye = panel.TouchPresetWizardSliderDragForTest("ParamEyeLOpen", -300f, 0f);
            StepPreviewFrameForTest(finalApply, host);
            InvokePrivate(panel, "Update");
            var eyePreview = bridge.Get("ParamEyeLOpen");
            var dragHead = panel.TouchPresetWizardSliderDragForTest("ParamAngleX", 300f, 0f);
            StepPreviewFrameForTest(finalApply, host);
            InvokePrivate(panel, "Update");
            var headPreview = bridge.Get("ParamAngleX");
            var previewTouched = PresetLogs.Any(l => l.StartsWith("CI_PRESET preview apply", StringComparison.Ordinal)
                && l.Contains("params=3"));
            Check(report, "p111b.livePreviewParams", "True|True|True|True|True|True|True|True",
                (stepOk + "|" + dragMouth + "|" + dragEye + "|" + dragHead + "|"
                    + (mouthPreview - baseMouthOpen > 0.2f) + "|"
                    + (Mathf.Abs(eyePreview - baseEye) > 0.1f) + "|"
                    + (Mathf.Abs(headPreview - baseHead) > 5f) + "|"
                    + previewTouched).ToString());

            var closeClick = panel.ClickPresetWizardButtonForTest("✕");
            var closeConfirm = closeClick && panel.ClickPresetDiscardConfirmForTest(true);
            clock.Now += 0.1f;
            StepPreviewFrameForTest(finalApply, host);
            InvokePrivate(panel, "Update");
            clock.Now += 1.4f;
            ApplyBlinkForTest(host.CurrentModel);
            StepPreviewFrameForTest(finalApply, host);
            InvokePrivate(panel, "Update");
            var mouthAfter = bridge.Get("ParamMouthOpenY");
            var eyeAfter = bridge.Get("ParamEyeLOpen");
            var headAfter = bridge.Get("ParamAngleX");
            var restoreOk = closeConfirm && !runner.IsPreviewSessionActive && !runner.IsActive
                && !runner.IsCleaningUp && expressions.ManualNames.Count == 0
                && motion.CurrentAction == idleActionName
                && Mathf.Abs(mouthAfter - baseMouthOpen) < 0.08f
                && Mathf.Abs(eyeAfter - baseEye) < 0.08f
                && Mathf.Abs(headAfter) < 10f;
            Check(report, "p111b.livePreviewCloseRestore", "True|True|True|True|True|True",
                (restoreOk + "|" + closeConfirm + "|" + (!runner.IsPreviewSessionActive) + "|"
                    + (expressions.ManualNames.Count == 0) + "|"
                    + (Mathf.Abs(mouthAfter - baseMouthOpen) < 0.08f) + "|"
                    + (Mathf.Abs(eyeAfter - baseEye) < 0.08f)).ToString());

            idleActions.ClearIdlePresetRollForTest();
            idleActions.ClearClockForTest();
            InvokePrivate(idleActions, "StopCurrent");
            runner.EndImmediate("p111b_cleanup");
            if (panel.IsOpen) panel.Close();
            if (motion.RuntimeSampler != null) motion.RuntimeSampler.StopImmediate();
            motion.Play(0);
            expressions.ClearManualExpressions();
            sleep.ForceStage("awake");
            settings.customPresets = savedPresets;
            settings.idleMotions = savedIdleMotions;
            settings.idleExpressions = savedIdleExpressions;
            settings.idleSmiles = savedIdleSmiles;
            settings.autoMode = savedAutoMode;
            settings.idleActionsEnabled = savedIdleEnabled;
            settings.manualExpressions = savedManualExpressions;
            settings.manualMotion = savedManualMotion;
            SettingsStore.Save();
            ResetIdleRegressionBlankState(expressions, motion, finalApply, clock);
            panel.Open();
            panel.SelectGroup(PresetTexts.GroupName);
            panel.RebuildLayout();
            InvokePrivate(panel, "Update");
        }

        private static void StepPreviewFrameForTest(PetFinalApply finalApply, ModelHost host)
        {
            finalApply.OnLateUpdate();
            if (host != null && host.IsExternalLoaded)
            {
                finalApply.ApplyExternalLateFrame();
            }
        }

        private static void SetField(object target, string name, object value)
        {
            if (target == null) return;
            var info = target.GetType().GetField(name,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (info != null) info.SetValue(target, value);
        }

        private static void ApplyBlinkForTest(CubismModel model)
        {
            var blink = model != null ? model.GetComponent<CubismEyeBlinkController>() : null;
            if (blink == null) return;
            blink.Refresh();
            blink.OnLateUpdate();
        }

        private static void StepActiveMotionForTest(ParamBridge bridge, PetIdleMotion motion, float dt)
        {
            var sampler = motion != null ? motion.RuntimeSampler : null;
            if (sampler == null || bridge == null) return;
            sampler.Step(dt,
                id =>
                {
                    var parameter = bridge.Find(id);
                    return parameter != null ? (float?)parameter.Value : null;
                },
                (id, value) =>
                {
                    var parameter = bridge.Find(id);
                    if (parameter != null) bridge.SetRaw(parameter, value);
                });
        }

        private static void RunReleaseEmptyCase(TestReport report, string workDir)
        {
            var path = Path.Combine(workDir, "release-settings.json");
            SettingsStore.SetFilePathForTest(path);
            SettingsStore.ResetToDefaults();
            EditorSceneManager.OpenScene(ReleasePortraitScene, OpenSceneMode.Single);
            var panel = UnityEngine.Object.FindObjectOfType<SettingsPanel>();
            if (panel == null)
            {
                AddCase(report, "release.panel", "True", "False", false);
                return;
            }

            InvokePrivate(panel, "Awake");
            InvokePrivate(panel, "Start");
            panel.Open();
            panel.SelectGroup(PresetTexts.GroupName);
            var rows = panel.PresetGroupRowTextsForTest();
            Check(report, "release.presetGroup", "True", panel.PresetGroupExistsForTest.ToString());
            Check(report, "release.presetGate",
                "True|False",
                rows.Any(t => t.Contains("请先导入皮套")) + "|"
                + rows.Any(t => t.Contains(PresetTexts.FromCurrentSave)
                    || t.Contains(PresetTexts.NewPreset) || t.Contains(PresetTexts.EmptyTitle)));
            Check(report, "release.presetWizardNotOpen", "False",
                panel.PresetWizardOpenForTest.ToString());
        }

        private static void RunSmileSwitchRegressionCases(TestReport report, SettingsPanel panel,
            ModelHost host, ParamBridge bridge, PetExpressions expressions, PetIdleMotion motion,
            PetFinalApply finalApply, PetIdleActions idleActions, UiClock clock, string settingsPath)
        {
            if (panel == null || bridge == null || expressions == null || idleActions == null)
            {
                Check(report, "smile.regression.setup", false,
                    "panel=" + (panel != null) + " bridge=" + (bridge != null)
                    + " expressions=" + (expressions != null) + " idleActions=" + (idleActions != null));
                return;
            }

            var settings = SettingsStore.Current;
            var savedEnabled = settings.smileEnabled;
            var savedUserDisabled = settings.idleSmileUserDisabled;
            var savedMouth = settings.smileMouth;
            var savedEyes = settings.smileEyes;
            var savedBrow = settings.smileBrow;
            var savedIdleSmiles = settings.idleSmiles;
            var savedAutoMode = settings.autoMode;
            var savedIdleActionsEnabled = settings.idleActionsEnabled;
            var savedManualExpr = new List<string>(settings.manualExpressions ?? new List<string>());
            var savedManualMotion = settings.manualMotion ?? string.Empty;
            var savedPresetIndex = GetField(panel, "_smilePresetIndex");
            var wasIdleActionsEnabled = idleActions.enabled;
            try
            {
                InvokePrivate(idleActions, "Awake");
                idleActions.SetClockForTest(() => clock.Now);
                SetField(idleActions, "_nextAt", clock.Now + 1000f);
                settings.idleSmiles = new List<string> { "尬笑" };
                settings.idleSmileUserDisabled = false;
                settings.autoMode = true;
                settings.idleActionsEnabled = true;
                settings.manualExpressions = new List<string>();
                settings.manualMotion = string.Empty;
                expressions.ClearManualExpressions();
                motion.Play(0);
                if (motion.RuntimeSampler != null) motion.RuntimeSampler.StopImmediate();
                if (PetSleep.Instance != null) PetSleep.Instance.ForceStage("awake");
                panel.SelectGroup("表情控制");
                InvokePrivate(panel, "Update");

                // 1) 待机笑容触发（prevOn=true）→ 用户关“笑容”开关 → >3.2s 不复开，参数清干净
                settings.smileEnabled = true;
                settings.smileMouth = -0.7f;
                settings.smileEyes = 0.2f;
                settings.smileBrow = 0.1f;
                expressions.ConfigureSmile(true, settings.smileMouth, settings.smileEyes, settings.smileBrow);
                SetField(idleActions, "_nextAt", clock.Now + 1000f);
                var played = idleActions.TriggerSmileFromPoolForTest();
                var playedLine = idleActions.LastAction;
                panel.ToggleSwitch("笑容");
                var offNow = !settings.smileEnabled && !expressions.SmileOn && !panel.GetSwitch("笑容");
                clock.Now += 3.5f;
                InvokePrivate(idleActions, "Update");
                var stillOff = !settings.smileEnabled && !expressions.SmileOn && !panel.GetSwitch("笑容");
                var paramsClean = Mathf.Abs(bridge.Get("ParamMouthForm")) < 0.01f
                    && Mathf.Abs(bridge.Get("MouthSmile_L")) < 0.01f
                    && Mathf.Abs(bridge.Get("MouthSmile_R")) < 0.01f
                    && Mathf.Abs(bridge.Get("EyeSmile")) < 0.01f
                    && Mathf.Abs(bridge.Get("ParamBrowLY")) < 0.01f
                    && Mathf.Abs(bridge.Get("ParamBrowRY")) < 0.01f
                    && Mathf.Abs(bridge.Get("ParamBrowLAngle")) < 0.01f
                    && Mathf.Abs(bridge.Get("ParamBrowRAngle")) < 0.01f
                    && Mathf.Abs(bridge.Get("ParamEyeLOpen") - 1f) < 0.01f
                    && Mathf.Abs(bridge.Get("ParamEyeROpen") - 1f) < 0.01f;
                Check(report, "smile.switchOffAfterIdle",
                    "True|True|True|True|True|True|True",
                    (played + "|" + playedLine.StartsWith("笑容:尬笑") + "|" + offNow + "|"
                        + stillOff + "|" + paramsClean + "|" + (!settings.smileEnabled) + "|"
                        + (!expressions.SmileOn)));

                // 2) 用户改嘴角滑杆：不被待机笑容 3.2s 恢复覆盖
                settings.smileEnabled = true;
                settings.smileMouth = -0.6f;
                settings.smileEyes = 0.1f;
                settings.smileBrow = 0.2f;
                expressions.ConfigureSmile(true, settings.smileMouth, settings.smileEyes, settings.smileBrow);
                SetField(idleActions, "_nextAt", clock.Now + 1000f);
                idleActions.TriggerSmileFromPoolForTest();
                var mouthSlider = FindSliderRow(panel, "嘴角");
                if (mouthSlider != null)
                {
                    mouthSlider.value = -30f;
                }

                clock.Now += 3.5f;
                InvokePrivate(idleActions, "Update");
                if (finalApply != null) finalApply.OnLateUpdate();
                var mouthParam = bridge.Find("ParamMouthForm");
                var expectedMouth = mouthParam != null
                    ? Mathf.Lerp(mouthParam.DefaultValue, mouthParam.MinimumValue, 0.3f)
                    : 0f;
                var sliderKept = mouthSlider != null
                    && Mathf.Abs(settings.smileMouth + 0.3f) < 0.01f
                    && settings.smileEnabled && expressions.SmileOn
                    && Mathf.Abs(bridge.Get("ParamMouthForm") - expectedMouth) < 0.05f;
                Check(report, "smile.sliderNotOverwrittenByIdle", sliderKept,
                    "mouth=" + settings.smileMouth.ToString("F2")
                    + " param=" + bridge.Get("ParamMouthForm").ToString("F2")
                    + " expect=" + expectedMouth.ToString("F2"));

                // 3) “尬笑”是笑容预设，不是 exp3 表情 chip；表情 chip 不受待机笑容恢复影响
                var gaxiaIsPreset = System.Array.IndexOf(SmilePresets.Names, "尬笑") >= 0;
                var chipNames = new List<string>();
                for (var i = 0; i < expressions.Count; i++) chipNames.Add(expressions.NameAt(i));
                var gaxiaIsChip = chipNames.Contains("尬笑");
                expressions.ClearManualExpressions();
                expressions.ClearSmile();
                settings.smileEnabled = false;
                settings.smileMouth = 0f;
                settings.smileEyes = 0f;
                settings.smileBrow = 0f;
                var chipSelectedOk = true;
                if (expressions.Count > 0)
                {
                    var chip = chipNames[0];
                    expressions.Play(chip);
                    var selected = expressions.SelectedName;
                    settings.smileEnabled = true;
                    settings.smileMouth = -0.5f;
                    settings.smileEyes = 0.1f;
                    settings.smileBrow = 0.2f;
                    expressions.ConfigureSmile(true, settings.smileMouth, settings.smileEyes, settings.smileBrow);
                    SetField(idleActions, "_nextAt", clock.Now + 1000f);
                    idleActions.TriggerSmileFromPoolForTest();
                    clock.Now += 3.5f;
                    InvokePrivate(idleActions, "Update");
                    chipSelectedOk = expressions.SelectedName == selected && !string.IsNullOrEmpty(selected);
                    expressions.ClearExpression();
                }

                Check(report, "smile.gaxiaIsPresetNotChip", "True|True|True|True",
                    (gaxiaIsPreset + "|" + (!gaxiaIsChip) + "|" + chipSelectedOk + "|"
                        + (SmilePresets.TryGet("尬笑", out _, out _, out _)).ToString()));

                // 4) P1-1：默认 suppression=false 仍允许待机笑容；主动关开关后抑制待机笑容并持久化
                expressions.ClearExpression();
                expressions.ClearSmile();
                settings.smileEnabled = false;
                settings.idleSmileUserDisabled = false;
                settings.smileMouth = 0.2f;
                settings.smileEyes = 0f;
                settings.smileBrow = -0.45f;
                SetField(idleActions, "_nextAt", clock.Now + 1000f);
                var allowedByDefault = idleActions.TriggerSmileFromPoolForTest();
                var defaultAllowedOk = allowedByDefault
                    && idleActions.LastAction.StartsWith("笑容:尬笑")
                    && settings.smileEnabled && expressions.SmileOn;
                panel.ToggleSwitch("笑容");
                var offSuppressed = settings.idleSmileUserDisabled
                    && !settings.smileEnabled && !expressions.SmileOn && !panel.GetSwitch("笑容");
                var directSuppressed = !idleActions.TriggerSmileFromPoolForTest();
                clock.Now += 20f;
                SetField(idleActions, "_nextAt", clock.Now - 1f);
                InvokePrivate(idleActions, "Update");
                var stableAfterLongOff = settings.idleSmileUserDisabled
                    && !settings.smileEnabled && !expressions.SmileOn && !panel.GetSwitch("笑容")
                    && !idleActions.LastAction.StartsWith("笑容:")
                    && Mathf.Abs(bridge.Get("ParamMouthForm")) < 0.01f
                    && Mathf.Abs(bridge.Get("MouthSmile_L")) < 0.01f
                    && Mathf.Abs(bridge.Get("MouthSmile_R")) < 0.01f
                    && Mathf.Abs(bridge.Get("EyeSmile")) < 0.01f
                    && Mathf.Abs(bridge.Get("ParamBrowLY")) < 0.01f
                    && Mathf.Abs(bridge.Get("ParamBrowRY")) < 0.01f;
                SettingsStore.Save();
                var disk = SettingsStore.LoadFrom(settingsPath);
                var persistedOff = disk != null && disk.idleSmileUserDisabled
                    && !disk.smileEnabled;
                Check(report, "smile.userOffSuppressesIdle",
                    "True|True|True|True|True|True",
                    (defaultAllowedOk + "|" + offSuppressed + "|" + directSuppressed + "|"
                        + stableAfterLongOff + "|" + persistedOff + "|"
                        + settings.idleSmileUserDisabled).ToString());

                panel.ToggleSwitch("笑容");
                var reenabledOk = !settings.idleSmileUserDisabled && settings.smileEnabled
                    && expressions.SmileOn;
                SetField(idleActions, "_nextAt", clock.Now + 1000f);
                var allowedAgain = idleActions.TriggerSmileFromPoolForTest();
                var allowedAgainOk = allowedAgain && idleActions.LastAction.StartsWith("笑容:尬笑");
                panel.ToggleSwitch("笑容");
                var presetClicked = panel.ClickSmilePreset("甜笑");
                var presetClearsSuppress = !settings.idleSmileUserDisabled
                    && settings.smileEnabled && expressions.SmileOn;
                panel.ToggleSwitch("笑容");
                var smileSlider = FindSliderRow(panel, "嘴角");
                if (smileSlider != null) smileSlider.value = -20f;
                var sliderClearsSuppress = !settings.idleSmileUserDisabled
                    && settings.smileEnabled && expressions.SmileOn;
                Check(report, "smile.userEditResumesIdle",
                    "True|True|True|True|True",
                    (reenabledOk + "|" + allowedAgainOk + "|" + presetClicked + "|"
                        + presetClearsSuppress + "|" + sliderClearsSuppress).ToString());
            }
            finally
            {
                InvokePrivate(idleActions, "StopCurrent");
                idleActions.ClearClockForTest();
                if (idleActions.enabled != wasIdleActionsEnabled) idleActions.enabled = wasIdleActionsEnabled;
                settings.idleSmiles = savedIdleSmiles;
                settings.autoMode = savedAutoMode;
                settings.idleActionsEnabled = savedIdleActionsEnabled;
                settings.manualExpressions = savedManualExpr;
                settings.manualMotion = savedManualMotion;
                settings.smileEnabled = savedEnabled;
                settings.idleSmileUserDisabled = savedUserDisabled;
                settings.smileMouth = savedMouth;
                settings.smileEyes = savedEyes;
                settings.smileBrow = savedBrow;
                expressions.ClearExpression();
                expressions.ConfigureSmile(savedEnabled, savedMouth, savedEyes, savedBrow);
                if (savedPresetIndex is int) SetField(panel, "_smilePresetIndex", savedPresetIndex);
                SettingsStore.Save();
                SetField(idleActions, "_nextAt", clock.Now + 1000f);
            }
        }

        private static Slider FindSliderRow(SettingsPanel panel, string label)
        {
            var rows = GetField(panel, "_rows") as System.Collections.IEnumerable;
            if (rows == null) return null;
            foreach (var row in rows)
            {
                if (row == null) continue;
                var labelValue = GetField(row, "Label") as string;
                if (labelValue != label) continue;
                return GetField(row, "Slider") as Slider;
            }

            return null;
        }

        private static void ClearSmileForEditorTest(PetExpressions expressions)
        {
            var settings = SettingsStore.Current;
            if (settings != null)
            {
                settings.smileEnabled = false;
                settings.smileMouth = 0f;
                settings.smileEyes = 0f;
                settings.smileBrow = 0f;
            }

            if (expressions != null)
            {
                expressions.ConfigureSmile(false, 0f, 0f, 0f);
            }
        }

        private static string SnapshotManualSettings()
        {
            var s = SettingsStore.Current;
            if (s == null) return "null";
            return s.autoMode + "|"
                + (s.manualExpressions != null ? string.Join("+", s.manualExpressions.ToArray()) : "null")
                + "|" + (s.manualMotion ?? string.Empty);
        }

        private static string SnapshotLiveSettingsForTest()
        {
            var s = SettingsStore.Current;
            if (s == null) return "null";
            var presets = s.customPresets == null
                ? "null"
                : string.Join(",", s.customPresets.Select(p => p != null
                    ? p.id + ":" + p.name
                    : "null").ToArray());
            return s.autoMode + "|"
                + (s.manualExpressions != null
                    ? string.Join("+", s.manualExpressions.ToArray())
                    : "null")
                + "|" + (s.manualMotion ?? string.Empty) + "|" + presets;
        }

        private static Dictionary<string, float> SnapshotParamsForTest(ParamBridge bridge)
        {
            var snapshot = new Dictionary<string, float>(StringComparer.Ordinal);
            for (var i = 0; i < CustomPresetCatalog.AllowedParamIds.Length; i++)
            {
                var id = CustomPresetCatalog.AllowedParamIds[i];
                if (bridge != null && bridge.Find(id) != null)
                {
                    snapshot[id] = bridge.Get(id);
                }
            }

            return snapshot;
        }

        private static float MaxParamDeltaForTest(Dictionary<string, float> before, ParamBridge bridge)
        {
            var max = 0f;
            if (before == null || bridge == null) return max;
            foreach (var pair in before)
            {
                if (bridge.Find(pair.Key) == null) continue;
                var delta = Mathf.Abs(bridge.Get(pair.Key) - pair.Value);
                if (delta > max) max = delta;
            }

            return max;
        }

        private static Dictionary<string, float> SnapshotModelParamsForTest(CubismModel model)
        {
            var snapshot = new Dictionary<string, float>(StringComparer.Ordinal);
            if (model == null) return snapshot;
            var parameters = model.Parameters;
            for (var i = 0; i < parameters.Length; i++)
            {
                var parameter = parameters[i];
                if (parameter != null && !string.IsNullOrEmpty(parameter.Id))
                {
                    snapshot[parameter.Id] = parameter.Value;
                }
            }

            return snapshot;
        }

        private static float MaxModelParamDeltaForTest(Dictionary<string, float> before, CubismModel model)
        {
            var max = 0f;
            if (before == null || model == null) return max;
            var parameters = model.Parameters;
            for (var i = 0; i < parameters.Length; i++)
            {
                var parameter = parameters[i];
                if (parameter == null || string.IsNullOrEmpty(parameter.Id)) continue;
                float old;
                if (!before.TryGetValue(parameter.Id, out old)) continue;
                var delta = Mathf.Abs(parameter.Value - old);
                if (delta > max) max = delta;
            }

            return max;
        }

        private static float MaxModelParamDeltaForIdsForTest(List<string> ids,
            Dictionary<string, float> before, CubismModel model)
        {
            var max = 0f;
            if (ids == null || before == null || model == null) return max;
            var parameters = model.Parameters;
            for (var i = 0; i < parameters.Length; i++)
            {
                var parameter = parameters[i];
                if (parameter == null || string.IsNullOrEmpty(parameter.Id)) continue;
                if (!ids.Contains(parameter.Id)) continue;
                float old;
                if (!before.TryGetValue(parameter.Id, out old)) continue;
                var delta = Mathf.Abs(parameter.Value - old);
                if (delta > max) max = delta;
            }

            return max;
        }

        private static string F2(float value)
        {
            return value.ToString("0.00");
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

        private static void Check(TestReport report, string name, string expected, string actual)
        {
            var pass = string.Equals(expected, actual, StringComparison.Ordinal);
            AddCase(report, name, expected, actual, pass);
        }

        private static void Check(TestReport report, string name, bool pass, string detail)
        {
            AddCase(report, name, "True", detail, pass);
        }

        private static void AddCase(TestReport report, string name, string expected, string actual, bool pass)
        {
            report.cases.Add(new TestCase { name = name, expected = expected, actual = actual, pass = pass });
        }
    }
}
