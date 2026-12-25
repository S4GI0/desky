namespace Desky.Core.FileSystem;

public enum DirectoryAvailability { Available, Missing, NotADirectory, AccessDenied, DriveUnavailable, TimedOut, Error }

public enum StorageKind { Fixed, Removable, Network, Unknown }

/// <param name="IsHidden">Hidden or system: Explorer may legitimately not show it.</param>
/// <param name="IsPlaceholder">Content is not on this device (cloud placeholder / offline file).</param>
public sealed record DirectoryEntryInfo(string Name, bool IsHidden, bool IsPlaceholder);

/// <param name="RealPath">The folder that a link or junction leads to, or the same path.</param>
public sealed record DirectoryProbeResult(
    DirectoryAvailability Availability,
    IReadOnlyList<DirectoryEntryInfo> Entries,
    bool CanWrite = true,
    StorageKind Storage = StorageKind.Unknown,
    string? RealPath = null)
{
    public bool IsAvailable => Availability == DirectoryAvailability.Available;
    public static DirectoryProbeResult Unavailable(DirectoryAvailability reason) => new(reason, [], false);
}

/// <summary>Looks at a directory without opening, hydrating or modifying anything in it.</summary>
public interface IDirectoryProbe
{
    DirectoryProbeResult Probe(string path);
    /// <summary>Only asks whether the folder is there, without listing it.</summary>
    bool Exists(string path) => Probe(path).IsAvailable;
}

public class FileSystemDirectoryProbe : IDirectoryProbe
{
    // Win32 cloud file attributes that System.IO.FileAttributes does not name.
    private const FileAttributes RecallOnOpen = (FileAttributes)0x00040000;
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x00400000;

    public bool Exists(string path) => Directory.Exists(path);

    public DirectoryProbeResult Probe(string path)
    {
        try
        {
            if (File.Exists(path)) return DirectoryProbeResult.Unavailable(DirectoryAvailability.NotADirectory);
            var directory = new DirectoryInfo(path);
            if (!directory.Exists)
            {
                var root = directory.Root;
                return DirectoryProbeResult.Unavailable(
                    root.Exists ? DirectoryAvailability.Missing : DirectoryAvailability.DriveUnavailable);
            }

            // Attributes come from the directory listing itself, so cloud files are not downloaded.
            var options = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false, RecurseSubdirectories = false };
            var entries = directory.EnumerateFileSystemInfos("*", options)
                .Select(e => new DirectoryEntryInfo(
                    e.Name,
                    (e.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0,
                    (e.Attributes & (FileAttributes.Offline | RecallOnOpen | RecallOnDataAccess)) != 0))
                .ToList();
            return new DirectoryProbeResult(DirectoryAvailability.Available, entries, HasWriteAccess(path), GetStorageKind(path), GetRealPath(path));
        }
        catch (UnauthorizedAccessException) { return DirectoryProbeResult.Unavailable(DirectoryAvailability.AccessDenied); }
        catch (DirectoryNotFoundException) { return DirectoryProbeResult.Unavailable(DirectoryAvailability.Missing); }
        catch (Exception e) when (e is IOException or System.Security.SecurityException or ArgumentException or NotSupportedException)
        {
            return DirectoryProbeResult.Unavailable(DirectoryAvailability.Error);
        }
    }

    /// <summary>Must not create files: the folder may be synchronized to other computers.</summary>
    protected virtual bool HasWriteAccess(string path) => true;

    /// <summary>Where the folder really is if a link or junction leads to it. Null if that can't be found out.</summary>
    protected virtual string? GetRealPath(string path) => Directory.ResolveLinkTarget(path, returnFinalTarget: true)?.FullName ?? path;

    protected virtual StorageKind GetStorageKind(string path)
    {
        if (path.StartsWith(@"\\", StringComparison.Ordinal)) return StorageKind.Network;
        try
        {
            return new DriveInfo(Path.GetPathRoot(path)!).DriveType switch
            {
                DriveType.Fixed => StorageKind.Fixed,
                DriveType.Removable => StorageKind.Removable,
                DriveType.Network => StorageKind.Network,
                _ => StorageKind.Unknown,
            };
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return StorageKind.Unknown; }
    }
}
