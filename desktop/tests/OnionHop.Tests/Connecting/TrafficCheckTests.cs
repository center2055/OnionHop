using System.Net;
using FakeTor;
using FakeTor.Scripts;
using OnionHop.Core.Connecting;
using OnionHop.Core.TorControl;
using OnionHop.Tests.Engines;
using OnionHop.Tests.FakeTorTests;
using OnionHop.Tests.Net;

namespace OnionHop.Tests.Connecting;

/// <summary>The proof that websites load through Tor (#98), against websites on this computer behind a FakeTor.</summary>
public sealed class TrafficCheckTests : IAsyncDisposable
{
    private readonly FakeTorLab _lab = new();
    private readonly List<ScriptedSite> _sites = [];
    private readonly FastClock _time = new();
    private TorScript _script = ReadyScripts.GoodDirectStart;
    private int _visits;

    [Fact]
    public async Task Two_sites_that_answer_are_enough_and_tell_the_exit()
    {
        var (tor, result) = await CheckAsync(false, Address("one.example", "192.0.2.7\n"), Words("two.example", "Welcome"), Hangs("three.example"));

        Assert.Equal(new CheckResult(null, IPAddress.Parse("192.0.2.7")), result);
        Assert.All(tor.Requests, request => Assert.Equal(RouteReader.CheckUser, request.User));
        Assert.Single(tor.Requests.Select(request => request.Password).Distinct());
    }

    /// <summary>Tor keeps the relays of a password, so an old one could make a dead connection look alive.</summary>
    [Fact]
    public async Task Each_check_has_a_password_of_its_own_and_so_its_own_relays()
    {
        CheckPage[] pages = [Address("one.example", "192.0.2.7"), Words("two.example", "Welcome")];
        var tor = _lab.Start(_script);
        var check = new TrafficCheck(pages, PageThroughTor.OpenAsync, _time);

        for (var checks = 0; checks < 2; checks++) Assert.Null((await check.RunAsync(tor.SocksPort.Port, TestContext.Current.CancellationToken)).Problem);

        Assert.Equal(2, tor.Requests.Select(request => request.Password).Distinct().Count());
    }

    /// <summary>A single site can be down, refuse Tor, or be the page of a hotel that wants a login.</summary>
    [Fact]
    public async Task One_site_is_no_proof_and_a_wrong_page_is_none_either()
    {
        var (_, result) = await CheckAsync(
            false, Address("one.example", "192.0.2.7"), Address("two.example", "Please log in"), Words("three.example", "Please log in"), Address("four.example", "42"));

        Assert.Equal((ReasonCode.NoTraffic, null), (result.Problem?.Code, result.Exit));
    }

    [Fact]
    public async Task The_other_sites_help_out_if_the_first_ones_do_not_answer()
    {
        var (tor, result) = await CheckAsync(
            true, Hangs("one.example"), Hangs("two.example"), Hangs("three.example"), Address("four.example", "2001:db8::7"), Words("five.example", "Welcome"));

        Assert.Equal(new CheckResult(null, IPAddress.Parse("2001:db8::7")), result);
        Assert.Equal(5, tor.Requests.Count);
    }

    [Fact]
    public async Task Without_Tor_nothing_goes_out_on_another_way()
    {
        var result = await new TrafficCheck([Address("one.example", "192.0.2.7"), Address("two.example", "192.0.2.7")], PageThroughTor.OpenAsync, _time)
            .RunAsync(await ClosedPortAsync(), TestContext.Current.CancellationToken);

        Assert.Equal(ReasonCode.NoTraffic, result.Problem?.Code);
        Assert.Equal(0, _visits);
    }

    [Fact]
    public async Task A_cancel_ends_it_at_once_and_is_no_result()
    {
        var tor = _lab.Start(_script);
        using var cancel = new CancellationTokenSource();
        var check = new TrafficCheck([Hangs("one.example")], PageThroughTor.OpenAsync, _time).RunAsync(tor.SocksPort.Port, cancel.Token);
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => check.WaitAsync(FakeTorLab.Patience, TestContext.Current.CancellationToken));
    }

    /// <summary>Two good answers always include an address, because only one site tells none.</summary>
    [Fact]
    public void The_real_sites_are_enough_to_know_the_exit()
    {
        Assert.Single(TrafficCheck.Pages, page => page.Read("Tor Project") is { Visitor: null });
        Assert.All(TrafficCheck.Pages, page => Assert.Equal("https", page.Address.Scheme));
        Assert.Equal(TrafficCheck.Pages.Count, TrafficCheck.Pages.Select(page => page.Address.Host).Distinct().Count());
        Assert.True(TrafficCheck.Pages.Count > 3);
    }

    [Theory]
    [InlineData("""{"IsTor":true,"IP":"192.0.2.7"}""", "192.0.2.7")]
    [InlineData("""{"IsTor":false,"IP":"192.0.2.7"}""", "192.0.2.7")]
    [InlineData("""{"IP":"192.0.2.7"}""", null)]
    [InlineData("""{"IsTor":true,"IP":7}""", null)]
    [InlineData("""["IsTor","IP"]""", null)]
    [InlineData("<html>192.0.2.7</html>", null)]
    [InlineData("", null)]
    public void The_answer_of_the_Tor_Project_is_read_with_care(string text, string? address) =>
        Assert.Equal(address, TrafficCheck.FromTor(text)?.Visitor?.ToString());

    public async ValueTask DisposeAsync()
    {
        await _lab.DisposeAsync();
        foreach (var site in _sites) await site.DisposeAsync();
    }

    /// <param name="firstRoundHangs">Lets the time of the first three run out. Only then the clock runs, else a slow computer would have answers that come too late.</param>
    /// <param name="pages">What is asked.</param>
    private async Task<(FakeTorProcess Tor, CheckResult Result)> CheckAsync(bool firstRoundHangs, params CheckPage[] pages)
    {
        var tor = _lab.Start(_script);
        var check = new TrafficCheck(pages, PageThroughTor.OpenAsync, _time).RunAsync(tor.SocksPort.Port, TestContext.Current.CancellationToken);
        if (firstRoundHangs)
        {
            await EngineBench.UntilAsync(() => tor.Requests.Count == 3);
            _time.Advance(TrafficCheck.TimeForRound);
        }

        return (tor, await check.WaitAsync(FakeTorLab.Patience));
    }

    private CheckPage Address(string host, string text) => new(Site(host, text), TrafficCheck.OnlyAddress);

    private CheckPage Words(string host, string text) => new(Site(host, text), page => page == "Welcome" ? new PageAnswer(null) : null);

    private CheckPage Hangs(string host) => new(Site(host, async visitor => await visitor.ReadToEndAsync()), _ => null);

    private Uri Site(string host, string text) => Site(host, async visitor =>
    {
        await visitor.ReadHeadAsync();
        await visitor.SendAsync($"HTTP/1.1 200 OK\r\nContent-Length: {text.Length}\r\nConnection: close\r\n\r\n{text}");
    });

    private Uri Site(string host, Func<Visitor, Task> serve)
    {
        var site = new ScriptedSite(visitor =>
        {
            Interlocked.Increment(ref _visits);
            return serve(visitor);
        });
        _sites.Add(site);
        _script = _script.Reaches(host, site.EndPoint);
        return new Uri($"http://{host}/");
    }

    private async Task<int> ClosedPortAsync()
    {
        var tor = _lab.Start(_script);
        var port = tor.SocksPort.Port;
        await tor.DisposeAsync();
        return port;
    }
}
