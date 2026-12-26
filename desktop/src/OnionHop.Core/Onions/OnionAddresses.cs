using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OnionHop.Core.Onions;

/// <summary>
/// Something on this computer or at home that others reach under an .onion address, without a port in the router (#77).
/// </summary>
/// <param name="Id">Never changes. The key is kept under this name.</param>
/// <param name="Name">Given by the user.</param>
/// <param name="Port">The port that belongs to the address.</param>
/// <param name="TargetHost">Where the visitors are sent.</param>
/// <param name="TargetPort">The port there.</param>
/// <param name="Address">Without ".onion". Empty until Tor has made one.</param>
/// <param name="IsOn">Whether it can be reached while there is a connection.</param>
public sealed record OnionAddress(string Id, string Name, int Port, string TargetHost, int TargetPort, string Address = "", bool IsOn = true)
{
    /// <summary>The key as Tor gives it. Whoever has it has the address. Null: Tor makes a new one, and with it a new address.</summary>
    [JsonIgnore]
    public string? Key { get; init; }

    public override string ToString() => "Onion address";
}

public sealed class OnionAddresses(ImmutableArray<OnionAddress> all) : IEquatable<OnionAddresses>
{
    public static OnionAddresses Empty { get; } = new([]);

    public ImmutableArray<OnionAddress> All { get; } = all;

    /// <summary>Puts new ones at the end and leaves all others as they are.</summary>
    public OnionAddresses Add(IEnumerable<OnionAddress> addresses)
    {
        var known = All.Select(address => address.Id).ToHashSet();
        return new OnionAddresses([.. All, .. addresses.Where(address => known.Add(address.Id))]);
    }

    /// <summary>Without the keys. Null: the text is damaged.</summary>
    internal static OnionAddresses? FromJson(string json)
    {
        try
        {
            var file = JsonSerializer.Deserialize(json, OnionJson.Default.OnionFile);
            if (file is null || file.Addresses.IsDefault || file.Addresses.Any(address => address is null)) return null;

            // Somebody who copies an entry by hand forgets its id. Two with the same one would share a key.
            return Empty.Add(file.Addresses);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal string ToJson() => JsonSerializer.Serialize(new OnionFile(All), OnionJson.Default.OnionFile) + "\n";

    public bool Equals(OnionAddresses? other) => other is not null && All.SequenceEqual(other.All);

    public override bool Equals(object? obj) => Equals(obj as OnionAddresses);

    public override int GetHashCode() => All.Length;
}

/// <summary>The content of onion-addresses.json. The keys are not in it.</summary>
internal sealed record OnionFile(ImmutableArray<OnionAddress> Addresses, int SchemaVersion = 1);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true, WriteIndented = true, NewLine = "\n")]
[JsonSerializable(typeof(OnionFile))]
internal sealed partial class OnionJson : JsonSerializerContext;
