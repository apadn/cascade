using Cascade.Core.Models;

namespace Cascade.Core.Archives;

/// <summary>Signature based format detection plus friendly names and extension mapping.</summary>
public static class FormatDetector
{
    private static readonly (string Ext, ArchiveFormat Format)[] ExtensionMap =
    {
        (".7z", ArchiveFormat.SevenZip),
        (".zip", ArchiveFormat.Zip),
        (".zipx", ArchiveFormat.Zip),
        (".jar", ArchiveFormat.Zip),
        (".apk", ArchiveFormat.Zip),
        (".docx", ArchiveFormat.Zip),
        (".xlsx", ArchiveFormat.Zip),
        (".pptx", ArchiveFormat.Zip),
        (".epub", ArchiveFormat.Zip),
        (".odt", ArchiveFormat.Zip),
        (".cbz", ArchiveFormat.Zip),
        (".rar", ArchiveFormat.Rar),
        (".r00", ArchiveFormat.Rar),
        (".tar", ArchiveFormat.Tar),
        (".tgz", ArchiveFormat.GZip),
        (".gz", ArchiveFormat.GZip),
        (".gzip", ArchiveFormat.GZip),
        (".bz2", ArchiveFormat.BZip2),
        (".tbz", ArchiveFormat.BZip2),
        (".tbz2", ArchiveFormat.BZip2),
        (".xz", ArchiveFormat.Xz),
        (".txz", ArchiveFormat.Xz),
        (".lzma", ArchiveFormat.Lzma),
        (".zst", ArchiveFormat.Zstd),
        (".zstd", ArchiveFormat.Zstd),
        (".cab", ArchiveFormat.Cab),
        (".iso", ArchiveFormat.Iso),
        (".img", ArchiveFormat.Iso),
        (".arj", ArchiveFormat.Arj),
        (".lzh", ArchiveFormat.Lzh),
        (".lha", ArchiveFormat.Lzh),
        (".wim", ArchiveFormat.Wim),
        (".001", ArchiveFormat.Split),
        (".dmg", ArchiveFormat.Dmg),
        (".exe", ArchiveFormat.Nsis),
    };

    private static readonly Dictionary<ArchiveFormat, string> Names = new()
    {
        [ArchiveFormat.Zip] = "ZIP",
        [ArchiveFormat.SevenZip] = "7z",
        [ArchiveFormat.Rar] = "RAR",
        [ArchiveFormat.Rar5] = "RAR5",
        [ArchiveFormat.Tar] = "TAR",
        [ArchiveFormat.GZip] = "GZip",
        [ArchiveFormat.BZip2] = "BZip2",
        [ArchiveFormat.Xz] = "XZ",
        [ArchiveFormat.Zstd] = "Zstandard",
        [ArchiveFormat.Cab] = "CAB",
        [ArchiveFormat.Iso] = "ISO 9660",
        [ArchiveFormat.Lzma] = "LZMA",
        [ArchiveFormat.Arj] = "ARJ",
        [ArchiveFormat.Lzh] = "LZH",
        [ArchiveFormat.Wim] = "WIM",
        [ArchiveFormat.Split] = "Split",
        [ArchiveFormat.Dmg] = "DMG",
        [ArchiveFormat.Nsis] = "Installer",
        [ArchiveFormat.Unknown] = "Unknown",
    };

    public static string DisplayName(ArchiveFormat format) =>
        Names.TryGetValue(format, out var name) ? name : format.ToString();

    /// <summary>Formats Cascade can create.</summary>
    public static IReadOnlyList<ArchiveFormat> CreatableFormats { get; } = new[]
    {
        ArchiveFormat.SevenZip, ArchiveFormat.Zip, ArchiveFormat.Tar,
        ArchiveFormat.GZip, ArchiveFormat.BZip2, ArchiveFormat.Xz, ArchiveFormat.Zstd,
    };

    public static ArchiveFormat GuessByExtension(string filePath)
    {
        var name = Path.GetFileName(filePath).ToLowerInvariant();
        foreach (var (ext, format) in ExtensionMap)
        {
            if (name.EndsWith(ext, StringComparison.Ordinal)) return format;
        }
        return ArchiveFormat.Unknown;
    }

    /// <summary>Reads the first bytes of a file and identifies the container format.</summary>
    public static ArchiveFormat DetectBySignature(string filePath)
    {
        try
        {
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            Span<byte> header = stackalloc byte[512];
            int read = fs.Read(header);
            if (read < 4) return ArchiveFormat.Unknown;

            if (header[0] == 0x50 && header[1] == 0x4B &&
                ((header[2] == 0x03 && header[3] == 0x04) || (header[2] == 0x05 && header[3] == 0x06) || (header[2] == 0x07 && header[3] == 0x08)))
                return ArchiveFormat.Zip;

            if (header[0] == 0x37 && header[1] == 0x7A && header[2] == 0xBC && header[3] == 0xAF)
                return ArchiveFormat.SevenZip;

            if (header[0] == 0x52 && header[1] == 0x61 && header[2] == 0x72 && header[3] == 0x21)
            {
                if (read > 7 && header[6] == 0x01) return ArchiveFormat.Rar5;
                return ArchiveFormat.Rar;
            }

            if (header[0] == 0x1F && header[1] == 0x8B) return ArchiveFormat.GZip;
            if (header[0] == 0x42 && header[1] == 0x5A && header[2] == 0x68) return ArchiveFormat.BZip2;
            if (header[0] == 0xFD && header[1] == 0x37 && header[2] == 0x7A && header[3] == 0x58) return ArchiveFormat.Xz;
            if (header[0] == 0x28 && header[1] == 0xB5 && header[2] == 0x2F && header[3] == 0xFD) return ArchiveFormat.Zstd;
            if (header[0] == 0x4D && header[1] == 0x53 && header[2] == 0x43 && header[3] == 0x46) return ArchiveFormat.Cab;
            if (header[0] == 0x5D && header[1] == 0x00 && header[2] == 0x00) return ArchiveFormat.Lzma;
            if (header[0] == 0x60 && header[1] == 0xEA) return ArchiveFormat.Arj;

            if (read > 262 && header[257] == 0x75 && header[258] == 0x73 && header[259] == 0x74 &&
                header[260] == 0x61 && header[261] == 0x72)
                return ArchiveFormat.Tar;

            // ISO 9660: "CD001" at 0x8001
            if (fs.Length > 0x8006)
            {
                fs.Position = 0x8001;
                Span<byte> iso = stackalloc byte[5];
                if (fs.Read(iso) == 5 && iso[0] == 0x43 && iso[1] == 0x44 && iso[2] == 0x30 && iso[3] == 0x30 && iso[4] == 0x31)
                    return ArchiveFormat.Iso;
            }
        }
        catch
        {
            // unreadable file - fall through
        }
        return ArchiveFormat.Unknown;
    }

    /// <summary>Matches a file name against an open-dialog filter string.</summary>
    public const string OpenDialogExtensions =
        ".7z;.zip;.rar;.tar;.gz;.tgz;.bz2;.xz;.zst;.cab;.iso;.lzma;.arj;.lzh;.001;.wim;.jar;.apk;.docx;.xlsx;.pptx;.epub";
}
