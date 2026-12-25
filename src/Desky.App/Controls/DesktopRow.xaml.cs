using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Desky.App.Theme;

namespace Desky.App.Controls;

/// <summary>One desktop in the list. It lives as long as its desktop, so a change of state is a movement and not a new row.</summary>
public partial class DesktopRow : UserControl
{
    internal ProfileRow Data { get; private set; } = null!;

    internal DesktopRow(Action<ProfileRow> onSwitch, Action<ProfileRow> onLocate, Action<ProfileRow, UIElement> onMore)
    {
        InitializeComponent();
        Switch.Click += (_, _) => onSwitch(Data);
        Locate.Click += (_, _) => onLocate(Data);
        More.Click += (_, _) => onMore(Data, More);
    }

    internal void Show(ProfileRow data)
    {
        if (data == Data) return;
        Data = data;
        Picture.LayoutData = data.Preview;
        Picture.IsActive = data.IsActive;
        NameText.Text = data.Name;
        UniversalMark.Visibility = data.IsUniversal ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(NameText, data.IsUniversal ? $"{data.Name}, universal" : data.Name);
        PathLine.Text = data.Path;
        Key.Text = data.Profile.Hotkey?.ToString();
        Key.Visibility = data.Profile.Hotkey is null ? Visibility.Collapsed : Visibility.Visible;
        if (data.Status is not null) Status.Text = data.Status;
        StatusPart.IsOpen = data.Status is not null;
        var focused = Switch.IsKeyboardFocused || Locate.IsKeyboardFocused;
        Switch.IsEnabled = Locate.IsEnabled = data.CanSwitch;
        Motion.Show(InUse, data.IsActive);
        Motion.Show(Switch, !data.IsActive && !data.CanLocate);
        Motion.Show(Locate, !data.IsActive && data.CanLocate);
        if (focused && data.IsActive) More.Focus();
        AutomationProperties.SetName(Switch, data.SwitchName);
        AutomationProperties.SetName(Locate, data.LocateName);
        AutomationProperties.SetName(More, data.MoreName);
    }
}
