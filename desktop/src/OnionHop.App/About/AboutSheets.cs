using System.Collections.Immutable;

namespace OnionHop.App.About;

/// <summary>What is different in this version, inside OnionHop, because a website would not open where it is needed most.</summary>
internal sealed record NewsSheet(string Title, ImmutableArray<NewsLine> Lines);

internal sealed record NewsLine(string Title, string Text);

internal sealed record LicencesSheet(string Title, string Text, ImmutableArray<LicenceRow> Rows);

/// <param name="Part">What it is about.</param>
/// <param name="Place">The website that has the text. Null: it opens here.</param>
internal sealed record LicenceRow(ShippedPart Part, string? Place);

/// <param name="Title">What it is about.</param>
/// <param name="Text">The licence in one line.</param>
/// <param name="Lines">The whole text. Some have thousands of lines, so only those are drawn that can be seen.</param>
internal sealed record LicenceSheet(string Title, string Text, ImmutableArray<string> Lines);
