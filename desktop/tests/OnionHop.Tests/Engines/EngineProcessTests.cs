using OnionHop.Core.Engines;

namespace OnionHop.Tests.Engines;

public sealed class EngineProcessTests
{
    /// <summary>A bridge program mostly ends by itself when Tor is gone, but nothing says that it has to.</summary>
    [Fact]
    public async Task Its_children_are_killed_too()
    {
        await using var bench = new EngineBench();
        await File.WriteAllTextAsync(Path.Combine(bench.Folders.Tor, "torrc"), "DataDirectory data\nSocksPort auto\n", TestContext.Current.CancellationToken);
        // The shell is the program, and Tor is a child that nobody else would end.
        var start = OperatingSystem.IsWindows()
            ? new ProgramStart("cmd.exe", ["/c", @".\tor.exe", "-f", "torrc"], bench.Folders.Tor)
            : new ProgramStart("/bin/sh", ["-c", "./tor -f torrc; exit 0"], bench.Folders.Tor);
        var process = EngineProcess.Start(start, tieToUs: null, bench.Log.Enqueue, TimeProvider.System);
        await EngineBench.UntilAsync(() => bench.Log.Any(line => line.Contains("Opened Socks listener", StringComparison.Ordinal)));
        Assert.Equal(1, bench.Running());

        await process.DisposeAsync();
        await EngineBench.UntilAsync(() => bench.Running() == 0);
    }
}
