using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using OnionHop.Core.Connecting;
using OnionHop.Tunnel;

namespace OnionHop.Core.Settings;

/// <summary>
/// One rule in one line, such as "direct name:steam.exe" or "blocked country:de". The words are the same in the file and on
/// the command line.
/// </summary>
internal static class RuleForms
{
    private static readonly ValueForm<TrafficPath> Way = Forms.Word<TrafficPath>();

    private static readonly ValueForm<MatchKind> AppKind = Forms.Named(
        (MatchKind.Name, "name"), (MatchKind.ExactPath, "path"), (MatchKind.AppFolder, "folder"), (MatchKind.MacBundle, "bundle"),
        (MatchKind.StorePackage, "store"), (MatchKind.Snap, "snap"));

    private static readonly ValueForm<SiteKind> PlaceKind = Forms.Named(
        (SiteKind.Domain, "domain"), (SiteKind.AddressRange, "range"), (SiteKind.Country, "country"), (SiteKind.Category, "category"));

    public static ValueForm<AppRule> App { get; } = new(
        rule => $"{Way.Write(rule.Path)} {AppKind.Write(rule.App.Kind)}:{rule.App.Value}",
        (string text, [MaybeNullWhen(false)] out AppRule rule) =>
        {
            var (path, rest) = Forms.Split(text, ' ');
            var (kind, value) = Forms.Split(rest, ':');
            rule = Way.TryRead(path, out var way) && AppKind.TryRead(kind, out var match) && new AppMatcher(match, value) is var app && PlanCheck.IsApp(app)
                ? new AppRule(app, way)
                : null;
            return rule is not null;
        });

    public static ValueForm<SiteRule> Site { get; } = new(
        rule => $"{Way.Write(rule.Path)} {PlaceKind.Write(rule.Kind)}:{rule.Value}",
        (string text, [MaybeNullWhen(false)] out SiteRule rule) =>
        {
            var (path, rest) = Forms.Split(text, ' ');
            var (word, value) = Forms.Split(rest, ':');
            // "Tor" is the way of the program that asks, so no site can have it for itself.
            rule = Way.TryRead(path, out var way) && way != TrafficPath.Tor && PlaceKind.TryRead(word, out var kind) && AsInPlan(kind, value) is { } clean && PlanCheck.IsSite(kind, clean)
                ? new SiteRule(kind, clean, way)
                : null;
            return rule is not null;
        });

    /// <summary>The ending of names at home, such as "corp.example". Many write it with a dot or "*." in front.</summary>
    public static ValueForm<string> Ending { get; } = Forms.Text(text =>
        AsInPlan(SiteKind.Domain, text.TrimStart('*').Trim('.')) is { } ending && PlanCheck.IsSite(SiteKind.Domain, ending) ? ending : null);

    /// <summary>The same program or the same site, whatever its way is.</summary>
    public static string IdentityOf(AppRule rule) => IdentityOf(rule.App);

    public static string IdentityOf(AppMatcher app) => $"{app.Kind}:{app.Value.ToUpperInvariant()}";

    public static string IdentityOf(SiteRule rule) => $"{rule.Kind}:{rule.Value}";

    /// <summary>The website or the address in what people write, which is often a whole web address. In the form of a rule, without its way.</summary>
    public static string PlaceIn(string entry)
    {
        if (IPAddress.TryParse(entry.Split('/')[0], out _)) return $"range:{entry}";
        var site = entry[(entry.IndexOf("://", StringComparison.Ordinal) is >= 0 and var scheme ? scheme + 3 : 0)..];
        return $"domain:{site.Split('/')[0].Trim().TrimStart('.').ToLowerInvariant()}";
    }

    /// <summary>A name in another script goes over the wire in its converted form. Null: it cannot be converted.</summary>
    private static string? AsInPlan(SiteKind kind, string value)
    {
        if (kind == SiteKind.AddressRange) return value;
        if (kind != SiteKind.Domain || value.All(char.IsAscii)) return value.ToLowerInvariant();
        try
        {
            return new IdnMapping().GetAscii(value).ToLowerInvariant();
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
