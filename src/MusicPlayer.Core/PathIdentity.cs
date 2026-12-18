using System.Security.Cryptography;
using System.Text;

namespace MusicPlayer.Core;

/// <summary>
/// Stable track identity derived from the normalized absolute path.
/// </summary>
public static class PathIdentity
{
    public static string Normalize(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception)
        {
            return path.Trim();
        }

        full = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        // Windows file systems are case-insensitive. Canonical casing makes
        // "C:\\A.mp3" and "c:\\a.mp3" resolve to the same id.
        return full.ToUpperInvariant();
    }

    public static string ComputeId(string path)
    {
        string normalized = Normalize(path);
        if (normalized.Length == 0)
        {
            return string.Empty;
        }

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return Convert.ToHexString(hash);
    }

    public static bool SameId(string? left, string? right)
    {
        return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    }
}
