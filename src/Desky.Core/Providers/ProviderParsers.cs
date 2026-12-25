using System.Text.Json;
using System.Xml;

namespace Desky.Core.Providers;

/// <summary>
/// Reads folder locations from the configuration files that sync clients leave on disk.
/// Each parser extracts folder paths and nothing else; account names, device ids and keys in the same files are skipped.
/// </summary>
public static class ProviderParsers
{
    /// <summary>Dropbox's documented info.json: {"personal": {"path": "…"}, "business": {"path": "…"}}.</summary>
    public static IReadOnlyList<string> Dropbox(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return [];
            return document.RootElement.EnumerateObject()
                .Where(account => account.Value.ValueKind == JsonValueKind.Object)
                .Select(account => account.Value.TryGetProperty("path", out var path) && path.ValueKind == JsonValueKind.String ? path.GetString() : null)
                .OfType<string>().ToList();
        }
        catch (JsonException) { return []; }
    }

    /// <summary>nextcloud.cfg lines such as: 0\Folders\1\localPath=C:/Users/me/Nextcloud/</summary>
    public static IReadOnlyList<string> Nextcloud(IEnumerable<string> lines) => lines
        .Select(line => line.Split('=', 2))
        .Where(parts => parts.Length == 2 && parts[0].TrimEnd().EndsWith(@"\localPath", StringComparison.OrdinalIgnoreCase))
        .Select(parts => parts[1].Trim().Trim('"').Replace('/', '\\').TrimEnd('\\'))
        .Where(path => path.Length > 0)
        .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Syncthing's config.xml also holds its API key. The reader looks only at top-level folder/@path attributes.</summary>
    public static IReadOnlyList<string> Syncthing(TextReader xml)
    {
        var paths = new List<string>();
        try
        {
            using var reader = XmlReader.Create(xml, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            while (reader.Read())
                if (reader is { NodeType: XmlNodeType.Element, Depth: 1, Name: "folder" } && reader.GetAttribute("path") is { Length: > 0 } path)
                    paths.Add(path);
        }
        catch (XmlException) { /* Keep what was read before the damage. */ }
        return paths;
    }
}

public sealed record SyncFolder(string Provider, string Path);
