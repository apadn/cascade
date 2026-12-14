using Cascade.Core.Models;

namespace Cascade.Core.Archives;

/// <summary>
/// Front door for archive work. Chooses the best engine for the container format and
/// transparently falls back when one backend cannot handle a file.
/// </summary>
public static class ArchiveService
{
    /// <summary>Formats the 7-Zip SDK handles better than libarchive (RAR, 7z, split, encrypted).</summary>
    private static readonly HashSet<ArchiveFormat> SevenZipPreferred = new()
    {
        ArchiveFormat.SevenZip,
        ArchiveFormat.Rar,
        ArchiveFormat.Rar5,
        ArchiveFormat.Split,
        ArchiveFormat.Nsis,
        ArchiveFormat.Arj,
        ArchiveFormat.Lzh,
        ArchiveFormat.Dmg,
        ArchiveFormat.Iso,
        ArchiveFormat.Cab,
    };

    public static IArchiveReader OpenReader(string path, string? password = null,
        NameEncodingMode encoding = NameEncodingMode.Auto)
    {
        if (!File.Exists(path)) throw new ArchiveException($"文件不存在：{path}");

        var format = FormatDetector.DetectBySignature(path);
        if (format == ArchiveFormat.Unknown) format = FormatDetector.GuessByExtension(path);

        // The first chunk of a volume set carries the container signature, so the
        // extension has to win here or the reader would only ever see chunk one.
        if (IsVolumeSet(path)) format = ArchiveFormat.Split;

        if (SevenZipPreferred.Contains(format))
        {
            try
            {
                return SevenZipReader.Open(path, password, encoding);
            }
            catch (ArchiveException) when (!string.IsNullOrEmpty(password))
            {
                throw;
            }
            catch
            {
                // fall through to libarchive
            }
        }

        try
        {
            return LibArchiveReader.Open(path, password, encoding);
        }
        catch (Exception libEx)
        {
            try
            {
                return SevenZipReader.Open(path, password, encoding);
            }
            catch
            {
                throw libEx is ArchiveException ? libEx : new ArchiveException(libEx.Message);
            }
        }
    }

    public static void CreateArchive(string outputPath, IReadOnlyList<string> sources, CreateOptions options,
        IProgress<OperationProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        // 7-Zip SDK owns .7z creation; libarchive handles ZIP and the TAR family.
        if (options.Format == ArchiveFormat.SevenZip)
        {
            SevenZipWriter.Create(outputPath, sources, options, progress, cancellationToken);
        }
        else if (LibArchiveWriter.Supports(options.Format))
        {
            LibArchiveWriter.Create(outputPath, sources, options, progress, cancellationToken);
        }
        else
        {
            throw new ArchiveException($"暂不支持创建 {FormatDetector.DisplayName(options.Format)} 格式。");
        }
    }

    /// <summary>True when the path looks like a numeric volume chunk and the next chunk exists.</summary>
    private static bool IsVolumeSet(string path)
    {
        var extension = Path.GetExtension(path);
        if (extension.Length != 4 || extension[0] != '.') return false;
        if (!int.TryParse(extension.AsSpan(1), out var number) || number < 1) return false;

        var next = Path.Combine(Path.GetDirectoryName(path) ?? string.Empty,
            Path.GetFileNameWithoutExtension(path) + $".{number + 1:000}");
        return File.Exists(next);
    }

    /// <summary>Picks a sensible default output path next to the archive.</summary>
    public static string SuggestExtractPath(string archivePath)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(archivePath)) ?? Environment.CurrentDirectory;
        var name = Path.GetFileName(archivePath);
        foreach (var ext in new[] { ".tar.gz", ".tar.bz2", ".tar.xz", ".tar.zst", ".7z", ".zip", ".rar", ".tar", ".gz", ".bz2", ".xz", ".zst", ".cab", ".iso" })
        {
            if (name.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
            {
                name = name[..^ext.Length];
                break;
            }
        }
        return Path.Combine(dir, string.IsNullOrWhiteSpace(name) ? "archive" : name);
    }
}
