using System.Net;
using System.Net.Sockets;
using OnionHop.Core.Connecting;
using OnionHop.Tests.FakeTorTests;
using OnionHop.Tests.Net;

namespace OnionHop.Tests.Connecting;

/// <summary>"No internet" is only said if nobody at all answers (#43).</summary>
public sealed class InternetTestTests
{
    private static readonly IPEndPoint Unreachable = new(IPAddress.Broadcast, 443);

    private readonly FastClock _time = new();

    [Fact]
    public async Task One_answer_among_many_is_enough() // (#43)
    {
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();

        Assert.True(await AnybodyAsync(Unreachable, (IPEndPoint)server.LocalEndpoint, Unreachable));
    }

    /// <summary>Whoever refuses has been reached.</summary>
    [Fact]
    public async Task A_refusal_is_an_answer()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows asks a closed port again for two seconds. The next test uses that.");
        Assert.True(await AnybodyAsync(Closed));
    }

    [Fact]
    public async Task Who_does_not_answer_in_three_seconds_does_not_count()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Other systems know at once that a port is closed.");
        var answers = AnybodyAsync(Closed);
        _time.Advance(TimeSpan.FromSeconds(3));

        Assert.False(await answers.InTimeAsync());
    }

    [Fact]
    public async Task Without_a_way_out_nobody_answers() => Assert.False(await AnybodyAsync(Unreachable, Unreachable));

    /// <summary>Past it nothing gets out there, so all would look dead, and the network would see whom OnionHop asks (#88).</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Whoever_has_a_proxy_is_asked_through_it(bool leadsOut)
    {
        await using var site = new LocalService((_, _) => Task.CompletedTask);
        await using var proxy = new FakeSocks(_ => leadsOut ? site.EndPoint : null, method: 0);

        Assert.Equal(leadsOut, await AnybodyAsync(new UpstreamProxy(UpstreamProxyKind.Socks5, "127.0.0.1", proxy.Port, null, null), Closed));
        Assert.Equal("127.0.0.1", Assert.Single(proxy.Questions).Host);
    }

    /// <summary>A computer on the way that refuses is an answer from the internet. A proxy that refuses is none.</summary>
    [Fact]
    public async Task A_proxy_that_is_gone_is_no_answer()
    {
        var answers = AnybodyAsync(new UpstreamProxy(UpstreamProxyKind.Socks5, "127.0.0.1", Closed.Port, null, null), Closed);
        _time.Advance(TimeSpan.FromSeconds(3));

        Assert.False(await answers.InTimeAsync());
    }

    [Fact]
    public async Task A_cancel_is_no_answer()
    {
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new InternetTest([Unreachable], _time).AnybodyAnswersAsync(proxy: null, cancel.Token));
    }

    /// <summary>One company alone can be blocked, and some networks have only one of the two kinds of addresses.</summary>
    [Fact]
    public void Several_companies_are_asked_on_both_kinds_of_addresses() // (#43)
    {
        Assert.True(InternetTest.Addresses.Count(address => address.AddressFamily == AddressFamily.InterNetwork) >= 3);
        Assert.True(InternetTest.Addresses.Count(address => address.AddressFamily == AddressFamily.InterNetworkV6) >= 2);
    }

    private static IPEndPoint Closed => new(IPAddress.Loopback, FakeTorLab.FreePort());

    private Task<bool> AnybodyAsync(params IPEndPoint[] addresses) => AnybodyAsync(proxy: null, addresses);

    private Task<bool> AnybodyAsync(UpstreamProxy? proxy, params IPEndPoint[] addresses) =>
        new InternetTest(addresses, _time).AnybodyAnswersAsync(proxy, TestContext.Current.CancellationToken).InTimeAsync();
}
