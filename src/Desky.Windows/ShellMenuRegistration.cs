using Desky.Core.Diagnostics;
using Desky.Core.Profiles;
using Desky.Core.Switching;
using Microsoft.Win32;

namespace Desky.Windows;

/// <summary>
/// Desky in the classic right-click menu of the desktop background and of the desktop's folder in File Explorer. These are plain
/// registry entries of the current user (static verbs): Explorer reads them when a menu opens and starts Desky.exe. No code of
/// Desky runs inside Explorer, and nothing needs administrator rights. The entries are rewritten whenever the desktops change.
/// </summary>
/// <param name="name">First part of the key names. Tests use another one.</param>
public sealed class ShellMenuRegistration(string executable, IEventLog log, string name = "Desky") : IDisposable
{
    // "Directory" with a condition covers the entry in the navigation pane and the folder itself.
    private const string Background = @"Software\Classes\DesktopBackground\Shell", Folder = @"Software\Classes\Directory\shell";
    private readonly Lock _gate = new();
    private Task _work = Task.CompletedTask;
    private string? _written;

    // Explorer sorts by key name, so the menu comes right above the action.
    private string ChooseKey => $"{name}.1.Choose";
    private string SwitchKey => $"{name}.2.Switch";
    private string Icon => $"{executable},0";
    private string CheckIcon => Path.Combine(Path.GetDirectoryName(executable)!, "check.ico");

    /// <param name="menu">Null or empty removes the entries.</param>
    public void Update(ShellMenu? menu)
    {
        lock (_gate) _work = _work.ContinueWith(_ => Write(menu), TaskScheduler.Default);
    }

    private void Write(ShellMenu? menu)
    {
        var wanted = menu is null or { IsEmpty: true } ? "" : string.Join('\n', [menu.DesktopPath, .. menu.Choose.Append(menu.Switch!).Select(i => $"{i.Label}|{i.Command}|{i.IsActive}")]);
        if (wanted == _written) return;
        try
        {
            if (wanted.Length == 0) Remove();
            else
            {
                Write(Background, menu!, null);
                // A path can't contain quotation marks in Windows. If one did, it could change the condition.
                if (!menu!.DesktopPath.Contains('"')) Write(Folder, menu, $"System.ItemPathDisplay:=\"{menu.DesktopPath}\"");
            }
            _written = wanted;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            log.Write("context-menu.failed", exception: e);
        }
    }

    private void Write(string root, ShellMenu menu, string? condition)
    {
        using var shell = Registry.CurrentUser.CreateSubKey(root);
        if (menu.Choose.Count == 0) shell.DeleteSubKeyTree(ChooseKey, throwOnMissingSubKey: false);
        else
        {
            using var choose = Verb(shell, ChooseKey, ShellMenu.ChooseLabel, Icon, condition);
            // Tried on Windows Server 2022 and 2025: this form of a submenu works, a subkey named ExtendedSubCommandsKey stays empty.
            choose.SetValue("SubCommands", "");
            using var items = choose.CreateSubKey("shell");
            for (var i = 0; i < menu.Choose.Count; i++)
            {
                var item = menu.Choose[i];
                using var verb = Verb(items, $"{i:D3}", item.Label, item.IsActive ? CheckIcon : null, null);
                Command(verb, item);
            }
            foreach (var old in items.GetSubKeyNames().Where(k => !int.TryParse(k, out var n) || n >= menu.Choose.Count)) items.DeleteSubKeyTree(old);
        }
        using var quick = Verb(shell, SwitchKey, menu.Switch!.Label, Icon, condition);
        Command(quick, menu.Switch);
    }

    private static RegistryKey Verb(RegistryKey parent, string key, string label, string? icon, string? condition)
    {
        var verb = parent.CreateSubKey(key);
        verb.SetValue("MUIVerb", label);
        // No MultiSelectModel: with "Single", Explorer drops the entry from the desktop background, where nothing is selected.
        if (icon is null) verb.DeleteValue("Icon", throwOnMissingValue: false); else verb.SetValue("Icon", icon);
        if (condition is not null) verb.SetValue("AppliesTo", condition);
        return verb;
    }

    /// <summary>Only the program and fixed words or an id: nothing the user typed, and no placeholder that Explorer would fill in.</summary>
    private void Command(RegistryKey verb, ShellMenuItem item)
    {
        using var command = verb.CreateSubKey("command");
        command.SetValue(null, $"\"{executable}\" {item.Command.ToArguments()}");
    }

    private void Remove()
    {
        foreach (var root in new[] { Background, Folder })
        {
            using var shell = Registry.CurrentUser.OpenSubKey(root, writable: true);
            shell?.DeleteSubKeyTree(ChooseKey, throwOnMissingSubKey: false);
            shell?.DeleteSubKeyTree(SwitchKey, throwOnMissingSubKey: false);
        }
    }

    /// <summary>Waits a moment for a change that is still being written.</summary>
    public void Dispose() => _work.Wait(TimeSpan.FromSeconds(2));
}
