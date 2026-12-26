using OnionHop.Core.Bridges;
using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Core.Planning;

namespace OnionHop.Tests.Planning;

public sealed class NetworkMemoryTests
{
    private const string Home = "IR/gw:192.0.2.1", Cafe = "IR/gw:192.0.2.129";
    private const ReasonCode FromNetwork = ReasonCode.NoConnectionToBridge;
    private static readonly DateTimeOffset Now = PlanningSamples.Now;

    [Fact]
    public void Networks_are_told_apart_by_their_router_and_country() // (#89)
    {
        var memory = NetworkMemory.Empty.WithSuccess(Home, Transport.WebTunnel, Now).WithFailure(Cafe, Transport.Obfs4, FromNetwork, Now);

        Assert.Equal(Transport.WebTunnel, memory.In(Home, Now).Worked);
        Assert.Null(memory.In(Cafe, Now).Worked);
        Assert.Equal([Transport.Obfs4], memory.In(Cafe, Now).Failed);
        Assert.Empty(memory.In(Home, Now).Failed);
        Assert.Equal((Home, "??/gw:192.0.2.1", null), (NetworkMemory.KeyOf("IR", new NetworkKey("gw:192.0.2.1")), NetworkMemory.KeyOf(null, new NetworkKey("gw:192.0.2.1")), NetworkMemory.KeyOf("IR", null)));
    }

    [Fact]
    public void A_network_without_a_name_is_not_remembered()
    {
        var memory = NetworkMemory.Empty.WithSuccess(null, Transport.Obfs4, Now).WithFailure(null, Transport.Snowflake, FromNetwork, Now);

        Assert.Equal(NetworkMemory.Empty.ToJson(), memory.ToJson());
        Assert.Null(memory.In(null, Now).Worked);
    }

    [Fact]
    public void What_was_seen_grows_old()
    {
        var memory = NetworkMemory.Empty.WithSuccess(Home, Transport.WebTunnel, Now).WithFailure(Home, Transport.Obfs4, FromNetwork, Now).WithCountry("ir", Now);

        Assert.Equal(Transport.WebTunnel, memory.In(Home, Now.AddDays(14)).Worked);
        Assert.Null(memory.In(Home, Now.AddDays(14).AddSeconds(1)).Worked);
        Assert.NotEmpty(memory.In(Home, Now.AddHours(48)).Failed);
        Assert.Empty(memory.In(Home, Now.AddHours(48).AddSeconds(1)).Failed);
        Assert.Equal("IR", memory.CountryAt(Now.AddDays(30)));
        Assert.Null(memory.CountryAt(Now.AddDays(30).AddSeconds(1)));
    }

    /// <summary>The clock was wrong and was set right later. Such an entry would count for years.</summary>
    [Fact]
    public void An_entry_from_the_future_does_not_count()
    {
        var memory = NetworkMemory.Empty.WithSuccess(Home, Transport.WebTunnel, Now).WithFailure(Home, Transport.Obfs4, FromNetwork, Now).WithCountry("IR", Now);
        var before = Now.AddMinutes(-1);

        Assert.Equal((null, 0, null), (memory.In(Home, before).Worked, memory.In(Home, before).Failed.Count, memory.CountryAt(before)));
    }

    /// <summary>Else nothing could be remembered for this network until that day comes.</summary>
    [Fact]
    public void What_is_seen_now_replaces_an_entry_from_the_future()
    {
        var ahead = Now.AddYears(3);
        var memory = NetworkMemory.Empty.WithSuccess(Home, Transport.WebTunnel, ahead).WithFailure(Home, Transport.Obfs4, FromNetwork, ahead)
            .WithSuccess(Home, Transport.Snowflake, Now).WithFailure(Home, Transport.Obfs4, FromNetwork, Now);

        Assert.Equal(Transport.Snowflake, memory.In(Home, Now).Worked);
        Assert.Equal([Transport.Obfs4], memory.In(Home, Now).Failed);
    }

    [Fact]
    public void A_success_forgives_the_failure_of_the_same_kind()
    {
        var memory = NetworkMemory.Empty.WithFailure(Home, Transport.Obfs4, FromNetwork, Now).WithFailure(Home, Transport.Snowflake, FromNetwork, Now)
            .WithSuccess(Home, Transport.Obfs4, Now.AddMinutes(1));

        Assert.Equal([Transport.Snowflake], memory.In(Home, Now.AddMinutes(1)).Failed);
        Assert.Empty(memory.WithSuccess(Home, Transport.Snowflake, Now.AddMinutes(2)).In(Home, Now.AddMinutes(2)).Failed);
    }

    [Fact]
    public void What_worked_here_and_fails_now_does_not_lead_again() // (#98)
    {
        var memory = NetworkMemory.Empty.WithSuccess(Home, Transport.Obfs4, Now);

        Assert.Equal(Transport.Obfs4, memory.WithFailure(Home, Transport.Snowflake, FromNetwork, Now).In(Home, Now).Worked);
        Assert.Equal(Transport.Obfs4, memory.WithFailure(Cafe, Transport.Obfs4, FromNetwork, Now).In(Home, Now).Worked);
        Assert.Null(memory.WithFailure(Home, Transport.Obfs4, FromNetwork, Now).In(Home, Now).Worked);
    }

    [Theory] // (#89, 3.13)
    [InlineData(ReasonCode.NothingAnswered, true)]
    [InlineData(ReasonCode.NoConnectionToBridge, true)]
    [InlineData(ReasonCode.DownloadStalled, true)]
    [InlineData(ReasonCode.AdminDeclined, false)]
    [InlineData(ReasonCode.EngineMissing, false)]
    [InlineData(ReasonCode.TransportDidNotStart, false)]
    [InlineData(ReasonCode.NoBridges, false)]
    [InlineData(ReasonCode.NothingGetsOut, false)]
    [InlineData(ReasonCode.Canceled, false)]
    public void Only_what_comes_from_the_network_is_remembered_for_it(ReasonCode reason, bool isRemembered)
    {
        var past = NetworkMemory.Empty.WithSuccess(Home, Transport.Obfs4, Now).WithFailure(Home, Transport.Obfs4, reason, Now).In(Home, Now);

        Assert.Equal(isRemembered, past.Failed.Contains(Transport.Obfs4));
        Assert.Equal(isRemembered, past.Worked is null);
    }

    [Fact]
    public void Only_a_real_country_is_remembered() =>
        Assert.Equal("IR", NetworkMemory.Empty.WithCountry("IR", Now).WithCountry(null, Now).WithCountry("Iran", Now).CountryAt(Now));

    [Fact]
    public void Old_networks_make_room_for_new_ones()
    {
        var memory = NetworkMemory.Empty;
        for (var i = 0; i < 300; i++)
        {
            memory = memory.WithSuccess($"DE/gw:{i}", Transport.Direct, Now.AddMinutes(i)).WithFailure($"DE/gw:{i}", Transport.Obfs4, FromNetwork, Now.AddMinutes(i));
        }

        var later = Now.AddMinutes(300);
        Assert.Equal(Enumerable.Range(236, 64), Enumerable.Range(0, 300).Where(i => memory.In($"DE/gw:{i}", later).Worked is not null));
        Assert.Equal(Enumerable.Range(44, 256), Enumerable.Range(0, 300).Where(i => memory.In($"DE/gw:{i}", later).Failed.Count > 0));
    }

    [Fact]
    public void Comes_back_from_its_text()
    {
        var memory = NetworkMemory.Empty.WithSuccess(Home, Transport.WebTunnel, Now).WithFailure(Home, Transport.Meek, FromNetwork, Now).WithCountry("IR", Now);

        var read = NetworkMemory.Parse(memory.ToJson())!;

        Assert.Equal(memory.ToJson(), read.ToJson());
        Assert.Equal((Transport.WebTunnel, "IR"), (read.In(Home, Now).Worked, read.CountryAt(Now)));
        Assert.Equal([Transport.Meek], read.In(Home, Now).Failed);
        Assert.Contains("\"webTunnel\"", memory.ToJson(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{\"worked\":[{\"network\":\"x\",\"transport\":2,\"at\":\"2026-01-15T12:00:00+00:00\"}]}")]
    [InlineData("{\"worked\":[{\"network\":null,\"transport\":\"obfs4\",\"at\":\"2026-01-15T12:00:00+00:00\"}]}")]
    [InlineData("{\"worked\":[{\"transport\":\"obfs4\",\"at\":\"2026-01-15T12:00:00+00:00\"}]}")]
    [InlineData("{\"worked\":[{\"network\":\"x\"")]
    [InlineData("""{"worked":[{"network":"\ud800","transport":"obfs4","at":"2026-01-15T12:00:00+00:00"}]}""")]
    public void A_damaged_text_is_seen(string json) => Assert.Null(NetworkMemory.Parse(json));

    [Fact]
    public void An_empty_text_is_an_empty_memory() =>
        Assert.Equal(NetworkMemory.Empty.ToJson(), NetworkMemory.Parse("""{"worked":[null],"failed":null,"country":null}""")!.ToJson());

    [Fact]
    public void What_3x_remembered_goes_on_to_count()
    {
        const string winners = """
            {
              "IR/gw:192.0.2.1": {"Transport": "snowflake", "UseBridges": true, "SucceededUtc": "2026-01-15T10:00:00+00:00"},
              "IR/198.51": {"Transport": "obfs4", "UseBridges": true, "SucceededUtc": "2026-01-15T10:00:00+00:00"},
              "IR/gw:192.0.2.2": {"Transport": "conjure", "UseBridges": true, "SucceededUtc": "2026-01-15T10:00:00+00:00"},
              "IR/gw:192.0.2.3": null
            }
            """;
        const string failures = """{"IR/gw:192.0.2.1|obfs4": "2026-01-15T09:00:00+00:00", "IR/gw:192.0.2.1|meek-azure": "2026-01-15T09:00:00+00:00", "nonsense": "2026-01-15T09:00:00+00:00"}""";
        const string country = """{"Country": "ir", "DetectedUtc": "2026-01-14T09:00:00+00:00"}""";

        var memory = NetworkMemory.Empty.WithOldVersion(winners, failures, country);

        Assert.Equal((Transport.Snowflake, "IR"), (memory.In(Home, Now).Worked, memory.CountryAt(Now)));
        Assert.Equal([Transport.Obfs4, Transport.Meek], memory.In(Home, Now).Failed.Order());
        Assert.Equal((null, null), (memory.In("IR/198.51", Now).Worked, memory.In("IR/gw:192.0.2.2", Now).Worked));
        Assert.Equal(memory.ToJson(), memory.WithOldVersion(winners, failures, country).ToJson());
    }

    [Fact]
    public void What_3x_remembered_never_replaces_something_newer()
    {
        const string winners = """{"IR/gw:192.0.2.1": {"Transport": "snowflake", "UseBridges": true, "SucceededUtc": "2026-01-10T10:00:00+00:00"}}""";
        const string country = """{"Country": "IR", "DetectedUtc": "2026-01-10T10:00:00+00:00"}""";
        var newer = NetworkMemory.Empty.WithSuccess(Home, Transport.WebTunnel, Now).WithCountry("DE", Now);

        Assert.Equal(newer.ToJson(), newer.WithOldVersion(winners, null, country).ToJson());
    }

    [Fact]
    public void A_winner_of_3x_that_failed_later_does_not_come_back() // (#98)
    {
        const string winners = """{"IR/gw:192.0.2.1": {"Transport": "snowflake", "UseBridges": true, "SucceededUtc": "2026-01-15T10:00:00+00:00"}}""";
        const string failures = """{"IR/gw:192.0.2.1|snowflake": "2026-01-15T11:00:00+00:00"}""";
        var failedHere = NetworkMemory.Empty.WithOldVersion(winners, null, null).WithFailure(Home, Transport.Snowflake, FromNetwork, Now);

        Assert.Null(NetworkMemory.Empty.WithOldVersion(winners, failures, null).In(Home, Now).Worked);

        var failedBefore = NetworkMemory.Empty.WithOldVersion(winners, failures.Replace("T11", "T09", StringComparison.Ordinal), null).In(Home, Now);
        Assert.Equal((Transport.Snowflake, 0), (failedBefore.Worked, failedBefore.Failed.Count));
        Assert.Null(failedHere.WithOldVersion(winners, null, null).In(Home, Now).Worked);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[1]")]
    [InlineData("{\"IR/gw:192.0.2.1\": 5}")]
    [InlineData("""{"\ud800/gw:192.0.2.1|obfs4": "2026-01-15T12:00:00+00:00", "Country": "\ud800"}""")]
    public void A_missing_or_damaged_file_of_3x_adds_nothing(string? text) =>
        Assert.Equal(NetworkMemory.Empty.ToJson(), NetworkMemory.Empty.WithOldVersion(text, text, text).ToJson());
}
