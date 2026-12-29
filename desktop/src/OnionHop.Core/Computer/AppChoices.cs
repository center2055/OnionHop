using System.Collections.Immutable;
using System.Text.RegularExpressions;
using OnionHop.Core.Settings;
using OnionHop.Tunnel;

namespace OnionHop.Core.Computer;

/// <summary>A program as the system shows it.</summary>
/// <param name="Name">Null: only its file says something.</param>
/// <param name="Program">Its file, without links. Null: only the package is known.</param>
/// <param name="Package">The family name of an app of the Microsoft Store, or the name of a snap.</param>
/// <param name="Pages">The file of another program that loads its pages. Null: it does that itself, or nobody knows.</param>
public sealed record SeenProgram(string? Name, string? Program, string? Package = null, string? Pages = null);

/// <summary>Makes the list to choose from out of what was seen on the computer.</summary>
/// <param name="place">How each one is found again.</param>
/// <param name="exists">Whether there is such a file.</param>
/// <param name="foldersIn">The names of the folders in a folder. Empty: it has none, or nobody may look.</param>
/// <param name="leftOut">Folders whose programs nobody has to see: those of OnionHop and of the system.</param>
public sealed partial class AppChoices(AppPlace place, Func<string, bool> exists, Func<string, IEnumerable<string>> foldersIn, ImmutableArray<string> leftOut)
{
    /// <param name="menu">What the menu of the system shows.</param>
    /// <param name="running">Many of these are only helpers of the others.</param>
    public ImmutableArray<AppEntry> From(IEnumerable<SeenProgram> menu, IEnumerable<SeenProgram> running)
    {
        // Several programs can share one rule, such as those of an office in one folder. Each of them can be found by its name.
        var known = Usable(menu).DistinctBy(entry => (RuleForms.IdentityOf(entry.Matcher), entry.Name.ToUpperInvariant())).ToList();
        var now = Usable(running).GroupBy(entry => RuleForms.IdentityOf(entry.Matcher)).ToDictionary(same => same.Key, MainOf);
        var others = now.ExceptBy(known.Select(entry => RuleForms.IdentityOf(entry.Matcher)), same => same.Key).Select(same => same.Value);
        return [.. known.Select(entry => now.TryGetValue(RuleForms.IdentityOf(entry.Matcher), out var runs) ? With(entry, runs) : entry).Concat(others).OrderBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>Helpers have longer names, or they lie deeper in the folder.</summary>
    private static AppEntry MainOf(IEnumerable<AppEntry> same)
    {
        var all = same.OrderBy(entry => entry.Name.Length).ThenBy(entry => entry.Program!.Length).ToList();
        return all[0] with { PagesBy = all.Select(entry => entry.PagesBy).FirstOrDefault(other => other is not null) };
    }

    /// <summary>What the menu cannot know. Some entries only start the updater, and 3.x has rules with the name of the real program.</summary>
    private static AppEntry With(AppEntry entry, AppEntry runs) =>
        entry with { PagesBy = runs.PagesBy, Program = entry.Program is { } program && AppPlace.LastOf(program) == "Update.exe" ? runs.Program : entry.Program };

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
        if (matcher.Kind == MatchKind.ExactPath && !AppPlace.IsShared(matcher) && place.FolderOfVersions(program, exists, foldersIn) is { } folder) matcher = new AppMatcher(MatchKind.AppFolder, folder);
        return new AppEntry(seen.Name is { Length: > 0 } name && ownTor is null ? name : AppPlace.NameOf(matcher), program, matcher, HasOwnTor: ownTor is not null)
        {
            PagesBy = seen.Pages is { } pages && place.Of(pages) is var other && RuleForms.IdentityOf(other) != RuleForms.IdentityOf(matcher) ? other : null,
        };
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
