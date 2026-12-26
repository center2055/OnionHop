using System.Collections.Immutable;
using System.Text.Json;

namespace OnionHop.Core.Bridges.Supply;

/// <summary>Bridges as they came, and when that was.</summary>
internal sealed record SavedList(DateTimeOffset At, ImmutableArray<string> Lines)
{
    public static SavedList Of(IEnumerable<BridgeLine> bridges, DateTimeOffset now) => new(now, [.. bridges.Select(bridge => bridge.Raw)]);

    /// <summary>Checked again, because the file can be changed by everybody.</summary>
    public ImmutableArray<BridgeLine> Read() => BridgeList.Read(string.Join('\n', Lines));
}

/// <summary>Tor's map of the countries, exactly as it came.</summary>
internal sealed record SavedMap(DateTimeOffset At, string Text);

/// <summary>What the bridge service of Tor gave for one country. Null: it was asked without one.</summary>
internal sealed record SavedAnswer(string? Country, SavedList List);

/// <summary>
/// What was fetched since this version was made: a copy beside the settings, which can be deleted at any time. Every part
/// has its own date, and only a part that really came gets a new one. In 3.x a list counted as new after a cleaning (3.11).
/// </summary>
/// <param name="RenewedAt">When everything was renewed through Tor. A failed renewal does not change it.</param>
/// <param name="Obfs4">The tested public ones.</param>
/// <param name="WebTunnel">The tested public ones.</param>
/// <param name="Plain">The tested public ones.</param>
/// <param name="BuiltIn">Those that Tor Browser has built in now.</param>
/// <param name="Map">What works in which country.</param>
/// <param name="FromTor">For the country of the user.</param>
/// <param name="SchemaVersion">For later versions.</param>
internal sealed record SavedLists(
    DateTimeOffset? RenewedAt = null,
    SavedList? Obfs4 = null,
    SavedList? WebTunnel = null,
    SavedList? Plain = null,
    SavedList? BuiltIn = null,
    SavedMap? Map = null,
    SavedAnswer? FromTor = null,
    int SchemaVersion = 1)
{
    public const string FileName = "public-bridges.json";

    public static SavedLists Empty { get; } = new();

    public SavedList? ListOf(Transport kind) => kind switch
    {
        Transport.Obfs4 => Obfs4,
        Transport.WebTunnel => WebTunnel,
        Transport.Plain => Plain,
        _ => null,
    };

    public SavedLists With(Transport kind, SavedList list) => kind switch
    {
        Transport.Obfs4 => this with { Obfs4 = list },
        Transport.WebTunnel => this with { WebTunnel = list },
        Transport.Plain => this with { Plain = list },
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "There is no public list of this kind."),
    };

    /// <summary>Null: the text is damaged.</summary>
    public static SavedLists? FromJson(string json)
    {
        try
        {
            var saved = JsonSerializer.Deserialize(json, SupplyJson.Default.SavedLists);
            SavedList?[] lists = [saved?.Obfs4, saved?.WebTunnel, saved?.Plain, saved?.BuiltIn, saved?.FromTor?.List];
            return lists.Any(list => list?.Lines.IsDefault == true) ? null : saved;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public string ToJson() => JsonSerializer.Serialize(this, SupplyJson.Default.SavedLists) + "\n";

    // The lists in it are not equal by themselves when they hold the same.
    public bool Equals(SavedLists? other) => other is not null && ToJson() == other.ToJson();

    public override int GetHashCode() => HashCode.Combine(RenewedAt, Obfs4?.At, WebTunnel?.At, Plain?.At, BuiltIn?.At, Map?.At, FromTor?.List.At);
}
