using System.Collections.Immutable;
using OnionHop.App.Languages;
using OnionHop.Core.Connecting;
using OnionHop.Core.Import;
using OnionHop.Core.Settings;

namespace OnionHop.App.Home;

/// <summary>What takes the place of Home for a moment: help that needs more than two sentences, or what came from 3.x.</summary>
/// <param name="Title">What it is about.</param>
/// <param name="Text">Why it is there.</param>
/// <param name="Heading">Above the steps.</param>
/// <param name="Steps">One after the other, or a plain list.</param>
/// <param name="Values">To copy.</param>
/// <param name="After">What to know afterwards.</param>
/// <param name="Buttons">Below it, the best one first. Each leads back to Home, unless the sheet goes on.</param>
internal sealed record HomeSheet(string Title, string Text, string Heading, ImmutableArray<SheetStep> Steps, ImmutableArray<CopyLine> Values, string After, ImmutableArray<HomeButton> Buttons)
{
    /// <summary>A virus scanner that has taken Tor away. Only the user can tell it to stop.</summary>
    /// <param name="folder">Of OnionHop.</param>
    /// <param name="texts">The words.</param>
    public static HomeSheet Scanner(string folder, Texts texts) => Help(
        texts, "scanner", [texts["help.scannerLook"], texts["help.scannerBack"], texts["help.scannerAllow"]], [new CopyLine(texts["help.scannerFolder"], folder)], texts["help.scannerAfter"]);

    /// <param name="program">The bridge program.</param>
    /// <param name="texts">The words.</param>
    public static HomeSheet Firewall(string program, Texts texts) => Help(
        texts,
        "firewall",
        [texts["help.firewallLook"], texts["help.firewallAllow"]],
        [new CopyLine(texts["help.firewallProgram"], Path.GetFileName(program)), new CopyLine(texts["help.firewallFolder"], Path.GetDirectoryName(program) ?? "")],
        "");

    /// <summary>What to type into a browser. The ports are those of the connection, or those that the next one gets.</summary>
    public static HomeSheet Browser(Snapshot now, AppSettings settings, Texts texts)
    {
        var sheet = Help(
            texts,
            "manual",
            [],
            [
                new CopyLine(texts["help.manualSocks"], HomeText.PlaceOfPort(now.Ports?.Socks ?? settings.Get(SettingsRegistry.SocksPort))),
                .. (now.Ports is { } ports ? ports.Http : settings.Get(SettingsRegistry.HttpPort)) is { } http ? [new CopyLine(texts["help.manualHttp"], HomeText.PlaceOfPort(http))] : Array.Empty<CopyLine>(),
            ],
            texts["help.manualAfter"]);

        // With a connection there is nothing to try again.
        return now.State is ConnectionState.Connected ? sheet with { Buttons = [Back(texts["common.close"])] } : sheet;
    }

    /// <summary>What was taken over from 3.x, and one sentence for each kind of thing that is different now.</summary>
    public static HomeSheet Import(ImportReport report, Texts texts)
    {
        var damaged = report.Rows.Count(row => row.Outcome == ImportOutcome.Unreadable);
        var reasons = report.Rows.Where(row => row.Outcome is ImportOutcome.Changed or ImportOutcome.Gone).Select(row => row.Reason).OfType<ImportReason>().Distinct().Order();
        var changes = reasons.Select(reason => new SheetStep("•", texts[KeyOf(reason)])).ToImmutableArray();
        return new HomeSheet(
            texts["import.title"],
            string.Join(' ', new[]
            {
                texts[report.DamagedFiles.IsEmpty ? "first.taken" : "import.partly"],
                Counted("import.bridges", report.NewBridges),
                Counted("import.unusable", report.UnusableBridges),
                Counted("import.onions", report.NewOnionAddresses),
                Counted("import.damaged", damaged),
                report.DamagedFiles.IsEmpty ? "" : texts.Say("import.files", string.Join(", ", report.DamagedFiles)),
            }.Where(sentence => sentence.Length > 0)),
            changes.IsEmpty ? "" : texts["import.changes"],
            changes,
            [],
            texts["first.later"],
            [Back(texts["import.done"])]);

        string Counted(string key, int number) => number == 0 ? "" : texts.Count(key, number);
    }

    internal static string KeyOf(ImportReason reason) => $"import.{char.ToLowerInvariant($"{reason}"[0])}{$"{reason}"[1..]}";

    private static HomeSheet Help(Texts texts, string name, ImmutableArray<string> steps, ImmutableArray<CopyLine> values, string after) =>
        new(texts[$"help.{name}Title"], texts[$"help.{name}Text"], "", [.. steps.Select((step, i) => new SheetStep($"{texts.Language.Number(i + 1)}.", step))], values, after, [new HomeButton(HomeAction.Connect, texts["button.again"], IsNext: true)]);

    private static HomeButton Back(string word) => new(HomeAction.CloseSheet, word, IsNext: true);
}

/// <param name="Mark">Its number, or a dot.</param>
/// <param name="Text">What to do.</param>
internal sealed record SheetStep(string Mark, string Text);
