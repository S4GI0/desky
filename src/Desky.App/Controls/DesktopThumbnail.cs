using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using Desky.App.Theme;
using Desky.Core.Layout;

namespace Desky.App.Controls;

/// <summary>
/// Miniature of a desktop: its monitors, with a mark at every saved icon position. This is real layout data, so users recognize
/// their desktops at a glance. Without a saved layout it shows an empty screen.
/// </summary>
public sealed class DesktopThumbnail : FrameworkElement
{
    private const double ContentScale = 0.9;
    private static readonly PixelRect DefaultScreen = new(0, 0, 1920, 1080);

    public static readonly DependencyProperty LayoutDataProperty = Register(nameof(LayoutData), typeof(IconLayout), null);
    /// <summary>The desktop in use has marks in the brand color; the color comes and goes gently.</summary>
    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.Register(nameof(IsActive), typeof(bool), typeof(DesktopThumbnail), new PropertyMetadata(false, (d, e) =>
    {
        var thumbnail = (DesktopThumbnail)d;
        var to = (bool)e.NewValue ? 1 : 0;
        if (thumbnail.IsLoaded) Motion.Spring(thumbnail, ActivityProperty!, to, Feel.Smooth); else Motion.Set(thumbnail, ActivityProperty!, to);
    }));
    private static readonly DependencyProperty ActivityProperty = Register("Activity", typeof(double), 0.0);
    public static readonly DependencyProperty ScreenProperty = Register(nameof(Screen), typeof(Brush), null);
    public static readonly DependencyProperty MarkProperty = Register(nameof(Mark), typeof(Brush), null);
    public static readonly DependencyProperty ActiveMarkProperty = Register(nameof(ActiveMark), typeof(Brush), null);
    public static readonly DependencyProperty LineProperty = Register(nameof(Line), typeof(Brush), null);
    public static readonly DependencyProperty ShineProperty = Register(nameof(Shine), typeof(Brush), null);

    private static DependencyProperty Register(string name, Type type, object? value) =>
        DependencyProperty.Register(name, type, typeof(DesktopThumbnail), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender));

    public DesktopThumbnail()
    {
        SetResourceReference(ScreenProperty, "Desky.Display");
        SetResourceReference(MarkProperty, "Desky.ScreenIcon");
        SetResourceReference(ActiveMarkProperty, "Desky.Brand");
        SetResourceReference(LineProperty, "Desky.Glass.Edge");
        SetResourceReference(ShineProperty, "Desky.Glass.Rim");
    }

    public IconLayout? LayoutData { get => (IconLayout?)GetValue(LayoutDataProperty); set => SetValue(LayoutDataProperty, value); }
    public bool IsActive { get => (bool)GetValue(IsActiveProperty); set => SetValue(IsActiveProperty, value); }
    public Brush? Screen { get => (Brush?)GetValue(ScreenProperty); set => SetValue(ScreenProperty, value); }
    public Brush? Mark { get => (Brush?)GetValue(MarkProperty); set => SetValue(MarkProperty, value); }
    public Brush? ActiveMark { get => (Brush?)GetValue(ActiveMarkProperty); set => SetValue(ActiveMarkProperty, value); }
    public Brush? Shine { get => (Brush?)GetValue(ShineProperty); set => SetValue(ShineProperty, value); }
    public Brush? Line { get => (Brush?)GetValue(LineProperty); set => SetValue(LineProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        var monitors = LayoutData?.Topology.Monitors is { Count: > 0 } known ? known.Select(m => m.Bounds).ToList() : [DefaultScreen];
        var width = monitors.Max(m => m.Right);
        var height = monitors.Max(m => m.Bottom);
        if (width <= 0 || height <= 0 || ActualWidth <= 0 || ActualHeight <= 0) return;
        var scale = Math.Min(ActualWidth / width, ActualHeight / height);
        var offset = new Vector((ActualWidth - width * scale) / 2, (ActualHeight - height * scale) / 2);
        Point Map(double x, double y) => new Point(x * scale, y * scale) + offset;

        var radius = Math.Clamp(ActualHeight / 14, 3, 8);
        var pen = new Pen(Line, 1);
        foreach (var m in monitors)
        {
            var rect = new Rect(Map(m.Left, m.Top), Map(m.Right, m.Bottom));
            if (monitors.Count > 1) rect.Inflate(-1, -1);
            rect.Inflate(-0.5, -0.5);
            dc.DrawRoundedRectangle(Screen, pen, rect, radius, radius);
            var inner = rect;
            inner.Inflate(-1, -1);
            dc.PushOpacity(0.55);
            dc.DrawRoundedRectangle(null, new Pen(Shine, 1), inner, radius - 1, radius - 1);
            dc.Pop();
            // Taskbar, so the shape reads as a Windows desktop.
            if (ActualHeight >= 60) dc.DrawRoundedRectangle(Mark, null, new Rect(rect.Left + rect.Width * 0.38, rect.Bottom - 6, rect.Width * 0.24, 2), 1, 1);
        }
        if (LayoutData is not { } layout) return;

        var spacing = layout.Spacing.IsValid ? layout.Spacing : new GridSpacing(100, 100);
        var size = Math.Max(2.5, Math.Min(spacing.X, spacing.Y) * scale * 0.55);
        var activity = Math.Clamp((double)GetValue(ActivityProperty), 0, 1);
        foreach (var item in layout.Items)
        {
            // Shrink each screen's content a little so marks at the edge stay clear of the rounded corners.
            var x = item.Position.X + spacing.X / 2.0;
            var y = item.Position.Y + spacing.Y / 2.0;
            if (monitors.FirstOrDefault(m => m.Contains(new PixelPoint((int)x, (int)y))) is not { Width: > 0 } m) continue;
            var middle = Map((m.Left + m.Right) / 2.0, (m.Top + m.Bottom) / 2.0);
            var center = middle + (Map(x, y) - middle) * ContentScale;
            var mark = new Rect(center.X - size / 2, center.Y - size / 2, size, size);
            if (activity < 1) dc.DrawRoundedRectangle(Mark, null, mark, size / 3.5, size / 3.5);
            if (activity <= 0) continue;
            dc.PushOpacity(activity);
            dc.DrawRoundedRectangle(ActiveMark, null, mark, size / 3.5, size / 3.5);
            dc.Pop();
        }
    }

    // Decorative: the name and state are in text next to it.
    protected override AutomationPeer? OnCreateAutomationPeer() => null;
}
