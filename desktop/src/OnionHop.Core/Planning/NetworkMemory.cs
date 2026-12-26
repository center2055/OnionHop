using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using OnionHop.Core.Bridges;
using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;

namespace OnionHop.Core.Planning;

/// <summary>What one network has shown so far.</summary>
internal sealed record NetworkPast(Transport? Worked, IReadOnlySet<Transport> Failed)
{
    public static NetworkPast None { get; } = new(null, ImmutableHashSet<Transport>.Empty);
}

internal sealed record MemoryEntry(string Network, Transport Transport, DateTimeOffset At);

internal sealed record RememberedCountry(string Code, DateTimeOffset At);

/// <summary>The content of networks.json.</summary>
internal sealed record NetworkMemoryText(MemoryEntry?[]? Worked = null, MemoryEntry?[]? Failed = null, RememberedCountry? Country = null);

/// <summary>
/// What worked and what failed in which network, and the last country that somebody named. Every change gives a new memory.
/// A network without a key cannot be told apart from others, so nothing is remembered for it.
/// </summary>
internal sealed class NetworkMemory
{
    private const int MostWorked = 64, MostFailed = 256;
    private static readonly TimeSpan WorkedCounts = TimeSpan.FromDays(14), FailedCounts = TimeSpan.FromHours(48), CountryCounts = TimeSpan.FromDays(30);

    private readonly ImmutableArray<MemoryEntry> _worked;
    private readonly ImmutableArray<MemoryEntry> _failed;
    private readonly RememberedCountry? _country;

    /// <summary>Of several entries about the same the newest one counts, and the oldest ones make room.</summary>
    private NetworkMemory(IEnumerable<MemoryEntry> worked, IEnumerable<MemoryEntry> failed, RememberedCountry? country)
    {
        _worked = [.. worked.OrderByDescending(entry => entry.At).DistinctBy(entry => entry.Network).Take(MostWorked)];
        _failed = [.. failed.OrderByDescending(entry => entry.At).DistinctBy(entry => (entry.Network, entry.Transport)).Take(MostFailed)];
        _country = country;
    }

    public static NetworkMemory Empty { get; } = new([], [], null);

    /// <summary>
    /// The name of a network here. The country is part of it because many routers have the same address. 3.x and the Android
    /// app write it in the same way, so what 3.x remembered goes on to count.
    /// </summary>
    public static string? KeyOf(string? country, NetworkKey? network) => network is null ? null : $"{country ?? "??"}/{network.Value}";

    public NetworkPast In(string? network, DateTimeOffset now)
    {
        var worked = _worked.FirstOrDefault(entry => entry.Network == network && IsFresh(entry.At, now, WorkedCounts))?.Transport;
        return new NetworkPast(worked, _failed
            .Where(entry => entry.Network == network && entry.Transport != worked && IsFresh(entry.At, now, FailedCounts))
            .Select(entry => entry.Transport).ToImmutableHashSet());
    }

    public string? CountryAt(DateTimeOffset now) => _country is not null && IsFresh(_country.At, now, CountryCounts) ? _country.Code : null;

    /// <summary>What is seen now replaces what was there, also an entry that a wrong clock has put into the future.</summary>
    public NetworkMemory WithSuccess(string? network, Transport transport, DateTimeOffset now) => network is null ? this
        : new NetworkMemory(_worked.Where(entry => entry.Network != network).Append(new(network, transport, now)), Without(_failed, network, transport), _country);

    /// <summary>
    /// Only a reason that comes from the network says something about it: a declined question or a missing file does not (#89).
    /// What had worked here and fails now is forgotten, or it would lead again the next time (#98).
    /// </summary>
    public NetworkMemory WithFailure(string? network, Transport transport, ReasonCode reason, DateTimeOffset now) =>
        network is null || !ReasonTable.Of(reason).Remember ? this
            : new NetworkMemory(Without(_worked, network, transport), Without(_failed, network, transport).Append(new(network, transport, now)), _country);

    /// <summary>Only for a country that the user named. A guess must not become the reason for the next guess.</summary>
    public NetworkMemory WithCountry(string? country, DateTimeOffset now) =>
        CountryTable.CodeOf(country) is { } code ? new NetworkMemory(_worked, _failed, new(code, now)) : this;

    public string ToJson() => JsonSerializer.Serialize(new NetworkMemoryText([.. _worked], [.. _failed], _country), PlanningJson.Default.NetworkMemoryText);

    /// <summary>Null if the text is damaged.</summary>
    public static NetworkMemory? Parse(string json) => Read(json, PlanningJson.Default.NetworkMemoryText) is { } text
        ? new NetworkMemory((text.Worked ?? []).OfType<MemoryEntry>(), (text.Failed ?? []).OfType<MemoryEntry>(), text.Country)
        : null;

    /// <summary>
    /// Adds what 3.x remembered in its three files. What is newer here stays, so it does no harm to do this twice. A file
    /// that is missing (null) or damaged adds nothing. 3.x named most networks after an address that it had asked a server
    /// for. V4 does not ask, so only the networks named after their router can be found again.
    /// </summary>
    public NetworkMemory WithOldVersion(string? winners, string? failures, string? country)
    {
        ImmutableArray<MemoryEntry> failed =
        [
            .. _failed,
            .. from entry in Read(failures, PlanningJson.Default.DictionaryStringDateTimeOffset) ?? []
               let end = entry.Key.LastIndexOf('|')
               where end > 0
               let old = Old(entry.Key[..end], entry.Key[(end + 1)..], entry.Value)
               where old is not null
               select old,
        ];
        var worked =
            from entry in Read(winners, PlanningJson.Default.DictionaryStringOldWinner) ?? []
            where entry.Value is not null
            let old = Old(entry.Key, entry.Value.Transport, entry.Value.SucceededUtc)
            where old is not null && !failed.Any(later => (later.Network, later.Transport) == (old.Network, old.Transport) && later.At > old.At)
            select old;
        var place = Read(country, PlanningJson.Default.OldCountry);
        var isNewer = place is not null && (_country is null || place.DetectedUtc > _country.At);
        var memory = new NetworkMemory(_worked.Concat(worked), failed, _country);
        return isNewer ? memory.WithCountry(place!.Country, place.DetectedUtc) : memory;
    }

    private static MemoryEntry? Old(string network, string transport, DateTimeOffset at) =>
        network.Contains("/gw:", StringComparison.Ordinal) && KindOf(transport) is { } kind ? new(network, kind, at) : null;

    /// <summary>The names of 3.x. It also had kinds that V4 does not have.</summary>
    private static Transport? KindOf(string name) => name.ToLowerInvariant() switch
    {
        "direct" => Transport.Direct,
        "obfs4" => Transport.Obfs4,
        "webtunnel" => Transport.WebTunnel,
        "snowflake" => Transport.Snowflake,
        "meek" or "meek-azure" or "meek_lite" => Transport.Meek,
        "vanilla" => Transport.Plain,
        _ => null,
    };

    private static T? Read<T>(string? json, JsonTypeInfo<T> type) where T : class
    {
        try
        {
            return json is null ? null : JsonSerializer.Deserialize(json, type);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static IEnumerable<MemoryEntry> Without(IEnumerable<MemoryEntry> entries, string network, Transport transport) =>
        entries.Where(entry => entry.Network != network || entry.Transport != transport);

    /// <summary>An entry from the future was written while the clock was wrong. It would never grow old.</summary>
    private static bool IsFresh(DateTimeOffset at, DateTimeOffset now, TimeSpan counts) => at <= now && now - at <= counts;
}
