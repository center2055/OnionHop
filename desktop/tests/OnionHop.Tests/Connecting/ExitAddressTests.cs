using System.Net;
using OnionHop.Core.Connecting;

namespace OnionHop.Tests.Connecting;

/// <summary>
/// The address comes from websites and the relays from Tor. If Tor changes the exit in the middle of a check, the two do not
/// belong together, and Home would show a wrong address for minutes.
/// </summary>
public sealed class ExitAddressTests
{
    private static readonly IPAddress OfSweden = ConnectionBench.ExitAddress, OfHolland = IPAddress.Parse("192.0.2.8");

    [Fact]
    public async Task If_the_exit_changes_during_a_check_a_second_one_follows_at_once()
    {
        await using var bench = await InSwedenAsync();
        var checks = 0;
        bench.OnCheck = _ =>
        {
            // The first pages still come out in Sweden, and a page of the browser already does not.
            if (++checks == 1) bench.Engine.Session.Route = RouteTo("two", "NL");
            else bench.AddressSeen = OfHolland;
            return Task.FromResult<Reason?>(null);
        };

        await bench.RunUntilAsync(shot => shot.State is ConnectionState.Connected { Exit.Country: "NL" }, step: 5, most: 70);

        Assert.Equal(2, checks);
        Assert.Equal([new ExitInfo(OfSweden, "SE"), new ExitInfo(OfHolland, "NL")], Exits(bench).Distinct());
        Assert.DoesNotContain(bench.Shown, shot => shot is { State: ConnectionState.Connected { Exit: null }, Route.Exit: not null });
    }

    /// <summary>With the proxy of the system set, the browser loads its pages before anybody has looked at the relays.</summary>
    [Fact]
    public async Task An_exit_that_changes_right_after_the_first_check_is_noticed()
    {
        await using var bench = new ConnectionBench();
        bench.Engine.Script = session =>
        {
            session.Route = RouteTo("one", "SE");
            session.Report(100);
        };
        bench.Proxy.OnSet = _ =>
        {
            (bench.Engine.Session.Route, bench.AddressSeen) = (RouteTo("two", "NL"), OfHolland);
            return Task.FromResult<Reason?>(null);
        };
        await bench.ConnectAsync();

        await bench.UntilAsync(shot => shot.State is ConnectionState.Connected { Exit: not null });

        Assert.Equal([new ExitInfo(OfHolland, "NL")], Exits(bench).Distinct());
        Assert.Equal(2, Checks(bench));
    }

    /// <summary>A program makes Tor go back and forth. No address is better than a wrong one, and nobody asks websites without end.</summary>
    [Fact]
    public async Task An_exit_that_changes_during_both_checks_is_looked_at_again_soon()
    {
        await using var bench = await InSwedenAsync();
        var (before, isRestless, number) = (Checks(bench), true, 0);
        bench.OnCheck = _ =>
        {
            if (isRestless) bench.Engine.Session.Route = RouteTo($"exit {++number}", "FR");
            return Task.FromResult<Reason?>(null);
        };

        await bench.RunUntilAsync(_ => Checks(bench) == before + 2, step: 5, most: 70);
        var shot = await bench.UntilAsync(shot => shot.State is ConnectionState.Connected { Exit: null });
        Assert.Equal("FR", shot.Route.Exit?.Country);
        isRestless = false;

        await bench.RunUntilAsync(shot => shot.State is ConnectionState.Connected { Exit.Country: "FR" }, most: 15);
        Assert.Equal(before + 3, Checks(bench));
    }

    /// <summary>Seen with the real Tor: the address of a Swedish exit beside a box that named a German one.</summary>
    [Fact]
    public async Task After_a_new_route_the_address_is_only_shown_if_it_belongs_to_the_exit_that_is_named()
    {
        await using var bench = await InSwedenAsync();
        var (before, shown, ofFrance) = (Checks(bench), bench.Shown.Length, IPAddress.Parse("192.0.2.9"));
        bench.OnCheck = _ =>
        {
            // Tor has several new ways ready. The page of the check takes one, and a page of the browser right after it another.
            (bench.Engine.Session.Route, bench.AddressSeen) = (RouteTo("two", "NL"), Checks(bench) == before + 1 ? ofFrance : OfHolland);
            return Task.FromResult<Reason?>(null);
        };

        Assert.IsType<NewRouteResult.Taken>(await bench.Service.NewRouteAsync());

        await bench.UntilAsync(shot => shot.State is ConnectionState.Connected { Exit.Country: "NL" });
        Assert.DoesNotContain(bench.Shown[shown..], shot => shot.State is ConnectionState.Connected { Exit: { } exit } && exit.Address.Equals(ofFrance));
    }

    /// <summary>One for the address, and one that shows whether it belongs to the relays.</summary>
    [Fact]
    public async Task A_new_route_that_the_user_wants_needs_two_checks()
    {
        await using var bench = await InSwedenAsync();
        var before = Checks(bench);
        bench.OnCheck = _ =>
        {
            (bench.Engine.Session.Route, bench.AddressSeen) = (RouteTo("two", "NL"), OfHolland);
            return Task.FromResult<Reason?>(null);
        };

        Assert.IsType<NewRouteResult.Taken>(await bench.Service.NewRouteAsync());

        await bench.UntilAsync(shot => shot.State is ConnectionState.Connected { Exit.Country: "NL" });
        Assert.Equal(before + 2, Checks(bench));
    }

    /// <summary>The relays stay in sight meanwhile. Only the address is what nobody knows until the websites have answered.</summary>
    [Fact]
    public async Task Whoever_wants_to_know_the_address_again_gets_a_fresh_one()
    {
        await using var bench = await InSwedenAsync();
        var (before, shown, answers) = (Checks(bench), bench.Shown.Length, new TaskCompletionSource());
        bench.OnCheck = async cancel =>
        {
            await answers.Task.WaitAsync(cancel);
            return null;
        };
        bench.AddressSeen = OfHolland;

        await bench.Service.LookAgainAsync();
        await bench.UntilAsync(shot => shot.State is ConnectionState.Connected { Exit: null });
        await bench.Service.LookAgainAsync();
        answers.SetResult();

        await bench.UntilAsync(shot => shot.State is ConnectionState.Connected { Exit: { } exit } && exit.Address.Equals(OfHolland));
        Assert.Equal(before + 1, Checks(bench));
        Assert.All(bench.Shown[shown..], shot => Assert.Equal("SE", shot.Route.Exit?.Country));
    }

    [Fact]
    public async Task Without_a_connection_nobody_is_asked_for_the_address()
    {
        await using var bench = new ConnectionBench();

        await bench.Service.LookAgainAsync();

        Assert.Empty(bench.Calls.All);
        Assert.IsType<ConnectionState.Off>(bench.Service.Current.State);
    }

    private static async Task<ConnectionBench> InSwedenAsync()
    {
        var bench = new ConnectionBench();
        bench.Engine.Script = session =>
        {
            session.Route = RouteTo("one", "SE");
            session.Report(100);
        };
        await bench.ConnectAsync();
        await bench.UntilAsync(shot => shot.State is ConnectionState.Connected { Exit.Country: "SE" });
        return bench;
    }

    private static RouteInfo RouteTo(string exit, string country) =>
        new(RouteKnowledge.Known, new RelayHop("guard", "DE"), false, new RelayHop("middle", "FR"), new RelayHop(exit, country));

    private static int Checks(ConnectionBench bench) => bench.Calls.All.Count(call => call == "check traffic");

    private static IEnumerable<ExitInfo> Exits(ConnectionBench bench) =>
        bench.Shown.Select(shot => (shot.State as ConnectionState.Connected)?.Exit).OfType<ExitInfo>();
}
