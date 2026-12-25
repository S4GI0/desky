using Desky.Core.Storage;

namespace Desky.Core.Switching;

public enum SwitchPhase { Validating, SavingLayout, Redirecting, WaitingForDesktop, RestoringIcons, RollingBack, Done }

/// <summary>Written before the desktop is redirected and deleted when the switch is complete. If it exists at startup, a switch was interrupted.</summary>
public sealed record SwitchJournal(
    Guid OperationId, DateTimeOffset StartedAt,
    Guid SourceLayoutId, string SourcePath, string? SourceRawRegistryValue,
    Guid DestinationLayoutId, string DestinationPath);

public sealed class JournalStore(AppPaths paths)
{
    private readonly JsonFileStore<SwitchJournal> _file = new(paths.Journal);
    /// <summary>A readable file without the two folders can't be acted on, so it counts as no journal.</summary>
    public SwitchJournal? Load() => _file.Load() is { SourcePath.Length: > 0, DestinationPath.Length: > 0 } journal ? journal : null;
    public void Save(SwitchJournal journal) => _file.Save(journal);
    public void Clear() => _file.Delete();

    /// <summary>Remembers that "Align icons to grid" was turned off temporarily, so it can be turned back on after a crash.</summary>
    public bool SnapToGridPending
    {
        get => File.Exists(paths.SnapMarker);
        set => Mark(paths.SnapMarker, value);
    }

    /// <summary>Remembers that the desktop icons are out of sight during a switch, so they come back after a crash.</summary>
    public bool IconsHiddenPending
    {
        get => File.Exists(paths.IconsMarker);
        set => Mark(paths.IconsMarker, value);
    }

    private void Mark(string file, bool exists)
    {
        if (exists) { Directory.CreateDirectory(paths.Root); File.WriteAllText(file, ""); }
        else if (File.Exists(file)) File.Delete(file);
    }
}

/// <summary>Exclusive across threads and processes. The OS releases the file handle if the process dies, so it can't go stale.</summary>
public sealed class SwitchLock(AppPaths paths)
{
    public IDisposable? TryAcquire()
    {
        Directory.CreateDirectory(paths.Root);
        try { return new FileStream(paths.Lock, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}
