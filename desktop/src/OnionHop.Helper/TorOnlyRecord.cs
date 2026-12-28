using System.Text.Json;
using System.Text.Json.Serialization;

namespace OnionHop.Helper;

/// <summary>
/// What Tor-only mode has changed, in the file of 3.12 (#94). 3.13 has to be able to read it: otherwise it would never switch
/// the rules of the others on again. New fields may only be added.
/// </summary>
internal sealed record TorOnlyRecord(
    DateTimeOffset? EnabledUtc,
    // By the name of the network, see FirewallRules.
    IReadOnlyDictionary<string, string> OutboundActions,
    IReadOnlyList<string> DisabledRules,
    // Null: 3.x, which does not write it. The setup of a preview leaves such a mode as it is.
    string? EnabledBy = null)
{
    public const string Us = "OnionHop 4";

    public string ToText() => JsonSerializer.Serialize(this, TorOnlyJson.Default.TorOnlyRecord);

    /// <summary>Null: it is no such text.</summary>
    public static TorOnlyRecord? Read(string? text)
    {
        try
        {
            var record = text is null ? null : JsonSerializer.Deserialize(text, TorOnlyJson.Default.TorOnlyRecord);

            // Of a file with holes the rest still counts.
            return record is null ? null : record with { OutboundActions = record.OutboundActions ?? new Dictionary<string, string>(), DisabledRules = record.DisabledRules ?? [] };
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(TorOnlyRecord))]
internal sealed partial class TorOnlyJson : JsonSerializerContext;
