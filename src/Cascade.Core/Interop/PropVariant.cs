using System.Runtime.InteropServices;

namespace Cascade.Core.Interop;

internal enum VarType : ushort
{
    Empty = 0,
    Null = 1,
    I4 = 3,
    Bstr = 8,
    Bool = 11,
    UI4 = 19,
    I8 = 20,
    UI8 = 21,
    FileTime = 64,
}

/// <summary>PROPVARIANT as defined by the 7-Zip SDK (24 bytes on x64).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct PropVariant
{
    public ushort vt;
    public ushort reserved1;
    public ushort reserved2;
    public ushort reserved3;
    public IntPtr value;      // union payload (lo)
    public IntPtr valueHigh;  // union payload (hi) - only used for 16-byte types

    public static PropVariant Create()
    {
        var pv = new PropVariant();
        pv.vt = (ushort)VarType.Empty;
        return pv;
    }

    public readonly string? AsString() => vt == (ushort)VarType.Bstr && value != IntPtr.Zero
        ? Marshal.PtrToStringBSTR(value)
        : null;

    public readonly ulong AsUInt64() => vt switch
    {
        (ushort)VarType.UI8 => (ulong)value.ToInt64(),
        (ushort)VarType.I8 => (ulong)value.ToInt64(),
        (ushort)VarType.UI4 => (uint)value.ToInt64(),
        (ushort)VarType.I4 => (uint)value.ToInt64(),
        (ushort)VarType.Bool => (ushort)value.ToInt64() != 0 ? 1UL : 0UL,
        _ => 0UL,
    };

    public readonly uint AsUInt32() => (uint)AsUInt64();

    public readonly bool AsBool() => vt switch
    {
        (ushort)VarType.Bool => (short)value.ToInt64() != 0,
        (ushort)VarType.UI4 => (uint)value.ToInt64() != 0,
        (ushort)VarType.Empty or (ushort)VarType.Null => false,
        _ => AsUInt64() != 0,
    };

    /// <summary>FILETIME (100ns ticks since 1601) converted to local DateTime.</summary>
    public readonly DateTime? AsFileTime()
    {
        if (vt != (ushort)VarType.FileTime || value.ToInt64() == 0) return null;
        try
        {
            return DateTime.FromFileTimeUtc(value.ToInt64()).ToLocalTime();
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    public void Clear()
    {
        if (vt == (ushort)VarType.Bstr && value != IntPtr.Zero)
        {
            Marshal.FreeBSTR(value);
        }
        vt = (ushort)VarType.Empty;
        value = IntPtr.Zero;
        valueHigh = IntPtr.Zero;
    }
}
