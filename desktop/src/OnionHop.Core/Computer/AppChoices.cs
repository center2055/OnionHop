using System.Collections.Immutable;
using System.Text.RegularExpressions;
using OnionHop.Core.Settings;
using OnionHop.Tunnel;

namespace OnionHop.Core.Computer;

/// <summary>A program as the system shows it.</summary>
/// <param name="Name">Null: only its file says something.</param>
/// <param name="Program">Its file, without links. Null: only the package is known.</param>
/// <param name="Package">The family name of an app of the Microsoft Store, or the name of a snap.</param>
public sealed record SeenProgram(string? Name, string? Program, string? Package = null);

/// <summary>Makes the list to choose from out of what was seen on the computer.</summary>
/// <param name="place">How each one is found again.</param>
/// <param name="exists">Whether there is such a file.</param>
/// <param name="leftOut">Folders whose programs nobody has to see: those of OnionHop and of the system.</param>
public sealed partial class AppChoices(AppPlace place, Func<string, bool> exists, ImmutableArray<string> leftOut)
{
    /// <param name="menu">What the menu of the system shows.</param>
    /// <param name="running">Many of these are only helpers of the others.</param>
    public ImmutableArray<AppEntry> From(IEnumerable<SeenProgram> menu, IEnumerable<SeenProgram> running)
    {
        // Several programs can share one rule, such as those of an office in one folder. Each of them can be found by its name.
        var known = Usable(menu).DistinctBy(entry => (RuleForms.IdentityOf(entry.Matcher), entry.Name.ToUpperInvariant())).ToList();
        var rules = known.Select(entry => RuleForms.IdentityOf(entry.Matcher)).ToHashSet();
        var others = Usable(running).GroupBy(entry => RuleForms.IdentityOf(entry.Matcher)).Where(same => !rules.Contains(same.Key)).Select(same => same.MinBy(entry => entry.Name.Length)!);
        return [.. known.Concat(others).OrderBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>The names of their files, by which 3.x knew programs.</summary>
    public static ImmutableArray<string> FilesOf(ImmutableArray<AppEntry> apps) =>
        [.. apps.Select(app => app.Program is { } program ? AppPlace.LastOf(program) : app.Matcher.Kind == MatchKind.Snap ? app.Matcher.Value : null).OfType<string>().Distinct()];

    public AppEntry EntryOf(SeenProgram seen)
    {
        if (seen.Program is not { } program)
        {
            var package = place.OfPackage(seen.Package!);
            return new AppEntry(seen.Name ?? AppPlace.NameOf(package), null, package);
        }

        var ownTor = place.FolderWithOwnTor(program, exists);
        var matcher = place.Of(program, ownTor);
        return new AppEntry(seen.Name is { Length: > 0 } name && ownTor is null ? name : AppPlace.NameOf(matcher), program, matcher, HasOwnTor: ownTor is not null);
    }

    /// <summary>A rule for Python or Java would count for every program that runs with it, so nobody gets one of these offered.</summary>
    private IEnumerable<AppEntry> Usable(IEnumerable<SeenProgram> seen) => seen
        .Where(program => program.Program is null ? program.Package is not null : !leftOut.Any(folder => place.IsBelow(program.Program, folder)))
        .Where(program => program.Program is null || !Remover().IsMatch(AppPlace.LastOf(program.Program)))
        .Select(EntryOf)
        .Where(entry => PlanCheck.IsApp(entry.Matcher) && !AppPlace.IsShared(entry.Matcher));

    /// <summary>They stand in the menu beside their programs.</summary>
    [GeneratedRegex(@"^(unins|uninst|setup\.exe$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Remover();
}
