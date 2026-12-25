using System.IO;
using System.Windows;
using System.Windows.Controls;
using Desky.App.Controls;
using Desky.Core;
using Desky.Core.Profiles;
using Desky.Core.Storage;
using Desky.Windows;
using Microsoft.Win32;

namespace Desky.App;

public partial class SettingsPage : UserControl
{
    internal enum Section { General, Switching, Icons, Updates, Advanced }

    private readonly App _app;
    private bool _loading = true;

    internal SettingsPage(App app)
    {
        _app = app;
        InitializeComponent();
        UpdateHost.Content = new UpdatePage(app);
        Load();
        ModeBox.SelectionChanged += (_, _) => Save();
        AppearanceBox.SelectionChanged += (_, _) => Save();
        KeyBox.HotkeyChanged += Save;
        foreach (var box in new[] { StartupBox, RestartBox, MotionBox, MenuBox }) box.Click += (_, _) => Save();
        Sections.SelectionChanged += (_, _) => Open((Section)Sections.SelectedIndex);
        Sections.SelectedIndex = 0;
        Loaded += (_, _) => { _app.StateChanged += ShowState; Load(); ShowState(); };
        Unloaded += (_, _) => _app.StateChanged -= ShowState;
    }

    internal void Show(Section section) => Sections.SelectedIndex = (int)section;

    private void Open(Section section)
    {
        var page = Pages.Children[(int)section];
        Pages.Show(page, Pages.Current is { } old && Pages.Children.IndexOf(old) > (int)section ? -1 : 1);
        Scroller.ScrollToTop();
    }

    /// <summary>Results of actions started here (or meanwhile from the tray) appear here too.</summary>
    private void ShowState()
    {
        SaveLayoutButton.IsEnabled = RestoreLayoutButton.IsEnabled = !_app.IsSwitching;
        MotionNote.Text = SystemParameters.ClientAreaAnimation ? "Replaces movement with short fades." : "Animation effects are off in Windows, so Desky doesn't move either.";
        ShowIssues(_app.LastIssues.Select(i => new IssueRow(i, Dismiss: () => _app.DismissIssue(i))).ToList());
    }

    private void ShowIssues(IReadOnlyList<IssueRow> rows)
    {
        Issues.Show(rows);
        if (rows.Count > 0) Scroller.ScrollToTop();
    }

    private void Load()
    {
        _loading = true;
        var settings = _app.Desktops.Settings;
        ModeBox.SelectedIndex = (int)settings.QuickSwitchMode;
        AppearanceBox.SelectedIndex = (int)settings.Appearance;
        KeyBox.Hotkey = settings.QuickSwitchHotkey;
        RestartBox.IsChecked = settings.AllowExplorerRestart;
        MotionBox.IsChecked = settings.ReduceMotion;
        StartupBox.IsChecked = _app.Services.Startup.IsEnabled;
        MenuBox.IsChecked = _app.ShowsContextMenu;
        MenuNote.Text = "Switch from the menu of the desktop, and of Desktop in File Explorer."
            + (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) ? " On Windows 11 it is under “Show more options”." : "")
            + (_app.Updater.IsInstalled ? "" : " Turn this off before you delete this portable copy.");
        _loading = false;
    }

    /// <summary>Changes apply immediately, as in Windows Settings.</summary>
    private void Save()
    {
        if (_loading) return;
        if (_app.LastIssues.Count > 0) _app.SetIssues([], notify: false);
        try
        {
            if (KeyBox.Hotkey is { } key && _app.Desktops.Settings.Profiles.FirstOrDefault(p => p.Hotkey == key) is { } owner)
            {
                Show(Issue.Error("hotkey.used", $"{key} already switches to \"{owner.Name}\".", "Pick another shortcut."));
                Load();
                return;
            }
            _app.Services.Startup.IsEnabled = StartupBox.IsChecked == true;
            var menu = MenuBox.IsChecked == true;
            bool? changed = menu == _app.ShowsContextMenu ? _app.Desktops.Settings.ContextMenu : menu;
            _app.Desktops.Update(s => s with
            {
                ContextMenu = changed,
                QuickSwitchMode = (QuickSwitchMode)ModeBox.SelectedIndex,
                Appearance = (Appearance)AppearanceBox.SelectedIndex,
                QuickSwitchHotkey = KeyBox.Hotkey,
                ReduceMotion = MotionBox.IsChecked == true,
                AllowExplorerRestart = RestartBox.IsChecked == true,
            });
            Dispatcher.InvokeAsync(() =>
            {
                if (KeyBox.Hotkey is { } k && _app.RefusedHotkeys.Contains(k))
                    Show(Issue.Warning("hotkey.taken", $"{k} is already used by another app.", "Pick a different shortcut."));
            });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Show(Issue.Error("settings.save", "Desky couldn't save this change.", "Check that your disk isn't full, then try again."));
            Load();
        }
    }

    private void Show(Issue issue) => _app.SetIssues([issue], notify: false);

    private void OnSaveLayout(object sender, RoutedEventArgs e) => _ = _app.SaveLayoutNowAsync();
    private void OnRestoreLayout(object sender, RoutedEventArgs e) => _ = _app.RestoreLayoutNowAsync();

    private void OnCreateLauncher(object sender, RoutedEventArgs e) => Show(QuickSwitchLauncher.Create(_app)
        ?? Issue.Success("launcher.created", "“Desky Quick Switch” is in your Start menu.", "Right-click it there and choose Pin to taskbar."));

    private void OnExport(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Title = "Export diagnostic report", FileName = "desky-report.txt", Filter = "Text file|*.txt", DefaultExt = ".txt" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            File.WriteAllText(dialog.FileName, _app.Services.BuildDiagnostics());
            Show(Issue.Success("report.saved", "Report saved.", "Read it before you share it."));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Show(Issue.Error("report.failed", "The report couldn't be saved there.", "Choose another folder."));
        }
    }

    private void OnOpenData(object sender, RoutedEventArgs e)
    {
        FolderWindow.Open(AppPaths.Default().Root);
    }
}

internal static class QuickSwitchLauncher
{
    public static Issue? Create(App app)
    {
        try { ShellLinks.CreateQuickSwitchShortcut(Services.Executable); return null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            app.Services.Log.Write("launcher.failed", exception: e);
            return Issue.Error("launcher.failed", "The launcher couldn't be added to the Start menu.", "Check that you're allowed to change your Start menu folder.");
        }
    }
}
