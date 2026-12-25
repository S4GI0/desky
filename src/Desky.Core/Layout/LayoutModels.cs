using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Desky.Core.FileSystem;

namespace Desky.Core.Layout;

public readonly record struct PixelPoint(int X, int Y);

public readonly record struct PixelRect(int Left, int Top, int Right, int Bottom)
{
    [JsonIgnore] public int Width => Right - Left;
    [JsonIgnore] public int Height => Bottom - Top;
    public bool Contains(PixelPoint p) => p.X >= Left && p.X < Right && p.Y >= Top && p.Y < Bottom;
}

/// <summary>One monitor in physical pixels, relative to the top-left of the virtual screen (the desktop view's coordinate space).</summary>
public sealed record MonitorLayout(PixelRect Bounds, PixelRect WorkArea, int Dpi, bool IsPrimary);

public sealed record DisplayTopology(IReadOnlyList<MonitorLayout> Monitors)
{
    /// <summary>Identifies a monitor arrangement by geometry and DPI. Work areas are excluded so moving the taskbar keeps the layout.</summary>
    [JsonIgnore]
    public string Key
    {
        get
        {
            var text = string.Join(';', Monitors
                .OrderBy(m => m.Bounds.Left).ThenBy(m => m.Bounds.Top)
                .Select(m => FormattableString.Invariant($"{m.Bounds.Left},{m.Bounds.Top},{m.Bounds.Right},{m.Bounds.Bottom}@{m.Dpi}{(m.IsPrimary ? "p" : "")}")));
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];
        }
    }
}

/// <summary>Distance between icon cells, as reported by IFolderView::GetSpacing.</summary>
public readonly record struct GridSpacing(int X, int Y)
{
    [JsonIgnore] public bool IsValid => X > 0 && Y > 0;
}

public enum ItemKind
{
    /// <summary>A file or folder in the profile directory. Value is its file name.</summary>
    Profile,
    /// <summary>A file or folder in the shared Public Desktop. Value is its file name.</summary>
    Public,
    /// <summary>A virtual shell object such as Recycle Bin. Value is its parsing name, e.g. "::{645FF040-…}".</summary>
    Virtual,
}

/// <summary>Stable identity of a desktop item, derived from its shell parsing name (never its display name or index).</summary>
public sealed record ItemKey(ItemKind Kind, string Value)
{
    public bool Equals(ItemKey? other) => other is not null && Kind == other.Kind && string.Equals(Value, other.Value, StringComparison.OrdinalIgnoreCase);
    public override int GetHashCode() => HashCode.Combine(Kind, StringComparer.OrdinalIgnoreCase.GetHashCode(Value));

    public static ItemKey FromParsingName(string parsingName, string? publicDesktop)
    {
        if (parsingName.StartsWith("::", StringComparison.Ordinal)) return new ItemKey(ItemKind.Virtual, parsingName);
        var (parent, leaf) = PathRules.Split(parsingName);
        if (parent is null) return new ItemKey(ItemKind.Virtual, parsingName);
        return new ItemKey(publicDesktop is not null && PathRules.AreSame(parent, publicDesktop) ? ItemKind.Public : ItemKind.Profile, leaf);
    }
}

/// <param name="FileId">Volume serial + NTFS/ReFS file id when available: survives renames.</param>
public sealed record LayoutItem(ItemKey Key, string? FileId, PixelPoint Position);

/// <summary>Saved icon positions for one profile on one monitor arrangement.</summary>
public sealed record IconLayout(
    DisplayTopology Topology,
    GridSpacing Spacing,
    bool AutoArrange,
    bool SnapToGrid,
    DateTimeOffset CapturedAt,
    IReadOnlyList<LayoutItem> Items);

public sealed record ProfileLayouts(int SchemaVersion, IReadOnlyList<IconLayout> Layouts)
{
    public const int CurrentSchema = 1;
    public static readonly ProfileLayouts Empty = new(CurrentSchema, []);
}

/// <param name="ParentPath">Directory part of the parsing name; null for virtual items.</param>
public sealed record DesktopItem(ItemKey Key, string? ParentPath, string? FileId, PixelPoint Position);

/// <summary>What Explorer is showing right now.</summary>
public sealed record DesktopSnapshot(
    IReadOnlyList<DesktopItem> Items,
    DisplayTopology Topology,
    GridSpacing Spacing,
    bool AutoArrange,
    bool SnapToGrid,
    bool IconsHidden);

public sealed record IconMove(ItemKey Key, PixelPoint Target);
