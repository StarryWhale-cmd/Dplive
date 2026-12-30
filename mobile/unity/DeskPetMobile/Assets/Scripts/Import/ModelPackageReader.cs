using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace DeskPet.Import
{
    /// <summary>
    /// 只读校验：打开 zip/rar/7z/解压后文件夹 → 路径安全/大小/编码/条目 → 递归找 model3.json →
    /// 校验 Moc/Textures 引用 → 收集 Exp3/physics3/cdi3/缩略图。
    /// zip 与 RAR4 文件名编码先按 UTF-8，再用 GBK 重试。
    /// </summary>
    public static class ModelPackageReader
    {
        public static PackageValidationResult Validate(string sourcePath, ValidationLimits limits = null)
        {
            limits = limits ?? ValidationLimits.Default;

            if (string.IsNullOrEmpty(sourcePath))
            {
                return PackageValidationResult.Fail(ImportErrorCode.FileNotFound, "文件不存在：");
            }

            if (Directory.Exists(sourcePath))
            {
                return ValidateFolder(sourcePath, limits);
            }

            if (!File.Exists(sourcePath))
            {
                return PackageValidationResult.Fail(ImportErrorCode.FileNotFound, "文件不存在：" + sourcePath);
            }

            var extension = Path.GetExtension(sourcePath).ToLowerInvariant();
            if (extension == ".exe")
            {
                return FailWithPath(ImportErrorCode.UnsupportedFormat,
                    "不支持 .exe（不会执行）；请解压后使用「导入文件夹」", sourcePath, ImportFormat.Zip);
            }

            if (PackageArchiveFactory.LooksLikeSplitFileName(sourcePath))
            {
                return FailWithPath(ImportErrorCode.MultiVolumeArchive,
                    "不支持分卷压缩包：请合并为单卷或解压后使用「导入文件夹」", sourcePath,
                    extension == ".rar" ? ImportFormat.Rar : ImportFormat.SevenZip);
            }

            if (extension == ".zip")
            {
                return ValidateZip(sourcePath, limits);
            }

            if (extension == ".rar")
            {
                return ValidateRar(sourcePath, limits);
            }

            if (extension == ".7z")
            {
                return ValidateSevenZip(sourcePath, limits);
            }

            return FailWithPath(ImportErrorCode.UnsupportedFormat,
                "不支持的文件格式（仅支持 zip/rar/7z 压缩包或已解压文件夹）；.exe 不会执行",
                sourcePath, ImportFormat.Zip);
        }

        private static PackageValidationResult ValidateZip(string zipPath, ValidationLimits limits)
        {
            var zipSize = new FileInfo(zipPath).Length;
            if (zipSize > limits.maxZipBytes)
            {
                return FailWithPath(ImportErrorCode.TooLarge,
                    "zip 超过上限：" + zipSize + " > " + limits.maxZipBytes, zipPath, ImportFormat.Zip);
            }

            if (!PackageArchiveFactory.HasZipMagic(zipPath))
            {
                return FailWithPath(ImportErrorCode.NotZip, "不是 zip 文件", zipPath, ImportFormat.Zip);
            }

            PackageValidationResult best = null;
            foreach (var encoding in CandidateEncodings())
            {
                try
                {
                    using (var archive = PackageArchiveFactory.Open(zipPath, ImportFormat.Zip,
                        encoding.WebName, limits))
                    {
                        var result = ValidateArchive(archive, zipPath, ImportFormat.Zip, limits);
                        if (result.IsOk)
                        {
                            return result;
                        }

                        if (best == null || Rank(result) > Rank(best))
                        {
                            best = result;
                        }
                    }
                }
                catch (InvalidDataException e)
                {
                    if (best == null)
                    {
                        best = FailWithPath(ImportErrorCode.NotZip, "zip 结构损坏：" + e.Message,
                            zipPath, ImportFormat.Zip);
                    }
                }
                catch (IOException e)
                {
                    if (best == null)
                    {
                        best = FailWithPath(ImportErrorCode.NotZip, "读取 zip 失败：" + e.Message,
                            zipPath, ImportFormat.Zip);
                    }
                }
            }

            return best ?? FailWithPath(ImportErrorCode.NotZip, "无法读取 zip", zipPath, ImportFormat.Zip);
        }

        private static PackageValidationResult ValidateRar(string rarPath, ValidationLimits limits)
        {
            var size = new FileInfo(rarPath).Length;
            if (size > limits.maxZipBytes)
            {
                return FailWithPath(ImportErrorCode.TooLarge,
                    "rar 超过上限：" + size + " > " + limits.maxZipBytes, rarPath, ImportFormat.Rar);
            }

            if (!PackageArchiveFactory.HasRarMagic(rarPath))
            {
                return FailWithPath(ImportErrorCode.UnsupportedFormat,
                    "不是有效的 RAR 压缩包（文件头不匹配）", rarPath, ImportFormat.Rar);
            }

            PackageValidationResult best = null;
            foreach (var encoding in CandidateEncodings())
            {
                try
                {
                    using (var archive = PackageArchiveFactory.Open(rarPath, ImportFormat.Rar,
                        encoding.WebName, limits))
                    {
                        var result = ValidateArchive(archive, rarPath, ImportFormat.Rar, limits);
                        if (result.IsOk)
                        {
                            return result;
                        }

                        if (best == null || Rank(result) > Rank(best))
                        {
                            best = result;
                        }
                    }
                }
                catch (Exception e)
                {
                    if (IsEncryptedException(e))
                    {
                        return FailWithPath(ImportErrorCode.EncryptedArchive,
                            "不支持加密压缩包：请先解压（无密码）后使用「导入文件夹」", rarPath,
                            ImportFormat.Rar, e.Message);
                    }

                    if (best == null)
                    {
                        best = FailWithPath(ImportErrorCode.CorruptArchive,
                            "压缩包损坏：" + e.Message, rarPath, ImportFormat.Rar);
                    }
                }
            }

            return best ?? FailWithPath(ImportErrorCode.CorruptArchive, "无法读取 RAR 压缩包",
                rarPath, ImportFormat.Rar);
        }

        private static PackageValidationResult ValidateSevenZip(string path, ValidationLimits limits)
        {
            var size = new FileInfo(path).Length;
            if (size > limits.maxZipBytes)
            {
                return FailWithPath(ImportErrorCode.TooLarge,
                    "7z 超过上限：" + size + " > " + limits.maxZipBytes, path, ImportFormat.SevenZip);
            }

            if (!PackageArchiveFactory.Has7zMagic(path))
            {
                return FailWithPath(ImportErrorCode.UnsupportedFormat,
                    "不是有效的 7z 压缩包（文件头不匹配）", path, ImportFormat.SevenZip);
            }

            try
            {
                using (var archive = PackageArchiveFactory.Open(path, ImportFormat.SevenZip,
                    "utf-8", limits))
                {
                    return ValidateArchive(archive, path, ImportFormat.SevenZip, limits);
                }
            }
            catch (Exception e)
            {
                if (IsEncryptedException(e))
                {
                    return FailWithPath(ImportErrorCode.EncryptedArchive,
                        "不支持加密压缩包：请先解压（无密码）后使用「导入文件夹」", path,
                        ImportFormat.SevenZip, e.Message);
                }

                return FailWithPath(ImportErrorCode.CorruptArchive,
                    "压缩包损坏：" + e.Message, path, ImportFormat.SevenZip);
            }
        }

        private static PackageValidationResult ValidateFolder(string folderPath, ValidationLimits limits)
        {
            if (!Directory.Exists(folderPath))
            {
                return FailWithPath(ImportErrorCode.FileNotFound, "文件夹不存在：" + folderPath,
                    folderPath, ImportFormat.Folder);
            }

            try
            {
                using (var archive = PackageArchiveFactory.Open(folderPath, ImportFormat.Folder,
                    "utf-8", limits))
                {
                    return ValidateArchive(archive, folderPath, ImportFormat.Folder, limits);
                }
            }
            catch (Exception e)
            {
                return FailWithPath(ImportErrorCode.CorruptArchive,
                    "读取文件夹失败：" + e.Message, folderPath, ImportFormat.Folder);
            }
        }

        private static bool IsEncryptedException(Exception e)
        {
            if (e == null) return false;
            var typeName = e.GetType().Name;
            if (typeName.IndexOf("Cryptographic", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            var message = e.Message ?? string.Empty;
            return message.IndexOf("Encrypted", StringComparison.OrdinalIgnoreCase) >= 0
                || message.IndexOf("password", StringComparison.OrdinalIgnoreCase) >= 0
                || message.IndexOf("密码", StringComparison.Ordinal) >= 0;
        }

        private static PackageValidationResult FailWithPath(ImportErrorCode code, string message,
            string path, ImportFormat format, string detail = null)
        {
            var result = PackageValidationResult.Fail(code,
                string.IsNullOrEmpty(detail) ? message : message + "：" + detail);
            result.zipPath = path;
            result.sourcePath = path;
            result.format = format;
            return result;
        }

        private static int Rank(PackageValidationResult result)
        {
            if (result.IsOk)
            {
                return 100;
            }

            switch (result.code)
            {
                case ImportErrorCode.MissingMoc:
                case ImportErrorCode.MissingTexture:
                case ImportErrorCode.EmptyFile:
                case ImportErrorCode.UnsupportedVersion:
                case ImportErrorCode.BadJson:
                case ImportErrorCode.UnsafePath:
                    return 50;
                case ImportErrorCode.NoModel3:
                    return 10;
                default:
                    return 40;
            }
        }

        private static IEnumerable<Encoding> CandidateEncodings()
        {
            yield return new UTF8Encoding(false);

            PackageArchiveFactory.EnsureCodePagesEncoding();
            Encoding gbk = null;
            try
            {
                gbk = Encoding.GetEncoding(936);
            }
            catch (Exception)
            {
                // CodePages 不可用
            }

            if (gbk != null)
            {
                yield return gbk;
            }
        }

#if UNITY_EDITOR
        public static PackageValidationResult ValidateArchiveForTest(IPackageArchive archive, string sourcePath,
            ValidationLimits limits = null)
        {
            return ValidateArchive(archive, sourcePath, archive.Format, limits ?? ValidationLimits.Default);
        }
#endif

        private static PackageValidationResult ValidateArchive(IPackageArchive archive, string sourcePath,
            ImportFormat format, ValidationLimits limits)
        {
            var result = new PackageValidationResult
            {
                encodingName = archive.EncodingName,
                zipPath = sourcePath,
                sourcePath = sourcePath,
                format = format,
                displayName = GetDisplayName(sourcePath, format)
            };

            if (archive.IsMultiVolume)
            {
                return FailWithPath(ImportErrorCode.MultiVolumeArchive,
                    "不支持分卷压缩包：请合并为单卷或解压后使用「导入文件夹」", sourcePath, format);
            }

            if (archive.IsEncrypted)
            {
                return FailWithPath(ImportErrorCode.EncryptedArchive,
                    "不支持加密压缩包：请先解压（无密码）后使用「导入文件夹」", sourcePath, format);
            }

            var files = new Dictionary<string, PackageEntryInfo>(StringComparer.OrdinalIgnoreCase);
            var order = new List<string>();
            var fileCount = 0;
            long totalBytes = 0;

            foreach (var entry in archive.Entries)
            {
                if (string.IsNullOrEmpty(entry.rawPath))
                {
                    if (entry.isDirectory) continue;
                    return FailWithPath(ImportErrorCode.UnsafePath, "空路径", sourcePath, format);
                }

                if (!ZipSafety.TryNormalizeEntryPath(entry.rawPath, out var normalized, out var error))
                {
                    return FailWithPath(ImportErrorCode.UnsafePath, error, sourcePath, format);
                }

                var depth = normalized.Split('/').Length;
                if (depth > limits.maxFolderDepth)
                {
                    return FailWithPath(ImportErrorCode.UnsafePath,
                        "路径层级超过上限：" + normalized, sourcePath, format);
                }

                if (entry.isSymlink)
                {
                    return FailWithPath(ImportErrorCode.SymlinkEntry,
                        "包含符号链接：" + normalized, sourcePath, format);
                }

                if (entry.isDirectory)
                {
                    continue;
                }

                if (entry.isEncrypted)
                {
                    return FailWithPath(ImportErrorCode.EncryptedArchive,
                        "不支持加密压缩包：请先解压（无密码）后使用「导入文件夹」", sourcePath, format);
                }

                if (entry.isSplitAfter || entry.volumeIndexLast > 0)
                {
                    return FailWithPath(ImportErrorCode.MultiVolumeArchive,
                        "不支持分卷压缩包：请合并为单卷或解压后使用「导入文件夹」", sourcePath, format);
                }

                if (ZipSafety.IsForbiddenFile(normalized))
                {
                    return FailWithPath(ImportErrorCode.ForbiddenFile,
                        "包含不允许的文件（可执行/压缩包）：" + normalized, sourcePath, format);
                }

                var wanted = ZipSafety.IsWantedModelFile(normalized);
                if (wanted)
                {
                    if (entry.size > limits.maxEntryBytes)
                    {
                        return FailWithPath(ImportErrorCode.TooLarge,
                            "单个文件超过上限：" + normalized, sourcePath, format);
                    }

                    if (entry.compressedSizeKnown
                        && ZipSafety.IsCompressionBomb(entry.size, entry.compressedSize, limits))
                    {
                        return FailWithPath(ImportErrorCode.CompressionRatioTooHigh,
                            "压缩比异常（疑似压缩炸弹）：" + normalized, sourcePath, format);
                    }

                    totalBytes += entry.size;
                }

                if (files.ContainsKey(normalized))
                {
                    return FailWithPath(ImportErrorCode.DuplicateEntry,
                        (format == ImportFormat.Zip ? "zip 里有重复条目：" : "压缩包里有重复条目：") + normalized,
                        sourcePath, format);
                }

                entry.normalizedPath = normalized;
                files[normalized] = entry;
                order.Add(normalized);
                fileCount++;
            }

            result.fileCount = fileCount;
            result.totalBytes = totalBytes;

            if ((format == ImportFormat.Rar || format == ImportFormat.SevenZip)
                && totalBytes > limits.bombThresholdBytes && archive.ArchiveBytes > 0
                && (double)totalBytes / archive.ArchiveBytes > limits.maxCompressionRatio)
            {
                return FailWithPath(ImportErrorCode.CompressionRatioTooHigh,
                    "压缩比异常（疑似压缩炸弹）", sourcePath, format);
            }

            if (fileCount > limits.maxEntries)
            {
                return FailWithPath(ImportErrorCode.TooManyFiles,
                    "文件数超过上限：" + fileCount + " > " + limits.maxEntries, sourcePath, format);
            }

            if (totalBytes > limits.maxTotalBytes)
            {
                return FailWithPath(ImportErrorCode.TooLarge,
                    "解压后总大小超过上限：" + totalBytes + " > " + limits.maxTotalBytes,
                    sourcePath, format);
            }

            var model3Entries = new List<string>();
            foreach (var path in order)
            {
                if (path.EndsWith(".model3.json", StringComparison.OrdinalIgnoreCase))
                {
                    model3Entries.Add(path);
                }
            }

            if (model3Entries.Count == 0)
            {
                return FailWithPath(ImportErrorCode.NoModel3,
                    (format == ImportFormat.Folder ? "文件夹里没有 *.model3.json" : "压缩包里没有 *.model3.json"),
                    sourcePath, format);
            }

            if (model3Entries.Count > 1)
            {
                return FailWithPath(ImportErrorCode.MultipleModel3,
                    "包含多个模型，请分开打包：" + string.Join(", ", model3Entries.ToArray()),
                    sourcePath, format);
            }

            var modelEntryPath = model3Entries[0];
            var modelRoot = GetDirectory(modelEntryPath);
            result.modelEntryPath = modelEntryPath;
            result.modelRootPrefix = modelRoot;
            if (string.IsNullOrEmpty(result.displayName))
            {
                var derived = ModelPackageMeta.DeriveDisplayNameFromModel3(modelEntryPath);
                result.displayName = string.IsNullOrEmpty(derived) ? "import" : derived;
            }

            string json;
            try
            {
                json = ReadEntryText(archive, files[modelEntryPath], limits.maxJsonBytes);
            }
            catch (Exception e)
            {
                return FailWithPath(ImportErrorCode.BadJson,
                    "读 model3.json 失败：" + e.Message, sourcePath, format);
            }

            Model3Json model;
            try
            {
                model = JsonUtility.FromJson<Model3Json>(json);
            }
            catch (Exception e)
            {
                return FailWithPath(ImportErrorCode.BadJson, "model3.json 解析失败：" + e.Message,
                    sourcePath, format);
            }

            if (model == null || model.FileReferences == null)
            {
                return FailWithPath(ImportErrorCode.BadJson, "model3.json 缺少 FileReferences",
                    sourcePath, format);
            }

            if (model.Version != 3)
            {
                return FailWithPath(ImportErrorCode.UnsupportedVersion,
                    "只支持 Version 3，当前：" + model.Version, sourcePath, format);
            }

            if (string.IsNullOrEmpty(model.FileReferences.Moc))
            {
                return FailWithPath(ImportErrorCode.MissingMoc, "FileReferences.Moc 为空",
                    sourcePath, format);
            }

            var mocResolve = ResolveReference(files, modelRoot, model.FileReferences.Moc, out var mocPath);
            if (mocResolve == ReferenceResolve.Unsafe)
            {
                return FailWithPath(ImportErrorCode.UnsafePath,
                    "Moc 路径穿越：" + model.FileReferences.Moc, sourcePath, format);
            }

            if (mocResolve == ReferenceResolve.Missing)
            {
                return FailWithPath(ImportErrorCode.MissingMoc,
                    "找不到 Moc：" + model.FileReferences.Moc, sourcePath, format);
            }

            if (files[mocPath].size <= 0)
            {
                return FailWithPath(ImportErrorCode.EmptyFile, "moc3 是 0 字节：" + mocPath,
                    sourcePath, format);
            }

            result.mocPath = mocPath;

            var textures = model.FileReferences.Textures;
            if (textures == null || textures.Length == 0)
            {
                return FailWithPath(ImportErrorCode.MissingTexture, "FileReferences.Textures 为空",
                    sourcePath, format);
            }

            foreach (var texture in textures)
            {
                if (string.IsNullOrEmpty(texture))
                {
                    return FailWithPath(ImportErrorCode.MissingTexture, "Textures 里有空路径",
                        sourcePath, format);
                }

                var textureResolve = ResolveReference(files, modelRoot, texture, out var texturePath);
                if (textureResolve == ReferenceResolve.Unsafe)
                {
                    return FailWithPath(ImportErrorCode.UnsafePath,
                        "贴图路径穿越：" + texture, sourcePath, format);
                }

                if (textureResolve == ReferenceResolve.Missing)
                {
                    return FailWithPath(ImportErrorCode.MissingTexture,
                        "找不到贴图：" + texture, sourcePath, format);
                }

                if (files[texturePath].size <= 0)
                {
                    return FailWithPath(ImportErrorCode.EmptyFile,
                        "贴图是 0 字节：" + texturePath, sourcePath, format);
                }

                result.texturePaths.Add(texturePath);
            }

            if (!string.IsNullOrEmpty(model.FileReferences.Physics))
            {
                var physicsResolve = ResolveReference(files, modelRoot, model.FileReferences.Physics,
                    out var physicsPath);
                if (physicsResolve == ReferenceResolve.Ok && files[physicsPath].size > 0)
                {
                    result.physicsPath = physicsPath;
                }
                else
                {
                    result.ignoredPaths.Add("physics:" + model.FileReferences.Physics + "（缺失，已忽略）");
                }
            }

            var rootPrefix = string.IsNullOrEmpty(modelRoot) ? string.Empty : modelRoot + "/";
            foreach (var path in order)
            {
                if (path == result.modelEntryPath)
                {
                    continue;
                }

                var inRoot = string.IsNullOrEmpty(modelRoot)
                    || path.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase);

                if (!inRoot)
                {
                    result.ignoredPaths.Add(path + "（模型根之外）");
                    continue;
                }

                var lower = path.ToLowerInvariant();
                if (lower.EndsWith(".exp3.json", StringComparison.Ordinal))
                {
                    result.expressionPaths.Add(path);
                }
                else if (lower.EndsWith(".motion3.json", StringComparison.Ordinal))
                {
                    result.motionPaths.Add(path);
                }
                else if (lower.EndsWith(".cdi3.json", StringComparison.Ordinal) && string.IsNullOrEmpty(result.cdi3Path))
                {
                    result.cdi3Path = path;
                }
                else if (lower.EndsWith(".pose3.json", StringComparison.Ordinal) && string.IsNullOrEmpty(result.pose3Path))
                {
                    result.pose3Path = path;
                }
                else if (lower.EndsWith(".userdata3.json", StringComparison.Ordinal)
                    && string.IsNullOrEmpty(result.userdata3Path))
                {
                    result.userdata3Path = path;
                }
                else if (ZipSafety.IsIgnoredFile(path))
                {
                    result.ignoredPaths.Add(path + "（忽略的附加文件）");
                }

                if (lower.EndsWith(".png", StringComparison.Ordinal)
                    && string.Equals(GetDirectory(path), modelRoot, StringComparison.OrdinalIgnoreCase)
                    && string.IsNullOrEmpty(result.thumbnailPath))
                {
                    result.thumbnailPath = path;
                }
            }

            if (string.IsNullOrEmpty(result.thumbnailPath) && result.texturePaths.Count > 0)
            {
                result.thumbnailPath = result.texturePaths[0];
            }

            return result;
        }

        private static string GetDisplayName(string path, ImportFormat format)
        {
            if (format == ImportFormat.Folder)
            {
                var trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                return ModelPackageMeta.SanitizeDisplayName(Path.GetFileName(trimmed));
            }

            return ModelPackageMeta.SanitizeDisplayName(Path.GetFileNameWithoutExtension(path));
        }

        private static string GetDirectory(string path)
        {
            var index = path.LastIndexOf('/');
            return index <= 0 ? string.Empty : path.Substring(0, index);
        }

        private enum ReferenceResolve
        {
            Ok,
            Missing,
            Unsafe
        }

        private static ReferenceResolve ResolveReference(Dictionary<string, PackageEntryInfo> files,
            string modelRoot, string reference, out string resolvedPath)
        {
            resolvedPath = string.Empty;

            if (!ZipSafety.TryNormalizeEntryPath(reference, out var normalized, out _))
            {
                return ReferenceResolve.Unsafe;
            }

            var combined = string.IsNullOrEmpty(modelRoot) ? normalized : modelRoot + "/" + normalized;
            if (!files.ContainsKey(combined))
            {
                return ReferenceResolve.Missing;
            }

            resolvedPath = combined;
            return ReferenceResolve.Ok;
        }

        private static string ReadEntryText(IPackageArchive archive, PackageEntryInfo entry, long maxBytes)
        {
            if (entry.size > maxBytes)
            {
                throw new InvalidDataException("JSON 太大：" + entry.size);
            }

            byte[] bytes = null;
            if (archive.SequentialRequired)
            {
                archive.VisitEntries((info, stream) =>
                {
                    if (!string.Equals(info.rawPath, entry.rawPath, StringComparison.Ordinal)) return true;
                    using (var ms = new MemoryStream())
                    {
                        CopyLimited(stream, ms, maxBytes);
                        bytes = ms.ToArray();
                    }

                    return false;
                }, null);
            }
            else
            {
                using (var stream = archive.OpenEntry(entry))
                using (var ms = new MemoryStream())
                {
                    CopyLimited(stream, ms, maxBytes);
                    bytes = ms.ToArray();
                }
            }

            if (bytes == null)
            {
                throw new InvalidDataException("找不到条目：" + entry.rawPath);
            }

            using (var ms = new MemoryStream(bytes))
            using (var reader = new StreamReader(ms, new UTF8Encoding(false), true))
            {
                return reader.ReadToEnd();
            }
        }

        private static void CopyLimited(Stream input, Stream output, long maxBytes)
        {
            var buffer = new byte[81920];
            long total = 0;
            int read;
            while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
            {
                total += read;
                if (total > maxBytes)
                {
                    throw new InvalidDataException("JSON 太大：" + total);
                }

                output.Write(buffer, 0, read);
            }
        }
    }
}
