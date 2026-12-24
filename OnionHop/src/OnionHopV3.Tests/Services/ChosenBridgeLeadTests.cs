using OnionHopV3.Core;
using OnionHopV3.Core.Services;
using Xunit;
using Strategy = OnionHopV3.Core.Services.SmartConnectAdvisor.Strategy;

namespace OnionHopV3.Tests.Services;

/// <summary>
/// With Smart Connect on, the bridge type the user picked used to change nothing: the plan built its
/// own list, first in the CLI (#89) and until 3.13 in the app. The picked type now goes first and the
/// plan follows as the fallback.
/// </summary>
public sealed class ChosenBridgeLeadTests
{
    private const string SnowflakeLines = "snowflake 192.0.2.3:80 A url=https://x.test fronts=a.test";

    private static Strategy Bridge(string transport) =>
        new($"bridge:{transport}", "plan", new OnionHopConnectOptions { UseTorBridges = true, SelectedBridgeType = transport });

    private static readonly Strategy[] IranPlan =
    [
        Bridge("webtunnel"),
        Bridge("snowflake"),
        Bridge("obfs4"),
        Bridge("meek"),
        new("direct", "plan", new OnionHopConnectOptions())
    ];

    // Tor ships its own Snowflake lines for this country.
    private static IReadOnlyList<Strategy> ChinaPlan() => SmartConnectAdvisor.BuildStrategiesForRisk(
        new OnionHopConnectOptions { CensorshipCountryCode = "cn" },
        SmartConnectAdvisor.RiskLevel.Severe,
        ["webtunnel", "snowflake", "obfs4"],
        new Dictionary<string, IReadOnlyList<string>> { ["snowflake"] = [SnowflakeLines] });

    private static OnionHopConnectOptions Picked(string bridgeType) =>
        new() { UseTorBridges = true, SelectedBridgeType = bridgeType };

    private static IReadOnlyList<Strategy> Order(OnionHopConnectOptions options)
    {
        var (chosen, rest) = SmartConnectAdvisor.TakeChosenBridge(IranPlan, options);
        Assert.NotNull(chosen);
        return [chosen, .. rest];
    }

    [Fact]
    public void The_chosen_bridge_goes_first_and_is_not_tried_twice()
    {
        var order = Order(Picked("obfs4") with { CustomSniHosts = "a.example" });

        Assert.Equal(
            ["bridge:obfs4", "bridge:webtunnel", "bridge:snowflake", "bridge:meek", "direct"],
            order.Select(strategy => strategy.Name));
    }

    [Fact]
    public void The_chosen_attempt_keeps_the_users_options_with_smart_connects_budget()
    {
        var lead = Order(Picked("snowflake") with
        {
            CustomSniHosts = "front.example",
            BridgeSourceMode = OnionHopConnectOptions.BridgeSourceCollectorOnly
        })[0];

        Assert.True(lead.Options.UseTorBridges);
        Assert.Equal("front.example", lead.Options.CustomSniHosts);
        Assert.Equal(OnionHopConnectOptions.BridgeSourceCollectorOnly, lead.Options.BridgeSourceMode);
        Assert.Equal(SmartConnectAdvisor.BridgeAttemptTimeoutSeconds, lead.Options.SmartConnectAttemptTimeoutSeconds);
    }

    [Fact]
    public void The_chosen_attempt_keeps_the_pinned_exit_relay()
    {
        const string fingerprint = "ABCDEF0123456789ABCDEF0123456789ABCDEF01";

        var lead = Order(Picked("obfs4") with { ExitNodeFingerprint = fingerprint, StrictManualExitNodeFingerprint = false })[0];

        Assert.Equal(fingerprint, lead.Options.ExitNodeFingerprint);
        Assert.False(lead.Options.StrictManualExitNodeFingerprint);
    }

    [Fact]
    public void Meek_azure_replaces_the_plans_meek()
    {
        var order = Order(Picked("meek-azure"));

        Assert.Equal("bridge:meek-azure", order[0].Name);
        Assert.DoesNotContain(order, strategy => strategy.Name == "bridge:meek");
        Assert.Equal(IranPlan.Length, order.Count);
    }

    [Theory]
    [InlineData("automatic")]
    [InlineData("custom")]
    [InlineData("")]
    public void Without_a_picked_type_the_plan_stays_as_it_is(string bridgeType)
    {
        var (chosen, rest) = SmartConnectAdvisor.TakeChosenBridge(IranPlan, Picked(bridgeType));

        Assert.Null(chosen);
        Assert.Same(IranPlan, rest);
    }

    [Fact]
    public void A_type_saved_while_bridges_are_off_is_not_a_pick()
    {
        // Every install from before 3.13 has the old default "obfs4" saved.
        var (chosen, rest) = SmartConnectAdvisor.TakeChosenBridge(IranPlan, Picked("obfs4") with { UseTorBridges = false });

        Assert.Null(chosen);
        Assert.Same(IranPlan, rest);
    }

    [Fact]
    public void Their_own_bridge_list_beats_the_type_next_to_it()
    {
        var ownList = Picked("obfs4") with
        {
            BridgeSourceMode = OnionHopConnectOptions.BridgeSourceCustom,
            CustomBridges = "webtunnel 192.0.2.7:443 url=https://example.org/path"
        };

        Assert.Null(SmartConnectAdvisor.TakeChosenBridge(IranPlan, ownList).Chosen);
        // With nothing in the list there is only the type to go by, and an empty list is no source for it.
        var (chosen, rest) = SmartConnectAdvisor.TakeChosenBridge(IranPlan, ownList with { CustomBridges = " " });
        Assert.Equal("bridge:obfs4", chosen?.Name);
        Assert.Equal(OnionHopConnectOptions.BridgeSourceAuto, chosen?.Options.BridgeSourceMode);
        Assert.DoesNotContain(rest, strategy => strategy.Name == "bridge:obfs4");
    }

    [Fact]
    public void Tors_lines_for_the_country_are_taken_over()
    {
        var chosen = SmartConnectAdvisor.TakeChosenBridge(ChinaPlan(), Picked("snowflake")).Chosen;

        Assert.Equal(SnowflakeLines, chosen?.Options.CountryBridgeLines);
        Assert.Equal("cn", chosen?.Options.CensorshipCountryCode);
    }

    [Fact]
    public void Tors_lines_do_not_replace_what_the_user_set()
    {
        OnionHopConnectOptions[] own =
        [
            Picked("snowflake") with { CustomSniHosts = "front.example" },
            Picked("snowflake") with { UseSnowflakeAmp = true },
            Picked("snowflake") with { BridgeSourceMode = OnionHopConnectOptions.BridgeSourceCollectorOnly }
        ];

        Assert.All(own, options =>
        {
            var chosen = SmartConnectAdvisor.TakeChosenBridge(ChinaPlan(), options).Chosen;
            Assert.NotNull(chosen);
            Assert.Null(chosen.Options.CountryBridgeLines);
            Assert.Equal("cn", chosen.Options.CensorshipCountryCode);
        });

        // Their own way may fail there, so Tor's lines stay in the plan behind it.
        Assert.All(own, options => Assert.Contains(
            SmartConnectAdvisor.TakeChosenBridge(ChinaPlan(), options).Fallback,
            strategy => strategy.Name == "bridge:snowflake" && strategy.Options.CountryBridgeLines != null));
    }

    [Fact]
    public void The_plans_own_attempt_stays_only_where_it_uses_other_bridges_or_fronts()
    {
        bool Stays(OnionHopConnectOptions options, string name) => SmartConnectAdvisor
            .TakeChosenBridge(IranPlan, options).Fallback.Any(strategy => strategy.Name == name);

        Assert.True(Stays(Picked("snowflake") with { CustomSniHosts = "front.example" }, "bridge:snowflake"));
        Assert.True(Stays(Picked("obfs4") with { BridgeSourceMode = OnionHopConnectOptions.BridgeSourceCollectorOnly }, "bridge:obfs4"));
        Assert.False(Stays(Picked("obfs4") with { CustomSniHosts = "front.example" }, "bridge:obfs4"));
        Assert.False(Stays(Picked("snowflake"), "bridge:snowflake"));
    }

    [Fact]
    public void A_recent_failure_does_not_move_the_picked_type()
    {
        var (chosen, rest) = SmartConnectAdvisor.TakeChosenBridge(IranPlan, Picked("obfs4"));

        var fallback = SmartConnectAdvisor.DemoteRecentlyFailed(rest, new HashSet<string> { "obfs4", "webtunnel" });

        Assert.Equal("bridge:obfs4", chosen?.Name);
        Assert.Equal(
            ["bridge:snowflake", "bridge:meek", "direct", "bridge:webtunnel"],
            fallback.Select(strategy => strategy.Name));
    }

    [Fact]
    public void Nothing_to_say_when_the_picked_type_connected_or_none_was_picked()
    {
        Assert.Null(SmartConnectAdvisor.DescribeChosenBridgeFallback(Picked("obfs4"), Bridge("obfs4")));
        Assert.Null(SmartConnectAdvisor.DescribeChosenBridgeFallback(Picked("automatic"), Bridge("snowflake")));
        Assert.Null(SmartConnectAdvisor.DescribeChosenBridgeFallback(Picked("obfs4") with { UseTorBridges = false }, IranPlan[^1]));
    }

    [Fact]
    public void The_note_says_what_was_used_instead()
    {
        Assert.Equal(
            "Note: obfs4 bridges did not get through on this network, so Smart Connect used snowflake bridges.",
            SmartConnectAdvisor.DescribeChosenBridgeFallback(Picked("obfs4"), Bridge("snowflake")));
        Assert.Equal(
            "Note: obfs4 bridges did not get through on this network, so Smart Connect connected without a bridge.",
            SmartConnectAdvisor.DescribeChosenBridgeFallback(Picked("obfs4"), IranPlan[^1]));
        // The longest names still fit the Latest activity line on Home.
        Assert.InRange(SmartConnectAdvisor.DescribeChosenBridgeFallback(Picked("meek-azure"), IranPlan[^1])!.Length, 1, 140);
        Assert.InRange(SmartConnectAdvisor.DescribeChosenBridgeFallback(Picked("meek-azure"), Bridge("automatic"))!.Length, 1, 140);
    }
}
