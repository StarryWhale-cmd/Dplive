using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace DeskPet
{
    public sealed class ChatInputTouchHandler : MonoBehaviour, IPointerDownHandler, IPointerUpHandler,
        IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        private Action<PointerEventData> _onDown;
        private Action<PointerEventData> _onDrag;
        private Action<PointerEventData> _onUp;
        private Action _onLongPress;
        private bool _pressed;
        private bool _moved;
        private bool _longFired;
        private Vector2 _downPos;
        private float _downAt;

        public void Configure(Action<PointerEventData> onDown, Action<PointerEventData> onDrag,
            Action<PointerEventData> onUp, Action onLongPress)
        {
            _onDown = onDown;
            _onDrag = onDrag;
            _onUp = onUp;
            _onLongPress = onLongPress;
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            _pressed = true;
            _moved = false;
            _longFired = false;
            _downPos = eventData.position;
            _downAt = Time.unscaledTime;
            if (_onDown != null) _onDown(eventData);
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            TrackMove(eventData.position);
        }

        public void OnDrag(PointerEventData eventData)
        {
            TrackMove(eventData.position);
            if (_onDrag != null) _onDrag(eventData);
        }

        public void OnEndDrag(PointerEventData eventData)
        {
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            _pressed = false;
            if (!_longFired && _onUp != null) _onUp(eventData);
        }

        private void TrackMove(Vector2 position)
        {
            if (Vector2.Distance(position, _downPos) > 12f)
            {
                _moved = true;
            }
        }

        private void Update()
        {
            if (!_pressed || _moved || _longFired) return;
            if (Time.unscaledTime - _downAt < 0.45f) return;
            _longFired = true;
            _pressed = false;
            if (_onLongPress != null) _onLongPress();
        }

        private void OnDisable()
        {
            _pressed = false;
            _moved = false;
            _longFired = false;
        }

        public void ForceLongPressForTest()
        {
            if (_longFired) return;
            _longFired = true;
            if (_onLongPress != null) _onLongPress();
        }

        public void CancelPressForTest()
        {
            _pressed = false;
        }
    }
}
