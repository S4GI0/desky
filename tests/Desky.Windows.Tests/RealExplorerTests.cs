using Desky.Core.FileSystem;
using Desky.Core.Layout;
using Desky.Core.Storage;
using Desky.Core.Switching;
using Desky.Windows.Interop;
using Xunit.Abstractions;

namespace Desky.Windows.Tests;

/// <summary>
/// Drives the real Explorer and really changes the current user's desktop folder, then puts it back.
/// Opt in with DESKY_SHELL_TESTS=1. Meant for disposable machines such as CI runners and virtual machines.
/// </summary>
public sealed class ExplorerFactAttribute : FactAttribute
{
    public ExplorerFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("DESKY_SHELL_TESTS") != "1") Skip = "Changes the real desktop. Set DESKY_SHELL_TESTS=1 to run.";
        else if (NativeMethods.GetShellWindow() == IntPtr.Zero) Skip = "Explorer isn't running in this session.";
    }
}

public sealed class RealExplorerTests(ITestOutputHelper output) : IAsyncLifetime
{
    private readonly string _temp = Directory.CreateTempSubdirectory("desky-shell-").FullName;
    private readonly KnownDesktopFolder _folder = new();
    private ExplorerDesktopView _view = null!;
    private SwitchEngine _engine = null!;
    private string _originalPath = null!;

    private sealed class OutputLog(ITestOutputHelper output) : IEventLog
    {
        public void Write(string code, string? detail = null, Exception? exception = null) => output.WriteLine($"{code} {detail} {exception}");
    }

    public Task InitializeAsync()
    {
        var log = new OutputLog(output);
        var paths = new AppPaths(Path.Combine(_temp, "data"));
        var journal = new JournalStore(paths);
        _originalPath = _folder.GetPath();
        _view = new ExplorerDesktopView(_folder, log);
        _engine = new SwitchEngine(_folder, _view, new DirectoryValidator(new WindowsDirectoryProbe()),
            new LayoutService(_view, new LayoutStore(paths.Layouts), journal, TimeProvider.System, log), journal, new SwitchLock(paths), TimeProvider.System, log);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        if (!PathRules.AreSame(_folder.GetPath(), _originalPath)) { _folder.SetPath(_originalPath); await _view.RefreshAsync(); }
        _view.Dispose();
        try { Directory.Delete(_temp, true); } catch (IOException) { /* Explorer may still hold the folder. */ }
    }

    private DesktopLocation NewDesktop(string name, params string[] files)
    {
        var path = Directory.CreateDirectory(Path.Combine(_temp, name)).FullName;
        foreach (var file in files) File.WriteAllText(Path.Combine(path, file), "");
        return new DesktopLocation(Guid.NewGuid(), path);
    }

    private async Task SwitchAsync(DesktopLocation from, DesktopLocation to)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var result = await _engine.SwitchAsync(from, to);
        output.WriteLine($"{result.Status} after {watch.ElapsedMilliseconds} ms: {string.Join("; ", result.Issues.Select(i => i.Code + " " + i.Message))}");
        Assert.Equal(SwitchStatus.Succeeded, result.Status);
    }

    [ExplorerFact]
    public async Task Reads_the_live_desktop()
    {
        var snapshot = await _view.CaptureAsync(_originalPath);
        output.WriteLine($"items={snapshot.Items.Count} spacing={snapshot.Spacing} auto={snapshot.AutoArrange} snap={snapshot.SnapToGrid} hidden={snapshot.IconsHidden}");
        foreach (var item in snapshot.Items) output.WriteLine($"  {item.Key} {item.Position}");
        Assert.True(snapshot.Spacing.IsValid);
    }

    [ExplorerFact]
    public async Task Switches_and_restores_icon_positions()
    {
        var start = new DesktopLocation(Guid.NewGuid(), _originalPath);
        var a = NewDesktop("a", "one.txt", "two.txt", "shared.txt");
        var b = NewDesktop("b", "three.txt", "shared.txt");
        await SwitchAsync(start, a);

        var snapshot = await _view.CaptureAsync(a.Path);
        Assert.False(snapshot.AutoArrange, "This test needs Auto arrange icons to be off.");
        var names = snapshot.Items.Where(i => i.Key.Kind == ItemKind.Profile).Select(i => i.Key.Value).Order().ToArray();
        Assert.Equal(["one.txt", "shared.txt", "two.txt"], names);

        // Whole cells away from the default column, so align-to-grid doesn't matter.
        var origin = snapshot.Items.Select(i => i.Position).MinBy(p => p.X + p.Y);
        PixelPoint Cell(int column, int row) => new(origin.X + column * snapshot.Spacing.X, origin.Y + row * snapshot.Spacing.Y);
        await _view.ApplyAsync([new(new(ItemKind.Profile, "one.txt"), Cell(4, 2)), new(new(ItemKind.Profile, "shared.txt"), Cell(6, 3))]);
        await Task.Delay(500);
        var arranged = await PositionsAsync(a);
        Assert.NotEqual(snapshot.Items.First(i => i.Key.Value == "one.txt").Position, arranged["one.txt"]);

        await SwitchAsync(a, b);
        Assert.Equal(["shared.txt", "three.txt"], (await PositionsAsync(b)).Keys.Order());
        await SwitchAsync(b, a);
        Assert.Equal(arranged, await PositionsAsync(a));

        // Nothing may stay hidden, and the user's own option is unchanged.
        Assert.False((await _view.CaptureAsync(a.Path)).IconsHidden);
        Assert.False(await HiddenAsync());

        await SwitchAsync(a, start);
        Assert.True(PathRules.AreSame(_originalPath, _folder.GetPath()));
        Assert.Equal(3, Directory.GetFiles(a.Path).Count(f => f.EndsWith(".txt", StringComparison.Ordinal)));
    }

    [ExplorerFact]
    public async Task Every_desktop_keeps_its_own_view()
    {
        var start = new DesktopLocation(Guid.NewGuid(), _originalPath);
        var initial = (await _view.CaptureAsync(_originalPath)).View;
        var a = NewDesktop("va", "one.txt", "two.txt", "three.txt");
        var b = NewDesktop("vb", "four.txt", "five.txt");
        var c = NewDesktop("vc", "six.txt");
        var bySize = new SortKey(new("B725F130-47EF-101A-A5F1-02608C9EEBAC"), 12, true);

        // As the user would in the View and Sort menus: a custom size, free placement and one icon dragged away.
        await SwitchAsync(start, a);
        Assert.Equal(DesktopViewState.Default, await ViewAsync(a));
        await _view.ApplyViewAsync(DesktopViewState.Default with { IconSize = 57, SnapToGrid = false });
        await Task.Delay(500);
        await _view.ApplyAsync([new(new(ItemKind.Profile, "one.txt"), new(433, 317))]);
        await Task.Delay(500);
        var (viewA, placesA) = (await ViewAsync(a), await PositionsAsync(a));
        Assert.Equal((57, false), (viewA.IconSize, viewA.SnapToGrid));
        Assert.Equal(new PixelPoint(433, 317), placesA["one.txt"]);

        await SwitchAsync(a, b);
        Assert.Equal(DesktopViewState.Default, await ViewAsync(b));
        await _view.ApplyViewAsync(DesktopViewState.Default with { IconSize = 96, AutoArrange = true, Sort = [bySize] });
        await Task.Delay(500);
        var viewB = await ViewAsync(b);
        Assert.Equal((96, true), (viewB.IconSize, viewB.AutoArrange));

        await SwitchAsync(b, c);
        await _view.SetIconsHiddenOptionAsync(true);
        await Task.Delay(500);
        var viewC = await ViewAsync(c);
        Assert.True(viewC.IconsHidden);

        foreach (var (from, to, view) in new[] { (c, a, viewA), (a, b, viewB), (b, c, viewC), (c, b, viewB), (b, a, viewA) })
        {
            await SwitchAsync(from, to);
            Assert.Equal(view, await ViewAsync(to));
            if (to == a) Assert.Equal(placesA, await PositionsAsync(a));
        }
        await SwitchAsync(a, start);
        Assert.Equal(initial, await ViewAsync(start));
    }

    private async Task<DesktopViewState> ViewAsync(DesktopLocation desktop) => (await _view.CaptureAsync(desktop.Path)).View;

    [ExplorerFact]
    public async Task Desktop_with_identical_file_names_is_recognized()
    {
        var start = new DesktopLocation(Guid.NewGuid(), _originalPath);
        var a = NewDesktop("same1", "x.txt", "y.txt");
        var b = NewDesktop("same2", "x.txt", "y.txt");
        await SwitchAsync(start, a);
        await SwitchAsync(a, b);
        await SwitchAsync(b, start);
    }

    [ExplorerFact]
    public async Task Hides_and_shows_the_icons_without_changing_the_users_option()
    {
        if ((await _view.CaptureAsync(_originalPath)).IconsHidden) return;
        Assert.True(await _view.HideIconsAsync());
        Assert.False(await _view.HideIconsAsync()); // Nothing left to hide.
        await _view.RefreshAsync();
        Assert.True(await HiddenAsync());
        Assert.False((await _view.CaptureAsync(_originalPath)).IconsHidden);
        await _view.ShowIconsAsync();
        Assert.False(await HiddenAsync());
    }

    /// <summary>An Explorer that is stuck, for example on a cloud drive, answers long after Desky has given up waiting.</summary>
    [ExplorerFact]
    public async Task Icons_do_not_stay_hidden_when_a_frozen_Explorer_hides_them_too_late()
    {
        if ((await _view.CaptureAsync(_originalPath)).IconsHidden) return;
        using (new FrozenExplorer())
        {
            await Assert.ThrowsAsync<ShellUnavailableException>(_view.HideIconsAsync);
            await Assert.ThrowsAsync<ShellUnavailableException>(_view.ShowIconsAsync);
        }
        await Task.Delay(3000);
        Assert.False(await HiddenAsync());
    }

    [ExplorerFact]
    public async Task Icons_come_back_when_Explorer_freezes_at_the_end_of_a_switch()
    {
        var start = new DesktopLocation(Guid.NewGuid(), _originalPath);
        var a = NewDesktop("frozen", "one.txt", "two.txt");
        FrozenExplorer? frozen = null;
        try
        {
            var result = await _engine.SwitchAsync(start, a, progress: new Now(phase => { if (phase == SwitchPhase.RestoringIcons) frozen = new FrozenExplorer(); }));
            output.WriteLine($"{result.Status}: {string.Join("; ", result.Issues.Select(i => i.Code))}");
            Assert.NotNull(frozen);
        }
        finally { frozen?.Dispose(); }
        await Task.Delay(3000);
        Assert.False(await HiddenAsync());
    }

    private sealed class Now(Action<SwitchPhase> action) : IProgress<SwitchPhase> { public void Report(SwitchPhase value) => action(value); }

    private sealed class FrozenExplorer : IDisposable
    {
        private readonly System.Diagnostics.Process _explorer;
        public FrozenExplorer()
        {
            _ = NativeMethods.GetWindowThreadProcessId(NativeMethods.GetShellWindow(), out var id);
            _explorer = System.Diagnostics.Process.GetProcessById(id);
            Assert.Equal(0, NtSuspendProcess(_explorer.Handle));
        }
        public void Dispose() { _ = NtResumeProcess(_explorer.Handle); _explorer.Dispose(); }
        [System.Runtime.InteropServices.DllImport("ntdll.dll")] private static extern int NtSuspendProcess(IntPtr process);
        [System.Runtime.InteropServices.DllImport("ntdll.dll")] private static extern int NtResumeProcess(IntPtr process);
    }

    /// <summary>Asks by trying to hide them, and puts them back.</summary>
    private async Task<bool> HiddenAsync()
    {
        using var other = new ExplorerDesktopView(_folder, NullEventLog.Instance);
        if (!await other.HideIconsAsync()) return true;
        await other.ShowIconsAsync();
        return false;
    }

    private async Task<Dictionary<string, PixelPoint>> PositionsAsync(DesktopLocation desktop) =>
        (await _view.CaptureAsync(desktop.Path)).Items.Where(i => i.Key.Kind == ItemKind.Profile).ToDictionary(i => i.Key.Value, i => i.Position);
}
