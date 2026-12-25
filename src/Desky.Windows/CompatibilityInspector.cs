using System.Runtime.InteropServices;
using Desky.Core;
using Desky.Core.FileSystem;
using Desky.Windows.Interop;
using Microsoft.Win32;

namespace Desky.Windows;

/// <summary>Detects configurations that fight with desktop switching. Read-only: Desky explains, the user decides.</summary>
public static class CompatibilityInspector
{
    private const uint DenyPolicyRedirected = 0x100, DenyPolicy = 0x200, DenyPermissions = 0x400;

    public static IReadOnlyList<Issue> Inspect(string preDeskyDesktop)
    {
        var issues = new List<Issue>();
        var capabilities = RedirectionCapabilities();
        if ((capabilities & (DenyPolicyRedirected | DenyPolicy)) != 0)
            issues.Add(Issue.Error("policy.redirection", "Your organization manages the desktop folder on this PC, so Desky can't switch it.", "Ask your administrator."));
        else if ((capabilities & DenyPermissions) != 0)
            issues.Add(Issue.Error("policy.permissions", "Your account isn't allowed to change the desktop folder.", "Ask your administrator."));

        if (OneDriveRoots().Any(root => PathRules.IsInside(preDeskyDesktop, root)))
        {
            issues.Add(OneDriveOptOutBlocked()
                ? Issue.Error("onedrive.policy", "OneDrive backs up your desktop, and your organization doesn't allow that to be turned off.", "Switching desktops would conflict with that policy. Ask your administrator.")
                : Issue.Warning("onedrive.backup", "OneDrive backs up your Windows desktop folder.",
                    "OneDrive may report that backup stopped, or move the desktop back, when you switch. To avoid that, turn off Desktop backup in OneDrive's settings. Desky won't change it for you."));
        }
        return issues;
    }

    private static uint RedirectionCapabilities()
    {
        object? manager = null, desktop = null;
        try
        {
            manager = Com.Create<IKnownFolderManager>("4DF0C730-DF9D-4AE3-9153-AA6B82E9795A");
            var folder = ((IKnownFolderManager)manager).GetFolder(NativeMethods.FolderDesktop);
            desktop = folder;
            return folder.GetRedirectionCapabilities();
        }
        // Unknown is treated as allowed: the switch itself reports a refusal and rolls back.
        catch (Exception e) when (e is COMException or InvalidCastException or NotImplementedException) { return 0; }
        finally { Com.Release(desktop); Com.Release(manager); }
    }

    internal static IReadOnlyList<string> OneDriveRoots()
    {
        var roots = new List<string?> { Environment.GetEnvironmentVariable("OneDrive"), Environment.GetEnvironmentVariable("OneDriveConsumer"), Environment.GetEnvironmentVariable("OneDriveCommercial") };
        using var accounts = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\OneDrive\Accounts");
        foreach (var name in accounts?.GetSubKeyNames() ?? [])
        {
            using var account = accounts!.OpenSubKey(name);
            roots.Add(account?.GetValue("UserFolder") as string);
        }
        return roots.Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => r!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static bool OneDriveOptOutBlocked()
    {
        using var policy = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\OneDrive");
        return policy?.GetValue("KFMBlockOptOut") is 1;
    }
}
