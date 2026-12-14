namespace Cascade.Core.Safety;

/// <summary>
/// Decompression bomb detection: compares the bytes produced with the bytes consumed.
/// A floor keeps legitimate highly compressible data (logs, sparse images, DB dumps)
/// from tripping the guard on small archives.
/// </summary>
public static class BombGuard
{
    /// <summary>Ratio checks only start once this many bytes have been produced.</summary>
    public const long FloorBytes = 32L * 1024 * 1024;

    public static bool Exceeded(long written, long packed, int ratio)
    {
        if (ratio <= 0) return false;
        if (packed <= 0) return false;
        if (written < FloorBytes) return false;
        return written / (double)packed > ratio;
    }
}
