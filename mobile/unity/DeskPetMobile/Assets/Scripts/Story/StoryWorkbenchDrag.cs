using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DeskPet.Story
{
    public sealed class StoryWorkbenchDragHandle : MonoBehaviour, IPointerDownHandler, IPointerUpHandler,
        IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        public StoryView View;
        public int Kind;
        public int NodeIndex;
        public int Index;
        private bool _pressed;
        private bool _dragging;
        private float _pressedAt;

        public void OnPointerDown(PointerEventData eventData)
        {
            _pressed = true;
            _dragging = false;
            _pressedAt = Time.unscaledTime;
            if (eventData != null) eventData.Use();
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            // 手柄上的拖动不交给 ScrollRect 滚动
            if (eventData != null) eventData.Use();
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (!_pressed || View == null) return;
            if (!_dragging && Time.unscaledTime - _pressedAt >= 0.4f)
            {
                _dragging = View.BeginWorkbenchDrag(Kind, NodeIndex, Index,
                    eventData != null ? eventData.position : (Vector2)Input.mousePosition);
            }
            if (_dragging && eventData != null)
            {
                View.UpdateWorkbenchDrag(eventData.position, eventData.pressEventCamera);
            }
            if (eventData != null) eventData.Use();
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (View != null)
            {
                if (_dragging)
                {
                    View.UpdateWorkbenchDrag(eventData != null ? eventData.position : (Vector2)Input.mousePosition,
                        eventData != null ? eventData.pressEventCamera : null);
                    View.EndWorkbenchDrag(true);
                }
                else if (_pressed)
                {
                    View.CancelWorkbenchDrag();
                }
            }
            _dragging = false;
            _pressed = false;
            if (eventData != null) eventData.Use();
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            if (View != null && _dragging)
            {
                if (eventData != null) View.UpdateWorkbenchDrag(eventData.position, eventData.pressEventCamera);
                View.EndWorkbenchDrag(true);
            }
            _dragging = false;
            _pressed = false;
        }

        private void Update()
        {
            if (!_pressed || View == null) return;
            var held = Input.touchCount > 0 || Input.GetMouseButton(0);
            if (!held)
            {
                if (_dragging) View.EndWorkbenchDrag(true);
                else View.CancelWorkbenchDrag();
                _pressed = false;
                _dragging = false;
                return;
            }
            if (!_dragging && Time.unscaledTime - _pressedAt >= 0.4f)
            {
                _dragging = View.BeginWorkbenchDrag(Kind, NodeIndex, Index, Input.mousePosition);
            }
            if (_dragging)
            {
                View.UpdateWorkbenchDrag(Input.mousePosition, null);
            }
        }

        private void OnDisable()
        {
            if (View != null && _dragging) View.CancelWorkbenchDrag();
            _dragging = false;
            _pressed = false;
        }
    }

    public sealed partial class StoryView
    {
        private sealed class WorkbenchChoiceBand
        {
            public int NodeIndex;
            public int ChoiceIndex;
            public float Top;
            public float Height;
        }

        private readonly List<RectTransform> _workbenchNodeRects = new List<RectTransform>();
        private readonly Dictionary<string, float> _workbenchNodeHeights = new Dictionary<string, float>(StringComparer.Ordinal);
        private readonly List<RectTransform> _workbenchEndingRects = new List<RectTransform>();
        private readonly List<float> _workbenchEndingTops = new List<float>();
        private readonly List<float> _workbenchEndingHeights = new List<float>();
        private readonly List<WorkbenchChoiceBand> _workbenchChoiceBands = new List<WorkbenchChoiceBand>();
        private float _workbenchChoiceBaseTop;
        private GameObject _workbenchDragLine;
        private Image _workbenchDragHighlightImage;
        private Color _workbenchDragHighlightColor;
        private GameObject _workbenchDragHighlightGo;
        private GameObject _workbenchDragLiftedGo;
        private Shadow _workbenchDragShadow;
        private Vector3 _workbenchDragLiftedScale = Vector3.one;
        private bool _workbenchDragActive;
        private int _workbenchDragKind;
        private int _workbenchDragNodeIndex;
        private int _workbenchDragFromIndex;
        private int _workbenchDragTargetIndex = -1;
        private bool _workbenchDragAfter;
        private Vector2 _workbenchDragPointerScreen;
        private Camera _workbenchDragPointerCamera;
        private bool _workbenchDragHasPointer;

        public GameObject WorkbenchObjectForTest(string name)
        {
            if (_workbenchRoot == null || string.IsNullOrEmpty(name)) return null;
            var all = _workbenchRoot.GetComponentsInChildren<Transform>(true);
            for (var i = 0; i < all.Length; i++)
            {
                if (all[i] != null && all[i].name == name) return all[i].gameObject;
            }
            return null;
        }

        public void WorkbenchDragDropForTest(int kind, int fromIndex, int nodeIndex, int targetIndex, bool after)
        {
            CompleteWorkbenchDrag(kind, fromIndex, nodeIndex, targetIndex, after);
        }

        public bool WorkbenchDragActiveForTest { get { return _workbenchDragActive; } }
        public bool WorkbenchDragLineVisibleForTest { get { return _workbenchDragLine != null && _workbenchDragLine.activeSelf; } }
        public int WorkbenchDragTargetForTest { get { return _workbenchDragTargetIndex; } }
        public bool WorkbenchDragAfterForTest { get { return _workbenchDragAfter; } }

        private StoryWorkbenchDragHandle CreateWorkbenchDragHandle(RectTransform parent, string name, int kind,
            int nodeIndex, int index, float x, float top, float width, float height)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(StoryWorkbenchDragHandle));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.sizeDelta = new Vector2(width, height);
            rect.anchoredPosition = new Vector2(x, -top);
            var image = go.GetComponent<Image>();
            image.sprite = UiSprites.RoundedRect(14, 2);
            image.type = Image.Type.Sliced;
            image.color = new Color(0.13f, 0.17f, 0.25f, 0.96f);
            image.raycastTarget = true;
            var label = CreateLabel(rect, "≡", 28, _workbenchFont(), Vector2.zero, Vector2.one,
                Vector2.zero, Vector2.zero);
            label.alignment = TextAnchor.MiddleCenter;
            label.color = new Color(0.70f, 0.80f, 0.94f, 1f);
            label.raycastTarget = false;
            CenterWorkbenchSymbolLabel(label, "≡");
            var handle = go.GetComponent<StoryWorkbenchDragHandle>();
            handle.View = this;
            handle.Kind = kind;
            handle.NodeIndex = nodeIndex;
            handle.Index = index;
            return handle;
        }

        public bool BeginWorkbenchDrag(int kind, int nodeIndex, int fromIndex, Vector2 screenPosition)
        {
            if (!_workbenchOpen || _workbenchDraft == null) return false;
            if (_workbenchDragActive) CancelWorkbenchDrag();
            RectTransform lifted = null;
            if (kind == 0 && fromIndex >= 0 && fromIndex < _workbenchNodeRects.Count)
                lifted = _workbenchNodeRects[fromIndex];
            else if (kind == 1 && nodeIndex >= 0 && nodeIndex < _workbenchNodeRects.Count)
                lifted = _workbenchNodeRects[nodeIndex];
            else if (kind == 2 && fromIndex >= 0 && fromIndex < _workbenchEndingRects.Count)
                lifted = _workbenchEndingRects[fromIndex];
            if (lifted == null) return false;
            _workbenchDragActive = true;
            _workbenchDragKind = kind;
            _workbenchDragNodeIndex = nodeIndex;
            _workbenchDragFromIndex = fromIndex;
            _workbenchDragTargetIndex = fromIndex;
            _workbenchDragAfter = false;
            _workbenchDragLiftedGo = lifted.gameObject;
            _workbenchDragLiftedScale = lifted.localScale;
            lifted.localScale = _workbenchDragLiftedScale * 1.02f;
            _workbenchDragShadow = lifted.gameObject.AddComponent<Shadow>();
            _workbenchDragShadow.effectColor = new Color(0f, 0f, 0f, 0.55f);
            _workbenchDragShadow.effectDistance = new Vector2(4f, -4f);
            EnsureWorkbenchDragLine();
            UpdateWorkbenchDrag(screenPosition, null);
            Debug.Log("CI_WORKBENCH dragStart kind=" + kind + " from=" + fromIndex + " node=" + nodeIndex);
            return true;
        }

        public void UpdateWorkbenchDrag(Vector2 screenPosition, Camera cam)
        {
            if (!_workbenchDragActive || _workbenchContent == null) return;
            _workbenchDragPointerScreen = screenPosition;
            _workbenchDragPointerCamera = cam;
            _workbenchDragHasPointer = true;
            Vector2 local;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_workbenchContent, screenPosition, cam, out local))
                return;
            var topOffset = -local.y;
            _workbenchDragTargetIndex = -1;
            _workbenchDragAfter = false;
            float lineTop = 0f;
            if (_workbenchDragKind == 0)
            {
                float bestDistance = float.MaxValue;
                for (var i = 0; i < _workbenchDraft.Nodes.Count; i++)
                {
                    var id = _workbenchDraft.Nodes[i].Id ?? string.Empty;
                    float top, height;
                    if (!_workbenchCardTops.TryGetValue(id, out top)) continue;
                    if (!_workbenchNodeHeights.TryGetValue(id, out height)) height = 90f;
                    if (topOffset >= top && topOffset <= top + height)
                    {
                        _workbenchDragTargetIndex = i;
                        _workbenchDragAfter = topOffset > top + height * 0.5f;
                        lineTop = _workbenchDragAfter ? top + height : top;
                        break;
                    }
                    var distance = Mathf.Abs(topOffset - (top + height * 0.5f));
                    if (distance < bestDistance)
                    {
                        bestDistance = distance;
                        _workbenchDragTargetIndex = i;
                        _workbenchDragAfter = topOffset > top + height * 0.5f;
                        lineTop = _workbenchDragAfter ? top + height : top;
                    }
                }
                SetWorkbenchDragHighlight(_workbenchDragTargetIndex >= 0 && _workbenchDragTargetIndex < _workbenchNodeRects.Count
                    ? _workbenchNodeRects[_workbenchDragTargetIndex] : null);
            }
            else if (_workbenchDragKind == 1)
            {
                float bestDistance = float.MaxValue;
                for (var i = 0; i < _workbenchChoiceBands.Count; i++)
                {
                    var band = _workbenchChoiceBands[i];
                    if (band.NodeIndex != _workbenchDragNodeIndex) continue;
                    if (topOffset >= band.Top && topOffset <= band.Top + band.Height)
                    {
                        _workbenchDragTargetIndex = band.ChoiceIndex;
                        _workbenchDragAfter = topOffset > band.Top + band.Height * 0.5f;
                        lineTop = _workbenchDragAfter ? band.Top + band.Height : band.Top;
                        break;
                    }
                    var distance = Mathf.Abs(topOffset - (band.Top + band.Height * 0.5f));
                    if (distance < bestDistance)
                    {
                        bestDistance = distance;
                        _workbenchDragTargetIndex = band.ChoiceIndex;
                        _workbenchDragAfter = topOffset > band.Top + band.Height * 0.5f;
                        lineTop = _workbenchDragAfter ? band.Top + band.Height : band.Top;
                    }
                }
                SetWorkbenchDragHighlight(_workbenchDragNodeIndex >= 0 && _workbenchDragNodeIndex < _workbenchNodeRects.Count
                    ? _workbenchNodeRects[_workbenchDragNodeIndex] : null);
            }
            else if (_workbenchDragKind == 2)
            {
                float bestDistance = float.MaxValue;
                for (var i = 0; i < _workbenchEndingTops.Count; i++)
                {
                    var top = _workbenchEndingTops[i];
                    var height = i < _workbenchEndingHeights.Count ? _workbenchEndingHeights[i] : 90f;
                    if (topOffset >= top && topOffset <= top + height)
                    {
                        _workbenchDragTargetIndex = i;
                        _workbenchDragAfter = topOffset > top + height * 0.5f;
                        lineTop = _workbenchDragAfter ? top + height : top;
                        break;
                    }
                    var distance = Mathf.Abs(topOffset - (top + height * 0.5f));
                    if (distance < bestDistance)
                    {
                        bestDistance = distance;
                        _workbenchDragTargetIndex = i;
                        _workbenchDragAfter = topOffset > top + height * 0.5f;
                        lineTop = _workbenchDragAfter ? top + height : top;
                    }
                }
                SetWorkbenchDragHighlight(_workbenchDragTargetIndex >= 0 && _workbenchDragTargetIndex < _workbenchEndingRects.Count
                    ? _workbenchEndingRects[_workbenchDragTargetIndex] : null);
            }
            if (_workbenchDragLine != null && _workbenchDragTargetIndex >= 0)
            {
                _workbenchDragLine.SetActive(true);
                var rect = (RectTransform)_workbenchDragLine.transform;
                rect.offsetMin = new Vector2(24f, -(lineTop + 5f));
                rect.offsetMax = new Vector2(-24f, -lineTop);
            }
            else if (_workbenchDragLine != null)
            {
                _workbenchDragLine.SetActive(false);
            }
        }

        private void UpdateWorkbenchDragEdgeScroll(float deltaTime)
        {
            if (!_workbenchDragActive || !_workbenchDragHasPointer || _workbenchScroll == null
                || _workbenchContent == null || deltaTime <= 0f) return;
            var viewport = _workbenchScroll.viewport != null ? _workbenchScroll.viewport : _workbenchViewport;
            if (viewport == null) return;
            Vector2 local;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(viewport,
                    _workbenchDragPointerScreen, _workbenchDragPointerCamera, out local)) return;
            var rect = viewport.rect;
            if (rect.height <= 1f) return;
            var edge = Mathf.Min(72f, rect.height * 0.18f);
            var dir = 0f;
            var strength = 0f;
            if (local.y > rect.yMax - edge)
            {
                dir = 1f;
                strength = Mathf.InverseLerp(rect.yMax - edge, rect.yMax, local.y);
            }
            else if (local.y < rect.yMin + edge)
            {
                dir = -1f;
                strength = Mathf.InverseLerp(rect.yMin + edge, rect.yMin, local.y);
            }
            if (Mathf.Abs(dir) < 0.001f) return;
            var range = _workbenchContent.rect.height - rect.height;
            if (range <= 1f) return;
            var speed = Mathf.Lerp(180f, 900f, Mathf.Clamp01(strength));
            var current = _workbenchScroll.verticalNormalizedPosition;
            var next = Mathf.Clamp01(current + dir * speed * deltaTime / range);
            if (Mathf.Abs(next - current) < 0.00001f) return;
            _workbenchScroll.verticalNormalizedPosition = next;
            UpdateWorkbenchDrag(_workbenchDragPointerScreen, _workbenchDragPointerCamera);
        }

        public Vector2 WorkbenchDragScreenPointForTest(float viewportFractionFromBottom)
        {
            if (_workbenchScroll == null || _workbenchScroll.viewport == null) return Vector2.zero;
            var vp = _workbenchScroll.viewport;
            var rect = vp.rect;
            var local = new Vector2(rect.center.x,
                rect.yMin + rect.height * Mathf.Clamp01(viewportFractionFromBottom));
            var canvas = vp.GetComponentInParent<Canvas>();
            var cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? canvas.worldCamera : null;
            return RectTransformUtility.WorldToScreenPoint(cam, vp.TransformPoint(local));
        }

        public void WorkbenchDragEdgeScrollForTest(float deltaSeconds)
        {
            UpdateWorkbenchDragEdgeScroll(deltaSeconds);
        }

        public void EndWorkbenchDrag(bool commit)
        {
            if (!_workbenchDragActive)
            {
                CancelWorkbenchDrag();
                return;
            }
            var kind = _workbenchDragKind;
            var nodeIndex = _workbenchDragNodeIndex;
            var from = _workbenchDragFromIndex;
            var target = _workbenchDragTargetIndex;
            var after = _workbenchDragAfter;
            _workbenchDragActive = false;
            _workbenchDragHasPointer = false;
            RestoreWorkbenchDragVisuals();
            if (commit && target >= 0) CompleteWorkbenchDrag(kind, from, nodeIndex, target, after);
        }

        public void CancelWorkbenchDrag()
        {
            _workbenchDragActive = false;
            _workbenchDragHasPointer = false;
            _workbenchDragTargetIndex = -1;
            RestoreWorkbenchDragVisuals();
        }

        private void RestoreWorkbenchDragVisuals()
        {
            if (_workbenchDragLine != null) _workbenchDragLine.SetActive(false);
            if (_workbenchDragHighlightImage != null)
            {
                _workbenchDragHighlightImage.color = _workbenchDragHighlightColor;
                _workbenchDragHighlightImage = null;
                _workbenchDragHighlightGo = null;
            }
            if (_workbenchDragShadow != null)
            {
                DestroyObject(_workbenchDragShadow);
                _workbenchDragShadow = null;
            }
            if (_workbenchDragLiftedGo != null)
            {
                _workbenchDragLiftedGo.transform.localScale = _workbenchDragLiftedScale;
                _workbenchDragLiftedGo = null;
            }
        }

        private void SetWorkbenchDragHighlight(RectTransform rect)
        {
            if (rect == null)
            {
                if (_workbenchDragHighlightImage != null)
                {
                    _workbenchDragHighlightImage.color = _workbenchDragHighlightColor;
                    _workbenchDragHighlightImage = null;
                    _workbenchDragHighlightGo = null;
                }
                return;
            }
            if (_workbenchDragHighlightGo == rect.gameObject) return;
            if (_workbenchDragHighlightImage != null)
            {
                _workbenchDragHighlightImage.color = _workbenchDragHighlightColor;
            }
            var image = rect.GetComponent<Image>();
            if (image == null) return;
            _workbenchDragHighlightGo = rect.gameObject;
            _workbenchDragHighlightImage = image;
            _workbenchDragHighlightColor = image.color;
            image.color = new Color(0.15f, 0.22f, 0.34f, 0.98f);
        }

        private void EnsureWorkbenchDragLine()
        {
            if (_workbenchDragLine != null || _workbenchContent == null) return;
            _workbenchDragLine = new GameObject("WbDragLine", typeof(RectTransform), typeof(Image));
            _workbenchDragLine.transform.SetParent(_workbenchContent, false);
            var rect = (RectTransform)_workbenchDragLine.transform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.sizeDelta = new Vector2(-48f, 5f);
            rect.anchoredPosition = Vector2.zero;
            var image = _workbenchDragLine.GetComponent<Image>();
            image.color = new Color(0.42f, 0.72f, 1f, 0.98f);
            image.raycastTarget = false;
            _workbenchDragLine.SetActive(false);
        }

        private void CompleteWorkbenchDrag(int kind, int fromIndex, int nodeIndex, int targetIndex, bool after)
        {
            if (_workbenchDraft == null) return;
            var changed = false;
            if (kind == 0)
            {
                var list = _workbenchDraft.Nodes;
                var insert = ComputeDropIndex(fromIndex, targetIndex, after, list.Count);
                if (insert >= 0 && insert != fromIndex)
                {
                    PushWorkbenchUndo();
                    var item = list[fromIndex];
                    list.RemoveAt(fromIndex);
                    list.Insert(Mathf.Clamp(insert, 0, list.Count), item);
                    changed = true;
                }
            }
            else if (kind == 1)
            {
                if (nodeIndex < 0 || nodeIndex >= _workbenchDraft.Nodes.Count) return;
                var list = _workbenchDraft.Nodes[nodeIndex].Choices;
                var insert = ComputeDropIndex(fromIndex, targetIndex, after, list.Count);
                if (insert >= 0 && insert != fromIndex)
                {
                    PushWorkbenchUndo();
                    var item = list[fromIndex];
                    list.RemoveAt(fromIndex);
                    list.Insert(Mathf.Clamp(insert, 0, list.Count), item);
                    changed = true;
                }
            }
            else if (kind == 2)
            {
                var list = _workbenchDraft.Endings;
                var insert = ComputeDropIndex(fromIndex, targetIndex, after, list.Count);
                if (insert >= 0 && insert != fromIndex)
                {
                    PushWorkbenchUndo();
                    var item = list[fromIndex];
                    list.RemoveAt(fromIndex);
                    list.Insert(Mathf.Clamp(insert, 0, list.Count), item);
                    changed = true;
                }
            }
            if (!changed) return;
            MarkWorkbenchDirty();
            ValidateWorkbenchNow();
            RebuildWorkbenchCards(true);
            Debug.Log("CI_WORKBENCH dragDrop kind=" + kind + " from=" + fromIndex + " target=" + targetIndex
                + " after=" + after);
        }

        private static int ComputeDropIndex(int fromIndex, int targetIndex, bool after, int count)
        {
            if (fromIndex < 0 || fromIndex >= count || targetIndex < 0 || targetIndex >= count) return -1;
            if (fromIndex == targetIndex) return fromIndex;
            var insert = after ? targetIndex + 1 : targetIndex;
            if (fromIndex < insert) insert--;
            if (insert < 0) insert = 0;
            if (insert > count - 1) insert = count - 1;
            return insert;
        }
    }
}
