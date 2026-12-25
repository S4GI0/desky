using System.Windows;
using Desky.App.Theme;

namespace Desky.App;

/// <summary>Confirmation in Desky's own look. The button names the action instead of saying "OK".</summary>
public partial class MessageDialog : Sheet
{
    private MessageDialog(string title, string heading, string message, string? path, string confirm, bool canCancel)
    {
        InitializeComponent();
        Title = title;
        Heading.Text = heading;
        Message.Text = message;
        PathLine.Text = path;
        PathBox.Visibility = path is null ? Visibility.Collapsed : Visibility.Visible;
        Confirm.Content = confirm;
        Cancel.Visibility = canCancel ? Visibility.Visible : Visibility.Collapsed;
        Loaded += (_, _) => (canCancel ? Cancel : Confirm).Focus();
    }

    /// <param name="window">Null opens a small window of its own.</param>
    internal static Task<bool> AskAsync(MainWindow? window, string heading, string message, string confirm, string? path = null)
    {
        var dialog = new MessageDialog("Desky", heading, message, path, confirm, canCancel: true);
        return window is null ? Task.FromResult(SheetLayer.ShowWindow(dialog, 440)) : window.ShowSheetAsync(dialog);
    }

    internal static void Tell(string heading, string message) => SheetLayer.ShowWindow(new MessageDialog("Desky", heading, message, null, "Close", canCancel: false), 440);

    private void OnConfirm(object sender, RoutedEventArgs e) => Close(true);
    private void OnCancel(object sender, RoutedEventArgs e) => Close(false);
}
