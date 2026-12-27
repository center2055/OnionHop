using System.Net;
using System.Net.Sockets;
using OnionHop.Tests.FakeTorTests;

namespace OnionHop.Tests.Net;

/// <summary>A server on this computer for tests that need the bytes themselves. It ends every visit when it is disposed.</summary>
internal sealed class LocalService : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly Func<NetworkStream, CancellationToken, Task> _serve;
    private readonly CancellationTokenSource _over = new();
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
        if (_over.IsCancellationRequested) return;
        _listener.Dispose();
        await _over.CancelAsync();
        await _accepting.WaitAsync(FakeTorLab.Patience);
    }

    private async Task AcceptAsync()
    {
        var visits = new List<Task>();
        try
        {
            while (true) visits.Add(ServeAsync(await _listener.AcceptSocketAsync()));
        }
        catch (Exception error) when (error is SocketException or InvalidOperationException)
        {
            // The listener was closed, while it waited or just before.
            await Task.WhenAll(visits);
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
