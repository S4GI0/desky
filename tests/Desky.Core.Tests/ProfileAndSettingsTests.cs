using Desky.Core.FileSystem;
using Desky.Core.Layout;
using Desky.Core.Profiles;
using Desky.Core.Storage;
using Desky.Core.Switching;

namespace Desky.Core.Tests;

public sealed class ProfileAndSettingsTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly AppPaths _paths;
    public ProfileAndSettingsTests() => _paths = new AppPaths(Path.Combine(_temp.Path, "data"));
    public void Dispose() => _temp.Dispose();

    private static DesktopProfile P(string name, bool ring = true) => new(Guid.NewGuid(), name, "/desk/" + name, InQuickSwitch: ring);

    private (DesktopService Service, FakeShell Shell) NewService(string desktop, FakeShell? shell = null)
    {
        var clock = new FastClock();
        shell ??= new FakeShell(desktop) { DefaultPath = Path.Combine(_temp.Path, "default") };
        var layouts = new LayoutStore(_paths.Layouts, clock);
        var journal = new JournalStore(_paths);
        var validator = new DirectoryValidator(new FileSystemDirectoryProbe());
        var engine = new SwitchEngine(shell, shell, validator, new LayoutService(shell, layouts, journal, clock, NullEventLog.Instance), journal, new SwitchLock(_paths), clock, NullEventLog.Instance);
        return (new DesktopService(new SettingsStore(_paths), shell, engine, validator, layouts, clock), shell);
    }

    /// <summary>The usual starting point: the Windows desktop is one of the two desktops.</summary>
    private async Task<(DesktopService Service, FakeShell Shell, DesktopProfile Home, DesktopProfile Other)> SetUp(params string[] homeFiles)
    {
        var home = _temp.Dir("home", homeFiles);
        var (service, shell) = NewService(home);
        await service.StartAsync();
        Assert.Null(await service.SetUpAsync(_temp.Dir("other", "x.txt"), [home]));
        return (service, shell, service.Settings.Profiles[1], service.Settings.Profiles[0]);
    }

    [Fact]
    public async Task First_start_records_the_current_folder_but_assigns_it_to_nothing()
    {
        var home = _temp.Dir("home");
        var (service, _) = NewService(home);
        await service.StartAsync();
        Assert.Equal(home, service.PreDesky.Path);
        Assert.Empty(service.Settings.Profiles);
        Assert.Null(service.Active);
        Assert.False(service.Settings.OnboardingCompleted);
    }

    [Theory]
    [InlineData("home", "new-local", "Universal Desktop")]
    [InlineData("new-universal", "home", "Local Desktop")]
    [InlineData("new-universal", "new-local", null)]
    public async Task Setup_assigns_folders_without_switching_or_touching_files(string universal, string local, string? active)
    {
        var home = _temp.Dir("home", "a.txt", "b.txt");
        var (service, shell) = NewService(home);
        await service.StartAsync();
        shell.Positions["a.txt"] = new(700, 300);
        Assert.Null(await service.SetUpAsync(Path.Combine(_temp.Path, universal), [Path.Combine(_temp.Path, local)]));

        Assert.Equal(["Universal Desktop", "Local Desktop"], service.Settings.Profiles.Select(p => p.Name));
        Assert.All(service.Settings.Profiles, p => Assert.True(Directory.Exists(p.Path)));
        Assert.Equal(active, service.Active?.Name);
        Assert.True(service.Settings.OnboardingCompleted);
        Assert.Empty(shell.SetCalls);
        Assert.Equal(home, shell.GetPath());
        Assert.Equal((0, 0), (shell.Captures, shell.Applies));
        Assert.Equal(["a.txt", "b.txt"], Directory.GetFiles(home).Select(Path.GetFileName).Order());
        foreach (var made in new[] { universal, local }.Where(n => n != "home")) Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(_temp.Path, made)));

        // Whichever desktop got the folder, if any: switching away and back restores it like any other.
        var there = service.Settings.Profiles.First(p => p.Id != service.Active?.Id);
        var back = service.Active ?? (await service.AddProfileAsync("Mine", home)).Profile!;
        Assert.True((await service.SwitchToAsync(there.Id)).IsSuccess);
        Assert.True((await service.SwitchToAsync(back.Id)).IsSuccess);
        Assert.Equal(new PixelPoint(700, 300), shell.Positions["a.txt"]);
        Assert.Equal(home, service.PreDesky.Path);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 0)]
    public async Task Setup_allows_every_combination(bool universal, int locals)
    {
        var (service, shell) = NewService(_temp.Dir("home"));
        await service.StartAsync();
        Assert.Null(await service.SetUpAsync(universal ? _temp.Dir("u") : null, Enumerable.Range(1, locals).Select(i => _temp.Dir($"l{i}")).ToList()));
        Assert.Equal(locals + (universal ? 1 : 0), service.Settings.Profiles.Count);
        Assert.Equal(universal ? "Universal Desktop" : null, service.Universal?.Name);
        Assert.Equal(new[] { "Local Desktop", "Local Desktop 2", "Local Desktop 3", "Local Desktop 4" }.Take(locals), service.Settings.Profiles.Where(p => p.Id != service.Universal?.Id).Select(p => p.Name));
        foreach (var p in service.Settings.Profiles.Reverse()) Assert.True((await service.SwitchToAsync(p.Id)).IsSuccess);
        var (second, _) = NewService("", shell);
        await second.StartAsync();
        Assert.Equal(service.Universal, second.Universal);
    }

    [Fact]
    public async Task Any_desktop_can_become_the_universal_one_and_back()
    {
        var (service, shell, local, universal) = await SetUp("a.txt");
        var (work, _) = await service.AddProfileAsync("Work", _temp.Dir("work"));

        // Desky's names follow the role, the user's don't. Nothing is switched or moved.
        service.SetUniversal(local.Id, true);
        Assert.Equal([(universal.Id, "Local Desktop"), (local.Id, "Universal Desktop"), (work!.Id, "Work")], service.Settings.Profiles.Select(p => (p.Id, p.Name)));
        Assert.Equal(local.Id, service.Universal?.Id);
        service.SetUniversal(work.Id, true);
        Assert.Equal(["Local Desktop", "Local Desktop 2", "Work"], service.Settings.Profiles.Select(p => p.Name));
        service.SetUniversal(local.Id, false); // Doesn't have it.
        Assert.Equal(work.Id, service.Universal?.Id);
        service.SetUniversal(work.Id, false);
        Assert.Null(service.Universal);
        Assert.Empty(shell.SetCalls);
        Assert.Equal([universal.Path, local.Path, work.Path], service.Settings.Profiles.Select(p => p.Path));

        // "None" is remembered and not taken for a file of an earlier version, whatever a desktop is called.
        Assert.Null(await service.UpdateProfileAsync(work with { Name = "Universal Desktop" }));
        var (again, _) = NewService("", shell);
        await again.StartAsync();
        Assert.Null(again.Universal);

        // With the role, a new desktop can take over the name as well.
        Assert.Null(await service.UpdateProfileAsync(work with { Name = "Universal Desktop" }, universal: true));
        var (extra, error) = await service.AddProfileAsync("Universal Desktop", _temp.Dir("extra"), universal: true);
        Assert.Null(error);
        Assert.Equal(extra!.Id, service.Universal?.Id);
        Assert.Equal("Local Desktop 3", service.Settings.Profiles.First(p => p.Id == work.Id).Name);
        Assert.Null(service.RemoveProfile(extra.Id));
        Assert.Null(service.Universal);
    }

    [Fact]
    public async Task The_universal_desktop_of_version_0_4_is_recognized()
    {
        var (_, shell, home, other) = await SetUp();
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(_paths.Settings))!.AsObject();
        Assert.True(json.Remove("universalProfileId"));
        File.WriteAllText(_paths.Settings, json.ToJsonString());
        var (service, _) = NewService(home.Path, shell);
        await service.StartAsync();
        Assert.Equal(other.Id, service.Universal?.Id);
        Assert.Contains("universalProfileId", File.ReadAllText(_paths.Settings));
    }

    [Theory]
    [InlineData("home", "home", "profile.path")]
    [InlineData("home", "HOME/", "profile.path")]
    [InlineData("home", "home/inside", "profile.nested")]
    [InlineData("home/inside", "home", "profile.nested")]
    [InlineData("home", "no/such/parent", "path.missing")]
    [InlineData("home", "home/a.txt", "path.file")]
    public async Task Setup_refuses_conflicting_folders_and_leaves_nothing_behind(string universal, string local, string code)
    {
        var (service, _) = NewService(_temp.Dir("home", "a.txt"));
        if (local == "HOME/") _temp.Dir("HOME"); // Windows would see the same folder; the test may run on a case-sensitive disk.
        await service.StartAsync();
        Assert.Equal(code, (await service.SetUpAsync(Path.Combine(_temp.Path, universal), [Path.Combine(_temp.Path, local)]))?.Code);
        Assert.Empty(service.Settings.Profiles);
        Assert.False(service.Settings.OnboardingCompleted);
        Assert.False(Directory.Exists(Path.Combine(_temp.Path, "home", "inside")));
    }

    [Fact]
    public async Task Pre_desky_folder_survives_loss_of_all_settings_and_a_second_setup()
    {
        var (service, shell, home, other) = await SetUp();
        await service.SwitchToAsync(other.Id);
        File.WriteAllText(_paths.Settings, "{ not json");
        File.Delete(_paths.Settings + ".bak");

        var (second, _) = NewService(home.Path, shell);
        Assert.True((await second.StartAsync()).SettingsDamaged);
        Assert.Equal(home.Path, second.PreDesky.Path);
        Assert.Null(await second.SetUpAsync(other.Path, [_temp.Dir("third")]));
        Assert.Equal(home.Path, second.PreDesky.Path);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_lost_pre_desky_record_is_not_replaced_by_the_current_desktop(bool damaged)
    {
        var (service, shell, home, other) = await SetUp();
        await service.SwitchToAsync(other.Id);
        // Not even when the profile with that folder is gone.
        Assert.Null(service.RemoveProfile(home.Id));
        File.Delete(_paths.PreDesky + ".bak");
        if (damaged) File.WriteAllText(_paths.PreDesky, "???"); else File.Delete(_paths.PreDesky);
        var (second, _) = NewService(home.Path, shell);
        await second.StartAsync();
        Assert.Equal(home.Path, second.PreDesky.Path);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Settings_of_version_0_2_are_migrated(bool completed)
    {
        var home = _temp.Dir("home");
        Directory.CreateDirectory(_paths.Root);
        var id = Guid.NewGuid();
        File.WriteAllText(_paths.Settings, $$"""
            {"schemaVersion":1,"onboardingCompleted":{{(completed ? "true" : "false")}},"appearance":"Dark","quickSwitchMode":"LastUsed","allowExplorerRestart":true,
            "saveLayoutInBackground":false,"restoreLayoutOnDisplayChange":false,
            "profiles":[{"id":"{{id}}","name":"Mine","path":{{System.Text.Json.JsonSerializer.Serialize(home)}},"isOriginal":true,"inQuickSwitch":false}]}
            """);
        var (service, _) = NewService(_temp.Dir("elsewhere"));
        await service.StartAsync();
        Assert.Equal(home, service.PreDesky.Path); // The old flag is the only trace of it here.
        Assert.True(service.Settings is { Appearance: Appearance.Dark, QuickSwitchMode: QuickSwitchMode.LastUsed, AllowExplorerRestart: true });
        if (completed) Assert.Equal(new DesktopProfile(id, "Mine", home, InQuickSwitch: false), Assert.Single(service.Settings.Profiles));
        else Assert.Empty(service.Settings.Profiles);

        Assert.False(service.Settings.ReduceMotion);
        service.Update(s => s with { ReduceMotion = true });
        var (second, _) = NewService(home);
        await second.StartAsync();
        Assert.True(second.Settings.ReduceMotion);
        Assert.DoesNotContain("isOriginal", File.ReadAllText(_paths.Settings));
    }

    [Fact]
    public async Task Turning_icon_positions_off_in_an_earlier_version_no_longer_has_an_effect()
    {
        var (_, shell, home, other) = await SetUp("a.txt");
        var text = File.ReadAllText(_paths.Settings);
        File.WriteAllText(_paths.Settings, text.Insert(text.IndexOf('{') + 1, "\"preserveIconPositions\": false,"));
        shell.Positions["a.txt"] = new(700, 300);
        var (service, _) = NewService(home.Path, shell);
        await service.StartAsync();
        Assert.DoesNotContain("preserveIconPositions", File.ReadAllText(_paths.Settings));
        Assert.Equal([other.Id, home.Id], service.Settings.Profiles.Select(p => p.Id));
        await service.SwitchToAsync(other.Id);
        await service.SwitchToAsync(home.Id);
        Assert.Equal(new PixelPoint(700, 300), shell.Positions["a.txt"]);
    }

    [Fact]
    public async Task Icons_are_read_only_when_switching()
    {
        var (service, shell, home, other) = await SetUp("a.txt");
        await service.ExistsAsync(home.Path);
        await service.ProbeAsync(home.Path);
        Assert.Equal(0, shell.Captures);
        Assert.False(Directory.Exists(_paths.Layouts));
        await service.SwitchToAsync(other.Id);
        Assert.NotNull(service.Preview(home.Id));
        Assert.Null(service.Preview(other.Id));
    }

    [Fact]
    public async Task An_unsaved_layout_stops_every_way_to_switch_until_the_user_agrees()
    {
        var (service, shell, home, other) = await SetUp("a.txt");
        File.WriteAllText(_paths.Layouts, "");
        Assert.Equal(SwitchStatus.LayoutNotSaved, (await service.SwitchToAsync(other.Id)).Status);
        Assert.Empty(shell.SetCalls);
        Assert.True((await service.SwitchToAsync(other.Id, allowUnsavedLayout: true)).IsSuccess);
        Assert.Equal(SwitchStatus.LayoutNotSaved, (await service.SwitchToAsync(home.Id)).Status);
        Assert.Equal(other.Path, shell.GetPath());
    }

    [Fact]
    public async Task An_interrupted_switch_is_repaired_by_the_next_one()
    {
        var (service, shell, _, p) = await SetUp();
        new JournalStore(_paths).Save(new SwitchJournal(Guid.NewGuid(), default, Guid.NewGuid(), shell.GetPath(), null, p.Id, p.Path));
        var result = await service.SwitchToAsync(p.Id);
        Assert.Equal(SwitchStatus.Succeeded, result.Status);
        Assert.Equal(p.Path, shell.GetPath());
    }

    [Fact]
    public async Task Success_reports_only_confirmed_icons()
    {
        var (service, shell, original, p) = await SetUp("a.txt", "b.txt");
        Assert.Null((await service.SwitchToAsync(p.Id)).IconsInPlace); // Nothing remembered yet.
        Assert.Equal(3, (await service.SwitchToAsync(original.Id)).IconsInPlace); // Two files and the Recycle Bin.
        shell.FailApply = new ShellUnavailableException("gone");
        shell.Positions["a.txt"] = new(900, 900);
        await service.SwitchToAsync(p.Id);
        Assert.Null((await service.SwitchToAsync(original.Id)).IconsInPlace);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Uninstalling_keeps_whichever_desktop_is_in_use(bool explorerRuns)
    {
        var (service, shell, _, other) = await SetUp("a.txt");
        await service.SwitchToAsync(other.Id);
        shell.SetCalls.Clear();
        shell.ShellDown = !explorerRuns;
        Assert.True((await service.PrepareUninstallAsync()).IsSuccess);
        Assert.Equal(other.Path, shell.GetPath());
        Assert.Empty(shell.SetCalls);
    }

    [Fact]
    public async Task Uninstalling_replaces_only_a_desktop_that_cannot_be_opened()
    {
        var (service, shell, home, other) = await SetUp("a.txt");
        await service.SwitchToAsync(other.Id);
        Directory.Move(other.Path, other.Path + "-offline");
        Assert.True((await service.PrepareUninstallAsync()).IsSuccess);
        Assert.Equal(home.Path, shell.GetPath());

        // Neither folder is left: the Windows default is created, empty.
        Directory.Move(home.Path, home.Path + "-offline");
        Assert.False(Directory.Exists(shell.DefaultPath));
        Assert.True((await service.PrepareUninstallAsync()).IsSuccess);
        Assert.Equal(shell.DefaultPath, shell.GetPath());
        Assert.True(File.Exists(Path.Combine(home.Path + "-offline", "a.txt")));
        Assert.True(File.Exists(Path.Combine(other.Path + "-offline", "x.txt")));
    }

    [Fact]
    public async Task Uninstalling_finishes_an_interrupted_switch_first()
    {
        var (service, shell, home, other) = await SetUp();
        shell.SetPath(other.Path);
        new JournalStore(_paths).Save(new SwitchJournal(Guid.NewGuid(), default, home.Id, home.Path, null, other.Id, other.Path));
        Assert.True((await service.PrepareUninstallAsync()).IsSuccess);
        Assert.Equal(other.Path, shell.GetPath());
        Assert.Null(new JournalStore(_paths).Load());
    }

    [Fact]
    public async Task Any_inactive_profile_can_be_removed_and_its_files_stay()
    {
        var (service, _, home, other) = await SetUp("keep.txt");
        Assert.Equal("profile.active", service.RemoveProfile(home.Id)?.Code);
        await service.SwitchToAsync(other.Id);
        Assert.Null(service.RemoveProfile(home.Id));
        Assert.True(File.Exists(Path.Combine(home.Path, "keep.txt")));
        Assert.Equal(home.Path, service.PreDesky.Path);
    }

    [Fact]
    public void Profile_rules()
    {
        var (settings, original, _) = ProfileManager.Add(new DeskySettings(), "Local", "/desk/local");
        (settings, var work, _) = ProfileManager.Add(settings, "  Work ", "/desk/work/");
        Assert.Equal("Work", work!.Name);
        Assert.Equal("profile.name", ProfileManager.Add(settings, "WORK", "/desk/x").Error?.Code);
        Assert.Equal("profile.name", ProfileManager.Add(settings, " ", "/desk/x").Error?.Code);
        Assert.Equal("profile.path", ProfileManager.Add(settings, "New", "/desk/WORK").Error?.Code);
        Assert.Equal("profile.nested", ProfileManager.Add(settings, "New", "/desk/work/sub").Error?.Code);
        Assert.Equal("profile.nested", ProfileManager.Add(settings, "New", "/desk").Error?.Code);
        Assert.Null(ProfileManager.Update(settings, original! with { Path = "/desk/z" }, null).Error);
        Assert.Equal("profile.active", ProfileManager.Update(settings, work with { Path = "/desk/z" }, work.Id).Error?.Code);
        Assert.Equal("profile.active", ProfileManager.Remove(settings, work.Id, work.Id).Error?.Code);
        Assert.Null(ProfileManager.Update(settings, original with { Name = "Mine" }, original.Id).Error);

        var key = new Hotkey(HotkeyModifiers.Ctrl | HotkeyModifiers.Alt, 'D');
        (settings, _) = ProfileManager.Update(settings, work with { Hotkey = key }, null);
        Assert.Equal("profile.hotkey", ProfileManager.Update(settings, original with { Hotkey = key }, null).Error?.Code);
        Assert.Equal("Ctrl+Alt+D", key.ToString());
        Assert.False(new Hotkey(HotkeyModifiers.Shift, 'D').IsValid);
    }

    [Fact]
    public void Quick_switch_toggles_two_and_is_configurable_for_more()
    {
        DesktopProfile a = P("a"), b = P("b", ring: false), c = P("c"), d = P("d");
        var two = new DeskySettings { Profiles = [a, b], QuickSwitchMode = QuickSwitchMode.Menu };
        Assert.Equal(b, ProfileManager.QuickSwitchTarget(two, a.Id));
        Assert.Equal(a, ProfileManager.QuickSwitchTarget(two, b.Id));

        var four = new DeskySettings { Profiles = [a, b, c, d], PreviousProfileId = d.Id };
        Assert.Equal(c, ProfileManager.QuickSwitchTarget(four, a.Id));
        Assert.Equal(c, ProfileManager.QuickSwitchTarget(four, b.Id));
        Assert.Equal(a, ProfileManager.QuickSwitchTarget(four, d.Id));
        Assert.Equal(a, ProfileManager.QuickSwitchTarget(four, null));
        Assert.Equal(d, ProfileManager.QuickSwitchTarget(four with { QuickSwitchMode = QuickSwitchMode.LastUsed }, a.Id));
        Assert.Null(ProfileManager.QuickSwitchTarget(four with { QuickSwitchMode = QuickSwitchMode.Menu }, a.Id));
        Assert.Null(ProfileManager.QuickSwitchTarget(new DeskySettings { Profiles = [a] }, a.Id));
    }

    [Fact]
    public void Settings_round_trip_and_recover_from_damage()
    {
        var store = new SettingsStore(_paths);
        var settings = new DeskySettings { OnboardingCompleted = true, QuickSwitchMode = QuickSwitchMode.LastUsed, Profiles = [P("a") with { Hotkey = new(HotkeyModifiers.Win, 0x70) }] };
        store.Save(settings);
        store.Save(settings with { AllowExplorerRestart = true });
        var loaded = store.Load(out var damaged, out _);
        Assert.False(damaged);
        Assert.True(loaded.AllowExplorerRestart);
        Assert.Equal(settings.Profiles[0], loaded.Profiles[0]);

        File.WriteAllText(_paths.Settings, "{\"profiles\": [");
        Assert.True(store.Load(out damaged, out _).OnboardingCompleted);
        Assert.True(damaged);
        store.Save(settings); // Must not turn the damaged file into the backup.
        File.WriteAllText(_paths.Settings, "");
        Assert.Single(store.Load(out _, out _).Profiles);
    }

    [Fact]
    public void Settings_from_a_newer_version_are_not_touched()
    {
        var store = new SettingsStore(_paths);
        store.Save(new DeskySettings { SchemaVersion = 99 });
        Assert.Throws<SettingsTooNewException>(() => store.Load(out _, out _));
    }
}
