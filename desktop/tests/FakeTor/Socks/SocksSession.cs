using System.IO.Pipelines;
using System.Net;
using System.Net.Sockets;
using FakeTor.Configuration;
using FakeTor.Network;
using FakeTor.Scripts;

namespace FakeTor.Socks;

/// <summary>One connection of an app to the SOCKS port, from the first byte to the last.</summary>
internal sealed class SocksSession(FakeTorProcess tor, Socket socket, PortLine port)
{
    private static readonly StreamEnd Refused = new("CONNECTREFUSED", Remote: true);

    public async Task RunAsync(CancellationToken cancel)
    {
        await using var app = new NetworkStream(socket, ownsSocket: true);
        if (await ReadRequestAsync(app, cancel) is { } request)
            await ServeAsync(app, request, cancel);
        else
            await LastWords.CloseAsync(socket, app, cancel);
    }

    /// <summary>Null if the connection has no good request. What Tor says to that is then said.</summary>
    private async Task<SocksRequest?> ReadRequestAsync(NetworkStream app, CancellationToken cancel)
    {
        byte[] first = new byte[1];
        await app.ReadExactlyAsync(first, cancel);
        if (first[0] is (byte)'G' or (byte)'H' or (byte)'P' or (byte)'C')
        {
            await app.WriteAsync("HTTP/1.0 501 Tor is not an HTTP Proxy\r\nContent-Type: text/html; charset=iso-8859-1\r\n\r\n"u8.ToArray(), cancel);
            return null;
        }
        bool preferNoLogin = port.Has("PreferSOCKSNoAuth") || port.Has("NoIsolateSOCKSAuth");
        if (await SocksProtocol.ReadRequestAsync(app, first[0], preferNoLogin, cancel) is not var (code, request))
            return null;
        tor.Record(request);
        if (code == SocksProtocol.Succeeded)
            return request;
        await app.WriteAsync(SocksProtocol.Reply(code, request), cancel);
        return null;
    }

    private async Task ServeAsync(NetworkStream app, SocksRequest request, CancellationToken cancel)
    {
        // The app is read from the start: it may send before it has its answer, and Tor drops the stream at once if the app gives up.
        var fromApp = new Pipe();
        using var stream = tor.Network.Open(request, port, socket.RemoteEndPoint);
        using var appIsGone = new CancellationTokenSource();
        using var givenUp = CancellationTokenSource.CreateLinkedTokenSource(cancel, stream.Cut, appIsGone.Token);
        var reading = ReadAppAsync(app, fromApp.Writer, appIsGone, cancel);
        var end = StreamEnd.Done;
        try
        {
            end = request.Command == SocksCommand.Connect
                ? await ConnectAsync(app, fromApp.Reader, stream, request, givenUp.Token, cancel)
                : await ResolveAsync(app, stream, request, givenUp.Token, cancel);
        }
        catch (OperationCanceledException) when (appIsGone.IsCancellationRequested)
        {
            // Nobody waits for an answer.
        }
        finally
        {
            tor.Network.Close(stream, end);
            await LastWords.CloseAsync(socket, fromApp.Reader.AsStream(leaveOpen: true), cancel);
            app.Close();
            await fromApp.Reader.CompleteAsync();
            await reading;
        }
    }

    private async Task<StreamEnd> ResolveAsync(
        NetworkStream app, TorStream stream, SocksRequest request, CancellationToken givenUp, CancellationToken cancel)
    {
        string? answer = null;
        StreamEnd end;
        try
        {
            (answer, end) = await LookUpAsync(stream, request, givenUp);
        }
        catch (OperationCanceledException) when (stream.CutReason is not null)
        {
            end = stream.CutReason.Value;
        }
        byte[] reply = answer is null ? SocksProtocol.ReplyNotResolved(SocksProtocol.CodeOf(end.Reason)) : SocksProtocol.ReplyResolved(answer);
        await app.WriteAsync(reply, cancel);
        return end;
    }

    private async Task<(string? Answer, StreamEnd End)> LookUpAsync(TorStream stream, SocksRequest request, CancellationToken cancel)
    {
        bool forName = request.Command == SocksCommand.Resolve;
        // An address needs no looking up, so Tor gives it right back.
        if (forName && !request.IsByName)
            return (request.Host, StreamEnd.Done);
        if (!await tor.Network.AttachAsync(stream, cancel))
            return (null, new("TIMEOUT"));
        tor.Network.Report(stream, "SENTRESOLVE");
        var site = tor.Script.Sites.FirstOrDefault(site => forName ? site.IsNamed(request.Host) : site.Address == request.Host);
        await Task.Delay(site?.Delay ?? TimeSpan.Zero, tor.Time, cancel);
        return site is { Fails: null } ? (forName ? site.Address : site.Host, StreamEnd.Done) : (null, new(site?.Fails ?? "RESOLVEFAILED", Remote: true));
    }

    private async Task<StreamEnd> ConnectAsync(
        NetworkStream app, PipeReader fromApp, TorStream stream, SocksRequest request, CancellationToken givenUp, CancellationToken cancel)
    {
        var site = tor.Script.Sites.FirstOrDefault(site => site.Fits(request.Host, request.Port));
        Socket? server = null;
        StreamEnd end;
        try
        {
            (server, end) = await ReachAsync(site, stream, request, givenUp);
        }
        catch (OperationCanceledException) when (stream.CutReason is not null)
        {
            end = stream.CutReason.Value;
        }

        if (server is null || site is null)
        {
            tor.Network.Report(stream, "FAILED", end);
            await app.WriteAsync(SocksProtocol.Reply(SocksProtocol.CodeOf(end.Reason), request), cancel);
            return end;
        }
        using (server)
        {
            stream.Target = $"{Bracketed(request.IsByName ? site.Address : request.Host)}:{request.Port}";
            tor.Network.Report(stream, "REMAP");
            tor.Network.Report(stream, "SUCCEEDED");
            await app.WriteAsync(SocksProtocol.Reply(SocksProtocol.Succeeded, request), cancel);
            return await CarryAsync(app, fromApp, server, site, stream, cancel);
        }
    }

    /// <summary>The connection to the test server, or the reason why there is none.</summary>
    private async Task<(Socket? Server, StreamEnd End)> ReachAsync(TorSite? site, TorStream stream, SocksRequest request, CancellationToken cancel)
    {
        if (IsLocalName(request.Host) || (IPAddress.TryParse(request.Host, out var address) && IsPrivate(address)))
        {
            tor.Log.Warn("Rejecting SOCKS request for anonymous connection to private address [scrubbed].");
            return (null, new("PRIVATE_ADDR"));
        }
        if (!await tor.Network.AttachAsync(stream, cancel))
            return (null, new("TIMEOUT"));
        tor.Network.Report(stream, "SENTCONNECT");
        await Task.Delay(site?.Delay ?? TimeSpan.Zero, tor.Time, cancel);
        if (site is not { Fails: null, Server: { } end })
            return (null, site?.Fails is { } reason ? new(reason, Remote: true) : Refused);

        var server = new Socket(end.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            await server.ConnectAsync(end, cancel);
            return (server, default);
        }
        catch (SocketException)
        {
            server.Dispose();
            return (null, Refused);
        }
        catch (OperationCanceledException)
        {
            server.Dispose();
            throw;
        }
    }

    /// <summary>Passes bytes on until one side closes. Tor knows no half closed connection: then both sides are closed.</summary>
    private async Task<StreamEnd> CarryAsync(NetworkStream app, PipeReader fromApp, Socket server, TorSite site, TorStream stream, CancellationToken cancel)
    {
        using var over = CancellationTokenSource.CreateLinkedTokenSource(cancel, stream.Cut);
        await using var toServer = new NetworkStream(server);
        var up = SendUpAsync(fromApp, site.HangsAfterConnect ? Stream.Null : toServer, site, over.Token);
        var down = SendDownAsync(toServer, app, site, over.Token);
        var first = await Task.WhenAny(up, down);
        await over.CancelAsync();
        await Task.WhenAll(up, down);
        return stream.CutReason ?? await first;
    }

    private static async Task ReadAppAsync(NetworkStream app, PipeWriter into, CancellationTokenSource appIsGone, CancellationToken cancel)
    {
        try
        {
            await app.CopyToAsync(into, cancel);
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // Gone is gone, with or without a proper end.
        }
        await into.CompleteAsync();
        await appIsGone.CancelAsync();
    }

    private async Task<StreamEnd> SendUpAsync(PipeReader from, Stream to, TorSite site, CancellationToken cancel)
    {
        try
        {
            while (true)
            {
                var read = await from.ReadAsync(cancel);
                var part = read.Buffer.Slice(0, Math.Min(read.Buffer.Length, PartSize(site)));
                int count = (int)part.Length;
                bool isLast = read.IsCompleted && count == read.Buffer.Length;
                // Before it goes on, so whoever has an answer already also finds it counted.
                tor.Network.Count(0, count);
                try
                {
                    foreach (var memory in part)
                        await to.WriteAsync(memory, cancel);
                }
                finally
                {
                    // Also if the circuit closes in the middle: the rest is read later, and the pipe allows that only after this.
                    from.AdvanceTo(part.End);
                }
                if (isLast)
                    return StreamEnd.Done;
                await SlowDownAsync(site, count, cancel);
            }
        }
        catch (OperationCanceledException)
        {
            return StreamEnd.Done;
        }
        catch (IOException)
        {
            return new("CONNRESET", Remote: true);
        }
    }

    private async Task<StreamEnd> SendDownAsync(NetworkStream from, NetworkStream to, TorSite site, CancellationToken cancel)
    {
        byte[] buffer = new byte[PartSize(site)];
        long left = site.ClosesAfterBytes ?? long.MaxValue;
        try
        {
            if (site.HangsAfterConnect)
                await Task.Delay(Timeout.Infinite, cancel);
            while (left > 0)
            {
                int count = await from.ReadAsync(buffer.AsMemory(0, (int)Math.Min(left, buffer.Length)), cancel);
                if (count == 0)
                    break;
                tor.Network.Count(count, 0);
                await to.WriteAsync(buffer.AsMemory(0, count), cancel);
                left -= count;
                await SlowDownAsync(site, count, cancel);
            }
            return new("DONE", Remote: true);
        }
        catch (OperationCanceledException)
        {
            return StreamEnd.Done;
        }
        catch (IOException)
        {
            return new("CONNRESET", Remote: true);
        }
    }

    /// <summary>A tenth of a second of a slow site at once.</summary>
    private static int PartSize(TorSite site) => site.BytesPerSecond is { } speed ? Math.Clamp(speed / 10, 1, 16384) : 16384;

    private Task SlowDownAsync(TorSite site, int count, CancellationToken cancel) =>
        site.BytesPerSecond is { } speed ? Task.Delay(TimeSpan.FromSeconds((double)count / speed), tor.Time, cancel) : Task.CompletedTask;

    private static string Bracketed(string address) => address.Contains(':', StringComparison.Ordinal) ? $"[{address}]" : address;

    /// <summary>Addresses of a home network. Tor refuses them, because no exit could ever reach them.</summary>
    private static bool IsLocalName(string name) =>
        name.Equals("localhost", StringComparison.OrdinalIgnoreCase)
        || name.Equals("local", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith(".local", StringComparison.OrdinalIgnoreCase);

    private static bool IsPrivate(IPAddress address)
    {
        byte[] b = (address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address).GetAddressBytes();
        return b.Length == 4
            ? b[0] is 0 or 10 or 127 || (b[0] == 100 && b[1] is >= 64 and < 128) || (b[0] == 169 && b[1] == 254) || (b[0] == 172 && b[1] is >= 16 and < 32) || (b[0] == 192 && b[1] == 168)
            : IPAddress.IsLoopback(address) || address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6UniqueLocal || address.Equals(IPAddress.IPv6Any);
    }
}
