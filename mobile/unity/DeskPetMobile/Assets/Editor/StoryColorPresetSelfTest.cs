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
                var flashPresetOk = exp.FlashStoryExpression("preset:脸红预设", 2.5f)
                    && exp.HasStoryFlashPresetForTest && exp.StoryFlashPresetNameForTest == "脸红预设"
                    && !exp.IsFlashing;
                exp.ApplyStoryPresetFrame(false);
                flashPresetOk = flashPresetOk && Mathf.Abs(angleX.Value - 5f) < 0.001f;
                exp.ClearStoryExpression();
                var clearOk = exp.SetStoryExpression(string.Empty) && !exp.HasStoryExpression && !exp.HasStoryPreset
                    && !exp.HasStoryFlashPresetForTest;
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
                    && promptWithPresets.Contains("选项/结局闪一下") && !promptWithPresets.Contains("仅节点级");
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

        private static void RunStoryFlashPresetCases(Report report, ModelHost host, PetExpressions exp,
            string manualName, string storyName)
        {
            if (host == null || exp == null) return;
            var settings = SettingsStore.Current;
            if (settings == null) return;
            var model = exp.BoundModel;
            if (model == null) return;
            var bridge = host.GetComponent<ParamBridge>();
            if (bridge == null) return;
            var eye = bridge.Find("ParamEyeLOpen");
            var mouthForm = bridge.Find("ParamMouthForm");
            var angleX = bridge.Find("ParamAngleX");
            var angleY = bridge.Find("ParamAngleY");
            if (eye == null || mouthForm == null || angleX == null || angleY == null) return;
            var originalPresets = settings.customPresets;
            var clock = 500f;
            try
            {
                var modelId = StoryPresetSupport.CurrentModelId(host);
                StoryPresetSupport.ResetTestOverrides();
                exp.SetClockForTest(() => clock);
                var nodePreset = new CustomPreset
                {
                    id = "flash-node", name = "节点基准", modelId = modelId,
                    @params = new List<CustomPresetParam>
                    {
                        new CustomPresetParam { id = "ParamAngleX", value = 5f },
                        new CustomPresetParam { id = "ParamEyeLOpen", value = 0.5f },
                        new CustomPresetParam { id = "ParamMouthForm", value = 0.4f }
                    }
                };
                var tempPreset = new CustomPreset
                {
                    id = "flash-temp", name = "临时覆盖", modelId = modelId,
                    @params = new List<CustomPresetParam>
                    {
                        new CustomPresetParam { id = "ParamAngleX", value = 2f },
                        new CustomPresetParam { id = "ParamAngleY", value = 8f }
                    }
                };
                var tempPresetB = new CustomPreset
                {
                    id = "flash-temp-b", name = "临时B", modelId = modelId,
                    @params = new List<CustomPresetParam>
                    {
                        new CustomPresetParam { id = "ParamAngleX", value = 3f },
                        new CustomPresetParam { id = "ParamAngleZ", value = 7f }
                    }
                };
                var otherModelPreset = new CustomPreset
                {
                    id = "flash-other", name = "换模型预设", modelId = "other-model",
                    @params = new List<CustomPresetParam> { new CustomPresetParam { id = "ParamAngleX", value = 5f } }
                };
                settings.customPresets = new List<CustomPreset> { nodePreset, tempPreset, tempPresetB, otherModelPreset };

                // 1) 2.5s 闪预设：有效参数/名称/未知跳过/同名回退/普通表情优先
                var tempSetOk = exp.FlashStoryExpression("preset:临时覆盖", 2.5f)
                    && exp.HasStoryFlashPresetForTest && exp.StoryFlashPresetNameForTest == "临时覆盖"
                    && !exp.IsFlashing;
                var unknownFlashOk = !exp.FlashStoryExpression("preset:没有这个预设", 2.5f)
                    && !exp.FlashStoryExpression("完全没有这个表情", 2.5f);
                var fallbackFlashOk = exp.FlashStoryExpression("临时B", 2.5f)
                    && exp.HasStoryFlashPresetForTest && exp.StoryFlashPresetNameForTest == "临时B";
                exp.CancelFlash();
                settings.customPresets = new List<CustomPreset> { nodePreset, tempPreset, tempPresetB, otherModelPreset,
                    new CustomPreset { id = "flash-same-expr", name = storyName, modelId = modelId,
                        @params = new List<CustomPresetParam> { new CustomPresetParam { id = "ParamAngleX", value = 9f } } } };
                var normalPriorityOk = exp.FlashStoryExpression(storyName, 2.5f)
                    && exp.IsFlashing && exp.FlashName == storyName && !exp.HasStoryFlashPresetForTest;
                exp.CancelFlash();
                settings.customPresets = new List<CustomPreset> { nodePreset, tempPreset, tempPresetB, otherModelPreset };
                StoryPresetSupport.ModelIdOverrideForTest = () => "other-model";
                var modelMissingOk = !exp.FlashStoryExpression("preset:临时覆盖", 2.5f) && !exp.HasStoryFlashPresetForTest;
                StoryPresetSupport.ResetTestOverrides();
                Check(report, "expr.storyFlashPresetResolveAndPriority",
                    tempSetOk && unknownFlashOk && fallbackFlashOk && normalPriorityOk && modelMissingOk,
                    "set=" + tempSetOk + " unknown=" + unknownFlashOk + " fallback=" + fallbackFlashOk
                    + " normalPriority=" + normalPriorityOk + " model=" + modelMissingOk);

                // 2) 节点预设 + 临时预设按参数合并：临时覆盖同 id、非重叠保留节点；眼睛只乘一次
                bridge.SetRaw(eye, 0.8f);
                bridge.SetRaw(angleX, 1.5f);
                bridge.SetRaw(angleY, 1.25f);
                bridge.SetRaw(mouthForm, 0.1f);
                exp.SetStoryExpression("preset:节点基准");
                exp.FlashStoryExpression("preset:临时覆盖", 2.5f);
                clock = 501f;
                exp.ApplyStoryPresetFrame(false);
                var mergedOk = Mathf.Abs(angleX.Value - 2f) < 0.001f
                    && Mathf.Abs(angleY.Value - 8f) < 0.001f
                    && Mathf.Abs(mouthForm.Value - 0.4f) < 0.001f
                    && Mathf.Abs(eye.Value - 0.4f) < 0.01f;
                clock = 503.6f;
                bridge.SetRaw(eye, 0.8f);
                exp.ApplyStoryPresetFrame(false);
                var expireToNodeOk = !exp.HasStoryFlashPresetForTest && exp.StoryFlashPresetNameForTest == string.Empty
                    && Mathf.Abs(angleX.Value - 5f) < 0.001f
                    && Mathf.Abs(angleY.Value - 1.25f) < 0.001f
                    && Mathf.Abs(mouthForm.Value - 0.4f) < 0.001f
                    && Mathf.Abs(eye.Value - 0.4f) < 0.01f
                    && exp.HasStoryPresetCleanupForTest;
                exp.ClearStoryExpression();
                exp.CancelFlash();
                Check(report, "expr.storyFlashPresetMergeEyeOnce",
                    mergedOk && expireToNodeOk,
                    "merged=" + mergedOk + " expire=" + expireToNodeOk
                    + " eye=" + eye.Value.ToString("F2") + " mouth=" + mouthForm.Value.ToString("F2")
                    + " ax=" + angleX.Value.ToString("F2") + " ay=" + angleY.Value.ToString("F2"));

                // 3) 同一预设同时节点+临时：眼睛不双乘，到期仍节点值
                bridge.SetRaw(eye, 0.8f);
                bridge.SetRaw(angleX, 1.5f);
                bridge.SetRaw(mouthForm, 0.1f);
                exp.SetStoryExpression("preset:节点基准");
                clock = 510f;
                exp.FlashStoryExpression("preset:节点基准", 2.5f);
                clock = 511f;
                exp.ApplyStoryPresetFrame(false);
                var samePresetOk = Mathf.Abs(eye.Value - 0.4f) < 0.01f
                    && Mathf.Abs(angleX.Value - 5f) < 0.001f
                    && Mathf.Abs(mouthForm.Value - 0.4f) < 0.001f;
                clock = 514f;
                bridge.SetRaw(eye, 0.8f);
                exp.ApplyStoryPresetFrame(false);
                var samePresetExpireOk = !exp.HasStoryFlashPresetForTest
                    && Mathf.Abs(eye.Value - 0.4f) < 0.01f
                    && Mathf.Abs(angleX.Value - 5f) < 0.001f
                    && Mathf.Abs(mouthForm.Value - 0.4f) < 0.001f;
                exp.ClearStoryExpression();
                exp.CancelFlash();
                Check(report, "expr.storyFlashPresetSamePresetEyeOnce",
                    samePresetOk && samePresetExpireOk,
                    "applied=" + samePresetOk + " expire=" + samePresetExpireOk
                    + " eye=" + eye.Value.ToString("F2"));

                // 4) 临时独占参数到期恢复基线 + hold；新闪层覆盖旧闪层（含普通 Flash 互斥）
                bridge.SetRaw(angleX, 1.5f);
                bridge.SetRaw(angleY, 1.25f);
                bridge.SetRaw(eye, 0.8f);
                clock = 520f;
                exp.FlashStoryExpression("preset:临时覆盖", 2.5f);
                clock = 521f;
                exp.ApplyStoryPresetFrame(false);
                var tempOnlyApplied = Mathf.Abs(angleX.Value - 2f) < 0.001f
                    && Mathf.Abs(angleY.Value - 8f) < 0.001f;
                clock = 522f;
                exp.FlashStoryExpression("preset:临时B", 2.5f);
                clock = 523f;
                exp.ApplyStoryPresetFrame(false);
                var newerTempOk = exp.StoryFlashPresetNameForTest == "临时B"
                    && Mathf.Abs(angleX.Value - 3f) < 0.001f
                    && Mathf.Abs(angleY.Value - 1.25f) < 0.001f;
                clock = 526f;
                exp.ApplyStoryPresetFrame(false);
                var tempExpireHoldOk = !exp.HasStoryFlashPresetForTest
                    && Mathf.Abs(angleX.Value - 1.5f) < 0.001f
                    && exp.HasStoryPresetCleanupForTest;
                // normal Flash 清临时预设；临时预设启动清普通 Flash
                clock = 530f;
                exp.FlashStoryExpression("preset:临时覆盖", 2.5f);
                clock = 531f;
                exp.ApplyStoryPresetFrame(false);
                var normalClearsTempOk = exp.FlashStoryExpression(storyName, 2.5f)
                    && !exp.HasStoryFlashPresetForTest && exp.IsFlashing && exp.FlashName == storyName;
                exp.CancelFlash();
                var tempClearsNormalOk = exp.FlashStoryExpression(storyName, 2.5f)
                    && exp.FlashStoryExpression("preset:临时覆盖", 2.5f)
                    && !exp.IsFlashing && exp.HasStoryFlashPresetForTest;
                exp.CancelFlash();
                Check(report, "expr.storyFlashPresetCoverExpireNormalFlash",
                    tempOnlyApplied && newerTempOk && tempExpireHoldOk && normalClearsTempOk && tempClearsNormalOk,
                    "applied=" + tempOnlyApplied + " newer=" + newerTempOk + " expire=" + tempExpireHoldOk
                    + " normal=" + normalClearsTempOk + " temp=" + tempClearsNormalOk);

                // 5) 清理路径：Clear/Cancel 保留释放后的 1.2s hold；缺省删除实时跳过；BindModel 无残留、无 hold
                bridge.SetRaw(angleX, 1.5f);
                bridge.SetRaw(angleY, 1.25f);
                clock = 540f;
                exp.FlashStoryExpression("preset:临时覆盖", 2.5f);
                clock = 541f;
                exp.ApplyStoryPresetFrame(false);
                exp.ClearStoryExpression();
                var clearTempOk = !exp.HasStoryFlashPresetForTest && exp.StoryFlashPresetNameForTest == string.Empty;
                exp.CancelFlash();
                var cancelHoldOk = !exp.HasStoryFlashPresetForTest && exp.HasStoryPresetCleanupForTest
                    && Mathf.Abs(angleX.Value - 1.5f) < 0.001f
                    && Mathf.Abs(angleY.Value - 1.25f) < 0.001f;
                clock = 542f;
                exp.FlashStoryExpression("preset:临时覆盖", 2.5f);
                clock = 543f;
                exp.ApplyStoryPresetFrame(false);
                exp.CancelFlash();
                var cancelRestoreOk = !exp.HasStoryFlashPresetForTest && exp.HasStoryPresetCleanupForTest
                    && Mathf.Abs(angleX.Value - 1.5f) < 0.001f
                    && Mathf.Abs(angleY.Value - 1.25f) < 0.001f;
                clock = 544f;
                exp.FlashStoryExpression("preset:临时覆盖", 2.5f);
                clock = 545f;
                exp.ApplyStoryPresetFrame(false);
                settings.customPresets = new List<CustomPreset> { nodePreset };
                clock = 546f;
                exp.ApplyStoryPresetFrame(false);
                var deletedSkipOk = !exp.HasStoryFlashPresetForTest
                    && Mathf.Abs(angleX.Value - 1.5f) < 0.001f;
                settings.customPresets = new List<CustomPreset> { nodePreset, tempPreset };
                clock = 547f;
                exp.FlashStoryExpression("preset:临时覆盖", 2.5f);
                clock = 548f;
                exp.ApplyStoryPresetFrame(false);
                var oldModel = exp.BoundModel;
                exp.BindModel(oldModel);
                var bindTempClean = !exp.HasStoryFlashPresetForTest && exp.StoryFlashPresetNameForTest == string.Empty;
                var bindFieldClean = HasFieldClean(exp);
                var bindCleanOk = bindTempClean && bindFieldClean;
                Check(report, "expr.storyFlashPresetCleanupAndBind",
                    clearTempOk && cancelHoldOk && cancelRestoreOk && deletedSkipOk && bindCleanOk,
                    "clear=" + clearTempOk + " cancelHold=" + cancelHoldOk + " restore=" + cancelRestoreOk
                    + " deleted=" + deletedSkipOk + " bind=" + bindTempClean + "/" + bindFieldClean
                    + " name=[" + exp.StoryPresetName + "] hold=" + exp.HasStoryPresetCleanupForTest);

                // StoryView 清理入口：换章/重玩/进入走 Prepare，退出/返回主界面/销毁走 Leave；均无临时预设/hold 残留
                var view = BuildUiView(out _, out _);
                try
                {
                    SetField(view, "_modelHost", host);
                    clock = 550f;
                    exp.FlashStoryExpression("preset:临时覆盖", 2.5f);
                    clock = 551f;
                    exp.ApplyStoryPresetFrame(false);
                    Invoke(view, "PrepareStoryExpressions");
                    var prepareClean = !exp.HasStoryFlashPresetForTest && HasPresetWritesClean(exp)
                        && exp.HasStoryPresetCleanupForTest;
                    clock = 552f;
                    exp.FlashStoryExpression("preset:临时覆盖", 2.5f);
                    clock = 553f;
                    exp.ApplyStoryPresetFrame(false);
                    Invoke(view, "LeaveStoryExpressions");
                    var leaveClean = !exp.HasStoryFlashPresetForTest && HasPresetWritesClean(exp)
                        && exp.HasStoryPresetCleanupForTest;
                    clock = 554f;
                    exp.FlashStoryExpression("preset:临时覆盖", 2.5f);
                    clock = 555f;
                    exp.ApplyStoryPresetFrame(false);
                    SetField(view, "_theaterMode", false);
                    Invoke(view, "OnDestroy");
                    var destroyClean = !exp.HasStoryFlashPresetForTest && HasPresetWritesClean(exp)
                        && exp.HasStoryPresetCleanupForTest;
                    clock = 557f;
                    exp.ApplyStoryPresetFrame(false);
                    var destroyHoldExpired = !exp.HasStoryPresetCleanupForTest && HasPresetWritesClean(exp);
                    UnityEngine.Object.DestroyImmediate(view.gameObject);
                    view = null;
                    Check(report, "expr.storyFlashPresetViewCleanup",
                        prepareClean && leaveClean && destroyClean && destroyHoldExpired,
                        "prepare=" + prepareClean + " leave=" + leaveClean + " destroy=" + destroyClean
                        + " expired=" + destroyHoldExpired);
                }
                finally
                {
                    if (view != null) UnityEngine.Object.DestroyImmediate(view.gameObject);
                }
            }
            finally
            {
                StoryPresetSupport.ResetTestOverrides();
                exp.SetClockForTest(null);
                settings.customPresets = originalPresets;
                exp.ClearStoryExpression();
                exp.CancelFlash();
            }
        }

        private static bool HasPresetWritesClean(PetExpressions exp)
        {
            if (exp == null || exp.HasStoryFlashPresetForTest || exp.IsFlashing) return false;
            if (exp.StoryPresetName != string.Empty) return false;
            var writes = typeof(PetExpressions).GetField("_storyPresetWrites",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(exp) as System.Collections.IDictionary;
            return writes == null || writes.Count == 0;
        }

        private static bool HasFieldClean(PetExpressions exp)
        {
            if (exp == null) return false;
            var writes = typeof(PetExpressions).GetField("_storyPresetWrites",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(exp) as System.Collections.IDictionary;
            var cleanup = typeof(PetExpressions).GetField("_storyPresetCleanup",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(exp) as System.Collections.IDictionary;
            var ok = (writes == null || writes.Count == 0)
                && (cleanup == null || cleanup.Count == 0)
                && !exp.HasStoryPresetCleanupForTest
                && exp.StoryPresetName == string.Empty;
            if (!ok)
            {
                Debug.Log("CI_FLASH_TEST_BIND writes=" + (writes != null ? writes.Count : -1)
                    + " cleanup=" + (cleanup != null ? cleanup.Count : -1)
                    + " holds=" + exp.HasStoryPresetCleanupForTest
                    + " name=[" + exp.StoryPresetName + "]");
            }
            return ok;
        }

        private static void RunStoryFlashPresetSharedParamCases(Report report, ModelHost host, PetExpressions exp,
            string storyName)
        {
            if (host == null || exp == null || string.IsNullOrEmpty(storyName)) return;
            var settings = SettingsStore.Current;
            if (settings == null) return;
            var bridge = host.GetComponent<ParamBridge>();
            if (bridge == null || exp.BoundModel == null) return;
            var angleX = bridge.Find("ParamAngleX");
            var angleY = bridge.Find("ParamAngleY");
            var eye = bridge.Find("ParamEyeLOpen");
            if (angleX == null || angleY == null || eye == null) return;
            var originalPresets = settings.customPresets;
            var clock = 900f;
            try
            {
                // 用测试钩子让节点普通表情同时使用预设允许参数：角度 Add + 眼睛 Multiply。
                var syntheticOk = exp.SetExpressionParamsForTest(storyName,
                    new[] { "ParamAngleX", "ParamEyeLOpen" },
                    new[] { 5f, 0.5f },
                    new[] { CubismParameterBlendMode.Additive, CubismParameterBlendMode.Multiply });
                if (!syntheticOk)
                {
                    Check(report, "expr.storyFlashPresetSharedParamRestore", false, "synthetic expr failed");
                    return;
                }
                exp.SetClockForTest(() => clock);
                exp.ClearStoryExpression();
                exp.CancelFlash();
                exp.ApplyStoryPresetFrame(false);
                bridge.SetRaw(angleX, 1.5f);
                bridge.SetRaw(angleY, 1.25f);
                bridge.SetRaw(eye, 0.8f);
                exp.SetStoryExpression(storyName);
                var nodeAngle = angleX.Value;
                var nodeEye = eye.Value;
                var ratio = Mathf.Abs(eye.DefaultValue) > 0.0001f ? 0.2f / eye.DefaultValue : 0.2f;
                var tempEye = Mathf.Clamp(0.8f * ratio, eye.MinimumValue, eye.MaximumValue);
                var sharedPreset = new CustomPreset
                {
                    id = "flash-shared", name = "共享临时", modelId = StoryPresetSupport.CurrentModelId(host),
                    @params = new List<CustomPresetParam>
                    {
                        new CustomPresetParam { id = "ParamAngleX", value = 2f },
                        new CustomPresetParam { id = "ParamAngleY", value = 8f },
                        new CustomPresetParam { id = "ParamEyeLOpen", value = 0.2f }
                    }
                };
                settings.customPresets = new List<CustomPreset> { sharedPreset };
                clock = 901f;
                exp.FlashStoryExpression("preset:共享临时", 2.5f);
                clock = 902f;
                exp.ApplyStoryPresetFrame(false);
                var duringOk = exp.HasStoryFlashPresetForTest
                    && Mathf.Abs(angleX.Value - 2f) < 0.001f
                    && Mathf.Abs(angleY.Value - 8f) < 0.001f
                    && Mathf.Abs(eye.Value - tempEye) < 0.01f;
                clock = 905f;
                exp.ApplyStoryPresetFrame(false);
                var expireRestoreOk = !exp.HasStoryFlashPresetForTest
                    && Mathf.Abs(angleX.Value - nodeAngle) < 0.02f
                    && Mathf.Abs(eye.Value - nodeEye) < 0.02f
                    && Mathf.Abs(angleY.Value - 1.25f) < 0.001f
                    && exp.CompositeAppliedNamesForTest == storyName;
                exp.ClearStoryExpression(false);
                exp.ApplyStoryPresetFrame(false);
                var expireClearOk = Mathf.Abs(angleX.Value - 1.5f) < 0.02f
                    && Mathf.Abs(eye.Value - 0.8f) < 0.02f
                    && Mathf.Abs(angleY.Value - 1.25f) < 0.001f;

                // 取消路径：共享参数也必须先释放临时预设再重套节点普通表情
                bridge.SetRaw(angleX, 1.5f);
                bridge.SetRaw(angleY, 1.25f);
                bridge.SetRaw(eye, 0.8f);
                exp.SetStoryExpression(storyName);
                var nodeAngle2 = angleX.Value;
                var nodeEye2 = eye.Value;
                clock = 910f;
                exp.FlashStoryExpression("preset:共享临时", 2.5f);
                clock = 911f;
                exp.ApplyStoryPresetFrame(false);
                exp.CancelFlash();
                var cancelRestoreOk = !exp.HasStoryFlashPresetForTest
                    && Mathf.Abs(angleX.Value - nodeAngle2) < 0.02f
                    && Mathf.Abs(eye.Value - nodeEye2) < 0.02f
                    && Mathf.Abs(angleY.Value - 1.25f) < 0.001f
                    && exp.CompositeAppliedNamesForTest == storyName;
                exp.ClearStoryExpression(false);
                exp.ApplyStoryPresetFrame(false);
                var cancelClearOk = Mathf.Abs(angleX.Value - 1.5f) < 0.02f
                    && Mathf.Abs(eye.Value - 0.8f) < 0.02f
                    && Mathf.Abs(angleY.Value - 1.25f) < 0.001f;

                // 预设缺失路径：同样先释放再重套节点普通表情
                bridge.SetRaw(angleX, 1.5f);
                bridge.SetRaw(angleY, 1.25f);
                bridge.SetRaw(eye, 0.8f);
                exp.SetStoryExpression(storyName);
                var nodeAngle3 = angleX.Value;
                var nodeEye3 = eye.Value;
                clock = 920f;
                exp.FlashStoryExpression("preset:共享临时", 2.5f);
                clock = 921f;
                exp.ApplyStoryPresetFrame(false);
                settings.customPresets = new List<CustomPreset>();
                clock = 922f;
                exp.ApplyStoryPresetFrame(false);
                var missingRestoreOk = !exp.HasStoryFlashPresetForTest
                    && Mathf.Abs(angleX.Value - nodeAngle3) < 0.02f
                    && Mathf.Abs(eye.Value - nodeEye3) < 0.02f
                    && exp.CompositeAppliedNamesForTest == storyName;
                exp.ClearStoryExpression(false);
                exp.ApplyStoryPresetFrame(false);
                var missingClearOk = Mathf.Abs(angleX.Value - 1.5f) < 0.02f
                    && Mathf.Abs(eye.Value - 0.8f) < 0.02f
                    && Mathf.Abs(angleY.Value - 1.25f) < 0.001f;

                // 新普通 Flash/水印分支清临时预设时，同样先释放临时预设基线再重套节点普通表情
                settings.customPresets = new List<CustomPreset> { sharedPreset };
                bridge.SetRaw(angleX, 1.5f);
                bridge.SetRaw(angleY, 1.25f);
                bridge.SetRaw(eye, 0.8f);
                exp.SetStoryExpression(storyName);
                var nodeAngleN = angleX.Value;
                var nodeEyeN = eye.Value;
                clock = 930f;
                exp.FlashStoryExpression("preset:共享临时", 2.5f);
                clock = 931f;
                exp.ApplyStoryPresetFrame(false);
                // 此时临时预设仍有效；新普通闪(同节点表情名)调用 ClearStoryFlashPresetBeforeFlash
                var normalClearsTempOk = exp.FlashStoryExpression(storyName, 2.5f)
                    && !exp.HasStoryFlashPresetForTest && exp.IsFlashing;
                exp.CancelFlash();
                var normalRestoreOk = !exp.IsFlashing
                    && Mathf.Abs(angleX.Value - nodeAngleN) < 0.02f
                    && Mathf.Abs(eye.Value - nodeEyeN) < 0.02f
                    && Mathf.Abs(angleY.Value - 1.25f) < 0.001f
                    && exp.CompositeAppliedNamesForTest == storyName;
                exp.ClearStoryExpression(false);
                exp.ApplyStoryPresetFrame(false);
                var normalClearOk = Mathf.Abs(angleX.Value - 1.5f) < 0.02f
                    && Mathf.Abs(eye.Value - 0.8f) < 0.02f
                    && Mathf.Abs(angleY.Value - 1.25f) < 0.001f;

                // busy 帧释放共享参数：眨眼驱动眼开时先建 hold；Refresh 捕获节点普通表情基线必须参考 hold.Baseline
                var blinkGo = new GameObject("shared-blink");
                var blink = blinkGo.AddComponent<CubismEyeBlinkController>();
                blink.EyeOpening = 0.5f;
                SetField(exp, "_eyeBlink", blink);
                var busyRestoreOk = false;
                var busyClearOk = false;
                try
                {
                    settings.customPresets = new List<CustomPreset> { sharedPreset };
                    bridge.SetRaw(angleX, 1.5f);
                    bridge.SetRaw(angleY, 1.25f);
                    bridge.SetRaw(eye, 0.8f);
                    exp.SetStoryExpression(storyName);
                    var nodeAngleB = angleX.Value;
                    var nodeEyeB = eye.Value;
                    clock = 940f;
                    exp.FlashStoryExpression("preset:共享临时", 2.5f);
                    clock = 941f;
                    exp.ApplyStoryPresetFrame(false);
                    clock = 945f;
                    exp.ApplyStoryPresetFrame(false);
                    busyRestoreOk = !exp.HasStoryFlashPresetForTest
                        && Mathf.Abs(angleX.Value - nodeAngleB) < 0.02f
                        && Mathf.Abs(eye.Value - nodeEyeB) < 0.02f
                        && exp.CompositeAppliedNamesForTest == storyName;
                    SetField(exp, "_eyeBlink", null);
                    exp.ClearStoryExpression(false);
                    exp.ApplyStoryPresetFrame(false);
                    busyClearOk = Mathf.Abs(angleX.Value - 1.5f) < 0.02f
                        && Mathf.Abs(eye.Value - 0.8f) < 0.02f
                        && Mathf.Abs(angleY.Value - 1.25f) < 0.001f;
                }
                finally
                {
                    SetField(exp, "_eyeBlink", null);
                    UnityEngine.Object.DestroyImmediate(blinkGo);
                }
                // 节点预设 + 临时预设共享眼/口参数，临时预设恰在眨眼/口型 busy 帧释放
                var mouthForm = bridge.Find("ParamMouthForm");
                var nodeShared = new CustomPreset
                {
                    id = "node-shared", name = "节点共享", modelId = StoryPresetSupport.CurrentModelId(host),
                    @params = new List<CustomPresetParam>
                    {
                        new CustomPresetParam { id = "ParamEyeLOpen", value = 0.5f },
                        new CustomPresetParam { id = "ParamMouthForm", value = 0.4f }
                    }
                };
                var tempShared = new CustomPreset
                {
                    id = "temp-shared", name = "共享口眼", modelId = StoryPresetSupport.CurrentModelId(host),
                    @params = new List<CustomPresetParam>
                    {
                        new CustomPresetParam { id = "ParamEyeLOpen", value = 0.2f },
                        new CustomPresetParam { id = "ParamMouthForm", value = 0.2f },
                        new CustomPresetParam { id = "ParamAngleX", value = 2.5f }
                    }
                };
                var nodePresetBusyOk = false;
                if (mouthForm != null)
                {
                    settings.customPresets = new List<CustomPreset> { nodeShared, tempShared };
                    bridge.SetRaw(eye, 0.8f);
                    bridge.SetRaw(mouthForm, 0.1f);
                    exp.SetStoryExpression("preset:节点共享");
                    for (var frame = 0; frame < 2; frame++)
                    {
                        bridge.SetRaw(eye, 0.8f);
                        exp.ApplyStoryPresetFrame(false);
                    }
                    var nodeApplied = Mathf.Abs(eye.Value - 0.4f) < 0.01f
                        && Mathf.Abs(mouthForm.Value - 0.4f) < 0.001f;
                    clock = 950f;
                    exp.FlashStoryExpression("preset:共享口眼", 2.5f);
                    clock = 951f;
                    bridge.SetRaw(eye, 0.8f);
                    exp.ApplyStoryPresetFrame(false);
                    var tempEyeNode = Mathf.Clamp(0.8f * 0.2f, eye.MinimumValue, eye.MaximumValue);
                    var tempApplied = Mathf.Abs(eye.Value - tempEyeNode) < 0.01f
                        && Mathf.Abs(mouthForm.Value - 0.2f) < 0.001f
                        && Mathf.Abs(angleX.Value - 2.5f) < 0.001f;
                    var blink2Go = new GameObject("shared-node-blink");
                    var blink2 = blink2Go.AddComponent<CubismEyeBlinkController>();
                    blink2.EyeOpening = 0.5f;
                    SetField(exp, "_eyeBlink", blink2);
                    try
                    {
                        clock = 955f;
                        bridge.SetRaw(eye, tempEyeNode);
                        exp.ApplyStoryPresetFrame(true);
                    }
                    finally
                    {
                        SetField(exp, "_eyeBlink", null);
                        UnityEngine.Object.DestroyImmediate(blink2Go);
                    }
                    var busyNode = !exp.HasStoryFlashPresetForTest
                        && Mathf.Abs(eye.Value - 0.4f) < 0.01f
                        && exp.HasStoryPresetCleanupForTest;
                    bridge.SetRaw(eye, 0.8f);
                    exp.ApplyStoryPresetFrame(false);
                    var busyNodeLater = Mathf.Abs(eye.Value - 0.4f) < 0.01f
                        && Mathf.Abs(mouthForm.Value - 0.4f) < 0.001f;
                    exp.ClearStoryExpression();
                    exp.ApplyStoryPresetFrame(false);
                    var busyNodeClear = Mathf.Abs(eye.Value - 0.8f) < 0.02f
                        && Mathf.Abs(mouthForm.Value - 0.1f) < 0.001f;
                    nodePresetBusyOk = nodeApplied && tempApplied && busyNode && busyNodeLater && busyNodeClear;
                }
                Check(report, "expr.storyFlashPresetSharedParamRestore",
                    duringOk && expireRestoreOk && expireClearOk && cancelRestoreOk && cancelClearOk
                    && missingRestoreOk && missingClearOk
                    && normalClearsTempOk && normalRestoreOk && normalClearOk
                    && busyRestoreOk && busyClearOk && nodePresetBusyOk,
                    "node=" + nodeAngle.ToString("F2") + "/" + nodeEye.ToString("F2")
                    + " tempEye=" + tempEye.ToString("F2") + " during=" + duringOk
                    + " expire=" + expireRestoreOk + "/" + expireClearOk
                    + " cancel=" + cancelRestoreOk + "/" + cancelClearOk
                    + " missing=" + missingRestoreOk + "/" + missingClearOk
                    + " normal=" + normalClearsTempOk + "/" + normalRestoreOk + "/" + normalClearOk
                    + " busy=" + busyRestoreOk + "/" + busyClearOk + " nodePresetBusy=" + nodePresetBusyOk);
            }
            finally
            {
                exp.ResetExpressionCacheForTest(storyName);
                exp.SetClockForTest(null);
                settings.customPresets = originalPresets;
                exp.ClearStoryExpression();
                exp.CancelFlash();
            }
        }

        private static void RunStoryFlashPresetCancelHoldCases(Report report, ModelHost host, PetExpressions exp)
        {
            if (host == null || exp == null) return;
            var settings = SettingsStore.Current;
            if (settings == null) return;
            var bridge = host.GetComponent<ParamBridge>();
            if (bridge == null || exp.BoundModel == null) return;
            var angleX = bridge.Find("ParamAngleX");
            var angleY = bridge.Find("ParamAngleY");
            if (angleX == null || angleY == null) return;
            var originalPresets = settings.customPresets;
            var clock = 800f;
            try
            {
                settings.customPresets = new List<CustomPreset>
                {
                    new CustomPreset
                    {
                        id = "flash-hold", name = "HoldCancel", modelId = StoryPresetSupport.CurrentModelId(host),
                        @params = new List<CustomPresetParam>
                        {
                            new CustomPresetParam { id = "ParamAngleX", value = 2f },
                            new CustomPresetParam { id = "ParamAngleY", value = 8f }
                        }
                    }
                };
                exp.SetClockForTest(() => clock);
                exp.ClearStoryExpression();
                exp.CancelFlash();
                bridge.SetRaw(angleX, 1.5f);
                bridge.SetRaw(angleY, 1.25f);
                clock = 801f;
                exp.FlashStoryExpression("preset:HoldCancel", 2.5f);
                clock = 802f;
                exp.ApplyStoryPresetFrame(false);
                exp.CancelFlash();
                var cancelHoldStarted = exp.HasStoryPresetCleanupForTest
                    && Mathf.Abs(angleX.Value - 1.5f) < 0.001f
                    && Mathf.Abs(angleY.Value - 1.25f) < 0.001f;
                bridge.SetRaw(angleX, 2f);
                bridge.SetRaw(angleY, 8f);
                exp.ApplyStoryPresetFrame(false);
                var cancelRollbackOk = Mathf.Abs(angleX.Value - 1.5f) < 0.001f
                    && Mathf.Abs(angleY.Value - 1.25f) < 0.001f
                    && exp.HasStoryPresetCleanupForTest;
                bridge.SetRaw(angleX, 3.3f);
                exp.ApplyStoryPresetFrame(false);
                var cancelNoClobberOk = Mathf.Abs(angleX.Value - 3.3f) < 0.001f;
                clock = 803.4f;
                bridge.SetRaw(angleX, 2f);
                bridge.SetRaw(angleY, 8f);
                exp.ApplyStoryPresetFrame(false);
                var cancelHoldExpiredOk = !exp.HasStoryPresetCleanupForTest
                    && Mathf.Abs(angleX.Value - 2f) < 0.001f
                    && Mathf.Abs(angleY.Value - 8f) < 0.001f;

                // 退出/换章（ClearStoryExpression + CancelFlash）：保留 hold 直到到期
                bridge.SetRaw(angleX, 1.5f);
                bridge.SetRaw(angleY, 1.25f);
                clock = 810f;
                exp.FlashStoryExpression("preset:HoldCancel", 2.5f);
                clock = 811f;
                exp.ApplyStoryPresetFrame(false);
                exp.ClearStoryExpression();
                exp.CancelFlash();
                var exitHoldStarted = exp.HasStoryPresetCleanupForTest
                    && Mathf.Abs(angleX.Value - 1.5f) < 0.001f
                    && Mathf.Abs(angleY.Value - 1.25f) < 0.001f;
                bridge.SetRaw(angleX, 2f);
                bridge.SetRaw(angleY, 8f);
                exp.ApplyStoryPresetFrame(false);
                var exitRollbackOk = Mathf.Abs(angleX.Value - 1.5f) < 0.001f
                    && Mathf.Abs(angleY.Value - 1.25f) < 0.001f;
                clock = 812.4f;
                bridge.SetRaw(angleX, 2f);
                exp.ApplyStoryPresetFrame(false);
                var exitExpiredOk = !exp.HasStoryPresetCleanupForTest
                    && Mathf.Abs(angleX.Value - 2f) < 0.001f;
                Check(report, "expr.storyFlashPresetCancelHold",
                    cancelHoldStarted && cancelRollbackOk && cancelNoClobberOk && cancelHoldExpiredOk
                    && exitHoldStarted && exitRollbackOk && exitExpiredOk,
                    "cancel=" + cancelHoldStarted + "/" + cancelRollbackOk + "/" + cancelNoClobberOk
                    + "/" + cancelHoldExpiredOk + " exit=" + exitHoldStarted + "/" + exitRollbackOk
                    + "/" + exitExpiredOk);
            }
            finally
            {
                exp.SetClockForTest(null);
                settings.customPresets = originalPresets;
                exp.ClearStoryExpression();
                exp.CancelFlash();
            }
        }

        private static void RunStoryFlashPresetTransitionCases(Report report, ModelHost host, PetExpressions exp,
            string storyName)
        {
            if (host == null || exp == null || string.IsNullOrEmpty(storyName)) return;
            var settings = SettingsStore.Current;
            if (settings == null) return;
            var bridge = host.GetComponent<ParamBridge>();
            if (bridge == null || exp.BoundModel == null) return;
            var eye = bridge.Find("ParamEyeLOpen");
            var eyeBallX = bridge.Find("ParamEyeBallX");
            var browLY = bridge.Find("ParamBrowLY");
            var angleX = bridge.Find("ParamAngleX");
            var angleY = bridge.Find("ParamAngleY");
            if (eye == null || eyeBallX == null || browLY == null || angleX == null || angleY == null) return;
            var originalPresets = settings.customPresets;
            var clock = 700f;
            try
            {
                settings.customPresets = new List<CustomPreset>
                {
                    new CustomPreset
                    {
                        id = "flash-transition", name = "过渡临时", modelId = StoryPresetSupport.CurrentModelId(host),
                        @params = new List<CustomPresetParam>
                        {
                            new CustomPresetParam { id = "ParamEyeLOpen", value = 0.5f },
                            new CustomPresetParam { id = "ParamEyeBallX", value = 0.72f },
                            new CustomPresetParam { id = "ParamBrowLY", value = -1f },
                            new CustomPresetParam { id = "ParamAngleX", value = 2f },
                            new CustomPresetParam { id = "ParamAngleY", value = 8f }
                        }
                    }
                };
                exp.SetClockForTest(() => clock);
                exp.ClearStoryExpression();
                exp.CancelFlash();
                bridge.SetRaw(eye, 0.8f);
                bridge.SetRaw(eyeBallX, 0.1f);
                bridge.SetRaw(browLY, 0.2f);
                bridge.SetRaw(angleX, 1.5f);
                bridge.SetRaw(angleY, 1.25f);
                clock = 701f;
                var flashOk = exp.FlashStoryExpression("preset:过渡临时", 2.5f);
                exp.ApplyStoryPresetFrame(false);
                var appliedOk = Mathf.Abs(eyeBallX.Value - 0.72f) < 0.001f
                    && Mathf.Abs(browLY.Value - (-1f)) < 0.001f
                    && Mathf.Abs(angleX.Value - 2f) < 0.001f;
                clock = 702f;
                exp.ClearStoryExpression(false); // 推进到没有保持表情的下一段（保留临时预设）
                // 模拟外部 CubismParameterStore 下一帧把预设旧值回滚回来
                bridge.SetRaw(eyeBallX, 0.72f);
                bridge.SetRaw(browLY, -1f);
                bridge.SetRaw(angleX, 2f);
                bridge.SetRaw(eye, 0.8f);
                exp.ApplyStoryPresetFrame(false);
                var duringOk = exp.HasStoryFlashPresetForTest
                    && Mathf.Abs(eyeBallX.Value - 0.72f) < 0.001f
                    && Mathf.Abs(browLY.Value - (-1f)) < 0.001f;
                clock = 705f;
                bridge.SetRaw(eye, 0.8f);
                exp.ApplyStoryPresetFrame(false);
                var restoredNoneOk = !exp.HasStoryFlashPresetForTest
                    && Mathf.Abs(eyeBallX.Value - 0.1f) < 0.001f
                    && Mathf.Abs(browLY.Value - 0.2f) < 0.001f
                    && Mathf.Abs(angleX.Value - 1.5f) < 0.001f
                    && Mathf.Abs(angleY.Value - 1.25f) < 0.001f;
                // 推进到有普通保持表情的下一段（SetStoryExpression 期间保留临时预设）
                exp.ClearStoryExpression();
                exp.CancelFlash();
                bridge.SetRaw(eye, 0.8f);
                bridge.SetRaw(eyeBallX, 0.1f);
                bridge.SetRaw(browLY, 0.2f);
                bridge.SetRaw(angleX, 1.5f);
                bridge.SetRaw(angleY, 1.25f);
                clock = 710f;
                var flash2 = exp.FlashStoryExpression("preset:过渡临时", 2.5f);
                exp.ApplyStoryPresetFrame(false);
                clock = 711f;
                exp.SetStoryExpression(storyName);
                // 模拟外部 CubismParameterStore 下一帧把预设旧值回滚回来
                bridge.SetRaw(eyeBallX, 0.72f);
                bridge.SetRaw(browLY, -1f);
                bridge.SetRaw(angleX, 2f);
                bridge.SetRaw(eye, 0.8f);
                exp.ApplyStoryPresetFrame(false);
                var during2Ok = exp.HasStoryFlashPresetForTest
                    && exp.StoryExpressionName == storyName
                    && Mathf.Abs(eyeBallX.Value - 0.72f) < 0.001f
                    && Mathf.Abs(browLY.Value - (-1f)) < 0.001f;
                clock = 714f;
                bridge.SetRaw(eye, 0.8f);
                exp.ApplyStoryPresetFrame(false);
                var restoredNormalOk = !exp.HasStoryFlashPresetForTest
                    && Mathf.Abs(eyeBallX.Value - 0.1f) < 0.001f
                    && Mathf.Abs(browLY.Value - 0.2f) < 0.001f
                    && Mathf.Abs(angleX.Value - 1.5f) < 0.001f
                    && Mathf.Abs(angleY.Value - 1.25f) < 0.001f;
                Check(report, "expr.storyFlashPresetTransitionRestore",
                    flashOk && appliedOk && duringOk && restoredNoneOk && flash2 && during2Ok && restoredNormalOk,
                    "flash=" + flashOk + " applied=" + appliedOk + " during=" + duringOk
                    + " none=" + restoredNoneOk + " flash2=" + flash2 + " during2=" + during2Ok
                    + " normal=" + restoredNormalOk + " values=" + eyeBallX.Value.ToString("F2")
                    + "/" + browLY.Value.ToString("F2") + "/" + angleX.Value.ToString("F2")
                    + "/" + angleY.Value.ToString("F2"));
            }
            finally
            {
                exp.SetClockForTest(null);
                settings.customPresets = originalPresets;
                exp.ClearStoryExpression();
                exp.CancelFlash();
            }
        }

        private static void RunStoryFlashReplacementCases(Report report, ModelHost host, PetExpressions exp,
            string storyName)
        {
            if (host == null || exp == null || string.IsNullOrEmpty(storyName)) return;
            var settings = SettingsStore.Current;
            if (settings == null) return;
            var bridge = host.GetComponent<ParamBridge>();
            if (bridge == null || exp.BoundModel == null) return;
            var angleX = bridge.Find("ParamAngleX");
            var angleY = bridge.Find("ParamAngleY");
            if (angleX == null || angleY == null) return;
            var otherExpr = string.Empty;
            if (exp.Names != null)
            {
                for (var i = 0; i < exp.Names.Count; i++)
                {
                    var n = exp.Names[i];
                    if (!string.IsNullOrEmpty(n) && n != storyName && !exp.IsWatermarkExpression(n))
                    {
                        otherExpr = n;
                        break;
                    }
                }
            }
            var originalPresets = settings.customPresets;
            var clock = 600f;
            try
            {
                settings.customPresets = new List<CustomPreset>
                {
                    new CustomPreset
                    {
                        id = "flash-replace", name = "替换临时", modelId = StoryPresetSupport.CurrentModelId(host),
                        @params = new List<CustomPresetParam>
                        {
                            new CustomPresetParam { id = "ParamAngleX", value = 2f },
                            new CustomPresetParam { id = "ParamAngleY", value = 8f }
                        }
                    }
                };
                exp.SetClockForTest(() => clock);
                exp.SetStoryExpression(storyName);
                var beforeOk = exp.CompositeAppliedNamesForTest == storyName
                    && exp.ActiveExpressionParameterIds.Count > 0;
                var otherFlashOk = false;
                var otherCancelOk = false;
                if (!string.IsNullOrEmpty(otherExpr))
                {
                    otherFlashOk = exp.FlashStoryExpression(otherExpr, 2.5f)
                        && exp.IsFlashing && exp.CompositeAppliedNamesForTest == string.Empty
                        && exp.ActiveExpressionParameterIds.Count == 0;
                    exp.CancelFlash();
                    otherCancelOk = exp.CompositeAppliedNamesForTest == storyName
                        && exp.ActiveExpressionParameterIds.Count > 0;
                }
                var sameFlashOk = exp.FlashStoryExpression(storyName, 2.5f)
                    && exp.IsFlashing && exp.CompositeAppliedNamesForTest == string.Empty;
                exp.CancelFlash();
                var sameCancelOk = exp.CompositeAppliedNamesForTest == storyName
                    && exp.ActiveExpressionParameterIds.Count > 0;
                bridge.SetRaw(angleX, 1.5f);
                bridge.SetRaw(angleY, 1.25f);
                clock = 610f;
                var tempFlashOk = exp.FlashStoryExpression("preset:替换临时", 2.5f)
                    && exp.HasStoryFlashPresetForTest && exp.CompositeAppliedNamesForTest == string.Empty;
                exp.ApplyStoryPresetFrame(false);
                var tempAppliedOk = Mathf.Abs(angleX.Value - 2f) < 0.001f
                    && Mathf.Abs(angleY.Value - 8f) < 0.001f;
                clock = 614f;
                exp.ApplyStoryPresetFrame(false);
                var tempExpiredOk = !exp.HasStoryFlashPresetForTest
                    && exp.CompositeAppliedNamesForTest == storyName
                    && Mathf.Abs(angleX.Value - 1.5f) < 0.001f
                    && Mathf.Abs(angleY.Value - 1.25f) < 0.001f;
                exp.ClearStoryExpression();
                Check(report, "expr.storyFlashReplacesNodeKeep",
                    beforeOk && otherFlashOk && otherCancelOk && sameFlashOk && sameCancelOk
                    && tempFlashOk && tempAppliedOk && tempExpiredOk,
                    "before=" + beforeOk + " other=" + otherFlashOk + "/" + otherCancelOk
                    + " same=" + sameFlashOk + "/" + sameCancelOk + " temp=" + tempFlashOk
                    + "/" + tempAppliedOk + "/" + tempExpiredOk + " expr=" + otherExpr);
            }
            finally
            {
                exp.SetClockForTest(null);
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
                // 选项/结局同样列出「预设 · 名称」，选择后存 preset:名称，重新打开回显
                view.ClickWorkbenchButtonForTest("WbChoiceExpr_0_0");
                var choiceTexts = new List<string>();
                for (var i = 0; i < view.WorkbenchSheetOptionCountForTest; i++)
                    choiceTexts.Add(view.WorkbenchButtonTextForTest("WbSheetOption_" + i));
                var choiceHasHeader = choiceTexts.Any(t => t.Contains("预设") && t.Contains("仅参数"));
                var choiceGoodIndex = choiceTexts.FindIndex(t => t == "预设 · 暖笑");
                var choiceHasGood = choiceGoodIndex >= 0;
                var choiceNoOther = !choiceTexts.Any(t => t.Contains("别模型") || t.Contains("无参数") || t.Contains("坏参数"));
                view.WorkbenchSheetSelectForTest(choiceGoodIndex);
                var choiceSelected = view.WorkbenchDraftForTest.Nodes[0].Choices[0].Expr == "preset:暖笑"
                    && view.WorkbenchButtonTextForTest("WbChoiceExpr_0_0").Contains("预设 · 暖笑");
                view.ClickWorkbenchButtonForTest("WbChoiceExpr_0_0");
                var choiceReopen = false;
                for (var i = 0; i < view.WorkbenchSheetOptionCountForTest; i++)
                {
                    if (view.WorkbenchButtonTextForTest("WbSheetOption_" + i) == "预设 · 暖笑") choiceReopen = true;
                }
                view.ClickWorkbenchButtonForTest("WbSheetClose");
                view.ClickWorkbenchButtonForTest("WbEndingToggle_0");
                view.ClickWorkbenchButtonForTest("WbEndingExpr_0");
                var endingTexts = new List<string>();
                for (var i = 0; i < view.WorkbenchSheetOptionCountForTest; i++)
                    endingTexts.Add(view.WorkbenchButtonTextForTest("WbSheetOption_" + i));
                var endingHasHeader = endingTexts.Any(t => t.Contains("预设") && t.Contains("仅参数"));
                var endingGoodIndex = endingTexts.FindIndex(t => t == "预设 · 暖笑");
                var endingHasGood = endingGoodIndex >= 0;
                var endingNoOther = !endingTexts.Any(t => t.Contains("别模型") || t.Contains("无参数") || t.Contains("坏参数"));
                view.WorkbenchSheetSelectForTest(endingGoodIndex);
                var endingSelected = view.WorkbenchDraftForTest.Endings[0].Expr == "preset:暖笑"
                    && view.WorkbenchButtonTextForTest("WbEndingExpr_0").Contains("预设 · 暖笑");
                view.ClickWorkbenchButtonForTest("WbEndingExpr_0");
                var endingReopen = false;
                for (var i = 0; i < view.WorkbenchSheetOptionCountForTest; i++)
                {
                    if (view.WorkbenchButtonTextForTest("WbSheetOption_" + i) == "预设 · 暖笑") endingReopen = true;
                }
                view.ClickWorkbenchButtonForTest("WbSheetClose");

                // 缺失预设显示（当前）并保留原值；不会静默改数据
                settings.customPresets = new List<CustomPreset>();
                Invoke(view, "RebuildWorkbenchCards", false);
                var missingDisplay = view.WorkbenchButtonTextForTest("WbNodeExpr_0").Contains("（当前）preset:暖笑")
                    && view.WorkbenchDraftForTest.Nodes[0].Expr == "preset:暖笑"
                    && view.WorkbenchButtonTextForTest("WbChoiceExpr_0_0").Contains("（当前）preset:暖笑")
                    && view.WorkbenchButtonTextForTest("WbEndingExpr_0").Contains("（当前）preset:暖笑")
                    && view.WorkbenchDraftForTest.Nodes[0].Choices[0].Expr == "preset:暖笑"
                    && view.WorkbenchDraftForTest.Endings[0].Expr == "preset:暖笑";
                view.ClickWorkbenchButtonForTest("WbNodeExpr_0");
                var missingItems = new List<string>();
                for (var i = 0; i < view.WorkbenchSheetOptionCountForTest; i++)
                    missingItems.Add(view.WorkbenchButtonTextForTest("WbSheetOption_" + i));
                var missingItemOk = missingItems.Any(t => t == "（当前）preset:暖笑");
                view.ClickWorkbenchButtonForTest("WbSheetClose");
                // 选择未缺失后工作台草稿 JSON/DSL 往返保留选项/结局 preset 原文，不展开参数
                settings.customPresets = originalPresets;
                var presetChapter = StoryDraftConverter.BuildChapter(view.WorkbenchDraftForTest);
                var presetChoiceExpr = presetChapter.GetNode("s1").Choices[0].Expr;
                var presetEndingExpr = null as StoryEnding;
                presetChapter.Endings.TryGetValue("good", out presetEndingExpr);
                var presetDsl = StoryDsl.ToDsl(presetChapter);
                var presetJson = StoryJson.SerializeChapter(presetChapter);
                var presetRoundtrip = presetChoiceExpr == "preset:暖笑" && presetEndingExpr != null
                    && presetEndingExpr.Expr == "preset:暖笑"
                    && presetDsl.Contains("preset:暖笑") && presetJson.Contains("preset:暖笑")
                    && !presetJson.Contains("ParamMouthForm")
                    && StoryImportValidator.Audit(presetJson).Status != StoryImportAuditStatus.Invalid;
                Check(report, "workbenchColorPreset.presetDropdownGroupAndMissing",
                    hasHeader && hasGood && noOther && noEmpty && noBad && selectedPreset
                    && undoPreset && redoPreset && choiceHasHeader && choiceHasGood && choiceNoOther
                    && choiceSelected && choiceReopen && endingHasHeader && endingHasGood && endingNoOther
                    && endingSelected && endingReopen && missingDisplay && missingItemOk && presetRoundtrip,
                    "header=" + hasHeader + " good=" + hasGood + " other=" + noOther
                    + " empty=" + noEmpty + " bad=" + noBad + " selected=" + selectedPreset
                    + " undo=" + undoPreset + " redo=" + redoPreset
                    + " choice=" + choiceHasHeader + "/" + choiceHasGood + "/" + choiceNoOther + "/" + choiceSelected + "/" + choiceReopen
                    + " ending=" + endingHasHeader + "/" + endingHasGood + "/" + endingNoOther + "/" + endingSelected + "/" + endingReopen
                    + " missing=" + missingDisplay + "/" + missingItemOk + " roundtrip=" + presetRoundtrip);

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
                    && pageInput != null && pageQuote == null
                    && view.WorkbenchKeyboardButtonExistsForTest("WbKbQuote")
                    && pageInput.transform.IsChildOf(pageBlock.transform);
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
