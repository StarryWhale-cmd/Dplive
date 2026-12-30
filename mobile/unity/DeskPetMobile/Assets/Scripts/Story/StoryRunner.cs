using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeskPet.Story
{
    public sealed class StoryPastSnapshot
    {
        public string nodeId = string.Empty;
        public int page;
        public int score;
        public bool hasExpr;
        public string expr = string.Empty;
        public bool hasBg;
        public string bg = string.Empty;
        public int logLen;
    }

    /// <summary>
    /// 剧情流程状态机（纯逻辑，不碰 UI / 场景/表情组件）。
    /// v2：多屏、choices 可选、next 可选、结局兜底、回顾 log（120）、回退 past（200）、持续 expr/bg。
    /// 保留旧 Start/Choose/Finish/Node 等 API，旧三章行为不变。
    /// </summary>
    public sealed class StoryRunner
    {
        public const int MaxLog = 120;
        public const int MaxPast = 200;

        private readonly List<string> _pages = new List<string>();
        private readonly List<StoryLogEntry> _log = new List<StoryLogEntry>();
        private readonly List<StoryPastSnapshot> _pastSnapshots = new List<StoryPastSnapshot>();

        public StoryChapter Chapter { get; private set; }
        public StoryNode Node { get; private set; }
        public StoryEnding Ending { get; private set; }
        public int Score { get; private set; }
        public int Page { get; private set; }
        public bool HasExpr { get; private set; }
        public string Expr { get; private set; } = string.Empty;
        public bool HasBg { get; private set; }
        public string Bg { get; private set; } = string.Empty;

        public bool IsFinished
        {
            get { return Ending != null; }
        }

        public bool Done
        {
            get { return Ending != null; }
        }

        public int NodeIndex
        {
            get
            {
                return Chapter != null && Node != null
                    ? Chapter.NodeOrder.IndexOf(Node.Id) + 1
                    : 0;
            }
        }

        public int NodeCount
        {
            get { return Chapter != null ? Chapter.NodeOrder.Count : 0; }
        }

        public int PageCount
        {
            get { return _pages.Count; }
        }

        public bool IsLastPage
        {
            get { return Node != null && Page >= _pages.Count - 1; }
        }

        public string CurrentPageText
        {
            get
            {
                return Node != null && Page >= 0 && Page < _pages.Count
                    ? (_pages[Page] ?? string.Empty) : string.Empty;
            }
        }

        public bool CanGoBack
        {
            get { return _pastSnapshots.Count > 0; }
        }

        public int PastCount
        {
            get { return _pastSnapshots.Count; }
        }

        public int LogCount
        {
            get { return _log.Count; }
        }

        public IReadOnlyList<StoryLogEntry> Log
        {
            get { return _log; }
        }

        public event Action<StoryNode> NodeEntered;
        public event Action<StoryChoice, int> ChoiceApplied;
        public event Action<StoryEnding> EndingReached;
        public event Action Changed;

        public void Start(StoryChapter chapter, int score = 0, string nodeId = null)
        {
            if (chapter == null) throw new ArgumentNullException("chapter");
            Chapter = chapter;
            Score = score;
            Ending = null;
            Node = null;
            Page = 0;
            HasExpr = false;
            Expr = string.Empty;
            HasBg = false;
            Bg = string.Empty;
            _pages.Clear();
            _log.Clear();
            _pastSnapshots.Clear();
            EnterNodeInternal(string.IsNullOrEmpty(nodeId) ? chapter.StartNodeId : nodeId, 0, false);
            NotifyChanged();
        }

        public void Restore(StoryChapter chapter, StoryProgressEntry entry)
        {
            if (chapter == null) throw new ArgumentNullException("chapter");
            if (entry == null)
            {
                Start(chapter);
                return;
            }

            Chapter = chapter;
            Score = entry.score;
            HasExpr = entry.hasExpr;
            Expr = entry.expr ?? string.Empty;
            HasBg = entry.hasBg;
            Bg = entry.bg ?? string.Empty;
            Ending = null;
            Node = null;
            Page = 0;
            _pages.Clear();
            _log.Clear();
            _pastSnapshots.Clear();
            if (entry.log != null)
            {
                for (var i = 0; i < entry.log.Count; i++)
                {
                    var item = entry.log[i];
                    if (item != null) _log.Add(CloneLog(item));
                }
                TrimLog();
            }

            if (entry.done)
            {
                FinishInternal(entry.ending, false);
                NotifyChanged();
                return;
            }

            var node = chapter.GetNode(entry.node);
            if (node == null)
            {
                node = chapter.GetNode(chapter.StartNodeId);
            }
            if (node == null)
            {
                FinishInternal(null, false);
                NotifyChanged();
                return;
            }

            Node = node;
            _pages.Clear();
            var pages = node.GetPages();
            for (var i = 0; i < pages.Length; i++) _pages.Add(pages[i] ?? string.Empty);
            if (_pages.Count == 0) _pages.Add(string.Empty);
            Page = Mathf.Clamp(entry.page, 0, _pages.Count - 1);
            LogScreen();
            NotifyChanged();
        }

        public bool Advance()
        {
            if (Chapter == null || IsFinished || Node == null) return false;
            if (!IsLastPage)
            {
                PushPast();
                Page++;
                LogScreen();
                NotifyChanged();
                return true;
            }
            if (Node.Choices.Count > 0)
            {
                return false;
            }

            PushPast();
            var target = NextTarget(Node);
            if (string.IsNullOrEmpty(target))
            {
                FinishInternal(null, false);
            }
            else if (target == "end")
            {
                FinishInternal(null, false);
            }
            else if (target.StartsWith("end:", StringComparison.Ordinal))
            {
                FinishInternal(target.Substring(4), false);
            }
            else
            {
                EnterNodeInternal(target, 0, false);
            }
            NotifyChanged();
            return true;
        }

        public bool Choose(int index)
        {
            if (IsFinished || Node == null || !IsLastPage) return false;
            if (index < 0 || index >= Node.Choices.Count) return false;
            var choice = Node.Choices[index];
            PushPast();
            Score += choice.Bond;
            if (ChoiceApplied != null) ChoiceApplied(choice, Score);

            var next = choice.Next ?? string.Empty;
            if (next == "end")
            {
                FinishInternal(null, false);
            }
            else if (next.StartsWith("end:", StringComparison.Ordinal))
            {
                FinishInternal(next.Substring(4), false);
            }
            else
            {
                EnterNodeInternal(next, 0, false);
            }
            NotifyChanged();
            return true;
        }

        public void EnterNode(string id)
        {
            if (Chapter == null) return;
            EnterNodeInternal(id, 0, true);
            NotifyChanged();
        }

        public void Finish(string endingId)
        {
            if (Chapter == null) return;
            FinishInternal(endingId, !IsFinished && Node != null);
            NotifyChanged();
        }

        public bool GoBack()
        {
            if (Chapter == null || _pastSnapshots.Count == 0) return false;
            var index = _pastSnapshots.Count - 1;
            var snapshot = _pastSnapshots[index];
            _pastSnapshots.RemoveAt(index);
            var node = Chapter.GetNode(snapshot.nodeId);
            if (node == null) return false;

            Score = snapshot.score;
            HasExpr = snapshot.hasExpr;
            Expr = snapshot.expr ?? string.Empty;
            HasBg = snapshot.hasBg;
            Bg = snapshot.bg ?? string.Empty;
            var keep = Mathf.Clamp(snapshot.logLen, 0, _log.Count);
            if (_log.Count > keep) _log.RemoveRange(keep, _log.Count - keep);
            Ending = null;
            Node = node;
            _pages.Clear();
            var pages = node.GetPages();
            for (var i = 0; i < pages.Length; i++) _pages.Add(pages[i] ?? string.Empty);
            if (_pages.Count == 0) _pages.Add(string.Empty);
            Page = Mathf.Clamp(snapshot.page, 0, _pages.Count - 1);
            EnsureScreenLog();
            NotifyChanged();
            return true;
        }

        public void Restart()
        {
            if (Chapter == null) return;
            var chapter = Chapter;
            Start(chapter, 0, null);
        }

        public bool RenameBackgroundReference(string oldName, string newName)
        {
            if (string.IsNullOrEmpty(oldName) || string.IsNullOrEmpty(newName)) return false;
            var changed = false;
            if (HasBg && string.Equals(Bg ?? string.Empty, oldName, StringComparison.Ordinal))
            {
                Bg = newName;
                changed = true;
            }

            for (var i = 0; i < _pastSnapshots.Count; i++)
            {
                var snapshot = _pastSnapshots[i];
                if (snapshot != null && snapshot.hasBg
                    && string.Equals(snapshot.bg ?? string.Empty, oldName, StringComparison.Ordinal))
                {
                    snapshot.bg = newName;
                    changed = true;
                }
            }

            if (changed) NotifyChanged();
            return changed;
        }

        /// <summary>预加载当前屏与下一节点/选项目标的非空 bg 名字（去重）。</summary>
        public List<string> CollectReachableBackgroundNames()
        {
            var names = new List<string>();
            if (Chapter == null) return names;
            if (HasBg && !string.IsNullOrEmpty(Bg)) AddUnique(names, Bg);
            if (Node == null) return names;
            var targets = new List<string>();
            if (Node.Choices != null)
            {
                for (var i = 0; i < Node.Choices.Count; i++)
                {
                    var choice = Node.Choices[i];
                    if (choice != null && !string.IsNullOrEmpty(choice.Next)) targets.Add(choice.Next);
                }
            }

            var next = NextTarget(Node);
            if (!string.IsNullOrEmpty(next) && !targets.Contains(next)) targets.Add(next);
            for (var i = 0; i < targets.Count; i++)
            {
                var target = targets[i];
                if (string.IsNullOrEmpty(target) || target.StartsWith("end:", StringComparison.Ordinal)
                    || target == "end")
                {
                    continue;
                }

                var node = Chapter.GetNode(target);
                if (node != null && node.HasBg && !string.IsNullOrEmpty(node.Bg))
                {
                    AddUnique(names, node.Bg);
                }
            }

            return names;
        }

        private static void AddUnique(List<string> list, string value)
        {
            if (string.IsNullOrEmpty(value) || list.Contains(value)) return;
            list.Add(value);
        }

        public StoryProgressEntry ToProgressEntry(string storyId)
        {
            var entry = new StoryProgressEntry
            {
                storyId = storyId ?? string.Empty,
                chapter = Chapter != null ? Chapter.Id : string.Empty,
                node = Node != null ? Node.Id : (Ending != null ? "end" : string.Empty),
                page = Page,
                score = Score,
                done = IsFinished,
                ending = Ending != null ? Ending.Id : string.Empty,
                hasExpr = HasExpr,
                expr = Expr ?? string.Empty,
                hasBg = HasBg,
                bg = Bg ?? string.Empty,
                log = new List<StoryLogEntry>()
            };
            for (var i = 0; i < _log.Count; i++)
            {
                if (_log[i] != null) entry.log.Add(CloneLog(_log[i]));
            }
            return entry;
        }

        private void EnterNodeInternal(string id, int page, bool pushPast)
        {
            if (Chapter == null) return;
            var node = Chapter.GetNode(id);
            if (node == null)
            {
                FinishInternal(null, pushPast);
                return;
            }
            if (pushPast) PushPast();
            Ending = null;
            Node = node;
            if (node.HasExpr)
            {
                HasExpr = true;
                Expr = node.Expr ?? string.Empty;
            }
            if (node.HasBg)
            {
                HasBg = true;
                Bg = node.Bg ?? string.Empty;
            }
            _pages.Clear();
            var pages = node.GetPages();
            for (var i = 0; i < pages.Length; i++) _pages.Add(pages[i] ?? string.Empty);
            if (_pages.Count == 0) _pages.Add(string.Empty);
            Page = Mathf.Clamp(page, 0, _pages.Count - 1);
            LogScreen();
            if (NodeEntered != null) NodeEntered(Node);
        }

        private string NextTarget(StoryNode node)
        {
            if (node == null) return string.Empty;
            if (node.HasNext && !string.IsNullOrEmpty(node.Next)) return node.Next;
            if (Chapter == null) return string.Empty;
            var index = Chapter.NodeOrder.IndexOf(node.Id);
            if (index >= 0 && index + 1 < Chapter.NodeOrder.Count)
            {
                return Chapter.NodeOrder[index + 1];
            }
            return string.Empty;
        }

        private void FinishInternal(string endingId, bool pushPast)
        {
            if (Chapter == null) return;
            if (pushPast) PushPast();
            var id = endingId;
            if (string.IsNullOrEmpty(id))
            {
                id = Score >= Chapter.GoodAt ? "good" : "normal";
            }

            var ending = Chapter.GetEnding(id);
            if (ending == null) ending = Chapter.GetEnding("normal");
            if (ending == null) ending = Chapter.GetEnding("good");
            if (ending == null)
            {
                foreach (var candidate in Chapter.Endings.Values)
                {
                    ending = candidate;
                    break;
                }
            }
            if (ending == null)
            {
                ending = new StoryEnding
                {
                    Id = string.IsNullOrEmpty(id) ? "none" : id,
                    Title = "结局",
                    Text = string.Empty
                };
            }

            Node = null;
            Page = 0;
            _pages.Clear();
            Ending = ending;
            LogEnding(ending);
            if (EndingReached != null) EndingReached(Ending);
        }

        private void PushPast()
        {
            var snapshot = new StoryPastSnapshot
            {
                nodeId = Node != null ? Node.Id : string.Empty,
                page = Page,
                score = Score,
                hasExpr = HasExpr,
                expr = Expr ?? string.Empty,
                hasBg = HasBg,
                bg = Bg ?? string.Empty,
                logLen = _log.Count
            };
            _pastSnapshots.Add(snapshot);
            if (_pastSnapshots.Count > MaxPast)
            {
                _pastSnapshots.RemoveAt(0);
            }
        }

        private void LogScreen()
        {
            if (Node == null) return;
            var text = CurrentPageText;
            if (_log.Count > 0)
            {
                var last = _log[_log.Count - 1];
                if (last != null && last.kind == "node" && last.node == Node.Id && last.page == Page)
                {
                    last.total = _pages.Count;
                    last.text = text;
                    return;
                }
            }
            _log.Add(new StoryLogEntry
            {
                kind = "node",
                node = Node.Id,
                page = Page,
                total = _pages.Count,
                text = text,
                ending = string.Empty,
                title = string.Empty
            });
            TrimLog();
        }

        private void EnsureScreenLog()
        {
            if (Node == null) return;
            if (_log.Count > 0)
            {
                var last = _log[_log.Count - 1];
                if (last != null && last.kind == "node" && last.node == Node.Id && last.page == Page)
                {
                    last.total = _pages.Count;
                    last.text = CurrentPageText;
                    return;
                }
            }
            LogScreen();
        }

        private void LogEnding(StoryEnding ending)
        {
            if (ending == null) return;
            if (_log.Count > 0)
            {
                var last = _log[_log.Count - 1];
                if (last != null && last.kind == "ending" && last.ending == ending.Id)
                {
                    last.title = ending.Title;
                    last.text = ending.Text;
                    return;
                }
            }
            _log.Add(new StoryLogEntry
            {
                kind = "ending",
                node = string.Empty,
                page = 0,
                total = 0,
                text = ending.Text ?? string.Empty,
                ending = ending.Id,
                title = ending.Title ?? string.Empty
            });
            TrimLog();
        }

        private void TrimLog()
        {
            while (_log.Count > MaxLog)
            {
                _log.RemoveAt(0);
                for (var i = 0; i < _pastSnapshots.Count; i++)
                {
                    if (_pastSnapshots[i] != null && _pastSnapshots[i].logLen > 0)
                    {
                        _pastSnapshots[i].logLen--;
                    }
                }
            }
        }

        private static StoryLogEntry CloneLog(StoryLogEntry source)
        {
            return new StoryLogEntry
            {
                kind = source.kind ?? string.Empty,
                node = source.node ?? string.Empty,
                page = source.page,
                total = source.total,
                text = source.text ?? string.Empty,
                ending = source.ending ?? string.Empty,
                title = source.title ?? string.Empty
            };
        }

        private void NotifyChanged()
        {
            if (Changed != null) Changed();
        }
    }
}
