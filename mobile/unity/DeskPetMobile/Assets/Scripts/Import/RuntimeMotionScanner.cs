using System;
using System.Collections.Generic;
using System.IO;
using Live2D.Cubism.Framework.Json;
using UnityEngine;

namespace DeskPet.Import
{
    /// <summary>包内一个 motion3；合成 IDLE 行 Json=null、IsSyntheticIdle=true。</summary>
    public sealed class RuntimeMotionSource
    {
        public string Name;
        public string SourcePath;
        public string RelativePath;
        public CubismMotion3Json Json;
        public float Duration;
        public int Curves;
        public int MissingParameters;
        public bool IsIdle;
        public bool IsSyntheticIdle;
    }

    public sealed class MotionScanResult
    {
        public readonly List<RuntimeMotionSource> Motions = new List<RuntimeMotionSource>();
        public readonly List<string> SkipReasons = new List<string>();
        public int SkippedFiles;
        public int Truncated;
        public int MissingParameters;
        public int RealCount;
        public bool HasRealIdle;
        public bool SyntheticIdle;
        /// <summary>model3 / scan / none。</summary>
        public string Source = "none";

        public bool HasMotions
        {
            get { return RealCount > 0; }
        }
    }

    /// <summary>
    /// 扫描作者包里的 motion3：优先 model3 的 Motions 引用，否则递归扫目录。
    /// IDLE 固定第 0；无 IDLE 但有动作时在 0 位补合成 IDLE（无 clip，用于程序化待机）。
    /// </summary>
    public static class RuntimeMotionScanner
    {
        public const int MaxMotions = 64;

        private const string Extension = ".motion3.json";
        private const string Model3Source = "model3";
        private const string DirectorySource = "scan";
        private const string NoSource = "none";
        private const string SyntheticIdleName = "IDLE";

        public static bool IsIdleName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return false;
            }

            var trimmed = name.Trim();
            return trimmed.Equals("idle", StringComparison.OrdinalIgnoreCase)
                || trimmed == "待机"
                || trimmed == "アイドル";
        }

        /// <summary>扫描入口；model3 可空（只扫目录）。knownParameters 可空（跳过参数校验）。</summary>
        public static MotionScanResult Scan(CubismModel3Json model3, string packageDir,
            HashSet<string> knownParameters = null)
        {
            var result = new MotionScanResult();
            if (model3 != null && TryScanModel3(model3, packageDir, knownParameters, result))
            {
                result.Source = Model3Source;
                return result;
            }

            ScanDirectory(packageDir, knownParameters, result);
            result.Source = result.RealCount > 0 ? DirectorySource : NoSource;
            return result;
        }

        public static void ScanDirectory(string packageDir, HashSet<string> knownParameters,
            MotionScanResult result)
        {
            if (string.IsNullOrEmpty(packageDir) || !Directory.Exists(packageDir))
            {
                result.SkipReasons.Add("包目录不存在");
                return;
            }

            string[] files;
            try
            {
                files = Directory.GetFiles(packageDir, "*" + Extension, SearchOption.AllDirectories);
            }
            catch (Exception e)
            {
                result.SkipReasons.Add("遍历失败：" + e.GetType().Name);
                return;
            }

            Array.Sort(files, StringComparer.Ordinal);
            var entries = new List<PathEntry>(files.Length);
            foreach (var path in files)
            {
                entries.Add(new PathEntry
                {
                    Path = path,
                    RelativePath = MakeRelative(packageDir, path)
                });
            }

            AddSources(entries, packageDir, knownParameters, result);
            FinalizeOrder(result);
        }

        private static bool TryScanModel3(CubismModel3Json model3, string packageDir,
            HashSet<string> knownParameters, MotionScanResult result)
        {
            var references = model3.FileReferences.Motions;
            if (references.GroupNames == null || references.GroupNames.Length == 0
                || references.Motions == null)
            {
                return false;
            }

            var rootDir = string.IsNullOrEmpty(packageDir)
                ? null
                : Path.GetFullPath(packageDir).TrimEnd(
                    Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var baseDir = !string.IsNullOrEmpty(model3.AssetPath)
                ? Path.GetDirectoryName(Path.GetFullPath(model3.AssetPath))
                : rootDir;
            if (string.IsNullOrEmpty(baseDir))
            {
                baseDir = rootDir;
            }

            var entries = new List<PathEntry>();
            for (var groupIndex = 0; groupIndex < references.Motions.Length; groupIndex++)
            {
                var motions = references.Motions[groupIndex];
                if (motions == null)
                {
                    continue;
                }

                for (var i = 0; i < motions.Length; i++)
                {
                    var file = motions[i].File;
                    if (string.IsNullOrEmpty(file))
                    {
                        result.SkippedFiles++;
                        result.SkipReasons.Add("skip=" + (references.GroupNames != null
                            && groupIndex < references.GroupNames.Length
                            ? references.GroupNames[groupIndex] + "[" + i + "]" : "?")
                            + " reason=缺File");
                        continue;
                    }

                    var fullPath = Path.GetFullPath(Path.Combine(baseDir,
                        file.Replace('/', Path.DirectorySeparatorChar)));
                    if (rootDir != null && !IsInside(rootDir, fullPath))
                    {
                        result.SkippedFiles++;
                        result.SkipReasons.Add("skip=" + file + " reason=路径越界");
                        continue;
                    }

                    if (!File.Exists(fullPath))
                    {
                        result.SkippedFiles++;
                        result.SkipReasons.Add("skip=" + file + " reason=文件不存在");
                        continue;
                    }

                    entries.Add(new PathEntry
                    {
                        Path = fullPath,
                        RelativePath = rootDir != null ? MakeRelative(rootDir, fullPath)
                            : file.Replace('\\', '/')
                    });
                }
            }

            if (entries.Count == 0)
            {
                return false;
            }

            entries.Sort((a, b) => string.CompareOrdinal(a.RelativePath, b.RelativePath));
            AddSources(entries, rootDir ?? baseDir, knownParameters, result);
            FinalizeOrder(result);
            return result.RealCount > 0;
        }

        private static void AddSources(List<PathEntry> entries, string rootDir,
            HashSet<string> knownParameters, MotionScanResult result)
        {
            var seen = new Dictionary<string, int>();
            foreach (var entry in entries)
            {
                if (result.RealCount >= MaxMotions)
                {
                    result.Truncated++;
                    continue;
                }

                var relative = entry.RelativePath;
                string text;
                try
                {
                    text = File.ReadAllText(entry.Path);
                }
                catch (Exception e)
                {
                    result.SkippedFiles++;
                    result.SkipReasons.Add("skip=" + relative + " reason=读取失败(" + e.GetType().Name + ")");
                    continue;
                }

                CubismMotion3Json json;
                try
                {
                    json = CubismMotion3Json.LoadFrom(text);
                }
                catch (Exception e)
                {
                    result.SkippedFiles++;
                    result.SkipReasons.Add("skip=" + relative + " reason=JSON异常(" + e.GetType().Name + ")");
                    continue;
                }

                if (json == null || json.Curves == null || json.Curves.Length == 0)
                {
                    result.SkippedFiles++;
                    result.SkipReasons.Add("skip=" + relative + " reason=无Curves");
                    continue;
                }

                if (json.Version != 3)
                {
                    result.SkippedFiles++;
                    result.SkipReasons.Add("skip=" + relative + " reason=Version=" + json.Version);
                    continue;
                }

                if (json.Meta.Duration <= 0f)
                {
                    result.SkippedFiles++;
                    result.SkipReasons.Add("skip=" + relative + " reason=Duration<=0");
                    continue;
                }

                var missing = 0;
                var usable = 0;
                for (var i = 0; i < json.Curves.Length; i++)
                {
                    var curve = json.Curves[i];
                    if (curve.Target == "Parameter")
                    {
                        if (knownParameters != null && !string.IsNullOrEmpty(curve.Id)
                            && !knownParameters.Contains(curve.Id))
                        {
                            missing++;
                            continue;
                        }

                        if (string.IsNullOrEmpty(curve.Id))
                        {
                            missing++;
                            continue;
                        }

                        usable++;
                    }
                    else if (curve.Target == "PartOpacity" || curve.Target == "Model")
                    {
                        usable++;
                    }
                }

                if (usable == 0)
                {
                    result.SkippedFiles++;
                    result.MissingParameters += missing;
                    result.SkipReasons.Add("drop=" + relative + " missingAll=1");
                    continue;
                }

                var stem = StripExtension(Path.GetFileName(entry.Path));
                var unique = MakeUniqueName(seen, stem, relative);
                var source = new RuntimeMotionSource
                {
                    Name = unique,
                    SourcePath = entry.Path,
                    RelativePath = relative,
                    Json = json,
                    Duration = json.Meta.Duration,
                    Curves = json.Curves.Length,
                    MissingParameters = missing,
                    IsIdle = IsIdleName(stem),
                    IsSyntheticIdle = false
                };
                result.MissingParameters += missing;
                result.RealCount++;
                result.Motions.Add(source);
            }
        }

        private static void FinalizeOrder(MotionScanResult result)
        {
            if (result.RealCount == 0)
            {
                return;
            }

            result.Motions.Sort((a, b) => string.CompareOrdinal(a.RelativePath, b.RelativePath));
            var idleIndex = -1;
            for (var i = 0; i < result.Motions.Count; i++)
            {
                if (!result.Motions[i].IsIdle)
                {
                    continue;
                }

                idleIndex = i;
                break;
            }

            if (idleIndex >= 0)
            {
                result.HasRealIdle = true;
                if (idleIndex > 0)
                {
                    var idle = result.Motions[idleIndex];
                    result.Motions.RemoveAt(idleIndex);
                    result.Motions.Insert(0, idle);
                }
                return;
            }

            if (result.Motions.Count >= MaxMotions)
            {
                result.Motions.RemoveAt(result.Motions.Count - 1);
                result.RealCount--;
                result.Truncated++;
            }

            result.Motions.Insert(0, new RuntimeMotionSource
            {
                Name = SyntheticIdleName,
                SourcePath = string.Empty,
                RelativePath = string.Empty,
                Json = null,
                Duration = 0f,
                Curves = 0,
                IsIdle = true,
                IsSyntheticIdle = true
            });
            result.SyntheticIdle = true;
        }

        private static string MakeUniqueName(Dictionary<string, int> seen, string name, string relative)
        {
            if (string.IsNullOrEmpty(name))
            {
                name = "motion";
            }

            var unique = name;
            if (seen.ContainsKey(unique))
            {
                var parent = ParentFolderName(relative);
                unique = name + " (" + parent + ")";
                var suffix = 2;
                while (seen.ContainsKey(unique))
                {
                    unique = name + " (" + parent + "-" + suffix + ")";
                    suffix++;
                }
            }

            seen[unique] = seen.Count;
            return unique;
        }

        private static string StripExtension(string fileName)
        {
            return fileName.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)
                ? fileName.Substring(0, fileName.Length - Extension.Length)
                : fileName;
        }

        private static string MakeRelative(string packageDir, string path)
        {
            var root = Path.GetFullPath(packageDir).TrimEnd(
                Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var full = Path.GetFullPath(path);
            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                ? full.Substring(root.Length).Replace('\\', '/')
                : full.Replace('\\', '/');
        }

        private static bool IsInside(string rootDir, string path)
        {
            var root = rootDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            var full = Path.GetFullPath(path);
            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }

        private static string ParentFolderName(string relative)
        {
            if (string.IsNullOrEmpty(relative))
            {
                return "root";
            }

            var slash = relative.LastIndexOf('/');
            if (slash <= 0)
            {
                return "root";
            }

            var parent = relative.Substring(0, slash);
            var lastSlash = parent.LastIndexOf('/');
            var name = lastSlash >= 0 ? parent.Substring(lastSlash + 1) : parent;
            return string.IsNullOrEmpty(name) ? "root" : name;
        }

        private struct PathEntry
        {
            public string Path;
            public string RelativePath;
        }
    }
}
