using System;
using System.Collections.Generic;
using System.IO;
using DeskPet.Import;
using DeskPet.Story;
using UnityEngine;
using UnityEngine.UI;

namespace DeskPet
{
    public sealed partial class SettingsPanel
    {
        private GameObject _multiDialog;
        private const float MultiDialogCardWidth = 820f;
        private const float MultiDialogCardHeight = 420f;

        public bool IsMultiTheaterDialogOpen
        {
            get { return _multiDialog != null && _multiDialog.activeSelf; }
        }

        public string MultiTheaterDialogTextForTest
        {
            get
            {
                if (_multiDialog == null) return string.Empty;
                var texts = _multiDialog.GetComponentsInChildren<Text>(true);
                var sb = new System.Text.StringBuilder();
                for (var i = 0; i < texts.Length; i++)
                {
                    if (texts[i] != null && !string.IsNullOrEmpty(texts[i].text))
                    {
                        if (sb.Length > 0) sb.Append(" | ");
                        sb.Append(texts[i].text);
                    }
                }

                return sb.ToString();
            }
        }

        private List<string> ListSecondModelCandidates(string activeModelId)
        {
            var result = new List<string>();
            var library = new ModelLibrary(Path.Combine(Application.persistentDataPath, "models"));
            for (var i = 0; i < library.Entries.Count; i++)
            {
                var entry = library.Entries[i];
                if (entry == null || entry.IsBuiltIn || !entry.IsValid) continue;
                if (!string.IsNullOrEmpty(activeModelId) && entry.Id == activeModelId) continue;
                result.Add(entry.Id);
            }

            return result;
        }

        /// <summary>互动页「多人剧场」入口：有可用 B 一键进剧场；无 B 弹提示/去导入，取消留在桌面。</summary>
        public void OpenMultiTheater()
        {
            if (IsEmptyModelState())
            {
                RefreshEmptyState();
                return;
            }

            var host = FindModelHost();
            var aId = host != null ? (host.CurrentId ?? string.Empty) : string.Empty;
            var candidates = ListSecondModelCandidates(aId);
            var multiSettings = ChatConfigStore.LoadMultiSettings();
            var candidatesArray = candidates.ToArray();
            var hasStored = ChatConfigStore.HasStoredMultiTheaterData();
            bool createdFresh = false;
            MultiTheaterInfo target = null;
            if (hasStored)
            {
                ChatConfigStore.EnsureMultiTheaters(aId, multiSettings.lastBModelId, out createdFresh);
                target = ChatConfigStore.GetCurrentMultiTheater();
            }

            var fallbackB = string.Empty;
            var entryReason = string.Empty;
            if (!MultiTheaterEntry.HasUsableCurrent(target))
            {
                if (candidates.Count == 0)
                {
                    Close();
                    ShowMultiNoSecondModelDialog();
                    Debug.Log("CI_MULTI_ENTRY noSecondModel a=[" + aId + "] stored=" + hasStored
                        + " hasTarget=" + (target != null));
                    return;
                }

                fallbackB = MultiModelGuard.ResolveEntryB(candidatesArray, aId, multiSettings.lastBModelId,
                    out entryReason);
                if (!hasStored || target == null || createdFresh)
                {
                    ChatConfigStore.EnsureMultiTheaters(aId, fallbackB, out createdFresh);
                    target = ChatConfigStore.GetCurrentMultiTheater();
                }
                else
                {
                    target = ChatConfigStore.GetMultiTheater(target.id);
                    if (target != null && !string.Equals(target.modelBId, fallbackB, StringComparison.Ordinal))
                    {
                        target.modelBId = fallbackB;
                        target.modelBName = ChatConfigStore.MultiModelDisplayName(fallbackB);
                        string entryError;
                        ChatConfigStore.SaveMultiTheaterInfo(target, out entryError);
                    }

                    target = ChatConfigStore.GetCurrentMultiTheater();
                }
            }

            if (target != null && !MultiTheaterEntry.HasUsableCurrent(target) && fallbackB.Length > 0)
            {
                target = ChatConfigStore.GetMultiTheater(target.id);
                if (target != null)
                {
                    target.modelBId = fallbackB;
                    target.modelBName = ChatConfigStore.MultiModelDisplayName(fallbackB);
                    string entryError;
                    ChatConfigStore.SaveMultiTheaterInfo(target, out entryError);
                }

                target = ChatConfigStore.GetCurrentMultiTheater();
            }

            if (target != null)
            {
                aId = target.modelAId ?? string.Empty;
                fallbackB = target.modelBId ?? string.Empty;
            }

            var bId = fallbackB;
            var bGuardReason = createdFresh ? entryReason : string.Empty;

            Close();
            MultiTheaterSession.BeginPending(aId, bId, bGuardReason);
            MultiBudget.Activate(multiSettings.multiQuality, SystemInfo.systemMemorySize);
            if (!StoryFlow.EnterMultiTheater())
            {
                MultiTheaterSession.Leave();
                MultiBudget.Deactivate();
                Debug.LogWarning("CI_MULTI_ENTRY transitionRejected a=[" + aId + "] b=[" + bId + "]");
                return;
            }

            Debug.Log("CI_MULTI_ENTRY a=[" + aId + "] b=[" + bId + "] candidates=" + candidates.Count
                + " budget=" + MultiBudget.Budget + " bGuard=" + bGuardReason
                + " theater=[" + (target != null ? target.id : string.Empty) + "]");
        }

        private void ShowMultiNoSecondModelDialog()
        {
            if (_multiDialog != null)
            {
                _multiDialog.SetActive(true);
                _multiDialog.transform.SetAsLastSibling();
                return;
            }

            var canvas = _panelRoot != null && _panelRoot.parent != null
                ? _panelRoot.parent as RectTransform
                : transform as RectTransform;
            if (canvas == null) return;
            var root = CreateRect(canvas, "MultiNoSecondDialog");
            Stretch(root, 0f, 0f, 0f, 0f);
            var dim = root.gameObject.AddComponent<Image>();
            dim.color = new Color(0f, 0f, 0f, 0.55f);
            dim.raycastTarget = true;
            root.SetAsLastSibling();

            var card = CreateImage(root, "Card", UiSprites.RoundedRect(40, 2));
            card.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
            card.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            card.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            card.rectTransform.sizeDelta = new Vector2(MultiDialogCardWidth, MultiDialogCardHeight);
            card.color = new Color(0.08f, 0.10f, 0.14f, 0.98f);

            var title = CreateText(card.transform, "Title", MultiTexts.NoSecondTitle, 38, TextMain,
                TextAnchor.MiddleCenter);
            title.rectTransform.anchorMin = new Vector2(0f, 1f);
            title.rectTransform.anchorMax = new Vector2(1f, 1f);
            title.rectTransform.pivot = new Vector2(0.5f, 1f);
            title.rectTransform.sizeDelta = new Vector2(0f, 80f);
            title.rectTransform.anchoredPosition = new Vector2(0f, -24f);

            var body = CreateText(card.transform, "Body", MultiTexts.NoSecondMessage, 27, TextSub,
                TextAnchor.UpperCenter);
            body.rectTransform.anchorMin = new Vector2(0f, 0f);
            body.rectTransform.anchorMax = new Vector2(1f, 1f);
            body.rectTransform.offsetMin = new Vector2(48f, 120f);
            body.rectTransform.offsetMax = new Vector2(-48f, -112f);
            body.horizontalOverflow = HorizontalWrapMode.Wrap;
            body.verticalOverflow = VerticalWrapMode.Truncate;

            var cancel = CreateButton(card.transform, "Cancel", MultiTexts.CloseAction, 30,
                new Color(1f, 1f, 1f, 0.12f));
            var cancelRect = cancel.GetComponent<RectTransform>();
            cancelRect.anchorMin = new Vector2(0f, 0f);
            cancelRect.anchorMax = new Vector2(0f, 0f);
            cancelRect.pivot = new Vector2(0f, 0f);
            cancelRect.sizeDelta = new Vector2(300f, 86f);
            cancelRect.anchoredPosition = new Vector2(42f, 34f);
            cancel.onClick.AddListener(CancelMultiTheaterDialog);

            var import = CreateButton(card.transform, "Import", MultiTexts.ImportAction, 30,
                new Color(0.20f, 0.45f, 0.78f, 0.95f));
            var importRect = import.GetComponent<RectTransform>();
            importRect.anchorMin = new Vector2(1f, 0f);
            importRect.anchorMax = new Vector2(1f, 0f);
            importRect.pivot = new Vector2(1f, 0f);
            importRect.sizeDelta = new Vector2(300f, 86f);
            importRect.anchoredPosition = new Vector2(-42f, 34f);
            import.onClick.AddListener(OnMultiDialogImportClicked);

            _multiDialog = root.gameObject;
        }

        public void CancelMultiTheaterDialog()
        {
            if (_multiDialog != null)
            {
                Destroy(_multiDialog);
                _multiDialog = null;
            }
        }

        public void ClickMultiDialogImportForTest()
        {
            OnMultiDialogImportClicked();
        }

        private void OnMultiDialogImportClicked()
        {
            CancelMultiTheaterDialog();
            ImportModel();
        }

        public bool ClickMultiTheaterEntryForTest()
        {
            foreach (var group in _groups)
            {
                if (group == null || group.Name != "互动") continue;
                foreach (var row in group.Rows)
                {
                    if (row == null) continue;
                    var texts = row.GetComponentsInChildren<Text>(true);
                    var found = false;
                    for (var i = 0; i < texts.Length; i++)
                    {
                        if (texts[i] != null && texts[i].text == MultiTexts.EntryButton)
                        {
                            found = true;
                            break;
                        }
                    }

                    if (!found) continue;
                    var button = row.GetComponentInChildren<Button>(true);
                    if (button == null) continue;
                    button.onClick.Invoke();
                    return true;
                }
            }

            return false;
        }

        public bool ClickStoryEntryForTest()
        {
            foreach (var group in _groups)
            {
                if (group == null || group.Name != "互动") continue;
                foreach (var row in group.Rows)
                {
                    if (row == null) continue;
                    var texts = row.GetComponentsInChildren<Text>(true);
                    var found = false;
                    for (var i = 0; i < texts.Length; i++)
                    {
                        if (texts[i] != null && texts[i].text == "剧情")
                        {
                            found = true;
                            break;
                        }
                    }

                    if (!found) continue;
                    var button = row.GetComponentInChildren<Button>(true);
                    if (button == null) continue;
                    button.onClick.Invoke();
                    return true;
                }
            }

            return false;
        }
    }
}
