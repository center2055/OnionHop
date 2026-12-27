using System.IO.Pipes;
using System.Text;

namespace OnionHop.App.Start;

/// <summary>
/// How a second start talks to the OnionHop that is already running, as in 3.x: one line for each message, and the answer is
/// that the pipe is closed.
/// </summary>
internal static class InstancePipe
{
    /// <summary>Longer than any message. Another program can write here what it wants.</summary>
    private const int LongestLine = 64;

    /// <summary>
    /// True: the other one has done what the message says. That it could be written proves nothing. Linux and macOS take it for
    /// a program that hangs too, and throw it away when that one stops listening.
    /// </summary>
    public static async Task<bool> SendAsync(string name, string message, TimeSpan patience)
    {
        using var late = new CancellationTokenSource(patience);
        try
        {
            await using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
            await pipe.ConnectAsync(late.Token);
            await pipe.WriteAsync(Encoding.UTF8.GetBytes(message + "\n"), late.Token);
            await pipe.FlushAsync(late.Token);
            return await pipe.ReadAsync(new byte[1], late.Token) == 0;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>Gives every message to <paramref name="take"/>, until it is cancelled.</summary>
    /// <param name="name">Of the pipe.</param>
    /// <param name="take">Gets one line at a time, on any thread. Done when the window has done it.</param>
    /// <param name="patience">Neither who connects and says nothing nor a window that hangs may keep the others waiting.</param>
    /// <param name="log">Gets what went wrong, once for each kind.</param>
    /// <param name="cancel">Ends it.</param>
    public static async Task ListenAsync(string name, Func<string, Task> take, TimeSpan patience, Action<string> log, CancellationToken cancel)
    {
        string? lastProblem = null;
        while (!cancel.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(cancel);
                if (await ReadLineAsync(pipe, patience, cancel) is { Length: > 0 } line) await take(line).WaitAsync(patience, cancel);
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
                return;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or TimeoutException or OperationCanceledException)
            {
                // Another user of this computer can have the name, or the window hangs or is just ending.
                if (lastProblem != error.Message) log($"A second start cannot reach this window: {error.Message}");
                lastProblem = error.Message;
                await Task.Delay(patience / 10, cancel).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    private static async Task<string?> ReadLineAsync(Stream pipe, TimeSpan patience, CancellationToken cancel)
    {
        using var late = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        late.CancelAfter(patience);
        var bytes = new byte[LongestLine];
        var length = 0;
        try
        {
            while (length < bytes.Length && !bytes.AsSpan(0, length).Contains((byte)'\n'))
            {
                var read = await pipe.ReadAsync(bytes.AsMemory(length), late.Token);
                if (read == 0) break;
                length += read;
            }
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            return null;
        }

        return Encoding.UTF8.GetString(bytes, 0, length).Split('\n')[0].Trim();
    }
}
