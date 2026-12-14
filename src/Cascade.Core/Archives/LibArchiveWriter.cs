using System.Runtime.InteropServices;
using System.Text;
using Cascade.Core.Models;

namespace Cascade.Core.Archives;

/// <summary>Archive creation through libarchive (ZIP, TAR and every TAR compressor wrapper).</summary>
public static class LibArchiveWriter
{
    private const string Lib = "archive.dll";
    private const int Ok = 0;
    private const int Eof = 1;
    private const int AeIfReg = 0x8000;
    private const int AeIfDir = 0x4000;

    public static bool Supports(ArchiveFormat format) => format is
        ArchiveFormat.Zip or ArchiveFormat.Tar or ArchiveFormat.GZip or
        ArchiveFormat.BZip2 or ArchiveFormat.Xz or ArchiveFormat.Zstd;

    public static void Create(string outputPath, IReadOnlyList<string> sources, CreateOptions options,
        IProgress<OperationProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        if (!Supports(options.Format))
            throw new ArchiveException($"libarchive 不支持创建 {FormatDetector.DisplayName(options.Format)}。");

        var files = Collect(sources, outputPath);
        if (files.Count == 0) throw new ArchiveException("没有可压缩的文件。");

        var fullOutput = Path.GetFullPath(outputPath);
        var parent = Path.GetDirectoryName(fullOutput);
        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

        IntPtr archive = Write.archive_write_new();
        if (archive == IntPtr.Zero) throw new ArchiveException("libarchive 初始化失败。");

        try
        {
            var exported = FormatDetector.DisplayName(options.Format);
            switch (options.Format)
            {
                case ArchiveFormat.Zip:
                    Write.archive_write_set_format_zip(archive);
                    break;
                default:
                    Write.archive_write_set_format_pax_restricted(archive);
                    break;
            }

            switch (options.Format)
            {
                case ArchiveFormat.GZip: Write.archive_write_add_filter_gzip(archive); break;
                case ArchiveFormat.BZip2: Write.archive_write_add_filter_bzip2(archive); break;
                case ArchiveFormat.Xz: Write.archive_write_add_filter_xz(archive); break;
                case ArchiveFormat.Zstd: Write.archive_write_add_filter_zstd(archive); break;
                default: Write.archive_write_add_filter_none(archive); break;
            }

            if (!string.IsNullOrEmpty(options.Password))
            {
                Write.archive_write_set_passphrase(archive, options.Password);
                if (options.Format == ArchiveFormat.Zip)
                {
                    Write.archive_write_set_options(archive, options.EncryptFileNames ? "zip:encryption=aes256" : "zip:encryption=zipcrypt");
                }
            }

            if (Write.archive_write_open_filename_w(archive, fullOutput) != Ok)
            {
                throw new ArchiveException($"无法创建输出文件：{Error(archive)}");
            }

            long total = files.Sum(f => f.Size);
            long written = 0;
            var buffer = new byte[1 << 20];
            var lastReport = DateTime.MinValue;

            foreach (var f in files)
            {
                if (cancellationToken.IsCancellationRequested) throw new OperationCanceledException(cancellationToken);

                IntPtr entry = Write.archive_entry_new();
                try
                {
                    Write.archive_entry_set_pathname_utf8(entry, f.EntryName.Replace('\\', '/'));
                    Write.archive_entry_set_filetype(entry, AeIfReg);
                    Write.archive_entry_set_perm(entry, 0x81A4); // 0644
                    Write.archive_entry_set_size(entry, f.Size);
                    Write.archive_entry_set_mtime(entry, new DateTimeOffset(f.Modified).ToUnixTimeSeconds(), 0);

                    if (Write.archive_write_header(archive, entry) < Ok)
                    {
                        throw new ArchiveException($"写入条目头失败：{Error(archive)}");
                    }

                    using var input = new FileStream(f.SourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16);
                    long remaining = f.Size;
                    while (remaining > 0)
                    {
                        if (cancellationToken.IsCancellationRequested) throw new OperationCanceledException(cancellationToken);
                        int read = input.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
                        if (read <= 0) break;
                        Write.archive_write_data(archive, buffer, (nuint)read);
                        remaining -= read;
                        written += read;

                        var now = DateTime.UtcNow;
                        if ((now - lastReport).TotalMilliseconds > 80)
                        {
                            lastReport = now;
                            progress?.Report(new OperationProgress
                            {
                                Kind = OperationKind.Compress,
                                TotalBytes = total,
                                CompletedBytes = written,
                                TotalEntries = files.Count,
                                CurrentEntry = f.EntryName,
                            });
                        }
                    }
                }
                finally
                {
                    Write.archive_entry_free(entry);
                }
            }

            Write.archive_write_close(archive);
            progress?.Report(new OperationProgress
            {
                Kind = OperationKind.Compress,
                TotalBytes = total,
                CompletedBytes = total,
                TotalEntries = files.Count,
            });
        }
        finally
        {
            Write.archive_write_free(archive);
        }
    }

    private static string Error(IntPtr archive)
    {
        var ptr = Write.archive_error_string(archive);
        return ptr == IntPtr.Zero ? "unknown error" : (Marshal.PtrToStringUTF8(ptr) ?? "unknown error");
    }

    private sealed class SourceFile
    {
        public required string SourcePath { get; init; }
        public required string EntryName { get; init; }
        public long Size { get; init; }
        public DateTime Modified { get; init; }
    }

    private static List<SourceFile> Collect(IReadOnlyList<string> sources, string outputPath)
    {
        var list = new List<SourceFile>(128);
        var fullOutput = Path.GetFullPath(outputPath);

        foreach (var source in sources)
        {
            var full = Path.GetFullPath(source);
            if (string.Equals(full, fullOutput, StringComparison.OrdinalIgnoreCase)) continue;

            if (File.Exists(full))
            {
                var info = new FileInfo(full);
                list.Add(new SourceFile
                {
                    SourcePath = full,
                    EntryName = info.Name,
                    Size = info.Length,
                    Modified = info.LastWriteTime,
                });
            }
            else if (Directory.Exists(full))
            {
                var di = new DirectoryInfo(full);
                foreach (var f in di.EnumerateFiles("*", SearchOption.AllDirectories))
                {
                    if (string.Equals(f.FullName, fullOutput, StringComparison.OrdinalIgnoreCase)) continue;
                    if ((f.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    list.Add(new SourceFile
                    {
                        SourcePath = f.FullName,
                        EntryName = Path.GetRelativePath(di.Parent!.FullName, f.FullName),
                        Size = f.Length,
                        Modified = f.LastWriteTime,
                    });
                }
            }
        }
        return list;
    }

    private static class Write
    {
        [DllImport(Lib, ExactSpelling = true)] internal static extern IntPtr archive_write_new();
        [DllImport(Lib, ExactSpelling = true)] internal static extern int archive_write_set_format_zip(IntPtr a);
        [DllImport(Lib, ExactSpelling = true)] internal static extern int archive_write_set_format_pax_restricted(IntPtr a);
        [DllImport(Lib, ExactSpelling = true)] internal static extern int archive_write_add_filter_none(IntPtr a);
        [DllImport(Lib, ExactSpelling = true)] internal static extern int archive_write_add_filter_gzip(IntPtr a);
        [DllImport(Lib, ExactSpelling = true)] internal static extern int archive_write_add_filter_bzip2(IntPtr a);
        [DllImport(Lib, ExactSpelling = true)] internal static extern int archive_write_add_filter_xz(IntPtr a);
        [DllImport(Lib, ExactSpelling = true)] internal static extern int archive_write_add_filter_zstd(IntPtr a);
        [DllImport(Lib, ExactSpelling = true, CharSet = CharSet.Unicode)]
        internal static extern int archive_write_open_filename_w(IntPtr a, string filename);
        [DllImport(Lib, ExactSpelling = true)] internal static extern int archive_write_header(IntPtr a, IntPtr entry);
        [DllImport(Lib, ExactSpelling = true)] internal static extern nint archive_write_data(IntPtr a, byte[] buffer, nuint size);
        [DllImport(Lib, ExactSpelling = true)] internal static extern int archive_write_close(IntPtr a);
        [DllImport(Lib, ExactSpelling = true)] internal static extern int archive_write_free(IntPtr a);
        [DllImport(Lib, ExactSpelling = true, CharSet = CharSet.Ansi)]
        internal static extern int archive_write_set_options(IntPtr a, [MarshalAs(UnmanagedType.LPUTF8Str)] string options);
        [DllImport(Lib, ExactSpelling = true, CharSet = CharSet.Ansi)]
        internal static extern int archive_write_set_passphrase(IntPtr a, [MarshalAs(UnmanagedType.LPUTF8Str)] string passphrase);
        [DllImport(Lib, ExactSpelling = true)] internal static extern IntPtr archive_error_string(IntPtr a);
        [DllImport(Lib, ExactSpelling = true)] internal static extern IntPtr archive_entry_new();
        [DllImport(Lib, ExactSpelling = true)] internal static extern void archive_entry_free(IntPtr entry);
        [DllImport(Lib, ExactSpelling = true, CharSet = CharSet.Ansi)]
        internal static extern void archive_entry_set_pathname_utf8(IntPtr entry, [MarshalAs(UnmanagedType.LPUTF8Str)] string path);
        [DllImport(Lib, ExactSpelling = true)] internal static extern void archive_entry_set_filetype(IntPtr entry, uint type);
        [DllImport(Lib, ExactSpelling = true)] internal static extern void archive_entry_set_perm(IntPtr entry, uint perm);
        [DllImport(Lib, ExactSpelling = true)] internal static extern void archive_entry_set_size(IntPtr entry, long size);
        [DllImport(Lib, ExactSpelling = true)] internal static extern void archive_entry_set_mtime(IntPtr entry, long sec, long nsec);
    }
}
