using System.Collections.Immutable;
using System.Globalization;
using OnionHop.Core.Connecting;
using OnionHop.Core.Relays;

namespace OnionHop.Core.TorControl;

/// <summary>Asks Tor about relays.</summary>
internal sealed class RelayFacts(ControlConnection control, TimeProvider time)
{
    /// <summary>The whole list has some megabytes.</summary>
    private static readonly TimeSpan TimeForTheList = TimeSpan.FromSeconds(30);

    /// <summary>So many addresses in one question. Each alone would take thousands of them.</summary>
    private const int AddressesAtOnce = 200;

    /// <summary>All relays that a user can choose. Null: Tor has no list yet, or does not know where its relays are.</summary>
    public async Task<RelayList?> ReadAllAsync(CancellationToken cancel)
    {
        const string key = "ns/all";
        if (await ListTimeAsync("valid-after", cancel).ConfigureAwait(false) is not { } asOf) return null;
        var answer = await control.AskAsync($"GETINFO {key}", TimeForTheList, cancel).ConfigureAwait(false);
        if (!answer.IsOk || answer.Value(key) is not { } list) return null;

        var relays = ImmutableArray.CreateBuilder<Relay>();
        foreach (var some in ListedRelay.ReadAll(list).Chunk(AddressesAtOnce))
        {
            var countries = await control.AskAsync($"GETINFO {string.Join(' ', some.Select(relay => CountryKey(relay.Address)).Distinct())}", cancel).ConfigureAwait(false);
            if (!countries.IsOk) return null;

            // Nobody could choose the country of a relay that is nowhere, so it is left out.
            relays.AddRange(
                from relay in some
                let country = CountryIn(countries, relay.Address)
                where country is not null
                select new Relay(relay.Fingerprint, relay.Name, country, relay.Speed, relay.CanBeExit, relay.CanBeFirst));
        }

        return relays.Count == 0 ? null : new RelayList(asOf, relays.ToImmutable());
    }

    /// <summary>Whatever Tor does not know is null.</summary>
    public async Task<RelayHop> FindAsync(string fingerprint, CancellationToken cancel)
    {
        var unknown = new RelayHop(null, null) { Fingerprint = fingerprint };
        if (await EntryAsync(fingerprint, cancel).ConfigureAwait(false) is not { } entry) return unknown;
        // r <name> <identity> <digest> <day> <time> <address> <port> <directory port>
        if (Line(entry, 'r') is not [_, var name, _, _, _, _, var address, ..]) return unknown;

        var answer = await control.AskAsync($"GETINFO {CountryKey(address)}", cancel).ConfigureAwait(false);
        return unknown with { Name = name, Country = answer.IsOk ? CountryIn(answer, address) : null };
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
    private async Task<bool> HasFreshListAsync(CancellationToken cancel) => await ListTimeAsync("valid-until", cancel).ConfigureAwait(false) > time.GetUtcNow();

    private async Task<DateTimeOffset?> ListTimeAsync(string which, CancellationToken cancel)
    {
        var key = $"consensus/{which}";
        var answer = await control.AskAsync($"GETINFO {key}", cancel).ConfigureAwait(false);
        return DateTimeOffset.TryParse(answer.Value(key)?.Trim('"'), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var found) ? found : null;
    }

    private static string CountryKey(string address) => $"ip-to-country/{address}";

    /// <summary>Two capital letters. Null: Tor does not know it.</summary>
    private static string? CountryIn(ControlReply answer, string address) =>
        answer.Value(CountryKey(address)) is { Length: 2 } country && country.All(char.IsAsciiLetter) ? country.ToUpperInvariant() : null;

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
