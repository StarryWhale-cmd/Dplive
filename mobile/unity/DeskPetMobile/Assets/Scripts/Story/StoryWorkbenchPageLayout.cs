using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DeskPet.Story
{
    public sealed partial class StoryView
    {
        private const float WorkbenchPageMinHeight = 108f;
        private const float WorkbenchPageMaxHeight = 460f;
        private bool _workbenchPageReflowPending;
        private GameObject _workbenchPageViewerRoot;
        private ScrollRect _workbenchPageViewerScroll;
        private Text _workbenchPageViewerText;
        private RectTransform _workbenchPageViewerContent;

        public bool WorkbenchPageViewerOpenForTest
        {
            get { return _workbenchPageViewerRoot != null && _workbenchPageViewerRoot.activeSelf; }
        }
        public string WorkbenchPageViewerTextForTest
        {
            get { return _workbenchPageViewerText != null ? _workbenchPageViewerText.text : string.Empty; }
        }
        public Scrollbar WorkbenchPageViewerScrollbarForTest
        {
            get { return _workbenchPageViewerScroll != null ? _workbenchPageViewerScroll.verticalScrollbar : null; }
        }
        public void WorkbenchApplyDeferredReflowForTest()
        {
            TryApplyWorkbenchPageReflow(true);
        }

        private float MeasureWorkbenchPageHeight(string text, int fontSize)
        {
            var width = _workbenchViewport != null
                ? Mathf.Max(240f, _workbenchViewport.rect.width - 120f)
                : 760f;
            return MeasureWorkbenchWrappedHeight(text, width, fontSize, _workbenchFont());
        }

        private static float MeasureWorkbenchWrappedHeight(string text, float width, int fontSize, Font font)
        {
            if (font == null) return Mathf.Max(1, fontSize + 12f);
            var settings = new TextGenerationSettings
            {
                font = font,
                color = Color.white,
                fontSize = fontSize,
                lineSpacing = 1f,
                richText = false,
                scaleFactor = 1f,
                fontStyle = FontStyle.Normal,
                textAnchor = TextAnchor.UpperLeft,
                alignByGeometry = false,
                resizeTextForBestFit = false,
                resizeTextMinSize = 10,
                resizeTextMaxSize = 40,
                updateBounds = true,
                verticalOverflow = VerticalWrapMode.Overflow,
                horizontalOverflow = HorizontalWrapMode.Wrap,
                generationExtents = new Vector2(Mathf.Max(80f, width), 0f),
                pivot = Vector2.zero
            };
            var generator = new TextGenerator();
            var height = generator.GetPreferredHeight(text ?? string.Empty, settings);
            if (float.IsNaN(height) || float.IsInfinity(height) || height <= 0f)
            {
                height = Mathf.Max(1, fontSize);
            }
            return Mathf.Ceil(height) + 16f;
        }

        private void RequestWorkbenchPageReflow()
        {
            if (!_workbenchOpen) return;
            _workbenchPageReflowPending = true;
        }

        private bool AnyWorkbenchInputFocused()
        {
            if (_workbenchRoot == null || EventSystem.current == null) return false;
            var selected = EventSystem.current.currentSelectedGameObject;
            if (selected == null) return false;
            var input = selected.GetComponent<InputField>();
            return input != null && input.isFocused && input.transform.IsChildOf(_workbenchRoot.transform);
        }

        private void TryApplyWorkbenchPageReflow(bool force)
        {
            if (!_workbenchPageReflowPending || _workbenchDraft == null) return;
            if (!force && AnyWorkbenchInputFocused()) return;
            _workbenchPageReflowPending = false;
            RebuildWorkbenchCards(true);
            ValidateWorkbenchNow();
        }

        private void OpenWorkbenchPageViewer(int nodeIndex, int pageIndex, string title)
        {
            if (!_workbenchOpen || _workbenchDraft == null) return;
            if (nodeIndex < 0 || nodeIndex >= _workbenchDraft.Nodes.Count) return;
            var node = _workbenchDraft.Nodes[nodeIndex];
            if (node == null || pageIndex < 0 || pageIndex >= node.Pages.Count) return;
            EnsureWorkbenchPageViewer();
            if (_workbenchPageViewerRoot == null) return;
            var text = node.Pages[pageIndex] ?? string.Empty;
            if (_workbenchPageViewerText != null)
            {
                _workbenchPageViewerText.text = text;
                _workbenchPageViewerText.fontSize = 24;
            }
            if (_workbenchPageViewerContent != null)
            {
                Canvas.ForceUpdateCanvases();
                var viewHeight = _workbenchPageViewerScroll != null && _workbenchPageViewerScroll.viewport != null
                    ? _workbenchPageViewerScroll.viewport.rect.height : 600f;
                var textWidth = _workbenchPageViewerScroll != null && _workbenchPageViewerScroll.viewport != null
                    ? Mathf.Max(240f, _workbenchPageViewerScroll.viewport.rect.width - 24f) : 760f;
                var contentHeight = Mathf.Max(viewHeight, MeasureWorkbenchWrappedHeight(text, textWidth, 24, _workbenchFont()) + 16f);
                _workbenchPageViewerContent.sizeDelta = new Vector2(0f, contentHeight);
            }
            if (_workbenchPageViewerScroll != null)
            {
                _workbenchPageViewerScroll.verticalNormalizedPosition = 1f;
                Canvas.ForceUpdateCanvases();
                RefreshVisibleScrollbar(_workbenchPageViewerScroll);
            }
            _workbenchPageViewerRoot.SetActive(true);
            _workbenchPageViewerRoot.transform.SetAsLastSibling();
            Debug.Log("CI_WORKBENCH pageViewer open title=" + (title ?? string.Empty));
        }

        private void CloseWorkbenchPageViewer()
        {
            if (_workbenchPageViewerRoot != null) _workbenchPageViewerRoot.SetActive(false);
        }

        private void EnsureWorkbenchPageViewer()
        {
            if (_workbenchPageViewerRoot != null || _workbenchRoot == null) return;
            var font = _workbenchFont();
            _workbenchPageViewerRoot = new GameObject("WbPageViewer", typeof(RectTransform), typeof(Image));
            _workbenchPageViewerRoot.transform.SetParent(_workbenchRoot.transform, false);
            var rootRect = (RectTransform)_workbenchPageViewerRoot.transform;
            rootRect.anchorMin = Vector2.zero;
            rootRect.anchorMax = Vector2.one;
            rootRect.offsetMin = Vector2.zero;
            rootRect.offsetMax = Vector2.zero;
            var bg = _workbenchPageViewerRoot.GetComponent<Image>();
            bg.color = new Color(0.045f, 0.055f, 0.075f, 1f);
            bg.raycastTarget = true;

            var title = CreateLabel(rootRect, "查看全文", 32, font, new Vector2(0f, 1f),
                new Vector2(0f, 1f), new Vector2(400f, 56f), new Vector2(28f, -16f));
            title.color = new Color(0.94f, 0.97f, 1f, 1f);
            WbNeutralButtonRight(rootRect, "WbPageViewerClose", "收起", 20f, 12f, 130f, 70f,
                CloseWorkbenchPageViewer, 22);

            var scrollGo = new GameObject("Scroll", typeof(RectTransform), typeof(ScrollRect));
            scrollGo.transform.SetParent(rootRect, false);
            var scrollRect = (RectTransform)scrollGo.transform;
            scrollRect.anchorMin = Vector2.zero;
            scrollRect.anchorMax = Vector2.one;
            scrollRect.offsetMin = new Vector2(16f, 16f);
            scrollRect.offsetMax = new Vector2(-16f, -92f);
            _workbenchPageViewerScroll = scrollGo.GetComponent<ScrollRect>();
            _workbenchPageViewerScroll.horizontal = false;
            _workbenchPageViewerScroll.vertical = true;
            _workbenchPageViewerScroll.movementType = ScrollRect.MovementType.Clamped;
            _workbenchPageViewerScroll.scrollSensitivity = 48f;

            var viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(Image), typeof(RectMask2D));
            viewportGo.transform.SetParent(scrollGo.transform, false);
            var viewportRect = (RectTransform)viewportGo.transform;
            viewportRect.anchorMin = Vector2.zero;
            viewportRect.anchorMax = Vector2.one;
            viewportRect.offsetMin = Vector2.zero;
            viewportRect.offsetMax = new Vector2(-44f, 0f);
            var viewportImage = viewportGo.GetComponent<Image>();
            viewportImage.color = new Color(0.075f, 0.09f, 0.125f, 0.96f);
            viewportImage.raycastTarget = true;

            var contentGo = new GameObject("Content", typeof(RectTransform));
            contentGo.transform.SetParent(viewportGo.transform, false);
            _workbenchPageViewerContent = (RectTransform)contentGo.transform;
            _workbenchPageViewerContent.anchorMin = new Vector2(0f, 1f);
            _workbenchPageViewerContent.anchorMax = new Vector2(1f, 1f);
            _workbenchPageViewerContent.pivot = new Vector2(0.5f, 1f);
            _workbenchPageViewerContent.anchoredPosition = Vector2.zero;
            _workbenchPageViewerContent.sizeDelta = new Vector2(0f, 600f);

            var textGo = new GameObject("Text", typeof(RectTransform), typeof(Text));
            textGo.transform.SetParent(contentGo.transform, false);
            var textRect = (RectTransform)textGo.transform;
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(14f, 14f);
            textRect.offsetMax = new Vector2(-14f, -14f);
            _workbenchPageViewerText = textGo.GetComponent<Text>();
            _workbenchPageViewerText.font = font;
            _workbenchPageViewerText.fontSize = 24;
            _workbenchPageViewerText.lineSpacing = 1.1f;
            _workbenchPageViewerText.color = new Color(0.92f, 0.95f, 1f, 1f);
            _workbenchPageViewerText.alignment = TextAnchor.UpperLeft;
            _workbenchPageViewerText.supportRichText = false;
            _workbenchPageViewerText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _workbenchPageViewerText.verticalOverflow = VerticalWrapMode.Overflow;
            _workbenchPageViewerText.raycastTarget = false;

            _workbenchPageViewerScroll.viewport = viewportRect;
            _workbenchPageViewerScroll.content = _workbenchPageViewerContent;
            CreateVerticalScrollbar(_workbenchPageViewerScroll, scrollRect, 32f, 4f, 4f, 4f);
            _workbenchPageViewerRoot.SetActive(false);
        }
    }
}
