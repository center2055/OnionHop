using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Text;
using OnionHop.Tests.Net;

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
    private readonly LocalService service;
    private readonly ConcurrentDictionary<string, byte[]> files = new();
    private readonly ConcurrentQueue<Fault> faults = new();
    private readonly ConcurrentQueue<string> requests = new();

    public FileServer() => service = new LocalService(ServeAsync);

    public IReadOnlyList<string> Requests => [.. requests];

    public string Add(string name, byte[] content)
    {
        files[name] = content;
        return AddressOf(name);
    }

    public string AddressOf(string name) => $"http://{service.EndPoint}/{name}";

    /// <summary>Each of the next connections gets one of these.</summary>
    public void Plan(params Fault[] next)
    {
        foreach (var fault in next) faults.Enqueue(fault);
    }

    public ValueTask DisposeAsync() => service.DisposeAsync();

    private async Task ServeAsync(NetworkStream stream, CancellationToken over)
    {
        using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
        var name = (await reader.ReadLineAsync(over))!.Split(' ')[1].TrimStart('/');
        while (await reader.ReadLineAsync(over) is { Length: > 0 }) { }
        requests.Enqueue(name);

        var found = files.TryGetValue(name, out var content);
        content ??= [];
        var head = $"HTTP/1.1 {(found ? "200 OK" : "404 Not Found")}\r\nContent-Length: {content.Length}\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), over);
        var isBroken = faults.TryDequeue(out var fault);
        await stream.WriteAsync(isBroken ? content.AsMemory(0, content.Length / 2) : content, over);
        if (isBroken && fault == Fault.FallsSilent) await Task.Delay(Timeout.Infinite, over);
    }
}
