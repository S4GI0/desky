using System.Globalization;
using System.Text.Json.Serialization;

namespace Desky.Core.Profiles;

[Flags]
public enum HotkeyModifiers { None = 0, Alt = 1, Ctrl = 2, Shift = 4, Win = 8 } // Values match RegisterHotKey's MOD_*.

public sealed record Hotkey(HotkeyModifiers Modifiers, int VirtualKey)
{
    /// <summary>Shift alone would swallow normal typing, so it needs Ctrl, Alt or Win as well.</summary>
    [JsonIgnore]
    public bool IsValid => (Modifiers & (HotkeyModifiers.Alt | HotkeyModifiers.Ctrl | HotkeyModifiers.Win)) != 0 && KeyName(VirtualKey) is not null;

    public override string ToString()
    {
        var parts = new List<string>();
        if (Modifiers.HasFlag(HotkeyModifiers.Ctrl)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(HotkeyModifiers.Win)) parts.Add("Win");
        parts.Add(KeyName(VirtualKey) ?? "?");
        return string.Join("+", parts);
    }

    /// <summary>Deliberately limited to keys whose virtual-key code means the same on every keyboard layout.</summary>
    private static string? KeyName(int vk) => vk switch
    {
        >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A => ((char)vk).ToString(),
        >= 0x60 and <= 0x69 => "Num" + (vk - 0x60).ToString(CultureInfo.InvariantCulture),
        >= 0x70 and <= 0x87 => "F" + (vk - 0x6F).ToString(CultureInfo.InvariantCulture),
        0x20 => "Space", 0x21 => "PageUp", 0x22 => "PageDown", 0x23 => "End", 0x24 => "Home",
        0x25 => "Left", 0x26 => "Up", 0x27 => "Right", 0x28 => "Down", 0x2D => "Insert",
        _ => null,
    };
}
