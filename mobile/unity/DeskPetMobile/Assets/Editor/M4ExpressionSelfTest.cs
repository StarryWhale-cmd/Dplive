using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DeskPet;
using DeskPet.Import;
using Live2D.Cubism.Framework.Json;
using UnityEditor;
using UnityEngine;

namespace DeskPet.EditorTools
{
    /// <summary>
    /// M4-1：exp3 扫描器自检。不需要真实模型，只验证文件扫描/解析/去重/上限/model3 优先与回退。
    /// 参数过滤（缺参丢弃）依赖真实 CubismModel，在 M3HostSelfTest 的外部包路径里验。
    /// </summary>
    public static class M4ExpressionSelfTest
    {
        private const string Key7 = "key7";
        private const string Key3 = "key3";

        public static void Run()
        {
            var outDir = Path.Combine(Application.dataPath, "..", "Logs", "ci");
            Directory.CreateDirectory(outDir);
            var workDir = Path.Combine(outDir, "m4-expression-scan");
            if (Directory.Exists(workDir))
            {
                Directory.Delete(workDir, true);
            }

            Directory.CreateDirectory(workDir);

            var report = new ScanReport { startedAt = DateTime.UtcNow.ToString("o"), workDir = workDir };

            DirectoryCase(report, workDir);
            Model3Case(report, workDir);
            Model3MissingFallbackCase(report, workDir);
            CapCase(report, workDir);
            AliasCase(report);
            SlotCase(report, workDir);

            report.finishedAt = DateTime.UtcNow.ToString("o");
            report.passed = 0;
            report.failed = 0;
            foreach (var item in report.cases)
            {
                if (item.pass) report.passed++;
                else report.failed++;
            }

            var jsonPath = Path.Combine(outDir, "m4-expression-selftest.json");
            File.WriteAllText(jsonPath, JsonUtility.ToJson(report, true), new UTF8Encoding(false));
            Debug.Log("CI_M4EXPR_SELFTEST json=" + jsonPath
                + " total=" + report.cases.Count
                + " passed=" + report.passed
                + " failed=" + report.failed);

            if (report.failed > 0)
            {
                foreach (var item in report.cases)
                {
                    if (item.pass) continue;
                    Debug.LogError("CI_M4EXPR_FAIL " + item.name
                        + " expected=" + item.expected + " actual=" + item.actual);
                }

                Fail("扫描器自检失败 " + report.failed + "/" + report.cases.Count);
                return;
            }

            Debug.Log("CI_M4EXPR_RESULT ok=True");
        }

        /// <summary>目录来源：Ordinal 排序、同名去重、坏 JSON/空 Parameters 跳过、缺省淡入 1 秒。</summary>
        private static void DirectoryCase(ScanReport report, string workDir)
        {
            var dir = Path.Combine(workDir, "scan-dir");
            Directory.CreateDirectory(Path.Combine(dir, "Exp3"));
            WriteExp3(Path.Combine(dir, "脸红.exp3.json"), Key7, 1f, 1f, false);
            WriteExp3(Path.Combine(dir, "＞＜.exp3.json"), Key3, 0f, 1f, false);
            WriteExp3(Path.Combine(dir, "Exp3", "害羞.exp3.json"), Key7, 1f, 0.5f, true);
            WriteExp3(Path.Combine(dir, "Exp3", "脸红.exp3.json"), Key7, 1f, 1f, false);
            File.WriteAllText(Path.Combine(dir, "bad.exp3.json"), "{ not json ");
            File.WriteAllText(Path.Combine(dir, "noparams.exp3.json"),
                "{\"Type\":\"Live2D Expression\",\"Parameters\":[]}");

            var result = RuntimeExpressionScanner.Scan(null, dir);
            Check(report, "dir.source", "scan", result.Source);
            Check(report, "dir.count", "4", result.Expressions.Count.ToString());
            Check(report, "dir.skipped", "2", result.SkippedFiles.ToString());
            Check(report, "dir.names", "害羞|脸红|脸红 (root)|＞＜", JoinNames(result));

            var shy = Find(result, "害羞");
            Check(report, "dir.fadeExplicit", "0.5", shy != null ? shy.FadeInTime.ToString("0.0#") : "null");
            var kaomoji = Find(result, "＞＜");
            Check(report, "dir.fadeDefault", "1", kaomoji != null ? kaomoji.FadeInTime.ToString("0.#") : "null");
            Check(report, "dir.relativePath", "Exp3/害羞.exp3.json",
                shy != null ? shy.RelativePath : "null");
        }

        /// <summary>model3 声明了 Expressions：按声明顺序，名字优先取 Name。</summary>
        private static void Model3Case(ScanReport report, string workDir)
        {
            var dir = Path.Combine(workDir, "model3-dir");
            Directory.CreateDirectory(dir);
            WriteExp3(Path.Combine(dir, "a.exp3.json"), Key7, 1f, 1f, false);
            WriteExp3(Path.Combine(dir, "b.exp3.json"), Key3, 0f, 1f, false);
            var model3Path = Path.Combine(dir, "m.model3.json");
            File.WriteAllText(model3Path,
                "{\"Version\":3,\"FileReferences\":{\"Moc\":\"m.moc3\",\"Expressions\":["
                + "{\"Name\":\"开心\",\"File\":\"a.exp3.json\"},"
                + "{\"File\":\"b.exp3.json\"}]}}");

            var model3 = CubismModel3Json.LoadAtPath(model3Path, (type, path) => File.ReadAllText(path));
            var result = RuntimeExpressionScanner.Scan(model3, dir);
            Check(report, "model3.source", "model3", result.Source);
            Check(report, "model3.count", "2", result.Expressions.Count.ToString());
            Check(report, "model3.names", "开心|b", JoinNames(result));
        }

        /// <summary>model3 引用了不存在的文件：不崩，回退目录扫描。</summary>
        private static void Model3MissingFallbackCase(ScanReport report, string workDir)
        {
            var dir = Path.Combine(workDir, "model3-missing");
            Directory.CreateDirectory(dir);
            WriteExp3(Path.Combine(dir, "ok.exp3.json"), Key7, 1f, 1f, false);
            var model3Path = Path.Combine(dir, "m.model3.json");
            File.WriteAllText(model3Path,
                "{\"Version\":3,\"FileReferences\":{\"Moc\":\"m.moc3\",\"Expressions\":["
                + "{\"Name\":\"缺失\",\"File\":\"gone.exp3.json\"}]}}");

            CubismModel3Json model3;
            try
            {
                model3 = CubismModel3Json.LoadAtPath(model3Path, (type, path) => File.ReadAllText(path));
            }
            catch (Exception e)
            {
                Check(report, "model3Missing.load", "ok", e.GetType().Name);
                return;
            }

            var result = RuntimeExpressionScanner.Scan(model3, dir);
            Check(report, "model3Missing.source", "scan", result.Source);
            Check(report, "model3Missing.count", "1", result.Expressions.Count.ToString());
        }

        /// <summary>上限：超出 MaxExpressions 的部分只计数不加载。</summary>
        private static void CapCase(ScanReport report, string workDir)
        {
            var dir = Path.Combine(workDir, "cap-dir");
            Directory.CreateDirectory(dir);
            const int total = 70;
            for (var i = 0; i < total; i++)
            {
                WriteExp3(Path.Combine(dir, "e" + i.ToString("00") + ".exp3.json"), Key7, 1f, 1f, false);
            }

            var result = RuntimeExpressionScanner.Scan(null, dir);
            Check(report, "cap.limit", "64", RuntimeExpressionScanner.MaxExpressions.ToString());
            Check(report, "cap.count", "64", result.Expressions.Count.ToString());
            Check(report, "cap.truncated", (total - 64).ToString(), result.Truncated.ToString());
        }

        /// <summary>别名解析：精确优先、别名链顺序、全角/半角互认、不误命中。</summary>
        private static void AliasCase(ScanReport report)
        {
            bool aliased;
            var hit = ExpressionNames.Resolve("＞＜", new List<string> { "慌张", "害羞" }, out aliased);
            Check(report, "alias.head", "慌张", hit ?? "null");
            Check(report, "alias.headAliased", "True", aliased.ToString());

            hit = ExpressionNames.Resolve("脸红", new List<string> { "哭", "害羞" }, out aliased);
            Check(report, "alias.body", "害羞", hit ?? "null");
            Check(report, "alias.bodyAliased", "True", aliased.ToString());

            hit = ExpressionNames.Resolve("脸红", new List<string> { "脸红", "害羞" }, out aliased);
            Check(report, "alias.exactWins", "脸红", hit ?? "null");
            Check(report, "alias.exactNotAliased", "False", aliased.ToString());

            hit = ExpressionNames.Resolve("＞＜", new List<string> { "><" }, out aliased);
            Check(report, "alias.halfWidth", "><", hit ?? "null");
            Check(report, "alias.halfWidthNotAliased", "False", aliased.ToString());

            hit = ExpressionNames.Resolve("＞＜", new List<string> { "黑脸", "白眼", "哭" }, out aliased);
            Check(report, "alias.noFuzzyHit", "null", hit ?? "null");

            hit = ExpressionNames.Resolve("脸红", new List<string>(), out aliased);
            Check(report, "alias.emptyList", "null", hit ?? "null");
        }

        /// <summary>戳表情槽位：自动/不触发/指定/失效回退，以及按 modelId 持久化。</summary>
        private static void SlotCase(ScanReport report, string workDir)
        {
            var daFeiYu = new List<string> { "＞＜", "脸红", "黑脸" };
            var weiWeiAn = new List<string> { "害羞", "哭", "慌张", "白眼", "黑脸", "伞关闭" };
            var noExpression = new List<string> { "黑脸", "白眼" };

            var defaults = new PetSettings();
            Check(report, "slot.autoHeadExact", "＞＜",
                PokeExpressionResolver.ResolveForModel(defaults, string.Empty, false, daFeiYu) ?? "null");
            Check(report, "slot.autoBodyExact", "脸红",
                PokeExpressionResolver.ResolveForModel(defaults, string.Empty, true, daFeiYu) ?? "null");
            Check(report, "slot.autoHeadAlias", "慌张",
                PokeExpressionResolver.ResolveForModel(defaults, "import-wei", false, weiWeiAn) ?? "null");
            Check(report, "slot.autoBodyAlias", "害羞",
                PokeExpressionResolver.ResolveForModel(defaults, "import-wei", true, weiWeiAn) ?? "null");
            Check(report, "slot.autoNoCandidate", "null",
                PokeExpressionResolver.ResolveForModel(defaults, "import-x", false, noExpression) ?? "null");

            var none = new PetSettings();
            none.pokeExpressions.Add(new PokeExpressionSlot
            {
                modelId = string.Empty,
                head = PokeExpressionResolver.None,
                body = PokeExpressionResolver.None
            });
            Check(report, "slot.noneHead", "null",
                PokeExpressionResolver.ResolveForModel(none, string.Empty, false, daFeiYu) ?? "null");
            Check(report, "slot.noneBody", "null",
                PokeExpressionResolver.ResolveForModel(none, string.Empty, true, daFeiYu) ?? "null");

            var configured = new PetSettings();
            configured.pokeExpressions.Add(new PokeExpressionSlot
            {
                modelId = string.Empty,
                head = "黑脸",
                body = "害羞"
            });
            Check(report, "slot.explicitHead", "黑脸",
                PokeExpressionResolver.ResolveForModel(configured, string.Empty, false, daFeiYu) ?? "null");
            Check(report, "slot.explicitMissingFallback", "脸红",
                PokeExpressionResolver.ResolveForModel(configured, string.Empty, true, daFeiYu) ?? "null");

            var savePath = Path.Combine(workDir, "poke-slot.json");
            var saved = new PetSettings();
            saved.pokeExpressions.Add(new PokeExpressionSlot
            {
                modelId = "import-a",
                head = "慌张",
                body = "害羞"
            });
            saved.pokeExpressions.Add(new PokeExpressionSlot
            {
                modelId = string.Empty,
                head = "黑脸",
                body = PokeExpressionResolver.Auto
            });
            SettingsStore.SaveTo(saved, savePath);
            var loaded = SettingsStore.LoadFrom(savePath);
            var slotA = PokeExpressionResolver.FindSlot(loaded, "import-a");
            var slotBuiltIn = PokeExpressionResolver.FindSlot(loaded, string.Empty);
            Check(report, "slot.roundtripHead", "慌张", slotA != null ? slotA.head : "null");
            Check(report, "slot.roundtripBody", "害羞", slotA != null ? slotA.body : "null");
            Check(report, "slot.roundtripBuiltIn", "黑脸", slotBuiltIn != null ? slotBuiltIn.head : "null");
            Check(report, "slot.otherModelAbsent", "null",
                PokeExpressionResolver.FindSlot(loaded, "import-b") == null ? "null" : "found");

            var legacyPath = Path.Combine(workDir, "legacy-settings.json");
            File.WriteAllText(legacyPath, "{\"autoMode\":true}", new UTF8Encoding(false));
            var legacy = SettingsStore.LoadFrom(legacyPath);
            Check(report, "slot.legacyCount", "0", legacy.pokeExpressions.Count.ToString());
            Check(report, "slot.legacyAuto", "＞＜",
                PokeExpressionResolver.ResolveForModel(legacy, string.Empty, false, daFeiYu) ?? "null");

            var cleanPath = Path.Combine(workDir, "clean-settings.json");
            var clean = new PetSettings();
            clean.pokeExpressions.Add(new PokeExpressionSlot
            {
                modelId = "import-c",
                head = PokeExpressionResolver.Auto,
                body = PokeExpressionResolver.Auto
            });
            SettingsStore.SaveTo(clean, cleanPath);
            var cleanLoaded = SettingsStore.LoadFrom(cleanPath);
            Check(report, "slot.dropAllAuto", "0", cleanLoaded.pokeExpressions.Count.ToString());
        }

        private static void WriteExp3(string path, string parameterId, float value, float fade, bool explicitFade)
        {
            var text = "{\"Type\":\"Live2D Expression\""
                + (explicitFade ? ",\"FadeInTime\":" + fade.ToString("0.0#") + ",\"FadeOutTime\":0.5" : string.Empty)
                + ",\"Parameters\":[{\"Id\":\"" + parameterId + "\",\"Value\":" + value.ToString("0.0#")
                + ",\"Blend\":\"Add\"}]}";
            File.WriteAllText(path, text, new UTF8Encoding(false));
        }

        private static RuntimeExpressionSource Find(ExpressionScanResult result, string name)
        {
            foreach (var item in result.Expressions)
            {
                if (item.Name == name) return item;
            }

            return null;
        }

        private static string JoinNames(ExpressionScanResult result)
        {
            var builder = new StringBuilder();
            foreach (var item in result.Expressions)
            {
                if (builder.Length > 0) builder.Append('|');
                builder.Append(item.Name);
            }

            return builder.ToString();
        }

        private static void Check(ScanReport report, string name, string expected, string actual)
        {
            var pass = string.Equals(expected, actual, StringComparison.Ordinal);
            report.cases.Add(new ScanCase { name = name, expected = expected, actual = actual, pass = pass });
            Debug.Log("CI_M4EXPR_CASE " + name + " pass=" + pass
                + " expected=" + expected + " actual=" + actual);
        }

        private static void Fail(string message)
        {
            Debug.LogError("CI_M4EXPR_RESULT ok=False message=" + message);
            if (Application.isBatchMode) EditorApplication.Exit(2);
        }

        [Serializable]
        public sealed class ScanCase
        {
            public string name;
            public string expected;
            public string actual;
            public bool pass;
        }

        [Serializable]
        public sealed class ScanReport
        {
            public string startedAt;
            public string finishedAt;
            public string workDir;
            public int passed;
            public int failed;
            public List<ScanCase> cases = new List<ScanCase>();
        }
    }
}
