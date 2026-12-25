using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Desky.App.Theme;
using System.Windows.Threading;
using Desky.App.Controls;
using Desky.Core;
using Desky.Core.Layout;

namespace Desky.App;

/// <summary>
/// Asks which desktops the user wants (universal, local or both) and assigns a folder to each. Nothing is created or saved until "Finish setup", and setup never switches:
/// Windows keeps showing the desktop it shows now.
/// </summary>
public partial class OnboardingPage : UserControl
{
    private enum Step { Welcome, Kind, First, Second, Switching, Ready }

    private readonly App _app;
    private readonly Action<int, int> _progress;
    private readonly Action _done;
    private Step _step;
    private bool _launcherCreated;

    internal OnboardingPage(App app, Action<int, int> progress, Action done)
    {
        _app = app;
        (_progress, _done) = (progress, done);
        InitializeComponent();
        LaptopArt.LayoutData = Illustration(1680, 1050);
        MonitorArt.LayoutData = Illustration(1920, 1080);
        Second.ReviseRequested += () => { _step = Step.First; ShowStep(-1); };
        foreach (var kind in Kinds.Children.OfType<RadioButton>())
            // The arrow keys choose, as in every group of options in Windows. Arriving with Tab doesn't.
            kind.GotKeyboardFocus += (_, e) => { if (e.OldFocus is RadioButton && (Keyboard.IsKeyDown(Key.Up) || Keyboard.IsKeyDown(Key.Down))) kind.IsChecked = true; };
        KeyBox.Hotkey = app.Desktops.Settings.QuickSwitchHotkey ?? HotkeyBox.Suggested;
        SizeChanged += (_, _) => PlaceArt(animate: false);
        ShowStep(0);
    }

    private bool HasUniversal => OnlyLocal.IsChecked != true;
    private bool HasSecond => OnlyUniversal.IsChecked != true;

    /// <summary>Fits the pages for the folders to the desktops the user wants. Folders already chosen for the same desktop stay.</summary>
    private void Prepare()
    {
        var first = HasUniversal ? DesktopService.UniversalName : DesktopService.LocalName;
        var second = HasUniversal ? DesktopService.LocalName : $"{DesktopService.LocalName} 2";
        const string Ask = "Which folder should it use? You can assign the desktop you have now or any other folder.";
        FirstTitle.Text = first;
        FirstText.Text = (HasUniversal ? "The desktop you want on all your devices. " : "The first desktop for this PC. ") + Ask;
        SecondTitle.Text = second;
        SecondText.Text = (HasUniversal ? "The desktop for this PC only. " : "The second desktop for this PC. You can add more after the setup and rename them all. ") + Ask;
        _ = First.AssignAsync(_app.Desktops, first, !HasUniversal, HasSecond ? Second : null, second, second: false);
        if (HasSecond) _ = Second.AssignAsync(_app.Desktops, second, local: true, First, first, second: true);
        SwitchingTitle.Text = HasSecond ? "How do you want to switch?" : "Almost done";
        SwitchingText.Text = HasSecond ? "The Desky icon next to the clock always works. These are faster." : "With one desktop there is nothing to switch. If you add another one later, you can set up a shortcut in Settings.";
        FasterWays.Visibility = HasSecond ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The same arrangement on two screen sizes, drawn by the control that later shows the user's real desktops.</summary>
    private static IconLayout Illustration(int width, int height)
    {
        PixelPoint[] cells = [new(0, 0), new(0, 1), new(0, 2), new(1, 0), new(1, 1), new(7, 0), new(7, 1), new(6, 0), new(3, 2), new(4, 2)];
        var spacing = new GridSpacing(width / 9, height / 5);
        var screen = new PixelRect(0, 0, width, height);
        return new IconLayout(new DisplayTopology([new MonitorLayout(screen, screen, 96, true)]), spacing, false, true, default,
            cells.Select((c, i) => new LayoutItem(new ItemKey(ItemKind.Profile, $"{i}"), null, new(spacing.X / 2 + c.X * spacing.X, spacing.Y / 2 + c.Y * spacing.Y))).ToList());
    }

    private void OnBack(object sender, RoutedEventArgs e) { _step--; if (_step == Step.Second && !HasSecond) _step--; ShowStep(-1); }

    private async void OnNext(object sender, RoutedEventArgs e)
    {
        NextButton.IsEnabled = BackButton.IsEnabled = false;
        try
        {
            switch (_step)
            {
                case Step.Kind: Prepare(); break;
                case Step.First when !await First.ValidateAsync():
                case Step.Second when !await Second.ValidateAsync():
                    _ = Dispatcher.InvokeAsync(Scroller.ScrollToEnd, DispatcherPriority.Loaded);
                    Motion.Shake(NextButton);
                    return;
                case Step.Switching when await FinishAsync() is { } error: FinishProblems.Show(error); Motion.Shake(NextButton); return;
                case Step.Ready: _done(); return;
            }
            _step++;
            if (_step == Step.Second && !HasSecond) _step++;
            ShowStep(1);
        }
        finally { NextButton.IsEnabled = BackButton.IsEnabled = true; }
    }

    private void ShowStep(int direction)
    {
        Steps.Show(Steps.Children[(int)_step], direction);
        PlaceArt(animate: direction != 0);
        var steps = HasSecond ? 4 : 3;
        var number = Math.Min(steps, _step > Step.Second && !HasSecond ? (int)_step - 1 : (int)_step);
        _progress(number, steps); // The same number as in the text.
        Motion.Show(BackButton, _step is not (Step.Welcome or Step.Ready));
        NextButton.Content = _step switch { Step.Welcome => "Get started", Step.Switching => "Finish setup", Step.Ready => "Done", _ => "Next" };
        if (_step == Step.First) First.Refresh();
        if (_step == Step.Second) Second.Refresh();
        FinishProblems.Show();
        StepText.Text = _step is Step.Welcome or Step.Ready ? "" : $"Step {number} of {steps}";
        if (_step == Step.Ready) DescribeResult();
        Scroller.ScrollToTop();
        if (IsLoaded) Dispatcher.InvokeAsync(() => { if (!((FrameworkElement)Steps.Children[(int)_step]).FocusFirst()) NextButton.Focus(); }, DispatcherPriority.Input);
    }

    /// <summary>On the first page the two screens stand side by side. Later each one moves next to the title it belongs to.</summary>
    private void PlaceArt(bool animate)
    {
        var width = Steps.ActualWidth;
        if (width <= 0) return;
        Place(LaptopArt, _step == Step.Second || _step == Step.First && !HasUniversal, 0, 40, 0.6);
        Place(MonitorArt, _step == Step.First && HasUniversal, 176, 5, 0.4);

        void Place(DesktopThumbnail art, bool own, double x, double y, double small)
        {
            var home = _step == Step.Welcome;
            var (scale, offset) = Motion.Transforms(art);
            art.RenderTransformOrigin = default;
            Move(scale, System.Windows.Media.ScaleTransform.ScaleXProperty, home ? 1 : small);
            Move(scale, System.Windows.Media.ScaleTransform.ScaleYProperty, home ? 1 : small);
            Move(offset, System.Windows.Media.TranslateTransform.XProperty, home ? x : width - art.Width * small);
            Move(offset, System.Windows.Media.TranslateTransform.YProperty, home ? y : 4);
            if (animate) Motion.Fade(art, home || own ? 1 : 0); else art.Opacity = home || own ? 1 : 0;
        }

        void Move<T>(T target, DependencyProperty property, double to) where T : DependencyObject, System.Windows.Media.Animation.IAnimatable
        {
            if (animate) Motion.Spring(target, property, to, Feel.Smooth); else Motion.Set(target, property, to);
        }
    }

    private void DescribeResult()
    {
        var desktops = _app.Desktops;
        var first = desktops.Settings.Profiles[0];
        var second = desktops.Settings.Profiles.ElementAtOrDefault(1);
        FirstIcon.Data = (System.Windows.Media.Geometry)FindResource(desktops.Universal?.Id == first.Id ? "Icon.Cloud" : "Icon.Desktop");
        (FirstName.Text, FirstPath.Text) = (first.Name, first.Path);
        (SecondName.Text, SecondPath.Text) = (second?.Name, second?.Path);
        FirstInUse.Visibility = desktops.Active?.Id == first.Id ? Visibility.Visible : Visibility.Collapsed;
        SecondInUse.Visibility = second is not null && desktops.Active?.Id == second.Id ? Visibility.Visible : Visibility.Collapsed;
        SecondRow.Visibility = SecondLine.Visibility = second is null ? Visibility.Collapsed : Visibility.Visible;
        ReadyText.Text = (second, desktops.Active) switch
        {
            (null, null) => "Your desktop has a folder. Windows still shows the desktop you had, until you switch. To be able to switch back to it, add it in Desky's window too. No files were moved.",
            (null, _) => "Windows is already showing this desktop, so nothing changes. No files were moved.",
            (_, null) => "Both desktops have a folder. Windows still shows the desktop you had, which is neither of them. To be able to switch back to it, add it in Desky's window too. No files were moved.",
            _ => "Both desktops have a folder. Windows still shows the same desktop as before, until you switch. No files were moved.",
        };
        ReadySwitchText.Text = second is null ? "Add more desktops at any time in Desky's window. Any of them can be the universal one."
            : desktops.Settings.QuickSwitchHotkey is { } key ? $"Switch with {key}, from the Desky icon next to the clock, or in Desky's window." : "Switch from the Desky icon next to the clock or in Desky's window.";
    }

    private async Task<Issue?> FinishAsync()
    {
        try
        {
            if (HasSecond && LauncherBox.IsChecked == true && !_launcherCreated)
            {
                if (QuickSwitchLauncher.Create(_app) is { } launcherError) { LauncherBox.IsChecked = false; return launcherError; }
                _launcherCreated = true;
            }
            _app.Services.Startup.IsEnabled = StartupBox.IsChecked == true;
            // Read the control here: the settings are changed on another thread.
            var key = HasSecond ? KeyBox.Hotkey : null;
            return await _app.Desktops.SetUpAsync(HasUniversal ? First.SelectedPath : null,
                HasUniversal ? HasSecond ? [Second.SelectedPath!] : [] : [First.SelectedPath!, Second.SelectedPath!], s => s with { QuickSwitchHotkey = key });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            _app.Services.Log.Write("onboarding.failed", exception: e);
            return Issue.Error("onboarding.failed", "Desky couldn't finish the setup.", "Check that the folder you chose is available and that you can create files there, then try again.");
        }
    }
}
