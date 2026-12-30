using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DeskPet.Story;
using Live2D.Cubism.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace DeskPet.EditorTools
{
    public static partial class StoryV2SelfTest
    {
        private static void RunStoryPresetCases(Report report, ModelHost host, PetExpressions exp,
            string manualName, string storyName)
        {
            if (host == null || exp == null) return;
            var settings = SettingsStore.Current;
            if (settings == null) return;
            var originalPresets = settings.customPresets;
            try
            {
                var modelId = StoryPresetSupport.CurrentModelId(host);
                var model = exp.BoundModel;
                if (model == null) return;
                var bridge = host.GetComponent<ParamBridge>();
                if (bridge == null) return;
                var ids = StoryPresetSupport.ParamIdsFromModel(model);
                var preset = new CustomPreset
                {
                    id = "story-preset-test",
                    name = "脸红预设",
                    modelId = modelId,
                    expressionNames = new List<string> { storyName },
                    motionName = "不存在的动作",
                    duration = 33f,
                    fade = 1.5f,
                    @params = new List<CustomPresetParam>
                    {
                        new CustomPresetParam { id = "ParamEyeLOpen", value = 0.5f },
                        new CustomPresetParam { id = "ParamMouthForm", value = 0.5f },
                        new CustomPresetParam { id = "ParamMouthOpenY", value = 0.5f },
                        new CustomPresetParam { id = "ParamAngleX", value = 5f },
                        new CustomPresetParam { id = "ParamAngleY", value = float.NaN },
                        new CustomPresetParam { id = "NoSuchStoryParam", value = 0.5f }
                    }
                };
                settings.customPresets = new List<CustomPreset> { preset };
                StoryPresetSupport.ResetTestOverrides();
                var manualBefore = exp.ManualNames.ToArray();
                var selectedBefore = exp.SelectedName;
                var controllerIndexBefore = exp.CurrentExpressionIndex;

                var explicitOk = exp.SetStoryExpression("preset:脸红预设")
                    && exp.HasStoryPreset && exp.StoryPresetName == "脸红预设"
                    && exp.StoryExpressionName == string.Empty
                    && exp.ManualNames.SequenceEqual(manualBefore);
                var fallbackOk = exp.SetStoryExpression("脸红预设")
                    && exp.HasStoryPreset && exp.StoryPresetName == "脸红预设"
                    && exp.StoryExpressionName == string.Empty;
                // 普通表情优先于同名预设
                settings.customPresets.Add(new CustomPreset
                {
                    id = "same-name", name = manualName, modelId = modelId,
                    @params = new List<CustomPresetParam> { new CustomPresetParam { id = "ParamAngleX", value = 7f } }
                });
                exp.SetStoryExpression("preset:" + manualName);
                var explicitSameOk = exp.HasStoryPreset && exp.StoryPresetName == manualName
                    && exp.StoryExpressionName == string.Empty;
                exp.SetStoryExpression(manualName);
                var normalPriorityOk = exp.StoryExpressionName == manualName && !exp.HasStoryPreset;

                // 眼睛乘当前值（保留眨眼）、口型保护、其他参数绝对写
                var eye = bridge.Find("ParamEyeLOpen");
                var mouthForm = bridge.Find("ParamMouthForm");
                var mouthOpen = bridge.Find("ParamMouthOpenY");
                var angleX = bridge.Find("ParamAngleX");
                var angleY = bridge.Find("ParamAngleY");
                var applyOk = true;
                string applyDetail = string.Empty;
                if (eye == null || mouthForm == null || mouthOpen == null || angleX == null)
                {
                    applyOk = false;
                    applyDetail = "missingEyeOrMouthOrAngle";
                }
                else
                {
                    exp.SetStoryExpression("preset:脸红预设");
                    bridge.SetRaw(eye, 0.8f);
                    bridge.SetRaw(mouthForm, 0.2f);
                    bridge.SetRaw(mouthOpen, 0.2f);
                    bridge.SetRaw(angleX, 2f);
                    var angleYBefore = angleY != null ? angleY.Value : 0f;
                    if (angleY != null) bridge.SetRaw(angleY, 1.25f);
                    exp.ApplyStoryPresetFrame(true);
                    var mouthSkipOk = Mathf.Abs(mouthForm.Value - 0.2f) < 0.001f
                        && Mathf.Abs(mouthOpen.Value - 0.2f) < 0.001f;
                    var eyeBefore = eye.Value;
                    var eyeRatio = Mathf.Abs(eye.DefaultValue) > 0.0001f ? 0.5f / eye.DefaultValue : 0.5f;
                    var eyeExpected = Mathf.Clamp(0.8f * eyeRatio, eye.MinimumValue, eye.MaximumValue);
                    var eyeMultiplyOk = Mathf.Abs(eyeBefore - eyeExpected) < 0.01f;
                    exp.ApplyStoryPresetFrame(false);
                    var mouthApplied = Mathf.Abs(mouthForm.Value - 0.5f) < 0.001f
                        && Mathf.Abs(mouthOpen.Value - 0.5f) < 0.001f;
                    var angleApplied = Mathf.Abs(angleX.Value - 5f) < 0.001f;
                    var angleYIgnored = angleY == null || Mathf.Abs(angleY.Value - 1.25f) < 0.001f;
                    applyOk = mouthSkipOk && eyeMultiplyOk && mouthApplied && angleApplied && angleYIgnored;
                    applyDetail = "mouthSkip=" + mouthSkipOk + " eye=" + eyeBefore.ToString("F2")
                        + "/" + eyeExpected.ToString("F2") + " mouth=" + mouthApplied
                        + " angle=" + angleApplied + " nanSkip=" + angleYIgnored;
                }
                var noMotionOk = exp.SelectedName == selectedBefore
                    && exp.CurrentExpressionIndex == controllerIndexBefore
                    && !exp.IsFlashing && exp.ManualNames.SequenceEqual(manualBefore);
                var runner = host.GetComponent<PetPresetRunner>();
                if (runner != null) noMotionOk = noMotionOk && !runner.IsActive;

                // 缺失/删除/改名/换模型实时跳过；存在才写
                settings.customPresets = new List<CustomPreset>();
                bridge.SetRaw(angleX, 3f);
                exp.ApplyStoryPresetFrame(false);
                var deletedSkipOk = Mathf.Abs(angleX.Value - 3f) < 0.001f;
                settings.customPresets = new List<CustomPreset> { preset };
                preset.name = "改名了";
                bridge.SetRaw(angleX, 4f);
                exp.ApplyStoryPresetFrame(false);
                var renamedSkipOk = Mathf.Abs(angleX.Value - 4f) < 0.001f;
                preset.name = "脸红预设";
                preset.modelId = "other-model";
                StoryPresetSupport.ModelIdOverrideForTest = () => "new-model";
                preset.modelId = "new-model";
                bridge.SetRaw(angleX, 1f);
                exp.ApplyStoryPresetFrame(false);
                var changedModelOk = Mathf.Abs(angleX.Value - 5f) < 0.001f;
                StoryPresetSupport.ResetTestOverrides();
                preset.modelId = modelId;
                settings.customPresets = new List<CustomPreset> { preset };

                // 缺失显式、选项/结局不解析 preset、清除释放
                var missingOk = !exp.SetStoryExpression("preset:没有这个预设")
                    && !exp.HasStoryPreset && exp.StoryExpressionName == string.Empty;
                exp.SetStoryExpression("preset:脸红预设");
                var flashPresetOk = !exp.FlashStoryExpression("preset:脸红预设", 2.5f) && !exp.IsFlashing;
                var clearOk = exp.SetStoryExpression(string.Empty) && !exp.HasStoryExpression && !exp.HasStoryPreset;
                bridge.SetRaw(angleX, 1.5f);
                exp.ApplyStoryPresetFrame(false);
                var releasedOk = Mathf.Abs(angleX.Value - 1.5f) < 0.001f;

                // 清除/缺失预设释放参数，不留残留；不覆盖其他层已改的值
                var residualOk = false;
                var residualDetail = string.Empty;
                if (eye != null && mouthForm != null && mouthOpen != null && angleX != null)
                {
                    exp.SetStoryExpression("preset:脸红预设");
                    bridge.SetRaw(eye, 0.8f);
                    bridge.SetRaw(mouthForm, 0.2f);
                    bridge.SetRaw(mouthOpen, 0.2f);
                    bridge.SetRaw(angleX, 2f);
                    exp.ApplyStoryPresetFrame(false);
                    var applied = Mathf.Abs(angleX.Value - 5f) < 0.001f
                        && Mathf.Abs(eye.Value - 0.4f) < 0.01f;
                    exp.ClearStoryExpression();
                    var restored = Mathf.Abs(angleX.Value - 2f) < 0.001f
                        && Mathf.Abs(eye.Value - 0.8f) < 0.01f
                        && Mathf.Abs(mouthForm.Value - 0.2f) < 0.001f
                        && Mathf.Abs(mouthOpen.Value - 0.2f) < 0.001f;
                    exp.SetStoryExpression("preset:脸红预设");
                    bridge.SetRaw(angleX, 2.5f);
                    exp.ApplyStoryPresetFrame(false);
                    settings.customPresets = new List<CustomPreset>();
                    exp.ApplyStoryPresetFrame(false);
                    var missingRestored = Mathf.Abs(angleX.Value - 2.5f) < 0.001f;
                    settings.customPresets = new List<CustomPreset> { preset };
                    exp.SetStoryExpression("preset:脸红预设");
                    bridge.SetRaw(angleX, 2.2f);
                    exp.ApplyStoryPresetFrame(false);
                    bridge.SetRaw(angleX, 3.3f);
                    exp.ClearStoryExpression();
                    var noClobber = Mathf.Abs(angleX.Value - 3.3f) < 0.001f;
                    residualOk = applied && restored && missingRestored && noClobber;
                    residualDetail = "applied=" + applied + " restored=" + restored
                        + " missing=" + missingRestored + " noClobber=" + noClobber;
                }
                Check(report, "expr.storyPresetClearNoResidual", residualOk, residualDetail);

                // B2：眨眼层进行中清除预设时不与眨眼抢写眼睛；非眼参数仍恢复
                var blinkGuardOk = false;
                var blinkGuardDetail = string.Empty;
                var blinkGo = new GameObject("StoryPresetBlinkGuardTest");
                try
                {
                    var blink = blinkGo.AddComponent<CubismEyeBlinkController>();
                    if (eye != null && angleX != null)
                    {
                        settings.customPresets = new List<CustomPreset> { preset };
                        bridge.SetRaw(eye, 0.8f);
                        bridge.SetRaw(angleX, 2.2f);
                        exp.SetStoryExpression("preset:脸红预设");
                        for (var frame = 0; frame < 3; frame++)
                        {
                            bridge.SetRaw(eye, 0.8f);
                            exp.ApplyStoryPresetFrame(false);
                        }
                        var applied = Mathf.Abs(eye.Value - 0.4f) < 0.01f
                            && Mathf.Abs(angleX.Value - 5f) < 0.001f;
                        blink.EyeOpening = 0.5f;
                        SetField(exp, "_eyeBlink", blink);
                        exp.ClearStoryExpression();
                        var guarded = Mathf.Abs(eye.Value - 0.4f) < 0.01f
                            && Mathf.Abs(angleX.Value - 2.2f) < 0.001f;
                        blink.EyeOpening = 1f;
                        SetField(exp, "_eyeBlink", null);
                        bridge.SetRaw(eye, 0.8f);
                        exp.SetStoryExpression("preset:脸红预设");
                        exp.ApplyStoryPresetFrame(false);
                        var reapplied = Mathf.Abs(eye.Value - 0.4f) < 0.01f;
                        exp.ClearStoryExpression();
                        var restored = Mathf.Abs(eye.Value - 0.8f) < 0.01f;
                        blinkGuardOk = applied && guarded && reapplied && restored;
                        blinkGuardDetail = "applied=" + applied + " guarded=" + guarded
                            + " reapplied=" + reapplied + " restored=" + restored
                            + " eye=" + eye.Value.ToString("F2");
                    }
                }
                finally
                {
                    SetField(exp, "_eyeBlink", null);
                    UnityEngine.Object.DestroyImmediate(blinkGo);
                }
                Check(report, "expr.storyPresetClearDoesNotFightBlink", blinkGuardOk, blinkGuardDetail);

                // 清除/缺失后 1.2s hold：抵消外部 ParameterStore 回写预设旧值；不覆盖其他层；眨眼/口型保护；新 preset 接管清 hold
                var holdOk = false;
                var holdDetail = string.Empty;
                var holdClock = 100f;
                var holdBlinkGo = new GameObject("StoryPresetHoldBlinkTest");
                try
                {
                    exp.SetClockForTest(() => holdClock);
                    var holdPreset = new CustomPreset
                    {
                        id = "story-preset-hold", name = "HoldMax", modelId = modelId,
                        @params = new List<CustomPresetParam>
                        {
                            new CustomPresetParam { id = "ParamMouthForm", value = 0.9f },
                            new CustomPresetParam { id = "ParamMouthOpenY", value = 0.8f },
                            new CustomPresetParam { id = "ParamEyeLOpen", value = 0.5f },
                            new CustomPresetParam { id = "ParamAngleX", value = 5f }
                        }
                    };
                    var holdEyeOnly = new CustomPreset
                    {
                        id = "story-preset-hold-eye", name = "HoldEye", modelId = modelId,
                        @params = new List<CustomPresetParam>
                        {
                            new CustomPresetParam { id = "ParamEyeLOpen", value = 0.5f }
                        }
                    };
                    settings.customPresets = new List<CustomPreset> { holdPreset, holdEyeOnly };
                    bridge.SetRaw(mouthForm, 0.1f);
                    bridge.SetRaw(mouthOpen, 0.1f);
                    bridge.SetRaw(angleX, 2f);
                    bridge.SetRaw(eye, 0.8f);
                    exp.SetStoryExpression("preset:HoldMax");
                    for (var frame = 0; frame < 3; frame++)
                    {
                        bridge.SetRaw(eye, 0.8f);
                        exp.ApplyStoryPresetFrame(false);
                    }
                    var holdApplied = Mathf.Abs(mouthForm.Value - 0.9f) < 0.001f
                        && Mathf.Abs(mouthOpen.Value - 0.8f) < 0.001f
                        && Mathf.Abs(angleX.Value - 5f) < 0.001f
                        && Mathf.Abs(eye.Value - 0.4f) < 0.01f;
                    exp.ClearStoryExpression();
                    var holdStarted = exp.HasStoryPresetCleanupForTest
                        && Mathf.Abs(mouthForm.Value - 0.1f) < 0.001f
                        && Mathf.Abs(mouthOpen.Value - 0.1f) < 0.001f
                        && Mathf.Abs(angleX.Value - 2f) < 0.001f
                        && Mathf.Abs(eye.Value - 0.8f) < 0.01f;

                    // 模拟外部 CubismParameterStore 下一帧把预设旧值写回
                    bridge.SetRaw(mouthForm, 0.9f);
                    bridge.SetRaw(mouthOpen, 0.8f);
                    bridge.SetRaw(angleX, 5f);
                    bridge.SetRaw(eye, 0.4f);
                    exp.ApplyStoryPresetFrame(false);
                    var holdRollback = Mathf.Abs(mouthForm.Value - 0.1f) < 0.001f
                        && Mathf.Abs(mouthOpen.Value - 0.1f) < 0.001f
                        && Mathf.Abs(angleX.Value - 2f) < 0.001f
                        && Mathf.Abs(eye.Value - 0.8f) < 0.01f;

                    // 其他层改成第三值：hold 不覆盖
                    bridge.SetRaw(angleX, 3.3f);
                    exp.ApplyStoryPresetFrame(false);
                    var holdNoClobber = Mathf.Abs(angleX.Value - 3.3f) < 0.001f;

                    // MouthSync 说话期间：嘴部被保护，其他参数继续 hold
                    bridge.SetRaw(mouthForm, 0.9f);
                    bridge.SetRaw(mouthOpen, 0.8f);
                    bridge.SetRaw(angleX, 5f);
                    exp.ApplyStoryPresetFrame(true);
                    var holdMouthBusy = Mathf.Abs(mouthForm.Value - 0.9f) < 0.001f
                        && Mathf.Abs(mouthOpen.Value - 0.8f) < 0.001f
                        && Mathf.Abs(angleX.Value - 2f) < 0.001f;

                    // 新 preset 接管：清旧 hold，立即生效
                    exp.SetStoryExpression("preset:HoldMax");
                    exp.ApplyStoryPresetFrame(false);
                    exp.SetStoryExpression("preset:HoldEye");
                    var holdClearedOnSwitch = !exp.HasStoryPresetCleanupForTest
                        && Mathf.Abs(angleX.Value - 2f) < 0.001f
                        && Mathf.Abs(eye.Value - 0.8f) < 0.01f;
                    exp.ApplyStoryPresetFrame(false);
                    // HoldEye 只写眼：基线为当前 0.8，乘 0.5 后 0.4；角度保持基线
                    var switchImmediate = Mathf.Abs(angleX.Value - 2f) < 0.001f;
                    var switchEye = Mathf.Abs(eye.Value - 0.4f) < 0.01f;
                    exp.ClearStoryExpression();

                    // 眨眼进行中清除：不抢眼；非眼继续 hold
                    bridge.SetRaw(eye, 0.8f);
                    exp.SetStoryExpression("preset:HoldMax");
                    for (var frame = 0; frame < 3; frame++)
                    {
                        bridge.SetRaw(eye, 0.8f);
                        exp.ApplyStoryPresetFrame(false);
                    }
                    var blink = holdBlinkGo.AddComponent<CubismEyeBlinkController>();
                    blink.EyeOpening = 0.5f;
                    SetField(exp, "_eyeBlink", blink);
                    bridge.SetRaw(angleX, 5f);
                    exp.ClearStoryExpression();
                    bridge.SetRaw(eye, 0.4f);
                    exp.ApplyStoryPresetFrame(false);
                    var blinkGuard = Mathf.Abs(eye.Value - 0.4f) < 0.01f
                        && Mathf.Abs(angleX.Value - 2f) < 0.001f;
                    SetField(exp, "_eyeBlink", null);
                    blink.EyeOpening = 1f;

                    // hold 到期后不再写回
                    holdClock += 1.3f;
                    bridge.SetRaw(mouthForm, 0.9f);
                    exp.ApplyStoryPresetFrame(false);
                    var holdExpired = !exp.HasStoryPresetCleanupForTest
                        && Mathf.Abs(mouthForm.Value - 0.9f) < 0.001f;
                    holdOk = holdApplied && holdStarted && holdRollback && holdNoClobber
                        && holdMouthBusy && holdClearedOnSwitch && switchImmediate && switchEye
                        && blinkGuard && holdExpired;
                    holdDetail = "applied=" + holdApplied + " started=" + holdStarted
                        + " rollback=" + holdRollback + " noClobber=" + holdNoClobber
                        + " mouthBusy=" + holdMouthBusy + " switchClear=" + holdClearedOnSwitch
                        + " switch=" + switchImmediate + "/" + switchEye
                        + " blink=" + blinkGuard + " expired=" + holdExpired;
                    settings.customPresets = new List<CustomPreset> { preset };
                }
                finally
                {
                    SetField(exp, "_eyeBlink", null);
                    UnityEngine.Object.DestroyImmediate(holdBlinkGo);
                    exp.SetClockForTest(null);
                    exp.ClearStoryExpression();
                }
                Check(report, "expr.storyPresetCleanupHold", holdOk, holdDetail);

                // 多帧（≥3 帧）保持预设后清除/切换/缺失/参数集合变化：基线不被预设值覆盖、无残留
                var multiFrameOk = false;
                var multiFrameDetail = string.Empty;
                if (eye != null && mouthForm != null && mouthOpen != null && angleX != null)
                {
                    var maxPreset = new CustomPreset
                    {
                        id = "story-preset-max", name = "嘴型最大", modelId = modelId,
                        expressionNames = new List<string> { storyName }, motionName = "不存在的动作",
                        @params = new List<CustomPresetParam>
                        {
                            new CustomPresetParam { id = "ParamMouthForm", value = 1f },
                            new CustomPresetParam { id = "ParamMouthOpenY", value = 0.8f },
                            new CustomPresetParam { id = "ParamEyeLOpen", value = 0.5f },
                            new CustomPresetParam { id = "ParamAngleX", value = 5f }
                        }
                    };
                    var eyeOnlyPreset = new CustomPreset
                    {
                        id = "story-preset-eye", name = "只眼", modelId = modelId,
                        @params = new List<CustomPresetParam>
                        {
                            new CustomPresetParam { id = "ParamEyeLOpen", value = 0.5f }
                        }
                    };
                    settings.customPresets = new List<CustomPreset> { maxPreset, eyeOnlyPreset };
                    bridge.SetRaw(mouthForm, 0.1f);
                    bridge.SetRaw(mouthOpen, 0.1f);
                    bridge.SetRaw(angleX, 2f);
                    exp.SetStoryExpression("preset:嘴型最大");
                    for (var frame = 0; frame < 3; frame++)
                    {
                        bridge.SetRaw(eye, 0.8f); // 模拟眨眼等层每帧给当前值
                        exp.ApplyStoryPresetFrame(false);
                    }
                    var threeFramesApplied = Mathf.Abs(mouthForm.Value - 1f) < 0.001f
                        && Mathf.Abs(mouthOpen.Value - 0.8f) < 0.001f
                        && Mathf.Abs(angleX.Value - 5f) < 0.001f
                        && Mathf.Abs(eye.Value - 0.4f) < 0.01f;
                    exp.ClearStoryExpression();
                    var threeFramesRestored = Mathf.Abs(mouthForm.Value - 0.1f) < 0.001f
                        && Mathf.Abs(mouthOpen.Value - 0.1f) < 0.001f
                        && Mathf.Abs(angleX.Value - 2f) < 0.001f
                        && Mathf.Abs(eye.Value - 0.8f) < 0.01f;

                    // 多帧后 mouthBusy 开始/结束：按 last 恢复，不被预设值污染；其他层已改则不覆盖
                    bridge.SetRaw(mouthForm, 0.15f);
                    bridge.SetRaw(mouthOpen, 0.12f);
                    exp.SetStoryExpression("preset:嘴型最大");
                    exp.ApplyStoryPresetFrame(false);
                    exp.ApplyStoryPresetFrame(false);
                    exp.ApplyStoryPresetFrame(true);
                    var busyRestored = Mathf.Abs(mouthForm.Value - 0.15f) < 0.001f
                        && Mathf.Abs(mouthOpen.Value - 0.12f) < 0.001f;
                    exp.ApplyStoryPresetFrame(false);
                    exp.ApplyStoryPresetFrame(true);
                    var busyReapply = Mathf.Abs(mouthForm.Value - 0.15f) < 0.001f
                        && Mathf.Abs(mouthOpen.Value - 0.12f) < 0.001f;
                    exp.ClearStoryExpression();
                    bridge.SetRaw(mouthForm, 0.17f);
                    bridge.SetRaw(mouthOpen, 0.13f);
                    exp.SetStoryExpression("preset:嘴型最大");
                    exp.ApplyStoryPresetFrame(false);
                    bridge.SetRaw(mouthForm, 0.37f); // 模拟 MouthSync 已改
                    exp.ApplyStoryPresetFrame(true);
                    var busyNoClobber = Mathf.Abs(mouthForm.Value - 0.37f) < 0.001f;
                    exp.ClearStoryExpression();

                    // 多帧后切换预设、缺失预设、参数集合减少
                    bridge.SetRaw(mouthForm, 0.21f);
                    bridge.SetRaw(mouthOpen, 0.22f);
                    bridge.SetRaw(angleX, 2.2f);
                    bridge.SetRaw(eye, 0.8f);
                    exp.SetStoryExpression("preset:嘴型最大");
                    for (var frame = 0; frame < 3; frame++)
                    {
                        bridge.SetRaw(eye, 0.8f);
                        exp.ApplyStoryPresetFrame(false);
                    }
                    exp.SetStoryExpression("preset:只眼");
                    var switchReleased = Mathf.Abs(mouthForm.Value - 0.21f) < 0.001f
                        && Mathf.Abs(mouthOpen.Value - 0.22f) < 0.001f
                        && Mathf.Abs(angleX.Value - 2.2f) < 0.001f;
                    exp.ApplyStoryPresetFrame(false);
                    var switchApplied = Mathf.Abs(eye.Value - 0.4f) < 0.01f;
                    exp.ClearStoryExpression();
                    var switchRestored = Mathf.Abs(eye.Value - 0.8f) < 0.01f;

                    bridge.SetRaw(angleX, 2.3f);
                    exp.SetStoryExpression("preset:嘴型最大");
                    for (var frame = 0; frame < 3; frame++) exp.ApplyStoryPresetFrame(false);
                    settings.customPresets = new List<CustomPreset> { eyeOnlyPreset };
                    exp.ApplyStoryPresetFrame(false);
                    var missingAfterFrames = Mathf.Abs(angleX.Value - 2.3f) < 0.001f;
                    exp.ClearStoryExpression();

                    settings.customPresets = new List<CustomPreset> { maxPreset };
                    bridge.SetRaw(angleX, 2.4f);
                    exp.SetStoryExpression("preset:嘴型最大");
                    for (var frame = 0; frame < 3; frame++) exp.ApplyStoryPresetFrame(false);
                    maxPreset.@params = new List<CustomPresetParam>
                    {
                        new CustomPresetParam { id = "ParamMouthForm", value = 1f }
                    };
                    exp.ApplyStoryPresetFrame(false);
                    var shrinkReleased = Mathf.Abs(angleX.Value - 2.4f) < 0.001f
                        && Mathf.Abs(mouthForm.Value - 1f) < 0.001f;
                    exp.ClearStoryExpression();
                    settings.customPresets = new List<CustomPreset> { preset };
                    multiFrameOk = threeFramesApplied && threeFramesRestored && busyRestored
                        && busyReapply && busyNoClobber && switchReleased && switchApplied
                        && switchRestored && missingAfterFrames && shrinkReleased;
                    multiFrameDetail = "3f=" + threeFramesApplied + "/" + threeFramesRestored
                        + " busy=" + busyRestored + "/" + busyReapply + "/" + busyNoClobber
                        + " switch=" + switchReleased + "/" + switchApplied + "/" + switchRestored
                        + " missing=" + missingAfterFrames + " shrink=" + shrinkReleased;
                }
                Check(report, "expr.storyPresetMultiFrameBaseline", multiFrameOk, multiFrameDetail);

                // P2-1：BindModel 前先用旧模型/桥恢复基线；换模型后缺失预设静默跳过
                var bindOk = false;
                var bindDetail = string.Empty;
                if (eye != null && mouthForm != null && angleX != null)
                {
                    var oldModel = exp.BoundModel;
                    settings.customPresets = new List<CustomPreset> { preset };
                    bridge.SetRaw(mouthForm, 0.1f);
                    bridge.SetRaw(angleX, 2f);
                    bridge.SetRaw(eye, 0.8f);
                    exp.SetStoryExpression("preset:脸红预设");
                    for (var frame = 0; frame < 3; frame++)
                    {
                        bridge.SetRaw(eye, 0.8f);
                        exp.ApplyStoryPresetFrame(false);
                    }
                    var bindApplied = Mathf.Abs(mouthForm.Value - 0.5f) < 0.001f
                        && Mathf.Abs(angleX.Value - 5f) < 0.001f;
                    exp.BindModel(oldModel);
                    var bindRestored = Mathf.Abs(mouthForm.Value - 0.1f) < 0.001f
                        && Mathf.Abs(angleX.Value - 2f) < 0.001f
                        && Mathf.Abs(eye.Value - 0.8f) < 0.01f
                        && !exp.HasStoryPreset && exp.StoryExpressionRaw == string.Empty;
                    StoryPresetSupport.ModelIdOverrideForTest = () => "new-model-x";
                    var newMissing = !exp.SetStoryExpression("preset:脸红预设")
                        && !exp.HasStoryPreset && !exp.HasStoryExpression;
                    exp.ApplyStoryPresetFrame(false);
                    var newMissingNoEffect = Mathf.Abs(angleX.Value - 2f) < 0.001f;
                    var newPreset = new CustomPreset
                    {
                        id = "story-preset-newmodel", name = "脸红预设", modelId = "new-model-x",
                        @params = new List<CustomPresetParam>
                        {
                            new CustomPresetParam { id = "ParamAngleX", value = 7f }
                        }
                    };
                    settings.customPresets.Add(newPreset);
                    var newHit = exp.SetStoryExpression("preset:脸红预设") && exp.HasStoryPreset;
                    exp.ApplyStoryPresetFrame(false);
                    var newApplied = Mathf.Abs(angleX.Value - 7f) < 0.001f;
                    exp.ClearStoryExpression();
                    StoryPresetSupport.ResetTestOverrides();
                    var newCleared = Mathf.Abs(angleX.Value - 2f) < 0.001f;

                    settings.customPresets = new List<CustomPreset> { preset };
                    bridge.SetRaw(angleX, 2.2f);
                    exp.SetStoryExpression("preset:脸红预设");
                    for (var frame = 0; frame < 3; frame++) exp.ApplyStoryPresetFrame(false);
                    exp.BindModel(null);
                    var bindNullRestored = Mathf.Abs(angleX.Value - 2.2f) < 0.001f
                        && !exp.HasStoryPreset;
                    exp.BindModel(oldModel);
                    settings.customPresets = new List<CustomPreset> { preset };
                    bindOk = bindApplied && bindRestored && newMissing && newMissingNoEffect
                        && newHit && newApplied && newCleared && bindNullRestored;
                    bindDetail = "applied=" + bindApplied + " restored=" + bindRestored
                        + " missing=" + newMissing + "/" + newMissingNoEffect
                        + " newHit=" + newHit + "/" + newApplied + "/" + newCleared
                        + " null=" + bindNullRestored;
                }
                Check(report, "expr.storyPresetBindModelRelease", bindOk, bindDetail);

                // P2-2：同一 raw 下预设缺失/参数清空立即释放，不依赖下一帧
                var sameRawOk = false;
                var sameRawDetail = string.Empty;
                if (eye != null && mouthForm != null && angleX != null)
                {
                    var originalParams = new List<CustomPresetParam>(preset.@params);
                    settings.customPresets = new List<CustomPreset> { preset };
                    bridge.SetRaw(mouthForm, 0.12f);
                    bridge.SetRaw(angleX, 2.1f);
                    bridge.SetRaw(eye, 0.8f);
                    exp.SetStoryExpression("preset:脸红预设");
                    for (var frame = 0; frame < 3; frame++)
                    {
                        bridge.SetRaw(eye, 0.8f);
                        exp.ApplyStoryPresetFrame(false);
                    }
                    settings.customPresets = new List<CustomPreset>();
                    var sameMissingReturn = exp.SetStoryExpression("preset:脸红预设");
                    var sameMissing = !sameMissingReturn && !exp.HasStoryPreset && !exp.HasStoryExpression
                        && exp.StoryExpressionRaw == "preset:脸红预设"
                        && Mathf.Abs(mouthForm.Value - 0.12f) < 0.001f
                        && Mathf.Abs(angleX.Value - 2.1f) < 0.001f;
                    exp.ApplyStoryPresetFrame(false);
                    var sameMissingNoEffect = Mathf.Abs(angleX.Value - 2.1f) < 0.001f;
                    settings.customPresets = new List<CustomPreset> { preset };
                    var reHit = exp.SetStoryExpression("preset:脸红预设") && exp.HasStoryPreset;
                    exp.ApplyStoryPresetFrame(false);
                    var reApplied = Mathf.Abs(mouthForm.Value - 0.5f) < 0.001f;
                    exp.ClearStoryExpression();

                    // 同一 raw 但预设参数集合变空
                    settings.customPresets = new List<CustomPreset> { preset };
                    bridge.SetRaw(mouthForm, 0.2f);
                    exp.SetStoryExpression("preset:脸红预设");
                    for (var frame = 0; frame < 3; frame++) exp.ApplyStoryPresetFrame(false);
                    preset.@params = new List<CustomPresetParam>();
                    var emptyReturn = exp.SetStoryExpression("preset:脸红预设");
                    var emptyReleased = !emptyReturn && !exp.HasStoryPreset
                        && Mathf.Abs(mouthForm.Value - 0.2f) < 0.001f;

                    // 普通同名回退同 raw 缺失
                    var plain = new CustomPreset
                    {
                        id = "story-preset-plain", name = "柔和预设", modelId = modelId,
                        @params = new List<CustomPresetParam>
                        {
                            new CustomPresetParam { id = "ParamMouthForm", value = 0.6f }
                        }
                    };
                    preset.@params = new List<CustomPresetParam>(originalParams);
                    settings.customPresets = new List<CustomPreset> { plain };
                    bridge.SetRaw(mouthForm, 0.15f);
                    var plainSet = exp.SetStoryExpression("柔和预设") && exp.HasStoryPreset;
                    for (var frame = 0; frame < 3; frame++) exp.ApplyStoryPresetFrame(false);
                    settings.customPresets = new List<CustomPreset>();
                    var plainReturn = exp.SetStoryExpression("柔和预设");
                    var plainReleased = !plainReturn && !exp.HasStoryPreset
                        && exp.StoryExpressionRaw == "柔和预设"
                        && Mathf.Abs(mouthForm.Value - 0.15f) < 0.001f;

                    // 其他层已改值不覆盖
                    settings.customPresets = new List<CustomPreset> { preset };
                    bridge.SetRaw(mouthForm, 0.16f);
                    exp.SetStoryExpression("preset:脸红预设");
                    for (var frame = 0; frame < 3; frame++) exp.ApplyStoryPresetFrame(false);
                    bridge.SetRaw(mouthForm, 0.33f);
                    settings.customPresets = new List<CustomPreset>();
                    exp.SetStoryExpression("preset:脸红预设");
                    var noClobber = Mathf.Abs(mouthForm.Value - 0.33f) < 0.001f;

                    // 重新加回同名预设后可再次命中
                    settings.customPresets = new List<CustomPreset> { plain };
                    var plainReHit = exp.SetStoryExpression("柔和预设") && exp.HasStoryPreset;
                    exp.ApplyStoryPresetFrame(false);
                    var plainReApplied = Mathf.Abs(mouthForm.Value - 0.6f) < 0.001f;
                    exp.ClearStoryExpression();
                    preset.@params = new List<CustomPresetParam>(originalParams);
                    settings.customPresets = new List<CustomPreset> { preset };
                    sameRawOk = sameMissing && sameMissingNoEffect && reHit && reApplied
                        && emptyReleased && plainSet && plainReleased && noClobber
                        && plainReHit && plainReApplied;
                    sameRawDetail = "missing=" + sameMissing + "/" + sameMissingNoEffect
                        + " rehit=" + reHit + "/" + reApplied + " empty=" + emptyReleased
                        + " plain=" + plainSet + "/" + plainReleased + " noClobber=" + noClobber
                        + " plainRe=" + plainReHit + "/" + plainReApplied;
                }
                Check(report, "expr.storyPresetSameRawDelayedRelease", sameRawOk, sameRawDetail);

                // DSL/JSON 往返保留 preset 原文、不写参数
                var draft = StoryDraftConverter.NewDraft();
                draft.Title = "预设往返";
                draft.Nodes[0].Pages[0] = "正文";
                draft.Nodes[0].HasExpr = true;
                draft.Nodes[0].Expr = "preset:脸红预设";
                var chapter = StoryDraftConverter.BuildChapter(draft);
                var dsl = StoryDsl.ToDsl(chapter);
                StoryChapter parsed = null;
                string parseErr = string.Empty;
                var dslOk = dsl.Contains("preset:脸红预设") && !dsl.Contains("ParamMouthForm")
                    && StoryDsl.TryParse(dsl, out parsed, out parseErr)
                    && parsed != null && parsed.GetNode("s1").HasExpr
                    && parsed.GetNode("s1").Expr == "preset:脸红预设";
                var json = StoryJson.SerializeChapter(chapter);
                var jsonOk = json.Contains("preset:脸红预设") && !json.Contains("ParamMouthForm")
                    && StoryImportValidator.Audit(json).Status != StoryImportAuditStatus.Invalid;
                var promptWithPresets = StoryTemplates.AiPrompt("脸红", new List<string> { "脸红预设" });
                var promptOk = promptWithPresets.Contains("preset:预设名") && promptWithPresets.Contains("脸红预设")
                    && promptWithPresets.Contains("仅节点级");
                var templateOk = StoryTemplates.Markdown().Contains("preset:预设名")
                    && StoryTemplates.Json().Contains("preset:预设名");

                Check(report, "expr.storyPresetExplicitFallbackPriority",
                    explicitOk && fallbackOk && explicitSameOk && normalPriorityOk && missingOk && flashPresetOk,
                    "explicit=" + explicitOk + " fallback=" + fallbackOk + " explicitSame=" + explicitSameOk
                    + " priority=" + normalPriorityOk + " missing=" + missingOk + " flash=" + flashPresetOk);
                Check(report, "expr.storyPresetApplyEyeMouthAbsolute",
                    applyOk && noMotionOk,
                    applyDetail + " noMotion=" + noMotionOk);
                Check(report, "expr.storyPresetRealtimeLookupAndRelease",
                    deletedSkipOk && renamedSkipOk && changedModelOk && clearOk && releasedOk,
                    "deleted=" + deletedSkipOk + " renamed=" + renamedSkipOk + " model=" + changedModelOk
                    + " clear=" + clearOk + " released=" + releasedOk);
                Check(report, "expr.storyPresetDslJsonPrompt",
                    dslOk && jsonOk && promptOk && templateOk,
                    "dsl=" + dslOk + " json=" + jsonOk + " prompt=" + promptOk + " template=" + templateOk
                    + " dslErr=" + parseErr);
            }
            finally
            {
                StoryPresetSupport.ResetTestOverrides();
                settings.customPresets = originalPresets;
                exp.ClearStoryExpression();
                exp.CancelFlash();
            }
        }

        private static void RunColorPresetUiCases(Report report, string workDir, StoryBook builtin)
        {
            SettingsStore.SetFilePathForTest(Path.Combine(workDir, "color-settings.json"));
            SettingsStore.ResetToDefaults();
            SettingsStore.Save();
            StoryStorage.SetDataRootForTest(Path.Combine(workDir, "color-story"));
            StoryStorage.TestFailStep = null;
            StoryProgressStore.SetFilePathForTest(Path.Combine(workDir, "color-progress.json"));
            StoryProgressStore.Clear();
            StoryImageLibrary.SetRootForTest(Path.Combine(workDir, "color-lib"));
            StoryImageLibrary.ClearCaches();
            StoryJsonPicker.ResetTestHooks();
            StoryBackgroundPicker.ResetTestHooks();
            StoryImagePicker.ResetTestHooks();
            StoryFonts.ClearCacheForTest();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var settings = SettingsStore.Current;
            var originalPresets = settings.customPresets;
            var originalActiveModel = settings.activeModelId;
            settings.activeModelId = "color-test-model";
            settings.customPresets = new List<CustomPreset>
            {
                new CustomPreset { id = "p-good", name = "暖笑", modelId = "color-test-model",
                    @params = new List<CustomPresetParam> { new CustomPresetParam { id = "ParamMouthForm", value = 0.6f } },
                    motionName = "anyMotion", expressionNames = new List<string> { "脸红" } },
                new CustomPreset { id = "p-other", name = "别模型", modelId = "other-model",
                    @params = new List<CustomPresetParam> { new CustomPresetParam { id = "ParamMouthForm", value = 0.5f } } },
                new CustomPreset { id = "p-empty", name = "无参数", modelId = "color-test-model",
                    motionName = "anyMotion", expressionNames = new List<string> { "脸红" },
                    @params = new List<CustomPresetParam>() },
                new CustomPreset { id = "p-badparam", name = "坏参数", modelId = "color-test-model",
                    @params = new List<CustomPresetParam> { new CustomPresetParam { id = "NoSuchParam", value = 0.5f } } }
            };
            StoryPresetSupport.ModelIdOverrideForTest = () => "color-test-model";
            StoryPresetSupport.ParamIdsOverrideForTest = () => new List<string> { "ParamMouthForm", "ParamEyeLOpen", "ParamAngleX" };
            StoryView view = null;
            Text body = null;
            Font font = null;
            try
            {
                var library = StoryLibrary.Build(builtin, new List<UserStory>());
                view = BuildUiView(out body, out font);
                SetField(view, "_library", library);
                SetField(view, "_builtinBook", builtin);
                var evening = library.FindChapter(StoryLibraryConstants.BuiltinId, "evening");
                Invoke(view, "StartChapter", evening, 0, null, false);
                if (view.IsTyping) view.Advance();
                view.OpenWorkbenchForTest();
                view.ClickWorkbenchButtonForTest("WbNodeToggle_0");
                view.ClickWorkbenchButtonForTest("WbNodeExpr_0");
                var count = view.WorkbenchSheetOptionCountForTest;
                var texts = new List<string>();
                for (var i = 0; i < count; i++) texts.Add(view.WorkbenchButtonTextForTest("WbSheetOption_" + i));
                var hasHeader = texts.Any(t => t.Contains("预设") && t.Contains("仅参数"));
                var hasGood = texts.Any(t => t == "预设 · 暖笑");
                var noOther = !texts.Any(t => t.Contains("别模型"));
                var noEmpty = !texts.Any(t => t.Contains("无参数"));
                var noBad = !texts.Any(t => t.Contains("坏参数"));
                var goodIndex = texts.FindIndex(t => t == "预设 · 暖笑");
                view.WorkbenchSheetSelectForTest(goodIndex);
                var selectedPreset = view.WorkbenchDraftForTest.Nodes[0].Expr == "preset:暖笑"
                    && view.WorkbenchButtonTextForTest("WbNodeExpr_0").Contains("预设 · 暖笑")
                    && view.WorkbenchUndoCountForTest > 0;
                view.WorkbenchUndoForTest();
                var undoPreset = view.WorkbenchDraftForTest.Nodes[0].Expr != "preset:暖笑";
                view.WorkbenchRedoForTest();
                var redoPreset = view.WorkbenchDraftForTest.Nodes[0].Expr == "preset:暖笑";
                // 选项/结局不列预设（手写也不解析 preset 已在模型测试覆盖）
                view.ClickWorkbenchButtonForTest("WbChoiceExpr_0_0");
                var choiceTexts = new List<string>();
                for (var i = 0; i < view.WorkbenchSheetOptionCountForTest; i++)
                    choiceTexts.Add(view.WorkbenchButtonTextForTest("WbSheetOption_" + i));
                var choiceNoPreset = !choiceTexts.Any(t => t.Contains("预设"));
                view.ClickWorkbenchButtonForTest("WbSheetClose");
                view.ClickWorkbenchButtonForTest("WbEndingToggle_0");
                view.ClickWorkbenchButtonForTest("WbEndingExpr_0");
                var endingTexts = new List<string>();
                for (var i = 0; i < view.WorkbenchSheetOptionCountForTest; i++)
                    endingTexts.Add(view.WorkbenchButtonTextForTest("WbSheetOption_" + i));
                var endingNoPreset = !endingTexts.Any(t => t.Contains("预设"));
                view.ClickWorkbenchButtonForTest("WbSheetClose");

                // 缺失预设显示（当前）并保留原值；不会静默改数据
                settings.customPresets = new List<CustomPreset>();
                Invoke(view, "RebuildWorkbenchCards", false);
                var missingDisplay = view.WorkbenchButtonTextForTest("WbNodeExpr_0").Contains("（当前）preset:暖笑")
                    && view.WorkbenchDraftForTest.Nodes[0].Expr == "preset:暖笑";
                view.ClickWorkbenchButtonForTest("WbNodeExpr_0");
                var missingItems = new List<string>();
                for (var i = 0; i < view.WorkbenchSheetOptionCountForTest; i++)
                    missingItems.Add(view.WorkbenchButtonTextForTest("WbSheetOption_" + i));
                var missingItemOk = missingItems.Any(t => t == "（当前）preset:暖笑");
                view.ClickWorkbenchButtonForTest("WbSheetClose");
                settings.customPresets = originalPresets;
                Check(report, "workbenchColorPreset.presetDropdownGroupAndMissing",
                    hasHeader && hasGood && noOther && noEmpty && noBad && selectedPreset
                    && undoPreset && redoPreset && choiceNoPreset && endingNoPreset
                    && missingDisplay && missingItemOk,
                    "header=" + hasHeader + " good=" + hasGood + " other=" + noOther
                    + " empty=" + noEmpty + " bad=" + noBad + " selected=" + selectedPreset
                    + " undo=" + undoPreset + " redo=" + redoPreset + " choice=" + choiceNoPreset
                    + " ending=" + endingNoPreset + " missing=" + missingDisplay + "/" + missingItemOk);

                // A: 配色/胶囊/边框（单屏也显示第 1 屏；无 choices 不显示选项区）
                view.WorkbenchNewDraftImmediateForTest();
                view.ClickWorkbenchButtonForTest("WbNodeToggle_0");
                var pageBlock = view.WorkbenchObjectForTest("WbPageBlock_0_0");
                var pagePill = view.WorkbenchObjectForTest("WbPagePill_0_0");
                var pageBar = view.WorkbenchObjectForTest("WbPageBlock_0_0Bar");
                var pageLabel = view.WorkbenchTextForTest("WbPageLabel_0_0");
                var pageInput = view.WorkbenchInputForTest("WbPageInput_0_0");
                var pageQuote = view.WorkbenchButtonForTest("WbQuote_0_0");
                var pageColorOk = pageBlock != null && pagePill != null && pageBar != null
                    && pageLabel != null && pageLabel.text == "第 1 屏"
                    && pageInput != null && pageQuote != null
                    && pageInput.transform.IsChildOf(pageBlock.transform)
                    && pageQuote.transform.IsChildOf(pageBlock.transform);
                var pageBg = pageBlock != null ? pageBlock.GetComponent<Image>().color : Color.clear;
                var pageBarColor = pageBar != null ? pageBar.GetComponent<Image>().color : Color.clear;
                var pagePillColor = pagePill != null ? pagePill.GetComponent<Image>().color : Color.clear;
                var colorOk = Mathf.Abs(pageBg.r - 90f / 255f) < 0.01f
                    && Mathf.Abs(pageBg.g - 160f / 255f) < 0.01f
                    && Mathf.Abs(pageBg.b - 1f) < 0.01f
                    && Mathf.Abs(pageBg.a - 0.055f) < 0.01f
                    && Mathf.Abs(pageBarColor.a - 0.55f) < 0.01f
                    && pagePillColor.a > 0.1f;
                var noChoicesBlock = view.WorkbenchObjectForTest("WbChoicesBlock_0") == null;
                view.ClickWorkbenchButtonForTest("WbAddChoice_0");
                var choicesBlock = view.WorkbenchObjectForTest("WbChoicesBlock_0");
                var choicesBar = view.WorkbenchObjectForTest("WbChoicesBlock_0Bar");
                var choicesPill = view.WorkbenchTextForTest("WbChoicesPillText_0");
                var choicesHint = view.WorkbenchTextForTest("WbChoicesHint_0");
                var choiceCard = view.WorkbenchObjectForTest("WbChoiceCard_0_0");
                var choiceOutline = choiceCard != null ? choiceCard.GetComponent<Outline>() : null;
                var choicesOk = noChoicesBlock && choicesBlock != null && choicesBar != null
                    && choicesPill != null && choicesPill.text == "分支选项"
                    && choicesHint != null && choicesHint.text.Contains("以选项为准")
                    && choiceCard != null && choiceOutline != null;
                var choicesBg = choicesBlock != null ? choicesBlock.GetComponent<Image>().color : Color.clear;
                var choicesBarColor = choicesBar != null ? choicesBar.GetComponent<Image>().color : Color.clear;
                var choicesColorOk = Mathf.Abs(choicesBg.r - 1f) < 0.01f
                    && Mathf.Abs(choicesBg.g - 176f / 255f) < 0.01f
                    && Mathf.Abs(choicesBg.b - 84f / 255f) < 0.01f
                    && Mathf.Abs(choicesBg.a - 0.055f) < 0.01f
                    && Mathf.Abs(choicesBarColor.a - 0.65f) < 0.01f
                    && choiceOutline != null
                    && Mathf.Abs(choiceOutline.effectColor.g - 176f / 255f) < 0.08f;
                Check(report, "workbenchColorPreset.pageChoiceColorsAndPills",
                    pageColorOk && colorOk && choicesOk && choicesColorOk,
                    "page=" + pageColorOk + " color=" + colorOk + " choices=" + choicesOk
                    + " choicesColor=" + choicesColorOk);
            }
            finally
            {
                StoryPresetSupport.ResetTestOverrides();
                settings.customPresets = originalPresets;
                settings.activeModelId = originalActiveModel;
                if (view != null && view.IsWorkbenchOpen)
                {
                    if (view.WorkbenchConfirmOpenForTest) view.WorkbenchConfirmForTest(true);
                    view.RequestCloseWorkbenchForTest();
                    if (view.WorkbenchConfirmOpenForTest) view.WorkbenchConfirmForTest(true);
                }
                StoryImageLibrary.ClearCaches();
            }
        }
    }
}
