using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace Desky.App;

public partial class AboutPage : UserControl
{
    internal AboutPage()
    {
        InitializeComponent();
        VersionText.Text = $"Version {Services.Version}";
    }

    private void OnLicense(object sender, RoutedEventArgs e) => ShowText("License", "LICENSE");
    private void OnNotices(object sender, RoutedEventArgs e) => ShowText("Third-party notices", "NOTICES");
    private void OnPrivacy(object sender, RoutedEventArgs e) => ShowText("Privacy details", "PRIVACY");

    /// <summary>The texts are inside Desky.exe: opening a web page would contradict what this page says.</summary>
    private void ShowText(string title, string file)
    {
        using var reader = new StreamReader(Application.GetResourceStream(new Uri($"pack://application:,,,/Legal/{file}.txt")).Stream);
        // Rejoin lines that were wrapped by hand for a text editor; keep paragraphs, headings and lists.
        var content = Regex.Replace(reader.ReadToEnd().Replace("\r", ""), @"(?<=\S)\n(?=[A-Za-z""(])", " ");
        if (Window.GetWindow(this) is MainWindow window) _ = window.ShowSheetAsync(new TextSheet(title, content));
    }
}
