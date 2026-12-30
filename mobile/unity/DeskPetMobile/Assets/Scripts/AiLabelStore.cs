using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace DeskPet
{
    public enum AiLabelKind
    {
        Expression,
        Action
    }

    [Serializable]
    public sealed class AiLabelEntry
    {
        public string name = string.Empty;
        public string label = string.Empty;
    }

    [Serializable]
    public sealed class AiLabelModelData
    {
        public string modelId = string.Empty;
        public List<AiLabelEntry> expressions = new List<AiLabelEntry>();
        public List<AiLabelEntry> actions = new List<AiLabelEntry>();
    }

    [Serializable]
    public sealed class AiLabelsFile
    {
        public int version = AiLabelStore.CurrentVersion;
        public List<AiLabelModelData> models = new List<AiLabelModelData>();
    }

    /// <summary>
    /// AI 表情/动作标签独立存储：persistentDataPath/chat/ai-labels.json，按 modelId 隔离。
    /// 原子写 + 备份恢复 + 宽容读；不写 settings.json，也不改动任何运行时选择状态。
    /// </summary>
    public static class AiLabelStore
    {
        public const int CurrentVersion = 1;
        public const int MaxLabelLength = 24;
        public const int MaxModelIdLength = 128;
        public const int MaxNameLength = 128;

        private static string _filePathOverride;
        private static AiLabelsFile _data;

        public static string FilePath
        {
            get
            {
                return string.IsNullOrEmpty(_filePathOverride)
                    ? Path.Combine(Application.persistentDataPath, "chat", "ai-labels.json")
                    : _filePathOverride;
            }
        }

        public static void SetFilePathForTest(string path)
        {
            _filePathOverride = path;
            _data = null;
        }

        public static void ClearFilePathForTest()
        {
            _filePathOverride = null;
            _data = null;
        }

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
                throw new IOException("AiLabelStore 注入失败: " + step);
            }
        }
#else
        private static void MaybeFailStep(string step)
        {
        }
#endif

        private static void EnsureLoaded()
        {
            if (_data == null)
            {
                _data = LoadFromPath(FilePath);
            }
        }

        public static void Reload()
        {
            _data = null;
        }

        public static string GetLabel(string modelId, AiLabelKind kind, string name)
        {
            EnsureLoaded();
            var model = FindModel(_data, modelId, false);
            if (model == null)
            {
                return string.Empty;
            }

            var list = kind == AiLabelKind.Expression ? model.expressions : model.actions;
            for (var i = 0; i < list.Count; i++)
            {
                var entry = list[i];
                if (entry != null && entry.name == name)
                {
                    return entry.label ?? string.Empty;
                }
            }

            return string.Empty;
        }

        /// <summary>清洗后写入并立即落盘；空标签表示清除该条。返回是否实际发生变化。</summary>
        public static bool SetLabel(string modelId, AiLabelKind kind, string name, string rawLabel)
        {
            EnsureLoaded();
            var sanitizedModelId = SanitizeModelId(modelId);
            var sanitizedName = SanitizeName(name);
            if (sanitizedName.Length == 0)
            {
                return false;
            }

            var sanitizedLabel = SanitizeLabel(rawLabel);
            var model = FindModel(_data, sanitizedModelId, true);
            var list = kind == AiLabelKind.Expression ? model.expressions : model.actions;
            var existing = -1;
            for (var i = 0; i < list.Count; i++)
            {
                if (list[i] != null && list[i].name == sanitizedName)
                {
                    existing = i;
                    break;
                }
            }

            var previous = existing >= 0 ? (list[existing].label ?? string.Empty) : string.Empty;
            if (previous == sanitizedLabel)
            {
                if (sanitizedLabel.Length == 0 && existing >= 0)
                {
                    list.RemoveAt(existing);
                    PruneEmptyModel(model);
                    Save();
                    return true;
                }

                return false;
            }

            if (sanitizedLabel.Length == 0)
            {
                if (existing >= 0)
                {
                    list.RemoveAt(existing);
                }
            }
            else if (existing >= 0)
            {
                list[existing].label = sanitizedLabel;
            }
            else
            {
                list.Add(new AiLabelEntry { name = sanitizedName, label = sanitizedLabel });
            }

            PruneEmptyModel(model);
            Save();
            return true;
        }

        public static void ClearAllForTest()
        {
            _data = new AiLabelsFile();
            Save();
        }

        private static AiLabelModelData FindModel(AiLabelsFile file, string modelId, bool create)
        {
            if (file.models == null)
            {
                file.models = new List<AiLabelModelData>();
            }

            var key = SanitizeModelId(modelId);
            for (var i = 0; i < file.models.Count; i++)
            {
                var model = file.models[i];
                if (model != null && SanitizeModelId(model.modelId) == key)
                {
                    return model;
                }
            }

            if (!create)
            {
                return null;
            }

            var created = new AiLabelModelData { modelId = key };
            file.models.Add(created);
            return created;
        }

        private static void PruneEmptyModel(AiLabelModelData model)
        {
            if (model == null || _data == null)
            {
                return;
            }

            if ((model.expressions == null || model.expressions.Count == 0)
                && (model.actions == null || model.actions.Count == 0))
            {
                _data.models.Remove(model);
            }
        }

        public static string SanitizeModelId(string raw)
        {
            if (string.IsNullOrEmpty(raw))
            {
                return string.Empty;
            }

            var trimmed = raw.Trim();
            if (trimmed.Length > MaxModelIdLength)
            {
                trimmed = trimmed.Substring(0, MaxModelIdLength);
            }

            var sb = new StringBuilder(trimmed.Length);
            foreach (var c in trimmed)
            {
                if (char.IsControl(c) || char.IsWhiteSpace(c))
                {
                    continue;
                }

                sb.Append(c);
            }

            return sb.ToString();
        }

        public static string SanitizeName(string raw)
        {
            if (string.IsNullOrEmpty(raw))
            {
                return string.Empty;
            }

            var trimmed = raw.Trim();
            if (trimmed.Length > MaxNameLength)
            {
                trimmed = trimmed.Substring(0, MaxNameLength);
            }

            foreach (var c in trimmed)
            {
                if (char.IsControl(c))
                {
                    return string.Empty;
                }
            }

            return trimmed;
        }

        /// <summary>去空白/控制符/〔〕/冒号，按码点截断到 24 字；返回空串表示无自定义标签。</summary>
        public static string SanitizeLabel(string raw)
        {
            if (string.IsNullOrEmpty(raw))
            {
                return string.Empty;
            }

            var sb = new StringBuilder(raw.Length);
            for (var i = 0; i < raw.Length; i++)
            {
                var c = raw[i];
                if (c == '〔' || c == '〕' || c == ':' || c == '：')
                {
                    continue;
                }

                var category = char.GetUnicodeCategory(c);
                if (category == System.Globalization.UnicodeCategory.Control
                    || category == System.Globalization.UnicodeCategory.Format
                    || category == System.Globalization.UnicodeCategory.SpaceSeparator
                    || category == System.Globalization.UnicodeCategory.LineSeparator
                    || category == System.Globalization.UnicodeCategory.ParagraphSeparator)
                {
                    continue;
                }

                sb.Append(c);
            }

            if (sb.Length == 0)
            {
                return string.Empty;
            }

            var count = 0;
            var cut = 0;
            for (var i = 0; i < sb.Length && count < MaxLabelLength; i++)
            {
                var c = sb[i];
                if (char.IsHighSurrogate(c) && i + 1 < sb.Length && char.IsLowSurrogate(sb[i + 1]))
                {
                    i++;
                }

                cut = i + 1;
                count++;
            }

            return sb.ToString(0, cut);
        }

        public static AiLabelsFile LoadFromPath(string path)
        {
            var loaded = TryLoad(path);
            if (loaded != null)
            {
                return loaded;
            }

            var backup = path + ".bak";
            var fromBackup = TryLoad(backup);
            if (fromBackup != null)
            {
                Debug.LogWarning("[AiLabelStore] 标签文件损坏，已从备份恢复：" + backup);
                RestoreBackupToMain(path, backup);
                return fromBackup;
            }

            if (File.Exists(path))
            {
                Debug.LogWarning("[AiLabelStore] 标签文件不可读，按空表处理：" + path);
            }

            return new AiLabelsFile();
        }

        private static AiLabelsFile TryLoad(string path)
        {
            try
            {
                if (!File.Exists(path))
                {
                    return null;
                }

                var json = File.ReadAllText(path);
                if (string.IsNullOrEmpty(json))
                {
                    return null;
                }

                var parsed = JsonUtility.FromJson<AiLabelsFile>(json);
                if (parsed == null)
                {
                    return null;
                }

                return SanitizeData(parsed);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[AiLabelStore] 读标签文件失败：" + path + " " + e.Message);
                return null;
            }
        }

        private static AiLabelsFile SanitizeData(AiLabelsFile source)
        {
            var file = new AiLabelsFile { version = CurrentVersion };
            if (source == null || source.models == null)
            {
                return file;
            }

            var seenModels = new HashSet<string>(StringComparer.Ordinal);
            foreach (var rawModel in source.models)
            {
                if (rawModel == null)
                {
                    continue;
                }

                var modelId = SanitizeModelId(rawModel.modelId);
                if (!seenModels.Add(modelId))
                {
                    continue;
                }

                var model = new AiLabelModelData { modelId = modelId };
                model.expressions = SanitizeEntries(rawModel.expressions);
                model.actions = SanitizeEntries(rawModel.actions);
                if (model.expressions.Count == 0 && model.actions.Count == 0)
                {
                    continue;
                }

                file.models.Add(model);
            }

            return file;
        }

        private static List<AiLabelEntry> SanitizeEntries(List<AiLabelEntry> source)
        {
            var entries = new List<AiLabelEntry>();
            if (source == null)
            {
                return entries;
            }

            foreach (var raw in source)
            {
                if (raw == null)
                {
                    continue;
                }

                var name = SanitizeName(raw.name);
                if (name.Length == 0)
                {
                    continue;
                }

                var label = SanitizeLabel(raw.label);
                var index = -1;
                for (var i = 0; i < entries.Count; i++)
                {
                    if (entries[i].name == name)
                    {
                        index = i;
                        break;
                    }
                }

                if (label.Length == 0)
                {
                    if (index >= 0)
                    {
                        entries.RemoveAt(index);
                    }

                    continue;
                }

                if (index >= 0)
                {
                    entries[index].label = label;
                }
                else
                {
                    entries.Add(new AiLabelEntry { name = name, label = label });
                }
            }

            return entries;
        }

        public static void Save()
        {
            EnsureLoaded();
            if (_data == null)
            {
                _data = new AiLabelsFile();
            }

            SaveTo(_data, FilePath);
        }

        public static void SaveTo(AiLabelsFile data, string path)
        {
            if (data == null || string.IsNullOrEmpty(path))
            {
                return;
            }

            var sanitized = SanitizeData(data);
            var tmp = path + ".tmp";
            var bak = path + ".bak";
            try
            {
                var directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                var json = JsonUtility.ToJson(sanitized, true);
                WriteTempFile(tmp, json);

                if (!File.Exists(path))
                {
                    MaybeFailStep("moveMain");
                    File.Move(tmp, path);
                    return;
                }

                try
                {
                    MaybeFailStep("replace");
                    File.Replace(tmp, path, bak, true);
                    return;
                }
                catch (Exception)
                {
                    // Android 某些文件系统不支持 File.Replace：回退同目录改名路径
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
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[AiLabelStore] 原子写回退失败：" + e.GetType().Name + ": " + e.Message);
                    if (!File.Exists(path) && File.Exists(bak))
                    {
                        try
                        {
                            MaybeFailStep("rollback");
                            File.Move(bak, path);
                        }
                        catch (Exception rollbackException)
                        {
                            Debug.LogWarning("[AiLabelStore] 回退恢复标签文件失败："
                                + rollbackException.GetType().Name + ": " + rollbackException.Message);
                        }
                    }

                    DeleteTempFile(tmp);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[AiLabelStore] 写标签文件失败：" + e.GetType().Name + ": " + e.Message);
                DeleteTempFile(tmp);
            }
        }

        private static void WriteTempFile(string tmp, string json)
        {
            MaybeFailStep("writeTmp");
            using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            {
                writer.Write(json);
                writer.Flush();
                stream.Flush(true);
            }
        }

        private static void DeleteTempFile(string tmp)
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
                Debug.LogWarning("[AiLabelStore] 清理临时标签文件失败：" + tmp + " "
                    + e.GetType().Name + ": " + e.Message);
            }
        }

        private static void RestoreBackupToMain(string path, string backup)
        {
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(backup))
            {
                return;
            }

            var tmp = path + ".tmp";
            var old = path + ".recover-old";
            try
            {
                var bytes = File.ReadAllBytes(backup);
                MaybeFailStep("recoveryWriteTmp");
                using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }

                if (!File.Exists(path))
                {
                    MaybeFailStep("recoveryMoveMain");
                    File.Move(tmp, path);
                    return;
                }

                if (File.Exists(old))
                {
                    File.Delete(old);
                }

                MaybeFailStep("recoveryMoveOld");
                File.Move(path, old);
                try
                {
                    MaybeFailStep("recoveryMoveMain");
                    File.Move(tmp, path);
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[AiLabelStore] 备份恢复替换标签文件失败："
                        + e.GetType().Name + ": " + e.Message);
                    if (!File.Exists(path) && File.Exists(old))
                    {
                        try
                        {
                            MaybeFailStep("recoveryRollback");
                            File.Move(old, path);
                        }
                        catch (Exception rollbackException)
                        {
                            Debug.LogWarning("[AiLabelStore] 备份恢复回滚标签文件失败："
                                + rollbackException.GetType().Name + ": " + rollbackException.Message);
                        }
                    }

                    DeleteTempFile(tmp);
                    return;
                }

                try
                {
                    if (File.Exists(old))
                    {
                        File.Delete(old);
                    }
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[AiLabelStore] 清理恢复旧标签文件失败：" + e.GetType().Name + ": " + e.Message);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[AiLabelStore] 从备份恢复标签文件失败：" + e.GetType().Name + ": " + e.Message);
                DeleteTempFile(tmp);
            }
        }
    }
}
