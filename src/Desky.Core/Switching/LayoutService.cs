using System.Collections.Concurrent;
using Desky.Core.Layout;

namespace Desky.Core.Switching;

public enum LayoutRestoreStatus { Restored, NothingSaved, AutoArrangeOn, IconsHidden, Incomplete }

public sealed record LayoutRestoreResult(LayoutRestoreStatus Status, int Misplaced = 0, bool Adapted = false, int Matched = 0);

/// <summary>Moves icon positions and view settings between Explorer and the layout store, and verifies the outcome.</summary>
public sealed class LayoutService(IDesktopView view, LayoutStore store, JournalStore journal, TimeProvider clock, IEventLog log)
{
    private const int Attempts = 4;
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(40);
    /// <summary>Icons count as settled when they haven't moved for this long. Explorer may still be working through its own refresh.</summary>
    private static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan SettleLimit = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Layouts whose restore was cut short by an error. The screen then shows Explorer's arrangement, not the user's,
    /// so it must not replace the saved one until a restore works.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, bool> _unrestored = new();

    /// <param name="folderNames">Names of everything in the desktop's folder right now.</param>
    public LayoutSaveResult Save(Guid layoutId, DesktopSnapshot snapshot, IReadOnlyCollection<string> folderNames)
    {
        if (_unrestored.ContainsKey(layoutId)) return LayoutSaveResult.NotTrusted;
        var result = store.Save(layoutId, snapshot, folderNames);
        return result;
    }

    /// <param name="withView">Also the view settings, because the desktop has just changed. Otherwise the user's present ones are respected.</param>
    public async Task<LayoutRestoreResult> RestoreAsync(Guid layoutId, string root, bool withView = false)
    {
        _unrestored[layoutId] = true;
        var result = withView ? await RestoreAllAsync(layoutId, root).ConfigureAwait(false) : await RestoreCoreAsync(layoutId, root).ConfigureAwait(false);
        _unrestored.TryRemove(layoutId, out _);
        return result;
    }

    /// <summary>
    /// Settings first, positions last: a new size or order makes Explorer move every icon. The option "Show desktop icons" is turned
    /// on for that, because Explorer doesn't place hidden icons reliably, and set to the wanted value in the end.
    /// </summary>
    private async Task<LayoutRestoreResult> RestoreAllAsync(Guid layoutId, string root)
    {
        var before = await view.CaptureAsync(root, withFileIds: false).ConfigureAwait(false);
        // A desktop without a saved view starts like a new one in Windows, not with what the last one happened to use.
        var wanted = store.Find(layoutId, before.Topology)?.ViewOr(before.View) ?? DesktopViewState.Default;
        // Explorer reports no order at all once icons were moved by hand. The order of the last desktop must not stay in its place.
        if (wanted.Sort.Count == 0) wanted = wanted with { Sort = DesktopViewState.Default.Sort };
        var hidden = before.IconsHidden;
        try
        {
            if (hidden) { await view.SetIconsHiddenOptionAsync(false).ConfigureAwait(false); hidden = false; }
            if (before.View with { IconsHidden = wanted.IconsHidden } != wanted)
            {
                await view.ApplyViewAsync(wanted).ConfigureAwait(false);
                var now = (await SettledAsync(root, before.Items.Count).ConfigureAwait(false)).View with { IconsHidden = wanted.IconsHidden };
                // Not an error: Windows may round a size, or a policy may fix a setting. What it made of it is what the user sees and what is saved next.
                log.Write(now == wanted ? "view.restored" : "view.adjusted", FormattableString.Invariant($"size={wanted.IconSize}/{now.IconSize} auto={wanted.AutoArrange}/{now.AutoArrange} grid={wanted.SnapToGrid}/{now.SnapToGrid} sort={now.Sort.SequenceEqual(wanted.Sort)}"));
            }
            else if (before.IconsHidden) await SettledAsync(root, before.Items.Count).ConfigureAwait(false);
            var result = await RestoreCoreAsync(layoutId, root).ConfigureAwait(false);
            // This desktop's own choice, so there is nothing to tell.
            return result.Status == LayoutRestoreStatus.AutoArrangeOn ? new(LayoutRestoreStatus.Restored) : result;
        }
        finally
        {
            if (hidden != wanted.IconsHidden) await view.SetIconsHiddenOptionAsync(wanted.IconsHidden).ConfigureAwait(false);
        }
    }

    private async Task<LayoutRestoreResult> RestoreCoreAsync(Guid layoutId, string root)
    {
        var snapshot = await view.CaptureAsync(root).ConfigureAwait(false);
        if (store.Find(layoutId, snapshot.Topology) is not { } saved) return new(LayoutRestoreStatus.NothingSaved);
        // Auto-arrange is the user's choice; Explorer would immediately undo any positions anyway.
        if (snapshot.AutoArrange) return new(LayoutRestoreStatus.AutoArrangeOn);
        if (snapshot.IconsHidden) return new(LayoutRestoreStatus.IconsHidden);

        // Decide targets once. Re-planning after each attempt could chase icons that Explorer moved in between.
        var plan = LayoutPlanner.Plan(saved, snapshot);
        var wanted = plan.Moves;
        var pending = wanted;
        var snapSuspended = false;
        try
        {
            for (var attempt = 1; pending.Count > 0 && attempt <= Attempts; attempt++)
            {
                // With align-to-grid on, Explorer refuses a cell that another icon still occupies.
                // The first attempt respects the setting; if icons end up elsewhere, suspend it while placing.
                if (attempt == 2 && snapshot.SnapToGrid)
                {
                    journal.SnapToGridPending = true;
                    snapSuspended = true;
                    await view.SetSnapToGridAsync(false).ConfigureAwait(false);
                    // Icons already placed may have been pushed aside by later ones.
                    pending = AllTargets(plan);
                }
                await view.ApplyAsync(pending).ConfigureAwait(false);
                pending = Misplaced(AllTargets(plan), await SettledAsync(root).ConfigureAwait(false), snapSuspended);
            }
        }
        finally
        {
            if (snapSuspended)
            {
                await view.SetSnapToGridAsync(true).ConfigureAwait(false);
                journal.SnapToGridPending = false;
            }
        }

        if (snapSuspended)
        {
            pending = Misplaced(AllTargets(plan), await SettledAsync(root).ConfigureAwait(false), exact: false);
        }
        log.Write("layout.restored", FormattableString.Invariant($"matched={plan.Matched} new={plan.New} missing={plan.Missing} moved={wanted.Count} misplaced={pending.Count} adapted={plan.Adapted}"));
        return new(pending.Count == 0 ? LayoutRestoreStatus.Restored : LayoutRestoreStatus.Incomplete, pending.Count, plan.Adapted, plan.Matched);
    }

    /// <summary>Reads the desktop until nothing on it moves any more, so a result is based on where the icons really ended up.</summary>
    /// <param name="atLeast">Explorer empties the list for a moment when icons are turned on.</param>
    private async Task<DesktopSnapshot> SettledAsync(string root, int atLeast = 0)
    {
        var started = clock.GetTimestamp();
        var still = started;
        HashSet<(ItemKey, PixelPoint)>? before = null;
        while (true)
        {
            var now = await view.CaptureAsync(root, withFileIds: false).ConfigureAwait(false);
            var places = now.Items.Select(i => (i.Key, i.Position)).ToHashSet();
            if (before is null || !before.SetEquals(places) || now.Items.Count < atLeast) still = clock.GetTimestamp();
            before = places;
            if (clock.GetElapsedTime(still) >= Quiet || clock.GetElapsedTime(started) >= SettleLimit) return now;
            await Task.Delay(PollInterval, clock).ConfigureAwait(false);
        }
    }

    /// <summary>Undoes a temporary align-to-grid change left behind by a crash.</summary>
    public async Task RepairSnapToGridAsync()
    {
        if (!journal.SnapToGridPending) return;
        await view.SetSnapToGridAsync(true).ConfigureAwait(false);
        journal.SnapToGridPending = false;
    }

    private static List<IconMove> AllTargets(LayoutPlan plan)
    {
        var all = plan.Targets.ToDictionary(t => t.Key, t => t.Value);
        foreach (var move in plan.Moves) all[move.Key] = move.Target;
        return all.Select(t => new IconMove(t.Key, t.Value)).ToList();
    }

    private static List<IconMove> Misplaced(List<IconMove> targets, DesktopSnapshot now, bool exact)
    {
        // Align-to-grid may shift an icon within its cell. That is Explorer's doing and looks right to the user.
        var toleranceX = exact || !now.SnapToGrid || !now.Spacing.IsValid ? 2 : now.Spacing.X / 2;
        var toleranceY = exact || !now.SnapToGrid || !now.Spacing.IsValid ? 2 : now.Spacing.Y / 2;
        var positions = new Dictionary<ItemKey, PixelPoint>();
        foreach (var item in now.Items) positions[item.Key] = item.Position;
        // An item that vanished in the meantime is not misplaced.
        return targets.Where(t => positions.TryGetValue(t.Key, out var p) &&
            (Math.Abs(p.X - t.Target.X) > toleranceX || Math.Abs(p.Y - t.Target.Y) > toleranceY)).ToList();
    }
}
