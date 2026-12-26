using FakeTor.Scripts;
using OnionHop.Core.Connecting;
using OnionHop.Tests.FakeTorTests;

namespace OnionHop.Tests.Engines;

/// <summary>Another exit while Tor runs, and relays that the user has chosen.</summary>
public sealed class ExitChangeTests : SessionTests
{
    [Fact]
    public async Task The_exit_changes_while_connected()
    {
        await UseClockAsync();
        var session = await Bench.ConnectedAsync(Site);
        Assert.Null(await session.ChangeExitAsync(new RelayPin.Country("US"), Cancel));
        Assert.Equal("US", (await RouteOfCheckAsync(session, "2")).Exit!.Country);
        Assert.Null(await Clock.RunUntilAsync(session.ChangeExitAsync(null, Cancel)));
        Assert.Equal(ReasonCode.CountryHasNoExit, (await session.ChangeExitAsync(new RelayPin.Country("aq"), Cancel))!.Code);
    }

    /// <summary>Without this Tor would use only one circuit for each connection until its end, which is slower.</summary>
    [Fact]
    public async Task Pairs_of_circuits_come_back_four_seconds_after_the_change()
    {
        await UseClockAsync();
        var session = await Bench.ConnectedAsync(Good.With(
            new ScriptedAnswer("SETCONF ConfluxEnabled=0 ExitNodes={de} StrictNodes=1", "250 OK\r\n"),
            new ScriptedAnswer("SETCONF ConfluxEnabled", "553 not as measured\r\n"),
            new ScriptedAnswer("RESETCONF ConfluxEnabled", "", ThenClose: true)));
        Assert.Null(await session.ChangeExitAsync(new RelayPin.Country("de"), Cancel));
        Clock.Advance(TimeSpan.FromSeconds(3.9));
        await Task.Delay(100, Cancel);
        Assert.False(session.Exited.IsCompleted);
        Clock.Advance(TimeSpan.FromSeconds(0.2));
        await session.Exited.WaitAsync(FakeTorLab.Patience, Cancel);
    }

    /// <summary>3.x said that the exit had changed without looking at the answer.</summary>
    [Fact]
    public async Task An_exit_that_Tor_refuses_is_not_reported_as_changed()
    {
        var session = await Bench.ConnectedAsync(Good.With(new ScriptedAnswer("SETCONF ConfluxEnabled", "553 Unable to set option: no\r\n")));
        Assert.Equal(new Reason(ReasonCode.ConfigRefused, "Unable to set option: no"), await session.ChangeExitAsync(new RelayPin.Country("de"), Cancel));
    }

    [Theory]
    [InlineData("C1", null)]
    [InlineData("A1", "The network does not use it for that")]
    [InlineData("D1", "It is not in the list of relays")]
    public async Task A_chosen_exit_relay_is_looked_up(string two, string? problem)
    {
        var pin = new RelayPin.Relay(string.Concat(Enumerable.Repeat(two, 20)));
        var expected = problem is null ? null : new Reason(ReasonCode.PinnedExitUnavailable, problem);

        var session = await Bench.ConnectedAsync(Site);
        Assert.Equal(expected, await session.ChangeExitAsync(pin, Cancel));
        await session.DisposeAsync();

        // From the start on: Tor itself would wait without a word.
        session = await Bench.StartAsync(Site, Starts.Direct(Bench.Port) with { Route = new RouteChoice(null, pin) });
        if (expected is not null) Assert.Equal(expected, await session.Exited.WaitAsync(FakeTorLab.Patience, Cancel));
        else await EngineBench.ReachesAsync(session, 100);
    }

    [Fact]
    public async Task A_relay_that_is_a_bad_exit_or_no_guard_is_not_taken()
    {
        var script = Good with { Relays = [.. Good.Relays, new TorRelay("bad", Starts.Print, "203.0.113.9", "de", "Exit", "BadExit", "Running", "Valid")] };
        var asExit = await Bench.StartAsync(script, Starts.Direct(Bench.Port) with { Route = new RouteChoice(null, new RelayPin.Relay(Starts.Print)) });
        Assert.Equal(ReasonCode.PinnedExitUnavailable, (await asExit.Exited.WaitAsync(FakeTorLab.Patience, Cancel)).Code);
        var asFirst = await Bench.StartAsync(script, Starts.Direct(Bench.Port) with { Route = new RouteChoice(new RelayPin.Relay(Starts.Print), null) });
        Assert.Equal(ReasonCode.PinnedFirstRelayUnavailable, (await asFirst.Exited.WaitAsync(FakeTorLab.Patience, Cancel)).Code);
    }

    /// <summary>The list on the disk may be old and lack a relay that is there.</summary>
    [Fact]
    public async Task An_old_list_says_nothing_about_a_relay()
    {
        var script = Good.With(new ScriptedAnswer("GETINFO consensus/valid-until", "250-consensus/valid-until=\"2020-01-01 00:00:00\"\r\n250 OK\r\n"));
        var session = await Bench.ConnectedAsync(script);
        Assert.Null(await session.ChangeExitAsync(new RelayPin.Relay(Starts.Print), Cancel));
    }
}
