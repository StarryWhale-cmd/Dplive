using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DeskPet
{
    /// <summary>
    /// 聊天设置右侧辅助滑杆：不依赖 Scrollbar 命中区，手指在轨道任意位置按下/拖动即可控制设置滚动，
    /// 避免输入框/会话列表消费触摸后无法上下滑动。
    /// </summary>
    public sealed class ChatSettingsScrollRail : MonoBehaviour,
        IPointerDownHandler, IPointerUpHandler, IBeginDragHandler, IEndDragHandler, IDragHandler
    {
        private ScrollRect _scroll;
        private RectTransform _track;
        private RectTransform _handle;
        private bool _dragging;

        public ScrollRect Scroll
        {
            get { return _scroll; }
        }

        public RectTransform Handle
        {
            get { return _handle; }
        }

        public void Configure(ScrollRect scroll, RectTransform track, RectTransform handle)
        {
            if (_scroll != null)
            {
                _scroll.onValueChanged.RemoveListener(OnScrollChanged);
            }

            _scroll = scroll;
            _track = track;
            _handle = handle;
            if (_scroll != null)
            {
                _scroll.onValueChanged.AddListener(OnScrollChanged);
            }

            RefreshHandle();
        }

        private void OnDestroy()
        {
            if (_scroll != null)
            {
                _scroll.onValueChanged.RemoveListener(OnScrollChanged);
            }
        }

        private void LateUpdate()
        {
            if (!_dragging)
            {
                RefreshHandle();
            }
        }

        private void OnScrollChanged(Vector2 position)
        {
            RefreshHandle();
        }

        public void RefreshHandle()
        {
            if (_scroll == null || _handle == null)
            {
                return;
            }

            var ratio = ContentRatio();
            var normalized = Mathf.Clamp01(_scroll.verticalNormalizedPosition);
            var low = normalized * (1f - ratio);
            _handle.anchorMin = new Vector2(0f, low);
            _handle.anchorMax = new Vector2(1f, low + ratio);
            _handle.offsetMin = Vector2.zero;
            _handle.offsetMax = Vector2.zero;
        }

        private float ContentRatio()
        {
            if (_scroll == null || _scroll.content == null || _scroll.viewport == null)
            {
                return 1f;
            }

            var contentHeight = _scroll.content.rect.height;
            var viewportHeight = _scroll.viewport.rect.height;
            if (contentHeight <= 0.5f || viewportHeight <= 0.5f)
            {
                return 1f;
            }

            return Mathf.Clamp01(viewportHeight / contentHeight);
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData == null || eventData.button != PointerEventData.InputButton.Left)
            {
                return;
            }

            _dragging = true;
            ApplyPointer(eventData);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            _dragging = false;
            RefreshHandle();
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            OnDrag(eventData);
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            _dragging = false;
            RefreshHandle();
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (eventData == null || eventData.button != PointerEventData.InputButton.Left)
            {
                return;
            }

            _dragging = true;
            ApplyPointer(eventData);
        }

        private void ApplyPointer(PointerEventData eventData)
        {
            if (_scroll == null || _track == null)
            {
                return;
            }

            Vector2 local;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    _track, eventData.position, eventData.pressEventCamera, out local))
            {
                return;
            }

            var rect = _track.rect;
            var trackHeight = Mathf.Max(1f, rect.height);
            var ratio = ContentRatio();
            var handleHeight = trackHeight * ratio;
            var usable = trackHeight - handleHeight;
            if (usable <= 0.5f)
            {
                RefreshHandle();
                return;
            }

            var y = local.y - rect.yMin;
            var value = Mathf.Clamp01((y - handleHeight * 0.5f) / usable);
            _scroll.StopMovement();
            _scroll.verticalNormalizedPosition = value;
            RefreshHandle();
        }
    }
}
