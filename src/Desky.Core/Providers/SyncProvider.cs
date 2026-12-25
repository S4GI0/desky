namespace Desky.Core.Providers;

/// <summary>What Desky tells users about a sync app. Desky never talks to these apps; it only suggests a folder inside theirs.</summary>
/// <param name="Setup">How to get a folder when Desky didn't find one.</param>
/// <param name="Existing">How to sync a folder that is outside the app's own. The user does this in the app; Desky changes nothing there.</param>
/// <param name="Offline">How to keep desktop files usable without a connection.</param>
public sealed record SyncProvider(string Name, string Setup, string Existing, string Offline)
{
    public static readonly IReadOnlyList<SyncProvider> Known =
    [
        new("Google Drive",
            "Install Google Drive for desktop and sign in. It adds a “Google Drive” drive in File Explorer. Then look again.",
            "In Google Drive's preferences, select your computer and add this folder. Google lists it under Computers, not in My Drive.",
            "To open files without internet, right-click the folder in File Explorer and make it available offline."),
        new("OneDrive",
            "Sign in to OneDrive. It comes with Windows: search for it in the Start menu. Then look again.",
            "In OneDrive's settings, open Sync and backup > Manage backup and turn on Desktop. This works only for the Windows desktop folder, and OneDrive may move it into its own folder.",
            "To open files without internet, right-click the folder in File Explorer and choose to always keep it on this device."),
        new("Dropbox",
            "Install the Dropbox desktop app and sign in. Then look again.",
            "Dropbox syncs its own folder. Choose a folder inside Dropbox instead, and copy over the files you want there.",
            "To open files without internet, right-click the folder in File Explorer and make it available offline."),
        new("Nextcloud",
            "Install the Nextcloud desktop client and connect it to your server, at home or hosted. Then look again. For ownCloud and other self-hosted apps, choose the folder they sync.",
            "In the Nextcloud client's account settings, choose Add Folder Sync Connection and select this folder.",
            "To open files without internet, right-click the folder in File Explorer and make it always available locally."),
        new("Syncthing",
            "Set up a shared folder in Syncthing on this PC. Then look again, or choose the folder yourself.",
            "In Syncthing, choose Add Folder, enter this path, and share it with your other devices.",
            "Syncthing keeps full copies, so your files also open without internet."),
    ];

    public static string FolderFor(string root, string desktopName)
    {
        var invalid = "<>:\"/\\|?*".ToCharArray();
        var clean = new string(desktopName.Where(c => !invalid.Contains(c) && !char.IsControl(c)).ToArray()).Trim().TrimEnd('.', ' ');
        // CON, NUL, COM1… are device names, also with an extension.
        var stem = clean.Split('.')[0].TrimEnd().ToUpperInvariant();
        var reserved = stem is "CON" or "PRN" or "AUX" or "NUL" || stem.Length == 4 && stem[..3] is "COM" or "LPT" && char.IsAsciiDigit(stem[3]);
        return Path.Combine(root, clean.Length == 0 || reserved ? "Desktop" : clean);
    }
}
