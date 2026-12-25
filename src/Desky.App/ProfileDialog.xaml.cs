using System.IO;
using System.Windows;
using Desky.App.Theme;
using Desky.Core;
using Desky.Core.Profiles;
using Microsoft.Win32;

namespace Desky.App;

public partial class ProfileDialog : Sheet
{
    private readonly App _app;
    private readonly DesktopProfile? _existing;
    /// <summary>A new desktop picks its place from the list of sync apps; an existing or already known folder is a plain path.</summary>
    private readonly bool _pick;

    internal ProfileDialog(App app, DesktopProfile? existing, string? path = null)
    {
        _app = app;
        _existing = existing;
        _pick = existing is null && path is null;
        InitializeComponent();
        Title = Heading.Text = existing is null ? "Add desktop" : "Edit desktop";
        SaveButton.Content = existing is null ? "Add" : "Save";
        PickerPart.Visibility = _pick ? Visibility.Visible : Visibility.Collapsed;
        PathPart.Visibility = _pick ? Visibility.Collapsed : Visibility.Visible;
        UniversalBox.IsChecked = existing is not null && existing.Id == app.Desktops.Universal?.Id;
        NameBox.Text = existing?.Name ?? ProfileManager.FreeName(app.Desktops.Settings, path is null ? DesktopService.LocalName : Path.GetFileName(path));
        UniversalBox.Click += async (_, _) => await OnRoleAsync();
        DescribeRole();
        PathBox.Text = existing?.Path ?? path ?? "";
        KeyBox.Hotkey = existing?.Hotkey;
        RingBox.IsChecked = existing?.InQuickSwitch ?? true;
        var active = existing is not null && existing.Id == app.Desktops.Active?.Id;
        if (active || path is not null)
        {
            PathBox.IsReadOnly = true;
            BrowseButton.IsEnabled = false;
            PathNote.Text = active ? "This desktop is in use. Switch to another one to change its folder." : "This is the folder Windows is using now.";
        }
        if (_pick)
        {
            NameBox.TextChanged += (_, _) => Picker.DesktopName = NameBox.Text;
            Picker.DesktopName = NameBox.Text;
            Picker.IsLocal = true;
            Picker.CurrentDesktop = app.Desktops.CurrentPath;
        }
        Loaded += async (_, _) =>
        {
            NameBox.Focus();
            NameBox.SelectAll();
            if (_pick) await Picker.FindAsync();
        };
    }

    /// <summary>Desky's own names follow the role; a name the user typed stays.</summary>
    private async Task OnRoleAsync()
    {
        var universal = UniversalBox.IsChecked == true;
        if (universal && ProfileManager.IsDefaultLocalName(NameBox.Text)) NameBox.Text = DesktopService.UniversalName;
        else if (!universal && NameBox.Text == DesktopService.UniversalName) NameBox.Text = ProfileManager.FreeName(_app.Desktops.Settings, DesktopService.LocalName, _existing?.Id);
        DescribeRole();
        if (!_pick) return;
        Picker.IsLocal = !universal;
        await Picker.FindAsync();
    }

    private void DescribeRole()
    {
        var holder = _app.Desktops.Universal is { } u && u.Id != _existing?.Id ? u.Name : null;
        UniversalNote.Text = UniversalBox.IsChecked != true ? "Off: this desktop is for this PC only."
            : holder is null ? "The one for all your devices. An app of your choice has to sync its folder."
            : $"The one for all your devices. “{holder}” has this role now and becomes a local desktop. No files are moved.";
    }

    private void OnCancel(object sender, RoutedEventArgs e) => Close(false);

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose a desktop folder" };
        var start = PathBox.Text;
        while (!string.IsNullOrEmpty(start) && !Directory.Exists(start)) start = Path.GetDirectoryName(start);
        if (!string.IsNullOrEmpty(start)) dialog.InitialDirectory = start;
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) PathBox.Text = dialog.FolderName;
    }

    private async void OnSave(object sender, RoutedEventArgs e)
    {
        SaveButton.IsEnabled = false;
        try
        {
            if (_pick && !await Picker.ValidateAsync(_app.Desktops)) { Motion.Shake(SaveButton); return; }
            if (await SaveAsync() is not { } error) { Close(true); return; }
            Problems.Show(error);
            Motion.Shake(SaveButton);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _app.Services.Log.Write("profile.save-failed", exception: error);
            Problems.Show(Issue.Error("settings.save", "Desky couldn't save this desktop.", "Check that you can create files in that folder and that your disk isn't full, then try again."));
        }
        finally { SaveButton.IsEnabled = true; }
        _ = Dispatcher.InvokeAsync(Scroller.ScrollToEnd, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private async Task<Issue?> SaveAsync()
    {
        var desktops = _app.Desktops;
        var (ring, universal) = (RingBox.IsChecked == true, UniversalBox.IsChecked == true);
        if (_existing is not null)
            return await desktops.UpdateProfileAsync(_existing with { Name = NameBox.Text, Path = PathBox.Text, Hotkey = KeyBox.Hotkey, InQuickSwitch = ring }, universal);

        return _pick ? await AddAsync(desktops, NameBox.Text, Picker.SelectedPath!, KeyBox.Hotkey, ring, universal) : (await desktops.AddProfileAsync(NameBox.Text, PathBox.Text, KeyBox.Hotkey, ring, universal)).Error;
    }

    /// <summary>Creates the folder if needed. If the desktop can't be added, an empty folder made here is removed again.</summary>
    internal static async Task<Issue?> AddAsync(DesktopService desktops, string name, string path, Hotkey? hotkey = null, bool inQuickSwitch = true, bool universal = false)
    {
        var created = !Directory.Exists(path);
        if (created) Directory.CreateDirectory(path);
        var error = (await desktops.AddProfileAsync(name, path, hotkey, inQuickSwitch, universal)).Error;
        // Directory.Delete without "recursive" refuses to delete anything that has contents.
        if (error is not null && created) try { Directory.Delete(path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return error;
    }
}
