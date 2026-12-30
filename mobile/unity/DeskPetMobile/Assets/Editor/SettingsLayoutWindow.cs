#if UNITY_EDITOR
using DeskPet;
using DeskPet.UI;
using UnityEditor;
using UnityEngine;

namespace DeskPet.EditorTools
{
    /// <summary>设置面板布局调参：Play 模式下实时改参数并重建面板，满意后保存成 Resources JSON。</summary>
    public sealed class SettingsLayoutWindow : EditorWindow
    {
        private Vector2 _scroll;
        private SettingsPanel _panel;
        private bool _autoRebuild = true;
        private double _nextRebuildAt;

        [MenuItem("DeskPet/UI 布局调参")]
        private static void Open()
        {
            GetWindow<SettingsLayoutWindow>("UI 布局调参").minSize = new Vector2(360f, 480f);
        }

        private void OnGUI()
        {
            EditorGUILayout.HelpBox(
                "先点 Play，再调下面的值；点「重建并打开」看效果。保存后写到 Assets/Resources/deskpet-ui-layout.json，"
                + "正式运行会读取。", MessageType.Info);

            if (!EditorApplication.isPlaying)
            {
                EditorGUILayout.HelpBox("当前不在 Play 模式，调参看不到实时效果。", MessageType.Warning);
            }

            _panel = FindObjectOfType<SettingsPanel>();
            if (_panel == null)
            {
                EditorGUILayout.HelpBox("场景里没有 SettingsPanel（请打开 PetPortrait 场景并 Play）。",
                    MessageType.Warning);
            }

            _autoRebuild = EditorGUILayout.ToggleLeft("拖动时自动重建（面板会闪一下，属正常）", _autoRebuild);

            var layout = SettingsPanel.Layout;
            var before = JsonUtility.ToJson(layout);
            _scroll = EditorGUILayout.BeginScrollView(_scroll);

            Section("面板");
            layout.panelWidthRatio = Float("宽（屏宽比例）", layout.panelWidthRatio, 0.5f, 0.98f);
            layout.panelHeight = Float("高", layout.panelHeight, 600f, 1900f);
            layout.titleX = Float("标题位置 X", layout.titleX, -200f, 400f);
            layout.titleY = Float("标题位置 Y", layout.titleY, 0f, 200f);
            layout.titleFont = Float("标题字号", layout.titleFont, 20f, 90f);
            layout.titleBarHeight = Float("标题栏高", layout.titleBarHeight, 60f, 200f);
            layout.closeSize = Float("关闭按钮大小", layout.closeSize, 40f, 160f);
            layout.closeMargin = Float("关闭按钮基础边距", layout.closeMargin, 0f, 80f);
            layout.closeOffsetX = Float("关闭按钮位置 X", layout.closeOffsetX, -200f, 200f);
            layout.closeOffsetY = Float("关闭按钮位置 Y", layout.closeOffsetY, -200f, 200f);
            layout.closeFont = Float("关闭按钮字号", layout.closeFont, 16f, 70f);
            layout.helpWidth = Float("使用说明宽", layout.helpWidth, 120f, 500f);
            layout.helpHeight = Float("使用说明高", layout.helpHeight, 40f, 140f);
            layout.helpRowHeight = Float("使用说明行高", layout.helpRowHeight, 40f, 200f);
            layout.helpOffsetX = Float("使用说明位置 X", layout.helpOffsetX, -200f, 400f);
            layout.helpOffsetY = Float("使用说明位置 Y", layout.helpOffsetY, -200f, 200f);
            layout.helpFont = Float("使用说明字号", layout.helpFont, 16f, 60f);

            Section("玻璃");
            layout.glassStyle = EditorGUILayout.Popup("风格", layout.glassStyle,
                new[] { "厚重立体", "液态玻璃", "手机玻璃", "蓝色玻璃" });
            layout.phoneRimAlpha = Float("手机：边缘细高光", layout.phoneRimAlpha, 0f, 0.6f);
            layout.phoneShadowAlpha = Float("手机：投影浓度", layout.phoneShadowAlpha, 0f, 0.3f);
            layout.phoneShadowOffsetY = Float("手机：投影 Y 距离", layout.phoneShadowOffsetY, 0f, 12f);
            layout.liquidGlowAlpha = Float("液态：左上柔光", layout.liquidGlowAlpha, 0f, 0.4f);
            layout.liquidRimAlpha = Float("液态：边缘细高光", layout.liquidRimAlpha, 0f, 0.8f);
            layout.liquidRimThickness = Float("液态：高光粗细", layout.liquidRimThickness, 1f, 4f);
            layout.liquidShadowAlpha = Float("液态：投影浓度", layout.liquidShadowAlpha, 0f, 0.4f);
            layout.liquidShadowOffsetY = Float("液态：投影 Y 距离", layout.liquidShadowOffsetY, 0f, 20f);
            layout.panelShadowAlpha = Float("面板外投影", layout.panelShadowAlpha, 0f, 0.6f);
            layout.textShadowAlpha = Float("文字阴影", layout.textShadowAlpha, 0f, 0.6f);
            layout.panelAlpha = Float("面板不透明度", layout.panelAlpha, 0.25f, 1f);
            layout.cardAlpha = Float("卡片不透明度", layout.cardAlpha, 0.25f, 1f);
            layout.pifuAlpha = Float("皮套块不透明度", layout.pifuAlpha, 0f, 0.6f);
            layout.glassBorderAlpha = Float("玻璃边框亮度", layout.glassBorderAlpha, 0f, 1f);
            layout.glassHighlightAlpha = Float("玻璃高光", layout.glassHighlightAlpha, 0f, 0.4f);

            Section("立体/文字居中");
            layout.buttonTextOffsetY = Float("按钮文字 Y 偏移", layout.buttonTextOffsetY, -20f, 20f);
            layout.symbolAlignByGeometry = EditorGUILayout.Toggle("符号使用字形对齐", layout.symbolAlignByGeometry);
            layout.symbolTextOffsetY = Float("符号 Y 偏移（✕ ‹ ›）", layout.symbolTextOffsetY, -20f, 20f);
            layout.pagerGlyphOffsetY = Float("翻页符号额外 Y", layout.pagerGlyphOffsetY, -20f, 20f);
            layout.embossShadowAlpha = Float("立体阴影浓度", layout.embossShadowAlpha, 0f, 0.8f);
            layout.embossShadowOffsetY = Float("立体阴影 Y 距离", layout.embossShadowOffsetY, 0f, 40f);
            layout.embossHighlightAlpha = Float("顶部高光", layout.embossHighlightAlpha, 0f, 0.4f);
            layout.embossShadeAlpha = Float("底部内阴影", layout.embossShadeAlpha, 0f, 0.4f);
            layout.embossRimAlpha = Float("亮边", layout.embossRimAlpha, 0f, 0.4f);

            Section("圆环");
            layout.circleRowHeight = Float("圆环行高", layout.circleRowHeight, 180f, 600f);
            layout.circleSize = Float("圆大小", layout.circleSize, 60f, 320f);
            layout.circleRadius = Float("圆角半径（100=圆）", layout.circleRadius, 0f, 100f);
            layout.circleItemWidth = Float("单元宽", layout.circleItemWidth, 100f, 400f);
            layout.circleItemHeight = Float("单元高", layout.circleItemHeight, 160f, 600f);
            layout.circleSpacing = Float("圆间距", layout.circleSpacing, 0f, 80f);
            layout.circleGlyphFont = Float("圆内字号", layout.circleGlyphFont, 20f, 140f);
            layout.circleGlyphX = Float("圆内字 X", layout.circleGlyphX, -100f, 100f);
            layout.circleGlyphY = Float("圆内字 Y", layout.circleGlyphY, -100f, 100f);
            layout.circleLabelFont = Float("圆下字号", layout.circleLabelFont, 14f, 60f);
            layout.circleLabelX = Float("圆下文字 X", layout.circleLabelX, -100f, 100f);
            layout.circleLabelY = Float("圆下文字 Y", layout.circleLabelY, 0f, 200f);
            layout.pagerWidth = Float("翻页按钮宽", layout.pagerWidth, 30f, 160f);
            layout.pagerHeight = Float("翻页按钮高", layout.pagerHeight, 60f, 240f);
            layout.pagerOffsetX = Float("翻页按钮距右边", layout.pagerOffsetX, 0f, 120f);
            layout.pagerOffsetY = Float("翻页按钮基准 Y", layout.pagerOffsetY, -200f, 200f);
            layout.pagerPosX = Float("翻页按钮位置 X 偏移", layout.pagerPosX, -300f, 300f);
            layout.pagerPosY = Float("翻页按钮位置 Y 偏移", layout.pagerPosY, -300f, 300f);
            layout.pagerFont = Float("翻页按钮字号", layout.pagerFont, 20f, 100f);

            Section("皮套块");
            layout.pifuRowHeight = Float("行高", layout.pifuRowHeight, 240f, 800f);
            layout.pifuRightGap = Float("右侧按钮区宽", layout.pifuRightGap, 240f, 700f);
            layout.pifuCaptionFont = Float("标题字号", layout.pifuCaptionFont, 14f, 60f);
            layout.pifuInfoFont = Float("信息字号", layout.pifuInfoFont, 12f, 48f);
            layout.pifuHintFont = Float("提示字号", layout.pifuHintFont, 10f, 32f);
            layout.pifuButtonWidth = Float("按钮宽", layout.pifuButtonWidth, 80f, 320f);
            layout.pifuButtonHeight = Float("按钮高", layout.pifuButtonHeight, 40f, 140f);
            layout.pifuButtonFont = Float("按钮字号", layout.pifuButtonFont, 12f, 48f);
            layout.pifuNoteFont = Float("右上角小字字号", layout.pifuNoteFont, 10f, 40f);
            layout.pifuOffsetX = Float("皮套块位置 X", layout.pifuOffsetX, -300f, 300f);
            layout.pifuOffsetY = Float("皮套块位置 Y", layout.pifuOffsetY, -300f, 300f);
            layout.sideButtonWidth = Float("右侧按钮宽", layout.sideButtonWidth, 120f, 600f);
            layout.sideButtonHeight = Float("右侧按钮高", layout.sideButtonHeight, 50f, 200f);
            layout.sideButtonFont = Float("右侧按钮字号", layout.sideButtonFont, 14f, 60f);
            layout.restoreOffsetX = Float("恢复默认位置 X", layout.restoreOffsetX, -300f, 300f);
            layout.restoreOffsetY = Float("恢复默认位置 Y", layout.restoreOffsetY, -300f, 300f);
            layout.quitOffsetX = Float("退出桌宠位置 X", layout.quitOffsetX, -300f, 300f);
            layout.quitOffsetY = Float("退出桌宠位置 Y", layout.quitOffsetY, -300f, 300f);

            Section("弹出卡片");
            layout.popupWidth = Float("卡片宽", layout.popupWidth, 400f, 1000f);
            layout.popupMinHeight = Float("最小高", layout.popupMinHeight, 240f, 900f);
            layout.popupMaxHeight = Float("最大高", layout.popupMaxHeight, 400f, 1600f);
            layout.popupTitleHeight = Float("标题栏高", layout.popupTitleHeight, 60f, 200f);
            layout.popupTitleFont = Float("标题字号", layout.popupTitleFont, 18f, 70f);
            layout.popupCloseSize = Float("关闭按钮", layout.popupCloseSize, 40f, 120f);
            layout.popupSpacing = Float("行间距", layout.popupSpacing, 0f, 40f);
            layout.popupPadding = Float("内边距", layout.popupPadding, 0f, 60f);
            layout.popupOffsetX = Float("卡片位置 X", layout.popupOffsetX, -400f, 400f);
            layout.popupOffsetY = Float("卡片位置 Y", layout.popupOffsetY, -400f, 400f);

            Section("行/字号");
            layout.switchRowHeight = Float("开关行高", layout.switchRowHeight, 80f, 240f);
            layout.sliderRowHeight = Float("滑杆行高", layout.sliderRowHeight, 100f, 320f);
            layout.buttonRowHeight = Float("按钮行高", layout.buttonRowHeight, 80f, 260f);
            layout.infoRowHeight = Float("信息行高", layout.infoRowHeight, 60f, 240f);
            layout.actionRowHeight = Float("动作行高", layout.actionRowHeight, 60f, 240f);
            layout.actionSpacing = Float("动作行间隔", layout.actionSpacing, 0f, 60f);
            layout.actionFont = Float("动作字号", layout.actionFont, 16f, 60f);
            layout.labelFont = Float("标签字号", layout.labelFont, 16f, 64f);
            layout.valueFont = Float("数值字号", layout.valueFont, 14f, 56f);
            layout.buttonFont = Float("按钮字号", layout.buttonFont, 16f, 64f);
            layout.sliderLabelHeight = Float("滑杆标签高", layout.sliderLabelHeight, 24f, 100f);
            layout.sliderLabelY = Float("滑杆标签 Y", layout.sliderLabelY, 0f, 80f);
            layout.sliderLabelWidth = Float("滑杆标签宽", layout.sliderLabelWidth, 100f, 800f);
            layout.sliderValueWidth = Float("滑杆数值宽", layout.sliderValueWidth, 100f, 800f);
            layout.sliderSidePadding = Float("滑杆左右边距", layout.sliderSidePadding, 0f, 60f);
            layout.sliderTop = Float("滑杆上边距", layout.sliderTop, 40f, 200f);
            layout.sliderBottom = Float("滑杆下边距", layout.sliderBottom, 0f, 120f);
            layout.sliderHandleSize = Float("滑杆把手大小", layout.sliderHandleSize, 16f, 80f);

            EditorGUILayout.Space(10f);

            if (GUILayout.Button("重建并打开面板", GUILayout.Height(30f)))
            {
                if (_panel != null)
                {
                    _panel.RebuildLayout();
                    _panel.Open();
                }
            }

            if (GUILayout.Button("保存到 Resources", GUILayout.Height(26f)))
            {
                SettingsLayout.Save(layout);
                Debug.Log("[SettingsLayout] saved Assets/Resources/" + SettingsLayout.ResourceName + ".json");
            }

            if (GUILayout.Button("从 Resources 重载", GUILayout.Height(24f)))
            {
                SettingsPanel.Layout = SettingsLayout.Load();
                _panel?.RebuildLayout();
            }

            if (GUILayout.Button("恢复默认", GUILayout.Height(24f)))
            {
                SettingsPanel.Layout = SettingsLayout.CreateDefault();
                _panel?.RebuildLayout();
            }

            EditorGUILayout.EndScrollView();

            var changed = before != JsonUtility.ToJson(layout);

            if (changed && _autoRebuild && _panel != null
                && EditorApplication.timeSinceStartup >= _nextRebuildAt)
            {
                _nextRebuildAt = EditorApplication.timeSinceStartup + 0.15;
                _panel.RebuildLayout();
                if (!_panel.IsOpen)
                {
                    _panel.Open();
                }
            }
        }

        private static void Section(string title)
        {
            EditorGUILayout.Space(8f);
            EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
        }

        private static float Float(string label, float value, float min, float max)
        {
            return EditorGUILayout.Slider(label, value, min, max);
        }
    }
}
#endif
