using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace OnionHop.Core.Relays;

/// <summary>The relays that a user can choose. Those in the middle of the way are not in it, because Tor chooses them alone.</summary>
/// <param name="AsOf">When the network has agreed on this list. Never the time of a request.</param>
/// <param name="All">In no order.</param>
public sealed partial record RelayList(DateTimeOffset AsOf, ImmutableArray<Relay> All)
{
    private const string Title = "OnionHop relays 1";
    private const string DateFormat = "yyyy-MM-ddTHH:mm:ssZ";

    /// <summary>There has never been one.</summary>
    public static RelayList None { get; } = new(DateTimeOffset.MinValue, []);

    public bool IsEmpty => All.IsEmpty;

    /// <param name="code">Two letters, large or small.</param>
    public bool HasExit(string code) => All.Any(relay => relay.CanBeExit && relay.Country.Equals(code, StringComparison.OrdinalIgnoreCase));

    /// <summary>Null: the text is damaged. Half a list would hide relays without a word.</summary>
    internal static RelayList? Parse(string text)
    {
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        if (lines is not [Title, var date, .. var rows, ""]) return null;
        if (!DateTimeOffset.TryParseExact(date, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var asOf)) return null;

        var relays = ImmutableArray.CreateBuilder<Relay>(rows.Length);
        foreach (var row in rows)
        {
            if (Row().Match(row) is not { Success: true, Groups: var parts } || !long.TryParse(parts["speed"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var speed)) return null;
            var use = parts["use"].Value;
            relays.Add(new Relay(parts["print"].Value, parts["name"].Value, parts["country"].Value, speed, use.Contains('e'), use.Contains('f')));
        }

        return new RelayList(asOf, relays.ToImmutable());
    }

    /// <summary>One line for each relay, because there are thousands: e can be the exit, f the first one.</summary>
    internal string ToText()
    {
        var text = new StringBuilder();
        text.Append(Title).Append('\n').Append(AsOf.UtcDateTime.ToString(DateFormat, CultureInfo.InvariantCulture)).Append('\n');
        foreach (var relay in All)
        {
            text.Append(CultureInfo.InvariantCulture, $"{relay.Fingerprint} {relay.Country} {(relay.CanBeExit ? "e" : "")}{(relay.CanBeFirst ? "f" : "")} {relay.Speed} {relay.Name}\n");
        }

        return text.ToString();
    }

    // The relays in it are not compared by themselves.
    public bool Equals(RelayList? other) => other is not null && AsOf == other.AsOf && All.SequenceEqual(other.All);

    public override int GetHashCode() => HashCode.Combine(AsOf, All.Length);

    [GeneratedRegex("^(?<print>[0-9A-F]{40}) (?<country>[A-Z]{2}) (?<use>e|f|ef) (?<speed>[0-9]{1,15}) (?<name>[A-Za-z0-9]{1,19})$")]
    private static partial Regex Row();
}
