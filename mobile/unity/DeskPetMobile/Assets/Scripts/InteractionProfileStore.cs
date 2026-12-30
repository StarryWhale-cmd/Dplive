using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DeskPet.Story;
using UnityEngine;

namespace DeskPet
{
    /// <summary>一个模型的气泡台词覆盖项（只保存与默认不同的内容，空列表回退内置默认）。</summary>
    public sealed class InteractionProfileData
    {
        public int version = InteractionProfileStore.Version;
        public string modelId = string.Empty;
        public readonly Dictionary<string, List<string>> lines = new Dictionary<string, List<string>>();
        public List<string> idleChat = new List<string>();

        public InteractionProfileData Clone()
        {
            var copy = new InteractionProfileData
            {
                version = version,
                modelId = modelId ?? string.Empty
            };
            foreach (var pair in lines)
            {
                copy.lines[pair.Key] = pair.Value != null
                    ? new List<string>(pair.Value)
                    : new List<string>();
            }

            copy.idleChat = idleChat != null ? new List<string>(idleChat) : new List<string>();
            return copy;
        }
    }

    public enum InteractionProfileSaveResult
    {
        Ok = 0,
        WriteFailed
    }

    /// <summary>
    /// 互动人设独立存储：persistentDataPath/profiles/&lt;modelKey&gt;.json。
    /// 原子写 + .bak 恢复 + 损坏回退默认；按 modelId 隔离；不写 settings.json/manual/日志。
    /// </summary>
    public static class InteractionProfileStore
    {
        public const int Version = 1;
        public const string IdleChatKey = "idleChat";
        public const int MaxFieldChars = 4000;
        public const int MaxLineLength = 500;
        public const int MaxLinesPerKey = 100;

        private static readonly string[] KeysWithIdle = BuildKeysWithIdle();
        private static readonly Dictionary<string, InteractionProfileData> Cache =
            new Dictionary<string, InteractionProfileData>(StringComparer.Ordinal);

        private static string _rootOverride;
        private static string _activeModelId = string.Empty;

#if UNITY_EDITOR
        public static Func<string, bool> TestFailWrite;

        public static void ResetTestHooks()
        {
            TestFailWrite = null;
        }

        private static void MaybeFail(string step)
        {
            var hook = TestFailWrite;
            if (hook != null && hook(step))
            {
                throw new IOException("InteractionProfileStore 注入失败: " + step);
            }
        }
#else
        private static void MaybeFail(string step)
        {
        }
#endif

        public static IReadOnlyList<string> LineKeys
        {
            get { return PetLines.OrderedKeys; }
        }

        public static IReadOnlyList<string> AllKeys
        {
            get { return KeysWithIdle; }
        }

        public static string DataRoot
        {
            get
            {
                return string.IsNullOrEmpty(_rootOverride)
                    ? Path.Combine(Application.persistentDataPath, "profiles")
                    : _rootOverride;
            }
        }

        public static string ActiveModelId
        {
            get { return _activeModelId; }
        }

        public static void SetActiveModelId(string modelId)
        {
            var next = modelId ?? string.Empty;
            if (next == _activeModelId)
            {
                return;
            }

            _activeModelId = next;
            Debug.Log("CI_PROFILE active model=[" + _activeModelId + "]");
        }

        public static void SetActiveModelIdForTest(string modelId)
        {
            _activeModelId = modelId ?? string.Empty;
        }

        public static void SetDataRootForTest(string root)
        {
            _rootOverride = root;
            Cache.Clear();
        }

        public static void ResetDataRootForTest()
        {
            _rootOverride = null;
            Cache.Clear();
        }

        public static void ClearCacheForTest()
        {
            Cache.Clear();
        }

        private static string[] BuildKeysWithIdle()
        {
            var keys = PetLines.OrderedKeys;
            var result = new string[keys.Count + 1];
            for (var i = 0; i < keys.Count; i++)
            {
                result[i] = keys[i];
            }

            result[result.Length - 1] = IdleChatKey;
            return result;
        }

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

            return sb + "_" + Fnv1a(raw).ToString("x8");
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

        public static string ProfilePath(string modelId)
        {
            return Path.Combine(DataRoot, ModelKey(modelId) + ".json");
        }

        public static InteractionProfileData Load(string modelId)
        {
            var key = modelId ?? string.Empty;
            var cached = GetCached(key);
            return cached.Clone();
        }

        public static InteractionProfileData LoadEffective(string modelId)
        {
            var key = modelId ?? string.Empty;
            return Effective(GetCached(key), key);
        }

        public static InteractionProfileSaveResult Save(string modelId, InteractionProfileData data)
        {
            var key = modelId ?? string.Empty;
            var normalized = NormalizeOverride(data, key);
            Cache[key] = normalized;
            try
            {
                if (normalized.lines.Count == 0 && normalized.idleChat.Count == 0)
                {
                    DeleteProfileFiles(key);
                    return InteractionProfileSaveResult.Ok;
                }

                Directory.CreateDirectory(DataRoot);
                var path = ProfilePath(key);
                var bytes = new UTF8Encoding(false).GetBytes(SerializeForStorage(normalized));
                if (!WriteBytesAtomic(path, bytes, "profile"))
                {
                    return InteractionProfileSaveResult.WriteFailed;
                }

                if (!WriteBytesAtomic(path + ".bak", bytes, "profile-backup"))
                {
                    Debug.LogWarning("[InteractionProfile] 备份写入失败 model=[" + key + "]");
                }

                return InteractionProfileSaveResult.Ok;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[InteractionProfile] 保存失败 model=[" + key + "]：" + e.Message);
                return InteractionProfileSaveResult.WriteFailed;
            }
        }

        /// <summary>只更新内存覆盖层（编辑即时生效），不写盘。</summary>
        public static InteractionProfileData StageDraft(string modelId, InteractionProfileData data)
        {
            var key = modelId ?? string.Empty;
            var normalized = NormalizeOverride(data, key);
            Cache[key] = normalized;
            return normalized.Clone();
        }

        public static bool ResetToDefaults(string modelId)
        {
            var key = modelId ?? string.Empty;
            Cache.Remove(key);
            try
            {
                DeleteProfileFiles(key);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[InteractionProfile] 恢复默认失败 model=[" + key + "]：" + e.Message);
                return false;
            }
        }

        public static string[] GetActiveLines(string key)
        {
            if (string.IsNullOrEmpty(key) || !PetLines.Has(key))
            {
                return new string[0];
            }

            var data = GetCached(_activeModelId);
            List<string> list;
            if (data.lines.TryGetValue(key, out list) && list != null && list.Count > 0)
            {
                return list.ToArray();
            }

            return PetLines.DefaultFor(key);
        }

        public static string[] GetActiveIdleChat()
        {
            var data = GetCached(_activeModelId);
            if (data.idleChat != null && data.idleChat.Count > 0)
            {
                return data.idleChat.ToArray();
            }

            return PetChatter.GetDefaultLines();
        }

        public static string[] GetEffectiveLines(string modelId, string key)
        {
            if (string.IsNullOrEmpty(key) || !PetLines.Has(key))
            {
                return new string[0];
            }

            var data = GetCached(modelId ?? string.Empty);
            List<string> list;
            if (data.lines.TryGetValue(key, out list) && list != null && list.Count > 0)
            {
                return list.ToArray();
            }

            return PetLines.DefaultFor(key);
        }

        public static string[] GetEffectiveIdleChat(string modelId)
        {
            var data = GetCached(modelId ?? string.Empty);
            if (data.idleChat != null && data.idleChat.Count > 0)
            {
                return data.idleChat.ToArray();
            }

            return PetChatter.GetDefaultLines();
        }

        public static InteractionProfileData Effective(InteractionProfileData overrides, string modelId)
        {
            var key = modelId ?? string.Empty;
            var result = new InteractionProfileData { version = Version, modelId = key };
            foreach (var lineKey in PetLines.OrderedKeys)
            {
                List<string> list = null;
                if (overrides != null && overrides.lines.TryGetValue(lineKey, out var raw) && raw != null)
                {
                    list = NormalizeLines(raw);
                }

                if (list == null || list.Count == 0)
                {
                    list = new List<string>(PetLines.DefaultFor(lineKey));
                }

                result.lines[lineKey] = list;
            }

            var idle = overrides != null && overrides.idleChat != null
                ? NormalizeLines(overrides.idleChat)
                : new List<string>();
            if (idle.Count == 0)
            {
                idle = new List<string>(PetChatter.GetDefaultLines());
            }

            result.idleChat = idle;
            return result;
        }

        public static List<string> SplitInput(string text)
        {
            return NormalizeLines(new[] { text ?? string.Empty });
        }

        public static string JoinInput(IEnumerable<string> lines)
        {
            return lines == null ? string.Empty : string.Join("\n", lines);
        }

        public static string SerializeForStorage(InteractionProfileData data)
        {
            var key = data != null ? (data.modelId ?? string.Empty) : string.Empty;
            return SerializeCore(NormalizeOverride(data, key), key, null);
        }

        public static string SerializeForExport(InteractionProfileData data, string modelName)
        {
            var key = data != null ? (data.modelId ?? string.Empty) : string.Empty;
            var effective = Effective(data, key);
            return SerializeCore(effective, key, modelName ?? string.Empty);
        }

        public static bool TryParse(string json, string expectedModelId, out InteractionProfileData data)
        {
            data = null;
            try
            {
                if (string.IsNullOrWhiteSpace(json))
                {
                    return false;
                }

                var root = MiniJson.ParseObject(json);
                if (root == null)
                {
                    return false;
                }

                var expected = expectedModelId ?? string.Empty;
                var parsedModelId = root.ContainsKey("modelId")
                    ? MiniJson.AsString(root["modelId"], string.Empty)
                    : string.Empty;
                if (!string.IsNullOrEmpty(parsedModelId) && parsedModelId != expected)
                {
                    return false;
                }

                var parsed = new InteractionProfileData { version = Version, modelId = expected };
                object linesObj;
                if (root.TryGetValue("lines", out linesObj))
                {
                    var linesMap = MiniJson.AsObject(linesObj);
                    if (linesMap != null)
                    {
                        foreach (var key in PetLines.OrderedKeys)
                        {
                            object value;
                            if (!linesMap.TryGetValue(key, out value)) continue;
                            var arr = MiniJson.AsArray(value);
                            if (arr == null) continue;
                            var raw = new List<string>();
                            for (var i = 0; i < arr.Count; i++)
                            {
                                if (arr[i] is string s)
                                {
                                    raw.Add(s);
                                }
                            }

                            var normalized = NormalizeLines(raw);
                            if (normalized.Count > 0)
                            {
                                parsed.lines[key] = normalized;
                            }
                        }
                    }
                }

                object idleObj;
                if (root.TryGetValue("idleChat", out idleObj))
                {
                    var arr = MiniJson.AsArray(idleObj);
                    if (arr != null)
                    {
                        var raw = new List<string>();
                        for (var i = 0; i < arr.Count; i++)
                        {
                            if (arr[i] is string s)
                            {
                                raw.Add(s);
                            }
                        }

                        var normalized = NormalizeLines(raw);
                        if (normalized.Count > 0)
                        {
                            parsed.idleChat = normalized;
                        }
                    }
                }

                data = parsed;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static InteractionProfileData GetCached(string modelId)
        {
            var key = modelId ?? string.Empty;
            InteractionProfileData cached;
            if (Cache.TryGetValue(key, out cached) && cached != null)
            {
                return cached;
            }

            var loaded = LoadFromDisk(key);
            Cache[key] = loaded;
            return loaded;
        }

        private static InteractionProfileData LoadFromDisk(string modelId)
        {
            var path = ProfilePath(modelId);
            var main = ReadProfileFile(path, modelId);
            if (main != null)
            {
                return main;
            }

            var backupPath = path + ".bak";
            var backup = ReadProfileFile(backupPath, modelId);
            if (backup != null)
            {
                try
                {
                    var bytes = new UTF8Encoding(false).GetBytes(SerializeForStorage(backup));
                    if (WriteBytesAtomic(path, bytes, "profile-recover"))
                    {
                        Debug.Log("CI_PROFILE recovered model=[" + (modelId ?? string.Empty) + "]");
                    }
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[InteractionProfile] 主文件恢复失败：" + e.Message);
                }

                return backup;
            }

            return new InteractionProfileData { version = Version, modelId = modelId ?? string.Empty };
        }

        private static InteractionProfileData ReadProfileFile(string path, string modelId)
        {
            if (!File.Exists(path))
            {
                return null;
            }

            try
            {
                var json = File.ReadAllText(path, Encoding.UTF8);
                InteractionProfileData parsed;
                if (!TryParse(json, modelId, out parsed))
                {
                    Debug.LogWarning("[InteractionProfile] 文件损坏或不属于当前模型：" + Path.GetFileName(path));
                    return null;
                }

                return NormalizeOverride(parsed, modelId);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[InteractionProfile] 读取失败 " + Path.GetFileName(path) + "：" + e.Message);
                return null;
            }
        }

        private static InteractionProfileData NormalizeOverride(InteractionProfileData data, string modelId)
        {
            var key = modelId ?? string.Empty;
            var result = new InteractionProfileData { version = Version, modelId = key };
            if (data == null)
            {
                return result;
            }

            foreach (var lineKey in PetLines.OrderedKeys)
            {
                List<string> raw;
                if (!data.lines.TryGetValue(lineKey, out raw) || raw == null) continue;
                var normalized = NormalizeLines(raw);
                if (normalized.Count > 0)
                {
                    result.lines[lineKey] = normalized;
                }
            }

            if (data.idleChat != null)
            {
                var idle = NormalizeLines(data.idleChat);
                if (idle.Count > 0)
                {
                    result.idleChat = idle;
                }
            }

            return result;
        }

        private static List<string> NormalizeLines(IEnumerable<string> raw)
        {
            var result = new List<string>();
            if (raw == null)
            {
                return result;
            }

            foreach (var value in raw)
            {
                if (value == null) continue;
                var parts = value.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
                for (var i = 0; i < parts.Length; i++)
                {
                    var line = parts[i].Trim();
                    if (line.Length == 0) continue;
                    if (line.Length > MaxLineLength)
                    {
                        line = line.Substring(0, MaxLineLength);
                    }

                    result.Add(line);
                    if (result.Count >= MaxLinesPerKey)
                    {
                        return result;
                    }
                }
            }

            return result;
        }

        private static string SerializeCore(InteractionProfileData data, string modelId, string modelName)
        {
            var sb = new StringBuilder();
            sb.Append("{\n");
            sb.Append("  \"version\": ").Append(Version).Append(",\n");
            sb.Append("  \"modelId\": \"").Append(EscapeJson(modelId ?? string.Empty)).Append("\",\n");
            if (modelName != null)
            {
                sb.Append("  \"modelName\": \"").Append(EscapeJson(modelName)).Append("\",\n");
            }

            sb.Append("  \"lines\": {");
            var first = true;
            foreach (var key in PetLines.OrderedKeys)
            {
                List<string> list;
                if (data == null || !data.lines.TryGetValue(key, out list) || list == null || list.Count == 0)
                {
                    continue;
                }

                if (!first) sb.Append(",");
                first = false;
                sb.Append("\n    \"").Append(EscapeJson(key)).Append("\": ");
                AppendStringArray(sb, list);
            }

            if (!first) sb.Append("\n  ");
            sb.Append("},\n");

            sb.Append("  \"idleChat\": ");
            AppendStringArray(sb, data != null && data.idleChat != null ? data.idleChat : new List<string>());
            sb.Append("\n}");
            return sb.ToString();
        }

        private static void AppendStringArray(StringBuilder sb, IList<string> list)
        {
            sb.Append("[");
            for (var i = 0; i < list.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append("\"").Append(EscapeJson(list[i] ?? string.Empty)).Append("\"");
            }

            sb.Append("]");
        }

        private static string EscapeJson(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            var sb = new StringBuilder(text.Length + 8);
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20)
                        {
                            sb.Append("\\u").Append(((int)c).ToString("x4"));
                        }
                        else
                        {
                            sb.Append(c);
                        }

                        break;
                }
            }

            return sb.ToString();
        }

        private static void DeleteProfileFiles(string modelId)
        {
            var path = ProfilePath(modelId);
            var suffixes = new[] { string.Empty, ".bak", ".tmp", ".old" };
            for (var i = 0; i < suffixes.Length; i++)
            {
                var file = path + suffixes[i];
                if (File.Exists(file))
                {
                    File.Delete(file);
                }
            }
        }

        private static bool WriteBytesAtomic(string path, byte[] bytes, string step)
        {
            if (string.IsNullOrEmpty(path) || bytes == null)
            {
                return false;
            }

            var tmp = path + ".tmp";
            var old = path + ".old";
            try
            {
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                MaybeFail(step + ".write");
                using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }

                MaybeFail(step + ".replace");
                if (!File.Exists(path))
                {
                    File.Move(tmp, path);
                    return true;
                }

                TryDelete(old);
                try
                {
                    File.Replace(tmp, path, old, true);
                }
                catch (Exception)
                {
                    File.Delete(path);
                    File.Move(tmp, path);
                }

                TryDelete(old);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[InteractionProfile] 原子写失败 step=" + step + "：" + e.Message);
                TryDelete(tmp);
                TryDelete(old);
                return false;
            }
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception)
            {
                // 清理失败不阻断主流程
            }
        }
    }
}
