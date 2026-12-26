using System.Collections.Immutable;

namespace OnionHop.Tunnel.SingBox;

/// <summary>The chosen programs, each as the part of a rule that fits it, in the order of the plan.</summary>
internal sealed class AppRules(ImmutableArray<AppRoute> apps, TunnelEnvironment environment)
{
    /// <summary>All of them at once: what happens to them is the same.</summary>
    public IEnumerable<Rule> Blocked => Together(TrafficPath.Blocked);

    public IEnumerable<Rule> Direct => Together(TrafficPath.Direct);

    /// <summary>Each with its way out.</summary>
    public IReadOnlyList<(Rule App, string Outbound)> ThroughTor { get; } =
        [.. apps.Where(app => app.Path == TrafficPath.Tor).Select(app => (new Rule { ProcessPathRegex = [AppPattern.Of(app.Matcher, environment)] }, Outbounds.Tag(app.RouteToken, apps)))];

    private IEnumerable<Rule> Together(TrafficPath path)
    {
        string[] patterns = [.. apps.Where(app => app.Path == path).Select(app => AppPattern.Of(app.Matcher, environment))];
        return patterns.Length > 0 ? [new Rule { ProcessPathRegex = patterns }] : [];
    }
}
