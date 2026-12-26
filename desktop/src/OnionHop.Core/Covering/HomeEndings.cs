using System.Collections.Frozen;
using System.Collections.Immutable;
using OnionHop.Tunnel;

namespace OnionHop.Core.Covering;

/// <summary>
/// The endings that names of devices have at home, for the plan of the tunnel. Such names are asked for in the own network
/// and not through Tor. So a strange network may not choose freely: one that calls itself "site.example" would hear of
/// everybody who looks for www.site.example.
/// </summary>
public static class HomeEndings
{
    /// <summary>
    /// What a router may call its network. First the endings that exist on no public server (RFC 6762, appendix G, and
    /// localdomain), then the ones of common routers and of a shared connection of Windows (mshome.net). Source of these: a
    /// resolv.conf with them behind "search" is shown in at least two files on GitHub, December 2026.
    /// </summary>
    private static readonly FrozenSet<string> OfRouters = FrozenSet.Create(
        "home", "corp", "internal", "intranet", "private", "localdomain",
        "fritz.box", "speedport.ip", "attlocal.net", "gateway.2wire.net", "mshome.net", "fios-router.home", "myfiosgateway.com");

    /// <summary>What cannot be used is left out and never an error, so that no router stops a connect.</summary>
    public static ImmutableArray<string> For(IEnumerable<string> fromRouter, IEnumerable<string> fromUser) =>
    [
        .. fromUser.Select(Clean).Concat(fromRouter.Select(Clean).Where(OfRouters.Contains))
            .Where(ending => PlanCheck.IsSite(SiteKind.Domain, ending))
            .Distinct()
            // A plan with more is refused as a whole.
            .Take(PlanCheck.MaxEntries),
    ];

    private static string Clean(string ending) => ending.Trim().TrimEnd('.').ToLowerInvariant();
}
