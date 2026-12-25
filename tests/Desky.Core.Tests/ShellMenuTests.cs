using Desky.Core.FileSystem;
using Desky.Core.Ipc;
using Desky.Core.Layout;
using Desky.Core.Profiles;
using Desky.Core.Storage;
using Desky.Core.Switching;

namespace Desky.Core.Tests;

/// <summary>The right-click menu: what it says and where it leads. Whether Explorer shows it is a question for Windows.</summary>
public sealed class ShellMenuTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly AppPaths _paths;
    public ShellMenuTests() => _paths = new AppPaths(Path.Combine(_temp.Path, "data"));
    public void Dispose() => _temp.Dispose();

    private DesktopService NewService(FakeShell shell)
    {
        var clock = new FastClock();
        var layouts = new LayoutStore(_paths.Layouts, clock);
        var journal = new JournalStore(_paths);
        var validator = new DirectoryValidator(new FileSystemDirectoryProbe());
        var engine = new SwitchEngine(shell, shell, validator, new LayoutService(shell, layouts, journal, clock, NullEventLog.Instance), journal, new SwitchLock(_paths), clock, NullEventLog.Instance);
        return new DesktopService(new SettingsStore(_paths), shell, engine, validator, layouts, clock);
    }

    private async Task<(DesktopService Service, FakeShell Shell, DesktopProfile[] Locals)> SetUp(int locals, bool universal = true)
    {
        var shell = new FakeShell(_temp.Dir("start"));
        var service = NewService(shell);
        await service.StartAsync();
        Assert.Null(await service.SetUpAsync(universal ? _temp.Dir("u") : null, Enumerable.Range(1, locals).Select(i => _temp.Dir($"l{i}")).ToList()));
        return (service, shell, ProfileManager.Locals(service.Settings).ToArray());
    }

    private static ShellMenu Menu(DesktopService s) => ShellMenu.For(s.Settings, s.Active?.Id, s.CurrentPath);

    [Fact]
    public async Task The_quick_action_follows_the_desktop_in_use()
    {
        var (service, _, locals) = await SetUp(1);
        await service.SwitchToAsync(service.Universal!.Id);
        Assert.Equal(new ShellMenuItem("Switch to Local Desktop", new(AppAction.SwitchToLocal)), Menu(service).Switch);
        Assert.Equal(service.Universal.Path, Menu(service).DesktopPath);
        await service.SwitchToAsync(locals[0].Id);
        Assert.Equal(new ShellMenuItem("Switch to Universal Desktop", new(AppAction.SwitchToUniversal)), Menu(service).Switch);
        Assert.Empty(Menu(service).Choose); // One local desktop: no submenu.
    }

    [Fact]
    public async Task The_submenu_lists_every_desktop_and_follows_changes()
    {
        var (service, _, locals) = await SetUp(2);
        await service.SwitchToAsync(locals[1].Id);
        Assert.Equal([("Universal Desktop", false), ("Local Desktop", false), ("Local Desktop 2", true)], Menu(service).Choose.Select(i => (i.Label, i.IsActive)));
        Assert.Equal([service.Universal!.Id, locals[0].Id, locals[1].Id], Menu(service).Choose.Select(i => i.Command.ProfileId!.Value));

        await service.UpdateProfileAsync(locals[0] with { Name = "Work" });
        var (extra, _) = await service.AddProfileAsync("Games", _temp.Dir("games"));
        Assert.Equal(["Universal Desktop", "Work", "Local Desktop 2", "Games"], Menu(service).Choose.Select(i => i.Label));

        // From one local desktop to another.
        await service.SwitchToAsync(extra!.Id);
        Assert.Equal("Games", Assert.Single(Menu(service).Choose, i => i.IsActive).Label);
        service.RemoveProfile(locals[0].Id);
        service.RemoveProfile(locals[1].Id);
        Assert.Empty(Menu(service).Choose);
        Assert.NotNull(Menu(service).Switch);

        // The role can move: the menu describes the roles as they are now.
        service.SetUniversal(extra.Id, true);
        Assert.Equal("Switch to Local Desktop", Menu(service).Switch!.Label);
    }

    [Fact]
    public async Task Local_goes_to_the_one_used_last_also_after_a_restart()
    {
        var (service, shell, locals) = await SetUp(3);
        await service.SwitchToAsync(locals[0].Id);
        await service.SwitchToAsync(locals[1].Id);
        await service.SwitchToAsync(service.Universal!.Id);
        Assert.Equal(locals[1].Id, (await service.FindLocalAsync())?.Id);

        service = NewService(shell);
        await service.StartAsync();
        Assert.Equal(locals[1].Id, (await service.FindLocalAsync())?.Id);

        // While a local desktop is in use it is the answer itself, so an outdated menu changes nothing.
        await service.SwitchToAsync(locals[2].Id);
        Assert.Equal(locals[2].Id, (await service.FindLocalAsync())?.Id);
        Assert.Equal(SwitchStatus.AlreadyActive, (await service.SwitchToAsync(locals[2].Id)).Status);
    }

    [Fact]
    public async Task Without_the_last_local_desktop_the_first_usable_one_is_taken()
    {
        var (service, shell, locals) = await SetUp(3);
        await service.SwitchToAsync(locals[2].Id);
        await service.SwitchToAsync(service.Universal!.Id);
        service.RemoveProfile(locals[2].Id);
        Assert.Null(service.Settings.LastLocalProfileId);
        Assert.Equal(locals[0].Id, (await service.FindLocalAsync())?.Id);
        Directory.Delete(locals[0].Path);
        Assert.Equal(locals[1].Id, (await service.FindLocalAsync())?.Id);

        // An id that belongs to nothing, for example from a file edited by hand.
        service.Update(s => s with { LastLocalProfileId = Guid.NewGuid() });
        Assert.Equal(locals[1].Id, (await service.FindLocalAsync())?.Id);
        // The last local desktop became the universal one.
        service.Update(s => s with { LastLocalProfileId = locals[1].Id });
        service.SetUniversal(locals[1].Id, true);
        Assert.NotEqual(locals[1].Id, (await service.FindLocalAsync())?.Id);
        Assert.True(PathRules.AreSame(Path.Combine(_temp.Path, "u"), shell.GetPath()));
    }

    [Fact]
    public async Task Only_local_desktops_go_back_to_the_one_before()
    {
        var (service, _, locals) = await SetUp(3, universal: false);
        await service.SwitchToAsync(locals[2].Id);
        await service.SwitchToAsync(locals[1].Id);
        Assert.Equal(new ShellMenuItem("Switch to Local Desktop 3", new(AppAction.Switch, locals[2].Id)), Menu(service).Switch);
        Assert.Equal(3, Menu(service).Choose.Count);
    }

    [Fact]
    public async Task Nowhere_to_go_means_no_menu()
    {
        Assert.True(ShellMenu.For(new DeskySettings(), null, "/x").IsEmpty);
        var (service, _, _) = await SetUp(0);
        Assert.False(Menu(service).IsEmpty); // Windows still shows another folder.
        await service.SwitchToAsync(service.Universal!.Id);
        Assert.True(Menu(service).IsEmpty);
    }

    [Theory]
    [InlineData("Work & Play", "Work && Play")]
    [InlineData("@C:\\evil.dll,-1", "\u200E@C:\\evil.dll,-1")]
    [InlineData(" @shell32.dll,-1", "\u200E @shell32.dll,-1")]
    [InlineData("a\r\nb\0", "ab")]
    public async Task Names_are_only_ever_text(string name, string label)
    {
        Assert.Equal(label, ShellMenu.LabelFor(name));
        var (service, _, locals) = await SetUp(2);
        await service.UpdateProfileAsync(locals[0] with { Name = "\" --exit & calc %1" });
        await service.SwitchToAsync(locals[0].Id);
        Assert.All(Menu(service).Choose.Append(Menu(service).Switch!), i => Assert.Matches("^--switch(-universal|-local| [0-9a-f-]{36})$", i.Command.ToArguments()));
    }
}
