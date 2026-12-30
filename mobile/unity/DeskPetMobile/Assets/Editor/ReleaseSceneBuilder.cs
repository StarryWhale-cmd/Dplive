using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DeskPet;
using DeskPet.Dev;
using DeskPet.Story;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DeskPet.EditorTools
{
    /// <summary>
    /// P3a：生成独立 Release 场景对（不引用 DaFeiYu 资源，常驻组件根 + ModelHostUpdateDriver）。
    /// 只写 Assets/Scenes/Release/，不动现有 Dev 场景。
    /// </summary>
    public static class ReleaseSceneBuilder
    {
        public const string ReleaseDir = "Assets/Scenes/Release";
        public const string PortraitReleaseScenePath = ReleaseDir + "/PetPortraitRelease.unity";
        public const string StoryReleaseScenePath = ReleaseDir + "/StoryLandscapeRelease.unity";
        private const string ModelAssetRoot = "Assets/Live2D/Model/";

        [MenuItem("Mobile CI/Release/1 · 建 Release 场景对")]
        public static void BuildAll()
        {
            try
            {
                if (!AssetDatabase.IsValidFolder(ReleaseDir))
                {
                    var parent = Path.GetDirectoryName(ReleaseDir).Replace('\\', '/');
                    var folder = Path.GetFileName(ReleaseDir);
                    AssetDatabase.CreateFolder(parent, folder);
                }

                BuildPortraitRelease();
                BuildStoryRelease();
                AssetDatabase.SaveAssets();
                var ok = VerifyReleaseSceneAssets();
                Debug.Log("CI_RELEASE_SCENES result=" + (ok ? "PASS" : "FAIL")
                    + " portrait=" + PortraitReleaseScenePath
                    + " story=" + StoryReleaseScenePath);
                if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
            }
            catch (Exception e)
            {
                Debug.LogError("CI_RELEASE_SCENES exception=" + e.GetType().Name + ": " + e.Message + "\n" + e.StackTrace);
                if (Application.isBatchMode) EditorApplication.Exit(2);
            }
        }

        private static void BuildPortraitRelease()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var cam = CreateCamera(new Color(0.12f, 0.13f, 0.17f, 1f));

            // 复制 Dev 竖屏 UI 结构（Canvas/Bubble/SettingsButton/SettingsBackdrop/SettingsPanel）
            var canvasGo = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1080f, 1920f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0f;
            scaler.referencePixelsPerUnit = 100f;

            var font = MobileCi.LoadCjkFont();
            var bubbleGo = new GameObject("Bubble", typeof(RectTransform), typeof(CanvasGroup));
            bubbleGo.transform.SetParent(canvasGo.transform, false);
            var bubbleRect = bubbleGo.GetComponent<RectTransform>();
            bubbleRect.anchorMin = new Vector2(0.5f, 1f);
            bubbleRect.anchorMax = new Vector2(0.5f, 1f);
            bubbleRect.pivot = new Vector2(0.5f, 1f);
            bubbleRect.sizeDelta = new Vector2(240f, 40f);
            bubbleRect.anchoredPosition = new Vector2(0f, -134.4f);

            var bubbleShadow = MobileCi.CreateUiImage(bubbleGo.transform, "Shadow",
                Vector2.zero, Vector2.one, new Vector2(-16f, -24f), new Vector2(16f, 8f));
            var bubbleBorder = MobileCi.CreateUiImage(bubbleGo.transform, "Border",
                Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            var bubbleFill = MobileCi.CreateUiImage(bubbleGo.transform, "Fill",
                Vector2.zero, Vector2.one, new Vector2(3f, 3f), new Vector2(-3f, -3f));

            var textGo = new GameObject("Text", typeof(RectTransform), typeof(Text));
            textGo.transform.SetParent(bubbleGo.transform, false);
            var textRect = textGo.GetComponent<RectTransform>();
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(36f, 19f);
            textRect.offsetMax = new Vector2(-36f, -19f);
            var text = textGo.GetComponent<Text>();
            text.font = font;
            text.fontSize = 36;
            text.lineSpacing = 1.25f;
            text.color = new Color(0.863f, 0.922f, 1f, 1f);
            text.alignment = TextAnchor.MiddleCenter;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;
            text.text = string.Empty;

            var bubble = bubbleGo.AddComponent<PetBubble>();
            MobileCi.SetObjectReference(bubble, "_text", text);
            MobileCi.SetObjectReference(bubble, "_group", bubbleGo.GetComponent<CanvasGroup>());
            MobileCi.SetObjectReference(bubble, "_panel", bubbleRect);
            MobileCi.SetObjectReference(bubble, "_shadow", bubbleShadow);
            MobileCi.SetObjectReference(bubble, "_border", bubbleBorder);
            MobileCi.SetObjectReference(bubble, "_fill", bubbleFill);

            var settingsButton = MobileCi.CreateUiButton(canvasGo.transform, "SettingsButton", "设置", 36,
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(220f, 96f), new Vector2(-40f, -40f),
                new Color(0.16f, 0.19f, 0.27f, 0.96f), new Color(0.92f, 0.95f, 1f, 1f));

            var backdropGo = new GameObject("SettingsBackdrop", typeof(RectTransform), typeof(Image), typeof(Button));
            backdropGo.transform.SetParent(canvasGo.transform, false);
            var backdropRect = (RectTransform)backdropGo.transform;
            backdropRect.anchorMin = Vector2.zero;
            backdropRect.anchorMax = Vector2.one;
            backdropRect.offsetMin = Vector2.zero;
            backdropRect.offsetMax = Vector2.zero;
            var backdropImage = backdropGo.GetComponent<Image>();
            backdropImage.color = new Color(0f, 0f, 0f, 0.35f);
            backdropImage.raycastTarget = true;
            var backdropButton = backdropGo.GetComponent<Button>();
            backdropButton.targetGraphic = backdropImage;

            var panelGo = new GameObject("SettingsPanel", typeof(RectTransform));
            panelGo.transform.SetParent(canvasGo.transform, false);
            var panelRect = (RectTransform)panelGo.transform;
            panelRect.anchorMin = new Vector2(0.5f, 0f);
            panelRect.anchorMax = new Vector2(0.5f, 0f);
            panelRect.pivot = new Vector2(0.5f, 0f);
            panelRect.sizeDelta = new Vector2(900f, 1500f);
            panelRect.anchoredPosition = new Vector2(0f, 30f);

            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));

            var hostGo = new GameObject("ModelHostRoot");
            var bridge = Add<ParamBridge>(hostGo);
            var mouth = Add<MouthSync>(hostGo);
            var gaze = Add<PetGaze>(hostGo);
            var expressions = Add<PetExpressions>(hostGo);
            var motion = Add<PetIdleMotion>(hostGo);
            var poke = Add<PetPokeFx>(hostGo);
            var sleep = Add<PetSleep>(hostGo);
            var shadow = Add<PetShadow>(hostGo);
            var finalApply = Add<PetFinalApply>(hostGo);
            var interact = Add<PetInteract>(hostGo);
            var zoom = Add<PetModelZoom>(hostGo);
            var idleActions = Add<PetIdleActions>(hostGo);
            var preview = Add<ModelIdlePreview>(hostGo);
            var controller = Add<PetController>(hostGo);
            var chatter = Add<PetChatter>(hostGo);
            var host = Add<ModelHost>(hostGo);
            var driver = Add<ModelHostUpdateDriver>(hostGo);

            ClearHostModelReferences(hostGo, bridge, mouth, gaze, expressions, motion, poke, sleep,
                shadow, finalApply, interact, zoom, host, driver);
            WireHostComponentRefs(hostGo, bridge, mouth, gaze, expressions, motion, poke, sleep,
                shadow, finalApply, interact, controller, chatter);
            MobileCi.SetObjectReference(interact, "_pet", controller);
            MobileCi.SetObjectReference(interact, "_bubble", bubble);
            MobileCi.SetObjectReference(interact, "_camera", cam);
            MobileCi.SetBool(interact, "_inputEnabled", true);
            MobileCi.SetObjectReference(zoom, "_camera", cam);
            MobileCi.SetObjectReference(chatter, "_bubble", bubble);
            MobileCi.SetObjectReference(chatter, "_mouth", mouth);
            MobileCi.SetObjectReference(controller, "_bridge", bridge);
            MobileCi.SetObjectReference(controller, "_mouth", mouth);

            var rootGo = new GameObject("GameRoot");
            var sceneOrientation = rootGo.AddComponent<SceneOrientation>();
            MobileCi.SetBool(sceneOrientation, "_landscape", false);
            var settingsPanel = rootGo.AddComponent<SettingsPanel>();
            MobileCi.SetObjectReference(settingsPanel, "_panelRoot", panelRect);
            MobileCi.SetObjectReference(settingsPanel, "_backdrop", backdropGo);
            MobileCi.SetObjectReference(settingsPanel, "_openButton", settingsButton);
            MobileCi.SetObjectReference(settingsPanel, "_font", font);
            MobileCi.SetObjectReference(settingsPanel, "_interact", interact);
            MobileCi.SetObjectReference(settingsPanel, "_bubble", bubble);
            MobileCi.SetObjectReference(settingsPanel, "_idle", preview);
            MobileCi.SetObjectReference(settingsPanel, "_mouth", mouth);
            MobileCi.SetObjectReference(settingsPanel, "_expressions", expressions);
            MobileCi.SetObjectReference(settingsPanel, "_idleMotion", motion);
            MobileCi.SetObjectReference(settingsPanel, "_chatter", chatter);
            MobileCi.SetObjectReference(settingsPanel, "_modelZoom", zoom);
            MobileCi.SetObjectReference(settingsPanel, "_modelRoot", null);
            MobileCi.SetString(settingsPanel, "_modelFile", string.Empty);
            SetInt(settingsPanel, "_motionCount", 0);

            SaveScene(scene, PortraitReleaseScenePath);
        }

        private static void BuildStoryRelease()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var cam = CreateCamera(new Color(0.09f, 0.10f, 0.14f, 1f));

            var canvasGo = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGo.transform.SetParent(null, false);
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            scaler.referencePixelsPerUnit = 100f;

            var topBarGo = new GameObject("TopBar", typeof(RectTransform), typeof(Image));
            topBarGo.transform.SetParent(canvasGo.transform, false);
            var topBarRect = (RectTransform)topBarGo.transform;
            topBarRect.anchorMin = new Vector2(0f, 1f);
            topBarRect.anchorMax = new Vector2(1f, 1f);
            topBarRect.pivot = new Vector2(0.5f, 1f);
            topBarRect.sizeDelta = new Vector2(0f, 92f);
            topBarRect.anchoredPosition = Vector2.zero;
            var topBarImage = topBarGo.GetComponent<Image>();
            topBarImage.color = new Color(0.05f, 0.06f, 0.09f, 0.72f);
            topBarImage.raycastTarget = false;

            var title = MobileCi.CreateUiText(topBarGo.transform, "Title", 36, TextAnchor.MiddleLeft,
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(720f, 52f), new Vector2(60f, -20f),
                new Color(0.93f, 0.96f, 1f, 1f), "章节");
            var step = MobileCi.CreateUiText(topBarGo.transform, "Step", 28, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(520f, 52f), new Vector2(0f, -20f),
                new Color(0.70f, 0.78f, 0.92f, 1f), "");
            var bond = MobileCi.CreateUiText(topBarGo.transform, "Bond", 28, TextAnchor.MiddleRight,
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(260f, 52f), new Vector2(-340f, -20f),
                new Color(0.80f, 0.88f, 1f, 1f), "羁绊 +0");
            var exitButton = MobileCi.CreateUiButton(topBarGo.transform, "ExitButton", "退出", 26,
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(150f, 60f), new Vector2(-60f, -16f),
                new Color(0.16f, 0.19f, 0.27f, 0.96f), new Color(0.92f, 0.95f, 1f, 1f));

            var dialogGo = new GameObject("Dialog", typeof(RectTransform), typeof(Image));
            dialogGo.transform.SetParent(canvasGo.transform, false);
            var dialogRect = (RectTransform)dialogGo.transform;
            dialogRect.anchorMin = new Vector2(0f, 0f);
            dialogRect.anchorMax = new Vector2(1f, 0f);
            dialogRect.pivot = new Vector2(0.5f, 0f);
            dialogRect.sizeDelta = new Vector2(-120f, 340f);
            dialogRect.anchoredPosition = new Vector2(0f, 36f);
            var dialogImage = dialogGo.GetComponent<Image>();
            dialogImage.color = new Color(0.05f, 0.06f, 0.09f, 0.99f);
            dialogImage.raycastTarget = false;

            MobileCi.CreateUiText(dialogGo.transform, "Speaker", 28, TextAnchor.MiddleLeft,
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(200f, 44f), new Vector2(44f, -14f),
                new Color(1f, 0.73f, 0.84f, 1f), "她");
            var reply = MobileCi.CreateUiText(dialogGo.transform, "Reply", 24, TextAnchor.MiddleLeft,
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(1000f, 40f), new Vector2(44f, -56f),
                new Color(1f, 0.72f, 0.82f, 1f), "");
            var body = MobileCi.CreateUiText(dialogGo.transform, "Body", 27, TextAnchor.UpperLeft,
                new Vector2(0f, 0f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero,
                new Color(0.95f, 0.97f, 1f, 1f), "");
            var bodyRect = (RectTransform)body.transform;
            bodyRect.anchorMin = Vector2.zero;
            bodyRect.anchorMax = Vector2.one;
            bodyRect.pivot = new Vector2(0.5f, 0.5f);
            bodyRect.offsetMin = new Vector2(44f, 22f);
            bodyRect.offsetMax = new Vector2(-620f, -96f);

            var choiceRootGo = new GameObject("Choices", typeof(RectTransform), typeof(VerticalLayoutGroup));
            choiceRootGo.transform.SetParent(dialogGo.transform, false);
            var choiceRect = (RectTransform)choiceRootGo.transform;
            choiceRect.anchorMin = new Vector2(1f, 0f);
            choiceRect.anchorMax = new Vector2(1f, 1f);
            choiceRect.pivot = new Vector2(1f, 0.5f);
            choiceRect.sizeDelta = new Vector2(546f, -48f);
            choiceRect.anchoredPosition = new Vector2(-24f, 0f);
            var layout = choiceRootGo.GetComponent<VerticalLayoutGroup>();
            layout.spacing = 12f;
            layout.childControlHeight = false;
            layout.childControlWidth = true;
            layout.childForceExpandHeight = false;
            layout.childForceExpandWidth = true;
            layout.childAlignment = TextAnchor.MiddleLeft;

            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));

            var hostGo = new GameObject("ModelHostRoot");
            var bridge = Add<ParamBridge>(hostGo);
            var mouth = Add<MouthSync>(hostGo);
            var gaze = Add<PetGaze>(hostGo);
            var expressions = Add<PetExpressions>(hostGo);
            var motion = Add<PetIdleMotion>(hostGo);
            var poke = Add<PetPokeFx>(hostGo);
            var sleep = Add<PetSleep>(hostGo);
            var shadow = Add<PetShadow>(hostGo);
            var finalApply = Add<PetFinalApply>(hostGo);
            var interact = Add<PetInteract>(hostGo);
            var host = Add<ModelHost>(hostGo);
            var driver = Add<ModelHostUpdateDriver>(hostGo);

            ClearHostModelReferences(hostGo, bridge, mouth, gaze, expressions, motion, poke, sleep,
                shadow, finalApply, interact, null, host, driver);
            WireHostComponentRefs(hostGo, bridge, mouth, gaze, expressions, motion, poke, sleep,
                shadow, finalApply, interact, null, null);
            MobileCi.SetObjectReference(interact, "_camera", cam);
            MobileCi.SetBool(interact, "_inputEnabled", false);

            var rootGo = new GameObject("StoryRoot");
            var sceneOrientation = rootGo.AddComponent<SceneOrientation>();
            MobileCi.SetBool(sceneOrientation, "_landscape", true);
            var view = rootGo.AddComponent<StoryView>();
            MobileCi.SetObjectReference(view, "_titleText", title);
            MobileCi.SetObjectReference(view, "_stepText", step);
            MobileCi.SetObjectReference(view, "_bondText", bond);
            MobileCi.SetObjectReference(view, "_replyText", reply);
            MobileCi.SetObjectReference(view, "_dialogText", body);
            MobileCi.SetObjectReference(view, "_choiceRoot", choiceRect);
            MobileCi.SetObjectReference(view, "_exitButton", exitButton);
            MobileCi.SetObjectReference(view, "_modelRoot", null);
            MobileCi.SetObjectReference(view, "_mouth", mouth);
            MobileCi.SetObjectReference(view, "_camera", cam);
            MobileCi.SetFloat(view, "_dialogTopFraction", 0.348f);
            MobileCi.SetFloat(view, "_topBarFraction", 0.085f);

            SaveScene(scene, StoryReleaseScenePath);
        }

        private static Camera CreateCamera(Color background)
        {
            var camGo = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener));
            camGo.tag = "MainCamera";
            camGo.transform.rotation = Quaternion.identity;
            camGo.transform.position = new Vector3(-0.0000003874302f, -0.02389595f, -10f);
            var cam = camGo.GetComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = 0.9783978f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = background;
            cam.nearClipPlane = 0.01f;
            cam.farClipPlane = 100f;
            return cam;
        }

        private static T Add<T>(GameObject go) where T : Component
        {
            var component = go.GetComponent<T>();
            return component != null ? component : go.AddComponent<T>();
        }

        private static void ClearHostModelReferences(GameObject hostGo, ParamBridge bridge, MouthSync mouth,
            PetGaze gaze, PetExpressions expressions, PetIdleMotion motion, PetPokeFx poke, PetSleep sleep,
            PetShadow shadow, PetFinalApply finalApply, PetInteract interact, PetModelZoom zoom,
            ModelHost host, ModelHostUpdateDriver driver)
        {
            MobileCi.SetObjectReference(host, "_builtInModel", null);
            MobileCi.SetObjectReference(bridge, "_model", null);
            MobileCi.SetObjectReference(motion, "_idleClip", null);
            MobileCi.SetObjectReference(motion, "_controller", null);
            MobileCi.SetStringArrayField(motion, "_actionNames", new string[0]);
            MobileCi.SetObjectArrayField(motion, "_actionClips", new UnityEngine.Object[0]);
            MobileCi.SetObjectReference(expressions, "_bridge", null);
            MobileCi.SetObjectReference(poke, "_bridge", null);
            MobileCi.SetObjectReference(sleep, "_bridge", null);
            MobileCi.SetObjectReference(interact, "_modelRoot", null);
            MobileCi.SetObjectReference(interact, "_expressions", null);
            MobileCi.SetObjectReference(interact, "_bridge", null);
            MobileCi.SetObjectReference(finalApply, "_expressions", null);
            MobileCi.SetObjectReference(finalApply, "_mouth", null);
            MobileCi.SetObjectReference(finalApply, "_gaze", null);
            MobileCi.SetObjectReference(finalApply, "_idleMotion", null);
            MobileCi.SetObjectReference(finalApply, "_pokeFx", null);
            MobileCi.SetObjectReference(finalApply, "_sleep", null);
            MobileCi.SetObjectReference(finalApply, "_preview", null);
            MobileCi.SetObjectReference(finalApply, "_idleActions", null);
            MobileCi.SetObjectReference(finalApply, "_shadow", null);
            if (zoom != null) MobileCi.SetObjectReference(zoom, "_modelRoot", null);
            if (driver != null) MobileCi.SetObjectReference(driver, "_finalApply", finalApply);
        }

        private static void WireHostComponentRefs(GameObject hostGo, ParamBridge bridge, MouthSync mouth,
            PetGaze gaze, PetExpressions expressions, PetIdleMotion motion, PetPokeFx poke, PetSleep sleep,
            PetShadow shadow, PetFinalApply finalApply, PetInteract interact, PetController controller,
            PetChatter chatter)
        {
            MobileCi.SetObjectReference(gaze, "_bridge", bridge);
            MobileCi.SetObjectReference(expressions, "_bridge", bridge);
            MobileCi.SetObjectReference(motion, "_bridge", bridge);
            MobileCi.SetObjectReference(poke, "_bridge", bridge);
            MobileCi.SetObjectReference(sleep, "_bridge", bridge);
            MobileCi.SetObjectReference(interact, "_bridge", bridge);
            MobileCi.SetObjectReference(interact, "_expressions", expressions);
            MobileCi.SetObjectReference(finalApply, "_expressions", expressions);
            MobileCi.SetObjectReference(finalApply, "_mouth", mouth);
            MobileCi.SetObjectReference(finalApply, "_gaze", gaze);
            MobileCi.SetObjectReference(finalApply, "_idleMotion", motion);
            MobileCi.SetObjectReference(finalApply, "_pokeFx", poke);
            MobileCi.SetObjectReference(finalApply, "_sleep", sleep);
            MobileCi.SetObjectReference(finalApply, "_idleActions",
                hostGo.GetComponent<PetIdleActions>());
            MobileCi.SetObjectReference(finalApply, "_preview",
                hostGo.GetComponent<ModelIdlePreview>());
            MobileCi.SetObjectReference(finalApply, "_shadow", shadow);
            if (controller != null)
            {
                MobileCi.SetObjectReference(controller, "_bridge", bridge);
                MobileCi.SetObjectReference(controller, "_mouth", mouth);
            }
        }

        private static void SaveScene(UnityEngine.SceneManagement.Scene scene, string path)
        {
            var saved = EditorSceneManager.SaveScene(scene, path);
            if (!saved)
            {
                throw new IOException("保存 Release 场景失败：" + path);
            }

            Debug.Log("CI_RELEASE_SCENE_SAVED path=" + path);
        }

        private static bool VerifyReleaseSceneAssets()
        {
            var ok = true;
            foreach (var path in new[] { PortraitReleaseScenePath, StoryReleaseScenePath })
            {
                if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) == null)
                {
                    Debug.LogError("CI_RELEASE_SCENE_CHECK missing=" + path);
                    ok = false;
                    continue;
                }

                var deps = AssetDatabase.GetDependencies(path, true);
                var modelDeps = deps.Where(d => d.StartsWith(ModelAssetRoot, StringComparison.OrdinalIgnoreCase)
                    || d.Contains("DaFeiYu") || d.Contains("大肥鱼")).ToArray();
                Debug.Log("CI_RELEASE_SCENE_CHECK path=" + path + " deps=" + deps.Length
                    + " modelDeps=" + modelDeps.Length
                    + (modelDeps.Length > 0 ? " refs=" + string.Join(",", modelDeps) : " ok=True"));
                if (modelDeps.Length > 0) ok = false;
            }

            return ok;
        }

        private static void SetInt(UnityEngine.Object target, string fieldName, int value)
        {
            if (target == null) return;
            var serialized = new SerializedObject(target);
            var property = serialized.FindProperty(fieldName);
            if (property == null)
            {
                Debug.LogWarning("CI_WARN 找不到字段 " + fieldName + "（" + target.GetType().Name + "）");
                return;
            }

            property.intValue = value;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        [MenuItem("Mobile CI/Release/2 · 设 Dev 默认 define")]
        public static void EnsureDevDefaultDefine()
        {
            MobileCi.SetDevBundledModelDefine();
            AssetDatabase.SaveAssets();
            Debug.Log("CI_RELEASE_DEFINE dev=" + MobileCi.BundledModelDefine
                + " android=[" + PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android) + "]"
                + " standalone=[" + PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Standalone) + "]");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
    }
}
