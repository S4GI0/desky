using System.Runtime.InteropServices;
using Desky.Core.Diagnostics;
using Desky.Core.Profiles;
using Desky.Core.Switching;

namespace Desky.Windows;

/// <summary>Keeps the taskbar right-click menus current without holding up the UI: building one takes several Shell calls.</summary>
public sealed class JumpLists(string executable, IEventLog log) : IDisposable
{
    private readonly StaWorker _worker = new(TimeSpan.FromSeconds(20));
    private List<(Guid, string)>? _shown;

    public async void Update(IReadOnlyList<DesktopProfile> profiles)
    {
        var wanted = profiles.Select(p => (p.Id, p.Name)).ToList();
        if (_shown is not null && wanted.SequenceEqual(_shown)) return;
        _shown = wanted;
        try { await _worker.RunAsync(() => { ShellLinks.UpdateJumpLists(executable, profiles); return true; }).ConfigureAwait(false); }
        // Jump lists are a convenience and unavailable when recent items are turned off by policy.
        catch (Exception e) when (e is ShellUnavailableException or COMException or UnauthorizedAccessException or InvalidCastException or NotImplementedException or IOException)
        {
            log.Write("jumplist.failed", exception: e);
        }
    }

    public void Dispose() => _worker.Dispose();
}
