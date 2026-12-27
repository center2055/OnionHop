using System.Collections.Immutable;
using System.Globalization;
using OnionHop.Core.Connecting;

namespace OnionHop.Core.TorControl;

/// <summary>Asks Tor about single relays.</summary>
internal sealed class RelayFacts(ControlConnection control, TimeProvider time)
{
    /// <summary>Whatever Tor does not know is null.</summary>
    public async Task<RelayHop> FindAsync(string fingerprint, CancellationToken cancel)
    {
        var unknown = new RelayHop(null, null) { Fingerprint = fingerprint };
        if (await EntryAsync(fingerprint, cancel).ConfigureAwait(false) is not { } entry) return unknown;
        // r <name> <identity> <digest> <day> <time> <address> <port> <directory port>
        if (Line(entry, 'r') is not [_, var name, _, _, _, _, var address, ..]) return unknown;

        var key = $"ip-to-country/{address}";
        var answer = await control.AskAsync($"GETINFO {key}", cancel).ConfigureAwait(false);
        var country = answer.IsOk ? answer.Value(key) : null;
        return unknown with { Name = name, Country = country is { Length: 2 } && country != "??" ? country.ToUpperInvariant() : null };
    }

    /// <summary>
    /// Why a relay that the user has chosen cannot do its part. With one that is gone Tor waits forever without a word.
    /// Null: it can, or Tor has no fresh list yet.
    /// </summary>
    public async Task<Reason?> WhyNotAsync(RelayPin? pin, bool asExit, CancellationToken cancel)
    {
        if (pin is not RelayPin.Relay relay || !await HasFreshListAsync(cancel).ConfigureAwait(false)) return null;

        var code = asExit ? ReasonCode.PinnedExitUnavailable : ReasonCode.PinnedFirstRelayUnavailable;
        if (await EntryAsync(relay.Fingerprint.TrimStart('$'), cancel).ConfigureAwait(false) is not { } entry) return new Reason(code, "It is not in the list of relays");

        var flags = Line(entry, 's');
        return flags.Contains(asExit ? "Exit" : "Guard") && !(asExit && flags.Contains("BadExit")) ? null : new Reason(code, "The network does not use it for that");
    }

    /// <summary>An old list may lack a relay that is there.</summary>
    private async Task<bool> HasFreshListAsync(CancellationToken cancel)
    {
        const string key = "consensus/valid-until";
        var answer = await control.AskAsync($"GETINFO {key}", cancel).ConfigureAwait(false);
        return DateTimeOffset.TryParse(answer.Value(key)?.Trim('"'), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var end) && end > time.GetUtcNow();
    }

    /// <summary>The entry in the list of relays. Asked alone, because one unknown key makes the whole answer an error.</summary>
    private async Task<string?> EntryAsync(string fingerprint, CancellationToken cancel)
    {
        var key = $"ns/id/{fingerprint}";
        var answer = await control.AskAsync($"GETINFO {key}", cancel).ConfigureAwait(false);
        return answer.IsOk && answer.Value(key) is { Length: > 0 } entry ? entry : null;
    }

    private static ImmutableArray<string> Line(string entry, char kind) =>
        [.. entry.Split('\n').FirstOrDefault(line => line.StartsWith($"{kind} ", StringComparison.Ordinal), "").Split(' ', StringSplitOptions.RemoveEmptyEntries)];
}
