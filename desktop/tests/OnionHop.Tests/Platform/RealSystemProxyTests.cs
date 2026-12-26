using System.Diagnostics;
using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Platform.Proxy;
using OnionHop.Tests.Net;

namespace OnionHop.Tests.Platform;

/// <summary>
/// The proxy of the system on real desktops, with real browsers and a FakeTor. Runs only on machines of GitHub that are
/// thrown away afterwards, see .github/workflows/desktop-system-proxy.yml.
/// </summary>
[Collection("The proxy of this computer")]
public sealed class RealSystemProxyTests : IDisposable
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

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData(null, null, null)]
    [InlineData("proxy.example:3128", null, null)]
    [InlineData(null, null, "http://proxy.example/x.pac")]
    [InlineData("proxy.example:3128", "proxy.example:1080", null)]
    public async Task Everything_is_as_before_afterwards(string? http, string? socks, string? autoConfigUrl)
    {
        var before = new ProxyState(http, socks, autoConfigUrl);
        await RealDesktop.SetByHandAsync(before);
        var (settings, dns) = (await RealDesktop.SettingsAsync(), RealDesktop.DnsServers());
        using var proxy = SystemProxy.OfThisComputer(_folder, TimeProvider.System);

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
        await RealDesktop.SetByHandAsync(new ProxyState(null, null, null));
    }

    /// <summary>A site that no DNS server knows, so it can only open if the browser leaves the name to Tor.</summary>
    [Theory]
    [InlineData("edge", false)]
    [InlineData("edge", true)]
    [InlineData("chrome", false)]
    [InlineData("chrome", true)]
    [InlineData("firefox", false)]
    [InlineData("firefox", true)]
    public async Task A_browser_goes_through_Tor(string browser, bool socksOnly)
    {
        Assert.SkipWhen(RealBrowser.Find(browser) is null, "It is not installed here.");
        await using var lab = new ProxyLab();
        using var proxy = SystemProxy.OfThisComputer(_folder, TimeProvider.System);
        Assert.Null(await proxy.SetAsync(new LocalPorts(lab.Tor.SocksPort.Port, lab.Address.Port, []), socksOnly, Cancel));

        await RealBrowser.OpenAsync(browser, "http://onionhop.invalid/");
        await proxy.RestoreAsync();

        Assert.Contains("onionhop.invalid", lab.Tor.Requests.Select(request => request.Host));
        Assert.DoesNotContain(lab.Tor.Requests, request => !request.IsByName);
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
            await victim.StandardOutput.ReadToEndAsync(Cancel);
            await victim.WaitForExitAsync(Cancel);
        }

        Assert.NotEqual(settings, await RealDesktop.SettingsAsync());
        using var next = SystemProxy.OfThisComputer(_folder, TimeProvider.System);
        await next.RestoreAsync();

        Assert.Equal(settings, await RealDesktop.SettingsAsync());
        await RealDesktop.SetByHandAsync(new ProxyState(null, null, null));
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
}
