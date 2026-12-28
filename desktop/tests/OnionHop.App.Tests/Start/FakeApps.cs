using System.Collections.Immutable;
using OnionHop.Core.Computer;

namespace OnionHop.App.Tests.Start;

/// <summary>A computer with the programs that the test puts on it.</summary>
internal sealed class FakeApps : IInstalledApps
{
    public ImmutableArray<AppEntry> There { get; set; } = [];

    /// <summary>Lets a test look at the moment in which the computer is still being searched.</summary>
    public Task Looking { get; set; } = Task.CompletedTask;

    /// <summary>What a file is. Null: it only starts another program.</summary>
    public Func<string, AppEntry?> OnRead { get; set; } = _ => null;

    public async Task<ImmutableArray<AppEntry>> ListAsync(CancellationToken cancel)
    {
        await Looking.WaitAsync(cancel);
        return There;
    }

    public Task<AppEntry?> ReadAsync(string file) => Task.FromResult(OnRead(file));
}
