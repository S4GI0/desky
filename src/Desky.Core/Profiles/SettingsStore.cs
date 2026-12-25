using Desky.Core.Storage;

namespace Desky.Core.Profiles;

public sealed class SettingsTooNewException() : Exception("The settings were saved by a newer version of Desky.");

public sealed class SettingsStore(AppPaths paths)
{
    private readonly JsonFileStore<DeskySettings> _settings = new(paths.Settings);
    private readonly JsonFileStore<PreDeskyRecord> _preDesky = new(paths.PreDesky);

    /// <summary>Options of earlier versions that no longer exist: saving icon positions is part of every switch and can't be turned off.</summary>
    private static readonly string[] Obsolete = ["preserveIconPositions", "saveLayoutInBackground", "restoreLayoutOnDisplayChange"];

    /// <param name="outdated">The file was written by an earlier version and should be saved again.</param>
    public DeskySettings Load(out bool damaged, out bool outdated)
    {
        outdated = false;
        var settings = _settings.Load();
        damaged = _settings.WasDamaged;
        if (settings is null) return new DeskySettings();
        // Never overwrite data this version doesn't understand.
        if (settings.SchemaVersion > DeskySettings.CurrentSchema) throw new SettingsTooNewException();
        outdated = settings.SchemaVersion < DeskySettings.CurrentSchema || _settings.HasAny(Obsolete);
        settings = settings with { Profiles = settings.Profiles?.Where(p => p is { Name: not null, Path: not null }).DistinctBy(p => p.Id).ToList() ?? [] };
        if (settings.SchemaVersion < DeskySettings.CurrentSchema) settings = Migrate(settings);
        if (settings.Profiles.Count > 0 && !_settings.HasAny(["universalProfileId"]))
        {
            // Up to 0.4 only the name said which desktop was the universal one.
            outdated = true;
            settings = settings with { UniversalProfileId = settings.Profiles.FirstOrDefault(p => p.Name == DesktopService.UniversalName)?.Id };
        }
        return settings.Profiles.Any(p => p.Id == settings.UniversalProfileId) ? settings : settings with { UniversalProfileId = null };
    }

    public void Save(DeskySettings settings) => _settings.Save(settings);

    /// <summary>
    /// Schema 1 (up to 0.2) turned the current desktop into a profile by itself. It stays if the user finished the setup and is
    /// dropped otherwise, so the user can assign folders. Saving in the background no longer exists; everything else is kept.
    /// </summary>
    private static DeskySettings Migrate(DeskySettings old) => old with
    {
        SchemaVersion = DeskySettings.CurrentSchema,
        PreDeskyPath = old.PreDeskyPath ?? old.Profiles.FirstOrDefault(p => p.LegacyIsOriginal == true)?.Path,
        Profiles = old.OnboardingCompleted ? old.Profiles.Select(p => p with { LegacyIsOriginal = null }).ToList() : [],
    };

    public PreDeskyRecord GetOrRecordPreDesky(Func<PreDeskyRecord> read)
    {
        if (_preDesky.Load() is { Path.Length: > 0 } existing) return existing;
        var record = read();
        _preDesky.Save(record);
        _preDesky.Save(record); // The second write creates the backup copy: this file is written only once in its life.
        return record;
    }
}
