using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Desky.Core.Updates;

// Used by maintainers and the release workflow. Not part of the app.
//   keygen <private-key-file>                          creates a key pair; prints the public key
//   sign <version> <folder> <changelog> <public-key>   signs the installers in <folder>; private key in DESKY_UPDATE_SIGNING_KEY
//   verify <folder> <public-key>                       checks a finished release folder the way Desky does
const string KeyVariable = "DESKY_UPDATE_SIGNING_KEY";
try
{
    switch (args)
    {
        case ["keygen", var file]:
            using (var key = RSA.Create(UpdateSignature.MinKeyBits))
            {
                var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
                if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                using (var writer = new StreamWriter(file, options)) writer.Write(key.ExportPkcs8PrivateKeyPem());
                Console.Error.WriteLine($"The private key is in {file}. Store it offline, never in the repository. Public key:");
                Console.WriteLine(Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));
            }
            return 0;
        case ["sign", var version, var folder, var changelog, var publicKeyFile]:
        {
            var parsed = AppVersion.Parse(version);
            using var key = RSA.Create();
            key.ImportFromPem(Environment.GetEnvironmentVariable(KeyVariable) is { Length: > 0 } pem ? pem : throw new InvalidOperationException($"{KeyVariable} is not set."));
            var packages = new[] { "x64", "arm64" }.Select(arch =>
            {
                var path = Path.Combine(folder, $"Desky-{parsed}-{arch}-setup.exe");
                using var stream = File.OpenRead(path);
                return new UpdatePackage(arch, Path.GetFileName(path), stream.Length, Convert.ToHexStringLower(SHA256.HashData(stream)));
            }).ToList();
            var manifest = new UpdateManifest(UpdateManifest.CurrentSchema, UpdateManifest.ProductName, parsed.ToString(), DateTimeOffset.UtcNow, Notes(File.ReadAllText(changelog), parsed.ToString()), packages).ToBytes();
            File.WriteAllBytes(Path.Combine(folder, UpdateManifest.FileName), manifest);
            File.WriteAllText(Path.Combine(folder, UpdateManifest.SignatureFileName), UpdateSignature.Sign(manifest, key));
            return Verify(folder, publicKeyFile);
        }
        case ["verify", var folder, var publicKeyFile]: return Verify(folder, publicKeyFile);
        default: Console.Error.WriteLine("See the top of Program.cs for the commands."); return 2;
    }
}
catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or CryptographicException or FormatException or ArgumentException)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}

static int Verify(string folder, string publicKeyFile)
{
    var manifest = UpdateManifest.Verify(File.ReadAllBytes(Path.Combine(folder, UpdateManifest.FileName)), File.ReadAllText(Path.Combine(folder, UpdateManifest.SignatureFileName)), PublicKeys(publicKeyFile))
        ?? throw new InvalidOperationException("The signature doesn't match the public key that is built into Desky.");
    foreach (var package in manifest.Packages)
    {
        using var stream = File.OpenRead(Path.Combine(folder, package.File));
        if (stream.Length != package.Size || Convert.ToHexStringLower(SHA256.HashData(stream)) != package.Sha256) throw new InvalidOperationException($"{package.File} doesn't match the manifest.");
    }
    Console.WriteLine($"Desky {manifest.Version}: signature and {manifest.Packages.Count} packages are valid.");
    return 0;
}

static string[] PublicKeys(string file) => File.ReadAllLines(file).Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != '#').ToArray();

static string Notes(string changelog, string version)
{
    var section = Regex.Match(changelog.Replace("\r", ""), $@"^## {Regex.Escape(version)}\b[^\n]*\n(.*?)(?=^## |\z)", RegexOptions.Multiline | RegexOptions.Singleline);
    return section.Success ? section.Groups[1].Value.Trim() : throw new InvalidOperationException($"The changelog has no section for {version}.");
}
