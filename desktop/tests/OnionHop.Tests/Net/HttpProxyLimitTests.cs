using System.Net;
using System.Net.Sockets;
using OnionHop.Core.Net;
using OnionHop.Tests.FakeTorTests;

namespace OnionHop.Tests.Net;

/// <summary>What the HTTP proxy does not pass on, and what broken or hostile programs can do to it.</summary>
public sealed class HttpProxyLimitTests
{
    /// <summary>A request to an own address would come back here, and Tor cannot reach the others.</summary>
    [Theory]
    [InlineData("localhost")]
    [InlineData("printer.LOCALHOST.")]
    [InlineData("printer.local")]
    [InlineData("printer.lan")]
    [InlineData("printer.home.arpa")]
    [InlineData("printer")]
    [InlineData("127.0.0.1")]
    [InlineData("127.0.0.1.")]
    [InlineData("127.1")]
    [InlineData("0x7f000001")]
    [InlineData("0.0.0.0")]
    [InlineData("10.0.0.1")]
    [InlineData("172.16.0.1")]
    [InlineData("192.168.1.1")]
    [InlineData("169.254.1.1")]
    [InlineData("100.64.0.1")]
    [InlineData("[::1]")]
    [InlineData("[::1%1]")]
    [InlineData("[::127.0.0.1]")]
    [InlineData("[::]")]
    [InlineData("[::ffff:192.168.1.1]")]
    [InlineData("[fe80::1]")]
    [InlineData("[fd00::1]")]
    public async Task Own_addresses_and_those_at_home_are_refused(string host)
    {
        await using var lab = new ProxyLab();

        Assert.StartsWith("HTTP/1.1 403 ", await lab.AskAsync($"CONNECT {host}:{lab.Address.Port} HTTP/1.1\r\n\r\n"), StringComparison.Ordinal);
        Assert.StartsWith("HTTP/1.1 403 ", await lab.AskAsync($"GET http://{host}:{lab.Address.Port}/ HTTP/1.1\r\n\r\n"), StringComparison.Ordinal);
        Assert.Empty(lab.Tor.Requests);
    }

    /// <summary>Otherwise the proxy would ask itself, and that again, until nothing is left.</summary>
    [Fact]
    public async Task Whoever_opens_the_proxy_like_a_website_gets_an_explanation()
    {
        await using var lab = new ProxyLab();

        var page = await lab.AskAsync($"GET / HTTP/1.1\r\nHost: {lab.Address}\r\n\r\n");

        Assert.StartsWith("HTTP/1.1 400 ", page, StringComparison.Ordinal);
        Assert.Contains("not a website", page, StringComparison.Ordinal);
        Assert.Empty(lab.Tor.Requests);
    }

    /// <summary>Each of them can mean one thing here and another one at the site.</summary>
    [Theory]
    [InlineData("hello\r\n\r\n")]
    [InlineData("GET http://example.org/\r\n\r\n")]
    [InlineData("GET http://example.org/ HTTP/2.0\r\n\r\n")]
    [InlineData("GET  http://example.org/ HTTP/1.1\r\n\r\n")]
    [InlineData("GET https://example.org/ HTTP/1.1\r\n\r\n")]
    [InlineData("GET http:/// HTTP/1.1\r\n\r\n")]
    [InlineData("GET http://exam\u00e4ple.org/ HTTP/1.1\r\n\r\n")]
    [InlineData("GET http://example.org:0/ HTTP/1.1\r\n\r\n")]
    [InlineData("GET http://example.org:65536/ HTTP/1.1\r\n\r\n")]
    [InlineData("GET http://example.org:+80/ HTTP/1.1\r\n\r\n")]
    [InlineData("GET http://example.org/ HTTP/1.1\r\nA: 1\nB: 2\r\n\r\n")]
    [InlineData("GET http://example.org/ HTTP/1.1\r\nA: 1\r\n folded\r\n\r\n")]
    [InlineData("GET http://example.org/ HTTP/1.1\r\nContent-Length : 5\r\n\r\n")]
    [InlineData("GET http://example.org/ HTTP/1.1\r\nno colon\r\n\r\n")]
    [InlineData("POST http://example.org/ HTTP/1.1\r\nContent-Length: -1\r\n\r\n")]
    [InlineData("POST http://example.org/ HTTP/1.1\r\nContent-Length: 5\r\nContent-Length: 6\r\n\r\n")]
    [InlineData("POST http://example.org/ HTTP/1.1\r\nContent-Length: 5\r\nTransfer-Encoding: chunked\r\n\r\n")]
    [InlineData("POST http://example.org/ HTTP/1.1\r\nTransfer-Encoding: chunked, gzip\r\n\r\n")]
    [InlineData("CONNECT example.org:x HTTP/1.1\r\n\r\n")]
    [InlineData("CONNECT [example.org]:443 HTTP/1.1\r\n\r\n")]
    [InlineData("CONNECT [::1 HTTP/1.1\r\n\r\n")]
    [InlineData("CONNECT /etc HTTP/1.1\r\n\r\n")]
    public async Task What_is_not_clear_is_refused(string request)
    {
        await using var lab = new ProxyLab();

        Assert.StartsWith("HTTP/1.1 400 ", await lab.AskAsync(request), StringComparison.Ordinal);
        Assert.Empty(lab.Tor.Requests);
        Assert.Empty(lab.Log);
    }

    /// <summary>A program can name any header here. If it could take out the length, the site would read a second request in the body.</summary>
    [Fact]
    public async Task The_length_of_the_body_always_reaches_the_site()
    {
        await using var lab = new ProxyLab();

        var answer = await lab.AskAsync("POST http://example.org/ HTTP/1.1\r\nConnection: Content-Length\r\nContent-Length: 2\r\n\r\nab");

        Assert.Contains("\r\nContent-Length: 2\r\n", answer.Split("\r\n\r\n", 2)[1], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("xyz\r\n")]
    [InlineData("-1\r\n")]
    [InlineData("FFFFFFFFFFFFFFFFFFFF\r\n")]
    [InlineData("\r\n")]
    public async Task A_broken_chunk_ends_the_connection(string chunk)
    {
        await using var lab = new ProxyLab(async visitor => await visitor.ReadToEndAsync());

        Assert.Empty(await lab.AskAsync($"POST http://example.org/ HTTP/1.1\r\nTransfer-Encoding: chunked\r\n\r\n{chunk}"));
    }

    [Fact]
    public async Task A_head_without_end_is_refused()
    {
        await using var lab = new ProxyLab();

        var answer = await lab.AskAsync($"GET http://example.org/ HTTP/1.1\r\nCookie: {new string('a', 90_000)}");

        Assert.StartsWith("HTTP/1.1 431 ", answer, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Many_cookies_are_no_problem()
    {
        await using var lab = new ProxyLab();

        var answer = await lab.AskAsync($"GET http://example.org/ HTTP/1.1\r\nCookie: {new string('a', 60_000)}\r\n\r\n");

        Assert.StartsWith("HTTP/1.1 200 ", answer, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Who_does_not_finish_the_request_in_time_is_sent_away()
    {
        await using var lab = new ProxyLab();
        using var app = await Visitor.CallAsync(lab.Address);
        await app.SendAsync("GET http://example.org/ HTTP/1.1\r\n");

        var answer = await lab.Time.RunUntilAsync(app.ReadToEndAsync());

        Assert.StartsWith("HTTP/1.1 408 ", answer, StringComparison.Ordinal);
        Assert.InRange(lab.Time.Passed, LocalHttpProxy.TimeForHead, 3 * LocalHttpProxy.TimeForHead);
    }

    [Fact]
    public async Task When_Tor_says_nothing_the_program_gets_an_answer_all_the_same()
    {
        await using var mute = new ScriptedSite(async tor => await tor.ReadToEndAsync());
        var time = new FastClock();
        await using var proxy = new LocalHttpProxy([new IPEndPoint(IPAddress.Loopback, 0)], mute.EndPoint.Port, _ => true, time, _ => { });
        using var app = await Visitor.CallAsync(proxy.ListensOn[0]);
        await app.SendAsync("GET http://example.org/ HTTP/1.1\r\n\r\n");

        Assert.StartsWith("HTTP/1.1 504 ", await time.RunUntilAsync(app.ReadToEndAsync()), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Who_does_not_hang_up_after_the_error_page_is_cut_off()
    {
        await using var lab = new ProxyLab();
        using var app = await Visitor.CallAsync(lab.Address);
        await app.SendAsync("nonsense\r\n\r\n");
        Assert.StartsWith("HTTP/1.1 400 ", await app.ReadToEndAsync(), StringComparison.Ordinal);

        await lab.Time.RunUntilAsync(UntilCutOffAsync());

        async Task UntilCutOffAsync()
        {
            try
            {
                while (true)
                {
                    await app.SendAsync("more");
                    await Task.Delay(10, TestContext.Current.CancellationToken);
                }
            }
            catch (IOException)
            {
                // Nobody is there any more.
            }
        }
    }

    /// <summary>People post these pages when they ask for help, so no page and no line in the log says where they wanted to go.</summary>
    [Theory]
    [InlineData("CONNECT example.net:443 HTTP/1.1\r\n\r\n", "502", "example.net")]
    [InlineData("GET http://slow.example/secret HTTP/1.1\r\n\r\n", "504", "slow.example")]
    [InlineData("CONNECT 192.168.1.1:80 HTTP/1.1\r\n\r\n", "403", "192.168")]
    public async Task An_error_page_does_not_name_the_site(string request, string code, string site)
    {
        await using var lab = new ProxyLab();

        var page = await lab.AskAsync(request);

        Assert.StartsWith($"HTTP/1.1 {code} ", page, StringComparison.Ordinal);
        Assert.DoesNotContain(site, page, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", page, StringComparison.Ordinal);
        Assert.Empty(lab.Log);
    }

    [Fact]
    public async Task Without_Tor_nothing_goes_out_another_way()
    {
        await using var lab = new ProxyLab();
        await lab.Tor.DisposeAsync();

        Assert.StartsWith("HTTP/1.1 503 ", await lab.AskAsync("CONNECT example.org:443 HTTP/1.1\r\n\r\n"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_device_that_may_not_connect_gets_no_answer()
    {
        await using var lab = new ProxyLab(mayConnect: _ => false);
        using var app = await Visitor.CallAsync(lab.Address);

        await Assert.ThrowsAnyAsync<IOException>(async () =>
        {
            await app.SendAsync("CONNECT example.org:443 HTTP/1.1\r\n\r\n");
            Assert.Empty(await app.ReadToEndAsync());
            throw new EndOfStreamException();
        });

        Assert.Empty(lab.Tor.Requests);
    }

    /// <summary>The one too many is closed at once, and the others stay.</summary>
    [Fact]
    public async Task When_all_places_are_taken_nobody_else_comes_in()
    {
        await using var lab = new ProxyLab(places: 2);
        using var first = await Visitor.CallAsync(lab.Address);
        using var second = await Visitor.CallAsync(lab.Address);

        using (var oneMore = await Visitor.CallAsync(lab.Address)) Assert.Empty(await oneMore.ReadToEndAsync());

        await first.SendAsync("GET http://example.org/ HTTP/1.0\r\n\r\n");
        Assert.StartsWith("HTTP/1.1 200 ", await first.ReadToEndAsync(), StringComparison.Ordinal);
    }

    /// <summary>Even if the site does not notice that they are gone, as with a page that waits for news.</summary>
    [Fact]
    public async Task Programs_that_hang_up_give_their_places_back()
    {
        var news = new TaskCompletionSource();
        await using var lab = new ProxyLab(_ => news.Task, places: 2);
        try
        {
            Assert.True(await OpenAsync());
            Assert.True(await OpenAsync());
            Assert.False(await OpenAsync());

            await lab.Time.RunUntilAsync(UntilThereIsAPlaceAsync());
        }
        finally
        {
            news.SetResult();
        }

        async Task<bool> OpenAsync()
        {
            try
            {
                using var app = await Visitor.CallAsync(lab.Address);
                await app.SendAsync("CONNECT example.org:443 HTTP/1.1\r\n\r\n");
                return (await app.ReadHeadAsync()).StartsWith("HTTP/1.1 200 ", StringComparison.Ordinal);
            }
            catch (IOException)
            {
                return false;
            }
        }

        async Task UntilThereIsAPlaceAsync()
        {
            while (!await OpenAsync()) await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task Its_end_closes_everything_and_frees_the_port()
    {
        await using var lab = new ProxyLab(async visitor => await visitor.ReadToEndAsync());
        using var idle = await Visitor.CallAsync(lab.Address);
        using var busy = await Visitor.CallAsync(lab.Address);
        await busy.SendAsync("CONNECT example.org:443 HTTP/1.1\r\n\r\n");
        await busy.ReadHeadAsync();

        await lab.Proxy.DisposeAsync().AsTask().WaitAsync(FakeTorLab.Patience, TestContext.Current.CancellationToken);

        using var next = new TcpListener(lab.Address);
        next.Start();
    }

    /// <summary>The caller goes on without it then: SOCKS still works (#28).</summary>
    [Fact]
    public async Task A_port_in_use_is_said_at_once_and_keeps_no_other_port()
    {
        await using var lab = new ProxyLab();
        var free = new IPEndPoint(IPAddress.Loopback, FakeTorLab.FreePort());

        Assert.Throws<SocketException>(() => new LocalHttpProxy([free, lab.Address], 9050, _ => true, TimeProvider.System, _ => { }));

        using var next = new TcpListener(free);
        next.Start();
    }

    /// <summary>
    /// Windows gives one program the port on this computer and another one the same port on all addresses, if the second
    /// does not object. With sharing on, the browser would then talk to the other program.
    /// </summary>
    [Fact]
    public void A_port_that_another_program_has_only_here_is_in_use_too()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The rules of other systems are different.");
        using var other = new TcpListener(IPAddress.Loopback, 0);
        other.Start();
        var everywhere = new IPEndPoint(IPAddress.Any, ((IPEndPoint)other.LocalEndpoint).Port);
        using (var careless = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp)) careless.Bind(everywhere);

        Assert.Throws<SocketException>(() => new LocalHttpProxy([everywhere], 9050, _ => true, TimeProvider.System, _ => { }));
    }
}
