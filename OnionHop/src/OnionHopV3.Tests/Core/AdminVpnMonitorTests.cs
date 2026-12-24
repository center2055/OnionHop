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
}
