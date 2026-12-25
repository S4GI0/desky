using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Documents;
using Desky.App.Theme;

namespace Desky.App;

/// <summary>A longer text to read, such as the license.</summary>
public partial class TextSheet : Sheet
{
    internal TextSheet(string title, string text)
    {
        InitializeComponent();
        Title = Heading.Text = title;
        foreach (var line in text.ReplaceLineEndings("\n").Split('\n')) Write(line);
        Loaded += (_, _) => Scroller.Focus();
    }

    /// <summary>The documents are written in Markdown. Only the signs that would get in the way of reading are taken out; no word changes.</summary>
    private void Write(string line)
    {
        // The sheet has the title already.
        if (line.StartsWith("# ", StringComparison.Ordinal) && Body.Inlines.Count == 0) return;
        if (line.Length == 0 && Body.Inlines.Count == 0) return;
        var heading = line.StartsWith('#');
        if (line.StartsWith('|'))
        {
            // One line per row of a table, without the line that only draws its head.
            if (line.Trim('|', '-', ' ').Length == 0) return;
            line = "•  " + string.Join(" – ", line.Trim('|').Split('|', StringSplitOptions.TrimEntries));
        }
        line = Link().Replace(line.TrimStart('#').TrimStart(heading ? ' ' : '\0'), "$1").Replace("`", "");
        if (line.StartsWith("- ", StringComparison.Ordinal)) line = "•  " + line[2..];
        Body.Inlines.Add(new Run(line) { FontWeight = heading ? FontWeights.SemiBold : FontWeights.Normal });
        Body.Inlines.Add(new LineBreak());
    }

    [GeneratedRegex(@"\[([^\]]+)\]\([^)]+\)|<(?=https?:)|(?<=https?:\S+)>|\*\*")]
    private static partial Regex Link();

    private void OnClose(object sender, RoutedEventArgs e) => Close(false);
}
