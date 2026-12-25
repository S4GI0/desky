using Desky.Core.Layout;

namespace Desky.Core.Switching;

/// <summary>The Windows "Desktop" known folder of the current user.</summary>
public interface IKnownDesktopFolder
{
    string GetPath();
    /// <summary>Unexpanded registry value, for the recovery record only.</summary>
    string? GetRawRegistryValue();
    /// <summary>Points Windows at another folder. Must not move, copy or delete files.</summary>
    void SetPath(string path);
    /// <summary>Where Windows puts the desktop on a fresh account.</summary>
    string GetDefaultPath();
    string? GetPublicDesktopPath();
}

/// <summary>The live desktop view owned by Explorer.</summary>
public interface IDesktopView
{
    /// <param name="root">Directory the desktop is expected to show; used to look up file ids.</param>
    /// <param name="withFileIds">File ids need one handle per item, so callers that only compare names or positions skip them.</param>
    Task<DesktopSnapshot> CaptureAsync(string root, bool withFileIds = true);
    Task ApplyAsync(IReadOnlyList<IconMove> moves);
    Task SetSnapToGridAsync(bool enabled);
    /// <summary>Size, sorting, auto arrange and align to grid, in an order in which none undoes another. Leaves IconsHidden alone. Explorer may move icons, so positions come afterwards.</summary>
    Task ApplyViewAsync(DesktopViewState wanted);
    /// <summary>Changes the user's own "Show desktop icons" option. Icons taken out of sight by <see cref="HideIconsAsync"/> stay out of sight.</summary>
    Task SetIconsHiddenOptionAsync(bool hidden);
    /// <summary>Asks Explorer to re-read the desktop, without restarting it.</summary>
    Task RefreshAsync();
    Task RestartShellAsync();
    /// <summary>
    /// Takes the icons out of sight, and nothing else: not the wallpaper, the taskbar or the user's "Show desktop icons" option.
    /// They stay out of sight, also when Explorer reloads the desktop, until <see cref="ShowIconsAsync"/>.
    /// </summary>
    /// <returns>False if there was nothing to hide.</returns>
    Task<bool> HideIconsAsync();
    /// <summary>Brings the icons back, unless the user has turned them off. Harmless if they are visible.</summary>
    Task ShowIconsAsync();
}

/// <summary>Explorer isn't running, isn't responding, or refused a request.</summary>
public sealed class ShellUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Receives event codes only. Implementations must not be handed paths or file names.</summary>
public interface IEventLog
{
    void Write(string code, string? detail = null, Exception? exception = null);
}

public sealed class NullEventLog : IEventLog
{
    public static readonly NullEventLog Instance = new();
    public void Write(string code, string? detail = null, Exception? exception = null) { }
}
