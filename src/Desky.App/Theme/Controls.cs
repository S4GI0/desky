using System.Windows.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Desky.App.Theme;

/// <summary>Attached to the root of a control template: the control gives way under the pointer and springs back.</summary>
public static class Touch
{
    public static readonly DependencyProperty PressedProperty = DependencyProperty.RegisterAttached("Pressed", typeof(bool), typeof(Touch), new PropertyMetadata(false, (d, e) =>
    {
        if (d is FrameworkElement { IsLoaded: true } element) Motion.Scale(element, (bool)e.NewValue ? GetDepth(element) : 1, (bool)e.NewValue ? Feel.Quick : Feel.Lively);
    }));
    public static bool GetPressed(DependencyObject o) => (bool)o.GetValue(PressedProperty);
    public static void SetPressed(DependencyObject o, bool value) => o.SetValue(PressedProperty, value);

    /// <summary>Size while pressed. Wide controls need a value closer to 1.</summary>
    public static readonly DependencyProperty DepthProperty = DependencyProperty.RegisterAttached("Depth", typeof(double), typeof(Touch), new PropertyMetadata(0.95));
    public static double GetDepth(DependencyObject o) => (double)o.GetValue(DepthProperty);
    public static void SetDepth(DependencyObject o, double value) => o.SetValue(DepthProperty, value);

    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached("Enabled", typeof(bool), typeof(Touch), new PropertyMetadata(true, (d, e) =>
    {
        var element = (FrameworkElement)d;
        var to = (bool)e.NewValue ? 1 : 0.45;
        if (element.IsLoaded) Motion.Fade(element, to); else element.Opacity = to;
    }));
    public static bool GetEnabled(DependencyObject o) => (bool)o.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject o, bool value) => o.SetValue(EnabledProperty, value);

    /// <summary>Fades an element of a template in while the bound condition is true.</summary>
    public static readonly DependencyProperty VisibleWhenProperty = DependencyProperty.RegisterAttached("VisibleWhen", typeof(bool?), typeof(Touch), new PropertyMetadata(null, (d, e) =>
    {
        var element = (FrameworkElement)d;
        var to = e.NewValue is true ? 1 : 0;
        if (element.IsLoaded) Motion.Fade(element, to, null, to == 1 ? 120 : 220); else element.Opacity = to;
    }));
    public static bool? GetVisibleWhen(DependencyObject o) => (bool?)o.GetValue(VisibleWhenProperty);
    public static void SetVisibleWhen(DependencyObject o, bool? value) => o.SetValue(VisibleWhenProperty, value);

    /// <summary>Menus and lists that open grow a little from their edge.</summary>
    public static readonly DependencyProperty OpensProperty = DependencyProperty.RegisterAttached("Opens", typeof(bool), typeof(Touch), new PropertyMetadata(false, (d, e) =>
    {
        if (e.NewValue is not true) return;
        var element = (FrameworkElement)d;
        var (scale, offset) = Motion.Transforms(element);
        element.RenderTransformOrigin = new Point(0.5, 0);
        element.BeginAnimation(UIElement.OpacityProperty, null);
        element.Opacity = 0;
        Motion.Fade(element, 1, null, 130);
        Motion.Set(scale, ScaleTransform.ScaleYProperty, Motion.Allowed ? 0.92 : 1);
        Motion.Set(offset, TranslateTransform.YProperty, Motion.Allowed ? -4 : 0);
        Motion.Spring(scale, ScaleTransform.ScaleYProperty, 1, Feel.Quick);
        Motion.Spring(offset, TranslateTransform.YProperty, 0, Feel.Quick);
    }));
    public static bool GetOpens(DependencyObject o) => (bool)o.GetValue(OpensProperty);
    public static void SetOpens(DependencyObject o, bool value) => o.SetValue(OpensProperty, value);
}

/// <summary>On/off switch. A CheckBox underneath, so keyboard and screen readers work as usual.</summary>
public sealed class Toggle : CheckBox
{
    private const double Travel = 18;
    private FrameworkElement? _knob, _on;

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        (_knob, _on) = (GetTemplateChild("Knob") as FrameworkElement, GetTemplateChild("On") as FrameworkElement);
        Place(animate: false);
    }

    protected override void OnChecked(RoutedEventArgs e) { Place(IsLoaded); base.OnChecked(e); }
    protected override void OnUnchecked(RoutedEventArgs e) { Place(IsLoaded); base.OnUnchecked(e); }

    protected override void OnIsPressedChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnIsPressedChanged(e);
        // The knob stretches towards the other side while it is held.
        if (_knob is not null) Motion.Spring(_knob, WidthProperty, IsPressed ? 24 : 18, Feel.Quick);
        Place(animate: true);
    }

    private void Place(bool animate)
    {
        if (_knob is null || _on is null) return;
        var on = IsChecked == true;
        var x = on ? Travel - (IsPressed ? 6 : 0) : 0;
        var (_, offset) = Motion.Transforms(_knob);
        if (animate)
        {
            Motion.Spring(offset, TranslateTransform.XProperty, x, Feel.Quick);
            Motion.Fade(_on, on ? 1 : 0);
        }
        else
        {
            Motion.Set(offset, TranslateTransform.XProperty, x);
            _on.BeginAnimation(OpacityProperty, null);
            _on.Opacity = on ? 1 : 0;
        }
    }
}

/// <summary>
/// Choices side by side. One lens lies over the selected choice and flows to the next one: its leading edge moves first, the other
/// one follows. A ListBox underneath: arrow keys select, Tab moves on.
/// </summary>
public sealed class Segmented : ListBox
{
    private static readonly DependencyProperty LeftEdgeProperty = Edge("LeftEdge"), RightEdgeProperty = Edge("RightEdge");
    private static DependencyProperty Edge(string name) => DependencyProperty.Register(name, typeof(double), typeof(Segmented), new PropertyMetadata(double.NaN, (d, _) => ((Segmented)d).Draw()));

    private Glass? _lens;
    private double _width;

    public Segmented()
    {
        // The template scrolls nothing, so choices don't need to be created on demand.
        SelectionMode = SelectionMode.Single;
        SizeChanged += (_, _) => Dispatcher.InvokeAsync(() => Follow(animate: false), System.Windows.Threading.DispatcherPriority.Loaded);
        Loaded += (_, _) => Follow(animate: false);
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _lens = GetTemplateChild("Lens") as Glass;
    }

    protected override void OnSelectionChanged(SelectionChangedEventArgs e)
    {
        base.OnSelectionChanged(e);
        Follow(animate: IsLoaded && IsVisible);
    }

    private void Follow(bool animate)
    {
        if (_lens is null || SelectedIndex < 0 || ItemContainerGenerator.ContainerFromIndex(SelectedIndex) is not FrameworkElement { ActualWidth: > 0 } item || VisualTreeHelper.GetParent(_lens) is not UIElement ground) return;
        var left = item.TranslatePoint(default, ground).X;
        var right = left + item.ActualWidth;
        _lens.Height = item.ActualHeight;
        if (!animate || double.IsNaN((double)GetValue(LeftEdgeProperty)))
        {
            if (!animate && _width == ActualWidth && (double)GetValue(RightEdgeProperty) == right) return;
            _width = ActualWidth;
            Motion.Set(this, LeftEdgeProperty, left);
            Motion.Set(this, RightEdgeProperty, right);
            return;
        }
        var toRight = right > (double)GetValue(RightEdgeProperty);
        Motion.Spring(this, LeftEdgeProperty, left, toRight ? new Feel(15, 0.95) : new Feel(25, 0.88));
        Motion.Spring(this, RightEdgeProperty, right, toRight ? new Feel(25, 0.88) : new Feel(15, 0.95));
    }

    private void Draw()
    {
        var (left, right) = ((double)GetValue(LeftEdgeProperty), (double)GetValue(RightEdgeProperty));
        if (_lens is null || !double.IsFinite(left) || !double.IsFinite(right)) return;
        Canvas.SetLeft(_lens, left);
        _lens.Width = Math.Max(8, right - left);
    }
}

/// <summary>Opens and closes its child by height. What follows below glides along instead of jumping.</summary>
public sealed class Reveal : Decorator
{
    private static readonly DependencyProperty OpennessProperty = DependencyProperty.Register("Openness", typeof(double), typeof(Reveal),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsMeasure, (d, _) => ((Reveal)d).Look()));
    public static readonly DependencyProperty IsOpenProperty = DependencyProperty.Register(nameof(IsOpen), typeof(bool), typeof(Reveal), new PropertyMetadata(true, (d, _) => ((Reveal)d).Move()));

    // What floats over the lower edge of a page, such as the bar during setup, and a little air.
    private const double Below = 108;
    private bool _follow;

    private double Openness => Math.Max(0, (double)GetValue(OpennessProperty));
    public bool IsOpen { get => (bool)GetValue(IsOpenProperty); set => SetValue(IsOpenProperty, value); }

    /// <summary>Raised when closing has finished.</summary>
    public event Action? Closed;

    private void Move()
    {
        if (IsOpen && Child is not null) Child.Visibility = Visibility.Visible;
        if (IsLoaded && IsVisible) Motion.Spring(this, OpennessProperty, IsOpen ? 1 : 0, Feel.Smooth, Settle);
        else { Motion.Set(this, OpennessProperty, IsOpen ? 1 : 0); Settle(); }
    }

    /// <summary>Scrolls along while the content opens, so that it doesn't open out of sight.</summary>
    public void Follow()
    {
        _follow = IsOpen;
        ShowEnd();
    }

    private void ShowEnd() => Dispatcher.InvokeAsync(() => { if (_follow && IsVisible) BringIntoView(new Rect(0, 0, ActualWidth, ActualHeight + Below)); if (Openness > 0.999) _follow = false; }, DispatcherPriority.Loaded);

    private void Settle()
    {
        if (IsOpen) return;
        // Hidden things must not be reachable with the keyboard.
        if (Child is not null) Child.Visibility = Visibility.Collapsed;
        Closed?.Invoke();
    }

    private void Look()
    {
        var open = Openness;
        ClipToBounds = open < 0.999;
        if (_follow) ShowEnd();
        if (Child is not null) Child.Opacity = Math.Clamp((open - 0.25) / 0.75, 0, 1);
    }

    protected override void OnInitialized(EventArgs e) { base.OnInitialized(e); if (!IsOpen && Child is not null) Child.Visibility = Visibility.Collapsed; }

    protected override Size MeasureOverride(Size available)
    {
        if (Child is null) return default;
        Child.Measure(new Size(available.Width, double.PositiveInfinity));
        return new Size(Child.DesiredSize.Width, Child.DesiredSize.Height * Math.Min(Openness, 1));
    }

    protected override Size ArrangeOverride(Size size)
    {
        Child?.Arrange(new Rect(0, 0, size.Width, Math.Max(size.Height, Child.DesiredSize.Height)));
        return size;
    }
}

/// <summary>Shows one of several pages. The old one leaves to one side while the new one arrives from the other.</summary>
public sealed class Stage : Grid
{
    private const double Distance = 48;
    private UIElement? _current;

    /// <summary>Hide pages that were left instead of removing them. For pages declared in XAML.</summary>
    public bool KeepPages { get; set; }
    public UIElement? Current => _current;

    /// <param name="direction">1: the new page comes from the right, -1: from the left, 0: it fades in.</param>
    public void Show(UIElement page, int direction)
    {
        if (page == _current) return;
        var old = _current;
        _current = page;
        if (KeepPages) foreach (UIElement other in Children) { if (other != page && other != old) other.Visibility = Visibility.Collapsed; }
        else
        {
            foreach (var other in Children.OfType<UIElement>().Where(c => c != page && c != old).ToList()) Children.Remove(other);
            if (!Children.Contains(page)) Children.Add(page);
        }
        page.Visibility = Visibility.Visible;
        page.IsHitTestVisible = true;
        var (_, arrive) = Motion.Transforms(page);
        if (old is null || !IsLoaded || !IsVisible)
        {
            page.BeginAnimation(OpacityProperty, null);
            page.Opacity = 1;
            Motion.Set(arrive, TranslateTransform.XProperty, 0);
            if (old is not null) Leave(old);
            return;
        }

        old.IsHitTestVisible = false;
        var (_, leave) = Motion.Transforms(old);
        Motion.Spring(leave, TranslateTransform.XProperty, -direction * Distance, Feel.Smooth);
        Motion.Fade(old, 0, () => { if (_current != old) Leave(old); }, 130);
        // A page that is still on its way out turns around where it is.
        if (page.Opacity is 0 or 1) { page.BeginAnimation(OpacityProperty, null); page.Opacity = 0; Motion.Set(arrive, TranslateTransform.XProperty, Motion.Allowed ? direction * Distance : 0); }
        Motion.Spring(arrive, TranslateTransform.XProperty, 0, Feel.Smooth);
        Motion.Fade(page, 1, null, 220, 40);
    }

    private void Leave(UIElement page)
    {
        if (KeepPages) page.Visibility = Visibility.Collapsed; else Children.Remove(page);
    }
}

/// <summary>
/// Progress in real steps. Finished steps are filled; the current one shimmers because nobody knows how long it takes. With one step and
/// a known share, it is an ordinary progress bar.
/// </summary>
public sealed class StepTrack : FrameworkElement
{
    private static DependencyProperty Register<T>(string name, T value, PropertyChangedCallback? changed = null) =>
        DependencyProperty.Register(name, typeof(T), typeof(StepTrack), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender, changed));

    public static readonly DependencyProperty StepsProperty = Register(nameof(Steps), 1);
    public static readonly DependencyProperty IsBusyProperty = Register(nameof(IsBusy), false, (d, _) => ((StepTrack)d).UpdateShimmer());
    public static readonly DependencyProperty InkProperty = Register<Brush?>(nameof(Ink), null);
    public static readonly DependencyProperty GroundProperty = Register<Brush?>(nameof(Ground), null);
    private static readonly DependencyProperty FilledProperty = Register("Filled", 0.0), PhaseProperty = Register("Phase", 0.0);

    private Window? _window;

    public StepTrack()
    {
        Height = 4;
        IsHitTestVisible = false;
        SetResourceReference(InkProperty, "Desky.Brand");
        SetResourceReference(GroundProperty, "Desky.Track");
        IsVisibleChanged += (_, _) => UpdateShimmer();
        Loaded += (_, _) => { _window = Window.GetWindow(this); if (_window is not null) _window.StateChanged += OnWindowState; UpdateShimmer(); };
        Unloaded += (_, _) => { if (_window is not null) _window.StateChanged -= OnWindowState; _window = null; UpdateShimmer(); };
    }

    public int Steps { get => (int)GetValue(StepsProperty); set => SetValue(StepsProperty, value); }
    /// <summary>The first unfinished step is running.</summary>
    public bool IsBusy { get => (bool)GetValue(IsBusyProperty); set => SetValue(IsBusyProperty, value); }
    public Brush? Ink { get => (Brush?)GetValue(InkProperty); set => SetValue(InkProperty, value); }
    public Brush? Ground { get => (Brush?)GetValue(GroundProperty); set => SetValue(GroundProperty, value); }

    /// <summary>Number of finished steps, or a measured share of one.</summary>
    public void Fill(double steps, bool animate = true)
    {
        if (animate) Motion.Spring(this, FilledProperty, steps, Feel.Smooth); else Motion.Set(this, FilledProperty, steps);
    }

    private void OnWindowState(object? sender, EventArgs e) => UpdateShimmer();

    // Runs only while something is really in progress and can be seen.
    private void UpdateShimmer()
    {
        var run = IsBusy && IsVisible && IsLoaded && Motion.Allowed && _window is not { WindowState: WindowState.Minimized };
        BeginAnimation(PhaseProperty, run ? new DoubleAnimation(0, 1, TimeSpan.FromSeconds(1.25)) { RepeatBehavior = RepeatBehavior.Forever } : null);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var steps = Math.Max(1, Steps);
        const double gap = 5;
        var width = (ActualWidth - gap * (steps - 1)) / steps;
        if (width <= 1) return;
        var filled = (double)GetValue(FilledProperty);
        var current = Math.Clamp((int)Math.Floor(filled + 0.02), 0, steps - 1);
        for (var i = 0; i < steps; i++)
        {
            var rect = new Rect(i * (width + gap), 0, width, ActualHeight);
            var clip = new RectangleGeometry(rect, ActualHeight / 2, ActualHeight / 2);
            dc.PushClip(clip);
            dc.DrawRectangle(Ground, null, rect);
            var share = Math.Clamp(filled - i, 0, 1);
            if (share > 0) dc.DrawRectangle(Ink, null, rect with { Width = width * share });
            if (IsBusy && i == current && share < 0.98)
            {
                if (Motion.Allowed)
                {
                    var phase = (double)GetValue(PhaseProperty);
                    var band = Math.Max(24, width * 0.55);
                    var x = rect.X - band + (width + band) * phase;
                    dc.PushOpacityMask(new LinearGradientBrush([new(Colors.Transparent, 0), new(Colors.Black, 0.5), new(Colors.Transparent, 1)], new Point(x, 0), new Point(x + band, 0)) { MappingMode = BrushMappingMode.Absolute });
                    dc.DrawRectangle(Ink, null, rect);
                    dc.Pop();
                }
                else { dc.PushOpacity(0.5); dc.DrawRectangle(Ink, null, rect); dc.Pop(); }
            }
            dc.Pop();
        }
    }
}

/// <summary>A small round mark that draws its sign: a tick, a cross line or an arrow back.</summary>
public sealed class Badge : FrameworkElement
{
    internal enum Sign { Success, Failure, Reverted }

    private static readonly DependencyProperty DrawnProperty = DependencyProperty.Register("Drawn", typeof(double), typeof(Badge), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    private static readonly DependencyProperty InkProperty = DependencyProperty.Register("Ink", typeof(Brush), typeof(Badge), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    private static readonly DependencyProperty OnInkProperty = DependencyProperty.Register("OnInk", typeof(Brush), typeof(Badge), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    private static readonly PathGeometry Tick = PathGeometry.CreateFromGeometry(Geometry.Parse("M6,12.6 L10.2,16.6 L18,8")),
        Mark = PathGeometry.CreateFromGeometry(Geometry.Parse("M12,6.5 L12,13")), Arrow = PathGeometry.CreateFromGeometry(Geometry.Parse("M17.5,15.5 A5.6,5.6 0 1 0 7,10.6 M6.4,6.6 L6.9,11 L11.2,10.4"));
    private Sign _sign;

    public Badge()
    {
        (Width, Height, Opacity, IsHitTestVisible) = (24, 24, 0, false);
        SetResourceReference(OnInkProperty, "Desky.Window");
    }

    /// <param name="delay">Milliseconds until the thing it is attached to has arrived.</param>
    internal void Play(Sign sign, double delay = 0)
    {
        _sign = sign;
        if (!Motion.Allowed) delay = 0;
        SetResourceReference(InkProperty, sign switch { Sign.Success => "Desky.Good", Sign.Failure => "Desky.Bad", _ => "Desky.Caution" });
        BeginAnimation(OpacityProperty, null);
        Opacity = 0;
        Motion.Fade(this, 1, null, 140, delay);
        var draw = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(Motion.Allowed ? 360 : 1)) { BeginTime = TimeSpan.FromMilliseconds(delay + (Motion.Allowed ? 60 : 0)), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } };
        BeginAnimation(DrawnProperty, draw);
        if (!Motion.Allowed) return;
        var (scale, _) = Motion.Transforms(this);
        var grow = new DoubleAnimation(0.4, 1, TimeSpan.FromMilliseconds(380)) { BeginTime = TimeSpan.FromMilliseconds(delay), EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.5 } };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
    }

    internal void Hide() => Motion.Fade(this, 0, null, 200);

    protected override void OnRender(DrawingContext dc)
    {
        var ink = (Brush?)GetValue(InkProperty);
        if (ink is null) return;
        dc.DrawEllipse(ink, new Pen((Brush?)GetValue(OnInkProperty), 2), new Point(12, 12), 12, 12);
        var drawn = (double)GetValue(DrawnProperty);
        if (drawn <= 0) return;
        var path = _sign switch { Sign.Success => Tick, Sign.Failure => Mark, _ => Arrow };
        const double length = 14; // Longer than every sign, in units of the pen's width.
        var pen = new Pen((Brush?)GetValue(OnInkProperty), 2.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        if (drawn < 1) (pen.DashStyle, pen.DashCap) = (new DashStyle([length * drawn, length * 2], 0), PenLineCap.Flat);
        dc.DrawGeometry(null, pen, path);
        if (_sign == Sign.Failure && drawn >= 1) dc.DrawEllipse((Brush?)GetValue(OnInkProperty), null, new Point(12, 17), 1.4, 1.4);
    }
}
