using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Desky.Core;
using Desky.Core.Storage;
using Desky.Core.Updates;
using Desky.Windows;

namespace Desky.App;

internal enum UpdateState { Idle, Checking, UpToDate, Available, Downloading, Installing }

/// <summary>
/// The only part of Desky that uses the network, and only when the user asks or has turned on automatic checks. Lives on the UI thread.
/// </summary>
internal sealed class Updater : IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromDays(1);

    private readonly App _app;
    private readonly UpdateClient _client;
    private readonly UpdateRecord _record;
    private readonly UpdateSource _source;
    private readonly CancellationTokenSource _closing = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMinutes(2) };
    private CancellationTokenSource? _download;

    public Updater(App app)
    {
        _app = app;
        var built = typeof(Updater).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().ToDictionary(a => a.Key, a => a.Value ?? "");
        _source = new UpdateSource(built.GetValueOrDefault("UpdateRepository", ""), built.GetValueOrDefault("UpdateKeys", "").Split(' ', StringSplitOptions.RemoveEmptyEntries));
        // Present only in builds made for testing the workflow. See docs/UPDATES.md.
        if (built.GetValueOrDefault("UpdateTestServer") is { Length: > 0 } server) _source = _source with { ApiBase = server, DownloadBase = server };
        _record = new UpdateRecord(AppPaths.Default().Updates);
        // The architecture of this program, not of the PC: an x64 Desky on an ARM PC stays x64.
        var arch = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64";
        _client = new UpdateClient(_source, AppVersion.TryParse(Services.Version, out var version) ? version : AppVersion.Parse("0.0.0"), arch, _record.Folder, app.Services.Log);
        IsInstalled = InstalledCopy.IsInstalled(Services.Executable);
        _timer.Tick += async (_, _) => { _timer.Interval = TimeSpan.FromHours(1); await CheckIfDueAsync(); };
    }

    public UpdateState State { get; private set; }
    public AvailableUpdate? Update { get; private set; }
    public Issue? Problem { get; private set; }
    /// <summary>0 to 1 while downloading.</summary>
    public double Progress { get; private set; }
    /// <summary>False for a portable copy, which can look for updates but not install them.</summary>
    public bool IsInstalled { get; }
    /// <summary>False for a build that was made without an update source.</summary>
    public bool IsConfigured => _source.IsConfigured;
    /// <summary>No switch may start from now on: the installer is about to replace Desky.</summary>
    public bool IsInstalling => State == UpdateState.Installing;

    public event Action? Changed;

    /// <summary>Reports on an update that ran before this start, and begins to wait for the next automatic check.</summary>
    public Issue? Start()
    {
        _timer.Start();
        try { return _record.Finish(Services.Version); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _app.Services.Log.Write("update.finish-failed", exception: e); return null; }
    }

    private async Task CheckIfDueAsync()
    {
        var settings = _app.Desktops.Settings;
        // Without the opt-in this never gets past the first condition, so nothing is sent.
        if (!settings.CheckForUpdates || !IsConfigured || settings.LastUpdateCheck is { } last && (DateTimeOffset.UtcNow - last).Duration() < Interval) return;
        if (State is not (UpdateState.Idle or UpdateState.UpToDate)) return;
        await CheckAsync(quiet: true);
        if (Update is not { } update || _app.Desktops.Settings.LastUpdateOffered == update.Manifest.Version) return;
        _app.TrySave(s => s with { LastUpdateOffered = update.Manifest.Version });
        _app.NotifyUpdate(update.Manifest.Version);
    }

    /// <param name="quiet">Nobody asked: a failure, for example without a connection, isn't worth a message.</param>
    public async Task CheckAsync(bool quiet = false)
    {
        if (State is UpdateState.Checking or UpdateState.Downloading or UpdateState.Installing) return;
        Set(UpdateState.Checking);
        try
        {
            var result = await Task.Run(() => _client.CheckAsync(_closing.Token));
            _app.TrySave(s => s with { LastUpdateCheck = DateTimeOffset.UtcNow });
            Update = result.Update;
            // An update that can't be verified is worth a message even if nobody asked.
            Set(result.Status switch { UpdateCheckStatus.Available => UpdateState.Available, UpdateCheckStatus.UpToDate => UpdateState.UpToDate, _ => UpdateState.Idle },
                quiet && result.Issue?.Code != "update.rejected" ? null : result.Issue);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Fail(e); }
    }

    /// <summary>One click: download, verify, install, restart.</summary>
    public async Task InstallAsync()
    {
        if (State != UpdateState.Available || Update is not { } update || !IsInstalled) return;
        Progress = 0;
        Set(UpdateState.Downloading);
        try
        {
            using var cancel = _download = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
            var progress = new Progress<double>(value =>
            {
                if (State != UpdateState.Downloading || value < 1 && value - Progress < 0.005) return;
                Progress = value;
                Changed?.Invoke();
            });
            var (package, error) = await Task.Run(() => _client.DownloadAsync(update, progress, cancel.Token));
            if (package is null) { Set(UpdateState.Available, error); return; }
            // Held open until the installer has ended or Desky has closed, so nobody can replace the verified file.
            using (package) await RunInstallerAsync(package.Path, update.Manifest.Version, cancel.Token);
        }
        catch (OperationCanceledException) { Set(UpdateState.Available); }
        catch (Exception e) { Fail(e); }
        finally { _download = null; }
    }

    public void CancelDownload() => _download?.Cancel();

    private async Task RunInstallerAsync(string path, string version, CancellationToken cancel)
    {
        // Both this and the start of a switch happen on the UI thread, so neither can slip in between.
        while (_app.IsBusy) await Task.Delay(100, cancel);
        cancel.ThrowIfCancellationRequested();
        Set(UpdateState.Installing);
        _record.Begin(Services.Version, version);
        var start = new ProcessStartInfo(path) { UseShellExecute = false, WorkingDirectory = _record.Folder };
        foreach (var argument in new[] { "/SILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/NOCANCEL", "/UPDATE=1", "/LOG=" + Path.Combine(_record.Folder, "setup.log") }) start.ArgumentList.Add(argument);
        try
        {
            using var installer = Process.Start(start)!;
            // Normally Desky is gone before this returns: the installer asks it to exit.
            await installer.WaitForExitAsync(_closing.Token);
            _app.Services.Log.Write("update.installer-ended", installer.ExitCode.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        catch (System.ComponentModel.Win32Exception e) { _app.Services.Log.Write("update.installer-failed", exception: e); }
        _record.Cancel();
        Set(UpdateState.Available, Issue.Error("update.failed", "The update couldn't be installed.", "Nothing was changed. Try again, or download the installer from the release page."));
    }

    public void OpenReleasePage()
    {
        if (Update is not { } update) return;
        try { using var _ = Process.Start(new ProcessStartInfo(_source.ReleasePage(update.Manifest.Version)) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { Set(State, Issue.Error("update.no-browser", "Windows couldn't open the page.", _source.ReleasePage(update.Manifest.Version))); }
    }

    private void Fail(Exception e)
    {
        _app.Services.Log.Write("update.unexpected", exception: e);
        Set(Update is null ? UpdateState.Idle : UpdateState.Available, Issue.Error("update.unexpected", "Something unexpected stopped the update.", "Your current version keeps working. Try again later."));
    }

    private void Set(UpdateState state, Issue? problem = null)
    {
        (State, Problem) = (state, problem);
        if (!_closing.IsCancellationRequested) Changed?.Invoke();
    }

    public void Dispose()
    {
        _timer.Stop();
        _closing.Cancel();
        _client.Dispose();
    }
}
