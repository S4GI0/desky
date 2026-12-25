using System.Globalization;
using Desky.Core.Switching;

namespace Desky.Core.Diagnostics;

/// <summary>
/// Small local log of event codes. Exceptions are reduced to type and HRESULT because their messages usually contain paths.
/// </summary>
public sealed class FileEventLog(string directory, TimeProvider? clock = null) : IEventLog
{
    private const long MaxSize = 512 * 1024;
    private readonly Lock _gate = new();
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    private string Current => Path.Combine(directory, "desky.log");

    public void Write(string code, string? detail = null, Exception? exception = null)
    {
        var line = string.Join(' ', new[]
        {
            _clock.GetUtcNow().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture), code, detail,
            exception is null ? null : FormattableString.Invariant($"{exception.GetType().Name} 0x{exception.HResult:X8}"),
            exception?.InnerException is { } inner ? FormattableString.Invariant($"<- {inner.GetType().Name} 0x{inner.HResult:X8}") : null,
        }.Where(p => p is not null));
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(directory);
                if (File.Exists(Current) && new FileInfo(Current).Length > MaxSize) File.Move(Current, Current + ".1", overwrite: true);
                File.AppendAllText(Current, line + Environment.NewLine);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* Logging must never break the app. */ }
        }
    }

    public IReadOnlyList<string> Tail(int lines)
    {
        lock (_gate)
        {
            try { return File.Exists(Current) ? File.ReadLines(Current).TakeLast(lines).ToList() : []; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
        }
    }
}
