using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Desky.App.Theme;

internal static class FocusHelper
{
    /// <summary>
    /// Moves keyboard focus to the first control inside. Unlike MoveFocus, this draws the focus ring only for people who are using the
    /// keyboard, and it respects the selected option of a radio group.
    /// </summary>
    public static bool FocusFirst(this FrameworkElement root) => Find(root) is { } control && control.Focus();

    private static Control? Find(DependencyObject parent)
    {
        RadioButton? firstChoice = null;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is UIElement { IsVisible: false } or UIElement { IsEnabled: false }) continue;
            if (child is RadioButton { IsChecked: not true } choice) { firstChoice ??= choice; continue; }
            if (child is Control { Focusable: true, IsTabStop: true } control and not ScrollViewer) return control;
            if (Find(child) is { } inner) return inner;
        }
        return firstChoice;
    }
}
