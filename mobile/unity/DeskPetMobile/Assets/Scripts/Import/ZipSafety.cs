using System;
using System.Collections.Generic;
using System.IO;

namespace DeskPet.Import
{
    /// <summary>
    /// zip 条目安全校验：路径穿越、绝对路径/盘符、符号链接、可执行文件、嵌套压缩包。
    /// 约定：zip 内路径统一用 '/'，条目名解码后仍是字符串；调用方负责按需再做大小写匹配。
    /// </summary>
    public static class ZipSafety
    {
        private static readonly string[] ForbiddenExtensions =
        {
            ".exe", ".dll", ".so", ".dylib", ".bat", ".cmd", ".sh", ".ps1", ".vbs",
            ".apk", ".jar", ".msi", ".com", ".scr",
            ".zip", ".7z", ".rar", ".tar", ".gz", ".bz2", ".xz", ".001"
        };

        private static readonly string[] IgnoredExtensions =
        {
            ".psd", ".psb", ".clip", ".txt", ".md", ".url", ".lnk", ".vbridger",
            ".vtube.json", ".ini", ".log", ".ds_store"
        };

        /// <summary>规范化条目路径；不合法时返回 false 并给出原因。</summary>
        public static bool TryNormalizeEntryPath(string rawPath, out string normalized, out string error)
        {
            normalized = string.Empty;
            error = string.Empty;

            if (string.IsNullOrEmpty(rawPath))
            {
                error = "空路径";
                return false;
            }

            if (rawPath.IndexOf('\0') >= 0)
            {
                error = "路径包含 NUL";
                return false;
            }

            var path = rawPath.Replace('\\', '/');

            if (path.StartsWith("/", StringComparison.Ordinal))
            {
                error = "绝对路径：" + rawPath;
                return false;
            }

            if (path.Length >= 2 && char.IsLetter(path[0]) && path[1] == ':')
            {
                error = "盘符路径：" + rawPath;
                return false;
            }

            var segments = path.Split('/');
            var result = new List<string>(segments.Length);

            foreach (var segment in segments)
            {
                if (segment.Length == 0 || segment == ".")
                {
                    continue;
                }

                if (segment == "..")
                {
                    error = "路径穿越：" + rawPath;
                    return false;
                }

                foreach (var c in segment)
                {
                    if (char.IsControl(c))
                    {
                        error = "路径包含控制字符：" + rawPath;
                        return false;
                    }
                }

                if (segment.EndsWith(".", StringComparison.Ordinal)
                    || segment.EndsWith(" ", StringComparison.Ordinal))
                {
                    error = "Windows 不允许的结尾字符：" + rawPath;
                    return false;
                }

                result.Add(segment);
            }

            if (result.Count == 0)
            {
                error = "空路径";
                return false;
            }

            normalized = string.Join("/", result.ToArray());
            return true;
        }

        /// <summary>Unix 符号链接（zip external attributes 高 16 位的文件类型 0xA000）。</summary>
        public static bool IsSymlink(int externalAttributes)
        {
            var unixMode = (externalAttributes >> 16) & 0xFFFF;
            return (unixMode & 0xF000) == 0xA000;
        }

        public static bool IsForbiddenFile(string normalizedPath)
        {
            var lower = normalizedPath.ToLowerInvariant();
            foreach (var extension in ForbiddenExtensions)
            {
                if (lower.EndsWith(extension, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        public static bool IsIgnoredFile(string normalizedPath)
        {
            var lower = normalizedPath.ToLowerInvariant();
            foreach (var extension in IgnoredExtensions)
            {
                if (lower.EndsWith(extension, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>解压白名单：只保留模型运行需要的文件，PSD/说明等忽略。</summary>
        public static bool IsWantedModelFile(string normalizedPath)
        {
            var lower = normalizedPath.ToLowerInvariant();
            return lower.EndsWith(".model3.json", StringComparison.Ordinal)
                || lower.EndsWith(".moc3", StringComparison.Ordinal)
                || lower.EndsWith(".png", StringComparison.Ordinal)
                || lower.EndsWith(".physics3.json", StringComparison.Ordinal)
                || lower.EndsWith(".cdi3.json", StringComparison.Ordinal)
                || lower.EndsWith(".exp3.json", StringComparison.Ordinal)
                || lower.EndsWith(".motion3.json", StringComparison.Ordinal)
                || lower.EndsWith(".pose3.json", StringComparison.Ordinal)
                || lower.EndsWith(".userdata3.json", StringComparison.Ordinal);
        }

        public static bool IsCompressionBomb(long length, long compressedLength, ValidationLimits limits)
        {
            if (length <= limits.bombThresholdBytes)
            {
                return false;
            }

            if (compressedLength <= 0)
            {
                return length > 0;
            }

            return (double)length / compressedLength > limits.maxCompressionRatio;
        }

        /// <summary>目标路径必须落在 rootDir 下（防止 Combine 之后被 .. 带出去）。</summary>
        public static bool IsInsideRoot(string rootDir, string candidate)
        {
            var root = Path.GetFullPath(rootDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var target = Path.GetFullPath(candidate);

            return target.Equals(root, StringComparison.OrdinalIgnoreCase)
                || target.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }
    }
}
