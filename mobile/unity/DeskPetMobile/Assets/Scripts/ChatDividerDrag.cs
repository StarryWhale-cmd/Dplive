using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace DeskPet
{
    /// <summary>聊天分区线拖动 + 双击恢复默认：只把指针位移交给 ChatPanel，不触碰模型。</summary>
    public sealed class ChatDividerDrag : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
    {
        private RectTransform _parent;
        private Vector2 _lastLocal;
        private bool _dragging;
        private float _lastDownAt = -10f;
        private Vector2 _lastDownLocal;

        public Action DragStart;
        public Action<float> DragDeltaY;
        public Action DragEnd;
        public Action DoubleTap;

        public void Configure(RectTransform parent)
        {
            _parent = parent;
        }

        private bool TryLocal(PointerEventData eventData, out Vector2 local)
        {
            local = Vector2.zero;
            var rect = _parent != null ? _parent : transform.parent as RectTransform;
            if (rect == null)
            {
                return false;
            }

            return RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, eventData.position,
                eventData.pressEventCamera, out local);
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            Vector2 local;
            if (!TryLocal(eventData, out local))
            {
                local = Vector2.zero;
            }

            var now = Time.unscaledTime;
            if (now - _lastDownAt <= 0.35f && (local - _lastDownLocal).sqrMagnitude < 3600f)
            {
                _lastDownAt = -10f;
                _dragging = false;
                var handler = DoubleTap;
                if (handler != null)
                {
                    handler();
                }

                return;
            }

            _lastDownAt = now;
            _lastDownLocal = local;
            _lastLocal = local;
            _dragging = true;
            var startHandler = DragStart;
            if (startHandler != null)
            {
                startHandler();
            }
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (!_dragging)
            {
                return;
            }

            Vector2 local;
            if (!TryLocal(eventData, out local))
            {
                return;
            }

            var deltaY = local.y - _lastLocal.y;
            _lastLocal = local;
            if (Mathf.Abs(deltaY) > 0.0001f)
            {
                var handler = DragDeltaY;
                if (handler != null)
                {
                    handler(deltaY);
                }
            }
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (!_dragging)
            {
                return;
            }

            _dragging = false;
            var handler = DragEnd;
            if (handler != null)
            {
                handler();
            }
        }

        public void CancelDrag()
        {
            if (!_dragging)
            {
                return;
            }

            _dragging = false;
            var handler = DragEnd;
            if (handler != null)
            {
                handler();
            }
        }
    }
}
