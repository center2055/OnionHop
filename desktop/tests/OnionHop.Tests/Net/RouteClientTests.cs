using System.Net;
using System.Net.Sockets;
using System.Text;
using OnionHop.Core.Connecting;
using OnionHop.Core.Net;
using OnionHop.Tests.FakeTorTests;

namespace OnionHop.Tests.Net;

public sealed class RouteClientTests
{
    private const string Site = "lists.example";

    private readonly FastClock _time = new();

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private RouteClient Client => new(_time, TlsSite.Trusted);

    [Fact]
    public async Task Through_Tor_the_name_goes_along_as_a_name_and_the_login_too()
    {
        List<string> requests = [];
        await using var site = TlsSite.Page(Site, "hello", requests);
        await using var tor = new FakeSocks(_ => site.EndPoint);

        var answer = await Client.AskAsync(WebWay.ThroughTor.ForLists(tor.Port), new WebQuestion(new Uri($"https://{Site}/a?b=c")), Cancel);

        Assert.Equal("hello", answer.Text);
        var question = Assert.Single(tor.Questions);
        Assert.Equal((Site, 443, true, "onionhop", "lists"), (question.Host, question.Port, question.IsName, Encoding.UTF8.GetString(question.User), Encoding.UTF8.GetString(question.Password)));
        Assert.StartsWith($"GET /a?b=c HTTP/1.1\r\nHost: {Site}\r\n", Assert.Single(requests));
    }

    /// <summary>Otherwise .NET takes the proxy of Windows or of the environment, which can be Tor itself or somebody else's.</summary>
    [Fact]
    public void No_way_ever_uses_the_proxy_of_the_system()
    {
        var proxy = new UpstreamProxy(UpstreamProxyKind.Socks5, "192.0.2.1", 1080, null, null);
        WebWay[] ways = [new WebWay.ThroughTor(9050, "a", "b"), new WebWay.AsBrowser(9050), new WebWay.ThroughProxy(proxy), new WebWay.Direct(), new WebWay.IntoTunnel(_ => true), new WebWay.BehindFront(_ => throw new NotSupportedException())];
        Assert.Equal(ways.Length, typeof(WebWay).GetNestedTypes(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic).Count(type => type.IsSubclassOf(typeof(WebWay))));
        Assert.All(ways, way =>
        {
            using var handler = Client.HandlerFor(way, () => { });
            Assert.False(handler.UseProxy);
            Assert.False(handler.AllowAutoRedirect);
            Assert.False(handler.UseCookies);
            Assert.NotNull(handler.ConnectCallback);

            // A website would see by the ticket that a visit through Tor and one without it are from the same computer.
            Assert.False(handler.SslOptions.AllowTlsResume);
        });
    }

    /// <summary>A real address would lead past Tor, so then the site hears nothing at all.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_check_of_the_tunnel_goes_only_to_addresses_that_the_tunnel_has_made_up(bool isMadeUp)
    {
        var requests = new List<string>();
        await using var site = TlsSite.Page("localhost", "hello", requests);
        var page = Client.AskAsync(new WebWay.IntoTunnel(_ => isMadeUp), new WebQuestion(new Uri($"https://localhost:{site.EndPoint.Port}/")), Cancel);

        if (isMadeUp) Assert.Equal("hello", (await page).Text);
        else Assert.Equal(ReasonCode.TunnelNotCarrying, (await Assert.ThrowsAsync<ReasonException>(() => page)).Reason.Code);
        Assert.Equal(isMadeUp ? 1 : 0, requests.Count);
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData("jane", 2)]
    [InlineData("jane", 0)]
    public async Task Without_Tor_the_proxy_of_the_user_is_the_way(string? user, byte method)
    {
        await using var site = TlsSite.Page(Site, "hello");
        await using var socks = new FakeSocks(_ => site.EndPoint, method);
        var proxy = new UpstreamProxy(UpstreamProxyKind.Socks5, "127.0.0.1", socks.Port, user, user is null ? null : "secret");

        Assert.Equal("hello", (await Client.AskAsync(WebWay.WithoutTor(proxy), new WebQuestion(new Uri($"https://{Site}/")), Cancel)).Text);
        Assert.Equal(method == 2 ? "jane" : "", Encoding.UTF8.GetString(Assert.Single(socks.Questions).User));
    }

    [Theory]
    [InlineData("200 Connection established", "hello")]
    [InlineData("407 Proxy Authentication Required", null)]
    public async Task An_HTTP_proxy_is_asked_with_the_login(string answer, string? expected)
    {
        await using var site = TlsSite.Page(Site, "hello");
        var asked = "";
        await using var service = new LocalService(async (app, over) =>
        {
            var reader = new byte[4096];
            asked = Encoding.ASCII.GetString(reader, 0, await app.ReadAsync(reader, over));
            await app.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {answer}\r\nVia: x\r\n\r\n"), over);
            await using var target = await FakeSocks.ConnectAsync(site.EndPoint, over);
            await FakeSocks.JoinAsync(app, target, over);
        });
        var way = WebWay.WithoutTor(new UpstreamProxy(UpstreamProxyKind.Https, "127.0.0.1", service.EndPoint.Port, "jane", "secret"));

        var page = Client.AskAsync(way, new WebQuestion(new Uri($"https://{Site}/")), Cancel);
        if (expected is null) await Assert.ThrowsAsync<WebFailure>(() => page);
        else Assert.Equal(expected, (await page.InTimeAsync()).Text);
        Assert.Equal($"CONNECT {Site}:443 HTTP/1.1\r\nHost: {Site}:443\r\nProxy-Authorization: Basic amFuZTpzZWNyZXQ=\r\n\r\n", asked);
    }

    [Fact]
    public async Task Directly_it_needs_nobody_in_between()
    {
        await using var site = TlsSite.Page("localhost", "hello");
        var answer = await Client.AskAsync(WebWay.WithoutTor(null), new WebQuestion(new Uri($"https://localhost:{site.EndPoint.Port}/")), Cancel);
        Assert.Equal("hello", answer.Text);
    }

    /// <summary>Many computers have an address of the newer kind that leads nowhere, and the wait for it takes the whole time.</summary>
    [Fact]
    public async Task Of_a_name_the_older_kind_of_address_goes_first()
    {
        await using var site = TlsSite.Page("localhost", "hello");
        using var newer = new TcpListener(IPAddress.IPv6Loopback, site.EndPoint.Port);
        newer.Start();
        await using var connection = await new WebWay.Direct().OpenAsync(new Destination("localhost", site.EndPoint.Port), Cancel);
        await Patience.UntilAsync(() => site.Visits == 1);
        Assert.False(newer.Pending());
    }

    /// <summary>.NET refuses to ask for these with another kind of error, which nobody catches.</summary>
    [Theory]
    [InlineData("0.0.0.0")]
    [InlineData("::")]
    [InlineData(null)]
    public async Task A_name_that_nobody_can_ask_for_is_not_found(string? name) =>
        await Assert.ThrowsAsync<SocketException>(() => NameLookup.FindAsync(Dns.GetHostAddressesAsync, name ?? new string('a', 300), Cancel));

    [Fact]
    public async Task Tor_that_is_gone_is_a_failure_and_no_reason_to_go_another_way()
    {
        List<string> requests = [];
        await using var site = TlsSite.Page("localhost", "hello", requests);
        await using var gone = await LocalService.StoppedAsync();
        var way = new WebWay.ThroughTor(gone.EndPoint.Port, "a", "b");
        Assert.Equal("There is no connection to the site", (await FailsAsync(way, $"https://localhost:{site.EndPoint.Port}/")).Message);
        Assert.Empty(requests);
    }

    /// <summary>Without the login Tor would put this request on the same route as those of the programs.</summary>
    [Fact]
    public async Task A_server_that_wants_no_login_is_not_our_Tor()
    {
        await using var site = TlsSite.Page(Site, "hello");
        await using var other = new FakeSocks(_ => site.EndPoint, method: 0);
        await FailsAsync(new WebWay.ThroughTor(other.Port, "a", "b"), $"https://{Site}/");
        Assert.Empty(other.Questions);
    }

    /// <summary>One is good for another name, one is signed only by itself, and one is from an authority that nobody knows.</summary>
    [Fact]
    public async Task The_certificate_is_always_checked()
    {
        await using var right = TlsSite.Page(Site, "hello");
        await using var wrongName = TlsSite.Page("other.example", "hello");
        await using var selfSigned = TlsSite.Start(TlsSite.SelfSignedFor(Site), visit => visit.ReadHeadAsync());
        await using var tor = new FakeSocks(question => question.Port switch { 1 => wrongName.EndPoint, 2 => selfSigned.EndPoint, _ => right.EndPoint });
        var way = new WebWay.ThroughTor(tor.Port, "a", "b");

        Assert.Equal("hello", (await Client.AskAsync(way, new WebQuestion(new Uri($"https://{Site}/")), Cancel)).Text);
        Assert.Equal("The certificate of the site is wrong", (await FailsAsync(way, $"https://{Site}:1/")).Message);
        Assert.Equal("The certificate of the site is wrong", (await FailsAsync(way, $"https://{Site}:2/")).Message);
        var stranger = await Assert.ThrowsAsync<WebFailure>(() => new RouteClient(_time).AskAsync(way, new WebQuestion(new Uri($"https://{Site}/")), Cancel));
        Assert.Equal("The certificate of the site is wrong", stranger.Message);
        Assert.Equal("The address is not protected by https", (await FailsAsync(way, $"http://{Site}/")).Message);
    }

    /// <summary>A computer without a battery can be years behind, and then every website looks wrong.</summary>
    [Theory]
    [InlineData(Site, -40, -10, true)]
    [InlineData(Site, 10, 40, true)]
    [InlineData("other.example", -40, -10, false)]
    [InlineData("other.example", -1, 30, false)]
    public async Task A_certificate_from_another_time_is_told_apart_from_a_wrong_one(string name, int startsInDays, int endsInDays, bool isDateWrong)
    {
        await using var site = TlsSite.Start(TlsSite.For(name, startsInDays, endsInDays), visit => visit.ReadHeadAsync());
        await using var tor = new FakeSocks(_ => site.EndPoint);
        var failure = await FailsAsync(new WebWay.ThroughTor(tor.Port, "a", "b"), $"https://{Site}/");
        Assert.Equal(("The certificate of the site is wrong", isDateWrong), (failure.Message, failure.IsDateWrong));
    }

    /// <summary>The page of a censor stands in front of many websites, and says nothing about the clock.</summary>
    [Fact]
    public async Task A_certificate_by_somebody_unknown_is_not_from_another_time()
    {
        await using var site = TlsSite.Start(TlsSite.StrangerFor(Site), visit => visit.ReadHeadAsync());
        await using var tor = new FakeSocks(_ => site.EndPoint);
        Assert.False((await FailsAsync(new WebWay.ThroughTor(tor.Port, "a", "b"), $"https://{Site}/")).IsDateWrong);
    }

    /// <summary>Else each failure would leave an open connection until the memory is cleaned.</summary>
    [Fact]
    public async Task After_a_no_of_the_proxy_the_connection_is_closed()
    {
        var hungUp = new TaskCompletionSource();
        await using var proxy = new LocalService(async (app, over) =>
        {
            await app.WriteAsync((byte[])[5, 255], over);
            while (await app.ReadAsync(new byte[64], over) > 0)
            {
            }

            hungUp.SetResult();
        });
        await FailsAsync(new WebWay.ThroughTor(proxy.EndPoint.Port, "a", "b"), $"https://{Site}/");
        await hungUp.Task.InTimeAsync();
    }

    /// <summary>.NET would fetch it by itself, past Tor and without protection.</summary>
    [Fact]
    public async Task A_missing_part_of_a_certificate_is_not_fetched_from_anywhere()
    {
        byte[] issuer = [];
        await using var elsewhere = new LocalService(async (visitor, over) =>
        {
            await visitor.ReadAtLeastAsync(new byte[4096], 1, throwOnEndOfStream: false, over);
            await visitor.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/pkix-cert\r\nContent-Length: {issuer.Length}\r\nConnection: close\r\n\r\n"), over);
            await visitor.WriteAsync(issuer, over);
        });
        var certificate = TlsSite.Incomplete(Site, new Uri($"http://{elsewhere.EndPoint}/{Guid.NewGuid()}.cer"), out issuer);
        await using var site = TlsSite.Start(certificate, async visit =>
        {
            await visit.ReadHeadAsync();
            await visit.SendAsync("HTTP/1.1 200 OK\r\nContent-Length: 0\r\n\r\n");
        });
        await using var tor = new FakeSocks(_ => site.EndPoint);
        Assert.Equal("The certificate of the site is wrong", (await FailsAsync(new WebWay.ThroughTor(tor.Port, "a", "b"), $"https://{Site}/")).Message);
        Assert.Equal(0, elsewhere.Visits);
    }

    [Theory]
    [InlineData("/next", "GET", false, true)]
    [InlineData("https://lists.example/next", "GET", false, true)]
    [InlineData("https://other.example/next", "GET", false, false)]
    [InlineData("https://other.example/next", "GET", true, true)]
    [InlineData("https://lists.example:444/next", "GET", false, false)]
    [InlineData("http://lists.example/next", "GET", true, false)]
    [InlineData("/next", "POST", false, false)]
    [InlineData("//", "GET", true, false)]
    [InlineData("//lists.example:99999/next", "GET", true, false)]
    public async Task A_site_sends_us_on_only_where_that_was_asked_for(string next, string method, bool mayGoElsewhere, bool arrives)
    {
        List<string> requests = [];
        await using var site = TlsSite.Start(TlsSite.For(Site), async visit =>
        {
            var head = await visit.ReadHeadAsync();
            lock (requests) requests.Add(head.Split("\r\n")[0]);
            await visit.SendAsync(head.StartsWith("GET /next", StringComparison.Ordinal) ? "HTTP/1.1 200 OK\r\nContent-Length: 4\r\n\r\nhere" : $"HTTP/1.1 302 Found\r\nLocation: {next}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
        });
        await using var other = TlsSite.Page("other.example", "here");
        await using var tor = new FakeSocks(question => question.Host == Site ? site.EndPoint : other.EndPoint);
        var question = new WebQuestion(new Uri($"https://{Site}/start")) { MayGoElsewhere = mayGoElsewhere, Body = method == "POST" ? new WebBody("text/plain", "secret") : null };

        var answer = Client.AskAsync(new WebWay.ThroughTor(tor.Port, "a", "b"), question, Cancel);
        if (arrives) Assert.Equal("here", (await answer.InTimeAsync()).Text);
        else await Assert.ThrowsAsync<WebFailure>(() => answer);
        Assert.Equal(arrives && next.Contains("other", StringComparison.Ordinal), tor.Questions.Any(asked => asked.Host == "other.example"));
        Assert.Equal(arrives && !next.Contains("other", StringComparison.Ordinal) ? 2 : 1, requests.Count);
    }

    /// <summary>The page of the newest release only sends on to the one with its number. Nobody needs what stands there.</summary>
    [Theory]
    [InlineData("302 Found\r\nLocation: https://other.example/tag/v4", "https://other.example/tag/v4")]
    [InlineData("302 Found\r\nLocation: /tag/v4", "https://lists.example/tag/v4")]
    [InlineData("200 OK", null)]
    [InlineData("404 Not Found", null)]
    public async Task Whoever_only_wants_to_know_where_it_goes_does_not_go_there(string answer, string? place)
    {
        await using var site = TlsSite.Start(TlsSite.For(Site), async visit =>
        {
            await visit.ReadHeadAsync();
            await visit.SendAsync($"HTTP/1.1 {answer}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
        });
        await using var tor = new FakeSocks(_ => site.EndPoint);

        var asked = Client.AskAsync(new WebWay.ThroughTor(tor.Port, "a", "b"), new WebQuestion(new Uri($"https://{Site}/latest")) { WantsOnlyThePlace = true }, Cancel);

        if (place is null) await Assert.ThrowsAsync<WebFailure>(() => asked);
        else Assert.Equal(place, (await asked).Text);
        Assert.Single(tor.Questions);
    }

    [Fact]
    public async Task A_site_that_sends_us_in_circles_is_left()
    {
        var visits = 0;
        await using var site = TlsSite.Start(TlsSite.For(Site), async visit =>
        {
            await visit.ReadHeadAsync();
            Interlocked.Increment(ref visits);
            await visit.SendAsync("HTTP/1.1 302 Found\r\nLocation: /\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
        });
        await using var tor = new FakeSocks(_ => site.EndPoint);
        Assert.Equal("The site sends us in circles", (await FailsAsync(new WebWay.ThroughTor(tor.Port, "a", "b"), $"https://{Site}/")).Message);
        Assert.Equal(6, visits);
    }

    [Theory]
    [InlineData(100, true)]
    [InlineData(101, false)]
    public async Task An_answer_may_not_be_longer_than_allowed(int length, bool isFine)
    {
        await using var site = TlsSite.Page(Site, new string('x', length));
        await using var tor = new FakeSocks(_ => site.EndPoint);
        var answer = Client.AskAsync(new WebWay.ThroughTor(tor.Port, "a", "b"), new WebQuestion(new Uri($"https://{Site}/")) { MostBytes = 100 }, Cancel);
        if (isFine) Assert.Equal(length, (await answer.InTimeAsync()).Text.Length);
        else Assert.Equal("The answer is too long", (await Assert.ThrowsAsync<WebFailure>(() => answer)).Message);
    }

    /// <summary>The limit is for everything together. A site that sends one byte from time to time does not get around it.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("HTTP/1.1 200 OK\r\nContent-Length: 100\r\n\r\nabc")]
    public async Task A_slow_site_is_a_failure_and_no_cancel_65(string begin)
    {
        var isAsked = new TaskCompletionSource();
        await using var site = TlsSite.Start(TlsSite.For(Site), async visit =>
        {
            await visit.ReadHeadAsync();
            await visit.SendAsync(begin);
            isAsked.SetResult();
            await visit.Stream.ReadExactlyAsync(new byte[1]);
        });
        await using var tor = new FakeSocks(_ => site.EndPoint);
        var answer = Client.AskAsync(new WebWay.ThroughTor(tor.Port, "a", "b"), new WebQuestion(new Uri($"https://{Site}/")) { Limit = TimeSpan.FromSeconds(20) }, Cancel);
        await isAsked.Task.InTimeAsync();
        _time.Advance(TimeSpan.FromSeconds(19));
        Assert.False(answer.IsCompleted);
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal("It took too long", (await Assert.ThrowsAsync<WebFailure>(() => answer.InTimeAsync())).Message);
    }

    [Fact]
    public async Task Only_the_caller_cancels_65()
    {
        await using var silent = new LocalService(LocalService.SilentAsync);
        using var stop = new CancellationTokenSource();
        var answer = Client.AskAsync(new WebWay.ThroughTor(silent.EndPoint.Port, "a", "b"), new WebQuestion(new Uri($"https://{Site}/")), stop.Token);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => answer.InTimeAsync());
    }

    /// <summary>With "charset" behind the type the bridge service refuses the question.</summary>
    [Fact]
    public async Task A_question_with_a_body_has_exactly_the_type_that_was_named()
    {
        var head = "";
        var body = new byte[17];
        await using var site = TlsSite.Start(TlsSite.For(Site), async visit =>
        {
            head = await visit.ReadHeadAsync();
            await visit.Stream.ReadExactlyAsync(body);
            await visit.SendAsync("HTTP/1.1 200 OK\r\nDate: Thu, 24 Dec 2026 18:00:00 GMT\r\nAge: 600\r\nContent-Length: 2\r\n\r\n{}");
        });
        await using var tor = new FakeSocks(_ => site.EndPoint);
        var question = new WebQuestion(new Uri($"https://{Site}/")) { Body = new WebBody("application/vnd.api+json", """{"country": "ir"}""") };
        var answer = await Client.AskAsync(new WebWay.ThroughTor(tor.Port, "a", "b"), question, Cancel);

        Assert.StartsWith("POST / HTTP/1.1\r\n", head);
        Assert.Contains("\r\nContent-Type: application/vnd.api+json\r\n", head);
        Assert.Equal("""{"country": "ir"}""", Encoding.UTF8.GetString(body));

        // The date stood in a cache for ten minutes.
        Assert.Equal(new DateTimeOffset(2026, 12, 24, 18, 10, 0, TimeSpan.Zero), answer.AsOf);
    }

    [Theory]
    [InlineData(404)]
    [InlineData(500)]
    [InlineData(204)]
    public async Task Everything_but_a_good_answer_is_a_failure(int status)
    {
        await using var site = TlsSite.Start(TlsSite.For(Site), async visit =>
        {
            await visit.ReadHeadAsync();
            await visit.SendAsync($"HTTP/1.1 {status} X\r\nContent-Length: 0\r\n\r\n");
        });
        await using var tor = new FakeSocks(_ => site.EndPoint);
        var failure = await FailsAsync(new WebWay.ThroughTor(tor.Port, "a", "b"), $"https://{Site}/");

        // Only the first one says that asking again is of no use.
        Assert.Equal(($"The answer has the status {status}", status == 404), (failure.Message, failure.IsNotThere));
    }

    [Fact]
    public void A_way_does_not_show_its_login() => Assert.DoesNotContain("secret", $"{new WebWay.ThroughTor(1, "secret", "secret")} {new WebWay.ThroughProxy(new UpstreamProxy(UpstreamProxyKind.Https, "secret", 1, "secret", "secret"))}");

    private Task<WebFailure> FailsAsync(WebWay way, string address) => Assert.ThrowsAsync<WebFailure>(() => Client.AskAsync(way, new WebQuestion(new Uri(address)), Cancel).InTimeAsync());
}
