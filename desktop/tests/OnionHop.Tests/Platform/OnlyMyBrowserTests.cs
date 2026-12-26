using OnionHop.Core.Connecting;
using OnionHop.Platform.Linux;
using OnionHop.Platform.Proxy;
using OnionHop.Tests.Connecting;

namespace OnionHop.Tests.Platform;

/// <summary>
/// "Only my browser" never asks for the rights of an administrator (#84) and never touches DNS (3.13). Here a whole
/// connection runs with the real code for the proxy, on systems that allow nothing except the settings of the user.
/// </summary>
public sealed class OnlyMyBrowserTests
{
    public static TheoryData<string> Systems => SystemProxyTests.Systems;

    [Theory]
    [MemberData(nameof(Systems))]
    public async Task A_whole_connection_needs_no_administrator(string system)
    {
        var folder = Directory.CreateTempSubdirectory("proxy-").FullName;
        var desktop = SystemProxyTests.Create(system);
        var before = desktop.Settings;
        using (var proxy = new SystemProxy(desktop is FakeKde kde ? LinuxDesktops.Places(kde, "KDE") : SystemProxyTests.PlacesOf(desktop), folder, _ => false))
        {
            await using var bench = new ConnectionBench(proxy);

            await bench.ConnectedAsync();
            Assert.StartsWith("127.0.0.1:", desktop.Shown.Http ?? desktop.Shown.Socks, StringComparison.Ordinal);
            await bench.DisconnectAsync();

            Assert.Equal(before, desktop.Settings);
        }

        Directory.Delete(folder, recursive: true);
    }

    [Theory]
    [MemberData(nameof(Systems))]
    public async Task The_other_modes_leave_the_proxy_alone(string system)
    {
        var folder = Directory.CreateTempSubdirectory("proxy-").FullName;
        var desktop = SystemProxyTests.Create(system);
        desktop.Changing = () => Assert.Fail("Nothing may be changed.");
        using var proxy = new SystemProxy(SystemProxyTests.PlacesOf(desktop), folder, _ => false);
        await using var bench = new ConnectionBench(proxy);

        await bench.ConnectAsync(ConnectionBench.Request with { Coverage = new Coverage.PortOnly() });
        await bench.UntilAsync<ConnectionState.Connected>();
        await bench.DisconnectAsync();

        Assert.Empty(Directory.GetFiles(folder));
        Directory.Delete(folder);
    }

    /// <summary>So that the test above can fail at all.</summary>
    [Theory]
    [InlineData("pkexec")]
    [InlineData("sudo")]
    [InlineData("osascript")]
    [InlineData("resolvectl")]
    [InlineData("nmcli")]
    [InlineData("sh")]
    public async Task The_systems_of_these_tests_refuse_everything_else(string tool)
    {
        foreach (var tools in new FakeTools[] { new FakeGnome(), new FakeKde(6), new FakeMac() })
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => tools.RunAsync(tool, [], CancellationToken.None));
        }
    }
}
