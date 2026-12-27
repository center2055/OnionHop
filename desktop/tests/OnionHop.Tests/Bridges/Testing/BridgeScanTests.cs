using OnionHop.Core.Bridges.Testing;
using OnionHop.Core.Connecting;
using OnionHop.Tests.FakeTorTests;

namespace OnionHop.Tests.Bridges.Testing;

public sealed class BridgeScanTests : IAsyncDisposable
{
    private readonly TestInternet _internet = new();
    private int _looks;
    private bool _isOnline = true;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _internet.DisposeAsync();

    /// <summary>Without that a computer in a train would mark all bridges as dead.</summary>
    [Theory]
    [InlineData(true, null)]
    [InlineData(false, ReasonCode.NoNetwork)]
    public async Task If_nobody_answers_it_looks_whether_this_computer_is_online(bool isOnline, ReasonCode? problem)
    {
        _isOnline = isOnline;
        await using var scan = Scan();

        var report = await scan.RunAsync([Sample.Line(Sample.Obfs4(1)), Sample.Line(Sample.Obfs4(2))], TestLimits.EveryOne, null, null, Cancel).WaitAsync(FakeTorLab.Patience, Cancel);

        Assert.Equal(problem, report.Problem?.Code);
        Assert.Equal(isOnline ? 2 : 0, report.ToKeep(DateTimeOffset.UnixEpoch).Count);
        Assert.Equal(1, _looks);
    }

    [Fact]
    public async Task An_answer_proves_the_network_and_nobody_else_is_asked()
    {
        _internet.GoodForProgram.Add("192.0.2.1");
        await using var scan = Scan();

        var report = await scan.RunAsync([Sample.Line(Sample.Obfs4(1)), Sample.Line(Sample.Obfs4(2))], TestLimits.EveryOne, null, null, Cancel).WaitAsync(FakeTorLab.Patience, Cancel);

        Assert.Single(report.Answered);
        Assert.Equal(0, _looks);
    }

    /// <summary>The reason is known already, so it is not covered up by another one.</summary>
    [Fact]
    public async Task What_is_wrong_with_the_bridge_program_is_said_first_74()
    {
        _internet.WhyNoProgram = new Reason(ReasonCode.TransportDidNotStart);
        _isOnline = false;
        await using var scan = Scan();

        var report = await scan.RunAsync([Sample.Line(Sample.Obfs4(1)), Sample.Line(Sample.WebTunnel(1))], TestLimits.EveryOne, null, null, Cancel).WaitAsync(FakeTorLab.Patience, Cancel);

        Assert.Equal(1, report.Asked);
        Assert.Equal(ReasonCode.TransportDidNotStart, report.Problem?.Code);
    }

    [Fact]
    public async Task The_end_of_the_program_ends_a_scan_and_waits_for_it()
    {
        var (begun, hasEnded) = (new TaskCompletionSource(), false);
        var scan = new BridgeScan(_internet.Tester, async (_, over) =>
        {
            begun.SetResult();
            await Task.Delay(Timeout.Infinite, over).ContinueWith(_ => Thread.Sleep(50), TaskScheduler.Default);
            hasEnded = true;
            over.ThrowIfCancellationRequested();
            return true;
        });
        var running = scan.RunAsync([Sample.Line(Sample.Obfs4(1))], TestLimits.EveryOne, null, null, Cancel);
        await begun.Task.WaitAsync(FakeTorLab.Patience, Cancel);

        await scan.DisposeAsync().AsTask().WaitAsync(FakeTorLab.Patience, Cancel);

        Assert.True(hasEnded);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scan.RunAsync([], TestLimits.EveryOne, null, null, Cancel));
    }

    private BridgeScan Scan() => new(_internet.Tester, (_, _) =>
    {
        _looks++;
        return Task.FromResult(_isOnline);
    });
}
