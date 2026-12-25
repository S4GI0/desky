using Desky.Core.FileSystem;
using Desky.Core.Layout;
using Desky.Core.Switching;

namespace Desky.Core.Tests;

/// <summary>
/// Stand-in for Explorer in unit tests. It lists real temporary directories and reproduces the behavior that makes this app necessary:
/// after a switch, icons land in default cells. It proves Desky's logic, not that Windows behaves this way.
/// </summary>
internal sealed class FakeShell : IKnownDesktopFolder, IDesktopView
{
    public const int Cell = 100;
    private string _registered;
    private string _shown;
    public Dictionary<string, PixelPoint> Positions { get; } = new(StringComparer.OrdinalIgnoreCase);

    public FakeShell(string initial) { _registered = _shown = initial; Load(); }

    public DisplayTopology Topology { get; set; } = Screens.Single(1920, 1080);
    public bool AutoArrange { get; set; }
    public bool SnapToGrid { get; set; } = true;
    public int IconSize { get; set; } = 48;
    public IReadOnlyList<SortKey> Sort { get; set; } = DesktopViewState.Default.Sort;
    public Exception? FailView { get; set; }
    /// <summary>What was asked of the view, in order.</summary>
    public List<string> ViewCalls { get; } = [];
    public bool IgnoreRefresh { get; set; }
    public string? IgnoreRefreshFor { get; set; }
    public bool ShellDown { get; set; }
    /// <summary>A slow folder: icons arrive one by one, this far apart, and every refresh starts over.</summary>
    public TimeSpan ItemDelay { get; set; }
    /// <summary>Until then, Explorer doesn't answer.</summary>
    public Func<bool>? Busy { get; set; }
    public TimeProvider? Clock { get; set; }
    private long _loadStarted;
    public Exception? FailSet { get; set; }
    public Exception? FailApply { get; set; }
    public TaskCompletionSource? HoldCapture { get; set; }
    public int Captures { get; private set; }
    public int Restarts { get; private set; }
    public int Applies { get; private set; }
    /// <summary>The user's own "Show desktop icons" option.</summary>
    public bool IconsOff { get; set; }
    public bool Hidden { get; set; }
    public Exception? FailHide { get; set; }
    public Exception? FailShow { get; set; }
    public Action? OnHide { get; set; }
    public Action? OnShow { get; set; }
    /// <summary>What someone in front of the screen got to see, in order.</summary>
    public List<string> Seen { get; } = [];
    public List<string> SetCalls { get; } = [];
    public Action<string>? OnSet { get; set; }
    public string DefaultPath { get; set; } = "";
    public string Shown => _shown;

    public string GetPath() => _registered;
    public string? GetRawRegistryValue() => _registered;
    public string GetDefaultPath() => DefaultPath;
    public string? GetPublicDesktopPath() => null;

    public void SetPath(string path)
    {
        SetCalls.Add(path);
        OnSet?.Invoke(path);
        if (FailSet is not null) throw FailSet;
        _registered = path;
    }

    public async Task<DesktopSnapshot> CaptureAsync(string root, bool withFileIds = true)
    {
        Captures++;
        if (HoldCapture is { } hold) await hold.Task;
        if (ShellDown || Busy?.Invoke() == true) throw new ShellUnavailableException("down");
        var arrived = ItemDelay > TimeSpan.Zero ? (int)(Clock!.GetElapsedTime(_loadStarted) / ItemDelay) : int.MaxValue;
        var items = Positions.OrderBy(p => p.Key).Take(arrived).Select(p => new DesktopItem(new ItemKey(ItemKind.Profile, p.Key), _shown, null, p.Value)).ToList();
        items.Add(new DesktopItem(new ItemKey(ItemKind.Virtual, "::{645FF040-5081-101B-9F08-00AA002F954E}"), null, null, new PixelPoint(0, 0)));
        return new DesktopSnapshot(items, Topology, new GridSpacing(Cell, Cell), View);
    }

    public Task ApplyAsync(IReadOnlyList<IconMove> moves)
    {
        if (FailApply is not null) throw FailApply;
        Applies++;
        ViewCalls.Add("positions");
        if (AutoArrange) return Task.CompletedTask; // Explorer wins.
        foreach (var move in moves.Where(m => m.Key.Kind == ItemKind.Profile))
        {
            // Like align-to-grid: an occupied cell is refused.
            if (SnapToGrid && Positions.Any(p => p.Key != move.Key.Value && p.Value == move.Target)) continue;
            Positions[move.Key.Value] = move.Target;
        }
        Look();
        return Task.CompletedTask;
    }

    public Task SetSnapToGridAsync(bool enabled) { SnapToGrid = enabled; return Task.CompletedTask; }

    public DesktopViewState View => new(1, IconSize, AutoArrange, SnapToGrid, IconsOff, Sort);

    /// <summary>Like Explorer: every change of size or order lines the icons up again.</summary>
    public Task ApplyViewAsync(DesktopViewState wanted)
    {
        if (FailView is not null) throw FailView;
        ViewCalls.Add("view");
        (IconSize, AutoArrange, SnapToGrid, Sort) = (wanted.IconSize, wanted.AutoArrange, wanted.SnapToGrid, wanted.Sort);
        var i = 1;
        foreach (var name in Positions.Keys.Order().ToList()) Positions[name] = new PixelPoint(0, i++ * Cell);
        Look();
        return Task.CompletedTask;
    }

    public Task SetIconsHiddenOptionAsync(bool hidden) { ViewCalls.Add(hidden ? "off" : "on"); IconsOff = hidden; Look(); return Task.CompletedTask; }

    public Task RefreshAsync()
    {
        if (ShellDown) throw new ShellUnavailableException("down");
        if (!IgnoreRefresh && IgnoreRefreshFor != _registered) Load();
        return Task.CompletedTask;
    }

    public Task RestartShellAsync() { Restarts++; Load(); return Task.CompletedTask; }

    public Task<bool> HideIconsAsync()
    {
        OnHide?.Invoke();
        if (FailHide is not null) throw FailHide;
        if (ShellDown) throw new ShellUnavailableException("down");
        if (Hidden) return Task.FromResult(false);
        Hidden = true;
        return Task.FromResult(true);
    }

    public Task ShowIconsAsync()
    {
        if (FailShow is not null) throw FailShow;
        OnShow?.Invoke();
        Hidden = false;
        Look();
        return Task.CompletedTask;
    }

    private void Look() { if (!Hidden && !IconsOff) Seen.Add(string.Join(' ', Positions.OrderBy(p => p.Key).Select(p => $"{p.Key}@{p.Value.X},{p.Value.Y}"))); }

    private void Load()
    {
        _loadStarted = Clock?.GetTimestamp() ?? 0;
        _shown = _registered;
        Positions.Clear();
        if (!Directory.Exists(_shown)) return;
        var i = 1;
        foreach (var entry in new DirectoryInfo(_shown).EnumerateFileSystemInfos().OrderBy(e => e.Name))
            Positions[entry.Name] = new PixelPoint(0, i++ * Cell);
        Look();
    }
}

internal static class Screens
{
    public static DisplayTopology Single(int width, int height, int dpi = 96) =>
        new([new MonitorLayout(new(0, 0, width, height), new(0, 0, width, height - 48), dpi, true)]);
}

/// <summary>Makes timeouts instant: every Task.Delay completes at once and moves the clock forward.</summary>
internal sealed class FastClock : TimeProvider
{
    private long _ticks = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).UtcTicks;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => Interlocked.Read(ref _ticks);
    public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);
    public void Advance(TimeSpan by) => Interlocked.Add(ref _ticks, by.Ticks);
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        if (dueTime > TimeSpan.Zero) Advance(dueTime);
        ThreadPool.QueueUserWorkItem(_ => callback(state));
        return new NoTimer();
    }
    private sealed class NoTimer : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period) => true;
        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

internal sealed class TempFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("desky-test-").FullName;
    public string Dir(string name, params string[] files)
    {
        var dir = Directory.CreateDirectory(System.IO.Path.Combine(Path, name)).FullName;
        foreach (var file in files) File.WriteAllText(System.IO.Path.Combine(dir, file), file);
        return dir;
    }
    public void Dispose() => Directory.Delete(Path, true);
}
