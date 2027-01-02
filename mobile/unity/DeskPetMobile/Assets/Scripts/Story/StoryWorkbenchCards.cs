using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace DeskPet.Story
{
    public sealed partial class StoryView
    {
        private Text GetWbLabel(RectTransform parent, string text, int fontSize, float x, float top, float width, float height)
        {
            var label = CreateLabel(parent, text, fontSize, _workbenchFont(), new Vector2(0f, 1f),
                new Vector2(0f, 1f), new Vector2(width, height), new Vector2(x, -top));
            label.color = new Color(0.64f, 0.72f, 0.86f, 1f);
            label.raycastTarget = false;
            return label;
        }

        private RectTransform WbHalfRect(RectTransform parent, string name, float top, float height,
            bool rightHalf, float leftInset, float rightInset)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = new Vector2(rightHalf ? 0.5f : 0f, 1f);
            rect.anchorMax = new Vector2(rightHalf ? 1f : 0.5f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.offsetMin = new Vector2(leftInset, -(top + height));
            rect.offsetMax = new Vector2(-rightInset, -top);
            return rect;
        }

        private Button WbNeutralButtonAt(RectTransform parent, string name, string text, float x, float top,
            float width, float height, Action onClick, int fontSize = 21)
        {
            var button = WbButtonAt(parent, name, text, x, top, width, height,
                new Color(0.11f, 0.14f, 0.20f, 0.96f), _workbenchFont(), onClick, null);
            StyleWorkbenchNeutral(button);
            var label = button.GetComponentInChildren<Text>(true);
            if (label != null) label.fontSize = fontSize;
            return button;
        }

        private Button WbNeutralButtonRight(RectTransform parent, string name, string text, float xFromRight,
            float top, float width, float height, Action onClick, int fontSize = 21)
        {
            var button = WbButtonRight(parent, name, text, xFromRight, top, width, height,
                new Color(0.11f, 0.14f, 0.20f, 0.96f), _workbenchFont(), onClick);
            StyleWorkbenchNeutral(button);
            var label = button.GetComponentInChildren<Text>(true);
            if (label != null) label.fontSize = fontSize;
            return button;
        }

        private Button WbPickerButton(RectTransform parent, string name, string value, float top, float height,
            float left, float right, Action onClick, int fontSize = 22)
        {
            var text = (value ?? string.Empty) + "  ▾";
            var button = WbStretchButton(parent, name, text, top, height, left, right,
                new Color(0.10f, 0.13f, 0.19f, 0.98f), _workbenchFont(), onClick,
                TextAnchor.MiddleLeft, fontSize);
            AddWorkbenchOutline(button, new Color(0.86f, 0.92f, 1f, 1f), new Color(0.30f, 0.40f, 0.56f, 0.95f));
            return button;
        }

        private RectTransform WbTintedBlock(RectTransform parent, string name, float top, Color bg, Color bar)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.offsetMin = new Vector2(12f, -(top + 40f));
            rect.offsetMax = new Vector2(-12f, -top);
            var image = go.GetComponent<Image>();
            image.sprite = UiSprites.RoundedRect(14, 2);
            image.type = Image.Type.Sliced;
            image.color = bg;
            image.raycastTarget = false;
            var barGo = new GameObject(name + "Bar", typeof(RectTransform), typeof(Image));
            barGo.transform.SetParent(rect, false);
            var barRect = (RectTransform)barGo.transform;
            barRect.anchorMin = new Vector2(0f, 0f);
            barRect.anchorMax = new Vector2(0f, 1f);
            barRect.pivot = new Vector2(0f, 0.5f);
            barRect.sizeDelta = new Vector2(3f, 0f);
            barRect.anchoredPosition = Vector2.zero;
            var barImage = barGo.GetComponent<Image>();
            barImage.sprite = UiSprites.RoundedRect(4, 2);
            barImage.type = Image.Type.Sliced;
            barImage.color = bar;
            barImage.raycastTarget = false;
            return rect;
        }

        private void WbSetBlockHeight(RectTransform rect, float top, float height)
        {
            if (rect == null) return;
            rect.offsetMin = new Vector2(12f, -(top + height));
            rect.offsetMax = new Vector2(-12f, -top);
        }

        private Text WbPill(RectTransform parent, string pillName, string labelName, string text, float left,
            float top, float width, float height, Color bg, Color fg, int fontSize)
        {
            var go = new GameObject(pillName, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.sizeDelta = new Vector2(width, height);
            rect.anchoredPosition = new Vector2(left, -top);
            var image = go.GetComponent<Image>();
            image.sprite = UiSprites.RoundedRect(16, 2);
            image.type = Image.Type.Sliced;
            image.color = bg;
            image.raycastTarget = false;
            var label = CreateLabel(rect, text, fontSize, _workbenchFont(), Vector2.zero, Vector2.one,
                Vector2.zero, Vector2.zero);
            label.name = labelName;
            label.alignment = TextAnchor.MiddleCenter;
            label.color = fg;
            label.raycastTarget = false;
            return label;
        }

        private static readonly Color WbPageBlockBg = new Color(90f / 255f, 160f / 255f, 255f / 255f, 0.055f);
        private static readonly Color WbPageBlockBar = new Color(127f / 255f, 212f / 255f, 255f / 255f, 0.55f);
        private static readonly Color WbPagePillBg = new Color(90f / 255f, 160f / 255f, 255f / 255f, 0.24f);
        private static readonly Color WbPagePillFg = new Color(0.72f, 0.87f, 1f, 1f);
        private static readonly Color WbChoicesBlockBg = new Color(255f / 255f, 176f / 255f, 84f / 255f, 0.055f);
        private static readonly Color WbChoicesBlockBar = new Color(255f / 255f, 176f / 255f, 84f / 255f, 0.65f);
        private static readonly Color WbChoicesPillBg = new Color(255f / 255f, 176f / 255f, 84f / 255f, 0.24f);
        private static readonly Color WbChoicesPillFg = new Color(1f, 0.80f, 0.54f, 1f);
        private static readonly Color WbChoiceBorder = new Color(1f, 0.69f, 0.33f, 0.62f);

        private float BuildWorkbenchChapterCard(float y)
        {
            var card = WbCreateCard(_workbenchContent, "WbChapterCard", y, 284f,
                new Color(0.09f, 0.11f, 0.155f, 1f));
            var font = _workbenchFont();
            GetWbLabel(card, "标题", 20, 16, 10, 220, 30);
            _workbenchTitleInput = RegisterWorkbenchTextInput(WbInput(card, "WbTitleInput", _workbenchDraft.Title, 27, false,
                40f, 70f, 16f, 16f,
                v => { if (_workbenchDraft != null) { _workbenchDraft.Title = v ?? string.Empty; MarkWorkbenchDirty(); } },
                v => { if (_workbenchDraft != null) { _workbenchDraft.Title = v ?? string.Empty; RefreshWorkbenchHeaderInfo(); } }));

            var left = WbHalfRect(card, "WbStartCol", 126f, 104f, false, 16f, 10f);
            var startLabel = GetWbLabel(left, "起始段", 20, 0f, 0f, 160f, 30f);
            startLabel.color = new Color(0.64f, 0.72f, 0.86f, 1f);
            WbPickerButton(left, "WbStartPicker",
                string.IsNullOrEmpty(_workbenchDraft.Start) ? "第一段" : _workbenchDraft.Start,
                32f, 66f, 0f, 0f, ShowWorkbenchStartPicker, 22);

            var right = WbHalfRect(card, "WbThresholdCol", 126f, 104f, true, 10f, 16f);
            var thresholdLabel = GetWbLabel(right, "默认结局阈值", 20, 0f, 0f, 220f, 30f);
            thresholdLabel.color = new Color(0.64f, 0.72f, 0.86f, 1f);
            WbNeutralButtonAt(right, "WbGoodAtMinus", "−", 0f, 32f, 64f, 66f,
                () => StepWorkbenchGoodAt(-1), 28);
            _workbenchGoodAtValue = WbInput(right, "WbGoodAtInput",
                _workbenchDraft.HasGoodAt ? _workbenchDraft.GoodAt.ToString() : string.Empty,
                25, false, 32f, 66f, 72f, 0f, null,
                v => SetWorkbenchGoodAtText(v));
            if (_workbenchGoodAtValue != null)
            {
                var rect = (RectTransform)_workbenchGoodAtValue.transform;
                rect.anchorMin = new Vector2(0f, 1f);
                rect.anchorMax = new Vector2(0f, 1f);
                rect.offsetMin = new Vector2(72f, -(32f + 66f));
                rect.offsetMax = new Vector2(194f, -32f);
            }
            WbNeutralButtonAt(right, "WbGoodAtPlus", "+", 202f, 32f, 64f, 66f,
                () => StepWorkbenchGoodAt(1), 28);

            var hint = WbStretchLabel(card, "WbChapterHint",
                "没写结局的末段按羁绊走 good / normal", 19, font, 240f, 34f, 16f, 16f);
            hint.color = new Color(0.60f, 0.68f, 0.82f, 1f);
            return y + 284f + WbCardGap;
        }

        private float BuildWorkbenchNodeCard(int index, float y)
        {
            if (index < 0 || index >= _workbenchDraft.Nodes.Count) return y;
            var node = _workbenchDraft.Nodes[index];
            if (node == null) return y;
            var expanded = _workbenchExpanded.Contains(node.Id ?? string.Empty);
            var font = _workbenchFont();
            var preview = NodePreview(node);
            var summary = (expanded ? "▾ " : "▸ ") + "段 " + node.Id + " · " + preview;

            var card = WbCreateCard(_workbenchContent, "WbNodeCard_" + index, y, 0f,
                new Color(0.085f, 0.105f, 0.145f, 1f));
            var cardIndex = index;
            _workbenchCardTops[node.Id ?? string.Empty] = y;
            _workbenchNodeRects.Add((RectTransform)card.transform);
            CreateWorkbenchDragHandle(card, "WbNodeDrag_" + index, 0, index, index, 14f, 10f, 54f, 72f);
            WbStretchButton(card, "WbNodeToggle_" + index, summary, 10f, 72f, 78f, 400f,
                new Color(0.10f, 0.13f, 0.19f, 0.96f), font,
                () => ToggleWorkbenchNode(node.Id), TextAnchor.MiddleLeft, 22);
            WbNeutralButtonRight(card, "WbNodeUp_" + index, "↑", 302f, 11f, 88f, 70f,
                () => MoveWorkbenchNode(cardIndex, -1), 24);
            WbNeutralButtonRight(card, "WbNodeDown_" + index, "↓", 206f, 11f, 88f, 70f,
                () => MoveWorkbenchNode(cardIndex, 1), 24);
            WbNeutralButtonRight(card, "WbNodeCopy_" + index, "复制", 110f, 11f, 88f, 70f,
                () => CopyWorkbenchNode(cardIndex), 21);
            WbNeutralButtonRight(card, "WbNodeDelete_" + index, "删除", 14f, 11f, 88f, 70f,
                () => RequestDeleteWorkbenchNode(cardIndex), 21);

            var height = 94f;
            if (expanded)
            {
                var cursor = 96f;
                for (var p = 0; p < node.Pages.Count; p++)
                {
                    var pageIndex = p;
                    var blockTop = cursor;
                    var pageBlock = WbTintedBlock(card, "WbPageBlock_" + index + "_" + p, blockTop,
                        WbPageBlockBg, WbPageBlockBar);
                    var pageCursor = 8f;
                    WbPill(pageBlock, "WbPagePill_" + index + "_" + p, "WbPageLabel_" + index + "_" + p,
                        "第 " + (p + 1) + " 屏", 12f, pageCursor, 112f, 34f,
                        WbPagePillBg, WbPagePillFg, 20);
                    pageCursor += 42f;
                    var measuredHeight = MeasureWorkbenchPageHeight(node.Pages[p], 24);
                    var pageHeight = Mathf.Clamp(measuredHeight, WorkbenchPageMinHeight, WorkbenchPageMaxHeight);
                    var pageOverflow = measuredHeight > WorkbenchPageMaxHeight + 0.5f;
                    var pageInput = RegisterWorkbenchTextInput(WbInput(pageBlock, "WbPageInput_" + index + "_" + p, node.Pages[p] ?? string.Empty,
                        24, true, pageCursor, pageHeight, 12f, 12f,
                        v =>
                        {
                            if (cardIndex >= _workbenchDraft.Nodes.Count) return;
                            var n = _workbenchDraft.Nodes[cardIndex];
                            if (n == null || pageIndex >= n.Pages.Count) return;
                            n.Pages[pageIndex] = v ?? string.Empty;
                            MarkWorkbenchDirty();
                            RequestWorkbenchPageReflow();
                        },
                        v =>
                        {
                            if (cardIndex >= _workbenchDraft.Nodes.Count) return;
                            var n = _workbenchDraft.Nodes[cardIndex];
                            if (n != null && pageIndex < n.Pages.Count) n.Pages[pageIndex] = v ?? string.Empty;
                        }));
                    pageCursor += pageHeight + 8f;
                    if (pageOverflow)
                    {
                        WbNeutralButtonAt(pageBlock, "WbPageFull_" + index + "_" + p, "查看全文", 12f, pageCursor,
                            160f, 64f, () => OpenWorkbenchPageViewer(cardIndex, pageIndex,
                                "第 " + (pageIndex + 1) + " 屏"), 21);
                        pageCursor += 72f;
                    }
                    var compactTop = pageCursor;
                    if (node.Pages.Count > 1)
                    {
                        WbNeutralButtonAt(pageBlock, "WbPageDelete_" + index + "_" + p, "删除此屏", 172f,
                            compactTop, 150f, 64f, () => DeleteWorkbenchPage(cardIndex, pageIndex), 21);
                    }
                    WbNeutralButtonAt(pageBlock, "WbAddPage_" + index + "_" + p, "＋添加一屏", 332f,
                        compactTop, 170f, 64f, () => AddWorkbenchPage(cardIndex), 21);
                    pageCursor += 64f + 10f;
                    WbSetBlockHeight(pageBlock, blockTop, pageCursor);
                    cursor = blockTop + pageCursor + 8f;
                }

                // 保持表情 + 场景图：两列并排。
                var exprCol = WbHalfRect(card, "WbExprCol_" + index, cursor, 104f, false, 20f, 8f);
                GetWbLabel(exprCol, "保持表情", 20, 0f, 0f, 180f, 30f);
                WbPickerButton(exprCol, "WbNodeExpr_" + index, ExprDisplay(node.HasExpr, node.Expr),
                    32f, 66f, 0f, 0f, () => ShowWorkbenchExprPicker(cardIndex, -1, -1), 21);
                var bgCol = WbHalfRect(card, "WbBgCol_" + index, cursor, 104f, true, 8f, 20f);
                GetWbLabel(bgCol, "场景图", 20, 0f, 0f, 180f, 30f);
                WbPickerButton(bgCol, "WbNodeBg_" + index, BgDisplay(node.HasBg, node.Bg),
                    32f, 66f, 0f, 0f, () => ShowWorkbenchBgPicker(cardIndex), 21);
                cursor += 112f;
                if (StoryImageLibrary.List().Count == 0)
                {
                    var libHint = WbStretchLabel(card, "WbEmptyLibraryHint_" + index,
                        "图片库为空：点上方「图片库…」导入场景图", 18, font, cursor, 32f, 20f, 20f);
                    libHint.color = new Color(0.82f, 0.66f, 0.40f, 1f);
                    cursor += 38f;
                }

                if (node.Choices.Count == 0)
                {
                    WbStretchLabel(card, "WbNextLabel_" + index, "下一段", 20, font, cursor, 30f, 20f, 20f)
                        .color = new Color(0.64f, 0.72f, 0.86f, 1f);
                    cursor += 32f;
                    WbPickerButton(card, "WbNodeNext_" + index, NextDisplay(node.HasNext, node.Next),
                        cursor, 66f, 20f, 20f, () => ShowWorkbenchNextPicker(cardIndex, -1), 22);
                    cursor += 78f;
                }
                else
                {
                    var choicesTop = cursor;
                    var choicesBlock = WbTintedBlock(card, "WbChoicesBlock_" + index, choicesTop,
                        WbChoicesBlockBg, WbChoicesBlockBar);
                    WbPill(choicesBlock, "WbChoicesPill_" + index, "WbChoicesPillText_" + index,
                        "分支选项", 12f, 8f, 112f, 34f, WbChoicesPillBg, WbChoicesPillFg, 20);
                    WbStretchLabel(choicesBlock, "WbChoicesHint_" + index, "以选项为准", 20, font,
                        10f, 32f, 136f, 12f).color = new Color(0.92f, 0.70f, 0.45f, 1f);
                    var localCursor = 50f;
                    float cardTop;
                    _workbenchCardTops.TryGetValue(node.Id ?? string.Empty, out cardTop);
                    _workbenchChoiceBaseTop = cardTop + choicesTop;
                    for (var c = 0; c < node.Choices.Count; c++)
                    {
                        localCursor = BuildWorkbenchChoice(choicesBlock, index, c, localCursor);
                    }
                    localCursor += 6f;
                    WbSetBlockHeight(choicesBlock, choicesTop, localCursor);
                    cursor = choicesTop + localCursor + 8f;
                }
                WbNeutralButtonAt(card, "WbAddChoice_" + index, "＋ 添加选项", 20f, cursor, 190f, 64f,
                    () => AddWorkbenchChoice(cardIndex), 21);
                var addHint = WbStretchLabel(card, "WbAddChoiceHint_" + index, "不添加 = 普通段", 18, font,
                    cursor, 64f, 222f, 20f);
                addHint.color = new Color(0.48f, 0.56f, 0.70f, 1f);
                cursor += 78f;
                height = cursor + 10f;
            }

            var cardRect = (RectTransform)card.transform;
            cardRect.offsetMin = new Vector2(24f, -(y + height));
            cardRect.offsetMax = new Vector2(-24f, -y);
            _workbenchCardTops[node.Id ?? string.Empty] = y;
            _workbenchNodeHeights[node.Id ?? string.Empty] = height;
            return y + height + WbCardGap;
        }

        private float BuildWorkbenchChoice(RectTransform parent, int nodeIndex, int choiceIndex, float cursor)
        {
            var node = _workbenchDraft.Nodes[nodeIndex];
            var choice = node.Choices[choiceIndex];
            var font = _workbenchFont();
            var choiceTop = cursor;
            var choiceGo = new GameObject("WbChoiceCard_" + nodeIndex + "_" + choiceIndex,
                typeof(RectTransform), typeof(Image));
            choiceGo.transform.SetParent(parent, false);
            var choiceRect = (RectTransform)choiceGo.transform;
            choiceRect.anchorMin = new Vector2(0f, 1f);
            choiceRect.anchorMax = new Vector2(1f, 1f);
            choiceRect.pivot = new Vector2(0.5f, 1f);
            var choiceImage = choiceGo.GetComponent<Image>();
            choiceImage.sprite = UiSprites.RoundedRect(12, 2);
            choiceImage.type = Image.Type.Sliced;
            choiceImage.color = new Color(0.105f, 0.12f, 0.155f, 0.98f);
            choiceImage.raycastTarget = true;
            var border = choiceGo.AddComponent<Outline>();
            border.effectColor = WbChoiceBorder;
            border.effectDistance = new Vector2(1.5f, -1.5f);
            var card = choiceRect;
            var local = 8f;
            CreateWorkbenchDragHandle(card, "WbChoiceDrag_" + nodeIndex + "_" + choiceIndex,
                1, nodeIndex, choiceIndex, 12f, local, 46f, 44f);
            WbStretchLabel(card, "WbChoiceHeader_" + nodeIndex + "_" + choiceIndex,
                "选项 " + (choiceIndex + 1), 21, font, local, 32f, 68f, 12f)
                .color = new Color(1f, 0.80f, 0.54f, 1f);
            local += 46f;

            WbStretchLabel(card, "WbChoiceLabelTitle_" + nodeIndex + "_" + choiceIndex,
                "选项文字", 19, font, local, 28f, 12f, 12f).color = new Color(0.60f, 0.68f, 0.82f, 1f);
            local += 30f;
            RegisterWorkbenchTextInput(WbInput(card, "WbChoiceLabel_" + nodeIndex + "_" + choiceIndex,
                choice.Label ?? string.Empty, 23, false, local, 66f, 12f, 12f,
                v => SetWorkbenchChoiceField(nodeIndex, choiceIndex, 0, v),
                v => SetWorkbenchChoiceField(nodeIndex, choiceIndex, 0, v)));
            local += 78f;

            var bondCol = WbHalfRect(card, "WbChoiceBondCol_" + nodeIndex + "_" + choiceIndex,
                local, 100f, false, 12f, 8f);
            GetWbLabel(bondCol, "羁绊", 19, 0f, 0f, 100f, 28f);
            WbNeutralButtonAt(bondCol, "WbChoiceBondMinus_" + nodeIndex + "_" + choiceIndex, "−",
                0f, 32f, 60f, 62f, () => StepWorkbenchChoiceBond(nodeIndex, choiceIndex, -1), 26);
            var bondInput = WbInput(bondCol, "WbChoiceBond_" + nodeIndex + "_" + choiceIndex,
                choice.Bond.ToString(), 23, false, 32f, 62f, 0f, 0f, null,
                v => SetWorkbenchChoiceBondText(nodeIndex, choiceIndex, v));
            if (bondInput != null)
            {
                var rect = (RectTransform)bondInput.transform;
                rect.anchorMin = new Vector2(0f, 1f);
                rect.anchorMax = new Vector2(0f, 1f);
                rect.offsetMin = new Vector2(68f, -(32f + 62f));
                rect.offsetMax = new Vector2(180f, -32f);
            }
            WbNeutralButtonAt(bondCol, "WbChoiceBondPlus_" + nodeIndex + "_" + choiceIndex, "+",
                188f, 32f, 60f, 62f, () => StepWorkbenchChoiceBond(nodeIndex, choiceIndex, 1), 26);

            var exprCol = WbHalfRect(card, "WbChoiceExprCol_" + nodeIndex + "_" + choiceIndex,
                local, 100f, true, 8f, 12f);
            GetWbLabel(exprCol, "表情", 19, 0f, 0f, 100f, 28f);
            WbPickerButton(exprCol, "WbChoiceExpr_" + nodeIndex + "_" + choiceIndex,
                ChoiceExprDisplay(choice.Expr), 32f, 62f, 0f, 0f,
                () => ShowWorkbenchExprPicker(nodeIndex, -1, choiceIndex), 21);
            local += 110f;

            WbStretchLabel(card, "WbChoiceSayTitle_" + nodeIndex + "_" + choiceIndex,
                "她的台词", 19, font, local, 28f, 12f, 12f).color = new Color(0.60f, 0.68f, 0.82f, 1f);
            local += 30f;
            RegisterWorkbenchTextInput(WbInput(card, "WbChoiceSay_" + nodeIndex + "_" + choiceIndex,
                choice.Say ?? string.Empty, 23, false, local, 66f, 12f, 12f,
                v => SetWorkbenchChoiceField(nodeIndex, choiceIndex, 2, v),
                v => SetWorkbenchChoiceField(nodeIndex, choiceIndex, 2, v)));
            local += 78f;

            WbStretchLabel(card, "WbChoiceNextTitle_" + nodeIndex + "_" + choiceIndex,
                "去往", 19, font, local, 28f, 12f, 12f).color = new Color(0.60f, 0.68f, 0.82f, 1f);
            local += 30f;
            WbPickerButton(card, "WbChoiceNext_" + nodeIndex + "_" + choiceIndex,
                ChoiceNextDisplay(choice.Next), local, 64f, 12f, 12f,
                () => ShowWorkbenchChoiceNextPicker(nodeIndex, choiceIndex), 22);
            local += 76f;

            WbNeutralButtonAt(card, "WbChoiceUp_" + nodeIndex + "_" + choiceIndex, "↑", 12f, local,
                72f, 62f, () => MoveWorkbenchChoice(nodeIndex, choiceIndex, -1), 24);
            WbNeutralButtonAt(card, "WbChoiceDown_" + nodeIndex + "_" + choiceIndex, "↓", 92f, local,
                72f, 62f, () => MoveWorkbenchChoice(nodeIndex, choiceIndex, 1), 24);
            WbNeutralButtonAt(card, "WbChoiceDelete_" + nodeIndex + "_" + choiceIndex, "删除选项", 172f,
                local, 140f, 62f, () => RequestDeleteWorkbenchChoice(nodeIndex, choiceIndex), 21);
            local += 62f + 10f;

            choiceRect.offsetMin = new Vector2(8f, -(choiceTop + local));
            choiceRect.offsetMax = new Vector2(-8f, -choiceTop);
            _workbenchChoiceBands.Add(new WorkbenchChoiceBand
            {
                NodeIndex = nodeIndex,
                ChoiceIndex = choiceIndex,
                Top = _workbenchChoiceBaseTop + choiceTop,
                Height = local
            });
            return choiceTop + local + 8f;
        }

        private static string EndingPreview(StoryDraftEnding ending)
        {
            if (ending == null) return string.Empty;
            var title = (ending.Title ?? string.Empty).Trim();
            if (title.Length > 0)
            {
                return title.Length > 12 ? title.Substring(0, 12) + "…" : title;
            }

            var say = (ending.Say ?? string.Empty).Trim();
            if (say.Length > 0)
            {
                return say.Length > 8 ? say.Substring(0, 8) + "…" : say;
            }

            var text = (ending.Text ?? string.Empty).Trim();
            var newline = text.IndexOf('\n');
            if (newline >= 0) text = text.Substring(0, newline).Trim();
            if (text.Length > 0)
            {
                return text.Length > 8 ? text.Substring(0, 8) + "…" : text;
            }

            return string.IsNullOrEmpty(ending.Id) ? "结局" : ending.Id;
        }

        private float BuildWorkbenchEndingCard(int index, float y)
        {
            if (index < 0 || index >= _workbenchDraft.Endings.Count) return y;
            var ending = _workbenchDraft.Endings[index];
            if (ending == null) return y;
            var expanded = _workbenchEndingExpanded.Contains(ending.Id ?? string.Empty);
            var font = _workbenchFont();
            var summary = (expanded ? "▾ " : "▸ ") + "结局 " + (ending.Id ?? string.Empty)
                + " · " + EndingPreview(ending);
            var card = WbCreateCard(_workbenchContent, "WbEndingCard_" + index, y, 0f,
                new Color(0.085f, 0.10f, 0.14f, 1f));
            var cardIndex = index;
            CreateWorkbenchDragHandle(card, "WbEndingDrag_" + index, 2, -1, index, 14f, 16f, 54f, 52f);
            var idLabel = WbStretchLabel(card, "WbEndingIdLabel_" + index,
                "结局 id：" + (ending.Id ?? string.Empty) + "（只读）", 19, font, 4f, 24f, 80f, 280f);
            idLabel.color = new Color(0.78f, 0.84f, 0.97f, 1f);
            WbStretchButton(card, "WbEndingToggle_" + index, summary, 28f, 52f, 80f, 280f,
                new Color(0.10f, 0.13f, 0.19f, 0.96f), font,
                () => ToggleWorkbenchEnding(ending.Id), TextAnchor.MiddleLeft, 22);
            WbNeutralButtonRight(card, "WbEndingUp_" + index, "↑", 184f, 10f, 76f, 64f,
                () => MoveWorkbenchEnding(cardIndex, -1), 24);
            WbNeutralButtonRight(card, "WbEndingDown_" + index, "↓", 100f, 10f, 76f, 64f,
                () => MoveWorkbenchEnding(cardIndex, 1), 24);
            WbNeutralButtonRight(card, "WbEndingDelete_" + index, "删除", 16f, 10f, 76f, 64f,
                () => RequestDeleteWorkbenchEnding(cardIndex), 20);

            var height = 94f;
            if (expanded)
            {
                var cursor = 96f;
                WbStretchLabel(card, "WbEndingTitleTitle_" + index, "标题", 19, font, cursor, 28f, 20f, 20f)
                    .color = new Color(0.60f, 0.68f, 0.82f, 1f);
                cursor += 30f;
                RegisterWorkbenchTextInput(WbInput(card, "WbEndingTitle_" + index, ending.Title ?? string.Empty,
                    23, false, cursor, 66f, 20f, 20f,
                    v => SetWorkbenchEndingField(cardIndex, 1, v), v => SetWorkbenchEndingField(cardIndex, 1, v)));
                cursor += 78f;

                WbStretchLabel(card, "WbEndingExprTitle_" + index, "表情（闪一下）", 19, font, cursor, 28f, 20f, 20f)
                    .color = new Color(0.60f, 0.68f, 0.82f, 1f);
                cursor += 30f;
                WbPickerButton(card, "WbEndingExpr_" + index, ChoiceExprDisplay(ending.Expr), cursor, 64f,
                    20f, 20f, () => ShowWorkbenchExprPicker(-1, cardIndex, -1), 22);
                cursor += 76f;

                WbStretchLabel(card, "WbEndingSayTitle_" + index, "台词", 19, font, cursor, 28f, 20f, 20f)
                    .color = new Color(0.60f, 0.68f, 0.82f, 1f);
                cursor += 30f;
                RegisterWorkbenchTextInput(WbInput(card, "WbEndingSay_" + index, ending.Say ?? string.Empty,
                    23, false, cursor, 66f, 20f, 20f,
                    v => SetWorkbenchEndingField(cardIndex, 4, v), v => SetWorkbenchEndingField(cardIndex, 4, v)));
                cursor += 78f;

                WbStretchLabel(card, "WbEndingTextTitle_" + index, "正文", 19, font, cursor, 28f, 20f, 20f)
                    .color = new Color(0.60f, 0.68f, 0.82f, 1f);
                cursor += 30f;
                RegisterWorkbenchTextInput(WbInput(card, "WbEndingText_" + index, ending.Text ?? string.Empty,
                    23, true, cursor, 150f, 20f, 20f,
                    v => SetWorkbenchEndingField(cardIndex, 3, v), v => SetWorkbenchEndingField(cardIndex, 3, v)));
                cursor += 162f;
                height = cursor;
            }

            var rect = (RectTransform)card.transform;
            rect.offsetMin = new Vector2(24f, -(y + height));
            rect.offsetMax = new Vector2(-24f, -y);
            _workbenchEndingRects.Add(rect);
            _workbenchEndingTops.Add(y);
            _workbenchEndingHeights.Add(height);
            return y + height + WbCardGap;
        }
    }
}
