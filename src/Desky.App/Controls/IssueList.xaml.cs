using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Threading;
using Desky.App.Theme;
using Desky.Core;

namespace Desky.App.Controls;

/// <param name="Action">What the button does; the message has no button without it.</param>
/// <param name="Dismiss">Null for conditions that stay until they are fixed.</param>
internal sealed record IssueRow(Issue Issue, string? ActionText = null, Action? Action = null, Action? Dismiss = null);

/// <summary>Messages that open and close in place. Messages that stay keep their card, and with it the keyboard focus.</summary>
public partial class IssueList : StackPanel
{
    private readonly List<(Issue Issue, Reveal Shell)> _shown = [];

    public IssueList() => InitializeComponent();

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    internal void Show(params Issue[] issues) => Show(issues.Select(i => new IssueRow(i)).ToList());

    internal void Show(IReadOnlyList<IssueRow> rows)
    {
        foreach (var old in _shown.Where(s => rows.All(r => r.Issue != s.Issue)).ToList())
        {
            _shown.Remove(old);
            old.Shell.IsHitTestVisible = false;
            old.Shell.Closed += () => Children.Remove(old.Shell);
            old.Shell.IsOpen = false;
        }
        var added = false;
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (_shown.Any(s => s.Issue == row.Issue)) continue;
            added = true;
            var card = new IssueCard(row);
            var shell = new Reveal { Child = card, IsOpen = !IsLoaded };
            _shown.Insert(Math.Min(i, _shown.Count), (row.Issue, shell));
            Children.Insert(Math.Min(i, Children.Count), shell);
            if (!shell.IsOpen) Dispatcher.InvokeAsync(() =>
            {
                shell.IsOpen = true;
                if (row.Issue.Severity == IssueSeverity.Error) Motion.Shake(card);
            }, DispatcherPriority.Loaded);
        }
        // LiveSetting alone announces nothing: WPF needs the event.
        if (added) UIElementAutomationPeer.FromElement(this)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
