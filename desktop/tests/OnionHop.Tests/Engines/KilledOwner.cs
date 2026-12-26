using System.Diagnostics;
using OnionHop.Core.Connecting;
using OnionHop.Core.Engines;
using OnionHop.Core.Runtime;
using OnionHop.Platform;

namespace OnionHop.Tests.Engines;

/// <summary>
/// An OnionHop that is killed. It is this test program once more, and runs only this one test. Everything it needs is in the
/// variable. It has no folder of its own, because it cannot take one away any more.
/// </summary>
public sealed class KilledOwner
{
    private const string Variable = "ONIONHOP_TEST_OWNER";

    [Fact]
    public async Task Second_program_that_is_killed()
    {
        var words = Environment.GetEnvironmentVariable(Variable)?.Split('|');
        Assert.SkipUnless(words is not null, "Only runs inside the other test.");

        var cancel = TestContext.Current.CancellationToken;
        var parts = new EngineParts(new EngineFolders(words[1]), ChildPrograms.TieToUs, TimeProvider.System, _ => { });
        ITorEngine engine = words[0] == nameof(TorEngineKind.Classic) ? new ClassicTorEngine(parts, _ => true) : new ArtiHopEngine(parts, _ => true);
        await using var session = await engine.StartAsync(Starts.Direct(int.Parse(words[2], System.Globalization.CultureInfo.InvariantCulture)).With(Starts.Obfs4), cancel);
        await Task.Delay(TimeSpan.FromMinutes(1), cancel);
    }

    internal static Process Start(TorEngineKind kind, string root, int port)
    {
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, Systems.Current.ProgramFile("OnionHop.Tests")), ["-noLogo", "-method", $"{typeof(KilledOwner).FullName}.{nameof(Second_program_that_is_killed)}"])
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            Environment = { [Variable] = $"{kind}|{root}|{port}" },
        };
        return Process.Start(start)!;
    }
}
