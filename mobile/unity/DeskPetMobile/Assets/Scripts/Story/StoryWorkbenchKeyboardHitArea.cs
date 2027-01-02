using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace DeskPet.Story
{
    /// <summary>工具栏点击代理：挂在当前 InputField 下，保持输入框选中/键盘不收起。</summary>
    public sealed class StoryWorkbenchKeyboardHitArea : MonoBehaviour, IPointerDownHandler, IPointerClickHandler
    {
        public Action<PointerEventData> OnClick;

        private void OnDestroy()
        {
            OnClick = null;
        }

        public void OnPointerDown(PointerEventData eventData)
        {
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (OnClick != null) OnClick(eventData);
        }
    }
}
