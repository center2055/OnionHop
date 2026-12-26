using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Core.Covering;
using OnionHop.Platform.Linux;
using OnionHop.Platform.Proxy;
using OnionHop.Platform.Windows;

namespace OnionHop.Tests.Platform;

/// <summary>What only one system does with its proxy (3.8.3, 3.13).</summary>
public sealed class OneSystemProxyTests : SystemProxyBench
{
    [Fact]
    public async Task On_a_Mac_of_somebody_else_the_answer_says_what_is_needed()
    {
        var mac = new FakeMac { Refuses = true };
        var proxy = Start(mac);

        var reason = await proxy.SetAsync(Ports, socksOnly: false, Cancel);
        await proxy.RestoreAsync();

        Assert.Equal(new Reason(ReasonCode.SystemProxyNotSet, "macOS lets only an administrator of this Mac change the proxy."), reason);
    }

    /// <summary>macOS lets people switch a script on and leave its address empty, and then does not take that address back.</summary>
    [Fact]
    public async Task On_a_Mac_a_script_without_an_address_is_no_problem()
    {
        var mac = new FakeMac();
        mac.SetByHand(new ProxyState(null, null, ""));
        var settings = mac.Settings;
        var proxy = Start(mac);

        Assert.Null(await proxy.SetAsync(Ports, socksOnly: false, Cancel));
        Assert.Equal(Ours, mac.Shown);
        await proxy.RestoreAsync();

        Assert.Equal(settings, mac.Settings);
    }

    /// <summary>Whatever macOS does not take, a proxy that leads nowhere would mean no internet after disconnecting.</summary>
    [Fact]
    public async Task On_a_Mac_the_proxy_is_off_afterwards_even_if_its_address_stays()
    {
        var mac = new FakeMac { RefusesEmpty = true };
        var proxy = Start(mac);
        await proxy.SetAsync(Ports, socksOnly: false, Cancel);

        await Assert.ThrowsAsync<IOException>(proxy.RestoreAsync);

        Assert.Equal(None, mac.Shown);
    }

    /// <summary>Chrome and the programs of KDE read KDE's setting, Firefox reads GNOME's.</summary>
    [Fact]
    public async Task On_KDE_both_settings_are_changed_and_KDE_decides()
    {
        var kde = new FakeKde(6);
        var gnome = kde.Gnome.Settings;
        var proxy = Start(kde);

        Assert.Null(await proxy.SetAsync(Ports, socksOnly: false, Cancel));
        Assert.Equal((Ours, Ours), (kde.Shown, kde.Gnome.Shown));
        await proxy.RestoreAsync();
        Assert.Equal(("", gnome), (kde.Settings, kde.Gnome.Settings));

        kde.Gnome.IsInstalled = false;
        Assert.Null(await proxy.SetAsync(Ports, socksOnly: false, Cancel));
        await proxy.RestoreAsync();

        kde.IsReadOnly = true;
        Assert.Equal(ReasonCode.SystemProxyNotSet, (await proxy.SetAsync(Ports, socksOnly: false, Cancel))?.Code);
    }

    /// <summary>KDE can use a proxy only for the hosts in the list. Everything else would go out without Tor.</summary>
    [Fact]
    public async Task On_KDE_our_proxy_is_not_only_for_some_hosts()
    {
        var kde = new FakeKde(6);
        kde.SetByHand(OfCompany);
        Assert.Contains("ReversedException=true", kde.Settings, StringComparison.Ordinal);

        await Start(kde).SetAsync(Ports, socksOnly: false, Cancel);

        Assert.Contains("ReversedException=false", kde.Settings, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_problem_in_one_place_does_not_keep_the_others_from_being_put_back()
    {
        var kde = new FakeKde(6);
        var gnome = kde.Gnome.Settings;
        var proxy = Start(kde);
        await proxy.SetAsync(Ports, socksOnly: false, Cancel);
        kde.IsReadOnly = true;

        var error = await Assert.ThrowsAsync<IOException>(proxy.RestoreAsync);

        Assert.Equal("KDE did not take the proxy setting. The file cannot be written.", error.Message);
        Assert.Equal(gnome, kde.Gnome.Settings);
    }

    [Fact]
    public async Task A_problem_in_one_place_does_not_keep_a_leftover_in_the_others()
    {
        var kde = new FakeKde(6);
        kde.SetByHand(Ours);
        kde.Gnome.SetByHand(Ours);
        kde.IsReadOnly = true;

        await Assert.ThrowsAsync<IOException>(Start(kde).RestoreAsync);

        Assert.Equal((Ours, None), (kde.Shown, kde.Gnome.Shown));
    }

    /// <summary>The user crashed in KDE and starts GNOME the next time. KDE would still have the dead proxy.</summary>
    [Fact]
    public async Task What_was_left_in_another_desktop_is_cleaned_up_too()
    {
        var kde = new FakeKde(5);
        using (var crashed = new SystemProxy(LinuxDesktops.Places(kde, Session("KDE")), Folder, _ => false))
        {
            await crashed.SetAsync(Ports, socksOnly: false, Cancel);
        }

        using var next = new SystemProxy(LinuxDesktops.Places(kde, Session("ubuntu:GNOME")), Folder, _ => false);
        await next.RestoreAsync();

        Assert.Equal((None, None), (kde.Shown, kde.Gnome.Shown));
    }

    /// <summary>
    /// While a VPN is on, Windows looks only at its own setting. With "socks" beside the others, Edge and Chrome look up the
    /// names of WebSockets outside Tor.
    /// </summary>
    [Fact]
    public async Task Windows_has_the_proxy_for_VPN_connections_too()
    {
        var windows = new FakeWindows();
        await Start(windows).SetAsync(Ports, socksOnly: false, Cancel);

        Assert.Equal("http=127.0.0.1:9080;https=127.0.0.1:9080", windows.ForVpn.Server);
        Assert.Equal(windows.ForOthers, windows.ForVpn);
    }

    /// <summary>One for the user and one for everybody. Without care for that no connection was possible at all.</summary>
    [Fact]
    public async Task Two_VPN_connections_can_have_the_same_name()
    {
        var windows = new FakeWindows { HasVpnForAllToo = true };
        var settings = windows.Settings;
        var proxy = Start(windows);

        Assert.Null(await proxy.SetAsync(Ports, socksOnly: false, Cancel));
        Assert.Equal(windows.ForOthers, windows.ForVpn);
        await proxy.RestoreAsync();

        Assert.Equal(settings, windows.Settings);
    }

    /// <summary>3.x set the proxy only for all other networks, and the VPN has the one of the company.</summary>
    [Fact]
    public async Task What_3x_has_left_is_removed_only_where_it_stands()
    {
        var windows = new FakeWindows();
        windows.SetByHand(OfCompany);
        var vpn = windows.ForVpn;
        windows.Write(null, windows.ForOthers with { Server = "http=127.0.0.1:9081;https=127.0.0.1:9081;socks=127.0.0.1:9051" });

        await Start(windows).RestoreAsync();

        Assert.Equal(vpn, windows.ForVpn);
        Assert.Null(windows.ForOthers.Server);
    }

    /// <summary>A fresh Windows does, and in some companies nothing works without it. 3.x did not touch that (3.13).</summary>
    [Fact]
    public async Task Windows_still_searches_for_a_proxy_when_the_one_of_3x_is_removed()
    {
        var windows = new FakeWindows();
        var fresh = windows.ForOthers;
        windows.Write(null, fresh with { Flags = fresh.Flags | ProxyFlags.Server, Server = "http=127.0.0.1:9081;https=127.0.0.1:9081;socks=127.0.0.1:9051" });

        await Start(windows).RestoreAsync();

        Assert.Equal(fresh, windows.ForOthers);
    }

    [Fact]
    public async Task A_Mac_still_searches_for_a_proxy_when_the_one_of_3x_is_removed()
    {
        var mac = new FakeMac();
        mac.SetByHand(new ProxyState("127.0.0.1:9081", "127.0.0.1:9051", null));
        mac.SearchForProxies();

        await Start(mac).RestoreAsync();

        Assert.Equal(new ProxyState(null, null, SystemProxyGuard.Searched), mac.Shown);
    }

    /// <summary>A network adapter that was pulled out comes back with the settings that it had.</summary>
    [Fact]
    public async Task What_is_missing_at_the_end_is_put_back_when_it_returns()
    {
        var windows = new FakeWindows();
        var before = windows.Settings;
        using (var first = new SystemProxy(PlacesOf(windows), Folder, _ => false))
        {
            await first.SetAsync(Ports, socksOnly: false, Cancel);
            windows.HasVpn = false;
            await first.RestoreAsync();
        }

        windows.HasVpn = true;
        Assert.NotEqual(before, windows.Settings);
        await Start(windows).RestoreAsync();

        Assert.Equal(before, windows.Settings);
    }

    /// <summary>A server can have the programs of GNOME, but nobody follows what they set there. So nothing is set, and that is said.</summary>
    [Fact]
    public async Task On_Linux_without_a_screen_there_is_no_proxy_to_set()
    {
        var kde = new FakeKde(6);
        using var onServer = new SystemProxy(LinuxDesktops.Places(kde, _ => null), Folder, _ => false);
        Assert.Null(await onServer.ReadAsync(Cancel));

        using var withScreen = new SystemProxy(LinuxDesktops.Places(kde, name => name == "WAYLAND_DISPLAY" ? "wayland-0" : null), Folder, _ => false);
        Assert.Equal(None, await withScreen.ReadAsync(Cancel));

        kde.Gnome.IsInstalled = false;
        Assert.Null(await withScreen.ReadAsync(Cancel));
    }
}
