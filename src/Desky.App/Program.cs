using System.IO;
using System.Windows;
using Desky.Core.Diagnostics;
using Desky.Core.Ipc;
using Desky.Core.Storage;
using Desky.Windows;

namespace Desky.App;

internal static class Program
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan AnswerTimeout = TimeSpan.FromMinutes(2);

    /// <returns>0 on success, 1 when the command failed, 2 for an unknown command line.</returns>
    [STAThread]
    private static int Main(string[] args)
    {
        // Started from the desktop's menu, Desky would otherwise keep that folder open, and a USB drive couldn't be removed.
        Environment.CurrentDirectory = Environment.SystemDirectory;
        // Only on the command line, never through the pipe.
        if (args is [IconGuard.Argument])
        {
            using var input = new StreamReader(Console.OpenStandardInput());
            var paths = AppPaths.Default();
            return IconGuard.RunAsync(input, paths, new FileEventLog(paths.Logs)).GetAwaiter().GetResult();
        }
        if (AppCommand.Parse(args) is not { } command) return 2;
        ShellLinks.SetProcessIdentity();
        using var instance = new SingleInstance();
        if (!instance.IsFirst)
        {
            SingleInstance.AllowForeground();
            if (instance.Pipe.SendAsync(command, ConnectTimeout, AnswerTimeout).GetAwaiter().GetResult() is { } answer) return answer ? 0 : 1;
            // Nobody answered. The other Desky may have been closing just now: take over if it is gone.
            if (!instance.TryBecomeFirst())
            {
                if (!command.Quiet)
                    MessageBox.Show("Desky is already running but isn't responding. Close it in Task Manager, then start it again. Your files are not affected.",
                        "Desky", MessageBoxButton.OK, MessageBoxImage.Warning);
                return 1;
            }
        }

        switch (command.Action)
        {
            case AppAction.Exit:
                return 0;
            case AppAction.PrepareUninstall:
                // Run by the uninstaller: no window, no tray icon, just the result.
                var services = new Services();
                return Task.Run(services.PrepareUninstallAsync).GetAwaiter().GetResult() ? 0 : 1;
            default:
                var app = new App(instance, command);
                app.InitializeComponent();
                return app.Run();
        }
    }
}
