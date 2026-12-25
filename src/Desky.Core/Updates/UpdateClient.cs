using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Desky.Core.Switching;

namespace Desky.Core.Updates;

/// <summary>Built into the program. Nothing at run time can point Desky at another source or key.</summary>
/// <param name="Repository">"owner/name" on GitHub.</param>
public sealed record UpdateSource(string Repository, IReadOnlyList<string> PublicKeys, string ApiBase = UpdateSource.GitHubApi, string DownloadBase = UpdateSource.GitHub)
{
    public const string GitHubApi = "https://api.github.com", GitHub = "https://github.com";
    public bool IsConfigured => Repository.Length > 0 && PublicKeys.Count > 0;
    public string ReleasePage(string version) => $"{DownloadBase}/{Repository}/releases/tag/v{version}";
}

public enum UpdateCheckStatus { UpToDate, Available, Failed }

public sealed record AvailableUpdate(UpdateManifest Manifest, UpdatePackage Package);

public sealed record UpdateCheckResult(UpdateCheckStatus Status, AvailableUpdate? Update = null, Issue? Issue = null);

/// <summary>An installer whose size and hash match the signed manifest. The file can't be changed or replaced while this is open.</summary>
public sealed class VerifiedPackage(string path, FileStream held) : IDisposable
{
    public string Path => path;
    public void Dispose() => held.Dispose();
}

/// <summary>
/// Finds, downloads and verifies releases on GitHub. Requests are anonymous: no cookies, no token, no identifier, no version number.
/// </summary>
public sealed class UpdateClient : IDisposable
{
    private const int MaxListBytes = 4 * 1024 * 1024;
    private const int MaxCandidates = 3;
    private static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(30);

    private readonly UpdateSource _source;
    private readonly AppVersion _current;
    private readonly string _arch, _folder;
    private readonly IEventLog _log;
    private readonly HttpClient _http;

    /// <param name="folder">Where installers are kept until they have run.</param>
    public UpdateClient(UpdateSource source, AppVersion current, string arch, string folder, IEventLog log, HttpMessageHandler? handler = null)
    {
        (_source, _current, _arch, _folder, _log) = (source, current, arch, folder, log);
        // Redirects are needed: GitHub sends downloads to its file host. .NET never follows one from https to http.
        _http = new HttpClient(handler ?? new SocketsHttpHandler { UseCookies = false, MaxAutomaticRedirections = 5, ConnectTimeout = TimeSpan.FromSeconds(15) }) { Timeout = Timeout.InfiniteTimeSpan };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Desky"); // GitHub refuses requests without one.
    }

    public void Dispose() => _http.Dispose();

    public async Task<UpdateCheckResult> CheckAsync(CancellationToken cancel = default)
    {
        if (!_source.IsConfigured) return Failed("update.not-configured", "This build of Desky can't check for updates.", "It was made without an update source.");
        try
        {
            var list = await GetAsync($"{_source.ApiBase}/repos/{_source.Repository}/releases?per_page=20", MaxListBytes, cancel).ConfigureAwait(false);
            var rejected = false;
            foreach (var (version, tag) in Candidates(list).Take(MaxCandidates))
            {
                var root = $"{_source.DownloadBase}/{_source.Repository}/releases/download/{Uri.EscapeDataString(tag)}/";
                var manifest = await GetAsync(root + UpdateManifest.FileName, UpdateManifest.MaxBytes, cancel).ConfigureAwait(false);
                var signature = await GetAsync(root + UpdateManifest.SignatureFileName, 1024, cancel).ConfigureAwait(false);
                if (UpdateManifest.Verify(manifest, Encoding.ASCII.GetString(signature), _source.PublicKeys) is not { } genuine || AppVersion.Parse(genuine.Version).CompareTo(version) != 0)
                {
                    // Also catches an old, genuine manifest that was attached to a newer release.
                    _log.Write("update.rejected", "manifest");
                    rejected = true;
                    continue;
                }
                if (genuine.Packages.FirstOrDefault(p => p.Arch == _arch) is not { } package) continue;
                _log.Write("update.available");
                return new(UpdateCheckStatus.Available, new AvailableUpdate(genuine, package));
            }
            return rejected ? Failed("update.rejected", "Desky found an update but couldn't confirm that it's genuine.", "It was not installed. Your current version keeps working.") : new(UpdateCheckStatus.UpToDate);
        }
        catch (HttpRequestException e) when (e.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
        {
            _log.Write("update.check-limited", exception: e);
            return Failed("update.limited", "GitHub is receiving too many requests from your network.", "Try again in an hour.");
        }
        catch (Exception e) when (IsNetwork(e, cancel))
        {
            _log.Write("update.check-failed", exception: e);
            return Failed("update.offline", "Desky couldn't reach GitHub.", "Check your internet connection. Everything else in Desky works without it.");
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            _log.Write("update.check-failed", exception: e);
            return Failed("update.unreadable", "GitHub sent an answer that Desky doesn't understand.", "Try again later.");
        }
    }

    /// <summary>Newer releases, newest first. A stable Desky is only offered stable versions; a preview is offered both.</summary>
    private IEnumerable<(AppVersion Version, string Tag)> Candidates(byte[] list)
    {
        using var json = JsonDocument.Parse(list);
        var found = new List<(AppVersion Version, string Tag)>();
        foreach (var release in json.RootElement.EnumerateArray())
        {
            if (release.GetProperty("draft").GetBoolean() || release.GetProperty("tag_name").GetString() is not ['v', .. var text] || !AppVersion.TryParse(text, out var version)) continue;
            if (version.CompareTo(_current) <= 0 || version.IsPrerelease && !_current.IsPrerelease) continue;
            var files = release.GetProperty("assets").EnumerateArray().Select(a => a.GetProperty("name").GetString()).ToHashSet();
            if (files.Contains(UpdateManifest.FileName) && files.Contains(UpdateManifest.SignatureFileName)) found.Add((version, "v" + text));
        }
        return found.OrderByDescending(f => f.Version);
    }

    /// <summary>Downloads the installer and returns it only if it is exactly what the signed manifest describes.</summary>
    public async Task<(VerifiedPackage? Package, Issue? Error)> DownloadAsync(AvailableUpdate update, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        var package = update.Package;
        var path = Path.Combine(_folder, package.File);
        var part = path + ".part";
        try
        {
            if (AppVersion.Parse(update.Manifest.Version).CompareTo(_current) <= 0) return (null, Issue.Error("update.downgrade", "This version isn't newer than the one you have."));
            // A finished download from an earlier attempt can be used again.
            if (File.Exists(path) && await OpenVerifiedAsync(path, package, cancel).ConfigureAwait(false) is { } ready) return (ready, null);
            Directory.CreateDirectory(_folder);
            var url = $"{_source.DownloadBase}/{_source.Repository}/releases/download/{Uri.EscapeDataString("v" + update.Manifest.Version)}/{Uri.EscapeDataString(package.File)}";
            using (var stall = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                stall.CancelAfter(StallTimeout);
                using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, stall.Token).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                await using var input = await response.Content.ReadAsStreamAsync(stall.Token).ConfigureAwait(false);
                await using var output = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None);
                var buffer = new byte[128 * 1024];
                long total = 0;
                int read;
                while ((read = await input.ReadAsync(buffer, stall.Token).ConfigureAwait(false)) > 0)
                {
                    stall.CancelAfter(StallTimeout);
                    total += read;
                    if (total > package.Size) break; // Longer than announced: fails the check below without filling the disk.
                    await output.WriteAsync(buffer.AsMemory(0, read), cancel).ConfigureAwait(false);
                    progress?.Report((double)total / package.Size);
                }
                output.Flush(flushToDisk: true);
            }
            if (await OpenVerifiedAsync(part, package, cancel).ConfigureAwait(false) is not { } check)
            {
                File.Delete(part);
                _log.Write("update.rejected", "package");
                return (null, Issue.Error("update.rejected", "The download doesn't match the signed release, so Desky deleted it.", "Nothing was installed. Try again; if it happens again, the release may have been tampered with."));
            }
            check.Dispose();
            File.Move(part, path, overwrite: true);
            return await OpenVerifiedAsync(path, package, cancel).ConfigureAwait(false) is { } verified ? (verified, null) : (null, Issue.Error("update.rejected", "The download was changed on this PC, so Desky didn't use it."));
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { TryDelete(part); return (null, null); }
        catch (Exception e) when (IsNetwork(e, cancel))
        {
            TryDelete(part);
            _log.Write("update.download-failed", exception: e);
            return (null, Issue.Error("update.download", "The download didn't finish.", "Nothing was changed. Check your connection and try again."));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            TryDelete(part);
            _log.Write("update.download-failed", exception: e);
            return (null, Issue.Error("update.disk", "The update couldn't be stored on this PC.", "Check that your disk isn't full, then try again."));
        }
    }

    private static async Task<VerifiedPackage?> OpenVerifiedAsync(string path, UpdatePackage package, CancellationToken cancel)
    {
        // Others may read, so Windows can start it, but nobody can write, rename or delete it while it is open.
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            if (stream.Length == package.Size && Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancel).ConfigureAwait(false)) == package.Sha256)
                return new VerifiedPackage(path, stream);
        }
        catch { stream.Dispose(); throw; }
        stream.Dispose();
        return null;
    }

    private async Task<byte[]> GetAsync(string url, int limit, CancellationToken cancel)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        var buffer = new byte[limit + 1];
        var length = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, timeout.Token).ConfigureAwait(false);
        return length > limit ? throw new InvalidOperationException("The answer is too large.") : buffer[..length];
    }

    private static bool IsNetwork(Exception e, CancellationToken cancel) => e is HttpRequestException or HttpIOException or IOException { InnerException: System.Net.Sockets.SocketException } || e is OperationCanceledException && !cancel.IsCancellationRequested;
    private static void TryDelete(string path) { try { File.Delete(path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
    private static UpdateCheckResult Failed(string code, string message, string suggestion) => new(UpdateCheckStatus.Failed, Issue: Issue.Error(code, message, suggestion));
}
