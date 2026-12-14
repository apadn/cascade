using System.Runtime.InteropServices;
using Cascade.Core.Interop;
using Cascade.Core.Models;

namespace Cascade.Core.Archives;

/// <summary>Archive creation through the 7-Zip SDK IOutArchive handlers.</summary>
public sealed unsafe class SevenZipWriter
{
    private static Guid ClsidFor(ArchiveFormat format) => format switch
    {
        ArchiveFormat.SevenZip => WellKnown.ClsidFormat7z,
        ArchiveFormat.Zip => WellKnown.ClsidFormatZip,
        ArchiveFormat.BZip2 => WellKnown.ClsidFormatBZip2,
        ArchiveFormat.GZip => WellKnown.ClsidFormatGZip,
        ArchiveFormat.Xz => WellKnown.ClsidFormatXz,
        ArchiveFormat.Tar => WellKnown.ClsidFormatTar,
        _ => WellKnown.ClsidFormat7z,
    };

    public static bool Supports(ArchiveFormat format) => format is
        ArchiveFormat.SevenZip or ArchiveFormat.Zip or ArchiveFormat.BZip2 or
        ArchiveFormat.GZip or ArchiveFormat.Xz or ArchiveFormat.Tar;

    public static void Create(string outputPath, IReadOnlyList<string> sources, CreateOptions options,
        IProgress<OperationProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        if (!Supports(options.Format))
            throw new ArchiveException($"暂不支持创建 {FormatDetector.DisplayName(options.Format)} 格式。");

        var items = CollectItems(sources, outputPath);
        if (items.Count == 0)
            throw new ArchiveException("没有可压缩的文件。");

        var fullOutput = Path.GetFullPath(outputPath);
        var dir = Path.GetDirectoryName(fullOutput);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        void* archive = Native7z.Create(ClsidFor(options.Format), WellKnown.IidOutArchive);

        try
        {
            if (options.Format != ArchiveFormat.Zip) ApplyProperties(archive, options);

            using var outFile = new FileStream(fullOutput, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20);
            var host = new UpdateHost(items, options, progress, cancellationToken);
            var callback = new UpdateCallbackCom(host);
            callback.EnablePassword(options.Password);

            var outStream = new OutStreamCom(outFile);
            ComCall.AddRef(outStream.Native);
            int hr = ComCall.UpdateItems(archive, (void*)outStream.Native, (uint)items.Count, (void*)callback.Native);
            callback.FlushStreams();
            callback.Dispose();
            outStream.Dispose();

            if (host.Aborted) throw new OperationCanceledException(cancellationToken);
            if (hr != 0) throw new ArchiveException($"压缩失败（0x{hr:X8}）。", hr);
        }
        finally
        {
            ComCall.Release(archive);
        }
    }

    private static void ApplyProperties(void* archive, CreateOptions options)
    {
        void* setProps = null;
        var iid = WellKnown.IidSetProperties;
        int hr = ((delegate* unmanaged<void*, Guid*, void**, int>)ComCall.Vtbl(archive)[0])(archive, &iid, &setProps);
        if (hr != 0 || setProps == null) return;

        var names = new List<string>();
        var texts = new List<string?>();
        var numbers = new List<ulong?>();

        void Text(string name, string value)
        {
            names.Add(name);
            texts.Add(value);
            numbers.Add(null);
        }

        void Number(string name, ulong value)
        {
            names.Add(name);
            texts.Add(null);
            numbers.Add(value);
        }

        // 7-Zip parses "x" and "v" numerically and rejects them when they arrive as strings.
        Number("x", (ulong)Math.Clamp(options.Level, 0, 9));

        if (options.Format == ArchiveFormat.SevenZip)
        {
            Text("s", "on");
            if (!string.IsNullOrEmpty(options.Password))
            {
                Text("he", options.EncryptFileNames ? "on" : "off");
            }

            if (options.VolumeSizeBytes > 0)
            {
                Number("v", (ulong)options.VolumeSizeBytes);
            }
        }
        else if (options.Format == ArchiveFormat.Zip && !string.IsNullOrEmpty(options.Password))
        {
            Text("em", "AES256");
        }

        if (!string.IsNullOrEmpty(options.CompressionMethod))
        {
            Text("m", options.CompressionMethod);
        }

        int n = names.Count;
        var unmanagedNames = new IntPtr[n];
        var props = (PropVariant*)NativeMemory.Alloc((nuint)n, (nuint)sizeof(PropVariant));
        try
        {
            for (int i = 0; i < n; i++)
            {
                unmanagedNames[i] = Marshal.StringToHGlobalUni(names[i]);
                props[i] = PropVariant.Create();
                if (numbers[i] is { } number)
                {
                    // Level-style values must arrive as a 32-bit integer; sizes need 64 bits.
                    if (number <= uint.MaxValue)
                    {
                        props[i].vt = (ushort)VarType.UI4;
                        props[i].value = (IntPtr)(int)(uint)number;
                    }
                    else
                    {
                        props[i].vt = (ushort)VarType.UI8;
                        props[i].value = (IntPtr)(long)number;
                    }
                }
                else
                {
                    props[i].vt = (ushort)VarType.Bstr;
                    props[i].value = Marshal.StringToBSTR(texts[i]!);
                }
            }

            fixed (IntPtr* pn = unmanagedNames)
            {
                int hrSet = ComCall.SetProperties(setProps, (char**)pn, props, (uint)n);
                if (hrSet != 0)
                {
                    throw new ArchiveException($"压缩参数被引擎拒绝（0x{hrSet:X8}）。", hrSet);
                }
            }
        }
        finally
        {
            for (int i = 0; i < n; i++)
            {
                if (unmanagedNames[i] != IntPtr.Zero) Marshal.FreeHGlobal(unmanagedNames[i]);
                props[i].Clear();
            }
            NativeMemory.Free(props);
            ComCall.Release(setProps);
        }
    }


    private sealed class Item
    {
        public required string SourcePath { get; init; }
        public required string EntryName { get; init; }
        public long Size { get; init; }
        public DateTime Modified { get; init; }
        public bool IsDirectory { get; init; }
        public uint Attributes { get; init; }
        public int RecurseDepth { get; init; }
    }

    private static List<Item> CollectItems(IReadOnlyList<string> sources, string outputPath)
    {
        var list = new List<Item>(256);
        var fullOutput = Path.GetFullPath(outputPath);

        foreach (var source in sources)
        {
            var full = Path.GetFullPath(source);
            if (string.Equals(full, fullOutput, StringComparison.OrdinalIgnoreCase)) continue;

            if (File.Exists(full))
            {
                var info = new FileInfo(full);
                list.Add(new Item
                {
                    SourcePath = full,
                    EntryName = info.Name,
                    Size = info.Length,
                    Modified = info.LastWriteTime,
                    Attributes = (uint)info.Attributes,
                });
            }
            else if (Directory.Exists(full))
            {
                var di = new DirectoryInfo(full);
                int baseDepth = di.FullName.TrimEnd('\\').Count(c => c == '\\');

                foreach (var f in di.EnumerateFiles("*", SearchOption.AllDirectories))
                {
                    if (string.Equals(f.FullName, fullOutput, StringComparison.OrdinalIgnoreCase)) continue;
                    if ((f.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    int depth = f.FullName.Count(c => c == '\\') - baseDepth;
                    list.Add(new Item
                    {
                        SourcePath = f.FullName,
                        EntryName = Path.GetRelativePath(di.Parent!.FullName, f.FullName).Replace('\\', '/'),
                        Size = f.Length,
                        Modified = f.LastWriteTime,
                        Attributes = (uint)f.Attributes,
                        RecurseDepth = depth,
                    });
                }
            }
        }
        return list;
    }

    private sealed class UpdateHost : IUpdateHost
    {
        private readonly List<Item> _items;
        private readonly CreateOptions _options;
        private readonly IProgress<OperationProgress>? _progress;
        private readonly CancellationToken _ct;
        private readonly List<FileStream> _open = new();
        private long _total;
        private long _completed;
        private DateTime _lastReport = DateTime.MinValue;

        public UpdateHost(List<Item> items, CreateOptions options, IProgress<OperationProgress>? progress, CancellationToken ct)
        {
            _items = items;
            _options = options;
            _progress = progress;
            _ct = ct;
            _total = items.Sum(i => i.Size);
        }

        public bool Aborted { get; private set; }
        public bool IsCancelled { get { if (_ct.IsCancellationRequested) Aborted = true; return _ct.IsCancellationRequested; } }
        public string? Password => _options.Password;

        public void GetItemInfo(uint index, out bool newData, out bool newProperties, out uint indexInArchive)
        {
            newData = index < _items.Count;
            newProperties = index < _items.Count;
            indexInArchive = 0xFFFFFFFF;
        }

        public bool GetPropertyValue(uint index, uint propId, ref PropVariant value)
        {
            if (index >= _items.Count) return false;
            var item = _items[(int)index];

            switch (propId)
            {
                case WellKnown.Pid.Path:
                    value.vt = (ushort)VarType.Bstr;
                    value.value = Marshal.StringToBSTR(item.EntryName);
                    return true;
                case WellKnown.Pid.IsDir:
                    value.vt = (ushort)VarType.Bool;
                    value.value = item.IsDirectory ? (IntPtr)(-1) : IntPtr.Zero;
                    return true;
                case WellKnown.Pid.Size:
                    value.vt = (ushort)VarType.UI8;
                    value.value = (IntPtr)item.Size;
                    return true;
                case WellKnown.Pid.Attrib:
                    value.vt = (ushort)VarType.UI4;
                    value.value = (IntPtr)(long)item.Attributes;
                    return true;
                case WellKnown.Pid.MTime:
                    value.vt = (ushort)VarType.FileTime;
                    value.value = (IntPtr)item.Modified.ToFileTime();
                    return true;
                case WellKnown.Pid.ATime:
                    value.vt = (ushort)VarType.FileTime;
                    value.value = (IntPtr)item.Modified.ToFileTime();
                    return true;
                case WellKnown.Pid.CTime:
                    value.vt = (ushort)VarType.FileTime;
                    value.value = (IntPtr)item.Modified.ToFileTime();
                    return true;
            }
            return false;
        }

        public Stream? OpenInputStream(uint index)
        {
            if (index >= _items.Count) return null;
            var fs = new FileStream(_items[(int)index].SourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16);
            _open.Add(fs);
            return fs;
        }

        public void OnTotal(ulong totalBytes)
        {
            if (totalBytes > 0) _total = (long)totalBytes;
        }

        public void OnCompleted(ulong completedBytes)
        {
            _completed = (long)completedBytes;
            Report(false);
        }

        public void OnResult(uint index, int opResult)
        {
            foreach (var s in _open) s.Dispose();
            _open.Clear();
            Report(true);
        }

        private void Report(bool force)
        {
            if (_progress == null) return;
            var now = DateTime.UtcNow;
            if (!force && (now - _lastReport).TotalMilliseconds < 80) return;
            _lastReport = now;
            _progress.Report(new OperationProgress
            {
                Kind = OperationKind.Compress,
                TotalBytes = _total,
                CompletedBytes = _completed,
                TotalEntries = _items.Count,
            });
        }
    }
}
