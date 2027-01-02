using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.UI;

namespace DeskPet
{
    /// <summary>输入框屏幕坐标→字符边界映射（聊天/多人共用同一套 TextGenerator 逻辑）。</summary>
    public static class InputCaretMapping
    {
        private static readonly FieldInfo DrawStartField = typeof(InputField).GetField("m_DrawStart",
            BindingFlags.Instance | BindingFlags.NonPublic);

        private static int ResolveShownBaseIndex(InputField field, string full, string shown)
        {
            if (string.IsNullOrEmpty(shown) || full.Length <= shown.Length) return 0;
            if (field != null && DrawStartField != null)
            {
                try
                {
                    var start = (int)DrawStartField.GetValue(field);
                    if (start >= 0 && start + shown.Length <= full.Length
                        && string.CompareOrdinal(full, start, shown, 0, shown.Length) == 0)
                    {
                        return start;
                    }
                }
                catch (Exception)
                {
                    // 反射读取失败退回文本查找，不影响点击定位。
                }
            }

            var found = full.IndexOf(shown, StringComparison.Ordinal);
            return found >= 0 ? found : 0;
        }

        public static int GetCaretIndexAtScreen(InputField field, Vector2 screenPosition)
        {
            if (field == null || field.textComponent == null) return 0;
            var full = field.text ?? string.Empty;
            if (full.Length == 0) return 0;
            var textComponent = field.textComponent;
            var canvas = textComponent.canvas;
            var camera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? canvas.worldCamera : null;
            Vector2 local;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(textComponent.rectTransform,
                    screenPosition, camera, out local))
            {
                return full.Length;
            }

            var shown = textComponent.text ?? string.Empty;
            var baseIndex = ResolveShownBaseIndex(field, full, shown);
            return GetCaretIndexFromGenerator(full, shown, baseIndex,
                textComponent.cachedTextGenerator, textComponent.pixelsPerUnit, local);
        }

        /// <summary>按可见文本（横向滚动后可能是全文本的子串）与 TextGenerator 字符位置映射到完整文本索引。</summary>
        public static int GetCaretIndexFromGenerator(string full, string shown, int baseIndex,
            TextGenerator generator, float pixelsPerUnit, Vector2 local)
        {
            full = full ?? string.Empty;
            shown = shown ?? string.Empty;
            baseIndex = Mathf.Clamp(baseIndex, 0, full.Length);

            if (generator == null || generator.lineCount == 0 || generator.characterCountVisible == 0)
            {
                return Mathf.Clamp(baseIndex + shown.Length, 0, full.Length);
            }

            var ppu = Mathf.Max(0.01f, pixelsPerUnit);
            var count = Mathf.Min(generator.characterCountVisible, shown.Length);
            for (var i = 0; i < count; i++)
            {
                var info = generator.characters[i];
                var start = info.cursorPos.x / ppu;
                var end = start + (info.charWidth / ppu);
                if (local.x < (start + end) * 0.5f)
                {
                    return Mathf.Clamp(baseIndex + i, 0, full.Length);
                }
            }

            return Mathf.Clamp(baseIndex + count, 0, full.Length);
        }

        public static void ApplySelection(InputField field, int anchor, int focus)
        {
            if (field == null) return;
            var length = (field.text ?? string.Empty).Length;
            anchor = Mathf.Clamp(anchor, 0, length);
            focus = Mathf.Clamp(focus, 0, length);
            field.caretPosition = focus;
            field.selectionAnchorPosition = anchor;
            field.selectionFocusPosition = focus;
            field.ForceLabelUpdate();
        }

        public static int LineIndexForCharacter(TextGenerator generator, int charIndex)
        {
            if (generator == null) return 0;
            var lines = generator.lines;
            if (lines == null || lines.Count == 0) return 0;
            var line = 0;
            for (var i = 0; i < lines.Count; i++)
            {
                if (charIndex >= lines[i].startCharIdx) line = i;
                else break;
            }
            return line;
        }

        public static float LineHeightLocal(Text textComponent)
        {
            if (textComponent == null) return 1f;
            var ppu = Mathf.Max(0.01f, textComponent.pixelsPerUnit);
            return Mathf.Max(1f, textComponent.fontSize * Mathf.Max(0.5f, textComponent.lineSpacing) / ppu);
        }

        /// <summary>返回光标所在文本行在 textComponent 本地坐标中的上下边界（单行按垂直居中估算）。</summary>
        public static bool TryGetCaretLineLocal(InputField field, int index,
            out float lineTop, out float lineBottom, out float caretX)
        {
            lineTop = 0f;
            lineBottom = 0f;
            caretX = 0f;
            if (field == null || field.textComponent == null) return false;
            field.ForceLabelUpdate();
            var textComponent = field.textComponent;
            var full = field.text ?? string.Empty;
            var shown = textComponent.text ?? string.Empty;
            var baseIndex = ResolveShownBaseIndex(field, full, shown);
            var localIndex = Mathf.Clamp(index - baseIndex, 0, shown.Length);
            var generator = textComponent.cachedTextGenerator;
            if (generator == null || generator.characterCountVisible == 0) return false;
            var characters = generator.characters;
            if (characters == null || characters.Count == 0) return false;
            var ppu = Mathf.Max(0.01f, textComponent.pixelsPerUnit);
            var count = Mathf.Min(generator.characterCountVisible, characters.Count);
            var charIndex = Mathf.Clamp(localIndex, 0, count - 1);
            var info = characters[charIndex];
            caretX = localIndex >= count
                ? (info.cursorPos.x + info.charWidth) / ppu
                : info.cursorPos.x / ppu;
            var lineHeight = LineHeightLocal(textComponent);
            var rect = textComponent.rectTransform.rect;
            if (field.lineType == InputField.LineType.SingleLine)
            {
                lineTop = rect.center.y + lineHeight * 0.5f;
                lineBottom = rect.center.y - lineHeight * 0.5f;
                return true;
            }

            var lineIndex = LineIndexForCharacter(generator, localIndex);
            lineTop = rect.yMax - lineIndex * lineHeight;
            lineBottom = lineTop - lineHeight;
            return true;
        }

        public static Vector2 GetCaretScreenPosition(InputField field, int index)
        {
            if (field == null || field.textComponent == null) return Vector2.zero;
            field.ForceLabelUpdate();
            var full = field.text ?? string.Empty;
            var textComponent = field.textComponent;
            var shown = textComponent.text ?? string.Empty;
            var baseIndex = ResolveShownBaseIndex(field, full, shown);
            var localIndex = Mathf.Clamp(index - baseIndex, 0, shown.Length);
            var generator = textComponent.cachedTextGenerator;
            var pixelsPerUnit = Mathf.Max(0.01f, textComponent.pixelsPerUnit);
            float x;
            if (generator != null && generator.characterCountVisible > 0 && localIndex < generator.characterCountVisible)
            {
                x = generator.characters[localIndex].cursorPos.x / pixelsPerUnit;
            }
            else if (generator != null && generator.characterCountVisible > 0)
            {
                var last = generator.characters[generator.characterCountVisible - 1];
                x = (last.cursorPos.x + last.charWidth) / pixelsPerUnit;
            }
            else
            {
                x = textComponent.rectTransform.rect.xMin;
            }

            var world = textComponent.rectTransform.TransformPoint(new Vector3(x, 0f, 0f));
            var canvas = textComponent.canvas;
            var camera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? canvas.worldCamera : null;
            return RectTransformUtility.WorldToScreenPoint(camera, world);
        }
    }
}
