using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using OnionHop.Core.Net;

namespace OnionHop.Core.Bridges.Testing;

/// <summary>
/// Whether UDP gets out of this network. Snowflake finds its helpers with STUN servers and talks to them with UDP, so where
/// that is closed it gets nowhere, however well the website in front of it answers.
/// </summary>
/// <param name="mayContact">Normally <see cref="PublicInternet.Holds"/>. A hostile line must not reach into the network at home.</param>
/// <param name="time">For the limit.</param>
internal sealed class UdpCheck(Func<IPAddress, bool> mayContact, TimeProvider time)
{
    /// <summary>Some of them are always gone, and one answer is enough.</summary>
    private const int MostServers = 8;

    private const int UsualPort = 3478;

    /// <summary>A packet can get lost, so it is sent once in each pause.</summary>
    private const int Tries = 3;

    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(1);

    /// <param name="servers">As in a Snowflake line, such as stun:stun.example:3478.</param>
    /// <param name="cancel">Nobody wants to know any more.</param>
    public async Task<bool> AnybodyAnswersAsync(IReadOnlyList<string> servers, CancellationToken cancel)
    {
        using var late = new CancellationTokenSource(Pause * Tries, time);
        using var over = CancellationTokenSource.CreateLinkedTokenSource(cancel, late.Token);
        var asked = servers.Take(MostServers).Select(server => AnswersAsync(server, over.Token)).ToList();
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

    /// <summary>Never fails.</summary>
    private async Task<bool> AnswersAsync(string server, CancellationToken cancel)
    {
        try
        {
            var place = Destination.Parse(server.Split(':', 2) is [_, var rest] ? rest.Split('?')[0] : server, UsualPort);
            var addresses = place.Address is { } known ? [known] : await NameLookup.FindAsync(Dns.GetHostAddressesAsync, place.Host, cancel).ConfigureAwait(false);
            if (addresses.FirstOrDefault(mayContact) is not { } address) return false;

            using var socket = new Socket(address.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
            await socket.ConnectAsync(address, place.Port, cancel).ConfigureAwait(false);
            var question = Question();
            var answer = AnswerAsync(socket, question, cancel);
            while (!answer.IsCompleted)
            {
                await socket.SendAsync(question, cancel).ConfigureAwait(false);
                await Task.WhenAny(answer, Task.Delay(Pause, time, cancel)).ConfigureAwait(false);
                cancel.ThrowIfCancellationRequested();
            }

            return await answer.ConfigureAwait(false);
        }
        catch (Exception error) when (error is OperationCanceledException or SocketException or RefusedException)
        {
            return false;
        }
    }

    /// <summary>A "binding request" of STUN (RFC 8489): kind, length, a fixed number, and 12 bytes that the answer repeats.</summary>
    private static byte[] Question() => [0, 1, 0, 0, 0x21, 0x12, 0xA4, 0x42, .. RandomNumberGenerator.GetBytes(12)];

    private static async Task<bool> AnswerAsync(Socket socket, byte[] question, CancellationToken cancel)
    {
        var buffer = new byte[1500];
        while (true)
        {
            var length = await socket.ReceiveAsync(buffer, cancel).ConfigureAwait(false);
            if (length >= question.Length && buffer is [1, 1, ..] && buffer.AsSpan(4, 16).SequenceEqual(question.AsSpan(4))) return true;
        }
    }
}
