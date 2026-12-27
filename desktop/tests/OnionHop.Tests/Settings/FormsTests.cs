using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Settings;

/// <summary>What people type or have in the file, and what becomes of it. The command line and the pages take the same way.</summary>
public sealed class FormsTests
{
    private const string Relay = "0123456789ABCDEF0123456789ABCDEF01234567";

    private static readonly AppSettings New = AppSettings.New(SystemKind.Windows);

    [Theory]
    [InlineData("coverage.mode", " Computer ", "computer")]
    [InlineData("protection.block", "OFF", "off")]
    [InlineData("look.textSize", "125", "125")]
    [InlineData("look.language", "AUTO", "auto")]
    [InlineData("look.language", "ckb", "ckb")]
    [InlineData("route.exitCountry", "de", "DE")]
    [InlineData("route.exitCountry", "auto", "auto")]
    [InlineData("route.entryRelay", "$0123 4567 89AB CDEF 0123 4567 89ab cdef 0123 4567", Relay)]
    [InlineData("connect.timeout", "0", "0")]
    [InlineData("connect.timeout", "3600", "3600")]
    [InlineData("connect.allowedPorts", "80\n443", "80\n443")]
    [InlineData("proxy.socksPort", "9150", "9150")]
    [InlineData("tunnel.mtu", "1280", "1280")]
    [InlineData("tor.ipv6", "on", "on")]
    [InlineData("upstreamProxy.address", "proxy.example:3128", "proxy.example:3128")]
    [InlineData("upstreamProxy.address", "[2001:db8::1]:1080", "[2001:db8::1]:1080")]
    [InlineData("upstreamProxy.login", "jane:pass:word 1", "jane:pass:word 1")]
    [InlineData("bridges.fronts", "front.example\noff second.example", "on front.example\noff second.example")]
    [InlineData("apps.rules", "direct name:steam.exe\nTOR name:Google Chrome", "direct name:steam.exe\ntor name:Google Chrome")]
    [InlineData("apps.rules", "tor store:Mozilla.Firefox_n80bbvh6b1yt2\ndirect snap:firefox", "tor store:Mozilla.Firefox_n80bbvh6b1yt2\ndirect snap:firefox")]
    [InlineData("sites.rules", "blocked country:DE\ndirect domain:Bücher.example\ndirect range:198.51.100.0/24", "blocked country:de\ndirect domain:xn--bcher-kva.example\ndirect range:198.51.100.0/24")]
    [InlineData("names.ownEndings", "Corp.Example\n.office.example.\n*.intern\nBüro.example", "corp.example\noffice.example\nintern\nxn--bro-hoa.example")]
    public void A_right_value_is_taken(string key, string text, string expected) =>
        Assert.Equal(expected, New.WithText(SettingsRegistry.Find(key)!, text)?.TextOf(SettingsRegistry.Find(key)!));

    [Theory]
    [InlineData("coverage.mode", "everything")]
    [InlineData("coverage.mode", "1")]
    [InlineData("look.textSize", "120")]
    [InlineData("look.language", "xx")]
    [InlineData("route.exitCountry", "Atlantis")]
    [InlineData("route.entryRelay", "0123456789")]
    [InlineData("route.entryRelay", "Z123456789ABCDEF0123456789ABCDEF01234567")]
    [InlineData("connect.timeout", "9")]
    [InlineData("connect.timeout", "3601")]
    [InlineData("connect.timeout", "-1")]
    [InlineData("connect.allowedPorts", "80\n0")]
    [InlineData("proxy.socksPort", "80")]
    [InlineData("proxy.socksPort", "65536")]
    [InlineData("tunnel.mtu", "100")]
    [InlineData("tor.circuitMinutes", "4")]
    [InlineData("volunteer.capacity", "1001")]
    [InlineData("upstreamProxy.address", "proxy.example")]
    [InlineData("upstreamProxy.address", "[proxy.example]:80")]
    [InlineData("upstreamProxy.address", "two words:80")]
    [InlineData("upstreamProxy.login", ":password")]
    [InlineData("upstreamProxy.login", "jane:pass\r\nHost")]
    [InlineData("bridges.fronts", "https://front.example")]
    [InlineData("apps.rules", "direct steam.exe")]
    [InlineData("apps.rules", "around name:steam.exe")]
    [InlineData("apps.rules", "tor store:Mozilla.Firefox")]
    [InlineData("apps.rules", "tor snap:Fire/fox")]
    [InlineData("sites.rules", "tor domain:bank.example")]
    [InlineData("apps.rules", "direct name:C:\\Games\\steam.exe")]
    [InlineData("apps.rules", "direct path:steam.exe")]
    [InlineData("sites.rules", "direct domain:not a site")]
    [InlineData("sites.rules", "direct range:198.51.100.7/99")]
    [InlineData("sites.rules", "direct country:Germany")]
    [InlineData("names.ownEndings", "two words")]
    [InlineData("names.ownEndings", "https://corp.example")]
    [InlineData("names.ownEndings", "corp..example")]
    [InlineData("names.ownEndings", "192.168.1.1")]
    [InlineData("names.ownEndings", "corp.*")]
    [InlineData("names.ownEndings", "*.")]
    public void A_wrong_value_is_refused(string key, string text) => Assert.Null(New.WithText(SettingsRegistry.Find(key)!, text));

    [Fact]
    public void Code_gets_the_value_and_not_its_text()
    {
        var settings = New
            .With(SettingsRegistry.TryFirst, Transport.WebTunnel)
            .With(SettingsRegistry.Timeout, 60)
            .With(SettingsRegistry.TorIpv6, false)
            .With(SettingsRegistry.Fronts, [new OwnFront("front.example", IsOn: false)])
            .With(SettingsRegistry.UpstreamAddress, new ProxyAddress("2001:db8::1", 1080))
            .With(SettingsRegistry.UpstreamLogin, new ProxyLogin("jane", "a:b"))
            .With(SettingsRegistry.Apps, [new AppRule(new AppMatcher(MatchKind.MacBundle, "/Applications/Mail.app"), TrafficPath.Blocked)]);

        Assert.Equal(Transport.WebTunnel, settings.Get(SettingsRegistry.TryFirst));
        Assert.Equal(60, settings.Get(SettingsRegistry.Timeout));
        Assert.False(settings.Get(SettingsRegistry.TorIpv6));
        Assert.Equal([new OwnFront("front.example", IsOn: false)], settings.Get(SettingsRegistry.Fronts));
        Assert.Equal(new ProxyAddress("2001:db8::1", 1080), settings.Get(SettingsRegistry.UpstreamAddress));
        Assert.Equal(new ProxyLogin("jane", "a:b"), settings.Get(SettingsRegistry.UpstreamLogin));
        Assert.Equal("blocked bundle:/Applications/Mail.app", settings.TextOf(SettingsRegistry.Apps));
        Assert.Throws<ArgumentException>(() => settings.With(SettingsRegistry.SocksPort, 80));
        Assert.DoesNotContain("jane", settings.Get(SettingsRegistry.UpstreamLogin)!.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void An_ending_stands_only_once_in_the_list()
    {
        var one = New.With(SettingsRegistry.OwnEndings, ["corp.example"]);

        Assert.Equal("corp.example\noffice.example", SettingsRegistry.OwnEndings.Join(one.TextOf(SettingsRegistry.OwnEndings), "Corp.Example\noffice.example"));
        Assert.Empty(New.Get(SettingsRegistry.OwnEndings));
    }

    [Fact]
    public void A_page_learns_limits_and_words_here()
    {
        Assert.Equal((1024, 65535), SettingsRegistry.SocksPort.Range);
        Assert.Equal((10, 3600), SettingsRegistry.Timeout.Range);
        Assert.Null(SettingsRegistry.Block.Range);
        Assert.True(SettingsRegistry.Apps.IsList);
        Assert.False(SettingsRegistry.Block.IsList);
    }
}
