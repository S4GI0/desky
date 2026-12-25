using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Desky.Core.Switching;
using Desky.Core.Updates;

namespace Desky.Core.Tests;

public sealed class UpdateTests : IDisposable
{
    private readonly TempFolder _temp = new();
    // Shared: creating RSA keys is slow.
    private static readonly RSA _key = RSA.Create(3072), _otherKey = RSA.Create(3072);
    private readonly FakeGitHub _github = new();
    private readonly byte[] _installer = RandomNumberGenerator.GetBytes(300_000);
    private string Folder => Path.Combine(_temp.Path, "updates");

    public void Dispose() => _temp.Dispose();

    private static string Public(RSA key) => Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());

    private UpdateClient Client(string current = "0.3.0", string arch = "x64", UpdateSource? source = null) =>
        new(source ?? new UpdateSource("desky/desky", [Public(_key)]), AppVersion.Parse(current), arch, Folder, new NullEventLog(), _github);

    private UpdateManifest Manifest(string version, params string[] archs) => new(1, "Desky", version, DateTimeOffset.UnixEpoch, "- Better", (archs.Length == 0 ? ["x64", "arm64"] : archs)
        .Select(a => new UpdatePackage(a, $"Desky-{version}-{a}-setup.exe", _installer.Length, Convert.ToHexStringLower(SHA256.HashData(_installer)))).ToList());

    private void Release(string version, UpdateManifest? manifest = null, RSA? key = null, bool draft = false)
    {
        var bytes = (manifest ?? Manifest(version)).ToBytes();
        _github.Release(version, bytes, UpdateSignature.Sign(bytes, key ?? _key), draft);
        foreach (var arch in new[] { "x64", "arm64" }) _github.Files[$"/desky/desky/releases/download/v{version}/Desky-{version}-{arch}-setup.exe"] = _installer;
    }

    // ---- Versions ----

    [Fact]
    public void Versions_are_ordered_as_semantic_versioning_demands()
    {
        string[] ordered = ["0.2.0-preview.1", "0.3.0-alpha", "0.3.0-alpha.1", "0.3.0-beta", "0.3.0-preview.2", "0.3.0-preview.10", "0.3.0", "0.3.1-preview.1", "0.10.0", "1.0.0"];
        for (var i = 0; i < ordered.Length; i++)
            for (var j = 0; j < ordered.Length; j++)
                Assert.Equal(i.CompareTo(j), Math.Sign(AppVersion.Parse(ordered[i]).CompareTo(AppVersion.Parse(ordered[j]))));
        Assert.Equal(0, AppVersion.Parse("1.0.0+a").CompareTo(AppVersion.Parse("1.0.0+b")));
    }

    [Theory]
    [InlineData("")] [InlineData("1.0")] [InlineData("v1.0.0")] [InlineData("01.0.0")] [InlineData("1.0.0-")] [InlineData("1.0.0/../x")] [InlineData("99999999999.0.0")]
    public void Anything_else_is_not_a_version(string text) => Assert.False(AppVersion.TryParse(text, out _));

    // ---- Checking ----

    [Theory]
    [InlineData("x64")] [InlineData("arm64")]
    public async Task A_genuine_newer_release_is_offered_for_this_architecture(string arch)
    {
        Release("0.4.0");
        var result = await Client(arch: arch).CheckAsync();
        Assert.Equal(UpdateCheckStatus.Available, result.Status);
        Assert.Equal($"Desky-0.4.0-{arch}-setup.exe", result.Update!.Package.File);
        Assert.Equal("- Better", result.Update.Manifest.Notes);
    }

    [Theory]
    [InlineData("0.3.0", "0.3.0")]
    [InlineData("0.3.0", "0.2.9")]
    [InlineData("0.3.0", "0.3.0-preview.9")]
    [InlineData("0.3.0", "0.4.0-preview.1")] // Stable users aren't moved to previews.
    [InlineData("0.3.0-preview.2", "0.3.0-preview.1")]
    public async Task Nothing_is_offered_that_is_not_an_upgrade(string current, string released)
    {
        Release(released);
        Assert.Equal(UpdateCheckStatus.UpToDate, (await Client(current).CheckAsync()).Status);
    }

    [Fact]
    public async Task The_newest_release_wins_and_drafts_and_foreign_releases_are_ignored()
    {
        Release("0.3.1"); Release("0.5.0"); Release("0.4.0"); Release("9.0.0", draft: true);
        _github.Release("8.0.0", null, null);
        Assert.Equal("0.5.0", (await Client("0.3.0-preview.1").CheckAsync()).Update!.Manifest.Version);
    }

    [Fact]
    public async Task A_release_signed_with_another_key_is_rejected()
    {
        Release("0.4.0", key: _otherKey);
        var result = await Client().CheckAsync();
        Assert.Equal((UpdateCheckStatus.Failed, "update.rejected"), (result.Status, result.Issue!.Code));
        Assert.Null(result.Update);
    }

    [Fact]
    public async Task A_second_key_is_accepted_while_keys_are_being_replaced()
    {
        Release("0.4.0", key: _otherKey);
        var source = new UpdateSource("desky/desky", [Public(_key), Public(_otherKey)]);
        Assert.Equal(UpdateCheckStatus.Available, (await Client(source: source).CheckAsync()).Status);
    }

    [Fact]
    public async Task A_changed_manifest_is_rejected()
    {
        Release("0.4.0");
        var file = _github.Files["/desky/desky/releases/download/v0.4.0/desky-update.json"];
        _github.Files["/desky/desky/releases/download/v0.4.0/desky-update.json"] = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(file).Replace("Better", "Worse!"));
        Assert.Equal("update.rejected", (await Client().CheckAsync()).Issue!.Code);
    }

    [Fact]
    public async Task An_old_signed_manifest_cannot_pose_as_a_newer_release()
    {
        Release("9.9.9", manifest: Manifest("0.3.1"));
        Assert.Equal("update.rejected", (await Client().CheckAsync()).Issue!.Code);
    }

    [Fact]
    public async Task A_forged_release_does_not_hide_the_genuine_one_below_it()
    {
        Release("0.5.0", key: _otherKey); Release("0.4.0");
        Assert.Equal("0.4.0", (await Client().CheckAsync()).Update!.Manifest.Version);
    }

    [Fact]
    public void A_signature_for_other_data_or_of_another_form_is_invalid()
    {
        var bytes = Manifest("0.4.0").ToBytes();
        // Signed with the right key, but not as an update manifest.
        var foreign = Convert.ToBase64String(_key.SignData(bytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pss));
        foreach (var signature in new[] { foreign, "", "not base64!", Convert.ToBase64String(new byte[384]) })
            Assert.Null(UpdateManifest.Verify(bytes, signature, [Public(_key)]));
        Assert.Null(UpdateManifest.Verify(bytes, UpdateSignature.Sign(bytes, _key), []));
        Assert.Null(UpdateManifest.Verify(bytes, UpdateSignature.Sign(bytes, _key), ["broken"]));
        Assert.NotNull(UpdateManifest.Verify(bytes, UpdateSignature.Sign(bytes, _key), ["broken", Public(_key)]));
    }

    [Fact]
    public void A_key_that_is_too_short_verifies_nothing()
    {
        using var weak = RSA.Create(2048);
        var bytes = Manifest("0.4.0").ToBytes();
        Assert.Null(UpdateManifest.Verify(bytes, UpdateSignature.Sign(bytes, weak), [Public(weak)]));
    }

    [Fact]
    public void A_signed_manifest_must_still_make_sense()
    {
        var good = Manifest("0.4.0");
        var package = good.Packages[0];
        foreach (var bad in new[]
        {
            good with { Schema = 2 }, good with { Product = "Other" }, good with { Version = "latest" }, good with { Packages = [] }, good with { Packages = [package, package] },
            good with { Packages = [package with { File = @"..\..\evil.exe" }] }, good with { Packages = [package with { File = "Desky-/../x-setup.exe" }] },
            good with { Packages = [package with { Arch = "x86" }] }, good with { Packages = [package with { Sha256 = "00" }] }, good with { Packages = [package with { Size = long.MaxValue }] },
        })
            Assert.Null(UpdateManifest.Verify(bad.ToBytes(), UpdateSignature.Sign(bad.ToBytes(), _key), [Public(_key)]));
        foreach (var text in new[] { "null", "[]", "{}", "{\"packages\":[null]}", "x" })
            Assert.Null(UpdateManifest.Verify(Encoding.UTF8.GetBytes(text), UpdateSignature.Sign(Encoding.UTF8.GetBytes(text), _key), [Public(_key)]));
    }

    [Fact]
    public async Task Problems_with_the_network_are_reported_and_change_nothing()
    {
        _github.Fail = new HttpRequestException("offline");
        Assert.Equal("update.offline", (await Client().CheckAsync()).Issue!.Code);
        _github.Fail = null; _github.Status = HttpStatusCode.Forbidden;
        Assert.Equal("update.limited", (await Client().CheckAsync()).Issue!.Code);
        _github.Status = null; _github.Files["/repos/desky/desky/releases"] = "<html>"u8.ToArray();
        Assert.Equal("update.unreadable", (await Client().CheckAsync()).Issue!.Code);
        _github.Files["/repos/desky/desky/releases"] = new byte[5 * 1024 * 1024];
        Assert.Equal("update.unreadable", (await Client().CheckAsync()).Issue!.Code);
        Assert.False(Directory.Exists(Folder));
    }

    [Fact]
    public async Task A_build_without_repository_or_key_sends_nothing()
    {
        foreach (var source in new[] { new UpdateSource("", [Public(_key)]), new UpdateSource("desky/desky", []) })
            Assert.Equal("update.not-configured", (await Client(source: source).CheckAsync()).Issue!.Code);
        Assert.Empty(_github.Requests);
    }

    [Fact]
    public async Task Requests_go_only_to_github_and_carry_nothing_about_the_user_or_the_version()
    {
        Release("0.4.0");
        var client = Client("0.3.0-preview.7");
        using var package = (await client.DownloadAsync((await client.CheckAsync()).Update!)).Package;
        Assert.Equal(["https://api.github.com/repos/desky/desky/releases?per_page=20", "https://github.com/desky/desky/releases/download/v0.4.0/desky-update.json",
            "https://github.com/desky/desky/releases/download/v0.4.0/desky-update.json.sig", "https://github.com/desky/desky/releases/download/v0.4.0/Desky-0.4.0-x64-setup.exe"], _github.Requests.Select(r => r.Url));
        Assert.All(_github.Requests, r => Assert.Equal("User-Agent: Desky", r.Headers));
    }

    // ---- Downloading ----

    private async Task<(VerifiedPackage? Package, Issue? Error)> Download(Action? tamper = null)
    {
        Release("0.4.0");
        var update = (await Client().CheckAsync()).Update!;
        tamper?.Invoke();
        return await Client().DownloadAsync(update);
    }

    [Fact]
    public async Task The_verified_installer_cannot_be_changed_while_it_is_held()
    {
        var (package, error) = await Download();
        Assert.Null(error);
        using (package)
        {
            Assert.Equal(_installer, ReadShared(package!.Path));
            // Linux doesn't enforce this; Desky only runs on Windows.
            if (OperatingSystem.IsWindows()) Assert.ThrowsAny<IOException>(() => new FileStream(package.Path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite).Dispose());
        }
    }

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public async Task A_tampered_truncated_or_extended_installer_is_deleted(int kind)
    {
        const string url = "/desky/desky/releases/download/v0.4.0/Desky-0.4.0-x64-setup.exe";
        var changed = (byte[])_installer.Clone();
        changed[1234] ^= 1;
        var (package, error) = await Download(() => _github.Files[url] = kind switch { 0 => changed, 1 => _installer[..^1], _ => [.. _installer, 0] });
        Assert.Null(package);
        Assert.Equal("update.rejected", error!.Code);
        Assert.Empty(Directory.EnumerateFiles(Folder));
    }

    [Fact]
    public async Task An_interrupted_download_leaves_nothing_and_can_be_repeated()
    {
        var (package, error) = await Download(() => _github.Fail = new HttpRequestException("reset"));
        Assert.Equal((null, "update.download"), (package, error!.Code));
        Assert.Empty(Directory.EnumerateFiles(Folder));
        _github.Fail = null;
        // What a power failure can leave behind.
        File.WriteAllText(Path.Combine(Folder, "Desky-0.4.0-x64-setup.exe.part"), "half");
        (package, _) = await Download();
        package!.Dispose();
        Assert.Equal(["Desky-0.4.0-x64-setup.exe"], Directory.EnumerateFiles(Folder).Select(Path.GetFileName));
    }

    [Fact]
    public async Task A_finished_download_is_used_again_but_only_after_checking_it()
    {
        (await Download()).Package!.Dispose();
        _github.Requests.Clear();
        (await Download()).Package!.Dispose();
        Assert.DoesNotContain(_github.Requests, r => r.Url.EndsWith(".exe", StringComparison.Ordinal));
        File.WriteAllText(Path.Combine(Folder, "Desky-0.4.0-x64-setup.exe"), "replaced by someone");
        using var package = (await Download()).Package;
        Assert.Equal(_installer, ReadShared(package!.Path));
    }

    [Fact]
    public async Task An_update_that_became_a_downgrade_is_not_downloaded()
    {
        Release("0.4.0");
        var update = (await Client().CheckAsync()).Update!;
        Assert.Equal("update.downgrade", (await Client("0.4.0").DownloadAsync(update)).Error!.Code);
    }

    [Fact]
    public async Task Cancelling_is_not_an_error_and_leaves_nothing()
    {
        Release("0.4.0");
        var update = (await Client().CheckAsync()).Update!;
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();
        Assert.Equal((null, null), await Client().DownloadAsync(update, null, cancel.Token));
        Assert.Empty(Directory.EnumerateFiles(Folder));
    }

    private static byte[] ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    // ---- After the restart ----

    [Fact]
    public void The_next_start_reports_success_and_cleans_up()
    {
        var record = new UpdateRecord(Folder);
        Assert.Null(record.Finish("0.3.0"));
        record.Begin("0.3.0", "0.4.0");
        File.WriteAllText(Path.Combine(Folder, "Desky-0.4.0-x64-setup.exe"), "");
        Assert.Equal("update.done", record.Finish("0.4.0")!.Code);
        Assert.Empty(Directory.EnumerateFiles(Folder));
        Assert.Null(record.Finish("0.4.0"));
    }

    [Fact]
    public void The_next_start_reports_failure_once_and_keeps_the_installer_for_another_try()
    {
        var record = new UpdateRecord(Folder);
        record.Begin("0.3.0", "0.4.0");
        File.WriteAllText(Path.Combine(Folder, "Desky-0.4.0-x64-setup.exe"), "");
        Assert.Equal("update.failed", record.Finish("0.3.0")!.Code);
        Assert.Single(Directory.EnumerateFiles(Folder));
    }

    private sealed class FakeGitHub : HttpMessageHandler
    {
        private readonly List<object> _releases = [];
        public Dictionary<string, byte[]> Files { get; } = [];
        public List<(string Url, string Headers)> Requests { get; } = [];
        public Exception? Fail { get; set; }
        public HttpStatusCode? Status { get; set; }

        public void Release(string version, byte[]? manifest, string? signature, bool draft = false)
        {
            var root = $"/desky/desky/releases/download/v{version}/";
            if (manifest is not null) (Files[root + "desky-update.json"], Files[root + "desky-update.json.sig"]) = (manifest, Encoding.ASCII.GetBytes(signature!));
            _releases.Add(new { tag_name = "v" + version, draft, assets = manifest is null ? [] : new[] { new { name = "desky-update.json" }, new { name = "desky-update.json.sig" } } });
            Files["/repos/desky/desky/releases"] = JsonSerializer.SerializeToUtf8Bytes(_releases);
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Requests.Add((request.RequestUri!.ToString(), string.Join("\n", request.Headers.Select(h => $"{h.Key}: {string.Join(' ', h.Value)}"))));
            if (Fail is not null) throw Fail;
            var found = Files.TryGetValue(request.RequestUri.AbsolutePath, out var body);
            return Task.FromResult(new HttpResponseMessage(Status ?? (found ? HttpStatusCode.OK : HttpStatusCode.NotFound)) { Content = new ByteArrayContent(body ?? []) });
        }
    }
}
