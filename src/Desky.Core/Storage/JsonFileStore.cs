using System.Text.Json;
using System.Text.Json.Serialization;

namespace Desky.Core.Storage;

/// <summary>
/// Small JSON document with crash-safe writes: data goes to a temporary file, is flushed to disk, then replaces the target.
/// The previous version is kept as ".bak" and used when the main file is unreadable.
/// </summary>
public sealed class JsonFileStore<T>(string path) where T : class
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    private string BackupPath => path + ".bak";

    /// <summary>True when the last <see cref="Load"/> had to fall back to the backup, or found only damaged data.</summary>
    public bool WasDamaged { get; private set; }

    public bool Exists => File.Exists(path) || File.Exists(BackupPath);

    public T? Load()
    {
        WasDamaged = false;
        if (TryRead(path, out var value)) return value;
        var mainDamaged = File.Exists(path);
        if (mainDamaged) PreserveDamaged();
        if (TryRead(BackupPath, out value)) { WasDamaged = true; return value; }
        WasDamaged = mainDamaged || File.Exists(BackupPath);
        return null;
    }

    /// <summary>Whether the stored document has one of these top-level properties. They may be unknown to <typeparamref name="T"/>.</summary>
    public bool HasAny(IReadOnlyCollection<string> names)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var document = JsonDocument.Parse(stream);
            return document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.EnumerateObject().Any(p => names.Contains(p.Name));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return false; }
    }

    public void Save(T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, value, Options);
            stream.Flush(flushToDisk: true);
        }
        // Only a readable file may become the backup, otherwise damage would overwrite the last good copy.
        if (TryRead(path, out _)) File.Copy(path, BackupPath, overwrite: true);
        File.Move(temp, path, overwrite: true);
    }

    public void Delete()
    {
        if (!Directory.Exists(Path.GetDirectoryName(path))) return;
        File.Delete(path);
        File.Delete(BackupPath);
        File.Delete(path + ".tmp");
    }

    private void PreserveDamaged()
    {
        try { File.Copy(path, path + ".damaged", overwrite: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* Best effort: only helps a later bug report. */ }
    }

    private static bool TryRead(string file, out T? value)
    {
        value = null;
        if (!File.Exists(file)) return false;
        try
        {
            using var stream = File.OpenRead(file);
            value = JsonSerializer.Deserialize<T>(stream, Options);
            return value is not null;
        }
        catch (Exception e) when (e is JsonException or NotSupportedException) { return false; }
    }
}
