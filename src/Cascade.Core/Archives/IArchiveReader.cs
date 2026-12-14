using Cascade.Core.Models;

namespace Cascade.Core.Archives;

/// <summary>A uniform archive surface implemented by the 7-Zip and libarchive backends.</summary>
public interface IArchiveReader : IDisposable
{
    string FilePath { get; }
    ArchiveFormat Format { get; }
    IReadOnlyList<ArchiveEntry> Entries { get; }
    bool IsSolid { get; }
    bool HasEncryptedEntries { get; }
    bool HeaderIsEncrypted { get; }
    string? Comment { get; }
    string EngineName { get; }

    ArchiveInfo CreateInfo();

    ExtractResult Extract(IReadOnlyList<uint> indices, ExtractOptions options,
        IProgress<OperationProgress>? progress = null, CancellationToken cancellationToken = default);

    ExtractResult Test(IReadOnlyList<uint> indices,
        IProgress<OperationProgress>? progress = null, CancellationToken cancellationToken = default);

    byte[]? ReadEntry(uint index, int maxBytes, string? password = null);
}
