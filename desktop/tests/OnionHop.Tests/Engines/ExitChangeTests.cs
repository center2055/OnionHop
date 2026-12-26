using FakeTor.Scripts;
using OnionHop.Core.Connecting;
using OnionHop.Tests.FakeTorTests;

namespace OnionHop.Tests.Engines;

/// <summary>Another exit while Tor runs, and relays that the user has chosen.</summary>
public sealed class ExitChangeTests : SessionTests
{
    private const string HasTheList = "650 STATUS_CLIENT NOTICE BOOTSTRAP PROGRESS=50 TAG=loading_descriptors SUMMARY=\"x\"\r\n";
    private static readonly TorScript AtTheStart = ReadyScripts.StuckAt10.With(
        new ScriptedAnswer("GETINFO consensus/valid-until", "250-consensus/valid-until=\"2099-01-01 00:00:00\"\r\n250 OK\r\n"));

    [Fact]
    public async Task The_exit_changes_while_connected()
    {
        var session = await Bench.ConnectedAsync(Site);
        Assert.Null(await session.ChangeExitAsync(new RelayPin.Country("US"), Cancel));
        Assert.Equal("US", (await RouteOfCheckAsync(session, "2")).Exit!.Country);
        Assert.Null(await session.ChangeExitAsync(null, Cancel));
        Assert.Equal(ReasonCode.CountryHasNoExit, (await session.ChangeExitAsync(new RelayPin.Country("aq"), Cancel))!.Code);
    }

    /// <summary>
    /// Without the first word one request in ten still leaves in the old country. It is never set back while Tor runs: that
    /// brings the pairs of circuits back, whatever the configuration says (measured).
    /// </summary>
    [Fact]
    public async Task Only_the_words_that_were_measured_change_the_exit()
    {
        var session = await Bench.ConnectedAsync(Good.With(
            new ScriptedAnswer("SETCONF ConfluxEnabled=0 ExitNodes={de} StrictNodes=1", "250 OK\r\n"),
            new ScriptedAnswer("SETCONF ExitNodes", "553 not as measured\r\n"),
            new ScriptedAnswer("SETCONF ConfluxEnabled", "553 not as measured\r\n"),
            new ScriptedAnswer("RESETCONF ExitNodes StrictNodes", "250 OK\r\n"),
            new ScriptedAnswer("RESETCONF", "553 not as measured\r\n")));
        Assert.Null(await session.ChangeExitAsync(new RelayPin.Country("de"), Cancel));
        Assert.Null(await session.ChangeExitAsync(null, Cancel));
    }

    /// <summary>3.x said that the exit had changed without looking at the answer.</summary>
    [Fact]
    public async Task An_exit_that_Tor_refuses_is_not_reported_as_changed()
    {
        var session = await Bench.ConnectedAsync(Good.With(new ScriptedAnswer("SETCONF ConfluxEnabled=0 ExitNodes", "553 Unable to set option: no\r\n")));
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

    /// <summary>The user has changed their mind before Tor had the list of relays, so the old choice must not end it.</summary>
    [Fact]
    public async Task An_exit_that_was_given_up_during_the_start_is_not_looked_up_any_more()
    {
        var script = AtTheStart.With(new ScriptedAnswer("RESETCONF ExitNodes StrictNodes", HasTheList + "250 OK\r\n"));
        var session = await Bench.StartAsync(script, Starts.Direct(Bench.Port) with { Route = new RouteChoice(null, new RelayPin.Relay(Starts.Print)) });
        Assert.Null(await session.ChangeExitAsync(null, Cancel));
        await EngineBench.ReachesAsync(session, 50);
        await Assert.ThrowsAsync<TimeoutException>(() => session.Exited.WaitAsync(TimeSpan.FromSeconds(1), Cancel));
    }

    /// <summary>A choice can come from the command line, and what is no country could be a command of its own.</summary>
    [Fact]
    public async Task What_is_neither_a_country_nor_a_relay_is_refused_while_connected()
    {
        var session = await Bench.ConnectedAsync(Good);
        foreach (var pin in new RelayPin[] { new RelayPin.Country("de}\r\nSIGNAL HALT"), new RelayPin.Relay("Jane") })
        {
            Assert.Equal(ReasonCode.ConfigRefused, (await session.ChangeExitAsync(pin, Cancel))!.Code);
        }

        Assert.Null(await session.TakeNewRouteAsync(Cancel));
    }

    [Fact]
    public async Task A_refused_change_during_the_start_leaves_the_old_exit()
    {
        var script = AtTheStart.With(new ScriptedAnswer("SETCONF ConfluxEnabled=0 ExitNodes", "553 no\r\n"), new ScriptedAnswer("SIGNAL NEWNYM", HasTheList + "250 OK\r\n"));
        var session = await Bench.StartAsync(script, Starts.Direct(Bench.Port) with { Route = new RouteChoice(null, new RelayPin.Relay(Starts.Print)) });
        Assert.NotNull(await session.ChangeExitAsync(new RelayPin.Country("de"), Cancel));
        Assert.Null(await session.TakeNewRouteAsync(Cancel));
        Assert.Equal(ReasonCode.PinnedExitUnavailable, (await session.Exited.WaitAsync(FakeTorLab.Patience, Cancel)).Code);
    }

    [Fact]
    public async Task A_Tor_that_dies_while_a_relay_is_looked_up_keeps_its_own_reason()
    {
        var script = Good.With(new ScriptedAnswer("GETINFO consensus/valid-until", "", ThenClose: true));
        var session = await Bench.StartAsync(script, Starts.Direct(Bench.Port) with { Route = new RouteChoice(null, new RelayPin.Relay(Starts.Print)) });
        Assert.Equal(new Reason(ReasonCode.EngineStopped, "It ended with code 0"), await session.Exited.WaitAsync(FakeTorLab.Patience, Cancel));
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
