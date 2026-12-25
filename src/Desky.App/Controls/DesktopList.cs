using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Desky.App.Theme;

namespace Desky.App.Controls;

/// <summary>
/// All desktops. A lens lies over the one in use. During a switch it leans towards the destination, and it moves there only when the
/// switch has succeeded. Rows that are added, removed or moved glide to their place.
/// </summary>
public sealed class DesktopList : Grid
{
    private const double Inset = 5, LeanDistance = 8;
    private static readonly DependencyProperty TopEdgeProperty = Edge("TopEdge"), BottomEdgeProperty = Edge("BottomEdge");
    private static DependencyProperty Edge(string name) => DependencyProperty.Register(name, typeof(double), typeof(DesktopList), new PropertyMetadata(0.0, (d, _) => ((DesktopList)d).Draw()));

    private readonly Glass _lens = new() { Radius = 14, HeightAbove = 4, IsLit = false, Opacity = 0, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Top };
    private readonly StackPanel _rows = new();
    private readonly List<(Guid Id, DesktopRow Row, Reveal Shell)> _entries = [];
    private Guid? _active, _target;
    private bool _placed;

    internal Action<ProfileRow> SwitchRequested = _ => { }, LocateRequested = _ => { };
    internal Action<ProfileRow, UIElement> MoreRequested = (_, _) => { };

    public DesktopList()
    {
        _lens.SetResourceReference(Glass.FillProperty, "Desky.Glass.Row");
        AutomationProperties.SetName(this, "Your desktops");
        Children.Add(_lens);
        Children.Add(_rows);
        _rows.SizeChanged += (_, _) => Follow(animate: false);
    }

    internal void Show(IReadOnlyList<ProfileRow> rows)
    {
        var tops = _entries.ToDictionary(e => e.Id, e => e.Shell.IsLoaded ? e.Shell.TranslatePoint(default, _rows).Y : double.NaN);
        foreach (var gone in _entries.Where(e => rows.All(r => r.Profile.Id != e.Id)).ToList())
        {
            _entries.Remove(gone);
            gone.Row.IsEnabled = false;
            gone.Shell.Closed += () => _rows.Children.Remove(gone.Shell);
            gone.Shell.IsOpen = false;
        }
        var moved = false;
        for (var i = 0; i < rows.Count; i++)
        {
            var data = rows[i];
            var at = _entries.FindIndex(e => e.Id == data.Profile.Id);
            if (at < 0)
            {
                var row = new DesktopRow(r => SwitchRequested(r), r => LocateRequested(r), (r, button) => MoreRequested(r, button));
                var shell = new Reveal { Child = row, IsOpen = !_placed };
                _entries.Insert(i, (data.Profile.Id, row, shell));
                _rows.Children.Insert(i == 0 ? 0 : _rows.Children.IndexOf(_entries[i - 1].Shell) + 1, shell);
                if (_placed) Dispatcher.InvokeAsync(() => shell.IsOpen = true, DispatcherPriority.Loaded);
            }
            else if (at != i)
            {
                var entry = _entries[at];
                _entries.RemoveAt(at);
                _entries.Insert(i, entry);
                _rows.Children.Remove(entry.Shell);
                _rows.Children.Insert(i == 0 ? 0 : _rows.Children.IndexOf(_entries[i - 1].Shell) + 1, entry.Shell);
                moved = true;
            }
            _entries[i].Row.Show(data);
        }
        _placed |= rows.Count > 0;
        if (moved) Glide(tops);

        var active = rows.FirstOrDefault(r => r.IsActive)?.Profile.Id;
        var changed = active != _active;
        _active = active;
        if (changed || moved) Dispatcher.InvokeAsync(() => Follow(animate: IsLoaded && IsVisible), DispatcherPriority.Loaded);
    }

    /// <summary>The destination while a switch is running, null when it is over.</summary>
    internal void Aim(Guid? target)
    {
        _target = target;
        Follow(animate: true);
    }

    private void Glide(Dictionary<Guid, double> tops)
    {
        var focused = System.Windows.Input.Keyboard.FocusedElement as FrameworkElement;
        _rows.UpdateLayout();
        foreach (var (id, _, shell) in _entries)
        {
            if (!tops.TryGetValue(id, out var before) || !double.IsFinite(before)) continue;
            var (_, offset) = Motion.Transforms(shell);
            var now = shell.TranslatePoint(default, _rows).Y - offset.Y;
            if (Math.Abs(before - now) < 0.5 || !Motion.Allowed) continue;
            Motion.Set(offset, TranslateTransform.YProperty, before - now);
            Motion.Spring(offset, TranslateTransform.YProperty, 0, Feel.Smooth);
        }
        focused?.Focus();
    }

    private (double Top, double Bottom)? PlaceOf(Guid? id)
    {
        if (_entries.FirstOrDefault(e => e.Id == id).Shell is not { ActualHeight: > 0 } shell) return null;
        // Where the row belongs, even while it is still gliding there.
        var top = shell.TranslatePoint(default, _rows).Y - Motion.Transforms(shell).Offset.Y;
        return (top + Inset, top + shell.ActualHeight - Inset);
    }

    private void Follow(bool animate)
    {
        if (PlaceOf(_active) is not { } place) { Motion.Fade(_lens, 0); return; }
        var (top, bottom) = place;
        if (_target is not null && PlaceOf(_target) is { } aim)
        {
            if (aim.Top > top) bottom += LeanDistance; else top -= LeanDistance;
        }
        if (_lens.Opacity == 0) { animate = false; Motion.Fade(_lens, 1); }
        if (animate)
        {
            var down = bottom > (double)GetValue(BottomEdgeProperty);
            Motion.Spring(this, TopEdgeProperty, top, down ? new Feel(14, 0.9) : new Feel(23, 0.82));
            Motion.Spring(this, BottomEdgeProperty, bottom, down ? new Feel(23, 0.82) : new Feel(14, 0.9));
        }
        else { Motion.Set(this, TopEdgeProperty, top); Motion.Set(this, BottomEdgeProperty, bottom); }
    }

    private void Draw()
    {
        var (top, bottom) = ((double)GetValue(TopEdgeProperty), (double)GetValue(BottomEdgeProperty));
        _lens.Margin = new Thickness(Inset, Math.Max(0, top), Inset, 0);
        _lens.Height = Math.Max(0, bottom - top);
    }
}
