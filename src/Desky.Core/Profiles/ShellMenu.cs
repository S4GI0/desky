using Desky.Core.Ipc;

namespace Desky.Core.Profiles;

public sealed record ShellMenuItem(string Label, AppCommand Command, bool IsActive = false);

/// <summary>
/// What Desky shows in the right-click menu of the desktop. Only decides; writing it down is up to the Windows part.
/// A command names a desktop by its id or its role. Names appear in labels only.
/// </summary>
/// <param name="Choose">"Choose Desktop", or empty if there is at most one local desktop.</param>
/// <param name="DesktopPath">The folder whose entry in File Explorer gets the menu too.</param>
public sealed record ShellMenu(IReadOnlyList<ShellMenuItem> Choose, ShellMenuItem? Switch, string DesktopPath)
{
    public const string ChooseLabel = "Choose Desktop";

    public bool IsEmpty => Switch is null;

    public static ShellMenu For(DeskySettings settings, Guid? activeId, string desktopPath)
    {
        var universal = settings.Profiles.FirstOrDefault(p => p.Id == settings.UniversalProfileId);
        var locals = ProfileManager.Locals(settings).ToList();
        var quick = QuickAction(settings, activeId, universal, locals);
        IEnumerable<DesktopProfile> all = universal is null ? locals : [universal, .. locals];
        return new(locals.Count < 2 || quick is null ? [] : all.Select(p => new ShellMenuItem(LabelFor(p.Name), new AppCommand(AppAction.Switch, p.Id), p.Id == activeId)).ToList(), quick, desktopPath);
    }

    private static ShellMenuItem? QuickAction(DeskySettings settings, Guid? activeId, DesktopProfile? universal, List<DesktopProfile> locals)
    {
        if (universal is not null)
        {
            if (activeId != universal.Id) return new("Switch to Universal Desktop", new(AppAction.SwitchToUniversal));
            return locals.Count > 0 ? new("Switch to Local Desktop", new(AppAction.SwitchToLocal)) : null;
        }
        // Only local desktops: back to the one before, by name, because "Local Desktop" could be any of them.
        var others = locals.Where(p => p.Id != activeId).ToList();
        return (others.FirstOrDefault(p => p.Id == settings.PreviousProfileId) ?? others.FirstOrDefault()) is { } other
            ? new($"Switch to {LabelFor(other.Name)}", new(AppAction.Switch, other.Id)) : null;
    }

    /// <summary>
    /// A name as Windows should show it. "&amp;" would underline a letter, and a text that starts with "@" would make Explorer load
    /// a string from the file named after it.
    /// </summary>
    public static string LabelFor(string name)
    {
        var text = new string(name.Where(c => !char.IsControl(c)).ToArray()).Replace("&", "&&");
        return text.TrimStart().StartsWith('@') ? "\u200E" + text : text;
    }
}
