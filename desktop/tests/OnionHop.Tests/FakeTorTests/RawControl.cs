using System.Net;
using System.Net.Sockets;
using System.Text;

namespace OnionHop.Tests.FakeTorTests;

/// <summary>A controller made by hand from the control-spec. It knows nothing of the code of FakeTor.</summary>
public sealed class RawControl : IDisposable
{
    private readonly NetworkStream _stream;
    private readonly StreamReader _reader;
    private readonly Queue<string> _events = [];

    private RawControl(Socket socket)
    {
        _stream = new(socket, ownsSocket: true);
        _reader = new(_stream, Encoding.UTF8);
    }

    public static async Task<RawControl> ConnectAsync(EndPoint address)
    {
        var socket = new Socket(address.AddressFamily, SocketType.Stream, address is IPEndPoint ? ProtocolType.Tcp : ProtocolType.Unspecified);
        await socket.ConnectAsync(address);
        return new(socket);
    }

    public Task SendAsync(string text) => _stream.WriteAsync(Encoding.UTF8.GetBytes(text)).AsTask();

    /// <summary>Sends a command and gives the whole reply. Events that come in between are kept for later.</summary>
    public async Task<string> AskAsync(string command)
    {
        await SendAsync(command + "\r\n");
        while (true)
        {
            string message = await ReadMessageAsync() ?? throw new EndOfStreamException("Closed without a reply.");
            if (!message.StartsWith('6'))
                return message;
            _events.Enqueue(message);
        }
    }

    /// <summary>The value of one GETINFO key, on one line or many.</summary>
    public async Task<string> InfoAsync(string key)
    {
        string reply = await AskAsync("GETINFO " + key);
        Assert.EndsWith("250 OK\r\n", reply, StringComparison.Ordinal);
        string value = reply[$"250-{key}=".Length..^"\r\n250 OK\r\n".Length];
        return reply.StartsWith("250+", StringComparison.Ordinal) ? value[2..^3] : value;
    }

    public async Task<string> NextEventAsync() =>
        _events.TryDequeue(out string? kept) ? kept : await ReadMessageAsync() ?? throw new EndOfStreamException("Closed without an event.");

    /// <summary>The next event that contains the text. Others are thrown away.</summary>
    public async Task<string> EventWithAsync(string text)
    {
        while (true)
            if (await NextEventAsync() is { } message && message.Contains(text, StringComparison.Ordinal))
                return message;
    }

    /// <summary>One reply or event with all its lines. Null if the connection is closed.</summary>
    public async Task<string?> ReadMessageAsync()
    {
        var message = new StringBuilder();
        while (true)
        {
            if (await ReadLineAsync() is not { } line)
                return message.Length > 0 ? message.ToString() : null;
            message.Append(line).Append("\r\n");
            if (line.Length > 3 && line[3] == ' ')
                return message.ToString();
            if (line.Length <= 3 || line[3] != '+')
                continue;
            for (line = null; line != "."; message.Append(line).Append("\r\n"))
                line = await ReadLineAsync() ?? throw new EndOfStreamException("Closed inside of a data block.");
        }
    }

    public void Dispose()
    {
        _reader.Dispose();
        _stream.Dispose();
    }

    private Task<string?> ReadLineAsync() => _reader.ReadLineAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(FakeTorLab.Patience);
}
