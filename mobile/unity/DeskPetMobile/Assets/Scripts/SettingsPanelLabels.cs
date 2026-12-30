using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace DeskPet
{
    public sealed partial class SettingsPanel
    {
        private sealed class PendingAiLabel
        {
            public RectTransform Row;
            public AiLabelKind Kind;
            public string Name = string.Empty;
            public Text Display;
        }

        private sealed class AiLabelRow
        {
            public string ModelId = string.Empty;
            public AiLabelKind Kind;
            public string Name = string.Empty;
            public bool IsWatermark;
            public InputField Input;
            public Text Display;
            public Text Placeholder;
            public bool FocusOverride;
        }

        private const float AiLabelSplitAnchor = 0.5f;
        private const float AiLabelOuterMargin = 12f;
        private const float AiLabelGapHalf = 6f;

        private readonly List<AiLabelRow> _aiLabelRows = new List<AiLabelRow>();
        private readonly List<PendingAiLabel> _pendingAiLabels = new List<PendingAiLabel>();
        private Text _aiExpressionLabelHint;
        private Text _aiActionLabelHint;
        private string _aiLabelModelId = string.Empty;

        private void AddAiLabelHintRow(GroupInfo parent, AiLabelKind kind)
        {
            var row = AddRow(parent, 128f);
            TrackModelRow(row.gameObject, parent.Name, false);
            var hint = CreateText(row, "AiLabelHint",
                kind == AiLabelKind.Expression ? AiLabelTexts.ExpressionHint : AiLabelTexts.ActionHint,
                24, TextSub, TextAnchor.MiddleLeft);
            hint.rectTransform.anchorMin = Vector2.zero;
            hint.rectTransform.anchorMax = Vector2.one;
            hint.rectTransform.offsetMin = new Vector2(24f, 4f);
            hint.rectTransform.offsetMax = new Vector2(-24f, -4f);
            hint.horizontalOverflow = HorizontalWrapMode.Wrap;
            hint.verticalOverflow = VerticalWrapMode.Truncate;
            hint.supportRichText = false;
            if (kind == AiLabelKind.Expression)
            {
                _aiExpressionLabelHint = hint;
            }
            else
            {
                _aiActionLabelHint = hint;
            }
        }

        private void AttachAiLabelInput(RectTransform row, AiLabelKind kind, string name, Text display)
        {
            if (row == null)
            {
                return;
            }

            _pendingAiLabels.Add(new PendingAiLabel
            {
                Row = row,
                Kind = kind,
                Name = name,
                Display = display
            });
        }

        private void EnsureAiLabelInputsForGroup(string groupName)
        {
            var kind = groupName == "表情控制" ? AiLabelKind.Expression
                : groupName == "动作控制" ? AiLabelKind.Action
                    : AiLabelKind.Expression;
            if (groupName != "表情控制" && groupName != "动作控制")
            {
                return;
            }

            var index = 0;
            while (index < _pendingAiLabels.Count)
            {
                var pending = _pendingAiLabels[index];
                if (pending == null || pending.Row == null)
                {
                    _pendingAiLabels.RemoveAt(index);
                    continue;
                }
                if (pending.Kind != kind)
                {
                    index++;
                    continue;
                }
                _pendingAiLabels.RemoveAt(index);
                BuildAiLabelInput(pending.Row, pending.Kind, pending.Name, pending.Display);
            }
        }

        private void BuildAiLabelInput(RectTransform row, AiLabelKind kind, string name, Text display)
        {
            if (row == null)
            {
                return;
            }

            var modelId = CurrentAiLabelModelId();
            var watermark = AiLabelVocab.IsWatermark(modelId, kind, name);
            if (watermark)
            {
                _aiLabelRows.Add(new AiLabelRow
                {
                    ModelId = modelId,
                    Kind = kind,
                    Name = name,
                    IsWatermark = true,
                    Input = null,
                    Display = display
                });
                return;
            }
            var go = new GameObject("AiLabelInput", typeof(RectTransform));
            go.transform.SetParent(row, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = new Vector2(AiLabelSplitAnchor, 0f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.offsetMin = new Vector2(AiLabelGapHalf, Layout.actionSpacing + 4f);
            rect.offsetMax = new Vector2(-AiLabelOuterMargin, -4f);

            var bg = go.AddComponent<Image>();
            bg.sprite = UiSprites.RoundedRect(22, 2);
            bg.type = Image.Type.Sliced;
            bg.color = new Color(1f, 1f, 1f, 0.10f);
            bg.raycastTarget = true;

            var text = CreateAiLabelInputText(go.transform, "Text", 28, TextMain, TextAnchor.MiddleLeft);
            text.text = string.Empty;
            var placeholder = CreateAiLabelInputText(go.transform, "Placeholder", 26,
                new Color(TextSub.r, TextSub.g, TextSub.b, 0.72f), TextAnchor.MiddleLeft);
            placeholder.text = BuildAiLabelPlaceholder(name);

            var field = go.AddComponent<InputField>();
            field.targetGraphic = bg;
            field.textComponent = text;
            field.placeholder = placeholder;
            field.contentType = InputField.ContentType.Standard;
            field.lineType = InputField.LineType.SingleLine;
            field.characterLimit = AiLabelStore.MaxLabelLength;
            field.caretColor = TextMain;
            field.selectionColor = new Color(0.29f, 0.58f, 0.96f, 0.5f);
            field.text = AiLabelStore.GetLabel(modelId, kind, name);

            var binding = new AiLabelRow
            {
                ModelId = modelId,
                Kind = kind,
                Name = name,
                IsWatermark = false,
                Input = field,
                Display = display,
                Placeholder = placeholder
            };
            field.onEndEdit.AddListener(value => OnAiLabelEndEdit(binding, value));
            _aiLabelRows.Add(binding);
            UpdateAiLabelDisplay(binding, field.text);
        }

        private Text CreateAiLabelInputText(Transform parent, string name, int fontSize, Color color,
            TextAnchor anchor)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(20f, 8f);
            rect.offsetMax = new Vector2(-20f, -8f);
            var text = go.GetComponent<Text>();
            text.font = _font != null ? _font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = fontSize;
            text.color = color;
            text.alignment = anchor;
            text.supportRichText = false;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            text.raycastTarget = false;
            return text;
        }

        private string BuildAiLabelPlaceholder(string name)
        {
            var fallback = AiLabelVocab.DefaultLabel(name);
            return fallback.Length > 0
                ? string.Format(AiLabelTexts.PlaceholderDefaultFormat, fallback)
                : AiLabelTexts.PlaceholderEmpty;
        }

        private string CurrentAiLabelModelId()
        {
            var host = FindModelHost();
            return host != null ? (host.CurrentId ?? string.Empty) : string.Empty;
        }

        private IReadOnlyList<string> CurrentAiExpressionNames()
        {
            return _expressions != null ? _expressions.Names : NoExpressionNames;
        }

        private IReadOnlyList<string> CurrentAiActionNames()
        {
            var names = new List<string>();
            if (_idleMotion != null)
            {
                for (var i = 0; i < _idleMotion.ActionCount; i++)
                {
                    names.Add(_idleMotion.ActionNameAt(i));
                }
            }

            return names;
        }

        private void OnAiLabelEndEdit(AiLabelRow row, string value)
        {
            if (row == null)
            {
                return;
            }

            row.FocusOverride = false;
            CommitAiLabelInput(row, value);
        }

        private void CommitAiLabelInput(AiLabelRow row, string rawValue)
        {
            if (row == null || row.Input == null || row.IsWatermark)
            {
                return;
            }

            var modelId = row.ModelId;
            var sanitized = AiLabelStore.SanitizeLabel(rawValue);
            var previous = AiLabelStore.GetLabel(modelId, row.Kind, row.Name);
            if (sanitized == previous)
            {
                row.Input.SetTextWithoutNotify(previous);
                UpdateAiLabelDisplay(row, previous);
                RefreshAiLabelPlaceholder(row);
                return;
            }

            if (sanitized.Length > 0)
            {
                AiLabelKind otherKind;
                string otherName;
                if (AiLabelVocab.TryFindDuplicateLabel(modelId, row.Kind, row.Name, sanitized,
                        CurrentAiExpressionNames(), CurrentAiActionNames(), out otherKind, out otherName))
                {
                    row.Input.SetTextWithoutNotify(previous);
                    UpdateAiLabelDisplay(row, previous);
                    ShowAiLabelHint(row.Kind, string.Format(AiLabelTexts.DuplicateFormat, sanitized,
                        otherKind == AiLabelKind.Expression
                            ? AiLabelTexts.KindExpression : AiLabelTexts.KindAction,
                        otherName), true);
                    Debug.Log("CI_D3_LABEL duplicate model=[" + modelId + "] kind=" + row.Kind
                        + " name=[" + row.Name + "] label=[" + sanitized + "] other="
                        + otherKind + ":" + otherName);
                    return;
                }
            }

            AiLabelStore.SetLabel(modelId, row.Kind, row.Name, sanitized);
            var stored = AiLabelStore.GetLabel(modelId, row.Kind, row.Name);
            row.Input.SetTextWithoutNotify(stored);
            UpdateAiLabelDisplay(row, stored);
            RefreshAiLabelPlaceholder(row);
            ShowAiLabelHint(row.Kind, DefaultAiLabelHint(row.Kind), false);
            Debug.Log("CI_D3_LABEL set model=[" + modelId + "] kind=" + row.Kind
                + " name=[" + row.Name + "] label=[" + stored + "]");
        }

        private void UpdateAiLabelDisplay(AiLabelRow row, string label)
        {
            if (row == null || row.Display == null)
            {
                return;
            }

            row.Display.text = string.IsNullOrEmpty(label)
                ? row.Name
                : row.Name + "（" + label + "）";
        }

        private void RefreshAiLabelPlaceholder(AiLabelRow row)
        {
            if (row == null || row.Placeholder == null)
            {
                return;
            }

            row.Placeholder.text = BuildAiLabelPlaceholder(row.Name);
        }

        private static string DefaultAiLabelHint(AiLabelKind kind)
        {
            return kind == AiLabelKind.Expression
                ? AiLabelTexts.ExpressionHint : AiLabelTexts.ActionHint;
        }

        private void ShowAiLabelHint(AiLabelKind kind, string message, bool error)
        {
            var hint = kind == AiLabelKind.Expression ? _aiExpressionLabelHint : _aiActionLabelHint;
            if (hint == null)
            {
                return;
            }

            hint.text = message ?? string.Empty;
            hint.color = error ? new Color(1f, 0.55f, 0.55f, 1f) : TextSub;
            hint.transform.parent.gameObject.SetActive(true);
        }

        private void RefreshAiLabelRows()
        {
            var modelId = CurrentAiLabelModelId();
            if (modelId != _aiLabelModelId)
            {
                _aiLabelModelId = modelId;
                ShowAiLabelHint(AiLabelKind.Expression, DefaultAiLabelHint(AiLabelKind.Expression), false);
                ShowAiLabelHint(AiLabelKind.Action, DefaultAiLabelHint(AiLabelKind.Action), false);
            }

            foreach (var row in _aiLabelRows)
            {
                if (row == null || row.Input == null)
                {
                    continue;
                }

                if (row.ModelId != modelId)
                {
                    row.ModelId = modelId;
                    var label = AiLabelStore.GetLabel(modelId, row.Kind, row.Name);
                    row.Input.SetTextWithoutNotify(label);
                    UpdateAiLabelDisplay(row, label);
                    RefreshAiLabelPlaceholder(row);
                }
                else
                {
                    var label = AiLabelStore.GetLabel(modelId, row.Kind, row.Name);
                    if (row.Input.text != label)
                    {
                        row.Input.SetTextWithoutNotify(label);
                    }

                    UpdateAiLabelDisplay(row, label);
                    RefreshAiLabelPlaceholder(row);
                }
            }
            _aiLabelsDirty = false;
        }

        private void CommitAndDeactivateAiLabelInputs()
        {
            foreach (var row in _aiLabelRows)
            {
                if (row == null || row.Input == null)
                {
                    continue;
                }

                if (!row.Input.isFocused && !row.FocusOverride)
                {
                    continue;
                }

                var value = row.Input.text;
                row.FocusOverride = false;
                CommitAiLabelInput(row, value);
                if (row.Input != null)
                {
                    row.Input.DeactivateInputField();
                }
            }
        }

        private bool HandleAiLabelBackLayer()
        {
            var handled = false;
            foreach (var row in _aiLabelRows)
            {
                if (row == null || row.Input == null)
                {
                    continue;
                }

                if (!row.Input.isFocused && !row.FocusOverride)
                {
                    continue;
                }

                var value = row.Input.text;
                row.FocusOverride = false;
                CommitAiLabelInput(row, value);
                if (row.Input != null)
                {
                    row.Input.DeactivateInputField();
                }

                handled = true;
            }

            if (handled)
            {
                return true;
            }

            if (TouchScreenKeyboard.visible)
            {
                foreach (var row in _aiLabelRows)
                {
                    if (row != null && row.Input != null)
                    {
                        row.Input.DeactivateInputField();
                    }
                }

                return true;
            }

            return false;
        }

        private void ResetAiLabelUiState()
        {
            _aiLabelRows.Clear();
            _pendingAiLabels.Clear();
            _aiExpressionLabelHint = null;
            _aiActionLabelHint = null;
            _aiLabelModelId = string.Empty;
        }

        // ------------------------------------------------------------------ 验收测试钩子

        public InputField GetAiLabelInputForTest(AiLabelKind kind, string name)
        {
            foreach (var row in _aiLabelRows)
            {
                if (row != null && row.Kind == kind && row.Name == name)
                {
                    return row.Input;
                }
            }

            return null;
        }

        public string GetAiLabelDisplayForTest(AiLabelKind kind, string name)
        {
            var display = GetAiLabelDisplayTextForTest(kind, name);
            return display != null ? display.text : string.Empty;
        }

        public Text GetAiLabelDisplayTextForTest(AiLabelKind kind, string name)
        {
            foreach (var row in _aiLabelRows)
            {
                if (row != null && row.Kind == kind && row.Name == name)
                {
                    return row.Display;
                }
            }

            return null;
        }

        public string GetAiLabelHintForTest(AiLabelKind kind)
        {
            var hint = kind == AiLabelKind.Expression ? _aiExpressionLabelHint : _aiActionLabelHint;
            return hint != null ? hint.text : string.Empty;
        }

        public bool GetAiLabelHintIsErrorForTest(AiLabelKind kind)
        {
            var hint = kind == AiLabelKind.Expression ? _aiExpressionLabelHint : _aiActionLabelHint;
            return hint != null && hint.color.r > 0.9f && hint.color.g < 0.7f;
        }

        /// <summary>验收用：通过真实 InputField 文本 + onEndEdit 提交。</summary>
        public bool SubmitAiLabelForTest(AiLabelKind kind, string name, string value)
        {
            InputField field = null;
            foreach (var row in _aiLabelRows)
            {
                if (row != null && row.Kind == kind && row.Name == name)
                {
                    field = row.Input;
                    break;
                }
            }

            if (field == null)
            {
                return false;
            }

            field.text = value ?? string.Empty;
            field.onEndEdit.Invoke(field.text);
            return true;
        }

        public bool SetAiLabelFocusOverrideForTest(AiLabelKind kind, string name, bool focused)
        {
            foreach (var row in _aiLabelRows)
            {
                if (row != null && row.Kind == kind && row.Name == name)
                {
                    row.FocusOverride = focused;
                    return true;
                }
            }

            return false;
        }

        public bool HandleAiLabelBackForTest()
        {
            return HandleAiLabelBackLayer();
        }
    }
}
