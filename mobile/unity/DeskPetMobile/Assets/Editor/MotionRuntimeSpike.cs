using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DeskPet.Import;
using Live2D.Cubism.Core;
using Live2D.Cubism.Framework;
using Live2D.Cubism.Framework.Json;
using Live2D.Cubism.Framework.Motion;
using Live2D.Cubism.Framework.MotionFade;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DeskPet.EditorTools
{
    /// <summary>M5 P0 最小 spike：用外部大肥鱼运行时生成 motion3 clip + fade list，挂控制器播放。</summary>
    public static class MotionRuntimeSpike
    {
        internal const string SessionKey = "DeskPet.M5Spike";
        internal const string ExternalPackageDir = "Logs/ci/m5-model/dafeiyu/DeepSeek免费公皮/DeepSeek";
        internal const string BuiltInPackageDir = "Assets/Live2D/Model/DaFeiYu";
        internal const string Model3File = "大肥鱼.model3.json";

        internal static string PackageDir
        {
            get
            {
                var root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
                var external = Path.Combine(root, ExternalPackageDir);
                return Directory.Exists(external) ? ExternalPackageDir : BuiltInPackageDir;
            }
        }

        [MenuItem("Mobile CI/M5 Motion Runtime Spike")]
        public static void Run()
        {
            Directory.CreateDirectory(Path.Combine(Application.dataPath, "..", "Logs", "ci"));
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            SessionState.SetString(SessionKey, "armed");
            EditorApplication.isPlaying = true;
        }
    }

    [InitializeOnLoad]
    internal static class MotionSpikeSession
    {
        private const int Width = 1080;
        private const int Height = 1920;
        private const string IdleMotion = "Animation/IDLE.motion3.json";
        private const string ExtraMotion = "Animation/脱捕.motion3.json";

        private static readonly List<string> Errors = new List<string>();
        private static readonly List<string> LogErrors = new List<string>();
        private static readonly List<AnimationClip> Clips = new List<AnimationClip>();
        private static readonly List<CubismFadeMotionData> FadeDatas = new List<CubismFadeMotionData>();
        private static readonly List<Monitoring> IdleTrackers = new List<Monitoring>();
        private static readonly List<Monitoring> ExtraTrackers = new List<Monitoring>();
        private static readonly List<Monitoring> PhysicsTrackers = new List<Monitoring>();

        private static bool Started;
        private static bool Phase2Logged;
        private static int ExitCountdown = -1;
        private static int ExitCode;
        private static Camera Cam;
        private static RuntimeLoadedModel Loaded;
        private static CubismMotionController Motion;
        private static CubismFadeController Fade;
        private static CubismUpdateController UpdateCtl;
        private static CubismFadeMotionList FadeList;
        private static AnimationClip IdleClip;
        private static AnimationClip IdleEditorClip;
        private static AnimationClip IdleAssetClip;
        private static AnimationClip ExtraClip;
        private static AnimationClip ExtraEditorClip;
        private static Animator AnimatorRef;
        private static CubismMotion3Json IdleJson;
        private static CubismMotion3Json ExtraJson;
        private static float StartTime;
        private static int Phase;
        private static int ShotIndex;

        private sealed class Monitoring
        {
            public string Id;
            public CubismParameter Param;
            public float Base;
            public float Min;
            public float Max;
            public bool HasBase;
            public bool AnyNan;

            public void ResetBase()
            {
                if (Param == null) return;
                Base = Param.Value;
                Min = Base;
                Max = Base;
                HasBase = true;
            }

            public void Sample()
            {
                if (Param == null) return;
                var v = Param.Value;
                if (float.IsNaN(v) || float.IsInfinity(v)) AnyNan = true;
                if (!HasBase)
                {
                    Base = v;
                    Min = v;
                    Max = v;
                    HasBase = true;
                    return;
                }
                if (v < Min) Min = v;
                if (v > Max) Max = v;
            }

            public float Range
            {
                get { return HasBase ? Max - Min : 0f; }
            }
        }

        static MotionSpikeSession()
        {
            var state = SessionState.GetString(MotionRuntimeSpike.SessionKey, string.Empty);
            if (state == "done")
            {
                ExitCountdown = 0;
                EditorApplication.update += Tick;
                return;
            }
            if (state == "armed" || state == "running")
            {
                EditorApplication.update += Tick;
            }
        }

        private static void Tick()
        {
            if (ExitCountdown >= 0)
            {
                ExitCountdown++;
                if (ExitCountdown > 3)
                {
                    EditorApplication.update -= Tick;
                    EditorApplication.Exit(ExitCode);
                }
                return;
            }

            if (!EditorApplication.isPlaying)
            {
                return;
            }

            if (!Started)
            {
                if (Time.frameCount < 2) return;
                if (!Setup())
                {
                    Finish(2);
                }
                return;
            }

            try
            {
                RunSequence(Time.unscaledTime - StartTime);
            }
            catch (Exception e)
            {
                Errors.Add("运行异常 " + e.GetType().Name + ": " + e.Message);
                Debug.LogError("CI_M5_SPIKE_RUN_FAIL " + e);
                Finish(2);
            }
        }

        private static bool Setup()
        {
            try
            {
                SessionState.SetString(MotionRuntimeSpike.SessionKey, "running");
                Application.logMessageReceived += OnLog;

                var camGo = new GameObject("M5SpikeCamera");
                Cam = camGo.AddComponent<Camera>();
                Cam.orthographic = true;
                Cam.orthographicSize = 1f;
                Cam.clearFlags = CameraClearFlags.SolidColor;
                Cam.backgroundColor = new Color(0.08f, 0.09f, 0.11f, 1f);
                Cam.transform.position = new Vector3(0f, 0f, -10f);
                Cam.transform.rotation = Quaternion.identity;
                Cam.aspect = (float)Width / Height;

                var packageDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", MotionRuntimeSpike.PackageDir));
                var model3Path = Path.Combine(packageDir, MotionRuntimeSpike.Model3File);
                Debug.Log("CI_M5_SPIKE_PACKAGE dir=" + packageDir);
                Loaded = RuntimeModelLoader.Load(packageDir, model3Path, null, null);
                var model = Loaded.Model;
                model.ForceUpdateNow();
                var bounds = MobileCi.ComputeDrawableBounds(model);
                if (bounds.size.sqrMagnitude > 1e-8f)
                {
                    MobileCi.FrameCamera(Cam, Cam.transform, bounds);
                }
                else
                {
                    Cam.orthographicSize = 1.1f;
                }
                Debug.Log("CI_M5_SPIKE_FIT bounds=" + bounds.size.x.ToString("F3") + "x" + bounds.size.y.ToString("F3")
                    + " ortho=" + Cam.orthographicSize.ToString("F3")
                    + " drawables=" + model.Drawables.Length + " params=" + model.Parameters.Length);

                var go = model.gameObject;
                var animator = go.GetComponent<Animator>();
                AnimatorRef = animator;
                Fade = go.GetComponent<CubismFadeController>();
                UpdateCtl = go.GetComponent<CubismUpdateController>();
                var store = go.GetComponent<CubismParameterStore>();
                var existingMotion = go.GetComponent<CubismMotionController>();
                Debug.Log("CI_M5_SPIKE_COMPONENTS_BEFORE animator=" + (animator != null)
                    + " animatorController=" + (animator != null && animator.runtimeAnimatorController != null)
                    + " fade=" + (Fade != null)
                    + " fadeList=" + (Fade != null && Fade.CubismFadeMotionList != null)
                    + " motion=" + (existingMotion != null)
                    + " update=" + (UpdateCtl != null)
                    + " parameterStore=" + (store != null)
                    + " physics=" + (go.GetComponent<Live2D.Cubism.Framework.Physics.CubismPhysicsController>() != null));

                if (animator == null || Fade == null || UpdateCtl == null || store == null)
                {
                    Errors.Add("缺少 Animator/Fade/Update/ParameterStore 基础组件");
                    return false;
                }

                IdleJson = LoadMotion(IdleMotion);
                ExtraJson = LoadMotion(ExtraMotion);
                if (IdleJson == null || ExtraJson == null)
                {
                    Errors.Add("motion3 解析失败");
                    return false;
                }

                var fadeMotionDataList = new List<CubismFadeMotionData>();
                var instanceIds = new List<int>();
                IdleClip = AddClip(IdleJson, "IDLE", IdleMotion, fadeMotionDataList, instanceIds, out IdleEditorClip);
                ExtraClip = AddClip(ExtraJson, "脱捕", ExtraMotion, fadeMotionDataList, instanceIds, out ExtraEditorClip);
                if (IdleClip == null || ExtraClip == null)
                {
                    return false;
                }

                IdleAssetClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(
                    "Assets/Live2D/Model/DaFeiYu/Animation/IDLE.anim");
                if (IdleAssetClip != null)
                {
                    var assetEventId = -1;
                    foreach (var ev in IdleAssetClip.events)
                    {
                        if (ev.functionName == "InstanceId") assetEventId = ev.intParameter;
                    }
                    var assetFade = CubismFadeMotionData.CreateInstance(IdleJson, IdleMotion, IdleAssetClip.length);
                    fadeMotionDataList.Add(assetFade);
                    instanceIds.Add(assetEventId);
                    FadeDatas.Add(assetFade);
                    Debug.Log("CI_M5_SPIKE_ASSET_CLIP len=" + IdleAssetClip.length.ToString("F3")
                        + " legacy=" + IdleAssetClip.legacy
                        + " events=" + IdleAssetClip.events.Length
                        + " curves=" + AnimationUtility.GetCurveBindings(IdleAssetClip).Length
                        + " eventId=" + assetEventId);
                }
                else
                {
                    Errors.Add("找不到内置 IDLE.anim 对照");
                }

                FadeList = ScriptableObject.CreateInstance<CubismFadeMotionList>();
                FadeList.name = "M5SpikeFadeMotionList";
                FadeList.MotionInstanceIds = instanceIds.ToArray();
                FadeList.CubismFadeMotionObjects = fadeMotionDataList.ToArray();

                // OnEnable 立刻读 FadeMotionList，必须先赋值再 AddComponent。
                Fade.CubismFadeMotionList = FadeList;
                Motion = go.AddComponent<CubismMotionController>();
                Fade.Refresh();
                UpdateCtl.Refresh();

                var fadeStates = Motion.GetFadeStates();
                Debug.Log("CI_M5_SPIKE_CONTROLLERS_AFTER motion=" + (Motion != null)
                    + " layerCount=" + Motion.LayerCount
                    + " fadeStates=" + (fadeStates != null ? fadeStates.Length : 0)
                    + " fadeListIds=" + string.Join(",", Array.ConvertAll(FadeList.MotionInstanceIds, i => i.ToString()))
                    + " fadeCount=" + FadeList.CubismFadeMotionObjects.Length
                    + " animatorEnabled=" + animator.enabled
                    + " animatorActive=" + animator.isActiveAndEnabled
                    + " animatorCulling=" + animator.cullingMode);

                BuildTrackers(IdleJson, IdleTrackers);
                BuildTrackers(ExtraJson, ExtraTrackers);
                foreach (var id in new[]
                {
                    "AngleX", "AngleY", "AngleZ", "PositionX", "PositionZ",
                    "SideHairX1", "SideHairX2", "FrontHairX1", "FrontHairX2", "SkirtX1", "SkirtX2"
                })
                {
                    var p = model.Parameters.FindById(id);
                    if (p != null) PhysicsTrackers.Add(new Monitoring { Id = id, Param = p });
                }

                LogCurveCheck("runtime", IdleClip);
                LogCurveCheck("editor", IdleEditorClip);
                var shock = model.Parameters.FindById("ShockR");
                if (shock != null)
                {
                    var baseShock = shock.Value;
                    try
                    {
                        IdleClip.SampleAnimation(go, 0.1f);
                        Debug.Log("CI_M5_SPIKE_SAMPLE runtime shock=" + shock.Value.ToString("F3") + " base=" + baseShock.ToString("F3"));
                    }
                    catch (Exception e)
                    {
                        Debug.Log("CI_M5_SPIKE_SAMPLE runtime fail=" + e.GetType().Name + ": " + e.Message);
                    }
                    shock.Value = baseShock;
                    try
                    {
                        IdleEditorClip.SampleAnimation(go, 0.1f);
                        Debug.Log("CI_M5_SPIKE_SAMPLE editor shock=" + shock.Value.ToString("F3") + " base=" + baseShock.ToString("F3"));
                    }
                    catch (Exception e)
                    {
                        Debug.Log("CI_M5_SPIKE_SAMPLE editor fail=" + e.GetType().Name + ": " + e.Message);
                    }
                    shock.Value = baseShock;
                }
                LogTrackers("idle_base", IdleTrackers);
                LogTrackers("physics_base", PhysicsTrackers);
                Capture("m5-spike-before.png");
                StartTime = Time.unscaledTime;
                Started = true;
                return true;
            }
            catch (Exception e)
            {
                Errors.Add("Setup 异常 " + e.GetType().Name + ": " + e.Message);
                Debug.LogError("CI_M5_SPIKE_SETUP_FAIL " + e);
                return false;
            }
        }

        private static CubismMotion3Json LoadMotion(string relative)
        {
            var packageDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", MotionRuntimeSpike.PackageDir));
            var path = Path.Combine(packageDir, relative.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path))
            {
                Errors.Add("缺少 motion3：" + relative);
                return null;
            }
            var text = File.ReadAllText(path, Encoding.UTF8);
            CubismMotion3Json json;
            try
            {
                json = CubismMotion3Json.LoadFrom(text);
            }
            catch (Exception e)
            {
                Errors.Add("LoadFrom 异常 " + relative + " " + e.GetType().Name + ": " + e.Message);
                return null;
            }
            if (json == null || json.Meta.Duration <= 0f || json.Curves == null)
            {
                Errors.Add("motion3 内容无效：" + relative);
                return null;
            }
            Debug.Log("CI_M5_SPIKE_JSON file=" + relative
                + " version=" + json.Version
                + " duration=" + json.Meta.Duration.ToString("F3")
                + " fps=" + json.Meta.Fps.ToString("F1")
                + " loop=" + json.Meta.Loop
                + " restrictedBezier=" + json.Meta.AreBeziersRestricted
                + " curves=" + json.Curves.Length
                + " metaFadeIn=" + json.Meta.FadeInTime.ToString("F2")
                + " metaFadeOut=" + json.Meta.FadeOutTime.ToString("F2"));
            return json;
        }

        private static void LogCurveCheck(string tag, AnimationClip clip)
        {
            var bindings = AnimationUtility.GetCurveBindings(clip);
            for (var i = 0; i < bindings.Length && i < 2; i++)
            {
                var b = bindings[i];
                var curve = AnimationUtility.GetEditorCurve(clip, b);
                Debug.Log("CI_M5_SPIKE_CURVE " + tag + " i=" + i
                    + " path=" + b.path + " type=" + b.type.Name + " prop=" + b.propertyName
                    + " keys=" + (curve != null ? curve.length : -1)
                    + " v01=" + (curve != null ? curve.Evaluate(0.1f).ToString("F3") : "?")
                    + " v05=" + (curve != null ? curve.Evaluate(0.5f).ToString("F3") : "?"));
            }
        }

        private static AnimationClip AddClip(CubismMotion3Json json, string name, string relative,
            List<CubismFadeMotionData> fadeDatas, List<int> instanceIds, out AnimationClip editorClipOut)
        {
            var runtimeClip = BuildRuntimeClip(json, name);
            var instanceId = runtimeClip.GetInstanceID();
            runtimeClip.AddEvent(new AnimationEvent
            {
                time = 0f,
                functionName = "InstanceId",
                intParameter = instanceId,
                messageOptions = SendMessageOptions.DontRequireReceiver
            });

            var editorClip = json.ToAnimationClip(false, false, false, null);
            editorClip.name = name + "_EditorPath";
            var editorId = editorClip.GetInstanceID();
            editorClip.AddEvent(new AnimationEvent
            {
                time = 0f,
                functionName = "InstanceId",
                intParameter = editorId,
                messageOptions = SendMessageOptions.DontRequireReceiver
            });

            var clip = runtimeClip;
            var clipId = instanceId;
            Debug.Log("CI_M5_SPIKE_CLIP name=" + name
                + " runtimeLen=" + runtimeClip.length.ToString("F3")
                + " runtimeLegacy=" + runtimeClip.legacy
                + " runtimeEvents=" + runtimeClip.events.Length
                + " runtimeCurves=" + AnimationUtility.GetCurveBindings(runtimeClip).Length
                + " runtimeFrameRate=" + runtimeClip.frameRate.ToString("F1")
                + " editorLen=" + editorClip.length.ToString("F3")
                + " editorLegacy=" + editorClip.legacy
                + " editorEvents=" + editorClip.events.Length
                + " editorCurves=" + AnimationUtility.GetCurveBindings(editorClip).Length);
            if (runtimeClip.length <= 0.001f || AnimationUtility.GetCurveBindings(runtimeClip).Length == 0)
            {
                Errors.Add(name + " runtime-equivalent clip 长度为 0 或无曲线");
            }

            var fadeData = CubismFadeMotionData.CreateInstance(json, relative, clip.length);
            Debug.Log("CI_M5_SPIKE_FADE name=" + name
                + " fadeIn=" + fadeData.FadeInTime.ToString("F2")
                + " fadeOut=" + fadeData.FadeOutTime.ToString("F2")
                + " length=" + fadeData.MotionLength.ToString("F3")
                + " paramIds=" + fadeData.ParameterIds.Length);
            fadeDatas.Add(fadeData);
            instanceIds.Add(clipId);
            fadeDatas.Add(fadeData);
            instanceIds.Add(editorId);

            Clips.Add(runtimeClip);
            Clips.Add(editorClip);
            FadeDatas.Add(fadeData);
            editorClipOut = editorClip;
            return clip;
        }

        /// <summary>镜像 CubismMotion3Json.ToAnimationClip 的运行时分支（legacy + SetCurve）。</summary>
        private static AnimationClip BuildRuntimeClip(CubismMotion3Json json, string name)
        {
            // SDK 5-r.3 运行时分支写死 legacy=true，CubismMotionController 用 AnimationClipPlayable 会抛
            // "Legacy clips cannot be used in Playables."；这里验证改成非 legacy 的可行性。
            var clip = new AnimationClip
            {
                name = name,
                frameRate = json.Meta.Fps > 0f ? json.Meta.Fps : 60f,
                legacy = false,
                wrapMode = json.Meta.Loop ? WrapMode.Loop : WrapMode.Default
            };
            var added = 0;
            for (var i = 0; i < json.Curves.Length; i++)
            {
                var curve = json.Curves[i];
                string relativePath;
                Type type;
                string propertyName;
                if (curve.Target == "Parameter")
                {
                    relativePath = "Parameters/" + curve.Id;
                    propertyName = "Value";
                    type = typeof(CubismParameter);
                }
                else if (curve.Target == "PartOpacity")
                {
                    relativePath = "Parts/" + curve.Id;
                    propertyName = "Opacity";
                    type = typeof(CubismPart);
                }
                else
                {
                    Debug.LogWarning("CI_M5_SPIKE_UNSUPPORTED_CURVE target=" + curve.Target + " id=" + curve.Id);
                    continue;
                }

                var animationCurve = new AnimationCurve(
                    CubismMotion3Json.ConvertCurveSegmentsToKeyframes(curve.Segments));
                clip.SetCurve(relativePath, type, propertyName, animationCurve);
                added++;
            }
            Debug.Log("CI_M5_SPIKE_BUILD_CLIP name=" + name + " curvesAdded=" + added
                + " totalCurves=" + json.Curves.Length);
            return clip;
        }

        private static void BuildTrackers(CubismMotion3Json json, List<Monitoring> result)
        {
            var seen = new HashSet<string>();
            foreach (var curve in json.Curves)
            {
                if (curve.Target != "Parameter" || string.IsNullOrEmpty(curve.Id)) continue;
                if (!seen.Add(curve.Id)) continue;
                var param = Loaded.Model.Parameters.FindById(curve.Id);
                if (param == null)
                {
                    Errors.Add("参数缺失：" + curve.Id);
                    continue;
                }
                result.Add(new Monitoring { Id = curve.Id, Param = param });
            }
        }

        private static void PlayClip(AnimationClip clip, int priority, string label, string expectedFadeMotionName)
        {
            Motion.PlayAnimation(clip, 0, priority, true, 1f);
            var states = Motion.GetFadeStates();
            var playing = states != null && states.Length > 0 ? states[0].GetPlayingMotions() : null;
            var found = false;
            string motionLength = "?";
            string fadeIn = "?";
            string fadeOut = "?";
            if (playing != null && playing.Count > 0)
            {
                var last = playing[playing.Count - 1];
                if (last.Motion != null)
                {
                    found = true;
                    motionLength = last.Motion.MotionLength.ToString("F3");
                    fadeIn = last.Motion.FadeInTime.ToString("F2");
                    fadeOut = last.Motion.FadeOutTime.ToString("F2");
                }
            }
            Debug.Log("CI_M5_SPIKE_PLAY label=" + label
                + " playing=" + Motion.IsPlayingAnimation(0)
                + " fadePlaying=" + (playing != null ? playing.Count : 0)
                + " fadeMotionFound=" + found
                + " motionLength=" + motionLength
                + " fadeIn=" + fadeIn
                + " fadeOut=" + fadeOut
                + " expect=" + expectedFadeMotionName);
            if (!Motion.IsPlayingAnimation(0)) Errors.Add(label + " PlayAnimation 未生效");
            if (!found) Errors.Add(label + " 未在 FadeMotionList 找到对应 fade motion");
        }

        private static float AssetIdleRange;
        private static float AssetIdleRange2;
        private static float EditorClipRange;
        private static float RuntimeClipRange;
        private static int PhaseStartFrame;
        private static float SwitchAt;
        private static bool SwitchMidLogged;
        private static int SwitchPlayingMid;
        private static int SwitchPlayingEnd;

        private static int PhaseFrames()
        {
            return Time.frameCount - PhaseStartFrame;
        }

        private static void LogWindow(string name, float elapsed)
        {
            Debug.Log("CI_M5_SPIKE_WINDOW " + name + " frames=" + PhaseFrames()
                + " t=" + elapsed.ToString("F2") + " frame=" + Time.frameCount);
        }

        private static void RunSequence(float elapsed)
        {
            if (Phase == 0 && elapsed >= 0.15f)
            {
                StopAndReset();
                foreach (var t in IdleTrackers) t.ResetBase();
                foreach (var t in PhysicsTrackers) t.ResetBase();
                PlayClip(IdleAssetClip, CubismMotionPriority.PriorityForce, "IDLE_ANIM_ASSET", IdleMotion);
                Phase = 1;
                PhaseStartFrame = Time.frameCount;
            }

            if (Phase == 1)
            {
                foreach (var t in IdleTrackers) t.Sample();
                foreach (var t in PhysicsTrackers) t.Sample();
                if (elapsed >= 1.35f && PhaseFrames() >= 20)
                {
                    LogWindow("asset", elapsed);
                    AssetIdleRange = MaxRange(IdleTrackers);
                    LogTrackers("asset_idle_stats", IdleTrackers);
                    Capture("m5-spike-idle-asset.png");
                    StopAndReset();
                    foreach (var t in IdleTrackers) t.ResetBase();
                    PlayClip(IdleEditorClip, CubismMotionPriority.PriorityForce, "IDLE_EDITOR", IdleMotion);
                    Phase = 2;
                    PhaseStartFrame = Time.frameCount;
                }
                return;
            }

            if (Phase == 2)
            {
                foreach (var t in IdleTrackers) t.Sample();
                foreach (var t in PhysicsTrackers) t.Sample();
                if (elapsed >= 2.55f && PhaseFrames() >= 20)
                {
                    LogWindow("editor", elapsed);
                    EditorClipRange = MaxRange(IdleTrackers);
                    LogTrackers("editor_idle_stats", IdleTrackers);
                    Capture("m5-spike-idle-editor.png");
                    StopAndReset();
                    foreach (var t in IdleTrackers) t.ResetBase();
                    foreach (var t in PhysicsTrackers) t.ResetBase();
                    PlayClip(IdleClip, CubismMotionPriority.PriorityForce, "IDLE_RUNTIME", IdleMotion);
                    Phase = 3;
                    PhaseStartFrame = Time.frameCount;
                }
                return;
            }

            if (Phase == 3)
            {
                foreach (var t in IdleTrackers) t.Sample();
                foreach (var t in PhysicsTrackers) t.Sample();
                if (elapsed >= 3.3f && !Phase2Logged && PhaseFrames() >= 10)
                {
                    Phase2Logged = true;
                    var shock = Loaded.Model.Parameters.FindById("ShockR");
                    var before = shock != null ? shock.Value : -999f;
                    AnimatorRef.Update(0.1f);
                    var after = shock != null ? shock.Value : -999f;
                    Debug.Log("CI_M5_SPIKE_MANUAL_ANIMATOR before=" + before.ToString("F3")
                        + " after=" + after.ToString("F3"));
                }
                if (elapsed >= 3.75f && PhaseFrames() >= 20)
                {
                    LogWindow("runtime", elapsed);
                    RuntimeClipRange = MaxRange(IdleTrackers);
                    LogTrackers("runtime_idle_stats", IdleTrackers);
                    LogTrackers("runtime_idle_physics", PhysicsTrackers);
                    Capture("m5-spike-idle-runtime.png");
                    foreach (var t in ExtraTrackers) t.ResetBase();
                    foreach (var t in PhysicsTrackers) t.ResetBase();
                    PlayClip(ExtraClip, CubismMotionPriority.PriorityForce, "脱捕_SWITCH", ExtraMotion);
                    SwitchAt = elapsed;
                    Phase = 4;
                    PhaseStartFrame = Time.frameCount;
                }
                return;
            }

            if (Phase == 4)
            {
                foreach (var t in ExtraTrackers) t.Sample();
                foreach (var t in PhysicsTrackers) t.Sample();
                if (elapsed >= SwitchAt + 0.35f && !SwitchMidLogged)
                {
                    SwitchMidLogged = true;
                    var states = Motion.GetFadeStates();
                    var playing = states != null && states.Length > 0 ? states[0].GetPlayingMotions() : null;
                    SwitchPlayingMid = playing != null ? playing.Count : -1;
                    Debug.Log("CI_M5_SPIKE_FADE_MID t=" + (elapsed - SwitchAt).ToString("F2")
                        + " playingMotions=" + SwitchPlayingMid);
                }
                if (elapsed >= SwitchAt + 1.6f && PhaseFrames() >= 20)
                {
                    var states = Motion.GetFadeStates();
                    var playing = states != null && states.Length > 0 ? states[0].GetPlayingMotions() : null;
                    SwitchPlayingEnd = playing != null ? playing.Count : -1;
                    Debug.Log("CI_M5_SPIKE_FADE_END t=" + (elapsed - SwitchAt).ToString("F2")
                        + " playingMotions=" + SwitchPlayingEnd);
                    LogWindow("extra", elapsed);
                    LogTrackers("extra_stats", ExtraTrackers);
                    LogTrackers("extra_physics", PhysicsTrackers);
                    Capture("m5-spike-extra.png");
                    Evaluate();
                    Finish(Errors.Count == 0 ? 0 : 2);
                }
            }
        }

        private static void StopAndReset()
        {
            Motion.StopAllAnimation();
            foreach (var t in IdleTrackers)
            {
                if (t.Param != null) t.Param.Value = t.Param.DefaultValue;
            }
            foreach (var t in ExtraTrackers)
            {
                if (t.Param != null) t.Param.Value = t.Param.DefaultValue;
            }
            foreach (var t in PhysicsTrackers)
            {
                if (t.Param != null) t.Param.Value = t.Param.DefaultValue;
            }
        }

        private static void Evaluate()
        {
            var extraMax = MaxRange(ExtraTrackers);
            var physicsMax = MaxRange(PhysicsTrackers);
            var anyNan = AnyNan(IdleTrackers) || AnyNan(ExtraTrackers) || AnyNan(PhysicsTrackers);
            var assetOk = AssetIdleRange > 0.01f;
            var editorOk = EditorClipRange > 0.01f;
            var runtimeOk = RuntimeClipRange > 0.01f;
            var extraOk = extraMax > 0.01f;
            var physicsOk = physicsMax > 0.0001f;
            Debug.Log("CI_M5_SPIKE_RESULT assetIdleRange=" + AssetIdleRange.ToString("F4")
                + " editorClipRange=" + EditorClipRange.ToString("F4")
                + " runtimeClipRange=" + RuntimeClipRange.ToString("F4")
                + " extraParamRange=" + extraMax.ToString("F4")
                + " physicsRange=" + physicsMax.ToString("F5")
                + " nan=" + anyNan
                + " assetOk=" + assetOk + " editorOk=" + editorOk + " runtimeOk=" + runtimeOk
                + " extraOk=" + extraOk + " physicsOk=" + physicsOk
                + " fadeMid=" + SwitchPlayingMid + " fadeEnd=" + SwitchPlayingEnd
                + " logErrors=" + LogErrors.Count
                + " errors=" + Errors.Count);
            if (!runtimeOk) Errors.Add("runtime clip 单动作播放后 IDLE 参数无变化");
            if (!extraOk) Errors.Add("脱捕 播放后参数无变化");
            if (anyNan) Errors.Add("参数出现 NaN/Inf");
            if (LogErrors.Count > 0) Errors.Add("播放期间有错误日志：" + string.Join(" | ", LogErrors.ToArray()));
        }

        private static float MaxRange(List<Monitoring> list)
        {
            var max = 0f;
            foreach (var t in list)
            {
                if (t.Range > max) max = t.Range;
            }
            return max;
        }

        private static bool AnyNan(List<Monitoring> list)
        {
            foreach (var t in list)
            {
                if (t.AnyNan) return true;
            }
            return false;
        }

        private static void LogTrackers(string prefix, List<Monitoring> list)
        {
            var parts = new List<string>();
            foreach (var t in list)
            {
                if (t.Param == null) continue;
                var always = t.Id.StartsWith("Angle") || t.Id.StartsWith("Position")
                    || t.Id.StartsWith("SideHair") || t.Id.StartsWith("FrontHair")
                    || t.Id.StartsWith("Skirt");
                if (t.Range < 0.0001f && !always) continue;
                parts.Add(t.Id + "=" + t.Base.ToString("F3")
                    + "[" + t.Min.ToString("F3") + ".." + t.Max.ToString("F3") + "]");
            }
            Debug.Log("CI_M5_SPIKE_TRACK " + prefix + " " + string.Join(" ", parts.ToArray()));
        }

        private static void Capture(string fileName)
        {
            var path = Path.Combine(MobileCi.CiOutDir, fileName);
            RenderTexture rt = null;
            Texture2D tex = null;
            var previous = Cam.targetTexture;
            var previousActive = RenderTexture.active;
            try
            {
                rt = RenderTexture.GetTemporary(Width, Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                Cam.targetTexture = rt;
                Cam.Render();
                RenderTexture.active = rt;
                tex = new Texture2D(Width, Height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
                tex.Apply(false);
                var png = tex.EncodeToPNG();
                File.WriteAllBytes(path, png);
                var nonBg = CountNonBackground(tex);
                ShotIndex++;
                Debug.Log("CI_M5_SPIKE_SHOT file=" + fileName + " bytes=" + png.Length
                    + " nonBg=" + nonBg + " size=" + Width + "x" + Height);
            }
            catch (Exception e)
            {
                Errors.Add("截图失败 " + fileName + " " + e.GetType().Name + ": " + e.Message);
            }
            finally
            {
                RenderTexture.active = previousActive;
                Cam.targetTexture = previous;
                if (rt != null) RenderTexture.ReleaseTemporary(rt);
                if (tex != null) UnityEngine.Object.Destroy(tex);
            }
        }

        private static int CountNonBackground(Texture2D tex)
        {
            var pixels = tex.GetPixels32();
            var bg = pixels[0];
            var count = 0;
            foreach (var p in pixels)
            {
                if (Mathf.Abs(p.r - bg.r) + Mathf.Abs(p.g - bg.g) + Mathf.Abs(p.b - bg.b) > 18)
                {
                    count++;
                }
            }
            return count;
        }

        private static void OnLog(string condition, string stackTrace, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
            {
                LogErrors.Add(type + ": " + condition);
            }
        }

        private static void Finish(int code)
        {
            ExitCode = code;
            var summary = new StringBuilder();
            summary.Append("{\n");
            summary.Append("  \"ok\": ").Append(ExitCode == 0 ? "true" : "false").Append(",\n");
            summary.Append("  \"errors\": [");
            for (var i = 0; i < Errors.Count; i++)
            {
                if (i > 0) summary.Append(", ");
                summary.Append('"').Append(Errors[i].Replace("\\", "\\\\").Replace("\"", "\\\"")).Append('"');
            }
            summary.Append("],\n");
            summary.Append("  \"idleParamRange\": ").Append(MaxRange(IdleTrackers).ToString("F4", System.Globalization.CultureInfo.InvariantCulture)).Append(",\n");
            summary.Append("  \"extraParamRange\": ").Append(MaxRange(ExtraTrackers).ToString("F4", System.Globalization.CultureInfo.InvariantCulture)).Append(",\n");
            summary.Append("  \"physicsRange\": ").Append(MaxRange(PhysicsTrackers).ToString("F5", System.Globalization.CultureInfo.InvariantCulture)).Append(",\n");
            summary.Append("  \"shots\": ").Append(ShotIndex).Append("\n");
            summary.Append("}\n");
            Directory.CreateDirectory(MobileCi.CiOutDir);
            File.WriteAllText(Path.Combine(MobileCi.CiOutDir, "m5-spike.json"), summary.ToString(), new UTF8Encoding(false));
            Debug.Log("CI_M5_SPIKE_DONE ok=" + (ExitCode == 0)
                + " errors=" + Errors.Count
                + (Errors.Count > 0 ? " msg=" + string.Join(" | ", Errors.ToArray()) : string.Empty));

            Cleanup();
            Application.logMessageReceived -= OnLog;
            SessionState.SetString(MotionRuntimeSpike.SessionKey, "done");
            EditorApplication.isPlaying = false;
            ExitCountdown = 0;
        }

        private static void Cleanup()
        {
            if (Loaded == null) return;
            try
            {
                if (Motion != null) Motion.enabled = false;
                if (Fade != null)
                {
                    Fade.enabled = false;
                    Fade.CubismFadeMotionList = null;
                }
                if (Loaded.Model != null)
                {
                    var expr = Loaded.Model.GetComponent<Live2D.Cubism.Framework.Expression.CubismExpressionController>();
                    if (expr != null) expr.ExpressionsList = null;
                }
                if (Loaded.Root != null) UnityEngine.Object.Destroy(Loaded.Root);
                foreach (var t in Loaded.Textures) if (t != null) UnityEngine.Object.Destroy(t);
                if (Loaded.MaskTexture != null) UnityEngine.Object.Destroy(Loaded.MaskTexture);
                if (Loaded.ExpressionList != null) UnityEngine.Object.Destroy(Loaded.ExpressionList);
                foreach (var d in Loaded.ExpressionData) if (d != null) UnityEngine.Object.Destroy(d);
                if (FadeList != null) UnityEngine.Object.Destroy(FadeList);
                foreach (var d in FadeDatas) if (d != null) UnityEngine.Object.Destroy(d);
                foreach (var c in Clips) if (c != null) UnityEngine.Object.Destroy(c);
            }
            catch (Exception e)
            {
                Debug.LogWarning("CI_M5_SPIKE_CLEANUP_WARN " + e.GetType().Name + ": " + e.Message);
            }
        }
    }
}
