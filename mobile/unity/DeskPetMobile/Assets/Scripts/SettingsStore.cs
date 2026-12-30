using System;
using System.Collections.Generic;
using System.IO;
using DeskPet.Story;
using UnityEngine;

namespace DeskPet
{
    /// <summary>剧情字体（对话正文可调）。</summary>
    [Serializable]
    public sealed class StoryFontSettings
    {
        public string family = string.Empty;
        public float size = 13.5f;
        public float line = 1.75f;
    }

    [Serializable]
    public sealed class SmilePresetValues
    {
        public string name = string.Empty;
        public float mouth;
        public float eyes;
        public float brow;
    }

    /// <summary>戳表情槽位：按 modelId 存（内置为空串），auto/none 或具体 exp3 名。</summary>
    [Serializable]
    public sealed class PokeExpressionSlot
    {
        public string modelId = string.Empty;
        public string head = PokeExpressionResolver.Auto;
        public string body = PokeExpressionResolver.Auto;
    }

    [Serializable]
    public sealed class CustomPresetParam
    {
        public string id = string.Empty;
        public float value;
    }

    [Serializable]
    public sealed class CustomPreset
    {
        public string id = string.Empty;
        public string name = string.Empty;
        public string modelId = string.Empty;
        public List<string> expressionNames = new List<string>();
        public string motionName = string.Empty;
        public float duration = CustomPresetCatalog.DefaultDuration;
        public float fade = CustomPresetCatalog.DefaultFade;
        public List<CustomPresetParam> @params = new List<CustomPresetParam>();
        public long createdAt;
        public bool idleEnabled;
    }

    /// <summary>按 modelId 保存的呼吸幅度（默认 1.0；保持旧行为）。</summary>
    [Serializable]
    public sealed class ModelBreathScale
    {
        public string modelId = string.Empty;
        public float scale = 1f;
    }

    /// <summary>
    /// 设置与存档（对应桌面版 reference/desktop-renderer/ui-store.js 的 DEFAULTS）。
    /// 字段名尽量和桌面版一致，迁移时一眼能对上；范围钳制也照抄 numOr()。
    /// </summary>
    [Serializable]
    public sealed class PetSettings
    {
        public bool autoMode = true;
        public List<string> manualExpressions = new List<string>();
        public string activeModelId = string.Empty;

        // 互动 / 羁绊
        public int bondPts;
        public int bondLevelSeen;
        public bool ruaEnabled = true;
        public bool pokeEnabled = true;
        public bool swingEnabled = true;
        public List<PokeExpressionSlot> pokeExpressions = new List<PokeExpressionSlot>();
        public List<CustomPreset> customPresets = new List<CustomPreset>();
        public bool swayEnabled;
        public string bondExpr = "脸红";

        // 剧情
        public StoryFontSettings storyFont = new StoryFontSettings();
        public string storyBackground = "default";
        public int storyPosition = 1;
        public string storyExportFormat = "json";

        // 表现
        public float mouthRate = 4.5f;
        public bool talkFixedOn;
        public float talkFixedSec = 1.5f;
        public float shadowOpacity;
        public string manualMotion = string.Empty;
        public string framing = "full";
        public float bustCrop = 0.32f;
        public float zoom = 1f;
        public float positionOffsetX;
        public float positionOffsetY;
        public int fps = 45;
        public int quality = 1;
        public float gazeGain = 0.42f;
        public float headGain = 1f;
        public bool smileEnabled;
        public bool idleSmileUserDisabled;
        public float smileMouth;
        public float smileEyes;
        public float smileBrow;
        public List<SmilePresetValues> smilePresets = new List<SmilePresetValues>();
        public float wanderAmp = 0.5f;
        public int wanderDelay = 5000;
        public int hoverDelay = 2000;
        public float tiltAmp = 26f;
        public bool tiltEnabled = true;
        public bool bubbleEnabled = true;
        public bool breathingEnabled = true;
        public List<ModelBreathScale> breathScales = new List<ModelBreathScale>();
        public bool blinkEnabled = true;
        public bool idleActionsEnabled = true;
        public bool chatterEnabled = true;
        public int bubblePeriod = 150;
        public bool showStatus = true;
        public bool toolGesture = true;

        public float GetBreathScale(string modelId)
        {
            var id = modelId ?? string.Empty;
            if (breathScales != null)
            {
                for (var i = 0; i < breathScales.Count; i++)
                {
                    var entry = breathScales[i];
                    if (entry != null && string.Equals(entry.modelId ?? string.Empty, id, StringComparison.Ordinal))
                    {
                        return Mathf.Clamp(entry.scale, PetBreath.MinScale, PetBreath.MaxScale);
                    }
                }
            }
            return 1f;
        }

        public void SetBreathScale(string modelId, float scale)
        {
            var id = modelId ?? string.Empty;
            var value = Mathf.Clamp(scale, PetBreath.MinScale, PetBreath.MaxScale);
            if (breathScales == null) breathScales = new List<ModelBreathScale>();
            for (var i = breathScales.Count - 1; i >= 0; i--)
            {
                var entry = breathScales[i];
                if (entry == null || !string.Equals(entry.modelId ?? string.Empty, id, StringComparison.Ordinal))
                {
                    continue;
                }
                if (Mathf.Abs(value - 1f) < 0.0001f) breathScales.RemoveAt(i);
                else { entry.scale = value; return; }
            }
            if (Mathf.Abs(value - 1f) < 0.0001f) return;
            breathScales.Add(new ModelBreathScale { modelId = id, scale = value });
        }

        // 待机池 / 面板
        public List<string> idleMotions = new List<string> { "狗尾草切换出来", "竖手指切出来动画", "脱捕" };
        public List<string> idleExpressions = new List<string>();
        public List<string> idleSmiles = new List<string>();
        public List<string> collapsed = new List<string>();
        public float panelZoom = 1f;
    }

    /// <summary>
    /// 设置存取：Application.persistentDataPath/settings.json。
    /// 读不回来 / 文件坏了都退回默认值，绝不因为存档问题挡住启动。
    /// </summary>
    public static class SettingsStore
    {
        private static string _filePathOverride;

        public static string FilePath
        {
            get
            {
                return string.IsNullOrEmpty(_filePathOverride)
                    ? Path.Combine(Application.persistentDataPath, "settings.json")
                    : _filePathOverride;
            }
        }

        /// <summary>验收隔离：把设置读写指向临时文件，不碰真实 settings.json。</summary>
        public static void SetFilePathForTest(string path)
        {
            _filePathOverride = path;
            _current = null;
            PetModeGuard.ResetRuntimeStateForTest();
        }

        public static void ClearFilePathForTest()
        {
            _filePathOverride = null;
            _current = null;
            PetModeGuard.ResetRuntimeStateForTest();
        }

#if UNITY_EDITOR
        /// <summary>故障注入：返回 true 的步骤会抛 IOException，用于验证原子写/恢复失败路径。</summary>
        public static Func<string, bool> TestFailStep;

        public static void ResetTestHooks()
        {
            TestFailStep = null;
        }
#endif

        private static void MaybeFailStep(string step)
        {
#if UNITY_EDITOR
            var hook = TestFailStep;
            if (hook != null && hook(step))
            {
                throw new IOException("SettingsStore 注入失败: " + step);
            }
#endif
        }

        private static PetSettings _current;

        public static PetSettings Current
        {
            get
            {
                EnsureLoaded();
                return _current;
            }
        }

        public static void EnsureLoaded()
        {
            if (_current != null)
            {
                return;
            }

            _current = Load();
            if (PetModeGuard.RecoverPendingAfterLoad(_current))
            {
                Save();
            }
        }

        public static PetSettings Load()
        {
            return LoadFrom(FilePath);
        }

        public static PetSettings LoadFrom(string path)
        {
            var loaded = TryLoad(path);
            if (loaded != null)
            {
                return loaded;
            }

            // 主文件损坏/截断时用上一次原子的备份，避免退出瞬间丢失 active/画质等全部设置
            var backup = path + ".bak";
            var fromBackup = TryLoad(backup);
            if (fromBackup != null)
            {
                Debug.LogWarning("[SettingsStore] 主设置损坏，已从备份恢复：" + backup);
                RestoreBackupToMain(path, backup);
                return fromBackup;
            }

            return CreateDefaults();
        }

        private static PetSettings TryLoad(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    var json = File.ReadAllText(path);
                    if (!string.IsNullOrEmpty(json))
                    {
                        var loaded = JsonUtility.FromJson<PetSettings>(json);
                        if (loaded != null)
                        {
                            if (json.IndexOf("\"talkFixedSec\"", StringComparison.Ordinal) < 0)
                            {
                                loaded.talkFixedSec = 1.5f;
                            }

                            Clamp(loaded);
                            return loaded;
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[SettingsStore] 读设置失败：" + path + " " + e.Message);
            }

            return null;
        }

        public static PetSettings CreateDefaults()
        {
            return new PetSettings();
        }

        public static void Save()
        {
            EnsureLoaded();
            if (PetModeGuard.IsActive)
            {
                var autoMode = _current.autoMode;
                var idleActionsEnabled = _current.idleActionsEnabled;
                _current.autoMode = PetModeGuard.OriginalAutoMode;
                _current.idleActionsEnabled = PetModeGuard.OriginalIdleActionsEnabled;
                try
                {
                    SaveTo(_current, FilePath);
                }
                finally
                {
                    _current.autoMode = autoMode;
                    _current.idleActionsEnabled = idleActionsEnabled;
                }

                return;
            }

            SaveTo(_current, FilePath);
        }

        public static void SaveTo(PetSettings settings, string path)
        {
            if (settings == null || string.IsNullOrEmpty(path))
            {
                return;
            }

            var tmp = path + ".tmp";
            var bak = path + ".bak";
            try
            {
                Clamp(settings);
                var json = JsonUtility.ToJson(settings, true);
                // 原子写：先写 .tmp 并 flush，再替换；避免退出瞬间把 settings.json 截断成默认值
                WriteTempFile(tmp, json);

                if (!File.Exists(path))
                {
                    File.Move(tmp, path);
                    return;
                }

                try
                {
                    // 桌面/部分 Android 支持 File.Replace；Android fuse 上可能被 SELinux 拒绝
                    MaybeFailStep("replace");
                    File.Replace(tmp, path, bak, true);
                    return;
                }
                catch (Exception)
                {
                    // 部分 Android 文件系统不支持 File.Replace：退回同目录改名路径，不 Copy/Delete 主文件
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
                    Debug.LogWarning("[SettingsStore] 原子写回退失败：" + e.GetType().Name + ": " + e.Message);
                    if (!File.Exists(path) && File.Exists(bak))
                    {
                        try
                        {
                            MaybeFailStep("rollback");
                            File.Move(bak, path);
                        }
                        catch (Exception rollbackException)
                        {
                            Debug.LogWarning("[SettingsStore] 回退恢复主文件失败："
                                + rollbackException.GetType().Name + ": " + rollbackException.Message);
                        }
                    }

                    DeleteTempFile(tmp);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[SettingsStore] 写设置失败：" + e.GetType().Name + ": " + e.Message);
                DeleteTempFile(tmp);
            }
        }

        private static void WriteTempFile(string tmp, string json)
        {
            MaybeFailStep("writeTmp");
            using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(false)))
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
                Debug.LogWarning("[SettingsStore] 清理临时文件失败：" + tmp + " "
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
                    Debug.LogWarning("[SettingsStore] 备份恢复替换主文件失败："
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
                            Debug.LogWarning("[SettingsStore] 备份恢复回滚主文件失败："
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
                    Debug.LogWarning("[SettingsStore] 清理恢复旧文件失败：" + e.GetType().Name + ": " + e.Message);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[SettingsStore] 从备份恢复主文件失败：" + e.GetType().Name + ": " + e.Message);
                DeleteTempFile(tmp);
            }
        }

        public static void ResetToDefaults()
        {
            _current = CreateDefaults();
            Save();
        }

        /// <summary>羁绊：剧情选项只加不减（交接说明 §12.3）。</summary>
        public static void AddBond(int delta)
        {
            if (delta <= 0)
            {
                return;
            }

            var settings = Current;
            settings.bondPts = Mathf.Clamp(settings.bondPts + delta, 0, 9999);
            Save();
        }

        private static string SanitizeModelId(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return string.Empty;
            }

            var trimmed = id.Trim();
            if (trimmed.Length == 0 || trimmed.Length > 128)
            {
                return string.Empty;
            }

            foreach (var c in trimmed)
            {
                if (!char.IsLetterOrDigit(c) && c != '_' && c != '-')
                {
                    return string.Empty;
                }
            }

            return trimmed;
        }

        /// <summary>写进设置文件的永远是合法值（范围照抄 ui-store.js 的 numOr 约束）。</summary>
        public const float PositionOffsetLimit = 2f;

        public static void Clamp(PetSettings s)
        {
            if (s == null)
            {
                return;
            }

            s.bondPts = Mathf.Clamp(s.bondPts, 0, 9999);
            s.bondLevelSeen = Mathf.Clamp(s.bondLevelSeen, 0, 4);
            s.activeModelId = SanitizeModelId(s.activeModelId);
            s.mouthRate = ClampFloat(s.mouthRate, 1.5f, 8f, 4.5f);
            s.talkFixedSec = ClampFloat(s.talkFixedSec, 0.5f, 5f, 1.5f);
            s.shadowOpacity = ClampFloat(s.shadowOpacity, 0f, 1f, 0f);
            s.framing = s.framing == "bust" ? "bust" : "full";
            s.bustCrop = ClampFloat(s.bustCrop, 0.05f, 0.78f, 0.32f);
            s.zoom = ClampFloat(s.zoom, 0.45f, 2.6f, 1f);
            s.positionOffsetX = ClampFloat(s.positionOffsetX, -PositionOffsetLimit, PositionOffsetLimit, 0f);
            s.positionOffsetY = ClampFloat(s.positionOffsetY, -PositionOffsetLimit, PositionOffsetLimit, 0f);
            // 手机端有意只支持 30/45/60（桌面有“不限”，手机不提供）
            s.fps = s.fps == 30 || s.fps == 45 || s.fps == 60 ? s.fps : 45;
            s.quality = Mathf.Clamp(s.quality, 0, 2);
            // 低于 10% 时头/眼几乎不动，像是“追踪失效”，钳到可用范围
            s.gazeGain = ClampFloat(s.gazeGain, 0.1f, 1f, 0.42f);
            s.headGain = ClampFloat(s.headGain, 0f, 1.5f, 1f);
            if (s.breathScales == null) s.breathScales = new List<ModelBreathScale>();
            var breathSeen = new HashSet<string>();
            var breathClean = new List<ModelBreathScale>();
            foreach (var entry in s.breathScales)
            {
                if (entry == null) continue;
                var id = SanitizeModelId(entry.modelId);
                if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(entry.modelId)
                    && id != entry.modelId) continue;
                if (!breathSeen.Add(id)) continue;
                entry.modelId = id;
                entry.scale = ClampFloat(entry.scale, PetBreath.MinScale, PetBreath.MaxScale, 1f);
                if (Mathf.Abs(entry.scale - 1f) > 0.0001f) breathClean.Add(entry);
            }
            s.breathScales = breathClean;
            s.smileMouth = ClampFloat(s.smileMouth, -1f, 1f, 0f);
            s.smileEyes = ClampFloat(s.smileEyes, -1f, 1f, 0f);
            s.smileBrow = ClampFloat(s.smileBrow, -1f, 1f, 0f);
            if (s.smilePresets == null)
            {
                s.smilePresets = new List<SmilePresetValues>();
            }

            var seenPresetNames = new List<string>();
            var presets = new List<SmilePresetValues>();
            foreach (var preset in s.smilePresets)
            {
                if (preset == null || string.IsNullOrEmpty(preset.name)
                    || seenPresetNames.Contains(preset.name))
                {
                    continue;
                }

                seenPresetNames.Add(preset.name);
                preset.mouth = ClampFloat(preset.mouth, -1f, 1f, 0f);
                preset.eyes = ClampFloat(preset.eyes, -1f, 1f, 0f);
                preset.brow = ClampFloat(preset.brow, -1f, 1f, 0f);
                presets.Add(preset);
            }

            s.smilePresets = presets;

            s.wanderAmp = ClampFloat(s.wanderAmp, 0f, 1f, 0.5f);
            s.wanderDelay = Mathf.Clamp(s.wanderDelay, 2000, 20000);
            s.hoverDelay = Mathf.Clamp(s.hoverDelay, 1000, 8000);
            s.tiltAmp = ClampFloat(s.tiltAmp, 0f, 40f, 26f);
            s.bubblePeriod = Mathf.Clamp(s.bubblePeriod, 60, 600);
            s.panelZoom = ClampFloat(s.panelZoom, 0.65f, 1.9f, 1f);

            if (s.storyFont == null)
            {
                s.storyFont = new StoryFontSettings();
            }

            s.storyFont.family = StoryFonts.Normalize(s.storyFont.family);
            s.storyFont.size = ClampFloat(s.storyFont.size, 11f, 24f, 13.5f);
            s.storyFont.line = ClampFloat(s.storyFont.line, 1.2f, 2.6f, 1.75f);
            if (s.storyBackground == "warm")
            {
                s.storyBackground = "day";
            }
            if (s.storyBackground != "night" && s.storyBackground != "day")
            {
                s.storyBackground = "default";
            }

            s.storyPosition = Mathf.Clamp(s.storyPosition, 0, 2);
            if (s.storyExportFormat != "md" && s.storyExportFormat != "json")
            {
                s.storyExportFormat = "json";
            }

            if (s.manualExpressions == null)
            {
                s.manualExpressions = new List<string>();
            }

            if (s.idleMotions == null)
            {
                s.idleMotions = new List<string>();
            }

            if (s.idleExpressions == null)
            {
                s.idleExpressions = new List<string>();
            }

            if (s.idleSmiles == null)
            {
                s.idleSmiles = new List<string>();
            }

            if (s.collapsed == null)
            {
                s.collapsed = new List<string>();
            }

            if (string.IsNullOrEmpty(s.bondExpr))
            {
                s.bondExpr = "脸红";
            }

            s.pokeExpressions = ClampPokeSlots(s.pokeExpressions);
            s.customPresets = ClampCustomPresets(s.customPresets);
        }

        private static List<CustomPreset> ClampCustomPresets(List<CustomPreset> source)
        {
            var presets = new List<CustomPreset>();
            if (source == null)
            {
                return presets;
            }

            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var preset in source)
            {
                if (preset == null)
                {
                    continue;
                }

                var id = SanitizePresetId(preset.id);
                if (id.Length == 0 || !seenIds.Add(id))
                {
                    continue;
                }

                var rawModelId = preset.modelId ?? string.Empty;
                var modelId = SanitizeModelId(rawModelId);
                if (rawModelId.Trim().Length > 0 && modelId.Length == 0)
                {
                    continue;
                }

                var name = (preset.name ?? string.Empty).Trim();
                if (name.Length == 0)
                {
                    name = "未命名预设";
                }
                else if (name.Length > CustomPresetCatalog.MaxNameLength)
                {
                    name = name.Substring(0, CustomPresetCatalog.MaxNameLength);
                }

                var expressionNames = new List<string>();
                if (preset.expressionNames != null)
                {
                    foreach (var raw in preset.expressionNames)
                    {
                        var expressionName = (raw ?? string.Empty).Trim();
                        if (expressionName.Length == 0)
                        {
                            continue;
                        }

                        if (expressionName.Length > CustomPresetCatalog.MaxExpressionNameLength)
                        {
                            expressionName = expressionName.Substring(0,
                                CustomPresetCatalog.MaxExpressionNameLength);
                        }

                        if (expressionNames.Contains(expressionName))
                        {
                            continue;
                        }

                        expressionNames.Add(expressionName);
                        if (expressionNames.Count >= CustomPresetCatalog.MaxExpressionNames)
                        {
                            break;
                        }
                    }
                }

                var motionName = (preset.motionName ?? string.Empty).Trim();
                if (motionName.Length > CustomPresetCatalog.MaxMotionNameLength)
                {
                    motionName = motionName.Substring(0, CustomPresetCatalog.MaxMotionNameLength);
                }

                if (string.Equals(motionName, "IDLE", StringComparison.Ordinal))
                {
                    motionName = string.Empty;
                }

                var duration = preset.duration;
                if (float.IsNaN(duration) || float.IsInfinity(duration) || duration < 0f)
                {
                    duration = CustomPresetCatalog.DefaultDuration;
                }
                else if (duration > 0f && duration < CustomPresetCatalog.MinAutoDuration)
                {
                    duration = CustomPresetCatalog.MinAutoDuration;
                }
                else if (duration > CustomPresetCatalog.MaxDuration)
                {
                    duration = CustomPresetCatalog.MaxDuration;
                }

                var fade = preset.fade;
                if (float.IsNaN(fade) || float.IsInfinity(fade))
                {
                    fade = CustomPresetCatalog.DefaultFade;
                }
                else
                {
                    fade = Mathf.Clamp(fade, 0f, CustomPresetCatalog.MaxFade);
                }

                var parameters = new List<CustomPresetParam>();
                if (preset.@params != null)
                {
                    foreach (var raw in preset.@params)
                    {
                        if (raw == null)
                        {
                            continue;
                        }

                        var paramId = (raw.id ?? string.Empty).Trim();
                        if (!CustomPresetCatalog.IsAllowedParamId(paramId)
                            || float.IsNaN(raw.value) || float.IsInfinity(raw.value))
                        {
                            continue;
                        }

                        var existing = -1;
                        for (var i = 0; i < parameters.Count; i++)
                        {
                            if (parameters[i].id == paramId)
                            {
                                existing = i;
                                break;
                            }
                        }

                        if (existing >= 0)
                        {
                            parameters[existing].value = raw.value;
                        }
                        else if (parameters.Count < CustomPresetCatalog.AllowedParamIds.Length)
                        {
                            parameters.Add(new CustomPresetParam { id = paramId, value = raw.value });
                        }
                    }
                }

                preset.id = id;
                preset.name = name;
                preset.modelId = modelId;
                preset.expressionNames = expressionNames;
                preset.motionName = motionName;
                preset.duration = duration;
                preset.fade = fade;
                preset.@params = parameters;
                if (preset.createdAt < 0L)
                {
                    preset.createdAt = 0L;
                }

                presets.Add(preset);
            }

            return presets;
        }

        private static string SanitizePresetId(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return string.Empty;
            }

            var trimmed = id.Trim();
            if (trimmed.Length == 0 || trimmed.Length > 32)
            {
                return string.Empty;
            }

            foreach (var c in trimmed)
            {
                var valid = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')
                    || (c >= '0' && c <= '9') || c == '_' || c == '-';
                if (!valid)
                {
                    return string.Empty;
                }
            }

            return trimmed;
        }

        /// <summary>同 modelId 只留一条；两个槽位都是 auto 的条目不落盘。</summary>
        private static List<PokeExpressionSlot> ClampPokeSlots(List<PokeExpressionSlot> source)
        {
            var slots = new List<PokeExpressionSlot>();
            if (source == null)
            {
                return slots;
            }

            var seenModels = new List<string>();
            foreach (var slot in source)
            {
                if (slot == null)
                {
                    continue;
                }

                slot.modelId = SanitizeModelId(slot.modelId);
                slot.head = SanitizePokeExpression(slot.head);
                slot.body = SanitizePokeExpression(slot.body);
                if (seenModels.Contains(slot.modelId))
                {
                    continue;
                }

                seenModels.Add(slot.modelId);
                if (slot.head == PokeExpressionResolver.Auto && slot.body == PokeExpressionResolver.Auto)
                {
                    continue;
                }

                slots.Add(slot);
            }

            return slots;
        }

        private static string SanitizePokeExpression(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return PokeExpressionResolver.Auto;
            }

            var trimmed = value.Trim();
            if (trimmed == PokeExpressionResolver.Auto || trimmed == PokeExpressionResolver.None)
            {
                return trimmed;
            }

            return trimmed.Length > 64 ? PokeExpressionResolver.Auto : trimmed;
        }

        private static float ClampFloat(float value, float min, float max, float fallback)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                return fallback;
            }

            return Mathf.Clamp(value, min, max);
        }
    }
}
