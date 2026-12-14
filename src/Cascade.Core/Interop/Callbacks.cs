using System.Runtime.InteropServices;

namespace Cascade.Core.Interop;

/// <summary>Host callbacks required while 7-Zip extracts or tests an archive.</summary>
internal interface IExtractHost
{
    bool IsCancelled { get; }
    string? Password { get; }

    /// <summary>Opens the destination stream for an entry; return null to skip the entry.</summary>
    Stream? OpenEntryStream(uint index, bool testMode);

    void OnTotal(ulong totalBytes);
    void OnCompleted(ulong completedBytes);
    void OnPrepare(uint index);
    void OnResult(uint index, int opResult);
}

internal unsafe sealed class OpenCallbackCom : ComObject
{
    private static readonly IntPtr* VtblPtr = BuildVtbl();
    private static readonly Guid[] Iids = { WellKnown.IidArchiveOpenCallback };

    private readonly IExtractHost _host;

    public OpenCallbackCom(IExtractHost host) => _host = host;

    protected override IntPtr* Vtbl => VtblPtr;
    protected override Guid[] SupportedIids => Iids;

    private static IntPtr* BuildVtbl()
    {
        var vt = (IntPtr*)NativeMemory.Alloc(5, (nuint)sizeof(IntPtr));
        vt[0] = (IntPtr)(delegate* unmanaged<void*, Guid*, void**, int>)&QueryInterfaceStub;
        vt[1] = (IntPtr)(delegate* unmanaged<void*, uint>)&AddRefStub;
        vt[2] = (IntPtr)(delegate* unmanaged<void*, uint>)&ReleaseStub;
        vt[3] = (IntPtr)(delegate* unmanaged<void*, ulong*, ulong*, int>)&SetTotalStub;
        vt[4] = (IntPtr)(delegate* unmanaged<void*, ulong*, ulong*, int>)&SetCompletedStub;
        return vt;
    }

    [UnmanagedCallersOnly]
    private static int QueryInterfaceStub(void* self, Guid* iid, void** outPtr)
    {
        // 7-Zip asks the open callback for the password interface when probing encrypted headers.
        if (outPtr != null && iid != null)
        {
            var obj = FromNative(self) as OpenCallbackCom;
            var crypto = obj?.Password?.Resolve(*iid);
            if (crypto != null)
            {
                // Only an encrypted header makes 7-Zip ask for the passphrase while opening.
                obj!.PasswordRequested = true;
                *outPtr = (void*)crypto.Native;
                ComCall.AddRef(crypto.Native);
                return HResult.Ok;
            }
        }
        return QueryInterfaceImpl(self, iid, outPtr);
    }

    public PasswordPair? Password { get; private set; }

    public bool PasswordRequested { get; private set; }

    public void EnablePassword(string? password)
    {
        if (!string.IsNullOrEmpty(password) && Password == null) Password = new PasswordPair(password);
    }

    [UnmanagedCallersOnly]
    private static uint AddRefStub(void* self) => AddRefImpl(self);

    [UnmanagedCallersOnly]
    private static uint ReleaseStub(void* self) => ReleaseImpl(self);

    [UnmanagedCallersOnly]
    private static int SetTotalStub(void* self, ulong* files, ulong* bytes)
    {
        var obj = FromNative(self) as OpenCallbackCom;
        if (obj != null && bytes != null && *bytes > 0) obj._host.OnTotal(*bytes);
        return HResult.Ok;
    }

    [UnmanagedCallersOnly]
    private static int SetCompletedStub(void* self, ulong* files, ulong* bytes)
    {
        var obj = FromNative(self) as OpenCallbackCom;
        if (obj == null) return HResult.Ok;
        if (obj._host.IsCancelled) return HResult.Abort;
        if (bytes != null) obj._host.OnCompleted(*bytes);
        return HResult.Ok;
    }
}

internal unsafe sealed class ExtractCallbackCom : ComObject
{
    private static readonly IntPtr* VtblPtr = BuildVtbl();
    private static readonly Guid[] Iids = { WellKnown.IidArchiveExtractCallback, WellKnown.IidProgress };

    private readonly IExtractHost _host;
    private readonly List<ComObject> _owned = new(4);
    private uint _currentIndex;
    private ComObject? _currentStream;

    public ExtractCallbackCom(IExtractHost host) => _host = host;

    public PasswordPair? Password { get; private set; }

    public void EnablePassword(string? password)
    {
        if (!string.IsNullOrEmpty(password) && Password == null) Password = new PasswordPair(password);
    }

    protected override IntPtr* Vtbl => VtblPtr;
    protected override Guid[] SupportedIids => Iids;

    private static IntPtr* BuildVtbl()
    {
        var vt = (IntPtr*)NativeMemory.Alloc(8, (nuint)sizeof(IntPtr));
        vt[0] = (IntPtr)(delegate* unmanaged<void*, Guid*, void**, int>)&QueryInterfaceStub;
        vt[1] = (IntPtr)(delegate* unmanaged<void*, uint>)&AddRefStub;
        vt[2] = (IntPtr)(delegate* unmanaged<void*, uint>)&ReleaseStub;
        vt[3] = (IntPtr)(delegate* unmanaged<void*, ulong, int>)&SetTotalStub;
        vt[4] = (IntPtr)(delegate* unmanaged<void*, ulong*, int>)&SetCompletedStub;
        vt[5] = (IntPtr)(delegate* unmanaged<void*, uint, void**, int, int>)&GetStreamStub;
        vt[6] = (IntPtr)(delegate* unmanaged<void*, int, int>)&PrepareOperationStub;
        vt[7] = (IntPtr)(delegate* unmanaged<void*, int, int>)&SetOperationResultStub;
        return vt;
    }

    [UnmanagedCallersOnly]
    private static int QueryInterfaceStub(void* self, Guid* iid, void** outPtr)
    {
        if (outPtr != null && iid != null)
        {
            var obj = FromNative(self) as ExtractCallbackCom;
            var crypto = obj?.Password?.Resolve(*iid);
            if (crypto != null)
            {
                *outPtr = (void*)crypto.Native;
                ComCall.AddRef(crypto.Native);
                return HResult.Ok;
            }
        }
        return QueryInterfaceImpl(self, iid, outPtr);
    }

    [UnmanagedCallersOnly]
    private static uint AddRefStub(void* self) => AddRefImpl(self);

    [UnmanagedCallersOnly]
    private static uint ReleaseStub(void* self) => ReleaseImpl(self);

    [UnmanagedCallersOnly]
    private static int SetTotalStub(void* self, ulong total)
    {
        var obj = FromNative(self) as ExtractCallbackCom;
        obj?._host.OnTotal(total);
        return HResult.Ok;
    }

    [UnmanagedCallersOnly]
    private static int SetCompletedStub(void* self, ulong* completed)
    {
        var obj = FromNative(self) as ExtractCallbackCom;
        if (obj == null) return HResult.Ok;
        if (obj._host.IsCancelled) return HResult.Abort;
        if (completed != null) obj._host.OnCompleted(*completed);
        return HResult.Ok;
    }

    [UnmanagedCallersOnly]
    private static int GetStreamStub(void* self, uint index, void** outStream, int extractMode)
    {
        if (outStream != null) *outStream = null;
        var obj = FromNative(self) as ExtractCallbackCom;
        if (obj == null) return HResult.Fail;
        try
        {
            if (obj._host.IsCancelled) return HResult.Abort;
            obj._currentIndex = index;
            var stream = obj._host.OpenEntryStream(index, extractMode == 1);
            if (stream == null) return HResult.Ok;

            var wrapper = new OutStreamCom(stream);
            obj._owned.Add(wrapper);
            obj._currentStream = wrapper;
            ComCall.AddRef(wrapper.Native);
            if (outStream != null) *outStream = (void*)wrapper.Native;
            return HResult.Ok;
        }
        catch
        {
            return HResult.Fail;
        }
    }

    [UnmanagedCallersOnly]
    private static int PrepareOperationStub(void* self, int extractMode)
    {
        var obj = FromNative(self) as ExtractCallbackCom;
        if (obj == null) return HResult.Ok;
        if (obj._host.IsCancelled) return HResult.Abort;
        obj._host.OnPrepare(obj._currentIndex);
        return HResult.Ok;
    }

    [UnmanagedCallersOnly]
    private static int SetOperationResultStub(void* self, int opResult)
    {
        var obj = FromNative(self) as ExtractCallbackCom;
        if (obj == null) return HResult.Ok;
        try
        {
            if (obj._currentStream is OutStreamCom outStream)
            {
                // OutStreamCom owns the managed stream; flush happens on dispose by the host.
                outStream.Dispose();
            }
            obj._currentStream = null;
            obj._host.OnResult(obj._currentIndex, opResult);
            return obj._host.IsCancelled ? HResult.Abort : HResult.Ok;
        }
        catch
        {
            return HResult.Fail;
        }
    }

    public void FlushStreams()
    {
        foreach (var s in _owned) s.Dispose();
        _owned.Clear();
        _currentStream = null;
        Password?.Dispose();
        Password = null;
    }
}

internal interface IUpdateHost
{
    bool IsCancelled { get; }
    string? Password { get; }
    void GetItemInfo(uint index, out bool newData, out bool newProperties, out uint indexInArchive);
    bool GetPropertyValue(uint index, uint propId, ref PropVariant value);
    Stream? OpenInputStream(uint index);
    void OnTotal(ulong totalBytes);
    void OnCompleted(ulong completedBytes);
    void OnResult(uint index, int opResult);
}

internal unsafe sealed class UpdateCallbackCom : ComObject
{
    private static readonly IntPtr* VtblPtr = BuildVtbl();
    private static readonly Guid[] Iids = { WellKnown.IidArchiveUpdateCallback, WellKnown.IidProgress };

    private readonly IUpdateHost _host;
    private readonly List<ComObject> _owned = new(4);

    public UpdateCallbackCom(IUpdateHost host) => _host = host;

    public PasswordPair? Password { get; private set; }

    public void EnablePassword(string? password)
    {
        if (!string.IsNullOrEmpty(password) && Password == null) Password = new PasswordPair(password);
    }

    protected override IntPtr* Vtbl => VtblPtr;
    protected override Guid[] SupportedIids => Iids;

    private static IntPtr* BuildVtbl()
    {
        var vt = (IntPtr*)NativeMemory.Alloc(9, (nuint)sizeof(IntPtr));
        vt[0] = (IntPtr)(delegate* unmanaged<void*, Guid*, void**, int>)&QueryInterfaceStub;
        vt[1] = (IntPtr)(delegate* unmanaged<void*, uint>)&AddRefStub;
        vt[2] = (IntPtr)(delegate* unmanaged<void*, uint>)&ReleaseStub;
        vt[3] = (IntPtr)(delegate* unmanaged<void*, ulong, int>)&SetTotalStub;
        vt[4] = (IntPtr)(delegate* unmanaged<void*, ulong*, int>)&SetCompletedStub;
        vt[5] = (IntPtr)(delegate* unmanaged<void*, uint, int*, int*, uint*, int>)&GetUpdateItemInfoStub;
        vt[6] = (IntPtr)(delegate* unmanaged<void*, uint, uint, PropVariant*, int>)&GetPropertyStub;
        vt[7] = (IntPtr)(delegate* unmanaged<void*, uint, void**, int>)&GetStreamStub;
        vt[8] = (IntPtr)(delegate* unmanaged<void*, int, int>)&SetOperationResultStub;
        return vt;
    }

    [UnmanagedCallersOnly]
    private static int QueryInterfaceStub(void* self, Guid* iid, void** outPtr)
    {
        if (outPtr != null && iid != null)
        {
            var obj = FromNative(self) as UpdateCallbackCom;
            var crypto = obj?.Password?.Resolve(*iid);
            if (crypto != null)
            {
                *outPtr = (void*)crypto.Native;
                ComCall.AddRef(crypto.Native);
                return HResult.Ok;
            }
        }
        return QueryInterfaceImpl(self, iid, outPtr);
    }

    [UnmanagedCallersOnly]
    private static uint AddRefStub(void* self) => AddRefImpl(self);

    [UnmanagedCallersOnly]
    private static uint ReleaseStub(void* self) => ReleaseImpl(self);

    [UnmanagedCallersOnly]
    private static int SetTotalStub(void* self, ulong total)
    {
        var obj = FromNative(self) as UpdateCallbackCom;
        obj?._host.OnTotal(total);
        return HResult.Ok;
    }

    [UnmanagedCallersOnly]
    private static int SetCompletedStub(void* self, ulong* completed)
    {
        var obj = FromNative(self) as UpdateCallbackCom;
        if (obj == null) return HResult.Ok;
        if (obj._host.IsCancelled) return HResult.Abort;
        if (completed != null) obj._host.OnCompleted(*completed);
        return HResult.Ok;
    }

    [UnmanagedCallersOnly]
    private static int GetUpdateItemInfoStub(void* self, uint index, int* newData, int* newProperties, uint* indexInArchive)
    {
        var obj = FromNative(self) as UpdateCallbackCom;
        if (obj == null) return HResult.Fail;
        try
        {
            obj._host.GetItemInfo(index, out bool nd, out bool np, out uint inArchive);
            if (newData != null) *newData = nd ? 1 : 0;
            if (newProperties != null) *newProperties = np ? 1 : 0;
            if (indexInArchive != null) *indexInArchive = inArchive;
            return HResult.Ok;
        }
        catch
        {
            return HResult.Fail;
        }
    }

    [UnmanagedCallersOnly]
    private static int GetPropertyStub(void* self, uint index, uint propId, PropVariant* value)
    {
        var obj = FromNative(self) as UpdateCallbackCom;
        if (obj == null || value == null) return HResult.Fail;
        try
        {
            var pv = PropVariant.Create();
            if (!obj._host.GetPropertyValue(index, propId, ref pv))
            {
                *value = PropVariant.Create();
                return HResult.Ok;
            }
            *value = pv;
            return HResult.Ok;
        }
        catch
        {
            return HResult.Fail;
        }
    }

    [UnmanagedCallersOnly]
    private static int GetStreamStub(void* self, uint index, void** inStream)
    {
        if (inStream != null) *inStream = null;
        var obj = FromNative(self) as UpdateCallbackCom;
        if (obj == null) return HResult.Fail;
        try
        {
            if (obj._host.IsCancelled) return HResult.Abort;
            var stream = obj._host.OpenInputStream(index);
            if (stream == null) return HResult.Ok;
            var wrapper = new InStreamCom(stream);
            obj._owned.Add(wrapper);
            ComCall.AddRef(wrapper.Native);
            if (inStream != null) *inStream = (void*)wrapper.Native;
            return HResult.Ok;
        }
        catch
        {
            return HResult.Fail;
        }
    }

    [UnmanagedCallersOnly]
    private static int SetOperationResultStub(void* self, int opResult)
    {
        var obj = FromNative(self) as UpdateCallbackCom;
        if (obj == null) return HResult.Ok;
        obj._host.OnResult(0, opResult);
        return obj._host.IsCancelled ? HResult.Abort : HResult.Ok;
    }

    public void FlushStreams()
    {
        foreach (var s in _owned) s.Dispose();
        _owned.Clear();
        Password?.Dispose();
        Password = null;
    }
}
