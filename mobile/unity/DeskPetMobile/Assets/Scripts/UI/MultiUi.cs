using System;
using UnityEngine;
using UnityEngine.UI;

namespace DeskPet
{
    /// <summary>剧场 UI 共用构建小工具（与 D-1 聊天面板同风格/配色）。</summary>
    public static class MultiUi
    {
        public static readonly Color TextMain = new Color(0.922f, 0.957f, 1f);
        public static readonly Color TextSub = new Color(0.66f, 0.74f, 0.84f);
        public static readonly Color AccentBlue = new Color(0.498f, 0.831f, 1f);
        public static readonly Color BubbleA = new Color(0.16f, 0.34f, 0.64f, 0.92f);
        public static readonly Color BubbleB = new Color(0.30f, 0.25f, 0.52f, 0.92f);
        public static readonly Color BubbleUser = new Color(0.16f, 0.34f, 0.64f, 0.92f);
        public static readonly Color CardColor = new Color(0.045f, 0.060f, 0.090f, 0.88f);
        public static readonly Color PanelColor = new Color(0.045f, 0.060f, 0.085f, 0.97f);
        public static readonly Color SendColor = new Color(0.20f, 0.45f, 0.78f, 0.95f);
        public static readonly Color SendDisabled = new Color(0.25f, 0.30f, 0.38f, 0.55f);
        public static readonly Color PrimaryButton = new Color(0.20f, 0.45f, 0.78f, 0.95f);
        public static readonly Color SecondaryButton = new Color(1f, 1f, 1f, 0.10f);

        public static RectTransform CreateRect(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        public static void Stretch(RectTransform rect, float left, float right, float top, float bottom)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = new Vector2(left, bottom);
            rect.offsetMax = new Vector2(-right, -top);
        }

        public static Image CreateImage(Transform parent, string name, Sprite sprite)
        {
            var rect = CreateRect(parent, name);
            var image = rect.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.type = sprite != null ? Image.Type.Sliced : Image.Type.Simple;
            image.raycastTarget = false;
            return image;
        }

        public static Text CreateText(Transform parent, string name, string content, int size, Color color,
            TextAnchor alignment)
        {
            var rect = CreateRect(parent, name);
            var text = rect.gameObject.AddComponent<Text>();
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = size;
            text.color = color;
            text.alignment = alignment;
            text.text = content ?? string.Empty;
            text.raycastTarget = false;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.supportRichText = false;
            return text;
        }

        public static Button CreateButton(Transform parent, string name, string label, int fontSize,
            Color color, Color textColor)
        {
            var rect = CreateRect(parent, name);
            var image = rect.gameObject.AddComponent<Image>();
            image.sprite = UiSprites.RoundedRect(20, 2);
            image.type = Image.Type.Sliced;
            image.color = color;
            image.raycastTarget = true;
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            var text = CreateText(rect, "Text", label, fontSize, textColor, TextAnchor.MiddleCenter);
            Stretch(text.rectTransform, 8f, 8f, 2f, 2f);
            return button;
        }

        public static InputField CreateInputField(Transform parent, string name, string placeholderText,
            int fontSize, bool multiline, int characterLimit)
        {
            var rect = CreateRect(parent, name);
            var bg = rect.gameObject.AddComponent<Image>();
            bg.sprite = UiSprites.RoundedRect(20, 2);
            bg.type = Image.Type.Sliced;
            bg.color = new Color(1f, 1f, 1f, 0.10f);
            bg.raycastTarget = true;

            var text = CreateText(rect, "Text", string.Empty, fontSize, TextMain, TextAnchor.UpperLeft);
            Stretch(text.rectTransform, 16f, 16f, 8f, 8f);
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = multiline ? VerticalWrapMode.Truncate : VerticalWrapMode.Truncate;
            text.supportRichText = false;

            var placeholder = CreateText(rect, "Placeholder", placeholderText, Mathf.Max(16, fontSize - 4),
                new Color(TextSub.r, TextSub.g, TextSub.b, 0.7f), TextAnchor.UpperLeft);
            Stretch(placeholder.rectTransform, 16f, 16f, 8f, 8f);
            placeholder.horizontalOverflow = HorizontalWrapMode.Wrap;
            placeholder.verticalOverflow = VerticalWrapMode.Truncate;

            var field = rect.gameObject.AddComponent<InputField>();
            field.targetGraphic = bg;
            field.textComponent = text;
            field.placeholder = placeholder;
            field.contentType = InputField.ContentType.Standard;
            field.keyboardType = TouchScreenKeyboardType.Default;
            field.lineType = multiline ? InputField.LineType.MultiLineNewline : InputField.LineType.SingleLine;
            field.shouldHideMobileInput = true;
            field.characterLimit = characterLimit;
            field.caretColor = TextMain;
            field.selectionColor = new Color(0.29f, 0.58f, 0.96f, 0.5f);
            return field;
        }

        public static void DestroyObject(GameObject go)
        {
            if (go == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(go);
            else UnityEngine.Object.DestroyImmediate(go);
        }

        public static void DestroyChildren(Transform parent)
        {
            if (parent == null) return;
            for (var i = parent.childCount - 1; i >= 0; i--)
            {
                DestroyObject(parent.GetChild(i).gameObject);
            }
        }
    }
}
