using System.Net.Sockets;

namespace FakeTor;

/// <summary>
/// Ends a connection so that the last reply arrives. A system throws it away if the socket is closed while there are bytes in it
/// that nobody read, and Tor always reads them.
/// </summary>
internal static class LastWords
{
    /// <summary>Always real time: it is about the network of this computer and not about the script.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(1);

    /// <summary>Says that nothing more comes, and then reads the rest until the other end closes too.</summary>
    public static async Task CloseAsync(Socket socket, Stream unread, CancellationToken cancel)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(Patience);
        try
        {
            socket.Shutdown(SocketShutdown.Send);
            await unread.CopyToAsync(Stream.Null, limit.Token);
        }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
            // The other end is gone already, or it had its time.
        }
    }
}
