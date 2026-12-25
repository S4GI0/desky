using System.Collections.Concurrent;
using Desky.Core.Layout;

namespace Desky.Core.Switching;

public enum LayoutRestoreStatus { Restored, NothingSaved, AutoArrangeOn, IconsHidden, Incomplete }

public sealed record LayoutRestoreResult(LayoutRestoreStatus Status, int Misplaced = 0, bool Adapted = false, int Matched = 0);

/// <summary>Moves icon positions between Explorer and the layout store, and verifies the outcome.</summary>
public sealed class LayoutService(IDesktopView view, LayoutStore store, JournalStore journal, TimeProvider clock, IEventLog log)
{
    private const int Attempts = 4;
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(40);
    /// <summary>Icons count as settled when they haven't moved for this long. Explorer may still be working through its own refresh.</summary>
    private static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan SettleLimit = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Layouts whose restore was cut short by an error. The screen then shows Explorer's arrangement, not the user's,
    /// so it must not replace the saved one until a restore works or the user saves explicitly.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, bool> _unrestored = new();

    /// <param name="folderNames">Names of everything in the desktop's folder right now.</param>
    public LayoutSaveResult Save(Guid layoutId, DesktopSnapshot snapshot, IReadOnlyCollection<string> folderNames, bool userRequested = false)
    {
        if (!userRequested && _unrestored.ContainsKey(layoutId)) return LayoutSaveResult.NotTrusted;
        var result = store.Save(layoutId, snapshot, folderNames);
        if (result == LayoutSaveResult.Saved) _unrestored.TryRemove(layoutId, out _);
        return result;
    }

    public async Task<LayoutRestoreResult> RestoreAsync(Guid layoutId, string root)
    {
        _unrestored[layoutId] = true;
        var result = await RestoreCoreAsync(layoutId, root).ConfigureAwait(false);
        _unrestored.TryRemove(layoutId, out _);
        return result;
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
    private async Task<DesktopSnapshot> SettledAsync(string root)
    {
        var started = clock.GetTimestamp();
        var still = started;
        HashSet<(ItemKey, PixelPoint)>? before = null;
        while (true)
        {
            var now = await view.CaptureAsync(root, withFileIds: false).ConfigureAwait(false);
            var places = now.Items.Select(i => (i.Key, i.Position)).ToHashSet();
            if (before is null || !before.SetEquals(places)) still = clock.GetTimestamp();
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
