using Desky.Core.Profiles;
using Desky.Windows.Interop;

namespace Desky.Windows;

/// <summary>Registers shortcuts with RegisterHotKey, so Desky sees only its own combinations and never other keystrokes.</summary>
public sealed class GlobalHotkeys(IntPtr window) : IDisposable
{
    public const int WM_HOTKEY = 0x0312;
    private const uint MOD_NOREPEAT = 0x4000;
    private readonly Dictionary<int, Action> _actions = [];

    /// <summary>While paused, key presses reach the focused window, so a shortcut can be typed into a field.</summary>
    public bool IsPaused { get; private set; }
    private IReadOnlyList<(Hotkey Key, Action Action)> _wanted = [];
    private IReadOnlyList<Hotkey> _refused = [];

    public void Pause(bool pause)
    {
        if (pause == IsPaused) return;
        IsPaused = pause;
        if (pause) Clear(); else _refused = Register();
    }

    /// <returns>The shortcuts another application already owns.</returns>
    public IReadOnlyList<Hotkey> Replace(IReadOnlyList<(Hotkey Key, Action Action)> hotkeys)
    {
        _wanted = hotkeys;
        // Even while paused, find out now whether the keys are free, so the user is told while still looking at the field.
        _refused = Register();
        if (IsPaused) Clear();
        return _refused;
    }

    private List<Hotkey> Register()
    {
        Clear();
        var refused = new List<Hotkey>();
        var id = 1;
        foreach (var (key, action) in _wanted)
        {
            if (key.IsValid && NativeMethods.RegisterHotKey(window, id, (uint)key.Modifiers | MOD_NOREPEAT, (uint)key.VirtualKey)) _actions[id++] = action;
            else refused.Add(key);
        }
        return refused;
    }

    public void Handle(int id) { if (_actions.TryGetValue(id, out var action)) action(); }

    public void Clear()
    {
        foreach (var id in _actions.Keys) NativeMethods.UnregisterHotKey(window, id);
        _actions.Clear();
    }

    public void Dispose() => Clear();
}
