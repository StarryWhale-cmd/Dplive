using System;
using System.IO;
using UnityEngine;

namespace DeskPet.UI
{
    /// <summary>
    /// 设置面板的可调布局参数（运行时构建用）。
    /// 默认值 = 当前已验收的样式；Editor 窗口「DeskPet/UI 布局调参」可在 Play 时实时改并保存到
    /// Assets/Resources/deskpet-ui-layout.json，正式运行读取。
    /// </summary>
    [Serializable]
    public sealed class SettingsLayout
    {
        public const string ResourceName = "deskpet-ui-layout";

        [Header("面板")]
        public float panelWidthRatio = 0.92f;
        public float panelHeight = 1500f;
        public float panelAlpha = 0.90f;
        public float cardAlpha = 0.86f;
        public float pifuAlpha = 0.22f;
        public float glassBorderAlpha = 0.60f;
        public float glassHighlightAlpha = 0.04f;
        public int glassStyle = 3;                     // 0=厚重 1=液态 2=手机玻璃 3=蓝色玻璃
        public float panelShadowAlpha = 0.10f;
        public float phoneRimAlpha = 0.14f;
        public float phoneShadowAlpha = 0.04f;
        public float phoneShadowOffsetY = 1f;
        public float textShadowAlpha = 0.30f;
        public float liquidShadowAlpha = 0.08f;
        public float liquidShadowOffsetY = 2f;
        public float liquidRimAlpha = 0.65f;
        public float liquidRimThickness = 2f;
        public float liquidGlowAlpha = 0.24f;
        public float titleFont = 46f;
        public float titleX = 40f;
        public float titleY = 26f;
        public float titleBarHeight = 110f;
        public float closeSize = 88f;
        public float closeMargin = 24f;
        public float closeOffsetX = 0f;
        public float closeOffsetY = 0f;
        public float closeFont = 40f;
        public float helpWidth = 300f;
        public float helpHeight = 76f;
        public float helpRowHeight = 84f;
        public float helpOffsetX = 0f;
        public float helpOffsetY = 0f;
        public float helpFont = 34f;

        [Header("圆环")]
        public float circleRowHeight = 400f;
        public float circleSize = 200f;
        public float circleRadius = 52f;
        public float circleItemWidth = 210f;
        public float circleItemHeight = 360f;
        public float circleSpacing = 20f;
        public float circleGlyphFont = 76f;
        public float circleGlyphX = 0f;
        public float circleGlyphY = 0f;
        public float circleLabelFont = 32f;
        public float circleLabelX = 0f;
        public float circleLabelY = 96f;
        public float pagerWidth = 72f;
        public float pagerHeight = 120f;
        public float pagerOffsetX = 10f;
        public float pagerOffsetY = 0f;
        public float pagerPosX = 0f;
        public float pagerPosY = 0f;
        public float pagerFont = 56f;

        [Header("皮套块")]
        public float pifuRowHeight = 470f;
        public float pifuRightGap = 430f;
        public float pifuCaptionFont = 32f;
        public float pifuInfoFont = 26f;
        public float pifuHintFont = 20f;
        public float pifuButtonWidth = 220f;
        public float pifuButtonHeight = 82f;
        public float pifuButtonFont = 26f;
        public float pifuNoteFont = 24f;
        public float pifuOffsetX = 0f;
        public float pifuOffsetY = 0f;
        public float sideButtonWidth = 400f;
        public float sideButtonHeight = 110f;
        public float sideButtonFont = 32f;
        public float restoreOffsetX = 0f;
        public float restoreOffsetY = 0f;
        public float quitOffsetX = 0f;
        public float quitOffsetY = 0f;

        [Header("弹出卡片")]
        public float popupWidth = 900f;
        public float popupMinHeight = 420f;
        public float popupMaxHeight = 1100f;
        public float popupTitleHeight = 100f;
        public float popupTitleFont = 40f;
        public float popupCloseSize = 76f;
        public float popupSpacing = 12f;
        public float popupPadding = 24f;
        public float popupOffsetX = 0f;
        public float popupOffsetY = 0f;

        [Header("行/字号")]
        public float switchRowHeight = 132f;
        public float sliderRowHeight = 190f;
        public float buttonRowHeight = 132f;
        public float infoRowHeight = 120f;
        public float actionRowHeight = 104f;
        public float actionSpacing = 4f;
        public float buttonTextOffsetY = 0f;
        public bool symbolAlignByGeometry = true;
        public float symbolTextOffsetY = -2.5f;
        public float pagerGlyphOffsetY = 0f;
        public float embossShadowAlpha = 0.35f;
        public float embossShadowOffsetY = 8f;
        public float embossHighlightAlpha = 0.10f;
        public float embossShadeAlpha = 0.16f;
        public float embossRimAlpha = 0.18f;
        public float actionFont = 32f;
        public float sliderLabelHeight = 60f;
        public float sliderLabelY = 8f;
        public float sliderLabelWidth = 420f;
        public float sliderValueWidth = 340f;
        public float sliderSidePadding = 24f;
        public float sliderTop = 92f;
        public float sliderBottom = 30f;
        public float sliderHandleSize = 44f;
        public float labelFont = 38f;
        public float valueFont = 34f;
        public float buttonFont = 38f;

        public static SettingsLayout CreateDefault()
        {
            return new SettingsLayout();
        }

        public static SettingsLayout Load()
        {
            var asset = Resources.Load<TextAsset>(ResourceName);
            if (asset == null || string.IsNullOrEmpty(asset.text))
            {
                return CreateDefault();
            }

            try
            {
                // 先建默认值再覆盖：旧 JSON 缺少的新字段会保留默认值，而不是变成 0
                var layout = CreateDefault();
                JsonUtility.FromJsonOverwrite(asset.text, layout);
                layout.ClampAll();
                return layout;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[SettingsLayout] 读布局失败，用默认值：" + e.Message);
                return CreateDefault();
            }
        }

        public static void Save(SettingsLayout layout)
        {
            if (layout == null)
            {
                return;
            }

            layout.ClampAll();
            var dir = Path.Combine(Application.dataPath, "Resources");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, ResourceName + ".json"),
                JsonUtility.ToJson(layout, true));
#if UNITY_EDITOR
            UnityEditor.AssetDatabase.Refresh();
#endif
        }

        public void ClampAll()
        {
            panelWidthRatio = Mathf.Clamp(panelWidthRatio, 0.5f, 0.98f);
            panelAlpha = Mathf.Clamp(panelAlpha, 0.25f, 1f);
            cardAlpha = Mathf.Clamp(cardAlpha, 0.25f, 1f);
            pifuAlpha = Mathf.Clamp(pifuAlpha, 0f, 0.6f);
            glassBorderAlpha = Mathf.Clamp(glassBorderAlpha, 0f, 1f);
            glassHighlightAlpha = Mathf.Clamp(glassHighlightAlpha, 0f, 0.4f);
            glassStyle = Mathf.Clamp(glassStyle, 0, 3);
            phoneRimAlpha = Mathf.Clamp(phoneRimAlpha, 0f, 0.6f);
            phoneShadowAlpha = Mathf.Clamp(phoneShadowAlpha, 0f, 0.3f);
            phoneShadowOffsetY = Mathf.Clamp(phoneShadowOffsetY, 0f, 12f);
            panelShadowAlpha = Mathf.Clamp(panelShadowAlpha, 0f, 0.6f);
            textShadowAlpha = Mathf.Clamp(textShadowAlpha, 0f, 0.6f);
            liquidShadowAlpha = Mathf.Clamp(liquidShadowAlpha, 0f, 0.4f);
            liquidShadowOffsetY = Mathf.Clamp(liquidShadowOffsetY, 0f, 20f);
            liquidRimAlpha = Mathf.Clamp(liquidRimAlpha, 0f, 0.8f);
            liquidRimThickness = Mathf.Clamp(liquidRimThickness, 1f, 4f);
            liquidGlowAlpha = Mathf.Clamp(liquidGlowAlpha, 0f, 0.4f);
            panelHeight = Mathf.Clamp(panelHeight, 600f, 1900f);
            titleX = Mathf.Clamp(titleX, -200f, 400f);
            titleFont = Mathf.Clamp(titleFont, 20f, 90f);
            titleBarHeight = Mathf.Clamp(titleBarHeight, 60f, 200f);
            closeSize = Mathf.Clamp(closeSize, 40f, 160f);
            closeOffsetX = Mathf.Clamp(closeOffsetX, -200f, 200f);
            closeOffsetY = Mathf.Clamp(closeOffsetY, -200f, 200f);
            closeFont = Mathf.Clamp(closeFont, 16f, 70f);
            helpRowHeight = Mathf.Clamp(helpRowHeight, 40f, 200f);
            helpOffsetX = Mathf.Clamp(helpOffsetX, -200f, 400f);
            helpOffsetY = Mathf.Clamp(helpOffsetY, -200f, 200f);
            helpWidth = Mathf.Clamp(helpWidth, 120f, 500f);
            helpHeight = Mathf.Clamp(helpHeight, 40f, 140f);
            helpFont = Mathf.Clamp(helpFont, 16f, 60f);
            circleRowHeight = Mathf.Clamp(circleRowHeight, 180f, 600f);
            circleSize = Mathf.Clamp(circleSize, 60f, 320f);
            circleRadius = Mathf.Clamp(circleRadius, 0f, 100f);
            circleItemWidth = Mathf.Clamp(circleItemWidth, circleSize, 400f);
            circleItemHeight = Mathf.Clamp(circleItemHeight, circleSize + 60f, 600f);
            circleGlyphFont = Mathf.Clamp(circleGlyphFont, 20f, 140f);
            circleGlyphX = Mathf.Clamp(circleGlyphX, -100f, 100f);
            circleGlyphY = Mathf.Clamp(circleGlyphY, -100f, 100f);
            circleLabelX = Mathf.Clamp(circleLabelX, -100f, 100f);
            pagerWidth = Mathf.Clamp(pagerWidth, 30f, 160f);
            pagerHeight = Mathf.Clamp(pagerHeight, 60f, 240f);
            pagerOffsetX = Mathf.Clamp(pagerOffsetX, 0f, 120f);
            pagerOffsetY = Mathf.Clamp(pagerOffsetY, -200f, 200f);
            pagerPosX = Mathf.Clamp(pagerPosX, -300f, 300f);
            pagerPosY = Mathf.Clamp(pagerPosY, -300f, 300f);
            pagerFont = Mathf.Clamp(pagerFont, 20f, 100f);
            circleLabelFont = Mathf.Clamp(circleLabelFont, 14f, 60f);
            pifuRowHeight = Mathf.Clamp(pifuRowHeight, 240f, 800f);
            pifuRightGap = Mathf.Clamp(pifuRightGap, 240f, 700f);
            pifuCaptionFont = Mathf.Clamp(pifuCaptionFont, 14f, 60f);
            pifuInfoFont = Mathf.Clamp(pifuInfoFont, 12f, 48f);
            pifuHintFont = Mathf.Clamp(pifuHintFont, 10f, 32f);
            pifuButtonWidth = Mathf.Clamp(pifuButtonWidth, 80f, 320f);
            pifuButtonHeight = Mathf.Clamp(pifuButtonHeight, 40f, 140f);
            pifuButtonFont = Mathf.Clamp(pifuButtonFont, 12f, 48f);
            pifuNoteFont = Mathf.Clamp(pifuNoteFont, 10f, 40f);
            pifuOffsetX = Mathf.Clamp(pifuOffsetX, -300f, 300f);
            pifuOffsetY = Mathf.Clamp(pifuOffsetY, -300f, 300f);
            sideButtonWidth = Mathf.Clamp(sideButtonWidth, 120f, 600f);
            sideButtonHeight = Mathf.Clamp(sideButtonHeight, 50f, 200f);
            sideButtonFont = Mathf.Clamp(sideButtonFont, 14f, 60f);
            restoreOffsetX = Mathf.Clamp(restoreOffsetX, -300f, 300f);
            restoreOffsetY = Mathf.Clamp(restoreOffsetY, -300f, 300f);
            quitOffsetX = Mathf.Clamp(quitOffsetX, -300f, 300f);
            quitOffsetY = Mathf.Clamp(quitOffsetY, -300f, 300f);
            popupWidth = Mathf.Clamp(popupWidth, 400f, 1000f);
            popupMinHeight = Mathf.Clamp(popupMinHeight, 240f, 900f);
            popupMaxHeight = Mathf.Clamp(popupMaxHeight, popupMinHeight, 1600f);
            popupTitleHeight = Mathf.Clamp(popupTitleHeight, 60f, 200f);
            popupTitleFont = Mathf.Clamp(popupTitleFont, 18f, 70f);
            popupCloseSize = Mathf.Clamp(popupCloseSize, 40f, 120f);
            popupSpacing = Mathf.Clamp(popupSpacing, 0f, 40f);
            popupPadding = Mathf.Clamp(popupPadding, 0f, 60f);
            popupOffsetX = Mathf.Clamp(popupOffsetX, -400f, 400f);
            popupOffsetY = Mathf.Clamp(popupOffsetY, -400f, 400f);
            switchRowHeight = Mathf.Clamp(switchRowHeight, 80f, 240f);
            sliderRowHeight = Mathf.Clamp(sliderRowHeight, 100f, 320f);
            buttonRowHeight = Mathf.Clamp(buttonRowHeight, 80f, 260f);
            infoRowHeight = Mathf.Clamp(infoRowHeight, 60f, 240f);
            actionRowHeight = Mathf.Clamp(actionRowHeight, 60f, 240f);
            actionSpacing = Mathf.Clamp(actionSpacing, 0f, 60f);
            buttonTextOffsetY = Mathf.Clamp(buttonTextOffsetY, -20f, 20f);
            symbolTextOffsetY = Mathf.Clamp(symbolTextOffsetY, -20f, 20f);
            pagerGlyphOffsetY = Mathf.Clamp(pagerGlyphOffsetY, -20f, 20f);
            embossShadowAlpha = Mathf.Clamp(embossShadowAlpha, 0f, 0.8f);
            embossShadowOffsetY = Mathf.Clamp(embossShadowOffsetY, 0f, 40f);
            embossHighlightAlpha = Mathf.Clamp(embossHighlightAlpha, 0f, 0.4f);
            embossShadeAlpha = Mathf.Clamp(embossShadeAlpha, 0f, 0.4f);
            embossRimAlpha = Mathf.Clamp(embossRimAlpha, 0f, 0.4f);
            sliderLabelHeight = Mathf.Clamp(sliderLabelHeight, 24f, 100f);
            sliderLabelY = Mathf.Clamp(sliderLabelY, 0f, 80f);
            sliderLabelWidth = Mathf.Clamp(sliderLabelWidth, 100f, 800f);
            sliderValueWidth = Mathf.Clamp(sliderValueWidth, 100f, 800f);
            sliderSidePadding = Mathf.Clamp(sliderSidePadding, 0f, 60f);
            sliderTop = Mathf.Clamp(sliderTop, 40f, 200f);
            sliderBottom = Mathf.Clamp(sliderBottom, 0f, 120f);
            sliderHandleSize = Mathf.Clamp(sliderHandleSize, 16f, 80f);
            actionFont = Mathf.Clamp(actionFont, 16f, 60f);
            labelFont = Mathf.Clamp(labelFont, 16f, 64f);
            valueFont = Mathf.Clamp(valueFont, 14f, 56f);
            buttonFont = Mathf.Clamp(buttonFont, 16f, 64f);
        }

        public int TitleFont { get { return Mathf.RoundToInt(titleFont); } }
        public int CloseFont { get { return Mathf.RoundToInt(closeFont); } }
        public int PagerFont { get { return Mathf.RoundToInt(pagerFont); } }
        public int PifuButtonFont { get { return Mathf.RoundToInt(pifuButtonFont); } }
        public int PifuNoteFont { get { return Mathf.RoundToInt(pifuNoteFont); } }
        public int SideButtonFont { get { return Mathf.RoundToInt(sideButtonFont); } }
        public int HelpFont { get { return Mathf.RoundToInt(helpFont); } }
        public int CircleGlyphFont { get { return Mathf.RoundToInt(circleGlyphFont); } }
        public int CircleLabelFont { get { return Mathf.RoundToInt(circleLabelFont); } }
        public int PifuCaptionFont { get { return Mathf.RoundToInt(pifuCaptionFont); } }
        public int PifuInfoFont { get { return Mathf.RoundToInt(pifuInfoFont); } }
        public int PifuHintFont { get { return Mathf.RoundToInt(pifuHintFont); } }
        public int PopupTitleFont { get { return Mathf.RoundToInt(popupTitleFont); } }
        public int ActionFont { get { return Mathf.RoundToInt(actionFont); } }
        public int LabelFont { get { return Mathf.RoundToInt(labelFont); } }
        public int ValueFont { get { return Mathf.RoundToInt(valueFont); } }
        public int ButtonFont { get { return Mathf.RoundToInt(buttonFont); } }
    }
}
