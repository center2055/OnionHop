using System.Collections.Immutable;
using OnionHop.App.Controls;

namespace OnionHop.App.Settings;

/// <summary>What a row says right now. The page only draws it.</summary>
/// <param name="Title">The name of the setting.</param>
/// <param name="Hint">What it does and when a change counts.</param>
/// <param name="Value">What is chosen, see <see cref="RowValues"/>.</param>
internal sealed record RowUi(string Title, string? Hint, string Value)
{
    /// <summary>Why it has no effect now. A switch without effect that says nothing was a frequent complaint about 3.x.</summary>
    public string? WhyNot { get; init; }

    /// <summary>What is wrong with the value.</summary>
    public string? Problem { get; init; }

    /// <summary>What the button that sets it back leads to. Null: it is as in a new OnionHop.</summary>
    public string? BackTo { get; init; }

    /// <summary>In a field with nothing in it.</summary>
    public string? Placeholder { get; init; }

    /// <summary>False: it belongs to a row that is off.</summary>
    public bool IsThere { get; init; } = true;

    /// <summary>For a list.</summary>
    public ImmutableArray<Choice> Choices { get; init; } = [];

    /// <summary>What other devices have to type in.</summary>
    public ImmutableArray<AddressLine> Addresses { get; init; } = [];
}

/// <param name="Address">With the port.</param>
/// <param name="Label">Which kind of proxy it is.</param>
/// <param name="Text">What the button copies.</param>
internal sealed record AddressLine(string Address, string Label, string Text);
