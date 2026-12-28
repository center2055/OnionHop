using System.Text;
using OnionHop.Core.Bridges;
using OnionHop.Core.Bridges.Testing;
using OnionHop.Core.Connecting;
using OnionHop.Tests.Net;

namespace OnionHop.Tests.Bridges.Testing;

/// <summary>What the test says when this computer is to blame: its clock, its bridge program, its firewall or its proxy.</summary>
public sealed class ProblemHereTests : IAsyncDisposable
{
    private readonly TestInternet _internet = new();

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _internet.DisposeAsync();

    /// <summary>One front alone can really have let its certificate expire, and one with a good date shows that the clock is right.</summary>
    [Theory]
    [InlineData("old", "old", true)]
    [InlineData("old", "good", false)]
    [InlineData("old", "", false)]
    public async Task Certificates_of_another_time_everywhere_mean_a_wrong_clock(string one, string other, bool isClockWrong)
    {
        foreach (var (name, date, address) in new[] { ("a1.example", one, "198.51.100.1"), ("b1.example", other, "198.51.100.2") })
        {
            _internet.Site(name, address, Servers.Website(name, "HTTP/1.1 404 X\r\n\r\n", startsInDays: date == "old" ? -20 : -1, endsInDays: date == "old" ? -10 : 30));
        }

        var line = other.Length > 0 ? Sample.Snowflake() : Sample.Snowflake().Replace(",b1.example", "", StringComparison.Ordinal);

        // One cannot be asked, and one has no certificate and answers nobody with a wrong clock. Neither says that the clock is right.
        _internet.Name("c1.example", "198.18.0.7");
        var report = await _internet.TestAsync([Sample.Line(line), Sample.Line(Sample.Meek()), Sample.Line(Sample.Obfs4())]);
        Assert.Equal(isClockWrong ? ReasonCode.ClockWrong : null, report.Problem?.Code);
        Assert.Equal([TestAnswer.Silent, TestAnswer.NotAsked, TestAnswer.Silent], report.Bridges.Select(tested => tested.Answer));
    }

    /// <summary>The page of a censor often has an old certificate of its own, and that says nothing about the clock.</summary>
    [Theory]
    [InlineData("stranger")]
    [InlineData("other name")]
    public async Task An_old_certificate_of_somebody_else_does_not_mean_a_wrong_clock(string whose)
    {
        foreach (var (name, address) in new[] { ("a1.example", "198.51.100.1"), ("b1.example", "198.51.100.2") })
        {
            var certificate = whose == "stranger" ? TlsSite.StrangerFor(name, startsInDays: -20, endsInDays: -10) : TlsSite.For("blocked.example", startsInDays: -20, endsInDays: -10);
            _internet.Site(name, address, TlsSite.Start(certificate, visit => visit.ReadHeadAsync()));
        }

        Assert.Null((await _internet.TestAsync([Sample.Line(Sample.Snowflake())])).Problem);
    }

    /// <summary>The clock of these tests ran on while a good server was only late, and the bridge looked dead (seen on Linux).</summary>
    [Fact]
    public async Task A_good_bridge_does_not_look_dead_because_this_computer_is_busy()
    {
        _internet.Server("203.0.113.1", TlsSite.Start(TlsSite.Stranger, async visit =>
        {
            await visit.Stream.ReadExactlyAsync(new byte[11]);
            await Task.Delay(500);
            await visit.Stream.WriteAsync((byte[])[0, 0, 7, 0, 2, 0, 5]);
            await visit.Stream.ReadExactlyAsync(new byte[1]);
        }));

        Assert.Equal(TestAnswer.Works, await _internet.TestOneAsync(Plain(1)));
        Assert.Equal(TimeSpan.Zero, _internet.Time.Passed);
    }

    /// <summary>Whoever tests their bridges on a train would else find them all marked as dead.</summary>
    [Fact]
    public async Task Without_internet_nobody_knows_anything_about_the_bridges()
    {
        var report = await _internet.Tester(anybodyAnswers: _ => Task.FromResult(false)).TestAsync([Obfs4(1), Obfs4(2)], TestLimits.EveryOne, null, Cancel);
        Assert.All(report.Bridges, tested => Assert.Equal(TestAnswer.NotAsked, tested.Answer));
        Assert.Equal(ReasonCode.NothingGetsOut, report.Problem?.Code);
    }

    /// <summary>A firewall can hold back the bridge program and everybody else, and then the program is what the user can mend.</summary>
    [Fact]
    public async Task What_is_wrong_with_the_bridge_program_is_said_also_without_internet_74()
    {
        _internet.WhyNoProgram = new Reason(ReasonCode.TransportDidNotStart);
        var report = await _internet.Tester(anybodyAnswers: _ => Task.FromResult(false)).TestAsync([Obfs4(1), WebTunnel(1)], TestLimits.EveryOne, null, Cancel);
        Assert.Equal(ReasonCode.TransportDidNotStart, report.Problem?.Code);
    }

    [Fact]
    public async Task Whether_there_is_internet_is_asked_only_after_silence()
    {
        var asked = 0;
        var tester = _internet.Tester(anybodyAnswers: _ => Task.FromResult(++asked > 0));
        _internet.GoodForProgram.Add("192.0.2.1");
        await tester.TestAsync([Obfs4(1)], TestLimits.EveryOne, null, Cancel);
        Assert.Equal(0, asked);

        var report = await tester.TestAsync([Obfs4(1), Obfs4(2)], TestLimits.EveryOne, null, Cancel);
        Assert.Equal([TestAnswer.Works, TestAnswer.Silent], report.Bridges.Select(tested => tested.Answer));
        Assert.Equal((1, null), (asked, report.Problem));
    }

    /// <summary>In 3.x every obfs4 bridge was dead then.</summary>
    [Fact]
    public async Task A_program_that_does_not_start_says_nothing_about_the_bridges_74()
    {
        _internet.WhyNoProgram = new Reason(ReasonCode.TransportDidNotStart, "Blocked");
        _internet.Server("203.0.113.1", Servers.Relay());
        var report = await _internet.TestAsync([Obfs4(1), Obfs4(2), Plain(1)]);
        Assert.Equal([TestAnswer.NotAsked, TestAnswer.NotAsked, TestAnswer.Works], report.Bridges.Select(tested => tested.Answer));
        Assert.Equal(_internet.WhyNoProgram, report.Problem);
    }

    /// <summary>A virus scanner can also end it in the middle. The bridges that were not asked any more are not dead.</summary>
    [Theory]
    [InlineData("192.0.2.2", 4)]
    [InlineData("2001:db8::1", 3)]
    public async Task A_program_that_ends_during_the_test_says_nothing_about_the_bridges_74(string last, int obfs4)
    {
        _internet.ProgramEndsAt = last;
        _internet.Site("site1.example", "198.51.100.1", Servers.Website("site1.example", Servers.Switching));
        BridgeLine[] bridges = [.. Enumerable.Range(1, obfs4).Select(Obfs4), WebTunnel(1)];

        // The clock stands still, because Windows takes a moment to say that nobody listens any more.
        var report = await _internet.Tester().TestAsync(bridges, new TestLimits(24, 2, TimeSpan.FromSeconds(12), TimeSpan.FromSeconds(5)), null, Cancel);
        Assert.Equal(new Reason(ReasonCode.TransportDidNotStart, "It has ended in the middle"), report.Problem);
        Assert.Equal(last == "192.0.2.2" ? [TestAnswer.Silent, TestAnswer.NotAsked, TestAnswer.NotAsked, TestAnswer.NotAsked, TestAnswer.Works] : [TestAnswer.Silent, TestAnswer.Silent, TestAnswer.Silent, TestAnswer.Works], report.Bridges.Select(tested => tested.Answer));
    }

    [Theory]
    [InlineData(3, 2, false, ReasonCode.TransportBlockedLocally)]
    [InlineData(3, 1, false, ReasonCode.TransportBlockedLocally)]
    [InlineData(2, 2, false, null)]
    [InlineData(3, 0, false, null)]
    [InlineData(3, 2, true, null)]
    public async Task A_firewall_that_stops_the_bridge_program_is_named_74(int obfs4, int webTunnel, bool programReachesThem, ReasonCode? expected)
    {
        foreach (var number in Enumerable.Range(1, webTunnel)) _internet.Site($"site{number}.example", $"198.51.100.{number}", Servers.Website($"site{number}.example", Servers.Switching));
        if (programReachesThem) _internet.GoodForProgram.Add("2001:db8::2");
        var report = await _internet.TestAsync([.. Enumerable.Range(1, obfs4).Select(Obfs4), .. Enumerable.Range(1, webTunnel).Select(WebTunnel)]);
        Assert.Equal(expected, report.Problem?.Code);
        Assert.Equal(expected is not null, _internet.Log.Contains($"Bridge test: {report.Problem}"));
        Assert.Equal(webTunnel, report.Answered.Count());
    }

    [Fact]
    public async Task Bridges_that_were_not_asked_are_no_sign_of_a_firewall()
    {
        _internet.Site("site1.example", "198.51.100.1", Servers.Website("site1.example", Servers.Switching));
        var report = await _internet.TestAsync([WebTunnel(1), .. Enumerable.Range(1, 5).Select(Obfs4)], new TestLimits(24, 1, TimeSpan.FromSeconds(12), TimeSpan.FromSeconds(5)));
        Assert.Null(report.Problem);
        Assert.Equal(0, _internet.ProgramStarts);
    }

    /// <summary>The look at the bridge program itself is the last thing, and the time can be up in the middle of it.</summary>
    [Fact]
    public async Task Without_time_for_the_last_look_no_firewall_is_named()
    {
        _internet.Site("site1.example", "198.51.100.1", Servers.Website("site1.example", Servers.Switching));
        _internet.SilentForProgram.Add("2001:db8::1");
        var test = _internet.Tester().TestAsync([.. Enumerable.Range(1, 3).Select(Obfs4), WebTunnel(1)], new TestLimits(24, 10, TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(5)), null, Cancel);
        await Patience.UntilAsync(() => _internet.ProgramQuestions.Count == 6);
        _internet.Time.Advance(TimeSpan.FromSeconds(4));
        var report = await test.InTimeAsync();
        Assert.Null(report.Problem);
        Assert.Equal(WebTunnel(1), Assert.Single(report.Answered));
    }

    /// <summary>The real program refuses some connections by chance.</summary>
    [Fact]
    public async Task One_refusal_by_chance_is_no_firewall()
    {
        _internet.Site("site1.example", "198.51.100.1", Servers.Website("site1.example", Servers.Switching));
        _internet.GoodForProgram.Add("2001:db8::1");
        _internet.RefusedOnceByProgram = "2001:db8::1";
        var report = await _internet.TestAsync([.. Enumerable.Range(1, 3).Select(Obfs4), WebTunnel(1)]);
        Assert.Null(report.Problem);
        Assert.Equal(3, _internet.ProgramQuestions.Count(question => question.Host == "2001:db8::1"));
    }

    [Fact]
    public async Task A_program_that_reaches_one_obfs4_bridge_is_not_blocked()
    {
        _internet.GoodForProgram.Add("192.0.2.4");
        _internet.Site("site1.example", "198.51.100.1", Servers.Website("site1.example", Servers.Switching));
        Assert.Null((await _internet.TestAsync([.. Enumerable.Range(1, 4).Select(Obfs4), WebTunnel(1)])).Problem);
    }

    [Fact]
    public async Task No_bridges_are_no_problem()
    {
        var report = await _internet.TestAsync([]);
        Assert.Empty(report.Bridges);
        Assert.Null(report.Problem);
        Assert.Empty(report.ForPlan().Silent);
    }

    /// <summary>In 3.x the test went past the proxy, so behind one every bridge was dead.</summary>
    [Fact]
    public async Task The_proxy_of_the_user_is_used_and_looks_up_the_names()
    {
        await using var site = Servers.Website("site1.example", Servers.Switching);
        await using var proxy = new FakeSocks(question => question.Host == "site1.example" ? site.EndPoint : null, method: 0);
        var tester = _internet.Tester(new UpstreamProxy(UpstreamProxyKind.Socks5, "127.0.0.1", proxy.Port, null, null));
        var report = await _internet.Time.RunUntilAsync(tester.TestAsync(
            [WebTunnel(1), Sample.Line(Sample.WebTunnel(2).Replace("site2.example", "printer.local", StringComparison.Ordinal)), Sample.Line($"192.168.1.1:9001 {Sample.Fingerprint}")],
            TestLimits.EveryOne, null, Cancel), 0);
        Assert.Equal([TestAnswer.Works, TestAnswer.NotAsked, TestAnswer.NotAsked], report.Bridges.Select(tested => tested.Answer));
        Assert.Equal(("site1.example", 443), (Assert.Single(proxy.Questions).Host, proxy.Questions.Single().Port));
        Assert.Empty(_internet.LookedUp);
        Assert.Empty(_internet.Contacted);
    }

    /// <summary>Then nothing gets out at all, and the bridges are not to blame.</summary>
    [Fact]
    public async Task A_proxy_that_is_gone_says_nothing_about_the_bridges_88()
    {
        await using var gone = await LocalService.StoppedAsync();
        var tester = _internet.Tester(new UpstreamProxy(UpstreamProxyKind.Socks5, "127.0.0.1", gone.EndPoint.Port, null, null));
        var report = await tester.TestAsync([Obfs4(1), WebTunnel(1), Plain(1)], TestLimits.EveryOne, null, Cancel);
        Assert.All(report.Bridges, tested => Assert.Equal(TestAnswer.NotAsked, tested.Answer));
        Assert.Equal(ReasonCode.UpstreamProxyFailed, report.Problem?.Code);
        Assert.Equal(0, _internet.ProgramStarts);
    }

    /// <summary>Somebody types what a program shows that listens everywhere. .NET does not even try to go there.</summary>
    [Fact]
    public async Task A_proxy_without_a_real_address_is_named_and_ends_nothing_88()
    {
        var report = await _internet.Tester(new UpstreamProxy(UpstreamProxyKind.Socks5, "0.0.0.0", 1080, null, null)).TestAsync([WebTunnel(1)], TestLimits.EveryOne, null, Cancel);
        Assert.Equal((TestAnswer.NotAsked, ReasonCode.UpstreamProxyFailed), (Assert.Single(report.Bridges).Answer, report.Problem?.Code));
    }

    [Fact]
    public async Task Without_time_no_proxy_is_named_as_dead()
    {
        await using var gone = await LocalService.StoppedAsync();
        var tester = _internet.Tester(new UpstreamProxy(UpstreamProxyKind.Socks5, "127.0.0.1", gone.EndPoint.Port, null, null));
        var report = await tester.TestAsync([WebTunnel(1)], new TestLimits(24, 10, TimeSpan.Zero, TimeSpan.FromSeconds(5)), null, Cancel);
        Assert.Null(report.Problem);
        Assert.Equal(TestAnswer.NotAsked, Assert.Single(report.Bridges).Answer);
    }

    /// <summary>A wrong password is no reason to call every own bridge dead.</summary>
    [Theory]
    [InlineData(UpstreamProxyKind.Https, 6)]
    [InlineData(UpstreamProxyKind.Socks5, 6)]
    [InlineData(UpstreamProxyKind.Socks5, 256)]
    public async Task A_proxy_that_refuses_the_login_says_nothing_about_the_bridges_88(UpstreamProxyKind kind, int length)
    {
        await using var proxy = new LocalService(async (visitor, over) =>
        {
            var question = new byte[4096];
            await visitor.ReadAtLeastAsync(question, 1, throwOnEndOfStream: false, over);
            await visitor.WriteAsync(kind == UpstreamProxyKind.Https ? Encoding.ASCII.GetBytes("HTTP/1.1 407 Proxy Authentication Required\r\n\r\n") : [5, 2], over);
            await visitor.ReadAtLeastAsync(question, 1, throwOnEndOfStream: false, over);
            await visitor.WriteAsync((byte[])[1, 1], over);
        });
        var tester = _internet.Tester(new UpstreamProxy(kind, "127.0.0.1", proxy.EndPoint.Port, "jane", new string('x', length)));
        var report = await tester.TestAsync([WebTunnel(1), Plain(1)], TestLimits.EveryOne, null, Cancel);
        Assert.All(report.Bridges, tested => Assert.Equal(TestAnswer.NotAsked, tested.Answer));
        Assert.Equal(new Reason(ReasonCode.UpstreamProxyFailed, "It refuses the login"), report.Problem);
    }

    private static BridgeLine Obfs4(int number) => Sample.Line(Sample.Obfs4(number));

    private static BridgeLine WebTunnel(int number) => Sample.Line(Sample.WebTunnel(number));

    private static BridgeLine Plain(int number) => Sample.Line(Sample.Plain(number));
}
