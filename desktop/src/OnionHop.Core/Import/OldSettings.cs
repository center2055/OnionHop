using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using OnionHop.Core.Runtime;
using OnionHop.Core.Storage;

namespace OnionHop.Core.Import;

/// <summary>What an old value means here.</summary>
/// <param name="Text">In the words of our setting.</param>
/// <param name="Changed">Why it is something else than in the old file. Null: it is the same.</param>
/// <param name="More">What else the user should know.</param>
internal sealed record OldValue(string Text, ImportReason? Changed = null, ImmutableArray<ImportRow> More = default)
{
    public static implicit operator OldValue?(string? text) => text is null ? null : new OldValue(text);
}

/// <summary>
/// Reads the values in settings.json of 3.x. It never writes, and one damaged value does not cost the others.
/// </summary>
/// <param name="values">By name. 3.x did not care about upper and lower case, so this does not either.</param>
/// <param name="system">The system decided what some of the values mean.</param>
/// <param name="secrets">Opens the password.</param>
/// <param name="installed">File names of the programs on this computer.</param>
internal sealed class OldSettings(
    ImmutableDictionary<string, JsonElement> values, SystemKind system, ISecretProtection secrets, IReadOnlyCollection<string> installed)
{
    private readonly HashSet<string> _asked = new(StringComparer.OrdinalIgnoreCase);
    private readonly SortedSet<string> _unreadable = new(StringComparer.Ordinal);

    public SystemKind System { get; } = system;

    public IReadOnlyCollection<string> Installed { get; } = installed;

    /// <summary>All names that somebody has read, so that a test finds the forgotten ones.</summary>
    public IReadOnlyCollection<string> Asked => _asked;

    public IReadOnlyCollection<string> Unreadable => _unreadable;

    /// <summary>Null: the file is damaged.</summary>
    public static ImmutableDictionary<string, JsonElement>? Parse(string json)
    {
        try
        {
            using var file = JsonDocument.Parse(json);
            var values = ImmutableDictionary.CreateBuilder<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in file.RootElement.EnumerateObject()) values[entry.Name] = entry.Value.Clone();
            return values.ToImmutable();
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException) // The second one: no object.
        {
            return null;
        }
    }

    /// <summary>Null: not there or empty.</summary>
    public string? Text(string name) => Find(name) switch
    {
        null => null,
        { ValueKind: JsonValueKind.String or JsonValueKind.Number } value when TextOf(value) is { } text => text.Length > 0 ? text : null,
        _ => Damaged<string>(name),
    };

    public bool? Flag(string name) => Find(name) switch
    {
        null => null,
        { ValueKind: JsonValueKind.True } => true,
        { ValueKind: JsonValueKind.False } => false,
        _ => Damaged<bool?>(name),
    };

    public int? Number(string name)
    {
        if (Text(name) is not { } text) return null;
        return int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) ? number : Damaged<int?>(name);
    }

    /// <summary>In the words of a switch here.</summary>
    public string? Switch(string name, bool isOpposite = false) => Flag(name) is { } flag ? flag != isOpposite ? "on" : "off" : null;

    /// <summary>Whether the value that belongs to this mark was saved by a version that asked the user.</summary>
    public bool HasMark(string name) => Number(name) >= 1;

    /// <summary>Opens a value that 3.x may have encrypted. Null: nothing there, or it cannot be opened any more.</summary>
    public string? Secret(string name) => Text(name) is { } stored ? secrets.Unprotect(stored) ?? Damaged<string>(name) : null;

    /// <summary>Whatever stands there, for the report. It does not count as asked for.</summary>
    public string Raw(string name) => values.TryGetValue(name, out var value) ? TextOf(value) ?? "" : "";

    /// <summary>Null: only half of a sign (such as "\ud800"), which JSON allows and no text can have.</summary>
    private static string? TextOf(JsonElement value)
    {
        try
        {
            return value.ToString().Trim();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private JsonElement? Find(string name)
    {
        _asked.Add(name);
        return values.TryGetValue(name, out var value) && value.ValueKind != JsonValueKind.Null ? value : null;
    }

    private T? Damaged<T>(string name)
    {
        _unreadable.Add(name);
        return default;
    }
}
