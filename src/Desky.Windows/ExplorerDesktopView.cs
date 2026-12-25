using System.Runtime.InteropServices;
using Desky.Core.FileSystem;
using Desky.Core.Layout;
using Desky.Core.Switching;
using Desky.Windows.Interop;

namespace Desky.Windows;

/// <summary>
/// Reads and positions desktop icons through the documented automation path
/// IShellWindows → IServiceProvider → IShellBrowser → IShellView → IFolderView2. Nothing is injected into Explorer.
/// </summary>
public sealed class ExplorerDesktopView(IKnownDesktopFolder folder, IEventLog log, IconGuard? guard = null) : IDesktopView, IDisposable
{
    private const uint MissingItem = 0x80070002; // The item went away between two calls.
    private readonly StaWorker _worker = new(TimeSpan.FromSeconds(10));
    /// <summary>
    /// Whether the icons are meant to be out of sight. Set before asking Explorer and cleared before showing them, because a call that
    /// Desky stopped waiting for can still take effect minutes later. Whoever hides the list looks at this again afterwards.
    /// </summary>
    private volatile bool _hidden;
    private volatile IntPtr _list; // The list hidden last, to reach it when Explorer doesn't answer.
    private volatile bool _optionOff;

    public Task<DesktopSnapshot> CaptureAsync(string root, bool withFileIds = true) => WithViewAsync(view =>
    {
        var items = new List<DesktopItem>();
        var publicDesktop = folder.GetPublicDesktopPath();
        ForEachItem(view, (name, pidl) =>
        {
            var point = view.GetItemPosition(pidl);
            var key = ItemKey.FromParsingName(name, publicDesktop);
            var parent = key.Kind == ItemKind.Virtual ? null : PathRules.Split(name).Parent;
            // Look the file up below the expected root, not the reported parent: the shell may still report the old directory.
            var id = withFileIds && key.Kind == ItemKind.Profile ? FileIdentity.TryGet(Path.Combine(root, key.Value)) : null;
            items.Add(new DesktopItem(key, parent, id, new PixelPoint(point.X, point.Y)));
        });
        if (view.GetSpacing(out var spacing) != 0 || spacing.X <= 0 || spacing.Y <= 0)
            if (view.GetDefaultSpacing(out spacing) != 0) spacing = default;
        return new DesktopSnapshot(items, Displays.Read(), new GridSpacing(spacing.X, spacing.Y), ReadView(view));
    });

    private static DesktopViewState ReadView(IFolderView2 view)
    {
        var flags = view.GetCurrentFolderFlags();
        view.GetViewModeAndIconSize(out var mode, out var size);
        var columns = new SORTCOLUMN[Math.Clamp(view.GetSortColumnCount(), 0, 8)];
        if (columns.Length > 0) view.GetSortColumns(columns, columns.Length);
        return new(mode, size, (flags & ShellConstants.FWF_AUTOARRANGE) != 0, (flags & ShellConstants.FWF_SNAPTOGRID) != 0, (flags & ShellConstants.FWF_NOICONS) != 0,
            [.. columns.Select(c => new SortKey(c.Format, c.Id, c.Direction < 0))]);
    }

    public Task ApplyViewAsync(DesktopViewState wanted) => WithViewAsync(view =>
    {
        var now = ReadView(view);
        if ((now.Mode, now.IconSize) != (wanted.Mode, wanted.IconSize)) view.SetViewModeAndIconSize(wanted.Mode, wanted.IconSize);
        if (wanted.Sort.Count > 0 && !now.Sort.SequenceEqual(wanted.Sort))
            view.SetSortColumns([.. wanted.Sort.Select(s => new SORTCOLUMN { Format = s.Format, Id = s.Id, Direction = s.Descending ? -1 : 1 })], wanted.Sort.Count);
        view.SetCurrentFolderFlags(ShellConstants.FWF_AUTOARRANGE | ShellConstants.FWF_SNAPTOGRID,
            (wanted.AutoArrange ? ShellConstants.FWF_AUTOARRANGE : 0) | (wanted.SnapToGrid ? ShellConstants.FWF_SNAPTOGRID : 0));
        return true;
    });

    public Task SetIconsHiddenOptionAsync(bool hidden) => WithViewAsync(view =>
    {
        view.SetCurrentFolderFlags(ShellConstants.FWF_NOICONS, hidden ? ShellConstants.FWF_NOICONS : 0);
        _optionOff = hidden;
        return true;
    });

    public Task ApplyAsync(IReadOnlyList<IconMove> moves) => WithViewAsync(view =>
    {
        var wanted = new Dictionary<ItemKey, PixelPoint>();
        foreach (var move in moves) wanted[move.Key] = move.Target;
        var publicDesktop = folder.GetPublicDesktopPath();
        var pidls = new List<IntPtr>();
        var points = new List<POINT>();
        try
        {
            ForEachItem(view, (name, pidl) =>
            {
                if (!wanted.Remove(ItemKey.FromParsingName(name, publicDesktop), out var target)) return;
                pidls.Add(NativeClone(pidl));
                points.Add(new POINT { X = target.X, Y = target.Y });
            });
            if (pidls.Count > 0)
                view.SelectAndPositionItems((uint)pidls.Count, [.. pidls], [.. points], ShellConstants.SVSI_POSITIONITEM | ShellConstants.SVSI_NOSTATECHANGE);
        }
        finally { pidls.ForEach(Marshal.FreeCoTaskMem); }
        return true;
    });

    public Task SetSnapToGridAsync(bool enabled) => WithViewAsync(view =>
    {
        view.SetCurrentFolderFlags(ShellConstants.FWF_SNAPTOGRID, enabled ? ShellConstants.FWF_SNAPTOGRID : 0);
        return true;
    });

    public Task RefreshAsync() => _worker.RunAsync(() =>
    {
        // Known-folder change → tell every shell window that namespace data is stale, then refresh the desktop view like F5 does.
        NativeMethods.SHChangeNotify(NativeMethods.SHCNE_ASSOCCHANGED, NativeMethods.SHCNF_IDLIST | NativeMethods.SHCNF_FLUSHNOWAIT, IntPtr.Zero, IntPtr.Zero);
        var path = Marshal.StringToCoTaskMemUni(folder.GetPath());
        try { NativeMethods.SHChangeNotify(NativeMethods.SHCNE_UPDATEDIR, NativeMethods.SHCNF_PATHW | NativeMethods.SHCNF_FLUSHNOWAIT, path, IntPtr.Zero); }
        finally { Marshal.FreeCoTaskMem(path); }
        return Use(shellView => { shellView.Refresh(); return true; });
    });

    /// <summary>
    /// Hides the list that draws the icons, which is an ordinary child window of the desktop view. The user's "Show desktop icons"
    /// option (FWF_NOICONS) isn't touched, and a restarted Explorer shows its icons by itself.
    /// </summary>
    public Task<bool> HideIconsAsync()
    {
        _hidden = true;
        return _worker.RunAsync(() => Use(view =>
        {
            var list = IconList(view);
            // If the user has turned icons off, the next desktop may still show them, and that has to stay out of sight as well.
            if (list == IntPtr.Zero || (WantsIcons(view) && !IsShown(list))) return _hidden = false;
            if (!_hidden) return false; // Explorer answered so late that nobody waits for this anymore.
            guard?.Start();
            _optionOff = !WantsIcons(view);
            Hide(view, list);
            return true;
        }));
    }

    private void Hide(IShellView view, IntPtr list)
    {
        _list = list;
        NativeMethods.ShowWindow(list, NativeMethods.SW_HIDE);
        // The icons were asked for while Explorer was still busy with this.
        if (!_hidden && WantsIcons(view)) NativeMethods.ShowWindow(list, NativeMethods.SW_SHOWNA);
    }

    public async Task ShowIconsAsync()
    {
        _hidden = false;
        try
        {
            await _worker.RunAsync(() => Use(view =>
            {
                var list = IconList(view);
                if (list == IntPtr.Zero || !WantsIcons(view)) return true;
                if (!IsShown(list)) NativeMethods.ShowWindow(list, NativeMethods.SW_SHOWNA);
                return IsShown(list) ? true : throw new ShellUnavailableException("Explorer did not show the desktop icons.");
            })).ConfigureAwait(false);
            guard?.Finish(done: true);
        }
        catch
        {
            // Left in Explorer's queue, so it takes effect as soon as Explorer responds again. Harmless if the window is gone.
            if (_list is var list && list != IntPtr.Zero && !_optionOff) NativeMethods.ShowWindowAsync(list, NativeMethods.SW_SHOWNA);
            // The guard keeps trying while Desky goes on.
            guard?.Finish(done: false);
            throw;
        }
    }

    private static bool WantsIcons(IShellView view) => (((IFolderView2)view).GetCurrentFolderFlags() & ShellConstants.FWF_NOICONS) == 0;
    private static IntPtr IconList(IShellView view) => NativeMethods.FindWindowEx(view.GetWindow(), IntPtr.Zero, "SysListView32", null);
    private static bool IsShown(IntPtr window) => (NativeMethods.GetWindowLong(window, NativeMethods.GWL_STYLE) & NativeMethods.WS_VISIBLE) != 0;

    public Task RestartShellAsync() => ShellRestarter.RestartAsync(log);

    private Task<T> WithViewAsync<T>(Func<IFolderView2, T> work) => _worker.RunAsync(() => Use(view => work((IFolderView2)view)));

    /// <summary>Resolves the view anew for every operation: Explorer replaces it when it restarts or reloads the desktop.</summary>
    private T Use<T>(Func<IShellView, T> work)
    {
        object? windows = null, dispatch = null, browser = null;
        IShellView? view = null;
        try
        {
            windows = Activator.CreateInstance(Type.GetTypeFromCLSID(ShellConstants.ClsidShellWindows, throwOnError: true)!);
            object location = ShellConstants.CSIDL_DESKTOP, root = null!;
            var hr = ((IShellWindows)windows!).FindWindowSW(ref location, ref root, ShellConstants.SWC_DESKTOP, out _, ShellConstants.SWFO_NEEDDISPATCH, out dispatch);
            if (hr != 0 || dispatch is null) throw new ShellUnavailableException("The Windows desktop is not available.", Marshal.GetExceptionForHR(hr));
            browser = ((Interop.IServiceProvider)dispatch).QueryService(ShellConstants.SidTopLevelBrowser, typeof(IShellBrowser).GUID);
            view = ((IShellBrowser)browser).QueryActiveShellView();
            var result = work(view);
            // Explorer may have shown the list again, or made a new one, while it reloaded the desktop.
            if (_hidden && IconList(view) is var list && list != IntPtr.Zero && IsShown(list)) Hide(view, list);
            return result;
        }
        catch (Exception e) when (e is COMException or InvalidCastException or NotImplementedException or InvalidComObjectException)
        {
            throw new ShellUnavailableException("Explorer rejected a request.", e);
        }
        finally { Com.Release(view); Com.Release(browser); Com.Release(dispatch); Com.Release(windows); }
    }

    /// <summary>Calls back with the parsing name and child PIDL of every item. Both are only valid during the callback.</summary>
    private static void ForEachItem(IFolderView2 view, Action<string, IntPtr> action)
    {
        var shellFolder = (IShellFolder)view.GetFolder(typeof(IShellFolder).GUID);
        // STRRET: UINT + union whose largest member is char[MAX_PATH].
        var strret = Marshal.AllocCoTaskMem(272);
        try
        {
            var count = view.ItemCount(ShellConstants.SVGIO_ALLVIEW);
            for (var i = 0; i < count; i++)
            {
                var pidl = IntPtr.Zero;
                try
                {
                    pidl = view.Item(i);
                    if (shellFolder.GetDisplayNameOf(pidl, ShellConstants.SHGDN_FORPARSING, strret) != 0) continue;
                    Marshal.ThrowExceptionForHR(NativeMethods.StrRetToBSTR(strret, pidl, out var name));
                    action(name, pidl);
                }
                // The desktop is live: files may disappear while it is being read. Skip them; callers compare repeated readings.
                catch (Exception e) when (e is FileNotFoundException or ArgumentException || (uint)e.HResult == MissingItem) { }
                finally { Marshal.FreeCoTaskMem(pidl); }
            }
        }
        finally { Marshal.FreeCoTaskMem(strret); Com.Release(shellFolder); }
    }

    /// <summary>Copies a single-level item id list: a chain of length-prefixed blocks ended by a zero length.</summary>
    private static IntPtr NativeClone(IntPtr pidl)
    {
        var size = 0;
        while ((ushort)Marshal.ReadInt16(pidl, size) is var block && block != 0) size += block;
        var bytes = new byte[size + 2];
        Marshal.Copy(pidl, bytes, 0, bytes.Length);
        var copy = Marshal.AllocCoTaskMem(bytes.Length);
        Marshal.Copy(bytes, 0, copy, bytes.Length);
        return copy;
    }

    public void Dispose() => _worker.Dispose();
}
