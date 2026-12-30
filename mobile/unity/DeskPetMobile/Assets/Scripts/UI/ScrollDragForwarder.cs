using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DeskPet.UI
{
    /// <summary>卡片拖拽层：直接拖动 ScrollRect 内容，避免依赖子控件的手势转发。</summary>
    [DisallowMultipleComponent]
    public sealed class ScrollDragForwarder : MonoBehaviour,
        IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        private ScrollRect _scroll;
        private Vector2 _startContent;
        private float _accumY;
        private Canvas _canvas;

        public void Configure(ScrollRect scroll)
        {
            _scroll = scroll;
            _canvas = GetComponentInParent<Canvas>();
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (_scroll == null || _scroll.content == null)
            {
                return;
            }

            _startContent = _scroll.content.anchoredPosition;
            _accumY = 0f;
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (_scroll == null || _scroll.content == null || _scroll.viewport == null)
            {
                return;
            }

            var scale = _canvas != null && _canvas.scaleFactor > 0.0001f ? _canvas.scaleFactor : 1f;
            _accumY += eventData.delta.y / scale;

            var content = _scroll.content;
            var max = Mathf.Max(0f, content.rect.height - _scroll.viewport.rect.height);
            var y = Mathf.Clamp(_startContent.y + _accumY, 0f, max);
            content.anchoredPosition = new Vector2(content.anchoredPosition.x, y);
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            if (_scroll != null && _scroll.content != null)
            {
                Debug.Log("CI_SCROLL y=" + _scroll.content.anchoredPosition.y.ToString("F0")
                    + " h=" + _scroll.content.rect.height.ToString("F0")
                    + " vp=" + (_scroll.viewport != null ? _scroll.viewport.rect.height.ToString("F0") : "?"));
            }
        }
    }
}
