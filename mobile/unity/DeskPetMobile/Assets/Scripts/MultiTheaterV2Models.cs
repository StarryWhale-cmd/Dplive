using System;
using System.Collections.Generic;
using System.Text;
using DeskPet.Story;

namespace DeskPet
{
    /// <summary>D-2 V2 单个剧场记录：完整场景配置 + 自己的 A/B 模型（不含任何 API Key/API 配置）。</summary>
    [Serializable]
    public sealed class MultiTheaterInfo
    {
        public string id = string.Empty;
        public string title = string.Empty;
        public bool manualTitle;
        public long createdAt;
        public long updatedAt;
        public string modelAId = string.Empty;
        public string modelAName = string.Empty;
        public string modelBId = string.Empty;
        public string modelBName = string.Empty;
        public string world = string.Empty;
        public string mode = "random";
        public bool exprControl = true;
        public ChatPersona personaA = new ChatPersona();
        public ChatPersona personaB = new ChatPersona();
        public MultiLayout layout = new MultiLayout();
        public StoryFontSettings font = new StoryFontSettings();
        public string bgPreset = "default";
        public string bgLastPreset = "default";
        public string sceneBg = string.Empty;

        public MultiTheaterInfo Clone()
        {
            return new MultiTheaterInfo
            {
                id = id ?? string.Empty,
                title = title ?? string.Empty,
                manualTitle = manualTitle,
                createdAt = createdAt,
                updatedAt = updatedAt,
                modelAId = modelAId ?? string.Empty,
                modelAName = modelAName ?? string.Empty,
                modelBId = modelBId ?? string.Empty,
                modelBName = modelBName ?? string.Empty,
                world = world ?? string.Empty,
                mode = mode ?? "random",
                exprControl = exprControl,
                personaA = personaA != null ? personaA.Clone() : new ChatPersona(),
                personaB = personaB != null ? personaB.Clone() : new ChatPersona(),
                layout = CloneLayout(layout),
                font = font != null
                    ? new StoryFontSettings { family = font.family ?? string.Empty, size = font.size, line = font.line }
                    : new StoryFontSettings(),
                bgPreset = bgPreset ?? "default",
                bgLastPreset = bgLastPreset ?? "default",
                sceneBg = sceneBg ?? string.Empty
            };
        }

        public static MultiLayout CloneLayout(MultiLayout source)
        {
            var s = source ?? new MultiLayout();
            return new MultiLayout
            {
                version = 2,
                bModelId = s.bModelId ?? string.Empty,
                aFraction = s.aFraction,
                bFraction = s.bFraction,
                aOffsetY = s.aOffsetY,
                bOffsetY = s.bOffsetY,
                scaleA = s.scaleA,
                scaleB = s.scaleB
            };
        }
    }

    [Serializable]
    public sealed class MultiTheaterListFile
    {
        public int version = 1;
        public string currentTheaterId = string.Empty;
        public List<MultiTheaterInfo> theaters = new List<MultiTheaterInfo>();
        public bool legacyMigrated;
    }

    /// <summary>V2 剧场导出 JSON：完整场景 + live/archive 消息 + 自定义背景图（base64 JPEG）；不含 API Key/API 配置/本地路径。</summary>
    [Serializable]
    public sealed class MultiTheaterExportFile
    {
        public int version = 2;
        public string modelAId = string.Empty;
        public string modelAName = string.Empty;
        public string modelBId = string.Empty;
        public string modelBName = string.Empty;
        public string sessionId = string.Empty;
        public string title = string.Empty;
        public bool manualTitle;
        public string exportedAt = string.Empty;
        public string world = string.Empty;
        public string mode = "random";
        public bool exprControl = true;
        public ChatPersona personaA = new ChatPersona();
        public ChatPersona personaB = new ChatPersona();
        public MultiLayout layout = new MultiLayout();
        public StoryFontSettings font = new StoryFontSettings();
        public string bgPreset = "default";
        public string bgLastPreset = "default";
        public string background = string.Empty;
        public string backgroundImageMime = "image/jpeg";
        public string backgroundImageBase64 = string.Empty;
        public List<MultiMessage> messages = new List<MultiMessage>();
    }

    public enum MultiTheaterImportStatus
    {
        Ok = 0,
        Invalid = 1,
        TooLarge = 2,
        ModelUnavailable = 3
    }

    public sealed class MultiTheaterImportAudit
    {
        public MultiTheaterImportStatus Status;
        public string Error = string.Empty;
        public string ModelAId = string.Empty;
        public string ModelAName = string.Empty;
        public string ModelBId = string.Empty;
        public string ModelBName = string.Empty;
        public string Title = string.Empty;
        public bool ManualTitle;
        public string World = string.Empty;
        public string Mode = "random";
        public bool ExprControl = true;
        public ChatPersona PersonaA = new ChatPersona();
        public ChatPersona PersonaB = new ChatPersona();
        public MultiLayout Layout = new MultiLayout();
        public StoryFontSettings Font = new StoryFontSettings();
        public string BgPreset = "default";
        public string BgLastPreset = "default";
        public string Background = string.Empty;
        public bool HasCustomBackground;
        public byte[] BackgroundJpeg;
        public readonly List<MultiMessage> Messages = new List<MultiMessage>();
    }



    /// <summary>§4.10 AI 场景背景：图片名规则、〔场景:…〕解析、默认词/引号归一与提示文案。</summary>
    public static class MultiSceneBackground
    {
        public const int MaxListedNames = 50;
        private static readonly string[] DefaultWords = { "默认", "默认背景", "无", "清除", "恢复默认" };

        public static List<string> AvailableNames()
        {
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var entries = StoryImageLibrary.List() ?? new List<StoryImageEntry>();
            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (entry == null) continue;
                var name = (entry.name ?? string.Empty).Trim();
                if (name.Length == 0 || !seen.Add(name)) continue;
                result.Add(name);
            }
            return result;
        }

        public static string NormalizeName(string name)
        {
            var trimmed = (name ?? string.Empty).Trim();
            if (trimmed.Length == 0) return string.Empty;
            var hit = StoryImageLibrary.FindByName(trimmed);
            return hit != null ? (hit.name ?? string.Empty).Trim() : string.Empty;
        }

        public static bool IsDefaultWord(string text)
        {
            var value = (text ?? string.Empty).Trim();
            for (var i = 0; i < DefaultWords.Length; i++)
            {
                if (string.Equals(value, DefaultWords[i], StringComparison.Ordinal)) return true;
            }
            return false;
        }

        public static string BuildPromptRule(IReadOnlyList<string> availableNames)
        {
            if (availableNames == null) return string.Empty;
            var names = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < availableNames.Count && names.Count < MaxListedNames; i++)
            {
                var n = (availableNames[i] ?? string.Empty).Trim();
                if (n.Length == 0 || !seen.Add(n)) continue;
                names.Add(n);
            }
            if (names.Count == 0) return string.Empty;
            var sb = new StringBuilder();
            sb.Append("【场景背景】如需按剧情切换场景，可在回复中写〔场景:图片名〕（或〔场景:默认〕回默认背景）。");
            sb.Append("只在场景/氛围明显变化时偶尔使用；每次回复最多 1 个；不写=不改变；不要解释这一行。");
            sb.Append("只能从下列图片名中选择；图片名本身就是场景描述，必须完整照抄（含标点），不要缩写或改写；不确定就不写或不切换。");
            if (availableNames.Count > MaxListedNames) sb.Append("（仅列出前 ").Append(MaxListedNames).Append(" 张）");
            sb.Append("：");
            for (var i = 0; i < names.Count; i++) sb.Append("\n- ").Append(names[i]);
            return sb.ToString();
        }

        public static bool TryParseTag(string rawReply, out string name, out bool hasTag)
        {
            name = string.Empty;
            hasTag = false;
            if (string.IsNullOrEmpty(rawReply)) return false;
            var i = 0;
            while (i < rawReply.Length)
            {
                var open = rawReply.IndexOf('〔', i);
                if (open < 0) break;
                var close = rawReply.IndexOf('〕', open + 1);
                if (close < 0) break;
                var content = rawReply.Substring(open + 1, close - open - 1).Trim();
                i = close + 1;
                var keywordLength = 0;
                if (content.StartsWith("场景", StringComparison.Ordinal)) keywordLength = 2;
                else if (content.StartsWith("背景", StringComparison.Ordinal)) keywordLength = 2;
                if (keywordLength == 0) continue;
                var rest = content.Substring(keywordLength).TrimStart();
                if (rest.Length == 0 || (rest[0] != ':' && rest[0] != '：')) continue;
                var value = StripOuterQuotes(rest.Substring(1).Trim());
                hasTag = true;
                name = IsDefaultWord(value) ? string.Empty : value;
            }
            return hasTag;
        }

        private static string StripOuterQuotes(string text)
        {
            var value = (text ?? string.Empty).Trim();
            while (value.Length >= 2)
            {
                var a = value[0];
                var b = value[value.Length - 1];
                var pair = (a == '"' && b == '"') || (a == '\'' && b == '\'')
                    || (a == '“' && b == '”') || (a == '‘' && b == '’')
                    || (a == '「' && b == '」') || (a == '『' && b == '』');
                if (!pair) break;
                value = value.Substring(1, value.Length - 2).Trim();
            }
            return value;
        }

        public static string Hint(bool enabled, IReadOnlyList<string> names)
        {
            var total = names != null ? names.Count : 0;
            if (!enabled)
            {
                return "已关闭：不追加场景规则，也不执行〔场景:…〕标签；当前场景保留。";
            }
            if (total == 0)
            {
                return "图片库还没有图片，先点「图片库…」导入；空库不会追加规则。";
            }
            var listed = Math.Min(total, MaxListedNames);
            var more = total > MaxListedNames ? "（共 " + total + " 张，只列前 " + MaxListedNames + " 张）" : string.Empty;
            return "AI 可切换 " + listed + " 张" + more + "；每轮多耗一点 token（不额外调 API）；关闭后当前场景保留。";
        }
    }

    /// <summary>§4.9 语境视线 B 规则：仅提及对方或自动接话链才对视；方向读布局；回正不残留。</summary>
    public static class MultiTheaterGazeRules
    {
        public const float LookMagnitude = 0.65f;
        public const float HoldMin = 1.5f;
        public const float HoldTail = 0.8f;

        public static bool IsPeerReply(string cleanReply, string otherName, bool respondsToPeer, int chainIndex)
        {
            if (respondsToPeer || chainIndex > 0) return true;
            return MultiPromptBuilder.MentionsName(cleanReply, otherName);
        }

        /// <summary>对话自动对视总开关：关闭时任何 mention/接话链都不触发 AI 对视。</summary>
        public static bool ShouldPeerGaze(bool enabled, string cleanReply, string otherName,
            bool respondsToPeer, int chainIndex)
        {
            return enabled && IsPeerReply(cleanReply, otherName, respondsToPeer, chainIndex);
        }

        public static float HoldSeconds(int talkingMs)
        {
            return HoldSecondsForRemaining(talkingMs > 0 ? talkingMs / 1000f : 0f);
        }

        /// <summary>对视保持：max(1.5s, 剩余说话时长 + 0.8s)。</summary>
        public static float HoldSecondsForRemaining(float remainingSeconds)
        {
            var remaining = remainingSeconds > 0f ? remainingSeconds : 0f;
            return Math.Max(HoldMin, remaining + HoldTail);
        }

        public static float Direction(float aFraction, float bFraction)
        {
            return bFraction >= aFraction ? 1f : -1f;
        }

        public static float LookTarget(float direction, bool roleA, bool peer)
        {
            if (!peer) return 0f;
            return (roleA ? 1f : -1f) * direction * LookMagnitude;
        }
    }

    /// <summary>剧场切换时模型变更判定：相同不重载，不同按需加载。</summary>
    public static class MultiTheaterModelSwap
    {
        public static bool SameModels(string currentA, string currentB, string targetA, string targetB)
        {
            return string.Equals(currentA ?? string.Empty, targetA ?? string.Empty, StringComparison.Ordinal)
                && string.Equals(currentB ?? string.Empty, targetB ?? string.Empty, StringComparison.Ordinal);
        }

        public static void Plan(string currentA, string currentB, string targetA, string targetB,
            out bool needA, out bool needB)
        {
            needA = !string.Equals(currentA ?? string.Empty, targetA ?? string.Empty, StringComparison.Ordinal);
            needB = !string.Equals(currentB ?? string.Empty, targetB ?? string.Empty, StringComparison.Ordinal);
        }
    }

    /// <summary>统一加载门：画质重载/剧场加载期间所有入口不得并发启动模型加载。</summary>
    public static class MultiTheaterLoadGate
    {
        public static bool CanStartOperation(bool theaterLoading, bool qualityReloading, bool exiting)
        {
            return !exiting && !theaterLoading && !qualityReloading;
        }

        public static bool IsStaleResult(string targetSessionId, string currentSessionId, int gen, int currentGen)
        {
            return !MultiTheaterLoadGuard.IsCurrent(targetSessionId, currentSessionId, gen, currentGen);
        }
    }

    /// <summary>V2 已有当前剧场且含 A/B 时入口优先使用它，避免被桌面 active A 候选列表过滤。</summary>
    public static class MultiTheaterEntry
    {
        public static bool HasUsableCurrent(MultiTheaterInfo target)
        {
            if (target == null) return false;
            var a = target.modelAId ?? string.Empty;
            var b = target.modelBId ?? string.Empty;
            return b.Length > 0 && !string.Equals(a, b, StringComparison.Ordinal);
        }
    }

    /// <summary>删除当前剧场后的安全回退：优先其它可加载剧场，否则修复当前记录模型。</summary>
    public static class MultiTheaterDeleteFallback
    {
        public static bool IsLoadable(MultiTheaterInfo info, string[] availableIds, bool hasBuiltIn)
        {
            if (info == null) return false;
            var a = info.modelAId ?? string.Empty;
            var b = info.modelBId ?? string.Empty;
            if (b.Length == 0 || string.Equals(a, b, StringComparison.Ordinal)) return false;
            if (a.Length == 0)
            {
                if (!hasBuiltIn) return false;
            }
            else if (!Contains(availableIds, a))
            {
                return false;
            }

            return Contains(availableIds, b);
        }

        public static List<MultiTheaterInfo> ValidOthers(MultiTheaterListFile file, string failedId,
            string[] availableIds, bool hasBuiltIn)
        {
            var result = new List<MultiTheaterInfo>();
            if (file == null || file.theaters == null) return result;
            for (var i = 0; i < file.theaters.Count; i++)
            {
                var t = file.theaters[i];
                if (t == null || string.Equals(t.id, failedId ?? string.Empty, StringComparison.Ordinal)) continue;
                if (IsLoadable(t, availableIds, hasBuiltIn)) result.Add(t.Clone());
            }

            result.Sort((x, y) =>
            {
                var c = y.updatedAt.CompareTo(x.updatedAt);
                if (c != 0) return c;
                c = y.createdAt.CompareTo(x.createdAt);
                if (c != 0) return c;
                return string.CompareOrdinal(x.id, y.id);
            });
            return result;
        }

        public static MultiTheaterInfo RepairModels(MultiTheaterInfo info, string[] availableIds, bool hasBuiltIn)
        {
            if (info == null) return null;
            var ids = new List<string>();
            if (availableIds != null)
            {
                for (var i = 0; i < availableIds.Length; i++)
                {
                    var id = availableIds[i] ?? string.Empty;
                    if (id.Length > 0 && !ids.Contains(id)) ids.Add(id);
                }
            }

            var a = info.modelAId ?? string.Empty;
            var b = info.modelBId ?? string.Empty;
            if (a.Length == 0 ? !hasBuiltIn : !ids.Contains(a))
            {
                a = hasBuiltIn ? string.Empty : (ids.Count > 0 ? ids[0] : string.Empty);
            }

            if (b.Length == 0 || !ids.Contains(b) || string.Equals(a, b, StringComparison.Ordinal))
            {
                b = string.Empty;
                for (var i = 0; i < ids.Count; i++)
                {
                    if (!string.Equals(ids[i], a, StringComparison.Ordinal))
                    {
                        b = ids[i];
                        break;
                    }
                }
            }

            if (b.Length == 0 || string.Equals(a, b, StringComparison.Ordinal)) return null;
            if (a.Length == 0 && !hasBuiltIn) return null;
            if (string.Equals(a, info.modelAId ?? string.Empty, StringComparison.Ordinal)
                && string.Equals(b, info.modelBId ?? string.Empty, StringComparison.Ordinal))
            {
                return null;
            }

            var repaired = info.Clone();
            repaired.modelAId = a;
            repaired.modelAName = ChatConfigStore.MultiModelDisplayName(a);
            repaired.modelBId = b;
            repaired.modelBName = ChatConfigStore.MultiModelDisplayName(b);
            return repaired;
        }

        private static bool Contains(string[] ids, string id)
        {
            if (ids == null || string.IsNullOrEmpty(id)) return false;
            for (var i = 0; i < ids.Length; i++)
            {
                if (string.Equals(ids[i] ?? string.Empty, id, StringComparison.Ordinal)) return true;
            }

            return false;
        }
    }

    /// <summary>加载完成回调校验目标 sessionId + 请求代号，防止旧加载结果覆盖新选择。</summary>
    public static class MultiTheaterLoadGuard
    {
        public static bool IsCurrent(string targetSessionId, string currentTargetSessionId,
            int tokenGeneration, int currentGeneration)
        {
            if (tokenGeneration <= 0 || tokenGeneration != currentGeneration) return false;
            return string.Equals(targetSessionId ?? string.Empty, currentTargetSessionId ?? string.Empty,
                StringComparison.Ordinal);
        }
    }

    public sealed class MultiSpeechSlot
    {
        public string Role = "A";
        public string Text = string.Empty;
        public int DurationMs;
        public float StartAt;
        public float EndAt;
    }

    /// <summary>多人剧场单轮嘴型队列：单人说话、句间 200ms、空文本不入队；时间推进不依赖协程。</summary>
    public sealed class MultiSpeechQueue
    {
        public const float GapSeconds = 0.2f;
        private readonly List<MultiSpeechSlot> _pending = new List<MultiSpeechSlot>();

        public MultiSpeechSlot Active { get; private set; }
        public float NextStartAt { get; private set; }
        public int PendingCount { get { return _pending.Count; } }
        public float PendingTailEndAtForTest
        {
            get
            {
                if (_pending.Count > 0) return _pending[_pending.Count - 1].EndAt;
                return Active != null ? Active.EndAt : 0f;
            }
        }

        public MultiSpeechSlot Enqueue(string role, string text, int durationMs, float now)
        {
            if (durationMs <= 0 || string.IsNullOrEmpty(text)) return null;
            if (SpeechTiming.VisibleCharCount(text) <= 0) return null;
            float startAt;
            if (_pending.Count > 0)
            {
                startAt = Math.Max(now, _pending[_pending.Count - 1].EndAt + GapSeconds);
            }
            else if (Active != null)
            {
                startAt = Math.Max(now, Active.EndAt + GapSeconds);
            }
            else
            {
                startAt = Math.Max(now, NextStartAt);
            }

            var slot = new MultiSpeechSlot
            {
                Role = role ?? "A",
                Text = text,
                DurationMs = durationMs,
                StartAt = startAt,
                EndAt = startAt + (durationMs / 1000f)
            };
            _pending.Add(slot);
            return slot;
        }

        public MultiSpeechSlot Tick(float now)
        {
            if (Active != null && now >= Active.EndAt)
            {
                NextStartAt = Active.EndAt + GapSeconds;
                Active = null;
            }

            if (Active == null && _pending.Count > 0)
            {
                var next = _pending[0];
                var earliest = Math.Max(next.StartAt, NextStartAt);
                if (now >= earliest)
                {
                    _pending.RemoveAt(0);
                    next.StartAt = now;
                    next.EndAt = now + (next.DurationMs / 1000f);
                    Active = next;
                    var tail = next.EndAt;
                    for (var i = 0; i < _pending.Count; i++)
                    {
                        var queued = _pending[i];
                        queued.StartAt = tail + GapSeconds;
                        queued.EndAt = queued.StartAt + (queued.DurationMs / 1000f);
                        tail = queued.EndAt;
                    }

                    return next;
                }
            }

            return null;
        }

        public void Clear()
        {
            _pending.Clear();
            Active = null;
            NextStartAt = 0f;
        }
    }
}
