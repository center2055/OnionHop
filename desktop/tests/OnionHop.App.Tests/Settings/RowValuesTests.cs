using System.Collections.Immutable;
using OnionHop.App.Languages;
using OnionHop.App.Settings;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;

namespace OnionHop.App.Tests.Settings;

/// <summary>What people type and choose, and what of it is saved.</summary>
public sealed class RowValuesTests
{
    private static AppSettings New { get; } = AppSettings.New(SystemKind.Windows);

    public static TheoryData<string> Choices => [.. SettingsTable.Rows.Where(row => row.Kind is RowKind.List or RowKind.Segments).Select(row => $"{row.Id}")];

    /// <summary>A line that the settings do not know would jump back when it is chosen.</summary>
    [Theory]
    [MemberData(nameof(Choices))]
    public void Every_line_of_a_list_can_be_chosen(string name)
    {
        var id = Enum.Parse<RowId>(name);
        var (row, facts, texts) = (RowOf(id), new SettingsFacts(SystemKind.Windows, UpdateChannel.Stable), Texts.Of(Language.English));
        var choices = RowChoices.Of(id, New, facts, texts);

        Assert.NotEmpty(choices);
        Assert.Contains(RowValues.Read(row, New, UpdateChannel.Stable), choices.Select(choice => choice.Value));
        Assert.All(choices, choice =>
        {
            var changed = RowValues.Write(row, (string)choice.Value!, New).Settings;
            Assert.NotNull(changed);
            Assert.Equal(choice.Value, RowValues.Read(row, changed, UpdateChannel.Stable));
            Assert.Equal(choice.Text, SettingsText.WordsOf(row, changed, facts, texts));
        });
    }

    [Theory]
    [InlineData(RowId.SocksPort, " 9150 ", "9150")]
    [InlineData(RowId.SocksPort, "۹۱۵۰", "9150")]
    [InlineData(RowId.SocksPort, "", "9050")]
    [InlineData(RowId.TunnelMtu, "1280", "1280")]
    [InlineData(RowId.TunnelMtu, "", "")]
    [InlineData(RowId.AllowedPorts, "443; 80،8080", "443, 80, 8080")]
    [InlineData(RowId.OwnEndings, "corp.example intra.example, corp.example", "corp.example, intra.example")]
    [InlineData(RowId.UpstreamAddress, "socks5://proxy.example:1080/", "proxy.example:1080")]
    [InlineData(RowId.UpstreamAddress, "", "")]
    [InlineData(RowId.EntryRelay, "0123 4567 89AB CDEF 0123  4567 89AB CDEF 0123 4567", "0123456789ABCDEF0123456789ABCDEF01234567")]
    internal void What_people_type_is_read_with_patience(RowId id, string typed, string saved)
    {
        var changed = RowValues.Write(RowOf(id), typed, New).Settings;

        Assert.NotNull(changed);
        Assert.Equal(saved, RowValues.Read(RowOf(id), changed, UpdateChannel.Stable));
    }

    [Theory]
    [InlineData(RowId.SocksPort, "99999", "A whole number from 1024 to 65535.")]
    [InlineData(RowId.SocksPort, "9080", "SOCKS and HTTP need two different ports.")]
    [InlineData(RowId.HttpPort, "abc", "A whole number from 1024 to 65535.")]
    [InlineData(RowId.TunnelMtu, "100", "A whole number from 576 to 9000.")]
    [InlineData(RowId.AllowedPorts, "80, 99999, web", "This cannot be used here: 99999, web")]
    [InlineData(RowId.OwnEndings, "corp.example, 192.0.2.1", "This cannot be used here: 192.0.2.1")]
    [InlineData(RowId.EntryRelay, "bear", "A fingerprint has 40 characters, from 0 to 9 and from A to F.")]
    [InlineData(RowId.UpstreamAddress, "proxy.example", "Write it like this: proxy.example:1080")]
    [InlineData(RowId.UpstreamUser, "jane:secret", "A user name has no colon.")]
    [InlineData(RowId.UpstreamPassword, "secret", "Type the user name first.")]
    internal void What_is_not_allowed_says_why(RowId id, string typed, string why)
    {
        var answer = RowValues.Write(RowOf(id), typed, New);

        Assert.Null(answer.Settings);
        Assert.Equal(why, Texts.Of(Language.English).Say(answer.Problem!.Key, answer.Problem.Values.AsSpan()));
    }

    /// <summary>Names with several parts were cut down to their last two in 3.x, and a front with the wrong name does nothing.</summary>
    [Fact]
    public void A_front_keeps_its_whole_name_and_those_that_are_off_stay()
    {
        var before = New.With(SettingsRegistry.Fronts, ImmutableArray.Create(new OwnFront("old.example", IsOn: true), new OwnFront("off.example", IsOn: false)));

        var after = RowValues.Write(RowOf(RowId.Fronts), "https://a.b.front.example/path, cdn.example", before).Settings!;

        Assert.Equal("a.b.front.example, cdn.example", RowValues.Read(RowOf(RowId.Fronts), after, UpdateChannel.Stable));
        Assert.Equal([new OwnFront("a.b.front.example", IsOn: true), new OwnFront("cdn.example", IsOn: true), new OwnFront("off.example", IsOn: false)], after.Get(SettingsRegistry.Fronts));
    }

    [Fact]
    public void The_password_goes_in_and_never_comes_out()
    {
        var before = New.With(SettingsRegistry.UpstreamLogin, new ProxyLogin("jane", null));

        var after = RowValues.Write(RowOf(RowId.UpstreamPassword), " secret: 1 ", before).Settings!;

        Assert.Equal(new ProxyLogin("jane", " secret: 1 "), after.Get(SettingsRegistry.UpstreamLogin));
        Assert.Equal("", RowValues.Read(RowOf(RowId.UpstreamPassword), after, UpdateChannel.Stable));

        // Another name keeps it, an empty field says nothing about it, and without a name it is gone.
        Assert.Equal(new ProxyLogin("joe", " secret: 1 "), RowValues.Write(RowOf(RowId.UpstreamUser), "joe", after).Settings!.Get(SettingsRegistry.UpstreamLogin));
        Assert.Same(after, RowValues.Write(RowOf(RowId.UpstreamPassword), "", after).Settings);
        Assert.Null(RowValues.Write(RowOf(RowId.UpstreamUser), "", after).Settings!.Get(SettingsRegistry.UpstreamLogin));
    }

    /// <summary>The reason stands beside the field, where everybody can read it.</summary>
    [Fact]
    public void A_password_that_is_not_allowed_is_not_in_the_reason()
    {
        var answer = RowValues.Write(RowOf(RowId.UpstreamPassword), "secret\u0007", New.With(SettingsRegistry.UpstreamLogin, new ProxyLogin("jane", null)));

        Assert.Null(answer.Settings);
        Assert.DoesNotContain("secret", Texts.Of(Language.English).Say(answer.Problem!.Key, answer.Problem.Values.AsSpan()), StringComparison.Ordinal);
    }

    /// <summary>A relay has no line among the countries. Whoever takes one means it instead of the relay.</summary>
    [Fact]
    public void Another_exit_country_takes_the_place_of_one_relay()
    {
        var before = New.With(SettingsRegistry.ExitRelay, "0123456789ABCDEF0123456789ABCDEF01234567");
        Assert.Equal(RowValues.OneRelay, RowValues.Read(RowOf(RowId.ExitCountry), before, UpdateChannel.Stable));

        var after = RowValues.Write(RowOf(RowId.ExitCountry), "AT", before).Settings!;

        Assert.Equal(("AT", null), (after.Get(SettingsRegistry.ExitCountry), after.Get(SettingsRegistry.ExitRelay)));
        Assert.Same(before, RowValues.Write(RowOf(RowId.ExitCountry), RowValues.OneRelay, before).Settings);
    }

    /// <summary>A preview hears of previews and a finished version of finished ones, until somebody chooses.</summary>
    [Theory]
    [InlineData("auto", UpdateChannel.Stable, "off")]
    [InlineData("auto", UpdateChannel.Preview, "on")]
    [InlineData("stable", UpdateChannel.Preview, "off")]
    [InlineData("preview", UpdateChannel.Stable, "on")]
    internal void The_switch_for_previews_shows_what_this_version_does(string chosen, UpdateChannel usual, string shown) =>
        Assert.Equal(shown, RowValues.Read(RowOf(RowId.Previews), New.WithText(SettingsRegistry.UpdateChannel, chosen)!, usual));

    [Theory]
    [InlineData("System", "on", "off")]
    [InlineData("Socks", "on", "on")]
    [InlineData("Local", "off", "off")]
    public void Two_switches_say_what_the_system_proxy_does(string scope, string proxy, string onlySocks)
    {
        var settings = New.With(SettingsRegistry.ProxyScope, Enum.Parse<ProxyScope>(scope));

        Assert.Equal((proxy, onlySocks), (RowValues.Read(RowOf(RowId.SystemProxy), settings, UpdateChannel.Stable), RowValues.Read(RowOf(RowId.OnlySocks), settings, UpdateChannel.Stable)));
        Assert.Equal(proxy == "off", RowValues.IsChanged(RowOf(RowId.SystemProxy), settings));
        Assert.Equal(onlySocks == "on", RowValues.IsChanged(RowOf(RowId.OnlySocks), settings));
    }

    /// <summary>3.x and the command line allow more than the list has. An empty list would look as if nothing was chosen.</summary>
    [Fact]
    public void A_number_that_is_not_among_the_usual_ones_has_a_line_too()
    {
        var settings = New.With(SettingsRegistry.Timeout, 77).With(SettingsRegistry.CircuitMinutes, 45);
        var (facts, texts) = (new SettingsFacts(SystemKind.Windows, UpdateChannel.Stable), Texts.Of(Language.English));

        Assert.Equal("77 seconds", SettingsText.WordsOf(RowOf(RowId.Timeout), settings, facts, texts));
        Assert.Equal(["10 minutes", "30 minutes", "45 minutes", "60 minutes"], RowChoices.Of(RowId.CircuitMinutes, settings, facts, texts).Select(choice => choice.Text));
    }

    [Fact]
    public void Everything_that_can_be_changed_can_be_set_back() => Assert.All(
        SettingsTable.Rows.Where(row => row is { Setting: not null, Kind: not RowKind.Link } && row.Id is not (RowId.UpstreamPassword or RowId.AllowedPorts)),
        row =>
        {
            Assert.False(RowValues.IsChanged(row, New), $"{row.Id}");
            var changed = Changes.With(row, Changes.Ready(row, New));
            Assert.True(RowValues.IsChanged(row, changed), $"{row.Id}");
            Assert.False(RowValues.IsChanged(row, changed.WithDefault(row.Setting!)), $"{row.Id}");
        });

    private static SettingsRow RowOf(RowId id) => SettingsTable.Rows.First(row => row.Id == id);
}
