namespace OnionHop.Helper;

/// <summary>
/// Puts the system back as it was, after a tunnel and after a helper that ended in the middle of one. Nothing here can be
/// canceled: each step has a limit of its own, and half an undoing helps nobody.
/// </summary>
internal sealed class CleanUp(HelperFolder folder, CoreFolder core, IComputer computer, TimeProvider time)
{
    /// <summary>The same at every connect, so that Windows knows the network again.</summary>
    public const string AdapterName = "OnionHop";

    /// <summary>All rules in the firewall have this name, so that one call removes them.</summary>
    public const string FirewallRule = "OnionHop tunnel";

    /// <summary>Windows takes 0.3 seconds. After this time it hangs, and the rest is done without waiting for it.</summary>
    private static readonly TimeSpan TimeForAdapter = TimeSpan.FromSeconds(2);

    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(50);

    /// <summary>In this order. The rest belongs to the block, and only the user lifts that.</summary>
    private static IReadOnlyList<Change> OfTunnel { get; } = [Change.TunnelProgram, Change.FirewallRules, Change.Files];

    private IReadOnlyList<Change> Changes => [.. OfTunnel.Intersect(folder.Journal.Changes)];

    /// <summary>What an earlier helper did not undo.</summary>
    /// <returns>Whether there was something of a tunnel, and what is still there.</returns>
    public async Task<(bool Found, IReadOnlyList<string> Left)> AfterEarlierHelperAsync()
    {
        // An adapter that nobody has written down: the journal is gone.
        var found = Changes.Count > 0 || computer.HasAdapter(AdapterName);
        var left = found
            ? await RepairAsync(ofOldVersion: false).ConfigureAwait(false)
            : await RemoveOldAdaptersAsync().ConfigureAwait(false);
        return (found, left);
    }

    /// <summary>Everything that OnionHop could ever have changed for a tunnel, whatever the journal says.</summary>
    /// <inheritdoc cref="AfterTunnelAsync"/>
    public async Task<IReadOnlyList<string>> RepairAsync(bool ofOldVersion) =>
    [
        .. await UndoAsync(OfTunnel).ConfigureAwait(false),
        .. await RemoveOldAdaptersAsync().ConfigureAwait(false),
        .. ofOldVersion ? await TryAsync("Rules of OnionHop 3", () => computer.RemoveOldRulesAsync(CancellationToken.None)).ConfigureAwait(false) : [],
    ];

    /// <summary>What stands in the journal.</summary>
    /// <returns>What is still there, in English and only for the log.</returns>
    public Task<IReadOnlyList<string>> AfterTunnelAsync() => UndoAsync(Changes);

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

    private Task<IReadOnlyList<string>> RemoveOldAdaptersAsync() =>
        TryAsync("Adapters of an older version", () => computer.RemoveOldAdaptersAsync(CancellationToken.None));

    /// <summary>What cannot be undone stays in the journal, so that the next helper tries it again.</summary>
    private async Task<IReadOnlyList<string>> UndoAsync(IReadOnlyList<Change> changes)
    {
        var left = new List<string>();
        foreach (var change in changes)
        {
            left.AddRange(await TryAsync(change.ToString(), async () =>
            {
                await UndoAsync(change).ConfigureAwait(false);
                folder.Journal.Remove(change);
            }).ConfigureAwait(false));
        }

        return left;
    }

    /// <summary>One change that cannot be undone never stops the others, whatever kind of error it is.</summary>
    private static async Task<IReadOnlyList<string>> TryAsync(string what, Func<Task> undo)
    {
        try
        {
            await undo().ConfigureAwait(false);
            return [];
        }
        catch (Exception error)
        {
            return [$"{what}: {error.Message}"];
        }
    }

    private async Task UndoAsync(Change change)
    {
        switch (change)
        {
            case Change.TunnelProgram:
                core.EndPrograms();
                if (!await WaitForAdapterAsync(CancellationToken.None).ConfigureAwait(false)) throw new IOException("The adapter of the tunnel is still there.");
                break;
            case Change.FirewallRules:
                await computer.RemoveRulesAsync(CancellationToken.None).ConfigureAwait(false);
                break;
            case Change.Files:
                folder.DeleteTunnelFolders();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(change));
        }
    }
}
