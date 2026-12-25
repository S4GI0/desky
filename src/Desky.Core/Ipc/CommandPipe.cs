using System.IO.Pipes;
using System.Text;

namespace Desky.Core.Ipc;

/// <summary>One-line request/response over a named pipe that only the same Windows user can open.</summary>
public sealed class CommandPipe(string name)
{
    private const int MaxLength = 256;
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(5);

    /// <param name="handler">Returns true when the command succeeded.</param>
    public async Task ServeAsync(Func<AppCommand, Task<bool>> handler, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                pipe = new NamedPipeServerStream(name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop).ConfigureAwait(false);
                // Don't let a slow or silent client keep others out.
                _ = AnswerAsync(pipe, handler, stop);
            }
            catch (OperationCanceledException) { pipe?.Dispose(); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                pipe?.Dispose();
                try { await Task.Delay(500, stop).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
            }
        }
    }

    private static async Task AnswerAsync(NamedPipeServerStream pipe, Func<AppCommand, Task<bool>> handler, CancellationToken stop)
    {
        await using var _ = pipe;
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
            limit.CancelAfter(ReadTimeout);
            var command = await ReadLineAsync(pipe, limit.Token).ConfigureAwait(false) is { } line
                ? AppCommand.Parse(line.Split(' ', StringSplitOptions.RemoveEmptyEntries)) : null;
            var ok = command is not null && await handler(command).ConfigureAwait(false);
            await pipe.WriteAsync(Encoding.ASCII.GetBytes(ok ? "ok\n" : "failed\n"), stop).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException) { /* The client went away. */ }
    }

    /// <returns>Null when no instance answered.</returns>
    public async Task<bool?> SendAsync(AppCommand command, TimeSpan connectTimeout, TimeSpan answerTimeout)
    {
        try
        {
            await using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.ConnectAsync((int)connectTimeout.TotalMilliseconds).ConfigureAwait(false);
            await pipe.WriteAsync(Encoding.ASCII.GetBytes(command.ToArguments() + "\n")).ConfigureAwait(false);
            using var limit = new CancellationTokenSource(answerTimeout);
            return await ReadLineAsync(pipe, limit.Token).ConfigureAwait(false) switch { "ok" => true, null => null, _ => false };
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException or OperationCanceledException) { return null; }
    }

    private static async Task<string?> ReadLineAsync(Stream stream, CancellationToken cancel)
    {
        var buffer = new byte[MaxLength];
        var length = 0;
        while (length < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(length), cancel).ConfigureAwait(false);
            if (read == 0) return null;
            length += read;
            var end = Array.IndexOf(buffer, (byte)'\n', 0, length);
            if (end >= 0) return Encoding.ASCII.GetString(buffer, 0, end).TrimEnd('\r');
        }
        return null;
    }
}
