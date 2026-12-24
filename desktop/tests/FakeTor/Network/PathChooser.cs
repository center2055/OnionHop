using FakeTor.Configuration;
using FakeTor.Scripts;

namespace FakeTor.Network;

/// <summary>Picks the three relays of a circuit. It takes turns instead of rolling dice, so a test always sees the same.</summary>
internal sealed class PathChooser(TorOptions options, IReadOnlyList<BridgeLine> bridges, IReadOnlyList<TorRelay> relays)
{
    /// <summary>Null if the options leave no relay for one of the places. Tor then waits forever.</summary>
    public IReadOnlyList<TorRelay>? Choose(int turn)
    {
        var guard = bridges.Count > 0 ? AsRelay(bridges[turn % bridges.Count]) : Choose(turn, "EntryNodes", relay => relay.Flags.Contains("Guard"));
        var exit = Choose(turn, "ExitNodes", relay => relay != guard && relay.Flags.Contains("Exit"));
        var middle = Choose(turn, "MiddleNodes", relay => relay != guard && relay != exit);
        return guard is null || middle is null || exit is null ? null : [guard, middle, exit];
    }

    private TorRelay? Choose(int turn, string option, Func<TorRelay, bool> fits)
    {
        var fitting = relays.Where(fits).Where(relay => options[option] is not { } wanted || RelayList.Names(wanted, AsTorSees(relay))).ToList();
        return fitting.Count > 0 ? fitting[turn % fitting.Count] : null;
    }

    /// <summary>Without its list of addresses Tor knows no countries, so {se} then fits no relay.</summary>
    private TorRelay AsTorSees(TorRelay relay) => relay with { Country = Countries.Find(relay.Address, options, relays) ?? Countries.Unknown };

    private static TorRelay AsRelay(BridgeLine bridge) =>
        new("Unnamed", bridge.Fingerprint ?? new string('0', 40), bridge.Address.Address.ToString(), Countries.Unknown) { Port = bridge.Address.Port };
}
