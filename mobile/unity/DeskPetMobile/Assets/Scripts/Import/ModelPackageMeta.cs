using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace DeskPet.Import
{
    /// <summary>皮套 id 与 meta.json 读写。</summary>
    public static class ModelPackageMeta
    {
        public static string SanitizeName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return "model";
            }

            var builder = new StringBuilder(name.Length);
            var lastDash = false;

            foreach (var c in name)
            {
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-')
                {
                    builder.Append(c);
                    lastDash = c == '-';
                }
                else if (!lastDash)
                {
                    builder.Append('-');
                    lastDash = true;
                }
            }

            var result = builder.ToString().Trim('-');
            if (string.IsNullOrEmpty(result))
            {
                result = "model";
            }

            return result.Length > 32 ? result.Substring(0, 32) : result;
        }

        public static string ComputeId(string displayName, string zipPath)
        {
            var hash = ComputeFileHash(zipPath);
            var shortHash = hash.Length >= 8 ? hash.Substring(0, 8) : hash;
            return "import-" + shortHash;
        }

        public static string ComputeFolderId(string displayName, string folderPath)
        {
            var hash = ComputeFolderHash(folderPath);
            var shortHash = hash.Length >= 8 ? hash.Substring(0, 8) : hash;
            return "import-folder-" + shortHash;
        }

        public static bool IsLegacyDisplayName(string name)
        {
            return string.IsNullOrWhiteSpace(name)
                || string.Equals(name.Trim(), "import", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name.Trim(), "import-folder", StringComparison.OrdinalIgnoreCase);
        }

        public static string SanitizeDisplayName(string name)
        {
            if (string.IsNullOrEmpty(name)) return string.Empty;
            var builder = new StringBuilder(name.Length);
            foreach (var c in name)
            {
                if (char.IsControl(c)) continue;
                if (c == '/' || c == '\\' || c == ':' || c == '*' || c == '?'
                    || c == '"' || c == '<' || c == '>' || c == '|')
                {
                    builder.Append('_');
                }
                else
                {
                    builder.Append(c);
                }
            }

            var result = builder.ToString().Trim().TrimEnd('.', ' ');
            while (result.StartsWith(".", StringComparison.Ordinal))
            {
                result = result.Substring(1);
            }
            if (result.Length > 80) result = result.Substring(0, 80);
            if (result.Length == 0 || result == "." || result == "..") return string.Empty;
            if (IsReservedWindowsName(result)) result += "_";
            return result;
        }

        private static bool IsReservedWindowsName(string name)
        {
            var upper = name.ToUpperInvariant();
            var dot = upper.IndexOf('.');
            if (dot >= 0) upper = upper.Substring(0, dot);
            if (upper == "CON" || upper == "PRN" || upper == "AUX" || upper == "NUL") return true;
            if (upper.Length == 4 && (upper.StartsWith("COM", StringComparison.Ordinal)
                || upper.StartsWith("LPT", StringComparison.Ordinal)))
            {
                var digit = upper[3];
                return digit >= '1' && digit <= '9';
            }

            return false;
        }

        public static string DeriveDisplayNameFromModel3(string model3)
        {
            if (string.IsNullOrEmpty(model3)) return string.Empty;
            var file = model3.Replace('\\', '/');
            var slash = file.LastIndexOf('/');
            if (slash >= 0) file = file.Substring(slash + 1);
            const string suffix = ".model3.json";
            if (file.Length > suffix.Length
                && file.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                file = file.Substring(0, file.Length - suffix.Length);
            }
            else
            {
                file = Path.GetFileNameWithoutExtension(file);
            }

            return SanitizeDisplayName(file);
        }

        public static string ResolveDisplayName(string candidate, string model3)
        {
            var clean = SanitizeDisplayName(candidate);
            if (!string.IsNullOrEmpty(clean)) return clean;
            var derived = DeriveDisplayNameFromModel3(model3);
            return string.IsNullOrEmpty(derived) ? "import" : derived;
        }

        private static string ComputeFolderHash(string folderPath)
        {
            try
            {
                var root = Path.GetFullPath(folderPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    + Path.DirectorySeparatorChar;
                var files = Directory.GetFiles(folderPath, "*", SearchOption.AllDirectories);
                Array.Sort(files, StringComparer.Ordinal);
                using (var sha = SHA256.Create())
                {
                    var buffer = new byte[81920];
                    foreach (var file in files)
                    {
                        var relative = file.Substring(root.Length).Replace('\\', '/').ToLowerInvariant();
                        var nameBytes = Encoding.UTF8.GetBytes(relative + "\n");
                        sha.TransformBlock(nameBytes, 0, nameBytes.Length, nameBytes, 0);
                        using (var stream = File.OpenRead(file))
                        {
                            int read;
                            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                            {
                                sha.TransformBlock(buffer, 0, read, buffer, 0);
                            }
                        }

                        var sep = Encoding.UTF8.GetBytes("\0");
                        sha.TransformBlock(sep, 0, sep.Length, sep, 0);
                    }

                    sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                    var bytes = sha.Hash;
                    var builder = new StringBuilder(bytes.Length * 2);
                    foreach (var b in bytes)
                    {
                        builder.Append(b.ToString("x2"));
                    }
                    return builder.ToString();
                }
            }
            catch (IOException)
            {
                return Guid.NewGuid().ToString("N");
            }
            catch (UnauthorizedAccessException)
            {
                return Guid.NewGuid().ToString("N");
            }
        }

        private static string ComputeFileHash(string path)
        {
            try
            {
                using (var stream = File.OpenRead(path))
                using (var sha = SHA256.Create())
                {
                    var bytes = sha.ComputeHash(stream);
                    var builder = new StringBuilder(bytes.Length * 2);
                    foreach (var b in bytes)
                    {
                        builder.Append(b.ToString("x2"));
                    }

                    return builder.ToString();
                }
            }
            catch (IOException)
            {
                return Guid.NewGuid().ToString("N");
            }
        }

        public static PackageMeta Build(string id, PackageValidationResult validation, string zipPath,
            int fileCount, long totalBytes)
        {
            var meta = new PackageMeta
            {
                id = id,
                displayName = ResolveDisplayName(validation.displayName, validation.modelEntryPath),
                model3 = ToRelative(validation.modelRootPrefix, validation.modelEntryPath),
                thumbnail = ToRelative(validation.modelRootPrefix, validation.thumbnailPath),
                importedAt = DateTime.UtcNow.ToString("o"),
                sourceZip = Path.GetFileName(zipPath),
                fileCount = fileCount,
                totalBytes = totalBytes,
                ignored = validation.ignoredPaths.ToArray()
            };

            return meta;
        }

        public static string ToRelative(string rootPrefix, string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return string.Empty;
            }

            if (string.IsNullOrEmpty(rootPrefix))
            {
                return path;
            }

            var prefix = rootPrefix + "/";
            return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                ? path.Substring(prefix.Length)
                : path;
        }

        public static void Write(string directory, PackageMeta meta)
        {
            var path = Path.Combine(directory, "meta.json");
            File.WriteAllText(path, JsonUtility.ToJson(meta, true), new UTF8Encoding(false));
        }

        public static PackageMeta Read(string directory)
        {
            PackageMeta meta;
            string error;
            return TryRead(directory, out meta, out error) ? meta : null;
        }

        /// <summary>读取并区分缺失/损坏；M2 列表用它给无效包原因。</summary>
        public static bool TryRead(string directory, out PackageMeta meta, out string error)
        {
            meta = null;
            error = string.Empty;
            var path = Path.Combine(directory, "meta.json");
            if (!File.Exists(path))
            {
                error = "meta.json 缺失";
                return false;
            }

            try
            {
                var json = File.ReadAllText(path);
                if (string.IsNullOrEmpty(json))
                {
                    error = "meta.json 为空";
                    return false;
                }

                meta = JsonUtility.FromJson<PackageMeta>(json);
                if (meta == null)
                {
                    error = "meta.json 损坏";
                    return false;
                }

                if (IsLegacyDisplayName(meta.displayName))
                {
                    var derived = DeriveDisplayNameFromModel3(meta.model3);
                    meta.displayName = string.IsNullOrEmpty(derived) ? "import" : derived;
                }
                else
                {
                    meta.displayName = ResolveDisplayName(meta.displayName, meta.model3);
                }

                return true;
            }
            catch (Exception e)
            {
                error = "meta.json 损坏：" + e.Message;
                Debug.LogWarning("[ModelPackageMeta] 读 meta.json 失败：" + e.Message);
                return false;
            }
        }
    }
}
