using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Desky.App.Theme;

namespace Desky.App;

public partial class MainWindow : DeskyWindow
{
    private enum Place { Desktops, Settings, About }

    private readonly App _app;
    private readonly HomePage _home;
    private SettingsPage? _settings;
    private AboutPage? _about;
    private Place _place;

    internal MainWindow(App app)
    {
        _app = app;
        InitializeComponent();
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        Sheets.Scene = Scene;
        _home = new HomePage(app, this);
        // Pages scroll by themselves; the mist follows the one that is shown.
        AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) => { if (e.OriginalSource is ScrollViewer viewer && viewer == Scroller) Mist.Opacity = Math.Min(1, viewer.VerticalOffset / 20); }));
        if (IsSetUp) { Motion.Show(NavigationPane, true, animate: false); Navigation.SelectedIndex = 0; Open(_home, 0); }
        else
        {
            Motion.Show(NavigationPane, false, animate: false);
            Motion.Show(SetupTrack, true, animate: false);
            Open(new OnboardingPage(app, (step, of) => { SetupTrack.Steps = of; SetupTrack.Fill(step); }, OnSetUp), 0);
        }
        PreviewKeyDown += (_, e) =>
        {
            if (!IsSetUp || Sheets.IsOpen || _place == Place.Desktops || !(e.Key == Key.Escape || e.Key == Key.System && e.SystemKey == Key.Left && Keyboard.Modifiers == ModifierKeys.Alt || e.Key == Key.BrowserBack)) return;
            if (e.OriginalSource is DependencyObject source && IsInsideOpenComboBox(source)) return;
            e.Handled = true;
            Go(Place.Desktops);
        };
        // The next and previous page, as in other apps with tabs.
        InputBindings.Add(new KeyBinding(new Command(() => Step(1)), Key.Tab, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(new Command(() => Step(-1)), Key.Tab, ModifierKeys.Control | ModifierKeys.Shift));
    }

    private bool IsSetUp => _app.Desktops.Settings.OnboardingCompleted;
    private ScrollViewer? Scroller => (Pages.Current as FrameworkElement)?.FindName("Scroller") as ScrollViewer;

    internal Task<bool> ShowSheetAsync(Sheet sheet) => Sheets.ShowAsync(sheet);

    /// <summary>Setup comes first; the tray menu can ask for settings before it is done.</summary>
    internal void ShowSettings(SettingsPage.Section? section = null)
    {
        if (!IsSetUp) return;
        Go(Place.Settings);
        if (section is { } wanted) _settings!.Show(wanted);
    }

    private void OnSetUp()
    {
        Motion.Show(SetupTrack, false);
        Motion.Show(NavigationPane, true);
        Navigation.SelectedIndex = 0;
        Open(_home, 1);
    }

    private void Step(int by) { if (IsSetUp && !Sheets.IsOpen) Go((Place)(((int)_place + by + 3) % 3)); }
    private void Go(Place place) => Navigation.SelectedIndex = (int)place;

    private void OnNavigate(object sender, SelectionChangedEventArgs e)
    {
        var place = (Place)Navigation.SelectedIndex;
        if (place == _place || Navigation.SelectedIndex < 0) return;
        var direction = place > _place ? 1 : -1;
        _place = place;
        Open(place switch { Place.Settings => _settings ??= new SettingsPage(_app), Place.About => _about ??= new AboutPage(), _ => _home }, direction);
    }

    private void Open(UserControl page, int direction)
    {
        Pages.Show(page, direction);
        Motion.Fade(Mist, Scroller is { VerticalOffset: > 0 } viewer ? Math.Min(1, viewer.VerticalOffset / 20) : 0, () => { var value = Mist.Opacity; Mist.BeginAnimation(OpacityProperty, null); Mist.Opacity = value; });
        // Someone who moves through the tabs with the arrow keys stays there.
        Dispatcher.InvokeAsync(() => { if (!Navigation.IsKeyboardFocusWithin) page.FocusFirst(); }, DispatcherPriority.Input);
    }

    private static bool IsInsideOpenComboBox(DependencyObject? element)
    {
        for (; element is Visual; element = VisualTreeHelper.GetParent(element))
            if (element is ComboBox { IsDropDownOpen: true } or ComboBoxItem) return true;
        return false;
    }

    private sealed class Command(Action action) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => action();
    }
}
