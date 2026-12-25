using System.IO;
using System.Reflection;
using Desky.Core;
using Desky.Core.Diagnostics;
using Desky.Core.FileSystem;
using Desky.Core.Layout;
using Desky.Core.Profiles;
using Desky.Core.Storage;
using Desky.Core.Switching;
using Desky.Windows;

namespace Desky.App;

/// <summary>Composition root: the only place where implementations are chosen.</summary>
internal sealed class Services : IDisposable
{
    public static string Executable => Environment.ProcessPath!;
    public static string Version => typeof(Services).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    private readonly ExplorerDesktopView _view;
    private readonly LayoutStore _layouts;

    public FileEventLog Log { get; }
    public DesktopService Desktops { get; }
    public JumpLists JumpLists { get; }
    public ShellMenuRegistration ShellMenu { get; }
    public StartupRegistration Startup { get; } = new(Executable);

    public Services()
    {
        var paths = AppPaths.Default();
        var clock = TimeProvider.System;
        Log = new FileEventLog(paths.Logs);
        JumpLists = new JumpLists(Executable, Log);
        ShellMenu = new ShellMenuRegistration(Executable, Log);
        var folder = new KnownDesktopFolder();
        _view = new ExplorerDesktopView(folder, Log, new IconGuard(Executable, Log));
        _layouts = new LayoutStore(paths.Layouts);
        var journal = new JournalStore(paths);
        var validator = new DirectoryValidator(new WindowsDirectoryProbe(), WindowsDirectoryProbe.ProtectedLocations());
        var engine = new SwitchEngine(folder, _view, validator, new LayoutService(_view, _layouts, journal, clock, Log), journal, new SwitchLock(paths), clock, Log);
        Desktops = new DesktopService(new SettingsStore(paths), folder, engine, validator, _layouts, clock);
    }

    public async Task<bool> PrepareUninstallAsync()
    {
        try
        {
            await Desktops.StartAsync().ConfigureAwait(false);
            return (await Desktops.PrepareUninstallAsync().ConfigureAwait(false)).IsSuccess;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or SettingsTooNewException)
        {
            Log.Write("prepare-uninstall.failed", exception: e);
            return false;
        }
    }

    public string BuildDiagnostics() => DiagnosticReport.Build(
        Version, Environment.OSVersion.Version.ToString(), Desktops.Settings, Desktops.Active, Displays.Read(), _layouts.Load,
        CompatibilityInspector.Inspect(Desktops.PreDesky.Path).Select(i => i.Code).ToList(), Log.Tail(200));

    public void Dispose() { JumpLists.Dispose(); ShellMenu.Dispose(); _view.Dispose(); }
}
