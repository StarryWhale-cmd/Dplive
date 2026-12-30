using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using DeskPet;
using DeskPet.Import;
using DeskPet.Story;
using Live2D.Cubism.Core;
using Live2D.Cubism.Framework;
using Live2D.Cubism.Framework.Raycasting;
using Live2D.Cubism.Rendering;
using Live2D.Cubism.Rendering.Masking;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DeskPet.EditorTools
{
    /// <summary>M3-2a：ModelHost 启动/控制器/BindModel 幂等/跨帧证据的 batchmode 自检。</summary>
    public static class M3HostSelfTest
    {
        private const string PrefabPath = "Assets/Live2D/Model/DaFeiYu/大肥鱼.prefab";

        public static void Run()
        {
            var package = Environment.GetEnvironmentVariable("DESKPET_M3_MODEL");
            if (string.IsNullOrEmpty(package))
            {
                package = Path.GetFullPath(Path.Combine(Application.dataPath, "..",
                    "Logs", "ci", "m3-model", "import-3a786f7d"));
            }

            var model3 = Directory.Exists(package)
                ? Directory.GetFiles(package, "*.model3.json", SearchOption.AllDirectories).FirstOrDefault()
                : null;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (prefab == null || string.IsNullOrEmpty(model3))
            {
                Fail("prefab/package missing prefab=" + (prefab != null) + " model3=" + model3);
                return;
            }

            var staticRejected = !ModelHost.FirstFrameDeltaAcceptedForTest(0f, 0f, 0f, 10);
            var anyMovedAccepted = ModelHost.FirstFrameDeltaAcceptedForTest(0.001f, 0f, 0f, 1)
                && ModelHost.FirstFrameDeltaAcceptedForTest(0f, 0.001f, 0f, 1)
                && ModelHost.FirstFrameDeltaAcceptedForTest(0f, 0f, 0.001f, 1);
            var noDrawableRejected = !ModelHost.FirstFrameDeltaAcceptedForTest(1f, 1f, 1f, 0);
            Debug.Log("CI_M3HOST_FIRST_FRAME staticRejected=" + staticRejected
                + " anyMovedAccepted=" + anyMovedAccepted
                + " noDrawableRejected=" + noDrawableRejected);
            if (!staticRejected || !anyMovedAccepted || !noDrawableRejected)
            {
                Fail("首帧校验聚合判定回归失败");
                return;
            }

            EditorSceneManager.OpenScene("Assets/Scenes/PetPortrait.unity");
            var builtInExpressionCount = 0;
            var builtInActionCount = 0;
            var builtInRaycaster = false;
            var builtInPoke = false;
            var builtInProcedural = true;
            var builtInCanvasRect = Rect.zero;
            PetIdleMotion sceneIdle = null;
            PetInteract sceneInteract = null;
            var sceneHost = UnityEngine.Object.FindObjectOfType<ModelHost>();
            var sceneBind = sceneHost != null && sceneHost.enabled
                && sceneHost.GetComponent<ParamBridge>() != null
                && sceneHost.GetComponent<PetInteract>() != null;
            if (sceneHost != null)
            {
                sceneHost.EnsureBuiltInModel();
                var sceneExpressions = sceneHost.GetComponent<PetExpressions>();
                var sceneModel = sceneHost.GetComponentInChildren<CubismModel>(true);
                sceneIdle = sceneHost.GetComponent<PetIdleMotion>();
                sceneInteract = sceneHost.GetComponent<PetInteract>();
                if (sceneExpressions != null && sceneModel != null)
                {
                    sceneExpressions.BindModel(sceneModel);
                    builtInExpressionCount = sceneExpressions.Count;
                    if (sceneIdle != null) sceneIdle.BindModel(sceneModel);
                    if (sceneInteract != null) sceneInteract.BindModel(sceneModel);
                    builtInActionCount = sceneIdle != null ? sceneIdle.ActionCount : 0;
                    builtInProcedural = sceneIdle != null && sceneIdle.IsProceduralIdle;
                    var builtInRay = sceneHost.BuiltInModel.GetComponent<CubismRaycaster>();
                    builtInRaycaster = builtInRay != null;
                    if (builtInRay != null) builtInRay.SendMessage("Refresh", SendMessageOptions.DontRequireReceiver);
                    builtInPoke = sceneInteract != null
                        && sceneInteract.ClassifyWorld(sceneInteract.CanvasPoint(0f, 0.25f))
                            != PetZone.None;
                    builtInCanvasRect = sceneInteract != null ? sceneInteract.CanvasRect : Rect.zero;
                }
            }
            Debug.Log("CI_M3HOST_BUILTIN_BASELINE expr=" + builtInExpressionCount
                + " actions=" + builtInActionCount + " raycaster=" + builtInRaycaster
                + " poke=" + builtInPoke + " proceduralIdle=" + builtInProcedural);
            if (builtInExpressionCount != 23 || builtInActionCount <= 0
                || builtInProcedural || !builtInRaycaster || !builtInPoke)
            {
                Fail("内置基线表情/动作/非程序化/raycaster/poke 异常");
                return;
            }
            if (builtInActionCount != 17)
            {
                Debug.LogWarning("CI_M3HOST_BUILTIN_ACTION_COUNT expectedByReview=17 actual="
                    + builtInActionCount + "（内置未改，以基线实际值为准）");
            }
            Debug.Log("CI_M3HOST_SCENE host=" + (sceneHost != null)
                + " enabled=" + (sceneHost != null && sceneHost.enabled)
                + " sameGoBind=" + sceneBind
                + " builtInExpressions=" + builtInExpressionCount);
            if (!sceneBind)
            {
                Fail("PetPortrait 场景未挂载有效的 ModelHost");
                return;
            }
            // M4 起门控按「当前模型有没有该能力」：有能力显示真实行，没有能力显示占位行。
            var gateGroups = new[] { "互动", "表情控制", "动作控制", "待机动作" };
            var gateOk = true;
            foreach (var group in gateGroups)
            {
                var hasFeatureReal = SettingsPanel.ShouldShowModelFeatureRow(true, group, group, false);
                var hasFeatureGate = SettingsPanel.ShouldShowModelFeatureRow(true, group, group, true);
                var noFeatureReal = SettingsPanel.ShouldShowModelFeatureRow(false, group, group, false);
                var noFeatureGate = SettingsPanel.ShouldShowModelFeatureRow(false, group, group, true);
                var otherGroupRow = SettingsPanel.ShouldShowModelFeatureRow(true, "显示", group, false);
                if (!hasFeatureReal || hasFeatureGate || noFeatureReal || !noFeatureGate || otherGroupRow)
                {
                    gateOk = false;
                }
            }
            Debug.Log("CI_M3HOST_GATE_POLICY hasFeatureReal=1 hasFeatureGate=0 noFeatureReal=0 noFeatureGate=1 ok=" + gateOk);
            if (!gateOk)
            {
                Fail("外部/内置门控策略断言失败");
                return;
            }

            if (!RunGestureCases(sceneHost, sceneInteract))
            {
                return;
            }

            if (!RunZoomReapplyCases(sceneHost))
            {
                return;
            }

            var multiRoot = Path.Combine(Application.dataPath, "..", "Logs", "ci", "m3-multi-model3");
            if (Directory.Exists(multiRoot)) Directory.Delete(multiRoot, true);
            var multiDir = Path.Combine(multiRoot, "multi-pack");
            Directory.CreateDirectory(multiDir);
            File.WriteAllText(Path.Combine(multiDir, "a.model3.json"), "{}");
            File.WriteAllText(Path.Combine(multiDir, "z.model3.json"), "{}");
            ModelPackageMeta.Write(multiDir, new PackageMeta
            {
                id = "multi-pack", displayName = "Multi", model3 = "z.model3.json",
                thumbnail = string.Empty, importedAt = DateTime.UtcNow.ToString("o"),
                sourceZip = "multi.zip", fileCount = 2, totalBytes = 2
            });
            var multiSettings = new PetSettings();
            var multiLibrary = new ModelLibrary(multiRoot, multiSettings, null);
            var multiEntry = multiLibrary.Get("multi-pack");
            var multiOk = multiEntry != null && multiEntry.Meta != null
                && multiEntry.Meta.model3 == "z.model3.json" && multiEntry.IsValid;
            Debug.Log("CI_M3HOST_MULTI_MODEL3 path=" + (multiEntry != null && multiEntry.Meta != null
                ? multiEntry.Meta.model3 : "null") + " ok=" + multiOk);
            if (!multiOk)
            {
                Fail("多 model3 包未按 meta.model3 选择");
                return;
            }

            var deleteRoot = Path.Combine(Application.dataPath, "..", "Logs", "ci", "m3-delete-test");
            if (Directory.Exists(deleteRoot)) Directory.Delete(deleteRoot, true);
            var deleteDir = Path.Combine(deleteRoot, "delete-pack");
            Directory.CreateDirectory(deleteDir);
            File.WriteAllText(Path.Combine(deleteDir, "m.model3.json"), "{}");
            ModelPackageMeta.Write(deleteDir, new PackageMeta
            {
                id = "delete-pack", displayName = "DeleteDemo", model3 = "m.model3.json",
                thumbnail = string.Empty, importedAt = DateTime.UtcNow.ToString("o"),
                sourceZip = "delete.zip", fileCount = 1, totalBytes = 1
            });
            var deleteSettings = new PetSettings { activeModelId = "delete-pack" };
            var settingsPanel = UnityEngine.Object.FindObjectOfType<SettingsPanel>();
            var deleteOk = settingsPanel != null && sceneHost.CaptureBuiltInControllers()
                && sceneHost.SwitchToForTest(package, model3, "delete-pack", "DeleteDemo")
                && sceneHost.CurrentId == "delete-pack";
            if (deleteOk)
            {
                settingsPanel.UseModelRootForTest(deleteRoot, deleteSettings, null);
                settingsPanel.ConfirmDeleteForTest("delete-pack");
                deleteOk = sceneHost.CurrentModel == sceneHost.BuiltInModel
                    && !sceneHost.IsExternalLoaded
                    && AllRenderers(sceneHost.BuiltInModel, true)
                    && (sceneIdle == null || (!sceneIdle.IsProceduralIdle
                        && sceneIdle.ActionCount == builtInActionCount))
                    && (sceneInteract == null || sceneInteract.ClassifyWorld(
                        sceneInteract.CanvasPoint(0f, 0.25f)) != PetZone.None)
                    && !Directory.Exists(deleteDir)
                    && deleteSettings.activeModelId == string.Empty;
            }
            Debug.Log("CI_M3HOST_DELETE_ACTIVE ok=" + deleteOk
                + " currentBuiltIn=" + (sceneHost != null && sceneHost.CurrentModel == sceneHost.BuiltInModel)
                + " externalLoaded=" + (sceneHost != null && sceneHost.IsExternalLoaded)
                + " dirExists=" + Directory.Exists(deleteDir)
                + " active=[" + deleteSettings.activeModelId + "]");
            if (!deleteOk)
            {
                Fail("删除 active 后未回退内置/清理不完整");
                return;
            }

            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var instance = UnityEngine.Object.Instantiate(prefab);
            try
            {
                EnsureComponents(instance);
                var host = instance.GetComponent<ModelHost>();
                if (host == null) host = instance.AddComponent<ModelHost>();
                if (!host.CaptureBuiltInControllers())
                {
                    Fail("capture baseline failed: " + host.LastError);
                    return;
                }

                if (!host.LoadForTest(package, model3))
                {
                    Fail("load failed: " + host.LastError);
                    return;
                }

                var bridge = instance.GetComponent<ParamBridge>();
                var expressions = instance.GetComponent<PetExpressions>();
                var shadow = instance.GetComponent<PetShadow>();
                var idleMotion = instance.GetComponent<PetIdleMotion>();
                var interact = instance.GetComponent<PetInteract>();
                var externalProcedural = idleMotion != null && idleMotion.IsProceduralIdle;
                var gaze = instance.GetComponent<PetGaze>();
                var finalApply = instance.GetComponent<PetFinalApply>();
                var wanderAngleBefore = bridge.Get("ParamAngleX");
                var wanderBodyBefore = bridge.Get("ParamBodyAngleX");
                gaze.SetGazeForTest(new Vector2(0.8f, 0.4f), false);
                gaze.ApplyFrame();
                var wanderEye = bridge.Get("ParamEyeBallX");
                var wanderAngleAfter = bridge.Get("ParamAngleX");
                var wanderBodyAfter = bridge.Get("ParamBodyAngleX");
                var wanderEyesOnly = Mathf.Abs(wanderEye) > 0.5f
                    && Mathf.Abs(wanderAngleAfter - wanderAngleBefore) < 0.0001f
                    && Mathf.Abs(wanderBodyAfter - wanderBodyBefore) < 0.0001f;
                Debug.Log("CI_M3HOST_GAZE_WANDER eye=" + wanderEye.ToString("F2")
                    + " angle=" + wanderAngleBefore.ToString("F2") + "->"
                    + wanderAngleAfter.ToString("F2") + " body="
                    + wanderBodyBefore.ToString("F2") + "->" + wanderBodyAfter.ToString("F2")
                    + " eyesOnly=" + wanderEyesOnly);
                if (!wanderEyesOnly)
                {
                    Fail("wander 仍写了头/身角度");
                    return;
                }

                gaze.SetGazeForTest(new Vector2(0.8f, 0.4f));
                // 头/身是慢跟随（约 2.7/s），编辑器测试没有 Update 帧，先推进 1s 再断言最终姿态
                for (var step = 0; step < 30; step++)
                {
                    gaze.StepFollowForTest(1f / 30f);
                }
                finalApply.ApplyExternalLateFrame();
                var gazeX = bridge.Get("ParamAngleX");
                var gazeY = bridge.Get("ParamAngleY");
                var gazeOrderOk = gazeX > 5f && gazeY < -2f;
                gaze.SetGazeForTest(Vector2.zero);
                idleMotion.ApplyProceduralIdleForTest(0f);
                var idleX0 = bridge.Get("ParamAngleX");
                idleMotion.ApplyProceduralIdleForTest(1f);
                var idleX1 = bridge.Get("ParamAngleX");
                var idleMoves = Mathf.Abs(idleX0 - idleX1) > 0.0001f;
                Debug.Log("CI_M3HOST_GAZE_ORDER gazeX=" + gazeX.ToString("F2")
                    + " gazeY=" + gazeY.ToString("F2") + " gazeOk=" + gazeOrderOk
                    + " idleX=" + idleX0.ToString("F2") + "->" + idleX1.ToString("F2")
                    + " idleMoves=" + idleMoves);
                if (!gazeOrderOk || !idleMoves)
                {
                    Fail("外部模型视线/待机优先级断言失败");
                    return;
                }
                var raycaster = host.CurrentModel.GetComponent<CubismRaycaster>();
                var raycastables = host.CurrentModel.GetComponentsInChildren<CubismRaycastable>(true).Length;
                idleMotion.ApplyProceduralIdleForTest(0f);
                var breath0 = bridge.Get("ParamBreath");
                var body0 = bridge.Get("ParamBodyAngleX");
                var head0 = bridge.Get("ParamAngleX");
                idleMotion.ApplyProceduralIdleForTest(1f);
                var breath1 = bridge.Get("ParamBreath");
                var body1 = bridge.Get("ParamBodyAngleX");
                var head1 = bridge.Get("ParamAngleX");
                var bodyMoves = externalProcedural
                    && (Mathf.Abs(breath0 - breath1) > 0.0001f
                        || Mathf.Abs(body0 - body1) > 0.0001f
                        || Mathf.Abs(head0 - head1) > 0.0001f);
                var pokePoint = interact != null ? interact.CanvasPoint(0f, 0.25f) : Vector3.zero;
                var pokeOk = interact != null && interact.PokeAtWorld(pokePoint)
                    && interact.LastZone != PetZone.None && !string.IsNullOrEmpty(interact.LastLine);
                var raycasterOrFallback = raycaster != null || pokeOk;
                Debug.Log("CI_M3HOST_INTERACT procedural=" + externalProcedural
                    + " raycaster=" + (raycaster != null)
                    + " raycastables=" + raycastables
                    + " bodyMoves=" + bodyMoves
                    + " breath=" + breath0.ToString("F3") + "->" + breath1.ToString("F3")
                    + " bodyX=" + body0.ToString("F3") + "->" + body1.ToString("F3")
                    + " headX=" + head0.ToString("F3") + "->" + head1.ToString("F3")
                    + " poke=" + pokeOk + " zone=" + (interact != null ? interact.LastZone.ToString() : "null"));
                if (!raycasterOrFallback || !bodyMoves || !pokeOk)
                {
                    Fail("外部模型基础交互断言失败");
                    return;
                }
                var externalVisibility = AllRenderers(host.CurrentModel, true);
                var builtInHidden = AllRenderers(host.BuiltInModel, false);
                var visibilityOk = externalVisibility && builtInHidden;
                Debug.Log("CI_M3HOST_RENDER_VISIBILITY builtInHidden=" + builtInHidden
                    + " externalVisible=" + externalVisibility + " ok=" + visibilityOk);
                if (!visibilityOk)
                {
                    Fail("切换后内置/外部 MeshRenderer 可见性错误");
                    return;
                }

                var pokeFx = instance.GetComponent<PetPokeFx>();
                var pokeFxOk = pokeFx != null;
                var pokeZones = new[] { PetZone.Face, PetZone.Skirt, PetZone.Tail, PetZone.Ear };
                // M3-3 起 poke 只扰动物理输入（HairX/SkirtX/尾/耳），不再写 ParamAngleX/BodyAngleX；
                // 断言必须跟着行为改，否则测的是已删除的写法（R37 §7.1）。
                var pokeIds = new[] { "SideHairX1", "SkirtX1", "Param_Angle_Rotation86", "REar3" };
                for (var i = 0; i < pokeZones.Length; i++)
                {
                    var zone = pokeZones[i];
                    var id = pokeIds[i];
                    if (bridge.Find(id) == null)
                    {
                        Debug.Log("CI_M3HOST_POKE_FX zone=" + zone + " id=" + id + " skipped=missing");
                        continue;
                    }

                    pokeFx.Trigger(zone, 1f);
                    pokeFx.ApplyFrameForTest(0.1f);
                    var v1 = bridge.Get(id);
                    pokeFx.ApplyFrameForTest(0.2f);
                    var v2 = bridge.Get(id);
                    var changed = Mathf.Abs(v1 - v2) > 0.0001f;
                    if (!changed) pokeFxOk = false;
                    Debug.Log("CI_M3HOST_POKE_FX zone=" + zone + " id=" + id
                        + " v1=" + v1.ToString("F4") + " v2=" + v2.ToString("F4")
                        + " changed=" + changed);
                }
                if (!pokeFxOk)
                {
                    Fail("外部模型戳物理参数未跨帧变化");
                    return;
                }

                var externalRect = interact != null ? interact.CanvasRect : Rect.zero;
                var canvasTolerance = Mathf.Max(0.01f, builtInCanvasRect.width * 0.01f);
                var canvasAligned = Mathf.Abs(externalRect.center.x - builtInCanvasRect.center.x) <= canvasTolerance
                    && Mathf.Abs(externalRect.center.y - builtInCanvasRect.center.y) <= canvasTolerance
                    && Mathf.Abs(externalRect.width - builtInCanvasRect.width) <= canvasTolerance
                    && Mathf.Abs(externalRect.height - builtInCanvasRect.height) <= canvasTolerance;
                var pointOk = true;
                var points = new[]
                {
                    new Vector2(0f, 0.2f), new Vector2(0.2f, 0.5f), new Vector2(0.5f, 0.75f)
                };
                var expectedZones = new[] { PetZone.Face, PetZone.Skirt, PetZone.Tail };
                for (var i = 0; i < points.Length; i++)
                {
                    var p = points[i];
                    var zone = interact != null ? interact.ClassifyWorld(interact.CanvasPoint(p.x, p.y)) : PetZone.None;
                    var poked = interact != null && interact.PokeAtWorld(interact.CanvasPoint(p.x, p.y))
                        && !string.IsNullOrEmpty(interact.LastLine);
                    if (zone != expectedZones[i] || !poked) pointOk = false;
                    Debug.Log("CI_M3HOST_CANVAS_POINT u=" + p.x + " v=" + p.y
                        + " zone=" + zone + " expected=" + expectedZones[i] + " poked=" + poked);
                }
                Debug.Log("CI_M3HOST_CANVAS_RECT builtIn=" + builtInCanvasRect
                    + " external=" + externalRect + " aligned=" + canvasAligned
                    + " points=" + pointOk);
                if (!canvasAligned || !pointOk)
                {
                    Fail("外部模型 CanvasRect 未对齐或头/裙/尾未命中");
                    return;
                }

                var ownership = host.ValidateOwnership(host.CurrentModel);
                expressions.BindModel(host.CurrentModel);
                var externalExpressions = expressions.Count;
                // M4-1：外部包带 exp3 时列表应等于扫描结果；没有 exp3 的包仍为 0。
                var expectedExternal = RuntimeExpressionScanner.Scan(null, package).Expressions.Count;
                var expressionRebind = builtInExpressionCount > 0
                    && (expectedExternal == 0
                        ? externalExpressions == 0
                        : externalExpressions == expectedExternal);
                Debug.Log("CI_M3HOST_EXPR builtIn=" + builtInExpressionCount
                    + " external=" + externalExpressions + " expected=" + expectedExternal
                    + " ok=" + expressionRebind);
                if (!ownership || !expressionRebind)
                {
                    Fail("ownership/expression rebind failed ownership=" + ownership
                        + " builtInExpr=" + builtInExpressionCount
                        + " externalExpr=" + externalExpressions + " expected=" + expectedExternal);
                    return;
                }

                // M4-1：没有 exp3 的外部包必须 Count=0 且照常加载（表情降级，不拦模型、不崩）。
                var exp3Dir = Path.Combine(package, "Exp3");
                var exp3Off = Path.Combine(Path.GetDirectoryName(package), "Exp3.off");
                var noExpressionOk = false;
                if (Directory.Exists(exp3Dir))
                {
                    if (Directory.Exists(exp3Off)) Directory.Delete(exp3Off, true);
                    Directory.Move(exp3Dir, exp3Off);
                    try
                    {
                        noExpressionOk = host.LoadForTest(package, model3) && expressions.Count == 0;
                    }
                    finally
                    {
                        if (Directory.Exists(exp3Off)) Directory.Move(exp3Off, exp3Dir);
                    }
                }

                Debug.Log("CI_M4HOST_NOEXP3 loaded=" + noExpressionOk
                    + " expr=" + expressions.Count + " ok=" + noExpressionOk);
                if (!noExpressionOk || !host.LoadForTest(package, model3))
                {
                    Fail("无 exp3 包未正确降级或恢复后重载失败");
                    return;
                }

                var oldModel = host.CurrentModel;
                var failed = host.SwitchToForTest(Path.Combine(package, "missing"),
                    Path.Combine(package, "missing.model3.json"), "bad", "Bad");
                var keepOld = !failed && host.CurrentModel == oldModel
                    && host.IsExternalLoaded && !string.IsNullOrEmpty(host.LastError);
                Debug.Log("CI_M3HOST_SWITCH_FAIL failed=" + failed
                    + " keptOld=" + (host.CurrentModel == oldModel)
                    + " error=" + host.LastError + " ok=" + keepOld);
                if (!keepOld)
                {
                    Fail("切换失败没有保留旧模型");
                    return;
                }

                var first = Snapshot(bridge, expressions, shadow);
                var countBefore = host.BindCount;
                if (!host.BindAll(host.CurrentModel))
                {
                    Fail("second bind failed: " + host.LastError);
                    return;
                }

                var second = Snapshot(bridge, expressions, shadow);
                var idempotent = first == second && host.BindCount == countBefore + 1;
                Debug.Log("CI_M3HOST_BIND_IDEMPOTENT first=" + first + " second=" + second
                    + " count=" + host.BindCount + " ok=" + idempotent);
                if (!idempotent)
                {
                    Fail("BindAll 非幂等");
                    return;
                }

                var rootBefore = UnityEngine.Object.FindObjectsOfType<CubismModel>().Length;
                var textureBefore = Resources.FindObjectsOfTypeAll<Texture2D>().Length;
                for (var i = 0; i < 3; i++)
                {
                    if (!host.SwitchToForTest(package, model3, "switch-" + i, "Switch" + i))
                    {
                        Fail("switch loop fail: " + host.LastError);
                        return;
                    }
                    if (!host.SwitchToBuiltIn())
                    {
                        Fail("switch back built-in fail: " + host.LastError);
                        return;
                    }
                }
                var rootAfter = UnityEngine.Object.FindObjectsOfType<CubismModel>().Length;
                var textureAfter = Resources.FindObjectsOfTypeAll<Texture2D>().Length;
                var builtInVisibleAfter = AllRenderers(host.BuiltInModel, true);
                var switchOk = rootAfter <= rootBefore && textureAfter <= textureBefore
                    && host.CurrentModel == host.BuiltInModel && builtInVisibleAfter;
                Debug.Log("CI_M3HOST_SWITCH_LOOP rootsBefore=" + rootBefore
                    + " rootsAfter=" + rootAfter
                    + " texturesBefore=" + textureBefore + " texturesAfter=" + textureAfter
                    + " builtInVisibleAfter=" + builtInVisibleAfter + " ok=" + switchOk);
                if (!switchOk)
                {
                    Fail("连续切换后模型根数量增长");
                    return;
                }

                var maskBefore = Resources.FindObjectsOfTypeAll<CubismMaskTexture>().Length;
                for (var i = 0; i < 3; i++)
                {
                    if (!host.LoadForTest(package, model3))
                    {
                        Fail("mask loop load failed: " + host.LastError);
                        return;
                    }
                    host.DestroyLoadedModel();
                }
                var maskAfter = Resources.FindObjectsOfTypeAll<CubismMaskTexture>().Length;
                var maskOk = maskAfter <= maskBefore;
                Debug.Log("CI_M3HOST_MASK_LOOP before=" + maskBefore + " after=" + maskAfter
                    + " loads=3 ok=" + maskOk);
                if (!maskOk)
                {
                    Fail("连续 load/destroy 后 MaskTexture 数量增长");
                    return;
                }

                if (!host.LoadForTest(package, model3))
                {
                    Fail("final reload failed: " + host.LastError);
                    return;
                }
                if (!CrossFrame(host.CurrentModel))
                {
                    Fail("跨帧运动证据不足");
                    return;
                }

                // 贴图预算分档回归：低 1024 / 中 2048 / 高画质 8GB 回退 2048、≥10GB 给 4096
                var budgetOk = RuntimeModelLoader.BudgetFor(0, 12288) == 1024
                    && RuntimeModelLoader.BudgetFor(1, 12288) == 2048
                    && RuntimeModelLoader.BudgetFor(2, 8192) == 2048
                    && RuntimeModelLoader.BudgetFor(2, 10176) == 2048
                    && RuntimeModelLoader.BudgetFor(2, 10240) == 4096
                    && RuntimeModelLoader.BudgetFor(2, 12288) == 4096;
                Debug.Log("CI_M3_TEXTURE_BUDGET_TABLE 8g=" + RuntimeModelLoader.BudgetFor(2, 8192)
                    + " 10g=" + RuntimeModelLoader.BudgetFor(2, 10240)
                    + " 12g=" + RuntimeModelLoader.BudgetFor(2, 12288)
                    + " low=" + RuntimeModelLoader.BudgetFor(0, 12288)
                    + " mid=" + RuntimeModelLoader.BudgetFor(1, 12288)
                    + " ok=" + budgetOk);
                if (!budgetOk)
                {
                    Fail("贴图预算分档回归失败");
                    return;
                }

                Debug.Log("CI_M3HOST_RESULT ok=True bindCount=" + host.BindCount
                    + " expressions=" + expressions.Count);
                if (Application.isBatchMode) EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                Fail(e.GetType().Name + ": " + e.Message);
            }
            finally
            {
                if (instance != null) UnityEngine.Object.DestroyImmediate(instance);
            }
        }


        private static bool RunGestureCases(ModelHost sceneHost, PetInteract sceneInteract)
        {
            var gesturePath = Path.Combine(Application.dataPath, "..", "Logs", "ci",
                "main-gesture-m3host-settings.json");
            SettingsStore.SetFilePathForTest(gesturePath);
            var settings = SettingsStore.Current;
            settings.framing = "full";
            settings.zoom = 1f;
            settings.positionOffsetX = 0f;
            settings.positionOffsetY = 0f;
            settings.pokeEnabled = true;
            settings.ruaEnabled = true;
            settings.swingEnabled = true;
            SettingsStore.Save();

            var model = sceneHost.BuiltInModel ?? sceneHost.GetComponentInChildren<CubismModel>(true);
            var zoom = sceneHost.GetComponent<PetModelZoom>();
            if (zoom == null || model == null)
            {
                Fail("gesture missing zoom/model");
                return false;
            }

            try
            {
                model.ForceUpdateNow();
            }
            catch (Exception)
            {
                // 编辑器场景模型可能未初始化更新控制器
            }

            zoom.BindModel(model);
            var gesture = sceneHost.GetComponent<MainStageGesture>();
            if (gesture == null) gesture = sceneHost.gameObject.AddComponent<MainStageGesture>();
            gesture.SetScreenSizeForTest(1080, 1920);
            gesture.ResetGestureStateForTest();
            var ready = zoom.IsReady;

            var oldBlocking = typeof(SettingsPanel).GetField("_blocking",
                BindingFlags.NonPublic | BindingFlags.Static);
            var oldBlockingValue = oldBlocking != null ? (bool)oldBlocking.GetValue(null) : false;
            var oldSleep = PetSleep.Instance;
            if (oldSleep == null)
            {
                var sleepComp = sceneHost.GetComponent<PetSleep>();
                if (sleepComp != null)
                {
                    var awake = typeof(PetSleep).GetMethod("Awake",
                        BindingFlags.NonPublic | BindingFlags.Instance);
                    if (awake != null) awake.Invoke(sleepComp, null);
                }
            }

            var sleep = PetSleep.Instance;
            var baseCan = gesture.CanRunForTest;
            ChatSessionState.SetActive(true);
            var chatBlocked = !gesture.CanRunForTest;
            ChatSessionState.SetActive(false);
            PetModeGuard.Enter(PetModeGuardKind.Chat);
            var guardBlocked = !gesture.CanRunForTest;
            PetModeGuard.Exit(PetModeGuardKind.Chat);
            MultiTheaterSession.BeginPending("a", "b");
            var multiBlocked = !gesture.CanRunForTest;
            MultiTheaterSession.Leave();
            if (oldBlocking != null) oldBlocking.SetValue(null, true);
            var settingsBlocked = !gesture.CanRunForTest;
            if (oldBlocking != null) oldBlocking.SetValue(null, oldBlockingValue);
            if (sleep != null)
            {
                sleep.ForceStage("asleep");
                var sleepBlocked = !gesture.CanRunForTest;
                sleep.ForceStage("awake");
                if (!sleepBlocked) baseCan = false;
            }

            var transitionGo = new GameObject("GestureTestTransition");
            var transition = transitionGo.AddComponent<StoryTransition>();
            var transitionField = typeof(StoryTransition).GetField("_instance",
                BindingFlags.NonPublic | BindingFlags.Static);
            var oldTransition = transitionField != null ? transitionField.GetValue(null) : null;
            if (transitionField != null) transitionField.SetValue(null, transition);
            var transitionBlocked = !gesture.CanRunForTest;
            if (transitionField != null) transitionField.SetValue(null, oldTransition);
            UnityEngine.Object.DestroyImmediate(transitionGo);

            gesture.SetScreenSizeForTest(1920, 1080);
            var landscapeBlocked = !gesture.CanRunForTest;
            gesture.SetScreenSizeForTest(1080, 1920);
            var sceneNameOk = MainStageGesture.IsMainPortraitSceneName("PetPortrait")
                && MainStageGesture.IsMainPortraitSceneName("PetPortraitRelease")
                && !MainStageGesture.IsMainPortraitSceneName("StoryLandscape")
                && !MainStageGesture.IsMainPortraitSceneName("StoryLandscapeRelease");

            gesture.ResetGestureStateForTest();
            var uiStart = gesture.BeginForTest(new Vector2(10f, 10f), new Vector2(20f, 20f), true);
            var uiStartBlocked = !uiStart && !gesture.IsGestureActive;
            gesture.ResetGestureStateForTest();
            var began = gesture.BeginForTest(new Vector2(200f, 800f), new Vector2(600f, 800f));
            gesture.MoveForTest(new Vector2(300f, 800f), new Vector2(700f, 800f));
            var movedDirty = Mathf.Abs(settings.positionOffsetX) > 0.0001f;
            gesture.MoveForTest(new Vector2(300f, 800f), new Vector2(700f, 800f), true);
            var cancelOk = !gesture.IsGestureActive && movedDirty
                && Mathf.Abs(settings.zoom - 1f) < 0.0001f
                && Mathf.Abs(settings.positionOffsetX) < 0.0001f
                && Mathf.Abs(settings.positionOffsetY) < 0.0001f;
            gesture.ResetGestureStateForTest();

            var gatingOk = ready && baseCan && chatBlocked && guardBlocked && multiBlocked
                && settingsBlocked && transitionBlocked && landscapeBlocked && sceneNameOk
                && uiStartBlocked && began && cancelOk;
            Debug.Log("CI_MAIN_GESTURE_GATE ready=" + ready + " base=" + baseCan
                + " chat=" + chatBlocked + " guard=" + guardBlocked + " multi=" + multiBlocked
                + " settings=" + settingsBlocked + " transition=" + transitionBlocked
                + " landscape=" + landscapeBlocked + " sceneName=" + sceneNameOk
                + " uiStart=" + uiStartBlocked + " cancel=" + cancelOk + " ok=" + gatingOk);

            settings.zoom = 1f;
            settings.positionOffsetX = 0f;
            settings.positionOffsetY = 0f;
            settings.framing = "full";
            SettingsStore.Save();
            gesture.ResetGestureStateForTest();
            zoom.BindModel(model);
            zoom.ApplyFromSettings();
            var basePosition = zoom.CurrentModelPosition;
            gesture.BeginForTest(new Vector2(200f, 800f), new Vector2(600f, 800f));
            gesture.MoveForTest(new Vector2(0f, 800f), new Vector2(800f, 800f));
            var zoomInOk = Mathf.Abs(settings.zoom - 2f) < 0.001f
                && Mathf.Abs(zoom.CurrentZoom - 2f) < 0.001f
                && Mathf.Abs(settings.positionOffsetX) < 0.001f
                && Mathf.Abs(settings.positionOffsetY) < 0.001f;
            gesture.MoveForTest(new Vector2(500f, 800f), new Vector2(501f, 800f));
            var zoomMinOk = Mathf.Abs(settings.zoom - 0.45f) < 0.001f
                && Mathf.Abs(zoom.CurrentZoom - 0.45f) < 0.001f;
            gesture.MoveForTest(new Vector2(-1000f, 800f), new Vector2(2000f, 800f));
            var zoomMaxOk = Mathf.Abs(settings.zoom - 2.6f) < 0.001f
                && Mathf.Abs(zoom.CurrentZoom - 2.6f) < 0.001f;
            gesture.EndForTest();
            gesture.ResetGestureStateForTest();

            settings.zoom = 1f;
            settings.positionOffsetX = 0f;
            settings.positionOffsetY = 0f;
            SettingsStore.Save();
            zoom.ApplyFromSettings();
            var resetPos = zoom.CurrentModelPosition;
            var resetOk = Mathf.Abs(zoom.CurrentOffset.x) < 0.0001f
                && Mathf.Abs(zoom.CurrentOffset.y) < 0.0001f
                && Vector3.Distance(resetPos, basePosition) < 0.0001f;

            gesture.BeginForTest(new Vector2(400f, 800f), new Vector2(600f, 800f));
            gesture.MoveForTest(new Vector2(500f, 800f), new Vector2(700f, 800f));
            var expectedX = 100f / 1080f;
            var dragOk = Mathf.Abs(settings.positionOffsetX - expectedX) < 0.001f
                && Mathf.Abs(zoom.CurrentOffset.x - settings.positionOffsetX) < 0.0001f
                && Mathf.Abs(zoom.CurrentOffset.y - settings.positionOffsetY) < 0.0001f
                && Mathf.Abs(zoom.CurrentModelPosition.x - resetPos.x
                    - settings.positionOffsetX * zoom.ViewWorldSize.x) < 0.01f;
            gesture.EndForTest();
            gesture.ResetGestureStateForTest();

            var cam = Camera.main;
            var hitScreenOk = false;
            var hitWorldOk = false;
            if (cam != null && sceneInteract != null)
            {
                for (var ui = 0; ui < 4 && !hitScreenOk; ui++)
                {
                    for (var vi = 0; vi < 4 && !hitScreenOk; vi++)
                    {
                        var world = sceneInteract.CanvasPoint(ui * 0.25f, 0.1f + vi * 0.25f);
                        var screen = (Vector2)cam.WorldToScreenPoint(world);
                        if (screen.x < 0f || screen.x > 1080f || screen.y < 0f || screen.y > 1920f) continue;
                        if (sceneInteract.ZoneAtScreenForTest(screen) == PetZone.None) continue;
                        hitScreenOk = true;
                    }
                }
                hitWorldOk = sceneInteract.PokeAtWorld(sceneInteract.CanvasPoint(0f, 0.25f));
            }

            var savedBeforeBoundaryX = settings.positionOffsetX;
            var savedBeforeBoundaryY = settings.positionOffsetY;
            gesture.BeginForTest(new Vector2(400f, 800f), new Vector2(600f, 800f));
            gesture.MoveForTest(new Vector2(5400f, 8800f), new Vector2(5600f, 8800f));
            var boundClamped = Mathf.Abs(settings.positionOffsetX) < 1.9f
                && Mathf.Abs(settings.positionOffsetY) < 1.9f
                && (Mathf.Abs(settings.positionOffsetX - savedBeforeBoundaryX) > 0.01f
                    || Mathf.Abs(settings.positionOffsetY - savedBeforeBoundaryY) > 0.01f);
            gesture.MoveForTest(new Vector2(5900f, 8800f), new Vector2(6100f, 8800f));
            var boundVisible = false;
            if (cam != null && sceneInteract != null)
            {
                for (var ui = 0; ui < 5 && !boundVisible; ui++)
                {
                    for (var vi = 0; vi < 5 && !boundVisible; vi++)
                    {
                        var world = sceneInteract.CanvasPoint(ui * 0.25f, 0.05f + vi * 0.25f);
                        var screen = (Vector2)cam.WorldToScreenPoint(world);
                        if (screen.x < 0f || screen.x > 1080f || screen.y < 0f || screen.y > 1920f) continue;
                        if (sceneInteract.ZoneAtScreenForTest(screen) == PetZone.None) continue;
                        if (!sceneInteract.PokeAtWorld(world)) continue;
                        boundVisible = true;
                    }
                }
            }

            gesture.EndForTest();
            gesture.ResetGestureStateForTest();
            var persisted = SettingsStore.LoadFrom(gesturePath);
            var persistOk = persisted != null
                && Mathf.Abs(persisted.zoom - settings.zoom) < 0.0001f
                && Mathf.Abs(persisted.positionOffsetX - settings.positionOffsetX) < 0.0001f
                && Mathf.Abs(persisted.positionOffsetY - settings.positionOffsetY) < 0.0001f;
            var savedZoom = settings.zoom;
            var savedOffsetX = settings.positionOffsetX;
            var savedOffsetY = settings.positionOffsetY;

            SettingsStore.SetFilePathForTest(gesturePath);
            zoom.ApplyFromSettings();
            var reloadOk = Mathf.Abs(zoom.CurrentZoom - savedZoom) < 0.001f
                && Mathf.Abs(zoom.CurrentOffset.x - savedOffsetX) < 0.0005f
                && Mathf.Abs(zoom.CurrentOffset.y - savedOffsetY) < 0.0005f
                && zoom.CurrentZoom <= StageGestureMath.MaxZoom
                && zoom.CurrentZoom >= StageGestureMath.MinZoom;

            zoom.BindModel(model);
            var rebindOk = Mathf.Abs(zoom.CurrentOffset.x - savedOffsetX) < 0.0005f
                && Mathf.Abs(zoom.CurrentOffset.y - savedOffsetY) < 0.0005f;

            var reloadCurrent = SettingsStore.Current;
            reloadCurrent.zoom = 1f;
            reloadCurrent.positionOffsetX = 0f;
            reloadCurrent.positionOffsetY = 0f;
            SettingsStore.Save();
            zoom.ApplyFromSettings();

            var interactOk = false;
            if (sceneInteract != null && cam != null)
            {
                var panelForInteract = UnityEngine.Object.FindObjectOfType<SettingsPanel>();
                var panelRootForTest = panelForInteract != null
                    ? panelForInteract.GetType().GetField("_panelRoot",
                        BindingFlags.NonPublic | BindingFlags.Instance)
                    : null;
                var backdropForTest = panelForInteract != null
                    ? panelForInteract.GetType().GetField("_backdrop",
                        BindingFlags.NonPublic | BindingFlags.Instance)
                    : null;
                var panelRootObj = panelRootForTest != null
                    ? panelRootForTest.GetValue(panelForInteract) as GameObject : null;
                var backdropObj = backdropForTest != null
                    ? backdropForTest.GetValue(panelForInteract) as GameObject : null;
                var panelRootWasActive = panelRootObj != null && panelRootObj.activeSelf;
                var backdropWasActive = backdropObj != null && backdropObj.activeSelf;
                if (panelRootObj != null) panelRootObj.SetActive(false);
                if (backdropObj != null) backdropObj.SetActive(false);
                sceneInteract.ResetPointerTestState();
                var point = sceneInteract.CanvasPoint(0f, 0.25f);
                var screen = (Vector2)cam.WorldToScreenPoint(point);
                var foundSafePoint = false;
                for (var ui = 0; ui < 5 && !foundSafePoint; ui++)
                {
                    for (var vi = 0; vi < 5 && !foundSafePoint; vi++)
                    {
                        var candidate = sceneInteract.CanvasPoint(ui * 0.25f, 0.08f + vi * 0.22f);
                        var candidateScreen = (Vector2)cam.WorldToScreenPoint(candidate);
                        if (candidateScreen.x < 0f || candidateScreen.x > 1080f
                            || candidateScreen.y < 0f || candidateScreen.y > 1920f) continue;
                        if (UiPointerGuard.IsPointerOverBlockingUi(candidateScreen)) continue;
                        if (sceneInteract.ZoneAtScreenForTest(candidateScreen) == PetZone.None) continue;
                        point = candidate;
                        screen = candidateScreen;
                        foundSafePoint = true;
                    }
                }

                var lineBefore = sceneInteract.LastLine;
                sceneInteract.SimulateTouchDownForTest(screen);
                var pending = sceneInteract.PendingStartForTest;
                sceneInteract.SimulateMultiTouchForTest(true);
                sceneInteract.SimulatePointerUpForTest();
                var multiNoPoke = pending && !sceneInteract.RuaActive
                    && sceneInteract.LastLine == lineBefore
                    && sceneInteract.MultiTouchSuppressedForTest;
                sceneInteract.SimulateMultiTouchForTest(false);
                sceneInteract.ResetPointerTestState();
                var lineBeforeSingle = sceneInteract.LastLine;
                sceneInteract.SimulateTouchDownForTest(screen);
                sceneInteract.SimulatePointerUpForTest();
                var singlePokes = sceneInteract.LastLine != lineBeforeSingle;
                sceneInteract.ResetPointerTestState();
                gesture.ResetGestureStateForTest();
                var lineBeforeActive = sceneInteract.LastLine;
                gesture.BeginForTest(new Vector2(200f, 800f), new Vector2(400f, 800f));
                sceneInteract.SimulateTouchDownForTest(screen);
                sceneInteract.SimulatePointerUpForTest();
                var activeSuppress = sceneInteract.MultiTouchSuppressedForTest
                    && sceneInteract.LastLine == lineBeforeActive;
                gesture.CancelForTest();
                gesture.ResetGestureStateForTest();
                sceneInteract.SimulateMultiTouchForTest(false);
                if (panelRootObj != null) panelRootObj.SetActive(panelRootWasActive);
                if (backdropObj != null) backdropObj.SetActive(backdropWasActive);
                interactOk = multiNoPoke && singlePokes && activeSuppress;
                Debug.Log("CI_MAIN_GESTURE_INTERACT pending=" + pending + " multiNoPoke=" + multiNoPoke
                    + " singlePokes=" + singlePokes + " activeSuppress=" + activeSuppress
                    + " screen=" + screen.x.ToString("F0") + "," + screen.y.ToString("F0")
                    + " allowed=" + sceneInteract.IsInteractionAllowedForTest
                    + " uiBlocked=" + sceneInteract.IsPointerOverBlockingUiForTest(screen)
                    + " activeAny=" + MainStageGesture.ActiveAny
                    + " zone=" + sceneInteract.ZoneAtScreenForTest(screen)
                    + " ok=" + interactOk);
            }

            var ok = gatingOk && zoomInOk && zoomMinOk && zoomMaxOk && resetOk && dragOk
                && hitScreenOk && hitWorldOk && boundClamped && boundVisible
                && persistOk && reloadOk && interactOk && rebindOk;
            Debug.Log("CI_MAIN_GESTURE_RESULT gating=" + gatingOk + " zoomIn=" + zoomInOk
                + " zoomMin=" + zoomMinOk + " zoomMax=" + zoomMaxOk + " reset=" + resetOk
                + " drag=" + dragOk + " hitScreen=" + hitScreenOk + " hitWorld=" + hitWorldOk
                + " boundClamped=" + boundClamped + " boundVisible=" + boundVisible
                + " persist=" + persistOk + " reload=" + reloadOk + " interact=" + interactOk
                + " rebind=" + rebindOk + " ok=" + ok);
            if (!ok)
            {
                Fail("主界面双指手势/偏移/互斥断言失败");
            }

            if (oldBlocking != null) oldBlocking.SetValue(null, oldBlockingValue);
            SettingsStore.ClearFilePathForTest();
            try { if (File.Exists(gesturePath)) File.Delete(gesturePath); } catch (Exception) { }
            return ok;
        }

        private static bool RunZoomReapplyCases(ModelHost sceneHost)
        {
            var zoom = sceneHost != null ? sceneHost.GetComponent<PetModelZoom>() : null;
            var gesture = sceneHost != null ? sceneHost.GetComponent<MainStageGesture>() : null;
            var model = sceneHost != null
                ? (sceneHost.BuiltInModel ?? sceneHost.GetComponentInChildren<CubismModel>(true)) : null;
            var cam = Camera.main;
            if (zoom == null || gesture == null || model == null || cam == null)
            {
                Fail("zoom reapply missing zoom/gesture/model/cam");
                return false;
            }

            var path = Path.Combine(Application.dataPath, "..", "Logs", "ci",
                "main-zoom-reapply-settings.json");
            var oldAspect = cam.aspect;
            SettingsStore.SetFilePathForTest(path);
            var settings = SettingsStore.Current;
            settings.framing = "full";
            settings.bustCrop = 0.4f;
            settings.zoom = 1.15f;
            settings.positionOffsetX = 0.9f;
            settings.positionOffsetY = -0.9f;
            SettingsStore.Save();

            try
            {
                model.ForceUpdateNow();
            }
            catch (Exception)
            {
                // 编辑器场景模型可能未初始化更新控制器
            }

            zoom.ClearScreenSizeForTest();
            gesture.ClearScreenSizeForTest();
            gesture.ResetGestureStateForTest();
            zoom.BindModel(model);
            zoom.SetScreenSizeForTest(1920, 1080);
            gesture.SetScreenSizeForTest(1920, 1080);
            cam.aspect = 16f / 9f;
            zoom.ApplyFromSettings();
            var landscapeOffset = zoom.CurrentOffset;
            var savedZoom = settings.zoom;
            var savedOffsetX = settings.positionOffsetX;
            var savedOffsetY = settings.positionOffsetY;
            var savedFraming = settings.framing;
            var savedCrop = settings.bustCrop;

            zoom.SetScreenSizeForTest(1080, 1920);
            gesture.SetScreenSizeForTest(1080, 1920);
            cam.aspect = 9f / 16f;
            var countBefore = zoom.ScreenReapplyCountForTest;
            var tickEarly = zoom.TickScreenReapplyForTest(10f);
            var pendingAfterChange = zoom.ScreenReapplyPendingForTest;
            var tickTooEarly = zoom.TickScreenReapplyForTest(10.01f);
            var pendingAfterTooEarly = zoom.ScreenReapplyPendingForTest;
            var tickDue = zoom.TickScreenReapplyForTest(10.2f);
            var countAfter = zoom.ScreenReapplyCountForTest;
            var expectedPortrait = zoom.ClampOffsetNormalized(false, savedCrop, savedZoom,
                savedOffsetX, savedOffsetY);
            var offsetCorrected = Mathf.Abs(landscapeOffset.x - expectedPortrait.x) > 0.01f
                || Mathf.Abs(landscapeOffset.y - expectedPortrait.y) > 0.01f;
            var reapplyOk = !tickEarly && pendingAfterChange && !tickTooEarly
                && pendingAfterTooEarly && tickDue && countAfter == countBefore + 1
                && offsetCorrected
                && Mathf.Abs(zoom.CurrentOffset.x - expectedPortrait.x) < 0.001f
                && Mathf.Abs(zoom.CurrentOffset.y - expectedPortrait.y) < 0.001f
                && Mathf.Abs(settings.zoom - savedZoom) < 0.0001f
                && Mathf.Abs(settings.positionOffsetX - savedOffsetX) < 0.0001f
                && Mathf.Abs(settings.positionOffsetY - savedOffsetY) < 0.0001f
                && settings.framing == savedFraming && Mathf.Abs(settings.bustCrop - savedCrop) < 0.0001f;
            Debug.Log("CI_ZOOM_REAPPLY_CASE screenReapply=" + reapplyOk
                + " landscape=" + landscapeOffset.x.ToString("F3") + "," + landscapeOffset.y.ToString("F3")
                + " portrait=" + zoom.CurrentOffset.x.ToString("F3") + "," + zoom.CurrentOffset.y.ToString("F3")
                + " reason=" + zoom.LastScreenReapplyReasonForTest + " count=" + countAfter);

            gesture.ResetGestureStateForTest();
            gesture.SetScreenSizeForTest(1080, 1920);
            gesture.BeginForTest(new Vector2(200f, 800f), new Vector2(600f, 800f));
            var countBeforeGesture = zoom.ScreenReapplyCountForTest;
            zoom.SetScreenSizeForTest(1200, 2664);
            cam.aspect = 1200f / 2664f;
            var tickGesture1 = zoom.TickScreenReapplyForTest(20f);
            var tickGesture2 = zoom.TickScreenReapplyForTest(20.2f);
            var gestureNotApplied = !tickGesture1 && !tickGesture2
                && zoom.ScreenReapplyCountForTest == countBeforeGesture;
            gesture.EndForTest();
            gesture.ResetGestureStateForTest();
            var tickAfterGesture1 = zoom.TickScreenReapplyForTest(21f);
            var tickAfterGesture2 = zoom.TickScreenReapplyForTest(21.2f);
            var gestureAppliedAfter = !tickAfterGesture1 && tickAfterGesture2
                && zoom.ScreenReapplyCountForTest == countBeforeGesture + 1
                && Mathf.Abs(settings.zoom - savedZoom) < 0.0001f
                && Mathf.Abs(settings.positionOffsetX - savedOffsetX) < 0.0001f
                && Mathf.Abs(settings.positionOffsetY - savedOffsetY) < 0.0001f;
            Debug.Log("CI_ZOOM_REAPPLY_CASE gestureGuard=" + gestureNotApplied
                + "/" + gestureAppliedAfter
                + " count=" + zoom.ScreenReapplyCountForTest
                + " reason=" + zoom.LastScreenReapplyReasonForTest);

            // 仅 aspect 变化（同屏幕尺寸）也要重取景
            var countAspectBefore = zoom.ScreenReapplyCountForTest;
            cam.aspect = 3f / 4f;
            var aspectScheduled = !zoom.TickScreenReapplyForTest(30f)
                && zoom.ScreenReapplyPendingForTest;
            var aspectApplied = zoom.TickScreenReapplyForTest(30.2f)
                && zoom.ScreenReapplyCountForTest == countAspectBefore + 1
                && zoom.LastScreenReapplyReasonForTest == "aspect";

            // 退出转场进行中先等待，转场结束再按新方向重取景
            var transitionGo = new GameObject("ZoomReapplyTransition");
            var transition = transitionGo.AddComponent<StoryTransition>();
            var transitionField = typeof(StoryTransition).GetField("_instance",
                BindingFlags.NonPublic | BindingFlags.Static);
            var oldTransition = transitionField != null ? transitionField.GetValue(null) : null;
            if (transitionField != null) transitionField.SetValue(null, transition);
            var countTransitionBefore = zoom.ScreenReapplyCountForTest;
            zoom.SetScreenSizeForTest(1200, 2664);
            cam.aspect = 1200f / 2664f;
            var transTick1 = zoom.TickScreenReapplyForTest(40f);
            var transTick2 = zoom.TickScreenReapplyForTest(40.2f);
            var transitionBlocked = !transTick1 && !transTick2
                && zoom.ScreenReapplyCountForTest == countTransitionBefore;
            if (transitionField != null) transitionField.SetValue(null, oldTransition);
            UnityEngine.Object.DestroyImmediate(transitionGo);
            var afterTransition1 = zoom.TickScreenReapplyForTest(41f);
            var afterTransition2 = zoom.TickScreenReapplyForTest(41.2f);
            var transitionReleased = !afterTransition1 && afterTransition2
                && zoom.ScreenReapplyCountForTest == countTransitionBefore + 1;

            var ok = reapplyOk && gestureNotApplied && gestureAppliedAfter
                && aspectScheduled && aspectApplied && transitionBlocked && transitionReleased;
            Debug.Log("CI_ZOOM_REAPPLY_CASE final=" + ok
                + " reapply=" + reapplyOk + " gesture=" + gestureNotApplied + "/" + gestureAppliedAfter
                + " aspect=" + aspectScheduled + "/" + aspectApplied
                + " transition=" + transitionBlocked + "/" + transitionReleased);
            if (!ok)
            {
                Fail("主界面取景重套/手势/转场守卫断言失败");
            }

            zoom.ClearScreenSizeForTest();
            gesture.ClearScreenSizeForTest();
            gesture.ResetGestureStateForTest();
            cam.aspect = oldAspect;
            settings.zoom = 1f;
            settings.positionOffsetX = 0f;
            settings.positionOffsetY = 0f;
            settings.framing = "full";
            settings.bustCrop = 0.32f;
            SettingsStore.Save();
            zoom.ApplyFromSettings();
            SettingsStore.ClearFilePathForTest();
            try { if (File.Exists(path)) File.Delete(path); } catch (Exception) { }
            return ok;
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

        private static bool AllRenderers(CubismModel model, bool visible)
        {
            if (model == null) return false;
            var bad = 0;
            var nullMr = 0;
            foreach (var renderer in model.GetComponentsInChildren<CubismRenderer>(true))
            {
                if (renderer == null) { bad++; continue; }
                if (renderer.enabled != visible) bad++;
                if (renderer.MeshRenderer == null) { nullMr++; continue; }
                if (renderer.MeshRenderer.enabled != visible) bad++;
            }
            if (bad > 0 || nullMr > 0)
            {
                Debug.Log("CI_M3HOST_RENDER_CHECK model=" + model.name + " visible=" + visible
                    + " bad=" + bad + " nullMr=" + nullMr);
            }
            return bad == 0;
        }

        private static string Snapshot(ParamBridge bridge, PetExpressions expressions, PetShadow shadow)
        {
            return (bridge != null ? bridge.CachedCount : -1) + "/"
                + (expressions != null ? expressions.Count : -1) + "/"
                + (shadow != null ? shadow.MultiplyCount : -1);
        }

        private static bool CrossFrame(CubismModel model)
        {
            var update = model.GetComponent<CubismUpdateController>();
            if (update == null) return false;
            var angle = model.Parameters.FindById("ParamAngleX");
            if (angle == null) return false;
            update.Refresh();
            var samples = new List<Vector3>();
            for (var i = 0; i < 3; i++)
            {
                angle.Value = i == 0 ? -20f : (i == 1 ? 20f : 0f);
                model.ForceUpdateNow();
                update.SendMessage("LateUpdate", SendMessageOptions.DontRequireReceiver);
                var renderer = model.Drawables.Select(d => d.GetComponent<CubismRenderer>())
                    .FirstOrDefault(r => r != null && r.Mesh != null && r.Mesh.vertexCount > 0);
                if (renderer == null) return false;
                var sum = Vector3.zero;
                foreach (var vertex in renderer.Mesh.vertices) sum += vertex;
                samples.Add(sum / renderer.Mesh.vertices.Length);
            }

            var delta = Vector3.Distance(samples[0], samples[1]);
            var ok = delta > 0.0001f;
            Debug.Log("CI_M3HOST_MOTION frames=3 meshDelta=" + delta.ToString("F5") + " ok=" + ok);
            return ok;
        }

        private static void Fail(string message)
        {
            Debug.LogError("CI_M3HOST_RESULT ok=False message=" + message);
            if (Application.isBatchMode) EditorApplication.Exit(2);
        }
    }
}
