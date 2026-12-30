using UnityEngine;
using UnityEngine.UI;

namespace DeskPet
{
    public sealed partial class ChatPanel
    {
        private RectTransform _errorCardRoot;
        private RectTransform _errorCard;
        private Text _errorTitleText;
        private Text _errorMessageText;
        private Button _errorCloseButton;
        private Button _errorCloseGlyphButton;
        private float _lastErrorCardBottom;

        public bool IsErrorCardVisible
        {
            get { return _errorCardRoot != null && _errorCardRoot.gameObject.activeSelf; }
        }

        public string ErrorCardTitleForTest
        {
            get { return _errorTitleText != null ? _errorTitleText.text : string.Empty; }
        }

        public string ErrorCardMessageForTest
        {
            get { return _errorMessageText != null ? _errorMessageText.text : string.Empty; }
        }

        public Button ErrorCardCloseButtonForTest
        {
            get { return _errorCloseButton; }
        }

        public RectTransform ErrorCardRootForTest
        {
            get { return _errorCardRoot; }
        }

        public RectTransform ErrorCardForTest
        {
            get { return _errorCard; }
        }

        public float ErrorCardBottomMarginForTest
        {
            get { return _lastErrorCardBottom; }
        }

        private void BuildErrorCard()
        {
            _errorCardRoot = CreateRect(_uiRoot, "ErrorCardOverlay");
            Stretch(_errorCardRoot, 0f, 0f, 0f, 0f);
            var dim = _errorCardRoot.gameObject.AddComponent<Image>();
            dim.color = new Color(0f, 0f, 0f, 0.42f);
            dim.raycastTarget = false;
            dim.enabled = false;

            _errorCard = CreateRect(_errorCardRoot, "ErrorCard");
            _errorCard.anchorMin = new Vector2(0.5f, 0.5f);
            _errorCard.anchorMax = new Vector2(0.5f, 0.5f);
            _errorCard.pivot = new Vector2(0.5f, 0.5f);
            var cardImage = _errorCard.gameObject.AddComponent<Image>();
            cardImage.sprite = UiSprites.RoundedRect(44, 2);
            cardImage.type = Image.Type.Sliced;
            cardImage.color = new Color(0.055f, 0.075f, 0.115f, 0.98f);
            cardImage.raycastTarget = true;

            _errorTitleText = CreateUiText(_errorCard, "Title", string.Empty, 36, TextMain,
                TextAnchor.MiddleLeft);
            _errorTitleText.rectTransform.anchorMin = new Vector2(0f, 1f);
            _errorTitleText.rectTransform.anchorMax = new Vector2(1f, 1f);
            _errorTitleText.rectTransform.pivot = new Vector2(0.5f, 1f);
            _errorTitleText.rectTransform.offsetMin = new Vector2(36f, -108f);
            _errorTitleText.rectTransform.offsetMax = new Vector2(-108f, -28f);
            _errorTitleText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _errorTitleText.verticalOverflow = VerticalWrapMode.Truncate;

            _errorCloseGlyphButton = CreateUiButton(_errorCard, "CloseGlyph", ChatTexts.CloseGlyph, 34,
                new Color(0.12f, 0.16f, 0.23f, 0.92f));
            var glyphRect = _errorCloseGlyphButton.GetComponent<RectTransform>();
            glyphRect.anchorMin = new Vector2(1f, 1f);
            glyphRect.anchorMax = new Vector2(1f, 1f);
            glyphRect.pivot = new Vector2(1f, 1f);
            glyphRect.sizeDelta = new Vector2(88f, 88f);
            glyphRect.anchoredPosition = new Vector2(-16f, -18f);
            _errorCloseGlyphButton.onClick.AddListener(CloseErrorCard);

            _errorMessageText = CreateUiText(_errorCard, "Message", string.Empty, 28,
                new Color(0.93f, 0.91f, 0.90f, 1f), TextAnchor.UpperLeft);
            _errorMessageText.rectTransform.anchorMin = new Vector2(0f, 0f);
            _errorMessageText.rectTransform.anchorMax = new Vector2(1f, 1f);
            _errorMessageText.rectTransform.offsetMin = new Vector2(36f, 126f);
            _errorMessageText.rectTransform.offsetMax = new Vector2(-36f, -116f);
            _errorMessageText.supportRichText = false;
            _errorMessageText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _errorMessageText.verticalOverflow = VerticalWrapMode.Truncate;

            _errorCloseButton = CreateUiButton(_errorCard, "CloseButton", ChatTexts.ErrorCardClose, 32,
                SendButtonColor);
            var closeRect = _errorCloseButton.GetComponent<RectTransform>();
            closeRect.anchorMin = new Vector2(0.5f, 0f);
            closeRect.anchorMax = new Vector2(0.5f, 0f);
            closeRect.pivot = new Vector2(0.5f, 0f);
            closeRect.sizeDelta = new Vector2(240f, 84f);
            closeRect.anchoredPosition = new Vector2(0f, 28f);
            _errorCloseButton.onClick.AddListener(CloseErrorCard);

            _errorCardRoot.gameObject.SetActive(false);
        }

        public void ShowErrorCard(string title, string message)
        {
            if (_errorCardRoot == null)
            {
                return;
            }

            if (_errorTitleText != null)
            {
                _errorTitleText.text = string.IsNullOrEmpty(title)
                    ? ChatTexts.ErrorCardTitleDefault : title;
            }

            if (_errorMessageText != null)
            {
                _errorMessageText.text = string.IsNullOrEmpty(message)
                    ? ChatTexts.UnknownError : message;
            }

            HideInputContextMenu();
            _errorCardRoot.gameObject.SetActive(true);
            _errorCardRoot.SetAsLastSibling();
            UpdateSessionRenameButtons();
            UpdateErrorCardLayout();
            Debug.Log("CI_CHAT errorCard title=["
                + (_errorTitleText != null ? _errorTitleText.text : string.Empty) + "]");
        }

        public void CloseErrorCard()
        {
            if (_errorCardRoot == null || !_errorCardRoot.gameObject.activeSelf)
            {
                return;
            }

            _errorCardRoot.gameObject.SetActive(false);
            UpdateSessionRenameButtons();
            Debug.Log("CI_CHAT errorCard close");
        }

        private void UpdateErrorCardLayout()
        {
            if (_errorCard == null || _errorCardRoot == null || !_errorCardRoot.gameObject.activeSelf)
            {
                return;
            }

            var rootW = _uiRoot != null && _uiRoot.rect.width > 1f ? _uiRoot.rect.width : 1080f;
            var rootH = _uiRoot != null && _uiRoot.rect.height > 1f ? _uiRoot.rect.height : 1920f;
            var safeTop = ComputeSafeTop(rootH);
            var safeBottom = ComputeSafeBottom(rootH);
            var safeLeft = ComputeSafeLeft(rootW);
            var safeRight = ComputeSafeRight(rootW);
            var keyboard = EffectiveKeyboardHeight(rootH);
            var top = rootH - safeTop - 20f;
            var bottom = keyboard > 0.5f ? keyboard + 14f : safeBottom + 24f;
            var availableH = Mathf.Max(240f, top - bottom);
            var cardH = Mathf.Min(520f, availableH);
            var cardW = Mathf.Clamp(rootW - safeLeft - safeRight - 80f, 300f, 880f);
            var centerFromBottom = bottom + (availableH * 0.5f);
            _errorCard.sizeDelta = new Vector2(cardW, cardH);
            _errorCard.anchoredPosition = new Vector2(
                (safeLeft - safeRight) * 0.5f,
                centerFromBottom - (rootH * 0.5f));
            _lastErrorCardBottom = centerFromBottom - (cardH * 0.5f);
        }
    }
}
