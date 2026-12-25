using System.Runtime.InteropServices;
using Desky.Core.FileSystem;
using Desky.Core.Profiles;
using Desky.Windows.Interop;

namespace Desky.Windows.Tests;

/// <summary>Safe on any Windows machine: nothing here changes the desktop or persistent settings outside a temporary folder.</summary>
public sealed class WindowsApiTests : IDisposable
{
    private readonly string _temp = Directory.CreateTempSubdirectory("desky-win-").FullName;
    public void Dispose() => Directory.Delete(_temp, true);

    [Fact]
    public void Reads_the_desktop_folder()
    {
        var folder = new KnownDesktopFolder();
        Assert.True(Path.IsPathFullyQualified(folder.GetPath()));
        Assert.True(Path.IsPathFullyQualified(folder.GetDefaultPath()));
        Assert.NotNull(folder.GetPublicDesktopPath());
    }

    [Fact]
    public void File_id_survives_a_rename_and_differs_between_files()
    {
        var a = Path.Combine(_temp, "a.txt");
        var b = Path.Combine(_temp, "b.txt");
        File.WriteAllText(a, "");
        File.WriteAllText(b, "");
        var id = FileIdentity.TryGet(a);
        Assert.NotNull(id);
        Assert.NotEqual(id, FileIdentity.TryGet(b));
        File.Move(a, a + ".renamed");
        Assert.Equal(id, FileIdentity.TryGet(a + ".renamed"));
        Assert.NotNull(FileIdentity.TryGet(_temp));
        Assert.Null(FileIdentity.TryGet(a));
    }

    [Fact]
    public void Probe_checks_write_access_without_creating_files()
    {
        var result = new WindowsDirectoryProbe().Probe(_temp);
        Assert.True(result is { IsAvailable: true, CanWrite: true });
        Assert.Empty(Directory.GetFileSystemEntries(_temp));
    }

    [Fact]
    public async Task System_folders_are_protected()
    {
        var validator = new DirectoryValidator(new WindowsDirectoryProbe(), WindowsDirectoryProbe.ProtectedLocations());
        async Task<string?> Code(string path) => (await validator.ValidateAsync(path)).FirstError?.Code;
        Assert.Equal("path.protected", await Code(Environment.SystemDirectory));
        Assert.Equal("path.protected", await Code(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));
        Assert.NotEqual("path.protected", await Code(new KnownDesktopFolder().GetDefaultPath()));
    }

    [Fact]
    public void Shortcuts_are_released_while_paused()
    {
        var key = new Hotkey(HotkeyModifiers.Ctrl | HotkeyModifiers.Alt | HotkeyModifiers.Shift, 0x87); // F24
        using var first = new GlobalHotkeys(IntPtr.Zero);
        using var other = new GlobalHotkeys(IntPtr.Zero);
        Assert.Empty(first.Replace([(key, () => { })]));
        Assert.Equal([key], other.Replace([(key, () => { })]));
        first.Pause(true);
        Assert.Empty(other.Replace([(key, () => { })]));
        other.Clear();
        first.Pause(false);
        Assert.Equal([key], other.Replace([(key, () => { })]));
    }

    [Fact]
    public void Only_ctrl_alt_combinations_can_block_typing()
    {
        Assert.Null(KeyboardLayoutInfo.CharacterBlockedBy(new Hotkey(HotkeyModifiers.Ctrl | HotkeyModifiers.Shift, 'Q')));
        Assert.Null(KeyboardLayoutInfo.CharacterBlockedBy(new Hotkey(HotkeyModifiers.Win | HotkeyModifiers.Alt, 'Q')));
    }

    [Fact]
    public void Displays_are_relative_to_the_virtual_screen()
    {
        var monitors = Displays.Read().Monitors;
        Assert.NotEmpty(monitors);
        Assert.Single(monitors, m => m.IsPrimary);
        Assert.Equal(0, monitors.Min(m => m.Bounds.Left));
        Assert.Equal(0, monitors.Min(m => m.Bounds.Top));
    }

    [Fact]
    public void Compatibility_and_provider_checks_run_without_any_provider()
    {
        Assert.NotNull(CompatibilityInspector.Inspect(new KnownDesktopFolder().GetPath()));
        Assert.All(ProviderDiscovery.Find(), f => Assert.True(Directory.Exists(f.Path)));
    }

    [Fact]
    public void Native_structures_have_their_documented_sizes()
    {
        Assert.Equal(976, Marshal.SizeOf<NativeMethods.NOTIFYICONDATA>());
        Assert.Equal(20, Marshal.SizeOf<PropertyKey>());
        Assert.Equal(24, Marshal.SizeOf<StringPropVariant>());
        Assert.Equal(12, Marshal.SizeOf<NativeMethods.RM_UNIQUE_PROCESS>());
        Assert.Equal(24, Marshal.SizeOf<NativeMethods.FILE_ID_INFO>());
    }

    [Fact]
    public void Shortcut_modifiers_match_RegisterHotKey() =>
        Assert.Equal((1, 2, 4, 8), ((int)HotkeyModifiers.Alt, (int)HotkeyModifiers.Ctrl, (int)HotkeyModifiers.Shift, (int)HotkeyModifiers.Win));
}
