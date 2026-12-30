using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DeskPet.Story;
using UnityEngine;

namespace DeskPet
{
    /// <summary>OpenAI 兼容 API 全局配置（存 chat/llm.json，不进 settings.json）。</summary>
    [Serializable]
    public sealed class LlmConfig
    {
        public string baseUrl = string.Empty;
        public string apiKey = string.Empty;
        public string model = string.Empty;
    }

    /// <summary>单人聊天人设（按 modelId 隔离）。</summary>
    [Serializable]
    public sealed class ChatPersona
    {
        public string name = string.Empty;
        public string desc = string.Empty;
        public string style = string.Empty;
        public string greeting = string.Empty;
        public string freePrompt = string.Empty;
        public bool freePromptEnabled;

        public ChatPersona Clone()
        {
            return new ChatPersona
            {
                name = name ?? string.Empty,
                desc = desc ?? string.Empty,
                style = style ?? string.Empty,
                greeting = greeting ?? string.Empty,
                freePrompt = freePrompt ?? string.Empty,
                freePromptEnabled = freePromptEnabled
            };
        }
    }

    /// <summary>按模型隔离的聊天配置（人设 / 动作词表开关 / 分区比例 / 聊天背景 / 多人独立 API 覆盖）。</summary>
    [Serializable]
    public sealed class ChatModelConfig
    {
        public string modelId = string.Empty;
        public ChatPersona persona = new ChatPersona();
        public bool exprControl = true;
        public float splitRatio = ChatConfigStore.DefaultSplitRatio;
        public string bgPreset = "default";
        public string bgLastPreset = "default";
        public string apiBaseUrl = string.Empty;
        public string apiKey = string.Empty;
        public string apiModel = string.Empty;

        public ChatModelConfig Clone()
        {
            return new ChatModelConfig
            {
                modelId = modelId ?? string.Empty,
                persona = persona != null ? persona.Clone() : new ChatPersona(),
                exprControl = exprControl,
                splitRatio = splitRatio,
                bgPreset = bgPreset ?? "default",
                bgLastPreset = bgLastPreset ?? "default",
                apiBaseUrl = apiBaseUrl ?? string.Empty,
                apiKey = apiKey ?? string.Empty,
                apiModel = apiModel ?? string.Empty
            };
        }
    }

    [Serializable]
    public sealed class ChatMessage
    {
        public string role = string.Empty;
        public string content = string.Empty;

        public ChatMessage()
        {
        }

        public ChatMessage(string role, string content)
        {
            this.role = role ?? string.Empty;
            this.content = content ?? string.Empty;
        }
    }

    [Serializable]
    public sealed class ChatHistoryFile
    {
        public string modelId = string.Empty;
        public List<ChatMessage> messages = new List<ChatMessage>();
    }

    /// <summary>单条聊天会话元数据（按 modelId 隔离）。</summary>
    [Serializable]
    public sealed class ChatSessionInfo
    {
        public string id = string.Empty;
        public string title = string.Empty;
        public long createdAt;
        public long updatedAt;
        public bool manualTitle;

        public ChatSessionInfo Clone()
        {
            return new ChatSessionInfo
            {
                id = id ?? string.Empty,
                title = title ?? string.Empty,
                createdAt = createdAt,
                updatedAt = updatedAt,
                manualTitle = manualTitle
            };
        }
    }

    /// <summary>每个模型的会话元数据文件：chat-sessions-&lt;modelKey&gt;.json。</summary>
    [Serializable]
    public sealed class ChatSessionsFile
    {
        public int version = 1;
        public string modelId = string.Empty;
        public string currentSessionId = string.Empty;
        public List<ChatSessionInfo> sessions = new List<ChatSessionInfo>();
    }

    public enum ChatSessionOpResult
    {
        Ok = 0,
        LimitReached = 1,
        NotFound = 2,
        Invalid = 3,
        WriteFailed = 4
    }

    /// <summary>
    /// D-1 聊天独立存储：persistentDataPath/chat/{llm.json, chat-cfg-*.json, chat-hist-*.json}。
    /// 原子写 + 备份恢复 + 宽容读；按 modelId 隔离；不写 settings.json，不记录 apiKey 日志。
    /// </summary>
    public static partial class ChatConfigStore
    {
        public const int HistoryStoreLimit = 200;
        public const int PromptHistoryLimit = 49;
        public const int MaxSessionsPerModel = 50;
        public const string DefaultSessionTitle = "新聊天";
        public const string LegacySessionId = "s1";
        public const int SessionTitleMaxLength = 24;
        public const int MaxImportMessages = 50000;
        public const int MaxImportMessageLength = 200000;
        public const int MaxImportBytes = 4 * 1024 * 1024;
        public const float DefaultSplitRatio = 0.48f;
        public const float MinSplitRatio = 0.25f;
        public const float MaxSplitRatio = 0.65f;
        public const int MaxNameLength = 64;
        public const int MaxTextLength = 2000;
        public const int MaxFreePromptLength = 8000;

        private static string _rootOverride;
#if UNITY_EDITOR
        public static Func<string, bool> TestFailStep;

        public static void ResetTestHooks()
        {
            TestFailStep = null;
        }

        private static void MaybeFailStep(string step)
        {
            var hook = TestFailStep;
            if (hook != null && hook(step))
            {
                throw new IOException("ChatConfigStore 注入失败: " + step);
            }
        }
#else
        private static void MaybeFailStep(string step)
        {
        }
#endif

        public static string DataRoot
        {
            get
            {
                return string.IsNullOrEmpty(_rootOverride)
                    ? Path.Combine(Application.persistentDataPath, "chat")
                    : _rootOverride;
            }
        }

        public static void SetDataRootForTest(string root)
        {
            _rootOverride = root;
        }

        public static void ResetDataRootForTest()
        {
            _rootOverride = null;
        }

        public static string LlmPath
        {
            get { return Path.Combine(DataRoot, "llm.json"); }
        }

        public static string ModelConfigPath(string modelId)
        {
            return Path.Combine(DataRoot, "chat-cfg-" + ModelKey(modelId) + ".json");
        }

        public static string HistoryPath(string modelId)
        {
            return Path.Combine(DataRoot, "chat-hist-" + ModelKey(modelId) + ".json");
        }

        /// <summary>稳定安全文件名键：可读前缀 + FNV-1a 哈希，空 modelId 固定 default。</summary>
        public static string ModelKey(string modelId)
        {
            var raw = modelId ?? string.Empty;
            if (raw.Length == 0)
            {
                return "default";
            }

            var sb = new StringBuilder();
            for (var i = 0; i < raw.Length && sb.Length < 32; i++)
            {
                var c = raw[i];
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')
                    || (c >= '0' && c <= '9') || c == '-' || c == '_')
                {
                    sb.Append(c);
                }
                else
                {
                    sb.Append('_');
                }
            }

            var hash = Fnv1a(raw);
            return sb + "_" + hash.ToString("x8");
        }

        private static uint Fnv1a(string value)
        {
            uint hash = 2166136261u;
            for (var i = 0; i < value.Length; i++)
            {
                hash ^= value[i];
                hash *= 16777619u;
            }

            return hash;
        }

        // ------------------------------------------------------------------ LLM 配置

        public static LlmConfig LoadLlm()
        {
            var json = ReadWithBackup(LlmPath);
            if (string.IsNullOrEmpty(json))
            {
                return new LlmConfig();
            }

            try
            {
                var loaded = JsonUtility.FromJson<LlmConfig>(json);
                return NormalizeLlm(loaded);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChatConfigStore] 读 API 配置失败：" + e.Message);
                return new LlmConfig();
            }
        }

        public static bool SaveLlm(LlmConfig config)
        {
            var normalized = NormalizeLlm(config);
            var json = JsonUtility.ToJson(normalized, true);
            Directory.CreateDirectory(DataRoot);
            if (!WriteJsonAtomic(LlmPath, json)) return false;
            // llm.json 含密钥：备份必须镜像最新内容，不能保留上一份旧 Key
            return MirrorSafeBackup(LlmPath, json);
        }

        /// <summary>清空本机保存的密钥并立即落盘；返回 false 表示任一主文件/备份/临时残留仍不可信。</summary>
        public static bool ClearApiKey()
        {
            return ScrubStoredApiKeys(false);
        }

        private sealed class ScrubAction
        {
            public string path;
            public string name;
            public string sanitizedJson;
            public bool delete;
        }

        /// <summary>
        /// 扫描主文件与 .bak/.recover-old/.tmp 等全部旁路并擦除 apiKey；
        /// 只有所有目标文件都不再含旧 Key 且无写入/删除失败才返回 true。
        /// </summary>
        public static bool ScrubStoredApiKeys(bool includeRoleConfigs)
        {
            var root = DataRoot;
            var actions = new List<ScrubAction>();
            var secrets = new HashSet<string>(StringComparer.Ordinal);
            var failed = false;
            try
            {
                Directory.CreateDirectory(root);
                var files = Directory.GetFiles(root);
                for (var i = 0; i < files.Length; i++)
                {
                    var path = files[i];
                    var name = Path.GetFileName(path);
                    var isLlm = name.StartsWith("llm.json", StringComparison.OrdinalIgnoreCase);
                    var isRole = includeRoleConfigs
                        && name.StartsWith("chat-cfg-", StringComparison.OrdinalIgnoreCase);
                    if (!isLlm && !isRole) continue;

                    var isTransient = IsScrubTransientName(name);
                    string raw;
                    try
                    {
                        raw = File.ReadAllText(path, Encoding.UTF8);
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning("[ChatConfigStore] 读取待清除配置失败：" + name + " " + e.Message);
                        failed = true;
                        continue;
                    }

                    var action = new ScrubAction { path = path, name = name };
                    if (isTransient)
                    {
                        action.delete = true;
                        CollectAnyApiKeySecret(raw, secrets);
                    }
                    else if (isLlm)
                    {
                        LlmConfig cfg;
                        if (TryReadJsonObject(raw) && TryDeserializeLlm(raw, out cfg))
                        {
                            if (!string.IsNullOrEmpty(cfg.apiKey)) secrets.Add(cfg.apiKey);
                            cfg.apiKey = string.Empty;
                            action.sanitizedJson = JsonUtility.ToJson(NormalizeLlm(cfg), true);
                        }
                        else
                        {
                            CollectAnyApiKeySecret(raw, secrets);
                            action.delete = true;
                        }
                    }
                    else
                    {
                        ChatModelConfig cfg;
                        if (TryReadJsonObject(raw) && TryDeserializeModelConfig(raw, out cfg))
                        {
                            if (!string.IsNullOrEmpty(cfg.apiKey)) secrets.Add(cfg.apiKey);
                            cfg.apiKey = string.Empty;
                            action.sanitizedJson = JsonUtility.ToJson(
                                NormalizeModelConfig(cfg, cfg.modelId, raw), true);
                        }
                        else
                        {
                            CollectAnyApiKeySecret(raw, secrets);
                            action.delete = true;
                        }
                    }

                    actions.Add(action);
                }

                for (var i = 0; i < actions.Count; i++)
                {
                    var action = actions[i];
                    if (!File.Exists(action.path)) continue;
                    if (action.delete)
                    {
                        try
                        {
                            MaybeFailStep("clearDelete:" + action.name);
                            File.Delete(action.path);
                        }
                        catch (Exception e)
                        {
                            failed = true;
                            Debug.LogWarning("[ChatConfigStore] 清除密钥删除残留失败：" + action.name + " "
                                + e.Message);
                        }

                        continue;
                    }

                    try
                    {
                        MaybeFailStep("clearWrite:" + action.name);
                        WriteTextInPlace(action.path, action.sanitizedJson);
                    }
                    catch (Exception e)
                    {
                        failed = true;
                        Debug.LogWarning("[ChatConfigStore] 清除密钥覆写失败：" + action.name + " " + e.Message);
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChatConfigStore] 扫描密钥文件失败：" + e.Message);
                failed = true;
            }

            var clean = !failed && VerifyNoApiKeyResidue(includeRoleConfigs, secrets);
            if (!clean)
            {
                Debug.LogWarning("[ChatConfigStore] CI_KEY_CLEAR_FAILED includeRoles=" + includeRoleConfigs
                    + " failed=" + failed);
            }

            return clean;
        }

        private static bool IsScrubTransientName(string name)
        {
            return name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".recover-old", StringComparison.OrdinalIgnoreCase);
        }

        private static bool TryReadJsonObject(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return false;
            try
            {
                return MiniJson.Parse(raw) is Dictionary<string, object>;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool TryDeserializeLlm(string raw, out LlmConfig config)
        {
            config = null;
            try
            {
                config = JsonUtility.FromJson<LlmConfig>(raw);
                return config != null;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool TryDeserializeModelConfig(string raw, out ChatModelConfig config)
        {
            config = null;
            try
            {
                config = JsonUtility.FromJson<ChatModelConfig>(raw);
                return config != null;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static void CollectAnyApiKeySecret(string raw, HashSet<string> secrets)
        {
            if (string.IsNullOrWhiteSpace(raw)) return;
            try
            {
                var dict = MiniJson.Parse(raw) as Dictionary<string, object>;
                if (dict == null) return;
                object value;
                if (dict.TryGetValue("apiKey", out value))
                {
                    var text = value as string;
                    if (!string.IsNullOrEmpty(text)) secrets.Add(text);
                }
            }
            catch (Exception)
            {
                // 损坏文件直接删除，无法解析时不收集
            }
        }

        private static void WriteTextInPlace(string path, string json)
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            {
                writer.Write(json ?? string.Empty);
                writer.Flush();
                stream.Flush(true);
            }
        }

        private static bool VerifyNoApiKeyResidue(bool includeRoleConfigs, HashSet<string> secrets)
        {
            var root = DataRoot;
            if (!Directory.Exists(root)) return true;
            var files = Directory.GetFiles(root);
            for (var i = 0; i < files.Length; i++)
            {
                var path = files[i];
                var name = Path.GetFileName(path);
                var isLlm = name.StartsWith("llm.json", StringComparison.OrdinalIgnoreCase);
                var isRole = includeRoleConfigs
                    && name.StartsWith("chat-cfg-", StringComparison.OrdinalIgnoreCase);
                if (!isLlm && !isRole) continue;

                if (IsScrubTransientName(name)) return false;
                string raw;
                try
                {
                    raw = File.ReadAllText(path, Encoding.UTF8);
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[ChatConfigStore] 复核密钥残留读取失败：" + name + " " + e.Message);
                    return false;
                }

                foreach (var secret in secrets)
                {
                    if (!string.IsNullOrEmpty(secret) && raw.IndexOf(secret, StringComparison.Ordinal) >= 0)
                    {
                        return false;
                    }
                }

                if (!TryReadJsonObject(raw)) return false;
                if (isLlm)
                {
                    LlmConfig cfg;
                    if (!TryDeserializeLlm(raw, out cfg) || !string.IsNullOrEmpty(cfg.apiKey)) return false;
                }
                else
                {
                    ChatModelConfig cfg;
                    if (!TryDeserializeModelConfig(raw, out cfg) || !string.IsNullOrEmpty(cfg.apiKey)) return false;
                }
            }

            return true;
        }

        private static LlmConfig NormalizeLlm(LlmConfig config)
        {
            var result = config ?? new LlmConfig();
            result.baseUrl = TrimText(result.baseUrl, 512).TrimEnd('/');
            result.model = TrimText(result.model, 256);
            result.apiKey = TrimRaw(result.apiKey, 512);
            return result;
        }

        // ------------------------------------------------------------------ 按模型配置

        public static ChatModelConfig LoadModelConfig(string modelId)
        {
            var id = modelId ?? string.Empty;
            var path = ModelConfigPath(id);
            var json = ReadWithBackup(path);
            if (string.IsNullOrEmpty(json))
            {
                return new ChatModelConfig { modelId = id };
            }

            try
            {
                var loaded = JsonUtility.FromJson<ChatModelConfig>(json);
                var result = NormalizeModelConfig(loaded, id, json);
                return result;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChatConfigStore] 读聊天配置失败：" + e.Message);
                return new ChatModelConfig { modelId = id };
            }
        }

        public static bool SaveModelConfig(ChatModelConfig config)
        {
            var normalized = NormalizeModelConfig(config, config != null ? config.modelId : string.Empty, null);
            Directory.CreateDirectory(DataRoot);
            var path = ModelConfigPath(normalized.modelId);
            var json = JsonUtility.ToJson(normalized, true);
            if (!WriteJsonAtomic(path, json)) return false;
            return MirrorSafeBackup(path, json);
        }

        public static float SplitRatioFor(string modelId)
        {
            return NormalizeModelConfig(LoadModelConfig(modelId), modelId, null).splitRatio;
        }

        public static void SaveSplitRatio(string modelId, float ratio)
        {
            var config = LoadModelConfig(modelId);
            config.splitRatio = ClampSplitRatio(ratio);
            SaveModelConfig(config);
        }

        public static float ClampSplitRatio(float ratio)
        {
            if (float.IsNaN(ratio) || float.IsInfinity(ratio))
            {
                return DefaultSplitRatio;
            }

            return Mathf.Clamp(ratio, MinSplitRatio, MaxSplitRatio);
        }

        private static ChatModelConfig NormalizeModelConfig(ChatModelConfig config, string modelId, string json)
        {
            var result = config ?? new ChatModelConfig();
            result.modelId = modelId ?? result.modelId ?? string.Empty;
            if (result.persona == null)
            {
                result.persona = new ChatPersona();
            }

            result.persona.name = TrimText(result.persona.name, MaxNameLength);
            result.persona.desc = TrimText(result.persona.desc, MaxTextLength);
            result.persona.style = TrimText(result.persona.style, MaxTextLength);
            result.persona.greeting = TrimText(result.persona.greeting, MaxTextLength);
            result.persona.freePrompt = TrimText(result.persona.freePrompt, MaxFreePromptLength);
            // 旧文件缺字段时 JsonUtility 会把 bool/float 落成默认零值，按字段存在性恢复默认
            if (!string.IsNullOrEmpty(json) && json.IndexOf("\"exprControl\"", StringComparison.Ordinal) < 0)
            {
                result.exprControl = true;
            }

            if (!string.IsNullOrEmpty(json) && json.IndexOf("\"splitRatio\"", StringComparison.Ordinal) < 0)
            {
                result.splitRatio = DefaultSplitRatio;
            }

            result.splitRatio = ClampSplitRatio(result.splitRatio);
            result.bgLastPreset = ChatBackgroundStore.NormalizeBasePreset(result.bgLastPreset);
            result.bgPreset = ChatBackgroundStore.NormalizeActivePreset(result.bgPreset);
            result.apiBaseUrl = TrimText(result.apiBaseUrl, 512).TrimEnd('/');
            result.apiKey = TrimRaw(result.apiKey, 512);
            result.apiModel = TrimText(result.apiModel, 256);
            return result;
        }

        // ------------------------------------------------------------------ 聊天历史 / 多会话

        public static string SessionsPath(string modelId)
        {
            return Path.Combine(DataRoot, "chat-sessions-" + ModelKey(modelId ?? string.Empty) + ".json");
        }

        public static string SessionLivePath(string modelId, string sessionId)
        {
            var id = modelId ?? string.Empty;
            var sid = string.IsNullOrEmpty(sessionId) ? LegacySessionId : sessionId;
            if (string.Equals(sid, LegacySessionId, StringComparison.Ordinal))
            {
                return HistoryPath(id);
            }

            return Path.Combine(DataRoot, "chat-live-" + ModelKey(id) + "-" + SessionFileToken(sid) + ".json");
        }

        public static string SessionArchivePath(string modelId, string sessionId)
        {
            var id = modelId ?? string.Empty;
            var sid = string.IsNullOrEmpty(sessionId) ? LegacySessionId : sessionId;
            if (string.Equals(sid, LegacySessionId, StringComparison.Ordinal))
            {
                return Path.Combine(DataRoot, "chat-archive-" + ModelKey(id) + ".jsonl");
            }

            return Path.Combine(DataRoot, "chat-archive-" + ModelKey(id) + "-" + SessionFileToken(sid) + ".jsonl");
        }

        private static string SessionFileToken(string sessionId)
        {
            var raw = sessionId ?? string.Empty;
            var sb = new StringBuilder();
            for (var i = 0; i < raw.Length && sb.Length < 32; i++)
            {
                var c = raw[i];
                sb.Append((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')
                    || (c >= '0' && c <= '9') || c == '-' || c == '_' ? c : '_');
            }

            return sb.Length > 0 ? sb.ToString() : "invalid";
        }

        private static long NowMs()
        {
            return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds;
        }

        private static bool IsValidSessionId(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > 32)
            {
                return false;
            }

            for (var i = 0; i < id.Length; i++)
            {
                var c = id[i];
                if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')
                    || (c >= '0' && c <= '9') || c == '-' || c == '_'))
                {
                    return false;
                }
            }

            return true;
        }

        private static string NormalizeTitle(string title)
        {
            var singleLine = (title ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
            var trimmed = TrimRaw(singleLine, SessionTitleMaxLength).Trim();
            return trimmed.Length > 0 ? trimmed : DefaultSessionTitle;
        }

        /// <summary>用首条用户消息生成会话标题；没有用户消息时保持「新聊天」。</summary>
        public static string BuildSessionTitle(List<ChatMessage> messages)
        {
            if (messages == null)
            {
                return DefaultSessionTitle;
            }

            for (var i = 0; i < messages.Count; i++)
            {
                var message = messages[i];
                if (message == null || !string.Equals(message.role, "user", StringComparison.Ordinal))
                {
                    continue;
                }

                var raw = (message.content ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
                if (raw.Length == 0)
                {
                    continue;
                }

                var sb = new StringBuilder();
                var collapsedSpace = false;
                for (var c = 0; c < raw.Length && sb.Length < 16; c++)
                {
                    var ch = raw[c];
                    if (char.IsWhiteSpace(ch))
                    {
                        if (!collapsedSpace && sb.Length > 0)
                        {
                            sb.Append(' ');
                        }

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

                return NormalizeTitle(summary);
            }

            return DefaultSessionTitle;
        }

        private static List<ChatMessage> NormalizeMessages(List<ChatMessage> messages)
        {
            var all = new List<ChatMessage>();
            if (messages == null)
            {
                return all;
            }

            for (var i = 0; i < messages.Count; i++)
            {
                var message = messages[i];
                if (message == null)
                {
                    continue;
                }

                var role = TrimRaw(message.role, 32).ToLowerInvariant();
                if (role != "user" && role != "assistant")
                {
                    continue;
                }

                all.Add(new ChatMessage(role, message.content ?? string.Empty));
            }

            return all;
        }

        /// <summary>读取/迁移模型会话元数据：无元数据时把旧单条 chat-hist-&lt;modelKey&gt;.json 迁为第一个会话。</summary>
        public static ChatSessionsFile EnsureModelSessions(string modelId)
        {
            var id = modelId ?? string.Empty;
            var path = SessionsPath(id);
            var json = ReadWithBackup(path);
            if (!string.IsNullOrEmpty(json))
            {
                try
                {
                    var loaded = JsonUtility.FromJson<ChatSessionsFile>(json);
                    if (loaded != null && loaded.sessions != null && loaded.sessions.Count > 0)
                    {
                        var normalized = NormalizeSessionsFile(loaded, id, false);
                        if (normalized.sessions.Count > 0)
                        {
                            return normalized;
                        }
                    }
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[ChatConfigStore] 读会话元数据失败：" + e.Message);
                }
            }

            return MigrateOrCreateSessions(id);
        }

        private static ChatSessionsFile MigrateOrCreateSessions(string modelId)
        {
            var now = NowMs();
            var file = new ChatSessionsFile
            {
                version = 1,
                modelId = modelId,
                currentSessionId = LegacySessionId,
                sessions = new List<ChatSessionInfo>()
            };

            var legacyMessages = new List<ChatMessage>();
            var legacyPath = HistoryPath(modelId);
            var legacyJson = ReadWithBackup(legacyPath);
            if (!string.IsNullOrEmpty(legacyJson))
            {
                try
                {
                    var loaded = JsonUtility.FromJson<ChatHistoryFile>(legacyJson);
                    legacyMessages = NormalizeMessages(loaded != null ? loaded.messages : null);
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[ChatConfigStore] 旧聊天历史迁移读取失败：" + e.Message);
                    legacyMessages = new List<ChatMessage>();
                }
            }

            var title = legacyMessages.Count > 0 ? BuildSessionTitle(legacyMessages) : DefaultSessionTitle;
            file.sessions.Add(new ChatSessionInfo
            {
                id = LegacySessionId,
                title = title,
                createdAt = now,
                updatedAt = now
            });

            if (legacyMessages.Count > HistoryStoreLimit)
            {
                var overflow = legacyMessages.GetRange(0, legacyMessages.Count - HistoryStoreLimit);
                var live = legacyMessages.GetRange(legacyMessages.Count - HistoryStoreLimit, HistoryStoreLimit);
                if (AppendArchiveMessages(modelId, LegacySessionId, overflow))
                {
                    WriteLiveFile(modelId, LegacySessionId, live);
                }
            }

            WriteSessionsFile(modelId, file);
            return file;
        }

        private static ChatSessionsFile NormalizeSessionsFile(ChatSessionsFile raw, string modelId, bool allowCreateS1)
        {
            var result = new ChatSessionsFile
            {
                version = 1,
                modelId = modelId ?? string.Empty,
                currentSessionId = string.Empty,
                sessions = new List<ChatSessionInfo>()
            };
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var now = NowMs();
            if (raw != null && raw.sessions != null)
            {
                for (var i = 0; i < raw.sessions.Count && result.sessions.Count < MaxSessionsPerModel; i++)
                {
                    var item = raw.sessions[i];
                    if (item == null)
                    {
                        continue;
                    }

                    var sid = (item.id ?? string.Empty).Trim();
                    if (!IsValidSessionId(sid) || !seen.Add(sid))
                    {
                        continue;
                    }

                    var created = item.createdAt > 0 ? item.createdAt : now;
                    result.sessions.Add(new ChatSessionInfo
                    {
                        id = sid,
                        title = NormalizeTitle(item.title),
                        createdAt = created,
                        updatedAt = item.updatedAt > 0 ? item.updatedAt : created,
                        manualTitle = item.manualTitle
                    });
                }
            }

            if (result.sessions.Count == 0 && allowCreateS1)
            {
                result.sessions.Add(new ChatSessionInfo
                {
                    id = LegacySessionId,
                    title = DefaultSessionTitle,
                    createdAt = now,
                    updatedAt = now
                });
            }

            if (result.sessions.Count > 0)
            {
                var current = (raw != null ? raw.currentSessionId : string.Empty) ?? string.Empty;
                result.currentSessionId = FindSession(result, current) != null
                    ? current
                    : result.sessions[0].id;
            }

            return result;
        }

        private static ChatSessionInfo FindSession(ChatSessionsFile file, string sessionId)
        {
            if (file == null || file.sessions == null || string.IsNullOrEmpty(sessionId))
            {
                return null;
            }

            for (var i = 0; i < file.sessions.Count; i++)
            {
                if (file.sessions[i] != null
                    && string.Equals(file.sessions[i].id, sessionId, StringComparison.Ordinal))
                {
                    return file.sessions[i];
                }
            }

            return null;
        }

        private static string NextSessionId(ChatSessionsFile file)
        {
            var max = 0;
            if (file != null && file.sessions != null)
            {
                for (var i = 0; i < file.sessions.Count; i++)
                {
                    var sid = file.sessions[i] != null ? file.sessions[i].id : string.Empty;
                    if (sid.Length > 1 && sid[0] == 's')
                    {
                        int parsed;
                        if (int.TryParse(sid.Substring(1), out parsed) && parsed > max)
                        {
                            max = parsed;
                        }
                    }
                }
            }

            return "s" + (max + 1);
        }

        private static bool WriteSessionsFile(string modelId, ChatSessionsFile file)
        {
            try
            {
                var normalized = NormalizeSessionsFile(file, modelId ?? string.Empty, true);
                var path = SessionsPath(modelId ?? string.Empty);
                Directory.CreateDirectory(DataRoot);
                var json = JsonUtility.ToJson(normalized, true);
                if (!WriteJsonAtomic(path, json))
                {
                    return false;
                }

                MirrorSafeBackup(path, json);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChatConfigStore] 写会话元数据失败：" + e.Message);
                return false;
            }
        }

        public static List<ChatSessionInfo> ListSessions(string modelId)
        {
            var file = EnsureModelSessions(modelId);
            var result = new List<ChatSessionInfo>();
            for (var i = 0; i < file.sessions.Count; i++)
            {
                result.Add(file.sessions[i].Clone());
            }

            return result;
        }

        public static ChatSessionInfo CurrentSessionInfo(string modelId)
        {
            var file = EnsureModelSessions(modelId);
            var current = FindSession(file, file.currentSessionId);
            return current != null ? current.Clone() : new ChatSessionInfo
            {
                id = LegacySessionId,
                title = DefaultSessionTitle
            };
        }

        public static string CurrentSessionId(string modelId)
        {
            return CurrentSessionInfo(modelId).id;
        }

        public static ChatSessionOpResult SwitchSession(string modelId, string sessionId)
        {
            var id = modelId ?? string.Empty;
            var file = EnsureModelSessions(id);
            var target = FindSession(file, sessionId);
            if (target == null)
            {
                return ChatSessionOpResult.NotFound;
            }

            file.currentSessionId = target.id;
            return WriteSessionsFile(id, file) ? ChatSessionOpResult.Ok : ChatSessionOpResult.WriteFailed;
        }

        public static bool RenameSession(string modelId, string sessionId, string title,
            out string normalizedTitle, out string error)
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

            var id = modelId ?? string.Empty;
            var file = EnsureModelSessions(id);
            var target = FindSession(file, sessionId);
            if (target == null)
            {
                error = "会话不存在";
                return false;
            }

            var oldTitle = target.title;
            var oldManual = target.manualTitle;
            var oldUpdated = target.updatedAt;
            target.title = NormalizeTitle(singleLine);
            target.manualTitle = true;
            target.updatedAt = NowMs();
            if (!WriteSessionsFile(id, file))
            {
                target.title = oldTitle;
                target.manualTitle = oldManual;
                target.updatedAt = oldUpdated;
                error = "保存聊天标题失败";
                return false;
            }

            normalizedTitle = target.title;
            return true;
        }

        public static ChatSessionOpResult CreateSession(string modelId, out ChatSessionInfo created, out string error)
        {
            created = null;
            error = string.Empty;
            var id = modelId ?? string.Empty;
            var file = EnsureModelSessions(id);
            if (file.sessions.Count >= MaxSessionsPerModel)
            {
                error = "会话数量已达上限（" + MaxSessionsPerModel + "），请先删除不用的会话";
                return ChatSessionOpResult.LimitReached;
            }

            var now = NowMs();
            var session = new ChatSessionInfo
            {
                id = NextSessionId(file),
                title = DefaultSessionTitle,
                createdAt = now,
                updatedAt = now
            };
            var livePath = SessionLivePath(id, session.id);
            if (!WriteLiveFile(id, session.id, new List<ChatMessage>()))
            {
                error = "新建会话写入失败";
                return ChatSessionOpResult.WriteFailed;
            }

            var previousCurrent = file.currentSessionId;
            file.sessions.Add(session);
            file.currentSessionId = session.id;
            if (!WriteSessionsFile(id, file))
            {
                file.sessions.Remove(session);
                file.currentSessionId = previousCurrent;
                TryDeleteFile(livePath);
                error = "新建会话写入失败";
                return ChatSessionOpResult.WriteFailed;
            }

            created = session.Clone();
            return ChatSessionOpResult.Ok;
        }

        public static ChatSessionOpResult DeleteSession(string modelId, string sessionId)
        {
            var id = modelId ?? string.Empty;
            var file = EnsureModelSessions(id);
            var target = FindSession(file, sessionId);
            if (target == null)
            {
                return ChatSessionOpResult.NotFound;
            }

            var deletingId = target.id;
            var wasCurrent = string.Equals(file.currentSessionId, deletingId, StringComparison.Ordinal);
            var nextIdBeforeDelete = NextSessionId(file);
            var livePath = SessionLivePath(id, deletingId);
            var archivePath = SessionArchivePath(id, deletingId);
            file.sessions.Remove(target);
            var createdReplacement = false;
            if (file.sessions.Count == 0)
            {
                var now = NowMs();
                var replacement = new ChatSessionInfo
                {
                    id = nextIdBeforeDelete,
                    title = DefaultSessionTitle,
                    createdAt = now,
                    updatedAt = now
                };
                if (!WriteLiveFile(id, replacement.id, new List<ChatMessage>()))
                {
                    return ChatSessionOpResult.WriteFailed;
                }

                file.sessions.Add(replacement);
                file.currentSessionId = replacement.id;
                createdReplacement = true;
            }
            else if (wasCurrent)
            {
                var recent = file.sessions[0];
                for (var i = 1; i < file.sessions.Count; i++)
                {
                    if (file.sessions[i].updatedAt > recent.updatedAt
                        || (file.sessions[i].updatedAt == recent.updatedAt
                            && file.sessions[i].createdAt > recent.createdAt))
                    {
                        recent = file.sessions[i];
                    }
                }

                file.currentSessionId = recent.id;
            }

            if (!WriteSessionsFile(id, file))
            {
                if (createdReplacement)
                {
                    TryDeleteFile(SessionLivePath(id, file.sessions[0].id));
                }

                return ChatSessionOpResult.WriteFailed;
            }

            TryDeleteFile(livePath);
            TryDeleteFile(livePath + ".bak");
            TryDeleteFile(livePath + ".tmp");
            TryDeleteFile(livePath + ".recover-old");
            TryDeleteFile(archivePath);
            TryDeleteFile(archivePath + ".bak");
            TryDeleteFile(archivePath + ".tmp");
            return ChatSessionOpResult.Ok;
        }

        private static bool DeleteArchive(string modelId, string sessionId)
        {
            try
            {
                var path = SessionArchivePath(modelId, sessionId);
                TryDeleteFile(path);
                TryDeleteFile(path + ".bak");
                TryDeleteFile(path + ".tmp");
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChatConfigStore] 删除归档失败：" + e.Message);
                return false;
            }
        }

        public static List<ChatMessage> LoadHistory(string modelId)
        {
            var id = modelId ?? string.Empty;
            var file = EnsureModelSessions(id);
            var current = FindSession(file, file.currentSessionId);
            if (current == null)
            {
                return new List<ChatMessage>();
            }

            return LoadLiveMessages(id, current.id);
        }

        private static List<ChatMessage> LoadLiveMessages(string modelId, string sessionId)
        {
            var json = ReadWithBackup(SessionLivePath(modelId, sessionId));
            if (string.IsNullOrEmpty(json))
            {
                return new List<ChatMessage>();
            }

            try
            {
                var loaded = JsonUtility.FromJson<ChatHistoryFile>(json);
                return NormalizeHistory(loaded != null ? loaded.messages : null);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChatConfigStore] 读聊天历史失败：" + e.Message);
                return new List<ChatMessage>();
            }
        }

        public static List<ChatMessage> LoadSessionHistory(string modelId, string sessionId)
        {
            var id = modelId ?? string.Empty;
            var file = EnsureModelSessions(id);
            var sid = string.IsNullOrEmpty(sessionId) ? file.currentSessionId : sessionId;
            if (FindSession(file, sid) == null)
            {
                return new List<ChatMessage>();
            }

            return LoadLiveMessages(id, sid);
        }

        public static List<ChatMessage> LoadArchiveMessages(string modelId, string sessionId)
        {
            var result = new List<ChatMessage>();
            var path = SessionArchivePath(modelId, sessionId);
            try
            {
                if (!File.Exists(path))
                {
                    return result;
                }

                var lines = File.ReadAllLines(path, Encoding.UTF8);
                for (var i = 0; i < lines.Length; i++)
                {
                    var line = (lines[i] ?? string.Empty).Trim();
                    if (line.Length == 0)
                    {
                        continue;
                    }

                    try
                    {
                        var message = JsonUtility.FromJson<ChatMessage>(line);
                        if (message == null)
                        {
                            continue;
                        }

                        var role = TrimRaw(message.role, 32).ToLowerInvariant();
                        if (role != "user" && role != "assistant")
                        {
                            continue;
                        }

                        result.Add(new ChatMessage(role, message.content ?? string.Empty));
                    }
                    catch (Exception)
                    {
                        // 归档单行损坏只跳过该行，保留其余可读记录
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChatConfigStore] 读聊天归档失败：" + e.Message);
            }

            return result;
        }

        public static List<ChatMessage> LoadCurrentFullHistory(string modelId)
        {
            var id = modelId ?? string.Empty;
            var file = EnsureModelSessions(id);
            var current = FindSession(file, file.currentSessionId);
            if (current == null)
            {
                return new List<ChatMessage>();
            }

            var archive = LoadArchiveMessages(id, current.id);
            archive.AddRange(LoadLiveMessages(id, current.id));
            return archive;
        }

        public static bool TrySaveHistory(string modelId, List<ChatMessage> messages)
        {
            return SaveSessionMessages(modelId, messages);
        }

        public static void SaveHistory(string modelId, List<ChatMessage> messages)
        {
            if (!TrySaveHistory(modelId, messages))
            {
                Debug.LogWarning("[ChatConfigStore] 保存聊天历史失败");
            }
        }

        private static bool SaveSessionMessages(string modelId, List<ChatMessage> messages)
        {
            var id = modelId ?? string.Empty;
            var file = EnsureModelSessions(id);
            var current = FindSession(file, file.currentSessionId) ?? file.sessions[0];
            var all = NormalizeMessages(messages);
            var overflowCount = Mathf.Max(0, all.Count - HistoryStoreLimit);
            List<ChatMessage> overflow = overflowCount > 0 ? all.GetRange(0, overflowCount) : new List<ChatMessage>();
            var live = overflowCount > 0
                ? all.GetRange(overflowCount, all.Count - overflowCount)
                : all;
            var archivePath = SessionArchivePath(id, current.id);
            byte[] oldArchiveBytes = null;
            if (overflow.Count > 0 && File.Exists(archivePath))
            {
                try
                {
                    oldArchiveBytes = File.ReadAllBytes(archivePath);
                }
                catch (Exception)
                {
                    // 旧归档快照读取失败时继续写入，写入失败会返回 false 保留可读数据
                }
            }

            if (overflow.Count > 0 && !AppendArchiveMessages(id, current.id, overflow))
            {
                return false;
            }

            if (!WriteLiveFile(id, current.id, live))
            {
                if (overflow.Count > 0)
                {
                    TryRestoreFile(archivePath, oldArchiveBytes);
                }

                return false;
            }

            var now = NowMs();
            var titleIsDefault = string.IsNullOrEmpty(current.title)
                || string.Equals(current.title, DefaultSessionTitle, StringComparison.Ordinal);
            if (titleIsDefault && !current.manualTitle)
            {
                current.title = BuildSessionTitle(all);
            }

            current.updatedAt = now;
            return WriteSessionsFile(id, file);
        }

        private static bool WriteLiveFile(string modelId, string sessionId, List<ChatMessage> messages)
        {
            try
            {
                var path = SessionLivePath(modelId, sessionId);
                Directory.CreateDirectory(DataRoot);
                var file = new ChatHistoryFile
                {
                    modelId = modelId ?? string.Empty,
                    messages = messages ?? new List<ChatMessage>()
                };
                var json = JsonUtility.ToJson(file, true);
                if (!WriteJsonAtomic(path, json))
                {
                    return false;
                }

                MirrorSafeBackup(path, json);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChatConfigStore] 写聊天历史失败：" + e.Message);
                return false;
            }
        }

        private static bool AppendArchiveMessages(string modelId, string sessionId, List<ChatMessage> messages)
        {
            if (messages == null || messages.Count == 0)
            {
                return true;
            }

            var path = SessionArchivePath(modelId, sessionId);
            try
            {
                Directory.CreateDirectory(DataRoot);
                MaybeFailStep("archiveAppend");
                using (var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                {
                    for (var i = 0; i < messages.Count; i++)
                    {
                        var message = messages[i];
                        if (message == null)
                        {
                            continue;
                        }

                        writer.Write(JsonUtility.ToJson(new ChatMessage(message.role, message.content)));
                        writer.Write('\n');
                    }

                    writer.Flush();
                    stream.Flush(true);
                }

                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChatConfigStore] 追加聊天归档失败：" + e.Message);
                return false;
            }
        }

        private static bool WriteArchiveAtomic(string modelId, string sessionId, List<ChatMessage> messages)
        {
            var path = SessionArchivePath(modelId, sessionId);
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
                    var message = messages[i];
                    if (message == null)
                    {
                        continue;
                    }

                    sb.Append(JsonUtility.ToJson(new ChatMessage(message.role, message.content))).Append('\n');
                }

                var tmp = path + ".tmp";
                MaybeFailStep("archiveWrite");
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
                    try
                    {
                        File.Replace(tmp, path, path + ".bak", true);
                    }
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
                Debug.LogWarning("[ChatConfigStore] 写聊天归档失败：" + e.Message);
                TryDeleteFile(path + ".tmp");
                return false;
            }
        }

        public static void ClearHistory(string modelId)
        {
            if (!ClearCurrentSession(modelId))
            {
                Debug.LogWarning("[ChatConfigStore] 清空聊天记录失败");
            }
        }

        public static bool ClearCurrentSession(string modelId)
        {
            var id = modelId ?? string.Empty;
            var file = EnsureModelSessions(id);
            var current = FindSession(file, file.currentSessionId) ?? file.sessions[0];
            var fileData = new ChatHistoryFile
            {
                modelId = id,
                messages = new List<ChatMessage>()
            };
            var json = JsonUtility.ToJson(fileData, true);
            Directory.CreateDirectory(DataRoot);
            var path = SessionLivePath(id, current.id);
            var saved = WriteJsonAtomic(path, json);
            if (!saved)
            {
                try
                {
                    File.WriteAllText(path, json, new UTF8Encoding(false));
                    saved = true;
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[ChatConfigStore] 清空历史写主文件失败：" + e.Message);
                }
            }

            if (!saved)
            {
                TryDeleteFile(path);
            }

            // 清空记录也不能让 .bak 旧对话在损坏恢复时复活
            MirrorSafeBackup(path, json);
            DeleteArchive(id, current.id);
            current.title = DefaultSessionTitle;
            current.manualTitle = false;
            current.updatedAt = NowMs();
            return WriteSessionsFile(id, file);
        }

        /// <summary>导入替换当前会话：拆分 live 200 + 归档，保留当前会话 id、写入导入标题。</summary>
        public static bool ReplaceCurrentSessionMessages(string modelId, List<ChatMessage> messages,
            string title, bool manualTitle = false)
        {
            var id = modelId ?? string.Empty;
            var file = EnsureModelSessions(id);
            var current = FindSession(file, file.currentSessionId) ?? file.sessions[0];
            var all = NormalizeMessages(messages);
            var overflowCount = Mathf.Max(0, all.Count - HistoryStoreLimit);
            var archive = overflowCount > 0 ? all.GetRange(0, overflowCount) : new List<ChatMessage>();
            var live = overflowCount > 0 ? all.GetRange(overflowCount, all.Count - overflowCount) : all;
            var oldArchivePath = SessionArchivePath(id, current.id);
            var oldLivePath = SessionLivePath(id, current.id);
            byte[] oldArchiveBytes = null;
            byte[] oldLiveBytes = null;
            try
            {
                if (File.Exists(oldArchivePath)) oldArchiveBytes = File.ReadAllBytes(oldArchivePath);
                if (File.Exists(oldLivePath)) oldLiveBytes = File.ReadAllBytes(oldLivePath);
            }
            catch (Exception)
            {
                // 备份旧文件失败时继续尝试写入，失败会回退
            }

            if (!WriteArchiveAtomic(id, current.id, archive))
            {
                return false;
            }

            if (!WriteLiveFile(id, current.id, live))
            {
                TryRestoreFile(oldArchivePath, oldArchiveBytes);
                return false;
            }

            var oldTitle = current.title;
            var oldManualTitle = current.manualTitle;
            var oldUpdated = current.updatedAt;
            if (!string.IsNullOrEmpty(title) && title.Trim().Length > 0)
            {
                current.title = NormalizeTitle(title);
                current.manualTitle = manualTitle;
            }

            current.updatedAt = NowMs();
            if (!WriteSessionsFile(id, file))
            {
                current.title = oldTitle;
                current.manualTitle = oldManualTitle;
                current.updatedAt = oldUpdated;
                TryRestoreFile(oldLivePath, oldLiveBytes);
                TryRestoreFile(oldArchivePath, oldArchiveBytes);
                return false;
            }

            return true;
        }

        private static void TryRestoreFile(string path, byte[] bytes)
        {
            try
            {
                if (bytes == null)
                {
                    TryDeleteFile(path);
                    TryDeleteFile(path + ".bak");
                    return;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(path, bytes);
                MirrorSafeBackup(path, Encoding.UTF8.GetString(bytes));
            }
            catch (Exception)
            {
                // 回退失败保留现状，避免覆盖可读数据
            }
        }

        /// <summary>只保留 user/assistant，内容非 null；截最近 200 条（只存不裁剪内容）。</summary>
        public static List<ChatMessage> NormalizeHistory(List<ChatMessage> messages)
        {
            var all = new List<ChatMessage>();
            if (messages != null)
            {
                for (var i = 0; i < messages.Count; i++)
                {
                    var message = messages[i];
                    if (message == null)
                    {
                        continue;
                    }

                    var role = TrimRaw(message.role, 32).ToLowerInvariant();
                    if (role != "user" && role != "assistant")
                    {
                        continue;
                    }

                    all.Add(new ChatMessage(role, message.content ?? string.Empty));
                }
            }

            if (all.Count <= HistoryStoreLimit)
            {
                return all;
            }

            return all.GetRange(all.Count - HistoryStoreLimit, HistoryStoreLimit);
        }

        // ------------------------------------------------------------------ 文本清洗

        public static string TrimRaw(string value, int maxLength)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            var trimmed = value.Trim();
            if (maxLength <= 0 || trimmed.Length <= maxLength)
            {
                return trimmed;
            }

            return TruncateCodePoints(trimmed, maxLength);
        }

        public static string TrimText(string value, int maxLength)
        {
            return TrimRaw(value, maxLength);
        }

        private static string TruncateCodePoints(string value, int maxCodePoints)
        {
            var count = 0;
            var index = 0;
            while (index < value.Length)
            {
                if (count >= maxCodePoints)
                {
                    break;
                }

                index += char.IsHighSurrogate(value[index]) && index + 1 < value.Length
                    && char.IsLowSurrogate(value[index + 1]) ? 2 : 1;
                count++;
            }

            return value.Substring(0, index);
        }

        // ------------------------------------------------------------------ 原子写 / 宽容读

        private static string ReadWithBackup(string path)
        {
            var main = TryRead(path);
            if (main != null)
            {
                return main;
            }

            var backup = TryRead(path + ".bak");
            if (backup != null)
            {
                Debug.LogWarning("[ChatConfigStore] 主文件损坏，已从备份读取：" + Path.GetFileName(path));
                RepairMainFromBackup(path, backup);
                return backup;
            }

            return null;
        }

        private static string TryRead(string path)
        {
            try
            {
                if (!File.Exists(path))
                {
                    return null;
                }

                var json = File.ReadAllText(path, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(json))
                {
                    return null;
                }

                if (!(MiniJson.Parse(json) is Dictionary<string, object>))
                {
                    return null;
                }

                return json;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChatConfigStore] 读文件失败：" + Path.GetFileName(path) + " " + e.Message);
                return null;
            }
        }

        private static bool WriteJsonAtomic(string path, string json)
        {
            return TryWriteJsonAtomic(path, json, true);
        }

        /// <summary>
        /// 用最新安全内容覆写 .bak，并清理 .tmp/.recover-old 等旁路残留；
        /// 写入失败时删除 .bak，宁可丢备份也不能留下旧密钥/旧记录。
        /// </summary>
        private static bool MirrorSafeBackup(string path, string json)
        {
            var bak = path + ".bak";
            var bakTmp = path + ".bak.tmp";
            var ok = true;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using (var stream = new FileStream(bakTmp, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                {
                    writer.Write(json);
                    writer.Flush();
                    stream.Flush(true);
                }

                if (File.Exists(bak))
                {
                    File.Delete(bak);
                }

                File.Move(bakTmp, bak);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChatConfigStore] 更新安全备份失败：" + Path.GetFileName(path) + " " + e.Message);
                ok = false;
                TryDeleteFile(bak);
                TryDeleteFile(bakTmp);
            }

            try
            {
                var dir = Path.GetDirectoryName(path);
                var name = Path.GetFileName(path);
                var sidecarPrefix = name + ".";
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    var sidecars = Directory.GetFiles(dir);
                    for (var i = 0; i < sidecars.Length; i++)
                    {
                        var fileName = Path.GetFileName(sidecars[i]);
                        if (!fileName.StartsWith(sidecarPrefix, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(fileName, name + ".bak", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        try
                        {
                            File.Delete(sidecars[i]);
                        }
                        catch (Exception e)
                        {
                            ok = false;
                            Debug.LogWarning("[ChatConfigStore] 清理旁路残留失败：" + fileName
                                + " " + e.Message);
                        }
                    }
                }
            }
            catch (Exception e)
            {
                ok = false;
                Debug.LogWarning("[ChatConfigStore] 扫描旁路残留失败：" + e.Message);
            }

            return ok;
        }

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception)
            {
                // 清理失败由调用方解钥/安全备份逻辑记录，不覆盖上层错误
            }
        }

        private static bool TryWriteJsonAtomic(string path, string json, bool logWarnings)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }

            var tmp = path + ".tmp";
            var bak = path + ".bak";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                MaybeFailStep("writeTmp");
                using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                {
                    writer.Write(json);
                    writer.Flush();
                    stream.Flush(true);
                }

                if (!File.Exists(path))
                {
                    MaybeFailStep("moveFirst");
                    File.Move(tmp, path);
                    return true;
                }

                try
                {
                    MaybeFailStep("replace");
                    File.Replace(tmp, path, bak, true);
                    return true;
                }
                catch (Exception)
                {
                    // 部分 Android 文件系统不支持 File.Replace：改用同目录改名回退
                }

                try
                {
                    if (File.Exists(bak))
                    {
                        MaybeFailStep("deleteBak");
                        File.Delete(bak);
                    }

                    MaybeFailStep("moveBak");
                    File.Move(path, bak);
                    MaybeFailStep("moveMain");
                    File.Move(tmp, path);
                    return true;
                }
                catch (Exception e)
                {
                    if (logWarnings)
                    {
                        Debug.LogWarning("[ChatConfigStore] 原子写回退失败：" + e.GetType().Name + ": " + e.Message);
                    }

                    if (!File.Exists(path) && File.Exists(bak))
                    {
                        try
                        {
                            MaybeFailStep("rollback");
                            File.Move(bak, path);
                        }
                        catch (Exception rollbackException)
                        {
                            if (logWarnings)
                            {
                                Debug.LogWarning("[ChatConfigStore] 回滚主文件失败：" + rollbackException.Message);
                            }
                        }
                    }

                    DeleteTemp(tmp);
                    return false;
                }
            }
            catch (Exception e)
            {
                if (logWarnings)
                {
                    Debug.LogWarning("[ChatConfigStore] 写文件失败：" + Path.GetFileName(path) + " "
                        + e.GetType().Name + ": " + e.Message);
                }

                DeleteTemp(tmp);
                return false;
            }
        }

        /// <summary>用备份修复损坏主文件，保留 .bak 不被损坏内容覆盖。</summary>
        private static void RepairMainFromBackup(string path, string backupJson)
        {
            var tmp = path + ".tmp";
            var old = path + ".recover-old";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                {
                    writer.Write(backupJson);
                    writer.Flush();
                    stream.Flush(true);
                }

                if (File.Exists(old))
                {
                    File.Delete(old);
                }

                if (File.Exists(path))
                {
                    File.Move(path, old);
                }

                File.Move(tmp, path);
                if (File.Exists(old))
                {
                    File.Delete(old);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChatConfigStore] 修复主文件失败：" + e.Message);
                if (!File.Exists(path) && File.Exists(old))
                {
                    try
                    {
                        File.Move(old, path);
                    }
                    catch (Exception rollbackException)
                    {
                        Debug.LogWarning("[ChatConfigStore] 修复回滚失败：" + rollbackException.Message);
                    }
                }

                DeleteTemp(tmp);
            }
        }

        private static void DeleteTemp(string tmp)
        {
            try
            {
                if (File.Exists(tmp))
                {
                    File.Delete(tmp);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ChatConfigStore] 清理临时文件失败：" + e.Message);
            }
        }
    }
}
