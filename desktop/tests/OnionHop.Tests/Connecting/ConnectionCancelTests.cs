using OnionHop.Core.Connecting;
using OnionHop.Core.Planning;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Connecting;

/// <summary>
/// The connection with the most steps: bridges that are tested, the tunnel, and with or without the block. Wherever it is
/// cancelled, everything is undone and the next connect works.
/// </summary>
public sealed class ConnectionCancelTests
{
    public enum Moment
    {
        LookingAtFiles,
        AskingForRights,
        TestingBridges,
        StartingTheEngine,
        StartingTheTunnel,
        CheckingTraffic,
        CheckingTheTunnel,
        Connected,
        StartingAgain,
        LookingAgain,
        WaitingForTheNextTry,
        WithoutInternet,
        WhileTheTunnelIsAway,
    }

    private static readonly ConnectionRequest Everything = ConnectionBench.Bridges(BridgePolicy.Always, "RU") with { Coverage = new Coverage.WholeComputer([]) };

    public static TheoryData<Moment, bool> Moments
    {
        get
        {
            var moments = new TheoryData<Moment, bool>();
            foreach (var moment in Enum.GetValues<Moment>())
            {
                moments.Add(moment, true);
                moments.Add(moment, false);
            }

            return moments;
        }
    }

    [Theory]
    [MemberData(nameof(Moments))]
    public async Task A_cancel_at_every_step_leaves_nothing_and_the_next_connect_works(Moment moment, bool block) // (3.13)
    {
        await using var bench = new ConnectionBench();
        await HangAtAsync(bench, moment, Everything with { Block = block });

        await bench.DisconnectAsync();

        AssertNothingIsLeft(bench);
        Assert.Equal("Off", bench.States[^1]);
        Assert.DoesNotContain("Failed", bench.States);
        LetGo(bench);
        await bench.ConnectedAsync(Everything with { Block = block });
    }

    /// <summary>No step can tell the difference between its own time limit and a cancel, so the run has to (#65).</summary>
    [Theory]
    [InlineData(Moment.LookingAtFiles, ReasonCode.Internal)]
    [InlineData(Moment.AskingForRights, ReasonCode.Internal)]
    [InlineData(Moment.StartingTheEngine, ReasonCode.EngineStopped)]
    [InlineData(Moment.CheckingTraffic, ReasonCode.NoTraffic)]
    [InlineData(Moment.StartingTheTunnel, ReasonCode.TunnelStartFailed)]
    [InlineData(Moment.CheckingTheTunnel, ReasonCode.TunnelStartFailed)]
    public async Task A_time_limit_is_a_failure_and_never_a_cancel(Moment moment, ReasonCode reason) // (#65)
    {
        await using var bench = new ConnectionBench();
        static Task TimeIsUp() => throw new TaskCanceledException();
        if (moment == Moment.LookingAtFiles) bench.OnFiles = _ => TimeIsUp();
        if (moment == Moment.AskingForRights) bench.Helper.OnCall = (call, _) => call == "ask for rights" ? TimeIsUp() : Task.CompletedTask;
        if (moment == Moment.StartingTheEngine) bench.Engine.OnStart = _ => TimeIsUp();
        if (moment == Moment.CheckingTraffic) bench.OnCheck = _ => throw new TaskCanceledException();
        if (moment == Moment.StartingTheTunnel) bench.Helper.OnCall = (call, _) => call == "start tunnel" ? TimeIsUp() : Task.CompletedTask;
        if (moment == Moment.CheckingTheTunnel) bench.OnTunnelCheck = _ => throw new TaskCanceledException();

        Assert.Equal(reason, (await bench.FailedAsync(Everything)).Code);
        AssertNothingIsLeft(bench);
    }

    /// <summary>With the block the tunnel starts in another place, before Tor or while a connection stands.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_time_limit_of_the_tunnel_with_the_block_is_one_of_the_tunnel(bool isConnected) // (#65)
    {
        await using var bench = new ConnectionBench();
        if (isConnected) await bench.ConnectedAsync();
        bench.Helper.OnCall = (call, _) => call == "start tunnel with block" ? throw new TaskCanceledException() : Task.CompletedTask;

        Assert.Equal(ReasonCode.TunnelStartFailed, (await bench.FailedAsync(ConnectionBench.Blocked)).Code);
    }

    private static void AssertNothingIsLeft(ConnectionBench bench)
    {
        var calls = bench.Calls.All;
        Assert.False(bench.AreFilesInUse);
        Assert.Equal(calls.Count(call => call == "stop Tor"), calls.Count(call => call == "Tor is gone"));
        Assert.True(Array.LastIndexOf(calls, "Tor is gone") >= Array.LastIndexOf(calls, "check traffic"), string.Join(", ", calls));
        var tunnelStarted = Array.FindLastIndex(calls, call => call.StartsWith("start tunnel", StringComparison.Ordinal));
        Assert.True(tunnelStarted < 0 || Array.LastIndexOf(calls, "stop tunnel") > tunnelStarted, string.Join(", ", calls));

        var shot = bench.Service.Current;
        Assert.Equal(Snapshot.Off with { Version = shot.Version, State = shot.State, Attempts = shot.Attempts }, shot);
    }

    /// <summary>Connects and comes back when it hangs in this step.</summary>
    private static async Task HangAtAsync(ConnectionBench bench, Moment moment, ConnectionRequest request)
    {
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<Reason?> Hang(CancellationToken cancel)
        {
            reached.TrySetResult();
            return await ConnectionBench.HangAsync(cancel);
        }

        if (moment >= Moment.Connected) await bench.ConnectedAsync(request);
        switch (moment)
        {
            case Moment.LookingAtFiles:
                bench.OnFiles = Hang;
                break;
            case Moment.AskingForRights:
                bench.Helper.OnCall = (call, cancel) => call == "ask for rights" ? Hang(cancel) : Task.CompletedTask;
                break;
            case Moment.TestingBridges:
                bench.OnTest = async (_, cancel) =>
                {
                    await Hang(cancel);
                    return BridgeTestResult.None;
                };
                break;
            case Moment.StartingTheTunnel:
                bench.Helper.OnCall = (call, cancel) => call.StartsWith("start tunnel", StringComparison.Ordinal) ? Hang(cancel) : Task.CompletedTask;
                break;
            case Moment.StartingTheEngine or Moment.StartingAgain:
                bench.Engine.OnStart = Hang;
                break;
            case Moment.CheckingTraffic or Moment.LookingAgain:
                bench.OnCheck = Hang;
                break;
            case Moment.CheckingTheTunnel:
                bench.OnTunnelCheck = async cancel =>
                {
                    await Hang(cancel);
                    return TunnelCarrying.Yes;
                };
                break;
            case Moment.WaitingForTheNextTry:
                bench.Engine.OnStart = _ => throw new ReasonException(new Reason(ReasonCode.EngineStopped));
                break;
            case Moment.WithoutInternet:
                (bench.OnCheck, bench.OnInternet) = (_ => Task.FromResult<Reason?>(new Reason(ReasonCode.NoTraffic)), _ => Task.FromResult(false));
                break;
        }

        if (moment is Moment.StartingAgain or Moment.WaitingForTheNextTry) bench.Engine.Session.Exit(ReasonCode.EngineStopped);
        else if (moment is Moment.LookingAgain or Moment.WithoutInternet) bench.Network.MoveTo(null);
        else if (moment == Moment.WhileTheTunnelIsAway) bench.Helper.Say(new HelperEvent.CoreExited(1, CoreProblem.Unknown));
        else if (moment < Moment.Connected) await bench.ConnectAsync(request);

        await bench.RunUntilAsync(shot => moment switch
        {
            Moment.Connected => true,
            Moment.WaitingForTheNextTry => shot.State is ConnectionState.Reconnecting { NextTry: not null },
            Moment.WithoutInternet => shot.State is ConnectionState.NoInternet,
            Moment.WhileTheTunnelIsAway => shot.Tunnel == TunnelCarrying.No,
            _ => reached.Task.IsCompleted,
        });
    }

    private static void LetGo(ConnectionBench bench)
    {
        bench.OnFiles = _ => Task.CompletedTask;
        bench.OnTest = (_, _) => Task.FromResult(BridgeTestResult.None);
        bench.OnCheck = _ => Task.FromResult<Reason?>(null);
        bench.OnInternet = _ => Task.FromResult(true);
        bench.OnTunnelCheck = _ => Task.FromResult(TunnelCarrying.Yes);
        bench.Engine.OnStart = _ => Task.CompletedTask;
        bench.Helper.OnCall = (_, _) => Task.CompletedTask;
    }
}
