using System.Text.Json.Nodes;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;

namespace OnionHop.Tests.Settings;

public sealed class AppSettingsTests
{
    private static readonly AppSettings New = AppSettings.New(SystemKind.Windows);

    [Fact]
    public void Only_what_differs_from_the_default_is_written()
    {
        var settings = New.With(SettingsRegistry.Block, false).With(SettingsRegistry.AllowedPorts, [80, 443]).With(SettingsRegistry.Theme, Theme.Dark).With(SettingsRegistry.Theme, Theme.System);

        Assert.Equal("""
            {
              "schemaVersion": 1,
              "protection.block": "off",
              "connect.allowedPorts": [
                "80",
                "443"
              ]
            }

            """.ReplaceLineEndings("\n"), settings.ToJson());
        Assert.Equal(settings, Read(settings.ToJson()));
        Assert.False(settings.IsChanged(SettingsRegistry.Theme));
        Assert.True(settings.IsChanged(SettingsRegistry.Block));
    }

    [Fact]
    public void Names_and_values_of_a_newer_version_are_kept()
    {
        var settings = Read("""{ "schemaVersion": 7, "new.thing": { "a": [1, null] }, "bridges.use": "conjure", "look.theme": "dark" }""")
            .With(SettingsRegistry.ConnectAtStart, true);

        var file = JsonNode.Parse(settings.ToJson())!;
        Assert.Equal(BridgeUse.Automatic, settings.Get(SettingsRegistry.Bridges));
        Assert.Equal(7, (int?)file["schemaVersion"]);
        Assert.Equal("""{"a":[1,null]}""", file["new.thing"]!.ToJsonString());
        Assert.Equal("conjure", (string?)file["bridges.use"]);
        Assert.Equal("dark", (string?)file["look.theme"]);

        var chosen = settings.With(SettingsRegistry.Bridges, BridgeUse.Never);
        Assert.Equal("never", (string?)JsonNode.Parse(chosen.ToJson())!["bridges.use"]);
    }

    [Fact]
    public void Whoever_edits_the_file_by_hand_may_write_as_they_like()
    {
        var settings = Read("""
            {
              // A comment.
              "PROTECTION.block": false,
              "proxy.socksPort": 9150,
              "connect.allowedPorts": "443",
              "apps.rules": ["direct name:steam.exe", "what is this", "tor name:mail.exe"],
              "sites.rules": ["what is this"],
            }
            """);

        Assert.False(settings.Get(SettingsRegistry.Block));
        Assert.Equal(9150, settings.Get(SettingsRegistry.SocksPort));
        Assert.Equal([443], settings.Get(SettingsRegistry.AllowedPorts));
        Assert.Equal(2, settings.Get(SettingsRegistry.Apps).Length);
        Assert.Empty(settings.Get(SettingsRegistry.Sites));
        Assert.Contains("what is this", settings.ToJson(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\0\0\0\0")]
    [InlineData("{ \"look.theme\": \"da")]
    [InlineData("[]")]
    [InlineData("null")]
    public void A_damaged_file_is_noticed(string json) => Assert.Null(AppSettings.FromJson(json, SystemKind.Windows));

    /// <summary>In 3.x "Restore default settings" left some settings as they were.</summary>
    [Fact]
    public void Back_to_the_defaults_means_every_setting()
    {
        var changed = SettingsRegistry.All.Aggregate(New, (settings, setting) => settings.WithText(setting, Another(setting))!);
        Assert.All(SettingsRegistry.All, setting => Assert.True(changed.IsChanged(setting), setting.Key));

        var restored = changed.WithDefaults();

        Assert.All(SettingsRegistry.All, setting => Assert.Equal(setting.DefaultTextOn(SystemKind.Windows), restored.TextOf(setting)));
        Assert.Equal(New, restored);
    }

    /// <summary>Nobody becomes a new user again with it.</summary>
    [Fact]
    public void That_the_first_questions_are_answered_stays_also_when_everything_goes_back_to_the_defaults()
    {
        Assert.False(New.HasAnswered);
        Assert.True(Read(New.WithAnswered().ToJson()).WithDefaults().HasAnswered);
    }

    [Fact]
    public void A_secret_never_stands_in_the_file()
    {
        var settings = New.With(SettingsRegistry.UpstreamLogin, new ProxyLogin("jane", "secret word"));

        Assert.Equal(New.ToJson(), settings.ToJson());
        Assert.Equal("jane:secret word", settings.Secrets()["upstreamProxy.login"]);
        Assert.Equal(settings, New.WithSecrets(new Dictionary<string, string> { ["upstreamProxy.login"] = "jane:secret word", ["onion.1"] = "key" }));
    }

    private static AppSettings Read(string json) => AppSettings.FromJson(json, SystemKind.Windows)!;

    private static string Another(Setting setting) => setting.Key switch
    {
        "apps.rules" => "direct name:steam.exe",
        "sites.rules" => "blocked country:de",
        "bridges.fronts" => "on front.example",
        "bridges.country" or "route.exitCountry" or "route.entryCountry" => "CH",
        "route.entryRelay" or "route.exitRelay" => "0123456789ABCDEF0123456789ABCDEF01234567",
        "connect.allowedPorts" => "443",
        "names.ownEndings" => "corp.example",
        "sharing.interface" => "eth0",
        "upstreamProxy.address" => "proxy.example:1080",
        "upstreamProxy.login" => "jane",
        _ when setting.Words.IsEmpty => $"{setting.Range!.Value.To}",
        _ => setting.Words.First(word => word != setting.DefaultTextOn(SystemKind.Windows)),
    };
}
