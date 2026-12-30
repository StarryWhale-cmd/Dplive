using DeskPet.Story;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DeskPet
{
    /// <summary>
    /// 人物大小与取景：把 settings.framing / bustCrop / zoom 作用到模型。
    /// 全身 = 底边对齐（当前相机取景不变）；半身 = 照桌面 layout() 放大到 1/(1-crop) 屏高、顶部对齐、底部裁出屏幕。
    /// 对照：reference/desktop-renderer/app.js:147-161 layout()、app.js:4241-4261 startStoryMode。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("DeskPet/Pet Model Zoom")]
    public sealed class PetModelZoom : MonoBehaviour
    {
        [SerializeField]
        private Transform _modelRoot;

        [SerializeField]
        private Camera _camera;

        private Vector3 _baseScale = Vector3.one;
        private Vector3 _baseLocalPosition;
        private Quaternion _baseLocalRotation = Quaternion.identity;
        private Transform _builtInRoot;
        private bool _basePoseCaptured;
        private Vector3 _basePosition;
        private Bounds _baseBounds;
        private bool _ready;
        private bool _retry;
        private float _retryAt;
        private const float ReapplyDebounceSeconds = 0.08f;
        private bool _screenStateKnown;
        private int _lastScreenWidth;
        private int _lastScreenHeight;
        private float _lastAspect = 1f;
        private float _reapplyDueAt = -1f;
        private string _pendingReapplyReason = string.Empty;
        private int _screenReapplyCount;
        private Vector2Int? _screenOverrideForTest;

        public string CurrentFraming { get; private set; } = "full";

        public float CurrentCrop { get; private set; } = 0.32f;

        public float CurrentZoom { get; private set; } = 1f;

        /// <summary>实际作用在模型根节点上的缩放倍率（验收用）。</summary>
        public float CurrentScale { get; private set; } = 1f;

        public Vector2 CurrentOffset { get; private set; } = Vector2.zero;
        public int ScreenReapplyCountForTest { get { return _screenReapplyCount; } }
        public string LastScreenReapplyReasonForTest { get; private set; } = string.Empty;
        public bool ScreenReapplyPendingForTest { get { return _reapplyDueAt >= 0f; } }

        public Vector3 CurrentModelPosition
        {
            get { return _modelRoot != null ? _modelRoot.position : Vector3.zero; }
        }

        public bool IsReady
        {
            get { return _ready && _modelRoot != null; }
        }

        public Vector2 ViewWorldSize
        {
            get
            {
                var cam = _camera != null ? _camera : Camera.main;
                return cam != null ? ViewWorldSizeFor(cam) : Vector2.zero;
            }
        }

        private void Awake()
        {
            if (GetComponent<MainStageGesture>() == null)
            {
                gameObject.AddComponent<MainStageGesture>();
            }
        }

        private void Start()
        {
            ResolveModel();

            if (_modelRoot == null)
            {
                Debug.LogWarning("[PetModelZoom] 找不到模型根节点");
                return;
            }

            // ModelHost.Start 可能已经先切到外部模型并 BindModel 过，这里不能把 _modelRoot 抢回内置
            if (!_basePoseCaptured)
            {
                var model = GetComponent<Live2D.Cubism.Core.CubismModel>();
                if (model == null)
                {
                    model = GetComponentInChildren<Live2D.Cubism.Core.CubismModel>(true);
                }

                if (model != null)
                {
                    BindModel(model);
                    return;
                }

                CaptureBasePose(_modelRoot);
                _basePosition = _modelRoot.position;
                RebaseToCurrentRoot();
                return;
            }

            if (_ready)
            {
                ApplyFromSettings();
            }
        }

        private void ResolveModel()
        {
            if (_modelRoot != null)
            {
                return;
            }

            var model = GetComponent<Live2D.Cubism.Core.CubismModel>();
            if (model == null)
            {
                model = GetComponentInChildren<Live2D.Cubism.Core.CubismModel>(true);
            }

            if (model != null)
            {
                _modelRoot = model.transform;
            }
        }

        /// <summary>ModelHost 切模型（含切回内置）时调用：换根、重取基准包围盒、按当前设置重新取景。</summary>
        public void BindModel(Live2D.Cubism.Core.CubismModel model)
        {
            if (model == null)
            {
                _modelRoot = null;
                _ready = false;
                CurrentOffset = Vector2.zero;
                _retry = false;
                _basePoseCaptured = false;
                _builtInRoot = null;
                _baseBounds = new Bounds();
                _screenStateKnown = false;
                _reapplyDueAt = -1f;
                _pendingReapplyReason = string.Empty;
                return;
            }

            var root = ResolveVisualRoot(model);
            if (root == null)
            {
                return;
            }

            if (!_basePoseCaptured)
            {
                CaptureBasePoseFrom(model);
            }

            if (root == _modelRoot && _ready)
            {
                ApplyFromSettings();
                return;
            }

            _modelRoot = root;
            _ready = false;
            _retry = false;
            _screenStateKnown = false;
            _reapplyDueAt = -1f;
            _pendingReapplyReason = string.Empty;

            // 基准姿态每次绑定前都重新归一：外部根在加载时复制的是内置“当前”变换（可能已含缩放），
            // 切回内置时内置根也还留着上次的缩放；不归一就会把上一次的取景当基准，缩放叠加。
            ApplyBasePose(root);
            _basePosition = root.position;

            RebaseToCurrentRoot();
        }

        private void CaptureBasePoseFrom(Live2D.Cubism.Core.CubismModel fallback)
        {
            var builtIn = GetComponent<Live2D.Cubism.Core.CubismModel>();
            if (builtIn == null)
            {
                builtIn = GetComponentInChildren<Live2D.Cubism.Core.CubismModel>(true);
            }

            var builtInRoot = ResolveVisualRoot(builtIn != null ? builtIn : fallback);
            if (builtInRoot == null)
            {
                return;
            }

            _builtInRoot = builtInRoot;
            CaptureBasePose(builtInRoot);
        }

        private void CaptureBasePose(Transform root)
        {
            _basePoseCaptured = true;
            _baseScale = root.localScale;
            _baseLocalPosition = root.localPosition;
            _baseLocalRotation = root.localRotation;
        }

        private void ApplyBasePose(Transform root)
        {
            // 内置根与外部根同父（都在 host 的父节点下）时直接用局部姿态；否则按内置根的世界姿态对齐。
            if (_builtInRoot == null || root.parent == _builtInRoot.parent)
            {
                root.localScale = _baseScale;
                root.localPosition = _baseLocalPosition;
                root.localRotation = _baseLocalRotation;
                return;
            }

            var parent = _builtInRoot.parent;
            var worldPos = parent != null ? parent.TransformPoint(_baseLocalPosition) : _baseLocalPosition;
            var worldRot = parent != null ? parent.rotation * _baseLocalRotation : _baseLocalRotation;
            root.localScale = _baseScale;
            root.position = worldPos;
            root.rotation = worldRot;
        }

        /// <summary>外部模型装在 RuntimeModelLoader 的 M3SpikeModelRoot 下；缩放置移要作用在这个与外层同级的根上。</summary>
        private static Transform ResolveVisualRoot(Live2D.Cubism.Core.CubismModel model)
        {
            if (model == null)
            {
                return null;
            }

            var t = model.transform;
            if (t.parent != null && t.parent.name == "M3SpikeModelRoot")
            {
                return t.parent;
            }

            return t;
        }

        private void RebaseToCurrentRoot()
        {
            _baseBounds = ComputeBounds(_modelRoot);
            if (_baseBounds.size.y < 0.001f)
            {
                // Cubism 的 mesh 是运行时生成的，绑定时可能还没建出来，下一帧重试
                _retry = true;
                _retryAt = Time.unscaledTime;
                return;
            }

            _ready = true;
            ApplyFromSettings();
        }

        private void Update()
        {
            var now = Time.unscaledTime;
            if (_retry && now >= _retryAt)
            {
                _retryAt = now + 0.1f;
                _baseBounds = ComputeBounds(_modelRoot);
                if (_baseBounds.size.y >= 0.001f)
                {
                    _retry = false;
                    _basePosition = _modelRoot.position;
                    _ready = true;
                    ApplyFromSettings();
                }
            }

            UpdateScreenReapply(now);
        }

        private int CurrentScreenWidth()
        {
            var width = _screenOverrideForTest.HasValue ? _screenOverrideForTest.Value.x : Screen.width;
            return Mathf.Max(1, width);
        }

        private int CurrentScreenHeight()
        {
            var height = _screenOverrideForTest.HasValue ? _screenOverrideForTest.Value.y : Screen.height;
            return Mathf.Max(1, height);
        }

        private static float EffectiveAspect(Camera cam, int width, int height)
        {
            if (cam != null && cam.aspect > 0.0001f)
            {
                return cam.aspect;
            }

            return height > 0 ? (float)width / height : 1f;
        }

        private void RecordScreenState(Camera cam)
        {
            _screenStateKnown = true;
            _lastScreenWidth = CurrentScreenWidth();
            _lastScreenHeight = CurrentScreenHeight();
            _lastAspect = EffectiveAspect(cam, _lastScreenWidth, _lastScreenHeight);
            _reapplyDueAt = -1f;
            _pendingReapplyReason = string.Empty;
        }

        private bool IsGestureActive()
        {
            var gesture = GetComponent<MainStageGesture>();
            if (gesture != null && gesture.IsGestureActive)
            {
                return true;
            }

            return MainStageGesture.ActiveAny;
        }

        private void UpdateScreenReapply(float now)
        {
            if (!_ready || _modelRoot == null)
            {
                return;
            }

            if (!MainStageGesture.IsMainPortraitSceneName(SceneManager.GetActiveScene().name))
            {
                return;
            }

            if (StoryTransition.Current != null)
            {
                return;
            }

            if (IsGestureActive())
            {
                return;
            }

            var cam = _camera != null ? _camera : Camera.main;
            if (cam == null)
            {
                return;
            }

            var width = CurrentScreenWidth();
            var height = CurrentScreenHeight();
            var aspect = EffectiveAspect(cam, width, height);
            if (!_screenStateKnown)
            {
                _lastScreenWidth = width;
                _lastScreenHeight = height;
                _lastAspect = aspect;
                _screenStateKnown = true;
                _reapplyDueAt = -1f;
                return;
            }

            var screenChanged = width != _lastScreenWidth || height != _lastScreenHeight;
            var aspectChanged = Mathf.Abs(aspect - _lastAspect) > 0.001f;
            if (screenChanged || aspectChanged)
            {
                _lastScreenWidth = width;
                _lastScreenHeight = height;
                _lastAspect = aspect;
                _pendingReapplyReason = screenChanged && aspectChanged
                    ? "screen+aspect" : (screenChanged ? "screen" : "aspect");
                _reapplyDueAt = now + ReapplyDebounceSeconds;
                return;
            }

            if (_reapplyDueAt < 0f || now < _reapplyDueAt)
            {
                return;
            }

            var reason = string.IsNullOrEmpty(_pendingReapplyReason) ? "screen" : _pendingReapplyReason;
            _reapplyDueAt = -1f;
            _pendingReapplyReason = string.Empty;
            ApplyFromSettings();
            _screenReapplyCount++;
            LastScreenReapplyReasonForTest = reason;
            Debug.Log("CI_ZOOM_REAPPLY reason=" + reason
                + " screen=" + width + "x" + height
                + " aspect=" + aspect.ToString("F3")
                + " offset=" + CurrentOffset.x.ToString("F3") + "," + CurrentOffset.y.ToString("F3")
                + " zoom=" + CurrentZoom.ToString("F2"));
        }

        public void SetScreenSizeForTest(int width, int height)
        {
            _screenOverrideForTest = new Vector2Int(Mathf.Max(1, width), Mathf.Max(1, height));
        }

        public void ClearScreenSizeForTest()
        {
            _screenOverrideForTest = null;
            _screenStateKnown = false;
            _reapplyDueAt = -1f;
            _pendingReapplyReason = string.Empty;
        }

        public bool TickScreenReapplyForTest(float now)
        {
            var before = _screenReapplyCount;
            UpdateScreenReapply(now);
            return _screenReapplyCount > before;
        }

        /// <summary>恢复基准姿态（scale=1、原位置）；验收里重新取景前用。</summary>
        public void ResetToBasePose()
        {
            if (!_ready || _modelRoot == null)
            {
                return;
            }

            _modelRoot.localScale = _baseScale;
            _modelRoot.position = _basePosition;
            CurrentOffset = Vector2.zero;
        }

        /// <summary>按设置重新套用取景/缩放（设置面板改动后调用）。</summary>
        public void ApplyFromSettings()
        {
            var settings = SettingsStore.Current;
            if (settings == null)
            {
                return;
            }

            Apply(settings.framing == "bust", settings.bustCrop, settings.zoom);
        }

        /// <summary>取景 + 缩放。bust=true 时 crop 决定裁掉多少（0.32 = 露 68% 身高）。</summary>
        public void Apply(bool bust, float crop, float zoom)
        {
            if (!_ready || _modelRoot == null)
            {
                return;
            }

            var cam = _camera != null ? _camera : Camera.main;
            if (cam == null || _baseBounds.size.y < 0.001f)
            {
                return;
            }

            var safeCrop = Mathf.Clamp(crop, 0.05f, 0.78f);
            var safeZoom = Mathf.Clamp(zoom, 0.45f, 2.6f);
            ComputeFramingPose(cam, bust, safeCrop, safeZoom, out var ratio, out var posX, out var posY);
            var settings = SettingsStore.Current;
            var requested = settings != null
                ? new Vector2(settings.positionOffsetX, settings.positionOffsetY)
                : Vector2.zero;
            var boundsBefore = ModelBoundsForPose(posX, posY, ratio);
            var clamped = StageGestureMath.ClampOffsetNormalized(boundsBefore, ViewWorldRectFor(cam), requested);
            var view = ViewWorldSizeFor(cam);
            var offsetWorldX = clamped.x * view.x;
            var offsetWorldY = clamped.y * view.y;

            _modelRoot.localScale = _baseScale * ratio;
            _modelRoot.position = new Vector3(posX + offsetWorldX, posY + offsetWorldY, _basePosition.z);
            CurrentOffset = clamped;

            CurrentFraming = bust ? "bust" : "full";
            CurrentCrop = safeCrop;
            CurrentZoom = safeZoom;
            CurrentScale = ratio;
            RecordScreenState(cam);

            Debug.Log("CI_ZOOM framing=" + CurrentFraming
                + " crop=" + CurrentCrop.ToString("F2")
                + " zoom=" + CurrentZoom.ToString("F2")
                + " scale=" + CurrentScale.ToString("F3")
                + " offset=" + CurrentOffset.x.ToString("F3") + "," + CurrentOffset.y.ToString("F3"));
        }

        /// <summary>按当前相机/取景计算允许的归一化位置偏移；不修改设置或模型。</summary>
        public Vector2 ClampOffsetNormalized(bool bust, float crop, float zoom, float offsetX, float offsetY)
        {
            if (!_ready || _modelRoot == null || _baseBounds.size.y < 0.001f)
            {
                return new Vector2(
                    Mathf.Clamp(offsetX, -StageGestureMath.OffsetLimit, StageGestureMath.OffsetLimit),
                    Mathf.Clamp(offsetY, -StageGestureMath.OffsetLimit, StageGestureMath.OffsetLimit));
            }

            var cam = _camera != null ? _camera : Camera.main;
            if (cam == null)
            {
                return new Vector2(
                    Mathf.Clamp(offsetX, -StageGestureMath.OffsetLimit, StageGestureMath.OffsetLimit),
                    Mathf.Clamp(offsetY, -StageGestureMath.OffsetLimit, StageGestureMath.OffsetLimit));
            }

            var safeCrop = Mathf.Clamp(crop, 0.05f, 0.78f);
            var safeZoom = Mathf.Clamp(zoom, 0.45f, 2.6f);
            ComputeFramingPose(cam, bust, safeCrop, safeZoom, out var ratio, out var posX, out var posY);
            var boundsBefore = ModelBoundsForPose(posX, posY, ratio);
            return StageGestureMath.ClampOffsetNormalized(boundsBefore, ViewWorldRectFor(cam),
                new Vector2(offsetX, offsetY));
        }

        private void ComputeFramingPose(Camera cam, bool bust, float safeCrop, float safeZoom,
            out float ratio, out float posX, out float posY)
        {
            var viewHeight = cam.orthographicSize * 2f;
            ratio = bust
                ? viewHeight / ((1f - safeCrop) * _baseBounds.size.y) * safeZoom
                : safeZoom;
            if (bust)
            {
                // 顶部贴屏幕顶（桌面还有 -7% 屏高的位移，那是画布留白；我们用 drawable 包围盒）
                var top = cam.transform.position.y + cam.orthographicSize;
                posY = top - ((_baseBounds.max.y - _basePosition.y) * ratio);
                posX = cam.transform.position.x - ((_baseBounds.center.x - _basePosition.x) * ratio);
            }
            else
            {
                posY = _baseBounds.min.y - ((_baseBounds.min.y - _basePosition.y) * ratio);
                posX = _baseBounds.center.x - ((_baseBounds.center.x - _basePosition.x) * ratio);
            }
        }

        private Bounds ModelBoundsForPose(float posX, float posY, float ratio)
        {
            var minX = posX + (_baseBounds.min.x - _basePosition.x) * ratio;
            var maxX = posX + (_baseBounds.max.x - _basePosition.x) * ratio;
            var minY = posY + (_baseBounds.min.y - _basePosition.y) * ratio;
            var maxY = posY + (_baseBounds.max.y - _basePosition.y) * ratio;
            var center = new Vector3((minX + maxX) * 0.5f, (minY + maxY) * 0.5f, _basePosition.z);
            return new Bounds(center, new Vector3(maxX - minX, maxY - minY, 0f));
        }

        private static Vector2 ViewWorldSizeFor(Camera cam)
        {
            var height = cam.orthographicSize * 2f;
            var aspect = cam.aspect > 0.0001f
                ? cam.aspect
                : (Screen.height > 0 ? (float)Screen.width / Screen.height : 1f);
            return new Vector2(height * aspect, height);
        }

        private static Rect ViewWorldRectFor(Camera cam)
        {
            var size = ViewWorldSizeFor(cam);
            var center = cam.transform.position;
            return Rect.MinMaxRect(center.x - size.x * 0.5f, center.y - size.y * 0.5f,
                center.x + size.x * 0.5f, center.y + size.y * 0.5f);
        }

        private Bounds ComputeBounds(Transform root)
        {
            var has = false;
            var bounds = new Bounds();

            if (root == null)
            {
                return bounds;
            }

            foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!renderer.enabled || renderer.sharedMaterial == null)
                {
                    continue;
                }

                var filter = renderer.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null)
                {
                    continue;
                }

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
    }
}
