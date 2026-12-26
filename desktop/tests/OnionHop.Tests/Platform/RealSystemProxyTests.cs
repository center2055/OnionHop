using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text;
using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Platform.Proxy;
using OnionHop.Tests.Net;

namespace OnionHop.Tests.Platform;

/// <summary>
/// The proxy of the system on real desktops, with real browsers and a FakeTor. Runs only on machines of GitHub that are
/// thrown away afterwards, see .github/workflows/desktop-system-proxy.yml.
/// </summary>
public sealed class RealSystemProxyTests : IAsyncDisposable
{
    private const string FolderOfTheVictim = "ONIONHOP_VICTIM";
    private static readonly LocalPorts Ports = new(9050, 9080, []);

    private readonly string _folder;

    public RealSystemProxyTests()
    {
        Assert.SkipUnless(RealDesktop.IsDisposable, "Changes the proxy of the computer.");
        _folder = Directory.CreateTempSubdirectory("proxy-").FullName;
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    /// <summary>A proxy that leads nowhere would also cut off the program that reports to GitHub.</summary>
    public async ValueTask DisposeAsync()
    {
        await RealDesktop.SetByHandAsync(new ProxyState(null, null, null));
        Directory.Delete(_folder, recursive: true);
    }

    [Theory]
    [InlineData(null, null, null)]
    [InlineData("proxy.example:3128", null, null)]
    [InlineData(null, null, "http://proxy.example/x.pac")]
    [InlineData("proxy.example:3128", "proxy.example:1080", null)]
    public async Task Everything_is_as_before_afterwards(string? http, string? socks, string? autoConfigUrl)
    {
        await RealDesktop.SetByHandAsync(new ProxyState(http, socks, autoConfigUrl));
        var (settings, dns) = (await RealDesktop.SettingsAsync(), RealDesktop.DnsServers());
        using var proxy = SystemProxy.OfThisComputer(_folder, TimeProvider.System);

        // A fresh Windows also searches for a proxy by itself, and says so here.
        var before = await proxy.ReadAsync(Cancel);
        Assert.Equal(new ProxyState(http, socks, autoConfigUrl), before with { AutoConfigUrl = autoConfigUrl });

        foreach (var socksOnly in (bool[])[false, true])
        {
            Assert.Null(await proxy.SetAsync(Ports, socksOnly, Cancel));
            Assert.Equal(new ProxyState(socksOnly ? null : "127.0.0.1:9080", "127.0.0.1:9050", null), await proxy.ReadAsync(Cancel));
            Assert.NotEqual(settings, await RealDesktop.SettingsAsync());
            Assert.Equal(dns, RealDesktop.DnsServers());

            await proxy.RestoreAsync();
            Assert.Equal(settings, await RealDesktop.SettingsAsync());
            Assert.Equal(before, await proxy.ReadAsync(Cancel));
        }

        Assert.Equal(dns, RealDesktop.DnsServers());
    }

    /// <summary>An onion address opens only if the browser leaves the name to Tor.</summary>
    [Theory]
    [InlineData("edge")]
    [InlineData("chrome")]
    [InlineData("firefox")]
    public async Task A_browser_opens_onion_addresses_through_Tor(string browser)
    {
        Assert.SkipWhen(RealBrowser.Find(browser) is null, "It is not installed here.");
        await using var lab = new ProxyLab(visitor => FromBrowserAsync(() => ServePageWithWebSocketsAsync(visitor)));

        await OpenAsync(browser, ProxyLab.Onion, new LocalPorts(lab.Tor.SocksPort.Port, lab.Address.Port, []), socksOnly: false);

        Assert.Contains(ProxyLab.Onion, lab.Tor.Requests.Select(request => request.Host));
        Assert.DoesNotContain(lab.Tor.Requests, request => !request.IsByName);
    }

    /// <summary>
    /// Browsers send WebSockets another way than pages. With a SOCKS entry beside the others, those on Windows looked up the
    /// names themselves.
    /// </summary>
    [Theory]
    [InlineData("edge")]
    [InlineData("chrome")]
    [InlineData("firefox")]
    public async Task WebSockets_go_through_Tor_too(string browser)
    {
        Assert.SkipWhen(RealBrowser.Find(browser) is null, "It is not installed here.");
        var atSocksPort = new ConcurrentQueue<string>();
        await using var socksPort = new ScriptedSite(visitor => FromBrowserAsync(() => NoteNameAsync(visitor, atSocksPort)));
        await using var lab = new ProxyLab(visitor => FromBrowserAsync(() => ServePageWithWebSocketsAsync(visitor)));

        await OpenAsync(browser, ProxyLab.Page, new LocalPorts(socksPort.EndPoint.Port, lab.Address.Port, []), socksOnly: false);

        var throughHttp = lab.Tor.Requests.Select(request => request.Host).ToHashSet();
        Say($"Through HTTP: {string.Join(' ', throughHttp)}. At the SOCKS port: {string.Join(' ', atSocksPort.Distinct())}");
        string[] names = [.. throughHttp, .. atSocksPort];
        Assert.Contains("plain.example", names);
        Assert.Contains("secret.example", names);
    }

    [Theory]
    [InlineData("edge")]
    [InlineData("chrome")]
    [InlineData("firefox")]
    public async Task With_SOCKS_only_the_browser_leaves_names_to_Tor_too(string browser)
    {
        Assert.SkipWhen(RealBrowser.Find(browser) is null, "It is not installed here.");
        Assert.SkipWhen(OperatingSystem.IsWindows() && browser != "firefox", "Looks up names itself: a SOCKS proxy of Windows is one of version 4.");
        var names = new ConcurrentQueue<string>();
        await using var socksPort = new ScriptedSite(visitor => FromBrowserAsync(() => NoteNameAsync(visitor, names)));

        await OpenAsync(browser, ProxyLab.Onion, new LocalPorts(socksPort.EndPoint.Port, null, []), socksOnly: true);

        Say($"At the SOCKS port: {string.Join(' ', names.Distinct())}");
        Assert.Contains(ProxyLab.Onion, names);
    }

    /// <summary>The process is killed, as by the task manager or a power cut. The next start puts everything back.</summary>
    [Fact]
    public async Task A_killed_program_is_cleaned_up_at_the_next_start()
    {
        await RealDesktop.SetByHandAsync(new ProxyState("proxy.example:3128", null, null));
        var settings = await RealDesktop.SettingsAsync();
        var program = Environment.ProcessPath!;
        string[] arguments = ["-noLogo", "-method", $"*{nameof(RealSystemProxyTests)}.{nameof(Victim)}"];
        var start = new ProcessStartInfo(program, Path.GetFileNameWithoutExtension(program) == "dotnet" ? [typeof(RealSystemProxyTests).Assembly.Location, .. arguments] : arguments)
        {
            RedirectStandardOutput = true,
        };
        start.Environment[FolderOfTheVictim] = _folder;
        using (var victim = Process.Start(start)!)
        {
            var limit = TimeSpan.FromMinutes(1);
            await victim.StandardOutput.ReadToEndAsync(Cancel).WaitAsync(limit, Cancel);
            await victim.WaitForExitAsync(Cancel).WaitAsync(limit, Cancel);
        }

        Assert.NotEqual(settings, await RealDesktop.SettingsAsync());
        using var next = SystemProxy.OfThisComputer(_folder, TimeProvider.System);
        await next.RestoreAsync();

        Assert.Equal(settings, await RealDesktop.SettingsAsync());
    }

    /// <summary>Only for the test above, which starts it in a process of its own.</summary>
    [Fact]
    public async Task Victim()
    {
        var folder = Environment.GetEnvironmentVariable(FolderOfTheVictim);
        Assert.SkipWhen(folder is null, "Kills the program that it runs in.");
        await SystemProxy.OfThisComputer(folder!, TimeProvider.System).SetAsync(Ports, socksOnly: false, Cancel);

        Process.GetCurrentProcess().Kill();
    }

    /// <summary>3.x wrote only the readable values of Windows, and nothing about itself.</summary>
    [Fact]
    public async Task What_3x_has_left_is_removed()
    {
        await RealDesktop.SetByHandAsync(new ProxyState("127.0.0.1:9081", "127.0.0.1:9051", null));
        using var proxy = SystemProxy.OfThisComputer(_folder, TimeProvider.System);
        Assert.NotNull((await proxy.ReadAsync(Cancel)).Socks);

        await proxy.RestoreAsync();

        Assert.Equal(new ProxyState(null, null, null), await proxy.ReadAsync(Cancel));
    }

    private static void Say(string text) => TestContext.Current.TestOutputHelper?.WriteLine(text);

    /// <summary>Browsers also open connections that they never use, or end them in the middle.</summary>
    private static async Task FromBrowserAsync(Func<Task> answer)
    {
        try
        {
            await answer();
        }
        catch (Exception error) when (error is IOException or TimeoutException)
        {
            Say($"One connection was not used to the end: {error.GetType().Name}");
        }
    }

    /// <summary>The page takes three seconds, so that the browser has time for its WebSockets.</summary>
    private static async Task ServePageWithWebSocketsAsync(Visitor visitor)
    {
        const string page = "<script>new WebSocket('ws://plain.example/');new WebSocket('wss://secret.example/');</script><img src='/slow'>";
        var head = await visitor.ReadHeadAsync();
        if (head.StartsWith("GET /slow", StringComparison.Ordinal)) await Task.Delay(TimeSpan.FromSeconds(3), Cancel);
        await visitor.SendAsync($"HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nContent-Length: {page.Length}\r\nConnection: close\r\n\r\n{page}");
    }

    /// <summary>
    /// Where a real Tor would listen. FakeTor does not know the old version 4 of SOCKS, with which Firefox follows a system:
    /// there the address 0.0.0.1 means that the name comes last. Any other address was looked up by the browser itself.
    /// </summary>
    private static async Task NoteNameAsync(Visitor visitor, ConcurrentQueue<string> names)
    {
        var version = (await visitor.ReadBytesAsync(1))[0];
        if (version == 4)
        {
            var address = new IPAddress((await visitor.ReadBytesAsync(7))[3..]);
            await visitor.ReadUntilAsync("\0");
            names.Enqueue(address.Equals(IPAddress.Parse("0.0.0.1")) ? (await visitor.ReadUntilAsync("\0"))[..^1] : $"only an address, {address}");
            return;
        }

        await visitor.ReadBytesAsync((await visitor.ReadBytesAsync(1))[0]);
        await visitor.SendAsync("\u0005\0");
        var isName = (await visitor.ReadBytesAsync(4))[3] == 3;
        names.Enqueue(isName ? Encoding.ASCII.GetString(await visitor.ReadBytesAsync((await visitor.ReadBytesAsync(1))[0])) : "only an address");
    }

    private async Task OpenAsync(string browser, string site, LocalPorts ports, bool socksOnly)
    {
        using var proxy = SystemProxy.OfThisComputer(_folder, TimeProvider.System);
        Assert.Null(await proxy.SetAsync(ports, socksOnly, Cancel));
        await RealBrowser.OpenAsync(browser, $"http://{site}/");
        await proxy.RestoreAsync();
    }
}
