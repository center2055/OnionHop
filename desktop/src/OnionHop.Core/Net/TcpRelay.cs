using System.IO.Pipelines;
using System.Net.Sockets;

namespace OnionHop.Core.Net;

/// <summary>
/// Passes bytes between a program and the connection that Tor made for it.
/// Tor ends a connection as soon as one side says that it has nothing more to send, and the rest of the answer is lost.
/// So Tor is not told. The answer goes on until the site ends it, or until nothing has come for a while (#89).
/// </summary>
internal sealed class TcpRelay(NetworkStream client, PipeReader fromClient, NetworkStream tor, TimeProvider time)
{
    /// <summary>How long a site may stay silent when the program is done. Also the end for programs that are gone.</summary>
    internal static readonly TimeSpan LongestSilence = TimeSpan.FromMinutes(1);

    private bool _torTakesNoMore;

    /// <summary>Done when the answer is complete or one side is gone.</summary>
    /// <param name="send">Sends everything that the program has to say, and ends when the program has ended.</param>
    /// <param name="cancel">Ends both directions.</param>
    public async Task RunAsync(Func<CancellationToken, Task> send, CancellationToken cancel)
    {
        using var silence = new CancellationTokenSource(Timeout.InfiniteTimeSpan, time);
        using var over = CancellationTokenSource.CreateLinkedTokenSource(cancel, silence.Token);
        var sending = send(over.Token);
        var answering = AnswerAsync(sending, silence, over.Token);
        if (await Task.WhenAny(sending, answering).ConfigureAwait(false) == sending && sending.IsCompletedSuccessfully)
        {
            silence.CancelAfter(LongestSilence);
            await EndAsync(answering).ConfigureAwait(false);
        }

        await over.CancelAsync().ConfigureAwait(false);
        await EndAsync(sending).ConfigureAwait(false);
        await EndAsync(answering).ConfigureAwait(false);
        cancel.ThrowIfCancellationRequested();
    }

    public async Task SendAllAsync(CancellationToken cancel)
    {
        bool isLast;
        do
        {
            var read = await fromClient.ReadAsync(cancel).ConfigureAwait(false);
            isLast = read.IsCompleted;
            foreach (var part in read.Buffer) await SendAsync(part, cancel).ConfigureAwait(false);
            fromClient.AdvanceTo(read.Buffer.End);
        }
        while (!isLast);
    }

    /// <summary>
    /// A site can answer and hang up before it has read everything. The program must not be cut off then, or it never
    /// sees the answer. It sends into the void until it is done.
    /// </summary>
    public async ValueTask SendAsync(ReadOnlyMemory<byte> bytes, CancellationToken cancel)
    {
        if (_torTakesNoMore) return;
        try
        {
            await tor.WriteAsync(bytes, cancel).ConfigureAwait(false);
        }
        catch (IOException)
        {
            _torTakesNoMore = true;
        }
    }

    private async Task AnswerAsync(Task sending, CancellationTokenSource silence, CancellationToken cancel)
    {
        var buffer = new byte[16 * 1024];
        while (await tor.ReadAsync(buffer, cancel).ConfigureAwait(false) is > 0 and var count)
        {
            if (sending.IsCompleted) silence.CancelAfter(LongestSilence);
            await client.WriteAsync(buffer.AsMemory(0, count), cancel).ConfigureAwait(false);
        }
    }

    private static async Task EndAsync(Task direction)
    {
        try
        {
            await direction.ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or OperationCanceledException)
        {
            // One side is gone, or it is over. Nobody is left who could be told.
        }
    }
}
