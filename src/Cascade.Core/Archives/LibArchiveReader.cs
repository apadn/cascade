using System.Runtime.InteropServices;
using System.Text;
using Cascade.Core.Models;
using Cascade.Core.Safety;

namespace Cascade.Core.Archives;

/// <summary>
/// libarchive (archive.dll) backend. Handles TAR and its compressor wrappers, ZIP,
/// ISO, CAB, CPIO, AR, XAR, LHA and read-only 7z, with streaming extraction that
/// scales to very large archives.
/// </summary>
public sealed class LibArchiveReader : IArchiveReader
{
    private const string Lib = "archive.dll";
    private const int Ok = 0;
    private const int Eof = 1;

    private IntPtr _archive;
    private bool _disposed;

    public string FilePath { get; private set; } = string.Empty;
    public ArchiveFormat Format { get; private set; }
    public IReadOnlyList<ArchiveEntry> Entries => _entries;
    public bool IsSolid { get; private set; }
    public bool HasEncryptedEntries { get; private set; }
    public bool HeaderIsEncrypted { get; private set; }
    public string? Comment { get; private set; }
    public string EngineName => "libarchive";

    private readonly List<ArchiveEntry> _entries = new();
    private string? _password;

    /// <summary>
    /// libarchive keeps one cursor per handle and ReadEntry rewinds it, so concurrent reads
    /// (a selection change landing on top of a preview request) would corrupt the handle.
    /// </summary>
    private readonly object _gate = new();

    public static LibArchiveReader Open(string path, string? password = null, NameEncodingMode encoding = NameEncodingMode.Auto)
    {
        var reader = new LibArchiveReader();
        try
        {
            reader.OpenCore(path, password, encoding);
            return reader;
        }
        catch
        {
            reader.Dispose();
            throw;
        }
    }

    private void OpenCore(string path, string? password, NameEncodingMode encoding)
    {
        FilePath = Path.GetFullPath(path);
        _password = password;
        _encoding = encoding;
        _archive = CreateHandle();

        Format = FormatDetector.DetectBySignature(FilePath);
        if (Format == ArchiveFormat.Unknown) Format = FormatDetector.GuessByExtension(FilePath);

        LoadEntries();
        if (HasEncryptedEntries || Native.archive_read_has_encrypted_entries(_archive) > 0)
        {
            HasEncryptedEntries = Native.archive_read_has_encrypted_entries(_archive) > 0 || HasEncryptedEntries;
        }
    }

    private NameEncodingMode _encoding = NameEncodingMode.Auto;

    private IntPtr CreateHandle()
    {
        var handle = Native.archive_read_new();
        if (handle == IntPtr.Zero) throw new ArchiveException("libarchive 初始化失败。");

        Native.archive_read_support_filter_all(handle);
        Native.archive_read_support_format_all(handle);

        var hdrCharset = _encoding switch
        {
            NameEncodingMode.Gb18030 => "hdrcharset=GB18030",
            NameEncodingMode.Big5 => "hdrcharset=BIG5",
            NameEncodingMode.ShiftJis => "hdrcharset=CP932",
            NameEncodingMode.Cp437 => "hdrcharset=CP437",
            NameEncodingMode.Cp866 => "hdrcharset=CP866",
            NameEncodingMode.Utf8 => "hdrcharset=UTF-8",
            _ => null,
        };
        if (hdrCharset != null) Native.archive_read_set_options(handle, hdrCharset);

        if (!string.IsNullOrEmpty(_password)) Native.archive_read_add_passphrase(handle, _password);

        int rc = Native.archive_read_open_filename_w(handle, FilePath, (nuint)(1 << 20));
        if (rc != Ok)
        {
            var message = Native.archive_error_string(handle);
            var text = message == IntPtr.Zero ? "unknown error" : (Marshal.PtrToStringUTF8(message) ?? "unknown error");
            Native.archive_read_free(handle);
            throw new ArchiveException($"libarchive 无法打开文件：{text}");
        }
        return handle;
    }

    private string ErrorText()
    {
        var ptr = Native.archive_error_string(_archive);
        return ptr == IntPtr.Zero ? "unknown error" : (Marshal.PtrToStringUTF8(ptr) ?? "unknown error");
    }

    private void LoadEntries()
    {
        while (true)
        {
            IntPtr entry;
            int rc = Native.archive_read_next_header(_archive, out entry);
            if (rc == Eof) break;
            if (rc < Ok) throw new ArchiveException($"读取目录失败：{ErrorText()}");

            var path = ReadPath(entry);
            if (string.IsNullOrEmpty(path)) { Native.archive_read_data_skip(_archive); continue; }

            uint fileType = Native.archive_entry_filetype(entry);
            bool isDir = fileType == 0x4000 || path.EndsWith('/') || path.EndsWith('\\');
            long size = Native.archive_entry_size(entry);

            _entries.Add(new ArchiveEntry
            {
                Index = (uint)_entries.Count,
                Path = path,
                IsDirectory = isDir,
                Size = isDir ? 0 : Math.Max(0, size),
                PackedSize = 0,
                Modified = FromUnix(Native.archive_entry_mtime(entry)),
                IsEncrypted = Native.archive_entry_is_encrypted(entry) == 1,
                Attributes = Native.archive_entry_mode(entry),
                LinkTarget = ReadSymlink(entry),
            });

            if (_entries[^1].IsEncrypted) HasEncryptedEntries = true;
            Native.archive_read_data_skip(_archive);
        }

        _byPath = new Dictionary<string, ArchiveEntry>(_entries.Count, StringComparer.Ordinal);
        foreach (var e in _entries)
        {
            _byPath.TryAdd(e.Path, e);
        }
    }

    private Dictionary<string, ArchiveEntry> _byPath = new(StringComparer.Ordinal);

    private static string? ReadSymlink(IntPtr entry)
    {
        var ptr = Native.archive_entry_symlink_utf8(entry);
        if (ptr == IntPtr.Zero) ptr = Native.archive_entry_symlink(entry);
        return ptr == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(ptr);
    }

    private static string? ReadPath(IntPtr entry)
    {
        var ptr = Native.archive_entry_pathname_utf8(entry);
        if (ptr == IntPtr.Zero) ptr = Native.archive_entry_pathname(entry);
        if (ptr == IntPtr.Zero) return null;
        var raw = Marshal.PtrToStringUTF8(ptr);
        if (string.IsNullOrEmpty(raw)) return null;
        // normalise "dir//" and "./dir" artefacts produced by some writers
        while (raw.Contains("//", StringComparison.Ordinal)) raw = raw.Replace("//", "/");
        if (raw.StartsWith("./", StringComparison.Ordinal)) raw = raw[2..];
        return raw;
    }

    private static DateTime? FromUnix(long seconds)
    {
        if (seconds <= 0) return null;
        try { return DateTimeOffset.FromUnixTimeSeconds(seconds).LocalDateTime; }
        catch { return null; }
    }

    public ArchiveInfo CreateInfo()
    {
        long total = 0, files = 0, dirs = 0;
        foreach (var e in _entries)
        {
            if (e.IsDirectory) dirs++;
            else { files++; total += e.Size; }
        }

        return new ArchiveInfo
        {
            FilePath = FilePath,
            Format = Format,
            FormatDisplayName = FormatDetector.DisplayName(Format),
            HasEncryptedEntries = HasEncryptedEntries,
            TotalSize = total,
            TotalPackedSize = new FileInfo(FilePath).Length,
            PhysicalSize = new FileInfo(FilePath).Length,
            ArchiveFileSize = new FileInfo(FilePath).Length,
            EntryCount = _entries.Count,
            FileCount = files,
            DirectoryCount = dirs,
            EngineName = EngineName,
            IsSolid = Format is ArchiveFormat.SevenZip or ArchiveFormat.Rar or ArchiveFormat.Rar5,
        };
    }

    public ExtractResult Extract(IReadOnlyList<uint> indices, ExtractOptions options,
        IProgress<OperationProgress>? progress = null, CancellationToken cancellationToken = default)
        => Run(indices, options, progress, cancellationToken, testMode: false);

    public ExtractResult Test(IReadOnlyList<uint> indices,
        IProgress<OperationProgress>? progress = null, CancellationToken cancellationToken = default)
        => Run(indices, new ExtractOptions { Destination = Path.GetTempPath() }, progress, cancellationToken, testMode: true);

    private ExtractResult Run(IReadOnlyList<uint> indices, ExtractOptions options,
        IProgress<OperationProgress>? progress, CancellationToken ct, bool testMode)
    {
        var result = new ExtractResult();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var selected = new HashSet<uint>(indices);

        var root = options.Destination;
        if (!testMode)
        {
            if (options.ExtractToSubfolder)
                root = Path.Combine(root, Path.GetFileNameWithoutExtension(FilePath));
            Directory.CreateDirectory(root);
            root = Path.GetFullPath(root);
        }

        long totalBytes = _entries.Where(e => selected.Contains(e.Index) && !e.IsDirectory).Sum(e => e.Size);
        long completed = 0;
        var lastReport = DateTime.MinValue;
        var buffer = new byte[1 << 20];

        // libarchive streams, so entries are consumed in order: reopen when selection starts late.
        EnsurePositionedAtStart();

        try
        {
            while (true)
            {
                IntPtr entry;
                int rc = Native.archive_read_next_header(_archive, out entry);
                if (rc == Eof) break;
                if (rc < Ok)
                {
                    result.Errors.Add($"读取失败：{ErrorText()}");
                    break;
                }

                var path = ReadPath(entry);
                uint fileType = Native.archive_entry_filetype(entry);
                bool isDir = fileType == 0x4000 || (path != null && (path.EndsWith('/') || path.EndsWith('\\')));
                var index = (uint)_entries.Count;

                var match = path != null && _byPath.TryGetValue(path, out var found) ? found : null;
                uint entryIndex = match?.Index ?? uint.MaxValue;
                bool want = entryIndex == uint.MaxValue || selected.Contains(entryIndex);

                if (!want || path == null)
                {
                    Native.archive_read_data_skip(_archive);
                    continue;
                }

                if (ct.IsCancellationRequested) { result.Cancelled = true; break; }

                var relative = PathGuard.SanitizeRelative(path, out bool dangerous);
                string? target = null;
                if (!testMode)
                {
                    if (dangerous) result.Dangerous++;
                    if (options.PathPolicy == PathTraversalPolicy.Abort && dangerous)
                    {
                        result.Errors.Add($"检测到危险路径，已中止：{path}");
                        result.Cancelled = true;
                        break;
                    }
                    if (relative != null)
                    {
                        target = PathGuard.Combine(root, relative, out dangerous);
                        if (dangerous) { result.Dangerous++; target = null; }
                    }
                    if (target == null) { result.Skipped++; Native.archive_read_data_skip(_archive); continue; }

                    if (isDir)
                    {
                        Directory.CreateDirectory(target);
                        result.Succeeded++;
                        Native.archive_read_data_skip(_archive);
                        continue;
                    }
                }

                string? linkTarget = ReadSymlink(entry);
                if (!testMode && linkTarget != null && !options.AllowSymbolicLinks)
                {
                    result.Skipped++;
                    Native.archive_read_data_skip(_archive);
                    continue;
                }

                long entrySize = Native.archive_entry_size(entry);
                long written = 0;
                Stream? output = null;

                if (!testMode && target != null)
                {
                    var parent = Path.GetDirectoryName(target);
                    if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

                    var finalPath = target;
                    if (File.Exists(finalPath))
                    {
                        switch (options.Overwrite)
                        {
                            case OverwriteMode.Skip:
                                result.Skipped++;
                                Native.archive_read_data_skip(_archive);
                                continue;
                            case OverwriteMode.Rename:
                                finalPath = PathGuard.MakeUnique(finalPath);
                                break;
                        }
                    }
                    try
                    {
                        output = new FileStream(finalPath, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 17, false);
                    }
                    catch (Exception ex)
                    {
                        result.Failed++;
                        result.Errors.Add($"{path}: {ex.Message}");
                        Native.archive_read_data_skip(_archive);
                        continue;
                    }
                }

                try
                {
                    while (true)
                    {
                        if (ct.IsCancellationRequested) { result.Cancelled = true; break; }
                        IntPtr block;
                        nuint size;
                        long offset;
                        int dr = Native.archive_read_data_block(_archive, out block, out size, out offset);
                        if (dr == Eof) break;
                        if (dr < Ok)
                        {
                            result.Errors.Add($"{path}: {ErrorText()}");
                            break;
                        }
                        int len = (int)size;
                        if (len <= 0) continue;

                        if (output != null)
                        {
                            int copied = 0;
                            while (copied < len)
                            {
                                int chunk = Math.Min(buffer.Length, len - copied);
                                Marshal.Copy(block + copied, buffer, 0, chunk);
                                output.Write(buffer, 0, chunk);
                                copied += chunk;
                            }
                        }
                        written += len;
                        completed += len;

                        if (options.MaxTotalBytes > 0 && completed > options.MaxTotalBytes)
                        {
                            result.Errors.Add("已达到解压大小上限，操作已停止（疑似压缩炸弹）。");
                            result.Cancelled = true;
                            break;
                        }

                        if (options.MaxCompressionRatio > 0)
                        {
                            var consumed = Native.archive_filter_bytes(_archive, -1);
                            if (BombGuard.Exceeded(completed, consumed, options.MaxCompressionRatio))
                            {
                                result.Errors.Add($"压缩比超过 {options.MaxCompressionRatio}:1 的安全阈值，已按疑似压缩炸弹中止。");
                                result.Cancelled = true;
                                break;
                            }
                        }

                        var now = DateTime.UtcNow;
                        if ((now - lastReport).TotalMilliseconds > 90)
                        {
                            lastReport = now;
                            progress?.Report(new OperationProgress
                            {
                                Kind = OperationKind.Extract,
                                TotalBytes = totalBytes,
                                CompletedBytes = completed,
                                TotalEntries = selected.Count,
                                CompletedEntries = result.Succeeded,
                                CurrentEntry = path,
                            });
                        }
                    }
                }
                finally
                {
                    output?.Dispose();
                }

                if (output != null && match?.Modified != null)
                {
                    try { File.SetLastWriteTime(target!, match.Modified.Value); } catch { /* ignore */ }
                }

                if (result.Cancelled) break;
                result.Succeeded++;
                if (!testMode) result.BytesWritten += written;
            }
        }
        finally
        {
            result.Elapsed = sw.Elapsed;
            progress?.Report(new OperationProgress
            {
                Kind = testMode ? OperationKind.Test : OperationKind.Extract,
                TotalBytes = totalBytes,
                CompletedBytes = completed,
                TotalEntries = selected.Count,
                CompletedEntries = result.Succeeded,
            });
        }

        return result;
    }

    private void EnsurePositionedAtStart()
    {
        // libarchive cannot reopen a closed handle: rebuild it from scratch.
        if (_archive != IntPtr.Zero)
        {
            Native.archive_read_free(_archive);
            _archive = IntPtr.Zero;
        }
        _archive = CreateHandle();
    }

    public byte[]? ReadEntry(uint index, int maxBytes, string? password = null)
    {
        lock (_gate)
        {
            return ReadEntryCore(index, maxBytes);
        }
    }

    private byte[]? ReadEntryCore(uint index, int maxBytes)
    {
        try
        {
            var target = _entries.FirstOrDefault(e => e.Index == index);
            if (target == null) return null;

            var buffer = new MemoryStream();
            EnsurePositionedAtStart();
            while (true)
            {
                IntPtr entry;
                int rc = Native.archive_read_next_header(_archive, out entry);
                if (rc == Eof) break;
                if (rc < Ok) break;

                var path = ReadPath(entry);
                if (!string.Equals(path, target.Path, StringComparison.Ordinal))
                {
                    Native.archive_read_data_skip(_archive);
                    continue;
                }

                var chunk = new byte[1 << 16];
                while (true)
                {
                    IntPtr block;
                    nuint size;
                    long offset;
                    int dr = Native.archive_read_data_block(_archive, out block, out size, out offset);
                    if (dr == Eof) break;
                    if (dr < Ok) break;
                    int len = (int)Math.Min(size, (nuint)(maxBytes - buffer.Length));
                    if (len <= 0) break;
                    Marshal.Copy(block, chunk, 0, len);
                    buffer.Write(chunk, 0, len);
                    if (buffer.Length >= maxBytes) break;
                }
                break;
            }
            return buffer.ToArray();
        }
        catch
        {
            return null;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_archive != IntPtr.Zero)
        {
            try { Native.archive_read_free(_archive); } catch { /* ignore */ }
            _archive = IntPtr.Zero;
        }
    }

    internal static class Native
    {
        [DllImport(Lib, ExactSpelling = true)] internal static extern IntPtr archive_read_new();
        [DllImport(Lib, ExactSpelling = true)] internal static extern int archive_read_support_filter_all(IntPtr a);
        [DllImport(Lib, ExactSpelling = true)] internal static extern int archive_read_support_format_all(IntPtr a);
        [DllImport(Lib, ExactSpelling = true, CharSet = CharSet.Unicode)]
        internal static extern int archive_read_open_filename_w(IntPtr a, string filename, nuint blockSize);
        [DllImport(Lib, ExactSpelling = true)] internal static extern int archive_read_next_header(IntPtr a, out IntPtr entry);
        [DllImport(Lib, ExactSpelling = true)] internal static extern int archive_read_data_block(IntPtr a, out IntPtr buffer, out nuint size, out long offset);
        [DllImport(Lib, ExactSpelling = true)] internal static extern int archive_read_data_skip(IntPtr a);
        [DllImport(Lib, ExactSpelling = true)] internal static extern long archive_filter_bytes(IntPtr a, int filterIndex);
        [DllImport(Lib, ExactSpelling = true)] internal static extern int archive_read_free(IntPtr a);
        [DllImport(Lib, ExactSpelling = true)] internal static extern int archive_read_close(IntPtr a);
        [DllImport(Lib, ExactSpelling = true)] internal static extern IntPtr archive_error_string(IntPtr a);
        [DllImport(Lib, ExactSpelling = true, CharSet = CharSet.Ansi, BestFitMapping = false)]
        internal static extern int archive_read_add_passphrase(IntPtr a, [MarshalAs(UnmanagedType.LPUTF8Str)] string password);
        [DllImport(Lib, ExactSpelling = true, CharSet = CharSet.Ansi, BestFitMapping = false)]
        internal static extern int archive_read_set_options(IntPtr a, [MarshalAs(UnmanagedType.LPUTF8Str)] string options);
        [DllImport(Lib, ExactSpelling = true)] internal static extern int archive_read_has_encrypted_entries(IntPtr a);
        [DllImport(Lib, ExactSpelling = true)] internal static extern IntPtr archive_entry_pathname(IntPtr entry);
        [DllImport(Lib, ExactSpelling = true)] internal static extern IntPtr archive_entry_pathname_utf8(IntPtr entry);
        [DllImport(Lib, ExactSpelling = true)] internal static extern long archive_entry_size(IntPtr entry);
        [DllImport(Lib, ExactSpelling = true)] internal static extern long archive_entry_mtime(IntPtr entry);
        [DllImport(Lib, ExactSpelling = true)] internal static extern uint archive_entry_mode(IntPtr entry);
        [DllImport(Lib, ExactSpelling = true)] internal static extern uint archive_entry_filetype(IntPtr entry);
        [DllImport(Lib, ExactSpelling = true)] internal static extern IntPtr archive_entry_symlink(IntPtr entry);
        [DllImport(Lib, ExactSpelling = true)] internal static extern IntPtr archive_entry_symlink_utf8(IntPtr entry);
        [DllImport(Lib, ExactSpelling = true)] internal static extern int archive_entry_is_encrypted(IntPtr entry);
    }
}
