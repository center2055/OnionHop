using OnionHop.App.Tests.Shell;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;
using OnionHop.Tunnel;

namespace OnionHop.App.Tests.Home;

/// <summary>
/// What Home says while Tor is away and when everything ends. The proxy and the tunnel stay until the user disconnects, so
/// what is offline then depends on whether the tunnel stands, and only without it on the block.
/// </summary>
public sealed class AwayTests
{
    private const string Offline = "Your Tor apps are offline until Tor is back", Unsure = "Do not rely on Tor right now", Blocked = "The internet is blocked until Tor is back",
        Open = "Nothing goes through Tor right now", Undoing = "Putting your network settings back", NoInternet = "There is no internet right now", Stopped = "The tunnel stopped",
        Lost = "The connection was lost. OnionHop tries again by itself.";

    private const string All = "Everything connects without Tor.", Others = "Other apps connect without Tor.", Some = "Some apps connect without Tor.", Nothing = "Nothing leaves without Tor.", Silent = "",
        NoNames = "Other apps connect without Tor, but cannot look up websites now.";

    private static readonly IReadOnlyList<string> States = ["reconnecting", "no internet", "failed", "disconnecting"], Modes = ["apps", "computer", "most of it"];

    /// <summary>State, mode, tunnel, block, headline, the end of the sentence, and what is said below the relays.</summary>
    public static TheoryData<string, string, string, string, string, string, string> Table => new()
    {
        { "reconnecting", "apps", "stands", "on, off", Offline, Lost, Others },
        { "reconnecting", "apps", "unsure", "on", Offline, Lost, Others },
        { "reconnecting", "apps", "unsure", "off", Unsure, Lost, Others },
        { "reconnecting", "apps", "gone", "on", Offline, Lost, NoNames },
        { "reconnecting", "computer", "stands", "off", "Your computer is offline until Tor is back", Lost, Silent },
        { "reconnecting", "computer", "unsure", "off", Unsure, Lost, Silent },
        { "reconnecting", "computer", "stands, unsure, gone", "on", Blocked, Lost, Nothing },
        { "reconnecting", "most of it", "stands", "off", Offline, Lost, Some },
        { "reconnecting", "most of it", "unsure", "off", Unsure, Lost, Some },
        { "reconnecting", "most of it", "stands, unsure", "on", Offline, Lost, Some },
        { "reconnecting", "most of it", "gone", "on", Blocked, Lost, Nothing },
        { "reconnecting", "apps, computer, most of it", "gone", "off", Open, Lost, All },

        { "no internet", "apps, computer, most of it", "stands, unsure", "off", NoInternet, "If this Wi-Fi asks you to sign in, disconnect first.", Silent },
        { "no internet", "apps, computer, most of it", "gone", "off", NoInternet, "OnionHop connects as soon as it is back.", Silent },
        { "no internet", "apps, computer, most of it", "stands, unsure, gone", "on", NoInternet, "If this Wi-Fi asks you to sign in, restore the internet first.", Silent },

        { "failed", "apps, computer, most of it", "gone", "off", Stopped, "Another VPN may be in the way.", All },
        { "failed", "apps", "gone", "on", Stopped, "Your Tor apps stay offline.", NoNames },
        { "failed", "computer, most of it", "gone", "on", Stopped, "The internet stays blocked.", Nothing },

        { "disconnecting", "apps", "stands, unsure", "on, off", Undoing, "", Others },
        { "disconnecting", "apps", "gone", "on", Undoing, "", NoNames },
        { "disconnecting", "computer", "stands, unsure", "off", Undoing, "", Silent },
        { "disconnecting", "computer", "stands, unsure, gone", "on", Undoing, "", Nothing },
        { "disconnecting", "most of it", "stands, unsure", "on, off", Undoing, "", Some },
        { "disconnecting", "most of it", "gone", "on", Undoing, "", Nothing },
        { "disconnecting", "apps, computer, most of it", "gone", "off", Undoing, "", All },
    };

    [Theory]
    [MemberData(nameof(Table))]
    public void No_sentence_promises_too_much_or_frightens_for_nothing(string state, string modes, string tunnels, string blocks, string headline, string follows, string note)
    {
        foreach (var (mode, tunnel, isBlocked) in from mode in Parts(modes) from tunnel in Parts(tunnels).SelectMany(Meant) from block in Parts(blocks) select (mode, tunnel, block == "on"))
        {
            var home = Homes.Show(In(state, mode, tunnel, isBlocked), Homes.Settings(mode == "apps" ? CoverageMode.Apps : CoverageMode.Computer));

            Assert.Equal((headline, note), (home.Headline, home.Note));
            Assert.EndsWith(follows, home.Sentence, StringComparison.Ordinal);
        }
    }

    /// <summary>A tunnel that has stopped does not stand, so for that failure there are fewer.</summary>
    [Fact]
    public void Every_combination_has_one_row_in_the_table()
    {
        var wanted = from state in States from mode in Modes from tunnel in state == "failed" ? "gone".Split(',') : ["stands", "unsure", "gone"] from block in "on,off".Split(',') select (state, mode, tunnel, block);
        var rows = from row in Table.Select(row => row.Data) from mode in Parts(row.Item2) from tunnel in Parts(row.Item3) from block in Parts(row.Item4) select (row.Item1, mode, tunnel, block);

        Assert.Equal(wanted.Order(), rows.Order());
    }

    /// <summary>No tunnel stands there, but the browser still asks the proxy, which has no way out.</summary>
    [Theory]
    [InlineData("reconnecting", true, "Your browser is offline until Tor is back", Others)]
    [InlineData("reconnecting", false, Offline, "Everything else connects without Tor.")]
    [InlineData("disconnecting", true, Undoing, Others)]
    [InlineData("disconnecting", false, Undoing, All)]
    public void Without_a_tunnel_it_depends_on_the_proxy_of_the_system(string state, bool isProxyOn, string headline, string note)
    {
        var home = Homes.Show(In(state, "browser", TunnelCarrying.NotApplicable, isBlocked: false) with { SystemProxyOn = isProxyOn });

        Assert.Equal((headline, note), (home.Headline, home.Note));
    }

    /// <summary>The page of the Wi-Fi does not come through a proxy that has no way out either.</summary>
    [Theory]
    [InlineData(true, "OnionHop connects as soon as it is back. If this Wi-Fi asks you to sign in, disconnect first.")]
    [InlineData(false, "OnionHop connects as soon as it is back.")]
    public void A_browser_that_still_asks_us_cannot_sign_in_to_a_public_network(bool isProxyOn, string sentence) =>
        Assert.Equal(sentence, Homes.Show(In("no internet", "browser", TunnelCarrying.NotApplicable, isBlocked: false) with { SystemProxyOn = isProxyOn }).Sentence);

    /// <summary>A changed setting starts Tor again, and a failure can leave the proxy behind. In both the browser still asks OnionHop.</summary>
    [Fact]
    public void As_long_as_the_proxy_of_the_system_leads_to_us_the_browser_does_not_go_past_Tor()
    {
        foreach (var now in new[] { Snapshots.Preparing, Snapshots.Connecting, Snapshots.Checking, Homes.Failed(ReasonCode.EngineStopped) with { CleanUpNeeded = true } })
        {
            var asked = now with { Coverage = new Coverage.Browser() };

            Assert.Equal(Others, Homes.Show(asked with { SystemProxyOn = true }).Note);
            Assert.Contains("verything connects without Tor.", Homes.Show(asked).Note, StringComparison.Ordinal);
        }

        // The tunnel comes only when Tor works, and until then the old proxy stays.
        Assert.Equal(Others, Homes.Show(Snapshots.Connecting with { Coverage = new Coverage.WholeComputer([]), SystemProxyOn = true }, Homes.Settings(CoverageMode.Computer)).Note);
    }

    /// <summary>A changed setting starts Tor again in a tunnel that stands. The headline only says how far Tor is, and without the block nothing else would say why no page opens.</summary>
    [Theory]
    [InlineData("computer", TunnelCarrying.Yes, Nothing)]
    [InlineData("computer", TunnelCarrying.NotSure, Silent)]
    [InlineData("most of it", TunnelCarrying.Yes, Some)]
    [InlineData("apps", TunnelCarrying.Yes, Others)]
    public void While_Tor_starts_again_in_the_tunnel_the_page_says_what_waits_for_it(string mode, TunnelCarrying tunnel, string note)
    {
        var settings = Homes.Settings(mode == "apps" ? CoverageMode.Apps : CoverageMode.Computer);

        Assert.All([Snapshots.Preparing, Snapshots.Connecting, Snapshots.Checking], now => Assert.Equal(note, Homes.Show(In("", mode, tunnel, isBlocked: false) with { State = now.State }, settings).Note));
    }

    [Fact]
    public void Websites_that_were_left_out_are_said_only_while_there_is_a_way_for_them()
    {
        var settings = Homes.Settings(CoverageMode.Apps).With(SettingsRegistry.Sites, [new SiteRule(SiteKind.Domain, "example.org", TrafficPath.Direct)]);

        Assert.Equal("Other apps and some websites connect without Tor.", Homes.Show(In("reconnecting", "apps", TunnelCarrying.Yes, isBlocked: true), settings).Note);
        Assert.Equal(NoNames, Homes.Show(In("reconnecting", "apps", TunnelCarrying.No, isBlocked: true), settings).Note);
        Assert.Equal("Some websites open without Tor.", Homes.Show(In("reconnecting", "computer", TunnelCarrying.Yes, isBlocked: false), settings.With(SettingsRegistry.Coverage, CoverageMode.Computer)).Note);
    }

    private static string[] Parts(string list) => list.Split(", ");

    private static TunnelCarrying[] Meant(string tunnel) => tunnel switch
    {
        "stands" => [TunnelCarrying.Yes],
        "unsure" => [TunnelCarrying.NotSure],
        _ => [TunnelCarrying.No, TunnelCarrying.NotApplicable],
    };

    private static Snapshot In(string state, string mode, TunnelCarrying tunnel, bool isBlocked) => Homes.In(state switch
    {
        "reconnecting" => new ConnectionState.Reconnecting(new Reason(ReasonCode.EngineStopped), null, null),
        "no internet" => new ConnectionState.NoInternet(Homes.Noon),
        "failed" => new ConnectionState.Failed(FailureReport.Of(new Reason(ReasonCode.TunnelStopped))),
        _ => new ConnectionState.Disconnecting(),
    }) with
    {
        Coverage = mode switch
        {
            "apps" => new Coverage.SomeApps(Homes.Apps),
            "computer" => new Coverage.WholeComputer([]),
            "most of it" => new Coverage.WholeComputer([Homes.App("game.exe", TrafficPath.Direct)]),
            _ => new Coverage.Browser(),
        },
        Tunnel = tunnel,
        TrafficBlocked = isBlocked,
        BlocksOnlyApps = isBlocked && mode == "apps",
    };
}
