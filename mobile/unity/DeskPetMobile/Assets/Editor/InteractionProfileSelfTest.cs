using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using DeskPet;
using DeskPet.Story;
using Live2D.Cubism.Core;
using Live2D.Cubism.Framework;
using Live2D.Cubism.Rendering;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace DeskPet.EditorTools
{
    /// <summary>
    /// 互动人设编辑器自检：19 键 + idleChat 存储/即时生效/隔离/重启/恢复默认/空行/损坏/原子写/
    /// 旧 profile 的 alarm* 清理、导出（取消/失败/无密钥）与独立面板 UI。
    /// </summary>
    public static class InteractionProfileSelfTest
    {
        private const string PortraitScene = "Assets/Scenes/PetPortrait.unity";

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
            var workDir = Path.Combine(outDir, "interaction-profile-tests");
            if (Directory.Exists(workDir)) Directory.Delete(workDir, true);
            Directory.CreateDirectory(workDir);
            Report.startedAt = DateTime.UtcNow.ToString("o");
            Report.workDir = workDir;
            Report.cases.Clear();

            try
            {
                RunPureCases(Report, workDir);
                RunUiCases(Report, workDir);
            }
            catch (Exception e)
            {
                AddCase(Report, "exception", "no exception",
                    e.GetType().Name + ": " + e.Message + "\n" + e.StackTrace, false);
                Debug.LogException(e);
            }
            finally
            {
                InteractionProfileStore.ResetTestHooks();
                InteractionProfileStore.ResetDataRootForTest();
                InteractionProfileStore.SetActiveModelIdForTest(string.Empty);
                InteractionProfileExporter.ResetTestHooks();
                ChatConfigStore.ResetTestHooks();
                ChatConfigStore.ResetDataRootForTest();
                SettingsStore.ResetTestHooks();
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

            var jsonPath = Path.Combine(outDir, "interaction-profile-selftest.json");
            File.WriteAllText(jsonPath, JsonUtility.ToJson(Report, true), new UTF8Encoding(false));
            Debug.Log("CI_PROFILE_RESULT ok=" + (Report.failed == 0)
                + " total=" + Report.total
                + " passed=" + Report.passed
                + " failed=" + Report.failed
                + " json=" + jsonPath);
            if (Report.failed > 0)
            {
                foreach (var item in Report.cases)
                {
                    if (item.pass) continue;
                    Debug.LogError("CI_PROFILE_FAIL " + item.name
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
            var settingsPath = Path.Combine(workDir, "pure-settings.json");
            SettingsStore.SetFilePathForTest(settingsPath);
            SettingsStore.ResetTestHooks();
            SettingsStore.ResetToDefaults();
            SettingsStore.Save();
            var settingsBefore = File.ReadAllText(settingsPath);

            KeyssAndLabelsCases(report);
            EditAllCases(report, workDir, settingsPath, settingsBefore);
            IsolationCases(report, workDir);
            RestartCases(report, workDir);
            BlankAndOverlongCases(report, workDir);
            CorruptAndCompatCases(report, workDir);
            AlarmRemovalCases(report, workDir);
            AtomicFailCases(report, workDir, settingsPath, settingsBefore);
            ExportJsonCases(report, workDir);
            CapabilityCases(report);
        }

        private static void CapabilityCases(TestReport report)
        {
            var noModel = PetZoneCapability.Probe(null, "no-model");
            Check(report, "capability.noModel", true,
                !noModel.ProbeOk && noModel.AvailableZones.Count == 0
                && !noModel.IsKeyAvailable("pokeTail") && !noModel.IsKeyAvailable("pokeEar")
                && noModel.ReasonFor("pokeTail") == InteractionProfileTexts.DisabledProbeFailed
                && noModel.ReasonFor("hover") == InteractionProfileTexts.DisabledReserved
                && noModel.IsKeyAvailable("idleChat")
                && noModel.IsKeyAvailable("swing") && noModel.IsKeyAvailable("sleepYawn")
                && noModel.IsKeyAvailable("sleepZzz") && noModel.IsKeyAvailable("wakeLine"));

            var fullNames = new[]
            {
                "耳朵", "头发", "脸", "头", "胸", "短裙", "身体", "尾巴", "腿"
            };
            var full = PetZoneCapability.FromNamesForTest("mock-full", fullNames);
            Check(report, "capability.mockFull", true,
                full.ProbeOk
                && full.IsZoneAvailable(PetZone.Ear) && full.IsZoneAvailable(PetZone.Tail)
                && full.IsZoneAvailable(PetZone.Skirt) && full.IsZoneAvailable(PetZone.Leg)
                && full.IsZoneAvailable(PetZone.Face) && full.IsZoneAvailable(PetZone.Hair)
                && full.IsZoneAvailable(PetZone.Chest) && full.IsZoneAvailable(PetZone.Body)
                && full.IsZoneAvailable(PetZone.Head)
                && full.IsKeyAvailable("pokeHead") && full.IsKeyAvailable("pokeBody")
                && full.IsKeyAvailable("pokeLow") && full.IsKeyAvailable("pokeEar")
                && full.IsKeyAvailable("pokeHair") && full.IsKeyAvailable("pokeSkirt")
                && full.IsKeyAvailable("pokeTail") && full.IsKeyAvailable("ruaStart")
                && full.IsKeyAvailable("ruaEnd") && full.IsKeyAvailable("swing")
                && full.IsKeyAvailable("sleepYawn") && full.IsKeyAvailable("sleepZzz")
                && full.IsKeyAvailable("wakeLine") && full.IsKeyAvailable("idleChat")
                && full.AvailablePokeKeys.Contains("pokeTail")
                && full.AvailablePokeKeys.Contains("pokeEar"));

            var reservedOk = true;
            foreach (var key in PetZoneCapability.ReservedKeys)
            {
                if (full.IsKeyAvailable(key)
                    || full.ReasonFor(key) != InteractionProfileTexts.DisabledReserved)
                {
                    reservedOk = false;
                    break;
                }
            }

            Check(report, "capability.reservedKeys", true, reservedOk);

            var noTail = PetZoneCapability.FromNamesForTest("mock-no-tail", new[]
            {
                "耳朵", "头发", "脸", "头", "胸", "短裙", "身体", "腿"
            });
            Check(report, "capability.mockNoTail", true,
                noTail.ProbeOk && !noTail.IsZoneAvailable(PetZone.Tail)
                && !noTail.IsKeyAvailable("pokeTail")
                && noTail.ReasonFor("pokeTail") == InteractionProfileTexts.DisabledNoPart
                && noTail.IsKeyAvailable("pokeHead") && noTail.IsKeyAvailable("pokeSkirt")
                && noTail.IsKeyAvailable("pokeEar")
                && !noTail.AvailablePokeKeys.Contains("pokeTail"));

            var noEarTail = PetZoneCapability.FromNamesForTest("mock-no-ear-tail", new[]
            {
                "头发", "脸", "头", "胸", "短裙", "身体", "腿"
            });
            Check(report, "capability.mockNoEarTail", true,
                noEarTail.ProbeOk
                && !noEarTail.IsZoneAvailable(PetZone.Ear)
                && !noEarTail.IsZoneAvailable(PetZone.Tail)
                && !noEarTail.IsKeyAvailable("pokeEar")
                && !noEarTail.IsKeyAvailable("pokeTail")
                && noEarTail.ReasonFor("pokeEar") == InteractionProfileTexts.DisabledNoPart
                && noEarTail.IsKeyAvailable("pokeHair")
                && noEarTail.IsKeyAvailable("ruaStart") && noEarTail.IsKeyAvailable("ruaEnd"));

            var bodyOnly = PetZoneCapability.FromNamesForTest("mock-body-only", new[]
            {
                "身体", "短裙", "腿"
            });
            Check(report, "capability.mockBodyOnly", true,
                bodyOnly.ProbeOk && bodyOnly.IsKeyAvailable("pokeBody")
                && bodyOnly.IsKeyAvailable("pokeSkirt") && bodyOnly.IsKeyAvailable("pokeLow")
                && !bodyOnly.IsKeyAvailable("pokeHead") && !bodyOnly.IsKeyAvailable("ruaStart")
                && !bodyOnly.IsKeyAvailable("ruaEnd"));

            var unknown = PetZoneCapability.FromNamesForTest("mock-unknown", new[]
            {
                "Part1", "ArtMesh2"
            });
            Check(report, "capability.unknownNames", true,
                !unknown.ProbeOk && unknown.AvailableZones.Count == 0
                && !unknown.IsKeyAvailable("pokeTail")
                && unknown.ReasonFor("pokeTail") == InteractionProfileTexts.DisabledProbeFailed);

            var hiddenTail = PetZoneCapability.FromNamesForTest("mock-hidden-tail", fullNames, new[]
            {
                PetZone.Ear, PetZone.Hair, PetZone.Face, PetZone.Head,
                PetZone.Chest, PetZone.Skirt, PetZone.Body, PetZone.Leg
            });
            Check(report, "capability.opaqueSamplingGatesNamed", true,
                hiddenTail.ProbeOk && !hiddenTail.IsZoneAvailable(PetZone.Tail)
                && !hiddenTail.IsKeyAvailable("pokeTail")
                && hiddenTail.ReasonFor("pokeTail") == InteractionProfileTexts.DisabledNoPart
                && hiddenTail.IsZoneAvailable(PetZone.Ear));

            var allZones = new[]
            {
                PetZone.Ear, PetZone.Hair, PetZone.Face, PetZone.Head, PetZone.Chest,
                PetZone.Skirt, PetZone.Body, PetZone.Tail, PetZone.Leg
            };
            var faceDetail = PetZoneCapability.FromSamplesForTest("tok-face-detail",
                new[] { "FaceDetail" }, allZones);
            var surface = PetZoneCapability.FromSamplesForTest("tok-surface",
                new[] { "Surface" }, allZones);
            var heart = PetZoneCapability.FromSamplesForTest("tok-heart",
                new[] { "Heart" }, allZones);
            var wear = PetZoneCapability.FromSamplesForTest("tok-wear",
                new[] { "Wear" }, allZones);
            var warm = PetZoneCapability.FromSamplesForTest("tok-warm",
                new[] { "Warm" }, allZones);
            var legacy = PetZoneCapability.FromSamplesForTest("tok-legacy",
                new[] { "Legacy" }, allZones);
            var ponytail = PetZoneCapability.FromSamplesForTest("tok-ponytail",
                new[] { "Ponytail" }, allZones);
            Check(report, "capability.tokens.collisions", true,
                faceDetail.IsZoneAvailable(PetZone.Face)
                && !faceDetail.IsZoneAvailable(PetZone.Tail)
                && !surface.IsZoneAvailable(PetZone.Face)
                && !heart.IsZoneAvailable(PetZone.Ear)
                && !wear.IsZoneAvailable(PetZone.Ear)
                && !warm.IsZoneAvailable(PetZone.Ear)
                && !legacy.IsZoneAvailable(PetZone.Leg)
                && !ponytail.IsZoneAvailable(PetZone.Tail));

            var positiveNames = new[]
            {
                "tail", "_tail", "RightTail", "TailMesh", "ArtMesh_Tail_01", "尾巴",
                "ear", "LeftEar", "ear_01", "耳朵", "耳朵→",
                "face", "FaceMesh", "脸", "hair", "LongHair", "头发",
                "head", "头", "chest", "胸", "skirt", "短裙", "body", "身体",
                "leg", "RightLeg", "腿"
            };
            var positiveOk = true;
            foreach (var name in positiveNames)
            {
                var cap = PetZoneCapability.FromSamplesForTest("tok-pos", new[] { name }, allZones);
                if (cap.AvailableZones.Count == 0)
                {
                    positiveOk = false;
                    break;
                }
            }

            Check(report, "capability.tokens.positive", true, positiveOk);

            var skirtInTailUv = PetZoneCapability.FromSamplesForTest("mock-skirt-tail-uv",
                new[] { "短裙" }, new[] { PetZone.Skirt, PetZone.Tail });
            Check(report, "capability.skirtTailUvNoTail", true,
                skirtInTailUv.IsZoneAvailable(PetZone.Skirt)
                && !skirtInTailUv.IsZoneAvailable(PetZone.Tail)
                && !skirtInTailUv.IsKeyAvailable("pokeTail"));

            var namedButHidden = PetZoneCapability.FromSamplesForTest("mock-tail-hidden",
                new[] { "Tail" }, new PetZone[0]);
            Check(report, "capability.namedHiddenTail", true,
                namedButHidden.ProbeOk && !namedButHidden.IsZoneAvailable(PetZone.Tail)
                && !namedButHidden.IsKeyAvailable("pokeTail"));
        }

        private static void KeyssAndLabelsCases(TestReport report)
        {
            var expectedKeys = new[]
            {
                "pokeHead", "pokeBody", "pokeLow", "swing", "hover",
                "ruaStart", "ruaEnd", "petShort", "petMid", "petLong",
                "pokeEar", "pokeHair", "pokeSkirt", "pokeTail",
                "sleepYawn", "sleepZzz", "wakeSurprise", "wakeYawn", "wakeLine"
            };
            var labels = new Dictionary<string, string>
            {
                { "pokeHead", "戳头" }, { "pokeBody", "戳身" }, { "pokeLow", "戳腿" },
                { "swing", "甩晕" }, { "hover", "悬停" }, { "ruaStart", "摸头开始" },
                { "ruaEnd", "摸头结束" }, { "petShort", "短摸" }, { "petMid", "中摸" },
                { "petLong", "长摸" }, { "pokeEar", "戳耳" }, { "pokeHair", "戳头发" },
                { "pokeSkirt", "戳裙" }, { "pokeTail", "戳尾巴" }, { "sleepYawn", "睡意哈欠" },
                { "sleepZzz", "睡着" }, { "wakeSurprise", "惊醒" }, { "wakeYawn", "醒来哈欠" },
                { "wakeLine", "醒来台词" }, { "idleChat", "待机闲聊" }
            };
            var keys = PetLines.OrderedKeys;
            Check(report, "profile.keys.count", 19, keys.Count);
            Check(report, "profile.keys.order", string.Join(",", expectedKeys),
                string.Join(",", keys));
            var allHas = expectedKeys.All(k => PetLines.Has(k));
            var allLabel = expectedKeys.All(k => InteractionProfileTexts.LabelFor(k) == labels[k])
                && InteractionProfileTexts.LabelFor("idleChat") == labels["idleChat"];
            var allDefaults = expectedKeys.All(k => PetLines.DefaultFor(k).Length > 0);
            Check(report, "profile.keys.all19", true, allHas && allDefaults);
            Check(report, "profile.labels.all", true, allLabel);
            var allKeys = InteractionProfileStore.AllKeys;
            Check(report, "profile.allKeys.20", 20, allKeys.Count);
            Check(report, "profile.allKeys.idleLast", "idleChat", allKeys[allKeys.Count - 1]);
            Check(report, "profile.alarmKeys.removed", true,
                !PetLines.Has("alarmLunch") && !PetLines.Has("alarmDinner")
                && !PetLines.Has("alarmSleep") && !PetLines.Has("alarmLate")
                && InteractionProfileTexts.LabelFor("alarmLunch") == string.Empty
                && InteractionProfileTexts.LabelFor("alarmDinner") == string.Empty
                && InteractionProfileTexts.LabelFor("alarmSleep") == string.Empty
                && InteractionProfileTexts.LabelFor("alarmLate") == string.Empty
                && PetLines.Pick("alarmLunch") == string.Empty
                && PetLines.At("alarmLate", 0) == string.Empty);
            Check(report, "profile.idle.default10", 10, PetChatter.GetDefaultLines().Length);
            Check(report, "profile.unknownKey", true,
                !PetLines.Has("不存在的键") && PetLines.Pick("不存在的键") == string.Empty
                && PetLines.At("不存在的键", 0) == string.Empty);
        }

        private static void EditAllCases(TestReport report, string workDir, string settingsPath,
            string settingsBefore)
        {
            var root = Path.Combine(workDir, "edit-root");
            InteractionProfileStore.SetDataRootForTest(root);
            InteractionProfileStore.ResetTestHooks();
            InteractionProfileStore.SetActiveModelIdForTest("model-a");

            var overrides = new InteractionProfileData { modelId = "model-a" };
            foreach (var key in PetLines.OrderedKeys)
            {
                overrides.lines[key] = new List<string> { key + "-一", key + "-二" };
            }

            overrides.idleChat = new List<string> { "闲聊一", "闲聊二" };
            Check(report, "profile.save.modelA", InteractionProfileSaveResult.Ok,
                InteractionProfileStore.Save("model-a", overrides));

            var path = InteractionProfileStore.ProfilePath("model-a");
            Check(report, "profile.file.exists", true,
                File.Exists(path) && File.Exists(path + ".bak")
                && !File.Exists(path + ".tmp") && !File.Exists(path + ".old"));

            var json = File.ReadAllText(path, Encoding.UTF8);
            var rootObj = MiniJson.ParseObject(json);
            var linesObj = rootObj != null && rootObj.ContainsKey("lines")
                ? MiniJson.AsObject(rootObj["lines"]) : null;
            var idleArr = rootObj != null && rootObj.ContainsKey("idleChat")
                ? MiniJson.AsArray(rootObj["idleChat"]) : null;
            var schemaOk = rootObj != null
                && MiniJson.AsInt(rootObj["version"]) == InteractionProfileStore.Version
                && MiniJson.AsString(rootObj["modelId"]) == "model-a"
                && linesObj != null && linesObj.Count == 19
                && idleArr != null && idleArr.Count == 2
                && MinJsonStrings(idleArr).SequenceEqual(new[] { "闲聊一", "闲聊二" });
            if (schemaOk)
            {
                foreach (var key in PetLines.OrderedKeys)
                {
                    object raw;
                    if (!linesObj.TryGetValue(key, out raw))
                    {
                        schemaOk = false;
                        break;
                    }

                    var arr = MiniJson.AsArray(raw);
                    if (arr == null || !MinJsonStrings(arr).SequenceEqual(new[] { key + "-一", key + "-二" }))
                    {
                        schemaOk = false;
                        break;
                    }
                }
            }

            Check(report, "profile.file.schema", true, schemaOk);

            var immediateOk = true;
            foreach (var key in PetLines.OrderedKeys)
            {
                var a = PetLines.At(key, 0);
                var b = PetLines.At(key, 1);
                var picked = PetLines.Pick(key);
                if (a != key + "-一" || b != key + "-二"
                    || (picked != key + "-一" && picked != key + "-二"))
                {
                    immediateOk = false;
                    break;
                }
            }

            Check(report, "profile.immediate.all19", true, immediateOk);
            Check(report, "profile.immediate.idle", "闲聊一|闲聊二",
                string.Join("|", InteractionProfileStore.GetActiveIdleChat()));
            Check(report, "profile.settings.untouched", settingsBefore, File.ReadAllText(settingsPath));
            Check(report, "profile.manual.untouched", true,
                SettingsStore.Current.manualExpressions.Count == 0
                && string.IsNullOrEmpty(SettingsStore.Current.manualMotion));
        }

        private static void IsolationCases(TestReport report, string workDir)
        {
            var root = Path.Combine(workDir, "isolation-root");
            InteractionProfileStore.SetDataRootForTest(root);
            InteractionProfileStore.ResetTestHooks();
            var a = new InteractionProfileData { modelId = "iso-a" };
            a.lines["pokeHead"] = new List<string> { "A头" };
            a.idleChat = new List<string> { "A闲聊" };
            var b = new InteractionProfileData { modelId = "iso-b" };
            b.lines["pokeHead"] = new List<string> { "B头" };
            b.idleChat = new List<string> { "B闲聊" };
            InteractionProfileStore.Save("iso-a", a);
            InteractionProfileStore.Save("iso-b", b);

            InteractionProfileStore.SetActiveModelIdForTest("iso-a");
            Check(report, "profile.isolation.a", "A头|A闲聊",
                PetLines.At("pokeHead", 0) + "|" + InteractionProfileStore.GetActiveIdleChat()[0]);
            InteractionProfileStore.SetActiveModelIdForTest("iso-b");
            Check(report, "profile.isolation.b", "B头|B闲聊",
                PetLines.At("pokeHead", 0) + "|" + InteractionProfileStore.GetActiveIdleChat()[0]);
            Check(report, "profile.isolation.bFallbackBody", PetLines.DefaultFor("pokeBody")[0],
                PetLines.At("pokeBody", 0));
            InteractionProfileStore.SetActiveModelIdForTest("iso-c");
            Check(report, "profile.isolation.cDefault", true,
                PetLines.At("pokeHead", 0) == PetLines.DefaultFor("pokeHead")[0]
                && InteractionProfileStore.GetActiveIdleChat().Length == 10);
            InteractionProfileStore.SetActiveModelIdForTest("iso-a");
            Check(report, "profile.isolation.aKept", "A头", PetLines.At("pokeHead", 0));
            Check(report, "profile.reset.a", true, InteractionProfileStore.ResetToDefaults("iso-a"));
            Check(report, "profile.reset.aGone", true,
                !File.Exists(InteractionProfileStore.ProfilePath("iso-a"))
                && !File.Exists(InteractionProfileStore.ProfilePath("iso-a") + ".bak")
                && PetLines.At("pokeHead", 0) == PetLines.DefaultFor("pokeHead")[0]);
            InteractionProfileStore.SetActiveModelIdForTest("iso-b");
            Check(report, "profile.reset.bKept", "B头", PetLines.At("pokeHead", 0));
        }

        private static void RestartCases(TestReport report, string workDir)
        {
            var root = Path.Combine(workDir, "restart-root");
            InteractionProfileStore.SetDataRootForTest(root);
            var p = new InteractionProfileData { modelId = "restart-model" };
            p.lines["pokeEar"] = new List<string> { "重启耳一", "重启耳二" };
            p.lines["wakeLine"] = new List<string> { "重启醒来" };
            p.idleChat = new List<string> { "重启闲聊" };
            InteractionProfileStore.Save("restart-model", p);

            InteractionProfileStore.ClearCacheForTest();
            InteractionProfileStore.SetActiveModelIdForTest("restart-model");
            var effective = InteractionProfileStore.LoadEffective("restart-model");
            Check(report, "profile.restart.lines", "重启耳一|重启耳二|重启醒来",
                PetLines.At("pokeEar", 0) + "|" + PetLines.At("pokeEar", 1) + "|"
                + PetLines.At("wakeLine", 0));
            Check(report, "profile.restart.idle", "重启闲聊",
                InteractionProfileStore.GetActiveIdleChat()[0]);
            Check(report, "profile.restart.defaultsFilled", true,
                effective.lines.Count == 19
                && effective.lines.ContainsKey("pokeHead")
                && effective.lines["pokeHead"].Count == PetLines.DefaultFor("pokeHead").Length
                && effective.lines["pokeEar"].Count == 2
                && effective.idleChat.Count == 1);
        }

        private static void BlankAndOverlongCases(TestReport report, string workDir)
        {
            var root = Path.Combine(workDir, "blank-root");
            InteractionProfileStore.SetDataRootForTest(root);
            InteractionProfileStore.SetActiveModelIdForTest("blank-model");
            var p = new InteractionProfileData { modelId = "blank-model" };
            p.lines["pokeHead"] = new List<string>
            {
                "  第一句  ", "", "   ", "第二句\r\n第三句", "  "
            };
            p.idleChat = new List<string> { "", "  闲聊  ", " " };
            InteractionProfileStore.Save("blank-model", p);
            Check(report, "profile.blank.trim", "第一句|第二句|第三句",
                string.Join("|", PetLines.At("pokeHead", 0) == "第一句"
                    && PetLines.At("pokeHead", 1) == "第二句"
                    && PetLines.At("pokeHead", 2) == "第三句"
                    ? new[] { "第一句", "第二句", "第三句" }
                    : new[] { PetLines.At("pokeHead", 0), PetLines.At("pokeHead", 1), PetLines.At("pokeHead", 2) }));
            Check(report, "profile.blank.idleTrim", "闲聊",
                InteractionProfileStore.GetActiveIdleChat().Length == 1
                    ? InteractionProfileStore.GetActiveIdleChat()[0]
                    : string.Join("|", InteractionProfileStore.GetActiveIdleChat()));

            var partial = new InteractionProfileData { modelId = "blank-model" };
            partial.lines["pokeBody"] = new List<string> { "身体自定义" };
            partial.lines["pokeHead"] = new List<string>();
            partial.idleChat = new List<string>();
            InteractionProfileStore.Save("blank-model", partial);
            var stored = InteractionProfileStore.Load("blank-model");
            Check(report, "profile.empty.fallbackDefault", true,
                PetLines.At("pokeHead", 0) == PetLines.DefaultFor("pokeHead")[0]
                && PetLines.At("pokeBody", 0) == "身体自定义"
                && InteractionProfileStore.GetActiveIdleChat().Length == 10
                && !stored.lines.ContainsKey("pokeHead")
                && !stored.lines.ContainsKey("idleChat"));
            Check(report, "profile.empty.idle", PetChatter.GetDefaultLines()[0],
                InteractionProfileStore.GetActiveIdleChat()[0]);

            var empty = new InteractionProfileData { modelId = "blank-model" };
            Check(report, "profile.empty.save", InteractionProfileSaveResult.Ok,
                InteractionProfileStore.Save("blank-model", empty));
            Check(report, "profile.empty.fileRemoved", true,
                !File.Exists(InteractionProfileStore.ProfilePath("blank-model"))
                && !File.Exists(InteractionProfileStore.ProfilePath("blank-model") + ".bak")
                && PetLines.At("pokeBody", 0) == PetLines.DefaultFor("pokeBody")[0]);

            var over = new InteractionProfileData { modelId = "over-model" };
            over.lines["pokeHead"] = new List<string> { new string('x', 600) };
            var many = new List<string>();
            for (var i = 0; i < 150; i++) many.Add("行" + i);
            over.lines["pokeBody"] = many;
            InteractionProfileStore.Save("over-model", over);
            InteractionProfileStore.SetActiveModelIdForTest("over-model");
            var head = InteractionProfileStore.GetActiveLines("pokeHead");
            var body = InteractionProfileStore.GetActiveLines("pokeBody");
            Check(report, "profile.overlong.cap", true,
                head.Length == 1 && head[0].Length == InteractionProfileStore.MaxLineLength
                && body.Length == InteractionProfileStore.MaxLinesPerKey
                && body[0] == "行0" && body[99] == "行99");
            Check(report, "profile.overlong.noCrash", true, PetLines.Pick("pokeHead").Length == 500);
        }

        private static void CorruptAndCompatCases(TestReport report, string workDir)
        {
            var root = Path.Combine(workDir, "corrupt-root");
            InteractionProfileStore.SetDataRootForTest(root);
            InteractionProfileStore.SetActiveModelIdForTest("corrupt-model");
            var p = new InteractionProfileData { modelId = "corrupt-model" };
            p.lines["pokeHead"] = new List<string> { "备份句" };
            InteractionProfileStore.Save("corrupt-model", p);
            var path = InteractionProfileStore.ProfilePath("corrupt-model");
            File.WriteAllText(path, "not-json{", new UTF8Encoding(false));
            InteractionProfileStore.ClearCacheForTest();
            Check(report, "profile.corrupt.recoverBak", "备份句", PetLines.At("pokeHead", 0));
            InteractionProfileData repaired;
            Check(report, "profile.corrupt.mainRepaired", true,
                InteractionProfileStore.TryParse(File.ReadAllText(path, Encoding.UTF8),
                    "corrupt-model", out repaired)
                && repaired.lines["pokeHead"][0] == "备份句");

            File.WriteAllText(path, "{bad", new UTF8Encoding(false));
            File.WriteAllText(path + ".bak", "{bad", new UTF8Encoding(false));
            InteractionProfileStore.ClearCacheForTest();
            Check(report, "profile.corrupt.fallbackDefault", PetLines.DefaultFor("pokeHead")[0],
                PetLines.At("pokeHead", 0));
            var fresh = new InteractionProfileData { modelId = "corrupt-model" };
            fresh.lines["pokeHead"] = new List<string> { "损坏后重存" };
            Check(report, "profile.corrupt.resave", InteractionProfileSaveResult.Ok,
                InteractionProfileStore.Save("corrupt-model", fresh));
            Check(report, "profile.corrupt.resavedLine", "损坏后重存", PetLines.At("pokeHead", 0));

            var mismatchPath = InteractionProfileStore.ProfilePath("mismatch-model");
            Directory.CreateDirectory(Path.GetDirectoryName(mismatchPath));
            File.WriteAllText(mismatchPath,
                "{\"version\":1,\"modelId\":\"other-model\",\"lines\":{\"pokeHead\":[\"不对\"]},\"idleChat\":[]}",
                new UTF8Encoding(false));
            InteractionProfileStore.ClearCacheForTest();
            InteractionProfileStore.SetActiveModelIdForTest("mismatch-model");
            Check(report, "profile.corrupt.modelIdMismatch", PetLines.DefaultFor("pokeHead")[0],
                PetLines.At("pokeHead", 0));

            var oldPath = InteractionProfileStore.ProfilePath("old-model");
            File.WriteAllText(oldPath,
                "{\"lines\":{\"pokeHead\":[\"旧文件句\"],\"unknownKey\":[\"x\"]}}",
                new UTF8Encoding(false));
            InteractionProfileStore.ClearCacheForTest();
            InteractionProfileStore.SetActiveModelIdForTest("old-model");
            Check(report, "profile.compat.oldPartial", true,
                PetLines.At("pokeHead", 0) == "旧文件句"
                && PetLines.At("pokeBody", 0) == PetLines.DefaultFor("pokeBody")[0]
                && InteractionProfileStore.GetActiveIdleChat().Length == 10);

            var weirdPath = InteractionProfileStore.ProfilePath("weird-model");
            File.WriteAllText(weirdPath,
                "{\"version\":\"x\",\"modelId\":\"weird-model\",\"lines\":{\"pokeHead\":\"notarray\",\"pokeBody\":[123,\"有效\"]},\"idleChat\":\"bad\"}",
                new UTF8Encoding(false));
            InteractionProfileStore.ClearCacheForTest();
            InteractionProfileStore.SetActiveModelIdForTest("weird-model");
            Check(report, "profile.compat.weirdTypes", true,
                PetLines.At("pokeHead", 0) == PetLines.DefaultFor("pokeHead")[0]
                && PetLines.At("pokeBody", 0) == "有效"
                && InteractionProfileStore.GetActiveIdleChat().Length == 10);
        }

        private static void AlarmRemovalCases(TestReport report, string workDir)
        {
            var root = Path.Combine(workDir, "alarm-legacy-root");
            InteractionProfileStore.SetDataRootForTest(root);
            InteractionProfileStore.ResetTestHooks();
            var legacyPath = InteractionProfileStore.ProfilePath("legacy-profile");
            Directory.CreateDirectory(Path.GetDirectoryName(legacyPath));
            File.WriteAllText(legacyPath,
                "{\"version\":1,\"modelId\":\"legacy-profile\",\"lines\":{"
                + "\"pokeHead\":[\"旧头\"],"
                + "\"alarmLunch\":[\"旧午饭\"],\"alarmDinner\":[\"旧晚饭\"],"
                + "\"alarmSleep\":[\"旧睡觉\"],\"alarmLate\":[\"旧熬夜\"]},"
                + "\"idleChat\":[\"旧闲聊\"]}",
                new UTF8Encoding(false));
            InteractionProfileStore.ClearCacheForTest();
            InteractionProfileStore.SetActiveModelIdForTest("legacy-profile");

            var effective = InteractionProfileStore.LoadEffective("legacy-profile");
            var loaded = InteractionProfileStore.Load("legacy-profile");
            Check(report, "profile.alarmLegacy.ignored", true,
                PetLines.At("pokeHead", 0) == "旧头"
                && InteractionProfileStore.GetActiveIdleChat()[0] == "旧闲聊"
                && effective.lines.Count == 19
                && !effective.lines.ContainsKey("alarmLunch")
                && !effective.lines.ContainsKey("alarmDinner")
                && !effective.lines.ContainsKey("alarmSleep")
                && !effective.lines.ContainsKey("alarmLate")
                && loaded.lines.Count == 1 && loaded.lines.ContainsKey("pokeHead")
                && !loaded.lines.ContainsKey("alarmLunch")
                && InteractionProfileStore.GetActiveLines("alarmLunch").Length == 0);

            var exportJson = InteractionProfileExporter.BuildJson("legacy-profile", "旧模型", effective);
            var exportRoot = MiniJson.ParseObject(exportJson);
            var exportLines = exportRoot != null && exportRoot.ContainsKey("lines")
                ? MiniJson.AsObject(exportRoot["lines"]) : null;
            Check(report, "profile.alarmLegacy.exportClean", true,
                exportLines != null && exportLines.Count == 19
                && !exportLines.ContainsKey("alarmLunch")
                && !exportLines.ContainsKey("alarmDinner")
                && !exportLines.ContainsKey("alarmSleep")
                && !exportLines.ContainsKey("alarmLate")
                && exportJson.IndexOf("alarm", StringComparison.Ordinal) < 0);

            Check(report, "profile.alarmLegacy.resave", InteractionProfileSaveResult.Ok,
                InteractionProfileStore.Save("legacy-profile", loaded));
            var savedJson = File.ReadAllText(legacyPath, Encoding.UTF8);
            var savedRoot = MiniJson.ParseObject(savedJson);
            var savedLines = savedRoot != null && savedRoot.ContainsKey("lines")
                ? MiniJson.AsObject(savedRoot["lines"]) : null;
            var savedIdle = savedRoot != null && savedRoot.ContainsKey("idleChat")
                ? MiniJson.AsArray(savedRoot["idleChat"]) : null;
            Check(report, "profile.alarmLegacy.savedClean", true,
                savedJson.IndexOf("alarm", StringComparison.Ordinal) < 0
                && savedLines != null && savedLines.Count == 1
                && savedLines.ContainsKey("pokeHead")
                && savedIdle != null && savedIdle.Count == 1);

            var onlyAlarmPath = InteractionProfileStore.ProfilePath("only-legacy");
            File.WriteAllText(onlyAlarmPath,
                "{\"version\":1,\"modelId\":\"only-legacy\",\"lines\":{"
                + "\"alarmLunch\":[\"只带提醒\"],\"alarmLate\":[\"只有熬夜\"]},\"idleChat\":[]}",
                new UTF8Encoding(false));
            InteractionProfileStore.ClearCacheForTest();
            InteractionProfileStore.SetActiveModelIdForTest("only-legacy");
            var onlyLoaded = InteractionProfileStore.Load("only-legacy");
            Check(report, "profile.alarmOnly.defaults", true,
                onlyLoaded.lines.Count == 0
                && PetLines.At("pokeHead", 0) == PetLines.DefaultFor("pokeHead")[0]
                && InteractionProfileStore.LoadEffective("only-legacy").lines.Count == 19);
            InteractionProfileStore.Save("only-legacy", onlyLoaded);
            Check(report, "profile.alarmOnly.fileRemoved", true,
                !File.Exists(onlyAlarmPath));
        }

        private static void AtomicFailCases(TestReport report, string workDir, string settingsPath,
            string settingsBefore)
        {
            var root = Path.Combine(workDir, "fail-root");
            InteractionProfileStore.SetDataRootForTest(root);
            InteractionProfileStore.SetActiveModelIdForTest("fail-model");
            var p = new InteractionProfileData { modelId = "fail-model" };
            p.lines["pokeHead"] = new List<string> { "写入失败句" };
            InteractionProfileStore.TestFailWrite = step => step == "profile.write";
            Check(report, "profile.fail.writeResult", InteractionProfileSaveResult.WriteFailed,
                InteractionProfileStore.Save("fail-model", p));
            var path = InteractionProfileStore.ProfilePath("fail-model");
            Check(report, "profile.fail.noResidue", true,
                !File.Exists(path + ".tmp") && !File.Exists(path + ".old")
                && !File.Exists(path));
            Check(report, "profile.fail.cacheImmediate", "写入失败句", PetLines.At("pokeHead", 0));
            InteractionProfileStore.TestFailWrite = null;
            Check(report, "profile.fail.retryOk", InteractionProfileSaveResult.Ok,
                InteractionProfileStore.Save("fail-model", p));
            Check(report, "profile.fail.retryFile", true, File.Exists(path));
            Check(report, "profile.fail.settingsUntouched", settingsBefore, File.ReadAllText(settingsPath));
        }

        private static void ExportJsonCases(TestReport report, string workDir)
        {
            var profileRoot = Path.Combine(workDir, "export-profile-root");
            var chatRoot = Path.Combine(workDir, "export-chat-root");
            InteractionProfileStore.SetDataRootForTest(profileRoot);
            ChatConfigStore.SetDataRootForTest(chatRoot);
            ChatConfigStore.ResetTestHooks();
            var p = new InteractionProfileData { modelId = "export-model" };
            p.lines["pokeHead"] = new List<string> { "他说\"你好\"\\路径", "第二句" };
            p.idleChat = new List<string> { "导出闲聊" };
            InteractionProfileStore.Save("export-model", p);
            ChatConfigStore.SaveLlm(new LlmConfig
            {
                baseUrl = "http://127.0.0.1:9931/v1",
                apiKey = "sk-secret-export-123",
                model = "secret-model"
            });
            var cfg = ChatConfigStore.LoadModelConfig("export-model");
            cfg.persona.name = "秘密人设";
            cfg.persona.desc = "秘密性格";
            cfg.persona.style = "秘密风格";
            cfg.persona.greeting = "秘密开场";
            ChatConfigStore.SaveModelConfig(cfg);
            ChatConfigStore.SaveHistory("export-model", new List<ChatMessage>
            {
                new ChatMessage("user", "秘密聊天")
            });

            var effective = InteractionProfileStore.LoadEffective("export-model");
            var json = InteractionProfileExporter.BuildJson("export-model", "测试角色", effective);
            var root = MiniJson.ParseObject(json);
            var linesObj = root != null && root.ContainsKey("lines")
                ? MiniJson.AsObject(root["lines"]) : null;
            var idleArr = root != null && root.ContainsKey("idleChat")
                ? MiniJson.AsArray(root["idleChat"]) : null;
            var headArr = linesObj != null && linesObj.ContainsKey("pokeHead")
                ? MiniJson.AsArray(linesObj["pokeHead"]) : null;
            Check(report, "profile.export.schema", true,
                root != null && root.Count == 5
                && MiniJson.AsInt(root["version"]) == InteractionProfileStore.Version
                && MiniJson.AsString(root["modelId"]) == "export-model"
                && MiniJson.AsString(root["modelName"]) == "测试角色"
                && linesObj != null && linesObj.Count == 19
                && idleArr != null && idleArr.Count == 1
                && MinJsonStrings(idleArr).SequenceEqual(new[] { "导出闲聊" }));
            Check(report, "profile.export.roundtrip", "他说\"你好\"\\路径|第二句",
                headArr != null && headArr.Count == 2
                    ? MinJsonStrings(headArr).Aggregate((a, b) => a + "|" + b)
                    : "missing");
            var forbidden = new[]
            {
                "sk-secret-export-123", "secret-model", "秘密人设", "秘密性格",
                "秘密风格", "秘密开场", "秘密聊天", "apiKey", "persona", "messages",
                "avatar", "alarmLunch", "alarmDinner", "alarmSleep", "alarmLate"
            };
            Check(report, "profile.export.noSecrets", true,
                forbidden.All(f => json.IndexOf(f, StringComparison.Ordinal) < 0));
            var fileName = InteractionProfileExporter.BuildFileName("测试/角色:甲",
                new DateTime(2026, 12, 19, 21, 30, 45));
            Check(report, "profile.export.fileName", "profile-测试_角色_甲-20261219-213045.json",
                fileName);
            var emptyName = InteractionProfileExporter.BuildFileName("   ", new DateTime(2026, 12, 19, 1, 2, 3));
            Check(report, "profile.export.fileNameEmpty", true,
                emptyName == "profile-模型-20261219-010203.json"
                && !emptyName.Contains("/") && !emptyName.Contains("\\"));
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
            SettingsStore.ResetTestHooks();
            SettingsStore.ResetToDefaults();
            SettingsStore.Save();
            var chatRoot = Path.Combine(workDir, "ui-chat");
            ChatConfigStore.SetDataRootForTest(chatRoot);
            ChatConfigStore.ResetTestHooks();
            var profileRoot = Path.Combine(workDir, "ui-profiles");
            InteractionProfileStore.SetDataRootForTest(profileRoot);
            InteractionProfileStore.ResetTestHooks();
            InteractionProfileStore.SetActiveModelIdForTest(string.Empty);
            InteractionProfileExporter.ResetTestHooks();
            SettingsStore.Current.autoMode = true;
            SettingsStore.Current.bubbleEnabled = true;
            SettingsStore.Current.chatterEnabled = true;
            SettingsStore.Current.manualExpressions.Clear();
            SettingsStore.Current.manualMotion = string.Empty;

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
            var loadedA = host.LoadForTest(dafeiyu, dafeiyuModel3, "profile-ui-a", "测试甲");
            Check(report, "ui.modelA.loaded", true,
                loadedA && host.CurrentModel != null
                && InteractionProfileStore.ActiveModelId == "profile-ui-a");
            if (!loadedA || host.CurrentModel == null) return;

            var chatter = host.GetComponent<PetChatter>();
            if (chatter == null) chatter = host.gameObject.AddComponent<PetChatter>();
            var interact = host.GetComponent<PetInteract>();
            if (interact == null) interact = UnityEngine.Object.FindObjectOfType<PetInteract>();
            var sleep = host.GetComponent<PetSleep>();

            panel.Open();
            panel.SelectGroup("互动");
            var chatButton = FindButtonByLabel(null, ChatTexts.EntryButton);
            var profileButton = FindButtonByLabel(null, InteractionProfileTexts.EntryButton);
            var styleOk = chatButton != null && profileButton != null;
            if (styleOk)
            {
                var chatImage = chatButton.GetComponent<Image>();
                var profileImage = profileButton.GetComponent<Image>();
                var chatText = chatButton.GetComponentInChildren<Text>(true);
                var profileText = profileButton.GetComponentInChildren<Text>(true);
                styleOk = chatImage != null && profileImage != null
                    && chatText != null && profileText != null
                    && chatImage.sprite == profileImage.sprite
                    && ColorDistance(chatImage.color, profileImage.color) < 0.001f
                    && chatText.fontSize == profileText.fontSize
                    && ColorDistance(chatText.color, profileText.color) < 0.001f;
            }

            Check(report, "ui.entry.primaryStyle", true, styleOk);
            var clicked = panel.ClickProfileEntryForTest();
            var editor = panel.ProfileEditorPanel;
            Check(report, "ui.entry.clicked", true,
                clicked && editor != null && panel.IsProfileEditorOpen
                && editor.IsOpen && !panel.IsOpen);
            if (editor == null) return;
            Check(report, "ui.open.guards", true,
                !ChatSessionState.Active && !SettingsPanel.Blocking
                && editor.RootForTest != null && editor.RootForTest.GetComponent<Image>() == null
                && editor.RootForTest.GetComponent<Button>() == null
                && editor.CardForTest != null
                && editor.CardForTest.GetComponent<Image>() != null
                && editor.CardForTest.GetComponent<Image>().raycastTarget
                && (interact == null || interact.IsInteractionAllowedForTest));
            Check(report, "ui.panel.title", InteractionProfileTexts.PanelTitle, editor.PanelTitleForTest);
            Check(report, "ui.panel.modelSubtitle", "当前皮套：测试甲", editor.SubtitleForTest);
            Check(report, "ui.panel.fields20", 20, editor.FieldCountForTest);
            Check(report, "ui.panel.allMultiline", true, editor.AllFieldsMultilineForTest());
            Check(report, "ui.panel.idleSection", true,
                editor.HasIdleChatSectionForTest
                && editor.FieldForTest("idleChat") != null
                && editor.FieldForTest("idleChat").transform.parent.GetSiblingIndex() == 20
                && editor.FieldForTest("idleChat").transform.parent.parent.Find("IdleChatSection")
                    .GetSiblingIndex() == 19);
            Check(report, "ui.panel.noAlarmFields", true,
                editor.FieldForTest("alarmLunch") == null
                && editor.FieldForTest("alarmDinner") == null
                && editor.FieldForTest("alarmSleep") == null
                && editor.FieldForTest("alarmLate") == null
                && editor.LabelForTest("alarmLunch") == string.Empty
                && editor.FieldForTest("wakeLine") != null);
            var labelOk = true;
            foreach (var key in InteractionProfileStore.AllKeys)
            {
                if (editor.FieldForTest(key) == null
                    || editor.LabelForTest(key) != InteractionProfileTexts.LabelFor(key))
                {
                    labelOk = false;
                    break;
                }
            }

            Check(report, "ui.panel.labels", true, labelOk);
            var capA = interact != null ? interact.ZoneCapability : null;
            if (capA != null) Debug.Log("CI_PROFILE_CAP_A " + capA.DetailForLog());
            Check(report, "ui.capability.modelA.zones", true,
                capA != null && capA.ProbeOk
                && capA.IsZoneAvailable(PetZone.Tail)
                && capA.IsZoneAvailable(PetZone.Ear)
                && capA.IsZoneAvailable(PetZone.Skirt)
                && capA.IsKeyAvailable("pokeTail")
                && capA.IsKeyAvailable("pokeEar"));
            var editableKeys = new List<string>();
            var editableStateOk = capA != null;
            var reservedOk = capA != null;
            foreach (var key in PetLines.OrderedKeys)
            {
                var reserved = PetZoneCapability.IsReservedKey(key);
                var expectedEditable = capA != null && !reserved && capA.IsKeyAvailable(key);
                var field = editor.FieldForTest(key);
                var expectedHint = expectedEditable
                    ? InteractionProfileTexts.FieldHint
                    : (reserved ? InteractionProfileTexts.DisabledReserved : capA.ReasonFor(key));
                if (field == null || field.interactable != expectedEditable
                    || editor.IsKeyEditableForTest(key) != expectedEditable
                    || editor.HintForTest(key) != expectedHint)
                {
                    editableStateOk = false;
                }

                if (expectedEditable) editableKeys.Add(key);
                if (reserved && (field == null || field.interactable
                    || editor.IsKeyEditableForTest(key)
                    || editor.HintForTest(key) != InteractionProfileTexts.DisabledReserved))
                {
                    reservedOk = false;
                }
            }

            Check(report, "ui.capability.editableState", true,
                editableStateOk && editableKeys.Count == 13);
            Check(report, "ui.capability.reservedDisabled", true, reservedOk);
            Check(report, "ui.capability.idleEditable", true,
                editor.FieldForTest("idleChat") != null
                && editor.FieldForTest("idleChat").interactable
                && editor.IsKeyEditableForTest("idleChat"));
            var hoverDefault = PetLines.DefaultFor("hover")[0];
            editor.FieldForTest("hover").text = "禁用写入测试";
            Check(report, "ui.capability.disabledEditIgnored", hoverDefault,
                PetLines.At("hover", 0));
            editor.FieldForTest("hover").SetTextWithoutNotify(
                InteractionProfileStore.JoinInput(PetLines.DefaultFor("hover")));

            var defaultIdleText = InteractionProfileStore.JoinInput(PetChatter.GetDefaultLines());
            Check(report, "ui.panel.defaultValues", true,
                editor.FieldForTest("pokeHead").text
                    == InteractionProfileStore.JoinInput(PetLines.DefaultFor("pokeHead"))
                && editor.FieldForTest("idleChat").text == defaultIdleText);

            var settingsSnapshot = File.ReadAllText(settingsPath);
            var manualSnapshot = SettingsStore.Current.manualExpressions.Count + "|"
                + SettingsStore.Current.manualMotion;
            foreach (var key in editableKeys)
            {
                editor.FieldForTest(key).text = key + "-自定义1\n" + key + "-自定义2";
            }

            editor.FieldForTest("idleChat").text = "闲聊自定义1\n\n 闲聊自定义2 ";
            var editImmediate = true;
            foreach (var key in editableKeys)
            {
                var first = PetLines.At(key, 0);
                var second = PetLines.At(key, 1);
                var picked = PetLines.Pick(key);
                if (first != key + "-自定义1" || second != key + "-自定义2"
                    || (picked != key + "-自定义1" && picked != key + "-自定义2"))
                {
                    editImmediate = false;
                    break;
                }
            }

            var reservedUnchanged = true;
            foreach (var key in PetZoneCapability.ReservedKeys)
            {
                if (PetLines.At(key, 0) != PetLines.DefaultFor(key)[0]
                    || PetLines.At(key, 1) != PetLines.DefaultFor(key)[1])
                {
                    reservedUnchanged = false;
                    break;
                }
            }

            Check(report, "ui.edit.immediate13", true, editImmediate);
            Check(report, "ui.edit.reservedUnchanged", true, reservedUnchanged);
            Check(report, "ui.edit.immediateIdle", "闲聊自定义1|闲聊自定义2",
                string.Join("|", InteractionProfileStore.GetActiveIdleChat()));
            var chatterOk = true;
            for (var i = 0; i < 6; i++)
            {
                if (!chatter.SayOne()
                    || (chatter.LastLine != "闲聊自定义1" && chatter.LastLine != "闲聊自定义2"))
                {
                    chatterOk = false;
                    break;
                }
            }

            Check(report, "ui.chatter.readsProfile", true, chatterOk);
            Check(report, "ui.edit.settingsUntouched", settingsSnapshot + "|" + manualSnapshot,
                File.ReadAllText(settingsPath) + "|"
                + SettingsStore.Current.manualExpressions.Count + "|"
                + SettingsStore.Current.manualMotion);
            Check(report, "ui.save.pendingBeforeCommit", false,
                File.Exists(InteractionProfileStore.ProfilePath("profile-ui-a")));
            Check(report, "ui.save.commit", true, editor.CommitNowForTest());
            Check(report, "ui.save.status", InteractionProfileTexts.Saved, editor.StatusTextForTest);
            var fileA = InteractionProfileStore.ProfilePath("profile-ui-a");
            var fileOk = File.Exists(fileA);
            if (fileOk)
            {
                InteractionProfileData parsed;
                fileOk = InteractionProfileStore.TryParse(File.ReadAllText(fileA, Encoding.UTF8),
                    "profile-ui-a", out parsed)
                    && parsed.lines.Count == editableKeys.Count
                    && parsed.idleChat != null && parsed.idleChat.Count == 2
                    && parsed.idleChat[0] == "闲聊自定义1"
                    && parsed.idleChat[1] == "闲聊自定义2";
                if (fileOk)
                {
                    foreach (var key in editableKeys)
                    {
                        List<string> lines;
                        if (!parsed.lines.TryGetValue(key, out lines)
                            || lines.Count != 2
                            || lines[0] != key + "-自定义1"
                            || lines[1] != key + "-自定义2")
                        {
                            fileOk = false;
                            break;
                        }
                    }

                    foreach (var key in PetZoneCapability.ReservedKeys)
                    {
                        if (parsed.lines.ContainsKey(key))
                        {
                            fileOk = false;
                            break;
                        }
                    }
                }
            }

            Check(report, "ui.save.fileSchema", true, fileOk);

            editor.CloseButtonForTest.onClick.Invoke();
            Check(report, "ui.close.button", true,
                !editor.IsOpen && !panel.IsProfileEditorOpen && File.Exists(fileA));

            // 重启/重开保持
            InteractionProfileStore.ClearCacheForTest();
            panel.Open();
            panel.SelectGroup("互动");
            panel.ClickProfileEntryForTest();
            editor = panel.ProfileEditorPanel;
            Check(report, "ui.reopen.persisted", true,
                editor.IsOpen && editor.FieldForTest("pokeBody").text == "pokeBody-自定义1\npokeBody-自定义2"
                && editor.FieldForTest("idleChat").text == "闲聊自定义1\n闲聊自定义2"
                && PetLines.At("pokeBody", 0) == "pokeBody-自定义1");
            editor.CloseButtonForTest.onClick.Invoke();

            // 空行/清空回退默认
            panel.Open();
            panel.SelectGroup("互动");
            panel.ClickProfileEntryForTest();
            editor = panel.ProfileEditorPanel;
            editor.FieldForTest("pokeHead").text = "  \n \n";
            Check(report, "ui.blank.immediateDefault", PetLines.DefaultFor("pokeHead")[0],
                PetLines.At("pokeHead", 0));
            editor.CommitNowForTest();
            var storedA = InteractionProfileStore.Load("profile-ui-a");
            Check(report, "ui.blank.removedOverride", true,
                !storedA.lines.ContainsKey("pokeHead")
                && storedA.lines.ContainsKey("pokeBody")
                && editor.StatusTextForTest == InteractionProfileTexts.Saved);
            editor.CloseButtonForTest.onClick.Invoke();

            // 切模型隔离（B 默认、独立编辑；切回 A 保留 A）
            var loadedB = host.LoadForTest(weian, weianModel3, "profile-ui-b", "测试乙");
            Check(report, "ui.modelB.loaded", true,
                loadedB && host.CurrentModel != null
                && InteractionProfileStore.ActiveModelId == "profile-ui-b");
            panel.Open();
            panel.SelectGroup("互动");
            panel.ClickProfileEntryForTest();
            editor = panel.ProfileEditorPanel;
            Check(report, "ui.modelB.isolated", true,
                editor.ModelIdForTest == "profile-ui-b"
                && editor.FieldForTest("pokeHead").text
                    == InteractionProfileStore.JoinInput(PetLines.DefaultFor("pokeHead"))
                && editor.FieldForTest("idleChat").text == defaultIdleText
                && PetLines.At("pokeBody", 0) == PetLines.DefaultFor("pokeBody")[0]);
            var capB = interact != null ? interact.ZoneCapability : null;
            if (capB != null) Debug.Log("CI_PROFILE_CAP_B " + capB.DetailForLog());
            Check(report, "ui.capability.modelB.noTail", true,
                capB != null && capB.ProbeOk
                && !capB.IsZoneAvailable(PetZone.Tail)
                && !capB.IsKeyAvailable("pokeTail")
                && capB.IsKeyAvailable("pokeHead")
                && capB.IsKeyAvailable("pokeSkirt")
                && capB.IsKeyAvailable("pokeHair")
                && !editor.FieldForTest("pokeTail").interactable
                && !editor.IsKeyEditableForTest("pokeTail")
                && editor.HintForTest("pokeTail") == InteractionProfileTexts.DisabledNoPart
                && !editor.FieldForTest("hover").interactable
                && editor.HintForTest("hover") == InteractionProfileTexts.DisabledReserved);
            editor.FieldForTest("pokeTail").text = "B尾禁用测试";
            Check(report, "ui.capability.modelB.tailEditIgnored", PetLines.DefaultFor("pokeTail")[0],
                PetLines.At("pokeTail", 0));
            editor.FieldForTest("pokeTail").SetTextWithoutNotify(
                InteractionProfileStore.JoinInput(PetLines.DefaultFor("pokeTail")));
            editor.FieldForTest("pokeHead").text = "B头";
            editor.FieldForTest("idleChat").text = "B闲聊";
            Check(report, "ui.modelB.editImmediate", "B头|B闲聊",
                PetLines.At("pokeHead", 0) + "|" + InteractionProfileStore.GetActiveIdleChat()[0]);
            editor.CommitNowForTest();
            editor.CloseButtonForTest.onClick.Invoke();

            host.LoadForTest(dafeiyu, dafeiyuModel3, "profile-ui-a", "测试甲");
            panel.Open();
            panel.SelectGroup("互动");
            panel.ClickProfileEntryForTest();
            editor = panel.ProfileEditorPanel;
            Check(report, "ui.modelA.keptAfterB", true,
                editor.ModelIdForTest == "profile-ui-a"
                && editor.FieldForTest("pokeBody").text == "pokeBody-自定义1\npokeBody-自定义2"
                && editor.FieldForTest("pokeHead").text
                    == InteractionProfileStore.JoinInput(PetLines.DefaultFor("pokeHead"))
                && PetLines.At("pokeBody", 0) == "pokeBody-自定义1"
                && editor.FieldForTest("pokeTail").interactable
                && editor.FieldForTest("pokeTail").text
                    == "pokeTail-自定义1\npokeTail-自定义2"
                && editor.HintForTest("pokeTail") == InteractionProfileTexts.FieldHint);

            // 无耳/无尾 mock：对应键灰显不可编辑，清除 override 后恢复
            if (interact != null)
            {
                interact.SetZoneCapabilityForTest(PetZoneCapability.FromNamesForTest(
                    "mock-no-ear-tail", new[] { "头发", "脸", "头", "胸", "短裙", "身体", "腿" }));
                editor.RefreshCapabilityForTest();
                Check(report, "ui.capability.mockNoEarTail", true,
                    !editor.FieldForTest("pokeEar").interactable
                    && !editor.FieldForTest("pokeTail").interactable
                    && editor.HintForTest("pokeEar") == InteractionProfileTexts.DisabledNoPart
                    && editor.HintForTest("pokeTail") == InteractionProfileTexts.DisabledNoPart
                    && !editor.IsKeyEditableForTest("pokeEar")
                    && !editor.IsKeyEditableForTest("pokeTail")
                    && editor.FieldForTest("pokeHair").interactable
                    && editor.FieldForTest("pokeSkirt").interactable
                    && editor.FieldForTest("pokeHead").interactable
                    && !editor.FieldForTest("hover").interactable
                    && editor.FieldForTest("pokeTail").text
                        == "pokeTail-自定义1\npokeTail-自定义2");
                editor.FieldForTest("pokeEar").text = "mock耳禁用";
                Check(report, "ui.capability.mockEditIgnored", "pokeEar-自定义1",
                    PetLines.At("pokeEar", 0));
                editor.FieldForTest("pokeEar").SetTextWithoutNotify(
                    "pokeEar-自定义1\npokeEar-自定义2");
                interact.ClearZoneCapabilityOverrideForTest();
                editor.RefreshCapabilityForTest();
                Check(report, "ui.capability.restoreAfterMock", true,
                    editor.FieldForTest("pokeEar").interactable
                    && editor.FieldForTest("pokeTail").interactable
                    && editor.HintForTest("pokeEar") == InteractionProfileTexts.FieldHint
                    && editor.HintForTest("pokeTail") == InteractionProfileTexts.FieldHint);
            }

            // 恢复默认只影响当前模型
            editor.RestoreButtonForTest.onClick.Invoke();
            var defaultHead = InteractionProfileStore.JoinInput(PetLines.DefaultFor("pokeHead"));
            Check(report, "ui.reset.button", true,
                editor.StatusTextForTest == InteractionProfileTexts.Restored
                && !File.Exists(fileA) && !File.Exists(fileA + ".bak")
                && editor.FieldForTest("pokeBody").text
                    == InteractionProfileStore.JoinInput(PetLines.DefaultFor("pokeBody"))
                && editor.FieldForTest("idleChat").text == defaultIdleText
                && PetLines.At("pokeBody", 0) == PetLines.DefaultFor("pokeBody")[0]);
            editor.CloseButtonForTest.onClick.Invoke();
            host.LoadForTest(weian, weianModel3, "profile-ui-b", "测试乙");
            Check(report, "ui.reset.otherModelKept", true,
                PetLines.At("pokeHead", 0) == "B头"
                && InteractionProfileStore.GetActiveIdleChat()[0] == "B闲聊"
                && File.Exists(InteractionProfileStore.ProfilePath("profile-ui-b")));

            // B：保存失败提示、导出取消/失败/成功与无密钥
            panel.Open();
            panel.SelectGroup("互动");
            panel.ClickProfileEntryForTest();
            editor = panel.ProfileEditorPanel;
            InteractionProfileStore.TestFailWrite = step => step == "profile.write";
            editor.FieldForTest("pokeBody").text = "失败自定义";
            Check(report, "ui.saveFail.immediate", "失败自定义", PetLines.At("pokeBody", 0));
            Check(report, "ui.saveFail.result", false, editor.CommitNowForTest());
            Check(report, "ui.saveFail.status", true,
                editor.IsOpen && editor.StatusTextForTest == InteractionProfileTexts.SaveFailed);
            InteractionProfileStore.TestFailWrite = null;
            Check(report, "ui.saveFail.retryOk", true, editor.CommitNowForTest());
            Check(report, "ui.saveFail.retryStatus", InteractionProfileTexts.Saved,
                editor.StatusTextForTest);

            ChatConfigStore.SaveLlm(new LlmConfig
            {
                baseUrl = "http://127.0.0.1:9931/v1",
                apiKey = "sk-ui-profile-secret",
                model = "ui-secret-model"
            });
            var fileB = InteractionProfileStore.ProfilePath("profile-ui-b");
            var fileBBeforeExport = File.ReadAllText(fileB, Encoding.UTF8);
            InteractionProfileExporter.TestHandler = (name, content) => "CANCELLED";
            editor.ExportButtonForTest.onClick.Invoke();
            Check(report, "ui.export.cancel", true,
                editor.StatusTextForTest == InteractionProfileTexts.ExportCancelled
                && !editor.IsExportPendingForTest
                && File.ReadAllText(fileB, Encoding.UTF8) == fileBBeforeExport
                && PetLines.At("pokeBody", 0) == "失败自定义");

            InteractionProfileExporter.TestHandler = (name, content) => "WRITE_FAILED";
            editor.ExportButtonForTest.onClick.Invoke();
            Check(report, "ui.export.error", true,
                editor.StatusTextForTest.Contains("导出失败")
                && editor.StatusTextForTest.Contains("WRITE_FAILED")
                && !editor.IsExportPendingForTest
                && File.ReadAllText(fileB, Encoding.UTF8) == fileBBeforeExport);

            string exportedName = null;
            string exportedContent = null;
            InteractionProfileExporter.TestHandler = (name, content) =>
            {
                exportedName = name;
                exportedContent = content;
                return "OK";
            };
            editor.ExportButtonForTest.onClick.Invoke();
            Check(report, "ui.export.success", true,
                editor.StatusTextForTest == InteractionProfileTexts.Exported
                && !editor.IsExportPendingForTest
                && exportedName != null && exportedName.StartsWith("profile-测试乙-", StringComparison.Ordinal)
                && exportedName.EndsWith(".json", StringComparison.Ordinal)
                && exportedContent != null);
            InteractionProfileData exported = null;
            var exportedRoot = exportedContent != null ? MiniJson.ParseObject(exportedContent) : null;
            var exportedLines = exportedRoot != null && exportedRoot.ContainsKey("lines")
                ? MiniJson.AsObject(exportedRoot["lines"]) : null;
            var exportedIdle = exportedRoot != null && exportedRoot.ContainsKey("idleChat")
                ? MiniJson.AsArray(exportedRoot["idleChat"]) : null;
            InteractionProfileStore.TryParse(exportedContent, "profile-ui-b", out exported);
            Check(report, "ui.export.content", true,
                exportedRoot != null && exportedRoot.Count == 5
                && MiniJson.AsInt(exportedRoot["version"]) == InteractionProfileStore.Version
                && MiniJson.AsString(exportedRoot["modelId"]) == "profile-ui-b"
                && MiniJson.AsString(exportedRoot["modelName"]) == "测试乙"
                && exportedLines != null && exportedLines.Count == 19
                && exportedIdle != null && exportedIdle.Count == 1
                && MinJsonStrings(exportedIdle).SequenceEqual(new[] { "B闲聊" })
                && exported != null && exported.lines["pokeBody"][0] == "失败自定义"
                && exported.lines.ContainsKey("pokeTail")
                && exported.lines["pokeTail"][0] == PetLines.DefaultFor("pokeTail")[0]);
            Check(report, "ui.export.noKey", true,
                exportedContent != null
                && exportedContent.IndexOf("sk-ui-profile-secret", StringComparison.Ordinal) < 0
                && exportedContent.IndexOf("ui-secret-model", StringComparison.Ordinal) < 0
                && exportedContent.IndexOf("apiKey", StringComparison.Ordinal) < 0
                && exportedContent.IndexOf("persona", StringComparison.Ordinal) < 0
                && exportedContent.IndexOf("avatar", StringComparison.Ordinal) < 0);
            Check(report, "ui.export.noAlarm", true,
                exportedContent != null
                && exportedContent.IndexOf("alarm", StringComparison.Ordinal) < 0
                && exportedLines != null
                && !exportedLines.ContainsKey("alarmLunch")
                && !exportedLines.ContainsKey("alarmDinner")
                && !exportedLines.ContainsKey("alarmSleep")
                && !exportedLines.ContainsKey("alarmLate"));
            InteractionProfileExporter.ResetTestHooks();

            // 打开面板时切换模型：自动刷新 modelId/profile/能力
            var switchedOpen = host.LoadForTest(dafeiyu, dafeiyuModel3, "profile-ui-a", "测试甲");
            Check(report, "ui.capability.switchOpen", true,
                switchedOpen && editor.IsOpen
                && editor.ModelIdForTest == "profile-ui-a"
                && editor.FieldForTest("pokeTail").interactable
                && editor.IsKeyEditableForTest("pokeTail")
                && editor.HintForTest("pokeTail") == InteractionProfileTexts.FieldHint
                && editor.FieldForTest("pokeTail").text
                    == InteractionProfileStore.JoinInput(PetLines.DefaultFor("pokeTail"))
                && !editor.FieldForTest("hover").interactable
                && editor.FieldForTest("pokeHead").text
                    == InteractionProfileStore.JoinInput(PetLines.DefaultFor("pokeHead")));
            editor.CloseButtonForTest.onClick.Invoke();
            Check(report, "ui.capability.switchOpenClosed", true,
                !editor.IsOpen && !panel.IsProfileEditorOpen);

            // 运行时：有尾模型正常、mock 无尾忽略 ZoneAtScreen/PokeZone、实际无尾模型忽略
            if (interact != null)
            {
                Vector3 tailWorldA;
                Vector2 tailScreenA;
                var foundTailA = FindOpaqueTailPoint(interact, out tailWorldA, out tailScreenA);
                Check(report, "ui.capability.runtime.tailPointA", true, foundTailA);
                if (foundTailA)
                {
                    var capA2 = interact.ZoneCapability;
                    Check(report, "ui.capability.runtime.tailZoneA", PetZone.Tail,
                        interact.ZoneAtScreenForTest(tailScreenA));
                    interact.PokeZone(PetZone.Tail);
                    Check(report, "ui.capability.runtime.tailPokeA", true,
                        capA2.IsKeyAvailable("pokeTail")
                        && interact.LastZone == PetZone.Tail
                        && !string.IsNullOrEmpty(interact.LastLine));

                    interact.SetZoneCapabilityForTest(PetZoneCapability.FromNamesForTest(
                        "mock-no-tail-runtime",
                        new[] { "耳朵", "头发", "脸", "头", "胸", "短裙", "身体", "腿" }));
                    var lastZoneBefore = interact.LastZone;
                    var lastLineBefore = interact.LastLine;
                    Check(report, "ui.capability.runtime.mockTailZoneNone", PetZone.None,
                        interact.ZoneAtScreenForTest(tailScreenA));
                    interact.PokeZone(PetZone.Tail);
                    Check(report, "ui.capability.runtime.mockTailPokeIgnored", true,
                        interact.LastZone == lastZoneBefore
                        && interact.LastLine == lastLineBefore);
                    Check(report, "ui.capability.runtime.mockTailPokeAtWorldFalse", false,
                        interact.PokeAtWorld(tailWorldA));
                    interact.ClearZoneCapabilityOverrideForTest();
                    Check(report, "ui.capability.runtime.restoredA", PetZone.Tail,
                        interact.ZoneAtScreenForTest(tailScreenA));
                }

                host.LoadForTest(weian, weianModel3, "profile-ui-b", "测试乙");
                var capB2 = interact.ZoneCapability;
                Check(report, "ui.capability.runtime.modelBNoTail", true,
                    capB2.ProbeOk && !capB2.IsZoneAvailable(PetZone.Tail)
                    && !capB2.IsKeyAvailable("pokeTail")
                    && capB2.IsKeyAvailable("pokeHead")
                    && capB2.IsKeyAvailable("pokeSkirt"));
                var lastZoneB = interact.LastZone;
                var lastLineB = interact.LastLine;
                interact.PokeZone(PetZone.Tail);
                Check(report, "ui.capability.runtime.modelBTailIgnored", true,
                    interact.LastZone == lastZoneB && interact.LastLine == lastLineB);
                Vector3 tailWorldB;
                Vector2 tailScreenB;
                if (FindOpaqueTailPoint(interact, out tailWorldB, out tailScreenB))
                {
                    Check(report, "ui.capability.runtime.modelBTailZoneNone", PetZone.None,
                        interact.ZoneAtScreenForTest(tailScreenB));
                    Check(report, "ui.capability.runtime.modelBTailPokeAtWorldFalse", false,
                        interact.PokeAtWorld(tailWorldB));
                }

                var switchToA = host.SwitchToForTest(dafeiyu, dafeiyuModel3,
                    "profile-ui-switch-a", "切换甲");
                Check(report, "ui.capability.switchTo.tail", true,
                    switchToA && interact != null
                    && interact.ZoneCapability.ProbeOk
                    && interact.ZoneCapability.IsZoneAvailable(PetZone.Tail)
                    && interact.ZoneCapability.IsKeyAvailable("pokeTail"));
                var switchToB = host.SwitchToForTest(weian, weianModel3,
                    "profile-ui-switch-b", "切换乙");
                Check(report, "ui.capability.switchTo.noTail", true,
                    switchToB && interact != null
                    && interact.ZoneCapability.ProbeOk
                    && !interact.ZoneCapability.IsZoneAvailable(PetZone.Tail)
                    && interact.ZoneCapability.IsKeyAvailable("pokeHead")
                    && interact.ZoneCapability.IsKeyAvailable("pokeSkirt"));

                host.LoadForTest(dafeiyu, dafeiyuModel3, "profile-ui-a", "测试甲");
                Check(report, "ui.capability.runtime.switchBackTail", true,
                    interact.ZoneCapability.IsZoneAvailable(PetZone.Tail));

                // 真实模型：Tail drawable 禁用/隐藏/透明/part 隐藏时 Tail 不可用，恢复后可用
                var modelA = host.CurrentModel;
                var tailPart = FindPartByCue(modelA, "尾", "tail");
                var tailDrawables = new List<CubismDrawable>();
                if (modelA != null && tailPart != null)
                {
                    var drawables = modelA.Drawables;
                    for (var i = 0; i < drawables.Length; i++)
                    {
                        if (drawables[i] != null
                            && drawables[i].ParentPartIndex == tailPart.UnmanagedIndex)
                        {
                            tailDrawables.Add(drawables[i]);
                        }
                    }
                }

                Check(report, "ui.capability.tailDrawablesFound", true, tailDrawables.Count > 0);
                if (modelA != null && tailDrawables.Count > 0)
                {
                    var baseline = PetZoneCapability.Probe(modelA, "tail-hardening");
                    Check(report, "ui.capability.tailBaseline", true,
                        baseline.IsZoneAvailable(PetZone.Tail));

                    var renderers = new List<MeshRenderer>();
                    var rendererWasEnabled = new List<bool>();
                    for (var i = 0; i < tailDrawables.Count; i++)
                    {
                        var renderer = tailDrawables[i].GetComponent<CubismRenderer>() != null
                            ? tailDrawables[i].GetComponent<CubismRenderer>().MeshRenderer
                            : tailDrawables[i].GetComponent<MeshRenderer>();
                        if (renderer == null) continue;
                        renderers.Add(renderer);
                        rendererWasEnabled.Add(renderer.enabled);
                        renderer.enabled = false;
                    }

                    var disabledCap = PetZoneCapability.Probe(modelA, "tail-renderer-disabled");
                    Check(report, "ui.capability.tailRendererDisabled", true,
                        renderers.Count > 0 && !disabledCap.IsZoneAvailable(PetZone.Tail));
                    for (var i = 0; i < renderers.Count; i++)
                    {
                        renderers[i].enabled = rendererWasEnabled[i];
                    }

                    for (var i = 0; i < tailDrawables.Count; i++)
                    {
                        tailDrawables[i].gameObject.SetActive(false);
                    }

                    var hiddenGoCap = PetZoneCapability.Probe(modelA, "tail-hidden-object");
                    Check(report, "ui.capability.tailGameObjectHidden", true,
                        !hiddenGoCap.IsZoneAvailable(PetZone.Tail));
                    for (var i = 0; i < tailDrawables.Count; i++)
                    {
                        tailDrawables[i].gameObject.SetActive(true);
                    }

                    var partOpacity = tailPart.Opacity;
                    tailPart.Opacity = 0f;
                    var hiddenPartCap = PetZoneCapability.Probe(modelA, "tail-part-zero");
                    Check(report, "ui.capability.tailPartHidden", true,
                        !hiddenPartCap.IsZoneAvailable(PetZone.Tail));
                    tailPart.Opacity = partOpacity;

                    var opacitySet = true;
                    for (var i = 0; i < tailDrawables.Count; i++)
                    {
                        if (!PetZoneCapability.TrySetDrawableOpacityForTest(modelA, tailDrawables[i], 0f))
                        {
                            opacitySet = false;
                        }
                    }

                    var transparentCap = PetZoneCapability.Probe(modelA, "tail-transparent");
                    Check(report, "ui.capability.tailOpacityZero", true,
                        opacitySet && !transparentCap.IsZoneAvailable(PetZone.Tail));
                    for (var i = 0; i < tailDrawables.Count; i++)
                    {
                        PetZoneCapability.TrySetDrawableOpacityForTest(modelA, tailDrawables[i], 1f);
                    }

                    var restoredCap = PetZoneCapability.Probe(modelA, "tail-restored");
                    Check(report, "ui.capability.tailAfterRestore", true,
                        restoredCap.IsZoneAvailable(PetZone.Tail)
                        && PetZoneCapability.Probe(modelA, "tail-restored2").IsZoneAvailable(PetZone.Tail));
                    interact.ClearZoneCapabilityOverrideForTest();
                }
            }

            // 重新打开后返回键关闭独立面板
            panel.Open();
            panel.SelectGroup("互动");
            panel.ClickProfileEntryForTest();
            editor = panel.ProfileEditorPanel;
            var backHandled = editor.HandleBackForTest();
            Check(report, "ui.back.close", true,
                backHandled && !editor.IsOpen && !panel.IsProfileEditorOpen
                && !SettingsPanel.Blocking && !ChatSessionState.Active);
            if (sleep != null) sleep.ForceStage("awake");
        }

        private static CubismPart FindPartByCue(CubismModel model, string cue1, string cue2)
        {
            if (model == null) return null;
            var parts = model.Parts;
            if (parts == null) return null;
            for (var i = 0; i < parts.Length; i++)
            {
                var part = parts[i];
                if (part == null) continue;
                var info = part.GetComponent<CubismDisplayInfoPartName>();
                var names = new[]
                {
                    part.Id, part.name,
                    info != null ? info.Name : string.Empty,
                    info != null ? info.DisplayName : string.Empty
                };
                for (var j = 0; j < names.Length; j++)
                {
                    var value = names[j];
                    if (string.IsNullOrEmpty(value)) continue;
                    if (value.IndexOf(cue1, StringComparison.Ordinal) >= 0
                        || value.IndexOf(cue2, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return part;
                    }
                }
            }

            return null;
        }

        private static bool FindOpaqueTailPoint(PetInteract interact, out Vector3 world,
            out Vector2 screen)
        {
            world = Vector3.zero;
            screen = Vector2.zero;
            if (interact == null) return false;
            var cam = Camera.main;
            if (cam == null) return false;
            for (var v = 0.60f; v <= 0.92f; v += 0.02f)
            {
                for (var u = 0.14f; u <= 0.48f; u += 0.02f)
                {
                    var candidate = interact.CanvasPoint(u, v);
                    if (interact.ClassifyWorld(candidate) != PetZone.Tail) continue;
                    if (!interact.IsOpaqueAt(candidate)) continue;
                    world = candidate;
                    screen = cam.WorldToScreenPoint(candidate);
                    return true;
                }
            }

            return false;
        }

        // ------------------------------------------------------------------ 工具

        private static IEnumerable<string> MinJsonStrings(List<object> arr)
        {
            if (arr == null) yield break;
            for (var i = 0; i < arr.Count; i++)
            {
                var s = arr[i] as string;
                if (s != null) yield return s;
            }
        }

        private static Color32 CenterColor(Sprite sprite)
        {
            if (sprite == null || sprite.texture == null) return new Color32(0, 0, 0, 0);
            return sprite.texture.GetPixel(sprite.texture.width / 2, sprite.texture.height / 2);
        }

        private static float ColorDistance(Color a, Color b)
        {
            var dr = a.r - b.r;
            var dg = a.g - b.g;
            var db = a.b - b.b;
            var da = a.a - b.a;
            return Mathf.Sqrt((dr * dr) + (dg * dg) + (db * db) + (da * da));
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

        private static string ResolvePackage(string envKey, string fallback)
        {
            var env = Environment.GetEnvironmentVariable(envKey);
            return !string.IsNullOrEmpty(env) && Directory.Exists(env) ? env : fallback;
        }

        private static void InvokePrivate(object target, string method)
        {
            if (target == null) return;
            var info = target.GetType().GetMethod(method,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (info != null) info.Invoke(target, null);
        }

        private static void Check(TestReport report, string name, bool pass, string detail)
        {
            AddCase(report, name, "True", detail, pass);
        }

        private static void Check(TestReport report, string name, bool expected, bool actual)
        {
            AddCase(report, name, expected.ToString(), actual.ToString(), expected == actual);
        }

        private static void Check(TestReport report, string name, string expected, string actual)
        {
            AddCase(report, name, expected, actual,
                string.Equals(expected, actual, StringComparison.Ordinal));
        }

        private static void Check(TestReport report, string name, PetZone expected, PetZone actual)
        {
            AddCase(report, name, expected.ToString(), actual.ToString(), expected == actual);
        }

        private static void Check(TestReport report, string name, int expected, int actual)
        {
            AddCase(report, name, expected.ToString(), actual.ToString(), expected == actual);
        }

        private static void Check(TestReport report, string name, InteractionProfileSaveResult expected,
            InteractionProfileSaveResult actual)
        {
            AddCase(report, name, expected.ToString(), actual.ToString(), expected == actual);
        }

        private static void AddCase(TestReport report, string name, string expected, string actual, bool pass)
        {
            report.cases.Add(new CaseResult { name = name, expected = expected, actual = actual, pass = pass });
        }
    }
}
