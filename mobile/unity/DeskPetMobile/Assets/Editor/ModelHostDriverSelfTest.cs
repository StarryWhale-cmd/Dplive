using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using DeskPet;
using DeskPet.Dev;
using DeskPet.Import;
using Live2D.Cubism.Core;
using Live2D.Cubism.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DeskPet.EditorTools
{
    /// <summary>
    /// P2：无内置模型宿主驱动 + 组件空安全/行为抑制自检。
    /// 覆盖：宿主驱动挂载与顺序（不重复）、空模型无气泡/无戳/无睡眠推进/无调度/无眨眼组件/无 NRE、
    /// 外部模型表情/口型/物理回灌/戳/睡眠经宿主驱动正常、切空态后组件引用清理。
    /// </summary>
    public static class ModelHostDriverSelfTest
    {
        public static void Run()
        {
            var outDir = Path.Combine(Application.dataPath, "..", "Logs", "ci");
            Directory.CreateDirectory(outDir);
            var workDir = Path.Combine(outDir, "p2-driver-host");
            if (Directory.Exists(workDir)) Directory.Delete(workDir, true);
            Directory.CreateDirectory(workDir);

            var report = new Report { startedAt = DateTime.UtcNow.ToString("o"), workDir = workDir };
            GameObject hostGo = null;
            GameObject noBridgeGo = null;
            try
            {
                SettingsStore.SetFilePathForTest(Path.Combine(workDir, "settings.json"));
                RunCases(report, ref hostGo, ref noBridgeGo);
            }
            catch (Exception e)
            {
                Check(report, "exception", false, e.GetType().Name + ": " + e.Message + "\n" + e.StackTrace);
            }
            finally
            {
                if (noBridgeGo != null) UnityEngine.Object.DestroyImmediate(noBridgeGo);
                if (hostGo != null) UnityEngine.Object.DestroyImmediate(hostGo);
                foreach (var model in UnityEngine.Object.FindObjectsOfType<CubismModel>())
                {
                    if (model != null) UnityEngine.Object.DestroyImmediate(model.gameObject);
                }

                PetFinalApply.StepObserverForTest = null;
                SettingsStore.ClearFilePathForTest();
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

            var jsonPath = Path.Combine(outDir, "p2-driver-host.json");
            File.WriteAllText(jsonPath, JsonUtility.ToJson(report, true), new UTF8Encoding(false));
            Debug.Log("CI_P2_RESULT ok=" + (report.failed == 0)
                + " total=" + report.cases.Count
                + " passed=" + report.passed
                + " failed=" + report.failed
                + " json=" + jsonPath);

            if (report.failed > 0)
            {
                foreach (var item in report.cases)
                {
                    if (!item.pass)
                    {
                        Debug.LogError("CI_P2_FAIL " + item.name + " detail=" + item.detail);
                    }
                }

                if (Application.isBatchMode) EditorApplication.Exit(2);
                return;
            }

            if (Application.isBatchMode) EditorApplication.Exit(0);
        }

        private static void RunCases(Report report, ref GameObject hostGo, ref GameObject noBridgeGo)
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var settings = SettingsStore.Current;
            settings.activeModelId = string.Empty;

            hostGo = new GameObject("P2ModelHostRoot");
            EnsureComponents(hostGo);
            var host = hostGo.GetComponent<ModelHost>();
            var finalApply = hostGo.GetComponent<PetFinalApply>();
            var bridge = hostGo.GetComponent<ParamBridge>();
            var mouth = hostGo.GetComponent<MouthSync>();
            var gaze = hostGo.GetComponent<PetGaze>();
            var expressions = hostGo.GetComponent<PetExpressions>();
            var motion = hostGo.GetComponent<PetIdleMotion>();
            var poke = hostGo.GetComponent<PetPokeFx>();
            var sleep = hostGo.GetComponent<PetSleep>();
            var shadow = hostGo.GetComponent<PetShadow>();
            var interact = hostGo.GetComponent<PetInteract>();
            var modelZoom = hostGo.GetComponent<PetModelZoom>();
            var idleActions = hostGo.GetComponent<PetIdleActions>();
            var preview = hostGo.GetComponent<ModelIdlePreview>();
            var chatter = hostGo.GetComponent<PetChatter>();
            var changed = 0;
            host.ModelChanged += () => changed++;

            // 固定为无内置 + 空 active（模拟 Release 空态）
            host.EnsureBuiltInModel();
            var baselineOk = host.CaptureBuiltInControllers();
            var activeEmpty = host.TryLoadActive();
            host.EnsureHostUpdateDriver();
            var driver = hostGo.GetComponent<ModelHostUpdateDriver>();
            var driverOrder = GetDefaultOrder(typeof(ModelHostUpdateDriver));
            var driverSetupOk = baselineOk && !host.HasBuiltInModel && !activeEmpty
                && host.CurrentModel == null && host.IsEmptyState
                && host.CurrentDisplayName == "无模型" && driver != null
                && driver.IsHostDriven && driverOrder < 0
                && hostGo.GetComponent<CubismUpdateController>() == null;
            Check(report, "driver.setup", driverSetupOk,
                "baseline=" + baselineOk + " empty=" + host.IsEmptyState
                + " driver=" + (driver != null) + " order=" + driverOrder
                + " finalApply=" + (driver != null && driver.IsHostDriven));
            if (driver == null)
            {
                return;
            }

            driver.Resolve();

            // 1) 宿主驱动：主流程顺序与八步一致，且单帧只驱动一次
            var steps = new List<string>();
            PetFinalApply.StepObserverForTest = steps.Add;
            var framesBefore = finalApply.AppliedFrames;
            InvokePrivate(driver, "LateUpdate");
            var expectedEmpty = new[]
            {
                "physicsInputs", "expression", "mouth", "smile", "gaze",
                "idleActions", "idleMotion", "pokeFx", "sleep", "preview", "shadow"
            };
            var orderOk = SequenceEqual(steps, expectedEmpty)
                && finalApply.AppliedFrames == framesBefore + 1
                && steps.Count(s => s == "physicsInputs") == 1;
            Check(report, "driver.order.main", orderOk,
                "order=" + string.Join(">", steps)
                + " frames=" + framesBefore + "->" + finalApply.AppliedFrames);
            Debug.Log("CI_P2_ORDER_MAIN order=" + string.Join(">", steps) + " ok=" + orderOk);

            // 2) 有 CubismUpdateController 时不挂驱动、驱动也不重复调用
            var devGo = new GameObject("P2DevControllerRoot");
            devGo.AddComponent<PetFinalApply>();
            devGo.AddComponent<CubismUpdateController>();
            var devHost = devGo.AddComponent<ModelHost>();
            devHost.EnsureHostUpdateDriver();
            var noDriverOnDev = devGo.GetComponent<ModelHostUpdateDriver>() == null;

            var noopGo = new GameObject("P2DriverNoopRoot");
            noopGo.AddComponent<PetFinalApply>();
            noopGo.AddComponent<CubismUpdateController>();
            var noopDriver = noopGo.AddComponent<ModelHostUpdateDriver>();
            noopDriver.Resolve();
            steps.Clear();
            InvokePrivate(noopDriver, "LateUpdate");
            var guardOk = noDriverOnDev && !noopDriver.IsHostDriven && steps.Count == 0;
            Check(report, "driver.devGuard", guardOk,
                "noDriverOnDev=" + noDriverOnDev + " hostDriven=" + noopDriver.IsHostDriven
                + " steps=" + steps.Count);
            UnityEngine.Object.DestroyImmediate(devGo);
            UnityEngine.Object.DestroyImmediate(noopGo);

            // 3) 空模型行为抑制：无气泡 / 无戳 / 无睡眠推进 / 无调度 / 无 NRE
            var sleepInteraction = typeof(PetSleep).GetField("_lastInteraction", BindingFlags.Instance | BindingFlags.NonPublic);
            sleepInteraction.SetValue(sleep, Time.unscaledTime - 300f);
            using (var logs = new LogCapture())
            {
                InvokePrivate(sleep, "Update");
                var ok = sleep.Stage == "awake" && !logs.AnyContains("CI_SLEEP");
                Check(report, "empty.sleep", ok, "stage=" + sleep.Stage + " logs=" + logs.Count);
            }

            sleep.ForceStage("asleep");
            sleep.BindModel(null);
            Check(report, "empty.sleep.bindNull", sleep.Stage == "awake" && sleep.BoundModel == null,
                "stage=" + sleep.Stage + " boundNull=" + (sleep.BoundModel == null));

            using (var logs = new LogCapture())
            {
                var said = chatter.SayOne();
                SetField(chatter, "_nextAt", 0f);
                InvokePrivate(chatter, "Update");
                var ok = !said && chatter.SayCount == 0 && !logs.AnyContains("CI_CHATTER");
                Check(report, "empty.chatter", ok,
                    "said=" + said + " count=" + chatter.SayCount + " logs=" + logs.Count);
            }

            var poked = 0;
            interact.Poked += (zone, line) => poked++;
            using (var logs = new LogCapture())
            {
                var inputOff = !interact.InputEnabled;
                interact.PokeZone(PetZone.Face);
                var tryPoke = interact.TryPokeScreen(new Vector3(100f, 100f, 0f));
                interact.SimulateRua();
                var ok = inputOff && poked == 0 && string.IsNullOrEmpty(interact.LastLine)
                    && !tryPoke && !logs.AnyContains("CI_POKE fx")
                    && !logs.AnyContains("CI_POKE_FX_EXPECT");
                Check(report, "empty.interact", ok,
                    "inputEnabled=" + interact.InputEnabled + " poked=" + poked
                    + " lastLine=[" + interact.LastLine + "] tryPoke=" + tryPoke);
            }

            using (var logs = new LogCapture())
            {
                idleActions.RequestNextActionForTest();
                InvokePrivate(idleActions, "Update");
                var ok = idleActions.PlayCount == 0 && string.IsNullOrEmpty(idleActions.LastAction)
                    && !logs.AnyContains("CI_IDLE");
                Check(report, "empty.idleActions", ok,
                    "playCount=" + idleActions.PlayCount + " lastAction=[" + idleActions.LastAction + "]");
            }

            preview.SetBlinking(true);
            preview.ApplyFrame();
            var blinkComponentFree = hostGo.GetComponent<CubismAutoEyeBlinkInput>() == null;
            preview.SetBlinking(false);
            Check(report, "empty.previewBlink", blinkComponentFree,
                "autoBlinkComponent=" + (hostGo.GetComponent<CubismAutoEyeBlinkInput>() != null));

            using (var logs = new LogCapture())
            {
                poke.Trigger(PetZone.Face, 1f);
                var ok = !logs.AnyContains("CI_POKE");
                Check(report, "empty.pokeFx.trigger", ok, "logs=" + logs.Count);
            }

            noBridgeGo = new GameObject("P2ExprNoBridge");
            var exprNoBridge = noBridgeGo.AddComponent<PetExpressions>();
            exprNoBridge.SetSmile(false);
            Check(report, "empty.expressions.smileNullBridge", !exprNoBridge.SmileOn,
                "smileOn=" + exprNoBridge.SmileOn);

            // 4) 外部模型（with-exp3 夹具）+ 无内置：经宿主驱动主流程 + 晚帧顺序 + 功能正常
            var package = ResolvePackage();
            var model3 = Directory.Exists(package)
                ? Directory.GetFiles(package, "*.model3.json", SearchOption.AllDirectories).FirstOrDefault()
                : null;
            if (string.IsNullOrEmpty(package) || string.IsNullOrEmpty(model3))
            {
                Check(report, "external.fixture", false, "missing package=" + package);
                return;
            }

            changed = 0;
            var loadOk = host.LoadForTest(package, model3, "p2-external", "P2External");
            var loadExternalOk = loadOk && host.CurrentModel != null && host.IsExternalLoaded
                && host.BuiltInModel == null && host.CurrentId == "p2-external"
                && host.CurrentDisplayName == "P2External" && interact.InputEnabled
                && driver.IsHostDriven && changed == 1;
            Check(report, "external.load", loadExternalOk,
                "ok=" + loadOk + " currentId=" + host.CurrentId
                + " inputEnabled=" + interact.InputEnabled + " changed=" + changed);
            if (!loadExternalOk)
            {
                return;
            }

            steps.Clear();
            var externalFramesBefore = finalApply.AppliedFrames;
            InvokePrivate(driver, "LateUpdate");
            var expectedExternalMain = new[]
            {
                "physicsInputs", "expression", "mouth", "smile", "pokeFx", "sleep", "preview", "shadow"
            };
            var externalMainOk = SequenceEqual(steps, expectedExternalMain)
                && finalApply.AppliedFrames == externalFramesBefore + 1
                && steps.Count(s => s == "physicsInputs") == 1;
            Check(report, "driver.order.externalMain", externalMainOk,
                "order=" + string.Join(">", steps) + " frames=" + externalFramesBefore + "->" + finalApply.AppliedFrames);
            Debug.Log("CI_P2_ORDER_EXT_MAIN order=" + string.Join(">", steps) + " ok=" + externalMainOk);

            var updater = host.CurrentModel.GetComponent<ExternalModelUpdater>();
            var updaterOrder = updater != null ? updater.ExecutionOrder : -1;
            sleep.ForceStage("dozing");
            steps.Clear();
            updater.OnLateUpdate();
            var sleepLateOk = SequenceEqual(steps, new[] { "external:sleep" });
            sleep.ForceStage("awake");
            steps.Clear();
            updater.OnLateUpdate();
            var idleLateOk = SequenceEqual(steps, new[]
            {
                "external:idleMotion", "external:gaze", "external:idleActions", "external:sway"
            });
            Check(report, "driver.order.externalLate", updater != null && updaterOrder == 1001
                && sleepLateOk && idleLateOk,
                "order=" + updaterOrder + " sleepLate=" + sleepLateOk + " idleLate=" + idleLateOk);
            Debug.Log("CI_P2_ORDER_EXT_LATE updaterOrder=" + updaterOrder
                + " sleepLate=" + sleepLateOk + " idleLate=" + idleLateOk);

            // 外部：随风摇摆拆分（root 1000 只 ambient，1001 idleMotion 后 sway）+ 呼吸基线
            var bodyX = bridge.Find("ParamBodyAngleX");
            var breath = bridge.Find("ParamBreath");
            var swayPhaseField = typeof(ModelIdlePreview).GetField("_swayPhase",
                BindingFlags.Instance | BindingFlags.NonPublic);
            var breathPhaseField = typeof(ModelIdlePreview).GetField("_breathPhase",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Check(report, "external.sway.params", bodyX != null && breath != null
                && swayPhaseField != null && breathPhaseField != null,
                "bodyX=" + (bodyX != null) + " breath=" + (breath != null));
            if (bodyX != null && breath != null && swayPhaseField != null && breathPhaseField != null)
            {
                var savedSway = settings.swayEnabled;
                var savedAuto = settings.autoMode;
                var savedBreath = settings.breathingEnabled;
                var bodyBase = bodyX.DefaultValue;
                settings.swayEnabled = true;
                settings.autoMode = false;
                settings.breathingEnabled = true;
                sleep.ForceStage("awake");
                motion.Stop();
                bridge.SetRaw(bodyX, bodyBase);
                swayPhaseField.SetValue(preview, Mathf.PI * 0.5f);
                preview.ApplySwayFrame();
                var swayPos = bodyX.Value - bodyBase;
                settings.swayEnabled = false;
                preview.ApplySwayFrame();
                var swayBack = Mathf.Abs(bodyX.Value - bodyBase);
                Check(report, "external.sway.amp", Mathf.Abs(swayPos - 9f) < 0.5f,
                    "pos=" + swayPos.ToString("F2") + " back=" + swayBack.ToString("F2"));
                Check(report, "external.sway.offCleanup", swayBack < 0.1f,
                    "back=" + swayBack.ToString("F3"));

                settings.swayEnabled = true;
                float onMin = 999f;
                float onMax = -999f;
                for (var k = 0; k < 8; k++)
                {
                    swayPhaseField.SetValue(preview, k * Mathf.PI / 4f);
                    InvokePrivate(driver, "LateUpdate");
                    updater.OnLateUpdate();
                    var v = bodyX.Value - bodyBase;
                    onMin = Mathf.Min(onMin, v);
                    onMax = Mathf.Max(onMax, v);
                }

                settings.swayEnabled = false;
                float offMax = 0f;
                for (var k = 0; k < 8; k++)
                {
                    InvokePrivate(driver, "LateUpdate");
                    updater.OnLateUpdate();
                    offMax = Mathf.Max(offMax, Mathf.Abs(bodyX.Value - bodyBase));
                }

                Check(report, "external.sway.pipeline", onMax > 7.5f && onMin < -7.5f
                    && (onMax - onMin) > 15f && offMax < 2f,
                    "on=" + onMin.ToString("F2") + ".." + onMax.ToString("F2")
                    + " offMax=" + offMax.ToString("F2"));

                bool breathOk = Mathf.Abs(preview.BreathHz - 0.35f) < 0.0001f
                    && Mathf.Abs(preview.BreathDepth - 1f) < 0.0001f;
                float bMin = 999f;
                float bMax = -999f;
                var phases = new[] { 0f, Mathf.PI * 0.5f, Mathf.PI, Mathf.PI * 1.5f };
                for (var k = 0; k < phases.Length; k++)
                {
                    breathPhaseField.SetValue(preview, phases[k]);
                    var beforePhase = (float)breathPhaseField.GetValue(preview);
                    preview.ApplyAmbientFrame();
                    var afterPhase = (float)breathPhaseField.GetValue(preview);
                    var expectedPhase = beforePhase + Time.deltaTime * preview.BreathHz * Mathf.PI * 2f;
                    var expected = Mathf.Lerp(breath.DefaultValue, breath.MaximumValue,
                        (Mathf.Sin(afterPhase) + 1f) * 0.5f * preview.BreathDepth);
                    if (Mathf.Abs(afterPhase - expectedPhase) > 0.001f
                        || Mathf.Abs(breath.Value - expected) > 0.002f)
                    {
                        breathOk = false;
                    }
                    bMin = Mathf.Min(bMin, breath.Value);
                    bMax = Mathf.Max(bMax, breath.Value);
                }

                Check(report, "external.breath.baseline", breathOk && bMax - bMin > 0.5f,
                    "ok=" + breathOk + " range=" + bMin.ToString("F3") + ".." + bMax.ToString("F3")
                    + " hz=" + preview.BreathHz.ToString("F2") + " depth=" + preview.BreathDepth.ToString("F2"));

                settings.swayEnabled = true;
                swayPhaseField.SetValue(preview, Mathf.PI * 0.5f);
                InvokePrivate(driver, "LateUpdate");
                updater.OnLateUpdate();
                var beforeSleep = Mathf.Abs(bodyX.Value - bodyBase);
                sleep.ForceStage("dozing");
                InvokePrivate(driver, "LateUpdate");
                updater.OnLateUpdate();
                var duringSleep = Mathf.Abs(bodyX.Value - bodyBase);
                sleep.ForceStage("awake");
                Check(report, "external.sway.sleepCleanup", beforeSleep > 7.5f && duringSleep < 2f,
                    "before=" + beforeSleep.ToString("F2") + " during=" + duringSleep.ToString("F2"));

                settings.swayEnabled = savedSway;
                settings.autoMode = savedAuto;
                settings.breathingEnabled = savedBreath;
                SettingsStore.Save();
            }

            // 外部：口型
            mouth.Speak("测试台词", 1f);
            InvokePrivate(driver, "LateUpdate");
            var mouthOpen = bridge.Get(MouthSync.MouthParameterId, -1f);
            mouth.Stop();
            Check(report, "external.mouth", mouthOpen > 0.05f,
                "mouthOpen=" + mouthOpen.ToString("F3"));

            // 外部：表情
            var names = expressions.Names;
            var exprOk = names.Count > 0;
            var raised = 0;
            var flashName = string.Empty;
            if (exprOk)
            {
                flashName = names.Contains("脸红") ? "脸红" : names[0];
                expressions.Flash(flashName, 2f);
                var targetIds = new List<string>(expressions.FlashTargetIds);
                var defaults = new Dictionary<string, float>();
                foreach (var id in targetIds)
                {
                    var p = bridge.Find(id);
                    if (p != null) defaults[id] = p.DefaultValue;
                }

                InvokePrivate(driver, "LateUpdate");
                foreach (var id in targetIds)
                {
                    var p = bridge.Find(id);
                    if (p != null && defaults.ContainsKey(id)
                        && Mathf.Abs(p.Value - defaults[id]) > 0.0001f)
                    {
                        raised++;
                    }
                }

                expressions.CancelFlash();
                exprOk = targetIds.Count > 0 && raised > 0;
            }

            Check(report, "external.expression", exprOk,
                "name=" + flashName + " count=" + names.Count + " raised=" + raised);
            Debug.Log("CI_P2_EXT_EXPR name=" + flashName + " count=" + names.Count
                + " raised=" + raised + " ok=" + exprOk);

            // 外部：物理回灌
            var rawAngleX = bridge.Find("AngleX");
            var feedOk = false;
            var feedValue = 0f;
            var feedExpected = 0f;
            if (rawAngleX != null)
            {
                var range = rawAngleX.MaximumValue - rawAngleX.MinimumValue;
                var sourceValue = rawAngleX.DefaultValue + range * 0.25f;
                var clamped = Mathf.Clamp(sourceValue, rawAngleX.MinimumValue, rawAngleX.MaximumValue);
                bridge.TrySet("ParamAngleX", clamped);
                InvokePrivate(driver, "LateUpdate");
                feedValue = rawAngleX.Value;
                feedExpected = clamped;
                feedOk = Mathf.Abs(feedValue - feedExpected) < 0.01f;
            }

            Check(report, "external.physicsFeed", feedOk,
                "AngleX=" + (rawAngleX != null) + " expected=" + feedExpected.ToString("F3")
                + " actual=" + feedValue.ToString("F3"));
            Debug.Log("CI_P2_EXT_PHYS AngleX=" + (rawAngleX != null)
                + " expected=" + feedExpected.ToString("F3")
                + " actual=" + feedValue.ToString("F3") + " ok=" + feedOk);

            // 外部：戳（物理参数跨帧变化）
            poke.Trigger(PetZone.Face, 1f);
            var pokeId = new[] { "SideHairX1", "SkirtX1", "Param_Angle_Rotation86", "REar3" }
                .FirstOrDefault(id => bridge.Find(id) != null);
            var pokeOk = !string.IsNullOrEmpty(pokeId);
            var pokeV1 = 0f;
            var pokeV2 = 0f;
            if (pokeOk)
            {
                poke.ApplyFrameForTest(0.1f);
                pokeV1 = bridge.Get(pokeId);
                poke.ApplyFrameForTest(0.2f);
                pokeV2 = bridge.Get(pokeId);
                pokeOk = Mathf.Abs(pokeV1 - pokeV2) > 0.0001f;
            }

            Check(report, "external.poke", pokeOk,
                "param=" + (pokeId ?? "none") + " v1=" + pokeV1.ToString("F4")
                + " v2=" + pokeV2.ToString("F4"));
            Debug.Log("CI_P2_EXT_POKE param=" + (pokeId ?? "none")
                + " v1=" + pokeV1.ToString("F4") + " v2=" + pokeV2.ToString("F4") + " ok=" + pokeOk);

            // 外部：睡眠（主流程 + 晚帧）
            sleep.ForceStage("dozing");
            steps.Clear();
            InvokePrivate(driver, "LateUpdate");
            var sleepMainWrites = steps.Contains("sleep");
            steps.Clear();
            updater.OnLateUpdate();
            var sleepLateWrites = SequenceEqual(steps, new[] { "external:sleep" });
            Check(report, "external.sleep", sleepMainWrites && sleepLateWrites && sleep.Stage == "dozing",
                "stage=" + sleep.Stage + " main=" + sleepMainWrites + " late=" + sleepLateWrites);

            // 5) 切空态：清理组件引用/状态（BindModel(null)）并无 NRE
            changed = 0;
            var switchEmpty = host.SwitchToBuiltIn();
            var modelRootField = typeof(PetModelZoom).GetField("_modelRoot", BindingFlags.Instance | BindingFlags.NonPublic);
            var zoomRoot = modelRootField != null ? modelRootField.GetValue(modelZoom) as Transform : null;
            var clearedOk = switchEmpty && host.CurrentModel == null && host.IsEmptyState
                && host.CurrentDisplayName == "无模型" && !host.IsExternalLoaded && changed > 0
                && bridge.Model == null && !bridge.IsReady && !mouth.Supported
                && gaze.BoundModel == null && expressions.BoundModel == null
                && motion.BoundModel == null && poke.BoundModel == null
                && sleep.BoundModel == null && shadow.BoundModel == null
                && finalApply.BoundModel == null && interact.BoundModel == null
                && !interact.InputEnabled && sleep.Stage == "awake"
                && motion.IsProceduralIdle && zoomRoot == null;
            Check(report, "switch.empty.cleanup", clearedOk,
                "ret=" + switchEmpty + " currentNull=" + (host.CurrentModel == null)
                + " display=" + host.CurrentDisplayName
                + " inputEnabled=" + interact.InputEnabled
                + " sleepStage=" + sleep.Stage + " zoomRootNull=" + (zoomRoot == null)
                + " changed=" + changed);

            steps.Clear();
            InvokePrivate(driver, "LateUpdate");
            var emptyAgainOk = SequenceEqual(steps, expectedEmpty);
            Check(report, "switch.empty.noNre", emptyAgainOk,
                "order=" + string.Join(">", steps) + " ok=" + emptyAgainOk);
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
            if (root.GetComponent<PetModelZoom>() == null) root.AddComponent<PetModelZoom>();
            if (root.GetComponent<PetIdleActions>() == null) root.AddComponent<PetIdleActions>();
            if (root.GetComponent<ModelIdlePreview>() == null) root.AddComponent<ModelIdlePreview>();
            if (root.GetComponent<PetChatter>() == null) root.AddComponent<PetChatter>();
            if (root.GetComponent<PetController>() == null) root.AddComponent<PetController>();
            if (root.GetComponent<ModelHost>() == null) root.AddComponent<ModelHost>();
        }

        private static string ResolvePackage()
        {
            var package = Environment.GetEnvironmentVariable("DESKPET_M3_MODEL");
            if (!string.IsNullOrEmpty(package) && Directory.Exists(package)) return package;
            return Path.GetFullPath(Path.Combine(Application.dataPath, "..",
                "Logs", "ci", "m3-model", "with-exp3"));
        }

        private static int GetDefaultOrder(Type type)
        {
            var attr = Attribute.GetCustomAttribute(type, typeof(DefaultExecutionOrder)) as DefaultExecutionOrder;
            return attr != null ? attr.order : 0;
        }

        private static bool SequenceEqual(List<string> actual, string[] expected)
        {
            if (actual == null || expected == null || actual.Count != expected.Length) return false;
            for (var i = 0; i < expected.Length; i++)
            {
                if (actual[i] != expected[i]) return false;
            }

            return true;
        }

        private static void InvokePrivate(object target, string methodName)
        {
            var method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
            if (method == null)
            {
                throw new MissingMethodException(target.GetType().Name, methodName);
            }

            method.Invoke(target, null);
        }

        private static void SetField(object target, string fieldName, object value)
        {
            var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            if (field == null)
            {
                throw new MissingFieldException(target.GetType().Name, fieldName);
            }

            field.SetValue(target, value);
        }

        private static void Check(Report report, string name, bool ok, string detail)
        {
            report.cases.Add(new CaseResult { name = name, pass = ok, detail = detail });
            Debug.Log("CI_P2_CASE " + name + " ok=" + ok + " " + detail);
        }

        private sealed class LogCapture : IDisposable
        {
            private readonly List<string> _lines = new List<string>();
            private readonly Application.LogCallback _handler;

            public LogCapture()
            {
                _handler = (condition, stackTrace, type) => _lines.Add(condition);
                Application.logMessageReceived += _handler;
            }

            public int Count
            {
                get { return _lines.Count; }
            }

            public bool AnyContains(string text)
            {
                foreach (var line in _lines)
                {
                    if (line != null && line.Contains(text)) return true;
                }

                return false;
            }

            public void Dispose()
            {
                Application.logMessageReceived -= _handler;
            }
        }

        [Serializable]
        private sealed class Report
        {
            public string startedAt;
            public string finishedAt;
            public string workDir;
            public int total;
            public int passed;
            public int failed;
            public List<CaseResult> cases = new List<CaseResult>();
        }

        [Serializable]
        private sealed class CaseResult
        {
            public string name;
            public bool pass;
            public string detail;
        }
    }
}
