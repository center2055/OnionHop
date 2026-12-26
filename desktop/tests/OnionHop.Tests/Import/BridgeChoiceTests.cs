using OnionHop.Core.Import;
using OnionHop.Core.Settings;

namespace OnionHop.Tests.Import;

/// <summary>Four settings of 3.x together said how bridges are used. One test for each row of the table.</summary>
public sealed class BridgeChoiceTests
{
    private const string OwnLine = "203.0.113.1:9001 0123456789ABCDEF0123456789ABCDEF01234567";

    [Theory]
    [InlineData(true, false, "automatic", "automatic", "auto")]
    [InlineData(true, false, "snowflake", "automatic", "auto")]
    [InlineData(true, true, "automatic", "automatic", "auto")]
    [InlineData(true, true, "obfs4", "automatic", "obfs4")]
    [InlineData(true, true, "webtunnel", "automatic", "webtunnel")]
    [InlineData(true, true, "Snowflake", "automatic", "snowflake")]
    [InlineData(true, true, "meek-azure", "automatic", "meek")]
    [InlineData(true, true, "vanilla", "automatic", "plain")]
    [InlineData(null, true, "webtunnel", "automatic", "webtunnel")]
    [InlineData(false, false, "automatic", "never", "auto")]
    [InlineData(false, false, "obfs4", "never", "auto")]
    [InlineData(false, true, "automatic", "always", "auto")]
    [InlineData(false, true, null, "always", "auto")]
    [InlineData(false, true, "obfs4", "obfs4", "auto")]
    [InlineData(false, true, "webtunnel", "webtunnel", "auto")]
    [InlineData(false, true, "snowflake", "snowflake", "auto")]
    [InlineData(false, true, "meek", "meek", "auto")]
    [InlineData(false, true, "meek_lite", "meek", "auto")]
    [InlineData(false, true, "vanilla", "plain", "auto")]
    [InlineData(true, true, "custom", "automatic", "auto")]
    [InlineData(false, true, "custom", "always", "auto")]
    public async Task Smart_Connect_bridges_and_kind_become_one_choice(bool? smart, bool bridges, string? kind, string use, string first)
    {
        using var lab = new ImportLab();
        lab.WithSettings("3.13", ("SmartConnectEnabled", smart), ("UseTorBridges", bridges), ("SelectedBridgeType", kind), ("CustomBridges", ""));

        var (report, settings) = await lab.RunAsync();

        Assert.Equal((use, first), (settings.TextOf(SettingsRegistry.Bridges), settings.TextOf(SettingsRegistry.TryFirst)));
        Assert.DoesNotContain(report.Rows, row => row.Name.StartsWith("bridges.", StringComparison.Ordinal) && row.Reason is not null);
    }

    [Theory]
    [InlineData(true, true, "own")]
    [InlineData(true, false, "own")]
    [InlineData(false, true, "own")]
    [InlineData(false, false, "never")]
    public async Task An_own_list_is_used_if_anything_uses_bridges_issue_70(bool smart, bool bridges, string expected)
    {
        using var lab = new ImportLab();
        lab.WithSettings("3.13", ("SmartConnectEnabled", smart), ("UseTorBridges", bridges), ("BridgeSourceMode", "Custom list"), ("CustomBridges", OwnLine));

        Assert.Equal(expected, (await lab.RunAsync()).Settings.TextOf(SettingsRegistry.Bridges));
    }

    /// <summary>"Own" without a bridge would be a program that never connects.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("# " + OwnLine)]
    public async Task An_own_list_without_a_bridge_that_is_on_is_no_choice(string lines)
    {
        using var lab = new ImportLab();
        lab.WithSettings("3.13", ("SmartConnectEnabled", false), ("SelectedBridgeType", "custom"), ("BridgeSourceMode", "Custom list"), ("CustomBridges", lines));

        Assert.Equal("always", (await lab.RunAsync()).Settings.TextOf(SettingsRegistry.Bridges));
    }

    [Theory]
    [InlineData("conjure", true, "automatic")]
    [InlineData("conjure", false, "always")]
    [InlineData("dnstt", false, "always")]
    public async Task A_kind_that_is_gone_is_named_and_never_becomes_a_direct_try(string kind, bool smart, string expected)
    {
        using var lab = new ImportLab();
        lab.WithSettings("3.13", ("SmartConnectEnabled", smart), ("SelectedBridgeType", kind), ("CustomBridges", ""));

        var (report, settings) = await lab.RunAsync();

        Assert.Equal((expected, "auto"), (settings.TextOf(SettingsRegistry.Bridges), settings.TextOf(SettingsRegistry.TryFirst)));
        Assert.Equal(ImportReason.BridgeKindIsGone, Assert.Single(report.Rows, row => row.Name == "bridges.use").Reason);
    }

    [Theory]
    [InlineData("Tor bridge service only", true)]
    [InlineData("Offline only", true)]
    [InlineData("OnionHop collector only", true)]
    [InlineData("Auto (Tor bridge service -> Offline)", false)]
    [InlineData("Custom list", false)]
    [InlineData(null, false)]
    public async Task A_chosen_source_is_named_because_there_is_only_one_now(string? source, bool isNamed)
    {
        using var lab = new ImportLab();
        lab.WithSettings("3.13", ("BridgeSourceMode", source));

        var (report, _) = await lab.RunAsync();

        Assert.Equal(isNamed, report.Rows.Any(row => (row.Outcome, row.Reason, row.Value) == (ImportOutcome.Gone, ImportReason.OneBridgeSource, source)));
    }
}
