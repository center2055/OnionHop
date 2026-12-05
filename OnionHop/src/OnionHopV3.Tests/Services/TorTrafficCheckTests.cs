using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OnionHopV3.Core.Services;
using Xunit;

namespace OnionHopV3.Tests.Services;

public sealed class TorTrafficCheckTests
{
    private static readonly Uri[] Endpoints =
    [
        new("https://a.example"), new("https://b.example"), new("https://c.example"),
        new("https://d.example"), new("https://e.example"), new("https://f.example")
    ];

    [Fact]
    public async Task Passes_as_soon_as_enough_requests_are_answered()
    {
        var calls = 0;
        var result = await TorTrafficCheck.RunAsync(
            (_, _) => { Interlocked.Increment(ref calls); return Task.FromResult(true); },
            Endpoints, requestsPerRound: 3, rounds: 2, requiredSuccesses: 2, TimeSpan.FromSeconds(5), CancellationToken.None);

        Assert.True(result.CarriesTraffic);
        Assert.Equal(3, calls);
        Assert.Equal(3, result.Attempted);
    }

    [Fact]
    public async Task Fails_when_nothing_gets_through_like_in_issue_98()
    {
        // Tor said it was connected, but every request through it timed out.
        var result = await TorTrafficCheck.RunAsync(
            async (_, ct) => { await Task.Delay(Timeout.Infinite, ct); return true; },
            Endpoints, requestsPerRound: 3, rounds: 2, requiredSuccesses: 2, TimeSpan.FromMilliseconds(150), CancellationToken.None);

        Assert.False(result.CarriesTraffic);
        Assert.Equal(0, result.Succeeded);
        Assert.Equal(6, result.Attempted);
    }

    [Fact]
    public async Task Errors_count_as_failed_requests_not_as_a_crash()
    {
        var result = await TorTrafficCheck.RunAsync(
            (_, _) => throw new InvalidOperationException("SOCKS5 connect failed: TTL expired."),
            Endpoints, requestsPerRound: 3, rounds: 2, requiredSuccesses: 2, TimeSpan.FromSeconds(1), CancellationToken.None);

        Assert.False(result.CarriesTraffic);
    }

    [Fact]
    public async Task A_slow_but_working_connection_passes_in_the_second_round()
    {
        // One answer per round, as on a connection where many circuits fail but some work.
        var result = await TorTrafficCheck.RunAsync(
            async (uri, ct) =>
            {
                if (uri.Host is "a.example" or "d.example")
                {
                    return true;
                }

                await Task.Delay(Timeout.Infinite, ct);
                return true;
            },
            Endpoints, requestsPerRound: 3, rounds: 2, requiredSuccesses: 2, TimeSpan.FromMilliseconds(150), CancellationToken.None);

        Assert.True(result.CarriesTraffic);
        Assert.Equal(2, result.Succeeded);
    }

    [Fact]
    public async Task Each_round_asks_different_endpoints()
    {
        var asked = new System.Collections.Concurrent.ConcurrentBag<string>();
        await TorTrafficCheck.RunAsync(
            (uri, _) => { asked.Add(uri.Host); return Task.FromResult(false); },
            Endpoints, requestsPerRound: 3, rounds: 2, requiredSuccesses: 2, TimeSpan.FromSeconds(1), CancellationToken.None);

        Assert.Equal(Endpoints.Select(e => e.Host).Order(), asked.Order());
    }

    [Fact]
    public async Task Cancellation_by_the_user_throws()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => TorTrafficCheck.RunAsync(
            async (_, ct) => { await Task.Delay(Timeout.Infinite, ct); return true; },
            Endpoints, requestsPerRound: 3, rounds: 2, requiredSuccesses: 2, TimeSpan.FromSeconds(30), cts.Token));
    }

    [Fact]
    public void Default_endpoints_are_https_and_distinct()
    {
        Assert.All(TorTrafficCheck.Endpoints, e => Assert.Equal("https", e.Scheme));
        Assert.Equal(TorTrafficCheck.Endpoints.Count, TorTrafficCheck.Endpoints.Select(e => e.Host).Distinct().Count());
        Assert.True(TorTrafficCheck.Endpoints.Count >= TorTrafficCheck.RequestsPerRound * TorTrafficCheck.Rounds);
    }
}
