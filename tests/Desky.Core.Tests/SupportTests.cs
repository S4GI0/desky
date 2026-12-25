using Desky.Core.Diagnostics;
using Desky.Core.FileSystem;
using Desky.Core.Ipc;
using Desky.Core.Layout;
using Desky.Core.Profiles;
using Desky.Core.Providers;

namespace Desky.Core.Tests;

public sealed class SupportTests : IDisposable
{
    private readonly TempFolder _temp = new();
    public void Dispose() => _temp.Dispose();

    private sealed class StubProbe(Func<DirectoryProbeResult> result) : IDirectoryProbe { public DirectoryProbeResult Probe(string path) => result(); }

    [Theory]
    [InlineData("Universal Desktop", "Universal Desktop")]
    [InlineData(" Work: A/B? ", "Work AB")]
    [InlineData("..", "Desktop")]
    [InlineData("con", "Desktop")]
    [InlineData("LPT1.backup", "Desktop")]
    [InlineData("Company", "Company")]
    public void Suggested_folder_names_are_valid_and_stay_inside_the_sync_folder(string name, string expected) =>
        Assert.Equal(Path.Combine("root", expected), Desky.Core.Providers.SyncProvider.FolderFor("root", name));

    [Fact]
    public async Task Path_validation()
    {
        var dir = _temp.Dir("ok", "file.txt");
        var windows = _temp.Dir("windows");
        var profile = _temp.Dir("user");
        var validator = new DirectoryValidator(new FileSystemDirectoryProbe(), new ProtectedLocations([profile], [windows]));
        async Task<string?> Code(string? path) => (await validator.ValidateAsync(path)).FirstError?.Code;
        Assert.Null(await Code(dir));
        Assert.Null(await Code(_temp.Dir("user/Desktop")));
        Assert.Equal("path.empty", await Code(" "));
        Assert.Equal("path.invalid", await Code("relative/path"));
        Assert.Equal("path.missing", await Code(Path.Combine(dir, "nope")));
        Assert.Equal("path.file", await Code(Path.Combine(dir, "file.txt")));
        Assert.Equal("path.root", await Code(Path.GetPathRoot(dir)));
        Assert.Equal("path.long", await Code(Path.Combine(dir, new string('x', 250))));
        Assert.Equal("path.protected", await Code(_temp.Dir("windows/System32")));
        Assert.Equal("path.protected", await Code(profile + Path.DirectorySeparatorChar));
    }

    [Fact]
    public async Task Unavailable_storage_is_reported_not_thrown()
    {
        var path = _temp.Path;
        var slow = new DirectoryValidator(new StubProbe(() => { Thread.Sleep(2000); return null!; }), timeout: TimeSpan.FromMilliseconds(50));
        Assert.Equal("path.timeout", (await slow.ValidateAsync(path)).FirstError?.Code);
        var drive = new DirectoryValidator(new StubProbe(() => DirectoryProbeResult.Unavailable(DirectoryAvailability.DriveUnavailable)));
        Assert.Equal("path.drive", (await drive.ValidateAsync(path)).FirstError?.Code);
        var cloud = new DirectoryValidator(new StubProbe(() => new(DirectoryAvailability.Available, [new("a", false, true)], false, StorageKind.Network)));
        var result = await cloud.ValidateAsync(path);
        Assert.True(result.IsValid);
        Assert.Equal(["path.network", "path.placeholders", "path.readonly"], result.Issues.Select(i => i.Code).Order());
    }

    [Theory]
    [InlineData(@"C:\Users\Me\Desktop\", @"c:/users/me/desktop", true)]
    [InlineData(@"\\?\C:\A", @"C:\a", true)]
    [InlineData(@"\\?\UNC\nas\x", @"\\nas\x", true)]
    [InlineData(@"C:\A", @"C:\AB", false)]
    public void Paths_compare_like_windows(string a, string b, bool same) => Assert.Equal(same, PathRules.AreSame(a, b));

    [Fact]
    public void Inside_needs_a_separator()
    {
        Assert.True(PathRules.IsInside(@"C:\Windows\x", @"c:\windows\"));
        Assert.False(PathRules.IsInside(@"C:\WindowsOld", @"C:\Windows"));
        Assert.False(PathRules.IsInside(@"C:\Windows", @"C:\Windows"));
    }

    [Fact]
    public void Command_line_is_a_closed_set()
    {
        var id = Guid.NewGuid();
        Assert.Equal(new AppCommand(AppAction.Show), AppCommand.Parse([]));
        Assert.Equal(new AppCommand(AppAction.Switch, id), AppCommand.Parse(["--switch", id.ToString()]));
        Assert.Null(AppCommand.Parse(["--switch", @"C:\evil"]));
        Assert.All(new[] { $"{{{id}}}", id.ToString("N"), $"{id} --exit", "", "Work" }, bad => Assert.Null(AppCommand.Parse(["--switch", bad])));
        Assert.Null(AppCommand.Parse(["--switch", id.ToString(), "extra"]));
        Assert.Null(AppCommand.Parse(["--switch-local", id.ToString()]));
        Assert.Equal(new AppCommand(AppAction.SwitchToLocal), AppCommand.Parse(["--switch-local"]));
        Assert.Equal(new AppCommand(AppAction.SwitchToUniversal), AppCommand.Parse(["--switch-universal"]));
        Assert.Null(AppCommand.Parse(["--quick-switch", "--extra"]));
        Assert.Null(AppCommand.Parse(["--restore-original"]));
        Assert.Null(AppCommand.Parse(["whatever"]));
        foreach (var command in new[] { new AppCommand(AppAction.Switch, id, true), new(AppAction.PrepareUninstall, null, true), new(AppAction.Show) })
            Assert.Equal(command, AppCommand.Parse(command.ToArguments().Split(' ', StringSplitOptions.RemoveEmptyEntries)));
    }

    [Fact]
    public async Task Pipe_delivers_commands_and_results()
    {
        var pipe = new CommandPipe("desky-test-" + Guid.NewGuid().ToString("N"));
        Assert.Null(await pipe.SendAsync(new(AppAction.Show), TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(1)));
        using var stop = new CancellationTokenSource();
        var received = new List<AppCommand>();
        var server = pipe.ServeAsync(c => { received.Add(c); return Task.FromResult(c.Action == AppAction.QuickSwitch); }, stop.Token);
        Assert.True(await pipe.SendAsync(new(AppAction.QuickSwitch), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5)));
        Assert.False(await pipe.SendAsync(new(AppAction.PrepareUninstall), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5)));
        Assert.Equal(2, received.Count);
        stop.Cancel();
        await server;
    }

    [Fact]
    public void Provider_files_yield_only_folders()
    {
        Assert.Equal([@"C:\Users\me\Dropbox", @"D:\Work"], ProviderParsers.Dropbox("""{"personal":{"path":"C:\\Users\\me\\Dropbox","host":1},"business":{"path":"D:\\Work"}}"""));
        Assert.Empty(ProviderParsers.Dropbox("nope"));
        Assert.Equal([@"C:\Users\me\Nextcloud"], ProviderParsers.Nextcloud(["[Accounts]", @"0\dav_user=secret", @"0\Folders\1\localPath=C:/Users/me/Nextcloud/", @"0\Folders\1\targetPath=/"]));
        Assert.Equal([@"C:\Sync"], ProviderParsers.Syncthing(new StringReader("""
            <configuration version="37"><folder id="a" path="C:\Sync"><device id="X"/></folder>
            <gui><apikey>SECRET</apikey></gui><defaults><folder id="" path="~"/></defaults></configuration>
            """)));
        Assert.Empty(ProviderParsers.Syncthing(new StringReader("<broken")));
    }

    [Fact]
    public void Logs_and_reports_contain_no_paths_or_names()
    {
        var log = new FileEventLog(_temp.Path);
        log.Write("switch.failed", exception: new IOException(@"C:\Users\ada\Secret.docx is locked"));
        var profile = new DesktopProfile(Guid.NewGuid(), "Ada's private desk", @"C:\Users\ada\Desk");
        var report = DiagnosticReport.Build("1", "10", new DeskySettings { Profiles = [profile] }, profile, Screens.Single(1920, 1080), _ => ProfileLayouts.Empty, ["onedrive.backup"], log.Tail(10));
        Assert.Contains("switch.failed IOException 0x", report);
        Assert.DoesNotContain("ada", report, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Secret", report);
    }
}
