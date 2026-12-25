using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using Desky.App.Controls;
using Desky.App.Theme;
using Desky.Core.Updates;

namespace Desky.App;

public partial class UpdatePage : UserControl
{
    private readonly App _app;
    private readonly Updater _updater;
    private UpdateManifest? _shownNotes;

    internal UpdatePage(App app)
    {
        (_app, _updater) = (app, app.Updater);
        InitializeComponent();
        Refresh();
        Loaded += (_, _) => { _updater.Changed += Refresh; Refresh(); };
        Unloaded += (_, _) => _updater.Changed -= Refresh;
    }

    private void Refresh()
    {
        var state = _updater.State;
        var update = _updater.Update;
        var status = state switch
        {
            UpdateState.Checking => "Looking for updates…",
            UpdateState.UpToDate => "You have the latest version",
            UpdateState.Available => $"Desky {update!.Manifest.Version} is available",
            UpdateState.Downloading => $"Downloading Desky {update!.Manifest.Version}…",
            UpdateState.Installing => $"Installing Desky {update!.Manifest.Version}…",
            _ => $"Desky {Services.Version}",
        };
        var announce = IsLoaded && StatusText.Text != status;
        StatusText.Text = status;
        if (announce) UIElementAutomationPeer.CreatePeerForElement(StatusText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        DetailText.Text = state switch
        {
            UpdateState.Available => $"Released {update!.Manifest.Published.ToLocalTime():d}. You have {Services.Version}.",
            UpdateState.Downloading => $"{_updater.Progress * update!.Package.Size / 1048576:0} of {update.Package.Size / 1048576.0:0} MB",
            UpdateState.Installing => "Desky closes and starts again.",
            UpdateState.UpToDate => $"Desky {Services.Version}",
            _ => _app.Desktops.Settings.LastUpdateCheck is { } last ? $"Last checked {last.ToLocalTime():g}" : "Checking asks GitHub for the list of Desky releases.",
        };
        Issues.Show(_updater.Problem is { } problem ? [new IssueRow(problem)] : []);
        Motion.Show(CheckButton, state is UpdateState.Idle or UpdateState.UpToDate or UpdateState.Checking);
        CheckButton.IsEnabled = state != UpdateState.Checking && _updater.IsConfigured;
        AutomaticBox.IsEnabled = _updater.IsConfigured;
        AutomaticBox.IsChecked = _app.Desktops.Settings.CheckForUpdates;
        if (!_updater.IsConfigured) DetailText.Text = "This build can't check for updates. It was made without an update source.";

        // A download has a known size and shows its true share. Checking and installing don't, so they only show that something is going on.
        var working = state is UpdateState.Checking or UpdateState.Downloading or UpdateState.Installing;
        ProgressPart.IsOpen = working;
        Progress.IsBusy = state is UpdateState.Checking or UpdateState.Installing;
        if (working) Progress.Fill(state == UpdateState.Downloading ? _updater.Progress : 0, animate: state == UpdateState.Downloading);

        InstallPart.IsOpen = update is not null && state is not UpdateState.Checking;
        Motion.Show(CancelButton, state == UpdateState.Downloading);
        Motion.Show(InstallButton, state != UpdateState.Downloading);
        InstallButton.IsEnabled = state == UpdateState.Available;
        InstallButton.Content = _updater.IsInstalled ? "Update now" : "Open release page";
        FooterText.Text = _updater.IsInstalled
            ? "Desky restarts once. Your desktops, settings, shortcuts and icon positions stay as they are."
            : "This is a portable copy. Download the new zip, exit Desky and replace its files. Your settings stay as they are.";

        if (update is not null && _shownNotes != update.Manifest) ShowNotes(_shownNotes = update.Manifest);
        NotesPanel.IsOpen = update is not null;
    }

    /// <summary>Shows the small part of Markdown that the changelog uses, as plain text. Links stay text.</summary>
    private void ShowNotes(UpdateManifest manifest)
    {
        Notes.Children.Clear();
        // Lines that continue a paragraph or list item belong to the line before.
        var text = Regex.Replace(manifest.Notes.Replace("\r", ""), @"(?<=\S)\n[ \t]*(?![-*#\s])", " ");
        foreach (var line in text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var plain = Regex.Replace(line, @"\*\*|`|\[([^\]]*)\]\([^)]*\)", "$1");
            if (plain.StartsWith('#')) Notes.Children.Add(new TextBlock { Text = plain.TrimStart('#', ' '), Style = (Style)FindResource("Body"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 4) });
            else if (plain.StartsWith("- ", StringComparison.Ordinal) || plain.StartsWith("* ", StringComparison.Ordinal))
            {
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
                row.Children.Add(new TextBlock { Text = "•", Style = (Style)FindResource("Body"), Width = 16 });
                row.Children.Add(new TextBlock { Text = plain[2..], Style = (Style)FindResource("Body") });
                Notes.Children.Add(row);
            }
            else Notes.Children.Add(new TextBlock { Text = plain, Style = (Style)FindResource("Body"), Margin = new Thickness(0, 0, 0, 8) });
        }
    }

    private void OnAutomatic(object sender, RoutedEventArgs e)
    {
        var on = AutomaticBox.IsChecked == true;
        _app.TrySave(s => s with { CheckForUpdates = on });
        AutomaticBox.IsChecked = _app.Desktops.Settings.CheckForUpdates;
    }

    private void OnCheck(object sender, RoutedEventArgs e) => _ = _updater.CheckAsync();
    private void OnCancel(object sender, RoutedEventArgs e) => _updater.CancelDownload();
    private void OnInstall(object sender, RoutedEventArgs e) { if (_updater.IsInstalled) _ = _updater.InstallAsync(); else _updater.OpenReleasePage(); }
}
