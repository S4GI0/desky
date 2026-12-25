using System.Runtime.InteropServices;
using Desky.Core.Layout;
using Desky.Windows.Interop;

namespace Desky.Windows;

public static class Displays
{
    /// <summary>Requires a per-monitor DPI aware process (see app.manifest), otherwise Windows reports scaled coordinates.</summary>
    public static DisplayTopology Read()
    {
        // The desktop view spans the virtual screen and its coordinates start at that screen's top-left corner.
        var originX = NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN);
        var originY = NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN);
        PixelRect Relative(NativeMethods.RECT r) => new(r.Left - originX, r.Top - originY, r.Right - originX, r.Bottom - originY);

        var monitors = new List<MonitorLayout>();
        NativeMethods.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (monitor, _, _, _) =>
        {
            var info = new NativeMethods.MONITORINFO { Size = Marshal.SizeOf<NativeMethods.MONITORINFO>() };
            if (NativeMethods.GetMonitorInfo(monitor, ref info))
            {
                var dpi = NativeMethods.GetDpiForMonitor(monitor, 0, out var x, out _) == 0 ? (int)x : 96;
                monitors.Add(new MonitorLayout(Relative(info.Monitor), Relative(info.Work), dpi, (info.Flags & 1) != 0));
            }
            return true;
        }, IntPtr.Zero);
        return new DisplayTopology(monitors);
    }
}
