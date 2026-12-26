using System.Collections.Immutable;
using System.Net;
using System.Text.RegularExpressions;
using OnionHop.Core.Connecting;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;
using OnionHop.Tunnel;

namespace OnionHop.Core.Import;

/// <summary>What went through Tor in 3.x: the mode, two lists of programs and six lists of sites.</summary>
internal static partial class OldRules
{
    /// <summary>3.x sent these through Tor in every tunnel for single apps, without showing them in the list (#92).</summary>
    private static ImmutableArray<string> AlwaysTor(SystemKind system) => system switch
    {
        SystemKind.Windows => ["firefox.exe", "chrome.exe", "msedge.exe"],
        SystemKind.MacOS => ["Safari", "Google Chrome", "Firefox", "Brave Browser", "Microsoft Edge"],
        _ => ["firefox", "chrome", "chromium", "brave"],
    };

    /// <summary>
    /// With "all web traffic" every other browser went through Tor too. Those that are installed get a line, otherwise they
    /// would now go directly.
    /// </summary>
    private static readonly IReadOnlyList<string> OtherBrowsers =
    [
        "brave", "brave browser", "brave-browser", "opera", "opera gx", "vivaldi", "vivaldi-bin", "librewolf", "waterfox", "zen", "zen browser",
        "floorp", "chromium", "google-chrome", "google-chrome-stable", "microsoft-edge", "firefox-esr", "arc", "orion", "duckduckgo", "epiphany",
        "falkon", "mullvadbrowser", "mullvad browser",
    ];

    public static OldValue? Coverage(OldSettings old)
    {
        var isSplit = old.Flag("UseHybridRouting") == true;
        if (old.Text("SelectedConnectionMode") != "TUN/VPN Mode (Admin)") return Forms.WordOf(CoverageMode.Browser);
        return Forms.WordOf(isSplit ? CoverageMode.Apps : CoverageMode.Computer);
    }

    public static OldValue? Apps(OldSettings old)
    {
        var isSplit = old.Flag("UseHybridRouting") == true;
        var allWeb = old.Flag("HybridRouteAllWebTraffic") ?? true;
        var viaTor = Names(old.Text("HybridTorApps"), old.System);
        var direct = Names(old.Text("HybridBypassApps"), old.System, viaTor.AddRange(AlwaysTor(old.System)));

        // These lists only counted for single apps. Here they also count for the whole computer, where nothing went around Tor.
        if (!isSplit)
        {
            ImmutableArray<ImportRow> left = direct.IsEmpty ? [] : [new(ImportOutcome.Gone, "HybridBypassApps", ImportReason.DirectOnlyCountedForApps, TextLines.Join(direct))];
            return AsMuchAsFits(PlanCheck.MaxEntries, Rules(TrafficPath.Tor, viaTor), "apps.rules", null, left);
        }

        var browsers = AlwaysTor(old.System).Concat(allWeb ? old.Installed.Where(IsOtherBrowser) : []);

        // A program in both lists went directly.
        var tor = viaTor.Concat(browsers).Except(direct, StringComparer.OrdinalIgnoreCase);
        return AsMuchAsFits(PlanCheck.MaxEntries, Rules(TrafficPath.Tor, tor).Concat(Rules(TrafficPath.Direct, direct)), "apps.rules", ImportReason.BrowsersHaveLines, []);
    }

    public static OldValue? Sites(OldSettings old)
    {
        // Blocked wins over direct, as in 3.x, and stays if there are too many.
        var rules = Places(old, TrafficPath.Blocked, "BlockRoutingRules", "BlockCountries", "BlockSiteCategories")
            .Concat(Places(old, TrafficPath.Direct, "BypassRoutingRules", "BypassCountries", "BypassSiteCategories"))
            .DistinctBy(line => line[line.IndexOf(' ', StringComparison.Ordinal)..]);
        return AsMuchAsFits(PlanCheck.MaxEntries - TextLines.Of(Apps(old)!.Text).Length, rules, "sites.rules", null, []);
    }

    /// <summary>With more rules than the tunnel takes there would be no connection at all.</summary>
    private static OldValue AsMuchAsFits(int room, IEnumerable<string> rules, string name, ImportReason? changed, ImmutableArray<ImportRow> more)
    {
        var all = rules.ToImmutableArray();
        return new OldValue(TextLines.Join(all.Take(room)), changed, all.Length <= room
            ? more
            : more.Add(new ImportRow(ImportOutcome.Gone, name, ImportReason.TooManyRules, TextLines.Join(all.Skip(room)))));
    }

    /// <summary>
    /// The names in one of the two lists. A name can have blanks ("Google Chrome"). Very old lists had blanks between the
    /// names, which looks the same, so there each word is a name too: that only sends more through Tor.
    /// </summary>
    /// <param name="text">The list as it was saved.</param>
    /// <param name="system">Only Windows has names that end in ".exe".</param>
    /// <param name="torApps">
    /// Given for the list of programs that go around Tor. A word counts there only if it may be the end of a name, and never
    /// if it is one of these.
    /// </param>
    internal static ImmutableArray<string> Names(string? text, SystemKind system, IReadOnlyCollection<string>? torApps = null)
    {
        var names = ImmutableArray.CreateBuilder<string>();
        foreach (var entry in TextLines.Of(text ?? "").Where(line => line[0] != '#').SelectMany(line => Separators().Split(line)))
        {
            var name = entry.Trim().Trim('"').Split('/', '\\')[^1].Trim();
            if (name.Length == 0) continue;
            names.Add(WithEnding(name, system));

            var words = name.Contains(' ', StringComparison.Ordinal) ? name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(word => WithEnding(word, system)) : [];
            if (torApps is null) names.AddRange(words);
            else if (system == SystemKind.Windows && !HasEnding(name)) names.AddRange(words.Except(torApps, StringComparer.OrdinalIgnoreCase));
        }

        return [.. names.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    private static IEnumerable<string> Places(OldSettings old, TrafficPath path, string sites, string countries, string categories)
    {
        var way = Forms.WordOf(path);
        return Entries(old.Text(sites)).Select(entry => $"{way} {SiteIn(entry)}")
            .Concat(Entries(old.Text(countries)).Select(code => $"{way} country:{code.ToLowerInvariant()}"))
            .Concat(Entries(old.Text(categories)).Select(name => $"{way} category:{name.ToLowerInvariant()}"));
    }

    private static IEnumerable<string> Entries(string? text) =>
        (text ?? "").Split(['\n', '\r', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(entry => entry[0] != '#');

    /// <summary>People also entered whole web addresses.</summary>
    private static string SiteIn(string entry)
    {
        if (IPAddress.TryParse(entry.Split('/')[0], out _)) return $"range:{entry}";
        var site = entry[(entry.IndexOf("://", StringComparison.Ordinal) is >= 0 and var scheme ? scheme + 3 : 0)..];
        return $"domain:{site.Split('/')[0].Trim().TrimStart('.').ToLowerInvariant()}";
    }

    private static IEnumerable<string> Rules(TrafficPath path, IEnumerable<string> names) =>
        names.Distinct(StringComparer.OrdinalIgnoreCase).Select(name => RuleForms.App.Write(new AppRule(new AppMatcher(MatchKind.Name, name), path)));

    private static string WithEnding(string name, SystemKind system) =>
        system != SystemKind.Windows || HasEnding(name) ? name : name + ".exe";

    private static bool HasEnding(string name) => name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);

    private static bool IsOtherBrowser(string file) =>
        OtherBrowsers.Contains(HasEnding(file) || file.EndsWith(".app", StringComparison.OrdinalIgnoreCase) ? file[..^4] : file, StringComparer.OrdinalIgnoreCase);

    // A blank also ends a name if a whole path follows. It must be the first of its row, or a long row takes forever.
    [GeneratedRegex("""[,;\t]+|(?<=\.exe"?)\s+|(?<!\s)\s+(?=/)""", RegexOptions.IgnoreCase)]
    private static partial Regex Separators();
}
