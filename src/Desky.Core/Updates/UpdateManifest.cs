using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Desky.Core.Updates;

/// <param name="Arch">"x64" or "arm64".</param>
/// <param name="File">Name of the installer among the files of the release.</param>
public sealed record UpdatePackage(string Arch, string File, long Size, string Sha256);

/// <summary>
/// Describes one release. It is signed, and nothing in it is used before the signature was checked: GitHub, the network and the
/// release page are all untrusted.
/// </summary>
public sealed partial record UpdateManifest(int Schema, string Product, string Version, DateTimeOffset Published, string Notes, IReadOnlyList<UpdatePackage> Packages)
{
    public const string FileName = "desky-update.json", SignatureFileName = "desky-update.json.sig", ProductName = "Desky";
    public const int CurrentSchema = 1, MaxBytes = 256 * 1024;
    public const long MaxPackageBytes = 500L * 1024 * 1024;

    [GeneratedRegex(@"^Desky-[0-9A-Za-z.-]{1,80}-setup\.exe$", RegexOptions.CultureInvariant)]
    private static partial Regex PackageName { get; }
    [GeneratedRegex("^[0-9a-f]{64}$", RegexOptions.CultureInvariant)]
    private static partial Regex Hash { get; }

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true };

    public byte[] ToBytes() => JsonSerializer.SerializeToUtf8Bytes(this, Json);

    /// <summary>Checks the signature first and parses only then. Returns null for anything that isn't a genuine, well-formed manifest.</summary>
    public static UpdateManifest? Verify(ReadOnlySpan<byte> manifest, string signature, IEnumerable<string> publicKeys)
    {
        if (manifest.Length is 0 or > MaxBytes || !UpdateSignature.IsValid(manifest, signature, publicKeys)) return null;
        try
        {
            return JsonSerializer.Deserialize<UpdateManifest>(manifest, Json) is { } m && m.IsWellFormed() ? m : null;
        }
        catch (JsonException) { return null; }
    }

    private bool IsWellFormed() =>
        Schema == CurrentSchema && Product == ProductName && AppVersion.TryParse(Version, out _) && Packages.Count is > 0 and <= 8 &&
        Packages.All(p => p is { Arch: "x64" or "arm64" } && PackageName.IsMatch(p.File) && Hash.IsMatch(p.Sha256) && p.Size is > 0 and <= MaxPackageBytes) &&
        Packages.DistinctBy(p => p.Arch).Count() == Packages.Count;
}

/// <summary>RSA-PSS with SHA-256 and keys of at least 3072 bits, as implemented by Windows. Desky contains no cryptography of its own.</summary>
public static class UpdateSignature
{
    public const int MinKeyBits = 3072;

    /// <summary>Keeps a signature made for this purpose from being valid for anything else, and the other way round.</summary>
    private static readonly byte[] Purpose = Encoding.ASCII.GetBytes("Desky update manifest v1\n");

    private static byte[] Message(ReadOnlySpan<byte> manifest) => [.. Purpose, .. manifest];

    public static string Sign(ReadOnlySpan<byte> manifest, RSA key) => Convert.ToBase64String(key.SignData(Message(manifest), HashAlgorithmName.SHA256, RSASignaturePadding.Pss));

    /// <param name="publicKeys">Base64 SubjectPublicKeyInfo. More than one only while a key is being replaced.</param>
    public static bool IsValid(ReadOnlySpan<byte> manifest, string signature, IEnumerable<string> publicKeys)
    {
        byte[] bytes;
        try { bytes = Convert.FromBase64String(signature.Trim()); } catch (FormatException) { return false; }
        var message = Message(manifest);
        foreach (var publicKey in publicKeys)
        {
            try
            {
                using var key = RSA.Create();
                key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey), out _);
                if (key.KeySize >= MinKeyBits && key.VerifyData(message, bytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pss)) return true;
            }
            catch (Exception e) when (e is CryptographicException or FormatException) { /* A key that can't be read verifies nothing. */ }
        }
        return false;
    }
}
