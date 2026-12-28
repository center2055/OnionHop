using System.Net.Sockets;

namespace OnionHop.Tests.Net;

/// <summary>The server that stands behind many tests.</summary>
public sealed class LocalServiceTests
{
    /// <summary>
    /// Windows reports such a caller as an error of the listener. When the server took that for its own end, the next caller
    /// waited for good, and the whole suite with him, because the clock of that test stood still too.
    /// </summary>
    [Fact]
    public async Task Callers_that_hang_up_before_it_is_their_turn_do_not_end_it()
    {
        await using var service = new LocalService(async (visitor, over) => await visitor.WriteAsync("x"u8.ToArray(), over));
        for (var i = 0; i < 100; i++)
        {
            // Without a word of goodbye, as the system does it for a connect that was given up.
            using var caller = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { LingerState = new LingerOption(true, 0) };
            await caller.ConnectAsync(service.EndPoint, TestContext.Current.CancellationToken);
        }

        using var app = await Visitor.CallAsync(service.EndPoint);
        Assert.Equal("x", await app.ReadToEndAsync());
    }
}
