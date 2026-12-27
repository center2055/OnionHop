using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Planning;
using OnionHop.Tests.Fakes;
using OnionHop.Tests.Planning;

namespace OnionHop.Tests.Connecting;

/// <summary>
/// A bridge that answers and then stands still. Where only web traffic got out, obfs4 took up to two minutes that way in
/// about half of the starts, while WebTunnel waited and connected at once when it had its turn.
/// </summary>
public sealed class StandstillTests
{
    private const Transport Obfs4 = Transport.Obfs4, WebTunnel = Transport.WebTunnel, Snowflake = Transport.Snowflake, Direct = Transport.Direct;

    [Fact]
    public async Task The_next_kind_that_has_answered_gets_its_turn_after_half_a_minute()
    {
        await using var bench = Bench(Obfs4, WebTunnel);
        bench.Engine.Script = session => session.Report(KindOf(bench) switch { Direct => 5, Obfs4 => 72, _ => 100 });
        await bench.ConnectAsync(ConnectionBench.Bridges(BridgePolicy.Automatic));

        var shot = await bench.RunUntilAsync(shot => shot.State is ConnectionState.Connected);

        Assert.Equal([Direct, Obfs4, WebTunnel], Kinds(shot));
        Assert.InRange(shot.Attempts[1].Elapsed, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(45));
        Assert.Equal((AttemptResult.Failed, ReasonCode.DownloadStalled), (shot.Attempts[1].Result, shot.Attempts[1].Reason?.Code));
    }

    /// <summary>On a slow network nothing is lost. There everybody stands still for that long and goes on then.</summary>
    [Fact]
    public async Task Whoever_had_to_let_others_first_gets_a_second_try_with_all_the_time()
    {
        await using var bench = Bench(Obfs4, WebTunnel);
        bench.Engine.Script = session =>
        {
            session.Report(KindOf(bench) == Direct ? 5 : 72);
            if (bench.Engine.Starts.Count == 4) _ = GoOnAfterAsync(session, TimeSpan.FromSeconds(50));
        };
        await bench.ConnectAsync(ConnectionBench.Bridges(BridgePolicy.Automatic));

        var shot = await bench.RunUntilAsync(shot => shot.State is ConnectionState.Connected);

        Assert.Equal([Direct, Obfs4, WebTunnel, Obfs4], Kinds(shot));
        Assert.Equal(bench.Engine.Starts[1].Bridges, bench.Engine.Starts[3].Bridges);

        // Nobody else has answered, so the last of them keeps its minute.
        Assert.InRange(shot.Attempts[2].Elapsed, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(75));

        async Task GoOnAfterAsync(FakeTorSession session, TimeSpan pause)
        {
            await Task.Delay(pause, bench.Time, TestContext.Current.CancellationToken);
            session.Report(100);
        }
    }

    /// <summary>The direct way hardly ever works there and shows the provider plain Tor, so it stays the last one.</summary>
    [Fact]
    public async Task The_second_tries_come_in_the_same_order_and_before_everything_with_less_hope()
    {
        await using var bench = Bench(Snowflake, WebTunnel, Obfs4);
        bench.Engine.Script = session => session.Report(72);
        await bench.ConnectAsync(ConnectionBench.Bridges(BridgePolicy.Automatic, "RU"));

        var shot = await bench.RunUntilAsync(shot => shot.State is ConnectionState.Failed, step: 5);

        Assert.Equal([Snowflake, WebTunnel, Obfs4, Snowflake, WebTunnel, Direct, Direct], Kinds(shot));
        Assert.All(shot.Attempts.Take(2), attempt => Assert.InRange(attempt.Elapsed, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(59)));
        Assert.All(shot.Attempts.Skip(2).Take(3), attempt => Assert.True(attempt.Elapsed >= TimeSpan.FromSeconds(60)));

        // The page says "2 of 5" as soon as somebody was put off, and not only when the second try comes.
        Assert.Equal([4, 5, 6, 6, 6, 6, 7], shot.Attempts.Select(attempt => bench.Shown.Select(shown => shown.State).OfType<ConnectionState.Connecting>().Last(now => now.Now.Number == attempt.Number).Planned));
    }

    /// <summary>The program of the second kind breaks. That is no reason to let the third one wait for a second try of the first.</summary>
    [Fact]
    public async Task Somebody_who_fails_by_himself_does_not_bring_the_second_tries_forward()
    {
        await using var bench = Bench(Snowflake, WebTunnel, Obfs4);
        bench.Engine.Script = session =>
        {
            if (KindOf(bench) == WebTunnel) session.Exit(ReasonCode.TransportDidNotStart);
            else session.Report(KindOf(bench) == Obfs4 ? 100 : 72);
        };
        await bench.ConnectAsync(ConnectionBench.Bridges(BridgePolicy.Automatic, "RU"));

        var shot = await bench.RunUntilAsync(shot => shot.State is ConnectionState.Connected);

        Assert.Equal([Snowflake, WebTunnel, Obfs4], Kinds(shot));
    }

    /// <summary>A direct start that hangs is tried again at once, but not where it has just been told to wait.</summary>
    [Fact]
    public async Task Whoever_lets_others_first_is_not_tried_again_before_them()
    {
        await using var bench = Bench(Snowflake);
        bench.Memory.Save(bench.Memory.Load().WithSuccess("RU/home", Direct, bench.Time.GetUtcNow()));
        bench.Engine.Script = session => session.Report(KindOf(bench) == Direct ? 50 : 100);
        await bench.ConnectAsync(ConnectionBench.Bridges(BridgePolicy.Automatic, "RU"));

        var shot = await bench.RunUntilAsync(shot => shot.State is ConnectionState.Connected);

        Assert.Equal([Direct, Snowflake], Kinds(shot));
    }

    [Fact]
    public async Task Those_that_were_silent_come_after_the_second_try()
    {
        await using var bench = Bench(Obfs4, Snowflake);
        bench.Engine.Script = session => session.Report(KindOf(bench) == Direct ? 5 : 72);
        await bench.ConnectAsync(ConnectionBench.Bridges(BridgePolicy.Automatic));

        var shot = await bench.RunUntilAsync(shot => shot.State is ConnectionState.Failed, step: 5);

        Assert.Equal([Direct, Obfs4, Snowflake, Obfs4, WebTunnel], Kinds(shot));
    }

    /// <summary>Without another one to turn to it would only be less time, and a limit of the user is exact.</summary>
    [Theory]
    [InlineData(null, 60, Obfs4)]
    [InlineData(90, 90, Obfs4, WebTunnel)]
    public async Task It_keeps_its_time_if_nobody_else_has_answered_or_the_user_has_set_a_limit(int? secondsOfUser, int seconds, params Transport[] answer)
    {
        await using var bench = Bench(answer);
        bench.Engine.Script = session => session.Report(72);
        var request = ConnectionBench.Bridges(BridgePolicy.FirstKind, "DE", Obfs4);
        await bench.ConnectAsync(request with { Expert = request.Expert with { TimePerTry = secondsOfUser is { } limit ? TimeSpan.FromSeconds(limit) : null } });

        var shot = await bench.RunUntilAsync(shot => shot.Attempts is [{ Result: AttemptResult.Failed }, ..]);

        Assert.Equal(Obfs4, shot.Attempts[0].Way.Transport);
        Assert.InRange(shot.Attempts[0].Elapsed, TimeSpan.FromSeconds(seconds), TimeSpan.FromSeconds(seconds + 15));
    }

    /// <summary>A network of which the test says that bridges of these kinds answer and all others are silent.</summary>
    private static ConnectionBench Bench(params Transport[] answer) => new()
    {
        OnTest = (_, _) => Task.FromResult(new BridgeTestResult(
            [.. answer.SelectMany(kind => PlanningSamples.Known.Where(line => line.Transport == kind).Take(2))],
            new[] { Obfs4, WebTunnel, Snowflake }.Except(answer).ToHashSet(),
            new HashSet<string>()) { Asked = 24 }),
    };

    private static Transport KindOf(ConnectionBench bench) => bench.Engine.Starts[^1].Bridges is [var first, ..] ? first.Transport : Direct;

    private static IEnumerable<Transport> Kinds(Snapshot shot) => shot.Attempts.Select(attempt => attempt.Way.Transport);
}
