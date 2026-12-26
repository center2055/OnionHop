using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using OnionHop.Core.Bridges;
using OnionHop.Core.Planning;

namespace OnionHop.Core.Settings;

/// <summary>How the values of the settings are written, one form for each kind of value.</summary>
internal static class Forms
{
    /// <summary>Nothing chosen: OnionHop or Tor decides.</summary>
    public const string Auto = "auto";

    private const int MostSigns = 512;

    public static ValueForm<bool> Switch { get; } = Named((true, "on"), (false, "off"));

    /// <summary>The languages of the app.</summary>
    public static ValueForm<string> Language { get; } = Named([.. new[] { "en", "de", "fr", "ru", "zh", "fa", "ckb", "azb" }.Select(code => (code, code))]);

    public static ValueForm<int> Port { get; } = Number(1, 65535);

    /// <summary>For a port that we open. The smaller ones belong to the system, and the tunnel refuses them.</summary>
    public static ValueForm<int> OwnPort { get; } = Number(1024, 65535);

    /// <summary>Two capital letters.</summary>
    public static ValueForm<string> Country { get; } = Text(CountryTable.CodeOf);

    /// <summary>40 capital letters and digits. People copy it with blanks, colons or a dollar sign.</summary>
    public static ValueForm<string> Relay { get; } = Text(text =>
        text.Replace(" ", "").Replace(":", "").TrimStart('$').ToUpperInvariant() is { Length: 40 } relay && relay.All(char.IsAsciiHexDigit) ? relay : null);

    public static ValueForm<string> AnyText { get; } = Text(text => text.Length is > 0 and <= MostSigns && !text.Any(char.IsControl) ? text : null);

    public static ValueForm<OwnFront> Front { get; } = new(
        front => (front.IsOn ? "on " : "off ") + front.Name,
        (string text, [MaybeNullWhen(false)] out OwnFront front) =>
        {
            var (isOn, name) = Split(text, ' ') switch
            {
                ("on", var rest) => (true, rest),
                ("off", var rest) => (false, rest),
                _ => (true, text),
            };
            front = FrontRules.IsFront(name) ? new OwnFront(name, isOn) : null;
            return front is not null;
        });

    /// <summary>In small letters, as people type them.</summary>
    public static string WordOf<T>(T value) where T : struct, Enum => value.ToString().ToLowerInvariant();

    public static ValueForm<T> Word<T>(params T[] only) where T : struct, Enum =>
        Named([.. (only.Length > 0 ? only : Enum.GetValues<T>()).Select(value => (value, WordOf(value)))]);

    public static ValueForm<T> Named<T>(params (T Value, string Word)[] words) where T : notnull => new(
        value => words.First(word => word.Value.Equals(value)).Word,
        (string text, [MaybeNullWhen(false)] out T value) =>
        {
            var found = words.Where(word => word.Word.Equals(text.Trim(), StringComparison.OrdinalIgnoreCase)).Take(1).ToList();
            value = found.Count > 0 ? found[0].Value : default;
            return found.Count > 0;
        })
    {
        Words = [.. words.Select(word => word.Word)],
    };

    /// <param name="from">The smallest number.</param>
    /// <param name="to">The largest number.</param>
    /// <param name="also">One more, with a meaning of its own.</param>
    public static ValueForm<int> Number(int from, int to, int? also = null) => new(
        value => value.ToString(CultureInfo.InvariantCulture),
        (string text, out int value) =>
            int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out value) && (value == also || value >= from && value <= to))
    {
        Range = (from, to),
    };

    public static ValueForm<int> OneOf(params int[] numbers) => Named([.. numbers.Select(number => (number, number.ToString(CultureInfo.InvariantCulture)))]);

    public static ValueForm<T?> OrAuto<T>(ValueForm<T> form) where T : struct => new(
        value => value is { } chosen ? form.Write(chosen) : Auto,
        (string text, out T? value) =>
        {
            var isRight = form.TryRead(text, out var chosen);
            value = isRight ? chosen : null;
            return isRight || IsAuto(text);
        })
    {
        Words = form.Words.IsEmpty ? [] : [Auto, .. form.Words],
        Range = form.Range,
    };

    public static ValueForm<T?> OrAutoText<T>(ValueForm<T> form) where T : class => new(
        value => value is null ? Auto : form.Write(value),
        (string text, out T? value) =>
        {
            var isAuto = IsAuto(text);
            value = !isAuto && form.TryRead(text, out var chosen) ? chosen : null;
            return isAuto || value is not null;
        })
    {
        Words = form.Words.IsEmpty ? [] : [Auto, .. form.Words],
    };

    /// <param name="entry">The form of one line.</param>
    /// <param name="identity">Two entries with the same answer are about the same thing.</param>
    public static ValueForm<ImmutableArray<T>> Lines<T>(ValueForm<T> entry, Func<T, string> identity) => new(
        values => TextLines.Join(values.Select(entry.Write)),
        (string text, out ImmutableArray<T> values) =>
        {
            var read = ImmutableArray.CreateBuilder<T>();
            foreach (var line in TextLines.Of(text))
            {
                if (entry.TryRead(line, out var value)) read.Add(value);
            }

            values = read.ToImmutable();
            return values.Length == TextLines.Of(text).Length;
        })
    {
        IdentityOfLine = line => entry.TryRead(line, out var value) ? identity(value) : line,
    };

    /// <summary>The words before and behind the first sign of this kind. Without the sign everything is behind it.</summary>
    public static (string Before, string Behind) Split(string text, char sign) =>
        text.IndexOf(sign, StringComparison.Ordinal) is >= 0 and var place ? (text[..place].Trim().ToLowerInvariant(), text[(place + 1)..].Trim()) : ("", text);

    private static bool IsAuto(string text) => text.Trim().Equals(Auto, StringComparison.OrdinalIgnoreCase);

    /// <param name="clean">Gives the text as we write it. Null: it is no such value.</param>
    public static ValueForm<string> Text(Func<string, string?> clean) => new(
        text => text,
        (string text, [MaybeNullWhen(false)] out string value) => (value = clean(text.Trim())) is not null);
}
