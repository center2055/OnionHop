using OnionHopV3.Core.Networking;
using Xunit;

namespace OnionHopV3.Tests.Networking;

/// <summary>
/// While not connected, OnionHop asked a public service for this computer's address every 15 seconds,
/// also from the tray. These rules decide when it may ask at all.
/// </summary>
public sealed class DirectIpStateTests
{
    private const string Home = "Ethernet=192.168.1.20+gw";
    private const string Cafe = "Wi-Fi=10.4.0.7+gw";
    private const string Address = "192.0.2.10";
    private static readonly DateTime Start = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private static DirectIpState KnownOnHome(DateTime at) =>
        DirectIpState.Unknown.Starting(Home).Finished(Home, Address, at);

    private static DirectIpState Fail(DirectIpState state, DateTime at) =>
        state.Starting(Home).Finished(Home, null, at);

    private static (int Lookups, DirectIpState State) RunTicksForAnHour(string? answer)
    {
        var state = DirectIpState.Unknown;
        var lookups = 0;
        for (var tick = 0; tick < 240; tick++)
        {
            var now = Start.AddSeconds(15 * tick);
            if (state.LookupDue(Home, now))
            {
                lookups++;
                state = state.Starting(Home).Finished(Home, answer, now);
            }
        }

        return (lookups, state);
    }

    [Fact]
    public void An_hour_of_ticks_asks_once()
    {
        var (lookups, state) = RunTicksForAnHour(Address);

        Assert.Equal(1, lookups);
        Assert.Equal(Address, state.Shown);
    }

    [Fact]
    public void An_hour_of_failures_asks_four_times()
    {
        // The first try and three retries.
        var (lookups, state) = RunTicksForAnHour(null);

        Assert.Equal(4, lookups);
        Assert.Null(state.Shown);
    }

    [Fact]
    public void Retries_after_10_30_and_60_seconds()
    {
        var state = DirectIpState.Unknown;
        foreach (var delay in new[] { 10, 30, 60 })
        {
            state = Fail(state, Start);
            Assert.False(state.LookupDue(Home, Start.AddSeconds(delay - 1)));
            Assert.True(state.LookupDue(Home, Start.AddSeconds(delay)));
        }

        state = Fail(state, Start);
        Assert.False(state.LookupDue(Home, Start.AddDays(1)));
    }

    [Fact]
    public void A_success_resets_the_retries()
    {
        var state = Fail(Fail(DirectIpState.Unknown, Start), Start)
            .Starting(Home).Finished(Home, Address, Start);

        Assert.Equal(0, state.Failures);
        Assert.Equal(Address, state.Shown);
        Assert.False(state.LookupDue(Home, Start.AddDays(1)));
    }

    [Fact]
    public void Another_network_is_due_and_drops_the_old_address()
    {
        var state = KnownOnHome(Start);
        Assert.True(state.LookupDue(Cafe, Start));

        state = state.Starting(Cafe);
        Assert.Null(state.Ip);
        Assert.Null(state.Shown);
    }

    [Fact]
    public void An_answer_for_the_previous_network_is_ignored()
    {
        var state = DirectIpState.Unknown.Starting(Home).Starting(Cafe).Finished(Home, Address, Start);

        Assert.Null(state.Ip);
        Assert.True(state.Running);
    }

    [Fact]
    public void No_second_lookup_while_one_is_running()
    {
        var first = DirectIpState.Unknown.Starting(Home);
        Assert.False(first.LookupDue(Home, Start.AddHours(5)));
        Assert.False(first.IsOld(Start.AddHours(5)));

        var again = KnownOnHome(Start).Starting(Home);
        Assert.False(again.LookupDue(Home, Start.AddHours(5)));
        Assert.False(again.IsOld(Start.AddHours(5)));
    }

    [Fact]
    public void A_failure_hides_the_address_but_keeps_the_baseline()
    {
        var now = Start.AddMinutes(1);
        var state = Fail(KnownOnHome(Start), now);

        Assert.Null(state.Shown);
        Assert.True(state.IsBaselineFor(Home, now));
    }

    [Fact]
    public void A_lookup_overtaken_by_a_tunnel_leaves_no_address()
    {
        // Its answer may be the Tor exit. As a baseline that would make the tunnel check meaningless.
        var state = DirectIpState.Unknown.Starting(Home).Abandoned(Home);
        Assert.Null(state.Ip);
        Assert.False(state.Running);
        Assert.True(state.LookupDue(Home, Start));
        Assert.False(state.IsBaselineFor(Home, Start));

        Assert.Equal(Address, KnownOnHome(Start).Starting(Home).Abandoned(Home).Ip);
    }

    [Fact]
    public void Baseline_only_for_the_same_network_and_five_minutes()
    {
        var state = KnownOnHome(Start);

        Assert.True(state.IsBaselineFor(Home, Start.AddMinutes(5)));
        Assert.False(state.IsBaselineFor(Home, Start.AddMinutes(5).AddSeconds(1)));
        Assert.False(state.IsBaselineFor(Cafe, Start));
        Assert.False(DirectIpState.Unknown.IsBaselineFor(Home, Start));
    }

    [Fact]
    public void Opening_the_window_asks_only_for_an_old_answer()
    {
        Assert.False(DirectIpState.Unknown.IsOld(Start));

        var known = KnownOnHome(Start);
        Assert.False(known.IsOld(Start.AddMinutes(10).AddSeconds(-1)));
        Assert.True(known.IsOld(Start.AddMinutes(10)));

        var failed = Fail(DirectIpState.Unknown, Start);
        Assert.False(failed.IsOld(Start.AddSeconds(59)));
        Assert.True(failed.IsOld(Start.AddSeconds(60)));
    }
}
