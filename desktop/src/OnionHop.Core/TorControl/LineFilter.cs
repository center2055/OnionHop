using System.Collections.Immutable;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Log;
using OnionHop.Core.Runtime;

namespace OnionHop.Core.TorControl;

/// <summary>
/// Cleans every line that an engine prints, before it reaches the log or a reason. Tor names bridges in ordinary messages,
/// people post their logs in public, and censors read them there (#81, #98). What this start knows is hidden wherever it
/// stands, because Tor also prints pieces of a line that it refuses. The rest is up to the same rules as everywhere.
/// </summary>
internal sealed class LineFilter
{
    private const string Hidden = "[hidden]";

    private static readonly Redactor Redactor = new(homeFolder: null);

    /// <summary>Shorter ones are values such as iat-mode=0, and would tear holes into every line.</summary>
    private const int ShortestSecret = 4;

    // The longest first, so that no part of one is left over.
    private ImmutableArray<string> _secrets;

    public LineFilter(EngineFolders folders, UpstreamProxy? proxy, ImmutableArray<BridgeLine> bridges)
    {
        // The folder has the name of the user in it. Tor sometimes prints it with double backslashes.
        IEnumerable<string?> known = [folders.Root, folders.Root.Replace(@"\", @"\\", StringComparison.Ordinal), proxy?.Host, proxy?.User, proxy?.Password];
        _secrets = InOrder(known.OfType<string>().Concat(bridges.SelectMany(SecretsOf)));
    }

    /// <summary>Has to be called before Tor hears of these bridges.</summary>
    public void Hide(ImmutableArray<BridgeLine> bridges) =>
        ImmutableInterlocked.Update(ref _secrets, (old, more) => InOrder(old.Concat(more.SelectMany(SecretsOf))), bridges);

    public string Clean(string line)
    {
        foreach (var secret in _secrets) line = line.Replace(secret, Hidden, StringComparison.OrdinalIgnoreCase);
        return Redactor.Clean(line);
    }

    private static ImmutableArray<string> InOrder(IEnumerable<string> secrets) =>
        [.. secrets.Where(secret => secret.Length >= ShortestSecret).Distinct().OrderByDescending(secret => secret.Length)];

    private static IEnumerable<string> SecretsOf(BridgeLine bridge)
    {
        // A version is no secret, and 0.0.1 is also a part of 127.0.0.1. Fingerprints are found by their form.
        var args = bridge.Args.Where(arg => arg.Key != "ver" && arg.Value != bridge.Fingerprint);
        var values = args.SelectMany(arg => arg.Value.Split(',').Append(arg.Value)).ToList();
        var hosts = values.Select(value => Uri.TryCreate(value, UriKind.Absolute, out var address) ? address.Host : null);
        return [bridge.Raw, bridge.Host, .. values, .. hosts.OfType<string>()];
    }
}
