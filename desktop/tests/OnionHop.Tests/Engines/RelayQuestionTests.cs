using System.Globalization;
using FakeTor.Scripts;

namespace OnionHop.Tests.Engines;

/// <summary>The list for the page Relays, from the running Tor and from nobody else.</summary>
public sealed class RelayQuestionTests : SessionTests
{
    private const string Time = "GETINFO consensus/valid-after";

    [Fact]
    public async Task Tor_tells_the_relays_that_can_be_chosen_with_their_countries()
    {
        var session = await Bench.ConnectedAsync(Good.With(new ScriptedAnswer(Time, "250-consensus/valid-after=\"2026-10-03 14:00:00\"\r\n250 OK\r\n")));
        var list = await session.ReadRelaysAsync(Cancel);

        Assert.Equal(new DateTimeOffset(2026, 10, 3, 14, 0, 0, TimeSpan.Zero), list!.AsOf);
        Assert.Equal(["exitfour SE", "exitone SE", "exitthree US", "exittwo DE"], list.All.Where(relay => relay.CanBeExit).Select(relay => $"{relay.Name} {relay.Country}").Order(StringComparer.Ordinal));
        Assert.Equal(["guardone DE", "guardtwo NL"], list.All.Where(relay => relay.CanBeFirst).Select(relay => $"{relay.Name} {relay.Country}").Order(StringComparer.Ordinal));
        Assert.All(list.All, relay => Assert.Equal(1_000_000, relay.Speed));
    }

    /// <summary>Each relay asked alone would be thousands of questions.</summary>
    [Fact]
    public async Task The_countries_of_a_real_number_of_relays_are_all_found()
    {
        const int count = 3000;
        var many = Enumerable.Range(0, count).Select(i => new TorRelay(
            $"relay{i}", i.ToString("X40", CultureInfo.InvariantCulture), $"198.18.{i / 250}.{i % 250}", i % 3 == 0 ? "??" : i % 3 == 1 ? "se" : "nl", "Exit", "Running", "Valid"));
        var session = await Bench.ConnectedAsync(Good with { Relays = [.. Good.Relays, .. many] });

        var list = await session.ReadRelaysAsync(Cancel);
        Assert.Equal(count / 3, list!.All.Count(relay => relay.Name.StartsWith("relay", StringComparison.Ordinal) && relay.Country == "NL"));
        Assert.DoesNotContain(list.All, relay => relay.Name == "relay3");
    }

    [Theory]
    [InlineData(Time, "551 No consensus available\r\n")]
    [InlineData("GETINFO ns/all", "551 No consensus available\r\n")]
    [InlineData("GETINFO ns/all", "250-ns/all=\r\n250 OK\r\n")]
    [InlineData("GETINFO ip-to-country", "551 GeoIP data not loaded\r\n")]
    public async Task Without_a_whole_answer_there_is_no_list(string question, string answer)
    {
        var session = await Bench.ConnectedAsync(Good.With(new ScriptedAnswer(question, answer)));
        Assert.Null(await session.ReadRelaysAsync(Cancel));
    }

    [Fact]
    public async Task A_Tor_that_ends_during_the_question_gives_no_list()
    {
        var session = await Bench.ConnectedAsync(Good.With(new ScriptedAnswer("GETINFO ns/all", "", ThenClose: true)));
        Assert.Null(await session.ReadRelaysAsync(Cancel));
    }

    [Fact]
    public async Task ArtiHop_tells_none()
    {
        var session = await Bench.StartArtiHopAsync();
        Assert.Null(await session.ReadRelaysAsync(Cancel));
    }
}
