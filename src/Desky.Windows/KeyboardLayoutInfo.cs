using System.Runtime.InteropServices;
using System.Text;
using Desky.Core.Profiles;

namespace Desky.Windows;

public static class KeyboardLayoutInfo
{
    /// <summary>
    /// On many layouts AltGr equals Ctrl+Alt, e.g. AltGr+Q types @ on a Turkish keyboard. A global shortcut on such a key would make
    /// that character impossible to type.
    /// </summary>
    /// <returns>The character the user would lose, or null.</returns>
    public static string? CharacterBlockedBy(Hotkey hotkey)
    {
        const HotkeyModifiers altGr = HotkeyModifiers.Ctrl | HotkeyModifiers.Alt;
        if ((hotkey.Modifiers & ~HotkeyModifiers.Shift) != altGr) return null;
        const int VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, KeepKeyboardState = 4;
        var state = new byte[256];
        state[VK_CONTROL] = state[VK_MENU] = 0x80;
        if (hotkey.Modifiers.HasFlag(HotkeyModifiers.Shift)) state[VK_SHIFT] = 0x80;
        var layout = GetKeyboardLayout(0);
        var text = new StringBuilder(8);
        var count = ToUnicodeEx((uint)hotkey.VirtualKey, MapVirtualKeyEx((uint)hotkey.VirtualKey, 0, layout), state, text, text.Capacity, KeepKeyboardState, layout);
        return count > 0 && !char.IsControl(text[0]) ? text.ToString(0, count) : null;
    }

    [DllImport("user32.dll")] private static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll", EntryPoint = "MapVirtualKeyExW")] private static extern uint MapVirtualKeyEx(uint code, uint type, IntPtr layout);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ToUnicodeEx(uint key, uint scan, byte[] state, [Out] StringBuilder buffer, int size, uint flags, IntPtr layout);
}
