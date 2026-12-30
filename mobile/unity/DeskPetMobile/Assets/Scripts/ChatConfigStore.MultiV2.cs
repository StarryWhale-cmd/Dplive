using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DeskPet.Story;
using UnityEngine;

namespace DeskPet
{
    public static partial class ChatConfigStore
    {
        public const int MaxTheaters = 50;
        public const string DefaultTheaterTitle = "新剧场";
        public const int TheaterTitleMaxLength = 24;
        public const int MaxTheaterTransferBytes = 4 * 1024 * 1024;
        private static readonly Dictionary<string, long> TheaterHistoryEpochs =
            new Dictionary<string, long>(StringComparer.Ordinal);
        private static readonly object TheaterHistoryEpochLock = new object();

        public static long GetMultiTheaterHistoryEpoch(string theaterId)
        {
            var id = theaterId ?? string.Empty;
            lock (TheaterHistoryEpochLock)
            {
                long value;
                return TheaterHistoryEpochs.TryGetValue(id, out value) ? value : 0L;
            }
        }

        public static long BumpMultiTheaterHistoryEpoch(string theaterId)
        {
            var id = theaterId ?? string.Empty;
            lock (TheaterHistoryEpochLock)
            {
                long value;
                TheaterHistoryEpochs.TryGetValue(id, out value);
                value++;
                TheaterHistoryEpochs[id] = value;
                return value;
            }
        }

        public static string MultiTheaterListPath
        {
            get { return Path.Combine(DataRoot, "multi-theaters.json"); }
        }

        public static string MultiTheaterLivePath(string theaterId)
        {
            return Path.Combine(DataRoot, "multi-theater-hist-" + ModelKey(theaterId ?? string.Empty) + ".json");
        }

        public static string MultiTheaterArchivePath(string theaterId)
        {
            return Path.Combine(DataRoot, "multi-theater-archive-" + ModelKey(theaterId ?? string.Empty) + ".jsonl");
        }


        /// <summary>显式清除密钥：清全局共享 Key + 所有 A/B 角色覆盖 Key 并立即落盘；任一剧场/切模型/导入都不能复活。</summary>
        public static bool ClearSharedAndAllRoleApiKeys()
        {
            return ScrubStoredApiKeys(true);
        }

        public static string ModelConfigKeyToken(string modelId)
        {
            return ModelKey(modelId ?? string.Empty);
        }

        // ------------------------------------------------------------------ 列表读写 / 规范化

        public static bool HasStoredMultiTheaterData()
        {
            try
            {
                if (File.Exists(MultiTheaterListPath) || File.Exists(MultiTheaterListPath + ".bak")) return true;
                if (!Directory.Exists(DataRoot)) return false;
                if (Directory.GetFiles(DataRoot, "multi-hist-*.json").Length > 0) return true;
                if (Directory.GetFiles(DataRoot, "multi-archive-*.jsonl").Length > 0) return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChatConfigStore] 检查剧场数据失败：" + e.Message);
            }

            return false;
        }

        public static MultiTheaterListFile LoadMultiTheaterList()
        {
            return EnsureMultiTheaters(null, null);
        }

        public static MultiTheaterListFile EnsureMultiTheaters(string preferredAId, string preferredBId)
        {
            bool createdFresh;
            return EnsureMultiTheaters(preferredAId, preferredBId, out createdFresh);
        }

        public static MultiTheaterListFile EnsureMultiTheaters(string preferredAId, string preferredBId,
            out bool createdFresh)
        {
            createdFresh = false;
            var json = ReadWithBackup(MultiTheaterListPath);
            if (!string.IsNullOrEmpty(json))
            {
                try
                {
                    var loaded = JsonUtility.FromJson<MultiTheaterListFile>(json);
                    if (loaded != null && loaded.theaters != null && loaded.theaters.Count > 0)
                    {
                        var normalized = NormalizeMultiTheaterList(loaded, json);
                        if (normalized.theaters.Count > 0)
                        {
                            var sceneChanged = NormalizeSceneBackgroundsForLoad(normalized);
                            if (sceneChanged) SaveMultiTheaterList(normalized);
                            return normalized;
                        }
                    }
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[ChatConfigStore] 读剧场列表失败：" + e.Message);
                }
            }

            var migrated = MigrateOrCreateTheaters(preferredAId, preferredBId, out createdFresh);
            SaveMultiTheaterList(migrated);
            return migrated;
        }

        public static bool SaveMultiTheaterList(MultiTheaterListFile file)
        {
            var normalized = NormalizeMultiTheaterList(file, null);
            Directory.CreateDirectory(DataRoot);
            var json = JsonUtility.ToJson(normalized, true);
            if (!WriteJsonAtomic(MultiTheaterListPath, json)) return false;
            MirrorSafeBackup(MultiTheaterListPath, json);
            return true;
        }

        private static bool NormalizeSceneBackgroundsForLoad(MultiTheaterListFile file)
        {
            if (file == null || file.theaters == null) return false;
            var changed = false;
            for (var i = 0; i < file.theaters.Count; i++)
            {
                var t = file.theaters[i];
                if (t == null) continue;
                var raw = (t.sceneBg ?? string.Empty).Trim();
                if (raw.Length == 0) continue;
                var normalized = MultiSceneBackground.NormalizeName(raw);
                if (!string.Equals(raw, normalized, StringComparison.Ordinal))
                {
                    t.sceneBg = normalized;
                    changed = true;
                }
            }
            return changed;
        }

        public static int MultiTheaterSceneUsageCount(string name)
        {
            var target = (name ?? string.Empty).Trim();
            if (target.Length == 0) return 0;
            var file = LoadMultiTheaterList();
            var count = 0;
            for (var i = 0; i < file.theaters.Count; i++)
            {
                var t = file.theaters[i];
                if (t != null && string.Equals((t.sceneBg ?? string.Empty).Trim(), target, StringComparison.Ordinal))
                    count++;
            }
            return count;
        }

        public static bool TryRenameMultiTheaterSceneBackground(string oldName, string newName,
            out int changed, out string error)
        {
            changed = 0;
            error = string.Empty;
            var oldValue = (oldName ?? string.Empty).Trim();
            var newValue = (newName ?? string.Empty).Trim();
            if (oldValue.Length == 0 || newValue.Length == 0
                || string.Equals(oldValue, newValue, StringComparison.Ordinal)) return true;
            var file = LoadMultiTheaterList();
            for (var i = 0; i < file.theaters.Count; i++)
            {
                var t = file.theaters[i];
                if (t != null && string.Equals((t.sceneBg ?? string.Empty).Trim(), oldValue, StringComparison.Ordinal))
                {
                    t.sceneBg = newValue;
                    changed++;
                }
            }
            if (changed == 0) return true;
            if (!SaveMultiTheaterList(file))
            {
                changed = 0;
                error = "保存剧场场景引用失败";
                return false;
            }
            return true;
        }

        public static int ClearMultiTheaterSceneBackground(string name)
        {
            var target = (name ?? string.Empty).Trim();
            if (target.Length == 0) return 0;
            var file = LoadMultiTheaterList();
            var changed = 0;
            for (var i = 0; i < file.theaters.Count; i++)
            {
                var t = file.theaters[i];
                if (t != null && string.Equals((t.sceneBg ?? string.Empty).Trim(), target, StringComparison.Ordinal))
                {
                    t.sceneBg = string.Empty;
                    changed++;
                }
            }
            if (changed > 0) SaveMultiTheaterList(file);
            return changed;
        }

        private static MultiTheaterListFile NormalizeMultiTheaterList(MultiTheaterListFile raw, string json)
        {
            var result = new MultiTheaterListFile
            {
                version = 1,
                currentTheaterId = string.Empty,
                theaters = new List<MultiTheaterInfo>(),
                legacyMigrated = raw != null && raw.legacyMigrated
            };
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var now = NowMs();
            var missingExprField = !string.IsNullOrEmpty(json)
                && json.IndexOf("\"exprControl\"", StringComparison.Ordinal) < 0;
            if (raw != null && raw.theaters != null)
            {
                for (var i = 0; i < raw.theaters.Count && result.theaters.Count < MaxTheaters; i++)
                {
                    var item = raw.theaters[i];
                    if (item == null) continue;
                    var id = (item.id ?? string.Empty).Trim();
                    if (!IsValidSessionId(id) || !seen.Add(id)) continue;
                    var normalized = NormalizeMultiTheaterInfo(item, id, missingExprField);
                    if (normalized.createdAt <= 0) normalized.createdAt = now;
                    if (normalized.updatedAt <= 0) normalized.updatedAt = normalized.createdAt;
                    result.theaters.Add(normalized);
                }
            }

            if (result.theaters.Count > 0)
            {
                var current = raw != null ? raw.currentTheaterId ?? string.Empty : string.Empty;
                result.currentTheaterId = FindTheater(result, current) != null ? current : result.theaters[0].id;
            }

            return result;
        }

        private static MultiTheaterInfo NormalizeMultiTheaterInfo(MultiTheaterInfo raw, string id, bool missingExprField)
        {
            var result = raw ?? new MultiTheaterInfo();
            result.id = id ?? string.Empty;
            result.title = NormalizeTheaterTitle(result.title);
            result.modelAId = TrimRaw(result.modelAId, 128);
            result.modelBId = TrimRaw(result.modelBId, 128);
            result.modelAName = string.IsNullOrEmpty(result.modelAName)
                ? (result.modelAId.Length > 0 ? result.modelAId : "内置模型")
                : TrimRaw(result.modelAName, 128);
            result.modelBName = string.IsNullOrEmpty(result.modelBName)
                ? (result.modelBId.Length > 0 ? result.modelBId : "内置模型")
                : TrimRaw(result.modelBName, 128);
            if (result.personaA == null) result.personaA = new ChatPersona();
            if (result.personaB == null) result.personaB = new ChatPersona();
            result.personaA = NormalizeTheaterPersona(result.personaA);
            result.personaB = NormalizeTheaterPersona(result.personaB);
            result.world = TrimText(result.world, MaxTextLength * 2);
            result.mode = NormalizeMode(result.mode, null);
            if (missingExprField) result.exprControl = true;
            result.layout = NormalizeMultiLayout(result.layout ?? new MultiLayout(), result.modelBId, null);
            result.layout.bModelId = result.modelBId;
            result.font = NormalizeTheaterFont(result.font);
            result.bgPreset = MultiBackgroundStore.NormalizeActivePreset(result.bgPreset);
            result.bgLastPreset = MultiBackgroundStore.NormalizeBasePreset(result.bgLastPreset);
            result.sceneBg = TrimRaw(result.sceneBg, 40).Trim();
            return result;
        }

        private static ChatPersona NormalizeTheaterPersona(ChatPersona raw)
        {
            var p = raw ?? new ChatPersona();
            return new ChatPersona
            {
                name = TrimText(p.name, MaxNameLength),
                desc = TrimText(p.desc, MaxTextLength),
                style = TrimText(p.style, MaxTextLength),
                greeting = TrimText(p.greeting, MaxTextLength),
                freePrompt = TrimText(p.freePrompt, MaxFreePromptLength),
                freePromptEnabled = p.freePromptEnabled
            };
        }

        private static StoryFontSettings NormalizeTheaterFont(StoryFontSettings raw)
        {
            var f = raw ?? new StoryFontSettings();
            var size = float.IsNaN(f.size) || float.IsInfinity(f.size) ? 13.5f : f.size;
            var line = float.IsNaN(f.line) || float.IsInfinity(f.line) ? 1.75f : f.line;
            return new StoryFontSettings
            {
                family = StoryFonts.Normalize(f.family),
                size = Mathf.Clamp(size, 11f, 24f),
                line = Mathf.Clamp(line, 1.2f, 2.6f)
            };
        }

        private static MultiTheaterInfo FindTheater(MultiTheaterListFile file, string theaterId)
        {
            if (file == null || file.theaters == null || string.IsNullOrEmpty(theaterId)) return null;
            for (var i = 0; i < file.theaters.Count; i++)
            {
                var t = file.theaters[i];
                if (t != null && string.Equals(t.id, theaterId, StringComparison.Ordinal)) return t;
            }

            return null;
        }

        public static MultiTheaterInfo GetMultiTheater(string theaterId)
        {
            var file = EnsureMultiTheaters(null, null);
            var found = FindTheater(file, theaterId);
            return found != null ? found.Clone() : null;
        }

        public static MultiTheaterInfo GetCurrentMultiTheater()
        {
            var file = EnsureMultiTheaters(null, null);
            var current = FindTheater(file, file.currentTheaterId);
            if (current == null && file.theaters.Count > 0) current = file.theaters[0];
            return current != null ? current.Clone() : null;
        }

        public static bool SaveMultiTheaterInfo(MultiTheaterInfo info, out string error)
        {
            error = string.Empty;
            if (info == null || string.IsNullOrEmpty(info.id))
            {
                error = "剧场不存在";
                return false;
            }

            var file = EnsureMultiTheaters(null, null);
            var index = -1;
            for (var i = 0; i < file.theaters.Count; i++)
            {
                if (string.Equals(file.theaters[i].id, info.id, StringComparison.Ordinal))
                {
                    index = i;
                    break;
                }
            }

            if (index < 0)
            {
                error = "剧场不存在";
                return false;
            }

            var normalized = NormalizeMultiTheaterInfo(info.Clone(), info.id, false);
            file.theaters[index] = normalized;
            if (!SaveMultiTheaterList(file))
            {
                error = "保存剧场失败";
                return false;
            }

            return true;
        }

        public static bool RenameMultiTheater(string theaterId, string title, out string normalizedTitle,
            out string error)
        {
            normalizedTitle = string.Empty;
            error = string.Empty;
            var singleLine = (title ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
            if (singleLine.Length == 0)
            {
                error = "标题不能为空";
                return false;
            }

            if (singleLine.Length > SessionTitleMaxLength)
            {
                error = "标题过长（最多 " + SessionTitleMaxLength + " 字）";
                return false;
            }

            var file = EnsureMultiTheaters(null, null);
            var target = FindTheater(file, theaterId);
            if (target == null)
            {
                error = "剧场不存在";
                return false;
            }

            target.title = NormalizeTheaterTitle(singleLine);
            target.manualTitle = true;
            target.updatedAt = NowMs();
            if (!SaveMultiTheaterList(file))
            {
                error = "保存剧场标题失败";
                return false;
            }

            normalizedTitle = target.title;
            return true;
        }

        public static bool SaveMultiTheaterLayout(string theaterId, MultiLayout layout, out string error)
        {
            error = string.Empty;
            var file = EnsureMultiTheaters(null, null);
            var target = FindTheater(file, theaterId);
            if (target == null)
            {
                error = "剧场不存在";
                return false;
            }

            var normalized = NormalizeMultiLayout(layout ?? new MultiLayout(), target.modelBId, null);
            normalized.bModelId = target.modelBId;
            target.layout = normalized;
            target.updatedAt = NowMs();
            if (!SaveMultiTheaterList(file))
            {
                error = "保存布局失败";
                return false;
            }

            return true;
        }

        public static bool SwitchCurrentMultiTheater(string theaterId, out string error)
        {
            error = string.Empty;
            var file = EnsureMultiTheaters(null, null);
            var target = FindTheater(file, theaterId);
            if (target == null)
            {
                error = "剧场不存在";
                return false;
            }

            file.currentTheaterId = target.id;
            if (!SaveMultiTheaterList(file))
            {
                error = "切换剧场保存失败";
                return false;
            }

            return true;
        }

        // ------------------------------------------------------------------ 旧 D-2 V1 迁移 / 默认剧场

        private static string NextTheaterId(MultiTheaterListFile file)
        {
            var max = 0;
            if (file != null && file.theaters != null)
            {
                for (var i = 0; i < file.theaters.Count; i++)
                {
                    var id = file.theaters[i] != null ? file.theaters[i].id : string.Empty;
                    if (id.Length > 1 && id[0] == 's')
                    {
                        int parsed;
                        if (int.TryParse(id.Substring(1), out parsed) && parsed > max) max = parsed;
                    }
                }
            }

            return "s" + (max + 1);
        }

        public static string BuildMultiTheaterTitle(List<MultiMessage> messages)
        {
            if (messages == null) return DefaultTheaterTitle;
            for (var i = 0; i < messages.Count; i++)
            {
                var m = messages[i];
                if (m == null || !string.Equals(m.who, "user", StringComparison.Ordinal)) continue;
                var raw = (m.content ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
                if (raw.Length == 0) continue;
                var sb = new StringBuilder();
                var collapsedSpace = false;
                for (var c = 0; c < raw.Length && sb.Length < 16; c++)
                {
                    var ch = raw[c];
                    if (char.IsWhiteSpace(ch))
                    {
                        if (!collapsedSpace && sb.Length > 0) sb.Append(' ');
                        collapsedSpace = true;
                        continue;
                    }

                    collapsedSpace = false;
                    sb.Append(ch);
                }

                var summary = sb.ToString().Trim();
                if (raw.Length > 16 && summary.Length > 0 && !summary.EndsWith("…", StringComparison.Ordinal))
                {
                    summary += "…";
                }

                return NormalizeTheaterTitle(summary);
            }

            return DefaultTheaterTitle;
        }

        private static string NormalizeTheaterTitle(string title)
        {
            var singleLine = (title ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
            var trimmed = TrimRaw(singleLine, TheaterTitleMaxLength).Trim();
            return trimmed.Length > 0 ? trimmed : DefaultTheaterTitle;
        }

        private static MultiTheaterListFile MigrateOrCreateTheaters(string preferredAId, string preferredBId,
            out bool createdFresh)
        {
            createdFresh = false;
            var now = NowMs();
            var file = new MultiTheaterListFile
            {
                version = 1,
                currentTheaterId = string.Empty,
                theaters = new List<MultiTheaterInfo>(),
                legacyMigrated = true
            };
            var app = SettingsStore.Current;
            var legacyMulti = LoadMultiSettings();
            var activeA = app != null ? app.activeModelId ?? string.Empty : string.Empty;
            var lastB = legacyMulti.lastBModelId ?? string.Empty;
            var candidates = CollectKnownModelIds(activeA, lastB);
            var pairKeys = new List<string>();
            var seenPairs = new HashSet<string>(StringComparer.Ordinal);
            var pairTimes = new Dictionary<string, long>(StringComparer.Ordinal);

            if (Directory.Exists(DataRoot))
            {
                var histFiles = Directory.GetFiles(DataRoot, "multi-hist-*.json");
                for (var i = 0; i < histFiles.Length; i++)
                {
                    var key = FileNamePart(histFiles[i], "multi-hist-", ".json");
                    if (key.Length == 0) continue;
                    if (seenPairs.Add(key)) pairKeys.Add(key);
                    TrackLatest(pairTimes, key, histFiles[i]);
                }

                var archiveFiles = Directory.GetFiles(DataRoot, "multi-archive-*.jsonl");
                for (var i = 0; i < archiveFiles.Length; i++)
                {
                    var key = FileNamePart(archiveFiles[i], "multi-archive-", ".jsonl");
                    if (key.Length == 0) continue;
                    if (seenPairs.Add(key)) pairKeys.Add(key);
                    TrackLatest(pairTimes, key, archiveFiles[i]);
                }
            }

            var legacyStoryBgPreset = app != null
                ? MultiBackgroundStore.NormalizeBasePreset(app.storyBackground)
                : MultiBackgroundStore.PresetDefault;
            var legacyStoryFont = app != null && app.storyFont != null
                ? new StoryFontSettings
                {
                    family = StoryFonts.Normalize(app.storyFont.family),
                    size = Mathf.Clamp(app.storyFont.size, 11f, 24f),
                    line = Mathf.Clamp(app.storyFont.line, 1.2f, 2.6f)
                }
                : new StoryFontSettings();
            var legacyCustomBg = CopyLegacyTheaterBackgroundSource();

            var pairToId = new Dictionary<string, string>(StringComparer.Ordinal);
            if (pairKeys.Count > 0)
            {
                for (var i = 0; i < pairKeys.Count; i++)
                {
                    var pairKey = pairKeys[i];
                    string aId;
                    string bId;
                    if (!ResolvePairKey(pairKey, candidates, out aId, out bId)) continue;
                    var info = BuildMigratedTheater(file, pairKey, aId, bId, legacyMulti, legacyStoryBgPreset,
                        legacyStoryFont, legacyCustomBg, now);
                    if (info == null) continue;
                    file.theaters.Add(info);
                    pairToId[pairKey] = info.id;
                }
            }

            if (file.theaters.Count == 0)
            {
                createdFresh = true;
                var a = preferredAId ?? activeA;
                var b = preferredBId ?? lastB;
                if (b.Length > 0 && string.Equals(a, b, StringComparison.Ordinal)) b = string.Empty;
                var messages = new List<MultiMessage>();
                MultiLayout layout = null;
                if (!string.IsNullOrEmpty(b))
                {
                    var layoutPath = MultiLayoutPath(b);
                    if (File.Exists(layoutPath) || File.Exists(layoutPath + ".bak")) layout = LoadMultiLayout(b);
                }

                var info = CreateTheaterInfoFromLegacy(file, a ?? string.Empty, b ?? string.Empty, messages,
                    legacyMulti, legacyStoryBgPreset, legacyStoryFont, legacyCustomBg, now, layout);
                info.title = DefaultTheaterTitle;
                file.theaters.Add(info);
                file.currentTheaterId = info.id;
            }
            else
            {
                var desiredPair = MultiPairKey(activeA, lastB);
                string currentId;
                if (lastB.Length > 0 && pairToId.TryGetValue(desiredPair, out currentId))
                {
                    file.currentTheaterId = currentId;
                }
                else
                {
                    var latestKey = string.Empty;
                    long latest = long.MinValue;
                    foreach (var pair in pairTimes)
                    {
                        if (pair.Value > latest)
                        {
                            latest = pair.Value;
                            latestKey = pair.Key;
                        }
                    }

                    if (latestKey.Length > 0 && pairToId.ContainsKey(latestKey))
                    {
                        file.currentTheaterId = pairToId[latestKey];
                    }
                    else
                    {
                        file.currentTheaterId = file.theaters[0].id;
                    }
                }
            }

            return file;
        }

        private static MultiTheaterInfo BuildMigratedTheater(MultiTheaterListFile file, string pairKey,
            string aId, string bId, MultiSettings legacyMulti, string legacyBgPreset, StoryFontSettings font,
            string legacyCustomBgPath, long now)
        {
            var messages = ReadLegacyPairHistory(pairKey);
            var layout = !string.IsNullOrEmpty(bId) ? LoadMultiLayout(bId) : new MultiLayout();
            return CreateTheaterInfoFromLegacy(file, aId, bId, messages, legacyMulti, legacyBgPreset, font,
                legacyCustomBgPath, now, layout);
        }

        private static MultiTheaterInfo CreateTheaterInfoFromLegacy(MultiTheaterListFile file, string aId,
            string bId, List<MultiMessage> messages, MultiSettings legacyMulti, string legacyBgPreset,
            StoryFontSettings font, string legacyCustomBgPath, long now, MultiLayout layout)
        {
            var id = NextTheaterId(file);
            var info = new MultiTheaterInfo
            {
                id = id,
                title = BuildMultiTheaterTitle(messages),
                createdAt = now,
                updatedAt = now,
                modelAId = aId ?? string.Empty,
                modelAName = MultiModelDisplayName(aId),
                modelBId = bId ?? string.Empty,
                modelBName = MultiModelDisplayName(bId),
                world = TrimText(legacyMulti != null ? legacyMulti.world : string.Empty, MaxTextLength * 2),
                mode = NormalizeMode(legacyMulti != null ? legacyMulti.mode : "random", null),
                exprControl = legacyMulti == null || legacyMulti.exprControl,
                personaA = LegacyPersona(aId),
                personaB = LegacyPersona(bId),
                layout = NormalizeMultiLayout(MultiTheaterInfo.CloneLayout(layout), bId ?? string.Empty, null),
                font = NormalizeTheaterFont(font),
                bgPreset = MultiBackgroundStore.NormalizeActivePreset(legacyBgPreset),
                bgLastPreset = MultiBackgroundStore.NormalizeBasePreset(legacyBgPreset)
            };
            info.layout.bModelId = info.modelBId;
            if (!string.IsNullOrEmpty(legacyCustomBgPath) && File.Exists(legacyCustomBgPath))
            {
                var copied = MultiBackgroundStore.SaveFromFile(info.id, legacyCustomBgPath);
                if (copied == MultiBackgroundSaveResult.Ok)
                {
                    info.bgPreset = MultiBackgroundStore.PresetCustom;
                    info.bgLastPreset = MultiBackgroundStore.NormalizeBasePreset(legacyBgPreset);
                }
            }

            WriteTheaterHistoryFiles(info.id, messages, true);
            return info;
        }

        private static ChatPersona LegacyPersona(string modelId)
        {
            if (string.IsNullOrEmpty(modelId)) return new ChatPersona();
            var cfg = LoadModelConfig(modelId);
            var p = cfg.persona != null ? cfg.persona.Clone() : new ChatPersona();
            // V1 多人的自由 prompt 未启用；单人聊天的自由 prompt 不迁移进剧场人设
            p.freePrompt = string.Empty;
            p.freePromptEnabled = false;
            return p;
        }

        private static string CopyLegacyTheaterBackgroundSource()
        {
            try
            {
                if (!StoryBackgroundStore.HasCustom("multi", "theater")) return string.Empty;
                return StoryBackgroundStore.GetImagePath("multi", "theater") ?? string.Empty;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChatConfigStore] 读取旧剧场背景失败：" + e.Message);
                return string.Empty;
            }
        }

        private static void TrackLatest(Dictionary<string, long> times, string key, string path)
        {
            try
            {
                var ticks = File.GetLastWriteTimeUtc(path).Ticks;
                long existing;
                if (!times.TryGetValue(key, out existing) || ticks > existing) times[key] = ticks;
            }
            catch (Exception)
            {
                // 时间戳读取失败只影响当前剧场选择，不影响迁移
            }
        }

        private static string FileNamePart(string path, string prefix, string suffix)
        {
            var name = Path.GetFileName(path ?? string.Empty);
            if (!name.StartsWith(prefix, StringComparison.Ordinal)) return string.Empty;
            if (!name.EndsWith(suffix, StringComparison.Ordinal)) return string.Empty;
            if (name.Length <= prefix.Length + suffix.Length) return string.Empty;
            return name.Substring(prefix.Length, name.Length - prefix.Length - suffix.Length);
        }

        private static List<string> CollectKnownModelIds(string activeA, string lastB)
        {
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            Action<string> add = value =>
            {
                var v = value ?? string.Empty;
                if (seen.Add(v)) result.Add(v);
            };
            add(string.Empty);
            try
            {
                var modelsRoot = Path.Combine(Application.persistentDataPath, "models");
                if (Directory.Exists(modelsRoot))
                {
                    var dirs = Directory.GetDirectories(modelsRoot);
                    Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
                    for (var i = 0; i < dirs.Length; i++)
                    {
                        var name = Path.GetFileName(dirs[i]);
                        if (!string.IsNullOrEmpty(name) && !name.StartsWith(".", StringComparison.Ordinal))
                        {
                            add(name);
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChatConfigStore] 扫描模型目录失败：" + e.Message);
            }

            add(activeA);
            add(lastB);
            return result;
        }

        private static bool ResolvePairKey(string pairKey, List<string> candidates, out string aId, out string bId)
        {
            aId = string.Empty;
            bId = string.Empty;
            if (string.IsNullOrEmpty(pairKey)) return false;
            for (var i = 0; i < candidates.Count; i++)
            {
                var keyA = ModelKey(candidates[i]);
                var prefix = keyA + "_";
                if (!pairKey.StartsWith(prefix, StringComparison.Ordinal)) continue;
                var rest = pairKey.Substring(prefix.Length);
                for (var j = 0; j < candidates.Count; j++)
                {
                    if (string.Equals(ModelKey(candidates[j]), rest, StringComparison.Ordinal))
                    {
                        aId = candidates[i];
                        bId = candidates[j];
                        return true;
                    }
                }
            }

            return ParsePairKeyFallback(pairKey, out aId, out bId);
        }

        private static bool ParsePairKeyFallback(string pairKey, out string aId, out string bId)
        {
            aId = string.Empty;
            bId = string.Empty;
            for (var i = 1; i < pairKey.Length - 1; i++)
            {
                if (pairKey[i] != '_') continue;
                var left = pairKey.Substring(0, i);
                var right = pairKey.Substring(i + 1);
                if (!IsModelKeyToken(left) || !IsModelKeyToken(right)) continue;
                aId = RawIdFromToken(left);
                bId = RawIdFromToken(right);
                return true;
            }

            return false;
        }

        private static bool IsModelKeyToken(string token)
        {
            if (string.IsNullOrEmpty(token)) return false;
            if (string.Equals(token, "default", StringComparison.Ordinal)) return true;
            if (token.Length < 10) return false;
            if (token[token.Length - 9] != '_') return false;
            for (var i = token.Length - 8; i < token.Length; i++)
            {
                var c = token[i];
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return false;
            }

            return true;
        }

        private static string RawIdFromToken(string token)
        {
            if (string.Equals(token, "default", StringComparison.Ordinal)) return string.Empty;
            return token.Substring(0, token.Length - 9);
        }

        private static string ResolveModelIdFromKey(string modelKey, List<string> candidates)
        {
            for (var i = 0; i < candidates.Count; i++)
            {
                if (string.Equals(ModelKey(candidates[i]), modelKey, StringComparison.Ordinal)) return candidates[i];
            }

            return IsModelKeyToken(modelKey) ? RawIdFromToken(modelKey) : string.Empty;
        }

        public static string MultiModelDisplayName(string modelId)
        {
            var id = modelId ?? string.Empty;
            if (id.Length == 0) return "内置模型";
            try
            {
                var modelsRoot = Path.Combine(Application.persistentDataPath, "models");
                var library = new DeskPet.Import.ModelLibrary(modelsRoot, new PetSettings(), null);
                var entry = library.Get(id);
                if (entry != null && !entry.IsBuiltIn)
                {
                    if (!string.IsNullOrEmpty(entry.DisplayName)) return TrimRaw(entry.DisplayName, 128);
                    if (entry.Meta != null && !string.IsNullOrEmpty(entry.Meta.displayName))
                    {
                        return TrimRaw(entry.Meta.displayName, 128);
                    }
                }
            }
            catch (Exception)
            {
                // 模型库不可用时退回 modelId 作为显示名
            }

            return TrimRaw(id, 128);
        }

        private static List<MultiMessage> ReadLegacyPairHistory(string pairKey)
        {
            var result = new List<MultiMessage>();
            var archivePath = Path.Combine(DataRoot, "multi-archive-" + pairKey + ".jsonl");
            try
            {
                if (File.Exists(archivePath))
                {
                    var lines = File.ReadAllLines(archivePath, Encoding.UTF8);
                    for (var i = 0; i < lines.Length; i++)
                    {
                        var line = (lines[i] ?? string.Empty).Trim();
                        if (line.Length == 0) continue;
                        try
                        {
                            var msg = JsonUtility.FromJson<MultiMessage>(line);
                            if (msg == null) continue;
                            var who = NormalizeWho(msg.who);
                            if (who.Length == 0) continue;
                            result.Add(new MultiMessage(who, msg.content ?? string.Empty));
                        }
                        catch (Exception)
                        {
                            // 归档单行损坏只跳过该行
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChatConfigStore] 迁移读取旧剧场归档失败：" + e.Message);
            }

            var livePath = Path.Combine(DataRoot, "multi-hist-" + pairKey + ".json");
            var json = ReadWithBackup(livePath);
            if (!string.IsNullOrEmpty(json))
            {
                try
                {
                    var loaded = JsonUtility.FromJson<MultiHistoryFile>(json);
                    if (loaded != null && loaded.messages != null)
                    {
                        for (var i = 0; i < loaded.messages.Count; i++)
                        {
                            var msg = loaded.messages[i];
                            if (msg == null) continue;
                            var who = NormalizeWho(msg.who);
                            if (who.Length == 0) continue;
                            result.Add(new MultiMessage(who, msg.content ?? string.Empty));
                        }
                    }
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[ChatConfigStore] 迁移读取旧剧场历史失败：" + e.Message);
                }
            }

            return result;
        }

        // ------------------------------------------------------------------ 新建 / 删除

        public static bool CreateMultiTheater(out MultiTheaterInfo created, out string error)
        {
            created = null;
            error = string.Empty;
            var file = EnsureMultiTheaters(null, null);
            if (file.theaters.Count >= MaxTheaters)
            {
                error = "剧场数量已达上限（" + MaxTheaters + "），请先删除不用的剧场";
                return false;
            }

            var current = FindTheater(file, file.currentTheaterId) ?? file.theaters[0];
            var now = NowMs();
            var next = current.Clone();
            next.id = NextTheaterId(file);
            next.title = DefaultTheaterTitle;
            next.manualTitle = false;
            next.createdAt = now;
            next.updatedAt = now;
            next.bgPreset = MultiBackgroundStore.NormalizeActivePreset(current.bgPreset);
            next.bgLastPreset = MultiBackgroundStore.NormalizeBasePreset(current.bgLastPreset);
            next.sceneBg = string.Empty;
            var copiedCustom = false;
            if (MultiBackgroundStore.HasCustom(current.id))
            {
                var copyResult = MultiBackgroundStore.CopyCustom(current.id, next.id);
                if (copyResult != MultiBackgroundSaveResult.Ok)
                {
                    error = "复制背景图失败";
                    return false;
                }

                copiedCustom = true;
                next.bgPreset = MultiBackgroundStore.PresetCustom;
            }
            else if (next.bgPreset == MultiBackgroundStore.PresetCustom)
            {
                next.bgPreset = MultiBackgroundStore.PresetDefault;
            }

            file.theaters.Add(next);
            file.currentTheaterId = next.id;
            if (!SaveMultiTheaterList(file))
            {
                if (copiedCustom) MultiBackgroundStore.Delete(next.id);
                error = "新建剧场保存失败";
                return false;
            }

            created = next.Clone();
            return true;
        }

        public static bool DeleteMultiTheater(string theaterId, out string nextCurrentId,
            out bool replacementCreated, out string error)
        {
            nextCurrentId = string.Empty;
            replacementCreated = false;
            error = string.Empty;
            var file = EnsureMultiTheaters(null, null);
            var target = FindTheater(file, theaterId);
            if (target == null)
            {
                error = "剧场不存在";
                return false;
            }

            var deletingCurrent = string.Equals(file.currentTheaterId, target.id, StringComparison.Ordinal);
            var newIdForReplacement = NextTheaterId(file);
            file.theaters.Remove(target);
            if (file.theaters.Count == 0)
            {
                var now = NowMs();
                var replacement = BuildEmptyTheater(newIdForReplacement, target, now);
                file.theaters.Add(replacement);
                file.currentTheaterId = replacement.id;
                replacementCreated = true;
            }
            else if (deletingCurrent)
            {
                var recent = file.theaters[0];
                for (var i = 1; i < file.theaters.Count; i++)
                {
                    var t = file.theaters[i];
                    if (t.updatedAt > recent.updatedAt
                        || (t.updatedAt == recent.updatedAt && t.createdAt > recent.createdAt))
                    {
                        recent = t;
                    }
                }

                file.currentTheaterId = recent.id;
            }

            if (!SaveMultiTheaterList(file))
            {
                error = "删除剧场保存失败";
                return false;
            }

            DeleteTheaterStorageFiles(target.id);
            nextCurrentId = file.currentTheaterId;
            return true;
        }

        private static MultiTheaterInfo BuildEmptyTheater(string id, MultiTheaterInfo previous, long now)
        {
            return new MultiTheaterInfo
            {
                id = id,
                title = DefaultTheaterTitle,
                createdAt = now,
                updatedAt = now,
                modelAId = previous != null ? previous.modelAId : string.Empty,
                modelAName = previous != null ? previous.modelAName : "内置模型",
                modelBId = previous != null ? previous.modelBId : string.Empty,
                modelBName = previous != null ? previous.modelBName : "内置模型",
                world = string.Empty,
                mode = "random",
                exprControl = true,
                personaA = new ChatPersona(),
                personaB = new ChatPersona(),
                layout = new MultiLayout(),
                font = new StoryFontSettings(),
                bgPreset = MultiBackgroundStore.PresetDefault,
                bgLastPreset = MultiBackgroundStore.PresetDefault
            };
        }

        private static void DeleteTheaterStorageFiles(string theaterId)
        {
            var live = MultiTheaterLivePath(theaterId);
            TryDeleteFile(live);
            TryDeleteFile(live + ".bak");
            TryDeleteFile(live + ".tmp");
            TryDeleteFile(live + ".recover-old");
            var archive = MultiTheaterArchivePath(theaterId);
            TryDeleteFile(archive);
            TryDeleteFile(archive + ".bak");
            TryDeleteFile(archive + ".tmp");
            MultiBackgroundStore.Delete(theaterId);
        }

        // ------------------------------------------------------------------ 历史（live 200 + 归档）

        public static List<MultiMessage> LoadMultiTheaterHistory(string theaterId)
        {
            return LoadLiveTheater(theaterId);
        }

        private static List<MultiMessage> LoadLiveTheater(string theaterId)
        {
            var json = ReadWithBackup(MultiTheaterLivePath(theaterId));
            if (string.IsNullOrEmpty(json)) return new List<MultiMessage>();
            try
            {
                var loaded = JsonUtility.FromJson<MultiHistoryFile>(json);
                var all = NormalizeTheaterMessages(loaded != null ? loaded.messages : null);
                if (all.Count <= HistoryStoreLimit) return all;
                return all.GetRange(all.Count - HistoryStoreLimit, HistoryStoreLimit);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChatConfigStore] 读剧场历史失败：" + e.Message);
                return new List<MultiMessage>();
            }
        }

        public static List<MultiMessage> LoadMultiTheaterArchive(string theaterId)
        {
            var result = new List<MultiMessage>();
            var path = MultiTheaterArchivePath(theaterId);
            try
            {
                if (!File.Exists(path)) return result;
                var lines = File.ReadAllLines(path, Encoding.UTF8);
                for (var i = 0; i < lines.Length; i++)
                {
                    var line = (lines[i] ?? string.Empty).Trim();
                    if (line.Length == 0) continue;
                    try
                    {
                        var msg = JsonUtility.FromJson<MultiMessage>(line);
                        if (msg == null) continue;
                        var who = NormalizeWho(msg.who);
                        if (who.Length == 0) continue;
                        result.Add(new MultiMessage(who, msg.content ?? string.Empty));
                    }
                    catch (Exception)
                    {
                        // 归档单行损坏只跳过该行
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChatConfigStore] 读剧场归档失败：" + e.Message);
            }

            return result;
        }

        public static List<MultiMessage> LoadMultiTheaterFullHistory(string theaterId)
        {
            var all = LoadMultiTheaterArchive(theaterId);
            all.AddRange(LoadLiveTheater(theaterId));
            return all;
        }

        private static List<MultiMessage> NormalizeTheaterMessages(List<MultiMessage> source)
        {
            var result = new List<MultiMessage>();
            if (source == null) return result;
            for (var i = 0; i < source.Count; i++)
            {
                var m = source[i];
                if (m == null) continue;
                var who = NormalizeWho(m.who);
                if (who.Length == 0) continue;
                result.Add(new MultiMessage(who, m.content ?? string.Empty));
            }

            return result;
        }

        public static bool TrySaveMultiTheaterHistory(string theaterId, List<MultiMessage> messages)
        {
            var id = theaterId ?? string.Empty;
            var all = NormalizeTheaterMessages(messages);
            var overflowCount = Mathf.Max(0, all.Count - HistoryStoreLimit);
            var overflow = overflowCount > 0 ? all.GetRange(0, overflowCount) : new List<MultiMessage>();
            var live = overflowCount > 0 ? all.GetRange(overflowCount, all.Count - overflowCount) : all;
            var archivePath = MultiTheaterArchivePath(id);
            var livePath = MultiTheaterLivePath(id);
            byte[] oldArchive = ReadRawBytes(archivePath);
            byte[] oldLive = ReadRawBytes(livePath);
            var listBytes = ReadRawBytes(MultiTheaterListPath);

            if (overflow.Count > 0 && !AppendTheaterArchive(id, overflow))
            {
                return false;
            }

            if (!WriteTheaterLive(id, live))
            {
                if (overflow.Count > 0) TryRestoreFile(archivePath, oldArchive);
                return false;
            }

            var file = EnsureMultiTheaters(null, null);
            var target = FindTheater(file, id);
            if (target == null)
            {
                // 已删除的剧场不再复活，旧回合回复直接丢弃
                TryRestoreFile(livePath, oldLive);
                TryRestoreFile(archivePath, oldArchive);
                return false;
            }

            var titleIsDefault = string.IsNullOrEmpty(target.title)
                || string.Equals(target.title, DefaultTheaterTitle, StringComparison.Ordinal);
            if (titleIsDefault && !target.manualTitle) target.title = BuildMultiTheaterTitle(all);
            target.updatedAt = NowMs();
            if (!SaveMultiTheaterList(file))
            {
                TryRestoreFile(livePath, oldLive);
                TryRestoreFile(archivePath, oldArchive);
                TryRestoreFile(MultiTheaterListPath, listBytes);
                return false;
            }

            return true;
        }

        public static void SaveMultiTheaterHistory(string theaterId, List<MultiMessage> messages)
        {
            if (!TrySaveMultiTheaterHistory(theaterId, messages))
            {
                Debug.LogWarning("[ChatConfigStore] 保存剧场历史失败");
            }
        }

        public static bool ReplaceMultiTheaterHistory(string theaterId, List<MultiMessage> messages)
        {
            return WriteTheaterHistoryFiles(theaterId, messages, true);
        }

        private static bool WriteTheaterHistoryFiles(string theaterId, List<MultiMessage> messages, bool replacing)
        {
            var all = NormalizeTheaterMessages(messages);
            var overflowCount = Mathf.Max(0, all.Count - HistoryStoreLimit);
            var overflow = overflowCount > 0 ? all.GetRange(0, overflowCount) : new List<MultiMessage>();
            var live = overflowCount > 0 ? all.GetRange(overflowCount, all.Count - overflowCount) : all;
            var archivePath = MultiTheaterArchivePath(theaterId);
            var livePath = MultiTheaterLivePath(theaterId);
            byte[] oldArchive = ReadRawBytes(archivePath);
            byte[] oldLive = ReadRawBytes(livePath);
            if (!WriteTheaterArchive(archivePath, overflow))
            {
                return false;
            }

            if (!WriteTheaterLive(theaterId, live))
            {
                TryRestoreFile(archivePath, oldArchive);
                TryRestoreFile(livePath, oldLive);
                return false;
            }

            return true;
        }

        public static bool ClearMultiTheaterHistory(string theaterId, out string error)
        {
            error = string.Empty;
            var id = theaterId ?? string.Empty;
            var file = EnsureMultiTheaters(null, null);
            var target = FindTheater(file, id);
            if (target == null)
            {
                error = "剧场不存在";
                return false;
            }

            var livePath = MultiTheaterLivePath(id);
            var archivePath = MultiTheaterArchivePath(id);
            var oldLive = ReadRawBytes(livePath);
            var oldArchive = ReadRawBytes(archivePath);
            var oldList = ReadRawBytes(MultiTheaterListPath);
            var json = JsonUtility.ToJson(new MultiHistoryFile { pairKey = id, messages = new List<MultiMessage>() }, true);
            Directory.CreateDirectory(DataRoot);
            var saved = WriteJsonAtomic(livePath, json);
            if (!saved)
            {
                try
                {
                    File.WriteAllText(livePath, json, new UTF8Encoding(false));
                    saved = true;
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[ChatConfigStore] 清空剧场历史写主文件失败：" + e.Message);
                }
            }

            if (!saved)
            {
                error = "清空剧场记录失败";
                return false;
            }

            MirrorSafeBackup(livePath, json);
            TryDeleteFile(archivePath);
            TryDeleteFile(archivePath + ".bak");
            TryDeleteFile(archivePath + ".tmp");
            target.title = DefaultTheaterTitle;
            target.manualTitle = false;
            target.updatedAt = NowMs();
            if (!SaveMultiTheaterList(file))
            {
                TryRestoreFile(livePath, oldLive);
                TryRestoreFile(archivePath, oldArchive);
                TryRestoreFile(MultiTheaterListPath, oldList);
                error = "清空剧场记录失败";
                return false;
            }

            BumpMultiTheaterHistoryEpoch(id);
            return true;
        }

        private static bool WriteTheaterLive(string theaterId, List<MultiMessage> messages)
        {
            try
            {
                var path = MultiTheaterLivePath(theaterId);
                Directory.CreateDirectory(DataRoot);
                var file = new MultiHistoryFile
                {
                    pairKey = theaterId ?? string.Empty,
                    messages = messages ?? new List<MultiMessage>()
                };
                var json = JsonUtility.ToJson(file, true);
                if (!WriteJsonAtomic(path, json)) return false;
                MirrorSafeBackup(path, json);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChatConfigStore] 写剧场历史失败：" + e.Message);
                return false;
            }
        }

        private static bool AppendTheaterArchive(string theaterId, List<MultiMessage> messages)
        {
            if (messages == null || messages.Count == 0) return true;
            var path = MultiTheaterArchivePath(theaterId);
            try
            {
                Directory.CreateDirectory(DataRoot);
                MaybeFailStep("multiArchiveAppend");
                using (var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                {
                    for (var i = 0; i < messages.Count; i++)
                    {
                        var m = messages[i];
                        if (m == null) continue;
                        writer.Write(JsonUtility.ToJson(new MultiMessage(m.who, m.content)));
                        writer.Write('\n');
                    }

                    writer.Flush();
                    stream.Flush(true);
                }

                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChatConfigStore] 追加剧场归档失败：" + e.Message);
                return false;
            }
        }

        private static bool WriteTheaterArchive(string path, List<MultiMessage> messages)
        {
            try
            {
                if (messages == null || messages.Count == 0)
                {
                    TryDeleteFile(path);
                    TryDeleteFile(path + ".bak");
                    return true;
                }

                Directory.CreateDirectory(DataRoot);
                var sb = new StringBuilder();
                for (var i = 0; i < messages.Count; i++)
                {
                    var m = messages[i];
                    if (m == null) continue;
                    sb.Append(JsonUtility.ToJson(new MultiMessage(m.who, m.content))).Append('\n');
                }

                var tmp = path + ".tmp";
                MaybeFailStep("multiArchiveWrite");
                using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                {
                    writer.Write(sb.ToString());
                    writer.Flush();
                    stream.Flush(true);
                }

                if (File.Exists(path))
                {
                    TryDeleteFile(path + ".bak");
                    try { File.Replace(tmp, path, path + ".bak", true); }
                    catch (Exception)
                    {
                        TryDeleteFile(path + ".bak");
                        File.Move(path, path + ".bak");
                        File.Move(tmp, path);
                    }
                }
                else
                {
                    File.Move(tmp, path);
                }

                TryDeleteFile(path + ".bak");
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChatConfigStore] 写剧场归档失败：" + e.Message);
                TryDeleteFile(path + ".tmp");
                return false;
            }
        }

        private static byte[] ReadRawBytes(string path)
        {
            try
            {
                return File.Exists(path) ? File.ReadAllBytes(path) : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        // ------------------------------------------------------------------ 导入替换当前剧场（事务 + 回滚）

        public static bool ApplyMultiTheaterImport(string currentId, MultiTheaterImportAudit audit,
            out string error)
        {
            error = string.Empty;
            if (audit == null || audit.Status != MultiTheaterImportStatus.Ok)
            {
                error = audit != null ? audit.Error : "记录格式非法";
                if (string.IsNullOrEmpty(error)) error = "记录格式非法";
                return false;
            }

            if (audit.HasCustomBackground && (audit.BackgroundJpeg == null || audit.BackgroundJpeg.Length <= 0))
            {
                error = "背景图片无效";
                return false;
            }

            var file = EnsureMultiTheaters(null, null);
            var target = FindTheater(file, currentId);
            if (target == null)
            {
                error = "当前剧场不存在";
                return false;
            }

            var oldInfo = target.Clone();
            var oldListBytes = ReadRawBytes(MultiTheaterListPath);
            var livePath = MultiTheaterLivePath(currentId);
            var archivePath = MultiTheaterArchivePath(currentId);
            var oldLive = ReadRawBytes(livePath);
            var oldArchive = ReadRawBytes(archivePath);
            byte[] oldBg = null;
            var hadOldBg = MultiBackgroundStore.TryReadCustomBytes(currentId, out oldBg);

            // 1) 背景图独立文件
            if (audit.HasCustomBackground)
            {
                var bgResult = MultiBackgroundStore.SaveJpegBytes(currentId, audit.BackgroundJpeg);
                if (bgResult != MultiBackgroundSaveResult.Ok)
                {
                    error = "写入背景图片失败";
                    return false;
                }
            }
            else
            {
                if (!MultiBackgroundStore.Delete(currentId))
                {
                    error = "更新背景失败";
                    RestoreBackground(currentId, hadOldBg, oldBg);
                    return false;
                }
            }

            // 2) 消息 live + 归档（完整替换）
            if (!WriteTheaterHistoryFiles(currentId, audit.Messages, true))
            {
                TryRestoreFile(livePath, oldLive);
                TryRestoreFile(archivePath, oldArchive);
                RestoreBackground(currentId, hadOldBg, oldBg);
                error = "写入剧场记录失败";
                return false;
            }

            // 3) 剧场场景配置（保留当前 id / 会话 id 不变）
            var next = oldInfo.Clone();
            next.title = NormalizeTheaterTitle(audit.Title);
            next.manualTitle = audit.ManualTitle
                || !string.Equals(next.title, DefaultTheaterTitle, StringComparison.Ordinal);
            next.modelAId = audit.ModelAId ?? string.Empty;
            next.modelAName = string.IsNullOrEmpty(audit.ModelAName)
                ? (next.modelAId.Length > 0 ? next.modelAId : "内置模型")
                : audit.ModelAName;
            next.modelBId = audit.ModelBId ?? string.Empty;
            next.modelBName = string.IsNullOrEmpty(audit.ModelBName)
                ? (next.modelBId.Length > 0 ? next.modelBId : "内置模型")
                : audit.ModelBName;
            next.world = TrimText(audit.World, MaxTextLength * 2);
            next.mode = NormalizeMode(audit.Mode, null);
            next.exprControl = audit.ExprControl;
            next.personaA = NormalizeTheaterPersona(audit.PersonaA);
            next.personaB = NormalizeTheaterPersona(audit.PersonaB);
            next.layout = NormalizeMultiLayout(MultiTheaterInfo.CloneLayout(audit.Layout), next.modelBId, null);
            next.layout.bModelId = next.modelBId;
            next.font = NormalizeTheaterFont(audit.Font);
            next.bgPreset = audit.HasCustomBackground
                ? MultiBackgroundStore.PresetCustom
                : MultiBackgroundStore.NormalizeBasePreset(audit.BgPreset);
            next.bgLastPreset = MultiBackgroundStore.NormalizeBasePreset(audit.BgLastPreset);
            next.sceneBg = MultiSceneBackground.NormalizeName(audit.Background);
            if (next.bgPreset == MultiBackgroundStore.PresetCustom
                && !audit.HasCustomBackground)
            {
                next.bgPreset = MultiBackgroundStore.PresetDefault;
            }

            next.updatedAt = NowMs();
            target.title = next.title;
            target.modelAId = next.modelAId;
            target.modelAName = next.modelAName;
            target.modelBId = next.modelBId;
            target.modelBName = next.modelBName;
            target.world = next.world;
            target.mode = next.mode;
            target.exprControl = next.exprControl;
            target.personaA = next.personaA;
            target.personaB = next.personaB;
            target.layout = next.layout;
            target.font = next.font;
            target.bgPreset = next.bgPreset;
            target.bgLastPreset = next.bgLastPreset;
            target.sceneBg = next.sceneBg;
            target.updatedAt = next.updatedAt;
            if (!SaveMultiTheaterList(file))
            {
                TryRestoreFile(livePath, oldLive);
                TryRestoreFile(archivePath, oldArchive);
                RestoreBackground(currentId, hadOldBg, oldBg);
                TryRestoreFile(MultiTheaterListPath, oldListBytes);
                error = "保存剧场配置失败";
                return false;
            }

            BumpMultiTheaterHistoryEpoch(currentId);
            return true;
        }

        private static void RestoreBackground(string theaterId, bool hadOld, byte[] oldBytes)
        {
            if (hadOld && oldBytes != null && oldBytes.Length > 0)
            {
                var restored = MultiBackgroundStore.SaveJpegBytes(theaterId, oldBytes);
                if (restored != MultiBackgroundSaveResult.Ok)
                {
                    Debug.LogWarning("[ChatConfigStore] 导入失败回滚背景图失败 theater=" + theaterId
                        + " result=" + restored);
                }
            }
            else
            {
                MultiBackgroundStore.Delete(theaterId);
            }
        }
    }
}
