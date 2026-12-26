using System.Collections.Immutable;

namespace OnionHop.Tunnel.SingBox;

/// <summary>
/// The chosen programs, each as the part of a rule that fits it. Two choices can fit the same program, such as a folder and
/// one file in it. Blocked always wins. Of the others the more exact one comes first, and of two equal ones Tor.
/// </summary>
internal sealed class AppRules(ImmutableArray<AppRoute> apps, TunnelEnvironment environment)
{
    /// <summary>All of them at once: what happens to them is the same.</summary>
    public IReadOnlyList<Rule> Blocked { get; } = apps.Any(app => app.Path == TrafficPath.Blocked)
        ? [new Rule { ProcessPathRegex = [.. apps.Where(app => app.Path == TrafficPath.Blocked).Select(app => AppPattern.Of(app.Matcher, environment))] }]
        : [];

    /// <summary>Each with its way out.</summary>
    public IReadOnlyList<(Rule App, string Outbound)> Allowed { get; } =
    [
        .. apps.Where(app => app.Path != TrafficPath.Blocked)
            .OrderBy(app => Breadth(app.Matcher.Kind)).ThenByDescending(app => FolderLength(app.Matcher)).ThenBy(app => app.Path != TrafficPath.Tor)
            .Select(app => (new Rule { ProcessPathRegex = [AppPattern.Of(app.Matcher, environment)] }, app.Path == TrafficPath.Tor ? Outbounds.Tag(app.RouteToken, apps) : Outbounds.Direct)),
    ];

    public IEnumerable<(Rule App, string Outbound)> ThroughTor => Allowed.Where(way => way.Outbound != Outbounds.Direct);

    private static int Breadth(MatchKind kind) => kind switch
    {
        MatchKind.ExactPath => 0,
        MatchKind.Name => 1,
        MatchKind.StorePackage or MatchKind.Snap => 2,
        _ => 3,
    };

    /// <summary>A folder inside another one has the longer path.</summary>
    private static int FolderLength(AppMatcher app) => app.Kind is MatchKind.AppFolder or MatchKind.MacBundle ? app.Value.TrimEnd('/', '\\').Length : 0;
}
