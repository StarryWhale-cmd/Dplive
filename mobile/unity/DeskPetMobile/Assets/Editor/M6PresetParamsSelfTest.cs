using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using DeskPet;
using DeskPet.Import;
using Live2D.Cubism.Core;
using Live2D.Cubism.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DeskPet.EditorTools
{
    /// <summary>M6 P1-6：TUNE_SPEC 目录/能力矩阵/最终覆盖层/优先级与基线保护自检。</summary>
    public static class M6PresetParamsSelfTest
    {
        private const string PrefabPath = "Assets/Live2D/Model/DaFeiYu/大肥鱼.prefab";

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

        private static readonly TestReport Report = new TestReport();
        private static ModelHost _host;
        private static PetPresetRunner _runner;
        private static ParamBridge _bridge;
        private static PetExpressions _expressions;
        private static PetIdleMotion _motion;
        private static PetSleep _sleep;
        private static PetFinalApply _finalApply;
        private static PetGaze _gaze;
        private static MouthSync _mouth;
        private static PetPokeFx _pokeFx;
        private static PetIdleActions _idleActions;
        private static float _now = 100f;

        public static void Run()
        {
            var outDir = Path.Combine(Application.dataPath, "..", "Logs", "ci");
            Directory.CreateDirectory(outDir);
            var workDir = Path.Combine(outDir, "m6-preset-params-tests");
            if (Directory.Exists(workDir)) Directory.Delete(workDir, true);
            Directory.CreateDirectory(workDir);
            Report.startedAt = DateTime.UtcNow.ToString("o");
            Report.workDir = workDir;
            Report.cases.Clear();

            SettingsStore.SetFilePathForTest(Path.Combine(workDir, "settings.json"));
            SettingsStore.ResetToDefaults();
            GameObject instance = null;
            try
            {
                RunDataCases(Report, workDir);
                var root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
                var dafeiyu = ResolvePackage("DESKPET_M5_DAFEIYU", Path.Combine(root,
                    "Logs", "ci", "m5-model", "dafeiyu", "DeepSeek免费公皮", "DeepSeek"));
                var weian = ResolvePackage("DESKPET_M5_WEIAN", Path.Combine(root,
                    "Logs", "ci", "m5-model", "weian", "薇薇安"));
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
                if (prefab == null || !Directory.Exists(dafeiyu) || !Directory.Exists(weian))
                {
                    AddCase(Report, "setup.fixtures", "prefab+dafeiyu+weian",
                        "prefab=" + (prefab != null) + " dafeiyu=" + Directory.Exists(dafeiyu)
                        + " weian=" + Directory.Exists(weian), false);
                }
                else
                {
                    EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                    instance = UnityEngine.Object.Instantiate(prefab);
                    RunRuntimeCases(Report, instance, dafeiyu, weian);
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
                PetFinalApply.StepObserverForTest = null;
                SettingsStore.ResetTestHooks();
                SettingsStore.ClearFilePathForTest();
                if (instance != null)
                {
                    var host = instance.GetComponent<ModelHost>();
                    if (host != null) host.DestroyLoadedModel();
                    UnityEngine.Object.DestroyImmediate(instance);
                }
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

            var jsonPath = Path.Combine(outDir, "m6-preset-params-selftest.json");
            File.WriteAllText(jsonPath, JsonUtility.ToJson(Report, true), new UTF8Encoding(false));
            Debug.Log("CI_M6PARAMS_SELFTEST json=" + jsonPath
                + " total=" + Report.cases.Count
                + " passed=" + Report.passed + " failed=" + Report.failed);
            if (Report.failed > 0)
            {
                foreach (var item in Report.cases)
                {
                    if (item.pass) continue;
                    Debug.LogError("CI_M6PARAMS_FAIL " + item.name
                        + " expected=" + item.expected + " actual=" + item.actual);
                }

                if (Application.isBatchMode) EditorApplication.Exit(2);
                return;
            }

            Debug.Log("CI_M6PARAMS_RESULT ok=True");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }

        private static void RunDataCases(TestReport report, string workDir)
        {
            var specs = CustomPresetCatalog.ParamSpecs;
            var common = CustomPresetCatalog.CommonParamIds;
            Check(report, "catalog.counts", "31|31|11|5|2",
                specs.Length + "|" + CustomPresetCatalog.AllowedParamIds.Length + "|"
                + common.Length + "|" + CustomPresetCatalog.GroupOrder.Length + "|"
                + CustomPresetCatalog.ExcludedDesktopParamIds.Length);
            var groupCounts = new Dictionary<string, int>();
            foreach (var spec in specs)
            {
                if (!groupCounts.ContainsKey(spec.Group)) groupCounts[spec.Group] = 0;
                groupCounts[spec.Group]++;
            }
            Check(report, "catalog.groupCounts", "7|5|8|8|3",
                groupCounts["眼睛"] + "|" + groupCounts["眉毛"] + "|" + groupCounts["嘴"]
                + "|" + groupCounts["眼睑/眼角"] + "|" + groupCounts["头"]);
            Check(report, "catalog.commonOrder",
                "ParamMouthOpenY+ParamMouthForm+ParamEyeLOpen+ParamEyeROpen+ParamEyeBallX"
                + "+ParamEyeBallY+ParamBrowLY+ParamBrowRY+ParamAngleX+ParamAngleY+ParamAngleZ",
                string.Join("+", common));
            var allCommonAllowed = common.All(CustomPresetCatalog.IsAllowedParamId)
                && common.Distinct().Count() == common.Length
                && specs.Where(s => s.IsCommon).Count() == common.Length;
            Check(report, "catalog.commonAllowed", "True", allCommonAllowed.ToString());
            Check(report, "catalog.excludedModelKeys", "False|False|True|True|True|False",
                CustomPresetCatalog.IsAllowedParamId("key7") + "|"
                + CustomPresetCatalog.IsAllowedParamId("key9") + "|"
                + CustomPresetCatalog.IsAllowedParamId("ParamMouthOpenY") + "|"
                + CustomPresetCatalog.IsAllowedParamId("ParamEyeBallX") + "|"
                + CustomPresetCatalog.IsAllowedParamId("BrowInnerUp") + "|"
                + CustomPresetCatalog.IsAllowedParamId("NotARealParameter"));
            var legacy = new[]
            {
                "ParamMouthForm", "ParamEyeLOpen", "ParamEyeROpen", "ParamBrowLY",
                "ParamBrowRY", "ParamBrowLAngle", "ParamBrowRAngle"
            };
            Check(report, "catalog.legacySevenKept", "True",
                legacy.All(CustomPresetCatalog.IsAllowedParamId).ToString());
            Check(report, "catalog.specLabelsAndGroups", "True",
                specs.All(s => !string.IsNullOrEmpty(s.Id) && !string.IsNullOrEmpty(s.Label)
                    && CustomPresetCatalog.GroupOrder.Contains(s.Group)).ToString());
            var advanced = CustomPresetCatalog.AdvancedParamIds;
            Check(report, "catalog.advanced", "True",
                (advanced.Length > 0
                    && advanced.Distinct().Count() == advanced.Length
                    && advanced.All(id => CustomPresetCatalog.IsAllowedParamId(id)
                        && !CustomPresetCatalog.IsCommonParam(id)
                        && CustomPresetCatalog.IsAdvancedParam(id))
                    && common.All(id => !CustomPresetCatalog.IsAdvancedParam(id))
                    && CustomPresetCatalog.IsCommonWarningParam("ParamMouthForm")
                    && !CustomPresetCatalog.IsAdvancedParam("ParamMouthForm")
                    && CustomPresetCatalog.IsVisualWarningParam("ParamMouthForm")
                    && !CustomPresetCatalog.IsVisualWarningParam("ParamEyeLOpen")
                    && specs.Where(s => !s.IsCommon && !CustomPresetCatalog.IsAdvancedParam(s.Id)).Count() == 4).ToString());

            var fullPreset = new CustomPreset
            {
                id = "p_full_tune",
                name = "全参数",
                modelId = "m",
                @params = specs.Select((s, i) => new CustomPresetParam
                {
                    id = s.Id,
                    value = 0.01f * (i + 1)
                }).ToList()
            };
            var bigfishResolved = CustomPresetCatalog.Resolve(fullPreset,
                new List<string>(), new List<string>(), CustomPresetCatalog.AllowedParamIds);
            Check(report, "resolve.bigfishAll", "31|0|True",
                bigfishResolved.Params.Count + "|" + bigfishResolved.MissingParams.Count
                + "|" + bigfishResolved.HasApplicable);
            var vivianIds = new[]
            {
                "ParamEyeLOpen", "ParamEyeROpen", "ParamEyeBallX", "ParamEyeBallY",
                "ParamBrowLY", "ParamBrowRY", "ParamBrowLAngle", "ParamBrowRAngle",
                "ParamMouthForm", "ParamMouthOpenY", "ParamAngleX", "ParamAngleY", "ParamAngleZ"
            };
            var vivianResolved = CustomPresetCatalog.Resolve(fullPreset,
                new List<string>(), new List<string>(), vivianIds);
            Check(report, "resolve.vivianPartial", "13|18|True",
                vivianResolved.Params.Count + "|" + vivianResolved.MissingParams.Count
                + "|" + vivianResolved.HasApplicable);
            Check(report, "resolve.vivianMissingSample", "True",
                (vivianResolved.MissingParams.Contains("LEyeSquint")
                    && vivianResolved.MissingParams.Contains("BrowInnerUp")
                    && vivianResolved.MissingParams.Contains("TongueOut")
                    && vivianResolved.MissingParams.Contains("ShockL")
                    && vivianResolved.MissingParams.Contains("ParamBrowLAngleSmoothing")).ToString());
            var missingOnly = new CustomPreset
            {
                id = "p_missing_tune",
                name = "缺参",
                modelId = "m",
                @params = new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "TongueOut", value = 0.5f }
                }
            };
            var missingResolved = CustomPresetCatalog.Resolve(missingOnly,
                new List<string>(), new List<string>(), vivianIds);
            Check(report, "resolve.missingOnly", "0|1|True|False",
                missingResolved.Params.Count + "|" + missingResolved.MissingParams.Count
                + "|" + missingResolved.ParamsSpecified + "|" + missingResolved.HasApplicable);

            var path = Path.Combine(workDir, "tune-roundtrip.json");
            var settings = new PetSettings();
            settings.customPresets.Add(new CustomPreset
            {
                id = "p_tune_roundtrip",
                name = "新参数",
                modelId = "m",
                duration = 10f,
                fade = 0.25f,
                @params = new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "ParamMouthOpenY", value = 0.6f },
                    new CustomPresetParam { id = "ParamEyeBallX", value = -0.4f },
                    new CustomPresetParam { id = "ParamAngleZ", value = 12f },
                    new CustomPresetParam { id = "key7", value = 1f },
                    new CustomPresetParam { id = "TongueOut", value = 0.3f }
                }
            });
            SettingsStore.SaveTo(settings, path);
            var loaded = SettingsStore.LoadFrom(path);
            var saved = loaded.customPresets.FirstOrDefault(p => p.id == "p_tune_roundtrip");
            Check(report, "data.oldAndNewRoundtrip", "4|0.60|-0.40|12.00|0.30",
                saved == null ? "null"
                    : saved.@params.Count + "|" + saved.@params.First(p => p.id == "ParamMouthOpenY").value.ToString("0.00")
                    + "|" + saved.@params.First(p => p.id == "ParamEyeBallX").value.ToString("0.00")
                    + "|" + saved.@params.First(p => p.id == "ParamAngleZ").value.ToString("0.00")
                    + "|" + saved.@params.First(p => p.id == "TongueOut").value.ToString("0.00"));
            Check(report, "data.modelKeyRejected", "False",
                (saved != null && saved.@params.Any(p => p.id == "key7")).ToString());
        }

        private static void RunRuntimeCases(TestReport report, GameObject instance, string dafeiyu, string weian)
        {
            EnsureComponents(instance);
            _host = instance.GetComponent<ModelHost>();
            if (_host == null) _host = instance.AddComponent<ModelHost>();
            _runner = instance.GetComponent<PetPresetRunner>();
            if (_runner == null) _runner = instance.AddComponent<PetPresetRunner>();
            _bridge = instance.GetComponent<ParamBridge>();
            _expressions = instance.GetComponent<PetExpressions>();
            _motion = instance.GetComponent<PetIdleMotion>();
            _sleep = instance.GetComponent<PetSleep>();
            _finalApply = instance.GetComponent<PetFinalApply>();
            _gaze = instance.GetComponent<PetGaze>();
            _mouth = instance.GetComponent<MouthSync>();
            _pokeFx = instance.GetComponent<PetPokeFx>();
            _idleActions = instance.GetComponent<PetIdleActions>();
            if (_idleActions == null) _idleActions = instance.AddComponent<PetIdleActions>();

            var settings = SettingsStore.Current;
            settings.autoMode = true;
            settings.manualExpressions = new List<string>();
            settings.manualMotion = string.Empty;
            settings.smileEnabled = false;
            settings.smileMouth = 0f;
            settings.smileEyes = 0f;
            settings.smileBrow = 0f;

            _host.CaptureBuiltInControllers();
            var dafeiyuModel3 = Directory.GetFiles(dafeiyu, "*.model3.json", SearchOption.AllDirectories).First();
            var weianModel3 = Directory.GetFiles(weian, "*.model3.json", SearchOption.AllDirectories).First();
            _now = 100f;
            _runner.SetClockForTest(() => _now);
            _expressions.SetClockForTest(() => _now);

            var loaded = _host.SwitchToForTest(dafeiyu, dafeiyuModel3, "p16-dafeiyu", "P16DaFeiYu");
            Check(report, "runtime.loadDafeiyu", "True", loaded.ToString());
            if (!loaded || _host.CurrentModel == null)
            {
                return;
            }

            var bigfishCap = Capability(report, "dafeiyu", _bridge, "p16-dafeiyu", 31);
            RunReadbackCases(report, "dafeiyu", _bridge, "p16-dafeiyu", true);
            RunPriorityCases(report, "dafeiyu", true);
            RunEyeMouthCompositeCases(report, "dafeiyu", true);
            RunIdleActionEaseCase(report);
            RunIdleAutoMotionHeadCase(report);
            RunSleepExpiryCases(report, "dafeiyu", true);
            RunSleepExpiryCases(report, "dafeiyuInternal", false);
            RunBaselineCases(report, "dafeiyu", true);
            RunFlashCases(report, "dafeiyu", true);
            RunStepOrderCases(report, "dafeiyu", true);
            RunWizardEntryGuardCases(report);
            RunEndCleanupCases(report);

            // 预设 active 时切模型：清 touched/baseline/cleanup，不向新模型写旧目标。
            PrepareCleanState();
            _bridge.TrySet("ParamMouthForm", 0.02f);
            _bridge.TrySet("ParamAngleX", 0f);
            var switchPreset = MakeParamPreset("p16-dafeiyu", "p_switch_new",
                new CustomPresetParam { id = "TongueOut", value = 0.7f },
                new CustomPresetParam { id = "ParamAngleX", value = 17f },
                new CustomPresetParam { id = "ParamEyeBallX", value = -0.45f });
            var switchApplied = _runner.Apply(switchPreset);
            Frame(true);
            var settingsBeforeSwitch = CaptureSettingsSnapshot();
            var switchWasActive = switchApplied && _runner.IsActive
                && Mathf.Abs(_bridge.Get("ParamAngleX") - 17f) < 0.6f;
            var switched = _host.SwitchToForTest(weian, weianModel3, "p16-weian", "P16Weian");
            var oldBaseGone = !_runner.TryGetPrePresetBase("TongueOut", out _);
            Frame(true);
            var switchCancelled = !_runner.IsActive && !_runner.HasPresetLayer
                && Mathf.Abs(_bridge.Get("ParamAngleX") - 17f) > 1f
                && settingsBeforeSwitch == CaptureSettingsSnapshot();
            Check(report, "runtime.switchCancelsNewParams", "True|True|True",
                switchWasActive + "|" + oldBaseGone + "|" + switchCancelled);
            Check(report, "runtime.switchVivian", "True|p16-weian",
                switched + "|" + _host.CurrentId);
            if (switched && _host.CurrentId == "p16-weian")
            {
                var vivCap = Capability(report, "vivian", _bridge, "p16-weian", 13);
                RunReadbackCases(report, "vivian", _bridge, "p16-weian", true);
                RunMissingNoWriteCase(report, "vivian", _bridge, "p16-weian");
                _host.SwitchToForTest(dafeiyu, dafeiyuModel3, "p16-dafeiyu", "P16DaFeiYu");
            }

            RunMissingFixtureCase(report, "Natori");
            RunQualityReloadCase(report, dafeiyu, dafeiyuModel3);
            _runner.ClearClockForTest();
            _expressions.ClearClockForTest();
        }

        private static string Capability(TestReport report, string tag, ParamBridge bridge,
            string modelId, int expectedCount)
        {
            var supported = new List<string>();
            var missing = new List<string>();
            foreach (var spec in CustomPresetCatalog.ParamSpecs)
            {
                if (bridge != null && bridge.Find(spec.Id) != null) supported.Add(spec.Id);
                else missing.Add(spec.Id);
            }
            Check(report, "capability." + tag, expectedCount + "|" + (31 - expectedCount),
                supported.Count + "|" + missing.Count);
            Debug.Log("CI_TUNE_CAP model=" + tag + " id=" + modelId
                + " supported=" + supported.Count + " missing=" + missing.Count
                + " list=" + string.Join(",", supported.ToArray()));
            var fullPreset = new CustomPreset
            {
                id = "p_cap_" + tag,
                name = "能力",
                modelId = modelId,
                @params = CustomPresetCatalog.ParamSpecs.Select(s => new CustomPresetParam
                {
                    id = s.Id,
                    value = 0f
                }).ToList()
            };
            var avail = new List<string>(supported);
            var resolved = CustomPresetCatalog.Resolve(fullPreset, new List<string>(),
                new List<string>(), avail);
            Check(report, "capability.resolve." + tag,
                supported.Count + "|" + missing.Count,
                resolved.Params.Count + "|" + resolved.MissingParams.Count);
            return string.Join(",", supported.ToArray());
        }

        private static void RunReadbackCases(TestReport report, string tag, ParamBridge bridge,
            string modelId, bool external)
        {
            PrepareCleanState();
            foreach (var spec in CustomPresetCatalog.ParamSpecs)
            {
                var parameter = bridge.Find(spec.Id);
                if (parameter == null) continue;
                var details = new List<string>();
                var ok = true;
                foreach (var ratio in new[] { -1f, 0f, 1f })
                {
                    if (_runner.HasPresetLayer) ClearRunner();
                    parameter.Value = parameter.DefaultValue;
                    var requested = CustomPresetCatalog.RatioToValue(ratio, parameter.MinimumValue,
                        parameter.DefaultValue, parameter.MaximumValue);
                    var preset = new CustomPreset
                    {
                        id = "p_rb_" + tag + "_" + spec.Id + "_" + ratio.ToString("0"),
                        name = "readback",
                        modelId = modelId,
                        duration = 30f,
                        fade = 0f,
                        @params = new List<CustomPresetParam>
                        {
                            new CustomPresetParam { id = spec.Id, value = requested }
                        }
                    };
                    var applied = _runner.Apply(preset);
                    Frame(external);
                    var immediate = bridge.Get(spec.Id);
                    Frame(external);
                    var next = bridge.Get(spec.Id);
                    for (var i = 0; i < 3; i++) Frame(external);
                    var later = bridge.Get(spec.Id);
                    var expected = Mathf.Clamp(requested, parameter.MinimumValue, parameter.MaximumValue);
                    var near = Mathf.Abs(immediate - expected) <= 0.003f
                        && Mathf.Abs(next - expected) <= 0.003f
                        && Mathf.Abs(later - expected) <= 0.003f;
                    if (!applied || !near) ok = false;
                    details.Add(ratio.ToString("0") + ":" + requested.ToString("0.000") + "/"
                        + immediate.ToString("0.000") + "/" + next.ToString("0.000") + "/"
                        + later.ToString("0.000") + (applied ? "" : "/applyFalse"));
                    _runner.End("readback");
                    parameter.Value = parameter.DefaultValue;
                }
                AddCase(report, "readback." + tag + "." + spec.Id, "min/default/max:imm/next/3-5", string.Join(";", details), ok);
                Debug.Log("CI_TUNE_READBACK model=" + tag + " id=" + spec.Id
                    + " owner=preset skip=none ok=" + ok + " " + string.Join(";", details));
            }
            ClearRunner();
            PrepareCleanState();
        }

        private static void RunMissingNoWriteCase(TestReport report, string tag, ParamBridge bridge, string modelId)
        {
            PrepareCleanState();
            var missing = bridge.Find("TongueOut");
            var validBefore = bridge.Get("ParamMouthForm");
            var presetOnlyMissing = new CustomPreset
            {
                id = "p_missing_only_" + tag,
                name = "缺参",
                modelId = modelId,
                duration = 30f,
                fade = 0f,
                @params = new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "TongueOut", value = 0.8f },
                    new CustomPresetParam { id = "ShockL", value = 0.6f }
                }
            };
            var rejected = !_runner.Apply(presetOnlyMissing) && !_runner.IsActive;
            var mixed = new CustomPreset
            {
                id = "p_missing_mixed_" + tag,
                name = "混合缺参",
                modelId = modelId,
                duration = 30f,
                fade = 0f,
                @params = new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "TongueOut", value = 0.8f },
                    new CustomPresetParam { id = "ParamMouthForm", value = 0.42f }
                }
            };
            var applied = _runner.Apply(mixed);
            Frame(!string.IsNullOrEmpty(modelId) && _host != null && _host.IsExternalLoaded);
            var mouth = bridge.Get("ParamMouthForm");
            Check(report, "missing.noWrite." + tag,
                "True|False|True|0.42",
                rejected + "|" + (missing != null) + "|" + applied + "|" + mouth.ToString("0.00"));
            _runner.End("missing");
            ClearRunner();
            bridge.TrySet("ParamMouthForm", validBefore);
        }

        private static void RunPriorityCases(TestReport report, string tag, bool external)
        {
            var modelId = _host.CurrentId;

            // 只 touched 参数被覆盖；未 touched 的口型/笑容/视线继续工作。
            PrepareCleanState();
            _mouth.Speak("你好呀", 1000f);
            var mouthPreset = MakeParamPreset(modelId, "p_mouth_untouched",
                new CustomPresetParam { id = "ParamMouthForm", value = 0.62f });
            _runner.Apply(mouthPreset);
            Frame(external);
            Check(report, "priority.mouthUntouchedStillMoves." + tag,
                "True|0.62",
                (Mathf.Abs(_bridge.Get("ParamMouthOpenY")) > 0.03f).ToString() + "|"
                + _bridge.Get("ParamMouthForm").ToString("0.00"));
            _mouth.Stop();
            _runner.End("mouth_untouched");
            ClearRunner();

            _mouth.Stop();
            var mouthOpenPreset = MakeParamPreset(modelId, "p_mouth_open",
                new CustomPresetParam { id = "ParamMouthOpenY", value = 0.85f });
            _runner.Apply(mouthOpenPreset);
            Frame(external);
            var mouthHeld = _bridge.Get("ParamMouthOpenY");
            var mouthOk = Mathf.Abs(mouthHeld - 0.85f) < 0.03f;
            _runner.End("mouth_open");
            _now += 0.05f;
            _finalApply.OnLateUpdate();
            if (external) _finalApply.ApplyExternalLateFrame();
            var mouthAfter = _bridge.Get("ParamMouthOpenY");
            Check(report, "priority.mouthPresetWinsThenMouthReturns." + tag,
                "True|True", mouthOk + "|" + (Mathf.Abs(mouthAfter - 0.85f) > 0.02f));
            _mouth.Stop();
            ClearRunner();

            // 眨眼：preset touched 眼开合按“眨眼后当前值 × (target/default)”叠加；未 touched 右眼保持原系统；释放不盲写。
            PrepareCleanState();
            var eyePreset = MakeParamPreset(modelId, "p_blink",
                new CustomPresetParam { id = "ParamEyeLOpen", value = 0.8f });
            var eyeLParam = _bridge.Find("ParamEyeLOpen");
            var defEyeL = eyeLParam != null ? eyeLParam.DefaultValue : 1f;
            _runner.Apply(eyePreset);
            _bridge.TrySet("ParamEyeROpen", 0.25f);
            _bridge.TrySet("ParamEyeLOpen", 0.05f);
            Frame(external);
            var expectedEyeL = 0.05f * (0.8f / defEyeL);
            var eyeOk = Mathf.Abs(_bridge.Get("ParamEyeLOpen") - expectedEyeL) < 0.03f
                && Mathf.Abs(_bridge.Get("ParamEyeROpen") - 0.25f) < 0.03f;
            _runner.End("blink");
            _bridge.TrySet("ParamEyeLOpen", 0.12f);
            _bridge.TrySet("ParamEyeROpen", 0.15f);
            _now += 0.05f;
            _finalApply.OnLateUpdate();
            if (external) _finalApply.ApplyExternalLateFrame();
            var releasedOk = Mathf.Abs(_bridge.Get("ParamEyeLOpen") - 0.12f) < 0.03f
                && Mathf.Abs(_bridge.Get("ParamEyeROpen") - 0.15f) < 0.03f;
            Check(report, "priority.blinkPresetMultipliesAndNoCleanup." + tag,
                "True|True", eyeOk + "|" + releasedOk);
            _bridge.ResetToDefault("ParamEyeLOpen");
            _bridge.ResetToDefault("ParamEyeROpen");
            ClearRunner();

            // 笑容 / rua：preset touched 优先；smile 仍驱动未 touched 眼；释放交回 smile 不盲写。
            PrepareCleanState();
            _expressions.ConfigureSmile(true, -0.5f, 0.5f, 0.2f);
            _expressions.BeginRuaRelease(2f);
            var smilePreset = MakeParamPreset(modelId, "p_smile",
                new CustomPresetParam { id = "ParamMouthForm", value = 0.8f },
                new CustomPresetParam { id = "ParamEyeLOpen", value = 0.85f });
            _runner.Apply(smilePreset);
            Frame(external);
            var smileEyeExpected = Mathf.Lerp(1f, 0.02f, 0.5f) * 0.85f;
            var smileHeld = Mathf.Abs(_bridge.Get("ParamMouthForm") - 0.8f) < 0.03f
                && Mathf.Abs(_bridge.Get("ParamEyeLOpen") - smileEyeExpected) < 0.12f;
            var smileUntouched = Mathf.Abs(_bridge.Get("ParamEyeROpen") - 0.5f) < 0.12f;
            _runner.End("smile");
            _now += 0.05f;
            _finalApply.OnLateUpdate();
            if (external) _finalApply.ApplyExternalLateFrame();
            var smileTakeover = Mathf.Abs(_bridge.Get("ParamMouthForm") - (-0.5f)) < 0.15f
                && Mathf.Abs(_bridge.Get("EyeSmile") - 0.5f) < 0.15f;
            Check(report, "priority.smilePresetWinsThenTakeover." + tag,
                "True|True|True|True",
                smileHeld + "|" + smileUntouched + "|" + smileTakeover + "|"
                + (!_runner.IsCleaningUp));
            _expressions.ConfigureSmile(false, 0f, 0f, 0f);
            _bridge.ResetToDefault("ParamMouthForm");
            _bridge.ResetToDefault("ParamEyeLOpen");
            _bridge.ResetToDefault("ParamEyeROpen");
            ClearRunner();

            // 视线/头：preset touched 保持；未 touched 仍跟随 gaze；释放交回 gaze 不盲写。
            PrepareCleanState();
            _gaze.SetGazeForTest(new Vector2(0.8f, 0.5f), true);
            _gaze.StepFollowForTest(2f);
            var gazePreset = MakeParamPreset(modelId, "p_gaze",
                new CustomPresetParam { id = "ParamEyeBallX", value = -0.6f },
                new CustomPresetParam { id = "ParamAngleX", value = -20f });
            _runner.Apply(gazePreset);
            Frame(external);
            var gazeHeldOk = Mathf.Abs(_bridge.Get("ParamEyeBallX") - (-0.6f)) < 0.05f
                && Mathf.Abs(_bridge.Get("ParamAngleX") - (-20f)) < 0.6f;
            var gazeUntouchedOk = Mathf.Abs(_bridge.Get("ParamEyeBallY")) > 0.05f
                && Mathf.Abs(_bridge.Get("ParamAngleY")) > 0.2f;
            _runner.End("gaze");
            _now += 0.05f;
            _finalApply.OnLateUpdate();
            if (external) _finalApply.ApplyExternalLateFrame();
            var gazeAfterX = _bridge.Get("ParamEyeBallX");
            var gazeAfterAngle = _bridge.Get("ParamAngleX");
            var gazeTakeover = Mathf.Abs(gazeAfterX - (-0.6f)) > 0.05f
                && Mathf.Abs(gazeAfterAngle - (-20f)) > 1f;
            Check(report, "priority.gazePresetWinsAndScope." + tag,
                "True|True|True", gazeHeldOk + "|" + gazeUntouchedOk + "|" + gazeTakeover);
            _gaze.SetGazeForTest(Vector2.zero, false);
            _gaze.StepFollowForTest(2f);
            _bridge.ResetToDefault("ParamEyeBallX");
            _bridge.ResetToDefault("ParamEyeBallY");
            _bridge.ResetToDefault("ParamAngleX");
            _bridge.ResetToDefault("ParamAngleY");
            ClearRunner();

            // 睡眠/唤醒：ActiveStage（含 waking）整步跳过，醒后预设恢复；sentinel 选睡眠不写的 TongueOut。
            PrepareCleanState();
            var sleepPreset = MakeParamPreset(modelId, "p_sleep_all",
                new CustomPresetParam { id = "ParamMouthOpenY", value = 0.7f },
                new CustomPresetParam { id = "ParamMouthForm", value = 0.65f },
                new CustomPresetParam { id = "ParamBrowLY", value = 0.4f },
                new CustomPresetParam { id = "ParamEyeBallX", value = -0.5f },
                new CustomPresetParam { id = "ParamAngleX", value = 15f },
                new CustomPresetParam { id = "TongueOut", value = 0.66f });
            _bridge.TrySet("TongueOut", 0.12f);
            _runner.Apply(sleepPreset);
            Frame(external);
            var sleepActiveValues = Mathf.Abs(_bridge.Get("ParamMouthForm") - 0.65f) < 0.03f
                && Mathf.Abs(_bridge.Get("ParamBrowLY") - 0.4f) < 0.03f
                && Mathf.Abs(_bridge.Get("TongueOut") - 0.66f) < 0.03f;
            _sleep.ForceStage("drowsy");
            _bridge.TrySet("ParamMouthForm", 0.02f);
            _bridge.TrySet("ParamBrowLY", -0.3f);
            _bridge.TrySet("ParamEyeBallX", 0.3f);
            _bridge.TrySet("ParamAngleX", 3f);
            _bridge.TrySet("TongueOut", 0.12f);
            _now += 0.05f;
            _finalApply.OnLateUpdate();
            if (external) _finalApply.ApplyExternalLateFrame();
            var drowsySkip = Mathf.Abs(_bridge.Get("TongueOut") - 0.12f) < 0.03f
                && Mathf.Abs(_bridge.Get("ParamMouthForm") - 0.65f) > 0.03f
                && Mathf.Abs(_bridge.Get("ParamBrowLY") - 0.4f) > 0.03f
                && Mathf.Abs(_bridge.Get("ParamEyeBallX") - (-0.5f)) > 0.03f;
            _sleep.ForceStage("dozing");
            _bridge.TrySet("ParamMouthForm", 0.02f);
            _bridge.TrySet("ParamBrowLY", -0.3f);
            _bridge.TrySet("ParamEyeBallX", 0.3f);
            _bridge.TrySet("ParamAngleX", 3f);
            _bridge.TrySet("TongueOut", 0.12f);
            _now += 0.05f;
            _finalApply.OnLateUpdate();
            if (external) _finalApply.ApplyExternalLateFrame();
            var dozingSkip = Mathf.Abs(_bridge.Get("TongueOut") - 0.12f) < 0.03f
                && Mathf.Abs(_bridge.Get("ParamMouthForm") - 0.65f) > 0.03f
                && Mathf.Abs(_bridge.Get("ParamBrowLY") - 0.4f) > 0.03f
                && Mathf.Abs(_bridge.Get("ParamEyeBallX") - (-0.5f)) > 0.03f;
            _sleep.ForceStage("asleep");
            _bridge.TrySet("ParamMouthOpenY", 0.02f);
            _bridge.TrySet("ParamMouthForm", 0.03f);
            _bridge.TrySet("TongueOut", 0.12f);
            _now += 0.05f;
            _finalApply.OnLateUpdate();
            if (external) _finalApply.ApplyExternalLateFrame();
            var asleepSkip = Mathf.Abs(_bridge.Get("TongueOut") - 0.12f) < 0.03f
                && Mathf.Abs(_bridge.Get("ParamMouthOpenY") - 0.7f) > 0.03f
                && Mathf.Abs(_bridge.Get("ParamMouthForm") - 0.65f) > 0.03f;
            _sleep.NoteInteraction();
            _bridge.TrySet("ParamMouthForm", 0.04f);
            _bridge.TrySet("ParamBrowLY", -0.25f);
            _bridge.TrySet("TongueOut", 0.12f);
            _now += 0.05f;
            _finalApply.OnLateUpdate();
            if (external) _finalApply.ApplyExternalLateFrame();
            var wakingSkip = _sleep.ActiveStage
                && Mathf.Abs(_bridge.Get("TongueOut") - 0.12f) < 0.03f
                && Mathf.Abs(_bridge.Get("ParamMouthForm") - 0.65f) > 0.03f
                && Mathf.Abs(_bridge.Get("ParamBrowLY") - 0.4f) > 0.03f;
            _sleep.ForceStage("awake");
            Frame(external);
            var awakeResume = !_sleep.ActiveStage
                && Mathf.Abs(_bridge.Get("ParamMouthForm") - 0.65f) < 0.03f
                && Mathf.Abs(_bridge.Get("ParamBrowLY") - 0.4f) < 0.03f
                && Mathf.Abs(_bridge.Get("ParamEyeBallX") - (-0.5f)) < 0.05f
                && Mathf.Abs(_bridge.Get("ParamAngleX") - 15f) < 0.6f
                && Mathf.Abs(_bridge.Get("TongueOut") - 0.66f) < 0.03f;
            Check(report, "priority.sleepWinsAndWakeResumes." + tag,
                "True|True|True|True|True|True|True",
                sleepActiveValues + "|" + drowsySkip + "|" + dozingSkip + "|" + asleepSkip
                + "|" + wakingSkip + "|" + awakeResume + "|" + _runner.IsActive);
            _runner.End("sleep");
            ClearRunner();
            _sleep.ForceStage("awake");
            PrepareCleanState();
        }

        private static void RunSleepExpiryCases(TestReport report, string tag, bool external)
        {
            PrepareCleanState();
            ClearRunner();
            _sleep.ForceStage("awake");
            var modelId = _host.CurrentId;
            var exprNames = _expressions.Names ?? new List<string>();
            var manualExpr = exprNames.Count > 0 ? exprNames[0] : string.Empty;
            var presetExpr = exprNames.Count > 1 ? exprNames[1] : manualExpr;
            var manualMotion = _motion.ActionCount > 1 ? _motion.ActionNameAt(1) : string.Empty;
            var presetMotion = _motion.ActionCount > 2 ? _motion.ActionNameAt(2) : manualMotion;
            if (!string.IsNullOrEmpty(manualExpr))
            {
                _expressions.SetManualExpressions(new List<string> { manualExpr }, false);
            }
            if (!string.IsNullOrEmpty(manualMotion)) _motion.PlayAction(manualMotion);
            _bridge.TrySet("ParamBrowLY", 0.03f);
            _bridge.TrySet("TongueOut", 0.12f);
            var preset = MakeParamPreset(modelId, "p_sleep_exp_" + tag,
                new CustomPresetParam { id = "ParamBrowLY", value = 0.7f },
                new CustomPresetParam { id = "TongueOut", value = 0.55f });
            preset.duration = 1f;
            preset.fade = 0.25f;
            if (!string.IsNullOrEmpty(presetExpr)) preset.expressionNames.Add(presetExpr);
            if (!string.IsNullOrEmpty(presetMotion)) preset.motionName = presetMotion;
            var applied = _runner.Apply(preset);
            for (var i = 0; i < 8; i++) Frame(external);
            var activeOk = applied && _runner.IsActive
                && Mathf.Abs(_bridge.Get("ParamBrowLY") - 0.7f) < 0.03f
                && Mathf.Abs(_bridge.Get("TongueOut") - 0.55f) < 0.03f;
            var presetExprApplied = string.IsNullOrEmpty(presetExpr)
                || (_expressions.ManualNames != null && _expressions.ManualNames.Contains(presetExpr));
            var presetMotionApplied = string.IsNullOrEmpty(presetMotion)
                || _motion.CurrentAction == presetMotion;

            _sleep.ForceStage("asleep");
            _bridge.TrySet("ParamBrowLY", 0.42f);
            _bridge.TrySet("TongueOut", 0.12f);
            _now += 1.25f;
            Frame(external);
            _now += 0.30f;
            Frame(external);
            Frame(external);
            var sleepHold = !_runner.IsActive && _runner.IsCleaningUp
                && Mathf.Abs(_bridge.Get("ParamBrowLY") - 0.42f) < 0.03f
                && Mathf.Abs(_bridge.Get("TongueOut") - 0.12f) < 0.03f;
            var noRestoreInSleep = (string.IsNullOrEmpty(presetExpr)
                    || (_expressions.ManualNames != null && _expressions.ManualNames.Contains(presetExpr)))
                && (string.IsNullOrEmpty(presetMotion) || _motion.CurrentAction == presetMotion);

            _sleep.ForceStage("awake");
            _now += 0.05f;
            Frame(external);
            var wakeValue = _bridge.Get("ParamBrowLY");
            var wakeRestored = (string.IsNullOrEmpty(manualExpr)
                    || (_expressions.ManualNames != null && _expressions.ManualNames.Contains(manualExpr)
                        && !_expressions.ManualNames.Contains(presetExpr)))
                && (string.IsNullOrEmpty(manualMotion) || _motion.CurrentAction == manualMotion)
                && (string.IsNullOrEmpty(presetMotion) || _motion.CurrentAction != presetMotion);
            var cleanupOnWake = _runner.IsCleaningUp
                && Mathf.Abs(wakeValue - 0.03f) < 0.04f
                && Mathf.Abs(_bridge.Get("TongueOut") - 0.12f) < 0.03f;
            _now += 0.70f;
            Frame(external);
            var stillCleaning = _runner.IsCleaningUp
                && Mathf.Abs(_bridge.Get("ParamBrowLY") - 0.03f) < 0.04f;
            _now += 0.70f;
            Frame(external);
            Frame(external);
            var cleanupDone = !_runner.IsCleaningUp
                && Mathf.Abs(_bridge.Get("ParamBrowLY") - 0.03f) < 0.04f
                && Mathf.Abs(_bridge.Get("TongueOut") - 0.12f) < 0.04f;
            Check(report, "sleep.expiryCleanup." + tag,
                "True|True|True|True|True|True|True|True|True",
                activeOk + "|" + presetExprApplied + "|" + presetMotionApplied + "|"
                + sleepHold + "|" + noRestoreInSleep + "|" + wakeRestored + "|"
                + cleanupOnWake + "|" + stillCleaning + "|" + cleanupDone);
            if (_runner.IsActive) _runner.End("sleep_exp");
            ClearRunner();
            PrepareCleanState();
        }

        private static void RunBaselineCases(TestReport report, string tag, bool external)
        {
            var modelId = _host.CurrentId;

            // 表达式基线：捕获时读取 pre-preset base。
            PrepareCleanState();
            var exprPreset = MakeParamPreset(modelId, "p_base_expr",
                new CustomPresetParam { id = "ParamMouthForm", value = 0.77f });
            _bridge.TrySet("ParamMouthForm", 0.12f);
            _runner.Apply(exprPreset);
            Frame(external);
            var preBase = _runner.TryGetPrePresetBase("ParamMouthForm", out var baseValue)
                ? baseValue : float.NaN;
            var preBaseOk = Mathf.Abs(preBase - 0.12f) < 0.03f;
            var exprHelper = InvokePrivate(_expressions, "PrePresetBaseline",
                "ParamMouthForm", 0.77f);
            Check(report, "baseline.expressions." + tag, "True|0.12",
                preBaseOk + "|" + (exprHelper is float f ? f.ToString("0.00") : "null"));
            _runner.End("base_expr");
            ClearRunner();

            // PokeFx._saved：捕获 pre-preset base，而不是预设目标。
            PrepareCleanState();
            _bridge.TrySet("ParamMouthForm", 0.08f);
            var pokePreset = MakeParamPreset(modelId, "p_base_poke",
                new CustomPresetParam { id = "ParamMouthForm", value = 0.66f });
            _runner.Apply(pokePreset);
            Frame(external);
            var pokePresetHolds = Mathf.Abs(_bridge.Get("ParamMouthForm") - 0.66f) < 0.03f;
            _pokeFx.BindModel(_host.CurrentModel);
            _pokeFx.Trigger(PetZone.Face, 0.5f);
            var setMethod = typeof(PetPokeFx).GetMethod("Set",
                BindingFlags.Instance | BindingFlags.NonPublic);
            setMethod.Invoke(_pokeFx, new object[] { "ParamMouthForm", 0.9f });
            var savedField = typeof(PetPokeFx).GetField("_saved",
                BindingFlags.Instance | BindingFlags.NonPublic);
            var savedList = savedField.GetValue(_pokeFx) as List<float>;
            var savedVal = savedList != null && savedList.Count > 0 ? savedList[0] : -999f;
            Check(report, "baseline.pokeSaved." + tag, "0.08|True", savedVal.ToString("0.00")
                + "|" + pokePresetHolds);
            _runner.End("base_poke");
            ClearRunner();
            _bridge.ResetToDefault("ParamMouthForm");

            // PetIdleMotion.PrePresetValue 同样返回 base，不读预设目标。
            PrepareCleanState();
            _bridge.TrySet("ParamBrowLY", 0.05f);
            var motionBasePreset = MakeParamPreset(modelId, "p_base_motion",
                new CustomPresetParam { id = "ParamBrowLY", value = 0.55f });
            _runner.Apply(motionBasePreset);
            Frame(external);
            var motionHelper = InvokePrivate(_motion, "PrePresetValue",
                "ParamBrowLY", 0.55f);
            Check(report, "baseline.motionLastPoseHelper." + tag, "0.05",
                motionHelper is float mv ? mv.ToString("0.00") : "null");
            _runner.End("base_motion");
            ClearRunner();
            _bridge.ResetToDefault("ParamBrowLY");

            // RuntimeMotionSampler._baseline：预设 active 时开新动作，基线取 pre-preset base。
            if (external && _motion != null && _motion.HasAction("脱捕")
                && _motion.RuntimeSampler != null)
            {
                PrepareCleanState();
                _bridge.TrySet("ParamMouthForm", 0.11f);
                _bridge.TrySet("ParamMouthOpenY", 0.09f);
                var actionBasePreset = MakeParamPreset(modelId, "p_base_action",
                    new CustomPresetParam { id = "ParamMouthForm", value = 0.72f },
                    new CustomPresetParam { id = "ParamMouthOpenY", value = 0.62f });
                _runner.Apply(actionBasePreset);
                _motion.PlayAction("脱捕");
                _now += 0.05f;
                _finalApply.ApplyExternalLateFrame();
                var sampler = _motion.RuntimeSampler;
                var baseField = typeof(RuntimeMotionSampler).GetField("_baseline",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                var baseline = baseField != null
                    ? baseField.GetValue(sampler) as Dictionary<string, float> : null;
                var samplerBase = baseline != null && baseline.ContainsKey("ParamMouthForm")
                    ? baseline["ParamMouthForm"] : -999f;
                var samplerBaseOpen = baseline != null && baseline.ContainsKey("ParamMouthOpenY")
                    ? baseline["ParamMouthOpenY"] : -999f;
                var activeHold = Mathf.Abs(_bridge.Get("ParamMouthForm") - 0.72f) < 0.03f
                    && Mathf.Abs(_bridge.Get("ParamMouthOpenY") - 0.62f) < 0.03f;
                Check(report, "baseline.sampler." + tag, "0.11|0.09|True",
                    samplerBase.ToString("0.00") + "|" + samplerBaseOpen.ToString("0.00")
                    + "|" + activeHold);
                _runner.End("base_action");
                ClearRunner();
                _motion.Play(0);
                _bridge.ResetToDefault("ParamMouthForm");
                _bridge.ResetToDefault("ParamMouthOpenY");
            }

            // 1.2s cleanup：无持续写入者的 brow 走短窗口兜底；有持续写入者的 gaze/mouth 不盲写。
            PrepareCleanState();
            _bridge.TrySet("ParamBrowLY", 0.03f);
            var cleanupPreset = MakeParamPreset(modelId, "p_cleanup",
                new CustomPresetParam { id = "ParamBrowLY", value = 0.61f });
            _runner.Apply(cleanupPreset);
            Frame(external);
            _runner.End("cleanup_test");
            _now += 0.1f;
            Frame(external);
            var cleanupValue = _bridge.Get("ParamBrowLY");
            var cleaning = _runner.IsCleaningUp;
            _now += 1.3f;
            Frame(external);
            var cleanupDone = !_runner.IsCleaningUp;
            _bridge.TrySet("ParamBrowLY", 0.21f);
            Frame(external);
            var noOverwrite = Mathf.Abs(_bridge.Get("ParamBrowLY") - 0.21f) < 0.03f;
            Check(report, "release.cleanupFallback." + tag,
                "True|True|True|True", cleaning + "|" + cleanupDone + "|" + noOverwrite + "|"
                + (Mathf.Abs(cleanupValue - 0.03f) < 0.04f));
            _bridge.ResetToDefault("ParamBrowLY");
            PrepareCleanState();

            // 删除/结束 active：fallback 与 handoff 列表分类正确。
            PrepareCleanState();
            _bridge.TrySet("TongueOut", 0.02f);
            _bridge.TrySet("ParamAngleX", 1f);
            var classPreset = MakeParamPreset(modelId, "p_release_class",
                new CustomPresetParam { id = "TongueOut", value = 0.55f },
                new CustomPresetParam { id = "ParamAngleX", value = 9f });
            _runner.Apply(classPreset);
            Frame(external);
            _runner.End("delete");
            var cleanupField = typeof(PetPresetRunner).GetField("_cleanup",
                BindingFlags.Instance | BindingFlags.NonPublic);
            var cleanupList = cleanupField != null
                ? cleanupField.GetValue(_runner) as System.Collections.IList : null;
            var cleanupIds = new List<string>();
            if (cleanupList != null)
            {
                foreach (var item in cleanupList)
                {
                    var idField = item.GetType().GetField("Id",
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (idField != null) cleanupIds.Add((string)idField.GetValue(item));
                }
            }
            Check(report, "release.classification." + tag,
                "TongueOut|False",
                string.Join("+", cleanupIds.ToArray()) + "|"
                + cleanupIds.Contains("ParamAngleX"));
            _runner.End("delete");
            ClearRunner();
            _bridge.ResetToDefault("TongueOut");
            _bridge.ResetToDefault("ParamAngleX");
            PrepareCleanState();
        }

        private static void RunFlashCases(TestReport report, string tag, bool external)
        {
            PrepareCleanState();
            _bridge.TrySet("ParamMouthForm", 0.04f);
            var preset = MakeParamPreset(_host.CurrentId, "p_flash",
                new CustomPresetParam { id = "ParamMouthForm", value = 0.71f });
            _runner.Apply(preset);
            _expressions.Flash("黑脸", 0.5f);
            Frame(external);
            var held = _expressions.IsFlashing
                && Mathf.Abs(_bridge.Get("ParamMouthForm") - 0.71f) < 0.03f;
            InvokePrivate(_expressions, "EndFlash");
            Frame(external);
            var heldDuringCleanup = Mathf.Abs(_bridge.Get("ParamMouthForm") - 0.71f) < 0.03f;
            _runner.End("flash");
            _now += 0.1f;
            Frame(external);
            var released = Mathf.Abs(_bridge.Get("ParamMouthForm") - 0.71f) > 0.03f;
            Check(report, "priority.flashInterplay." + tag,
                "True|True|True", held + "|" + heldDuringCleanup + "|" + released);
            ClearRunner();
            _bridge.ResetToDefault("ParamMouthForm");
            PrepareCleanState();
        }

        private static string CaptureSettingsSnapshot()
        {
            var s = SettingsStore.Current;
            if (s == null) return "null";
            return s.autoMode + "|"
                + (s.manualExpressions != null ? string.Join("+", s.manualExpressions.ToArray()) : "null")
                + "|" + s.manualMotion + "|" + s.customPresets.Count;
        }

        private static void RunEyeMouthCompositeCases(TestReport report, string tag, bool external)
        {
            var modelId = _host.CurrentId;

            // 眼睛：眨眼后当前值 × (target/default)，左右独立；外部 root 预写不重复相乘。
            PrepareCleanState();
            var eyeL = _bridge.Find("ParamEyeLOpen");
            var eyeR = _bridge.Find("ParamEyeROpen");
            var defL = eyeL != null ? eyeL.DefaultValue : 1f;
            var defR = eyeR != null ? eyeR.DefaultValue : 1f;
            var eyeRatioPreset = MakeParamPreset(modelId, "p_eye_ratio",
                new CustomPresetParam { id = "ParamEyeLOpen", value = 0.8f },
                new CustomPresetParam { id = "ParamEyeROpen", value = 1.2f });
            _runner.Apply(eyeRatioPreset);
            _bridge.TrySet("ParamEyeLOpen", 0.20f);
            _bridge.TrySet("ParamEyeROpen", 0.60f);
            if (external)
            {
                _finalApply.OnLateUpdate();
            }
            else
            {
                _finalApply.OnLateUpdate();
            }

            var rootSkippedEye = Mathf.Abs(_bridge.Get("ParamEyeLOpen") - 0.20f) < 0.02f
                && Mathf.Abs(_bridge.Get("ParamEyeROpen") - 0.60f) < 0.02f;
            if (external)
            {
                _finalApply.ApplyPresetFrame();
            }

            var expL = 0.20f * (0.8f / defL);
            var expR = 0.60f * (1.2f / defR);
            Check(report, "composite.eyeRatioLeftRight." + tag,
                "True|True",
                (Mathf.Abs(_bridge.Get("ParamEyeLOpen") - expL) < 0.03f
                    && Mathf.Abs(_bridge.Get("ParamEyeROpen") - expR) < 0.03f).ToString() + "|"
                + (!external || rootSkippedEye));
            _bridge.TrySet("ParamEyeLOpen", 0.05f);
            _bridge.TrySet("ParamEyeROpen", 0.90f);
            _finalApply.OnLateUpdate();
            if (external)
            {
                _finalApply.ApplyPresetFrame();
            }

            var expL2 = 0.05f * (0.8f / defL);
            var expR2 = 0.90f * (1.2f / defR);
            Check(report, "composite.eyeSecondSample." + tag, "True",
                (Mathf.Abs(_bridge.Get("ParamEyeLOpen") - expL2) < 0.03f
                    && Mathf.Abs(_bridge.Get("ParamEyeROpen") - expR2) < 0.03f).ToString());
            _runner.End("eye_ratio");
            ClearRunner();
            _bridge.ResetToDefault("ParamEyeLOpen");
            _bridge.ResetToDefault("ParamEyeROpen");

            // 嘴巴：静默显示预设、说话仍开合、停说回预设；预设值 + (1-预设值)*talk。
            PrepareCleanState();
            _mouth.ClearTalkForTest();
            var mouthPreset = MakeParamPreset(modelId, "p_mouth_composite",
                new CustomPresetParam { id = "ParamMouthOpenY", value = 0.40f });
            _runner.Apply(mouthPreset);
            Frame(external);
            var silent = _bridge.Get("ParamMouthOpenY");
            _mouth.ForceTalkForTest(0.20f);
            Frame(external);
            var low = _bridge.Get("ParamMouthOpenY");
            _mouth.ForceTalkForTest(0.80f);
            Frame(external);
            var high = _bridge.Get("ParamMouthOpenY");
            _mouth.ClearTalkForTest();
            Frame(external);
            var stopped = _bridge.Get("ParamMouthOpenY");
            var expectLow = 0.40f + 0.60f * 0.20f;
            var expectHigh = 0.40f + 0.60f * 0.80f;
            Check(report, "composite.mouthTalkOverlay." + tag,
                "True|True|True|True|True",
                (Mathf.Abs(silent - 0.40f) < 0.03f) + "|"
                + (Mathf.Abs(low - expectLow) < 0.03f) + "|"
                + (Mathf.Abs(high - expectHigh) < 0.03f) + "|"
                + (high - low > 0.20f) + "|"
                + (Mathf.Abs(stopped - 0.40f) < 0.03f));
            _runner.End("mouth_composite");
            _now += 0.05f;
            Frame(external);
            var afterPreset = _bridge.Get("ParamMouthOpenY");
            Check(report, "composite.mouthStopRelease." + tag, "True",
                (Mathf.Abs(afterPreset) < 0.03f).ToString());
            _mouth.ClearTalkForTest();
            ClearRunner();

            // 只调 ParamMouthForm 时 MouthOpenY 仍由 MouthSync 正常开合。
            PrepareCleanState();
            _mouth.ClearTalkForTest();
            var formPreset = MakeParamPreset(modelId, "p_form_only",
                new CustomPresetParam { id = "ParamMouthForm", value = 0.62f });
            _runner.Apply(formPreset);
            _finalApply.OnLateUpdate();
            var formSilentOpen = _bridge.Get("ParamMouthOpenY");
            _mouth.ForceTalkForTest(0.25f);
            _finalApply.OnLateUpdate();
            var formOpenLow = _bridge.Get("ParamMouthOpenY");
            _mouth.ForceTalkForTest(0.75f);
            _finalApply.OnLateUpdate();
            var formOpenHigh = _bridge.Get("ParamMouthOpenY");
            _mouth.ClearTalkForTest();
            _finalApply.OnLateUpdate();
            var formOpenStopped = _bridge.Get("ParamMouthOpenY");
            Check(report, "composite.mouthFormOnlyLeavesMouth." + tag,
                "True|True|True|True|True",
                (Mathf.Abs(formSilentOpen) < 0.03f) + "|"
                + (Mathf.Abs(formOpenLow - 0.25f) < 0.03f) + "|"
                + (Mathf.Abs(formOpenHigh - 0.75f) < 0.03f) + "|"
                + (Mathf.Abs(formOpenStopped) < 0.03f) + "|"
                + (Mathf.Abs(_bridge.Get("ParamMouthForm") - 0.62f) < 0.03f));
            _runner.End("form_only");
            ClearRunner();
            _bridge.ResetToDefault("ParamMouthForm");
            _bridge.ResetToDefault("ParamMouthOpenY");
            _mouth.ClearTalkForTest();
            PrepareCleanState();
        }

        private static void RunIdleActionEaseCase(TestReport report)
        {
            PrepareCleanState();
            InvokePrivate(_idleActions, "Awake");
            var now = 300f;
            _idleActions.SetClockForTest(() => now);
            var angleY = _bridge.Find("AngleY");
            if (angleY == null)
            {
                _idleActions.ClearClockForTest();
                Check(report, "idleEase.param", "True", "False");
                return;
            }

            var baseValue = angleY.DefaultValue;
            var range = angleY.MaximumValue - angleY.MinimumValue;
            var expectedTarget = angleY.DefaultValue + 0.18f * range;
            _bridge.ResetToDefault("AngleY");
            var triggered = _idleActions.TriggerPoolActionForTest("抬头");
            _idleActions.ApplyFrame();
            var atStart = _bridge.Get("AngleY");
            now += 0.1125f;
            _idleActions.ApplyFrame();
            var quarter = _bridge.Get("AngleY");
            now += 0.1125f;
            _idleActions.ApplyFrame();
            var half = _bridge.Get("AngleY");
            now += 0.225f;
            _idleActions.ApplyFrame();
            var atEnterEnd = _bridge.Get("AngleY");
            now += 0.10f;
            _idleActions.ApplyFrame();
            var atHoldEnd = _bridge.Get("AngleY");
            now += 0.06f;
            _idleActions.ApplyFrame();
            var exitHalf = _bridge.Get("AngleY");
            now += 0.06f;
            _idleActions.ApplyFrame();
            var atEnd = _bridge.Get("AngleY");
            InvokePrivate(_idleActions, "Update");
            now += 0.5f;
            _idleActions.ApplyFrame();
            var afterEndHold = _bridge.Get("AngleY");
            var quarterProgress = Mathf.Abs(expectedTarget - baseValue) > 0.001f
                ? (quarter - baseValue) / (expectedTarget - baseValue)
                : 0f;
            var halfProgress = Mathf.Abs(expectedTarget - baseValue) > 0.001f
                ? (half - baseValue) / (expectedTarget - baseValue)
                : 0f;
            var exitProgress = Mathf.Abs(expectedTarget - baseValue) > 0.001f
                ? (exitHalf - baseValue) / (expectedTarget - baseValue)
                : 0f;
            Check(report, "idleEase.headPulseInoutTheta",
                "True|True|True|True|True",
                (triggered && Mathf.Abs(atStart - baseValue) < 0.05f) + "|"
                + (quarterProgress > 0.10f && quarterProgress < 0.22f) + "|"
                + (Mathf.Abs(halfProgress - 0.5f) < 0.04f) + "|"
                + (Mathf.Abs(atEnterEnd - expectedTarget) < 0.05f
                    && Mathf.Abs(atHoldEnd - expectedTarget) < 0.05f) + "|"
                + (Mathf.Abs(exitProgress - 0.5f) < 0.05f
                    && Mathf.Abs(atEnd - baseValue) < 0.05f
                    && Mathf.Abs(afterEndHold - baseValue) < 0.05f
                    && Mathf.Abs(expectedTarget - baseValue) <= 0.22f * Mathf.Abs(range)));

            foreach (var name in new[] { "低头", "歪头左" })
            {
                var paramId = name == "歪头左" ? "AngleZ" : "AngleY";
                var parameter = _bridge.Find(paramId);
                if (parameter == null)
                {
                    Check(report, "idleEase." + name, "True", "False");
                    continue;
                }

                PrepareCleanState();
                _bridge.ResetToDefault("AngleY");
                _bridge.ResetToDefault("AngleZ");
                _bridge.ResetToDefault(paramId);
                now = 400f;
                var baseValue2 = parameter.DefaultValue;
                var triggered2 = _idleActions.TriggerPoolActionForTest(name);
                _idleActions.ApplyFrame();
                var start2 = _bridge.Get(paramId);
                now += 0.45f;
                _idleActions.ApplyFrame();
                var enterEnd2 = _bridge.Get(paramId);
                now += 0.10f;
                _idleActions.ApplyFrame();
                var holdEnd2 = _bridge.Get(paramId);
                now += 0.12f;
                _idleActions.ApplyFrame();
                var end2 = _bridge.Get(paramId);
                InvokePrivate(_idleActions, "Update");
                now += 0.4f;
                _idleActions.ApplyFrame();
                var afterEnd2 = _bridge.Get(paramId);
                var target2 = name == "低头"
                    ? parameter.DefaultValue - 0.18f * (parameter.MaximumValue - parameter.MinimumValue)
                    : parameter.DefaultValue + 0.20f * (parameter.MaximumValue - parameter.MinimumValue);
                Check(report, "idleEase." + name,
                    "True|True|True|True|True",
                    (triggered2 && Mathf.Abs(start2 - baseValue2) < 0.05f) + "|"
                    + (Mathf.Abs(enterEnd2 - target2) < 0.05f) + "|"
                    + (Mathf.Abs(holdEnd2 - target2) < 0.05f) + "|"
                    + (Mathf.Abs(end2 - baseValue2) < 0.05f) + "|"
                    + (Mathf.Abs(afterEnd2 - baseValue2) < 0.05f));
            }

            InvokePrivate(_idleActions, "StopCurrent");
            _idleActions.ClearClockForTest();
            _bridge.ResetToDefault("AngleY");
            _bridge.ResetToDefault("AngleZ");
            _bridge.ResetToDefault("ParamAngleY");
            _bridge.ResetToDefault("ParamAngleZ");
            PrepareCleanState();
        }

        private static void RunIdleAutoMotionHeadCase(TestReport report)
        {
            if (_motion == null)
            {
                Check(report, "idleAuto.motion", "True", "False");
                return;
            }

            foreach (var name in new[] { "狗尾草切换出来", "竖手指切出来动画", "脱捕" })
            {
                if (!_motion.HasAction(name))
                {
                    Check(report, "idleAuto." + name, "True|True|True|True", "missing");
                    continue;
                }

                PrepareCleanState();
                _motion.Play(0);
                var started = _motion.PlayAutoAction(name, 2.6f);
                var flags = _motion.IsAutoIdleAction && !_motion.IsManualAction;
                var sampler = _motion.RuntimeSampler;
                if (sampler != null) sampler.StopImmediate();
                _bridge.TrySet("ParamAngleX", 20f);
                _bridge.TrySet("ParamAngleY", 20f);
                _bridge.TrySet("ParamAngleZ", 20f);
                _motion.ApplyFrame();
                var headAliveDuringAutoHold = Mathf.Abs(_bridge.Get("ParamAngleX")) < 8f
                    && Mathf.Abs(_bridge.Get("ParamAngleY")) < 8f
                    && Mathf.Abs(_bridge.Get("ParamAngleZ")) < 8f;

                var autoField = typeof(PetIdleMotion).GetField("_autoIdleAt",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                if (autoField != null) autoField.SetValue(_motion, 0.001f);
                InvokePrivate(_motion, "Update");
                var ended = !_motion.IsAutoIdleAction && !_motion.IsManualAction
                    && _motion.CurrentAction == _motion.ActionNameAt(0);
                _motion.Play(0);
                _bridge.TrySet("ParamAngleY", 20f);
                _motion.ApplyFrame();
                var headAliveAfterEnd = Mathf.Abs(_bridge.Get("ParamAngleY")) < 8f;
                Check(report, "idleAuto." + name, "True|True|True|True",
                    (started + "|" + flags + "|" + headAliveDuringAutoHold + "|"
                        + (ended && headAliveAfterEnd)).ToString());
            }

            PrepareCleanState();
            _motion.Play(0);
            var manualName = _motion.HasAction("脱捕")
                ? "脱捕"
                : (_motion.ActionCount > 1 ? _motion.ActionNameAt(1) : string.Empty);
            if (!string.IsNullOrEmpty(manualName))
            {
                _motion.PlayAction(manualName);
                var manualFlags = _motion.IsManualAction && !_motion.IsAutoIdleAction
                    && !_motion.IsControlActionHeadIdle;
                _bridge.TrySet("ParamBreath", 0.123f);
                _motion.ApplyFrame();
                var manualBreathKept = Mathf.Abs(_bridge.Get("ParamBreath") - 0.123f) < 0.01f;
                Check(report, "idleAuto.manualKeepsSemantics", "True|True|True",
                    (manualFlags + "|" + manualBreathKept + "|" + (!_motion.IsControlActionHeadIdle)).ToString());

                PrepareCleanState();
                _motion.Play(0);
                if (_motion.RuntimeSampler != null) _motion.RuntimeSampler.StopImmediate();
                _motion.PlayActionForControl(manualName);
                var controlFlags = _motion.IsManualAction && _motion.IsControlActionHeadIdle
                    && !_motion.IsAutoIdleAction;
                _bridge.TrySet("ParamAngleX", 20f);
                _bridge.TrySet("ParamAngleY", 20f);
                _bridge.TrySet("ParamAngleZ", 20f);
                _motion.ApplyFrame();
                var controlHeadAlive = Mathf.Abs(_bridge.Get("ParamAngleX")) < 8f
                    && Mathf.Abs(_bridge.Get("ParamAngleY")) < 8f
                    && Mathf.Abs(_bridge.Get("ParamAngleZ")) < 8f;
                Check(report, "idleAuto.controlHeadIdle", "True|True|True",
                    (controlFlags + "|" + controlHeadAlive + "|"
                        + (_motion.IsControlActionHeadIdle)).ToString());

                var controlSampler = _motion.RuntimeSampler;
                if (controlSampler != null)
                {
                    controlSampler.Step(100f,
                        id =>
                        {
                            var p = _bridge.Find(id);
                            return p != null ? (float?)p.Value : null;
                        },
                        (id, v) => _bridge.TrySet(id, v));
                    _bridge.TrySet("ParamAngleX", 20f);
                    _bridge.TrySet("ParamAngleY", 20f);
                    _bridge.TrySet("ParamAngleZ", 20f);
                    _motion.ApplyFrame();
                    var holdHeadAlive = controlSampler.IsHolding
                        && Mathf.Abs(_bridge.Get("ParamAngleX")) < 8f
                        && Mathf.Abs(_bridge.Get("ParamAngleY")) < 8f
                        && Mathf.Abs(_bridge.Get("ParamAngleZ")) < 8f;
                    Check(report, "idleAuto.controlHoldHeadIdle", holdHeadAlive,
                        "holding=" + controlSampler.IsHolding
                        + " x=" + _bridge.Get("ParamAngleX").ToString("F2"));
                }

                _motion.Play(0);
                if (_motion.RuntimeSampler != null) _motion.RuntimeSampler.StopImmediate();
                _motion.PlayAction(manualName);
                _bridge.TrySet("ParamAngleX", 20f);
                _bridge.TrySet("ParamAngleY", 20f);
                _bridge.TrySet("ParamAngleZ", 20f);
                _motion.ApplyFrame();
                var presetHeadKept = !_motion.IsControlActionHeadIdle
                    && Mathf.Abs(_bridge.Get("ParamAngleX") - 20f) < 0.05f
                    && Mathf.Abs(_bridge.Get("ParamAngleY") - 20f) < 0.05f
                    && Mathf.Abs(_bridge.Get("ParamAngleZ") - 20f) < 0.05f;
                Check(report, "idleAuto.presetNoHeadIdle", presetHeadKept,
                    "x=" + _bridge.Get("ParamAngleX").ToString("F2"));

                _motion.PlayIdle();
                _motion.PlayActionForControl(manualName);
                var flagBeforeIdle = _motion.IsControlActionHeadIdle;
                _motion.PlayIdle();
                var idleClears = !_motion.IsControlActionHeadIdle;
                _motion.PlayActionForControl(manualName);
                _motion.Stop();
                var stopClears = !_motion.IsControlActionHeadIdle;
                _motion.PlayActionForControl(manualName);
                _motion.BindModel(_host.CurrentModel, true);
                var bindClears = !_motion.IsControlActionHeadIdle;
                Check(report, "idleAuto.controlFlagLifecycle", "True|True|True|True|False",
                    (flagBeforeIdle + "|" + idleClears + "|" + stopClears + "|" + bindClears + "|"
                        + _motion.IsManualAction).ToString());
            }

            _motion.Play(0);
            if (_motion.RuntimeSampler != null) _motion.RuntimeSampler.StopImmediate();
            _bridge.ResetToDefault("ParamAngleX");
            _bridge.ResetToDefault("ParamAngleY");
            _bridge.ResetToDefault("ParamAngleZ");
            _bridge.ResetToDefault("ParamBreath");
            PrepareCleanState();
        }

        private static void RunWizardEntryGuardCases(TestReport report)
        {
            if (_expressions == null || _expressions.Count == 0 || _motion == null || _motion.ActionCount < 2)
            {
                Check(report, "entryGuard.setup", "True", "False");
                return;
            }

            var expr0 = _expressions.NameAt(0);
            var expr1 = _expressions.Count > 1 ? _expressions.NameAt(1) : expr0;
            var motion0 = _motion.ActionNameAt(1);
            var motion1 = _motion.ActionCount > 2 ? _motion.ActionNameAt(2) : motion0;
            foreach (var mode in new[] { "active", "ending" })
            {
                PrepareCleanState();
                _expressions.SetManualExpressions(new[] { expr0 }, false);
                if (_motion.HasAction(motion0)) _motion.PlayAction(motion0);
                Frame(true);
                var preExprText = string.Join("+", _expressions.ManualNames.ToArray());
                var preMotion = _motion.CurrentAction;
                var preMouth = _bridge.Get("ParamMouthForm");
                var preBrow = _bridge.Get("ParamBrowLY");
                var preset = MakeParamPreset(_host.CurrentId, "p_entry_guard_" + mode,
                    new CustomPresetParam
                    {
                        id = "ParamMouthForm",
                        value = preMouth > 0.5f ? 0.1f : 0.87f
                    },
                    new CustomPresetParam
                    {
                        id = "ParamBrowLY",
                        value = preBrow > 0.5f ? 0.05f : 0.67f
                    });
                preset.fade = 0.4f;
                preset.expressionNames = new List<string> { expr1 };
                preset.motionName = motion1;
                var applied = _runner.Apply(preset);
                Frame(true);
                var wasActive = applied && _runner.IsActive && _runner.ActivePresetId == preset.id;
                var wasEnding = true;
                if (mode == "ending")
                {
                    _runner.End("manual");
                    wasEnding = _runner.IsEnding;
                }

                var began = _runner.BeginPreviewSession();
                var previewOk = began && _runner.IsPreviewSessionActive && !_runner.IsActive;
                if (_runner.IsPreviewSessionActive)
                {
                    _runner.EndPreviewSession(true);
                }

                _now += 1.4f;
                Frame(true);
                var noLayer = !_runner.IsActive && !_runner.IsPreviewSessionActive
                    && !_runner.IsCleaningUp && !_runner.HasPresetLayer;
                var exprOk = string.Join("+", _expressions.ManualNames.ToArray()) == preExprText;
                var motionOk = _motion.CurrentAction == preMotion;
                var paramOk = Mathf.Abs(_bridge.Get("ParamMouthForm") - preMouth) < 0.03f
                    && Mathf.Abs(_bridge.Get("ParamBrowLY") - preBrow) < 0.03f;
                Check(report, "entryGuard.beginPreview." + mode, "True|True|True|True|True",
                    (wasActive + "|" + wasEnding + "|" + previewOk + "|" + noLayer + "|"
                        + (exprOk && motionOk && paramOk)).ToString());
            }

            _motion.Play(0);
            PrepareCleanState();
        }

        private static void RunEndCleanupCases(TestReport report)
        {
            var exprName = string.Empty;
            for (var i = 0; i < _expressions.Names.Count; i++)
            {
                if (_expressions.Names[i] == "爱心眼")
                {
                    exprName = _expressions.Names[i];
                    break;
                }
            }
            if (string.IsNullOrEmpty(exprName) || _motion.ActionCount < 2)
            {
                Check(report, "endCleanup.setup", "True", "False");
                return;
            }

            var motionName = _motion.HasAction("狗尾草切换出来")
                ? "狗尾草切换出来"
                : _motion.ActionNameAt(1);
            foreach (var mode in new[] { "normalEnd", "previewWithin1_2s" })
            {
                PrepareCleanState();
                _expressions.SetManualExpressions(new string[0], false);
                _motion.Play(0);
                _now += 0.5f;
                Frame(false);
                var baseline = CaptureAllModelParams();
                var preExprText = string.Join("+", _expressions.ManualNames.ToArray());
                var preMotion = _motion.CurrentAction;
                var preset = MakeParamPreset(_host.CurrentId, "p_end_cleanup_" + mode,
                    new CustomPresetParam { id = "ParamMouthForm", value = 0.37f },
                    new CustomPresetParam { id = "ParamBrowLY", value = 0.53f });
                preset.expressionNames = new List<string> { exprName };
                preset.motionName = motionName;
                preset.fade = 0.3f;
                var applied = _runner.Apply(preset);
                Frame(false);
                StepActiveMotion(0.3f);
                Frame(false);
                var active = applied && _runner.IsActive && _runner.ActivePresetId == preset.id;
                var drivenIds = new List<string>(_expressions.ActiveExpressionParameterIds);
                var nonCommon = false;
                for (var i = 0; i < drivenIds.Count; i++)
                {
                    var common = false;
                    for (var j = 0; j < CustomPresetCatalog.CommonParamIds.Length; j++)
                    {
                        if (CustomPresetCatalog.CommonParamIds[j] == drivenIds[i])
                        {
                            common = true;
                            break;
                        }
                    }

                    if (!common)
                    {
                        nonCommon = true;
                        break;
                    }
                }

                var activeValues = CaptureAllModelParams();
                if (mode == "normalEnd")
                {
                    _runner.End("manual");
                    _now += 0.45f;
                    Frame(false);
                    Check(report, "endCleanup.normalEnd.start", "True|True|True|True",
                        (active + "|" + (drivenIds.Count > 0) + "|" + nonCommon + "|"
                            + (!_runner.IsActive)).ToString());
                    Check(report, "endCleanup.normalEnd.cleanup", "True|True",
                        (_expressions.HasManualCleanupForTest + "|" + _runner.IsCleaningUp).ToString());
                }
                else
                {
                    _runner.End("manual");
                    _now += 0.4f;
                    Frame(false);
                    var began = _runner.BeginPreviewSession();
                    Check(report, "endCleanup.previewWithin1_2s.start", "True|True|True|True",
                        (active + "|" + (drivenIds.Count > 0) + "|" + nonCommon + "|" + began).ToString());
                    Check(report, "endCleanup.previewWithin1_2s.preserved", "True|True",
                        (_expressions.HasManualCleanupForTest + "|" + _runner.IsCleaningUp).ToString());
                }

                ApplyParameterValues(activeValues);
                ApplyBlinkForTest();
                _now += 0.05f;
                Frame(false);
                var drivenDelta = MaxModelDeltaForIds(baseline, drivenIds);
                var rollbackOk = drivenDelta < 0.03f;
                if (mode == "previewWithin1_2s" && _runner.IsPreviewSessionActive)
                {
                    _runner.EndPreviewSession(true);
                }

                _now += 1.4f;
                Frame(false);
                var maxId = string.Empty;
                var fullDelta = MaxAllModelDelta(baseline, out maxId);
                var noState = !_runner.IsActive && !_runner.IsPreviewSessionActive
                    && !_runner.IsCleaningUp && !_runner.HasPresetLayer
                    && !_expressions.HasManualCleanupForTest;
                var exprOk = string.Join("+", _expressions.ManualNames.ToArray()) == preExprText;
                var motionOk = _motion.CurrentAction == preMotion;
                Check(report, "endCleanup." + mode + ".restore", "True|True|True|True",
                    (rollbackOk + "|" + (fullDelta < 0.03f) + "|" + noState + "|"
                        + (exprOk && motionOk)).ToString());
            }

            PrepareCleanState();
        }

        private static void ApplyBlinkForTest()
        {
            var model = _host != null ? _host.CurrentModel : null;
            var blink = model != null ? model.GetComponent<CubismEyeBlinkController>() : null;
            if (blink == null) return;
            blink.Refresh();
            blink.OnLateUpdate();
        }

        private static void StepActiveMotion(float dt)
        {
            var sampler = _motion != null ? _motion.RuntimeSampler : null;
            if (sampler == null || _bridge == null) return;
            sampler.Step(dt,
                id =>
                {
                    var parameter = _bridge.Find(id);
                    return parameter != null ? (float?)parameter.Value : null;
                },
                (id, value) =>
                {
                    var parameter = _bridge.Find(id);
                    if (parameter != null) _bridge.SetRaw(parameter, value);
                });
        }

        private static Dictionary<string, float> CaptureAllModelParams()
        {
            var values = new Dictionary<string, float>(StringComparer.Ordinal);
            var model = _host != null ? _host.CurrentModel : null;
            if (model == null || model.Parameters == null) return values;
            for (var i = 0; i < model.Parameters.Length; i++)
            {
                var parameter = model.Parameters[i];
                if (parameter == null || string.IsNullOrEmpty(parameter.Id)) continue;
                values[parameter.Id] = parameter.Value;
            }

            return values;
        }

        private static void ApplyParameterValues(Dictionary<string, float> values)
        {
            if (values == null) return;
            foreach (var pair in values)
            {
                var parameter = _bridge.Find(pair.Key);
                if (parameter != null)
                {
                    _bridge.SetRaw(parameter, pair.Value);
                }
            }
        }

        private static float MaxModelDeltaForIds(Dictionary<string, float> baseline, List<string> ids)
        {
            var max = 0f;
            if (baseline == null || ids == null) return max;
            for (var i = 0; i < ids.Count; i++)
            {
                var parameter = _bridge.Find(ids[i]);
                float old;
                if (parameter == null || !baseline.TryGetValue(ids[i], out old)) continue;
                var delta = Mathf.Abs(parameter.Value - old);
                if (delta > max) max = delta;
            }

            return max;
        }

        private static float MaxAllModelDelta(Dictionary<string, float> baseline, out string maxId)
        {
            var max = 0f;
            maxId = string.Empty;
            if (baseline == null) return max;
            foreach (var pair in baseline)
            {
                var parameter = _bridge.Find(pair.Key);
                if (parameter == null) continue;
                var delta = Mathf.Abs(parameter.Value - pair.Value);
                if (delta > max)
                {
                    max = delta;
                    maxId = pair.Key;
                }
            }

            return max;
        }

        private static void RunStepOrderCases(TestReport report, string tag, bool external)
        {
            PrepareCleanState();
            _runner.End("order_base");
            ClearRunner();
            var baseSteps = new List<string>();
            PetFinalApply.StepObserverForTest = baseSteps.Add;
            _finalApply.OnLateUpdate();
            PetFinalApply.StepObserverForTest = null;
            if (external)
            {
                PetFinalApply.StepObserverForTest = baseSteps.Add;
                _finalApply.ApplyExternalLateFrame();
                PetFinalApply.StepObserverForTest = null;
            }
            var preset = MakeParamPreset("", "p_order",
                new CustomPresetParam { id = "ParamBrowLY", value = 0.33f });
            preset.modelId = _host.CurrentId;
            _runner.Apply(preset);
            var activeMain = new List<string>();
            PetFinalApply.StepObserverForTest = activeMain.Add;
            _finalApply.OnLateUpdate();
            PetFinalApply.StepObserverForTest = null;
            var activeExternal = new List<string>();
            if (external)
            {
                PetFinalApply.StepObserverForTest = activeExternal.Add;
                _finalApply.ApplyExternalLateFrame();
                PetFinalApply.StepObserverForTest = null;
            }
            var mainExpected = new List<string>
            {
                "physicsInputs", "expression", "mouth", "smile", "pokeFx", "sleep",
                "preview", "preset", "shadow"
            };
            if (external)
            {
                mainExpected = new List<string>
                {
                    "physicsInputs", "expression", "mouth", "smile", "pokeFx", "sleep",
                    "preview", "preset", "shadow"
                };
            }
            var mainOk = string.Join(">", activeMain) == string.Join(">", mainExpected);
            var externalOk = !external || string.Join(">", activeExternal)
                == "external:idleMotion>external:gaze>external:idleActions>preset";
            var baseOrderOk = external
                ? string.Join(">", baseSteps) ==
                  "physicsInputs>expression>mouth>smile>pokeFx>sleep>preview>shadow"
                  + ">external:idleMotion>external:gaze>external:idleActions"
                : string.Join(">", baseSteps) ==
                  "physicsInputs>expression>mouth>smile>pokeFx>sleep>preview>shadow";
            Check(report, "order.main." + tag, mainOk && baseOrderOk,
                "actual=" + string.Join(">", activeMain)
                + " base=" + string.Join(">", baseSteps));
            if (external)
            {
                Check(report, "order.external." + tag, "True|external:idleMotion>external:gaze>external:idleActions>preset",
                    externalOk + "|" + string.Join(">", activeExternal));
            }
            _runner.End("order");
            ClearRunner();
            PrepareCleanState();
        }

        private static void RunMissingFixtureCase(TestReport report, string startName)
        {
            var root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            var samples = Path.Combine(Application.dataPath,
                "Live2D", "Cubism", "Samples", "Models");
            var result = "none";
            var ok = false;
            RuntimeLoadedModel loaded = null;
            GameObject probeGo = null;
            try
            {
                foreach (var name in new[] { "Natori", "Clipping", "Koharu", "Mao", "Rice" })
                {
                    var dir = Path.Combine(samples, name);
                    if (!Directory.Exists(dir)) continue;
                    var model3 = Directory.GetFiles(dir, "*.model3.json",
                        SearchOption.TopDirectoryOnly).FirstOrDefault();
                    if (string.IsNullOrEmpty(model3)) continue;
                    RuntimeLoadedModel candidate = null;
                    try
                    {
                        candidate = RuntimeModelLoader.Load(dir, model3, null, null);
                    }
                    catch (Exception e)
                    {
                        Debug.Log("CI_TUNE_CAP missingFixture fail name=" + name
                            + " reason=" + e.GetType().Name + ": " + e.Message);
                        continue;
                    }
                    if (candidate == null || candidate.Model == null)
                    {
                        if (candidate != null && candidate.Root != null)
                        {
                            UnityEngine.Object.DestroyImmediate(candidate.Root);
                        }
                        continue;
                    }
                    probeGo = new GameObject("P16CapProbe");
                    var probeBridge = probeGo.AddComponent<ParamBridge>();
                    probeBridge.BindModel(candidate.Model);
                    var supported = 0;
                    var missing = 0;
                    foreach (var spec in CustomPresetCatalog.ParamSpecs)
                    {
                        if (probeBridge.Find(spec.Id) != null) supported++;
                        else missing++;
                    }
                    Debug.Log("CI_TUNE_CAP model=missingFixture name=" + name
                        + " params=" + candidate.Model.Parameters.Length
                        + " supported=" + supported + " missing=" + missing);
                    UnityEngine.Object.DestroyImmediate(probeGo);
                    probeGo = null;
                    if (supported > 0 && supported < CustomPresetCatalog.ParamSpecs.Length)
                    {
                        loaded = candidate;
                        candidate = null;
                        result = name + "|" + supported + "|" + missing;
                        ok = true;
                        break;
                    }
                    if (candidate.Root != null) UnityEngine.Object.DestroyImmediate(candidate.Root);
                }
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
            finally
            {
                if (loaded != null && loaded.Root != null)
                {
                    UnityEngine.Object.DestroyImmediate(loaded.Root);
                }
                if (probeGo != null) UnityEngine.Object.DestroyImmediate(probeGo);
            }
            AddCase(report, "capability.missingFixture", "partial model", result, ok);
        }

        private static void RunQualityReloadCase(TestReport report, string dafeiyu, string dafeiyuModel3)
        {
            // 画质内部重载：预设 active 时由 SettingsPanel 的 ModelChanged 链路取消，不写回旧目标。
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            EditorSceneManager.OpenScene("Assets/Scenes/PetPortrait.unity", OpenSceneMode.Single);
            var host = UnityEngine.Object.FindObjectOfType<ModelHost>();
            var panel = UnityEngine.Object.FindObjectOfType<SettingsPanel>();
            if (host == null || panel == null)
            {
                AddCase(report, "quality.setup", "host+panel", "null", false);
                return;
            }
            host.EnsureBuiltInModel();
            host.CaptureBuiltInControllers();
            var runner = host.GetComponent<PetPresetRunner>();
            if (runner == null) runner = host.gameObject.AddComponent<PetPresetRunner>();
            InvokePrivate(panel, "Awake");
            InvokePrivate(panel, "Start");
            var bridge = host.GetComponent<ParamBridge>();
            var finalApply = host.GetComponent<PetFinalApply>();
            var loaded = host.LoadForTest(dafeiyu, dafeiyuModel3, "p16-quality", "P16Quality");
            if (!loaded || host.CurrentModel == null || finalApply == null)
            {
                AddCase(report, "quality.load", "True", loaded.ToString(), false);
                return;
            }
            runner.SetClockForTest(() => _now);
            _now = 100f;
            var modelsRoot = Path.Combine(Application.persistentDataPath, "models");
            var qualityId = "p16-quality";
            var qualityDir = Path.Combine(modelsRoot, qualityId);
            try
            {
                if (Directory.Exists(qualityDir)) Directory.Delete(qualityDir, true);
                CopyDirectory(dafeiyu, qualityDir);
                File.WriteAllText(Path.Combine(qualityDir, "meta.json"),
                    JsonUtility.ToJson(new QualityModelMeta
                    {
                        id = qualityId,
                        displayName = "P16Quality",
                        model3 = Path.GetFileName(dafeiyuModel3)
                    }, true), new UTF8Encoding(false));
                bridge.TrySet("ParamMouthForm", 0.03f);
                var preset = MakeParamPreset(qualityId, "p_quality",
                    new CustomPresetParam { id = "ParamMouthForm", value = 0.73f },
                    new CustomPresetParam { id = "ParamAngleX", value = 13f });
                var applied = runner.Apply(preset);
                _now += 0.1f;
                finalApply.OnLateUpdate();
                var activeValue = bridge.Get("ParamMouthForm");
                var wasActive = runner.IsActive
                    && Mathf.Abs(activeValue - 0.73f) < 0.03f;
                SettingsStore.Current.quality = SettingsStore.Current.quality == 0 ? 1 : 0;
                SettingsStore.Save();
                var reload = typeof(SettingsPanel).GetMethod("ReloadExternalForQuality",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                var threw = false;
                try
                {
                    if (reload != null) reload.Invoke(panel, null);
                }
                catch (Exception e)
                {
                    threw = true;
                    Debug.Log("CI_TUNE_QUALITY exception=" + e.GetType().Name + ": " + e.Message);
                }
                _now += 0.2f;
                finalApply.OnLateUpdate();
                var cancelled = !runner.IsActive && !runner.IsCleaningUp
                    && Mathf.Abs(bridge.Get("ParamMouthForm") - 0.73f) > 0.03f;
                Check(report, "quality.reloadCancelsPreset", "True|True|True|True",
                    (applied && wasActive) + "|" + (!threw) + "|" + cancelled + "|"
                    + (!runner.HasPresetLayer));

                var previewPreset = MakeParamPreset(qualityId, "p_quality_preview",
                    new CustomPresetParam { id = "ParamMouthForm", value = 0.42f });
                var previewBegan = runner.BeginPreviewSession();
                var previewApplied = previewBegan && runner.ApplyPreviewDraft(previewPreset, false);
                _now += 0.1f;
                finalApply.OnLateUpdate();
                var previewActive = previewApplied && runner.IsPreviewSessionActive
                    && runner.IsActive
                    && Mathf.Abs(bridge.Get("ParamMouthForm") - 0.42f) < 0.03f;
                SettingsStore.Current.quality = SettingsStore.Current.quality == 0 ? 1 : 0;
                SettingsStore.Save();
                var threwPreview = false;
                try
                {
                    if (reload != null) reload.Invoke(panel, null);
                }
                catch (Exception e)
                {
                    threwPreview = true;
                    Debug.Log("CI_TUNE_QUALITY exception=" + e.GetType().Name + ": " + e.Message);
                }
                _now += 0.2f;
                finalApply.OnLateUpdate();
                var previewCancelled = !runner.IsPreviewSessionActive && !runner.IsActive
                    && !runner.HasPresetLayer;
                Check(report, "quality.reloadCancelsPreview", "True|True|True",
                    previewActive + "|" + (!threwPreview) + "|" + previewCancelled);
            }
            finally
            {
                if (Directory.Exists(qualityDir)) Directory.Delete(qualityDir, true);
            }
            runner.ClearClockForTest();
        }

        [Serializable]
        private sealed class QualityModelMeta
        {
            public string id;
            public string displayName;
            public string model3;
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

        private static CustomPreset MakeParamPreset(string modelId, string id,
            params CustomPresetParam[] parameters)
        {
            var preset = new CustomPreset
            {
                id = id,
                name = id,
                modelId = modelId,
                duration = 30f,
                fade = 0f,
                @params = parameters != null
                    ? new List<CustomPresetParam>(parameters)
                    : new List<CustomPresetParam>()
            };
            return preset;
        }

        private static void Frame(bool external)
        {
            _now += 0.05f;
            _finalApply.OnLateUpdate();
            if (external)
            {
                _finalApply.ApplyExternalLateFrame();
            }
        }

        private static void PrepareCleanState()
        {
            _mouth.ClearTalkForTest();
            _expressions.ConfigureSmile(false, 0f, 0f, 0f);
            _expressions.ClearManualExpressions();
            _expressions.CancelFlash();
            _motion.Play(0);
            _gaze.SetGazeForTest(Vector2.zero, false);
            _gaze.ClearRuaTarget();
            _sleep.ForceStage("awake");
            _bridge.ResetToDefault("ParamMouthOpenY");
            _bridge.ResetToDefault("ParamMouthForm");
            _bridge.ResetToDefault("ParamEyeLOpen");
            _bridge.ResetToDefault("ParamEyeROpen");
            _bridge.ResetToDefault("ParamEyeBallX");
            _bridge.ResetToDefault("ParamEyeBallY");
            _bridge.ResetToDefault("ParamBrowLY");
            _bridge.ResetToDefault("ParamBrowRY");
            _bridge.ResetToDefault("ParamAngleX");
            _bridge.ResetToDefault("ParamAngleY");
            _bridge.ResetToDefault("ParamAngleZ");
        }

        private static void ClearRunner()
        {
            if (_runner == null) return;
            if (_runner.IsActive)
            {
                _runner.End("clear");
            }
            if (_runner.HasPresetLayer)
            {
                _now += 1.4f;
                _finalApply.OnLateUpdate();
                if (_host != null && _host.IsExternalLoaded)
                {
                    _finalApply.ApplyExternalLateFrame();
                }
            }
        }

        private static bool TryGetPrePresetBase(this PetPresetRunner runner, string id, out float value)
        {
            value = 0f;
            if (runner == null) return false;
            var method = typeof(PetPresetRunner).GetMethod("TryGetPrePresetBaseValue",
                BindingFlags.Instance | BindingFlags.Public);
            if (method == null) return false;
            var args = new object[] { id, 0f };
            var ok = (bool)method.Invoke(runner, args);
            value = (float)args[1];
            return ok;
        }

        private static object InvokePrivate(object target, string method, params object[] args)
        {
            if (target == null) return null;
            var info = target.GetType().GetMethod(method,
                BindingFlags.Instance | BindingFlags.NonPublic);
            if (info == null) return null;
            try
            {
                return info.Invoke(target, args);
            }
            catch (TargetInvocationException e)
            {
                Debug.LogWarning("CI_M6PARAMS invoke " + method + " fail=" + e.InnerException);
                return null;
            }
        }

        private static void EnsureComponents(GameObject root)
        {
            if (root.GetComponent<ParamBridge>() == null) root.AddComponent<ParamBridge>();
            if (root.GetComponent<MouthSync>() == null) root.AddComponent<MouthSync>();
            if (root.GetComponent<PetGaze>() == null) root.AddComponent<PetGaze>();
            if (root.GetComponent<PetExpressions>() == null) root.AddComponent<PetExpressions>();
            if (root.GetComponent<PetIdleMotion>() == null) root.AddComponent<PetIdleMotion>();
            if (root.GetComponent<PetPokeFx>() == null) root.AddComponent<PetPokeFx>();
            if (root.GetComponent<PetSleep>() == null) root.AddComponent<PetSleep>();
            if (root.GetComponent<PetShadow>() == null) root.AddComponent<PetShadow>();
            if (root.GetComponent<PetFinalApply>() == null) root.AddComponent<PetFinalApply>();
            if (root.GetComponent<PetInteract>() == null) root.AddComponent<PetInteract>();
            if (root.GetComponent<PetIdleActions>() == null) root.AddComponent<PetIdleActions>();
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

        private static void AddCase(TestReport report, string name, string expected,
            string actual, bool pass)
        {
            report.cases.Add(new TestCase
            {
                name = name,
                expected = expected,
                actual = actual,
                pass = pass
            });
        }
    }
}
