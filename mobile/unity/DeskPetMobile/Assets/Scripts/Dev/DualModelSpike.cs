#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DeskPet.Story;
using DeskPet.UI;
using Live2D.Cubism.Core;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Debug = UnityEngine.Debug;

namespace DeskPet.Dev
{
    /// <summary>双模型布局的纯几何计算（可单测）：A 左/B 右，各占独立槽位，完整落在顶栏与对话框之间。</summary>
    public static class DualModelLayout
    {
        public const float AFraction = 0.27f;
        public const float BFraction = 0.73f;
        public const float SlotWidthFraction = 0.42f;
        public const float BottomMargin = 0.015f;
        public const float TopMargin = 0.02f;

        public static Rect SlotRect(float centerFraction, float dialogTopFraction, float topBarFraction)
        {
            var half = SlotWidthFraction * 0.5f;
            return Rect.MinMaxRect(
                centerFraction - half,
                dialogTopFraction + BottomMargin,
                centerFraction + half,
                1f - topBarFraction - TopMargin);
        }

        public static float FitScale(float boundsWidth, float boundsHeight, float slotWidth, float slotHeight)
        {
            if (boundsWidth <= 0.00001f || boundsHeight <= 0.00001f) return 0f;
            return Mathf.Min(slotWidth / boundsWidth, slotHeight / boundsHeight);
        }

        public static bool RectInside(Rect inner, Rect outer, float tolerance)
        {
            return inner.xMin >= outer.xMin - tolerance
                && inner.xMax <= outer.xMax + tolerance
                && inner.yMin >= outer.yMin - tolerance
                && inner.yMax <= outer.yMax + tolerance;
        }

        public static bool Evaluate(Rect slotA, Rect slotB, Rect vpA, Rect vpB, float tolerance)
        {
            var insideA = RectInside(vpA, slotA, tolerance);
            var insideB = RectInside(vpB, slotB, tolerance);
            var noOverlap = vpA.xMax <= vpB.xMin + 0.005f;
            var onScreen = vpA.xMin >= -0.001f && vpA.xMax <= 1.001f
                && vpA.yMin >= -0.001f && vpA.yMax <= 1.001f
                && vpB.xMin >= -0.001f && vpB.xMax <= 1.001f
                && vpB.yMin >= -0.001f && vpB.yMax <= 1.001f;
            return insideA && insideB && noOverlap && onScreen;
        }
    }

    /// <summary>
    /// D-2 P0 spike 开发入口：仅 DEVELOPMENT_BUILD（Dev 场景）运行，不进入 Release 正常路径。
    /// 进入剧情后才可按按钮/命令文件懒加载 B；退出/关闭释放；加载/切换串行去重；失败回退单 A。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("DeskPet/Dev/Dual Model Spike")]
    public sealed class DualModelSpike : MonoBehaviour
    {
        private const string CmdFile = "probe_d2_spike_cmd";
        private const string StatusFile = "d2-spike-status.txt";
        private const string SelfCheckFile = "d2-spike-selfcheck.txt";

        private ModelHost _aHost;
        private StoryView _storyView;
        private SecondModelHost _bHost;
        private Camera _cam;

        private bool _dualActive;
        private bool _layoutPending;
        private bool _layoutWaitLogged;
        private Vector3 _aBaseScale = Vector3.one;
        private Vector3 _bBaseScale = Vector3.one;
        private int _lastScreenW;
        private int _lastScreenH;

        private float _nextPollAt;
        private float _hbNext;
        private float _hbLast;
        private int _hbFrames;
        private int _exprIndex;
        private bool _selfCheckRunning;
        private bool _bGazeTowardA = true;
        private GameObject _uiRoot;
        private Text _statusText;
        private Text _detailText;

#if DEVELOPMENT_BUILD
        private sealed class AutoStoryRunner : MonoBehaviour
        {
            private IEnumerator Start()
            {
                yield return new WaitForSecondsRealtime(8f);
                var sceneName = SceneManager.GetActiveScene().name;
                if (sceneName == StoryFlow.StorySceneName || sceneName == StoryFlow.ReleaseStorySceneName)
                {
                    yield break;
                }

                var marker = Path.Combine(Application.persistentDataPath, "probe_d2_autostory");
                if (!File.Exists(marker)) yield break;
                try
                {
                    File.Delete(marker);
                }
                catch (Exception)
                {
                    // 标记清理失败不影响进入剧情
                }

                Debug.Log("CI_D2_AUTOSTORY start scene=" + sceneName);
                StoryFlow.EnterStory("evening", "builtin");
            }
        }

        private sealed class SceneHook : MonoBehaviour
        {
            private void Awake()
            {
                DontDestroyOnLoad(gameObject);
                SceneManager.sceneLoaded += OnSceneLoaded;
                TryAttach(SceneManager.GetActiveScene());
            }

            private void OnDestroy()
            {
                SceneManager.sceneLoaded -= OnSceneLoaded;
            }

            private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
            {
                TryAttach(scene);
            }

            private static void TryAttach(Scene scene)
            {
                if (scene.name != StoryFlow.ReleaseStorySceneName && scene.name != StoryFlow.StorySceneName)
                {
                    return;
                }

                if (FindObjectOfType<DualModelSpike>() != null) return;
                var roots = scene.GetRootGameObjects();
                for (var i = 0; i < roots.Length; i++)
                {
                    if (roots[i] != null && roots[i].name == "StoryRoot")
                    {
                        roots[i].AddComponent<DualModelSpike>();
                        Debug.Log("CI_D2_SPIKE attached scene=" + scene.name);
                        return;
                    }
                }
            }
        }

        /// <summary>Development 包挂到横屏剧情场景（Release 场景不序列化该组件，正式 Release 不含本类）。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void InstallSceneHook()
        {
            if (FindObjectOfType<SceneHook>() != null) return;
            var go = new GameObject("D2SceneHook");
            go.AddComponent<SceneHook>();
        }

        /// <summary>真机自动化入口：仅在 Dev 包且 persistentDataPath/probe_d2_autostory 存在时，等主界面稳定后自动进入剧情。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoStoryProbe()
        {
            var sceneName = SceneManager.GetActiveScene().name;
            if (sceneName == StoryFlow.StorySceneName || sceneName == StoryFlow.ReleaseStorySceneName)
            {
                return;
            }

            if (!File.Exists(Path.Combine(Application.persistentDataPath, "probe_d2_autostory"))) return;
            var go = new GameObject("D2AutoStoryProbe");
            DontDestroyOnLoad(go);
            go.AddComponent<AutoStoryRunner>();
        }
#endif

        private void Start()
        {
            _aHost = FindObjectOfType<ModelHost>();
            _storyView = FindObjectOfType<StoryView>();
            _cam = Camera.main;
            var hostGo = new GameObject("SecondModelHostRoot");
            hostGo.transform.SetParent(transform, false);
            _bHost = hostGo.AddComponent<SecondModelHost>();
            BuildUi();
            Debug.Log("CI_D2_SPIKE ready a=" + (_aHost != null) + " story=" + (_storyView != null)
                + " bLoaded=False screen=" + Screen.width + "x" + Screen.height
                + " devOnly=True");
            RefreshStatus("D-2 spike · 单 A");
        }

        private void OnDestroy()
        {
            if (_bHost != null)
            {
                _bHost.Release("destroy");
            }

            _dualActive = false;
        }

        private void Update()
        {
            PollCommandFile();
            UpdateHeartbeat();
            if (_dualActive)
            {
                if (Screen.width != _lastScreenW || Screen.height != _lastScreenH)
                {
                    _layoutPending = true;
                }

                if (_layoutPending && _cam != null)
                {
                    ApplyDualLayout();
                }
            }
        }

        // ------------------------------------------------------------------ 入口/生命周期

        private void ToggleDual()
        {
            if (_dualActive)
            {
                DisableDual("ui-toggle-off");
            }
            else
            {
                EnableDual(string.Empty, "ui-toggle-on");
            }
        }

        private void EnableDual(string requestedId, string reason)
        {
            if (_aHost == null || _storyView == null || _bHost == null)
            {
                Debug.LogWarning("CI_D2_SKIP reason=missingHosts");
                return;
            }

            if (_aHost.CurrentModel == null || _storyView.StageModelRoot == null || !_storyView.IsStageReady)
            {
                Debug.Log("CI_D2_SKIP reason=stageNotReady");
                RefreshStatus("等待 A 模型就绪…");
                return;
            }

            if (_bHost.IsLoading)
            {
                Debug.Log("CI_D2_SKIP reason=busy");
                return;
            }

            var currentA = _aHost.CurrentId ?? string.Empty;
            var id = requestedId;
            if (string.IsNullOrEmpty(id))
            {
                if (_bHost.IsLoaded && _bHost.CurrentId != currentA)
                {
                    id = _bHost.CurrentId;
                }
                else
                {
                    id = _bHost.PickModelId(currentA, _bHost.CurrentId);
                }
            }

            if (string.IsNullOrEmpty(id))
            {
                Debug.LogWarning("CI_D2_B_FAIL reason=noSecondModel a=" + currentA);
                RefreshStatus("无可用第二模型（需至少导入 2 个外部模型）");
                return;
            }

            if (_dualActive && _bHost.IsLoaded && _bHost.CurrentId == id)
            {
                Debug.Log("CI_D2_B_SKIP reason=alreadyDual id=" + id);
                return;
            }

            string error;
            var ok = _bHost.SwitchTo(id, out error);
            if (!ok)
            {
                if (!_dualActive)
                {
                    RefreshStatus("B 加载失败，回退单 A：" + error);
                }
                else if (_bHost.IsLoaded)
                {
                    RefreshStatus("B 切换失败，保持：" + _bHost.CurrentId + "（" + error + "）");
                }

                Debug.LogWarning("CI_D2_B_FAIL reason=fallbackSingleA id=" + id + " error=" + error);
                return;
            }

            _bBaseScale = _bHost.ModelRoot != null ? _bHost.ModelRoot.localScale : Vector3.one;
            if (!_dualActive)
            {
                _aBaseScale = _storyView.StageModelRoot.localScale;
                _storyView.SetDualStageOverride(true);
                _dualActive = true;
                _bGazeTowardA = true;
                _hbFrames = 0;
                _hbLast = Time.unscaledTime;
                _hbNext = Time.unscaledTime + 5f;
                Debug.Log("CI_D2_ON reason=" + reason + " a=" + currentA
                    + " b=" + _bHost.CurrentId + " budget=" + _bHost.TextureBudget
                    + " screen=" + Screen.width + "x" + Screen.height);
            }
            else
            {
                Debug.Log("CI_D2_SWITCHED reason=" + reason + " a=" + currentA
                    + " b=" + _bHost.CurrentId + " budget=" + _bHost.TextureBudget);
            }

            _bHost.SetGaze(new Vector2(-0.6f, 0f));
            _layoutPending = true;
            _layoutWaitLogged = false;
            ApplyDualLayout();
            RefreshStatus("A+B · A=" + ShortId(currentA) + " · B=" + ShortId(_bHost.CurrentId));
        }

        private void DisableDual(string reason)
        {
            if (!_dualActive && (_bHost == null || !_bHost.IsLoaded))
            {
                Debug.Log("CI_D2_SKIP reason=notActive");
                return;
            }

            if (_bHost != null)
            {
                _bHost.Release(reason);
            }

            if (_dualActive)
            {
                _dualActive = false;
                _layoutPending = false;
                if (_storyView != null)
                {
                    _storyView.SetDualStageOverride(false);
                }

                Debug.Log("CI_D2_OFF reason=" + reason + " screen=" + Screen.width + "x" + Screen.height);
            }

            RefreshStatus("单 A · B 已释放");
        }

        private void SwitchNextB(string reason)
        {
            if (!_dualActive || _bHost == null || !_bHost.IsLoaded)
            {
                Debug.Log("CI_D2_SKIP reason=notDual");
                return;
            }

            var currentA = _aHost != null ? _aHost.CurrentId ?? string.Empty : string.Empty;
            var next = _bHost.PickModelId(currentA, _bHost.CurrentId);
            if (string.IsNullOrEmpty(next) || next == _bHost.CurrentId)
            {
                Debug.Log("CI_D2_SKIP reason=noOtherModel a=" + currentA + " b=" + _bHost.CurrentId);
                RefreshStatus("没有可切换的其它第二模型");
                return;
            }

            EnableDual(next, reason);
        }

        // ------------------------------------------------------------------ 布局

        private void ApplyDualLayout()
        {
            if (!_dualActive || _storyView == null || _bHost == null) return;
            if (_cam == null) _cam = Camera.main;
            var aRoot = _storyView.StageModelRoot;
            var bRoot = _bHost.ModelRoot;
            if (_cam == null || aRoot == null || bRoot == null || !_storyView.IsStageReady)
            {
                _layoutPending = true;
                return;
            }

            var dialogTop = _storyView.DialogTopFraction;
            var topBar = _storyView.TopBarFraction;
            var slotA = DualModelLayout.SlotRect(DualModelLayout.AFraction, dialogTop, topBar);
            var slotB = DualModelLayout.SlotRect(DualModelLayout.BFraction, dialogTop, topBar);
            var worldA = ViewportToWorldRect(_cam, slotA);
            var worldB = ViewportToWorldRect(_cam, slotB);

            aRoot.localScale = _aBaseScale;
            bRoot.localScale = _bBaseScale;

            Bounds boundsA;
            Bounds boundsB;
            if (!FitRootToRect(aRoot, worldA, out boundsA) || !FitRootToRect(bRoot, worldB, out boundsB))
            {
                _layoutPending = true;
                if (!_layoutWaitLogged)
                {
                    _layoutWaitLogged = true;
                    Debug.Log("CI_D2_LAYOUT_WAIT reason=boundsNotReady");
                }

                return;
            }

            _layoutPending = false;
            _lastScreenW = Screen.width;
            _lastScreenH = Screen.height;
            LogLayoutCheck("auto", slotA, slotB, boundsA, boundsB);
        }

        private static bool FitRootToRect(Transform root, Rect worldRect, out Bounds fitted)
        {
            fitted = new Bounds();
            var bounds = ComputeModelBounds(root);
            if (bounds.size.x <= 0.0001f || bounds.size.y <= 0.0001f) return false;
            var scale = DualModelLayout.FitScale(bounds.size.x, bounds.size.y, worldRect.width, worldRect.height);
            if (scale <= 0f) return false;
            root.localScale = root.localScale * scale;
            var scaled = ComputeModelBounds(root);
            if (scaled.size.x <= 0.0001f || scaled.size.y <= 0.0001f) return false;
            var delta = new Vector3(
                worldRect.center.x - scaled.center.x,
                worldRect.yMin - scaled.min.y,
                0f);
            root.position = root.position + delta;
            fitted = ComputeModelBounds(root);
            return fitted.size.x > 0.0001f && fitted.size.y > 0.0001f;
        }

        private static Rect ViewportToWorldRect(Camera cam, Rect viewportRect)
        {
            var min = cam.ViewportToWorldPoint(new Vector3(viewportRect.xMin, viewportRect.yMin, 0f));
            var max = cam.ViewportToWorldPoint(new Vector3(viewportRect.xMax, viewportRect.yMax, 0f));
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        private static Bounds ComputeModelBounds(Transform root)
        {
            if (root == null) return new Bounds();
            var has = false;
            var bounds = new Bounds();
            var renderers = root.GetComponentsInChildren<MeshRenderer>(true);
            for (var i = 0; i < renderers.Length; i++)
            {
                var renderer = renderers[i];
                if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
                if (renderer.sharedMaterial == null) continue;
                var filter = renderer.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null) continue;
                if (!has)
                {
                    bounds = renderer.bounds;
                    has = true;
                }
                else
                {
                    bounds.Encapsulate(renderer.bounds);
                }
            }

            return bounds;
        }

        private bool BoundsToViewport(Camera cam, Bounds bounds, out Rect rect)
        {
            rect = new Rect();
            if (cam == null || bounds.size.x <= 0.0001f || bounds.size.y <= 0.0001f) return false;
            var z = bounds.center.z;
            var min = cam.WorldToViewportPoint(new Vector3(bounds.min.x, bounds.min.y, z));
            var max = cam.WorldToViewportPoint(new Vector3(bounds.max.x, bounds.max.y, z));
            rect = Rect.MinMaxRect(
                Mathf.Min(min.x, max.x), Mathf.Min(min.y, max.y),
                Mathf.Max(min.x, max.x), Mathf.Max(min.y, max.y));
            return true;
        }

        private void LogLayoutCheck(string reason, Rect slotA, Rect slotB, Bounds boundsA, Bounds boundsB)
        {
            var cam = _cam != null ? _cam : Camera.main;
            if (cam == null) return;
            Rect vpA;
            Rect vpB;
            if (!BoundsToViewport(cam, boundsA, out vpA) || !BoundsToViewport(cam, boundsB, out vpB))
            {
                Debug.LogWarning("CI_D2_LAYOUT reason=" + reason + " ok=False detail=viewportBoundsFailed");
                return;
            }

            var ok = DualModelLayout.Evaluate(slotA, slotB, vpA, vpB, 0.03f);
            Debug.Log("CI_D2_LAYOUT reason=" + reason
                + " screen=" + Screen.width + "x" + Screen.height
                + " slotA=" + FmtRect(slotA) + " slotB=" + FmtRect(slotB)
                + " vpA=" + FmtRect(vpA) + " vpB=" + FmtRect(vpB)
                + " insideA=" + DualModelLayout.RectInside(vpA, slotA, 0.03f)
                + " insideB=" + DualModelLayout.RectInside(vpB, slotB, 0.03f)
                + " noOverlap=" + (vpA.xMax <= vpB.xMin + 0.005f)
                + " ok=" + ok);
        }

        private static string FmtRect(Rect r)
        {
            return "[" + r.xMin.ToString("F3") + "," + r.yMin.ToString("F3") + ","
                + r.xMax.ToString("F3") + "," + r.yMax.ToString("F3") + "]";
        }

        // ------------------------------------------------------------------ B 动作/表情/视线

        private void CycleBExpression(string arg)
        {
            if (!_dualActive || _bHost == null || !_bHost.IsLoaded)
            {
                Debug.Log("CI_D2_SKIP reason=notDual");
                return;
            }

            var names = _bHost.ExpressionNames;
            if (names == null || names.Count == 0)
            {
                Debug.Log("CI_D2_B_EXPR id=" + _bHost.CurrentId + " ok=False reason=noExpressions");
                RefreshStatus("B 无表情数据");
                return;
            }

            string name;
            if (string.IsNullOrEmpty(arg) || arg == "next")
            {
                _exprIndex = (_exprIndex + 1) % names.Count;
                name = names[_exprIndex];
            }
            else if (arg == "none" || arg == "off")
            {
                _bHost.SetExpression(string.Empty);
                RefreshStatus("A+B · B 表情已清除");
                return;
            }
            else
            {
                name = arg;
            }

            var ok = _bHost.SetExpression(name);
            Debug.Log("CI_D2_EXPR_CMD ok=" + ok + " name=" + name
                + " index=" + _exprIndex + " count=" + names.Count);
            RefreshStatus(ok ? "A+B · B 表情=" + name : "B 表情不存在：" + name);
        }

        private void ToggleBGaze()
        {
            if (!_dualActive || _bHost == null || !_bHost.IsLoaded)
            {
                Debug.Log("CI_D2_SKIP reason=notDual");
                return;
            }

            _bGazeTowardA = !_bGazeTowardA;
            var target = _bGazeTowardA ? new Vector2(-0.6f, 0f) : Vector2.zero;
            _bHost.SetGaze(target);
            RefreshStatus(_bGazeTowardA ? "A+B · B 看向 A" : "A+B · B 看向正前");
        }

        private void UpdateHeartbeat()
        {
            if (!_dualActive || _bHost == null || !_bHost.IsLoaded) return;
            _hbFrames++;
            var now = Time.unscaledTime;
            if (now < _hbNext) return;
            var dt = Mathf.Max(0.5f, now - _hbLast);
            var fps = _hbFrames / dt;
            _hbFrames = 0;
            _hbLast = now;
            _hbNext = now + 5f;
            float bBreath;
            float bEyeX;
            float bAngle;
            float bMouth;
            var hasBreath = _bHost.TryGetParam("ParamBreath", out bBreath);
            _bHost.TryGetParam("ParamEyeBallX", out bEyeX);
            _bHost.TryGetParam("ParamAngleX", out bAngle);
            _bHost.TryGetParam("ParamMouthOpenY", out bMouth);
            var aBridge = _aHost != null ? _aHost.GetComponent<ParamBridge>() : null;
            var aAngle = aBridge != null ? aBridge.Get("ParamAngleX", 0f) : 0f;
            Debug.Log("CI_D2_HEARTBEAT t=" + now.ToString("F0")
                + " fps=" + fps.ToString("F1")
                + " a_angle=" + aAngle.ToString("F2")
                + " b_breath=" + (hasBreath ? bBreath.ToString("F3") : "na")
                + " b_eyeX=" + bEyeX.ToString("F2")
                + " b_angle=" + bAngle.ToString("F2")
                + " b_mouth=" + bMouth.ToString("F2")
                + " b_physics=" + (_bHost.PhysicsEnabled ? "1" : "0"));
        }

        // ------------------------------------------------------------------ 自检（真机数值证据）

        private IEnumerator RunSelfCheck()
        {
            if (_selfCheckRunning)
            {
                yield break;
            }

            if (!_dualActive || _bHost == null || !_bHost.IsLoaded)
            {
                Debug.Log("CI_D2_SELFCHECK_RESULT ok=False fails=1 reason=notDual");
                yield break;
            }

            _selfCheckRunning = true;
            var fails = 0;
            var lines = new List<string>();
            Action<string, bool, string> check = (name, pass, detail) =>
            {
                if (!pass) fails++;
                var line = "item=" + name + " ok=" + pass + " " + detail;
                lines.Add(line);
                Debug.Log("CI_D2_SELFCHECK " + line);
            };

            var aModel = _aHost != null ? _aHost.CurrentModel : null;
            var aBridge = _aHost != null ? _aHost.GetComponent<ParamBridge>() : null;
            var aGaze = _aHost != null ? _aHost.GetComponent<PetGaze>() : null;
            var aMouth = _aHost != null ? _aHost.GetComponent<MouthSync>() : null;
            var aExpr = _aHost != null ? _aHost.GetComponent<PetExpressions>() : null;
            var bModel = _bHost.Model;
            var bBridge = _bHost.Bridge;
            var bRoot = _bHost.gameObject;

            check("independent_models",
                aModel != null && bModel != null && !ReferenceEquals(aModel, bModel)
                && !ReferenceEquals(aModel.transform, bModel.transform),
                "a=" + (aModel != null ? aModel.name : "null") + " b=" + (bModel != null ? bModel.name : "null"));
            check("independent_bridge",
                aBridge != null && bBridge != null && !ReferenceEquals(aBridge, bBridge)
                && !ReferenceEquals(aBridge.Model, bBridge.Model),
                "aModelEq=" + (aBridge != null && bBridge != null && ReferenceEquals(aBridge.Model, bBridge.Model)));
            check("independent_mouth",
                aMouth != null && _bHost.Mouth != null && !ReferenceEquals(aMouth, _bHost.Mouth),
                "a=" + (aMouth != null) + " b=" + (_bHost.Mouth != null));
            check("independent_expressions",
                aExpr != null && _bHost.Expressions != null && !ReferenceEquals(aExpr, _bHost.Expressions),
                "a=" + (aExpr != null) + " b=" + (_bHost.Expressions != null));
            check("b_no_poke_rua_idle",
                bRoot.GetComponentInChildren<PetPokeFx>(true) == null
                && bRoot.GetComponentInChildren<PetInteract>(true) == null
                && bRoot.GetComponentInChildren<PetIdleActions>(true) == null
                && bRoot.GetComponentInChildren<PetIdleMotion>(true) == null
                && bRoot.GetComponentInChildren<PetPresetRunner>(true) == null,
                "componentsStripped=True");
            check("b_capabilities",
                _bHost.Bridge != null && _bHost.Mouth != null && _bHost.Expressions != null,
                "blink=" + _bHost.HasBlinkController
                + " physics=" + _bHost.HasPhysicsController + ":" + (_bHost.PhysicsEnabled ? "1" : "0")
                + " expr=" + _bHost.ExpressionCount
                + " budget=" + _bHost.TextureBudget);

            if (aGaze != null) aGaze.ResetTrackingForTest();
            float aEyeBefore = aBridge != null ? aBridge.Get("ParamEyeBallX", 0f) : 0f;
            float aMouthBase = aBridge != null ? aBridge.Get("ParamMouthOpenY", 0f) : 0f;

            _bHost.SetGaze(new Vector2(-0.8f, 0f));
            yield return null;
            yield return null;
            var bEyeLeft = _bHost.ReadParam("ParamEyeBallX");
            var bAngleLeft = _bHost.ReadParam("ParamAngleX");
            var aEyeLeft = aBridge != null ? aBridge.Get("ParamEyeBallX", 0f) : 0f;

            _bHost.SetGaze(new Vector2(0.8f, 0f));
            yield return null;
            yield return null;
            var bEyeRight = _bHost.ReadParam("ParamEyeBallX");
            var bAngleRight = _bHost.ReadParam("ParamAngleX");
            var aEyeRight = aBridge != null ? aBridge.Get("ParamEyeBallX", 0f) : 0f;
            check("b_gaze",
                bEyeLeft < -0.3f && bEyeRight > 0.3f && Mathf.Abs(bAngleRight - bAngleLeft) > 10f,
                "eye=" + bEyeLeft.ToString("F2") + "->" + bEyeRight.ToString("F2")
                + " angle=" + bAngleLeft.ToString("F1") + "->" + bAngleRight.ToString("F1"));
            check("a_gaze_unaffected",
                Mathf.Abs(aEyeLeft - aEyeBefore) < 0.05f && Mathf.Abs(aEyeRight - aEyeBefore) < 0.05f,
                "aEye=" + aEyeBefore.ToString("F3") + "/" + aEyeLeft.ToString("F3") + "/" + aEyeRight.ToString("F3"));
            _bHost.SetGaze(new Vector2(-0.6f, 0f));

            _bHost.Speak("第二模型独立口型测试一二三四", 1.6f);
            float bMouthMax = 0f;
            float bBreathMin = 99f;
            float bBreathMax = -99f;
            float bEyeOpenMin = 99f;
            float bEyeOpenMax = -99f;
            float aMouthMax = 0f;
            var hasBreath = _bHost.Bridge != null && _bHost.Bridge.Supports("ParamBreath");
            var hasEye = _bHost.Bridge != null && _bHost.Bridge.Supports("ParamEyeLOpen");
            var elapsed = 0f;
            while (elapsed < 6.5f)
            {
                elapsed += Time.unscaledDeltaTime;
                var bm = _bHost.ReadParam("ParamMouthOpenY");
                if (!float.IsNaN(bm)) bMouthMax = Mathf.Max(bMouthMax, bm);
                var bb = _bHost.ReadParam("ParamBreath");
                if (!float.IsNaN(bb))
                {
                    bBreathMin = Mathf.Min(bBreathMin, bb);
                    bBreathMax = Mathf.Max(bBreathMax, bb);
                }

                var be = _bHost.ReadParam("ParamEyeLOpen");
                if (!float.IsNaN(be))
                {
                    bEyeOpenMin = Mathf.Min(bEyeOpenMin, be);
                    bEyeOpenMax = Mathf.Max(bEyeOpenMax, be);
                }

                if (aBridge != null)
                {
                    aMouthMax = Mathf.Max(aMouthMax, aBridge.Get("ParamMouthOpenY", 0f));
                }

                yield return null;
            }

            check("b_mouth", bMouthMax > 0.1f, "max=" + bMouthMax.ToString("F2"));
            check("a_mouth_unaffected",
                aMouthMax <= Mathf.Max(aMouthBase + 0.05f, 0.05f),
                "base=" + aMouthBase.ToString("F2") + " max=" + aMouthMax.ToString("F2"));
            check("b_breath",
                hasBreath && bBreathMax - bBreathMin > 0.05f,
                hasBreath ? "min=" + bBreathMin.ToString("F3") + " max=" + bBreathMax.ToString("F3") : "missing ParamBreath");
            check("b_blink",
                hasEye && bEyeOpenMin < 0.85f && bEyeOpenMax > 0.9f,
                hasEye ? "min=" + bEyeOpenMin.ToString("F2") + " max=" + bEyeOpenMax.ToString("F2") : "missing ParamEyeLOpen");

            var names = _bHost.ExpressionNames;
            var exprName = names != null && names.Count > 0 ? names[0] : string.Empty;
            var aManualBefore = aExpr != null ? aExpr.ManualNames.Count : 0;
            var aSelectedBefore = aExpr != null ? aExpr.SelectedName : string.Empty;
            var exprOk = !string.IsNullOrEmpty(exprName) && _bHost.SetExpression(exprName);
            yield return null;
            yield return new WaitForSeconds(0.4f);
            var bManualHas = false;
            if (_bHost.Expressions != null)
            {
                var manual = _bHost.Expressions.ManualNames;
                for (var i = 0; i < manual.Count; i++)
                {
                    if (manual[i] == exprName) bManualHas = true;
                }
            }

            check("b_expression", exprOk && bManualHas,
                "name=" + (exprName ?? "none") + " selected=" + (_bHost.Expressions != null ? _bHost.Expressions.SelectedName : "null"));
            check("a_expression_unaffected",
                aExpr == null || (aExpr.ManualNames.Count == aManualBefore && aExpr.SelectedName == aSelectedBefore),
                "manual=" + (aExpr != null ? aExpr.ManualNames.Count : -1) + "/" + aManualBefore
                + " selected=" + (aExpr != null ? aExpr.SelectedName : "null") + "/" + aSelectedBefore);
            _bHost.SetExpression(string.Empty);
            yield return null;

            var ok = fails == 0;
            Debug.Log("CI_D2_SELFCHECK_RESULT ok=" + ok + " fails=" + fails + " lines=" + lines.Count);
            WriteSelfCheckFile(ok, fails, lines);
            RefreshStatus(ok ? "A+B · B 自检通过" : "A+B · B 自检失败 fails=" + fails);
            _selfCheckRunning = false;
        }

        // ------------------------------------------------------------------ 开发入口 UI / 命令 / 状态

        private void BuildUi()
        {
            var font = FindUiFont();
            _uiRoot = new GameObject("DualModelSpikeUi", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            _uiRoot.transform.SetParent(transform, false);
            var canvas = _uiRoot.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 500;
            var scaler = _uiRoot.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            scaler.referencePixelsPerUnit = 100f;

            var panel = new GameObject("Panel", typeof(RectTransform), typeof(Image));
            panel.transform.SetParent(_uiRoot.transform, false);
            var rect = (RectTransform)panel.transform;
            rect.anchorMin = new Vector2(0f, 0f);
            rect.anchorMax = new Vector2(0f, 0f);
            rect.pivot = new Vector2(0f, 0f);
            rect.anchoredPosition = new Vector2(18f, 18f);
            rect.sizeDelta = new Vector2(1060f, 138f);
            var image = panel.GetComponent<Image>();
            image.sprite = UiSprites.RoundedRect(20, 2);
            image.type = Image.Type.Sliced;
            image.color = new Color(0.04f, 0.05f, 0.08f, 0.92f);
            image.raycastTarget = true;

            var labels = new[] { "双模型 开/关", "切换 B", "B 说话", "B 表情", "B 视线 左/中" };
            Action[] actions =
            {
                ToggleDual,
                () => SwitchNextB("ui-switch"),
                () =>
                {
                    if (_bHost != null && _bHost.IsLoaded) _bHost.Speak("第二模型口型测试一二三四", 3f);
                },
                () => CycleBExpression("next"),
                ToggleBGaze
            };
            for (var i = 0; i < labels.Length; i++)
            {
                var index = i;
                var button = CreateButton(panel.transform, labels[i], font, new Vector2(12f + i * 207f, -12f), new Vector2(198f, 54f));
                button.onClick.AddListener(() => actions[index]());
            }

            _statusText = CreateText(panel.transform, "Status", font, 21, new Vector2(16f, -74f), new Vector2(1024f, 28f), TextAnchor.MiddleLeft);
            _statusText.text = "D-2 spike · 单 A";
            _detailText = CreateText(panel.transform, "Detail", font, 17, new Vector2(16f, -104f), new Vector2(1024f, 24f), TextAnchor.MiddleLeft);
            _detailText.color = new Color(0.72f, 0.80f, 0.94f, 1f);
            _detailText.text = "开发入口（仅 Dev）：进入剧情后按需加载 B；退出释放";
        }

        private static Font FindUiFont()
        {
            var texts = FindObjectsOfType<Text>();
            for (var i = 0; i < texts.Length; i++)
            {
                if (texts[i] != null && texts[i].font != null)
                {
                    return texts[i].font;
                }
            }

            return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }

        private static Button CreateButton(Transform parent, string label, Font font, Vector2 position, Vector2 size)
        {
            var go = new GameObject("Btn_" + label, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            var image = go.GetComponent<Image>();
            image.sprite = UiSprites.RoundedRect(16, 2);
            image.type = Image.Type.Sliced;
            image.color = new Color(0.20f, 0.36f, 0.66f, 0.96f);
            var button = go.GetComponent<Button>();
            button.targetGraphic = image;
            var text = CreateText(go.transform, "Text", font, 21, Vector2.zero, size, TextAnchor.MiddleCenter);
            text.text = label;
            text.color = new Color(0.95f, 0.97f, 1f, 1f);
            var tr = text.rectTransform;
            tr.anchorMin = Vector2.zero;
            tr.anchorMax = Vector2.one;
            tr.offsetMin = Vector2.zero;
            tr.offsetMax = Vector2.zero;
            return button;
        }

        private static Text CreateText(Transform parent, string name, Font font, int size, Vector2 position, Vector2 area, TextAnchor anchor)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = position;
            rect.sizeDelta = area;
            var text = go.GetComponent<Text>();
            text.font = font != null ? font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = size;
            text.alignment = anchor;
            text.color = new Color(0.95f, 0.97f, 1f, 1f);
            text.raycastTarget = false;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            return text;
        }

        private void RefreshStatus(string status)
        {
            if (_statusText != null) _statusText.text = status;
            if (_detailText == null) return;
            var a = _aHost != null && !string.IsNullOrEmpty(_aHost.CurrentId) ? _aHost.CurrentId : "builtin";
            var b = _bHost != null && _bHost.IsLoaded ? _bHost.CurrentId : "未加载";
            _detailText.text = "A=" + a + "  B=" + b
                + (_bHost != null && _bHost.IsLoaded
                    ? "  budget=" + _bHost.TextureBudget + "  " + _bHost.LastLoadMs + "ms"
                    : "  （启动不加载 B）");
        }

        private static string ShortId(string id)
        {
            if (string.IsNullOrEmpty(id)) return "builtin";
            return id.Length <= 13 ? id : id.Substring(id.Length - 8);
        }

        private void PollCommandFile()
        {
            var now = Time.unscaledTime;
            if (now < _nextPollAt) return;
            _nextPollAt = now + 0.35f;
            var path = Path.Combine(Application.persistentDataPath, CmdFile);
            if (!File.Exists(path)) return;
            string raw;
            try
            {
                raw = File.ReadAllText(path).Trim();
                File.Delete(path);
            }
            catch (Exception e)
            {
                Debug.LogWarning("CI_D2_CMD_READ_FAIL " + e.GetType().Name + ": " + e.Message);
                return;
            }

            if (raw.Length == 0) return;
            var lines = raw.Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i].Trim();
                if (line.Length == 0) continue;
                Debug.Log("CI_D2_CMD " + line);
                HandleCommand(line);
            }
        }

        private void HandleCommand(string raw)
        {
            var parts = raw.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return;
            var cmd = parts[0].Trim().ToLowerInvariant();
            switch (cmd)
            {
                case "on":
                    EnableDual(parts.Length > 1 ? parts[1] : string.Empty, "cmd-on");
                    break;
                case "off":
                    DisableDual("cmd-off");
                    break;
                case "switch":
                    SwitchNextB("cmd-switch");
                    break;
                case "b":
                    if (parts.Length > 1) EnableDual(parts[1], "cmd-b");
                    else Debug.LogWarning("CI_D2_CMD missing modelId");
                    break;
                case "sayb":
                    if (_dualActive && _bHost != null && _bHost.IsLoaded) _bHost.Speak("第二模型口型测试一二三四", 3f);
                    else Debug.Log("CI_D2_SKIP reason=notDual");
                    break;
                case "saya":
                    if (_aHost != null)
                    {
                        var am = _aHost.GetComponent<MouthSync>();
                        if (am != null) am.Speak("主模型口型测试一二三四", 3f);
                    }

                    break;
                case "exprb":
                    CycleBExpression(parts.Length > 1 ? parts[1] : "next");
                    break;
                case "gazeb":
                    if (parts.Length >= 3 && _dualActive && _bHost != null && _bHost.IsLoaded)
                    {
                        float gx;
                        float gy;
                        if (float.TryParse(parts[1], out gx) && float.TryParse(parts[2], out gy))
                        {
                            _bHost.SetGaze(new Vector2(gx, gy));
                        }
                    }

                    break;
                case "physics":
                    if (parts.Length > 1 && _bHost != null)
                    {
                        _bHost.SetPhysics(parts[1] == "1" || parts[1].ToLowerInvariant() == "on");
                    }

                    break;
                case "selfcheck":
                    StartCoroutine(RunSelfCheck());
                    break;
                case "layout":
                    LogCurrentLayout("cmd-layout");
                    break;
                case "status":
                    WriteStatusFile("cmd-status");
                    break;
                case "exit":
                    if (_storyView != null) _storyView.ExitStory();
                    break;
                default:
                    Debug.LogWarning("CI_D2_CMD unknown=" + raw);
                    break;
            }
        }

        private void LogCurrentLayout(string reason)
        {
            if (!_dualActive || _aHost == null || _bHost == null || _bHost.ModelRoot == null)
            {
                Debug.Log("CI_D2_LAYOUT reason=" + reason + " ok=False detail=notDual");
                return;
            }

            var dialogTop = _storyView != null ? _storyView.DialogTopFraction : 0.348f;
            var topBar = _storyView != null ? _storyView.TopBarFraction : 0.085f;
            var slotA = DualModelLayout.SlotRect(DualModelLayout.AFraction, dialogTop, topBar);
            var slotB = DualModelLayout.SlotRect(DualModelLayout.BFraction, dialogTop, topBar);
            var aRoot = _storyView != null ? _storyView.StageModelRoot : null;
            var bRoot = _bHost.ModelRoot;
            if (aRoot == null || bRoot == null)
            {
                Debug.Log("CI_D2_LAYOUT reason=" + reason + " ok=False detail=missingRoot");
                return;
            }

            LogLayoutCheck(reason, slotA, slotB, ComputeModelBounds(aRoot), ComputeModelBounds(bRoot));
        }

        private void WriteStatusFile(string reason)
        {
            var sb = new StringBuilder();
            sb.AppendLine("reason=" + reason);
            sb.AppendLine("screen=" + Screen.width + "x" + Screen.height);
            sb.AppendLine("dual=" + _dualActive);
            sb.AppendLine("aModel=" + (_aHost != null ? _aHost.CurrentId : "noHost"));
            sb.AppendLine("bLoaded=" + (_bHost != null && _bHost.IsLoaded));
            sb.AppendLine("bModel=" + (_bHost != null ? _bHost.CurrentId : string.Empty));
            sb.AppendLine("bBudget=" + (_bHost != null ? _bHost.TextureBudget : 0));
            sb.AppendLine("bLoadMs=" + (_bHost != null ? _bHost.LastLoadMs : 0));
            sb.AppendLine("bPhysics=" + (_bHost != null && _bHost.PhysicsEnabled));
            sb.AppendLine("bBlink=" + (_bHost != null && _bHost.HasBlinkController));
            sb.AppendLine("bExpressions=" + (_bHost != null ? _bHost.ExpressionCount : 0));
            sb.AppendLine("bBindCount=" + (_bHost != null ? _bHost.BindCount : 0));
            try
            {
                File.WriteAllText(Path.Combine(Application.persistentDataPath, StatusFile), sb.ToString());
            }
            catch (Exception e)
            {
                Debug.LogWarning("CI_D2_STATUS_WRITE_FAIL " + e.GetType().Name);
            }

            Debug.Log("CI_D2_STATUS " + sb.ToString().Replace("\r", string.Empty).Replace("\n", " | "));
        }

        private void WriteSelfCheckFile(bool ok, int fails, List<string> lines)
        {
            var sb = new StringBuilder();
            sb.AppendLine("ok=" + ok);
            sb.AppendLine("fails=" + fails);
            for (var i = 0; i < lines.Count; i++) sb.AppendLine(lines[i]);
            try
            {
                File.WriteAllText(Path.Combine(Application.persistentDataPath, SelfCheckFile), sb.ToString());
            }
            catch (Exception e)
            {
                Debug.LogWarning("CI_D2_SELFCHECK_WRITE_FAIL " + e.GetType().Name);
            }
        }
    }
}
#endif
