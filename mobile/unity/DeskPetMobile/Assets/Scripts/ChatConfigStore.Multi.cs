using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DeskPet.Story;
using UnityEngine;

namespace DeskPet
{
    public sealed class MultiRoleApi
    {
        public string baseUrl = string.Empty;
        public string apiKey = string.Empty;
        public string model = string.Empty;
        public bool IsOverride;
    }

    public static partial class ChatConfigStore
    {
        public const int MultiFeedLimit = 60;

        public static string MultiSettingsPath
        {
            get { return Path.Combine(DataRoot, "multi-settings.json"); }
        }

        public static string MultiLayoutPath(string bModelId)
        {
            return Path.Combine(DataRoot, "multi-layout-" + ModelKey(bModelId ?? string.Empty) + ".json");
        }

        public static string MultiPairKey(string modelAId, string modelBId)
        {
            return ModelKey(modelAId ?? string.Empty) + "_" + ModelKey(modelBId ?? string.Empty);
        }

        public static string MultiHistoryPath(string modelAId, string modelBId)
        {
            return Path.Combine(DataRoot, "multi-hist-" + MultiPairKey(modelAId, modelBId) + ".json");
        }

        public static string MultiArchivePath(string modelAId, string modelBId)
        {
            return Path.Combine(DataRoot, "multi-archive-" + MultiPairKey(modelAId, modelBId) + ".jsonl");
        }

        // ------------------------------------------------------------------ 剧场全局设置 / 布局

        public static MultiSettings LoadMultiSettings()
        {
            var json = ReadWithBackup(MultiSettingsPath);
            if (string.IsNullOrEmpty(json))
            {
                return new MultiSettings();
            }

            try
            {
                var loaded = JsonUtility.FromJson<MultiSettings>(json) ?? new MultiSettings();
                return NormalizeMultiSettings(loaded, json);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChatConfigStore] 读剧场设置失败：" + e.Message);
                return new MultiSettings();
            }
        }

        public static void SaveMultiSettings(MultiSettings settings)
        {
            var normalized = NormalizeMultiSettings(settings, null);
            Directory.CreateDirectory(DataRoot);
            var json = JsonUtility.ToJson(normalized, true);
            if (WriteJsonAtomic(MultiSettingsPath, json))
            {
                MirrorSafeBackup(MultiSettingsPath, json);
            }
        }

        private static MultiSettings NormalizeMultiSettings(MultiSettings raw, string json)
        {
            var result = raw ?? new MultiSettings();
            result.version = 1;
            result.mode = NormalizeMode(result.mode, json);
            if (!string.IsNullOrEmpty(json) && json.IndexOf("\"exprControl\"", StringComparison.Ordinal) < 0)
            {
                result.exprControl = true;
            }

            if (!string.IsNullOrEmpty(json) && json.IndexOf("\"physicsEnabled\"", StringComparison.Ordinal) < 0)
            {
                result.physicsEnabled = true;
            }

            result.bgAi = result.bgAi;
            if (!string.IsNullOrEmpty(json) && json.IndexOf("\"gazeAi\"", StringComparison.Ordinal) < 0)
            {
                result.gazeAi = true;
            }

            result.world = TrimText(result.world, MaxTextLength * 2);
            result.lastBModelId = TrimRaw(result.lastBModelId, 128);
            result.multiQuality = Mathf.Clamp(result.multiQuality, 0, 2);
            return result;
        }

        private static string NormalizeMode(string mode, string json)
        {
            var value = (mode ?? string.Empty).Trim().ToLowerInvariant();
            if (value == "round" || value == "director" || value == "random") return value;
            if (string.IsNullOrEmpty(json) || json.IndexOf("\"mode\"", StringComparison.Ordinal) < 0)
            {
                return "random";
            }

            return "random";
        }

        public static MultiLayout LoadMultiLayout(string bModelId)
        {
            var id = bModelId ?? string.Empty;
            var json = ReadWithBackup(MultiLayoutPath(id));
            if (string.IsNullOrEmpty(json))
            {
                return new MultiLayout { bModelId = id };
            }

            try
            {
                var loaded = JsonUtility.FromJson<MultiLayout>(json) ?? new MultiLayout();
                return NormalizeMultiLayout(loaded, id, json);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChatConfigStore] 读剧场布局失败：" + e.Message);
                return new MultiLayout { bModelId = id };
            }
        }

        public static void SaveMultiLayout(MultiLayout layout)
        {
            var normalized = NormalizeMultiLayout(layout, layout != null ? layout.bModelId : string.Empty, null);
            Directory.CreateDirectory(DataRoot);
            var json = JsonUtility.ToJson(normalized, true);
            var path = MultiLayoutPath(normalized.bModelId);
            if (WriteJsonAtomic(path, json))
            {
                MirrorSafeBackup(path, json);
            }
        }

        private static MultiLayout NormalizeMultiLayout(MultiLayout raw, string bModelId, string json)
        {
            var result = raw ?? new MultiLayout();
            var hasJson = !string.IsNullOrEmpty(json);
            var oldVersion = hasJson
                && json.IndexOf("\"version\": 2", StringComparison.Ordinal) < 0
                && json.IndexOf("\"version\":2", StringComparison.Ordinal) < 0;
            result.version = 2;
            result.bModelId = TrimRaw(string.IsNullOrEmpty(result.bModelId) ? bModelId : result.bModelId, 128);
            if (hasJson && json.IndexOf("\"aFraction\"", StringComparison.Ordinal) < 0) result.aFraction = MultiLayoutMath.LeftAnchor;
            if (hasJson && json.IndexOf("\"bFraction\"", StringComparison.Ordinal) < 0) result.bFraction = MultiLayoutMath.RightAnchor;
            if (hasJson && json.IndexOf("\"scaleA\"", StringComparison.Ordinal) < 0) result.scaleA = 1f;
            if (hasJson && json.IndexOf("\"scaleB\"", StringComparison.Ordinal) < 0) result.scaleB = 1f;
            var hasAY = !hasJson || json.IndexOf("\"aOffsetY\"", StringComparison.Ordinal) >= 0;
            var hasBY = !hasJson || json.IndexOf("\"bOffsetY\"", StringComparison.Ordinal) >= 0;
            if (!hasAY) result.aOffsetY = MultiLayoutMath.DefaultCenterY;
            else if (oldVersion) result.aOffsetY += MultiLayoutMath.DefaultCenterY;
            if (!hasBY) result.bOffsetY = MultiLayoutMath.DefaultCenterY;
            else if (oldVersion) result.bOffsetY += MultiLayoutMath.DefaultCenterY;
            result.aFraction = MultiLayoutMath.ClampFraction(result.aFraction);
            result.bFraction = MultiLayoutMath.ClampFraction(result.bFraction);
            result.aOffsetY = MultiLayoutMath.ClampCenterY(result.aOffsetY);
            result.bOffsetY = MultiLayoutMath.ClampCenterY(result.bOffsetY);
            result.scaleA = MultiLayoutMath.ClampScaleA(result.scaleA);
            result.scaleB = MultiLayoutMath.ClampScaleB(result.scaleB);
            return result;
        }

        // ------------------------------------------------------------------ 角色独立 API（A/B 覆盖，留空回退全局）

        public static MultiRoleApi LoadLlmOverride(string modelId)
        {
            var cfg = LoadModelConfig(modelId);
            return new MultiRoleApi
            {
                baseUrl = cfg.apiBaseUrl ?? string.Empty,
                apiKey = cfg.apiKey ?? string.Empty,
                model = cfg.apiModel ?? string.Empty,
                IsOverride = !string.IsNullOrEmpty(cfg.apiBaseUrl)
            };
        }

        public static MultiRoleApi ResolveRoleApi(string modelId)
        {
            var global = LoadLlm();
            var cfg = LoadModelConfig(modelId);
            if (!string.IsNullOrEmpty(cfg.apiBaseUrl))
            {
                return new MultiRoleApi
                {
                    baseUrl = cfg.apiBaseUrl,
                    apiKey = cfg.apiKey ?? string.Empty,
                    model = !string.IsNullOrEmpty(cfg.apiModel) ? cfg.apiModel : (global.model ?? string.Empty),
                    IsOverride = true
                };
            }

            return new MultiRoleApi
            {
                baseUrl = global.baseUrl ?? string.Empty,
                apiKey = global.apiKey ?? string.Empty,
                model = global.model ?? string.Empty,
                IsOverride = false
            };
        }

        public static void SaveRoleApi(string modelId, string baseUrl, string apiKey, string model)
        {
            var cfg = LoadModelConfig(modelId);
            cfg.apiBaseUrl = TrimText(baseUrl, 512).TrimEnd('/');
            cfg.apiKey = TrimRaw(apiKey, 512);
            cfg.apiModel = TrimText(model, 256);
            SaveModelConfig(cfg);
        }

        public static ChatModelConfig ClearRoleApiKey(string modelId)
        {
            var cfg = LoadModelConfig(modelId);
            cfg.apiKey = string.Empty;
            SaveModelConfig(cfg);
            return cfg;
        }

        public static void SaveRolePersona(string modelId, ChatPersona persona)
        {
            var cfg = LoadModelConfig(modelId);
            var existing = cfg.persona ?? new ChatPersona();
            var next = persona != null ? persona.Clone() : new ChatPersona();
            // 多人设置只编辑名字/描述/风格/开场白；保留单人聊天专属的自由 prompt
            next.freePrompt = existing.freePrompt;
            next.freePromptEnabled = existing.freePromptEnabled;
            cfg.persona = next;
            SaveModelConfig(cfg);
        }

        // ------------------------------------------------------------------ 剧场历史（按 A+B pair；live 200 + 归档 jsonl）

        public static List<MultiMessage> NormalizeMultiMessages(List<MultiMessage> messages)
        {
            var result = new List<MultiMessage>();
            if (messages == null) return result;
            for (var i = 0; i < messages.Count; i++)
            {
                var m = messages[i];
                if (m == null) continue;
                var who = NormalizeWho(m.who);
                if (who.Length == 0) continue;
                result.Add(new MultiMessage(who, m.content ?? string.Empty));
            }

            if (result.Count <= HistoryStoreLimit)
            {
                return result;
            }

            return result.GetRange(result.Count - HistoryStoreLimit, HistoryStoreLimit);
        }

        private static string NormalizeWho(string who)
        {
            var value = (who ?? string.Empty).Trim().ToLowerInvariant();
            if (value == "user") return "user";
            if (value == "a") return "A";
            if (value == "b") return "B";
            return string.Empty;
        }

        private static List<MultiMessage> LoadLiveMulti(string modelAId, string modelBId)
        {
            var json = ReadWithBackup(MultiHistoryPath(modelAId, modelBId));
            if (string.IsNullOrEmpty(json)) return new List<MultiMessage>();
            try
            {
                var loaded = JsonUtility.FromJson<MultiHistoryFile>(json);
                return NormalizeMultiMessages(loaded != null ? loaded.messages : null);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChatConfigStore] 读剧场历史失败：" + e.Message);
                return new List<MultiMessage>();
            }
        }

        public static List<MultiMessage> LoadMultiHistory(string modelAId, string modelBId)
        {
            return LoadLiveMulti(modelAId, modelBId);
        }

        public static List<MultiMessage> LoadMultiArchive(string modelAId, string modelBId)
        {
            var result = new List<MultiMessage>();
            var path = MultiArchivePath(modelAId, modelBId);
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

        public static List<MultiMessage> LoadMultiFullHistory(string modelAId, string modelBId)
        {
            var all = LoadMultiArchive(modelAId, modelBId);
            all.AddRange(LoadLiveMulti(modelAId, modelBId));
            return all;
        }

        public static bool TrySaveMultiHistory(string modelAId, string modelBId, List<MultiMessage> messages)
        {
            var all = new List<MultiMessage>();
            if (messages != null)
            {
                for (var i = 0; i < messages.Count; i++)
                {
                    var m = messages[i];
                    if (m == null) continue;
                    var who = NormalizeWho(m.who);
                    if (who.Length == 0) continue;
                    all.Add(new MultiMessage(who, m.content ?? string.Empty));
                }
            }

            var overflowCount = Mathf.Max(0, all.Count - HistoryStoreLimit);
            var overflow = overflowCount > 0 ? all.GetRange(0, overflowCount) : new List<MultiMessage>();
            var live = overflowCount > 0
                ? all.GetRange(overflowCount, all.Count - overflowCount)
                : all;
            var archivePath = MultiArchivePath(modelAId, modelBId);
            byte[] oldArchive = null;
            if (overflow.Count > 0 && File.Exists(archivePath))
            {
                try { oldArchive = File.ReadAllBytes(archivePath); }
                catch (Exception)
                {
                    // 旧归档快照失败时继续写入
                }
            }

            if (overflow.Count > 0 && !AppendMultiArchive(modelAId, modelBId, overflow))
            {
                return false;
            }

            if (!WriteMultiLive(modelAId, modelBId, live))
            {
                if (overflow.Count > 0) TryRestoreFile(archivePath, oldArchive);
                return false;
            }

            return true;
        }

        public static void SaveMultiHistory(string modelAId, string modelBId, List<MultiMessage> messages)
        {
            if (!TrySaveMultiHistory(modelAId, modelBId, messages))
            {
                Debug.LogWarning("[ChatConfigStore] 保存剧场历史失败");
            }
        }

        private static bool WriteMultiLive(string modelAId, string modelBId, List<MultiMessage> messages)
        {
            try
            {
                var path = MultiHistoryPath(modelAId, modelBId);
                Directory.CreateDirectory(DataRoot);
                var file = new MultiHistoryFile
                {
                    pairKey = MultiPairKey(modelAId, modelBId),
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

        private static bool AppendMultiArchive(string modelAId, string modelBId, List<MultiMessage> messages)
        {
            if (messages == null || messages.Count == 0) return true;
            var path = MultiArchivePath(modelAId, modelBId);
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

        public static bool ClearMultiHistory(string modelAId, string modelBId)
        {
            try
            {
                var path = MultiHistoryPath(modelAId, modelBId);
                var json = JsonUtility.ToJson(new MultiHistoryFile
                {
                    pairKey = MultiPairKey(modelAId, modelBId),
                    messages = new List<MultiMessage>()
                }, true);
                Directory.CreateDirectory(DataRoot);
                var saved = WriteJsonAtomic(path, json);
                if (!saved)
                {
                    File.WriteAllText(path, json, new UTF8Encoding(false));
                }

                MirrorSafeBackup(path, json);
                var archive = MultiArchivePath(modelAId, modelBId);
                TryDeleteFile(archive);
                TryDeleteFile(archive + ".bak");
                TryDeleteFile(archive + ".tmp");
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChatConfigStore] 清空剧场历史失败：" + e.Message);
                return false;
            }
        }

        public static bool ReplaceMultiHistory(string modelAId, string modelBId, List<MultiMessage> messages)
        {
            var all = new List<MultiMessage>();
            if (messages != null)
            {
                for (var i = 0; i < messages.Count; i++)
                {
                    var m = messages[i];
                    if (m == null) continue;
                    var who = NormalizeWho(m.who);
                    if (who.Length == 0) continue;
                    all.Add(new MultiMessage(who, m.content ?? string.Empty));
                }
            }

            var overflowCount = Mathf.Max(0, all.Count - HistoryStoreLimit);
            var overflow = overflowCount > 0 ? all.GetRange(0, overflowCount) : new List<MultiMessage>();
            var live = overflowCount > 0 ? all.GetRange(overflowCount, all.Count - overflowCount) : all;
            var archivePath = MultiArchivePath(modelAId, modelBId);
            var livePath = MultiHistoryPath(modelAId, modelBId);
            byte[] oldArchive = null;
            byte[] oldLive = null;
            try
            {
                if (File.Exists(archivePath)) oldArchive = File.ReadAllBytes(archivePath);
                if (File.Exists(livePath)) oldLive = File.ReadAllBytes(livePath);
            }
            catch (Exception)
            {
                // 快照失败继续尝试，失败时回退
            }

            if (!WriteMultiArchive(archivePath, overflow))
            {
                return false;
            }

            if (!WriteMultiLive(modelAId, modelBId, live))
            {
                TryRestoreFile(archivePath, oldArchive);
                return false;
            }

            return true;
        }

        private static bool WriteMultiArchive(string path, List<MultiMessage> messages)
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
    }
}
