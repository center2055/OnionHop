using System.Collections.Immutable;
using OnionHop.App.Home;
using OnionHop.App.Languages;
using OnionHop.Core.Settings;

namespace OnionHop.App.Settings;

/// <summary>The questions before something happens to the files, and what became of it.</summary>
internal static class SettingsSheets
{
    public static HomeSheet TakeOver(SettingsFacts facts, Texts texts) =>
        Ask(texts["settings.importAgain"], texts["settings.importText"], "", [], facts.Connection.IsOn ? texts["choice.reconnects"] : "", [Next(HomeAction.TakeOverAgain, texts["settings.importDo"]), Cancel(texts)]);

    public static HomeSheet Save(Texts texts) =>
        Ask(texts["settings.saveFile"], texts["settings.saveText"], "", [], "", [Next(HomeAction.SaveSettings, texts["settings.saveDo"]), Cancel(texts)]);

    /// <summary>What a file would change, before anything is changed.</summary>
    /// <param name="file">Null: these are no settings.</param>
    /// <param name="ours">What counts now.</param>
    /// <param name="facts">For the words of the values.</param>
    /// <param name="texts">The words.</param>
    public static HomeSheet Load(SettingsInFile? file, AppSettings ours, SettingsFacts facts, Texts texts)
    {
        var title = texts["settings.loadFile"];
        if (file is null) return Say(title, texts["settings.loadBad"], texts);

        var unread = file.Unread.IsEmpty ? "" : texts.Say("settings.loadUnread", string.Join(", ", file.Unread));
        var changes = SettingsCopy.Changes(ours, file.Settings);
        if (changes.IsEmpty) return Say(title, texts["settings.loadSame"], texts) with { After = unread };

        var taken = SettingsCopy.Take(ours, file.Settings);
        var losesLogin = changes.Contains(SettingsRegistry.UpstreamLogin);
        return Ask(
            title,
            texts["settings.loadText"],
            texts["settings.loadChanges"],
            [.. changes.Where(setting => !setting.IsSecret).SelectMany(setting => WordsOf(setting, ours, taken, facts, texts)), .. losesLogin ? [texts["settings.loadLogin"]] : Array.Empty<string>()],
            string.Join(' ', new[] { unread, SettingsText.Reconnects(ours, taken, facts, texts) ? texts["settings.reconnects"] : "" }.Where(part => part.Length > 0)),
            [Next(HomeAction.UseFile, texts["settings.loadDo"]), Cancel(texts)]);
    }

    /// <summary>The harmless button comes first, because it has the keyboard when the sheet opens.</summary>
    public static HomeSheet Delete(SettingsFacts facts, Texts texts) => Ask(
        texts["settings.deleteAll"],
        texts["settings.deleteText"],
        "",
        [texts["settings.deleteSettings"], texts["settings.deleteBridges"], texts["settings.deleteOnions"], texts["settings.deleteTor"]],
        string.Join(' ', texts["settings.deleteStays"], SettingsText.TorOnlyStays(facts, texts)).TrimEnd(),
        [Cancel(texts), new HomeButton(HomeAction.DeleteStored, texts["settings.deleteDo"], IsNext: false)]);

    /// <summary>OnionHop has already ended its connection and cannot go on.</summary>
    public static HomeSheet Left(ImmutableArray<string> files, Texts texts) => Ask(
        texts["settings.deleteLeft"], texts["settings.deleteLeftText"], "", files, "", [Next(HomeAction.CloseSheet, texts["common.close"])]);

    public static HomeSheet Say(string title, string text, Texts texts) => Ask(title, text, "", [], "", [Next(HomeAction.CloseSheet, texts["common.close"])]);

    /// <summary>One setting can have two rows, and only the one that says something else is worth a line.</summary>
    private static IEnumerable<string> WordsOf(Setting setting, AppSettings ours, AppSettings taken, SettingsFacts facts, Texts texts)
    {
        var rows = SettingsTable.Rows.Where(row => row.Setting == setting && RowValues.Read(row, ours, facts.Usual) != RowValues.Read(row, taken, facts.Usual)).ToList();
        return rows.Count == 0 ? [texts[SettingsTable.NameOf(setting) ?? setting.Key]] : rows.Select(row => $"{texts[row.Title]}: {texts.Language.Isolated(SettingsText.WordsOf(row, taken, facts, texts))}");
    }

    private static HomeSheet Ask(string title, string text, string heading, ImmutableArray<string> points, string after, ImmutableArray<HomeButton> buttons) =>
        new(title, text, heading, [.. points.Select(point => new SheetStep("•", point))], [], after, buttons);

    private static HomeButton Next(HomeAction action, string word) => new(action, word, IsNext: true);

    private static HomeButton Cancel(Texts texts) => new(HomeAction.CloseSheet, texts["start.cancel"], IsNext: false);
}
