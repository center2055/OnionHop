using System.Globalization;

namespace FakeTor.Configuration;

internal enum Refusal { UnknownOption, BadValue, NotWhileRunning, PortInUse }

/// <summary>Tor refuses an option, and the message says so in Tor's words.</summary>
internal sealed class RefusedException(Refusal refusal, string message) : Exception(message)
{
    public Refusal Refusal => refusal;
}

/// <summary>The options that are set. A change is made and checked in a copy, so a refused one leaves nothing behind.</summary>
internal sealed class TorOptions
{
    private readonly Dictionary<string, List<string>> _values;

    public TorOptions() => _values = [];

    private TorOptions(TorOptions other) => _values = other._values.ToDictionary(v => v.Key, v => v.Value.ToList());

    public string? this[string name] => _values.TryGetValue(name, out var values) ? values[^1] : null;

    public IReadOnlyList<string> All(string name) => _values.TryGetValue(name, out var values) ? values : [];

    public bool IsOn(string name) => this[name] == "1";

    public TimeSpan Interval(string name, TimeSpan standard) =>
        this[name] is { } text ? ParseInterval(text) : standard;

    /// <summary>The options of a configuration file.</summary>
    public static TorOptions FromFile(IEnumerable<ConfigLine> lines, Action<string> warn)
    {
        var options = new TorOptions();
        var seen = new HashSet<string>();
        foreach (var (word, value) in lines)
        {
            string name = NameOf(word, warn);
            bool isList = OptionTable.KindOf(name) == OptionKind.List;
            if (value.Length == 0)
            {
                if (isList)
                    warn($"Linelist option '{name}' has no value. Skipping.");
                else
                    options._values.Remove(name);
                continue;
            }
            if (!isList && !seen.Add(name))
                warn($"Option '{name}' used more than once; all but the last value will be ignored.");
            options.Set(name, value, warn);
        }
        return options;
    }

    /// <summary>The options after SETCONF or RESETCONF. Every option that is named loses its old values first.</summary>
    public TorOptions With(IReadOnlyList<ConfigLine> changes, Action<string> warn)
    {
        var changed = new TorOptions(this);
        var named = changes.Select(c => new ConfigLine(NameOf(c.Key, warn), c.Value)).ToList();
        foreach (var change in named)
            changed._values.Remove(change.Key);
        foreach (var change in named.Where(c => c.Value.Length > 0))
            changed.Set(change.Key, change.Value, warn);
        if (ChangedNames(changed).FirstOrDefault(OptionTable.IsFixed) is { } name)
            throw new RefusedException(Refusal.NotWhileRunning, $"While Tor is running, changing {name} is not allowed");
        return changed;
    }

    public IEnumerable<string> ChangedNames(TorOptions other) =>
        _values.Keys.Union(other._values.Keys).Where(name => !All(name).SequenceEqual(other.All(name)));

    private static string NameOf(string word, Action<string> warn) =>
        OptionTable.Find(word, warn) ?? throw new RefusedException(Refusal.UnknownOption, $"Unknown option '{word}'.  Failing.");

    private void Set(string name, string value, Action<string> warn)
    {
        var kind = OptionTable.KindOf(name);
        if (kind == OptionKind.Obsolete)
        {
            warn($"Skipping obsolete configuration option \"{name}\".");
            return;
        }
        string? problem = kind switch
        {
            OptionKind.Bool when value is not ("0" or "1") => $"Unrecognized value {value}. Allowed values are 0 and 1.",
            OptionKind.AutoBool when value is not ("0" or "1" or "auto") => $"Unrecognized value {value}. Allowed values are 0, 1, and auto.",
            OptionKind.Int => ProblemOfNumber(value, int.MinValue),
            OptionKind.PosInt => ProblemOfNumber(value, 0),
            OptionKind.Interval => ProblemOfInterval(value),
            _ => null,
        };
        if (problem is not null)
            throw new RefusedException(Refusal.BadValue, $"Could not parse {name}: {problem}");
        if (kind == OptionKind.Relays && RelayList.FirstBroken(value) is { } entry)
        {
            warn($"Entry '{entry}' in {name} is malformed. Discarding entire list.");
            throw new RefusedException(Refusal.BadValue, "Invalid router list.");
        }

        if (kind == OptionKind.List && _values.TryGetValue(name, out var values))
            values.Add(value);
        else
            _values[name] = [value];
    }

    private static string? ProblemOfNumber(string value, int smallest) =>
        int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int number) && number >= smallest
            ? null
            : string.Create(CultureInfo.InvariantCulture, $"Integer {value} is malformed or out of bounds. Allowed values are between {smallest} and {int.MaxValue}.");

    private static string? ProblemOfInterval(string value)
    {
        const string Start = "Provided value is malformed or out of bounds: ";
        var (number, unit) = SplitInterval(value);
        if (!double.TryParse(number, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _))
            return $"{Start}Unable to parse {value} as a number";
        return SecondsOf(unit) is null ? $"{Start}Unknown unit in {value}" : null;
    }

    private static TimeSpan ParseInterval(string value)
    {
        var (number, unit) = SplitInterval(value);
        return TimeSpan.FromSeconds(Math.Floor(double.Parse(number, CultureInfo.InvariantCulture) * SecondsOf(unit)!.Value));
    }

    private static (string Number, string Unit) SplitInterval(string value)
    {
        string number = string.Concat(value.TakeWhile(c => char.IsAsciiDigit(c) || c == '.'));
        return (number, value[number.Length..].Trim().ToLowerInvariant());
    }

    private static int? SecondsOf(string unit) => unit switch
    {
        "" or "second" or "seconds" => 1,
        "minute" or "minutes" => 60,
        "hour" or "hours" => 3600,
        "day" or "days" => 86400,
        "week" or "weeks" => 604800,
        "month" or "months" => 2629728,
        _ => null,
    };
}
