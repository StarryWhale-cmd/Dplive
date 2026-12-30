using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DeskPet
{
    /// <summary>
    /// 发送按钮在 pointerDown 立即触发，避免输入框失焦/键盘收起导致输入栏移动、pointerUp 落空而吞掉点击。
    /// </summary>
    public sealed class ChatSendPointer : MonoBehaviour, IPointerDownHandler
    {
        private Button _button;
        private Action _onPress;

        public void Configure(Button button, Action onPress)
        {
            _button = button;
            _onPress = onPress;
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (_button != null && !_button.interactable)
            {
                return;
            }

            var press = _onPress;
            if (press != null)
            {
                press();
            }
        }
    }
}
