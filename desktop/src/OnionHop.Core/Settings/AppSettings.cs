using System.Buffers;
using System.Collections.Immutable;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using OnionHop.Core.Runtime;

namespace OnionHop.Core.Settings;

/// <summary>
/// What the user has chosen. It holds only what differs from the default, as text, and never changes: every change gives a
/// new one.
/// </summary>
public sealed class AppSettings : IEquatable<AppSettings>
{
    private const string VersionName = "schemaVersion";
    private const string Version = "1";
    private const string V3ImportName = "importedFromV3";
    private const string AnsweredName = "answeredFirstQuestions";

    private static readonly JsonDocumentOptions Tolerant = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };
    private static readonly JsonWriterOptions Readable = new() { Indented = true, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly SystemKind _system;
    private readonly ImmutableSortedDictionary<string, string> _values;

    // Raw JSON of names that this version does not know, or whose value it cannot read. A newer version may have written them.
    private readonly ImmutableSortedDictionary<string, string> _others;

    private AppSettings(SystemKind system, ImmutableSortedDictionary<string, string> values, ImmutableSortedDictionary<string, string> others)
    {
        _system = system;
        _values = values;
        _others = others;
    }

    /// <summary>Whether somebody has looked for the settings of 3.x, so that it happens by itself only once.</summary>
    public bool HasV3Import => _others.ContainsKey(V3ImportName);

    /// <summary>Whether a new user has connected or did not want the questions. Until then they come at every start.</summary>
    public bool HasAnswered => _others.ContainsKey(AnsweredName);

    public static AppSettings New(SystemKind system)
    {
        var empty = ImmutableSortedDictionary.Create<string, string>(StringComparer.Ordinal);
        return new AppSettings(system, empty, empty.Add(VersionName, Version));
    }

    public T Get<T>(Setting<T> setting) => _values.TryGetValue(setting.Key, out var text) ? setting.Read(text) : setting.DefaultOn(_system);

    public string TextOf(Setting setting) => _values.GetValueOrDefault(setting.Key) ?? setting.DefaultTextOn(_system);

    /// <summary>Whether it differs from the default.</summary>
    public bool IsChanged(Setting setting) => _values.ContainsKey(setting.Key);

    /// <exception cref="ArgumentException">The value is outside the limits of the setting.</exception>
    public AppSettings With<T>(Setting<T> setting, T value) =>
        WithText(setting, setting.Write(value)) ?? throw new ArgumentException($"{setting.Key} does not allow this value.");

    /// <summary>For what somebody has typed. Null: the setting has no such value.</summary>
    public AppSettings? WithText(Setting setting, string text) => setting.Sort(text) is { Good: { } good, Bad.IsEmpty: true } ? WithGood(setting, good) : null;

    public AppSettings WithDefault(Setting setting) => WithGood(setting, setting.DefaultTextOn(_system));

    /// <summary>Everything back to the default, without exception. Own bridges are no setting and stay.</summary>
    public AppSettings WithDefaults() => new(_system, _values.Clear(), _others);

    public AppSettings WithAnswered() => new(_system, _values, _others.SetItem(AnsweredName, "true"));

    /// <summary>What an import brings: it never changes what the user has set here, and adds to a list what is missing in it.</summary>
    internal AppSettings WithImported(IEnumerable<KeyValuePair<Setting, string>> values)
    {
        var result = this;
        foreach (var (setting, text) in values)
        {
            if (setting.OnlyTogetherWith is { } other && IsChanged(other)) continue;
            result = result.WithGood(setting, IsChanged(setting) ? setting.Join(TextOf(setting), text) : text);
        }

        return new AppSettings(_system, result._values, result._others.SetItem(V3ImportName, "true"));
    }

    internal static AppSettings? FromJson(string json, SystemKind system)
    {
        try
        {
            using var file = JsonDocument.Parse(json, Tolerant);
            var result = New(system);
            foreach (var entry in file.RootElement.EnumerateObject()) result = result.WithEntry(entry);
            return result;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException) // The second one: no object.
        {
            return null;
        }
    }

    /// <summary>Null: this is no file of ours.</summary>
    internal static string? VersionIn(string json)
    {
        using var file = JsonDocument.Parse(json, Tolerant);
        return file.RootElement.TryGetProperty(VersionName, out var version) ? version.ToString() : null;
    }

    /// <summary>The names in our own file that <see cref="FromJson"/> leaves out, also lists of which only some lines count.</summary>
    internal static ImmutableArray<string> Unread(string json)
    {
        using var file = JsonDocument.Parse(json, Tolerant);
        return
        [
            .. file.RootElement.EnumerateObject()
                .Where(entry => entry.Name is not (VersionName or V3ImportName or AnsweredName))
                .Where(entry => SettingsRegistry.Find(entry.Name) is not { IsSecret: false } setting || TextIn(entry.Value) is not { } text || setting.Sort(text) is not { Good: not null, Bad.IsEmpty: true })
                .Select(entry => entry.Name),
        ];
    }

    /// <summary>Without the secret ones.</summary>
    internal string ToJson()
    {
        var bytes = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(bytes, Readable))
        {
            json.WriteStartObject();
            foreach (var (name, raw) in _others)
            {
                json.WritePropertyName(name);
                json.WriteRawValue(raw);
            }

            foreach (var setting in SettingsRegistry.All.Where(setting => !setting.IsSecret && IsChanged(setting)))
            {
                json.WritePropertyName(setting.Key);
                if (setting.IsList) WriteLines(json, TextOf(setting));
                else json.WriteStringValue(TextOf(setting));
            }

            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(bytes.WrittenSpan) + "\n";
    }

    /// <summary>The secret ones that are set. They come and go with a file of their own.</summary>
    internal Dictionary<string, string?> Secrets() =>
        SettingsRegistry.All.Where(setting => setting.IsSecret).ToDictionary(setting => setting.Key, setting => _values.GetValueOrDefault(setting.Key));

    internal AppSettings WithSecrets(IReadOnlyDictionary<string, string> secrets) =>
        SettingsRegistry.All.Where(setting => setting.IsSecret && secrets.ContainsKey(setting.Key))
            .Aggregate(this, (settings, setting) => settings.WithText(setting, secrets[setting.Key]) ?? settings);

    public bool Equals(AppSettings? other) =>
        other is not null && _system == other._system && _values.SequenceEqual(other._values) && _others.SequenceEqual(other._others);

    public override bool Equals(object? obj) => Equals(obj as AppSettings);

    public override int GetHashCode() => HashCode.Combine(_system, _values.Count, _others.Count);

    private AppSettings WithGood(Setting setting, string text)
    {
        var values = text == setting.DefaultTextOn(_system) ? _values.Remove(setting.Key) : _values.SetItem(setting.Key, text);
        var others = _others.Remove(setting.Key);
        return values == _values && others == _others ? this : new AppSettings(_system, values, others);
    }

    private AppSettings WithEntry(JsonProperty entry)
    {
        // Of a list the good lines count. Losing all rules because of one would send programs another way.
        if (SettingsRegistry.Find(entry.Name) is { } setting && TextIn(entry.Value) is { } text && setting.Sort(text) is { Good: { } good } sorted
            && (good.Length > 0 || sorted.Bad.IsEmpty))
        {
            return WithGood(setting, good);
        }

        var raw = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(raw)) entry.Value.WriteTo(json);
        return new AppSettings(_system, _values.Remove(entry.Name), _others.SetItem(entry.Name, Encoding.UTF8.GetString(raw.WrittenSpan)));
    }

    /// <summary>Somebody who edits the file by hand may write numbers and switches as JSON has them.</summary>
    private static string? TextIn(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString(),
        JsonValueKind.True => "on",
        JsonValueKind.False => "off",
        JsonValueKind.Number => value.GetRawText(),
        JsonValueKind.Array when value.EnumerateArray().All(line => line.ValueKind == JsonValueKind.String) =>
            TextLines.Join(value.EnumerateArray().Select(line => line.GetString()!)),
        _ => null,
    };

    private static void WriteLines(Utf8JsonWriter json, string text)
    {
        json.WriteStartArray();
        foreach (var line in TextLines.Of(text)) json.WriteStringValue(line);
        json.WriteEndArray();
    }
}
