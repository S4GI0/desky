using Desky.Core.FileSystem;
using Desky.Windows.Interop;

namespace Desky.Windows;

public sealed class WindowsDirectoryProbe : FileSystemDirectoryProbe
{
    /// <summary>Asks for "add file" access on the folder handle instead of creating a test file that would be synchronized.</summary>
    protected override bool HasWriteAccess(string path)
    {
        using var handle = NativeMethods.CreateFile(path, NativeMethods.FILE_ADD_FILE, NativeMethods.FILE_SHARE_ALL, IntPtr.Zero,
            NativeMethods.OPEN_EXISTING, NativeMethods.FILE_FLAG_BACKUP_SEMANTICS, IntPtr.Zero);
        return !handle.IsInvalid;
    }

    protected override string? GetRealPath(string path)
    {
        using var handle = NativeMethods.CreateFile(path, NativeMethods.FILE_READ_ATTRIBUTES, NativeMethods.FILE_SHARE_ALL, IntPtr.Zero,
            NativeMethods.OPEN_EXISTING, NativeMethods.FILE_FLAG_BACKUP_SEMANTICS, IntPtr.Zero);
        if (handle.IsInvalid) return null;
        var buffer = new char[1024];
        // Some cloud and network drives can't answer this.
        var length = NativeMethods.GetFinalPathNameByHandle(handle, buffer, buffer.Length, 0);
        return length is > 0 && length < buffer.Length ? new string(buffer, 0, length) : null;
    }

    public static ProtectedLocations ProtectedLocations()
    {
        static List<string> Existing(params Environment.SpecialFolder[] folders) => folders
            .Select(f => Environment.GetFolderPath(f, Environment.SpecialFolderOption.DoNotVerify)).Where(p => p.Length > 0).ToList();
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var exact = Existing(Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyPictures,
            Environment.SpecialFolder.MyMusic, Environment.SpecialFolder.MyVideos, Environment.SpecialFolder.CommonDesktopDirectory);
        exact.Add(Path.Combine(profile, "Downloads"));
        if (Path.GetDirectoryName(profile) is { } users) exact.Add(users);
        var trees = Existing(Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
            Environment.SpecialFolder.CommonApplicationData);
        trees.Add(Path.Combine(profile, "AppData"));
        return new ProtectedLocations(exact, trees);
    }
}
