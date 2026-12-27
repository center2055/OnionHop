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
}
