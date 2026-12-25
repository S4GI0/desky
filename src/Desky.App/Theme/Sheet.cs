using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Desky.App.Theme;

/// <summary>Content of a dialog. It opens as a pane inside the main window, or in a small window of its own when that one is closed.</summary>
public class Sheet : UserControl
{
    internal event Action<bool>? Finished;
    /// <summary>Shown to screen readers when the sheet opens, and as the title of a separate window.</summary>
    public string Title { get; protected set; } = "Desky";

    protected Sheet()
    {
        Focusable = false;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && !HasOpenList(e.OriginalSource as DependencyObject)) { e.Handled = true; Close(false); } };
    }

    protected void Close(bool result) => Finished?.Invoke(result);

    private static bool HasOpenList(DependencyObject? element)
    {
        for (; element is Visual; element = VisualTreeHelper.GetParent(element) ?? (element as FrameworkElement)?.Parent)
            if (element is ComboBox { IsDropDownOpen: true } or ComboBoxItem) return true;
        return false;
    }
}

/// <summary>Shows sheets above a scene. What is behind stays visible, dimmed, and shines blurred through the pane.</summary>
public sealed class SheetLayer : Grid
{
    private readonly List<(Grid Root, Sheet Sheet, Action<bool> Finish)> _open = [];

    public FrameworkElement? Scene { get; set; }
    public bool IsOpen => _open.Count > 0;

    public SheetLayer() => Unloaded += (_, _) => { foreach (var (_, _, finish) in _open.ToList()) finish(false); };

    internal Task<bool> ShowAsync(Sheet sheet)
    {
        var result = new TaskCompletionSource<bool>();
        var focused = Keyboard.FocusedElement;
        var scrim = new Border { Opacity = 0 };
        scrim.SetResourceReference(Border.BackgroundProperty, "Desky.Scrim");
        var pane = new Glass { Radius = 24, HeightAbove = 18, IsLit = false, Child = sheet, Behind = Scene, MaxWidth = double.IsInfinity(sheet.MaxWidth) ? 520 : sheet.MaxWidth, Margin = new Thickness(16, 52, 16, 16), VerticalAlignment = VerticalAlignment.Center, Opacity = 0 };
        pane.SetResourceReference(Glass.FillProperty, "Desky.Glass.Sheet");
        AutomationProperties.SetIsDialog(sheet, true);
        AutomationProperties.SetName(sheet, sheet.Title);
        var root = new Grid { Children = { scrim, pane } };
        KeyboardNavigation.SetTabNavigation(root, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetControlTabNavigation(root, KeyboardNavigationMode.Cycle);

        void Finish(bool answer)
        {
            if (_open.RemoveAll(o => o.Root == root) == 0) return;
            sheet.Finished -= Finish;
            root.IsHitTestVisible = false;
            if (_open.Count > 0) _open[^1].Sheet.IsEnabled = true;
            // The answer counts now; leaving the screen is only for the eye.
            Motion.Fade(scrim, 0, null, 180);
            Motion.Scale(pane, 0.95, Feel.Quick);
            Motion.Fade(pane, 0, () => Children.Remove(root), 140);
            if (focused is UIElement { IsVisible: true } element) element.Focus();
            result.TrySetResult(answer);
        }

        foreach (var (_, below, _) in _open) below.IsEnabled = false;
        _open.Add((root, sheet, Finish));
        sheet.Finished += Finish;
        Children.Add(root);
        var (scale, offset) = Motion.Transforms(pane);
        Motion.Set(scale, ScaleTransform.ScaleXProperty, Motion.Allowed ? 0.92 : 1);
        Motion.Set(scale, ScaleTransform.ScaleYProperty, Motion.Allowed ? 0.92 : 1);
        Motion.Set(offset, TranslateTransform.YProperty, Motion.Allowed ? 18 : 0);
        Motion.Fade(scrim, 1, null, 220);
        Motion.Fade(pane, 1, null, 160);
        Motion.Spring(scale, ScaleTransform.ScaleXProperty, 1, Feel.Smooth);
        Motion.Spring(scale, ScaleTransform.ScaleYProperty, 1, Feel.Smooth);
        Motion.Spring(offset, TranslateTransform.YProperty, 0, Feel.Smooth, pane.Resample);
        return result.Task;
    }

    /// <summary>For questions while the main window is closed or minimized, for example after a shortcut.</summary>
    internal static bool ShowWindow(Sheet sheet, double width)
    {
        var window = new DeskyWindow { Title = sheet.Title, Width = width, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterScreen,
            MaxHeight = SystemParameters.WorkArea.Height - 24, Content = new Border { Child = sheet, Padding = new Thickness(0, 24, 0, 0) } };
        sheet.Finished += answer => window.DialogResult = answer;
        // Asked from the tray or a shortcut, it could otherwise open behind other windows.
        window.Loaded += (_, _) => window.Topmost = true;
        return window.ShowDialog() == true;
    }
}
