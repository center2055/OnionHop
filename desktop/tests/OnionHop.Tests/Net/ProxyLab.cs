using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using FakeTor;
using FakeTor.Scripts;
using OnionHop.Core.Net;
using OnionHop.Tests.FakeTorTests;

namespace OnionHop.Tests.Net;

/// <summary>The HTTP proxy in front of a FakeTor, behind which example.org is a website on this computer.</summary>
internal sealed class ProxyLab : IAsyncDisposable
{
    /// <summary>A name that no DNS server knows. Whoever opens it has left the name to Tor.</summary>
    public const string Onion = "exampleexampleexampleexampleexampleexampleexampleexample.onion";

    /// <summary>No DNS server knows this one either. Browsers open it at once, and most other names first with HTTPS.</summary>
    public const string Page = "page.invalid";

    private readonly FakeTorLab _lab = new();
    private readonly ScriptedSite _site;

    public ProxyLab(Func<Visitor, Task>? site = null, Func<IPAddress, bool>? mayConnect = null, IPAddress? listenOn = null, bool mayGoHome = false, int places = Places.ForThisComputer)
    {
        _site = new ScriptedSite(site ?? AnswerAsync);
        Tor = _lab.Start(Script);
        Proxy = new LocalHttpProxy([new IPEndPoint(listenOn ?? IPAddress.Loopback, 0)], Tor.SocksPort.Port, mayConnect ?? (_ => true), Time, Log.Enqueue, mayGoHome ? ConnectAtHomeAsync : null, places);
    }

    public FastClock Time { get; } = new();

    public FakeTorProcess Tor { get; private set; }

    public LocalHttpProxy Proxy { get; }

    public ConcurrentQueue<string> Log { get; } = new();

    /// <summary>Where the proxy went past Tor. Every device at home is the same website here.</summary>
    public ConcurrentQueue<string> AtHome { get; } = new();

    public IPEndPoint Address => Proxy.ListensOn[0];

    private TorScript Script => ReadyScripts.GoodDirectStart.With(
        new TorSite("example.org") { Server = _site.EndPoint },
        new TorSite(Onion) { Server = _site.EndPoint },
        new TorSite(Page) { Server = _site.EndPoint },
        new TorSite("slow.example") { Fails = "TIMEOUT" });

    /// <summary>Asks for one page and hangs up.</summary>
    public async Task<string> AskAsync(string request)
    {
        using var app = await Visitor.CallAsync(Address);
        await app.SendAsync(request);
        return await app.ReadToEndAsync();
    }

    /// <summary>A new Tor on the same port.</summary>
    public void StartTorAgain(int port) => Tor = _lab.Start($"DataDirectory {_lab.DataDirectory}\nControlPort auto\nSocksPort {port}\n", Script);

    public async ValueTask DisposeAsync()
    {
        await Proxy.DisposeAsync().AsTask().WaitAsync(FakeTorLab.Patience);
        await _lab.DisposeAsync();
        await _site.DisposeAsync();
    }

    private Task<NetworkStream> ConnectAtHomeAsync(IPEndPoint device, CancellationToken cancel)
    {
        AtHome.Enqueue($"{device}");
        return HomeNetwork.ConnectAsync(_site.EndPoint, cancel);
    }

    private static async Task AnswerAsync(Visitor visitor)
    {
        var head = await visitor.ReadHeadAsync();
        await visitor.SendAsync($"HTTP/1.1 200 OK\r\nContent-Length: {head.Length}\r\n\r\n{head}");
    }
}
