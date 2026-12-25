namespace Desky.Core.Layout;

/// <param name="Targets">Where every icon with a remembered position belongs, including those already there.</param>
/// <param name="Moves">Only the icons that have to move.</param>
/// <param name="Adapted">The layout was saved on another monitor arrangement or icon spacing and was converted.</param>
public sealed record LayoutPlan(
    IReadOnlyDictionary<ItemKey, PixelPoint> Targets,
    IReadOnlyList<IconMove> Moves,
    int Matched, int New, int Missing, bool Adapted);

/// <summary>Pure function from (saved layout, what is on screen) to icon moves.</summary>
public static class LayoutPlanner
{
    public static LayoutPlan Plan(IconLayout saved, DesktopSnapshot live)
    {
        var (matches, unmatched) = Match(saved, live);
        var adapted = saved.Topology.Key != live.Topology.Key || saved.Spacing != live.Spacing;
        var grid = new CellGrid(live);
        var targets = new Dictionary<ItemKey, PixelPoint>();
        var overflow = new List<(DesktopItem Item, PixelPoint Wanted)>();

        // 1. Remembered icons go exactly where they were (converted if the screen changed).
        foreach (var (item, entry) in matches.OrderBy(m => m.Entry.Position.X).ThenBy(m => m.Entry.Position.Y))
        {
            var wanted = adapted ? Convert(entry.Position, saved, live) : entry.Position;
            // Converted icons may collide or fall off a smaller screen. An exact layout is trusted, overlaps included,
            // as long as the icon is reachable.
            if (!grid.IsOnScreen(wanted, wholeCell: adapted) || (adapted && grid.IsTaken(wanted))) { overflow.Add((item, wanted)); continue; }
            targets[item.Key] = wanted;
            grid.Take(wanted);
        }
        foreach (var (item, wanted) in overflow)
        {
            var spot = grid.FindNearestFree(wanted) ?? item.Position;
            targets[item.Key] = spot;
            grid.Take(spot);
        }

        // 2. New icons stay where Explorer put them unless that spot belongs to a remembered icon.
        var moves = new List<IconMove>();
        var displaced = new List<DesktopItem>();
        foreach (var item in unmatched)
        {
            if (grid.IsTaken(item.Position)) displaced.Add(item);
            else grid.Take(item.Position);
        }
        foreach (var item in displaced)
        {
            if (grid.FindFirstFree(item.Position) is not { } spot) continue;
            grid.Take(spot);
            moves.Add(new IconMove(item.Key, spot));
        }

        var liveByKey = new Dictionary<ItemKey, DesktopItem>();
        foreach (var item in live.Items) liveByKey[item.Key] = item;
        moves.InsertRange(0, targets.Where(t => liveByKey[t.Key].Position != t.Value).Select(t => new IconMove(t.Key, t.Value)));
        return new LayoutPlan(targets, moves, matches.Count, unmatched.Count, saved.Items.Count - matches.Count, adapted);
    }

    /// <summary>Name first, then file id: names are reliable everywhere, file ids catch renames but are not stable on every file system.</summary>
    private static (List<(DesktopItem Item, LayoutItem Entry)> Matches, List<DesktopItem> Unmatched) Match(IconLayout saved, DesktopSnapshot live)
    {
        var byKey = new Dictionary<ItemKey, LayoutItem>();
        foreach (var entry in saved.Items) byKey.TryAdd(entry.Key, entry);
        var matches = new List<(DesktopItem, LayoutItem)>();
        var rest = new List<DesktopItem>();
        foreach (var item in live.Items.DistinctBy(i => i.Key))
        {
            if (byKey.Remove(item.Key, out var entry)) matches.Add((item, entry));
            else rest.Add(item);
        }

        var byId = new Dictionary<string, LayoutItem>(StringComparer.Ordinal);
        foreach (var entry in byKey.Values.Where(e => e.FileId is not null)) byId.TryAdd(entry.FileId!, entry);
        var unmatched = new List<DesktopItem>();
        foreach (var item in rest)
        {
            if (item.FileId is not null && byId.Remove(item.FileId, out var entry)) matches.Add((item, entry));
            else unmatched.Add(item);
        }
        return (matches, unmatched);
    }

    /// <summary>Keeps the icon in the same grid cell of the corresponding monitor.</summary>
    private static PixelPoint Convert(PixelPoint p, IconLayout saved, DesktopSnapshot live)
    {
        var from = FindMonitor(saved.Topology, p);
        var to = Counterpart(from, saved.Topology, live.Topology);
        if (from is null || to is null) return p;
        var scaleX = saved.Spacing.IsValid && live.Spacing.IsValid ? (double)live.Spacing.X / saved.Spacing.X : (double)to.Dpi / from.Dpi;
        var scaleY = saved.Spacing.IsValid && live.Spacing.IsValid ? (double)live.Spacing.Y / saved.Spacing.Y : (double)to.Dpi / from.Dpi;
        return new PixelPoint(
            to.WorkArea.Left + (int)Math.Round((p.X - from.WorkArea.Left) * scaleX),
            to.WorkArea.Top + (int)Math.Round((p.Y - from.WorkArea.Top) * scaleY));
    }

    internal static MonitorLayout? FindMonitor(DisplayTopology topology, PixelPoint p) =>
        topology.Monitors.FirstOrDefault(m => m.Bounds.Contains(p))
        ?? topology.Monitors.FirstOrDefault(m => m.IsPrimary)
        ?? topology.Monitors.FirstOrDefault();

    private static MonitorLayout? Counterpart(MonitorLayout? from, DisplayTopology before, DisplayTopology after)
    {
        var primary = after.Monitors.FirstOrDefault(m => m.IsPrimary) ?? after.Monitors.FirstOrDefault();
        if (from is null || from.IsPrimary) return primary;
        static List<MonitorLayout> Secondary(DisplayTopology t) =>
            t.Monitors.Where(m => !m.IsPrimary).OrderBy(m => m.Bounds.Left).ThenBy(m => m.Bounds.Top).ToList();
        var index = Secondary(before).IndexOf(from);
        var candidates = Secondary(after);
        return index >= 0 && index < candidates.Count ? candidates[index] : primary;
    }

    /// <summary>Occupancy tracking plus enumeration of free cells aligned with the icons already on screen.</summary>
    private sealed class CellGrid
    {
        private const int FallbackSpacing = 100;
        private readonly DisplayTopology _topology;
        private readonly GridSpacing _spacing;
        private readonly List<PixelPoint> _taken = [];
        private readonly PixelPoint _phase;

        public CellGrid(DesktopSnapshot live)
        {
            _topology = live.Topology;
            _spacing = live.Spacing.IsValid ? live.Spacing : new GridSpacing(FallbackSpacing, FallbackSpacing);
            // Explorer insets icons inside their cell; reuse the most common inset so filler icons line up with the rest.
            _phase = live.Items
                .Select(i => (i.Position, Monitor: _topology.Monitors.FirstOrDefault(m => m.WorkArea.Contains(i.Position))))
                .Where(x => x.Monitor is not null)
                .Select(x => new PixelPoint((x.Position.X - x.Monitor!.WorkArea.Left) % _spacing.X, (x.Position.Y - x.Monitor.WorkArea.Top) % _spacing.Y))
                .GroupBy(p => p).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
        }

        public void Take(PixelPoint p) => _taken.Add(p);

        public bool IsTaken(PixelPoint p) =>
            _taken.Any(t => Math.Abs(t.X - p.X) < _spacing.X * 0.6 && Math.Abs(t.Y - p.Y) < _spacing.Y * 0.6);

        /// <summary>
        /// A position the user chose only has to stay reachable, so half a cell is enough.
        /// A converted position is Desky's choice and must fit completely.
        /// </summary>
        public bool IsOnScreen(PixelPoint p, bool wholeCell)
        {
            var part = wholeCell ? 1.0 : 0.5;
            var corner = new PixelPoint(p.X + (int)(_spacing.X * part) - 1, p.Y + (int)(_spacing.Y * part) - 1);
            return _topology.Monitors.Count == 0 || _topology.Monitors.Any(m => m.Bounds.Contains(corner) && (!wholeCell || m.Bounds.Contains(p)));
        }

        public PixelPoint? FindNearestFree(PixelPoint near) => Free(near)
            .OrderBy(c => Math.Pow(c.X - near.X, 2) + Math.Pow(c.Y - near.Y, 2))
            .Select(c => (PixelPoint?)c).FirstOrDefault();

        /// <summary>Explorer's own order: top to bottom, then left to right.</summary>
        public PixelPoint? FindFirstFree(PixelPoint sameMonitorAs) => Free(sameMonitorAs).Select(c => (PixelPoint?)c).FirstOrDefault();

        private IEnumerable<PixelPoint> Free(PixelPoint near)
        {
            var preferred = FindMonitor(_topology, near);
            // Falls through to other monitors only when the preferred one is full.
            foreach (var monitor in _topology.Monitors.OrderByDescending(m => m == preferred))
            {
                var any = false;
                for (var x = monitor.WorkArea.Left + _phase.X; x + _spacing.X <= monitor.WorkArea.Right; x += _spacing.X)
                    for (var y = monitor.WorkArea.Top + _phase.Y; y + _spacing.Y <= monitor.WorkArea.Bottom; y += _spacing.Y)
                        if (new PixelPoint(x, y) is var cell && !IsTaken(cell)) { any = true; yield return cell; }
                if (any) yield break;
            }
        }
    }
}
