using System.Collections.Immutable;

namespace OnionHop.Core.Bridges.Testing;

/// <summary>What one contact has shown.</summary>
/// <param name="Contact">Who was asked.</param>
/// <param name="Answer">What came back.</param>
/// <param name="Milliseconds">Until the right answer.</param>
/// <param name="Why">What the silence means.</param>
internal sealed record ContactResult(Contact Contact, TestAnswer Answer, int? Milliseconds = null, Silence Why = Silence.OfTheServer);

internal enum Silence
{
    OfTheServer,

    /// <summary>Its certificate is good, but not today.</summary>
    WrongDate,

    /// <summary>Snowflake would get nowhere here, so its front was not even asked.</summary>
    NoUdp,

    /// <summary>A tunnel has answered the question for the name, so nobody knows where the server is.</summary>
    NameInTunnel,
}

/// <summary>Turns the answers of the contacts into results of the bridges, as they come in.</summary>
/// <param name="bridges">All that were given.</param>
/// <param name="tell">Gets every bridge once, as soon as it is clear what it does.</param>
internal sealed class TestNotes(ImmutableArray<BridgeLine> bridges, Action<TestedBridge>? tell)
{
    private readonly Dictionary<Contact, ContactResult> _results = [];
    private readonly HashSet<BridgeLine> _told = [];
    private readonly ILookup<Contact, BridgeLine> _bridgesOf =
        bridges.SelectMany(bridge => Contact.For(bridge).Select(contact => (contact, bridge))).ToLookup(pair => pair.contact, pair => pair.bridge);

    public int Works => _results.Values.Count(result => result.Answer == TestAnswer.Works);

    /// <summary>Whether every front has a certificate of another time. A single one may really have let it expire.</summary>
    public bool IsClockWrong => _results.Values.Where(result => result.Contact is Contact.Front && result.Answer != TestAnswer.NotAsked).ToList() is { Count: > 1 } fronts && fronts.TrueForAll(front => front.Why == Silence.WrongDate);

    public bool HasNamesInTunnel => _results.Values.Any(result => result.Why == Silence.NameInTunnel);

    /// <summary>A front can be asked for two hosts. One right answer is enough for it.</summary>
    public ImmutableHashSet<string> DeadFronts => FrontsThat(TestAnswer.Silent).ToImmutableHashSet(StringComparer.OrdinalIgnoreCase).Except(FrontsThat(TestAnswer.Works));

    /// <summary>Those of the Snowflake lines, each once.</summary>
    public ImmutableArray<string> StunServers => [.. bridges.SelectMany(bridge => bridge.StunServers()).Distinct()];

    /// <summary>In the order in which they were given.</summary>
    public ImmutableArray<TestedBridge> All => [.. bridges.Select(bridge => ResultOf(bridge) ?? new TestedBridge(bridge, TestAnswer.NotAsked))];

    public void Add(ContactResult result)
    {
        _results[result.Contact] = result;
        foreach (var bridge in _bridgesOf[result.Contact])
        {
            if (ResultOf(bridge) is { } known && _told.Add(bridge)) tell?.Invoke(known);
        }
    }

    /// <summary>Null as long as somebody who could speak for the bridge was not asked.</summary>
    private TestedBridge? ResultOf(BridgeLine bridge)
    {
        var results = Contact.For(bridge).Select(contact => _results.GetValueOrDefault(contact)).ToList();
        if (results.Where(result => result?.Answer == TestAnswer.Works).MinBy(result => result!.Milliseconds) is { } best) return new TestedBridge(bridge, TestAnswer.Works, best.Milliseconds);
        if (results.Count == 0 || results.Contains(null)) return null;
        return new TestedBridge(bridge, results.Exists(result => result!.Answer == TestAnswer.Silent) ? TestAnswer.Silent : TestAnswer.NotAsked);
    }

    private IEnumerable<string> FrontsThat(TestAnswer answer) => _results.Values.Where(result => result.Answer == answer && result.Why != Silence.NoUdp).Select(result => result.Contact).OfType<Contact.Front>().Select(contact => contact.Check.Front);
}
