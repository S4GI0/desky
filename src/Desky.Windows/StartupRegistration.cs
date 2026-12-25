using Desky.Core.Ipc;
using Microsoft.Win32;

namespace Desky.Windows;

/// <summary>Per-user "Run" entry. The registry is the source of truth, so Desky and the installer can't disagree.</summary>
public sealed class StartupRegistration(string executable)
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Desky";

    private string Command => $"\"{executable}\" {new AppCommand(AppAction.Background).ToArguments()}";

    public bool IsEnabled
    {
        get { using var key = Registry.CurrentUser.OpenSubKey(RunKey); return key?.GetValue(ValueName) is string; }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) key.SetValue(ValueName, Command);
            else key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }

    /// <summary>Follows a portable copy that was moved to another folder.</summary>
    public void RefreshPath()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        if (key?.GetValue(ValueName) is string current && current != Command) key.SetValue(ValueName, Command);
    }
}
