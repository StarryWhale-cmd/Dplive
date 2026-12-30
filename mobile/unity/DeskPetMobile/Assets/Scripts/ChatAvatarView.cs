using UnityEngine;
using UnityEngine.UI;

namespace DeskPet
{
    /// <summary>聊天圆头像：默认圆形字标，选图后显示居中裁剪的圆图；D-2 复用同一组件与 AvatarStore。</summary>
    public sealed class ChatAvatarView : MonoBehaviour
    {
        private static readonly Color CharacterDefaultColor = new Color(0.18f, 0.34f, 0.58f, 0.96f);
        private static readonly Color UserDefaultColor = new Color(0.20f, 0.45f, 0.78f, 0.96f);
        private static readonly Color GlyphColor = new Color(0.95f, 0.97f, 1f, 1f);

        private string _key = string.Empty;
        private string _glyph = "她";
        private bool _isUser;
        private bool _custom;
        private Image _background;
        private Image _photo;
        private Text _glyphText;

        public static ChatAvatarView Create(RectTransform parent, string name, float size, Font font,
            string key, string glyph, bool isUser)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.sizeDelta = new Vector2(size, size);
            var view = go.AddComponent<ChatAvatarView>();
            view.Build(size, font);
            view.Configure(key, glyph, isUser);
            return view;
        }

        private void Build(float size, Font font)
        {
            var rect = (RectTransform)transform;
            _background = gameObject.AddComponent<Image>();
            _background.sprite = UiSprites.Circle(128, 2);
            _background.type = Image.Type.Simple;
            _background.raycastTarget = false;

            var photoGo = new GameObject("Photo", typeof(RectTransform), typeof(Image));
            photoGo.transform.SetParent(transform, false);
            var photoRect = (RectTransform)photoGo.transform;
            photoRect.anchorMin = Vector2.zero;
            photoRect.anchorMax = Vector2.one;
            photoRect.offsetMin = new Vector2(2f, 2f);
            photoRect.offsetMax = new Vector2(-2f, -2f);
            _photo = photoGo.GetComponent<Image>();
            _photo.type = Image.Type.Simple;
            _photo.preserveAspect = true;
            _photo.raycastTarget = false;
            _photo.enabled = false;

            var glyphGo = new GameObject("Glyph", typeof(RectTransform), typeof(Text));
            glyphGo.transform.SetParent(transform, false);
            var glyphRect = (RectTransform)glyphGo.transform;
            glyphRect.anchorMin = Vector2.zero;
            glyphRect.anchorMax = Vector2.one;
            glyphRect.offsetMin = Vector2.zero;
            glyphRect.offsetMax = Vector2.zero;
            _glyphText = glyphGo.GetComponent<Text>();
            _glyphText.font = font;
            _glyphText.fontSize = Mathf.Max(18, Mathf.RoundToInt(size * 0.42f));
            _glyphText.fontStyle = FontStyle.Bold;
            _glyphText.color = GlyphColor;
            _glyphText.alignment = TextAnchor.MiddleCenter;
            _glyphText.horizontalOverflow = HorizontalWrapMode.Overflow;
            _glyphText.verticalOverflow = VerticalWrapMode.Overflow;
            _glyphText.raycastTarget = false;
        }

        public void Configure(string key, string glyph, bool isUser)
        {
            _key = key ?? string.Empty;
            _glyph = string.IsNullOrWhiteSpace(glyph) ? (isUser ? "我" : "她") : glyph.Trim();
            _isUser = isUser;
            Refresh();
        }

        public void Refresh()
        {
            Sprite sprite;
            var loaded = AvatarStore.TryLoadSprite(_key, out sprite) && sprite != null;
            _custom = loaded;
            if (_photo != null)
            {
                _photo.sprite = loaded ? sprite : null;
                _photo.enabled = loaded;
            }
            if (_glyphText != null)
            {
                _glyphText.text = _glyph;
                _glyphText.enabled = !loaded;
            }
            if (_background != null)
            {
                _background.color = _isUser ? UserDefaultColor : CharacterDefaultColor;
            }
        }

        public string KeyForTest { get { return _key; } }
        public bool IsCustomForTest { get { return _custom; } }
        public Image BackgroundForTest { get { return _background; } }
        public Image PhotoForTest { get { return _photo; } }
        public Text GlyphForTest { get { return _glyphText; } }
    }
}
