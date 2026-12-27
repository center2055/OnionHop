using System.Collections.Immutable;
using OnionHop.Core.Import;
using OnionHop.Core.Runtime;

namespace OnionHop.Core.Settings;

/// <summary>
/// All there is to know about one setting. The pages, the command line, the report and the import read it here. Its place and
/// its words stand in the table of the page Settings.
/// </summary>
public abstract class Setting(string key)
{
    public string Key { get; } = key;

    /// <summary>Stands on the first settings page. All others are only in "All settings".</summary>
    public bool IsSimple { get; init; }

    /// <summary>Is kept in a file of its own and never shown in a report, an export or a log.</summary>
    public bool IsSecret { get; init; }

    /// <summary>All values there are, if there are only a few. A page shows them as a choice.</summary>
    public abstract ImmutableArray<string> Words { get; }

    /// <summary>The smallest and the largest number.</summary>
    public abstract (int From, int To)? Range { get; }

    /// <summary>One entry in each line.</summary>
    public abstract bool IsList { get; }

    /// <summary>What 3.x had saved for it. Null: nothing.</summary>
    internal Func<OldSettings, OldValue?> FromV3 { get; init; } = _ => null;

    /// <summary>The import leaves this setting alone if the user has already set the other one: both only make sense together.</summary>
    internal Setting? OnlyTogetherWith { get; init; }

    public abstract string DefaultTextOn(SystemKind system);

    /// <summary>Takes a text apart that somebody has typed or that stood in a file.</summary>
    internal abstract SortedText Sort(string text);

    /// <summary>For lists: ours and what is new in the other one. Otherwise ours.</summary>
    internal abstract string Join(string ours, string more);
}

/// <summary>What can be used of a text, in the way we write it, and the lines that cannot. Only a list can have both.</summary>
internal sealed record SortedText(string? Good, ImmutableArray<string> Bad);

public sealed class Setting<T>(string key, ValueForm<T> form, Func<SystemKind, T> defaultOn) : Setting(key)
{
    public Setting(string key, ValueForm<T> form, T everywhere) : this(key, form, _ => everywhere) { }

    public override ImmutableArray<string> Words => form.Words;

    public override (int From, int To)? Range => form.Range;

    public override bool IsList => form.IdentityOfLine is not null;

    public T DefaultOn(SystemKind system) => defaultOn(system);

    public override string DefaultTextOn(SystemKind system) => form.Write(defaultOn(system));

    internal T Read(string text) => form.TryRead(text, out var value) ? value : throw new ArgumentException($"{Key} does not allow this value.");

    internal string Write(T value) => form.Write(value);

    internal override SortedText Sort(string text)
    {
        if (!IsList) return form.TryRead(text, out var value) ? new SortedText(form.Write(value), []) : new SortedText(null, [text]);

        var lines = TextLines.Of(text);
        var bad = lines.Where(line => !form.TryRead(line, out _)).ToImmutableArray();
        return new SortedText(form.TryRead(TextLines.Join(lines.Except(bad)), out var good) ? form.Write(good) : null, bad);
    }

    internal override string Join(string ours, string more) =>
        form.IdentityOfLine is { } identity ? TextLines.Join(TextLines.Of(ours).Concat(TextLines.Of(more)).DistinctBy(identity)) : ours;
}
