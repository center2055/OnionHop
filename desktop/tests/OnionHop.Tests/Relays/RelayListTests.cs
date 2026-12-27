using System.Collections.Immutable;
using System.Globalization;
using OnionHop.Core;
using OnionHop.Core.Relays;
using OnionHop.Core.Runtime;
using OnionHop.Core.Storage;
using OnionHop.Tests.Engines;
using OnionHop.Tests.Fakes;

namespace OnionHop.Tests.Relays;

/// <summary>The list as Tor tells it and as it is kept for the next start.</summary>
public sealed class RelayListTests
{
    private static readonly DateTimeOffset When = new(2026, 10, 3, 14, 0, 0, TimeSpan.Zero);

    private static string Print(string two) => string.Concat(Enumerable.Repeat(two, 20));

    private static string Identity(string two) => Convert.ToBase64String(Convert.FromHexString(Print(two))).TrimEnd('=');

    private static string Entry(string name, string two, string flags, string more = "w Bandwidth=5200\n") =>
        $"r {name} {Identity(two)} AAAAAAAAAAAAAAAAAAAAAAAAAAA 2038-01-01 00:00:00 192.0.2.7 9001 0\ns {flags}\n{more}";

    [Fact]
    public void A_relay_is_offered_only_for_what_the_network_uses_it()
    {
        var all = ListedRelay.ReadAll(
            Entry("way out", "A1", "") + Entry("exit", "A2", "Exit Fast Running Valid") + Entry("first", "A3", "Fast Guard Running Valid") + Entry("both", "A4", "Exit Guard Running Valid")
            + Entry("middle", "A5", "Fast Running Valid") + Entry("cheat", "A6", "BadExit Exit Running Valid") + Entry("gone", "A7", "Exit Valid") + Entry("unproven", "A8", "Exit Running"));

        Assert.Equal([("exit", true, false), ("first", false, true), ("both", true, true)], all.Select(relay => (relay.Name, relay.CanBeExit, relay.CanBeFirst)));
        Assert.Equal(Print("A2"), all[0].Fingerprint);
    }

    /// <summary>Tor counts in thousands of bytes.</summary>
    [Theory]
    [InlineData("w Bandwidth=5200\n", 5_200_000)]
    [InlineData("a [2001:db8::7]:9001\nw Bandwidth=20 Unmeasured=1\np accept 80,443\n", 20_000)]
    [InlineData("w Bandwidth=99999999999999999\n", 0)]
    [InlineData("w\n", 0)]
    [InlineData("", 0)]
    public void The_speed_of_a_relay_comes_from_its_own_line(string lines, long speed)
    {
        var all = ListedRelay.ReadAll(Entry("one", "A1", "Exit Running Valid", lines) + Entry("two", "A2", "Exit Running Valid", "w Bandwidth=1\n"));
        Assert.Equal([speed, 1000], all.Select(relay => relay.Speed));
    }

    [Theory]
    [InlineData("")]
    [InlineData("r\ns Exit Running Valid")]
    [InlineData("r one two three four five six seven\ns Exit Running Valid")]
    [InlineData("s Exit Running Valid\nw Bandwidth=1")]
    public void A_damaged_entry_is_no_relay(string list) => Assert.Empty(ListedRelay.ReadAll(list));

    [Fact]
    public void A_country_has_an_exit_only_if_one_of_its_relays_is_one()
    {
        var list = new RelayList(When, [new Relay(Print("A1"), "one", "SE", 1, true, false), new Relay(Print("A2"), "two", "NL", 1, false, true)]);
        Assert.True(list.HasExit("se"));
        Assert.False(list.HasExit("NL"));
        Assert.False(RelayList.None.HasExit("SE"));
    }

    /// <summary>3.8.3: on a Persian computer the year was 1405, and nobody could read it back.</summary>
    [Theory]
    [InlineData("en-US")]
    [InlineData("fa-IR")]
    [InlineData("ar-SA")]
    public void The_file_is_the_same_on_every_computer(string culture)
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            var list = new RelayList(When, [new Relay(Print("A1"), "one", "SE", 5_200_000, true, true), new Relay(Print("A2"), "Two2", "NL", 0, false, true)]);
            Assert.Equal($"OnionHop relays 1\n2026-10-03T14:00:00Z\n{Print("A1")} SE ef 5200000 one\n{Print("A2")} NL f 0 Two2\n", list.ToText());
            Assert.Equal(list, RelayList.Parse(list.ToText()));
            Assert.Equal(list, RelayList.Parse(list.ToText().Replace("\n", "\r\n", StringComparison.Ordinal)));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("OnionHop relays 2\n2026-10-03T14:00:00Z\n")]
    [InlineData("OnionHop relays 1\nyesterday\n")]
    [InlineData("OnionHop relays 1\n2026-10-03T14:00:00Z\nA1 SE e 1 one\n")]
    [InlineData("OnionHop relays 1\n2026-10-03T14:00:00Z\nA1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1 SE e 1 one")]
    [InlineData("OnionHop relays 1\n2026-10-03T14:00:00Z\nA1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1 SE x 1 one\n")]
    [InlineData("OnionHop relays 1\n2026-10-03T14:00:00Z\nA1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1 SE e 1 }SETCONF\n")]
    public void A_damaged_file_gives_no_list(string text) => Assert.Null(RelayList.Parse(text));

    [Fact]
    public async Task The_list_is_there_again_after_a_new_start()
    {
        var folder = EngineBench.NewFolder();
        try
        {
            var list = new RelayList(When, [new Relay(Print("A1"), "one", "SE", 5_200_000, true, true)]);
            await using (var data = await OpenAsync())
            {
                Assert.True(data.Relays.Current.IsEmpty);
                data.Relays.Update(_ => list);
            }

            Assert.True(File.Exists(Path.Combine(folder, Contracts.SettingsFiles.Relays)));
            await using var again = await OpenAsync();
            Assert.Equal(list, again.Relays.Current);
        }
        finally
        {
            await EngineBench.DeleteAsync(folder);
        }

        Task<UserData> OpenAsync() => UserData.OpenAsync(folder, Systems.Current, new FakeSecretProtection(), TimeProvider.System, _ => { });
    }

    [Fact]
    public void Two_lists_with_the_same_relays_are_the_same()
    {
        ImmutableArray<Relay> relays = [new Relay(Print("A1"), "one", "SE", 1, true, true)];
        Assert.Equal(new RelayList(When, relays), new RelayList(When, [.. relays]));
        Assert.NotEqual(new RelayList(When, relays), new RelayList(When.AddHours(1), relays));
        Assert.NotEqual(new RelayList(When, relays), new RelayList(When, []));
    }
}
