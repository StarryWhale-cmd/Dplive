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
using Live2D.Cubism.Framework.Motion;
using Live2D.Cubism.Framework.MotionFade;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DeskPet.EditorTools
{
    /// <summary>M5-3：加载器采样数据持有/绑定与销毁清理自检。</summary>
    public static class M5MotionHostSelfTest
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
            public int passed;
            public int failed;
            public List<TestCase> cases = new List<TestCase>();
        }

        private static readonly TestReport Report = new TestReport();

        public static void Run()
        {
            var outDir = Path.Combine(Application.dataPath, "..", "Logs", "ci");
            Directory.CreateDirectory(outDir);
            Report.startedAt = DateTime.UtcNow.ToString("o");
            Report.cases.Clear();

            var root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            var dafeiyu = ResolvePackage("DESKPET_M5_DAFEIYU", Path.Combine(root,
                "Logs", "ci", "m5-model", "dafeiyu", "DeepSeek免费公皮", "DeepSeek"));
            var weian = ResolvePackage("DESKPET_M5_WEIAN", Path.Combine(root,
                "Logs", "ci", "m5-model", "weian", "薇薇安"));
            var noMotion = ResolvePackage("DESKPET_M3_MODEL",
                Path.Combine(root, "Logs", "ci", "m3-model", "import-3a786f7d"));
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (prefab == null || !Directory.Exists(dafeiyu) || !Directory.Exists(weian)
                || !Directory.Exists(noMotion))
            {
                Fail("prefab/package missing prefab=" + (prefab != null)
                    + " dafeiyu=" + Directory.Exists(dafeiyu)
                    + " weian=" + Directory.Exists(weian)
                    + " noMotion=" + Directory.Exists(noMotion));
                return;
            }

            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var instance = UnityEngine.Object.Instantiate(prefab);
            try
            {
                EnsureComponents(instance);
                var host = instance.GetComponent<ModelHost>();
                if (host == null) host = instance.AddComponent<ModelHost>();
                host.CaptureBuiltInControllers();
                var idleMotion = instance.GetComponent<PetIdleMotion>();

                var dafeiyuModel3 = Directory.GetFiles(dafeiyu, "*.model3.json",
                    SearchOption.AllDirectories).First();
                var loaded = host.LoadForTest(dafeiyu, dafeiyuModel3);
                Check("dafeiyu.loaded", "True", loaded.ToString());
                if (!loaded)
                {
                    Fail("大肥鱼加载失败 " + host.LastError);
                    return;
                }

                var model = host.CurrentModel;
                var data = host.CurrentMotionData;
                var binding = model != null ? model.GetComponent<RuntimeMotionBinding>() : null;
                var motionController = model != null ? model.GetComponent<CubismMotionController>() : null;
                var fade = model != null ? model.GetComponent<CubismFadeController>() : null;
                var animator = model != null ? model.GetComponent<Animator>() : null;
                var update = model != null ? model.GetComponent<CubismUpdateController>() : null;
                Check("dafeiyu.data", "8|8|0|True|False",
                    data == null ? "null"
                        : data.RealCount + "|" + data.Count + "|" + data.IdleIndex + "|"
                        + data.HasRealIdle + "|" + data.SyntheticIdle);
                Check("dafeiyu.names", "IDLE|举手切默认手|狗尾草切回默认手|狗尾草切换出来|竖手指切出来动画|竖手指切回默认|脱捕|默认手切举手",
                    data == null ? "null" : JoinNames(data));
                Check("dafeiyu.binding", "True|True|True",
                    (binding != null) + "|" + (binding != null && binding.Data == data)
                    + "|" + (binding != null && binding.Sampler != null));
                Check("dafeiyu.noPlayable", "True|True|True|True",
                    (motionController == null) + "|" + (fade != null && fade.CubismFadeMotionList == null)
                    + "|" + (animator != null && animator.runtimeAnimatorController == null)
                    + "|" + (update != null && update.enabled));
                Check("dafeiyu.idleMotionRuntime", "8|IDLE|IDLE|False|True|True",
                    idleMotion == null ? "null"
                        : idleMotion.ActionCount + "|" + idleMotion.ActionNameAt(0) + "|"
                        + idleMotion.CurrentAction + "|" + idleMotion.IsProceduralIdle + "|"
                        + idleMotion.IsPlaying + "|" + (idleMotion.RuntimeSampler == binding.Sampler));
                Check("dafeiyu.curves", "95|0|0",
                    data == null ? "null"
                        : CountCurves(data) + "|" + data.MissingParameters + "|" + data.UnsupportedCurves);

                var gaze = instance.GetComponent<PetGaze>();
                var gazeStart = typeof(PetGaze).GetMethod("Start",
                    BindingFlags.NonPublic | BindingFlags.Instance);
                gazeStart.Invoke(gaze, null);
                Check("gaze.startAfterBindNoClobber", "True",
                    (gaze.BoundModel == host.CurrentModel).ToString());
                gaze.SetGazeForTest(new Vector2(0.8f, 0.4f), false);
                gaze.ApplyFrameExternalForTest(Time.unscaledTime + 5f);
                var eyeX = instance.GetComponent<ParamBridge>().Get("ParamEyeBallX");
                Check("gaze.externalEyeWrite", "True|0.80",
                    (Mathf.Abs(eyeX - 0.8f) < 0.02f) + "|" + eyeX.ToString("F2"));

                host.DestroyLoadedModel();
                Check("dafeiyu.destroyClears", "True|True",
                    (host.CurrentMotionData == null) + "|" + (idleMotion.RuntimeSampler == null));
                Check("dafeiyu.unloaded", "True", (!host.IsExternalLoaded).ToString());
                data = null;

                var bindingBefore = Resources.FindObjectsOfTypeAll<RuntimeMotionBinding>().Length;
                var clipBefore = Resources.FindObjectsOfTypeAll<AnimationClip>().Length;
                var fadeListBefore = Resources.FindObjectsOfTypeAll<CubismFadeMotionList>().Length;
                var fadeDataBefore = Resources.FindObjectsOfTypeAll<CubismFadeMotionData>().Length;
                var motionCtlBefore = Resources.FindObjectsOfTypeAll<CubismMotionController>().Length;
                for (var i = 0; i < 3; i++)
                {
                    if (!host.LoadForTest(dafeiyu, dafeiyuModel3))
                    {
                        Fail("循环加载失败 " + host.LastError);
                        return;
                    }
                    host.DestroyLoadedModel();
                }
                var bindingAfter = Resources.FindObjectsOfTypeAll<RuntimeMotionBinding>().Length;
                var clipAfter = Resources.FindObjectsOfTypeAll<AnimationClip>().Length;
                var fadeListAfter = Resources.FindObjectsOfTypeAll<CubismFadeMotionList>().Length;
                var fadeDataAfter = Resources.FindObjectsOfTypeAll<CubismFadeMotionData>().Length;
                var motionCtlAfter = Resources.FindObjectsOfTypeAll<CubismMotionController>().Length;
                Debug.Log("CI_M5HOST_MOTION_CLEANUP binding " + bindingBefore + "->" + bindingAfter
                    + " clips " + clipBefore + "->" + clipAfter
                    + " fadeList " + fadeListBefore + "->" + fadeListAfter
                    + " fadeData " + fadeDataBefore + "->" + fadeDataAfter
                    + " motionCtl " + motionCtlBefore + "->" + motionCtlAfter + " loads=3");
                Check("cleanup.binding", "True", (bindingAfter <= bindingBefore).ToString());
                Check("cleanup.clips", "True", (clipAfter <= clipBefore).ToString());
                Check("cleanup.fadeList", "True", (fadeListAfter <= fadeListBefore).ToString());
                Check("cleanup.fadeData", "True", (fadeDataAfter <= fadeDataBefore).ToString());
                Check("cleanup.motionCtl", "True", (motionCtlAfter <= motionCtlBefore).ToString());

                var weianModel3 = Directory.GetFiles(weian, "*.model3.json",
                    SearchOption.AllDirectories).First();
                var weianLoaded = host.LoadForTest(weian, weianModel3);
                Check("weian.loaded", "True", weianLoaded.ToString());
                if (weianLoaded)
                {
                    var wdata = host.CurrentMotionData;
                    var wmodel = host.CurrentModel;
                    var wbinding = wmodel != null ? wmodel.GetComponent<RuntimeMotionBinding>() : null;
                    var wcontroller = wmodel != null ? wmodel.GetComponent<CubismMotionController>() : null;
                    Check("weian.data", "IDLE|Scene1|True|False|0|True",
                        wdata == null ? "null"
                            : JoinNames(wdata) + "|" + wdata.SyntheticIdle + "|" + wdata.HasRealIdle
                            + "|" + wdata.Clips[0].Curves.Count + "|" + wdata.Clips[0].IsSyntheticIdle);
                    Check("weian.binding", "True|True",
                        (wbinding != null && wbinding.Sampler != null) + "|" + (wcontroller == null));
                    Check("weian.idleMotion", "2|IDLE|Scene1|True|IDLE|False",
                        idleMotion == null ? "null"
                            : idleMotion.ActionCount + "|" + idleMotion.ActionNameAt(0) + "|"
                            + idleMotion.ActionNameAt(1) + "|" + idleMotion.IsProceduralIdle + "|"
                            + idleMotion.CurrentAction + "|" + idleMotion.IsPlaying);
                    idleMotion.PlayAction("Scene1");
                    Check("weian.playScene", "Scene1|True|True",
                        idleMotion.CurrentAction + "|" + idleMotion.IsPlaying
                        + "|" + (wbinding.Sampler.ActiveLayerCount == 1));
                    idleMotion.PlayIdle();
                    Check("weian.cancelToIdle", "IDLE|True",
                        idleMotion.CurrentAction + "|" + wbinding.Sampler.IsFading);
                    host.DestroyLoadedModel();
                }

                var noModel3 = Directory.GetFiles(noMotion, "*.model3.json",
                    SearchOption.AllDirectories).First();
                var noLoaded = host.LoadForTest(noMotion, noModel3);
                Check("noMotion.loaded", "True", noLoaded.ToString());
                if (noLoaded)
                {
                    var nmodel = host.CurrentModel;
                    var nbinding = nmodel != null ? nmodel.GetComponent<RuntimeMotionBinding>() : null;
                    var ncontroller = nmodel != null ? nmodel.GetComponent<CubismMotionController>() : null;
                    var nfade = nmodel != null ? nmodel.GetComponent<CubismFadeController>() : null;
                    Check("noMotion.data", "True|True|True|True",
                        (host.CurrentMotionData == null) + "|" + (nbinding == null)
                        + "|" + (ncontroller == null) + "|" + (nfade != null && nfade.CubismFadeMotionList == null));
                    Check("noMotion.procedural", "True|True|0",
                        (idleMotion != null && idleMotion.IsProceduralIdle)
                        + "|" + (idleMotion != null && idleMotion.RuntimeSampler == null)
                        + "|" + (idleMotion != null ? idleMotion.ActionCount : -1));
                    host.DestroyLoadedModel();
                }

                BindingCases(Report, prefab, dafeiyu, weian, noMotion);
                ColdStartBindingCases(Report, dafeiyu);

                Debug.Log("CI_M5HOST_SELFTEST_TOTAL passed=" + Report.passed
                    + " failed=" + Report.failed);
            }
            catch (Exception e)
            {
                AddCase("exception", "no exception", e.GetType().Name + ": " + e.Message, false);
                Debug.LogException(e);
            }
            finally
            {
                if (instance != null)
                {
                    var host = instance.GetComponent<ModelHost>();
                    if (host != null) host.DestroyLoadedModel();
                    UnityEngine.Object.DestroyImmediate(instance);
                }
            }

            Report.finishedAt = DateTime.UtcNow.ToString("o");
            Report.passed = 0;
            Report.failed = 0;
            foreach (var item in Report.cases)
            {
                if (item.pass) Report.passed++;
                else Report.failed++;
            }
            var jsonPath = Path.Combine(outDir, "m5-motion-host-selftest.json");
            File.WriteAllText(jsonPath, JsonUtility.ToJson(Report, true), new UTF8Encoding(false));
            Debug.Log("CI_M5HOST_SELFTEST json=" + jsonPath
                + " total=" + Report.cases.Count
                + " passed=" + Report.passed + " failed=" + Report.failed);
            if (Report.failed > 0)
            {
                foreach (var item in Report.cases)
                {
                    if (item.pass) continue;
                    Debug.LogError("CI_M5HOST_FAIL " + item.name
                        + " expected=" + item.expected + " actual=" + item.actual);
                }
                if (Application.isBatchMode) EditorApplication.Exit(2);
                return;
            }
            Debug.Log("CI_M5HOST_RESULT ok=True");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }

        private static void BindingCases(TestReport report, GameObject prefab,
            string dafeiyu, string weian, string noMotion)
        {
            var idleClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(
                "Assets/Live2D/Model/DaFeiYu/Animation/IDLE.anim");
            var clipField = typeof(PetIdleMotion).GetField("_idleClip",
                BindingFlags.NonPublic | BindingFlags.Instance);
            var clipsField = typeof(PetIdleMotion).GetField("_actionClips",
                BindingFlags.NonPublic | BindingFlags.Instance);
            var namesField = typeof(PetIdleMotion).GetField("_actionNames",
                BindingFlags.NonPublic | BindingFlags.Instance);
            var startMethod = typeof(PetIdleMotion).GetMethod("Start",
                BindingFlags.NonPublic | BindingFlags.Instance);

            // 1) 内置序列化字段不被外部绑定修改；Start 后绑定不被覆盖；PlayAutoAction 失败返回 false
            var instance = UnityEngine.Object.Instantiate(prefab);
            try
            {
                EnsureComponents(instance);
                var host = instance.GetComponent<ModelHost>();
                if (host == null) host = instance.AddComponent<ModelHost>();
                host.CaptureBuiltInControllers();
                var idle = instance.GetComponent<PetIdleMotion>();
                clipField.SetValue(idle, idleClip);
                clipsField.SetValue(idle, new[] { idleClip, idleClip });
                namesField.SetValue(idle, new[] { "IDLE", "内置测试" });
                Check("binding.builtinSerializedBefore", "2|内置测试", idle.ActionCount + "|" + idle.ActionNameAt(1));

                var dafeiyuModel3 = Directory.GetFiles(dafeiyu, "*.model3.json",
                    SearchOption.AllDirectories).First();
                Check("binding.loadExternal", "True", host.LoadForTest(dafeiyu, dafeiyuModel3).ToString());
                Check("binding.externalActions", "8|IDLE", idle.ActionCount + "|" + idle.ActionNameAt(0));
                var namesAfter = (string[])namesField.GetValue(idle);
                var clipsAfter = (AnimationClip[])clipsField.GetValue(idle);
                Check("binding.serializedUntouched", "2|内置测试|2",
                    (namesAfter != null ? namesAfter.Length : -1) + "|"
                    + (namesAfter != null && namesAfter.Length > 1 ? namesAfter[1] : "?") + "|"
                    + (clipsAfter != null ? clipsAfter.Length : -1));
                var sampler = idle.RuntimeSampler;
                startMethod.Invoke(idle, null);
                Check("binding.startAfterBindNoOverwrite", "IDLE|True|True|8",
                    idle.CurrentAction + "|" + idle.IsPlaying + "|"
                    + (idle.RuntimeSampler == sampler) + "|" + idle.ActionCount);
                Check("binding.autoMissing", "False|IDLE",
                    idle.PlayAutoAction("不存在", 0.5f) + "|" + idle.CurrentAction);
                Check("binding.autoExist", "True|脱捕",
                    idle.PlayAutoAction("脱捕", 0.5f) + "|" + idle.CurrentAction);
                Check("binding.hasAction", "True|False|False",
                    idle.HasAction("脱捕") + "|" + idle.HasAction("不存在")
                    + "|" + idle.HasAction("IDLE"));
                host.SwitchToBuiltIn();
                Check("binding.builtinRestored", "2|内置测试|IDLE",
                    idle.ActionCount + "|" + idle.ActionNameAt(1) + "|" + idle.CurrentAction);

                // 内置模型动作控制 hold：跳过头部并补程序化头，身体/手臂保持缓存姿势
                var builtInModel = host.CurrentModel;
                var builtInBridge = instance.GetComponent<ParamBridge>();
                var controller = builtInModel != null
                    ? builtInModel.GetComponent<CubismMotionController>() : null;
                if (builtInModel != null && controller == null)
                {
                    controller = builtInModel.gameObject.AddComponent<CubismMotionController>();
                }
                var motionLayersField = typeof(CubismMotionController)
                    .GetField("_motionLayers", BindingFlags.Instance | BindingFlags.NonPublic);
                var layerFinishedField = typeof(CubismMotionLayer)
                    .GetField("_isFinished", BindingFlags.Instance | BindingFlags.NonPublic);
                if (controller != null && motionLayersField != null && layerFinishedField != null)
                {
                    var finishedLayer = new CubismMotionLayer();
                    layerFinishedField.SetValue(finishedLayer, true);
                    motionLayersField.SetValue(controller, new[] { finishedLayer });
                }
                var controlFlagField = typeof(PetIdleMotion)
                    .GetField("_controlActionHeadIdle", BindingFlags.Instance | BindingFlags.NonPublic);
                var currentActionField = typeof(PetIdleMotion)
                    .GetField("<CurrentAction>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
                var lastPoseField = typeof(PetIdleMotion)
                    .GetField("_lastPose", BindingFlags.Instance | BindingFlags.NonPublic);
                var holdPoseField = typeof(PetIdleMotion)
                    .GetField("_holdPose", BindingFlags.Instance | BindingFlags.NonPublic);
                var holdSkipField = typeof(PetIdleMotion)
                    .GetField("_holdSkip", BindingFlags.Instance | BindingFlags.NonPublic);
                var isFaceMethod = typeof(PetIdleMotion)
                    .GetMethod("IsFaceParameter", BindingFlags.Static | BindingFlags.NonPublic);
                var parameters = builtInModel != null ? builtInModel.Parameters : null;
                if (controller != null && builtInBridge != null && parameters != null
                    && parameters.Length > 0 && controlFlagField != null && currentActionField != null
                    && lastPoseField != null && holdPoseField != null
                    && holdSkipField != null && isFaceMethod != null)
                {
                    idle.BindModel(builtInModel, false);
                    var lastPose = new float[parameters.Length];
                    var nonFaceIndex = -1;
                    var nonFaceTarget = 0f;
                    for (var i = 0; i < parameters.Length; i++)
                    {
                        lastPose[i] = parameters[i].Value;
                        var isFace = (bool)isFaceMethod.Invoke(null, new object[] { parameters[i].Id });
                        if (nonFaceIndex < 0 && !isFace && parameters[i].MaximumValue > parameters[i].MinimumValue)
                        {
                            nonFaceIndex = i;
                            nonFaceTarget = Mathf.Lerp(parameters[i].MinimumValue,
                                parameters[i].MaximumValue, 0.73f);
                            lastPose[i] = nonFaceTarget;
                        }
                    }

                    currentActionField.SetValue(idle, "内置测试");
                    controlFlagField.SetValue(idle, true);
                    lastPoseField.SetValue(idle, lastPose);
                    holdPoseField.SetValue(idle, false);
                    holdSkipField.SetValue(idle, null);
                    if (nonFaceIndex >= 0)
                    {
                        builtInBridge.SetRaw(parameters[nonFaceIndex],
                            Mathf.Lerp(parameters[nonFaceIndex].MinimumValue,
                                parameters[nonFaceIndex].MaximumValue, 0.21f));
                    }
                    builtInBridge.TrySet("ParamAngleX", 20f);
                    builtInBridge.TrySet("ParamAngleY", 20f);
                    builtInBridge.TrySet("ParamAngleZ", 20f);
                    idle.ApplyFrame();
                    var holdHeadAlive = Mathf.Abs(builtInBridge.Get("ParamAngleX")) < 8f
                        && Mathf.Abs(builtInBridge.Get("ParamAngleY")) < 8f
                        && Mathf.Abs(builtInBridge.Get("ParamAngleZ")) < 8f;
                    var bodyKept = nonFaceIndex >= 0 && Mathf.Abs(
                        builtInBridge.Get(parameters[nonFaceIndex].Id) - nonFaceTarget) < 0.02f;
                    Check("binding.builtinHoldHeadControl", "True|True|True",
                        (idle.IsManualAction + "|" + holdHeadAlive + "|" + bodyKept).ToString());

                    controlFlagField.SetValue(idle, false);
                    lastPoseField.SetValue(idle, lastPose);
                    holdPoseField.SetValue(idle, false);
                    holdSkipField.SetValue(idle, null);
                    builtInBridge.TrySet("ParamAngleX", 20f);
                    builtInBridge.TrySet("ParamAngleY", 20f);
                    builtInBridge.TrySet("ParamAngleZ", 20f);
                    idle.ApplyFrame();
                    var presetHeadKept = !idle.IsControlActionHeadIdle
                        && Mathf.Abs(builtInBridge.Get("ParamAngleX") - 20f) < 0.05f
                        && Mathf.Abs(builtInBridge.Get("ParamAngleY") - 20f) < 0.05f
                        && Mathf.Abs(builtInBridge.Get("ParamAngleZ") - 20f) < 0.05f;
                    Check("binding.builtinHoldHeadPreset", "True", presetHeadKept.ToString());
                }
                else
                {
                    Check("binding.builtinHoldHeadControl", "True|True|True",
                        "missing controller=" + (controller != null)
                        + " bridge=" + (builtInBridge != null)
                        + " params=" + (parameters != null ? parameters.Length : -1)
                        + " model=" + (builtInModel != null));
                }

                // 2) 外部无 motion3：ActionCount=0、程序化，不读内置序列化名
                var noModel3 = Directory.GetFiles(noMotion, "*.model3.json",
                    SearchOption.AllDirectories).First();
                Check("binding.noMotionLoad", "True", host.LoadForTest(noMotion, noModel3).ToString());
                Check("binding.noMotionExternal", "0|IDLE|True|True",
                    idle.ActionCount + "|" + idle.CurrentAction + "|"
                    + idle.IsProceduralIdle + "|" + (idle.RuntimeSampler == null));
                host.SwitchToBuiltIn();

                // 3) 薇薇安：合成 IDLE + Scene1 手动；PlayIdle 回 IDLE fade
                var weianModel3 = Directory.GetFiles(weian, "*.model3.json",
                    SearchOption.AllDirectories).First();
                Check("binding.weianLoad", "True", host.LoadForTest(weian, weianModel3).ToString());
                Check("binding.weianActions", "2|IDLE|Scene1", idle.ActionCount + "|"
                    + idle.ActionNameAt(0) + "|" + idle.ActionNameAt(1));
                idle.PlayAction("Scene1");
                Check("binding.weianPlayScene", "Scene1|True",
                    idle.CurrentAction + "|" + idle.IsPlaying);
                idle.PlayIdle();
                Check("binding.weianBackIdle", "IDLE|True",
                    idle.CurrentAction + "|" + (idle.RuntimeSampler != null && idle.RuntimeSampler.IsFading));
                host.SwitchToBuiltIn();
            }
            finally
            {
                if (instance != null)
                {
                    var h = instance.GetComponent<ModelHost>();
                    if (h != null) h.DestroyLoadedModel();
                    UnityEngine.Object.DestroyImmediate(instance);
                }
            }

            // 4) 反向启动顺序：PetIdleMotion.Start 先跑，随后 ModelHost 绑定外部
            var instance2 = UnityEngine.Object.Instantiate(prefab);
            try
            {
                EnsureComponents(instance2);
                var host = instance2.GetComponent<ModelHost>();
                if (host == null) host = instance2.AddComponent<ModelHost>();
                host.CaptureBuiltInControllers();
                var idle = instance2.GetComponent<PetIdleMotion>();
                clipField.SetValue(idle, idleClip);
                clipsField.SetValue(idle, new[] { idleClip, idleClip });
                namesField.SetValue(idle, new[] { "IDLE", "内置测试" });
                startMethod.Invoke(idle, null);
                var dafeiyuModel3 = Directory.GetFiles(dafeiyu, "*.model3.json",
                    SearchOption.AllDirectories).First();
                Check("binding.startBeforeLoad", "True", host.LoadForTest(dafeiyu, dafeiyuModel3).ToString());
                Check("binding.startBeforeLoadBound", "8|IDLE|True",
                    idle.ActionCount + "|" + idle.CurrentAction + "|" + idle.IsPlaying);
                var sampler = idle.RuntimeSampler;
                startMethod.Invoke(idle, null);
                Check("binding.startRepeatSafe", "True|8|IDLE",
                    (idle.RuntimeSampler == sampler) + "|" + idle.ActionCount + "|" + idle.CurrentAction);
                host.DestroyLoadedModel();
            }
            finally
            {
                if (instance2 != null)
                {
                    var h = instance2.GetComponent<ModelHost>();
                    if (h != null) h.DestroyLoadedModel();
                    UnityEngine.Object.DestroyImmediate(instance2);
                }
            }
        }

        private static void ColdStartBindingCases(TestReport report, string dafeiyu)
        {
            var model3 = Directory.GetFiles(dafeiyu, "*.model3.json",
                SearchOption.AllDirectories).First();
            ColdStartOrderCase("coldA", dafeiyu, model3, true);
            ColdStartOrderCase("coldB", dafeiyu, model3, false);
        }

        private static void ColdStartOrderCase(string prefix, string packageDir,
            string model3, bool loadBeforeStart)
        {
            var hostGo = new GameObject("ColdHost_" + prefix);
            try
            {
                EnsureColdComponents(hostGo);
                var host = hostGo.AddComponent<ModelHost>();
                host.CaptureBuiltInControllers();
                if (loadBeforeStart)
                {
                    Check(prefix + ".load", "True",
                        host.LoadForTest(packageDir, model3, prefix, prefix).ToString());
                    InvokeStart(hostGo, "PetPokeFx");
                    InvokeStart(hostGo, "PetSleep");
                    InvokeStart(hostGo, "PetShadow");
                    InvokeStart(hostGo, "PetGaze");
                    InvokeStart(hostGo, "PetIdleMotion");
                    InvokeStart(hostGo, "ModelIdlePreview");
                    InvokeStart(hostGo, "PetModelZoom");
                }
                else
                {
                    InvokeStart(hostGo, "PetPokeFx");
                    InvokeStart(hostGo, "PetSleep");
                    InvokeStart(hostGo, "PetShadow");
                    InvokeStart(hostGo, "PetGaze");
                    InvokeStart(hostGo, "PetIdleMotion");
                    InvokeStart(hostGo, "ModelIdlePreview");
                    InvokeStart(hostGo, "PetModelZoom");
                    Check(prefix + ".load", "True",
                        host.LoadForTest(packageDir, model3, prefix, prefix).ToString());
                }

                var model = host.CurrentModel;
                Check(prefix + ".loaded", "True",
                    (host.IsExternalLoaded && host.CurrentId == prefix && model != null).ToString());
                Check(prefix + ".sibling", "True",
                    (model != null && model.transform.parent != hostGo.transform).ToString());
                var poke = hostGo.GetComponent<PetPokeFx>();
                var sleep = hostGo.GetComponent<PetSleep>();
                var shadow = hostGo.GetComponent<PetShadow>();
                var gaze = hostGo.GetComponent<PetGaze>();
                var idle = hostGo.GetComponent<PetIdleMotion>();
                var preview = hostGo.GetComponent<DeskPet.Dev.ModelIdlePreview>();
                var zoom = hostGo.GetComponent<PetModelZoom>();
                var previewModel = typeof(DeskPet.Dev.ModelIdlePreview)
                    .GetField("_model", BindingFlags.NonPublic | BindingFlags.Instance)
                    .GetValue(preview) as CubismModel;
                Check(prefix + ".pokeBound", "True", (poke != null && poke.BoundModel == model).ToString());
                Check(prefix + ".sleepBound", "True", (sleep != null && sleep.BoundModel == model).ToString());
                Check(prefix + ".shadowBound", "True", (shadow != null && shadow.BoundModel == model).ToString());
                Check(prefix + ".gazeBound", "True", (gaze != null && gaze.BoundModel == model).ToString());
                Check(prefix + ".idleBound", "True", (idle != null && idle.BoundModel == model).ToString());
                Check(prefix + ".previewBound", "True", (preview != null && previewModel == model).ToString());
                var zoomRoot = typeof(PetModelZoom)
                    .GetField("_modelRoot", BindingFlags.NonPublic | BindingFlags.Instance)
                    .GetValue(zoom) as Transform;
                Check(prefix + ".zoomBound", "True",
                    (zoom != null && zoomRoot != null && zoomRoot != hostGo.transform
                    && (zoomRoot == model.transform || zoomRoot == model.transform.parent)).ToString());

                var expressions = hostGo.GetComponent<PetExpressions>();
                poke.Trigger(PetZone.Face, 1f);
                Check(prefix + ".pokeFlash", "True|True",
                    (expressions != null && expressions.IsFlashing
                    && !string.IsNullOrEmpty(expressions.FlashName)) + "|" + (poke.BoundModel == model));
                Check(prefix + ".pokeStillBound", "True", (poke.BoundModel == model).ToString());
                Check(prefix + ".sleepStillBound", "True", (sleep.BoundModel == model).ToString());
                Check(prefix + ".shadowStillBound", "True", (shadow.BoundModel == model).ToString());

                var update = typeof(PetSleep).GetMethod("Update",
                    BindingFlags.NonPublic | BindingFlags.Instance);
                var lastTick = typeof(PetSleep).GetField("_lastTick",
                    BindingFlags.NonPublic | BindingFlags.Instance);
                var oldTick = lastTick.GetValue(sleep);
                var ticks = 0;
                Application.LogCallback handler = (condition, stack, type) =>
                {
                    if (condition.IndexOf("CI_SLEEP tick", StringComparison.Ordinal) >= 0) ticks++;
                };
                Application.logMessageReceived += handler;
                try
                {
                    lastTick.SetValue(sleep, Time.unscaledTime - 10f);
                    update.Invoke(sleep, null);
                }
                finally
                {
                    Application.logMessageReceived -= handler;
                    lastTick.SetValue(sleep, oldTick);
                }
                Check(prefix + ".sleepTick", "True", (ticks > 0).ToString());
                host.DestroyLoadedModel();
            }
            catch (Exception e)
            {
                AddCase(prefix + ".exception", "no exception",
                    e.GetType().Name + ": " + e.Message, false);
            }
            finally
            {
                if (hostGo != null) UnityEngine.Object.DestroyImmediate(hostGo);
            }
        }

        private static void InvokeStart(GameObject root, string typeName)
        {
            var type = typeof(ModelHost).Assembly.GetType("DeskPet." + typeName)
                ?? typeof(ModelHost).Assembly.GetType("DeskPet.Dev." + typeName);
            if (type == null) return;
            var component = root.GetComponent(type);
            if (component == null)
            {
                component = root.AddComponent(type);
            }
            var start = type.GetMethod("Start", BindingFlags.NonPublic | BindingFlags.Instance);
            if (start != null) start.Invoke(component, null);
        }

        private static void EnsureColdComponents(GameObject root)
        {
            EnsureComponents(root);
            if (root.GetComponent<DeskPet.Dev.ModelIdlePreview>() == null)
            {
                root.AddComponent<DeskPet.Dev.ModelIdlePreview>();
            }
            if (root.GetComponent<PetModelZoom>() == null)
            {
                root.AddComponent<PetModelZoom>();
            }
        }

        private static int CountCurves(RuntimeMotionData data)
        {
            var total = 0;
            for (var i = 0; i < data.Count; i++)
            {
                var clip = data.Clips[i];
                if (clip != null) total += clip.Curves.Count;
            }
            return total;
        }

        private static string JoinNames(RuntimeMotionData data)
        {
            var names = new List<string>();
            for (var i = 0; i < data.Count; i++) names.Add(data.NameAt(i));
            return string.Join("|", names.ToArray());
        }

        private static string ResolvePackage(string envKey, string fallback)
        {
            var env = Environment.GetEnvironmentVariable(envKey);
            return !string.IsNullOrEmpty(env) && Directory.Exists(env) ? env : fallback;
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

        private static void Check(string name, string expected, string actual)
        {
            AddCase(name, expected, actual, expected == actual);
        }

        private static void AddCase(string name, string expected, string actual, bool pass)
        {
            Report.cases.Add(new TestCase { name = name, expected = expected, actual = actual, pass = pass });
        }

        private static void Fail(string message)
        {
            Debug.LogError("CI_M5HOST_RESULT ok=False message=" + message);
            if (Application.isBatchMode) EditorApplication.Exit(2);
        }
    }
}
