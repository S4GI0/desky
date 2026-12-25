using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Desky.Core.Profiles;
using Desky.Windows;

namespace Desky.App.Controls;

/// <summary>Text box that records a key combination. Backspace or Delete clears it.</summary>
public sealed class HotkeyBox : TextBox
{
    public static readonly DependencyProperty HotkeyProperty = DependencyProperty.Register(nameof(Hotkey), typeof(Hotkey), typeof(HotkeyBox),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((HotkeyBox)d).OnHotkeyChanged()));

    private static readonly DependencyPropertyKey AdvicePropertyKey = DependencyProperty.RegisterReadOnly(nameof(Advice), typeof(string), typeof(HotkeyBox), new PropertyMetadata(null));
    public static readonly DependencyProperty AdviceProperty = AdvicePropertyKey.DependencyProperty;

    public event Action? HotkeyChanged;

    public HotkeyBox()
    {
        SetResourceReference(StyleProperty, typeof(TextBox));
        IsReadOnly = true;
        IsReadOnlyCaretVisible = false;
        AutomationProperties.SetHelpText(this, "Press a key combination. Press Backspace to clear it.");
        ShowValue();
        // Registered shortcuts never reach the focused window. Pause them, or pressing the current one would switch desktops.
        IsKeyboardFocusedChanged += (_, _) => { App.Current.PauseHotkeys(IsKeyboardFocused); ShowValue(); };
        Unloaded += (_, _) => App.Current.PauseHotkeys(false);
    }

    public Hotkey? Hotkey { get => (Hotkey?)GetValue(HotkeyProperty); set => SetValue(HotkeyProperty, value); }

    /// <summary>Warns when the combination is needed for typing on this keyboard.</summary>
    public string? Advice => (string?)GetValue(AdviceProperty);

    /// <summary>Ctrl+Alt+D, or a variant that doesn't get in the way of typing on this keyboard.</summary>
    public static Hotkey Suggested
    {
        get
        {
            var simple = new Hotkey(HotkeyModifiers.Ctrl | HotkeyModifiers.Alt, 'D');
            return KeyboardLayoutInfo.CharacterBlockedBy(simple) is null ? simple : simple with { Modifiers = HotkeyModifiers.Ctrl | HotkeyModifiers.Shift | HotkeyModifiers.Win };
        }
    }

    private void OnHotkeyChanged()
    {
        ShowValue();
        SetValue(AdvicePropertyKey, Hotkey is { } key && KeyboardLayoutInfo.CharacterBlockedBy(key) is { } character
            ? $"On your keyboard these keys also type “{character}”. You couldn't type it while Desky is running." : null);
        HotkeyChanged?.Invoke();
    }

    private void ShowValue() => Text = Hotkey?.ToString() ?? (IsKeyboardFocused ? "Press keys…" : "None");

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;
        // Leave Tab, Enter and Escape to the window so the field never traps the keyboard.
        if (modifiers is ModifierKeys.None or ModifierKeys.Shift && key is Key.Tab or Key.Enter or Key.Escape) return;
        e.Handled = true;
        if (modifiers == ModifierKeys.None && key is Key.Back or Key.Delete) { Hotkey = null; return; }
        var candidate = new Hotkey((HotkeyModifiers)(int)modifiers, KeyInterop.VirtualKeyFromKey(key)); // Both enums mirror MOD_*.
        if (candidate.IsValid) Hotkey = candidate;
    }
}
