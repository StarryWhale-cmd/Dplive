using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using SharpCompress.Archives;
using SharpCompress.Archives.Rar;
using SharpCompress.Archives.SevenZip;
using SharpCompress.Common;
using SharpCompress.Readers;
using UnityEngine;

namespace DeskPet.Import
{
    public enum ImportFormat
    {
        Zip = 0,
        Rar = 1,
        SevenZip = 2,
        Folder = 3
    }

    /// <summary>统一归档条目信息；zip/rar/7z/folder 共用同一套校验与提取流程。</summary>
    public sealed class PackageEntryInfo
    {
        public string rawPath = string.Empty;
        public string normalizedPath = string.Empty;
        public string localPath = string.Empty;
        public bool isDirectory;
        public bool isSymlink;
        public string linkTarget = string.Empty;
        public bool isEncrypted;
        public bool isSplitAfter;
        public int volumeIndexLast;
        public long size;
        public long compressedSize;
        public bool compressedSizeKnown;
        public int attrib;
        public int depth;
        public object nativeEntry;
    }

    /// <summary>归档来源抽象：只暴露元数据、打开流与顺序遍历，不直接调用 WriteToDirectory。</summary>
    public interface IPackageArchive : IDisposable
    {
        ImportFormat Format { get; }
        string SourcePath { get; }
        string EncodingName { get; }
        bool IsSolid { get; }
        bool IsEncrypted { get; }
        bool IsMultiVolume { get; }
        bool SequentialRequired { get; }
        long ArchiveBytes { get; }
        IReadOnlyList<PackageEntryInfo> Entries { get; }
        Stream OpenEntry(PackageEntryInfo entry);
        void VisitEntries(Func<PackageEntryInfo, Stream, bool> visitor, Func<bool> shouldCancel);
    }

    public static class PackageArchiveFactory
    {
        private static bool _codePagesRegistered;

        /// <summary>注册 GBK/CP437 等旧编码提供器；IL2CPP 下用反射避免链接器裁剪。</summary>
        public static void EnsureCodePagesEncoding()
        {
            if (_codePagesRegistered)
            {
                return;
            }

            try
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ArchiveSource] CodePages 注册失败：" + e.Message);
            }

            try
            {
                var gbk = Encoding.GetEncoding(936);
                _codePagesRegistered = gbk != null;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ArchiveSource] GBK 编码不可用：" + e.Message);
            }
        }

        public static Encoding ResolveEncoding(string name)
        {
            EnsureCodePagesEncoding();
            if (!string.IsNullOrEmpty(name))
            {
                try
                {
                    if (string.Equals(name, "utf-8", StringComparison.OrdinalIgnoreCase))
                    {
                        return new UTF8Encoding(false);
                    }

                    return Encoding.GetEncoding(name);
                }
                catch (Exception)
                {
                    // 退回 UTF-8
                }
            }

            return new UTF8Encoding(false);
        }

        public static IPackageArchive Open(string path, ImportFormat format, string encodingName,
            ValidationLimits limits)
        {
            limits = limits ?? ValidationLimits.Default;
            switch (format)
            {
                case ImportFormat.Zip:
                    return new ZipPackageArchive(path, ResolveEncoding(encodingName), limits);
                case ImportFormat.Rar:
                    return new SharpPackageArchive(path, ImportFormat.Rar, ResolveEncoding(encodingName), limits);
                case ImportFormat.SevenZip:
                    return new SharpPackageArchive(path, ImportFormat.SevenZip, ResolveEncoding(encodingName), limits);
                case ImportFormat.Folder:
                    return new FolderPackageArchive(path, limits);
                default:
                    throw new InvalidDataException("不支持的导入格式");
            }
        }

        public static bool HasZipMagic(string path)
        {
            try
            {
                using (var stream = File.OpenRead(path))
                {
                    var header = new byte[4];
                    if (stream.Read(header, 0, 4) < 4) return false;
                    return header[0] == 'P' && header[1] == 'K'
                        && ((header[2] == 3 && header[3] == 4)
                            || (header[2] == 5 && header[3] == 6)
                            || (header[2] == 7 && header[3] == 8));
                }
            }
            catch (IOException)
            {
                return false;
            }
        }

        public static bool HasRarMagic(string path)
        {
            try
            {
                using (var stream = File.OpenRead(path))
                {
                    var header = new byte[8];
                    var read = stream.Read(header, 0, 8);
                    if (read < 7) return false;
                    if (header[0] != 'R' || header[1] != 'a' || header[2] != 'r' || header[3] != '!'
                        || header[4] != 0x1A || header[5] != 0x07)
                    {
                        return false;
                    }

                    if (header[6] == 0x00) return true;
                    return read >= 8 && header[6] == 0x01 && header[7] == 0x00;
                }
            }
            catch (IOException)
            {
                return false;
            }
        }

        public static bool Has7zMagic(string path)
        {
            try
            {
                using (var stream = File.OpenRead(path))
                {
                    var header = new byte[6];
                    if (stream.Read(header, 0, 6) < 6) return false;
                    return header[0] == 0x37 && header[1] == 0x7A && header[2] == 0xBC
                        && header[3] == 0xAF && header[4] == 0x27 && header[5] == 0x1C;
                }
            }
            catch (IOException)
            {
                return false;
            }
        }

        public static bool IsSymlinkAttributes(int attrib, string linkTarget)
        {
            if (!string.IsNullOrEmpty(linkTarget))
            {
                return true;
            }

            return ((attrib >> 16) & 0xF000) == 0xA000 || (attrib & 0xF000) == 0xA000;
        }

        public static bool LooksLikeSplitFileName(string path)
        {
            var name = Path.GetFileName(path ?? string.Empty).ToLowerInvariant();
            if (name.EndsWith(".001", StringComparison.Ordinal)
                || name.EndsWith(".002", StringComparison.Ordinal)
                || name.EndsWith(".7z.001", StringComparison.Ordinal))
            {
                return true;
            }

            return IsPartRarName(name);
        }

        private static bool IsPartRarName(string lowerName)
        {
            var part = lowerName.IndexOf(".part", StringComparison.Ordinal);
            if (part >= 0 && lowerName.EndsWith(".rar", StringComparison.Ordinal))
            {
                return true;
            }

            if (lowerName.Length >= 4 && lowerName.EndsWith(".rar", StringComparison.Ordinal))
            {
                // foo.r00 / foo.r01 旧式分卷
                var dot = lowerName.LastIndexOf('.');
                if (dot == lowerName.Length - 4 && dot > 0)
                {
                    var c = lowerName[lowerName.Length - 4];
                    if (c == 'r' && char.IsDigit(lowerName[lowerName.Length - 3])
                        && char.IsDigit(lowerName[lowerName.Length - 2]))
                    {
                        return true;
                    }
                }
            }

            return false;
        }
    }

    internal sealed class ZipPackageArchive : IPackageArchive
    {
        private readonly FileStream _stream;
        private readonly ZipArchive _archive;
        private readonly List<PackageEntryInfo> _entries = new List<PackageEntryInfo>();

        public ZipPackageArchive(string path, Encoding encoding, ValidationLimits limits)
        {
            SourcePath = path;
            EncodingName = encoding.WebName;
            ArchiveBytes = new FileInfo(path).Length;
            _stream = File.OpenRead(path);
            try
            {
                _archive = new ZipArchive(_stream, ZipArchiveMode.Read, false, encoding);
                foreach (var entry in _archive.Entries)
                {
                    var info = new PackageEntryInfo
                    {
                        rawPath = entry.FullName ?? string.Empty,
                        isDirectory = string.IsNullOrEmpty(entry.Name)
                            || entry.FullName.EndsWith("/", StringComparison.Ordinal),
                        size = entry.Length,
                        compressedSize = entry.CompressedLength,
                        compressedSizeKnown = true,
                        attrib = entry.ExternalAttributes,
                        nativeEntry = entry
                    };
                    info.isSymlink = ZipSafety.IsSymlink(entry.ExternalAttributes);
                    _entries.Add(info);
                }
            }
            catch
            {
                _archive?.Dispose();
                _stream.Dispose();
                throw;
            }
        }

        public ImportFormat Format => ImportFormat.Zip;
        public string SourcePath { get; }
        public string EncodingName { get; }
        public bool IsSolid => false;
        public bool IsEncrypted => false;
        public bool IsMultiVolume => false;
        public bool SequentialRequired => false;
        public long ArchiveBytes { get; }
        public IReadOnlyList<PackageEntryInfo> Entries => _entries;

        public Stream OpenEntry(PackageEntryInfo entry)
        {
            return ((ZipArchiveEntry)entry.nativeEntry).Open();
        }

        public void VisitEntries(Func<PackageEntryInfo, Stream, bool> visitor, Func<bool> shouldCancel)
        {
            foreach (var entry in _entries)
            {
                if (entry.isDirectory) continue;
                if (shouldCancel != null && shouldCancel()) throw new OperationCanceledException();
                using (var stream = OpenEntry(entry))
                {
                    if (!visitor(entry, stream)) return;
                }
            }
        }

        public void Dispose()
        {
            _archive?.Dispose();
            _stream?.Dispose();
        }
    }

    internal sealed class SharpPackageArchive : IPackageArchive
    {
        private readonly IArchive _archive;
        private readonly List<PackageEntryInfo> _entries = new List<PackageEntryInfo>();
        private readonly Dictionary<string, PackageEntryInfo> _byRawPath =
            new Dictionary<string, PackageEntryInfo>(StringComparer.Ordinal);

        public SharpPackageArchive(string path, ImportFormat format, Encoding encoding, ValidationLimits limits)
        {
            Format = format;
            SourcePath = path;
            EncodingName = encoding.WebName;
            ArchiveBytes = new FileInfo(path).Length;
            PackageArchiveFactory.EnsureCodePagesEncoding();
            var options = ReaderOptions.ForFilePath with
            {
                ArchiveEncoding = new SharpCompress.Common.ArchiveEncoding { Default = encoding },
                Password = null,
                LeaveStreamOpen = false
            };
            if (format == ImportFormat.Rar)
            {
                _archive = RarArchive.OpenArchive(path, options);
            }
            else
            {
                _archive = SevenZipArchive.OpenArchive(path, options);
            }

            foreach (var entry in _archive.Entries)
            {
                var key = entry.Key ?? string.Empty;
                var info = new PackageEntryInfo
                {
                    rawPath = key,
                    isDirectory = entry.IsDirectory,
                    size = entry.Size,
                    compressedSize = entry.CompressedSize,
                    compressedSizeKnown = format == ImportFormat.Rar,
                    linkTarget = entry.LinkTarget ?? string.Empty,
                    isEncrypted = entry.IsEncrypted,
                    isSplitAfter = format == ImportFormat.Rar && entry.IsSplitAfter,
                    volumeIndexLast = format == ImportFormat.Rar ? entry.VolumeIndexLast : 0,
                    attrib = entry.Attrib ?? 0,
                    nativeEntry = entry
                };
                info.isSymlink = PackageArchiveFactory.IsSymlinkAttributes(info.attrib, info.linkTarget);
                _entries.Add(info);
                if (!_byRawPath.ContainsKey(key)) _byRawPath[key] = info;
            }

            var encrypted = _entries.Any(e => e.isEncrypted);
            try
            {
                if (_archive.IsEncrypted) encrypted = true;
            }
            catch (Exception)
            {
                // 加密探测失败由后续读取/打开异常兜底
            }

            var multi = PackageArchiveFactory.LooksLikeSplitFileName(path);
            if (format == ImportFormat.Rar)
            {
                if (_entries.Any(e => e.isSplitAfter || e.volumeIndexLast > 0)) multi = true;
            }

            if (format == ImportFormat.Rar)
            {
                try
                {
                    if (_archive.Volumes.Count() > 1) multi = true;
                }
                catch (Exception)
                {
                    // 卷数量不可用时仅依赖条目标记与文件名
                }
            }

            IsEncrypted = encrypted;
            IsMultiVolume = multi;
            bool solid = false;
            try
            {
                solid = _archive.IsSolid;
            }
            catch (Exception)
            {
                // 固实标记不可用按非固实处理
            }

            IsSolid = solid;
            SequentialRequired = format == ImportFormat.Rar && IsSolid || format == ImportFormat.SevenZip;
        }

        public ImportFormat Format { get; }
        public string SourcePath { get; }
        public string EncodingName { get; }
        public bool IsSolid { get; }
        public bool IsEncrypted { get; }
        public bool IsMultiVolume { get; }
        public bool SequentialRequired { get; }
        public long ArchiveBytes { get; }
        public IReadOnlyList<PackageEntryInfo> Entries => _entries;

        public Stream OpenEntry(PackageEntryInfo entry)
        {
            if (Format == ImportFormat.Rar && IsSolid)
            {
                throw new NotSupportedException("固实 RAR 需要顺序读取");
            }

            return ((IArchiveEntry)entry.nativeEntry).OpenEntryStream();
        }

        public void VisitEntries(Func<PackageEntryInfo, Stream, bool> visitor, Func<bool> shouldCancel)
        {
            if (SequentialRequired)
            {
                using (var reader = _archive.ExtractAllEntries())
                {
                    while (reader.MoveToNextEntry())
                    {
                        if (shouldCancel != null && shouldCancel()) throw new OperationCanceledException();
                        var raw = reader.Entry.Key ?? string.Empty;
                        PackageEntryInfo info;
                        if (!_byRawPath.TryGetValue(raw, out info))
                        {
                            info = _entries.FirstOrDefault(e => e.rawPath == raw);
                        }

                        if (info == null || info.isDirectory) continue;
                        using (var stream = reader.OpenEntryStream())
                        {
                            if (!visitor(info, stream)) return;
                            // 固实 7z/RAR 必须消费完当前条目，避免下一项从固实块开头重复解压（O(n²)）
                            var drain = new byte[81920];
                            while (stream.Read(drain, 0, drain.Length) > 0)
                            {
                            }
                        }
                    }
                }

                return;
            }

            foreach (var entry in _entries)
            {
                if (entry.isDirectory) continue;
                if (shouldCancel != null && shouldCancel()) throw new OperationCanceledException();
                using (var stream = OpenEntry(entry))
                {
                    if (!visitor(entry, stream)) return;
                }
            }
        }

        public void Dispose()
        {
            _archive?.Dispose();
        }
    }

    internal sealed class FolderPackageArchive : IPackageArchive
    {
        private readonly List<PackageEntryInfo> _entries = new List<PackageEntryInfo>();

        public FolderPackageArchive(string folderPath, ValidationLimits limits)
        {
            SourcePath = folderPath;
            EncodingName = "utf-8";
            var root = Path.GetFullPath(folderPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var stack = new Stack<KeyValuePair<string, int>>();
            stack.Push(new KeyValuePair<string, int>(root, 0));
            var hardDepth = Math.Max(64, (limits != null ? limits.maxFolderDepth : 32) * 4);
            while (stack.Count > 0)
            {
                var current = stack.Pop();
                var dir = current.Key;
                var depth = current.Value;
                string[] children;
                try
                {
                    children = Directory.GetFileSystemEntries(dir);
                }
                catch (IOException)
                {
                    throw;
                }
                catch (UnauthorizedAccessException)
                {
                    throw;
                }

                foreach (var full in children)
                {
                    FileAttributes attrs;
                    try
                    {
                        attrs = File.GetAttributes(full);
                    }
                    catch (IOException)
                    {
                        attrs = FileAttributes.Normal;
                    }

                    var relative = full.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    relative = relative.Replace('\\', '/');
                    var isDirectory = (attrs & FileAttributes.Directory) != 0;
                    var isSymlink = (attrs & FileAttributes.ReparsePoint) != 0;
                    var info = new PackageEntryInfo
                    {
                        rawPath = relative,
                        localPath = full,
                        isDirectory = isDirectory,
                        isSymlink = isSymlink,
                        depth = depth + 1
                    };
                    if (!isDirectory)
                    {
                        try
                        {
                            info.size = new FileInfo(full).Length;
                        }
                        catch (IOException)
                        {
                            info.size = 0;
                        }
                    }

                    _entries.Add(info);
                    if (isDirectory && !isSymlink && depth + 1 < hardDepth)
                    {
                        stack.Push(new KeyValuePair<string, int>(full, depth + 1));
                    }
                }
            }
        }

        public ImportFormat Format => ImportFormat.Folder;
        public string SourcePath { get; }
        public string EncodingName { get; }
        public bool IsSolid => false;
        public bool IsEncrypted => false;
        public bool IsMultiVolume => false;
        public bool SequentialRequired => false;
        public long ArchiveBytes => 0;
        public IReadOnlyList<PackageEntryInfo> Entries => _entries;

        public Stream OpenEntry(PackageEntryInfo entry)
        {
            return File.OpenRead(entry.localPath);
        }

        public void VisitEntries(Func<PackageEntryInfo, Stream, bool> visitor, Func<bool> shouldCancel)
        {
            foreach (var entry in _entries)
            {
                if (entry.isDirectory) continue;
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
}
