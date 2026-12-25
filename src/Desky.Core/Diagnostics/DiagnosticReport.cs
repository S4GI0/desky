using System.Text;
using Desky.Core.Layout;
using Desky.Core.Profiles;

namespace Desky.Core.Diagnostics;

/// <summary>Plain-text report the user can attach to a bug report. Built from counts and codes, so there are no names or paths to redact.</summary>
public static class DiagnosticReport
{
    public static string Build(
        string appVersion, string osVersion, DeskySettings settings, DesktopProfile? active, DisplayTopology? topology,
        Func<Guid, ProfileLayouts> layouts, IReadOnlyList<string> compatibilityCodes, IReadOnlyList<string> log)
    {
        var text = new StringBuilder();
        text.AppendLine("Desky diagnostic report");
        text.AppendLine("Contains no file names, folder paths, desktop names or user names. Read it before you share it.").AppendLine();
        text.AppendLine($"Desky: {appVersion}").AppendLine($"Windows: {osVersion}");
        text.AppendLine($"Quick switch: {settings.QuickSwitchMode}; Explorer restart allowed: {settings.AllowExplorerRestart}");
        text.AppendLine($"Compatibility notes: {(compatibilityCodes.Count == 0 ? "none" : string.Join(", ", compatibilityCodes))}").AppendLine();
        text.AppendLine($"Desktops: {settings.Profiles.Count}");
        for (var i = 0; i < settings.Profiles.Count; i++)
        {
            var profile = settings.Profiles[i];
            var saved = layouts(profile.Id).Layouts;
            text.AppendLine($"  #{i + 1}{(profile.Id == active?.Id ? " active" : "")}: {KindOf(profile.Path)}, layouts: " +
                (saved.Count == 0 ? "none" : string.Join(", ", saved.Select(l => $"{l.Items.Count} icons on {l.Topology.Monitors.Count} display(s)"))));
        }
        if (active is null) text.AppendLine("  The current desktop is not one of Desky's.");
        text.AppendLine().AppendLine("Displays:");
        foreach (var m in topology?.Monitors ?? [])
            text.AppendLine($"  {m.Bounds.Width}x{m.Bounds.Height} at {m.Bounds.Left},{m.Bounds.Top}, {m.Dpi} DPI{(m.IsPrimary ? ", primary" : "")}");
        text.AppendLine().AppendLine("Recent events:");
        foreach (var line in log) text.Append("  ").AppendLine(line);
        return text.ToString();
    }

    private static string KindOf(string path) => path.StartsWith(@"\\", StringComparison.Ordinal) ? "network path" : "drive path";
}
