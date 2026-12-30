using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using DeskPet.UI;
using Live2D.Cubism.Core;
using UnityEngine;
using UnityEngine.UI;

namespace DeskPet
{
    public sealed partial class SettingsPanel
    {
        private sealed class PresetRowUi
        {
            public string PresetId;
            public CustomPreset Preset;
            public Image Background;
            public Text Name;
            public Text Summary;
            public Text Missing;
            public Button Apply;
            public Button Edit;
            public Button Delete;
            public Button IdleToggle;
            public Image IdleToggleBackground;
            public Text IdleToggleLabel;
            public GameObject Root;
        }

        private sealed class WizardExpressionChip
        {
            public string Name;
            public Image Background;
            public Text Label;
        }

        private sealed class WizardActionRow
        {
            public string Name;
            public Image Background;
            public Text Label;
        }

        private sealed class WizardChoiceButton
        {
            public float Value;
            public Image Background;
            public Text Label;
            public Button Button;
        }

        private sealed class WizardSliderUi
        {
            public CustomPresetParamSpec Spec;
            public bool Advanced;
            public bool Warning;
            public ParamBridge Bridge;
            public string[] AvailableIds = new string[0];
            public string[] MissingIds = new string[0];
            public Slider Slider;
            public Text ValueText;
            public Text StatusText;
            public Button ClearButton;
            public RectTransform Row;
        }

        private const float PresetRowHeight = 286f;
        private const float PresetRowSpacing = 12f;
        private const float WizardSheetHeight = 1480f;
        private const float WizardHeaderHeight = 130f;
        private const float WizardBottomHeight = 156f;

        private static readonly float[] PresetDurationValues = { 5f, 10f, 20f, 30f, 0f };
        private static readonly float[] PresetFadeValues = { 0f, 0.25f, 0.5f, 1f };

        private readonly List<PresetRowUi> _presetRows = new List<PresetRowUi>();
        private readonly List<WizardExpressionChip> _wizardExprChips = new List<WizardExpressionChip>();
        private readonly List<WizardActionRow> _wizardActionRows = new List<WizardActionRow>();
        private readonly List<WizardChoiceButton> _wizardDurationButtons = new List<WizardChoiceButton>();
        private readonly List<WizardChoiceButton> _wizardFadeButtons = new List<WizardChoiceButton>();
        private readonly List<WizardSliderUi> _wizardSliderRows = new List<WizardSliderUi>();
        private readonly HashSet<string> _wizardTouched = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, float> _wizardValues = new Dictionary<string, float>(StringComparer.Ordinal);

        private PetPresetRunner _presetRunner;
        private RectTransform _presetActiveRow;
        private Image _presetActiveBackground;
        private Text _presetActiveText;
        private Button _presetEndButton;
        private RectTransform _presetSummaryRow;
        private Text _presetSummaryText;
        private RectTransform _presetListRoot;
        private LayoutElement _presetListLayout;
        private RectTransform _presetEmptyRow;
        private string _presetListSignature;

        private GameObject _presetDeleteConfirm;
        private Text _presetDeleteConfirmText;
        private string _pendingPresetDeleteId = string.Empty;
        private GameObject _presetDiscardConfirm;

        private RectTransform _presetWizardRoot;
        private RectTransform _presetWizardSheet;
        private Text _presetWizardTitle;
        private Text _presetWizardStepText;
        private ScrollRect _presetWizardScroll;
        private RectTransform _presetWizardContent;
        private GameObject _presetWizardScrollbar;
        private Button _presetWizardBack;
        private Button _presetWizardMiddle;
        private Button _presetWizardRight;
        private Text _presetWizardBackText;
        private Text _presetWizardMiddleText;
        private Text _presetWizardRightText;
        private bool _presetWizardOpen;
        private bool _wizardAdvancedExpanded;
        private bool _suppressWizardSliderEvents;
        private int _wizardStep;
        private bool _wizardDirty;
        private bool _wizardEditingExisting;
        private string _wizardMissingNotice = string.Empty;
        private CustomPreset _wizardDraft;
        private InputField _presetNameInput;
        private Text _presetNameErrorText;
        private Text _presetSummaryTextWizard;
        private Button _presetPreviewButton;
        private Button _wizardIdleToggleButton;
        private Text _wizardIdleToggleText;
        private GameObject _presetPreviewBar;
        private Text _presetPreviewText;
        private Button _presetPreviewEndButton;
        private bool _presetPreviewActive;
        private string _presetPreviewName = string.Empty;
        private bool _presetPanelOpenBeforePreview;
        private bool _presetPopupWasOpenBeforePreview;

        private CubismModel _presetUiModelRef;
        private string _presetUiModelId = string.Empty;
        private bool _presetUiModelInitialized;

        // ---------------------------------------------------------------- 入口/列表

        private void BuildPresetCard()
        {
            var parent = FindGroup(PresetTexts.GroupName);
            if (parent == null)
            {
                return;
            }

            _presetRows.Clear();
            _presetActiveRow = AddRow(parent, 126f);
            var activeBg = CreateImage(_presetActiveRow, "ActiveBg", UiSprites.RoundedRect(22, 2));
            Stretch(activeBg.rectTransform, 12f, -12f, 0f, 0f);
            activeBg.color = new Color(0.20f, 0.45f, 0.78f, 0.55f);
            _presetActiveBackground = activeBg;
            _presetActiveText = CreateText(_presetActiveRow, "ActiveText", string.Empty, 30, TextMain,
                TextAnchor.MiddleLeft);
            _presetActiveText.rectTransform.anchorMin = Vector2.zero;
            _presetActiveText.rectTransform.anchorMax = Vector2.one;
            _presetActiveText.rectTransform.offsetMin = new Vector2(28f, 0f);
            _presetActiveText.rectTransform.offsetMax = new Vector2(-190f, 0f);

            _presetEndButton = CreateButton(_presetActiveRow, "ActiveEnd", PresetTexts.ActiveEnd, 26,
                new Color(0.42f, 0.16f, 0.16f, 0.90f));
            var endRect = _presetEndButton.GetComponent<RectTransform>();
            endRect.anchorMin = new Vector2(1f, 0.5f);
            endRect.anchorMax = new Vector2(1f, 0.5f);
            endRect.pivot = new Vector2(1f, 0.5f);
            endRect.sizeDelta = new Vector2(150f, 80f);
            endRect.anchoredPosition = new Vector2(-20f, 0f);
            _presetEndButton.onClick.AddListener(OnPresetEndClicked);

            _presetSummaryRow = AddRow(parent, 72f);
            _presetSummaryText = CreateText(_presetSummaryRow, "SummaryText", string.Empty, 26, TextSub,
                TextAnchor.MiddleLeft);
            Stretch(_presetSummaryText.rectTransform, 24f, -24f, 0f, 0f);

            AddButtonRow(parent, PresetTexts.FromCurrentSave, OnPresetFromCurrentClicked, true);
            AddButtonRow(parent, PresetTexts.NewPreset, OnPresetNewClicked, false);

            _presetListRoot = AddRow(parent, 0f);
            _presetListLayout = _presetListRoot.GetComponent<LayoutElement>();
            var listLayout = _presetListRoot.gameObject.AddComponent<VerticalLayoutGroup>();
            listLayout.spacing = PresetRowSpacing;
            listLayout.childControlWidth = true;
            listLayout.childControlHeight = true;
            listLayout.childForceExpandWidth = true;
            listLayout.childForceExpandHeight = false;
            listLayout.padding = new RectOffset(0, 0, 0, 0);

            _presetEmptyRow = AddRow(parent, 270f);
            var emptyCard = CreateImage(_presetEmptyRow, "EmptyCard", UiSprites.RoundedRect(24, 2));
            Stretch(emptyCard.rectTransform, 12f, -12f, 0f, 0f);
            emptyCard.color = new Color(1f, 1f, 1f, 0.05f);
            var emptyTitle = CreateText(_presetEmptyRow, "EmptyTitle", PresetTexts.EmptyTitle, 34,
                TextMain, TextAnchor.MiddleCenter);
            emptyTitle.rectTransform.anchorMin = new Vector2(0f, 0.5f);
            emptyTitle.rectTransform.anchorMax = new Vector2(1f, 0.5f);
            emptyTitle.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            emptyTitle.rectTransform.sizeDelta = new Vector2(0f, 60f);
            emptyTitle.rectTransform.anchoredPosition = new Vector2(0f, 34f);
            var emptyHint = CreateText(_presetEmptyRow, "EmptyHint", PresetTexts.EmptyHint, 24,
                TextSub, TextAnchor.MiddleCenter);
            emptyHint.rectTransform.anchorMin = new Vector2(0f, 0.5f);
            emptyHint.rectTransform.anchorMax = new Vector2(1f, 0.5f);
            emptyHint.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            emptyHint.rectTransform.sizeDelta = new Vector2(-80f, 96f);
            emptyHint.rectTransform.anchoredPosition = new Vector2(0f, -38f);

            TrackGroupForEmptyModel(parent);
            RememberPresetModelContext();
            RefreshPresetRows();
            RefreshPresetCardState();
        }

        private void RememberPresetModelContext()
        {
            var host = FindModelHost();
            _presetUiModelRef = host != null ? host.CurrentModel : null;
            _presetUiModelId = host != null ? (host.CurrentId ?? string.Empty) : string.Empty;
            _presetUiModelInitialized = true;
        }

        private bool SyncPresetModelContext()
        {
            var host = FindModelHost();
            var model = host != null ? host.CurrentModel : null;
            var id = host != null ? (host.CurrentId ?? string.Empty) : string.Empty;
            if (!_presetUiModelInitialized)
            {
                _presetUiModelRef = model;
                _presetUiModelId = id;
                _presetUiModelInitialized = true;
                return false;
            }

            if (_presetUiModelRef == model && _presetUiModelId == id)
            {
                return false;
            }

            _presetUiModelRef = model;
            _presetUiModelId = id;
            ClosePresetOverlaysForModelChange();
            return true;
        }

        private void ClosePresetOverlaysForModelChange()
        {
            if (_presetPreviewActive)
            {
                EndPresetPreviewInternal();
            }

            if (_presetWizardOpen)
            {
                ClosePresetWizard(false);
            }

            var liveRunner = FindPresetRunner();
            if (liveRunner != null)
            {
                liveRunner.EndPreviewSession(true);
            }

            ClosePresetDeleteConfirm();
            ClosePresetDiscardConfirm();
            _presetListSignature = null;
        }

        private void RefreshPresetCardState()
        {
            if (_presetListRoot == null)
            {
                return;
            }

            var host = FindModelHost();
            var empty = IsEmptyModelState() || host == null || host.CurrentModel == null;
            var groupSelected = _selected == PresetTexts.GroupName && !empty;
            var modelId = CurrentModelId();
            var presets = GetSortedPresetsForCurrentModel();
            var signature = ComputePresetListSignature(modelId, presets);
            if (signature != _presetListSignature)
            {
                RefreshPresetRows();
                presets = GetSortedPresetsForCurrentModel();
            }

            var runner = FindPresetRunner();
            var active = groupSelected && runner != null && runner.IsActive;
            if (_presetActiveRow != null)
            {
                _presetActiveRow.gameObject.SetActive(active);
                if (active)
                {
                    if (runner.IsEnding)
                    {
                        _presetActiveText.text = PresetTexts.Format(
                            PresetTexts.ActiveEndingFormat, runner.ActivePresetName);
                    }
                    else
                    {
                        var remaining = Mathf.CeilToInt(runner.RemainingSeconds);
                        _presetActiveText.text = PresetTexts.Format(
                            PresetTexts.ActiveApplyingFormat, runner.ActivePresetName, remaining);
                    }

                    if (_presetEndButton != null)
                    {
                        _presetEndButton.interactable = !runner.IsEnding;
                    }
                }
            }

            if (_presetSummaryRow != null)
            {
                _presetSummaryRow.gameObject.SetActive(groupSelected);
            }

            if (_presetSummaryText != null)
            {
                var displayName = host != null && !string.IsNullOrEmpty(host.CurrentDisplayName)
                    ? host.CurrentDisplayName : PresetTexts.NoModelName;
                _presetSummaryText.text = PresetTexts.Format(
                    PresetTexts.CurrentModelFormat, displayName, presets.Count);
            }

            if (_presetListRoot != null)
            {
                _presetListRoot.gameObject.SetActive(groupSelected && presets.Count > 0);
            }

            if (_presetEmptyRow != null)
            {
                _presetEmptyRow.gameObject.SetActive(groupSelected && presets.Count == 0);
            }

            UpdatePresetRowHighlights(runner);
        }

        private void RefreshPresetRows()
        {
            if (_presetListRoot == null)
            {
                return;
            }

            for (var i = _presetListRoot.childCount - 1; i >= 0; i--)
            {
                DestroyUi(_presetListRoot.GetChild(i).gameObject);
            }

            _presetRows.Clear();
            var presets = GetSortedPresetsForCurrentModel();
            var modelId = CurrentModelId();
            var runner = FindPresetRunner();
            var exprNames = CurrentExpressionNames();
            var motionNames = CurrentMotionNames();
            var paramIds = CurrentAvailableParamIds();
            for (var i = 0; i < presets.Count; i++)
            {
                var preset = presets[i];
                var resolution = CustomPresetCatalog.Resolve(preset, exprNames, motionNames, paramIds);
                var row = CreatePresetRowUi(preset, resolution, runner);
                _presetRows.Add(row);
            }

            var count = _presetRows.Count;
            var height = count <= 0
                ? 0f
                : count * PresetRowHeight + (count - 1) * PresetRowSpacing;
            if (_presetListLayout != null)
            {
                _presetListLayout.preferredHeight = height;
                _presetListLayout.minHeight = height;
            }

            _presetListSignature = ComputePresetListSignature(modelId, presets);
            UpdatePresetRowHighlights(runner);
            AdjustPopupCardHeight();
        }

        private PresetRowUi CreatePresetRowUi(CustomPreset preset, CustomPresetResolution resolution,
            PetPresetRunner runner)
        {
            var rowGo = CreateRect(_presetListRoot, "Preset_" + preset.id);
            rowGo.gameObject.AddComponent<LayoutElement>().preferredHeight = PresetRowHeight;
            var background = CreateImage(rowGo, "Background", UiSprites.RoundedRect(22, 2));
            Stretch(background.rectTransform, 0f, 0f, 0f, 0f);
            background.color = new Color(1f, 1f, 1f, 0.08f);
            background.raycastTarget = true;
            var row = new PresetRowUi
            {
                PresetId = preset.id,
                Preset = preset,
                Background = background,
                Root = rowGo.gameObject
            };

            var name = CreateText(rowGo, "Name", preset.name ?? string.Empty, 32, TextMain,
                TextAnchor.UpperLeft);
            name.rectTransform.anchorMin = new Vector2(0f, 1f);
            name.rectTransform.anchorMax = new Vector2(1f, 1f);
            name.rectTransform.pivot = new Vector2(0f, 1f);
            name.rectTransform.sizeDelta = new Vector2(-220f, 46f);
            name.rectTransform.anchoredPosition = new Vector2(24f, -14f);
            row.Name = name;

            var apply = CreateButton(rowGo, "Apply", PresetTexts.RowApply, 26,
                resolution.HasApplicable
                    ? new Color(0.20f, 0.45f, 0.78f, 0.95f)
                    : new Color(1f, 1f, 1f, 0.10f));
            var applyRect = apply.GetComponent<RectTransform>();
            applyRect.anchorMin = new Vector2(1f, 1f);
            applyRect.anchorMax = new Vector2(1f, 1f);
            applyRect.pivot = new Vector2(1f, 1f);
            applyRect.sizeDelta = new Vector2(150f, 82f);
            applyRect.anchoredPosition = new Vector2(-20f, -12f);
            apply.interactable = resolution.HasApplicable;
            var capturedPreset = preset;
            apply.onClick.AddListener(() => OnPresetApplyClicked(capturedPreset));
            row.Apply = apply;

            var summary = CreateText(rowGo, "Summary", BuildPresetRowSummary(preset), 23, TextSub,
                TextAnchor.UpperLeft);
            summary.rectTransform.anchorMin = new Vector2(0f, 1f);
            summary.rectTransform.anchorMax = new Vector2(1f, 1f);
            summary.rectTransform.pivot = new Vector2(0f, 1f);
            summary.rectTransform.sizeDelta = new Vector2(-220f, 38f);
            summary.rectTransform.anchoredPosition = new Vector2(24f, -64f);
            row.Summary = summary;

            var missingText = BuildPresetMissingText(resolution);
            var missing = CreateText(rowGo, "Missing", missingText, 22,
                resolution.HasApplicable
                    ? new Color(1f, 0.72f, 0.45f, 1f)
                    : new Color(1f, 0.55f, 0.55f, 1f),
                TextAnchor.UpperLeft);
            missing.rectTransform.anchorMin = new Vector2(0f, 1f);
            missing.rectTransform.anchorMax = new Vector2(1f, 1f);
            missing.rectTransform.pivot = new Vector2(0f, 1f);
            missing.rectTransform.sizeDelta = new Vector2(-360f, 76f);
            missing.rectTransform.anchoredPosition = new Vector2(24f, -106f);
            missing.gameObject.SetActive(!string.IsNullOrEmpty(missingText));
            row.Missing = missing;

            var idleToggle = CreateButton(rowGo, "IdleToggle",
                preset.idleEnabled ? PresetTexts.IdleToggleOn : PresetTexts.IdleToggleOff, 24,
                preset.idleEnabled
                    ? new Color(0.20f, 0.45f, 0.78f, 0.75f)
                    : new Color(1f, 1f, 1f, 0.12f));
            var idleRect = idleToggle.GetComponent<RectTransform>();
            idleRect.anchorMin = new Vector2(0f, 0f);
            idleRect.anchorMax = new Vector2(0f, 0f);
            idleRect.pivot = new Vector2(0f, 0f);
            idleRect.sizeDelta = new Vector2(230f, 62f);
            idleRect.anchoredPosition = new Vector2(20f, 14f);
            idleToggle.onClick.AddListener(() => OnPresetIdleToggleClicked(capturedPreset));
            row.IdleToggle = idleToggle;
            row.IdleToggleBackground = idleToggle.targetGraphic as Image;
            row.IdleToggleLabel = idleToggle.GetComponentInChildren<Text>();

            var edit = CreateButton(rowGo, "Edit", PresetTexts.RowEdit, 24,
                new Color(1f, 1f, 1f, 0.12f));
            var editRect = edit.GetComponent<RectTransform>();
            editRect.anchorMin = new Vector2(1f, 0f);
            editRect.anchorMax = new Vector2(1f, 0f);
            editRect.pivot = new Vector2(1f, 0f);
            editRect.sizeDelta = new Vector2(140f, 66f);
            editRect.anchoredPosition = new Vector2(-170f, 14f);
            edit.onClick.AddListener(() => OnPresetEditClicked(capturedPreset));
            row.Edit = edit;

            var delete = CreateButton(rowGo, "Delete", PresetTexts.RowDelete, 24,
                new Color(0.42f, 0.16f, 0.16f, 0.85f));
            var deleteRect = delete.GetComponent<RectTransform>();
            deleteRect.anchorMin = new Vector2(1f, 0f);
            deleteRect.anchorMax = new Vector2(1f, 0f);
            deleteRect.pivot = new Vector2(1f, 0f);
            deleteRect.sizeDelta = new Vector2(140f, 66f);
            deleteRect.anchoredPosition = new Vector2(-20f, 14f);
            delete.onClick.AddListener(() => OnPresetDeleteClicked(capturedPreset));
            row.Delete = delete;

            return row;
        }

        private void UpdatePresetRowHighlights(PetPresetRunner runner)
        {
            var activeId = runner != null && runner.IsActive ? runner.ActivePresetId : string.Empty;
            for (var i = 0; i < _presetRows.Count; i++)
            {
                var row = _presetRows[i];
                if (row.Background == null)
                {
                    continue;
                }

                var active = !string.IsNullOrEmpty(activeId) && row.PresetId == activeId;
                row.Background.color = active
                    ? new Color(0.20f, 0.45f, 0.78f, 0.45f)
                    : new Color(1f, 1f, 1f, 0.08f);
                var idleOn = row.Preset != null && row.Preset.idleEnabled;
                if (row.IdleToggleLabel != null)
                {
                    row.IdleToggleLabel.text = idleOn
                        ? PresetTexts.IdleToggleOn : PresetTexts.IdleToggleOff;
                }

                if (row.IdleToggleBackground != null)
                {
                    row.IdleToggleBackground.color = idleOn
                        ? new Color(0.20f, 0.45f, 0.78f, 0.75f)
                        : new Color(1f, 1f, 1f, 0.12f);
                }
            }
        }

        private void OnPresetIdleToggleClicked(CustomPreset preset)
        {
            if (preset == null)
            {
                return;
            }

            var turningOn = !preset.idleEnabled;
            var runner = FindPresetRunner();
            if (!turningOn && runner != null && (runner.IsActive || runner.IsEnding)
                && (runner.IsIdleApplied || runner.ActivePresetId == preset.id))
            {
                var completed = runner.EndImmediate("idleToggle");
                Debug.Log("CI_PRESET_UI idleToggle endActive id=" + preset.id
                    + " completed=" + completed);
            }

            preset.idleEnabled = turningOn;
            SettingsStore.Save();
            _presetListSignature = null;
            Debug.Log("CI_PRESET_UI idleToggle id=" + preset.id + " on=" + turningOn);
            RefreshPresetRows();
            RefreshPresetCardState();
        }

        private void UpdatePresetCardRuntime()
        {
            if (_presetPreviewActive)
            {
                UpdatePresetPreviewBar();
            }

            if (_presetWizardOpen)
            {
                return;
            }

            if (IsOpen && _selected == PresetTexts.GroupName)
            {
                RefreshPresetCardState();
            }
        }

        private void OnPresetFromCurrentClicked()
        {
            FinishActivePresetForWizard(FindPresetRunner(), "fromCurrent");
            OpenPresetWizard(null, true);
        }

        private void OnPresetNewClicked()
        {
            FinishActivePresetForWizard(FindPresetRunner(), "new");
            OpenPresetWizard(null, false);
        }

        private static void FinishActivePresetForWizard(PetPresetRunner runner, string reason)
        {
            if (runner == null || (!runner.IsActive && !runner.IsEnding))
            {
                return;
            }

            var activeId = runner.ActivePresetId;
            var completed = runner.EndImmediate(reason);
            Debug.Log("CI_PRESET_UI wizard preEnd id=" + activeId + " reason=" + reason
                + " completed=" + completed + " active=" + runner.IsActive
                + " ending=" + runner.IsEnding + " preview=" + runner.IsPreviewSessionActive);
        }

        private void OnPresetApplyClicked(CustomPreset preset)
        {
            if (preset == null)
            {
                return;
            }

            var runner = FindPresetRunner();
            if (runner == null)
            {
                Debug.LogWarning("CI_PRESET_UI apply missing runner");
                return;
            }

            var ok = runner.Apply(preset);
            Debug.Log("CI_PRESET_UI apply id=" + preset.id + " ok=" + ok);
            RefreshPresetCardState();
        }

        private void OnPresetEndClicked()
        {
            var runner = FindPresetRunner();
            if (runner == null)
            {
                return;
            }

            runner.End("manual");
            Debug.Log("CI_PRESET_UI end id=" + runner.ActivePresetId);
            RefreshPresetCardState();
        }

        private void OnPresetEditClicked(CustomPreset preset)
        {
            if (preset == null)
            {
                return;
            }

            var runner = FindPresetRunner();
            var wasActive = runner != null && (runner.IsActive || runner.IsEnding);
            FinishActivePresetForWizard(runner, "edit");
            if (wasActive && runner != null && !runner.IsActive && !runner.IsEnding)
            {
                Debug.Log("CI_PRESET_UI edit endActive id=" + preset.id);
            }

            OpenPresetWizard(preset, false);
        }

        private void OnPresetDeleteClicked(CustomPreset preset)
        {
            if (preset == null)
            {
                return;
            }

            _pendingPresetDeleteId = preset.id;
            ShowPresetDeleteConfirm(preset.name);
        }

        private void ShowPresetDeleteConfirm(string presetName)
        {
            if (_presetDeleteConfirm == null)
            {
                var root = CreateRect(_popupRoot, "PresetDeleteConfirm");
                Stretch(root, 0f, 0f, 0f, 0f);
                var dim = CreateImage(root, "Dim", null);
                Stretch(dim.rectTransform, 0f, 0f, 0f, 0f);
                dim.color = new Color(0f, 0f, 0f, 0.55f);
                dim.raycastTarget = false;
                dim.enabled = false;
                var card = CreateImage(root, "Card", UiSprites.RoundedRect(32, 2));
                card.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
                card.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
                card.rectTransform.sizeDelta = new Vector2(660f, 330f);
                card.color = new Color(18f / 255f, 23f / 255f, 30f / 255f, 0.98f);
                _presetDeleteConfirmText = CreateText(card.transform, "Text", string.Empty, 30,
                    TextMain, TextAnchor.MiddleCenter);
                _presetDeleteConfirmText.rectTransform.anchorMin = new Vector2(0f, 0.45f);
                _presetDeleteConfirmText.rectTransform.anchorMax = new Vector2(1f, 1f);
                _presetDeleteConfirmText.rectTransform.offsetMin = new Vector2(24f, 0f);
                _presetDeleteConfirmText.rectTransform.offsetMax = new Vector2(-24f, -20f);
                var cancel = CreateButton(card.transform, "Cancel", PresetTexts.Cancel, 26,
                    new Color(1f, 1f, 1f, 0.12f));
                var cancelRect = cancel.GetComponent<RectTransform>();
                cancelRect.anchorMin = new Vector2(0f, 0f);
                cancelRect.anchorMax = new Vector2(0.45f, 0f);
                cancelRect.offsetMin = new Vector2(20f, 20f);
                cancelRect.offsetMax = new Vector2(-8f, 92f);
                cancel.onClick.AddListener(ClosePresetDeleteConfirm);
                var confirm = CreateButton(card.transform, "Confirm", PresetTexts.ConfirmDelete, 26,
                    new Color(0.55f, 0.18f, 0.18f, 0.95f));
                var confirmRect = confirm.GetComponent<RectTransform>();
                confirmRect.anchorMin = new Vector2(0.55f, 0f);
                confirmRect.anchorMax = new Vector2(1f, 0f);
                confirmRect.offsetMin = new Vector2(8f, 20f);
                confirmRect.offsetMax = new Vector2(-20f, 92f);
                confirm.onClick.AddListener(ConfirmPresetDelete);
                _presetDeleteConfirm = root.gameObject;
            }

            if (_presetDeleteConfirmText != null)
            {
                _presetDeleteConfirmText.text = PresetTexts.Format(
                    PresetTexts.DeleteConfirmTitleFormat, presetName ?? string.Empty)
                    + "\n" + PresetTexts.DeleteConfirmBody;
            }

            _presetDeleteConfirm.SetActive(true);
            _presetDeleteConfirm.transform.SetAsLastSibling();
        }

        private void ClosePresetDeleteConfirm()
        {
            _pendingPresetDeleteId = string.Empty;
            if (_presetDeleteConfirm != null)
            {
                _presetDeleteConfirm.SetActive(false);
            }
        }

        private void ConfirmPresetDelete()
        {
            var id = _pendingPresetDeleteId;
            ClosePresetDeleteConfirm();
            if (string.IsNullOrEmpty(id))
            {
                return;
            }

            var settings = SettingsStore.Current;
            if (settings == null || settings.customPresets == null)
            {
                return;
            }

            var runner = FindPresetRunner();
            if (runner != null && (runner.IsActive || runner.IsEnding || runner.IsPreviewSessionActive))
            {
                var activeId = runner.ActivePresetId;
                var wasIdle = runner.IsIdleApplied;
                var completed = runner.EndImmediate("delete");
                Debug.Log("CI_PRESET_UI delete preEnd id=" + activeId + " target=" + id
                    + " idle=" + (wasIdle ? 1 : 0) + " completed=" + completed
                    + " active=" + runner.IsActive + " cleanup=" + runner.IsCleaningUp);
            }

            for (var i = settings.customPresets.Count - 1; i >= 0; i--)
            {
                var preset = settings.customPresets[i];
                if (preset != null && preset.id == id)
                {
                    settings.customPresets.RemoveAt(i);
                }
            }

            SettingsStore.Save();
            _presetListSignature = null;
            Debug.Log("CI_PRESET_UI delete id=" + id);
            RebuildLayout();
        }

        private void ShowPresetDiscardConfirm()
        {
            if (_presetDiscardConfirm == null)
            {
                var root = CreateRect(_popupRoot, "PresetDiscardConfirm");
                Stretch(root, 0f, 0f, 0f, 0f);
                var dim = CreateImage(root, "Dim", null);
                Stretch(dim.rectTransform, 0f, 0f, 0f, 0f);
                dim.color = new Color(0f, 0f, 0f, 0.55f);
                dim.raycastTarget = false;
                dim.enabled = false;
                var card = CreateImage(root, "Card", UiSprites.RoundedRect(32, 2));
                card.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
                card.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
                card.rectTransform.sizeDelta = new Vector2(620f, 300f);
                card.color = new Color(18f / 255f, 23f / 255f, 30f / 255f, 0.98f);
                var text = CreateText(card.transform, "Text",
                    PresetTexts.DiscardTitle + "\n" + PresetTexts.DiscardBody, 30, TextMain,
                    TextAnchor.MiddleCenter);
                text.rectTransform.anchorMin = new Vector2(0f, 0.42f);
                text.rectTransform.anchorMax = new Vector2(1f, 1f);
                text.rectTransform.offsetMin = new Vector2(20f, 0f);
                text.rectTransform.offsetMax = new Vector2(-20f, -10f);
                var cancel = CreateButton(card.transform, "Cancel", PresetTexts.DiscardCancel, 26,
                    new Color(1f, 1f, 1f, 0.12f));
                var cancelRect = cancel.GetComponent<RectTransform>();
                cancelRect.anchorMin = new Vector2(0f, 0f);
                cancelRect.anchorMax = new Vector2(0.45f, 0f);
                cancelRect.offsetMin = new Vector2(20f, 20f);
                cancelRect.offsetMax = new Vector2(-8f, 86f);
                cancel.onClick.AddListener(ClosePresetDiscardConfirm);
                var confirm = CreateButton(card.transform, "Confirm", PresetTexts.DiscardConfirm, 26,
                    new Color(0.55f, 0.18f, 0.18f, 0.95f));
                var confirmRect = confirm.GetComponent<RectTransform>();
                confirmRect.anchorMin = new Vector2(0.55f, 0f);
                confirmRect.anchorMax = new Vector2(1f, 0f);
                confirmRect.offsetMin = new Vector2(8f, 20f);
                confirmRect.offsetMax = new Vector2(-20f, 86f);
                confirm.onClick.AddListener(() =>
                {
                    ClosePresetDiscardConfirm();
                    ClosePresetWizard(true);
                });
                _presetDiscardConfirm = root.gameObject;
            }

            _presetDiscardConfirm.SetActive(true);
            _presetDiscardConfirm.transform.SetAsLastSibling();
        }

        private void ClosePresetDiscardConfirm()
        {
            if (_presetDiscardConfirm != null)
            {
                _presetDiscardConfirm.SetActive(false);
            }
        }

        // ---------------------------------------------------------------- 向导

        private void BuildPresetWizardOverlay()
        {
            _presetWizardRoot = CreateRect(_popupRoot, "PresetWizard");
            Stretch(_presetWizardRoot, 0f, 0f, 0f, 0f);
            var dim = CreateImage(_presetWizardRoot, "Dim", null);
            Stretch(dim.rectTransform, 0f, 0f, 0f, 0f);
            dim.color = new Color(0f, 0f, 0f, 0.55f);
            dim.raycastTarget = false;
            dim.enabled = false;

            var sheet = CreateImage(_presetWizardRoot, "Sheet", UiSprites.RoundedRect(44, 2));
            _presetWizardSheet = sheet.rectTransform;
            _presetWizardSheet.anchorMin = new Vector2(0.5f, 0f);
            _presetWizardSheet.anchorMax = new Vector2(0.5f, 0f);
            _presetWizardSheet.pivot = new Vector2(0.5f, 0f);
            _presetWizardSheet.sizeDelta = new Vector2(Layout.popupWidth, WizardSheetHeight);
            _presetWizardSheet.anchoredPosition = new Vector2(0f, 12f);
            sheet.color = new Color(14f / 255f, 20f / 255f, 28f / 255f, 0.995f);
            sheet.raycastTarget = true;

            var border = CreateImage(sheet.transform, "Border", UiSprites.RoundedOutline(44, 2));
            Stretch(border.rectTransform, 0f, 0f, 0f, 0f);
            border.color = new Color(110f / 255f, 170f / 255f, 255f / 255f, 0.34f);
            var fill = CreateImage(sheet.transform, "Fill", UiSprites.RoundedRect(42, 2));
            Stretch(fill.rectTransform, 3f, -3f, -3f, 3f);
            fill.color = new Color(18f / 255f, 25f / 255f, 35f / 255f, 0.99f);
            fill.raycastTarget = true;

            _presetWizardTitle = CreateText(sheet.transform, "Title", PresetTexts.WizardTitleNew,
                Layout.PopupTitleFont, TextMain, TextAnchor.MiddleLeft);
            _presetWizardTitle.rectTransform.anchorMin = new Vector2(0f, 1f);
            _presetWizardTitle.rectTransform.anchorMax = new Vector2(0f, 1f);
            _presetWizardTitle.rectTransform.pivot = new Vector2(0f, 1f);
            _presetWizardTitle.rectTransform.sizeDelta = new Vector2(430f, 72f);
            _presetWizardTitle.rectTransform.anchoredPosition = new Vector2(34f, -24f);

            _presetWizardStepText = CreateText(sheet.transform, "StepText", string.Empty, 26,
                TextSub, TextAnchor.MiddleRight);
            _presetWizardStepText.rectTransform.anchorMin = new Vector2(1f, 1f);
            _presetWizardStepText.rectTransform.anchorMax = new Vector2(1f, 1f);
            _presetWizardStepText.rectTransform.pivot = new Vector2(1f, 1f);
            _presetWizardStepText.rectTransform.sizeDelta = new Vector2(240f, 72f);
            _presetWizardStepText.rectTransform.anchoredPosition = new Vector2(-116f, -24f);

            var close = CreateButton(sheet.transform, "CloseButton", "✕", 34,
                new Color(1f, 1f, 1f, 0.08f));
            var closeRect = close.GetComponent<RectTransform>();
            closeRect.anchorMin = new Vector2(1f, 1f);
            closeRect.anchorMax = new Vector2(1f, 1f);
            closeRect.pivot = new Vector2(1f, 1f);
            closeRect.sizeDelta = new Vector2(Layout.popupCloseSize, Layout.popupCloseSize);
            closeRect.anchoredPosition = new Vector2(-16f, -18f);
            close.onClick.AddListener(RequestClosePresetWizard);

            var scrollGo = CreateRect(sheet.transform, "Scroll");
            Stretch(scrollGo, 24f, -24f, WizardHeaderHeight, WizardBottomHeight);
            _presetWizardScroll = scrollGo.gameObject.AddComponent<ScrollRect>();
            _presetWizardScroll.horizontal = false;
            _presetWizardScroll.vertical = true;
            _presetWizardScroll.movementType = ScrollRect.MovementType.Clamped;
            _presetWizardScroll.scrollSensitivity = 40f;

            var viewport = CreateRect(scrollGo, "Viewport");
            Stretch(viewport, 0f, 0f, 0f, 0f);
            viewport.gameObject.AddComponent<RectMask2D>();
            AddViewportRaycast(viewport);

            _presetWizardContent = CreateRect(viewport, "Content");
            _presetWizardContent.anchorMin = new Vector2(0f, 1f);
            _presetWizardContent.anchorMax = new Vector2(1f, 1f);
            _presetWizardContent.pivot = new Vector2(0.5f, 1f);
            _presetWizardContent.anchoredPosition = Vector2.zero;
            _presetWizardContent.sizeDelta = Vector2.zero;
            var contentLayout = _presetWizardContent.gameObject.AddComponent<VerticalLayoutGroup>();
            contentLayout.spacing = 16f;
            contentLayout.childControlWidth = true;
            contentLayout.childControlHeight = true;
            contentLayout.childForceExpandWidth = true;
            contentLayout.childForceExpandHeight = false;
            contentLayout.padding = new RectOffset(8, 36, 8, 30);
            var fitter = _presetWizardContent.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            _presetWizardScroll.viewport = viewport;
            _presetWizardScroll.content = _presetWizardContent;
            _presetWizardScrollbar = AddVerticalScrollbar(_presetWizardScroll, scrollGo, 0f);

            _presetWizardBack = CreateButton(sheet.transform, "WizardBack", PresetTexts.Prev, 30,
                new Color(1f, 1f, 1f, 0.10f));
            _presetWizardBack.onClick.AddListener(PreviousPresetWizardStep);
            _presetWizardMiddle = CreateButton(sheet.transform, "WizardMiddle", PresetTexts.Next, 30,
                new Color(0.20f, 0.45f, 0.78f, 0.95f));
            _presetWizardMiddle.onClick.AddListener(OnWizardMiddleClicked);
            _presetWizardRight = CreateButton(sheet.transform, "WizardRight",
                PresetTexts.SaveAndApply, 30, new Color(0.20f, 0.45f, 0.78f, 0.95f));
            _presetWizardRight.onClick.AddListener(OnWizardSaveAndApplyClicked);
            _presetWizardBackText = _presetWizardBack.GetComponentInChildren<Text>();
            _presetWizardMiddleText = _presetWizardMiddle.GetComponentInChildren<Text>();
            _presetWizardRightText = _presetWizardRight.GetComponentInChildren<Text>();
            LayoutWizardNav(0);

            _presetWizardRoot.gameObject.SetActive(false);
            BuildPresetPreviewBar();
        }

        private void BuildPresetPreviewBar()
        {
            var canvas = _panelRoot != null ? _panelRoot.parent : null;
            if (canvas == null)
            {
                return;
            }

            var barGo = CreateRect(canvas, "PresetPreviewBar");
            _presetPreviewBar = barGo.gameObject;
            barGo.anchorMin = new Vector2(0.5f, 0f);
            barGo.anchorMax = new Vector2(0.5f, 0f);
            barGo.pivot = new Vector2(0.5f, 0f);
            barGo.sizeDelta = new Vector2(Layout.popupWidth, 148f);
            barGo.anchoredPosition = new Vector2(0f, 28f);
            var bg = CreateImage(barGo, "Background", UiSprites.RoundedRect(32, 2));
            Stretch(bg.rectTransform, 0f, 0f, 0f, 0f);
            bg.color = new Color(14f / 255f, 20f / 255f, 28f / 255f, 0.98f);
            bg.raycastTarget = true;
            var border = CreateImage(barGo, "Border", UiSprites.RoundedOutline(32, 2));
            Stretch(border.rectTransform, 0f, 0f, 0f, 0f);
            border.color = new Color(110f / 255f, 170f / 255f, 255f / 255f, 0.45f);
            _presetPreviewText = CreateText(barGo, "Text", string.Empty, 30, TextMain,
                TextAnchor.MiddleLeft);
            _presetPreviewText.rectTransform.anchorMin = Vector2.zero;
            _presetPreviewText.rectTransform.anchorMax = Vector2.one;
            _presetPreviewText.rectTransform.offsetMin = new Vector2(30f, 0f);
            _presetPreviewText.rectTransform.offsetMax = new Vector2(-220f, 0f);
            _presetPreviewEndButton = CreateButton(barGo, "EndPreview", PresetTexts.PreviewEnd, 28,
                new Color(0.42f, 0.16f, 0.16f, 0.90f));
            var endRect = _presetPreviewEndButton.GetComponent<RectTransform>();
            endRect.anchorMin = new Vector2(1f, 0.5f);
            endRect.anchorMax = new Vector2(1f, 0.5f);
            endRect.pivot = new Vector2(1f, 0.5f);
            endRect.sizeDelta = new Vector2(190f, 90f);
            endRect.anchoredPosition = new Vector2(-24f, 0f);
            _presetPreviewEndButton.onClick.AddListener(EndPresetPreview);
            _presetPreviewBar.SetActive(false);
        }

        private void OpenPresetWizard(CustomPreset existing, bool fromCurrent)
        {
            var host = FindModelHost();
            if (host == null || host.CurrentModel == null || _presetWizardRoot == null)
            {
                return;
            }

            EnsurePresetWizardReady();
            FinishActivePresetForWizard(FindPresetRunner(), "wizard");
            if ((_expressions == null || _idleMotion == null) && host != null)
            {
                if (_expressions == null) _expressions = FindObjectOfType<PetExpressions>();
                if (_idleMotion == null) _idleMotion = FindObjectOfType<PetIdleMotion>();
            }

            var settings = SettingsStore.Current;
            var modelId = CurrentModelId();
            var exprNames = CurrentExpressionNames();
            var motionNames = CurrentMotionNames();
            var paramIds = CurrentAvailableParamIds();
            _wizardStep = 0;
            _wizardAdvancedExpanded = false;
            _wizardDirty = false;
            _wizardEditingExisting = existing != null;
            _wizardMissingNotice = string.Empty;
            _wizardTouched.Clear();
            _wizardValues.Clear();
            _wizardDraft = new CustomPreset
            {
                id = existing != null ? existing.id : NewPresetId(settings),
                name = existing != null ? (existing.name ?? string.Empty)
                    : SuggestPresetName(settings, modelId),
                modelId = modelId,
                expressionNames = new List<string>(),
                motionName = string.Empty,
                duration = existing != null ? existing.duration : CustomPresetCatalog.DefaultDuration,
                fade = existing != null ? existing.fade : CustomPresetCatalog.DefaultFade,
                createdAt = existing != null ? existing.createdAt : NowUnixMs(),
                idleEnabled = existing != null && existing.idleEnabled,
                @params = new List<CustomPresetParam>()
            };

            if (existing != null)
            {
                var resolution = CustomPresetCatalog.Resolve(existing, exprNames, motionNames, paramIds);
                for (var i = 0; i < resolution.Expressions.Count; i++)
                {
                    var hit = resolution.Expressions[i];
                    if (!_wizardDraft.expressionNames.Contains(hit))
                    {
                        PetExpressions.RemoveMutexPeers(_wizardDraft.expressionNames, hit);
                        _wizardDraft.expressionNames.Add(hit);
                    }
                }

                _wizardDraft.motionName = resolution.MotionName;
                for (var i = 0; i < resolution.Params.Count; i++)
                {
                    var item = resolution.Params[i];
                    _wizardTouched.Add(item.id);
                    _wizardValues[item.id] = item.value;
                }

                _wizardMissingNotice = BuildWizardMissingNotice(resolution);
            }
            else if (fromCurrent)
            {
                if (_expressions != null)
                {
                    var manual = _expressions.ManualNames;
                    if (manual != null)
                    {
                        for (var i = 0; i < manual.Count; i++)
                        {
                            var hit = ExpressionNames.Find(manual[i], exprNames);
                            if (hit == null || _wizardDraft.expressionNames.Contains(hit))
                            {
                                continue;
                            }

                            if (_wizardDraft.expressionNames.Count >= CustomPresetCatalog.MaxExpressionNames)
                            {
                                break;
                            }

                            PetExpressions.RemoveMutexPeers(_wizardDraft.expressionNames, hit);
                            _wizardDraft.expressionNames.Add(hit);
                        }
                    }
                }

                if (_idleMotion != null && _idleMotion.IsManualAction
                    && _idleMotion.HasAction(_idleMotion.CurrentAction))
                {
                    _wizardDraft.motionName = _idleMotion.CurrentAction;
                }

                var bridge = FindPresetBridge();
                if (bridge != null)
                {
                    for (var i = 0; i < CustomPresetCatalog.AllowedParamIds.Length; i++)
                    {
                        var id = CustomPresetCatalog.AllowedParamIds[i];
                        var parameter = bridge.Find(id);
                        if (parameter != null)
                        {
                            _wizardValues[id] = parameter.Value;
                        }
                    }
                }
            }

            _presetWizardOpen = true;
            _presetWizardRoot.gameObject.SetActive(true);
            if (_popupRoot != null)
            {
                _popupRoot.gameObject.SetActive(true);
                _popupRoot.SetAsLastSibling();
            }

            if (_popupScroll != null) _popupScroll.gameObject.SetActive(false);
            if (_popupScrollbar != null) _popupScrollbar.SetActive(false);
            if (_panelScrollbar != null) _panelScrollbar.SetActive(false);
            if (_pickerOpen) HideExpressionPicker();
            _presetWizardRoot.SetAsLastSibling();
            var liveRunner = FindPresetRunner();
            if (liveRunner != null)
            {
                if (liveRunner.IsActive || liveRunner.IsEnding)
                {
                    FinishActivePresetForWizard(liveRunner, "wizard");
                }

                if (liveRunner.IsPreviewSessionActive)
                {
                    liveRunner.EndPreviewSession(true);
                }

                liveRunner.BeginPreviewSession();
            }

            RefreshPresetWizardStep();
            ApplyWizardLivePreview();
            Debug.Log("CI_PRESET_UI wizard open edit=" + _wizardEditingExisting
                + " model=[" + modelId + "] fromCurrent=" + fromCurrent);
        }

        private void EnsurePresetWizardReady()
        {
            if (_presetWizardRoot == null && _popupRoot != null)
            {
                BuildPresetWizardOverlay();
            }
        }

        private void RequestClosePresetWizard()
        {
            if (!_presetWizardOpen)
            {
                return;
            }

            if (_wizardDirty)
            {
                ShowPresetDiscardConfirm();
                return;
            }

            ClosePresetWizard(true);
        }

        private void ClosePresetWizard(bool restoreParentScroll)
        {
            if (_presetNameInput != null && _presetNameInput.isFocused)
            {
                _presetNameInput.DeactivateInputField();
            }

            var liveRunner = FindPresetRunner();
            if (liveRunner != null)
            {
                liveRunner.EndPreviewSession(true);
            }

            ClearWizardStepContent();
            _presetWizardOpen = false;
            _wizardDirty = false;
            _wizardDraft = null;
            _wizardTouched.Clear();
            _wizardValues.Clear();
            ClosePresetDiscardConfirm();
            if (_presetWizardRoot != null)
            {
                _presetWizardRoot.gameObject.SetActive(false);
            }

            if (restoreParentScroll && _popupRoot != null && _popupRoot.gameObject.activeSelf)
            {
                if (_popupScroll != null) _popupScroll.gameObject.SetActive(true);
                if (_popupScrollbar != null) _popupScrollbar.SetActive(true);
                if (_panelScrollbar != null) _panelScrollbar.SetActive(true);
                if (_popupTitle != null) _popupTitle.text = _selected;
            }

            Debug.Log("CI_PRESET_UI wizard close");
        }

        private void RefreshPresetWizardStep()
        {
            if (!_presetWizardOpen || _presetWizardRoot == null)
            {
                return;
            }

            if (_presetWizardTitle != null)
            {
                _presetWizardTitle.text = _wizardEditingExisting
                    ? PresetTexts.WizardTitleEdit : PresetTexts.WizardTitleNew;
            }

            if (_presetWizardStepText != null)
            {
                _presetWizardStepText.text = PresetTexts.Format(
                    PresetTexts.WizardStepFormat, _wizardStep + 1, 5);
            }

            var previousSuppress = _suppressWizardSliderEvents;
            _suppressWizardSliderEvents = true;
            try
            {
                ClearWizardStepContent();
                if (!string.IsNullOrEmpty(_wizardMissingNotice))
                {
                    AddWizardNotice(_wizardMissingNotice);
                }

                switch (_wizardStep)
                {
                    case 0:
                        BuildWizardExpressionStep();
                        break;
                    case 1:
                        BuildWizardParamsStep();
                        break;
                    case 2:
                        BuildWizardActionStep();
                        break;
                    case 3:
                        BuildWizardTimingStep();
                        break;
                    case 4:
                        BuildWizardNameStep();
                        break;
                    default:
                        throw new ArgumentOutOfRangeException(nameof(_wizardStep), _wizardStep,
                            "未知预设向导步骤");
                }

                RefreshWizardNav();
                Canvas.ForceUpdateCanvases();
                LayoutRebuilder.ForceRebuildLayoutImmediate(_presetWizardContent);
                if (_presetWizardScroll != null)
                {
                    _presetWizardScroll.verticalNormalizedPosition = 1f;
                }
            }
            finally
            {
                _suppressWizardSliderEvents = previousSuppress;
            }
        }

        private void ClearWizardStepContent()
        {
            var previousSuppress = _suppressWizardSliderEvents;
            _suppressWizardSliderEvents = true;
            try
            {
                if (_presetNameInput != null && _presetNameInput.isFocused)
                {
                    _presetNameInput.DeactivateInputField();
                }

                if (_presetWizardContent != null)
                {
                    for (var i = _presetWizardContent.childCount - 1; i >= 0; i--)
                    {
                        DestroyUi(_presetWizardContent.GetChild(i).gameObject);
                    }
                }
            }
            finally
            {
                _suppressWizardSliderEvents = previousSuppress;
            }

            _wizardExprChips.Clear();
            _wizardActionRows.Clear();
            _wizardDurationButtons.Clear();
            _wizardFadeButtons.Clear();
            _wizardSliderRows.Clear();
            _presetNameInput = null;
            _presetNameErrorText = null;
            _presetSummaryTextWizard = null;
            _presetPreviewButton = null;
            _wizardIdleToggleButton = null;
            _wizardIdleToggleText = null;
        }

        private void AddWizardNotice(string text)
        {
            var row = CreateRect(_presetWizardContent, "Notice");
            row.gameObject.AddComponent<LayoutElement>().preferredHeight = 116f;
            var bg = CreateImage(row, "Bg", UiSprites.RoundedRect(20, 2));
            Stretch(bg.rectTransform, 0f, 0f, 0f, 0f);
            bg.color = new Color(1f, 0.60f, 0.30f, 0.16f);
            var label = CreateText(row, "Text", text, 24, new Color(1f, 0.78f, 0.55f, 1f),
                TextAnchor.MiddleLeft);
            Stretch(label.rectTransform, 20f, -20f, 8f, -8f);
        }

        private Text AddWizardText(string name, string content, int size, Color color, float height,
            TextAnchor anchor = TextAnchor.UpperLeft)
        {
            var text = CreateText(_presetWizardContent, name, content, size, color, anchor);
            var element = text.gameObject.AddComponent<LayoutElement>();
            element.preferredHeight = height;
            element.minHeight = height;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.lineSpacing = 1.15f;
            return text;
        }

        private void BuildWizardExpressionStep()
        {
            AddWizardText("StepExprTitle", PresetTexts.StepExpr, 34, TextMain, 54);
            AddWizardText("StepExprHint", PresetTexts.StepExprHint, 24, TextSub, 50);
            var names = CurrentExpressionNames();
            if (names.Count == 0)
            {
                AddWizardText("StepExprEmpty", PresetTexts.StepExprEmpty, 28, TextSub, 170,
                    TextAnchor.MiddleCenter);
                return;
            }

            var columns = 3;
            var rowCount = (names.Count + columns - 1) / columns;
            var gridGo = CreateRect(_presetWizardContent, "ExprGrid");
            var element = gridGo.gameObject.AddComponent<LayoutElement>();
            var gridHeight = rowCount * 96f - 12f;
            element.preferredHeight = gridHeight;
            element.minHeight = gridHeight;
            var grid = gridGo.gameObject.AddComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(236f, 84f);
            grid.spacing = new Vector2(12f, 12f);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = columns;
            grid.childAlignment = TextAnchor.UpperLeft;
            grid.padding = new RectOffset(0, 0, 0, 0);

            for (var i = 0; i < names.Count; i++)
            {
                var expressionName = names[i];
                var selected = _wizardDraft.expressionNames.Contains(expressionName);
                var chipImage = CreateImage(gridGo, "ExprChip_" + i, UiSprites.RoundedRect(22, 2));
                chipImage.color = selected
                    ? new Color(0.20f, 0.45f, 0.78f, 0.95f)
                    : new Color(1f, 1f, 1f, 0.10f);
                chipImage.raycastTarget = true;
                var button = chipImage.gameObject.AddComponent<Button>();
                button.targetGraphic = chipImage;
                var label = CreateText(chipImage.transform, "Text", expressionName, 26,
                    selected ? Color.white : TextMain, TextAnchor.MiddleCenter);
                Stretch(label.rectTransform, 6f, -6f, 0f, 0f);
                var captured = expressionName;
                button.onClick.AddListener(() => ToggleWizardExpression(captured));
                _wizardExprChips.Add(new WizardExpressionChip
                {
                    Name = expressionName,
                    Background = chipImage,
                    Label = label
                });
            }
        }

        private void ToggleWizardExpression(string name)
        {
            if (!_presetWizardOpen || _wizardDraft == null || string.IsNullOrEmpty(name))
            {
                return;
            }

            if (_wizardDraft.expressionNames.Contains(name))
            {
                _wizardDraft.expressionNames.Remove(name);
            }
            else
            {
                if (_wizardDraft.expressionNames.Count >= CustomPresetCatalog.MaxExpressionNames)
                {
                    return;
                }

                PetExpressions.RemoveMutexPeers(_wizardDraft.expressionNames, name);
                _wizardDraft.expressionNames.Add(name);
            }

            _wizardDirty = true;
            RefreshPresetWizardStep();
            ApplyWizardLivePreview();
        }

        private void ApplyWizardLivePreview()
        {
            if (!_presetWizardOpen || _wizardDraft == null)
            {
                return;
            }

            var runner = FindPresetRunner();
            if (runner == null)
            {
                return;
            }

            if (!runner.IsPreviewSessionActive && !runner.BeginPreviewSession())
            {
                return;
            }

            runner.ApplyPreviewDraft(BuildDraftFromWizard(true), false);
        }

        private void BuildWizardParamsStep()
        {
            AddWizardText("StepParamsTitle", PresetTexts.StepParams, 34, TextMain, 54);
            AddWizardText("StepParamsHint", PresetTexts.StepParamsHint, 24, TextSub, 50);
            var bridge = FindPresetBridge();
            var specs = CustomPresetCatalog.ParamSpecs;
            var supportedAll = 0;
            if (bridge != null)
            {
                for (var i = 0; i < specs.Length; i++)
                {
                    if (bridge.Find(specs[i].Id) != null) supportedAll++;
                }
            }

            AddWizardText("StepParamsSupport",
                PresetTexts.Format(PresetTexts.ParamSupportFormat, supportedAll, specs.Length),
                22, TextSub, 38);

            AddWizardSectionHeader(PresetTexts.ParamCommonSection);
            var commonCount = 0;
            for (var i = 0; i < CustomPresetCatalog.CommonParamIds.Length; i++)
            {
                var id = CustomPresetCatalog.CommonParamIds[i];
                var spec = CustomPresetCatalog.FindParamSpec(id);
                if (spec == null || bridge == null || bridge.Find(id) == null) continue;
                AddWizardSliderRow(spec, bridge, id);
                commonCount++;
            }

            var hasMore = false;
            var hasAdvanced = false;
            for (var i = 0; i < specs.Length; i++)
            {
                if (specs[i].IsCommon) continue;
                if (bridge == null || bridge.Find(specs[i].Id) == null) continue;
                if (CustomPresetCatalog.IsAdvancedParam(specs[i].Id)) hasAdvanced = true;
                else hasMore = true;
            }

            if (hasMore)
            {
                AddWizardSectionHeader(PresetTexts.ParamMoreSection);
                for (var g = 0; g < CustomPresetCatalog.GroupOrder.Length; g++)
                {
                    var group = CustomPresetCatalog.GroupOrder[g];
                    var headerAdded = false;
                    for (var i = 0; i < specs.Length; i++)
                    {
                        var spec = specs[i];
                        if (spec.IsCommon || spec.Group != group) continue;
                        if (CustomPresetCatalog.IsAdvancedParam(spec.Id)) continue;
                        if (bridge == null || bridge.Find(spec.Id) == null) continue;
                        if (!headerAdded)
                        {
                            AddWizardGroupHeader(group);
                            headerAdded = true;
                        }

                        AddWizardSliderRow(spec, bridge, spec.Id);
                    }
                }
            }

            if (hasAdvanced)
            {
                AddWizardAdvancedHeader();
                for (var g = 0; g < CustomPresetCatalog.GroupOrder.Length; g++)
                {
                    var group = CustomPresetCatalog.GroupOrder[g];
                    var headerAdded = false;
                    for (var i = 0; i < specs.Length; i++)
                    {
                        var spec = specs[i];
                        if (spec.IsCommon || spec.Group != group) continue;
                        if (!CustomPresetCatalog.IsAdvancedParam(spec.Id)) continue;
                        if (bridge == null || bridge.Find(spec.Id) == null) continue;
                        if (!_wizardAdvancedExpanded)
                        {
                            continue;
                        }

                        if (!headerAdded)
                        {
                            if (_wizardAdvancedExpanded) AddWizardGroupHeader(group);
                            headerAdded = true;
                        }

                        AddWizardSliderRow(spec, bridge, spec.Id);
                    }
                }
            }

            if (supportedAll == 0 && commonCount == 0)
            {
                AddWizardText("StepParamsNone", PresetTexts.ParamNone, 28, TextSub, 130,
                    TextAnchor.MiddleCenter);
            }
        }

        private void AddWizardSectionHeader(string text)
        {
            AddWizardText("Section_" + text, text, 30, AccentBlue, 62, TextAnchor.MiddleLeft);
        }

        private void AddWizardGroupHeader(string text)
        {
            AddWizardText("Group_" + text, text, 25, TextSub, 46, TextAnchor.MiddleLeft);
        }

        private void AddWizardAdvancedHeader()
        {
            var row = CreateRect(_presetWizardContent, "Section_Advanced");
            row.gameObject.AddComponent<LayoutElement>().preferredHeight = 64f;
            var bg = CreateImage(row, "Bg", UiSprites.RoundedRect(18, 2));
            Stretch(bg.rectTransform, 0f, 0f, 0f, 0f);
            bg.color = _wizardAdvancedExpanded
                ? new Color(0.72f, 0.42f, 0.10f, 0.28f)
                : new Color(0.72f, 0.42f, 0.10f, 0.16f);
            bg.raycastTarget = true;
            var button = bg.gameObject.AddComponent<Button>();
            button.targetGraphic = bg;
            var label = CreateText(bg.transform, "Text",
                PresetTexts.ParamAdvancedSection + "  "
                + (_wizardAdvancedExpanded ? PresetTexts.ParamAdvancedCollapse
                    : PresetTexts.ParamAdvancedExpand),
                27, new Color(1f, 0.80f, 0.42f, 1f), TextAnchor.MiddleLeft);
            Stretch(label.rectTransform, 18f, -18f, 0f, 0f);
            button.onClick.AddListener(ToggleWizardAdvanced);
            AddWizardText("AdvancedWarning", PresetTexts.ParamAdvancedWarning,
                22, new Color(1f, 0.80f, 0.42f, 0.95f), 68);
        }

        private void ToggleWizardAdvanced()
        {
            if (!_presetWizardOpen) return;
            _wizardAdvancedExpanded = !_wizardAdvancedExpanded;
            RefreshPresetWizardStep();
        }

        private void AddWizardSliderRow(CustomPresetParamSpec spec, ParamBridge bridge, string id)
        {
            var row = CreateRect(_presetWizardContent, "Param_" + spec.Id);
            row.gameObject.AddComponent<LayoutElement>().preferredHeight = 222f;
            var bg = CreateImage(row, "Bg", UiSprites.RoundedRect(22, 2));
            Stretch(bg.rectTransform, 0f, 0f, 0f, 0f);
            bg.color = new Color(1f, 1f, 1f, 0.04f);

            var label = CreateText(row, "Label", spec.Label, 30, TextMain, TextAnchor.MiddleLeft);
            label.rectTransform.anchorMin = new Vector2(0f, 1f);
            label.rectTransform.anchorMax = new Vector2(0f, 1f);
            label.rectTransform.pivot = new Vector2(0f, 1f);
            label.rectTransform.sizeDelta = new Vector2(440f, 54f);
            label.rectTransform.anchoredPosition = new Vector2(24f, -10f);

            var status = CreateText(row, "Status", string.Empty, 22, TextSub, TextAnchor.MiddleLeft);
            status.rectTransform.anchorMin = new Vector2(0f, 1f);
            status.rectTransform.anchorMax = new Vector2(1f, 1f);
            status.rectTransform.pivot = new Vector2(0f, 1f);
            status.rectTransform.sizeDelta = new Vector2(-360f, 40f);
            status.rectTransform.anchoredPosition = new Vector2(24f, -64f);

            var valueText = CreateText(row, "Value", "0%", 30, AccentBlue, TextAnchor.MiddleRight);
            valueText.rectTransform.anchorMin = new Vector2(1f, 1f);
            valueText.rectTransform.anchorMax = new Vector2(1f, 1f);
            valueText.rectTransform.pivot = new Vector2(1f, 1f);
            valueText.rectTransform.sizeDelta = new Vector2(140f, 52f);
            valueText.rectTransform.anchoredPosition = new Vector2(-24f, -10f);

            var clear = CreateButton(row, "Clear", PresetTexts.StepParamClear, 22,
                new Color(1f, 1f, 1f, 0.12f));
            var clearRect = clear.GetComponent<RectTransform>();
            clearRect.anchorMin = new Vector2(1f, 1f);
            clearRect.anchorMax = new Vector2(1f, 1f);
            clearRect.pivot = new Vector2(1f, 1f);
            clearRect.sizeDelta = new Vector2(130f, 58f);
            clearRect.anchoredPosition = new Vector2(-174f, -8f);

            var sliderGo = CreateRect(row, "Slider");
            Stretch(sliderGo, 24f, -24f, 116f, 36f);
            var track = CreateImage(sliderGo, "Background", UiSprites.RoundedRect(10, 2));
            Stretch(track.rectTransform, 0f, 0f, 0f, 0f);
            track.color = new Color(1f, 1f, 1f, 0.14f);
            track.raycastTarget = true;
            var fillArea = CreateRect(sliderGo, "Fill Area");
            Stretch(fillArea, 0f, 0f, 0f, 0f);
            var fill = CreateImage(fillArea, "Fill", UiSprites.RoundedRect(8, 2));
            Stretch(fill.rectTransform, 0f, 0f, 0f, 0f);
            fill.color = AccentBlue;
            fill.raycastTarget = false;
            var handleArea = CreateRect(sliderGo, "Handle Slide Area");
            Stretch(handleArea, 22f, -22f, 0f, 0f);
            var handle = CreateImage(handleArea, "Handle", UiSprites.RoundedRect(22, 2));
            handle.rectTransform.sizeDelta = new Vector2(Layout.sliderHandleSize, Layout.sliderHandleSize);
            handle.color = new Color(0.95f, 0.97f, 1f, 1f);
            handle.raycastTarget = true;

            var slider = sliderGo.gameObject.AddComponent<Slider>();
            slider.direction = Slider.Direction.LeftToRight;
            slider.fillRect = fill.rectTransform;
            slider.handleRect = handle.rectTransform;
            slider.targetGraphic = handle;
            slider.minValue = -100f;
            slider.maxValue = 100f;
            slider.wholeNumbers = true;

            var routerGo = CreateRect(sliderGo, "DragRouter");
            Stretch(routerGo, 0f, 0f, 0f, 0f);
            var routerImage = routerGo.gameObject.AddComponent<Image>();
            routerImage.color = new Color(1f, 1f, 1f, 0f);
            routerImage.raycastTarget = true;
            var router = routerGo.gameObject.AddComponent<SliderDragRouter>();
            router.Configure(slider, _presetWizardScroll);

            var availableIds = new[] { id };
            var firstParam = bridge.Find(id);
            var ratio = 0f;
            if (firstParam != null)
            {
                float raw;
                if (!_wizardValues.TryGetValue(id, out raw))
                {
                    raw = firstParam.DefaultValue;
                }

                ratio = CustomPresetCatalog.ValueToRatio(raw, firstParam.MinimumValue,
                    firstParam.DefaultValue, firstParam.MaximumValue);
            }

            slider.SetValueWithoutNotify(Mathf.Round(ratio * 100f));
            valueText.text = Mathf.RoundToInt(ratio * 100f) + "%";
            var touched = IsAnyWizardTouched(availableIds);
            var advanced = CustomPresetCatalog.IsAdvancedParam(spec.Id);
            var warning = CustomPresetCatalog.IsVisualWarningParam(spec.Id);
            status.text = BuildWizardSliderStatus(touched, null, warning);
            clear.interactable = touched;

            var ui = new WizardSliderUi
            {
                Spec = spec,
                Advanced = advanced,
                Warning = warning,
                Bridge = bridge,
                AvailableIds = availableIds,
                MissingIds = new string[0],
                Slider = slider,
                ValueText = valueText,
                StatusText = status,
                ClearButton = clear,
                Row = row
            };
            slider.onValueChanged.AddListener(value => OnWizardSliderChanged(ui, value));
            clear.onClick.AddListener(() => ClearWizardSlider(ui));
            _wizardSliderRows.Add(ui);
        }

        private bool IsAnyWizardTouched(string[] ids)
        {
            if (ids == null)
            {
                return false;
            }

            for (var i = 0; i < ids.Length; i++)
            {
                if (_wizardTouched.Contains(ids[i]))
                {
                    return true;
                }
            }

            return false;
        }

        private static string BuildWizardSliderStatus(bool touched, string[] missingIds,
            bool advanced = false)
        {
            var text = touched ? PresetTexts.StepParamTouched : PresetTexts.StepParamUntouched;
            if (missingIds != null && missingIds.Length > 0)
            {
                text += " · " + PresetTexts.Format(PresetTexts.StepParamPartialFormat,
                    string.Join("/", missingIds));
            }

            if (advanced)
            {
                text += " · " + PresetTexts.ParamAdvancedRowWarning;
            }

            return text;
        }

        private void OnWizardSliderChanged(WizardSliderUi ui, float value)
        {
            if (_suppressWizardSliderEvents || !_presetWizardOpen || _wizardDraft == null
                || ui == null || ui.Bridge == null)
            {
                return;
            }

            var ratio = Mathf.Clamp(value / 100f, -1f, 1f);
            for (var i = 0; i < ui.AvailableIds.Length; i++)
            {
                var id = ui.AvailableIds[i];
                var parameter = ui.Bridge.Find(id);
                if (parameter == null)
                {
                    continue;
                }

                var raw = CustomPresetCatalog.RatioToValue(ratio, parameter.MinimumValue,
                    parameter.DefaultValue, parameter.MaximumValue);
                _wizardValues[id] = raw;
                _wizardTouched.Add(id);
            }

            if (ui.ValueText != null)
            {
                ui.ValueText.text = Mathf.RoundToInt(value) + "%";
            }

            if (ui.StatusText != null)
            {
                ui.StatusText.text = BuildWizardSliderStatus(true, ui.MissingIds, ui.Warning);
            }

            if (ui.ClearButton != null)
            {
                ui.ClearButton.interactable = true;
            }

            _wizardDirty = true;
            ApplyWizardLivePreview();
        }

        private void ClearWizardSlider(WizardSliderUi ui)
        {
            if (!_presetWizardOpen || ui == null)
            {
                return;
            }

            for (var i = 0; i < ui.AvailableIds.Length; i++)
            {
                var id = ui.AvailableIds[i];
                _wizardTouched.Remove(id);
                _wizardValues.Remove(id);
            }

            if (ui.Slider != null)
            {
                ui.Slider.SetValueWithoutNotify(0f);
            }

            if (ui.ValueText != null)
            {
                ui.ValueText.text = "0%";
            }

            if (ui.StatusText != null)
            {
                ui.StatusText.text = BuildWizardSliderStatus(false, ui.MissingIds, ui.Warning);
            }

            if (ui.ClearButton != null)
            {
                ui.ClearButton.interactable = false;
            }

            _wizardDirty = true;
            ApplyWizardLivePreview();
        }

        private void BuildWizardActionStep()
        {
            AddWizardText("StepMotionTitle", PresetTexts.StepMotion, 34, TextMain, 54);
            AddWizardText("StepMotionHint", PresetTexts.StepMotionHint, 24, TextSub, 50);
            var actions = CurrentMotionNames();
            if (actions.Count == 0)
            {
                AddWizardText("StepMotionEmpty", PresetTexts.StepMotionEmpty, 28, TextSub, 170,
                    TextAnchor.MiddleCenter);
                return;
            }

            AddWizardActionRow(string.Empty, PresetTexts.StepMotionNone);
            for (var i = 0; i < actions.Count; i++)
            {
                AddWizardActionRow(actions[i], actions[i]);
            }
        }

        private void AddWizardActionRow(string actionName, string label)
        {
            var rowGo = CreateRect(_presetWizardContent, "ActionRow_" + label);
            rowGo.gameObject.AddComponent<LayoutElement>().preferredHeight = 98f;
            var selected = string.Equals(_wizardDraft.motionName ?? string.Empty, actionName ?? string.Empty,
                StringComparison.Ordinal);
            var bg = CreateImage(rowGo, "Background", UiSprites.RoundedRect(22, 2));
            Stretch(bg.rectTransform, 0f, 0f, 0f, 0f);
            bg.color = selected
                ? new Color(0.20f, 0.45f, 0.78f, 0.95f)
                : new Color(1f, 1f, 1f, 0.08f);
            bg.raycastTarget = true;
            var button = bg.gameObject.AddComponent<Button>();
            button.targetGraphic = bg;
            var text = CreateText(bg.transform, "Text", label, 28,
                selected ? Color.white : TextMain, TextAnchor.MiddleLeft);
            Stretch(text.rectTransform, 28f, -28f, 0f, 0f);
            var captured = actionName ?? string.Empty;
            button.onClick.AddListener(() => SelectWizardAction(captured));
            _wizardActionRows.Add(new WizardActionRow
            {
                Name = actionName ?? string.Empty,
                Background = bg,
                Label = text
            });
        }

        private void SelectWizardAction(string name)
        {
            if (!_presetWizardOpen || _wizardDraft == null)
            {
                return;
            }

            _wizardDraft.motionName = name ?? string.Empty;
            _wizardDirty = true;
            RefreshPresetWizardStep();
            ApplyWizardLivePreview();
        }

        private void BuildWizardTimingStep()
        {
            var durationLabels = new[]
            {
                PresetTexts.Duration5, PresetTexts.Duration10, PresetTexts.Duration20,
                PresetTexts.Duration30, PresetTexts.DurationManual
            };
            AddWizardChoiceGrid(PresetTexts.StepTimingDuration, durationLabels, PresetDurationValues,
                _wizardDraft.duration, value =>
                {
                    _wizardDraft.duration = value;
                    _wizardDirty = true;
                    RefreshPresetWizardStep();
                }, _wizardDurationButtons);
            var fadeLabels = new[]
            {
                PresetTexts.Fade0, PresetTexts.Fade025, PresetTexts.Fade05, PresetTexts.Fade1
            };
            AddWizardChoiceGrid(PresetTexts.StepTimingFade, fadeLabels, PresetFadeValues,
                _wizardDraft.fade, value =>
                {
                    _wizardDraft.fade = value;
                    _wizardDirty = true;
                    RefreshPresetWizardStep();
                }, _wizardFadeButtons);
            AddWizardText("StepTimingHint", PresetTexts.StepTimingHint, 24, TextSub, 110);
        }

        private void AddWizardChoiceGrid(string title, string[] labels, float[] values,
            float selectedValue, Action<float> onPick, List<WizardChoiceButton> store)
        {
            AddWizardText("Title_" + title, title, 32, TextMain, 56);
            var columns = 3;
            var rowCount = (values.Length + columns - 1) / columns;
            var gridGo = CreateRect(_presetWizardContent, "Grid_" + title);
            var element = gridGo.gameObject.AddComponent<LayoutElement>();
            var height = rowCount * 94f - 12f;
            element.preferredHeight = height;
            element.minHeight = height;
            var grid = gridGo.gameObject.AddComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(236f, 82f);
            grid.spacing = new Vector2(12f, 12f);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = columns;
            grid.childAlignment = TextAnchor.UpperLeft;
            grid.padding = new RectOffset(0, 0, 0, 0);

            for (var i = 0; i < values.Length; i++)
            {
                var value = values[i];
                var selected = Mathf.Abs(selectedValue - value) < 0.001f;
                var bg = CreateImage(gridGo, "Choice_" + i, UiSprites.RoundedRect(20, 2));
                bg.color = selected
                    ? new Color(0.20f, 0.45f, 0.78f, 0.95f)
                    : new Color(1f, 1f, 1f, 0.08f);
                bg.raycastTarget = true;
                var button = bg.gameObject.AddComponent<Button>();
                button.targetGraphic = bg;
                var label = CreateText(bg.transform, "Text", labels[i], 26,
                    selected ? Color.white : TextMain, TextAnchor.MiddleCenter);
                Stretch(label.rectTransform, 6f, -6f, 0f, 0f);
                var captured = value;
                button.onClick.AddListener(() => onPick(captured));
                store.Add(new WizardChoiceButton
                {
                    Value = value,
                    Background = bg,
                    Label = label,
                    Button = button
                });
            }
        }

        private void BuildWizardNameStep()
        {
            AddWizardText("StepNameLabel", PresetTexts.StepNameLabel, 32, TextMain, 54);
            AddWizardNameInput();
            _presetNameErrorText = AddWizardText("NameError", string.Empty, 24,
                new Color(1f, 0.55f, 0.55f, 1f), 44);
            _presetSummaryTextWizard = AddWizardText("Summary",
                BuildWizardSummaryText(), 26, TextMain, 280);
            _presetSummaryTextWizard.lineSpacing = 1.25f;

            var idleRow = CreateRect(_presetWizardContent, "IdleRow");
            idleRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 116f;
            _wizardIdleToggleButton = CreateButton(idleRow, "IdleToggle",
                _wizardDraft.idleEnabled ? PresetTexts.IdleToggleOn : PresetTexts.IdleToggleOff, 28,
                _wizardDraft.idleEnabled
                    ? new Color(0.20f, 0.45f, 0.78f, 0.95f)
                    : new Color(1f, 1f, 1f, 0.12f));
            _wizardIdleToggleText = _wizardIdleToggleButton.GetComponentInChildren<Text>();
            var idleRect = _wizardIdleToggleButton.GetComponent<RectTransform>();
            Stretch(idleRect, 24f, -24f, 8f, -8f);
            _wizardIdleToggleButton.onClick.AddListener(ToggleWizardIdleEnabled);
            AddWizardText("IdleHint", PresetTexts.IdleToggleHint, 22, TextSub, 64);

            var previewRow = CreateRect(_presetWizardContent, "PreviewRow");
            previewRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 108f;
            _presetPreviewButton = CreateButton(previewRow, "Preview", PresetTexts.Preview, 30,
                new Color(1f, 1f, 1f, 0.12f));
            var previewRect = _presetPreviewButton.GetComponent<RectTransform>();
            Stretch(previewRect, 160f, -160f, 8f, -8f);
            _presetPreviewButton.onClick.AddListener(OnPresetPreviewClicked);

            RefreshPresetNameState();
        }

        private InputField AddWizardNameInput()
        {
            var go = new GameObject("NameInput", typeof(RectTransform));
            go.transform.SetParent(_presetWizardContent, false);
            go.SetActive(false);
            var rect = (RectTransform)go.transform;
            var element = go.AddComponent<LayoutElement>();
            element.preferredHeight = 104f;
            element.minHeight = 104f;
            var bg = go.AddComponent<Image>();
            bg.sprite = UiSprites.RoundedRect(22, 2);
            bg.type = Image.Type.Sliced;
            bg.color = new Color(1f, 1f, 1f, 0.10f);
            bg.raycastTarget = true;

            var textGo = new GameObject("Text", typeof(RectTransform), typeof(Text));
            textGo.transform.SetParent(go.transform, false);
            var textRect = (RectTransform)textGo.transform;
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(24f, 10f);
            textRect.offsetMax = new Vector2(-24f, -10f);
            var text = textGo.GetComponent<Text>();
            text.font = _font != null ? _font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = 32;
            text.color = TextMain;
            text.alignment = TextAnchor.MiddleLeft;
            text.supportRichText = false;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            text.raycastTarget = false;
            text.text = string.Empty;

            var placeholderGo = new GameObject("Placeholder", typeof(RectTransform), typeof(Text));
            placeholderGo.transform.SetParent(go.transform, false);
            var placeholderRect = (RectTransform)placeholderGo.transform;
            placeholderRect.anchorMin = Vector2.zero;
            placeholderRect.anchorMax = Vector2.one;
            placeholderRect.offsetMin = new Vector2(24f, 10f);
            placeholderRect.offsetMax = new Vector2(-24f, -10f);
            var placeholder = placeholderGo.GetComponent<Text>();
            placeholder.font = text.font;
            placeholder.fontSize = 30;
            placeholder.color = new Color(TextSub.r, TextSub.g, TextSub.b, 0.65f);
            placeholder.alignment = TextAnchor.MiddleLeft;
            placeholder.supportRichText = false;
            placeholder.horizontalOverflow = HorizontalWrapMode.Overflow;
            placeholder.verticalOverflow = VerticalWrapMode.Truncate;
            placeholder.raycastTarget = false;
            placeholder.text = PresetTexts.NamePlaceholder;

            var field = go.AddComponent<InputField>();
            field.targetGraphic = bg;
            field.textComponent = text;
            field.placeholder = placeholder;
            field.contentType = InputField.ContentType.Standard;
            field.lineType = InputField.LineType.SingleLine;
            field.characterLimit = CustomPresetCatalog.MaxNameLength;
            field.caretColor = TextMain;
            field.selectionColor = new Color(0.29f, 0.58f, 0.96f, 0.5f);
            field.text = _wizardDraft.name ?? string.Empty;
            go.SetActive(true);
            field.onValueChanged.AddListener(OnPresetNameChanged);
            _presetNameInput = field;
            return field;
        }

        private void OnPresetNameChanged(string value)
        {
            if (_wizardDraft == null)
            {
                return;
            }

            _wizardDraft.name = value ?? string.Empty;
            _wizardDirty = true;
            RefreshPresetNameState();
        }

        private void RefreshPresetNameState()
        {
            string error;
            var valid = ValidatePresetDraft(out error);
            if (_presetNameErrorText != null)
            {
                _presetNameErrorText.text = error ?? string.Empty;
            }

            if (_presetPreviewButton != null)
            {
                _presetPreviewButton.interactable = HasDraftContent();
            }

            if (_wizardStep == 4)
            {
                RefreshWizardIdleToggleState();
            }

            if (_wizardStep == 4)
            {
                if (_presetWizardMiddle != null) _presetWizardMiddle.interactable = valid;
                if (_presetWizardRight != null) _presetWizardRight.interactable = valid;
            }
        }

        private void ToggleWizardIdleEnabled()
        {
            if (!_presetWizardOpen || _wizardDraft == null)
            {
                return;
            }

            _wizardDraft.idleEnabled = !_wizardDraft.idleEnabled;
            _wizardDirty = true;
            RefreshWizardIdleToggleState();
        }

        private void RefreshWizardIdleToggleState()
        {
            if (_wizardDraft == null)
            {
                return;
            }

            var idleOn = _wizardDraft.idleEnabled;
            if (_wizardIdleToggleText != null)
            {
                _wizardIdleToggleText.text = idleOn
                    ? PresetTexts.IdleToggleOn : PresetTexts.IdleToggleOff;
            }

            if (_wizardIdleToggleButton != null)
            {
                var image = _wizardIdleToggleButton.targetGraphic as Image;
                if (image != null)
                {
                    image.color = idleOn
                        ? new Color(0.20f, 0.45f, 0.78f, 0.95f)
                        : new Color(1f, 1f, 1f, 0.12f);
                }
            }
        }

        private bool HasDraftContent()
        {
            if (_wizardDraft == null)
            {
                return false;
            }

            var hasExpr = _wizardDraft.expressionNames != null && _wizardDraft.expressionNames.Count > 0;
            var hasMotion = !string.IsNullOrEmpty(_wizardDraft.motionName);
            return hasExpr || hasMotion || _wizardTouched.Count > 0;
        }

        private bool ValidatePresetDraft(out string error)
        {
            error = string.Empty;
            if (_wizardDraft == null)
            {
                error = PresetTexts.ContentError;
                return false;
            }

            var name = (_wizardDraft.name ?? string.Empty).Trim();
            if (name.Length == 0)
            {
                error = PresetTexts.NameErrorEmpty;
            }
            else if (name.Length > CustomPresetCatalog.MaxNameLength)
            {
                error = PresetTexts.NameErrorTooLong;
            }
            else
            {
                var settings = SettingsStore.Current;
                if (settings != null && settings.customPresets != null)
                {
                    for (var i = 0; i < settings.customPresets.Count; i++)
                    {
                        var other = settings.customPresets[i];
                        if (other == null || other.id == _wizardDraft.id)
                        {
                            continue;
                        }

                        if (other.modelId == _wizardDraft.modelId
                            && string.Equals((other.name ?? string.Empty).Trim(), name,
                                StringComparison.Ordinal))
                        {
                            error = PresetTexts.NameErrorDuplicate;
                            break;
                        }
                    }
                }
            }

            if (error.Length == 0 && !HasDraftContent())
            {
                error = PresetTexts.ContentError;
            }

            return error.Length == 0;
        }

        private string BuildWizardSummaryText()
        {
            var lines = new List<string>();
            lines.Add(PresetTexts.SummaryTitle);
            if (_wizardDraft.expressionNames != null && _wizardDraft.expressionNames.Count > 0)
            {
                lines.Add(PresetTexts.SummaryExprLine
                    + string.Join(PresetTexts.SummaryValueJoin, _wizardDraft.expressionNames.ToArray()));
            }
            else
            {
                lines.Add(PresetTexts.SummaryExprEmpty);
            }

            var paramLabels = new List<string>();
            for (var i = 0; i < CustomPresetCatalog.CommonParamIds.Length; i++)
            {
                var id = CustomPresetCatalog.CommonParamIds[i];
                if (!_wizardTouched.Contains(id)) continue;
                var spec = CustomPresetCatalog.FindParamSpec(id);
                paramLabels.Add(spec != null ? spec.Label : id);
            }

            for (var i = 0; i < CustomPresetCatalog.ParamSpecs.Length; i++)
            {
                var spec = CustomPresetCatalog.ParamSpecs[i];
                if (spec.IsCommon || !_wizardTouched.Contains(spec.Id)) continue;
                paramLabels.Add(spec.Label);
            }

            lines.Add(paramLabels.Count > 0
                ? PresetTexts.SummaryParamsLine
                    + string.Join(PresetTexts.SummaryValueJoin, paramLabels.ToArray())
                : PresetTexts.SummaryParamsEmpty);

            lines.Add(string.IsNullOrEmpty(_wizardDraft.motionName)
                ? PresetTexts.SummaryMotionEmpty
                : PresetTexts.SummaryMotionLine + _wizardDraft.motionName);
            var durationText = _wizardDraft.duration > 0f
                ? PresetTexts.Format(PresetTexts.SummaryDurationValueFormat,
                    _wizardDraft.duration.ToString("0.#"))
                : PresetTexts.SummaryManual;
            lines.Add(PresetTexts.SummaryDurationLine + durationText);
            lines.Add(PresetTexts.SummaryFadeLine
                + PresetTexts.Format(PresetTexts.SummaryFadeValueFormat,
                    _wizardDraft.fade.ToString("0.##")));
            return string.Join("\n", lines.ToArray());
        }

        private void RefreshWizardNav()
        {
            if (_presetWizardBack != null)
            {
                if (_presetWizardBackText != null) _presetWizardBackText.text = PresetTexts.Prev;
                _presetWizardBack.interactable = _wizardStep > 0;
                SetWizardButtonRect(_presetWizardBack, new Vector2(0f, 0f), new Vector2(0f, 0f),
                    new Vector2(250f, 94f), new Vector2(24f, 28f));
            }

            if (_presetWizardMiddle == null || _presetWizardRight == null)
            {
                return;
            }

            if (_wizardStep < 4)
            {
                if (_presetWizardMiddleText != null) _presetWizardMiddleText.text = PresetTexts.Next;
                _presetWizardMiddle.interactable = true;
                SetWizardButtonRect(_presetWizardMiddle, new Vector2(1f, 0f), new Vector2(1f, 0f),
                    new Vector2(300f, 94f), new Vector2(-24f, 28f));
                _presetWizardRight.gameObject.SetActive(false);
            }
            else
            {
                string error;
                var valid = ValidatePresetDraft(out error);
                if (_presetWizardMiddleText != null) _presetWizardMiddleText.text = PresetTexts.SaveOnly;
                _presetWizardMiddle.interactable = valid;
                SetWizardButtonRect(_presetWizardMiddle, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                    new Vector2(230f, 94f), new Vector2(0f, 28f));
                if (_presetWizardRightText != null)
                {
                    _presetWizardRightText.text = PresetTexts.SaveAndApply;
                }

                _presetWizardRight.gameObject.SetActive(true);
                _presetWizardRight.interactable = valid;
                SetWizardButtonRect(_presetWizardRight, new Vector2(1f, 0f), new Vector2(1f, 0f),
                    new Vector2(310f, 94f), new Vector2(-24f, 28f));
            }
        }

        private void LayoutWizardNav(int step)
        {
            _wizardStep = step;
            RefreshWizardNav();
        }

        private static void SetWizardButtonRect(Button button, Vector2 anchor, Vector2 pivot,
            Vector2 size, Vector2 position)
        {
            if (button == null)
            {
                return;
            }

            var rect = button.GetComponent<RectTransform>();
            rect.anchorMin = anchor;
            rect.anchorMax = anchor;
            rect.pivot = pivot;
            rect.sizeDelta = size;
            rect.anchoredPosition = position;
        }

        private void PreviousPresetWizardStep()
        {
            if (!_presetWizardOpen)
            {
                return;
            }

            if (_wizardStep <= 0)
            {
                RequestClosePresetWizard();
                return;
            }

            _wizardStep--;
            RefreshPresetWizardStep();
        }

        private void OnWizardMiddleClicked()
        {
            if (!_presetWizardOpen)
            {
                return;
            }

            if (_wizardStep < 4)
            {
                _wizardStep++;
                RefreshPresetWizardStep();
                return;
            }

            SavePresetDraft(false);
        }

        private void OnWizardSaveAndApplyClicked()
        {
            if (!_presetWizardOpen)
            {
                return;
            }

            if (_wizardStep < 4)
            {
                _wizardStep++;
                RefreshPresetWizardStep();
                return;
            }

            SavePresetDraft(true);
        }

        private void SavePresetDraft(bool applyAfter)
        {
            if (!_presetWizardOpen || _wizardDraft == null)
            {
                return;
            }

            string error;
            if (!ValidatePresetDraft(out error))
            {
                ShowPresetError(error);
                return;
            }

            var draft = BuildDraftFromWizard(false);
            var liveRunner = FindPresetRunner();
            if (liveRunner != null
                && (liveRunner.IsActive || liveRunner.IsEnding || liveRunner.IsPreviewSessionActive))
            {
                var oldId = liveRunner.ActivePresetId;
                var completed = liveRunner.EndImmediate("save");
                Debug.Log("CI_PRESET_UI save preEnd id=" + oldId + " completed=" + completed
                    + " active=" + liveRunner.IsActive
                    + " ending=" + liveRunner.IsEnding
                    + " preview=" + liveRunner.IsPreviewSessionActive);
            }

            var settings = SettingsStore.Current;
            if (settings == null)
            {
                return;
            }

            if (settings.customPresets == null)
            {
                settings.customPresets = new List<CustomPreset>();
            }

            var index = -1;
            for (var i = 0; i < settings.customPresets.Count; i++)
            {
                var item = settings.customPresets[i];
                if (item != null && item.id == draft.id)
                {
                    index = i;
                    break;
                }
            }

            if (index >= 0)
            {
                settings.customPresets[index] = draft;
            }
            else
            {
                settings.customPresets.Add(draft);
            }

            SettingsStore.Save();
            var savedId = draft.id;
            Debug.Log("CI_PRESET_UI save id=" + savedId + " name=" + draft.name
                + " apply=" + applyAfter);
            ClosePresetWizard(true);
            _presetListSignature = null;
            RebuildLayout();
            if (applyAfter)
            {
                CustomPreset saved = null;
                var current = SettingsStore.Current;
                if (current != null && current.customPresets != null)
                {
                    for (var i = 0; i < current.customPresets.Count; i++)
                    {
                        var item = current.customPresets[i];
                        if (item != null && item.id == savedId)
                        {
                            saved = item;
                            break;
                        }
                    }
                }

                var runner = FindPresetRunner();
                if (runner != null && saved != null)
                {
                    var ok = runner.Apply(saved);
                    Debug.Log("CI_PRESET_UI saveApply id=" + savedId + " ok=" + ok);
                }
            }

            RefreshPresetCardState();
        }

        private void ShowPresetError(string error)
        {
            if (_presetNameErrorText != null)
            {
                _presetNameErrorText.text = error ?? string.Empty;
            }

            Debug.LogWarning("CI_PRESET_UI invalid " + error);
        }

        private CustomPreset BuildDraftFromWizard(bool forPreview)
        {
            var exprNames = CurrentExpressionNames();
            var motionNames = CurrentMotionNames();
            var bridge = FindPresetBridge();
            var draft = new CustomPreset
            {
                id = _wizardDraft.id,
                name = (_wizardDraft.name ?? string.Empty).Trim(),
                modelId = CurrentModelId(),
                expressionNames = new List<string>(),
                motionName = string.Empty,
                duration = _wizardDraft.duration,
                fade = _wizardDraft.fade,
                createdAt = _wizardDraft.createdAt,
                idleEnabled = _wizardDraft.idleEnabled,
                @params = new List<CustomPresetParam>()
            };
            if (forPreview && draft.name.Length == 0)
            {
                draft.name = PresetTexts.Preview;
            }

            if (_wizardDraft.expressionNames != null)
            {
                for (var i = 0; i < _wizardDraft.expressionNames.Count; i++)
                {
                    var hit = ExpressionNames.Find(_wizardDraft.expressionNames[i], exprNames);
                    if (hit == null || draft.expressionNames.Contains(hit))
                    {
                        continue;
                    }

                    PetExpressions.RemoveMutexPeers(draft.expressionNames, hit);
                    draft.expressionNames.Add(hit);
                }
            }

            if (!string.IsNullOrEmpty(_wizardDraft.motionName))
            {
                for (var i = 0; i < motionNames.Count; i++)
                {
                    if (motionNames[i] == _wizardDraft.motionName)
                    {
                        draft.motionName = _wizardDraft.motionName;
                        break;
                    }
                }
            }

            for (var i = 0; i < CustomPresetCatalog.AllowedParamIds.Length; i++)
            {
                var id = CustomPresetCatalog.AllowedParamIds[i];
                if (!_wizardTouched.Contains(id) || bridge == null)
                {
                    continue;
                }

                var parameter = bridge.Find(id);
                if (parameter == null)
                {
                    continue;
                }

                float raw;
                if (!_wizardValues.TryGetValue(id, out raw))
                {
                    raw = parameter.DefaultValue;
                }

                draft.@params.Add(new CustomPresetParam { id = id, value = raw });
            }

            if (draft.duration < 0f)
            {
                draft.duration = 0f;
            }
            else if (draft.duration > 0f && draft.duration < CustomPresetCatalog.MinAutoDuration)
            {
                draft.duration = CustomPresetCatalog.MinAutoDuration;
            }
            else if (draft.duration > CustomPresetCatalog.MaxDuration)
            {
                draft.duration = CustomPresetCatalog.MaxDuration;
            }

            draft.fade = CustomPresetCatalog.IsFinite(draft.fade)
                ? Mathf.Clamp(draft.fade, 0f, CustomPresetCatalog.MaxFade)
                : CustomPresetCatalog.DefaultFade;
            return draft;
        }

        private void OnPresetPreviewClicked()
        {
            if (!_presetWizardOpen || _wizardDraft == null)
            {
                return;
            }

            if (!HasDraftContent())
            {
                ShowPresetError(PresetTexts.PreviewInvalid);
                return;
            }

            var runner = FindPresetRunner();
            if (runner == null)
            {
                ShowPresetError(PresetTexts.PreviewApplyFailed);
                return;
            }

            if (_presetPreviewActive)
            {
                EndPresetPreview();
            }

            if (!runner.IsPreviewSessionActive && !runner.BeginPreviewSession())
            {
                ShowPresetError(PresetTexts.PreviewApplyFailed);
                return;
            }

            var preview = BuildDraftFromWizard(true);
            preview.duration = preview.duration > 0f
                ? Mathf.Min(preview.duration, 5f)
                : 5f;
            if (preview.duration < CustomPresetCatalog.MinAutoDuration)
            {
                preview.duration = CustomPresetCatalog.MinAutoDuration;
            }

            var ok = runner.ApplyPreviewDraft(preview, true);
            if (!ok)
            {
                ShowPresetError(PresetTexts.PreviewApplyFailed);
                return;
            }

            _presetPreviewActive = true;
            _presetPreviewName = string.IsNullOrEmpty(preview.name) ? PresetTexts.Preview : preview.name;
            _presetPanelOpenBeforePreview = _panelRoot != null && _panelRoot.gameObject.activeSelf;
            _presetPopupWasOpenBeforePreview = _popupRoot != null && _popupRoot.gameObject.activeSelf;
            if (_presetNameInput != null && _presetNameInput.isFocused)
            {
                _presetNameInput.DeactivateInputField();
            }
            if (_presetWizardRoot != null) _presetWizardRoot.gameObject.SetActive(false);
            if (_popupRoot != null) _popupRoot.gameObject.SetActive(false);
            if (_panelRoot != null) _panelRoot.gameObject.SetActive(false);
            if (_backdrop != null) _backdrop.SetActive(false);
            if (_presetPreviewBar != null)
            {
                _presetPreviewBar.SetActive(true);
                _presetPreviewBar.transform.SetAsLastSibling();
            }

            UpdatePresetPreviewBar();
            Debug.Log("CI_PRESET_UI preview start name=" + _presetPreviewName
                + " duration=" + preview.duration.ToString("F2"));
        }

        private void UpdatePresetPreviewBar()
        {
            if (!_presetPreviewActive)
            {
                return;
            }

            var runner = FindPresetRunner();
            if (runner == null || !runner.IsPreviewTimed)
            {
                EndPresetPreviewInternal();
                return;
            }

            if (_presetPreviewText != null)
            {
                if (runner.IsEnding)
                {
                    _presetPreviewText.text = PresetTexts.PreviewEnding;
                }
                else
                {
                    var remaining = Mathf.CeilToInt(runner.RemainingSeconds);
                    _presetPreviewText.text = PresetTexts.Format(PresetTexts.PreviewingFormat,
                        _presetPreviewName, remaining);
                }
            }
        }

        private void EndPresetPreview()
        {
            if (!_presetPreviewActive)
            {
                return;
            }

            var runner = FindPresetRunner();
            if (runner != null && runner.IsPreviewSessionActive && runner.IsPreviewTimed)
            {
                runner.ResumePreviewLive();
            }
            else if (runner != null && runner.IsActive)
            {
                runner.End("preview");
            }

            Debug.Log("CI_PRESET_UI preview end name=" + _presetPreviewName);
            EndPresetPreviewInternal();
        }

        private void EndPresetPreviewInternal()
        {
            _presetPreviewActive = false;
            if (_presetPreviewBar != null) _presetPreviewBar.SetActive(false);
            if (_presetPanelOpenBeforePreview)
            {
                if (_panelRoot != null) _panelRoot.gameObject.SetActive(true);
                if (_backdrop != null) _backdrop.SetActive(true);
                if (_popupRoot != null)
                {
                    _popupRoot.gameObject.SetActive(true);
                    _popupRoot.SetAsLastSibling();
                }
            }

            if (_presetWizardOpen && _presetWizardRoot != null)
            {
                _presetWizardRoot.gameObject.SetActive(true);
                _presetWizardRoot.SetAsLastSibling();
            }

            _presetPanelOpenBeforePreview = false;
            _presetPopupWasOpenBeforePreview = false;
        }

        private string BuildWizardMissingNotice(CustomPresetResolution resolution)
        {
            var parts = new List<string>();
            for (var i = 0; i < resolution.MissingExpressions.Count; i++)
            {
                parts.Add(PresetTexts.Format(PresetTexts.MissingExprFormat,
                    resolution.MissingExpressions[i]));
            }

            if (!string.IsNullOrEmpty(resolution.MissingMotion))
            {
                parts.Add(PresetTexts.Format(PresetTexts.MissingMotionFormat, resolution.MissingMotion));
            }

            for (var i = 0; i < resolution.MissingParams.Count; i++)
            {
                parts.Add(PresetTexts.Format(PresetTexts.MissingParamFormat,
                    resolution.MissingParams[i]));
            }

            return parts.Count == 0
                ? string.Empty
                : PresetTexts.Format(PresetTexts.MissingNoticeFormat,
                    string.Join(PresetTexts.SummaryValueJoin, parts.ToArray()));
        }

        private string BuildPresetRowSummary(CustomPreset preset)
        {
            var parts = new List<string>();
            if (preset.expressionNames != null && preset.expressionNames.Count > 0)
            {
                parts.Add(PresetTexts.Format(PresetTexts.SummaryExprFormat,
                    preset.expressionNames.Count));
            }

            if (preset.@params != null && preset.@params.Count > 0)
            {
                parts.Add(PresetTexts.Format(PresetTexts.SummaryParamsFormat, preset.@params.Count));
            }

            parts.Add(string.IsNullOrEmpty(preset.motionName)
                ? PresetTexts.SummaryNoMotion
                : PresetTexts.Format(PresetTexts.SummaryMotionFormat, preset.motionName));
            parts.Add(preset.duration > 0f
                ? PresetTexts.Format(PresetTexts.SummaryDurationFormat, preset.duration.ToString("0.#"))
                : PresetTexts.SummaryManual);
            return string.Join(PresetTexts.SummaryJoin, parts.ToArray());
        }

        private static string BuildPresetMissingText(CustomPresetResolution resolution)
        {
            var parts = new List<string>();
            for (var i = 0; i < resolution.MissingExpressions.Count; i++)
            {
                parts.Add(PresetTexts.Format(PresetTexts.MissingExprFormat,
                    resolution.MissingExpressions[i]));
            }

            if (!string.IsNullOrEmpty(resolution.MissingMotion))
            {
                parts.Add(PresetTexts.Format(PresetTexts.MissingMotionFormat,
                    resolution.MissingMotion));
            }

            for (var i = 0; i < resolution.MissingParams.Count; i++)
            {
                parts.Add(PresetTexts.Format(PresetTexts.MissingParamFormat,
                    resolution.MissingParams[i]));
            }

            if (parts.Count == 0)
            {
                return string.Empty;
            }

            var joined = string.Join(PresetTexts.MissingJoin, parts.ToArray());
            return resolution.HasApplicable
                ? PresetTexts.MissingPrefix + joined
                : PresetTexts.UnavailableAll + " " + PresetTexts.MissingPrefix + joined;
        }

        // ---------------------------------------------------------------- 状态/工具

        private string CurrentModelId()
        {
            var host = FindModelHost();
            return host != null ? (host.CurrentId ?? string.Empty) : string.Empty;
        }

        private void EndIdlePresetForManualControl(string reason)
        {
            var runner = FindPresetRunner();
            if (runner == null
                || (!runner.IsActive && !runner.IsEnding && !runner.IsPreviewSessionActive))
            {
                return;
            }

            var id = runner.ActivePresetId;
            var wasIdle = runner.IsIdleApplied;
            var wasPreview = runner.IsPreviewSessionActive;
            var completed = runner.EndImmediate(reason);
            Debug.Log("CI_PRESET_UI manualTakeover id=" + id + " reason=" + reason
                + " idle=" + (wasIdle ? 1 : 0) + " preview=" + (wasPreview ? 1 : 0)
                + " completed=" + completed + " active=" + runner.IsActive
                + " cleanup=" + runner.IsCleaningUp);
        }

        private PetPresetRunner FindPresetRunner()
        {
            if (_presetRunner != null)
            {
                return _presetRunner;
            }

            var host = FindModelHost();
            if (host != null)
            {
                _presetRunner = host.GetComponent<PetPresetRunner>();
            }
            if (_presetRunner == null)
            {
                _presetRunner = FindObjectOfType<PetPresetRunner>();
            }

            return _presetRunner;
        }

        private ParamBridge FindPresetBridge()
        {
            var host = FindModelHost();
            if (host != null)
            {
                var bridge = host.GetComponent<ParamBridge>();
                if (bridge != null)
                {
                    return bridge;
                }
            }

            return FindObjectOfType<ParamBridge>();
        }

        private List<string> CurrentExpressionNames()
        {
            var names = new List<string>();
            if (_expressions == null) _expressions = FindObjectOfType<PetExpressions>();
            if (_expressions == null)
            {
                return names;
            }

            for (var i = 0; i < _expressions.Count; i++)
            {
                var name = _expressions.NameAt(i);
                if (!string.IsNullOrEmpty(name)) names.Add(name);
            }

            return names;
        }

        private List<string> CurrentMotionNames()
        {
            var names = new List<string>();
            if (_idleMotion == null) _idleMotion = FindObjectOfType<PetIdleMotion>();
            if (_idleMotion == null)
            {
                return names;
            }

            var count = _idleMotion.ActionCount;
            for (var i = 1; i < count; i++)
            {
                var name = _idleMotion.ActionNameAt(i);
                if (!string.IsNullOrEmpty(name)
                    && !string.Equals(name, "IDLE", StringComparison.Ordinal))
                {
                    names.Add(name);
                }
            }

            return names;
        }

        private List<string> CurrentAvailableParamIds()
        {
            var ids = new List<string>();
            var bridge = FindPresetBridge();
            if (bridge == null)
            {
                return ids;
            }

            for (var i = 0; i < CustomPresetCatalog.AllowedParamIds.Length; i++)
            {
                var id = CustomPresetCatalog.AllowedParamIds[i];
                if (bridge.Find(id) != null) ids.Add(id);
            }

            return ids;
        }

        private List<CustomPreset> GetSortedPresetsForCurrentModel()
        {
            var settings = SettingsStore.Current;
            if (settings == null || settings.customPresets == null)
            {
                return new List<CustomPreset>();
            }

            var list = CustomPresetCatalog.ForModel(settings.customPresets, CurrentModelId());
            list.Sort((left, right) =>
            {
                var cmp = right.createdAt.CompareTo(left.createdAt);
                return cmp != 0 ? cmp : string.CompareOrdinal(left.id, right.id);
            });
            return list;
        }

        private string ComputePresetListSignature(string modelId, List<CustomPreset> presets)
        {
            var builder = new StringBuilder();
            builder.Append(modelId ?? string.Empty).Append('|');
            builder.Append(_expressions != null ? _expressions.Count : 0).Append('|');
            builder.Append(_idleMotion != null ? _idleMotion.ActionCount : 0).Append('|');
            for (var i = 0; i < presets.Count; i++)
            {
                var preset = presets[i];
                builder.Append(preset.id).Append(',').Append(preset.name).Append(',')
                    .Append(preset.motionName).Append(',').Append(preset.duration.ToString("R"))
                    .Append(',').Append(preset.fade.ToString("R")).Append(',')
                    .Append(preset.createdAt).Append(',')
                    .Append(preset.idleEnabled ? '1' : '0').Append(';');
                if (preset.expressionNames != null)
                {
                    for (var j = 0; j < preset.expressionNames.Count; j++)
                    {
                        builder.Append(preset.expressionNames[j]).Append('+');
                    }
                }

                builder.Append(';');
                if (preset.@params != null)
                {
                    for (var j = 0; j < preset.@params.Count; j++)
                    {
                        var item = preset.@params[j];
                        if (item == null) continue;
                        builder.Append(item.id).Append('=').Append(item.value.ToString("R")).Append('+');
                    }
                }

                builder.Append('|');
            }

            return builder.ToString();
        }

        private void AdjustPopupCardHeight()
        {
            if (_popupRoot == null || !_popupRoot.gameObject.activeSelf || _popupContent == null
                || _popupCard == null || _selected != PresetTexts.GroupName)
            {
                return;
            }

            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(_popupContent);
            var height = Mathf.Clamp(_popupContent.rect.height + 140f,
                Layout.popupMinHeight, Layout.popupMaxHeight);
            _popupCard.sizeDelta = new Vector2(Layout.popupWidth, height);
            LayoutRebuilder.ForceRebuildLayoutImmediate(_popupCard);
        }

        private string NewPresetId(PetSettings settings)
        {
            for (var attempt = 0; attempt < 8; attempt++)
            {
                var id = "p_" + Guid.NewGuid().ToString("N").Substring(0, 12);
                var exists = false;
                if (settings != null && settings.customPresets != null)
                {
                    for (var i = 0; i < settings.customPresets.Count; i++)
                    {
                        var item = settings.customPresets[i];
                        if (item != null && item.id == id)
                        {
                            exists = true;
                            break;
                        }
                    }
                }

                if (!exists) return id;
            }

            return "p_" + NowUnixMs().ToString();
        }

        private static long NowUnixMs()
        {
            return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc))
                .TotalMilliseconds;
        }

        private static string SuggestPresetName(PetSettings settings, string modelId)
        {
            for (var n = 1; n <= 99; n++)
            {
                var candidate = "预设 " + n;
                var exists = false;
                if (settings != null && settings.customPresets != null)
                {
                    for (var i = 0; i < settings.customPresets.Count; i++)
                    {
                        var item = settings.customPresets[i];
                        if (item != null && item.modelId == modelId
                            && string.Equals((item.name ?? string.Empty).Trim(), candidate,
                                StringComparison.Ordinal))
                        {
                            exists = true;
                            break;
                        }
                    }
                }

                if (!exists) return candidate;
            }

            return "预设";
        }

        private static void DestroyUi(GameObject go)
        {
            if (go == null)
            {
                return;
            }

            if (Application.isPlaying)
            {
                UnityEngine.Object.Destroy(go);
            }
            else
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        private bool HandlePresetBackLayer()
        {
            if (_presetDeleteConfirm != null && _presetDeleteConfirm.activeSelf)
            {
                ClosePresetDeleteConfirm();
                return true;
            }

            if (_presetDiscardConfirm != null && _presetDiscardConfirm.activeSelf)
            {
                ClosePresetDiscardConfirm();
                return true;
            }

            if (_presetNameInput != null && (_presetNameInput.isFocused || TouchScreenKeyboard.visible))
            {
                _presetNameInput.DeactivateInputField();
                return true;
            }

            if (_presetPreviewActive)
            {
                EndPresetPreview();
                return true;
            }

            if (_presetWizardOpen)
            {
                if (_wizardStep > 0)
                {
                    _wizardStep--;
                    RefreshPresetWizardStep();
                }
                else if (_wizardDirty)
                {
                    ShowPresetDiscardConfirm();
                }
                else
                {
                    ClosePresetWizard(true);
                }

                return true;
            }

            return false;
        }

        private void ClosePresetOverlaysForPopupClose()
        {
            if (_presetPreviewActive)
            {
                EndPresetPreview();
            }

            if (_presetWizardOpen)
            {
                ClosePresetWizard(false);
            }

            var liveRunner = FindPresetRunner();
            if (liveRunner != null)
            {
                liveRunner.EndPreviewSession(true);
            }

            ClosePresetDeleteConfirm();
            ClosePresetDiscardConfirm();
        }

        private void ResetPresetUiState()
        {
            var liveRunner = FindPresetRunner();
            if (liveRunner != null)
            {
                liveRunner.EndPreviewSession(true);
            }

            _presetPreviewActive = false;

            _presetRows.Clear();
            _presetActiveRow = null;
            _presetActiveBackground = null;
            _presetActiveText = null;
            _presetEndButton = null;
            _presetSummaryRow = null;
            _presetSummaryText = null;
            _presetListRoot = null;
            _presetListLayout = null;
            _presetEmptyRow = null;
            _presetListSignature = null;
            _presetDeleteConfirm = null;
            _presetDeleteConfirmText = null;
            _pendingPresetDeleteId = string.Empty;
            _presetDiscardConfirm = null;
            _presetWizardRoot = null;
            _presetWizardSheet = null;
            _presetWizardTitle = null;
            _presetWizardStepText = null;
            _presetWizardScroll = null;
            _presetWizardContent = null;
            _presetWizardScrollbar = null;
            _presetWizardBack = null;
            _presetWizardMiddle = null;
            _presetWizardRight = null;
            _presetWizardBackText = null;
            _presetWizardMiddleText = null;
            _presetWizardRightText = null;
            _presetWizardOpen = false;
            _wizardStep = 0;
            _wizardDirty = false;
            _wizardEditingExisting = false;
            _wizardMissingNotice = string.Empty;
            _wizardDraft = null;
            _presetNameInput = null;
            _presetNameErrorText = null;
            _presetSummaryTextWizard = null;
            _presetPreviewButton = null;
            _wizardIdleToggleButton = null;
            _wizardIdleToggleText = null;
            _wizardExprChips.Clear();
            _wizardActionRows.Clear();
            _wizardDurationButtons.Clear();
            _wizardFadeButtons.Clear();
            _wizardSliderRows.Clear();
            _wizardTouched.Clear();
            _wizardValues.Clear();
            if (_presetPreviewBar != null)
            {
                DestroyUi(_presetPreviewBar);
                _presetPreviewBar = null;
            }

            _presetPreviewText = null;
            _presetPreviewEndButton = null;
            _presetPreviewActive = false;
            _presetPreviewName = string.Empty;
            _presetPanelOpenBeforePreview = false;
            _presetPopupWasOpenBeforePreview = false;
            _presetUiModelInitialized = false;
        }

        private void CleanupPresetUiOnDestroy()
        {
            if (_presetPreviewBar != null)
            {
                DestroyUi(_presetPreviewBar);
                _presetPreviewBar = null;
            }
        }

        // ---------------------------------------------------------------- 测试/验收辅助

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        public bool PresetGroupExistsForTest
        {
            get { return FindGroup(PresetTexts.GroupName) != null; }
        }

        public bool PresetWizardOpenForTest
        {
            get { return _presetWizardOpen; }
        }

        public RectTransform PresetWizardSheetForTest
        {
            get
            {
                if (_presetWizardRoot == null) return null;
                return _presetWizardRoot.Find("Sheet") as RectTransform;
            }
        }

        public string PresetWizardNameValueForTest
        {
            get { return _presetNameInput != null ? _presetNameInput.text : string.Empty; }
        }

        public bool PresetApplyEnabledForTest(string presetId)
        {
            for (var i = 0; i < _presetRows.Count; i++)
            {
                if (_presetRows[i].PresetId == presetId && _presetRows[i].Apply != null)
                {
                    return _presetRows[i].Apply.interactable;
                }
            }

            return false;
        }

        public bool PresetPreviewBarVisibleForTest
        {
            get { return _presetPreviewBar != null && _presetPreviewBar.activeSelf; }
        }

        public int PresetWizardStepForTest
        {
            get { return _wizardStep; }
        }

        public bool PresetPreviewActiveForTest
        {
            get { return _presetPreviewActive; }
        }

        public bool PresetDiscardConfirmOpenForTest
        {
            get { return _presetDiscardConfirm != null && _presetDiscardConfirm.activeSelf; }
        }

        public bool PresetDeleteConfirmOpenForTest
        {
            get { return _presetDeleteConfirm != null && _presetDeleteConfirm.activeSelf; }
        }

        public string PresetNameErrorForTest
        {
            get { return _presetNameErrorText != null ? _presetNameErrorText.text : string.Empty; }
        }

        public string PresetWizardTextForTest
        {
            get
            {
                if (_presetWizardRoot == null) return string.Empty;
                var texts = _presetWizardRoot.GetComponentsInChildren<Text>(true);
                return string.Join(" | ", texts.Select(t => t.text));
            }
        }

        public string PresetMissingNoticeForTest
        {
            get { return _wizardMissingNotice; }
        }

        public List<string> PresetGroupRowTextsForTest()
        {
            var result = new List<string>();
            var group = FindGroup(PresetTexts.GroupName);
            if (group == null) return result;
            for (var i = 0; i < group.Rows.Count; i++)
            {
                var row = group.Rows[i];
                if (row == null || !row.activeSelf) continue;
                var texts = row.GetComponentsInChildren<Text>(true);
                var parts = new List<string>();
                for (var j = 0; j < texts.Length; j++)
                {
                    if (texts[j] != null && !string.IsNullOrEmpty(texts[j].text))
                    {
                        parts.Add(texts[j].text);
                    }
                }

                if (parts.Count > 0) result.Add(string.Join("/", parts.ToArray()));
            }

            return result;
        }

        public List<string> PresetRowTextsForTest()
        {
            var result = new List<string>();
            for (var i = 0; i < _presetRows.Count; i++)
            {
                var row = _presetRows[i];
                if (row.Root == null || !row.Root.activeSelf) continue;
                var texts = row.Root.GetComponentsInChildren<Text>(true);
                var parts = new List<string>();
                for (var j = 0; j < texts.Length; j++)
                {
                    if (texts[j] != null && !string.IsNullOrEmpty(texts[j].text))
                    {
                        parts.Add(texts[j].text);
                    }
                }

                result.Add(string.Join("/", parts.ToArray()));
            }

            return result;
        }

        public bool ClickPresetEntryForTest(string label)
        {
            var group = FindGroup(PresetTexts.GroupName);
            if (group == null) return false;
            for (var i = 0; i < group.Rows.Count; i++)
            {
                var row = group.Rows[i];
                if (row == null || !row.activeSelf) continue;
                var buttons = row.GetComponentsInChildren<Button>(true);
                for (var j = 0; j < buttons.Length; j++)
                {
                    var text = buttons[j] != null ? buttons[j].GetComponentInChildren<Text>() : null;
                    if (text != null && text.text == label)
                    {
                        buttons[j].onClick.Invoke();
                        return true;
                    }
                }
            }

            return false;
        }

        public bool ClickPresetRowActionForTest(string presetId, string actionLabel)
        {
            for (var i = 0; i < _presetRows.Count; i++)
            {
                var row = _presetRows[i];
                if (row.PresetId != presetId) continue;
                Button button = null;
                if (actionLabel == PresetTexts.RowApply) button = row.Apply;
                else if (actionLabel == PresetTexts.RowEdit) button = row.Edit;
                else if (actionLabel == PresetTexts.RowDelete) button = row.Delete;
                if (button == null || !button.interactable) return false;
                button.onClick.Invoke();
                return true;
            }

            return false;
        }

        public bool ClickPresetRowIdleToggleForTest(string presetId)
        {
            for (var i = 0; i < _presetRows.Count; i++)
            {
                var row = _presetRows[i];
                if (row.PresetId != presetId || row.IdleToggle == null) continue;
                if (!row.IdleToggle.interactable) return false;
                row.IdleToggle.onClick.Invoke();
                return true;
            }

            return false;
        }

        public bool PresetRowIdleEnabledForTest(string presetId)
        {
            for (var i = 0; i < _presetRows.Count; i++)
            {
                if (_presetRows[i].PresetId == presetId && _presetRows[i].Preset != null)
                {
                    return _presetRows[i].Preset.idleEnabled;
                }
            }

            return false;
        }

        public bool ClickPresetWizardIdleToggleForTest()
        {
            if (!_presetWizardOpen || _wizardIdleToggleButton == null) return false;
            _wizardIdleToggleButton.onClick.Invoke();
            return true;
        }

        public bool PresetWizardIdleEnabledForTest
        {
            get { return _wizardDraft != null && _wizardDraft.idleEnabled; }
        }

        public bool ClickPresetActiveEndForTest()
        {
            if (_presetEndButton == null || !_presetEndButton.interactable) return false;
            _presetEndButton.onClick.Invoke();
            return true;
        }

        public bool ClickPresetDeleteConfirmForTest(bool confirm)
        {
            if (_presetDeleteConfirm == null || !_presetDeleteConfirm.activeSelf) return false;
            var buttons = _presetDeleteConfirm.GetComponentsInChildren<Button>(true);
            for (var i = 0; i < buttons.Length; i++)
            {
                var text = buttons[i].GetComponentInChildren<Text>();
                if (text == null) continue;
                if (confirm && text.text == PresetTexts.ConfirmDelete)
                {
                    buttons[i].onClick.Invoke();
                    return true;
                }
                if (!confirm && text.text == PresetTexts.Cancel)
                {
                    buttons[i].onClick.Invoke();
                    return true;
                }
            }

            return false;
        }

        public bool ClickPresetDiscardConfirmForTest(bool confirm)
        {
            if (_presetDiscardConfirm == null || !_presetDiscardConfirm.activeSelf) return false;
            var buttons = _presetDiscardConfirm.GetComponentsInChildren<Button>(true);
            for (var i = 0; i < buttons.Length; i++)
            {
                var text = buttons[i].GetComponentInChildren<Text>();
                if (text == null) continue;
                if (confirm && text.text == PresetTexts.DiscardConfirm)
                {
                    buttons[i].onClick.Invoke();
                    return true;
                }
                if (!confirm && text.text == PresetTexts.DiscardCancel)
                {
                    buttons[i].onClick.Invoke();
                    return true;
                }
            }

            return false;
        }

        public bool ClickPresetWizardButtonForTest(string label)
        {
            if (!_presetWizardOpen || _presetWizardRoot == null) return false;
            var buttons = _presetWizardRoot.GetComponentsInChildren<Button>(true);
            for (var i = 0; i < buttons.Length; i++)
            {
                var button = buttons[i];
                if (button == null || !button.gameObject.activeInHierarchy) continue;
                var text = button.GetComponentInChildren<Text>();
                if (text != null && text.text == label)
                {
                    button.onClick.Invoke();
                    return true;
                }
            }

            return false;
        }

        public bool ClickPresetWizardExpressionForTest(string name)
        {
            for (var i = 0; i < _wizardExprChips.Count; i++)
            {
                var chip = _wizardExprChips[i];
                if (chip.Name != name || chip.Background == null) continue;
                var button = chip.Background.GetComponent<Button>();
                if (button == null) return false;
                button.onClick.Invoke();
                return true;
            }

            return false;
        }

        public bool ClickPresetWizardActionForTest(string name)
        {
            for (var i = 0; i < _wizardActionRows.Count; i++)
            {
                var row = _wizardActionRows[i];
                if (row.Name != name || row.Background == null) continue;
                var button = row.Background.GetComponent<Button>();
                if (button == null) return false;
                button.onClick.Invoke();
                return true;
            }

            return false;
        }

        public bool ClickPresetWizardChoiceForTest(bool duration, string label)
        {
            var list = duration ? _wizardDurationButtons : _wizardFadeButtons;
            for (var i = 0; i < list.Count; i++)
            {
                var item = list[i];
                if (item.Label == null || item.Label.text != label || item.Button == null) continue;
                item.Button.onClick.Invoke();
                return true;
            }

            return false;
        }

        public bool HasPresetWizardSliderForTest(string label)
        {
            for (var i = 0; i < _wizardSliderRows.Count; i++)
            {
                var row = _wizardSliderRows[i];
                if (row.Spec != null && (row.Spec.Id == label || row.Spec.Label == label))
                {
                    return true;
                }
                if (row.Row != null && row.Row.GetComponentsInChildren<Text>(true)
                    .Any(t => t != null && t.text == label))
                {
                    return true;
                }
            }

            return false;
        }

        public List<string> PresetWizardSliderParamIdsForTest()
        {
            var ids = new List<string>();
            for (var i = 0; i < _wizardSliderRows.Count; i++)
            {
                var spec = _wizardSliderRows[i].Spec;
                if (spec != null) ids.Add(spec.Id);
            }

            return ids;
        }

        public bool PresetWizardAdvancedExpandedForTest
        {
            get { return _wizardAdvancedExpanded; }
        }

        public bool TogglePresetWizardAdvancedForTest()
        {
            if (!_presetWizardOpen || _presetWizardContent == null) return false;
            var buttons = _presetWizardContent.GetComponentsInChildren<Button>(true);
            for (var i = 0; i < buttons.Length; i++)
            {
                var button = buttons[i];
                if (button == null) continue;
                var text = button.GetComponentInChildren<Text>(true);
                if (text != null && text.text.StartsWith(PresetTexts.ParamAdvancedSection,
                        StringComparison.Ordinal))
                {
                    button.onClick.Invoke();
                    return true;
                }
            }

            return false;
        }

        public bool PresetWizardHasTextForTest(string text)
        {
            if (_presetWizardContent == null || string.IsNullOrEmpty(text)) return false;
            var texts = _presetWizardContent.GetComponentsInChildren<Text>(true);
            for (var i = 0; i < texts.Length; i++)
            {
                if (texts[i] != null && texts[i].text == text) return true;
            }

            return false;
        }

        public bool SetPresetWizardSliderForTest(string sliderKey, float ratio)
        {
            for (var i = 0; i < _wizardSliderRows.Count; i++)
            {
                var row = _wizardSliderRows[i];
                if (row.Spec == null || row.Slider == null) continue;
                if (row.Spec.Id != sliderKey && row.Spec.Label != sliderKey) continue;
                row.Slider.value = Mathf.Clamp(ratio, -1f, 1f) * 100f;
                return true;
            }

            return false;
        }

        public bool ClickPresetWizardSliderClearForTest(string sliderKey)
        {
            for (var i = 0; i < _wizardSliderRows.Count; i++)
            {
                var row = _wizardSliderRows[i];
                if (row.Spec == null || row.ClearButton == null) continue;
                if (row.Spec.Id != sliderKey && row.Spec.Label != sliderKey) continue;
                row.ClearButton.onClick.Invoke();
                return true;
            }

            return false;
        }

        public bool SetPresetWizardNameForTest(string name)
        {
            if (_presetNameInput == null) return false;
            _presetNameInput.text = name ?? string.Empty;
            if (!_presetNameInput.isFocused)
            {
                OnPresetNameChanged(name);
            }

            return true;
        }

        public bool FocusPresetWizardNameForTest()
        {
            if (_presetNameInput == null) return false;
            _presetNameInput.ActivateInputField();
            return _presetNameInput.isFocused;
        }

        public bool ClickPresetWizardPreviewForTest()
        {
            if (_presetPreviewButton == null) return false;
            _presetPreviewButton.onClick.Invoke();
            return true;
        }

        public bool ClickPresetPreviewEndForTest()
        {
            if (_presetPreviewEndButton == null) return false;
            _presetPreviewEndButton.onClick.Invoke();
            return true;
        }

        public bool HandlePresetBackForTest()
        {
            return HandlePresetBackLayer();
        }

        public bool PresetSliderRoutersReadyForTest()
        {
            for (var i = 0; i < _wizardSliderRows.Count; i++)
            {
                var row = _wizardSliderRows[i];
                if (row.Row == null) continue;
                var router = row.Row.GetComponentInChildren<SliderDragRouter>(true);
                if (router == null || row.Slider == null) return false;
            }

            return true;
        }

        public float PresetWizardSliderValueForTest(string paramId)
        {
            for (var i = 0; i < _wizardSliderRows.Count; i++)
            {
                var row = _wizardSliderRows[i];
                if (row.Spec != null && row.Spec.Id == paramId && row.Slider != null)
                {
                    return row.Slider.value;
                }
            }

            return float.NaN;
        }

        public bool PresetWizardParamTouchedForTest(string paramId)
        {
            return _wizardTouched.Contains(paramId);
        }

        public bool SimulatePresetWizardSliderGestureForTest(string paramId, float deltaX, float deltaY,
            bool tapOnly)
        {
            for (var i = 0; i < _wizardSliderRows.Count; i++)
            {
                var row = _wizardSliderRows[i];
                if (row.Spec == null || row.Spec.Id != paramId || row.Slider == null || row.Row == null) continue;
                var router = row.Row.GetComponentInChildren<SliderDragRouter>(true);
                if (router == null) return false;
                var sliderRect = row.Slider.GetComponent<RectTransform>();
                var start = RectTransformUtility.WorldToScreenPoint(null,
                    sliderRect.TransformPoint(sliderRect.rect.center));
                var end = start + new Vector2(deltaX, deltaY);
                var data = new UnityEngine.EventSystems.PointerEventData(
                    UnityEngine.EventSystems.EventSystem.current)
                {
                    button = UnityEngine.EventSystems.PointerEventData.InputButton.Left,
                    pointerId = 1,
                    position = start,
                    pressPosition = start
                };
                if (tapOnly)
                {
                    data.position = end;
                    router.OnPointerDown(data);
                    router.OnPointerUp(data);
                    return true;
                }

                router.OnPointerDown(data);
                router.OnBeginDrag(data);
                data.position = end;
                data.delta = new Vector2(deltaX, deltaY);
                router.OnDrag(data);
                data.position = end + new Vector2(deltaX, deltaY);
                data.delta = new Vector2(deltaX, deltaY);
                router.OnDrag(data);
                router.OnEndDrag(data);
                router.OnPointerUp(data);
                return true;
            }

            return false;
        }

        private static bool DispatchPointerClickForTest(GameObject target)
        {
            if (target == null) return false;
            var data = new UnityEngine.EventSystems.PointerEventData(
                UnityEngine.EventSystems.EventSystem.current)
            {
                button = UnityEngine.EventSystems.PointerEventData.InputButton.Left,
                pointerId = 7,
                position = Vector2.zero,
                pressPosition = Vector2.zero
            };
            return UnityEngine.EventSystems.ExecuteEvents.Execute<
                UnityEngine.EventSystems.IPointerClickHandler>(target, data,
                UnityEngine.EventSystems.ExecuteEvents.pointerClickHandler);
        }

        public bool TouchPresetWizardExpressionForTest(string name)
        {
            for (var i = 0; i < _wizardExprChips.Count; i++)
            {
                var chip = _wizardExprChips[i];
                if (chip.Name != name || chip.Background == null) continue;
                return DispatchPointerClickForTest(chip.Background.gameObject);
            }

            return false;
        }

        public bool TouchPresetWizardActionForTest(string name)
        {
            for (var i = 0; i < _wizardActionRows.Count; i++)
            {
                var row = _wizardActionRows[i];
                if (row.Name != name || row.Background == null) continue;
                return DispatchPointerClickForTest(row.Background.gameObject);
            }

            return false;
        }

        public bool TouchPresetWizardSliderDragForTest(string paramId, float deltaX, float deltaY)
        {
            for (var i = 0; i < _wizardSliderRows.Count; i++)
            {
                var row = _wizardSliderRows[i];
                if (row.Spec == null || row.Spec.Id != paramId || row.Slider == null
                    || row.Row == null) continue;
                var router = row.Row.GetComponentInChildren<SliderDragRouter>(true);
                if (router == null) return false;
                var sliderRect = row.Slider.GetComponent<RectTransform>();
                var start = RectTransformUtility.WorldToScreenPoint(null,
                    sliderRect.TransformPoint(sliderRect.rect.center));
                var end = start + new Vector2(deltaX, deltaY);
                var data = new UnityEngine.EventSystems.PointerEventData(
                    UnityEngine.EventSystems.EventSystem.current)
                {
                    button = UnityEngine.EventSystems.PointerEventData.InputButton.Left,
                    pointerId = 8,
                    position = start,
                    pressPosition = start
                };
                UnityEngine.EventSystems.ExecuteEvents.Execute<
                    UnityEngine.EventSystems.IPointerDownHandler>(router.gameObject, data,
                    UnityEngine.EventSystems.ExecuteEvents.pointerDownHandler);
                data.position = end;
                data.delta = new Vector2(deltaX, deltaY);
                UnityEngine.EventSystems.ExecuteEvents.Execute<
                    UnityEngine.EventSystems.IBeginDragHandler>(router.gameObject, data,
                    UnityEngine.EventSystems.ExecuteEvents.beginDragHandler);
                UnityEngine.EventSystems.ExecuteEvents.Execute<
                    UnityEngine.EventSystems.IDragHandler>(router.gameObject, data,
                    UnityEngine.EventSystems.ExecuteEvents.dragHandler);
                data.position = end + new Vector2(deltaX, deltaY);
                data.delta = new Vector2(deltaX, deltaY);
                UnityEngine.EventSystems.ExecuteEvents.Execute<
                    UnityEngine.EventSystems.IDragHandler>(router.gameObject, data,
                    UnityEngine.EventSystems.ExecuteEvents.dragHandler);
                UnityEngine.EventSystems.ExecuteEvents.Execute<
                    UnityEngine.EventSystems.IEndDragHandler>(router.gameObject, data,
                    UnityEngine.EventSystems.ExecuteEvents.endDragHandler);
                UnityEngine.EventSystems.ExecuteEvents.Execute<
                    UnityEngine.EventSystems.IPointerUpHandler>(router.gameObject, data,
                    UnityEngine.EventSystems.ExecuteEvents.pointerUpHandler);
                return true;
            }

            return false;
        }

        public bool TouchPresetWizardSliderClearForTest(string paramId)
        {
            for (var i = 0; i < _wizardSliderRows.Count; i++)
            {
                var row = _wizardSliderRows[i];
                if (row.Spec == null || row.Spec.Id != paramId || row.ClearButton == null) continue;
                return DispatchPointerClickForTest(row.ClearButton.gameObject);
            }

            return false;
        }
#endif
    }
}
