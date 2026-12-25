using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Desky.Core;
using Desky.Core.FileSystem;
using Desky.Core.Providers;
using Desky.Windows;
using Microsoft.Win32;

namespace Desky.App.Controls;

/// <summary>
/// Choose where a desktop lives. All common sync apps are always listed, found or not, so users learn what is possible and what to do.
/// </summary>
public partial class FolderPicker : UserControl
{
    private sealed record Choice(SyncProvider? Provider, string? Root, string? Folder = null);

    /// <summary>Folders the user picked by hand, per row.</summary>
    private readonly Dictionary<string, string> _picked = [];
    private string _desktopName = "Universal Desktop";
    private string? _error;

    public event Action? SelectionChanged;

    /// <summary>Offer folders on this PC instead of sync apps.</summary>
    public bool IsLocal { get; set; }
    /// <summary>Start with the first sync app that was found. Off where every choice should be the user's.</summary>
    public bool Preselect { get; set; } = true;
    /// <summary>The folder Windows shows now. It has its own button during setup, so it isn't repeated in the list.</summary>
    public string? CurrentDesktop { get; set; }
    public bool HasSelection => Selected is not null;
    internal IReadOnlyList<SyncFolder> Found { get; private set; } = [];

    public void Clear()
    {
        foreach (var button in Choices.Children.OfType<RadioButton>()) button.IsChecked = false;
        ShowError(null);
        Update();
    }

    public FolderPicker()
    {
        InitializeComponent();
        Update();
    }

    /// <summary>A new folder with this name is suggested inside the sync folder.</summary>
    public string DesktopName { get => _desktopName; set { _desktopName = value.Trim() is { Length: > 0 } name ? name : "New Desktop"; Update(); } }

    /// <summary>Null while the selected app has no folder yet.</summary>
    public string? SelectedPath => Selected is not { } choice ? null
        : _picked.GetValueOrDefault(KeyOf(choice)) ?? choice.Folder ?? (choice.Root is { } root ? SyncProvider.FolderFor(root, _desktopName) : null);

    public async Task FindAsync()
    {
        var selected = Selected is { } s ? KeyOf(s) : null;
        var found = Found = await Task.Run(ProviderDiscovery.Find);
        Choices.Children.Clear();
        if (IsLocal) AddLocalChoices();
        else foreach (var provider in SyncProvider.Known)
        {
            var roots = found.Where(f => f.Provider == provider.Name).Select(f => f.Path).ToList();
            foreach (var root in roots) Add(new Choice(provider, root), provider.Name, root);
            if (roots.Count == 0) Add(new Choice(provider, null), provider.Name, "Not found on this PC");
        }
        Add(new Choice(null, null), "Another folder", IsLocal ? "Any folder on this PC, existing or new" : "A different sync app, a network folder or any folder on this PC");
        var buttons = Choices.Children.OfType<RadioButton>().ToList();
        var pick = buttons.FirstOrDefault(b => selected is not null && KeyOf((Choice)b.Tag) == selected)
            // "Look again" found the app that was selected without a folder: keep that app selected.
            ?? buttons.FirstOrDefault(b => selected?.Split('|')[0] is { Length: > 0 } && ((Choice)b.Tag).Provider?.Name == selected.Split('|')[0])
            ?? (!Preselect ? null : buttons.FirstOrDefault(b => ((Choice)b.Tag).Root is not null) ?? buttons[0]);
        if (pick is not null) pick.IsChecked = true; else Update();
    }

    private void AddLocalChoices()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        // The path follows the name, which can still change. It is shown below as soon as this is chosen.
        Add(new Choice(null, profile), "A folder of its own", $"In {profile}, named like this desktop");
        var standard = Path.Combine(profile, "Desktop");
        if (!PathRules.AreSame(standard, CurrentDesktop)) Add(new Choice(null, null, standard), "Standard Windows desktop folder", standard);
    }

    private void Add(Choice choice, string title, string detail)
    {
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = title });
        text.Children.Add(new TextBlock { Text = detail, Style = (Style)FindResource("PathText") });
        var button = new RadioButton { Content = text, Tag = choice, Style = (Style)FindResource("ChoiceRow") };
        AutomationProperties.SetName(button, $"{title}, {detail}");
        button.Checked += (_, _) => { ShowError(null); Update(); };
        // What follows from the choice is below the list and may be out of sight.
        button.Checked += (_, _) => { if (IsKeyboardFocusWithin || IsMouseOver) Details.Follow(); };
        // The arrow keys choose, as in every group of options in Windows. Arriving with Tab doesn't.
        button.GotKeyboardFocus += (_, e) => { if (e.OldFocus is RadioButton old && Choices.Children.Contains(old) && (Keyboard.IsKeyDown(Key.Up) || Keyboard.IsKeyDown(Key.Down))) button.IsChecked = true; };
        Choices.Children.Add(button);
    }

    private Choice? Selected => Choices.Children.OfType<RadioButton>().FirstOrDefault(b => b.IsChecked == true)?.Tag as Choice;
    private static string KeyOf(Choice choice) => $"{choice.Provider?.Name}|{choice.Root ?? choice.Folder}";

    private void Update()
    {
        var path = SelectedPath;
        Details.IsOpen = Selected is not null;
        if (Selected is null) { SelectionChanged?.Invoke(); return; } // Keeps the text while the part closes.
        Setup.Visibility = path is null ? Visibility.Visible : Visibility.Collapsed;
        Chosen.Visibility = path is null ? Visibility.Collapsed : Visibility.Visible;
        SetupText.Text = Selected?.Provider?.Setup ?? (IsLocal ? "Choose a folder, or make a new one in the dialog." : "Choose any folder. To see the same desktop on several computers, it must be a folder that an app keeps in sync.");
        LookAgain.Visibility = Selected?.Provider is null ? Visibility.Collapsed : Visibility.Visible;
        PathText.Text = path;
        OutcomeText.Text = path is not null && Directory.Exists(path) ? "Uses this existing folder" : "Creates this new folder";
        OfflineText.Text = Selected?.Provider?.Offline;
        OfflineText.Visibility = path is not null && Selected?.Provider is not null ? Visibility.Visible : Visibility.Collapsed;
        SelectionChanged?.Invoke();
    }

    private async void OnLookAgain(object sender, RoutedEventArgs e)
    {
        ShowError(null);
        await FindAsync();
        if (SelectedPath is null)
            Show(Selected?.Provider is { } provider
                ? Issue.Info("provider.missing", $"Desky still can't find {provider.Name}.", "If it's installed, choose its folder yourself.")
                : Issue.Info("provider.custom", "Desky can't guess this one.", "Choose the folder yourself."));
    }

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose a folder for this desktop" };
        var start = SelectedPath ?? Selected?.Root;
        while (start is not null && !Directory.Exists(start)) start = Path.GetDirectoryName(start);
        if (start is not null) dialog.InitialDirectory = start;
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) Pick(dialog.FolderName);
    }

    internal void Pick(string folder)
    {
        if (Selected is not { } choice) return;
        _picked[KeyOf(choice)] = folder;
        ShowError(null);
        Update();
    }

    private void ShowError(Issue? issue)
    {
        if (issue is null && _error is null) return;
        _error = issue?.Code;
        if (issue is null) Problems.Show(); else Problems.Show(issue);
    }

    private void Show(Issue issue) => ShowError(issue);

    /// <summary>Checks the choice against the desktops that exist already.</summary>
    internal Task<bool> ValidateAsync(DesktopService desktops) => ValidateAsync(desktops, SelectedPath, null);

    /// <summary>Checks a folder without creating anything and shows what is wrong.</summary>
    internal async Task<bool> ValidateAsync(DesktopService desktops, string? path, IEnumerable<(string, string)>? others)
    {
        var error = await desktops.CheckFolderAsync(path, others);
        ShowError(error);
        return error is null;
    }
}
