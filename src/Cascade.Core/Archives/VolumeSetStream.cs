namespace Cascade.Core.Archives;

/// <summary>
/// Presents a numbered volume set (name.001, name.002, ...) as one continuous
/// seekable stream so a single-volume decoder can read split archives.
/// </summary>
public sealed class VolumeSetStream : Stream
{
    private readonly List<string> _volumes;
    private readonly long[] _cumulativeEnd;
    private FileStream? _current;
    private int _currentIndex = -1;
    private long _position;

    private VolumeSetStream(List<string> volumes)
    {
        _volumes = volumes;
        _cumulativeEnd = new long[volumes.Count];
        long total = 0;
        for (int i = 0; i < volumes.Count; i++)
        {
            total += new FileInfo(volumes[i]).Length;
            _cumulativeEnd[i] = total;
        }
        Length = total;
    }

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length { get; }
    public IReadOnlyList<string> Volumes => _volumes;

    public override long Position
    {
        get => _position;
        set => Seek(value, SeekOrigin.Begin);
    }

    /// <summary>
    /// Detects a ".001"-style volume set next to the given path.
    /// Returns null when the file is not part of a volume set.
    /// </summary>
    public static VolumeSetStream? TryOpen(string path)
    {
        var full = Path.GetFullPath(path);
        var name = Path.GetFileName(full);
        var dir = Path.GetDirectoryName(full);
        if (dir == null) return null;

        string baseName;
        if (name.EndsWith(".001", StringComparison.OrdinalIgnoreCase))
            baseName = name[..^4];
        else if (name.EndsWith(".000", StringComparison.OrdinalIgnoreCase))
            baseName = name[..^4];
        else
            return null;

        var volumes = new List<string>();
        for (int i = 1; i <= 999; i++)
        {
            var candidate = Path.Combine(dir, $"{baseName}.{i:000}");
            if (!File.Exists(candidate)) break;
            volumes.Add(candidate);
        }

        if (volumes.Count == 0) return null;
        return new VolumeSetStream(volumes);
    }

    private FileStream GetVolume(int index)
    {
        if (_currentIndex == index && _current != null) return _current;
        _current?.Dispose();
        _current = new FileStream(_volumes[index], FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 20);
        _currentIndex = index;
        return _current;
    }

    private int IndexForPosition(long pos)
    {
        for (int i = 0; i < _cumulativeEnd.Length; i++)
        {
            if (pos < _cumulativeEnd[i]) return i;
        }
        return _cumulativeEnd.Length - 1;
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(new Span<byte>(buffer, offset, count));

    public override int Read(Span<byte> buffer)
    {
        int totalRead = 0;
        while (buffer.Length > 0 && _position < Length)
        {
            int index = IndexForPosition(_position);
            long volumeStart = index == 0 ? 0 : _cumulativeEnd[index - 1];
            var volume = GetVolume(index);
            volume.Position = _position - volumeStart;

            long remainingInVolume = _cumulativeEnd[index] - _position;
            int toRead = (int)Math.Min(buffer.Length, Math.Min(remainingInVolume, int.MaxValue));
            int read = volume.Read(buffer[..toRead]);
            if (read <= 0) break;

            _position += read;
            totalRead += read;
            buffer = buffer[read..];
        }
        return totalRead;
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        long target = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _position + offset,
            SeekOrigin.End => Length + offset,
            _ => throw new ArgumentOutOfRangeException(nameof(origin)),
        };
        _position = Math.Clamp(target, 0, Length);
        return _position;
    }

    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _current?.Dispose();
            _current = null;
        }
        base.Dispose(disposing);
    }
}
