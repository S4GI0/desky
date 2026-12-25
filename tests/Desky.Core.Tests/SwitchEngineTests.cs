using Desky.Core.FileSystem;
using Desky.Core.Layout;
using Desky.Core.Storage;
using Desky.Core.Switching;

namespace Desky.Core.Tests;

public sealed class SwitchEngineTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly FastClock _clock = new();
    private readonly AppPaths _paths;
    private readonly DesktopLocation _local, _universal;
    private readonly FakeShell _shell;
    private readonly LayoutStore _layouts;
    private readonly JournalStore _journal;
    private readonly SwitchEngine _engine;

    public SwitchEngineTests()
    {
        _local = new(Guid.NewGuid(), _temp.Dir("local", "a.txt", "b.txt", "shared.txt"));
        _universal = new(Guid.NewGuid(), _temp.Dir("universal", "u1.txt", "u2.txt", "shared.txt"));
        _paths = new AppPaths(Path.Combine(_temp.Path, "data"));
        _shell = new FakeShell(_local.Path);
        _layouts = new LayoutStore(_paths.Layouts, _clock);
        _journal = new JournalStore(_paths);
        _engine = NewEngine();
    }

    private SwitchEngine NewEngine() => new(_shell, _shell, new DirectoryValidator(new FileSystemDirectoryProbe()),
        new LayoutService(_shell, _layouts, _journal, _clock, NullEventLog.Instance), _journal, new SwitchLock(_paths), _clock, NullEventLog.Instance);

    private Task<RecoveryResult> Recover() => NewEngine().RecoverAsync(() => Task.FromResult(_local));

    private void WriteJournal(DesktopLocation source, DesktopLocation destination) =>
        _journal.Save(new SwitchJournal(Guid.NewGuid(), _clock.GetUtcNow(), source.Id, source.Path, null, destination.Id, destination.Path));

    private string[] AllFiles() => Directory.GetFiles(_temp.Path, "*.txt", SearchOption.AllDirectories)
        .Select(f => f + "=" + File.ReadAllText(f)).Order().ToArray();

    private async Task SaveAsync(DesktopLocation desktop) => _layouts.Save(desktop.Id, await _shell.CaptureAsync(desktop.Path), Directory.GetFileSystemEntries(desktop.Path).Select(f => Path.GetFileName(f)).ToList());

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task Round_trip_restores_each_desktops_own_positions_and_leaves_files_alone()
    {
        var files = AllFiles();
        _shell.Positions["a.txt"] = new(700, 300);
        _shell.Positions["shared.txt"] = new(500, 500);

        Assert.Equal(SwitchStatus.Succeeded, (await _engine.SwitchAsync(_local, _universal)).Status);
        Assert.Equal(_universal.Path, _shell.Shown);
        _shell.Positions["shared.txt"] = new(1200, 100);

        Assert.Equal(SwitchStatus.Succeeded, (await _engine.SwitchAsync(_universal, _local)).Status);
        Assert.Equal(new PixelPoint(700, 300), _shell.Positions["a.txt"]);
        Assert.Equal(new PixelPoint(500, 500), _shell.Positions["shared.txt"]);

        await _engine.SwitchAsync(_local, _universal);
        Assert.Equal(new PixelPoint(1200, 100), _shell.Positions["shared.txt"]);
        Assert.Null(_journal.Load());
        Assert.Equal(files, AllFiles());
    }

    [Fact]
    public async Task Swapped_icons_are_restored_with_align_to_grid_and_the_setting_is_put_back()
    {
        _shell.SnapToGrid = true;
        // The reverse of the default order, so every target cell is occupied by another icon.
        _shell.Positions["a.txt"] = new(0, 300);
        _shell.Positions["b.txt"] = new(0, 200);
        _shell.Positions["shared.txt"] = new(0, 100);
        await _engine.SwitchAsync(_local, _universal);
        var back = await _engine.SwitchAsync(_universal, _local);

        Assert.Empty(back.Issues);
        Assert.Equal(new PixelPoint(0, 300), _shell.Positions["a.txt"]);
        Assert.Equal(new PixelPoint(0, 100), _shell.Positions["shared.txt"]);
        Assert.True(_shell.SnapToGrid);
        Assert.False(_journal.SnapToGridPending);
    }

    [Fact]
    public async Task The_journal_exists_before_windows_is_changed()
    {
        SwitchJournal? seen = null;
        _shell.OnSet = _ => seen ??= _journal.Load();
        await _engine.SwitchAsync(_local, _universal);
        Assert.Equal(_local.Path, seen?.SourcePath);
        Assert.Equal(_universal.Path, seen?.DestinationPath);
    }

    [Fact]
    public async Task Missing_destination_is_rejected_without_touching_windows()
    {
        var result = await _engine.SwitchAsync(_local, new(Guid.NewGuid(), Path.Combine(_temp.Path, "nope")));
        Assert.Equal(SwitchStatus.Rejected, result.Status);
        Assert.Equal("path.missing", result.Issues[0].Code);
        Assert.Empty(_shell.SetCalls);
    }

    [Fact]
    public async Task Switch_is_refused_when_the_layout_cannot_be_saved()
    {
        _shell.ShellDown = true;
        var result = await _engine.SwitchAsync(_local, _universal);
        Assert.Equal(SwitchStatus.LayoutNotSaved, result.Status);
        Assert.Equal("layout.capture", result.Issues[0].Code);
        Assert.Empty(_shell.SetCalls);
        Assert.Null(_journal.Load());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Switch_is_refused_when_the_layout_cannot_be_stored_unless_the_user_agrees(bool force)
    {
        // A file where the folder for layouts belongs.
        Directory.CreateDirectory(_paths.Root);
        File.WriteAllText(_paths.Layouts, "");
        var result = await _engine.SwitchAsync(_local, _universal, new SwitchOptions { Force = force });
        Assert.Equal(SwitchStatus.LayoutNotSaved, result.Status);
        Assert.Empty(_shell.SetCalls);

        result = await _engine.SwitchAsync(_local, _universal, new SwitchOptions { Force = force, AllowUnsavedLayout = true });
        Assert.Equal(SwitchStatus.Succeeded, result.Status);
        Assert.Contains(result.Issues, i => i is { Code: "layout.unsaved", Severity: IssueSeverity.Warning });
        Assert.Equal(_universal.Path, _shell.GetPath());
    }

    [Fact]
    public async Task Leaving_an_unavailable_desktop_needs_consent_and_keeps_its_earlier_layout()
    {
        await SaveAsync(_local);
        Directory.Move(_local.Path, _local.Path + "-offline");
        Assert.Equal(SwitchStatus.LayoutNotSaved, (await _engine.SwitchAsync(_local, _universal)).Status);
        Assert.Equal(SwitchStatus.Succeeded, (await _engine.SwitchAsync(_local, _universal, new SwitchOptions { AllowUnsavedLayout = true })).Status);
        Assert.Equal(4, _layouts.Load(_local.Id).Layouts[0].Items.Count);
    }

    [Fact]
    public async Task A_desktop_that_is_still_loading_is_not_saved()
    {
        _shell.Positions.Clear();
        Assert.Equal(SwitchStatus.LayoutNotSaved, (await _engine.SwitchAsync(_local, _universal)).Status);
        Assert.Empty(_layouts.Load(_local.Id).Layouts);
    }

    [Fact]
    public async Task Icons_are_never_seen_in_the_wrong_place()
    {
        await _engine.SwitchAsync(_local, _universal);
        _shell.Positions["u1.txt"] = new(800, 800);
        await _engine.SwitchAsync(_universal, _local);
        _shell.Seen.Clear();
        SwitchPhase? shownDuring = null;
        var phase = SwitchPhase.Validating;
        _shell.OnShow = () => shownDuring = phase;
        Assert.Equal(SwitchStatus.Succeeded, (await _engine.SwitchAsync(_local, _universal, progress: new Direct(p => phase = p))).Status);
        Assert.Equal("shared.txt@0,100 u1.txt@800,800 u2.txt@0,300", Assert.Single(_shell.Seen.Distinct()));
        Assert.Equal(SwitchPhase.RestoringIcons, shownDuring);
        Assert.False(_journal.IconsHiddenPending);
    }

    private sealed class Direct(Action<SwitchPhase> report) : IProgress<SwitchPhase> { public void Report(SwitchPhase value) => report(value); }

    [Fact]
    public async Task Icons_are_hidden_after_saving_and_the_mark_for_repairs_comes_first()
    {
        var (marked, saved, redirected) = (false, false, false);
        _shell.OnHide = () => (marked, saved, redirected) = (_journal.IconsHiddenPending, _layouts.Load(_local.Id).Layouts.Count == 1, _shell.SetCalls.Count > 0);
        await _engine.SwitchAsync(_local, _universal);
        Assert.Equal((true, true, false), (marked, saved, redirected));
    }

    [Fact]
    public async Task Every_desktop_keeps_its_own_view()
    {
        var byDate = new SortKey(new("B725F130-47EF-101A-A5F1-02608C9EEBAC"), 14, true);
        var local = _shell.View with { IconSize = 57, SnapToGrid = false };
        (_shell.IconSize, _shell.SnapToGrid) = (57, false);
        _shell.Positions["a.txt"] = new(733, 311);
        await _engine.SwitchAsync(_local, _universal);
        Assert.Equal(DesktopViewState.Default, _shell.View); // Never used: like a new desktop, not like the other one.

        var universal = _shell.View with { IconSize = 96, AutoArrange = true, Sort = [byDate] };
        (_shell.IconSize, _shell.AutoArrange, _shell.Sort) = (96, true, [byDate]);
        for (var i = 0; i < 2; i++)
        {
            var back = await _engine.SwitchAsync(_universal, _local);
            Assert.Empty(back.Issues);
            Assert.Equal(local, _shell.View);
            Assert.Equal(new PixelPoint(733, 311), _shell.Positions["a.txt"]);
            Assert.Empty((await _engine.SwitchAsync(_local, _universal)).Issues);
            Assert.Equal(universal, _shell.View);
        }
    }

    [Fact]
    public async Task Desktop_arranged_by_hand_does_not_take_over_the_order_of_the_last_one()
    {
        _shell.Sort = []; // What Explorer reports after an icon was dragged.
        _shell.Positions["a.txt"] = new(733, 311);
        await _engine.SwitchAsync(_local, _universal);
        _shell.Sort = [new(new("B725F130-47EF-101A-A5F1-02608C9EEBAC"), 14, true)];
        await _engine.SwitchAsync(_universal, _local);
        Assert.Equal(DesktopViewState.Default.Sort, _shell.Sort);
        Assert.Equal(new PixelPoint(733, 311), _shell.Positions["a.txt"]);
    }

    [Fact]
    public async Task Positions_are_restored_after_the_view_that_would_move_them()
    {
        _shell.Positions["a.txt"] = new(900, 500);
        await _engine.SwitchAsync(_local, _universal);
        _shell.IconSize = 96;
        _shell.ViewCalls.Clear();
        await _engine.SwitchAsync(_universal, _local);
        Assert.Equal(["view", "positions"], _shell.ViewCalls);
    }

    [Fact]
    public async Task Showing_icons_is_a_choice_of_each_desktop_and_hidden_ones_keep_their_places()
    {
        _shell.Positions["a.txt"] = new(900, 500);
        await _engine.SwitchAsync(_local, _universal);
        await _engine.SwitchAsync(_universal, _local);
        _shell.IconsOff = true; // By the user, on the local desktop only.
        await _engine.SwitchAsync(_local, _universal);
        Assert.False(_shell.IconsOff);
        Assert.False(_shell.Hidden);

        _shell.Seen.Clear();
        await _engine.SwitchAsync(_universal, _local);
        Assert.True(_shell.IconsOff);
        Assert.Empty(_shell.Seen); // They were turned on to be placed, but nobody saw it.
        Assert.False(_shell.Hidden);
        Assert.False(_journal.IconsHiddenPending);
        Assert.Equal(new PixelPoint(900, 500), _shell.Positions["a.txt"]);
    }

    [Fact]
    public async Task A_failed_switch_leaves_the_view_of_the_source()
    {
        await _engine.SwitchAsync(_local, _universal);
        _shell.IconSize = 96;
        await _engine.SwitchAsync(_universal, _local);
        (_shell.IconSize, _shell.IconsOff) = (32, true);
        _shell.IgnoreRefreshFor = _universal.Path;
        Assert.Equal(SwitchStatus.RolledBack, (await _engine.SwitchAsync(_local, _universal)).Status);
        Assert.Equal((32, true), (_shell.IconSize, _shell.IconsOff));
        Assert.Equal(96, _layouts.Latest(_universal.Id)!.View!.IconSize);
    }

    [Fact]
    public async Task A_view_that_could_not_be_restored_is_not_saved_over_the_good_one()
    {
        _shell.IconSize = 96;
        await _engine.SwitchAsync(_local, _universal);
        _shell.IconsOff = true;
        await _engine.SwitchAsync(_universal, _local);
        await _engine.SwitchAsync(_local, _universal);
        _shell.FailView = new ShellUnavailableException("no");
        Assert.Contains((await _engine.SwitchAsync(_universal, _local)).Issues, i => i.Code == "layout.restore");
        Assert.False(_shell.Hidden);
        Assert.False(_shell.IconsOff); // The visibility of the local desktop was still put right.
        _shell.FailView = null;
        await _engine.SwitchAsync(_local, _universal);
        Assert.Equal(96, _layouts.Latest(_local.Id)!.View!.IconSize);
    }

    [Fact]
    public async Task Recovery_restores_the_view_of_the_desktop_that_is_showing()
    {
        await _engine.SwitchAsync(_local, _universal);
        (_shell.IconSize, _shell.IconsOff) = (96, true);
        await _engine.SwitchAsync(_universal, _local);
        // Desky ended after the redirect, with the icons hidden for the switch and the view of the other desktop.
        _shell.SetPath(_universal.Path);
        await _shell.RefreshAsync();
        WriteJournal(_local, _universal);
        _journal.IconsHiddenPending = _shell.Hidden = true;
        Assert.Equal(RecoveryStatus.Completed, (await Recover()).Status);
        Assert.Equal((96, true, false), (_shell.IconSize, _shell.IconsOff, _shell.Hidden));
    }

    [Theory]
    [InlineData("""{"mode":1,"iconSize":100000,"autoArrange":true,"snapToGrid":false,"iconsHidden":true,"sort":[]}""")]
    [InlineData("""{"mode":1,"iconSize":48,"autoArrange":true,"snapToGrid":false,"iconsHidden":true}""")]
    [InlineData("null")] // From before 0.5.0.
    public async Task Without_a_usable_saved_view_the_shared_settings_stay(string view)
    {
        await _engine.SwitchAsync(_local, _universal);
        var file = Path.Combine(_paths.Layouts, $"{_local.Id:N}.json");
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file))!;
        json["layouts"]![0]!["view"] = System.Text.Json.Nodes.JsonNode.Parse(view);
        File.WriteAllText(file, json.ToJsonString());
        _shell.IconSize = 64;
        Assert.Equal(SwitchStatus.Succeeded, (await _engine.SwitchAsync(_universal, _local)).Status);
        Assert.Equal((64, false, true, false), (_shell.IconSize, _shell.AutoArrange, _shell.SnapToGrid, _shell.IconsOff));
    }

    [Theory]
    [InlineData("refused")]
    [InlineData("not ready")]
    [InlineData("restore")]
    [InlineData("rollback")]
    [InlineData("journal")]
    public async Task Icons_come_back_after_every_failure(string failure)
    {
        switch (failure)
        {
            case "refused": _shell.FailSet = new UnauthorizedAccessException(); break;
            case "not ready": _shell.IgnoreRefreshFor = _universal.Path; break;
            case "restore": _shell.FailApply = new ShellUnavailableException("gone"); break;
            case "rollback": _shell.IgnoreRefresh = true; _shell.OnSet = path => { if (path == _local.Path) throw new IOException("registry"); }; break;
            case "journal": Directory.CreateDirectory(_paths.Journal + ".tmp"); break;
        }
        var hidden = 0;
        _shell.OnHide = () => hidden++;
        await _engine.SwitchAsync(_local, _universal);
        Assert.Equal(1, hidden);
        Assert.False(_shell.Hidden);
        Assert.False(_journal.IconsHiddenPending);
    }

    [Fact]
    public async Task A_switch_works_although_icons_cannot_be_hidden()
    {
        _shell.FailHide = new ShellUnavailableException("no");
        Assert.Equal(SwitchStatus.Succeeded, (await _engine.SwitchAsync(_local, _universal)).Status);
        Assert.False(_journal.IconsHiddenPending);
    }

    [Fact]
    public async Task Icons_that_could_not_be_shown_again_are_reported_and_repaired_later()
    {
        _shell.FailShow = new ShellUnavailableException("no");
        var result = await _engine.SwitchAsync(_local, _universal);
        Assert.Equal(SwitchStatus.Succeeded, result.Status);
        Assert.Contains(result.Issues, i => i is { Code: "icons.hidden", Severity: IssueSeverity.Warning });
        Assert.True(_journal.IconsHiddenPending);

        // Also by the reload that follows when a drive comes back, which finds them hidden already.
        _shell.FailShow = null;
        await _engine.ReloadAsync(_universal, new SwitchOptions());
        Assert.False(_shell.Hidden);
        Assert.False(_journal.IconsHiddenPending);
    }

    [Fact]
    public async Task Icons_that_stayed_hidden_come_back_without_another_switch()
    {
        _shell.FailShow = new ShellUnavailableException("no");
        await _engine.SwitchAsync(_local, _universal);
        await _engine.RepairHiddenIconsAsync(); // Explorer is still stuck.
        Assert.True(_shell.Hidden && _journal.IconsHiddenPending);
        _shell.FailShow = null;
        await _engine.RepairHiddenIconsAsync();
        Assert.False(_shell.Hidden || _journal.IconsHiddenPending);
    }

    [Fact]
    public async Task Restoring_icon_positions_also_shows_hidden_icons()
    {
        await _engine.SwitchAsync(_local, _universal);
        _shell.Hidden = true; // Without Desky knowing about it.
        await _engine.RestoreLayoutAsync(_universal);
        Assert.False(_shell.Hidden);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Icons_left_hidden_by_a_crash_come_back_at_the_next_start(bool switching)
    {
        _shell.Hidden = _journal.IconsHiddenPending = true;
        if (switching) { WriteJournal(_local, _universal); _shell.SetPath(_universal.Path); }
        await Recover();
        Assert.False(_shell.Hidden);
        Assert.False(_journal.IconsHiddenPending);
    }

    [Fact]
    public async Task A_journal_without_folders_does_not_block_switching_forever()
    {
        Directory.CreateDirectory(_paths.Root);
        File.WriteAllText(_paths.Journal, "{}");
        Assert.Equal(RecoveryStatus.NothingToDo, (await Recover()).Status);
        Assert.False(File.Exists(_paths.Journal));
        Assert.Equal(SwitchStatus.Succeeded, (await _engine.SwitchAsync(_local, _universal)).Status);
    }

    [Fact]
    public async Task A_link_into_a_protected_folder_is_refused()
    {
        var secret = _temp.Dir("windows/system");
        var link = Path.Combine(_temp.Path, "link");
        Directory.CreateSymbolicLink(link, secret);
        var validator = new DirectoryValidator(new FileSystemDirectoryProbe(), new ProtectedLocations([], [Path.Combine(_temp.Path, "windows")]));
        Assert.Equal("path.protected", (await validator.ValidateAsync(link)).FirstError?.Code);
        Assert.True((await validator.ValidateAsync(_local.Path)).IsValid);
        Directory.Delete(link);
    }

    [Fact]
    public void A_damaged_arrangement_does_not_take_the_others_with_it()
    {
        Directory.CreateDirectory(_paths.Layouts);
        var file = Path.Combine(_paths.Layouts, $"{_local.Id:N}.json");
        File.WriteAllText(file, """{"schemaVersion":1,"layouts":[null,{"items":[]},{"topology":{"monitors":[]},"items":[null]},{"topology":{"monitors":[]},"spacing":{"x":1,"y":1},"items":[]}]}""");
        Assert.Single(_layouts.Load(_local.Id).Layouts);
    }

    [Fact]
    public async Task Rolls_back_when_explorer_never_shows_the_destination()
    {
        _shell.Positions["a.txt"] = new(900, 400);
        _shell.IgnoreRefreshFor = _universal.Path;
        var result = await _engine.SwitchAsync(_local, _universal);
        Assert.Equal(SwitchStatus.RolledBack, result.Status);
        Assert.Equal("switch.notready", result.Issues[0].Code);
        Assert.Equal(_local.Path, _shell.GetPath());
        Assert.Equal(new PixelPoint(900, 400), _shell.Positions["a.txt"]);
        Assert.Equal(0, _shell.Restarts);
        Assert.Null(_journal.Load());
    }

    [Fact]
    public async Task A_slow_folder_is_not_started_over_and_gets_the_time_it_needs()
    {
        for (var i = 0; i < 6; i++) File.WriteAllText(Path.Combine(_universal.Path, $"w{i}.txt"), "");
        _shell.Clock = _clock;
        _shell.OnSet = _ => _shell.ItemDelay = TimeSpan.FromSeconds(1.8); // 16 seconds for 9 files.
        Assert.Equal(SwitchStatus.Succeeded, (await _engine.SwitchAsync(_local, _universal)).Status);
        Assert.Equal(_universal.Path, _shell.GetPath());
    }

    [Theory]
    [InlineData(20, SwitchStatus.Succeeded)]
    [InlineData(35, SwitchStatus.RolledBack)]
    public async Task Waits_for_a_busy_explorer_but_not_forever(int seconds, SwitchStatus expected)
    {
        _shell.OnSet = _ =>
        {
            _shell.OnSet = null;
            var set = _clock.GetTimestamp();
            _shell.Busy = () => _clock.GetElapsedTime(set) < TimeSpan.FromSeconds(seconds);
        };
        Assert.Equal(expected, (await _engine.SwitchAsync(_local, _universal)).Status);
        Assert.Equal(expected == SwitchStatus.Succeeded ? _universal.Path : _local.Path, _shell.GetPath());
        Assert.False(_shell.Hidden);
    }

    [Fact]
    public async Task Restarts_explorer_only_when_allowed()
    {
        _shell.IgnoreRefresh = true;
        var result = await _engine.SwitchAsync(_local, _universal, new SwitchOptions { AllowShellRestart = true });
        Assert.Equal(SwitchStatus.Succeeded, result.Status);
        Assert.Equal(1, _shell.Restarts);
    }

    [Fact]
    public async Task Rolls_back_when_windows_refuses_the_change()
    {
        // Every write is refused, as a policy would do, including one that would only "restore" the unchanged source.
        _shell.FailSet = new UnauthorizedAccessException();
        var result = await _engine.SwitchAsync(_local, _universal);
        Assert.Equal(SwitchStatus.RolledBack, result.Status);
        Assert.Equal("switch.denied", result.Issues[0].Code);
        Assert.Null(_journal.Load());
        Assert.Equal(_local.Path, _shell.GetPath());
    }

    [Fact]
    public async Task Failed_rollback_keeps_the_journal_and_the_next_start_repairs_it()
    {
        _shell.IgnoreRefresh = true;
        _shell.OnSet = path => { if (path == _local.Path) throw new IOException("registry"); };
        var result = await _engine.SwitchAsync(_local, _universal);
        Assert.Equal(SwitchStatus.RollbackFailed, result.Status);
        Assert.NotNull(_journal.Load());
        Assert.Equal("switch.interrupted", (await _engine.SwitchAsync(_universal, _local)).Issues[0].Code);

        _shell.OnSet = null;
        Directory.Delete(_universal.Path, true);
        Assert.Equal(RecoveryStatus.RolledBack, (await Recover()).Status);
        Assert.Equal(_local.Path, _shell.GetPath());
        Assert.Null(_journal.Load());
    }

    [Fact]
    public async Task An_icon_failure_does_not_undo_a_working_switch_and_does_not_poison_the_saved_layout()
    {
        _shell.Positions["a.txt"] = new(700, 300);
        await _engine.SwitchAsync(_local, _universal);
        _shell.FailApply = new ShellUnavailableException("gone");
        var result = await _engine.SwitchAsync(_universal, _local);
        Assert.Equal(SwitchStatus.Succeeded, result.Status);
        Assert.Contains(result.Issues, i => i.Code == "layout.restore");

        // Explorer's default arrangement is showing. The next switch may not store it, and says so.
        _shell.FailApply = null;
        Assert.Contains((await _engine.SwitchAsync(_local, _universal)).Issues, i => i.Code == "layout.kept");
        await _engine.SwitchAsync(_universal, _local);
        Assert.Equal(new PixelPoint(700, 300), _shell.Positions["a.txt"]);
    }

    [Fact]
    public async Task Concurrent_requests_are_refused_in_this_and_other_processes()
    {
        _shell.HoldCapture = new TaskCompletionSource();
        var first = _engine.SwitchAsync(_local, _universal);
        await Task.Run(() => SpinWait.SpinUntil(() => File.Exists(_paths.Lock), 5000));
        Assert.Equal(SwitchStatus.Busy, (await _engine.SwitchAsync(_local, _universal)).Status);
        Assert.Equal(SwitchStatus.Busy, (await NewEngine().SwitchAsync(_local, _universal)).Status);
        _shell.HoldCapture.SetResult();
        Assert.Equal(SwitchStatus.Succeeded, (await first).Status);
        Assert.Single(_shell.SetCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_switch_waits_for_other_work_to_finish(bool force)
    {
        var held = new SwitchLock(_paths).TryAcquire();
        Assert.NotNull(held);
        var engine = new SwitchEngine(_shell, _shell, new DirectoryValidator(new FileSystemDirectoryProbe()), new LayoutService(_shell, _layouts, _journal, TimeProvider.System, NullEventLog.Instance),
            _journal, new SwitchLock(_paths), TimeProvider.System, NullEventLog.Instance);
        var pending = engine.SwitchAsync(_local, _universal, new SwitchOptions { Force = force });
        await Task.Delay(100);
        Assert.False(pending.IsCompleted);
        Assert.Empty(_shell.SetCalls);
        held.Dispose();
        Assert.Equal(SwitchStatus.Succeeded, (await pending).Status);
    }

    [Fact]
    public async Task Recovery_does_nothing_when_the_crash_came_before_the_redirect()
    {
        WriteJournal(_local, _universal);
        Assert.Equal(RecoveryStatus.NothingToDo, (await Recover()).Status);
        Assert.Empty(_shell.SetCalls);
        Assert.Null(_journal.Load());
    }

    [Fact]
    public async Task Recovery_completes_a_switch_whose_destination_is_already_showing()
    {
        await _engine.SwitchAsync(_local, _universal);
        _shell.Positions["u1.txt"] = new(800, 800);
        await SaveAsync(_universal);
        _shell.Positions["u1.txt"] = new(0, 100);
        WriteJournal(_local, _universal);
        Assert.Equal(RecoveryStatus.Completed, (await Recover()).Status);
        Assert.Equal(_universal.Path, _shell.GetPath());
        Assert.Equal(new PixelPoint(800, 800), _shell.Positions["u1.txt"]);
    }

    [Fact]
    public async Task Recovery_uses_the_fallback_when_both_folders_are_gone()
    {
        var gone1 = new DesktopLocation(Guid.NewGuid(), Path.Combine(_temp.Path, "gone1"));
        var gone2 = new DesktopLocation(Guid.NewGuid(), Path.Combine(_temp.Path, "gone2"));
        _shell.SetPath(gone2.Path);
        WriteJournal(gone1, gone2);
        Assert.Equal(RecoveryStatus.RolledBack, (await Recover()).Status);
        Assert.Equal(_local.Path, _shell.GetPath());
    }

    [Fact]
    public async Task Recovery_respects_a_desktop_folder_chosen_afterwards()
    {
        var other = _temp.Dir("other");
        _shell.SetPath(other);
        WriteJournal(_local, _universal);
        await Recover();
        Assert.Equal(other, _shell.GetPath());
        Assert.Null(_journal.Load());
    }

    [Fact]
    public async Task Recovery_turns_align_to_grid_back_on()
    {
        _journal.SnapToGridPending = true;
        await Recover();
        Assert.True(_shell.SnapToGrid);
        Assert.False(_journal.SnapToGridPending);
    }

    [Fact]
    public async Task Forced_switch_succeeds_although_explorer_is_down()
    {
        await _engine.SwitchAsync(_local, _universal);
        _shell.ShellDown = true;
        var result = await _engine.SwitchAsync(_universal, _local, new SwitchOptions { Force = true, AllowUnsavedLayout = true });
        Assert.Equal(SwitchStatus.Succeeded, result.Status);
        Assert.Equal(_local.Path, _shell.GetPath());
        Assert.Contains(result.Issues, i => i.Code == "switch.refresh");
    }

    [Fact]
    public async Task Restoring_positions_by_hand_respects_the_present_view()
    {
        await SaveAsync(_local);
        (_shell.AutoArrange, _shell.IconSize) = (true, 96);
        Assert.Equal(LayoutRestoreStatus.AutoArrangeOn, (await _engine.RestoreLayoutAsync(_local))!.Status);
        Assert.Equal((true, 96, 0), (_shell.AutoArrange, _shell.IconSize, _shell.Applies));
    }
}
