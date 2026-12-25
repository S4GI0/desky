using System.Security.Cryptography;
using System.Text;
using Desky.Core.FileSystem;
using Desky.Core.Layout;
using Desky.Core.Profiles;
using Desky.Core.Switching;

namespace Desky.Core;

public sealed record StartupReport(bool SettingsDamaged, RecoveryResult Recovery);

/// <summary>The application's façade: settings + profiles + switching. Contains no UI and no Windows calls.</summary>
public sealed class DesktopService(
    SettingsStore store, IKnownDesktopFolder folder, SwitchEngine engine, DirectoryValidator validator, LayoutStore layouts, TimeProvider clock)
{
    public const string UniversalName = "Universal Desktop", LocalName = "Local Desktop";

    public DeskySettings Settings { get; private set; } = new();
    /// <summary>The folder Windows used before Desky. An internal safety net that says nothing about any profile.</summary>
    public PreDeskyRecord PreDesky { get; private set; } = new("", null, default);

    /// <summary>Raised after settings or the active desktop changed. May arrive on any thread.</summary>
    public event Action? Changed;

    /// <summary>Always derived from what Windows really uses, never from what Desky believes it did last.</summary>
    public DesktopProfile? Active => Settings.Profiles.FirstOrDefault(p => PathRules.AreSame(p.Path, folder.GetPath()));

    /// <summary>The desktop meant for all devices, or null if every desktop is local.</summary>
    public DesktopProfile? Universal => Settings.Profiles.FirstOrDefault(p => p.Id == Settings.UniversalProfileId);

    public string CurrentPath => folder.GetPath();

    public async Task<StartupReport> StartAsync()
    {
        Settings = store.Load(out var damaged, out var outdated);
        // If only the record was lost, the settings still know the answer. The current folder may be any desktop by now.
        PreDesky = store.GetOrRecordPreDesky(() => Settings.PreDeskyPath is { Length: > 0 } known
            ? new PreDeskyRecord(known, null, clock.GetUtcNow())
            : new PreDeskyRecord(folder.GetPath(), folder.GetRawRegistryValue(), clock.GetUtcNow()));
        // Neither folder nor profile is chosen here: assigning folders is up to the user, during setup.
        if (outdated || Settings.PreDeskyPath != PreDesky.Path)
        {
            Settings = Settings with { PreDeskyPath = PreDesky.Path };
            store.Save(Settings);
        }
        var recovery = await engine.RecoverAsync(FallbackAsync, Options).ConfigureAwait(false);
        Changed?.Invoke();
        return new StartupReport(damaged, recovery);
    }

    public async Task<SwitchResult> SwitchToAsync(Guid profileId, bool allowUnsavedLayout = false, IProgress<SwitchPhase>? progress = null)
    {
        if (Settings.Profiles.FirstOrDefault(p => p.Id == profileId) is not { } target)
            return new(SwitchStatus.Rejected, [Issue.Error("profile.unknown", "This desktop no longer exists.")]);
        // Repair whatever an earlier, interrupted switch left behind instead of asking the user to restart.
        var recovery = await engine.RecoverAsync(FallbackAsync, Options).ConfigureAwait(false);
        if (recovery.Status == RecoveryStatus.Failed) return new(SwitchStatus.RollbackFailed, recovery.Issues);
        return await SwitchAsync(LocationOf(target), Options with { AllowUnsavedLayout = allowUnsavedLayout }, progress).ConfigureAwait(false);
    }

    /// <summary>
    /// Called by the uninstaller. The desktop in use stays as it is if its folder can be opened. Only otherwise does Windows get
    /// a folder that works, because without Desky nobody would switch away from a dead one. Never touches files.
    /// </summary>
    public async Task<SwitchResult> PrepareUninstallAsync(IProgress<SwitchPhase>? progress = null)
    {
        try
        {
            var options = Options with { Force = true, AllowUnsavedLayout = true };
            await engine.RecoverAsync(FallbackAsync, options).ConfigureAwait(false);
            if ((await validator.ProbeAsync(folder.GetPath()).ConfigureAwait(false)).IsAvailable) return new(SwitchStatus.AlreadyActive, []);
            return await SwitchAsync(await FallbackAsync().ConfigureAwait(false), options, progress).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new(SwitchStatus.Rejected, [Issue.Error("uninstall.no-folder", "No usable desktop folder was found.")]);
        }
    }

    /// <summary>
    /// A folder that works, for when the desktop in use is gone: the one from before Desky, or else Windows' default location.
    /// </summary>
    private async Task<DesktopLocation> FallbackAsync()
    {
        if ((await validator.ProbeAsync(PreDesky.Path).ConfigureAwait(false)).IsAvailable) return LocationOf(PreDesky.Path);
        var path = folder.GetDefaultPath();
        // Creating an empty folder can't lose data, and without one Windows would have no desktop at all.
        Directory.CreateDirectory(path);
        return LocationOf(path);
    }

    /// <summary>
    /// Checks a folder that the user wants to assign, without creating anything. A folder that doesn't exist yet is fine
    /// as long as the place for it does.
    /// </summary>
    public async Task<Issue?> CheckFolderAsync(string? path, IEnumerable<(string Name, string Path)>? others = null)
    {
        var error = (await validator.ValidateAsync(path).ConfigureAwait(false)).FirstError;
        if (error?.Code == "path.missing" && Path.GetDirectoryName(PathRules.Normalize(path!)) is { } parent && await validator.ExistsAsync(parent).ConfigureAwait(false)) error = null;
        return error ?? ProfileManager.FindConflict(path!, others ?? Settings.Profiles.Select(p => (p.Name, p.Path)));
    }

    /// <summary>
    /// Finishes the first setup: a universal desktop, any number of local ones, or both. Creates missing folders, but doesn't
    /// switch, move files or touch any sync app. Either everything is saved or nothing is.
    /// </summary>
    public async Task<Issue?> SetUpAsync(string? universal, IReadOnlyList<string> locals, Func<DeskySettings, DeskySettings>? options = null)
    {
        var wanted = locals.Select((path, i) => (Name: i == 0 ? LocalName : $"{LocalName} {i + 1}", Path: path)).ToList();
        if (universal is not null) wanted.Insert(0, (UniversalName, universal));
        for (var i = 0; i < wanted.Count; i++)
            if (await CheckFolderAsync(wanted[i].Path, wanted.Take(i)).ConfigureAwait(false) is { } invalid) return invalid;
        var created = new List<string>();
        var done = false;
        try
        {
            foreach (var path in wanted.Select(w => w.Path).Where(p => !Directory.Exists(p)))
            {
                Directory.CreateDirectory(path);
                created.Add(path);
            }
            var settings = Settings with { Profiles = [], UniversalProfileId = null };
            foreach (var (name, path) in wanted)
            {
                (settings, _, var error) = ProfileManager.Add(settings, name, path);
                if (error is not null) return error;
            }
            if (universal is not null) settings = settings with { UniversalProfileId = settings.Profiles[0].Id };
            Commit((options?.Invoke(settings) ?? settings) with { OnboardingCompleted = true });
            done = true;
            return null;
        }
        finally
        {
            // Without "recursive", Directory.Delete refuses to delete anything that has contents.
            if (!done) foreach (var path in created) try { Directory.Delete(path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>The local desktop used last. If that isn't known any more: the first one whose folder can be opened.</summary>
    public async Task<DesktopProfile?> FindLocalAsync()
    {
        if (ProfileManager.LastLocal(Settings, Active?.Id) is { } last) return last;
        var locals = ProfileManager.Locals(Settings).ToList();
        foreach (var local in locals)
            if ((await validator.ProbeAsync(local.Path).ConfigureAwait(false)).IsAvailable) return local;
        return locals.FirstOrDefault(); // The switch explains what is wrong with it.
    }

    /// <summary>Null means "let the user choose".</summary>
    public DesktopProfile? QuickSwitchTarget => ProfileManager.QuickSwitchTarget(Settings, Active?.Id);

    public async Task<(DesktopProfile? Profile, Issue? Error)> AddProfileAsync(string name, string path, Hotkey? hotkey = null, bool inQuickSwitch = true, bool universal = false)
    {
        var validation = await validator.ValidateAsync(path).ConfigureAwait(false);
        if (validation.FirstError is { } invalid) return (null, invalid);
        // The role leaves its old desktop first, so that a new "Universal Desktop" can have the name.
        var (settings, profile, error) = ProfileManager.Add(universal ? ProfileManager.SetUniversal(Settings, null) : Settings, name, path, hotkey, inQuickSwitch);
        if (error is null) Commit(universal ? settings with { UniversalProfileId = profile!.Id } : settings);
        return (profile, error);
    }

    /// <param name="universal">Whether this should be the universal desktop. Null leaves that as it is.</param>
    public async Task<Issue?> UpdateProfileAsync(DesktopProfile changed, bool? universal = null)
    {
        var current = Settings.Profiles.FirstOrDefault(p => p.Id == changed.Id);
        if (current is null || !PathRules.AreSame(current.Path, changed.Path))
        {
            var validation = await validator.ValidateAsync(changed.Path).ConfigureAwait(false);
            if (validation.FirstError is { } invalid) return invalid;
        }
        var (settings, error) = ProfileManager.Update(universal is { } wanted ? WithRole(changed.Id, wanted) : Settings, changed, Active?.Id);
        if (error is null) Commit(settings);
        return error;
    }

    /// <summary>Gives the role "Universal Desktop" to this desktop or takes it away. Any other desktop that had it becomes local.</summary>
    public void SetUniversal(Guid id, bool universal) => Commit(WithRole(id, universal));

    private DeskySettings WithRole(Guid id, bool universal) =>
        universal ? ProfileManager.SetUniversal(Settings, id) : Settings.UniversalProfileId == id ? ProfileManager.SetUniversal(Settings, null) : Settings;

    public Issue? RemoveProfile(Guid id)
    {
        var (settings, error) = ProfileManager.Remove(Settings, id, Active?.Id);
        if (error is not null) return error;
        Commit(settings);
        layouts.Delete(id);
        return null;
    }

    public void MoveProfile(Guid id, int offset) => Commit(ProfileManager.Move(Settings, id, offset));

    public void Update(Func<DeskySettings, DeskySettings> change) => Commit(change(Settings));

    public Task<Issue?> SaveLayoutAsync() => engine.SaveLayoutAsync(CurrentLocation());
    public Task<LayoutRestoreResult?> RestoreLayoutAsync() => engine.RestoreLayoutAsync(CurrentLocation());
    public IconLayout? Preview(Guid profileId) => layouts.Latest(profileId);
    public Task<bool> IsShowingAsync() => engine.IsShowingAsync(CurrentLocation());
    public Task<IReadOnlyList<Issue>> ReloadAsync() => engine.ReloadAsync(CurrentLocation(), Options);
    public Task<bool> ExistsAsync(string path) => validator.ExistsAsync(path);
    public string DefaultPath => folder.GetDefaultPath();
    public Task<DirectoryProbeResult> ProbeAsync(string path) => validator.ProbeAsync(path);

    private SwitchOptions Options => new() { AllowShellRestart = Settings.AllowExplorerRestart };

    private async Task<SwitchResult> SwitchAsync(DesktopLocation target, SwitchOptions options, IProgress<SwitchPhase>? progress)
    {
        var source = CurrentLocation();
        var result = await engine.SwitchAsync(source, target, options, progress).ConfigureAwait(false);
        if (result.Status == SwitchStatus.Succeeded) Settings = ProfileManager.Switched(Settings, source.Id, target.Id);
        if (result.Status == SwitchStatus.Succeeded)
        {
            // Losing this is harmless (it only affects "last used" and the last local desktop), so it must not make a finished switch look failed.
            try { store.Save(Settings); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        Changed?.Invoke();
        return result;
    }

    private DesktopLocation CurrentLocation() => LocationOf(folder.GetPath());

    private DesktopLocation LocationOf(string path) =>
        Settings.Profiles.FirstOrDefault(p => PathRules.AreSame(p.Path, path)) is { } p ? LocationOf(p) : new DesktopLocation(IdFromPath(path), path);

    private static DesktopLocation LocationOf(DesktopProfile p) => new(p.Id, p.Path);

    /// <summary>A folder set by someone else still gets its layout remembered.</summary>
    private static Guid IdFromPath(string path) => new(SHA256.HashData(Encoding.UTF8.GetBytes(path.ToUpperInvariant())).AsSpan(0, 16));

    private void Commit(DeskySettings settings)
    {
        store.Save(settings);
        Settings = settings;
        Changed?.Invoke();
    }
}
