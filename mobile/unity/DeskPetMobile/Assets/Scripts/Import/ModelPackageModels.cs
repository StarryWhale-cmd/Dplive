using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeskPet.Import
{
    /// <summary>导入校验的错误码（UI 文案见 docs/design/运行时导入皮套.md §7）。</summary>
    public enum ImportErrorCode
    {
        Ok = 0,
        FileNotFound,
        NotZip,
        UnsafePath,
        SymlinkEntry,
        ForbiddenFile,
        TooManyFiles,
        TooLarge,
        CompressionRatioTooHigh,
        NoModel3,
        MultipleModel3,
        UnsupportedVersion,
        BadJson,
        MissingMoc,
        MissingTexture,
        EmptyFile,
        EncodingMismatch,
        Cancelled,
        DuplicateModelRoot,
        DuplicateEntry,
        ExtractFailed,
        WriteFailed,
        UnsupportedFormat,
        EncryptedArchive,
        MultiVolumeArchive,
        CorruptArchive
    }

    /// <summary>校验限制；单测里可以注入小值。</summary>
    [Serializable]
    public sealed class ValidationLimits
    {
        public int maxEntries = 2000;
        public long maxEntryBytes = 100L * 1024 * 1024;
        public long maxTotalBytes = 500L * 1024 * 1024;
        public long maxJsonBytes = 4L * 1024 * 1024;
        public long maxZipBytes = 700L * 1024 * 1024;
        public int maxFolderDepth = 32;

        // 压缩比炸弹：单条目解压后 > 1MB 且 解压/压缩 > 此比例 就拒绝
        public long bombThresholdBytes = 1024L * 1024;
        public double maxCompressionRatio = 200d;

        public static ValidationLimits Default
        {
            get { return new ValidationLimits(); }
        }
    }

    /// <summary>model3.json 的最小 DTO（只取校验需要的字段）。</summary>
    [Serializable]
    public sealed class Model3Json
    {
        public int Version;
        public Model3FileReferences FileReferences;
    }

    [Serializable]
    public sealed class Model3FileReferences
    {
        public string Moc;
        public string[] Textures;
        public string Physics;
        public string DisplayInfo;
    }

    /// <summary>zip 里的一个文件条目（解码后的信息）。</summary>
    public sealed class PackageEntry
    {
        public string path;
        public long length;
        public long compressedLength;
        public int externalAttributes;
        public bool isDirectory;
    }

    /// <summary>校验结果。成功时带模型根、必需文件、可选文件与统计。</summary>
    public sealed class PackageValidationResult
    {
        public ImportErrorCode code = ImportErrorCode.Ok;
        public string message = string.Empty;

        public bool IsOk
        {
            get { return code == ImportErrorCode.Ok; }
        }

        public string zipPath = string.Empty;
        public string sourcePath = string.Empty;
        public ImportFormat format = ImportFormat.Zip;
        public string encodingName = "utf-8";
        public string modelEntryPath = string.Empty;
        public string modelRootPrefix = string.Empty;
        public string mocPath = string.Empty;
        public readonly List<string> texturePaths = new List<string>();
        public readonly List<string> expressionPaths = new List<string>();
        public readonly List<string> motionPaths = new List<string>();
        public string physicsPath = string.Empty;
        public string cdi3Path = string.Empty;
        public string pose3Path = string.Empty;
        public string userdata3Path = string.Empty;
        public string thumbnailPath = string.Empty;
        public readonly List<string> ignoredPaths = new List<string>();

        public int fileCount;
        public long totalBytes;

        public string displayName = string.Empty;

        public static PackageValidationResult Fail(ImportErrorCode code, string message)
        {
            return new PackageValidationResult { code = code, message = message };
        }
    }

    /// <summary>导入结果（M2 UI 直接消费；错误码见 ImportErrorCode）。</summary>
    public sealed class ImportResult
    {
        public bool ok;
        public ImportErrorCode code = ImportErrorCode.Ok;
        public string message = string.Empty;
        public ImportedPackage package;
        public PackageValidationResult validation;
    }

    /// <summary>导入成功后的结果（models/&lt;id&gt;/ 已就绪）。</summary>
    public sealed class ImportedPackage
    {
        public string id;
        public string directory;
        public PackageMeta meta;
    }

    /// <summary>models/&lt;id&gt;/meta.json 的结构。</summary>
    [Serializable]
    public sealed class PackageMeta
    {
        public string id;
        public string displayName;
        public string model3;
        public string thumbnail;
        public string importedAt;
        public string sourceZip;
        public int fileCount;
        public long totalBytes;
        public string[] ignored;
    }
}
