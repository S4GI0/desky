namespace Desky.Core.FileSystem;

public sealed record ValidationResult(DirectoryProbeResult Probe, IReadOnlyList<Issue> Issues)
{
    public bool IsValid => Issues.All(i => i.Severity != IssueSeverity.Error);
    public Issue? FirstError => Issues.FirstOrDefault(i => i.Severity == IssueSeverity.Error);
}

/// <param name="Exact">Folders that must not themselves be a desktop (their subfolders may be), e.g. the user profile root.</param>
/// <param name="Trees">Folders that must not contain a desktop at any depth, e.g. the Windows directory.</param>
public sealed record ProtectedLocations(IReadOnlyList<string> Exact, IReadOnlyList<string> Trees)
{
    public static readonly ProtectedLocations None = new([], []);
}

public sealed class DirectoryValidator(IDirectoryProbe probe, ProtectedLocations? protectedLocations = null, TimeSpan? timeout = null)
{
    // Explorer and many applications still break on paths near MAX_PATH; leave room for file names.
    public const int MaxPathLength = 200;

    private readonly ProtectedLocations _protected = protectedLocations ?? ProtectedLocations.None;
    private readonly TimeSpan _timeout = timeout ?? TimeSpan.FromSeconds(8);

    /// <summary>Probes with a time limit: a disconnected network drive can block file APIs for a long time.</summary>
    public async Task<DirectoryProbeResult> ProbeAsync(string path)
    {
        try { return await Task.Run(() => probe.Probe(path)).WaitAsync(_timeout).ConfigureAwait(false); }
        catch (TimeoutException) { return DirectoryProbeResult.Unavailable(DirectoryAvailability.TimedOut); }
    }

    public async Task<bool> ExistsAsync(string path)
    {
        try { return await Task.Run(() => probe.Exists(path)).WaitAsync(_timeout).ConfigureAwait(false); }
        catch (TimeoutException) { return false; }
    }

    public async Task<ValidationResult> ValidateAsync(string? path)
    {
        if (ValidateShape(path) is { } shapeError)
            return new ValidationResult(DirectoryProbeResult.Unavailable(DirectoryAvailability.Error), [shapeError]);

        var result = await ProbeAsync(path!).ConfigureAwait(false);
        var issues = new List<Issue>();
        if (DescribeUnavailable(result.Availability, path!) is { } unavailable)
        {
            issues.Add(unavailable);
            return new ValidationResult(result, issues);
        }

        if (result.RealPath is { } real && IsProtected(real))
        {
            issues.Add(Protected);
            return new ValidationResult(result, issues);
        }

        if (!result.CanWrite)
            issues.Add(Issue.Warning("path.readonly", "You can't create files in this folder.", "The desktop will open, but new files can't be saved to it."));
        if (result.Storage == StorageKind.Removable)
            issues.Add(Issue.Warning("path.removable", "This folder is on a removable drive.", "Switch to another desktop before you unplug it."));
        if (result.Storage == StorageKind.Network)
            issues.Add(Issue.Warning("path.network", "This folder is on a network drive.", "The desktop is empty while the network is unavailable."));
        var placeholders = result.Entries.Count(e => e.IsPlaceholder);
        if (placeholders > 0)
            issues.Add(Issue.Info("path.placeholders", $"{placeholders} item(s) are online-only and open only when your sync app can download them."));
        return new ValidationResult(result, issues);
    }

    /// <summary>Checks that need no disk access.</summary>
    public Issue? ValidateShape(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return Issue.Error("path.empty", "Choose a folder for this desktop.");
        if (path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || !Path.IsPathFullyQualified(path))
            return Issue.Error("path.invalid", "This isn't a full folder path.", "Use Browse to pick a folder.");
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal))
            return Issue.Error("path.device", "Device paths can't be used as a desktop.", "Pick a normal folder.");

        string normalized;
        try { normalized = PathRules.Normalize(path); }
        catch (Exception e) when (e is ArgumentException or IOException or NotSupportedException)
        {
            return Issue.Error("path.invalid", "This folder path isn't valid.", "Use Browse to pick a folder.");
        }

        if (normalized.Length > MaxPathLength)
            return Issue.Error("path.long", "This folder path is too long for Windows Explorer to use as a desktop.", "Pick a folder closer to the top of the drive.");
        if (PathRules.AreSame(normalized, Path.GetPathRoot(normalized)))
            return Issue.Error("path.root", "A whole drive can't be used as a desktop.", "Create a folder on the drive and use that instead.");
        return IsProtected(normalized) ? Protected : null;
    }

    private static Issue Protected => Issue.Error("path.protected", "Windows or your apps use this folder, so it can't be a desktop.", "Create a new folder and use that instead.");

    private bool IsProtected(string path) => _protected.Exact.Any(p => PathRules.AreSame(p, path)) ||
        _protected.Trees.Any(p => PathRules.AreSame(p, path) || PathRules.IsInside(path, p));

    public static Issue? DescribeUnavailable(DirectoryAvailability availability, string path) => availability switch
    {
        DirectoryAvailability.Available => null,
        DirectoryAvailability.Missing => Issue.Error("path.missing", $"The folder \"{path}\" doesn't exist.", "It may have been moved or renamed, or your sync app hasn't created it yet."),
        DirectoryAvailability.NotADirectory => Issue.Error("path.file", $"\"{path}\" is a file, not a folder."),
        DirectoryAvailability.AccessDenied => Issue.Error("path.denied", $"You don't have permission to open \"{path}\"."),
        DirectoryAvailability.DriveUnavailable => Issue.Error("path.drive", $"The drive for \"{path}\" isn't available.", "Connect the drive or start your sync app, then try again."),
        DirectoryAvailability.TimedOut => Issue.Error("path.timeout", $"\"{path}\" isn't responding.", "Check the network connection or your sync app, then try again."),
        _ => Issue.Error("path.error", $"\"{path}\" can't be read.", "Check that the drive is connected and working."),
    };
}
