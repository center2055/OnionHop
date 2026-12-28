using System.Net;
using System.Net.NetworkInformation;
using OnionHop.App.Languages;
using OnionHop.App.Settings;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Net;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;
using OnionHop.Tunnel;

namespace OnionHop.App.Tests.Settings;

/// <summary>
/// 3.8.3: people switched things on that did nothing and nobody told them. So what a row says about its effect is compared
/// here with what the connection really does.
/// </summary>
public sealed class RowReasonsTests
{
    private static readonly NetworkCard Card = new("Ethernet", "", NetworkInterfaceType.Ethernet, IsUp: true, HasGateway: true, [IPAddress.Parse("192.0.2.7")]);

    private static readonly bool[] OffAndOn = [false, true];

    private static readonly SettingsFacts Facts = new(SystemKind.Windows, UpdateChannel.Stable);

    private static AppSettings New { get; } = AppSettings.New(SystemKind.Windows);

    /// <summary>Every row that the connection has heard of, so all but those that are only about the app.</summary>
    public static TheoryData<string> OfTheConnection =>
    [
        .. SettingsTable.Rows.Where(row => row.Setting is not null && row.Group >= SettingsGroup.Connection || row.Id == RowId.ShareLan).Select(row => row.Id)

            // Alone it is refused, because there is no name yet.
            .Except([RowId.UpstreamPassword])
            .Select(id => $"{id}"),
    ];

    [Theory]
    [MemberData(nameof(OfTheConnection))]
    public void A_row_says_when_a_change_counts(string id)
    {
        var row = SettingsTable.Rows.First(row => row.Id == Enum.Parse<RowId>(id));
        var before = Changes.Ready(row, New);
        var (old, now) = (RequestOf(before), RequestOf(Changes.With(row, before)));

        var change = RequestChange.Between(old, now);

        Assert.Equal(row.Counts == Counts.ReconnectsTor, change.Engine);
        Assert.Equal(row.Counts == Counts.AtOnce, !change.Engine && (change.Exit || change.Cover || change.Tunnel));
        Assert.Equal(change.Engine, SettingsText.Reconnects(before, Changes.With(row, before), Facts with { Connection = new ConnectionFacts(IsOn: true, null, null) }, Texts.Of(Language.English)));
        Assert.NotEqual(old, now);
    }

    /// <summary>The login for a proxy that is off is stored and does nothing, so nobody has to be warned.</summary>
    [Fact]
    public void What_counts_neither_before_nor_after_reconnects_nothing()
    {
        var facts = Facts with { Connection = new ConnectionFacts(IsOn: true, null, null) };
        var before = New.With(SettingsRegistry.UpstreamAddress, new ProxyAddress("proxy.example", 1080)).With(SettingsRegistry.UpstreamLogin, new ProxyLogin("jane", "secret"));

        Assert.False(RequestChange.Between(RequestOf(before), RequestOf(New)).Engine);
        Assert.False(SettingsText.Reconnects(before, New, facts, Texts.Of(Language.English)));
        Assert.False(SettingsText.Reconnects(before.With(SettingsRegistry.SocksPort, 9150), New, Facts, Texts.Of(Language.English)));
    }

    /// <summary>Whatever the connection leaves aside, its row gives a reason or says it in its hint.</summary>
    [Fact]
    public void What_a_connection_leaves_aside_says_so_in_its_row()
    {
        var silent = from settings in Combinations()
                     from unused in RequestFrom.Settings(settings, OwnBridges.Empty, () => [Card]).Unused
                     where !Says(settings, unused)
                     select $"{unused} with {settings.Get(SettingsRegistry.Bridges)}, {settings.Get(SettingsRegistry.Engine)}, {settings.Get(SettingsRegistry.UpstreamType)}";

        Assert.Empty(silent.Distinct());
    }

    /// <summary>The other way round: a row that says it has no effect must be right.</summary>
    [Fact]
    public void What_says_that_it_has_no_effect_has_none()
    {
        RowId[] asked = [RowId.TryFirst, RowId.Fronts, RowId.AmpCache, RowId.EntryCountry, RowId.EntryRelay, RowId.TorIpv6];

        var wrong = from settings in Combinations().Where(settings => settings.Get(SettingsRegistry.Engine) == TorEngineKind.Classic)
                    from row in SettingsTable.Rows
                    where asked.Contains(row.Id) && settings.IsChanged(row.Setting!) && WhyNot(row.Id, settings) is not null
                    let without = RequestOf(settings.WithDefault(row.Setting!))
                    let change = RequestChange.Between(RequestOf(settings), without)

                    // It stands in the request too, but the connection says that it leaves it aside. Without bridges nobody asks.
                    where change.Engine && !IsLeftAside(settings, row.Setting!) && settings.Get(SettingsRegistry.Bridges) != BridgeUse.Never
                    select $"{row.Id} with {settings.Get(SettingsRegistry.Bridges)}";

        Assert.Empty(wrong.Distinct());
    }

    [Theory]
    [InlineData(RowId.Block, CoverageMode.Browser, "Only with “Some apps” or “Whole computer”.")]
    [InlineData(RowId.Block, CoverageMode.Computer, null)]
    [InlineData(RowId.TunnelMtu, CoverageMode.Browser, "Only with “Some apps” or “Whole computer”.")]
    [InlineData(RowId.TunnelMtu, CoverageMode.Apps, null)]
    [InlineData(RowId.SystemProxy, CoverageMode.Computer, "Only with “Only your browser”.")]
    [InlineData(RowId.SystemProxy, CoverageMode.Browser, null)]
    [InlineData(RowId.HomeNetwork, CoverageMode.Browser, null)]
    [InlineData(RowId.ShareInterface, CoverageMode.Browser, "Only with “LAN sharing”.")]
    [InlineData(RowId.ExitMayChange, CoverageMode.Browser, "Only if you have chosen an exit.")]
    internal void What_needs_something_else_names_it(RowId row, CoverageMode mode, string? why) =>
        Assert.Equal(why, WhyNot(row, New.With(SettingsRegistry.Coverage, mode)));

    /// <summary>#97: on Windows there is only one, and on Linux the others are blocked by ufw and firewalld.</summary>
    [Fact]
    public void Only_a_system_with_a_choice_offers_one()
    {
        var computer = New.With(SettingsRegistry.Coverage, CoverageMode.Computer);

        Assert.Equal("On Windows it is always this one.", WhyNot(RowId.TunnelStack, computer));
        Assert.Null(WhyNot(RowId.TunnelStack, computer, SystemKind.Linux));
        Assert.Null(WhyNot(RowId.SystemTitleBar, computer));
        Assert.NotNull(WhyNot(RowId.SystemTitleBar, computer, SystemKind.Linux));
    }

    /// <summary>These make a connection with ArtiHop fail. A row that is only grey would hide why.</summary>
    [Theory]
    [InlineData(RowId.UpstreamType)]
    [InlineData(RowId.EntryCountry)]
    [InlineData(RowId.EntryRelay)]
    [InlineData(RowId.ExitRelay)]
    [InlineData(RowId.ShareInterface)]
    internal void What_ArtiHop_cannot_do_says_so(RowId id)
    {
        var row = SettingsTable.Rows.First(row => row.Id == id);
        var settings = New.With(SettingsRegistry.Engine, TorEngineKind.ArtiHop);

        Assert.Equal("Only with “Classic Tor”.", WhyNot(id, id == RowId.ShareInterface ? settings.With(SettingsRegistry.ShareLan, true) : settings));
        Assert.Equal("ArtiHop cannot do this. OnionHop does not connect until you set it back.", WhyNot(id, Changes.With(row, Changes.Ready(row, settings))));
    }

    /// <summary>With other bridges beside Snowflake the front addresses still count for those.</summary>
    [Fact]
    public void The_front_addresses_have_no_effect_only_if_all_goes_through_the_AMP_cache()
    {
        var amp = New.With(SettingsRegistry.AmpCache, true);

        Assert.Equal("Snowflake through the AMP cache has a front address of its own.", WhyNot(RowId.Fronts, amp.With(SettingsRegistry.Bridges, BridgeUse.Snowflake)));
        Assert.Null(WhyNot(RowId.Fronts, amp.With(SettingsRegistry.Bridges, BridgeUse.Automatic)));
        Assert.Null(WhyNot(RowId.Fronts, New.With(SettingsRegistry.Bridges, BridgeUse.Snowflake)));
    }

    /// <summary>With some apps the others never go through Tor, so the row may not promise that nothing leaves without it.</summary>
    [Theory]
    [InlineData(CoverageMode.Computer, true, "Nothing leaves without Tor")]
    [InlineData(CoverageMode.Apps, true, "Your Tor apps never go out without Tor")]
    [InlineData(CoverageMode.Computer, false, "can get past Tor")]
    [InlineData(CoverageMode.Apps, false, "can get past Tor")]
    public void The_row_of_the_block_says_for_whom_it_counts(CoverageMode mode, bool isOn, string words)
    {
        var settings = New.With(SettingsRegistry.Coverage, mode).With(SettingsRegistry.Block, isOn);

        var row = SettingsTable.Rows.Single(row => row.Id == RowId.Block);
        Assert.Contains(words, SettingsText.Of(row, settings, Facts, Texts.Of(Language.English)).Hint, StringComparison.Ordinal);
    }

    /// <summary>#94. It holds back programs and not the names that Windows looks up for them, and only Windows has it.</summary>
    [Fact]
    public void Tor_only_mode_says_what_still_goes_past_Tor()
    {
        var texts = Texts.Of(Language.English);
        var row = SettingsTable.Rows.Single(row => row.Id == RowId.TorOnly);

        Assert.Equal(
            "Only Tor may use the internet, also while OnionHop is closed. Windows still looks up names of websites past Tor, except while the whole computer uses Tor.",
            SettingsText.Of(row, New, Facts, texts).Hint);
        Assert.Null(WhyNot(RowId.TorOnly, New));
        Assert.All([SystemKind.Linux, SystemKind.MacOS], system => Assert.Equal("Works through the Windows firewall, so it is only there on Windows.", WhyNot(RowId.TorOnly, New, system)));
    }

    /// <summary>A switch that is on while the firewall lets everything out was the worst of both.</summary>
    [Fact]
    public void Tor_only_mode_with_a_hole_says_so_and_how_to_close_it()
    {
        var facts = Facts with { Connection = new ConnectionFacts(IsOn: false, null, null) { TorOnly = TorOnlyState.Damaged } };

        var ui = SettingsText.Of(SettingsTable.Rows.Single(row => row.Id == RowId.TorOnly), New, facts, Texts.Of(Language.English));

        Assert.Equal((RowValues.On, "Tor-only mode is on, but by now the Windows firewall lets other apps out. Switch it off and on again."), (ui.Value, ui.Problem));
    }

    /// <summary>It is no setting, so neither button switches it off.</summary>
    [Fact]
    public void Whoever_sets_back_or_deletes_everything_reads_that_Tor_only_mode_stays()
    {
        var texts = Texts.Of(Language.English);
        var on = Facts with { Connection = new ConnectionFacts(IsOn: false, null, null) { TorOnly = TorOnlyState.On } };

        Assert.EndsWith("websites stay. Tor-only mode stays on.", SettingsText.AboutRestoring(New, New, on, texts), StringComparison.Ordinal);
        Assert.EndsWith("OnionHop 3 stay. Tor-only mode stays on.", SettingsSheets.Delete(on, texts).After, StringComparison.Ordinal);
        Assert.EndsWith("OnionHop 3 stay.", SettingsSheets.Delete(Facts, texts).After, StringComparison.Ordinal);
    }

    private static ConnectionRequest RequestOf(AppSettings settings) => RequestFrom.Settings(settings, OwnBridges.Empty, () => [Card]).Request;

    private static string? WhyNot(RowId row, AppSettings settings, SystemKind system = SystemKind.Windows) =>
        RowReasons.WhyNot(row, settings, new SettingsFacts(system, UpdateChannel.Stable), Texts.Of(Language.English));

    private static bool IsLeftAside(AppSettings settings, Setting setting) => RequestFrom.Settings(settings, OwnBridges.Empty, () => [Card]).Unused.Any(unused => unused.Setting == setting);

    private static bool Says(AppSettings settings, UnusedSetting unused)
    {
        var texts = Texts.Of(Language.English);
        var row = SettingsTable.Rows.First(row => row.Setting == unused.Setting);
        var ui = SettingsText.Of(row, settings, new SettingsFacts(SystemKind.Windows, UpdateChannel.Stable), texts);
        var hint = unused.Why switch
        {
            WhyUnused.BridgeIsFirstRelay => "Counts only without a bridge.",
            WhyUnused.AmpCacheHasItsFront => texts["settings.ampFront"],
            WhyUnused.NoSnowflakeThroughHttpsProxy => texts["settings.noSnowflake"],
            _ => null,
        };

        // One relay takes the place of the country in the list, so nobody sees a country that does not count.
        return ui.WhyNot is not null || (hint is not null && ui.Hint!.Contains(hint, StringComparison.Ordinal)) || (unused.Why == WhyUnused.RelayIsChosen && ui.Value == RowValues.OneRelay);
    }

    /// <summary>All that decide about each other, with everything set that could be left aside.</summary>
    private static IEnumerable<AppSettings> Combinations() =>
        from use in Enum.GetValues<BridgeUse>()
        from engine in Enum.GetValues<TorEngineKind>()
        from proxy in Enum.GetValues<UpstreamProxyType>()
        from amp in OffAndOn
        from hasRelay in OffAndOn

        // Snowflake alone cannot go through it, and Home says that when somebody connects.
        where !(use == BridgeUse.Snowflake && proxy == UpstreamProxyType.Https)
        let settings = New
            .With(SettingsRegistry.Bridges, use).With(SettingsRegistry.Engine, engine).With(SettingsRegistry.UpstreamType, proxy).With(SettingsRegistry.UpstreamAddress, new ProxyAddress("proxy.example", 1080))
            .With(SettingsRegistry.AmpCache, amp).With(SettingsRegistry.TryFirst, Transport.WebTunnel).With(SettingsRegistry.TorIpv6, true)
            .WithText(SettingsRegistry.Fronts, "front.example")!.With(SettingsRegistry.EntryCountry, "AT").With(SettingsRegistry.ExitCountry, "DE")
        select hasRelay ? settings.WithText(SettingsRegistry.EntryRelay, "0123456789ABCDEF0123456789ABCDEF01234567")!.WithText(SettingsRegistry.ExitRelay, "0123456789ABCDEF0123456789ABCDEF01234567")! : settings;
}
