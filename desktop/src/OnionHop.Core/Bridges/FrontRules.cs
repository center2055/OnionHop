using System.Collections.Immutable;
using System.Net;
using System.Text.RegularExpressions;

namespace OnionHop.Core.Bridges;

/// <summary>A front and the host that a request through it has to name.</summary>
internal sealed record FrontCheck(string Front, string Host);

/// <summary>
/// Fronts are the harmless names under which snowflake and meek are seen by the provider. A changed line passes the
/// validator again, so that no rule here can make a line that stops Tor.
/// </summary>
internal static partial class FrontRules
{
    // The AMP cache belongs to Google and only fetches the page of the broker itself, so all three go together (#71).
    private static readonly ImmutableArray<KeyValuePair<string, string>> AmpCache =
    [
        new("url", "https://snowflake-broker.torproject.net/"),
        new("ampcache", "https://cdn.ampproject.org/"),
        new("front", "www.google.com"),
    ];

    /// <summary>The names in a text of the user, which can also be web addresses. Everything else in it is left out.</summary>
    public static ImmutableArray<string> ReadNames(string text) =>
    [
        .. text.ReplaceLineEndings("\n").Split('\n')
            .Where(line => !line.TrimStart().StartsWith('#'))
            .SelectMany(line => Separators().Split(line))
            .Select(word => (WebAddress.HostOf(word) ?? word.Split(':')[0]).TrimEnd('.'))
            .Where(IsFront)
            .Distinct(StringComparer.OrdinalIgnoreCase),
    ];

    /// <summary>Hosts that the bridge program contacts for the way to the bridge. None for kinds that use the address in the line.</summary>
    public static ImmutableArray<string> ContactHosts(this BridgeLine line) => line.Transport switch
    {
        Transport.WebTunnel => line.Args.Value("addr") is { } address ? [PortAtEnd().Replace(address, "").Trim('[', ']')] : HostsOf(line.Args.Value("url")),
        Transport.Snowflake or Transport.Meek => line.Fronts() is { IsEmpty: false } fronts ? fronts : HostsOf(line.Args.Value("url") ?? line.Args.Value("sqsqueue")),
        _ => [],
    };

    /// <summary>All names that the bridge program asks the network for. In the tunnel these questions must not go through Tor.</summary>
    public static IEnumerable<string> NamesToLookUp(this BridgeLine line)
    {
        var resolver = WebAddress.HostOf(line.Args.Value("doh")) ?? line.Args.Value("dot")?.Split(':')[0];
        return line.ContactHosts().Concat(line.StunServers().Select(server => server.Split(':', '?').ElementAtOrDefault(1))).Append(resolver).OfType<string>()
            .Where(IsFront).Distinct(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>What Snowflake finds its helpers with, such as stun:stun.example:3478.</summary>
    public static ImmutableArray<string> StunServers(this BridgeLine line) =>
        line.Transport == Transport.Snowflake && line.Args.Value("ice") is { } servers ? [.. servers.Split(',')] : [];

    /// <summary>One entry for each front that can be tested and left out.</summary>
    public static ImmutableArray<FrontCheck> FrontChecks(this BridgeLine line)
    {
        if (line.NeedsItsHosts()) return [];
        var targets = line.MeekTargets() ?? [new MeekTarget(line.Args.Value("url") ?? "", line.Fronts())];
        return [.. from target in targets let host = WebAddress.HostOf(target.Url) where host is not null from front in target.Fronts select new FrontCheck(front, host)];
    }

    /// <summary>
    /// The page that the AMP cache of the line has of the broker, and where it is: a cache has a name of its own for every
    /// site. Null if the line does not use one.
    /// </summary>
    public static (string Host, string Path)? CachedPage(this BridgeLine line) =>
        WebAddress.HostOf(line.Args.Value("ampcache")) is { } cache && WebAddress.HostOf(line.Args.Value("url")) is { } broker
            ? ($"{broker.Replace("-", "--", StringComparison.Ordinal).Replace('.', '-')}.{cache}", $"/c/s/{broker}/")
            : null;

    /// <summary>Leaves out fronts that gave no answer. If none would be left the line stays, because the test itself can be blocked.</summary>
    public static BridgeLine WithoutFronts(this BridgeLine line, IReadOnlySet<string> dead)
    {
        if (line.NeedsItsHosts()) return line;
        var alive = line.Fronts().Where(front => !dead.Contains(front, StringComparer.OrdinalIgnoreCase)).ToHashSet();
        if (alive.Count == 0 || line.Fronts().All(alive.Contains)) return line;

        return line.MeekTargets() is { } targets
            ? line.With("targets", string.Join(',', targets.Select(t => t with { Fronts = [.. t.Fronts.Where(alive.Contains)] }).Where(t => !t.Fronts.IsEmpty))) ?? line
            : line.With(line.FrontKey(), string.Join(',', line.Fronts().Where(alive.Contains))) ?? line;
    }

    /// <summary>
    /// The same bridge behind the user's own fronts. Snowflake draws one of its fronts for each try, so of a long list every
    /// line gets a random share that fits (#93). Null if not even one fits.
    /// </summary>
    public static BridgeLine? WithOwnFronts(this BridgeLine line, IReadOnlyList<string> names, Random random)
    {
        if (line.NeedsItsHosts() || line.Transport is not (Transport.Snowflake or Transport.Meek)) return line;
        var mixed = names.ToArray();
        random.Shuffle(mixed);

        if (line.MeekTargets() is { } targets)
        {
            return line.With("targets", string.Join(',', targets.Select((target, index) => target with { Fronts = [mixed[index % mixed.Length]] })));
        }

        if (line.Transport == Transport.Meek) return line.With(line.FrontKey(), mixed[0]);

        var share = new List<string>();
        BridgeLine? best = null;
        foreach (var name in mixed)
        {
            if (line.With(line.FrontKey(), string.Join(',', share.Append(name))) is not { } longer) continue;
            share.Add(name);
            best = longer;
        }

        return best;
    }

    /// <summary>
    /// The same Snowflake bridge with its broker behind the AMP cache, for networks that block the usual fronts (#45). It is a
    /// setting in the line, the bridge program refuses it as an option (#71). A line that has another way already stays, and
    /// so does one that would become too long.
    /// </summary>
    public static BridgeLine ViaAmpCache(this BridgeLine line) =>
        line.Transport != Transport.Snowflake || line.NeedsItsHosts()
            ? line
            : BridgeValidator.WithArguments(line, line.Args.Where(a => a.Key is not ("url" or "front" or "fronts")).Concat(AmpCache)) ?? line;

    public static bool UsesAmpCache(this BridgeLine line) => line.Args.Has("ampcache");

    /// <summary>A name without a dot is a word that stands in the text by chance, and an address is no name.</summary>
    public static bool IsFront(string name) =>
        name.Contains('.', StringComparison.Ordinal) && WebAddress.IsHostName(name) && !IPAddress.TryParse(name, out _);

    /// <summary>The ways over Amazon and over an AMP cache work only with exactly the hosts they name.</summary>
    private static bool NeedsItsHosts(this BridgeLine line) => line.Args.Has("sqsqueue") || line.UsesAmpCache();

    /// <summary>Snowflake reads front as a list and ignores it beside fronts. For meek it is one host.</summary>
    private static ImmutableArray<string> Fronts(this BridgeLine line) => line.Transport switch
    {
        Transport.Snowflake => [.. (line.Args.Value("fronts") ?? line.Args.Value("front"))?.Split(',') ?? []],
        Transport.Meek when line.MeekTargets() is { } targets => [.. targets.SelectMany(target => target.Fronts)],
        Transport.Meek when line.Args.Value("front") is { } front => [front],
        _ => [],
    };

    private static string FrontKey(this BridgeLine line) =>
        line.Transport == Transport.Meek || line.Args.Has("front") && !line.Args.Has("fronts") ? "front" : "fronts";

    private static ImmutableArray<MeekTarget>? MeekTargets(this BridgeLine line) => line.Args.Value("targets") is { } targets ? MeekTarget.Parse(targets) : null;

    private static ImmutableArray<string> HostsOf(string? address) => WebAddress.HostOf(address) is { } host ? [host] : [];

    /// <summary>Puts the value where the key stands, or behind all others.</summary>
    private static BridgeLine? With(this BridgeLine line, string key, string value)
    {
        var changed = KeyValuePair.Create(key, value);
        var others = line.Args.Select(a => a.Key == key ? changed : a);
        return BridgeValidator.WithArguments(line, line.Args.Has(key) ? others : others.Append(changed));
    }

    [GeneratedRegex(@"[\s,;]+")]
    private static partial Regex Separators();

    [GeneratedRegex(":[0-9]*$")]
    private static partial Regex PortAtEnd();
}
