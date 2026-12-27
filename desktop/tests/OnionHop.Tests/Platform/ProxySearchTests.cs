using OnionHop.Core.Connecting;
using OnionHop.Platform.Proxy;
using OnionHop.Platform.Windows;

namespace OnionHop.Tests.Platform;

/// <summary>
/// While the tunnel stands Windows does not search the network for a proxy. The search goes past the tunnel, and whoever
/// answers it could lead the programs elsewhere.
/// </summary>
public sealed class ProxySearchTests : SystemProxyBench
{
    [Fact]
    public async Task The_search_is_off_everywhere_and_afterwards_as_before()
    {
        var windows = new FakeWindows();
        var settings = windows.Settings;
        var proxy = Start(windows);

        Assert.Null(await proxy.StopSearchAsync(Cancel));

        Assert.All([windows.ForOthers, windows.ForVpn], shown => Assert.Equal(ProxyFlags.Direct, shown.Flags));
        Assert.Equal(windows.Settings, windows.SeenByPrograms);
        await proxy.RestoreAsync();
        Assert.Equal((settings, settings), (windows.Settings, windows.SeenByPrograms));
    }

    [Fact]
    public async Task A_proxy_or_a_script_that_somebody_has_set_stays()
    {
        var windows = new FakeWindows();
        var script = new ConnectionProxy(ProxyFlags.Direct | ProxyFlags.AutoConfigUrl | ProxyFlags.AutoDetect, "proxy.example:3128", "<local>", "http://proxy.example/x.pac");
        windows.Write(null, script);

        Assert.Null(await Start(windows).StopSearchAsync(Cancel));

        Assert.Equal(script with { Flags = ProxyFlags.Direct | ProxyFlags.AutoConfigUrl }, windows.ForOthers);
    }

    [Fact]
    public async Task Without_a_search_nothing_is_changed_and_no_other_OnionHop_has_to_wait()
    {
        var windows = new FakeWindows();
        windows.SetByHand(OfCompany);
        windows.Changing = () => Assert.Fail("Nothing may be changed.");

        Assert.Null(await Start(windows).StopSearchAsync(Cancel));

        Assert.Empty(Directory.GetFiles(Folder));
    }

    [Fact]
    public async Task After_a_crash_the_next_start_switches_it_on_again()
    {
        var windows = new FakeWindows();
        var settings = windows.Settings;
        using (var crashed = new SystemProxy(PlacesOf(windows), Folder, _ => false)) await crashed.StopSearchAsync(Cancel);

        await Start(windows).RestoreAsync();

        Assert.Equal(settings, windows.Settings);
    }

    /// <summary>From "only my browser" to the whole computer and back. What stood there first is not forgotten.</summary>
    [Fact]
    public async Task It_goes_together_with_our_own_proxy()
    {
        var windows = new FakeWindows();
        var settings = windows.Settings;
        var proxy = Start(windows);

        await proxy.SetAsync(Ports, socksOnly: false, Cancel);
        await proxy.RestoreAsync();
        await proxy.StopSearchAsync(Cancel);
        Assert.Null(await proxy.SetAsync(Ports, socksOnly: false, Cancel));
        Assert.Equal(Ours with { Socks = null }, windows.Shown);

        await proxy.RestoreAsync();
        Assert.Equal(settings, windows.Settings);
    }

    [Fact]
    public async Task The_search_of_another_OnionHop_that_is_running_is_left_alone()
    {
        var windows = new FakeWindows();
        await Start(windows).StopSearchAsync(Cancel);
        windows.Write(null, windows.ForOthers with { Flags = ProxyFlags.Direct | ProxyFlags.AutoDetect });

        Assert.Equal(ReasonCode.SystemProxyNotSet, (await Start(windows).StopSearchAsync(Cancel))?.Code);
    }

    /// <summary>The others have no such search, or it is a setting like every other one.</summary>
    [Theory]
    [InlineData("macOS")]
    [InlineData("GNOME")]
    [InlineData("KDE 6")]
    public async Task Elsewhere_nothing_is_changed(string system)
    {
        var desktop = Create(system);
        desktop.Changing = () => Assert.Fail("Nothing may be changed.");

        Assert.Null(await Start(desktop).StopSearchAsync(Cancel));
    }
}
