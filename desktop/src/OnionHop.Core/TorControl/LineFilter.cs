using System.Collections.Immutable;
using System.Text.RegularExpressions;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Runtime;

namespace OnionHop.Core.TorControl;

/// <summary>
/// Cleans every line that an engine prints, before it reaches the log or a reason. Tor names bridges in ordinary messages,
/// people post their logs in public, and censors read them there (#81, #98). What this start knows is hidden wherever it
/// stands, the rest by its form, because Tor also prints pieces of a line that it refuses.
/// </summary>
internal sealed partial class LineFilter
{
    private const string Hidden = "[hidden]";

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
        line = Setting().Replace(line, "$1=" + Hidden);
        line = Link().Replace(line, Hidden);
        line = Fingerprint().Replace(line, Hidden);
        line = Identity().Replace(line, Hidden);
        line = BridgeName().Replace(line, Hidden);
        line = Address6().Replace(line, Hidden);
        line = Address4().Replace(line, Hidden);
        return Host().Replace(line, Hidden);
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

    [GeneratedRegex(@"\b(cert|url|fronts?|ice|broker|ampcache|sqsqueue|sqscreds|servername|password|pubkey|doh|dot)=(""[^""]*""|[^\s""']+)", RegexOptions.IgnoreCase)]
    private static partial Regex Setting();

    [GeneratedRegex(@"\b[a-z][a-z0-9+.-]*://[^\s""']+", RegexOptions.IgnoreCase)]
    private static partial Regex Link();

    /// <summary>With the nickname that can follow it.</summary>
    [GeneratedRegex(@"\$?(?<![0-9A-Fa-f])[0-9A-Fa-f]{40}(?![0-9A-Fa-f])([~=][A-Za-z0-9]{1,19})?")]
    private static partial Regex Fingerprint();

    /// <summary>The newer identity of a relay, 32 bytes in base64.</summary>
    [GeneratedRegex(@"(?<![A-Za-z0-9+/])[A-Za-z0-9+/]{43}(?![A-Za-z0-9+/])=?")]
    private static partial Regex Identity();

    [GeneratedRegex(@"(?<=bridge descriptor ')[^']+")]
    private static partial Regex BridgeName();

    /// <summary>A time has two colons, so three are needed or two side by side. Rust writes a::b, so nothing of a word.</summary>
    [GeneratedRegex(@"\[?(?<![\w:])(?!::1\b)([0-9A-Fa-f]{1,4}(:[0-9A-Fa-f]{1,4}){3,7}|([0-9A-Fa-f]{1,4}(:[0-9A-Fa-f]{1,4})*)?::([0-9A-Fa-f]{1,4}(:[0-9A-Fa-f]{1,4})*)?)(?![\w:])(\](:\d{1,5})?)?")]
    private static partial Regex Address6();

    /// <summary>Not this computer, and not a version of Tor such as 0.4.9.18.</summary>
    [GeneratedRegex(@"(?<![\d.])(?!127\.|0\.)\d{1,3}(\.\d{1,3}){3}(?![\d.]*\d)(:\d{1,5})?")]
    private static partial Regex Address4();

    /// <summary>A name with a port: the site that a program asked for, or a proxy.</summary>
    [GeneratedRegex(@"(?<![\w.-])[\w-]+(\.[\w-]+)*\.[a-z]{2,}:\d{1,5}\b", RegexOptions.IgnoreCase)]
    private static partial Regex Host();
}
