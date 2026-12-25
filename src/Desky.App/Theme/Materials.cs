using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace Desky.App.Theme;

/// <summary>Which visual effects this PC and its user allow. Everything has a plain, opaque fallback.</summary>
internal static class Materials
{
    /// <summary>Something that decides about effects changed; panes look again.</summary>
    public static event Action? Changed;

    /// <summary>Floating panes blur what is behind them inside the window. Needs a graphics card with pixel shaders.</summary>
    public static bool UseBlur { get; private set; }

    public static void Refresh()
    {
        var before = UseBlur;
        UseBlur = !SystemParameters.HighContrast && TransparencyEffects && RenderCapability.Tier >> 16 >= 2;
        if (before != UseBlur) Changed?.Invoke();
    }

    /// <summary>Settings > Personalization > Colors > Transparency effects.</summary>
    private static bool TransparencyEffects
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                return key?.GetValue("EnableTransparency") is not 0;
            }
            catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException) { return false; }
        }
    }
}
