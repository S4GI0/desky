using System.ComponentModel;
using System.Diagnostics;
using Desky.Core.Storage;
using Desky.Core.Switching;

namespace Desky.Windows;

/// <summary>
/// A second, windowless Desky that lives only while the desktop icons are hidden, and shows them again if the first one dies.
/// It waits for the end of its standard input, which Windows closes with the first process, so it needs no timer and no polling.
/// </summary>
public sealed class IconGuard(string executable, IEventLog log)
{
    public const string Argument = "--icon-guard";
    private const string Done = "done";
    private Process? _process;

    /// <summary>Doesn't wait for the process. Without it, the mark on disk still repairs the icons at the next start.</summary>
    internal void Start()
    {
        Finish(done: false);
        try { _process = Process.Start(new ProcessStartInfo(executable, Argument) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true }); }
        catch (Win32Exception e) { log.Write("icon-guard.failed", exception: e); }
    }

    /// <param name="done">False: the icons may still be hidden, so the guard takes over.</param>
    internal void Finish(bool done)
    {
        if (Interlocked.Exchange(ref _process, null) is not { } process) return;
        try
        {
            if (done) process.StandardInput.WriteLine(Done);
            process.StandardInput.Close();
        }
        catch (IOException) { /* It has ended already. */ }
        process.Dispose();
    }

    /// <summary>What the second process does. Takes no other input, and the only thing it can do is to show the desktop icons.</summary>
    public static async Task<int> RunAsync(TextReader input, AppPaths paths, IEventLog log)
    {
        if (await input.ReadLineAsync().ConfigureAwait(false) == Done) return 0;
        var journal = new JournalStore(paths);
        var switchLock = new SwitchLock(paths);
        using var view = new ExplorerDesktopView(new KnownDesktopFolder(), log);
        // A Desky that is running or was started again holds the lock while it works on the icons itself.
        // Explorer can be stuck for minutes, for example on a cloud drive.
        for (var watch = Stopwatch.StartNew(); watch.Elapsed < TimeSpan.FromMinutes(5); await Task.Delay(300).ConfigureAwait(false))
        {
            if (!journal.IconsHiddenPending) return 0;
            using var held = switchLock.TryAcquire();
            if (held is null) continue;
            try
            {
                await view.ShowIconsAsync().ConfigureAwait(false);
                journal.IconsHiddenPending = false;
                log.Write("icon-guard.repaired");
                return 0;
            }
            catch (Exception e) when (e is ShellUnavailableException or IOException or UnauthorizedAccessException) { log.Write("icon-guard.waiting", exception: e); }
        }
        return 1;
    }
}
