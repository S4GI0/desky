using System.Text.Json.Serialization;

namespace Desky.Core.Profiles;

/// <summary>A named folder. All profiles are equal, and any of them can be the universal one: <see cref="DeskySettings.UniversalProfileId"/>.</summary>
public sealed record DesktopProfile(Guid Id, string Name, string Path, bool InQuickSwitch = true, Hotkey? Hotkey = null)
{
    /// <summary>Only read from settings of version 0.2 and earlier, which marked the pre-Desky folder this way.</summary>
    [JsonPropertyName("isOriginal")]
    public bool? LegacyIsOriginal { get; init; }
}

public enum QuickSwitchMode
{
    /// <summary>Go through the profiles in list order.</summary>
    Cycle,
    /// <summary>Jump back and forth between the last two profiles used.</summary>
    LastUsed,
    /// <summary>Show a menu at the mouse pointer.</summary>
    Menu,
}

public enum Appearance { System, Light, Dark }

public sealed record DeskySettings
{
    public const int CurrentSchema = 2;
    public int SchemaVersion { get; init; } = CurrentSchema;
    public bool OnboardingCompleted { get; init; }
    public Appearance Appearance { get; init; }
    /// <summary>Keep only short fades, whatever Windows' own animation setting says.</summary>
    public bool ReduceMotion { get; init; }
    /// <summary>The "Desky keeps running" hint was shown.</summary>
    public bool TrayHintShown { get; init; }
    public IReadOnlyList<DesktopProfile> Profiles { get; init; } = [];
    /// <summary>The desktop meant for all devices, if there is one. The others are local. Always written, because a missing value means "saved by an earlier version".</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public Guid? UniversalProfileId { get; init; }
    /// <summary>Second copy of <see cref="PreDeskyRecord.Path"/>, in case that file is lost.</summary>
    public string? PreDeskyPath { get; init; }
    public Guid? PreviousProfileId { get; init; }
    /// <summary>Where "Switch to Local Desktop" goes. Read it through <see cref="ProfileManager.LastLocal"/>, which checks that it still is one.</summary>
    public Guid? LastLocalProfileId { get; init; }
    public QuickSwitchMode QuickSwitchMode { get; init; } = QuickSwitchMode.Cycle;
    public Hotkey? QuickSwitchHotkey { get; init; }
    /// <summary>Last resort when Explorer ignores the change. Off by default: it closes open folder windows.</summary>
    public bool AllowExplorerRestart { get; init; }
    /// <summary>Show Desky in the right-click menu of the desktop. Null until the user decides: on for an installed copy, off for a portable one, which nobody cleans up after.</summary>
    public bool? ContextMenu { get; init; }
    /// <summary>Once a day, ask GitHub for new versions. Off until the user turns it on.</summary>
    public bool CheckForUpdates { get; init; }
    public DateTimeOffset? LastUpdateCheck { get; init; }
    /// <summary>The version the last notification was about, so each one is announced once.</summary>
    public string? LastUpdateOffered { get; init; }
}

/// <summary>
/// The desktop folder Windows used before Desky, an internal safety net for repairs and uninstalling. Not offered to the user. Written once, on first launch, and never changed afterwards.
/// It is independent of the profiles: any of them, or none, may use this folder.
/// </summary>
/// <param name="RawRegistryValue">Unexpanded "User Shell Folders" value, kept for manual recovery.</param>
public sealed record PreDeskyRecord(string Path, string? RawRegistryValue, DateTimeOffset RecordedAt);
