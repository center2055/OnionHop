using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FakeTor.Scripts;

/// <summary>A place that can be reached through FakeTor. Everything that has no TorSite is refused.</summary>
/// <param name="Host">Name or address as the app asks for it.</param>
public sealed record TorSite(string Host)
{
    /// <summary>Only this port, or every port if it is null.</summary>
    public int? Port { get; init; }

    /// <summary>The test server on this computer that answers in place of the real one. Without it only RESOLVE works.</summary>
    [JsonConverter(typeof(EndPointText))]
    public IPEndPoint? Server { get; init; }

    /// <summary>The address that the exit finds for the name.</summary>
    public string Address { get; init; } = "192.0.2.80";

    /// <summary>Tor's reason why it does not work, for example TIMEOUT, RESOLVEFAILED or EXITPOLICY.</summary>
    public string? Fails { get; init; }

    /// <summary>Time until the site answers or fails.</summary>
    public TimeSpan Delay { get; init; }

    public int? BytesPerSecond { get; init; }

    /// <summary>Says "connected" and then never passes on a byte.</summary>
    public bool HangsAfterConnect { get; init; }

    /// <summary>Cuts the connection after so many bytes of the answer.</summary>
    public long? ClosesAfterBytes { get; init; }

    internal bool IsNamed(string host) => Host.Equals(host, StringComparison.OrdinalIgnoreCase);

    internal bool Fits(string host, int port) => IsNamed(host) && (Port is null || Port == port);

    private sealed class EndPointText : JsonConverter<IPEndPoint>
    {
        public override IPEndPoint Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            IPEndPoint.Parse(reader.GetString()!);

        public override void Write(Utf8JsonWriter writer, IPEndPoint value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString());
    }
}
