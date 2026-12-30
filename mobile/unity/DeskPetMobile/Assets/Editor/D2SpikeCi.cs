using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using DeskPet;
using DeskPet.Dev;
using DeskPet.Import;
using DeskPet.Story;
using UnityEditor;
using UnityEngine;

namespace DeskPet.EditorTools
{
    /// <summary>D-2 P0 双模型 spike：Development 测试包（Release 场景对）与 Editor 自检（几何/预算/Release 隔离/API）。</summary>
    public static class D2SpikeCi
    {
        private const string ReleaseScenePath = "Assets/Scenes/Release/StoryLandscapeRelease.unity";
        private const string DevScriptPath = "Assets/Scripts/Dev/DualModelSpike.cs";
        private const string HostScriptPath = "Assets/Scripts/SecondModelHost.cs";

        /// <summary>
        /// 双模型 spike 专用 Development 包：用 Release 场景对（无内置模型，A 走 ModelHost 外部模型管线），
        /// 仅当 DEVELOPMENT_BUILD 时由 DualModelSpike 运行时挂到 StoryRoot；正式 Release 不编译该类。
        /// </summary>
        public static void BuildDevSpikeApk()
        {
            MobileCi.ConfigurePlayerSettings();
            Directory.CreateDirectory(Path.Combine(MobileCi.ProjectRoot, "Builds"));
            var scenes = new[] { MobileCi.ReleasePortraitScenePath, MobileCi.ReleaseStoryScenePath };
            var missing = new List<string>();
            for (var i = 0; i < scenes.Length; i++)
            {
                if (AssetDatabase.LoadAssetAtPath<SceneAsset>(scenes[i]) == null) missing.Add(scenes[i]);
            }

            if (missing.Count > 0)
            {
                Debug.LogError("CI_D2_BUILD_DEV 场景不存在：" + string.Join(",", missing.ToArray()));
                if (Application.isBatchMode) EditorApplication.Exit(2);
                return;
            }

            var apkPath = Path.Combine(MobileCi.ProjectRoot, "Builds", "DeskPet-d2spike.apk");
            var prevAndroid = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
            var prevStandalone = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Standalone);
            var ok = false;
            try
            {
                SetDefineSymbol(BuildTargetGroup.Android, MobileCi.BundledModelDefine, false);
                SetDefineSymbol(BuildTargetGroup.Standalone, MobileCi.BundledModelDefine, false);
                var options = new BuildPlayerOptions
                {
                    scenes = scenes,
                    locationPathName = apkPath,
                    target = BuildTarget.Android,
                    options = BuildOptions.Development
                };
                var report = BuildPipeline.BuildPlayer(options);
                Debug.Log("CI_D2_BUILD_DEV result=" + report.summary.result
                    + " size=" + report.summary.totalSize
                    + " errors=" + report.summary.totalErrors
                    + " warnings=" + report.summary.totalWarnings
                    + " output=" + apkPath);
                ok = report.summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded
                    && report.summary.totalErrors == 0;
            }
            catch (Exception e)
            {
                Debug.LogError("CI_D2_BUILD_DEV exception=" + e.GetType().Name + ": " + e.Message);
                ok = false;
            }
            finally
            {
                PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Standalone, prevStandalone);
                PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, prevAndroid);
                AssetDatabase.SaveAssets();
            }

            Debug.Log("CI_D2_BUILD_DEV_CHECK result=" + (ok ? "PASS" : "FAIL") + " apk=" + apkPath);
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }

        public static void RunSelfTest()
        {
            var outDir = Path.Combine(Application.dataPath, "..", "Logs", "ci");
            Directory.CreateDirectory(outDir);
            var cases = new List<string>();
            var passed = 0;
            var failed = 0;
            Action<string, bool, string> check = (name, ok, detail) =>
            {
                if (ok) passed++;
                else failed++;
                cases.Add("{\"name\":\"" + name + "\",\"pass\":" + (ok ? "true" : "false")
                    + ",\"detail\":\"" + detail.Replace("\\", "/").Replace("\"", "'") + "\"}");
                Debug.Log("CI_D2_SELFTEST_CASE " + name + " ok=" + ok + " " + detail);
            };

            try
            {
                check("budget.low1024", SecondModelHost.EffectiveTextureBudget(0, 11325) == 1024,
                    "budget=" + SecondModelHost.EffectiveTextureBudget(0, 11325));
                check("budget.mid2048", SecondModelHost.EffectiveTextureBudget(1, 11325) == 2048,
                    "budget=" + SecondModelHost.EffectiveTextureBudget(1, 11325));
                check("budget.highCapped2048", SecondModelHost.EffectiveTextureBudget(2, 11325) == 2048,
                    "budget=" + SecondModelHost.EffectiveTextureBudget(2, 11325));
                check("budget.highOnLowMem", SecondModelHost.EffectiveTextureBudget(2, 7000) == 2048,
                    "budget=" + SecondModelHost.EffectiveTextureBudget(2, 7000));

                var slotA = DualModelLayout.SlotRect(DualModelLayout.AFraction, 0.348f, 0.085f);
                var slotB = DualModelLayout.SlotRect(DualModelLayout.BFraction, 0.348f, 0.085f);
                check("layout.slotsSeparated",
                    slotA.xMax < slotB.xMin && slotA.xMin >= 0f && slotB.xMax <= 1f
                    && slotA.yMin > 0.348f && slotA.yMax < 0.915f,
                    "A=" + slotA + " B=" + slotB);

                foreach (var res in new[] { "1200x2664", "1080x1920" })
                {
                    var parts = res.Split('x');
                    float shortSide = float.Parse(parts[0]);
                    float longSide = float.Parse(parts[1]);
                    var aspect = longSide / shortSide;
                    var viewportH = 1.9568f;
                    var viewportW = viewportH * aspect;
                    var slotWorldW = slotA.width * viewportW;
                    var slotWorldH = slotA.height * viewportH;
                    var modelW = 1.5f;
                    var modelH = 3.0f;
                    var scale = DualModelLayout.FitScale(modelW, modelH, slotWorldW, slotWorldH);
                    var fitW = modelW * scale;
                    var fitH = modelH * scale;
                    var placedA = Rect.MinMaxRect(
                        (slotA.xMin + slotA.xMax) * 0.5f - (fitW / viewportW) * 0.5f,
                        slotA.yMin,
                        (slotA.xMin + slotA.xMax) * 0.5f + (fitW / viewportW) * 0.5f,
                        slotA.yMin + fitH / viewportH);
                    var placedB = Rect.MinMaxRect(
                        (slotB.xMin + slotB.xMax) * 0.5f - (fitW / viewportW) * 0.5f,
                        slotB.yMin,
                        (slotB.xMin + slotB.xMax) * 0.5f + (fitW / viewportW) * 0.5f,
                        slotB.yMin + fitH / viewportH);
                    var ok = DualModelLayout.Evaluate(slotA, slotB, placedA, placedB, 0.001f);
                    check("layout.fit." + res, ok,
                        "scale=" + scale.ToString("F3") + " vpA=" + placedA + " vpB=" + placedB);
                }

                var loadMethod = typeof(RuntimeModelLoader).GetMethod("Load");
                var pars = loadMethod != null ? loadMethod.GetParameters() : new ParameterInfo[0];
                check("runtimeLoader.optionalBudget",
                    pars.Length == 5 && pars[4].ParameterType == typeof(int)
                    && pars[4].HasDefaultValue && (int)pars[4].DefaultValue == 0,
                    "params=" + pars.Length);

                var hasOverride = typeof(StoryView).GetMethod("SetDualStageOverride") != null
                    && typeof(StoryView).GetProperty("StageModelRoot") != null
                    && typeof(StoryView).GetProperty("IsStageReady") != null
                    && typeof(StoryView).GetProperty("TopBarFraction") != null;
                check("storyView.dualOverrideApi", hasOverride, "api=True");

                var devSource = File.Exists(DevScriptPath) ? File.ReadAllText(DevScriptPath) : string.Empty;
                var hostSource = File.Exists(HostScriptPath) ? File.ReadAllText(HostScriptPath) : string.Empty;
                check("guard.devEntryCompiledOnlyInDev",
                    devSource.StartsWith("#if UNITY_EDITOR || DEVELOPMENT_BUILD")
                    && !hostSource.StartsWith("#if UNITY_EDITOR || DEVELOPMENT_BUILD")
                    && hostSource.Contains("MultiBudget"),
                    "dev=" + devSource.Length + " host=" + hostSource.Length);

                check("release.sceneUntouched", !ReleaseSceneHasDualHook(),
                    "releaseHookFound=" + ReleaseSceneHasDualHook());
                var releaseApk = Path.Combine(MobileCi.ProjectRoot, "Builds", "DeskPet-release.apk");
                if (File.Exists(releaseApk))
                {
                    var devInCompiled = ReleaseCompiledMetadataHasDev(releaseApk);
                    check("release.compiledMetadataNoDualSpike", !devInCompiled,
                        "compiledDevFound=" + devInCompiled + " (MonoScript 名称在 globalgamemanagers.assets 中保留，见 Release 说明)");
                }
                check("dev.autoAttachGuard",
                    devSource.Contains("SceneHook") && devSource.Contains("sceneLoaded") && devSource.Contains("RuntimeInitializeOnLoadMethod"),
                    "autoAttach=True");
                check("dev.testApkUsesReleaseScenes",
                    devSource.Contains("ReleaseStorySceneName") && !devSource.Contains("bLoaded=True"),
                    "releaseScenesOnly=True");
                var startStart = devSource.IndexOf("private void Start()", StringComparison.Ordinal);
                var startBody = startStart >= 0
                    ? devSource.Substring(startStart, Math.Min(900, devSource.Length - startStart)) : string.Empty;
                check("startup.noBLoad",
                    startBody.Length > 0 && startBody.Contains("bLoaded=False")
                    && !startBody.Contains("SwitchTo") && !startBody.Contains("EnableDual") && !startBody.Contains("LoadOrSwitch"),
                    "startBlockClean=True");
            }
            catch (Exception e)
            {
                check("exception", false, e.GetType().Name + ": " + e.Message);
            }

            var json = "{\"total\":" + (passed + failed) + ",\"passed\":" + passed + ",\"failed\":" + failed
                + ",\"cases\":[" + string.Join(",", cases.ToArray()) + "]}";
            var jsonPath = Path.Combine(outDir, "d2-spike-selftest.json");
            File.WriteAllText(jsonPath, json);
            Debug.Log("CI_D2_SELFTEST_RESULT passed=" + passed + " failed=" + failed + " json=" + jsonPath);
            if (Application.isBatchMode) EditorApplication.Exit(failed == 0 ? 0 : 1);
        }

        private static bool ReleaseCompiledMetadataHasDev(string apkPath)
        {
            try
            {
                using (var zip = ZipFile.OpenRead(apkPath))
                {
                    foreach (var entry in zip.Entries)
                    {
                        var name = entry.FullName ?? string.Empty;
                        if (!name.EndsWith(".so", StringComparison.OrdinalIgnoreCase)
                            && !name.EndsWith("global-metadata.dat", StringComparison.OrdinalIgnoreCase)
                            && !name.EndsWith("Assembly-CSharp.dll", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        using (var stream = entry.Open())
                        using (var memory = new MemoryStream())
                        {
                            stream.CopyTo(memory);
                            var bytes = memory.ToArray();
                            if (ContainsAscii(bytes, "DualModelSpike") || ContainsAscii(bytes, "DualModelLayout"))
                            {
                                return true;
                            }
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[D2SpikeCi] 读取 Release APK 失败：" + e.Message);
                return true;
            }

            return false;
        }

        private static bool ContainsAscii(byte[] data, string needle)
        {
            if (data == null || string.IsNullOrEmpty(needle)) return false;
            var target = Encoding.ASCII.GetBytes(needle);
            for (var i = 0; i <= data.Length - target.Length; i++)
            {
                var hit = true;
                for (var j = 0; j < target.Length; j++)
                {
                    if (data[i + j] != target[j])
                    {
                        hit = false;
                        break;
                    }
                }

                if (hit) return true;
            }

            return false;
        }

        private static bool ReleaseSceneHasDualHook()
        {
            if (!File.Exists(ReleaseScenePath)) return false;
            var text = File.ReadAllText(ReleaseScenePath);
            foreach (var meta in new[] { DevScriptPath + ".meta", HostScriptPath + ".meta" })
            {
                if (!File.Exists(meta)) continue;
                var guid = ReadGuid(meta);
                if (!string.IsNullOrEmpty(guid) && text.Contains(guid)) return true;
            }

            return false;
        }

        private static void SetDefineSymbol(BuildTargetGroup group, string symbol, bool enabled)
        {
            var raw = PlayerSettings.GetScriptingDefineSymbolsForGroup(group);
            var symbols = new List<string>((raw ?? string.Empty)
                .Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries));
            var index = symbols.IndexOf(symbol);
            if (enabled && index < 0) symbols.Add(symbol);
            else if (!enabled && index >= 0) symbols.RemoveAt(index);
            PlayerSettings.SetScriptingDefineSymbolsForGroup(group, string.Join(";", symbols.ToArray()));
        }

        private static string ReadGuid(string metaPath)
        {
            foreach (var line in File.ReadAllLines(metaPath))
            {
                if (line.StartsWith("guid:", StringComparison.Ordinal))
                {
                    return line.Substring(5).Trim();
                }
            }

            return string.Empty;
        }
    }
}
