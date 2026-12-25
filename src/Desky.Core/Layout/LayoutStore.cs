using Desky.Core.Storage;

namespace Desky.Core.Layout;

public enum LayoutSaveResult
{
    Saved,
    /// <summary>The view settings were stored, but not the positions, because they would replace better ones.</summary>
    KeptEarlier,
    /// <summary>The last restore failed, so the screen doesn't show the user's arrangement.</summary>
    NotTrusted,
    ViewNotReady,
}

/// <summary>Per-device layout files, one per profile, holding the latest layout per monitor arrangement.</summary>
public sealed class LayoutStore(string directory, TimeProvider? clock = null)
{
    public const int MaxTopologies = 8;

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    private JsonFileStore<ProfileLayouts> File(Guid profileId) => new(Path.Combine(directory, $"{profileId:N}.json"));

    public ProfileLayouts Load(Guid profileId)
    {
        var stored = File(profileId).Load();
        return stored is null || stored.SchemaVersion > ProfileLayouts.CurrentSchema || stored.Layouts is null ? ProfileLayouts.Empty
            // Readable JSON can still lack parts. One damaged arrangement must not take the others with it.
            : stored with { Layouts = stored.Layouts.Where(l => l is { Topology.Monitors: not null, Items: not null } && l.Topology.Monitors.All(m => m is not null) && l.Items.All(i => i?.Key?.Value is not null)).ToList() };
    }

    /// <summary>The layout for this monitor arrangement, or the most recent one from another arrangement.</summary>
    public IconLayout? Find(Guid profileId, DisplayTopology topology)
    {
        var layouts = Load(profileId).Layouts;
        return layouts.FirstOrDefault(l => l.Topology.Key == topology.Key) ?? layouts.MaxBy(l => l.CapturedAt);
    }

    /// <summary>
    /// Replaces the layout of this monitor arrangement. No history is kept, and files that are gone from the folder are forgotten.
    /// </summary>
    /// <param name="folderNames">Names of everything in the desktop's folder, so a file that Explorer hasn't listed yet keeps its place.</param>
    public LayoutSaveResult Save(Guid profileId, DesktopSnapshot snapshot, IReadOnlyCollection<string> folderNames)
    {
        // Explorer reports no grid while its view isn't ready. Such a snapshot must not replace a good layout.
        if (!snapshot.Spacing.IsValid) return LayoutSaveResult.ViewNotReady;
        var all = Load(profileId);
        var previous = all.Layouts.FirstOrDefault(l => l.Topology.Key == snapshot.Topology.Key);
        // Auto-arranged positions are Explorer's, not the user's: keep the hand-made layout for when auto-arrange is turned off again.
        if (previous is not null && ((snapshot.AutoArrange && !previous.AutoArrange)
            // Nobody can arrange icons that aren't shown.
            || snapshot.IconsHidden
            // An empty folder may be a cloud drive that hasn't filled it yet.
            || (folderNames.Count == 0 && previous.Items.Any(i => i.Key.Kind == ItemKind.Profile))))
        {
            Store(previous with { View = snapshot.View, CapturedAt = _clock.GetUtcNow() });
            return LayoutSaveResult.KeptEarlier;
        }

        var items = snapshot.Items.DistinctBy(i => i.Key).Select(i => new LayoutItem(i.Key, i.FileId, i.Position)).ToList();
        if (previous is not null)
        {
            var keys = items.Select(i => i.Key).ToHashSet();
            var ids = items.Where(i => i.FileId is not null).Select(i => i.FileId!).ToHashSet();
            var present = new HashSet<string>(folderNames, StringComparer.OrdinalIgnoreCase);
            items.AddRange(previous.Items.Where(p => p.Key.Kind == ItemKind.Profile && present.Contains(p.Key.Value) &&
                !keys.Contains(p.Key) && (p.FileId is null || !ids.Contains(p.FileId))));
        }

        Store(new IconLayout(snapshot.Topology, snapshot.Spacing, snapshot.AutoArrange, snapshot.SnapToGrid, _clock.GetUtcNow(), items, snapshot.View));
        return LayoutSaveResult.Saved;

        void Store(IconLayout layout) => File(profileId).Save(new ProfileLayouts(ProfileLayouts.CurrentSchema, all.Layouts
            .Where(l => l.Topology.Key != snapshot.Topology.Key).Prepend(layout).OrderByDescending(l => l.CapturedAt).Take(MaxTopologies).ToList()));
    }

    /// <summary>For previews: what this desktop looked like last.</summary>
    public IconLayout? Latest(Guid profileId) => Load(profileId).Layouts.MaxBy(l => l.CapturedAt);

    public void Delete(Guid profileId) => File(profileId).Delete();
}
