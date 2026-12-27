using System.Net;
using System.Text.Json;

namespace OnionHop.App.Home;

/// <summary>
/// Asks a server which address it sees. Only after a click of the user, because without Tor the answer is their own address
/// and the server learns that somebody asks.
/// </summary>
/// <param name="web">Opens the way to the internet, through Tor at this port or without it.</param>
/// <param name="time">For the time limit.</param>
internal sealed class AddressLookup(Func<int?, HttpMessageHandler> web, TimeProvider time)
{
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);

    /// <summary>Those of 3.x. The first one that answers is enough.</summary>
    private static readonly IReadOnlyList<Uri> Servers = [new("https://check.torproject.org/api/ip"), new("https://api.ipify.org"), new("https://icanhazip.com")];

    /// <summary>Null: no server has answered with an address.</summary>
    /// <param name="torPort">Null: without Tor.</param>
    /// <param name="cancel">Nobody wants to know it any more.</param>
    public async Task<string?> FindAsync(int? torPort, CancellationToken cancel)
    {
        using var client = new HttpClient(web(torPort)) { Timeout = Timeout.InfiniteTimeSpan, MaxResponseContentBufferSize = 4096 };
        foreach (var server in Servers)
        {
            using var limit = new CancellationTokenSource(Patience, time);
            using var both = CancellationTokenSource.CreateLinkedTokenSource(limit.Token, cancel);
            try
            {
                if (AddressIn(await client.GetStringAsync(server, both.Token)) is { } address) return address;
            }
            catch (Exception error) when (error is HttpRequestException or OperationCanceledException)
            {
                // Some exits are blocked by some servers. The next server knows it too. Not when Tor itself is gone.
                cancel.ThrowIfCancellationRequested();
            }
        }

        return null;
    }

    /// <summary>A page of a hotel that wants a password answers too, so only a real address counts.</summary>
    internal static string? AddressIn(string answer)
    {
        var text = answer.Trim();
        if (text.StartsWith('{'))
        {
            try
            {
                using var json = JsonDocument.Parse(text);
                text = json.RootElement.TryGetProperty("IP", out var ip) && ip.ValueKind == JsonValueKind.String ? ip.GetString()! : "";
            }
            catch (JsonException)
            {
                return null;
            }
        }

        return text.Contains('.') || text.Contains(':') ? IPAddress.TryParse(text, out var address) ? address.ToString() : null : null;
    }
}
