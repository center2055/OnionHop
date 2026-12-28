using System.Net;
using OnionHop.Helper.Windows;

namespace OnionHop.Tests.Helper;

/// <summary>One attempt of a program to reach somebody, or of somebody to reach it.</summary>
internal sealed record Attempt(
    string Program,
    // Through which it goes, or where it comes in.
    ulong Adapter,
    string Address,
    ushort Port)
{
    public const ulong RealAdapter = 3;

    public byte Protocol { get; init; } = 6;

    public ushort LocalPort { get; init; } = 50_000;

    public bool IsLoopback => IPAddress.IsLoopback(IPAddress.Parse(Address));

    public bool IsIncoming { get; init; }

    /// <summary>Not for this computer but for a machine behind it. Then this is the adapter where it leaves.</summary>
    public ulong? ForwardedTo { get; init; }
}

/// <summary>Decides like Windows: of the filters that match the one with the highest weight counts, and without one all is open.</summary>
internal static class FilterWalk
{
    public static bool LetsThrough(IEnumerable<FilterSpec> filters, Attempt attempt)
    {
        var isIpv4 = IPAddress.Parse(attempt.Address).GetAddressBytes().Length == 4;
        var layer = attempt switch
        {
            { ForwardedTo: not null } => isIpv4 ? Layer.ForwardV4 : Layer.ForwardV6,
            { IsIncoming: true } => isIpv4 ? Layer.AcceptV4 : Layer.AcceptV6,
            _ => isIpv4 ? Layer.ConnectV4 : Layer.ConnectV6,
        };
        var matching = filters.Where(filter => filter.Layer == layer && Fits(filter, attempt)).ToList();
        if (matching.Count == 0) return true;
        var strongest = matching.Where(filter => filter.Weight == matching.Max(other => other.Weight)).ToList();

        // Of two with the same weight Windows takes one of them, and nobody knows which.
        Assert.Single(strongest.Select(filter => filter.Permit).Distinct());
        return strongest[0].Permit;
    }

    private static bool Fits(FilterSpec filter, Attempt attempt) =>
        filter.Matches.GroupBy(match => match.GetType()).All(sameKind => sameKind.Any(match => Fits(match, attempt)));

    private static bool Fits(Match match, Attempt attempt) => match switch
    {
        Match.Loopback => attempt.IsLoopback,
        Match.Program program => program.Name == attempt.Program,
        Match.LocalAdapter adapter => adapter.Number == attempt.Adapter,
        Match.ForwardAdapter adapter => adapter.Number == attempt.ForwardedTo,
        Match.Protocol protocol => protocol.Number == attempt.Protocol,
        Match.LocalPort port => port.Port == attempt.LocalPort,
        Match.RemotePort port => port.Port == attempt.Port,
        Match.RemoteNetwork network => network.Network.Contains(IPAddress.Parse(attempt.Address)),
        Match.Destination network => network.Network.Contains(IPAddress.Parse(attempt.Address)),
        _ => throw new ArgumentOutOfRangeException(nameof(match)),
    };
}
