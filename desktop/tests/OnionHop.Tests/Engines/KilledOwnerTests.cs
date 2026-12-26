using OnionHop.Core.Connecting;

namespace OnionHop.Tests.Engines;

/// <summary>OnionHop is killed and can do nothing any more (#87).</summary>
public sealed class KilledOwnerTests : IAsyncLifetime
{
    private readonly EngineBench _bench = new();

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => _bench.DisposeAsync();

    [Theory]
    [InlineData(TorEngineKind.Classic, 2)]
    [InlineData(TorEngineKind.ArtiHop, 1)]
    public async Task Nothing_is_left_when_OnionHop_is_killed_87(TorEngineKind kind, int programs)
    {
        await File.WriteAllTextAsync(Path.Combine(_bench.Folders.Data, "faketor.json"), (FakeTor.Scripts.ReadyScripts.GoodBridgeStart with { StartsTransports = true }).ToJson(), Cancel);
        using var owner = KilledOwner.Start(kind, _bench.Folders.Root, _bench.Port);
        await EngineBench.UntilAsync(() => _bench.Running() == programs);

        // Only this one and not its children, as the system does it.
        owner.Kill();
        await owner.WaitForExitAsync(Cancel);
        await EngineBench.UntilAsync(() => _bench.Running() == 0);
    }
}
