using System.Runtime.InteropServices;
using Desky.Windows.Interop;

namespace Desky.Windows;

/// <summary>Notification area icon. The owner forwards window messages to <see cref="HandleMessage"/>.</summary>
public sealed class TrayIcon : IDisposable
{
    private const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETVERSION = 4;
    private const uint NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4, NIF_INFO = 0x10, NIF_SHOWTIP = 0x80;
    private const uint NIIF_WARNING = 2, NIIF_INFO = 1, NIIF_RESPECT_QUIET_TIME = 0x80;
    private const int CallbackMessage = 0x8000 + 77; // WM_APP range
    private const int WM_CONTEXTMENU = 0x7B, NIN_SELECT = 0x400, NIN_KEYSELECT = 0x401, NIN_BALLOONUSERCLICK = 0x405;

    private readonly IntPtr _window;
    private readonly IntPtr _icon;
    private readonly int _taskbarCreated = NativeMethods.RegisterWindowMessage("TaskbarCreated");
    private string _tip = "Desky";

    public event Action? Opened;
    public event Action? MenuRequested;

    public TrayIcon(IntPtr window, string iconSource)
    {
        _window = window;
        _ = NativeMethods.ExtractIconEx(iconSource, 0, out var large, out _icon, 1);
        if (large != IntPtr.Zero) NativeMethods.DestroyIcon(large);
        Add();
    }

    public void SetTip(string tip)
    {
        _tip = tip.Length > 127 ? tip[..126] + "…" : tip;
        var data = NewData(NIF_TIP | NIF_SHOWTIP);
        NativeMethods.ShellNotifyIcon(NIM_MODIFY, ref data);
    }

    public void Notify(string title, string text, bool warning)
    {
        var data = NewData(NIF_INFO | NIF_TIP | NIF_SHOWTIP);
        data.InfoTitle = title.Length > 63 ? title[..62] + "…" : title;
        data.Info = text.Length > 255 ? text[..254] + "…" : text;
        data.InfoFlags = (warning ? NIIF_WARNING : NIIF_INFO) | NIIF_RESPECT_QUIET_TIME;
        NativeMethods.ShellNotifyIcon(NIM_MODIFY, ref data);
    }

    public bool HandleMessage(int message, IntPtr lParam)
    {
        if (message == _taskbarCreated) { Add(); return true; }
        if (message != CallbackMessage) return false;
        switch ((int)(lParam.ToInt64() & 0xFFFF))
        {
            case WM_CONTEXTMENU: MenuRequested?.Invoke(); break;
            case NIN_SELECT or NIN_KEYSELECT or NIN_BALLOONUSERCLICK: Opened?.Invoke(); break;
        }
        return true;
    }

    /// <summary>Without this a tray menu doesn't close when the user clicks elsewhere.</summary>
    public void TakeForeground() => NativeMethods.SetForegroundWindow(_window);

    private void Add()
    {
        var data = NewData(NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP);
        NativeMethods.ShellNotifyIcon(NIM_ADD, ref data);
        data.Version = 4;
        NativeMethods.ShellNotifyIcon(NIM_SETVERSION, ref data);
    }

    private NativeMethods.NOTIFYICONDATA NewData(uint flags) => new()
    {
        Size = Marshal.SizeOf<NativeMethods.NOTIFYICONDATA>(), Window = _window, Id = 1, Flags = flags,
        CallbackMessage = CallbackMessage, Icon = _icon, Tip = _tip, Info = "", InfoTitle = "",
    };

    public void Dispose()
    {
        var data = NewData(0);
        NativeMethods.ShellNotifyIcon(NIM_DELETE, ref data);
        if (_icon != IntPtr.Zero) NativeMethods.DestroyIcon(_icon);
    }
}
