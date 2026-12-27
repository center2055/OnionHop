using System.Reflection;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Settings;

public sealed class SettingsRegistryTests
{
    public static TheoryData<SystemKind> EverySystem => [.. Enum.GetValues<SystemKind>()];

    [Fact]
    public void No_setting_is_forgotten_in_the_list()
    {
        var defined = typeof(SettingsRegistry).GetProperties(BindingFlags.Public | BindingFlags.Static)
            .Where(property => property.PropertyType.IsSubclassOf(typeof(Setting)))
            .Select(property => (Setting)property.GetValue(null)!)
            .ToList();

        Assert.True(defined.Count > 40);
        Assert.Empty(defined.Except(SettingsRegistry.All));
        Assert.Equal(SettingsRegistry.All.Length, SettingsRegistry.All.Select(setting => setting.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(SettingsRegistry.All, setting => Assert.Same(setting, SettingsRegistry.Find(setting.Key.ToUpperInvariant())));
        Assert.Null(SettingsRegistry.Find("no.such"));
    }

    /// <summary>They stand in the files of our users. Whoever changes one has to read the old one too.</summary>
    [Fact]
    public void Names_and_words_stay_as_they_are()
    {
        const string expected = """
            coverage.mode browser|apps|computer
            apps.rules
            sites.rules
            sites.myCountryDirect on|off
            coverage.homeNetwork on|off
            start.connect on|off
            start.withComputer off|window|tray
            window.closeToTray on|off
            window.systemTitleBar on|off
            look.language auto|en|de|fr|ru|zh|fa|ckb|azb
            look.theme system|light|dark
            look.textSize 100|125|150
            look.reduceMotion on|off
            notifications.show on|off
            protection.block on|off
            privacy.clearOnDisconnect on|off
            privacy.clearClipboard on|off
            bridges.use automatic|always|never|obfs4|webtunnel|snowflake|meek|plain|own
            bridges.tryFirst auto|obfs4|webtunnel|snowflake|meek|plain
            bridges.fronts
            bridges.country
            bridges.ampCache on|off
            route.exitCountry
            route.entryCountry
            route.entryRelay
            route.exitRelay
            route.exitMayChange on|off
            connect.timeout
            connect.allowedPorts
            proxy.scope system|socks|local
            proxy.socksPort
            proxy.httpPort
            sharing.lan on|off
            sharing.interface
            upstreamProxy.type none|socks5|https
            upstreamProxy.address
            upstreamProxy.login
            tunnel.stack system|gvisor|mixed
            tunnel.mtu
            tunnel.ipv6 on|off
            names.ownEndings
            tor.engine classic|artihop
            tor.ipv6 auto|on|off
            tor.padding auto|on|off
            tor.circuitMinutes
            updates.notify on|off
            updates.channel auto|stable|preview
            volunteer.autoStart on|off
            volunteer.capacity
            """;

        var actual = SettingsRegistry.All.Select(setting => $"{setting.Key} {string.Join('|', setting.Words)}".Trim());

        Assert.Equal(expected.ReplaceLineEndings("\n"), string.Join('\n', actual));
    }

    /// <summary>Tor-only and the language with the text size complete the first page.</summary>
    [Fact]
    public void The_first_page_stays_short()
    {
        string[] first =
        [
            "coverage.mode", "start.connect", "start.withComputer", "window.closeToTray", "look.language", "look.theme", "look.textSize",
            "protection.block", "bridges.use", "route.exitCountry", "sharing.lan", "updates.notify",
        ];

        Assert.Equal(first, SettingsRegistry.All.Where(setting => setting.IsSimple).Select(setting => setting.Key));
        Assert.Equal([SettingsRegistry.UpstreamLogin], SettingsRegistry.All.Where(setting => setting.IsSecret));
    }

    [Theory]
    [MemberData(nameof(EverySystem))]
    public void Every_default_and_every_word_is_allowed(SystemKind system)
    {
        foreach (var setting in SettingsRegistry.All)
        {
            var texts = setting.Words.Append(setting.DefaultTextOn(system)).ToList();
            Assert.All(texts, text => Assert.Equal(text, setting.Sort(text).Good));
        }
    }

    [Theory]
    [InlineData(SystemKind.Linux, StackKind.Gvisor)]
    [InlineData(SystemKind.Windows, StackKind.Gvisor)]
    [InlineData(SystemKind.MacOS, StackKind.System)]
    public void Linux_starts_with_the_stack_that_firewalls_let_through_issue_97(SystemKind system, StackKind expected) =>
        Assert.Equal(expected, AppSettings.New(system).Get(SettingsRegistry.TunnelStack));

    /// <summary>"stable" is what a finished version tells of anyway. On a preview it is a choice, so it has to be kept as one.</summary>
    [Fact]
    public void Whoever_wants_only_finished_versions_has_chosen_that()
    {
        var settings = AppSettings.New(SystemKind.Windows);

        Assert.Null(settings.Get(SettingsRegistry.UpdateChannel));
        Assert.Equal(UpdateChannel.Stable, AppSettings.FromJson(settings.With(SettingsRegistry.UpdateChannel, UpdateChannel.Stable).ToJson(), SystemKind.Windows)!.Get(SettingsRegistry.UpdateChannel));
    }

    [Fact]
    public void A_fresh_install_of_3_13_and_later_switches_the_system_proxy_on()
    {
        var settings = AppSettings.New(SystemKind.Windows);

        Assert.Equal(ProxyScope.System, settings.Get(SettingsRegistry.ProxyScope));
        Assert.Equal((9050, 9080), (settings.Get(SettingsRegistry.SocksPort), settings.Get(SettingsRegistry.HttpPort)));
        Assert.True(settings.Get(SettingsRegistry.Block));
        Assert.True(settings.Get(SettingsRegistry.UpdateNotice));
    }
}
