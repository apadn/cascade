using System.Text;

namespace Cascade.Core.Safety;

/// <summary>
/// Normalises archive entry paths so that nothing can escape the destination folder.
/// Handles absolute paths, drive letters, UNC prefixes, "..", NTFS alternate data streams,
/// reserved device names and trailing dots/spaces.
/// </summary>
public static class PathGuard
{
    private static readonly char[] InvalidFileChars = { '<', '>', ':', '"', '|', '?', '*' };
    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    public static bool IsDangerous(string entryPath, out string reason)
    {
        reason = string.Empty;
        if (string.IsNullOrWhiteSpace(entryPath))
        {
            reason = "empty path";
            return true;
        }

        var p = entryPath.Replace('/', '\\');
        if (p.StartsWith("\\\\", StringComparison.Ordinal) || p.StartsWith("//", StringComparison.Ordinal))
        {
            reason = "UNC path";
            return true;
        }
        if (p.Length >= 2 && p[1] == ':')
        {
            reason = "drive-qualified path";
            return true;
        }
        if (p.StartsWith('\\'))
        {
            reason = "rooted path";
            return true;
        }
        if (p.Contains(":$", StringComparison.Ordinal) || p.Contains(':'))
        {
            reason = "alternate data stream or invalid character";
            return true;
        }

        foreach (var segment in p.Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == "..")
            {
                reason = "parent directory traversal";
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Converts an archive entry path into a safe relative path.
    /// Returns null when the entry must be skipped entirely.
    /// </summary>
    public static string? SanitizeRelative(string entryPath, out bool dangerous)
    {
        dangerous = false;
        var raw = entryPath.Replace('/', '\\');

        if (raw.StartsWith("\\\\", StringComparison.Ordinal))
        {
            dangerous = true;
            raw = raw.TrimStart('\\');
        }
        if (raw.Length >= 2 && raw[1] == ':')
        {
            dangerous = true;
            raw = raw[2..];
        }
        raw = raw.TrimStart('\\');

        var parts = new List<string>();
        foreach (var segment in raw.Split('\\'))
        {
            if (segment.Length == 0 || segment == ".") continue;
            if (segment == "..")
            {
                dangerous = true;
                if (parts.Count > 0) parts.RemoveAt(parts.Count - 1);
                continue;
            }
            parts.Add(CleanSegment(segment));
        }

        if (parts.Count == 0) return null;
        return string.Join('\\', parts);
    }

    private static string CleanSegment(string segment)
    {
        var sb = new StringBuilder(segment.Length);
        foreach (var ch in segment)
        {
            if (ch < 32) continue;
            if (Array.IndexOf(InvalidFileChars, ch) >= 0)
            {
                sb.Append('_');
                continue;
            }
            sb.Append(ch);
        }

        var cleaned = sb.ToString().TrimEnd(' ', '.');
        if (cleaned.Length == 0) cleaned = "_";

        var stem = cleaned;
        int dot = stem.LastIndexOf('.');
        if (dot > 0) stem = stem[..dot];
        if (ReservedNames.Contains(stem))
        {
            cleaned = "_" + cleaned;
        }
        return cleaned;
    }

    /// <summary>Combines a sanitized relative path with the destination root and verifies containment.</summary>
    public static string? Combine(string destinationRoot, string? relative, out bool dangerous)
    {
        dangerous = false;
        if (string.IsNullOrEmpty(relative)) return null;

        var root = Path.GetFullPath(destinationRoot);
        var candidate = Path.GetFullPath(Path.Combine(root, relative));

        var rootWithSep = root.EndsWith(Path.DirectorySeparatorChar)
            ? root
            : root + Path.DirectorySeparatorChar;

        if (!candidate.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(candidate, root, StringComparison.OrdinalIgnoreCase))
        {
            dangerous = true;
            return null;
        }
        return candidate;
    }

    /// <summary>Produces a non-colliding file path by appending " (n)" before the extension.</summary>
    public static string MakeUnique(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) return path;

        var dir = Path.GetDirectoryName(path) ?? string.Empty;
        var name = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);

        for (int i = 1; i < 10_000; i++)
        {
            var candidate = Path.Combine(dir, $"{name} ({i}){ext}");
            if (!File.Exists(candidate) && !Directory.Exists(candidate)) return candidate;
        }
        return Path.Combine(dir, $"{name} ({Guid.NewGuid():N}){ext}");
    }
}
