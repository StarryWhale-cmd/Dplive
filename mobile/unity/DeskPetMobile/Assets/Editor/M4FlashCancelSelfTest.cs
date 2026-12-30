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
    /// M4 后续：戳表情 flash 取消与回基线自检。
    /// 覆盖：关戳开关 / 改槽位(不触发/自动) / 切模型 / ClearExpression / 正常 EndFlash / 换名替换，
    /// 以及取消后嘴巴可说话、内置 23 表情/手动多选/笑容不回归、重启后「不触发」持久化。
    /// </summary>
    public static class M4FlashCancelSelfTest
    {
        private const string MouthId = "ParamMouthOpenY";

        public static void Run()
        {
            var outDir = Path.Combine(Application.dataPath, "..", "Logs", "ci");
            Directory.CreateDirectory(outDir);
            var workDir = Path.Combine(outDir, "m4-flash-tests");
            if (Directory.Exists(workDir)) Directory.Delete(workDir, true);
            Directory.CreateDirectory(workDir);

            var report = new FlashReport { startedAt = DateTime.UtcNow.ToString("o"), workDir = workDir };
            var settingsPath = Path.Combine(workDir, "settings.json");
            SettingsStore.SetFilePathForTest(settingsPath);
            try
            {
                RunCases(report, workDir);
            }
            catch (Exception e)
            {
                report.cases.Add(new FlashCase
                {
                    name = "exception",
                    expected = "no exception",
                    actual = e.GetType().Name + ": " + e.Message + "\n" + e.StackTrace,
                    pass = false
                });
            }
            finally
            {
                SettingsStore.ClearFilePathForTest();
            }

            report.finishedAt = DateTime.UtcNow.ToString("o");
            report.passed = 0;
            report.failed = 0;
            foreach (var item in report.cases)
            {
                if (item.pass) report.passed++;
                else report.failed++;
            }

            var jsonPath = Path.Combine(outDir, "m4-flash-selftest.json");
            File.WriteAllText(jsonPath, JsonUtility.ToJson(report, true), new UTF8Encoding(false));
            Debug.Log("CI_M4FLASH_SELFTEST json=" + jsonPath
                + " total=" + report.cases.Count
                + " passed=" + report.passed + " failed=" + report.failed);
            if (report.failed > 0)
            {
                foreach (var item in report.cases)
                {
                    if (!item.pass)
                    {
                        Debug.LogError("CI_M4FLASH_FAIL " + item.name
                            + " expected=" + item.expected + " actual=" + item.actual);
                    }
                }

                if (Application.isBatchMode) EditorApplication.Exit(2);
                return;
            }

            Debug.Log("CI_M4FLASH_RESULT ok=True");
        }

        private static void RunCases(FlashReport report, string workDir)
        {
            var package = ResolvePackage();
            var model3Path = Directory.GetFiles(package, "*.model3.json", SearchOption.AllDirectories)
                .FirstOrDefault();
            EditorSceneManager.OpenScene("Assets/Scenes/PetPortrait.unity");
            var host = UnityEngine.Object.FindObjectOfType<ModelHost>();
            if (host == null)
            {
                Check(report, "host.present", "true", "false");
                return;
            }

            host.EnsureBuiltInModel();
            var baselineOk = host.CaptureBuiltInControllers();
            Check(report, "host.baseline", "True", baselineOk.ToString());

            var loaded = host.LoadForTest(package, model3Path, "flash-test", "FlashTest");
            Check(report, "model.load", "True", loaded.ToString());
            Debug.Log("CI_M4FLASH package=" + package + " model3=" + Path.GetFileName(model3Path));

            // EyeBlink 组混入非眼睛参数时只过滤 blink 写入；标准组不动；过滤为空保留原组。
            var blinkModel = host.CurrentModel;
            var eyeL = blinkModel != null ? blinkModel.Parameters.FindById("ParamEyeLOpen") : null;
            var eyeR = blinkModel != null ? blinkModel.Parameters.FindById("ParamEyeROpen") : null;
            var blinkEyesBefore = (eyeL != null && eyeL.GetComponent<CubismEyeBlinkParameter>() != null ? 1 : 0)
                + (eyeR != null && eyeR.GetComponent<CubismEyeBlinkParameter>() != null ? 1 : 0);
            var probeParam = blinkModel != null
                ? blinkModel.Parameters.FirstOrDefault(p => p != null && !EyeBlinkFilter.IsAllowedId(p.Id)
                    && p.GetComponent<CubismEyeBlinkParameter>() == null)
                : null;
            var blinkController = blinkModel != null ? blinkModel.GetComponent<CubismEyeBlinkController>() : null;
            var mixed = new List<string>();
            if (probeParam != null)
            {
                probeParam.gameObject.AddComponent<CubismEyeBlinkParameter>();
                mixed = EyeBlinkFilter.Apply(blinkModel, "EyeBlinkTest");
            }
            var mixedFallback = mixed.Count > 0 && blinkModel != null
                ? EyeBlinkFilter.ApplyFallback(blinkModel, "EyeBlinkTest") : new List<string>();
            var mixedOk = probeParam != null && blinkEyesBefore == 2 && blinkController != null
                && mixed.Contains(probeParam.Id)
                && mixedFallback.Count == 0
                && probeParam.GetComponent<CubismEyeBlinkParameter>() == null
                && eyeL.GetComponent<CubismEyeBlinkParameter>() != null
                && eyeR.GetComponent<CubismEyeBlinkParameter>() != null;
            Check(report, "eyeblink.filter.mixed", "True", mixedOk.ToString());

            var standardRemoved = blinkModel != null ? EyeBlinkFilter.Apply(blinkModel, "EyeBlinkTest") : new List<string>();
            var standardFallback = blinkModel != null ? EyeBlinkFilter.ApplyFallback(blinkModel, "EyeBlinkTest") : new List<string>();
            var standard = blinkModel != null && standardRemoved.Count == 0 && standardFallback.Count == 0
                && eyeL.GetComponent<CubismEyeBlinkParameter>() != null
                && eyeR.GetComponent<CubismEyeBlinkParameter>() != null;
            var emptySource = new[] { "Param13", "Param14" };
            var emptyKept = EyeBlinkFilter.FilterIds(emptySource, id => true, out var preserved);
            var emptyOk = preserved && emptyKept.Length == 2 && emptyKept.Contains("Param13")
                && emptyKept.Contains("Param14");
            var mixedFilter = EyeBlinkFilter.FilterIds(
                new[] { "Param13", "Param14", "ParamEyeLOpen", "ParamEyeROpen" }, id => true, out var mixedPreserved);
            var mixedFilterOk = !mixedPreserved && mixedFilter.Length == 2
                && mixedFilter.Contains("ParamEyeLOpen") && mixedFilter.Contains("ParamEyeROpen");
            Check(report, "eyeblink.filter.standardAndEmpty", "True|True|True",
                standard + "|" + emptyOk + "|" + mixedFilterOk);

            // 空 EyeBlink 组 fallback：模拟无标签/无控制器，但模型含 ParamEyeLOpen/ROpen。
            var fallbackNoEyeIds = EyeBlinkFilter.ResolveFallbackIds(new[] { "Param13", "Param14", "ParamMouthOpenY" });
            var fallbackOneEye = EyeBlinkFilter.ResolveFallbackIds(new[] { "ParamEyeLOpen", "Param13" });
            var fallbackNoEyes = fallbackNoEyeIds.Length == 0 && fallbackOneEye.Length == 1
                && fallbackOneEye[0] == "ParamEyeLOpen"
                && EyeBlinkFilter.ResolveFallbackIds(null).Length == 0;
            Check(report, "eyeblink.fallback.noEyes", "True", fallbackNoEyes.ToString());

            var fallbackAdded = new List<string>();
            if (blinkModel != null)
            {
                foreach (var tag in blinkModel.GetComponentsInChildren<CubismEyeBlinkParameter>(true))
                {
                    UnityEngine.Object.DestroyImmediate(tag);
                }
                var oldBlinkController = blinkModel.GetComponent<CubismEyeBlinkController>();
                if (oldBlinkController != null) UnityEngine.Object.DestroyImmediate(oldBlinkController);
                fallbackAdded = EyeBlinkFilter.ApplyFallback(blinkModel, "EyeBlinkFallbackTest");
            }
            var newBlinkController = blinkModel != null ? blinkModel.GetComponent<CubismEyeBlinkController>() : null;
            var fallbackEyes = eyeL != null && eyeR != null
                && eyeL.GetComponent<CubismEyeBlinkParameter>() != null
                && eyeR.GetComponent<CubismEyeBlinkParameter>() != null;
            var fallbackAgain = blinkModel != null
                ? EyeBlinkFilter.ApplyFallback(blinkModel, "EyeBlinkFallbackTest") : new List<string>();
            var fallbackOk = fallbackAdded.Count == 2
                && fallbackAdded.Contains("ParamEyeLOpen") && fallbackAdded.Contains("ParamEyeROpen")
                && newBlinkController != null && fallbackEyes && fallbackAgain.Count == 0;
            Check(report, "eyeblink.fallback.emptyGroup", "True", fallbackOk.ToString());

            var currentSettings = SettingsStore.Current;
            var breathParam = blinkModel != null ? blinkModel.Parameters.FindById("ParamBreath") : null;
            currentSettings.SetBreathScale("breath-test-a", 0.3f);
            currentSettings.SetBreathScale("breath-test-b", 1.2f);
            currentSettings.SetBreathScale("breath-test-c", 9f);
            var breathCenter = breathParam != null ? (breathParam.DefaultValue + breathParam.MaximumValue) * 0.5f : 0.5f;
            var expectedHigh = breathParam != null
                ? Mathf.Clamp(breathCenter + (breathParam.MaximumValue - breathCenter) * 0.3f,
                    breathParam.MinimumValue, breathParam.MaximumValue)
                : 0f;
            var breathScaleOk = breathParam != null
                && Mathf.Abs(PetBreath.ScaleOf(currentSettings, "breath-test-a") - 0.3f) < 0.0001f
                && Mathf.Abs(PetBreath.ScaleOf(currentSettings, "breath-test-b") - 1.2f) < 0.0001f
                && Mathf.Abs(PetBreath.ScaleOf(currentSettings, "breath-test-c") - PetBreath.MaxScale) < 0.0001f
                && Mathf.Abs(PetBreath.ScaleOf(currentSettings, "breath-test-unknown") - 1f) < 0.0001f
                && Mathf.Abs(PetBreath.ScaleValue(breathParam, breathParam.MaximumValue, 0.3f) - expectedHigh) < 0.0001f
                && Mathf.Abs(PetBreath.ScaleValue(breathParam, breathParam.MaximumValue, 1f)
                    - breathParam.MaximumValue) < 0.0001f;
            currentSettings.SetBreathScale("breath-test-a", 1f);
            currentSettings.SetBreathScale("breath-test-b", 1f);
            currentSettings.SetBreathScale("breath-test-c", 1f);
            Check(report, "breath.scale", "True", breathScaleOk.ToString());

            var resolveHost = PetBreath.ResolveModelId(currentSettings, "host-id", "lib-id");
            var resolveLib = PetBreath.ResolveModelId(currentSettings, string.Empty, "lib-id");
            var resolveActive = PetBreath.ResolveModelId(currentSettings, string.Empty, string.Empty);
            var resolveOk = resolveHost == "host-id" && resolveLib == "lib-id"
                && resolveActive == (currentSettings.activeModelId ?? string.Empty)
                && PetBreath.ResolveModelId(null, string.Empty, string.Empty) == string.Empty;
            Check(report, "breath.modelId.resolve", "True", resolveOk.ToString());

            var go = host.gameObject;
            var bridge = go.GetComponent<ParamBridge>();
            var expressions = go.GetComponent<PetExpressions>();
            var mouth = go.GetComponent<MouthSync>();
            var finalApply = go.GetComponent<PetFinalApply>();
            var poke = go.GetComponent<PetPokeFx>();
            var interact = go.GetComponent<PetInteract>();
            var panel = UnityEngine.Object.FindObjectOfType<SettingsPanel>();
            var ready = bridge != null && expressions != null && mouth != null
                && finalApply != null && poke != null && interact != null && panel != null;
            Check(report, "components", "True", ready.ToString());
            if (!ready) return;

            var settings = SettingsStore.Current;
            settings.pokeEnabled = true;
            interact.InputEnabled = true;

            var names = expressions.Names;
            Check(report, "expr.nonEmpty", "True", (names.Count > 0).ToString());
            if (names.Count == 0) return;

            // 选一个能做对照的名字（优先「慌张」，其次「＞＜」，否则第一个）与另一个目标不同的名字
            var text = names.Contains("慌张") ? "慌张"
                : names.Contains("＞＜") ? "＞＜"
                    : names[0];
            Check(report, "flash.pickName", "True", names.Any(n => n == text).ToString());

            // 槽位写入 + 触发（走真实 PetPokeFx.Trigger → ResolveForModel → Flash）
            panel.SetPokeExpressionForTest(false, text);
            var slot = PokeExpressionResolver.FindSlot(SettingsStore.Current, host.CurrentId);
            Check(report, "slot.saved", text, slot != null ? slot.head : "null");

            var targetIds = new List<string>();
            var defaults = new Dictionary<string, float>();
            poke.Trigger(PetZone.Face, 1f);
            Check(report, "flash.started", "True", expressions.IsFlashing.ToString());
            Check(report, "flash.name", text, expressions.FlashName);
            targetIds.AddRange(expressions.FlashTargetIds);
            Check(report, "flash.hasTargets", "True", (targetIds.Count > 0).ToString());
            finalApply.OnLateUpdate();
            foreach (var id in targetIds)
            {
                var p = bridge.Find(id);
                if (p == null) continue;
                defaults[id] = p.DefaultValue;
            }

            var raised = 0;
            foreach (var id in targetIds)
            {
                var p = bridge.Find(id);
                if (p != null && Mathf.Abs(p.Value - p.DefaultValue) > 0.0001f) raised++;
            }

            Check(report, "flash.applied", "True", (raised > 0).ToString());

            // 1) 改槽位为「不触发」→ 立即取消，参数回基线
            panel.SetPokeExpressionForTest(false, PokeExpressionResolver.None);
            Check(report, "cancel.slotNone.active", "False", expressions.IsFlashing.ToString());
            CheckDefault(report, "cancel.slotNone.baseline", bridge, targetIds, defaults);
            finalApply.OnLateUpdate();
            CheckDefault(report, "cancel.slotNone.baselineHold", bridge, targetIds, defaults);

            // 2) 改槽位为「自动」→ 立即取消（即使槽位等于当前解析结果）
            panel.SetPokeExpressionForTest(false, text);
            poke.Trigger(PetZone.Face, 1f);
            Check(report, "flash.started2", "True", expressions.IsFlashing.ToString());
            panel.SetPokeExpressionForTest(false, PokeExpressionResolver.Auto);
            Check(report, "cancel.slotAuto.active", "False", expressions.IsFlashing.ToString());
            CheckDefault(report, "cancel.slotAuto.baseline", bridge, targetIds, defaults);

            // 3) 关掉戳一戳（PetInteract.InputEnabled=false，设置开关走同一入口）→ 立即取消
            panel.SetPokeExpressionForTest(false, text);
            poke.Trigger(PetZone.Face, 1f);
            Check(report, "flash.started3", "True", expressions.IsFlashing.ToString());
            interact.InputEnabled = false;
            Check(report, "cancel.pokeOff.active", "False", expressions.IsFlashing.ToString());
            CheckDefault(report, "cancel.pokeOff.baseline", bridge, targetIds, defaults);
            interact.InputEnabled = true;

            // 4) 清表情（重置表情按钮）→ 也取消
            panel.SetPokeExpressionForTest(false, text);
            poke.Trigger(PetZone.Face, 1f);
            expressions.ClearExpression();
            Check(report, "cancel.clearExpr.active", "False", expressions.IsFlashing.ToString());
            CheckDefault(report, "cancel.clearExpr.baseline", bridge, targetIds, defaults);

            // 5) 切换模型 → 旧 flash 状态清掉，不带到新模型
            panel.SetPokeExpressionForTest(false, text);
            poke.Trigger(PetZone.Face, 1f);
            Check(report, "flash.started4", "True", expressions.IsFlashing.ToString());
            host.SwitchToBuiltIn();
            Check(report, "cancel.switchModel.active", "False", expressions.IsFlashing.ToString());
            Check(report, "cancel.switchModel.targets", "0", expressions.FlashTargetCount.ToString());

            // 6) 内置回归：23 表情、手动多选、笑容
            Check(report, "builtin.count", "23", expressions.Count.ToString());
            var manualOk = expressions.AddManual("脸红") && expressions.IsManualSelected("脸红");
            finalApply.OnLateUpdate();
            var removed = expressions.RemoveManual("脸红");
            Check(report, "builtin.manual", "True", (manualOk && removed).ToString());
            expressions.ConfigureSmile(true, 0.5f, 0.3f, 0.1f);
            finalApply.OnLateUpdate();
            var smileOn = expressions.SmileOn;
            expressions.ConfigureSmile(false, 0.0f, 0.0f, 0.0f);
            finalApply.OnLateUpdate();
            Check(report, "builtin.smile", "True", (smileOn && !expressions.SmileOn).ToString());
            Check(report, "builtin.countAfter", "23", expressions.Count.ToString());

            // 7) 正常到点 EndFlash → 目标参数立刻回基线
            var external = host.SwitchToForTest(package, model3Path, "flash-test", "FlashTest");
            Check(report, "model.reload", "True", external.ToString());
            panel.SetPokeExpressionForTest(false, text);
            poke.Trigger(PetZone.Face, 1f);
            finalApply.OnLateUpdate();
            InvokeEndFlash(expressions);
            CheckDefault(report, "endFlash.baseline", bridge, targetIds, defaults);
            expressions.CancelFlash();
            Check(report, "endFlash.cleanupCleared", "False", expressions.IsFlashing.ToString());

            // 8) 换名替换 flash：旧目标也回基线（避免旧表情残留在脸上）
            var replaced = false;
            for (var i = 0; i < expressions.Names.Count && !replaced; i++)
            {
                var candidate = expressions.Names[i];
                if (candidate == text) continue;
                panel.SetPokeExpressionForTest(false, text);
                poke.Trigger(PetZone.Face, 1f);
                finalApply.OnLateUpdate();
                var oldIds = new List<string>(expressions.FlashTargetIds);
                expressions.Flash(candidate, 2f);
                finalApply.OnLateUpdate();
                var newIds = expressions.FlashTargetIds;
                var overlap = oldIds.Any(id => newIds.Contains(id));
                if (!overlap)
                {
                    CheckDefault(report, "replace.oldBaseline", bridge, targetIds, defaults);
                    expressions.CancelFlash();
                    Check(report, "replace.cancelled", "False", expressions.IsFlashing.ToString());
                    replaced = true;
                }
                else
                {
                    expressions.CancelFlash();
                }
            }

            if (!replaced)
            {
                Debug.Log("CI_M4FLASH no disjoint second expression; skip replace case");
            }

            // 重新触发一次以确保后续第 9 步在外部模型上
            host.SwitchToForTest(package, model3Path, "flash-test", "FlashTest");
            bridge = go.GetComponent<ParamBridge>();

            // 9) 取消后嘴巴可说话
            panel.SetPokeExpressionForTest(false, PokeExpressionResolver.None);
            mouth.Speak("测试一句台词，嘴巴要动", 5f);
            var talking = mouth.IsTalking;
            finalApply.OnLateUpdate();
            var mouthOpen = bridge.Get(MouthId, -1f);
            Check(report, "mouth.talking", "True", talking.ToString());
            Check(report, "mouth.opens", "True", (mouthOpen > 0.01f) ? "True" : mouthOpen.ToString("F3"));
            CheckDefault(report, "mouth.baselineStillDefault", bridge, targetIds, defaults);

            // 9b) 旧 settings.manualExpressions 残留 + autoMode=false：
            //     flash 清理结束不能把旧手动名回放成自动表情（切模型后运行时手动层已清空）
            host.SwitchToForTest(package, model3Path, "flash-test", "FlashTest");
            bridge = go.GetComponent<ParamBridge>();
            panel.SetPokeExpressionForTest(false, text);
            settings = SettingsStore.Current;
            settings.autoMode = false;
            settings.manualExpressions.Clear();
            settings.manualExpressions.Add(text);
            poke.Trigger(PetZone.Face, 1f);
            Check(report, "stale.start", "True", expressions.IsFlashing.ToString());
            InvokeEndFlash(expressions);
            InvokeRestoreAfterFlashCleanup(expressions);
            Check(report, "stale.noReplay", "", expressions.SelectedName);
            Check(report, "stale.manualNone", "False", expressions.IsManualSelected(text).ToString());

            // 9c) 手动层真有选中时，flash 清理后手动表情仍在
            expressions.ClearExpression();
            expressions.AddManual(text);
            Check(report, "manual.selected", "True", expressions.IsManualSelected(text).ToString());
            poke.Trigger(PetZone.Face, 1f);
            finalApply.OnLateUpdate();
            InvokeEndFlash(expressions);
            InvokeRestoreAfterFlashCleanup(expressions);
            Check(report, "manual.survivesFlash", "True", expressions.IsManualSelected(text).ToString());
            Check(report, "manual.survivesFlashSelected", text, expressions.SelectedName);
            expressions.RemoveManual(text);
            settings.autoMode = true;
            settings.manualExpressions.Clear();
            expressions.ClearExpression();

            // 10) 「不触发」持久化（重启后仍不触发）
            settings = SettingsStore.Current;
            settings.pokeExpressions.Clear();
            settings.pokeExpressions.Add(new PokeExpressionSlot
            {
                modelId = host.CurrentId,
                head = PokeExpressionResolver.None,
                body = PokeExpressionResolver.None
            });
            var savePath = Path.Combine(workDir, "settings-restart.json");
            SettingsStore.SaveTo(settings, savePath);
            var reloaded = SettingsStore.LoadFrom(savePath);
            var resolved = PokeExpressionResolver.ResolveForModel(
                reloaded, host.CurrentId, false, expressions.Names);
            Check(report, "restart.nonePersists", "null", resolved ?? "null");

            RunBuiltInExpressionCases(report, host, workDir);
        }

        /// <summary>
        /// 大肥鱼「前倾」ambient 覆盖与「脸红」key7 残留回归：
        /// 手动开关、戳身体 flash、rua、flash/手动/预设叠加、羁绊 Play 结束、睡眠/切模型/重启。
        /// </summary>
        private static void RunBuiltInExpressionCases(FlashReport report, ModelHost host, string workDir)
        {
            host.SwitchToBuiltIn();
            var go = host.gameObject;
            var bridge = go.GetComponent<ParamBridge>();
            var expressions = go.GetComponent<PetExpressions>();
            var finalApply = go.GetComponent<PetFinalApply>();
            var preview = go.GetComponentInChildren<DeskPet.Dev.ModelIdlePreview>(true);
            if (preview == null) preview = UnityEngine.Object.FindObjectOfType<DeskPet.Dev.ModelIdlePreview>();
            var poke = go.GetComponent<PetPokeFx>();
            var sleep = go.GetComponent<PetSleep>();
            if (sleep == null) sleep = go.GetComponentInChildren<PetSleep>(true);
            var runner = go.GetComponent<PetPresetRunner>();
            if (runner == null) runner = UnityEngine.Object.FindObjectOfType<PetPresetRunner>();
            if (runner == null)
            {
                runner = go.AddComponent<PetPresetRunner>();
                SetPrivateField(finalApply, "_presets", runner);
            }
            if (runner != null && finalApply.PresetRunner == null)
            {
                SetPrivateField(finalApply, "_presets", runner);
            }
            var panel = UnityEngine.Object.FindObjectOfType<SettingsPanel>();
            var settings = SettingsStore.Current;
            var idleActions = go.GetComponent<PetIdleActions>();
            if (idleActions == null) idleActions = go.GetComponentInChildren<PetIdleActions>(true);
            if (idleActions == null) idleActions = go.AddComponent<PetIdleActions>();
            InvokePrivate(idleActions, "Awake");
            InvokePrivate(idleActions, "Start");
            var ready = bridge != null && expressions != null && finalApply != null
                && preview != null && poke != null && sleep != null && runner != null
                && panel != null && idleActions != null;
            Debug.Log("CI_M4FLASH_BUILTIN preview=" + (preview != null)
                + " poke=" + (poke != null) + " sleep=" + (sleep != null)
                + " runner=" + (runner != null) + " panel=" + (panel != null));
            Check(report, "exprResidue.components", "True", ready.ToString());
            if (!ready) return;

            settings.autoMode = false;
            settings.manualExpressions.Clear();
            settings.pokeEnabled = true;
            settings.ruaEnabled = true;
            settings.swayEnabled = false;
            expressions.ClearExpression();

            var key7 = bridge.Find("key7");
            var lean = bridge.Find("LeanInput");
            Check(report, "exprResidue.model", "True|True|True",
                (expressions.Names.Contains("脸红") && expressions.Names.Contains("前倾"))
                + "|" + (key7 != null) + "|" + (lean != null));
            if (key7 == null || lean == null) return;

            var clock = 1000f;
            expressions.SetClockForTest(() => clock);
            var key7Default = key7.DefaultValue;

            // 1) 手动脸红 on→off + 清理结束后 key7 回静止值
            expressions.AddManual("脸红");
            finalApply.OnLateUpdate();
            var manualOn = key7.Value > 0.5f && expressions.IsManualSelected("脸红");
            var manualState = expressions.IsExpressionControlled("key7");
            var ambientNotBlockedByBlush = !expressions.IsExpressionControlled("ParamBreath")
                && !expressions.IsExpressionControlled("LeanInput");
            expressions.RemoveManual("脸红");
            finalApply.OnLateUpdate();
            clock += 1.4f;
            finalApply.OnLateUpdate();
            var manualOff = Mathf.Abs(key7.Value - key7Default) < 0.01f
                && !expressions.IsManualSelected("脸红");
            Check(report, "exprResidue.manualBlush", "True|True|False|True",
                manualOn + "|" + (manualState && manualOff) + "|" + expressions.IsManualSelected("脸红")
                + "|" + ambientNotBlockedByBlush);

            // 2) 戳身体自动脸红：Flash 2s 到时 EndFlash + 清理结束回 0
            panel.SetPokeExpressionForTest(true, PokeExpressionResolver.Auto);
            expressions.ClearExpression();
            finalApply.OnLateUpdate();
            poke.Trigger(PetZone.Chest, 1f);
            finalApply.OnLateUpdate();
            var pokeFlash = expressions.IsFlashing && key7.Value > 0.5f;
            InvokeEndFlash(expressions);
            finalApply.OnLateUpdate();
            var pokeCleared = Mathf.Abs(key7.Value - key7Default) < 0.01f && !expressions.IsFlashing;
            Check(report, "exprResidue.pokeBodyFlash", "True|True", pokeFlash + "|" + pokeCleared);

            // 3) rua 在 4s 身体 flash 结束前收尾，EndRelease 不能把 key7 留 1
            expressions.ClearExpression();
            finalApply.OnLateUpdate();
            expressions.Flash("脸红", 4f);
            finalApply.OnLateUpdate();
            var ruaFlash = key7.Value > 0.5f;
            expressions.BeginRuaRelease(0.5f);
            InvokePrivate(expressions, "EndRelease");
            finalApply.OnLateUpdate();
            clock += 1.4f;
            finalApply.OnLateUpdate();
            var ruaCleared = Mathf.Abs(key7.Value - key7Default) < 0.01f;
            Check(report, "exprResidue.ruaRelease", "True|True", ruaFlash + "|" + ruaCleared);

            // 4) 手动表情与 flash 叠加：baseline 不能捕获成 1，关闭后不残留
            expressions.ClearExpression();
            finalApply.OnLateUpdate();
            expressions.Flash("脸红", 2f);
            finalApply.OnLateUpdate();
            expressions.AddManual("脸红");
            finalApply.OnLateUpdate();
            var baselineDict = GetPrivateField(expressions, "_compositeBaseline")
                as Dictionary<string, float>;
            float baselineValue;
            var baselineClean = baselineDict != null
                && baselineDict.TryGetValue("key7", out baselineValue)
                && Mathf.Abs(baselineValue - key7Default) < 0.01f;
            expressions.RemoveManual("脸红");
            finalApply.OnLateUpdate();
            InvokeEndFlash(expressions);
            finalApply.OnLateUpdate();
            clock += 1.4f;
            finalApply.OnLateUpdate();
            var overlapCleared = Mathf.Abs(key7.Value - key7Default) < 0.01f;
            Check(report, "exprResidue.manualFlashBaseline", "True|True|0",
                (baselineClean && overlapCleared).ToString() + "|" + overlapCleared + "|"
                + expressions.ManualNames.Count);

            // 5) 预设表情与 flash 叠加：预设清理后 key7 回 0
            expressions.ClearExpression();
            finalApply.OnLateUpdate();
            runner.SetClockForTest(() => clock);
            var preset = new CustomPreset
            {
                id = "p_expr_blush",
                name = "p_expr_blush",
                modelId = host.CurrentId,
                duration = 10f,
                fade = 0f,
                expressionNames = new List<string> { "脸红" }
            };
            expressions.Flash("脸红", 2f);
            finalApply.OnLateUpdate();
            var presetApplied = runner.Apply(preset);
            finalApply.OnLateUpdate();
            var presetBaselineDict = GetPrivateField(expressions, "_compositeBaseline")
                as Dictionary<string, float>;
            var presetBaselineClean = presetBaselineDict != null
                && presetBaselineDict.TryGetValue("key7", out baselineValue)
                && Mathf.Abs(baselineValue - key7Default) < 0.01f;
            runner.End("exprResidueTest");
            clock += 2.0f;
            finalApply.OnLateUpdate();
            InvokeEndFlash(expressions);
            finalApply.OnLateUpdate();
            clock += 2.0f;
            finalApply.OnLateUpdate();
            var presetCleared = Mathf.Abs(key7.Value - key7Default) < 0.01f;
            Check(report, "exprResidue.presetFlashBaseline", "True|True|True",
                presetApplied.ToString() + "|" + presetBaselineClean + "|" + presetCleared);

            // 6) 隔离用例：PlayFor("脸红",3) 激活时 key7>0.5，到期后 key7 回默认、控制器停
            expressions.ClearExpression();
            finalApply.OnLateUpdate();
            ResetFlashResidueForTest(expressions);
            settings.manualExpressions.Clear();
            var isolated = !expressions.IsFlashing && expressions.ManualNames.Count == 0
                && !expressions.HasActiveExpression && !expressions.IsExpressionControlled("key7");
            var playForStarted = expressions.PlayFor("脸红", 3f);
            ApplyExpressionInstant(expressions);
            finalApply.OnLateUpdate();
            var playForActive = playForStarted && expressions.SelectedName == "脸红"
                && key7.Value > 0.5f && expressions.IsExpressionControlled("key7")
                && expressions.ControllerEnabled;
            clock += 3.2f;
            InvokePrivate(expressions, "Update");
            finalApply.OnLateUpdate();
            var playForCleared = string.IsNullOrEmpty(expressions.SelectedName)
                && !expressions.ControllerEnabled
                && Mathf.Abs(key7.Value - key7Default) < 0.01f
                && !expressions.IsExpressionControlled("key7");
            Check(report, "exprResidue.playForBlush", "True|True|True|True",
                isolated + "|" + playForStarted + "|" + playForActive + "|" + playForCleared);

            // 6b) 羁绊 PlayFor 一次性结束：激活 key7>0.5，3s 后 key7 回默认
            expressions.ClearExpression();
            finalApply.OnLateUpdate();
            ResetFlashResidueForTest(expressions);
            var bondIsolated = !expressions.IsFlashing && expressions.ManualNames.Count == 0
                && !expressions.HasActiveExpression && !expressions.IsExpressionControlled("key7")
                && (runner == null || !runner.HasPresetLayer);
            settings.bondPts = 19;
            settings.bondLevelSeen = 0;
            settings.bondExpr = "脸红";
            PetBond.Add(1, expressions);
            ApplyExpressionInstant(expressions);
            finalApply.OnLateUpdate();
            var bondStarted = bondIsolated && expressions.SelectedName == "脸红"
                && key7.Value > 0.5f && expressions.IsExpressionControlled("key7")
                && expressions.ControllerEnabled;
            clock += 4.0f;
            InvokePrivate(expressions, "Update");
            finalApply.OnLateUpdate();
            var bondCleared = string.IsNullOrEmpty(expressions.SelectedName)
                && !expressions.ControllerEnabled
                && Mathf.Abs(key7.Value - key7Default) < 0.01f
                && !expressions.IsExpressionControlled("key7");
            settings.bondPts = 0;
            settings.bondLevelSeen = 0;
            Check(report, "exprResidue.bondPlayEnds", "True|True|True",
                bondIsolated + "|" + bondStarted + "|" + (bondCleared && playForCleared));

            // 6c) 自动表情池：Play 3s 到期后 key7 回默认
            expressions.ClearExpression();
            finalApply.OnLateUpdate();
            ResetFlashResidueForTest(expressions);
            var idleMotion = go.GetComponent<PetIdleMotion>();
            if (idleMotion != null)
            {
                SetPrivateField(idleMotion, "_autoActionActive", false);
                SetPrivateField(idleMotion, "_presetIdleActionActive", false);
                SetPrivateField(idleMotion, "<CurrentAction>k__BackingField", "IDLE");
            }
            sleep.ForceStage("awake");
            settings.autoMode = true;
            settings.idleActionsEnabled = true;
            settings.idleMotions.Clear();
            settings.idleSmiles.Clear();
            settings.idleExpressions = new List<string> { "脸红" };
            idleActions.SetClockForTest(() => clock);
            idleActions.RequestNextActionForTest();
            InvokePrivate(idleActions, "Update");
            ApplyExpressionInstant(expressions);
            finalApply.OnLateUpdate();
            var idleStarted = expressions.SelectedName == "脸红" && key7.Value > 0.5f
                && expressions.IsExpressionControlled("key7");
            clock += 3.2f;
            InvokePrivate(idleActions, "Update");
            finalApply.OnLateUpdate();
            var idleCleared = string.IsNullOrEmpty(expressions.SelectedName)
                && !expressions.ControllerEnabled
                && Mathf.Abs(key7.Value - key7Default) < 0.01f
                && !expressions.IsExpressionControlled("key7");
            idleActions.ClearClockForTest();
            settings.idleExpressions.Clear();
            settings.autoMode = false;
            Check(report, "exprResidue.idleAutoExpiry", "True|True|True",
                idleStarted + "|" + idleCleared + "|" + (idleActions.LastAction == "脸红"));

            // 6d) 睡眠/聊天进入：自动脸红清掉，手动脸红保留（P2-1）
            expressions.ClearExpression();
            finalApply.OnLateUpdate();
            ResetFlashResidueForTest(expressions);
            expressions.PlayFor("脸红", 3f);
            ApplyExpressionInstant(expressions);
            finalApply.OnLateUpdate();
            var sleepAutoStarted = key7.Value > 0.5f;
            sleep.ForceStage("asleep");
            finalApply.OnLateUpdate();
            var sleepAutoCleared = sleepAutoStarted && !expressions.IsFlashing
                && string.IsNullOrEmpty(expressions.SelectedName)
                && Mathf.Abs(key7.Value - key7Default) < 0.01f
                && !expressions.IsExpressionControlled("key7");
            sleep.ForceStage("awake");
            expressions.ClearExpression();
            expressions.AddManual("脸红");
            finalApply.OnLateUpdate();
            sleep.ForceStage("asleep");
            finalApply.OnLateUpdate();
            var sleepManualKept = expressions.IsManualSelected("脸红") && key7.Value > 0.5f;
            sleep.ForceStage("awake");
            expressions.ClearExpression();
            finalApply.OnLateUpdate();

            expressions.PlayFor("脸红", 3f);
            ApplyExpressionInstant(expressions);
            finalApply.OnLateUpdate();
            var chatAutoStarted = key7.Value > 0.5f;
            expressions.ClearAutoExpression(true);
            finalApply.OnLateUpdate();
            var chatAutoCleared = chatAutoStarted && !expressions.IsFlashing
                && string.IsNullOrEmpty(expressions.SelectedName)
                && !expressions.ControllerEnabled
                && Mathf.Abs(key7.Value - key7Default) < 0.01f
                && !expressions.IsExpressionControlled("key7");
            expressions.AddManual("脸红");
            finalApply.OnLateUpdate();
            expressions.ClearAutoExpression(true);
            finalApply.OnLateUpdate();
            var chatManualKept = expressions.IsManualSelected("脸红") && key7.Value > 0.5f;
            expressions.ClearExpression();
            finalApply.OnLateUpdate();
            Check(report, "exprResidue.sleepChatAutoClear", "True|True|True|True|True",
                sleepAutoCleared + "|" + sleepManualKept + "|" + chatAutoCleared
                + "|" + chatManualKept + "|" + (Mathf.Abs(key7.Value - key7Default) < 0.01f));

            // 6e) 自动到期与 flash 重叠：只清自动层，不取消正在进行的 flash（P2-6）
            expressions.ClearExpression();
            finalApply.OnLateUpdate();
            ResetFlashResidueForTest(expressions);
            expressions.Flash("脸红", 4f);
            finalApply.OnLateUpdate();
            expressions.PlayFor("脸红", 1f);
            ApplyExpressionInstant(expressions);
            finalApply.OnLateUpdate();
            clock += 1.2f;
            InvokePrivate(expressions, "Update");
            finalApply.OnLateUpdate();
            var autoExpiredFlashKept = expressions.IsFlashing && expressions.FlashName == "脸红"
                && key7.Value > 0.5f;
            InvokeEndFlash(expressions);
            finalApply.OnLateUpdate();
            clock += 1.4f;
            finalApply.OnLateUpdate();
            var autoExpiredFlashDone = !expressions.IsFlashing
                && Mathf.Abs(key7.Value - key7Default) < 0.01f
                && !expressions.IsExpressionControlled("key7");
            Check(report, "exprResidue.autoExpiryKeepsFlash", "True|True",
                autoExpiredFlashKept + "|" + autoExpiredFlashDone);

            // 7) 睡眠/切模型清理 flash
            expressions.ClearExpression();
            finalApply.OnLateUpdate();
            expressions.Flash("脸红", 4f);
            finalApply.OnLateUpdate();
            sleep.ForceStage("asleep");
            finalApply.OnLateUpdate();
            var sleepCleared = !expressions.IsFlashing
                && Mathf.Abs(key7.Value - key7Default) < 0.01f;
            sleep.ForceStage("awake");
            Check(report, "exprResidue.sleepClearsFlash", "True", sleepCleared.ToString());

            // 6f) 自动表情池到期/关闭：只清自动层，保留正在进行的 flash（P2-1）
            expressions.ClearExpression();
            finalApply.OnLateUpdate();
            ResetFlashResidueForTest(expressions);
            sleep.ForceStage("awake");
            ResetIdleMotionForTest(idleMotion);
            settings.autoMode = true;
            settings.idleActionsEnabled = true;
            settings.idleMotions.Clear();
            settings.idleSmiles.Clear();
            settings.idleExpressions = new List<string> { "脸红" };
            idleActions.SetClockForTest(() => clock);
            idleActions.RequestNextActionForTest();
            InvokePrivate(idleActions, "Update");
            ApplyExpressionInstant(expressions);
            finalApply.OnLateUpdate();
            expressions.Flash("脸红", 4f);
            finalApply.OnLateUpdate();
            clock += 3.2f;
            InvokePrivate(idleActions, "Update");
            finalApply.OnLateUpdate();
            var idleExpireFlashKept = expressions.IsFlashing && expressions.FlashName == "脸红"
                && key7.Value > 0.5f && string.IsNullOrEmpty(expressions.SelectedName)
                && !expressions.ControllerEnabled;
            InvokeEndFlash(expressions);
            finalApply.OnLateUpdate();
            clock += 1.4f;
            finalApply.OnLateUpdate();
            var idleExpireFlashDone = !expressions.IsFlashing
                && Mathf.Abs(key7.Value - key7Default) < 0.01f;

            expressions.ClearExpression();
            finalApply.OnLateUpdate();
            ResetFlashResidueForTest(expressions);
            ResetIdleMotionForTest(idleMotion);
            idleActions.RequestNextActionForTest();
            InvokePrivate(idleActions, "Update");
            ApplyExpressionInstant(expressions);
            finalApply.OnLateUpdate();
            expressions.Flash("脸红", 4f);
            finalApply.OnLateUpdate();
            settings.autoMode = false;
            InvokePrivate(idleActions, "Update");
            finalApply.OnLateUpdate();
            var idleDisabledFlashKept = expressions.IsFlashing && key7.Value > 0.5f
                && string.IsNullOrEmpty(expressions.SelectedName)
                && !expressions.ControllerEnabled;
            InvokeEndFlash(expressions);
            finalApply.OnLateUpdate();
            clock += 1.4f;
            finalApply.OnLateUpdate();
            var idleDisabledFlashDone = !expressions.IsFlashing
                && Mathf.Abs(key7.Value - key7Default) < 0.01f;
            idleActions.ClearClockForTest();
            settings.idleExpressions.Clear();
            settings.autoMode = false;
            Check(report, "exprResidue.idleFlashKept", "True|True|True|True",
                idleExpireFlashKept + "|" + idleExpireFlashDone + "|"
                + idleDisabledFlashKept + "|" + idleDisabledFlashDone);

            // 6g) ClearAutoExpression(true) 手动早退：清自动计时字段，保留手动（P2-4）
            expressions.ClearExpression();
            finalApply.OnLateUpdate();
            ResetFlashResidueForTest(expressions);
            expressions.PlayFor("前倾", 3f);
            var staleAutoName = GetPrivateField(expressions, "_autoName") as string;
            expressions.AddManual("脸红");
            finalApply.OnLateUpdate();
            expressions.Flash("脸红", 4f);
            finalApply.OnLateUpdate();
            expressions.ClearAutoExpression(true);
            finalApply.OnLateUpdate();
            var autoNameAfter = GetPrivateField(expressions, "_autoName") as string ?? "null";
            var autoUntilRaw = GetPrivateField(expressions, "_autoUntil");
            var autoUntilAfter = autoUntilRaw != null ? System.Convert.ToSingle(autoUntilRaw) : -1f;
            var clearManualHygiene = staleAutoName == "前倾"
                && expressions.IsManualSelected("脸红")
                && key7.Value > 0.5f
                && !expressions.IsFlashing
                && autoNameAfter == string.Empty
                && Mathf.Abs(autoUntilAfter) < 0.0001f;
            var manualCountAfter = expressions.ManualNames.Count;
            expressions.ClearExpression();
            finalApply.OnLateUpdate();
            Check(report, "exprResidue.clearAutoManualHygiene", "True||0.000|1",
                clearManualHygiene + "|" + autoNameAfter + "|" + autoUntilAfter.ToString("F3")
                + "|" + manualCountAfter);

            // 8) 前倾：手动/flash 时 ambient 跳过 LeanInput，关闭后恢复 ambient，不误伤其他参数
            var oldAmount = preview.AmbientAmount;
            preview.AmbientAmount = 0.05f;
            expressions.ClearExpression();
            bridge.ResetToDefault("LeanInput");
            finalApply.OnLateUpdate();
            SetPrivateField(preview, "_swayPhase", 1.2f);
            preview.ApplyAmbientFrame();
            var ambientWrote = Mathf.Abs(lean.Value - lean.DefaultValue) > 0.0001f;

            expressions.AddManual("前倾");
            finalApply.OnLateUpdate();
            var leanManual = lean.Value < lean.DefaultValue - 10f;
            SetPrivateField(preview, "_swayPhase", 1.2f);
            preview.ApplyAmbientFrame();
            var leanManualHeld = Mathf.Abs(lean.Value - (lean.DefaultValue - 30f)) < 2f
                || lean.Value < lean.DefaultValue - 20f;
            var leanControlled = expressions.IsExpressionControlled("LeanInput");

            expressions.RemoveManual("前倾");
            clock += 1.4f;
            finalApply.OnLateUpdate();
            SetPrivateField(preview, "_swayPhase", 1.2f);
            preview.ApplyAmbientFrame();
            var leanResumed = Mathf.Abs(lean.Value - lean.DefaultValue) < 10f
                && !expressions.IsExpressionControlled("LeanInput");

            expressions.ClearExpression();
            finalApply.OnLateUpdate();
            expressions.Flash("前倾", 2f);
            finalApply.OnLateUpdate();
            var leanFlash = lean.Value < lean.DefaultValue - 20f;
            SetPrivateField(preview, "_swayPhase", 1.2f);
            preview.ApplyAmbientFrame();
            var leanFlashHeld = lean.Value < lean.DefaultValue - 20f;
            InvokeEndFlash(expressions);
            finalApply.OnLateUpdate();
            var leanFlashDone = !expressions.IsFlashing && !expressions.IsExpressionControlled("LeanInput");
            preview.AmbientAmount = oldAmount;
            Check(report, "exprResidue.leanAmbient",
                "True|True|True|True|True|True|True|True",
                ambientWrote + "|" + leanManual + "|" + leanManualHeld + "|" + leanControlled
                + "|" + leanResumed + "|" + leanFlash + "|" + leanFlashHeld + "|" + leanFlashDone);

            // 9) 重启等价：手动列表为空、settings 重新加载并重绑内置模型后 key7 静止为 0
            expressions.ClearExpression();
            settings.manualExpressions.Clear();
            settings.idleExpressions.Clear();
            expressions.SetManualExpressions(settings.manualExpressions, false);
            var restartPath = Path.Combine(workDir, "dafeiyu-restart.json");
            SettingsStore.SaveTo(settings, restartPath);
            var loaded = SettingsStore.LoadFrom(restartPath);
            expressions.SetManualExpressions(loaded.manualExpressions, false);
            host.SwitchToBuiltIn();
            bridge = go.GetComponent<ParamBridge>();
            finalApply = go.GetComponent<PetFinalApply>();
            key7 = bridge.Find("key7");
            finalApply.OnLateUpdate();
            var restartClean = key7 != null && !expressions.IsManualSelected("脸红")
                && !expressions.IsFlashing
                && Mathf.Abs(key7.Value - key7.DefaultValue) < 0.01f;
            Check(report, "exprResidue.restartClean", "True", restartClean.ToString());
        }

        private static void ResetIdleMotionForTest(PetIdleMotion idleMotion)
        {
            if (idleMotion == null) return;
            SetPrivateField(idleMotion, "_autoActionActive", false);
            SetPrivateField(idleMotion, "_presetIdleActionActive", false);
            SetPrivateField(idleMotion, "<CurrentAction>k__BackingField", "IDLE");
        }

        private static void ResetFlashResidueForTest(PetExpressions expressions)
        {
            CancelInvokeForTest(expressions);
            SetPrivateField(expressions, "_flashUntil", 0f);
            SetPrivateField(expressions, "_cleanupUntil", 0f);
            var targets = GetPrivateField(expressions, "_flashTargets") as System.Collections.IList;
            if (targets != null) targets.Clear();
            var values = GetPrivateField(expressions, "_flashTargetValues") as System.Collections.IList;
            if (values != null) values.Clear();
            var baselines = GetPrivateField(expressions, "_flashBaselines") as System.Collections.IList;
            if (baselines != null) baselines.Clear();
        }

        private static void CancelInvokeForTest(PetExpressions expressions)
        {
            var method = typeof(PetExpressions).GetMethod("CancelInvoke",
                BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(string) }, null);
            if (method != null) method.Invoke(expressions, new object[] { "EndFlash" });
        }

        /// <summary>测试驱动真实 CubismExpressionController 到满权重，避免依赖帧时间。</summary>
        private static void ApplyExpressionInstant(PetExpressions expressions)
        {
            InvokePrivate(expressions, "LateUpdate");
            var controller = GetPrivateField(expressions, "_controller")
                as Live2D.Cubism.Framework.Expression.CubismExpressionController;
            if (controller == null) return;
            var controllerModel = GetPrivateField(controller, "_model");
            if (controllerModel == null)
            {
                SetPrivateField(controller, "_model", GetPrivateField(expressions, "_model"));
            }
            controller.OnLateUpdate();
            var playing = GetPrivateField(controller, "_playingExpressions") as System.Collections.IList;
            if (playing != null)
            {
                for (var i = 0; i < playing.Count; i++)
                {
                    var item = playing[i];
                    if (item == null) continue;
                    var type = item.GetType();
                    var fade = type.GetField("FadeInTime");
                    if (fade != null) fade.SetValue(item, 0f);
                    var weight = type.GetField("Weight");
                    if (weight != null) weight.SetValue(item, 1f);
                    var end = type.GetField("ExpressionEndTime");
                    if (end != null) end.SetValue(item, 0f);
                    var userTime = type.GetField("ExpressionUserTime");
                    if (userTime != null) userTime.SetValue(item, 0f);
                }
            }

            controller.OnLateUpdate();
        }

        private static void SetPrivateField(object target, string name, object value)
        {
            var field = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            if (field != null) field.SetValue(target, value);
        }

        private static object GetPrivateField(object target, string name)
        {
            var field = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            return field != null ? field.GetValue(target) : null;
        }

        private static void InvokePrivate(object target, string name)
        {
            var method = target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic);
            if (method != null) method.Invoke(target, null);
        }

        private static void InvokeRestoreAfterFlashCleanup(PetExpressions expressions)
        {
            var method = typeof(PetExpressions).GetMethod("RestoreAfterFlashCleanup",
                BindingFlags.Instance | BindingFlags.NonPublic);
            if (method != null) method.Invoke(expressions, null);
        }

        private static void InvokeEndFlash(PetExpressions expressions)
        {
            var method = typeof(PetExpressions).GetMethod("EndFlash",
                BindingFlags.Instance | BindingFlags.NonPublic);
            if (method != null) method.Invoke(expressions, null);
        }

        private static void CheckDefault(FlashReport report, string name, ParamBridge bridge,
            List<string> ids, Dictionary<string, float> defaults)
        {
            var bad = new List<string>();
            foreach (var id in ids)
            {
                var p = bridge.Find(id);
                if (p == null) continue;
                var expected = defaults.TryGetValue(id, out var value) ? value : p.DefaultValue;
                if (Mathf.Abs(p.Value - expected) > 0.0001f)
                {
                    bad.Add(id + "=" + p.Value.ToString("F3") + "!=" + expected.ToString("F3"));
                }
            }

            Check(report, name, "allDefault", bad.Count == 0 ? "allDefault" : string.Join(",", bad));
        }

        private static string ResolvePackage()
        {
            var env = Environment.GetEnvironmentVariable("DESKPET_M4_MODEL");
            if (!string.IsNullOrEmpty(env) && Directory.Exists(env)) return env;
            var weian = "D:/其他Live2D/薇薇安+(3)/薇薇安";
            if (Directory.Exists(weian)) return weian;
            var fixture = Path.GetFullPath(Path.Combine(Application.dataPath, "..",
                "Logs", "ci", "m4-model", "import-m4test"));
            if (Directory.Exists(fixture)) return fixture;
            throw new DirectoryNotFoundException("找不到测试皮套包（DESKPET_M4_MODEL / 薇薇安 / fixture）");
        }

        private static void Check(FlashReport report, string name, string expected, string actual)
        {
            var pass = string.Equals(expected, actual, StringComparison.Ordinal);
            report.cases.Add(new FlashCase { name = name, expected = expected, actual = actual, pass = pass });
            Debug.Log("CI_M4FLASH_CASE " + name + " pass=" + pass
                + " expected=" + expected + " actual=" + actual);
        }

        [Serializable]
        public sealed class FlashCase
        {
            public string name;
            public string expected;
            public string actual;
            public bool pass;
        }

        [Serializable]
        public sealed class FlashReport
        {
            public string startedAt;
            public string finishedAt;
            public string workDir;
            public int passed;
            public int failed;
            public List<FlashCase> cases = new List<FlashCase>();
        }
    }
}
