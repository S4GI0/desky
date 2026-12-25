using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Desky.App.Theme;
using Desky.Core.Layout;
using Desky.Core.Switching;

namespace Desky.App.Controls;

/// <summary>How a switch ended, as far as the picture is concerned.</summary>
internal enum SwitchEnd { Succeeded, Failed, WentBack, Cancelled }

/// <summary>
/// The desktop in use, and the way from one desktop to the next. It only shows what the switch reports: the new desktop takes its place
/// after the switch has succeeded, never before, and the switch never waits for the picture.
/// </summary>
public partial class SwitchStage : UserControl
{
    private const double RestX = 24;
    private readonly DispatcherTimer _markTimer = new() { Interval = TimeSpan.FromSeconds(2.4) };
    private DesktopThumbnail _here, _there;
    private bool _onTheWay;
    private const int Steps = 5;

    public event RoutedEventHandler? QuickSwitch;

    public SwitchStage()
    {
        InitializeComponent();
        (_here, _there) = (First, Second);
        _here.IsActive = true;
        First.RenderTransformOrigin = Second.RenderTransformOrigin = default;
        Place(_here, RestX, FullY, Full, animate: false);
        Place(_there, RestX, FullY, Full, animate: false);
        SizeChanged += (_, _) => Arrange(animate: false);
        _markTimer.Tick += (_, _) => { _markTimer.Stop(); Mark.Hide(); };
        Unloaded += (_, _) => { _markTimer.Stop(); Mark.Hide(); };
    }

    // A narrow window leaves the room to the name and the button.
    private double Full => ActualWidth is > 0 and < 500 ? 0.7 : 1;
    private double FullY => (156 - 108 * Full) / 2;
    private double Small => ActualWidth < 500 ? 0.52 : 0.68;

    /// <summary>What to show while nothing is happening. Ignored during a switch: the result decides then.</summary>
    internal void Rested(string name, string path, IconLayout? layout, string? quickTarget, bool canSwitch)
    {
        QuickText.Text = quickTarget is null ? "Switch desktop" : $"Switch to {quickTarget}";
        QuickButton.IsEnabled = canSwitch;
        if (_onTheWay) return;
        ActiveName.Text = name;
        ActivePath.Text = path;
        _here.LayoutData = layout;
    }

    internal void ShowQuickButton(bool visible) => QuickButton.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

    internal void Begin(string from, string to, IconLayout? layout)
    {
        _onTheWay = true;
        _markTimer.Stop();
        Mark.Hide();
        FromName.Text = from;
        ToName.Text = to;
        Status.Text = "Getting ready…";
        Track.Steps = Steps;
        Track.SetResourceReference(StepTrack.InkProperty, "Desky.Brand");
        Track.Fill(0, animate: false);
        Track.IsBusy = true;
        _there.LayoutData = layout;
        _there.IsActive = false;
        if (_there.Opacity < 0.05) Place(_there, ActualWidth - RestX - 192 * Small + 26, WayY, Small, animate: false);
        Panel.SetZIndex(_there, 2);
        Panel.SetZIndex(_here, 1);
        Motion.Fade(_there, 1, null, 200);
        Motion.Fade(_here, 1);
        Motion.Show(Rest, false);
        Motion.Show(Way, true);
        Arrange(animate: true);
    }

    /// <summary>A phase has begun, so the ones before it are finished.</summary>
    internal void Step(SwitchPhase phase)
    {
        if (!_onTheWay) return;
        Status.Text = phase switch
        {
            SwitchPhase.Validating => "Checking the folder…",
            SwitchPhase.SavingLayout => "Saving icons and view…",
            SwitchPhase.Redirecting => "Pointing Windows to the folder…",
            SwitchPhase.WaitingForDesktop => "Waiting for the new desktop…",
            SwitchPhase.RestoringIcons => "Restoring icons and view…",
            SwitchPhase.RollingBack => "Going back to the previous desktop…",
            _ => Status.Text,
        };
        UIElementAutomationPeer.FromElement(Status)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        if (phase == SwitchPhase.RollingBack)
        {
            Track.SetResourceReference(StepTrack.InkProperty, "Desky.Caution");
            Track.Fill(0);
            return;
        }
        int? finished = phase switch
        {
            SwitchPhase.Validating => 0,
            SwitchPhase.SavingLayout => 1,
            SwitchPhase.Redirecting => 2,
            SwitchPhase.WaitingForDesktop => 3,
            SwitchPhase.RestoringIcons => 4,
            _ => null,
        };
        if (finished is { } count) Track.Fill(count);
    }

    internal void End(SwitchEnd end, string name, string path, IconLayout? layout)
    {
        if (!_onTheWay) return;
        _onTheWay = false;
        Track.IsBusy = false;
        if (end == SwitchEnd.Succeeded)
        {
            Track.Fill(Steps);
            (_here, _there) = (_there, _here);
        }
        _here.LayoutData = layout;
        _here.IsActive = true;
        _there.IsActive = false;
        ActiveName.Text = name;
        ActivePath.Text = path;
        Panel.SetZIndex(_here, 2);
        Panel.SetZIndex(_there, 1);
        Place(_here, RestX, FullY, Full, animate: true);
        // Success: the old desktop makes room on the left. Otherwise the one that wasn't reached goes back to the right.
        if (end == SwitchEnd.Succeeded) Place(_there, RestX - 40, WayY + 12, Small * 0.8, animate: true);
        else Place(_there, ActualWidth - RestX - 192 * Small + 40, WayY, Small * 0.92, animate: true);
        Motion.Fade(_there, 0, null, 180);
        Motion.Show(Way, false);
        // The text waits for the moment in which the picture passes over its place.
        Motion.Show(Rest, true, delay: end == SwitchEnd.Succeeded ? 140 : 40);
        if (end == SwitchEnd.Cancelled) return;
        Mark.Play(end switch { SwitchEnd.Succeeded => Badge.Sign.Success, SwitchEnd.Failed => Badge.Sign.Failure, _ => Badge.Sign.Reverted }, end == SwitchEnd.Succeeded ? 240 : 0);
        _markTimer.Start();
        if (end == SwitchEnd.Failed) Motion.Shake(Pane);
    }

    /// <summary>The page was hidden when a switch ended.</summary>
    internal void Forget()
    {
        if (_onTheWay) End(SwitchEnd.Cancelled, ActiveName.Text, ActivePath.Text, _here.LayoutData);
    }

    private double WayY => 26;

    private void Arrange(bool animate)
    {
        if (ActualWidth <= 0) return;
        var width = 192 * Small;
        var below = WayY + 108 * Small + 5;
        FromName.Width = ToName.Width = width;
        FromName.Margin = new Thickness(RestX, below, 0, 0);
        ToName.Margin = new Thickness(0, below, RestX, 0);
        Track.Margin = new Thickness(RestX + width + 18, WayY + 54 * Small - 2, RestX + width + 18, 0);
        Rest.Margin = new Thickness(RestX + 192 * Full + 20, 0, 20, 0);
        Mark.Margin = new Thickness(RestX + 192 * Full - 20, FullY + 108 * Full - 15, 0, 0);
        if (!_onTheWay) { Place(_here, RestX, FullY, Full, animate); return; }
        Place(_here, RestX, WayY, Small, animate);
        Place(_there, ActualWidth - RestX - width, WayY, Small, animate);
    }

    private static void Place(DesktopThumbnail thumbnail, double x, double y, double size, bool animate)
    {
        var (scale, offset) = Motion.Transforms(thumbnail);
        thumbnail.RenderTransformOrigin = default;
        void Move<T>(T target, DependencyProperty property, double to) where T : DependencyObject, System.Windows.Media.Animation.IAnimatable
        {
            if (animate) Motion.Spring(target, property, to, new Feel(15, 0.8)); else Motion.Set(target, property, to);
        }
        Move(scale, ScaleTransform.ScaleXProperty, size);
        Move(scale, ScaleTransform.ScaleYProperty, size);
        Move(offset, TranslateTransform.XProperty, x);
        Move(offset, TranslateTransform.YProperty, y);
    }

    private void OnQuickSwitch(object sender, RoutedEventArgs e) => QuickSwitch?.Invoke(this, e);
}
