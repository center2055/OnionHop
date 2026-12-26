using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace OnionHop.Core.Settings;

/// <summary>False: this is no value, or it is outside the limits.</summary>
public delegate bool TryRead<T>(string text, [MaybeNullWhen(false)] out T value);

/// <summary>How a kind of value is written. The file, the command line and the report use the same words.</summary>
public sealed record ValueForm<T>(Func<T, string> Write, TryRead<T> TryRead)
{
    public ImmutableArray<string> Words { get; init; } = [];

    public (int From, int To)? Range { get; init; }

    /// <summary>Only for lists: two lines with the same answer are about the same thing. Null: no list.</summary>
    internal Func<string, string>? IdentityOfLine { get; init; }
}

internal static class TextLines
{
    /// <summary>Without blank lines and without blanks around a line.</summary>
    public static ImmutableArray<string> Of(string text) =>
        [.. text.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];

    public static string Join(IEnumerable<string> lines) => string.Join('\n', lines);
}
