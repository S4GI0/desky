namespace Desky.Core.Storage;

/// <summary>Everything Desky writes lives below one per-user, non-roaming directory.</summary>
public sealed record AppPaths(string Root)
{
    public string Settings => Path.Combine(Root, "settings.json");
    /// <summary>The name predates version 0.3 and stays, so existing records are found.</summary>
    public string PreDesky => Path.Combine(Root, "original-desktop.json");
    public string Journal => Path.Combine(Root, "switch-journal.json");
    public string Lock => Path.Combine(Root, "switch.lock");
    public string SnapMarker => Path.Combine(Root, "snap-to-grid.pending");
    /// <summary>Exists while Desky keeps the desktop icons out of sight.</summary>
    public string IconsMarker => Path.Combine(Root, "icons-hidden.pending");
    public string Layouts => Path.Combine(Root, "layouts");
    /// <summary>Downloaded installers, until they have run.</summary>
    public string Updates => Path.Combine(Root, "updates");
    public string Logs => Path.Combine(Root, "logs");

    public static AppPaths Default() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), "Desky"));
}
