using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DeskPet
{
    /// <summary>半身范围选框：拖动一条横线决定裁掉多少，对照 app.js:876-960。</summary>
    public sealed class CropEditOverlay : MonoBehaviour, IPointerDownHandler, IDragHandler
    {
        private RectTransform _root;
        private RectTransform _mask;
        private RectTransform _line;
        private RectTransform _bar;
        private RectTransform _canvas;
        private float _crop = 0.32f;
        private Action<bool, float> _finish;
        private Action<float> _preview;

        public static CropEditOverlay Create(RectTransform canvas, float crop,
            Action<float> preview, Action<bool, float> finish)
        {
            var go = new GameObject("CropEditOverlay", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(canvas, false);

            var overlay = go.AddComponent<CropEditOverlay>();
            overlay._canvas = canvas;
            overlay._crop = Mathf.Clamp(crop, 0.08f, 0.82f);
            overlay._preview = preview;
            overlay._finish = finish;
            overlay.Build();
            return overlay;
        }

        private void Build()
        {
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            _root = (RectTransform)transform;
            _root.anchorMin = Vector2.zero;
            _root.anchorMax = Vector2.one;
            _root.offsetMin = Vector2.zero;
            _root.offsetMax = Vector2.zero;

            var blocker = GetComponent<Image>();
            blocker.color = new Color(0f, 0f, 0f, 0.01f);
            blocker.raycastTarget = true;

            _mask = CreateRect("Mask");
            _mask.anchorMin = new Vector2(0f, 0f);
            _mask.anchorMax = new Vector2(1f, 0f);
            _mask.pivot = new Vector2(0.5f, 0f);
            var maskImage = _mask.gameObject.AddComponent<Image>();
            maskImage.color = new Color(0f, 0f, 0f, 0.55f);
            maskImage.raycastTarget = false;

            _line = CreateRect("Line");
            _line.anchorMin = new Vector2(0f, 1f);
            _line.anchorMax = new Vector2(1f, 1f);
            _line.pivot = new Vector2(0.5f, 0.5f);
            _line.sizeDelta = new Vector2(0f, 4f);
            var lineImage = _line.gameObject.AddComponent<Image>();
            lineImage.color = new Color(0.5f, 0.83f, 1f, 1f);
            lineImage.raycastTarget = false;

            _bar = CreateRect("Bar");
            _bar.anchorMin = new Vector2(0.5f, 1f);
            _bar.anchorMax = new Vector2(0.5f, 1f);
            _bar.pivot = new Vector2(0.5f, 1f);
            _bar.sizeDelta = new Vector2(820f, 100f);
            var barImage = _bar.gameObject.AddComponent<Image>();
            barImage.sprite = UiSprites.RoundedRect(24, 2);
            barImage.type = Image.Type.Sliced;
            barImage.color = new Color(0.08f, 0.10f, 0.14f, 0.94f);

            var tip = CreateText(_bar, font, "拖横线：框住要保留的范围", 22);
            tip.rectTransform.anchorMin = Vector2.zero;
            tip.rectTransform.anchorMax = Vector2.one;
            tip.rectTransform.offsetMin = new Vector2(20f, 0f);
            tip.rectTransform.offsetMax = new Vector2(-340f, 0f);

            CreateButton(_bar, font, "确定", new Vector2(-170f, 0f), () => Finish(true));
            CreateButton(_bar, font, "取消", new Vector2(-20f, 0f), () => Finish(false));

            Refresh();
        }

        private RectTransform CreateRect(string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(transform, false);
            return (RectTransform)go.transform;
        }

        private static Text CreateText(RectTransform parent, Font font, string content, int size)
        {
            var go = new GameObject("Text", typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var text = go.GetComponent<Text>();
            text.font = font;
            text.fontSize = size;
            text.color = new Color(0.88f, 0.93f, 1f, 1f);
            text.alignment = TextAnchor.MiddleLeft;
            text.text = content;
            text.raycastTarget = false;
            return text;
        }

        private void CreateButton(RectTransform parent, Font font, string label, Vector2 position,
            Action onClick)
        {
            var go = new GameObject(label, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = new Vector2(1f, 0.5f);
            rect.anchorMax = new Vector2(1f, 0.5f);
            rect.pivot = new Vector2(1f, 0.5f);
            rect.sizeDelta = new Vector2(140f, 64f);
            rect.anchoredPosition = position;

            var image = go.GetComponent<Image>();
            image.sprite = UiSprites.RoundedRect(20, 2);
            image.type = Image.Type.Sliced;
            image.color = new Color(0.16f, 0.21f, 0.30f, 0.95f);

            var button = go.GetComponent<Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(() => onClick());

            var text = CreateText(rect, font, label, 30);
            text.alignment = TextAnchor.MiddleCenter;
            text.rectTransform.anchorMin = Vector2.zero;
            text.rectTransform.anchorMax = Vector2.one;
            text.rectTransform.offsetMin = Vector2.zero;
            text.rectTransform.offsetMax = Vector2.zero;
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            UpdateCrop(eventData.position.y);
        }

        public void OnDrag(PointerEventData eventData)
        {
            UpdateCrop(eventData.position.y);
        }

        private void UpdateCrop(float screenY)
        {
            var crop = Mathf.Clamp(screenY / Mathf.Max(1f, Screen.height), 0.08f, 0.82f);
            _crop = crop;
            Refresh();
            if (_preview != null)
            {
                _preview(crop);
            }
        }

        private void Refresh()
        {
            var height = _canvas.rect.height;
            var lineFromTop = (1f - _crop) * height;

            _line.anchoredPosition = new Vector2(0f, -lineFromTop);
            _mask.anchoredPosition = new Vector2(0f, 0f);
            _mask.sizeDelta = new Vector2(0f, _crop * height);
            _bar.anchoredPosition = new Vector2(0f, -(lineFromTop - 110f));
        }

        private void Finish(bool confirmed)
        {
            if (_finish != null)
            {
                _finish(confirmed, _crop);
            }

            Destroy(gameObject);
        }
    }
}
