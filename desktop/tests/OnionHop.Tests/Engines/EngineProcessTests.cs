using System.Diagnostics;
using System.Globalization;
using OnionHop.Core.Engines;
using OnionHop.Core.Runtime;
using OnionHop.Core.TorControl;
using OnionHop.Platform;
using OnionHop.Tests.FakeTorTests;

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

    /// <summary>They say why it has ended.</summary>
    [Fact]
    public async Task Its_last_words_are_heard_before_its_end()
    {
        var start = OperatingSystem.IsWindows()
            ? new ProgramStart("cmd.exe", ["/c", "for /L %i in (1,1,300) do @echo %i"], Path.GetTempPath())
            : new ProgramStart("/bin/sh", ["-c", "i=0; while [ $i -lt 300 ]; do i=$((i+1)); echo $i; done"], Path.GetTempPath());
        var last = "";
        await using var process = EngineProcess.Start(start, tieToUs: null, line =>
        {
            // A slow reader, as a log on a slow disk is.
            if (line == "290") Thread.Sleep(200);
            last = line;
        }, TimeProvider.System);
        Assert.Equal(0, await process.Exited.WaitAsync(FakeTorLab.Patience, TestContext.Current.CancellationToken));
        Assert.Equal("300", last);
    }

    /// <summary>A complaint from hours ago does not explain an end, and a long session would fill the memory.</summary>
    [Fact]
    public void Only_the_newest_lines_are_kept()
    {
        var output = new EngineOutput("Tor", "port ", new LineFilter(new EngineFolders("root"), null, []), _ => { });
        output.Take("[warn] Address already in use");
        for (var i = 0; i < 30; i++) output.Take($"[notice] {i}");
        Assert.Equal(["[notice] 0", "[notice] 29"], [output.LastLines[0], output.LastLines[^1]]);
    }

    /// <summary>Tor's bridge program has the same output, and can outlive a Tor that breaks down.</summary>
    [Fact]
    public async Task A_child_that_keeps_the_output_open_does_not_hide_the_end()
    {
        var start = OperatingSystem.IsWindows()
            ? new ProgramStart("cmd.exe", ["/c", "start /b ping -n 90 127.0.0.1"], Path.GetTempPath())
            : new ProgramStart("/bin/sh", ["-c", "sleep 90 & echo $!"], Path.GetTempPath());
        var said = new List<string>();
        await using var process = EngineProcess.Start(start, ChildPrograms.TieToUs, said.Add, TimeProvider.System);
        Assert.Equal(0, await process.Exited.WaitAsync(FakeTorLab.Patience, TestContext.Current.CancellationToken));
        // Windows ends the child together with the process.
        if (!OperatingSystem.IsWindows()) Process.GetProcessById(int.Parse(said[0], CultureInfo.InvariantCulture)).Kill();
    }

    /// <summary>On a Chinese Windows the lines were unreadable, because the console there speaks another language.</summary>
    [Fact]
    public async Task Its_output_is_read_as_UTF_8_on_every_system_91()
    {
        const string Said = "Bridge J\u00e4ne \u6d0b\u8471";
        await using var bench = new EngineBench();
        await File.WriteAllTextAsync(Path.Combine(bench.Folders.Tor, "said"), Said + "\n", TestContext.Current.CancellationToken);
        // Both hand on the bytes of the file as they are.
        var start = OperatingSystem.IsWindows()
            ? new ProgramStart("cmd.exe", ["/c", "type", "said"], bench.Folders.Tor)
            : new ProgramStart("cat", ["said"], bench.Folders.Tor);
        await using var process = EngineProcess.Start(start, tieToUs: null, bench.Log.Enqueue, TimeProvider.System);
        Assert.Equal(0, await process.Exited.WaitAsync(FakeTorLab.Patience, TestContext.Current.CancellationToken));
        Assert.Equal([Said], bench.Log);
    }
}
