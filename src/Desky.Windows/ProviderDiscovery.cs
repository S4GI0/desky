using Desky.Core.Providers;

namespace Desky.Windows;

/// <summary>Finds folders of installed sync apps by looking at local files only. A provider that isn't found can still be used via Browse.</summary>
public static class ProviderDiscovery
{
    public static IReadOnlyList<SyncFolder> Find()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var found = new List<SyncFolder>();
        void Add(string provider, Func<IEnumerable<string>> find)
        {
            try { found.AddRange(find().Where(Directory.Exists).Select(p => new SyncFolder(provider, p))); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { /* Optional convenience. */ }
        }

        Add("Google Drive", GoogleDrive);
        Add("OneDrive", CompatibilityInspector.OneDriveRoots);
        foreach (var root in new[] { local, roaming })
            if (Path.Combine(root, "Dropbox", "info.json") is var file && File.Exists(file))
                Add("Dropbox", () => ProviderParsers.Dropbox(File.ReadAllText(file)));
        if (Path.Combine(roaming, "Nextcloud", "nextcloud.cfg") is var nextcloud && File.Exists(nextcloud))
            Add("Nextcloud", () => ProviderParsers.Nextcloud(File.ReadLines(nextcloud)));
        if (Path.Combine(local, "Syncthing", "config.xml") is var syncthing && File.Exists(syncthing))
            Add("Syncthing", () => { using var reader = File.OpenText(syncthing); return ProviderParsers.Syncthing(reader); });
        return found.DistinctBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Google Drive for desktop either mounts a drive labeled "Google Drive", whose top level holds a folder with a localized name
    /// ("My Drive", "Drive'ım", …), or mirrors that folder into the user profile.
    /// </summary>
    private static IEnumerable<string> GoogleDrive()
    {
        foreach (var drive in DriveInfo.GetDrives())
        {
            string[] folders;
            try
            {
                if (drive.DriveType == DriveType.Network || !drive.IsReady || !drive.VolumeLabel.StartsWith("Google Drive", StringComparison.OrdinalIgnoreCase)) continue;
                folders = Directory.GetDirectories(drive.RootDirectory.FullName, "*", new EnumerationOptions { AttributesToSkip = FileAttributes.Hidden | FileAttributes.System });
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            // "My Drive" is writable; the other top-level folders (shared drives, computers) are virtual lists.
            var probe = new WindowsDirectoryProbe();
            var usable = folders.Where(f => !Path.GetFileName(f).StartsWith('.')).ToList();
            var pick = usable.FirstOrDefault(f => Path.GetFileName(f) == "My Drive") ?? usable.FirstOrDefault(f => probe.Probe(f).CanWrite);
            if (pick is not null) yield return pick;
        }
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "My Drive");
    }
}
