using System.Net;
using OnionHop.Core.Connecting;
using OnionHop.Core.Net;

namespace OnionHop.Tests.Net;

/// <summary>The address of the user without Tor, for the card on Home.</summary>
public sealed class OwnAddressTests
{
    private readonly List<(WebWay Way, string Site)> _asked = [];

    [Fact]
    public async Task The_next_server_is_asked_when_one_does_not_answer_or_says_something_else()
    {
        var address = await FindAsync(site => site switch
        {
            "api.ipify.org" => throw new WebFailure("It took too long"),
            "checkip.amazonaws.com" => "<html>Please sign in to the network of this hotel</html>",
            _ => "192.0.2.44\n",
        });

        Assert.Equal(IPAddress.Parse("192.0.2.44"), address);
        Assert.Equal(["api.ipify.org", "checkip.amazonaws.com", "icanhazip.com"], _asked.Select(question => question.Site));
    }

    /// <summary>The provider sees the names. One of Tor would tell what somebody is about to do.</summary>
    [Fact]
    public async Task No_server_of_Tor_is_asked_without_Tor()
    {
        Assert.Null(await FindAsync(_ => throw new WebFailure("There is no connection to the site")));

        Assert.Equal(4, _asked.Count);
        Assert.DoesNotContain(_asked, question => question.Site.Contains("torproject", StringComparison.Ordinal));
        Assert.All(_asked, question => Assert.IsType<WebWay.Direct>(question.Way));
    }

    [Fact]
    public async Task The_proxy_of_the_user_is_not_left_out()
    {
        var proxy = new UpstreamProxy(UpstreamProxyKind.Socks5, "192.0.2.1", 1080, null, null);

        await FindAsync(_ => "192.0.2.1", proxy);

        Assert.Equal(new WebWay.ThroughProxy(proxy), Assert.Single(_asked).Way);
    }

    [Fact]
    public async Task Nobody_is_asked_any_more_when_nobody_wants_to_know()
    {
        using var stop = new CancellationTokenSource();
        var looking = OwnAddress.FindAsync(
            async (way, question, cancel) =>
            {
                _asked.Add((way, question.Address.Host));
                await Task.Delay(Timeout.Infinite, cancel);
                return new WebAnswer("", null);
            },
            null,
            stop.Token);

        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => looking);
        Assert.Single(_asked);
    }

    private Task<IPAddress?> FindAsync(Func<string, string> says, UpstreamProxy? proxy = null) => OwnAddress.FindAsync(
        async (way, question, _) =>
        {
            _asked.Add((way, question.Address.Host));
            await Task.Yield();
            return new WebAnswer(says(question.Address.Host), null);
        },
        proxy,
        TestContext.Current.CancellationToken);
}
