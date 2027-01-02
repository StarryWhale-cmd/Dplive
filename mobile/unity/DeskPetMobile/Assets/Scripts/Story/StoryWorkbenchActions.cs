using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using DeskPet.UI;

namespace DeskPet.Story
{
    public sealed partial class StoryView
    {
        /// <summary>手机端可见竖向滑杆：轨道 + 滑块，绑定 ScrollRect.verticalScrollbar；右侧由调用方预留宽度。</summary>
        private Scrollbar CreateVerticalScrollbar(ScrollRect scroll, RectTransform parent, float width,
            float rightInset, float topInset, float bottomInset)
        {
            if (scroll == null || parent == null) return null;
            var go = new GameObject("VerticalScrollbar", typeof(RectTransform), typeof(Image), typeof(Scrollbar));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = new Vector2(1f, 0f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(1f, 0.5f);
            rect.sizeDelta = new Vector2(width, -(topInset + bottomInset));
            rect.anchoredPosition = new Vector2(-rightInset, (bottomInset - topInset) * 0.5f);
            var track = go.GetComponent<Image>();
            track.sprite = UiSprites.RoundedRect(12, 2);
            track.type = Image.Type.Sliced;
            track.color = new Color(0.14f, 0.18f, 0.26f, 0.92f);
            track.raycastTarget = true;

            var slideGo = new GameObject("Sliding Area", typeof(RectTransform));
            slideGo.transform.SetParent(go.transform, false);
            var slideRect = (RectTransform)slideGo.transform;
            slideRect.anchorMin = Vector2.zero;
            slideRect.anchorMax = Vector2.one;
            slideRect.offsetMin = new Vector2(4f, 4f);
            slideRect.offsetMax = new Vector2(-4f, -4f);

            var handleGo = new GameObject("Handle", typeof(RectTransform), typeof(Image));
            handleGo.transform.SetParent(slideGo.transform, false);
            var handleRect = (RectTransform)handleGo.transform;
            handleRect.anchorMin = Vector2.zero;
            handleRect.anchorMax = Vector2.one;
            handleRect.offsetMin = Vector2.zero;
            handleRect.offsetMax = Vector2.zero;
            var handle = handleGo.GetComponent<Image>();
            handle.sprite = UiSprites.RoundedRect(10, 2);
            handle.type = Image.Type.Sliced;
            handle.color = new Color(0.54f, 0.64f, 0.82f, 0.96f);
            handle.raycastTarget = true;

            var bar = go.GetComponent<Scrollbar>();
            bar.handleRect = handleRect;
            bar.targetGraphic = handle;
            bar.direction = Scrollbar.Direction.BottomToTop;
            bar.transition = Selectable.Transition.ColorTint;
            bar.navigation = new Navigation { mode = Navigation.Mode.None };
            scroll.verticalScrollbar = bar;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            return bar;
        }

        private void RefreshVisibleScrollbar(ScrollRect scroll)
        {
            if (scroll == null || scroll.verticalScrollbar == null) return;
            Canvas.ForceUpdateCanvases();
            var content = scroll.content;
            var viewport = scroll.viewport;
            if (content == null || viewport == null)
            {
                scroll.verticalScrollbar.gameObject.SetActive(false);
                return;
            }
            var contentHeight = content.rect.height;
            var viewHeight = viewport.rect.height;
            var needed = contentHeight > viewHeight + 0.5f;
            scroll.verticalScrollbar.gameObject.SetActive(needed);
            if (!needed) return;
            scroll.verticalScrollbar.size = Mathf.Clamp01(viewHeight / contentHeight);
            scroll.verticalScrollbar.value = Mathf.Clamp01(scroll.verticalNormalizedPosition);
        }

        private string NodePreview(StoryDraftNode node)
        {
            if (node == null || node.Pages == null || node.Pages.Count == 0) return "（空）";
            for (var i = 0; i < node.Pages.Count; i++)
            {
                var raw = node.Pages[i] ?? string.Empty;
                var idx = raw.IndexOf('\n');
                var line = (idx >= 0 ? raw.Substring(0, idx) : raw).Trim();
                if (line.Length > 0)
                {
                    return line.Length > 8 ? line.Substring(0, 8) + "…" : line;
                }
            }
            return "（空）";
        }

        private string ExprDisplay(bool has, string expr)
        {
            if (!has) return "— 沿用上一个 —";
            if (string.IsNullOrEmpty(expr)) return "清除表情";
            if (StoryPresetSupport.IsPresetRaw(expr))
            {
                var name = StoryPresetSupport.NameFromRaw(expr);
                if (WorkbenchPresetNames().Contains(name)) return "预设 · " + name;
                return "（当前）" + expr;
            }
            return expr;
        }

        private List<string> WorkbenchPresetNames()
        {
            var modelId = StoryPresetSupport.CurrentModelId(_modelHost);
            var paramIds = StoryPresetSupport.CurrentParamIds(_modelHost);
            return StoryPresetSupport.AvailableNames(modelId, paramIds);
        }

        private string ChoiceExprDisplay(string expr)
        {
            if (string.IsNullOrEmpty(expr)) return "无（不闪）";
            if (StoryPresetSupport.IsPresetRaw(expr))
            {
                var name = StoryPresetSupport.NameFromRaw(expr);
                if (WorkbenchPresetNames().Contains(name)) return "预设 · " + name;
                return "（当前）" + expr;
            }
            return expr;
        }

        private string BgDisplay(bool has, string bg)
        {
            if (!has) return "— 沿用上一张 —";
            if (string.IsNullOrEmpty(bg)) return "清除场景图";
            return bg;
        }

        private string NextDisplay(bool has, string next)
        {
            if (!has || string.IsNullOrEmpty(next)) return "自动（顺序接下一段）";
            if (next == "end") return "默认结局（end）";
            if (next.StartsWith("end:", StringComparison.Ordinal)) return "结局：" + next.Substring(4);
            return "段：" + next;
        }

        private string ChoiceNextDisplay(string next)
        {
            if (string.IsNullOrEmpty(next)) return "（未设置）";
            if (next == "end") return "默认结局（end）";
            if (next.StartsWith("end:", StringComparison.Ordinal)) return "结局：" + next.Substring(4);
            return "段：" + next;
        }

        private void MarkWorkbenchDirty()
        {
            _workbenchDirty = true;
            _workbenchToastMessage = string.Empty;
            _workbenchToastUntil = 0f;
            RefreshWorkbenchHeaderInfo();
        }

        private void ScheduleWorkbenchValidation()
        {
            _workbenchValidationPending = true;
            _workbenchValidationAt = Time.unscaledTime + 0.18f;
        }

        private void ValidateWorkbenchNow()
        {
            if (_workbenchDraft == null) return;
            _workbenchValidationPending = false;
            _workbenchLastValidation = StoryDraftValidator.Validate(_workbenchDraft);
            RefreshWorkbenchStatus();
        }

        private void RefreshWorkbenchStatus()
        {
            if (_workbenchStatusText == null) return;
            if (!string.IsNullOrEmpty(_workbenchToastMessage) && Time.unscaledTime < _workbenchToastUntil)
            {
                _workbenchStatusText.text = _workbenchToastMessage;
                _workbenchStatusText.color = new Color(0.95f, 0.80f, 0.42f, 1f);
                return;
            }
            _workbenchToastMessage = string.Empty;
            var ok = _workbenchLastValidation != null && _workbenchLastValidation.Ok;
            _workbenchStatusText.text = ok
                ? "✓ 格式正确，可以保存"
                : "✗ " + (_workbenchLastValidation != null ? _workbenchLastValidation.Error : "等待校验");
            _workbenchStatusText.color = ok
                ? new Color(0.52f, 0.86f, 0.62f, 1f)
                : new Color(0.96f, 0.52f, 0.46f, 1f);
        }

        private void RefreshWorkbenchHeaderInfo()
        {
            if (_workbenchInfoText == null) return;
            var unsaved = _workbenchDirty || (_workbenchCopy && !_workbenchSavedThisSession);
            var state = unsaved ? "·未保存" : "·已保存";
            if (_workbenchIsNewDraft)
            {
                _workbenchInfoText.text = "新草稿" + state;
            }
            else if (_workbenchCopy)
            {
                var sourceTitle = string.IsNullOrEmpty(_workbenchSourceTitle)
                    ? "未命名章节" : _workbenchSourceTitle;
                _workbenchInfoText.text = (_workbenchFromBuiltin
                    ? "基于内置「" + sourceTitle + "」的副本（保存为自定义，不改内置）"
                    : "基于用户故事「" + sourceTitle + "」的副本（保存为自定义，不改原件）") + state;
            }
            else
            {
                var currentTitle = _workbenchDraft != null ? _workbenchDraft.Title : string.Empty;
                _workbenchInfoText.text = "自定义章节「" + (string.IsNullOrEmpty(currentTitle) ? "我的章节" : currentTitle)
                    + "」" + state;
            }
            var all = WorkbenchAllExpanded();
            var toggle = _workbenchRoot != null ? FindWorkbenchButton("WbToggleAll") : null;
            if (toggle != null)
            {
                var label = toggle.GetComponentInChildren<Text>(true);
                if (label != null) label.text = all ? "折叠全部" : "展开全部";
            }
        }

        private bool WorkbenchAllExpanded()
        {
            if (_workbenchDraft == null) return false;
            var any = false;
            for (var i = 0; i < _workbenchDraft.Nodes.Count; i++)
            {
                any = true;
                if (!_workbenchExpanded.Contains(_workbenchDraft.Nodes[i].Id ?? string.Empty))
                {
                    return false;
                }
            }

            for (var i = 0; i < _workbenchDraft.Endings.Count; i++)
            {
                any = true;
                if (!_workbenchEndingExpanded.Contains(_workbenchDraft.Endings[i].Id ?? string.Empty))
                {
                    return false;
                }
            }

            return any;
        }

        private void ToggleWorkbenchExpandAll()
        {
            if (_workbenchDraft == null) return;
            var all = WorkbenchAllExpanded();
            _workbenchExpanded.Clear();
            _workbenchEndingExpanded.Clear();
            if (!all)
            {
                for (var i = 0; i < _workbenchDraft.Nodes.Count; i++)
                {
                    _workbenchExpanded.Add(_workbenchDraft.Nodes[i].Id ?? string.Empty);
                }

                for (var i = 0; i < _workbenchDraft.Endings.Count; i++)
                {
                    _workbenchEndingExpanded.Add(_workbenchDraft.Endings[i].Id ?? string.Empty);
                }
            }
            RebuildWorkbenchCards(true);
        }

        private void ToggleWorkbenchNode(string id)
        {
            if (string.IsNullOrEmpty(id)) return;
            if (!_workbenchExpanded.Remove(id)) _workbenchExpanded.Add(id);
            RebuildWorkbenchCards(true);
        }

        private void ToggleWorkbenchEnding(string id)
        {
            if (string.IsNullOrEmpty(id)) return;
            if (!_workbenchEndingExpanded.Remove(id)) _workbenchEndingExpanded.Add(id);
            RebuildWorkbenchCards(true);
        }

        private void AddWorkbenchNode()
        {
            if (_workbenchDraft == null) return;
            PushWorkbenchUndo();
            var id = StoryDraftConverter.NextNodeId(_workbenchDraft);
            _workbenchDraft.Nodes.Add(new StoryDraftNode { Id = id, Pages = new List<string> { string.Empty } });
            _workbenchExpanded.Add(id);
            MarkWorkbenchDirty();
            ValidateWorkbenchNow();
            RebuildWorkbenchCards(true);
            Debug.Log("CI_WORKBENCH addNode id=" + id);
        }

        private void CopyWorkbenchNode(int index)
        {
            if (_workbenchDraft == null || index < 0 || index >= _workbenchDraft.Nodes.Count) return;
            PushWorkbenchUndo();
            var newId = StoryDraftConverter.NextNodeId(_workbenchDraft);
            var copy = StoryDraftConverter.CopyNode(_workbenchDraft.Nodes[index], newId);
            _workbenchDraft.Nodes.Insert(index + 1, copy);
            _workbenchExpanded.Add(newId);
            MarkWorkbenchDirty();
            ValidateWorkbenchNow();
            RebuildWorkbenchCards(true);
        }

        private void MoveWorkbenchNode(int index, int delta)
        {
            if (_workbenchDraft == null) return;
            var target = index + delta;
            if (index < 0 || index >= _workbenchDraft.Nodes.Count || target < 0 || target >= _workbenchDraft.Nodes.Count) return;
            PushWorkbenchUndo();
            var item = _workbenchDraft.Nodes[index];
            _workbenchDraft.Nodes.RemoveAt(index);
            _workbenchDraft.Nodes.Insert(target, item);
            MarkWorkbenchDirty();
            ValidateWorkbenchNow();
            RebuildWorkbenchCards(true);
        }

        private void RequestDeleteWorkbenchNode(int index)
        {
            if (_workbenchDraft == null || index < 0 || index >= _workbenchDraft.Nodes.Count) return;
            var node = _workbenchDraft.Nodes[index];
            ShowWorkbenchConfirm("删除段落", "确定删除段「" + (node != null ? node.Id : "?")
                + "」？\n引用它的位置不会自动修改，会由校验提示。", "删除", () =>
                {
                    if (_workbenchDraft != null && index < _workbenchDraft.Nodes.Count)
                    {
                        PushWorkbenchUndo();
                        var removed = _workbenchDraft.Nodes[index];
                        _workbenchDraft.Nodes.RemoveAt(index);
                        if (removed != null) _workbenchExpanded.Remove(removed.Id ?? string.Empty);
                        MarkWorkbenchDirty();
                        ValidateWorkbenchNow();
                        RebuildWorkbenchCards(true);
                    }
                });
        }

        private void AddWorkbenchPage(int index)
        {
            if (_workbenchDraft == null || index < 0 || index >= _workbenchDraft.Nodes.Count) return;
            PushWorkbenchUndo();
            _workbenchDraft.Nodes[index].Pages.Add(string.Empty);
            MarkWorkbenchDirty();
            ValidateWorkbenchNow();
            RebuildWorkbenchCards(true);
        }

        private void DeleteWorkbenchPage(int nodeIndex, int pageIndex)
        {
            if (_workbenchDraft == null || nodeIndex < 0 || nodeIndex >= _workbenchDraft.Nodes.Count) return;
            var node = _workbenchDraft.Nodes[nodeIndex];
            if (node.Pages.Count <= 1 || pageIndex < 0 || pageIndex >= node.Pages.Count) return;
            PushWorkbenchUndo();
            node.Pages.RemoveAt(pageIndex);
            MarkWorkbenchDirty();
            ValidateWorkbenchNow();
            RebuildWorkbenchCards(true);
        }

        private void AddWorkbenchChoice(int nodeIndex)
        {
            if (_workbenchDraft == null || nodeIndex < 0 || nodeIndex >= _workbenchDraft.Nodes.Count) return;
            var node = _workbenchDraft.Nodes[nodeIndex];
            PushWorkbenchUndo();
            var choice = StoryDraftConverter.NewChoice(_workbenchDraft, nodeIndex, node.Choices.Count + 1);
            node.Choices.Add(choice);
            node.HasNext = false;
            node.Next = string.Empty;
            MarkWorkbenchDirty();
            ValidateWorkbenchNow();
            RebuildWorkbenchCards(true);
        }

        private void RequestDeleteWorkbenchChoice(int nodeIndex, int choiceIndex)
        {
            if (_workbenchDraft == null || nodeIndex < 0 || nodeIndex >= _workbenchDraft.Nodes.Count) return;
            var node = _workbenchDraft.Nodes[nodeIndex];
            if (choiceIndex < 0 || choiceIndex >= node.Choices.Count) return;
            ShowWorkbenchConfirm("删除选项", "确定删除选项 " + (choiceIndex + 1) + "？引用不会自动修改。", "删除", () =>
            {
                if (_workbenchDraft == null || nodeIndex >= _workbenchDraft.Nodes.Count) return;
                var n = _workbenchDraft.Nodes[nodeIndex];
                if (choiceIndex >= 0 && choiceIndex < n.Choices.Count)
                {
                    PushWorkbenchUndo();
                    n.Choices.RemoveAt(choiceIndex);
                    MarkWorkbenchDirty();
                    ValidateWorkbenchNow();
                    RebuildWorkbenchCards(true);
                }
            });
        }

        private void MoveWorkbenchChoice(int nodeIndex, int choiceIndex, int delta)
        {
            if (_workbenchDraft == null || nodeIndex < 0 || nodeIndex >= _workbenchDraft.Nodes.Count) return;
            var node = _workbenchDraft.Nodes[nodeIndex];
            var target = choiceIndex + delta;
            if (choiceIndex < 0 || choiceIndex >= node.Choices.Count || target < 0 || target >= node.Choices.Count) return;
            PushWorkbenchUndo();
            var choice = node.Choices[choiceIndex];
            node.Choices.RemoveAt(choiceIndex);
            node.Choices.Insert(target, choice);
            MarkWorkbenchDirty();
            ValidateWorkbenchNow();
            RebuildWorkbenchCards(true);
        }

        private void AddWorkbenchEnding()
        {
            if (_workbenchDraft == null) return;
            PushWorkbenchUndo();
            var id = StoryDraftConverter.NextEndingId(_workbenchDraft);
            _workbenchDraft.Endings.Add(new StoryDraftEnding { Id = id, Title = "结局", Text = string.Empty });
            _workbenchEndingExpanded.Add(id);
            MarkWorkbenchDirty();
            ValidateWorkbenchNow();
            RebuildWorkbenchCards(true);
        }

        private void MoveWorkbenchEnding(int index, int delta)
        {
            if (_workbenchDraft == null) return;
            var target = index + delta;
            if (index < 0 || index >= _workbenchDraft.Endings.Count || target < 0 || target >= _workbenchDraft.Endings.Count) return;
            PushWorkbenchUndo();
            var ending = _workbenchDraft.Endings[index];
            _workbenchDraft.Endings.RemoveAt(index);
            _workbenchDraft.Endings.Insert(target, ending);
            MarkWorkbenchDirty();
            ValidateWorkbenchNow();
            RebuildWorkbenchCards(true);
        }

        private void RequestDeleteWorkbenchEnding(int index)
        {
            if (_workbenchDraft == null || index < 0 || index >= _workbenchDraft.Endings.Count) return;
            var ending = _workbenchDraft.Endings[index];
            ShowWorkbenchConfirm("删除结局", "确定删除结局「" + (ending != null ? ending.Id : "?")
                + "」？\n引用它的位置不会自动修改，会由校验提示。", "删除", () =>
                {
                    if (_workbenchDraft != null && index < _workbenchDraft.Endings.Count)
                    {
                        PushWorkbenchUndo();
                        var removed = _workbenchDraft.Endings[index];
                        _workbenchDraft.Endings.RemoveAt(index);
                        if (removed != null)
                        {
                            _workbenchEndingExpanded.Remove(removed.Id ?? string.Empty);
                        }
                        MarkWorkbenchDirty();
                        ValidateWorkbenchNow();
                        RebuildWorkbenchCards(true);
                    }
                });
        }

        private void SetWorkbenchGoodAtText(string raw)
        {
            if (_workbenchDraft == null) return;
            var text = (raw ?? string.Empty).Trim();
            bool hasGoodAt;
            int value = 0;
            if (text.Length == 0)
            {
                hasGoodAt = false;
            }
            else
            {
                if (!int.TryParse(text, out value)) return;
                hasGoodAt = true;
            }
            if (_workbenchDraft.HasGoodAt == hasGoodAt
                && (!hasGoodAt || _workbenchDraft.GoodAt == value))
            {
                return;
            }
            PushWorkbenchUndoForNumeric("WbGoodAtInput");
            _workbenchDraft.HasGoodAt = hasGoodAt;
            if (hasGoodAt) _workbenchDraft.GoodAt = value;
            MarkWorkbenchDirty();
        }

        private void StepWorkbenchGoodAt(int delta)
        {
            if (_workbenchDraft == null) return;
            PushWorkbenchUndo();
            if (!_workbenchDraft.HasGoodAt)
            {
                _workbenchDraft.HasGoodAt = true;
                _workbenchDraft.GoodAt = 9;
            }
            _workbenchDraft.GoodAt = Mathf.Clamp(_workbenchDraft.GoodAt + delta, -99, 999);
            MarkWorkbenchDirty();
            ValidateWorkbenchNow();
            RebuildWorkbenchCards(true);
        }

        private void SetWorkbenchChoiceField(int nodeIndex, int choiceIndex, int field, string value)
        {
            if (_workbenchDraft == null || nodeIndex < 0 || nodeIndex >= _workbenchDraft.Nodes.Count) return;
            var node = _workbenchDraft.Nodes[nodeIndex];
            if (choiceIndex < 0 || choiceIndex >= node.Choices.Count) return;
            var choice = node.Choices[choiceIndex];
            if (field == 0) choice.Label = value ?? string.Empty;
            else if (field == 2) choice.Say = value ?? string.Empty;
            MarkWorkbenchDirty();
        }

        private void StepWorkbenchChoiceBond(int nodeIndex, int choiceIndex, int delta)
        {
            if (_workbenchDraft == null || nodeIndex < 0 || nodeIndex >= _workbenchDraft.Nodes.Count) return;
            var node = _workbenchDraft.Nodes[nodeIndex];
            if (choiceIndex < 0 || choiceIndex >= node.Choices.Count) return;
            PushWorkbenchUndo();
            node.Choices[choiceIndex].Bond += delta;
            MarkWorkbenchDirty();
            ValidateWorkbenchNow();
            RebuildWorkbenchCards(true);
        }

        private void SetWorkbenchChoiceBondText(int nodeIndex, int choiceIndex, string raw)
        {
            if (_workbenchDraft == null || nodeIndex < 0 || nodeIndex >= _workbenchDraft.Nodes.Count) return;
            var node = _workbenchDraft.Nodes[nodeIndex];
            if (choiceIndex < 0 || choiceIndex >= node.Choices.Count) return;
            int value;
            if (!int.TryParse((raw ?? string.Empty).Trim(), out value)) return;
            if (node.Choices[choiceIndex].Bond == value) return;
            PushWorkbenchUndoForNumeric("WbChoiceBond_" + nodeIndex + "_" + choiceIndex);
            node.Choices[choiceIndex].Bond = value;
            MarkWorkbenchDirty();
            ValidateWorkbenchNow();
        }

        private void SetWorkbenchEndingField(int index, int field, string value)
        {
            if (_workbenchDraft == null || index < 0 || index >= _workbenchDraft.Endings.Count) return;
            var ending = _workbenchDraft.Endings[index];
            if (ending == null) return;
            if (field == 0) ending.Id = value ?? string.Empty;
            else if (field == 1) ending.Title = value ?? string.Empty;
            else if (field == 3) ending.Text = value ?? string.Empty;
            else if (field == 4) ending.Say = value ?? string.Empty;
            MarkWorkbenchDirty();
        }

        private InputField WorkbenchToolbarInput()
        {
            if (_workbenchToolbarInput != null && IsWorkbenchTextInput(_workbenchToolbarInput))
            {
                return _workbenchToolbarInput;
            }
            return null;
        }

        private bool TryGetWorkbenchCachedSelection(InputField input, out int anchor, out int focus)
        {
            anchor = 0;
            focus = 0;
            if (input == null) return false;
            var length = input.text != null ? input.text.Length : 0;
            WorkbenchInputSelection selection;
            if (_workbenchInputSelections.TryGetValue(input, out selection))
            {
                anchor = Mathf.Clamp(selection.Anchor, 0, length);
                focus = Mathf.Clamp(selection.Focus, 0, length);
                return true;
            }
            anchor = Mathf.Clamp(input.selectionAnchorPosition, 0, length);
            focus = Mathf.Clamp(input.selectionFocusPosition, 0, length);
            return true;
        }

        private void SetWorkbenchToolbarResult(InputField input, string next, int anchor, int focus)
        {
            if (input == null) return;
            _workbenchSuppressTextUndo = true;
            input.text = next ?? string.Empty;
            _workbenchSuppressTextUndo = false;
            input.caretPosition = Mathf.Clamp(focus, 0, input.text != null ? input.text.Length : 0);
            input.selectionAnchorPosition = Mathf.Clamp(anchor, 0, input.text != null ? input.text.Length : 0);
            input.selectionFocusPosition = Mathf.Clamp(focus, 0, input.text != null ? input.text.Length : 0);
            input.ForceLabelUpdate();
            RememberWorkbenchInputSelection(input, anchor, focus, focus);
            if (input == _workbenchTitleInput) RefreshWorkbenchHeaderInfo();
        }

        private bool ReplaceWorkbenchToolbarSelection(string replacement, string action)
        {
            var input = WorkbenchToolbarInput();
            if (input == null) return false;
            var text = input.text ?? string.Empty;
            int anchor, focus;
            TryGetWorkbenchCachedSelection(input, out anchor, out focus);
            var start = Mathf.Clamp(Mathf.Min(anchor, focus), 0, text.Length);
            var end = Mathf.Clamp(Mathf.Max(anchor, focus), 0, text.Length);
            replacement = replacement ?? string.Empty;
            var next = text.Substring(0, start) + replacement + text.Substring(end);
            var caret = Mathf.Clamp(start + replacement.Length, 0, next.Length);
            PushWorkbenchUndo();
            SetWorkbenchToolbarResult(input, next, caret, caret);
            MarkWorkbenchDirty();
            ValidateWorkbenchNow();
            Debug.Log("CI_WORKBENCH_TOOLBAR action=" + action + " name=" + input.name
                + " start=" + start + " end=" + end + " caret=" + caret + " len=" + next.Length);
            return true;
        }

        private void InsertWorkbenchQuoteAtToolbar()
        {
            var input = WorkbenchToolbarInput();
            if (input == null) return;
            var text = input.text ?? string.Empty;
            int anchor, focus;
            TryGetWorkbenchCachedSelection(input, out anchor, out focus);
            string next;
            int s, e;
            if (!StoryDraftQuotes.Apply(text, anchor, focus, out next, out s, out e)) return;
            PushWorkbenchUndo();
            SetWorkbenchToolbarResult(input, next, s, e);
            MarkWorkbenchDirty();
            ValidateWorkbenchNow();
            Debug.Log("CI_WORKBENCH_TOOLBAR action=quote name=" + input.name
                + " anchor=" + anchor + " focus=" + focus + " s=" + s + " e=" + e + " len=" + next.Length);
        }

        private void CopyWorkbenchToolbarSelection()
        {
            var input = WorkbenchToolbarInput();
            if (input == null) return;
            var text = input.text ?? string.Empty;
            int anchor, focus;
            TryGetWorkbenchCachedSelection(input, out anchor, out focus);
            var start = Mathf.Clamp(Mathf.Min(anchor, focus), 0, text.Length);
            var end = Mathf.Clamp(Mathf.Max(anchor, focus), 0, text.Length);
            if (end <= start) return;
            var selected = text.Substring(start, end - start);
            DeskPet.UiClipboard.Copy(selected);
            _workbenchToastMessage = "已复制";
            _workbenchToastUntil = Time.unscaledTime + 1.2f;
            RefreshWorkbenchStatus();
            Debug.Log("CI_WORKBENCH_TOOLBAR action=copy name=" + input.name + " len=" + selected.Length);
        }

        private void CutWorkbenchToolbarSelection()
        {
            var input = WorkbenchToolbarInput();
            if (input == null) return;
            var text = input.text ?? string.Empty;
            int anchor, focus;
            TryGetWorkbenchCachedSelection(input, out anchor, out focus);
            var start = Mathf.Clamp(Mathf.Min(anchor, focus), 0, text.Length);
            var end = Mathf.Clamp(Mathf.Max(anchor, focus), 0, text.Length);
            if (end <= start) return;
            var selected = text.Substring(start, end - start);
            DeskPet.UiClipboard.Copy(selected);
            if (ReplaceWorkbenchToolbarSelection(string.Empty, "cut") && !string.IsNullOrEmpty(selected))
            {
                _workbenchToastMessage = "已剪切";
                _workbenchToastUntil = Time.unscaledTime + 1.2f;
                RefreshWorkbenchStatus();
            }
        }

        private void PasteWorkbenchToolbarSelection()
        {
            var clip = DeskPet.UiClipboard.Paste();
            if (string.IsNullOrEmpty(clip)) return;
            if (ReplaceWorkbenchToolbarSelection(clip, "paste"))
            {
                _workbenchToastMessage = "已粘贴";
                _workbenchToastUntil = Time.unscaledTime + 1.2f;
                RefreshWorkbenchStatus();
            }
        }

        private void DismissWorkbenchKeyboard()
        {
            var input = WorkbenchToolbarInput();
            if (input != null)
            {
                RememberWorkbenchInputSelection(input);
                input.DeactivateInputField();
            }
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
            _workbenchToolbarInput = null;
            UpdateWorkbenchToolbarVisual();
        }

        private void StepWorkbenchNodeNextValue(int nodeIndex, string value)
        {
            if (_workbenchDraft == null || nodeIndex < 0 || nodeIndex >= _workbenchDraft.Nodes.Count) return;
            PushWorkbenchUndo();
            var node = _workbenchDraft.Nodes[nodeIndex];
            node.HasNext = !string.IsNullOrEmpty(value);
            node.Next = value ?? string.Empty;
            MarkWorkbenchDirty();
            ValidateWorkbenchNow();
            RebuildWorkbenchCards(true);
        }

        private void SetWorkbenchChoiceNextValue(int nodeIndex, int choiceIndex, string value)
        {
            if (_workbenchDraft == null || nodeIndex < 0 || nodeIndex >= _workbenchDraft.Nodes.Count) return;
            var node = _workbenchDraft.Nodes[nodeIndex];
            if (choiceIndex < 0 || choiceIndex >= node.Choices.Count) return;
            PushWorkbenchUndo();
            node.Choices[choiceIndex].Next = value ?? string.Empty;
            MarkWorkbenchDirty();
            ValidateWorkbenchNow();
            RebuildWorkbenchCards(true);
        }

        private void ShowWorkbenchStartPicker()
        {
            var items = new List<WorkbenchSheetItem>();
            var used = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < _workbenchDraft.Nodes.Count; i++)
            {
                var node = _workbenchDraft.Nodes[i];
                if (node == null || string.IsNullOrEmpty(node.Id)) continue;
                used.Add(node.Id);
                var id = node.Id;
                items.Add(new WorkbenchSheetItem { Text = id + "（起始段）", OnClick = () => SetWorkbenchStart(id) });
            }
            if (!string.IsNullOrEmpty(_workbenchDraft.Start) && !used.Contains(_workbenchDraft.Start))
            {
                var missing = _workbenchDraft.Start;
                items.Insert(0, new WorkbenchSheetItem
                {
                    Text = "（当前）缺失段：" + missing,
                    OnClick = () => SetWorkbenchStart(missing)
                });
            }
            ShowWorkbenchSheet("起始段", items);
        }

        private void SetWorkbenchStart(string id)
        {
            if (_workbenchDraft == null) return;
            PushWorkbenchUndo();
            _workbenchDraft.Start = id ?? string.Empty;
            MarkWorkbenchDirty();
            ValidateWorkbenchNow();
            RebuildWorkbenchCards(true);
        }

        private void ShowWorkbenchExprPicker(int nodeIndex, int endingIndex, int choiceIndex)
        {
            var items = new List<WorkbenchSheetItem>();
            var nodeKeep = endingIndex < 0 && nodeIndex >= 0 && choiceIndex < 0;
            if (nodeKeep)
            {
                items.Add(new WorkbenchSheetItem { Text = "— 沿用上一个 —", OnClick = () => SetWorkbenchExpr(nodeIndex, endingIndex, choiceIndex, false, string.Empty) });
                items.Add(new WorkbenchSheetItem { Text = "清除表情（写空串）", OnClick = () => SetWorkbenchExpr(nodeIndex, endingIndex, choiceIndex, true, string.Empty) });
            }
            else
            {
                items.Add(new WorkbenchSheetItem { Text = "无（不闪）", OnClick = () => SetWorkbenchExpr(nodeIndex, endingIndex, choiceIndex, true, string.Empty) });
            }
            var names = WorkbenchExpressionNames();
            var presetNames = WorkbenchPresetNames();
            var current = string.Empty;
            if (nodeIndex >= 0 && nodeIndex < _workbenchDraft.Nodes.Count)
            {
                if (choiceIndex >= 0 && choiceIndex < _workbenchDraft.Nodes[nodeIndex].Choices.Count)
                {
                    current = _workbenchDraft.Nodes[nodeIndex].Choices[choiceIndex].Expr ?? string.Empty;
                }
                else if (choiceIndex < 0)
                {
                    current = _workbenchDraft.Nodes[nodeIndex].Expr ?? string.Empty;
                }
            }
            else if (endingIndex >= 0 && endingIndex < _workbenchDraft.Endings.Count)
            {
                current = _workbenchDraft.Endings[endingIndex].Expr ?? string.Empty;
            }
            var currentPresent = names.Contains(current);
            if (StoryPresetSupport.IsPresetRaw(current)
                && presetNames.Contains(StoryPresetSupport.NameFromRaw(current)))
            {
                currentPresent = true;
            }
            if (!string.IsNullOrEmpty(current) && !currentPresent)
            {
                var missing = current;
                items.Add(new WorkbenchSheetItem
                {
                    Text = "（当前）" + missing,
                    OnClick = () => SetWorkbenchExpr(nodeIndex, endingIndex, choiceIndex, true, missing)
                });
            }
            for (var i = 0; i < names.Count; i++)
            {
                var name = names[i];
                items.Add(new WorkbenchSheetItem
                {
                    Text = name,
                    OnClick = () => SetWorkbenchExpr(nodeIndex, endingIndex, choiceIndex, true, name)
                });
            }
            if (presetNames.Count > 0)
            {
                items.Add(new WorkbenchSheetItem { Text = "预设（仅参数，不播动作）", OnClick = null });
                for (var i = 0; i < presetNames.Count; i++)
                {
                    var presetName = presetNames[i];
                    var raw = StoryPresetSupport.RawFromName(presetName);
                    items.Add(new WorkbenchSheetItem
                    {
                        Text = "预设 · " + presetName,
                        OnClick = () => SetWorkbenchExpr(nodeIndex, endingIndex, choiceIndex, true, raw)
                    });
                }
            }
            if (names.Count == 0 && presetNames.Count == 0)
            {
                items.Add(new WorkbenchSheetItem
                {
                    Text = nodeKeep ? "当前模型没有表情列表（只可沿用/清除/当前值）" : "当前模型没有表情或预设（只可选无/当前值）",
                    OnClick = null
                });
            }
            ShowWorkbenchSheet("表情", items);
        }

        private List<string> WorkbenchExpressionNames()
        {
            var result = new List<string>();
            var exp = StoryExpressions();
            if (exp == null) return result;
            var names = exp.Names;
            if (names == null) return result;
            for (var i = 0; i < names.Count; i++)
            {
                if (!string.IsNullOrEmpty(names[i]) && !result.Contains(names[i])) result.Add(names[i]);
            }
            return result;
        }

        private void SetWorkbenchExpr(int nodeIndex, int endingIndex, int choiceIndex, bool has, string value)
        {
            if (_workbenchDraft == null) return;
            PushWorkbenchUndo();
            if (nodeIndex >= 0 && nodeIndex < _workbenchDraft.Nodes.Count)
            {
                var node = _workbenchDraft.Nodes[nodeIndex];
                if (choiceIndex >= 0 && choiceIndex < node.Choices.Count)
                {
                    node.Choices[choiceIndex].Expr = value ?? string.Empty;
                }
                else
                {
                    node.HasExpr = has;
                    node.Expr = has ? (value ?? string.Empty) : string.Empty;
                }
            }
            else if (endingIndex >= 0 && endingIndex < _workbenchDraft.Endings.Count)
            {
                _workbenchDraft.Endings[endingIndex].Expr = has ? (value ?? string.Empty) : string.Empty;
            }
            MarkWorkbenchDirty();
            ValidateWorkbenchNow();
            RebuildWorkbenchCards(true);
        }

        private void ShowWorkbenchBgPicker(int nodeIndex)
        {
            if (_workbenchDraft == null || nodeIndex < 0 || nodeIndex >= _workbenchDraft.Nodes.Count) return;
            var node = _workbenchDraft.Nodes[nodeIndex];
            var items = new List<WorkbenchSheetItem>
            {
                new WorkbenchSheetItem { Text = "— 沿用上一张 —", OnClick = () => SetWorkbenchBg(nodeIndex, false, string.Empty) },
                new WorkbenchSheetItem { Text = "清除场景图（写空串）", OnClick = () => SetWorkbenchBg(nodeIndex, true, string.Empty) }
            };
            var entries = StoryImageLibrary.List();
            var foundCurrent = string.IsNullOrEmpty(node.Bg);
            for (var i = 0; i < entries.Count; i++)
            {
                if (entries[i] == null) continue;
                if (node.HasBg && string.Equals(entries[i].name, node.Bg, StringComparison.Ordinal)) foundCurrent = true;
            }
            if (node.HasBg && !string.IsNullOrEmpty(node.Bg) && !foundCurrent)
            {
                var missing = node.Bg;
                items.Add(new WorkbenchSheetItem
                {
                    Text = "（当前）缺失图：" + missing,
                    OnClick = () => SetWorkbenchBg(nodeIndex, true, missing)
                });
            }
            for (var i = 0; i < entries.Count; i++)
            {
                if (entries[i] == null) continue;
                var name = entries[i].name;
                items.Add(new WorkbenchSheetItem
                {
                    Text = name,
                    ThumbId = entries[i].id,
                    OnClick = () => SetWorkbenchBg(nodeIndex, true, name)
                });
            }
            if (entries.Count == 0)
            {
                items.Add(new WorkbenchSheetItem { Text = "图片库为空：点顶部「图片库」导入场景图", OnClick = OpenWorkbenchImageLibrary });
            }
            ShowWorkbenchSheet("场景图", items);
        }

        private void SetWorkbenchBg(int nodeIndex, bool has, string value)
        {
            if (_workbenchDraft == null || nodeIndex < 0 || nodeIndex >= _workbenchDraft.Nodes.Count) return;
            PushWorkbenchUndo();
            var node = _workbenchDraft.Nodes[nodeIndex];
            node.HasBg = has;
            node.Bg = has ? (value ?? string.Empty) : string.Empty;
            MarkWorkbenchDirty();
            ValidateWorkbenchNow();
            RebuildWorkbenchCards(true);
        }

        private void ShowWorkbenchNextPicker(int nodeIndex, int choiceIndex)
        {
            if (_workbenchDraft == null) return;
            var items = new List<WorkbenchSheetItem>();
            var node = nodeIndex >= 0 && nodeIndex < _workbenchDraft.Nodes.Count
                ? _workbenchDraft.Nodes[nodeIndex] : null;
            if (choiceIndex < 0)
            {
                items.Add(new WorkbenchSheetItem { Text = "自动（顺序接下一段）", OnClick = () => StepWorkbenchNodeNextValue(nodeIndex, string.Empty) });
            }
            var currentNodeId = node != null ? node.Id : string.Empty;
            var currentNext = choiceIndex >= 0 && node != null && choiceIndex < node.Choices.Count
                ? node.Choices[choiceIndex].Next : (node != null ? node.Next : string.Empty);
            if (!string.IsNullOrEmpty(currentNext) && !IsWorkbenchNextValid(currentNext))
            {
                var missing = currentNext;
                items.Add(new WorkbenchSheetItem
                {
                    Text = "（当前）缺失引用：" + missing,
                    OnClick = () => SetWorkbenchNext(nodeIndex, choiceIndex, missing)
                });
            }
            for (var i = 0; i < _workbenchDraft.Nodes.Count; i++)
            {
                var target = _workbenchDraft.Nodes[i];
                if (target == null || string.IsNullOrEmpty(target.Id)) continue;
                if (!string.IsNullOrEmpty(currentNodeId) && target.Id == currentNodeId && choiceIndex < 0) continue;
                var id = target.Id;
                items.Add(new WorkbenchSheetItem { Text = "段：" + id, OnClick = () => SetWorkbenchNext(nodeIndex, choiceIndex, id) });
            }
            for (var i = 0; i < _workbenchDraft.Endings.Count; i++)
            {
                var ending = _workbenchDraft.Endings[i];
                if (ending == null || string.IsNullOrEmpty(ending.Id)) continue;
                var value = "end:" + ending.Id;
                items.Add(new WorkbenchSheetItem
                {
                    Text = "结局：" + ending.Id,
                    OnClick = () => SetWorkbenchNext(nodeIndex, choiceIndex, value)
                });
            }
            items.Add(new WorkbenchSheetItem { Text = "默认结局（end）", OnClick = () => SetWorkbenchNext(nodeIndex, choiceIndex, "end") });
            ShowWorkbenchSheet(choiceIndex >= 0 ? "选项去往" : "下一段", items);
        }

        private bool IsWorkbenchNextValid(string next)
        {
            if (string.IsNullOrEmpty(next)) return true;
            if (next == "end") return true;
            if (next.StartsWith("end:", StringComparison.Ordinal))
            {
                var endingId = next.Substring(4);
                for (var i = 0; i < _workbenchDraft.Endings.Count; i++)
                {
                    if (_workbenchDraft.Endings[i] != null && _workbenchDraft.Endings[i].Id == endingId) return true;
                }
                return false;
            }
            for (var i = 0; i < _workbenchDraft.Nodes.Count; i++)
            {
                if (_workbenchDraft.Nodes[i] != null && _workbenchDraft.Nodes[i].Id == next) return true;
            }
            return false;
        }

        private void SetWorkbenchNext(int nodeIndex, int choiceIndex, string value)
        {
            if (choiceIndex >= 0) SetWorkbenchChoiceNextValue(nodeIndex, choiceIndex, value);
            else StepWorkbenchNodeNextValue(nodeIndex, value);
        }

        private void ShowWorkbenchChoiceNextPicker(int nodeIndex, int choiceIndex)
        {
            ShowWorkbenchNextPicker(nodeIndex, choiceIndex);
        }

        private bool IsWorkbenchSheetOpen()
        {
            return _workbenchSheetRoot != null && _workbenchSheetRoot.activeSelf;
        }

        private void ShowWorkbenchSheet(string title, List<WorkbenchSheetItem> items)
        {
            if (!_workbenchOpen) return;
            EnsureWorkbenchSheet();
            if (_workbenchSheetRoot == null) return;
            _workbenchSheetItems.Clear();
            if (items != null) _workbenchSheetItems.AddRange(items);
            if (_workbenchSheetTitle != null) _workbenchSheetTitle.text = title ?? string.Empty;
            for (var i = _workbenchSheetContent.childCount - 1; i >= 0; i--)
            {
                DestroyObject(_workbenchSheetContent.GetChild(i).gameObject);
            }
            var y = 8f;
            for (var i = 0; i < _workbenchSheetItems.Count; i++)
            {
                var item = _workbenchSheetItems[i];
                var text = item != null ? item.Text : string.Empty;
                var action = item != null ? item.OnClick : null;
                var hasThumb = item != null && !string.IsNullOrEmpty(item.ThumbId);
                var rowHeight = item != null && item.Height > 0f ? item.Height : 82f;
                var fontSize = item != null && item.FontSize > 0 ? item.FontSize : 24;
                WbStretchButton(_workbenchSheetContent, "WbSheetOption_" + i, text, y, rowHeight,
                    hasThumb ? 120f : 20f, 20f,
                    action != null ? new Color(1f, 1f, 1f, 0.10f) : new Color(1f, 1f, 1f, 0.04f),
                    _workbenchFont(), () =>
                    {
                        CloseWorkbenchSheet();
                        if (action != null) action();
                    }, TextAnchor.MiddleLeft, fontSize);
                if (hasThumb)
                {
                    Texture2D thumbTexture;
                    if (StoryImageLibrary.TryLoadThumbnail(item.ThumbId, out thumbTexture)
                        && thumbTexture != null)
                    {
                        var thumbGo = new GameObject("WbSheetThumb_" + i, typeof(RectTransform), typeof(RawImage));
                        thumbGo.transform.SetParent(_workbenchSheetContent, false);
                        var thumbRect = (RectTransform)thumbGo.transform;
                        thumbRect.anchorMin = new Vector2(0f, 1f);
                        thumbRect.anchorMax = new Vector2(0f, 1f);
                        thumbRect.pivot = new Vector2(0f, 1f);
                        thumbRect.sizeDelta = new Vector2(66f, 66f);
                        thumbRect.anchoredPosition = new Vector2(32f, -(y + 8f));
                        thumbGo.GetComponent<RawImage>().texture = thumbTexture;
                        thumbGo.GetComponent<RawImage>().raycastTarget = false;
                    }
                }
                y += rowHeight + 8f;
            }
            _workbenchSheetContent.sizeDelta = new Vector2(0f, y + 8f);
            _workbenchSheetRoot.SetActive(true);
            _workbenchSheetRoot.transform.SetAsLastSibling();
            Canvas.ForceUpdateCanvases();
            if (_workbenchSheetScroll != null) _workbenchSheetScroll.verticalNormalizedPosition = 1f;
        }

        private void EnsureWorkbenchSheet()
        {
            if (_workbenchSheetRoot != null || _workbenchRoot == null) return;
            _workbenchSheetRoot = new GameObject("WbSheet", typeof(RectTransform), typeof(Image));
            _workbenchSheetRoot.transform.SetParent(_workbenchRoot.transform, false);
            var rootRect = (RectTransform)_workbenchSheetRoot.transform;
            rootRect.anchorMin = Vector2.zero;
            rootRect.anchorMax = Vector2.one;
            rootRect.offsetMin = Vector2.zero;
            rootRect.offsetMax = Vector2.zero;
            var dim = _workbenchSheetRoot.GetComponent<Image>();
            dim.color = new Color(0f, 0f, 0f, 0.62f);
            dim.raycastTarget = true;

            var panel = new GameObject("Panel", typeof(RectTransform), typeof(Image));
            panel.transform.SetParent(_workbenchSheetRoot.transform, false);
            var panelRect = (RectTransform)panel.transform;
            panelRect.anchorMin = new Vector2(0f, 0f);
            panelRect.anchorMax = new Vector2(1f, 0f);
            panelRect.pivot = new Vector2(0.5f, 0f);
            panelRect.sizeDelta = new Vector2(0f, 820f);
            panelRect.anchoredPosition = Vector2.zero;
            var panelImage = panel.GetComponent<Image>();
            panelImage.sprite = UiSprites.RoundedRect(26, 2);
            panelImage.type = Image.Type.Sliced;
            panelImage.color = new Color(0.075f, 0.09f, 0.13f, 0.99f);
            panelImage.raycastTarget = true;

            _workbenchSheetTitle = CreateLabel(panelRect, string.Empty, 30, _workbenchFont(),
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(600f, 54f), new Vector2(28f, -14f));
            _workbenchSheetTitle.color = new Color(0.92f, 0.96f, 1f, 1f);
            WbButtonRight(panelRect, "WbSheetClose", "✕", 20f, 12f, 70f, 70f,
                new Color(1f, 1f, 1f, 0.12f), _workbenchFont(), CloseWorkbenchSheet);

            var scrollGo = new GameObject("Scroll", typeof(RectTransform), typeof(ScrollRect));
            scrollGo.transform.SetParent(panelRect, false);
            var scrollRect = (RectTransform)scrollGo.transform;
            scrollRect.anchorMin = new Vector2(0f, 0f);
            scrollRect.anchorMax = new Vector2(1f, 1f);
            scrollRect.offsetMin = new Vector2(0f, 16f);
            scrollRect.offsetMax = new Vector2(0f, -84f);
            _workbenchSheetScroll = scrollGo.GetComponent<ScrollRect>();
            _workbenchSheetScroll.horizontal = false;
            _workbenchSheetScroll.vertical = true;
            _workbenchSheetScroll.movementType = ScrollRect.MovementType.Clamped;
            _workbenchSheetScroll.scrollSensitivity = 48f;

            var viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(Image), typeof(RectMask2D));
            viewportGo.transform.SetParent(scrollGo.transform, false);
            var viewportRect = (RectTransform)viewportGo.transform;
            viewportRect.anchorMin = Vector2.zero;
            viewportRect.anchorMax = Vector2.one;
            viewportRect.offsetMin = Vector2.zero;
            viewportRect.offsetMax = Vector2.zero;
            var viewportImage = viewportGo.GetComponent<Image>();
            viewportImage.color = new Color(0f, 0f, 0f, 0.001f);
            viewportImage.raycastTarget = true;

            var contentGo = new GameObject("Content", typeof(RectTransform));
            contentGo.transform.SetParent(viewportGo.transform, false);
            _workbenchSheetContent = (RectTransform)contentGo.transform;
            _workbenchSheetContent.anchorMin = new Vector2(0f, 1f);
            _workbenchSheetContent.anchorMax = new Vector2(1f, 1f);
            _workbenchSheetContent.pivot = new Vector2(0.5f, 1f);
            _workbenchSheetContent.anchoredPosition = Vector2.zero;
            _workbenchSheetContent.sizeDelta = new Vector2(0f, 0f);
            _workbenchSheetScroll.viewport = viewportRect;
            _workbenchSheetScroll.content = _workbenchSheetContent;
            _workbenchSheetRoot.SetActive(false);
        }

        private void CloseWorkbenchSheet()
        {
            if (_workbenchSheetRoot != null) _workbenchSheetRoot.SetActive(false);
        }

        private void ShowWorkbenchConfirm(string title, string body, string confirmLabel, Action onConfirm)
        {
            EnsureWorkbenchConfirm();
            if (_workbenchConfirmRoot == null) return;
            _workbenchConfirmAction = onConfirm;
            if (_workbenchConfirmTitle != null) _workbenchConfirmTitle.text = title ?? string.Empty;
            if (_workbenchConfirmBody != null) _workbenchConfirmBody.text = body ?? string.Empty;
            var okButton = FindWorkbenchButton("WbConfirmOk");
            if (okButton != null)
            {
                var label = okButton.GetComponentInChildren<Text>(true);
                if (label != null) label.text = confirmLabel ?? "确定";
            }
            _workbenchConfirmRoot.SetActive(true);
            _workbenchConfirmRoot.transform.SetAsLastSibling();
        }

        private void EnsureWorkbenchConfirm()
        {
            if (_workbenchConfirmRoot != null || _workbenchRoot == null) return;
            _workbenchConfirmRoot = new GameObject("WbConfirm", typeof(RectTransform), typeof(Image));
            _workbenchConfirmRoot.transform.SetParent(_workbenchRoot.transform, false);
            var rootRect = (RectTransform)_workbenchConfirmRoot.transform;
            rootRect.anchorMin = Vector2.zero;
            rootRect.anchorMax = Vector2.one;
            rootRect.offsetMin = Vector2.zero;
            rootRect.offsetMax = Vector2.zero;
            var dim = _workbenchConfirmRoot.GetComponent<Image>();
            dim.color = new Color(0f, 0f, 0f, 0.65f);
            dim.raycastTarget = true;

            var panel = new GameObject("Panel", typeof(RectTransform), typeof(Image));
            panel.transform.SetParent(_workbenchConfirmRoot.transform, false);
            var panelRect = (RectTransform)panel.transform;
            panelRect.anchorMin = new Vector2(0.5f, 0.5f);
            panelRect.anchorMax = new Vector2(0.5f, 0.5f);
            panelRect.pivot = new Vector2(0.5f, 0.5f);
            panelRect.sizeDelta = new Vector2(760f, 420f);
            panelRect.anchoredPosition = Vector2.zero;
            var panelImage = panel.GetComponent<Image>();
            panelImage.sprite = UiSprites.RoundedRect(26, 2);
            panelImage.type = Image.Type.Sliced;
            panelImage.color = new Color(0.075f, 0.09f, 0.13f, 0.99f);
            panelImage.raycastTarget = true;
            _workbenchConfirmTitle = CreateLabel(panelRect, string.Empty, 30, _workbenchFont(),
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(680f, 54f), new Vector2(32f, -24f));
            _workbenchConfirmTitle.color = new Color(0.93f, 0.96f, 1f, 1f);
            _workbenchConfirmBody = CreateLabel(panelRect, string.Empty, 24, _workbenchFont(),
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(680f, 170f), new Vector2(32f, -94f));
            _workbenchConfirmBody.color = new Color(0.74f, 0.81f, 0.93f, 1f);
            _workbenchConfirmBody.alignment = TextAnchor.UpperLeft;
            _workbenchConfirmBody.horizontalOverflow = HorizontalWrapMode.Wrap;
            _workbenchConfirmBody.verticalOverflow = VerticalWrapMode.Truncate;
            WbHalfButton(panelRect, "WbConfirmCancel", "取消", 320f, 76f, 28f, 12f, false,
                new Color(1f, 1f, 1f, 0.14f), _workbenchFont(), CloseWorkbenchConfirm);
            WbHalfButton(panelRect, "WbConfirmOk", "确定", 320f, 76f, 12f, 28f, true,
                new Color(0.56f, 0.22f, 0.22f, 0.95f), _workbenchFont(), ConfirmWorkbenchConfirm);
            _workbenchConfirmRoot.SetActive(false);
        }

        private void CloseWorkbenchConfirm()
        {
            _workbenchConfirmAction = null;
            if (_workbenchConfirmRoot != null) _workbenchConfirmRoot.SetActive(false);
        }

        private void ConfirmWorkbenchConfirm()
        {
            var action = _workbenchConfirmAction;
            CloseWorkbenchConfirm();
            if (action != null) action();
        }

        private void OnImageLibraryClosedFromWorkbench()
        {
            if (!_workbenchOpen) return;
            _workbenchValidationPending = true;
            RebuildWorkbenchCards(true);
            ValidateWorkbenchNow();
        }

        private void UpdateWorkbench(float deltaTime)
        {
            if (!_workbenchOpen) return;
            UpdateWorkbenchDragEdgeScroll(deltaTime);
            if (!string.IsNullOrEmpty(_workbenchToastMessage) && Time.unscaledTime >= _workbenchToastUntil)
            {
                _workbenchToastMessage = string.Empty;
                RefreshWorkbenchStatus();
            }
            if (_workbenchValidationPending && string.IsNullOrEmpty(Input.compositionString)
                && Time.unscaledTime >= _workbenchValidationAt)
            {
                ValidateWorkbenchNow();
            }
            TryApplyWorkbenchPageReflow(false);
            InputField focusedText = null;
            if (_workbenchTextInputs.Count > 0)
            {
                List<InputField> dead = null;
                foreach (var field in _workbenchTextInputs)
                {
                    if (field == null)
                    {
                        if (dead == null) dead = new List<InputField>();
                        dead.Add(field);
                        continue;
                    }
                    if (field.isFocused)
                    {
                        focusedText = field;
                        RememberWorkbenchInputSelection(field);
                        break;
                    }
                }
                if (dead != null)
                {
                    for (var i = 0; i < dead.Count; i++) _workbenchTextInputs.Remove(dead[i]);
                }
            }
            _workbenchToolbarInput = focusedText;
            UpdateWorkbenchToolbarVisual();
            var selected = EventSystem.current != null
                ? EventSystem.current.currentSelectedGameObject : null;
            var input = selected != null ? selected.GetComponent<InputField>() : null;
            if (input != null && input.transform.IsChildOf(_workbenchRoot.transform))
            {
                UpdateWorkbenchInputFollow(input, false);
            }
            else
            {
                ResetWorkbenchInputFollowState();
                if (_workbenchContent != null) _workbenchLastObservedContentY = _workbenchContent.anchoredPosition.y;
            }
        }

        private void UpdateWorkbenchInputFollow(InputField input, bool force)
        {
            if (input == null || _workbenchContent == null) return;
            var keyboardHeight = WorkbenchKeyboardHeightPixels();
            var toolbarActive = _workbenchKeyboardBar != null && _workbenchKeyboardBar.activeSelf;
            var text = input.text ?? string.Empty;
            var length = text.Length;
            var caret = Mathf.Clamp(input.caretPosition, 0, length);
            var anchor = Mathf.Clamp(input.selectionAnchorPosition, 0, length);
            var focus = Mathf.Clamp(input.selectionFocusPosition, 0, length);
            var focusChanged = input != _workbenchLastFocusedInput;
            var keyboardChanged = !Mathf.Approximately(keyboardHeight, _workbenchLastKeyboardHeight);
            var toolbarChanged = toolbarActive != _workbenchLastToolbarActive;
            var caretChanged = caret != _workbenchLastInputCaret
                || anchor != _workbenchLastInputAnchor || focus != _workbenchLastInputFocus;
            var textChanged = !string.Equals(text, _workbenchLastInputText, StringComparison.Ordinal);
            var changed = force || _workbenchFollowRequested || focusChanged || keyboardChanged
                || toolbarChanged || caretChanged || textChanged;
            _workbenchLastFocusedInput = input;
            _workbenchLastKeyboardHeight = keyboardHeight;
            _workbenchLastToolbarActive = toolbarActive;
            _workbenchLastInputCaret = caret;
            _workbenchLastInputAnchor = anchor;
            _workbenchLastInputFocus = focus;
            _workbenchLastInputText = text;
            _workbenchFollowRequested = false;
            if (changed)
            {
                BringWorkbenchInputIntoView(input, keyboardHeight);
            }
            _workbenchLastObservedContentY = _workbenchContent.anchoredPosition.y;
        }

        private bool TryGetWorkbenchSafeGuards(out float topGuard, out float bottomGuard)
        {
            topGuard = 0f;
            bottomGuard = 0f;
            if (_workbenchViewport == null) return false;
            var viewRect = _workbenchViewport.rect;
            var rootRect = _workbenchRoot != null ? (RectTransform)_workbenchRoot.transform : null;
            var rootH = rootRect != null ? rootRect.rect.height : 0f;
            float safeTop;
            float safeBottom;
            ComputeWorkbenchInsets(out safeTop, out safeBottom);
            // 滚动视口本身已由 TitleBar+safeTop / BottomBar+safeBottom 偏移，顶部只留间距；
            // 底部取 IME/工具栏在根画布中的上沿（active 时用工具栏实际位置，含键盘高度）。
            topGuard = viewRect.yMax - 16f;
            var bottomMargin = 10f;
            float coveredFromRootBottom = 0f;
            if (_workbenchKeyboardBar != null && _workbenchKeyboardBar.activeSelf
                && _workbenchKeyboardBarRect != null)
            {
                coveredFromRootBottom = _workbenchKeyboardBarRect.offsetMax.y + bottomMargin;
            }
            else
            {
                var keyboardPx = WorkbenchKeyboardHeightPixels();
                if (keyboardPx > 0.5f && rootH > 0f && Screen.height > 0)
                {
                    coveredFromRootBottom = keyboardPx * (rootH / Screen.height) + bottomMargin;
                }
            }
            var viewportBottomRoot = WbBottomBarHeight + safeBottom;
            bottomGuard = viewRect.yMin + Mathf.Max(0f, coveredFromRootBottom - viewportBottomRoot);
            if (topGuard <= bottomGuard + 4f)
            {
                bottomGuard = Mathf.Max(viewRect.yMin, topGuard - 4f);
            }
            return true;
        }

        private bool TryGetWorkbenchViewportLine(InputField input, int index,
            out float top, out float bottom)
        {
            top = 0f;
            bottom = 0f;
            if (input == null || input.textComponent == null || _workbenchViewport == null) return false;
            float lineTop;
            float lineBottom;
            float caretX;
            if (!InputCaretMapping.TryGetCaretLineLocal(input, index, out lineTop, out lineBottom, out caretX))
            {
                return false;
            }
            var textRect = input.textComponent.rectTransform;
            var worldTop = textRect.TransformPoint(new Vector3(caretX, lineTop, 0f));
            var worldBottom = textRect.TransformPoint(new Vector3(caretX, lineBottom, 0f));
            var topVp = _workbenchViewport.InverseTransformPoint(worldTop).y;
            var bottomVp = _workbenchViewport.InverseTransformPoint(worldBottom).y;
            top = Mathf.Max(topVp, bottomVp);
            bottom = Mathf.Min(topVp, bottomVp);
            return true;
        }

        private bool IsWorkbenchCaretVisible(InputField input)
        {
            if (input == null || _workbenchViewport == null) return false;
            if (!TryGetWorkbenchSafeGuards(out float topGuard, out float bottomGuard)) return false;
            var text = input.text ?? string.Empty;
            var focus = Mathf.Clamp(input.selectionFocusPosition, 0, text.Length);
            if (!TryGetWorkbenchViewportLine(input, focus, out float lineTop, out float lineBottom))
            {
                return false;
            }
            return lineTop <= topGuard + 0.5f && lineBottom >= bottomGuard - 0.5f;
        }

        private void BringWorkbenchInputIntoView(InputField input, float keyboardHeight)
        {
            if (input == null || _workbenchViewport == null || _workbenchContent == null) return;
            Canvas.ForceUpdateCanvases();
            var inputRect = input.GetComponent<RectTransform>();
            var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(_workbenchViewport, inputRect);
            var viewRect = _workbenchViewport.rect;
            if (!TryGetWorkbenchSafeGuards(out float topGuard, out float bottomGuard)) return;
            if (topGuard <= bottomGuard + 1f) return;
            var safeHeight = topGuard - bottomGuard;
            var offset = _workbenchContent.anchoredPosition.y;
            var text = input.text ?? string.Empty;
            var focus = Mathf.Clamp(input.selectionFocusPosition, 0, text.Length);
            var anchor = Mathf.Clamp(input.selectionAnchorPosition, 0, text.Length);
            float targetTop;
            float targetBottom;
            var haveTarget = false;
            if (bounds.size.y <= safeHeight)
            {
                targetTop = bounds.max.y;
                targetBottom = bounds.min.y;
                haveTarget = true;
            }
            else
            {
                targetTop = 0f;
                targetBottom = 0f;
                if (TryGetWorkbenchViewportLine(input, focus, out float caretTop, out float caretBottom))
                {
                    targetTop = caretTop;
                    targetBottom = caretBottom;
                    haveTarget = true;
                    if (anchor != focus
                        && TryGetWorkbenchViewportLine(input, anchor, out float anchorTop, out float anchorBottom))
                    {
                        var selTop = Mathf.Max(caretTop, anchorTop);
                        var selBottom = Mathf.Min(caretBottom, anchorBottom);
                        if (selTop - selBottom <= safeHeight)
                        {
                            targetTop = selTop;
                            targetBottom = selBottom;
                        }
                    }
                }
            }
            if (haveTarget)
            {
                if (targetTop - targetBottom <= safeHeight)
                {
                    if (targetBottom < bottomGuard) offset += bottomGuard - targetBottom;
                    else if (targetTop > topGuard) offset -= targetTop - topGuard;
                }
                else if (TryGetWorkbenchViewportLine(input, focus, out float caretTop, out float caretBottom))
                {
                    if (caretBottom < bottomGuard) offset += bottomGuard - caretBottom;
                    else if (caretTop > topGuard) offset -= caretTop - topGuard;
                }
            }
            var maxScroll = Mathf.Max(0f, _workbenchContent.rect.height - viewRect.height);
            offset = Mathf.Clamp(offset, 0f, maxScroll);
            _workbenchContent.anchoredPosition = new Vector2(0f, offset);
            Canvas.ForceUpdateCanvases();
        }
    }
}
