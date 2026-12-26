using System.Collections.Immutable;

namespace OnionHop.Core.TorControl;

/// <summary>
/// Follows our own check request through Tor's events and keeps the relays that it went over. Only that request is looked
/// at: which sites the user's programs open is not our business, and is never stored.
/// </summary>
internal sealed class RouteReader
{
    /// <summary>
    /// The SOCKS user name of the check. The password is free, and a new one gives new relays. Tor tells the name with the
    /// request, so nothing has to be guessed.
    /// </summary>
    public const string CheckUser = "onionhop-check";

    private readonly Dictionary<string, ImmutableArray<string>> _circuits = [];
    private readonly HashSet<string> _checks = [];

    /// <summary>Fingerprints from here to the site, of the newest check that got through. Empty: none yet.</summary>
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
            case ["STREAM", var request, "NEW", ..] when words["SOCKS_USERNAME"] == CheckUser:
                _checks.Add(request);
                break;
            case ["STREAM", var request, "SUCCEEDED", var circuit, ..] when _checks.Contains(request):
                Relays = _circuits.GetValueOrDefault(circuit, []);
                break;
            case ["STREAM", var request, "CLOSED" or "FAILED", ..]:
                _checks.Remove(request);
                break;
        }
    }

    /// <summary>From $FINGERPRINT~Name, or with = in old versions.</summary>
    private static string Fingerprint(string relay) => relay.TrimStart('$').Split('~', '=')[0];
}
