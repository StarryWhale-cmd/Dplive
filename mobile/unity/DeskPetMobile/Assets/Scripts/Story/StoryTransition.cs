using System;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace DeskPet.Story
{
    /// <summary>
    /// 跨场景黑幕转场：转场/转屏期间只显示纯黑幕（文字隐藏），等目标场景激活且实际宽高比
    /// 稳定到目标方向后，再显示居中「加载中......」并保持一段时间后淡出销毁。
    /// </summary>
    public sealed class StoryTransition : MonoBehaviour
    {
        public const string LoadingText = "加载中......";
        public const int SortingOrder = 30000;
        public const int FontSize = 38;
        public const int MinFramesBeforeLoad = 2;
        public const int OrientationStableFrames = 2;
        public const float PreShowDuration = 0.12f;
        public const float AspectTimeout = 1.2f;
        public const float TotalTimeout = 4.0f;
        public const float LoadingHoldDuration = 0.30f;
        public const float FadeDuration = 0.22f;
        public static readonly Color BackdropColor = new Color(14f / 255f, 20f / 255f, 28f / 255f, 1f);
        public static readonly Color TextColor = new Color(0xE6 / 255f, 0xEA / 255f, 0xF2 / 255f, 1f);

        private static readonly string[] FontNames =
        {
            "Microsoft YaHei UI", "Microsoft YaHei", "SimHei",
            "Noto Sans CJK SC", "Noto Sans SC", "Noto Sans CJK",
            "Droid Sans Fallback", "sans-serif"
        };

        private static StoryTransition _instance;
        private static Font _sharedFont;
        private static readonly System.Diagnostics.Stopwatch Clock =
            System.Diagnostics.Stopwatch.StartNew();

        private static float RuntimeNow()
        {
#if UNITY_EDITOR
            if (!Application.isPlaying) return Time.unscaledTime;
#endif
            return (float)Clock.Elapsed.TotalSeconds;
        }

        private enum Phase
        {
            Idle,
            Covered,
            WaitingScreen,
            ShowingText,
            Fading
        }

        private Phase _phase;
        private string _sceneName;
        private bool _landscape;
        private int _shownFrame;
        private float _shownAt;
        private float _loadStartedAt;
        private float _loadedAt;
        private bool _waitingClockStarted;
        private float _textShownAt;
        private float _fadeStartedAt;
        private int _readyStreak;
        private bool _aspectTimeoutLogged;
        private bool _loadSucceeded;
        private CanvasGroup _canvasGroup;
        private Image _backdrop;
        private GameObject _labelObject;

        public static StoryTransition Current
        {
            get { return _instance; }
        }

        public static bool TryGetTargetLandscape(out bool landscape)
        {
            if (_instance == null)
            {
                landscape = false;
                return false;
            }
            landscape = _instance._landscape;
            return true;
        }

        public static bool TryStart(string sceneName, bool landscape)
        {
            if (_instance != null)
            {
                Debug.Log("CI_STORY_TRANSITION busy scene=" + sceneName
                    + " landscape=" + (landscape ? 1 : 0));
                return false;
            }

            if (!CanLoadScene(sceneName))
            {
                Debug.LogError("CI_STORY_TRANSITION invalid scene=" + sceneName);
                return false;
            }

            var go = new GameObject("StoryTransition");
            if (Application.isPlaying)
            {
                DontDestroyOnLoad(go);
            }

            var transition = go.AddComponent<StoryTransition>();
            try
            {
                transition.Initialize(sceneName, landscape);
            }
            catch
            {
                if (Application.isPlaying)
                {
                    Destroy(go);
                }
                else
                {
                    DestroyImmediate(go);
                }

                throw;
            }

            _instance = transition;
            return true;
        }

        private void Initialize(string sceneName, bool landscape)
        {
            _sceneName = sceneName;
            _landscape = landscape;
            _shownAt = RuntimeNow();
            _shownFrame = Time.frameCount;
            _phase = Phase.Covered;
            _loadedAt = 0f;
            _waitingClockStarted = false;
            BuildOverlay();
            Debug.Log("CI_STORY_TRANSITION show scene=" + sceneName
                + " landscape=" + (landscape ? 1 : 0)
                + " font=" + (_sharedFont != null ? _sharedFont.name : "null"));
        }

        private void BuildOverlay()
        {
            var canvasGo = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler),
                typeof(GraphicRaycaster), typeof(CanvasGroup));
            canvasGo.transform.SetParent(transform, false);
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = SortingOrder;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1080f, 1920f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            scaler.referencePixelsPerUnit = 100f;

            _canvasGroup = canvasGo.GetComponent<CanvasGroup>();
            _canvasGroup.alpha = 1f;
            _canvasGroup.blocksRaycasts = true;
            _canvasGroup.interactable = true;

            var backdropGo = new GameObject("Backdrop", typeof(RectTransform), typeof(Image));
            backdropGo.transform.SetParent(canvasGo.transform, false);
            var backdropRect = (RectTransform)backdropGo.transform;
            backdropRect.anchorMin = Vector2.zero;
            backdropRect.anchorMax = Vector2.one;
            backdropRect.offsetMin = Vector2.zero;
            backdropRect.offsetMax = Vector2.zero;
            var backdrop = backdropGo.GetComponent<Image>();
            backdrop.color = BackdropColor;
            backdrop.raycastTarget = true;
            _backdrop = backdrop;

            var labelGo = new GameObject("LoadingText", typeof(RectTransform), typeof(Text));
            labelGo.transform.SetParent(canvasGo.transform, false);
            var labelRect = (RectTransform)labelGo.transform;
            labelRect.anchorMin = new Vector2(0.5f, 0.5f);
            labelRect.anchorMax = new Vector2(0.5f, 0.5f);
            labelRect.pivot = new Vector2(0.5f, 0.5f);
            labelRect.anchoredPosition = Vector2.zero;
            labelRect.sizeDelta = new Vector2(960f, 200f);
            var label = labelGo.GetComponent<Text>();
            label.font = ResolveFont();
            label.fontSize = FontSize;
            label.color = TextColor;
            label.alignment = TextAnchor.MiddleCenter;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.raycastTarget = false;
            label.supportRichText = false;
            label.text = LoadingText;
            labelGo.SetActive(false);
            _labelObject = labelGo;
        }

        private static Font ResolveFont()
        {
            if (_sharedFont != null)
            {
                return _sharedFont;
            }

            Font font = null;
            try
            {
                font = Font.CreateDynamicFontFromOSFont(FontNames, FontSize);
            }
            catch (Exception e)
            {
                Debug.LogWarning("CI_STORY_TRANSITION 创建中文字体失败: " + e.Message);
            }

            if (font == null)
            {
                font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            }

            _sharedFont = font;
            return font;
        }

        private void Update()
        {
            if (_phase == Phase.Idle)
            {
                return;
            }

            Step(RuntimeNow(), Time.frameCount);
        }

        private void Step(float now, int frame)
        {
            if (_phase == Phase.Idle)
            {
                return;
            }

            if (_phase == Phase.WaitingScreen && !_waitingClockStarted)
            {
                _waitingClockStarted = true;
                _loadedAt = now;
                Debug.Log("CI_STORY_TRANSITION loaded scene=" + _sceneName
                    + " loadMs=" + ((now - _loadStartedAt) * 1000f).ToString("F0"));
            }

            var budgetStartedAt = _phase == Phase.Covered || _loadedAt <= 0f ? _shownAt : _loadedAt;
            var hardFadeStartAt = budgetStartedAt + TotalTimeout - FadeDuration;
            if (_phase != Phase.Fading && now >= hardFadeStartAt)
            {
                Debug.LogWarning("CI_STORY_TRANSITION hard-timeout scene=" + _sceneName
                    + " phase=" + _phase
                    + " elapsed=" + (now - budgetStartedAt).ToString("F2")
                    + " sinceShow=" + (now - _shownAt).ToString("F2"));
                _phase = Phase.Fading;
                _fadeStartedAt = hardFadeStartAt;
                NotifyModeGuardAbort();
            }

            if (_phase == Phase.Fading && now >= budgetStartedAt + TotalTimeout)
            {
                _fadeStartedAt = Mathf.Min(_fadeStartedAt, hardFadeStartAt);
            }

            if (_phase == Phase.Covered)
            {
                // 等幕布渲染并真正呈现至少一帧，避免系统旋转快照仍抓到旧场景。
                if (frame - _shownFrame < MinFramesBeforeLoad
                    || now - _shownAt < PreShowDuration)
                {
                    return;
                }

                _loadStartedAt = now;
                Debug.Log("CI_STORY_TRANSITION load scene=" + _sceneName
                    + " landscape=" + (_landscape ? 1 : 0));
                try
                {
                    LoadTargetScene();
                }
                catch (Exception e)
                {
                    Debug.LogError("CI_STORY_TRANSITION load failed scene=" + _sceneName
                        + " error=" + e.GetType().Name + ": " + e.Message);
                    _loadSucceeded = false;
                    BeginAbortFade(now);
                    return;
                }

                _loadSucceeded = true;
                if (!_landscape)
                {
                    // 已切回竖屏（退出剧情）：立即恢复进入剧情前保存的自动模式/待机开关
                    PetModeGuard.Exit(PetModeGuardKind.Story);
                }

                try
                {
                    ApplyTargetOrientation();
                }
                catch (Exception e)
                {
                    Debug.LogError("CI_STORY_TRANSITION orientation failed scene=" + _sceneName
                        + " error=" + e.GetType().Name + ": " + e.Message);
                    BeginAbortFade(now);
                    return;
                }

                _phase = Phase.WaitingScreen;
                // 场景同步加载后，新场景的 Start/模型贴图加载会阻塞到下一帧才返回；
                // 加载完成计时必须从下一次 Step 开始，不能沿用加载前或加载调用返回瞬间的时间。
                return;
            }

            if (_phase == Phase.WaitingScreen)
            {
                var sceneActive = IsTargetSceneActive();
                var orientationReady = IsOrientationReady();
                var aspectTimeout = now - _loadedAt >= AspectTimeout;
                if (sceneActive && orientationReady)
                {
                    _readyStreak++;
                    if (_readyStreak >= OrientationStableFrames)
                    {
                        RevealLoadingText(now, sceneActive, orientationReady, true, aspectTimeout);
                    }
                }
                else
                {
                    _readyStreak = 0;
                    if (aspectTimeout)
                    {
                        if (!_aspectTimeoutLogged)
                        {
                            _aspectTimeoutLogged = true;
                            Debug.Log("CI_STORY_TRANSITION aspect-timeout scene=" + _sceneName
                                + " active=" + sceneActive
                                + " aspect=" + orientationReady
                                + " textHidden=True fade=True");
                        }

                        BeginAbortFade(now);
                    }
                }
            }

            if (_phase == Phase.ShowingText && now - _textShownAt >= LoadingHoldDuration)
            {
                _phase = Phase.Fading;
                _fadeStartedAt = _textShownAt + LoadingHoldDuration;
            }

            if (_phase == Phase.Fading)
            {
                var t = Mathf.Clamp01((now - _fadeStartedAt) / FadeDuration);
                if (_canvasGroup != null)
                {
                    _canvasGroup.alpha = 1f - t;
                }

                if (t >= 1f)
                {
                    Finish();
                }
            }
        }

        private void LoadTargetScene()
        {
#if UNITY_EDITOR
            if (_loadSceneForTest != null)
            {
                _loadSceneForTest(_sceneName);
                return;
            }
#endif
            SceneManager.LoadScene(_sceneName);
        }

        private void ApplyTargetOrientation()
        {
#if UNITY_EDITOR
            if (_applyOrientationForTest != null)
            {
                _applyOrientationForTest(_landscape);
                return;
            }
#endif
            StoryFlow.ApplyOrientation(_landscape);
        }

        private void BeginAbortFade(float now)
        {
            _phase = Phase.Fading;
            _fadeStartedAt = now;
            if (_labelObject != null)
            {
                _labelObject.SetActive(false);
            }

            NotifyModeGuardAbort();
        }

        /// <summary>
        /// 转场失败/取消时按实际结果恢复剧情模式守卫：
        /// 进入剧情失败且目标场景未激活 → 恢复；退出剧情加载成功 → 恢复；仍在剧情/仍竖屏则对应保留。
        /// </summary>
        private void NotifyModeGuardAbort()
        {
            if (_landscape)
            {
                if (!IsTargetSceneActive())
                {
                    PetModeGuard.Exit(PetModeGuardKind.Story);
                }
            }
            else if (_loadSucceeded)
            {
                PetModeGuard.Exit(PetModeGuardKind.Story);
            }
        }

        private void RevealLoadingText(float now, bool sceneActive, bool orientationReady,
            bool stable, bool timeout)
        {
            Debug.Log("CI_STORY_TRANSITION ready scene=" + _sceneName
                + " active=" + sceneActive
                + " aspect=" + orientationReady
                + " stable=" + stable
                + " timeout=" + timeout);
            _textShownAt = now;
            if (_labelObject != null)
            {
                _labelObject.SetActive(true);
            }

            _phase = Phase.ShowingText;
            Debug.Log("CI_STORY_TRANSITION text scene=" + _sceneName
                + " visible=True"
                + " sinceShow=" + (now - _shownAt).ToString("F2")
                + " sinceLoad=" + (now - _loadedAt).ToString("F2")
                + " hold=" + LoadingHoldDuration.ToString("F2"));
        }

        private bool IsTargetSceneActive()
        {
#if UNITY_EDITOR
            if (_sceneActiveForTest != null)
            {
                return _sceneActiveForTest(_sceneName);
            }
#endif
            return SceneManager.GetActiveScene().name == _sceneName;
        }

        private bool IsOrientationReady()
        {
#if UNITY_EDITOR
            if (_screenLandscapeForTest != null)
            {
                return _screenLandscapeForTest() == _landscape;
            }
#endif
            if (Screen.width == Screen.height)
            {
                return false;
            }

            return _landscape ? Screen.width > Screen.height : Screen.height > Screen.width;
        }

        /// <summary>取消转场：按当前所在场景恢复守卫并立即结束（返回键/外部取消用）。</summary>
        public void Cancel()
        {
            if (_phase == Phase.Idle)
            {
                return;
            }

            Debug.Log("CI_STORY_TRANSITION cancel scene=" + _sceneName
                + " landscape=" + (_landscape ? 1 : 0));
            NotifyModeGuardAbort();
            Finish();
        }

        private void Finish()
        {
            _phase = Phase.Idle;
            NotifyModeGuardAbort();
            ReleaseInput();
            Debug.Log("CI_STORY_TRANSITION finish scene=" + _sceneName
                + " sinceShow=" + (RuntimeNow() - _shownAt).ToString("F2"));
            Debug.Log("CI_STORY_TRANSITION done");
            if (_instance == this)
            {
                _instance = null;
            }

            if (Application.isPlaying)
            {
                Destroy(gameObject);
            }
            else
            {
                DestroyImmediate(gameObject);
            }
        }

        private void ReleaseInput()
        {
            if (_canvasGroup != null)
            {
                _canvasGroup.blocksRaycasts = false;
                _canvasGroup.interactable = false;
            }

            if (_backdrop != null)
            {
                _backdrop.raycastTarget = false;
            }
        }

        private void OnDestroy()
        {
            NotifyModeGuardAbort();
            ReleaseInput();
            if (_instance == this)
            {
                _instance = null;
            }
        }

        private static bool CanLoadScene(string sceneName)
        {
#if UNITY_EDITOR
            if (_canLoadSceneForTest != null)
            {
                return _canLoadSceneForTest(sceneName);
            }
#endif
            return !string.IsNullOrEmpty(sceneName) && Application.CanStreamedLevelBeLoaded(sceneName);
        }

#if UNITY_EDITOR
        private static Action<string> _loadSceneForTest;
        private static Action<bool> _applyOrientationForTest;
        private static Func<string, bool> _sceneActiveForTest;
        private static Func<bool> _screenLandscapeForTest;
        private static Func<string, bool> _canLoadSceneForTest;

        public static void SetHooksForTest(Action<string> loadScene, Action<bool> applyOrientation,
            Func<string, bool> sceneActive, Func<bool> screenLandscape,
            Func<string, bool> canLoadScene = null)
        {
            _loadSceneForTest = loadScene;
            _applyOrientationForTest = applyOrientation;
            _sceneActiveForTest = sceneActive;
            _screenLandscapeForTest = screenLandscape;
            _canLoadSceneForTest = canLoadScene;
        }

        public static void ClearHooksForTest()
        {
            _loadSceneForTest = null;
            _applyOrientationForTest = null;
            _sceneActiveForTest = null;
            _screenLandscapeForTest = null;
            _canLoadSceneForTest = null;
        }

        public void StepForTest(float unscaledTime, int frame)
        {
            Step(unscaledTime, frame);
        }
#endif
    }
}
