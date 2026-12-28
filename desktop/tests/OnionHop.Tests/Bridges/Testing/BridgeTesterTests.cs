using System.Net;
using System.Text;
using OnionHop.Core.Bridges;
using OnionHop.Core.Bridges.Testing;
using OnionHop.Tests.Net;

namespace OnionHop.Tests.Bridges.Testing;

public sealed class BridgeTesterTests : IAsyncDisposable
{
    private readonly TestInternet _internet = new();

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _internet.DisposeAsync();

    [Fact]
    public async Task A_bridge_of_each_kind_that_does_its_work_works()
    {
        _internet.GoodForProgram.Add("192.0.2.1");
        List<string> heads = [];
        List<byte> asked = [];
        _internet.Site("site1.example", "198.51.100.1", Servers.Website("site1.example", Servers.Switching, heads));
        _internet.Server("203.0.113.1", Servers.Relay(asked: asked));
        _internet.Site("a1.example", "198.51.100.2", Servers.Website("a1.example", "HTTP/1.1 200 OK\r\n\r\n", heads));
        _internet.Site("c1.example", "198.51.100.3", Servers.Website("c1.example", "HTTP/1.1 200 OK\r\n\r\n", heads));

        BridgeLine[] bridges = [Obfs4(1), WebTunnel(1), Plain(1), Sample.Line(Sample.Snowflake()), Sample.Line(Sample.Meek())];
        var report = await _internet.TestAsync(bridges);

        Assert.All(report.Bridges, tested => Assert.True(tested is { Answer: TestAnswer.Works, Milliseconds: >= 0 }, tested.ToString()));
        Assert.Equal(bridges, report.Bridges.Select(tested => tested.Bridge));
        Assert.Null(report.Problem);
        Assert.Contains(heads, head => head.StartsWith("GET /x HTTP/1.1\r\nHost: site1.example\r\n", StringComparison.Ordinal) && head.Contains("Upgrade: websocket\r\n", StringComparison.Ordinal));
        Assert.Equal([0, 0, 7, 0, 6, 0, 3, 0, 4, 0, 5], asked);
    }

    /// <summary>In 3.x the test of obfs4 and of the fronts only looked for an open port.</summary>
    [Fact]
    public async Task A_port_that_only_accepts_is_not_a_bridge_74()
    {
        await AllKindsAre(Servers.Silent);
        Assert.Equal(TestAnswer.Silent, await _internet.TestOneAsync(Obfs4(2)));
    }

    [Fact]
    public Task Rubbish_is_not_an_answer() => AllKindsAre(Servers.Rubbish);

    [Theory]
    [InlineData("HTTP/1.1 200 OK\r\n\r\n")]
    [InlineData("HTTP/1.1 404 Not Found\r\n\r\n")]
    [InlineData("HTTP/1.1 1010 X\r\n\r\n")]
    [InlineData("SSH-2.0-Nothing\r\n")]
    [InlineData("")]
    public async Task A_website_without_the_bridge_behind_it_is_silent(string answer)
    {
        _internet.Site("site1.example", "198.51.100.1", Servers.Website("site1.example", answer));
        Assert.Equal(TestAnswer.Silent, await _internet.TestOneAsync(WebTunnel(1)));
    }

    /// <summary>What the bridge program sends, and what it wants to hear.</summary>
    [Theory]
    [InlineData("HTTP/1.1 101 Switching Protocols\r\nserver: x\r\nconnection: Upgrade\r\nupgrade: WebSocket\r\n\r\n", TestAnswer.Works)]
    [InlineData("HTTP/1.1 101 Web Socket Protocol Handshake\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n\r\n", TestAnswer.Silent)]
    [InlineData("HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\n\r\n", TestAnswer.Silent)]
    [InlineData("HTTP/1.1 101 Switching Protocols\r\nUpgrade: h2c\r\nConnection: Upgrade\r\n\r\n", TestAnswer.Silent)]
    [InlineData("HTTP/1.1 101 Switching Protocols\r\n\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n\r\n", TestAnswer.Silent)]
    [InlineData("HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n", TestAnswer.Silent)]
    public async Task A_WebTunnel_bridge_works_only_if_the_bridge_program_would_take_its_answer(string answer, TestAnswer expected)
    {
        List<string> heads = [];
        _internet.Site("site1.example", "198.51.100.1", Servers.Website("site1.example", answer, heads));
        Assert.Equal(expected, await _internet.TestOneAsync(WebTunnel(1)));
        Assert.Equal("GET /x HTTP/1.1\r\nHost: site1.example\r\nUser-Agent: Go-http-client/1.1\r\nConnection: upgrade\r\nUpgrade: websocket\r\n\r\n", Assert.Single(heads));
    }

    /// <summary>The network behind a name can answer without passing anything on, so only the page of the real host counts.</summary>
    [Theory]
    [InlineData("HTTP/1.1 200 OK\r\n\r\n", TestAnswer.Works)]
    [InlineData("HTTP/1.0 200 OK\r\n\r\n", TestAnswer.Works)]
    [InlineData("HTTP/1.1 421 Misdirected Request\r\n\r\n", TestAnswer.Silent)]
    [InlineData("HTTP/1.1 403 Forbidden\r\n\r\n", TestAnswer.Silent)]
    [InlineData("HTTP/1.1 302 Found\r\nLocation: /login\r\n\r\n", TestAnswer.Silent)]
    public async Task Fronts_are_asked_for_the_host_that_the_bridge_program_names_3_9_3_10(string answer, TestAnswer expected)
    {
        List<string> heads = [], shown = [];
        _internet.Site("a1.example", "198.51.100.1", Servers.Website("a1.example", answer, heads, shown));
        Assert.Equal(expected, await _internet.TestOneAsync(Sample.Line(Sample.Snowflake())));
        Assert.Equal("a1.example", Assert.Single(shown));
        Assert.StartsWith("GET / HTTP/1.1\r\nHost: broker.example\r\n", Assert.Single(heads));
    }

    [Theory]
    [InlineData(new byte[] { 0, 0, 7, 0, 2, 0, 5 }, TestAnswer.Works)]
    [InlineData(new byte[] { 0, 0, 7, 0, 3, 0, 5, 0 }, TestAnswer.Silent)]
    [InlineData(new byte[] { 0, 0, 7, 0, 0 }, TestAnswer.Silent)]
    [InlineData(new byte[] { 0, 0, 128, 0, 4, 0, 4, 0, 5 }, TestAnswer.Silent)]
    [InlineData(new byte[] { 72, 84, 84, 80, 47, 49 }, TestAnswer.Silent)]
    public async Task A_plain_bridge_has_to_speak_as_a_relay(byte[] answer, TestAnswer expected)
    {
        _internet.Server("203.0.113.1", Servers.Relay(answer));
        Assert.Equal(expected, await _internet.TestOneAsync(Plain(1)));
    }

    /// <summary>In 3.6.1 the certificate was judged in two places, and .NET then refused every connection.</summary>
    [Theory]
    [InlineData("", "site1.example", "site1.example", TestAnswer.Works)]
    [InlineData("", "other.example", "site1.example", TestAnswer.Silent)]
    [InlineData(" servername=other.example", "other.example", "other.example", TestAnswer.Works)]
    [InlineData(" servername=other.example", "site1.example", "other.example", TestAnswer.Silent)]
    [InlineData(" sni-imitation=other.example,more.example", "site1.example", "other.example", TestAnswer.Works)]
    [InlineData(" sni-imitation=other.example", "other.example", "other.example", TestAnswer.Silent)]
    public async Task The_certificate_belongs_to_the_website_and_the_shown_name_is_that_of_the_line_3_6_1(string settings, string certificate, string shownName, TestAnswer expected)
    {
        List<string> shown = [];
        _internet.Site("site1.example", "198.51.100.1", Servers.Website(certificate, Servers.Switching, shownNames: shown));
        Assert.Equal(expected, await _internet.TestOneAsync(Sample.Line(Sample.WebTunnel() + settings)));
        if (expected == TestAnswer.Works) Assert.Equal(shownName, Assert.Single(shown));
    }

    /// <summary>Somebody on the way who answers in the name of the website could answer everything.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_website_that_nobody_vouches_for_is_silent(bool isSelfSigned)
    {
        var certificate = isSelfSigned ? TlsSite.SelfSignedFor("site1.example") : TlsSite.StrangerFor("site1.example");
        _internet.Site("site1.example", "198.51.100.1", TlsSite.Start(certificate, visit => visit.SendAsync(Servers.Switching)));
        Assert.Equal(TestAnswer.Silent, await _internet.TestOneAsync(WebTunnel(1)));
    }

    /// <summary>A single hostile website must not end the test of all the others.</summary>
    [Fact]
    public async Task A_damaged_certificate_only_costs_its_own_bridge()
    {
        _internet.Site("site1.example", "198.51.100.1", TlsSite.Start(TlsSite.DamagedFor("site1.example"), visit => visit.SendAsync(Servers.Switching)));
        _internet.Site("site2.example", "198.51.100.2", Servers.Website("site2.example", Servers.Switching));
        var report = await _internet.TestAsync([WebTunnel(1), WebTunnel(2)]);
        Assert.Equal([TestAnswer.Silent, TestAnswer.Works], report.Bridges.Select(tested => tested.Answer));
    }

    /// <summary>Else each dead bridge would hold a connection for minutes, and the provider would see all of them together.</summary>
    [Fact]
    public async Task A_server_that_gives_a_wrong_answer_is_left_at_once()
    {
        var isAlone = new TaskCompletionSource();
        _internet.Site("site1.example", "198.51.100.1", new LocalService(async (visitor, over) =>
        {
            await visitor.WriteAsync("SSH-2.0-Nothing\r\n\r\n"u8.ToArray(), over);
            try
            {
                while (await visitor.ReadAsync(new byte[4096], over) > 0)
                {
                }
            }
            catch (IOException)
            {
                // It hung up in a hurry.
            }

            isAlone.SetResult();
        }));
        Assert.Equal(TestAnswer.Silent, await _internet.TestOneAsync(WebTunnel(1)));
        await isAlone.Task.InTimeAsync();
    }

    [Theory]
    [InlineData(" servername=***")]
    [InlineData(" servername=*** sni-imitation=site1.example")]
    [InlineData(" sni-imitation=,a")]
    [InlineData(" addr=:::")]
    [InlineData(" addr=192.0.2.1:99999")]
    public async Task Damaged_settings_only_cost_their_own_bridge(string settings)
    {
        _internet.Site("site1.example", "198.51.100.1", Servers.Website("site1.example", Servers.Switching));
        _internet.Site("site2.example", "198.51.100.2", Servers.Website("site2.example", Servers.Switching));
        var report = await _internet.TestAsync([Sample.Line(Sample.WebTunnel(1) + settings), WebTunnel(2)]);
        Assert.Equal([TestAnswer.Silent, TestAnswer.Works], report.Bridges.Select(tested => tested.Answer));
    }

    /// <summary>They look right in the line, but no program can go there.</summary>
    [Theory]
    [InlineData("a..b")]
    [InlineData("site1.example:99999")]
    [InlineData("[::1::]")]
    public async Task An_address_that_leads_nowhere_only_costs_its_own_bridge(string place)
    {
        _internet.Site("site2.example", "198.51.100.2", Servers.Website("site2.example", Servers.Switching));
        var report = await _internet.TestAsync([Sample.Line(Sample.WebTunnel(1).Replace("site1.example", place, StringComparison.Ordinal)), WebTunnel(2)]);
        Assert.Equal([TestAnswer.Silent, TestAnswer.Works], report.Bridges.Select(tested => tested.Answer));
    }

    /// <summary>A website behind an unusual port is asked with it, as the bridge program does it.</summary>
    [Fact]
    public async Task The_port_of_the_website_is_in_the_request()
    {
        List<string> heads = [];
        _internet.Site("site1.example", "198.51.100.1", Servers.Website("site1.example", Servers.Switching, heads));
        Assert.Equal(TestAnswer.Works, await _internet.TestOneAsync(Sample.Line(Sample.WebTunnel().Replace("site1.example", "site1.example:8443", StringComparison.Ordinal))));
        Assert.Contains("\r\nHost: site1.example:8443\r\n", Assert.Single(heads));
        Assert.Equal(8443, Assert.Single(_internet.Contacted).Port);
    }

    [Fact]
    public async Task A_line_with_the_address_of_its_website_needs_no_question_for_the_name()
    {
        _internet.Server("192.0.2.77", Servers.Website("site1.example", Servers.Switching));
        Assert.Equal(TestAnswer.Works, await _internet.TestOneAsync(Sample.Line(Sample.WebTunnel() + " addr=192.0.2.77:8443")));
        Assert.Empty(_internet.LookedUp);
        Assert.Equal(new IPEndPoint(IPAddress.Parse("192.0.2.77"), 8443), Assert.Single(_internet.Contacted));
    }

    [Fact]
    public async Task A_website_without_https_works_too()
    {
        _internet.Name("site1.example", "198.51.100.1").Server("198.51.100.1", new LocalService(async (visitor, over) =>
        {
            await visitor.ReadAtLeastAsync(new byte[4096], 100, throwOnEndOfStream: false, over);
            await visitor.WriteAsync(Encoding.ASCII.GetBytes(Servers.Switching), over);
        }));
        Assert.Equal(TestAnswer.Works, await _internet.TestOneAsync(Sample.Line(Sample.WebTunnel().Replace("https", "http", StringComparison.Ordinal))));
        Assert.Equal(80, Assert.Single(_internet.Contacted).Port);
    }

    /// <summary>In 3.x every obfs4 bridge with an address of the newer kind failed.</summary>
    [Fact]
    public async Task An_address_of_the_newer_kind_is_fine_for_every_kind()
    {
        _internet.GoodForProgram.Add("2001:db8::7");
        _internet.Server("2001:db8::8", Servers.Relay());
        var report = await _internet.TestAsync([Sample.Line(Sample.Obfs4().Replace("192.0.2.1", "[2001:db8::7]", StringComparison.Ordinal)), Sample.Line($"[2001:db8::8]:9001 {Sample.Fingerprint}")]);
        Assert.All(report.Bridges, tested => Assert.Equal(TestAnswer.Works, tested.Answer));
    }

    [Fact]
    public async Task The_bridge_program_gets_the_settings_of_the_line()
    {
        _internet.GoodForProgram.Add("192.0.2.1");
        await _internet.TestAsync([Obfs4(1)]);
        Assert.Equal($"cert={Sample.Cert};iat-mode=0", Assert.Single(_internet.ProgramQuestions).Settings);
    }

    /// <summary>The way over Amazon names no front, and only who has its password could ask for more.</summary>
    [Theory]
    [InlineData("sqs.us-east-2.amazonaws.com", TestAnswer.Works)]
    [InlineData("blocked.example", TestAnswer.Silent)]
    public async Task Without_a_front_the_host_itself_has_to_be_there(string certificate, TestAnswer expected)
    {
        var bridge = Sample.Line($"snowflake 192.0.2.3:80 {Sample.Fingerprint} sqsqueue=https://sqs.us-east-2.amazonaws.com/1/queue sqscreds=x");
        _internet.Site("sqs.us-east-2.amazonaws.com", "198.51.100.1", Servers.Website(certificate, ""));
        Assert.Equal(expected, await _internet.TestOneAsync(bridge));
    }

    /// <summary>Google is there in nearly every network. That does not say that it passes requests on to its AMP cache.</summary>
    [Theory]
    [InlineData("HTTP/1.1 200 OK\r\n\r\n", TestAnswer.Works)]
    [InlineData("HTTP/1.1 404 Not Found\r\n\r\n", TestAnswer.Silent)]
    [InlineData("", TestAnswer.Silent)]
    public async Task Behind_an_AMP_cache_it_has_to_have_the_page_of_the_broker(string answer, TestAnswer expected)
    {
        List<string> heads = [], shown = [];
        _internet.Site("www.google.com", "198.51.100.1", Servers.Website("www.google.com", answer, heads, shown));
        var report = await _internet.TestAsync([Sample.Line(Sample.Snowflake()).ViaAmpCache()]);
        Assert.Equal(expected, Assert.Single(report.Bridges).Answer);
        Assert.Equal("www.google.com", Assert.Single(shown));
        Assert.StartsWith("GET /c/s/snowflake-broker.torproject.net/ HTTP/1.1\r\nHost: snowflake--broker-torproject-net.cdn.ampproject.org\r\n", Assert.Single(heads));

        // For another host the same front can still be good.
        Assert.Empty(report.DeadFronts);
    }

    [Fact]
    public async Task A_kind_without_a_test_is_not_asked()
    {
        Assert.Equal(TestAnswer.NotAsked, await _internet.TestOneAsync(Sample.Line(Sample.Dnstt())));
        Assert.Empty(_internet.Contacted);
    }

    [Fact]
    public async Task One_living_front_is_enough_and_the_dead_ones_are_named()
    {
        _internet.Site("b1.example", "198.51.100.1", Servers.Website("b1.example", "HTTP/1.1 200 OK\r\n\r\n"));
        var report = await _internet.TestAsync([Sample.Line(Sample.Snowflake())]);
        Assert.Equal(TestAnswer.Works, Assert.Single(report.Bridges).Answer);
        Assert.Equal("a1.example", Assert.Single(report.DeadFronts));
        Assert.Equal("a1.example", Assert.Single(report.ForPlan().DeadFronts));
    }

    /// <summary>The line works as well as the best way to it, whichever front was asked first.</summary>
    [Fact]
    public void Of_several_fronts_the_fastest_one_counts()
    {
        var bridge = Sample.Line(Sample.Snowflake());
        var notes = new TestNotes([bridge], null);
        foreach (var (contact, milliseconds) in Contact.For(bridge).Zip([500, 40])) notes.Add(new ContactResult(contact, TestAnswer.Works, milliseconds));
        Assert.Equal(new TestedBridge(bridge, TestAnswer.Works, 40), Assert.Single(notes.All));
    }

    /// <summary>In 3.10 some lists had the same few fronts in all lines, and each was contacted many times.</summary>
    [Fact]
    public async Task Each_front_is_contacted_once_even_if_many_bridges_use_it()
    {
        foreach (var front in new[] { "a", "b" }) _internet.Site($"{front}1.example", front == "a" ? "198.51.100.1" : "198.51.100.2", Servers.Website($"{front}1.example", "HTTP/1.1 200 OK\r\n\r\n"));
        var lines = Enumerable.Range(1, 9).Select(number => Sample.Line(Sample.Snowflake().Replace("198.51.100.1:", $"198.51.100.{number}:", StringComparison.Ordinal))).ToList();
        var report = await _internet.TestAsync(lines);
        Assert.All(report.Bridges, tested => Assert.Equal(TestAnswer.Works, tested.Answer));
        Assert.Equal(2, _internet.Contacted.Count);
    }

    /// <summary>The same front can stand before two hosts and pass on only one of them.</summary>
    [Fact]
    public async Task A_front_is_dead_only_if_it_passes_nothing_on()
    {
        _internet.Site("c1.example", "198.51.100.1", TlsSite.Start(TlsSite.For("c1.example"), async visit =>
            await visit.SendAsync((await visit.ReadHeadAsync()).Contains("Host: meek.example\r\n", StringComparison.Ordinal) ? "HTTP/1.1 200 OK\r\n\r\n" : "HTTP/1.1 404 X\r\n\r\n")));
        var report = await _internet.TestAsync([Sample.Line(Sample.Meek()), Sample.Line(Sample.Meek().Replace("meek.example", "gone.example", StringComparison.Ordinal))]);
        Assert.Equal([TestAnswer.Works, TestAnswer.Silent], report.Bridges.Select(tested => tested.Answer));
        Assert.Empty(report.DeadFronts);
    }

    [Fact]
    public async Task Nothing_at_home_is_ever_contacted()
    {
        _internet.Name("site3.example", "192.168.1.1").Name("site4.example", "::ffff:10.0.0.1", "127.0.0.1", "fe80::1");
        BridgeLine[] bridges =
        [
            Sample.Line(Sample.Obfs4().Replace("192.0.2.1", "192.168.1.1", StringComparison.Ordinal)),
            Sample.Line($"10.0.0.1:9001 {Sample.Fingerprint}"),
            Sample.Line(Sample.WebTunnel(1).Replace("site1.example", "192.168.1.1", StringComparison.Ordinal)),
            Sample.Line(Sample.WebTunnel(2) + " addr=127.0.0.1:443"),
        ];
        var report = await _internet.TestAsync([.. bridges, WebTunnel(3), WebTunnel(4)]);

        Assert.Empty(_internet.Contacted);

        // Who names a device at home says nothing about the kind. A name can also be a lie of the censor, then the bridge is dead here.
        Assert.Equal([TestAnswer.NotAsked, TestAnswer.NotAsked, TestAnswer.NotAsked, TestAnswer.NotAsked, TestAnswer.Silent, TestAnswer.Silent], report.Bridges.Select(tested => tested.Answer));
    }

    [Fact]
    public async Task Of_a_name_with_several_addresses_only_those_in_the_internet_are_tried_in_turn()
    {
        _internet.Name("site1.example", "2001:db8::5", "192.168.1.1", "198.51.100.9", "198.51.100.1");
        _internet.Server("198.51.100.1", Servers.Website("site1.example", Servers.Switching));
        Assert.Equal(TestAnswer.Works, await _internet.TestOneAsync(WebTunnel(1)));
        Assert.Equal(["198.51.100.9", "198.51.100.1"], _internet.Contacted.Select(place => place.Address.ToString()));
    }

    [Fact]
    public async Task While_the_tunnel_makes_up_addresses_a_name_says_nothing()
    {
        _internet.Name("site1.example", "198.18.0.7").Name("a1.example", "fd6f:6e69:6f6e::7").Name("b1.example", "198.18.0.8");
        var report = await _internet.TestAsync([WebTunnel(1), Sample.Line(Sample.Snowflake())]);
        Assert.All(report.Bridges, tested => Assert.Equal(TestAnswer.NotAsked, tested.Answer));
        Assert.True(report.HasNamesInTunnel);
        Assert.Empty(report.DeadFronts);
        Assert.Empty(_internet.Contacted);
    }

    /// <summary>In 3.x up to 80 bridges were contacted before each connect.</summary>
    [Fact]
    public async Task Before_a_connect_only_a_few_are_contacted_and_every_kind_gets_its_share()
    {
        var bridges = Enumerable.Range(1, 60).SelectMany(number => new[] { Obfs4(number), Plain(number), WebTunnel(number) }).ToList();
        foreach (var number in Enumerable.Range(1, 60)) _internet.Name($"site{number}.example", "198.51.100.200");
        var report = await _internet.TestAsync(bridges, TestLimits.BeforeConnect);
        Assert.Equal(BridgeLimits.PerProbe, _internet.Contacted.Count);
        Assert.All(report.Bridges.Where(tested => tested.Answer != TestAnswer.NotAsked).CountBy(tested => tested.Bridge.Transport), kind => Assert.Equal(8, kind.Value));
        Assert.Equal(bridges.Count, report.Bridges.Length);
    }

    [Fact]
    public async Task When_enough_have_answered_nobody_else_is_contacted()
    {
        foreach (var number in Enumerable.Range(1, 24)) _internet.GoodForProgram.Add($"192.0.2.{number}");
        var report = await _internet.TestAsync(Enumerable.Range(1, 24).Select(Obfs4), TestLimits.BeforeConnect);
        Assert.Equal(BridgeLimits.EnoughAnswers, report.Answered.Count());
        Assert.Equal(BridgeLimits.EnoughAnswers, _internet.Contacted.Count);
    }

    [Fact]
    public async Task Never_more_than_eight_are_asked_at_the_same_time()
    {
        foreach (var number in Enumerable.Range(1, 12)) _internet.SilentForProgram.Add($"192.0.2.{number}");
        var test = _internet.Tester().TestAsync(Enumerable.Range(1, 12).Select(Obfs4), TestLimits.EveryOne, null, Cancel);
        await Patience.UntilAsync(() => _internet.Contacted.Count >= 8);
        await Task.Delay(100, Cancel);
        Assert.Equal(8, _internet.Contacted.Count);

        _internet.Time.Advance(TestLimits.EveryOne.TimeForOne);
        await Patience.UntilAsync(() => _internet.Contacted.Count == 12);
        Assert.All((await _internet.Time.RunUntilAsync(test)).Bridges, tested => Assert.Equal(TestAnswer.Silent, tested.Answer));
    }

    /// <summary>The first ones work. When the time is up the others are still waiting, and nobody knows anything about them.</summary>
    [Fact]
    public async Task What_was_found_before_the_time_was_up_is_kept_74()
    {
        foreach (var number in Enumerable.Range(1, 3)) _internet.GoodForProgram.Add($"192.0.2.{number}");
        foreach (var number in Enumerable.Range(4, 20)) _internet.SilentForProgram.Add($"192.0.2.{number}");
        var limits = new TestLimits(24, 10, TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(5));
        var test = _internet.Tester().TestAsync(Enumerable.Range(1, 23).Select(Obfs4), limits, null, Cancel);
        await Patience.UntilAsync(() => _internet.Contacted.Count >= 10);
        _internet.Time.Advance(limits.Time);
        var report = await test.InTimeAsync();

        Assert.Equal(["192.0.2.1", "192.0.2.2", "192.0.2.3"], report.Answered.Select(bridge => bridge.Host).Order());
        Assert.Equal(20, report.Bridges.Count(tested => tested.Answer == TestAnswer.NotAsked));
        Assert.DoesNotContain(report.Bridges, tested => tested.Answer == TestAnswer.Silent);
    }

    /// <summary>The user waits for the connection meanwhile (3.9). Eight at a time would need 15 seconds for all of them.</summary>
    [Fact]
    public async Task Before_a_connect_the_test_ends_after_12_seconds()
    {
        foreach (var number in Enumerable.Range(1, 24)) _internet.SilentForProgram.Add($"192.0.2.{number}");
        var test = _internet.Tester().TestAsync(Enumerable.Range(1, 24).Select(Obfs4), TestLimits.BeforeConnect, null, Cancel);
        foreach (var round in new[] { 1, 2 })
        {
            await Patience.UntilAsync(() => _internet.Contacted.Count == 8 * round);
            _internet.Time.Advance(TimeSpan.FromSeconds(5));
        }

        await Patience.UntilAsync(() => _internet.Contacted.Count == 24);
        Assert.False(test.IsCompleted);
        _internet.Time.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(16, (await test.InTimeAsync()).Asked);
    }

    /// <summary>Before a connect somebody waits for it, after a click on "Start scan" they watch and want to know.</summary>
    [Theory]
    [InlineData(false, 5)]
    [InlineData(true, 10)]
    public async Task One_bridge_has_5_seconds_before_a_connect_and_10_after_a_click(bool isScan, int seconds)
    {
        _internet.SilentForProgram.Add("192.0.2.1");
        List<TestedBridge> told = [];
        var test = _internet.Tester().TestAsync([Obfs4(1)], isScan ? TestLimits.Search : TestLimits.BeforeConnect, told.Add, Cancel);
        await Patience.UntilAsync(() => _internet.Contacted.Count == 1);

        _internet.Time.Advance(TimeSpan.FromSeconds(seconds - 1));
        await Task.Delay(50, Cancel);
        Assert.Empty(told);

        _internet.Time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(TestAnswer.Silent, Assert.Single((await test.InTimeAsync()).Bridges).Answer);
    }

    /// <summary>One dead front says nothing about the bridge while nobody knows what the other one does.</summary>
    [Fact]
    public async Task A_bridge_with_a_front_that_was_not_asked_to_the_end_is_not_silent_74()
    {
        _internet.Site("b1.example", "198.51.100.2", Servers.Silent());
        List<TestedBridge> told = [];
        var test = _internet.Tester().TestAsync([Sample.Line(Sample.Snowflake())], new TestLimits(24, 10, TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(5)), told.Add, Cancel);
        await Patience.UntilAsync(() => _internet.Contacted.Any(place => place.Address.Equals(IPAddress.Parse("198.51.100.2"))));
        _internet.Time.Advance(TimeSpan.FromSeconds(4));
        Assert.Equal(TestAnswer.NotAsked, Assert.Single((await test.InTimeAsync()).Bridges).Answer);
        Assert.Empty(told);
    }

    [Fact]
    public async Task The_fastest_front_counts()
    {
        var mayAnswer = new TaskCompletionSource();
        _internet.Site("a1.example", "198.51.100.1", Servers.Website("a1.example", "HTTP/1.1 200 OK\r\n\r\n"));
        _internet.Site("b1.example", "198.51.100.2", TlsSite.Start(TlsSite.For("b1.example"), async visit =>
        {
            await visit.ReadHeadAsync();
            await mayAnswer.Task;
            await visit.SendAsync("HTTP/1.1 200 OK\r\n\r\n");
        }));
        List<TestedBridge> told = [];
        var test = _internet.Tester().TestAsync([Sample.Line(Sample.Snowflake())], TestLimits.EveryOne, told.Add, Cancel);
        await Patience.UntilAsync(() => told.Count > 0);
        _internet.Time.Advance(TimeSpan.FromSeconds(3));
        mayAnswer.SetResult();
        Assert.Equal(0, Assert.Single((await test.InTimeAsync()).Bridges).Milliseconds);
    }

    /// <summary>
    /// Its front answers in many networks that let no UDP out. Then a try would wait 90 seconds for nothing, so it has to
    /// look silent, and the front itself is not dead.
    /// </summary>
    [Fact]
    public async Task Snowflake_does_not_work_where_no_UDP_gets_out()
    {
        _internet.LetsUdpOut = false;
        _internet.Site("a1.example", "198.51.100.1", Servers.Website("a1.example", "HTTP/1.1 200 OK\r\n\r\n"));
        _internet.Site("c1.example", "198.51.100.3", Servers.Website("c1.example", "HTTP/1.1 200 OK\r\n\r\n"));
        var report = await _internet.TestAsync([Sample.Line(Sample.Snowflake()), Sample.Line(Sample.Meek())]);
        Assert.Equal([TestAnswer.Silent, TestAnswer.Works], report.Bridges.Select(tested => tested.Answer));
        Assert.Equal([Transport.Snowflake], report.ForPlan().Silent);
        Assert.Empty(report.DeadFronts);
        Assert.Equal(["stun:stun1.example:3478"], Assert.Single(_internet.StunQuestions));
    }

    /// <summary>Nobody has asked for Snowflake then, or there is nobody to ask.</summary>
    [Fact]
    public async Task Without_a_Snowflake_line_that_names_STUN_servers_nobody_is_asked_for_UDP()
    {
        _internet.LetsUdpOut = false;
        _internet.Site("a1.example", "198.51.100.1", Servers.Website("a1.example", "HTTP/1.1 200 OK\r\n\r\n"));
        var bridge = Sample.Line(Sample.Snowflake().Replace(" ice=stun:stun1.example:3478", "", StringComparison.Ordinal));
        Assert.Equal([TestAnswer.Works, TestAnswer.Silent], (await _internet.TestAsync([bridge, Obfs4(1)])).Bridges.Select(tested => tested.Answer));
        Assert.Empty(_internet.StunQuestions);
    }

    [Fact]
    public async Task A_slow_bridge_holds_up_only_itself()
    {
        _internet.SilentForProgram.Add("192.0.2.1");
        _internet.GoodForProgram.Add("192.0.2.2");
        List<TestedBridge> told = [];
        var test = _internet.Tester().TestAsync([Obfs4(1), Obfs4(2)], TestLimits.EveryOne, told.Add, Cancel);
        await Patience.UntilAsync(() => told.Count > 0);
        Assert.Equal((Obfs4(2), TestAnswer.Works), (told[0].Bridge, told[0].Answer));
        Assert.False(test.IsCompleted);

        // A little less than the limit for one.
        _internet.Time.Advance(TestLimits.EveryOne.TimeForOne - TimeSpan.FromSeconds(0.1));
        Assert.Single(told);
        await _internet.Time.RunUntilAsync(test, 1);
        Assert.Equal((Obfs4(1), TestAnswer.Silent), (told[1].Bridge, told[1].Answer));
    }

    [Fact]
    public async Task Each_bridge_is_told_once()
    {
        foreach (var front in new[] { "a", "b" }) _internet.Site($"{front}1.example", front == "a" ? "198.51.100.1" : "198.51.100.2", Servers.Website($"{front}1.example", "HTTP/1.1 200 OK\r\n\r\n"));
        List<TestedBridge> told = [];
        var report = await _internet.TestAsync([Sample.Line(Sample.Snowflake()), Obfs4(1), Obfs4(1)], tell: told.Add);
        Assert.Equal([Transport.Obfs4, Transport.Snowflake], told.Select(tested => tested.Bridge.Transport).Order());
        Assert.Equal(2, report.Bridges.Length);
    }

    /// <summary>Nobody waits for the connection then, and a slow bridge is better than none.</summary>
    [Fact]
    public async Task A_test_that_the_user_has_started_gives_every_bridge_ten_seconds()
    {
        _internet.SilentForProgram.Add("192.0.2.1");
        var test = _internet.Tester().TestAsync([Obfs4(1)], TestLimits.EveryOne, null, Cancel);
        await Patience.UntilAsync(() => !_internet.Contacted.IsEmpty);
        _internet.Time.Advance(TimeSpan.FromSeconds(9));
        await Task.Delay(50, Cancel);
        Assert.False(test.IsCompleted);
        _internet.Time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(TestAnswer.Silent, Assert.Single((await test.InTimeAsync()).Bridges).Answer);
    }

    [Fact]
    public async Task Only_the_user_cancels_a_test()
    {
        _internet.SilentForProgram.Add("192.0.2.1");
        using var stop = new CancellationTokenSource();
        var test = _internet.Tester().TestAsync([Obfs4(1)], TestLimits.EveryOne, null, stop.Token);
        await Patience.UntilAsync(() => !_internet.Contacted.IsEmpty);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => test.InTimeAsync());
    }

    [Fact]
    public async Task Without_obfs4_no_program_is_started_and_else_only_one()
    {
        await _internet.TestAsync([Plain(1), WebTunnel(1)]);
        Assert.Equal(0, _internet.ProgramStarts);
        await _internet.TestAsync([Obfs4(1), Obfs4(2)]);
        Assert.Equal(1, _internet.ProgramStarts);
    }

    /// <summary>On Linux a question for a name cannot be called back, and it can take half a minute.</summary>
    [Fact]
    public async Task A_name_that_is_never_found_does_not_hold_up_the_test_65()
    {
        _internet.NeverFound.Add("site1.example");
        Assert.Equal(TestAnswer.Silent, await _internet.TestOneAsync(WebTunnel(1)).InTimeAsync());
    }

    [Fact]
    public async Task The_log_has_only_numbers_81()
    {
        _internet.GoodForProgram.Add("192.0.2.1");
        await _internet.TestAsync([Obfs4(1), Obfs4(2), Sample.Line(Sample.Snowflake())]);
        Assert.Equal("Bridge test: Obfs4 1 of 2, Snowflake 0 of 1 answered", Assert.Single(_internet.Log));
    }

    private static BridgeLine Obfs4(int number) => Sample.Line(Sample.Obfs4(number));

    private static BridgeLine WebTunnel(int number) => Sample.Line(Sample.WebTunnel(number));

    private static BridgeLine Plain(int number) => Sample.Line(Sample.Plain(number));

    private async Task AllKindsAre(Func<LocalService> server)
    {
        _internet.SilentForProgram.Add("192.0.2.2");
        _internet.Site("site1.example", "198.51.100.1", server());
        _internet.Site("a1.example", "198.51.100.2", server());
        _internet.Site("b1.example", "198.51.100.3", server());
        _internet.Site("c1.example", "198.51.100.4", server());
        _internet.Server("203.0.113.1", server());
        var report = await _internet.TestAsync([WebTunnel(1), Plain(1), Sample.Line(Sample.Snowflake()), Sample.Line(Sample.Meek())]);
        Assert.Equal(5, _internet.Contacted.Count);
        Assert.All(report.Bridges, tested => Assert.Equal((TestAnswer.Silent, (int?)null), (tested.Answer, tested.Milliseconds)));
        Assert.Equal(["a1.example", "b1.example", "c1.example"], report.DeadFronts.Order());
    }
}
