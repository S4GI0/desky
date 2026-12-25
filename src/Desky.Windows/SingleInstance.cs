using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Desky.Core.Ipc;

namespace Desky.Windows;

/// <summary>One Desky per user and session. Later launches hand their command to the first one.</summary>
public sealed class SingleInstance : IDisposable
{
    private readonly Mutex _mutex;
    public bool IsFirst { get; private set; }
    public CommandPipe Pipe { get; }

    public SingleInstance()
    {
        using var identity = WindowsIdentity.GetCurrent();
        using var process = Process.GetCurrentProcess();
        // The installer checks for this mutex name; pipe names are machine-wide, so that one includes user and session.
        _mutex = new Mutex(initiallyOwned: true, @"Local\Desky.SingleInstance", out var first);
        IsFirst = first;
        Pipe = new CommandPipe($"Desky.{identity.User?.Value}.{process.SessionId}");
    }

    /// <summary>Succeeds when the instance that owned the mutex has ended.</summary>
    public bool TryBecomeFirst()
    {
        if (IsFirst) return true;
        try { IsFirst = _mutex.WaitOne(TimeSpan.FromSeconds(1)); }
        catch (AbandonedMutexException) { IsFirst = true; } // It crashed; Windows hands over ownership.
        return IsFirst;
    }

    /// <summary>Lets the running instance bring its window to the front on behalf of this user action.</summary>
    public static void AllowForeground() => AllowSetForegroundWindow(-1);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(int processId);

    public void Dispose()
    {
        if (IsFirst) _mutex.ReleaseMutex();
        _mutex.Dispose();
    }
}
