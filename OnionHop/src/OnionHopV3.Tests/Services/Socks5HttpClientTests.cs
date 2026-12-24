using System.Net;
using System.Net.Sockets;
using OnionHopV3.Core.Services;
using Xunit;

namespace OnionHopV3.Tests.Services;

/// <summary>
/// The update check reads the newest version from the address GitHub redirects to. A client that follows the
/// redirect loses that address, and nobody would ever hear of a new version.
/// </summary>
public sealed class Socks5HttpClientTests
{
    [Theory]
    [InlineData(false, HttpStatusCode.Found)]
    [InlineData(true, HttpStatusCode.OK)]
    public async Task Redirects_are_only_followed_when_wanted(bool followRedirects, HttpStatusCode expected)
    {
        using var proxy = new TcpListener(IPAddress.Loopback, 0);
        proxy.Start();
        var serving = ServeAsync(proxy);
        using var client = Socks5HttpClient.Create(
            "127.0.0.1", ((IPEndPoint)proxy.LocalEndpoint).Port, TimeSpan.FromSeconds(20), followRedirects);

        using var response = await client.GetAsync("http://example.com/latest");

        Assert.Equal(expected, response.StatusCode);
        Assert.Equal(followRedirects ? null : "http://example.com/v3.14", response.Headers.Location?.OriginalString);
        proxy.Stop();
        await serving;
    }

    // A SOCKS proxy that answers the web request itself: /latest redirects, everything else is a page.
    private static async Task ServeAsync(TcpListener proxy)
    {
        try
        {
            while (true)
            {
                using var connection = await proxy.AcceptTcpClientAsync();
                var stream = connection.GetStream();
                var buffer = new byte[256];
                await stream.ReadExactlyAsync(buffer.AsMemory(0, 3));
                await stream.WriteAsync(new byte[] { 5, 0 });
                await stream.ReadExactlyAsync(buffer.AsMemory(0, 5));
                await stream.ReadExactlyAsync(buffer.AsMemory(0, buffer[4] + 2));
                await stream.WriteAsync(new byte[] { 5, 0, 0, 1, 0, 0, 0, 0, 0, 0 });

                using var reader = new StreamReader(stream);
                var request = await reader.ReadLineAsync();
                while (!string.IsNullOrEmpty(await reader.ReadLineAsync()))
                {
                }

                var answer = request!.StartsWith("GET /latest ", StringComparison.Ordinal)
                    ? "302 Found\r\nLocation: http://example.com/v3.14"
                    : "200 OK";
                await stream.WriteAsync(System.Text.Encoding.ASCII.GetBytes(
                    $"HTTP/1.1 {answer}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"));
            }
        }
        catch (SocketException)
        {
            // Stopped by the test.
        }
    }
}
