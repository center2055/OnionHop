namespace FakeTor.Configuration;

internal enum OptionKind { Bool, AutoBool, Int, PosInt, Interval, Relays, List, Text, Obsolete }

/// <summary>Every option name that Tor knows, from data/options.txt.</summary>
internal static class OptionTable
{
    private const string FixedKind = "Fixed";
    private static readonly ILookup<string, string> Names = Read().ToLookup(entry => entry.Kind, entry => entry.Name);
    private static readonly IReadOnlyDictionary<string, OptionKind> Kinds = new SortedDictionary<string, OptionKind>(
        Enum.GetValues<OptionKind>().SelectMany(kind => Names[kind.ToString()], (kind, name) => (name, kind)).ToDictionary(e => e.name, e => e.kind),
        StringComparer.OrdinalIgnoreCase);

    public static OptionKind KindOf(string name) => Kinds[name];

    /// <summary>A running Tor refuses to change these.</summary>
    public static bool IsFixed(string name) => Names[FixedKind].Contains(name);

    /// <summary>The name in Tor's own spelling. Null if Tor does not know the word.</summary>
    public static string? Find(string word, Action<string> warn)
    {
        if (Kinds.Keys.FirstOrDefault(name => name.Equals(word, StringComparison.OrdinalIgnoreCase)) is { } exact)
            return exact;
        if (Kinds.Keys.FirstOrDefault(name => name.StartsWith(word, StringComparison.OrdinalIgnoreCase)) is not { } longer)
            return null;
        warn($"The abbreviation '{word}' is deprecated. Please use '{longer}' instead");
        return longer;
    }

    private static IEnumerable<(string Kind, string Name)> Read()
    {
        using var reader = new StreamReader(typeof(OptionTable).Assembly.GetManifestResourceStream("options.txt")!);
        while (reader.ReadLine() is { } line)
        {
            string[] words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length > 0 && words[0] != "#")
                foreach (string name in words[1..])
                    yield return (words[0], name);
        }
    }
}
