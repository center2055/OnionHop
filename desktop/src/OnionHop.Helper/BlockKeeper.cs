using OnionHop.Tunnel;

namespace OnionHop.Helper;

/// <summary>
/// The block that the app has asked for. It counts only after it was read back, and it is looked at again and again: a part
/// that somebody has taken away is told and put back. Only <see cref="ReleaseAsync"/> lifts it, and no end of anything does.
/// </summary>
internal sealed class BlockKeeper(IBlock block, IPrograms programs, CoreFolder core, HelperFolder folder, Action<HelperEvent> say, Action changed)
{
    /// <summary>For so long a damaged block can stay unnoticed, and a chosen program that has just been started without a block of its own.</summary>
    public static readonly TimeSpan TimeBetweenLooks = TimeSpan.FromSeconds(5);

    private ProgramFinder? _chosen;

    /// <summary>What has to stand. Null: nothing, or it is not known what.</summary>
    private BlockRequest? _wanted;

    /// <summary>What the log knows already.</summary>
    private readonly HashSet<string> _troubles = [];

    /// <summary>Whether this helper has already closed it for them, or seen that there are none.</summary>
    private bool _isHomeOfMachinesSettled;

    public BlockState State { get; private set; }

    /// <summary>Then all programs but the chosen ones go on.</summary>
    public bool OnlyApps { get; private set; }

    /// <summary>
    /// What an earlier helper has left stays, and from here on it is looked after. What another helper holds is only looked at.
    /// Says nothing, because the app does not listen yet: <see cref="SettleAsync"/> does the rest.
    /// </summary>
    public void TakeOver()
    {
        try
        {
            var report = block.Read();
            if (folder.IsMine) _wanted = report.Request;
            (State, OnlyApps) = (report.State, IsOnlyApps(report));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // It can be there all the same, and only the user lifts one.
            State = BlockState.Damaged;
        }
    }

    /// <summary>
    /// Mends what was taken over. Without a block its sign and its rule for machines can still be there, because not
    /// everything that takes the filters away knows of them.
    /// </summary>
    public async Task SettleAsync()
    {
        if (State != BlockState.Off)
        {
            Look();
            return;
        }

        try
        {
            await ReleaseAsync().ConfigureAwait(false);
        }
        catch (HelperException error)
        {
            say(new HelperEvent.NotUndone(error.Message));
        }
    }

    /// <summary>For a new tunnel, before anything of it starts.</summary>
    /// <param name="tunnel">Its plan says what the block has to let out.</param>
    /// <param name="finder">Null: nothing gets out but the tunnel.</param>
    /// <param name="cancel">A block that stands by then stays.</param>
    /// <exception cref="HelperException">It does not stand as it should.</exception>
    public async Task RaiseAsync(PreparedTunnel tunnel, ProgramFinder? finder, CancellationToken cancel)
    {
        _chosen = null;
        if (programs.FilterNames(core.Program) is not [var program, ..]) throw new HelperException(HelperProblem.BlockNotConfirmed, "The tunnel program is not where it should be.");
        var allowsHome = tunnel.Plan.AllowLocalNetwork;
        Confirm(new BlockRequest(program, _wanted?.Adapter ?? 0, allowsHome, finder?.FindAll()));

        // Only for the block that it was made for. One from before that has stayed does not get the programs of this one.
        _chosen = finder;
        if (allowsHome || finder is not null) await OpenHomeOfMachinesAsync().ConfigureAwait(false);
        else if (!_isHomeOfMachinesSettled) await CloseHomeOfMachinesAsync(cancel).ConfigureAwait(false);
    }

    /// <summary>
    /// Before a tunnel program starts. Its adapter is there before it reads its rules, and mostly has the number of the last
    /// one. What a chosen program sends by then waits in it, and once that program has hung up nobody can tell whose it was:
    /// it would go past Tor.
    /// </summary>
    /// <inheritdoc cref="RaiseAsync" path="/exception"/>
    public void ShutTunnel()
    {
        if (_wanted is { Adapter: not 0 }) Confirm(WithNewPrograms(_wanted) with { Adapter = 0 });
    }

    /// <summary>The tunnel has its adapter now. Does nothing without a block.</summary>
    /// <inheritdoc cref="RaiseAsync" path="/exception"/>
    public void LetTunnelOut(string adapter)
    {
        if (_wanted is null) return;
        var number = block.FindAdapter(adapter);
        if (number == 0) throw new HelperException(HelperProblem.BlockNotConfirmed, "The adapter of the tunnel cannot be found.");
        Confirm(WithNewPrograms(_wanted) with { Adapter = number });
    }

    /// <summary>
    /// Tells and mends what is wrong with it, and adds chosen programs that have been started since. A block that is not ours
    /// to mend, or that could not be lifted, is only read again.
    /// </summary>
    public void Look()
    {
        if (State == BlockState.Off && _wanted is null) return;
        try
        {
            var report = block.Read();
            if (_wanted is not { } before)
            {
                Enter(report);
                return;
            }

            // Said before it is mended, because something may have got out until now.
            if (!Stands(report, before))
            {
                SayTrouble(report.State == BlockState.Off ? "The block is gone." : $"The block is damaged: {string.Join(' ', report.Problems)}");
                EnterDamaged();
            }

            var wanted = WithNewPrograms(before);
            if (!Stands(report, wanted))
            {
                block.Set(wanted);
                _wanted = wanted;
                report = block.Read();
            }

            Enter(report);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The next look tries it again. Until then nobody knows whether it is whole.
            SayTrouble($"The block could not be mended: {error.Message}");
            EnterDamaged();
        }
    }

    /// <summary>Everything gets out again.</summary>
    /// <exception cref="HelperException">A part of it is still there.</exception>
    public async Task ReleaseAsync()
    {
        (_wanted, _chosen) = (null, null);
        await OpenHomeOfMachinesAsync().ConfigureAwait(false);
        try
        {
            block.Remove();
            var report = block.Read();
            Enter(report);
            if (report.State != BlockState.Off) throw new HelperException(HelperProblem.BlockNotReleased, $"The block is still there: {string.Join(' ', report.Problems)}");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new HelperException(HelperProblem.BlockNotReleased, error.Message);
        }
    }

    /// <summary>A block that stands as it should is not touched.</summary>
    private void Confirm(BlockRequest request)
    {
        string why;
        try
        {
            if (!Stands(block.Read(), request)) block.Set(request);

            // Also if it does not stand as it should: what is there of it is looked after from here on.
            _wanted = request;
            var report = block.Read();
            if (Stands(report, request))
            {
                Enter(report);
                return;
            }

            why = string.Join(' ', report.Problems);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            why = error.Message;
        }

        KeepWhatStands();
        throw new HelperException(HelperProblem.BlockNotConfirmed, $"The block does not stand: {why}");
    }

    /// <summary>
    /// Most of a block can stand although it failed. The computer is offline then, so the app has to hear of it, or it would
    /// offer no button that helps.
    /// </summary>
    private void KeepWhatStands()
    {
        try
        {
            var report = block.Read();
            _wanted = report.State == BlockState.Off ? null : report.Request ?? _wanted;
            Enter(report);

            // Its sign is put up first, and the next start would take that for a block.
            if (report.State == BlockState.Off) block.Remove();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Nobody knows. What was there before, or was taken by Windows just now, still counts, but not as whole.
            if (State != BlockState.Off || _wanted is not null) EnterDamaged();
        }
    }

    /// <summary>With the chosen programs that have been started since.</summary>
    private BlockRequest WithNewPrograms(BlockRequest request) => _chosen is null ? request : request with { Only = _chosen.FindRunning() };

    private static bool Stands(BlockReport report, BlockRequest request) => report.State == BlockState.On && report.Request == request;

    private void EnterDamaged() => Enter(new BlockReport(BlockState.Damaged, _wanted, []));

    private void Enter(BlockReport report)
    {
        var onlyApps = IsOnlyApps(report);
        if ((State, OnlyApps) == (report.State, onlyApps)) return;
        (State, OnlyApps) = (report.State, onlyApps);
        changed();
    }

    /// <summary>Once, and not again at every look.</summary>
    private void SayTrouble(string text)
    {
        if (_troubles.Add(text)) say(new HelperEvent.LogLine(text));
    }

    /// <summary>One that nobody can read can be of the kind that closes everything, so it counts as that.</summary>
    private bool IsOnlyApps(BlockReport report) => report.State != BlockState.Off && (report.Request ?? _wanted) is { Only: not null };

    /// <summary>Written down first, because the block itself does not tell of it.</summary>
    private async Task CloseHomeOfMachinesAsync(CancellationToken cancel)
    {
        try
        {
            var isNew = folder.Journal.Add(Change.HomeOfMachines);
            if (!await block.CloseHomeOfMachinesAsync(cancel).ConfigureAwait(false) && isNew) folder.Journal.Remove(Change.HomeOfMachines);
            _isHomeOfMachinesSettled = true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            say(new HelperEvent.LogLine($"Virtual machines can still reach devices at home: {error.Message}"));
        }
    }

    private async Task OpenHomeOfMachinesAsync()
    {
        _isHomeOfMachinesSettled = false;
        if (!folder.Journal.Changes.Contains(Change.HomeOfMachines)) return;
        try
        {
            await block.OpenHomeOfMachinesAsync().ConfigureAwait(false);
            folder.Journal.Remove(Change.HomeOfMachines);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            say(new HelperEvent.NotUndone($"{Change.HomeOfMachines}: {error.Message}"));
        }
    }
}
