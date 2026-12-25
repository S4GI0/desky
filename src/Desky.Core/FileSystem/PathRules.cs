namespace Desky.Core.FileSystem;

/// <summary>Path comparison with Windows semantics (case-insensitive). Accepts both separators so it can be tested on any OS.</summary>
public static class PathRules
{
    private static readonly char[] Separators = ['\\', '/'];

    public static string Normalize(string path)
    {
        var full = Path.GetFullPath(path.Trim().Trim('"'));
        return Path.TrimEndingDirectorySeparator(full);
    }

    public static bool AreSame(string? a, string? b)
    {
        if (a is null || b is null) return a is null && b is null;
        return string.Equals(Canonical(a), Canonical(b), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True when <paramref name="path"/> is strictly inside <paramref name="ancestor"/>.</summary>
    public static bool IsInside(string path, string ancestor) =>
        Canonical(path).StartsWith(Canonical(ancestor) + "\\", StringComparison.OrdinalIgnoreCase);

    /// <summary>Splits a shell parsing name into parent directory and leaf. Parent is null when there is no separator.</summary>
    public static (string? Parent, string Leaf) Split(string path)
    {
        var trimmed = path.TrimEnd(Separators);
        var i = trimmed.LastIndexOfAny(Separators);
        return i < 0 ? (null, trimmed) : (trimmed[..i], trimmed[(i + 1)..]);
    }

    private static string Canonical(string path)
    {
        var p = path.Trim().Replace('/', '\\');
        if (p.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) p = @"\\" + p[8..];
        else if (p.StartsWith(@"\\?\", StringComparison.Ordinal)) p = p[4..];
        return p.TrimEnd('\\');
    }
}
