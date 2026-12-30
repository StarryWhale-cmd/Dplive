using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace DeskPet.Story
{
    public sealed partial class StoryView
    {
        private const int WorkbenchUndoMax = 50;
        private const float WorkbenchTypingCoalesce = 0.7f;
        private readonly List<StoryDraft> _workbenchUndo = new List<StoryDraft>();
        private readonly List<StoryDraft> _workbenchRedo = new List<StoryDraft>();
        private string _workbenchTypingKey = string.Empty;
        private float _workbenchTypingLastAt;
        private string _workbenchNumericKey = string.Empty;
        private float _workbenchNumericLastAt;
        private bool _workbenchSuppressTextUndo;

        public int WorkbenchUndoCountForTest { get { return _workbenchUndo.Count; } }
        public int WorkbenchRedoCountForTest { get { return _workbenchRedo.Count; } }
        public bool WorkbenchCanUndoForTest { get { return _workbenchUndo.Count > 0; } }
        public bool WorkbenchCanRedoForTest { get { return _workbenchRedo.Count > 0; } }

        public void WorkbenchUndoForTest() { UndoWorkbench(); }
        public void WorkbenchRedoForTest() { RedoWorkbench(); }
        public void EndWorkbenchTextBurstForTest() { EndWorkbenchTextBurst(); }
        public void EndWorkbenchNumericBurstForTest()
        {
            _workbenchNumericKey = string.Empty;
            _workbenchNumericLastAt = 0f;
        }

        private void PushWorkbenchUndo()
        {
            PushWorkbenchUndoInternal(true);
        }

        private void PushWorkbenchUndoInternal(bool resetTyping)
        {
            if (_workbenchDraft == null) return;
            _workbenchRedo.Clear();
            _workbenchUndo.Add(CloneWorkbenchDraft(_workbenchDraft));
            if (_workbenchUndo.Count > WorkbenchUndoMax)
            {
                _workbenchUndo.RemoveRange(0, _workbenchUndo.Count - WorkbenchUndoMax);
            }
            if (resetTyping)
            {
                _workbenchTypingKey = string.Empty;
                _workbenchTypingLastAt = 0f;
                _workbenchNumericKey = string.Empty;
                _workbenchNumericLastAt = 0f;
            }
            RefreshWorkbenchHistoryButtons();
        }

        private static bool IsWorkbenchNumericUndoKey(string key)
        {
            return string.Equals(key, "WbGoodAtInput", StringComparison.Ordinal)
                || (!string.IsNullOrEmpty(key) && key.StartsWith("WbChoiceBond_", StringComparison.Ordinal));
        }

        private void PushWorkbenchUndoForNumeric(string key)
        {
            if (_workbenchDraft == null || string.IsNullOrEmpty(key)) return;
            var now = Time.unscaledTime;
            if (!string.IsNullOrEmpty(_workbenchNumericKey)
                && string.Equals(_workbenchNumericKey, key, StringComparison.Ordinal)
                && now - _workbenchNumericLastAt <= WorkbenchTypingCoalesce)
            {
                _workbenchNumericLastAt = now;
                return;
            }
            PushWorkbenchUndoInternal(false);
            _workbenchNumericKey = key;
            _workbenchNumericLastAt = now;
        }

        private void BeforeWorkbenchTextEdit(string key)
        {
            if (_workbenchDraft == null || _workbenchSuppressTextUndo) return;
            if (_workbenchTextRoot != null && _workbenchTextRoot.activeSelf) return;
            if (IsWorkbenchNumericUndoKey(key)) return;
            var now = Time.unscaledTime;
            _workbenchNumericKey = string.Empty;
            _workbenchNumericLastAt = 0f;
            if (!string.IsNullOrEmpty(_workbenchTypingKey)
                && string.Equals(_workbenchTypingKey, key, StringComparison.Ordinal)
                && now - _workbenchTypingLastAt <= WorkbenchTypingCoalesce)
            {
                _workbenchTypingLastAt = now;
                return;
            }
            PushWorkbenchUndoInternal(false);
            _workbenchTypingKey = key ?? string.Empty;
            _workbenchTypingLastAt = now;
        }

        private void EndWorkbenchTextBurst()
        {
            _workbenchTypingKey = string.Empty;
            _workbenchTypingLastAt = 0f;
        }

        private void ClearWorkbenchHistory()
        {
            _workbenchUndo.Clear();
            _workbenchRedo.Clear();
            _workbenchTypingKey = string.Empty;
            _workbenchTypingLastAt = 0f;
            _workbenchNumericKey = string.Empty;
            _workbenchNumericLastAt = 0f;
            RefreshWorkbenchHistoryButtons();
        }

        private void RefreshWorkbenchHistoryButtons()
        {
            var undo = FindWorkbenchButton("WbUndo");
            if (undo != null) undo.interactable = _workbenchUndo.Count > 0;
            var redo = FindWorkbenchButton("WbRedo");
            if (redo != null) redo.interactable = _workbenchRedo.Count > 0;
        }

        private void UndoWorkbench()
        {
            if (_workbenchDraft == null || _workbenchUndo.Count == 0) return;
            _workbenchRedo.Add(CloneWorkbenchDraft(_workbenchDraft));
            if (_workbenchRedo.Count > WorkbenchUndoMax)
            {
                _workbenchRedo.RemoveRange(0, _workbenchRedo.Count - WorkbenchUndoMax);
            }
            var index = _workbenchUndo.Count - 1;
            var previous = _workbenchUndo[index];
            _workbenchUndo.RemoveAt(index);
            _workbenchDraft = previous;
            _workbenchDirty = true;
            EndWorkbenchTextBurst();
            _workbenchNumericKey = string.Empty;
            _workbenchNumericLastAt = 0f;
            _workbenchToastMessage = "已撤销";
            _workbenchToastUntil = Time.unscaledTime + 1.4f;
            RefreshWorkbenchHistoryButtons();
            RebuildWorkbenchCards(true);
            ValidateWorkbenchNow();
            Debug.Log("CI_WORKBENCH undo undo=" + _workbenchUndo.Count + " redo=" + _workbenchRedo.Count);
        }

        private void RedoWorkbench()
        {
            if (_workbenchDraft == null || _workbenchRedo.Count == 0) return;
            _workbenchUndo.Add(CloneWorkbenchDraft(_workbenchDraft));
            if (_workbenchUndo.Count > WorkbenchUndoMax)
            {
                _workbenchUndo.RemoveRange(0, _workbenchUndo.Count - WorkbenchUndoMax);
            }
            var index = _workbenchRedo.Count - 1;
            var next = _workbenchRedo[index];
            _workbenchRedo.RemoveAt(index);
            _workbenchDraft = next;
            _workbenchDirty = true;
            EndWorkbenchTextBurst();
            _workbenchNumericKey = string.Empty;
            _workbenchNumericLastAt = 0f;
            _workbenchToastMessage = "已重做";
            _workbenchToastUntil = Time.unscaledTime + 1.4f;
            RefreshWorkbenchHistoryButtons();
            RebuildWorkbenchCards(true);
            ValidateWorkbenchNow();
            Debug.Log("CI_WORKBENCH redo undo=" + _workbenchUndo.Count + " redo=" + _workbenchRedo.Count);
        }
    }
}
