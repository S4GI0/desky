using Desky.Core.FileSystem;
using Microsoft.Win32;

namespace Desky.Windows;

/// <summary>Tells an installed Desky from a portable one. Only the installer can replace the program files safely.</summary>
public static class InstalledCopy
{
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{7C0B6F0C-0E0B-4C5B-9D52-2C1E6B1B6F3A}_is1";

    public static bool IsInstalled(string executable)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(UninstallKey);
            return key?.GetValue("InstallLocation") is string { Length: > 0 } folder && PathRules.AreSame(folder, Path.GetDirectoryName(executable)!);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException) { return false; }
    }
}
