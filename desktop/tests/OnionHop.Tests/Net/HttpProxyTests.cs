using System.Net;
using System.Text;
using OnionHop.Core.Net;

namespace OnionHop.Tests.Net;

/// <summary>What goes through the HTTP proxy, with a FakeTor behind it.</summary>
public sealed class HttpProxyTests
{
    [Fact]
    public async Task A_page_comes_through_Tor_and_Tor_gets_the_name()
    {
        await using var lab = new ProxyLab();

        var answer = await lab.AskAsync("GET http://example.org/a//b/../c?d=%41#e HTTP/1.1\r\nHost: other.example\r\nAccept: */*\r\n\r\n");

        // The path as the program wrote it, and the name from the address and not from the header.
        Assert.EndsWith("\r\n\r\nGET /a//b/../c?d=%41 HTTP/1.1\r\nHost: example.org\r\nAccept: */*\r\nConnection: close\r\n\r\n", answer, StringComparison.Ordinal);
        var request = Assert.Single(lab.Tor.Requests);
        Assert.Equal(("example.org", 80, null), (request.Host, request.Port, request.User));
        Assert.Empty(lab.Log);
    }

    /// <summary>Old bug: of headers that came twice, such as cookies, only one was left.</summary>
    [Fact]
    public async Task Headers_that_come_twice_stay_in_their_order()
    {
        await using var lab = new ProxyLab();

        var answer = await lab.AskAsync("GET http://example.org/ HTTP/1.1\r\nHost: example.org\r\nCookie: a=1\r\nX-One: x\r\nCookie: b=2\r\ncookie: a=1\r\n\r\n");

        Assert.Contains("\r\nCookie: a=1\r\nX-One: x\r\nCookie: b=2\r\ncookie: a=1\r\n", answer, StringComparison.Ordinal);
    }

    [Fact]
    public async Task What_is_only_for_the_proxy_does_not_reach_the_site()
    {
        await using var lab = new ProxyLab();

        var answer = await lab.AskAsync(
            "GET http://jane:secret@example.org HTTP/1.1\r\nHost: example.org\r\nProxy-Connection: keep-alive\r\nProxy-Authorization: Basic eA==\r\n"
            + "Connection: keep-alive, X-Hop\r\nX-Hop: 1\r\nKeep-Alive: 5\r\nTE: trailers\r\nUpgrade: h2c\r\nX-Stays: 1\r\n\r\n");

        Assert.EndsWith("\r\n\r\nGET / HTTP/1.1\r\nHost: example.org\r\nX-Stays: 1\r\nConnection: close\r\n\r\n", answer, StringComparison.Ordinal);
    }

    /// <summary>Old bug: such uploads were refused.</summary>
    [Fact]
    public async Task An_upload_of_unknown_length_arrives()
    {
        const string body = "5;note=1\r\nhello\r\n1A\r\nabcdefghijklmnopqrstuvwxyz\r\n0\r\nX-Sum: 1\r\n\r\n";
        await using var lab = new ProxyLab(async visitor =>
        {
            var head = await visitor.ReadHeadAsync();
            var received = await visitor.ReadUntilAsync("X-Sum: 1\r\n\r\n");
            await visitor.SendAsync($"HTTP/1.1 200 OK\r\n\r\n{head.Contains("Transfer-Encoding: chunked", StringComparison.Ordinal)} {received}");
        });
        using var app = await Visitor.CallAsync(lab.Address);
        await app.SendAsync("POST http://example.org/ HTTP/1.1\r\nHost: example.org\r\nTransfer-Encoding: chunked\r\n\r\n");

        // Cut at places where no line and no chunk ends.
        foreach (var piece in body.Chunk(7)) await app.SendAsync(new string(piece));

        Assert.Equal($"HTTP/1.1 200 OK\r\n\r\nTrue {body}", await app.ReadToEndAsync());
    }

    [Fact]
    public async Task A_big_upload_arrives_whole_and_the_next_request_goes_nowhere()
    {
        var body = string.Concat(Enumerable.Range(0, 60_000).Select(number => $"{number:D5}"));
        var after = new TaskCompletionSource<string>();
        await using var lab = new ProxyLab(async visitor =>
        {
            await visitor.ReadHeadAsync();
            var received = await visitor.ReadUntilAsync("59999");
            await visitor.SendAsync($"{received == body}\n");
            after.SetResult(await visitor.ReadToEndAsync());
        });
        using var app = await Visitor.CallAsync(lab.Address);
        await app.SendAsync($"PUT http://example.org/ HTTP/1.1\r\nHost: example.org\r\nContent-Length: {body.Length}\r\n\r\n{body}GET http://example.net/ HTTP/1.1\r\n\r\n");
        Assert.Equal("True\n", await app.ReadUntilAsync("\n"));
        app.EndSending();

        // It was for another site, and this one must not learn about it.
        Assert.Empty(await lab.Time.RunUntilAsync(after.Task));
        Assert.Single(lab.Tor.Requests);
    }

    /// <summary>Old bug (#89): when a program had sent everything, the rest of the answer was cut off.</summary>
    [Theory]
    [InlineData("CONNECT example.org:443 HTTP/1.1\r\n\r\n", "HTTP/1.1 200 Connection established\r\n\r\n")]
    [InlineData("GET http://example.org/ HTTP/1.1\r\n\r\n", "")]
    public async Task The_whole_answer_comes_after_the_program_has_sent_everything(string request, string first)
    {
        var programIsDone = new TaskCompletionSource();
        await using var lab = new ProxyLab(async visitor =>
        {
            if (first == "") await visitor.ReadHeadAsync();
            await visitor.SendAsync("the beginning, ");
            await programIsDone.Task;
            await Task.Delay(50);
            await visitor.SendAsync("the middle, ");
            await visitor.SendAsync("the end");
        });
        using var app = await Visitor.CallAsync(lab.Address);
        await app.SendAsync(request);
        Assert.Equal(first + "the beginning, ", await app.ReadUntilAsync("beginning, "));

        app.EndSending();
        programIsDone.SetResult();

        Assert.Equal("the middle, the end", await app.ReadToEndAsync());
    }

    [Fact]
    public async Task A_program_that_is_done_does_not_keep_a_silent_connection_forever()
    {
        var over = new TaskCompletionSource();
        await using var lab = new ProxyLab(async visitor =>
        {
            await visitor.SendAsync("a");
            await visitor.ReadToEndAsync();
            over.SetResult();
        });
        using var app = await Visitor.CallAsync(lab.Address);
        await app.SendAsync("CONNECT example.org:443 HTTP/1.1\r\n\r\n");
        await app.ReadUntilAsync("a");
        app.EndSending();

        await lab.Time.RunUntilAsync(over.Task);

        Assert.InRange(lab.Time.Passed, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(3));
    }

    /// <summary>For example "too large": the site hangs up while the program still sends, and the reason must arrive.</summary>
    [Fact]
    public async Task An_answer_in_the_middle_of_an_upload_arrives()
    {
        await using var lab = new ProxyLab(async visitor =>
        {
            await visitor.ReadHeadAsync();
            await visitor.SendAsync("HTTP/1.1 413 Too Large\r\n\r\n");
            visitor.EndSending();
            await visitor.ReadToEndAsync();
        });
        using var app = await Visitor.CallAsync(lab.Address);
        await app.SendAsync("POST http://example.org/ HTTP/1.1\r\nContent-Length: 1000000000\r\n\r\n");
        await app.SendAsync(new string('x', 100_000));

        Assert.Equal("HTTP/1.1 413 Too Large\r\n\r\n", await app.ReadToEndAsync());
    }

    [Fact]
    public async Task Real_programs_can_use_it()
    {
        await using var lab = new ProxyLab(async visitor =>
        {
            await visitor.ReadHeadAsync();
            var body = await visitor.ReadUntilAsync("0\r\n\r\n");
            await visitor.SendAsync($"HTTP/1.1 200 OK\r\nSet-Cookie: a=1\r\nSet-Cookie: b=2\r\nContent-Length: {body.Length}\r\n\r\n{body}");
        });
        using var web = new HttpClient(new SocketsHttpHandler { Proxy = new WebProxy($"http://{lab.Address}"), UseCookies = false });
        using var question = new HttpRequestMessage(HttpMethod.Post, "http://example.org/") { Content = new StringContent("hello") };
        question.Headers.TransferEncodingChunked = true;

        using var answer = await web.SendAsync(question, TestContext.Current.CancellationToken);

        Assert.Equal(["a=1", "b=2"], answer.Headers.GetValues("Set-Cookie"));
        Assert.Equal("5\r\nhello\r\n0\r\n\r\n", await answer.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>[7, 10]: people have typed the port into their programs.</summary>
    [Fact]
    public async Task The_port_stays_the_same_when_Tor_starts_again()
    {
        const string request = "GET http://example.org/ HTTP/1.0\r\n\r\n";
        await using var lab = new ProxyLab();
        var torPort = lab.Tor.SocksPort.Port;
        await lab.AskAsync(request);

        await lab.Tor.DisposeAsync();
        Assert.StartsWith("HTTP/1.1 503 ", await lab.AskAsync(request), StringComparison.Ordinal);
        lab.StartTorAgain(torPort);

        Assert.StartsWith("HTTP/1.1 200 ", await lab.AskAsync(request), StringComparison.Ordinal);
    }

    /// <summary>Each device gets routes of its own, although Tor sees only this computer (#85, #89).</summary>
    [Fact]
    public async Task Another_device_goes_to_Tor_with_its_own_login()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Elsewhere a port on the network makes the firewall ask the user.");
        var here = LanAddressFinder.ReadCards().Where(card => card.IsUp).SelectMany(card => card.Addresses).FirstOrDefault(address => !IPAddress.IsLoopback(address));
        Assert.SkipWhen(here is null, "This computer is in no network.");
        await using var lab = new ProxyLab(listenOn: here);

        await lab.AskAsync("GET http://example.org/ HTTP/1.0\r\n\r\n");

        Assert.Equal(here!.ToString(), Assert.Single(lab.Tor.Requests).Password);
    }

    [Fact]
    public async Task Tor_keeps_devices_apart_by_their_login()
    {
        await using var lab = new ProxyLab();
        var site = new Destination("example.org", 80);

        foreach (var device in new[] { "192.168.1.20", "192.168.1.30", null })
        {
            using var connection = await TorSocks.ConnectAsync(
                lab.Tor.SocksPort.Port, site, device is null ? null : IPAddress.Parse(device), TestContext.Current.CancellationToken);
        }

        Assert.Equal(["192.168.1.20", "192.168.1.30", null], lab.Tor.Requests.Select(request => request.Password));
    }

    [Theory]
    [InlineData("198.51.100.7:443", "198.51.100.7", 443)]
    [InlineData("[2001:db8::7]:8443", "2001:db8::7", 8443)]
    [InlineData("exampleonionaddress.onion:80", "exampleonionaddress.onion", 80)]
    public async Task Every_kind_of_address_reaches_Tor(string target, string host, int port)
    {
        await using var lab = new ProxyLab();

        await lab.AskAsync($"CONNECT {target} HTTP/1.1\r\n\r\n");

        var request = Assert.Single(lab.Tor.Requests);
        Assert.Equal((host, port), (request.Host, request.Port));
    }

    [Fact]
    public async Task Bytes_that_follow_the_request_at_once_are_not_lost()
    {
        await using var lab = new ProxyLab(async visitor => await visitor.SendAsync(await visitor.ReadUntilAsync("!")));

        Assert.EndsWith("\r\n\r\nhello!", await lab.AskAsync("CONNECT example.org:443 HTTP/1.1\r\n\r\nhello!"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Foreign_letters_in_a_header_are_passed_on_as_they_are()
    {
        await using var lab = new ProxyLab();
        var name = Encoding.Latin1.GetString(Encoding.UTF8.GetBytes("Grüße"));

        Assert.Contains($"\r\nX-Name: {name}\r\n", await lab.AskAsync($"GET http://example.org/ HTTP/1.1\r\nX-Name: {name}\r\n\r\n"), StringComparison.Ordinal);
    }
}
