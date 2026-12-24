using System;
using System.Collections.Generic;
using System.IO.Pipes;
using System.Net;
using System.Text.Json;
using OnionHopV3.Core;
using OnionHopV3.Core.Platform;
using OnionHopV3.Core.Platform.Windows;
using OnionHopV3.Core.Services;
using Xunit;

namespace OnionHopV3.Tests.Core;

/// <summary>
/// "DNS leak protection" in Proxy Mode sends every lookup on the computer to Tor. When OnionHop crashed,
/// the rule stayed, and no program could open a website until someone connected and disconnected again.
/// </summary>
public sealed class LeftoverDnsRuleTests
{
    private const string Comment = "OnionHopV3-OnionDnsProxy";
    private static readonly IPEndPoint TorDns = new(IPAddress.Loopback, 53);

    private static object?[] Rule(string name, string comment = Comment) =>
        [new[] { name }, comment, "127.0.0.1", 8, 2, null];

    [Fact]
    public void Only_our_catch_all_rule_without_a_running_Tor_counts_as_left_over()
    {
        Assert.True(WindowsOnionDnsProxyService.IsOwnDeadRule(Rule("."), []));
        Assert.True(WindowsOnionDnsProxyService.IsOwnDeadRule(Rule("."), [new(IPAddress.Loopback, 5353), new(IPAddress.Parse("127.0.0.2"), 53)]));

        Assert.False(WindowsOnionDnsProxyService.IsOwnDeadRule(Rule("."), [TorDns]));
        Assert.False(WindowsOnionDnsProxyService.IsOwnDeadRule(Rule(".onion"), []));
        Assert.False(WindowsOnionDnsProxyService.IsOwnDeadRule(Rule(".", comment: "Company VPN"), []));
    }

    private sealed class FakeDnsRule(Func<bool>? helperRemovedIt = null) : IDnsProxyService
    {
        private volatile bool _set;

        public bool Enable(string nameServerAddress, bool routeAllDns, Action<string> log) => _set = true;
        public void Disable(Action<string> log) => _set = false;
        public bool IsRuleLeftOver() => _set && helperRemovedIt?.Invoke() != true;
    }

    [Fact]
    public async Task The_helper_takes_its_rule_back_when_the_app_is_gone()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var dns = new FakeDnsRule();
        var pipeName = $"onionhop-test-{Guid.NewGuid():N}";
        Task helper;
        await using (var app = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous))
        {
            helper = new AdminHelperServer(persistentMode: false, dns).RunAsync(["--helper", "--pipe", pipeName]);
            await app.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(10));
            var command = JsonSerializer.Serialize(
                new HelperRequest { Command = "EnableOnionDnsProxy", Payload = new AdminHelperDnsProxyRequest { RouteAllDns = true } },
                AdminHelperProtocol.JsonOptions);
            await app.WriteAsync(AdminHelperProtocol.PipeTextEncoding.GetBytes(command + "\n"));
            Assert.True(await app.ReadAsync(new byte[1024]).AsTask().WaitAsync(TimeSpan.FromSeconds(10)) > 0);
            Assert.True(dns.IsRuleLeftOver());
        }

        await helper.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(dns.IsRuleLeftOver());
    }

    [Fact]
    public async Task At_start_the_rule_is_removed_without_a_prompt_or_the_app_says_how()
    {
        if (!FakeAdminHelper.IsUsed)
        {
            return;
        }

        var helpers = new List<FakeAdminHelper>();
        using var client = CreateClientWithLeftoverRule(helpers);

        await client.RemoveLeftoverDnsRuleAsync(mayAskForPermission: false);
        Assert.Empty(helpers);
        Assert.Contains("Press Connect", client.CurrentStatus.StatusMessage);

        await client.RemoveLeftoverDnsRuleAsync(mayAskForPermission: true);
        Assert.Contains("DisableOnionDnsProxy", Assert.Single(helpers).Commands);
        Assert.Contains("Programs can find websites again", client.CurrentStatus.StatusMessage);
        helpers[0].Dispose();
    }

    private static OnionHopClient CreateClientWithLeftoverRule(List<FakeAdminHelper> helpers)
    {
        var client = FakeAdminHelper.CreateConnectedClient(new OnionHopConnectOptions(), helpers);
        FakeAdminHelper.Set(client, "_isConnected", false);
        var dns = new FakeDnsRule(() => helpers.Any(helper => helper.Count("DisableOnionDnsProxy") > 0));
        dns.Enable("127.0.0.1", routeAllDns: true, _ => { });
        FakeAdminHelper.Set(client, "_onionDnsProxyService", dns);
        return client;
    }
}
