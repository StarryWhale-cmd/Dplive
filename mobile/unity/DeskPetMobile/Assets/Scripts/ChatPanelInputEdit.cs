using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DeskPet
{
    public sealed partial class ChatPanel
    {
        private const float InputMenuHeight = 100f;
        private const float InputMenuButtonWidth = 132f;
        private const float ToastSeconds = 1.6f;

        private RectTransform _inputMenuRoot;
        private Button _inputMenuCopyButton;
        private Button _inputMenuCutButton;
        private Button _inputMenuPasteButton;
        private RectTransform _toastRoot;
        private Text _toastText;
        private float _toastHideAt;
        private int _pendingCaretAnchor = -1;
        private int _pendingCaretFocus = -1;
        private int _inputPointerAnchor;
        private int _pendingTapCaret;
        private bool _preserveSelectionOnHold;
        private bool _inputPointerDragged;

        public bool IsInputMenuVisibleForTest
        {
            get { return _inputMenuRoot != null && _inputMenuRoot.gameObject.activeSelf; }
        }

        public bool IsToastVisibleForTest
        {
            get { return _toastRoot != null && _toastRoot.gameObject.activeSelf; }
        }

        public string ToastTextForTest
        {
            get { return _toastText != null ? _toastText.text : string.Empty; }
        }

        public Button InputMenuCopyButtonForTest { get { return _inputMenuCopyButton; } }
        public Button InputMenuCutButtonForTest { get { return _inputMenuCutButton; } }
        public Button InputMenuPasteButtonForTest { get { return _inputMenuPasteButton; } }

        public int InputCaretPositionForTest
        {
            get { return _inputField != null ? _inputField.caretPosition : 0; }
        }

        public int InputSelectionAnchorForTest
        {
            get { return _inputField != null ? _inputField.selectionAnchorPosition : 0; }
        }

        public int InputSelectionFocusForTest
        {
            get { return _inputField != null ? _inputField.selectionFocusPosition : 0; }
        }

        private void BuildInputEditingUi()
        {
            _inputMenuRoot = CreateRect(_inputField.transform, "InputEditMenu");
            _inputMenuRoot.anchorMin = new Vector2(0.5f, 0.5f);
            _inputMenuRoot.anchorMax = new Vector2(0.5f, 0.5f);
            _inputMenuRoot.pivot = new Vector2(0.5f, 0.5f);
            _inputMenuRoot.sizeDelta = new Vector2(436f, InputMenuHeight);
            var menuBg = _inputMenuRoot.gameObject.AddComponent<Image>();
            menuBg.sprite = UiSprites.RoundedRect(28, 2);
            menuBg.type = Image.Type.Sliced;
            menuBg.color = new Color(0.05f, 0.07f, 0.10f, 0.97f);
            menuBg.raycastTarget = true;

            _inputMenuCopyButton = CreateInputMenuButton("CopyButton", ChatTexts.Copy, 0);
            _inputMenuCutButton = CreateInputMenuButton("CutButton", ChatTexts.Cut, 1);
            _inputMenuPasteButton = CreateInputMenuButton("PasteButton", ChatTexts.Paste, 2);
            _inputMenuCopyButton.onClick.AddListener(() => CopyInputSelection());
            _inputMenuCutButton.onClick.AddListener(() => CutInputSelection());
            _inputMenuPasteButton.onClick.AddListener(() => PasteIntoInput());
            ConfigureMenuPress(_inputMenuCopyButton);
            ConfigureMenuPress(_inputMenuCutButton);
            ConfigureMenuPress(_inputMenuPasteButton);
            _inputMenuRoot.gameObject.SetActive(false);

            _toastRoot = CreateRect(_uiRoot, "ChatToast");
            _toastRoot.anchorMin = new Vector2(0.5f, 0f);
            _toastRoot.anchorMax = new Vector2(0.5f, 0f);
            _toastRoot.pivot = new Vector2(0.5f, 0f);
            _toastRoot.sizeDelta = new Vector2(240f, 64f);
            var toastBg = _toastRoot.gameObject.AddComponent<Image>();
            toastBg.sprite = UiSprites.RoundedRect(30, 2);
            toastBg.type = Image.Type.Sliced;
            toastBg.color = new Color(0.05f, 0.07f, 0.10f, 0.92f);
            toastBg.raycastTarget = false;
            _toastText = CreateUiText(_toastRoot, "Text", string.Empty, 28, TextMain,
                TextAnchor.MiddleCenter);
            Stretch(_toastText.rectTransform, 12f, -12f, 0f, 0f);
            _toastRoot.gameObject.SetActive(false);
        }

        private void ConfigureMenuPress(Button button)
        {
            if (button == null) return;
            button.enabled = false;
            var press = button.gameObject.AddComponent<ChatSendPointer>();
            press.Configure(button, () => button.onClick.Invoke());
        }

        private static void SetInputMenuButtonEnabled(Button button, bool enabled)
        {
            if (button == null) return;
            button.interactable = enabled;
            var image = button.GetComponent<Image>();
            if (image != null)
            {
                image.color = enabled
                    ? new Color(1f, 1f, 1f, 0.10f) : new Color(1f, 1f, 1f, 0.035f);
            }
        }

        private Button CreateInputMenuButton(string name, string label, int index)
        {
            var button = CreateUiButton(_inputMenuRoot, name, label, 28,
                new Color(1f, 1f, 1f, 0.10f));
            var rect = button.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0f, 0.5f);
            rect.anchorMax = new Vector2(0f, 0.5f);
            rect.pivot = new Vector2(0f, 0.5f);
            rect.sizeDelta = new Vector2(InputMenuButtonWidth, 76f);
            rect.anchoredPosition = new Vector2(12f + index * (InputMenuButtonWidth + 8f), 0f);
            return button;
        }

        private void UpdateInputEditingState()
        {
            if (_pendingCaretFocus >= 0 && _inputField != null && _inputField.isFocused)
            {
                var anchor = _pendingCaretAnchor;
                var focus = _pendingCaretFocus;
                _pendingCaretAnchor = -1;
                _pendingCaretFocus = -1;
                ApplyInputSelection(anchor, focus);
            }

            if (_toastRoot != null && _toastRoot.gameObject.activeSelf
                && Time.unscaledTime >= _toastHideAt)
            {
                _toastRoot.gameObject.SetActive(false);
            }
        }

        private void UpdateInputEditingLayout()
        {
            var y = (_inputBar != null ? _inputBar.anchoredPosition.y : 0f) + InputBarHeight + 10f;
            if (_inputMenuRoot != null && _inputBar != null && _inputField != null)
            {
                var fieldRect = _inputField.GetComponent<RectTransform>();
                var world = _inputBar.TransformPoint(
                    new Vector3(0f, InputBarHeight + 10f + InputMenuHeight * 0.5f, 0f));
                var local = fieldRect.InverseTransformPoint(world);
                _inputMenuRoot.anchoredPosition = new Vector2(
                    local.x, local.y - fieldRect.rect.height * 0.5f);
            }

            if (_toastRoot != null)
            {
                _toastRoot.anchoredPosition = new Vector2(0f, y);
            }
        }

        private void HandleInputPointerDown(PointerEventData eventData)
        {
            if (!_open || _inputField == null) return;
            HideInputContextMenu();
            var index = GetInputCaretIndexAtScreen(eventData.position);
            var start = GetInputSelectionStart();
            var end = GetInputSelectionEnd();
            _pendingTapCaret = index;
            _inputPointerDragged = false;
            _preserveSelectionOnHold = end > start
                && IsPointInsideInputSelection(eventData.position, start, end);
            if (_preserveSelectionOnHold)
            {
                _inputPointerAnchor = _inputField.selectionAnchorPosition;
                if (!_inputField.isFocused)
                {
                    _pendingCaretAnchor = start;
                    _pendingCaretFocus = end;
                    FocusChatInput();
                }
                return;
            }

            _inputPointerAnchor = index;
            ApplyInputSelection(index, index);
            if (!_inputField.isFocused)
            {
                _pendingCaretAnchor = index;
                _pendingCaretFocus = index;
                FocusChatInput();
            }
            else
            {
                _pendingCaretAnchor = -1;
                _pendingCaretFocus = -1;
            }
        }

        private void HandleInputPointerDrag(PointerEventData eventData)
        {
            if (!_open || _inputField == null) return;
            var index = GetInputCaretIndexAtScreen(eventData.position);
            _inputPointerDragged = true;
            ApplyInputSelection(_inputPointerAnchor, index);
            if (!_inputField.isFocused)
            {
                _pendingCaretAnchor = _inputPointerAnchor;
                _pendingCaretFocus = index;
            }
            else
            {
                _pendingCaretAnchor = -1;
                _pendingCaretFocus = -1;
            }
        }

        private void HandleInputPointerUp(PointerEventData eventData)
        {
            if (_preserveSelectionOnHold && !_inputPointerDragged)
            {
                ApplyInputSelection(_pendingTapCaret, _pendingTapCaret);
            }

            _preserveSelectionOnHold = false;
            _inputPointerDragged = false;
        }

        private bool IsPointInsideInputSelection(Vector2 screenPosition, int start, int end)
        {
            if (_inputField == null || _inputField.textComponent == null || end <= start) return false;
            var textComponent = _inputField.textComponent;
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
            var full = _inputField.text ?? string.Empty;
            var baseIndex = 0;
            if (shown.Length > 0 && full.Length > shown.Length)
            {
                var found = full.IndexOf(shown, StringComparison.Ordinal);
                if (found >= 0) baseIndex = found;
            }

            var generator = textComponent.cachedTextGenerator;
            if (generator == null || generator.characterCountVisible == 0) return false;
            var localStart = Mathf.Clamp(start - baseIndex, 0, generator.characterCountVisible - 1);
            var localEnd = Mathf.Clamp(end - baseIndex, 1, generator.characterCountVisible);
            var pixelsPerUnit = Mathf.Max(0.01f, textComponent.pixelsPerUnit);
            var first = generator.characters[localStart];
            var last = generator.characters[localEnd - 1];
            var minX = first.cursorPos.x / pixelsPerUnit;
            var maxX = (last.cursorPos.x + last.charWidth) / pixelsPerUnit;
            return local.x > minX + 0.5f && local.x < maxX - 0.5f;
        }

        private void ApplyInputSelection(int anchor, int focus)
        {
            InputCaretMapping.ApplySelection(_inputField, anchor, focus);
        }

        private int GetInputCaretIndexAtScreen(Vector2 screenPosition)
        {
            return InputCaretMapping.GetCaretIndexAtScreen(_inputField, screenPosition);
        }

        private int GetInputSelectionStart()
        {
            if (_inputField == null) return 0;
            return Mathf.Min(_inputField.selectionAnchorPosition, _inputField.selectionFocusPosition);
        }

        private int GetInputSelectionEnd()
        {
            if (_inputField == null) return 0;
            return Mathf.Max(_inputField.selectionAnchorPosition, _inputField.selectionFocusPosition);
        }

        public bool CopyInputSelection()
        {
            if (_inputField == null) return false;
            var text = _inputField.text ?? string.Empty;
            var start = Mathf.Clamp(GetInputSelectionStart(), 0, text.Length);
            var end = Mathf.Clamp(GetInputSelectionEnd(), 0, text.Length);
            if (end <= start) return false;
            var selected = text.Substring(start, end - start);
            if (selected.Length == 0) return false;
            UiClipboard.Copy(selected);
            HideInputContextMenu();
            ShowToast(ChatTexts.Copied);
            Debug.Log("CI_CHAT inputCopy len=" + selected.Length);
            return true;
        }

        public bool CutInputSelection()
        {
            if (_inputField == null) return false;
            var text = _inputField.text ?? string.Empty;
            var start = Mathf.Clamp(GetInputSelectionStart(), 0, text.Length);
            var end = Mathf.Clamp(GetInputSelectionEnd(), 0, text.Length);
            if (end <= start) return false;
            var selected = text.Substring(start, end - start);
            UiClipboard.Copy(selected);
            ReplaceInputSelection(string.Empty);
            HideInputContextMenu();
            ShowToast(ChatTexts.CutDone);
            Debug.Log("CI_CHAT inputCut len=" + selected.Length);
            return true;
        }

        public bool PasteIntoInput()
        {
            var clip = UiClipboard.Paste();
            if (string.IsNullOrEmpty(clip)) return false;
            var replaced = ReplaceInputSelection(clip);
            if (replaced)
            {
                HideInputContextMenu();
                Debug.Log("CI_CHAT inputPaste len=" + clip.Length);
            }
            return replaced;
        }

        public bool ReplaceInputSelection(string replacement)
        {
            if (_inputField == null) return false;
            var text = _inputField.text ?? string.Empty;
            var start = Mathf.Clamp(GetInputSelectionStart(), 0, text.Length);
            var end = Mathf.Clamp(GetInputSelectionEnd(), 0, text.Length);
            if (end < start) end = start;
            replacement = replacement ?? string.Empty;
            var newText = text.Substring(0, start) + replacement + text.Substring(end);
            _inputField.caretPosition = 0;
            _inputField.SetTextWithoutNotify(newText);
            _inputDraft = _inputField.text ?? string.Empty;
            var caret = Mathf.Clamp(start + replacement.Length, 0, _inputDraft.Length);
            _inputField.caretPosition = caret;
            _inputField.selectionAnchorPosition = caret;
            _inputField.selectionFocusPosition = caret;
            _inputField.ForceLabelUpdate();
            UpdateSendEnabled();
            return true;
        }

        public void ShowInputContextMenu()
        {
            if (!_open || _inputField == null || _inputMenuRoot == null) return;
            var hasSelection = GetInputSelectionEnd() > GetInputSelectionStart();
            SetInputMenuButtonEnabled(_inputMenuCopyButton, hasSelection);
            SetInputMenuButtonEnabled(_inputMenuCutButton, hasSelection);
            SetInputMenuButtonEnabled(_inputMenuPasteButton, true);
            _inputMenuRoot.gameObject.SetActive(true);
            _inputMenuRoot.SetAsLastSibling();
            UpdateInputEditingLayout();
            Debug.Log("CI_CHAT inputMenu show selection=" + hasSelection);
        }

        public void HideInputContextMenu()
        {
            if (_inputMenuRoot != null && _inputMenuRoot.gameObject.activeSelf)
            {
                _inputMenuRoot.gameObject.SetActive(false);
            }
        }

        private bool CopyBubbleAtScreen(Vector2 screenPosition)
        {
            if (_uiRoot == null || _rendered.Count == 0) return false;
            var canvas = _uiRoot.GetComponentInParent<Canvas>();
            var camera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? canvas.worldCamera : null;
            for (var i = _rendered.Count - 1; i >= 0; i--)
            {
                var bubble = _rendered[i].Bubble;
                if (bubble == null) continue;
                if (!RectTransformUtility.RectangleContainsScreenPoint(
                        bubble.rectTransform, screenPosition, camera)) continue;
                var content = _rendered[i].Message != null ? _rendered[i].Message.content : string.Empty;
                return CopyMessageContent(content);
            }

            return false;
        }

        private bool CopyMessageContent(string content)
        {
            if (string.IsNullOrWhiteSpace(content)) return false;
            HideInputContextMenu();
            UiClipboard.Copy(content);
            ShowToast(ChatTexts.Copied);
            Debug.Log("CI_CHAT bubbleCopy len=" + content.Length);
            return true;
        }

        public bool CopyRenderedMessageForTest(int index)
        {
            if (index < 0 || index >= _rendered.Count) return false;
            var content = _rendered[index].Message != null ? _rendered[index].Message.content : string.Empty;
            return CopyMessageContent(content);
        }

        public bool CopyMessageContentForTest(string content)
        {
            return CopyMessageContent(content);
        }

        public bool LongPressBubbleForTest(int index)
        {
            if (index < 0 || index >= _rendered.Count) return false;
            var bubble = _rendered[index].Bubble;
            if (bubble == null) return false;
            var copy = bubble.GetComponent<ChatBubbleCopy>();
            if (copy == null) return false;
            var toastBefore = IsToastVisibleForTest;
            copy.ForceLongPressForTest();
            return IsToastVisibleForTest || toastBefore;
        }

        public Vector2 GetInputCaretScreenPositionForTest(int index)
        {
            return InputCaretMapping.GetCaretScreenPosition(_inputField, index);
        }

        public void ShowToast(string message)
        {
            if (_toastRoot == null || _toastText == null) return;
            _toastText.text = message ?? string.Empty;
            _toastRoot.gameObject.SetActive(true);
            _toastRoot.SetAsLastSibling();
            _toastHideAt = Time.unscaledTime + ToastSeconds;
            UpdateInputEditingLayout();
            Debug.Log("CI_CHAT toast text=[" + _toastText.text + "]");
        }

        public void HideToast()
        {
            if (_toastRoot != null && _toastRoot.gameObject.activeSelf)
            {
                _toastRoot.gameObject.SetActive(false);
            }
        }

        public void HideInputEditingForTest()
        {
            HideInputContextMenu();
            HideToast();
        }
    }
}
