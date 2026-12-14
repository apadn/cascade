using Cascade.Core.Archives;
using Cascade.Core.Models;

namespace Cascade.Tests;

internal static class FormatDetectorTests
{
    public static void Run()
    {
        Check.Section("格式识别 / FormatDetector");

        var dir = Path.Combine(Path.GetTempPath(), "cascade-fmt-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(dir);

        try
        {
            Check.That("按签名识别容器", () =>
            {
                Check.Equal(ArchiveFormat.Zip, Detect(dir, "a.bin", new byte[] { 0x50, 0x4B, 0x03, 0x04, 0x14, 0x00 }), "ZIP");
                Check.Equal(ArchiveFormat.SevenZip, Detect(dir, "b.bin", new byte[] { 0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C }), "7z");
                Check.Equal(ArchiveFormat.Rar, Detect(dir, "c.bin", new byte[] { 0x52, 0x61, 0x72, 0x21, 0x1A, 0x07, 0x00 }), "RAR");
                Check.Equal(ArchiveFormat.Rar5, Detect(dir, "d.bin", new byte[] { 0x52, 0x61, 0x72, 0x21, 0x1A, 0x07, 0x01, 0x00 }), "RAR5");
                Check.Equal(ArchiveFormat.GZip, Detect(dir, "e.bin", new byte[] { 0x1F, 0x8B, 0x08, 0x00 }), "GZip");
                Check.Equal(ArchiveFormat.BZip2, Detect(dir, "f.bin", new byte[] { 0x42, 0x5A, 0x68, 0x39 }), "BZip2");
                Check.Equal(ArchiveFormat.Xz, Detect(dir, "g.bin", new byte[] { 0xFD, 0x37, 0x7A, 0x58, 0x5A, 0x00 }), "XZ");
                Check.Equal(ArchiveFormat.Zstd, Detect(dir, "h.bin", new byte[] { 0x28, 0xB5, 0x2F, 0xFD, 0x00 }), "Zstandard");
                Check.Equal(ArchiveFormat.Cab, Detect(dir, "i.bin", new byte[] { 0x4D, 0x53, 0x43, 0x46, 0x00 }), "CAB");
                Check.Equal(ArchiveFormat.Arj, Detect(dir, "j.bin", new byte[] { 0x60, 0xEA, 0x00, 0x00 }), "ARJ");
            });

            Check.That("TAR 偏移签名", () =>
            {
                var buffer = new byte[1024];
                System.Text.Encoding.ASCII.GetBytes("ustar").CopyTo(buffer, 257);
                Check.Equal(ArchiveFormat.Tar, Detect(dir, "k.bin", buffer), "TAR");
            });

            Check.That("ISO 9660 主卷描述符", () =>
            {
                var buffer = new byte[0x8010];
                System.Text.Encoding.ASCII.GetBytes("CD001").CopyTo(buffer, 0x8001);
                Check.Equal(ArchiveFormat.Iso, Detect(dir, "l.iso", buffer), "ISO");
            });

            Check.That("未知内容不被误判", () =>
            {
                Check.Equal(ArchiveFormat.Unknown, Detect(dir, "m.bin", new byte[] { 0x00, 0x01, 0x02, 0x03, 0x04 }), "未知");
            });

            Check.That("按扩展名推断", () =>
            {
                Check.Equal(ArchiveFormat.SevenZip, FormatDetector.GuessByExtension("data.7z"), ".7z");
                Check.Equal(ArchiveFormat.Zip, FormatDetector.GuessByExtension("DATA.ZIP"), "大写扩展名");
                Check.Equal(ArchiveFormat.Zip, FormatDetector.GuessByExtension("report.docx"), ".docx 即 ZIP");
                Check.Equal(ArchiveFormat.GZip, FormatDetector.GuessByExtension("pkg.tar.gz"), ".tar.gz");
                Check.Equal(ArchiveFormat.Split, FormatDetector.GuessByExtension("movie.7z.001"), ".001 分卷");
                Check.Equal(ArchiveFormat.Unknown, FormatDetector.GuessByExtension("notes"), "无扩展名");
            });

            Check.That("显示名", () =>
            {
                Check.Equal("7z", FormatDetector.DisplayName(ArchiveFormat.SevenZip), "7z");
                Check.Equal("Zstandard", FormatDetector.DisplayName(ArchiveFormat.Zstd), "Zstandard");
                Check.Equal("ISO 9660", FormatDetector.DisplayName(ArchiveFormat.Iso), "ISO");
            });

            Check.That("可创建格式覆盖需求清单", () =>
            {
                foreach (var format in new[]
                         {
                             ArchiveFormat.Zip, ArchiveFormat.SevenZip, ArchiveFormat.Tar,
                             ArchiveFormat.GZip, ArchiveFormat.Xz, ArchiveFormat.Zstd,
                         })
                {
                    Check.True(FormatDetector.CreatableFormats.Contains(format), $"{format} 应可创建");
                }
            });
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static ArchiveFormat Detect(string dir, string name, byte[] content)
    {
        var path = Path.Combine(dir, name);
        File.WriteAllBytes(path, content);
        return FormatDetector.DetectBySignature(path);
    }
}
