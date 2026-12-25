using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Desky.Core.Updates;

/// <summary>A Semantic Versioning 2.0 version. Decides what counts as newer, so an update can never be a downgrade.</summary>
public sealed partial class AppVersion : IComparable<AppVersion>
{
    [GeneratedRegex(@"^(0|[1-9]\d{0,8})\.(0|[1-9]\d{0,8})\.(0|[1-9]\d{0,8})(?:-([0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?(?:\+[0-9A-Za-z.-]+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern { get; }

    private readonly int[] _core;
    private readonly string[] _pre;

    private AppVersion(int[] core, string[] pre) => (_core, _pre) = (core, pre);

    public bool IsPrerelease => _pre.Length > 0;

    public static bool TryParse(string? text, [NotNullWhen(true)] out AppVersion? version)
    {
        version = null;
        if (text is null || text.Length > 100 || Pattern.Match(text) is not { Success: true } m) return false;
        var pre = m.Groups[4].Success ? m.Groups[4].Value.Split('.') : [];
        version = new AppVersion([.. Enumerable.Range(1, 3).Select(i => int.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture))], pre);
        return true;
    }

    public static AppVersion Parse(string text) => TryParse(text, out var version) ? version : throw new FormatException("Not a version.");

    public int CompareTo(AppVersion? other)
    {
        if (other is null) return 1;
        for (var i = 0; i < 3; i++)
            if (_core[i].CompareTo(other._core[i]) is not 0 and var c) return c;
        if (!IsPrerelease || !other.IsPrerelease) return other.IsPrerelease.CompareTo(IsPrerelease);
        for (var i = 0; i < Math.Min(_pre.Length, other._pre.Length); i++)
        {
            var (a, b) = (_pre[i], other._pre[i]);
            var (aNumber, bNumber) = (a.All(char.IsAsciiDigit), b.All(char.IsAsciiDigit));
            var c = aNumber && bNumber ? System.Numerics.BigInteger.Parse(a, CultureInfo.InvariantCulture).CompareTo(System.Numerics.BigInteger.Parse(b, CultureInfo.InvariantCulture))
                : aNumber != bNumber ? (aNumber ? -1 : 1) : string.CompareOrdinal(a, b);
            if (c != 0) return c;
        }
        return _pre.Length.CompareTo(other._pre.Length);
    }

    public override string ToString() => string.Join('.', _core) + (IsPrerelease ? "-" + string.Join('.', _pre) : "");
}
