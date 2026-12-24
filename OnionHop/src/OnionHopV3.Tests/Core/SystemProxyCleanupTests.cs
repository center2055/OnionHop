using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using OnionHopV3.Core.Platform;
using OnionHopV3.Core.Platform.Windows;
using Xunit;

namespace OnionHopV3.Tests.Core;

/// <summary>
/// The system proxy must not outlive the Tor it points to: no browser opens a website then.
/// </summary>
public sealed class SystemProxyCleanupTests
{
    private sealed class FakeProxy(List<string> events) : IProxyService
    {
        public string? Enabled { get; set; }
        public bool IsApplied { get; set; }

        public void ApplyTorProxy(int socksPort, int? httpPort, Action<string> log)
        {
            events.Add("proxy set");
            IsApplied = true;
        }

        public void RestorePreviousProxy(Action<string> log)
        {
            events.Add("proxy restored");
            IsApplied = false;
        }

        public bool ClearStaleTorProxy(Action<string> log)
        {
            events.Add("leftover cleared");
            return true;
        }

        public string? GetEnabledSystemProxy() => Enabled;
        public bool ReapplyIfLost(int socksPort, int? httpPort, Action<string> log) => false;
    }

    [Theory]
    [InlineData(9050, true)]
    [InlineData(9080, true)]
    [InlineData(80, false)]
    [InlineData(90, false)]
    [InlineData(19050, false)]
    public void A_proxy_is_alive_when_one_of_its_ports_is_open(int openPort, bool alive)
    {
        Assert.Equal(alive, WindowsProxyService.IsAlive(
            WindowsProxyService.BuildProxyValue(9050, 9080), [new IPEndPoint(IPAddress.Loopback, openPort)]));
    }

    [Fact]
    public void A_leftover_proxy_is_cleared_at_the_start_unless_something_still_listens()
    {
        var events = new List<string>();
        var proxy = new FakeProxy(events);
        using var client = FakeAdminHelper.CreateConnectedClient(new(), []);
        FakeAdminHelper.Set(client, "_proxyService", proxy);
        FakeAdminHelper.Set(client, "_isConnected", false);

        client.ClearLeftoverSystemProxy();
        Assert.Empty(events);

        var commandLineVersion = new TcpListener(IPAddress.Loopback, 0);
        commandLineVersion.Start();
        proxy.Enabled = WindowsProxyService.BuildProxyValue(((IPEndPoint)commandLineVersion.LocalEndpoint).Port, null);
        client.ClearLeftoverSystemProxy();
        Assert.Empty(events);

        commandLineVersion.Stop();
        FakeAdminHelper.Set(client, "_isConnecting", true);
        client.ClearLeftoverSystemProxy();
        Assert.Empty(events);

        FakeAdminHelper.Set(client, "_isConnecting", false);
        client.ClearLeftoverSystemProxy();
        Assert.Equal(["leftover cleared"], events);
    }
}
