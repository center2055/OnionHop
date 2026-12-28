using System.Buffers;
using System.Text;
using System.Text.Json;
using OnionHop.Core;
using OnionHop.Core.Connecting;

namespace OnionHop.Cli;

/// <summary>The four words of 3.13 for the state. Scripts compare them.</summary>
internal static class StatusWords
{
    public static string Of(ConnectionState state) => state switch
    {
        ConnectionState.Connected => "Connected",
        ConnectionState.Off or ConnectionState.Failed => "Disconnected",
        ConnectionState.Disconnecting => "Disconnecting...",
        _ => "Connecting...",
    };
}

/// <summary>One line of JSON for scripts.</summary>
internal static class JsonReport
{
    /// <summary>A snapshot. The first five fields are those of 3.13.</summary>
    public static string Line(Snapshot now)
    {
        var connected = now.State as ConnectionState.Connected;
        var reason = now.State switch
        {
            ConnectionState.Failed failed => failed.Report.Main,
            ConnectionState.Reconnecting again => again.Cause,
            _ => null,
        };

        return Written(json =>
        {
            json.WriteBoolean(Contracts.JsonFields.Connected, connected is not null);
            json.WriteString(Contracts.JsonFields.Status, StatusWords.Of(now.State));
            json.WriteString(Contracts.JsonFields.ExitAddress, connected?.Exit?.Address.ToString() ?? "--");
            json.WriteNumber(Contracts.JsonFields.SocksPort, now.Ports?.Socks ?? Contracts.LocalPorts.Socks);
            json.WriteBoolean(Contracts.JsonFields.SharedWithNetwork, connected is not null && now.Ports?.Shared is { IsDefaultOrEmpty: false });
            json.WriteString(Contracts.JsonFields.Reason, reason?.Code.ToString());
        });
    }

    /// <summary>What a test of bridges has shown, with the fields of 3.13.</summary>
    public static string Scan(string kind, int scanned, int reachable) => Written(json =>
    {
        json.WriteString(Contracts.JsonFields.BridgeType, kind);
        json.WriteNumber(Contracts.JsonFields.Scanned, scanned);
        json.WriteNumber(Contracts.JsonFields.Reachable, reachable);
    });

    private static string Written(Action<Utf8JsonWriter> write)
    {
        var bytes = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(bytes))
        {
            json.WriteStartObject();
            write(json);
            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(bytes.WrittenSpan);
    }
}
