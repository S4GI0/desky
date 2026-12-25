using System.Runtime.InteropServices;
using System.Text;
using Desky.Core.Ipc;
using Desky.Core.Profiles;
using Desky.Core.Switching;
using Microsoft.Win32;

namespace Desky.Windows.Tests;

/// <summary>Writes keys with a name of its own for the current user and removes them again.</summary>
public sealed class ShellMenuRegistrationTests : IDisposable
{
    private const string Name = "DeskyTest", Exe = @"C:\Program Files\Desky, test\Desky.exe";
    private const string Background = @"Software\Classes\DesktopBackground\Shell", Folder = @"Software\Classes\Directory\shell";
    private readonly string _temp = Directory.CreateTempSubdirectory("desky-menu-").FullName;
    private readonly DesktopProfile _universal = P("Everywhere"), _work = P("Work & Play"), _games = P("Games");

    private static DesktopProfile P(string name) => new(Guid.NewGuid(), name, @"C:\x\" + name);
    private DeskySettings Settings(params DesktopProfile[] all) => new() { Profiles = all, UniversalProfileId = _universal.Id };
    private void Write(ShellMenu? menu) { using var r = new ShellMenuRegistration(Exe, NullEventLog.Instance, Name); r.Update(menu); }

    public void Dispose()
    {
        // The object doesn't know what an earlier one wrote, so it has to look, as after a restart.
        Write(null);
        Directory.Delete(_temp);
    }

    private static string? Value(string key, string? value = null) { using var k = Registry.CurrentUser.OpenSubKey(key); return k?.GetValue(value) as string; }

    [Fact]
    public void Entries_follow_the_desktops_and_are_removed_completely()
    {
        Write(ShellMenu.For(Settings(_universal, _work, _games), _work.Id, _temp));
        foreach (var root in new[] { Background, Folder })
        {
            var choose = $@"{root}\{Name}.1.Choose";
            Assert.Equal("Choose Desktop", Value(choose, "MUIVerb"));
            Assert.Equal(Exe + ",0", Value(choose, "Icon"));
            Assert.Equal("", Value(choose, "SubCommands"));
            Assert.Null(Value(choose, "MultiSelectModel")); // Explorer would hide the entry on the desktop background.
            Assert.Equal("Everywhere", Value($@"{choose}\shell\000", "MUIVerb"));
            Assert.Null(Value($@"{choose}\shell\000", "Icon"));
            Assert.Equal("Work && Play", Value($@"{choose}\shell\001", "MUIVerb"));
            Assert.EndsWith("check.ico", Value($@"{choose}\shell\001", "Icon"));
            Assert.Equal($"\"{Exe}\" --switch {_work.Id}", Value($@"{choose}\shell\001\command"));
            Assert.Equal("Switch to Universal Desktop", Value($@"{root}\{Name}.2.Switch", "MUIVerb"));
            Assert.Equal($"\"{Exe}\" --switch-universal", Value($@"{root}\{Name}.2.Switch\command"));
            // Only for the folder of the desktop, not for every folder.
            Assert.Equal(root == Folder ? $"System.ItemPathDisplay:=\"{_temp}\"" : null, Value($@"{root}\{Name}.2.Switch", "AppliesTo"));
        }
        Write(ShellMenu.For(Settings(_universal, _work, _games), _universal.Id, _temp));
        Assert.EndsWith("check.ico", Value($@"{Background}\{Name}.1.Choose\shell\000", "Icon"));
        Assert.Null(Value($@"{Background}\{Name}.1.Choose\shell\001", "Icon"));
        Assert.Equal("Switch to Local Desktop", Value($@"{Background}\{Name}.2.Switch", "MUIVerb"));

        // Two local desktops become one: the submenu goes.
        Write(ShellMenu.For(Settings(_universal, _work), _universal.Id, _temp));
        Assert.Null(Value($@"{Background}\{Name}.1.Choose", "MUIVerb"));
        Assert.NotNull(Value($@"{Background}\{Name}.2.Switch", "MUIVerb"));

        Write(null);
        foreach (var root in new[] { Background, Folder })
        {
            using var key = Registry.CurrentUser.OpenSubKey(root);
            Assert.DoesNotContain(key?.GetSubKeyNames() ?? [], n => n.StartsWith(Name, StringComparison.Ordinal));
        }
    }

    /// <summary>Asks the Windows Shell itself for the menu of a folder, as File Explorer does.</summary>
    [Fact]
    public void The_shell_builds_the_menu_for_the_desktop_folder_only()
    {
        Write(ShellMenu.For(Settings(_universal, _work, _games), _work.Id, _temp));
        var other = Directory.CreateTempSubdirectory("desky-other-").FullName;
        try
        {
            var menu = ShellMenuReader.Read(_temp);
            var at = menu.FindIndex(i => i.Text == "Choose Desktop");
            Assert.True(at >= 0, "Menu: " + string.Join(" | ", menu.Select(i => i.Text)));
            Assert.Equal(["Everywhere", "Work && Play", "Games"], menu[at].Children);
            Assert.Equal("Switch to Universal Desktop", menu[at + 1].Text);
            Assert.DoesNotContain(ShellMenuReader.Read(other), i => i.Text is "Choose Desktop" or "Switch to Universal Desktop");
        }
        finally { Directory.Delete(other); }
    }
}

/// <summary>Reads the classic menu of a file system item with the documented IContextMenu interfaces. Runs nothing in it.</summary>
internal static class ShellMenuReader
{
    public static List<(string Text, List<string> Children)> Read(string path)
    {
        List<(string, List<string>)>? result = null;
        Exception? error = null;
        var thread = new Thread(() => { try { result = ReadCore(path); } catch (Exception e) { error = e; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return result ?? throw new InvalidOperationException("The menu couldn't be read.", error);
    }

    private static List<(string, List<string>)> ReadCore(string path)
    {
        Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName(path, IntPtr.Zero, typeof(IShellItem).GUID, out var item));
        Marshal.ThrowExceptionForHR(item.BindToHandler(IntPtr.Zero, new Guid("3981e225-f559-11d3-8e3a-00c04f6837d5"), typeof(IContextMenu).GUID, out var handler));
        var context = (IContextMenu)handler;
        var menu = CreatePopupMenu();
        try
        {
            Marshal.ThrowExceptionForHR(Math.Min(0, context.QueryContextMenu(menu, 0, 1, 0x7FFF, 0)));
            return Items(menu).Select(i =>
            {
                if (i.Sub == IntPtr.Zero) return (i.Text, new List<string>());
                // Submenus are filled when they open.
                if (context is IContextMenu2 second) second.HandleMenuMsg(0x0117 /* WM_INITMENUPOPUP */, i.Sub, i.Index);
                return (i.Text, Items(i.Sub).Select(s => s.Text).ToList());
            }).ToList();
        }
        finally { DestroyMenu(menu); }
    }

    private static IEnumerable<(string Text, IntPtr Sub, int Index)> Items(IntPtr menu)
    {
        for (var i = 0; i < GetMenuItemCount(menu); i++)
        {
            var text = new StringBuilder(300);
            GetMenuString(menu, i, text, text.Capacity, 0x400 /* MF_BYPOSITION */);
            yield return (text.ToString(), GetSubMenu(menu, i), i);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHCreateItemFromParsingName(string path, IntPtr context, in Guid id, out IShellItem item);
    [DllImport("user32.dll")] private static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll")] private static extern bool DestroyMenu(IntPtr menu);
    [DllImport("user32.dll")] private static extern int GetMenuItemCount(IntPtr menu);
    [DllImport("user32.dll")] private static extern IntPtr GetSubMenu(IntPtr menu, int position);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetMenuStringW")] private static extern int GetMenuString(IntPtr menu, int item, StringBuilder text, int length, uint flags);

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem { [PreserveSig] int BindToHandler(IntPtr context, in Guid handler, in Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object result); }

    [ComImport, Guid("000214e4-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu
    {
        [PreserveSig] int QueryContextMenu(IntPtr menu, uint index, uint first, uint last, uint flags);
        void InvokeCommand(IntPtr info);
        void GetCommandString(nuint command, uint type, IntPtr reserved, IntPtr name, uint length);
    }

    [ComImport, Guid("000214f4-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu2
    {
        [PreserveSig] int QueryContextMenu(IntPtr menu, uint index, uint first, uint last, uint flags);
        void InvokeCommand(IntPtr info);
        void GetCommandString(nuint command, uint type, IntPtr reserved, IntPtr name, uint length);
        [PreserveSig] int HandleMenuMsg(uint message, IntPtr wParam, IntPtr lParam);
    }
}
