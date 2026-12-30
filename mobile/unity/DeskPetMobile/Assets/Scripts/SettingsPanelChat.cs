using DeskPet.Story;
using UnityEngine;
using UnityEngine.UI;

namespace DeskPet
{
    public sealed partial class SettingsPanel
    {
        private ChatPanel _chatPanel;

        public ChatPanel ChatPanel
        {
            get { return _chatPanel; }
        }

        public bool IsChatOpen
        {
            get { return _chatPanel != null && _chatPanel.IsOpen; }
        }

        public Font UiFontForChat
        {
            get { return _font; }
        }

        /// <summary>聊天打开时隐藏主界面「设置」按钮，关闭聊天后恢复。</summary>
        public void SetMainUiHiddenForChat(bool hidden)
        {
            if (_openButton != null)
            {
                _openButton.gameObject.SetActive(!hidden);
            }
        }

        private ChatPanel EnsureChatPanel()
        {
            if (_chatPanel != null)
            {
                return _chatPanel;
            }

            var parent = _panelRoot != null && _panelRoot.parent != null
                ? _panelRoot.parent as RectTransform
                : transform as RectTransform;
            if (parent == null)
            {
                parent = transform as RectTransform;
            }

            var go = new GameObject("ChatPanel", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            _chatPanel = go.AddComponent<ChatPanel>();
            _chatPanel.Initialize(_font);
            return _chatPanel;
        }

        public bool ClickChatEntryForTest()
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
                        if (texts[i] != null && texts[i].text == ChatTexts.EntryButton)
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

        public void OpenChat()
        {
            if (IsEmptyModelState())
            {
                RefreshEmptyState();
                return;
            }

            if (PetModeGuard.IsActive && PetModeGuard.ActiveKind == PetModeGuardKind.Story)
            {
                StoryFlow.ExitStory();
                return;
            }

            if (PetModeGuard.IsActive && PetModeGuard.ActiveKind == PetModeGuardKind.Multi)
            {
                StoryFlow.ExitStory();
                return;
            }

            Close();
            var chat = EnsureChatPanel();
            chat.Open();
        }
    }
}
