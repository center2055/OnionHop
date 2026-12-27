using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using OnionHop.Core.Bridges;
using OnionHop.Core.Bridges.Supply;
using OnionHop.Core.Bridges.Testing;
using OnionHop.Core.Connecting;
using OnionHop.Core.Net;
using OnionHop.Core.Runtime;
using OnionHop.Core.Storage;
using OnionHop.Tests.Bridges;
using OnionHop.Tests.Bridges.Testing;
using OnionHop.Tests.Engines;
using OnionHop.Tests.Fakes;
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

    /// <summary>No list has such lines, OnionHop makes them itself if the user wants that.</summary>
    [Fact]
    public async Task The_AMP_cache_gives_out_the_page_of_the_broker()
    {
        var began = Stopwatch.GetTimestamp();
        var report = await Tester.TestAsync(BundledData.BuiltIn.Where(bridge => bridge.Transport == Transport.Snowflake).Select(bridge => bridge.ViaAmpCache()), TestLimits.EveryOne, null, Cancel);
        Say("Through the AMP cache", report, began);
        Assert.True(report.Answered.Any(), "None has answered.");
    }

    /// <summary>The bridge program refuses the name of a proxy. This one here passes everything on.</summary>
    [Fact]
    public async Task Behind_a_proxy_with_a_name_the_bridges_answer_too_88()
    {
        await using var proxy = new FakeSocks(async (question, over) => await new WebWay.Direct().OpenAsync(new Destination(question.Host, question.Port), over), method: 0);
        var tester = new BridgeTester(_bench.Parts, new UpstreamProxy(UpstreamProxyKind.Socks5, "localhost", proxy.Port, null, null));
        var began = Stopwatch.GetTimestamp();
        var report = await tester.TestAsync(Transports(12, Transport.Obfs4, Transport.WebTunnel), TestLimits.EveryOne, null, Cancel);
        Say("Behind a proxy", report, began);
        Assert.Null(report.Problem);
        Assert.Contains(report.Answered, bridge => bridge.Transport == Transport.Obfs4);
        Assert.Contains(report.Answered, bridge => bridge.Transport == Transport.WebTunnel);

        static IEnumerable<BridgeLine> Transports(int count, params Transport[] kinds) => kinds.SelectMany(kind => BundledData.Lists.Where(bridge => bridge.Transport == kind).Take(count));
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

    /// <summary>
    /// Our own look at a WebTunnel bridge has to say the same as the real bridge program, which gets more than one try: by
    /// chance it refuses some connections ("CurvePreferences includes unsupported curve", lyrebird 0.10).
    /// </summary>
    [Fact]
    public async Task The_bridge_program_agrees_about_WebTunnel()
    {
        var report = await Tester.TestAsync(BundledData.Lists.Where(bridge => bridge.Transport == Transport.WebTunnel), TestLimits.EveryOne, null, Cancel);
        await using var program = await BridgeProgram.StartAsync(_bench.Parts, null, Cancel);
        foreach (var answer in new[] { TestAnswer.Works, TestAnswer.Silent })
        {
            var all = report.Bridges.Where(tested => tested.Answer == answer).Select(tested => tested.Bridge).ToList();
            var left = all;
            for (var tries = 1; tries <= 3; tries++)
            {
                var refused = new List<BridgeLine>();
                foreach (var bridge in left) if (!await ShakesHandsAsync(program, bridge, TimeSpan.FromSeconds(5))) refused.Add(bridge);
                left = refused;
                RealBench.Say($"WebTunnel that {answer} in our test: after {tries} tries the bridge program has reached {all.Count - left.Count} of {all.Count}");
            }
        }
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

    /// <summary>A click gets only one try, so it has to be a good one.</summary>
    [Fact]
    public async Task The_way_through_the_front_is_reliable()
    {
        await using var program = await BridgeProgram.StartAsync(_bench.Parts, null, Cancel);
        var client = new RouteClient(TimeProvider.System);
        var answers = 0;
        for (var tries = 0; tries < 12; tries++)
        {
            try
            {
                await client.AskAsync(program.WayBehind(BridgeService.Targets), BridgeService.Map, Cancel);
                answers++;
            }
            catch (WebFailure error)
            {
                RealBench.Say(error.Message);
            }
        }

        RealBench.Say($"Tor's service answered {answers} of 12 times through the front");
        Assert.True(answers > 0);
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

    /// <summary>
    /// A new Windows does not know the authorities of these places, and OnionHop fetches none. Here only the included ones
    /// count. The machine keeps its own: without them it loses its connection to GitHub.
    /// </summary>
    [Fact]
    public async Task The_included_authorities_are_enough_for_a_computer_that_knows_none()
    {
        var all = Certificates.Usual.Policy.ExtraStore;
        Uri[] places = [.. PublicLists.AddressesOf(Transport.WebTunnel), BridgeService.Map.Address];
        foreach (var place in places) Assert.True(await IsVouchedForAsync(place.Host, place.Port, all));
        RealBench.Say($"The included authorities are enough for all {places.Length} places");

        var fronts = BundledData.BuiltIn.SelectMany(bridge => bridge.FrontChecks()).Select(check => (check.Front, 443)).ToHashSet();
        await CountAsync("fronts", fronts, all);

        var tested = await Tester.TestAsync(BundledData.Lists.Where(bridge => bridge.Transport == Transport.WebTunnel), TestLimits.EveryOne, null, Cancel);
        var websites = tested.Answered.Select(bridge => new Uri(bridge.Args.First(arg => arg.Key == "url").Value)).Select(url => (url.IdnHost, url.Port)).ToHashSet();
        await CountAsync("WebTunnel websites, with the first authority alone", websites, [all[0]]);
        var known = await CountAsync("WebTunnel websites", websites, all);
        Assert.True(known * 10 >= websites.Count * 9, "The included authorities are not enough any more.");

        async Task<int> CountAsync(string what, IReadOnlySet<(string Host, int Port)> sites, X509Certificate2Collection authorities)
        {
            var count = 0;
            foreach (var some in sites.Chunk(8)) count += (await Task.WhenAll(some.Select(site => IsVouchedForAsync(site.Host, site.Port, authorities)))).Count(isKnown => isKnown);
            RealBench.Say($"The included authorities are enough for {count} of {sites.Count} {what}");
            return count;
        }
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

    /// <summary>Whether one of these authorities has signed the certificate. Whose name is in it does not matter here.</summary>
    private static async Task<bool> IsVouchedForAsync(string host, int port, X509Certificate2Collection authorities)
    {
        var policy = new X509ChainPolicy { RevocationMode = X509RevocationMode.NoCheck, DisableCertificateDownloads = true, TrustMode = X509ChainTrustMode.CustomRootTrust };
        policy.CustomTrustStore.AddRange(authorities);
        using var over = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        over.CancelAfter(TimeSpan.FromSeconds(10));
        var isKnown = false;
        try
        {
            await using var connection = await new WebWay.Direct().OpenAsync(new Destination(host, port), over.Token);
            await using var secure = new SslStream(connection);
            await secure.AuthenticateAsClientAsync(
                new SslClientAuthenticationOptions
                {
                    TargetHost = host,
                    CertificateChainPolicy = policy,
                    RemoteCertificateValidationCallback = (_, _, _, errors) => isKnown = !errors.HasFlag(SslPolicyErrors.RemoteCertificateChainErrors),
                },
                over.Token);
        }
        catch (Exception error) when (error is AuthenticationException or IOException or SocketException or OperationCanceledException && !Cancel.IsCancellationRequested)
        {
            // Not known, or it does not answer this time.
        }

        return isKnown;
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
