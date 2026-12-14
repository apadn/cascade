using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Cascade.Core.Interop;

/// <summary>
/// Managed implementation of a native COM object with a hand-built vtable.
/// Layout in unmanaged memory: [0]=vtable pointer, [8]=GCHandle, [16]=refcount (int32).
/// </summary>
internal abstract unsafe class ComObject : IDisposable
{
    internal const int HeaderSize = 24;
    private const int E_NOINTERFACE = unchecked((int)0x80004002);
    private const int E_POINTER = unchecked((int)0x80004003);

    private IntPtr _native;
    private int _disposed;

    protected ComObject()
    {
        _native = Marshal.AllocHGlobal(HeaderSize);
        new Span<byte>((void*)_native, HeaderSize).Clear();
        *(IntPtr*)_native = (IntPtr)Vtbl;
        *(IntPtr*)(_native + 8) = GCHandle.ToIntPtr(GCHandle.Alloc(this, GCHandleType.Normal));
        *(int*)(_native + 16) = 1;
    }

    /// <summary>Pointer to the static vtable array for this COM type.</summary>
    protected abstract IntPtr* Vtbl { get; }

    /// <summary>IIDs accepted by QueryInterface (beyond IUnknown).</summary>
    protected abstract Guid[] SupportedIids { get; }

    public IntPtr Native => _native;

    internal uint AddRef() => AddRefImpl((void*)_native);

    internal static ComObject? FromNative(void* self)
    {
        if (self == null) return null;
        var handle = *(IntPtr*)((byte*)self + 8);
        return handle == IntPtr.Zero ? null : GCHandle.FromIntPtr(handle).Target as ComObject;
    }

    internal static int QueryInterfaceImpl(void* self, Guid* iid, void** outPtr)
    {
        if (outPtr == null) return E_POINTER;
        *outPtr = null;
        var obj = FromNative(self);
        if (obj == null) return E_NOINTERFACE;

        if (*iid == WellKnown.IidUnknown || obj.SupportedIids.AsSpan().IndexOf(*iid) >= 0)
        {
            obj.AddRef();
            *outPtr = self;
            return 0;
        }
        return E_NOINTERFACE;
    }

    internal static uint AddRefImpl(void* self)
    {
        if (self == null) return 0;
        var counter = (int*)((byte*)self + 16);
        return (uint)Interlocked.Increment(ref *counter);
    }

    internal static uint ReleaseImpl(void* self)
    {
        if (self == null) return 0;
        var counter = (int*)((byte*)self + 16);
        var remaining = Interlocked.Decrement(ref *counter);
        if (remaining <= 0)
        {
            var obj = FromNative(self);
            if (obj != null) obj.Dispose();
        }
        return (uint)Math.Max(remaining, 0);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        if (_native != IntPtr.Zero)
        {
            var handle = *(IntPtr*)(_native + 8);
            if (handle != IntPtr.Zero)
            {
                GCHandle.FromIntPtr(handle).Free();
            }
            Marshal.FreeHGlobal(_native);
            _native = IntPtr.Zero;
        }
        GC.SuppressFinalize(this);
    }

    ~ComObject()
    {
        if (_disposed == 0 && _native != IntPtr.Zero)
        {
            // Only free the native block if the GCHandle was still alive; the handle keeps us rooted
            // so this finalizer normally runs after Dispose.
            try { Dispose(); } catch { /* ignore */ }
        }
    }
}

internal static class WellKnown
{
    public static readonly Guid IidUnknown = new("00000000-0000-0000-C000-000000000046");
    public static readonly Guid IidSequentialInStream = new("23170F69-40C1-278A-0000-000300010000");
    public static readonly Guid IidSequentialOutStream = new("23170F69-40C1-278A-0000-000300020000");
    public static readonly Guid IidInStream = new("23170F69-40C1-278A-0000-000300030000");
    public static readonly Guid IidOutStream = new("23170F69-40C1-278A-0000-000300040000");
    public static readonly Guid IidStreamGetSize = new("23170F69-40C1-278A-0000-000300060000");
    public static readonly Guid IidProgress = new("23170F69-40C1-278A-0000-000600050000");
    public static readonly Guid IidArchiveOpenCallback = new("23170F69-40C1-278A-0000-000600100000");
    public static readonly Guid IidArchiveExtractCallback = new("23170F69-40C1-278A-0000-000600200000");
    public static readonly Guid IidArchiveUpdateCallback = new("23170F69-40C1-278A-0000-000600800000");
    public static readonly Guid IidArchiveUpdateCallback2 = new("23170F69-40C1-278A-0000-000600820000");
    public static readonly Guid IidCryptoGetTextPassword = new("23170F69-40C1-278A-0000-000500100000");
    public static readonly Guid IidCryptoGetTextPassword2 = new("23170F69-40C1-278A-0000-000500110000");
    public static readonly Guid IidInArchive = new("23170F69-40C1-278A-0000-000600600000");
    public static readonly Guid IidOutArchive = new("23170F69-40C1-278A-0000-000600A00000");
    public static readonly Guid IidSetProperties = new("23170F69-40C1-278A-0000-000600030000");

    public static readonly Guid ClsidFormatZip = new("23170F69-40C1-278A-1000-000110010000");
    public static readonly Guid ClsidFormatBZip2 = new("23170F69-40C1-278A-1000-000110020000");
    public static readonly Guid ClsidFormatRar = new("23170F69-40C1-278A-1000-000110030000");
    public static readonly Guid ClsidFormatArj = new("23170F69-40C1-278A-1000-000110040000");
    public static readonly Guid ClsidFormatLzh = new("23170F69-40C1-278A-1000-000110050000");
    public static readonly Guid ClsidFormat7z = new("23170F69-40C1-278A-1000-000110070000");
    public static readonly Guid ClsidFormatCab = new("23170F69-40C1-278A-1000-000110080000");
    public static readonly Guid ClsidFormatNsis = new("23170F69-40C1-278A-1000-000110090000");
    public static readonly Guid ClsidFormatLzma = new("23170F69-40C1-278A-1000-0001100A0000");
    public static readonly Guid ClsidFormatLzma86 = new("23170F69-40C1-278A-1000-0001100B0000");
    public static readonly Guid ClsidFormatXz = new("23170F69-40C1-278A-1000-0001100C0000");
    public static readonly Guid ClsidFormatPe = new("23170F69-40C1-278A-1000-000110DD0000");
    public static readonly Guid ClsidFormatSplit = new("23170F69-40C1-278A-1000-000110EA0000");
    public static readonly Guid ClsidFormatRar5 = new("23170F69-40C1-278A-1000-000110CC0000");
    public static readonly Guid ClsidFormatIso = new("23170F69-40C1-278A-1000-000110E70000");
    public static readonly Guid ClsidFormatTar = new("23170F69-40C1-278A-1000-000110EE0000");
    public static readonly Guid ClsidFormatGZip = new("23170F69-40C1-278A-1000-000110EF0000");
    public static readonly Guid ClsidFormatZstd = new("23170F69-40C1-278A-1000-000110F90000");
    public static readonly Guid ClsidFormatDmg = new("23170F69-40C1-278A-1000-000110E90000");

    /// <summary>7-Zip PROPID values used by the shell.</summary>
    internal static class Pid
    {
        public const uint Path = 3;
        public const uint Name = 4;
        public const uint IsDir = 6;
        public const uint Size = 7;
        public const uint PackedSize = 8;
        public const uint Attrib = 9;
        public const uint CTime = 10;
        public const uint ATime = 11;
        public const uint MTime = 12;
        public const uint Solid = 13;
        public const uint Encrypted = 15;
        public const uint Crc = 19;
        public const uint IsAnti = 22;
        public const uint Method = 27;
    }

    internal static class Aid
    {
        public const uint Solid = 13;
        public const uint Encrypted = 15;
        public const uint Method = 22;
        public const uint Comment = 28;
        public const uint NumBlocks = 38;
        public const uint PhysicalSize = 44;
        public const uint HeadersSize = 45;
    }
}

/// <summary>Helpers for calling native COM vtables directly.</summary>
internal static unsafe class ComCall
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void** Vtbl(void* obj) => *(void***)obj;

    public static void AddRef(void* obj) =>
        ((delegate* unmanaged<void*, uint>)Vtbl(obj)[1])(obj);

    public static void AddRef(IntPtr obj) => AddRef((void*)obj);

    public static void Release(IntPtr obj) => Release((void*)obj);

    public static void Release(void* obj)
    {
        if (obj != null) ((delegate* unmanaged<void*, uint>)Vtbl(obj)[2])(obj);
    }

    // ---- IInArchive: vtable 3..12 ----
    public static int Open(void* ar, void* stream, ulong* maxCheckStart, void* openCb) =>
        ((delegate* unmanaged<void*, void*, ulong*, void*, int>)Vtbl(ar)[3])(ar, stream, maxCheckStart, openCb);

    public static int Close(void* ar) =>
        ((delegate* unmanaged<void*, int>)Vtbl(ar)[4])(ar);

    public static int GetNumberOfItems(void* ar, uint* count) =>
        ((delegate* unmanaged<void*, uint*, int>)Vtbl(ar)[5])(ar, count);

    public static int GetProperty(void* ar, uint index, uint propId, PropVariant* value) =>
        ((delegate* unmanaged<void*, uint, uint, PropVariant*, int>)Vtbl(ar)[6])(ar, index, propId, value);

    public static int Extract(void* ar, uint* indices, uint count, int testMode, void* callback) =>
        ((delegate* unmanaged<void*, uint*, uint, int, void*, int>)Vtbl(ar)[7])(ar, indices, count, testMode, callback);

    public static int GetArchiveProperty(void* ar, uint propId, PropVariant* value) =>
        ((delegate* unmanaged<void*, uint, PropVariant*, int>)Vtbl(ar)[8])(ar, propId, value);

    // ---- IOutArchive: vtable 3..4 ----
    public static int UpdateItems(void* ar, void* outStream, uint count, void* callback) =>
        ((delegate* unmanaged<void*, void*, uint, void*, int>)Vtbl(ar)[3])(ar, outStream, count, callback);

    // ---- ISetProperties: vtable 3 ----
    public static int SetProperties(void* ar, char** names, PropVariant* values, uint count) =>
        ((delegate* unmanaged<void*, char**, PropVariant*, uint, int>)Vtbl(ar)[3])(ar, names, values, count);
}

internal static unsafe class Native7z
{
    private const string Dll = "7z.dll";

    [DllImport(Dll, ExactSpelling = true)]
    private static extern int CreateObject(Guid* clsid, Guid* iid, void** outObject);

    [DllImport(Dll, ExactSpelling = true)]
    private static extern int SetLargePageMode();

    public static void EnableLargePages()
    {
        try { SetLargePageMode(); } catch { /* optional */ }
    }

    public static unsafe void* Create(Guid clsid, Guid iid)
    {
        void* obj = null;
        var hr = CreateObject(&clsid, &iid, &obj);
        if (hr < 0 || obj == null)
        {
            throw new InvalidOperationException($"7z.dll CreateObject failed (hr=0x{hr:X8}) for {clsid}");
        }
        return obj;
    }
}
