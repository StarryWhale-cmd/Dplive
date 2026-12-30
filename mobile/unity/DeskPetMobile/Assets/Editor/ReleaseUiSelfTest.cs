using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using DeskPet;
using DeskPet.Import;
using DeskPet.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace DeskPet.EditorTools
{
    /// <summary>
    /// P3b：Release 空状态 UI/门控/导入列表/选 active/删除回空自检（含空态截图），并确认 Dev 有内置时不出现空态。
    /// </summary>
    public static class ReleaseUiSelfTest
    {
        public static void Run()
        {
            var outDir = Path.Combine(Application.dataPath, "..", "Logs", "ci");
            Directory.CreateDirectory(outDir);
            var workDir = Path.Combine(outDir, "p3b-release-ui");
            if (Directory.Exists(workDir)) Directory.Delete(workDir, true);
            Directory.CreateDirectory(workDir);

            var report = new Report { startedAt = DateTime.UtcNow.ToString("o"), workDir = workDir };
            var modelsRoot = Path.Combine(Application.persistentDataPath, "models");
            var modelsRootExisted = Directory.Exists(modelsRoot);
            var createdPackageId = string.Empty;
            try
            {
                SettingsStore.SetFilePathForTest(Path.Combine(workDir, "settings.json"));
                RunRelease(report, workDir, out createdPackageId);
                RunDev(report);
                RunStartupInvalidActive(report, workDir);
            }
            catch (Exception e)
            {
                Check(report, "exception", false, e.GetType().Name + ": " + e.Message + "\n" + e.StackTrace);
            }
            finally
            {
                if (!string.IsNullOrEmpty(createdPackageId))
                {
                    var dir = Path.Combine(modelsRoot, createdPackageId);
                    try
                    {
                        if (Directory.Exists(dir)) Directory.Delete(dir, true);
                    }
                    catch (Exception)
                    {
                        // 清理失败不影响测试结论
                    }
                }

                try
                {
                    if (!modelsRootExisted && Directory.Exists(modelsRoot)
                        && Directory.GetDirectories(modelsRoot).Length == 0
                        && Directory.GetFiles(modelsRoot).Length == 0)
                    {
                        Directory.Delete(modelsRoot, true);
                    }
                }
                catch (Exception)
                {
                    // 清理失败不影响测试结论
                }

                SettingsStore.ClearFilePathForTest();
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }

            report.finishedAt = DateTime.UtcNow.ToString("o");
            report.total = report.cases.Count;
            report.passed = report.cases.Count(c => c.pass);
            report.failed = report.cases.Count(c => !c.pass);
            var jsonPath = Path.Combine(outDir, "p3b-release-ui.json");
            File.WriteAllText(jsonPath, JsonUtility.ToJson(report, true), new UTF8Encoding(false));
            Debug.Log("CI_P3B_RESULT ok=" + (report.failed == 0)
                + " total=" + report.cases.Count
                + " passed=" + report.passed
                + " failed=" + report.failed
                + " json=" + jsonPath);
            if (report.failed > 0)
            {
                foreach (var item in report.cases)
                {
                    if (!item.pass) Debug.LogError("CI_P3B_FAIL " + item.name + " detail=" + item.detail);
                }

                if (Application.isBatchMode) EditorApplication.Exit(2);
                return;
            }

            if (Application.isBatchMode) EditorApplication.Exit(0);
        }

        private static void RunRelease(Report report, string workDir, out string importedId)
        {
            importedId = string.Empty;
            SettingsStore.Current.activeModelId = string.Empty;
            SettingsStore.Save();

            EditorSceneManager.OpenScene(MobileCi.ReleasePortraitScenePath, OpenSceneMode.Single);
            var host = UnityEngine.Object.FindObjectOfType<ModelHost>();
            var panel = UnityEngine.Object.FindObjectOfType<SettingsPanel>();
            if (host == null || panel == null)
            {
                Check(report, "release.hostPanel", false, "host=" + (host != null) + " panel=" + (panel != null));
                return;
            }

            InvokePrivate(panel, "Awake");
            var bubble = UnityEngine.Object.FindObjectOfType<PetBubble>();
            if (bubble != null) InvokePrivate(bubble, "Awake");
            InvokePrivate(host, "Start");
            InvokePrivate(panel, "Start");

            var emptyVisible = panel.IsEmptyStateVisible;
            var emptyText = panel.EmptyStateText;
            var emptyTextOk = emptyText.Contains("还没有皮套")
                && emptyText.Contains("请导入作者发布的 zip 皮套包")
                && emptyText.Contains("导入皮套")
                && emptyText.Contains("使用说明");
            var pifu = panel.PifuSummary;
            var pifuOk = pifu.Contains("当前运行：无模型")
                && pifu.Contains("已导入：0 套")
                && pifu.Contains("还没有皮套，请导入作者发布的 zip");
            string pifuLayoutDetail;
            var pifuLayoutOk = PifuTextsFit(panel, out pifuLayoutDetail);
            Check(report, "release.emptyState", emptyVisible && emptyTextOk && pifuOk,
                "visible=" + emptyVisible + " textOk=" + emptyTextOk + " pifu=[" + pifu + "]");
            Check(report, "release.pifuLayout", pifuLayoutOk, pifuLayoutDetail);
            var panelRoot = GetField(panel, "_panelRoot") as RectTransform;
            var uiRoot = panelRoot != null ? panelRoot.parent : null;
            var scrollForwarders = uiRoot != null
                ? uiRoot.GetComponentsInChildren<ScrollDragForwarder>(true)
                : new ScrollDragForwarder[0];
            var popupScroll = GetField(panel, "_popupScroll") as ScrollRect;
            Check(report, "release.scrollNoDualHandler",
                scrollForwarders.Length == 0 && popupScroll != null && uiRoot != null,
                "forwarders=" + scrollForwarders.Length + " popupScroll=" + (popupScroll != null)
                + " uiRoot=" + (uiRoot != null));
            var panelScroll = panelRoot != null ? panelRoot.Find("Scroll") : null;
            var panelScrollRect = panelScroll != null ? panelScroll.GetComponent<ScrollRect>() : null;
            var viewportHitOk = ViewportHasRaycast(popupScroll != null ? popupScroll.viewport : null)
                && ViewportHasRaycast(panelScrollRect != null ? panelScrollRect.viewport : null);
            Check(report, "release.scrollViewportRaycast", viewportHitOk,
                "popupViewport=" + ViewportRaycastDetail(popupScroll != null ? popupScroll.viewport : null)
                + " panelViewport=" + ViewportRaycastDetail(panelScrollRect != null ? panelScrollRect.viewport : null));
            var routers = uiRoot != null
                ? uiRoot.GetComponentsInChildren<SliderDragRouter>(true)
                : new SliderDragRouter[0];
            var routerBound = routers.Length > 0;
            foreach (var router in routers)
            {
                if ((GetField(router, "_scroll") as ScrollRect) == null)
                {
                    routerBound = false;
                    break;
                }
            }
            Check(report, "release.sliderRouterBound", routerBound, "routers=" + routers.Length);
            Debug.Log("CI_P3B_EMPTY visible=" + emptyVisible + " text=[" + emptyText + "] pifu=[" + pifu + "]");

            // 截图：Overlay Canvas 临时转 ScreenSpaceCamera 后在编辑模式下渲染
            var shotPath = Path.Combine(MobileCi.CiOutDir, "p3b-release-empty.png");
            var shotOk = CaptureCanvas(shotPath);
            Check(report, "release.emptyScreenshot", shotOk, "path=" + shotPath);

            // 使用说明按钮（空态入口 + 设置内入口同一版本）：打开/滚动/返回关闭/关键文案/无 Markdown 标记
            var helpClicked = panel.ClickEmptyButtonForTest("使用说明");
            var helpOpen = panel.IsHelpOpen;
            var helpText = GetHelpText(panel);
            var helpNorm = helpText.Replace('\u00A0', ' ');
            var helpSearch = NormalizeHelpForMatch(helpText);
            var helpCompact = CompactHelpForMatch(helpText);
            var requiredHelp = new[]
            {
                "参考与致谢", "DeepFish-desktop-pet", "PolyForm Noncommercial License 1.0.0",
                "Required Notice: Copyright (c) 2026 Rockau", "非商业", "没有使用 DeepFish",
                "大肥鱼", "薇薇安", "艾莲", "剧情", "工作台", "图片库", "preset",
                "API Key", "已知限制", "1.2 适配系统", "Live2D 模型格式", "Android 7.0",
                "支持 Android 7.0 及以上", "已在 Android 16/17 真机验证",
                "目标 API 34", "8GB 设备高画质自动回退标准档", "贴图最高边 2048",
                "Cubism SDK 5-r.3", "不支持旧 Cubism 2", "模型格式",
                "Android 7–15 未逐一验证", "9GB/高内存压力未全面复测"
            };
            var missingHelp = requiredHelp.Where(t => !helpCompact.Contains(CompactHelpForMatch(t))).ToList();
            var rawMarkdown = helpText.Contains("**") || helpText.Contains("`") || helpText.Contains("](")
                || helpText.Split('\n').Any(l => l.TrimStart().StartsWith("# ", StringComparison.Ordinal)
                    || l.TrimStart().StartsWith("## ", StringComparison.Ordinal));
            var noSyncNote = !helpText.Contains("sync_help_guide") && !helpText.Contains("help-user-guide.txt")
                && !helpText.Contains("App 内「设置 → 使用说明」");
            var helpJoined = helpText.Replace('\u00A0', ' ').Replace("\n", string.Empty).Replace("\r", string.Empty);
            var s12Start = helpJoined.IndexOf("〔1.2 适配系统、设备与 Live2D 模型格式〕", StringComparison.Ordinal);
            var s12End = s12Start >= 0 ? helpJoined.IndexOf("【2. 设置面板与滚动】", s12Start, StringComparison.Ordinal) : -1;
            var s12 = s12Start >= 0 && s12End > s12Start ? helpJoined.Substring(s12Start, s12End - s12Start) : string.Empty;
            var s12Clean = s12.Length > 0 && !s12.Contains("Honor") && !s12.Contains("ELI-AN00")
                && !s12.Contains("12GB") && !s12.Contains("异品牌") && !s12.Contains("B-3")
                && !s12.Contains("8GB/9GB") && !s12.Contains("最低安装要求")
                && s12.Contains("支持 Android 7.0 及以上") && s12.Contains("目标 API 34")
                && s12.Contains("已在 Android 16/17 真机验证");
            var oldWording = helpCompact.Contains("Honor") || helpCompact.Contains("ELI-AN00")
                || helpCompact.Contains("12GB") || helpCompact.Contains("异品牌") || helpCompact.Contains("B-3")
                || helpCompact.Contains("仅当前验证设备") || helpCompact.Contains("真机测试待补")
                || helpCompact.Contains("最低安装要求");
            var helpVersionOk = helpCompact.Contains(CompactHelpForMatch("已在 Android 16/17 真机验证"))
                && helpCompact.Contains(CompactHelpForMatch("Android 7–15 未逐一验证"))
                && helpCompact.Contains(CompactHelpForMatch("9GB/高内存压力未全面复测"));
            var helpOk = helpClicked && helpOpen && missingHelp.Count == 0 && !rawMarkdown && noSyncNote
                && s12Clean && !oldWording && helpVersionOk;
            var helpScroll = panel.HelpScrollForTest;
            var helpContent = panel.HelpContentForTest;
            var helpScrollable = helpScroll != null && helpScroll.vertical && !helpScroll.horizontal
                && helpContent != null && helpContent.childCount >= 10;
            float helpContentHeight = 0f, helpViewportHeight = 0f;
            var helpScrolled = false;
            if (helpScrollable)
            {
                Canvas.ForceUpdateCanvases();
                LayoutRebuilder.ForceRebuildLayoutImmediate(helpContent);
                helpContentHeight = helpContent.rect.height;
                helpViewportHeight = helpScroll.viewport != null ? helpScroll.viewport.rect.height : 0f;
                helpScroll.verticalNormalizedPosition = 0f;
                helpScrolled = helpScroll.verticalNormalizedPosition <= 0.01f;
                helpScroll.verticalNormalizedPosition = 1f;
            }
            var helpBack = panel.HandleBackForTest();
            var helpBackOk = helpBack && !panel.IsHelpOpen;
            var settingsHelpClick = panel.ClickHelpButtonForTest(false);
            var settingsHelpOpen = panel.IsHelpOpen;
            var settingsHelpText = GetHelpText(panel);
            var sameVersion = settingsHelpClick && settingsHelpOpen && settingsHelpText == helpText;
            panel.CloseHelp();
            Check(report, "release.help", helpOk && helpBackOk && sameVersion && helpScrollable
                && helpContentHeight > helpViewportHeight + 10f && helpScrolled,
                "clicked=" + helpClicked + " open=" + helpOpen + " missing=" + string.Join(",", missingHelp)
                + " rawMd=" + rawMarkdown + " s12Clean=" + s12Clean + " oldWording=" + oldWording
                + " versionOk=" + helpVersionOk + " scroll=" + helpScrollable
                + " contentH=" + helpContentHeight.ToString("F0") + " viewportH=" + helpViewportHeight.ToString("F0")
                + " scrolled=" + helpScrolled + " back=" + helpBackOk + " sameEntry=" + sameVersion);
            var helpGuideSync = HelpGuideMatchesDoc(helpText, out var helpGuideDetail);
            Check(report, "release.helpGuideSync", helpGuideSync, helpGuideDetail);
            // 可见竖向滑杆：绑定、宽度/触摸、不遮字、在卡片内、可拖、打开回顶部、关闭不关设置
            var settingsWasOpen = panel.IsOpen;
            var bar = panel.HelpScrollbarForTest;
            var barGo = bar != null ? bar.gameObject : null;
            var barRect = barGo != null ? barGo.transform as RectTransform : null;
            var barCard = panel.HelpContentForTest != null ? panel.HelpContentForTest.parent : null;
            var helpRootForBar = GetField(panel, "_helpRoot") as GameObject;
            var helpCardRect = helpRootForBar != null
                ? helpRootForBar.transform.Find("HelpCard") as RectTransform : null;
            var openAgain = panel.ClickHelpButtonForTest(false);
            Canvas.ForceUpdateCanvases();
            if (helpContent != null) LayoutRebuilder.ForceRebuildLayoutImmediate(helpContent);
            Vector2 barMin, barMax, vpMin, vpMax, cardMin, cardMax;
            WorldRect(barRect, out barMin, out barMax);
            WorldRect(helpScroll != null ? helpScroll.viewport : null, out vpMin, out vpMax);
            WorldRect(helpCardRect, out cardMin, out cardMax);
            var barWidth = barRect != null ? barRect.rect.width : 0f;
            var barBound = bar != null && helpScroll != null && helpScroll.verticalScrollbar == bar
                && helpScroll.verticalScrollbarVisibility == ScrollRect.ScrollbarVisibility.AutoHide
                && bar.interactable && bar.handleRect != null
                && barRect != null && barWidth >= 28f;
            var barInside = barRect != null && helpCardRect != null
                && barMin.x >= cardMin.x - 1f && barMax.x <= cardMax.x + 1f
                && barMin.y >= cardMin.y - 1f && barMax.y <= cardMax.y + 1f;
            var textNotCovered = helpScroll != null && helpScroll.viewport != null && barRect != null
                && vpMax.x <= barMin.x + 1f;
            var barVisible = barGo != null && barGo.activeSelf && bar != null
                && bar.size < 0.999f && bar.size > 0.01f;
            var topReset = helpScroll != null && helpScroll.verticalNormalizedPosition > 0.99f
                && bar != null && Mathf.Abs(bar.value - 1f) < 0.02f;
            var beforeScrollY = helpContent != null ? helpContent.anchoredPosition.y : 0f;
            if (bar != null) bar.value = 0.5f;
            Canvas.ForceUpdateCanvases();
            var dragMoved = helpContent != null
                && Mathf.Abs(helpContent.anchoredPosition.y - beforeScrollY) > 1f;
            var dragValue = bar != null ? bar.value : -1f;
            panel.CloseHelp();
            var reopened = panel.ClickHelpButtonForTest(false);
            Canvas.ForceUpdateCanvases();
            var reopenTop = reopened && helpScroll != null && helpScroll.verticalNormalizedPosition > 0.99f
                && bar != null && Mathf.Abs(bar.value - 1f) < 0.02f;
            var xClicked = panel.ClickHelpCloseButtonForTest();
            var xCloseOk = xClicked && !panel.IsHelpOpen && panel.IsOpen == settingsWasOpen;
            Check(report, "release.helpScrollbar",
                openAgain && barBound && barInside && textNotCovered && barVisible && topReset
                && dragMoved && reopenTop && xCloseOk,
                "bound=" + barBound + " width=" + barWidth.ToString("F0") + " inside=" + barInside
                + " noCover=" + textNotCovered + " visible=" + barVisible + " size="
                + (bar != null ? bar.size.ToString("F2") : "?") + " top=" + topReset
                + " drag=" + dragMoved + " value=" + dragValue.ToString("F2")
                + " reopenTop=" + reopenTop + " xClose=" + xCloseOk
                + " barActive=" + (barGo != null && barGo.activeSelf)
                + " autoHide=" + (helpScroll != null ? helpScroll.verticalScrollbarVisibility.ToString() : "?"));
            var helpRowsOk = HelpLayoutValid(panel, out var helpRowsDetail);
            Check(report, "release.helpLayout", helpRowsOk, helpRowsDetail);
            // 设置面板 90% 不透明度：Resources JSON/默认值与运行时背景一致；蓝玻璃边框/高光/阴影保持
            var layoutLoaded = SettingsLayout.Load();
            var layoutDefault = new SettingsLayout();
            var backgroundGo = panel.PanelRootForTest != null ? panel.PanelRootForTest.Find("Background") : null;
            var backgroundImage = backgroundGo != null ? backgroundGo.GetComponent<Image>() : null;
            var borderGo = panel.PanelRootForTest != null ? panel.PanelRootForTest.Find("Border") : null;
            var borderImage = borderGo != null ? borderGo.GetComponent<Image>() : null;
            var sheenGo = panel.PanelRootForTest != null ? panel.PanelRootForTest.Find("GlassSheen") : null;
            var sheenImage = sheenGo != null ? sheenGo.GetComponent<Image>() : null;
            var shadowGo = panel.PanelRootForTest != null ? panel.PanelRootForTest.Find("Shadow") : null;
            var shadowImage = shadowGo != null ? shadowGo.GetComponent<Image>() : null;
            var alphaOk = layoutLoaded != null && Mathf.Abs(layoutLoaded.panelAlpha - 0.90f) < 0.001f
                && Mathf.Abs(layoutDefault.panelAlpha - 0.90f) < 0.001f
                && backgroundImage != null && Mathf.Abs(backgroundImage.color.a - 0.90f) < 0.001f
                && Mathf.Abs(backgroundImage.color.a - layoutLoaded.panelAlpha) < 0.001f;
            var glassOk = borderImage != null && sheenImage != null && shadowImage != null
                && borderImage.color.a > 0f && Mathf.Abs(borderImage.color.a - layoutLoaded.glassBorderAlpha) < 0.002f
                && sheenImage.color.a > 0f && Mathf.Abs(sheenImage.color.a - layoutLoaded.glassHighlightAlpha) < 0.002f
                && shadowImage.color.a > 0f && Mathf.Abs(shadowImage.color.a - layoutLoaded.panelShadowAlpha) < 0.002f
                && borderImage.color.b > borderImage.color.r;
            Check(report, "release.panelAlpha",
                alphaOk && glassOk,
                "loaded=" + (layoutLoaded != null ? layoutLoaded.panelAlpha.ToString("F2") : "null")
                + " default=" + layoutDefault.panelAlpha.ToString("F2")
                + " bg=" + (backgroundImage != null ? backgroundImage.color.a.ToString("F2") : "null")
                + " border=" + (borderImage != null ? borderImage.color.a.ToString("F2") : "null")
                + " sheen=" + (sheenImage != null ? sheenImage.color.a.ToString("F2") : "null")
                + " shadow=" + (shadowImage != null ? shadowImage.color.a.ToString("F2") : "null")
                + " glass=" + (layoutLoaded != null ? layoutLoaded.glassStyle.ToString() : "?"));
            // P2-2：运行时替换文本前先禁用/移出旧节点，旧“正在加载/旧说明”不得同帧残留
            panel.ClickHelpButtonForTest(false);
            Canvas.ForceUpdateCanvases();
            var oldHelpChildren = new List<GameObject>();
            if (helpContent != null)
            {
                for (var i = 0; i < helpContent.childCount; i++)
                {
                    oldHelpChildren.Add(helpContent.GetChild(i).gameObject);
                }
            }
            if (helpScroll != null) helpScroll.verticalNormalizedPosition = 0.35f;
            if (bar != null) bar.value = 0.35f;
            var replacement = new StringBuilder();
            replacement.Append("【1. 替换测试】\n");
            for (var i = 1; i <= 80; i++)
            {
                replacement.Append("·\u00A0替换后新文本 line-").Append(i.ToString("00")).Append('\n');
            }
            int oldHelpCount;
            bool oldHelpInactive;
            panel.ApplyHelpGuideForTest(replacement.ToString(), out oldHelpCount, out oldHelpInactive);
            Canvas.ForceUpdateCanvases();
            if (helpContent != null) LayoutRebuilder.ForceRebuildLayoutImmediate(helpContent);
            Canvas.ForceUpdateCanvases();
            var replacedText = GetHelpText(panel);
            var oldGone = oldHelpChildren.All(c => c == null || !c.activeInHierarchy);
            var oldNotInLayout = !replacedText.Contains("参考与致谢")
                && !replacedText.Contains("正在加载使用说明");
            var newComplete = replacedText.Contains("替换测试")
                && replacedText.Contains("替换后新文本 line-01")
                && replacedText.Contains("替换后新文本 line-80");
            var replaceTop = helpScroll != null && helpScroll.verticalNormalizedPosition > 0.99f
                && bar != null && Mathf.Abs(bar.value - 1f) < 0.02f;
            var replaceScrollable = helpContent != null && helpScroll != null
                && helpScroll.viewport != null
                && helpContent.rect.height > helpScroll.viewport.rect.height + 10f;
            Check(report, "release.helpReplaceNoStaleFrame",
                oldHelpCount > 0 && oldHelpInactive && oldGone && oldNotInLayout
                && newComplete && replaceTop && replaceScrollable,
                "old=" + oldHelpCount + " inactive=" + oldHelpInactive + " gone=" + oldGone
                + " oldGoneText=" + oldNotInLayout + " newComplete=" + newComplete
                + " top=" + replaceTop + " scrollable=" + replaceScrollable
                + " barValue=" + (bar != null ? bar.value.ToString("F2") : "?"));
            panel.CloseHelp();
            Check(report, "release.emptyAfterHelp", panel.IsEmptyStateVisible,
                "visible=" + panel.IsEmptyStateVisible);

            // 设置面板内空模型门控
            var choiceClick = panel.ClickEmptyButtonForTest("导入皮套");
            var choiceVisible = panel.IsImportChoiceVisibleForTest;
            var choiceText = panel.ImportChoiceTextForTest;
            var choiceOk = choiceClick && choiceVisible
                && choiceText.Contains("zip / rar / 7z") && choiceText.Contains("文件夹")
                && choiceText.Contains("选择压缩包") && choiceText.Contains("选择文件夹")
                && panel.ClickImportChoiceForTest("取消")
                && !panel.IsImportChoiceVisibleForTest;
            Check(report, "release.importChoiceThreeWays", choiceOk,
                "click=" + choiceClick + " visible=" + choiceVisible
                + " text=[" + choiceText + "]");

            panel.Open();
            panel.SelectGroup("互动");
            var interactionRows = ActiveGroupRows(panel, "互动");
            var interactionGateOk = interactionRows.Any(t => t.Contains("请先导入皮套"))
                && !interactionRows.Any(t => t.Contains("戳一戳") || t == "剧情");
            Check(report, "gating.interaction", interactionGateOk,
                "rows=[" + string.Join(";", interactionRows) + "]");

            panel.SelectGroup("表情控制");
            var exprRows = ActiveGroupRows(panel, "表情控制");
            var exprGateOk = exprRows.Any(t => t.Contains("请先导入皮套"))
                && !exprRows.Any(t => t.Contains("笑容"));
            Check(report, "gating.expression", exprGateOk,
                "rows=[" + string.Join(";", exprRows) + "]");

            panel.SelectGroup("动作控制");
            var actionRows = ActiveGroupRows(panel, "动作控制");
            var actionGateOk = actionRows.Any(t => t.Contains("请先导入皮套"))
                && !actionRows.Any(t => t.Contains("当前皮套无动作"));
            Check(report, "gating.action", actionGateOk,
                "rows=[" + string.Join(";", actionRows) + "]");

            panel.SelectGroup("待机动作");
            var idleRows = ActiveGroupRows(panel, "待机动作");
            var idleGateOk = idleRows.Any(t => t.Contains("请先导入皮套"));
            Check(report, "gating.idle", idleGateOk,
                "rows=[" + string.Join(";", idleRows) + "]");

            panel.SelectGroup("显示");
            var framingRow = FindRowByLabel(panel, "显示", "取景");
            var bustRow = FindRowByLabel(panel, "显示", "半身范围");
            var zoomRow = FindRowByLabel(panel, "显示", "人物大小");
            var fpsRow = FindRowByLabel(panel, "显示", "帧率");
            var qualityRow = FindRowByLabel(panel, "显示", "画质");
            var resetPosRow = FindRowByLabel(panel, "显示", "重置位置");
            var hintRow = FindRowByLabel(panel, "显示", "手势提示");
            var hintText = hintRow != null
                ? string.Join("/", hintRow.GetComponentsInChildren<Text>(true)
                    .Where(t => t != null && !string.IsNullOrEmpty(t.text)).Select(t => t.text))
                : string.Empty;
            var displayOk = IsRowDisabled(framingRow) && IsRowDisabled(bustRow) && IsRowDisabled(zoomRow)
                && IsRowEnabled(fpsRow) && IsRowEnabled(qualityRow)
                && resetPosRow != null && IsRowDisabled(resetPosRow)
                && hintText.Contains("双指捏合缩放") && hintText.Contains("双指拖动移动");
            Check(report, "gating.display", displayOk,
                "framing=" + DescribeRow(framingRow) + " bust=" + DescribeRow(bustRow)
                + " zoom=" + DescribeRow(zoomRow) + " fps=" + DescribeRow(fpsRow)
                + " quality=" + DescribeRow(qualityRow)
                + " reset=" + DescribeRow(resetPosRow) + " hint=[" + hintText + "]");

            // 无外部模型（内置/空态）切换画质：立即应用，不显示遮罩、不延迟、不重载
            var builtinOldQuality = SettingsStore.Current.quality;
            var builtinNewQuality = builtinOldQuality == 2 ? 1 : 2;
            var builtinReloadBefore = panel.QualityReloadCountForTest;
            var builtinQualityEnum = panel.QualitySwitchForTest(builtinNewQuality, false);
            var builtinYielded = builtinQualityEnum.MoveNext();
            var builtinQualityOk = !builtinYielded && panel.IsOpen
                && !panel.IsSwitchingForTest && !panel.SwitchOverlayVisibleForTest
                && SettingsStore.Current.quality == builtinNewQuality
                && panel.QualityReloadCountForTest == builtinReloadBefore;
            panel.QualitySwitchForTest(builtinOldQuality, false);
            builtinQualityOk = builtinQualityOk && SettingsStore.Current.quality == builtinOldQuality;
            Check(report, "release.qualityBuiltinNoOverlay", builtinQualityOk,
                "yielded=" + builtinYielded + " overlay=" + panel.SwitchOverlayVisibleForTest
                + " switching=" + panel.IsSwitchingForTest + " quality=" + SettingsStore.Current.quality
                + " reloadCount=" + panel.QualityReloadCountForTest);

            panel.Close();
            var closedShowsEmpty = panel.IsEmptyStateVisible;
            Check(report, "release.emptyAfterPanelClose", closedShowsEmpty,
                "visible=" + closedShowsEmpty);

            // 导入 zip -> 空态自动打开皮套列表，不自动 active
            var package = ResolvePackage();
            var zipPath = Path.Combine(workDir, "p3b-import.zip");
            CreateZip(package, zipPath);
            InvokePrivate(panel, "OnZipPicked", zipPath);
            var modelListOpen = false;
            var waited = 0;
            while (waited < 60000 && !modelListOpen)
            {
                InvokePrivate(panel, "PollImport");
                var library = GetField(panel, "_modelLibrary") as ModelLibrary;
                if (library != null && library.Entries.Count > 0 && panel.ModelListOpenForTest)
                {
                    modelListOpen = true;
                    break;
                }

                Thread.Sleep(20);
                waited += 20;
            }

            var lib = GetField(panel, "_modelLibrary") as ModelLibrary;
            var entry = lib != null ? lib.Entries.FirstOrDefault() : null;
            importedId = entry != null ? entry.Id : string.Empty;
            var importOk = modelListOpen && lib != null && lib.ActiveId == string.Empty
                && host.CurrentModel == null && !string.IsNullOrEmpty(importedId)
                && panel.ModelRowCountForTest >= 1;
            Check(report, "release.importList", importOk,
                "listOpen=" + panel.ModelListOpenForTest + " rows=" + panel.ModelRowCountForTest
                + " active=[" + (lib != null ? lib.ActiveId : "null") + "]"
                + " id=" + importedId + " waitedMs=" + waited
                + " currentNull=" + (host.CurrentModel == null));

            RunModelListScrollbarCases(report, panel, importedId);
            RunThumbnailCacheCases(report, panel, workDir);

            // 点列表行选 active -> 加载外部模型，空态隐藏
            var clickOk = !string.IsNullOrEmpty(importedId) && panel.ClickModelRowForTest(importedId);
            var selectOk = clickOk && host.CurrentModel != null && host.IsExternalLoaded
                && host.CurrentId == importedId && !panel.IsEmptyStateVisible;
            Check(report, "release.selectActive", selectOk,
                "clicked=" + clickOk + " current=" + (host.CurrentModel != null)
                + " id=" + host.CurrentId + " emptyVisible=" + panel.IsEmptyStateVisible
                + " lastError=[" + host.LastError + "]");

            var switchEnum = panel.ManualSwitchForTest(importedId, false);
            var switchYield = switchEnum.MoveNext();
            var overlayOk = switchYield && panel.IsSwitchingForTest
                && panel.SwitchOverlayVisibleForTest
                && panel.SwitchOverlayTextForTest == "正在切换中......";
            var ignoredEnum = panel.ManualSwitchForTest(importedId, false);
            var ignoredOk = panel.IsSwitchingForTest && !ignoredEnum.MoveNext();
            var heldFrame = switchEnum.MoveNext();
            var switchFinished = !switchEnum.MoveNext();
            var switchOk = overlayOk && ignoredOk && heldFrame && switchFinished
                && !panel.IsSwitchingForTest && !panel.SwitchOverlayVisibleForTest
                && host.CurrentId == importedId;
            Check(report, "release.switchOverlayAndLock", switchOk,
                "overlay=" + overlayOk + " text=[" + panel.SwitchOverlayTextForTest + "]"
                + " ignored=" + ignoredOk + " finished=" + switchFinished
                + " switching=" + panel.IsSwitchingForTest + " id=" + host.CurrentId);

            var failEnum = panel.ManualSwitchForTest(importedId, true);
            var failYield = failEnum.MoveNext();
            var failOverlay = failYield && panel.SwitchOverlayVisibleForTest
                && panel.IsSwitchingForTest;
            var failHeldFrame = failEnum.MoveNext();
            var failFinished = !failEnum.MoveNext();
            var failCardOk = failOverlay && failHeldFrame && failFinished
                && !panel.IsSwitchingForTest && !panel.SwitchOverlayVisibleForTest
                && panel.SwitchErrorCardVisibleForTest
                && panel.SwitchErrorCardTextForTest.Contains("切换失败")
                && host.CurrentId == importedId;
            panel.CloseSwitchErrorForTest();
            Check(report, "release.switchFailureCardRestore", failCardOk,
                "overlay=" + failOverlay + " finished=" + failFinished
                + " card=[" + panel.SwitchErrorCardTextForTest + "]"
                + " current=" + host.CurrentId + " cardVisible=" + panel.SwitchErrorCardVisibleForTest);

            RunQualitySwitchCases(report, panel, host, importedId);

            // 删除 active -> 回空态；失败给原因
            var deleteClick = panel.ClickModelDeleteForTest(importedId);
            var confirmClick = panel.ConfirmModelDeleteForTest();
            panel.Close();
            var deleteOk = deleteClick && confirmClick
                && host.CurrentModel == null && host.IsEmptyState
                && panel.IsEmptyStateVisible
                && string.IsNullOrEmpty(host.LastError);
            var pifuAfter = panel.PifuSummary;
            deleteOk = deleteOk && pifuAfter.Contains("当前运行：无模型");
            Check(report, "release.deleteActive", deleteOk,
                "deleteClicked=" + deleteClick + " confirm=" + confirmClick
                + " currentNull=" + (host.CurrentModel == null)
                + " emptyVisible=" + panel.IsEmptyStateVisible
                + " pifu=[" + pifuAfter + "] lastError=[" + host.LastError + "]");

            // 失败/原因：空态显示 host.LastError
            var missingDir = Path.Combine(workDir, "missing-dir");
            var loadFail = host.LoadForTest(missingDir, Path.Combine(missingDir, "x.model3.json"),
                "p3b-bad", "P3B_Bad");
            var reasonText = panel.EmptyStateText;
            var failureOk = !loadFail && host.CurrentModel == null && panel.IsEmptyStateVisible
                && !string.IsNullOrEmpty(host.LastError)
                && reasonText.Contains("原因：") && reasonText.Contains(host.LastError);
            Check(report, "release.failureReason", failureOk,
                "load=" + loadFail + " emptyVisible=" + panel.IsEmptyStateVisible
                + " reasonHasError=" + reasonText.Contains("原因："));

            // 设置关闭时模型结构变化立即重建（场景加载隐藏期完成），打开时不再同步重建吞掉下一击
            panel.Close();
            panel.Close();
            var rebuildBefore = panel.RebuildCountForTest;
            var builtCountField = typeof(SettingsPanel).GetField("_builtExpressionCount",
                BindingFlags.Instance | BindingFlags.NonPublic);
            var oldBuiltCount = builtCountField != null ? builtCountField.GetValue(panel) : null;
            if (builtCountField != null) builtCountField.SetValue(panel, -1);
            InvokePrivate(panel, "OnModelChanged");
            var rebuiltWhileClosed = panel.RebuildCountForTest > rebuildBefore
                && !panel.ModelUiDirtyForTest && !panel.ModelUiRebuildPendingForTest && !panel.IsOpen;
            var rebuildAfterChange = panel.RebuildCountForTest;
            panel.Open();
            var noRebuildOnOpen = panel.RebuildCountForTest == rebuildAfterChange
                && !panel.ModelUiDirtyForTest && !panel.ModelUiRebuildPendingForTest;
            panel.Close();
            Check(report, "release.closedModelChangeProactive", rebuiltWhileClosed && noRebuildOnOpen,
                "rebuiltWhileClosed=" + rebuiltWhileClosed + " noRebuildOnOpen=" + noRebuildOnOpen
                + " dirty=" + panel.ModelUiDirtyForTest + " pending=" + panel.ModelUiRebuildPendingForTest
                + " rebuildBefore=" + rebuildBefore + " rebuildAfterChange=" + rebuildAfterChange
                + " rebuildNow=" + panel.RebuildCountForTest);
            if (builtCountField != null && oldBuiltCount != null)
            {
                // Open 已重建并写回新值；不需要恢复旧值
            }

            // 失败回滚到切换前的 active（使用独立临时库，避免影响真实模型）
            panel.Close();
            var switchRoot = Path.Combine(workDir, "switch-restore-models");
            if (Directory.Exists(switchRoot)) Directory.Delete(switchRoot, true);
            Directory.CreateDirectory(switchRoot);
            var switchFiles = new List<string>();
            var switchPng = Path.Combine(workDir, "switch-restore.png");
            WriteSolidPng(switchPng, 64, 64, new Color(0.4f, 0.6f, 0.9f, 1f));
            CreateThumbModel(switchRoot, "switch-a", "切换A", switchPng, switchFiles);
            CreateThumbModel(switchRoot, "switch-b", "切换B", switchPng, switchFiles);
            SettingsStore.Current.activeModelId = "switch-a";
            panel.ResetModelLibraryForTest();
            panel.UseModelRootForTest(switchRoot, SettingsStore.Current, () => { });
            panel.Open();
            panel.ClickPifuButton("皮套列表");
            var beforeLibrary = GetField(panel, "_modelLibrary") as ModelLibrary;
            var failSwitchEnum = panel.ManualSwitchForTest("switch-b", true);
            failSwitchEnum.MoveNext();
            failSwitchEnum.MoveNext();
            failSwitchEnum.MoveNext();
            var afterLibrary = GetField(panel, "_modelLibrary") as ModelLibrary;
            var previousRestored = beforeLibrary != null && afterLibrary != null
                && beforeLibrary.ActiveId == "switch-a"
                && afterLibrary.ActiveId == "switch-a"
                && panel.SwitchErrorCardVisibleForTest
                && panel.SwitchErrorCardTextForTest.Contains("切换失败");
            panel.CloseSwitchErrorForTest();
            panel.Close();
            Check(report, "release.switchFailureRestoresPreviousActive", previousRestored,
                "before=" + (beforeLibrary != null ? beforeLibrary.ActiveId : "null")
                + " after=" + (afterLibrary != null ? afterLibrary.ActiveId : "null")
                + " card=[" + panel.SwitchErrorCardTextForTest + "]");
            panel.ResetModelLibraryForTest();

            // 清理
            host.SwitchToBuiltIn();
        }


        private static void RunModelListScrollbarCases(Report report, SettingsPanel panel, string importedId)
        {
            var modelsRoot = Path.Combine(Application.persistentDataPath, "models");
            var scroll = panel.ModelListScrollForTest;
            var panelScroll = GetField(panel, "_panelScroll") as ScrollRect;
            var bar = panel.ModelListScrollbarForTest;
            var barObject = panel.ModelListScrollbarObjectForTest;
            var initialOk = scroll != null && bar != null && barObject != null
                && barObject == scroll.verticalScrollbar.gameObject
                && scroll.verticalScrollbarVisibility == ScrollRect.ScrollbarVisibility.AutoHide
                && panel.ModelRowCountForTest == 1
                && !barObject.activeSelf
                && panel.PopupScrollbarObjectForTest != null && !panel.PopupScrollbarObjectForTest.activeSelf
                && panel.PanelScrollbarObjectForTest != null && !panel.PanelScrollbarObjectForTest.activeSelf
                && panelScroll != null && !panelScroll.enabled
                && !panel.PopupScrollVisibleForTest;
            Check(report, "release.modelListScrollbarBound", initialOk,
                "scroll=" + (scroll != null) + " bar=" + (bar != null)
                + " sameObject=" + (barObject != null && scroll != null
                    && barObject == scroll.verticalScrollbar.gameObject)
                + " visibility=" + (scroll != null ? scroll.verticalScrollbarVisibility.ToString() : "?")
                + " rows=" + panel.ModelRowCountForTest
                + " barActive=" + (barObject != null && barObject.activeSelf)
                + " popupBar=" + (panel.PopupScrollbarObjectForTest != null
                    && panel.PopupScrollbarObjectForTest.activeSelf)
                + " panelBar=" + (panel.PanelScrollbarObjectForTest != null
                    && panel.PanelScrollbarObjectForTest.activeSelf)
                + " popupScroll=" + panel.PopupScrollVisibleForTest);

            var created = new List<string>();
            try
            {
                for (var i = 0; i < 9; i++)
                {
                    var id = "scroll-test-" + i.ToString("00");
                    var dir = Path.Combine(modelsRoot, id);
                    if (Directory.Exists(dir)) Directory.Delete(dir, true);
                    Directory.CreateDirectory(dir);
                    File.WriteAllText(Path.Combine(dir, "model3.json"),
                        "{\"Version\":3,\"FileReferences\":{\"Moc\":\"model.moc3\",\"Textures\":[]}}",
                        new UTF8Encoding(false));
                    ModelPackageMeta.Write(dir, new PackageMeta
                    {
                        id = id,
                        displayName = i < 2 ? "重名包" : "滚动测试 " + i.ToString("00"),
                        model3 = "model3.json",
                        importedAt = "2026-12-23T12:00:00"
                    });
                    created.Add(dir);
                }
                panel.RefreshModelLibraryNowForTest();

                panel.ClosePopup();
                panel.ClickPifuButton("皮套列表");
                Canvas.ForceUpdateCanvases();
                scroll = panel.ModelListScrollForTest;
                bar = panel.ModelListScrollbarForTest;
                barObject = panel.ModelListScrollbarObjectForTest;
                var rows = GetField(panel, "_modelListRows") as IList;
                var many = rows != null && rows.Count >= 10 && barObject != null
                    && barObject.activeSelf && bar.size < 0.999f && bar.size > 0.01f
                    && scroll != null && scroll.verticalNormalizedPosition > 0.99f
                    && panel.PopupScrollbarObjectForTest != null
                    && !panel.PopupScrollbarObjectForTest.activeSelf
                    && panel.PanelScrollbarObjectForTest != null
                    && !panel.PanelScrollbarObjectForTest.activeSelf
                    && panelScroll != null && !panelScroll.enabled
                    && !panel.PopupScrollVisibleForTest;
                var root = GetField(panel, "_modelListRoot") as RectTransform;
                var lastRow = rows != null && rows.Count > 0 ? rows[rows.Count - 1] : null;
                var lastDelete = lastRow != null ? GetField(lastRow, "Delete") as Button : null;
                var noOverlap = true;
                var overlapDetail = "no-row";
                if (root != null && barObject != null && lastDelete != null)
                {
                    var barRect = barObject.transform as RectTransform;
                    var deleteRect = lastDelete.transform as RectTransform;
                    if (barRect != null && deleteRect != null)
                    {
                        var bb = RectTransformUtility.CalculateRelativeRectTransformBounds(root, barRect);
                        var db = RectTransformUtility.CalculateRelativeRectTransformBounds(root, deleteRect);
                        noOverlap = db.max.x <= bb.min.x + 0.5f;
                        overlapDetail = "delete.maxX=" + db.max.x.ToString("F1")
                            + " bar.minX=" + bb.min.x.ToString("F1");
                    }
                }
                var duplicateLabels = new List<string>();
                if (rows != null)
                {
                    foreach (var row in rows)
                    {
                        var nameText = row != null ? GetField(row, "Name") as Text : null;
                        if (nameText != null && nameText.text.StartsWith("重名包", StringComparison.Ordinal))
                        {
                            duplicateLabels.Add(nameText.text);
                        }
                    }
                }
                var duplicateOk = duplicateLabels.Count == 2
                    && duplicateLabels[0] != duplicateLabels[1]
                    && duplicateLabels[0].Contains("#") && duplicateLabels[1].Contains("#");
                Check(report, "release.modelListDuplicateNameSuffix", duplicateOk,
                    "labels=[" + string.Join(",", duplicateLabels.ToArray()) + "]");
                Check(report, "release.modelListScrollbarManyRows", many && noOverlap,
                    "rows=" + (rows != null ? rows.Count : -1)
                    + " barActive=" + (barObject != null && barObject.activeSelf)
                    + " size=" + (bar != null ? bar.size.ToString("F3") : "?")
                    + " top=" + (scroll != null ? scroll.verticalNormalizedPosition.ToString("F3") : "?")
                    + " popupBar=" + (panel.PopupScrollbarObjectForTest != null
                        && panel.PopupScrollbarObjectForTest.activeSelf)
                    + " panelBar=" + (panel.PanelScrollbarObjectForTest != null
                        && panel.PanelScrollbarObjectForTest.activeSelf)
                    + " overlap=" + overlapDetail);

                var bottomOk = false;
                var bottomDetail = "no-scroll";
                if (scroll != null && rows != null && rows.Count > 0)
                {
                    if (bar != null) bar.value = 0f;
                    Canvas.ForceUpdateCanvases();
                    var lastRowItem = rows[rows.Count - 1];
                    var bg = lastRowItem != null ? GetField(lastRowItem, "Background") as UnityEngine.UI.Image : null;
                    var viewport = panel.ModelListContentViewportForTest;
                    var lastBounds = bg != null && viewport != null
                        ? RectTransformUtility.CalculateRelativeRectTransformBounds(viewport, bg.rectTransform)
                        : default(Bounds);
                    var viewRect = viewport != null ? viewport.rect : default(Rect);
                    var visible = bg != null && viewport != null
                        && lastBounds.min.y >= viewRect.yMin - 1f
                        && lastBounds.max.y <= viewRect.yMax + 1f;
                    bottomOk = visible && scroll.verticalNormalizedPosition < 0.02f
                        && bar != null && bar.value < 0.02f && bar.size < 0.999f;
                    bottomDetail = "pos=" + scroll.verticalNormalizedPosition.ToString("F3")
                        + " barValue=" + (bar != null ? bar.value.ToString("F3") : "?")
                        + " barSize=" + (bar != null ? bar.size.ToString("F3") : "?")
                        + " visible=" + visible
                        + " lastMinY=" + lastBounds.min.y.ToString("F1")
                        + " lastMaxY=" + lastBounds.max.y.ToString("F1")
                        + " viewMinY=" + viewRect.yMin.ToString("F1")
                        + " viewMaxY=" + viewRect.yMax.ToString("F1");
                }
                Check(report, "release.modelListScrollbarBottom", bottomOk, bottomDetail);

                // 关闭列表恢复外层/弹层滑杆；重新打开列表再次隐藏；普通设置弹层恢复。
                panel.ClosePopup();
                var closeRestored = panel.PopupScrollbarObjectForTest != null
                    && panel.PopupScrollbarObjectForTest.activeSelf
                    && panel.PanelScrollbarObjectForTest != null
                    && panel.PanelScrollbarObjectForTest.activeSelf
                    && panel.ModelListScrollbarObjectForTest != null
                    && !panel.ModelListScrollbarObjectForTest.activeSelf
                    && panelScroll != null && panelScroll.enabled
                    && panel.PopupScrollVisibleForTest;
                panel.ClickPifuButton("皮套列表");
                var reopenHidden = panel.ModelListScrollbarObjectForTest != null
                    && panel.ModelListScrollbarObjectForTest.activeSelf
                    && panel.PopupScrollbarObjectForTest != null
                    && !panel.PopupScrollbarObjectForTest.activeSelf
                    && panel.PanelScrollbarObjectForTest != null
                    && !panel.PanelScrollbarObjectForTest.activeSelf
                    && panelScroll != null && !panelScroll.enabled
                    && !panel.PopupScrollVisibleForTest;
                panel.ClosePopup();
                panel.Open();
                panel.SelectGroup("互动");
                var normalPopupRestored = panel.PopupScrollbarObjectForTest != null
                    && panel.PopupScrollbarObjectForTest.activeSelf
                    && panel.PanelScrollbarObjectForTest != null
                    && panel.PanelScrollbarObjectForTest.activeSelf
                    && panel.ModelListScrollbarObjectForTest != null
                    && !panel.ModelListScrollbarObjectForTest.activeSelf
                    && panelScroll != null && panelScroll.enabled
                    && panel.PopupScrollVisibleForTest;
                panel.ClosePopup();
                Check(report, "release.modelListScrollbarRestore",
                    closeRestored && reopenHidden && normalPopupRestored,
                    "closeRestored=" + closeRestored + " reopenHidden=" + reopenHidden
                    + " normalPopup=" + normalPopupRestored);
            }
            finally
            {
                foreach (var dir in created)
                {
                    try
                    {
                        if (Directory.Exists(dir)) Directory.Delete(dir, true);
                    }
                    catch (Exception)
                    {
                        // 清理失败不影响测试结论
                    }
                }
            }

            panel.RefreshModelLibraryNowForTest();
            panel.Open();
            panel.ClickPifuButton("皮套列表");
            var afterCleanup = panel.ModelRowCountForTest == 1
                && panel.ModelListScrollbarObjectForTest != null
                && !panel.ModelListScrollbarObjectForTest.activeSelf;
            Check(report, "release.modelListScrollbarFewAutoHide", afterCleanup,
                "rows=" + panel.ModelRowCountForTest
                + " barActive=" + (panel.ModelListScrollbarObjectForTest != null
                    && panel.ModelListScrollbarObjectForTest.activeSelf));
        }

        private static void RunQualitySwitchCases(Report report, SettingsPanel panel,
            ModelHost host, string importedId)
        {
            var initialQuality = SettingsStore.Current.quality;
            var targetQuality = initialQuality == 2 ? 1 : 2;
            var reloadBefore = panel.QualityReloadCountForTest;
            var qualityEnum = panel.QualitySwitchForTest(targetQuality, false);
            var overlayYield = qualityEnum.MoveNext();
            var overlayOk = overlayYield && panel.IsSwitchingForTest
                && panel.SwitchOverlayVisibleForTest
                && panel.SwitchOverlayTextForTest == "正在切换中......";
            var duplicateEnum = panel.QualitySwitchForTest(initialQuality, false);
            var duplicateIgnored = panel.IsSwitchingForTest && !duplicateEnum.MoveNext();
            var modelSwitchEnum = panel.ManualSwitchForTest(importedId, false);
            var modelSwitchIgnored = panel.IsSwitchingForTest && !modelSwitchEnum.MoveNext();
            var heldFrame = qualityEnum.MoveNext();
            var finished = !qualityEnum.MoveNext();
            var successOk = overlayOk && duplicateIgnored && modelSwitchIgnored
                && heldFrame && finished && !panel.IsSwitchingForTest
                && !panel.SwitchOverlayVisibleForTest
                && SettingsStore.Current.quality == targetQuality
                && panel.QualityReloadCountForTest == reloadBefore + 1
                && host.CurrentId == importedId && host.IsExternalLoaded
                && panel.IsOpen;
            Check(report, "release.qualityOverlaySingleReload", successOk,
                "overlay=" + overlayOk + " text=[" + panel.SwitchOverlayTextForTest + "]"
                + " duplicateIgnored=" + duplicateIgnored + " modelIgnored=" + modelSwitchIgnored
                + " held=" + heldFrame + " finished=" + finished
                + " quality=" + SettingsStore.Current.quality
                + " reloads=" + (panel.QualityReloadCountForTest - reloadBefore)
                + " current=" + host.CurrentId + " open=" + panel.IsOpen);

            // 失败：恢复旧画质 + 旧模型 + 错误卡
            var failReloadBefore = panel.QualityReloadCountForTest;
            var failEnum = panel.QualitySwitchForTest(initialQuality, true);
            var failOverlay = failEnum.MoveNext() && panel.SwitchOverlayVisibleForTest
                && panel.SwitchOverlayTextForTest == "正在切换中......";
            var failHeld = failEnum.MoveNext();
            var failFinished = !failEnum.MoveNext();
            var failOk = failOverlay && failHeld && failFinished
                && !panel.IsSwitchingForTest && !panel.SwitchOverlayVisibleForTest
                && SettingsStore.Current.quality == targetQuality
                && panel.QualityReloadCountForTest == failReloadBefore
                && panel.SwitchErrorCardVisibleForTest
                && panel.SwitchErrorCardTextForTest.Contains("画质切换失败")
                && host.CurrentId == importedId && host.IsExternalLoaded;
            panel.CloseSwitchErrorForTest();
            Check(report, "release.qualityFailureRestoresQuality", failOk,
                "overlay=" + failOverlay + " held=" + failHeld + " finished=" + failFinished
                + " quality=" + SettingsStore.Current.quality
                + " card=[" + panel.SwitchErrorCardTextForTest + "]"
                + " reloads=" + (panel.QualityReloadCountForTest - failReloadBefore)
                + " current=" + host.CurrentId + " cardVisible=" + panel.SwitchErrorCardVisibleForTest);

            // 失败后可再次操作并恢复原画质
            var recoverReloadBefore = panel.QualityReloadCountForTest;
            var recoverEnum = panel.QualitySwitchForTest(initialQuality, false);
            var recoverYield = recoverEnum.MoveNext();
            var recoverHeld = recoverEnum.MoveNext();
            var recoverFinished = !recoverEnum.MoveNext();
            var recoverOk = recoverYield && recoverHeld && recoverFinished
                && !panel.IsSwitchingForTest && !panel.SwitchOverlayVisibleForTest
                && SettingsStore.Current.quality == initialQuality
                && panel.QualityReloadCountForTest == recoverReloadBefore + 1
                && host.CurrentId == importedId && host.IsExternalLoaded;
            Check(report, "release.qualityRecoverAfterFailure", recoverOk,
                "yield=" + recoverYield + " held=" + recoverHeld + " finished=" + recoverFinished
                + " quality=" + SettingsStore.Current.quality
                + " reloads=" + (panel.QualityReloadCountForTest - recoverReloadBefore)
                + " current=" + host.CurrentId);
        }

        private static void RunThumbnailCacheCases(Report report, SettingsPanel panel, string workDir)
        {
            var modelsRoot = Path.Combine(Application.persistentDataPath, "models");
            var created = new List<string>();
            try
            {
                var smallPng = Path.Combine(workDir, "thumb-small.png");
                var largePng = Path.Combine(workDir, "thumb-large.png");
                WriteSolidPng(smallPng, 256, 256, new Color(0.35f, 0.65f, 0.95f, 1f));
                WriteSolidPng(largePng, 1024, 1024, new Color(0.95f, 0.45f, 0.35f, 1f));
                CreateThumbModel(modelsRoot, "perf-thumb-a", "缩略图A", smallPng, created);
                CreateThumbModel(modelsRoot, "perf-thumb-b", "缩略图B", largePng, created);
                panel.RefreshModelLibraryNowForTest();
                panel.ClosePopup();
                panel.Open();
                panel.ClickPifuButton("皮套列表");
                var placeholderA = panel.ModelRowThumbnailPlaceholderForTest("perf-thumb-a");
                var placeholderB = panel.ModelRowThumbnailPlaceholderForTest("perf-thumb-b");
                var cacheRoot = panel.ThumbnailCacheRootForTest;
                var entryA = GetField(panel, "_modelLibrary") is ModelLibrary libA ? libA.Get("perf-thumb-a") : null;
                string keyA;
                string sourceA;
                string relA;
                string errA;
                ModelThumbnailCache.TryGetKey(entryA, out keyA, out sourceA, out relA, out errA);
                var cacheA = !string.IsNullOrEmpty(keyA)
                    ? Path.Combine(cacheRoot, ModelThumbnailCache.CacheFileName("perf-thumb-a", keyA))
                    : string.Empty;
                var noCacheBefore = placeholderA && placeholderB
                    && !string.IsNullOrEmpty(cacheA) && !File.Exists(cacheA);
                Check(report, "release.thumbnailPlaceholderFirst", noCacheBefore,
                    "placeholderA=" + placeholderA + " placeholderB=" + placeholderB
                    + " cacheBefore=" + (!string.IsNullOrEmpty(cacheA) && File.Exists(cacheA)));

                for (var i = 0; i < 40; i++) panel.PumpThumbnailForTest();
                int smallW = 0;
                int smallH = 0;
                var smallDims = File.Exists(cacheA)
                    && ModelThumbnailCache.TryReadImageDimensions(cacheA, out smallW, out smallH)
                    && smallW == 128 && smallH == 128;
                var loadedA = panel.ModelRowThumbnailLoadedForTest("perf-thumb-a");
                var largeStillPlaceholder = panel.ModelRowThumbnailPlaceholderForTest("perf-thumb-b");
                var entryB = GetField(panel, "_modelLibrary") is ModelLibrary libB ? libB.Get("perf-thumb-b") : null;
                string keyB;
                string sourceB;
                string relB;
                string errB;
                ModelThumbnailCache.TryGetKey(entryB, out keyB, out sourceB, out relB, out errB);
                var cacheB = !string.IsNullOrEmpty(keyB)
                    ? Path.Combine(cacheRoot, ModelThumbnailCache.CacheFileName("perf-thumb-b", keyB))
                    : string.Empty;
                var noLargeCache = string.IsNullOrEmpty(cacheB) || !File.Exists(cacheB);
                Check(report, "release.thumbnailSmallGeneratedNoBigDecode",
                    smallDims && loadedA && largeStillPlaceholder && noLargeCache,
                    "cacheA=" + File.Exists(cacheA) + " dims=" + smallW + "x" + smallH
                    + " loadedA=" + loadedA + " largePlaceholder=" + largeStillPlaceholder
                    + " largeCache=" + (!string.IsNullOrEmpty(cacheB) && File.Exists(cacheB)));

                // 源图变化 -> key 变化并重新生成缓存
                WriteSolidPng(smallPng, 192, 192, new Color(0.95f, 0.85f, 0.35f, 1f));
                File.Copy(smallPng, Path.Combine(modelsRoot, "perf-thumb-a", "thumb.png"), true);
                panel.RefreshModelLibraryNowForTest();
                var entryA2 = GetField(panel, "_modelLibrary") is ModelLibrary libA2 ? libA2.Get("perf-thumb-a") : null;
                string keyA2;
                string sourceA2;
                string relA2;
                string errA2;
                ModelThumbnailCache.TryGetKey(entryA2, out keyA2, out sourceA2, out relA2, out errA2);
                var cacheA2 = !string.IsNullOrEmpty(keyA2)
                    ? Path.Combine(cacheRoot, ModelThumbnailCache.CacheFileName("perf-thumb-a", keyA2))
                    : string.Empty;
                for (var i = 0; i < 12; i++) panel.PumpThumbnailForTest();
                var changedKeyOk = !string.IsNullOrEmpty(keyA2) && keyA2 != keyA
                    && !string.IsNullOrEmpty(cacheA2) && File.Exists(cacheA2)
                    && panel.ModelRowThumbnailLoadedForTest("perf-thumb-a")
                    && keyA2 == (panel.ModelRowThumbnailKeyForTest("perf-thumb-a") ?? string.Empty);
                Check(report, "release.thumbnailSourceChangedInvalidates", changedKeyOk,
                    "keyChanged=" + (keyA2 != keyA) + " cache2=" + File.Exists(cacheA2)
                    + " rowKeyMatch=" + (keyA2 == (panel.ModelRowThumbnailKeyForTest("perf-thumb-a") ?? string.Empty)));

                // 损坏缓存回退占位、删坏文件并重新生成
                File.WriteAllText(cacheA2, "not a png", new UTF8Encoding(false));
                panel.ResetModelLibraryForTest();
                panel.ClosePopup();
                panel.ClickPifuButton("皮套列表");
                var corruptPlaceholder = panel.ModelRowThumbnailPlaceholderForTest("perf-thumb-a");
                for (var i = 0; i < 40; i++) panel.PumpThumbnailForTest();
                int recoveredW = 0;
                int recoveredH = 0;
                var recovered = corruptPlaceholder && File.Exists(cacheA2)
                    && ModelThumbnailCache.TryReadImageDimensions(cacheA2, out recoveredW, out recoveredH)
                    && recoveredW == 128 && recoveredH == 128
                    && panel.ModelRowThumbnailLoadedForTest("perf-thumb-a");
                Check(report, "release.thumbnailCorruptFallback", recovered,
                    "placeholder=" + corruptPlaceholder + " exists=" + File.Exists(cacheA2)
                    + " dims=" + recoveredW + "x" + recoveredH
                    + " loaded=" + panel.ModelRowThumbnailLoadedForTest("perf-thumb-a"));

                // 删除模型清理缓存文件与内存项
                panel.ConfirmDeleteForTest("perf-thumb-a");
                var dirA = Path.Combine(modelsRoot, "perf-thumb-a");
                created.Remove(dirA);
                var deletedOk = !Directory.Exists(dirA)
                    && (!File.Exists(cacheA) && !File.Exists(cacheA2))
                    && !panel.ModelRowThumbnailLoadedForTest("perf-thumb-a");
                Check(report, "release.thumbnailDeleteInvalidates", deletedOk,
                    "dir=" + Directory.Exists(dirA) + " cache1=" + File.Exists(cacheA)
                    + " cache2=" + File.Exists(cacheA2));

                // 内存纹理缓存 LRU 上限（28 张缓存图，只保留 24 张并释放旧纹理）
                var lruPng = Path.Combine(workDir, "thumb-128.png");
                WriteSolidPng(lruPng, 128, 128, new Color(0.5f, 0.7f, 0.9f, 1f));
                var lruIds = new List<string>();
                var lruDirs = new List<string>();
                for (var i = 0; i < 28; i++)
                {
                    var id = "perf-lru-" + i.ToString("D2");
                    var dir = CreateThumbModel(modelsRoot, id, "内存LRU " + i.ToString("D2"), lruPng, lruDirs);
                    lruIds.Add(id);
                    var scanned = ModelLibrary.Scan(modelsRoot).FirstOrDefault(e => e != null && e.Id == id);
                    string lruKey;
                    string lruSource;
                    string lruRelative;
                    string lruError;
                    if (scanned != null
                        && ModelThumbnailCache.TryGetKey(scanned, out lruKey, out lruSource, out lruRelative, out lruError))
                    {
                        Directory.CreateDirectory(cacheRoot);
                        File.Copy(lruPng, Path.Combine(cacheRoot,
                            ModelThumbnailCache.CacheFileName(id, lruKey)), true);
                    }
                }
                panel.RefreshModelLibraryNowForTest();
                for (var i = 0; i < 64; i++) panel.PumpThumbnailForTest();
                var lruCacheOk = panel.ThumbnailTextureCacheCountForTest <= 24
                    && panel.ThumbnailLoadedRowCountForTest <= 24
                    && panel.ThumbnailLoadedRowCountForTest > 0;
                Check(report, "release.thumbnailTextureLru", lruCacheOk,
                    "cache=" + panel.ThumbnailTextureCacheCountForTest
                    + " loadedRows=" + panel.ThumbnailLoadedRowCountForTest);
                foreach (var id in lruIds)
                {
                    ModelThumbnailCache.InvalidateModel(cacheRoot, id);
                }
                foreach (var dir in lruDirs)
                {
                    try
                    {
                        if (Directory.Exists(dir)) Directory.Delete(dir, true);
                    }
                    catch (Exception)
                    {
                        // 清理失败不影响测试结论
                    }
                }
                panel.ResetModelLibraryForTest();
                panel.ClosePopup();
                panel.ClickPifuButton("皮套列表");

                // 文件缓存 LRU 上限
                var lruDir = Path.Combine(workDir, "thumb-lru");
                if (Directory.Exists(lruDir)) Directory.Delete(lruDir, true);
                Directory.CreateDirectory(lruDir);
                for (var i = 0; i < 70; i++)
                {
                    var path = Path.Combine(lruDir, "thumb-" + i.ToString("D2") + "-" + i.ToString("D2") + ".png");
                    File.WriteAllBytes(path, new byte[] { 1, 2, 3 });
                    File.SetLastWriteTimeUtc(path, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMinutes(i));
                }
                ModelThumbnailCache.Prune(lruDir, 10);
                var kept = Directory.GetFiles(lruDir, "thumb-*.png");
                var newestKept = Path.Combine(lruDir, "thumb-69-69.png");
                var oldestGone = !File.Exists(Path.Combine(lruDir, "thumb-00-00.png"));
                Check(report, "release.thumbnailFileLru", kept.Length == 10 && newestKept.Length > 0
                    && File.Exists(newestKept) && oldestGone,
                    "kept=" + kept.Length + " newest=" + File.Exists(newestKept) + " oldestGone=" + oldestGone);
            }
            finally
            {
                foreach (var dir in created)
                {
                    try
                    {
                        var id = Path.GetFileName(dir);
                        ModelThumbnailCache.InvalidateModel(panel.ThumbnailCacheRootForTest, id);
                        if (Directory.Exists(dir)) Directory.Delete(dir, true);
                    }
                    catch (Exception)
                    {
                        // 清理失败不影响测试结论
                    }
                }

                panel.RefreshModelLibraryNowForTest();
                panel.ClosePopup();
                panel.Open();
                panel.ClickPifuButton("皮套列表");
            }
        }

        private static void WriteSolidPng(string path, int width, int height, Color color)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            var pixels = new Color32[width * height];
            var c = (Color32)color;
            for (var i = 0; i < pixels.Length; i++) pixels[i] = c;
            texture.SetPixels32(pixels);
            texture.Apply();
            File.WriteAllBytes(path, texture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(texture);
        }

        private static string CreateThumbModel(string modelsRoot, string id, string displayName,
            string sourcePng, List<string> created)
        {
            var dir = Path.Combine(modelsRoot, id);
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "model3.json"),
                "{\"Version\":3,\"FileReferences\":{\"Moc\":\"model.moc3\",\"Textures\":[]}}",
                new UTF8Encoding(false));
            var thumbPath = Path.Combine(dir, "thumb.png");
            File.Copy(sourcePng, thumbPath, true);
            ModelPackageMeta.Write(dir, new PackageMeta
            {
                id = id,
                displayName = displayName,
                model3 = "model3.json",
                thumbnail = "thumb.png",
                importedAt = "2026-12-23T15:00:00",
                fileCount = 1,
                totalBytes = new FileInfo(thumbPath).Length
            });
            created.Add(dir);
            return dir;
        }

        private static void RunDev(Report report)
        {
            SettingsStore.Current.activeModelId = string.Empty;
            SettingsStore.Save();
            EditorSceneManager.OpenScene(MobileCi.PortraitScenePath, OpenSceneMode.Single);
            var host = UnityEngine.Object.FindObjectOfType<ModelHost>();
            var panel = UnityEngine.Object.FindObjectOfType<SettingsPanel>();
            if (host == null || panel == null)
            {
                Check(report, "dev.hostPanel", false, "host=" + (host != null) + " panel=" + (panel != null));
                return;
            }

            InvokePrivate(host, "Start");
            InvokePrivate(panel, "Awake");
            InvokePrivate(panel, "Start");
            var emptyHidden = !panel.IsEmptyStateVisible;
            var pifu = panel.PifuSummary;
            panel.Open();
            SettingsStore.Current.positionOffsetX = 0.25f;
            SettingsStore.Current.positionOffsetY = -0.2f;
            SettingsStore.Current.zoom = 1.5f;
            SettingsStore.Save();
            panel.SelectGroup("显示");
            var resetRow = FindRowByLabel(panel, "显示", "重置位置");
            var resetButton = resetRow != null
                ? resetRow.GetComponentInChildren<Button>(true) : null;
            var zoomRow = FindRowByLabel(panel, "显示", "人物大小");
            var zoomSlider = zoomRow != null ? zoomRow.GetComponentInChildren<Slider>(true) : null;
            var zoomSync = zoomSlider != null && Mathf.Abs(zoomSlider.value - 150f) < 0.01f;
            if (resetButton != null) resetButton.onClick.Invoke();
            var resetPersisted = SettingsStore.LoadFrom(SettingsStore.FilePath);
            var resetOk = resetButton != null
                && Mathf.Abs(SettingsStore.Current.positionOffsetX) < 0.0001f
                && Mathf.Abs(SettingsStore.Current.positionOffsetY) < 0.0001f
                && resetPersisted != null
                && Mathf.Abs(resetPersisted.positionOffsetX) < 0.0001f
                && Mathf.Abs(resetPersisted.positionOffsetY) < 0.0001f;
            Check(report, "dev.gestureResetAndZoomSync", zoomSync && resetOk,
                "sliderSync=" + zoomSync + " reset=" + resetOk
                + " slider=" + (zoomSlider != null ? zoomSlider.value.ToString("F1") : "?")
                + " x=" + SettingsStore.Current.positionOffsetX.ToString("F3"));
            panel.ClickPifuButton("皮套列表");
            var builtInRow = false;
            var rows = GetField(panel, "_modelListRows") as IEnumerable;
            if (rows != null)
            {
                foreach (var row in rows)
                {
                    var id = GetField(row, "Id") as string;
                    if (id == string.Empty)
                    {
                        builtInRow = true;
                        break;
                    }
                }
            }

            var devOk = emptyHidden && pifu.Contains("当前运行：内置模型")
                && panel.ModelListOpenForTest && builtInRow;
            Check(report, "dev.noEmptyState", devOk,
                "emptyVisible=" + panel.IsEmptyStateVisible + " pifu=[" + pifu + "]"
                + " listOpen=" + panel.ModelListOpenForTest + " builtInRow=" + builtInRow);

            // 内置模型运行中切换画质：立即生效，不显示遮罩、不延迟、不重载
            var devOldQuality = SettingsStore.Current.quality;
            var devNewQuality = devOldQuality == 2 ? 1 : 2;
            var devReloadBefore = panel.QualityReloadCountForTest;
            var devYielded = panel.QualitySwitchForTest(devNewQuality, false).MoveNext();
            var devQualityOk = !devYielded && !panel.IsSwitchingForTest
                && !panel.SwitchOverlayVisibleForTest
                && host.CurrentModel != null && !host.IsExternalLoaded
                && SettingsStore.Current.quality == devNewQuality
                && panel.QualityReloadCountForTest == devReloadBefore;
            panel.QualitySwitchForTest(devOldQuality, false);
            devQualityOk = devQualityOk && SettingsStore.Current.quality == devOldQuality;
            Check(report, "dev.qualityBuiltinNoOverlay", devQualityOk,
                "yielded=" + devYielded + " overlay=" + panel.SwitchOverlayVisibleForTest
                + " external=" + host.IsExternalLoaded
                + " quality=" + SettingsStore.Current.quality
                + " reloadCount=" + panel.QualityReloadCountForTest);
            panel.Close();
        }

        private static void RunStartupInvalidActive(Report report, string workDir)
        {
            SettingsStore.Current.activeModelId = "p4-startup-missing-" + DateTime.UtcNow.Ticks;
            SettingsStore.Save();
            EditorSceneManager.OpenScene(MobileCi.ReleasePortraitScenePath, OpenSceneMode.Single);
            var host = UnityEngine.Object.FindObjectOfType<ModelHost>();
            var panel = UnityEngine.Object.FindObjectOfType<SettingsPanel>();
            if (host == null || panel == null)
            {
                Check(report, "startup.invalidActive.hostPanel", false,
                    "host=" + (host != null) + " panel=" + (panel != null));
                return;
            }

            // 复现真机 Start 顺序竞争：SettingsPanel.Start 先刷新列表清掉非法 active，ModelHost.Start 随后加载。
            InvokePrivate(panel, "Awake");
            InvokePrivate(host, "Awake");
            InvokePrivate(panel, "Start");
            var activeAfterPanelStart = SettingsStore.Current.activeModelId;
            InvokePrivate(host, "Start");
            var text = panel.EmptyStateText;
            var reasonOk = !string.IsNullOrEmpty(host.LastError)
                && host.LastError.Contains("meta.json 缺失/损坏")
                && host.CurrentModel == null
                && panel.IsEmptyStateVisible
                && text.Contains("原因：")
                && text.Contains("meta.json 缺失/损坏");
            Check(report, "startup.invalidActiveReason", reasonOk,
                "activeAfterPanelStart=[" + activeAfterPanelStart + "] lastError=[" + host.LastError
                + "] emptyVisible=" + panel.IsEmptyStateVisible
                + " text=[" + text + "]");
            host.SwitchToBuiltIn();
            SettingsStore.Current.activeModelId = string.Empty;
            SettingsStore.Save();
        }

        private static bool PifuTextsFit(SettingsPanel panel, out string detail)
        {
            var counts = GetField(panel, "_pifuCounts") as Text;
            var ready = GetField(panel, "_pifuReady") as Text;
            if (counts == null || ready == null)
            {
                detail = "missing pifu texts";
                return false;
            }

            var countsMax = counts.rectTransform.rect.height;
            var readyMax = ready.rectTransform.rect.height;
            var countsPref = counts.preferredHeight;
            var readyPref = ready.preferredHeight;
            detail = "counts=[" + counts.text + "] height=" + countsMax.ToString("F1")
                + " pref=" + countsPref.ToString("F1")
                + " ready=[" + ready.text + "] height=" + readyMax.ToString("F1")
                + " pref=" + readyPref.ToString("F1");
            return countsPref <= countsMax + 1f && readyPref <= readyMax + 1f;
        }

        private static bool ViewportHasRaycast(RectTransform viewport)
        {
            if (viewport == null) return false;
            var image = viewport.GetComponent<Image>();
            return image != null && image.raycastTarget && image.color.a <= 0.001f;
        }

        private static string ViewportRaycastDetail(RectTransform viewport)
        {
            if (viewport == null) return "missing";
            var image = viewport.GetComponent<Image>();
            return image == null ? "noImage"
                : "raycast=" + image.raycastTarget + " alpha=" + image.color.a.ToString("F2");
        }

        private static bool CaptureCanvas(string path)
        {
            var canvas = UnityEngine.Object.FindObjectOfType<Canvas>();
            var cam = Camera.main;
            if (canvas == null || cam == null) return false;

            var previousMode = canvas.renderMode;
            var previousCamera = canvas.worldCamera;
            var previousPlane = canvas.planeDistance;
            var previousTarget = cam.targetTexture;
            var previousAspect = cam.aspect;
            var previousActive = RenderTexture.active;
            RenderTexture rt = null;
            Texture2D tex = null;
            try
            {
                const int width = 720;
                const int height = 1280;
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = cam;
                canvas.planeDistance = 1f;
                Canvas.ForceUpdateCanvases();
                if (canvas.transform is RectTransform canvasRect)
                {
                    LayoutRebuilder.ForceRebuildLayoutImmediate(canvasRect);
                }

                rt = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32,
                    RenderTextureReadWrite.sRGB);
                cam.aspect = width / (float)height;
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                tex = new Texture2D(width, height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply(false);

                var png = tex.EncodeToPNG();
                File.WriteAllBytes(path, png);
                var pixels = tex.GetPixels32();
                var bg = pixels[0];
                var nonBg = 0;
                foreach (var p in pixels)
                {
                    if (p.r != bg.r || p.g != bg.g || p.b != bg.b) nonBg++;
                }

                Debug.Log("CI_P3B_SCREENSHOT path=" + path + " bytes=" + png.Length
                    + " nonBg=" + nonBg + " bg=" + bg.r + "," + bg.g + "," + bg.b
                    + " canvas=" + ((RectTransform)canvas.transform).rect.width.ToString("F0")
                    + "x" + ((RectTransform)canvas.transform).rect.height.ToString("F0"));
                return png.Length > 1000 && nonBg > 1000;
            }
            catch (Exception e)
            {
                Debug.LogError("CI_P3B_SCREENSHOT exception: " + e.GetType().Name + ": " + e.Message);
                return false;
            }
            finally
            {
                RenderTexture.active = previousActive;
                cam.targetTexture = previousTarget;
                cam.aspect = previousAspect;
                canvas.renderMode = previousMode;
                canvas.worldCamera = previousCamera;
                canvas.planeDistance = previousPlane;
                if (rt != null) RenderTexture.ReleaseTemporary(rt);
                if (tex != null) UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        private static string CompactHelpForMatch(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            var sb = new StringBuilder(text.Length);
            foreach (var c in text)
            {
                if (c == '\u00A0' || char.IsWhiteSpace(c)) continue;
                sb.Append(c);
            }
            return sb.ToString();
        }

        private static string NormalizeHelpForMatch(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            var sb = new StringBuilder(text.Length);
            var lastSpace = false;
            foreach (var c in text)
            {
                if (c == '\u00A0' || char.IsWhiteSpace(c))
                {
                    if (!lastSpace) sb.Append(' ');
                    lastSpace = true;
                }
                else
                {
                    sb.Append(c);
                    lastSpace = false;
                }
            }
            return sb.ToString();
        }

        private static bool IsHelpAsciiAlnum(char c)
        {
            return (c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');
        }

        private static bool IsHelpLineOpeningPunct(char c)
        {
            return "（《「『【〔〈“‘".IndexOf(c) >= 0;
        }

        private static bool IsHelpLineClosingPunct(char c)
        {
            return "，。；：、！？）》」』】〕〉”’".IndexOf(c) >= 0;
        }

        private static bool IsLoneNumberMarker(string text)
        {
            if (string.IsNullOrEmpty(text) || text[text.Length - 1] != '.') return false;
            if (text.Length < 2) return false;
            for (var i = 0; i < text.Length - 1; i++)
            {
                if (text[i] < '0' || text[i] > '9') return false;
            }
            return true;
        }

        private static string GetHelpText(SettingsPanel panel)
        {
            var helpRoot = GetField(panel, "_helpRoot") as GameObject;
            if (helpRoot == null) return string.Empty;
            return string.Join(" ", helpRoot.GetComponentsInChildren<Text>(true).Select(t => t.text));
        }

        private static void WorldRect(RectTransform rect, out Vector2 min, out Vector2 max)
        {
            min = Vector2.zero;
            max = Vector2.zero;
            if (rect == null) return;
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            min = new Vector2(corners[0].x, corners[0].y);
            max = new Vector2(corners[2].x, corners[2].y);
        }

        private static bool HelpGuideMatchesDoc(string helpText, out string detail)
        {
            var docPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", "docs", "手机端使用说明.md"));
            if (!File.Exists(docPath))
            {
                detail = "docMissing=" + docPath;
                return false;
            }
            var doc = File.ReadAllText(docPath, Encoding.UTF8).Replace("\r\n", "\n").Replace("\r", "\n");
            var assetPath = Path.Combine(Application.streamingAssetsPath, "help-user-guide.txt");
            if (!File.Exists(assetPath))
            {
                detail = "assetMissing=" + assetPath;
                return false;
            }
            var asset = File.ReadAllText(assetPath, Encoding.UTF8).Replace("\r\n", "\n").Replace("\r", "\n");
            var helpNorm = NormalizeHelpForMatch(helpText);
            var assetNorm = asset.Replace('\u00A0', ' ');
            var lines = doc.Split('\n');
            var assetLines = asset.Split('\n');
            var headings = lines.Where(l => l.StartsWith("## ", StringComparison.Ordinal))
                .Select(l => l.Substring(3).Trim()).ToList();
            var lastIndex = -1;
            var ordered = true;
            var missing = new List<string>();
            var uiMissing = 0;
            foreach (var heading in headings)
            {
                if (!helpNorm.Contains(heading)) uiMissing++;
                var index = assetNorm.IndexOf(heading, StringComparison.Ordinal);
                if (index < 0) missing.Add(heading);
                else if (index <= lastIndex) ordered = false;
                else lastIndex = index;
            }
            var docBullets = lines.Count(l => l.TrimStart().StartsWith("- ", StringComparison.Ordinal));
            var helpBullets = assetLines.Count(l => l.TrimStart().StartsWith("·\u00A0", StringComparison.Ordinal));
            var interiorSpaces = assetLines.Count(l => l.TrimStart(' ', '\t').Contains(' '));
            var noRaw = !asset.Contains("**") && !asset.Contains("`") && !asset.Contains("](");
            var noSync = !asset.Contains("sync_help_guide") && !asset.Contains("help-user-guide.txt");
            detail = "headings=" + headings.Count + " missing=" + string.Join(",", missing)
                + " ordered=" + ordered + " docBullets=" + docBullets + " helpBullets=" + helpBullets
                + " noRaw=" + noRaw + " noSync=" + noSync + " uiMissing=" + uiMissing
                + " interiorSpaces=" + interiorSpaces;
            return headings.Count >= 16 && missing.Count == 0 && ordered && uiMissing == 0
                && docBullets == helpBullets && helpBullets >= 30 && noRaw && noSync && interiorSpaces == 0;
        }

        private static bool HelpLayoutValid(SettingsPanel panel, out string detail)
        {
            var helpRoot = GetField(panel, "_helpRoot") as GameObject;
            if (helpRoot == null)
            {
                detail = "helpRoot=null";
                return false;
            }
            var bodies = helpRoot.GetComponentsInChildren<Text>(true)
                .Where(t => t != null && (t.name.StartsWith("HelpBody_", StringComparison.Ordinal)
                    || t.name == "Body")).ToList();
            if (bodies.Count == 0)
            {
                detail = "body=null";
                return false;
            }
            var bulletCount = 0;
            var badBulletSpace = 0;
            var lineCount = 0;
            var loneBullet = 0;
            var interiorSpace = 0;
            var earlyBreak = 0;
            var overflow = 0;
            var memorySameLine = false;
            var numberSameLine = true;
            var splitToken = 0;
            var badPunct = 0;
            var apiIntact = false;
            var gb9Intact = false;
            float maxLineWidthPx = 0f;
            float widthPx = 0f;
            string prevLineForTokens = null;
            foreach (var body in bodies)
            {
                var text = body.text;
                var width = body.rectTransform.rect.width;
                if (width < 200f) width = 752f;
                var scale = body.canvas != null ? Mathf.Max(0.01f, body.canvas.scaleFactor) : 1f;
                widthPx = width * scale;
                foreach (var rawLine in text.Split('\n'))
                {
                    var content = rawLine.TrimStart(' ', '\t');
                    if (content.Contains(' ')) interiorSpace++;
                    if (content.StartsWith("·", StringComparison.Ordinal))
                    {
                        bulletCount++;
                        if (content.Length > 1 && content[1] == ' ') badBulletSpace++;
                        if (content.Trim(' ', '\t', '\u00A0') == "·") loneBullet++;
                    }
                }
                var settings = body.GetGenerationSettings(new Vector2(width, 0f));
                var generator = new TextGenerator();
                generator.Populate(text, settings);
                lineCount += generator.lines.Count;
                maxLineWidthPx = Mathf.Max(maxLineWidthPx, generator.rectExtents.width);
                if (generator.rectExtents.width > widthPx + 2f) overflow++;
                var firstLine = string.Empty;
                prevLineForTokens = null;
                for (var i = 0; i < generator.lines.Count; i++)
                {
                    var start = generator.lines[i].startCharIdx;
                    var end = i + 1 < generator.lines.Count
                        ? generator.lines[i + 1].startCharIdx : text.Length;
                    if (end <= start) continue;
                    var line = text.Substring(start, end - start).TrimStart(' ', '\t');
                    if (i == 0) firstLine = line;
                    var trimmed = line.TrimEnd('\n', '\r', ' ', '\u00A0');
                    if (IsLoneNumberMarker(trimmed)) earlyBreak++;
                    if (line.Contains("8GB") && line.Contains("设备高画质")) memorySameLine = true;
                    if (line.Contains("API")) apiIntact = true;
                    if (line.Contains("9GB")) gb9Intact = true;
                    var lineTrim = line.Trim();
                    if (lineTrim.Length > 0)
                    {
                        if (IsHelpLineClosingPunct(lineTrim[0])) badPunct++;
                        if (IsHelpLineOpeningPunct(lineTrim[lineTrim.Length - 1])) badPunct++;
                    }
                    if (prevLineForTokens != null && lineTrim.Length > 0)
                    {
                        var prevRaw = prevLineForTokens.TrimEnd('\n', '\r');
                        var prevHadSpace = prevRaw.Length > 0
                            && (prevRaw[prevRaw.Length - 1] == ' ' || prevRaw[prevRaw.Length - 1] == '\u00A0');
                        var prevTrim = prevRaw.TrimEnd(' ', '\u00A0');
                        if (!prevHadSpace && prevTrim.Length > 0 && IsHelpAsciiAlnum(prevTrim[prevTrim.Length - 1])
                            && IsHelpAsciiAlnum(lineTrim[0])) splitToken++;
                    }
                    prevLineForTokens = line;
                    if (!line.StartsWith("·", StringComparison.Ordinal)) continue;
                    if (line.Trim('\n', '\r', ' ', '\u00A0') == "·") loneBullet++;
                }
                if (text.StartsWith("4.\u00A0", StringComparison.Ordinal)
                    && !firstLine.Contains("压缩包", StringComparison.Ordinal)) numberSameLine = false;
                if (text.StartsWith("1.\u00A0", StringComparison.Ordinal)
                    && !firstLine.Contains("首次启动", StringComparison.Ordinal)) numberSameLine = false;
            }
            detail = "blocks=" + bodies.Count + " bullets=" + bulletCount + " badSpace=" + badBulletSpace
                + " lines=" + lineCount + " lone=" + loneBullet + " interiorSpace=" + interiorSpace
                + " earlyBreak=" + earlyBreak + " overflow=" + overflow
                + " memorySameLine=" + memorySameLine + " numberSameLine=" + numberSameLine
                + " splitToken=" + splitToken + " badPunct=" + badPunct
                + " apiIntact=" + apiIntact + " gb9Intact=" + gb9Intact
                + " widthPx=" + widthPx.ToString("F0") + " maxLinePx=" + maxLineWidthPx.ToString("F0");
            return bulletCount >= 10 && badBulletSpace == 0
                && lineCount > 0 && loneBullet == 0 && interiorSpace == 0
                && earlyBreak == 0 && overflow == 0 && memorySameLine && numberSameLine
                && splitToken == 0 && badPunct == 0 && apiIntact && gb9Intact;
        }

        private static List<string> ActiveGroupRows(SettingsPanel panel, string groupName)
        {
            var result = new List<string>();
            var rows = GetGroupRows(panel, groupName);
            foreach (var row in rows)
            {
                if (row == null || !row.activeSelf) continue;
                var texts = row.GetComponentsInChildren<Text>(true)
                    .Where(t => t != null && !string.IsNullOrEmpty(t.text))
                    .Select(t => t.text);
                result.Add(string.Join("/", texts));
            }

            return result;
        }

        private static List<GameObject> GetGroupRows(SettingsPanel panel, string groupName)
        {
            var result = new List<GameObject>();
            var groups = GetField(panel, "_groups") as IEnumerable;
            if (groups == null) return result;
            foreach (var group in groups)
            {
                var name = GetField(group, "Name") as string;
                if (name != groupName) continue;
                var rows = GetField(group, "Rows") as IEnumerable;
                if (rows == null) break;
                foreach (var row in rows)
                {
                    if (row is GameObject go) result.Add(go);
                }

                break;
            }

            return result;
        }

        private static GameObject FindRowByLabel(SettingsPanel panel, string groupName, string label)
        {
            foreach (var row in GetGroupRows(panel, groupName))
            {
                if (row == null) continue;
                if (row.GetComponentsInChildren<Text>(true).Any(t => t != null && t.text == label))
                {
                    return row;
                }
            }

            return null;
        }

        private static bool IsRowDisabled(GameObject row)
        {
            if (row == null) return false;
            var group = row.GetComponent<CanvasGroup>();
            if (group == null || group.alpha >= 0.9f) return false;
            var selectables = row.GetComponentsInChildren<Selectable>(true);
            return selectables.Length > 0 && selectables.All(s => !s.interactable);
        }

        private static bool IsRowEnabled(GameObject row)
        {
            if (row == null) return false;
            var group = row.GetComponent<CanvasGroup>();
            if (group != null && group.alpha < 0.9f) return false;
            var selectables = row.GetComponentsInChildren<Selectable>(true);
            return selectables.Length > 0 && selectables.All(s => s.interactable);
        }

        private static string DescribeRow(GameObject row)
        {
            if (row == null) return "missing";
            var group = row.GetComponent<CanvasGroup>();
            var selectables = row.GetComponentsInChildren<Selectable>(true);
            return "alpha=" + (group != null ? group.alpha.ToString("F2") : "none")
                + " selectables=" + selectables.Length
                + " interactable=" + selectables.Count(s => s.interactable);
        }

        private static string ResolvePackage()
        {
            var package = Environment.GetEnvironmentVariable("DESKPET_M3_MODEL");
            if (!string.IsNullOrEmpty(package) && Directory.Exists(package)) return package;
            return Path.GetFullPath(Path.Combine(Application.dataPath, "..",
                "Logs", "ci", "m3-model", "with-exp3"));
        }

        private static void CreateZip(string sourceDir, string zipPath)
        {
            var root = Path.GetFullPath(sourceDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            using (var fs = File.Create(zipPath))
            using (var archive = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                foreach (var file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
                {
                    var relative = file.Substring(root.Length)
                        .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                        .Replace('\\', '/');
                    var entry = archive.CreateEntry(relative, System.IO.Compression.CompressionLevel.Fastest);
                    using (var src = File.OpenRead(file))
                    using (var dst = entry.Open())
                    {
                        src.CopyTo(dst);
                    }
                }
            }
        }

        private static object GetField(object target, string fieldName)
        {
            if (target == null) return null;
            var field = target.GetType().GetField(fieldName,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            return field != null ? field.GetValue(target) : null;
        }

        private static void InvokePrivate(object target, string methodName, params object[] args)
        {
            var method = target.GetType().GetMethod(methodName,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (method == null) throw new MissingMethodException(target.GetType().Name, methodName);
            method.Invoke(target, args);
        }

        private static void Check(Report report, string name, bool ok, string detail)
        {
            report.cases.Add(new CaseResult { name = name, pass = ok, detail = detail });
            Debug.Log("CI_P3B_CASE " + name + " ok=" + ok + " " + detail);
        }

        [Serializable]
        private sealed class Report
        {
            public string startedAt;
            public string finishedAt;
            public string workDir;
            public int total;
            public int passed;
            public int failed;
            public List<CaseResult> cases = new List<CaseResult>();
        }

        [Serializable]
        private sealed class CaseResult
        {
            public string name;
            public bool pass;
            public string detail;
        }
    }
}
