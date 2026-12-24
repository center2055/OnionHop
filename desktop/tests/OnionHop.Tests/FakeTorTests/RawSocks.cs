using System.Net;
using System.Net.Sockets;
using System.Text;

namespace OnionHop.Tests.FakeTorTests;

/// <summary>An app made by hand that speaks SOCKS5 byte by byte. It knows nothing of the code of FakeTor.</summary>
public sealed class RawSocks : IDisposable
{
    private const byte Connect = 1;
    private const byte Resolve = 0xF0;
    private const byte ResolvePtr = 0xF1;

    private readonly NetworkStream _stream;

    private RawSocks(Socket socket) => _stream = new(socket, ownsSocket: true);

    /// <param name="address">The SOCKS port.</param>
    /// <param name="device">The address that the app comes from, if a test needs more than one.</param>
    public static async Task<RawSocks> ConnectAsync(IPEndPoint address, IPAddress? device = null)
    {
        var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        if (device is not null)
            socket.Bind(new IPEndPoint(device, 0));
        await socket.ConnectAsync(address);
        return new(socket);
    }

    /// <summary>Greets without a login. Gives the reply to CONNECT.</summary>
    public async Task<byte[]> ConnectToAsync(string host, int port)
    {
        await GreetAsync();
        return await RequestAsync(Connect, Target(host, port));
    }

    /// <summary>Greets with a login, and only with that. Gives the reply to CONNECT.</summary>
    public async Task<byte[]> ConnectToAsync(string host, int port, string user, string password)
    {
        await SendAsync(5, 1, 2);
        Assert.Equal([5, 2], await ReadAsync(2));
        await SendAsync([1, (byte)user.Length, .. Encoding.ASCII.GetBytes(user), (byte)password.Length, .. Encoding.ASCII.GetBytes(password)]);
        Assert.Equal([1, 0], await ReadAsync(2));
        return await RequestAsync(Connect, Target(host, port));
    }

    public async Task<byte[]> ResolveAsync(string host)
    {
        await GreetAsync();
        return await RequestAsync(Resolve, Target(host, 0));
    }

    public async Task<byte[]> ResolvePtrAsync(string address)
    {
        await GreetAsync();
        return await RequestAsync(ResolvePtr, Target(address, 0));
    }

    public async Task GreetAsync()
    {
        await SendAsync(5, 1, 0);
        Assert.Equal([5, 0], await ReadAsync(2));
    }

    public async Task<byte[]> RequestAsync(byte command, byte[] target)
    {
        await SendAsync([5, command, 0, .. target]);
        return await ReadReplyAsync();
    }

    public Task SendAsync(params byte[] bytes) => _stream.WriteAsync(bytes).AsTask();

    public async Task<byte[]> ReadAsync(int count)
    {
        byte[] bytes = new byte[count];
        await _stream.ReadExactlyAsync(bytes).AsTask().WaitAsync(FakeTorLab.Patience);
        return bytes;
    }

    /// <summary>Everything until the connection is closed.</summary>
    public async Task<byte[]> ReadToEndAsync()
    {
        using var all = new MemoryStream();
        await _stream.CopyToAsync(all).WaitAsync(FakeTorLab.Patience);
        return all.ToArray();
    }

    public async Task<string> EchoAsync(string text)
    {
        await SendAsync(Encoding.ASCII.GetBytes(text));
        return Encoding.ASCII.GetString(await ReadAsync(text.Length));
    }

    public static byte[] Target(string host, int port)
    {
        byte[] address = IPAddress.TryParse(host, out var ip)
            ? [ip.AddressFamily == AddressFamily.InterNetworkV6 ? (byte)4 : (byte)1, .. ip.GetAddressBytes()]
            : [3, (byte)host.Length, .. Encoding.ASCII.GetBytes(host)];
        return [.. address, (byte)(port >> 8), (byte)port];
    }

    public void Dispose() => _stream.Dispose();

    private async Task<byte[]> ReadReplyAsync()
    {
        byte[] head = await ReadAsync(4);
        byte[] name = head[3] == 3 ? await ReadAsync(1) : [];
        int length = head[3] switch { 4 => 16, 3 => name[0], _ => 4 };
        return [.. head, .. name, .. await ReadAsync(length + 2)];
    }
}
