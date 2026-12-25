using Desky.Core.FileSystem;
using Desky.Core.Layout;
using Desky.Core.Switching;

namespace Desky.Core.Tests;

public sealed class LayoutTests : IDisposable
{
    private static readonly GridSpacing Spacing = new(100, 100);
    private readonly TempFolder _temp = new();
    private readonly FastClock _clock = new();
    public void Dispose() => _temp.Dispose();

    private static ItemKey Key(string name) => new(ItemKind.Profile, name);
    private static DesktopItem Live(string name, int x, int y, string? id = null) => new(Key(name), @"C:\d", id, new(x, y));
    private static LayoutItem Saved(string name, int x, int y, string? id = null) => new(Key(name), id, new(x, y));
    private static DesktopSnapshot Snapshot(DisplayTopology t, GridSpacing s, params DesktopItem[] items) => new(items, t, s, DesktopViewState.Default);
    private static IconLayout Layout(DisplayTopology t, params LayoutItem[] items) => new(t, Spacing, false, true, DateTimeOffset.UnixEpoch, items);
    private static readonly DisplayTopology Hd = Screens.Single(1920, 1080);

    [Fact]
    public void Only_icons_that_are_out_of_place_move()
    {
        var plan = LayoutPlanner.Plan(Layout(Hd, Saved("a", 0, 0), Saved("b", 500, 500)), Snapshot(Hd, Spacing, Live("a", 0, 0), Live("B", 0, 100)));
        Assert.Equal(new IconMove(Key("b"), new(500, 500)), Assert.Single(plan.Moves));
    }

    [Fact]
    public void A_renamed_file_keeps_its_place()
    {
        var plan = LayoutPlanner.Plan(Layout(Hd, Saved("old.txt", 700, 200, "id1")), Snapshot(Hd, Spacing, Live("new.txt", 0, 0, "id1")));
        Assert.Equal(new PixelPoint(700, 200), Assert.Single(plan.Moves).Target);
        Assert.Equal((1, 0, 0), (plan.Matched, plan.New, plan.Missing));
    }

    [Fact]
    public void The_name_wins_over_the_file_id()
    {
        // Some cloud file systems hand out new ids, which may then coincide with another file's old id.
        var plan = LayoutPlanner.Plan(Layout(Hd, Saved("a", 100, 0, "1"), Saved("b", 200, 0, "2")), Snapshot(Hd, Spacing, Live("a", 0, 0, "2"), Live("b", 0, 0, "1")));
        Assert.Equal(new PixelPoint(100, 0), plan.Targets[Key("a")]);
        Assert.Equal(new PixelPoint(200, 0), plan.Targets[Key("b")]);
    }

    [Fact]
    public void A_new_file_stays_put_unless_it_sits_on_a_remembered_spot()
    {
        var saved = Layout(Hd, Saved("a", 0, 0), Saved("gone", 300, 300));
        var free = LayoutPlanner.Plan(saved, Snapshot(Hd, Spacing, Live("a", 0, 0), Live("new", 0, 100)));
        Assert.Empty(free.Moves);
        Assert.Equal((1, 1, 1), (free.Matched, free.New, free.Missing));

        var blocked = LayoutPlanner.Plan(saved, Snapshot(Hd, Spacing, Live("a", 0, 100), Live("new", 0, 0)));
        Assert.Equal(new PixelPoint(0, 0), blocked.Moves.Single(m => m.Key == Key("a")).Target);
        Assert.Equal(new PixelPoint(0, 100), blocked.Moves.Single(m => m.Key == Key("new")).Target);
    }

    [Fact]
    public void Dpi_change_keeps_grid_cells()
    {
        var plan = LayoutPlanner.Plan(Layout(Hd, Saved("a", 310, 205)), Snapshot(Screens.Single(3840, 2160, 192), new(200, 200), Live("a", 0, 0)));
        Assert.True(plan.Adapted);
        Assert.Equal(new PixelPoint(620, 410), plan.Targets[Key("a")]);
    }

    [Fact]
    public void Shrinking_the_screen_keeps_every_icon_visible_and_separate()
    {
        var items = Enumerable.Range(0, 60).Select(i => Saved($"f{i}", i / 10 * 300, i % 10 * 100)).ToArray();
        var small = Screens.Single(1280, 720);
        var plan = LayoutPlanner.Plan(Layout(Hd, items), Snapshot(small, Spacing, items.Select(i => Live(i.Key.Value, 0, 0)).ToArray()));
        Assert.Equal(60, plan.Targets.Values.Distinct().Count());
        Assert.All(plan.Targets.Values, p => Assert.True(p.X >= 0 && p.X + 100 <= 1280 && p.Y >= 0 && p.Y + 100 <= 720, p.ToString()));
    }

    [Fact]
    public void Icons_from_an_unplugged_monitor_move_to_the_primary_one()
    {
        var two = new DisplayTopology([
            new(new(0, 0, 1920, 1080), new(0, 0, 1920, 1080), 96, false),
            new(new(1920, 0, 3840, 1080), new(1920, 0, 3840, 1080), 96, true)]);
        var plan = LayoutPlanner.Plan(Layout(two, Saved("main", 2020, 100), Saved("side", 100, 100)), Snapshot(Hd, Spacing, Live("main", 0, 0), Live("side", 0, 0)));
        var spots = new[] { plan.Targets[Key("main")], plan.Targets[Key("side")] };
        Assert.Contains(new PixelPoint(100, 100), spots);
        Assert.Equal(2, spots.Distinct().Count());
        Assert.All(spots, p => Assert.True(p.X < 1920));
    }

    [Fact]
    public void Unknown_displays_and_spacing_do_not_break_planning()
    {
        var plan = LayoutPlanner.Plan(Layout(Hd, Saved("a", 50, 60)), Snapshot(new DisplayTopology([]), default, Live("a", 0, 0), Live("b", 50, 60)));
        Assert.Equal(new PixelPoint(50, 60), plan.Targets[Key("a")]);
    }

    [Theory]
    [InlineData("::{645FF040-5081-101B-9F08-00AA002F954E}", ItemKind.Virtual, "::{645FF040-5081-101B-9F08-00AA002F954E}")]
    [InlineData(@"C:\Users\Public\Desktop\App.lnk", ItemKind.Public, "App.lnk")]
    [InlineData(@"G:\My Drive\Universal\notes.txt", ItemKind.Profile, "notes.txt")]
    [InlineData(@"\\nas\share\desk\Folder", ItemKind.Profile, "Folder")]
    public void Items_are_identified_by_parsing_name(string parsing, ItemKind kind, string value) =>
        Assert.Equal(new ItemKey(kind, value), ItemKey.FromParsingName(parsing, @"c:\users\public\desktop\"));

    [Fact]
    public void Topology_key_ignores_order_and_taskbar_but_not_scaling()
    {
        MonitorLayout a = new(new(0, 0, 100, 100), new(0, 0, 100, 90), 96, true), b = new(new(100, 0, 200, 100), new(100, 0, 200, 100), 96, false);
        var key = new DisplayTopology([a, b]).Key;
        Assert.Equal(key, new DisplayTopology([b, a with { WorkArea = a.Bounds }]).Key);
        Assert.NotEqual(key, new DisplayTopology([a with { Dpi = 144 }, b]).Key);
    }

    [Fact]
    public void Layouts_survive_serialization()
    {
        var store = new LayoutStore(_temp.Path, _clock);
        var id = Guid.NewGuid();
        store.Save(id, Snapshot(Hd, Spacing, Live("çalışma ünïcode 文件.txt", -20, 40, "7:ab"),
            new DesktopItem(new(ItemKind.Virtual, "::{X}"), null, null, new(1, 2))), ["a"]);
        var loaded = new LayoutStore(_temp.Path, _clock).Find(id, Hd)!;
        Assert.Equal(Hd.Key, loaded.Topology.Key);
        Assert.Equal(Spacing, loaded.Spacing);
        Assert.Equal(new LayoutItem(Key("çalışma ünïcode 文件.txt"), "7:ab", new(-20, 40)), loaded.Items[0]);
        Assert.Equal(ItemKind.Virtual, loaded.Items[1].Key.Kind);
    }

    [Fact]
    public void Each_monitor_arrangement_has_its_own_layout_with_the_latest_as_fallback()
    {
        var store = new LayoutStore(_temp.Path, _clock);
        var id = Guid.NewGuid();
        var laptop = Screens.Single(1366, 768);
        store.Save(id, Snapshot(Hd, Spacing, Live("a", 900, 900)), ["a"]);
        _clock.Advance(TimeSpan.FromMinutes(1));
        store.Save(id, Snapshot(laptop, Spacing, Live("a", 100, 100)), ["a"]);
        Assert.Equal(new PixelPoint(900, 900), store.Find(id, Hd)!.Items[0].Position);
        Assert.Equal(new PixelPoint(100, 100), store.Find(id, Screens.Single(800, 600))!.Items[0].Position);
    }

    [Fact]
    public void Only_the_latest_layout_is_kept_and_deleted_files_are_forgotten()
    {
        var store = new LayoutStore(_temp.Path, _clock);
        var id = Guid.NewGuid();
        store.Save(id, Snapshot(Hd, Spacing, Live("deleted", 400, 400), Live("late", 300, 300), Live("old", 100, 0, "9")), ["deleted", "late", "old"]);
        _clock.Advance(TimeSpan.FromMinutes(1));
        // "late" is in the folder, but Explorer hasn't listed it yet.
        store.Save(id, Snapshot(Hd, Spacing, Live("renamed", 100, 0, "9")), ["LATE", "renamed"]);
        Assert.Equal(["late", "renamed"], store.Find(id, Hd)!.Items.Select(i => i.Key.Value).Order());
        Assert.Single(store.Load(id).Layouts);
        Assert.DoesNotContain("deleted", File.ReadAllText(Path.Combine(_temp.Path, $"{id:N}.json")));
    }

    [Fact]
    public void An_empty_folder_does_not_erase_a_layout()
    {
        // A cloud drive may be mounted before it lists its files.
        var store = new LayoutStore(_temp.Path, _clock);
        var id = Guid.NewGuid();
        store.Save(id, Snapshot(Hd, Spacing, Live("a", 100, 100)), ["a"]);
        Assert.Equal(LayoutSaveResult.KeptEarlier, store.Save(id, Snapshot(Hd, Spacing), []));
        Assert.Single(store.Latest(id)!.Items);
    }

    [Fact]
    public void Layouts_of_version_0_2_can_be_read()
    {
        var id = Guid.NewGuid();
        File.WriteAllText(Path.Combine(_temp.Path, $"{id:N}.json"), """
            {"schemaVersion":1,"layouts":[{"topology":{"monitors":[]},"spacing":{"x":100,"y":100},"autoArrange":false,"snapToGrid":true,"capturedAt":"2026-12-24T10:00:00+00:00",
            "items":[{"key":{"kind":"Profile","value":"a"},"position":{"x":5,"y":6},"lastSeen":"2026-12-24T10:00:00+00:00"}]}]}
            """);
        Assert.Equal(new PixelPoint(5, 6), new LayoutStore(_temp.Path, _clock).Latest(id)!.Items[0].Position);
    }

    [Fact]
    public void A_view_that_is_not_ready_never_replaces_a_layout()
    {
        var store = new LayoutStore(_temp.Path, _clock);
        var id = Guid.NewGuid();
        store.Save(id, Snapshot(Hd, Spacing, Live("a", 100, 100)), ["a"]);
        Assert.Equal(LayoutSaveResult.ViewNotReady, store.Save(id, Snapshot(Hd, new GridSpacing(0, 0)), ["a"]));
        Assert.Single(store.Latest(id)!.Items);
    }

    [Fact]
    public void Auto_arranged_or_hidden_icons_do_not_replace_a_manual_layout()
    {
        var store = new LayoutStore(_temp.Path, _clock);
        var id = Guid.NewGuid();
        Assert.Equal(LayoutSaveResult.Saved, store.Save(id, Snapshot(Hd, Spacing, Live("a", 900, 900)), ["a"]));
        Assert.Equal(LayoutSaveResult.KeptEarlier, store.Save(id, Snapshot(Hd, Spacing, Live("a", 0, 0)) with { View = DesktopViewState.Default with { AutoArrange = true, IconSize = 96 } }, ["a"]));
        // The view setting itself is remembered, also over several saves.
        Assert.Equal(LayoutSaveResult.KeptEarlier, store.Save(id, Snapshot(Hd, Spacing, Live("a", 0, 0)) with { View = DesktopViewState.Default with { AutoArrange = true, IconSize = 96 } }, ["a"]));
        Assert.Equal((true, 96), (store.Find(id, Hd)!.View!.AutoArrange, store.Find(id, Hd)!.View!.IconSize));
        Assert.Equal(LayoutSaveResult.KeptEarlier, store.Save(id, Snapshot(Hd, Spacing) with { View = DesktopViewState.Default with { IconsHidden = true } }, ["a"]));
        Assert.True(store.Find(id, Hd)!.View!.IconsHidden);
        Assert.Equal(new PixelPoint(900, 900), store.Find(id, Hd)!.Items[0].Position);
    }

    private static DirectoryEntryInfo[] Files(params string[] names) => names.Select(n => new DirectoryEntryInfo(n.TrimStart('*'), n.StartsWith('*'), false)).ToArray();
    private static DesktopSnapshot Showing(string root, params string[] names) =>
        Snapshot(Hd, Spacing, names.Select(n => new DesktopItem(Key(n), root, null, default)).ToArray());

    [Theory]
    // shown under | shown | source | destination | expected
    [InlineData("S", "a,b", "a,b", "c", Readiness.NotReady)]
    [InlineData("D", "c", "a,b", "c,*desktop.ini", Readiness.Ready)]
    [InlineData("D", "c,desktop.ini", "a", "c,*desktop.ini", Readiness.Ready)]
    [InlineData("D", "c", "a", "c,d", Readiness.Partial)]
    [InlineData("D", "", "a", "c", Readiness.NotReady)]
    [InlineData("D", "", "a", "", Readiness.Ready)]
    [InlineData("S", "a", "a", "a", Readiness.Ambiguous)]
    [InlineData("S", "a", "a", "a,b", Readiness.NotReady)]
    [InlineData("S", "a,c", "a", "a,c", Readiness.Ready)]
    [InlineData("S", "c", "a", "c,d", Readiness.Partial)]
    [InlineData("S", "a,c", "a", "c", Readiness.Partial)]
    [InlineData("S", "a,b", "a,b", "a,c", Readiness.NotReady)]
    public void Readiness_is_judged_by_content(string shownRoot, string shown, string source, string destination, Readiness expected)
    {
        static string[] Split(string s) => s.Split(',', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(expected, ReadinessEvaluator.Evaluate(Showing(@"C:\" + shownRoot, Split(shown)), Files(Split(source)), Files(Split(destination)), @"C:\S", @"C:\D"));
    }
}
