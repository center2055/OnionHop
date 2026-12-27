using System.Collections.Immutable;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;

namespace OnionHop.Core.Planning;

/// <summary>
/// Decides which ways into Tor are tried in which order, how long and with which bridges. The Android app has the same
/// order in Ladder.kt.
/// </summary>
internal sealed class AttemptPlanner
{
    private readonly PlanInput _input;
    private readonly Random _random;
    private readonly BridgeChoice _choice;
    private readonly ImmutableArray<KindAdvice> _advice;
    private readonly ImmutableArray<BridgeLine> _known;
    private readonly ImmutableArray<string> _fronts;
    private readonly Risk _risk;

    private AttemptPlanner(PlanInput input, Random random)
    {
        _input = input;
        _random = random;
        _choice = input.Request.Bridges;
        _advice = input.Advice.For(input.Country);
        _known = [.. input.Known.Where(GetsOut)];
        _fronts = [.. _choice.Fronts.Where(FrontRules.IsFront)];

        // The table is a lower limit, and Tor lists only countries where the direct way does not work well.
        _risk = (Risk)Math.Max((int)input.Countries.RiskOf(input.Country), (int)(_advice.IsEmpty ? Risk.Unknown : Risk.Moderate));
    }

    public static AttemptPlan Plan(PlanInput input, Random random) => new AttemptPlanner(input, random).Plan();

    private AttemptPlan Plan()
    {
        ImmutableArray<Transport> wanted = _choice.Policy switch
        {
            BridgePolicy.Never => [Transport.Direct],
            BridgePolicy.Own => [.. _choice.Own.Select(line => line.Transport).Distinct()],
            BridgePolicy.OnlyKind => [ChosenKind],
            BridgePolicy.FirstKind => [.. WaysForCountry().Prepend(ChosenKind).Distinct()],
            BridgePolicy.Always => [.. WaysForCountry().Where(kind => kind != Transport.Direct)],
            _ => WaysForCountry(),
        };

        // What was chosen stands at its place. Test and memory only sort what OnionHop picks, and among own bridges.
        var isChosen = _choice.Policy is BridgePolicy.Never or BridgePolicy.OnlyKind or BridgePolicy.FirstKind ? wanted[..1] : [];
        ImmutableArray<PlannedAttempt> attempts =
        [
            .. isChosen.SelectMany(kind => TriesWith(kind, AttemptOrigin.Chosen)),
            .. InOrder(_choice.Policy == BridgePolicy.Own ? TriesWithOwn(wanted) : wanted[isChosen.Length..].SelectMany(kind => TriesWith(kind, OriginOf(kind)))),
        ];

        ImmutableArray<Transport> leftOut = [.. wanted.Where(kind => !attempts.Any(attempt => attempt.Way.Transport == kind))];
        return new AttemptPlan(attempts, leftOut, _risk, IsTestWorthIt(attempts), attempts.IsEmpty ? NothingToTry(leftOut) : null);
    }

    /// <summary>Tor uses no bridge on a port that it was told not to use. The other kinds only have made-up addresses in their lines.</summary>
    public static bool GetsOut(BridgeLine line, TorOptions options) =>
        options.AllowedPorts is not { IsEmpty: false } ports || line.Transport is not (Transport.Obfs4 or Transport.Plain) || ports.Contains(line.Port);

    private Transport ChosenKind => _choice.Kind ?? throw new ArgumentException("This choice needs a kind of bridge.");

    private ImmutableArray<Transport> WaysForCountry()
    {
        var bridges = KindsForCountry().Concat(_risk switch
        {
            Risk.Severe => [Transport.Snowflake, Transport.WebTunnel, Transport.Obfs4, Transport.Meek],
            Risk.Restricted => [Transport.Snowflake, Transport.WebTunnel, Transport.Obfs4],
            _ => (Transport[])[Transport.Obfs4, Transport.Snowflake, Transport.WebTunnel],
        }).Distinct();

        return _risk switch
        {
            // The direct way hardly ever works there, and it shows the provider plain Tor.
            Risk.Severe => [.. bridges],
            Risk.Restricted => [.. bridges, Transport.Direct],
            _ => [Transport.Direct, .. bridges],
        };
    }

    /// <summary>Tor's own advice, else the built-in order.</summary>
    private IEnumerable<Transport> KindsForCountry() => _advice.IsEmpty ? _input.Countries.OrderOf(_input.Country) : _advice.Select(advice => advice.Transport);

    private AttemptOrigin OriginOf(Transport kind)
    {
        if (kind == Transport.Direct) return _risk >= Risk.Restricted ? AttemptOrigin.LastResort : AttemptOrigin.General;
        return KindsForCountry().Contains(kind) ? AttemptOrigin.ForThisCountry : AttemptOrigin.General;
    }

    /// <summary>None if there is no bridge of this kind.</summary>
    private IEnumerable<PlannedAttempt> TriesWith(Transport kind, AttemptOrigin origin)
    {
        if (kind == Transport.Direct) return [Try(Way.Direct, origin, [])];

        ImmutableArray<BridgeLine> fromTor = [.. _input.FromTor.Concat(_advice.FirstOrDefault(advice => advice.Transport == kind)?.Lines ?? []).Where(line => line.Transport == kind && GetsOut(line))];
        (BridgeOrigin From, IEnumerable<BridgeLine> Bridges)[] tries = ChangesLines(kind)
            // Tor chose fronts that work in this country, so its lines stay as they are and get a try of their own.
            ? [(BridgeOrigin.Known, Best(kind, [], _known).Select(Changed).OfType<BridgeLine>()), (BridgeOrigin.TorForCountry, Best(kind, fromTor, []))]
            : [(fromTor.IsEmpty ? BridgeOrigin.Known : BridgeOrigin.TorForCountry, Best(kind, fromTor, _known))];

        return
            from each in tries
            let bridges = each.Bridges.Select(line => line.WithoutFronts(_input.Test.DeadFronts)).ToImmutableArray()
            where !bridges.IsEmpty
            select Try(new Way(kind, each.From, bridges.All(line => line.UsesAmpCache())), origin, bridges);
    }

    private ImmutableArray<BridgeLine> Best(Transport kind, ImmutableArray<BridgeLine> first, ImmutableArray<BridgeLine> others) =>
        HasProgram(kind) ? BridgePicker.ForOneTry(kind, first, others, _input.Test.Answered, _random) : [];

    private bool GetsOut(BridgeLine line) => GetsOut(line, _input.Request.Expert.Tor);

    /// <summary>The user's own bridges exactly as they are, until all of them had a try. The kinds take turns.</summary>
    private IEnumerable<PlannedAttempt> TriesWithOwn(ImmutableArray<Transport> kinds) =>
        from kind in kinds
        where HasProgram(kind)
        from round in BridgePicker.ForManyTries(kind, _choice.Own, _input.Test.Answered, _random).Index()
        orderby round.Index
        select Try(new Way(kind, BridgeOrigin.Own, round.Item.All(line => line.UsesAmpCache())), AttemptOrigin.Chosen, round.Item);

    /// <summary>
    /// What worked here leads. What failed here lately and what gave no answer in a test goes to the end and stays in the
    /// plan, because the reason can be gone. How many bridges answered never counts: two Snowflake fronts must not lose to
    /// forty obfs4 bridges that answer now and are cut off later.
    /// </summary>
    private IEnumerable<PlannedAttempt> InOrder(IEnumerable<PlannedAttempt> tries)
    {
        var attempts = tries.ToList();
        var hidesTor = attempts.Exists(attempt => HidesTor(attempt.Way.Transport));

        return attempts
            .OrderByDescending(attempt => Leads(attempt.Way.Transport))
            .ThenBy(attempt => IsLast(attempt.Way.Transport))
            .ThenBy(attempt => _input.Past.Failed.Contains(attempt.Way.Transport))
            .ThenBy(attempt => _input.Test.Silent.Contains(attempt.Way.Transport))
            .Select(attempt => Leads(attempt.Way.Transport) && attempt.Origin != AttemptOrigin.Chosen ? attempt with { Origin = AttemptOrigin.WorkedHereBefore } : attempt);

        // Plain bridges show the provider that Tor is used, so even a success does not put them before those that hide it.
        bool Leads(Transport kind) => kind == _input.Past.Worked && !(kind == Transport.Plain && hidesTor);
        bool IsLast(Transport kind) => kind == Transport.Plain && hidesTor || kind == Transport.Direct && _risk >= Risk.Restricted;
    }

    private static bool HidesTor(Transport kind) => kind is not (Transport.Direct or Transport.Plain);

    /// <summary>dnstt needs programs of its own that this version does not have.</summary>
    private static bool HasProgram(Transport kind) => kind != Transport.Dnstt;

    private bool ChangesLines(Transport kind) =>
        kind == Transport.Snowflake && (_choice.ViaAmpCache || !_fronts.IsEmpty) || kind == Transport.Meek && !_fronts.IsEmpty;

    /// <summary>The AMP cache works only with a front of Google, so there the user's own fronts do not count (#71).</summary>
    private BridgeLine? Changed(BridgeLine line) =>
        _choice.ViaAmpCache && line.Transport == Transport.Snowflake ? line.ViaAmpCache() : line.WithOwnFronts(_fronts, _random);

    private PlannedAttempt Try(Way way, AttemptOrigin origin, ImmutableArray<BridgeLine> bridges)
    {
        var exact = _input.Request.Expert.TimePerTry;
        return new PlannedAttempt(way, origin, exact ?? BudgetFor(way.Transport, origin), exact is not null, bridges);
    }

    private TimeSpan BudgetFor(Transport kind, AttemptOrigin origin) => TimeSpan.FromSeconds(kind switch
    {
        // Where nothing speaks against it, it gets the time that a slow network needs.
        Transport.Direct => _risk == Risk.Unknown || origin == AttemptOrigin.Chosen ? 90 : 30,
        Transport.Meek => 60,
        Transport.Snowflake => 90,
        _ => 45,
    });

    /// <summary>Where OnionHop picks, only if a wrong first try is likely and there is something to choose from.</summary>
    private bool IsTestWorthIt(ImmutableArray<PlannedAttempt> attempts)
    {
        var kinds = attempts.Select(attempt => attempt.Way.Transport).Where(kind => kind != Transport.Direct).Distinct().Count();
        return _choice.Policy is BridgePolicy.Automatic or BridgePolicy.Always ? _risk >= Risk.Restricted && kinds > 1 : kinds > 0;
    }

    private Reason NothingToTry(ImmutableArray<Transport> leftOut) => new(
        _choice.Policy == BridgePolicy.Own ? ReasonCode.OwnBridgesInvalid : ReasonCode.NoBridges,
        leftOut.All(HasProgram) ? null : "This version has no program for dnstt");
}
