using System;
using System.Collections.Generic;
using System.IO;
using Live2D.Cubism.Core;
using Live2D.Cubism.Framework.Expression;
using Live2D.Cubism.Framework.Json;
using UnityEngine;

namespace DeskPet.Import
{
    /// <summary>包内一个 exp3 表情。Name 是 chip/槽位/持久化共用的键（不含 .exp3 后缀）。</summary>
    public sealed class RuntimeExpressionSource
    {
        public string Name;
        public string SourcePath;
        public string RelativePath;
        public float FadeInTime;
        public float FadeOutTime;
        public CubismExp3Json Json;
    }

    /// <summary>扫描统计：数字直接进日志，真机按 count/skip/drop 核对。</summary>
    public sealed class ExpressionScanResult
    {
        public readonly List<RuntimeExpressionSource> Expressions = new List<RuntimeExpressionSource>();
        public readonly List<string> SkipReasons = new List<string>();
        public int SkippedFiles;
        public int DroppedExpressions;
        public int DroppedParameters;
        public int Truncated;
        /// <summary>model3 / scan / none。</summary>
        public string Source = "none";
    }

    /// <summary>
    /// 扫描作者包里的 exp3：优先 model3 的 Expressions 引用，否则递归扫目录。
    /// 作者包普遍不写 Expressions（大肥鱼/薇薇安都没有），目录扫描是主路径。
    /// </summary>
    public static class RuntimeExpressionScanner
    {
        public const int MaxExpressions = 64;

        private const string Extension = ".exp3.json";
        private const string Model3Source = "model3";
        private const string DirectorySource = "scan";
        private const string NoSource = "none";

        /// <summary>扫描入口；model3 可空（只扫目录）。</summary>
        public static ExpressionScanResult Scan(CubismModel3Json model3, string packageDir)
        {
            var result = new ExpressionScanResult();
            if (model3 != null && TryScanModel3(model3, result))
            {
                result.Source = Model3Source;
                return result;
            }

            ScanDirectory(packageDir, result);
            result.Source = result.Expressions.Count > 0 ? DirectorySource : NoSource;
            return result;
        }

        /// <summary>model3 声明了表情就按声明顺序用；读取失败或全失败返回 false，交给目录扫描。</summary>
        private static bool TryScanModel3(CubismModel3Json model3, ExpressionScanResult result)
        {
            var references = model3.FileReferences.Expressions;
            if (references == null || references.Length == 0)
            {
                return false;
            }

            CubismExp3Json[] jsons;
            try
            {
                jsons = model3.Expression3Jsons;
            }
            catch (Exception e)
            {
                result.SkipReasons.Add("model3 Expressions 读取失败：" + e.GetType().Name);
                return false;
            }

            if (jsons == null)
            {
                return false;
            }

            var seen = new Dictionary<string, int>();
            for (var i = 0; i < references.Length && i < jsons.Length; i++)
            {
                var json = jsons[i];
                var file = references[i].File;
                if (json == null)
                {
                    result.SkippedFiles++;
                    result.SkipReasons.Add("skip=" + (file ?? "?") + " reason=解析失败");
                    continue;
                }

                var name = references[i].Name;
                if (string.IsNullOrEmpty(name))
                {
                    name = StripExtension(Path.GetFileName(file ?? string.Empty));
                }

                Add(result, seen, name, file, file, json, json.FadeInTime, json.FadeOutTime);
            }

            return result.Expressions.Count > 0;
        }

        /// <summary>递归扫目录；相对路径 Ordinal 升序，保证每次启动顺序一致。</summary>
        public static void ScanDirectory(string packageDir, ExpressionScanResult result)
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
            var seen = new Dictionary<string, int>();
            foreach (var path in files)
            {
                if (result.Expressions.Count >= MaxExpressions)
                {
                    result.Truncated++;
                    continue;
                }

                var relative = MakeRelative(packageDir, path);
                string text;
                try
                {
                    text = File.ReadAllText(path);
                }
                catch (Exception e)
                {
                    result.SkippedFiles++;
                    result.SkipReasons.Add("skip=" + relative + " reason=读取失败(" + e.GetType().Name + ")");
                    continue;
                }

                CubismExp3Json json;
                try
                {
                    json = CubismExp3Json.LoadFrom(text);
                }
                catch (Exception e)
                {
                    result.SkippedFiles++;
                    result.SkipReasons.Add("skip=" + relative + " reason=JSON异常(" + e.GetType().Name + ")");
                    continue;
                }

                if (json == null || json.Parameters == null || json.Parameters.Length == 0)
                {
                    result.SkippedFiles++;
                    result.SkipReasons.Add("skip=" + relative + " reason=无Parameters");
                    continue;
                }

                var fadeIn = ResolveFade(text, "FadeInTime", json.FadeInTime);
                var fadeOut = ResolveFade(text, "FadeOutTime", json.FadeOutTime);
                Add(result, seen, StripExtension(Path.GetFileName(path)), path, relative, json, fadeIn, fadeOut);
            }
        }

        /// <summary>同名只留第一个，后续按父目录/序号消歧，避免两个 chip 指向同一名字。</summary>
        private static void Add(ExpressionScanResult result, Dictionary<string, int> seen,
            string name, string sourcePath, string relative, CubismExp3Json json,
            float fadeIn, float fadeOut)
        {
            if (string.IsNullOrEmpty(name))
            {
                name = "expression";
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
            result.Expressions.Add(new RuntimeExpressionSource
            {
                Name = unique,
                SourcePath = sourcePath,
                RelativePath = relative,
                FadeInTime = fadeIn,
                FadeOutTime = fadeOut,
                Json = json
            });
        }

        /// <summary>exp3 通常不写 FadeInTime；缺省按内置资产口径取 1 秒，避免硬切。</summary>
        private static float ResolveFade(string text, string key, float parsed)
        {
            if (text.IndexOf("\"" + key + "\"", StringComparison.Ordinal) >= 0)
            {
                return parsed;
            }

            return 1f;
        }

        /// <summary>
        /// 转成 SDK 资产并按模型参数过滤：全部参数缺失的表情丢弃，部分缺失只保留命中项。
        /// createdData 由调用方持有，销毁模型时统一 Destroy。
        /// </summary>
        public static CubismExpressionList BuildExpressionList(IReadOnlyList<RuntimeExpressionSource> sources,
            CubismModel model, List<CubismExpressionData> createdData, ExpressionScanResult stats)
        {
            if (sources == null || sources.Count == 0)
            {
                return null;
            }

            var datas = new List<CubismExpressionData>(sources.Count);
            foreach (var source in sources)
            {
                if (source == null || source.Json == null)
                {
                    continue;
                }

                var data = CubismExpressionData.CreateInstance(source.Json);
                var kept = new List<CubismExpressionData.SerializableExpressionParameter>(data.Parameters.Length);
                foreach (var parameter in data.Parameters)
                {
                    if (model != null && model.Parameters.FindById(parameter.Id) == null)
                    {
                        stats.DroppedParameters++;
                        continue;
                    }

                    kept.Add(parameter);
                }

                if (kept.Count == 0)
                {
                    stats.DroppedExpressions++;
                    stats.SkipReasons.Add("drop=" + source.Name + " missingAll=1");
                    DestroyAsset(data);
                    continue;
                }

                data.Parameters = kept.ToArray();
                data.FadeInTime = source.FadeInTime;
                data.FadeOutTime = source.FadeOutTime;
                data.name = source.Name;
                datas.Add(data);
                createdData.Add(data);
            }

            if (datas.Count == 0)
            {
                return null;
            }

            var list = ScriptableObject.CreateInstance<CubismExpressionList>();
            list.name = "RuntimeExpressionList";
            list.CubismExpressionObjects = datas.ToArray();
            return list;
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

        private static string ParentFolderName(string relative)
        {
            if (string.IsNullOrEmpty(relative))
            {
                return "exp";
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

        /// <summary>ScriptableObject 不走 Destroy 会随切换累积（与 mask RT 同类）。</summary>
        public static void DestroyAsset(UnityEngine.Object asset)
        {
            if (asset == null)
            {
                return;
            }

            if (Application.isPlaying)
            {
                UnityEngine.Object.Destroy(asset);
            }
            else
            {
                UnityEngine.Object.DestroyImmediate(asset);
            }
        }
    }
}
