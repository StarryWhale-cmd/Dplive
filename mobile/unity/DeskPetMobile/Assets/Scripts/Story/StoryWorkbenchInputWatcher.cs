using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DeskPet.Story
{
    /// <summary>工作台文本输入框：用原文本坐标落光标/拖选，并把选区交给工作台缓存与键盘工具栏。</summary>
    public sealed class StoryWorkbenchInputWatcher : MonoBehaviour,
        IPointerDownHandler, IDragHandler, IPointerUpHandler, ISelectHandler
    {
        public InputField Input;
        public Action<InputField> OnCapture;
        public Action<InputField> OnInteract;

        private int _pendingAnchor = -1;
        private int _pendingFocus = -1;
        private int _pointerAnchor;
        private bool _preserveSelection;
        private bool _pointerDragged;

        public void Configure(InputField input, Action<InputField> onCapture, Action<InputField> onInteract = null)
        {
            Input = input;
            OnCapture = onCapture;
            OnInteract = onInteract;
        }

        private void OnDestroy()
        {
            Input = null;
            OnCapture = null;
            OnInteract = null;
        }

        private void Interact()
        {
            if (Input != null && OnInteract != null) OnInteract(Input);
        }

        private void Update()
        {
            if (Input == null) return;
            if (_pendingFocus >= 0 && Input.isFocused)
            {
                InputCaretMapping.ApplySelection(Input, _pendingAnchor, _pendingFocus);
                _pendingAnchor = -1;
                _pendingFocus = -1;
                Capture();
            }
            if (Input.isFocused) Capture();
        }

        private void Capture()
        {
            if (Input != null && OnCapture != null) OnCapture(Input);
        }

        public void OnSelect(BaseEventData eventData)
        {
            Capture();
            Interact();
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (Input == null) return;
            Interact();
            var text = Input.text ?? string.Empty;
            var index = Mathf.Clamp(InputCaretMapping.GetCaretIndexAtScreen(Input, eventData.position), 0, text.Length);
            var start = Mathf.Clamp(Mathf.Min(Input.selectionAnchorPosition, Input.selectionFocusPosition), 0, text.Length);
            var end = Mathf.Clamp(Mathf.Max(Input.selectionAnchorPosition, Input.selectionFocusPosition), 0, text.Length);
            _pointerDragged = false;
            _preserveSelection = end > start && IsPointInsideSelection(eventData.position, start, end);
            if (_preserveSelection)
            {
                _pointerAnchor = Input.selectionAnchorPosition;
                if (!Input.isFocused)
                {
                    _pendingAnchor = start;
                    _pendingFocus = end;
                    FocusInput();
                }
                Capture();
                return;
            }

            _pointerAnchor = index;
            InputCaretMapping.ApplySelection(Input, index, index);
            if (!Input.isFocused)
            {
                _pendingAnchor = index;
                _pendingFocus = index;
                FocusInput();
            }
            else
            {
                _pendingAnchor = -1;
                _pendingFocus = -1;
            }
            Capture();
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (Input == null) return;
            Interact();
            var text = Input.text ?? string.Empty;
            var index = Mathf.Clamp(InputCaretMapping.GetCaretIndexAtScreen(Input, eventData.position), 0, text.Length);
            _pointerDragged = true;
            InputCaretMapping.ApplySelection(Input, _pointerAnchor, index);
            if (!Input.isFocused)
            {
                _pendingAnchor = _pointerAnchor;
                _pendingFocus = index;
            }
            Capture();
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (Input == null) return;
            Interact();
            if (_preserveSelection && !_pointerDragged)
            {
                InputCaretMapping.ApplySelection(Input, _pendingAnchor >= 0 ? _pendingAnchor : Input.selectionAnchorPosition,
                    _pendingFocus >= 0 ? _pendingFocus : Input.selectionFocusPosition);
            }
            _preserveSelection = false;
            _pointerDragged = false;
            Capture();
        }

        private void FocusInput()
        {
            if (Input == null) return;
            Input.Select();
            Input.ActivateInputField();
        }

        private bool IsPointInsideSelection(Vector2 screenPosition, int start, int end)
        {
            if (Input == null || Input.textComponent == null || end <= start) return false;
            var textComponent = Input.textComponent;
            var canvas = textComponent.canvas;
            var camera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? canvas.worldCamera : null;
            Vector2 local;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(textComponent.rectTransform,
                    screenPosition, camera, out local))
            {
                return false;
            }

            var shown = textComponent.text ?? string.Empty;
            var full = Input.text ?? string.Empty;
            var baseIndex = 0;
            if (shown.Length > 0 && full.Length > shown.Length)
            {
                var found = full.IndexOf(shown, StringComparison.Ordinal);
                if (found >= 0) baseIndex = found;
            }

            var generator = textComponent.cachedTextGenerator;
            if (generator == null || generator.characterCountVisible == 0) return false;
            var characters = generator.characters;
            if (characters == null || characters.Count == 0) return false;
            var visibleCount = Mathf.Min(generator.characterCountVisible, characters.Count);
            var localStart = Mathf.Clamp(start - baseIndex, 0, visibleCount - 1);
            var localEnd = Mathf.Clamp(end - baseIndex, 1, visibleCount);
            var pixelsPerUnit = Mathf.Max(0.01f, textComponent.pixelsPerUnit);
            var first = characters[localStart];
            var last = characters[localEnd - 1];
            var minX = first.cursorPos.x / pixelsPerUnit;
            var maxX = (last.cursorPos.x + last.charWidth) / pixelsPerUnit;
            if (local.x <= minX + 0.5f || local.x >= maxX - 0.5f) return false;
            if (Input.lineType != InputField.LineType.SingleLine)
            {
                var startLine = InputCaretMapping.LineIndexForCharacter(generator, localStart);
                var endLine = InputCaretMapping.LineIndexForCharacter(generator,
                    Mathf.Clamp(localEnd - 1, 0, Mathf.Max(0, visibleCount - 1)));
                var lineHeight = InputCaretMapping.LineHeightLocal(textComponent);
                var maxY = textComponent.rectTransform.rect.yMax - startLine * lineHeight;
                var minY = textComponent.rectTransform.rect.yMax - (endLine + 1) * lineHeight;
                if (local.y < minY - 1f || local.y > maxY + 1f) return false;
            }
            return true;
        }

#if UNITY_EDITOR
        public bool IsPointInsideSelectionForTest(Vector2 screenPosition, int start, int end)
        {
            return IsPointInsideSelection(screenPosition, start, end);
        }
#endif
    }
}
