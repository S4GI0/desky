using Desky.Core.Storage;

namespace Desky.Core.Updates;

/// <param name="From">The version that started the installer.</param>
/// <param name="To">The version it should have installed.</param>
public sealed record PendingUpdate(string From, string To);

/// <summary>Remembers across the restart that an installer was started, so the next start can say how it went.</summary>
public sealed class UpdateRecord(string folder)
{
    private readonly JsonFileStore<PendingUpdate> _file = new(Path.Combine(folder, "pending.json"));

    public string Folder => folder;

    public void Begin(string from, string to) => _file.Save(new PendingUpdate(from, to));
    public void Cancel() => _file.Delete();

    /// <summary>Call once at startup. Cleans up and returns what to tell the user, or null if no update was started.</summary>
    public Issue? Finish(string running)
    {
        if (!Directory.Exists(folder)) return null;
        var pending = _file.Load();
        _file.Delete();
        var done = pending is not null && AppVersion.TryParse(running, out var now) && AppVersion.TryParse(pending.To, out var to) && now.CompareTo(to) >= 0;
        // After a failure the verified installer stays, so trying again needs no new download.
        if (pending is null || done)
            foreach (var file in Directory.EnumerateFiles(folder).Where(f => Path.GetFileName(f).StartsWith("Desky-", StringComparison.Ordinal) || Path.GetFileName(f) == "setup.log"))
                try { File.Delete(file); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* Still in use: next time. */ }
        if (pending is null) return null;
        return done
            ? Issue.Success("update.done", $"Desky was updated to {running}.", "Your desktops, shortcuts and icon positions are unchanged.")
            : Issue.Warning("update.failed", $"The update to {pending.To} wasn't installed. You still have {running}.", "Your desktops and settings are unchanged. You can try again in Settings.");
    }
}
