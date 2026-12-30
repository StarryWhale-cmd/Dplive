using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DeskPet
{
    public static class UiPointerGuard
    {
        private static readonly List<RaycastResult> Hits = new List<RaycastResult>();
        private static PointerEventData _data;
        private static EventSystem _dataEventSystem;

        public static bool IsPointerOverBlockingUi(Vector2 screenPosition)
        {
            var eventSystem = EventSystem.current;
            if (eventSystem != null)
            {
                if (_data == null || _dataEventSystem != eventSystem)
                {
                    _data = new PointerEventData(eventSystem);
                    _dataEventSystem = eventSystem;
                }
                _data.position = screenPosition;
                Hits.Clear();
                eventSystem.RaycastAll(_data, Hits);
                if (Hits.Count > 0) return true;
                if (Application.isPlaying) return false;
            }

            var graphics = Object.FindObjectsOfType<Graphic>();
            for (var i = 0; i < graphics.Length; i++)
            {
                var graphic = graphics[i];
                if (graphic == null || !graphic.isActiveAndEnabled || !graphic.raycastTarget) continue;
                var canvas = graphic.canvas;
                if (canvas == null) continue;
                var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay
                    ? null : canvas.worldCamera;
                if (RectTransformUtility.RectangleContainsScreenPoint(
                        graphic.rectTransform, screenPosition, camera))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
