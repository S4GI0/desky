using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Shapes;

namespace Desky.App;

/// <summary>The menu behind the tray icon, and the chooser for quick switch.</summary>
internal static class SwitchMenu
{
    public static ContextMenu Create(App app, bool full)
    {
        var menu = new ContextMenu { Placement = PlacementMode.MousePoint, UseLayoutRounding = true };
        var active = app.Desktops.Active;
        foreach (var profile in app.Desktops.Settings.Profiles)
        {
            // Escape underscores: WPF would turn them into access keys.
            var item = Item(profile.Name.Replace("_", "__"), () => _ = app.SwitchAsync(profile.Id));
            var isActive = profile.Id == active?.Id;
            // Every row gets a dot, invisible or not, so the names line up.
            var dot = new Ellipse { Width = 7, Height = 7, Visibility = isActive ? Visibility.Visible : Visibility.Hidden };
            dot.SetResourceReference(Shape.FillProperty, "Desky.Brand");
            item.Icon = dot;
            if (isActive) AutomationProperties.SetName(item, $"{profile.Name}, in use");
            item.IsEnabled = !app.IsSwitching;
            if (profile.Hotkey is { } key)
                item.InputGestureText = key.ToString();
            menu.Items.Add(item);
        }
        if (!full) return menu;

        if (menu.Items.Count > 0) menu.Items.Add(new Separator());
        menu.Items.Add(Item("Save icon positions", () => _ = app.SaveLayoutNowAsync()));
        menu.Items.Add(Item("Restore icon positions", () => _ = app.RestoreLayoutNowAsync()));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Open Desky", app.ShowMainWindow));
        menu.Items.Add(Item("Settings", app.ShowSettings));
        menu.Items.Add(Item("Exit", app.ExitWhenIdle));
        return menu;
    }

    public static MenuItem Item(string header, Action action)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => action();
        return item;
    }
}
