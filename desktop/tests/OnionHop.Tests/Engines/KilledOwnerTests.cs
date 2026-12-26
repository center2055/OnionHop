using System.Diagnostics;
using OnionHop.Core.Engines;
using OnionHop.Core.Runtime;
using OnionHop.Platform;
using OnionHop.Tests.FakeTorTests;

namespace OnionHop.Tests.Engines;

/// <summary>
/// OnionHop is killed and can do nothing any more (#87). The second OnionHop is this test program once more: it runs only
/// <see cref="Second_program_that_is_killed"/>, and everything it needs is in the variable.
/// </summary>
public sealed class KilledOwnerTests : IAsyncLifetime
{
    private const string Variable = "ONIONHOP_TEST_OWNER";

    private readonly EngineBench _bench = new();

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => _bench.DisposeAsync();

    [Theory]
    [InlineData("classic", 2)]
    [InlineData("artihop", 1)]
    public async Task Nothing_is_left_when_OnionHop_is_killed_87(string engine, int programs)
    {
        await File.WriteAllTextAsync(Path.Combine(_bench.Folders.Data, "faketor.json"), (FakeTor.Scripts.ReadyScripts.GoodBridgeStart with { StartsTransports = true }).ToJson(), Cancel);
        using var owner = Start(engine, _bench.Folders.Root, _bench.Port);
        await UntilAsync(() => _bench.Running() == programs, TimeSpan.FromSeconds(15));

        // Only this one and not its children, as the system does it.
        owner.Kill();
        await owner.WaitForExitAsync(Cancel);
        await UntilAsync(() => _bench.Running() == 0, FakeTorLab.Patience);
    }

    [Fact]
    public async Task Second_program_that_is_killed()
    {
        var words = Environment.GetEnvironmentVariable(Variable)?.Split('|');
        Assert.SkipUnless(words is not null, "Only runs inside the other test.");

        var parts = new EngineParts(new EngineFolders(words[1]), ChildPrograms.TieToUs, TimeProvider.System, _ => { });
        ITorEngine engine = words[0] == "classic" ? new ClassicTorEngine(parts, _ => true) : new ArtiHopEngine(parts, _ => true);
        await using var session = await engine.StartAsync(Starts.Direct(int.Parse(words[2], System.Globalization.CultureInfo.InvariantCulture)).With(Starts.Obfs4), Cancel);
        await Task.Delay(TimeSpan.FromMinutes(1), Cancel);
    }

    private static Process Start(string engine, string root, int port)
    {
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, Systems.Current.ProgramFile("OnionHop.Tests")), ["-noLogo", "-method", $"{typeof(KilledOwnerTests).FullName}.{nameof(Second_program_that_is_killed)}"])
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            Environment = { [Variable] = $"{engine}|{root}|{port}" },
        };
        return Process.Start(start)!;
    }

    private static async Task UntilAsync(Func<bool> condition, TimeSpan limit)
    {
        var started = Stopwatch.GetTimestamp();
        while (!condition())
        {
            Assert.True(Stopwatch.GetElapsedTime(started) < limit, "It never happened.");
            await Task.Delay(50, Cancel);
        }
    }
}
