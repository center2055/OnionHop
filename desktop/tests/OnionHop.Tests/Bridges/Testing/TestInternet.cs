using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using OnionHop.Core.Bridges;
using OnionHop.Core.Bridges.Testing;
using OnionHop.Core.Connecting;
using OnionHop.Tests.FakeTorTests;
using OnionHop.Tests.Net;

namespace OnionHop.Tests.Bridges.Testing;

/// <summary>
/// An internet of servers on this computer. Addresses for documentation stand for public ones here, so every other rule about
/// addresses is the real one.
/// </summary>
internal sealed class TestInternet : IAsyncDisposable
{
    private static readonly IPNetwork[] Documentation = [.. new[] { "192.0.2.0/24", "198.51.100.0/24", "203.0.113.0/24", "2001:db8::/32" }.Select(network => IPNetwork.Parse(network))];

    private readonly Dictionary<string, IPAddress[]> _names = [];
    private readonly Dictionary<IPAddress, LocalService> _servers = [];
    private readonly List<IAsyncDisposable> _toClose = [];

    /// <summary>Whether somebody was asked who never says anything.</summary>
    private volatile bool _waitsInVain;

    public FastClock Time { get; } = new();

    /// <summary>All addresses to which there was a connection or a try, also by the bridge program.</summary>
    public ConcurrentQueue<IPEndPoint> Contacted { get; } = new();

    public ConcurrentQueue<string> LookedUp { get; } = new();

    /// <summary>Names for which the system never comes back, whatever is asked of it.</summary>
    public HashSet<string> NeverFound { get; } = [];

    public ConcurrentQueue<string> Log { get; } = new();

    /// <summary>Bridges that make the handshake with the bridge program. All others refuse it.</summary>
    public HashSet<string> GoodForProgram { get; } = [];

    /// <summary>Bridges from which the bridge program hears nothing.</summary>
    public HashSet<string> SilentForProgram { get; } = [];

    /// <summary>Whether a STUN server answers.</summary>
    public bool LetsUdpOut { get; set; } = true;

    /// <summary>Each time that this was asked, the servers.</summary>
    public ConcurrentQueue<IReadOnlyList<string>> StunQuestions { get; } = new();

    /// <summary>A bridge that the bridge program does not reach the first time.</summary>
    public string? RefusedOnceByProgram { get; set; }

    /// <summary>When the bridge program is asked for this bridge, it is ended by somebody, and is gone from then on.</summary>
    public string? ProgramEndsAt { get; set; }

    public ConcurrentQueue<SocksQuestion> ProgramQuestions { get; } = new();

    public int ProgramStarts { get; private set; }

    /// <summary>Null: it starts.</summary>
    public Reason? WhyNoProgram { get; set; }

    public static bool IsPublic(IPAddress address) => PublicInternet.Holds(address) || Documentation.Any(network => network.Contains(address));

    public TestInternet Name(string name, params string[] addresses)
    {
        _names[name] = [.. addresses.Select(IPAddress.Parse)];
        return this;
    }

    /// <summary>Everybody who goes to the address lands at the server, whatever the port.</summary>
    public TestInternet Server(string address, LocalService server)
    {
        _servers[IPAddress.Parse(address)] = server;
        _toClose.Add(server);
        return this;
    }

    /// <summary>A website with a certificate of its own.</summary>
    public TestInternet Site(string name, string address, LocalService server) => Name(name, address).Server(address, server);

    public TestDoor Door(UpstreamProxy? proxy = null) => new(proxy, LookUpAsync, ConnectAsync, IsPublic);

    /// <param name="proxy">The proxy of the user.</param>
    /// <param name="anybodyAnswers">Null: the test does not ask.</param>
    public BridgeTester Tester(UpstreamProxy? proxy = null, Func<CancellationToken, Task<bool>>? anybodyAnswers = null)
    {
        var door = Door(proxy);
        return new BridgeTester(new TestParts(door, new ServerCheck(door, TlsSite.Trusted), StartProgramAsync, UdpGetsOutAsync, Time), Log.Enqueue, anybodyAnswers);
    }

    /// <summary>
    /// The clock only runs once somebody was asked who says nothing, and while nothing else moves. If it ran by itself, a
    /// computer that is busy with something else would be too slow for the limits, and good bridges would look silent.
    /// </summary>
    public async Task<BridgeTestReport> TestAsync(IEnumerable<BridgeLine> bridges, TestLimits? limits = null, Action<TestedBridge>? tell = null)
    {
        await using var probe = Servers.Website("probe.example", Servers.Switching);
        var told = 0;
        var test = Tester().TestAsync(bridges, limits ?? TestLimits.EveryOne, Tell, TestContext.Current.CancellationToken);
        var began = Stopwatch.GetTimestamp();
        while (!test.IsCompleted && Stopwatch.GetElapsedTime(began) < Patience.Limit)
        {
            if (!_waitsInVain) await Task.WhenAny(test, Task.Delay(5));
            else if (await IsQuietAsync()) Time.Advance(TimeSpan.FromSeconds(1));
        }

        return await test.InTimeAsync();

        void Tell(TestedBridge tested)
        {
            Interlocked.Increment(ref told);
            tell?.Invoke(tested);
        }

        // Whoever gets an answer at all has it by the time that the probe has had several, one after the other.
        async Task<bool> IsQuietAsync()
        {
            var before = Steps();
            for (var i = 0; i < 4 && !test.IsCompleted; i++) await VisitAsync(probe.EndPoint);
            return !test.IsCompleted && Steps() == before;
        }

        int Steps() => Volatile.Read(ref told) + Contacted.Count + LookedUp.Count + ProgramQuestions.Count + StunQuestions.Count;
    }

    private static async Task VisitAsync(IPEndPoint place)
    {
        await using var visit = new SslStream(await FakeSocks.ConnectAsync(place, TestContext.Current.CancellationToken), false, (_, shown, _, _) => shown?.Subject == "CN=probe.example");
        await visit.AuthenticateAsClientAsync("probe.example");
        await visit.WriteAsync("GET / HTTP/1.1\r\n\r\n"u8.ToArray());
        await visit.ReadAtLeastAsync(new byte[16], 16);
    }

    public async Task<TestAnswer> TestOneAsync(BridgeLine bridge) => Assert.Single((await TestAsync([bridge])).Bridges).Answer;

    public async ValueTask DisposeAsync()
    {
        foreach (var each in _toClose) await each.DisposeAsync();
    }

    private Task<IPAddress[]> LookUpAsync(string name, CancellationToken cancel)
    {
        LookedUp.Enqueue(name);
        if (NeverFound.Contains(name))
        {
            _waitsInVain = true;
            return new TaskCompletionSource<IPAddress[]>().Task;
        }

        return _names.TryGetValue(name, out var addresses) ? Task.FromResult(addresses) : Task.FromException<IPAddress[]>(new SocketException((int)SocketError.HostNotFound));
    }

    private async Task<Stream> ConnectAsync(IPEndPoint place, CancellationToken cancel)
    {
        Contacted.Enqueue(place);
        if (!_servers.TryGetValue(place.Address, out var server)) throw new SocketException((int)SocketError.ConnectionRefused);
        _waitsInVain |= server.IsSilent;
        return await FakeSocks.ConnectAsync(server.EndPoint, cancel);
    }

    private Task<bool> UdpGetsOutAsync(IReadOnlyList<string> servers, CancellationToken cancel)
    {
        StunQuestions.Enqueue(servers);
        return Task.FromResult(LetsUdpOut);
    }

    /// <summary>It stands in for lyrebird, which says yes only after the handshake with the bridge.</summary>
    private Task<BridgeProgram> StartProgramAsync(CancellationToken cancel)
    {
        ProgramStarts++;
        if (WhyNoProgram is not null) throw new ReasonException(WhyNoProgram);
        FakeSocks program = null!;
        program = new FakeSocks(async (question, over) =>
        {
            ProgramQuestions.Enqueue(question);
            Contacted.Enqueue(new IPEndPoint(IPAddress.Parse(question.Host), question.Port));
            if (question.Host == ProgramEndsAt)
            {
                // This visit is one of those that end now, so it cannot wait for that.
                _ = program.DisposeAsync().AsTask();
                await Task.Delay(Timeout.Infinite, over);
            }

            if (SilentForProgram.Contains(question.Host))
            {
                _waitsInVain = true;
                await Task.Delay(Timeout.Infinite, over);
            }

            var isUnlucky = question.Host == RefusedOnceByProgram && ProgramQuestions.First(asked => asked.Host == question.Host) == question;
            return !isUnlucky && GoodForProgram.Contains(question.Host) ? new MemoryStream() : null;
        });
        _toClose.Add(program);
        return Task.FromResult(new BridgeProgram(new Dictionary<string, int> { ["obfs4"] = program.Port, ["webtunnel"] = program.Port }, process: null));
    }
}

/// <summary>The servers behind the bridges, right and wrong ones.</summary>
internal static class Servers
{
    public const string Switching = "HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n\r\n";

    public static LocalService Silent() => new(LocalService.SilentAsync);

    /// <summary>Speaks at once and nothing that belongs here.</summary>
    public static LocalService Rubbish() => new(async (visitor, over) =>
    {
        await visitor.WriteAsync("SSH-2.0-Nothing\r\n\r\n"u8.ToArray(), over);
        await visitor.ReadExactlyAsync(new byte[4096], over);
    });

    /// <summary>A website that answers every request in the same way.</summary>
    public static LocalService Website(string name, string answer, List<string>? heads = null, List<string>? shownNames = null, int startsInDays = -1, int endsInDays = 30) =>
        TlsSite.Start(TlsSite.For(name, startsInDays, endsInDays), async visit =>
        {
            var head = await visit.ReadHeadAsync();
            if (heads is not null) lock (heads) heads.Add(head);
            if (shownNames is not null) lock (shownNames) shownNames.Add(visit.ShownName);
            await visit.SendAsync(answer);
        });

    /// <summary>A relay signs its certificate itself and first says which versions of the protocol it speaks.</summary>
    public static LocalService Relay(byte[]? answer = null, List<byte>? asked = null) => TlsSite.Start(TlsSite.Stranger, async visit =>
    {
        var versions = new byte[11];
        await visit.Stream.ReadExactlyAsync(versions);
        if (asked is not null) lock (asked) asked.AddRange(versions);
        await visit.Stream.WriteAsync(answer ?? [0, 0, 7, 0, 4, 0, 4, 0, 5]);
        await visit.Stream.ReadExactlyAsync(new byte[1]);
    });
}
