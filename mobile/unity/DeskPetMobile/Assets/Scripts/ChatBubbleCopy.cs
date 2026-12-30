using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace DeskPet
{
    public sealed class ChatBubbleCopy : MonoBehaviour, IPointerDownHandler, IPointerUpHandler
    {
        private Action<Vector2> _onLongPress;
        private bool _pressed;
        private bool _moved;
        private bool _longFired;
        private Vector2 _downPos;
        private float _downAt;

        public void Configure(Action<Vector2> onLongPress)
        {
            _onLongPress = onLongPress;
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            _pressed = true;
            _moved = false;
            _longFired = false;
            _downPos = eventData.position;
            _downAt = Time.unscaledTime;
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            _pressed = false;
        }

        private void Update()
        {
            if (!_pressed || _longFired) return;
            if (!InternalPointerDown())
            {
                _pressed = false;
                return;
            }

            if (InternalPointerPosition(out var position)
                && Vector2.Distance(position, _downPos) > 16f)
            {
                _moved = true;
            }

            if (_moved) return;
            if (Time.unscaledTime - _downAt < 0.45f) return;
            _longFired = true;
            _pressed = false;
            if (_onLongPress != null) _onLongPress(_downPos);
        }

        private static bool InternalPointerDown()
        {
            if (Input.touchCount > 0)
            {
                var phase = Input.GetTouch(0).phase;
                return phase != TouchPhase.Ended && phase != TouchPhase.Canceled;
            }

            return Input.GetMouseButton(0);
        }

        private static bool InternalPointerPosition(out Vector2 position)
        {
            if (Input.touchCount > 0)
            {
                position = Input.GetTouch(0).position;
                return true;
            }

            position = Input.mousePosition;
            return true;
        }

        private void OnDisable()
        {
            _pressed = false;
        }

        public void ForceLongPressForTest()
        {
            if (_longFired) return;
            _longFired = true;
            _pressed = false;
            if (_onLongPress != null) _onLongPress(_downPos);
        }

        public void CancelPressForTest()
        {
            _pressed = false;
        }
    }
}
