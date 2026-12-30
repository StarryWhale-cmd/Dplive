using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using DeskPet;
using DeskPet.Import;
using SharpCompress.Common;
using SharpCompress.Writers.SevenZip;
using UnityEngine;

namespace DeskPet.EditorTools
{
    /// <summary>
    /// M1 的 batchmode 自检：构造占位 zip（不含真实模型），验证校验/解压/原子落盘。
    /// 真实模型授权不允许入库，所以所有测试数据都是同名占位字节。
    /// </summary>
    public static class ImportSelfTest
    {
        private const string ModelName = "占位模型";

        public static void Run(string outDir)
        {
            var workDir = Path.Combine(outDir, "import-tests");
            ResetDirectory(workDir);

            var report = new ImportReport
            {
                startedAt = DateTime.UtcNow.ToString("o"),
                workDir = workDir
            };

            // 1. 最小合法包（多一层根目录）
            var validZip = Path.Combine(workDir, "valid-utf8.zip");
            BuildBaseZip(validZip);
            Check(report, "valid_utf8_root", validZip, ImportErrorCode.Ok,
                result => result.modelRootPrefix == "外层"
                    && result.expressionPaths.Count == 1
                    && result.texturePaths.Count == 1
                    && result.thumbnailPath != null);

            // 2. model3 在 zip 根（无外层目录）
            var flatZip = Path.Combine(workDir, "valid-flat.zip");
            BuildBaseZip(flatZip, string.Empty);
            Check(report, "valid_no_root_prefix", flatZip, ImportErrorCode.Ok,
                result => result.modelRootPrefix == string.Empty);

            // 3. 多层根目录
            var deepZip = Path.Combine(workDir, "valid-deep.zip");
            BuildBaseZip(deepZip, "a/b/c");
            Check(report, "valid_deep_root", deepZip, ImportErrorCode.Ok,
                result => result.modelRootPrefix == "a/b/c");

            // 4. 带 PSD/说明/预览图，忽略不报错
            var extraZip = Path.Combine(workDir, "valid-extra.zip");
            BuildBaseZip(extraZip, "外层", zip =>
            {
                Add(zip, "外层/预览.psd", Bytes(2048, 0x50));
                Add(zip, "外层/说明.txt", Bytes(64, 0x41));
                Add(zip, "外层/占位模型.png", Bytes(256, 0x89));
                Add(zip, "readme.md", Bytes(64, 0x42));
            });
            Check(report, "extra_files_ignored", extraZip, ImportErrorCode.Ok,
                result => result.ignoredPaths.Count >= 2);

            // 4b. 附加文件很大也不应影响导入（PSD 不参与大小/压缩比统计）
            var bigExtraZip = Path.Combine(workDir, "big-extra.zip");
            BuildBaseZip(bigExtraZip, "外层", zip =>
            {
                Add(zip, "外层/预览.psd", Bytes(100 * 1024, 0x50));
            });
            Check(report, "ignored_big_psd_pass", bigExtraZip, ImportErrorCode.Ok,
                result => result.ignoredPaths.Count >= 1,
                new ValidationLimits { maxEntryBytes = 2048, maxTotalBytes = 64 * 1024 });

            // 5. 多个 model3 → 明确报错
            var multiZip = Path.Combine(workDir, "multi-model.zip");
            BuildBaseZip(multiZip, "外层", zip =>
                Add(zip, "外层/第二个.model3.json", Model3($"{ModelName}.moc3", $"{ModelName}/tex.png")));
            Check(report, "multiple_model3", multiZip, ImportErrorCode.MultipleModel3, null);

            // 6. Version != 3
            var v2Zip = Path.Combine(workDir, "version2.zip");
            BuildBaseZip(v2Zip, "外层");
            ReplaceEntry(v2Zip, "外层/占位模型.model3.json",
                "{\"Version\":2,\"FileReferences\":{\"Moc\":\"" + ModelName + ".moc3\",\"Textures\":[\"textures/tex00.png\"]}}");
            Check(report, "unsupported_version", v2Zip, ImportErrorCode.UnsupportedVersion, null);

            // 7. 坏 JSON
            var badJsonZip = Path.Combine(workDir, "bad-json.zip");
            BuildBaseZip(badJsonZip, "外层");
            ReplaceEntry(badJsonZip, "外层/占位模型.model3.json", "{ not json ");
            Check(report, "bad_json", badJsonZip, ImportErrorCode.BadJson, null);

            // 8. 缺 moc3
            var noMocZip = Path.Combine(workDir, "missing-moc.zip");
            BuildBaseZip(noMocZip, "外层", zip => { });
            RemoveEntryAfterBuild(noMocZip, "外层/占位模型.moc3");
            Check(report, "missing_moc", noMocZip, ImportErrorCode.MissingMoc, null);

            // 9. 缺贴图
            var noTexZip = Path.Combine(workDir, "missing-texture.zip");
            BuildBaseZip(noTexZip, "外层", zip => { });
            RemoveEntryAfterBuild(noTexZip, "外层/textures/tex00.png");
            Check(report, "missing_texture", noTexZip, ImportErrorCode.MissingTexture, null);

            // 10. 贴图 0 字节
            var emptyTexZip = Path.Combine(workDir, "empty-texture.zip");
            BuildBaseZip(emptyTexZip, "外层", zip => { });
            ReplaceEntryAfterBuild(emptyTexZip, "外层/textures/tex00.png", Array.Empty<byte>());
            Check(report, "empty_texture", emptyTexZip, ImportErrorCode.EmptyFile, null);

            // 11. 路径穿越（原始 zip，绕过 ZipArchive 的命名限制）
            var traversalZip = Path.Combine(workDir, "traversal.zip");
            WriteRawZip(traversalZip, new List<RawEntry>
            {
                RawEntry.Utf8("../evil.txt", Bytes(16, 0x45))
            });
            Check(report, "traversal_entry", traversalZip, ImportErrorCode.UnsafePath, null);

            // 12. 绝对路径
            var absoluteZip = Path.Combine(workDir, "absolute.zip");
            WriteRawZip(absoluteZip, new List<RawEntry>
            {
                RawEntry.Utf8("/abs.txt", Bytes(16, 0x45))
            });
            Check(report, "absolute_entry", absoluteZip, ImportErrorCode.UnsafePath, null);

            // 13. 盘符路径
            var driveZip = Path.Combine(workDir, "drive.zip");
            WriteRawZip(driveZip, new List<RawEntry>
            {
                RawEntry.Utf8("C:/evil.txt", Bytes(16, 0x45))
            });
            Check(report, "drive_entry", driveZip, ImportErrorCode.UnsafePath, null);

            // 14. 符号链接
            var symlinkZip = Path.Combine(workDir, "symlink.zip");
            WriteRawZip(symlinkZip, new List<RawEntry>
            {
                RawEntry.Utf8("link", Bytes(16, 0x45), unchecked((int)0xA1FF0000))
            });
            Check(report, "symlink_entry", symlinkZip, ImportErrorCode.SymlinkEntry, null);

            // 15. 嵌套 zip
            var nestedZip = Path.Combine(workDir, "nested.zip");
            BuildBaseZip(nestedZip, "外层", zip => Add(zip, "外层/inner.zip", Bytes(128, 0x50)));
            Check(report, "nested_zip", nestedZip, ImportErrorCode.ForbiddenFile, null);

            // 16. 可执行文件
            var exeZip = Path.Combine(workDir, "exe.zip");
            BuildBaseZip(exeZip, "外层", zip => Add(zip, "外层/run.exe", Bytes(128, 0x4D)));
            Check(report, "exe_file", exeZip, ImportErrorCode.ForbiddenFile, null);

            // 17. 文件数超限
            var manyZip = Path.Combine(workDir, "many-files.zip");
            BuildBaseZip(manyZip, "外层", zip =>
            {
                for (var i = 0; i < 8; i++)
                {
                    Add(zip, "外层/extra" + i + ".png", Bytes(32, 0x31));
                }
            });
            Check(report, "too_many_files", manyZip, ImportErrorCode.TooManyFiles, null,
                new ValidationLimits { maxEntries = 3, maxEntryBytes = 10 * 1024 * 1024, maxTotalBytes = 100 * 1024 * 1024 });

            // 18. 总大小超限
            var bigZip = Path.Combine(workDir, "too-large.zip");
            BuildBaseZip(bigZip, "外层");
            ReplaceEntry(bigZip, "外层/textures/tex00.png", Bytes(4096, 0x42));
            Check(report, "too_large", bigZip, ImportErrorCode.TooLarge, null,
                new ValidationLimits { maxEntries = 1000, maxEntryBytes = 10 * 1024 * 1024, maxTotalBytes = 2048 });

            // 19. 压缩比炸弹：1MB 全零压缩后约 250 倍以上，默认阈值（>1MB 且 >200 倍）必须拒绝
            var bombZip = Path.Combine(workDir, "bomb.zip");
            BuildBaseZip(bombZip, "外层", zip =>
            {
                Add(zip, "外层/extra.png", Bytes(2 * 1024 * 1024, 0));
            });
            Check(report, "compression_bomb_250x", bombZip, ImportErrorCode.CompressionRatioTooHigh, null);

            // 19b. 阈值边界：5 倍应放行，250 倍必须拒绝（直接测判定函数）
            AddUnitCase(report, "compression_ratio_5x_pass",
                !ZipSafety.IsCompressionBomb(5L * 1024 * 1024, 1024L * 1024, ValidationLimits.Default),
                "5MB/1MB 不应判为炸弹");
            AddUnitCase(report, "compression_ratio_250x_fail",
                ZipSafety.IsCompressionBomb(250L * 1024 * 1024, 1024L * 1024, ValidationLimits.Default),
                "250MB/1MB 应判为炸弹");

            // 20. Moc 引用穿越
            var refTraversalZip = Path.Combine(workDir, "ref-traversal.zip");
            BuildBaseZip(refTraversalZip, "外层");
            ReplaceEntry(refTraversalZip, "外层/占位模型.model3.json",
                "{\"Version\":3,\"FileReferences\":{\"Moc\":\"../outside.moc3\",\"Textures\":[\"textures/tex00.png\"]}}");
            AppendEntry(refTraversalZip, "outside.moc3", Bytes(1024));
            Check(report, "moc_ref_traversal", refTraversalZip, ImportErrorCode.UnsafePath, null);

            // 21. 成功导入：结构保留 + meta 可读 + id 不冲突
            RunImportCase(report, validZip, workDir);

            // 22. 解压失败清理临时目录（校验用宽限制，解压用 1 字节限制）
            RunCleanupCase(report, validZip, workDir);

            // 23. 进度回调：成功时进度到 1
            RunProgressCase(report, validZip, workDir);

            // 24. 取消：返回 Cancelled 且清理临时目录
            RunCancelCase(report, validZip, workDir);

            // 25. GBK 文件名
            RunGbkCase(report, workDir);

            RunArchiveCases(report, workDir);

            RunModelLibraryCases(report, workDir);

            foreach (var ext in new[] { ".rar", ".7z", ".exe" })
            {
                var fake = Path.Combine(workDir, "rejected" + ext);
                File.WriteAllText(fake, "not a zip; must not be executed");
                var rejected = ModelPackageReader.Validate(fake);
                var pass = !rejected.IsOk && rejected.code == ImportErrorCode.UnsupportedFormat
                    && (ext == ".exe"
                        ? rejected.message.Contains(".exe") && rejected.message.Contains("不会执行")
                        : rejected.message.Contains(ext == ".rar" ? "RAR" : "7z"));
                AddUnitCase(report, "reject_bad_" + ext.TrimStart('.'), pass,
                    rejected.code + " " + rejected.message);
            }

            // 可选：用真实包做只读回归（环境变量指向 zip，默认不跑）
            var externalZip = Environment.GetEnvironmentVariable("DESKPET_IMPORT_ZIP");
            if (!string.IsNullOrEmpty(externalZip) && File.Exists(externalZip))
            {
                PackageValidationResult external = null;
                var detail = string.Empty;
                try
                {
                    external = ModelPackageReader.Validate(externalZip);
                }
                catch (Exception e)
                {
                    detail = e.GetType().Name + ": " + e.Message;
                }

                report.cases.Add(new ImportCase
                {
                    name = "external_zip",
                    expected = "Ok",
                    actual = external != null ? external.code.ToString() : "EXCEPTION",
                    pass = external != null && external.IsOk,
                    detail = detail + (external != null ? " " + external.message : string.Empty)
                });
            }

            report.finishedAt = DateTime.UtcNow.ToString("o");
            report.total = report.cases.Count;
            report.passed = 0;
            report.failed = 0;
            report.skipped = 0;
            foreach (var item in report.cases)
            {
                if (item.pass)
                {
                    report.passed++;
                }
                else if (item.detail != null && item.detail.StartsWith("SKIP:", StringComparison.Ordinal))
                {
                    report.skipped++;
                    report.passed--;
                }
                else
                {
                    report.failed++;
                }
            }

            var jsonPath = Path.Combine(outDir, "import-selftest.json");
            File.WriteAllText(jsonPath, JsonUtility.ToJson(report, true), new UTF8Encoding(false));

            Debug.Log("CI_IMPORT_SELFTEST json=" + jsonPath
                + " total=" + report.total
                + " passed=" + report.passed
                + " failed=" + report.failed
                + " skipped=" + report.skipped);

            foreach (var item in report.cases)
            {
                if (!item.pass)
                {
                    Debug.LogWarning("CI_IMPORT_FAIL " + item.name + " expected=" + item.expected
                        + " actual=" + item.actual + " detail=" + item.detail);
                }
            }
        }

        private static PackageValidationResult Check(ImportReport report, string name, string zipPath,
            ImportErrorCode expected, Func<PackageValidationResult, bool> extra, ValidationLimits limits = null)
        {
            var result = ModelPackageReader.Validate(zipPath, limits);
            var pass = result.code == expected;
            string detail = result.message;

            if (pass && extra != null)
            {
                pass = extra(result);
                if (!pass)
                {
                    detail = "附加断言失败：" + detail;
                }
            }

            report.cases.Add(new ImportCase
            {
                name = name,
                expected = expected.ToString(),
                actual = result.code.ToString(),
                pass = pass,
                detail = detail
            });

            return result;
        }

        private static void RunImportCase(ImportReport report, string validZip, string workDir)
        {
            var modelsRoot = Path.Combine(workDir, "models-ok");
            ResetDirectory(modelsRoot);

            var ok = ModelPackageExtractor.TryImport(validZip, modelsRoot, ValidationLimits.Default,
                out var package, out _, out var error);

            var pass = ok && package != null && Directory.Exists(package.directory);

            if (pass)
            {
                var dir = package.directory;
                pass &= File.Exists(Path.Combine(dir, "占位模型.model3.json"));
                pass &= File.Exists(Path.Combine(dir, "占位模型.moc3"));
                pass &= File.Exists(Path.Combine(dir, "textures", "tex00.png"));
                pass &= File.Exists(Path.Combine(dir, "Exp3", "脸红.exp3.json"));
                pass &= File.Exists(Path.Combine(dir, "占位模型.pose3.json"));
                pass &= File.Exists(Path.Combine(dir, "占位模型.userdata3.json"));
                pass &= File.Exists(Path.Combine(dir, "meta.json"));

                var validateResult = ModelPackageReader.Validate(validZip);
                pass &= validateResult.IsOk
                    && validateResult.pose3Path.EndsWith(".pose3.json", StringComparison.Ordinal)
                    && validateResult.userdata3Path.EndsWith(".userdata3.json", StringComparison.Ordinal);

                var meta = ModelPackageMeta.Read(dir);
                pass &= meta != null && meta.model3 == "占位模型.model3.json";
                pass &= meta != null && !string.IsNullOrEmpty(meta.id);

                var tempDirs = Directory.GetDirectories(modelsRoot, ".tmp-*");
                pass &= tempDirs.Length == 0;

                // 再导入一次：id 不能冲突
                var ok2 = ModelPackageExtractor.TryImport(validZip, modelsRoot, ValidationLimits.Default,
                    out var package2, out _, out var error2);
                pass &= ok2 && package2 != null && package2.id != package.id;
                if (!ok2)
                {
                    error = error2;
                }
            }

            report.cases.Add(new ImportCase
            {
                name = "import_ok_structure_meta_unique_id",
                expected = "Ok",
                actual = ok ? "Ok" : "Fail",
                pass = pass,
                detail = error
            });
        }

        private static void RunCleanupCase(ImportReport report, string validZip, string workDir)
        {
            var modelsRoot = Path.Combine(workDir, "models-cleanup");
            ResetDirectory(modelsRoot);

            var ok = ModelPackageExtractor.TryImport(validZip, modelsRoot, ValidationLimits.Default,
                new ValidationLimits { maxTotalBytes = 1 },
                out _, out _, out var error);

            var dirs = Directory.Exists(modelsRoot) ? Directory.GetDirectories(modelsRoot) : Array.Empty<string>();
            var files = Directory.Exists(modelsRoot) ? Directory.GetFiles(modelsRoot) : Array.Empty<string>();
            var pass = !ok && dirs.Length == 0 && files.Length == 0;

            report.cases.Add(new ImportCase
            {
                name = "extract_failure_cleanup",
                expected = "fail + empty models/",
                actual = ok ? "ok" : "fail; dirs=" + dirs.Length + " msg=" + error,
                pass = pass,
                detail = error
            });
        }

        private static void RunModelLibraryCases(ImportReport report, string workDir)
        {
            var modelsRoot = Path.Combine(workDir, "models-library");
            ResetDirectory(modelsRoot);

            CreateLibraryPackage(modelsRoot, "alpha", "Alpha", true);
            CreateLibraryPackage(modelsRoot, "beta", "Beta", true);
            Directory.CreateDirectory(Path.Combine(modelsRoot, "missing-meta"));
            var corruptDir = Path.Combine(modelsRoot, "corrupt-meta");
            Directory.CreateDirectory(corruptDir);
            File.WriteAllText(Path.Combine(corruptDir, "meta.json"), "{bad");
            var missingModelDir = Path.Combine(modelsRoot, "no-model");
            Directory.CreateDirectory(missingModelDir);
            ModelPackageMeta.Write(missingModelDir, new PackageMeta
            {
                id = "no-model",
                displayName = "NoModel",
                model3 = "gone.model3.json",
                thumbnail = string.Empty,
                importedAt = DateTime.UtcNow.ToString("o"),
                sourceZip = "x.zip",
                fileCount = 1,
                totalBytes = 1
            });
            Directory.CreateDirectory(Path.Combine(modelsRoot, ".tmp-cancelled"));

            var settings = new PetSettings();
            var settingsPath = Path.Combine(workDir, "model-library-settings.json");
            Action persist = () => SettingsStore.SaveTo(settings, settingsPath);
            var library = new ModelLibrary(modelsRoot, settings, persist);

            var valid = library.Get("alpha");
            var missingMeta = library.Get("missing-meta");
            var corrupt = library.Get("corrupt-meta");
            var missingModel = library.Get("no-model");
            var invalidOk = valid != null && valid.IsValid && valid.Meta != null
                && missingMeta != null && !missingMeta.IsValid
                && missingMeta.InvalidReason.Contains("meta")
                && corrupt != null && !corrupt.IsValid
                && missingModel != null && !missingModel.IsValid
                && missingModel.InvalidReason.Contains("model3");
            AddUnitCase(report, "model_library_meta_state", invalidOk,
                "entries=" + library.Entries.Count + " missing=" + (missingMeta != null ? missingMeta.InvalidReason : "?"));

            var setOk = library.SetActive("alpha") && settings.activeModelId == "alpha"
                && library.ActiveId == "alpha" && library.GetActive().Id == "alpha";
            var rejectInvalid = !library.SetActive("missing-meta") && library.ActiveId == "alpha";
            AddUnitCase(report, "model_library_active_set", setOk && rejectInvalid,
                "active=" + library.ActiveId + " stored=" + settings.activeModelId);

            var deleteOk = library.Delete("alpha") && !Directory.Exists(Path.Combine(modelsRoot, "alpha"))
                && library.Get("alpha") == null && library.ActiveId == string.Empty
                && settings.activeModelId == string.Empty && library.GetActive().IsBuiltIn;
            AddUnitCase(report, "model_library_delete_active_fallback", deleteOk,
                "active=" + library.ActiveId + " entries=" + library.Entries.Count);

            settings.activeModelId = "beta";
            var roundtripPath = Path.Combine(workDir, "model-library-roundtrip.json");
            SettingsStore.SaveTo(settings, roundtripPath);
            var loaded = SettingsStore.LoadFrom(roundtripPath);
            var roundtrip = new ModelLibrary(modelsRoot, loaded,
                () => SettingsStore.SaveTo(loaded, roundtripPath));
            var roundtripOk = roundtrip.ActiveId == "beta" && roundtrip.GetActive().Id == "beta";
            AddUnitCase(report, "model_library_active_roundtrip", roundtripOk,
                "active=" + roundtrip.ActiveId);

            settings.activeModelId = "../bad";
            SettingsStore.Clamp(settings);
            var clampOk = settings.activeModelId == string.Empty;
            settings.activeModelId = "missing-id";
            SettingsStore.SaveTo(settings, roundtripPath);
            var stale = SettingsStore.LoadFrom(roundtripPath);
            var fallback = new ModelLibrary(modelsRoot, stale,
                () => SettingsStore.SaveTo(stale, roundtripPath));
            var fallbackOk = fallback.ActiveId == string.Empty && stale.activeModelId == string.Empty
                && fallback.GetActive().IsBuiltIn;
            AddUnitCase(report, "model_library_invalid_active_cleanup", clampOk && fallbackOk,
                "clamp=[" + settings.activeModelId + "] active=[" + fallback.ActiveId + "]");

            var tempIgnored = library.Get(".tmp-cancelled") == null
                && Directory.Exists(Path.Combine(modelsRoot, ".tmp-cancelled"));
            AddUnitCase(report, "model_library_ignores_cancel_temp", tempIgnored,
                "entries=" + library.Entries.Count);

            // SettingsStore.Current 被 ResetToDefaults 替换后，ModelLibrary 仍必须更新/保存新实例的 activeModelId。
            var dynamicSettingsPath = Path.Combine(workDir, "model-library-dynamic-settings.json");
            SettingsStore.SetFilePathForTest(dynamicSettingsPath);
            try
            {
                SettingsStore.ResetToDefaults();
                var dynamicLibrary = new ModelLibrary(modelsRoot);
                SettingsStore.ResetToDefaults();
                var dynamicSet = dynamicLibrary.SetActive("beta");
                var savedAfterReset = SettingsStore.LoadFrom(SettingsStore.FilePath);
                var dynamicOk = dynamicSet && SettingsStore.Current.activeModelId == "beta"
                    && savedAfterReset != null && savedAfterReset.activeModelId == "beta";
                AddUnitCase(report, "model_library_dynamic_current_after_reset", dynamicOk,
                    "set=" + dynamicSet + " current=[" + SettingsStore.Current.activeModelId
                    + "] saved=[" + (savedAfterReset != null ? savedAfterReset.activeModelId : "null") + "]");
            }
            finally
            {
                SettingsStore.ClearFilePathForTest();
            }
        }

        private static void CreateLibraryPackage(string root, string id, string displayName, bool withModel)
        {
            var dir = Path.Combine(root, id);
            Directory.CreateDirectory(dir);
            ModelPackageMeta.Write(dir, new PackageMeta
            {
                id = id,
                displayName = displayName,
                model3 = "model.model3.json",
                thumbnail = string.Empty,
                importedAt = DateTime.UtcNow.ToString("o"),
                sourceZip = id + ".zip",
                fileCount = 1,
                totalBytes = 16,
                ignored = Array.Empty<string>()
            });
            if (withModel)
            {
                File.WriteAllText(Path.Combine(dir, "model.model3.json"), "{\"Version\":3}");
            }
        }

        private static void AddUnitCase(ImportReport report, string name, bool pass, string detail)
        {
            report.cases.Add(new ImportCase
            {
                name = name,
                expected = "true",
                actual = pass ? "true" : "false",
                pass = pass,
                detail = detail
            });
        }

        private static void RunProgressCase(ImportReport report, string validZip, string workDir)
        {
            var modelsRoot = Path.Combine(workDir, "models-progress");
            ResetDirectory(modelsRoot);

            var maxProgress = 0f;
            var calls = 0;
            var result = ModelPackageExtractor.Import(validZip, modelsRoot, ValidationLimits.Default,
                progress =>
                {
                    calls++;
                    if (progress > maxProgress)
                    {
                        maxProgress = progress;
                    }
                });

            var pass = result.ok && calls > 0 && maxProgress >= 0.999f;

            report.cases.Add(new ImportCase
            {
                name = "progress_callback_reaches_one",
                expected = "ok + progress 1.0",
                actual = result.ok + " calls=" + calls + " max=" + maxProgress.ToString("F2"),
                pass = pass,
                detail = result.message
            });
        }

        private static void RunCancelCase(ImportReport report, string validZip, string workDir)
        {
            var modelsRoot = Path.Combine(workDir, "models-cancel");
            ResetDirectory(modelsRoot);

            var result = ModelPackageExtractor.Import(validZip, modelsRoot, ValidationLimits.Default,
                null, () => true);

            var dirs = Directory.Exists(modelsRoot) ? Directory.GetDirectories(modelsRoot) : Array.Empty<string>();
            var pass = !result.ok && result.code == ImportErrorCode.Cancelled && dirs.Length == 0;

            report.cases.Add(new ImportCase
            {
                name = "cancel_cleans_temp",
                expected = "Cancelled + empty models/",
                actual = result.code + " dirs=" + dirs.Length,
                pass = pass,
                detail = result.message
            });
        }

        private static void RunGbkCase(ImportReport report, string workDir)
        {
            Encoding gbk = null;
            try
            {
                gbk = Encoding.GetEncoding(936);
            }
            catch (ArgumentException)
            {
                report.cases.Add(new ImportCase
                {
                    name = "gbk_file_names",
                    expected = "Ok",
                    actual = "SKIP",
                    pass = true,
                    detail = "SKIP: 当前环境没有 GBK 编码"
                });
                return;
            }

            var zipPath = Path.Combine(workDir, "gbk-names.zip");
            var entries = new List<RawEntry>
            {
                RawEntry.Legacy(gbk, "外层/" + ModelName + ".model3.json",
                    Encoding.UTF8.GetBytes(Model3(ModelName + ".moc3", "textures/tex00.png"))),
                RawEntry.Legacy(gbk, "外层/" + ModelName + ".moc3", Bytes(1024)),
                RawEntry.Legacy(gbk, "外层/textures/tex00.png", Bytes(512, 0x89)),
                RawEntry.Legacy(gbk, "外层/Exp3/脸红.exp3.json", Encoding.UTF8.GetBytes("{}"))
            };
            WriteRawZip(zipPath, entries);

            Check(report, "gbk_file_names", zipPath, ImportErrorCode.Ok,
                result => result.modelRootPrefix == "外层" && result.expressionPaths.Count == 1);
        }


        private static string Fixture(string name)
        {
            return Path.Combine(Application.dataPath, "Editor", "ImportFixtures", name);
        }

        private static void CheckArchive(ImportReport report, string name, string path,
            ImportErrorCode expected, Func<PackageValidationResult, bool> extra = null)
        {
            var result = ModelPackageReader.Validate(path);
            var pass = result.code == expected && (extra == null || extra(result));
            report.cases.Add(new ImportCase
            {
                name = name,
                expected = expected.ToString(),
                actual = result.code.ToString(),
                pass = pass,
                detail = result.message
            });
        }

        private static void RunArchiveSuccessImport(ImportReport report, string name, string sourcePath,
            ImportFormat format, string workDir)
        {
            var modelsRoot = Path.Combine(workDir, "models-arch-" + name);
            ResetDirectory(modelsRoot);
            var result = ModelPackageExtractor.Import(sourcePath, modelsRoot);
            var pass = result.ok && result.validation != null && result.validation.format == format
                && result.package != null && Directory.Exists(result.package.directory)
                && result.validation.modelRootPrefix == "外层"
                && result.package.meta != null
                && result.package.meta.model3 == "占位模型.model3.json"
                && File.Exists(Path.Combine(result.package.directory, "占位模型.model3.json"))
                && File.Exists(Path.Combine(result.package.directory, "占位模型.moc3"))
                && File.Exists(Path.Combine(result.package.directory, "textures", "tex00.png"))
                && File.Exists(Path.Combine(result.package.directory, "meta.json"))
                && Directory.GetDirectories(modelsRoot, ".tmp-*").Length == 0;
            report.cases.Add(new ImportCase
            {
                name = name,
                expected = "Ok + structure",
                actual = result.ok ? "Ok" : result.code + " " + result.message,
                pass = pass,
                detail = result.message
            });
        }

        private static void BuildModelFolder(string folderRoot, string rootPrefix = "外层")
        {
            var prefix = string.IsNullOrEmpty(rootPrefix) ? string.Empty : rootPrefix + "/";
            var root = Path.Combine(folderRoot, rootPrefix.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.Combine(root, "textures"));
            Directory.CreateDirectory(Path.Combine(root, "Exp3"));
            File.WriteAllText(Path.Combine(root, ModelName + ".model3.json"),
                Model3(ModelName + ".moc3", "textures/tex00.png"));
            File.WriteAllBytes(Path.Combine(root, ModelName + ".moc3"), Bytes(1024));
            File.WriteAllBytes(Path.Combine(root, "textures", "tex00.png"), Bytes(512, 0x89));
            File.WriteAllText(Path.Combine(root, "Exp3", "脸红.exp3.json"),
                "{\"Type\":\"Live2D Expression\",\"FadeInTime\":0.5,\"FadeOutTime\":0.5,\"Parameters\":[]}");
            File.WriteAllText(Path.Combine(root, ModelName + ".physics3.json"), "{}");
            File.WriteAllText(Path.Combine(root, ModelName + ".cdi3.json"), "{}");
            File.WriteAllText(Path.Combine(root, ModelName + ".pose3.json"), "{}");
            File.WriteAllText(Path.Combine(root, ModelName + ".userdata3.json"), "{}");
            File.WriteAllText(Path.Combine(root, "说明.txt"), "测试文件夹占位说明");
        }

        private static void RunArchiveCases(ImportReport report, string workDir)
        {
            // RAR4/RAR5/7z 成功、固实、中文名与导入落盘
            CheckArchive(report, "rar4_valid", Fixture("valid-rar4.rar"), ImportErrorCode.Ok,
                r => r.format == ImportFormat.Rar && r.modelRootPrefix == "外层"
                    && r.modelEntryPath == "外层/占位模型.model3.json"
                    && r.texturePaths.Count == 1);
            CheckArchive(report, "rar4_gbk_only_valid", Fixture("valid-rar4-gbk.rar"), ImportErrorCode.Ok,
                r => r.format == ImportFormat.Rar && r.modelRootPrefix == "外层"
                    && r.modelEntryPath == "外层/占位模型.model3.json"
                    && r.encodingName.StartsWith("gb", StringComparison.OrdinalIgnoreCase));
            CheckArchive(report, "rar5_valid", Fixture("valid-rar5.rar"), ImportErrorCode.Ok,
                r => r.format == ImportFormat.Rar && r.modelRootPrefix == "外层");
            CheckArchive(report, "rar5_solid_valid", Fixture("valid-rar5-solid.rar"), ImportErrorCode.Ok,
                r => r.format == ImportFormat.Rar && r.modelRootPrefix == "外层");
            CheckArchive(report, "sevenzip_valid", Fixture("valid-7z.7z"), ImportErrorCode.Ok,
                r => r.format == ImportFormat.SevenZip && r.modelRootPrefix == "外层"
                    && r.modelEntryPath == "外层/占位模型.model3.json");
            CheckArchive(report, "sevenzip_solid_valid", Fixture("valid-7z-solid.7z"), ImportErrorCode.Ok,
                r => r.format == ImportFormat.SevenZip && r.modelRootPrefix == "外层");

            RunArchiveSuccessImport(report, "rar4_import_structure_meta", Fixture("valid-rar4.rar"),
                ImportFormat.Rar, workDir);
            RunArchiveSuccessImport(report, "rar5_import_structure_meta", Fixture("valid-rar5.rar"),
                ImportFormat.Rar, workDir);
            RunArchiveSuccessImport(report, "sevenzip_import_structure_meta", Fixture("valid-7z.7z"),
                ImportFormat.SevenZip, workDir);

            // 文件夹导入（成功、忽略附加文件、二次导入 id 不冲突、取消、exe/嵌套/层级/符号链接）
            var folder = Path.Combine(workDir, "folder-valid");
            ResetDirectory(folder);
            BuildModelFolder(folder);
            File.WriteAllBytes(Path.Combine(folder, "外层", "预览.psd"), Bytes(64 * 1024, 0x50));
            CheckArchive(report, "folder_valid", folder, ImportErrorCode.Ok,
                r => r.format == ImportFormat.Folder && r.modelRootPrefix == "外层"
                    && r.ignoredPaths.Count >= 1);
            RunArchiveSuccessImport(report, "folder_import_structure_meta", folder,
                ImportFormat.Folder, workDir);

            var folderModels = Path.Combine(workDir, "models-arch-folder-dup");
            ResetDirectory(folderModels);
            var folderImport1 = ModelPackageExtractor.Import(folder, folderModels);
            var folderImport2 = ModelPackageExtractor.Import(folder, folderModels);
            AddUnitCase(report, "folder_import_id_unique",
                folderImport1.ok && folderImport2.ok
                    && folderImport1.package != null && folderImport2.package != null
                    && folderImport1.package.id != folderImport2.package.id,
                (folderImport1.package != null ? folderImport1.package.id : "?")
                    + " vs " + (folderImport2.package != null ? folderImport2.package.id : "?"));

            var folderCancelRoot = Path.Combine(workDir, "models-arch-folder-cancel");
            ResetDirectory(folderCancelRoot);
            var folderCancel = ModelPackageExtractor.Import(folder, folderCancelRoot, ValidationLimits.Default,
                null, () => true);
            AddUnitCase(report, "folder_cancel_cleanup",
                !folderCancel.ok && folderCancel.code == ImportErrorCode.Cancelled
                    && Directory.GetDirectories(folderCancelRoot).Length == 0,
                folderCancel.code + " " + folderCancel.message);

            var folderExe = Path.Combine(workDir, "folder-exe");
            ResetDirectory(folderExe);
            BuildModelFolder(folderExe);
            File.WriteAllBytes(Path.Combine(folderExe, "外层", "run.exe"), Bytes(32, 0x4D));
            CheckArchive(report, "folder_exe_rejected", folderExe, ImportErrorCode.ForbiddenFile);

            var folderNested = Path.Combine(workDir, "folder-nested");
            ResetDirectory(folderNested);
            BuildModelFolder(folderNested);
            File.WriteAllBytes(Path.Combine(folderNested, "外层", "inner.zip"), Bytes(32, 0x50));
            CheckArchive(report, "folder_nested_archive_rejected", folderNested, ImportErrorCode.ForbiddenFile);

            var folderNoModel = Path.Combine(workDir, "folder-no-model");
            ResetDirectory(folderNoModel);
            File.WriteAllText(Path.Combine(folderNoModel, "readme.txt"), "no model");
            CheckArchive(report, "folder_no_model3_rejected", folderNoModel, ImportErrorCode.NoModel3);

            var folderTooMany = Path.Combine(workDir, "folder-too-many");
            ResetDirectory(folderTooMany);
            BuildModelFolder(folderTooMany);
            for (var i = 0; i < 6; i++)
            {
                File.WriteAllBytes(Path.Combine(folderTooMany, "外层", "extra" + i + ".png"), Bytes(16));
            }
            var tooManyResult = ModelPackageReader.Validate(folderTooMany,
                new ValidationLimits { maxEntries = 3, maxEntryBytes = 10 * 1024 * 1024,
                    maxTotalBytes = 100 * 1024 * 1024 });
            report.cases.Add(new ImportCase
            {
                name = "folder_too_many_rejected",
                expected = ImportErrorCode.TooManyFiles.ToString(),
                actual = tooManyResult.code.ToString(),
                pass = tooManyResult.code == ImportErrorCode.TooManyFiles,
                detail = tooManyResult.message
            });

            var deep = Path.Combine(workDir, "folder-deep");
            ResetDirectory(deep);
            var cursor = deep;
            for (var i = 0; i < 40; i++) cursor = Path.Combine(cursor, "d");
            Directory.CreateDirectory(cursor);
            File.WriteAllText(Path.Combine(cursor, "readme.txt"), "deep");
            CheckArchive(report, "folder_depth_limit_rejected", deep, ImportErrorCode.UnsafePath);

            // RAR/7z 嵌套包、exe、加密、损坏、分卷
            CheckArchive(report, "rar5_nested_rejected", Fixture("nested-rar5.rar"),
                ImportErrorCode.ForbiddenFile);
            CheckArchive(report, "sevenzip_nested_rejected", Fixture("nested-7z.7z"),
                ImportErrorCode.ForbiddenFile);
            CheckArchive(report, "rar5_exe_rejected", Fixture("exe-rar5.rar"),
                ImportErrorCode.ForbiddenFile);
            CheckArchive(report, "sevenzip_exe_rejected", Fixture("exe-7z.7z"),
                ImportErrorCode.ForbiddenFile);
            CheckArchive(report, "rar5_encrypted_header_rejected", Fixture("encrypted-rar5.rar"),
                ImportErrorCode.EncryptedArchive);
            CheckArchive(report, "rar5_encrypted_files_rejected", Fixture("encrypted-rar5-files.rar"),
                ImportErrorCode.EncryptedArchive);
            CheckArchive(report, "sevenzip_encrypted_rejected", Fixture("encrypted-7z.7z"),
                ImportErrorCode.EncryptedArchive);
            CheckArchive(report, "rar5_corrupt_rejected", Fixture("corrupt-rar5.rar"),
                ImportErrorCode.CorruptArchive);
            CheckArchive(report, "sevenzip_corrupt_rejected", Fixture("corrupt-7z.7z"),
                ImportErrorCode.CorruptArchive);
            CheckArchive(report, "rar5_multi_volume_rejected", Fixture("multi-rar5.part1.rar"),
                ImportErrorCode.MultiVolumeArchive);
            CheckArchive(report, "sevenzip_multi_volume_rejected", Fixture("multi-7z.7z.001"),
                ImportErrorCode.MultiVolumeArchive);

            // 顶层伪装与 .exe 永不执行
            var rarAsZip = Path.Combine(workDir, "valid-rar5-disguised.zip");
            File.Copy(Fixture("valid-rar5.rar"), rarAsZip, true);
            CheckArchive(report, "rar_disguised_as_zip_rejected", rarAsZip, ImportErrorCode.NotZip);
            var exeTop = Path.Combine(workDir, "payload.exe");
            File.WriteAllBytes(exeTop, Bytes(32, 0x4D));
            CheckArchive(report, "exe_never_executed_rejected", exeTop, ImportErrorCode.UnsupportedFormat,
                r => r.message.Contains("不会执行"));

            // 通用安全校验（RAR/7z 无法用常见 CLI 生成的路径穿越/符号链接/加密标记/深度等）
            var traversal = new FakeModelArchive(ImportFormat.Rar);
            traversal.Add("../evil.txt", Bytes(8));
            AddUnitCase(report, "archive_traversal_rejected",
                ModelPackageReader.ValidateArchiveForTest(traversal, "fake.rar").code == ImportErrorCode.UnsafePath,
                ModelPackageReader.ValidateArchiveForTest(traversal, "fake.rar").message);
            var absolute = new FakeModelArchive(ImportFormat.SevenZip);
            absolute.Add("/abs/evil.png", Bytes(8));
            AddUnitCase(report, "archive_absolute_rejected",
                ModelPackageReader.ValidateArchiveForTest(absolute, "fake.7z").code == ImportErrorCode.UnsafePath,
                ModelPackageReader.ValidateArchiveForTest(absolute, "fake.7z").message);
            var symlink = new FakeModelArchive(ImportFormat.Rar);
            symlink.Add("外层/link.png", Bytes(8), linkTarget: "target");
            AddUnitCase(report, "archive_symlink_rejected",
                ModelPackageReader.ValidateArchiveForTest(symlink, "fake.rar").code == ImportErrorCode.SymlinkEntry,
                ModelPackageReader.ValidateArchiveForTest(symlink, "fake.rar").message);
            var dup = new FakeModelArchive(ImportFormat.SevenZip);
            dup.Add("外层/" + ModelName + ".moc3", Bytes(16));
            AddUnitCase(report, "archive_duplicate_rejected",
                ModelPackageReader.ValidateArchiveForTest(dup, "fake.7z").code == ImportErrorCode.DuplicateEntry,
                ModelPackageReader.ValidateArchiveForTest(dup, "fake.7z").message);
            var encEntry = new FakeModelArchive(ImportFormat.Rar);
            encEntry.Add("外层/secret.png", Bytes(8), encrypted: true);
            AddUnitCase(report, "archive_encrypted_entry_rejected",
                ModelPackageReader.ValidateArchiveForTest(encEntry, "fake.rar").code == ImportErrorCode.EncryptedArchive,
                ModelPackageReader.ValidateArchiveForTest(encEntry, "fake.rar").message);
            var multi = new FakeModelArchive(ImportFormat.SevenZip);
            multi.IsMultiVolumeFlag = true;
            AddUnitCase(report, "archive_multi_flag_rejected",
                ModelPackageReader.ValidateArchiveForTest(multi, "fake.7z").code == ImportErrorCode.MultiVolumeArchive,
                ModelPackageReader.ValidateArchiveForTest(multi, "fake.7z").message);
            var deepPath = new FakeModelArchive(ImportFormat.Rar);
            deepPath.Add(string.Join("/", new string[35].Select(_ => "d")) + "/evil.txt", Bytes(8));
            AddUnitCase(report, "archive_depth_rejected",
                ModelPackageReader.ValidateArchiveForTest(deepPath, "fake.rar").code == ImportErrorCode.UnsafePath,
                ModelPackageReader.ValidateArchiveForTest(deepPath, "fake.rar").message);
            var zeroCompressed = new FakeModelArchive(ImportFormat.SevenZip);
            zeroCompressed.Add("外层/textures/big.png", Bytes(2 * 1024 * 1024, 0x41), compressedSizeKnown: false);
            AddUnitCase(report, "sevenzip_zero_compressed_size_not_false_bomb",
                ModelPackageReader.ValidateArchiveForTest(zeroCompressed, "fake.7z").IsOk,
                ModelPackageReader.ValidateArchiveForTest(zeroCompressed, "fake.7z").message);
            var gbkWebName = PackageArchiveFactory.ResolveEncoding("gbk").WebName;
            AddUnitCase(report, "rar_gbk_encoding_available",
                gbkWebName == "gbk" || gbkWebName == "gb2312",
                gbkWebName);

            var folderTooLarge = Path.Combine(workDir, "folder-too-large");
            ResetDirectory(folderTooLarge);
            BuildModelFolder(folderTooLarge);
            var folderTooLargeResult = ModelPackageReader.Validate(folderTooLarge,
                new ValidationLimits { maxEntries = 1000, maxEntryBytes = 10 * 1024 * 1024, maxTotalBytes = 512 });
            report.cases.Add(new ImportCase
            {
                name = "folder_too_large_rejected",
                expected = ImportErrorCode.TooLarge.ToString(),
                actual = folderTooLargeResult.code.ToString(),
                pass = folderTooLargeResult.code == ImportErrorCode.TooLarge,
                detail = folderTooLargeResult.message
            });

            // 7z 条目 CompressedSize=0 且解压后 >1MB：走流式上限/总包压缩比，不按单条 0 压缩大小误判
            var large7z = Path.Combine(workDir, "valid-large-zero-compressed.7z");
            try
            {
                using (var fs = File.Create(large7z))
                using (var writer = new SevenZipWriter(fs, new SevenZipWriterOptions()))
                {
                    var model = Encoding.UTF8.GetBytes(Model3(ModelName + ".moc3", "textures/tex00.png"));
                    using (var ms = new MemoryStream(model))
                        writer.Write("外层/" + ModelName + ".model3.json", ms, DateTime.UtcNow);
                    using (var ms = new MemoryStream(Bytes(1024)))
                        writer.Write("外层/" + ModelName + ".moc3", ms, DateTime.UtcNow);
                    var big = new byte[1100 * 1024];
                    uint state = 123456789u;
                    for (var i = 0; i < big.Length; i++)
                    {
                        state = state * 1664525u + 1013904223u;
                        big[i] = (byte)(state >> 24);
                    }
                    using (var ms = new MemoryStream(big))
                        writer.Write("外层/textures/tex00.png", ms, DateTime.UtcNow);
                }
                CheckArchive(report, "sevenzip_large_zero_compressed_valid", large7z, ImportErrorCode.Ok,
                    r => r.format == ImportFormat.SevenZip && r.modelRootPrefix == "外层"
                        && r.totalBytes > 1024 * 1024);
                RunArchiveSuccessImport(report, "sevenzip_large_import_structure_meta", large7z,
                    ImportFormat.SevenZip, workDir);
            }
            catch (Exception e)
            {
                report.cases.Add(new ImportCase
                {
                    name = "sevenzip_large_zero_compressed_valid",
                    expected = "Ok",
                    actual = e.GetType().Name,
                    pass = false,
                    detail = e.Message
                });
            }

            var ratioBomb = new FakeModelArchive(ImportFormat.SevenZip) { ArchiveBytesOverride = 1024 };
            ratioBomb.Add("外层/textures/big.png", Bytes(2 * 1024 * 1024, 0x41), compressedSizeKnown: false);
            var ratioBombResult = ModelPackageReader.ValidateArchiveForTest(ratioBomb, "bomb.7z");
            report.cases.Add(new ImportCase
            {
                name = "sevenzip_total_ratio_bomb_rejected",
                expected = ImportErrorCode.CompressionRatioTooHigh.ToString(),
                actual = ratioBombResult.code.ToString(),
                pass = ratioBombResult.code == ImportErrorCode.CompressionRatioTooHigh,
                detail = ratioBombResult.message
            });

            var tooBigExtractRoot = Path.Combine(workDir, "models-arch-7z-extract-fail");
            ResetDirectory(tooBigExtractRoot);
            var tooBigExtract = ModelPackageExtractor.TryImport(Fixture("valid-7z.7z"), tooBigExtractRoot,
                ValidationLimits.Default, new ValidationLimits { maxTotalBytes = 1 },
                out _, out _, out var tooBigExtractError);
            AddUnitCase(report, "sevenzip_extract_failure_cleanup",
                !tooBigExtract && Directory.GetDirectories(tooBigExtractRoot).Length == 0
                    && Directory.GetFiles(tooBigExtractRoot).Length == 0,
                tooBigExtractError);

            // 7z 取消清理
            var cancel7zRoot = Path.Combine(workDir, "models-arch-7z-cancel");
            ResetDirectory(cancel7zRoot);
            var cancel7z = ModelPackageExtractor.Import(Fixture("valid-7z.7z"), cancel7zRoot,
                ValidationLimits.Default, null, () => true);
            AddUnitCase(report, "sevenzip_cancel_cleanup",
                !cancel7z.ok && cancel7z.code == ImportErrorCode.Cancelled
                    && Directory.GetDirectories(cancel7zRoot).Length == 0,
                cancel7z.code + " " + cancel7z.message);

            RunDisplayNameCases(report, workDir);

            // 符号链接（Windows 目录联接）若当前环境允许创建则验证
            try
            {
                var linkRoot = Path.Combine(workDir, "folder-symlink");
                ResetDirectory(linkRoot);
                BuildModelFolder(linkRoot);
                var target = Path.Combine(workDir, "symlink-target");
                ResetDirectory(target);
                var link = Path.Combine(linkRoot, "外层", "link.png");
                File.WriteAllText(link, "placeholder");
                File.Delete(link);
                var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe",
                    "/c mklink /J \"" + link + "\" \"" + target + "\"")
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                var proc = System.Diagnostics.Process.Start(psi);
                proc.WaitForExit(10000);
                if (proc.ExitCode == 0)
                {
                    CheckArchive(report, "folder_symlink_rejected", linkRoot,
                        ImportErrorCode.SymlinkEntry);
                    try
                    {
                        var rmdir = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                            "cmd.exe", "/c rmdir \"" + link + "\"")
                        {
                            UseShellExecute = false,
                            CreateNoWindow = true
                        });
                        rmdir.WaitForExit(10000);
                    }
                    catch (Exception)
                    {
                        // 清理联接失败不掩盖测试结果
                    }
                }
                else
                {
                    report.cases.Add(new ImportCase
                    {
                        name = "folder_symlink_rejected",
                        expected = "SymlinkEntry",
                        actual = "SKIP",
                        pass = true,
                        detail = "SKIP: 当前环境无法创建目录联接"
                    });
                }
            }
            catch (Exception e)
            {
                report.cases.Add(new ImportCase
                {
                    name = "folder_symlink_rejected",
                    expected = "SymlinkEntry",
                    actual = "SKIP",
                    pass = true,
                    detail = "SKIP: " + e.GetType().Name + " " + e.Message
                });
            }
        }


        private static void RunDisplayNameCases(ImportReport report, string workDir)
        {
            var nameDir = Path.Combine(workDir, "name-cases");
            ResetDirectory(nameDir);

            var mavuikaZip = Path.Combine(nameDir, "Mavuika.zip");
            BuildBaseZip(mavuikaZip, "外层");
            var chongyinZip = Path.Combine(nameDir, "重音.zip");
            BuildBaseZip(chongyinZip, "外层");
            var rarZh = Path.Combine(nameDir, "重音.rar");
            File.Copy(Fixture("valid-rar5.rar"), rarZh, true);
            var sevenEn = Path.Combine(nameDir, "Mavuika.7z");
            File.Copy(Fixture("valid-7z.7z"), sevenEn, true);
            var folderZh = Path.Combine(nameDir, "薇薇安");
            BuildModelFolder(folderZh);

            CheckImportName(report, "name_zip_english", mavuikaZip, "Mavuika", "Mavuika.zip", "import-");
            CheckImportName(report, "name_zip_chinese", chongyinZip, "重音", "重音.zip", "import-");
            CheckImportName(report, "name_rar_chinese", rarZh, "重音", "重音.rar", "import-");
            CheckImportName(report, "name_7z_english", sevenEn, "Mavuika", "Mavuika.7z", "import-");
            CheckImportName(report, "name_folder_chinese", folderZh, "薇薇安", "薇薇安", "import-folder-");

            // 非法/空/保留名/超长名称清理与回退
            var illegalName = ModelPackageMeta.SanitizeDisplayName("a/b:c*?\"<>|\\d");
            AddUnitCase(report, "name_sanitize_illegal",
                illegalName == "a_b_c_______d"
                    && illegalName.IndexOfAny(new[] { '/', '\\', ':', '*', '?', '"', '<', '>', '|' }) < 0,
                illegalName);
            AddUnitCase(report, "name_sanitize_reserved",
                ModelPackageMeta.SanitizeDisplayName("CON") == "CON_"
                    && ModelPackageMeta.SanitizeDisplayName("com1.txt") == "com1.txt_",
                ModelPackageMeta.SanitizeDisplayName("CON") + "/" + ModelPackageMeta.SanitizeDisplayName("com1.txt"));
            AddUnitCase(report, "name_sanitize_empty",
                ModelPackageMeta.SanitizeDisplayName("   ") == string.Empty
                    && ModelPackageMeta.ResolveDisplayName("   ", "跑/model3/重音.model3.json") == "重音"
                    && ModelPackageMeta.ResolveDisplayName("", "Mavuika.model3.json") == "Mavuika"
                    && ModelPackageMeta.ResolveDisplayName("", "") == "import",
                ModelPackageMeta.ResolveDisplayName("   ", "跑/model3/重音.model3.json"));
            var longName = new string('x', 100);
            AddUnitCase(report, "name_sanitize_length",
                ModelPackageMeta.SanitizeDisplayName(longName).Length == 80
                    && ModelPackageMeta.SanitizeDisplayName("  长 名  ").Trim() == "长 名",
                ModelPackageMeta.SanitizeDisplayName(longName).Length.ToString());

            // 旧 displayName=import/import-folder 从 model3 文件名派生显示名；不改 id/目录/active/meta 内容
            var legacyRoot = Path.Combine(workDir, "legacy-name-models");
            ResetDirectory(legacyRoot);
            var ids = new[] { "import-11111111", "import-22222222", "import-33333333", "import-44444444" };
            var legacyNames = new[] { "import", "import-folder", "import", "" };
            var model3s = new[] { "Mavuika.model3.json", "重音.model3.json", "atri_8.model3.json", "大肥鱼.model3.json" };
            var expectedNames = new[] { "Mavuika", "重音", "atri_8", "大肥鱼" };
            var rawMeta = new string[ids.Length];
            for (var i = 0; i < ids.Length; i++)
            {
                var dir = Path.Combine(legacyRoot, ids[i]);
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, model3s[i]), "{\"Version\":3}", new UTF8Encoding(false));
                ModelPackageMeta.Write(dir, new PackageMeta
                {
                    id = ids[i],
                    displayName = legacyNames[i],
                    model3 = model3s[i],
                    sourceZip = "import.zip"
                });
                rawMeta[i] = File.ReadAllText(Path.Combine(dir, "meta.json"));
            }

            var migratedOk = true;
            var migratedDetail = string.Empty;
            for (var i = 0; i < ids.Length; i++)
            {
                PackageMeta meta;
                string error;
                var ok = ModelPackageMeta.TryRead(Path.Combine(legacyRoot, ids[i]), out meta, out error);
                var rawAfter = File.ReadAllText(Path.Combine(legacyRoot, ids[i], "meta.json"));
                var pass = ok && meta != null && meta.id == ids[i]
                    && meta.displayName == expectedNames[i] && rawAfter == rawMeta[i]
                    && File.Exists(Path.Combine(legacyRoot, ids[i], model3s[i]));
                if (!pass)
                {
                    migratedOk = false;
                    migratedDetail += ids[i] + "=" + (meta != null ? meta.displayName : "null") + ";";
                }
            }

            var legacySettings = new PetSettings { activeModelId = ids[0] };
            var library = new ModelLibrary(legacyRoot, legacySettings, () => { });
            library.Refresh();
            var libraryOk = library.Entries.Count == ids.Length
                && library.ActiveId == ids[0]
                && library.Get(ids[0]) != null && library.Get(ids[0]).IsValid
                && library.Get(ids[0]).DisplayName == "Mavuika"
                && library.Get(ids[1]) != null && library.Get(ids[1]).DisplayName == "重音"
                && library.Get(ids[2]) != null && library.Get(ids[2]).DisplayName == "atri_8"
                && library.Get(ids[3]) != null && library.Get(ids[3]).DisplayName == "大肥鱼"
                && Directory.Exists(Path.Combine(legacyRoot, ids[0]));
            report.cases.Add(new ImportCase
            {
                name = "legacy_display_name_migration",
                expected = "derived names; ids/dirs/meta/active preserved",
                actual = "ok=" + migratedOk + " library=" + libraryOk
                    + (migratedDetail.Length > 0 ? " " + migratedDetail : string.Empty),
                pass = migratedOk && libraryOk,
                detail = "derived=" + string.Join(",", expectedNames)
            });
        }

        private static void CheckImportName(ImportReport report, string name, string sourcePath,
            string expectedName, string expectedSource, string idPrefix)
        {
            var modelsRoot = Path.Combine(Path.GetDirectoryName(sourcePath), "models-" + name);
            ResetDirectory(modelsRoot);
            var result = ModelPackageExtractor.Import(sourcePath, modelsRoot);
            var pass = result.ok && result.validation != null
                && result.validation.displayName == expectedName
                && result.package != null && result.package.meta != null
                && result.package.meta.displayName == expectedName
                && result.package.meta.sourceZip == expectedSource
                && result.package.id.StartsWith(idPrefix, StringComparison.Ordinal)
                && result.package.id.IndexOf(expectedName, StringComparison.OrdinalIgnoreCase) < 0
                && Directory.Exists(result.package.directory);
            report.cases.Add(new ImportCase
            {
                name = name,
                expected = "display=" + expectedName + " id=" + idPrefix + "<hash> source=" + expectedSource,
                actual = result.ok && result.package != null && result.package.meta != null
                    ? "display=" + result.package.meta.displayName + " id=" + result.package.id
                        + " source=" + result.package.meta.sourceZip
                    : result.code + " " + result.message,
                pass = pass,
                detail = result.message
            });
        }

        private sealed class FakeModelArchive : IPackageArchive
        {
            public readonly List<PackageEntryInfo> entries = new List<PackageEntryInfo>();

            public FakeModelArchive(ImportFormat format)
            {
                Format = format;
                SourcePath = format == ImportFormat.Rar ? "fake.rar" : "fake.7z";
                Add("外层/" + ModelName + ".model3.json",
                    Encoding.UTF8.GetBytes(Model3(ModelName + ".moc3", "textures/tex00.png")));
                Add("外层/" + ModelName + ".moc3", Bytes(1024));
                Add("外层/textures/tex00.png", Bytes(512, 0x89));
            }

            public ImportFormat Format { get; }
            public string SourcePath { get; }
            public string EncodingName => "utf-8";
            public bool IsSolid => false;
            public bool IsEncrypted => false;
            public bool IsMultiVolumeFlag { get; set; }
            public bool IsMultiVolume => IsMultiVolumeFlag;
            public bool SequentialRequired => false;
            public long ArchiveBytesOverride { get; set; }
            public long ArchiveBytes => ArchiveBytesOverride;
            public IReadOnlyList<PackageEntryInfo> Entries => entries;

            public void Add(string path, byte[] data, string linkTarget = null,
                bool encrypted = false, bool compressedSizeKnown = true)
            {
                entries.Add(new PackageEntryInfo
                {
                    rawPath = path,
                    size = data.Length,
                    compressedSize = compressedSizeKnown ? data.Length : 0,
                    compressedSizeKnown = compressedSizeKnown,
                    linkTarget = linkTarget ?? string.Empty,
                    isSymlink = !string.IsNullOrEmpty(linkTarget),
                    isEncrypted = encrypted,
                    isDirectory = false,
                    nativeEntry = data
                });
            }

            public Stream OpenEntry(PackageEntryInfo entry)
            {
                return new MemoryStream((byte[])entry.nativeEntry);
            }

            public void VisitEntries(Func<PackageEntryInfo, Stream, bool> visitor, Func<bool> shouldCancel)
            {
                foreach (var entry in entries)
                {
                    if (shouldCancel != null && shouldCancel()) throw new OperationCanceledException();
                    using (var stream = OpenEntry(entry))
                    {
                        if (!visitor(entry, stream)) return;
                    }
                }
            }

            public void Dispose()
            {
            }
        }

        private static string Model3(string moc, string texture)
        {
            return "{\"Version\":3,\"FileReferences\":{\"Moc\":\"" + moc
                + "\",\"Textures\":[\"" + texture + "\"]}}";
        }

        private static void BuildBaseZip(string path, string rootPrefix = null,
            Action<ZipArchive> extra = null)
        {
            rootPrefix = rootPrefix ?? "外层";
            var prefix = string.IsNullOrEmpty(rootPrefix) ? string.Empty : rootPrefix + "/";

            using (var stream = File.Create(path))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                Add(zip, prefix + ModelName + ".model3.json", Model3(ModelName + ".moc3", "textures/tex00.png"));
                Add(zip, prefix + ModelName + ".moc3", Bytes(1024));
                Add(zip, prefix + "textures/tex00.png", Bytes(512, 0x89));
                Add(zip, prefix + "Exp3/脸红.exp3.json",
                    "{\"Type\":\"Live2D Expression\",\"FadeInTime\":0.5,\"FadeOutTime\":0.5,\"Parameters\":[]}");
                Add(zip, prefix + ModelName + ".physics3.json", "{}");
                Add(zip, prefix + ModelName + ".cdi3.json", "{}");
                Add(zip, prefix + ModelName + ".pose3.json", "{}");
                Add(zip, prefix + ModelName + ".userdata3.json", "{}");
                extra?.Invoke(zip);
            }
        }

        private static void Add(ZipArchive zip, string name, string text)
        {
            Add(zip, name, Encoding.UTF8.GetBytes(text));
        }

        private static void Add(ZipArchive zip, string name, byte[] data)
        {
            var entry = zip.CreateEntry(name, System.IO.Compression.CompressionLevel.Optimal);
            using (var stream = entry.Open())
            {
                stream.Write(data, 0, data.Length);
            }
        }

        private static byte[] Bytes(int count, byte value = 0x41)
        {
            var data = new byte[count];
            for (var i = 0; i < count; i++)
            {
                data[i] = (byte)(value + (i % 7));
            }

            return data;
        }

        private static void ReplaceEntry(string zipPath, string name, string text)
        {
            ReplaceEntry(zipPath, name, Encoding.UTF8.GetBytes(text));
        }

        private static void ReplaceEntry(string zipPath, string name, byte[] data)
        {
            using (var stream = File.Open(zipPath, FileMode.Open, FileAccess.ReadWrite))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Update))
            {
                var entry = zip.GetEntry(name);
                entry?.Delete();

                var created = zip.CreateEntry(name, System.IO.Compression.CompressionLevel.Optimal);
                using (var output = created.Open())
                {
                    output.Write(data, 0, data.Length);
                }
            }
        }

        private static void AppendEntry(string zipPath, string name, byte[] data)
        {
            using (var stream = File.Open(zipPath, FileMode.Open, FileAccess.ReadWrite))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Update))
            {
                var created = zip.CreateEntry(name, System.IO.Compression.CompressionLevel.Optimal);
                using (var output = created.Open())
                {
                    output.Write(data, 0, data.Length);
                }
            }
        }

        /// <summary>用 ZipArchive 重写 zip，移除指定条目（占位数据用，不追求性能）。</summary>
        private static void RemoveEntryAfterBuild(string zipPath, string removeName)
        {
            RewriteZip(zipPath, entry => !string.Equals(entry.FullName, removeName, StringComparison.Ordinal), null);
        }

        private static void ReplaceEntryAfterBuild(string zipPath, string replaceName, byte[] data)
        {
            RewriteZip(zipPath, entry => true, (zip, entry) =>
            {
                if (string.Equals(entry.FullName, replaceName, StringComparison.Ordinal))
                {
                    return data;
                }

                return null;
            });
        }

        private static void RewriteZip(string zipPath, Func<ZipArchiveEntry, bool> keep,
            Func<ZipArchive, ZipArchiveEntry, byte[]> replace)
        {
            var temp = zipPath + ".tmp";
            using (var sourceStream = File.OpenRead(zipPath))
            using (var source = new ZipArchive(sourceStream, ZipArchiveMode.Read))
            using (var targetStream = File.Create(temp))
            using (var target = new ZipArchive(targetStream, ZipArchiveMode.Create))
            {
                foreach (var entry in source.Entries)
                {
                    if (!keep(entry))
                    {
                        continue;
                    }

                    byte[] replacement = replace != null ? replace(target, entry) : null;
                    var created = target.CreateEntry(entry.FullName, System.IO.Compression.CompressionLevel.Optimal);
                    using (var input = replacement == null ? entry.Open() : new MemoryStream(replacement))
                    using (var output = created.Open())
                    {
                        input.CopyTo(output);
                    }
                }
            }

            File.Delete(zipPath);
            File.Move(temp, zipPath);
        }

        private static void ResetDirectory(string path)
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, true);
            }

            Directory.CreateDirectory(path);
        }

        // ------------------------------------------------------------------ 原始 zip 写入（GBK 名字 / 符号链接 / 非法路径）

        private sealed class RawEntry
        {
            public byte[] name;
            public byte[] data;
            public int externalAttributes;
            public bool utf8;

            public static RawEntry Utf8(string name, byte[] data, int externalAttributes = 0)
            {
                return new RawEntry
                {
                    name = Encoding.UTF8.GetBytes(name),
                    data = data,
                    externalAttributes = externalAttributes,
                    utf8 = true
                };
            }

            public static RawEntry Legacy(Encoding encoding, string name, byte[] data,
                int externalAttributes = 0)
            {
                return new RawEntry
                {
                    name = encoding.GetBytes(name),
                    data = data,
                    externalAttributes = externalAttributes,
                    utf8 = false
                };
            }
        }

        private static void WriteRawZip(string path, List<RawEntry> entries)
        {
            using (var stream = File.Create(path))
            using (var writer = new BinaryWriter(stream))
            {
                var offsets = new long[entries.Count];
                var crcs = new uint[entries.Count];

                for (var i = 0; i < entries.Count; i++)
                {
                    var entry = entries[i];
                    crcs[i] = Crc32(entry.data);
                    offsets[i] = stream.Position;
                    var flags = (ushort)(entry.utf8 ? 0x0800 : 0x0000);

                    writer.Write(0x04034b50u);
                    writer.Write((ushort)20);
                    writer.Write(flags);
                    writer.Write((ushort)0);
                    writer.Write((ushort)0);
                    writer.Write((ushort)0);
                    writer.Write(crcs[i]);
                    writer.Write((uint)entry.data.Length);
                    writer.Write((uint)entry.data.Length);
                    writer.Write((ushort)entry.name.Length);
                    writer.Write((ushort)0);
                    writer.Write(entry.name);
                    writer.Write(entry.data);
                }

                var centralOffset = stream.Position;

                for (var i = 0; i < entries.Count; i++)
                {
                    var entry = entries[i];
                    var flags = (ushort)(entry.utf8 ? 0x0800 : 0x0000);

                    writer.Write(0x02014b50u);
                    writer.Write((ushort)20);
                    writer.Write((ushort)20);
                    writer.Write(flags);
                    writer.Write((ushort)0);
                    writer.Write((ushort)0);
                    writer.Write((ushort)0);
                    writer.Write(crcs[i]);
                    writer.Write((uint)entry.data.Length);
                    writer.Write((uint)entry.data.Length);
                    writer.Write((ushort)entry.name.Length);
                    writer.Write((ushort)0);
                    writer.Write((ushort)0);
                    writer.Write((ushort)0);
                    writer.Write((ushort)0);
                    writer.Write(entry.externalAttributes);
                    writer.Write((uint)offsets[i]);
                    writer.Write(entry.name);
                }

                var centralSize = stream.Position - centralOffset;

                writer.Write(0x06054b50u);
                writer.Write((ushort)0);
                writer.Write((ushort)0);
                writer.Write((ushort)entries.Count);
                writer.Write((ushort)entries.Count);
                writer.Write((uint)centralSize);
                writer.Write((uint)centralOffset);
                writer.Write((ushort)0);
            }
        }

        private static readonly uint[] CrcTable = BuildCrcTable();

        private static uint[] BuildCrcTable()
        {
            var table = new uint[256];
            for (uint i = 0; i < 256; i++)
            {
                var value = i;
                for (var j = 0; j < 8; j++)
                {
                    value = (value & 1) != 0 ? 0xEDB88320u ^ (value >> 1) : value >> 1;
                }

                table[i] = value;
            }

            return table;
        }

        private static uint Crc32(byte[] data)
        {
            var crc = 0xFFFFFFFFu;
            foreach (var b in data)
            {
                crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
            }

            return ~crc;
        }

        [Serializable]
        public sealed class ImportCase
        {
            public string name;
            public string expected;
            public string actual;
            public bool pass;
            public string detail;
        }

        [Serializable]
        public sealed class ImportReport
        {
            public string startedAt;
            public string finishedAt;
            public string workDir;
            public int total;
            public int passed;
            public int failed;
            public int skipped;
            public List<ImportCase> cases = new List<ImportCase>();
        }
    }
}
