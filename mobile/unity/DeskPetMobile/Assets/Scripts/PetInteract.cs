using System;
using Live2D.Cubism.Core;
using Live2D.Cubism.Framework.Raycasting;
using UnityEngine;
using UnityEngine.EventSystems;

namespace DeskPet
{
    /// <summary>
    /// 点触交互：屏幕点 → 模型归一化坐标 → 部位 → 台词 + 状态。
    /// 部位判定照抄桌面版 app.js 的 partAt()（见 PetZones）。
    ///
    /// 编辑器里用鼠标左键，真机用 Touch；测试可以直接调 PokeZone / PokeAtWorld。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("DeskPet/Pet Interact")]
    public sealed class PetInteract : MonoBehaviour
    {
        [Header("引用（留空自动找）")]
        [SerializeField]
        private PetController _pet;

        [SerializeField]
        private PetBubble _bubble;

        [SerializeField]
        private Transform _modelRoot;

        [SerializeField]
        private Camera _camera;

        [SerializeField]
        private PetExpressions _expressions;

        [SerializeField]
        private ParamBridge _bridge;

        private PetPokeFx _pokeFx;
        private PetGaze _gaze;
        private CubismRaycaster _raycaster;
        private readonly CubismRaycastHit[] _raycastHits = new CubismRaycastHit[16];
        private PetIdleMotion _motion;
        private float _lastPokeDir = 1f;
        private float _ruaMoveMs;
        private bool _ruaArmRaised;
        private bool _ruaBlushed;
        private float _ruaSide;

        [Header("手感")]
        [Tooltip("关掉后不吃输入（剧情/设置界面用）")]
        [SerializeField]
        private bool _inputEnabled = true;

        /// <summary>戳到部位 / 选了哪句台词，给 UI 和测试用。</summary>
        public event Action<PetZone, string> Poked;

        public PetZone LastZone { get; private set; }

        public string LastLine { get; private set; }

        public string LastSwingLine { get; private set; }

        private Vector2 _lastPointer;
        private bool _hasPointer;
        private float _nextSwingAt;
        private const float SingleStartGraceSeconds = 0.09f;
        private bool _pendingStart;
        private bool _multiTouchSuppress;
        private Vector2 _pointerDownPos;
        private float _pointerDownAt;
        private PetZone _pendingZone;
        private bool _ruaPending;
        private bool _ruaActive;
        private bool _disabledByNoModel;
        private float _ruaStartAt;
        private Vector2 _ruaStartPos;
        private PetZone _ruaZone;
        private float _ruaTilt;
        private PetZoneCapability _zoneCapability;
        private CubismModel _zoneCapabilityModel;
        private bool _zoneCapabilityReady;
#if UNITY_EDITOR
        private PetZoneCapability _zoneCapabilityOverrideForTest;
#endif

        public PetZoneCapability ZoneCapability
        {
            get
            {
#if UNITY_EDITOR
                if (_zoneCapabilityOverrideForTest != null)
                {
                    return _zoneCapabilityOverrideForTest;
                }
#endif
                var model = BoundModel;
                if (!_zoneCapabilityReady || _zoneCapabilityModel != model)
                {
                    RefreshZoneCapability();
                }

                return _zoneCapability ?? PetZoneCapability.Probe(null, string.Empty);
            }
        }

#if UNITY_EDITOR
        public void SetZoneCapabilityForTest(PetZoneCapability capability)
        {
            _zoneCapabilityOverrideForTest = capability;
        }

        public void ClearZoneCapabilityOverrideForTest()
        {
            _zoneCapabilityOverrideForTest = null;
            _zoneCapabilityReady = false;
            RefreshZoneCapability();
        }
#endif

        private string CurrentZoneModelId()
        {
            var model = BoundModel;
            if (model != null && !string.IsNullOrEmpty(model.name))
            {
                return model.name;
            }

            var host = GetComponent<ModelHost>();
            if (host != null && !string.IsNullOrEmpty(host.CurrentId))
            {
                return host.CurrentId;
            }

            return InteractionProfileStore.ActiveModelId ?? string.Empty;
        }

        private void RefreshZoneCapability()
        {
            var model = BoundModel;
            _zoneCapabilityModel = model;
            _zoneCapabilityReady = true;
            _zoneCapability = PetZoneCapability.Probe(model, CurrentZoneModelId());
            Debug.Log("CI_ZONE_CAP " + _zoneCapability.DetailForLog());
        }

        public PetZone ZoneAtScreenForTest(Vector2 screen)
        {
            return ZoneAtScreen(screen);
        }

        public bool RuaActive
        {
            get { return _ruaActive; }
        }

        public bool Dragging
        {
            get { return _hasPointer; }
        }

        public bool PendingStartForTest
        {
            get { return _pendingStart; }
        }

        public bool MultiTouchSuppressedForTest
        {
            get { return _multiTouchSuppress; }
        }

        public CubismModel BoundModel
        {
            get { return _modelRoot != null ? _modelRoot.GetComponent<CubismModel>() : null; }
        }

        public bool InputEnabled
        {
            get { return _inputEnabled; }
            set
            {
                _inputEnabled = value;
                if (!value)
                {
                    if (_expressions == null) _expressions = GetComponent<PetExpressions>();
                    if (_expressions != null) _expressions.CancelFlash();
                }
            }
        }

        /// <summary>戳/rua 的总开关：设置的「戳一戳」与输入门控都要过。</summary>
        private bool CanInteract
        {
            get
            {
                if (BoundModel == null)
                {
                    return false;
                }

                var settings = SettingsStore.Current;
                if (settings != null && !settings.pokeEnabled)
                {
                    return false;
                }

                return _inputEnabled;
            }
        }

        public bool IsInteractionAllowedForTest
        {
            get { return CanInteract; }
        }

        public bool IsPointerOverBlockingUiForTest(Vector2 screenPosition)
        {
            return UiPointerGuard.IsPointerOverBlockingUi(screenPosition);
        }

        public PetController Pet
        {
            get { return _pet; }
        }

        public PetBubble Bubble
        {
            get { return _bubble; }
        }

        /// <summary>M3 ModelHost 重绑：raycast/bounds/子组件全部指向新模型。</summary>
        public void BindModel(CubismModel model)
        {
            _modelRoot = model != null ? model.transform : null;
            _bridge = GetComponent<ParamBridge>();
            if (_bridge == null) _bridge = GetComponentInChildren<ParamBridge>(true);
            _expressions = GetComponent<PetExpressions>();
            if (_expressions == null) _expressions = GetComponentInChildren<PetExpressions>(true);
            _raycaster = model != null ? model.GetComponent<CubismRaycaster>() : null;
            if (_raycaster == null && model != null) _raycaster = model.GetComponentInChildren<CubismRaycaster>(true);
            _gaze = GetComponent<PetGaze>();
            if (_gaze == null) _gaze = GetComponentInChildren<PetGaze>(true);
            _motion = GetComponent<PetIdleMotion>();
            if (_motion == null) _motion = GetComponentInChildren<PetIdleMotion>(true);
            _pokeFx = GetComponent<PetPokeFx>();
            if (_pokeFx == null) _pokeFx = GetComponentInChildren<PetPokeFx>(true);
            _zoneCapabilityReady = false;
            _zoneCapabilityModel = null;
            if (model == null)
            {
                _disabledByNoModel = true;
                _inputEnabled = false;
                _hasPointer = false;
                _ruaPending = false;
                _ruaActive = false;
                _ruaArmRaised = false;
                if (_gaze != null) _gaze.ClearRuaTarget();
                return;
            }

            if (_disabledByNoModel)
            {
                _disabledByNoModel = false;
                var settings = SettingsStore.Current;
                _inputEnabled = settings == null || settings.pokeEnabled;
            }
        }

        private void Awake()
        {
            ResolveRefs();

            if (_expressions == null)
            {
                _expressions = GetComponent<PetExpressions>();
            }

            if (_expressions == null)
            {
                _expressions = GetComponentInChildren<PetExpressions>(true);
            }

            if (_bridge == null)
            {
                _bridge = GetComponent<ParamBridge>();
            }

            if (_bridge == null)
            {
                _bridge = GetComponentInChildren<ParamBridge>(true);
            }

            if (_expressions == null)
            {
                _expressions = FindObjectOfType<PetExpressions>();
            }

            if (_bridge == null)
            {
                _bridge = FindObjectOfType<ParamBridge>();
            }

            _raycaster = GetComponent<CubismRaycaster>();
            if (_raycaster == null)
            {
                _raycaster = GetComponentInChildren<CubismRaycaster>(true);
            }

            _gaze = GetComponent<PetGaze>();
            if (_gaze == null)
            {
                _gaze = GetComponentInChildren<PetGaze>(true);
            }

            _motion = GetComponent<PetIdleMotion>();
            if (_motion == null)
            {
                _motion = GetComponentInChildren<PetIdleMotion>(true);
            }

            _pokeFx = GetComponent<PetPokeFx>();
            if (_pokeFx == null)
            {
                _pokeFx = GetComponentInChildren<PetPokeFx>(true);
            }

            if (_pokeFx == null)
            {
                _pokeFx = UnityEngine.Object.FindObjectOfType<PetPokeFx>();
            }

            if (_pokeFx == null)
            {
                var host = _modelRoot != null ? _modelRoot.gameObject : gameObject;
                _pokeFx = host.AddComponent<PetPokeFx>();
            }

            if (_bridge == null)
            {
                _bridge = GetComponentInChildren<ParamBridge>(true);
            }

            // 设置里关掉「戳一戳」就不吃输入（ui-store.js pokeEnabled）
            var settings = SettingsStore.Current;
            if (settings != null && !settings.pokeEnabled)
            {
                _inputEnabled = false;
            }
        }

        private void Update()
        {
            // 双指手势优先：多指期间及全部抬起前不触发单指戳/rua/甩动/补戳。
            var touchCount = Input.touchCount;
            if (touchCount >= 2)
            {
                SuppressMultiTouch();
                return;
            }

            if (_multiTouchSuppress)
            {
                if (touchCount == 0 && !Input.GetMouseButton(0))
                {
                    _multiTouchSuppress = false;
                    _hasPointer = false;
                    _pendingStart = false;
                    _ruaPending = false;
                }

                return;
            }

            // 无输入兜底必须在 _inputEnabled 之前：关掉戳一戳后 rua 也要能收尾，
            // 但收尾与 pending 补戳都不能再产生台词。
            var canInteract = CanInteract;
            if (touchCount == 0 && !Input.GetMouseButton(0))
            {
                if (_ruaActive)
                {
                    Debug.Log("CI_RUA safety end (no input)");
                    EndRua(!canInteract);
                }

                if (_ruaPending)
                {
                    _ruaPending = false;
                    if (canInteract)
                    {
                        PokeZone(_ruaZone);
                    }
                }

                _hasPointer = false;
            }

            if (!canInteract)
            {
                if (_ruaActive)
                {
                    Debug.Log("CI_RUA safety end (disabled)");
                    EndRua(true);
                }

                _ruaPending = false;
                _hasPointer = false;
                return;
            }

            // 真机：多指已在入口拦截；单指起手延迟极短窗口，等第二指确认不是双指手势
            if (touchCount > 0)
            {
                var touch = Input.GetTouch(0);
                if (_pendingStart)
                {
                    var ended = touch.phase == TouchPhase.Ended || touch.phase == TouchPhase.Canceled;
                    if (ended || Time.unscaledTime - _pointerDownAt >= SingleStartGraceSeconds)
                    {
                        CommitPendingSingleStart();
                    }
                }

                TickRuaPending(touch.position);

                switch (touch.phase)
                {
                    case TouchPhase.Began:
                        BeginPointer(touch.position, touch.fingerId, true);
                        break;
                    case TouchPhase.Moved:
                    case TouchPhase.Stationary:
                        MovePointer(touch.position);
                        break;
                    case TouchPhase.Ended:
                    case TouchPhase.Canceled:
                        EndPointer();
                        break;
                }

                return;
            }

            var mouse = (Vector2)Input.mousePosition;
            if (Input.GetMouseButtonDown(0))
            {
                BeginPointer(mouse, -1);
            }
            else if (Input.GetMouseButton(0) && _hasPointer)
            {
                TickRuaPending(mouse);
                MovePointer(mouse);
            }
            else if (Input.GetMouseButtonUp(0))
            {
                EndPointer();
            }
        }

        private void BeginPointer(Vector2 position, int fingerId, bool deferSingle = false)
        {
            if (!CanInteract)
            {
                return;
            }

            if (MainStageGesture.ActiveAny)
            {
                SuppressMultiTouch();
                return;
            }

            var pointerOverUi = UiPointerGuard.IsPointerOverBlockingUi(position);
            Debug.Log("CI_TOUCH begin pos=" + position.x.ToString("F0") + "," + position.y.ToString("F0")
                + " ui=" + pointerOverUi);
            var sleep = PetSleep.Instance;
            if (sleep != null && !sleep.IsAwake)
            {
                sleep.NoteInteraction();
                return;
            }

            if (pointerOverUi)
            {
                _hasPointer = false;
                _pendingStart = false;
                _ruaPending = false;
                if (_ruaActive)
                {
                    EndRua(true);
                }
                return;
            }

            _lastPointer = position;
            _hasPointer = true;
            if (deferSingle)
            {
                _pendingStart = true;
                _pointerDownPos = position;
                _pointerDownAt = Time.unscaledTime;
                _pendingZone = ZoneAtScreen(position);
                return;
            }

            var zone = ZoneAtScreen(position);
            var settings = SettingsStore.Current;
            if (settings != null && settings.ruaEnabled && IsRuaZone(zone))
            {
                _ruaPending = true;
                _ruaStartAt = Time.unscaledTime;
                _ruaStartPos = position;
                _ruaZone = zone;
                return;
            }

            TryPokeScreen(position);
        }

        private void CommitPendingSingleStart()
        {
            if (!_pendingStart)
            {
                return;
            }

            _pendingStart = false;
            if (!_hasPointer || !CanInteract)
            {
                _hasPointer = false;
                return;
            }

            if (UiPointerGuard.IsPointerOverBlockingUi(_pointerDownPos))
            {
                _hasPointer = false;
                _ruaPending = false;
                return;
            }

            var settings = SettingsStore.Current;
            if (settings != null && settings.ruaEnabled && IsRuaZone(_pendingZone))
            {
                _ruaPending = true;
                _ruaStartAt = _pointerDownAt;
                _ruaStartPos = _pointerDownPos;
                _ruaZone = _pendingZone;
                return;
            }

            TryPokeScreen(_pointerDownPos);
        }

        private void SuppressMultiTouch()
        {
            _pendingStart = false;
            _hasPointer = false;
            _ruaPending = false;
            _multiTouchSuppress = true;
            if (_ruaActive)
            {
                Debug.Log("CI_RUA safety end (multi-touch)");
                EndRua(true);
            }
        }

        private void MovePointer(Vector2 position)
        {
            if (!_hasPointer)
            {
                return;
            }

            if (UiPointerGuard.IsPointerOverBlockingUi(position))
            {
                _lastPointer = position;
                _hasPointer = false;
                _pendingStart = false;
                _ruaPending = false;
                if (_ruaActive)
                {
                    EndRua(true);
                }
                return;
            }

            if (_pendingStart)
            {
                _lastPointer = position;
                return;
            }

            var delta = position - _lastPointer;
            _lastPointer = position;

            if (_ruaPending)
            {
                if (Vector2.Distance(position, _ruaStartPos) > 45f)
                {
                    _ruaPending = false;
                    PokeZone(_ruaZone);
                    return;
                }

            }

            if (_ruaActive)
            {
                _ruaMoveMs += Time.unscaledDeltaTime * 1000f;
                var center = GetCanvasCenter();
                _ruaSide = position.x >= center.x ? 1f : -1f;

                if (_gaze != null)
                {
                    _gaze.SetRuaTarget(position);
                }

                Rub(delta.x);

                if (!_ruaArmRaised && _ruaMoveMs >= 1200f && _motion != null)
                {
                    _ruaArmRaised = true;
                    _motion.PlayAutoAction("默认手切举手", 2.2f);
                }

                if (!_ruaBlushed && _ruaMoveMs >= 3000f)
                {
                    _ruaBlushed = true;
                    FlashBodyExpression(2f);
                }

                return;
            }

            DetectSwing(delta);
        }

        private void EndPointer()
        {
            if (_multiTouchSuppress)
            {
                _pendingStart = false;
                _hasPointer = false;
                return;
            }

            if (_pendingStart)
            {
                CommitPendingSingleStart();
            }

            if (_ruaActive)
            {
                EndRua();
            }
            else if (_ruaPending)
            {
                _ruaPending = false;
                PokeZone(_ruaZone);
            }

            _hasPointer = false;
        }

        private bool IsModelVisibleAt(Vector2 screen)
        {
            if (_raycaster == null)
            {
                return true;
            }

            var cam = _camera != null ? _camera : Camera.main;
            if (cam == null)
            {
                return true;
            }

            var ray = cam.ScreenPointToRay(new Vector3(screen.x, screen.y, 0f));
            return _raycaster.Raycast(ray, _raycastHits) > 0;
        }

        private PetZone ZoneAtScreen(Vector2 screen)
        {
            var cam = _camera != null ? _camera : Camera.main;
            if (cam == null)
            {
                return PetZone.None;
            }

            var world = cam.ScreenToWorldPoint(new Vector3(screen.x, screen.y, -cam.transform.position.z));
            var zone = ClassifyWorld(world);
            if (zone != PetZone.None && !IsOpaqueAt(world))
            {
                return PetZone.None;
            }

            if (zone != PetZone.None && !ZoneCapability.IsZoneAvailable(zone))
            {
                return PetZone.None;
            }

            return zone;
        }

        /// <summary>
        /// 世界坐标是否落在模型实际绘制的三角面上：逐 drawable 把顶点变换到世界空间做三角形复检。
        /// 不用 MeshRenderer.bounds 粗筛——外部模型运行时换过 mesh，bounds 会滞后于实际绘制位置。
        /// 外部模型不一定带 CubismRaycaster，所以也不依赖 raycast。拿不到 drawable 时返回 true，保持旧行为。
        /// </summary>
        public bool IsOpaqueAt(Vector3 world)
        {
            var model = _modelRoot != null ? _modelRoot.GetComponent<CubismModel>() : null;
            var drawables = model != null ? model.Drawables : null;
            if (drawables == null)
            {
                return true;
            }

            for (var i = 0; i < drawables.Length; i++)
            {
                var drawable = drawables[i];
                if (drawable == null)
                {
                    continue;
                }

                var vertices = drawable.VertexPositions;
                var indices = drawable.Indices;
                if (vertices == null || indices == null || vertices.Length < 3 || indices.Length < 3)
                {
                    continue;
                }

                var meshRenderer = RendererOf(drawable);
                if (meshRenderer != null && !meshRenderer.enabled)
                {
                    continue;
                }

                var tr = meshRenderer != null ? meshRenderer.transform : drawable.transform;

                for (var t = 0; t + 2 < indices.Length; t += 3)
                {
                    var i0 = indices[t];
                    var i1 = indices[t + 1];
                    var i2 = indices[t + 2];
                    if (i0 >= vertices.Length || i1 >= vertices.Length || i2 >= vertices.Length)
                    {
                        continue;
                    }

                    if (PointInTriangle(world, tr.TransformPoint(vertices[i0]),
                        tr.TransformPoint(vertices[i1]), tr.TransformPoint(vertices[i2])))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static MeshRenderer RendererOf(CubismDrawable drawable)
        {
            var cubism = drawable.GetComponent<Live2D.Cubism.Rendering.CubismRenderer>();
            if (cubism != null && cubism.MeshRenderer != null)
            {
                return cubism.MeshRenderer;
            }

            return drawable.GetComponent<MeshRenderer>();
        }

        private static bool PointInTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
        {
            var d1 = Cross2(p.x - a.x, p.y - a.y, b.x - a.x, b.y - a.y);
            var d2 = Cross2(p.x - b.x, p.y - b.y, c.x - b.x, c.y - b.y);
            var d3 = Cross2(p.x - c.x, p.y - c.y, a.x - c.x, a.y - c.y);
            var hasNeg = d1 < 0f || d2 < 0f || d3 < 0f;
            var hasPos = d1 > 0f || d2 > 0f || d3 > 0f;
            return !(hasNeg && hasPos);
        }

        private static float Cross2(float ax, float ay, float bx, float by)
        {
            return ax * by - ay * bx;
        }

        private static bool IsRuaZone(PetZone zone)
        {
            return zone == PetZone.Ear || zone == PetZone.Hair
                || zone == PetZone.Face || zone == PetZone.Head;
        }

        /// <summary>长按判定不依赖 Move/Stationary 事件，Update 每帧推进。</summary>
        private void TickRuaPending(Vector2 position)
        {
            if (!_ruaPending)
            {
                return;
            }

            if (UiPointerGuard.IsPointerOverBlockingUi(position))
            {
                _lastPointer = position;
                _hasPointer = false;
                _pendingStart = false;
                _ruaPending = false;
                if (_ruaActive)
                {
                    EndRua(true);
                }
                return;
            }

            var settings = SettingsStore.Current;
            if (settings == null || !settings.ruaEnabled)
            {
                _ruaPending = false;
                return;
            }

            if (Vector2.Distance(position, _ruaStartPos) > 45f)
            {
                _ruaPending = false;
                PokeZone(_ruaZone);
                return;
            }

            if (Time.unscaledTime - _ruaStartAt >= 0.35f)
            {
                StartRua();
            }
        }

        /// <summary>rua 与戳身体共用「身体表情」槽位；null 表示不播放。</summary>
        private void FlashBodyExpression(float seconds)
        {
            if (_expressions == null)
            {
                return;
            }

            var host = GetComponent<ModelHost>();
            var modelId = host != null ? host.CurrentId : string.Empty;
            var name = PokeExpressionResolver.ResolveForModel(
                SettingsStore.Current, modelId, true, _expressions.Names);
            Debug.Log("CI_RUA_EXPR model=[" + modelId + "] use=" + (name ?? "none"));
            if (name != null)
            {
                _expressions.Flash(name, seconds);
            }
        }

        private float SecondsForSpeech(string line)
        {
            var mouth = _pet != null ? _pet.Mouth : null;
            if (mouth == null)
            {
                mouth = GetComponent<MouthSync>();
                if (mouth == null) mouth = GetComponentInChildren<MouthSync>(true);
            }

            var settings = SettingsStore.Current;
            var rate = mouth != null
                ? mouth.Rate
                : (settings != null ? settings.mouthRate : SpeechTiming.DefaultRate);
            return SpeechTiming.SecondsForText(line, rate);
        }

        private void StartRua()
        {
            if (!CanInteract)
            {
                _ruaPending = false;
                return;
            }

            _pendingStart = false;
            _ruaPending = false;
            _ruaActive = true;
            _ruaTilt = 0f;
            _ruaMoveMs = 0f;
            _ruaArmRaised = false;
            _ruaBlushed = true;

            if (_gaze != null)
            {
                _gaze.SetRuaTarget(_lastPointer);
            }

            if (_expressions != null)
            {
                _expressions.ConfigureSmile(true, 0.45f, 0.7f, 0.12f);
            }

            FlashBodyExpression(4f);

            LastLine = PetLines.Pick("ruaStart");
            var ruaStartSeconds = SecondsForSpeech(LastLine);
            if (_pet != null)
            {
                _pet.Say(LastLine, ruaStartSeconds);
            }

            if (_bubble != null)
            {
                _bubble.Show(LastLine, ruaStartSeconds);
            }

            Debug.Log("CI_RUA start expr=" + (_expressions != null)
                + " bridge=" + (_bridge != null)
                + " seconds=" + ruaStartSeconds.ToString("F2"));
        }

        private void Rub(float deltaX)
        {
            _ruaTilt = Mathf.Clamp(Mathf.Lerp(_ruaTilt, deltaX * 0.8f, 0.35f), -8f, 8f);
        }

        private void EndRua(bool quiet = false)
        {
            _ruaActive = false;
            _ruaTilt = 0f;

            if (_gaze != null)
            {
                _gaze.ClearRuaTarget();
            }

            if (_expressions != null)
            {
                _expressions.BeginRuaRelease(0.5f);
            }

            PetBond.Add(1, _expressions);

            if (quiet)
            {
                LastLine = string.Empty;
                Debug.Log("CI_RUA end quiet");
                return;
            }

            LastLine = PetLines.Pick("ruaEnd");
            var ruaEndSeconds = SecondsForSpeech(LastLine);
            if (_pet != null)
            {
                _pet.Say(LastLine, ruaEndSeconds);
            }

            if (_bubble != null)
            {
                _bubble.Show(LastLine, ruaEndSeconds);
            }

            var smile = _bridge != null ? _bridge.Find("EyeSmile") : null;
            var eye = _bridge != null ? _bridge.Find("ParamEyeLOpen") : null;
            Debug.Log("CI_RUA end line=" + LastLine
                + " eyeSmile=" + (smile != null ? smile.Value.ToString("F2") : "n/a")
                + " eyeL=" + (eye != null ? eye.Value.ToString("F2") : "n/a"));
        }

        /// <summary>快速拖拽「甩动会头晕」（app.js:2346-2350）。</summary>
        private void DetectSwing(Vector2 delta)
        {
            var settings = SettingsStore.Current;
            if (settings == null || !settings.swingEnabled)
            {
                return;
            }

            if (Time.unscaledTime < _nextSwingAt)
            {
                return;
            }

            var speed = delta.magnitude / Mathf.Max(0.001f, Time.unscaledDeltaTime);
            if (speed < 2200f)
            {
                return;
            }

            _nextSwingAt = Time.unscaledTime + 2.5f;
            LastSwingLine = PetLines.Pick("swing");
            LastLine = LastSwingLine;
            var swingSeconds = SecondsForSpeech(LastSwingLine);

            if (_pet != null)
            {
                _pet.Say(LastSwingLine, swingSeconds);
            }

            if (_bubble != null)
            {
                _bubble.Show(LastSwingLine, swingSeconds);
            }

            Debug.Log("CI_SWING speed=" + speed.ToString("F0") + " line=" + LastSwingLine
                + " seconds=" + swingSeconds.ToString("F2"));
        }

        public void SimulatePointerDownForTest(Vector2 screenPosition)
        {
            BeginPointer(screenPosition, -1);
        }

        public void SimulateTouchDownForTest(Vector2 screenPosition)
        {
            BeginPointer(screenPosition, -1, true);
        }

        public void SimulatePointerMoveForTest(Vector2 screenPosition)
        {
            if (_pendingStart)
            {
                CommitPendingSingleStart();
            }

            TickRuaPending(screenPosition);
            MovePointer(screenPosition);
        }

        public void SimulatePointerUpForTest()
        {
            EndPointer();
        }

        public void SimulateMultiTouchForTest(bool active)
        {
            if (active)
            {
                SuppressMultiTouch();
                return;
            }

            _multiTouchSuppress = false;
            _pendingStart = false;
            _hasPointer = false;
            _ruaPending = false;
        }

        public void CommitPendingSingleStartForTest()
        {
            CommitPendingSingleStart();
        }

        public void ResetPointerTestState()
        {
            if (_ruaActive)
            {
                EndRua(true);
            }
            _hasPointer = false;
            _pendingStart = false;
            _multiTouchSuppress = false;
            _ruaPending = false;
            _nextSwingAt = 0f;
        }

        /// <summary>验收用：模拟一次 rua（长按揉头）。</summary>
        public void SimulateRua()
        {
            if (!CanInteract)
            {
                return;
            }

            StartRua();
            Rub(20f);
            EndRua();
        }

        /// <summary>验收用：模拟一次快速甩动。</summary>
        public void SimulateSwing(Vector2 delta)
        {
            DetectSwing(delta);
        }

        /// <summary>屏幕坐标 → 世界坐标 → 戳。</summary>
        public bool TryPokeScreen(Vector3 screenPosition)
        {
            if (!CanInteract || UiPointerGuard.IsPointerOverBlockingUi(screenPosition))
            {
                return false;
            }

            var cam = _camera != null ? _camera : Camera.main;
            if (cam == null)
            {
                return false;
            }

            var world = cam.ScreenToWorldPoint(new Vector3(screenPosition.x, screenPosition.y, -cam.transform.position.z));
            return PokeAtWorld(world);
        }

        /// <summary>
        /// 世界坐标 → 部位 → 戳。
        /// 坐标基准是模型画布（Cubism CanvasInformation），不是 drawable 并集：
        /// 对照 reference/desktop-renderer/app.js:2618-2635 的 partAt()，桌面用的是模型显示框
        /// （model.x/y/width/height），带画布留白，所以阈值才和桌面一致。
        /// </summary>
        public bool PokeAtWorld(Vector3 world)
        {
            if (!CanInteract)
            {
                return false;
            }

            var zone = ClassifyWorld(world);
            var center = GetCanvasCenter();
            _lastPokeDir = world.x >= center.x ? 1f : -1f;

            if (zone == PetZone.None)
            {
                Debug.LogWarning("[PetInteract] 取不到模型画布，忽略了这次点触");
                return false;
            }

            var cam = _camera != null ? _camera : Camera.main;
            if (cam != null && !IsModelVisibleAt(cam.WorldToScreenPoint(world)))
            {
                var sp = cam.WorldToScreenPoint(world);
                Debug.Log("CI_POKE miss raycast screen=" + sp.x.ToString("F0") + "," + sp.y.ToString("F0"));
                return false;
            }

            if (!IsOpaqueAt(world))
            {
                Debug.Log("CI_POKE miss alpha zone=" + zone);
                return false;
            }

            if (!ZoneCapability.IsZoneAvailable(zone))
            {
                Debug.Log("CI_POKE blocked unavailable zone=" + zone + " model=["
                    + CurrentZoneModelId() + "]");
                return false;
            }

            var uv = GetCanvasUv(world);
            Debug.Log("[PetInteract] poke u=" + uv.x.ToString("F3")
                + " v=" + uv.y.ToString("F3") + " zone=" + zone);

            PokeZone(zone);
            return true;
        }

        /// <summary>世界坐标 → 部位（只判定不触发，验收用）。</summary>
        public PetZone ClassifyWorld(Vector3 world)
        {
            var uv = GetCanvasUv(world);
            if (uv.x < -900f)
            {
                return PetZone.None;
            }

            // 只有点在模型可见包围盒里才算戳；画布留白/空白处不响应
            var visualBounds = ComputeModelBounds();
            if (visualBounds.size.sqrMagnitude > 1e-8f)
            {
                var insideX = world.x >= visualBounds.min.x && world.x <= visualBounds.max.x;
                var insideY = world.y >= visualBounds.min.y && world.y <= visualBounds.max.y;
                if (!insideX || !insideY)
                {
                    return PetZone.None;
                }
            }

            return PetZones.Classify(uv.x, uv.y);
        }

        private Vector3 GetCanvasCenter()
        {
            var bounds = ComputeModelBounds();
            return bounds.size.sqrMagnitude > 1e-8f ? bounds.center : transform.position;
        }

        /// <summary>世界坐标 → 画布归一化坐标（u: -0.5..0.5 左到右，v: 0 画布顶 → 1 画布底）。</summary>
        public Vector2 GetCanvasUv(Vector3 world)
        {
            var rect = CanvasRect;
            if (rect.width < 0.0001f || rect.height < 0.0001f)
            {
                return new Vector2(-999f, -999f);
            }

            var u = (world.x - rect.center.x) / rect.width;
            var v = (rect.max.y - world.y) / rect.height;
            return new Vector2(u, v);
        }

        /// <summary>模型画布在世界空间里的矩形（轴对齐；模型无旋转时成立）。</summary>
        public Rect CanvasRect
        {
            get
            {
                var model = _modelRoot != null ? _modelRoot.GetComponent<Live2D.Cubism.Core.CubismModel>() : null;
                var info = model != null ? model.CanvasInformation : null;
                if (info == null || info.PixelsPerUnit < 0.0001f)
                {
                    return Rect.zero;
                }

                var ppu = info.PixelsPerUnit;
                var left = -info.CanvasOriginX / ppu;
                var right = (info.CanvasWidth - info.CanvasOriginX) / ppu;
                var bottom = -info.CanvasOriginY / ppu;
                var top = (info.CanvasHeight - info.CanvasOriginY) / ppu;

                var bl = _modelRoot.TransformPoint(new Vector3(left, bottom, 0f));
                var tr = _modelRoot.TransformPoint(new Vector3(right, top, 0f));
                return Rect.MinMaxRect(
                    Mathf.Min(bl.x, tr.x), Mathf.Min(bl.y, tr.y),
                    Mathf.Max(bl.x, tr.x), Mathf.Max(bl.y, tr.y));
            }
        }

        /// <summary>画布矩形 → 世界坐标（验收时按 u/v 取点用）。</summary>
        public Vector3 CanvasPoint(float u, float v)
        {
            var rect = CanvasRect;
            return new Vector3(
                rect.center.x + (u * rect.width),
                rect.max.y - (v * rect.height),
                _modelRoot != null ? _modelRoot.position.z : 0f);
        }

        /// <summary>直接戳某个部位（测试 / 剧情指令用）。</summary>
        public void PokeZone(PetZone zone)
        {
            if (!CanInteract)
            {
                Debug.Log("CI_POKE blocked zone=" + zone + " input=" + _inputEnabled);
                return;
            }

            if (zone != PetZone.None && !ZoneCapability.IsZoneAvailable(zone))
            {
                Debug.Log("CI_POKE blocked unavailable zone=" + zone + " model=["
                    + CurrentZoneModelId() + "]");
                return;
            }

            LastZone = zone;

            var key = PetZones.LineKey(zone);
            var line = PetLines.Pick(key);
            LastLine = line;
            var seconds = SecondsForSpeech(line);

            if (_pet != null)
            {
                _pet.Poke();
                _pet.Say(line, seconds);
            }

            if (_bubble != null)
            {
                _bubble.Show(line, seconds);
            }

            if (_pokeFx != null)
            {
                _pokeFx.Trigger(zone, _lastPokeDir);
            }

            PetBond.Add(1, _expressions);

            if (Poked != null)
            {
                Poked(zone, line);
            }
        }

        /// <summary>模型包围盒（世界坐标）。Cubism 的 mesh 是运行时生成的，优先用渲染器。</summary>
        public Bounds ComputeModelBounds()
        {
            if (_modelRoot == null)
            {
                return new Bounds();
            }

            var has = false;
            var bounds = new Bounds();

            foreach (var renderer in _modelRoot.GetComponentsInChildren<MeshRenderer>(true))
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

        private void ResolveRefs()
        {
            if (_pet == null)
            {
                _pet = GetComponent<PetController>();
            }

            if (_pet == null)
            {
                _pet = GetComponentInChildren<PetController>(true);
            }

            if (_pet == null)
            {
                _pet = FindObjectOfType<PetController>();
            }

            if (_bubble == null)
            {
                _bubble = GetComponent<PetBubble>();
            }

            if (_bubble == null)
            {
                _bubble = FindObjectOfType<PetBubble>();
            }

            if (_modelRoot == null)
            {
                var model = _pet != null ? _pet.GetComponent<Live2D.Cubism.Core.CubismModel>() : null;
                if (model == null)
                {
                    model = FindObjectOfType<Live2D.Cubism.Core.CubismModel>();
                }

                if (model != null)
                {
                    _modelRoot = model.transform;
                }
            }

            if (_camera == null)
            {
                _camera = Camera.main;
            }
        }
    }
}
