using System.Runtime.InteropServices;

namespace Cascade.Core.Interop;

internal static class HResult
{
    public const int Ok = 0;
    public const int False = 1;
    public const int Fail = unchecked((int)0x80004005);
    public const int Abort = unchecked((int)0x80004004);
    public const int InvalidArg = unchecked((int)0x80070057);
}

/// <summary>ISequentialInStream + IInStream wrapper over a managed Stream.</summary>
internal unsafe sealed class InStreamCom : ComObject
{
    private static readonly IntPtr* VtblPtr = BuildVtbl();
    private static readonly Guid[] Iids = { WellKnown.IidInStream, WellKnown.IidSequentialInStream };

    private readonly Stream _stream;

    public InStreamCom(Stream stream) => _stream = stream;

    protected override IntPtr* Vtbl => VtblPtr;
    protected override Guid[] SupportedIids => Iids;

    private static IntPtr* BuildVtbl()
    {
        var vt = (IntPtr*)NativeMemory.Alloc(5, (nuint)sizeof(IntPtr));
        vt[0] = (IntPtr)(delegate* unmanaged<void*, Guid*, void**, int>)&QueryInterfaceStub;
        vt[1] = (IntPtr)(delegate* unmanaged<void*, uint>)&AddRefStub;
        vt[2] = (IntPtr)(delegate* unmanaged<void*, uint>)&ReleaseStub;
        vt[3] = (IntPtr)(delegate* unmanaged<void*, byte*, uint, uint*, int>)&ReadStub;
        vt[4] = (IntPtr)(delegate* unmanaged<void*, long, uint, ulong*, int>)&SeekStub;
        return vt;
    }

    [UnmanagedCallersOnly]
    private static int QueryInterfaceStub(void* self, Guid* iid, void** outPtr) => QueryInterfaceImpl(self, iid, outPtr);

    [UnmanagedCallersOnly]
    private static uint AddRefStub(void* self) => AddRefImpl(self);

    [UnmanagedCallersOnly]
    private static uint ReleaseStub(void* self) => ReleaseImpl(self);

    [UnmanagedCallersOnly]
    private static int ReadStub(void* self, byte* data, uint size, uint* processed)
    {
        if (processed != null) *processed = 0;
        try
        {
            var obj = (InStreamCom?)FromNative(self);
            if (obj == null) return HResult.Fail;
            var span = new Span<byte>(data, checked((int)size));
            int read = obj._stream.Read(span);
            if (processed != null) *processed = (uint)read;
            return HResult.Ok;
        }
        catch
        {
            return HResult.Fail;
        }
    }

    [UnmanagedCallersOnly]
    private static int SeekStub(void* self, long offset, uint origin, ulong* newPosition)
    {
        if (newPosition != null) *newPosition = 0;
        try
        {
            var obj = (InStreamCom?)FromNative(self);
            if (obj == null) return HResult.Fail;
            var seekOrigin = origin switch
            {
                0 => SeekOrigin.Begin,
                1 => SeekOrigin.Current,
                2 => SeekOrigin.End,
                _ => SeekOrigin.Begin,
            };
            long pos = obj._stream.Seek(offset, seekOrigin);
            if (newPosition != null) *newPosition = (ulong)pos;
            return HResult.Ok;
        }
        catch
        {
            return HResult.Fail;
        }
    }
}

/// <summary>ISequentialOutStream + IOutStream wrapper over a managed Stream.</summary>
internal unsafe sealed class OutStreamCom : ComObject
{
    private static readonly IntPtr* VtblPtr = BuildVtbl();
    private static readonly Guid[] Iids = { WellKnown.IidOutStream, WellKnown.IidSequentialOutStream };

    private readonly Stream _stream;

    public OutStreamCom(Stream stream) => _stream = stream;

    protected override IntPtr* Vtbl => VtblPtr;
    protected override Guid[] SupportedIids => Iids;

    private static IntPtr* BuildVtbl()
    {
        var vt = (IntPtr*)NativeMemory.Alloc(6, (nuint)sizeof(IntPtr));
        vt[0] = (IntPtr)(delegate* unmanaged<void*, Guid*, void**, int>)&QueryInterfaceStub;
        vt[1] = (IntPtr)(delegate* unmanaged<void*, uint>)&AddRefStub;
        vt[2] = (IntPtr)(delegate* unmanaged<void*, uint>)&ReleaseStub;
        vt[3] = (IntPtr)(delegate* unmanaged<void*, byte*, uint, uint*, int>)&WriteStub;
        vt[4] = (IntPtr)(delegate* unmanaged<void*, long, uint, ulong*, int>)&SeekStub;
        vt[5] = (IntPtr)(delegate* unmanaged<void*, ulong, int>)&SetSizeStub;
        return vt;
    }

    [UnmanagedCallersOnly]
    private static int QueryInterfaceStub(void* self, Guid* iid, void** outPtr) => QueryInterfaceImpl(self, iid, outPtr);

    [UnmanagedCallersOnly]
    private static uint AddRefStub(void* self) => AddRefImpl(self);

    [UnmanagedCallersOnly]
    private static uint ReleaseStub(void* self) => ReleaseImpl(self);

    [UnmanagedCallersOnly]
    private static int WriteStub(void* self, byte* data, uint size, uint* processed)
    {
        if (processed != null) *processed = 0;
        try
        {
            var obj = (OutStreamCom?)FromNative(self);
            if (obj == null) return HResult.Fail;
            var span = new ReadOnlySpan<byte>(data, checked((int)size));
            obj._stream.Write(span);
            if (processed != null) *processed = size;
            return HResult.Ok;
        }
        catch
        {
            return HResult.Fail;
        }
    }

    [UnmanagedCallersOnly]
    private static int SeekStub(void* self, long offset, uint origin, ulong* newPosition)
    {
        if (newPosition != null) *newPosition = 0;
        try
        {
            var obj = (OutStreamCom?)FromNative(self);
            if (obj == null) return HResult.Fail;
            var seekOrigin = origin switch
            {
                0 => SeekOrigin.Begin,
                1 => SeekOrigin.Current,
                2 => SeekOrigin.End,
                _ => SeekOrigin.Begin,
            };
            long pos = obj._stream.Seek(offset, seekOrigin);
            if (newPosition != null) *newPosition = (ulong)pos;
            return HResult.Ok;
        }
        catch
        {
            return HResult.Fail;
        }
    }

    [UnmanagedCallersOnly]
    private static int SetSizeStub(void* self, ulong newSize)
    {
        try
        {
            var obj = (OutStreamCom?)FromNative(self);
            if (obj == null) return HResult.Fail;
            obj._stream.SetLength((long)newSize);
            return HResult.Ok;
        }
        catch
        {
            return HResult.Fail;
        }
    }
}


/// <summary>
/// ICryptoGetTextPassword - hands the passphrase to 7-Zip.
/// Both crypto interfaces place their single method in the same vtable slot but with
/// different signatures, so each needs its own object.
/// </summary>
internal unsafe class PasswordCom : ComObject
{
    private static readonly IntPtr* VtblPtr = BuildVtbl();
    private static readonly Guid[] Iids = { WellKnown.IidCryptoGetTextPassword };

    protected readonly string Password;

    public PasswordCom(string password) => Password = password;

    protected override IntPtr* Vtbl => VtblPtr;
    protected override Guid[] SupportedIids => Iids;

    private static IntPtr* BuildVtbl()
    {
        // slot 3: CryptoGetTextPassword(BSTR* password)
        var vt = (IntPtr*)NativeMemory.Alloc(4, (nuint)sizeof(IntPtr));
        vt[0] = (IntPtr)(delegate* unmanaged<void*, Guid*, void**, int>)&QueryInterfaceStub;
        vt[1] = (IntPtr)(delegate* unmanaged<void*, uint>)&AddRefStub;
        vt[2] = (IntPtr)(delegate* unmanaged<void*, uint>)&ReleaseStub;
        vt[3] = (IntPtr)(delegate* unmanaged<void*, IntPtr*, int>)&GetPasswordStub;
        return vt;
    }

    [UnmanagedCallersOnly]
    private static int QueryInterfaceStub(void* self, Guid* iid, void** outPtr) => QueryInterfaceImpl(self, iid, outPtr);

    [UnmanagedCallersOnly]
    private static uint AddRefStub(void* self) => AddRefImpl(self);

    [UnmanagedCallersOnly]
    private static uint ReleaseStub(void* self) => ReleaseImpl(self);

    [UnmanagedCallersOnly]
    private static int GetPasswordStub(void* self, IntPtr* password)
    {
        try
        {
            var obj = (PasswordCom?)FromNative(self);
            if (obj == null || password == null) return HResult.InvalidArg;
            *password = Marshal.StringToBSTR(obj.Password);
            return HResult.Ok;
        }
        catch
        {
            return HResult.Fail;
        }
    }
}

/// <summary>ICryptoGetTextPassword2 - same passphrase plus the "password is defined" flag.</summary>
internal unsafe sealed class Password2Com : PasswordCom
{
    private static readonly IntPtr* VtblPtr = BuildVtbl();
    private static readonly Guid[] Iids = { WellKnown.IidCryptoGetTextPassword2 };

    public Password2Com(string password) : base(password) { }

    protected override IntPtr* Vtbl => VtblPtr;
    protected override Guid[] SupportedIids => Iids;

    private static IntPtr* BuildVtbl()
    {
        // slot 3: CryptoGetTextPassword2(int* passwordIsDefined, BSTR* password)
        var vt = (IntPtr*)NativeMemory.Alloc(4, (nuint)sizeof(IntPtr));
        vt[0] = (IntPtr)(delegate* unmanaged<void*, Guid*, void**, int>)&QueryInterfaceStub;
        vt[1] = (IntPtr)(delegate* unmanaged<void*, uint>)&AddRefStub;
        vt[2] = (IntPtr)(delegate* unmanaged<void*, uint>)&ReleaseStub;
        vt[3] = (IntPtr)(delegate* unmanaged<void*, int*, IntPtr*, int>)&GetPassword2Stub;
        return vt;
    }

    [UnmanagedCallersOnly]
    private static int QueryInterfaceStub(void* self, Guid* iid, void** outPtr) => QueryInterfaceImpl(self, iid, outPtr);

    [UnmanagedCallersOnly]
    private static uint AddRefStub(void* self) => AddRefImpl(self);

    [UnmanagedCallersOnly]
    private static uint ReleaseStub(void* self) => ReleaseImpl(self);

    [UnmanagedCallersOnly]
    private static int GetPassword2Stub(void* self, int* passwordIsDefined, IntPtr* password)
    {
        try
        {
            var obj = (Password2Com?)FromNative(self);
            if (obj == null || password == null) return HResult.InvalidArg;
            if (passwordIsDefined != null) *passwordIsDefined = 1;
            *password = Marshal.StringToBSTR(obj.Password);
            return HResult.Ok;
        }
        catch
        {
            return HResult.Fail;
        }
    }
}

/// <summary>Owns both crypto objects and resolves the one matching a requested IID.</summary>
internal sealed class PasswordPair : IDisposable
{
    private readonly PasswordCom _v1;
    private readonly Password2Com _v2;

    public PasswordPair(string password)
    {
        _v1 = new PasswordCom(password);
        _v2 = new Password2Com(password);
    }

    public bool IsDefined => true;

    public ComObject? Resolve(Guid iid) =>
        iid == WellKnown.IidCryptoGetTextPassword ? _v1
        : iid == WellKnown.IidCryptoGetTextPassword2 ? _v2
        : null;

    public void Dispose()
    {
        _v1.Dispose();
        _v2.Dispose();
    }
}
