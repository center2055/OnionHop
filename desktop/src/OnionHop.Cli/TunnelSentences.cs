using OnionHop.Core.Connecting;
using OnionHop.Tunnel;

namespace OnionHop.Cli;

/// <summary>What a tunnel covers and what it does not, said once it stands. The rules come from the saved settings, so nobody sees them otherwise.</summary>
internal static class TunnelSentences
{
    /// <summary>Longer lists are cut, because the file with the settings has them all.</summary>
    private const int MostNames = 8;

    /// <summary>Nothing for a connection without a tunnel.</summary>
    /// <param name="request">What the tunnel was made for.</param>
    /// <param name="isCertain">Else somebody else has said that it is not, and nothing here may sound as if all were well.</param>
    /// <param name="isTorOnly">Then the tunnel leads nothing past Tor, whatever was asked for.</param>
    /// <param name="listsLeftOut">The rules that need them do nothing. Whoever tells the state says so.</param>
    public static IEnumerable<string> Of(ConnectionRequest request, bool isCertain = true, bool isTorOnly = false, IReadOnlyCollection<string>? listsLeftOut = null)
    {
        if (isTorOnly) request = request.WithoutDirect();
        var apps = request.Coverage switch
        {
            Coverage.WholeComputer whole => whole.Apps,
            Coverage.SomeApps some => some.Apps,
            _ => [],
        };
        var leads = isCertain ? "leads" : "should lead";
        switch (request.Coverage)
        {
            case Coverage.WholeComputer:
                yield return $"The tunnel {leads} all programs into Tor. What Tor cannot carry, such as calls and some games, is stopped.";
                break;
            case Coverage.SomeApps:
                yield return $"The tunnel {leads} only these programs into Tor: {Names(Apps(TrafficPath.Tor))}.";
                break;
            default:
                yield break;
        }

        var sites = request.Sites.Where(rule => SiteList.NameFor(rule.Kind, rule.Value) is not { } list || listsLeftOut?.Contains(list) != true).ToList();
        string[] direct = [.. request.Coverage is Coverage.WholeComputer ? Apps(TrafficPath.Direct) : [], .. Sites(TrafficPath.Direct)];
        string[] blocked = [.. Apps(TrafficPath.Blocked), .. Sites(TrafficPath.Blocked)];
        if (direct.Length > 0) yield return $"Past Tor, as your settings say: {Names(direct)}.";
        if (blocked.Length > 0) yield return $"Blocked, as your settings say: {Names(blocked)}.";

        if (isTorOnly) yield return "Tor-only mode is on, so nothing goes past Tor, whatever your settings say.";
        yield return request switch
        {
            // Measured (E2, E5), and only the block closes it.
            { Block: false } => "A program that ties itself to your network adapter, as some torrent programs and calls in a browser do, can still get past the tunnel.",
            { Coverage: Coverage.SomeApps } => "They get out only through the tunnel, also while it is away or after a failure. Other programs cannot look up websites meanwhile. This block ends when you disconnect.",
            _ => "Nothing reaches the internet past the tunnel, also while it is away or after a failure. This block ends when you disconnect.",
        };
        yield return request.AllowHomeNetwork ? "Devices in your own network are reached directly." : "Devices in your own network cannot be reached, as your settings say.";

        IEnumerable<string> Apps(TrafficPath path) => apps.Where(rule => rule.Path == path).Select(rule => NameOf(rule.App));
        IEnumerable<string> Sites(TrafficPath path) => sites.Where(rule => rule.Path == path).Select(rule => rule.Kind == SiteKind.Country ? $"sites in {rule.Value.ToUpperInvariant()}" : rule.Value);
    }

    /// <summary>The path of a program says a lot about the user, and its last part is enough to know it.</summary>
    private static string NameOf(AppMatcher app) => app.Value.TrimEnd('\\', '/').Split('\\', '/')[^1];

    private static string Names(IEnumerable<string> all)
    {
        var names = all.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return names.Count == 0 ? "none" : string.Join(", ", names.Take(MostNames)) + (names.Count > MostNames ? $" and {names.Count - MostNames} more" : "");
    }
}
