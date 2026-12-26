using System.Text.Json;
using System.Text.Json.Serialization;
using OnionHop.Core.Bridges;

namespace OnionHop.Core.Planning;

/// <summary>Everything that this folder reads and writes as JSON.</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true,
    WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, Converters = [typeof(TransportAsName)])]
[JsonSerializable(typeof(CountryRow[]))]
[JsonSerializable(typeof(Dictionary<string, MapCountry>))]
[JsonSerializable(typeof(NetworkMemoryText))]
[JsonSerializable(typeof(Dictionary<string, OldWinner>))]
[JsonSerializable(typeof(Dictionary<string, DateTimeOffset>))]
[JsonSerializable(typeof(OldCountry))]
internal sealed partial class PlanningJson : JsonSerializerContext;

/// <summary>One entry of countries.json.</summary>
internal sealed record CountryRow(string Code, string Risk, string[] Order, string[] TimeZones, string[] WindowsTimeZones);

/// <summary>Tor's circumvention-map.json.</summary>
internal sealed record MapCountry(MapSetting?[]? Settings = null);

internal sealed record MapSetting(MapBridges Bridges);

internal sealed record MapBridges(string Type, [property: JsonPropertyName("bridge_strings")] string[]? Lines = null);

/// <summary>smartconnect-memory.json of 3.x, one for each network.</summary>
internal sealed record OldWinner(string Transport, DateTimeOffset SucceededUtc);

/// <summary>smartconnect-country.json of 3.x.</summary>
internal sealed record OldCountry(string Country, DateTimeOffset DetectedUtc);

/// <summary>A number would change its meaning with every new kind.</summary>
internal sealed class TransportAsName() : JsonStringEnumConverter<Transport>(JsonNamingPolicy.CamelCase, allowIntegerValues: false);
