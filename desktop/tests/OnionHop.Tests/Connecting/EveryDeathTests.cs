using OnionHop.Core.Connecting;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Connecting;

/// <summary>
/// Tor, the tunnel program and the helper can each die at any moment, and one after the other. Whatever the order is, the
/// page never says that all is well while it is not, nobody waits for ever, and a disconnect undoes everything.
/// </summary>
public sealed class EveryDeathTests
{
    private const char Tor = 'T', Program = 'P', ProgramIsBack = 'B', Helper = 'H', Network = 'N', Standby = 'S', Plan = 'W';

    private static readonly Reason HasEnded = new(ReasonCode.TunnelStopped, "The helper has ended.");

    /// <summary>All orders of these four, in which the program comes back only after it was gone and not without the helper.</summary>
    public static TheoryData<string, bool> Orders
    {
        get
        {
            var all = new TheoryData<string, bool>();
            string[] orders =
            [
                .. OrdersOf("", [Tor, Program, ProgramIsBack, Helper]),

                // A computer that wakes up in another network, whatever dies meanwhile, and a wish that needs a new plan.
                .. OrdersOf("", [Tor, Program, ProgramIsBack, Network, Standby]).Where(order => order.Contains(Network) && order.Contains(Standby)),
                .. OrdersOf("", [Tor, Program, ProgramIsBack, Plan]).Where(order => order.Contains(Plan)),
                .. OrdersOf("", [Standby, Plan, Helper]).Where(order => order.EndsWith(Helper)),
            ];
            foreach (var order in orders.Distinct())
            {
                all.Add(order, false);
                all.Add(order, true);
            }

            return all;
        }
    }

    public static TheoryData<Point, char, bool> Points
    {
        get
        {
            var all = new TheoryData<Point, char, bool>();
            foreach (var point in Enum.GetValues<Point>())
            {
                foreach (var who in (char[])[Tor, Program, Helper])
                {
                    all.Add(point, who, false);
                    all.Add(point, who, true);
                }
            }

            return all;
        }
    }

    [Theory]
    [MemberData(nameof(Orders))]
    public async Task While_connected_in_whatever_order(string order, bool block)
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(block ? ConnectionBench.Blocked : ConnectionBench.Whole);
        var before = bench.Calls.All.Length;

        foreach (var who in order) await KillAsync(bench, who, block);

        await EndsWellAsync(bench, order, block, before);
    }

    /// <summary>The same at every point of a connect where something else is just being waited for.</summary>
    [Theory]
    [MemberData(nameof(Points))]
    public async Task During_a_connect_at_every_point(Point point, char who, bool block)
    {
        await using var bench = new ConnectionBench();
        var isDone = false;
        async Task Here()
        {
            if (isDone) return;
            isDone = true;
            if (who != Tor || bench.Engine.Session is not null) await KillAsync(bench, who);
            if (who == Program) await KillAsync(bench, ProgramIsBack);
        }

        switch (point)
        {
            case Point.StartOfTunnel:
                bench.Helper.OnCall = (call, _) => call.StartsWith("start tunnel", StringComparison.Ordinal) ? Here() : Task.CompletedTask;
                break;
            case Point.StartOfTor:
                bench.Engine.OnStart = _ => Here();
                break;
            case Point.FirstPage:
                bench.OnCheck = async _ =>
                {
                    await Here();
                    return null;
                };
                break;
            case Point.CheckOfTunnel:
                bench.OnTunnelCheck = async _ =>
                {
                    await Here();
                    return TunnelCarrying.Yes;
                };
                break;
        }

        await bench.ConnectAsync(block ? ConnectionBench.Blocked : ConnectionBench.Whole);
        await bench.RunUntilAsync(_ => isDone, step: 0);
        await EndsWellAsync(bench, $"{who}", block, before: 0);
    }

    public enum Point
    {
        StartOfTunnel,
        StartOfTor,
        FirstPage,
        CheckOfTunnel,
    }

    private static async Task KillAsync(ConnectionBench bench, char who, bool block = false)
    {
        switch (who)
        {
            case Tor:
                bench.Engine.Session.Exit(ReasonCode.EngineStopped);
                break;
            case Program:
                bench.Helper.Say(new HelperEvent.CoreExited(1, CoreProblem.Unknown));
                bench.Helper.Say(Now(bench, TunnelState.Starting));
                break;
            case ProgramIsBack:
                bench.Helper.Say(Now(bench, TunnelState.Running));
                break;
            case Helper:
                bench.Helper.Lose(HasEnded);
                break;
            case Network:
                bench.Network.SearchDomains = ["office.example"];
                bench.Network.MoveTo(new("office"));
                break;
            case Standby:
                bench.Time.Advance(TimeSpan.FromHours(8));
                break;
            case Plan:
                var whole = ConnectionBench.Whole with { Block = block, Sites = [new(SiteKind.Domain, "example.com", TrafficPath.Blocked)] };

                // It is taken when the program is back, and nobody waits for that here.
                _ = bench.Service.ApplyAsync(whole);
                break;
        }

        // Sometimes the next one dies before anybody has noticed, sometimes not.
        await Task.Delay(who % 2, TestContext.Current.CancellationToken);
    }

    private static async Task EndsWellAsync(ConnectionBench bench, string order, bool block, int before)
    {
        // Without the program nothing may be called fine, for as long as it is away. A new plan starts it again, unless the
        // connection already waits for the program. The real helper brings it back by itself then.
        var isAway = order.Contains(Program) && !order.Contains(ProgramIsBack) && !order.Contains(Helper) && before > 0;
        if (isAway) await bench.RunForAsync(30);
        if (isAway && !bench.Helper.IsRunning)
        {
            Assert.NotEqual(TunnelCarrying.Yes, bench.Service.Current.Tunnel);
            await KillAsync(bench, ProgramIsBack);
        }

        // It still says that all is well until the news of the last death is there. So the state is read after that news, not before,
        // and only once: a moment later the same connection can be shown as lost, because what is shown comes behind.
        var shot = bench.Service.Current;
        await bench.RunUntilAsync(now => (shot = now).State is ConnectionState.Failed || (HasNoticedAll() && IsFine(shot = bench.Service.Current)));
        if (order.Contains(Helper))
        {
            await bench.RunUntilAsync(now => now.State is ConnectionState.Failed, step: 0);
            Assert.Equal(ReasonCode.TunnelStopped, (await bench.FailureAsync()).Code);
            Assert.Equal((true, true), (bench.Service.Current.RepairNeeded, bench.Service.Current.CleanUpNeeded));

            // A question for rights that lead to nothing any more would only confuse.
            Assert.Single(bench.Calls.All, "ask for rights");
        }
        else if (shot.State is ConnectionState.Connected)
        {
            // Not only for a moment, and Tor is not left paused. What the page shows is a little older than what has happened,
            // so there are two more looks.
            await bench.RunForAsync(5);
            for (var looks = 1; looks < 3 && !IsFine(bench.Service.Current); looks++)
            {
                await bench.RunUntilAsync(IsFine);
                await bench.RunForAsync(5);
            }

            Assert.True(IsFine(bench.Service.Current) && bench.Service.Current.TrafficBlocked == block, $"{bench.Service.Current}");
            Assert.NotEqual("pause Tor", bench.Calls.All.Last(call => call is "pause Tor" or "let Tor go on" or "start Tor"));
        }
        else
        {
            Assert.True(before == 0, $"It has stood and must come back: {shot.State}");
        }

        // Whatever has ended: nothing gets out until the user says so.
        if (block && bench.Helper.Plans.Count > 0) Assert.False(bench.Helper.WasOpen);
        await bench.DisconnectAsync();
        await bench.Service.RepairAsync();

        var end = bench.Service.Current;
        Assert.Equal(Snapshot.Off with { Version = end.Version }, end);
        Assert.NotEqual("start Tor", bench.Calls.All.LastOrDefault(call => call is "start Tor" or "Tor is gone"));
        Assert.True(bench.Proxy.Searches);
        Assert.False(bench.AreFilesInUse);
        Assert.Equal(1, bench.Helper.Listeners);

        bool HasNoticedAll() => before == 0
            || ((!order.Contains(Tor) || bench.Engine.Starts.Count > 1)
                && (!order.Contains(Program) || bench.Shown.Any(shown => shown.Tunnel == TunnelCarrying.No))
                && (!order.Contains(Plan) || bench.Helper.Plans.Count > 1));
    }

    private static bool IsFine(Snapshot shot) => shot is { State: ConnectionState.Connected, Tunnel: TunnelCarrying.Yes };

    private static HelperEvent.StateChanged Now(ConnectionBench bench, TunnelState tunnel) =>
        new(new HelperState(tunnel, bench.Helper.IsBlocking ? BlockState.On : BlockState.Off, false, TorOnlyState.Off));

    private static IEnumerable<string> OrdersOf(string before, char[] left)
    {
        if (before.Length > 0) yield return before;
        foreach (var next in left)
        {
            if (next == ProgramIsBack && (!before.Contains(Program) || before.Contains(Helper))) continue;
            foreach (var order in OrdersOf(before + next, [.. left.Where(other => other != next)])) yield return order;
        }
    }
}
