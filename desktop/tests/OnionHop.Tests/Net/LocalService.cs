using System.Net;
using System.Net.Sockets;

namespace OnionHop.Tests.Net;

/// <summary>A server on this computer for tests that need the bytes themselves. It ends every visit when it is disposed.</summary>
internal sealed class LocalService : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly Func<NetworkStream, CancellationToken, Task> _serve;
    private readonly CancellationTokenSource _closes = new();
    private readonly CancellationTokenSource _over = new();
    private readonly List<Task> _served = [];
    private readonly Task _accepting;
    private int _visits;

    public LocalService(Func<NetworkStream, CancellationToken, Task> serve)
    {
        _serve = serve;
        _listener.Start();
        EndPoint = (IPEndPoint)_listener.LocalEndpoint;
        _accepting = AcceptAsync();
    }

    public IPEndPoint EndPoint { get; }

    public int Visits => Volatile.Read(ref _visits);

    public bool IsSilent => _serve == SilentAsync;

    /// <summary>Takes every connection and never says a word.</summary>
    public static Task SilentAsync(NetworkStream visitor, CancellationToken over) => Task.Delay(Timeout.Infinite, over);

    public static async Task<LocalService> StoppedAsync()
    {
        var service = new LocalService(SilentAsync);
        await service.DisposeAsync();
        return service;
    }

    public async ValueTask DisposeAsync()
    {
        if (_closes.IsCancellationRequested) return;

        // If the port closes while somebody still accepts there, .NET on Windows can forget the caller of just this moment:
        // his connection stays open, and he waits for good (measured, about one in a hundred). And whoever is sent away
        // must find nobody here when he comes back.
        await _closes.CancelAsync();
        await _accepting.InTimeAsync();
        _listener.Dispose();
        await _over.CancelAsync();
        await Task.WhenAll(_served).InTimeAsync();
    }

    private async Task AcceptAsync()
    {
        while (!_closes.IsCancellationRequested)
        {
            try
            {
                _served.Add(ServeAsync(await _listener.AcceptSocketAsync(_closes.Token)));
            }
            catch (SocketException)
            {
                // Windows says so if a caller has hung up before it was his turn. The next one still wants an answer.
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task ServeAsync(Socket socket)
    {
        Interlocked.Increment(ref _visits);
        using var visitor = new NetworkStream(socket, ownsSocket: true);
        try
        {
            await _serve(visitor, _over.Token);
        }
        catch (Exception error) when (error is IOException or OperationCanceledException or SocketException or System.Security.Authentication.AuthenticationException)
        {
            // The visitor is gone or does not like what it sees, which many tests want.
        }
    }
}
