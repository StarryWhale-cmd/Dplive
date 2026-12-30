using System;
using System.Collections.Generic;
using System.IO;
using DeskPet;

namespace DeskPet.Import
{
    /// <summary>models/ 下的一个皮套条目；invalid 条目保留以便列表展示和删除。</summary>
    public sealed class ModelLibraryEntry
    {
        public string Id;
        public string Directory;
        public string DisplayName;
        public PackageMeta Meta;
        public bool IsValid;
        public string InvalidReason;
        public bool IsBuiltIn;
    }

    /// <summary>
    /// M2-1 皮套库：只枚举 models/*/meta.json、维护 active、删除目录；不加载模型。
    /// 纯 C#，不依赖 UI；active 读写通过注入的 PetSettings/persist 完成。
    /// </summary>
    public sealed class ModelLibrary
    {
        private readonly string _modelsRoot;
        private readonly Func<PetSettings> _settingsProvider;
        private readonly Action _persist;
        private readonly List<ModelLibraryEntry> _entries = new List<ModelLibraryEntry>();

        public ModelLibrary(string modelsRoot, PetSettings settings = null, Action persist = null)
            : this(modelsRoot,
                settings != null ? (Func<PetSettings>)(() => settings) : (() => SettingsStore.Current),
                persist)
        {
        }

        public ModelLibrary(string modelsRoot, Func<PetSettings> settingsProvider, Action persist = null)
        {
            _modelsRoot = modelsRoot ?? throw new ArgumentNullException(nameof(modelsRoot));
            _settingsProvider = settingsProvider ?? (() => SettingsStore.Current);
            _persist = persist;
            BuiltIn = new ModelLibraryEntry
            {
                Id = string.Empty,
                Directory = string.Empty,
                DisplayName = "内置（当前）",
                IsValid = true,
                IsBuiltIn = true
            };
            Refresh();
        }

        private PetSettings CurrentSettings => _settingsProvider != null ? _settingsProvider() : null;

        public ModelLibraryEntry BuiltIn { get; private set; }
        public string ActiveId { get; private set; } = string.Empty;
        public IReadOnlyList<ModelLibraryEntry> Entries => _entries;
        public event Action Changed;

        public void Refresh()
        {
            _entries.Clear();
            _entries.AddRange(Scan(_modelsRoot));
            ValidateActive();
            Changed?.Invoke();
        }

        /// <summary>纯目录扫描，可在后台线程调用；不读写 settings、不触发持久化。</summary>
        public static List<ModelLibraryEntry> Scan(string modelsRoot)
        {
            var entries = new List<ModelLibraryEntry>();
            if (!Directory.Exists(modelsRoot))
            {
                return entries;
            }

            var directories = Directory.GetDirectories(modelsRoot);
            Array.Sort(directories, StringComparer.OrdinalIgnoreCase);
            foreach (var directory in directories)
            {
                var name = Path.GetFileName(directory);
                if (string.IsNullOrEmpty(name)
                    || name.StartsWith(".", StringComparison.Ordinal)
                    || name.StartsWith(".tmp-", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                entries.Add(ReadEntry(directory, name));
            }

            return entries;
        }

        /// <summary>主线程应用后台扫描结果：校验 active、持久化，并通知监听者。</summary>
        public void ApplyScanResult(IReadOnlyList<ModelLibraryEntry> scanned)
        {
            _entries.Clear();
            if (scanned != null)
            {
                for (var i = 0; i < scanned.Count; i++)
                {
                    if (scanned[i] != null) _entries.Add(scanned[i]);
                }
            }

            ValidateActive();
            Changed?.Invoke();
        }

        private void ValidateActive()
        {
            var settings = CurrentSettings;
            var requested = settings != null ? settings.activeModelId : string.Empty;
            var active = FindValid(requested);
            if (!string.IsNullOrEmpty(requested) && active == null)
            {
                if (settings != null)
                {
                    settings.activeModelId = string.Empty;
                }

                Persist();
            }

            ActiveId = active != null ? active.Id : string.Empty;
        }

        public ModelLibraryEntry Get(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return BuiltIn;
            }

            foreach (var entry in _entries)
            {
                if (entry.Id == id)
                {
                    return entry;
                }
            }

            return null;
        }

        public ModelLibraryEntry GetActive()
        {
            return Get(ActiveId) ?? BuiltIn;
        }

        public bool SetActive(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return SetActiveBuiltIn();
            }

            var entry = FindValid(id);
            if (entry == null)
            {
                return false;
            }

            var settings = CurrentSettings;
            if (settings != null)
            {
                settings.activeModelId = entry.Id;
            }

            ActiveId = entry.Id;
            Persist();
            Changed?.Invoke();
            return true;
        }

        public bool Delete(string id)
        {
            var entry = Get(id);
            if (entry == null || entry.IsBuiltIn)
            {
                return false;
            }

            try
            {
                Directory.Delete(entry.Directory, true);
            }
            catch (Exception)
            {
                return false;
            }

            if (ActiveId == id)
            {
                ActiveId = string.Empty;
                var settings = CurrentSettings;
                if (settings != null)
                {
                    settings.activeModelId = string.Empty;
                }
            }

            Persist();
            Refresh();
            return true;
        }

        private bool SetActiveBuiltIn()
        {
            ActiveId = string.Empty;
            var settings = CurrentSettings;
            if (settings != null)
            {
                settings.activeModelId = string.Empty;
            }

            Persist();
            Changed?.Invoke();
            return true;
        }

        private ModelLibraryEntry FindValid(string id)
        {
            var entry = Get(id);
            return entry != null && entry.IsValid ? entry : null;
        }

        private static ModelLibraryEntry ReadEntry(string directory, string name)
        {
            var entry = new ModelLibraryEntry
            {
                Id = name,
                Directory = directory,
                DisplayName = name
            };

            PackageMeta meta;
            string error;
            if (!ModelPackageMeta.TryRead(directory, out meta, out error))
            {
                entry.IsValid = false;
                entry.InvalidReason = error;
                return entry;
            }

            entry.Meta = meta;
            entry.DisplayName = string.IsNullOrEmpty(meta.displayName) ? name : meta.displayName;
            if (!string.IsNullOrEmpty(meta.id) && meta.id != name)
            {
                entry.IsValid = false;
                entry.InvalidReason = "meta.id 与目录不一致";
                return entry;
            }

            if (string.IsNullOrEmpty(meta.model3))
            {
                entry.IsValid = false;
                entry.InvalidReason = "meta 缺 model3";
                return entry;
            }

            var modelPath = Path.GetFullPath(Path.Combine(directory,
                meta.model3.Replace('/', Path.DirectorySeparatorChar)));
            var root = Path.GetFullPath(directory) + Path.DirectorySeparatorChar;
            if (!modelPath.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                entry.IsValid = false;
                entry.InvalidReason = "model3 路径越界";
                return entry;
            }

            if (!File.Exists(modelPath))
            {
                entry.IsValid = false;
                entry.InvalidReason = "缺 model3";
                return entry;
            }

            entry.IsValid = true;
            return entry;
        }

        private void Persist()
        {
            if (_persist != null)
            {
                _persist();
                return;
            }

            var settings = CurrentSettings;
            if (settings != null && ReferenceEquals(settings, SettingsStore.Current))
            {
                SettingsStore.Save();
            }
        }
    }
}
