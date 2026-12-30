using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;

namespace DeskPet
{
    public sealed partial class ChatPanel
    {
        private RectTransform _settingsRoot;
        private RectTransform _settingsCard;
        private RectTransform _settingsContent;
        private ScrollRect _settingsScroll;
        private RectTransform _settingsScrollbarRoot;
        private RectTransform _settingsScrollbarHandle;
        private ChatSettingsScrollRail _settingsScrollRail;
        private Text _settingsStatusText;
        private Text _modelsStatusText;
        private InputField _apiBaseInput;
        private InputField _apiModelInput;
        private InputField _apiKeyInput;
        private SecretKeyField _apiKeyState;
        private InputField _personaNameInput;
        private InputField _personaDescInput;
        private InputField _personaStyleInput;
        private InputField _personaGreetingInput;
        private InputField _freePromptInput;
        private Button _freePromptToggleButton;
        private Image _freePromptToggleTrack;
        private RectTransform _freePromptToggleKnob;
        private bool _freePromptEnabledValue;
        private Button _fetchModelsButton;
        private Button _clearKeyButton;
        private Button _saveSettingsButton;
        private Button _clearHistoryButton;
        private Button _exprToggleButton;
        private Button _settingsCloseButton;
        private Image _exprToggleTrack;
        private RectTransform _exprToggleKnob;
        private RectTransform _modelsListRoot;
        private RectTransform _modelsContent;
        private ScrollRect _modelsScroll;
        private readonly List<string> _fetchedModels = new List<string>();
        private readonly List<Button> _modelChipButtons = new List<Button>();
        private Task<LlmModelsResult> _fetchTask;
        private CancellationTokenSource _fetchCts;
        private string _fetchApiKey = string.Empty;
        private bool _fetchPending;
        private bool _exprControlValue = true;

        public bool IsSettingsOpen
        {
            get { return _settingsRoot != null && _settingsRoot.gameObject.activeSelf; }
        }

        public InputField ApiBaseInputForTest { get { return _apiBaseInput; } }
        public InputField ApiModelInputForTest { get { return _apiModelInput; } }
        public InputField ApiKeyInputForTest { get { return _apiKeyInput; } }
        public string ApiKeyValueForTest { get { return _apiKeyState != null ? _apiKeyState.Value : string.Empty; } }
        public bool ApiKeyEditingForTest { get { return _apiKeyState != null && _apiKeyState.IsEditing; } }
        public InputField PersonaNameInputForTest { get { return _personaNameInput; } }
        public InputField PersonaDescInputForTest { get { return _personaDescInput; } }
        public InputField PersonaStyleInputForTest { get { return _personaStyleInput; } }
        public InputField PersonaGreetingInputForTest { get { return _personaGreetingInput; } }
        public InputField FreePromptInputForTest { get { return _freePromptInput; } }
        public Button FreePromptToggleButtonForTest { get { return _freePromptToggleButton; } }
        public Button FetchModelsButtonForTest { get { return _fetchModelsButton; } }
        public Button ClearKeyButtonForTest { get { return _clearKeyButton; } }
        public Button SaveSettingsButtonForTest { get { return _saveSettingsButton; } }
        public Button ClearHistoryButtonForTest { get { return _clearHistoryButton; } }
        public Button ExprToggleButtonForTest { get { return _exprToggleButton; } }
        public Button SettingsCloseButtonForTest { get { return _settingsCloseButton; } }
        public RectTransform SettingsCardForTest { get { return _settingsCard; } }
        public ScrollRect SettingsScrollForTest { get { return _settingsScroll; } }
        public RectTransform SettingsScrollbarRootForTest { get { return _settingsScrollbarRoot; } }
        public RectTransform SettingsScrollbarHandleForTest { get { return _settingsScrollbarHandle; } }
        public ChatSettingsScrollRail SettingsScrollRailForTest { get { return _settingsScrollRail; } }
        public bool SessionsListScrollEnabledForTest
        {
            get { return _sessionsScroll != null && _sessionsScroll.enabled; }
        }
        public RectTransform ModelsListRootForTest { get { return _modelsListRoot; } }
        public int ModelChipCountForTest { get { return _modelChipButtons.Count; } }

        public string SettingsStatusForTest
        {
            get { return _settingsStatusText != null ? _settingsStatusText.text : string.Empty; }
        }

        public string ModelsStatusForTest
        {
            get { return _modelsStatusText != null ? _modelsStatusText.text : string.Empty; }
        }

        public List<string> FetchedModelsForTest()
        {
            return new List<string>(_fetchedModels);
        }

        private void BuildSettingsUi()
        {
            _settingsRoot = CreateRect(_uiRoot, "ChatSettingsOverlay");
            Stretch(_settingsRoot, 0f, 0f, 0f, 0f);
            var dimGo = CreateRect(_settingsRoot, "Dim");
            Stretch(dimGo, 0f, 0f, 0f, 0f);
            var dim = dimGo.gameObject.AddComponent<Image>();
            dim.color = new Color(0f, 0f, 0f, 0.55f);
            dim.raycastTarget = false;
            dim.enabled = false;

            _settingsCard = CreateRect(_settingsRoot, "ChatSettingsCard");
            _settingsCard.anchorMin = new Vector2(0.5f, 0.5f);
            _settingsCard.anchorMax = new Vector2(0.5f, 0.5f);
            _settingsCard.pivot = new Vector2(0.5f, 0.5f);
            _settingsCard.sizeDelta = new Vector2(920f, 1480f);
            _settingsCard.anchoredPosition = Vector2.zero;
            var cardImage = _settingsCard.gameObject.AddComponent<Image>();
            cardImage.sprite = UiSprites.RoundedRect(40, 2);
            cardImage.type = Image.Type.Sliced;
            cardImage.color = new Color(0.045f, 0.060f, 0.085f, 0.97f);
            cardImage.raycastTarget = true;

            var title = CreateUiText(_settingsCard, "Title", ChatTexts.SettingsTitle, 40, TextMain,
                TextAnchor.MiddleLeft);
            title.rectTransform.anchorMin = new Vector2(0f, 1f);
            title.rectTransform.anchorMax = new Vector2(1f, 1f);
            title.rectTransform.pivot = new Vector2(0.5f, 1f);
            title.rectTransform.offsetMin = new Vector2(36f, -104f);
            title.rectTransform.offsetMax = new Vector2(-140f, -26f);

            _settingsStatusText = CreateUiText(_settingsCard, "Status", string.Empty, 26, AccentBlue,
                TextAnchor.MiddleLeft);
            _settingsStatusText.rectTransform.anchorMin = new Vector2(0f, 1f);
            _settingsStatusText.rectTransform.anchorMax = new Vector2(1f, 1f);
            _settingsStatusText.rectTransform.pivot = new Vector2(0.5f, 1f);
            _settingsStatusText.rectTransform.offsetMin = new Vector2(36f, -144f);
            _settingsStatusText.rectTransform.offsetMax = new Vector2(-140f, -104f);
            _settingsStatusText.horizontalOverflow = HorizontalWrapMode.Overflow;
            _settingsStatusText.verticalOverflow = VerticalWrapMode.Truncate;

            _settingsCloseButton = CreateUiButton(_settingsCard, "CloseButton", ChatTexts.CloseGlyph, 36,
                new Color(1f, 1f, 1f, 0.08f));
            var closeRect = _settingsCloseButton.GetComponent<RectTransform>();
            closeRect.anchorMin = new Vector2(1f, 1f);
            closeRect.anchorMax = new Vector2(1f, 1f);
            closeRect.pivot = new Vector2(1f, 1f);
            closeRect.sizeDelta = new Vector2(96f, 96f);
            closeRect.anchoredPosition = new Vector2(-24f, -22f);
            var closeGlyph = _settingsCloseButton.GetComponentInChildren<Text>(true);
            if (closeGlyph != null)
            {
                Stretch(closeGlyph.rectTransform, 0f, 0f, -8f, 8f);
            }
            _settingsCloseButton.onClick.AddListener(CloseSettings);

            var scrollGo = CreateRect(_settingsCard, "Scroll");
            scrollGo.anchorMin = Vector2.zero;
            scrollGo.anchorMax = Vector2.one;
            scrollGo.offsetMin = new Vector2(0f, 20f);
            scrollGo.offsetMax = new Vector2(-64f, -156f);
            _settingsScroll = scrollGo.gameObject.AddComponent<ScrollRect>();
            _settingsScroll.horizontal = false;
            _settingsScroll.vertical = true;
            _settingsScroll.movementType = ScrollRect.MovementType.Clamped;
            _settingsScroll.scrollSensitivity = 36f;

            var viewport = CreateRect(scrollGo, "Viewport");
            Stretch(viewport, 0f, 0f, 0f, 0f);
            viewport.gameObject.AddComponent<RectMask2D>();
            var viewportHit = viewport.gameObject.AddComponent<Image>();
            viewportHit.color = new Color(0f, 0f, 0f, 0f);
            viewportHit.raycastTarget = true;

            _settingsContent = CreateRect(viewport, "Content");
            _settingsContent.anchorMin = new Vector2(0f, 1f);
            _settingsContent.anchorMax = new Vector2(1f, 1f);
            _settingsContent.pivot = new Vector2(0.5f, 1f);
            _settingsContent.anchoredPosition = Vector2.zero;
            _settingsContent.sizeDelta = Vector2.zero;
            var layout = _settingsContent.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 14f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            layout.childAlignment = TextAnchor.UpperCenter;
            layout.padding = new RectOffset(28, 28, 12, 28);
            var fitter = _settingsContent.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            _settingsScroll.viewport = viewport;
            _settingsScroll.content = _settingsContent;
            AddSettingsScrollRail();

            AddAvatarSettingsSection();
            AddChatHistorySection();
            AddSettingsSection(ChatTexts.ApiSection);
            _apiBaseInput = AddSettingsField(ChatTexts.ApiBaseLabel, ChatTexts.ApiBasePlaceholder,
                false, 92f, 512);
            _apiModelInput = AddSettingsField(ChatTexts.ApiModelLabel, ChatTexts.ApiModelPlaceholder,
                false, 92f, 256);
            AddFetchRow();
            AddModelsListBlock();
            AddApiKeyBlock();

            AddChatBackgroundSection();

            AddSettingsSection(ChatTexts.PersonaSection);
            _personaNameInput = AddSettingsField(ChatTexts.PersonaNameLabel,
                ChatTexts.PersonaNamePlaceholder, false, 92f, ChatConfigStore.MaxNameLength);
            _personaDescInput = AddSettingsField(ChatTexts.PersonaDescLabel,
                ChatTexts.PersonaDescPlaceholder, true, 160f, ChatConfigStore.MaxTextLength);
            _personaStyleInput = AddSettingsField(ChatTexts.PersonaStyleLabel,
                ChatTexts.PersonaStylePlaceholder, true, 144f, ChatConfigStore.MaxTextLength);
            _personaGreetingInput = AddSettingsField(ChatTexts.PersonaGreetingLabel,
                ChatTexts.PersonaGreetingPlaceholder, true, 144f, ChatConfigStore.MaxTextLength);
            AddFreePromptControls();

            AddExprToggleRow();
            _saveSettingsButton = AddSettingsButtonRow(ChatTexts.SaveSettings, SaveSettingsFromUi, true);

            _settingsRoot.gameObject.SetActive(false);
        }

        private void AddSettingsScrollRail()
        {
            _settingsScrollbarRoot = CreateRect(_settingsCard, "SettingsScrollRail");
            _settingsScrollbarRoot.anchorMin = new Vector2(1f, 0f);
            _settingsScrollbarRoot.anchorMax = new Vector2(1f, 1f);
            _settingsScrollbarRoot.pivot = new Vector2(1f, 0.5f);
            _settingsScrollbarRoot.offsetMin = new Vector2(-64f, 20f);
            _settingsScrollbarRoot.offsetMax = new Vector2(-8f, -156f);
            var hitImage = _settingsScrollbarRoot.gameObject.AddComponent<Image>();
            hitImage.sprite = UiSprites.RoundedRect(28, 2);
            hitImage.type = Image.Type.Sliced;
            hitImage.color = new Color(0f, 0f, 0f, 0f);
            hitImage.raycastTarget = true;

            var track = CreateRect(_settingsScrollbarRoot, "Track");
            track.anchorMin = new Vector2(0.5f, 0f);
            track.anchorMax = new Vector2(0.5f, 1f);
            track.pivot = new Vector2(0.5f, 0.5f);
            track.sizeDelta = new Vector2(24f, 0f);
            track.anchoredPosition = Vector2.zero;
            var trackImage = track.gameObject.AddComponent<Image>();
            trackImage.sprite = UiSprites.RoundedRect(12, 2);
            trackImage.type = Image.Type.Sliced;
            trackImage.color = new Color(1f, 1f, 1f, 0.12f);
            trackImage.raycastTarget = false;

            var handle = CreateRect(track, "Handle");
            var handleImage = handle.gameObject.AddComponent<Image>();
            handleImage.sprite = UiSprites.RoundedRect(12, 2);
            handleImage.type = Image.Type.Sliced;
            handleImage.color = new Color(0.55f, 0.78f, 1f, 0.78f);
            handleImage.raycastTarget = false;
            _settingsScrollbarHandle = handle;
            _settingsScrollRail = _settingsScrollbarRoot.gameObject.AddComponent<ChatSettingsScrollRail>();
            _settingsScrollRail.Configure(_settingsScroll, _settingsScrollbarRoot, handle);
        }

        private void AddSettingsSection(string title)
        {
            var text = CreateUiText(_settingsContent, "Section_" + title, title, 30, AccentBlue,
                TextAnchor.MiddleLeft);
            var element = text.gameObject.AddComponent<LayoutElement>();
            element.preferredHeight = 56f;
            element.minHeight = 56f;
            text.rectTransform.offsetMin = new Vector2(4f, 0f);
            text.rectTransform.offsetMax = new Vector2(-4f, 0f);
        }

        private InputField AddSettingsField(string label, string placeholder, bool multiline,
            float fieldHeight, int characterLimit)
        {
            var block = CreateRect(_settingsContent, "Field_" + label);
            var le = block.gameObject.AddComponent<LayoutElement>();
            le.preferredHeight = 44f + 8f + fieldHeight;
            le.minHeight = 44f + 8f + fieldHeight;

            var labelText = CreateUiText(block, "Label", label, 28, TextSub, TextAnchor.MiddleLeft);
            labelText.rectTransform.anchorMin = new Vector2(0f, 1f);
            labelText.rectTransform.anchorMax = new Vector2(1f, 1f);
            labelText.rectTransform.pivot = new Vector2(0.5f, 1f);
            labelText.rectTransform.offsetMin = new Vector2(4f, -44f);
            labelText.rectTransform.offsetMax = new Vector2(-4f, 0f);

            Image bg;
            Text text;
            Text ph;
            var font = multiline ? 30 : 32;
            var field = CreateUiInputField(block, "Input", placeholder, font, multiline,
                characterLimit, out bg, out text, out ph);
            var rect = (RectTransform)field.transform;
            rect.anchorMin = new Vector2(0f, 0f);
            rect.anchorMax = new Vector2(1f, 0f);
            rect.pivot = new Vector2(0.5f, 0f);
            rect.sizeDelta = new Vector2(0f, fieldHeight);
            rect.anchoredPosition = Vector2.zero;
            return field;
        }

        private void AddFetchRow()
        {
            var row = CreateRect(_settingsContent, "FetchRow");
            var le = row.gameObject.AddComponent<LayoutElement>();
            le.preferredHeight = 104f;
            le.minHeight = 104f;

            _fetchModelsButton = CreateUiButton(row, "FetchModelsButton", ChatTexts.ApiFetchModels, 30,
                new Color(0.20f, 0.45f, 0.78f, 0.90f));
            var fetchRect = _fetchModelsButton.GetComponent<RectTransform>();
            fetchRect.anchorMin = new Vector2(0f, 0.5f);
            fetchRect.anchorMax = new Vector2(0f, 0.5f);
            fetchRect.pivot = new Vector2(0f, 0.5f);
            fetchRect.sizeDelta = new Vector2(280f, 84f);
            fetchRect.anchoredPosition = new Vector2(4f, 0f);
            _fetchModelsButton.onClick.AddListener(FetchModelsFromUi);

            _modelsStatusText = CreateUiText(row, "ModelsStatus", string.Empty, 26, TextSub,
                TextAnchor.MiddleRight);
            _modelsStatusText.rectTransform.anchorMin = new Vector2(0f, 0f);
            _modelsStatusText.rectTransform.anchorMax = new Vector2(1f, 1f);
            _modelsStatusText.rectTransform.offsetMin = new Vector2(304f, 0f);
            _modelsStatusText.rectTransform.offsetMax = new Vector2(-4f, 0f);
            _modelsStatusText.horizontalOverflow = HorizontalWrapMode.Overflow;
            _modelsStatusText.verticalOverflow = VerticalWrapMode.Truncate;
        }

        private void AddModelsListBlock()
        {
            _modelsListRoot = CreateRect(_settingsContent, "ModelsList");
            var le = _modelsListRoot.gameObject.AddComponent<LayoutElement>();
            le.preferredHeight = 300f;
            le.minHeight = 300f;
            var bg = _modelsListRoot.gameObject.AddComponent<Image>();
            bg.sprite = UiSprites.RoundedRect(22, 2);
            bg.type = Image.Type.Sliced;
            bg.color = new Color(1f, 1f, 1f, 0.05f);
            bg.raycastTarget = true;

            var scrollGo = CreateRect(_modelsListRoot, "Scroll");
            Stretch(scrollGo, 4f, -4f, 4f, -4f);
            _modelsScroll = scrollGo.gameObject.AddComponent<ScrollRect>();
            _modelsScroll.horizontal = false;
            _modelsScroll.vertical = true;
            _modelsScroll.movementType = ScrollRect.MovementType.Clamped;
            _modelsScroll.scrollSensitivity = 30f;

            var viewport = CreateRect(scrollGo, "Viewport");
            Stretch(viewport, 0f, 0f, 0f, 0f);
            viewport.gameObject.AddComponent<RectMask2D>();
            var viewportHit = viewport.gameObject.AddComponent<Image>();
            viewportHit.color = new Color(0f, 0f, 0f, 0f);
            viewportHit.raycastTarget = true;

            _modelsContent = CreateRect(viewport, "Content");
            _modelsContent.anchorMin = new Vector2(0f, 1f);
            _modelsContent.anchorMax = new Vector2(1f, 1f);
            _modelsContent.pivot = new Vector2(0.5f, 1f);
            _modelsContent.anchoredPosition = Vector2.zero;
            _modelsContent.sizeDelta = Vector2.zero;
            var layout = _modelsContent.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 8f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            layout.padding = new RectOffset(8, 8, 8, 8);
            var fitter = _modelsContent.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            _modelsScroll.viewport = viewport;
            _modelsScroll.content = _modelsContent;
            _modelsListRoot.gameObject.SetActive(false);
        }

        private void AddApiKeyBlock()
        {
            const float fieldHeight = 92f;
            var block = CreateRect(_settingsContent, "Field_" + ChatTexts.ApiKeyLabel);
            var le = block.gameObject.AddComponent<LayoutElement>();
            le.preferredHeight = 44f + 8f + fieldHeight;
            le.minHeight = 44f + 8f + fieldHeight;

            var labelText = CreateUiText(block, "Label", ChatTexts.ApiKeyLabel, 28, TextSub,
                TextAnchor.MiddleLeft);
            labelText.rectTransform.anchorMin = new Vector2(0f, 1f);
            labelText.rectTransform.anchorMax = new Vector2(1f, 1f);
            labelText.rectTransform.pivot = new Vector2(0.5f, 1f);
            labelText.rectTransform.offsetMin = new Vector2(4f, -44f);
            labelText.rectTransform.offsetMax = new Vector2(-4f, 0f);

            Image bg;
            Text text;
            Text ph;
            _apiKeyInput = CreateUiInputField(block, "Input", ChatTexts.ApiKeyPlaceholder, 32,
                false, 512, out bg, out text, out ph);
            _apiKeyState = new SecretKeyField(_apiKeyInput);
            var fieldRect = (RectTransform)_apiKeyInput.transform;
            fieldRect.anchorMin = new Vector2(0f, 0f);
            fieldRect.anchorMax = new Vector2(1f, 0f);
            fieldRect.pivot = new Vector2(0.5f, 0f);
            fieldRect.offsetMin = new Vector2(0f, 0f);
            fieldRect.offsetMax = new Vector2(-104f, fieldHeight);

            _clearKeyButton = CreateUiButton(block, "ClearKeyButton", ChatTexts.ApiKeyClear, 32,
                new Color(0.42f, 0.16f, 0.16f, 0.88f));
            var clearRect = _clearKeyButton.GetComponent<RectTransform>();
            clearRect.anchorMin = new Vector2(1f, 0f);
            clearRect.anchorMax = new Vector2(1f, 0f);
            clearRect.pivot = new Vector2(1f, 0f);
            clearRect.sizeDelta = new Vector2(92f, fieldHeight);
            clearRect.anchoredPosition = new Vector2(0f, 0f);
            var clearGlyph = _clearKeyButton.GetComponentInChildren<Text>(true);
            if (clearGlyph != null)
            {
                Stretch(clearGlyph.rectTransform, 0f, 0f, -8f, 8f);
            }
            _clearKeyButton.onClick.AddListener(ClearApiKeyFromUi);
        }

        private void AddFreePromptControls()
        {
            var toggleRow = CreateRect(_settingsContent, "FreePromptToggleRow");
            var toggleLe = toggleRow.gameObject.AddComponent<LayoutElement>();
            toggleLe.preferredHeight = 104f;
            toggleLe.minHeight = 104f;
            var toggleBg = toggleRow.gameObject.AddComponent<Image>();
            toggleBg.sprite = UiSprites.RoundedRect(22, 2);
            toggleBg.type = Image.Type.Sliced;
            toggleBg.color = new Color(1f, 1f, 1f, 0.06f);
            toggleBg.raycastTarget = true;
            _freePromptToggleButton = toggleRow.gameObject.AddComponent<Button>();
            _freePromptToggleButton.targetGraphic = toggleBg;
            _freePromptToggleButton.onClick.AddListener(ToggleFreePromptFromUi);

            var toggleLabel = CreateUiText(toggleRow, "Label", ChatTexts.FreePromptToggleLabel, 28,
                TextMain, TextAnchor.MiddleLeft);
            toggleLabel.rectTransform.anchorMin = new Vector2(0f, 0f);
            toggleLabel.rectTransform.anchorMax = new Vector2(1f, 1f);
            toggleLabel.rectTransform.offsetMin = new Vector2(24f, 0f);
            toggleLabel.rectTransform.offsetMax = new Vector2(-164f, 0f);

            _freePromptToggleTrack = CreateUiImage(toggleRow, "Track", UiSprites.RoundedRect(34, 2));
            _freePromptToggleTrack.rectTransform.anchorMin = new Vector2(1f, 0.5f);
            _freePromptToggleTrack.rectTransform.anchorMax = new Vector2(1f, 0.5f);
            _freePromptToggleTrack.rectTransform.pivot = new Vector2(1f, 0.5f);
            _freePromptToggleTrack.rectTransform.sizeDelta = new Vector2(120f, 64f);
            _freePromptToggleTrack.rectTransform.anchoredPosition = new Vector2(-24f, 0f);
            _freePromptToggleTrack.color = new Color(1f, 1f, 1f, 0.16f);

            var knob = CreateUiImage(_freePromptToggleTrack.transform, "Knob", UiSprites.RoundedRect(28, 2));
            _freePromptToggleKnob = knob.rectTransform;
            _freePromptToggleKnob.anchorMin = new Vector2(0f, 0.5f);
            _freePromptToggleKnob.anchorMax = new Vector2(0f, 0.5f);
            _freePromptToggleKnob.pivot = new Vector2(0f, 0.5f);
            _freePromptToggleKnob.sizeDelta = new Vector2(52f, 52f);
            _freePromptToggleKnob.anchoredPosition = new Vector2(6f, 0f);
            knob.color = new Color(0.95f, 0.97f, 1f, 1f);

            var hintRow = CreateRect(_settingsContent, "FreePromptHintRow");
            var hintLe = hintRow.gameObject.AddComponent<LayoutElement>();
            hintLe.preferredHeight = 88f;
            hintLe.minHeight = 88f;
            var hint = CreateUiText(hintRow, "Hint", ChatTexts.FreePromptHint, 23, TextSub,
                TextAnchor.MiddleLeft);
            Stretch(hint.rectTransform, 4f, -4f, 0f, 0f);
            hint.horizontalOverflow = HorizontalWrapMode.Wrap;
            hint.verticalOverflow = VerticalWrapMode.Truncate;

            _freePromptInput = AddSettingsField(ChatTexts.FreePromptFieldLabel,
                ChatTexts.FreePromptPlaceholder, true, 240f,
                ChatConfigStore.MaxFreePromptLength);
        }

        private void AddExprToggleRow()
        {
            var row = CreateRect(_settingsContent, "ExprToggleRow");
            var le = row.gameObject.AddComponent<LayoutElement>();
            le.preferredHeight = 112f;
            le.minHeight = 112f;
            var bg = row.gameObject.AddComponent<Image>();
            bg.sprite = UiSprites.RoundedRect(22, 2);
            bg.type = Image.Type.Sliced;
            bg.color = new Color(1f, 1f, 1f, 0.06f);
            bg.raycastTarget = true;
            _exprToggleButton = row.gameObject.AddComponent<Button>();
            _exprToggleButton.targetGraphic = bg;
            _exprToggleButton.onClick.AddListener(ToggleExprControlFromUi);

            var label = CreateUiText(row, "Label", ChatTexts.ExprToggleLabel, 28, TextMain,
                TextAnchor.MiddleLeft);
            label.rectTransform.anchorMin = new Vector2(0f, 0f);
            label.rectTransform.anchorMax = new Vector2(1f, 1f);
            label.rectTransform.offsetMin = new Vector2(24f, 0f);
            label.rectTransform.offsetMax = new Vector2(-164f, 0f);

            _exprToggleTrack = CreateUiImage(row, "Track", UiSprites.RoundedRect(34, 2));
            _exprToggleTrack.rectTransform.anchorMin = new Vector2(1f, 0.5f);
            _exprToggleTrack.rectTransform.anchorMax = new Vector2(1f, 0.5f);
            _exprToggleTrack.rectTransform.pivot = new Vector2(1f, 0.5f);
            _exprToggleTrack.rectTransform.sizeDelta = new Vector2(120f, 64f);
            _exprToggleTrack.rectTransform.anchoredPosition = new Vector2(-24f, 0f);
            _exprToggleTrack.color = new Color(1f, 1f, 1f, 0.16f);

            var knob = CreateUiImage(_exprToggleTrack.transform, "Knob", UiSprites.RoundedRect(28, 2));
            _exprToggleKnob = knob.rectTransform;
            _exprToggleKnob.anchorMin = new Vector2(0f, 0.5f);
            _exprToggleKnob.anchorMax = new Vector2(0f, 0.5f);
            _exprToggleKnob.pivot = new Vector2(0f, 0.5f);
            _exprToggleKnob.sizeDelta = new Vector2(52f, 52f);
            _exprToggleKnob.anchoredPosition = new Vector2(6f, 0f);
            knob.color = new Color(0.95f, 0.97f, 1f, 1f);
        }

        private Button AddSettingsButtonRow(string label, Action onClick, bool primary)
        {
            var row = CreateRect(_settingsContent, "ButtonRow_" + label);
            var le = row.gameObject.AddComponent<LayoutElement>();
            le.preferredHeight = 116f;
            le.minHeight = 116f;
            var button = CreateUiButton(row, "Button", label, 34,
                primary ? new Color(0.20f, 0.45f, 0.78f, 0.95f) : new Color(1f, 1f, 1f, 0.10f));
            var rect = button.GetComponent<RectTransform>();
            Stretch(rect, 12f, -12f, 8f, -8f);
            button.onClick.AddListener(() => onClick());
            return button;
        }

        // ------------------------------------------------------------------ 设置逻辑

        public void OpenSettings()
        {
            HideInputContextMenu();
            if (!_open) return;
            EnsureBuilt();
            RefreshSettingsFields();
            RefreshAvatarSettingsUi();
            ClearFetchedModels();
            if (_settingsStatusText != null) _settingsStatusText.text = string.Empty;
            if (_modelsStatusText != null) _modelsStatusText.text = string.Empty;
            var rootSize = _uiRoot != null && _uiRoot.rect.width > 10f
                ? _uiRoot.rect.size : new Vector2(1080f, 1920f);
            if (_settingsCard != null)
            {
                _settingsCard.sizeDelta = new Vector2(Mathf.Min(920f, rootSize.x - 56f),
                    Mathf.Min(1480f, rootSize.y - 100f));
            }

            _settingsRoot.gameObject.SetActive(true);
            _settingsRoot.SetAsLastSibling();
            Canvas.ForceUpdateCanvases();
            RefreshSessionsList();
            Canvas.ForceUpdateCanvases();
            if (_settingsScroll != null)
            {
                _settingsScroll.verticalNormalizedPosition = 1f;
            }

            if (_settingsScrollRail != null)
            {
                _settingsScrollRail.RefreshHandle();
            }

            Debug.Log("CI_CHAT settings open model=[" + _modelId + "]");
        }

        public void CloseSettings()
        {
            if (!IsSettingsOpen) return;
            CloseSettingsInternal(true);
        }

        private void CloseSettingsInternal(bool log)
        {
            if (_settingsRoot == null) return;
            if (!_settingsRoot.gameObject.activeSelf) return;
            CloseConfirmCard();
            CloseRenameDialog();
            CloseErrorCard();
            CancelPendingFetch();
            if (_apiKeyState != null) _apiKeyState.CommitAndHide();
            foreach (var field in AllInputFields())
            {
                if (field != null && field.isFocused) field.DeactivateInputField();
            }

            _settingsRoot.gameObject.SetActive(false);
            if (log)
            {
                Debug.Log("CI_CHAT settings close");
            }
        }

        private void RefreshSettingsFields()
        {
            var llm = ChatConfigStore.LoadLlm();
            _modelConfig = ChatConfigStore.LoadModelConfig(_modelId);
            if (_apiBaseInput != null) _apiBaseInput.text = llm.baseUrl ?? string.Empty;
            if (_apiModelInput != null) _apiModelInput.text = llm.model ?? string.Empty;
            if (_apiKeyState != null) _apiKeyState.Load(llm.apiKey ?? string.Empty);
            else if (_apiKeyInput != null) _apiKeyInput.text = llm.apiKey ?? string.Empty;
            var persona = _modelConfig.persona ?? new ChatPersona();
            if (_personaNameInput != null) _personaNameInput.text = persona.name ?? string.Empty;
            if (_personaDescInput != null) _personaDescInput.text = persona.desc ?? string.Empty;
            if (_personaStyleInput != null) _personaStyleInput.text = persona.style ?? string.Empty;
            if (_personaGreetingInput != null) _personaGreetingInput.text = persona.greeting ?? string.Empty;
            if (_freePromptInput != null) _freePromptInput.text = persona.freePrompt ?? string.Empty;
            _freePromptEnabledValue = persona.freePromptEnabled;
            RefreshFreePromptToggleVisual();
            _exprControlValue = _modelConfig.exprControl;
            RefreshExprToggleVisual();
            RefreshBackgroundSettingsUi();
        }

        private void RefreshFreePromptToggleVisual()
        {
            if (_freePromptToggleTrack != null)
            {
                _freePromptToggleTrack.color = _freePromptEnabledValue
                    ? new Color(0.29f, 0.62f, 0.95f, 1f)
                    : new Color(1f, 1f, 1f, 0.16f);
            }

            if (_freePromptToggleKnob != null)
            {
                _freePromptToggleKnob.anchoredPosition = new Vector2(_freePromptEnabledValue ? 62f : 6f, 0f);
            }
        }

        private void ToggleFreePromptFromUi()
        {
            _freePromptEnabledValue = !_freePromptEnabledValue;
            RefreshFreePromptToggleVisual();
            Debug.Log("CI_CHAT freePromptEnabled=" + (_freePromptEnabledValue ? "1" : "0"));
        }

        private void RefreshExprToggleVisual()
        {
            if (_exprToggleTrack != null)
            {
                _exprToggleTrack.color = _exprControlValue
                    ? new Color(0.29f, 0.62f, 0.95f, 1f)
                    : new Color(1f, 1f, 1f, 0.16f);
            }

            if (_exprToggleKnob != null)
            {
                _exprToggleKnob.anchoredPosition = new Vector2(_exprControlValue ? 62f : 6f, 0f);
            }
        }

        private void SetSettingsStatus(string text, bool error)
        {
            if (_settingsStatusText == null) return;
            _settingsStatusText.text = text ?? string.Empty;
            _settingsStatusText.color = error ? new Color(1f, 0.62f, 0.62f, 1f) : AccentBlue;
        }

        public void SaveSettingsForTest()
        {
            SaveSettingsFromUi();
        }

        public void ClearHistoryForTest()
        {
            ClearHistoryFromUi();
        }

        public void ClearApiKeyForTest()
        {
            if (_clearKeyButton != null)
            {
                _clearKeyButton.onClick.Invoke();
            }
        }

        public void SetApiKeyEditingForTest(bool editing)
        {
            if (_apiKeyState != null) _apiKeyState.SetEditingForTest(editing);
        }

        public void SetApiKeyTextForTest(string text)
        {
            if (_apiKeyState != null) _apiKeyState.SetEditingTextForTest(text);
        }

        public void ToggleExprControlForTest()
        {
            ToggleExprControlFromUi();
        }

        public void ToggleFreePromptForTest()
        {
            ToggleFreePromptFromUi();
        }

        public void FetchModelsForTest()
        {
            if (_fetchModelsButton != null)
            {
                _fetchModelsButton.onClick.Invoke();
            }
        }

        public void SelectModelFromListForTest(string name)
        {
            SelectModelFromList(name);
        }

        public bool ClickModelChipForTest(int index)
        {
            if (index < 0 || index >= _modelChipButtons.Count) return false;
            var button = _modelChipButtons[index];
            if (button == null) return false;
            button.onClick.Invoke();
            return true;
        }

        private void SaveSettingsFromUi()
        {
            var llm = ChatConfigStore.LoadLlm();
            llm.baseUrl = (_apiBaseInput != null ? _apiBaseInput.text : string.Empty).Trim();
            llm.apiKey = _apiKeyState != null
                ? _apiKeyState.CommitForAction()
                : (_apiKeyInput != null ? _apiKeyInput.text : string.Empty).Trim();
            llm.model = (_apiModelInput != null ? _apiModelInput.text : string.Empty).Trim();
            ChatConfigStore.SaveLlm(llm);
            if (_apiKeyState != null) _apiKeyState.CommitAndHide();

            var cfg = ChatConfigStore.LoadModelConfig(_modelId);
            if (cfg.persona == null) cfg.persona = new ChatPersona();
            cfg.persona.name = ChatConfigStore.TrimText(
                _personaNameInput != null ? _personaNameInput.text : string.Empty,
                ChatConfigStore.MaxNameLength);
            cfg.persona.desc = ChatConfigStore.TrimText(
                _personaDescInput != null ? _personaDescInput.text : string.Empty,
                ChatConfigStore.MaxTextLength);
            cfg.persona.style = ChatConfigStore.TrimText(
                _personaStyleInput != null ? _personaStyleInput.text : string.Empty,
                ChatConfigStore.MaxTextLength);
            cfg.persona.greeting = ChatConfigStore.TrimText(
                _personaGreetingInput != null ? _personaGreetingInput.text : string.Empty,
                ChatConfigStore.MaxTextLength);
            cfg.persona.freePrompt = ChatConfigStore.TrimText(
                _freePromptInput != null ? _freePromptInput.text : string.Empty,
                ChatConfigStore.MaxFreePromptLength);
            cfg.persona.freePromptEnabled = _freePromptEnabledValue;
            cfg.exprControl = _exprControlValue;
            ChatConfigStore.SaveModelConfig(cfg);
            _modelConfig = cfg;
            _characterName = PromptBuilder.ResolveName(cfg.persona, FallbackDisplayName());
            if (_titleText != null)
            {
                _titleText.text = _characterName;
            }

            var loadedHistory = ChatConfigStore.LoadHistory(_modelId);
            if (loadedHistory.Count == 0 && cfg.persona.greeting.Length > 0)
            {
                loadedHistory.Add(new ChatMessage("assistant", cfg.persona.greeting));
                ChatConfigStore.SaveHistory(_modelId, loadedHistory);
            }

            ReconcileHistoryWithStore(true, true);
            RefreshSessionsList();
            if (cfg.persona.freePromptEnabled && cfg.persona.freePrompt.Length == 0)
            {
                SetSettingsStatus(ChatTexts.FreePromptEmptyFallbackToast, true);
            }
            else
            {
                SetSettingsStatus(ChatTexts.SavedToast, false);
            }

            Debug.Log("CI_CHAT settings saved model=[" + _modelId + "] hasKey="
                + (llm.apiKey.Length > 0) + " exprControl=" + cfg.exprControl
                + " freePromptEnabled=" + (cfg.persona.freePromptEnabled ? "1" : "0")
                + " freePromptLen=" + cfg.persona.freePrompt.Length);
        }

        private void ClearApiKeyFromUi()
        {
            if (!ChatConfigStore.ClearApiKey())
            {
                SetSettingsStatus(ChatTexts.KeyClearFailedToast, true);
                Debug.Log("CI_CHAT key clear failed");
                return;
            }

            if (_apiKeyState != null)
            {
                _apiKeyState.Clear();
            }
            else if (_apiKeyInput != null)
            {
                _apiKeyInput.SetTextWithoutNotify(string.Empty);
            }

            SetSettingsStatus(ChatTexts.KeyClearedToast, false);
            Debug.Log("CI_CHAT key cleared");
        }

        private void ToggleExprControlFromUi()
        {
            var cfg = ChatConfigStore.LoadModelConfig(_modelId);
            cfg.exprControl = !cfg.exprControl;
            ChatConfigStore.SaveModelConfig(cfg);
            _modelConfig = cfg;
            _exprControlValue = cfg.exprControl;
            RefreshExprToggleVisual();
            Debug.Log("CI_CHAT exprControl=" + (cfg.exprControl ? "1" : "0"));
        }

        private void FetchModelsFromUi()
        {
            if (_fetchPending) return;
            var baseUrl = (_apiBaseInput != null ? _apiBaseInput.text : string.Empty).Trim();
            var key = _apiKeyState != null
                ? _apiKeyState.CommitForAction()
                : (_apiKeyInput != null ? _apiKeyInput.text : string.Empty).Trim();
            ClearFetchedModels();
            if (_modelsStatusText != null) _modelsStatusText.text = ChatTexts.FetchingModels;
            var cts = new CancellationTokenSource();
            _fetchCts = cts;
            _fetchPending = true;
            _fetchApiKey = key;
            _fetchTask = _service.FetchModelsAsync(baseUrl, key, cts.Token);
            UpdateSessionRenameButtons();
            Debug.Log("CI_CHAT models fetch start");
        }

        private void ProcessPendingFetch()
        {
            if (!_fetchPending || _fetchTask == null) return;
            if (!_fetchTask.IsCompleted) return;
            var task = _fetchTask;
            var cts = _fetchCts;
            var fetchKey = _fetchApiKey;
            _fetchTask = null;
            _fetchCts = null;
            _fetchApiKey = string.Empty;
            _fetchPending = false;
            UpdateSessionRenameButtons();
            LlmModelsResult result;
            if (task.IsFaulted)
            {
                var ex = task.Exception != null ? task.Exception.GetBaseException() : null;
                result = LlmModelsResult.Fail(ex != null
                    ? LlmClient.ScrubSecret(ex.Message, fetchKey)
                    : ChatTexts.UnknownError);
            }
            else if (task.IsCanceled)
            {
                result = LlmModelsResult.Cancel();
            }
            else
            {
                result = task.Result;
            }

            if (cts != null)
            {
                try
                {
                    cts.Dispose();
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[ChatPanel] 释放模型列表取消令牌失败：" + e.Message);
                }
            }

            if (result == null || result.Cancelled)
            {
                return;
            }

            if (!result.Ok)
            {
                if (_modelsStatusText != null)
                {
                    _modelsStatusText.text = string.Empty;
                }

                ShowErrorCard(ChatTexts.FetchModelsErrorTitle, result.Error);
                Debug.Log("CI_CHAT models fetch error=[" + result.Error + "]");
                return;
            }

            _fetchedModels.Clear();
            _fetchedModels.AddRange(result.Models);
            RebuildModelChips();
            if (_fetchedModels.Count == 0)
            {
                if (_modelsStatusText != null) _modelsStatusText.text = ChatTexts.NoModelsFound;
            }
            else
            {
                if (_modelsStatusText != null)
                {
                    _modelsStatusText.text = string.Format(ChatTexts.ModelsCountFormat,
                        _fetchedModels.Count);
                }

                if (_apiModelInput != null && string.IsNullOrWhiteSpace(_apiModelInput.text))
                {
                    _apiModelInput.SetTextWithoutNotify(_fetchedModels[0]);
                }
            }

            Debug.Log("CI_CHAT models fetched count=" + _fetchedModels.Count);
        }

        private void ClearFetchedModels()
        {
            _fetchedModels.Clear();
            RebuildModelChips();
        }

        private void RebuildModelChips()
        {
            if (_modelsContent != null)
            {
                for (var i = _modelsContent.childCount - 1; i >= 0; i--)
                {
                    DestroyObject(_modelsContent.GetChild(i).gameObject);
                }
            }

            _modelChipButtons.Clear();
            if (_modelsListRoot == null) return;
            var show = _fetchedModels.Count > 0;
            _modelsListRoot.gameObject.SetActive(show);
            if (!show) return;
            for (var i = 0; i < _fetchedModels.Count; i++)
            {
                var name = _fetchedModels[i];
                var button = CreateUiButton(_modelsContent, "Model_" + i, name, 28,
                    new Color(1f, 1f, 1f, 0.10f));
                var le = button.gameObject.AddComponent<LayoutElement>();
                le.preferredHeight = 72f;
                le.minHeight = 72f;
                var text = button.GetComponentInChildren<Text>();
                if (text != null)
                {
                    text.alignment = TextAnchor.MiddleLeft;
                    text.rectTransform.offsetMin = new Vector2(24f, 0f);
                    text.rectTransform.offsetMax = new Vector2(-24f, 0f);
                }

                var captured = name;
                button.onClick.AddListener(() => SelectModelFromList(captured));
                _modelChipButtons.Add(button);
            }

            Canvas.ForceUpdateCanvases();
            if (_modelsContent != null)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(_modelsContent);
            }
        }

        private void SelectModelFromList(string name)
        {
            if (_apiModelInput == null || string.IsNullOrEmpty(name)) return;
            _apiModelInput.SetTextWithoutNotify(name);
            Debug.Log("CI_CHAT model picked=[" + name + "]");
        }

        private void CancelPendingFetch()
        {
            if (!_fetchPending)
            {
                return;
            }

            _fetchPending = false;
            var cts = _fetchCts;
            _fetchCts = null;
            _fetchTask = null;
            _fetchApiKey = string.Empty;
            UpdateSessionRenameButtons();
            if (cts != null)
            {
                try
                {
                    cts.Cancel();
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[ChatPanel] 取消模型列表请求失败：" + e.Message);
                }
            }
        }
    }
}
