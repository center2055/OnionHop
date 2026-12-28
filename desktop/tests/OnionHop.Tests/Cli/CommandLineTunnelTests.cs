using System.Collections.Immutable;
using OnionHop.Cli;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;
using OnionHop.Tunnel;
using static OnionHop.Core.Contracts;

namespace OnionHop.Tests.Cli;

/// <summary>"connect --mode tun": what it covers, what it needs and what it leaves.</summary>
public sealed class CommandLineTunnelTests : IAsyncLifetime
{
    private readonly CliBench _bench = new();

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => _bench.DisposeAsync();

    [Fact]
    public async Task A_tunnel_without_the_block_says_what_it_covers_and_what_goes_on_past_it_83()
    {
        Assert.Equal(ExitCodes.Success, await _bench.RunAsync("connect", "--mode", "tun", "--block", "off", "--hold", "off"));

        Assert.Contains("The tunnel leads all programs into Tor. What Tor cannot carry, such as calls and some games, is stopped.\n", _bench.Output, StringComparison.Ordinal);
        Assert.Contains("Devices in your own network are reached directly.\n", _bench.Output, StringComparison.Ordinal);
        Assert.Contains("can still get past the tunnel.\n", _bench.Output, StringComparison.Ordinal);
        Assert.Contains("Programs that were online before can keep their old connections past Tor.", _bench.Errors, StringComparison.Ordinal);
        Assert.Contains("start tunnel", _bench.Calls.All);
        Assert.DoesNotContain(_bench.Calls.All, call => call.Contains("block", StringComparison.Ordinal) || call.StartsWith("set proxy", StringComparison.Ordinal));
    }

    /// <summary>The block cuts them, so nobody has to close a program.</summary>
    [Fact]
    public async Task With_the_block_no_old_connection_goes_on_past_Tor_83()
    {
        Assert.Equal(ExitCodes.Success, await _bench.RunAsync("connect", "--mode", "tun", "--hold", "off"));

        Assert.Contains("start tunnel with block", _bench.Calls.All);
        Assert.DoesNotContain("get past the tunnel", _bench.Output, StringComparison.Ordinal);
        Assert.Empty(_bench.Errors);
    }

    [Fact]
    public void With_the_Tor_only_mode_no_rule_leads_past_Tor_94()
    {
        var request = Request(new Coverage.WholeComputer([new(new AppMatcher(MatchKind.Name, "steam.exe"), TrafficPath.Direct)])) with { Block = true };

        var said = string.Join('\n', TunnelSentences.Of(request, isTorOnly: true));

        Assert.DoesNotContain("steam.exe", said, StringComparison.Ordinal);
        Assert.Contains("Tor-only mode is on, so nothing goes past Tor, whatever your settings say.", said, StringComparison.Ordinal);
    }

    /// <summary>Two lines below each other must not say that it is not certain and that it is.</summary>
    [Fact]
    public async Task A_tunnel_that_nobody_is_certain_of_is_not_said_to_be_fine()
    {
        _bench.Connection.OnTunnelCheck = _ => Task.FromResult(TunnelCarrying.NotSure);

        Assert.Equal(ExitCodes.Success, await _bench.RunAsync("connect", "--mode", "tun", "--hold", "off"));

        Assert.Contains("It is not certain that everything goes through the tunnel.\n", _bench.Errors, StringComparison.Ordinal);
        Assert.Contains("The tunnel should lead all programs into Tor.", _bench.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("The tunnel leads", _bench.Output, StringComparison.Ordinal);
    }

    /// <summary>The path of a program shows the name of the user, so only its last part is said.</summary>
    [Fact]
    public void The_rules_of_the_settings_are_said()
    {
        ImmutableArray<AppRule> apps =
        [
            new(new AppMatcher(MatchKind.ExactPath, @"C:\Users\Jane Doe\Games\steam.exe"), TrafficPath.Direct),
            new(new AppMatcher(MatchKind.AppFolder, @"C:\Program Files\Chat\"), TrafficPath.Tor),
            new(new AppMatcher(MatchKind.Name, "spy.exe"), TrafficPath.Blocked),
        ];
        var request = Request(new Coverage.WholeComputer(apps)) with
        {
            Sites = [new(SiteKind.Domain, "bank.example", TrafficPath.Direct), new(SiteKind.AddressRange, "192.0.2.0/24", TrafficPath.Blocked), new(SiteKind.Country, "de", TrafficPath.Direct)],
            AllowHomeNetwork = false,
        };

        Assert.Equal(
            [
                "Past Tor, as your settings say: steam.exe, bank.example, sites in DE.",
                "Blocked, as your settings say: spy.exe, 192.0.2.0/24.",
                "A program that ties itself to your network adapter, as some torrent programs and calls in a browser do, can still get past the tunnel.",
                "Devices in your own network cannot be reached, as your settings say.",
            ],
            TunnelSentences.Of(request).Skip(1));
        Assert.Equal("The tunnel leads only these programs into Tor: Chat.", TunnelSentences.Of(request with { Coverage = new Coverage.SomeApps(apps) }).First());
        Assert.DoesNotContain(TunnelSentences.Of(request with { Block = true }), line => line.Contains("get past the tunnel", StringComparison.Ordinal));
        Assert.Empty(TunnelSentences.Of(request with { Coverage = new Coverage.Browser() }));

        // Without their list they go through Tor like all others (#68).
        Assert.DoesNotContain(TunnelSentences.Of(request, listsLeftOut: ["geoip-de"]), line => line.Contains("DE", StringComparison.Ordinal));
    }

    [Fact]
    public void A_long_list_of_rules_is_cut()
    {
        var request = Request(new Coverage.SomeApps([.. Enumerable.Range(1, 10).Select(number => new AppRule(new AppMatcher(MatchKind.Name, $"a{number}.exe"), TrafficPath.Tor))]));
        Assert.EndsWith("a7.exe, a8.exe and 2 more.", TunnelSentences.Of(request).First(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ReasonCode.AdminDeclined, "Say yes when the system asks, or use --mode proxy")]
    [InlineData(ReasonCode.NoRightsHere, "Start this with sudo, on Windows in a terminal that runs as administrator, or use --mode proxy")]
    public async Task Without_rights_one_sentence_says_what_to_do(ReasonCode code, string help)
    {
        _bench.Connection.Helper.AnswerToPermission = new Reason(code);

        Assert.Equal(ExitCodes.Failure, await _bench.RunAsync("connect", "--mode", "tun"));

        Assert.Contains(help, _bench.Errors.Split('\n')[^2], StringComparison.Ordinal);
        Assert.DoesNotContain("start Tor", _bench.Calls.All);
    }

    /// <summary>Only a new helper can take away what the old one has left, and the user is asked for it when they want to disconnect.</summary>
    [Fact]
    public async Task Disconnect_takes_away_what_a_helper_that_is_gone_has_left()
    {
        using var reader = new SilentReader();
        _bench.Input = reader;
        var run = _bench.StartAsync();
        await reader.Asked;
        reader.Type("connect --mode tun");
        await _bench.SeesAsync("The tunnel leads all programs");
        _bench.Connection.Helper.Lose(new Reason(ReasonCode.TunnelStopped, "The helper has ended."));
        await _bench.SeesAsync("The tunnel ended by itself.");

        reader.Type("disconnect");
        await _bench.UntilAsync(() => _bench.Calls.All.Contains("repair"), "repair");
        reader.Type("quit");

        Assert.Equal(ExitCodes.Success, await run.InTimeAsync());
        Assert.DoesNotContain("`onionhop disconnect`", _bench.Errors, StringComparison.Ordinal);
    }

    private static ConnectionRequest Request(Coverage coverage) =>
        RequestFrom.Settings(AskedSettingsTests.New, OwnBridges.Empty, () => []).Request with { Coverage = coverage };
}
