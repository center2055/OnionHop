using OnionHop.App.Home;
using OnionHop.App.Languages;
using OnionHop.App.Relays;
using OnionHop.App.Tests.Shell;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Relays;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;

namespace OnionHop.App.Tests.Home;

/// <summary>The row with the tries and the amounts, the three choices, and the card with the address.</summary>
public sealed class HomePartsTests
{
    private static readonly IReadOnlyDictionary<string, int> Exits = new Dictionary<string, int> { ["DE"] = 700, ["AT"] = 40, ["AX"] = 0, ["US"] = 500, ["AE"] = 1 };

    [Fact]
    public void A_connection_shows_how_long_and_how_much() => Assert.Equal(
        "Time connected 24 min, Downloaded 76 MB (1.2 MB/s), Uploaded 5.1 MB (84 kB/s)",
        string.Join(", ", Homes.Show(Homes.Connected()).Strip.Cells.Select(cell => $"{cell.Title} {cell.Value.Replace('\u00A0', ' ')}{(cell.Aside.Length > 0 ? $" ({cell.Aside.Replace('\u00A0', ' ')})" : "")}")));

    [Fact]
    public void While_it_connects_the_tries_stand_there()
    {
        var running = Homes.Try(Homes.Snowflake, AttemptResult.Running, 46, seconds: 3) with { StartedAt = Homes.Facts.Now.AddSeconds(-34) };
        var now = Homes.In(new ConnectionState.Connecting(running, 3)) with
        {
            Attempts = [Homes.Try(Way.Direct, AttemptResult.Failed, 5, ReasonCode.NothingAnswered), Homes.Try(Homes.By(Transport.Obfs4), AttemptResult.Failed, 5, ReasonCode.HandshakeNotFinished), running],
        };

        Assert.Equal(["No bridge no answer", "obfs4 stopped at 5%", "Snowflake 46%, 0:34"], Tries(now));
        Assert.Equal([false, false, true], Homes.Show(now).Strip.Cells.Select(cell => cell.IsRunning));
    }

    [Fact]
    public void Only_the_last_tries_have_room()
    {
        var tries = Enumerable.Range(1, 6).Select(percent => Homes.Try(Homes.Snowflake, AttemptResult.Failed, percent * 10, ReasonCode.DownloadStalled)).ToArray();

        Assert.Equal(["3 earlier none worked", "Snowflake stopped at 40%", "Snowflake stopped at 50%", "Snowflake stopped at 60%"], Tries(Homes.Failed(ReasonCode.DownloadStalled, tries)));
        Assert.Equal(4, Tries(Homes.Failed(ReasonCode.DownloadStalled, tries.AsSpan(0, 4))).Count);
    }

    [Fact]
    public void After_a_connection_is_lost_the_row_begins_with_it()
    {
        var now = Snapshots.Reconnecting with
        {
            State = new ConnectionState.Reconnecting(new Reason(ReasonCode.EngineStopped), null, Homes.Facts.Now.AddSeconds(40)),
            Attempts = [Homes.Try(Way.Direct, AttemptResult.Failed, 0), Homes.Try(Homes.Snowflake, AttemptResult.Works, 100), Homes.Try(Homes.Snowflake, AttemptResult.Canceled, 5), Homes.Try(Homes.Snowflake, AttemptResult.Failed, 10)],
        };

        Assert.Equal(["Snowflake connection lost", "Snowflake stopped at 10%", "Next try 0:40"], Tries(now));
    }

    /// <summary>A failure can come in the middle of a try. Its time went on then, although nothing ran any more.</summary>
    [Fact]
    public void A_try_ends_when_everything_ends()
    {
        var running = Homes.Try(Homes.Snowflake, AttemptResult.Running, 34);
        var pause = Homes.In(new ConnectionState.Reconnecting(new Reason(ReasonCode.EngineStopped), Now: null, NextTry: null)) with { Attempts = [running] };

        Assert.All([Homes.Failed(ReasonCode.EngineStopped, running), pause], now =>
        {
            var cell = Assert.Single(Homes.Show(now).Strip.Cells);
            Assert.Equal(("Snowflake", "stopped at 34%", false), (cell.Title, cell.Value, cell.IsRunning));
        });
    }

    /// <summary>"Only my browser this time" leaves the settings alone. The page said then that the whole computer is covered and that nothing leaves without Tor.</summary>
    [Fact]
    public void A_connection_that_covers_something_else_than_what_is_chosen_says_so()
    {
        var settings = Homes.Settings(CoverageMode.Computer).With(SettingsRegistry.Block, true);

        var once = Homes.Show(Homes.Connected(new Coverage.Browser()) with { SystemProxyOn = true }, settings);
        Assert.Equal(("Whole computer", "Now: Only your browser", true), (once.Mode.Text, once.Mode.Hint, once.Mode.IsLive));
        Assert.Equal((false, "System proxy", true), (once.Protection.IsBlock, once.Protection.Title, once.Protection.IsOn));

        var usual = Homes.Show(Homes.Connected(new Coverage.WholeComputer([])), settings);
        Assert.Equal(("TUN/VPN mode. Needs admin rights.", false, true), (usual.Mode.Hint, usual.Mode.IsLive, usual.Protection.IsBlock));
        Assert.Equal((false, true), (Homes.Show(Snapshots.Off, settings).Mode.IsLive, Homes.Show(Snapshots.Off, settings).Protection.IsBlock));
    }

    [Fact]
    public void Without_a_connection_the_amounts_are_nothing()
    {
        var strip = Homes.Show(Snapshots.Ended).Strip;

        Assert.Equal((false, true), (strip.HasTries, strip.IsIdle));
        Assert.Equal(["0\u00A0min", "0\u00A0MB", "0\u00A0MB"], strip.Cells.Select(cell => cell.Value));
    }

    [Fact]
    public void The_choices_say_what_is_chosen_and_what_is_right_now()
    {
        var settings = Homes.Settings(CoverageMode.Apps).With(SettingsRegistry.Bridges, BridgeUse.Snowflake).With(SettingsRegistry.ExitCountry, "AT");

        var (off, on) = (Homes.Show(Snapshots.Off, settings), Homes.Show(Homes.Connected(), settings));

        Assert.Equal(("Some apps", "Split tunneling. 2 apps use Tor."), (off.Mode.Text, off.Mode.Hint));
        Assert.Equal(("Austria", "What websites see while you are connected.", false), (off.Exit.Text, off.Exit.Hint, off.Exit.IsLive));
        Assert.Equal(("Only Snowflake", "Only this kind of bridge.", false), (off.Way.Text, off.Way.Hint, off.Way.IsLive));
        Assert.Equal(("Now: Austria", true, "Now with Snowflake", true), (on.Exit.Hint, on.Exit.IsLive, on.Way.Hint, on.Way.IsLive));
    }

    /// <summary>Below one chosen relay stood "The country that websites see.", also while they saw that of the user.</summary>
    [Theory]
    [InlineData(null, null, "Tor chooses the country.", "Tor chooses the country.")]
    [InlineData("AT", null, "What websites see while you are connected.", "The country that websites see.")]
    [InlineData(null, "0123456789ABCDEF0123456789ABCDEF01234567", "What websites see while you are connected.", "What websites see while you are connected.")]
    public void Without_a_connection_nobody_is_told_that_websites_see_the_exit(string? country, string? relay, string whileOff, string whileNobodyKnows)
    {
        var settings = Homes.Settings().With(SettingsRegistry.ExitCountry, country).With(SettingsRegistry.ExitRelay, relay);
        var connected = Homes.In(new ConnectionState.Connected(Homes.Noon, Homes.Snowflake, null));

        Assert.Equal((whileOff, whileOff), (Homes.Show(Snapshots.Off, settings).Exit.Hint, Homes.Show(Snapshots.Connecting, settings).Exit.Hint));
        Assert.Equal(whileNobodyKnows, Homes.Show(connected, settings).Exit.Hint);
    }

    [Theory]
    [InlineData(CoverageMode.Browser, SystemKind.Linux, false, true)]
    [InlineData(CoverageMode.Apps, SystemKind.Windows, true, true)]
    [InlineData(CoverageMode.Apps, SystemKind.Linux, true, false)]
    [InlineData(CoverageMode.Computer, SystemKind.Linux, true, true)]
    public void Below_them_stands_the_switch_that_counts_for_the_choice(CoverageMode mode, SystemKind system, bool isBlock, bool canChange)
    {
        var protection = Homes.Show(Snapshots.Off, Homes.Settings(mode), facts: Homes.Facts with { System = system }).Protection;

        Assert.Equal((isBlock, canChange, canChange), (protection.IsBlock, protection.CanChange, protection.IsOn));
    }

    [Fact]
    public void The_countries_are_sorted_by_the_names_of_the_language_and_only_those_with_exits_are_there()
    {
        Assert.Equal(["Automatic", "Austria", "Germany", "United Arab Emirates", "United States"], Countries("en", ""));
        Assert.Equal(["Automatisch", "Deutschland", "Österreich", "Vereinigte Arabische Emirate", "Vereinigte Staaten"], Countries("de", ""));
        Assert.Equal(["Österreich"], Countries("de", "oster "));
        Assert.Equal(["Vereinigte Staaten"], Countries("de", "Staa"));
        Assert.Empty(Countries("de", "x"));

        static IEnumerable<string> Countries(string language, string search) => HomePicks.Exits(Exits, search, In(language)).Select(choice => choice.Text);
    }

    [Fact]
    public void Every_country_with_an_exit_has_a_name() =>
        Assert.DoesNotContain(HomePicks.Exits(RelayPicks.CountsOf(RelayList.None, RelayEnd.Exit), "", In("en")), choice => Equals(choice.Text, choice.Value));

    [Fact]
    public void No_choice_is_there_twice()
    {
        var texts = In("en");

        Assert.All([HomePicks.Modes(texts), HomePicks.Ways(BridgeUse.Automatic, BridgeUse.Obfs4, texts), HomePicks.Kinds(texts)], choices => Assert.Equal(choices.Length, choices.Select(choice => choice.Value).Distinct().Count()));
        Assert.Equal(Enum.GetValues<BridgeUse>().Order(), BridgeKinds.Uses.Concat([BridgeUse.Automatic, BridgeUse.Always, BridgeUse.Own, BridgeUse.Never]).Order());
    }

    /// <summary>3.13: the own address is nobody's business, so it is only looked up after a click that says so.</summary>
    [Fact]
    public void The_address_stays_hidden_until_somebody_wants_it()
    {
        var off = Homes.Show(Snapshots.Off).Address;
        Assert.Equal(("Your own. Click to look it up.", "Show", "Asks a server on the internet, without Tor", true, true), (off.Hint, off.Does, off.Tip, off.CanAsk, off.IsHidden));

        var hidden = Address(new AddressFacts(IsOpen: false, Found: "192.0.2.44"), Homes.Connected());
        Assert.Equal(("Of the exit. Click to show it.", null, true), (hidden.Hint, hidden.Tip, hidden.IsHidden));

        var open = Address(new AddressFacts(IsOpen: true, Found: "192.0.2.44"), Homes.Connected());
        Assert.Equal(("Address of the exit", "192.0.2.44", "Hide", false), (open.Hint, open.Shown, open.Does, open.IsHidden));

        Assert.Equal("Address not known", Address(new AddressFacts(IsOpen: true, HasFailed: true), Snapshots.Off).Text);
        Assert.Equal(("Looking it up", false), (Address(new AddressFacts(IsLooking: true), Snapshots.Off).Text, Address(new AddressFacts(IsLooking: true), Snapshots.Off).CanAsk));
        Assert.Equal((true, "Of the exit. Click to show it."), (Address(new AddressFacts(), Homes.Connected()).IsHidden, Address(new AddressFacts(), Homes.Connected()).Hint));
    }

    /// <summary>The connection finds out the address of the new exit by itself.</summary>
    [Fact]
    public void After_a_new_route_the_next_address_is_on_its_way()
    {
        var home = Homes.Show(Homes.In(new ConnectionState.Connected(Homes.Noon, Homes.Snowflake, null)), facts: Homes.Facts with { Address = new AddressFacts(IsOpen: true) });

        Assert.Equal(("Looking it up", null, false), (home.Address.Text, home.Address.Shown, home.Address.CanAsk));
    }

    /// <summary>An address that is found while it connects or while all is blocked would be neither the one nor the other.</summary>
    [Fact]
    public void Nobody_can_ask_for_an_address_while_it_is_not_clear_which_one_it_would_be()
    {
        Assert.All([Snapshots.Connecting, Snapshots.Checking, Snapshots.Reconnecting, Snapshots.NoInternet, Snapshots.Disconnecting, Snapshots.Off with { TrafficBlocked = true }], now =>
        {
            var home = Homes.Show(now, facts: Homes.Facts with { Address = new AddressFacts(IsOpen: true, Found: "192.0.2.44") });
            Assert.Equal((false, null), (home.Address.CanAsk, home.Address.Shown));
        });
    }

    private static AddressView Address(AddressFacts address, Snapshot now) => Homes.Show(now, facts: Homes.Facts with { Address = address }).Address;

    private static List<string> Tries(Snapshot now) => [.. Homes.Show(now).Strip.Cells.Select(cell => $"{cell.Title} {cell.Value}")];

    private static Texts In(string language) => Texts.Of(Language.All.First(known => known.Code == language));
}
