using System.Net;
using System.Net.Sockets;

namespace OnionHop.Core.Connecting;

/// <summary>
/// Whether anybody in the internet answers. An adapter without a gateway proves nothing, PPPoE has none, and one address
/// alone can be blocked (#43). So those of three companies that have nothing to do with each other are asked, also in
/// networks that have only IPv6, and the first answer is enough. A refusal is an answer too.
/// </summary>
internal sealed class InternetTest(IReadOnlyList<IPEndPoint> addresses, TimeProvider time)
{
    private static readonly TimeSpan TimeForAnswer = TimeSpan.FromSeconds(3);

    public static IReadOnlyList<IPEndPoint> Addresses { get; } =
    [
        new(IPAddress.Parse("1.1.1.1"), 443), new(IPAddress.Parse("8.8.8.8"), 443), new(IPAddress.Parse("9.9.9.9"), 443),
        new(IPAddress.Parse("2606:4700:4700::1111"), 443), new(IPAddress.Parse("2620:fe::fe"), 443),
    ];

    public async Task<bool> AnybodyAnswersAsync(CancellationToken cancel)
    {
        using var late = new CancellationTokenSource(TimeForAnswer, time);
        using var over = CancellationTokenSource.CreateLinkedTokenSource(cancel, late.Token);
        var asked = addresses.Select(address => AnswersAsync(address, over.Token)).ToList();
        var found = false;
        while (asked.Count > 0 && !found)
        {
            var answered = await Task.WhenAny(asked).ConfigureAwait(false);
            asked.Remove(answered);
            found = await answered.ConfigureAwait(false);
        }

        await over.CancelAsync().ConfigureAwait(false);
        await Task.WhenAll(asked).ConfigureAwait(false);
        cancel.ThrowIfCancellationRequested();
        return found;
    }

    private static async Task<bool> AnswersAsync(IPEndPoint address, CancellationToken cancel)
    {
        try
        {
            using var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            await socket.ConnectAsync(address, cancel).ConfigureAwait(false);
            return true;
        }
        catch (SocketException error)
        {
            return error.SocketErrorCode is SocketError.ConnectionRefused or SocketError.ConnectionReset;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
