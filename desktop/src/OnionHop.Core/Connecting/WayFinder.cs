using System.Collections.Immutable;
using OnionHop.Core.Bridges;
using OnionHop.Core.Planning;
using OnionHop.Core.Runtime;
using OnionHop.Tunnel;

namespace OnionHop.Core.Connecting;

/// <summary>
/// Finds the tries for one connection, from the choice of the user, what this network has shown before, and a test of the
/// bridges where that pays off. It also remembers how the tries ended.
/// </summary>
internal sealed class WayFinder(BridgeKnowledge bridges, NetworkParts network, Random random, TimeProvider time, Action<string> log)
{
    /// <summary>With some public bridges the engine says 100 percent, and then no page opens. So other ones of the kind get a try.</summary>
    private const int MostTriesOfOneKind = 3;

    /// <summary>The test ends by itself long before. This is only so that nothing in it can hold up a connect for good (#81).</summary>
    private static readonly TimeSpan LongestTest = TimeSpan.FromMinutes(1);

    private readonly List<(Transport Kind, ReasonCode Reason)> _failures = [];

    /// <summary>The bridges of this round, by their fingerprints: the same one under another front is no other bridge.</summary>
    private readonly HashSet<string> _used = [];

    private BridgeLists? _lists;
    private BridgeTestResult? _test;
    private PlanInput? _planned;

    /// <summary>Where the user seems to be, by two letters. Null: nobody knows.</summary>
    public string? Country { get; private set; }

    /// <summary>Whether anybody has answered in this round, so the network leads out.</summary>
    public bool KnowsWayOut { get; private set; }

    /// <summary>Whether the bridges were tested in this round.</summary>
    public bool HasTested => _test is not null;

    /// <summary>Whether that test has really asked somebody and nobody has answered.</summary>
    public bool IsAllSilent => _test is { Asked: > 0, Answered.IsEmpty: true };

    /// <summary>Whether a bridge of this kind has answered the test in this round.</summary>
    public bool HasAnswered(Transport kind) => _test is { } test && test.Answered.Any(line => line.Transport == kind);

    /// <summary>Before every round. What was found out in the last one may be over, or belong to another network.</summary>
    /// <param name="keepsLists">
    /// Whether the tries keep to the bridges of the round before. A tunnel that stands knows only their names, and the lists
    /// can have been renewed since: for a new name it would ask Tor, which waits for just this bridge.
    /// </param>
    public void Begin(bool keepsLists)
    {
        if (!keepsLists || _lists is null) _lists = bridges.Lists();
        _failures.Clear();
        (_test, KnowsWayOut) = (null, false);
    }

    /// <summary>What the tunnel has to know: names of all bridges that a try can have, those of this plan first.</summary>
    public ImmutableArray<string> NamesToLookUp(ConnectionRequest request, AttemptPlan plan) =>
    [
        .. plan.Attempts.SelectMany(attempt => attempt.NamesToLookUp)
            .Concat(request.Bridges.Fronts)
            .Concat(Candidates(request, plan).SelectMany(line => line.NamesToLookUp()))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(PlanCheck.MaxEntries),
    ];

    /// <param name="request">What the user wants.</param>
    /// <param name="worked">The kind that this connection had until now. It leads, also in a network that has no name.</param>
    public AttemptPlan Plan(ConnectionRequest request, Transport? worked)
    {
        _planned = InputFor(request, worked);
        var plan = AttemptPlanner.Plan(_planned, random);
        _used.Clear();
        _used.UnionWith(plan.Attempts.SelectMany(attempt => attempt.Bridges).Select(KeyOf));
        return plan with { TestFirst = plan.TestFirst && _test is null };
    }

    /// <summary>Asks the bridges themselves which of them answer. A plan that wants this should be made again afterwards.</summary>
    public async Task TestAsync(ConnectionRequest request, Transport? worked, AttemptPlan plan, EngineFolders folders, CancellationToken cancel)
    {
        _test = await AskAsync(new BridgeTestOrder(plan, InputFor(request, worked), folders), cancel).ConfigureAwait(false);
        KnowsWayOut = !_test.Answered.IsEmpty;
    }

    private PlanInput InputFor(ConnectionRequest request, Transport? worked)
    {
        var (memory, now) = (network.Memory.Load(), time.GetUtcNow());
        Country = bridges.CountryOf(request.Bridges.Country, memory, now);
        var past = memory.In(NetworkKey(), now);
        if (worked is { } kind) past = new NetworkPast(kind, past.Failed.Where(failed => failed != kind).ToHashSet());

        return new PlanInput(request, Country, bridges.Countries, _lists!.Advice, _lists.Known, _test ?? BridgeTestResult.None, past) { FromTor = _lists.FromTor(Country) };
    }

    /// <summary>Another try of the same kind right after one that failed. Null: the plan goes on.</summary>
    /// <param name="tried">The try that failed.</param>
    /// <param name="end">How it ended.</param>
    /// <param name="triesOfKind">How many of this kind there were by now.</param>
    public PlannedAttempt? Again(PlannedAttempt tried, Attempt end, int triesOfKind)
    {
        // A direct start can hang at 50 percent for no reason, and the next one goes well (E4). The way itself was open.
        // Without the list of the relays it was not: see TryRunner.
        if (tried.Way.Transport == Transport.Direct) return end.Reason?.Code == ReasonCode.DownloadStalled && end.Reached >= BootstrapStage.Relays && triesOfKind == 1 ? tried : null;

        if (end.Reason?.Code != ReasonCode.NoTraffic || triesOfKind >= MostTriesOfOneKind || tried.Way.Origin == BridgeOrigin.Own) return null;
        // Planned like the first ones, so that the fronts and the ports of the user count here too.
        var request = _planned!.Request;
        var onlyOthers = _planned with
        {
            Request = request with { Bridges = request.Bridges with { Policy = BridgePolicy.OnlyKind, Kind = tried.Way.Transport } },
            Country = null,
            Known = [.. _planned.Known.Where(IsUnused)],
            FromTor = [.. _planned.FromTor.Where(IsUnused)],
        };
        if (AttemptPlanner.Plan(onlyOthers, random).Attempts is not [var next, ..]) return null;
        _used.UnionWith(next.Bridges.Select(KeyOf));
        return tried with { Bridges = next.Bridges, Way = next.Way };

        bool IsUnused(BridgeLine line) => !_used.Contains(KeyOf(line));
    }

    /// <summary>How many of its bridges have answered the test. Null: they were not tested, or the test did not reach the bridges themselves.</summary>
    public int? AnsweredOf(PlannedAttempt attempt) =>
        _test is { } test && attempt.Way.Transport is Transport.Obfs4 or Transport.WebTunnel or Transport.Plain && !attempt.Bridges.IsEmpty
            ? attempt.Bridges.Count(test.Answered.Contains)
            : null;

    /// <summary>
    /// Failures count only once somebody has answered in the same round. Without internet behind the Wi-Fi all ways fail, and
    /// what always worked here must not be forgotten for that.
    /// </summary>
    public void Remember(Attempt end)
    {
        KnowsWayOut |= end.Reached >= BootstrapStage.HandshakeDone;
        if (end.Result == AttemptResult.Failed) _failures.Add((end.Way.Transport, end.Reason!.Code));
        if (!KnowsWayOut) return;

        var (memory, now) = (network.Memory.Load(), time.GetUtcNow());
        foreach (var (kind, reason) in _failures) memory = memory.WithFailure(NetworkKey(), kind, reason, now);
        _failures.Clear();
        if (end.Result == AttemptResult.Works) memory = memory.WithSuccess(NetworkKey(), end.Way.Transport, now);
        if (!network.Memory.Save(memory)) log("The memory of the networks could not be saved");
    }

    /// <summary>The user has named a country, so the next guess can begin with it.</summary>
    public void RememberCountry(string? named)
    {
        if (named is not null) network.Memory.Save(network.Memory.Load().WithCountry(named, time.GetUtcNow()));
    }

    private static string KeyOf(BridgeLine line) => line.Fingerprint?.ToUpperInvariant() ?? line.Identity;

    private string? NetworkKey() => NetworkMemory.KeyOf(Country, network.Facts.Current);

    /// <summary>Everything that a try of these kinds can pick from, the first kind first.</summary>
    private ImmutableArray<BridgeLine> Candidates(ConnectionRequest request, AttemptPlan plan)
    {
        ImmutableArray<BridgeLine> all = request.Bridges.Policy == BridgePolicy.Own
            ? request.Bridges.Own
            : [.. _planned!.FromTor, .. _planned.Advice.For(Country).SelectMany(advice => advice.Lines), .. _planned.Known];
        var kinds = plan.Attempts.Select(attempt => attempt.Way.Transport).Where(kind => kind != Transport.Direct).Distinct();
        return [.. kinds.SelectMany(kind => all.Where(line => line.Transport == kind)).Distinct()];
    }

    /// <summary>The test only makes the order better. So a problem in it costs nothing but that.</summary>
    private async Task<BridgeTestResult> AskAsync(BridgeTestOrder order, CancellationToken cancel)
    {
        using var late = new CancellationTokenSource(LongestTest, time);
        using var over = CancellationTokenSource.CreateLinkedTokenSource(cancel, late.Token);
        try
        {
            return await bridges.Test(order, over.Token).ConfigureAwait(false);
        }
        catch (Exception error) when (!cancel.IsCancellationRequested)
        {
            log($"The test of the bridges failed: {error.GetType().Name}");
            return BridgeTestResult.None;
        }
    }
}
