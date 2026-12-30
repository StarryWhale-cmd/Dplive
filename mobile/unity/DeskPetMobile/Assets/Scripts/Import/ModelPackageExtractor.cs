using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DeskPet.Import
{
    /// <summary>
    /// 解压/复制 + 原子落盘：models/&lt;id&gt;.tmp-* → 校验/写 meta → Directory.Move 到 models/&lt;id&gt;/。
    /// 只落盘模型运行需要的文件（model3/moc3/png/physics3/cdi3/exp3/motion3/pose3/userdata3），
    /// PSD/说明/附加文件忽略；失败/取消清理临时目录，不污染 models/。
    /// </summary>
    public static class ModelPackageExtractor
    {
        /// <summary>M2 入口：返回 ImportResult（ok / 错误码 / 消息 / package）。</summary>
        public static ImportResult Import(string sourcePath, string modelsRoot, ValidationLimits limits = null,
            Action<float> onProgress = null, Func<bool> shouldCancel = null)
        {
            return ImportCore(sourcePath, modelsRoot, limits, limits, onProgress, shouldCancel);
        }

        public static bool TryImport(string sourcePath, string modelsRoot, ValidationLimits limits,
            out ImportedPackage package, out PackageValidationResult validation, out string error)
        {
            return TryImport(sourcePath, modelsRoot, limits, null, out package, out validation, out error);
        }

        /// <summary>extractLimits 仅供测试注入（校验用 limits，解压用更严格的限制）。</summary>
        public static bool TryImport(string sourcePath, string modelsRoot, ValidationLimits limits,
            ValidationLimits extractLimits, out ImportedPackage package,
            out PackageValidationResult validation, out string error)
        {
            var result = ImportCore(sourcePath, modelsRoot, limits, extractLimits, null, null);
            package = result.package;
            validation = result.validation;
            error = result.ok ? string.Empty : result.message;
            return result.ok;
        }

        private static ImportResult ImportCore(string sourcePath, string modelsRoot, ValidationLimits limits,
            ValidationLimits extractLimits, Action<float> onProgress, Func<bool> shouldCancel)
        {
            var result = new ImportResult();
            limits = limits ?? ValidationLimits.Default;
            extractLimits = extractLimits ?? limits;

            result.validation = ModelPackageReader.Validate(sourcePath, limits);
            if (!result.validation.IsOk)
            {
                result.code = result.validation.code;
                result.message = result.validation.message;
                return result;
            }

            try
            {
                Directory.CreateDirectory(modelsRoot);
            }
            catch (Exception e)
            {
                result.code = ImportErrorCode.WriteFailed;
                result.message = "无法创建 models 目录：" + e.Message;
                return result;
            }

            var baseId = result.validation.format == ImportFormat.Folder
                ? ModelPackageMeta.ComputeFolderId(result.validation.displayName, sourcePath)
                : ModelPackageMeta.ComputeId(result.validation.displayName, sourcePath);
            var id = baseId;
            var finalDir = Path.Combine(modelsRoot, id);
            var suffix = 2;
            while (Directory.Exists(finalDir))
            {
                id = baseId + "-" + suffix;
                finalDir = Path.Combine(modelsRoot, id);
                suffix++;
                if (suffix > 1000)
                {
                    result.code = ImportErrorCode.WriteFailed;
                    result.message = "同名皮套过多";
                    return result;
                }
            }

            var tempDir = Path.Combine(modelsRoot, ".tmp-" + Guid.NewGuid().ToString("N"));

            try
            {
                Directory.CreateDirectory(tempDir);
                Extract(sourcePath, result.validation, tempDir, extractLimits, onProgress, shouldCancel,
                    out var extractedFiles, out var extractedBytes);

                var meta = ModelPackageMeta.Build(id, result.validation, sourcePath, extractedFiles, extractedBytes);
                ModelPackageMeta.Write(tempDir, meta);

                if (Directory.Exists(finalDir))
                {
                    throw new IOException("目标目录已存在：" + finalDir);
                }

                Directory.Move(tempDir, finalDir);

                result.ok = true;
                result.code = ImportErrorCode.Ok;
                result.package = new ImportedPackage { id = id, directory = finalDir, meta = meta };
                return result;
            }
            catch (OperationCanceledException)
            {
                TryDeleteDirectory(tempDir);
                result.code = ImportErrorCode.Cancelled;
                result.message = "已取消导入";
                return result;
            }
            catch (Exception e)
            {
                TryDeleteDirectory(tempDir);
                result.code = ImportErrorCode.ExtractFailed;
                result.message = e.Message;
                return result;
            }
        }

        private static void Extract(string sourcePath, PackageValidationResult validation, string targetDir,
            ValidationLimits limits, Action<float> onProgress, Func<bool> shouldCancel,
            out int fileCount, out long totalBytes)
        {
            var localFileCount = 0;
            long localTotalBytes = 0;

            var rootPrefix = string.IsNullOrEmpty(validation.modelRootPrefix)
                ? string.Empty
                : validation.modelRootPrefix + "/";

            using (var archive = PackageArchiveFactory.Open(sourcePath, validation.format,
                validation.encodingName, limits))
            {
                var wanted = new Dictionary<string, PackageEntryInfo>(StringComparer.OrdinalIgnoreCase);
                long plannedBytes = 0;

                foreach (var entry in archive.Entries)
                {
                    if (entry.isDirectory) continue;
                    if (!ZipSafety.TryNormalizeEntryPath(entry.rawPath, out var normalized, out _))
                    {
                        throw new InvalidDataException("路径不安全：" + entry.rawPath);
                    }

                    if (!string.IsNullOrEmpty(rootPrefix)
                        && !normalized.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var relative = string.IsNullOrEmpty(rootPrefix)
                        ? normalized
                        : normalized.Substring(rootPrefix.Length);

                    if (!ZipSafety.IsWantedModelFile(relative)) continue;
                    if (wanted.ContainsKey(relative)) continue;
                    wanted[relative] = entry;
                    plannedBytes += entry.size;
                }

                var reported = 0f;
                Action<PackageEntryInfo, Stream> writeEntry = (entry, input) =>
                {
                    if (shouldCancel != null && shouldCancel())
                    {
                        throw new OperationCanceledException();
                    }

                    if (!ZipSafety.TryNormalizeEntryPath(entry.rawPath, out var normalized, out _))
                    {
                        throw new InvalidDataException("路径不安全：" + entry.rawPath);
                    }

                    if (!string.IsNullOrEmpty(rootPrefix)
                        && !normalized.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        return;
                    }

                    var relative = string.IsNullOrEmpty(rootPrefix)
                        ? normalized
                        : normalized.Substring(rootPrefix.Length);
                    if (!wanted.ContainsKey(relative)) return;

                    var targetPath = Path.Combine(targetDir,
                        relative.Replace('/', Path.DirectorySeparatorChar));
                    if (!ZipSafety.IsInsideRoot(targetDir, targetPath))
                    {
                        throw new InvalidDataException("解压路径越界：" + relative);
                    }

                    var parent = Path.GetDirectoryName(targetPath);
                    if (!string.IsNullOrEmpty(parent))
                    {
                        Directory.CreateDirectory(parent);
                    }

                    using (var output = File.Create(targetPath))
                    {
                        var buffer = new byte[81920];
                        int read;
                        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            if (shouldCancel != null && shouldCancel())
                            {
                                throw new OperationCanceledException();
                            }

                            localTotalBytes += read;
                            if (localTotalBytes > limits.maxTotalBytes)
                            {
                                throw new InvalidDataException("解压后总大小超过上限");
                            }

                            output.Write(buffer, 0, read);

                            if (onProgress != null && plannedBytes > 0)
                            {
                                var progress = Mathf01((float)localTotalBytes / plannedBytes);
                                if (progress - reported >= 0.01f || progress >= 0.999f)
                                {
                                    reported = progress;
                                    onProgress(progress);
                                }
                            }
                        }
                    }

                    localFileCount++;
                };

                if (archive.SequentialRequired)
                {
                    archive.VisitEntries((entry, stream) =>
                    {
                        writeEntry(entry, stream);
                        return true;
                    }, shouldCancel);
                }
                else
                {
                    foreach (var entry in archive.Entries)
                    {
                        if (entry.isDirectory) continue;
                        if (shouldCancel != null && shouldCancel())
                        {
                            throw new OperationCanceledException();
                        }

                        if (!ZipSafety.TryNormalizeEntryPath(entry.rawPath, out var normalized, out _))
                        {
                            throw new InvalidDataException("路径不安全：" + entry.rawPath);
                        }

                        if (!string.IsNullOrEmpty(rootPrefix)
                            && !normalized.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        var relative = string.IsNullOrEmpty(rootPrefix)
                            ? normalized
                            : normalized.Substring(rootPrefix.Length);
                        if (!wanted.ContainsKey(relative)) continue;

                        using (var input = archive.OpenEntry(entry))
                        {
                            writeEntry(entry, input);
                        }
                    }
                }

                if (onProgress != null)
                {
                    onProgress(1f);
                }
            }

            fileCount = localFileCount;
            totalBytes = localTotalBytes;
        }

        private static float Mathf01(float value)
        {
            if (value < 0f)
            {
                return 0f;
            }

            return value > 1f ? 1f : value;
        }

        private static void TryDeleteDirectory(string path)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, true);
                }
            }
            catch (Exception)
            {
                // 清不掉临时目录也不影响导入结果，留给下次启动清理
            }
        }
    }
}
