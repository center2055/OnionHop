using System.Collections.Frozen;
using System.Collections.Immutable;
using OnionHop.App.Languages;

namespace OnionHop.App.Settings;

/// <param name="Rows">Those to show.</param>
/// <param name="Others">Settings of OnionHop 3 that are not on the page, with what became of them.</param>
internal sealed record SearchHits(FrozenSet<RowId> Rows, ImmutableArray<OtherSetting> Others);

/// <param name="Title">As people know it.</param>
/// <param name="Text">What became of it.</param>
internal sealed record OtherSetting(string Title, string Text);

/// <summary>
/// Finds settings in all parts of the page: by their name, by what stands below it, by the names that they had in OnionHop 3
/// in all its languages, and by plain words. People read help in English and use the app in their own language.
/// </summary>
internal static class SettingsSearch
{
    /// <summary>With one or two letters nearly everything that is gone would be a hit.</summary>
    private const int ShortestForOthers = 3;

    /// <summary>The key of what became of a setting that is not on the page.</summary>
    private static readonly FrozenDictionary<string, string> Fates = new Dictionary<string, string>
    {
        ["dns"] = "settings.goneNames",
        ["udp"] = "settings.goneUdp",
        ["colour"] = "settings.goneColour",
        ["discord"] = "settings.goneDiscord",
        ["scanner"] = "settings.goneScanner",
        ["xray"] = "settings.goneXray",
        ["strictRoute"] = "import.strictRouteStaysOn",
        ["helper"] = "import.helperStartsWhenNeeded",
        ["refresh"] = "import.refreshesItself",
        ["middle"] = "import.middleRelay",
        ["details"] = "import.homeShowsIt",
        ["website"] = "import.linkOnHome",
        ["source"] = "import.oneBridgeSource",
        ["torOnly"] = "settings.later",
        ["splitTunnel"] = "settings.later",
        ["siteRules"] = "settings.later",
        ["volunteer"] = "settings.later",
        ["onions"] = "settings.later",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <param name="typed">With at least one letter.</param>
    /// <param name="rows">All rows with what they say now.</param>
    /// <param name="texts">The words.</param>
    public static SearchHits Find(string typed, IReadOnlyDictionary<RowId, RowUi> rows, Texts texts)
    {
        var words = Countries.Plain(typed).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var hits = SettingsTable.Rows.Where(row => Fits(texts[SettingsTable.TitleOf(row.Group)]) || IsHit(row, rows[row.Id])).ToList();

        // A row that belongs to another one says little alone, and it is not there at all while that one is off.
        var above = hits.Select(row => row.Under).OfType<RowId>();
        return new SearchHits(
            hits.Select(row => row.Id).Concat(above).Where(row => rows[row].IsThere).ToFrozenSet(),
            string.Concat(words).Length < ShortestForOthers ? [] : [.. SettingNames.All.Where(name => Fates.ContainsKey(name.Key) && name.Names.Any(Fits)).DistinctBy(name => name.Key).Select(name => new OtherSetting(name.In(texts.Language), texts[Fates[name.Key]]))]);

        bool IsHit(SettingsRow row, RowUi ui) =>
            Fits(ui.Title) || Fits(ui.Hint ?? "") || SettingNames.All.Any(name => name.Key == (row.Setting?.Key ?? $"{row.Id}") && name.Names.Any(Fits));

        bool Fits(string text) => Countries.Plain(text) is var plain && words.All(word => plain.Contains(word, StringComparison.Ordinal));
    }
}
