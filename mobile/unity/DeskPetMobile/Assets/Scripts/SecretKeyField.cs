using System;
using UnityEngine.UI;

namespace DeskPet
{
    /// <summary>密钥输入框的非编辑态掩码与真实值分离；编辑时显示真实文本，失焦/保存后立即隐藏。</summary>
    public sealed class SecretKeyField
    {
        public const string Mask = "●●●●●●●●";

        private readonly InputField _field;
        private string _value = string.Empty;
        private bool _editing;
        private bool _ignoreFocusUntilBlur;

        public SecretKeyField(InputField field)
        {
            _field = field;
        }

        public InputField Field { get { return _field; } }
        public string Value { get { return _value ?? string.Empty; } }
        public bool IsEditing { get { return _editing; } }
        public bool HasValue { get { return !string.IsNullOrWhiteSpace(_value); } }

        public void Load(string value)
        {
            _value = value ?? string.Empty;
            _editing = false;
            _ignoreFocusUntilBlur = false;
            if (_field != null && _field.isFocused)
            {
                _field.DeactivateInputField();
            }

            ApplyHidden();
        }

        public void SyncFocus()
        {
            if (_field == null) return;
            if (_ignoreFocusUntilBlur)
            {
                if (_field.isFocused)
                {
                    ApplyHidden();
                    return;
                }

                _ignoreFocusUntilBlur = false;
            }

            if (_field.isFocused)
            {
                if (!_editing)
                {
                    _editing = true;
                    SetTextSafe(_value);
                    MoveCaretToEnd();
                }
                else
                {
                    _value = _field.text ?? string.Empty;
                }

                return;
            }

            if (_editing)
            {
                CaptureEditedField();
                _editing = false;
            }

            ApplyHidden();
        }

        public string CommitForAction()
        {
            if (_field == null) return (_value ?? string.Empty).Trim();
            if (_editing || _field.isFocused)
            {
                CaptureEditedField();
                _editing = false;
            }

            if (_field.isFocused)
            {
                _field.DeactivateInputField();
                _ignoreFocusUntilBlur = true;
            }

            ApplyHidden();
            return (_value ?? string.Empty).Trim();
        }

        public void Clear()
        {
            _value = string.Empty;
            _editing = false;
            if (_field != null && _field.isFocused)
            {
                _field.DeactivateInputField();
                _ignoreFocusUntilBlur = true;
            }

            ApplyHidden();
        }

        public void CommitAndHide()
        {
            CommitCurrentText();
            if (_field != null && _field.isFocused)
            {
                _field.DeactivateInputField();
                _ignoreFocusUntilBlur = true;
            }

            ApplyHidden();
        }

        public void CommitCurrentText()
        {
            if (_field != null && (_editing || _field.isFocused))
            {
                CaptureEditedField();
                _editing = false;
            }
        }

        private void CaptureEditedField()
        {
            if (_field == null) return;
            var text = _field.text ?? string.Empty;
            if (text.Length == 0 && _value.Length > 0) return;
            _value = text;
        }

        public void HideCommitted()
        {
            _editing = false;
            ApplyHidden();
        }

        public void SetEditingForTest(bool editing)
        {
            if (_field == null) return;
            if (editing)
            {
                _ignoreFocusUntilBlur = false;
                _editing = true;
                SetTextSafe(_value);
                MoveCaretToEnd();
                return;
            }

            if (_editing)
            {
                CaptureEditedField();
            }

            _editing = false;
            ApplyHidden();
        }

        public void SetEditingTextForTest(string text)
        {
            if (_field == null) return;
            SetTextSafe(text);
            MoveCaretToEnd();
        }

        private void ApplyHidden()
        {
            if (_field == null) return;
            var hidden = HasValue ? Mask : string.Empty;
            if (!string.Equals(_field.text ?? string.Empty, hidden, StringComparison.Ordinal))
            {
                SetTextSafe(hidden);
            }

            MoveCaretToEnd();
        }

        private void SetTextSafe(string text)
        {
            if (_field == null) return;
            _field.caretPosition = 0;
            _field.selectionAnchorPosition = 0;
            _field.selectionFocusPosition = 0;
            _field.SetTextWithoutNotify(text ?? string.Empty);
        }

        private void MoveCaretToEnd()
        {
            if (_field == null) return;
            var end = _field.text != null ? _field.text.Length : 0;
            _field.caretPosition = end;
            _field.selectionAnchorPosition = end;
            _field.selectionFocusPosition = end;
        }
    }
}
