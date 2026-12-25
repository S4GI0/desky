using Desky.Core.FileSystem;
using Desky.Core.Layout;

namespace Desky.Core.Switching;

public enum SwitchStatus
{
    Succeeded,
    AlreadyActive,
    /// <summary>Another switch is running.</summary>
    Busy,
    /// <summary>Refused before anything was changed.</summary>
    Rejected,
    /// <summary>Refused before anything was changed, because the icon positions couldn't be saved. The user may decide to switch anyway.</summary>
    LayoutNotSaved,
    /// <summary>Something failed after the change; the previous desktop is active again.</summary>
    RolledBack,
    /// <summary>The previous desktop could not be restored. The journal is kept for the next start.</summary>
    RollbackFailed,
}

public sealed record SwitchResult(SwitchStatus Status, IReadOnlyList<Issue> Issues)
{
    /// <summary>Icons confirmed to be in their remembered place. Null when positions were not restored or not all could be confirmed.</summary>
    public int? IconsInPlace { get; init; }

    public bool IsSuccess => Status is SwitchStatus.Succeeded or SwitchStatus.AlreadyActive;
}

/// <param name="Id">Key of the icon layout: the profile id, or a path-derived id for unknown folders.</param>
public sealed record DesktopLocation(Guid Id, string Path);

public sealed record SwitchOptions
{
    public bool AllowShellRestart { get; init; }
    /// <summary>Set only after the user agreed to switch although the current icon positions couldn't be saved.</summary>
    public bool AllowUnsavedLayout { get; init; }
    /// <summary>For repairs and uninstalling: proceed although Explorer is unresponsive, because a working desktop folder matters most.</summary>
    public bool Force { get; init; }
    /// <summary>The way back has to outlast a complete background reload.</summary>
    public TimeSpan LockTimeout => TimeSpan.FromSeconds(Force ? 60 : 5);
    public TimeSpan ReadyTimeout { get; init; } = TimeSpan.FromSeconds(12);
    /// <summary>For an Explorer that is visibly busy with it, for example with a cloud drive.</summary>
    public TimeSpan BusyTimeout { get; init; } = TimeSpan.FromSeconds(30);
}

public enum RecoveryStatus { NothingToDo, Completed, RolledBack, Failed }

public sealed record RecoveryResult(RecoveryStatus Status, IReadOnlyList<Issue> Issues);

/// <summary>
/// Runs a desktop switch as a journaled transaction:
/// validate → save layout → hide icons → write journal → redirect → wait until Explorer shows the destination → restore icons and
/// check them → show icons → clear journal. Hiding is cosmetic: if it fails, the switch goes on without it.
/// This is the only time icon positions are read, apart from an explicit "Save icon positions".
/// It only changes which folder Windows uses. It never touches the files in either folder.
/// </summary>
public sealed class SwitchEngine(
    IKnownDesktopFolder folder, IDesktopView view, DirectoryValidator validator, LayoutService layouts,
    JournalStore journal, SwitchLock switchLock, TimeProvider clock, IEventLog log)
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(60);
    /// <summary>Doubles each time. A refresh starts the listing over, so a steady rhythm would keep a slow folder from ever finishing.</summary>
    private static readonly TimeSpan FirstRefreshInterval = TimeSpan.FromSeconds(2);
    /// <summary>No change for this long means that Explorer has stopped, not that it is slow.</summary>
    private static readonly TimeSpan QuietPeriod = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan AmbiguousGrace = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan CaptureTimeout = TimeSpan.FromSeconds(3);
    /// <summary>If Explorer takes longer than this, an empty desktop is more worrying than icons in the wrong place.</summary>
    private static readonly TimeSpan HiddenLimit = TimeSpan.FromSeconds(8);

    /// <summary>When the icons were hidden, or null while they are visible. Only used while holding the lock.</summary>
    private long? _hiddenSince;

    private sealed class DesktopNotReadyException() : Exception("Explorer did not show the destination desktop in time.");

    public async Task<SwitchResult> SwitchAsync(DesktopLocation source, DesktopLocation destination, SwitchOptions? options = null, IProgress<SwitchPhase>? progress = null)
    {
        options ??= new SwitchOptions();
        using var held = await AcquireAsync(options).ConfigureAwait(false);
        if (held is null) return Fail(SwitchStatus.Busy, Issue.Info("switch.busy", "Desky is already switching desktops."));

        try
        {
            if (journal.Load() is not null)
                return Fail(SwitchStatus.Rejected, Issue.Error("switch.interrupted", "An earlier switch didn't finish.", "Restart Desky to repair it. Your files are not affected."));

            var issues = new List<Issue>();
            // --- Nothing below changes the system until the journal is written. ---
            progress?.Report(SwitchPhase.Validating);
            var validation = await validator.ValidateAsync(destination.Path).ConfigureAwait(false);
            if (!validation.IsValid) return Fail(SwitchStatus.Rejected, validation.FirstError!);
            if (PathRules.AreSame(folder.GetPath(), destination.Path)) return new SwitchResult(SwitchStatus.AlreadyActive, []);
            var sourceProbe = await validator.ProbeAsync(source.Path).ConfigureAwait(false);

            progress?.Report(SwitchPhase.SavingLayout);
            if (await SaveLayoutCoreAsync(source, sourceProbe, userRequested: false).ConfigureAwait(false) is { } notSaved)
            {
                if (notSaved.Severity == IssueSeverity.Error && !options.AllowUnsavedLayout) return Fail(SwitchStatus.LayoutNotSaved, notSaved);
                issues.Add(notSaved.Severity == IssueSeverity.Error
                    ? Issue.Warning("layout.unsaved", "The latest icon positions of the previous desktop weren't saved.", "Positions saved earlier are kept.") : notSaved);
            }

            await HideIconsAsync().ConfigureAwait(false);
            journal.Save(new SwitchJournal(Guid.NewGuid(), clock.GetUtcNow(), source.Id, source.Path, folder.GetRawRegistryValue(), destination.Id, destination.Path));
            try
            {
                progress?.Report(SwitchPhase.Redirecting);
                folder.SetPath(destination.Path);
                if (!PathRules.AreSame(folder.GetPath(), destination.Path))
                    throw new InvalidOperationException("Windows did not accept the new desktop folder.");
                progress?.Report(SwitchPhase.WaitingForDesktop);
                await ShowAsync(source.Path, sourceProbe.Entries, destination.Path, options).ConfigureAwait(false);
            }
            catch (Exception e) when (IsRecoverable(e))
            {
                log.Write("switch.failed", exception: e);
                if (options.Force && PathRules.AreSame(folder.GetPath(), destination.Path))
                {
                    ClearJournal(issues);
                    issues.Add(Issue.Warning("switch.refresh", "The desktop folder is set, but Explorer hasn't shown it yet.", "Sign out and in again to finish."));
                    return new SwitchResult(SwitchStatus.Succeeded, issues);
                }
                progress?.Report(SwitchPhase.RollingBack);
                return await RollBackAsync(source, destination, options, Describe(e, options)).ConfigureAwait(false);
            }

            // From here on the destination is live. Icon problems are reported but don't undo a working switch.
            progress?.Report(SwitchPhase.RestoringIcons);
            var icons = await RestoreIconsAsync(destination, issues).ConfigureAwait(false);
            await ShowIconsAsync(issues).ConfigureAwait(false);
            ClearJournal(issues);
            log.Write("switch.succeeded");
            return new SwitchResult(SwitchStatus.Succeeded, issues) { IconsInPlace = icons };
        }
        catch (Exception e) when (IsRecoverable(e))
        {
            log.Write("switch.error", exception: e);
            return Fail(SwitchStatus.Rejected, Issue.Error("switch.error", "Desky couldn't switch desktops.", "Check that your disk isn't full, then try again."));
        }
        finally
        {
            // Every other way out, too: nobody may be left with an empty desktop.
            await ShowIconsAsync().ConfigureAwait(false);
            progress?.Report(SwitchPhase.Done);
        }
    }

    /// <summary>Another operation, such as reloading after a drive came back, also holds the lock, for seconds at most. Wait for that instead of refusing what the user asked for.</summary>
    private async Task<IDisposable?> AcquireAsync(SwitchOptions options)
    {
        for (var waited = TimeSpan.Zero; ; waited += PollInterval)
        {
            if (switchLock.TryAcquire() is { } held) return held;
            if (waited >= options.LockTimeout) return null;
            await Task.Delay(PollInterval, clock).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Called at startup. If the desktop already points at a usable destination the switch is completed, because that is what
    /// the user has been looking at; otherwise the source is restored, and failing that, the fallback.
    /// A working folder that is neither was chosen by someone else since, and is left alone.
    /// </summary>
    public async Task<RecoveryResult> RecoverAsync(Func<Task<DesktopLocation>> fallback, SwitchOptions? options = null)
    {
        options ??= new SwitchOptions();
        using var held = await AcquireAsync(options).ConfigureAwait(false);
        if (held is null) return new(RecoveryStatus.NothingToDo, []);
        try
        {
            await layouts.RepairSnapToGridAsync().ConfigureAwait(false);
        }
        catch (Exception e) when (IsRecoverable(e)) { log.Write("recovery.snap-failed", exception: e); }
        // Desky ended while the icons were hidden.
        if (journal.IconsHiddenPending) { _hiddenSince = clock.GetTimestamp(); await ShowIconsAsync().ConfigureAwait(false); }

        SwitchJournal? entry = null;
        try
        {
            entry = journal.Load();
            if (entry is null) { journal.Clear(); return new(RecoveryStatus.NothingToDo, []); }
            log.Write("recovery.started");

            var current = folder.GetPath();
            var currentWorks = (await validator.ProbeAsync(current).ConfigureAwait(false)).IsAvailable;
            var atDestination = PathRules.AreSame(current, entry.DestinationPath);
            if (PathRules.AreSame(current, entry.SourcePath) || (currentWorks && !atDestination))
            {
                journal.Clear(); // The redirect never happened, or was superseded.
                return new(RecoveryStatus.NothingToDo, []);
            }

            var destination = new DesktopLocation(entry.DestinationLayoutId, entry.DestinationPath);
            if (atDestination && currentWorks)
            {
                var issues = new List<Issue>();
                await HideIconsAsync().ConfigureAwait(false);
                await RestoreIconsAsync(destination, issues).ConfigureAwait(false);
                await ShowIconsAsync(issues).ConfigureAwait(false);
                journal.Clear();
                return new(RecoveryStatus.Completed, [Issue.Info("recovery.completed", "Desky finished a desktop switch that was interrupted."), .. issues]);
            }

            var source = new DesktopLocation(entry.SourceLayoutId, entry.SourcePath);
            var target = (await validator.ProbeAsync(source.Path).ConfigureAwait(false)).IsAvailable ? source : await fallback().ConfigureAwait(false);
            var result = await RollBackAsync(target, destination, options, Issue.Warning("recovery.rolledback", "A desktop switch was interrupted. Desky restored a working desktop.")).ConfigureAwait(false);
            return new(result.Status == SwitchStatus.RolledBack ? RecoveryStatus.RolledBack : RecoveryStatus.Failed, result.Issues);
        }
        catch (Exception e) when (IsRecoverable(e))
        {
            log.Write("recovery.failed", exception: e);
            return new(RecoveryStatus.Failed, [Issue.Error("recovery.failed", "Desky couldn't repair an interrupted desktop switch.", "Restart Desky or switch to another desktop to try again. Your files are not affected.")]);
        }
        finally { await ShowIconsAsync().ConfigureAwait(false); }
    }

    /// <summary>For a drive that came back after sign-in: make Explorer look again, then put the icons in place.</summary>
    public async Task<IReadOnlyList<Issue>> ReloadAsync(DesktopLocation active, SwitchOptions options)
    {
        using var held = switchLock.TryAcquire();
        if (held is null) return [];
        var issues = new List<Issue>();
        try
        {
            await HideIconsAsync().ConfigureAwait(false);
            await ShowAsync(active.Path, [], active.Path, options with { AllowShellRestart = false }).ConfigureAwait(false);
            await RestoreIconsAsync(active, issues).ConfigureAwait(false);
        }
        catch (Exception e) when (IsRecoverable(e))
        {
            log.Write("reload.failed", exception: e);
            issues.Add(Issue.Warning("reload.failed", "Explorer isn't showing all items of your current desktop yet.", "Press F5 on the desktop."));
        }
        await ShowIconsAsync(issues).ConfigureAwait(false);
        return issues;
    }

    /// <summary>False when Explorer started before the folder's drive was there and still shows an empty desktop.</summary>
    public async Task<bool> IsShowingAsync(DesktopLocation active)
    {
        var probe = await validator.ProbeAsync(active.Path).ConfigureAwait(false);
        return probe.IsAvailable && ReadinessEvaluator.Evaluate(
            await view.CaptureAsync(active.Path, withFileIds: false).ConfigureAwait(false), [], probe.Entries, active.Path, active.Path) is Readiness.Ready or Readiness.Partial;
    }

    /// <summary>Puts the icons back because the user asked. Returns null while a switch is running.</summary>
    public async Task<LayoutRestoreResult?> RestoreLayoutAsync(DesktopLocation active)
    {
        using var held = switchLock.TryAcquire();
        return held is null ? null : await layouts.RestoreAsync(active.Id, active.Path).ConfigureAwait(false);
    }

    /// <summary>Saves what is on screen now because the user asked. Returns null on success.</summary>
    public async Task<Issue?> SaveLayoutAsync(DesktopLocation active)
    {
        using var held = switchLock.TryAcquire();
        if (held is null || journal.Load() is not null || !PathRules.AreSame(folder.GetPath(), active.Path))
            return Issue.Warning("switch.busy", "Desky is switching desktops.", "Try again in a moment.");
        return await SaveLayoutCoreAsync(active, await validator.ProbeAsync(active.Path).ConfigureAwait(false), userRequested: true).ConfigureAwait(false);
    }

    /// <returns>Null when the positions are safely on disk, an error when they aren't, and a note when an earlier layout was deliberately kept.</returns>
    private async Task<Issue?> SaveLayoutCoreAsync(DesktopLocation desktop, DirectoryProbeResult probe, bool userRequested)
    {
        if (!probe.IsAvailable)
            return Issue.Error("layout.capture", "The current desktop's folder isn't available, so its icon positions can't be saved.", "Connect the drive or start your sync app, then try again.");
        DesktopSnapshot? snapshot = null;
        var started = clock.GetTimestamp();
        try
        {
            while (true)
            {
                // A half-loaded desktop must not replace a good layout, so give Explorer a moment.
                var readiness = Readiness.NotReady;
                Exception? unavailable = null;
                try
                {
                    snapshot = await view.CaptureAsync(desktop.Path).ConfigureAwait(false);
                    readiness = ReadinessEvaluator.Evaluate(snapshot, [], probe.Entries, desktop.Path, desktop.Path);
                }
                catch (ShellUnavailableException e) { unavailable = e; }
                if (readiness == Readiness.Ready) break;
                if (clock.GetElapsedTime(started) >= CaptureTimeout)
                {
                    if (readiness == Readiness.Partial) break;
                    throw unavailable ?? new ShellUnavailableException("Explorer isn't showing the current desktop.");
                }
                await Task.Delay(PollInterval, clock).ConfigureAwait(false);
                probe = await validator.ProbeAsync(desktop.Path).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (IsRecoverable(e))
        {
            log.Write("layout.capture-failed", exception: e);
            return Issue.Error("layout.capture", "Desky couldn't read your icon positions.", "Make sure the Windows desktop and taskbar are visible, then try again.");
        }

        try
        {
            return layouts.Save(desktop.Id, snapshot!, probe.Entries.Select(e => e.Name).ToList(), userRequested) switch
            {
                LayoutSaveResult.Saved => null,
                LayoutSaveResult.ViewNotReady => Issue.Error("layout.capture", "Desky couldn't read your icon positions.", "The desktop may still be loading. Try again in a moment."),
                LayoutSaveResult.NotTrusted => Issue.Info("layout.kept", "Desky kept the icon positions it saved earlier for the previous desktop.", "They couldn't be restored last time, so the current ones may not be yours."),
                // Expected while auto arrange is on or icons are hidden: nothing is lost, so only an explicit request gets an answer.
                _ => userRequested ? Issue.Info("layout.kept", "The icon positions saved earlier were kept.", "Desky doesn't replace them while Auto arrange icons is on, icons are hidden or the desktop is empty.") : null,
            };
        }
        catch (Exception e) when (IsRecoverable(e))
        {
            log.Write("layout.save-failed", exception: e);
            return Issue.Error("layout.capture", "Desky couldn't store your icon positions on this PC.", "Check that your disk isn't full, then try again.");
        }
    }

    private async Task<SwitchResult> RollBackAsync(DesktopLocation source, DesktopLocation destination, SwitchOptions options, Issue reason)
    {
        try
        {
            // If Windows refused the redirect, e.g. by policy, it would refuse this call too, although nothing has changed.
            if (!PathRules.AreSame(folder.GetPath(), source.Path)) folder.SetPath(source.Path);
            if (!PathRules.AreSame(folder.GetPath(), source.Path)) throw new InvalidOperationException("Windows did not accept the previous desktop folder.");
        }
        catch (Exception e) when (IsRecoverable(e))
        {
            log.Write("rollback.failed", exception: e);
            return Fail(SwitchStatus.RollbackFailed, reason, Issue.Error("rollback.failed", "Desky couldn't go back to the previous desktop.", "Restart Desky or switch to another desktop to try again. Your files are not affected."));
        }

        // Windows points at the right folder again; what follows is cosmetic and must not turn a rollback into a failure.
        var issues = new List<Issue> { reason };
        try
        {
            var stale = await validator.ProbeAsync(destination.Path).ConfigureAwait(false);
            await ShowAsync(destination.Path, stale.Entries, source.Path, options).ConfigureAwait(false);
            await RestoreIconsAsync(source, issues).ConfigureAwait(false);
        }
        catch (Exception e) when (IsRecoverable(e))
        {
            log.Write("rollback.refresh-failed", exception: e);
            issues.Add(Issue.Warning("rollback.refresh", "Your previous desktop is set, but Explorer hasn't shown it yet.", "Press F5 on the desktop, or sign out and in again."));
        }
        await ShowIconsAsync(issues).ConfigureAwait(false);
        ClearJournal(issues);
        log.Write("rollback.succeeded");
        return new SwitchResult(SwitchStatus.RolledBack, issues);
    }

    private async Task ShowAsync(string sourcePath, IReadOnlyList<DirectoryEntryInfo> sourceEntries, string destinationPath, SwitchOptions options)
    {
        if (await RefreshUntilReadyAsync(sourcePath, sourceEntries, destinationPath, options).ConfigureAwait(false)) return;
        if (!options.AllowShellRestart) throw new DesktopNotReadyException();
        log.Write("shell.restart");
        await view.RestartShellAsync().ConfigureAwait(false);
        if (!await RefreshUntilReadyAsync(sourcePath, sourceEntries, destinationPath, options).ConfigureAwait(false))
            throw new DesktopNotReadyException();
    }

    private async Task<bool> RefreshUntilReadyAsync(string sourcePath, IReadOnlyList<DirectoryEntryInfo> sourceEntries, string destinationPath, SwitchOptions options)
    {
        var started = clock.GetTimestamp();
        TimeSpan? ambiguousSince = null;
        var nextRefresh = TimeSpan.Zero;
        var refreshInterval = FirstRefreshInterval;
        var lastSign = TimeSpan.Zero; // The last time Explorer changed something or was too busy to answer.
        var refreshes = 0;
        DesktopSnapshot? seen = null;
        DirectoryProbeResult? inFolder = null;
        var last = Readiness.NotReady;
        HashSet<ItemKey>? previousItems = null;
        var reported = false;
        while (true)
        {
            var elapsed = clock.GetElapsedTime(started);
            try
            {
                // Not while icons are arriving.
                if (refreshes == 0 || (elapsed >= nextRefresh && elapsed - lastSign >= FirstRefreshInterval))
                {
                    refreshes++;
                    nextRefresh = elapsed + refreshInterval;
                    refreshInterval *= 2;
                    await view.RefreshAsync().ConfigureAwait(false);
                }
                // Re-read the folder every time: a sync app may be adding files right now.
                var probe = await validator.ProbeAsync(destinationPath).ConfigureAwait(false);
                inFolder = probe;
                if (probe.IsAvailable)
                {
                    var snapshot = seen = await view.CaptureAsync(destinationPath, withFileIds: false).ConfigureAwait(false);
                    var items = snapshot.Items.Select(i => i.Key).ToHashSet();
                    // Explorer adds icons in batches: require two identical readings in a row.
                    var stable = previousItems is not null && previousItems.SetEquals(items);
                    if (previousItems is not null && !stable) lastSign = clock.GetElapsedTime(started);
                    previousItems = items;
                    last = ReadinessEvaluator.Evaluate(snapshot, sourceEntries, probe.Entries, sourcePath, destinationPath);
                    ambiguousSince = last == Readiness.Ambiguous ? ambiguousSince ?? elapsed : null;
                    if (stable && (last == Readiness.Ready || (ambiguousSince is { } since && elapsed - since >= AmbiguousGrace))) return true;
                }
            }
            catch (ShellUnavailableException e) { if (!reported) log.Write("shell.unavailable", exception: e); reported = true; last = Readiness.NotReady; previousItems = null; lastSign = clock.GetElapsedTime(started); }

            // The destination is showing although some files aren't listed, e.g. a sync app holding them back. Good enough.
            var waited = clock.GetElapsedTime(started);
            if (waited >= options.BusyTimeout || (waited >= options.ReadyTimeout && waited - lastSign >= QuietPeriod))
            {
                // Numbers only: names of files don't belong in the log.
                log.Write("shell.not-ready", string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"state={last} seconds={waited.TotalSeconds:0} refreshes={refreshes} shown={seen?.Items.Count(i => i.Key.Kind == ItemKind.Profile) ?? -1} folder={inFolder?.Availability} files={inFolder?.Entries.Count(e => !e.IsHidden) ?? -1} busy={reported}"));
                return last == Readiness.Partial;
            }
            if (_hiddenSince is { } hidden && clock.GetElapsedTime(hidden) >= HiddenLimit) await ShowIconsAsync().ConfigureAwait(false);
            await Task.Delay(PollInterval, clock).ConfigureAwait(false);
        }
    }

    /// <summary>From here until <see cref="ShowIconsAsync"/>, nobody sees icons jump from Explorer's places to the saved ones.</summary>
    private async Task HideIconsAsync()
    {
        try
        {
            var stillHidden = journal.IconsHiddenPending; // An earlier attempt to show them failed.
            journal.IconsHiddenPending = true; // First, so that a crash at any point is repaired.
            _hiddenSince = clock.GetTimestamp();
            if (await view.HideIconsAsync().ConfigureAwait(false) || stillHidden) return;
            _hiddenSince = null;
            journal.IconsHiddenPending = false;
        }
        // Whether they are hidden is unknown now, which ShowIconsAsync settles.
        catch (Exception e) when (IsRecoverable(e)) { log.Write("icons.hide-failed", exception: e); await ShowIconsAsync().ConfigureAwait(false); }
    }

    private async Task ShowIconsAsync(List<Issue>? issues = null)
    {
        if (_hiddenSince is null) return;
        _hiddenSince = null;
        try
        {
            await view.ShowIconsAsync().ConfigureAwait(false);
            journal.IconsHiddenPending = false;
        }
        catch (Exception e) when (IsRecoverable(e))
        {
            // The mark stays, so the next switch or start tries again.
            log.Write("icons.show-failed", exception: e);
            issues?.Add(Issue.Warning("icons.hidden", "Explorer didn't confirm that your desktop icons are visible again.", "If they are missing, restart Desky. Your files are not affected."));
        }
    }

    /// <summary>The desktop is already in its final state, so a leftover journal is a nuisance and not a failure.</summary>
    private void ClearJournal(List<Issue> issues)
    {
        try { journal.Clear(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.Write("journal.clear-failed", exception: e);
            issues.Add(Issue.Warning("journal.clear", "Desky couldn't update its recovery file.", "Restart Desky before you switch again."));
        }
    }

    private async Task<int?> RestoreIconsAsync(DesktopLocation location, List<Issue> issues)
    {
        try
        {
            var result = await layouts.RestoreAsync(location.Id, location.Path).ConfigureAwait(false);
            if (Describe(result) is { } issue) issues.Add(issue);
            return result is { Status: LayoutRestoreStatus.Restored, Matched: > 0 } ? result.Matched : null;
        }
        catch (Exception e) when (IsRecoverable(e))
        {
            log.Write("layout.restore-failed", exception: e);
            issues.Add(Issue.Warning("layout.restore", "The desktop is ready, but its icon positions couldn't be restored.", "Use Restore icon positions to try again."));
            return null;
        }
    }

    public static Issue? Describe(LayoutRestoreResult result) => result.Status switch
    {
        LayoutRestoreStatus.AutoArrangeOn => Issue.Info("layout.autoarrange", "Auto arrange icons is on, so Windows decides where icons go.", "Turn it off in the desktop's View menu to let Desky restore positions."),
        LayoutRestoreStatus.Incomplete => Issue.Warning("layout.incomplete", $"{result.Misplaced} icon(s) couldn't be put back exactly where they were."),
        _ => null,
    };

    private static Issue Describe(Exception e, SwitchOptions options) => e switch
    {
        UnauthorizedAccessException => Issue.Error("switch.denied", "Windows didn't allow the desktop folder to be changed.", "An administrator may have locked this setting."),
        DesktopNotReadyException when !options.AllowShellRestart => Issue.Error("switch.notready", "Explorer didn't show the new desktop in time, so Desky went back.", "Try again. Settings > Advanced has an option for this."),
        DesktopNotReadyException => Issue.Error("switch.notready", "Explorer didn't show the new desktop in time, so Desky went back.", "Try again in a moment."),
        _ => Issue.Error("switch.failed", "Switching didn't work, so Desky went back to the desktop you had.", "Your files are not affected. Try again; if it keeps failing, save a diagnostic report in Settings."),
    };

    /// <summary>
    /// Shell calls can surface almost any exception type through COM. Once Windows has been changed, an exception that escapes
    /// would skip the rollback, so everything except memory exhaustion is handled (and logged) here.
    /// </summary>
    private static bool IsRecoverable(Exception e) => e is not OutOfMemoryException;

    private static SwitchResult Fail(SwitchStatus status, params Issue[] issues) => new(status, issues);
}
