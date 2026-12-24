using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using OnionHopV3.Core;
using OnionHopV3.Core.Platform;
using OnionHopV3.Core.Platform.Windows;
using OnionHopV3.Core.Services;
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
        public bool CanBeSet { get; init; } = true;
        public Action WhilePuttingBack { get; init; } = () => { };
        public Action WhileRestoring { get; init; } = () => { };

        public void ApplyTorProxy(int socksPort, int? httpPort, Action<string> log)
        {
            events.Add("proxy set");
            IsApplied = CanBeSet;
        }

        public void RestorePreviousProxy(Action<string> log)
        {
            events.Add("proxy restored");
            IsApplied = false;
            WhileRestoring();
        }

        public bool ClearStaleTorProxy(Action<string> log)
        {
            events.Add("leftover cleared");
            return true;
        }

        public string? GetEnabledSystemProxy() => Enabled;

        public bool ReapplyIfLost(int socksPort, int? httpPort, Action<string> log)
        {
            WhilePuttingBack();
            events.Add("proxy put back");
            return true;
        }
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
    public void Only_a_proxy_of_OnionHop_can_be_dead()
    {
        Assert.True(SoonTrue(() =>
            WindowsProxyService.IsDeadOnionHopProxy(WindowsProxyService.BuildProxyValue(Lab.LabComputer.FreePort(), null))));
        Assert.False(WindowsProxyService.IsDeadOnionHopProxy($"proxy.example.com:{Lab.LabComputer.FreePort()}"));
        Assert.False(WindowsProxyService.IsDeadOnionHopProxy(null));
    }

    // "connect" on the command line switched off the proxy of the app, and programs went out directly.
    [Fact]
    public void A_connect_clears_only_a_proxy_nobody_listens_at()
    {
        var events = new List<string>();
        var app = new TcpListener(IPAddress.Loopback, 0);
        app.Start();
        using var client = FakeAdminHelper.CreateConnectedClient(new(), []);
        FakeAdminHelper.Set(client, "_isConnected", false);
        FakeAdminHelper.Set(client, "_isConnecting", true);
        FakeAdminHelper.Set(client, "_proxyService", new FakeProxy(events)
        {
            Enabled = WindowsProxyService.BuildProxyValue(((IPEndPoint)app.LocalEndpoint).Port, null)
        });
        var clear = typeof(OnionHopClient).GetMethod("ClearDeadSystemProxy", BindingFlags.Instance | BindingFlags.NonPublic)!;

        clear.Invoke(client, null);
        Assert.Empty(events);

        app.Stop();
        SoonTrue(() =>
        {
            clear.Invoke(client, null);
            return events.Count > 0;
        });
        Assert.Equal(["leftover cleared"], events);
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
        SoonTrue(() =>
        {
            client.ClearLeftoverSystemProxy();
            return events.Count > 0;
        });
        Assert.Equal(["leftover cleared"], events);
    }

    // On Linux a closed port can stay open for a moment, because a program that another test starts right then
    // gets a copy of it.
    private static bool SoonTrue(Func<bool> condition) => SpinWait.SpinUntil(condition, TimeSpan.FromSeconds(5));

    private sealed class FakeKillSwitch(List<string> events) : IKillSwitchService
    {
        public void EnableEmergencyBlock(Action<string> log) { }
        public void DisableEmergencyBlock(Action<string> log) { }

        public bool IsEmergencyBlockActive()
        {
            events.Add("firewall read");
            return false;
        }
    }

    // Closing OnionHop while connected ends Tor and the tunnel. The kill switch took that for a crash and
    // blocked the internet, with nobody left to lift the block.
    [Fact]
    public async Task Closing_OnionHop_does_not_fire_the_kill_switch()
    {
        var client = FakeAdminHelper.CreateConnectedClient(
            new() { SelectedConnectionMode = OnionHopConnectOptions.ConnectionModeTun, KillSwitchEnabled = true }, []);
        var killSwitch = Task.CompletedTask;
        var fired = false;
        FakeAdminHelper.Set(client, "_killSwitchService", new FakeKillSwitch([]));
        FakeAdminHelper.Set(client, "_proxyService", new FakeProxy([])
        {
            IsApplied = true,
            WhileRestoring = () =>
            {
                killSwitch = FakeAdminHelper.TripKillSwitchAsync(client);
                fired = client.IsKillSwitchHolding;
            }
        });

        client.Dispose();
        await killSwitch;

        Assert.False(fired, "The kill switch blocks the internet while OnionHop closes.");
    }

    // A shutdown of the system does not wait for the slow parts of a disconnect.
    [Fact]
    public async Task A_disconnect_restores_the_proxy_before_everything_else()
    {
        var events = new List<string>();
        using var client = FakeAdminHelper.CreateConnectedClient(new(), []);
        FakeAdminHelper.Set(client, "_proxyService", new FakeProxy(events) { IsApplied = true });
        FakeAdminHelper.Set(client, "_killSwitchService", new FakeKillSwitch(events));

        await FakeAdminHelper.CallAsync(client, "DisconnectCoreAsync", true);

        Assert.Equal(["proxy restored", "firewall read"], events);
    }

    [Fact]
    public void The_proxy_is_restored_only_once()
    {
        var events = new List<string>();
        var client = FakeAdminHelper.CreateConnectedClient(new(), []);
        FakeAdminHelper.Set(client, "_proxyService", new FakeProxy(events) { IsApplied = true });

        client.RestoreSystemProxy();
        client.Dispose();

        Assert.Equal(["proxy restored"], events);
    }

    // Tor may take seconds to stop, and a click in between left the proxy on without a Tor behind it.
    [Fact]
    public void The_proxy_cannot_be_switched_on_again_while_disconnecting()
    {
        var events = new List<string>();
        using var client = FakeAdminHelper.CreateConnectedClient(new(), []);
        FakeAdminHelper.Set(client, "_proxyService", new FakeProxy(events));
        WhileTorRuns(client, () =>
        {
            Assert.True(client.CanToggleSystemProxy);

            FakeAdminHelper.Set(client, "_isDisconnecting", true);
            Assert.False(client.CanToggleSystemProxy);
            Assert.False(client.SetSystemProxyEnabled(true));
            Assert.Empty(events);
        });
    }

    // The regular check had seen the proxy as on and put it back after the switch had turned it off. It then
    // stayed on after the session, too.
    [Fact]
    public void The_switch_waits_for_a_check_that_is_putting_the_proxy_back()
    {
        var events = new List<string>();
        using var isChecking = new ManualResetEventSlim();
        using var mayFinish = new ManualResetEventSlim();
        using var client = FakeAdminHelper.CreateConnectedClient(new(), []);
        FakeAdminHelper.Set(client, "_proxyService", new FakeProxy(events)
        {
            IsApplied = true,
            WhilePuttingBack = () => { isChecking.Set(); mayFinish.Wait(); }
        });
        WhileTorRuns(client, () =>
        {
            var check = new Thread(client.VerifySystemProxyStillApplied);
            check.Start();
            Assert.True(isChecking.Wait(TimeSpan.FromSeconds(10)));

            var click = new Thread(() => client.SetSystemProxyEnabled(false));
            click.Start();
            click.Join(TimeSpan.FromMilliseconds(300));
            mayFinish.Set();
            check.Join();
            click.Join();
        });

        Assert.Equal(["proxy put back", "proxy restored"], events);
    }

    [Fact]
    public void The_switch_sets_no_proxy_when_the_session_ends_while_it_waits()
    {
        var events = new List<string>();
        using var client = FakeAdminHelper.CreateConnectedClient(new(), []);
        FakeAdminHelper.Set(client, "_proxyService", new FakeProxy(events));
        var restoring = typeof(OnionHopClient).GetField("_proxyRestoreLock", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(client)!;
        WhileTorRuns(client, () =>
        {
            var click = new Thread(() => client.SetSystemProxyEnabled(true));
            lock (restoring)
            {
                click.Start();
                click.Join(TimeSpan.FromMilliseconds(300));
                FakeAdminHelper.Set(client, "_isDisconnecting", true);
            }

            click.Join();
        });

        Assert.Empty(events);
    }

    // It cannot be set on a Linux desktop without GNOME's or KDE's setting, or in a standard account on macOS.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_log_says_that_the_proxy_is_on_again_only_when_it_is(bool canBeSet)
    {
        var log = new List<string>();
        using var client = FakeAdminHelper.CreateConnectedClient(new(), []);
        FakeAdminHelper.Set(client, "_proxyService", new FakeProxy([]) { CanBeSet = canBeSet });
        client.Log += (_, line) => log.Add(line);

        WhileTorRuns(client, () => client.SetSystemProxyEnabled(true));

        Assert.Equal(canBeSet, log.Any(line => line.StartsWith("System proxy re-enabled", StringComparison.Ordinal)));
    }

    private static void WhileTorRuns(OnionHopClient client, Action check)
    {
        // Any program that runs for a while will do as Tor here.
        using var tor = Process.Start(new ProcessStartInfo(
            OperatingSystem.IsWindows() ? "ping" : "sleep", OperatingSystem.IsWindows() ? "-n 60 127.0.0.1" : "60")
            { CreateNoWindow = true, RedirectStandardOutput = true })!;
        try
        {
            var torService = typeof(OnionHopClient).GetField("_torService", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(client)!;
            typeof(TorService).GetField("_process", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(torService, tor);
            check();
        }
        finally
        {
            tor.Kill();
            tor.WaitForExit();
        }
    }

    // Without Cancel the runtime ends the process as soon as the handler is back.
    [Fact]
    public void A_stop_signal_restores_the_proxy_and_then_quits()
    {
        var events = new List<string>();
        var context = new PosixSignalContext(PosixSignal.SIGTERM);

        OnionHopV3.App.App.OnStopSignal(context, () => events.Add("proxy restored"), () => events.Add("quit"));

        Assert.True(context.Cancel);
        Assert.Equal(["proxy restored", "quit"], events);
    }

    // Closing the console window ended the command line version at once and left a dead proxy behind.
    [Theory]
    [InlineData(PosixSignal.SIGHUP)]
    [InlineData(PosixSignal.SIGTERM)]
    public void A_stop_signal_also_does_so_in_the_command_line_version(PosixSignal signal)
    {
        var events = new List<string>();
        var context = new PosixSignalContext(signal);

        OnionHopV3.Cli.Program.OnStopSignal(context, () => events.Add("proxy restored"), events.Add);

        Assert.True(context.Cancel);
        Assert.Equal(["proxy restored", signal.ToString()], events);
    }
}
