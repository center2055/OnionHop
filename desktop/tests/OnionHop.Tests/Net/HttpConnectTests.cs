using System.Text;
using OnionHop.Core.Net;
using OnionHop.Tests.FakeTorTests;

namespace OnionHop.Tests.Net;

public sealed class HttpConnectTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    /// <summary>Without the brackets nobody knows where the address ends and the port begins.</summary>
    [Theory]
    [InlineData("2001:db8::1", "CONNECT [2001:db8::1]:443 HTTP/1.1")]
    [InlineData("site.example", "CONNECT site.example:443 HTTP/1.1")]
    public async Task The_proxy_is_asked_for_an_address_of_the_newer_kind_in_brackets(string host, string expected)
    {
        var asked = "";
        await using var proxy = new LocalService(async (app, over) =>
        {
            var bytes = new byte[1024];
            asked = Encoding.ASCII.GetString(bytes, 0, await app.ReadAsync(bytes, over));
            await app.WriteAsync("HTTP/1.1 200 OK\r\n\r\n"u8.ToArray(), over);
        });
        await using var app = await FakeSocks.ConnectAsync(proxy.EndPoint, Cancel);
        await HttpConnect.ConnectAsync(app, new Destination(host, 443), null, null, Cancel);
        Assert.StartsWith($"{expected}\r\n", asked);
    }

    [Theory]
    [InlineData("HTTP/1.1 200")]
    [InlineData("HTTP/1.0 200 Connection established\r\nX: 403")]
    public async Task What_Tor_takes_for_a_yes_is_one(string answer)
    {
        await using var proxy = Saying($"{answer}\r\n\r\nx");
        await using var app = await FakeSocks.ConnectAsync(proxy.EndPoint, Cancel);
        await HttpConnect.ConnectAsync(app, new Destination("site.example", 443), null, null, Cancel);
        Assert.Equal('x', app.ReadByte());
    }

    [Theory]
    [InlineData("HTTP/1.1 403 Forbidden", "The proxy answers 403")]
    [InlineData("HTTP/1.1 502 200 OK", "The proxy answers 502")]
    [InlineData("SSH-2.0 somebody else", "The proxy answers something else")]
    [InlineData("200", "The proxy answers something else")]
    public async Task Only_200_is_a_yes(string answer, string problem)
    {
        await using var proxy = Saying($"{answer}\r\n\r\n");
        await using var app = await FakeSocks.ConnectAsync(proxy.EndPoint, Cancel);
        var error = await Assert.ThrowsAsync<IOException>(() => HttpConnect.ConnectAsync(app, new Destination("site.example", 443), null, null, Cancel));
        Assert.Equal(problem, error.Message);
    }

    /// <summary>Some other server at this port would fill the memory.</summary>
    [Fact]
    public async Task An_answer_without_an_end_is_no_answer()
    {
        await using var proxy = new LocalService(async (app, over) =>
        {
            try
            {
                while (true) await app.WriteAsync("HTTP/1.1 200 OK "u8.ToArray(), over);
            }
            catch (IOException)
            {
                // Nobody listens any more, as it should be.
            }
        });
        await using var app = await FakeSocks.ConnectAsync(proxy.EndPoint, Cancel);
        var error = await Assert.ThrowsAsync<IOException>(() => HttpConnect.ConnectAsync(app, new Destination("site.example", 443), null, null, Cancel).WaitAsync(FakeTorLab.Patience, Cancel));
        Assert.Equal("The proxy answers without an end", error.Message);
    }

    private static LocalService Saying(string answer) => new(async (app, over) =>
    {
        await app.ReadAtLeastAsync(new byte[1024], 1, throwOnEndOfStream: false, over);
        await app.WriteAsync(Encoding.ASCII.GetBytes(answer), over);
    });
}
