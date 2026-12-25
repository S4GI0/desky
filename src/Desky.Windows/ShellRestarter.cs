using System.Diagnostics;
using Desky.Core.Switching;
using Desky.Windows.Interop;

namespace Desky.Windows;

/// <summary>Restarts only the Explorer process that owns the desktop, cooperatively, through the Restart Manager. Never kills it.</summary>
internal static class ShellRestarter
{
    public static async Task RestartAsync(IEventLog log)
    {
        await Task.Run(() =>
        {
            NativeMethods.GetWindowThreadProcessId(NativeMethods.GetShellWindow(), out var pid);
            if (pid == 0) { Start(); return; }
            Check(NativeMethods.RmStartSession(out var session, 0, new char[33]), "start");
            try
            {
                using var process = Process.GetProcessById(pid);
                var started = process.StartTime.ToFileTimeUtc();
                NativeMethods.RM_UNIQUE_PROCESS[] target = [new()
                {
                    ProcessId = pid,
                    StartTime = new() { dwLowDateTime = (int)started, dwHighDateTime = (int)(started >> 32) },
                }];
                Check(NativeMethods.RmRegisterResources(session, 0, IntPtr.Zero, 1, target, 0, IntPtr.Zero), "register");
                Check(NativeMethods.RmShutdown(session, 0, IntPtr.Zero), "shutdown");
                var restart = NativeMethods.RmRestart(session, 0, IntPtr.Zero);
                if (restart != 0) log.Write("shell.rm-restart", FormattableString.Invariant($"code={restart}"));
            }
            catch (ArgumentException) { /* Explorer exited on its own meanwhile. */ }
            finally { _ = NativeMethods.RmEndSession(session); }
        }).ConfigureAwait(false);

        if (await WaitForShellAsync(TimeSpan.FromSeconds(8)).ConfigureAwait(false)) return;
        Start(); // Never leave the user without a taskbar.
        if (!await WaitForShellAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false)) throw new ShellUnavailableException("Explorer did not come back.");
    }

    private static void Start()
    {
        using var _ = Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")) { UseShellExecute = false });
    }

    private static async Task<bool> WaitForShellAsync(TimeSpan timeout)
    {
        for (var watch = Stopwatch.StartNew(); watch.Elapsed < timeout; await Task.Delay(250).ConfigureAwait(false))
            if (NativeMethods.GetShellWindow() != IntPtr.Zero) return true;
        return false;
    }

    private static void Check(int code, string step)
    {
        if (code != 0) throw new ShellUnavailableException($"Restart Manager failed ({step}, {code}).");
    }
}
