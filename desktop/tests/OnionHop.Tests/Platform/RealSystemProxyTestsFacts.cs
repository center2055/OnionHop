using System.Collections.Concurrent;
using System.Net;
using System.Text;
using OnionHop.Core.Computer;
using OnionHop.Platform.Proxy;
using OnionHop.Platform.Windows;
using OnionHop.Tests.Net;

namespace OnionHop.Tests.Platform;

/// <summary>Only on the test branch: writes down what systems and browsers really do.</summary>
[Collection("The proxy of this computer")]
public sealed class RealSystemProxyTestsFacts
{
    public RealSystemProxyTestsFacts() => Assert.SkipUnless(RealDesktop.IsDisposable, "Changes the proxy of the computer.");

    public static TheoryData<string, string> Forms
    {
        get
        {
            var data = new TheoryData<string, string>();
            foreach (var browser in (string[])["edge", "firefox", "powershell", "pwsh"])
            {
                foreach (var form in (string[])["socks=127.0.0.1:{0}", "socks=socks5://127.0.0.1:{0}", "socks5://127.0.0.1:{0}", "http={1};https={1};socks=127.0.0.1:{0}", "http={1};https={1};socks=socks5://127.0.0.1:{0}", "http={1};https={1}"]) data.Add(browser, form);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Forms))]
    public async Task Facts_about_browsers_on_Windows(string browser, string form)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only.");
        var seen = new ConcurrentQueue<string>();
        await using var spy = new ScriptedSite(visitor => SpyAsync(visitor, seen));
        await using var lab = new ProxyLab(ServePageAsync);
        var windows = new WinInet();
        var before = windows.Read(null);
        windows.Write(null, new ConnectionProxy(ProxyFlags.Direct | ProxyFlags.Server, string.Format(System.Globalization.CultureInfo.InvariantCulture, form, spy.EndPoint.Port, lab.Address), null, null));
        windows.Notify();
        try
        {
            // A name that DNS knows shows whether the browser looks it up. The other one shows whether it opens at all.
            foreach (var url in (string[])["http://onionhop.invalid/", "http://example.org/"])
            {
                if (browser.StartsWith('p'))
                {
                    var answer = await new ToolRunner(TimeProvider.System).RunAsync(browser, ["-NoProfile", "-Command", $"$ProgressPreference='SilentlyContinue'; (Invoke-WebRequest -UseBasicParsing -TimeoutSec 8 {url}).Content.Length"], CancellationToken.None);
                    Say($"{browser} {url}: {answer?.Output.Trim()} {answer?.Errors.Trim().Split('\n')[0]}");
                }
                else
                {
                    await RealBrowser.OpenAsync(browser, url);
                }
            }
        }
        catch (Exception error)
        {
            Say(error.Message);
        }

        windows.Write(null, before);
        windows.Notify();
        Say($"{browser} with {form}, at the SOCKS port: {string.Join(" | ", seen.Distinct())}");
        Say($"{browser} with {form}, at Tor through HTTP: {string.Join(" | ", lab.Tor.Requests.Select(request => $"{request.Host}:{request.Port}").Where(host => host.Contains("example", StringComparison.Ordinal) || host.Contains("invalid", StringComparison.Ordinal)).Distinct())}");
    }

    [Theory]
    [InlineData("chrome")]
    [InlineData("firefox")]
    public async Task Facts_about_WebSockets_elsewhere(string browser)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows() || RealBrowser.Find(browser) is null, "Not here.");
        var seen = new ConcurrentQueue<string>();
        await using var spy = new ScriptedSite(visitor => SpyAsync(visitor, seen));
        await using var lab = new ProxyLab(ServePageAsync);
        var folder = Directory.CreateTempSubdirectory("proxy-").FullName;
        using var proxy = SystemProxy.OfThisComputer(folder, TimeProvider.System);
        Say($"set: {await proxy.SetAsync(new Core.Connecting.LocalPorts(spy.EndPoint.Port, lab.Address.Port, []), false, CancellationToken.None)}");
        await RealBrowser.OpenAsync(browser, "http://onionhop.invalid/");
        await proxy.RestoreAsync();
        Say("at the SOCKS port: " + string.Join(" | ", seen.Distinct()));
        Say("at Tor through HTTP: " + string.Join(" | ", lab.Tor.Requests.Select(request => $"{request.Host}:{request.Port}").Distinct()));
    }

    [Fact]
    public async Task Facts_about_the_registry()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only.");
        var windows = new WinInet();
        Say("connections: " + string.Join(", ", windows.ListDialUps()));
        Say($"fresh: {windows.Read(null)}\n{await RealDesktop.SettingsAsync()}");
        await RealDesktop.SetByHandAsync(new ProxyState("proxy.example:3128", null, null));
        Say($"by hand: {windows.Read(null)}\n{await RealDesktop.SettingsAsync()}");
        var before = windows.Read(null);
        windows.Write(null, new ConnectionProxy(ProxyFlags.Direct | ProxyFlags.Server, "socks=127.0.0.1:9050", "localhost", null));
        windows.Notify();
        Say($"ours: {windows.Read(null)}\n{await RealDesktop.SettingsAsync()}");
        windows.Write(null, before);
        windows.Notify();
        Say($"back: {windows.Read(null)}\n{await RealDesktop.SettingsAsync()}");
        await RealDesktop.SetByHandAsync(new ProxyState(null, null, null));
        Say($"off: {windows.Read(null)}\n{await RealDesktop.SettingsAsync()}");
    }

    private static void Say(string text) => TestContext.Current.TestOutputHelper?.WriteLine("FACT " + text.Replace("\n", "\nFACT ", StringComparison.Ordinal));

    /// <summary>A page that opens more connections and is done only after three seconds.</summary>
    private static async Task ServePageAsync(Visitor visitor)
    {
        var head = await visitor.ReadHeadAsync();
        if (head.StartsWith("GET /slow", StringComparison.Ordinal)) await Task.Delay(3000);
        const string page = "<html><body>came through Tor<script>new WebSocket('ws://plain.example/');new WebSocket('wss://secret.example/');fetch('https://fetch.example/').catch(()=>{});</script><img src='/slow'></body></html>";
        await visitor.SendAsync($"HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nContent-Length: {page.Length}\r\n\r\n{page}");
    }

    private static async Task SpyAsync(Visitor visitor, ConcurrentQueue<string> seen)
    {
        var first = await visitor.ReadBytesAsync(2);
        if (first[0] == 5)
        {
            var methods = await visitor.ReadBytesAsync(first[1]);
            await visitor.SendAsync("\u0005\u0000");
            var head = await visitor.ReadBytesAsync(4);
            var host = head[3] == 3 ? Encoding.ASCII.GetString(await visitor.ReadBytesAsync((await visitor.ReadBytesAsync(1))[0]))
                : "an address: " + new IPAddress(await visitor.ReadBytesAsync(head[3] == 1 ? 4 : 16));
            seen.Enqueue($"SOCKS5 ({Convert.ToHexString(methods)}) {host}");
        }
        else if (first[0] == 4)
        {
            var rest = await visitor.ReadBytesAsync(6);
            seen.Enqueue($"SOCKS4 {new IPAddress(rest[2..6])}");
        }
        else
        {
            seen.Enqueue("something else, begins with " + Convert.ToHexString(first));
        }
    }
}
