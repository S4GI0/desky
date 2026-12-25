using System.Runtime.InteropServices;
using Desky.Core.Switching;
using Desky.Windows.Interop;
using Microsoft.Win32;

namespace Desky.Windows;

/// <summary>Reads and sets FOLDERID_Desktop with the documented Known Folder API. Setting the path does not move any files.</summary>
public sealed class KnownDesktopFolder : IKnownDesktopFolder
{
    private const string UserShellFolders = @"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders";

    // DONT_VERIFY: the path must be readable even while its drive is disconnected.
    public string GetPath() => Get(NativeMethods.FolderDesktop, NativeMethods.KF_FLAG_DONT_VERIFY)
        ?? throw new InvalidOperationException("Windows did not report a desktop folder.");

    public string GetDefaultPath() => Get(NativeMethods.FolderDesktop, NativeMethods.KF_FLAG_DEFAULT_PATH | NativeMethods.KF_FLAG_DONT_VERIFY)
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Desktop");

    public string? GetPublicDesktopPath() => Get(NativeMethods.FolderPublicDesktop, NativeMethods.KF_FLAG_DONT_VERIFY);

    public string? GetRawRegistryValue()
    {
        using var key = Registry.CurrentUser.OpenSubKey(UserShellFolders);
        return key?.GetValue("Desktop", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
    }

    public void SetPath(string path) =>
        Marshal.ThrowExceptionForHR(NativeMethods.SHSetKnownFolderPath(NativeMethods.FolderDesktop, NativeMethods.KF_FLAG_DEFAULT, IntPtr.Zero, path));

    private static string? Get(Guid id, uint flags)
    {
        var hr = NativeMethods.SHGetKnownFolderPath(id, flags, IntPtr.Zero, out var pointer);
        try { return hr < 0 ? null : Marshal.PtrToStringUni(pointer); }
        finally { Marshal.FreeCoTaskMem(pointer); }
    }
}
