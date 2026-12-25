using System.Runtime.InteropServices;
using Desky.Core.Ipc;
using Desky.Core.Profiles;
using Desky.Windows.Interop;

namespace Desky.Windows;

/// <summary>
/// Taskbar identities. Desky and its quick-switch launcher are the same executable; separate AppUserModelIDs make the taskbar treat
/// the launcher as its own button, so it can be pinned and clicked without opening the main window.
/// </summary>
public static class ShellLinks
{
    public const string AppId = "Desky.App";
    public const string QuickSwitchAppId = "Desky.QuickSwitch";
    public const string QuickSwitchName = "Desky Quick Switch";

    public static void SetProcessIdentity() => _ = NativeMethods.SetCurrentProcessExplicitAppUserModelID(AppId);

    /// <summary>Creates the pinnable launcher in the user's Start menu and returns its path.</summary>
    public static string CreateQuickSwitchShortcut(string executable)
    {
        var folder = Environment.GetFolderPath(Environment.SpecialFolder.Programs, Environment.SpecialFolderOption.Create);
        var path = Path.Combine(folder, QuickSwitchName + ".lnk");
        var link = CreateLink(executable, new AppCommand(AppAction.QuickSwitch), "Switch to the next desktop", PropertyKey.AppUserModelId, QuickSwitchAppId);
        try { ((IPersistFile)link).Save(path, true); }
        finally { Com.Release(link); }
        return path;
    }

    /// <summary>Right-click menus of both taskbar buttons: one entry per desktop.</summary>
    public static void UpdateJumpLists(string executable, IReadOnlyList<DesktopProfile> profiles)
    {
        foreach (var appId in new[] { AppId, QuickSwitchAppId })
        {
            var list = Com.Create<ICustomDestinationList>("77F10CF0-3DB5-4966-B520-B7C54FD35ED6");
            var tasks = Com.Create<IObjectCollection>("2D3468C1-36A7-43B6-AC24-D3F02FD9607A");
            try
            {
                list.SetAppID(appId);
                Com.Release(list.BeginList(out _, typeof(IObjectArray).GUID));
                foreach (var profile in profiles.Take(9))
                    Add(tasks, executable, new AppCommand(AppAction.Switch, profile.Id), "Switch to " + profile.Name);
                Add(tasks, executable, new AppCommand(AppAction.Show), "Open Desky");
                list.AddUserTasks((IObjectArray)tasks);
                list.CommitList();
            }
            finally { Com.Release(tasks); Com.Release(list); }
        }
    }

    private static void Add(IObjectCollection tasks, string executable, AppCommand command, string title)
    {
        var link = CreateLink(executable, command, title, PropertyKey.Title, title);
        try { tasks.AddObject(link); } finally { Com.Release(link); }
    }

    private static object CreateLink(string executable, AppCommand command, string description, PropertyKey key, string value)
    {
        var link = Com.Create<IShellLink>("00021401-0000-0000-C000-000000000046");
        link.SetPath(executable);
        link.SetArguments(command.ToArguments());
        link.SetDescription(description);
        link.SetIconLocation(executable, 0);
        var store = (IPropertyStore)link;
        var text = Marshal.StringToCoTaskMemUni(value);
        try
        {
            store.SetValue(key, new StringPropVariant { Type = 31 /* VT_LPWSTR */, Value = text });
            store.Commit();
        }
        finally { Marshal.FreeCoTaskMem(text); }
        return link;
    }
}
