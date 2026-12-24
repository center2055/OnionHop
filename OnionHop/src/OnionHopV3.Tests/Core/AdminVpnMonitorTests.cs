using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using OnionHopV3.Core;
using Xunit;

namespace OnionHopV3.Tests.Core;

/// <summary>
/// TUN mode on Windows without administrator rights: the elevated helper runs the tunnel, and the app
/// asks it every few seconds whether the tunnel is still up.
/// </summary>
public sealed class AdminVpnMonitorTests : IDisposable
{
    private readonly List<FakeAdminHelper> _helpers = [];
    private readonly TcpListener _torSocksPort = new(IPAddress.Loopback, 0);

    public AdminVpnMonitorTests() => _torSocksPort.Start();

    public void Dispose()
    {
        _helpers.ForEach(helper => helper.Dispose());
        _torSocksPort.Stop();
    }

    // The restart ran on the token of the monitor that waited for it, and stopping the old tunnel
    // cancels that token: no tunnel, nobody watching, and Home kept saying "Connected".
    [Fact]
    public async Task A_tunnel_that_Windows_refused_an_IPv6_address_comes_back_without_one()
    {
        if (!FakeAdminHelper.IsUsed)
        {
            return;
        }

        var options = new OnionHopConnectOptions { SelectedConnectionMode = OnionHopConnectOptions.ConnectionModeTun };
        using var client = FakeAdminHelper.CreateConnectedClient(options, _helpers);
        Assert.True(await FakeAdminHelper.HelperOf(client).EnsureConnectedAsync());
        var helper = _helpers[0];
        helper.TunnelRunning = false;
        FakeAdminHelper.Set(client, "_activeSocksPort", ((IPEndPoint)_torSocksPort.LocalEndpoint).Port);
        FakeAdminHelper.Set(client, "_sawTunIpv6AddressFailure", true);

        FakeAdminHelper.StartMonitor(client, options);

        Assert.True(await FakeAdminHelper.WaitUntilAsync(() => helper.LastTunnel != null), "The tunnel was not started again.");
        Assert.True(helper.LastTunnel!.TunDisableIpv6);
        var polls = helper.Count("GetStatus");
        Assert.True(await FakeAdminHelper.WaitUntilAsync(() => helper.Count("GetStatus") > polls + 2), "Nobody watches the new tunnel.");
        Assert.True(helper.TunnelRunning);
        Assert.True(client.CurrentStatus.IsConnected);
    }

    // The end of the helper ends the tunnel, or leaves it without anybody watching it.
    [Fact]
    public async Task The_kill_switch_fires_when_the_helper_dies()
    {
        if (!FakeAdminHelper.IsUsed)
        {
            return;
        }

        using var client = await StartWatchedTunnelAsync();

        _helpers[0].Dispose();

        Assert.True(await FakeAdminHelper.WaitUntilAsync(() => !client.CurrentStatus.IsConnected), "The session goes on without a helper.");
        Assert.True(client.IsKillSwitchHolding, "Traffic leaves on the real connection.");
        Assert.Contains("EnableKillSwitch", _helpers[1].Commands);
    }

    // The core of the tunnel outlives a helper that crashes. Without its Tor it lets nothing through, so
    // "Restore internet" lifted the block and the computer still had no internet.
    [Fact]
    public async Task The_new_helper_also_ends_the_tunnel_of_the_one_that_died()
    {
        if (!FakeAdminHelper.IsUsed)
        {
            return;
        }

        using var client = await StartWatchedTunnelAsync();

        _helpers[0].Dispose();

        Assert.True(await FakeAdminHelper.WaitUntilAsync(() => _helpers.Count > 1 && _helpers[1].EndedLeftoverTunnel), "The old tunnel runs on.");
    }

    [Fact]
    public async Task Without_the_kill_switch_Home_says_that_the_tunnel_may_run_on_and_Connect_ends_it()
    {
        if (!FakeAdminHelper.IsUsed)
        {
            return;
        }

        using var client = await StartWatchedTunnelAsync(killSwitch: false);

        _helpers[0].Dispose();

        Assert.True(await FakeAdminHelper.WaitUntilAsync(() => client.CurrentStatus.StatusMessage == OnionHopClient.TunnelLeftMessage),
            "Home says: " + client.CurrentStatus.StatusMessage);
        Assert.Single(_helpers);

        await client.EndLeftoverTunnelAsync();
        Assert.True(_helpers[1].EndedLeftoverTunnel);

        await client.EndLeftoverTunnelAsync();
        Assert.Equal(1, _helpers[1].Count("StopVpn"));
    }

    // Ending leftovers ends every sing-box and xray on the computer, also those of other programs.
    [Fact]
    public async Task A_session_in_Proxy_Mode_ends_no_other_tunnel()
    {
        if (!FakeAdminHelper.IsUsed)
        {
            return;
        }

        using var client = FakeAdminHelper.CreateConnectedClient(new OnionHopConnectOptions(), _helpers);
        Assert.True(await FakeAdminHelper.HelperOf(client).EnsureConnectedAsync());

        await FakeAdminHelper.CallAsync(client, "DisconnectCoreAsync", true);

        Assert.True(await FakeAdminHelper.WaitUntilAsync(() => _helpers[0].Count("StopVpn") == 1));
        Assert.False(_helpers[0].EndedLeftoverTunnel);
    }

    [Fact]
    public async Task One_late_answer_does_not_end_the_session()
    {
        if (!FakeAdminHelper.IsUsed)
        {
            return;
        }

        using var client = await StartWatchedTunnelAsync();
        var helper = _helpers[0];

        helper.MayAnswer.Reset();
        await Task.Delay(700);
        helper.MayAnswer.Set();

        var polls = helper.Count("GetStatus");
        Assert.True(await FakeAdminHelper.WaitUntilAsync(() => helper.Count("GetStatus") > polls + 2), "Nobody watches the tunnel any more.");
        Assert.True(client.CurrentStatus.IsConnected);
        Assert.False(client.IsKillSwitchHolding);
    }

    [Fact]
    public async Task A_helper_that_stops_answering_counts_as_gone()
    {
        if (!FakeAdminHelper.IsUsed)
        {
            return;
        }

        using var client = await StartWatchedTunnelAsync();

        _helpers[0].MayAnswer.Reset();

        Assert.True(await FakeAdminHelper.WaitUntilAsync(() => !client.CurrentStatus.IsConnected), "A helper that hangs is waited for without end.");
        Assert.True(client.IsKillSwitchHolding, "Traffic leaves on the real connection.");
        Assert.Contains("EnableKillSwitch", _helpers[1].Commands);
    }

    // The tunnel starts shortly before the connect is through. A helper that died in between was
    // noticed, but nothing could be ended yet, and the monitor did not look again.
    [Fact]
    public async Task A_helper_that_dies_before_the_connect_is_through_is_dealt_with_after_it()
    {
        if (!FakeAdminHelper.IsUsed)
        {
            return;
        }

        using var client = await StartWatchedTunnelAsync(stillConnecting: true);
        _helpers[0].Dispose();
        await Task.Delay(300);

        FakeAdminHelper.Set(client, "_isConnected", true);
        FakeAdminHelper.Set(client, "_isConnecting", false);

        Assert.True(await FakeAdminHelper.WaitUntilAsync(() => !client.CurrentStatus.IsConnected), "Connected, but nobody watches the tunnel.");
        Assert.True(client.IsKillSwitchHolding, "Traffic leaves on the real connection.");
    }

    // Tor ended while the helper hangs or has just crashed. The app still thinks it is connected to it,
    // so the first order to block the traffic comes to nothing.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_kill_switch_fires_with_a_new_helper_when_the_old_one_is_no_use(bool crashed)
    {
        if (!FakeAdminHelper.IsUsed)
        {
            return;
        }

        using var client = await StartWatchedTunnelAsync(pollsRarely: true);
        if (crashed)
        {
            _helpers[0].Dispose();
        }
        else
        {
            _helpers[0].MayAnswer.Reset();
        }

        await FakeAdminHelper.TripKillSwitchAsync(client);

        Assert.True(client.IsKillSwitchHolding, "Traffic leaves on the real connection.");
        Assert.Contains("EnableKillSwitch", _helpers[1].Commands);
    }

    // The answer of a hanging helper is owed to a status poll. Waiting for it with the time the kill
    // switch command may take would leave the traffic unblocked that long.
    [Fact]
    public async Task The_kill_switch_does_not_wait_long_for_an_answer_that_a_poll_gave_up_on()
    {
        if (!FakeAdminHelper.IsUsed)
        {
            return;
        }

        using var client = await StartWatchedTunnelAsync(pollsRarely: true);
        var link = FakeAdminHelper.HelperOf(client);
        link.CommandTimeout = command => command == "EnableKillSwitch" ? TimeSpan.FromSeconds(20) : TimeSpan.FromMilliseconds(500);
        _helpers[0].MayAnswer.Reset();
        Assert.Null(await link.GetStatusAsync());

        await FakeAdminHelper.TripKillSwitchAsync(client).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.True(client.IsKillSwitchHolding, "Traffic leaves on the real connection.");
    }

    // A tunnel start that was answered only after the user had disconnected and connected again in Proxy
    // Mode began to watch that tunnel, found it gone, and ended the new session.
    [Fact]
    public async Task The_monitor_of_an_earlier_session_leaves_the_new_one_alone()
    {
        if (!FakeAdminHelper.IsUsed)
        {
            return;
        }

        var earlier = new OnionHopConnectOptions { SelectedConnectionMode = OnionHopConnectOptions.ConnectionModeTun };
        using var client = FakeAdminHelper.CreateConnectedClient(new OnionHopConnectOptions(), _helpers);
        Assert.True(await FakeAdminHelper.HelperOf(client).EnsureConnectedAsync());
        _helpers[0].TunnelRunning = false;

        FakeAdminHelper.StartMonitor(client, earlier);
        await Task.Delay(500);

        Assert.True(client.CurrentStatus.IsConnected, "The new session was ended.");
        Assert.DoesNotContain("GetStatus", _helpers[0].Commands);
    }

    private async Task<OnionHopClient> StartWatchedTunnelAsync(bool stillConnecting = false, bool pollsRarely = false, bool killSwitch = true)
    {
        var options = new OnionHopConnectOptions
        {
            SelectedConnectionMode = OnionHopConnectOptions.ConnectionModeTun,
            KillSwitchEnabled = killSwitch
        };
        var client = FakeAdminHelper.CreateConnectedClient(options, _helpers);
        FakeAdminHelper.UseFakeFirewall(client, _helpers);
        FakeAdminHelper.Set(client, "_tunnelMayBeUp", true);
        FakeAdminHelper.Set(client, "_isConnecting", stillConnecting);
        FakeAdminHelper.Set(client, "_isConnected", !stillConnecting);
        var link = FakeAdminHelper.HelperOf(client);
        link.CommandTimeout = _ => TimeSpan.FromMilliseconds(500);
        Assert.True(await link.EnsureConnectedAsync());
        if (pollsRarely)
        {
            client.AdminVpnMonitorInterval = TimeSpan.FromSeconds(30);
        }

        FakeAdminHelper.StartMonitor(client, options);
        if (!stillConnecting && !pollsRarely)
        {
            Assert.True(await FakeAdminHelper.WaitUntilAsync(() => _helpers[0].Count("DrainLogs") > 0));
        }

        return client;
    }
}
