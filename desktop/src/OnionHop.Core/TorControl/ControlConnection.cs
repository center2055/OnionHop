using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Channels;

namespace OnionHop.Core.TorControl;

/// <summary>
/// The one connection to a Tor, for its whole life: Tor ends when it closes. Several callers can ask at the same time, Tor
/// answers in order.
/// </summary>
internal sealed class ControlConnection : IAsyncDisposable
{
    private static readonly TimeSpan UsualLimit = TimeSpan.FromSeconds(10);

    private readonly Socket _socket;
    private readonly NetworkStream _stream;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _sending = new(1);
    private readonly Channel<ControlReply> _events = Channel.CreateUnbounded<ControlReply>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Lock _lock = new();

    // Null once the connection is over.
    private Queue<TaskCompletionSource<ControlReply>>? _waiting = [];
    private readonly Task _reading;

    private ControlConnection(Socket socket, TimeProvider time)
    {
        _socket = socket;
        _stream = new NetworkStream(socket, ownsSocket: true);
        _time = time;
        _reading = ReadAsync();
    }

    /// <summary>What Tor tells by itself, for one reader. Ends with the connection.</summary>
    public ChannelReader<ControlReply> Events => _events.Reader;

    public static async Task<ControlConnection> OpenAsync(int port, TimeProvider time, CancellationToken cancel)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(new IPEndPoint(IPAddress.Loopback, port), cancel).ConfigureAwait(false);
            return new ControlConnection(socket, time);
        }
        catch (SocketException error)
        {
            socket.Dispose();
            throw new IOException("Tor does not take a control connection.", error);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    public Task<ControlReply> AskAsync(string command, CancellationToken cancel) => AskAsync(command, UsualLimit, cancel);

    /// <summary>Asks and waits for the answer to exactly this. Whoever stops waiting does not disturb the others.</summary>
    /// <exception cref="IOException">The connection is over.</exception>
    /// <exception cref="TimeoutException">Tor did not answer in time.</exception>
    public async Task<ControlReply> AskAsync(string command, TimeSpan limit, CancellationToken cancel)
    {
        // Behind a line break another command would begin.
        if (command.Any(char.IsControl)) throw new ArgumentException("A control command is one line.");

        using var timer = new CancellationTokenSource(limit, _time);
        using var over = CancellationTokenSource.CreateLinkedTokenSource(cancel, timer.Token);
        try
        {
            var answer = await SendAsync(Encoding.UTF8.GetBytes(command + "\r\n"), over.Token).ConfigureAwait(false);
            return await answer.WaitAsync(over.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new TimeoutException($"Tor did not answer {command.Split(' ')[0]} in time.");
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stream.DisposeAsync().ConfigureAwait(false);
        await _reading.ConfigureAwait(false);
    }

    private async Task<Task<ControlReply>> SendAsync(byte[] command, CancellationToken cancel)
    {
        var answer = new TaskCompletionSource<ControlReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        await _sending.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            lock (_lock) (_waiting ?? throw IsOver()).Enqueue(answer);

            // Only the waiting ends with the token: half a command would become one with the next.
            await _stream.WriteAsync(command, CancellationToken.None).AsTask().WaitAsync(cancel).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            throw IsOver();
        }
        finally
        {
            _sending.Release();
        }

        return answer.Task;
    }

    private async Task ReadAsync()
    {
        var parser = new ControlReplyParser();
        using var reader = new StreamReader(_stream, new UTF8Encoding(false));
        try
        {
            while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                if (parser.Take(line) is { } reply) Hand(reply);
            }
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException or FormatException)
        {
            // Every one of them is the end. Whoever still waits is told below.
        }

        _socket.Dispose();
        Queue<TaskCompletionSource<ControlReply>> left;
        lock (_lock) (left, _waiting) = (_waiting!, null);
        foreach (var waiting in left)
        {
            waiting.TrySetException(IsOver());
            // Nobody may be there any more to look at it.
            _ = waiting.Task.Exception;
        }

        _events.Writer.Complete();
    }

    private void Hand(ControlReply reply)
    {
        if (reply.IsEvent)
        {
            _events.Writer.TryWrite(reply);
            return;
        }

        lock (_lock)
        {
            Debug.Assert(_waiting is not null, "Only the end of the reading takes the queue away.");
            if (_waiting.TryDequeue(out var first)) first.TrySetResult(reply);
        }
    }

    private static IOException IsOver() => new("The control connection to Tor is over.");
}
