using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace OnionHopV3.Core.Services;

/// <summary>
/// Whether a connected Tor really carries traffic. Tor can finish bootstrapping on a network that lets
/// almost none of its circuits through: in #98 Tor reported 100 % over a guard that failed nearly every
/// circuit, every request through it timed out, and Smart Connect still counted the attempt as working
/// and kept leading with it. A few small HTTPS requests through the SOCKS port tell the two apart.
/// Any HTTP answer counts, whatever its status code: it proves bytes went through Tor and came back.
/// </summary>
internal static class TorTrafficCheck
{
    /// <summary>Small, widely reachable endpoints; each round uses different ones.</summary>
    internal static readonly IReadOnlyList<Uri> Endpoints =
    [
        new("https://check.torproject.org/api/ip"),
        new("https://api.ipify.org"),
        new("https://checkip.amazonaws.com"),
        new("https://icanhazip.com"),
        new("https://www.torproject.org/"),
        new("https://ifconfig.me/ip")
    ];

    internal const int RequestsPerRound = 3;
    internal const int Rounds = 2;
    internal const int RequiredSuccesses = 2;

    // Long enough for Tor to retry a stalled stream on a fresh circuit two or three times (it gives a
    // stream 10 to 15 s per circuit), so a slow but working connection such as Snowflake still passes.
    internal static readonly TimeSpan RoundBudget = TimeSpan.FromSeconds(25);

    internal sealed record Result(bool CarriesTraffic, int Succeeded, int Attempted, TimeSpan Elapsed);

    /// <summary>Runs the check through a SOCKS5 proxy on 127.0.0.1.</summary>
    public static async Task<Result> RunThroughSocksAsync(int socksPort, CancellationToken token)
    {
        using var client = Socks5HttpClient.Create("127.0.0.1", socksPort, Timeout.InfiniteTimeSpan);
        return await RunAsync(
            async (uri, ct) =>
            {
                using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                return true;
            },
            Endpoints,
            RequestsPerRound,
            Rounds,
            RequiredSuccesses,
            RoundBudget,
            token).ConfigureAwait(false);
    }

    /// <summary>
    /// Up to <paramref name="rounds"/> rounds of <paramref name="requestsPerRound"/> requests side by side,
    /// each round limited to <paramref name="roundBudget"/>. Passes as soon as <paramref name="requiredSuccesses"/>
    /// requests have been answered in total. A request that throws or runs out of time counts as failed;
    /// only cancellation of <paramref name="token"/> throws.
    /// </summary>
    internal static async Task<Result> RunAsync(
        Func<Uri, CancellationToken, Task<bool>> request,
        IReadOnlyList<Uri> endpoints,
        int requestsPerRound,
        int rounds,
        int requiredSuccesses,
        TimeSpan roundBudget,
        CancellationToken token)
    {
        if (endpoints.Count == 0 || requestsPerRound <= 0 || rounds <= 0)
        {
            return new Result(true, 0, 0, TimeSpan.Zero);
        }

        var clock = Stopwatch.StartNew();
        var succeeded = 0;
        var attempted = 0;
        var next = 0;

        for (var round = 0; round < rounds; round++)
        {
            using var roundCts = CancellationTokenSource.CreateLinkedTokenSource(token);
            roundCts.CancelAfter(roundBudget);

            var pending = new List<Task<bool>>();
            for (var i = 0; i < requestsPerRound; i++)
            {
                var uri = endpoints[next++ % endpoints.Count];
                pending.Add(TryRequestAsync(request, uri, roundCts.Token));
                attempted++;
            }

            while (pending.Count > 0)
            {
                var finished = await Task.WhenAny(pending).ConfigureAwait(false);
                pending.Remove(finished);
                token.ThrowIfCancellationRequested();
                if (await finished.ConfigureAwait(false))
                {
                    succeeded++;
                }

                if (succeeded >= requiredSuccesses)
                {
                    roundCts.Cancel();
                    await Task.WhenAll(pending).ConfigureAwait(false);
                    return new Result(true, succeeded, attempted, clock.Elapsed);
                }
            }
        }

        token.ThrowIfCancellationRequested();
        return new Result(false, succeeded, attempted, clock.Elapsed);
    }

    private static async Task<bool> TryRequestAsync(Func<Uri, CancellationToken, Task<bool>> request, Uri uri, CancellationToken token)
    {
        try
        {
            return await request(uri, token).ConfigureAwait(false);
        }
        catch
        {
            return false;
        }
    }
}
