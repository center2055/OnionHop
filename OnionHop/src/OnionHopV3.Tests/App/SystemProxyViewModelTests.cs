using System;
using System.IO;
using System.Reflection;
using System.Text.Json.Nodes;
using OnionHopV3.App.ViewModels;
using OnionHopV3.Core;
using Xunit;

namespace OnionHopV3.Tests.App;

/// <summary>
/// "System proxy" and "DNS leak protection" through the real view model: what the next connect does, and
/// what is saved. The rule for all lookups never came into effect while the proxy was off.
/// </summary>
[Collection(OwnBridgesKeptTests.AppState)]
public sealed class SystemProxyViewModelTests
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic;

    [Theory]
    [InlineData(null, true, true)] // A new installation.
    [InlineData("""{"SystemProxyEnabledByDefault":false,"DnsLeakProtectionEnabled":true}""", true, false)] // As 3.12 saved it.
    [InlineData("""{"SystemProxyEnabledByDefault":false}""", true, false)]
    [InlineData("""{"SystemProxyEnabledByDefault":true,"DnsLeakProtectionEnabled":true}""", true, true)]
    [InlineData("""{"SystemProxyEnabledByDefault":true,"DnsLeakProtectionEnabled":false}""", true, false)]
    // The choices made after that stay.
    [InlineData("""{"SystemProxyEnabledByDefault":false,"SystemProxyDefaultsVersion":1,"DnsLeakProtectionEnabled":true}""", false, true)]
    [InlineData("""{"SystemProxyEnabledByDefault":true,"SystemProxyDefaultsVersion":1,"DnsLeakProtectionEnabled":true}""", true, true)]
    public void The_saved_choices_decide_the_next_connect_and_a_session_does_not_change_them(string? saved, bool proxy, bool allDns)
    {
        WithState(saved, (state, path) =>
        {
            // The second round is a session without a system proxy, as in TUN mode.
            foreach (var connected in new[] { false, true, false })
            {
                // The field first: a change of IsConnected fetches bridge data.
                typeof(AppStateViewModel).GetField("_isConnected", Any)!.SetValue(state, connected);
                Call(state, "ApplyClientStatus", new OnionHopClient.StatusUpdate(false, connected, false, "", "", 0, "--", 9050, null));
                Assert.Equal(!connected && proxy, state.SystemProxyEnabled);
                Assert.Equal(allDns, state.DnsLeakProtectionEnabled);

                var options = (OnionHopConnectOptions)Call(state, "BuildConnectOptions")!;
                Assert.Equal(proxy, options.ApplySystemProxyOnConnect);
                Assert.Equal(allDns, options.FullDnsOverTor);

                Call(state, "SaveSettings", false);
                var settings = JsonNode.Parse(File.ReadAllText(path))!;
                Assert.Equal(proxy, (bool)settings["SystemProxyEnabledByDefault"]!);
                Assert.Equal(allDns, (bool)settings["DnsLeakProtectionEnabled"]!);
            }
        });
    }

    [Fact]
    public void DNS_leak_protection_switched_on_again_stays_on()
    {
        string? after = null;
        WithState("""{"SystemProxyEnabledByDefault":false,"DnsLeakProtectionEnabled":true}""", (state, path) =>
        {
            Assert.False(state.DnsLeakProtectionEnabled);
            state.DnsLeakProtectionEnabled = true;
            Call(state, "SaveSettings", false);
            after = File.ReadAllText(path);
        });

        WithState(after, (state, _) => Assert.True(state.DnsLeakProtectionEnabled));
    }

    private static object? Call(AppStateViewModel state, string method, params object?[] args) =>
        typeof(AppStateViewModel).GetMethod(method, Any)!.Invoke(state, args);

    private static void WithState(string? savedSettings, Action<AppStateViewModel, string> check)
    {
        var folder = Directory.CreateDirectory(Path.Combine(SandboxedUserFolders.Root, Guid.NewGuid().ToString("N"))).FullName;
        var path = Path.Combine(folder, "settings.json");
        if (savedSettings != null)
        {
            File.WriteAllText(path, savedSettings);
        }

        var baseDirectory = typeof(AppStateViewModel).Assembly.GetType("OnionHopV3.App.Program")!
            .GetProperty("OverrideBaseDirectory", BindingFlags.Static | BindingFlags.NonPublic)!;
        baseDirectory.SetValue(null, folder);
        try
        {
            using var state = new AppStateViewModel();
            check(state, path);
        }
        finally
        {
            baseDirectory.SetValue(null, null);
        }
    }
}
