using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace OnionHop.Tests.Fetch;

/// <summary>What the server does to a connection.</summary>
public enum Fault
{
    /// <summary>Promises everything, sends half and hangs up.</summary>
    HangsUp,

    /// <summary>Promises everything, sends half and keeps the connection open.</summary>
    FallsSilent,
}

/// <summary>A web server on this computer that can break its connections.</summary>
public sealed class FileServer : IAsyncDisposable
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource stop = new();
    private readonly ConcurrentDictionary<string, byte[]> files = new();
    private readonly ConcurrentQueue<Fault> faults = new();
    private readonly ConcurrentQueue<string> requests = new();
    private readonly Task running;

    public FileServer()
    {
        listener.Start();
        running = RunAsync();
    }

    public IReadOnlyList<string> Requests => [.. requests];

    public string Add(string name, byte[] content)
    {
        files[name] = content;
        return AddressOf(name);
    }

    public string AddressOf(string name) => $"http://{listener.LocalEndpoint}/{name}";

    /// <summary>Each of the next connections gets one of these.</summary>
    public void Plan(params Fault[] next)
    {
        foreach (var fault in next) faults.Enqueue(fault);
    }

    public async ValueTask DisposeAsync()
    {
        await stop.CancelAsync();
        await running;
        listener.Dispose();
        stop.Dispose();
    }

    private async Task RunAsync()
    {
        var open = new List<Task>();
        try
        {
            while (true) open.Add(ServeAsync(await listener.AcceptTcpClientAsync(stop.Token)));
        }
        catch (OperationCanceledException)
        {
            await Task.WhenAll(open);
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using var connection = client;
        try
        {
            var stream = connection.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
            var name = (await reader.ReadLineAsync(stop.Token))!.Split(' ')[1].TrimStart('/');
            while (await reader.ReadLineAsync(stop.Token) is { Length: > 0 }) { }
            requests.Enqueue(name);

            var found = files.TryGetValue(name, out var content);
            content ??= [];
            var head = $"HTTP/1.1 {(found ? "200 OK" : "404 Not Found")}\r\nContent-Length: {content.Length}\r\nConnection: close\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(head), stop.Token);
            var isBroken = faults.TryDequeue(out var fault);
            await stream.WriteAsync(isBroken ? content.AsMemory(0, content.Length / 2) : content, stop.Token);
            if (isBroken && fault == Fault.FallsSilent) await Task.Delay(Timeout.Infinite, stop.Token);
        }
        catch (Exception e) when (e is IOException or OperationCanceledException)
        {
            // The client went away or the test is over.
        }
    }
}
