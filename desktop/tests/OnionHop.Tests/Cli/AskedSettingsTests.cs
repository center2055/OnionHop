using System.Collections.Immutable;
using System.Net;
using System.Net.NetworkInformation;
using OnionHop.Cli;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Net;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;
using OnionHop.Tests.Bridges;

namespace OnionHop.Tests.Cli;

public sealed class AskedSettingsTests
{
    private const string Print = Sample.Fingerprint;

    public static AppSettings New { get; } = AppSettings.New(SystemKind.Linux);

    /// <summary>Without the option 3.13 set only the SOCKS proxy, and what somebody had chosen counted more.</summary>
    [Theory]
    [InlineData("", "", "Browser { SocksOnly = True }")]
    [InlineData("--proxy-scope system", "", "Browser { SocksOnly = False }")]
    [InlineData("--proxy-scope socks", "", "Browser { SocksOnly = True }")]
    [InlineData("--proxy-scope local", "", "PortOnly { }")]
    [InlineData("--mode proxy", "", "Browser { SocksOnly = True }")]
    [InlineData("", "proxy.scope=local", "PortOnly { }")]
    [InlineData("--mode proxy", "proxy.scope=local", "PortOnly { }")]
    [InlineData("--proxy-scope system", "proxy.scope=local", "Browser { SocksOnly = False }")]
    public void The_proxy_of_the_system_is_set_as_in_3_13(string words, string saved, string expected)
    {
        var asked = Ask(words, saved);
        Assert.Equal(expected, Request(asked).Coverage.ToString());
        Assert.Empty(asked.Notes);
    }

    /// <summary>
    /// Then somebody has used the app, and what it shows is the choice also where it equals the default. That a first start has
    /// looked for an OnionHop 3 and found none is no choice.
    /// </summary>
    [Fact]
    public void After_the_first_questions_the_scope_of_the_app_counts()
    {
        Assert.Equal(new Coverage.Browser(SocksOnly: false), Over(New.WithAnswered()));
        Assert.Equal(new Coverage.Browser(SocksOnly: true), Over(New.WithImported([])));

        static Coverage Over(AppSettings saved) => Request(AskedSettings.Over(saved, ImmutableDictionary<string, string>.Empty, Systems.Current)).Coverage;
    }

    [Theory]
    [InlineData("--mode tun", "protection.block=off", "")]
    [InlineData("--mode tun", "protection.block=off;coverage.mode=apps", "")]
    [InlineData("--mode tun --proxy-scope local", "protection.block=off", "--proxy-scope does not count with --mode tun: the tunnel carries all programs.")]
    [InlineData("--mode proxy", "coverage.mode=computer", "")]
    public void With_a_tunnel_there_is_no_proxy_to_choose(string words, string saved, string note)
    {
        var asked = Ask(words, saved);
        Assert.Equal(words.StartsWith("--mode tun", StringComparison.Ordinal), Request(asked).Coverage is Coverage.WholeComputer);
        Assert.Equal(note, string.Join('\n', asked.Notes));
    }

    /// <summary>The block for Windows comes with step 19. Whoever expects one has to know.</summary>
    [Fact]
    public void On_Windows_a_tunnel_from_the_command_line_blocks_nothing_and_says_so()
    {
        var asked = Ask("--mode tun", "", SystemKind.Windows);
        Assert.False(Request(asked).Block);
        Assert.StartsWith("Nothing is blocked here", Assert.Single(asked.Notes), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--mode tun", "", true, "")]
    [InlineData("--mode tun", "protection.block=off", false, "")]
    [InlineData("--mode tun --block off", "", false, "")]
    [InlineData("--mode tun --block on", "protection.block=off", true, "")]
    [InlineData("--mode proxy --block on", "", false, "--block counts only with --mode tun.")]
    public void On_Linux_the_block_is_the_one_of_the_settings_or_of_this_one_option(string words, string saved, bool blocks, string note)
    {
        var asked = Ask(words, saved, SystemKind.Linux);
        Assert.Equal(blocks, Request(asked).Block);
        Assert.Equal(note, string.Join('\n', asked.Notes));
    }

    /// <summary>A script must not suddenly need the rights of an administrator, but the user has to know that less goes through Tor.</summary>
    [Theory]
    [InlineData("coverage.mode=computer")]
    [InlineData("coverage.mode=apps")]
    public void Less_than_in_the_app_is_said(string saved)
    {
        var asked = Ask("", saved);
        Assert.IsType<Coverage.Browser>(Request(asked).Coverage);
        Assert.Contains("--mode tun", Assert.Single(asked.Notes), StringComparison.Ordinal);
    }

    [Theory]
    // Nothing said: what is saved.
    [InlineData("", "", "Automatic")]
    [InlineData("", "bridges.use=always", "Always")]
    [InlineData("", "bridges.use=own", "Own")]
    [InlineData("", "bridges.use=meek", "OnlyKind Meek")]
    // A kind comes first, and without Smart Connect it is the only one.
    [InlineData("--bridge-type obfs4", "", "FirstKind Obfs4")]
    [InlineData("--smart off --bridge-type obfs4", "", "OnlyKind Obfs4")]
    [InlineData("--smart off --bridge-type vanilla", "", "OnlyKind Plain")]
    [InlineData("--smart off --bridge-type meek-azure", "", "OnlyKind Meek")]
    [InlineData("--bridge-type obfs4", "bridges.use=always", "OnlyKind Obfs4")]
    [InlineData("--bridge-type obfs4", "bridges.use=never", "OnlyKind Obfs4")]
    [InlineData("--bridge-type obfs4", "bridges.use=webtunnel", "OnlyKind Obfs4")]
    [InlineData("--bridge-type obfs4", "bridges.tryFirst=meek", "FirstKind Obfs4")]
    // Who says bridges never gets a direct try.
    [InlineData("--bridges", "", "Always")]
    [InlineData("--bridges on --smart off", "", "Always")]
    [InlineData("--bridges on", "bridges.use=never", "Always")]
    [InlineData("--bridges on --bridge-type obfs4", "", "OnlyKind Obfs4")]
    [InlineData("--smart off --bridge-type automatic", "", "Always")]
    [InlineData("--smart off --bridge-type conjure", "", "Always")]
    [InlineData("--bridge-type conjure", "", "Automatic")]
    [InlineData("--bridge-type automatic", "bridges.use=always", "Always")]
    [InlineData("--bridge-type automatic", "bridges.use=always;bridges.tryFirst=meek", "Always")]
    [InlineData("--bridge-type automatic", "bridges.tryFirst=meek", "Automatic")]
    [InlineData("--bridge-type automatic", "bridges.use=meek", "Always")]
    [InlineData("--smart on --bridge-type automatic", "bridges.use=meek", "Always")]
    [InlineData("--smart on --bridge-type automatic", "bridges.use=never", "Automatic")]
    [InlineData("--bridges on", "bridges.use=meek", "OnlyKind Meek")]
    [InlineData("--bridges on --bridge-type automatic", "bridges.use=meek", "Always")]
    [InlineData("--bridges on --smart off", "bridges.tryFirst=meek", "OnlyKind Meek")]
    // Without bridges, and the way of 3.13 to say "only the direct way".
    [InlineData("--bridges off", "", "Automatic")]
    [InlineData("--bridges off --smart off", "", "Never")]
    [InlineData("--smart off", "", "Never")]
    [InlineData("--smart off", "bridges.tryFirst=meek", "OnlyKind Meek")]
    [InlineData("--smart off", "bridges.use=always", "Always")]
    [InlineData("--bridges off", "bridges.use=always", "Never")]
    [InlineData("--smart on", "bridges.use=never", "Automatic")]
    [InlineData("--smart on --bridges off", "bridges.use=meek", "Automatic")]
    [InlineData("--smart on", "bridges.use=always", "Always")]
    [InlineData("--bridge-source offline", "", "Automatic")]
    public void Bridges_mean_the_same_as_in_3_13(string words, string saved, string expected)
    {
        var asked = Ask(words, saved);
        var bridges = Request(asked).Bridges;
        Assert.Equal(expected, $"{bridges.Policy} {bridges.Kind}".Trim());
        Assert.Empty(asked.Notes);
    }

    /// <summary>In 3.13 the other ways of Smart Connect came behind, and the last of them was the direct one.</summary>
    [Theory]
    [InlineData("--smart on", "bridges.use=meek", "OnlyKind Meek")]
    [InlineData("--smart on --bridges on", "bridges.use=meek", "OnlyKind Meek")]
    [InlineData("--smart on --bridge-type obfs4", "bridges.use=always", "OnlyKind Obfs4")]
    [InlineData("--smart on --bridge-type obfs4", "bridges.use=meek", "OnlyKind Obfs4")]
    [InlineData("--smart on --bridges on --bridge-type obfs4", "", "OnlyKind Obfs4")]
    public void Who_has_chosen_bridges_gets_no_direct_try_and_is_told_about_it(string words, string saved, string expected)
    {
        var asked = Ask(words, saved);
        var bridges = Request(asked).Bridges;
        Assert.Equal(expected, $"{bridges.Policy} {bridges.Kind}".Trim());
        Assert.StartsWith("--smart on does not count: ", Assert.Single(asked.Notes), StringComparison.Ordinal);
    }

    /// <summary>The rule behind the rows above, for everything that somebody can type and save.</summary>
    [Fact]
    public void Only_a_clear_word_lifts_the_choice_of_bridges()
    {
        string[] chosen = ["always", "obfs4", "webtunnel", "snowflake", "meek", "plain", "own"];
        string[] smart = ["", "--smart on", "--smart off"], bridges = ["", "--bridges on"], source = ["", "--bridge-source auto", "--bridge-source custom"];
        string[] type = ["", "--bridge-type automatic", "--bridge-type obfs4", "--bridge-type conjure", "--bridge-type custom"];
        var all =
            from use in chosen from a in smart from b in bridges from c in source from d in type
            select (Words: $"{a} {b} {c} {d}", Use: use);
        Assert.All(all, row => Assert.Contains(Request(Ask(row.Words, $"bridges.use={row.Use};bridges.tryFirst=meek")).Bridges.Policy, new[] { BridgePolicy.Always, BridgePolicy.OnlyKind, BridgePolicy.Own }));
    }

    /// <summary>Their only purpose is that nobody else's are used. Smart Connect in 3.x went on with public ones (#70).</summary>
    [Theory]
    [InlineData("--bridge-source custom", "", "Own", 0)]
    [InlineData("--bridge-type custom", "", "Own", 0)]
    [InlineData("--bridge-type custom --smart on", "", "Own", 0)]
    [InlineData("--smart on", "bridges.use=own", "Own", 0)]
    [InlineData("--bridges on", "bridges.use=own", "Own", 0)]
    [InlineData("--bridge-type obfs4", "bridges.use=own", "Own", 1)]
    [InlineData("--bridge-type obfs4 --bridge-source custom", "", "Own", 1)]
    [InlineData("--bridges off --bridge-type custom", "", "Own", 1)]
    // Said clearly, other bridges may be used, but still no direct try.
    [InlineData("--bridge-source auto", "bridges.use=own", "Always", 0)]
    [InlineData("--bridge-source auto --smart off", "bridges.use=own", "Always", 0)]
    [InlineData("--bridge-source auto --bridge-type obfs4", "bridges.use=own", "OnlyKind Obfs4", 0)]
    [InlineData("--bridges off", "bridges.use=own", "Automatic", 0)]
    public void Own_bridges_stay_alone_until_somebody_clearly_wants_others_70(string words, string saved, string expected, int notes)
    {
        var asked = Ask(words, saved);
        var bridges = Request(asked).Bridges;
        Assert.Equal(expected, $"{bridges.Policy} {bridges.Kind}".Trim());
        Assert.Equal(notes, asked.Notes.Length);
    }

    [Theory]
    [InlineData("--exit de", "", null, "DE")]
    [InlineData("--exit de", "route.exitRelay=" + Print, null, "DE")]
    [InlineData("--exit auto", "route.exitRelay=" + Print, null, null)]
    [InlineData("--exit auto", "route.exitCountry=DE", null, null)]
    [InlineData("", "route.exitCountry=DE", null, "DE")]
    [InlineData("--smart off --entry nl", "route.entryRelay=" + Print, "NL", null)]
    public void What_is_typed_counts_more_than_what_is_saved(string words, string saved, string? first, string? exit)
    {
        var route = Request(Ask(words, saved)).Route;
        Assert.Equal((first, exit), ((route.First as RelayPin.Country)?.Code, (route.Exit as RelayPin.Country)?.Code));
    }

    [Theory]
    [InlineData("--exit-fingerprint " + Print, false)]
    [InlineData("--fingerprint " + Print + " --strict-exit-fingerprint off", true)]
    public void One_exit_relay_replaces_the_country(string words, bool mayChange)
    {
        var settled = Settle(Ask(words, "route.exitCountry=DE"));
        Assert.Equal(new RouteChoice(null, new RelayPin.Relay(Print), mayChange), settled.Request.Route);
        Assert.Empty(settled.Unused);
    }

    [Theory]
    [InlineData("--lan", "", null)]
    [InlineData("--lan-interface wlan0", "", "192.168.4.1")]
    [InlineData("--lan on --lan-interface 192.168.4.1", "", "192.168.4.1")]
    // With the saved adapter: all of them would be more than ever was shared.
    [InlineData("--lan", "sharing.interface=wlan0", "192.168.4.1")]
    public void Sharing_opens_only_what_was_asked_for_89(string words, string saved, string? address) =>
        Assert.Equal(new LanShare(address is null ? null : IPAddress.Parse(address)), Request(Ask(words, saved)).Share);

    [Fact]
    public void Sharing_can_be_switched_off_and_two_contrary_wishes_are_a_mistake()
    {
        Assert.Null(Request(Ask("--lan off", "sharing.lan=on")).Share);
        Assert.Equal("--lan off and --lan-interface contradict each other.", Ask("--lan off --lan-interface wlan0", "").Problem);
    }

    [Fact]
    public void The_other_options_have_their_settings()
    {
        var request = Request(Ask("--engine artihop --tun-stack system --snowflake-amp --sni a.example", ""));
        Assert.Equal((TorEngineKind.ArtiHop, OnionHop.Tunnel.StackKind.System, true), (request.Engine, request.Expert.Tunnel.Stack, request.Bridges.ViaAmpCache));
        Assert.Equal(["a.example"], request.Bridges.Fronts);

        var back = Request(Ask("--engine auto --tun-stack auto --snowflake-amp off", "tor.engine=artihop;tunnel.stack=mixed;bridges.ampCache=on"));
        Assert.Equal((TorEngineKind.Classic, OnionHop.Tunnel.StackKind.Gvisor, false), (back.Engine, back.Expert.Tunnel.Stack, back.Bridges.ViaAmpCache));
    }

    [Theory]
    [InlineData("--tun-stack mixed", "--tun-stack counts only with --mode tun.")]
    [InlineData("--tun-stack mixed --mode tun", "Nothing is blocked here while Tor or the tunnel is away. Programs can get out past Tor then.")]
    [InlineData("--strict-exit-fingerprint off", "--strict-exit-fingerprint counts only with a relay (--exit-fingerprint).")]
    [InlineData("--strict-exit-fingerprint on", "")]
    [InlineData("--strict-exit-fingerprint off --exit-fingerprint " + Print, "")]
    [InlineData("--sni a.example,localhost;192.0.2.1", "--sni: left out, because it is no name of a host: localhost, 192.0.2.1")]
    [InlineData("--sni https://a.example/x,b.example", "")]
    public void An_option_without_an_effect_is_said(string words, string note) => Assert.Equal(note, string.Join('\n', Ask(words, "").Notes));

    [Fact]
    public void Fronts_can_be_pasted_as_web_addresses() => Assert.Equal(["a.example", "b.example"], Request(Ask("--sni=https://a.example/x,b.example", "")).Bridges.Fronts);

    /// <summary>Whatever stands there, the connection of the app is changed only where an option says so (#89).</summary>
    [Fact]
    public void Everything_else_stays_as_in_the_app_89()
    {
        var saved = Saved("proxy.scope=system;proxy.socksPort=9150;connect.timeout=60;tor.padding=on;bridges.country=IR;protection.block=off;proxy.scope=socks");
        Assert.Equal(saved, AskedSettings.Over(saved, ImmutableDictionary<string, string>.Empty, Systems.Current).Settings);
    }

    private static Asked Ask(string words, string saved, SystemKind? system = null)
    {
        var read = ConnectOptions.Read(words.Split(' ', StringSplitOptions.RemoveEmptyEntries), ConnectOptions.All);
        Assert.Null(read.Problem);
        return AskedSettings.Over(Saved(saved), read.Given, system ?? Systems.Current);
    }

    private static AppSettings Saved(string settings) => settings.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(pair => pair.Split('=', 2))
        .Aggregate(New, (all, pair) => all.WithText(SettingsRegistry.Find(pair[0])!, pair[1])!);

    private static ConnectionRequest Request(Asked asked) => Settle(asked).Request;

    private static SettledRequest Settle(Asked asked)
    {
        Assert.Null(asked.Problem);
        return RequestFrom.Settings(asked.Settings, OwnBridges.Empty, () => [new NetworkCard("wlan0", "", NetworkInterfaceType.Wireless80211, true, false, [IPAddress.Parse("192.168.4.1")])]);
    }
}
