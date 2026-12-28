using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.Json;
using OnionHop.Core.Bridges;
using OnionHop.Core.Computer;
using OnionHop.Core.Engines;
using OnionHop.Core.Runtime;
using OnionHop.Platform;
using OnionHop.Tests.Engines;
using OnionHop.Tests.Fakes;
using OnionHop.Tests.FakeTorTests;
using OnionHop.Tests.Guards;

namespace OnionHop.Tests.RealTor;

/// <summary>
/// The real programs, put by <see cref="RuntimeFiles"/> into a folder with a blank and letters outside of ASCII (#51), and
/// a browser that looks out through them. Prints no address: these results are public.
/// </summary>
internal sealed class RealBench : IAsyncDisposable
{
    private static readonly TimeSpan TimeForPage = TimeSpan.FromSeconds(100);
    private static readonly TimeSpan TimeForOneTry = TimeSpan.FromSeconds(25);

    private readonly string _folder;
    private readonly EnginePlace _place;
    private readonly ConcurrentQueue<string> _log = new();
    private readonly List<ITorSession> _sessions = [];
    private int _logins;

    private RealBench(string folder, EnginePlace place)
    {
        (_folder, _place) = (folder, place);
        Parts = new EngineParts(place.Folders, ChildPrograms.TieToUs, TimeProvider.System, _log.Enqueue);
        Computer = QuietComputer.Of(Package!, place.Folders.Root, _log.Enqueue) with { TieToUs = ChildPrograms.TieToUs };
        (Classic, ArtiHop) = (new ClassicTorEngine(Parts, _ => true), new ArtiHopEngine(Parts, _ => true));
    }

    /// <summary>The folder that OnionHop.Fetch has filled. Null: these tests do not run.</summary>
    public static string? Package => Environment.GetEnvironmentVariable("ONIONHOP_REAL_TOR");

    public EngineParts Parts { get; }

    public ComputerParts Computer { get; }

    public ClassicTorEngine Classic { get; }

    public ArtiHopEngine ArtiHop { get; }

    public EngineFolders Folders => _place.Folders;

    public int Port { get; } = FakeTorLab.FreePort();

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public static async Task<RealBench> PrepareAsync()
    {
        var folder = EngineBench.NewFolder();
        var root = Path.Combine(folder, "J\u00e4ne \u6d0b\u8471 Doe");
        return new RealBench(folder, await new RuntimeFiles(Package!, root, TimeProvider.System, _ => { }).PrepareAsync(Cancel));
    }

    public static void Say(string text) => TestContext.Current.TestOutputHelper?.WriteLine(text);

    /// <summary>The lines of this kind that come with OnionHop.</summary>
    public static ImmutableArray<BridgeLine> Bundled(Transport kind)
    {
        var files = Directory.GetFiles(Path.Combine(SourceTree.Desktop, "data", "bridges")).Order(StringComparer.Ordinal);
        return [.. files.SelectMany(File.ReadLines).Select(line => line.Split(' ')).Where(words => words[0] == kind.TorName()).Select(Read)];

        BridgeLine Read(string[] words)
        {
            var place = words[1].LastIndexOf(':');
            var print = words.Length > 2 && !words[2].Contains('=', StringComparison.Ordinal) ? words[2] : null;
            var args = words.Skip(print is null ? 2 : 3).Select(word => word.Split('=', 2)).Select(pair => KeyValuePair.Create(pair[0], pair[1]));
            return new BridgeLine(kind, words[1][..place].Trim('[', ']'), int.Parse(words[1].AsSpan(place + 1), CultureInfo.InvariantCulture), print, [.. args]);
        }
    }

    public async Task<ITorSession> StartAsync(ITorEngine engine, EngineStart start)
    {
        var session = await engine.StartAsync(start, Cancel);
        _sessions.Add(session);
        return session;
    }

    /// <summary>Until apps can connect. Says how long it took.</summary>
    public async Task<ITorSession> ConnectAsync(ITorEngine engine, EngineStart start, TimeSpan limit)
    {
        var began = Stopwatch.GetTimestamp();
        var session = await StartAsync(engine, start);
        var reached = new BootstrapProgress(0);
        using var over = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        over.CancelAfter(limit);
        try
        {
            await foreach (var progress in session.Progress.WithCancellation(over.Token))
            {
                reached = progress;
                if (progress.Percent < 100) continue;
                Say($"100 percent after {Stopwatch.GetElapsedTime(began).TotalSeconds:0} s");
                return session;
            }
        }
        catch (OperationCanceledException) when (!Cancel.IsCancellationRequested)
        {
            // It is said below.
        }

        await session.DisposeAsync();
        SayLog();
        throw new TimeoutException($"Only {reached.Percent} percent: {reached.Problem}. {await session.Exited}");
    }

    /// <summary>
    /// One page through the SOCKS port. It answers whether the request came out of the Tor network, and from which address.
    /// Gives the country of that address.
    /// </summary>
    /// <param name="withOwnRelays">False: with the relays that a browser gets now.</param>
    public async Task<string> OpenPageAsync(bool withOwnRelays = false)
    {
        var began = Stopwatch.GetTimestamp();
        while (true)
        {
            using var handler = new SocketsHttpHandler
            {
                Proxy = new WebProxy($"socks5://127.0.0.1:{Port}") { Credentials = withOwnRelays ? new NetworkCredential("app", $"{++_logins}") : null },
            };
            using var client = new HttpClient(handler) { Timeout = TimeForOneTry };
            try
            {
                using var answer = JsonDocument.Parse(await client.GetStringAsync(new Uri("https://check.torproject.org/api/ip"), Cancel));
                Assert.True(answer.RootElement.GetProperty("IsTor").GetBoolean());
                return CountryOf(IPAddress.Parse(answer.RootElement.GetProperty("IP").GetString()!));
            }
            catch (Exception error) when (error is HttpRequestException or TaskCanceledException && !Cancel.IsCancellationRequested && Stopwatch.GetElapsedTime(began) < TimeForPage)
            {
                // One exit in many does not work. A user would take a new route too.
                await _sessions[^1].TakeNewRouteAsync(Cancel);
                await Task.Delay(500, Cancel);
            }
        }
    }

    /// <summary>An open connection of one program, by its password at the SOCKS port.</summary>
    public async Task<RawSocks> OpenAsync(string token, string user = "app")
    {
        for (var tries = 0; tries < 10; tries++)
        {
            var app = await RawSocks.ConnectAsync(new IPEndPoint(IPAddress.Loopback, Port));
            try
            {
                if ((await app.ConnectToAsync("check.torproject.org", 443, user, token))[1] == 0) return app;
            }
            catch (TimeoutException)
            {
                // Finding relays took longer than this app waits.
            }

            app.Dispose();
        }

        throw new TimeoutException("No exit opened the connection.");
    }

    /// <summary>The last lines as OnionHop itself writes them, so without bridges and addresses.</summary>
    private void SayLog()
    {
        // Tor says some things once for every bridge.
        foreach (var line in _log.DistinctBy(line => line[Math.Max(line.IndexOf('['), 0)..]).TakeLast(40)) Say(line);
    }

    /// <summary>In capital letters, "??" if the list does not know it.</summary>
    private string CountryOf(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (address.GetAddressBytes() is not { Length: 4 } bytes) return "??";
        var number = BinaryPrimitives.ReadUInt32BigEndian(bytes);
        foreach (var line in File.ReadLines(Path.Combine(Folders.Tor, "geoip")))
        {
            if (line.Split(',') is [var from, var to, var country] && uint.TryParse(from, out var first) && uint.TryParse(to, out var last) && number >= first && number <= last) return country;
        }

        return "??";
    }

    /// <summary>Ends it as the program does. Less than ten seconds, and nothing is left.</summary>
    public async Task StopAsync(ITorSession session)
    {
        var began = Stopwatch.GetTimestamp();
        await session.DisposeAsync();
        var took = Stopwatch.GetElapsedTime(began);
        Say($"stopped after {took.TotalSeconds:0.0} s");
        Assert.True(took < TimeSpan.FromSeconds(10), $"The stop took {took}.");
        Assert.Equal("OnionHop has ended it", (await session.Exited).Detail);
        Assert.Equal(0, Running());
    }

    public int Running() => EngineBench.Running(_folder);

    public async ValueTask DisposeAsync()
    {
        foreach (var session in _sessions) await session.DisposeAsync();
        if (TestContext.Current.TestState?.Result == TestResult.Failed) SayLog();
        _place.Dispose();
        await EngineBench.DeleteAsync(_folder);
    }
}
