using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DeskPet.UI
{
    /// <summary>
    /// 窗口拖拽：按住标题栏拖动窗口（设置面板 / 弹出卡片共用）。
    /// 位置钳制在画布可见范围内，避免拖出屏幕后找不回来。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class WindowDrag : MonoBehaviour, IBeginDragHandler, IDragHandler
    {
        private RectTransform _target;
        private RectTransform _canvas;
        private Vector2 _startPosition;
        private Vector2 _startPointer;

        public void Configure(RectTransform target, RectTransform canvas)
        {
            _target = target;
            _canvas = canvas;
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (_target == null || _canvas == null)
            {
                return;
            }

            _startPosition = _target.anchoredPosition;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(
                _canvas, eventData.position, eventData.pressEventCamera, out _startPointer);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (_target == null || _canvas == null)
            {
                return;
            }

            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    _canvas, eventData.position, eventData.pressEventCamera, out var pointer))
            {
                return;
            }

            var position = _startPosition + (pointer - _startPointer);
            var half = _target.rect.size * _target.localScale.y * 0.5f;
            var canvasHalf = _canvas.rect.size * 0.5f;
            var maxX = Mathf.Max(0f, canvasHalf.x - half.x);
            var maxY = Mathf.Max(0f, canvasHalf.y - half.y);
            position.x = Mathf.Clamp(position.x, -maxX, maxX);
            position.y = Mathf.Clamp(position.y, -maxY, maxY);
            _target.anchoredPosition = position;
        }
    }

    /// <summary>
    /// 窗口缩放：按住右下角把手拖动（设置面板 / 弹出卡片共用），等比缩放 0.75~1.25。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class WindowResize : MonoBehaviour, IBeginDragHandler, IDragHandler
    {
        [SerializeField]
        private float _minScale = 0.75f;

        [SerializeField]
        private float _maxScale = 1.25f;

        private RectTransform _target;
        private float _startScale;
        private Vector2 _startPointer;

        public void Configure(RectTransform target, float minScale, float maxScale)
        {
            _target = target;
            _minScale = minScale;
            _maxScale = maxScale;
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (_target == null)
            {
                return;
            }

            _startScale = _target.localScale.x;
            _startPointer = eventData.position;
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (_target == null)
            {
                return;
            }

            // 把手在右下角：向右/向下拖 = 放大，向左/向上拖 = 缩小
            var delta = ((eventData.position.x - _startPointer.x)
                - (eventData.position.y - _startPointer.y)) * 0.5f;
            var scale = Mathf.Clamp(_startScale + (delta * 0.0015f), _minScale, _maxScale);
            _target.localScale = new Vector3(scale, scale, 1f);
        }
    }
}
