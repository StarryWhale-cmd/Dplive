using System;
using System.IO;
using UnityEngine;
using UnityEngine.UI;

namespace DeskPet
{
    public sealed partial class ChatPanel
    {
        private ChatAvatarView _characterAvatarPreview;
        private ChatAvatarView _userAvatarPreview;
        private Text _characterAvatarStatus;
        private Text _userAvatarStatus;
        private Button _characterAvatarChooseButton;
        private Button _characterAvatarClearButton;
        private Button _userAvatarChooseButton;
        private Button _userAvatarClearButton;
        private string _avatarPendingKey = string.Empty;

        public ChatAvatarView CharacterAvatarPreviewForTest { get { return _characterAvatarPreview; } }
        public ChatAvatarView UserAvatarPreviewForTest { get { return _userAvatarPreview; } }
        public Button CharacterAvatarChooseButtonForTest { get { return _characterAvatarChooseButton; } }
        public Button CharacterAvatarClearButtonForTest { get { return _characterAvatarClearButton; } }
        public Button UserAvatarChooseButtonForTest { get { return _userAvatarChooseButton; } }
        public Button UserAvatarClearButtonForTest { get { return _userAvatarClearButton; } }
        public string CharacterAvatarStatusForTest
        {
            get { return _characterAvatarStatus != null ? _characterAvatarStatus.text : string.Empty; }
        }

        public string UserAvatarStatusForTest
        {
            get { return _userAvatarStatus != null ? _userAvatarStatus.text : string.Empty; }
        }

        private string AvatarKeyForRole(bool isUser)
        {
            return isUser ? AvatarStore.UserKey : AvatarStore.KeyForCharacter(_modelId);
        }

        private string DefaultCharacterAvatarGlyph()
        {
            var name = _characterName;
            if (string.IsNullOrWhiteSpace(name) && _modelConfig != null && _modelConfig.persona != null)
            {
                name = _modelConfig.persona.name;
            }
            if (string.IsNullOrWhiteSpace(name)) name = ChatTexts.DefaultName;
            name = name.Trim();
            return name.Length > 0 ? name.Substring(0, 1) : ChatTexts.DefaultName;
        }

        private string AvatarGlyphForRole(bool isUser)
        {
            return isUser ? ChatTexts.UserAvatarGlyph : DefaultCharacterAvatarGlyph();
        }

        private ChatAvatarView CreateAvatarView(Transform parent, string name, float size, bool isUser)
        {
            var key = AvatarKeyForRole(isUser);
            return ChatAvatarView.Create((RectTransform)parent, name, size,
                _font != null ? _font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"),
                key, AvatarGlyphForRole(isUser), isUser);
        }

        private void AddAvatarSettingsSection()
        {
            AddSettingsSection(ChatTexts.AvatarSection);
            _characterAvatarPreview = AddAvatarSettingRow(false, ChatTexts.AvatarHerLabel,
                out _characterAvatarStatus, out _characterAvatarChooseButton, out _characterAvatarClearButton);
            _userAvatarPreview = AddAvatarSettingRow(true, ChatTexts.AvatarUserLabel,
                out _userAvatarStatus, out _userAvatarChooseButton, out _userAvatarClearButton);
        }

        private ChatAvatarView AddAvatarSettingRow(bool isUser, string label,
            out Text status, out Button chooseButton, out Button clearButton)
        {
            var row = CreateRect(_settingsContent, isUser ? "UserAvatarRow" : "CharacterAvatarRow");
            var element = row.gameObject.AddComponent<LayoutElement>();
            element.preferredHeight = 124f;
            element.minHeight = 124f;
            var bg = row.gameObject.AddComponent<Image>();
            bg.sprite = UiSprites.RoundedRect(22, 2);
            bg.type = Image.Type.Sliced;
            bg.color = new Color(1f, 1f, 1f, 0.05f);
            bg.raycastTarget = true;

            var preview = CreateAvatarView(row, "Avatar", 84f, isUser);
            var previewRect = (RectTransform)preview.transform;
            previewRect.anchorMin = new Vector2(0f, 0.5f);
            previewRect.anchorMax = new Vector2(0f, 0.5f);
            previewRect.pivot = new Vector2(0f, 0.5f);
            previewRect.anchoredPosition = new Vector2(18f, 0f);
            previewRect.sizeDelta = new Vector2(84f, 84f);

            var labelText = CreateUiText(row, "Label", label, 28, TextMain, TextAnchor.MiddleLeft);
            labelText.rectTransform.anchorMin = new Vector2(0f, 0.5f);
            labelText.rectTransform.anchorMax = new Vector2(1f, 1f);
            labelText.rectTransform.offsetMin = new Vector2(122f, -6f);
            labelText.rectTransform.offsetMax = new Vector2(-392f, -16f);

            status = CreateUiText(row, "Status", string.Empty, 24, TextSub, TextAnchor.MiddleLeft);
            status.rectTransform.anchorMin = new Vector2(0f, 0f);
            status.rectTransform.anchorMax = new Vector2(1f, 0.5f);
            status.rectTransform.offsetMin = new Vector2(123f, 14f);
            status.rectTransform.offsetMax = new Vector2(-392f, -8f);
            status.horizontalOverflow = HorizontalWrapMode.Overflow;
            status.verticalOverflow = VerticalWrapMode.Truncate;

            clearButton = CreateUiButton(row, "ClearAvatarButton", ChatTexts.AvatarClear, 26,
                new Color(1f, 1f, 1f, 0.10f));
            var clearRect = clearButton.GetComponent<RectTransform>();
            clearRect.anchorMin = new Vector2(1f, 0.5f);
            clearRect.anchorMax = new Vector2(1f, 0.5f);
            clearRect.pivot = new Vector2(1f, 0.5f);
            clearRect.sizeDelta = new Vector2(164f, 72f);
            clearRect.anchoredPosition = new Vector2(-16f, 0f);
            clearButton.onClick.AddListener(() => ClearAvatarFromUi(isUser));

            chooseButton = CreateUiButton(row, "ChooseAvatarButton", ChatTexts.AvatarChoose, 26,
                new Color(0.20f, 0.45f, 0.78f, 0.90f));
            var chooseRect = chooseButton.GetComponent<RectTransform>();
            chooseRect.anchorMin = new Vector2(1f, 0.5f);
            chooseRect.anchorMax = new Vector2(1f, 0.5f);
            chooseRect.pivot = new Vector2(1f, 0.5f);
            chooseRect.sizeDelta = new Vector2(196f, 72f);
            chooseRect.anchoredPosition = new Vector2(-192f, 0f);
            chooseButton.onClick.AddListener(() => PickAvatarForRole(isUser));

            return preview;
        }

        private void RefreshAvatarSettingsUi()
        {
            RefreshAvatarRow(false, _characterAvatarPreview, _characterAvatarStatus, _characterAvatarClearButton);
            RefreshAvatarRow(true, _userAvatarPreview, _userAvatarStatus, _userAvatarClearButton);
        }

        private void RefreshAvatarRow(bool isUser, ChatAvatarView preview, Text status, Button clearButton)
        {
            if (preview == null) return;
            var key = AvatarKeyForRole(isUser);
            preview.Configure(key, AvatarGlyphForRole(isUser), isUser);
            var hasEntry = AvatarStore.HasCustom(key);
            Sprite sprite;
            var hasImage = hasEntry && AvatarStore.TryLoadSprite(key, out sprite) && sprite != null;
            if (status != null)
            {
                status.text = !hasEntry ? ChatTexts.AvatarDefaultStatus
                    : (hasImage ? ChatTexts.AvatarCustomStatus : ChatTexts.AvatarBrokenStatus);
            }
            if (clearButton != null)
            {
                clearButton.interactable = hasEntry;
            }
        }

        private void RefreshAllAvatars()
        {
            for (var i = 0; i < _rendered.Count; i++)
            {
                var avatar = _rendered[i].Avatar;
                if (avatar != null) avatar.Refresh();
            }
            RefreshAvatarSettingsUi();
        }

        private void PickAvatarForRole(bool isUser)
        {
            if (!_open || !IsSettingsOpen) return;
            var key = AvatarKeyForRole(isUser);
            if (!string.IsNullOrEmpty(_avatarPendingKey)) return;
            _avatarPendingKey = key;
            AvatarPicker.Pick(key,
                OnAvatarPicked,
                OnAvatarPickCancelled,
                OnAvatarPickFailed);
        }

        private void OnAvatarPicked(string key, string path)
        {
            if (_avatarPendingKey == key) _avatarPendingKey = string.Empty;
            var ok = ApplyPickedAvatar(key, path);
            if (ok)
            {
                RefreshAllAvatars();
            }
            else
            {
                ShowToast(ChatTexts.AvatarDecodeFailed);
            }
            TryDeletePickedFile(path);
        }

        private void OnAvatarPickCancelled(string key)
        {
            if (_avatarPendingKey == key) _avatarPendingKey = string.Empty;
        }

        private void OnAvatarPickFailed(string key, string code)
        {
            if (_avatarPendingKey == key) _avatarPendingKey = string.Empty;
            ShowToast(ChatTexts.AvatarPickFailed);
        }

        private bool ApplyPickedAvatar(string key, string sourcePath)
        {
            var result = AvatarStore.SaveFromFile(key, sourcePath);
            if (result != AvatarSaveResult.Ok) return false;
            RefreshAllAvatars();
            return true;
        }

        private void ClearAvatarFromUi(bool isUser)
        {
            var key = AvatarKeyForRole(isUser);
            if (!AvatarStore.HasCustom(key)) return;
            AvatarStore.ClearImage(key);
            RefreshAllAvatars();
            ShowToast(ChatTexts.AvatarClearedToast);
        }

        private static void TryDeletePickedFile(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception)
            {
                // 缓存清理失败不影响头像应用结果
            }
        }

        public bool ApplyAvatarFileForTest(bool isUser, string sourcePath)
        {
            return ApplyPickedAvatar(AvatarKeyForRole(isUser), sourcePath);
        }

        public void CancelAvatarPickForTest(bool isUser)
        {
            var key = AvatarKeyForRole(isUser);
            _avatarPendingKey = key;
            OnAvatarPickCancelled(key);
        }

        public ChatAvatarView MessageAvatarForTest(int index)
        {
            if (index < 0 || index >= _rendered.Count) return null;
            return _rendered[index].Avatar;
        }

        public void RefreshAvatarsForTest()
        {
            AvatarStore.ClearCache();
            RefreshAllAvatars();
        }

        public bool HasPendingAvatarPickForTest
        {
            get { return !string.IsNullOrEmpty(_avatarPendingKey); }
        }

        public void ClearAvatarFromUiForTest(bool isUser)
        {
            ClearAvatarFromUi(isUser);
        }
    }
}
