using System.Net;
using System.Net.Sockets;
using System.Runtime.Versioning;
using Microsoft.Win32;
using OnionHopV3.Core;
using OnionHopV3.Core.Platform.Windows;
using Xunit;

namespace OnionHopV3.Tests.Lab;

/// <summary>The system proxy in the real registry, and what a program that asks Windows for it gets.</summary>
[Collection(LabComputer.OneAfterTheOther)]
[SupportedOSPlatform("windows")]
public sealed class WindowsSystemProxyTests : IDisposable
{
    private const string Foreign = "proxy.example.com:8080";
    private const int HttpPort = 9080;

    private readonly RegistryKey _settings =
        Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings");
    private readonly (string? Server, int Enabled) _before;
    private readonly int _torPort = LabComputer.FreePort();

    public WindowsSystemProxyTests() => _before = Setting;

    public void Dispose()
    {
        Setting = _before;
        _settings.Dispose();
    }

    [LabTheory("windows")]
    [InlineData(null, 0)]
    [InlineData(Foreign, 0)]
    [InlineData(Foreign, 1)]
    public void A_session_that_ends_normally_puts_the_setting_from_before_back(string? server, int enabled)
    {
        Setting = (server, enabled);
        var session = new WindowsProxyService();

        session.ApplyTorProxy(_torPort, HttpPort, _ => { });
        Assert.True(Setting == (WindowsProxyService.BuildProxyValue(_torPort, HttpPort), 1), "The registry does not hold the proxy of OnionHop.");
        Assert.True(LabComputer.WaitFor(() => ProxyForPrograms() == $"http://127.0.0.1:{HttpPort}/", 10), "A program that asks Windows for the proxy does not get the one of OnionHop.");

        session.RestorePreviousProxy(_ => { });
        Assert.True(Setting == (server, enabled), "The setting from before the session was not put back.");
        Assert.True(LabComputer.WaitFor(() => ProxyForPrograms() == (enabled == 1 ? $"http://{Foreign}/" : "http://www.example.com/"), 10),
            "A program that asks Windows for the proxy does not get the one from before the session.");
    }

    [LabFact("windows")]
    public void The_proxy_of_a_crashed_session_is_switched_off()
    {
        Crash();

        StartOnionHop();

        Assert.True(Setting.Enabled == 0, "Nobody listens at the proxy a crashed session left, but it is still on after the next start.");
        Assert.True(LabComputer.WaitFor(() => ProxyForPrograms() == "http://www.example.com/", 10), "Programs still get the dead proxy from Windows.");
    }

    [LabFact("windows")]
    public void The_proxy_of_another_OnionHop_that_is_connected_is_left_alone()
    {
        Crash();
        var left = Setting;
        using var tor = new TcpListener(IPAddress.Loopback, _torPort);
        tor.Start();

        StartOnionHop();

        Assert.True(Setting == left, "Somebody listens at the proxy, such as the command line version, but it was switched off. Traffic would now go out directly.");
    }

    [LabFact("windows")]
    public void Two_OnionHops_do_not_take_the_proxy_from_each_other()
    {
        Setting = (null, 0);
        var app = new WindowsProxyService();
        app.ApplyTorProxy(_torPort, HttpPort, _ => { });
        using var torOfTheCommandLine = new TcpListener(IPAddress.Loopback, 0);
        torOfTheCommandLine.Start();
        var commandLine = new WindowsProxyService();
        commandLine.ApplyTorProxy(((IPEndPoint)torOfTheCommandLine.LocalEndpoint).Port, null, _ => { });
        var second = Setting;

        Assert.False(app.ReapplyIfLost(_torPort, HttpPort, _ => { }));
        Assert.True(Setting == second, "The regular check of the first OnionHop replaced the proxy of the second one, which works.");

        // Nobody listens at the proxy of the first one any more.
        commandLine.RestorePreviousProxy(_ => { });
        Assert.True(Setting.Enabled == 0, "The second OnionHop put back the proxy of the first one, which has ended.");
    }

    [LabFact("windows")]
    public void The_proxy_of_another_program_is_left_alone()
    {
        Setting = (Foreign, 1);

        StartOnionHop();

        Assert.True(Setting == (Foreign, 1), "A proxy that is not from OnionHop was changed.");
    }

    [LabFact("windows")]
    public void A_whole_session_after_a_crash_leaves_no_proxy_behind()
    {
        Setting = (null, 0);
        Crash();

        StartOnionHop();
        var session = new WindowsProxyService();
        session.ApplyTorProxy(_torPort, HttpPort, _ => { });
        session.RestorePreviousProxy(_ => { });

        Assert.True(Setting.Enabled == 0, "After a crash and a normal session the proxy is still on, and nobody listens there.");
    }

    private static void StartOnionHop()
    {
        using var client = new OnionHopClient();
        client.ClearLeftoverSystemProxy();
    }

    private void Crash() => new WindowsProxyService().ApplyTorProxy(_torPort, HttpPort, _ => { });

    private (string? Server, int Enabled) Setting
    {
        get => (_settings.GetValue("ProxyServer") as string, _settings.GetValue("ProxyEnable") as int? ?? 0);
        set
        {
            _settings.SetValue("ProxyEnable", value.Enabled, RegistryValueKind.DWord);
            if (value.Server == null)
            {
                _settings.DeleteValue("ProxyServer", throwOnMissingValue: false);
            }
            else
            {
                _settings.SetValue("ProxyServer", value.Server, RegistryValueKind.String);
            }
        }
    }

    // In a new program each time, because a program may remember the answer.
    private static string ProxyForPrograms() =>
        LabComputer.Run("powershell", "-NoProfile", "-Command", "[Net.WebRequest]::GetSystemWebProxy().GetProxy('http://www.example.com/').AbsoluteUri").Output;
}
