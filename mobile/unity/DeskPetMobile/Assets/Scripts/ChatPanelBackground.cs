using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace DeskPet
{
    /// <summary>单聊角色背景：全屏位于角色模型之后、舞台底图之前的背景层；消息区 UI 保持原样。</summary>
    public sealed partial class ChatPanel
    {
        private const float StageBackgroundDistanceFraction = 0.75f;
        private const int StageBackgroundTextureSize = 2;

        private GameObject _stageBgObject;
        private Mesh _stageBgMesh;
        private MeshRenderer _stageBgRenderer;
        private Material _stageBgMaterial;
        private Texture2D _chatBgTexture;
        private Texture2D _stageBgGradientTexture;
        private readonly Dictionary<string, Texture2D> _stageBgPresetTextures =
            new Dictionary<string, Texture2D>(StringComparer.Ordinal);
        private Rect _stageBgUv = new Rect(0f, 0f, 1f, 1f);
        private string _appliedStageBgPreset = ChatBackgroundStore.PresetDefault;

        private bool _bgPickPending;

        private Button _bgDefaultButton;
        private Button _bgDarkButton;
        private Button _bgDayButton;
        private Button _bgGradientButton;
        private Button _bgBlackButton;
        private Button _bgPickButton;
        private Text _bgStatusText;
        private readonly Dictionary<string, Button> _bgPresetButtons =
            new Dictionary<string, Button>(StringComparer.Ordinal);

        private static readonly Color BgSelectedButtonColor = new Color(0.20f, 0.45f, 0.78f, 0.95f);
        private static readonly Color BgNormalButtonColor = new Color(1f, 1f, 1f, 0.10f);

        public bool IsStageBackgroundVisibleForTest
        {
            get { return _stageBgObject != null && _stageBgObject.activeInHierarchy; }
        }

        public Renderer StageBackgroundRendererForTest { get { return _stageBgRenderer; } }
        public Material StageBackgroundMaterialForTest { get { return _stageBgMaterial; } }
        public Texture BackgroundTextureForTest { get { return _chatBgTexture; } }
        public Texture StageBackgroundMainTextureForTest
        {
            get { return _stageBgMaterial != null ? _stageBgMaterial.mainTexture : null; }
        }

        public Rect StageBackgroundUvForTest { get { return _stageBgUv; } }
        public string StageBackgroundPresetForTest { get { return _appliedStageBgPreset; } }
        public Transform StageBackgroundTransformForTest
        {
            get { return _stageBgObject != null ? _stageBgObject.transform : null; }
        }

        public Bounds StageBackgroundBoundsForTest
        {
            get { return _stageBgRenderer != null ? _stageBgRenderer.bounds : new Bounds(); }
        }

        public Button BackgroundDefaultButtonForTest { get { return _bgDefaultButton; } }
        public Button BackgroundDarkButtonForTest { get { return _bgDarkButton; } }
        public Button BackgroundDayButtonForTest { get { return _bgDayButton; } }
        public Button BackgroundGradientButtonForTest { get { return _bgGradientButton; } }
        public Button BackgroundBlackButtonForTest { get { return _bgBlackButton; } }
        public Button BackgroundPickButtonForTest { get { return _bgPickButton; } }
        public string BackgroundStatusForTest
        {
            get { return _bgStatusText != null ? _bgStatusText.text : string.Empty; }
        }

        public bool HasPendingBackgroundPickForTest { get { return _bgPickPending; } }

        private void EnsureStageBackgroundObject()
        {
            if (_stageBgObject != null)
            {
                return;
            }

            _stageBgObject = new GameObject("ChatStageBackground", typeof(MeshFilter), typeof(MeshRenderer));
            _stageBgMesh = new Mesh { name = "ChatStageBackgroundQuad" };
            _stageBgMesh.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3(0.5f, -0.5f, 0f),
                new Vector3(0.5f, 0.5f, 0f),
                new Vector3(-0.5f, 0.5f, 0f)
            };
            _stageBgMesh.uv = new[]
            {
                new Vector2(0f, 0f), new Vector2(1f, 0f),
                new Vector2(1f, 1f), new Vector2(0f, 1f)
            };
            _stageBgMesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            _stageBgMesh.RecalculateBounds();
            var filter = _stageBgObject.GetComponent<MeshFilter>();
            filter.sharedMesh = _stageBgMesh;
            _stageBgRenderer = _stageBgObject.GetComponent<MeshRenderer>();
            _stageBgRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _stageBgRenderer.receiveShadows = false;

            var shader = Resources.Load<Shader>("StoryBackground");
            if (shader == null)
            {
                shader = Shader.Find("Unlit/Texture");
            }

            if (shader == null)
            {
                shader = Shader.Find("Sprites/Default");
            }

            if (shader != null)
            {
                _stageBgMaterial = new Material(shader);
                _stageBgMaterial.name = "ChatStageBackgroundMaterial";
                _stageBgRenderer.sharedMaterial = _stageBgMaterial;
            }
            else
            {
                Debug.LogWarning("[ChatPanel] 找不到聊天舞台背景 Shader");
            }

            _stageBgObject.SetActive(false);
        }

        private void LayoutChatBackground()
        {
            if (_stageBgObject == null)
            {
                return;
            }

            UpdateStageBackgroundQuad();
        }

        private void AddChatBackgroundSection()
        {
            AddSettingsSection(ChatTexts.BackgroundSection);
            var block = CreateRect(_settingsContent, "BackgroundBlock");
            var le = block.gameObject.AddComponent<LayoutElement>();
            le.preferredHeight = 236f;
            le.minHeight = 236f;

            _bgDefaultButton = AddBackgroundGridButton(block, "BgDefaultButton",
                ChatTexts.BackgroundDefault, 0, 0);
            _bgDarkButton = AddBackgroundGridButton(block, "BgDarkButton",
                ChatTexts.BackgroundDark, 1, 0);
            _bgDayButton = AddBackgroundGridButton(block, "BgDayButton",
                ChatTexts.BackgroundDay, 2, 0);
            _bgGradientButton = AddBackgroundGridButton(block, "BgGradientButton",
                ChatTexts.BackgroundGradient, 0, 1);
            _bgBlackButton = AddBackgroundGridButton(block, "BgBlackButton",
                ChatTexts.BackgroundBlack, 1, 1);
            _bgPickButton = AddBackgroundGridButton(block, "BgPickButton",
                ChatTexts.BackgroundPick, 2, 1);

            _bgPresetButtons[ChatBackgroundStore.PresetDefault] = _bgDefaultButton;
            _bgPresetButtons[ChatBackgroundStore.PresetDark] = _bgDarkButton;
            _bgPresetButtons[ChatBackgroundStore.PresetDay] = _bgDayButton;
            _bgPresetButtons[ChatBackgroundStore.PresetGradient] = _bgGradientButton;
            _bgPresetButtons[ChatBackgroundStore.PresetBlack] = _bgBlackButton;

            _bgDefaultButton.onClick.AddListener(ClearBackgroundFromUi);
            _bgDarkButton.onClick.AddListener(() =>
                SelectBackgroundPresetFromUi(ChatBackgroundStore.PresetDark));
            _bgDayButton.onClick.AddListener(() =>
                SelectBackgroundPresetFromUi(ChatBackgroundStore.PresetDay));
            _bgGradientButton.onClick.AddListener(() =>
                SelectBackgroundPresetFromUi(ChatBackgroundStore.PresetGradient));
            _bgBlackButton.onClick.AddListener(() =>
                SelectBackgroundPresetFromUi(ChatBackgroundStore.PresetBlack));
            _bgPickButton.onClick.AddListener(PickBackgroundFromUi);

            _bgStatusText = CreateUiText(block, "Status", ChatTexts.BackgroundDefaultStatus, 24,
                TextSub, TextAnchor.MiddleLeft);
            _bgStatusText.rectTransform.anchorMin = new Vector2(0f, 1f);
            _bgStatusText.rectTransform.anchorMax = new Vector2(1f, 1f);
            _bgStatusText.rectTransform.pivot = new Vector2(0.5f, 1f);
            _bgStatusText.rectTransform.offsetMin = new Vector2(4f, -230f);
            _bgStatusText.rectTransform.offsetMax = new Vector2(-4f, -188f);
            _bgStatusText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _bgStatusText.verticalOverflow = VerticalWrapMode.Truncate;
        }

        private Button AddBackgroundGridButton(RectTransform block, string name, string label,
            int col, int row)
        {
            var button = CreateUiButton(block, name, label, 28, BgNormalButtonColor);
            var rect = button.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(col / 3f, 1f);
            rect.anchorMax = new Vector2((col + 1) / 3f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.offsetMin = new Vector2(6f, -(row * 92f + 84f));
            rect.offsetMax = new Vector2(-6f, -(row * 92f));
            return button;
        }

        private void RefreshBackgroundSettingsUi()
        {
            if (!_built) return;
            var cfg = _modelConfig ?? ChatConfigStore.LoadModelConfig(_modelId);
            var preset = ChatBackgroundStore.NormalizeActivePreset(cfg != null ? cfg.bgPreset : null);
            foreach (var pair in _bgPresetButtons)
            {
                if (pair.Value == null) continue;
                var image = pair.Value.GetComponent<Image>();
                if (image != null)
                {
                    image.color = string.Equals(pair.Key, preset, StringComparison.Ordinal)
                        ? BgSelectedButtonColor : BgNormalButtonColor;
                }
            }

            if (_bgPickButton != null)
            {
                var pickImage = _bgPickButton.GetComponent<Image>();
                if (pickImage != null)
                {
                    pickImage.color = string.Equals(preset, ChatBackgroundStore.PresetCustom,
                        StringComparison.Ordinal) ? BgSelectedButtonColor : BgNormalButtonColor;
                }
            }

            if (_bgStatusText != null)
            {
                if (preset == ChatBackgroundStore.PresetDefault)
                {
                    _bgStatusText.text = ChatTexts.BackgroundDefaultStatus;
                }
                else if (preset == ChatBackgroundStore.PresetCustom)
                {
                    _bgStatusText.text = ChatTexts.BackgroundCustomStatus;
                }
                else
                {
                    _bgStatusText.text = string.Format(ChatTexts.BackgroundPresetStatusFormat,
                        PresetLabel(preset));
                }
            }
        }

        private static string PresetLabel(string preset)
        {
            if (preset == ChatBackgroundStore.PresetDark) return ChatTexts.BackgroundDark;
            if (preset == ChatBackgroundStore.PresetDay) return ChatTexts.BackgroundDay;
            if (preset == ChatBackgroundStore.PresetGradient) return ChatTexts.BackgroundGradient;
            if (preset == ChatBackgroundStore.PresetBlack) return ChatTexts.BackgroundBlack;
            return ChatTexts.BackgroundDefault;
        }

        private void ApplyChatBackgroundForOpen()
        {
            _modelConfig = ChatConfigStore.LoadModelConfig(_modelId);
            ApplyChatBackgroundFromConfig(true);
            RefreshBackgroundSettingsUi();
        }

        private void ApplyChatBackgroundFromConfig(bool allowFallbackPrompt)
        {
            var cfg = _modelConfig ?? ChatConfigStore.LoadModelConfig(_modelId);
            var preset = ChatBackgroundStore.NormalizeActivePreset(cfg != null ? cfg.bgPreset : null);
            if (preset == ChatBackgroundStore.PresetCustom)
            {
                Texture2D texture;
                ChatBackgroundLoadStatus status;
                if (ChatBackgroundStore.TryLoadTexture(_modelId, out texture, out status))
                {
                    ApplyCustomBackgroundVisual(texture);
                    return;
                }

                var fallback = ChatBackgroundStore.NormalizeBasePreset(cfg != null ? cfg.bgLastPreset : null);
                if (cfg != null)
                {
                    cfg.bgPreset = fallback;
                    cfg.bgLastPreset = fallback;
                    ChatConfigStore.SaveModelConfig(cfg);
                }

                _modelConfig = cfg;
                ApplyPresetBackgroundVisual(fallback);
                if (allowFallbackPrompt)
                {
                    ShowToast(ChatTexts.BackgroundBrokenFallback);
                }

                Debug.Log("CI_CHAT bg fallback preset=" + fallback + " status=" + status
                    + " model=[" + _modelId + "]");
                return;
            }

            ApplyPresetBackgroundVisual(preset);
        }

        private void ApplyPresetBackgroundVisual(string preset)
        {
            preset = ChatBackgroundStore.NormalizeBasePreset(preset);
            ReleaseBackgroundTexture();
            _appliedStageBgPreset = preset;
            SetTopBarContrast(preset != ChatBackgroundStore.PresetDefault);
            if (preset == ChatBackgroundStore.PresetDefault)
            {
                return;
            }

            EnsureStageBackgroundObject();
            if (_stageBgMaterial == null) return;
            var texture = preset == ChatBackgroundStore.PresetGradient
                ? EnsureGradientTexture() : EnsurePresetTexture(preset);
            _stageBgMaterial.mainTexture = texture;
            _stageBgUv = new Rect(0f, 0f, 1f, 1f);
            ApplyStageBackgroundUv();
            _stageBgObject.SetActive(true);
            UpdateStageBackgroundQuad();
        }

        private void ApplyCustomBackgroundVisual(Texture2D texture)
        {
            if (texture == null)
            {
                return;
            }

            EnsureStageBackgroundObject();
            if (_stageBgObject == null || _stageBgMaterial == null)
            {
                DestroyBackgroundTexture(texture);
                return;
            }

            if (_chatBgTexture != null && _chatBgTexture != texture)
            {
                DestroyBackgroundTexture(_chatBgTexture);
            }

            _chatBgTexture = texture;
            _appliedStageBgPreset = ChatBackgroundStore.PresetCustom;
            _stageBgMaterial.mainTexture = _chatBgTexture;
            _stageBgObject.SetActive(true);
            SetTopBarContrast(true);
            UpdateStageBackgroundQuad();
        }

        private Texture2D EnsurePresetTexture(string preset)
        {
            Texture2D texture;
            if (_stageBgPresetTextures.TryGetValue(preset, out texture) && texture != null)
            {
                return texture;
            }

            var color = PresetColor(preset);
            texture = new Texture2D(StageBackgroundTextureSize, StageBackgroundTextureSize,
                TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                name = "ChatStagePreset_" + preset
            };
            var pixels = new Color32[StageBackgroundTextureSize * StageBackgroundTextureSize];
            var c = (Color32)color;
            for (var i = 0; i < pixels.Length; i++) pixels[i] = c;
            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            _stageBgPresetTextures[preset] = texture;
            return texture;
        }

        private static Color PresetColor(string preset)
        {
            if (preset == ChatBackgroundStore.PresetDark)
            {
                return new Color(0.070f, 0.086f, 0.120f, 1f);
            }

            if (preset == ChatBackgroundStore.PresetDay)
            {
                return Color.white;
            }

            if (preset == ChatBackgroundStore.PresetBlack)
            {
                return new Color(0f, 0f, 0f, 1f);
            }

            return new Color(0.070f, 0.086f, 0.120f, 1f);
        }

        private Texture2D EnsureGradientTexture()
        {
            if (_stageBgGradientTexture != null)
            {
                return _stageBgGradientTexture;
            }

            const int height = 128;
            _stageBgGradientTexture = new Texture2D(2, height, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                name = "ChatStageBackgroundGradient"
            };
            var top = new Color32(13, 26, 46, 255);
            var bottom = new Color32(62, 32, 84, 255);
            var pixels = new Color32[2 * height];
            for (var y = 0; y < height; y++)
            {
                var t = (float)y / (height - 1);
                var color = Color32.Lerp(bottom, top, t);
                pixels[y * 2] = color;
                pixels[y * 2 + 1] = color;
            }

            _stageBgGradientTexture.SetPixels32(pixels);
            _stageBgGradientTexture.Apply(false, false);
            return _stageBgGradientTexture;
        }

        private void UpdateStageBackgroundQuad()
        {
            if (_stageBgObject == null)
            {
                return;
            }

            var cam = Camera.main;
            if (cam == null)
            {
                return;
            }

            var distance = Mathf.Lerp(cam.nearClipPlane, cam.farClipPlane, StageBackgroundDistanceFraction);
            var bl = cam.ViewportToWorldPoint(new Vector3(0f, 0f, distance));
            var tr = cam.ViewportToWorldPoint(new Vector3(1f, 1f, distance));
            var center = (bl + tr) * 0.5f;
            var width = Mathf.Abs(tr.x - bl.x);
            var height = Mathf.Abs(tr.y - bl.y);
            _stageBgObject.transform.SetPositionAndRotation(center, cam.transform.rotation);
            _stageBgObject.transform.localScale = new Vector3(Mathf.Max(0.01f, width),
                Mathf.Max(0.01f, height), 1f);

            if (_chatBgTexture != null && _stageBgMaterial != null
                && _stageBgMaterial.mainTexture == _chatBgTexture)
            {
                _stageBgUv = ComputeCoverUv(width, height, _chatBgTexture.width, _chatBgTexture.height);
                ApplyStageBackgroundUv();
            }
            else if (_stageBgMaterial != null
                && _stageBgMaterial.mainTexture == _stageBgGradientTexture)
            {
                _stageBgUv = new Rect(0f, 0f, 1f, 1f);
                ApplyStageBackgroundUv();
            }
        }

        private static Rect ComputeCoverUv(float viewWidth, float viewHeight, int texWidth, int texHeight)
        {
            if (viewWidth <= 1e-4f || viewHeight <= 1e-4f || texWidth <= 0 || texHeight <= 0)
            {
                return new Rect(0f, 0f, 1f, 1f);
            }

            var viewAspect = viewWidth / viewHeight;
            var imageAspect = texWidth / (float)texHeight;
            if (viewAspect > imageAspect)
            {
                var h = imageAspect / viewAspect;
                return new Rect(0f, (1f - h) * 0.5f, 1f, h);
            }

            var w = viewAspect / imageAspect;
            return new Rect((1f - w) * 0.5f, 0f, w, 1f);
        }

        private void ApplyStageBackgroundUv()
        {
            if (_stageBgMesh == null) return;
            var uv = _stageBgUv;
            _stageBgMesh.uv = new[]
            {
                new Vector2(uv.xMin, uv.yMin), new Vector2(uv.xMax, uv.yMin),
                new Vector2(uv.xMax, uv.yMax), new Vector2(uv.xMin, uv.yMax)
            };
        }

        private void SelectBackgroundPresetFromUi(string preset)
        {
            if (!_open) return;
            preset = ChatBackgroundStore.NormalizeBasePreset(preset);
            var cfg = ChatConfigStore.LoadModelConfig(_modelId);
            cfg.bgPreset = preset;
            cfg.bgLastPreset = preset;
            ChatConfigStore.SaveModelConfig(cfg);
            _modelConfig = cfg;
            ApplyChatBackgroundFromConfig(false);
            RefreshBackgroundSettingsUi();
            Debug.Log("CI_CHAT bg preset=" + preset + " saved=1 model=[" + _modelId + "]");
        }

        private void ClearBackgroundFromUi()
        {
            if (!_open) return;
            var cfg = ChatConfigStore.LoadModelConfig(_modelId);
            cfg.bgPreset = ChatBackgroundStore.PresetDefault;
            cfg.bgLastPreset = ChatBackgroundStore.PresetDefault;
            ChatConfigStore.SaveModelConfig(cfg);
            var cleared = ChatBackgroundStore.Clear(_modelId);
            _modelConfig = cfg;
            ApplyChatBackgroundFromConfig(false);
            RefreshBackgroundSettingsUi();
            ShowToast(ChatTexts.BackgroundClearedToast);
            Debug.Log("CI_CHAT bg default cleared=" + (cleared ? "1" : "0")
                + " model=[" + _modelId + "]");
        }

        private void PickBackgroundFromUi()
        {
            if (!_open || !IsSettingsOpen || _bgPickPending) return;
            _bgPickPending = true;
            ChatBackgroundPicker.Pick(OnBackgroundPicked, OnBackgroundPickCancelled,
                OnBackgroundPickFailed);
        }

        private void OnBackgroundPicked(string path)
        {
            _bgPickPending = false;
            var ok = ApplyPickedBackground(path);
            if (ok)
            {
                ShowToast(ChatTexts.BackgroundUpdatedToast);
            }

            TryDeletePickedFile(path);
        }

        private void OnBackgroundPickCancelled()
        {
            _bgPickPending = false;
        }

        private void OnBackgroundPickFailed(string code)
        {
            _bgPickPending = false;
            ShowToast(ChatTexts.BackgroundPickFailed);
            Debug.Log("CI_CHAT bg pick failed code=[" + (code ?? string.Empty) + "]");
        }

        private bool ApplyPickedBackground(string sourcePath)
        {
            var result = ChatBackgroundStore.SaveFromFile(_modelId, sourcePath);
            if (result != ChatBackgroundSaveResult.Ok)
            {
                var message = result == ChatBackgroundSaveResult.DecodeFailed
                    ? ChatTexts.BackgroundDecodeFailed : ChatTexts.BackgroundSaveFailed;
                ShowToast(message);
                Debug.Log("CI_CHAT bg pick result=" + result + " model=[" + _modelId + "]");
                return false;
            }

            var cfg = ChatConfigStore.LoadModelConfig(_modelId);
            var current = ChatBackgroundStore.NormalizeActivePreset(cfg.bgPreset);
            if (ChatBackgroundStore.IsBasePreset(current))
            {
                cfg.bgLastPreset = current;
            }

            if (!ChatBackgroundStore.IsBasePreset(cfg.bgLastPreset))
            {
                cfg.bgLastPreset = ChatBackgroundStore.PresetDefault;
            }

            cfg.bgPreset = ChatBackgroundStore.PresetCustom;
            ChatConfigStore.SaveModelConfig(cfg);
            _modelConfig = cfg;
            ApplyChatBackgroundFromConfig(false);
            RefreshBackgroundSettingsUi();
            Debug.Log("CI_CHAT bg custom saved=1 model=[" + _modelId + "]");
            return true;
        }

        private void ReleaseChatBackgroundTexture()
        {
            ReleaseBackgroundTexture();
        }

        private void SetTopBarContrast(bool active)
        {
            if (_titleOutline != null)
            {
                _titleOutline.enabled = active;
            }

            var color = active ? new Color(0.04f, 0.06f, 0.10f, 0.72f) : TopButtonColor;
            if (_menuButtonImage != null) _menuButtonImage.color = color;
            if (_closeButtonImage != null) _closeButtonImage.color = color;
        }

        private void ReleaseBackgroundTexture()
        {
            SetTopBarContrast(false);
            if (_chatBgTexture != null)
            {
                if (_stageBgMaterial != null && _stageBgMaterial.mainTexture == _chatBgTexture)
                {
                    _stageBgMaterial.mainTexture = null;
                }

                DestroyBackgroundTexture(_chatBgTexture);
                _chatBgTexture = null;
            }

            if (_stageBgMaterial != null && _stageBgMaterial.mainTexture == _chatBgTexture)
            {
                _stageBgMaterial.mainTexture = null;
            }

            if (_stageBgObject != null)
            {
                _stageBgObject.SetActive(false);
            }
        }

        private void DestroyStageBackgroundResources()
        {
            ReleaseBackgroundTexture();
            if (_stageBgGradientTexture != null)
            {
                DestroyBackgroundTexture(_stageBgGradientTexture);
                _stageBgGradientTexture = null;
            }

            foreach (var pair in _stageBgPresetTextures)
            {
                if (pair.Value != null) DestroyBackgroundTexture(pair.Value);
            }

            _stageBgPresetTextures.Clear();
            if (_stageBgObject != null)
            {
                if (Application.isPlaying)
                {
                    UnityEngine.Object.Destroy(_stageBgObject);
                }
                else
                {
                    UnityEngine.Object.DestroyImmediate(_stageBgObject);
                }

                _stageBgObject = null;
            }

            if (_stageBgMaterial != null)
            {
                _stageBgMaterial.mainTexture = null;
                if (Application.isPlaying)
                {
                    UnityEngine.Object.Destroy(_stageBgMaterial);
                }
                else
                {
                    UnityEngine.Object.DestroyImmediate(_stageBgMaterial);
                }

                _stageBgMaterial = null;
            }

            if (_stageBgMesh != null)
            {
                if (Application.isPlaying)
                {
                    UnityEngine.Object.Destroy(_stageBgMesh);
                }
                else
                {
                    UnityEngine.Object.DestroyImmediate(_stageBgMesh);
                }

                _stageBgMesh = null;
            }

            _stageBgRenderer = null;
        }

        private void DestroyBackgroundGradient()
        {
            DestroyStageBackgroundResources();
        }

        private static void DestroyBackgroundTexture(Texture2D texture)
        {
            if (texture == null) return;
            if (Application.isPlaying)
            {
                UnityEngine.Object.Destroy(texture);
            }
            else
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        public bool ApplyBackgroundFileForTest(string sourcePath)
        {
            return ApplyPickedBackground(sourcePath);
        }

        public void CancelBackgroundPickForTest()
        {
            _bgPickPending = true;
            OnBackgroundPickCancelled();
        }

        public void SelectBackgroundPresetForTest(string preset)
        {
            SelectBackgroundPresetFromUi(preset);
        }

        public void ClearBackgroundForTest()
        {
            ClearBackgroundFromUi();
        }

        public void PickBackgroundForTest()
        {
            PickBackgroundFromUi();
        }
    }
}
