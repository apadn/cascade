using Cascade.Core.Interop;
using Cascade.Core.Models;
using Cascade.Core.Safety;

namespace Cascade.Core.Archives;

/// <summary>
/// Archive reader built directly on the 7-Zip SDK (7z.dll) in-process COM handlers.
/// Handles 7z, ZIP, RAR/RAR5, TAR, GZIP, BZIP2, XZ, CAB, ISO and more, including
/// AES encrypted archives, split volumes and solid blocks.
/// </summary>
public sealed unsafe class SevenZipReader : IArchiveReader
{
    private static readonly (Guid Clsid, ArchiveFormat Format)[] Handlers =
    {
        (WellKnown.ClsidFormat7z, ArchiveFormat.SevenZip),
        (WellKnown.ClsidFormatRar5, ArchiveFormat.Rar5),
        (WellKnown.ClsidFormatRar, ArchiveFormat.Rar),
        (WellKnown.ClsidFormatZip, ArchiveFormat.Zip),
        (WellKnown.ClsidFormatTar, ArchiveFormat.Tar),
        (WellKnown.ClsidFormatGZip, ArchiveFormat.GZip),
        (WellKnown.ClsidFormatBZip2, ArchiveFormat.BZip2),
        (WellKnown.ClsidFormatXz, ArchiveFormat.Xz),
        (WellKnown.ClsidFormatCab, ArchiveFormat.Cab),
        (WellKnown.ClsidFormatIso, ArchiveFormat.Iso),
        (WellKnown.ClsidFormatZstd, ArchiveFormat.Zstd),
        (WellKnown.ClsidFormatLzma, ArchiveFormat.Lzma),
        (WellKnown.ClsidFormatSplit, ArchiveFormat.Split),
        (WellKnown.ClsidFormatArj, ArchiveFormat.Arj),
        (WellKnown.ClsidFormatLzh, ArchiveFormat.Lzh),
        (WellKnown.ClsidFormatNsis, ArchiveFormat.Nsis),
        (WellKnown.ClsidFormatDmg, ArchiveFormat.Dmg),
    };

    private readonly List<ArchiveEntry> _entries = new();
    private readonly List<ArchiveEntry> _emptyDirs = new();
    private Stream _file = null!;
    private InStreamCom _inStream = null!;
    private void* _archive;
    private bool _disposed;

    public string FilePath { get; private set; } = string.Empty;
    public ArchiveFormat Format { get; private set; } = ArchiveFormat.Unknown;
    public IReadOnlyList<ArchiveEntry> Entries => _entries;
    public bool IsSolid { get; private set; }
    public bool HasEncryptedEntries { get; private set; }
    public bool HeaderIsEncrypted { get; private set; }
    public string? Comment { get; private set; }
    public string EngineName => "7-Zip SDK";
    public string? OpenedPassword { get; private set; }

    public static SevenZipReader Open(string path, string? password = null, NameEncodingMode encoding = NameEncodingMode.Auto)
    {
        var reader = new SevenZipReader();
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
        _file = (Stream?)VolumeSetStream.TryOpen(FilePath)
                ?? new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16, FileOptions.RandomAccess);

        var hint = FormatDetector.GuessByExtension(FilePath);
        var order = Handlers.AsEnumerable();
        if (hint != ArchiveFormat.Unknown)
        {
            order = Handlers.OrderBy(h => h.Format == hint ? 0 : 1);
        }

        int lastHr = 0;
        foreach (var (clsid, format) in order)
        {
            void* archive = null;
            try
            {
                archive = Native7z.Create(clsid, WellKnown.IidInArchive);
            }
            catch
            {
                continue;
            }

            var stream = new InStreamCom(_file);
            var openCallback = new OpenCallbackCom(new PasswordProbeHost(password));
            openCallback.EnablePassword(password);

            _file.Position = 0;
            int hr = ComCall.Open(archive, (void*)stream.Native, null, (void*)openCallback.Native);
            bool headerEncrypted = openCallback.PasswordRequested;
            openCallback.Dispose();
            if (hr == 0)
            {
                _archive = archive;
                _inStream = stream;
                Format = format;
                OpenedPassword = password;
                HeaderIsEncrypted = headerEncrypted;
                LoadEntries();
                LoadArchiveProperties();
                return;
            }

            lastHr = hr;
            stream.Dispose();
            ComCall.Release(archive);
        }

        throw new ArchiveException(DescribeOpenFailure(lastHr, password), lastHr);
    }

    private static string DescribeOpenFailure(int hr, string? password)
    {
        return hr switch
        {
            1 => string.IsNullOrEmpty(password)
                ? "无法打开压缩包：此文件已加密，请输入密码；也可能是不受支持或已损坏的格式。"
                : "密码错误，或压缩包已损坏。",
            2 => "无法打开压缩包：数据已损坏。",
            3 => "无法打开压缩包：不支持该方法或参数。",
            5 => "无法打开压缩包：内存不足。",
            unchecked((int)0x80070057) => "无法打开压缩包：参数无效。",
            _ => string.IsNullOrEmpty(password)
                ? $"无法打开压缩包（0x{hr:X8}）。文件可能已损坏、格式不受支持或需要密码。"
                : $"无法打开压缩包（0x{hr:X8}）。密码错误或文件已损坏。",
        };
    }

    private void LoadEntries()
    {
        uint count = 0;
        if (ComCall.GetNumberOfItems(_archive, &count) != 0) return;

        var embedded = new Dictionary<int, string>();
        _entries.Capacity = (int)count;
        _emptyDirs.Capacity = Math.Min((int)count, 256);

        for (uint i = 0; i < count; i++)
        {
            var isDir = GetBool(i, WellKnown.Pid.IsDir);
            var path = GetString(i, WellKnown.Pid.Path);
            if (string.IsNullOrEmpty(path)) continue;

            var entry = new ArchiveEntry
            {
                Index = i,
                Path = path,
                IsDirectory = isDir,
                Size = (long)GetUInt64(i, WellKnown.Pid.Size),
                PackedSize = (long)GetUInt64(i, WellKnown.Pid.PackedSize),
                Modified = GetTime(i, WellKnown.Pid.MTime),
                Created = GetTime(i, WellKnown.Pid.CTime),
                Accessed = GetTime(i, WellKnown.Pid.ATime),
                IsEncrypted = GetBool(i, WellKnown.Pid.Encrypted),
                Crc = GetUInt32(i, WellKnown.Pid.Crc),
                Attributes = GetUInt32(i, WellKnown.Pid.Attrib),
                Method = GetString(i, WellKnown.Pid.Method),
            };

            if (entry.IsEncrypted) HasEncryptedEntries = true;
            if (entry.IsDirectory) _emptyDirs.Add(entry);
            _entries.Add(entry);
        }

        foreach (var e in _entries)
        {
            if (e.IsEncrypted) { HasEncryptedEntries = true; break; }
        }
    }

    private void LoadArchiveProperties()
    {
        IsSolid = GetArchiveBool(WellKnown.Aid.Solid);
        if (GetArchiveBool(WellKnown.Aid.Encrypted)) HeaderIsEncrypted = true;
        Comment = GetArchiveString(WellKnown.Aid.Comment);
        if (string.IsNullOrWhiteSpace(Comment)) Comment = null;
    }

    public ArchiveInfo CreateInfo()
    {
        long total = 0, packed = 0, files = 0, dirs = 0;
        foreach (var e in _entries)
        {
            if (e.IsDirectory) dirs++;
            else
            {
                files++;
                total += e.Size;
                packed += e.PackedSize;
            }
        }

        return new ArchiveInfo
        {
            FilePath = FilePath,
            Format = Format,
            FormatDisplayName = FormatDetector.DisplayName(Format),
            IsSolid = IsSolid,
            HasEncryptedEntries = HasEncryptedEntries,
            IsEncryptedHeader = HeaderIsEncrypted,
            Comment = Comment,
            TotalSize = total,
            TotalPackedSize = packed,
            PhysicalSize = _file.Length,
            EntryCount = _entries.Count,
            FileCount = files,
            DirectoryCount = dirs,
            EngineName = EngineName,
            ArchiveFileSize = _file.Length,
        };
    }

    // ---------------- property helpers ----------------

    private string? GetString(uint index, uint propId)
    {
        PropVariant pv = PropVariant.Create();
        if (ComCall.GetProperty(_archive, index, propId, &pv) != 0) return null;
        var s = pv.AsString();
        pv.Clear();
        return s;
    }

    private ulong GetUInt64(uint index, uint propId)
    {
        PropVariant pv = PropVariant.Create();
        if (ComCall.GetProperty(_archive, index, propId, &pv) != 0) return 0;
        var v = pv.AsUInt64();
        pv.Clear();
        return v;
    }

    private uint GetUInt32(uint index, uint propId)
    {
        PropVariant pv = PropVariant.Create();
        if (ComCall.GetProperty(_archive, index, propId, &pv) != 0) return 0;
        var v = pv.AsUInt32();
        pv.Clear();
        return v;
    }

    private bool GetBool(uint index, uint propId)
    {
        PropVariant pv = PropVariant.Create();
        if (ComCall.GetProperty(_archive, index, propId, &pv) != 0) return false;
        var v = pv.AsBool();
        pv.Clear();
        return v;
    }

    private DateTime? GetTime(uint index, uint propId)
    {
        PropVariant pv = PropVariant.Create();
        if (ComCall.GetProperty(_archive, index, propId, &pv) != 0) return null;
        var t = pv.AsFileTime();
        pv.Clear();
        return t;
    }

    private string? GetArchiveString(uint propId)
    {
        PropVariant pv = PropVariant.Create();
        if (ComCall.GetArchiveProperty(_archive, propId, &pv) != 0) return null;
        var s = pv.AsString();
        pv.Clear();
        return s;
    }

    private bool GetArchiveBool(uint propId)
    {
        PropVariant pv = PropVariant.Create();
        if (ComCall.GetArchiveProperty(_archive, propId, &pv) != 0) return false;
        var v = pv.AsBool();
        pv.Clear();
        return v;
    }

    // ---------------- extraction ----------------

    public ExtractResult Extract(IReadOnlyList<uint> indices, ExtractOptions options,
        IProgress<OperationProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        var session = new ExtractSession(this, options, progress, cancellationToken);
        return session.Run(indices, testMode: false);
    }

    public ExtractResult Test(IReadOnlyList<uint> indices,
        IProgress<OperationProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        var session = new ExtractSession(this, new ExtractOptions { Destination = Path.GetTempPath() }, progress, cancellationToken);
        return session.Run(indices, testMode: true);
    }

    public byte[]? ReadEntry(uint index, int maxBytes, string? password = null)
    {
        try
        {
            var buffer = new MemoryStream();
            var host = new MemoryExtractHost(this, index, buffer, maxBytes);
            var callback = new ExtractCallbackCom(host);
            callback.EnablePassword(password ?? OpenedPassword);
            var openCallback = new OpenCallbackCom(host);
            openCallback.EnablePassword(password ?? OpenedPassword);

            var array = new uint[] { index };
            fixed (uint* p = array)
            {
                ComCall.Extract(_archive, p, 1, 0, (void*)callback.Native);
            }
            callback.FlushStreams();
            callback.Dispose();
            openCallback.Dispose();
            return buffer.Length == 0 ? Array.Empty<byte>() : buffer.ToArray();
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

        if (_archive != null)
        {
            try { ComCall.Close(_archive); } catch { /* ignore */ }
            ComCall.Release(_archive);
            _archive = null;
        }
        _inStream?.Dispose();
        _file?.Dispose();
    }

    // ---------------- helpers ----------------

    private sealed class PasswordProbeHost : IExtractHost
    {
        public PasswordProbeHost(string? password) => Password = password;
        public bool IsCancelled => false;
        public string? Password { get; }
        public Stream? OpenEntryStream(uint index, bool testMode) => null;
        public void OnTotal(ulong totalBytes) { }
        public void OnCompleted(ulong completedBytes) { }
        public void OnPrepare(uint index) { }
        public void OnResult(uint index, int opResult) { }
    }

    private sealed class MemoryExtractHost : IExtractHost
    {
        private readonly SevenZipReader _owner;
        private readonly uint _target;
        private readonly MemoryStream _buffer;
        private readonly int _maxBytes;
        private bool _captured;

        public MemoryExtractHost(SevenZipReader owner, uint target, MemoryStream buffer, int maxBytes)
        {
            _owner = owner;
            _target = target;
            _buffer = buffer;
            _maxBytes = maxBytes;
        }

        public bool IsCancelled => false;
        public string? Password => _owner.OpenedPassword;

        public Stream? OpenEntryStream(uint index, bool testMode)
        {
            if (testMode || index != _target || _captured) return null;
            _captured = true;
            return new LimitedStream(_buffer, _maxBytes, leaveOpen: true);
        }

        public void OnTotal(ulong totalBytes) { }
        public void OnCompleted(ulong completedBytes) { }
        public void OnPrepare(uint index) { }
        public void OnResult(uint index, int opResult) { }
    }

    internal sealed class ExtractSession : IExtractHost
    {
        private readonly SevenZipReader _owner;
        private readonly ExtractOptions _options;
        private readonly IProgress<OperationProgress>? _progress;
        private readonly CancellationToken _ct;
        private readonly ExtractResult _result = new();
        private readonly Dictionary<uint, ArchiveEntry> _map = new();
        private readonly List<(string Path, ArchiveEntry Entry)> _pendingTimes = new();

        private long _total;
        private long _completed;
        private long _entryIndex;
        private int _completedEntries;
        private int _failedEntries;
        private DateTime _lastReport = DateTime.MinValue;
        private string? _currentEntry;
        private long _written;
        private long _currentEntryBytes;
        private Stream? _currentStream;
        private readonly System.Diagnostics.Stopwatch _sw = System.Diagnostics.Stopwatch.StartNew();
        private bool _passwordError;
        private volatile bool _aborted;

        public ExtractSession(SevenZipReader owner, ExtractOptions options,
            IProgress<OperationProgress>? progress, CancellationToken ct)
        {
            _owner = owner;
            _options = options;
            _progress = progress;
            _ct = ct;
        }

        public bool IsCancelled => _ct.IsCancellationRequested || _aborted;
        public string? Password => _options.Password;

        public ExtractResult Run(IReadOnlyList<uint> indices, bool testMode)
        {
            var destination = _options.Destination;
            if (!testMode)
            {
                if (_options.ExtractToSubfolder)
                {
                    var name = Path.GetFileNameWithoutExtension(_owner.FilePath);
                    destination = Path.Combine(destination, name);
                }
                Directory.CreateDirectory(destination);
                _destinationRoot = Path.GetFullPath(destination);
            }
            else
            {
                _destinationRoot = Path.GetTempPath();
            }

            foreach (var e in _owner._entries) _map[e.Index] = e;

            var callback = new ExtractCallbackCom(this);
            callback.EnablePassword(string.IsNullOrEmpty(_options.Password) ? _owner.OpenedPassword : _options.Password);
            var openCallback = new OpenCallbackCom(this);
            openCallback.EnablePassword(string.IsNullOrEmpty(_options.Password) ? _owner.OpenedPassword : _options.Password);

            try
            {
                var array = indices as uint[] ?? indices.ToArray();
                if (array.Length == 0)
                {
                    _result.Cancelled = false;
                    _result.Elapsed = _sw.Elapsed;
                    return _result;
                }

                if (!testMode && CheckDeclaredRatio(array))
                {
                    _result.Cancelled = true;
                    _result.Elapsed = _sw.Elapsed;
                    return _result;
                }

                fixed (uint* p = array)
                {
                    int hrExtract = ComCall.Extract(_owner._archive, p, (uint)array.Length, testMode ? 1 : 0, (void*)callback.Native);
                    if (hrExtract != 0)
                    {
                        _result.Errors.Add($"引擎返回错误 0x{hrExtract:X8}");
                    }
                }
            }
            catch (Exception ex)
            {
                _result.Errors.Add(ex.Message);
            }
            finally
            {
                callback.FlushStreams();
                callback.Dispose();
                openCallback.Dispose();
                CloseCurrentStream();
                ApplyPendingTimestamps();
            }

            _result.BytesWritten = _written;
            _result.Elapsed = _sw.Elapsed;
            _result.Cancelled = _ct.IsCancellationRequested;
            _result.PasswordRequired = _passwordError;
            Report(force: true);
            return _result;
        }

        private string _destinationRoot = string.Empty;

        private void ApplyPendingTimestamps()
        {
            if (!_options.RestoreTimestamps) return;
            foreach (var (path, entry) in _pendingTimes)
            {
                if (entry.Modified is null) continue;
                try
                {
                    if (File.Exists(path))
                    {
                        File.SetLastWriteTime(path, entry.Modified.Value);
                        if (_options.RestoreAttributes && entry.Attributes != 0)
                        {
                            try { File.SetAttributes(path, (FileAttributes)entry.Attributes); } catch { /* ignore */ }
                        }
                    }
                    else if (Directory.Exists(path))
                    {
                        Directory.SetLastWriteTime(path, entry.Modified.Value);
                    }
                }
                catch
                {
                    // timestamp restoration is best-effort
                }
            }
            _pendingTimes.Clear();
        }

        public Stream? OpenEntryStream(uint index, bool testMode)
        {
            CloseCurrentStream();
            _entryIndex = index;
            _currentEntryBytes = 0;

            if (testMode) return null;
            if (!_map.TryGetValue(index, out var entry)) return null;

            var relative = PathGuard.SanitizeRelative(entry.Path, out bool dangerous);
            if (dangerous)
            {
                _result.Dangerous++;
                switch (_options.PathPolicy)
                {
                    case PathTraversalPolicy.Abort:
                        _result.Errors.Add($"检测到危险的路径穿越条目，已中止：{entry.Path}");
                        _aborted = true;
                        return null;
                    case PathTraversalPolicy.SkipEntry:
                        _result.Skipped++;
                        return null;
                }
            }

            if (relative == null)
            {
                _result.Skipped++;
                return null;
            }

            var target = PathGuard.Combine(_destinationRoot, relative, out dangerous);
            if (target == null || dangerous)
            {
                _result.Dangerous++;
                if (_options.PathPolicy == PathTraversalPolicy.Abort)
                {
                    _result.Errors.Add($"条目越出目标目录，已中止：{entry.Path}");
                    _aborted = true;
                    return null;
                }
                _result.Skipped++;
                return null;
            }

            if (entry.IsDirectory)
            {
                Directory.CreateDirectory(target);
                _pendingTimes.Add((target, entry));
                return null;
            }

            var parent = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(parent))
            {
                if (_options.CreateIntermediaryFolders) Directory.CreateDirectory(parent);
                else if (!Directory.Exists(parent))
                {
                    _result.Failed++;
                    _result.Errors.Add($"目录不存在：{parent}");
                    return null;
                }
            }

            var targetPath = target;
            var fileMode = FileMode.Create;

            if (File.Exists(targetPath))
            {
                if (_options.SkipExistingNewer && entry.Modified.HasValue)
                {
                    try
                    {
                        if (File.GetLastWriteTime(targetPath) >= entry.Modified.Value)
                        {
                            _result.Skipped++;
                            return null;
                        }
                    }
                    catch { /* ignore */ }
                }

                switch (_options.Overwrite)
                {
                    case OverwriteMode.Skip:
                        _result.Skipped++;
                        return null;
                    case OverwriteMode.Rename:
                        targetPath = PathGuard.MakeUnique(targetPath);
                        fileMode = FileMode.CreateNew;
                        break;
                    default:
                        try { File.SetAttributes(targetPath, FileAttributes.Normal); } catch { /* ignore */ }
                        fileMode = FileMode.Create;
                        break;
                }
            }
            else if (Directory.Exists(targetPath))
            {
                _result.Failed++;
                _result.Errors.Add($"{entry.Path}: 目标位置已存在同名文件夹");
                return null;
            }

            try
            {
                var stream = new FileStream(targetPath, fileMode, FileAccess.Write, FileShare.None, 1 << 16, false);
                _currentStream = stream;
                _pendingTimes.Add((targetPath, entry));
                return stream;
            }
            catch (Exception ex)
            {
                _result.Failed++;
                _result.Errors.Add($"{entry.Path}: {ex.Message}");
                return null;
            }
        }

        private void CloseCurrentStream()
        {
            try
            {
                _currentStream?.Flush();
                _currentStream?.Dispose();
            }
            catch { /* ignore */ }
            _currentStream = null;
        }

        public void OnTotal(ulong totalBytes)
        {
            _total = (long)totalBytes;
            Report(force: true);
        }

        public void OnCompleted(ulong completedBytes)
        {
            _completed = (long)completedBytes;
            _currentEntryBytes = (long)completedBytes - _written;
            Report(force: false);
        }

        public void OnPrepare(uint index)
        {
            // 7-Zip calls PrepareOperation after GetStream: never close the open stream here.
            _entryIndex = index;
            _currentEntry = _map.TryGetValue(index, out var e) ? e.Path : null;
        }

        public void OnResult(uint index, int opResult)
        {
            CloseCurrentStream();
            _completedEntries++;
            _written = _completed;

            switch (opResult)
            {
                case 0:
                    _result.Succeeded++;
                    break;
                case 9:
                    _passwordError = true;
                    _failedEntries++;
                    _result.Failed++;
                    _result.Errors.Add("密码错误");
                    break;
                default:
                    _failedEntries++;
                    _result.Failed++;
                    var name = _map.TryGetValue(index, out var e2) ? e2.Path : index.ToString();
                    _result.Errors.Add($"{name}: 解压失败（代码 {opResult}）");
                    break;
            }

            if (_options.MaxTotalBytes > 0 && _written > _options.MaxTotalBytes && !_aborted)
            {
                _aborted = true;
                _result.Errors.Add("已达到解压大小上限，操作已停止（疑似压缩炸弹）。");
            }
            Report(force: false);
        }

        /// <summary>
        /// 7-Zip exposes per-entry sizes, so a bomb can be rejected before a single byte is written.
        /// </summary>
        private bool CheckDeclaredRatio(uint[] indices)
        {
            var ratio = _options.MaxCompressionRatio;
            if (ratio <= 0) return false;

            long declared = 0;
            long packed = 0;
            foreach (var index in indices)
            {
                if (!_map.TryGetValue(index, out var entry) || entry.IsDirectory) continue;
                declared += entry.Size;
                packed += Math.Max(0, entry.PackedSize);
            }

            if (!BombGuard.Exceeded(declared, packed, ratio)) return false;

            _aborted = true;
            _result.Errors.Add($"压缩比超过 {ratio}:1 的安全阈值（声明 {declared:N0} 字节，打包 {packed:N0} 字节），已按疑似压缩炸弹中止。");
            return true;
        }

        private void Report(bool force)
        {
            if (_progress == null) return;
            var now = DateTime.UtcNow;
            if (!force && (now - _lastReport).TotalMilliseconds < 80) return;
            _lastReport = now;

            _progress.Report(new OperationProgress
            {
                Kind = OperationKind.Extract,
                TotalBytes = _total,
                CompletedBytes = _completed,
                TotalEntries = _map.Count,
                CompletedEntries = _completedEntries,
                CurrentEntry = _currentEntry,
                Message = _failedEntries > 0 ? $"{_failedEntries} 个条目失败" : null,
            });
        }
    }
}

public sealed class ArchiveException : Exception
{
    public int Code { get; }

    public ArchiveException(string message, int code = 0) : base(message) => Code = code;
}

/// <summary>Write-through stream that stops accepting data past a byte limit.</summary>
internal sealed class LimitedStream : Stream
{
    private readonly Stream _inner;
    private readonly long _limit;
    private readonly bool _leaveOpen;
    private long _written;

    public LimitedStream(Stream inner, long limit, bool leaveOpen)
    {
        _inner = inner;
        _limit = limit;
        _leaveOpen = leaveOpen;
    }

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => _inner.Length;
    public override long Position { get => _inner.Position; set => throw new NotSupportedException(); }

    public override void Flush() => _inner.Flush();

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) { }

    public override void Write(byte[] buffer, int offset, int count)
    {
        if (_written + count > _limit)
        {
            throw new ArchiveException("条目超出预览大小上限。");
        }
        _inner.Write(buffer, offset, count);
        _written += count;
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        if (_written + buffer.Length > _limit)
        {
            throw new ArchiveException("条目超出预览大小上限。");
        }
        _inner.Write(buffer);
        _written += buffer.Length;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_leaveOpen) _inner.Dispose();
        base.Dispose(disposing);
    }
}
