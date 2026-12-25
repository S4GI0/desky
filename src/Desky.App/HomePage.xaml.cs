using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Desky.App.Controls;
using Desky.Core;
using Desky.Core.FileSystem;
using Desky.Core.Layout;
using Desky.Core.Profiles;
using Desky.Core.Switching;
using Desky.Windows;

namespace Desky.App;

internal sealed record ProfileRow(DesktopProfile Profile, bool IsActive, bool IsUniversal, bool CanSwitch, DirectoryAvailability Availability, IconLayout? Preview)
{
    public string Name => Profile.Name;
    public string Path => Profile.Path;
    public string SwitchName => $"Switch to {Name}";
    public string LocateName => $"Locate the folder of {Name}";
    public string MoreName => $"More options for {Name}";
    public bool CanLocate => Availability == DirectoryAvailability.Missing;
    public string? Status => Availability switch
    {
        DirectoryAvailability.Available => null,
        DirectoryAvailability.DriveUnavailable => "Drive not connected",
        DirectoryAvailability.Missing => "Folder not found",
        DirectoryAvailability.AccessDenied => "No permission to open this folder",
        DirectoryAvailability.TimedOut => "Not responding",
        _ => "Not available",
    };
}

public partial class HomePage : UserControl
{
    private readonly App _app;
    private readonly MainWindow _window;
    private readonly HashSet<Issue> _dismissed = [];
    private IReadOnlyList<Issue> _compatibility = [];
    private Dictionary<Guid, DirectoryAvailability> _availability = [];
    private Dictionary<Guid, IconLayout?> _previews = [];
    private List<ProfileRow> _rows = [];
    private bool _inspecting;
    private bool _wasAvailable = true;

    internal HomePage(App app, MainWindow window)
    {
        _app = app;
        _window = window;
        InitializeComponent();
        Desktops.SwitchRequested = row => _ = _app.SwitchAsync(row.Profile.Id);
        Desktops.LocateRequested = row => _ = EditAsync(row.Profile);
        Desktops.MoreRequested = ShowMore;
        LoadPreviews();
        Loaded += async (_, _) =>
        {
            _app.StateChanged += OnStateChanged;
            _app.PhaseChanged += Hero.Step;
            _app.SwitchStarted += OnSwitchStarted;
            _app.SwitchEnded += OnSwitchEnded;
            // Folders may have come or gone while another window was in front.
            _window.Activated += OnActivated;
            LoadPreviews();
            // A switch may have started or ended while another page was open.
            if (_app is { IsSwitching: true, Destination: { } destination }) OnSwitchStarted(destination);
            Refresh();
            await InspectAsync();
        };
        Unloaded += (_, _) =>
        {
            _app.StateChanged -= OnStateChanged;
            _app.PhaseChanged -= Hero.Step;
            _app.SwitchStarted -= OnSwitchStarted;
            _app.SwitchEnded -= OnSwitchEnded;
            _window.Activated -= OnActivated;
            Desktops.Aim(null);
            Hero.Forget();
        };
        Refresh();
    }

    private async void OnActivated(object? sender, EventArgs e) => await InspectAsync();

    private void OnStateChanged()
    {
        if (!_app.IsSwitching) LoadPreviews();
        Refresh();
        if (_app.IsDesktopAvailable == _wasAvailable) return;
        // A drive came or went: the notes in the rows are out of date too.
        _wasAvailable = _app.IsDesktopAvailable;
        _ = InspectAsync();
    }

    // The picture reacts to the click at once and follows the reports of the switch from then on.
    private void OnSwitchStarted(DesktopProfile destination)
    {
        Hero.Begin(_app.Desktops.Active?.Name ?? "Another folder", destination.Name, _previews.GetValueOrDefault(destination.Id));
        Desktops.Aim(destination.Id);
    }

    private void OnSwitchEnded(SwitchEnd end)
    {
        LoadPreviews();
        var active = _app.Desktops.Active;
        Desktops.Aim(null);
        Hero.End(end, active?.Name ?? "Another folder", _app.Desktops.CurrentPath, active is null ? null : _previews.GetValueOrDefault(active.Id));
    }

    private void LoadPreviews()
    {
        foreach (var profile in _app.Desktops.Settings.Profiles)
        {
            var layout = _app.Desktops.Preview(profile.Id);
            // Keep the old object when nothing changed, so the row counts as unchanged.
            if (!_previews.TryGetValue(profile.Id, out var known) || known?.CapturedAt != layout?.CapturedAt) _previews[profile.Id] = layout;
        }
    }

    private void Refresh()
    {
        var desktops = _app.Desktops;
        var profiles = desktops.Settings.Profiles;
        var active = desktops.Active;
        var idle = !_app.IsSwitching;
        Hero.Rested(active?.Name ?? "Another folder", desktops.CurrentPath, active is null ? null : _previews.GetValueOrDefault(active.Id), desktops.QuickSwitchTarget?.Name, idle);
        Hero.ShowQuickButton(profiles.Count > 1);
        _rows = profiles.Select(p => new ProfileRow(p, p.Id == active?.Id, p.Id == desktops.Universal?.Id, idle, _availability.GetValueOrDefault(p.Id, DirectoryAvailability.Available), _previews.GetValueOrDefault(p.Id))).ToList();
        Desktops.Show(_rows);
        AddButton.IsEnabled = idle;
        SyncNote.IsOpen = desktops.Universal is not null;
        ShowIssues(active);
    }

    private void ShowIssues(DesktopProfile? active)
    {
        var rows = _app.LastIssues.Select(i => WithAction(i, () => _app.DismissIssue(i))).ToList();
        if (!_app.IsDesktopAvailable && rows.All(r => r.Issue.Code != "desktop.offline"))
            rows.Add(WithAction(App.OfflineIssue, null));
        if (active is null)
            rows.Add(WithAction(Issue.Info("desktop.unknown", "Windows is showing a folder that isn't one of your desktops.", "Switch to one of them, or add this folder too."), null));
        if (_app.Updater is { State: UpdateState.Available, Update.Manifest.Version: var version })
            rows.Add(WithAction(Issue.Info("update.available", $"Desky {version} is available."), null));
        if (_app.RefusedHotkeys.Count > 0)
            rows.Add(WithAction(Issue.Warning("hotkey.taken", $"{string.Join(", ", _app.RefusedHotkeys)} is already used by another app.", "Choose a different shortcut."), null));
        foreach (var issue in _compatibility.Where(i => !_dismissed.Contains(i)))
            rows.Add(WithAction(issue, issue.Severity == IssueSeverity.Error ? null : () => { _dismissed.Add(issue); Refresh(); }));
        Issues.Show(rows.DistinctBy(r => r.Issue.Code).ToList());
    }

    /// <summary>Every problem that Desky can help with gets a button for the next step.</summary>
    private IssueRow WithAction(Issue issue, Action? dismiss) => issue.Code switch
    {
        "layout.restore" or "layout.incomplete" => new(issue, "Restore icon positions", () => _ = _app.RestoreLayoutNowAsync(), dismiss),
        "desktop.unknown" => new(issue, "Add it…", () => _ = EditAsync(null, _app.Desktops.CurrentPath), dismiss),
        "update.available" => new(issue, "View update", _app.ShowUpdate, dismiss),
        "hotkey.taken" => new(issue, "Settings", () => _window.ShowSettings(SettingsPage.Section.Switching), dismiss),
        _ => new(issue, Dismiss: dismiss),
    };

    /// <summary>Slow checks (drives, policies) run after the page is visible.</summary>
    private async Task InspectAsync()
    {
        if (_inspecting) return;
        _inspecting = true;
        try
        {
            var preDesky = _app.Desktops.PreDesky.Path;
            _compatibility = await Task.Run(() => CompatibilityInspector.Inspect(preDesky));
            var probes = await Task.WhenAll(_app.Desktops.Settings.Profiles.Select(async p => (p.Id, (await _app.Desktops.ProbeAsync(p.Path)).Availability)));
            _availability = probes.ToDictionary(p => p.Id, p => p.Availability);
            Refresh();
        }
        catch (Exception e) { _app.Services.Log.Write("inspect.failed", exception: e); }
        finally { _inspecting = false; }
    }

    private void OnQuickSwitch(object sender, RoutedEventArgs e) => _ = _app.QuickSwitchAsync();
    private async void OnAdd(object sender, RoutedEventArgs e) => await EditAsync(null);

    private async Task EditAsync(DesktopProfile? profile, string? path = null)
    {
        if (await _window.ShowSheetAsync(new ProfileDialog(_app, profile, path))) await InspectAsync();
    }

    private void ShowMore(ProfileRow row, UIElement button)
    {
        var profile = row.Profile;
        var profiles = _app.Desktops.Settings.Profiles;
        var index = profiles.ToList().FindIndex(p => p.Id == profile.Id);
        var idle = !_app.IsSwitching;
        var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom, UseLayoutRounding = true };
        void Add(string text, Action action, bool enabled = true)
        {
            var item = SwitchMenu.Item(text, action);
            item.IsEnabled = enabled;
            menu.Items.Add(item);
        }
        Add("Edit…", () => _ = EditAsync(profile), idle);
        if (row.IsUniversal) Add("Make it a local desktop", () => SetUniversal(profile, false), idle);
        else Add("Use as Universal Desktop", () => SetUniversal(profile, true), idle);
        Add("Open folder", () => OpenFolder(profile.Path));
        if (row.IsActive)
        {
            Add("Save icon positions", () => _ = _app.SaveLayoutNowAsync(), idle);
            Add("Restore icon positions", () => _ = _app.RestoreLayoutNowAsync(), idle);
        }
        menu.Items.Add(new Separator());
        Add("Move up", () => Try(() => { _app.Desktops.MoveProfile(profile.Id, -1); return null; }), idle && index > 0);
        Add("Move down", () => Try(() => { _app.Desktops.MoveProfile(profile.Id, 1); return null; }), idle && index < profiles.Count - 1);
        Add("Remove from Desky…", () => _ = RemoveAsync(profile), idle && !row.IsActive);
        menu.IsOpen = true;
    }

    /// <summary>Only the role moves. Whether the folder reaches other devices is up to a sync app, so say so if none was found for it.</summary>
    private async void SetUniversal(DesktopProfile profile, bool universal)
    {
        Try(() => { _app.Desktops.SetUniversal(profile.Id, universal); return null; });
        if (!universal || _app.Desktops.Universal is not { } now || now.Id != profile.Id) return;
        var found = await Task.Run(ProviderDiscovery.Find);
        if (_app.Desktops.Universal?.Id != now.Id || found.Any(f => PathRules.AreSame(now.Path, f.Path) || PathRules.IsInside(now.Path, f.Path))) return;
        _app.SetIssues([Issue.Info("universal.unsynced", $"Desky found no sync app for the folder of “{now.Name}”.", "To see it on your other devices, add the folder to an app such as Google Drive or OneDrive. Desky moves no files.")], notify: false);
    }

    private void OpenFolder(string path)
    {
        // The probe has a time limit; Directory.Exists on a dead network drive hasn't.
        if (_availability.GetValueOrDefault(_rows.FirstOrDefault(r => r.Path == path)?.Profile.Id ?? default) != DirectoryAvailability.Available)
        {
            _app.SetIssues([Issue.Warning("path.missing", "This folder isn't available right now.", path)], notify: false);
            return;
        }
        FolderWindow.Open(path);
    }

    private async Task RemoveAsync(DesktopProfile profile)
    {
        if (await MessageDialog.AskAsync(_window, $"Remove “{profile.Name}” from Desky?",
                "The folder and its files stay where they are. Only Desky's saved icon positions for it are deleted.", "Remove", profile.Path))
            Try(() => _app.Desktops.RemoveProfile(profile.Id));
    }

    private void Try(Func<Issue?> change)
    {
        Issue? error;
        try { error = change(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _app.Services.Log.Write("settings.save-failed", exception: e);
            error = Issue.Error("settings.save", "Desky couldn't save this change.", "Check that your disk isn't full, then try again.");
        }
        if (error is not null) _app.SetIssues([error], notify: false);
    }
}
