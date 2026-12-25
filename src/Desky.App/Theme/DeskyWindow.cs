using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;

namespace Desky.App.Theme;

/// <summary>
/// Base for all windows. The title bar is part of the content, but the window stays a normal Windows window: it can be moved, snapped,
/// resized and closed as usual. Its template is in Styles.xaml.
/// </summary>
public class DeskyWindow : Window
{
    public const double CaptionHeight = 48;
    private Image? _before;

    // Windows 11 shows its snap layouts over the maximize button, if a window says where that button is.
    private static bool OffersSnapLayouts => Environment.OSVersion.Version.Build >= 22000;
    private Button? _maximize;
    private bool _maximizePressed;

    public DeskyWindow()
    {
        UseLayoutRounding = true;
        FontSize = 14;
        SetResourceReference(StyleProperty, typeof(DeskyWindow));
        SetResourceReference(ForegroundProperty, "Desky.Text");
        Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/Desky.ico"));
        SourceInitialized += (_, _) =>
        {
            Dress();
            var source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            source.AddHook(PaintEmptyWindow);
            if (OffersSnapLayouts) source.AddHook(OnWindowMessage);
        };
        ContentRendered += (_, _) => HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.RemoveHook(PaintEmptyWindow);
        CommandBindings.Add(new(SystemCommands.CloseWindowCommand, (_, _) => SystemCommands.CloseWindow(this)));
        CommandBindings.Add(new(SystemCommands.MinimizeWindowCommand, (_, _) => SystemCommands.MinimizeWindow(this)));
        CommandBindings.Add(new(SystemCommands.MaximizeWindowCommand, (_, _) =>
        {
            if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this); else SystemCommands.MaximizeWindow(this);
        }));
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _before = GetTemplateChild("PART_Before") as Image;
        _maximize = GetTemplateChild("Maximize") as Button;
        Dress();
    }

    /// <summary>
    /// Gives the window an opaque ground. A see-through one would show what is behind the window as blotches of color, and also the
    /// caption buttons that Windows draws in a frame that reaches through the whole window, next to Desky's own.
    /// </summary>
    internal void Dress()
    {
        const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20, DWMWA_CAPTION_COLOR = 35, DWMWA_SYSTEMBACKDROP_TYPE = 38, None = 1;
        // One line of Windows' frame is enough to keep its shadow.
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = CaptionHeight - 6, CornerRadius = default, UseAeroCaptionButtons = false,
            GlassFrameThickness = new Thickness(0, 0, 0, 1),
            ResizeBorderThickness = ResizeMode is ResizeMode.NoResize or ResizeMode.CanMinimize ? default : new Thickness(6),
        });
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero || HwndSource.FromHwnd(handle)?.CompositionTarget is not { } target) return;
        target.BackgroundColor = TryFindResource("Desky.Window") is SolidColorBrush { Color: var color } ? color : Colors.Black;
        // Windows versions that don't know an attribute return an error, which changes nothing.
        Set(DWMWA_USE_IMMERSIVE_DARK_MODE, TryFindResource("Desky.IsDark") is true ? 1 : 0);
        Set(DWMWA_CAPTION_COLOR, -1 /* default */);
        Set(DWMWA_SYSTEMBACKDROP_TYPE, None);
        void Set(int attribute, int value) => _ = DwmSetWindowAttribute(handle, attribute, ref value, sizeof(int));
    }

    /// <summary>Windows shows a window before WPF has drawn in it. Without this, it would be black for that moment.</summary>
    private IntPtr PaintEmptyWindow(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_ERASEBKGND = 0x14;
        if (message != WM_ERASEBKGND || TryFindResource("Desky.Window") is not SolidColorBrush { Color: var color }) return IntPtr.Zero;
        var brush = CreateSolidBrush(color.R | color.G << 8 | color.B << 16);
        if (GetClientRect(window, out var area)) _ = FillRect(wParam, ref area, brush);
        _ = DeleteObject(brush);
        handled = true;
        return 1;
    }

    /// <summary>
    /// For Windows, the maximize button belongs to the frame, so WPF doesn't see the mouse there. This stands in for WPF: it lights the
    /// button up and clicks it.
    /// </summary>
    private IntPtr OnWindowMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_NCHITTEST = 0x84, WM_NCMOUSEMOVE = 0xA0, WM_NCLBUTTONDOWN = 0xA1, WM_NCLBUTTONUP = 0xA2, WM_NCLBUTTONDBLCLK = 0xA3, WM_MOUSEMOVE = 0x200, WM_NCMOUSELEAVE = 0x2A2, HTMAXBUTTON = 9;
        switch (message)
        {
            case WM_NCHITTEST when IsOverMaximize(lParam):
                handled = true;
                return HTMAXBUTTON;
            case WM_NCMOUSEMOVE:
                Light(wParam == HTMAXBUTTON);
                if (wParam != HTMAXBUTTON) break;
                // Without this, Windows wouldn't say when the mouse goes straight from the button to another window.
                var leaving = new TRACKMOUSEEVENT { Size = Marshal.SizeOf<TRACKMOUSEEVENT>(), Flags = 0x12 /* leave, frame */, Window = window };
                _ = TrackMouseEvent(ref leaving);
                break;
            case WM_NCMOUSELEAVE or WM_MOUSEMOVE:
                Light(false);
                _maximizePressed = false;
                break;
            // Windows would draw its own old button here.
            case WM_NCLBUTTONDOWN or WM_NCLBUTTONDBLCLK when wParam == HTMAXBUTTON:
                _maximizePressed = handled = true;
                break;
            case WM_NCLBUTTONUP when wParam == HTMAXBUTTON:
                handled = true;
                if (_maximizePressed) SystemCommands.MaximizeWindowCommand.Execute(null, this);
                _maximizePressed = false;
                Light(false); // The button is somewhere else now.
                break;
        }
        return IntPtr.Zero;
    }

    private bool IsOverMaximize(IntPtr position)
    {
        if (_maximize is not { IsVisible: true }) return false;
        // Two signed 16-bit numbers: monitors can be left of or above the first one.
        var packed = unchecked((int)position.ToInt64());
        var point = _maximize.PointFromScreen(new Point((short)(packed & 0xFFFF), (short)(packed >> 16)));
        return new Rect(_maximize.RenderSize).Contains(point);
    }

    private void Light(bool on)
    {
        if (_maximize is null || VisualTreeHelper.GetChildrenCount(_maximize) == 0 || VisualTreeHelper.GetChild(_maximize, 0) is not Grid { Children: [Glass glass, ..] }) return;
        if (Touch.GetVisibleWhen(glass) != on) glass.SetCurrentValue(Touch.VisibleWhenProperty, (bool?)on);
    }

    /// <summary>Keeps a picture of the old look on top and fades it out, so a new theme arrives gently. Call before changing colors.</summary>
    internal void BeginThemeChange()
    {
        if (_before is null || !IsVisible || WindowState == WindowState.Minimized || !Motion.Allowed || Content is not FrameworkElement || VisualTreeHelper.GetChildrenCount(this) == 0) return;
        var root = (FrameworkElement)VisualTreeHelper.GetChild(this, 0);
        var dpi = VisualTreeHelper.GetDpi(this);
        if (root.ActualWidth < 1 || root.ActualHeight < 1) return;
        _before.Source = null;
        var picture = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth * dpi.DpiScaleX), (int)Math.Ceiling(root.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        picture.Render(root);
        _before.Source = picture;
        _before.BeginAnimation(OpacityProperty, null);
        _before.Opacity = 1;
        Motion.Fade(_before, 0, () => _before.Source = null, 340);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TRACKMOUSEEVENT { public int Size; public int Flags; public IntPtr Window; public int HoverTime; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("gdi32.dll")] private static extern IntPtr CreateSolidBrush(int color);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr handle);
    [DllImport("user32.dll")] private static extern int FillRect(IntPtr context, ref RECT area, IntPtr brush);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out RECT area);
    [DllImport("user32.dll")] private static extern bool TrackMouseEvent(ref TRACKMOUSEEVENT request);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
