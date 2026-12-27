using System.Text.Json;

namespace OnionHop.App.Languages;

/// <summary>
/// All texts of the app in one language. What the language does not have comes from English, and a key that nobody knows
/// is shown as it is. A missing text never stops the app, as it did in 3.0.1.
/// </summary>
internal sealed class Texts
{
    private readonly IReadOnlyDictionary<string, string> _own;
    private readonly Texts? _english;

    private Texts(Language language, IReadOnlyDictionary<string, string> own, Texts? english)
    {
        Language = language;
        _own = own;
        _english = english;
    }

    public Language Language { get; }

    /// <summary>With those that come from English.</summary>
    public IEnumerable<string> Keys => _english is null ? _own.Keys : _english.Keys.Union(_own.Keys);

    public string this[string key] => _own.GetValueOrDefault(key) ?? _english?[key] ?? key;

    public static Texts Of(Language language)
    {
        var english = Read(Language.English, null);
        return language == Language.English ? english : Read(language, english);
    }

    /// <summary>One text with several forms has them below its key: { "none": "", "one": "", "few": "", "many": "" }.</summary>
    /// <param name="language">Decides about the forms and the digits.</param>
    /// <param name="json">The file of the language. With a key that is there twice, the last one counts.</param>
    /// <param name="english">For what the file does not have. Null for English itself.</param>
    public static Texts Parse(Language language, string json, Texts? english)
    {
        var own = new Dictionary<string, string>(StringComparer.Ordinal);
        using var file = JsonDocument.Parse(json);
        foreach (var entry in file.RootElement.EnumerateObject())
        {
            if (entry.Value.ValueKind == JsonValueKind.String) own[entry.Name] = entry.Value.GetString()!;
            else foreach (var form in entry.Value.EnumerateObject()) own[$"{entry.Name}.{form.Name}"] = form.Value.GetString()!;
        }

        return new Texts(language, own, english);
    }

    /// <summary>Puts the values into {0}, {1} and so on. The numbers are in the digits of the language.</summary>
    public string Say(string key, params ReadOnlySpan<object> values)
    {
        var text = this[key];
        for (var i = 0; i < values.Length; i++)
        {
            text = text.Replace($"{{{i}}}", values[i] is int number ? Language.Number(number) : Language.Isolated($"{values[i]}"), StringComparison.Ordinal);
        }

        return text;
    }

    public string Count(string key, int number)
    {
        if (!_own.ContainsKey($"{key}.many") && _english is not null) return _english.Count(key, number);
        string[] forms = number == 0 ? ["none", Language.FormFor(0), "many"] : [Language.FormFor(number), "many"];
        return Say($"{key}.{forms.First(form => form == "many" || _own.ContainsKey($"{key}.{form}"))}", number);
    }

    private static Texts Read(Language language, Texts? english)
    {
        using var stream = typeof(Texts).Assembly.GetManifestResourceStream($"{language.Code}.json")!;
        using var reader = new StreamReader(stream);
        return Parse(language, reader.ReadToEnd(), english);
    }
}
