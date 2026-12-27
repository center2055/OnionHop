using System.Collections.Concurrent;
using System.ComponentModel;
using System.Net;
using System.Net.Sockets;
using System.Text;
using OnionHop.Core.Connecting;
using OnionHop.Core.Engines;
using OnionHop.Core.Net;
using OnionHop.Core.Runtime;
using OnionHop.Core.TorControl;

namespace OnionHop.Core.Bridges.Testing;

/// <summary>
/// The bridge program without Tor. It makes the handshake with an obfs4 bridge for a test, and takes a request to the
/// bridge service of Tor out of a network that blocks it. It listens on this computer only.
/// </summary>
/// <param name="ports">Its SOCKS ports by Tor's names of the kinds.</param>
/// <param name="process">Null in a test that stands in for the program.</param>
internal sealed class BridgeProgram(IReadOnlyDictionary<string, int> ports, EngineProcess? process) : IAsyncDisposable
{
    private static readonly TimeSpan TimeToStart = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan TimeToEnd = TimeSpan.FromSeconds(1);

    /// <summary>meek has its own target in its settings and does not look at this one.</summary>
    private static readonly Destination Nowhere = new("192.0.2.1", 80);

    /// <summary>
    /// Snowflake is never one of them: its handshake proves nothing, and behind a proxy it would end the program with all
    /// other kinds.
    /// </summary>
    private static readonly IReadOnlyList<Transport> Kinds = [Transport.Obfs4, Transport.WebTunnel, Transport.Meek];

    private IDisposable? _held;

    /// <param name="parts">
    /// The folders come from the EnginePlace that also starts Tor, so the program has the same path at every start (#74), and
    /// TieToUs from ChildPrograms, so it ends together with OnionHop.
    /// </param>
    /// <param name="proxy">The proxy of the user, because without it nothing gets out there.</param>
    /// <param name="cancel">Ends the program too.</param>
    /// <exception cref="ReasonException">It does not start.</exception>
    public static async Task<BridgeProgram> StartAsync(EngineParts parts, UpstreamProxy? proxy, CancellationToken cancel)
    {
        proxy = await WithAddressAsync(proxy, cancel).ConfigureAwait(false);
        var filter = new LineFilter(parts.Folders, proxy, []);
        var ports = new ConcurrentDictionary<string, int>();
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string? problem = null;
        var process = Start();
        try
        {
            await Task.WhenAny(ready.Task, process.Exited).WaitAsync(TimeToStart, parts.Time, cancel).ConfigureAwait(false);
            if (ready.Task.IsCompleted && !ports.IsEmpty) return new BridgeProgram(ports, process);
            throw NotStarted(problem ?? (process.Exited.IsCompleted ? $"It ended with {await process.Exited.ConfigureAwait(false)}" : "It has no port"));
        }
        catch (Exception error)
        {
            await process.DisposeAsync().ConfigureAwait(false);
            if (error is TimeoutException) throw NotStarted("It is not ready in time");
            throw;
        }

        EngineProcess Start()
        {
            var start = TransportPrograms.StartWithoutTor(parts.Folders, Systems.Current, Kinds.Select(kind => kind.TorName()!), proxy);
            try
            {
                return EngineProcess.Start(start with { EndsWithInput = true }, parts.TieToUs, Read, parts.Time);
            }
            catch (Win32Exception error)
            {
                throw NotStarted(EngineProcess.WhyNotStarted(error));
            }
        }

        // Such as "CMETHOD obfs4 socks5 127.0.0.1:1234", and "CMETHODS DONE" behind the last one.
        void Read(string line)
        {
            var words = line.Split(' ');
            if (words is ["CMETHOD", var name, "socks5", var address] && IPEndPoint.TryParse(address, out var port) && IPAddress.IsLoopback(port.Address)) ports[name] = port.Port;
            else if (words is ["CMETHODS", "DONE"]) ready.TrySetResult();
            else if (words[0].EndsWith("-ERROR", StringComparison.Ordinal)) parts.Log($"Bridge program: {problem = filter.Clean(line)}");
        }

        static ReasonException NotStarted(string why) => new(new Reason(ReasonCode.TransportDidNotStart, why));
    }

    /// <summary>Lets go of this when the program is gone.</summary>
    public BridgeProgram Holding(IDisposable place)
    {
        _held = place;
        return this;
    }

    /// <summary>Goes to a bridge. For obfs4 and WebTunnel this only comes back after a good handshake.</summary>
    /// <exception cref="IOException">There was none.</exception>
    /// <exception cref="ReasonException">The program is gone, which says nothing about the bridge.</exception>
    public Task<Stream> ConnectAsync(BridgeLine bridge, CancellationToken cancel) =>
        ConnectAsync(bridge.Transport, new Destination(bridge.Host, bridge.Port), bridge.Args, cancel);

    /// <summary>Behind large websites to one service, whatever is asked for. The provider sees only the website.</summary>
    /// <param name="targets">As in a meek line: url|front+front.</param>
    public WebWay WayBehind(string targets) => new WebWay.BehindFront(cancel => ConnectAsync(Transport.Meek, Nowhere, [new("targets", targets)], cancel));

    /// <summary>Asks the program to end and does not wait long for it.</summary>
    public async ValueTask DisposeAsync()
    {
        if (process is null) return;
        process.CloseInput();
        await process.WaitAsync(TimeToEnd).ConfigureAwait(false);
        await process.DisposeAsync().ConfigureAwait(false);
        _held?.Dispose();
    }

    /// <summary>
    /// The settings of a bridge as Tor hands them over: joined, and cut into a user name and a password. The second one must
    /// not be empty, so a single zero says that there is nothing more.
    /// </summary>
    internal static SocksLogin LoginOf(IEnumerable<KeyValuePair<string, string>> settings)
    {
        const int half = BridgeArguments.MostBytes / 2;
        var text = Encoding.UTF8.GetBytes(string.Join(';', settings.Select(setting => $"{setting.Key}={BridgeArguments.Escape(setting.Value)}")));
        return new SocksLogin(text.AsMemory(0, Math.Min(half, text.Length)), text.Length > half ? text.AsMemory(half) : new byte[1]);
    }

    private async Task<Stream> ConnectAsync(Transport kind, Destination target, IEnumerable<KeyValuePair<string, string>> settings, CancellationToken cancel)
    {
        if (!ports.TryGetValue(kind.TorName()!, out var port)) throw new IOException($"The bridge program has no {kind}");
        try
        {
            try
            {
                return await ToProgramAsync(server => Socks5.ConnectAsync(server, target, LoginOf(settings), cancel)).ConfigureAwait(false);
            }
            catch (IOException error) when (error is not SocksException)
            {
                // It hung up without a word. If it still listens, that was about this bridge.
                await (await ToProgramAsync(_ => Task.CompletedTask).ConfigureAwait(false)).DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }
        catch (SocketException)
        {
            throw new ReasonException(new Reason(ReasonCode.TransportDidNotStart, "It has ended in the middle"));
        }

        Task<Stream> ToProgramAsync(Func<Stream, Task> ask) => WebWay.WithAsync(IPAddress.Loopback.ToString(), port, ask, cancel);
    }

    /// <summary>Tor looks up the name of the proxy itself. The bridge program takes only an address there.</summary>
    private static async Task<UpstreamProxy?> WithAddressAsync(UpstreamProxy? proxy, CancellationToken cancel)
    {
        if (proxy is null) return null;
        try
        {
            return proxy with { Host = (await NameLookup.FindAsync(Dns.GetHostAddressesAsync, proxy.Host, cancel).ConfigureAwait(false))[0].ToString() };
        }
        catch (SocketException)
        {
            throw new ReasonException(new Reason(ReasonCode.UpstreamProxyFailed, "Its name is not found"));
        }
    }
}
