using System.Collections.Immutable;

namespace OnionHop.Core.TorControl;

/// <summary>
/// Follows through Tor's events which relays a page gets that is opened now. All programs of this computer that give no
/// login share them, so the newest page tells it, whoever has opened it: a browser or our own check. Nothing about which
/// pages those are is kept.
/// </summary>
internal sealed class RouteReader
{
    private readonly Dictionary<string, ImmutableArray<string>> _circuits = [];
    private readonly Dictionary<string, int> _pages = [];
    private int _count;
    private int _newest;

    /// <summary>
    /// Fingerprints from here to the site, of the newest page that got through. The same array as long as nothing changes.
    /// Empty: none yet.
    /// </summary>
    public ImmutableArray<string> Relays { get; private set; } = [];

    /// <summary>Takes the words of an event. The first one is its kind.</summary>
    public void Take(ControlWords words)
    {
        switch (words.Plain)
        {
            case ["CIRC", var circuit, "BUILT", var path, ..]:
                _circuits[circuit] = [.. path.Split(',').Select(Fingerprint)];
                break;
            case ["CIRC", var circuit, "CLOSED" or "FAILED", ..]:
                _circuits.Remove(circuit);
                break;
            case ["STREAM", var request, "NEW", _, var site, ..] when IsPage(words, site):
                _pages[request] = ++_count;
                break;
            case ["STREAM", var request, "SUCCEEDED", var circuit, ..] when _pages.TryGetValue(request, out var number) && number >= _newest:
                // A slow one from before a new route comes later and still has the old relays.
                (_newest, Relays) = (number, _circuits.GetValueOrDefault(circuit, []));
                break;
            case ["STREAM", var request, "CLOSED" or "FAILED", ..]:
                _pages.Remove(request);
                break;
        }
    }

    /// <summary>
    /// Not what Tor itself loads, and not other devices, which have relays of their own. For the ports of other programs Tor
    /// may need other exits, and an onion site has none.
    /// </summary>
    private static bool IsPage(ControlWords words, string site)
    {
        if (words["PURPOSE"] != "USER" || words["SOCKS_USERNAME"] is not null) return false;
        if (words["SOURCE_ADDR"]?.StartsWith("127.0.0.1:", StringComparison.Ordinal) != true) return false;
        var port = site.LastIndexOf(':');
        return port > 0 && site[port..] is ":443" or ":80" && !site[..port].EndsWith(".onion", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>From $FINGERPRINT~Name.</summary>
    private static string Fingerprint(string relay) => relay.TrimStart('$').Split('~')[0];
}
