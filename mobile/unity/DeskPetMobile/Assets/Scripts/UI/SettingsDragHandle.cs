using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace DeskPet
{
    /// <summary>剧场设置面板标题栏拖拽：按 Canvas 缩放换算 anchoredPosition，松手回调保存位置。</summary>
    public sealed class SettingsDragHandle : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        public RectTransform target;
        public Canvas canvas;
        public Action onMoved;
        public Action onEnd;

        public void OnBeginDrag(PointerEventData eventData)
        {
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (target == null) return;
            if (canvas == null) canvas = GetComponentInParent<Canvas>();
            var scale = canvas != null && canvas.scaleFactor > 0.001f ? canvas.scaleFactor : 1f;
            target.anchoredPosition = target.anchoredPosition + eventData.delta / scale;
            if (onMoved != null) onMoved();
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            if (onEnd != null) onEnd();
        }
    }
}
