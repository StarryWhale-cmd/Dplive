using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using DeskPet.Dev;
using DeskPet.Import;
using DeskPet.Story;
using Live2D.Cubism.Core;
using Live2D.Cubism.Framework;
using Live2D.Cubism.Framework.Raycasting;
using Live2D.Cubism.Rendering;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace DeskPet.EditorTools
{
    /// <summary>
    /// 手机端工程的自检 / 验收脚手架。
    ///
    /// 用法（先关掉 Unity，再用 batchmode 跑，不然会报 project already open）：
    ///   Unity.exe -batchmode -projectPath &lt;工程&gt; -executeMethod DeskPet.EditorTools.MobileCi.BuildCheckScene -logFile -
    ///   Unity.exe -batchmode -projectPath &lt;工程&gt; -executeMethod DeskPet.EditorTools.MobileCi.PlayVerify   -logFile -
    ///
    /// PlayVerify 会真的进 Play 模式，按 720x1280 抓若干张图 + 记录参数曲线，
    /// 结果写到 &lt;工程&gt;/Logs/ci/（Logs 已在 .gitignore 里）。图形设备不可用会直接报出来。
    /// </summary>
    public static class MobileCi
    {
        public const string CheckScenePath = "Assets/Scenes/ModelCheck.unity";
        public const string PortraitScenePath = "Assets/Scenes/PetPortrait.unity";
        public const string StoryScenePath = "Assets/Scenes/StoryLandscape.unity";
        public const string ReleasePortraitScenePath = "Assets/Scenes/Release/PetPortraitRelease.unity";
        public const string ReleaseStoryScenePath = "Assets/Scenes/Release/StoryLandscapeRelease.unity";
        public const string BundledModelDefine = "DESKPET_BUNDLED_MODEL";
        public const string ModelDir = "Assets/Live2D/Model/DaFeiYu";

        public const string PlayStateKey = "DeskPet.MobileCi.PlayState";
        public const string PlayStateRunning = "running";
        public const string PlayStateDone = "done";
        public const string ModeKey = "DeskPet.MobileCi.Mode";

        public const string ModeBasic = "basic";
        public const string ModeStep2 = "step2";
        public const string ModePortrait = "portrait";
        public const string ModeStory = "story";
        public const string ModeFlow = "flow";

        public static string ProjectRoot => Path.GetFullPath(Path.Combine(Application.dataPath, ".."));

        public static string CiOutDir => Path.Combine(ProjectRoot, "Logs", "ci");

        private const float PortraitAspect = 9f / 16f;
        private const float FramingMargin = 1.08f;

        // ---------------------------------------------------------------- 建场景

        [MenuItem("Mobile CI/1 · 建模型验收场景")]
        public static void BuildCheckScene()
        {
            var prefab = FindModelPrefab();
            if (prefab == null)
            {
                Fail(2, "找不到大肥鱼 prefab（" + ModelDir + " 下没有 .prefab）");
                return;
            }

            LogEnvironment();

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            var camGo = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener));
            camGo.tag = "MainCamera";
            camGo.transform.rotation = Quaternion.identity;

            var cam = camGo.GetComponent<Camera>();
            cam.orthographic = true;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.12f, 0.13f, 0.17f, 1f);
            cam.nearClipPlane = 0.01f;
            cam.farClipPlane = 100f;

            // 临时预览组件（呼吸 + 眨眼），只加在这个 prefab 实例上，不动模型 prefab 本身。
            if (instance.GetComponent<ModelIdlePreview>() == null)
            {
                instance.AddComponent<ModelIdlePreview>();
            }

            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(CheckScenePath) != null)
            {
                AssetDatabase.DeleteAsset(CheckScenePath);
            }

            EditorSceneManager.SaveScene(scene, CheckScenePath);
            AssetDatabase.SaveAssets();

            // 重新打开一次：只有场景加载时 Cubism 组件才会 OnEnable 并生成 mesh，
            // 刚 Instantiate 完拿到的包围盒是空的，量不出取景尺寸。
            EditorSceneManager.OpenScene(CheckScenePath, OpenSceneMode.Single);

            var loadedCam = Camera.main;
            var loadedModel = UnityEngine.Object.FindObjectOfType<CubismModel>();
            var modelRoot = loadedModel != null ? loadedModel.gameObject : null;
            var renderController = loadedModel != null ? loadedModel.GetComponent<CubismRenderController>() : null;

            Debug.Log("CI_INFO reopened model=" + (loadedModel != null)
                + " revived=" + (loadedModel != null && loadedModel.IsRevived)
                + " drawables=" + (loadedModel != null ? loadedModel.Drawables.Length : -1)
                + " rendererInit=" + (renderController != null && renderController.IsInitialized));

            var bounds = modelRoot != null ? ComputeBounds(modelRoot) : new Bounds();
            var drawableBounds = loadedModel != null ? ComputeDrawableBounds(loadedModel) : new Bounds();
            var framingSource = "renderers";
            if (drawableBounds.size.sqrMagnitude > 1e-8f)
            {
                // 编辑模式下 mesh 是运行时生成的，MeshRenderer.bounds 可能还是空的；
                // 用 drawable 的顶点算包围盒最可靠。
                bounds = drawableBounds;
                framingSource = "drawables";
            }

            var framed = false;
            if (loadedCam != null && bounds.size.sqrMagnitude > 1e-8f)
            {
                FrameCamera(loadedCam, loadedCam.transform, bounds);
                framed = true;
            }
            else if (loadedCam != null)
            {
                loadedCam.orthographicSize = 3f;
                loadedCam.transform.position = new Vector3(0f, 0f, -10f);
            }

            if (loadedCam != null)
            {
                EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene());
                AssetDatabase.SaveAssets();
            }

            Debug.Log("CI_OK scene=" + CheckScenePath
                + " framed=" + framed
                + " framingSource=" + framingSource
                + " orthoSize=" + (loadedCam != null ? F(loadedCam.orthographicSize) : "?")
                + " camPos=" + (loadedCam != null ? V(loadedCam.transform.position) : "?")
                + " boundsCenter=" + V(bounds.center) + " boundsSize=" + V(bounds.size)
                + " graphics=" + SystemInfo.graphicsDeviceType);

            if (Application.isBatchMode)
            {
                EditorApplication.Exit(0);
            }
        }

        // ---------------------------------------------------------------- Play 验收

        [MenuItem("Mobile CI/2 · Play 验收（截图 + 参数）")]
        public static void PlayVerify()
        {
            StartPlaySession(ModeBasic);
        }

        [MenuItem("Mobile CI/4 · Play 验收：步骤 2 脚本")]
        public static void PlayVerifyStep2()
        {
            StartPlaySession(ModeStep2);
        }

        internal static void VerifyDisplayQuality()
        {
            var original = SettingsStore.Current;
            var originalTarget = Application.targetFrameRate;
            var originalAa = QualitySettings.antiAliasing;
            var originalMip = QualitySettings.globalTextureMipmapLimit;
            var originalVSync = QualitySettings.vSyncCount;
            var test = new PetSettings();
            var ok = true;

            foreach (var fps in new[] { 30, 45, 60 })
            {
                for (var quality = 0; quality <= 2; quality++)
                {
                    test.fps = fps;
                    test.quality = quality;
                    DisplayQuality.Apply(test);

                    var aaTable = new[] { 0, 2, 4 };
                    var mipTable = new[] { 1, 1, 0 };
                    var expectedAa = aaTable[quality];
                    var expectedMip = mipTable[quality];
                    var pass = Application.targetFrameRate == fps
                        && QualitySettings.antiAliasing == expectedAa
                        && QualitySettings.globalTextureMipmapLimit == expectedMip;
                    ok &= pass;
                    Debug.Log("CI_DISPLAY_ACCEPT fps=" + fps + " quality=" + quality
                        + " target=" + Application.targetFrameRate
                        + " aa=" + QualitySettings.antiAliasing
                        + " mip=" + QualitySettings.globalTextureMipmapLimit
                        + " ok=" + pass);
                }
            }

            // P2-b：旧存档 fps=0/非法值必须回退 45，不能显示 45 却实际不限帧
            test.fps = 0;
            test.quality = 1;
            DisplayQuality.Apply(test);
            var invalidPass = Application.targetFrameRate == 45;
            ok &= invalidPass;
            Debug.Log("CI_DISPLAY_ACCEPT invalid_fps=0 target=" + Application.targetFrameRate
                + " expected=45 ok=" + invalidPass);

            Application.targetFrameRate = originalTarget;
            QualitySettings.antiAliasing = originalAa;
            QualitySettings.globalTextureMipmapLimit = originalMip;
            QualitySettings.vSyncCount = originalVSync;
            Debug.Log("CI_DISPLAY_ACCEPT overall ok=" + ok);
            if (!ok)
            {
                DisplayQualityFailed = true;
            }
        }

        internal static bool DisplayQualityFailed;

        [MenuItem("Mobile CI/7 · Play 验收：竖屏宠物场景")]
        public static void PlayVerifyPortrait()
        {
            // P0-3 测试卫生：与真机 pm clear 等价，使用默认设置验收
            SettingsStore.ResetToDefaults();
            DisplayQualityFailed = false;
            Debug.Log("CI_HYGIENE reset=settings device_cmd=adb shell pm clear com.DefaultCompany.Myproject");
            StartPlaySession(ModePortrait);
        }

        [MenuItem("Mobile CI/9 · Play 验收：横屏剧情场景")]
        public static void PlayVerifyStory()
        {
            StartPlaySession(ModeStory);
        }

        [MenuItem("Mobile CI/11 · Play 验收：竖屏→剧情→竖屏")]
        public static void PlayVerifyFlow()
        {
            StartPlaySession(ModeFlow);
        }

        private static void StartPlaySession(string mode)
        {
            var scenePath = mode == ModePortrait ? PortraitScenePath
                : (mode == ModeStory ? StoryScenePath : (mode == ModeFlow ? PortraitScenePath : CheckScenePath));
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath) == null)
            {
                Fail(2, "验收场景不存在：" + scenePath);
                return;
            }

            Directory.CreateDirectory(CiOutDir);

            // 每次验收前清掉上一轮的截图，免得新旧混在一起。
            foreach (var png in Directory.GetFiles(CiOutDir, "*.png"))
            {
                File.Delete(png);
            }

            SessionState.SetString(PlayStateKey, PlayStateRunning);
            SessionState.SetString(ModeKey, mode);
            LogEnvironment();

            EditorSceneManager.OpenScene(scenePath);
            EditorApplication.delayCall += () =>
            {
                Debug.Log("CI_INFO entering play mode mode=" + mode + " scene=" + scenePath);
                EditorApplication.isPlaying = true;
            };
        }

        // ---------------------------------------------------------------- 竖屏宠物场景

        [MenuItem("Mobile CI/5 · 建竖屏宠物场景")]
        public static void BuildPortraitScene()
        {
            var prefab = FindModelPrefab();
            if (prefab == null)
            {
                Fail(2, "找不到大肥鱼 prefab（" + ModelDir + "）");
                return;
            }

            LogEnvironment();

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var model = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            model.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            if (model.GetComponent<ParamBridge>() == null)
            {
                model.AddComponent<ParamBridge>();
            }

            if (model.GetComponent<MouthSync>() == null)
            {
                model.AddComponent<MouthSync>();
            }

            if (model.GetComponent<PetController>() == null)
            {
                model.AddComponent<PetController>();
            }

            if (model.GetComponent<ModelIdlePreview>() == null)
            {
                model.AddComponent<ModelIdlePreview>();
            }

            if (model.GetComponent<PetIdleActions>() == null)
            {
                model.AddComponent<PetIdleActions>();
            }

            if (model.GetComponent<PetGaze>() == null)
            {
                model.AddComponent<PetGaze>();
            }

            if (model.GetComponent<PetShadow>() == null)
            {
                model.AddComponent<PetShadow>();
            }

            if (model.GetComponent<PetSleep>() == null)
            {
                model.AddComponent<PetSleep>();
            }

            if (model.GetComponent<PetPokeFx>() == null)
            {
                model.AddComponent<PetPokeFx>();
            }

            if (model.GetComponent<PetFinalApply>() == null)
            {
                model.AddComponent<PetFinalApply>();
            }

            if (model.GetComponent<CubismRaycaster>() == null)
            {
                model.gameObject.AddComponent<CubismRaycaster>();
            }

            var modelComponent = model.GetComponent<CubismModel>();
            foreach (var drawable in modelComponent.Drawables)
            {
                if (drawable.GetComponent<CubismRaycastable>() == null)
                {
                    drawable.gameObject.AddComponent<CubismRaycastable>();
                }
            }

            AttachModelMotion(model);
            AssignExpressionList(model);

            var camGo = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener));
            camGo.tag = "MainCamera";
            camGo.transform.rotation = Quaternion.identity;
            var cam = camGo.GetComponent<Camera>();
            cam.orthographic = true;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.12f, 0.13f, 0.17f, 1f);
            cam.nearClipPlane = 0.01f;
            cam.farClipPlane = 100f;

            var canvasGo = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1080f, 1920f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0f; // 0 = 匹配宽度（交接说明：匹配宽度 1080）
            scaler.referencePixelsPerUnit = 100f;

            // 气泡：对照 reference/desktop-renderer/index.html:99-113
            // （top 7%、max-width 78%、圆角 14、padding 7×13、13px/1.45、深蓝半透明 + 蓝边 + 阴影）
            var bubbleGo = new GameObject("Bubble", typeof(RectTransform), typeof(CanvasGroup));
            bubbleGo.transform.SetParent(canvasGo.transform, false);
            var bubbleRect = bubbleGo.GetComponent<RectTransform>();
            bubbleRect.anchorMin = new Vector2(0.5f, 1f);
            bubbleRect.anchorMax = new Vector2(0.5f, 1f);
            bubbleRect.pivot = new Vector2(0.5f, 1f);
            bubbleRect.sizeDelta = new Vector2(240f, 40f);
            bubbleRect.anchoredPosition = new Vector2(0f, -134.4f);

            var bubbleShadow = CreateUiImage(bubbleGo.transform, "Shadow",
                Vector2.zero, Vector2.one, new Vector2(-16f, -24f), new Vector2(16f, 8f));
            var bubbleBorder = CreateUiImage(bubbleGo.transform, "Border",
                Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            var bubbleFill = CreateUiImage(bubbleGo.transform, "Fill",
                Vector2.zero, Vector2.one, new Vector2(3f, 3f), new Vector2(-3f, -3f));

            var textGo = new GameObject("Text", typeof(RectTransform), typeof(Text));
            textGo.transform.SetParent(bubbleGo.transform, false);
            var textRect = textGo.GetComponent<RectTransform>();
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(36f, 19f);
            textRect.offsetMax = new Vector2(-36f, -19f);
            var text = textGo.GetComponent<Text>();
            text.font = LoadCjkFont();
            var fontName = text.font != null ? text.font.name : "null";
            text.fontSize = 36; // 桌面 13px @1000 宽窗口，按 1080p≈393dp 换算（×2.75）
            text.lineSpacing = 1.25f;
            text.color = new Color(0.863f, 0.922f, 1f, 1f);
            text.alignment = TextAnchor.MiddleCenter;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;
            text.text = string.Empty;

            var bubble = bubbleGo.AddComponent<PetBubble>();
            SetObjectReference(bubble, "_text", text);
            SetObjectReference(bubble, "_group", bubbleGo.GetComponent<CanvasGroup>());
            SetObjectReference(bubble, "_panel", bubbleRect);
            SetObjectReference(bubble, "_shadow", bubbleShadow);
            SetObjectReference(bubble, "_border", bubbleBorder);
            SetObjectReference(bubble, "_fill", bubbleFill);

            // 主界面只留「设置」入口；剧情入口收进面板（docs/设置面板-功能对照.md §3）
            var settingsButton = CreateUiButton(canvasGo.transform, "SettingsButton", "设置", 36,
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(220f, 96f), new Vector2(-40f, -40f),
                new Color(0.16f, 0.19f, 0.27f, 0.96f), new Color(0.92f, 0.95f, 1f, 1f));

            // 全屏遮罩（0.35）+ 底部面板；面板内部全部由 SettingsPanel 运行时构建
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

            var eventSystemGo = new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));

            var rootGo = new GameObject("GameRoot");
            var sceneOrientation = rootGo.AddComponent<SceneOrientation>();
            SetBool(sceneOrientation, "_landscape", false);

            var interact = rootGo.AddComponent<PetInteract>();
            SetObjectReference(interact, "_pet", model.GetComponent<PetController>());
            SetObjectReference(interact, "_bubble", bubble);
            SetObjectReference(interact, "_modelRoot", model.transform);
            SetObjectReference(interact, "_camera", cam);

            // 表情 / 闲聊 / 人物大小
            if (model.GetComponent<PetExpressions>() == null)
            {
                model.AddComponent<PetExpressions>();
            }

            if (model.GetComponent<PetModelZoom>() == null)
            {
                model.AddComponent<PetModelZoom>();
            }

            var chatter = model.GetComponent<PetChatter>();
            if (chatter == null)
            {
                chatter = model.AddComponent<PetChatter>();
            }

            SetObjectReference(chatter, "_bubble", bubble);
            SetObjectReference(chatter, "_mouth", model.GetComponent<MouthSync>());

            var settingsPanel = rootGo.AddComponent<SettingsPanel>();
            SetObjectReference(settingsPanel, "_panelRoot", panelRect);
            SetObjectReference(settingsPanel, "_backdrop", backdropGo);
            SetObjectReference(settingsPanel, "_openButton", settingsButton);
            SetObjectReference(settingsPanel, "_font", LoadCjkFont());
            SetObjectReference(settingsPanel, "_interact", interact);
            SetObjectReference(settingsPanel, "_bubble", bubble);
            SetObjectReference(settingsPanel, "_idle", model.GetComponent<ModelIdlePreview>());
            SetObjectReference(settingsPanel, "_mouth", model.GetComponent<MouthSync>());
            SetObjectReference(settingsPanel, "_expressions", model.GetComponent<PetExpressions>());
            SetObjectReference(settingsPanel, "_idleMotion", model.GetComponent<PetIdleMotion>());
            SetObjectReference(settingsPanel, "_chatter", chatter);
            SetObjectReference(settingsPanel, "_modelZoom", model.GetComponent<PetModelZoom>());
            SetObjectReference(settingsPanel, "_modelRoot", model.transform);
            SetString(settingsPanel, "_modelFile", "大肥鱼.model3.json");

            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(PortraitScenePath) != null)
            {
                AssetDatabase.DeleteAsset(PortraitScenePath);
            }

            EditorSceneManager.SaveScene(scene, PortraitScenePath);
            AssetDatabase.SaveAssets();

            // 重新打开 → Cubism 初始化 → 才量得到 drawable 包围盒
            EditorSceneManager.OpenScene(PortraitScenePath, OpenSceneMode.Single);
            var loadedCam = Camera.main;
            var loadedModel = UnityEngine.Object.FindObjectOfType<CubismModel>();
            var bounds = loadedModel != null ? ComputeDrawableBounds(loadedModel) : new Bounds();
            var framed = false;
            if (loadedCam != null && bounds.size.sqrMagnitude > 1e-8f)
            {
                FrameCamera(loadedCam, loadedCam.transform, bounds);
                framed = true;
            }

            if (loadedCam != null)
            {
                EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene());
                AssetDatabase.SaveAssets();
            }

            Debug.Log("CI_OK portrait=" + PortraitScenePath
                + " framed=" + framed
                + " orthoSize=" + (loadedCam != null ? F(loadedCam.orthographicSize) : "?")
                + " boundsCenter=" + V(bounds.center) + " boundsSize=" + V(bounds.size)
                + " canvas=1080x1920 matchWidth=0"
                + " bubbleFont=" + fontName);

            if (Application.isBatchMode)
            {
                EditorApplication.Exit(0);
            }
        }

        private static Font _cjkFont;

        /// <summary>Cubism 待机动作：Animator + FadeController + MotionController + IDLE 片段。</summary>
        internal static void AttachModelMotion(GameObject model)
        {
            if (model == null)
            {
                return;
            }

            var animator = model.GetComponent<Animator>();
            if (animator != null && animator.runtimeAnimatorController != null)
            {
                Debug.LogWarning("CI_WARN 模型的 Animator 已经挂了 Controller，CubismMotionController 会跳过初始化");
            }

            var fade = model.GetComponent<Live2D.Cubism.Framework.MotionFade.CubismFadeController>();
            if (fade == null)
            {
                fade = model.AddComponent<Live2D.Cubism.Framework.MotionFade.CubismFadeController>();
            }

            var fadeList = AssetDatabase.LoadAssetAtPath<Live2D.Cubism.Framework.MotionFade.CubismFadeMotionList>(
                "Assets/Live2D/Model/DaFeiYu/DaFeiYu.fadeMotionList.asset");
            if (fadeList != null)
            {
                SetObjectReference(fade, "CubismFadeMotionList", fadeList);
            }
            else
            {
                Debug.LogWarning("CI_WARN 找不到 fadeMotionList");
            }

            var motion = model.GetComponent<Live2D.Cubism.Framework.Motion.CubismMotionController>();
            if (motion == null)
            {
                motion = model.AddComponent<Live2D.Cubism.Framework.Motion.CubismMotionController>();
            }

            var idleClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(
                "Assets/Live2D/Model/DaFeiYu/Animation/IDLE.anim");
            if (idleClip == null)
            {
                Debug.LogWarning("CI_WARN 找不到 IDLE.anim");
            }

            var idle = model.GetComponent<PetIdleMotion>();
            if (idle == null)
            {
                idle = model.AddComponent<PetIdleMotion>();
            }

            SetObjectReference(idle, "_idleClip", idleClip);
            SetObjectReference(idle, "_controller", motion);

            // 8 个动作：IDLE 必须在索引 0；其余按「成对切换」排序，方便动作列表阅读
            var actionNames = new[]
            {
                "IDLE",
                "默认手切举手", "举手切默认手",
                "狗尾草切换出来", "狗尾草切回默认手",
                "竖手指切出来动画", "竖手指切回默认",
                "脱捕"
            };

            var clips = new AnimationClip[actionNames.Length];
            for (var i = 0; i < actionNames.Length; i++)
            {
                clips[i] = AssetDatabase.LoadAssetAtPath<AnimationClip>(
                    "Assets/Live2D/Model/DaFeiYu/Animation/" + actionNames[i] + ".anim");
            }

            SetObjectArrayField(idle, "_actionClips", clips);
            SetStringArrayField(idle, "_actionNames", actionNames);
        }

        /// <summary>预制体里的 CubismExpressionController 没挂表情列表（ExpressionsList=0），这里补上。</summary>
        internal static void AssignExpressionList(GameObject model)
        {
            var controller = model.GetComponent<Live2D.Cubism.Framework.Expression.CubismExpressionController>();
            var list = AssetDatabase.LoadAssetAtPath<Live2D.Cubism.Framework.Expression.CubismExpressionList>(
                "Assets/Live2D/Model/DaFeiYu/DaFeiYu.expressionList.asset");

            if (controller == null || list == null)
            {
                Debug.LogWarning("CI_WARN 表情控制器或表情列表缺失：controller=" + (controller != null) + " list=" + (list != null));
                return;
            }

            SetObjectReference(controller, "ExpressionsList", list);
        }

        internal static Font LoadCjkFont()
        {
            if (_cjkFont != null)
            {
                return _cjkFont;
            }

            Font font = null;
            try
            {
                font = Font.CreateDynamicFontFromOSFont(
                    new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei", "Noto Sans CJK SC", "Arial Unicode MS" },
                    48);
            }
            catch (Exception e)
            {
                Debug.LogWarning("CI_WARN 创建中文字体失败: " + e.Message);
            }

            if (font == null)
            {
                font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            }

            _cjkFont = font;
            return font;
        }

        internal static void SetObjectArrayField(UnityEngine.Object target, string fieldName,
            UnityEngine.Object[] values)
        {
            if (target == null)
            {
                return;
            }

            var serialized = new SerializedObject(target);
            var property = serialized.FindProperty(fieldName);
            if (property == null || !property.isArray)
            {
                Debug.LogWarning("CI_WARN 找不到数组字段 " + fieldName + "（" + target.GetType().Name + "）");
                return;
            }

            property.arraySize = values.Length;
            for (var i = 0; i < values.Length; i++)
            {
                property.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
            }

            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        internal static void SetStringArrayField(UnityEngine.Object target, string fieldName, string[] values)
        {
            if (target == null)
            {
                return;
            }

            var serialized = new SerializedObject(target);
            var property = serialized.FindProperty(fieldName);
            if (property == null || !property.isArray)
            {
                Debug.LogWarning("CI_WARN 找不到数组字段 " + fieldName + "（" + target.GetType().Name + "）");
                return;
            }

            property.arraySize = values.Length;
            for (var i = 0; i < values.Length; i++)
            {
                property.GetArrayElementAtIndex(i).stringValue = values[i];
            }

            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        internal static void SetString(UnityEngine.Object target, string fieldName, string value)
        {
            if (target == null)
            {
                return;
            }

            var serialized = new SerializedObject(target);
            var property = serialized.FindProperty(fieldName);
            if (property == null)
            {
                Debug.LogWarning("CI_WARN 找不到字段 " + fieldName + "（" + target.GetType().Name + "）");
                return;
            }

            property.stringValue = value;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        internal static void SetBool(UnityEngine.Object target, string fieldName, bool value)
        {
            if (target == null)
            {
                return;
            }

            var serialized = new SerializedObject(target);
            var property = serialized.FindProperty(fieldName);
            if (property == null)
            {
                Debug.LogWarning("CI_WARN 找不到字段 " + fieldName + "（" + target.GetType().Name + "）");
                return;
            }

            property.boolValue = value;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        internal static void SetObjectReference(UnityEngine.Object target, string fieldName, UnityEngine.Object value)
        {
            if (target == null)
            {
                return;
            }

            var serialized = new SerializedObject(target);
            var property = serialized.FindProperty(fieldName);
            if (property == null)
            {
                Debug.LogWarning("CI_WARN 找不到字段 " + fieldName + "（" + target.GetType().Name + "）");
                return;
            }

            property.objectReferenceValue = value;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        // ---------------------------------------------------------------- 横屏剧情场景

        [MenuItem("Mobile CI/8 · 建横屏剧情场景")]
        public static void BuildStoryScene()
        {
            var prefab = FindModelPrefab();
            if (prefab == null)
            {
                Fail(2, "找不到大肥鱼 prefab（" + ModelDir + "）");
                return;
            }

            LogEnvironment();
            ConfigurePlayerSettings();

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var model = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            model.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            if (model.GetComponent<ParamBridge>() == null)
            {
                model.AddComponent<ParamBridge>();
            }

            if (model.GetComponent<MouthSync>() == null)
            {
                model.AddComponent<MouthSync>();
            }

            if (model.GetComponent<ModelIdlePreview>() == null)
            {
                model.AddComponent<ModelIdlePreview>();
            }

            AttachModelMotion(model);

            if (model.GetComponent<PetFinalApply>() == null)
            {
                model.AddComponent<PetFinalApply>();
            }

            var camGo = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener));
            camGo.tag = "MainCamera";
            camGo.transform.rotation = Quaternion.identity;
            var cam = camGo.GetComponent<Camera>();
            cam.orthographic = true;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.09f, 0.10f, 0.14f, 1f);
            cam.nearClipPlane = 0.01f;
            cam.farClipPlane = 100f;

            // Canvas：1920×1080，MatchWidthOrHeight = 0.5（交接说明 §12.2）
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

            // 顶部信息条：标题左 / 第 n 段中 / 羁绊右 / 退出右上（审查 P1-1：别压模型）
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

            var title = CreateUiText(topBarGo.transform, "Title", 36, TextAnchor.MiddleLeft,
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(720f, 52f), new Vector2(60f, -20f),
                new Color(0.93f, 0.96f, 1f, 1f), "章节");

            var step = CreateUiText(topBarGo.transform, "Step", 28, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(520f, 52f), new Vector2(0f, -20f),
                new Color(0.70f, 0.78f, 0.92f, 1f), "");

            var bond = CreateUiText(topBarGo.transform, "Bond", 28, TextAnchor.MiddleRight,
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(260f, 52f), new Vector2(-340f, -20f),
                new Color(0.80f, 0.88f, 1f, 1f), "羁绊 +0");

            var exitButton = CreateUiButton(topBarGo.transform, "ExitButton", "退出", 26,
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(150f, 60f), new Vector2(-60f, -16f),
                new Color(0.16f, 0.19f, 0.27f, 0.96f), new Color(0.92f, 0.95f, 1f, 1f));

            // 底部对话框：屏高约 31.5%（1080 * 0.315 ≈ 340），左边「她」+ 正文，右边选项（审查 P1-1）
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

            CreateUiText(dialogGo.transform, "Speaker", 28, TextAnchor.MiddleLeft,
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(200f, 44f), new Vector2(44f, -14f),
                new Color(1f, 0.73f, 0.84f, 1f), "她");

            var reply = CreateUiText(dialogGo.transform, "Reply", 24, TextAnchor.MiddleLeft,
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(1000f, 40f), new Vector2(44f, -56f),
                new Color(1f, 0.72f, 0.82f, 1f), "");

            var body = CreateUiText(dialogGo.transform, "Body", 27, TextAnchor.UpperLeft,
                new Vector2(0f, 0f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero,
                new Color(0.95f, 0.97f, 1f, 1f), "");
            var bodyRect = (RectTransform)body.transform;
            bodyRect.anchorMin = Vector2.zero;
            bodyRect.anchorMax = Vector2.one;
            bodyRect.pivot = new Vector2(0.5f, 0.5f);
            bodyRect.offsetMin = new Vector2(44f, 22f);
            bodyRect.offsetMax = new Vector2(-620f, -96f);

            // 选项容器：对话框内部右侧，竖排（审查 P1-1：选项放进对话框）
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

            var eventSystemGo = new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));

            var rootGo = new GameObject("StoryRoot");
            var sceneOrientation = rootGo.AddComponent<SceneOrientation>();
            SetBool(sceneOrientation, "_landscape", true);

            var view = rootGo.AddComponent<StoryView>();
            SetObjectReference(view, "_titleText", title);
            SetObjectReference(view, "_stepText", step);
            SetObjectReference(view, "_bondText", bond);
            SetObjectReference(view, "_replyText", reply);
            SetObjectReference(view, "_dialogText", body);
            SetObjectReference(view, "_choiceRoot", choiceRect);
            SetObjectReference(view, "_exitButton", exitButton);
            SetObjectReference(view, "_modelRoot", model.transform);
            SetObjectReference(view, "_mouth", model.GetComponent<MouthSync>());
            SetObjectReference(view, "_camera", cam);

            // 舞台分区：对话框顶边 0.348（36+340）/1080，顶栏 92/1080；模型只在中间这块排布
            SetFloat(view, "_dialogTopFraction", 0.348f);
            SetFloat(view, "_topBarFraction", 0.085f);

            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(StoryScenePath) != null)
            {
                AssetDatabase.DeleteAsset(StoryScenePath);
            }

            EditorSceneManager.SaveScene(scene, StoryScenePath);
            AssetDatabase.SaveAssets();

            // 重新打开 → Cubism 初始化 → 取景
            EditorSceneManager.OpenScene(StoryScenePath, OpenSceneMode.Single);
            var loadedCam = Camera.main;
            var loadedModel = UnityEngine.Object.FindObjectOfType<CubismModel>();
            var bounds = loadedModel != null ? ComputeDrawableBounds(loadedModel) : new Bounds();
            var framed = false;
            if (loadedCam != null && bounds.size.sqrMagnitude > 1e-8f)
            {
                FrameCamera(loadedCam, loadedCam.transform, bounds);
                framed = true;
            }

            if (loadedCam != null)
            {
                EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene());
                AssetDatabase.SaveAssets();
            }

            // 场景已经落盘后再登记 Build Settings，否则 GUID 会是 0
            RegisterBuildScenes();

            Debug.Log("CI_OK story=" + StoryScenePath
                + " framed=" + framed
                + " orthoSize=" + (loadedCam != null ? F(loadedCam.orthographicSize) : "?")
                + " boundsSize=" + V(bounds.size)
                + " canvas=1920x1080 match=0.5"
                + " scenes=" + EditorBuildSettings.scenes.Length);

            if (Application.isBatchMode)
            {
                EditorApplication.Exit(0);
            }
        }

        [MenuItem("Mobile CI/10 · 登记 Build Settings")]
        public static void RegisterScenesCheck()
        {
            Debug.Log("CI_SCENES portrait=" + AssetDatabase.AssetPathToGUID(PortraitScenePath)
                + " story=" + AssetDatabase.AssetPathToGUID(StoryScenePath));

            RegisterBuildScenes();

            foreach (var scene in EditorBuildSettings.scenes)
            {
                Debug.Log("CI_SCENES entry path=" + scene.path + " guid=" + scene.guid + " enabled=" + scene.enabled);
            }

            AssetDatabase.SaveAssets();
            EditorApplication.Exit(0);
        }

        public const string AndroidPackageName = "com.DefaultCompany.Myproject";
        public const string AppDisplayName = "Dplive";

        internal static void ConfigurePlayerSettings()
        {
            // 显示名用 Dplive，但 Android 包名必须保持 com.DefaultCompany.Myproject（升级旧数据目录/设置）。
            PlayerSettings.productName = AppDisplayName;
            PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android, AndroidPackageName);

            // 交接说明 §12.1：允许自动旋转，默认竖屏
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.Portrait;
            PlayerSettings.allowedAutorotateToPortrait = true;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            PlayerSettings.allowedAutorotateToLandscapeLeft = true;
            PlayerSettings.allowedAutorotateToLandscapeRight = true;

            // 皮套导入（SAF）要求 Android 7.0+；target 对齐设计文档 §12.4
            PlayerSettings.Android.minSdkVersion = (AndroidSdkVersions)24;
            PlayerSettings.Android.targetSdkVersion = (AndroidSdkVersions)34;

            // v1 只出 arm64：Cubism 插件没有 armeabi-v7a 的 .so，Mono/ARMv7 会 DllNotFound
            PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            AssetDatabase.SaveAssets();
        }

        internal static void RegisterBuildScenes()
        {
            var portraitGuid = AssetDatabase.AssetPathToGUID(PortraitScenePath);
            var storyGuid = AssetDatabase.AssetPathToGUID(StoryScenePath);

            var scenes = new List<EditorBuildSettingsScene>
            {
                new EditorBuildSettingsScene(new GUID(portraitGuid), true),
                new EditorBuildSettingsScene(new GUID(storyGuid), true)
            };

            EditorBuildSettings.scenes = scenes.ToArray();
            AssetDatabase.SaveAssets();

            // batchmode 里 EditorApplication.Exit 不会把 Build Settings 落盘（GUID 会留成 0），
            // 这里直接把 EditorBuildSettings.asset 按 Unity 的 YAML 格式写出去。
            var yaml = new StringBuilder();
            yaml.Append("%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n--- !u!1045 &1\nEditorBuildSettings:\n");
            yaml.Append("  m_ObjectHideFlags: 0\n  serializedVersion: 2\n  m_Scenes:\n");
            foreach (var scene in EditorBuildSettings.scenes)
            {
                if (!scene.enabled)
                {
                    continue;
                }

                yaml.Append("  - enabled: 1\n");
                yaml.Append("    path: ").Append(scene.path).Append('\n');
                yaml.Append("    guid: ").Append(scene.guid).Append('\n');
            }

            yaml.Append("  m_configObjects: {}\n");

            try
            {
                File.WriteAllText(
                    Path.Combine(ProjectRoot, "ProjectSettings", "EditorBuildSettings.asset"),
                    yaml.ToString(),
                    new UTF8Encoding(false));
            }
            catch (Exception e)
            {
                Debug.LogWarning("CI_WARN 写 EditorBuildSettings.asset 失败: " + e.Message);
            }

            Debug.Log("CI_INFO buildScenes=" + EditorBuildSettings.scenes.Length
                + " portraitGuid=" + portraitGuid
                + " storyGuid=" + storyGuid);
        }

        internal static Text CreateUiText(Transform parent, string name, int fontSize, TextAnchor alignment,
            Vector2 anchor, Vector2 pivot, Vector2 size, Vector2 position, Color color, string content)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);

            var rect = (RectTransform)go.transform;
            rect.anchorMin = anchor;
            rect.anchorMax = anchor;
            rect.pivot = pivot;
            rect.sizeDelta = size;
            rect.anchoredPosition = position;

            var text = go.GetComponent<Text>();
            text.font = LoadCjkFont();
            text.fontSize = fontSize;
            text.alignment = alignment;
            text.color = color;
            text.text = content ?? string.Empty;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;
            return text;
        }

        /// <summary>带边框（Outline）的正常按钮；文字子节点铺满按钮，避免出现「空方块 + 文字跑到框外」。</summary>
        internal static Button CreateUiButton(Transform parent, string name, string label, int fontSize,
            Vector2 anchor, Vector2 pivot, Vector2 size, Vector2 position, Color background, Color textColor)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button), typeof(Outline));
            go.transform.SetParent(parent, false);

            var rect = (RectTransform)go.transform;
            rect.anchorMin = anchor;
            rect.anchorMax = anchor;
            rect.pivot = pivot;
            rect.sizeDelta = size;
            rect.anchoredPosition = position;

            var image = go.GetComponent<Image>();
            image.sprite = UiSprites.RoundedRect(Mathf.RoundToInt(Mathf.Min(size.x, size.y) * 0.22f), 2);
            image.type = Image.Type.Sliced;
            image.color = background;

            var outline = go.GetComponent<Outline>();
            outline.effectColor = new Color(1f, 1f, 1f, 0.18f);
            outline.effectDistance = new Vector2(2f, -2f);

            var button = go.GetComponent<Button>();
            button.targetGraphic = image;

            var text = CreateUiText(go.transform, "Text", fontSize, TextAnchor.MiddleCenter,
                Vector2.zero, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero, textColor, label);
            var textRect = (RectTransform)text.transform;
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = Vector2.zero;
            textRect.offsetMax = Vector2.zero;

            return button;
        }

        /// <summary>九宫格圆角 Image（Sprite 在运行时由 UiSprites 生成，场景里只存层级/锚点）。</summary>
        internal static RectTransform CreateUiImage(Transform parent, string name,
            Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);

            var rect = (RectTransform)go.transform;
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.offsetMin = offsetMin;
            rect.offsetMax = offsetMax;

            var image = go.GetComponent<Image>();
            image.raycastTarget = false;
            return rect;
        }

        internal static void SetFloat(UnityEngine.Object target, string fieldName, float value)
        {
            if (target == null)
            {
                return;
            }

            var serialized = new SerializedObject(target);
            var property = serialized.FindProperty(fieldName);
            if (property == null)
            {
                Debug.LogWarning("CI_WARN 找不到字段 " + fieldName + "（" + target.GetType().Name + "）");
                return;
            }

            property.floatValue = value;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        // ---------------------------------------------------------------- 文本规则自检

        [MenuItem("Mobile CI/3 · 文本规则自检（口型）")]
        /// <summary>M1 皮套导入自检（zip 校验/解压/原子落盘）。</summary>
        public static void SelfTestImport()
        {
            Directory.CreateDirectory(CiOutDir);
            ImportSelfTest.Run(CiOutDir);

            if (Application.isBatchMode)
            {
                EditorApplication.Exit(0);
            }
        }

        /// <summary>M2 spike：打一个 Android 包，验证插件/manifest/gradle 链路（真机仍需人工装）。</summary>
        public static void BuildAndroidSpike()
        {
            ConfigurePlayerSettings();

            Directory.CreateDirectory(Path.Combine(ProjectRoot, "Builds"));

            var options = new BuildPlayerOptions
            {
                scenes = new[] { PortraitScenePath, StoryScenePath },
                locationPathName = Path.Combine(ProjectRoot, "Builds", "DeskPet-spike.apk"),
                target = BuildTarget.Android,
                options = BuildOptions.Development
            };

            var report = BuildPipeline.BuildPlayer(options);
            Debug.Log("CI_ANDROID_BUILD result=" + report.summary.result
                + " size=" + report.summary.totalSize
                + " errors=" + report.summary.totalErrors
                + " output=" + options.locationPathName);

            var ok = report.summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded;
            if (ok)
            {
                ok = VerifyApkLibraries(options.locationPathName);
            }

            if (Application.isBatchMode)
            {
                EditorApplication.Exit(ok ? 0 : 1);
            }
        }

        internal static void SetDevBundledModelDefine()
        {
            SetDefineSymbol(BuildTargetGroup.Android, BundledModelDefine, true);
            SetDefineSymbol(BuildTargetGroup.Standalone, BundledModelDefine, true);
        }

        private static void SetDefineSymbol(BuildTargetGroup group, string symbol, bool enabled)
        {
            var raw = PlayerSettings.GetScriptingDefineSymbolsForGroup(group);
            var symbols = new List<string>((raw ?? string.Empty)
                .Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries));
            var index = symbols.IndexOf(symbol);
            if (enabled && index < 0)
            {
                symbols.Add(symbol);
            }
            else if (!enabled && index >= 0)
            {
                symbols.RemoveAt(index);
            }
            else
            {
                return;
            }

            PlayerSettings.SetScriptingDefineSymbolsForGroup(group, string.Join(";", symbols));
        }

        /// <summary>Release 构建：无内置模型、无 Development，只含 Release 场景对；finally 恢复 define。</summary>
        public static void BuildAndroidRelease()
        {
            ConfigurePlayerSettings();
            var configuredPackage = PlayerSettings.GetApplicationIdentifier(BuildTargetGroup.Android);
            Debug.Log("CI_APP_ID package=" + configuredPackage + " product=" + PlayerSettings.productName);
            if (configuredPackage != AndroidPackageName)
            {
                Debug.LogError("CI_APP_ID_MISMATCH expected=" + AndroidPackageName + " actual=" + configuredPackage);
                if (Application.isBatchMode) EditorApplication.Exit(2);
                return;
            }

            Directory.CreateDirectory(Path.Combine(ProjectRoot, "Builds"));

            var scenes = new[] { ReleasePortraitScenePath, ReleaseStoryScenePath };
            var missing = scenes.Where(s => AssetDatabase.LoadAssetAtPath<SceneAsset>(s) == null).ToArray();
            if (missing.Length > 0)
            {
                Debug.LogError("CI_ANDROID_RELEASE 场景不存在：" + string.Join(",", missing));
                if (Application.isBatchMode) EditorApplication.Exit(2);
                return;
            }

            var apkPath = Path.Combine(ProjectRoot, "Builds", "DeskPet-release.apk");
            var prevAndroid = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android);
            var prevStandalone = PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Standalone);
            var ok = false;
            try
            {
                SetDefineSymbol(BuildTargetGroup.Android, BundledModelDefine, false);
                SetDefineSymbol(BuildTargetGroup.Standalone, BundledModelDefine, false);
                Debug.Log("CI_ANDROID_RELEASE_BUILD start defineOff android=["
                    + PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android)
                    + "] scenes=" + string.Join(",", scenes));

                var options = new BuildPlayerOptions
                {
                    scenes = scenes,
                    locationPathName = apkPath,
                    target = BuildTarget.Android,
                    options = BuildOptions.None
                };

                ok = VerifyReleaseScenesNoModel(scenes);
                var report = ok ? BuildPipeline.BuildPlayer(options) : null;
                if (report == null)
                {
                    Debug.LogError("CI_ANDROID_RELEASE_BUILD 跳过：Release 场景依赖检查未通过");
                }
                else
                {
                    Debug.Log("CI_ANDROID_RELEASE_BUILD result=" + report.summary.result
                        + " size=" + report.summary.totalSize
                        + " errors=" + report.summary.totalErrors
                        + " warnings=" + report.summary.totalWarnings
                        + " options=None output=" + apkPath);

                    ok = report.summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded
                        && report.summary.totalErrors == 0;
                    if (ok) ok = VerifyReleaseReportNoModel(report);
                    if (ok) ok = VerifyApkLibraries(apkPath);
                    if (ok) ok = VerifyApkNoModel(apkPath);
                }
                Debug.Log("CI_ANDROID_RELEASE_CHECK result=" + (ok ? "PASS" : "FAIL")
                    + " apk=" + apkPath);
            }
            catch (Exception e)
            {
                Debug.LogError("CI_ANDROID_RELEASE exception: " + e.GetType().Name + ": " + e.Message);
                ok = false;
            }
            finally
            {
                PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Standalone, prevStandalone);
                PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android, prevAndroid);
                AssetDatabase.SaveAssets();
                Debug.Log("CI_ANDROID_RELEASE_DEFINE_RESTORED android=["
                    + PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Android)
                    + "] standalone=["
                    + PlayerSettings.GetScriptingDefineSymbolsForGroup(BuildTargetGroup.Standalone) + "]");
            }

            if (Application.isBatchMode)
            {
                EditorApplication.Exit(ok ? 0 : 1);
            }
        }

        private static bool VerifyReleaseScenesNoModel(string[] scenes)
        {
            var bad = new List<string>();
            var depsTotal = 0;
            foreach (var scene in scenes)
            {
                if (!File.Exists(scene))
                {
                    bad.Add(scene + " (missing)");
                    continue;
                }

                var deps = AssetDatabase.GetDependencies(scene, true);
                depsTotal += deps.Length;
                foreach (var dep in deps)
                {
                    if (dep.StartsWith("Assets/Live2D/Model/", StringComparison.OrdinalIgnoreCase)
                        || dep.IndexOf("DaFeiYu", StringComparison.OrdinalIgnoreCase) >= 0
                        || dep.Contains("大肥鱼"))
                    {
                        bad.Add(scene + " -> " + dep);
                    }
                }
            }

            var ok = bad.Count == 0;
            Debug.Log("CI_APK_RELEASE_SCENE_DEPS_CHECK scenes=" + scenes.Length
                + " deps=" + depsTotal
                + " modelDeps=" + bad.Count
                + " ok=" + ok
                + (bad.Count > 0 ? " refs=" + string.Join(",", bad.Take(20)) : string.Empty));
            return ok;
        }

        private static bool VerifyReleaseReportNoModel(UnityEditor.Build.Reporting.BuildReport report)
        {
            var bad = new List<string>();
            var total = 0;
            if (report.packedAssets == null)
            {
                Debug.LogError("CI_APK_RELEASE_PACKED_CHECK packedAssets=null");
                return false;
            }

            foreach (var packed in report.packedAssets)
            {
                if (packed == null || packed.contents == null) continue;
                foreach (var content in packed.contents)
                {
                    total++;
                    var path = content.sourceAssetPath ?? string.Empty;
                    if (path.StartsWith("Assets/Live2D/Model/", StringComparison.OrdinalIgnoreCase)
                        || path.IndexOf("DaFeiYu", StringComparison.OrdinalIgnoreCase) >= 0
                        || path.Contains("大肥鱼"))
                    {
                        bad.Add(path);
                    }
                }
            }

            var ok = bad.Count == 0;
            Debug.Log("CI_APK_RELEASE_PACKED_CHECK assets=" + total
                + " modelAssets=" + bad.Count
                + " ok=" + ok
                + (total == 0 ? " note=incrementalNoPlayerDataRebuild" : string.Empty)
                + (bad.Count > 0 ? " refs=" + string.Join(",", bad.Take(20)) : string.Empty));
            return ok;
        }

        internal static bool VerifyApkNoModel(string apkPath)
        {
            var forbiddenExt = new[]
            {
                ".moc3", ".model3.json", ".exp3.json", ".motion3.json",
                ".physics3.json", ".cdi3.json", ".pose3.json", ".userdata3.json"
            };
            var markers = new[] { "大肥鱼", "DaFeiYu", "MOC3" };
            var badEntries = new List<string>();
            var badContent = new List<string>();
            var entries = 0;
            var scanned = 0;
            try
            {
                using (var stream = File.OpenRead(apkPath))
                using (var zip = new System.IO.Compression.ZipArchive(stream,
                    System.IO.Compression.ZipArchiveMode.Read))
                {
                    foreach (var entry in zip.Entries)
                    {
                        entries++;
                        var name = entry.FullName;
                        var lower = name.ToLowerInvariant();
                        if (forbiddenExt.Any(ext => lower.EndsWith(ext))
                            || name.IndexOf("DaFeiYu", StringComparison.OrdinalIgnoreCase) >= 0
                            || name.Contains("大肥鱼"))
                        {
                            badEntries.Add(name);
                        }

                        if (name.StartsWith("lib/", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        if (entry.Length == 0) continue;
                        byte[] bytes;
                        using (var s = entry.Open())
                        using (var ms = new MemoryStream())
                        {
                            s.CopyTo(ms);
                            bytes = ms.ToArray();
                        }

                        scanned++;
                        foreach (var marker in markers)
                        {
                            // 使用说明里为用户可读的模型署名（含「大肥鱼」）不是模型内容；其余标记照常扫描。
                            var attribution = marker == "大肥鱼"
                                && name.Equals("assets/help-user-guide.txt", StringComparison.OrdinalIgnoreCase);
                            if (!attribution && ContainsBytes(bytes, Encoding.UTF8.GetBytes(marker)))
                            {
                                badContent.Add(name + ":" + marker);
                            }
                        }

                        if (ContainsBytes(bytes, Encoding.UTF8.GetBytes("DebugParamProbe")))
                        {
                            badContent.Add(name + ":DebugParamProbe");
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogError("CI_APK_RELEASE_NO_MODEL exception: " + e.GetType().Name + ": " + e.Message);
                return false;
            }

            var ok = badEntries.Count == 0 && badContent.Count == 0;
            Debug.Log("CI_APK_RELEASE_NO_MODEL result=" + (ok ? "PASS" : "FAIL")
                + " entries=" + entries
                + " scanned=" + scanned
                + " badEntries=" + badEntries.Count
                + " badContent=" + badContent.Count
                + (badEntries.Count > 0 ? " entriesHit=" + string.Join(",", badEntries.Take(10)) : string.Empty)
                + (badContent.Count > 0 ? " contentHits=" + string.Join(",", badContent.Take(20)) : string.Empty)
                + " apk=" + apkPath);
            return ok;
        }

        private static bool ContainsBytes(byte[] haystack, byte[] needle)
        {
            if (haystack == null || needle == null || needle.Length == 0 || haystack.Length < needle.Length)
            {
                return false;
            }

            var limit = haystack.Length - needle.Length;
            for (var i = 0; i <= limit; i++)
            {
                if (haystack[i] != needle[0]) continue;
                var match = true;
                for (var j = 1; j < needle.Length; j++)
                {
                    if (haystack[i + j] != needle[j])
                    {
                        match = false;
                        break;
                    }
                }

                if (match) return true;
            }

            return false;
        }

        /// <summary>IL2CPP/arm64 构建后断言 APK 里真的有原生库，缺一个就失败。</summary>
        internal static bool VerifyApkLibraries(string apkPath)
        {
            var required = new[]
            {
                "lib/arm64-v8a/libil2cpp.so",
                "lib/arm64-v8a/libLive2DCubismCore.so"
            };

            try
            {
                using (var stream = File.OpenRead(apkPath))
                using (var zip = new System.IO.Compression.ZipArchive(stream,
                    System.IO.Compression.ZipArchiveMode.Read))
                {
                    var all = true;
                    foreach (var path in required)
                    {
                        var entry = zip.GetEntry(path);
                        var ok = entry != null && entry.Length > 0;
                        all &= ok;
                        Debug.Log("CI_APK_LIB " + path + " present=" + ok
                            + " size=" + (entry != null ? entry.Length : 0));
                    }

                    var count = 0;
                    foreach (var entry in zip.Entries)
                    {
                        if (entry.FullName.StartsWith("lib/", StringComparison.Ordinal))
                        {
                            count++;
                        }
                    }

                    Debug.Log("CI_APK_CHECK result=" + (all ? "PASS" : "FAIL")
                        + " required=" + required.Length
                        + " libEntries=" + count
                        + " apk=" + apkPath);
                    return all;
                }
            }
            catch (Exception e)
            {
                Debug.LogError("CI_APK_CHECK exception: " + e.Message);
                return false;
            }
        }

        private static int CountReachableEndings(StoryChapter chapter)
        {
            if (chapter == null)
            {
                return 0;
            }

            var reached = new HashSet<string>();
            var seen = new HashSet<string>();
            var queue = new Queue<string>();
            queue.Enqueue(chapter.StartNodeId);
            while (queue.Count > 0)
            {
                var nodeId = queue.Dequeue();
                if (string.IsNullOrEmpty(nodeId) || !seen.Add(nodeId))
                {
                    continue;
                }

                var node = chapter.GetNode(nodeId);
                if (node == null)
                {
                    continue;
                }

                foreach (var choice in node.Choices)
                {
                    var next = choice.Next ?? string.Empty;
                    if (next.StartsWith("end:", StringComparison.Ordinal))
                    {
                        var endingId = next.Substring(4);
                        if (chapter.GetEnding(endingId) != null)
                        {
                            reached.Add(endingId);
                        }
                    }
                    else if (next != "end" && chapter.GetNode(next) != null)
                    {
                        queue.Enqueue(next);
                    }
                }
            }

            return reached.Count;
        }

        public static void SelfTestTextRules()
        {
            var failures = 0;
            Action<string, bool> check = (name, ok) =>
            {
                if (ok)
                {
                    Debug.Log("CI_TEST PASS " + name);
                }
                else
                {
                    Debug.LogError("CI_TEST FAIL " + name);
                    failures++;
                }
            };

            check("空串静音", MouthSync.IsSilentText(""));
            check("空白静音", MouthSync.IsSilentText("   "));
            check("纯标点静音", MouthSync.IsSilentText("！？…。"));
            check("Zzz 静音", MouthSync.IsSilentText("Zzz…"));
            check("zZｚ 混写静音", MouthSync.IsSilentText("zZｚ……"));
            check("普通文本出声", !MouthSync.IsSilentText("你好"));
            check("带标点文本出声", !MouthSync.IsSilentText("你回来啦。"));
            check("「……」静音", MouthSync.IsSilentText("「……」"));
            check("Zzz+括号不算静音", !MouthSync.IsSilentText("Zzz。）"));

            string quoted;
            check("剧情取「」内容", MouthSync.TryGetQuotedText("她笑了笑。\n「你回来啦。」", out quoted)
                && quoted == "你回来啦。");
            check("剧情多段引号", MouthSync.TryGetQuotedText("「甲」「乙」", out quoted)
                && quoted == "甲乙");
            check("旁白没有引号", !MouthSync.TryGetQuotedText("他们走了。", out quoted));
            check("台词字数", MouthSync.CountSpeakableChars("你回来啦") == 4);
            check("字数去标点", MouthSync.CountSpeakableChars("你好，呀。") == 3);

            // ---- 部位判定（对照桌面版 partAt）----
            check("部位 兽耳", PetZones.Classify(0.35f, 0.10f) == PetZone.Ear);
            check("部位 兽耳边界", PetZones.Classify(0.11f, 0.10f) == PetZone.Ear);
            check("部位 头顶发", PetZones.Classify(0.05f, 0.10f) == PetZone.Hair);
            check("部位 侧发", PetZones.Classify(0.25f, 0.25f) == PetZone.Hair);
            check("部位 脸", PetZones.Classify(0f, 0.25f) == PetZone.Face);
            check("部位 头", PetZones.Classify(0f, 0.31f) == PetZone.Head);
            check("部位 胸", PetZones.Classify(0f, 0.40f) == PetZone.Chest);
            check("部位 裙", PetZones.Classify(0f, 0.50f) == PetZone.Skirt);
            check("部位 身体", PetZones.Classify(0.40f, 0.50f) == PetZone.Body);
            check("部位 尾巴", PetZones.Classify(0.30f, 0.75f) == PetZone.Tail);
            check("部位 腿", PetZones.Classify(0f, 0.80f) == PetZone.Leg);

            check("台词键 兽耳", PetZones.LineKey(PetZone.Ear) == "pokeEar");
            check("台词键 脸", PetZones.LineKey(PetZone.Face) == "pokeHead");
            check("台词键 尾", PetZones.LineKey(PetZone.Tail) == "pokeTail");
            check("台词键 腿", PetZones.LineKey(PetZone.Leg) == "pokeLow");

            // ---- 台词表 ----
            check("七处台词键齐全",
                PetLines.Has("pokeEar") && PetLines.Has("pokeHair") && PetLines.Has("pokeHead")
                && PetLines.Has("pokeBody") && PetLines.Has("pokeSkirt") && PetLines.Has("pokeTail")
                && PetLines.Has("pokeLow"));
            check("台词表非空", PetLines.Pick("pokeEar").Length > 0);
            check("台词表固定取值", PetLines.At("pokeEar", 0) == "耳、耳朵！");
            check("台词表未知键不抛异常", PetLines.Pick("不存在的键") == string.Empty);

            // ---- 剧情数据 / 状态机 ----
            StoryBook book = null;
            try
            {
                book = StoryDataLoader.LoadSync();
            }
            catch (Exception e)
            {
                Debug.LogWarning("CI_WARN 读取 stories.json 失败: " + e.Message);
            }

            check("stories.json 能加载", book != null);

            if (book != null)
            {
                check("章节数 = 4", book.Count == 4);

                var evening = book.GetChapter("evening");
                check("傍晚章节存在", evening != null);

                if (evening != null)
                {
                    check("傍晚 8 段", evening.NodeOrder.Count == 8);
                    check("傍晚 4 个结局", evening.Endings.Count == 4);
                    check("goodAt = 9", evening.GoodAt == 9);
                    check("起始节点 s1", evening.StartNodeId == "s1");
                    check("正文含「」", evening.GetNode("s1") != null && evening.GetNode("s1").Text.Contains("「"));
                }

                foreach (var id in new[] { "night", "rain" })
                {
                    var chapter = book.GetChapter(id);
                    check(id + " 章节存在", chapter != null);
                    if (chapter == null)
                    {
                        continue;
                    }

                    check(id + " 4 个结局", chapter.Endings.Count == 4);
                    check(id + " 所有结局可达", CountReachableEndings(chapter) == chapter.Endings.Count);
                }

                var badNext = 0;
                foreach (var chapter in book.Chapters.Values)
                {
                    foreach (var node in chapter.Nodes.Values)
                    {
                        foreach (var choice in node.Choices)
                        {
                            var next = choice.Next ?? string.Empty;
                            if (next.StartsWith("end:", StringComparison.Ordinal))
                            {
                                if (chapter.GetEnding(next.Substring(4)) == null)
                                {
                                    badNext++;
                                }
                            }
                            else if (next != "end" && chapter.GetNode(next) == null)
                            {
                                badNext++;
                            }
                        }
                    }
                }

                check("所有 next 有效", badNext == 0);

                if (evening != null)
                {
                    var runner = new StoryRunner();
                    runner.Start(evening);
                    var steps = 0;
                    while (!runner.IsFinished && steps < 40)
                    {
                        runner.Choose(0);
                        steps++;
                    }

                    check("一路选第一项能到结局", runner.IsFinished && steps < 40);
                    check("结局 = good", runner.Ending != null && runner.Ending.Id == "good");
                    check("羁绊分累加", runner.Score >= 9);

                    var low = new StoryRunner();
                    low.Start(evening, 0);
                    low.Finish(null);
                    check("低分兜底 normal", low.Ending != null && low.Ending.Id == "normal");

                    var high = new StoryRunner();
                    high.Start(evening, 12);
                    high.Finish(null);
                    check("高分给 good", high.Ending != null && high.Ending.Id == "good");
                }

                var parsed = MiniJson.ParseObject("{\"a\":\"x\\ny「」\"}");
                check("MiniJson 转义", parsed != null && MiniJson.AsString(parsed["a"]) == "x\ny「」");

                var threw = false;
                try
                {
                    StoryBook.Parse("{bad");
                }
                catch (FormatException)
                {
                    threw = true;
                }

                check("坏 JSON 会报错", threw);
            }

            // ---- 设置与存档（默认值对齐 ui-store.js）----
            var defaults = SettingsStore.CreateDefaults();
            check("设置默认 autoMode", defaults.autoMode);
            check("设置默认 bondPts=0", defaults.bondPts == 0);
            check("设置默认 mouthRate=4.5", Mathf.Abs(defaults.mouthRate - 4.5f) < 0.001f);
            check("设置默认 fps=45", defaults.fps == 45);
            check("设置默认 framing=full", defaults.framing == "full");
            check("设置默认 idleMotions=3", defaults.idleMotions.Count == 3);
            check("设置默认 storyFont=13.5", Mathf.Abs(defaults.storyFont.size - 13.5f) < 0.001f);
            check("设置默认 zoom=1", Mathf.Abs(defaults.zoom - 1f) < 0.001f);
            check("设置默认呼吸开", defaults.breathingEnabled);
            check("设置默认眨眼开", defaults.blinkEnabled);

            var wild = new PetSettings
            {
                zoom = 9f,
                fps = 33,
                framing = "side",
                mouthRate = 99f,
                bustCrop = -1f,
                storyFont = new StoryFontSettings { size = 999f, line = 0f },
                bondPts = -5,
                wanderDelay = 1
            };
            SettingsStore.Clamp(wild);
            check("钳制 zoom=2.6", Mathf.Abs(wild.zoom - 2.6f) < 0.001f);
            check("钳制 fps 回 45", wild.fps == 45);
            check("钳制 framing 回 full", wild.framing == "full");
            check("钳制 mouthRate 回 8", Mathf.Abs(wild.mouthRate - 8f) < 0.001f);
            check("钳制 bustCrop 回 0.05", Mathf.Abs(wild.bustCrop - 0.05f) < 0.001f);
            check("钳制 storyFont.size 回 24", Mathf.Abs(wild.storyFont.size - 24f) < 0.001f);
            check("钳制 storyFont.line 回 1.2", Mathf.Abs(wild.storyFont.line - 1.2f) < 0.001f);
            check("钳制 bondPts 回 0", wild.bondPts == 0);
            check("钳制 wanderDelay 回 2000", wild.wanderDelay == 2000);

            var tempSettingsPath = Path.Combine(Application.temporaryCachePath, "dsh-settings-test.json");
            var roundTrip = new PetSettings { bondPts = 7, fps = 60, framing = "bust", mouthRate = 6f };
            SettingsStore.SaveTo(roundTrip, tempSettingsPath);
            var loadedSettings = SettingsStore.LoadFrom(tempSettingsPath);
            check("设置往返", loadedSettings.bondPts == 7
                && loadedSettings.fps == 60
                && loadedSettings.framing == "bust"
                && Mathf.Abs(loadedSettings.mouthRate - 6f) < 0.001f);

            File.WriteAllText(tempSettingsPath, "{不是 JSON");
            var brokenSettings = SettingsStore.LoadFrom(tempSettingsPath);
            check("坏设置文件回默认", brokenSettings != null && brokenSettings.fps == 45 && brokenSettings.bondPts == 0);

            var missingSettings = SettingsStore.LoadFrom(tempSettingsPath + ".nope");
            check("缺设置文件回默认", missingSettings != null && missingSettings.fps == 45);
            File.Delete(tempSettingsPath);

            Debug.Log("CI_TEST done failures=" + failures);
            if (Application.isBatchMode)
            {
                EditorApplication.Exit(failures == 0 ? 0 : 2);
            }
        }

        // ---------------------------------------------------------------- 工具

        internal static GameObject FindModelPrefab()
        {
            var guids = AssetDatabase.FindAssets("t:Prefab", new[] { ModelDir });
            foreach (var guid in guids)
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
                {
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (prefab != null && prefab.GetComponent<CubismModel>() != null)
                    {
                        return prefab;
                    }
                }
            }

            return null;
        }

        internal static Bounds ComputeBounds(GameObject root)
        {
            var has = false;
            var result = new Bounds();

            foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!r.enabled || r.sharedMaterial == null)
                {
                    continue;
                }

                var mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null)
                {
                    continue;
                }

                if (!has)
                {
                    result = r.bounds;
                    has = true;
                }
                else
                {
                    result.Encapsulate(r.bounds);
                }
            }

            return result;
        }

        /// <summary>
        /// 用 drawable 顶点算包围盒。编辑模式下 Cubism 的 mesh 是运行时生成的，
        /// MeshRenderer.bounds 经常还是 0，只有顶点数据是准的。
        /// </summary>
        internal static Bounds ComputeDrawableBounds(CubismModel model)
        {
            if (model == null || !model.IsRevived)
            {
                return new Bounds();
            }

            var has = false;
            var min = Vector3.zero;
            var max = Vector3.zero;

            var modelComponent = model.GetComponent<CubismModel>();
            foreach (var drawable in modelComponent.Drawables)
            {
                if (drawable == null)
                {
                    continue;
                }

                var positions = drawable.VertexPositions;
                if (positions == null)
                {
                    continue;
                }

                var drawableTransform = drawable.transform;
                foreach (var position in positions)
                {
                    var world = drawableTransform.TransformPoint(position);
                    if (!has)
                    {
                        min = world;
                        max = world;
                        has = true;
                    }
                    else
                    {
                        min = Vector3.Min(min, world);
                        max = Vector3.Max(max, world);
                    }
                }
            }

            return has ? new Bounds((min + max) * 0.5f, max - min) : new Bounds();
        }

        internal static void FrameCamera(Camera cam, Transform camTransform, Bounds bounds)
        {
            // 竖屏取景：模型整体入镜（9:16 + 8% 边距）
            var halfHeight = Mathf.Max(bounds.extents.y, bounds.extents.x / PortraitAspect) * FramingMargin;
            cam.orthographicSize = Mathf.Max(0.01f, halfHeight);
            camTransform.SetPositionAndRotation(
                new Vector3(bounds.center.x, bounds.center.y, -10f),
                Quaternion.identity);
        }

        internal static void LogEnvironment()
        {
            Debug.Log("CI_ENV unity=" + Application.unityVersion
                + " platform=" + Application.platform
                + " batchmode=" + Application.isBatchMode
                + " colorSpace=" + QualitySettings.activeColorSpace
                + " graphicsDevice=" + SystemInfo.graphicsDeviceType
                + " graphicsName=" + SystemInfo.graphicsDeviceName
                + " graphicsMemoryMB=" + SystemInfo.graphicsMemorySize);
        }

        internal static void Fail(int code, string message)
        {
            Debug.LogError("CI_FAIL " + message);
            if (Application.isBatchMode)
            {
                EditorApplication.Exit(code);
            }
        }

        internal static string F(float value)
        {
            return value.ToString("0.###", CultureInfo.InvariantCulture);
        }

        internal static string V(Vector3 value)
        {
            return "(" + F(value.x) + "," + F(value.y) + "," + F(value.z) + ")";
        }
    }

    /// <summary>
    /// Play 模式的验收会话。靠 [InitializeOnLoad] + SessionState 跨 domain reload 续命：
    /// 进入 Play 会重载程序集，静态字段清空，所以状态全放在 SessionState 里。
    /// </summary>
    [InitializeOnLoad]
    internal static class ModelCheckSession
    {
        private const int TargetWidth = 720;
        private const int TargetHeight = 1280;
        private const float DurationSeconds = 8f;
        private const float CaptureIntervalSeconds = 1f;

        private static readonly List<string> Errors = new List<string>();
        private static readonly List<string> Warnings = new List<string>();
        private static readonly List<Shot> Shots = new List<Shot>();

        private static readonly List<float> EyeSeries = new List<float>();
        private static readonly List<float> BreathSeries = new List<float>();
        private static readonly List<float> BodyZSeries = new List<float>();
        private static readonly List<float> AngleSeries = new List<float>();
        private static readonly List<float> MouthTimes = new List<float>();
        private static readonly List<float> MouthValues = new List<float>();

        private static string Mode = MobileCi.ModeBasic;
        private static PetController Pet;
        private static CubismParameter MouthParam;
        private static CubismParameter SmileMouthForm;
        private static CubismParameter SmileEye;
        private static CubismParameter SmileBrowL;
        private static CubismParameter SmileBrowR;
        private static float Phase1At = -1f;
        private static float Phase2At = -1f;
        private static float SayReturned = -1f;

        // 竖屏场景验收
        private static PetInteract Interact;
        private static PetBubble Bubble;
        private static CanvasScaler Scaler;
        private static readonly ZoneProbe[] PortraitProbes =
        {
            new ZoneProbe(0.30f, 0.08f, PetZone.Ear),
            new ZoneProbe(0.20f, 0.20f, PetZone.Hair),
            new ZoneProbe(0.00f, 0.25f, PetZone.Face),
            new ZoneProbe(0.00f, 0.35f, PetZone.Chest),
            new ZoneProbe(0.00f, 0.50f, PetZone.Skirt),
            new ZoneProbe(0.30f, 0.75f, PetZone.Tail),
            new ZoneProbe(0.00f, 0.85f, PetZone.Leg)
        };
        private static int PortraitIndex;
        private static float NextPokeAt;
        private static readonly List<string> PortraitPokes = new List<string>();
        private static bool PortraitScreenShotTaken;

        // 横屏剧情验收
        private static StoryView Story;
        private static float NextStoryStepAt;
        private static readonly List<string> StorySteps = new List<string>();
        private static string StoryEndingTitle = string.Empty;
        private static int StoryEndingScore;
        private static bool StoryReachedEnding;
        private static float StoryEndAt;
        private static bool StoryChoicesCaptured;
        private static bool StoryPositionStarted;
        private static bool StoryPositionChecked;
        private static float StoryPositionStart;
        private static readonly List<string> StoryLayout = new List<string>();

        // 竖屏设置面板 / 按钮布局验收
        private static SettingsPanel SettingsUi;
        private static bool PortraitSettingsOpened;
        private static bool PortraitSettingsClosed;
        private static bool PortraitSettingsOpenState;
        private static bool PortraitSettingsClosedState;
        private static bool PortraitBubbleToggled;
        private static bool PortraitBubbleRestored;
        private static bool PortraitBubbleHidden;
        private static string PortraitSliderInfo = string.Empty;
        private static string PortraitSelectedGroup = string.Empty;
        private static string PortraitZoomInfo = string.Empty;
        private static string PortraitPifuInfo = string.Empty;
        private static bool PortraitHelpOpened;
        private static bool PortraitHelpClosed;
        private static PetModelZoom Zoom;
        private static PetIdleMotion Motion;
        private static PetSleep Sleep;
        private static PetGaze Gaze;
        private static bool GazeSeqStarted;
        private static bool GazeHoldSampled;
        private static float GazeReleaseAt;
        private static float GazeCurveT0;
        private static float GazeWanderRetryAt;
        private static bool GazeWanderWindowActive;
        private static float GazeWanderWindowStart;
        private static float GazeWanderWindowEnd;
        private static float GazeWanderMaxAbs;
        private static float GazeWanderMin = float.MaxValue;
        private static float GazeWanderMax = float.MinValue;
        private static int GazeWanderCount;
        private static bool GazeWanderDone;
        private static readonly List<string> GazeSamples = new List<string>();
        private static readonly List<float> GazeAx = new List<float>();
        private static readonly List<float> GazeEyeY = new List<float>();
        private static readonly List<float> GazeAy = new List<float>();
        private static readonly List<float> GazeBodyX = new List<float>();
        private static readonly List<float> GazeGazeX = new List<float>();
        private static bool AutoSeqStarted;
        private static bool AutoOffChecked;
        private static bool AutoOnChecked;
        private static bool AutoManualChecked;
        private static int AutoOffStartCount;
        private static int AutoOnBaseCount;
        private static int AutoManualBaseCount;
        private static float AutoOnAt;
        private static float AutoManualAt;
        private static bool ExprPokeStarted;
        private static int ExprPokeIndex;
        private static float ExprPokeNextAt;
        private static bool ExprPokeChecked;
        private static string ExprPokeSelected;
        private static bool SmilePresetChecked;
        private static bool SmileClosedChecked;
        private static bool MultiSelectChecked;
        private static bool R17PresetChecked;
        private static bool R17UiTested;
        private static bool MultiRemoveChecked;
        private static float MultiRemoveAt;
        private static bool FlashManualChecked;
        private static float FlashManualAt;
        private static bool AutoClearChecked;
        private static bool EyeDirectChecked;
        private static bool IdleSmileTested;
        private static bool ExprClearTested;
        private static bool ExprBlackClearPending;
        private static float ExprBlackCheckAt;
        private static List<string> ExprBlackIds;
        private static bool ExprMultiClearPending;
        private static float ExprMultiClearCheckAt;
        private static int ExprMultiPhase;
        private static float ExprMultiAt;
        private static string ExprMultiName;
        private static List<string> ExprMultiIds;
        private static bool SwayStarted;
        private static bool SwayStopped;
        private static float SwayMax = -999f;
        private static float SwayMin = 999f;
        private static float SwayOffMax;
        private static float SwayOffWindowEnd;
        private static bool SwayOffActive;
        private static float SwayOffSampleFrom;
        private static bool SwayLogged;
        private static bool SwayGazeEnabled;

        private static bool Poke3Started;
        private static int Poke3Index;
        private static float Poke3NextAt;
        private static bool Poke3Checked;
        private static bool PortraitSleepForced;
        private static bool PortraitExprChecked;
        private static float SleepWakeAt;
        private static bool WakeWindowPending;
        private static bool WakeWindowActive;
        private static float WakeWindowEnd;
        private static float WakeEyeMax;
        private static PetExpressions Expressions;
        private static CubismParameter Key7;
        private static CubismParameter SmileMouth;
        private static float SmileBefore = -1f;
        private static float SmileAfter = -1f;
        private static float ExprBefore = -1f;
        private static float ExprAfter = -1f;
        private static string ExprInfo = string.Empty;
        private static string PortraitActionInfo = string.Empty;
        private static string PortraitActionCancel = string.Empty;
        private static int PortraitSettingsRows;
        private static string PortraitStoryButtonLayout = string.Empty;
        private static readonly List<string> PortraitZoneTable = new List<string>();
        private static readonly float[] ZoneProbeVs = { 0.05f, 0.15f, 0.25f, 0.35f, 0.5f, 0.65f, 0.8f, 0.95f };
        private static PetIdleActions IdleActions;

        // 场景流转验收
        private static int FlowPhase;
        private static float NextFlowAt;
        private static readonly List<string> FlowLog = new List<string>();

        private static CubismModel Model;
        private static Camera Cam;
        private static CubismParameter EyeL;
        private static CubismParameter EyeR;
        private static CubismParameter Breath;
        private static CubismParameter AngleZ;
        private static CubismParameter BodyZ;
        private static CubismParameter HipZ;

        private static float StartTime;
        private static float LastCapture = -999f;
        private static bool Started;
        private static bool CapturedBlink;
        private static string ModelInfoJson = "{}";
        private static int ExitCountdown = -1;
        private static bool LogHookInstalled;

        static ModelCheckSession()
        {
            var state = SessionState.GetString(MobileCi.PlayStateKey, string.Empty);

            if (state == MobileCi.PlayStateDone)
            {
                // Play 已结束（或被 domain reload 打断），下一 tick 退出进程。
                ExitCountdown = 0;
                EditorApplication.update += Tick;
                return;
            }

            if (state != MobileCi.PlayStateRunning)
            {
                return;
            }

            if (!LogHookInstalled)
            {
                Application.logMessageReceived += OnLog;
                LogHookInstalled = true;
            }

            EditorApplication.update += Tick;
            Debug.Log("CI_INFO session attached, waiting for play mode");
        }

        private static void Tick()
        {
            if (ExitCountdown >= 0)
            {
                ExitCountdown++;
                if (ExitCountdown > 3)
                {
                    EditorApplication.update -= Tick;
                    EditorApplication.Exit(0);
                }

                return;
            }

            if (!EditorApplication.isPlaying)
            {
                return;
            }

            if (!Started)
            {
                if (Time.frameCount < 2)
                {
                    return;
                }

                if (!Setup())
                {
                    return;
                }
            }

            var elapsed = Time.unscaledTime - StartTime;

            if (Mode == MobileCi.ModeFlow)
            {
                DriveFlow(elapsed);
                return;
            }

            RecordSeries();

            if (Mode == MobileCi.ModeStep2)
            {
                DriveStep2(elapsed);
            }

            if (Mode == MobileCi.ModePortrait)
            {
                DrivePortrait(elapsed);
            }

            if (Mode == MobileCi.ModeStory)
            {
                DriveStory(elapsed);
            }

            if (StoryReachedEnding && elapsed > StoryEndAt)
            {
                Finish();
                return;
            }

            var captureInterval = Mode == MobileCi.ModeStory ? 4f : CaptureIntervalSeconds;
            if (elapsed - LastCapture >= captureInterval || LastCapture < 0f)
            {
                LastCapture = elapsed;
                Capture(elapsed, null);
            }

            // 抓到闭眼那一刻存一张，作为「能眨眼」的视觉证据。
            if (!CapturedBlink && EyeL != null && EyeR != null && Mathf.Min(EyeL.Value, EyeR.Value) < 0.2f)
            {
                CapturedBlink = true;
                Capture(elapsed, "blink");
            }

            var duration = Mode == MobileCi.ModeStory ? 45f
                : (Mode == MobileCi.ModePortrait ? 37f : DurationSeconds);
            if (elapsed >= duration)
            {
                Finish();
            }
        }

        private static bool Setup()
        {
            Model = UnityEngine.Object.FindObjectOfType<CubismModel>();
            if (Model == null)
            {
                Debug.LogError("CI_FAIL 场景中找不到 CubismModel");
                Finish();
                return false;
            }

            Cam = Camera.main != null ? Camera.main : UnityEngine.Object.FindObjectOfType<Camera>();
            if (Cam == null || !Cam.orthographic)
            {
                Debug.LogError("CI_FAIL 找不到正交主相机");
                Finish();
                return false;
            }

            EyeL = Model.Parameters.FindById("ParamEyeLOpen");
            EyeR = Model.Parameters.FindById("ParamEyeROpen");
            Breath = Model.Parameters.FindById("ParamBreath");
            AngleZ = Model.Parameters.FindById("ParamAngleZ");
            BodyZ = Model.Parameters.FindById("ParamBodyAngleZ");
            HipZ = Model.Parameters.FindById("HipAngleZ");
            MouthParam = Model.Parameters.FindById(MouthSync.MouthParameterId);
            SmileMouthForm = Model.Parameters.FindById("ParamMouthForm");
            SmileEye = Model.Parameters.FindById("EyeSmile");
            SmileBrowL = Model.Parameters.FindById("ParamBrowLY");
            SmileBrowR = Model.Parameters.FindById("ParamBrowRY");

            Mode = SessionState.GetString(MobileCi.ModeKey, MobileCi.ModeBasic);
            if (Mode == MobileCi.ModePortrait)
            {
                MobileCi.VerifyDisplayQuality();
            }

            if (Mode == MobileCi.ModeStep2)
            {
                AttachStep2();
            }

            if (Mode == MobileCi.ModePortrait)
            {
                AttachPortrait();
                if (Interact != null && Interact.Pet != null)
                {
                    Pet = Interact.Pet;
                }
            }

            if (Mode == MobileCi.ModeStory)
            {
                AttachStory();
            }

            if (Mode == MobileCi.ModeFlow)
            {
                AttachFlow();
            }

            // Play 里模型一定已经初始化，用真实包围盒重新取景，保证截图是完整入镜的。
            // 取景前先把「人物大小/取景」恢复基准，否则量到的是放大后的包围盒。
            if (Zoom != null)
            {
                Zoom.ResetToBasePose();
            }

            var rendererBounds = MobileCi.ComputeBounds(Model.gameObject);
            var drawableBounds = MobileCi.ComputeDrawableBounds(Model);
            var bounds = drawableBounds.size.sqrMagnitude > 1e-8f ? drawableBounds : rendererBounds;
            var framed = false;
            if (bounds.size.sqrMagnitude > 1e-8f)
            {
                MobileCi.FrameCamera(Cam, Cam.transform, bounds);
                framed = true;
            }

            if (Zoom != null)
            {
                Zoom.ApplyFromSettings();
            }

            StartTime = Time.unscaledTime;
            Started = true;
            ModelInfoJson = BuildModelInfo();

            Debug.Log("CI_INFO model ready drawables=" + Model.Drawables.Length
                + " parameters=" + Model.Parameters.Length
                + " parts=" + Model.Parts.Length
                + " preview=" + (Model.GetComponent<ModelIdlePreview>() != null)
                + " framed=" + framed
                + " orthoSize=" + MobileCi.F(Cam.orthographicSize)
                + " boundsCenter=" + MobileCi.V(bounds.center)
                + " boundsSize=" + MobileCi.V(bounds.size));
            return true;
        }

        private static void AttachPortrait()
        {
            Interact = UnityEngine.Object.FindObjectOfType<PetInteract>();
            Bubble = UnityEngine.Object.FindObjectOfType<PetBubble>();
            Scaler = UnityEngine.Object.FindObjectOfType<CanvasScaler>();

            PortraitIndex = 0;
            NextPokeAt = 0.8f;

            var canvas = UnityEngine.Object.FindObjectOfType<Canvas>();
            Debug.Log("CI_PORTRAIT interact=" + (Interact != null)
                + " bubble=" + (Bubble != null)
                + " scaler=" + (Scaler != null)
                + " canvasMode=" + (canvas != null ? canvas.renderMode.ToString() : "none")
                + " uiScaleMode=" + (Scaler != null ? Scaler.uiScaleMode.ToString() : "none")
                + " refRes=" + (Scaler != null ? Scaler.referenceResolution.x + "x" + Scaler.referenceResolution.y : "?")
                + " matchWidthOrHeight=" + (Scaler != null ? MobileCi.F(Scaler.matchWidthOrHeight) : "?")
                + " screen=" + Screen.width + "x" + Screen.height);

            // batchmode 没有真实窗口，Overlay 层不会进 Camera.Render 的 RenderTexture。
            // 验收时临时改成 ScreenSpaceCamera（场景文件里仍然是 Overlay），这样截图能带上气泡。
            if (canvas != null && Cam != null)
            {
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = Cam;
                canvas.planeDistance = 1f;
                Debug.Log("CI_PORTRAIT ui switched to ScreenSpaceCamera for capture");
            }

            SettingsUi = UnityEngine.Object.FindObjectOfType<SettingsPanel>();
            IdleActions = UnityEngine.Object.FindObjectOfType<PetIdleActions>();
            Zoom = UnityEngine.Object.FindObjectOfType<PetModelZoom>();
            Motion = UnityEngine.Object.FindObjectOfType<PetIdleMotion>();
            Sleep = UnityEngine.Object.FindObjectOfType<PetSleep>();
            Gaze = UnityEngine.Object.FindObjectOfType<PetGaze>();
            Expressions = UnityEngine.Object.FindObjectOfType<PetExpressions>();
            Key7 = Model.Parameters.FindById("key7");
            SmileMouth = Model.Parameters.FindById("MouthSmile_L");
            Debug.Log("CI_EXPR model count=" + (Expressions != null ? Expressions.Count : -1)
                + " key7=" + (Key7 != null));
            PortraitStoryButtonLayout = DescribeButton("SettingsButton", canvas);
            Debug.Log("CI_PORTRAIT settings=" + (SettingsUi != null)
                + " settingsOpenOnStart=" + (SettingsUi != null && SettingsUi.IsOpen)
                + " rows=" + (SettingsUi != null ? SettingsUi.RowCount : 0)
                + " storyButton=" + PortraitStoryButtonLayout);

            // 部位判定表：坐标基于模型画布（app.js:2618-2635），不是 Renderer 并集
            PortraitZoneTable.Clear();
            if (Interact != null)
            {
                var rect = Interact.CanvasRect;
                foreach (var v in ZoneProbeVs)
                {
                    var zone = Interact.ClassifyWorld(Interact.CanvasPoint(0f, v));
                    PortraitZoneTable.Add("u=0|v=" + v.ToString("F2") + "|zone=" + zone);
                }

                PortraitZoneTable.Add("u=0.30|v=0.75|zone=" + Interact.ClassifyWorld(Interact.CanvasPoint(0.30f, 0.75f)));
                PortraitZoneTable.Add("u=0.30|v=0.10|zone=" + Interact.ClassifyWorld(Interact.CanvasPoint(0.30f, 0.10f)));
                // 画布留白/空白处不应命中任何部位
                PortraitZoneTable.Add("u=0.95|v=0.50|zone=" + Interact.ClassifyWorld(Interact.CanvasPoint(0.95f, 0.50f)));
                PortraitZoneTable.Add("u=0|v=1.25|zone=" + Interact.ClassifyWorld(Interact.CanvasPoint(0f, 1.25f)));

                Debug.Log("CI_ZONE canvasRect=" + rect
                    + " " + string.Join("; ", PortraitZoneTable.ToArray()));
            }
        }

        private static string DescribeButton(string name, Canvas canvas)
        {
            var root = canvas != null ? canvas.transform : null;
            if (root == null)
            {
                return "no-canvas";
            }

            var button = root.Find(name) as RectTransform;
            if (button == null)
            {
                return "missing:" + name;
            }

            var text = button.Find("Text") as RectTransform;
            if (text == null)
            {
                return "missing-text:" + name;
            }

            var same = Mathf.Abs(button.rect.width - text.rect.width) < 1f
                && Mathf.Abs(button.rect.height - text.rect.height) < 1f;

            return name
                + " button=" + button.rect.width.ToString("F0") + "x" + button.rect.height.ToString("F0")
                + " text=" + text.rect.width.ToString("F0") + "x" + text.rect.height.ToString("F0")
                + " textFillsButton=" + same;
        }

        private static void SampleGaze(string label, float elapsed)
        {
            var ax = Model != null ? Model.Parameters.FindById("ParamAngleX") : null;
            var ay = Model != null ? Model.Parameters.FindById("ParamAngleY") : null;
            var ey = Model != null ? Model.Parameters.FindById("ParamEyeBallY") : null;
            var bodyX = Model != null ? Model.Parameters.FindById("ParamBodyAngleX") : null;
            var line = "{\"label\":\"" + label + "\",\"t\":" + elapsed.ToString("F2")
                + ",\"ax\":" + (ax != null ? ax.Value.ToString("F2") : "0")
                + ",\"ay\":" + (ay != null ? ay.Value.ToString("F2") : "0")
                + ",\"eyeY\":" + (ey != null ? ey.Value.ToString("F3") : "0")
                + ",\"gazeX\":" + (Gaze != null ? Gaze.CurrentGaze.x.ToString("F3") : "0")
                + ",\"gazeY\":" + (Gaze != null ? Gaze.CurrentGaze.y.ToString("F3") : "0") + "}";
            GazeSamples.Add(line);
            GazeAx.Add(ax != null ? ax.Value : 0f);
            GazeEyeY.Add(ey != null ? ey.Value : 0f);
            GazeAy.Add(ay != null ? ay.Value : 0f);
            GazeBodyX.Add(bodyX != null ? bodyX.Value : 0f);
            GazeGazeX.Add(Gaze != null ? Gaze.CurrentGaze.x : 0f);
            Debug.Log("CI_GAZE_SAMPLE " + line);
        }

        private static void WriteGazeCurve()
        {
            var path = Path.Combine(MobileCi.CiOutDir, "gaze-curve.json");
            File.WriteAllText(path, "[\n" + string.Join(",\n", GazeSamples) + "\n]");
            Debug.Log("CI_GAZE_CURVE path=" + path + " samples=" + GazeSamples.Count);

            if (GazeAx.Count >= 5)
            {
                var hold = Mathf.Abs(GazeAx[0]);
                var hold1s = Mathf.Abs(GazeAx[3]);
                var back = Mathf.Abs(GazeAx[4]);
                var wander = GazeWanderMaxAbs;
                var wanderRange = GazeWanderCount > 0 ? GazeWanderMax - GazeWanderMin : 0f;
                var wanderOk = GazeWanderCount > 1 && wander > 1f && wanderRange > 0.5f;
                var holdEyeY = GazeEyeY.Count > 0 ? GazeEyeY[0] : 0f;
                var holdAngleY = GazeAy.Count > 0 ? GazeAy[0] : 0f;
                var eyeOk = holdEyeY < -0.01f && holdAngleY < -0.01f;
                var holdBodyX = GazeBodyX.Count > 0 ? GazeBodyX[0] : 0f;
                var holdGazeX = GazeGazeX.Count > 0 ? GazeGazeX[0] : 0f;
                var expectBody = holdGazeX * 13f;
                var axAddOk = Mathf.Abs(GazeAx[0] - holdGazeX * 50f) <= 9f * 0.12f + 0.6f;
                var bodyAddOk = Mathf.Abs(holdBodyX) > 9f
                    && Mathf.Sign(holdBodyX) == Mathf.Sign(expectBody);
                var addOk = axAddOk && bodyAddOk;
                var ok = hold > 5f && hold1s > hold * 0.8f && back < hold * 0.5f && wanderOk && eyeOk && addOk;
                Debug.Log("CI_SWAY_GAZE ax=" + GazeAx[0].ToString("F2")
                    + " expectAx=" + (holdGazeX * 50f).ToString("F2")
                    + " bodyX=" + holdBodyX.ToString("F2")
                    + " expectBody=" + expectBody.ToString("F2")
                    + " bodyAddOk=" + bodyAddOk
                    + " ok=" + addOk);
                Debug.Log("CI_GAZE_EYE eyeY=" + holdEyeY.ToString("F3")
                    + " angleY=" + holdAngleY.ToString("F2") + " ok=" + eyeOk);
                Debug.Log("CI_GAZE_ACCEPT hold=" + hold.ToString("F1")
                    + " hold1s=" + hold1s.ToString("F1") + " back2.5s=" + back.ToString("F1")
                    + " wanderMaxAbs=" + wander.ToString("F2")
                    + " wanderRange=" + wanderRange.ToString("F2")
                    + " wanderSamples=" + GazeWanderCount
                    + " wanderOk=" + wanderOk
                    + " ok=" + ok);
                if (!ok)
                {
                    Errors.Add("[Gaze] P0-2 曲线/眼珠符号/摇摆叠加不达标");
                }
            }
        }

        private static void DrivePortrait(float elapsed)
        {
            if (Interact == null)
            {
                return;
            }

            // P0-4 随风摇摆：开 1~4s 采样 ParamBodyAngleX，关后回 0
            if (!SwayStarted && elapsed >= 0.2f)
            {
                SwayStarted = true;
                SettingsStore.Current.swayEnabled = true;
                SettingsStore.Save();
                // P0-4 只测摇摆本身；随机待机动作若落在关摇摆采样窗内会经物理影响 bodyX。
                if (IdleActions != null) IdleActions.enabled = false;
                Debug.Log("CI_SWAY start");
            }

            if (SwayStarted && !SwayStopped && elapsed < 4.8f)
            {
                var bodyX = Model != null ? Model.Parameters.FindById("ParamBodyAngleX") : null;
                if (bodyX != null)
                {
                    SwayMax = Mathf.Max(SwayMax, bodyX.Value);
                    SwayMin = Mathf.Min(SwayMin, bodyX.Value);
                }
            }

            if (SwayStarted && !SwayStopped && elapsed >= 5.2f)
            {
                SwayStopped = true;
                SettingsStore.Current.swayEnabled = false;
                SettingsStore.Save();
                SwayOffWindowEnd = elapsed + 1.5f;
                SwayOffSampleFrom = elapsed + 0.06f;
                SwayOffMax = 0f;
                SwayOffActive = true;
            }

            if (SwayOffActive && elapsed >= SwayOffSampleFrom)
            {
                var bodyX = Model != null ? Model.Parameters.FindById("ParamBodyAngleX") : null;
                SwayOffMax = Mathf.Max(SwayOffMax, bodyX != null ? Mathf.Abs(bodyX.Value) : 0f);
            }

            if (SwayOffActive && elapsed >= SwayOffWindowEnd)
            {
                SwayOffActive = false;
                SwayLogged = true;
                if (IdleActions != null) IdleActions.enabled = true;
                var range = SwayMax - SwayMin;
                var offLimit = range * 0.25f;
                var ok = SwayMax > 3f && SwayMin < -3f && range > 6f && SwayOffMax < offLimit;
                Debug.Log("CI_SWAY_ACCEPT min=" + SwayMin.ToString("F2")
                    + " max=" + SwayMax.ToString("F2") + " range=" + range.ToString("F2")
                    + " offWindow=1.5s offMax=" + SwayOffMax.ToString("F2")
                    + " offLimit=" + offLimit.ToString("F2") + " ok=" + ok);
                if (!ok) Errors.Add("[P0-4] 随风摇摆无可见摆动或关后窗口未回正");
            }

            // P0-4b：保持摇摆开，视线序列期间验证 additive 而不是 overwrite
            if (SwayLogged && elapsed >= 8.0f && !SwayGazeEnabled)
            {
                SwayGazeEnabled = true;
                SettingsStore.Current.swayEnabled = true;
                SettingsStore.Save();
                Debug.Log("CI_SWAY_GAZE on");
            }

            // P1-2 自动模式：关 10s 计数 / 开 10s 计数 / 手动动作后停止
            if (!AutoSeqStarted && elapsed >= 1.0f)
            {
                AutoSeqStarted = true;
                SettingsStore.Current.autoMode = false;
                SettingsStore.Save();
                AutoOffStartCount = IdleActions != null ? IdleActions.PlayCount : 0;
                Debug.Log("CI_AUTOMODE off start count=" + AutoOffStartCount);
            }

            if (AutoSeqStarted && !AutoOffChecked && elapsed >= 11.0f)
            {
                AutoOffChecked = true;
                var count = IdleActions != null ? IdleActions.PlayCount : 0;
                var ok = count == AutoOffStartCount;
                Debug.Log("CI_AUTOMODE off10s count=" + count + " ok=" + ok);
                if (!ok) Errors.Add("[AutoMode] 关闭后仍有自动反应");

                SettingsStore.Current.autoMode = true;
                SettingsStore.Current.manualExpressions.Clear();
                SettingsStore.Current.manualMotion = string.Empty;
                SettingsStore.Save();
                AutoOnBaseCount = count;
                AutoOnAt = elapsed;
                if (IdleActions != null)
                {
                    IdleActions.RequestNextActionForTest();
                }
            }

            if (AutoOnChecked == false && AutoOnAt > 0f && elapsed >= AutoOnAt + 15f)
            {
                AutoOnChecked = true;
                var count = IdleActions != null ? IdleActions.PlayCount : 0;
                var delta = count - AutoOnBaseCount;
                var ok = delta > 0;
                Debug.Log("CI_AUTOMODE on15s delta=" + delta + " ok=" + ok);
                if (!ok) Errors.Add("[AutoMode] 开启后 10s 无自动反应");

                if (SettingsUi != null && Motion != null && Motion.ActionCount > 1)
                {
                    SettingsUi.SelectAction(Motion.ActionNameAt(1));
                    AutoManualAt = elapsed;
                    AutoManualBaseCount = count;
                    Debug.Log("CI_AUTOMODE manual action=" + Motion.ActionNameAt(1)
                        + " autoMode=" + SettingsStore.Current.autoMode);
                }
            }

            if (!AutoManualChecked && AutoManualAt > 0f && elapsed >= AutoManualAt + 2.5f)
            {
                AutoManualChecked = true;
                var count = IdleActions != null ? IdleActions.PlayCount : 0;
                var ok = count == AutoManualBaseCount && !SettingsStore.Current.autoMode;
                Debug.Log("CI_AUTOMODE manualStop delta=" + (count - AutoManualBaseCount)
                    + " autoMode=" + SettingsStore.Current.autoMode + " ok=" + ok);
                if (!ok) Errors.Add("[AutoMode] 手动动作后自动反应未停止");
            }

            // P1-3 回归：手动选表情后连戳 3 次，SelectedName 必须保持手动表情
            if (!ExprPokeStarted && elapsed >= 23.5f && SettingsUi != null)
            {
                ExprPokeStarted = true;
                var chipClicked = SettingsUi.ClickExpressionChip("黑脸");
                ExprPokeSelected = "黑脸";
                if (!chipClicked) Errors.Add("[P0-2] 黑脸 chip onClick 未接通");
                ExprPokeIndex = 0;
                ExprPokeNextAt = elapsed;
                Debug.Log("CI_EXPR_MANUAL select=" + ExprPokeSelected
                    + " autoMode=" + SettingsStore.Current.autoMode
                    + " manualCount=" + SettingsStore.Current.manualExpressions.Count
                    + " selectedName=" + (Expressions != null ? Expressions.SelectedName : "?"));
            }

            if (ExprPokeStarted && ExprPokeIndex < 3 && elapsed >= ExprPokeNextAt)
            {
                Interact.PokeZone(PetZone.Face);
                ExprPokeIndex++;
                ExprPokeNextAt = elapsed + 0.5f;
                Debug.Log("CI_EXPR_MANUAL poke=" + ExprPokeIndex);
            }

            if (ExprPokeStarted && !ExprPokeChecked && elapsed >= 28.2f)
            {
                ExprPokeChecked = true;
                var selected = Expressions != null ? Expressions.SelectedName : "?";
                var auto = SettingsStore.Current.autoMode;
                var ok = selected == ExprPokeSelected && !auto;
                Debug.Log("CI_EXPR_MANUAL selected=" + selected
                    + " autoMode=" + auto
                    + " manualCount=" + SettingsStore.Current.manualExpressions.Count
                    + " ok=" + ok);
                if (!ok) Errors.Add("[P1-3] 手动表情被闪表情覆盖或 autoMode 未关闭");
            }

            // P0-2：真实 chip 二次点击，等待 0.5s 后再断言控制器已停、参数回默认
            if (!ExprClearTested && ExprPokeChecked && elapsed >= 28.3f && SettingsUi != null && Expressions != null)
            {
                ExprClearTested = true;
                ExprBlackIds = new List<string>(Expressions.ActiveExpressionParameterIds);
                var selectedBefore = Expressions.SelectedName;
                var clicked = SettingsUi.ClickExpressionChip("黑脸");
                ExprBlackClearPending = true;
                ExprBlackCheckAt = elapsed + 0.5f;
                Debug.Log("CI_EXPR_CHIP_CLEAR name=黑脸 ids=" + ExprBlackIds.Count
                    + " before=" + selectedBefore + " clicked=" + clicked + " wait=0.5");
            }

            if (ExprBlackClearPending && elapsed >= ExprBlackCheckAt)
            {
                ExprBlackClearPending = false;
                var allDefault = ExprBlackIds != null && ExprBlackIds.Count > 0;
                if (ExprBlackIds != null)
                {
                    foreach (var id in ExprBlackIds)
                    {
                        var parameter = Model != null ? Model.Parameters.FindById(id) : null;
                        if (parameter == null || Mathf.Abs(parameter.Value - parameter.DefaultValue) > 0.001f)
                        {
                            allDefault = false;
                        }
                    }
                }

                var selectedAfter = Expressions != null ? Expressions.SelectedName : "?";
                var index = Expressions != null ? Expressions.CurrentExpressionIndex : 0;
                var enabled = Expressions != null && Expressions.ControllerEnabled;
                var ok = string.IsNullOrEmpty(selectedAfter) && index < 0 && !enabled && allDefault;
                Debug.Log("CI_EXPR_CHIP_CLEAR name=黑脸 afterWait selected=" + selectedAfter
                    + " index=" + index + " controller=" + enabled
                    + " allDefault=" + allDefault + " ok=" + ok);
                if (!ok) Errors.Add("[P0-2] 等待后表情控制器未停/参数未回默认");
            }

            // P1-3 笑容预设：逐项切换并回读九值
            if (!SmilePresetChecked && elapsed >= 28.6f && SettingsUi != null)
            {
                SmilePresetChecked = true;
                var allOk = true;
                var names = new[] { "微笑", "大笑", "甜笑", "尬笑" };
                var mouths = new[] { 0.45f, 1.00f, 0.70f, 0.20f };
                var eyes = new[] { 0.30f, 0.85f, 0.60f, 0.00f };
                var brows = new[] { 0.08f, 0.45f, 0.25f, -0.45f };
                for (var i = 0; i < names.Length; i++)
                {
                    var smile = names[i];
                    var m = mouths[i];
                    var e = eyes[i];
                    var b = brows[i];
                    var clicked = SettingsUi.ClickSmilePreset(smile);
                    if (!clicked) Errors.Add("[P0-3] 笑容预设 segment onClick 未接通");
                    if (Expressions != null)
                    {
                        Expressions.ApplySmileFrame();
                    }

                    var s = SettingsStore.Current;
                    var settingsOk = Mathf.Abs(s.smileMouth - m) < 0.001f
                        && Mathf.Abs(s.smileEyes - e) < 0.001f
                        && Mathf.Abs(s.smileBrow - b) < 0.001f
                        && s.smileEnabled;
                    var mouthValue = SmileMouthForm != null ? SmileMouthForm.Value : float.NaN;
                    var eyeValue = SmileEye != null ? SmileEye.Value : float.NaN;
                    var browLValue = SmileBrowL != null ? SmileBrowL.Value : float.NaN;
                    var browRValue = SmileBrowR != null ? SmileBrowR.Value : float.NaN;
                    var paramsOk = (SmileMouthForm == null || (m > 0f
                            ? mouthValue >= SmileMouthForm.DefaultValue - 0.001f
                            : mouthValue <= SmileMouthForm.DefaultValue + 0.001f))
                        && (SmileEye == null || eyeValue >= SmileEye.DefaultValue - 0.001f)
                        && (SmileBrowL == null || (b > 0f
                            ? browLValue >= SmileBrowL.DefaultValue - 0.001f
                            : browLValue <= SmileBrowL.DefaultValue + 0.001f))
                        && (SmileBrowR == null || (b > 0f
                            ? browRValue >= SmileBrowR.DefaultValue - 0.001f
                            : browRValue <= SmileBrowR.DefaultValue + 0.001f));
                    var ok = settingsOk && paramsOk;
                    allOk &= ok;
                    Debug.Log("CI_SMILE preset=" + smile + " mouth=" + s.smileMouth.ToString("F2")
                        + " eyes=" + s.smileEyes.ToString("F2") + " brow=" + s.smileBrow.ToString("F2")
                        + " mouthParam=" + mouthValue.ToString("F3") + " eyeParam=" + eyeValue.ToString("F3")
                        + " browLParam=" + browLValue.ToString("F3") + " browRParam=" + browRValue.ToString("F3")
                        + " ok=" + ok);
                }

                Debug.Log("CI_SMILE overall ok=" + allOk);
                if (!allOk) Errors.Add("[P1-3] 笑容预设读数不符");
            }

            // P0-2：点「大笑」后关闭设置面板，确认可见笑容与参数
            if (!SmileClosedChecked && elapsed >= 30.5f && SettingsUi != null && Expressions != null)
            {
                SmileClosedChecked = true;
                SettingsUi.ClickSmilePreset("大笑");
                var mouthSync = Model != null ? Model.GetComponent<MouthSync>() : null;
                if (mouthSync != null) mouthSync.ApplyFrame();
                Expressions.ApplySmileFrame();
                var mouth = SmileMouthForm != null ? SmileMouthForm.Value : float.NaN;
                var eye = SmileEye != null ? SmileEye.Value : float.NaN;
                var smileL = Model != null ? Model.Parameters.FindById("MouthSmile_L") : null;
                var smileR = Model != null ? Model.Parameters.FindById("MouthSmile_R") : null;
                var mouthOpen = Model != null ? Model.Parameters.FindById(MouthSync.MouthParameterId) : null;
                var mouthOpenValue = mouthOpen != null ? mouthOpen.Value : 0f;
                var mouthOk = mouthOpenValue > 0.2f;
                SettingsUi.Close();
                Debug.Log("CI_SMILE_CLOSED mouth=" + mouth.ToString("F3")
                    + " eye=" + eye.ToString("F3")
                    + " mouthOpen=" + mouthOpenValue.ToString("F3")
                    + " smileL=" + (smileL != null ? smileL.Value.ToString("F3") : "?")
                    + " smileR=" + (smileR != null ? smileR.Value.ToString("F3") : "?")
                    + " panelOpen=" + SettingsUi.IsOpen + " ok=" + mouthOk);
                if (!mouthOk) Errors.Add("[P0-2] 大笑没有张嘴（MouthOpenY<=0.2）");
                Capture(elapsed, "smile_closed");
            }

            // 眼睛滑杆直接控制眼睑：+100 闭、-100 睁大
            if (!EyeDirectChecked && elapsed >= 31.2f && Expressions != null)
            {
                EyeDirectChecked = true;
                var blinkController = Model != null ? Model.GetComponent<CubismEyeBlinkController>() : null;
                if (blinkController != null) blinkController.EyeOpening = 1f;
                Expressions.ConfigureSmile(true, 0.5f, 1f, 0f);
                Expressions.ApplySmileFrame();
                var closed = Model != null ? Model.Parameters.FindById("ParamEyeLOpen") : null;
                var closedValue = closed != null ? closed.Value : -1f;
                if (blinkController != null) blinkController.EyeOpening = 1f;
                Expressions.ConfigureSmile(true, 0.5f, -1f, 0f);
                Expressions.ApplySmileFrame();
                var opened = Model != null ? Model.Parameters.FindById("ParamEyeLOpen") : null;
                var openValue = opened != null ? opened.Value : -1f;
                Expressions.ConfigureSmile(true, 0.5f, 0.3f, 0f);
                var blink = Model != null ? Model.Parameters.FindById("ParamEyeLOpen") : null;
                if (blinkController != null) blinkController.EyeOpening = 0.5f;
                if (blink != null) blink.Value = 0.5f;
                Expressions.ApplySmileFrame();
                var blinkValue = blink != null ? blink.Value : -1f;
                if (blinkController != null) blinkController.EyeOpening = 1f;
                Expressions.SetSmile(false);
                var blinkOk = Mathf.Abs(blinkValue - 0.5f) < 0.1f;
                var ok = closedValue < 0.3f && openValue > 1.0f && blinkOk;
                Debug.Log("CI_EYE_DIRECT +100 eyeL=" + closedValue.ToString("F2")
                    + " -100 eyeL=" + openValue.ToString("F2")
                    + " blinkKeep=" + blinkValue.ToString("F2") + " ok=" + ok);
                if (!ok) Errors.Add("[P1] 眼睛滑杆未直接控制眼睑");
            }

            // H3：待机笑容池塞一个预设，触发并断言 PlayCount 增加 / CI_IDLE pool smile 出现
            if (!IdleSmileTested && elapsed >= 29.0f && IdleActions != null)
            {
                IdleSmileTested = true;
                var pool = SettingsStore.Current.idleSmiles;
                pool.Clear();
                pool.Add("微笑");
                SettingsStore.Save();
                var before = IdleActions.PlayCount;
                var played = IdleActions.TriggerSmileFromPoolForTest();
                var after = IdleActions.PlayCount;
                var ok = played && after == before + 1;
                Debug.Log("CI_IDLE_SMILE pool=[微笑] played=" + played
                    + " count=" + before + "->" + after + " ok=" + ok);
                if (!ok) Errors.Add("[H3] 待机笑容池未触发或 PlayCount 未增加");
            }

            // P0-1：脸红二次点击后等待 0.5s，断言控制器停用且参数回默认
            if (ExprMultiPhase == 0 && elapsed >= 29.4f && SettingsUi != null && Expressions != null)
            {
                ExprMultiPhase = 1;
                ExprMultiName = "脸红";
                var clicked = SettingsUi.ClickExpressionChip(ExprMultiName);
                ExprMultiIds = new List<string>(Expressions.ActiveExpressionParameterIds);
                ExprMultiAt = elapsed + 0.4f;
                Debug.Log("CI_EXPR_MULTI name=" + ExprMultiName + " ids=" + ExprMultiIds.Count
                    + " clicked=" + clicked);
                if (!clicked || ExprMultiIds.Count == 0) Errors.Add("[P0-1] 脸红 chip 未选中");
            }
            else if (ExprMultiPhase == 1 && elapsed >= ExprMultiAt && SettingsUi != null && Expressions != null)
            {
                ExprMultiPhase = 2;
                var before = Expressions.SelectedName;
                var clicked = SettingsUi.ClickExpressionChip(ExprMultiName);
                ExprMultiClearPending = true;
                ExprMultiClearCheckAt = elapsed + 0.5f;
                Debug.Log("CI_EXPR_MULTI name=" + ExprMultiName + " clear before=" + before
                    + " clicked=" + clicked + " wait=0.5");
            }
            else if (ExprMultiPhase == 2 && ExprMultiClearPending && elapsed >= ExprMultiClearCheckAt
                && Expressions != null)
            {
                ExprMultiPhase = 3;
                ExprMultiClearPending = false;
                var allDefault = ExprMultiIds != null && ExprMultiIds.Count > 0;
                if (ExprMultiIds != null)
                {
                    foreach (var id in ExprMultiIds)
                    {
                        var parameter = Model != null ? Model.Parameters.FindById(id) : null;
                        if (parameter == null || Mathf.Abs(parameter.Value - parameter.DefaultValue) > 0.001f)
                        {
                            allDefault = false;
                        }
                    }
                }

                var index = Expressions.CurrentExpressionIndex;
                var enabled = Expressions.ControllerEnabled;
                var ok = string.IsNullOrEmpty(Expressions.SelectedName) && index < 0 && !enabled && allDefault;
                Debug.Log("CI_EXPR_MULTI name=" + ExprMultiName + " afterWait selected=" + Expressions.SelectedName
                    + " index=" + index + " controller=" + enabled
                    + " ids=" + (ExprMultiIds != null ? ExprMultiIds.Count : 0)
                    + " allDefault=" + allDefault + " ok=" + ok);
                if (!ok) Errors.Add("[P0-1] 脸红等待后控制器未停/参数未回默认");
            }

            // 多表情：可叠加；体型1/2 互斥；再点逐个取消
            if (!MultiSelectChecked && elapsed >= 31.4f && SettingsUi != null && Expressions != null)
            {
                MultiSelectChecked = true;
                var black = SettingsUi.ClickExpressionChip("黑脸");
                var blush = SettingsUi.ClickExpressionChip("脸红");
                var bothOk = black && blush && Expressions.ManualNames.Count == 2
                    && Expressions.IsManualSelected("黑脸")
                    && Expressions.IsManualSelected("脸红");
                var unionIds = Expressions.ActiveExpressionParameterIds.Count;

                var body1 = SettingsUi.ClickExpressionChip("体型1");
                var body2 = SettingsUi.ClickExpressionChip("体型2");
                var mutexOk = body1 && body2
                    && !Expressions.IsManualSelected("体型1")
                    && Expressions.IsManualSelected("体型2")
                    && Expressions.ManualNames.Count == 3;

                Debug.Log("CI_EXPR_MULTI_SELECT black=" + black + " blush=" + blush
                    + " ids=" + unionIds + " manual=" + string.Join("+", Expressions.ManualNames)
                    + " bothOk=" + bothOk + " mutexOk=" + mutexOk);

                SettingsUi.ClickExpressionChip("黑脸");
                SettingsUi.ClickExpressionChip("脸红");
                SettingsUi.ClickExpressionChip("体型2");
                var cleared = Expressions.ManualNames.Count == 0
                    && string.IsNullOrEmpty(Expressions.SelectedName);
                Debug.Log("CI_EXPR_MULTI_CLEAR manualCount=" + Expressions.ManualNames.Count
                    + " selected=[" + Expressions.SelectedName + "] ok=" + cleared);

                if (!bothOk || unionIds < 2 || !mutexOk || !cleared)
                {
                    Errors.Add("[P1] 表情多选/体型互斥/逐项取消失败");
                }
            }

            // P1：点已选 chip 只移除自己，其他表情参数仍在（黑脸 key9 / 脸红 key7）
            if (!MultiRemoveChecked && elapsed >= 32.5f && SettingsUi != null && Expressions != null)
            {
                MultiRemoveChecked = true;
                SettingsUi.ClickExpressionChip("黑脸");
                SettingsUi.ClickExpressionChip("脸红");
                SettingsUi.ClickExpressionChip("黑脸");
                MultiRemoveAt = elapsed + 0.45f;
            }

            if (MultiRemoveAt > 0f && elapsed >= MultiRemoveAt)
            {
                MultiRemoveAt = 0f;
                var key1 = Model != null ? Model.Parameters.FindById("key1") : null;
                var key7 = Model != null ? Model.Parameters.FindById("key7") : null;
                var key1Value = key1 != null ? key1.Value : -999f;
                var key7Value = key7 != null ? key7.Value : -999f;
                var blackDefault = key1 == null || Mathf.Abs(key1Value - key1.DefaultValue) < 0.01f;
                var redKept = key7 != null && Mathf.Abs(key7Value - key7.DefaultValue) > 0.1f;
                var onlyRed = Expressions.ManualNames.Count == 1 && Expressions.IsManualSelected("脸红")
                    && !Expressions.IsManualSelected("黑脸");
                var ok = blackDefault && redKept && onlyRed;
                Debug.Log("CI_EXPR_MULTI_REMOVE key1=" + key1Value.ToString("F2")
                    + " key7=" + key7Value.ToString("F2")
                    + " manual=" + string.Join("+", Expressions.ManualNames)
                    + " blackDefault=" + blackDefault + " redKept=" + redKept + " ok=" + ok);
                if (!ok) Errors.Add("[P1] 点已选 chip 未只移除自己/其他表情参数丢失");
            }

            // P1：闪表情结束后 manualExpressions 不丢，手动参数仍在、闪参数回默认
            if (!FlashManualChecked && elapsed >= 33.2f && Expressions != null)
            {
                FlashManualChecked = true;
                SettingsUi.ClickExpressionChip("黑脸");
                Expressions.Flash("＞＜", 0.5f);
                FlashManualAt = elapsed + 0.9f;
            }

            if (FlashManualAt > 0f && elapsed >= FlashManualAt)
            {
                FlashManualAt = 0f;
                var key1 = Model != null ? Model.Parameters.FindById("key1") : null;
                var key5 = Model != null ? Model.Parameters.FindById("key5") : null;
                var key1Value = key1 != null ? key1.Value : -999f;
                var key5Value = key5 != null ? key5.Value : -999f;
                var manualKept = Expressions.ManualNames.Count == 2
                    && Expressions.IsManualSelected("黑脸")
                    && Expressions.IsManualSelected("脸红");
                var blackKept = key1 != null && Mathf.Abs(key1Value - key1.DefaultValue) > 0.1f;
                var flashCleared = key5 == null || Mathf.Abs(key5Value - key5.DefaultValue) < 0.01f;
                var ok = manualKept && blackKept && flashCleared;
                Debug.Log("CI_EXPR_FLASH_MANUAL key1=" + key1Value.ToString("F2")
                    + " key5=" + key5Value.ToString("F2")
                    + " manual=" + string.Join("+", Expressions.ManualNames)
                    + " manualKept=" + manualKept + " flashCleared=" + flashCleared
                    + " ok=" + ok);
                if (!ok) Errors.Add("[P1] 闪表情结束后手动集合丢失/参数未恢复");
            }

            // P1：开自动模式后 manualExpressions 清空、表情复位
            if (!AutoClearChecked && elapsed >= 34.6f && SettingsUi != null && Expressions != null)
            {
                AutoClearChecked = true;
                SettingsUi.ToggleSwitch("自动模式");
                var settings = SettingsStore.Current;
                var manualCleared = settings.manualExpressions == null
                    || settings.manualExpressions.Count == 0;
                var runtimeCleared = Expressions.ManualNames.Count == 0
                    && string.IsNullOrEmpty(Expressions.SelectedName);
                var reset = !Expressions.ControllerEnabled && !Expressions.SmileOn;
                var ok = settings.autoMode && manualCleared && runtimeCleared && reset;
                Debug.Log("CI_EXPR_AUTO_CLEAR autoMode=" + settings.autoMode
                    + " settingsManual=" + (settings.manualExpressions != null
                        ? settings.manualExpressions.Count : -1)
                    + " runtimeManual=" + Expressions.ManualNames.Count
                    + " selected=[" + Expressions.SelectedName + "]"
                    + " controller=" + Expressions.ControllerEnabled
                    + " smile=" + Expressions.SmileOn + " ok=" + ok);
                if (!ok) Errors.Add("[P1] 开自动模式后手动表情未清空/未复位");
            }

            // R17 §4：覆盖值生效 / 序列化往返 / 同预设 no-op
            if (!R17PresetChecked && elapsed >= 35.2f && SettingsUi != null && Expressions != null)
            {
                R17PresetChecked = true;
                var realPath = SettingsStore.FilePath;
                var isolatedPath = Path.Combine(MobileCi.CiOutDir, "r17-smile-settings.json");
                SettingsStore.SetFilePathForTest(isolatedPath);
                SettingsStore.ResetToDefaults();
                Debug.Log("CI_SMILE_OVERRIDE isolated=" + isolatedPath + " real=" + realPath);
                SettingsUi.ClickSmilePreset("微笑");
                var s = SettingsStore.Current;
                s.smileMouth = 0.33f;
                s.smileEyes = 0.61f;
                s.smileBrow = 0.22f;
                SettingsUi.SaveSmileParametersForTest();

                var saved = s.smilePresets != null
                    ? s.smilePresets.Find(v => v != null && v.name == "微笑") : null;
                var overrideOk = saved != null
                    && Mathf.Abs(saved.mouth - 0.33f) < 0.001f
                    && Mathf.Abs(saved.eyes - 0.61f) < 0.001f
                    && Mathf.Abs(saved.brow - 0.22f) < 0.001f;

                SettingsUi.ClickSmilePreset("大笑");
                SettingsUi.ClickSmilePreset("微笑");
                var applyOk = Mathf.Abs(s.smileEyes - 0.61f) < 0.01f
                    && Mathf.Abs(s.smileMouth - 0.33f) < 0.01f;

                var json = JsonUtility.ToJson(s);
                var loaded = JsonUtility.FromJson<PetSettings>(json);
                SettingsStore.Clamp(loaded);
                var loadedPreset = loaded.smilePresets != null
                    ? loaded.smilePresets.Find(v => v != null && v.name == "微笑") : null;
                var roundtripOk = loadedPreset != null
                    && Mathf.Abs(loadedPreset.eyes - 0.61f) < 0.001f;

                var beforeNoop = s.smileEyes;
                SettingsUi.ClickSmilePreset("微笑");
                var noopOk = Mathf.Abs(s.smileEyes - beforeNoop) < 0.001f;

                Debug.Log("CI_SMILE_OVERRIDE apply=" + applyOk + " override=" + overrideOk
                    + " roundtrip=" + roundtripOk + " noop=" + noopOk
                    + " values=" + s.smileMouth.ToString("F2") + "/" + s.smileEyes.ToString("F2")
                    + "/" + s.smileBrow.ToString("F2"));
                if (!overrideOk) Errors.Add("[R17] 保存参数未写入预设覆盖值");
                if (!applyOk) Errors.Add("[R17] 切换回来未使用覆盖值");
                if (!roundtripOk) Errors.Add("[R17] 覆盖值序列化往返丢失");
                if (!noopOk) Errors.Add("[R17] 同预设点击未 no-op");
                SettingsStore.ClearFilePathForTest();
                SettingsStore.EnsureLoaded();
            }

            // M2-2 UI 入口：必须走真实 Button.onClick.Invoke()
            if (!R17UiTested && elapsed >= 36.0f && SettingsUi != null)
            {
                R17UiTested = true;
                var root = Path.Combine(MobileCi.CiOutDir, "model-ui-tests");
                if (Directory.Exists(root)) Directory.Delete(root, true);
                Directory.CreateDirectory(root);
                var packageDir = Path.Combine(root, "ui-pack");
                Directory.CreateDirectory(packageDir);
                ModelPackageMeta.Write(packageDir, new PackageMeta
                {
                    id = "ui-pack",
                    displayName = "UI测试包",
                    model3 = "m.model3.json",
                    thumbnail = string.Empty,
                    importedAt = DateTime.UtcNow.ToString("o"),
                    sourceZip = "ui.zip",
                    fileCount = 1,
                    totalBytes = 1024
                });
                File.WriteAllText(Path.Combine(packageDir, "m.model3.json"), "{\"Version\":3}");
                var isolated = new PetSettings();
                var persistPath = Path.Combine(root, "ui-settings.json");
                SettingsUi.UseModelRootForTest(root, isolated,
                    () => SettingsStore.SaveTo(isolated, persistPath));
                SettingsUi.ClickPifuButton("皮套列表");
                var listOpen = SettingsUi.ModelListOpenForTest && SettingsUi.ModelRowCountForTest >= 2;
                var selectClicked = SettingsUi.ClickModelRowForTest("ui-pack");
                var activeOk = isolated.activeModelId == "ui-pack";
                var deleteClicked = SettingsUi.ClickModelDeleteForTest("ui-pack");
                var confirmClicked = SettingsUi.ConfirmModelDeleteForTest();
                var fallbackOk = isolated.activeModelId == string.Empty
                    && !Directory.Exists(packageDir);
                Debug.Log("CI_MODEL_UI listOpen=" + listOpen + " select=" + selectClicked
                    + " active=" + activeOk + " delete=" + deleteClicked
                    + " confirm=" + confirmClicked + " fallback=" + fallbackOk);
                if (!listOpen || !selectClicked || !activeOk || !deleteClicked
                    || !confirmClicked || !fallbackOk)
                {
                    Errors.Add("[M2-2] 皮套列表 UI 按钮链路失败");
                }

                SettingsUi.ResetModelLibraryForTest();
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }

            if (PortraitIndex < PortraitProbes.Length)
            {
                if (elapsed < NextPokeAt)
                {
                    return;
                }

                var probe = PortraitProbes[PortraitIndex];
                Interact.PokeAtWorld(Interact.CanvasPoint(probe.U, probe.V));

                var zone = Interact.LastZone;
                var ok = zone == probe.Expected;
                var line = Interact.LastLine;
                var bubbleText = Bubble != null ? Bubble.CurrentText : string.Empty;
                var state = Interact.Pet != null ? Interact.Pet.State.ToString() : "none";
                PortraitPokes.Add("u=" + MobileCi.F(probe.U) + "|v=" + MobileCi.F(probe.V)
                    + "|zone=" + zone + "|expected=" + probe.Expected + "|ok=" + ok);

                Debug.Log("CI_PORTRAIT poke#" + PortraitIndex
                    + " u=" + MobileCi.F(probe.U) + " v=" + MobileCi.F(probe.V)
                    + " zone=" + zone + " expected=" + probe.Expected + " ok=" + ok
                    + " line=[" + line + "]"
                    + " bubble=[" + bubbleText + "]"
                    + " state=" + state
                    + " bubbleSize=" + (Bubble != null ? Bubble.PanelSize.ToString("F0") : "?")
                    + " bubbleWidthRatio=" + (Bubble != null ? MobileCi.F(Bubble.WidthRatio) : "?"));

                PortraitIndex++;
                NextPokeAt = elapsed + 0.4f;

                if (PortraitIndex >= PortraitProbes.Length && !PortraitScreenShotTaken)
                {
                    PortraitScreenShotTaken = true;
                    try
                    {
                        ScreenCapture.CaptureScreenshot(Path.Combine(MobileCi.CiOutDir, "screen_portrait.png"));
                        Debug.Log("CI_PORTRAIT screen capture requested screen=" + Screen.width + "x" + Screen.height);
                    }
                    catch (Exception e)
                    {
                        Errors.Add("[ScreenCapture] " + e.GetType().Name + ": " + e.Message);
                    }
                }

                return;
            }

            // 闪表情到期后必须恢复：hold 不许冻住 key3（＞＜ 的表情参数）
            if (!PortraitExprChecked && elapsed >= 7.0f)
            {
                PortraitExprChecked = true;
                var expressions = UnityEngine.Object.FindObjectOfType<PetExpressions>();
                var motion = UnityEngine.Object.FindObjectOfType<PetIdleMotion>();
                var model = UnityEngine.Object.FindObjectOfType<Live2D.Cubism.Core.CubismModel>();
                var key3 = 0f;
                var key3Default = 0f;
                if (model != null)
                {
                    foreach (var parameter in model.Parameters)
                    {
                        if (parameter.Id == "key3")
                        {
                            key3 = parameter.Value;
                            key3Default = parameter.DefaultValue;
                        }
                    }
                }

                // 羁绊/待机会合法地挂表情；回归判据是 ＞＜ 的 key3 不被 hold 冻住
                var exprOk = Mathf.Abs(key3 - key3Default) < 0.01f
                    && (expressions == null || expressions.SelectedName != "＞＜");
                Debug.Log("CI_EXPRCHECK selected=[" + (expressions != null ? expressions.SelectedName : "?")
                    + "] hasActive=" + (expressions != null && expressions.HasActiveExpression)
                    + " holding=" + (motion != null && motion.IsHoldingPose)
                    + " key3=" + key3.ToString("F2") + " default=" + key3Default.ToString("F2")
                    + " ok=" + exprOk);
                if (!exprOk)
                {
                    Errors.Add("[ExprFlash] 闪表情到期未恢复或 key3 被 hold 冻住");
                }
            }

            // 睡意：设置面板打开前验一次熟睡姿态，再点一下唤醒
            if (!PortraitSleepForced && elapsed >= 5.0f)
            {
                PortraitSleepForced = true;
                if (Sleep != null)
                {
                    if (IdleActions != null)
                    {
                        IdleActions.enabled = false;
                    }

                    if (Expressions != null)
                    {
                        Expressions.ClearExpression();
                    }

                    Sleep.ForceStage("asleep");
                    Sleep.ApplyFrame();

                    var sleepModel = UnityEngine.Object.FindObjectOfType<Live2D.Cubism.Core.CubismModel>();
                    var eyeL = -999f;
                    var eyeR = -999f;
                    var angleZ = -999f;
                    if (sleepModel != null)
                    {
                        foreach (var parameter in sleepModel.Parameters)
                        {
                            switch (parameter.Id)
                            {
                                case "ParamEyeLOpen": eyeL = parameter.Value; break;
                                case "ParamEyeROpen": eyeR = parameter.Value; break;
                                case "ParamAngleZ": angleZ = parameter.Value; break;
                            }
                        }
                    }

                    Debug.Log("CI_SLEEP pose eyeL=" + eyeL.ToString("F2")
                        + " eyeR=" + eyeR.ToString("F2")
                        + " angleZ=" + angleZ.ToString("F2"));
                    Capture(elapsed, "sleep_asleep");
                    SleepWakeAt = elapsed + 0.5f;
                    Debug.Log("CI_SLEEP force asleep label=" + Sleep.StageLabel);
                }
            }

            if (SleepWakeAt > 0f && elapsed >= SleepWakeAt)
            {
                SleepWakeAt = 0f;
                if (Sleep != null)
                {
                    Sleep.NoteInteraction();
                    WakeWindowPending = true;
                    Debug.Log("CI_SLEEP wake stage=" + Sleep.Stage);
                }
            }

            // H1：醒来后 1s 窗口内取 eyeL 最大值，避免单帧眨眼把断言打穿
            if (WakeWindowPending && Sleep != null && Sleep.IsAwake)
            {
                WakeWindowPending = false;
                WakeWindowActive = true;
                WakeWindowEnd = elapsed + 1f;
                WakeEyeMax = -1f;
            }

            if (WakeWindowActive)
            {
                var wakeEyeL = -1f;
                var wakeModel = UnityEngine.Object.FindObjectOfType<Live2D.Cubism.Core.CubismModel>();
                if (wakeModel != null)
                {
                    foreach (var parameter in wakeModel.Parameters)
                    {
                        if (parameter.Id == "ParamEyeLOpen") wakeEyeL = parameter.Value;
                    }
                }

                WakeEyeMax = Mathf.Max(WakeEyeMax, wakeEyeL);
                if (elapsed >= WakeWindowEnd)
                {
                    WakeWindowActive = false;
                    if (IdleActions != null)
                    {
                        IdleActions.enabled = true;
                    }

                    var eyeOk = WakeEyeMax > 0.9f;
                    Debug.Log("CI_SLEEP_EYE window=1.0s maxEyeL=" + WakeEyeMax.ToString("F2")
                        + " ok=" + eyeOk);
                    if (!eyeOk) Errors.Add("[H1] 睡醒后 1s 内 eyeL 未超过 0.9");
                }
            }

            // P0-3 闪表情：连点 3 次头部，最终 key3 必须回 0
            if (Interact != null && !Poke3Started && elapsed >= 9.2f)
            {
                Poke3Started = true;
                Poke3Index = 0;
                Poke3NextAt = elapsed;
            }

            if (Poke3Started && Poke3Index < 3 && elapsed >= Poke3NextAt)
            {
                Interact.PokeZone(PetZone.Face);
                Poke3Index++;
                Poke3NextAt = elapsed + 0.25f;
                Debug.Log("CI_POKE3 n=" + Poke3Index);
            }

            if (Poke3Started && !Poke3Checked && elapsed >= 11.2f)
            {
                Poke3Checked = true;
                var key3 = Model != null ? Model.Parameters.FindById("key3") : null;
                var value = key3 != null ? key3.Value : -999f;
                var ok = Mathf.Abs(value) < 0.01f;
                Debug.Log("CI_POKE3 key3=" + value.ToString("F2")
                    + " time=" + elapsed.ToString("F2") + " ok=" + ok);
                if (!ok)
                {
                    Errors.Add("[Poke3] 连点 3 次后 key3 未回 0");
                }
            }

            // P0-2 视线曲线：合成触摸（batchmode 无真实触摸）
            if (Gaze != null && !GazeSeqStarted && elapsed >= 8.2f)
            {
                GazeSeqStarted = true;
                Gaze.TestPress(new Vector2(Screen.width * 0.85f, Screen.height * 0.30f));
                GazeSamples.Clear();
                GazeCurveT0 = elapsed + 0.3f;
                GazeReleaseAt = GazeCurveT0 + 0.2f;
                Debug.Log("CI_GAZE_SEQ press at=" + elapsed.ToString("F2"));
            }

            if (Gaze != null && GazeSeqStarted && !GazeHoldSampled && elapsed >= GazeCurveT0)
            {
                GazeHoldSampled = true;
                SampleGaze("hold", elapsed);
                Gaze.TestRelease();
            }

            if (Gaze != null && GazeReleaseAt > 0f && elapsed >= GazeReleaseAt)
            {
                GazeReleaseAt = 0f;
                GazeCurveT0 = elapsed;
                SampleGaze("release+0", elapsed);
            }

            if (Gaze != null && GazeHoldSampled && GazeReleaseAt == 0f)
            {
                if (GazeSamples.Count == 2 && elapsed >= GazeCurveT0 + 0.1f) SampleGaze("release+0.1", elapsed);
                if (GazeSamples.Count == 3 && elapsed >= GazeCurveT0 + 1.0f) SampleGaze("release+1", elapsed);
                if (GazeSamples.Count == 4 && elapsed >= GazeCurveT0 + 2.5f) SampleGaze("release+2.5", elapsed);
                if (GazeSamples.Count == 5 && elapsed >= GazeCurveT0 + 6.0f) SampleGaze("release+6", elapsed);

                if (!GazeWanderWindowActive && !GazeWanderDone && elapsed >= GazeCurveT0 + 5.0f)
                {
                    GazeWanderWindowActive = true;
                    GazeWanderWindowStart = Mathf.Max(elapsed, GazeCurveT0 + 5.0f);
                    GazeWanderWindowEnd = GazeWanderWindowStart + 4.5f;
                    GazeWanderMaxAbs = 0f;
                    GazeWanderMin = float.MaxValue;
                    GazeWanderMax = float.MinValue;
                    GazeWanderCount = 0;
                }

                if (GazeWanderWindowActive && elapsed >= GazeWanderWindowStart)
                {
                    var wanderAx = Model != null ? Model.Parameters.FindById("ParamAngleX") : null;
                    var axValue = wanderAx != null ? wanderAx.Value : 0f;
                    GazeWanderMaxAbs = Mathf.Max(GazeWanderMaxAbs, Mathf.Abs(axValue));
                    GazeWanderMin = Mathf.Min(GazeWanderMin, axValue);
                    GazeWanderMax = Mathf.Max(GazeWanderMax, axValue);
                    GazeWanderCount++;

                    if (elapsed >= GazeWanderWindowEnd)
                    {
                        GazeWanderWindowActive = false;
                        GazeWanderDone = true;
                        Debug.Log("CI_GAZE_WANDER window=release+5s..+9.5s samples=" + GazeWanderCount
                            + " maxAbs=" + GazeWanderMaxAbs.ToString("F2")
                            + " range=" + (GazeWanderMax - GazeWanderMin).ToString("F2")
                            + " min=" + GazeWanderMin.ToString("F2")
                            + " max=" + GazeWanderMax.ToString("F2"));
                        WriteGazeCurve();
                    }
                }
            }

            // 戳完以后：6.2s 打开设置面板截图，7.4s 关掉
            if (!PortraitSettingsOpened && elapsed >= 6.2f)
            {
                PortraitSettingsOpened = true;
                PortraitSettingsRows = SettingsUi != null ? SettingsUi.RowCount : 0;

                if (SettingsUi != null)
                {
                    SettingsUi.Open();
                    // 布局调参窗的实时重建路径也要能跑
                    SettingsUi.RebuildLayout();
                    SettingsUi.Open();
                    PortraitSettingsOpenState = SettingsUi.IsOpen;
                    if (Interact != null)
                    {
                        Interact.SimulateSwing(new Vector2(6000f, 0f));
                        Debug.Log("CI_SWING line=" + Interact.LastSwingLine);
                        Interact.SimulateRua();
                        var ruaOk = !string.IsNullOrEmpty(Interact.LastLine)
                            && !string.IsNullOrEmpty(Interact.LastSwingLine);
                        Debug.Log("CI_RUA_ACCEPT line=" + Interact.LastLine
                            + " swing=" + Interact.LastSwingLine + " ok=" + ruaOk);
                        if (!ruaOk) Errors.Add("[H2] rua 台词/甩动台词为空");
                    }

                    var idlePoolCount = SettingsStore.Current.idleMotions.Count
                        + SettingsStore.Current.idleExpressions.Count
                        + SettingsStore.Current.idleSmiles.Count;
                    var idlePoolOk = idlePoolCount > 0 && IdleActions != null;
                    Debug.Log("CI_IDLE_POOL motions=" + SettingsStore.Current.idleMotions.Count
                        + " expressions=" + SettingsStore.Current.idleExpressions.Count
                        + " smiles=" + SettingsStore.Current.idleSmiles.Count
                        + " actions=" + (IdleActions != null ? IdleActions.PlayCount : 0)
                        + " ok=" + idlePoolOk);
                    if (!idlePoolOk) Errors.Add("[H2] 待机池为空或 IdleActions 缺失");
                    PortraitPifuInfo = SettingsUi.PifuSummary;

                    Debug.Log("CI_BOND ui=" + SettingsUi.BondText);
                    Capture(elapsed, "panel_home");

                    SettingsUi.QuitApp();
                    Debug.Log("CI_QUIT open=" + SettingsUi.IsQuitConfirmOpen);
                    Capture(elapsed, "quit_confirm");
                    SettingsUi.CancelQuitConfirm();

                    SettingsUi.BeginCropEdit();
                    Debug.Log("CI_CROP editorOpen=True");
                    Capture(elapsed, "crop_edit");
                    SettingsUi.CancelCropEdit();

                    // 先在「互动」里量滑杆，再切「显示」验半身取景（截图停在显示卡片）
                    SettingsUi.SelectGroup("互动");
                    PortraitSliderInfo = SettingsUi.DescribeSlider("说话口型");
                    Capture(elapsed, "interaction_card");

                    SettingsUi.SelectGroup("待机动作");
                    Capture(elapsed, "idle_card");

                    // 「气泡」开关来回切一次，确认开关真的接到了组件
                    var before = Bubble != null && Bubble.enabled;
                    SettingsUi.ToggleSwitch("气泡");
                    PortraitBubbleToggled = Bubble != null && !Bubble.enabled;
                    PortraitBubbleHidden = Bubble == null || !Bubble.IsVisible;
                    SettingsUi.ToggleSwitch("气泡");
                    PortraitBubbleRestored = Bubble != null && Bubble.enabled == before;

                    SettingsUi.SelectGroup("显示");
                    SettingsUi.SetFraming("bust");
                    PortraitZoomInfo = Zoom != null
                        ? Zoom.CurrentFraming + "/" + Zoom.CurrentCrop.ToString("F2")
                            + "/" + Zoom.CurrentScale.ToString("F3")
                        : "none";
                    // 动作控制：互斥切换 + 再点取消
                    SettingsUi.SelectGroup("动作控制");
                    SettingsUi.SelectAction("默认手切举手");
                    var action1 = Motion != null ? Motion.CurrentAction : "?";
                    SettingsUi.SelectAction("狗尾草切换出来");
                    var action2 = Motion != null ? Motion.CurrentAction : "?";
                    PortraitActionInfo = action1 + "->" + action2;

                    // 表情：播一个最直观的（脸红 key7），记录参数前后值
                    ExprBefore = Key7 != null ? Key7.Value : -1f;
                    SettingsUi.PlayExpression("脸红");
                    ExprInfo = (Expressions != null ? Expressions.Count : -1) + ":" + (Expressions != null ? Expressions.NameAt(0) : "?");

                    // 笑容三条滑杆：直接写参数验证（默认 0，这里临时拉 0.6/0.4/0.2）
                    SmileBefore = SmileMouth != null ? SmileMouth.Value : -1f;
                    if (Expressions != null)
                    {
                        Expressions.ConfigureSmile(true, 0.6f, 0.4f, 0.2f);
                    }
                    SettingsUi.SelectGroup("表情控制");
                    Debug.Log("CI_POPUP scroll=" + SettingsUi.PopupScrollInfo);
                    Capture(elapsed, "expression_card");
                    SettingsUi.SelectGroup("动作控制");

                    PortraitSelectedGroup = SettingsUi.SelectedGroup;

                    // 使用说明浮层：打开再关掉，确认构建没异常
                    SettingsUi.OpenHelp();
                    PortraitHelpOpened = SettingsUi.IsHelpOpen;
                    SettingsUi.CloseHelp();
                    PortraitHelpClosed = !SettingsUi.IsHelpOpen;
                }

                Debug.Log("CI_PORTRAIT settingsOpen=" + PortraitSettingsOpenState
                    + " rows=" + PortraitSettingsRows
                    + " groups=" + (SettingsUi != null ? SettingsUi.GroupCount : 0)
                    + " rebuilt=" + (SettingsUi != null && SettingsUi.RowCount > 0)
                    + " switches=" + (SettingsUi != null ? SettingsUi.SwitchCount : 0)
                    + " selected=" + PortraitSelectedGroup
                    + " zoom=" + PortraitZoomInfo
                    + " bubbleToggled=" + PortraitBubbleToggled
                    + " bubbleHidden=" + PortraitBubbleHidden
                    + " bubbleRestored=" + PortraitBubbleRestored
                    + " slider=" + PortraitSliderInfo
                    + " help=" + PortraitHelpOpened + "/" + PortraitHelpClosed
                    + " pifu=[" + PortraitPifuInfo + "]");
                return;
            }

            if (PortraitSettingsOpened && !PortraitSettingsClosed && elapsed >= 7.8f)
            {
                PortraitSettingsClosed = true;

                if (SettingsUi != null)
                {
                    Debug.Log("CI_MOTION hold=" + (Motion != null ? Motion.IsHoldingPose : false)
                        + " action=" + (Motion != null ? Motion.CurrentAction : "?")
                        + " playing=" + (Motion != null && Motion.IsPlaying));

                    // 再点同一个动作应取消回 IDLE
                    SettingsUi.SelectAction("狗尾草切换出来");
                    PortraitActionCancel = Motion != null ? Motion.CurrentAction : "?";
                    ExprAfter = Key7 != null ? Key7.Value : -1f;
                    SmileAfter = SmileMouth != null ? SmileMouth.Value : -1f;
                    Debug.Log("CI_EXPR key7 before=" + ExprBefore.ToString("F3")
                        + " after=" + ExprAfter.ToString("F3") + " count=" + ExprInfo);
                    Debug.Log("CI_EXPR smile before=" + SmileBefore.ToString("F3")
                        + " after=" + SmileAfter.ToString("F3"));

                    // 验收里切过半身取景，关面板前恢复全身，别污染本机 settings.json
                    SettingsUi.SetFraming("full");
                    SettingsUi.Close();
                    PortraitSettingsClosedState = !SettingsUi.IsOpen;
                }

                Debug.Log("CI_PORTRAIT settingsClosed=" + PortraitSettingsClosedState);
            }
        }

        private static void AttachStory()
        {
            Story = UnityEngine.Object.FindObjectOfType<StoryView>();
            NextStoryStepAt = 2.0f;

            // batchmode 屏幕是 4:3，剧情取景按 16:9 算三档站位才准
            if (Cam != null)
            {
                Cam.aspect = 16f / 9f;
            }

            if (Story != null)
            {
                Story.ReplySeconds = 0.05f;
            }

            // 和竖屏一样：batchmode 下 Overlay 层不进 Camera.Render，临时改成 ScreenSpaceCamera 才能截到 UI
            var canvas = UnityEngine.Object.FindObjectOfType<Canvas>();
            if (canvas != null && Cam != null)
            {
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = Cam;
                canvas.planeDistance = 1f;
            }

            Debug.Log("CI_STORY view=" + (Story != null)
                + " camAspect=" + (Cam != null ? MobileCi.F(Cam.aspect) : "?")
                + " canvasMoved=" + (canvas != null));
        }

        private static void DriveStory(float elapsed)
        {
            if (Story == null)
            {
                return;
            }

            if (Story.Runner == null)
            {
                if (elapsed > 20f)
                {
                    Errors.Add("剧情数据 20 秒内没有加载出来");
                    Finish();
                }

                return;
            }

            if (!StoryPositionStarted)
            {
                StoryPositionStarted = true;
                SettingsStore.Current.storyPosition = 0;
                SettingsStore.Save();
                var persisted = SettingsStore.Load();
                var persistOk = persisted != null && persisted.storyPosition == 0;
                var probe = SettingsStore.Load();
                probe.storyPosition = 99;
                SettingsStore.SaveTo(probe, SettingsStore.FilePath);
                var clamped = SettingsStore.Load();
                var clampOk = clamped != null && clamped.storyPosition == 2;
                SettingsStore.Current.storyPosition = 0;
                SettingsStore.Save();
                Story.ApplyStoryPosition();
                StoryPositionStart = Story.ModelPositionFraction;
                Debug.Log("CI_STORY_POSITION start slot=0 fraction=" + StoryPositionStart.ToString("F2")
                    + " persistOk=" + persistOk + " clampOk=" + clampOk);
                if (!persistOk || !clampOk)
                {
                    Errors.Add("[P0-5] storyPosition 持久化/钳制失败");
                }
            }

            if (!StoryPositionChecked && StorySteps.Count >= 3)
            {
                StoryPositionChecked = true;
                var after3 = Story.ModelPositionFraction;
                SettingsStore.Current.storyPosition = 2;
                SettingsStore.Save();
                Story.ApplyStoryPosition();
                var right = Story.ModelPositionFraction;
                SettingsStore.Current.storyPosition = 1;
                SettingsStore.Save();
                Story.ApplyStoryPosition();
                var center = Story.ModelPositionFraction;
                var ok = Mathf.Abs(after3 - StoryPositionStart) < 0.001f
                    && Mathf.Abs(StoryPositionStart - 0.30f) < 0.001f
                    && Mathf.Abs(right - 0.70f) < 0.001f
                    && Mathf.Abs(center - 0.50f) < 0.001f;
                Debug.Log("CI_STORY_POSITION after3=" + after3.ToString("F2")
                    + " start=" + StoryPositionStart.ToString("F2")
                    + " right=" + right.ToString("F2") + " center=" + center.ToString("F2")
                    + " ok=" + ok);
                if (!ok) Errors.Add("[P0-5] 剧情位置未固定或档位不生效");
            }

            if (elapsed < NextStoryStepAt)
            {
                return;
            }

            NextStoryStepAt = elapsed + 0.3f;

            var runner = Story.Runner;
            if (runner.IsFinished)
            {
                if (!StoryReachedEnding)
                {
                    StoryReachedEnding = true;
                    StoryEndingTitle = runner.Ending != null ? runner.Ending.Title : string.Empty;
                    StoryEndingScore = runner.Score;
                    StoryEndAt = elapsed + 6f;
                    StorySteps.Add("END:" + StoryEndingTitle + "|score=" + runner.Score);
                    Debug.Log("CI_STORY ending=[" + StoryEndingTitle + "] score=" + runner.Score
                        + " steps=" + StorySteps.Count);
                }

                return;
            }

            var nodeId = runner.Node != null ? runner.Node.Id : "?";
            if (Story.IsTyping)
            {
                Story.Advance();
                return;
            }

            if (Story.ChoiceCount > 0)
            {
                StorySteps.Add(nodeId + "|choices=" + Story.ChoiceCount + "|score=" + runner.Score);
                Debug.Log("CI_STORY node=" + nodeId
                    + " choices=" + Story.ChoiceCount
                    + " score=" + runner.Score
                    + " pos=" + MobileCi.F(Story.ModelPositionFraction));

                if (!StoryChoicesCaptured)
                {
                    StoryChoicesCaptured = true;
                    CaptureLayoutAndShot(nodeId, elapsed);
                }

                Story.ChooseOption(0);
                return;
            }

            StorySteps.Add(nodeId + "|advance");
            Story.Advance();
        }

        private static void CaptureLayoutAndShot(string nodeId, float elapsed)
        {
            var dialog = Story.ChoiceRoot != null ? Story.ChoiceRoot.parent as RectTransform : null;
            var speaker = dialog != null ? dialog.Find("Speaker") : null;
            var speakerText = speaker != null ? speaker.GetComponent<Text>() : null;
            var choicesInDialog = Story.ChoiceRoot != null
                && Story.ChoiceRoot.parent != null
                && Story.ChoiceRoot.parent.name == "Dialog";
            var modelBottom = Story.ModelBottomViewportY;
            var modelTop = Story.ModelTopViewportY;
            var dialogTop = Story.DialogTopFraction;
            var cropped = modelBottom < dialogTop;

            var line = "node=" + nodeId
                + "|choicesParent=" + (Story.ChoiceRoot != null && Story.ChoiceRoot.parent != null
                    ? Story.ChoiceRoot.parent.name
                    : "none")
                + "|choicesInDialog=" + choicesInDialog
                + "|speaker=" + (speakerText != null ? speakerText.text : "none")
                + "|dialogTop=" + dialogTop.ToString("F3")
                + "|modelTop=" + modelTop.ToString("F3")
                + "|modelBottom=" + modelBottom.ToString("F3")
                + "|bustCropped=" + cropped
                + "|zoom=" + Story.Zoom.ToString("F3");

            StoryLayout.Add(line);
            Debug.Log("CI_STORY layout " + line);

            Capture(elapsed, "story_choices");

            Story.OpenMenu();
            Debug.Log("CI_STORY menu=" + Story.MenuSummary + " open=" + Story.IsMenuOpen);
            Capture(elapsed, "story_menu");
            Story.CloseMenu();
        }

        private static void AttachFlow()
        {
            FlowPhase = 0;
            NextFlowAt = 1.2f;
            RefreshCamera();
            Debug.Log("CI_FLOW start scene=" + SceneManager.GetActiveScene().name
                + " buildScenes=" + EditorBuildSettings.scenes.Length);
        }

        /// <summary>场景切换后重找相机，并把 Overlay Canvas 临时改成 ScreenSpaceCamera（batchmode 截图需要）。</summary>
        private static void RefreshCamera()
        {
            var cam = Camera.main;
            if (cam != null)
            {
                Cam = cam;
            }

            var canvas = UnityEngine.Object.FindObjectOfType<Canvas>();
            if (canvas != null && Cam != null)
            {
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = Cam;
                canvas.planeDistance = 1f;
            }
        }

        private static void DriveFlow(float elapsed)
        {
            if (elapsed > 25f)
            {
                Errors.Add("场景流转 25 秒没收尾，phase=" + FlowPhase);
                Finish();
                return;
            }

            if (FlowPhase == 0 && elapsed >= NextFlowAt)
            {
                FlowPhase = 1;
                NextFlowAt = elapsed + 3f;

                var panel = UnityEngine.Object.FindObjectOfType<SettingsPanel>();
                FlowLog.Add("portrait|scene=" + SceneManager.GetActiveScene().name + "|panel=" + (panel != null));
                Debug.Log("CI_FLOW phase0 scene=" + SceneManager.GetActiveScene().name
                    + " panel=" + (panel != null));

                if (panel != null)
                {
                    panel.EnterStory();
                }

                return;
            }

            if (FlowPhase == 1 && elapsed >= NextFlowAt)
            {
                FlowPhase = 2;
                NextFlowAt = elapsed + 3f;

                RefreshCamera();
                var scene = SceneManager.GetActiveScene().name;
                var view = UnityEngine.Object.FindObjectOfType<StoryView>();
                FlowLog.Add("story|scene=" + scene + "|view=" + (view != null));
                Debug.Log("CI_FLOW phase1 scene=" + scene + " view=" + (view != null));

                if (view != null)
                {
                    view.ExitStory();
                }

                return;
            }

            if (FlowPhase == 2 && elapsed >= NextFlowAt)
            {
                FlowPhase = 3;

                RefreshCamera();
                var scene = SceneManager.GetActiveScene().name;
                var canvas = UnityEngine.Object.FindObjectOfType<Canvas>();
                var buttonLayout = DescribeButton("SettingsButton", canvas);
                var panel = UnityEngine.Object.FindObjectOfType<SettingsPanel>();
                FlowLog.Add("back|scene=" + scene + "|panel=" + (panel != null) + "|" + buttonLayout);
                Debug.Log("CI_FLOW phase2 scene=" + scene + " panel=" + (panel != null)
                    + " " + buttonLayout);

                Capture(elapsed, "flow_back");
                Finish();
            }
        }

        private static void AttachStep2()
        {
            var host = Model.gameObject;

            var bridge = host.GetComponent<ParamBridge>();
            if (bridge == null)
            {
                bridge = host.AddComponent<ParamBridge>();
            }

            var mouth = host.GetComponent<MouthSync>();
            if (mouth == null)
            {
                mouth = host.AddComponent<MouthSync>();
            }

            Pet = host.GetComponent<PetController>();
            if (Pet == null)
            {
                Pet = host.AddComponent<PetController>();
            }

            Debug.Log("CI_STEP2 attached bridgeReady=" + bridge.IsReady
                + " cached=" + bridge.CachedCount
                + " mouth=" + (mouth != null)
                + " pet=" + (Pet != null));
        }

        private static void DriveStep2(float elapsed)
        {
            if (Pet == null)
            {
                return;
            }

            if (Phase1At < 0f && elapsed >= 1.0f)
            {
                Phase1At = elapsed;
                SayReturned = Pet.Say("你好呀。", 2.0f);
                Debug.Log("CI_STEP2 say#1 t=" + MobileCi.F(elapsed)
                    + " returned=" + MobileCi.F(SayReturned)
                    + " state=" + Pet.State);
            }
            else if (Phase2At < 0f && elapsed >= 4.0f)
            {
                Phase2At = elapsed;
                var silent = Pet.Say("……", 1.0f);
                Debug.Log("CI_STEP2 say#2(静音) t=" + MobileCi.F(elapsed)
                    + " returned=" + MobileCi.F(silent)
                    + " state=" + Pet.State);
            }
        }

        private static void RecordSeries()
        {
            if (EyeL != null && EyeR != null)
            {
                EyeSeries.Add(Mathf.Min(EyeL.Value, EyeR.Value));
            }

            if (Breath != null)
            {
                BreathSeries.Add(Breath.Value);
            }

            if (BodyZ != null)
            {
                BodyZSeries.Add(BodyZ.Value);
            }

            if (AngleZ != null)
            {
                AngleSeries.Add(AngleZ.Value);
            }

            if (MouthParam != null)
            {
                MouthTimes.Add(Time.unscaledTime - StartTime);
                MouthValues.Add(MouthParam.Value);
            }
        }

        private static void Capture(float elapsed, string label)
        {
            var index = Shots.Count.ToString("00", CultureInfo.InvariantCulture);
            var fileName = (label == null ? "shot_" + index : label + "_" + index)
                + "_" + MobileCi.F(elapsed) + "s.png";
            var path = Path.Combine(MobileCi.CiOutDir, fileName);

            RenderTexture rt = null;
            Texture2D tex = null;
            var previousTarget = Cam.targetTexture;
            var previousActive = RenderTexture.active;

            // 竖屏 720×1280；剧情横屏 1280×720
            var width = Mode == MobileCi.ModeStory ? 1280 : TargetWidth;
            var height = Mode == MobileCi.ModeStory ? 720 : TargetHeight;

            try
            {
                rt = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                Cam.targetTexture = rt;
                Cam.Render();

                RenderTexture.active = rt;
                tex = new Texture2D(width, height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply(false);

                var shot = Measure(tex, elapsed, fileName);
                var png = tex.EncodeToPNG();
                if (png != null && png.Length > 0)
                {
                    File.WriteAllBytes(path, png);
                    shot.Bytes = png.Length;
                }

                Shots.Add(shot);
                Debug.Log("CI_SHOT " + fileName + " nonBg=" + shot.NonBackground
                    + " whiteRatio=" + MobileCi.F(shot.WhiteRatio)
                    + " colorRatio=" + MobileCi.F(shot.ColorRatio)
                    + " eyeL=" + MobileCi.F(shot.EyeL) + " breath=" + MobileCi.F(shot.Breath));
            }
            catch (Exception e)
            {
                Errors.Add("[Capture] " + e.GetType().Name + ": " + e.Message);
                Debug.LogError("CI_FAIL 截图失败: " + e);
            }
            finally
            {
                RenderTexture.active = previousActive;
                if (Cam != null)
                {
                    Cam.targetTexture = previousTarget;
                }

                if (rt != null)
                {
                    RenderTexture.ReleaseTemporary(rt);
                }

                if (tex != null)
                {
                    UnityEngine.Object.DestroyImmediate(tex);
                }
            }
        }

        private static Shot Measure(Texture2D tex, float elapsed, string fileName)
        {
            var pixels = tex.GetPixels32();
            var background = pixels[0]; // 左上角一定是背景

            var nonBg = 0;
            var white = 0;
            var colored = 0;
            long sumLum = 0;
            long sumSat = 0;

            foreach (var p in pixels)
            {
                var dr = Mathf.Abs(p.r - background.r);
                var dg = Mathf.Abs(p.g - background.g);
                var db = Mathf.Abs(p.b - background.b);
                if (dr + dg + db <= 18)
                {
                    continue;
                }

                nonBg++;
                var max = Mathf.Max(p.r, Mathf.Max(p.g, p.b));
                var min = Mathf.Min(p.r, Mathf.Min(p.g, p.b));
                var sat = max - min;

                sumLum += (long)(p.r * 0.299f + p.g * 0.587f + p.b * 0.114f);
                sumSat += sat;

                if (p.r >= 235 && p.g >= 235 && p.b >= 235)
                {
                    white++;
                }

                if (sat >= 24)
                {
                    colored++;
                }
            }

            var shot = new Shot
            {
                File = fileName,
                Time = elapsed,
                NonBackground = nonBg,
                Background = "#" + background.r.ToString("x2") + background.g.ToString("x2") + background.b.ToString("x2"),
                TotalPixels = pixels.Length
            };

            if (nonBg > 0)
            {
                shot.WhiteRatio = white / (float)nonBg;
                shot.ColorRatio = colored / (float)nonBg;
                shot.MeanLum = sumLum / (float)nonBg;
                shot.MeanSat = sumSat / (float)nonBg;
            }

            shot.EyeL = EyeL != null ? EyeL.Value : -1f;
            shot.EyeR = EyeR != null ? EyeR.Value : -1f;
            shot.Breath = Breath != null ? Breath.Value : -1f;
            shot.AngleZ = AngleZ != null ? AngleZ.Value : -1f;
            return shot;
        }

        private static string BuildModelInfo()
        {
            var sb = new StringBuilder();
            sb.Append("{");
            sb.Append("\"name\":").Append(Quote(Model.name)).Append(",");
            sb.Append("\"drawables\":").Append(Model.Drawables.Length).Append(",");
            sb.Append("\"parameters\":").Append(Model.Parameters.Length).Append(",");
            sb.Append("\"parts\":").Append(Model.Parts.Length).Append(",");
            sb.Append("\"mocLoaded\":").Append(Model.Moc != null ? "true" : "false").Append(",");

            var canvas = Model.CanvasInformation;
            if (canvas != null)
            {
                sb.Append("\"canvas\":{\"w\":").Append(MobileCi.F(canvas.CanvasWidth))
                    .Append(",\"h\":").Append(MobileCi.F(canvas.CanvasHeight))
                    .Append(",\"ppu\":").Append(MobileCi.F(canvas.PixelsPerUnit)).Append("},");
            }

            var controller = Model.GetComponent<CubismRenderController>();
            sb.Append("\"rendererInitialized\":").Append(controller != null && controller.IsInitialized ? "true" : "false").Append(",");

            var nullMesh = 0;
            var nullMaterial = 0;
            var nullTexture = 0;
            var renderers = 0;
            var textures = new List<string>();
            var textureKeys = new HashSet<int>();

            foreach (var renderer in Model.GetComponentsInChildren<CubismRenderer>(true))
            {
                renderers++;
                if (renderer.Mesh == null)
                {
                    nullMesh++;
                }

                if (renderer.Material == null)
                {
                    nullMaterial++;
                }

                var tex = renderer.MainTexture;
                if (tex == null)
                {
                    nullTexture++;
                    continue;
                }

                if (textureKeys.Add(tex.GetInstanceID()))
                {
                    textures.Add("{\"name\":" + Quote(tex.name)
                        + ",\"w\":" + tex.width
                        + ",\"h\":" + tex.height
                        + ",\"format\":" + Quote(tex.format.ToString())
                        + ",\"mip\":\"" + (tex.mipmapCount > 1 ? "on" : "off") + "\"}");
                }
            }

            sb.Append("\"renderers\":").Append(renderers).Append(",");
            sb.Append("\"nullMesh\":").Append(nullMesh).Append(",");
            sb.Append("\"nullMaterial\":").Append(nullMaterial).Append(",");
            sb.Append("\"nullTexture\":").Append(nullTexture).Append(",");
            sb.Append("\"textures\":[").Append(string.Join(",", textures.ToArray())).Append("]");
            sb.Append("}");
            return sb.ToString();
        }

        private static void Finish()
        {
            SessionState.SetString(MobileCi.PlayStateKey, MobileCi.PlayStateDone);
            if (MobileCi.DisplayQualityFailed)
            {
                Errors.Add("[Display] 帧率/画质档位断言失败");
            }

            var eyeMin = Min(EyeSeries);
            var eyeMax = Max(EyeSeries);
            var breathMin = Min(BreathSeries);
            var breathMax = Max(BreathSeries);
            var bodyZRange = Max(BodyZSeries) - Min(BodyZSeries);
            var angleMin = Min(AngleSeries);
            var angleMax = Max(AngleSeries);

            // 步骤 2：口型 / 状态机探针统计
            var talkMax = -1f;
            var talkMin = -1f;
            var silentMax = -1f;
            var talkSamples = 0;
            var silentSamples = 0;
            var silentAboveThreshold = 0;
            if (Mode == MobileCi.ModeStep2 && MouthTimes.Count > 0)
            {
                talkMax = float.MinValue;
                talkMin = float.MaxValue;
                silentMax = 0f;
                var talkFound = false;
                var silentFound = false;

                for (var i = 0; i < MouthTimes.Count; i++)
                {
                    var t = MouthTimes[i];
                    var v = MouthValues[i];

                    if (Phase1At >= 0f && t >= Phase1At && t <= Phase1At + 2f)
                    {
                        talkMax = Mathf.Max(talkMax, v);
                        talkMin = Mathf.Min(talkMin, v);
                        talkFound = true;
                        talkSamples++;
                    }

                    if (Phase2At >= 0f && t >= Phase2At && t <= Phase2At + 1f)
                    {
                        silentMax = Mathf.Max(silentMax, v);
                        silentFound = true;
                        silentSamples++;
                        if (v > 0.05f)
                        {
                            silentAboveThreshold++;
                        }
                    }
                }

                if (!talkFound)
                {
                    talkMax = -1f;
                    talkMin = -1f;
                }

                if (!silentFound)
                {
                    silentMax = -1f;
                }
            }

            // 竖屏：最后一戳的台词（1.8s，约 5.0s 结束）之后，嘴巴应保持闭合
            var idleMouthMax = -1f;
            var idleMouthSamples = 0;
            var idleMouthAbove = 0;
            if (Mode == MobileCi.ModePortrait && MouthTimes.Count > 0)
            {
                idleMouthMax = 0f;
                for (var i = 0; i < MouthTimes.Count; i++)
                {
                    var t = MouthTimes[i];
                    if (t < 5.2f || t > 6.0f)
                    {
                        continue;
                    }

                    var v = MouthValues[i];
                    idleMouthMax = Mathf.Max(idleMouthMax, v);
                    idleMouthSamples++;
                    if (v > 0.05f)
                    {
                        idleMouthAbove++;
                    }
                }
            }

            var sb = new StringBuilder();
            sb.Append("{\n");
            sb.Append("  \"unity\": ").Append(Quote(Application.unityVersion)).Append(",\n");
            sb.Append("  \"graphics\": ").Append(Quote(SystemInfo.graphicsDeviceType.ToString())).Append(",\n");
            sb.Append("  \"graphicsName\": ").Append(Quote(SystemInfo.graphicsDeviceName)).Append(",\n");
            sb.Append("  \"colorSpace\": ").Append(Quote(QualitySettings.activeColorSpace.ToString())).Append(",\n");
            sb.Append("  \"scene\": ").Append(Quote(SceneManager.GetActiveScene().path)).Append(",\n");
            sb.Append("  \"durationSeconds\": ").Append(MobileCi.F(Time.unscaledTime - StartTime)).Append(",\n");
            sb.Append("  \"model\": ").Append(ModelInfoJson).Append(",\n");
            sb.Append("  \"params\": {");
            sb.Append("\"eyeMin\":").Append(MobileCi.F(eyeMin))
                .Append(",\"eyeMax\":").Append(MobileCi.F(eyeMax))
                .Append(",\"eyeSamples\":").Append(EyeSeries.Count)
                .Append(",\"blinkDetected\":").Append(eyeMin < 0.3f ? "true" : "false")
                .Append(",\"breathMin\":").Append(MobileCi.F(breathMin))
                .Append(",\"breathMax\":").Append(MobileCi.F(breathMax))
                .Append(",\"bodyZRange\":").Append(MobileCi.F(bodyZRange))
                .Append(",\"breathDelta\":").Append(MobileCi.F(breathMax - breathMin))
                .Append(",\"angleZDelta\":").Append(MobileCi.F(angleMax - angleMin));
            sb.Append("},\n");

            sb.Append("  \"step2\": {");
            sb.Append("\"mode\":").Append(Quote(Mode))
                .Append(",\"sayReturned\":").Append(MobileCi.F(SayReturned))
                .Append(",\"talkMax\":").Append(MobileCi.F(talkMax))
                .Append(",\"talkMin\":").Append(MobileCi.F(talkMin))
                .Append(",\"silentMax\":").Append(MobileCi.F(silentMax))
                .Append(",\"talkSamples\":").Append(talkSamples)
                .Append(",\"silentSamples\":").Append(silentSamples)
                .Append(",\"silentAbove005\":").Append(silentAboveThreshold)
                .Append(",\"petState\":").Append(Quote(Pet != null ? Pet.State.ToString() : "none"))
                .Append("},\n");

            sb.Append("  \"portrait\": {");
            sb.Append("\"pokes\":").Append(JsonArray(PortraitPokes))
                .Append(",\"pokeCount\":").Append(PortraitPokes.Count)
                .Append(",\"uiScaleMode\":").Append(Quote(Scaler != null ? Scaler.uiScaleMode.ToString() : "none"))
                .Append(",\"referenceResolution\":").Append(Quote(Scaler != null
                    ? MobileCi.F(Scaler.referenceResolution.x) + "x" + MobileCi.F(Scaler.referenceResolution.y)
                    : "?"))
                .Append(",\"matchWidthOrHeight\":").Append(Quote(Scaler != null ? MobileCi.F(Scaler.matchWidthOrHeight) : "?"))
                .Append(",\"bubbleText\":").Append(Quote(Bubble != null ? Bubble.CurrentText : ""))
                .Append(",\"screen\":").Append(Quote(Screen.width + "x" + Screen.height))
                .Append(",\"settingsOpen\":").Append(PortraitSettingsOpenState ? "true" : "false")
                .Append(",\"settingsClosed\":").Append(PortraitSettingsClosedState ? "true" : "false")
                .Append(",\"settingsRows\":").Append(PortraitSettingsRows)
                .Append(",\"bubbleToggled\":").Append(PortraitBubbleToggled ? "true" : "false")
                .Append(",\"bubbleRestored\":").Append(PortraitBubbleRestored ? "true" : "false")
                .Append(",\"storyButton\":").Append(Quote(PortraitStoryButtonLayout))
                .Append(",\"idleMouthMax\":").Append(MobileCi.F(idleMouthMax))
                .Append(",\"idleMouthSamples\":").Append(idleMouthSamples)
                .Append(",\"idleMouthAbove005\":").Append(idleMouthAbove)
                .Append(",\"bubbleHidden\":").Append(JsonBool(PortraitBubbleHidden))
                .Append(",\"selectedGroup\":").Append(Quote(PortraitSelectedGroup))
                .Append(",\"zoomInfo\":").Append(Quote(PortraitZoomInfo))
                .Append(",\"helpOpened\":").Append(JsonBool(PortraitHelpOpened))
                .Append(",\"helpClosed\":").Append(JsonBool(PortraitHelpClosed))
                .Append(",\"actions\":").Append(Quote(PortraitActionInfo))
                .Append(",\"actionCancel\":").Append(Quote(PortraitActionCancel))
                .Append(",\"expressionCount\":").Append(Quote(ExprInfo))
                .Append(",\"key7Before\":").Append(MobileCi.F(ExprBefore))
                .Append(",\"key7After\":").Append(MobileCi.F(ExprAfter))
                .Append(",\"slider\":").Append(Quote(PortraitSliderInfo))
                .Append(",\"zones\":").Append(JsonArray(PortraitZoneTable))
                .Append(",\"idleActionCount\":").Append(IdleActions != null ? IdleActions.PlayCount : 0)
                .Append(",\"idleActionLast\":").Append(Quote(IdleActions != null ? IdleActions.LastAction : ""))
                .Append("},\n");

            sb.Append("  \"story\": {");
            sb.Append("\"ending\":").Append(Quote(StoryEndingTitle))
                .Append(",\"score\":").Append(StoryEndingScore)
                .Append(",\"reachedEnding\":").Append(StoryReachedEnding ? "true" : "false")
                .Append(",\"steps\":").Append(JsonArray(StorySteps))
                .Append(",\"layout\":").Append(JsonArray(StoryLayout))
                .Append(",\"dialogText\":").Append(Quote(Story != null ? Story.DialogText : string.Empty))
                .Append("},\n");

            sb.Append("  \"flow\": {");
            sb.Append("\"steps\":").Append(JsonArray(FlowLog))
                .Append(",\"sceneAtEnd\":").Append(Quote(SceneManager.GetActiveScene().name))
                .Append(",\"buildScenes\":").Append(EditorBuildSettings.scenes.Length)
                .Append("},\n");

            sb.Append("  \"shots\": [\n");
            for (var i = 0; i < Shots.Count; i++)
            {
                var s = Shots[i];
                sb.Append("    {").Append("\"file\":").Append(Quote(s.File))
                    .Append(",\"t\":").Append(MobileCi.F(s.Time))
                    .Append(",\"bytes\":").Append(s.Bytes)
                    .Append(",\"nonBg\":").Append(s.NonBackground)
                    .Append(",\"bg\":").Append(Quote(s.Background))
                    .Append(",\"whiteRatio\":").Append(MobileCi.F(s.WhiteRatio))
                    .Append(",\"colorRatio\":").Append(MobileCi.F(s.ColorRatio))
                    .Append(",\"meanLum\":").Append(MobileCi.F(s.MeanLum))
                    .Append(",\"meanSat\":").Append(MobileCi.F(s.MeanSat))
                    .Append(",\"eyeL\":").Append(MobileCi.F(s.EyeL))
                    .Append(",\"eyeR\":").Append(MobileCi.F(s.EyeR))
                    .Append(",\"breath\":").Append(MobileCi.F(s.Breath))
                    .Append(",\"angleZ\":").Append(MobileCi.F(s.AngleZ))
                    .Append("}").Append(i < Shots.Count - 1 ? ",\n" : "\n");
            }

            sb.Append("  ],\n");
            sb.Append("  \"errors\": ").Append(JsonArray(Errors)).Append(",\n");
            sb.Append("  \"warnings\": ").Append(JsonArray(Warnings)).Append("\n");
            sb.Append("}\n");

            Directory.CreateDirectory(MobileCi.CiOutDir);
            var jsonPath = Path.Combine(MobileCi.CiOutDir, "play-verify.json");
            File.WriteAllText(jsonPath, sb.ToString(), new UTF8Encoding(false));

            Debug.Log("CI_RESULT json=" + jsonPath
                + " mode=" + Mode
                + " shots=" + Shots.Count
                + " blink=" + (eyeMin < 0.3f)
                + " breathDelta=" + MobileCi.F(breathMax - breathMin)
                + " step2TalkMax=" + MobileCi.F(talkMax)
                + " step2TalkMin=" + MobileCi.F(talkMin)
                + " step2SilentMax=" + MobileCi.F(silentMax)
                + " storyEnding=" + StoryEndingTitle
                + " storyScore=" + StoryEndingScore
                + " flow=" + string.Join(";", FlowLog.ToArray())
                + " settingsRows=" + PortraitSettingsRows
                + " settingsOpen=" + PortraitSettingsOpenState
                + " idleMouthMax=" + MobileCi.F(idleMouthMax)
                + " idleActions=" + (IdleActions != null ? IdleActions.PlayCount : 0)
                + " storyLayout=" + (StoryLayout.Count > 0 ? StoryLayout[0] : "none")
                + " errors=" + Errors.Count
                + " warnings=" + Warnings.Count);

            Started = false;
            EditorApplication.isPlaying = false;
            ExitCountdown = 0;
        }

        private static string JsonArray(List<string> items)
        {
            var sb = new StringBuilder();
            sb.Append("[");
            for (var i = 0; i < items.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append(", ");
                }

                sb.Append(Quote(items[i]));
            }

            sb.Append("]");
            return sb.ToString();
        }

        private static string JsonBool(bool value)
        {
            return value ? "true" : "false";
        }

        private static string Quote(string value)
        {
            if (value == null)
            {
                return "\"\"";
            }

            var sb = new StringBuilder("\"");
            foreach (var c in value)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default: sb.Append(c); break;
                }
            }

            return sb.Append('"').ToString();
        }

        private static float Min(List<float> values)
        {
            if (values.Count == 0)
            {
                return -1f;
            }

            var min = float.MaxValue;
            foreach (var v in values)
            {
                if (v < min)
                {
                    min = v;
                }
            }

            return min;
        }

        private static float Max(List<float> values)
        {
            if (values.Count == 0)
            {
                return -1f;
            }

            var max = float.MinValue;
            foreach (var v in values)
            {
                if (v > max)
                {
                    max = v;
                }
            }

            return max;
        }

        private static void OnLog(string condition, string stackTrace, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception)
            {
                if (Errors.Count < 50)
                {
                    Errors.Add(type + ": " + condition);
                }
            }
            else if (type == LogType.Warning && Warnings.Count < 50)
            {
                Warnings.Add(condition);
            }
        }

        private struct ZoneProbe
        {
            public readonly float U;
            public readonly float V;
            public readonly PetZone Expected;

            public ZoneProbe(float u, float v, PetZone expected)
            {
                U = u;
                V = v;
                Expected = expected;
            }
        }

        private sealed class Shot
        {
            public string File;
            public float Time;
            public int Bytes;
            public int NonBackground;
            public int TotalPixels;
            public string Background;
            public float WhiteRatio;
            public float ColorRatio;
            public float MeanLum;
            public float MeanSat;
            public float EyeL;
            public float EyeR;
            public float Breath;
            public float AngleZ;
        }
    }
}
