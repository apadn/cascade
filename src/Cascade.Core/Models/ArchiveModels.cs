namespace Cascade.Core.Models;

public enum ArchiveFormat
{
    Unknown = 0,
    Zip,
    SevenZip,
    Rar,
    Rar5,
    Tar,
    GZip,
    BZip2,
    Xz,
    Zstd,
    Cab,
    Iso,
    Lzma,
    Arj,
    Lzh,
    Wim,
    Split,
    Dmg,
    Nsis,
}

public enum OverwriteMode
{
    /// <summary>Ask the caller (interactive).</summary>
    Ask = 0,
    Overwrite,
    Skip,
    Rename,
}

public enum PathTraversalPolicy
{
    /// <summary>Strip any segment that could escape the destination.</summary>
    Sanitize = 0,
    /// <summary>Abort the whole operation when a dangerous path is found.</summary>
    Abort,
    /// <summary>Skip only the offending entry.</summary>
    SkipEntry,
}

public enum NameEncodingMode
{
    Auto = 0,
    Utf8,
    Gb18030,
    Big5,
    ShiftJis,
    Cp437,
    Cp866,
}

public sealed class ArchiveEntry
{
    public uint Index { get; init; }
    public string Path { get; init; } = string.Empty;
    public long Size { get; init; }
    public long PackedSize { get; init; }
    public DateTime? Modified { get; init; }
    public DateTime? Created { get; init; }
    public DateTime? Accessed { get; init; }
    public bool IsDirectory { get; init; }
    public bool IsEncrypted { get; init; }
    public uint Crc { get; init; }
    public uint Attributes { get; init; }
    public string? Method { get; init; }
    public string? LinkTarget { get; init; }

    public string Name => Path.Length == 0
        ? string.Empty
        : Path.TrimEnd('/', '\\').Split('/', '\\')[^1];

    public string? Extension
    {
        get
        {
            var name = Name;
            int dot = name.LastIndexOf('.');
            return dot > 0 && dot < name.Length - 1 ? name[dot..].ToLowerInvariant() : null;
        }
    }
}

public sealed class ArchiveInfo
{
    public required string FilePath { get; init; }
    public ArchiveFormat Format { get; init; }
    public string FormatDisplayName { get; init; } = string.Empty;
    public bool IsSolid { get; init; }
    public bool HasEncryptedEntries { get; init; }
    public bool IsEncryptedHeader { get; init; }
    public string? Comment { get; init; }
    public long TotalSize { get; init; }
    public long TotalPackedSize { get; init; }
    public long PhysicalSize { get; init; }
    public int EntryCount { get; init; }
    public long FileCount { get; init; }
    public long DirectoryCount { get; init; }
    public string? EngineName { get; init; }
    public long ArchiveFileSize { get; init; }
}

public sealed class ExtractOptions
{
    public string Destination { get; init; } = string.Empty;
    public OverwriteMode Overwrite { get; init; } = OverwriteMode.Ask;
    public PathTraversalPolicy PathPolicy { get; init; } = PathTraversalPolicy.Sanitize;
    public string? Password { get; init; }
    public NameEncodingMode Encoding { get; init; } = NameEncodingMode.Auto;
    public bool RestoreTimestamps { get; init; } = true;
    public bool RestoreAttributes { get; init; } = true;
    public bool CreateIntermediaryFolders { get; init; } = true;
    public bool ExtractToSubfolder { get; init; }
    public bool SkipExistingNewer { get; init; }
    public bool AllowSymbolicLinks { get; init; }
    /// <summary>Maximum total uncompressed bytes, 0 = unlimited.</summary>
    public long MaxTotalBytes { get; init; }
    public int MaxCompressionRatio { get; init; } = 400;
    public bool DeleteArchiveAfterExtract { get; init; }
    public bool OpenFolderWhenDone { get; init; }
}

public sealed class CreateOptions
{
    public ArchiveFormat Format { get; init; } = ArchiveFormat.SevenZip;
    public int Level { get; init; } = 5;
    public string? Password { get; init; }
    public bool EncryptFileNames { get; init; } = true;
    public long VolumeSizeBytes { get; init; }
    public string? CompressionMethod { get; init; }
}

public enum OperationKind
{
    Extract,
    Compress,
    Test,
    Delete,
}

public sealed class OperationProgress
{
    public OperationKind Kind { get; init; }
    public long TotalBytes { get; init; }
    public long CompletedBytes { get; init; }
    public int TotalEntries { get; init; }
    public int CompletedEntries { get; init; }
    public string? CurrentEntry { get; init; }
    public string? Message { get; init; }
    public double Percent => TotalBytes <= 0 ? 0 : Math.Clamp((double)CompletedBytes / TotalBytes * 100.0, 0, 100);
}

public sealed class ExtractResult
{
    public int Succeeded { get; set; }
    public int Skipped { get; set; }
    public int Failed { get; set; }
    public int Dangerous { get; set; }
    public long BytesWritten { get; set; }
    public TimeSpan Elapsed { get; set; }
    public bool Cancelled { get; set; }
    public bool PasswordRequired { get; set; }
    public List<string> Errors { get; } = new();
    public string? DetectedEncoding { get; set; }
}
