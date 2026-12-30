using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace DeskPet
{
    public enum PetModeGuardKind
    {
        None = 0,
        Chat = 1,
        Story = 2,
        Multi = 3
    }

    [Serializable]
    public sealed class PetModeGuardPending
    {
        public bool active;
        public int kind;
        public bool autoMode = true;
        public bool idleActionsEnabled = true;
    }

    /// <summary>
    /// 聊天/剧情期间临时关闭 autoMode 与 idleActionsEnabled，退出恢复原值；
    /// 保存 pending 原值到设置旁路文件，进程被杀下次启动可恢复，且 Save 不把临时关闭写进用户设置。
    /// </summary>
    public static class PetModeGuard
    {
        private static bool _active;
        private static PetModeGuardKind _kind = PetModeGuardKind.None;
        private static bool _originalAutoMode = true;
        private static bool _originalIdleActionsEnabled = true;

        public static bool IsActive
        {
            get { return _active; }
        }

        public static PetModeGuardKind ActiveKind
        {
            get { return _kind; }
        }

        public static bool OriginalAutoMode
        {
            get { return _originalAutoMode; }
        }

        public static bool OriginalIdleActionsEnabled
        {
            get { return _originalIdleActionsEnabled; }
        }

        public static string PendingPath
        {
            get { return SettingsStore.FilePath + ".modeguard.json"; }
        }

        public static bool Enter(PetModeGuardKind kind)
        {
            if (kind == PetModeGuardKind.None)
            {
                return false;
            }

            if (_active)
            {
                if (_kind == kind)
                {
                    Debug.Log("CI_MODE_GUARD enter skip duplicate kind=" + KindName(kind));
                }
                else
                {
                    Debug.LogWarning("CI_MODE_GUARD enter rejected active=" + KindName(_kind)
                        + " want=" + KindName(kind));
                }

                return false;
            }

            var settings = SettingsStore.Current;
            _originalAutoMode = settings.autoMode;
            _originalIdleActionsEnabled = settings.idleActionsEnabled;
            settings.autoMode = false;
            settings.idleActionsEnabled = false;
            _active = true;
            _kind = kind;
            WritePending(kind, _originalAutoMode, _originalIdleActionsEnabled);
            Debug.Log("CI_MODE_GUARD enter kind=" + KindName(kind)
                + " auto=" + B(_originalAutoMode) + " idle=" + B(_originalIdleActionsEnabled));
            return true;
        }

        public static bool Exit(PetModeGuardKind kind)
        {
            if (!_active)
            {
                return false;
            }

            if (kind != PetModeGuardKind.None && _kind != kind)
            {
                Debug.Log("CI_MODE_GUARD exit skip active=" + KindName(_kind)
                    + " want=" + KindName(kind));
                return false;
            }

            var prevKind = _kind;
            var settings = SettingsStore.Current;
            settings.autoMode = _originalAutoMode;
            settings.idleActionsEnabled = _originalIdleActionsEnabled;
            _active = false;
            _kind = PetModeGuardKind.None;
            DeletePending();
            Debug.Log("CI_MODE_GUARD exit kind=" + KindName(prevKind)
                + " auto=" + B(_originalAutoMode) + " idle=" + B(_originalIdleActionsEnabled));
            return true;
        }

        /// <summary>进入聊天/剧情前结束仍在播放的待机预设并立即恢复参数，避免恢复后残留。</summary>
        public static void EndActiveIdlePreset(string reason)
        {
            var runner = UnityEngine.Object.FindObjectOfType<PetPresetRunner>();
            if (runner == null || !runner.IsIdleApplied)
            {
                return;
            }

            if (!runner.IsActive && !runner.IsEnding && !runner.IsCleaningUp)
            {
                return;
            }

            var id = runner.ActivePresetId;
            var ok = runner.EndImmediate(reason);
            Debug.Log("CI_MODE_GUARD idlePresetEnded id=" + id + " reason=" + reason + " ok=" + ok);
        }

        /// <summary>启动加载设置后恢复上次被杀时遗留的 pending 原值；返回是否发生过恢复。</summary>
        public static bool RecoverPendingAfterLoad(PetSettings settings)
        {
            if (settings == null)
            {
                return false;
            }

            var pending = TryLoadPending();
            if (pending == null || !pending.active)
            {
                DeletePending();
                return false;
            }

            settings.autoMode = pending.autoMode;
            settings.idleActionsEnabled = pending.idleActionsEnabled;
            _active = false;
            _kind = PetModeGuardKind.None;
            _originalAutoMode = pending.autoMode;
            _originalIdleActionsEnabled = pending.idleActionsEnabled;
            DeletePending();
            Debug.Log("CI_MODE_GUARD recover kind=" + KindName((PetModeGuardKind)pending.kind)
                + " auto=" + B(pending.autoMode) + " idle=" + B(pending.idleActionsEnabled));
            return true;
        }

        public static bool PendingFileExists
        {
            get
            {
                try
                {
                    return File.Exists(PendingPath);
                }
                catch (Exception)
                {
                    // 路径不可读按无 pending 处理
                    return false;
                }
            }
        }

        public static void ResetRuntimeStateForTest()
        {
            _active = false;
            _kind = PetModeGuardKind.None;
        }

        public static void ClearPendingForTest()
        {
            DeletePending();
        }

        private static string KindName(PetModeGuardKind kind)
        {
            switch (kind)
            {
                case PetModeGuardKind.Chat: return "chat";
                case PetModeGuardKind.Story: return "story";
                case PetModeGuardKind.Multi: return "multi";
                case PetModeGuardKind.None: return "none";
                default:
                    throw new ArgumentOutOfRangeException(nameof(kind));
            }
        }

        private static string B(bool value)
        {
            return value ? "1" : "0";
        }

        private static void WritePending(PetModeGuardKind kind, bool autoMode, bool idleActionsEnabled)
        {
            var path = PendingPath;
            var tmp = path + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var pending = new PetModeGuardPending
                {
                    active = true,
                    kind = (int)kind,
                    autoMode = autoMode,
                    idleActionsEnabled = idleActionsEnabled
                };
                var json = JsonUtility.ToJson(pending, true);
                using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                {
                    writer.Write(json);
                    writer.Flush();
                    stream.Flush(true);
                }

                if (!File.Exists(path))
                {
                    File.Move(tmp, path);
                    return;
                }

                try
                {
                    File.Replace(tmp, path, null, true);
                }
                catch (Exception)
                {
                    // 某些 Android 文件系统不支持 Replace：退回同目录改名
                    var old = path + ".old";
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(path, old);
                    try
                    {
                        File.Move(tmp, path);
                    }
                    catch (Exception)
                    {
                        if (!File.Exists(path) && File.Exists(old)) File.Move(old, path);
                        throw;
                    }

                    if (File.Exists(old)) File.Delete(old);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[PetModeGuard] 写 pending 失败：" + e.GetType().Name + ": " + e.Message);
                TryDelete(tmp);
            }
        }

        private static PetModeGuardPending TryLoadPending()
        {
            try
            {
                var path = PendingPath;
                if (!File.Exists(path))
                {
                    return null;
                }

                var json = File.ReadAllText(path, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(json))
                {
                    return null;
                }

                return JsonUtility.FromJson<PetModeGuardPending>(json);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[PetModeGuard] 读 pending 失败：" + e.Message);
                return null;
            }
        }

        private static void DeletePending()
        {
            TryDelete(PendingPath);
            TryDelete(PendingPath + ".tmp");
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[PetModeGuard] 清理 pending 失败：" + e.Message);
            }
        }
    }
}
