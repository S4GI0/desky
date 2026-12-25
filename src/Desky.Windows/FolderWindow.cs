using System.ComponentModel;
using System.Diagnostics;

namespace Desky.Windows;

public static class FolderWindow
{
    /// <summary>
    /// Shows a folder in Explorer. The "explore" verb exists only for folders, so a file or program that has taken the folder's place
    /// can't be started this way.
    /// </summary>
    public static bool Open(string path)
    {
        if (!Path.IsPathFullyQualified(path) || !Directory.Exists(path)) return false;
        try { using var _ = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, Verb = "explore" }); return true; }
        catch (Win32Exception) { return false; }
    }
}
