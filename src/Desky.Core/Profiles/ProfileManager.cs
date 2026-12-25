using Desky.Core.FileSystem;

namespace Desky.Core.Profiles;

/// <summary>Rules for the profile list. Works on immutable settings; never touches the desktop or user files.</summary>
public static class ProfileManager
{
    public const int MaxNameLength = 60;

    public static (DeskySettings Settings, DesktopProfile? Profile, Issue? Error) Add(DeskySettings settings, string name, string path, Hotkey? hotkey = null, bool inQuickSwitch = true)
    {
        var profile = new DesktopProfile(Guid.NewGuid(), name.Trim(), PathRules.Normalize(path), inQuickSwitch, hotkey);
        if (Check(settings, profile, pathChanged: true) is { } error) return (settings, null, error);
        return (settings with { Profiles = [.. settings.Profiles, profile] }, profile, null);
    }

    public static (DeskySettings Settings, Issue? Error) Update(DeskySettings settings, DesktopProfile changed, Guid? activeId)
    {
        var current = settings.Profiles.FirstOrDefault(p => p.Id == changed.Id);
        if (current is null) return (settings, Issue.Error("profile.unknown", "This desktop no longer exists."));
        changed = changed with { Name = changed.Name.Trim(), Path = PathRules.Normalize(changed.Path) };
        var moved = !PathRules.AreSame(current.Path, changed.Path);
        if (moved && current.Id == activeId) return (settings, Issue.Error("profile.active", "This desktop is in use.", "Switch to another desktop before you change its folder."));
        if (Check(settings, changed, moved) is { } error) return (settings, error);
        return (settings with { Profiles = settings.Profiles.Select(p => p.Id == changed.Id ? changed : p).ToList() }, null);
    }

    /// <summary>Forgets the profile. Its folder and files stay untouched.</summary>
    public static (DeskySettings Settings, Issue? Error) Remove(DeskySettings settings, Guid id, Guid? activeId)
    {
        var profile = settings.Profiles.FirstOrDefault(p => p.Id == id);
        if (profile is null) return (settings, null);
        if (id == activeId) return (settings, Issue.Error("profile.active", "This desktop is in use.", "Switch to another desktop before you remove it."));
        return (settings with
        {
            Profiles = settings.Profiles.Where(p => p.Id != id).ToList(),
            PreviousProfileId = settings.PreviousProfileId == id ? null : settings.PreviousProfileId,
            UniversalProfileId = settings.UniversalProfileId == id ? null : settings.UniversalProfileId,
            LastLocalProfileId = settings.LastLocalProfileId == id ? null : settings.LastLocalProfileId,
        }, null);
    }

    /// <summary>
    /// Makes this desktop the universal one, or none of them. Only the role moves: folders and files stay as they are.
    /// Desky's own names follow the role, so a local desktop isn't called "Universal Desktop". Names the user chose never change.
    /// </summary>
    public static DeskySettings SetUniversal(DeskySettings settings, Guid? id)
    {
        if (id == settings.UniversalProfileId || id is not null && settings.Profiles.All(p => p.Id != id)) return settings;
        var before = settings.Profiles.FirstOrDefault(p => p.Id == settings.UniversalProfileId);
        var now = settings.Profiles.FirstOrDefault(p => p.Id == id);
        settings = settings with { UniversalProfileId = id };
        // The new one goes first, under a name nobody else has, so that the two can trade names.
        if (now is not null && IsDefaultLocalName(now.Name)) settings = Rename(settings, now.Id, $"{now.Id}");
        if (before?.Name == DesktopService.UniversalName) settings = Rename(settings, before.Id, FreeName(settings, DesktopService.LocalName, before.Id));
        if (now is not null && IsDefaultLocalName(now.Name)) settings = Rename(settings, now.Id, FreeName(settings, DesktopService.UniversalName, now.Id));
        return settings;
    }

    public static bool IsDefaultLocalName(string name) =>
        name == DesktopService.LocalName || name.StartsWith(DesktopService.LocalName + " ", StringComparison.Ordinal) && int.TryParse(name.AsSpan(DesktopService.LocalName.Length + 1), out _);

    /// <summary>This name, with a number if another desktop has it already.</summary>
    public static string FreeName(DeskySettings settings, string wanted, Guid? except = null)
    {
        var taken = settings.Profiles.Where(p => p.Id != except).Select(p => p.Name).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        return Enumerable.Range(1, taken.Count + 1).Select(i => i == 1 ? wanted : $"{wanted} {i}").First(n => !taken.Contains(n));
    }

    private static DeskySettings Rename(DeskySettings settings, Guid id, string name) =>
        settings with { Profiles = settings.Profiles.Select(p => p.Id == id ? p with { Name = name } : p).ToList() };

    public static DeskySettings Move(DeskySettings settings, Guid id, int offset)
    {
        var list = settings.Profiles.ToList();
        var from = list.FindIndex(p => p.Id == id);
        var to = from + offset;
        if (from < 0 || to < 0 || to >= list.Count) return settings;
        (list[from], list[to]) = (list[to], list[from]);
        return settings with { Profiles = list };
    }

    public static IEnumerable<DesktopProfile> Locals(DeskySettings settings) => settings.Profiles.Where(p => p.Id != settings.UniversalProfileId);

    /// <summary>The local desktop that is or was in use last, or null if it is unknown, was removed or became the universal one.</summary>
    public static DesktopProfile? LastLocal(DeskySettings settings, Guid? activeId) =>
        Locals(settings).FirstOrDefault(p => p.Id == activeId) ?? Locals(settings).FirstOrDefault(p => p.Id == settings.LastLocalProfileId);

    /// <summary>Remembers the local desktop after a switch, whichever way it was started.</summary>
    public static DeskySettings Switched(DeskySettings settings, Guid from, Guid to)
    {
        var local = Locals(settings).FirstOrDefault(p => p.Id == to) ?? Locals(settings).FirstOrDefault(p => p.Id == from);
        return settings with
        {
            PreviousProfileId = settings.Profiles.Any(p => p.Id == from) ? from : settings.PreviousProfileId,
            LastLocalProfileId = local?.Id ?? settings.LastLocalProfileId,
        };
    }

    /// <summary>The next profile for the one-click switch, or null when the user should choose from a menu.</summary>
    public static DesktopProfile? QuickSwitchTarget(DeskySettings settings, Guid? activeId)
    {
        var all = settings.Profiles;
        // With exactly two desktops there is only one sensible target, whatever the options say.
        if (all.Count == 2 && all.Any(p => p.Id == activeId)) return all.First(p => p.Id != activeId);

        var ring = all.Where(p => p.InQuickSwitch).ToList();
        var others = ring.Where(p => p.Id != activeId).ToList();
        if (others.Count == 0) return null;
        switch (settings.QuickSwitchMode)
        {
            case QuickSwitchMode.Menu:
                return null;
            case QuickSwitchMode.LastUsed when others.FirstOrDefault(p => p.Id == settings.PreviousProfileId) is { } previous:
                return previous;
            default:
                // Continue from the active profile's place in the full list, even when it is not part of the ring.
                var position = all.ToList().FindIndex(p => p.Id == activeId);
                return all.Skip(position + 1).Concat(all.Take(position + 1)).First(others.Contains);
        }
    }

    /// <summary>Two desktops can't share a folder, and one inside the other would show up there as an ordinary folder.</summary>
    public static Issue? FindConflict(string path, IEnumerable<(string Name, string Path)> others)
    {
        foreach (var (name, other) in others)
        {
            if (PathRules.AreSame(path, other)) return Issue.Error("profile.path", $"“{name}” already uses this folder.", "Choose a different folder.");
            if (PathRules.IsInside(path, other)) return Issue.Error("profile.nested", $"This folder is inside the folder of “{name}”.", "Choose a folder outside of it.");
            if (PathRules.IsInside(other, path)) return Issue.Error("profile.nested", $"This folder contains the folder of “{name}”.", "Choose a different folder.");
        }
        return null;
    }

    private static Issue? Check(DeskySettings settings, DesktopProfile candidate, bool pathChanged)
    {
        var others = settings.Profiles.Where(p => p.Id != candidate.Id).ToList();
        if (candidate.Name.Length == 0) return Issue.Error("profile.name", "Give this desktop a name.");
        if (candidate.Name.Length > MaxNameLength) return Issue.Error("profile.name", $"Use a name of at most {MaxNameLength} characters.");
        if (others.Any(p => string.Equals(p.Name, candidate.Name, StringComparison.CurrentCultureIgnoreCase)))
            return Issue.Error("profile.name", $"You already have a desktop called \"{candidate.Name}\".");
        if (pathChanged && FindConflict(candidate.Path, others.Select(p => (p.Name, p.Path))) is { } conflict) return conflict;
        if (candidate.Hotkey is { } key)
        {
            if (!key.IsValid) return Issue.Error("profile.hotkey", "This shortcut can't be used.", "Combine Ctrl, Alt or Win with a letter, number or function key.");
            if (key == settings.QuickSwitchHotkey || others.Any(p => p.Hotkey == key))
                return Issue.Error("profile.hotkey", $"{key} is already used in Desky.", "Pick another shortcut.");
        }
        return null;
    }
}
