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
    /// <summary>
    /// M6 P1-1/P1-2 自检：预设数据结构/清洗/目录解析，以及 Runner 状态机/快照/恢复/单写入层。
    /// </summary>
    public static class M6PresetSelfTest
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

        public static void Run()
        {
            var outDir = Path.Combine(Application.dataPath, "..", "Logs", "ci");
            Directory.CreateDirectory(outDir);
            var workDir = Path.Combine(outDir, "m6-preset-tests");
            if (Directory.Exists(workDir)) Directory.Delete(workDir, true);
            Directory.CreateDirectory(workDir);
            Report.startedAt = DateTime.UtcNow.ToString("o");
            Report.workDir = workDir;
            Report.cases.Clear();

            SettingsStore.SetFilePathForTest(Path.Combine(workDir, "settings.json"));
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
                    RunRuntimeCases(Report, workDir, instance, dafeiyu, weian);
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

            var jsonPath = Path.Combine(outDir, "m6-preset-selftest.json");
            File.WriteAllText(jsonPath, JsonUtility.ToJson(Report, true), new UTF8Encoding(false));
            Debug.Log("CI_M6PRESET_SELFTEST json=" + jsonPath
                + " total=" + Report.cases.Count
                + " passed=" + Report.passed + " failed=" + Report.failed);
            if (Report.failed > 0)
            {
                foreach (var item in Report.cases)
                {
                    if (item.pass) continue;
                    Debug.LogError("CI_M6PRESET_FAIL " + item.name
                        + " expected=" + item.expected + " actual=" + item.actual);
                }

                if (Application.isBatchMode) EditorApplication.Exit(2);
                return;
            }

            Debug.Log("CI_M6PRESET_RESULT ok=True");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }

        // ---------------------------------------------------------------- P1-1 数据/目录

        private static void RunDataCases(TestReport report, string workDir)
        {
            var defaults = SettingsStore.CreateDefaults();
            Check(report, "data.defaultsEmpty", "0", defaults.customPresets.Count.ToString());

            var jsonPath = Path.Combine(workDir, "roundtrip.json");
            var settings = new PetSettings();
            settings.customPresets.Add(new CustomPreset
            {
                id = "p_roundtrip",
                name = "害羞招手",
                modelId = "import-729d014a",
                expressionNames = new List<string> { "害羞", "＞＜" },
                motionName = "竖手指切出来动画",
                duration = 10f,
                fade = 0.25f,
                createdAt = 1765800000000L,
                idleEnabled = true,
                @params = new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "ParamMouthForm", value = 0.35f },
                    new CustomPresetParam { id = "ParamBrowLY", value = 0.4f }
                }
            });
            SettingsStore.SaveTo(settings, jsonPath);
            var rawJson = File.ReadAllText(jsonPath);
            var loaded = SettingsStore.LoadFrom(jsonPath);
            var loadedPreset = loaded.customPresets.Count > 0 ? loaded.customPresets[0] : null;
            Check(report, "data.roundtripId", "p_roundtrip", loadedPreset != null ? loadedPreset.id : "null");
            Check(report, "data.roundtripName", "害羞招手", loadedPreset != null ? loadedPreset.name : "null");
            Check(report, "data.roundtripModel", "import-729d014a",
                loadedPreset != null ? loadedPreset.modelId : "null");
            Check(report, "data.roundtripExpr", "害羞+＞＜",
                loadedPreset != null ? string.Join("+", loadedPreset.expressionNames.ToArray()) : "null");
            Check(report, "data.roundtripMotion", "竖手指切出来动画",
                loadedPreset != null ? loadedPreset.motionName : "null");
            Check(report, "data.roundtripDuration", "10", loadedPreset != null
                ? loadedPreset.duration.ToString("0.##") : "null");
            Check(report, "data.roundtripFade", "0.25", loadedPreset != null
                ? loadedPreset.fade.ToString("0.##") : "null");
            Check(report, "data.roundtripParams", "2", loadedPreset != null
                ? loadedPreset.@params.Count.ToString() : "null");
            Check(report, "data.roundtripParamValue", "0.35", loadedPreset != null && loadedPreset.@params.Count > 0
                ? loadedPreset.@params[0].value.ToString("0.##") : "null");
            Check(report, "data.roundtripIdleEnabled", "True",
                (loadedPreset != null && loadedPreset.idleEnabled).ToString());
            Check(report, "data.defaultIdleEnabled", "False", new CustomPreset().idleEnabled.ToString());
            Check(report, "data.jsonUsesParamsArray", "True", rawJson.Contains("\"params\"").ToString());

            var legacyPath = Path.Combine(workDir, "legacy.json");
            File.WriteAllText(legacyPath, "{\"autoMode\":true,\"manualMotion\":\"脱捕\"}", new UTF8Encoding(false));
            var legacy = SettingsStore.LoadFrom(legacyPath);
            Check(report, "data.legacyMissingField", "0|True", legacy.customPresets.Count + "|"
                + (legacy.customPresets != null));

            var legacyPresetPath = Path.Combine(workDir, "legacy-preset.json");
            File.WriteAllText(legacyPresetPath,
                "{\"customPresets\":[{\"id\":\"p_legacy\",\"name\":\"旧预设\",\"modelId\":\"m\",\"duration\":10,\"fade\":0.25}]}",
                new UTF8Encoding(false));
            var legacyPreset = SettingsStore.LoadFrom(legacyPresetPath);
            Check(report, "data.legacyPresetIdleEnabled", "1|False",
                legacyPreset.customPresets.Count + "|"
                + (legacyPreset.customPresets.Count > 0
                    && legacyPreset.customPresets[0].idleEnabled).ToString());

            var dirty = new PetSettings();
            dirty.customPresets = new List<CustomPreset>
            {
                null,
                new CustomPreset { id = "bad id", modelId = "m", name = "x" },
                new CustomPreset { id = "", modelId = "m", name = "emptyId" },
                new CustomPreset { id = "p_dup", modelId = "m", name = "first" },
                new CustomPreset { id = "p_dup", modelId = "m", name = "second" },
                new CustomPreset { id = "p_badmodel", modelId = "bad/model", name = "badModel" },
                new CustomPreset
                {
                    id = "p_clean",
                    modelId = "  import-a  ",
                    name = "",
                    expressionNames = new List<string> { " 脸红 ", "脸红", "", null },
                    motionName = " IDLE ",
                    duration = float.NaN,
                    fade = float.NaN,
                    createdAt = -5,
                    idleEnabled = true,
                    @params = new List<CustomPresetParam>
                    {
                        new CustomPresetParam { id = "ParamMouthForm", value = 0.2f },
                        new CustomPresetParam { id = "ParamMouthForm", value = 0.4f },
                        new CustomPresetParam { id = "key7", value = 1f },
                        new CustomPresetParam { id = "ParamBrowLY", value = float.NaN },
                        new CustomPresetParam { id = "ParamBrowRY", value = -0.3f }
                    }
                },
                new CustomPreset
                {
                    id = "p_bounds",
                    modelId = "",
                    name = new string('名', 30),
                    expressionNames = Enumerable.Range(0, 20).Select(i => "e" + i).ToList(),
                    motionName = "motion",
                    duration = 1f,
                    fade = 5f,
                    createdAt = 1,
                    @params = new List<CustomPresetParam>
                    {
                        new CustomPresetParam { id = "ParamBrowLAngle", value = 0.1f }
                    }
                },
                new CustomPreset
                {
                    id = "p_duration",
                    modelId = "m",
                    name = "duration",
                    duration = 100f,
                    fade = -3f
                },
                new CustomPreset
                {
                    id = "p_manual",
                    modelId = "m",
                    name = "manual",
                    duration = 0f,
                    fade = 0f
                }
            };
            SettingsStore.Clamp(dirty);
            Check(report, "data.clampCount", "5", dirty.customPresets.Count.ToString());
            Check(report, "data.clampDropBadId", "False",
                dirty.customPresets.Any(p => p.id == "bad id" || p.id == "").ToString());
            Check(report, "data.clampDupKeepFirst", "first", dirty.customPresets
                .First(p => p.id == "p_dup").name);
            Check(report, "data.clampDropBadModel", "False",
                dirty.customPresets.Any(p => p.id == "p_badmodel").ToString());
            var clean = dirty.customPresets.First(p => p.id == "p_clean");
            Check(report, "data.clampModelTrim", "import-a", clean.modelId);
            Check(report, "data.clampNameFallback", "未命名预设", clean.name);
            Check(report, "data.clampExprDedupe", "脸红", string.Join("+", clean.expressionNames.ToArray()));
            Check(report, "data.clampIdleMotionCleared", "", clean.motionName);
            Check(report, "data.clampDurationNaN", "10", clean.duration.ToString("0.##"));
            Check(report, "data.clampFadeNaN", "0.25", clean.fade.ToString("0.##"));
            Check(report, "data.clampCreatedAt", "0", clean.createdAt.ToString());
            var paramMap = clean.@params.ToDictionary(p => p.id, p => p.value);
            Check(report, "data.clampParamWhitelist", "2", clean.@params.Count.ToString());
            Check(report, "data.clampParamDedupeLast", "0.4",
                paramMap.ContainsKey("ParamMouthForm") ? paramMap["ParamMouthForm"].ToString("0.##") : "missing");
            Check(report, "data.clampParamNaN", "False", paramMap.ContainsKey("ParamBrowLY").ToString());
            Check(report, "data.clampParamBrowRY", "-0.3",
                paramMap.ContainsKey("ParamBrowRY") ? paramMap["ParamBrowRY"].ToString("0.##") : "missing");
            var bounds = dirty.customPresets.First(p => p.id == "p_bounds");
            Check(report, "data.clampNameTruncate", "20", bounds.name.Length.ToString());
            Check(report, "data.clampExprCap", "12", bounds.expressionNames.Count.ToString());
            Check(report, "data.clampDurationMinAuto", "2", bounds.duration.ToString("0.##"));
            Check(report, "data.clampFadeMax", "2", bounds.fade.ToString("0.##"));
            Check(report, "data.clampDurationMax", "60", dirty.customPresets
                .First(p => p.id == "p_duration").duration.ToString("0.##"));
            Check(report, "data.clampFadeMin", "0", dirty.customPresets
                .First(p => p.id == "p_duration").fade.ToString("0.##"));
            Check(report, "data.clampManualDuration", "0", dirty.customPresets
                .First(p => p.id == "p_manual").duration.ToString("0.##"));
            Check(report, "data.clampIdleEnabledKept", "True|False",
                clean.idleEnabled + "|" + bounds.idleEnabled);

            var idleCandidates = CustomPresetCatalog.GetIdleCandidates(new List<CustomPreset>
            {
                new CustomPreset
                {
                    id = "p_c_off", modelId = "A", idleEnabled = false,
                    @params = new List<CustomPresetParam>
                    {
                        new CustomPresetParam { id = "ParamMouthForm", value = 0.5f }
                    }
                },
                new CustomPreset
                {
                    id = "p_c_on", modelId = "A", idleEnabled = true,
                    @params = new List<CustomPresetParam>
                    {
                        new CustomPresetParam { id = "ParamMouthForm", value = 0.5f }
                    }
                },
                new CustomPreset
                {
                    id = "p_c_model", modelId = "B", idleEnabled = true,
                    @params = new List<CustomPresetParam>
                    {
                        new CustomPresetParam { id = "ParamMouthForm", value = 0.5f }
                    }
                },
                new CustomPreset
                {
                    id = "p_c_missing", modelId = "A", idleEnabled = true,
                    expressionNames = new List<string> { "不存在" },
                    motionName = "不存在动作"
                },
                new CustomPreset
                {
                    id = "p_c_partial", modelId = "A", idleEnabled = true,
                    expressionNames = new List<string> { "不存在" },
                    @params = new List<CustomPresetParam>
                    {
                        new CustomPresetParam { id = "ParamMouthForm", value = 0.5f }
                    }
                }
            }, "A", new List<string> { "e1" }, new List<string>(), new List<string> { "ParamMouthForm" });
            Check(report, "catalog.idleCandidates", "2|p_c_on+p_c_partial",
                idleCandidates.Count + "|"
                + string.Join("+", idleCandidates.Select(p => p.id).ToArray()));
            var noCandidates = CustomPresetCatalog.GetIdleCandidates(new List<CustomPreset>
            {
                new CustomPreset
                {
                    id = "p_c_none", modelId = "A", idleEnabled = true,
                    @params = new List<CustomPresetParam>
                    {
                        new CustomPresetParam { id = "ParamMouthForm", value = 0.5f }
                    }
                }
            }, "A", new List<string>(), new List<string>(), new List<string>());
            Check(report, "catalog.idleCandidatesEmpty", "0", noCandidates.Count.ToString());

            Check(report, "catalog.whitelistIds", "31", CustomPresetCatalog.AllowedParamIds.Length.ToString());
            Check(report, "catalog.sliders", "4", CustomPresetCatalog.Sliders.Length.ToString());
            Check(report, "catalog.sliderParamCount", "1|2|2|2",
                CustomPresetCatalog.Sliders[0].ParamIds.Length + "|"
                + CustomPresetCatalog.Sliders[1].ParamIds.Length + "|"
                + CustomPresetCatalog.Sliders[2].ParamIds.Length + "|"
                + CustomPresetCatalog.Sliders[3].ParamIds.Length);
            Check(report, "catalog.allowedMouth", "True",
                CustomPresetCatalog.IsAllowedParamId("ParamMouthForm").ToString());
            Check(report, "catalog.rejectKey7", "False",
                CustomPresetCatalog.IsAllowedParamId("key7").ToString());
            Check(report, "catalog.ratioToValue", "0|-1|1|0.5",
                F4(CustomPresetCatalog.RatioToValue(0f, -1f, 0f, 1f)) + "|"
                + F4(CustomPresetCatalog.RatioToValue(-1f, -1f, 0f, 1f)) + "|"
                + F4(CustomPresetCatalog.RatioToValue(1f, -1f, 0f, 1f)) + "|"
                + F4(CustomPresetCatalog.RatioToValue(0.5f, -1f, 0f, 1f)));
            Check(report, "catalog.ratioAsymmetric", "0.2|-0.5",
                F4(CustomPresetCatalog.RatioToValue(0.5f, 0f, 0f, 0.4f)) + "|"
                + F4(CustomPresetCatalog.RatioToValue(-0.5f, -1f, 0f, 1f)));
            Check(report, "catalog.ratioNaN", "0",
                F4(CustomPresetCatalog.RatioToValue(float.NaN, -1f, 0f, 1f)));
            Check(report, "catalog.valueToRatio", "0.5|-0.3|-1|1",
                F4(CustomPresetCatalog.ValueToRatio(0.5f, -1f, 0f, 1f)) + "|"
                + F4(CustomPresetCatalog.ValueToRatio(-0.3f, -1f, 0f, 1f)) + "|"
                + F4(CustomPresetCatalog.ValueToRatio(-5f, -1f, 0f, 1f)) + "|"
                + F4(CustomPresetCatalog.ValueToRatio(5f, -1f, 0f, 1f)));
            Check(report, "catalog.valueToRatioInvalid", "0",
                F4(CustomPresetCatalog.ValueToRatio(0.5f, 1f, 1f, 1f)));

            var preset = new CustomPreset
            {
                id = "p_resolve",
                modelId = "m",
                expressionNames = new List<string> { "＞＜", "害羞", "不存在", "＞＜" },
                motionName = "动作A",
                @params = new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "ParamMouthForm", value = 0.4f },
                    new CustomPresetParam { id = "ParamBrowLY", value = 0.2f },
                    new CustomPresetParam { id = "ParamEyeLOpen", value = 0.5f },
                    new CustomPresetParam { id = "key7", value = 1f }
                }
            };
            var res = CustomPresetCatalog.Resolve(preset,
                new List<string> { "＞＜", "害羞" },
                new List<string> { "动作A" },
                new List<string> { "ParamMouthForm", "ParamBrowLY" });
            Check(report, "resolve.expr", "＞＜+害羞", string.Join("+", res.Expressions.ToArray()));
            Check(report, "resolve.motion", "动作A", res.MotionName);
            Check(report, "resolve.params", "2", res.Params.Count.ToString());
            Check(report, "resolve.missingExpr", "不存在", string.Join("+", res.MissingExpressions.ToArray()));
            Check(report, "resolve.missingParam", "ParamEyeLOpen",
                string.Join("+", res.MissingParams.ToArray()));
            Check(report, "resolve.hasApplicable", "True", res.HasApplicable.ToString());

            var exactOnly = CustomPresetCatalog.Resolve(new CustomPreset
            {
                id = "p_alias",
                modelId = "m",
                expressionNames = new List<string> { "脸红" }
            }, new List<string> { "害羞" }, new List<string>(), new List<string>());
            Check(report, "resolve.noAliasChain", "0|脸红",
                exactOnly.Expressions.Count + "|" + string.Join("+", exactOnly.MissingExpressions.ToArray()));

            var allMissing = CustomPresetCatalog.Resolve(new CustomPreset
            {
                id = "p_missing",
                modelId = "m",
                expressionNames = new List<string> { "X" },
                motionName = "Y",
                @params = new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "ParamMouthForm", value = 0.2f }
                }
            }, new List<string>(), new List<string> { "Z" }, new List<string>());
            Check(report, "resolve.allMissingUnapplicable", "False|True|True|True",
                allMissing.HasApplicable + "|" + allMissing.ExpressionsSpecified + "|"
                + allMissing.MotionSpecified + "|" + allMissing.ParamsSpecified);
            Check(report, "resolve.motionMissing", "Y", allMissing.MissingMotion);

            var filterList = new List<CustomPreset>
            {
                new CustomPreset { id = "p_a", modelId = "A", name = "a" },
                new CustomPreset { id = "p_b", modelId = "B", name = "b" },
                new CustomPreset { id = "p_a2", modelId = "A", name = "a2" }
            };
            var filtered = CustomPresetCatalog.ForModel(filterList, "A");
            Check(report, "filter.model", "p_a+p_a2",
                string.Join("+", filtered.Select(p => p.id).ToArray()));
        }

        // ---------------------------------------------------------------- P1-2 Runner

        private static void RunRuntimeCases(TestReport report, string workDir, GameObject instance, string dafeiyu, string weian)
        {
            EnsureComponents(instance);
            var host = instance.GetComponent<ModelHost>();
            if (host == null) host = instance.AddComponent<ModelHost>();
            var runner = instance.GetComponent<PetPresetRunner>();
            if (runner == null) runner = instance.AddComponent<PetPresetRunner>();
            var bridge = instance.GetComponent<ParamBridge>();
            var expressions = instance.GetComponent<PetExpressions>();
            var motion = instance.GetComponent<PetIdleMotion>();
            var sleep = instance.GetComponent<PetSleep>();
            var finalApply = instance.GetComponent<PetFinalApply>();
            var idleActions = instance.GetComponent<PetIdleActions>();
            if (idleActions == null) idleActions = instance.AddComponent<PetIdleActions>();

            var settings = SettingsStore.Current;
            settings.autoMode = true;
            settings.manualExpressions = new List<string>();
            settings.manualMotion = string.Empty;
            settings.smileEnabled = false;
            settings.smileMouth = 0f;
            settings.smileEyes = 0f;
            settings.smileBrow = 0f;

            host.CaptureBuiltInControllers();
            var dafeiyuModel3 = Directory.GetFiles(dafeiyu, "*.model3.json", SearchOption.AllDirectories).First();
            var weianModel3 = Directory.GetFiles(weian, "*.model3.json", SearchOption.AllDirectories).First();
            var loaded = host.SwitchToForTest(dafeiyu, dafeiyuModel3, "m6-dafeiyu", "M6DaFeiYu");
            Check(report, "runtime.loadDafeiyu", "True", loaded.ToString());
            if (!loaded || host.CurrentModel == null)
            {
                return;
            }

            Check(report, "runtime.modelParamsDafeiyu", "31", CountModelParams(host.CurrentModel).ToString());
            var weianParamsOk = false;
            host.SwitchToForTest(weian, weianModel3, "m6-weian", "M6Weian");
            if (host.CurrentModel != null && host.CurrentId == "m6-weian")
            {
                weianParamsOk = CountModelParams(host.CurrentModel) == CustomPresetCatalog.AllowedParamIds.Length;
            }
            Check(report, "runtime.modelParamsWeian", "13", CountModelParams(host.CurrentModel).ToString());
            if (!weianParamsOk)
            {
                Debug.LogWarning("CI_M6PRESET_WEIAN_PARAMS model=" + (host.CurrentModel != null));
            }
            host.SwitchToForTest(dafeiyu, dafeiyuModel3, "m6-dafeiyu", "M6DaFeiYu");
            Check(report, "runtime.reloadDafeiyu", "True",
                (host.CurrentModel != null && host.CurrentId == "m6-dafeiyu").ToString());
            if (host.CurrentModel == null) return;

            float now = 100f;
            runner.SetClockForTest(() => now);

            var exprNames = new List<string>();
            for (var i = 0; i < expressions.Count; i++) exprNames.Add(expressions.NameAt(i));
            var actionNames = new List<string>();
            for (var i = 1; i < motion.ActionCount; i++) actionNames.Add(motion.ActionNameAt(i));
            Check(report, "runtime.capabilities", "True|True",
                (exprNames.Count > 1).ToString() + "|" + (actionNames.Count > 1).ToString());
            if (exprNames.Count < 2 || actionNames.Count < 2)
            {
                return;
            }

            var prevExpr = exprNames[0];
            var presetExprA = exprNames[1];
            var presetExprB = exprNames[2 < exprNames.Count ? 2 : 1];
            var prevMotion = actionNames[actionNames.Count > 1 ? 1 : 0];
            var presetMotionA = actionNames[0];
            if (presetMotionA == prevMotion && actionNames.Count > 2)
            {
                presetMotionA = actionNames[2];
            }

            var activePreset = new CustomPreset
            {
                id = "p_active",
                name = "冒烟预设",
                modelId = "m6-dafeiyu",
                expressionNames = new List<string> { presetExprA },
                motionName = presetMotionA,
                duration = 5f,
                fade = 0.25f,
                @params = new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "ParamMouthForm", value = 0.42f },
                    new CustomPresetParam { id = "ParamBrowLY", value = 0.3f }
                }
            };

            // 拒绝用例
            var wrongModel = ClonePreset(activePreset, "p_wrong");
            wrongModel.modelId = "other-model";
            Check(report, "runtime.rejectModelMismatch", "False|idle",
                runner.Apply(wrongModel) + "|" + runner.StageName);
            var emptyPreset = new CustomPreset
            {
                id = "p_empty",
                name = "empty",
                modelId = "m6-dafeiyu"
            };
            Check(report, "runtime.rejectEmpty", "False|idle",
                runner.Apply(emptyPreset) + "|" + runner.StageName);
            var missingOnly = new CustomPreset
            {
                id = "p_missingonly",
                name = "missing",
                modelId = "m6-dafeiyu",
                expressionNames = new List<string> { "不存在的表情" },
                motionName = "不存在的动作",
                @params = new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "ParamMouthForm", value = 0.2f }
                }
            };
            var wrongWeId = false;
            var weianResolved = CustomPresetCatalog.Resolve(missingOnly,
                new List<string>(), new List<string>(), new List<string> { "ParamMouthForm" });
            wrongWeId = weianResolved.Params.Count == 1 && weianResolved.MissingExpressions.Count == 1
                && weianResolved.MissingMotion == "不存在的动作";
            Check(report, "runtime.resolvePartialMissing", "True", wrongWeId.ToString());

            // 应用：快照（手动表情 + 手动动作）→ 到期自动恢复
            expressions.SetManualExpressions(new[] { prevExpr }, false);
            motion.PlayAction(prevMotion);
            settings.autoMode = true;
            finalApply.OnLateUpdate();
            var baselineMouth = bridge.Get("ParamMouthForm");
            var baselineBrow = bridge.Get("ParamBrowLY");
            var settingsBefore = CaptureSettingsSnapshot();
            Check(report, "runtime.applyExpire", "True|active",
                runner.Apply(activePreset) + "|" + runner.StageName);
            now += 0.4f;
            finalApply.OnLateUpdate();
            Check(report, "runtime.activeExpr", presetExprA,
                expressions.IsManualSelected(presetExprA) ? presetExprA : "notSelected");
            Check(report, "runtime.activeMotion", presetMotionA, motion.CurrentAction);
            Check(report, "runtime.activeParamMouth", "0.42", F2(bridge.Get("ParamMouthForm")));
            Check(report, "runtime.activeParamBrow", "0.30", F2(bridge.Get("ParamBrowLY")));
            Check(report, "runtime.settingsUnchangedActive", settingsBefore, CaptureSettingsSnapshot());
            Check(report, "runtime.remainingPositive", "True", (runner.RemainingSeconds > 4f).ToString());

            now = 100f + 5.0f + 0.1f;
            finalApply.OnLateUpdate();
            Check(report, "runtime.expireEnding", "ending", runner.StageName);
            now += 0.4f;
            finalApply.OnLateUpdate();
            Check(report, "runtime.expireCleanup", "True", runner.IsCleaningUp.ToString());
            Check(report, "runtime.expireExprRestored", prevExpr,
                expressions.IsManualSelected(prevExpr) ? prevExpr : "notSelected");
            Check(report, "runtime.expireMotionRestored", prevMotion, motion.CurrentAction);
            Check(report, "runtime.expireParamMouthRestored", F2(baselineMouth), F2(bridge.Get("ParamMouthForm")));
            Check(report, "runtime.expireParamBrowRestored", F2(baselineBrow), F2(bridge.Get("ParamBrowLY")));
            Check(report, "runtime.settingsUnchangedEnd", settingsBefore, CaptureSettingsSnapshot());
            now += 1.4f;
            finalApply.OnLateUpdate();
            Check(report, "runtime.cleanupDone", "False|False",
                runner.IsCleaningUp + "|" + runner.IsActive);
            bridge.TrySet("ParamMouthForm", 0.55f);
            finalApply.OnLateUpdate();
            Check(report, "runtime.cleanupNoOverwriteAfter", "0.55", F2(bridge.Get("ParamMouthForm")));
            bridge.TrySet("ParamMouthForm", baselineMouth);
            expressions.ClearManualExpressions();
            motion.Play(0);

            // 手动结束（duration=0）
            var manualPreset = ClonePreset(activePreset, "p_manual");
            manualPreset.name = "手动预设";
            manualPreset.duration = 0f;
            manualPreset.expressionNames = new List<string>();
            manualPreset.motionName = string.Empty;
            manualPreset.@params = new List<CustomPresetParam>
            {
                new CustomPresetParam { id = "ParamMouthForm", value = 0.6f }
            };
            finalApply.OnLateUpdate();
            var manualBaseline = bridge.Get("ParamMouthForm");
            Check(report, "runtime.manualApply", "True|active",
                runner.Apply(manualPreset) + "|" + runner.StageName);
            now += 50f;
            finalApply.OnLateUpdate();
            Check(report, "runtime.manualNoTimeout", "True|0.60",
                runner.IsActive + "|" + F2(bridge.Get("ParamMouthForm")));
            runner.End("manual");
            now += 0.4f;
            finalApply.OnLateUpdate();
            Check(report, "runtime.manualEndRestored", F2(manualBaseline) + "|True",
                F2(bridge.Get("ParamMouthForm")) + "|" + runner.IsCleaningUp);
            now += 1.4f;
            finalApply.OnLateUpdate();
            Check(report, "runtime.manualCleanupDone", "True", (!runner.IsCleaningUp).ToString());

            // 替换另一个预设：保留最初快照
            expressions.SetManualExpressions(new[] { prevExpr }, false);
            motion.PlayAction(prevMotion);
            finalApply.OnLateUpdate();
            var replaceBaseMouth = bridge.Get("ParamMouthForm");
            var presetA = ClonePreset(activePreset, "p_replace_a");
            presetA.expressionNames = new List<string> { presetExprA };
            presetA.motionName = presetMotionA;
            presetA.duration = 30f;
            presetA.@params = new List<CustomPresetParam>
            {
                new CustomPresetParam { id = "ParamMouthForm", value = 0.25f }
            };
            var presetB = ClonePreset(activePreset, "p_replace_b");
            presetB.name = "替换B";
            presetB.expressionNames = new List<string> { presetExprB };
            var motionB = actionNames.Count > 2 ? actionNames[2] : presetMotionA;
            presetB.motionName = motionB;
            presetB.duration = 30f;
            presetB.@params = new List<CustomPresetParam>
            {
                new CustomPresetParam { id = "ParamMouthForm", value = 0.55f },
                new CustomPresetParam { id = "ParamBrowRY", value = 0.2f }
            };
            Check(report, "runtime.replaceApplyA", "True",
                runner.Apply(presetA).ToString());
            now += 0.4f;
            finalApply.OnLateUpdate();
            Check(report, "runtime.replaceApplyB", "True|active",
                runner.Apply(presetB) + "|" + runner.StageName);
            now += 0.4f;
            finalApply.OnLateUpdate();
            Check(report, "runtime.replaceActiveB", "0.55|0.20|" + presetExprB + "|" + motionB,
                F2(bridge.Get("ParamMouthForm")) + "|" + F2(bridge.Get("ParamBrowRY"))
                + "|" + (expressions.IsManualSelected(presetExprB) ? presetExprB : "noExpr")
                + "|" + motion.CurrentAction);
            runner.End("replace_test");
            now += 0.4f;
            finalApply.OnLateUpdate();
            Check(report, "runtime.replaceRestoreSnapshotExpr", prevExpr,
                expressions.IsManualSelected(prevExpr) ? prevExpr : "notSelected");
            Check(report, "runtime.replaceRestoreSnapshotMotion", prevMotion, motion.CurrentAction);
            Check(report, "runtime.replaceRestoreMouth", F2(replaceBaseMouth),
                F2(bridge.Get("ParamMouthForm")));
            now += 1.4f;
            finalApply.OnLateUpdate();

            // 删除 active 预设恢复
            var deletePreset = ClonePreset(activePreset, "p_delete");
            deletePreset.expressionNames = new List<string>();
            deletePreset.motionName = string.Empty;
            deletePreset.@params = new List<CustomPresetParam>
            {
                new CustomPresetParam { id = "ParamMouthForm", value = 0.33f }
            };
            finalApply.OnLateUpdate();
            var deleteBase = bridge.Get("ParamMouthForm");
            runner.Apply(deletePreset);
            now += 0.4f;
            finalApply.OnLateUpdate();
            Check(report, "runtime.deleteActiveApply", "0.33", F2(bridge.Get("ParamMouthForm")));
            runner.End("delete");
            now += 0.4f;
            finalApply.OnLateUpdate();
            Check(report, "runtime.deleteActiveRestore", F2(deleteBase),
                F2(bridge.Get("ParamMouthForm")));
            now += 1.4f;
            finalApply.OnLateUpdate();

            // 睡眠优先：打盹时跳过预设参数，醒后仍在时长内继续
            var sleepPreset = ClonePreset(activePreset, "p_sleep");
            sleepPreset.duration = 30f;
            sleepPreset.expressionNames = new List<string>();
            sleepPreset.motionName = string.Empty;
            sleepPreset.@params = new List<CustomPresetParam>
            {
                new CustomPresetParam { id = "ParamMouthForm", value = 0.7f },
                new CustomPresetParam { id = "ParamEyeLOpen", value = 0.2f }
            };
            runner.Apply(sleepPreset);
            now += 0.4f;
            finalApply.OnLateUpdate();
            var beforeSleepMouth = bridge.Get("ParamMouthForm");
            if (sleep != null)
            {
                Check(report, "runtime.sleepBeforeMouthSanity", "0.70", F2(beforeSleepMouth));
                sleep.ForceStage("dozing");
                finalApply.OnLateUpdate();
                Check(report, "runtime.sleepWinsMouth", "0.05", F2(bridge.Get("ParamMouthForm")));
                bridge.TrySet("ParamEyeLOpen", 0.8f);
                finalApply.OnLateUpdate();
                Check(report, "runtime.sleepSkipsEye", "0.80", F2(bridge.Get("ParamEyeLOpen")));
                Check(report, "runtime.sleepStillActive", "True|True",
                    runner.IsActive + "|" + sleep.ActiveStage);
                sleep.ForceStage("awake");
                finalApply.OnLateUpdate();
                Check(report, "runtime.wakeResumesPreset", "0.70", F2(bridge.Get("ParamMouthForm")));
            }
            runner.End("sleep_test");
            now += 0.4f;
            finalApply.OnLateUpdate();
            now += 1.4f;
            finalApply.OnLateUpdate();

            // 眨眼让位：EyeOpening<1 时不覆盖睁开目标
            var blinkPreset = ClonePreset(activePreset, "p_blink");
            blinkPreset.duration = 30f;
            blinkPreset.expressionNames = new List<string>();
            blinkPreset.motionName = string.Empty;
            blinkPreset.@params = new List<CustomPresetParam>
            {
                new CustomPresetParam { id = "ParamEyeLOpen", value = 0.8f }
            };
            var eyeL = bridge.Find("ParamEyeLOpen");
            bridge.ResetToDefault("ParamEyeLOpen");
            finalApply.OnLateUpdate();
            var eyeBase = bridge.Get("ParamEyeLOpen");
            var blink = host.CurrentModel.GetComponent<CubismEyeBlinkController>();
            if (blink == null) blink = host.CurrentModel.GetComponentInChildren<CubismEyeBlinkController>(true);
            runner.Apply(blinkPreset);
            now += 0.4f;
            if (blink != null)
            {
                blink.EyeOpening = 0.3f;
                var defaultEye = eyeL != null ? eyeL.DefaultValue : 1f;
                bridge.TrySet("ParamEyeLOpen", 0.30f);
                finalApply.OnLateUpdate();
                finalApply.ApplyExternalLateFrame();
                Check(report, "runtime.blinkPresetMultiplies",
                    F2(0.30f * (0.8f / defaultEye)), F2(bridge.Get("ParamEyeLOpen")));
                blink.EyeOpening = 1f;
                bridge.TrySet("ParamEyeLOpen", 1f);
                finalApply.OnLateUpdate();
                finalApply.ApplyExternalLateFrame();
                Check(report, "runtime.blinkResume", "0.80", F2(bridge.Get("ParamEyeLOpen")));
            }
            else
            {
                Check(report, "runtime.blinkControllerPresent", "True", "False");
            }
            if (eyeL != null) eyeL.Value = eyeBase;
            runner.End("blink_test");
            now += 0.4f;
            finalApply.OnLateUpdate();
            now += 1.4f;
            finalApply.OnLateUpdate();

            // 笑容优先：smile 步在 expression 步之后覆盖嘴型/眉，关笑后预设恢复
            var smilePreset = ClonePreset(activePreset, "p_smile");
            smilePreset.duration = 30f;
            smilePreset.expressionNames = new List<string>();
            smilePreset.motionName = string.Empty;
            smilePreset.@params = new List<CustomPresetParam>
            {
                new CustomPresetParam { id = "ParamMouthForm", value = 0.8f }
            };
            var mouthBase = bridge.Get("ParamMouthForm");
            expressions.ConfigureSmile(true, -0.5f, 0f, 0f);
            runner.Apply(smilePreset);
            now += 0.4f;
            finalApply.OnLateUpdate();
            Check(report, "runtime.smilePresetWins", "0.80", F2(bridge.Get("ParamMouthForm")));
            expressions.ConfigureSmile(false, 0f, 0f, 0f);
            finalApply.OnLateUpdate();
            Check(report, "runtime.smileOffPresetResumes", "0.80", F2(bridge.Get("ParamMouthForm")));
            runner.End("smile_test");
            now += 0.4f;
            finalApply.OnLateUpdate();
            now += 1.4f;
            finalApply.OnLateUpdate();
            bridge.TrySet("ParamMouthForm", mouthBase);

            // 八步顺序不变（有/无预设的活动步骤序列一致）
            var baseSteps = new List<string>();
            PetFinalApply.StepObserverForTest = baseSteps.Add;
            finalApply.OnLateUpdate();
            PetFinalApply.StepObserverForTest = null;
            var activeSteps = new List<string>();
            PetFinalApply.StepObserverForTest = activeSteps.Add;
            runner.Apply(activePreset);
            now += 0.4f;
            finalApply.OnLateUpdate();
            PetFinalApply.StepObserverForTest = null;
            var expectedActiveSteps = new List<string>(baseSteps);
            var previewIndex = expectedActiveSteps.IndexOf("preview");
            if (previewIndex >= 0)
            {
                expectedActiveSteps.Insert(previewIndex + 1, "preset");
            }
            Check(report, "runtime.stepOrderUnchanged",
                string.Join(">", expectedActiveSteps.ToArray()),
                string.Join(">", activeSteps.ToArray()));
            Check(report, "runtime.stepExpressionOnce", "1",
                activeSteps.Count(s => s == "expression").ToString());
            runner.End("order_test");
            now += 0.4f;
            finalApply.OnLateUpdate();
            now += 1.4f;
            finalApply.OnLateUpdate();

            // PetIdleActions 在预设 Active 时停手
            expressions.ClearManualExpressions();
            motion.Play(0);
            finalApply.OnLateUpdate();
            InvokePrivate(idleActions, "Awake");
            var idlePreset = ClonePreset(activePreset, "p_idle");
            idlePreset.duration = 30f;
            idlePreset.expressionNames = new List<string>();
            idlePreset.motionName = string.Empty;
            idlePreset.@params = new List<CustomPresetParam>
            {
                new CustomPresetParam { id = "ParamMouthForm", value = 0.3f }
            };
            runner.Apply(idlePreset);
            now += 0.4f;
            finalApply.OnLateUpdate();
            idleActions.RequestNextActionForTest();
            var playBefore = idleActions.PlayCount;
            InvokePrivate(idleActions, "Update");
            Check(report, "runtime.idleActionsPaused", playBefore.ToString(),
                idleActions.PlayCount.ToString());
            runner.End("idle_test");
            now += 0.4f;
            finalApply.OnLateUpdate();
            now += 1.4f;
            finalApply.OnLateUpdate();
            idleActions.RequestNextActionForTest();
            InvokePrivate(idleActions, "Update");
            Check(report, "runtime.idleActionsResume", "True",
                (idleActions.PlayCount > playBefore).ToString());

            // ---------------- P1-11 待机预设池
            InvokePrivate(idleActions, "StopCurrent");
            InvokePrivate(sleep, "Awake");
            idleActions.SetClockForTest(() => now);
            InvokePrivate(idleActions, "Awake");
            var savedIdleMotions = settings.idleMotions;
            var savedIdleExpressions = settings.idleExpressions;
            var savedIdleSmiles = settings.idleSmiles;
            var savedCustomPresets = settings.customPresets;
            var savedAutoMode = settings.autoMode;
            var savedIdleActionsEnabled = settings.idleActionsEnabled;
            settings.idleMotions = new List<string>();
            settings.idleExpressions = new List<string>();
            settings.idleSmiles = new List<string>();
            settings.customPresets = new List<CustomPreset>();
            settings.autoMode = true;
            settings.idleActionsEnabled = true;
            settings.manualExpressions = new List<string>();
            settings.manualMotion = string.Empty;
            runner.EndImmediate("p111_setup");
            expressions.ClearManualExpressions();
            motion.Play(0);
            if (motion.RuntimeSampler != null) motion.RuntimeSampler.StopImmediate();
            sleep.ForceStage("awake");
            now = 500f;
            bridge.TrySet("ParamMouthForm", 0.1f);
            bridge.TrySet("ParamBrowLY", -0.2f);
            finalApply.OnLateUpdate();
            var idleBaseMouth = bridge.Get("ParamMouthForm");
            var idleBaseBrow = bridge.Get("ParamBrowLY");

            var idleOffPreset = new CustomPreset
            {
                id = "p_idle_off",
                name = "待机默认关",
                modelId = host.CurrentId,
                idleEnabled = false,
                duration = 30f,
                fade = 0.25f,
                @params = new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "ParamMouthForm", value = 0.66f }
                }
            };
            settings.customPresets.Add(idleOffPreset);
            idleActions.SetIdlePresetRollForTest(() => 0f);
            idleActions.RequestNextActionForTest();
            var countBeforeOff = idleActions.PlayCount;
            var idleOffSettings = CaptureFullSettingsSnapshot();
            now = 501f;
            InvokePrivate(idleActions, "Update");
            Check(report, "p111.idleDefaultOffNotTriggered", "False|True|False",
                (runner.IsActive + "|" + (idleActions.PlayCount > countBeforeOff) + "|"
                    + idleActions.LastAction.StartsWith("预设:")).ToString());
            Check(report, "p111.idleDefaultOffSettings", idleOffSettings,
                CaptureFullSettingsSnapshot());
            InvokePrivate(idleActions, "StopCurrent");
            settings.customPresets.Remove(idleOffPreset);

            var idleOnPreset = new CustomPreset
            {
                id = "p_idle_on",
                name = "待机预设一",
                modelId = host.CurrentId,
                idleEnabled = true,
                duration = 5f,
                fade = 0.25f,
                @params = new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "ParamMouthForm", value = 0.62f }
                }
            };
            settings.customPresets.Add(idleOnPreset);
            expressions.SetManualExpressions(new[] { prevExpr }, false);
            idleActions.SetIdlePresetRollForTest(() => 0f);
            idleActions.RequestNextActionForTest();
            now = 505f;
            InvokePrivate(idleActions, "Update");
            Check(report, "p111.idleManualExpressionBlocks", "False|False|True",
                (runner.IsActive + "|" + idleActions.LastAction.StartsWith("预设:") + "|"
                    + expressions.IsManualSelected(prevExpr)).ToString());
            InvokePrivate(idleActions, "StopCurrent");
            expressions.ClearManualExpressions();
            finalApply.OnLateUpdate();
            var idleTriggerSettings = CaptureFullSettingsSnapshot();
            idleActions.SetIdlePresetRollForTest(() => 0f);
            idleActions.RequestNextActionForTest();
            var countBeforeOn = idleActions.PlayCount;
            now = 510f;
            InvokePrivate(idleActions, "Update");
            Check(report, "p111.idleAutoTrigger", "True|p_idle_on|True|True",
                (runner.IsActive + "|" + runner.ActivePresetId + "|" + runner.IsIdleApplied
                    + "|" + (idleActions.PlayCount == countBeforeOn + 1)).ToString());
            Check(report, "p111.idleAutoTriggerLastAction", "True",
                idleActions.LastAction.StartsWith("预设:待机预设一").ToString());
            Check(report, "p111.idleTriggerNoSettingsWrite", idleTriggerSettings,
                CaptureFullSettingsSnapshot());
            now += 0.3f;
            finalApply.OnLateUpdate();
            Check(report, "p111.idleActiveParam", "0.62", F2(bridge.Get("ParamMouthForm")));

            settings.idleMotions = new List<string> { motion.ActionNameAt(1) };
            settings.idleExpressions = new List<string> { exprNames[0] };
            settings.idleSmiles = new List<string> { "微笑" };
            idleActions.RequestNextActionForTest();
            var countDuring = idleActions.PlayCount;
            var exprManualDuring = string.Join("+", expressions.ManualNames.ToArray());
            var actionDuring = motion.CurrentAction;
            var settingsDuring = CaptureFullSettingsSnapshot();
            now = 511f;
            InvokePrivate(idleActions, "Update");
            Check(report, "p111.idleNoStack", "True|True|True|True",
                ((idleActions.PlayCount == countDuring) + "|"
                    + (string.Join("+", expressions.ManualNames.ToArray()) == exprManualDuring) + "|"
                    + (motion.CurrentAction == actionDuring) + "|"
                    + (CaptureFullSettingsSnapshot() == settingsDuring)).ToString());
            settings.idleMotions = new List<string>();
            settings.idleExpressions = new List<string>();
            settings.idleSmiles = new List<string>();

            now = 515.1f;
            finalApply.OnLateUpdate();
            Check(report, "p111.idleTimeoutEnding", "ending", runner.StageName);
            Check(report, "p111.idleTimeoutStillActive", "True|True",
                runner.IsActive + "|" + runner.IsIdleApplied);
            now += 0.3f;
            finalApply.OnLateUpdate();
            Check(report, "p111.idleEndRestored", "False|True",
                (runner.IsActive + "|"
                    + (Mathf.Abs(bridge.Get("ParamMouthForm") - idleBaseMouth) < 0.03f)).ToString());
            Check(report, "p111.idleEndCleaning", "True", runner.IsCleaningUp.ToString());
            Check(report, "p111.idleEndSettings", idleTriggerSettings,
                CaptureFullSettingsSnapshot());
            now += 1.4f;
            finalApply.OnLateUpdate();
            Check(report, "p111.idleCleanupDone", "True|True|False",
                ((!runner.IsCleaningUp) + "|"
                    + (Mathf.Abs(bridge.Get("ParamMouthForm") - idleBaseMouth) < 0.03f) + "|"
                    + runner.IsIdleApplied).ToString());
            idleActions.SetIdlePresetRollForTest(() => 1f);
            idleActions.RequestNextActionForTest();
            var countResume = idleActions.PlayCount;
            now += 0.1f;
            InvokePrivate(idleActions, "Update");
            Check(report, "p111.idleResumeExistingPool", "True|False",
                ((idleActions.PlayCount > countResume) + "|"
                    + idleActions.LastAction.StartsWith("预设:")).ToString());
            InvokePrivate(idleActions, "StopCurrent");
            idleOnPreset.idleEnabled = false;

            var idleManualPreset = new CustomPreset
            {
                id = "p_idle_manual",
                name = "手动待机",
                modelId = host.CurrentId,
                idleEnabled = true,
                duration = 0f,
                fade = 0.25f,
                @params = new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "ParamBrowLY", value = 0.55f }
                }
            };
            settings.customPresets.Add(idleManualPreset);
            settings.idleMotions = new List<string>();
            settings.idleExpressions = new List<string>();
            settings.idleSmiles = new List<string>();
            bridge.TrySet("ParamBrowLY", idleBaseBrow);
            finalApply.OnLateUpdate();
            var idleManualSettings = CaptureFullSettingsSnapshot();
            idleActions.SetIdlePresetRollForTest(() => 0f);
            idleActions.RequestNextActionForTest();
            now = 600f;
            InvokePrivate(idleActions, "Update");
            var remainingAtStart = runner.RemainingSeconds;
            Check(report, "p111.idleManualDurationTrigger", "True|p_idle_manual|True",
                (runner.IsActive + "|" + runner.ActivePresetId + "|"
                    + (remainingAtStart > 2.9f && remainingAtStart <= 3.01f)).ToString());
            now += 0.3f;
            finalApply.OnLateUpdate();
            Check(report, "p111.idleManualParam", "0.55", F2(bridge.Get("ParamBrowLY")));
            now = 602.9f;
            finalApply.OnLateUpdate();
            Check(report, "p111.idleManualStillActiveBefore3", "True",
                (runner.IsActive && !runner.IsEnding).ToString());
            now = 603.05f;
            finalApply.OnLateUpdate();
            Check(report, "p111.idleManualEndsAt3", "ending", runner.StageName);
            now += 0.3f;
            finalApply.OnLateUpdate();
            Check(report, "p111.idleManualRestored", "False|True",
                (runner.IsActive + "|"
                    + (Mathf.Abs(bridge.Get("ParamBrowLY") - idleBaseBrow) < 0.03f)).ToString());
            Check(report, "p111.idleManualSettings", idleManualSettings,
                CaptureFullSettingsSnapshot());
            now += 1.4f;
            finalApply.OnLateUpdate();
            Check(report, "p111.idleManualCleanupDone", "True",
                (!runner.IsCleaningUp).ToString());
            idleManualPreset.idleEnabled = false;

            var idleMissingPreset = new CustomPreset
            {
                id = "p_idle_missing",
                name = "缺项待机",
                modelId = host.CurrentId,
                idleEnabled = true,
                expressionNames = new List<string> { "不存在P111" },
                motionName = "不存在动作P111",
                duration = 5f,
                fade = 0.25f
            };
            settings.customPresets.Add(idleMissingPreset);
            idleActions.SetIdlePresetRollForTest(() => 0f);
            idleActions.RequestNextActionForTest();
            var countMissing = idleActions.PlayCount;
            now = 700f;
            InvokePrivate(idleActions, "Update");
            Check(report, "p111.idleAllMissingFallsBack", "False|False|True|True",
                ((runner.IsActive + "|" + runner.HasPresetLayer + "|"
                    + (idleActions.PlayCount > countMissing) + "|"
                    + (!idleActions.LastAction.StartsWith("预设:")))).ToString());
            InvokePrivate(idleActions, "StopCurrent");
            var idlePartialPreset = new CustomPreset
            {
                id = "p_idle_partial",
                name = "缺项部分",
                modelId = host.CurrentId,
                idleEnabled = true,
                expressionNames = new List<string> { "不存在P111" },
                motionName = "不存在动作P111",
                duration = 5f,
                fade = 0.25f,
                @params = new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "ParamMouthForm", value = 0.55f }
                }
            };
            settings.customPresets.Add(idlePartialPreset);
            idleActions.RequestNextActionForTest();
            now = 710f;
            InvokePrivate(idleActions, "Update");
            now += 0.3f;
            finalApply.OnLateUpdate();
            Check(report, "p111.idlePartialApply", "True|p_idle_partial|0|IDLE|0.55",
                (runner.IsActive + "|" + runner.ActivePresetId + "|"
                    + expressions.ManualNames.Count + "|" + motion.CurrentAction + "|"
                    + F2(bridge.Get("ParamMouthForm"))).ToString());
            now = 725.1f;
            finalApply.OnLateUpdate();
            now += 0.3f;
            finalApply.OnLateUpdate();
            now += 1.4f;
            finalApply.OnLateUpdate();
            idlePartialPreset.idleEnabled = false;
            var idleExprPreset = new CustomPreset
            {
                id = "p_idle_expr_repeat",
                name = "表情待机重复",
                modelId = host.CurrentId,
                idleEnabled = true,
                expressionNames = new List<string> { presetExprA },
                duration = 5f,
                fade = 0.25f
            };
            settings.customPresets.Add(idleExprPreset);
            idleActions.SetIdlePresetRollForTest(() => 0f);
            idleActions.RequestNextActionForTest();
            now = 740f;
            InvokePrivate(idleActions, "Update");
            var exprAppliedFirst = runner.IsActive && runner.ActivePresetId == "p_idle_expr_repeat"
                && runner.IsIdleApplied;
            now += 0.3f;
            finalApply.OnLateUpdate();
            now = 745.1f;
            finalApply.OnLateUpdate();
            now += 0.3f;
            finalApply.OnLateUpdate();
            now += 1.4f;
            finalApply.OnLateUpdate();
            var exprEnded = !runner.IsActive && !runner.IsCleaningUp;
            idleActions.RequestNextActionForTest();
            now = 760f;
            InvokePrivate(idleActions, "Update");
            var exprAppliedAgain = runner.IsActive
                && runner.ActivePresetId == "p_idle_expr_repeat" && runner.IsIdleApplied;
            Check(report, "p111.idleExprPresetRepeat", "True|True|True",
                (exprAppliedFirst + "|" + exprEnded + "|" + exprAppliedAgain).ToString());
            runner.EndImmediate("p111_expr_repeat");
            now += 1.4f;
            finalApply.OnLateUpdate();
            idleExprPreset.idleEnabled = false;
            idleOnPreset.idleEnabled = true;

            idleActions.RequestNextActionForTest();
            var countSleep = idleActions.PlayCount;
            sleep.ForceStage("dozing");
            now = 800f;
            InvokePrivate(idleActions, "Update");
            Check(report, "p111.idleSleepBlocked", "False|True",
                (runner.IsActive + "|" + (idleActions.PlayCount == countSleep)).ToString());
            sleep.NoteInteraction();
            var waking = sleep.IsWaking;
            idleActions.RequestNextActionForTest();
            now = 801f;
            InvokePrivate(idleActions, "Update");
            Check(report, "p111.idleWakingBlocked", "True|False|True",
                (waking + "|" + runner.IsActive + "|"
                    + (idleActions.PlayCount == countSleep)).ToString());
            sleep.ForceStage("awake");

            var beganPreview = runner.BeginPreviewSession();
            idleActions.RequestNextActionForTest();
            var countPreview = idleActions.PlayCount;
            now = 810f;
            InvokePrivate(idleActions, "Update");
            Check(report, "p111.idlePreviewBlocked", "True|False|True",
                (beganPreview + "|" + runner.IsActive + "|"
                    + (idleActions.PlayCount == countPreview)).ToString());
            runner.EndPreviewSession(true);
            now += 0.1f;
            finalApply.OnLateUpdate();
            idleOnPreset.idleEnabled = false;

            var idleModelPresetA = new CustomPreset
            {
                id = "p_idle_model_a",
                name = "模型A待机",
                modelId = "m6-dafeiyu",
                idleEnabled = true,
                duration = 30f,
                fade = 0.25f,
                @params = new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "ParamMouthForm", value = 0.61f }
                }
            };
            var idleModelPresetB = new CustomPreset
            {
                id = "p_idle_model_b",
                name = "模型B待机",
                modelId = "m6-weian",
                idleEnabled = true,
                duration = 30f,
                fade = 0.25f,
                @params = new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "ParamMouthForm", value = 0.52f }
                }
            };
            settings.customPresets.Add(idleModelPresetA);
            settings.customPresets.Add(idleModelPresetB);
            idleActions.SetIdlePresetRollForTest(() => 0f);
            idleActions.RequestNextActionForTest();
            now = 900f;
            InvokePrivate(idleActions, "Update");
            var idleModelATriggered = runner.IsActive && runner.ActivePresetId == "p_idle_model_a"
                && runner.IsIdleApplied;
            host.SwitchToForTest(weian, weianModel3, "m6-weian", "M6Weian");
            var idleSwitchCancelled = !runner.IsActive && !runner.IsIdleApplied;
            idleActions.RequestNextActionForTest();
            now = 901f;
            InvokePrivate(idleActions, "Update");
            var idleModelBTriggered = runner.IsActive && runner.ActivePresetId == "p_idle_model_b"
                && runner.IsIdleApplied;
            host.SwitchToForTest(dafeiyu, dafeiyuModel3, "m6-dafeiyu", "M6DaFeiYu");
            var idleSwitchBackCancelled = !runner.IsActive && !runner.IsIdleApplied;
            Check(report, "p111.idleModelFilterAndSwitch", "True|True|True|True",
                (idleModelATriggered + "|" + idleSwitchCancelled + "|"
                    + idleModelBTriggered + "|" + idleSwitchBackCancelled).ToString());

            // P1-11 C：待机预设动作按自动待机语义，动作/hold 期间程序化头部待机继续；手动 Apply 保持手动语义
            InvokePrivate(idleActions, "StopCurrent");
            sleep.ForceStage("awake");
            runner.EndImmediate("p111c_setup");
            if (motion.RuntimeSampler != null) motion.RuntimeSampler.StopImmediate();
            motion.Play(0);
            now += 0.4f;
            finalApply.OnLateUpdate();
            var idleMotionAction = motion.ActionNameAt(motion.ActionCount > 1 ? 1 : 0);
            var idleMotionPreset = new CustomPreset
            {
                id = "p_idle_motion_c",
                name = "待机动作头",
                modelId = host.CurrentId,
                idleEnabled = true,
                duration = 30f,
                fade = 0.25f,
                motionName = idleMotionAction,
                @params = new List<CustomPresetParam>
                {
                    new CustomPresetParam { id = "ParamMouthForm", value = 0.44f }
                }
            };
            var mouthBaseC = bridge.Get("ParamMouthForm");
            var appliedIdleMotion = runner.ApplyForIdle(idleMotionPreset);
            var presetMotionFlags = appliedIdleMotion && runner.IsActive && runner.IsIdleApplied
                && motion.IsPresetIdleAction && !motion.IsManualAction && motion.IsAutoIdleAction
                && motion.CurrentAction == idleMotionAction;
            if (motion.RuntimeSampler != null)
            {
                motion.RuntimeSampler.Step(120f,
                    id =>
                    {
                        var p = bridge.Find(id);
                        return p != null ? (float?)p.Value : null;
                    },
                    (id, value) =>
                    {
                        var p = bridge.Find(id);
                        if (p != null) bridge.SetRaw(p, value);
                    });
            }
            bridge.TrySet("ParamAngleX", 7f);
            finalApply.ApplyExternalLateFrame();
            var expectedHead = Mathf.Sin(Time.unscaledTime * 0.65f) * 3f;
            var presetHead = bridge.Get("ParamAngleX");
            var presetHeadClear = Mathf.Abs(presetHead - 7f) > 0.5f
                && Mathf.Abs(presetHead - expectedHead) < 0.8f;
            Check(report, "p111c.presetIdleMotionHeadIdle", "True|True",
                (presetMotionFlags + "|" + presetHeadClear).ToString());
            runner.End("p111c_end");
            now += 0.4f;
            finalApply.OnLateUpdate();
            now += 1.4f;
            finalApply.OnLateUpdate();
            Check(report, "p111c.presetIdleMotionEndClean", "True",
                ((!runner.IsActive && !runner.IsCleaningUp && !motion.IsPresetIdleAction
                    && !motion.IsManualAction && !motion.IsAutoIdleAction
                    && motion.CurrentAction == motion.ActionNameAt(0)
                    && Mathf.Abs(bridge.Get("ParamMouthForm") - mouthBaseC) < 0.05f)).ToString());

            var manualMotionPreset = ClonePreset(idleMotionPreset, "p_manual_motion_c");
            var appliedManualMotion = runner.Apply(manualMotionPreset);
            var manualMotionFlags = appliedManualMotion && runner.IsActive && !runner.IsIdleApplied
                && motion.IsManualAction && !motion.IsPresetIdleAction && !motion.IsAutoIdleAction;
            if (motion.RuntimeSampler != null)
            {
                motion.RuntimeSampler.Step(120f,
                    id =>
                    {
                        var p = bridge.Find(id);
                        return p != null ? (float?)p.Value : null;
                    },
                    (id, value) =>
                    {
                        var p = bridge.Find(id);
                        if (p != null) bridge.SetRaw(p, value);
                    });
            }
            bridge.TrySet("ParamAngleX", 7f);
            finalApply.ApplyExternalLateFrame();
            var manualHead = bridge.Get("ParamAngleX");
            Check(report, "p111c.manualPresetMotionNoHeadIdle", "True|True",
                (manualMotionFlags + "|" + (Mathf.Abs(manualHead - 7f) < 0.05f)).ToString());
            runner.EndImmediate("p111c_manual_end");
            if (motion.RuntimeSampler != null) motion.RuntimeSampler.StopImmediate();
            motion.Play(0);
            now += 0.2f;
            finalApply.OnLateUpdate();
            now += 1.4f;
            finalApply.OnLateUpdate();

            idleActions.ClearIdlePresetRollForTest();
            idleActions.ClearClockForTest();
            InvokePrivate(idleActions, "StopCurrent");
            settings.customPresets = savedCustomPresets;
            settings.idleMotions = savedIdleMotions;
            settings.idleExpressions = savedIdleExpressions;
            settings.idleSmiles = savedIdleSmiles;
            settings.autoMode = savedAutoMode;
            settings.idleActionsEnabled = savedIdleActionsEnabled;
            runner.EndImmediate("p111_cleanup");
            expressions.ClearManualExpressions();
            motion.Play(0);
            if (motion.RuntimeSampler != null) motion.RuntimeSampler.StopImmediate();
            sleep.ForceStage("awake");
            now += 1.4f;
            finalApply.OnLateUpdate();

            // 切模型取消且不把旧快照/目标写回新模型
            var switchPreset = ClonePreset(activePreset, "p_switch");
            switchPreset.duration = 30f;
            switchPreset.expressionNames = new List<string> { presetExprA };
            switchPreset.motionName = presetMotionA;
            switchPreset.@params = new List<CustomPresetParam>
            {
                new CustomPresetParam { id = "ParamMouthForm", value = 0.9f }
            };
            runner.Apply(switchPreset);
            now += 0.4f;
            finalApply.OnLateUpdate();
            host.SwitchToForTest(weian, weianModel3, "m6-weian", "M6Weian");
            Check(report, "runtime.switchCancelled", "False|idle",
                runner.IsActive + "|" + runner.StageName);
            now += 0.4f;
            finalApply.OnLateUpdate();
            Check(report, "runtime.switchNoOldWrite", "True",
                (Mathf.Abs(bridge.Get("ParamMouthForm") - 0.9f) > 0.05f).ToString());

            // 薇薇安：缺失表情/动作跳过，有效参数照常应用
            if (host.CurrentId == "m6-weian")
            {
                var weianPreset = new CustomPreset
                {
                    id = "p_weian",
                    name = "薇薇安缺失",
                    modelId = "m6-weian",
                    expressionNames = new List<string> { "＞＜" },
                    motionName = "脱捕",
                    duration = 5f,
                    fade = 0.25f,
                    @params = new List<CustomPresetParam>
                    {
                        new CustomPresetParam { id = "ParamMouthForm", value = 0.4f }
                    }
                };
                var beforeExprCount = expressions.ManualNames.Count;
                var ok = runner.Apply(weianPreset);
                now += 0.4f;
                finalApply.OnLateUpdate();
                Check(report, "runtime.weianMissingApply", "True|active",
                    ok + "|" + runner.StageName);
                Check(report, "runtime.weianMissingSkipped", beforeExprCount + "|IDLE|0.40",
                    expressions.ManualNames.Count + "|" + motion.CurrentAction
                    + "|" + F2(bridge.Get("ParamMouthForm")));
                runner.End("weian_test");
                now += 0.4f;
                finalApply.OnLateUpdate();
                now += 1.4f;
                finalApply.OnLateUpdate();
            }

            runner.ClearClockForTest();
        }

        private static CustomPreset ClonePreset(CustomPreset source, string id)
        {
            var copy = new CustomPreset
            {
                id = id,
                name = source.name,
                modelId = source.modelId,
                expressionNames = source.expressionNames != null
                    ? new List<string>(source.expressionNames) : new List<string>(),
                motionName = source.motionName,
                duration = source.duration,
                fade = source.fade,
                createdAt = source.createdAt,
                @params = new List<CustomPresetParam>()
            };
            if (source.@params != null)
            {
                foreach (var item in source.@params)
                {
                    if (item != null)
                    {
                        copy.@params.Add(new CustomPresetParam { id = item.id, value = item.value });
                    }
                }
            }
            return copy;
        }

        private static int CountModelParams(CubismModel model)
        {
            if (model == null || model.Parameters == null) return 0;
            var count = 0;
            for (var i = 0; i < CustomPresetCatalog.AllowedParamIds.Length; i++)
            {
                if (model.Parameters.FindById(CustomPresetCatalog.AllowedParamIds[i]) != null) count++;
            }
            return count;
        }

        private static string CaptureFullSettingsSnapshot()
        {
            var s = SettingsStore.Current;
            return s != null ? JsonUtility.ToJson(s) : "null";
        }

        private static string CaptureSettingsSnapshot()
        {
            var s = SettingsStore.Current;
            if (s == null) return "null";
            return s.autoMode + "|"
                + (s.manualExpressions != null ? string.Join("+", s.manualExpressions.ToArray()) : "null")
                + "|" + s.manualMotion + "|" + s.customPresets.Count;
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
        }

        private static void InvokePrivate(object target, string method)
        {
            if (target == null) return;
            var info = target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic);
            if (info != null) info.Invoke(target, null);
        }

        private static string ResolvePackage(string envKey, string fallback)
        {
            var env = Environment.GetEnvironmentVariable(envKey);
            return !string.IsNullOrEmpty(env) && Directory.Exists(env) ? env : fallback;
        }

        private static void Check(TestReport report, string name, string expected, string actual)
        {
            var pass = string.Equals(expected, actual, StringComparison.Ordinal);
            report.cases.Add(new TestCase { name = name, expected = expected, actual = actual, pass = pass });
        }

        private static void AddCase(TestReport report, string name, string expected, string actual, bool pass)
        {
            report.cases.Add(new TestCase { name = name, expected = expected, actual = actual, pass = pass });
        }

        private static string F2(float value)
        {
            return value.ToString("0.00");
        }

        private static string F4(float value)
        {
            return value.ToString("0.####");
        }
    }
}
