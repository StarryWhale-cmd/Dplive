using System;
using DeskPet.Story;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DeskPet
{
    /// <summary>主界面双指手势的边界与几何计算（纯逻辑，便于自测）。</summary>
    public static class StageGestureMath
    {
        public const float MinZoom = 0.45f;
        public const float MaxZoom = 2.6f;
        public const float MinVisibleFraction = 0.35f;
        public const float MaxVisibleViewFraction = 0.45f;
        public const float OffsetLimit = 2f;

        public static Vector2 ClampOffsetNormalized(Bounds modelBeforeOffset, Rect viewWorld,
            Vector2 requestedNormalized)
        {
            if (modelBeforeOffset.size.x <= 0.0001f || modelBeforeOffset.size.y <= 0.0001f
                || viewWorld.width <= 0.0001f || viewWorld.height <= 0.0001f)
            {
                return new Vector2(
                    Mathf.Clamp(requestedNormalized.x, -OffsetLimit, OffsetLimit),
                    Mathf.Clamp(requestedNormalized.y, -OffsetLimit, OffsetLimit));
            }

            var dx = requestedNormalized.x * viewWorld.width;
            var dy = requestedNormalized.y * viewWorld.height;
            var minVisibleW = Mathf.Min(modelBeforeOffset.size.x * MinVisibleFraction,
                viewWorld.width * MaxVisibleViewFraction);
            var minVisibleH = Mathf.Min(modelBeforeOffset.size.y * MinVisibleFraction,
                viewWorld.height * MaxVisibleViewFraction);

            var dxLow = viewWorld.xMin + minVisibleW - modelBeforeOffset.max.x;
            var dxHigh = viewWorld.xMax - minVisibleW - modelBeforeOffset.min.x;
            var dyLow = viewWorld.yMin + minVisibleH - modelBeforeOffset.max.y;
            var dyHigh = viewWorld.yMax - minVisibleH - modelBeforeOffset.min.y;
            dx = ClampRange(dx, dxLow, dxHigh);
            dy = ClampRange(dy, dyLow, dyHigh);
            return new Vector2(
                Mathf.Clamp(dx / viewWorld.width, -OffsetLimit, OffsetLimit),
                Mathf.Clamp(dy / viewWorld.height, -OffsetLimit, OffsetLimit));
        }

        private static float ClampRange(float value, float low, float high)
        {
            if (low > high)
            {
                return (low + high) * 0.5f;
            }

            return Mathf.Clamp(value, low, high);
        }
    }

    /// <summary>
    /// 仅主界面竖屏：两指捏合缩放（复用 SettingsStore.zoom）与两指拖动平移（positionOffsetX/Y）。
    /// 单指完全交给 PetInteract；双指起手/过程中不触发戳/rua/甩动/点击。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("DeskPet/Main Stage Gesture")]
    public sealed class MainStageGesture : MonoBehaviour
    {
        private PetModelZoom _zoom;
        private bool _active;
        private bool _waitForRelease;
        private bool _dirty;
        private bool _cancelled;
        private int _finger0 = -1;
        private int _finger1 = -1;
        private float _startDistance = 1f;
        private Vector2 _startMid;
        private float _startZoom = 1f;
        private float _startSettingOffsetX;
        private float _startSettingOffsetY;
        private Vector2 _startAppliedOffset;
        private Vector2Int? _screenOverrideForTest;

        public static bool ActiveAny { get; private set; }
        public bool IsGestureActive { get { return _active; } }

        private void Awake()
        {
            ResolveZoom();
        }

        private void Start()
        {
            ResolveZoom();
        }

        private void OnDisable()
        {
            if (_active)
            {
                CancelGesture("disable");
            }

            ActiveAny = false;
        }

        private void OnDestroy()
        {
            ActiveAny = false;
        }

        private void ResolveZoom()
        {
            if (_zoom == null) _zoom = GetComponent<PetModelZoom>();
            if (_zoom == null) _zoom = FindObjectOfType<PetModelZoom>();
        }

        private void Update()
        {
            var count = Input.touchCount;
            if (!CanRun())
            {
                if (_active) CancelGesture("busy");
                if (count == 0) _waitForRelease = false;
                else _waitForRelease = true;
                return;
            }

            if (_active)
            {
                if (!TryGetTwoTouches(out var t0, out var t1))
                {
                    EndGesture(true);
                    return;
                }

                if (UiPointerGuard.IsPointerOverBlockingUi(t0.position)
                    || UiPointerGuard.IsPointerOverBlockingUi(t1.position))
                {
                    CancelGesture("ui");
                    return;
                }

                MoveCore(t0.position, t1.position);
                return;
            }

            if (count == 0)
            {
                _waitForRelease = false;
                return;
            }

            if (_waitForRelease || count < 2)
            {
                return;
            }

            var a = Input.GetTouch(0);
            var b = Input.GetTouch(1);
            if (IsInactive(a.phase) || IsInactive(b.phase))
            {
                return;
            }

            if (UiPointerGuard.IsPointerOverBlockingUi(a.position)
                || UiPointerGuard.IsPointerOverBlockingUi(b.position))
            {
                _waitForRelease = true;
                return;
            }

            BeginCore(a.position, b.position, a.fingerId, b.fingerId);
        }

        private bool CanRun()
        {
            if (!IsMainPortraitScene()) return false;
            if (_screenOverrideForTest.HasValue)
            {
                if (_screenOverrideForTest.Value.x > _screenOverrideForTest.Value.y) return false;
            }
            else if (Screen.width > Screen.height)
            {
                return false;
            }

            if (ChatSessionState.Active) return false;
            if (PetModeGuard.IsActive) return false;
            if (MultiTheaterSession.Active || MultiTheaterSession.PendingEntry) return false;
            if (SettingsPanel.Blocking) return false;
            if (PetSleep.Instance != null
                && (!PetSleep.Instance.IsAwake || PetSleep.Instance.IsWaking)) return false;
            if (StoryTransition.Current != null) return false;
            ResolveZoom();
            return _zoom != null && _zoom.IsReady;
        }

        private Vector2 ScreenSize
        {
            get
            {
                return _screenOverrideForTest.HasValue
                    ? new Vector2(_screenOverrideForTest.Value.x, _screenOverrideForTest.Value.y)
                    : new Vector2(Screen.width, Screen.height);
            }
        }

        public static bool IsMainPortraitSceneName(string sceneName)
        {
            return string.Equals(sceneName, "PetPortrait", StringComparison.Ordinal)
                || string.Equals(sceneName, "PetPortraitRelease", StringComparison.Ordinal);
        }

        private static bool IsMainPortraitScene()
        {
            return IsMainPortraitSceneName(SceneManager.GetActiveScene().name);
        }

        private static bool IsInactive(TouchPhase phase)
        {
            return phase == TouchPhase.Ended || phase == TouchPhase.Canceled;
        }

        private bool TryGetTwoTouches(out Touch t0, out Touch t1)
        {
            t0 = default;
            t1 = default;
            var found0 = false;
            var found1 = false;
            var count = Input.touchCount;
            for (var i = 0; i < count; i++)
            {
                var touch = Input.GetTouch(i);
                if (touch.fingerId == _finger0)
                {
                    if (IsInactive(touch.phase)) return false;
                    t0 = touch;
                    found0 = true;
                }
                else if (touch.fingerId == _finger1)
                {
                    if (IsInactive(touch.phase)) return false;
                    t1 = touch;
                    found1 = true;
                }
            }

            return found0 && found1;
        }

        private bool BeginCore(Vector2 p0, Vector2 p1, int finger0, int finger1)
        {
            var settings = SettingsStore.Current;
            if (settings == null) return false;
            ResolveZoom();
            if (_zoom == null || !_zoom.IsReady) return false;
            _zoom.ApplyFromSettings();
            _finger0 = finger0;
            _finger1 = finger1;
            _startDistance = Mathf.Max(1f, Vector2.Distance(p0, p1));
            _startMid = (p0 + p1) * 0.5f;
            _startZoom = Mathf.Clamp(settings.zoom, StageGestureMath.MinZoom, StageGestureMath.MaxZoom);
            _startSettingOffsetX = settings.positionOffsetX;
            _startSettingOffsetY = settings.positionOffsetY;
            _startAppliedOffset = _zoom.CurrentOffset;
            _active = true;
            _cancelled = false;
            _dirty = false;
            ActiveAny = true;
            Debug.Log("CI_MAIN_GESTURE begin zoom=" + _startZoom.ToString("F2")
                + " offset=" + _startAppliedOffset.x.ToString("F3") + "," + _startAppliedOffset.y.ToString("F3"));
            return true;
        }

        private void MoveCore(Vector2 p0, Vector2 p1)
        {
            var settings = SettingsStore.Current;
            if (settings == null) return;
            var distance = Mathf.Max(1f, Vector2.Distance(p0, p1));
            var zoom = Mathf.Clamp(_startZoom * (distance / _startDistance),
                StageGestureMath.MinZoom, StageGestureMath.MaxZoom);
            var view = _zoom.ViewWorldSize;
            if (view.x <= 0.0001f || view.y <= 0.0001f) return;
            var screen = ScreenSize;
            if (screen.x <= 0.0001f || screen.y <= 0.0001f) return;
            var mid = (p0 + p1) * 0.5f;
            var midDelta = mid - _startMid;
            var requested = new Vector2(
                _startAppliedOffset.x + midDelta.x / screen.x,
                _startAppliedOffset.y + midDelta.y / screen.y);
            var clamped = _zoom.ClampOffsetNormalized(
                settings.framing == "bust", settings.bustCrop, zoom, requested.x, requested.y);
            settings.zoom = zoom;
            settings.positionOffsetX = clamped.x;
            settings.positionOffsetY = clamped.y;
            _zoom.ApplyFromSettings();
            _dirty = true;
        }

        private void EndGesture(bool save)
        {
            if (!_active) return;
            _active = false;
            _waitForRelease = true;
            ActiveAny = false;
            _finger0 = -1;
            _finger1 = -1;
            if (save && _dirty && !_cancelled)
            {
                SettingsStore.Save();
            }

            _dirty = false;
            var settings = SettingsStore.Current;
            Debug.Log("CI_MAIN_GESTURE end zoom=" + (settings != null ? settings.zoom.ToString("F2") : "?")
                + " offset=" + (settings != null
                    ? settings.positionOffsetX.ToString("F3") + "," + settings.positionOffsetY.ToString("F3")
                    : "?"));
        }

        private void CancelGesture(string reason)
        {
            if (!_active) return;
            _cancelled = true;
            var settings = SettingsStore.Current;
            if (settings != null)
            {
                settings.zoom = _startZoom;
                settings.positionOffsetX = _startSettingOffsetX;
                settings.positionOffsetY = _startSettingOffsetY;
            }

            ResolveZoom();
            if (_zoom != null) _zoom.ApplyFromSettings();
            _dirty = false;
            _active = false;
            _waitForRelease = true;
            ActiveAny = false;
            _finger0 = -1;
            _finger1 = -1;
            Debug.Log("CI_MAIN_GESTURE cancel reason=" + reason);
        }

        // ------------------------------------------------------------------ 测试钩子

        public void SetScreenSizeForTest(int width, int height)
        {
            _screenOverrideForTest = new Vector2Int(width, height);
            _waitForRelease = false;
        }

        public void ClearScreenSizeForTest()
        {
            _screenOverrideForTest = null;
        }

        public bool CanRunForTest { get { return CanRun(); } }

        public bool BeginForTest(Vector2 p0, Vector2 p1, bool uiBlocked = false)
        {
            if (!CanRun()) return false;
            if (uiBlocked)
            {
                _waitForRelease = true;
                return false;
            }

            return BeginCore(p0, p1, 1001, 1002);
        }

        public void MoveForTest(Vector2 p0, Vector2 p1, bool uiBlocked = false)
        {
            if (!_active) return;
            if (uiBlocked)
            {
                CancelGesture("ui");
                return;
            }

            MoveCore(p0, p1);
        }

        public void EndForTest()
        {
            if (_active) EndGesture(true);
        }

        public void CancelForTest()
        {
            if (_active) CancelGesture("test");
        }

        public void ResetWaitForTest()
        {
            _waitForRelease = false;
        }

        public void ResetGestureStateForTest()
        {
            _active = false;
            _waitForRelease = false;
            _dirty = false;
            _cancelled = false;
            _finger0 = -1;
            _finger1 = -1;
            ActiveAny = false;
        }
    }
}
