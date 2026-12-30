using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using DeskPet;
using DeskPet.Dev;
using DeskPet.Import;
using DeskPet.Story;
using Live2D.Cubism.Core;
using Live2D.Cubism.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace DeskPet.EditorTools
{
    /// <summary>
    /// P3a：Release 场景对自检（无 DaFeiYu 依赖、常驻宿主根/序列化字段清空、StoryView 绑定外部模型、
    /// 无内置宿主驱动与外部 1001 顺序）。不改已保存场景。
    /// </summary>
    public static class ReleaseSceneSelfTest
    {
        public static void Run()
        {
            var outDir = Path.Combine(Application.dataPath, "..", "Logs", "ci");
            Directory.CreateDirectory(outDir);
            var workDir = Path.Combine(outDir, "p3a-release-scenes");
            if (Directory.Exists(workDir)) Directory.Delete(workDir, true);
            Directory.CreateDirectory(workDir);

            var report = new Report { startedAt = DateTime.UtcNow.ToString("o"), workDir = workDir };
            try
            {
                SettingsStore.SetFilePathForTest(Path.Combine(workDir, "settings.json"));
                RunPortrait(report);
                RunStory(report);
                RunStoryTransition(report);
                RunStoryTransitionGuards(report);
            }
            catch (Exception e)
            {
                Check(report, "exception", false, e.GetType().Name + ": " + e.Message + "\n" + e.StackTrace);
            }
            finally
            {
                PetFinalApply.StepObserverForTest = null;
                SettingsStore.ClearFilePathForTest();
                foreach (var model in UnityEngine.Object.FindObjectsOfType<CubismModel>())
                {
                    if (model != null) UnityEngine.Object.DestroyImmediate(model.gameObject);
                }

                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }

            report.finishedAt = DateTime.UtcNow.ToString("o");
            report.total = report.cases.Count;
            report.passed = report.cases.Count(c => c.pass);
            report.failed = report.cases.Count(c => !c.pass);

            var jsonPath = Path.Combine(outDir, "p3a-release-scenes.json");
            File.WriteAllText(jsonPath, JsonUtility.ToJson(report, true), new UTF8Encoding(false));
            Debug.Log("CI_P3A_SCENES_RESULT ok=" + (report.failed == 0)
                + " total=" + report.cases.Count
                + " passed=" + report.passed
                + " failed=" + report.failed
                + " json=" + jsonPath);
            if (report.failed > 0)
            {
                foreach (var item in report.cases)
                {
                    if (!item.pass) Debug.LogError("CI_P3A_SCENES_FAIL " + item.name + " detail=" + item.detail);
                }

                if (Application.isBatchMode) EditorApplication.Exit(2);
                return;
            }

            if (Application.isBatchMode) EditorApplication.Exit(0);
        }

        private static void RunPortrait(Report report)
        {
            var path = MobileCi.ReleasePortraitScenePath;
            CheckSceneDependencies(report, "portrait", path);
            EditorSceneManager.OpenScene(path, OpenSceneMode.Single);

            var host = UnityEngine.Object.FindObjectOfType<ModelHost>();
            var settings = UnityEngine.Object.FindObjectOfType<SettingsPanel>();
            var driver = UnityEngine.Object.FindObjectOfType<ModelHostUpdateDriver>();
            var cubismModels = UnityEngine.Object.FindObjectsOfType<CubismModel>().Length;
            var cubismUpdates = UnityEngine.Object.FindObjectsOfType<CubismUpdateController>().Length;
            var hostSetupOk = host != null && driver != null && cubismModels == 0 && cubismUpdates == 0
                && host.BuiltInModel == null && host.GetComponent<ParamBridge>() != null
                && host.GetComponent<MouthSync>() != null && host.GetComponent<PetGaze>() != null
                && host.GetComponent<PetExpressions>() != null && host.GetComponent<PetIdleMotion>() != null
                && host.GetComponent<PetPokeFx>() != null && host.GetComponent<PetSleep>() != null
                && host.GetComponent<PetShadow>() != null && host.GetComponent<PetInteract>() != null
                && host.GetComponent<PetFinalApply>() != null && host.GetComponent<PetModelZoom>() != null
                && host.GetComponent<PetIdleActions>() != null
                && host.GetComponent<ModelIdlePreview>() != null
                && host.GetComponent<PetController>() != null && host.GetComponent<PetChatter>() != null;
            Check(report, "portrait.host", hostSetupOk,
                "host=" + (host != null) + " driver=" + (driver != null)
                + " cubismModels=" + cubismModels + " cubismUpdates=" + cubismUpdates
                + " builtInNull=" + (host != null && host.BuiltInModel == null));
            if (host == null || driver == null || settings == null)
            {
                return;
            }

            var serializedOk = ObjNotNull(settings, "_panelRoot") && ObjNotNull(settings, "_backdrop")
                && ObjNotNull(settings, "_openButton") && ObjNotNull(settings, "_font")
                && ObjNotNull(settings, "_interact") && ObjNotNull(settings, "_bubble")
                && ObjNotNull(settings, "_idle") && ObjNotNull(settings, "_mouth")
                && ObjNotNull(settings, "_expressions") && ObjNotNull(settings, "_idleMotion")
                && ObjNotNull(settings, "_chatter") && ObjNotNull(settings, "_modelZoom")
                && ObjNull(settings, "_modelRoot") && StringEmpty(settings, "_modelFile")
                && ObjNull(host, "_builtInModel")
                && ObjNull(host.GetComponent<PetInteract>(), "_modelRoot")
                && ObjNull(host.GetComponent<PetModelZoom>(), "_modelRoot")
                && ObjNotNull(driver, "_finalApply");
            var motion = host.GetComponent<PetIdleMotion>();
            var motionSerialized = new SerializedObject(motion);
            var clips = motionSerialized.FindProperty("_actionClips");
            var names = motionSerialized.FindProperty("_actionNames");
            var motionClear = ObjNull(motion, "_idleClip") && ObjNull(motion, "_controller")
                && (clips == null || clips.arraySize == 0)
                && (names == null || names.arraySize == 0);
            Check(report, "portrait.serialized", serializedOk && motionClear,
                "settingsRefs=" + serializedOk + " motionClear=" + motionClear
                + " actions=" + (names != null ? names.arraySize : -1));

            var settingsTemp = SettingsStore.Current;
            settingsTemp.activeModelId = string.Empty;
            var captured = host.CaptureBuiltInControllers();
            var active = host.TryLoadActive();
            host.EnsureHostUpdateDriver();
            driver.Resolve();
            var driverOrder = GetDefaultOrder(typeof(ModelHostUpdateDriver));
            var emptyOk = captured && !active && host.IsEmptyState && host.CurrentDisplayName == "无模型"
                && driver.IsHostDriven && driverOrder < 0
                && UnityEngine.Object.FindObjectsOfType<ModelHostUpdateDriver>().Length == 1;
            Check(report, "portrait.emptyState", emptyOk,
                "captured=" + captured + " active=" + active + " display=" + host.CurrentDisplayName
                + " driver=" + driver.IsHostDriven + " order=" + driverOrder);

            var package = ResolvePackage();
            var model3 = Directory.Exists(package)
                ? Directory.GetFiles(package, "*.model3.json", SearchOption.AllDirectories).FirstOrDefault()
                : null;
            if (string.IsNullOrEmpty(package) || string.IsNullOrEmpty(model3))
            {
                Check(report, "portrait.fixture", false, "missing package=" + package);
                return;
            }

            var loadOk = host.LoadForTest(package, model3, "p3a-portrait", "P3APortrait");
            Check(report, "portrait.externalLoad", loadOk && host.CurrentModel != null
                && host.IsExternalLoaded && host.CurrentDisplayName == "P3APortrait",
                "load=" + loadOk + " id=" + host.CurrentId + " display=" + host.CurrentDisplayName);

            if (loadOk && host.CurrentModel != null)
            {
                var steps = new List<string>();
                PetFinalApply.StepObserverForTest = steps.Add;
                var finalApply = host.GetComponent<PetFinalApply>();
                var framesBefore = finalApply.AppliedFrames;
                InvokePrivate(driver, "LateUpdate");
                var expectedMain = new[]
                {
                    "physicsInputs", "expression", "mouth", "smile", "pokeFx", "sleep", "preview", "shadow"
                };
                var mainSteps = new List<string>(steps);
                var mainOk = SequenceEqual(mainSteps, expectedMain)
                    && finalApply.AppliedFrames == framesBefore + 1;
                var updater = host.CurrentModel.GetComponent<ExternalModelUpdater>();
                var sleep = host.GetComponent<PetSleep>();
                sleep.ForceStage("dozing");
                steps.Clear();
                if (updater != null) updater.OnLateUpdate();
                var lateSteps = new List<string>(steps);
                var lateOk = updater != null && updater.ExecutionOrder == 1001
                    && SequenceEqual(lateSteps, new[] { "external:sleep" });
                sleep.ForceStage("awake");
                Check(report, "portrait.driverOrder", mainOk && lateOk,
                    "main=" + string.Join(">", mainSteps) + " mainOk=" + mainOk
                    + " late=" + string.Join(">", lateSteps) + " lateOk=" + lateOk);
                Debug.Log("CI_P3A_PORTRAIT_ORDER main=" + string.Join(">", mainSteps)
                    + " mainOk=" + mainOk + " late=" + string.Join(">", lateSteps)
                    + " lateOk=" + lateOk + " updater=" + (updater != null ? updater.ExecutionOrder : -1));
                PetFinalApply.StepObserverForTest = null;
            }

            host.SwitchToBuiltIn();
            Check(report, "portrait.switchEmpty", host.IsEmptyState && host.CurrentModel == null,
                "empty=" + host.IsEmptyState + " display=" + host.CurrentDisplayName);
        }

        private static void RunStory(Report report)
        {
            var path = MobileCi.ReleaseStoryScenePath;
            CheckSceneDependencies(report, "story", path);
            EditorSceneManager.OpenScene(path, OpenSceneMode.Single);

            var host = UnityEngine.Object.FindObjectOfType<ModelHost>();
            var view = UnityEngine.Object.FindObjectOfType<StoryView>();
            var driver = UnityEngine.Object.FindObjectOfType<ModelHostUpdateDriver>();
            var cubismModels = UnityEngine.Object.FindObjectsOfType<CubismModel>().Length;
            var hostSetupOk = host != null && view != null && driver != null && cubismModels == 0
                && host.BuiltInModel == null
                && host.GetComponent<ParamBridge>() != null && host.GetComponent<MouthSync>() != null
                && host.GetComponent<PetGaze>() != null && host.GetComponent<PetExpressions>() != null
                && host.GetComponent<PetIdleMotion>() != null && host.GetComponent<PetPokeFx>() != null
                && host.GetComponent<PetSleep>() != null && host.GetComponent<PetShadow>() != null
                && host.GetComponent<PetInteract>() != null && host.GetComponent<PetFinalApply>() != null
                && ObjNull(view, "_modelRoot");
            Check(report, "story.host", hostSetupOk,
                "host=" + (host != null) + " view=" + (view != null) + " driver=" + (driver != null)
                + " cubismModels=" + cubismModels + " viewModelRootNull=" + ObjNull(view, "_modelRoot"));
            if (host == null || view == null || driver == null)
            {
                return;
            }

            var settings = SettingsStore.Current;
            settings.activeModelId = string.Empty;
            var captured = host.CaptureBuiltInControllers();
            var active = host.TryLoadActive();
            host.EnsureHostUpdateDriver();
            driver.Resolve();

            var package = ResolvePackage();
            var model3 = Directory.Exists(package)
                ? Directory.GetFiles(package, "*.model3.json", SearchOption.AllDirectories).FirstOrDefault()
                : null;
            if (string.IsNullOrEmpty(package) || string.IsNullOrEmpty(model3))
            {
                Check(report, "story.fixture", false, "missing package=" + package);
                return;
            }

            var loadOk = host.LoadForTest(package, model3, "p3a-story", "P3AStory");
            InvokePrivate(view, "BindModelHost");
            InvokePrivate(view, "ApplyHostModel", false);
            var viewRoot = GetField(view, "_modelRoot") as Transform;
            var viewMouth = GetField(view, "_mouth") as MouthSync;
            var expectedRoot = host.CurrentModel != null && host.CurrentModel.transform.parent != null
                && host.CurrentModel.transform.parent.name == "M3SpikeModelRoot"
                ? host.CurrentModel.transform.parent
                : (host.CurrentModel != null ? host.CurrentModel.transform : null);
            var bindOk = captured && !active && loadOk && host.CurrentModel != null
                && viewRoot == expectedRoot && viewMouth == host.GetComponent<MouthSync>();
            Check(report, "story.bindExternal", bindOk,
                "captured=" + captured + " active=" + active + " load=" + loadOk
                + " rootBound=" + (viewRoot != null) + " rootIsSpike="
                + (viewRoot != null && viewRoot.name == "M3SpikeModelRoot")
                + " mouthBound=" + (viewMouth != null));
            Debug.Log("CI_P3A_STORY_BIND root=" + (viewRoot != null ? viewRoot.name : "null")
                + " spike=" + (viewRoot != null && viewRoot.name == "M3SpikeModelRoot")
                + " mouth=" + (viewMouth != null) + " ok=" + bindOk);

            host.SwitchToBuiltIn();
            Check(report, "story.cleanup", host.IsEmptyState, "empty=" + host.IsEmptyState);
        }

        private static void RunStoryTransition(Report report)
        {
            var hadChapter = PlayerPrefs.HasKey(StoryFlow.ChapterKey);
            var oldChapter = PlayerPrefs.GetString(StoryFlow.ChapterKey, string.Empty);
            var loadCalls = new List<string>();
            var orientationCalls = new List<bool>();
            var sceneActive = false;
            var screenLandscape = false;
            StoryTransition.SetHooksForTest(
                scene =>
                {
                    loadCalls.Add(scene);
                    sceneActive = true;
                },
                landscape => orientationCalls.Add(landscape),
                scene => sceneActive,
                () => screenLandscape,
                scene => true);
            try
            {
                CleanupStoryTransition();
                var t0 = Time.unscaledTime;
                var f0 = Time.frameCount;

                StoryFlow.EnterStory("p3a-transition");
                var transition = StoryTransition.Current;
                string overlayDetail;
                var overlayOk = CheckTransitionOverlay(transition, out overlayDetail);
                Check(report, "story.transitionOverlay", overlayOk, overlayDetail);
                var chapterSaved = PlayerPrefs.GetString(StoryFlow.ChapterKey, string.Empty) == "p3a-transition";
                Check(report, "story.transitionShownBeforeLoad",
                    transition != null && loadCalls.Count == 0 && orientationCalls.Count == 0
                    && chapterSaved,
                    "loads=" + loadCalls.Count + " orientations=" + orientationCalls.Count
                    + " chapter=" + PlayerPrefs.GetString(StoryFlow.ChapterKey, string.Empty));
                if (transition == null)
                {
                    return;
                }

                transition.StepForTest(t0, f0);
                transition.StepForTest(t0 + 0.06f, f0 + 1);
                Check(report, "story.transitionFrameGuard",
                    loadCalls.Count == 0 && orientationCalls.Count == 0,
                    "sameFrame+nextFrame loads=" + loadCalls.Count + " orientations=" + orientationCalls.Count);

                transition.StepForTest(t0 + 0.13f, f0 + 2);
                var storyScene = StoryFlow.ResolveStorySceneName();
                var storyGroup = transition.GetComponentInChildren<CanvasGroup>(true);
                var storyLabel = transition.GetComponentInChildren<Text>(true);
                var orderOk = loadCalls.Count == 1 && loadCalls[0] == storyScene
                    && orientationCalls.Count == 1 && orientationCalls[0]
                    && storyGroup != null && Mathf.Approximately(storyGroup.alpha, 1f)
                    && storyLabel != null && !storyLabel.gameObject.activeSelf;
                Check(report, "story.transitionOrder", orderOk,
                    "scene=" + string.Join(",", loadCalls) + " expected=" + storyScene
                    + " orientations=" + (orientationCalls.Count > 0 ? orientationCalls[0].ToString() : "none")
                    + " alpha=" + (storyGroup != null ? storyGroup.alpha.ToString("F2") : "null")
                    + " textHidden=" + (storyLabel != null && !storyLabel.gameObject.activeSelf));

                StoryFlow.EnterStory("p3a-duplicate");
                StoryFlow.ExitStory();
                var chapterUnchanged = PlayerPrefs.GetString(StoryFlow.ChapterKey, string.Empty) == "p3a-transition";
                var noStackOk = loadCalls.Count == 1 && orientationCalls.Count == 1
                    && UnityEngine.Object.FindObjectsOfType<StoryTransition>().Length == 1
                    && chapterUnchanged;
                Check(report, "story.transitionNoStack", noStackOk,
                    "loads=" + loadCalls.Count + " orientations=" + orientationCalls.Count
                    + " instances=" + UnityEngine.Object.FindObjectsOfType<StoryTransition>().Length
                    + " chapterKept=" + chapterUnchanged);

                screenLandscape = false;
                transition.StepForTest(t0 + 0.5f, f0 + 3);
                var hiddenWhileWaiting = storyLabel != null && !storyLabel.gameObject.activeSelf;
                Check(report, "story.transitionWaitsForAspect",
                    transition != null && storyGroup != null && storyGroup.alpha == 1f
                    && loadCalls.Count == 1 && hiddenWhileWaiting,
                    "alpha=" + (storyGroup != null ? storyGroup.alpha.ToString("F2") : "null")
                    + " landscape=" + screenLandscape + " textHidden=" + hiddenWhileWaiting);

                screenLandscape = true;
                transition.StepForTest(t0 + 0.6f, f0 + 4);
                var hiddenAfterOneFrame = storyLabel != null && !storyLabel.gameObject.activeSelf;
                Check(report, "story.transitionStableWait",
                    transition != null && hiddenAfterOneFrame && storyGroup.alpha == 1f,
                    "textHidden=" + hiddenAfterOneFrame + " alpha=" + storyGroup.alpha.ToString("F2"));
                transition.StepForTest(t0 + 0.62f, f0 + 5);
                var revealed = storyLabel != null && storyLabel.gameObject.activeSelf;
                Check(report, "story.transitionTextAfterStable",
                    revealed && storyGroup.alpha == 1f && loadCalls.Count == 1
                    && storyLabel.text == StoryTransition.LoadingText,
                    "revealed=" + revealed + " alpha=" + storyGroup.alpha.ToString("F2")
                    + " text=" + (storyLabel != null ? storyLabel.text : "null"));

                transition.StepForTest(t0 + 0.90f, f0 + 6);
                var holdOk = transition != null && revealed && storyGroup.alpha == 1f
                    && storyLabel.gameObject.activeSelf;
                Check(report, "story.transitionHold",
                    holdOk,
                    "textActive=" + (storyLabel != null && storyLabel.gameObject.activeSelf)
                    + " alpha=" + storyGroup.alpha.ToString("F2"));

                transition.StepForTest(t0 + 1.03f, f0 + 8);
                var backdrop = transition != null ? transition.GetComponentInChildren<Image>(true) : null;
                var fadeOk = transition != null && storyGroup != null
                    && Mathf.Abs(storyGroup.alpha - 0.5f) < 0.06f
                    && storyGroup.blocksRaycasts && backdrop != null && backdrop.raycastTarget;
                Check(report, "story.transitionFadeBlocks", fadeOk,
                    "alpha=" + (storyGroup != null ? storyGroup.alpha.ToString("F2") : "null")
                    + " blocks=" + (storyGroup != null && storyGroup.blocksRaycasts)
                    + " raycast=" + (backdrop != null && backdrop.raycastTarget));

                transition.StepForTest(t0 + 1.16f, f0 + 9);
                var doneOk = StoryTransition.Current == null
                    && UnityEngine.Object.FindObjectsOfType<StoryTransition>().Length == 0;
                Check(report, "story.transitionDone", doneOk,
                    "current=" + (StoryTransition.Current != null)
                    + " instances=" + UnityEngine.Object.FindObjectsOfType<StoryTransition>().Length);

                loadCalls.Clear();
                orientationCalls.Clear();
                sceneActive = false;
                screenLandscape = true;
                StoryFlow.ExitStory();
                var exitTransition = StoryTransition.Current;
                var t1 = Time.unscaledTime;
                var f1 = Time.frameCount;
                if (exitTransition == null)
                {
                    Check(report, "story.transitionTimeout", false, "exit transition missing");
                    return;
                }

                exitTransition.StepForTest(t1 + 0.13f, f1 + 2);
                var exitGroup = exitTransition.GetComponentInChildren<CanvasGroup>(true);
                var exitLabel = exitTransition.GetComponentInChildren<Text>(true);
                var exitLoadOk = loadCalls.Count == 1
                    && loadCalls[0] == StoryFlow.ResolvePortraitSceneName()
                    && orientationCalls.Count == 1 && !orientationCalls[0]
                    && exitLabel != null && !exitLabel.gameObject.activeSelf;
                exitTransition.StepForTest(t1 + 1.10f, f1 + 3);
                var exitWaitClockAt = t1 + 1.10f;
                var stillOpaque = exitGroup != null && Mathf.Approximately(exitGroup.alpha, 1f)
                    && exitLabel != null && !exitLabel.gameObject.activeSelf;
                var aspectAt = exitWaitClockAt + StoryTransition.AspectTimeout + 0.02f;
                exitTransition.StepForTest(aspectAt, f1 + 4);
                var hiddenOnFallbackStart = exitTransition != null && exitGroup != null
                    && Mathf.Approximately(exitGroup.alpha, 1f) && exitGroup.blocksRaycasts
                    && exitLabel != null && !exitLabel.gameObject.activeSelf;
                exitTransition.StepForTest(aspectAt + 0.12f, f1 + 5);
                var fadingWithHiddenText = exitTransition != null && exitGroup != null
                    && exitGroup.alpha < 0.95f && exitGroup.alpha > 0.1f
                    && exitGroup.blocksRaycasts
                    && exitLabel != null && !exitLabel.gameObject.activeSelf;
                exitTransition.StepForTest(aspectAt + 0.24f, f1 + 6);
                var timeoutDone = StoryTransition.Current == null
                    && UnityEngine.Object.FindObjectsOfType<StoryTransition>().Length == 0;
                Check(report, "story.transitionTimeout",
                    exitLoadOk && stillOpaque && hiddenOnFallbackStart && fadingWithHiddenText && timeoutDone,
                    "loads=" + string.Join(",", loadCalls)
                    + " orientations=" + (orientationCalls.Count > 0 ? orientationCalls[0].ToString() : "none")
                    + " stillOpaque=" + stillOpaque
                    + " hiddenOnFallbackStart=" + hiddenOnFallbackStart
                    + " fadingWithHiddenText=" + fadingWithHiddenText
                    + " done=" + timeoutDone);
            }
            finally
            {
                StoryTransition.ClearHooksForTest();
                CleanupStoryTransition();
                if (hadChapter) PlayerPrefs.SetString(StoryFlow.ChapterKey, oldChapter);
                else PlayerPrefs.DeleteKey(StoryFlow.ChapterKey);
            }
        }

        private static void RunStoryTransitionGuards(Report report)
        {
            var hadChapter = PlayerPrefs.HasKey(StoryFlow.ChapterKey);
            var oldChapter = PlayerPrefs.GetString(StoryFlow.ChapterKey, string.Empty);
            try
            {
                CleanupStoryTransition();
                var invalidLoadCalls = 0;
                StoryTransition.SetHooksForTest(
                    scene => invalidLoadCalls++,
                    landscape => { },
                    scene => false,
                    () => false,
                    scene => false);
                PlayerPrefs.SetString(StoryFlow.ChapterKey, "p3a-keep");
                StoryFlow.EnterStory("p3a-invalid-scene");
                var invalidChapterKept = PlayerPrefs.GetString(StoryFlow.ChapterKey, string.Empty) == "p3a-keep";
                var invalidOk = StoryTransition.Current == null
                    && UnityEngine.Object.FindObjectsOfType<StoryTransition>().Length == 0
                    && invalidLoadCalls == 0
                    && invalidChapterKept;
                Check(report, "story.transitionInvalidScene", invalidOk,
                    "current=" + (StoryTransition.Current != null)
                    + " instances=" + UnityEngine.Object.FindObjectsOfType<StoryTransition>().Length
                    + " loadCalls=" + invalidLoadCalls
                    + " chapterKept=" + invalidChapterKept);

                var gateSceneReady = false;
                var gateLandscapeReady = false;
                StoryTransition.SetHooksForTest(
                    scene => { },
                    landscape => { },
                    scene => gateSceneReady,
                    () => gateLandscapeReady,
                    scene => true);
                var gateTime = Time.unscaledTime;
                var gateFrame = Time.frameCount;
                StoryFlow.EnterStory("p3a-ready-gate");
                var gateTransition = StoryTransition.Current;
                var gateGroup = gateTransition != null
                    ? gateTransition.GetComponentInChildren<CanvasGroup>(true) : null;
                var gateLabel = gateTransition != null
                    ? gateTransition.GetComponentInChildren<Text>(true) : null;
                if (gateTransition != null)
                {
                    gateTransition.StepForTest(gateTime + 0.13f, gateFrame + 2);
                    gateTransition.StepForTest(gateTime + 0.20f, gateFrame + 3);
                    var hiddenNeither = gateLabel != null && !gateLabel.gameObject.activeSelf;
                    gateSceneReady = true;
                    gateTransition.StepForTest(gateTime + 0.25f, gateFrame + 4);
                    gateTransition.StepForTest(gateTime + 0.30f, gateFrame + 5);
                    var hiddenAspectFalse = gateLabel != null && !gateLabel.gameObject.activeSelf;
                    gateSceneReady = false;
                    gateLandscapeReady = true;
                    gateTransition.StepForTest(gateTime + 0.35f, gateFrame + 6);
                    var hiddenSceneFalse = gateLabel != null && !gateLabel.gameObject.activeSelf;
                    gateSceneReady = true;
                    gateTransition.StepForTest(gateTime + 0.40f, gateFrame + 7);
                    var hiddenFirstStable = gateLabel != null && !gateLabel.gameObject.activeSelf;
                    gateTransition.StepForTest(gateTime + 0.42f, gateFrame + 8);
                    var gateRevealed = gateTransition != null && gateGroup != null && gateLabel != null
                        && gateLabel.gameObject.activeSelf
                        && Mathf.Approximately(gateGroup.alpha, 1f);
                    Check(report, "story.transitionRevealRequiresReady",
                        hiddenNeither && hiddenAspectFalse && hiddenSceneFalse
                        && hiddenFirstStable && gateRevealed,
                        "hiddenNone=" + hiddenNeither + " hiddenAspectFalse=" + hiddenAspectFalse
                        + " hiddenSceneFalse=" + hiddenSceneFalse
                        + " hiddenFirstStable=" + hiddenFirstStable + " revealed=" + gateRevealed);
                    CleanupStoryTransition();
                }
                else
                {
                    Check(report, "story.transitionRevealRequiresReady", false, "overlay missing");
                }

                var loadCalls = new List<string>();
                var orientationCalls = new List<bool>();
                StoryTransition.SetHooksForTest(
                    scene =>
                    {
                        loadCalls.Add(scene);
                        throw new InvalidOperationException("p3a-load-boom");
                    },
                    landscape => orientationCalls.Add(landscape),
                    scene => false,
                    () => false,
                    scene => true);
                var t0 = Time.unscaledTime;
                var f0 = Time.frameCount;
                StoryFlow.EnterStory("p3a-load-throw");
                var loadTransition = StoryTransition.Current;
                var loadGroup = loadTransition != null
                    ? loadTransition.GetComponentInChildren<CanvasGroup>(true) : null;
                if (loadTransition != null)
                {
                    loadTransition.StepForTest(t0 + 0.13f, f0 + 2);
                    var aborted = loadTransition != null && loadGroup != null
                        && Mathf.Approximately(loadGroup.alpha, 1f) && loadGroup.blocksRaycasts
                        && orientationCalls.Count == 0;
                    loadTransition.StepForTest(t0 + 0.25f, f0 + 3);
                    var mid = loadTransition != null && loadGroup != null
                        && Mathf.Abs(loadGroup.alpha - 0.5f) < 0.06f && loadGroup.blocksRaycasts;
                    loadTransition.StepForTest(t0 + 0.40f, f0 + 4);
                    var destroyed = StoryTransition.Current == null
                        && UnityEngine.Object.FindObjectsOfType<StoryTransition>().Length == 0;
                    StoryTransition.SetHooksForTest(
                        scene => loadCalls.Add("restart:" + scene),
                        landscape => { },
                        scene => true,
                        () => true,
                        scene => true);
                    StoryFlow.EnterStory("p3a-restart-load");
                    var restarted = StoryTransition.Current != null;
                    CleanupStoryTransition();
                    Check(report, "story.transitionLoadThrows",
                        aborted && mid && destroyed && restarted,
                        "aborted=" + aborted + " mid=" + mid + " destroyed=" + destroyed
                        + " restarted=" + restarted + " loadCalls=" + string.Join(",", loadCalls));
                }
                else
                {
                    Check(report, "story.transitionLoadThrows", false, "overlay missing");
                }

                loadCalls.Clear();
                orientationCalls.Clear();
                StoryTransition.SetHooksForTest(
                    scene => loadCalls.Add(scene),
                    landscape =>
                    {
                        orientationCalls.Add(landscape);
                        throw new InvalidOperationException("p3a-orient-boom");
                    },
                    scene => true,
                    () => false,
                    scene => true);
                var t1 = Time.unscaledTime;
                var f1 = Time.frameCount;
                StoryFlow.EnterStory("p3a-orient-throw");
                var orientTransition = StoryTransition.Current;
                var orientGroup = orientTransition != null
                    ? orientTransition.GetComponentInChildren<CanvasGroup>(true) : null;
                var orientLabel = orientTransition != null
                    ? orientTransition.GetComponentInChildren<Text>(true) : null;
                if (orientTransition != null)
                {
                    orientTransition.StepForTest(t1 + 0.13f, f1 + 2);
                    var aborted = loadCalls.Count == 1 && orientationCalls.Count == 1
                        && orientTransition != null && orientGroup != null
                        && Mathf.Approximately(orientGroup.alpha, 1f) && orientGroup.blocksRaycasts
                        && orientLabel != null && !orientLabel.gameObject.activeSelf;
                    orientTransition.StepForTest(t1 + 0.40f, f1 + 3);
                    var destroyed = StoryTransition.Current == null
                        && UnityEngine.Object.FindObjectsOfType<StoryTransition>().Length == 0;
                    StoryTransition.SetHooksForTest(
                        scene => { },
                        landscape => { },
                        scene => true,
                        () => true,
                        scene => true);
                    StoryFlow.EnterStory("p3a-restart-orient");
                    var restarted = StoryTransition.Current != null;
                    CleanupStoryTransition();
                    Check(report, "story.transitionOrientationThrows",
                        aborted && destroyed && restarted,
                        "aborted=" + aborted + " destroyed=" + destroyed + " restarted=" + restarted
                        + " loads=" + loadCalls.Count + " orientations=" + orientationCalls.Count);
                }
                else
                {
                    Check(report, "story.transitionOrientationThrows", false, "overlay missing");
                }

                loadCalls.Clear();
                orientationCalls.Clear();
                StoryTransition.SetHooksForTest(
                    scene => loadCalls.Add(scene),
                    landscape => orientationCalls.Add(landscape),
                    scene => true,
                    () => true,
                    scene => true);
                StoryFlow.EnterStory("p3a-hard-covered");
                var covered = StoryTransition.Current;
                var t2 = Time.unscaledTime;
                var f2 = Time.frameCount;
                var coveredGroup = covered != null
                    ? covered.GetComponentInChildren<CanvasGroup>(true) : null;
                if (covered != null)
                {
                    covered.StepForTest(t2 + StoryTransition.TotalTimeout
                        - StoryTransition.FadeDuration + 0.05f, f2 + 1);
                    var fading = covered != null && coveredGroup != null
                        && coveredGroup.alpha < 0.95f && coveredGroup.alpha > 0.1f
                        && coveredGroup.blocksRaycasts
                        && loadCalls.Count == 0 && orientationCalls.Count == 0;
                    covered.StepForTest(t2 + StoryTransition.TotalTimeout + 0.01f, f2 + 2);
                    var done = StoryTransition.Current == null
                        && UnityEngine.Object.FindObjectsOfType<StoryTransition>().Length == 0;
                    Check(report, "story.transitionHardTimeoutCovered", fading && done,
                        "fading=" + fading + " done=" + done + " loads=" + loadCalls.Count);
                }
                else
                {
                    Check(report, "story.transitionHardTimeoutCovered", false, "overlay missing");
                }

                loadCalls.Clear();
                orientationCalls.Clear();
                StoryFlow.EnterStory("p3a-hard-waiting");
                var waiting = StoryTransition.Current;
                var t3 = Time.unscaledTime;
                var f3 = Time.frameCount;
                var waitingGroup = waiting != null
                    ? waiting.GetComponentInChildren<CanvasGroup>(true) : null;
                var waitingLabel = waiting != null
                    ? waiting.GetComponentInChildren<Text>(true) : null;
                if (waiting != null)
                {
                    var waitingLoadAt = t3 + 0.13f;
                    waiting.StepForTest(waitingLoadAt, f3 + 2);
                    waiting.StepForTest(waitingLoadAt, f3 + 3);
                    waiting.StepForTest(waitingLoadAt + StoryTransition.TotalTimeout
                        - StoryTransition.FadeDuration + 0.05f, f3 + 4);
                    var fading = waiting != null && waitingGroup != null
                        && waitingGroup.alpha < 0.95f && waitingGroup.alpha > 0.1f
                        && waitingGroup.blocksRaycasts
                        && waitingLabel != null && !waitingLabel.gameObject.activeSelf
                        && loadCalls.Count == 1 && orientationCalls.Count == 1;
                    waiting.StepForTest(waitingLoadAt + StoryTransition.TotalTimeout + 0.01f, f3 + 5);
                    var done = StoryTransition.Current == null
                        && UnityEngine.Object.FindObjectsOfType<StoryTransition>().Length == 0;
                    Check(report, "story.transitionHardTimeoutWaiting", fading && done,
                        "fading=" + fading + " done=" + done);
                }
                else
                {
                    Check(report, "story.transitionHardTimeoutWaiting", false, "overlay missing");
                }

                loadCalls.Clear();
                orientationCalls.Clear();
                StoryFlow.EnterStory("p3a-hard-showing");
                var showing = StoryTransition.Current;
                var t4 = Time.unscaledTime;
                var f4 = Time.frameCount;
                var showingGroup = showing != null
                    ? showing.GetComponentInChildren<CanvasGroup>(true) : null;
                var showingLabel = showing != null
                    ? showing.GetComponentInChildren<Text>(true) : null;
                if (showing != null)
                {
                    var showingLoadAt = t4 + 0.13f;
                    showing.StepForTest(showingLoadAt, f4 + 2);
                    showing.StepForTest(showingLoadAt, f4 + 3);
                    showing.StepForTest(t4 + 0.15f, f4 + 4);
                    var revealed = showing != null && showingGroup != null && showingLabel != null
                        && showingLabel.gameObject.activeSelf
                        && Mathf.Approximately(showingGroup.alpha, 1f);
                    showing.StepForTest(showingLoadAt + StoryTransition.TotalTimeout
                        - StoryTransition.FadeDuration + 0.05f, f4 + 5);
                    var fading = showing != null && showingGroup != null && showingLabel != null
                        && showingGroup.alpha < 0.95f && showingGroup.alpha > 0.1f
                        && showingLabel.gameObject.activeSelf;
                    showing.StepForTest(showingLoadAt + StoryTransition.TotalTimeout + 0.01f, f4 + 6);
                    var done = StoryTransition.Current == null
                        && UnityEngine.Object.FindObjectsOfType<StoryTransition>().Length == 0;
                    Check(report, "story.transitionHardTimeoutShowing",
                        revealed && fading && done,
                        "revealed=" + revealed + " fading=" + fading + " done=" + done);
                }
                else
                {
                    Check(report, "story.transitionHardTimeoutShowing", false, "overlay missing");
                }

                loadCalls.Clear();
                orientationCalls.Clear();
                StoryFlow.EnterStory("p3a-hard-fading");
                var fadeTransition = StoryTransition.Current;
                var t5 = Time.unscaledTime;
                var f5 = Time.frameCount;
                if (fadeTransition != null)
                {
                    var fadeLoadAt = t5 + 0.13f;
                    fadeTransition.StepForTest(fadeLoadAt, f5 + 2);
                    fadeTransition.StepForTest(fadeLoadAt, f5 + 3);
                    fadeTransition.StepForTest(fadeLoadAt + 0.02f, f5 + 4);
                    fadeTransition.StepForTest(fadeLoadAt + 0.40f, f5 + 5);
                    var inFading = fadeTransition != null;
                    fadeTransition.StepForTest(fadeLoadAt + StoryTransition.TotalTimeout + 0.01f, f5 + 6);
                    var done = StoryTransition.Current == null
                        && UnityEngine.Object.FindObjectsOfType<StoryTransition>().Length == 0;
                    Check(report, "story.transitionHardTimeoutFading", inFading && done,
                        "inFading=" + inFading + " done=" + done);
                }
                else
                {
                    Check(report, "story.transitionHardTimeoutFading", false, "overlay missing");
                }

                loadCalls.Clear();
                orientationCalls.Clear();
                var longT = Time.unscaledTime;
                var longF = Time.frameCount;
                var longLoadDoneAt = longT + 6.5f;
                StoryTransition.SetHooksForTest(
                    scene => loadCalls.Add(scene),
                    landscape => orientationCalls.Add(landscape),
                    scene => true,
                    () => false,
                    scene => true);
                StoryFlow.ExitStory();
                var longTransition = StoryTransition.Current;
                var longGroup = longTransition != null
                    ? longTransition.GetComponentInChildren<CanvasGroup>(true) : null;
                var longLabel = longTransition != null
                    ? longTransition.GetComponentInChildren<Text>(true) : null;
                if (longTransition != null)
                {
                    longTransition.StepForTest(longT + 0.13f, longF + 2);
                    longTransition.StepForTest(longLoadDoneAt, longF + 3);
                    var notTimedOutAfterLongLoad = longTransition != null
                        && longLabel != null && !longLabel.gameObject.activeSelf
                        && longGroup != null && Mathf.Approximately(longGroup.alpha, 1f);
                    var showAt = longLoadDoneAt + 0.05f;
                    longTransition.StepForTest(showAt, longF + 4);
                    var textVisibleAfterLoad = longTransition != null && longLabel != null
                        && longLabel.gameObject.activeSelf
                        && longGroup != null && Mathf.Approximately(longGroup.alpha, 1f);
                    longTransition.StepForTest(showAt + StoryTransition.LoadingHoldDuration - 0.05f, longF + 5);
                    var holdStillVisible = longTransition != null && longLabel != null
                        && longLabel.gameObject.activeSelf
                        && longGroup != null && Mathf.Approximately(longGroup.alpha, 1f);
                    longTransition.StepForTest(showAt + StoryTransition.LoadingHoldDuration + 0.10f, longF + 6);
                    var fadingAfterHold = longTransition != null && longGroup != null
                        && longGroup.alpha < 0.95f && longGroup.alpha > 0.1f
                        && longGroup.blocksRaycasts;
                    longTransition.StepForTest(showAt + StoryTransition.LoadingHoldDuration
                        + StoryTransition.FadeDuration + 0.05f, longF + 7);
                    var longDone = StoryTransition.Current == null
                        && UnityEngine.Object.FindObjectsOfType<StoryTransition>().Length == 0;
                    Check(report, "story.transitionLongLoadShowsText",
                        notTimedOutAfterLongLoad && textVisibleAfterLoad && holdStillVisible
                        && fadingAfterHold && longDone,
                        "afterLoadHidden=" + notTimedOutAfterLongLoad
                        + " textVisible=" + textVisibleAfterLoad
                        + " hold=" + holdStillVisible
                        + " fading=" + fadingAfterHold
                        + " done=" + longDone);
                }
                else
                {
                    Check(report, "story.transitionLongLoadShowsText", false, "overlay missing");
                }
            }
            finally
            {
                StoryTransition.ClearHooksForTest();
                CleanupStoryTransition();
                if (hadChapter) PlayerPrefs.SetString(StoryFlow.ChapterKey, oldChapter);
                else PlayerPrefs.DeleteKey(StoryFlow.ChapterKey);
            }
        }

        private static bool ColorClose(Color a, Color b)
        {
            return Mathf.Abs(a.r - b.r) < 0.002f
                && Mathf.Abs(a.g - b.g) < 0.002f
                && Mathf.Abs(a.b - b.b) < 0.002f
                && Mathf.Abs(a.a - b.a) < 0.002f;
        }

        private static bool CheckTransitionOverlay(StoryTransition transition, out string detail)
        {
            if (transition == null)
            {
                detail = "transition=null";
                return false;
            }

            var canvas = transition.GetComponentInChildren<Canvas>(true);
            var group = transition.GetComponentInChildren<CanvasGroup>(true);
            var backdrop = transition.GetComponentInChildren<Image>(true);
            var label = transition.GetComponentInChildren<Text>(true);
            var canvasOk = canvas != null && canvas.renderMode == RenderMode.ScreenSpaceOverlay
                && canvas.sortingOrder >= StoryTransition.SortingOrder;
            var backdropOk = backdrop != null && backdrop.raycastTarget
                && ColorClose(backdrop.color, StoryTransition.BackdropColor)
                && backdrop.color.a >= 0.999f;
            var backdropRect = backdrop != null ? backdrop.rectTransform : null;
            var fullScreenOk = backdropRect != null
                && backdropRect.anchorMin == Vector2.zero && backdropRect.anchorMax == Vector2.one
                && backdropRect.offsetMin == Vector2.zero && backdropRect.offsetMax == Vector2.zero;
            var groupOk = group != null && group.blocksRaycasts
                && Mathf.Approximately(group.alpha, 1f);
            var labelRect = label != null ? label.rectTransform : null;
            var centeredOk = labelRect != null
                && labelRect.anchorMin == new Vector2(0.5f, 0.5f)
                && labelRect.anchorMax == new Vector2(0.5f, 0.5f)
                && labelRect.pivot == new Vector2(0.5f, 0.5f)
                && labelRect.anchoredPosition == Vector2.zero;
            var fontOk = label != null && label.font != null
                && label.font.HasCharacter('加') && label.font.HasCharacter('中');
            var labelHiddenOk = label != null && !label.gameObject.activeSelf;
            var labelOk = label != null && label.text == StoryTransition.LoadingText
                && label.fontSize >= 36 && label.fontSize <= 40
                && label.alignment == TextAnchor.MiddleCenter
                && ColorClose(label.color, StoryTransition.TextColor)
                && !label.raycastTarget;
            detail = "canvas=" + canvasOk + " sorting=" + (canvas != null ? canvas.sortingOrder : -1)
                + " backdrop=" + backdropOk
                + " backdropRgb=" + (backdrop != null
                    ? Mathf.RoundToInt(backdrop.color.r * 255f) + "," + Mathf.RoundToInt(backdrop.color.g * 255f)
                      + "," + Mathf.RoundToInt(backdrop.color.b * 255f) : "null")
                + " fullScreen=" + fullScreenOk
                + " group=" + groupOk + " centered=" + centeredOk
                + " text=" + (label != null ? label.text : "null")
                + " fontSize=" + (label != null ? label.fontSize : 0)
                + " fontChar=" + fontOk + " label=" + labelOk
                + " textHidden=" + labelHiddenOk;
            return canvasOk && backdropOk && fullScreenOk && groupOk && centeredOk
                && fontOk && labelOk && labelHiddenOk;
        }

        private static void CleanupStoryTransition()
        {
            foreach (var transition in UnityEngine.Object.FindObjectsOfType<StoryTransition>())
            {
                if (transition != null)
                {
                    UnityEngine.Object.DestroyImmediate(transition.gameObject);
                }
            }

            var leftover = GameObject.Find("StoryTransition");
            if (leftover != null)
            {
                UnityEngine.Object.DestroyImmediate(leftover);
            }
        }

        private static void CheckSceneDependencies(Report report, string name, string path)
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) == null)
            {
                Check(report, name + ".sceneExists", false, "missing=" + path);
                return;
            }

            var deps = AssetDatabase.GetDependencies(path, true);
            var modelDeps = deps.Where(d => d.StartsWith("Assets/Live2D/Model/", StringComparison.OrdinalIgnoreCase)
                || d.IndexOf("DaFeiYu", StringComparison.OrdinalIgnoreCase) >= 0
                || d.Contains("大肥鱼")).ToArray();
            var yaml = File.ReadAllText(path);
            var hasName = yaml.Contains("大肥鱼") || yaml.IndexOf("DaFeiYu", StringComparison.OrdinalIgnoreCase) >= 0;
            var ok = modelDeps.Length == 0 && !hasName;
            Check(report, name + ".noModelAssetRefs", ok,
                "deps=" + deps.Length + " modelDeps=" + modelDeps.Length
                + " yamlHasModelName=" + hasName
                + (modelDeps.Length > 0 ? " refs=" + string.Join(",", modelDeps.Take(5)) : string.Empty));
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

        private static bool ObjNotNull(UnityEngine.Object target, string fieldName)
        {
            return FindSerializedProperty(target, fieldName)?.objectReferenceValue != null;
        }

        private static bool ObjNull(UnityEngine.Object target, string fieldName)
        {
            var property = FindSerializedProperty(target, fieldName);
            return property == null || property.objectReferenceValue == null;
        }

        private static bool StringEmpty(UnityEngine.Object target, string fieldName)
        {
            var property = FindSerializedProperty(target, fieldName);
            return property == null || string.IsNullOrEmpty(property.stringValue);
        }

        private static SerializedProperty FindSerializedProperty(UnityEngine.Object target, string fieldName)
        {
            if (target == null) return null;
            return new SerializedObject(target).FindProperty(fieldName);
        }

        private static object GetField(object target, string fieldName)
        {
            if (target == null) return null;
            var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            return field != null ? field.GetValue(target) : null;
        }

        private static void InvokePrivate(object target, string methodName, params object[] args)
        {
            var method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
            if (method == null) throw new MissingMethodException(target.GetType().Name, methodName);
            method.Invoke(target, args);
        }

        private static void Check(Report report, string name, bool ok, string detail)
        {
            report.cases.Add(new CaseResult { name = name, pass = ok, detail = detail });
            Debug.Log("CI_P3A_SCENE_CASE " + name + " ok=" + ok + " " + detail);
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
