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
            // Whoever asks for a block next hears of it.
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
        _chosen = finder;
        if (programs.FilterNames(core.Program) is not [var program, ..]) throw new HelperException(HelperProblem.BlockNotConfirmed, "The tunnel program is not where it should be.");
        var allowsHome = tunnel.Plan.AllowLocalNetwork;
        Confirm(new BlockRequest(program, _wanted?.Adapter ?? 0, allowsHome, finder?.FindAll()));
        if (allowsHome || finder is not null) await OpenHomeOfMachinesAsync().ConfigureAwait(false);
        else if (!_isHomeOfMachinesSettled) await CloseHomeOfMachinesAsync(cancel).ConfigureAwait(false);
    }

    /// <summary>The tunnel has its adapter now. Windows mostly gives it the same number again. Does nothing without a block.</summary>
    /// <inheritdoc cref="RaiseAsync" path="/exception"/>
    public void LetTunnelOut(string adapter)
    {
        if (_wanted is null) return;
        var number = block.FindAdapter(adapter);
        if (number == 0) throw new HelperException(HelperProblem.BlockNotConfirmed, "The adapter of the tunnel cannot be found.");
        Confirm(_wanted with { Adapter = number });
    }

    /// <summary>Tells and mends what is wrong with it, and adds chosen programs that have been started since.</summary>
    public void Look()
    {
        if (_wanted is not { } wanted) return;
        try
        {
            var report = block.Read();
            if (report.State != BlockState.On || report.Request != wanted) Mend(report);
            else Enter(report);
            if (State == BlockState.On && _chosen?.FindRunning() is { } now && now != wanted.Only) Set(wanted with { Only = now });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The next look tries it again.
            SayTrouble($"The block could not be mended: {error.Message}");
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
        try
        {
            if (!Stands(block.Read(), request)) block.Set(request);
            var report = block.Read();

            // Also when it does not stand as it should: what is there of it is looked after from here on.
            _wanted = report.State == BlockState.Off ? null : request;
            Enter(report);
            if (!Stands(report, request)) throw new HelperException(HelperProblem.BlockNotConfirmed, $"The block does not stand: {string.Join(' ', report.Problems)}");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new HelperException(HelperProblem.BlockNotConfirmed, $"The block could not be put up: {error.Message}");
        }
    }

    /// <summary>Said before it is mended, because something may have got out until now.</summary>
    private void Mend(BlockReport report)
    {
        SayTrouble(report.State == BlockState.Off ? "The block is gone." : $"The block is damaged: {string.Join(' ', report.Problems)}");
        Enter(report with { State = BlockState.Damaged });
        if (_wanted is { } wanted) Set(wanted);
    }

    private void Set(BlockRequest request)
    {
        block.Set(request);
        _wanted = request;
        Enter(block.Read());
    }

    private static bool Stands(BlockReport report, BlockRequest request) => report.State == BlockState.On && report.Request == request;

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
