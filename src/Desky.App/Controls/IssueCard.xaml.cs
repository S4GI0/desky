using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Desky.Core;

namespace Desky.App.Controls;

/// <summary>One message: what happened, what to do, and a button if Desky can do it.</summary>
public partial class IssueCard : UserControl
{
    internal IssueCard(IssueRow row)
    {
        InitializeComponent();
        var (sign, color) = row.Issue.Severity switch
        {
            IssueSeverity.Success => ("Icon.Success", "Desky.Good"),
            IssueSeverity.Warning => ("Icon.Warning", "Desky.Caution"),
            IssueSeverity.Error => ("Icon.Error", "Desky.Bad"),
            _ => ("Icon.Info", "Desky.TextMuted"),
        };
        Sign.Data = (Geometry)FindResource(sign);
        Sign.SetResourceReference(TextElement.ForegroundProperty, color);
        Message.Text = row.Issue.Message;
        Hint.Text = row.Issue.Suggestion;
        Hint.Visibility = row.Issue.Suggestion is null ? Visibility.Collapsed : Visibility.Visible;
        Act.Content = row.ActionText;
        Act.Visibility = row.ActionText is null ? Visibility.Collapsed : Visibility.Visible;
        Act.Click += (_, _) => row.Action?.Invoke();
        Dismiss.Visibility = row.Dismiss is null ? Visibility.Collapsed : Visibility.Visible;
        Dismiss.Click += (_, _) => row.Dismiss?.Invoke();
    }
}
