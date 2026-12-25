using System.Windows;
using System.Windows.Media;
using Desky.Core.Profiles;
using Microsoft.Win32;

namespace Desky.App.Theme;

/// <summary>Combines WPF's Fluent controls with Desky's palette and follows light, dark, contrast and transparency settings while running.</summary>
internal sealed class ThemeManager : IDisposable
{
    private readonly Application _app;
    private ResourceDictionary? _palette;
    private string? _current;
    private Appearance _appearance;

    public ThemeManager(Application app)
    {
        _app = app;
        SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
        // For example a remote desktop session, which has no graphics card.
        RenderCapability.TierChanged += OnTierChanged;
    }

    public void Apply(Appearance appearance)
    {
        _appearance = appearance;
        Materials.Refresh();
        var name = SystemParameters.HighContrast ? "HighContrast" : IsDark(appearance) ? "Dark" : "Light";
        if (name == _current) return;
        var windows = _app.Windows.OfType<DeskyWindow>().ToList();
        foreach (var window in windows) window.BeginThemeChange();
        _current = name;
        // In a contrast theme, Fluent follows the system by itself.
        _app.ThemeMode = name switch { "Dark" => ThemeMode.Dark, "Light" => ThemeMode.Light, _ => ThemeMode.System };
        var palette = new ResourceDictionary { Source = new Uri($"pack://application:,,,/Theme/{name}.xaml") };
        _app.Resources.MergedDictionaries.Add(palette);
        if (_palette is not null) _app.Resources.MergedDictionaries.Remove(_palette);
        _palette = palette;
        // Fluent dresses windows too when its mode changes; Desky's choice comes last.
        foreach (var window in windows) window.Dress();
    }

    private static bool IsDark(Appearance appearance)
    {
        if (appearance != Appearance.System) return appearance == Appearance.Dark;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is 0;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException) { return false; }
    }

    private void OnPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.Accessibility)
            _app.Dispatcher.InvokeAsync(() => Apply(_appearance));
    }

    private void OnTierChanged(object? sender, EventArgs e) => _app.Dispatcher.InvokeAsync(() => Apply(_appearance));

    // Static events: without this the application object would stay referenced.
    public void Dispose()
    {
        SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
        RenderCapability.TierChanged -= OnTierChanged;
    }
}
