using System.Collections.Immutable;
using OnionHop.App.Home;
using OnionHop.App.Languages;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;

namespace OnionHop.App.Bridges;

/// <summary>What the page is about right now.</summary>
/// <param name="System">Some sentences are not the same on every system.</param>
/// <param name="Now">The connection.</param>
/// <param name="Settings">What the user has chosen.</param>
/// <param name="Own">Their list.</param>
/// <param name="IsPublic">The list on the page has public bridges.</param>
/// <param name="Listed">How many bridges it has, also without the filter.</param>
/// <param name="Scan">The one that runs, or the last one. Null: there was none.</param>
/// <param name="News">What has just happened to the list. Null: nothing.</param>
/// <param name="Undo">Takes that back.</param>
/// <param name="Answering">Those of the list that have answered the last scan.</param>
/// <param name="Chosen">In the list.</param>
/// <param name="IsCopied">Just now.</param>
internal sealed record BridgesCase(
    SystemKind System, Snapshot Now, AppSettings Settings, OwnBridges Own, bool IsPublic, int Listed, ScanState? Scan, Foot? News, Undo? Undo,
    ImmutableArray<OwnBridge> Answering, ImmutableArray<OwnBridge> Chosen, bool IsCopied)
{
    public HomeCase Home => new(Now, Settings, new HomeFacts { System = System });

    /// <summary>Of the list that the page shows.</summary>
    public ScanState? ScanHere => Scan?.IsPublic == IsPublic ? Scan : null;

    public bool IsScanning => Scan is { IsOver: false };

    /// <summary>It stands or is being made, so a change of the way begins it again.</summary>
    public bool HasConnection => Now.State is not (ConnectionState.Off or ConnectionState.Failed or ConnectionState.Disconnecting);

    /// <summary>Exactly these are used already.</summary>
    public bool AreOnlyChosenUsed =>
        Settings.Get(SettingsRegistry.Bridges) == BridgeUse.Own && Own.All.Where(bridge => bridge.IsOn && RowText.UsableLine(bridge) is not null).Identities().SetEquals(Chosen.Identities());
}

/// <summary>Everything that the page says. The view draws it and decides nothing.</summary>
internal static class BridgesText
{
    /// <summary>From here on nobody should wait until a connect has tried them all.</summary>
    public const int Many = 25;

    public static BridgesUi From(BridgesCase page, Texts texts) => new(
        WayOf(page, texts),
        page.IsScanning,
        ScanLineOf(page, texts),
        texts[page.IsPublic ? "bridge.public" : "way.yours"],
        page.IsPublic,
        Reconnects: WhatReconnects(page, texts),
        Empty: texts[page.Listed == 0 && !page.IsPublic ? "bridge.empty" : "bridge.noneOfType"],
        Foot: FootOf(page, texts),
        Fronts: page.Settings.Get(SettingsRegistry.Fronts).Count(front => front.IsOn) is var fronts and > 0 ? texts.Language.Number(fronts) : texts["bridge.frontsNone"]);

    /// <summary>What was wrong with the computer or the network, so that no bridge could be asked.</summary>
    public static string WhyNot(BridgesCase page, ReasonCode why, Texts texts)
    {
        var (headline, sentence) = HomeText.ReasonIn(page.Home, why, texts);
        return $"{headline}. {sentence}";
    }

    /// <summary>The button below the list that takes the way or the bridge in use away. Otherwise what else here does that.</summary>
    private static string WhatReconnects(BridgesCase page, Texts texts)
    {
        if (!page.HasConnection) return "";
        var isOwnUsed = page.Settings.Get(SettingsRegistry.Bridges) == BridgeUse.Own;
        if (isOwnUsed && page.Now.State is not ConnectionState.Connected) return texts["bridge.beginsAgain"];
        if (FootOf(page, texts).Buttons.FirstOrDefault(button => TakesAway(button.Action)) is { } button) return texts.Say("bridge.useReconnects", button.Text);
        return isOwnUsed ? texts[page.Now.Route.KnowsBridge ? "bridge.reconnects" : "bridge.anyReconnects"] : "";

        bool TakesAway(BridgesAction action) => action switch
        {
            BridgesAction.UseOnlyChosen => !isOwnUsed || !page.Chosen.Any(IsInUse),
            BridgesAction.UseOnlyAnswering => !isOwnUsed || !page.Answering.Any(IsInUse),
            BridgesAction.Undo => isOwnUsed && page.Undo is { } undo && (undo.Way is not (null or BridgeUse.Own) || TakesBridgeAway(undo.In(page.Own))),
            _ => false,
        };

        bool IsInUse(OwnBridge bridge) => bridge.Line is { } line && page.Now.Route.IsThrough(line);
        bool TakesBridgeAway(OwnBridges next) => page.Own.Usable.Any(page.Now.Route.IsThrough) && !next.Usable.Any(page.Now.Route.IsThrough);
    }

    private static HomePick WayOf(BridgesCase page, Texts texts)
    {
        var way = HomePicks.Way(page.Home, texts);
        if (way.IsLive || page.Settings.Get(SettingsRegistry.Bridges) != BridgeUse.Own) return way;

        // The choice stays what it is, also with an empty list (#70). Then the page has to say that nothing can come of it.
        var isUsable = page.Own.All.Any(bridge => bridge.IsOn && RowText.UsableLine(bridge) is not null);
        return way with { Hint = texts[isUsable ? "bridge.fromList" : "bridge.noneUsable"] };
    }

    private static string ScanLineOf(BridgesCase page, Texts texts) => page.Scan switch
    {
        null => "",
        { Problem: { } problem } => HomeText.ReasonIn(page.Home, problem, texts).Headline,
        { IsPublic: true } scan => texts.Say("bridge.searched", scan.Tested, scan.Answered),
        var scan => texts.Say("bridge.scanned", scan.Tested, scan.Total, scan.Answered),
    };

    private static Foot FootOf(BridgesCase page, Texts texts) => page switch
    {
        { Chosen: [var bridge] } => new Foot(bridge.Line is { } line ? BridgeAddress.Of(line) : bridge.Text, Actions(page, texts), IsAddress: true),
        { Chosen.Length: > 1 } => new Foot(texts.Count("bridge.chosen", page.Chosen.Length), Actions(page, texts)),
        { News: { } news } => news,
        { ScanHere: { IsOver: true } scan } => AfterScan(page, scan, texts),
        { Listed: 0 } or { IsPublic: true } => Foot.Nothing,
        _ when page.Own.All.Count(bridge => bridge is { IsOn: true, Test: null }) >= Many => new Foot(texts["bridge.many"], []),
        _ => new Foot(texts["bridge.choose"], []),
    };

    private static ImmutableArray<BridgesButton> Actions(BridgesCase page, Texts texts)
    {
        var usable = page.Chosen.Where(bridge => RowText.UsableLine(bridge) is not null).ToList();
        var buttons = new List<BridgesButton>();
        if (usable.Count > 0 && !page.IsScanning) buttons.Add(new BridgesButton(BridgesAction.Test, texts["bridge.test"]));
        buttons.Add(new BridgesButton(BridgesAction.Copy, texts[page.IsCopied ? "button.copied" : "edit.copy"]));
        if (page.IsPublic) buttons.Add(new BridgesButton(BridgesAction.AddChosen, texts["bridge.addThese"]));
        if (usable.Count > 0)
        {
            buttons.Add(!page.IsPublic && page.AreOnlyChosenUsed
                ? new BridgesButton(BridgesAction.UseAll, texts["bridge.useAll"])
                : new BridgesButton(BridgesAction.UseOnlyChosen, texts[page.Chosen.Length == 1 ? "bridge.useOne" : "bridge.useThese"]));
        }

        if (page.IsPublic) return [.. buttons];
        if (usable.Any(bridge => bridge.IsOn)) buttons.Add(new BridgesButton(BridgesAction.SwitchOff, texts["bridge.switchOff"]));
        else if (usable.Count > 0) buttons.Add(new BridgesButton(BridgesAction.SwitchOn, texts["bridge.switchOn"]));
        if (page.Chosen.Length == 1) buttons.Add(new BridgesButton(BridgesAction.Change, texts["bridge.change"]));
        buttons.Add(new BridgesButton(BridgesAction.Delete, texts["edit.delete"]));
        return [.. buttons];
    }

    private static Foot AfterScan(BridgesCase page, ScanState scan, Texts texts)
    {
        if (scan.Problem is { } problem)
        {
            return new Foot(HomeText.ReasonIn(page.Home, problem, texts).Sentence, problem == ReasonCode.ClockWrong ? [new BridgesButton(BridgesAction.SetClock, texts["button.clock"], IsNext: true)] : []);
        }

        // Without an answer there is nothing to offer, and nobody may take a silent list for a dead one (#74).
        var leftOut = scan.HasNamesInTunnel ? texts["bridge.notInTunnel"] : "";
        if (scan.Answered == 0) return new Foot(scan.Tested == 0 ? leftOut : $"{texts["bridge.doubt"]} {leftOut}".TrimEnd(), []);
        var use = new BridgesButton(BridgesAction.UseOnlyAnswering, texts["bridge.useThese"], IsNext: true);
        return new Foot(
            $"{texts[scan.IsDoubtful ? "bridge.doubt" : page.IsPublic ? "bridge.offerPublic" : "bridge.offer"]} {leftOut}".TrimEnd(),
            page.IsPublic ? [use, new BridgesButton(BridgesAction.AddAnswering, texts["bridge.addThese"])] : [use]);
    }
}
