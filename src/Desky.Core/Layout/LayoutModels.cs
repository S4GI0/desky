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

/// <param name="Format">Together with Id the documented property key of the column, for example the name or the date.</param>
public sealed record SortKey(Guid Format, uint Id, bool Descending);

/// <summary>
/// What the user sets in the desktop's own View and Sort menus. Explorer keeps one such set for whatever folder the desktop shows,
/// so Desky remembers one per profile.
/// </summary>
/// <param name="Mode">FOLDERVIEWMODE. The desktop uses 1, icons.</param>
/// <param name="IconSize">As Explorer reports it, before scaling: 48 for medium icons at any DPI.</param>
/// <param name="IconsHidden">"Show desktop icons" is off. Not to be confused with hiding them during a switch.</param>
public sealed record DesktopViewState(int Mode, int IconSize, bool AutoArrange, bool SnapToGrid, bool IconsHidden, IReadOnlyList<SortKey> Sort)
{
    /// <summary>What Windows itself starts with: medium icons, aligned to the grid, sorted by name.</summary>
    public static readonly DesktopViewState Default = new(1, 48, false, true, false, [new(new("B725F130-47EF-101A-A5F1-02608C9EEBAC"), 10, false)]);

    /// <summary>The file could be damaged or edited. Explorer gets only values that its own menus could have produced.</summary>
    [JsonIgnore] public bool IsValid => Mode is >= 1 and <= 8 && IconSize is >= 16 and <= 256 && Sort is { Count: <= 8 } && Sort.All(s => s is not null);

    /// <summary>Lists have no equality by content.</summary>
    public bool Equals(DesktopViewState? other) => other is not null && (Mode, IconSize, AutoArrange, SnapToGrid, IconsHidden) ==
        (other.Mode, other.IconSize, other.AutoArrange, other.SnapToGrid, other.IconsHidden) && Sort.SequenceEqual(other.Sort);
    public override int GetHashCode() => HashCode.Combine(Mode, IconSize, AutoArrange, SnapToGrid, IconsHidden, Sort.Count);
}

/// <summary>Saved icon positions and view settings for one profile on one monitor arrangement.</summary>
/// <param name="AutoArrange">Whether Items were placed by Explorer and not by the user. The user's setting is in View.</param>
public sealed record IconLayout(
    DisplayTopology Topology,
    GridSpacing Spacing,
    bool AutoArrange,
    bool SnapToGrid,
    DateTimeOffset CapturedAt,
    IReadOnlyList<LayoutItem> Items,
    DesktopViewState? View = null)
{
    /// <summary>Files from before 0.5.0 lack the view. Then everything that was shared until now stays as it is.</summary>
    public DesktopViewState ViewOr(DesktopViewState current) => View is { IsValid: true } ? View : current with { AutoArrange = AutoArrange, SnapToGrid = SnapToGrid };
}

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
    DesktopViewState View)
{
    public bool AutoArrange => View.AutoArrange;
    public bool SnapToGrid => View.SnapToGrid;
    public bool IconsHidden => View.IconsHidden;
}

public sealed record IconMove(ItemKey Key, PixelPoint Target);
