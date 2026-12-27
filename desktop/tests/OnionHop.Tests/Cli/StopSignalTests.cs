using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using OnionHop.Cli;

namespace OnionHop.Tests.Cli;

/// <summary>systemd, Docker and a lost SSH session end a program by a signal. 3.12 left the proxy of the system behind (#89).</summary>
public sealed class StopSignalTests
{
    [Theory]
    [InlineData(PosixSignal.SIGINT, "Ctrl+C")]
    [InlineData(PosixSignal.SIGQUIT, "SIGQUIT")]
    [InlineData(PosixSignal.SIGTERM, "SIGTERM")]
    [InlineData(PosixSignal.SIGHUP, "SIGHUP")]
    public void The_first_signal_asks_to_end_and_the_second_one_ends_89(PosixSignal signal, string name)
    {
        // The key next to Ctrl+C. 3.13 ended properly there too.
        if (OperatingSystem.IsWindows() && signal == PosixSignal.SIGQUIT) name = "Ctrl+Break";
        var said = new ConcurrentQueue<string>();
        var ended = new ConcurrentQueue<int>();
        using var signals = new StopSignals(said.Enqueue, ended.Enqueue);
        var context = new PosixSignalContext(signal);

        // The first one does not come back on Windows, except for the two keys.
        using var told = new SemaphoreSlim(0);
        new Thread(() =>
        {
            signals.OnSignal(context);
            told.Release();
        }) { IsBackground = true }.Start();
        Assert.True(signals.Token.WaitHandle.WaitOne(TimeSpan.FromSeconds(20)));
        while (said.IsEmpty) Thread.Yield();
        Assert.True(context.Cancel);
        Assert.Equal([$"{name} received. Stopping..."], said);
        Assert.Empty(ended);
        if (!OperatingSystem.IsWindows() || signal is PosixSignal.SIGINT or PosixSignal.SIGQUIT) Assert.True(told.Wait(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken));
        else Assert.False(told.Wait(TimeSpan.FromMilliseconds(50), TestContext.Current.CancellationToken));

        signals.OnSignal(new PosixSignalContext(signal));
        Assert.Equal([OnionHop.Core.Contracts.ExitCodes.Stopped], ended);
        Assert.Contains("`onionhop disconnect`", said.Last(), StringComparison.Ordinal);
    }
}
