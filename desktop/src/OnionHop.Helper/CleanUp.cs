using OnionHop.Tunnel;

namespace OnionHop.Helper;

/// <summary>Puts the system back as it was, after a tunnel and after a helper that ended in the middle of one.</summary>
internal sealed class CleanUp(HelperFolder folder, CoreFolder core, IComputer computer, TimeProvider time)
{
    /// <summary>The same at every connect, so that Windows knows the network again.</summary>
    public const string AdapterName = "OnionHop";

    /// <summary>Windows takes 0.3 seconds. After this time it hangs, and the rest is done without waiting for it.</summary>
    private static readonly TimeSpan TimeForAdapter = TimeSpan.FromSeconds(2);

    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(50);

    /// <summary>At the start of a helper: what an earlier one did not undo.</summary>
    public async Task<Leftovers> AfterEarlierHelperAsync(CancellationToken cancel)
    {
        // An adapter that nobody has written down: the journal is gone.
        var found = !folder.Journal.Changes.IsEmpty || computer.HasAdapter(AdapterName);
        if (found) await RepairAsync(cancel).ConfigureAwait(false);
        else await TryAsync("Adapters of an older version", () => computer.RemoveOldAdaptersAsync(cancel)).ConfigureAwait(false);

        // The block belongs to step 19, the rules and tasks of 3.x to step 23.
        return new Leftovers(Tunnel: found, Block: false, Dns: false, OldVersion: false);
    }

    /// <summary>Everything that OnionHop could ever have changed, whatever the journal says.</summary>
    /// <inheritdoc cref="AfterTunnelAsync"/>
    public async Task<IReadOnlyList<string>> RepairAsync(CancellationToken cancel) =>
    [
        .. await UndoAsync(Enum.GetValues<Change>(), cancel).ConfigureAwait(false),
        .. await TryAsync("Adapters of an older version", () => computer.RemoveOldAdaptersAsync(cancel)).ConfigureAwait(false),
    ];

    /// <summary>What stands in the journal.</summary>
    /// <returns>What is still there, in English and only for the log.</returns>
    public Task<IReadOnlyList<string>> AfterTunnelAsync(CancellationToken cancel) => UndoAsync(folder.Journal.Changes.Order().ToArray(), cancel);

    /// <summary>False: it is still there after a while.</summary>
    public async Task<bool> WaitForAdapterAsync(CancellationToken cancel)
    {
        var start = time.GetTimestamp();
        while (computer.HasAdapter(AdapterName))
        {
            if (time.GetElapsedTime(start) >= TimeForAdapter) return false;
            await Task.Delay(Pause, time, cancel).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>What cannot be undone stays in the journal, so that the next helper tries it again.</summary>
    private async Task<IReadOnlyList<string>> UndoAsync(IReadOnlyList<Change> changes, CancellationToken cancel)
    {
        var left = new List<string>();
        foreach (var change in changes)
        {
            left.AddRange(await TryAsync(change.ToString(), async () =>
            {
                await UndoAsync(change, cancel).ConfigureAwait(false);
                folder.Journal.Remove(change);
            }).ConfigureAwait(false));
        }

        return left;
    }

    /// <summary>One change that cannot be undone never stops the others.</summary>
    private static async Task<IReadOnlyList<string>> TryAsync(string what, Func<Task> undo)
    {
        try
        {
            await undo().ConfigureAwait(false);
            return [];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return [$"{what}: {error.Message}"];
        }
    }

    private async Task UndoAsync(Change change, CancellationToken cancel)
    {
        switch (change)
        {
            case Change.TunnelProgram:
                core.EndPrograms();
                if (!await WaitForAdapterAsync(cancel).ConfigureAwait(false)) throw new IOException("The adapter of the tunnel is still there.");
                break;
            case Change.FirewallRules:
                await computer.RemoveRulesAsync(cancel).ConfigureAwait(false);
                break;
            case Change.Files:
                folder.DeleteTunnelFolders();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(change));
        }
    }
}
