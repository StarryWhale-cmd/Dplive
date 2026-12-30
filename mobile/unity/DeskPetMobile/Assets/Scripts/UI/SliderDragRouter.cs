using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DeskPet.UI
{
    /// <summary>滑杆上的手势路由：横向=调值，纵向=滚卡片，避免卡片在滑杆上划不动；按下先不提交，判定方向后再写值/滚动。</summary>
    [DisallowMultipleComponent]
    public sealed class SliderDragRouter : MonoBehaviour,
        IPointerDownHandler, IPointerUpHandler, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        private const float DeadZone = 8f;

        private Slider _slider;
        private ScrollRect _scroll;
        private bool _pressed;
        private bool _began;
        private bool _decided;
        private bool _vertical;
        private bool _scrollBegun;
        private bool _sliderActive;
        private Vector2 _startPos;

        public void Configure(Slider slider, ScrollRect scroll)
        {
            _slider = slider;
            _scroll = scroll;
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData == null || eventData.button != PointerEventData.InputButton.Left)
            {
                return;
            }

            ResetState();
            _pressed = true;
            _startPos = eventData.position;
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (!_pressed)
            {
                _pressed = true;
                _startPos = eventData.pressPosition != Vector2.zero
                    ? eventData.pressPosition
                    : eventData.position;
            }

            _began = true;
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (!_pressed)
            {
                OnBeginDrag(eventData);
            }

            if (!_decided)
            {
                var delta = eventData.position - _startPos;
                if (delta.sqrMagnitude < DeadZone * DeadZone)
                {
                    return;
                }

                _decided = true;
                _vertical = Mathf.Abs(delta.y) > Mathf.Abs(delta.x);
                if (_vertical)
                {
                    if (_scroll != null)
                    {
                        _scroll.OnBeginDrag(eventData);
                        _scrollBegun = true;
                    }
                }
                else if (_slider != null && _slider.IsInteractable())
                {
                    _slider.OnPointerDown(eventData);
                    _sliderActive = true;
                    return;
                }
            }

            if (_vertical)
            {
                if (_scrollBegun)
                {
                    _scroll.OnDrag(eventData);
                }
            }
            else if (_sliderActive)
            {
                _slider.OnDrag(eventData);
            }
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            if (_scrollBegun && _scroll != null)
            {
                _scroll.OnEndDrag(eventData);
                _scrollBegun = false;
            }

            if (_sliderActive && _slider != null)
            {
                _slider.OnPointerUp(eventData);
                _sliderActive = false;
            }
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (_sliderActive && _slider != null)
            {
                _slider.OnPointerUp(eventData);
                _sliderActive = false;
            }
            else if (_pressed && !_decided && _slider != null && _slider.IsInteractable())
            {
                _slider.OnPointerDown(eventData);
                _slider.OnPointerUp(eventData);
            }

            if (_scrollBegun && _scroll != null)
            {
                _scroll.OnEndDrag(eventData);
            }

            ResetState();
        }

        private void ResetState()
        {
            _pressed = false;
            _began = false;
            _decided = false;
            _vertical = false;
            _scrollBegun = false;
            _sliderActive = false;
        }
    }
}
