using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OnionHop.Tunnel;

/// <summary>
/// The messages as JSON, written out by the compiler: the helper is a native program without reflection. Strict means that
/// a missing, unknown or double field and a null where none belongs all make a message broken.
/// </summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Strict, Converters =
[
    typeof(EndPointAsText),
    typeof(EnumAsName<TrafficPath>),
    typeof(EnumAsName<MatchKind>),
    typeof(EnumAsName<SiteKind>),
    typeof(EnumAsName<StackKind>),
    typeof(EnumAsName<TunnelState>),
    typeof(EnumAsName<BlockState>),
    typeof(EnumAsName<TorOnlyState>),
    typeof(EnumAsName<CoreProblem>),
    typeof(EnumAsName<HelperProblem>),
])]
[JsonSerializable(typeof(HelperCommand))]
[JsonSerializable(typeof(HelperEvent))]
internal sealed partial class HelperJson : JsonSerializerContext;

/// <summary>.NET's own converter also takes any number, and "Direct, Blocked" for two values at once.</summary>
internal sealed class EnumAsName<T> : JsonConverter<T> where T : struct, Enum
{
    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var name = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
        return Enum.TryParse(name, out T value) && Enum.GetName(value) == name ? value : throw new JsonException($"Not a {typeof(T).Name}.");
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
        writer.WriteStringValue(Enum.GetName(value) ?? throw new JsonException($"Not a {typeof(T).Name}."));
}

internal sealed class EndPointAsText : JsonConverter<IPEndPoint>
{
    public override IPEndPoint Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        // Read back and compared, because .NET also takes an address without a port and "10.1:80".
        var text = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
        return text is not null && IPEndPoint.TryParse(text, out var address) && address.ToString() == text ? address : throw new JsonException("Not an address with a port.");
    }

    public override void Write(Utf8JsonWriter writer, IPEndPoint value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
}
