using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Desky.App.Controls;
using Desky.App.Theme;
using Desky.Core;
using Desky.Core.Ipc;
using Desky.Core.Profiles;
using Desky.Core.Switching;
using Desky.Windows;

namespace Desky.App;

/// <summary>Lives in the notification area. Owns the tray icon, shortcuts, timers and the (optional) main window.</summary>
public partial class App : Application
{
    private readonly SingleInstance _instance;
    private readonly AppCommand _firstCommand;
    private readonly CancellationTokenSource _stop = new();
    private readonly DispatcherTimer _driveTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly TaskCompletionSource<bool> _started = new();
    private readonly DispatcherTimer _successTimer = new() { Interval = TimeSpan.FromSeconds(6) };
    private ThemeManager _theme = null!;
    private HwndSource _messages = null!;
    private TrayIcon _tray = null!;
    private GlobalHotkeys _hotkeys = null!;
    private MainWindow? _window;
    private Updater? _updater;
    private bool? _desktopAvailable;
    private bool _exiting;
    private bool _asking;
    private List<(Hotkey Key, Guid? Profile)> _registered = [];

    internal Services Services { get; } = new();
    internal DesktopService Desktops => Services.Desktops;
    /// <summary>Available once startup has finished, which is before any window opens.</summary>
    internal Updater Updater => _updater!;
    internal bool IsSwitching { get; private set; }
    /// <summary>A switch is running or waits for the user's answer.</summary>
    internal bool IsBusy => IsSwitching || _asking;
    internal IReadOnlyList<Hotkey> RefusedHotkeys { get; private set; } = [];
    /// <summary>Outcome of the last operation, shown in the main window until the next one.</summary>
    internal IReadOnlyList<Issue> LastIssues { get; private set; } = [];
    internal bool IsDesktopAvailable => _desktopAvailable ?? true;

    internal static Issue OfflineIssue { get; } = Issue.Warning("desktop.offline", "Your current desktop folder isn't available.", "Desky shows it again when the drive or sync app is back. You can also switch to another desktop.");

    internal event Action? StateChanged;
    internal event Action<SwitchPhase>? PhaseChanged;
    /// <summary>A switch to this desktop was accepted; nothing has changed yet.</summary>
    internal event Action<DesktopProfile>? SwitchStarted;
    internal event Action<SwitchEnd>? SwitchEnded;
    /// <summary>Where the running switch goes. Null when none is running or it leads out of Desky's list.</summary>
    internal DesktopProfile? Destination { get; private set; }

    internal static new App Current => (App)Application.Current;

    internal App(SingleInstance instance, AppCommand command)
    {
        _instance = instance;
        _firstCommand = command;
        DispatcherUnhandledException += OnUnhandled;
        TaskScheduler.UnobservedTaskException += (_, e) => { Services.Log.Write("unobserved", exception: e.Exception.InnerException ?? e.Exception); e.SetObserved(); };
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _theme = new ThemeManager(this);
        _theme.Apply(Appearance.System);
        // A real (never shown) top-level window: message-only windows don't receive the TaskbarCreated broadcast.
        _messages = new HwndSource(new HwndSourceParameters("Desky") { WindowStyle = unchecked((int)0x80000000) /* popup */, ExtendedWindowStyle = 0x80 /* tool window: no taskbar button */, Width = 0, Height = 0 });
        _messages.AddHook(OnWindowMessage);
        _tray = new TrayIcon(_messages.Handle, Services.Executable);
        _tray.Opened += ShowMainWindow;
        _tray.MenuRequested += ShowTrayMenu;
        _hotkeys = new GlobalHotkeys(_messages.Handle);
        _ = _instance.Pipe.ServeAsync(command => Dispatcher.InvokeAsync(() => ExecuteAsync(command)).Task.Unwrap(), _stop.Token);

        try
        {
            var report = await Task.Run(Desktops.StartAsync);
            Desktops.Changed += () => Dispatcher.InvokeAsync(OnDesktopsChanged);
            var issues = report.Recovery.Issues.ToList();
            if (report.SettingsDamaged)
                issues.Insert(0, Issue.Warning("settings.damaged", "Desky's settings file was damaged.", "Desky used its backup where possible. Check your desktops below; your files are not affected."));
            SetIssues(issues, notify: report.Recovery.Status != RecoveryStatus.NothingToDo || report.SettingsDamaged);
        }
        catch (Exception error) when (error is SettingsTooNewException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Services.Log.Write("startup.failed", exception: error);
            var newer = error is SettingsTooNewException;
            MessageDialog.Tell(newer ? "These settings need a newer Desky" : "Desky can't start",
                newer ? "They were saved by a newer version. Install that version to continue. Your desktop hasn't been changed."
                    : "Its settings or the Windows desktop folder can't be read. Restart Windows and try again. Your desktop hasn't been changed.");
            _started.SetResult(false);
            Quit();
            return;
        }

        _updater = new Updater(this);
        _updater.Changed += () => StateChanged?.Invoke();
        if (_updater.Start() is { } updated) SetIssues([.. LastIssues, updated], notify: updated.Severity > IssueSeverity.Success);
        OnDesktopsChanged();
        try { Services.Startup.RefreshPath(); } catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        _driveTimer.Tick += async (_, _) => await CheckDriveAsync();
        _driveTimer.Start();
        _successTimer.Tick += (_, _) => { _successTimer.Stop(); if (LastIssues is [{ Severity: IssueSeverity.Success }]) DismissIssue(LastIssues[0]); };
        _started.SetResult(true);

        await ExecuteAsync(Desktops.Settings.OnboardingCompleted || _firstCommand.Action == AppAction.Background ? _firstCommand : new AppCommand(AppAction.Show));
        await ReloadIfExplorerWasTooEarlyAsync();
    }

    /// <summary>Everything another process or a shortcut can trigger ends up here, on the UI thread.</summary>
    private async Task<bool> ExecuteAsync(AppCommand command)
    {
        if (!await _started.Task) return false;
        switch (command.Action)
        {
            case AppAction.Background: return true;
            case AppAction.Show: ShowMainWindow(); return true;
            case AppAction.QuickSwitch: return await QuickSwitchAsync();
            case AppAction.Switch: return command.ProfileId is { } id && await SwitchAsync(id);
            case AppAction.SwitchToUniversal: return Desktops.Universal is { } universal && await SwitchAsync(universal.Id);
            case AppAction.SwitchToLocal: return await Task.Run(Desktops.FindLocalAsync) is { } local && await SwitchAsync(local.Id);
            case AppAction.PrepareUninstall: return await RunSwitchAsync((_, progress) => Desktops.PrepareUninstallAsync(progress));
            case AppAction.Exit:
                // Leave time to answer the caller before the pipe closes.
                _ = Task.Delay(300).ContinueWith(_ => Dispatcher.InvokeAsync(ExitWhenIdle), TaskScheduler.Default);
                return true;
            default: return false;
        }
    }

    internal async Task<bool> QuickSwitchAsync()
    {
        if (Desktops.QuickSwitchTarget is { } target) return await SwitchAsync(target.Id);
        if (Desktops.Settings.Profiles.Count < 2) ShowMainWindow();
        else OpenMenu(SwitchMenu.Create(this, full: false));
        return true;
    }

    internal Task<bool> SwitchAsync(Guid id) => RunSwitchAsync((allowUnsaved, progress) => Desktops.SwitchToAsync(id, allowUnsaved, progress), Desktops.Settings.Profiles.FirstOrDefault(p => p.Id == id));

    /// <summary>The one path for the window, the tray, shortcuts, jump lists, the right-click menu and the taskbar launcher.</summary>
    private async Task<bool> RunSwitchAsync(Func<bool, IProgress<SwitchPhase>, Task<SwitchResult>> run, DesktopProfile? destination = null, bool allowUnsavedLayout = false)
    {
        if (IsBusy || Updater.IsInstalling) return false;
        IsSwitching = true;
        Destination = destination;
        var end = SwitchEnd.Failed;
        // What went wrong last time would read as if it belonged to this switch.
        LastIssues = [];
        _successTimer.Stop();
        StateChanged?.Invoke();
        if (destination is not null && destination.Id != Desktops.Active?.Id) SwitchStarted?.Invoke(destination);
        try
        {
            var progress = new Progress<SwitchPhase>(phase => PhaseChanged?.Invoke(phase));
            var result = await Task.Run(() => run(allowUnsavedLayout, progress));
            end = result.Status switch
            {
                SwitchStatus.Succeeded or SwitchStatus.AlreadyActive => SwitchEnd.Succeeded,
                SwitchStatus.LayoutNotSaved or SwitchStatus.Busy => SwitchEnd.Cancelled,
                SwitchStatus.RolledBack => SwitchEnd.WentBack,
                _ => SwitchEnd.Failed,
            };
            if (result.Status == SwitchStatus.LayoutNotSaved)
            {
                // The caller, perhaps another process, gets its answer now. The user decides in their own time.
                _asking = true;
                _ = Dispatcher.InvokeAsync(() => AskToSwitchAnywayAsync(result.Issues[0], run, destination));
                return false;
            }
            _desktopAvailable = null;
            // A successful switch is visible on the desktop itself, so only problems get a notification.
            var problems = result.Issues.Any(i => i.Severity > IssueSeverity.Info);
            SetIssues(result.Status == SwitchStatus.Succeeded && !problems ? [Finished(result), .. result.Issues] : result.Issues, notify: !result.IsSuccess || problems);
            return result.IsSuccess;
        }
        catch (Exception e)
        {
            // Nothing may escape here: callers are fire-and-forget. The journal still lets the next switch or start repair the desktop.
            Services.Log.Write("switch.unexpected", exception: e);
            SetIssues([Issue.Error("switch.interrupted", "Something unexpected stopped the switch.", "Restart Desky to repair it. Your files are not affected.")], notify: true);
            return false;
        }
        finally
        {
            IsSwitching = false;
            Destination = null;
            SwitchEnded?.Invoke(end);
            StateChanged?.Invoke();
        }
    }

    private async Task AskToSwitchAnywayAsync(Issue reason, Func<bool, IProgress<SwitchPhase>, Task<SwitchResult>> run, DesktopProfile? destination)
    {
        bool agreed;
        try
        {
            // A dialog that belongs to a minimized window would be invisible.
            var owner = _window is { WindowState: not WindowState.Minimized } ? _window : null;
            agreed = await MessageDialog.AskAsync(owner, "Switch without saving icon positions?",
                $"{reason.Message} If you switch anyway, changes since they were last saved are lost. Your files are not affected.", "Switch anyway");
        }
        finally { _asking = false; }
        if (agreed) _ = RunSwitchAsync(run, destination, allowUnsavedLayout: true);
        else SetIssues([reason], notify: false);
    }

    /// <summary>Says only what was confirmed: icons are mentioned only when each one was checked.</summary>
    private Issue Finished(SwitchResult result) => Issue.Success("switch.done", $"Now showing {Desktops.Active?.Name ?? "your desktop"}.", result.IconsInPlace switch
    {
        null => null,
        1 => "1 icon is back in place.",
        var count => $"{count} icons are back in place.",
    });

    internal async Task SaveLayoutNowAsync()
    {
        Issue? problem = Issue.Warning("layout.not-saved", "Icon positions weren't saved.", "Try again in a moment.");
        await TryAsync(async () => { problem = await Desktops.SaveLayoutAsync(); return true; });
        SetIssues([problem ?? Issue.Success("layout.saved", "Icon positions saved.")], notify: false);
    }

    internal async Task RestoreLayoutNowAsync()
    {
        LayoutRestoreResult? result = null;
        await TryAsync(async () => { result = await Desktops.RestoreLayoutAsync(); return true; });
        SetIssues([result switch
        {
            null => Issue.Warning("layout.restore", "Icon positions couldn't be restored.", "Try again in a moment."),
            { Status: LayoutRestoreStatus.NothingSaved } => Issue.Info("layout.none", "No icon positions are saved for this desktop yet."),
            { Status: LayoutRestoreStatus.IconsHidden } => Issue.Info("layout.hidden", "Desktop icons are hidden.", "Turn on Show desktop icons in the desktop's View menu first."),
            _ => SwitchEngine.Describe(result) ?? Issue.Success("layout.restored", "Icon positions restored."),
        }], notify: false);
    }

    /// <summary>Applies settings that live outside the settings file: shortcuts, jump lists, the right-click menu, tray tooltip.</summary>
    private void OnDesktopsChanged()
    {
        if (_exiting) return;
        var settings = Desktops.Settings;
        Motion.Reduce = settings.ReduceMotion;
        _theme.Apply(settings.Appearance);
        var wanted = settings.Profiles.Where(p => p.Hotkey is not null).Select(p => (Key: p.Hotkey!, Profile: (Guid?)p.Id)).ToList();
        if (settings.QuickSwitchHotkey is { } quick) wanted.Insert(0, (quick, null));
        if (!wanted.SequenceEqual(_registered))
        {
            _registered = wanted;
            RefusedHotkeys = _hotkeys.Replace(wanted.Select(w => (w.Key, (Action)(() => _ = w.Profile is { } id ? SwitchAsync(id) : QuickSwitchAsync()))).ToList());
        }
        _tray.SetTip(Desktops.Active is { } active ? $"Desky: {active.Name}" : "Desky");
        Services.JumpLists.Update(settings.Profiles);
        Services.ShellMenu.Update(ShowsContextMenu ? ShellMenu.For(settings, Desktops.Active?.Id, Desktops.CurrentPath) : null);
        StateChanged?.Invoke();
    }

    internal bool ShowsContextMenu => Desktops.Settings.ContextMenu ?? Updater.IsInstalled;

    internal void ShowMainWindow()
    {
        if (_window is null)
        {
            _window = new MainWindow(this);
            _window.Closed += (_, _) => OnWindowClosed();
        }
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    private void OnWindowClosed()
    {
        _window = null;
        if (_exiting) return;
        if (Desktops.Settings is { OnboardingCompleted: true, TrayHintShown: false })
        {
            _tray.Notify("Desky is still running", "Find it next to the clock. Right-click its icon to switch desktops or exit.", warning: false);
            TrySave(s => s with { TrayHintShown = true });
        }
        // From here on Desky is a small background helper again; hand the window's memory back.
        Dispatcher.InvokeAsync(() => { if (_window is null) GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true); }, DispatcherPriority.ApplicationIdle);
    }

    /// <summary>For changes that must not bother the user when they can't be saved.</summary>
    internal void TrySave(Func<DeskySettings, DeskySettings> change)
    {
        try { Desktops.Update(change); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Services.Log.Write("settings.save-failed", exception: e); }
    }

    internal void PauseHotkeys(bool pause) { if (!_exiting) _hotkeys.Pause(pause); }

    internal void ShowSettings() { ShowMainWindow(); _window!.ShowSettings(); }

    internal void ShowUpdate() { ShowMainWindow(); _window!.ShowSettings(SettingsPage.Section.Updates); }

    internal void NotifyUpdate(string version)
    {
        if (_window is not { IsActive: true }) _tray.Notify("Desky", $"Desky {version} is available. Open Desky to see what's new.", warning: false);
    }

    private void ShowTrayMenu() => OpenMenu(SwitchMenu.Create(this, full: true));

    private void OpenMenu(System.Windows.Controls.ContextMenu menu)
    {
        _tray.TakeForeground();
        menu.IsOpen = true;
    }

    internal void SetIssues(IReadOnlyList<Issue> issues, bool notify)
    {
        LastIssues = issues;
        _successTimer.Stop();
        if (issues is [{ Severity: IssueSeverity.Success }]) _successTimer.Start();
        // Don't duplicate what the open window already shows.
        if (notify && _window is not { IsActive: true } && issues.MaxBy(i => i.Severity) is { } worst)
            _tray.Notify("Desky", worst.Suggestion is null ? worst.Message : $"{worst.Message} {worst.Suggestion}", worst.Severity > IssueSeverity.Info);
        StateChanged?.Invoke();
    }

    internal void DismissIssue(Issue issue)
    {
        LastIssues = LastIssues.Where(i => i != issue).ToList();
        StateChanged?.Invoke();
    }

    // ---- Background work: only the availability of the current folder. Icon positions are never read here. ----

    /// <summary>Cloud and network drives come and go. When the folder returns, Explorer needs a nudge to show it again.</summary>
    private async Task CheckDriveAsync()
    {
        if (IsSwitching) return;
        _driveTimer.Stop();
        try
        {
            var path = Desktops.CurrentPath;
            var available = await Desktops.ExistsAsync(path);
            if (IsSwitching || path != Desktops.CurrentPath) return;
            var before = _desktopAvailable;
            _desktopAvailable = available;
            if (before == false && available) SetIssues(await Task.Run(Desktops.ReloadAsync), notify: true);
            else if (before == true && !available)
                SetIssues([OfflineIssue], notify: true);
            else if (before != available) StateChanged?.Invoke();
        }
        catch (Exception e) { Services.Log.Write("drive-check.failed", exception: e); }
        finally
        {
            // Poll quickly only while waiting for a missing drive.
            _driveTimer.Interval = TimeSpan.FromSeconds(_desktopAvailable == false ? 5 : 30);
            if (!_exiting) _driveTimer.Start();
        }
    }

    /// <summary>At sign-in Explorer can start before a cloud drive is mounted, and then shows an empty desktop.</summary>
    private async Task ReloadIfExplorerWasTooEarlyAsync()
    {
        if (!(await Desktops.ProbeAsync(Desktops.CurrentPath)).IsAvailable) { _desktopAvailable = false; StateChanged?.Invoke(); return; }
        var showing = true;
        await TryAsync(async () => showing = await Desktops.IsShowingAsync());
        if (showing || IsSwitching) return;
        var issues = await Task.Run(Desktops.ReloadAsync);
        SetIssues([.. LastIssues.Where(i => i.Code.StartsWith("update.", StringComparison.Ordinal)), .. issues], notify: true);
    }

    /// <summary>Failures here are logged and otherwise ignored: the user didn't ask for anything.</summary>
    private async Task<bool> TryAsync(Func<Task<bool>> work)
    {
        try { return await Task.Run(work); }
        catch (Exception e)
        {
            Services.Log.Write("background.failed", exception: e);
            return false;
        }
    }

    // ---- Shutdown ----

    internal async void ExitWhenIdle()
    {
        while (IsSwitching) await Task.Delay(100);
        Quit();
    }

    private void Quit()
    {
        if (_exiting) return;
        _exiting = true;
        _driveTimer.Stop();
        _successTimer.Stop();
        _updater?.Dispose();
        _theme.Dispose();
        _stop.Cancel();
        _hotkeys.Dispose();
        _tray.Dispose();
        _messages.Dispose();
        Services.Dispose();
        Shutdown();
    }

    private IntPtr OnWindowMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == GlobalHotkeys.WM_HOTKEY) { _hotkeys.Handle(wParam.ToInt32()); handled = true; }
        else if (_tray?.HandleMessage(message, lParam) == true) handled = true;
        return IntPtr.Zero;
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Services.Log.Write("unhandled", exception: e.Exception);
        MessageBox.Show("Desky ran into an unexpected problem and has to close. If a switch was in progress, Desky repairs it at the next start. Your files are not affected.",
            "Desky", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
