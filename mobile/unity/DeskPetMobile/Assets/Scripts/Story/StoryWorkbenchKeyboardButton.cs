using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DeskPet.Story
{
    /// <summary>工作台键盘工具栏按钮：不接管 EventSystem 选中，避免点击时 InputField 失焦收起键盘。</summary>
    public sealed class StoryWorkbenchKeyboardButton : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerClickHandler
    {
        public Image Target;
        public Color NormalColor = Color.white;
        public Color PressedColor = Color.gray;
        public Action OnClick;

        public void Configure(Image target, Color normal, Color pressed, Action onClick)
        {
            Target = target;
            NormalColor = normal;
            PressedColor = pressed;
            OnClick = onClick;
            if (Target != null) Target.color = normal;
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (Target != null) Target.color = PressedColor;
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (Target != null) Target.color = NormalColor;
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (Target != null) Target.color = NormalColor;
            if (OnClick != null) OnClick();
        }

        public void InvokeForTest()
        {
            if (OnClick != null) OnClick();
        }
    }
}
