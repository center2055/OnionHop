using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Globalization;
using OnionHop.Core.Bridges;
using OnionHop.Core.Bridges.Supply;
using OnionHop.Core.Connecting;
using OnionHop.Core.Net;
using OnionHop.Core.Planning;
using OnionHop.Core.Runtime;
using OnionHop.Core.Sites;
using OnionHop.Tests.Bridges.Supply;
using OnionHop.Tests.Fakes;
using OnionHop.Tests.Net;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Connecting;

/// <summary>
/// The parts that the app and the command line have, with the real web client, the real supply of bridges and a door instead
/// of Tor that notes who wants to go where. So every visit is seen that OnionHop makes by itself (3.9, 3.11).
/// </summary>
public sealed class JoinedConnectionTests : IAsyncLifetime
{
    private const string BridgeService = "bridges.torproject.org", Lists = "raw.githubusercontent.com";

    private static readonly ImmutableArray<string> CheckSites = [.. TrafficCheck.Pages.Take(3).Select(page => page.Address.Host)];

    private readonly CallLog _calls = new();
    private readonly ConcurrentQueue<string> _tests = new();
    private readonly ConcurrentQueue<string> _loaded = new();
    private readonly Dictionary<string, LocalService> _sites = [];
    private readonly FakeTorEngine _engine;
    private readonly FakeTunnelHost _helper;
    private SupplyBench _pages = null!;
    private FakeSocks _tor = null!;
    private WholeConnection _whole = null!;

    public JoinedConnectionTests() => (_engine, _helper) = (new FakeTorEngine(_calls), new FakeTunnelHost(_calls));

    private IEnumerable<SocksQuestion> ForLists => _tor.Questions.Where(question => question.Settings == "onionhoplists");

    private string[] WithoutLogin => [.. _tor.Questions.Where(question => question.Settings.Length == 0).Select(question => question.Host)];

    public async ValueTask InitializeAsync()
    {
        _pages = (await SupplyBench.StartAsync()).Everything();
        foreach (var name in CheckSites) _sites[name] = TlsSite.Page(name, name.EndsWith("torproject.org", StringComparison.Ordinal) ? """{"IsTor":true,"IP":"192.0.2.7"}""" : "192.0.2.7");
        foreach (var name in new[] { BridgeService, Lists }) _sites[name] = TlsSite.Start(TlsSite.For(name), ShowPageAsync);
        _tor = new FakeSocks(question => _sites.TryGetValue(question.Host, out var site) ? site.EndPoint : null, method: null);
        var computer = QuietComputer.Of("package", "programs", _pages.Log.Enqueue) with { Time = _pages.Time };
        _whole = await WholeConnection.OpenAsync(computer, new RouteClient(_pages.Time, TlsSite.Trusted), helper: _helper, change: parts => parts with
        {
            PrepareFiles = _ => Task.FromResult(new EnginePlace(new EngineFolders(Path.GetFullPath("engines")), new MemoryStream())),
            CreateEngine = (_, _) => _engine,
            Bridges = parts.Bridges with { Test = (_, _) => NoteAsync("bridges", BridgeTestResult.None) },
            Network = parts.Network with { AnybodyAnswers = (_, _) => NoteAsync("internet", true) },
            Tunnel = parts.Tunnel with { Check = (_, _, _) => Task.FromResult(TunnelCarrying.Yes), WhyNot = _ => null },
        });
    }

    public async ValueTask DisposeAsync()
    {
        await _whole.DisposeAsync();
        await _tor.DisposeAsync();
        foreach (var site in _sites.Values) await site.DisposeAsync();
        await _pages.DisposeAsync();
        await _helper.DisposeAsync();
    }

    /// <summary>
    /// Whatever goes out before shows the provider who uses Tor. The test of the bridges goes to them directly and is only made
    /// where Tor is blocked, and once.
    /// </summary>
    [Theory]
    [InlineData("DE", 0)]
    [InlineData("RU", 1)]
    public async Task Until_it_is_connected_only_the_sites_of_the_check_are_visited_and_none_of_them_twice(string country, int testsOfBridges)
    {
        await ConnectAsync(country);
        Assert.InRange(_tor.Questions.Count, 2, CheckSites.Length);
        Assert.Equal(Enumerable.Repeat("bridges", testsOfBridges), _tests);

        await PassAsync(29);
        Assert.All(WithoutLogin, site => Assert.Contains(site, CheckSites));
        Assert.Distinct(WithoutLogin);
        Assert.Equal(WithoutLogin.Length, _tor.Questions.Count);
        Assert.Empty(_loaded);
        Assert.Equal(testsOfBridges, _tests.Count);
    }

    /// <summary>The login keeps the lists on other relays than the pages of the user.</summary>
    [Fact]
    public async Task The_lists_come_after_the_first_pages_of_the_user_through_Tor_and_only_once()
    {
        await ConnectAsync("RU");
        await PassAsync(30);
        await Patience.UntilAsync(() => _whole.Supply.RenewedAt is not null);

        string[] lists = [.. PublicLists.Kinds.Select(kind => $"{SupplyBench.GitHub}{PublicLists.NameOf(kind)}_tested.txt")];
        Assert.Equal([SupplyBench.Map, .. lists, SupplyBench.BuiltIn, SupplyBench.Settings], _loaded);
        Assert.Equal(_loaded.Count, ForLists.Count());
        Assert.Equal(_tor.Questions.Count, ForLists.Count() + WithoutLogin.Length);

        await _whole.Service.DisconnectAsync();
        await ConnectAsync("RU");
        await PassAsync(60);
        Assert.Equal(_loaded.Count, ForLists.Count());
        Assert.Single(_loaded, page => page == SupplyBench.Map);
    }

    /// <summary>The user asks for bridges and connects then. The bridges have to be used, however the country is written.</summary>
    [Theory]
    [InlineData("IR", "IR")]
    [InlineData("ir", "IR")]
    public async Task The_bridges_that_Tor_has_given_are_the_first_ones_of_the_next_connect(string asked, string country)
    {
        var answer = await _whole.Supply.AskTorAsync(WebWay.ThroughTor.ForLists(_tor.Port), asked, TestContext.Current.CancellationToken);
        var given = Assert.Single(Assert.IsType<TorsAnswer.Bridges>(answer).Lines);


        await ConnectAsync(country, BridgePolicy.OnlyKind, Transport.Obfs4);
        Assert.Equal(given.Identity, Assert.Single(_engine.Starts).Bridges[0].Identity);
    }

    /// <summary>
    /// The first connect goes without the list. It comes through Tor by relays of its own and counts at the next connect. One that
    /// the tunnel refuses there is loaded once more (#68).
    /// </summary>
    [Fact]
    public async Task The_list_of_a_rule_comes_through_Tor_and_counts_from_the_next_connect_on_68()
    {
        const string page = "https://raw.githubusercontent.com/SagerNet/sing-geoip/rule-set/geoip-de.srs";
        _pages.Says(page, "SRS\u0003 list");
        ImmutableArray<SiteRule> rules = [new(SiteKind.Domain, "example.org", TrafficPath.Direct), new(SiteKind.Country, "de", TrafficPath.Direct)];

        await ConnectAsync("DE", coverage: new Coverage.WholeComputer([]), sites: rules);
        Assert.Equal(["geoip-de"], _whole.Service.Current.ListsLeftOut);
        Assert.Empty(_loaded);
        await PassAsync(11);
        await Patience.UntilAsync(() => _whole.Lists.StateOf("geoip-de") == SiteListState.Here);
        Assert.Equal([page], _loaded);
        Assert.Equal("onionhopsites", Assert.Single(_tor.Questions, question => question.Host == Lists).Settings);
        await _whole.Service.DisconnectAsync();

        _helper.OnCall = (call, _) =>
        {
            if (call == "start tunnel") _helper.Say(new HelperEvent.ListLeftOut("geoip-de"));
            return Task.CompletedTask;
        };
        await ConnectAsync("DE", coverage: new Coverage.WholeComputer([]), sites: rules);
        Assert.Equal("geoip-de", Assert.Single(_helper.Plans[^1].Sites.SelectMany(site => site.Lists)).Name);
        await PassAsync(11);
        await Patience.UntilAsync(() => _loaded.Count == 2);
    }

    private async Task ConnectAsync(string country, BridgePolicy policy = BridgePolicy.Automatic, Transport? kind = null, Coverage? coverage = null, params ImmutableArray<SiteRule> sites)
    {
        await _whole.Service.ConnectAsync(_whole.Request with
        {
            Coverage = coverage ?? _whole.Request.Coverage,
            Sites = sites,
            Bridges = new BridgeChoice(policy, kind, [], [], ViaAmpCache: false, country),
            Expert = _whole.Request.Expert with { SocksPort = _tor.Port },
        });
        await _whole.UntilAsync(shot => shot.State is ConnectionState.Connected);
    }

    /// <summary>In small steps, because one timer after the other has to begin.</summary>
    private async Task PassAsync(int seconds)
    {
        for (var second = 0; second < seconds; second++)
        {
            _pages.Time.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(1, TestContext.Current.CancellationToken);
        }
    }

    private Task<T> NoteAsync<T>(string what, T answer)
    {
        _tests.Enqueue(what);
        return Task.FromResult(answer);
    }

    private async Task ShowPageAsync(TlsVisit visit)
    {
        var head = await visit.ReadHeadAsync();
        if (head.Split("Content-Length: ") is [_, var rest]) await visit.Stream.ReadExactlyAsync(new byte[int.Parse(rest.Split('\r')[0], CultureInfo.InvariantCulture)]);
        var page = $"https://{visit.ShownName}{head.Split(' ')[1]}";
        _loaded.Enqueue(page);
        var text = (await _pages.Pages[page](CancellationToken.None)).Text;
        await visit.SendAsync($"HTTP/1.1 200 OK\r\nConnection: close\r\n\r\n{text}");
    }
}
