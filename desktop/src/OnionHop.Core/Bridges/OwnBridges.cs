using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OnionHop.Core.Bridges;

/// <summary>What became of the last test: whether the bridge itself answered, and how fast.</summary>
public sealed record LastTest(DateTimeOffset At, bool Worked, int? Milliseconds = null);

/// <summary>
/// One line that the user has added. A line that cannot be used stays too, so that they see it and can mend it.
/// </summary>
/// <param name="Text">The checked line, or what was pasted if it is no bridge.</param>
/// <param name="IsOn">Whether it is used when own bridges are chosen.</param>
/// <param name="Name">Given by the user.</param>
/// <param name="Test">Null: never tested.</param>
public sealed record OwnBridge(string Text, bool IsOn = true, string Name = "", LastTest? Test = null)
{
    /// <summary>What a newer version has written here.</summary>
    [JsonExtensionData, JsonInclude]
    internal Dictionary<string, JsonElement>? Others { get; set; }

    // Not to be changed in a copy, because the check belongs to it.
    public string Text { get; } = Text;

    [JsonIgnore]
    public BridgeCheck Check { get; } = BridgeValidator.Check(Text, 1);

    [JsonIgnore]
    public BridgeLine? Line => (Check as BridgeCheck.Valid)?.Line;

    /// <summary>Two entries with the same identity are the same bridge.</summary>
    [JsonIgnore]
    public string Identity => Line?.Identity ?? Text;

    public override string ToString() => "Own bridge";
}

/// <summary>One entry of a pasted text.</summary>
/// <param name="Number">Of the line it stands in, counted from 1.</param>
/// <param name="Bridge">What would be added.</param>
/// <param name="Problem">Why it cannot be used. Null: it can.</param>
public sealed record PastedBridge(int Number, OwnBridge Bridge, BridgeProblem? Problem);

/// <summary>The user's own bridges in the order in which Tor gets them. Every change gives a new list.</summary>
public sealed class OwnBridges : IEquatable<OwnBridges>
{
    private readonly FileText _file;

    private OwnBridges(FileText file) => _file = file;

    public static OwnBridges Empty { get; } = new(new FileText([]));

    public ImmutableArray<OwnBridge> All => _file.Bridges;

    /// <summary>What a connection gets.</summary>
    public ImmutableArray<BridgeLine> Usable => [.. All.Where(bridge => bridge.IsOn).Select(bridge => bridge.Line).OfType<BridgeLine>()];

    /// <summary>
    /// Everything somebody pastes, also the lines that cannot be used. A sign for a comment in front of a bridge is how 3.x
    /// wrote that it is switched off.
    /// </summary>
    public static ImmutableArray<OwnBridge> Read(string text) => [.. ReadLines(text).Select(line => line.Bridge)];

    /// <summary>The same with what is wrong in which line, for somebody who can still mend it.</summary>
    public static ImmutableArray<PastedBridge> ReadLines(string text)
    {
        var used = BridgeText.Read(text).Zip(BridgeText.Split(text), (check, line) => new PastedBridge(line.Number, BridgeIn(check, line.Text), (check as BridgeCheck.Invalid)?.Problem))
            .DistinctBy(line => line.Bridge.Identity).ToList();
        var switchedOff =
            from line in text.ReplaceLineEndings("\n").Split('\n').Index()
            where line.Item.TrimStart().StartsWith('#')
            from bridge in BridgeList.Read(line.Item.TrimStart(' ', '\t', '#'))
            select new PastedBridge(line.Index + 1, new OwnBridge(bridge.Raw, IsOn: false), Problem: null);
        return [.. used.Concat(switchedOff.ExceptBy(used.Select(line => line.Bridge.Identity), line => line.Bridge.Identity)).OrderBy(line => line.Number)];
    }

    /// <summary>Puts new ones at the end and leaves all others as they are (#70).</summary>
    public OwnBridges Add(IEnumerable<OwnBridge> bridges)
    {
        var known = All.Select(bridge => bridge.Identity).ToHashSet();
        return With([.. All, .. bridges.Where(bridge => known.Add(bridge.Identity))]);
    }

    public OwnBridges Change(string identity, Func<OwnBridge, OwnBridge> change) =>
        With([.. All.Select(bridge => bridge.Identity == identity ? change(bridge) : bridge)]);

    /// <param name="tests">By the identity of the bridge. A bridge without one keeps what it has.</param>
    public OwnBridges WithTests(IReadOnlyDictionary<string, LastTest> tests) =>
        With(All.Select(bridge => tests.TryGetValue(bridge.Identity, out var test) ? bridge with { Test = test } : bridge));

    public OwnBridges Remove(string identity) => With(All.RemoveAll(bridge => bridge.Identity == identity));

    /// <param name="identity">The bridge to move.</param>
    /// <param name="place">Counted from 0. The end if there are fewer.</param>
    public OwnBridges Move(string identity, int place) => All.FirstOrDefault(bridge => bridge.Identity == identity) is { } moved
        ? With(All.Remove(moved).Insert(Math.Clamp(place, 0, All.Length - 1), moved))
        : this;

    /// <summary>These and no others, each of them once.</summary>
    public OwnBridges With(IEnumerable<OwnBridge> bridges) => new(_file with { Bridges = [.. bridges.DistinctBy(bridge => bridge.Identity)] });

    /// <summary>Null: the text is damaged.</summary>
    internal static OwnBridges? FromJson(string json)
    {
        try
        {
            var file = JsonSerializer.Deserialize(json, OwnBridgesJson.Default.FileText);
            return file is null || file.Bridges.IsDefault || file.Bridges.Any(bridge => bridge is null) ? null : new OwnBridges(file);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal string ToJson() => JsonSerializer.Serialize(_file, OwnBridgesJson.Default.FileText) + "\n";

    public bool Equals(OwnBridges? other) => other is not null && ToJson() == other.ToJson();

    public override bool Equals(object? obj) => Equals(obj as OwnBridges);

    public override int GetHashCode() => All.Length;

    /// <summary>Half of a torn line can look like a whole bridge when it stands alone, so it is not switched on.</summary>
    private static OwnBridge BridgeIn(BridgeCheck check, string text) =>
        check is BridgeCheck.Valid { Line.Raw: var raw } ? new OwnBridge(raw) : new OwnBridge(text) is { Line: null } unusable ? unusable : new OwnBridge(text, IsOn: false);

    /// <summary>The content of bridges.json.</summary>
    internal sealed record FileText(ImmutableArray<OwnBridge> Bridges, int SchemaVersion = 1)
    {
        [JsonExtensionData, JsonInclude]
        internal Dictionary<string, JsonElement>? Others { get; set; }
    }
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true,
    WriteIndented = true, NewLine = "\n", DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(OwnBridges.FileText))]
internal sealed partial class OwnBridgesJson : JsonSerializerContext;
