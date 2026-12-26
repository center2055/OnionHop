using System.Collections.Immutable;

namespace OnionHop.Core.Bridges;

/// <summary>One entry of targets=url|front1+front2,url2|front3 in a meek line.</summary>
internal sealed record MeekTarget(string Url, ImmutableArray<string> Fronts)
{
    /// <summary>Null if one of the entries has no front.</summary>
    public static ImmutableArray<MeekTarget>? Parse(string targets)
    {
        var entries = targets.Split(',').Select(entry => entry.Split('|', 2)).ToList();
        return entries.All(entry => entry.Length == 2) ? [.. entries.Select(entry => new MeekTarget(entry[0], [.. entry[1].Split('+')]))] : null;
    }

    public override string ToString() => $"{Url}|{string.Join('+', Fronts)}";
}
