using OnionHop.Core.Net;

namespace OnionHop.Tests.Net;

/// <summary>What a server says that is no good SOCKS5 server. The good ones are in the tests of those who use it.</summary>
public sealed class Socks5Tests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    /// <summary>Another program can have the port of Tor. What it sends must not count as a connection.</summary>
    [Theory]
    [InlineData((byte)4, (byte)5)]
    [InlineData((byte)5, (byte)4)]
    [InlineData((byte)72, (byte)84)]
    public async Task Another_language_is_no_yes(byte greeting, byte answer)
    {
        await using var server = new LocalService(async (app, over) =>
        {
            await app.WriteAsync((byte[])[greeting, 0, answer, 0, 0, 1, 0, 0, 0, 0, 0, 0], over);
            await Task.Delay(Timeout.Infinite, over);
        });
        await using var app = await FakeSocks.ConnectAsync(server.EndPoint, Cancel);
        await Assert.ThrowsAsync<SocksException>(() => Socks5.ConnectAsync(app, new Destination("site.example", 443), null, Cancel));
    }

    /// <summary>Somebody has set the proxy without its login. That has to be said, and not that the bridges are dead (#88).</summary>
    [Fact]
    public async Task A_proxy_that_wants_a_login_which_nobody_has_set_is_told_apart()
    {
        await using var proxy = new FakeSocks(_ => null);
        await using var app = await FakeSocks.ConnectAsync(new(System.Net.IPAddress.Loopback, proxy.Port), Cancel);
        await Assert.ThrowsAsync<LoginRefusedException>(() => Socks5.ConnectAsync(app, new Destination("site.example", 443), null, Cancel));
    }

    /// <summary>In front of the first bytes of the site stands the address that the server used, in one of three kinds.</summary>
    [Theory]
    [InlineData(1, 4)]
    [InlineData(3, 10)]
    [InlineData(4, 16)]
    public async Task The_first_byte_behind_the_answer_is_from_the_site(byte kind, int length)
    {
        await using var server = new LocalService(async (app, over) =>
        {
            byte[] name = kind == 3 ? [(byte)length] : [];
            await app.WriteAsync((byte[])[5, 0, 5, 0, 0, kind, .. name, .. new byte[length + 2], 42], over);
            await Task.Delay(Timeout.Infinite, over);
        });
        await using var app = await FakeSocks.ConnectAsync(server.EndPoint, Cancel);
        await Socks5.ConnectAsync(app, new Destination("site.example", 443), null, Cancel);
        Assert.Equal(42, app.ReadByte());
    }

    /// <summary>Their length has one byte. What is longer would arrive as another login.</summary>
    [Theory]
    [InlineData(255, 255, true)]
    [InlineData(256, 1, false)]
    [InlineData(1, 256, false)]
    public async Task A_login_that_is_too_long_is_not_sent(int user, int password, bool isSent)
    {
        await using var proxy = new FakeSocks(_ => null);
        await using var app = await FakeSocks.ConnectAsync(new(System.Net.IPAddress.Loopback, proxy.Port), Cancel);
        var error = await Assert.ThrowsAnyAsync<IOException>(() => Socks5.ConnectAsync(app, new Destination("site.example", 443), new SocksLogin(new byte[user], new byte[password]), Cancel));
        Assert.Equal(!isSent, error is LoginRefusedException);
        Assert.Equal(isSent ? 1 : 0, proxy.Questions.Count);
    }
}
