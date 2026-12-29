using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using OnionHop.App.Home;
using OnionHop.App.Languages;
using OnionHop.Core.Connecting;
using OnionHop.Core.Import;

namespace OnionHop.App.Tests.Languages;

/// <summary>The files with the texts. What is wrong in one of them is found here and not by the people who read it.</summary>
public sealed partial class LanguageFilesTests
{
    /// <summary>The drawing has no Persian words for these. Until somebody writes them they are English.</summary>
    private static readonly IReadOnlyList<string> NotInPersianYet =
        ["nav.pages", "tray.open", "window.minimize", "window.maximize", "window.restore", "search.clear",
        "home.awayOffline", "home.onMostSites", "home.tooSoon", "home.oldRoute", "home.proxyIsNotSet", "home.proxyTaken", "home.noDesktop", "home.otherExit", "home.notTaken", "home.later", "home.hole", "home.wasOpen", "home.appsBlockedHead", "home.appsBlockedText", "note.noNames", "note.torOnly", "home.torOnlyHead", "home.torOnlyText", "home.torOnlyOpen", "home.torOnlyAll", "home.noTunnelHead", "home.noTunnelText", "home.tunnelBack", "home.wereOutside", "home.foreignProxy", "home.onlyOldIp", "home.listsLeftOut", "home.signInOff", "home.chooseApps", "note.sitesUnused", "note.oldApps", "note.someSites", "note.someAndSites", "note.othersAndSites", "reason.notInThisVersion", "explain.notInThisVersion", "reason.notUndone", "explain.notUndone", "reason.proxySettings", "explain.proxySettings", "explain.proxyAndSnowflake",
        "exit.oneRelay", "exit.later", "protect.proxyMissing", "protect.blockOff", "protect.blockApps", "choice.reconnects", "button.command",
        "home.closedHead", "home.closedText", "button.anyway", "address.copyShared",
        "address.artiHop", "address.askProxy", "address.ofProxy", "common.notSaved", "button.load",
        "bridges.title", "bridges.text", "bridges.ask", "bridges.load", "bridges.asking", "bridges.loading", "bridges.got", "bridges.none", "bridges.noAnswer", "bridges.clock", "bridges.loaded", "bridges.upToDate", "bridges.noList", "bridges.wayChanges",
        "bridge.noneUsable", "bridge.scanned", "bridge.searched", "bridge.public", "bridge.unusable", "bridge.daysAgo", "bridge.off", "bridge.copyOne", "bridge.empty", "bridge.many", "bridge.chosen", "bridge.test", "bridge.useThese", "bridge.addThese", "bridge.switchOff", "bridge.switchOn", "bridge.allGone", "bridge.changed", "bridge.used", "bridge.allUsed", "bridge.offer", "bridge.offerPublic", "bridge.doubt", "bridge.scanThem", "bridge.notInTunnel", "bridge.refused", "bridge.emptyFile", "bridge.fileProblem", "bridge.reconnects", "bridge.anyReconnects", "bridge.beginsAgain", "bridge.useReconnects", "bridge.known", "bridge.moreBad", "bridge.changeTitle", "bridge.line", "bridge.name", "bridge.save", "bridge.twice", "bridge.onlyOne", "bridge.nothingNew",
        "apps.ports", "apps.folder", "apps.none", "apps.full", "apps.routeTaken", "apps.onlyThis", "apps.removed", "apps.setDirect", "apps.byName", "apps.shared", "apps.ownTor", "apps.ownRoute", "apps.wholeFolder", "apps.onlyFile", "apps.store", "apps.pages", "apps.pagesToo", "apps.otherFirst", "apps.missing", "apps.ending", "apps.sidesApps", "apps.sidesComputer", "apps.sidesBrowser", "apps.torOnly", "apps.torOnlyBrowser", "apps.fromNext", "apps.soon", "apps.now", "apps.changing", "apps.notInThis", "apps.tunnelAway", "apps.notCertain", "apps.noneWithTor", "apps.twice", "apps.twiceByName", "apps.limits", "apps.countryNone", "apps.countryMissing", "apps.countryNoRoom", "apps.looking", "apps.noHit", "apps.addByName", "apps.addByNameHint", "apps.onlyStarts", "apps.fileProblem", "apps.sitesText", "apps.noSites", "apps.address", "apps.countryRule", "apps.category", "apps.kind", "apps.kindSite", "apps.kindCountry", "apps.kindCategory", "apps.kindCountryHint", "apps.kindCategoryHint", "apps.categoryExample", "apps.addDirect", "apps.addBlocked", "apps.badSite", "apps.badCategory", "apps.noCountryChosen", "apps.listMissing", "apps.listUnknown", "apps.listLeftOut", "apps.listsMissing",
        "import.title", "import.partly", "import.bridges", "import.unusable", "import.onions", "import.damaged", "import.files", "import.changes", "import.done",
        "settings.groupFiles", "settings.restoreHint", "settings.restoreDirect", "settings.reconnects", "settings.counts", "settings.nextTry", "settings.nextConnection", "settings.autoStartHint", "settings.closeToTrayHint", "settings.checkUpdatesHint", "settings.titleBarAlways", "settings.torOnlyNames", "settings.torOnlySystem", "settings.torOnlyAsks", "settings.torOnlyStaysOn", "settings.torOnlyStaysOff", "settings.torOnlyAgain", "settings.shareLater", "settings.clearLogHint", "settings.onlySocks", "settings.onlySocksHint", "settings.classicTorHint", "settings.artiHopHint", "settings.noLimit", "settings.somePortsHint", "settings.ports", "settings.portTaken", "settings.httpMoved", "settings.httpNone", "settings.shareGone", "settings.noSnowflake", "settings.upstreamAddress", "settings.upstreamMissing", "settings.upstreamUser", "settings.upstreamPassword", "settings.passwordHint", "settings.passwordSaved", "settings.passwordLost", "settings.optional", "settings.homeNetwork", "settings.homeNetworkHint", "settings.stackMixed", "settings.stackOnWindows", "settings.endings", "settings.endingsHint", "settings.onlyWith", "settings.onlyWithTwo", "settings.onlyWithBridge", "settings.ownStay", "settings.ampFront", "settings.relayChosen", "settings.artiDecides", "settings.artiCannot", "settings.needsExit", "settings.badNumber", "settings.samePort", "settings.badEntries", "settings.badRelay", "settings.badAddress", "settings.badUser", "settings.passwordAlone", "settings.later", "settings.volunteer", "settings.volunteerPeople", "settings.importAgain", "settings.importAgainHint", "settings.importText", "settings.importDo", "settings.importNothing", "settings.saveFile", "settings.saveFileHint", "settings.saveText", "settings.saveDo", "settings.saved", "settings.loadFile", "settings.loadFileHint", "settings.loadText", "settings.loadChanges", "settings.loadDo", "settings.loadBad", "settings.loadSame", "settings.loadUnread", "settings.loadLogin", "settings.loaded", "settings.deleteAll", "settings.deleteAllHint", "settings.deleteText", "settings.deleteSettings", "settings.deleteBridges", "settings.deleteOnions", "settings.deleteTor", "settings.deleteStays", "settings.deleteDo", "settings.deleteLeft", "settings.deleteLeftText",
        "relays.speedTip", "relays.upToDate", "relays.notListed", "relays.noHit", "relays.noList", "relays.goesOn", "relays.fromToday", "relays.age", "relays.renews", "relays.noAnswer", "relays.artiHop", "relays.artiHopFirst",
        "logs.empty", "logs.saved", "logs.notSaved", "logs.detailUntil", "logs.onlyTor", "logs.report", "logs.reportHint",
        "about.linksThroughTor", "about.licencesText", "about.check", "about.checkAnyway", "about.openPage", "about.asking", "about.upToDate", "about.noAnswer", "about.wouldBeSeen", "about.notNow", "news.anew", "news.anewText", "news.home", "news.homeText", "news.tries", "news.triesText", "news.apps", "news.appsText", "news.report", "news.reportText", "news.check", "news.checkText",
        "about.proxyWouldBeSeen",
        .. Enum.GetValues<ImportReason>().Select(HomeSheet.KeyOf)];

    public static TheoryData<string> Codes => [.. Language.All.Select(language => language.Code)];

    [Fact]
    public void All_languages_of_3x_are_there_and_no_other_file() => Assert.Equal(
        ["azb.json", "ckb.json", "de.json", "en.json", "fa.json", "fr.json", "ru.json", "zh.json"],
        typeof(Texts).Assembly.GetManifestResourceNames().Where(name => name.EndsWith(".json", StringComparison.Ordinal)).Order(StringComparer.Ordinal));

    [Theory]
    [MemberData(nameof(Codes))]
    public void No_text_is_there_twice(string code) => Assert.Empty(Keys(File(code)).GroupBy(key => key).Where(same => same.Count() > 1).Select(same => same.Key));

    [Theory]
    [MemberData(nameof(Codes))]
    public void Every_text_exists_in_English_too(string code) => Assert.Empty(Keys(File(code)).Except(Keys(File("en"))));

    [Theory]
    [MemberData(nameof(Codes))]
    public void No_text_is_empty(string code) => Assert.DoesNotContain(Entries(File(code)).Values, string.IsNullOrWhiteSpace);

    [Theory]
    [MemberData(nameof(Codes))]
    public void Every_text_has_the_same_places_for_values_as_in_English(string code)
    {
        var english = Entries(File("en"));
        var wrong = Entries(File(code)).Where(entry => !Places(entry.Value).SequenceEqual(Places(english[entry.Key]))).Select(entry => entry.Key);

        Assert.Empty(wrong);
    }

    /// <summary>One page had straight quotes and the next one curly ones.</summary>
    [Theory]
    [MemberData(nameof(Codes))]
    public void Every_text_has_the_quotes_of_the_house(string code) =>
        Assert.Empty(Entries(File(code)).Where(entry => entry.Value.Contains('"')).Select(entry => entry.Key));

    /// <summary>The pages were written by several people. Whoever reads another word looks for another thing.</summary>
    [Theory]
    [InlineData("System-Proxy", "Systemproxy")]
    [InlineData("Fingerprint", "Fingerabdr")]
    public void German_has_one_word_for_one_thing(string word, string other)
    {
        var texts = Entries(File("de")).Values;

        Assert.Contains(texts, text => text.Contains(word, StringComparison.Ordinal));
        Assert.DoesNotContain(texts, text => text.Contains(other, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void German_has_every_text() => Assert.Empty(Keys(File("en")).Except(Keys(File("de"))));

    [Fact]
    public void Persian_has_every_text_that_the_drawing_has() =>
        Assert.Equal(NotInPersianYet.Order(), WithoutForms(Keys(File("en"))).Except(WithoutForms(Keys(File("fa")))).Order());

    /// <summary>A language without a form of its own for "one" or "none" takes "many" for it.</summary>
    [Theory]
    [MemberData(nameof(Codes))]
    public void Every_text_with_forms_has_the_one_for_many(string code)
    {
        var keys = Keys(File(code)).ToHashSet();

        Assert.All(WithoutForms(keys), key => Assert.True(keys.Contains(key) || keys.Contains($"{key}.many"), key));
    }

    [Fact]
    public void Every_text_that_the_app_asks_for_exists()
    {
        var known = WithoutForms(Keys(File("en"))).ToHashSet();
        var groups = known.Select(key => key.Split('.')[0]).ToHashSet();

        var asked = Asked().Where(key => groups.Contains(key.Split('.')[0])).ToList();

        Assert.True(asked.Count > 20, "A test that looks at nothing is always green.");
        Assert.Empty(asked.Except(known));
    }

    [Fact]
    public void Every_text_is_shown_somewhere() => Assert.Empty(WithoutForms(Keys(File("en"))).Except(Asked()));

    [Fact]
    public void The_checks_above_find_what_they_look_for()
    {
        const string file = """{ "a": "x {0}", "a": "y", "b": { "one": "{0}", "many": "{0}" } }""";

        Assert.Equal(["a", "a", "b.one", "b.many"], Keys(file));
        Assert.Equal(["{0}", "{1}"], Places("{1} of {0} and {1}"));
    }

    private static IEnumerable<string> Asked() =>
        AppSource.Read(".axaml").SelectMany(file => InLook().Matches(file.Text))
            .Concat(AppSource.Read(".cs").SelectMany(file => InCode().Matches(file.Text)))
            .Select(match => match.Groups[1].Value)
            .Concat(AskedForReasons())
            .Concat(Enum.GetValues<ImportReason>().Select(HomeSheet.KeyOf))
            .Concat(AskedForHelp())
            .Distinct();

    /// <summary>These keys are made of the names of the reasons, so they stand nowhere in the code.</summary>
    private static IEnumerable<string> AskedForReasons() =>
        from code in Enum.GetValues<ReasonCode>()
        where code != ReasonCode.Canceled
        from ending in (code switch
        {
            ReasonCode.NothingAnswered or ReasonCode.NoConnectionToBridge or ReasonCode.HandshakeNotFinished => ",Direct",
            ReasonCode.PinnedFirstRelayUnavailable => ",Country",
            _ => "",
        }).Split(',')
        from part in "reason,explain".Split(',')
        select $"{part}.{HomeText.NameOf(code)}{ending}";

    private static IEnumerable<string> AskedForHelp() => from name in "scanner,firewall,manual".Split(',') from part in "Title,Text".Split(',') select $"help.{name}{part}";

    private static IEnumerable<string> WithoutForms(IEnumerable<string> keys) => keys.Select(key => string.Join('.', key.Split('.')[..2])).Distinct();

    private static List<string> Places(string text) => [.. Place().Matches(text).Select(match => match.Value).Distinct().Order(StringComparer.Ordinal)];

    private static string File(string code)
    {
        using var reader = new StreamReader(typeof(Texts).Assembly.GetManifestResourceStream($"{code}.json")!);
        return reader.ReadToEnd();
    }

    private static Dictionary<string, string> Entries(string json) => Read(json).GroupBy(entry => entry.Key).ToDictionary(same => same.Key, same => same.Last().Text);

    private static IEnumerable<string> Keys(string json) => Read(json).Select(entry => entry.Key);

    /// <summary>Reads the file itself, because every reader that makes objects of it forgets the first one of two.</summary>
    private static List<(string Key, string Text)> Read(string json)
    {
        var entries = new List<(string, string)>();
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json));
        var path = new Stack<string>();
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.PropertyName) path.Push(reader.GetString()!);
            else if (reader.TokenType == JsonTokenType.String) entries.Add((string.Join('.', path.Reverse()), reader.GetString()!));
            if (reader.TokenType == JsonTokenType.String || (reader.TokenType == JsonTokenType.EndObject && path.Count > 0)) path.Pop();
        }

        return entries;
    }

    [GeneratedRegex(@"\{\d\}")]
    private static partial Regex Place();

    [GeneratedRegex(@"\{DynamicResource ([a-z]+\.[a-zA-Z0-9]+)\}")]
    private static partial Regex InLook();

    [GeneratedRegex(@"""([a-z]+\.[a-zA-Z0-9]+)""")]
    private static partial Regex InCode();
}
