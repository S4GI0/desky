using System.Windows;
using System.Windows.Controls;
using Desky.Core;
using Desky.Core.FileSystem;
using Desky.Core.Providers;

namespace Desky.App.Controls;

/// <summary>
/// One setup page: gives a folder to one desktop. The folder Windows shows now is offered on every page and assigned on none,
/// so users decide. Nothing here switches desktops, creates folders or changes a sync app.
/// </summary>
public partial class FolderAssignment : UserControl
{
    private DesktopService _desktops = null!;
    private FolderAssignment? _other;
    private bool _local, _second;

    public FolderAssignment()
    {
        InitializeComponent();
        foreach (var provider in SyncProvider.Known) Apps.Items.Add(provider.Name);
        Apps.Items.Add("Another app");
        Apps.SelectedIndex = 0;
        Picker.SelectionChanged += () => { if (Picker.HasSelection) UsesCurrent = false; Update(); };
    }

    internal string DesktopName { get; private set; } = "";

    /// <summary>Says which desktop this page is about. May be called again when the user wants other desktops.</summary>
    /// <param name="other">The page of the other desktop, or null if there is only this one.</param>
    internal async Task AssignAsync(DesktopService desktops, string name, bool local, FolderAssignment? other, string? otherName, bool second)
    {
        var changed = _desktops is null || _local != local || DesktopName != name;
        (_desktops, DesktopName, _local, _other, _second) = (desktops, name, local, other, second);
        UseCurrent.Content = $"Use my current desktop as {Short(name)}";
        AssignedText.Text = $"Assigned to your {name}";
        TakenText.Text = $"Already assigned to your {otherName}. Each desktop needs its own folder.";
        // The first page takes the folder back and the second one returns to the first.
        Revise.Content = second ? $"Change {otherName}" : $"Don't use it as {Short(otherName ?? "")}";
        if (changed)
        {
            UsesCurrent = false;
            Picker.Clear();
            Picker.DesktopName = name;
            Picker.IsLocal = local;
            Picker.Preselect = false;
        }
        Refresh();
        if (changed) await Picker.FindAsync();

        static string Short(string full) => full.Replace(" Desktop", "");
    }

    /// <summary>The user wants to change what they chose on the other page.</summary>
    internal event Action? ReviseRequested;

    internal bool UsesCurrent { get; private set; }

    internal string? SelectedPath => UsesCurrent ? _desktops.CurrentPath : Picker.SelectedPath;

    /// <summary>Called whenever the page is shown: the other page or Windows may have changed meanwhile.</summary>
    internal void Refresh()
    {
        CurrentPath.Text = _desktops.CurrentPath;
        Picker.CurrentDesktop = _desktops.CurrentPath;
        Update();
    }

    internal Task<bool> ValidateAsync()
    {
        IEnumerable<(string, string)> others = _other?.SelectedPath is { } path ? [(_other.DesktopName, path)] : [];
        return Picker.ValidateAsync(_desktops, SelectedPath, others);
    }

    private void OnUseCurrent(object sender, RoutedEventArgs e) => SetUsesCurrent(true);
    private void OnUndo(object sender, RoutedEventArgs e) => SetUsesCurrent(false);

    private void OnRevise(object sender, RoutedEventArgs e)
    {
        if (!_second) _other?.SetUsesCurrent(false);
        Update();
        ReviseRequested?.Invoke();
    }

    private void SetUsesCurrent(bool value)
    {
        UsesCurrent = value;
        if (value) Picker.Clear();
        Update();
        Dispatcher.InvokeAsync(() => (value ? Undo : UseCurrent).Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }

    private void Update()
    {
        if (_desktops is null) return;
        var taken = !UsesCurrent && _other?.SelectedPath is { } other && PathRules.AreSame(other, _desktops.CurrentPath);
        UseCurrentPart.IsOpen = !UsesCurrent && !taken;
        Assigned.IsOpen = UsesCurrent;
        Taken.IsOpen = taken;

        var path = SelectedPath;
        var app = path is null ? null : Picker.Found.FirstOrDefault(f => PathRules.AreSame(path, f.Path) || PathRules.IsInside(path, f.Path))?.Provider;
        // Explain it next to the choice that needs it.
        var host = UsesCurrent ? GuideTop : GuideBottom;
        if (host.Content != Guide && path is not null) { GuideTop.Content = GuideBottom.Content = null; host.Content = Guide; }
        Guide.IsOpen = !_local && path is not null && app is null;
        SyncedNote.Text = app is null ? null : $"This folder is inside {app}, so its files are synced by that app.";
        SyncedNote.Visibility = _local && app is not null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnApp(object sender, SelectionChangedEventArgs e) =>
        HowTo.Text = SyncProvider.Known.FirstOrDefault(p => p.Name == (string?)Apps.SelectedItem)?.Existing
            ?? "Look in the app's settings for a way to add an existing folder. If it has none, choose a folder inside the app's own folder instead.";
}
