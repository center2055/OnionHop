using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Net;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Xml.Linq;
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

        /// <summary>While reset, Enable does not come back, like PowerShell on a stalled computer.</summary>
        public volatile ManualResetEventSlim MayEnable = new(initialState: true);
        public readonly ManualResetEventSlim IsEnabling = new();
        public volatile bool TorAnswers;

        public bool IsSet => _set && helperRemovedIt?.Invoke() != true;

        public bool Enable(string nameServerAddress, bool routeAllDns, Action<string> log)
        {
            var mayEnable = MayEnable;
            IsEnabling.Set();
            mayEnable.Wait();
            return _set = true;
        }

        public void Disable(Action<string> log) => _set = false;
        public bool IsRuleLeftOver() => IsSet && !TorAnswers;
    }

    [SupportedOSPlatform("windows")]
    private static async Task<(NamedPipeServerStream App, Task Helper)> StartHelperAsync(IDnsProxyService dns)
    {
        var pipeName = $"onionhop-test-{Guid.NewGuid():N}";
        var app = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var helper = Task.Run(() => new AdminHelperServer(persistentMode: false, dns).RunAsync(["--helper", "--pipe", pipeName]));
        await app.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(10));
        return (app, helper);
    }

    private static async Task SendAllDnsToTorAsync(NamedPipeServerStream app)
    {
        var command = JsonSerializer.Serialize(
            new HelperRequest { Command = "EnableOnionDnsProxy", Payload = new AdminHelperDnsProxyRequest { RouteAllDns = true } },
            AdminHelperProtocol.JsonOptions);
        await app.WriteAsync(AdminHelperProtocol.PipeTextEncoding.GetBytes(command + "\n"));
    }

    private static async Task WaitForAnswerAsync(NamedPipeServerStream app) =>
        Assert.True(await app.ReadAsync(new byte[1024]).AsTask().WaitAsync(TimeSpan.FromSeconds(10)) > 0);

    [Fact]
    public async Task The_helper_takes_its_rule_back_when_the_app_is_gone()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var dns = new FakeDnsRule();
        var (app, helper) = await StartHelperAsync(dns);
        await using (app)
        {
            await SendAllDnsToTorAsync(app);
            await WaitForAnswerAsync(app);
            Assert.True(dns.IsSet);
        }

        await helper.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(dns.IsSet);
    }

    // The app gave up on a helper that was still busy setting the rule, and started another one. The
    // first one then took away the rule of the session that was running by now.
    [Fact]
    public async Task A_helper_that_ends_late_leaves_the_rule_of_the_running_session()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var dns = new FakeDnsRule();
        var firstMayEnable = dns.MayEnable;
        firstMayEnable.Reset();
        var (firstApp, first) = await StartHelperAsync(dns);
        await SendAllDnsToTorAsync(firstApp);
        Assert.True(await Task.Run(() => dns.IsEnabling.Wait(TimeSpan.FromSeconds(10))));
        await firstApp.DisposeAsync();

        dns.MayEnable = new(initialState: true);
        dns.TorAnswers = true;
        var (secondApp, second) = await StartHelperAsync(dns);
        await SendAllDnsToTorAsync(secondApp);
        await WaitForAnswerAsync(secondApp);

        firstMayEnable.Set();
        await first.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.True(dns.IsSet, "All lookups go past Tor in a session with DNS leak protection.");

        dns.TorAnswers = false;
        await secondApp.DisposeAsync();
        await second.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.False(dns.IsSet);
    }

    [Fact]
    public async Task A_connect_that_is_running_keeps_its_rule()
    {
        if (!FakeAdminHelper.IsUsed)
        {
            return;
        }

        var helpers = new List<FakeAdminHelper>();
        using var client = CreateClientWithLeftoverRule(helpers);
        FakeAdminHelper.Set(client, "_isConnecting", true);

        await client.RemoveLeftoverDnsRuleAsync(mayAskForPermission: true);

        Assert.Empty(helpers);
    }

    // The app was connected, and "status" of the command line in an administrator console took its rule away.
    [Fact]
    public async Task A_client_that_set_no_rule_removes_none_when_it_ends()
    {
        var helpers = new List<FakeAdminHelper>();
        var client = FakeAdminHelper.CreateConnectedClient(new OnionHopConnectOptions(), helpers);
        FakeAdminHelper.Set(client, "_isConnected", false);
        var ruleOfTheApp = new FakeDnsRule { TorAnswers = true };
        ruleOfTheApp.Enable("127.0.0.1", routeAllDns: true, _ => { });
        FakeAdminHelper.Set(client, "_onionDnsProxyService", ruleOfTheApp);
        if (FakeAdminHelper.IsUsed)
        {
            Assert.True(await FakeAdminHelper.HelperOf(client).EnsureConnectedAsync());
        }

        client.Dispose();

        Assert.True(ruleOfTheApp.IsSet);
        Assert.All(helpers, helper => Assert.DoesNotContain("DisableOnionDnsProxy", helper.Commands));
    }

    [Fact]
    public void The_messages_are_there_in_every_language()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        string? Text(string file, string key) => XDocument.Load(file).Root!.Elements()
            .SingleOrDefault(e => (string?)e.Attribute(x + "Key") == key)?.Value;

        var files = Directory.GetFiles(Resources.LocalizationIntegrityTests.ResourcesDirectory(), "Strings.*.axaml");
        Assert.Equal(8, files.Length);
        Assert.All(files, file => Assert.False(string.IsNullOrWhiteSpace(Text(file, "Status.DnsRuleLeft"))));
        Assert.All(files, file => Assert.False(string.IsNullOrWhiteSpace(Text(file, "Status.DnsRuleRemoved"))));
        Assert.All(files, file => Assert.False(string.IsNullOrWhiteSpace(Text(file, "Status.TunnelLeft"))));

        var english = files.Single(file => file.EndsWith("Strings.en.axaml", StringComparison.Ordinal));
        Assert.Equal(OnionHopClient.DnsRuleLeftMessage, Text(english, "Status.DnsRuleLeft"));
        Assert.Equal(OnionHopClient.DnsRuleRemovedMessage, Text(english, "Status.DnsRuleRemoved"));
        Assert.Equal(OnionHopClient.TunnelLeftMessage, Text(english, "Status.TunnelLeft"));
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
        Assert.Equal(OnionHopClient.DnsRuleLeftMessage, client.CurrentStatus.StatusMessage);

        await client.RemoveLeftoverDnsRuleAsync(mayAskForPermission: true);
        Assert.Contains("DisableOnionDnsProxy", Assert.Single(helpers).Commands);
        // Not "programs find websites again": on a blocked network they still may not.
        Assert.Equal("Removed a DNS rule that an earlier session had left behind. Name lookups work again.", client.CurrentStatus.StatusMessage);
        helpers[0].Dispose();
    }

    // Nobody watches the helper in Proxy Mode. When it had crashed, the disconnect could not remove the rule,
    // and Home said "Traffic is back to normal" while no program found a website.
    [Fact]
    public async Task A_disconnect_without_the_helper_says_that_the_rule_is_still_there()
    {
        if (!FakeAdminHelper.IsUsed)
        {
            return;
        }

        var helpers = new List<FakeAdminHelper>();
        using var client = CreateClientWithLeftoverRule(helpers);
        FakeAdminHelper.Set(client, "_isConnected", true);
        FakeAdminHelper.Set(client, "_dnsRuleMayBeSet", true);
        Assert.True(await FakeAdminHelper.HelperOf(client).EnsureConnectedAsync());
        helpers[0].Dispose();

        await FakeAdminHelper.CallAsync(client, "DisconnectAsync", true);

        Assert.True(await FakeAdminHelper.WaitUntilAsync(() => client.CurrentStatus.StatusMessage == OnionHopClient.DnsRuleLeftMessage),
            "Home says: " + client.CurrentStatus.StatusMessage);
        Assert.False(client.CurrentStatus.IsConnected);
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
