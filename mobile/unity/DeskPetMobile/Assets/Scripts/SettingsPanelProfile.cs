using UnityEngine;
using UnityEngine.UI;

namespace DeskPet
{
    public sealed partial class SettingsPanel
    {
        private ProfileEditorPanel _profileEditor;

        public ProfileEditorPanel ProfileEditorPanel
        {
            get { return _profileEditor; }
        }

        public bool IsProfileEditorOpen
        {
            get { return _profileEditor != null && _profileEditor.IsOpen; }
        }

        private ProfileEditorPanel EnsureProfileEditor()
        {
            if (_profileEditor != null)
            {
                return _profileEditor;
            }

            var parent = _panelRoot != null && _panelRoot.parent != null
                ? _panelRoot.parent as RectTransform
                : transform as RectTransform;
            if (parent == null)
            {
                parent = transform as RectTransform;
            }

            var go = new GameObject("ProfileEditorPanel", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            _profileEditor = go.AddComponent<ProfileEditorPanel>();
            _profileEditor.Initialize(_font);
            return _profileEditor;
        }

        public bool ClickProfileEntryForTest()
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
                        if (texts[i] != null && texts[i].text == InteractionProfileTexts.EntryButton)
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

        public void OpenProfileEditor()
        {
            if (IsEmptyModelState())
            {
                RefreshEmptyState();
                return;
            }

            Close();
            var editor = EnsureProfileEditor();
            editor.Open();
        }
    }
}
