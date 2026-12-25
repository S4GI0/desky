using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Desky.App.Theme;

/// <summary>How a spring behaves. Speed is its natural frequency in radians per second, damping 1 means "no overshoot".</summary>
internal readonly record struct Feel(double Speed, double Damping)
{
    /// <summary>Small feedback: presses, switches, highlights.</summary>
    public static readonly Feel Quick = new(30, 0.86);
    /// <summary>Things that travel: selection, pages, sheets.</summary>
    public static readonly Feel Smooth = new(17, 0.92);
    /// <summary>A little overshoot, only for confirmed results.</summary>
    public static readonly Feel Lively = new(17, 0.66);
}

/// <summary>
/// All movement in Desky goes through here. Springs start from the current value and the current speed, so a new target can arrive at
/// any time without a jump. With reduced motion, values change at once and only short fades remain.
/// </summary>
internal static class Motion
{
    private static readonly ConditionalWeakTable<DependencyObject, Dictionary<DependencyProperty, (Spring Spring, TimeSpan Start)>> Running = [];

    /// <summary>The setting in Desky. Windows' own "Animation effects" setting counts too.</summary>
    public static bool Reduce { get; set; }
    public static bool Allowed => !Reduce && SystemParameters.ClientAreaAnimation;

    private static TimeSpan Now => TimeSpan.FromMilliseconds(Environment.TickCount64);

    public static void Spring<T>(T target, DependencyProperty property, double to, Feel feel, Action? done = null) where T : DependencyObject, IAnimatable
    {
        var known = Running.GetOrCreateValue(target);
        if (!Allowed) { known.Remove(property); target.BeginAnimation(property, null); target.SetValue(property, to); done?.Invoke(); return; }
        var from = (double)target.GetValue(property);
        if (!double.IsFinite(from)) from = to;
        var velocity = 0.0;
        if (known.TryGetValue(property, out var before))
        {
            var elapsed = Now - before.Start;
            if (elapsed < before.Spring.Duration.TimeSpan)
            {
                if (before.Spring.To == to && done is null) return;
                velocity = before.Spring.VelocityAt(elapsed.TotalSeconds);
            }
        }
        var spring = new Spring { From = from, To = to, Velocity = velocity, Speed = feel.Speed, Damping = feel.Damping };
        spring.Duration = TimeSpan.FromSeconds(7 / (feel.Speed * feel.Damping));
        known[property] = (spring, Now);
        // The callback belongs to this movement only: if another one replaced it, nothing has arrived yet.
        if (done is not null) spring.Completed += (_, _) => { if (known.TryGetValue(property, out var last) && ReferenceEquals(last.Spring, spring)) done(); };
        target.BeginAnimation(property, spring, HandoffBehavior.SnapshotAndReplace);
    }

    /// <summary>Puts a value in place without movement and stops whatever was moving it.</summary>
    public static void Set<T>(T target, DependencyProperty property, double value) where T : DependencyObject, IAnimatable
    {
        if (Running.TryGetValue(target, out var known)) known.Remove(property);
        target.BeginAnimation(property, null);
        target.SetValue(property, value);
    }

    public static void Fade(UIElement element, double to, Action? done = null, double milliseconds = 180, double delay = 0)
    {
        if (!Allowed) (milliseconds, delay) = (90, 0);
        var fade = new DoubleAnimation(to, TimeSpan.FromMilliseconds(milliseconds)) { BeginTime = TimeSpan.FromMilliseconds(delay), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        FadeId.SetValue(element, fade);
        if (done is not null) fade.Completed += (_, _) => { if (ReferenceEquals(FadeId.GetValue(element), fade)) done(); };
        element.BeginAnimation(UIElement.OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
    }

    private static class FadeId
    {
        private static readonly DependencyProperty Property = DependencyProperty.RegisterAttached("CurrentFade", typeof(object), typeof(Motion));
        public static void SetValue(DependencyObject o, object value) => o.SetValue(Property, value);
        public static object GetValue(DependencyObject o) => o.GetValue(Property);
    }

    /// <summary>Lets something appear or disappear in place, with a slight change of size. Callable at any time, also half way.</summary>
    public static void Show(FrameworkElement element, bool visible, bool animate = true, double delay = 0)
    {
        if (ShownProperty.Get(element) is { } known && known == visible) return;
        var first = ShownProperty.Get(element) is null;
        ShownProperty.Set(element, visible);
        var (scale, _) = Transforms(element);
        if (first && element.Visibility != Visibility.Visible) { element.Opacity = 0; scale.ScaleX = scale.ScaleY = 0.9; }
        element.IsHitTestVisible = visible;
        if (!animate || !element.IsLoaded)
        {
            element.BeginAnimation(UIElement.OpacityProperty, null);
            element.Opacity = visible ? 1 : 0;
            Set(scale, ScaleTransform.ScaleXProperty, 1);
            Set(scale, ScaleTransform.ScaleYProperty, 1);
            element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            return;
        }
        if (visible) element.Visibility = Visibility.Visible;
        Fade(element, visible ? 1 : 0, () => { if (ShownProperty.Get(element) == false) element.Visibility = Visibility.Collapsed; }, visible ? 200 : 120, delay);
        Scale(element, visible ? 1 : 0.9, visible ? Feel.Smooth : Feel.Quick);
    }

    private static class ShownProperty
    {
        private static readonly DependencyProperty Property = DependencyProperty.RegisterAttached("Shown", typeof(bool?), typeof(Motion));
        public static bool? Get(DependencyObject o) => (bool?)o.GetValue(Property);
        public static void Set(DependencyObject o, bool value) => o.SetValue(Property, value);
    }

    /// <summary>The element's own scale and offset, created on first use.</summary>
    public static (ScaleTransform Scale, TranslateTransform Offset) Transforms(UIElement element)
    {
        if (element.RenderTransform is TransformGroup { Children: [ScaleTransform s, TranslateTransform t] } known && !known.IsFrozen) return (s, t);
        var (scale, offset) = (new ScaleTransform(), new TranslateTransform());
        element.RenderTransform = new TransformGroup { Children = { scale, offset } };
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        return (scale, offset);
    }

    public static void Scale(UIElement element, double to, Feel feel)
    {
        var (scale, _) = Transforms(element);
        Spring(scale, ScaleTransform.ScaleXProperty, to, feel);
        Spring(scale, ScaleTransform.ScaleYProperty, to, feel);
    }

    /// <summary>"No": a short sideways movement that ends where it started.</summary>
    public static void Shake(UIElement element)
    {
        if (!Allowed) return;
        var (_, offset) = Transforms(element);
        var shake = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(420) };
        double[] stops = [0, -7, 6, -4, 2, 0];
        for (var i = 0; i < stops.Length; i++) shake.KeyFrames.Add(new EasingDoubleKeyFrame(stops[i], KeyTime.FromPercent(i / 5.0), new SineEase { EasingMode = EasingMode.EaseInOut }));
        offset.BeginAnimation(TranslateTransform.XProperty, shake);
    }
}

/// <summary>A damped spring, solved exactly, so its value and speed are known at every moment.</summary>
internal sealed class Spring : DoubleAnimationBase
{
    public static readonly DependencyProperty FromProperty = Register(nameof(From)), ToProperty = Register(nameof(To)), VelocityProperty = Register(nameof(Velocity)),
        SpeedProperty = Register(nameof(Speed)), DampingProperty = Register(nameof(Damping));

    private static DependencyProperty Register(string name) => DependencyProperty.Register(name, typeof(double), typeof(Spring));

    public double From { get => (double)GetValue(FromProperty); set => SetValue(FromProperty, value); }
    public double To { get => (double)GetValue(ToProperty); set => SetValue(ToProperty, value); }
    public double Velocity { get => (double)GetValue(VelocityProperty); set => SetValue(VelocityProperty, value); }
    public double Speed { get => (double)GetValue(SpeedProperty); set => SetValue(SpeedProperty, value); }
    public double Damping { get => (double)GetValue(DampingProperty); set => SetValue(DampingProperty, value); }

    protected override Freezable CreateInstanceCore() => new Spring();

    protected override double GetCurrentValueCore(double origin, double destination, AnimationClock clock) =>
        clock.CurrentProgress is 1.0 ? To : ValueAt(clock.CurrentTime?.TotalSeconds ?? 0);

    // Damping is always below 1 here, so the solution is a decaying wave.
    private (double Decay, double Wave, double A, double B) Solve()
    {
        var decay = Damping * Speed;
        var wave = Speed * Math.Sqrt(1 - Damping * Damping);
        var a = From - To;
        return (decay, wave, a, (Velocity + decay * a) / wave);
    }

    private double ValueAt(double t)
    {
        var (decay, wave, a, b) = Solve();
        return To + Math.Exp(-decay * t) * (a * Math.Cos(wave * t) + b * Math.Sin(wave * t));
    }

    public double VelocityAt(double t)
    {
        var (decay, wave, a, b) = Solve();
        return Math.Exp(-decay * t) * ((b * wave - decay * a) * Math.Cos(wave * t) - (a * wave + decay * b) * Math.Sin(wave * t));
    }
}
