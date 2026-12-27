using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;

namespace OnionHop.Tests.Settings;

public sealed class SettingsCopyTests
{
    private static readonly AppSettings Mine = AppSettings.New(SystemKind.Windows)
        .With(SettingsRegistry.Theme, Theme.Dark)
        .With(SettingsRegistry.SocksPort, 9150)
        .With(SettingsRegistry.UpstreamType, UpstreamProxyType.Socks5)
        .With(SettingsRegistry.UpstreamAddress, new ProxyAddress("proxy.example", 1080))
        .With(SettingsRegistry.UpstreamLogin, new ProxyLogin("jane", "secret word"))
        .WithAnswered();

    /// <summary>#81, #98: neither the password nor the user name.</summary>
    [Fact]
    public void The_file_has_the_settings_and_nothing_of_the_login()
    {
        var text = SettingsCopy.Write(Mine, SystemKind.Windows);

        Assert.Contains("\"proxy.socksPort\": \"9150\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain("jane", text, StringComparison.Ordinal);
        Assert.DoesNotContain("secret word", text, StringComparison.Ordinal);
        Assert.DoesNotContain("login", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("answered", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void On_another_computer_it_gives_the_same_settings_and_the_rest_goes_back_to_the_default()
    {
        var there = AppSettings.New(SystemKind.Linux).With(SettingsRegistry.TextSize, 150).WithAnswered();
        var file = SettingsCopy.Read(SettingsCopy.Write(Mine, SystemKind.Windows), SystemKind.Linux)!;

        var taken = SettingsCopy.Take(there, file.Settings);

        Assert.Empty(file.Unread);
        Assert.Equal((9150, Theme.Dark, 100), (taken.Get(SettingsRegistry.SocksPort), taken.Get(SettingsRegistry.Theme), taken.Get(SettingsRegistry.TextSize)));
        Assert.True(taken.HasAnswered);
        Assert.Equal(["look.theme", "look.textSize", "proxy.socksPort", "upstreamProxy.type", "upstreamProxy.address"], SettingsCopy.Changes(there, file.Settings).Select(setting => setting.Key));
    }

    /// <summary>A file from somebody else must not send the password of the user to a proxy of theirs.</summary>
    [Theory]
    [InlineData("""{ "schemaVersion": "1", "upstreamProxy.type": "socks5", "upstreamProxy.address": "other.example:1080" }""", false)]
    [InlineData("""{ "schemaVersion": "1", "upstreamProxy.type": "https", "upstreamProxy.address": "proxy.example:1080" }""", false)]
    [InlineData("""{ "schemaVersion": "1" }""", false)]
    [InlineData("""{ "schemaVersion": "1", "upstreamProxy.type": "socks5", "upstreamProxy.address": "proxy.example:1080" }""", true)]
    public void The_login_stays_only_with_the_same_proxy(string text, bool stays)
    {
        var taken = SettingsCopy.Take(Mine, SettingsCopy.Read(text, SystemKind.Windows)!.Settings);

        Assert.Equal(stays, taken.IsChanged(SettingsRegistry.UpstreamLogin));
    }

    [Theory]
    [InlineData("")]
    [InlineData("no settings")]
    [InlineData("[1, 2]")]
    [InlineData("""{ "AutoConnect": true, "SelectedTheme": "dark" }""")]
    public void Another_file_is_not_taken_for_one(string text) => Assert.Null(SettingsCopy.Read(text, SystemKind.Windows));

    /// <summary>Also a login: nobody puts one there but somebody who wants it to be sent.</summary>
    [Fact]
    public void What_cannot_be_used_is_named()
    {
        var file = SettingsCopy.Read(
            """{ "schemaVersion": "1", "importedFromV3": true, "look.theme": "pink", "a.newOne": "on", "connect.allowedPorts": ["80", "no port"], "proxy.socksPort": 9150, "upstreamProxy.login": "a:b" }""",
            SystemKind.Windows)!;

        Assert.Equal(["look.theme", "a.newOne", "connect.allowedPorts", "upstreamProxy.login"], file.Unread);
        Assert.Equal((9150, 80), (file.Settings.Get(SettingsRegistry.SocksPort), Assert.Single(file.Settings.Get(SettingsRegistry.AllowedPorts))));
        Assert.False(file.Settings.IsChanged(SettingsRegistry.UpstreamLogin));
    }
}
