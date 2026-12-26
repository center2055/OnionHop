using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using OnionHop.Core.Bridges;
using OnionHop.Core.Bridges.Supply;
using OnionHop.Core.Bridges.Testing;
using OnionHop.Core.Engines;
using OnionHop.Core.Net;
using OnionHop.Core.Runtime;
using OnionHop.Core.Storage;
using OnionHop.Tests.Bridges;
using OnionHop.Tests.Bridges.Testing;
using OnionHop.Tests.Engines;
using OnionHop.Tests.Fakes;
using OnionHop.Tests.FakeTorTests;
using OnionHop.Tests.Net;
using OnionHop.Tests.Planning;

namespace OnionHop.Tests.RealTor;

/// <summary>
/// The bridge test and the supply with the real bridge program, the public bridges and Tor's own service, on a machine of
/// GitHub: see ci/bridges.sh. A measurement more than a test, because public bridges come and go. It says only numbers, never
/// a line, an address or a name.
/// </summary>
public sealed class RealBridgesTests : IAsyncLifetime
{
    private RealBench _bench = null!;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private BridgeTester Tester => new(_bench.Parts, proxy: null);

    public async ValueTask InitializeAsync()
    {
        Assert.SkipUnless(RealBench.Package is not null, "Needs the real programs, see ci/bridges.sh.");
        _bench = await RealBench.PrepareAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_bench is not null) await _bench.DisposeAsync();
    }

    [Theory]
    [InlineData(Transport.Obfs4)]
    [InlineData(Transport.WebTunnel)]
    [InlineData(Transport.Plain)]
    [InlineData(Transport.Snowflake)]
    [InlineData(Transport.Meek)]
    public async Task How_many_of_the_public_bridges_answer(Transport kind)
    {
        var began = Stopwatch.GetTimestamp();
        var report = await Tester.TestAsync(BundledData.Lists.Concat(BundledData.BuiltIn).Where(bridge => bridge.Transport == kind), TestLimits.EveryOne, null, Cancel);
        Say($"{kind}, all of them", report, began);
        RealBench.Say($"  dead fronts: {report.DeadFronts.Count}");
        Assert.Equal(0, _bench.Running());
        Assert.True(report.Answered.Any(), "None has answered.");
    }

    /// <summary>As before a connect in a country where Tor is blocked: a few of all kinds in a few seconds.</summary>
    [Fact]
    public async Task The_test_before_a_connect_is_quick()
    {
        var input = PlanningSamples.Input("IR") with { Known = [.. BundledData.BuiltIn, .. BundledData.Lists], Advice = BundledData.Advice };
        var plan = input.Planned();
        var began = Stopwatch.GetTimestamp();
        var report = await Tester.TestAsync(plan, input, new Random(1), Cancel);
        Say("Before a connect", report, began);
        Assert.True(Stopwatch.GetElapsedTime(began) < TestLimits.BeforeConnect.Time + TimeSpan.FromSeconds(3));
        Assert.True(report.Asked <= BridgeLimits.PerProbe);
        Assert.True(report.Answered.Any(), "None has answered.");

        var next = (input with { Test = report.ForPlan() }).Planned();
        RealBench.Say($"  the plan has {next.Attempts.Length} tries, silent kinds: {string.Join(", ", report.ForPlan().Silent)}");
    }

    /// <summary>Our own look at a WebTunnel bridge has to say the same as the real bridge program.</summary>
    [Fact]
    public async Task The_bridge_program_agrees_about_WebTunnel()
    {
        var report = await Tester.TestAsync(BundledData.Lists.Where(bridge => bridge.Transport == Transport.WebTunnel), TestLimits.EveryOne, null, Cancel);
        var ports = new ConcurrentDictionary<string, int>();
        var ready = new TaskCompletionSource();
        var start = TransportPrograms.StartWithoutTor(_bench.Folders, Systems.Current, ["webtunnel"], null) with { Arguments = ["-enableLogging", "-logLevel", "DEBUG"], EndsWithInput = true };
        var process = EngineProcess.Start(start, null, line =>
        {
            if (line.Split(' ') is ["CMETHOD", var name, _, var place]) ports[name] = IPEndPoint.Parse(place).Port;
            if (line == "CMETHODS DONE") ready.TrySetResult();
        }, TimeProvider.System);
        await ready.Task.WaitAsync(FakeTorLab.Patience, Cancel);
        await using var program = new BridgeProgram(ports, process);
        foreach (var answer in new[] { TestAnswer.Works, TestAnswer.Silent })
        {
            var some = report.Bridges.Where(tested => tested.Answer == answer).Select(tested => tested.Bridge).ToList();
            var refused = new List<BridgeLine>();
            var times = new List<int>();
            foreach (var bridge in some)
            {
                var began = Stopwatch.GetTimestamp();
                if (await ShakesHandsAsync(program, bridge, TimeSpan.FromSeconds(10))) continue;
                refused.Add(bridge);
                times.Add((int)Stopwatch.GetElapsedTime(began).TotalMilliseconds);
            }

            RealBench.Say($"WebTunnel that {answer} in our test: the bridge program reaches {some.Count - refused.Count} of {some.Count}");
            if (answer != TestAnswer.Works) continue;
            RealBench.Say($"  the refusals took {string.Join(", ", times)} ms");
            RealBench.Say($"  with an address of the newer kind: refused {await NewerAsync(refused)} of {refused.Count}, reached {await NewerAsync(some.Except(refused))} of {some.Count - refused.Count}");
            var again = 0;
            foreach (var bridge in refused) again += await ShakesHandsAsync(program, bridge, TimeSpan.FromSeconds(10)) ? 1 : 0;
            var ours = await Tester.TestAsync(refused, TestLimits.EveryOne, null, Cancel);
            RealBench.Say($"  of the refused ones a second time: program {again}, our test {ours.Answered.Count()}");
            RealBench.Say($"  ports {string.Join(", ", refused.CountBy(bridge => bridge.Args.Value("url")!.Count(c => c == ':')))}, versions {string.Join(", ", refused.CountBy(bridge => bridge.Args.Value("ver") ?? ""))}");
        }

        foreach (var file in Directory.EnumerateFiles(Path.Combine(_bench.Folders.Data, "pt_state"), "*.log"))
        {
            await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            var lines = (await reader.ReadToEndAsync(Cancel)).Split('\n').Select(OnlyWords).Where(line => line.Length > 0).CountBy(line => line).OrderByDescending(line => line.Value).Take(25);
            foreach (var line in lines) RealBench.Say($"  log {line.Value} x {line.Key}");
        }

        static async Task<int> NewerAsync(IEnumerable<BridgeLine> bridges)
        {
            var count = 0;
            foreach (var bridge in bridges) if ((await Dns.GetHostAddressesAsync(new Uri(bridge.Args.Value("url")!).IdnHost, Cancel)).Any(address => address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)) count++;
            return count;
        }

        // A name of a website always has a dot in it, and an address a dot or a colon, so neither is left.
        static string OnlyWords(string line) => string.Join(' ', line.Split(' ').Where(word => System.Text.RegularExpressions.Regex.IsMatch(word, "^[a-zA-Z]+:?$")));
    }

    /// <summary>
    /// The handshake with a real obfs4 server, and with ports that only accept, answer with rubbish, or are closed (#74).
    /// Everything on this machine.
    /// </summary>
    [Fact]
    public async Task Only_a_real_obfs4_server_works_74()
    {
        await using var relay = new LocalService(LocalService.SilentAsync);
        await using var server = await RealObfs4Server.StartAsync(_bench.Folders, relay.EndPoint, Cancel);
        await using var silent = Servers.Silent();
        await using var rubbish = Servers.Rubbish();
        await using var closed = await LocalService.StoppedAsync();
        await using var program = await BridgeProgram.StartAsync(_bench.Parts, null, Cancel);

        Assert.True(await ShakesHandsAsync(program, At(server.EndPoint, server.Cert), TimeSpan.FromSeconds(10)));

        // The right server, but not the key in the line.
        Assert.False(await ShakesHandsAsync(program, At(server.EndPoint, Sample.Cert), TimeSpan.FromSeconds(5)));
        foreach (var wrong in new[] { silent, rubbish, closed }) Assert.False(await ShakesHandsAsync(program, At(wrong.EndPoint, server.Cert), TimeSpan.FromSeconds(5)));

        static BridgeLine At(IPEndPoint place, string cert) => Sample.Line($"obfs4 {place} {Sample.Fingerprint} cert={cert} iat-mode=0");
    }

    /// <summary>From here nothing blocks the service, but the way is the one for networks that do.</summary>
    [Theory]
    [InlineData("IR")]
    [InlineData("DE")]
    [InlineData(null)]
    public async Task Tor_gives_bridges_through_the_front(string? country)
    {
        await using var data = await OpenAsync();
        using var supply = new BridgeSupply(data, _bench.Parts, new Random(1));
        var began = Stopwatch.GetTimestamp();
        var answer = await supply.AskTorAsync(null, null, country, Cancel);
        RealBench.Say($"Tor's service for {country ?? "nowhere"} after {Stopwatch.GetElapsedTime(began).TotalSeconds:0.0} s: {(answer is TorsAnswer.Bridges some ? $"{Kinds(some.Lines)}, clock wrong: {some.IsClockWrong}" : answer)}");
        Assert.False(Assert.IsType<TorsAnswer.Bridges>(answer).IsClockWrong);
        Assert.Equal(0, _bench.Running());
    }

    [Fact]
    public async Task The_lists_come_on_a_click_without_Tor()
    {
        await using var data = await OpenAsync();
        using var supply = new BridgeSupply(data, _bench.Parts, new Random(1));
        Assert.Equal(LoadResult.Loaded, await supply.LoadNewListsAsync(WebWay.WithoutTor(null), "IR", Cancel));
        RealBench.Say($"Loaded without Tor: {Loaded(data)}");
        Assert.Null(supply.RenewedAt);
    }

    [Fact]
    public async Task Everything_is_renewed_through_Tor_and_a_request_really_comes_out_there()
    {
        var session = await _bench.ConnectAsync(_bench.Classic, Starts.Direct(_bench.Port), TimeSpan.FromMinutes(2));
        await using var data = await OpenAsync();
        using var supply = new BridgeSupply(data, _bench.Parts, new Random(1));
        var tor = new WebWay.ThroughTor(_bench.Port, "onionhop-lists", "1");
        var began = Stopwatch.GetTimestamp();
        var result = await supply.LoadNewListsAsync(tor, "IR", Cancel);
        RealBench.Say($"Through Tor: {result} after {Stopwatch.GetElapsedTime(began).TotalSeconds:0} s: {Loaded(data)}, countries {supply.Known.Advice.Codes.Length}, for IR {Kinds(supply.Known.FromTor("IR"))}, all done: {supply.RenewedAt is not null}");
        Assert.Equal(LoadResult.Loaded, result);
        Assert.NotNull(supply.RenewedAt);

        var client = new RouteClient(TimeProvider.System);
        var question = new WebQuestion(new Uri("https://check.torproject.org/api/ip"));
        Assert.Contains("\"IsTor\":true", (await client.AskAsync(tor, question, Cancel)).Text, StringComparison.Ordinal);
        Assert.Contains("\"IsTor\":false", (await client.AskAsync(new WebWay.Direct(), question, Cancel)).Text, StringComparison.Ordinal);
        await _bench.StopAsync(session);
    }

    private static async Task<bool> ShakesHandsAsync(BridgeProgram program, BridgeLine bridge, TimeSpan limit)
    {
        using var over = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        over.CancelAfter(limit);
        try
        {
            await using var connection = await program.ConnectAsync(bridge, over.Token);
            return true;
        }
        catch (Exception error) when (error is IOException or OperationCanceledException && !Cancel.IsCancellationRequested)
        {
            return false;
        }
    }

    private static void Say(string what, BridgeTestReport report, long began)
    {
        var times = report.Bridges.Where(tested => tested.Milliseconds is not null).Select(tested => tested.Milliseconds!.Value).Order().ToList();
        var kinds = report.Bridges.GroupBy(tested => tested.Bridge.Transport)
            .Select(kind => $"{kind.Key} {kind.Count(tested => tested.Answer == TestAnswer.Works)} of {kind.Count(tested => tested.Answer != TestAnswer.NotAsked)} ({kind.Count(tested => tested.Answer == TestAnswer.NotAsked)} not asked)");
        RealBench.Say($"{what}: {string.Join(", ", kinds)} after {Stopwatch.GetElapsedTime(began).TotalSeconds:0.0} s");
        if (times.Count > 0) RealBench.Say($"  fastest {times[0]} ms, middle {times[times.Count / 2]} ms, slowest {times[^1]} ms, problem: {report.Problem?.ToString() ?? "none"}");
    }

    private static string Kinds(IEnumerable<BridgeLine> bridges) => string.Join(", ", bridges.CountBy(bridge => bridge.Transport).Select(kind => $"{kind.Key} {kind.Value}")) is { Length: > 0 } text ? text : "none";

    private static string Loaded(UserData data) => string.Join(", ", PublicLists.Kinds.Select(kind => $"{kind} {data.PublicBridges.Current.ListOf(kind)?.Lines.Length ?? 0}"));

    private Task<UserData> OpenAsync() => UserData.OpenAsync(Path.Combine(_bench.Folders.Data, "settings"), Systems.Current, new FakeSecretProtection(), TimeProvider.System, RealBench.Say);
}
