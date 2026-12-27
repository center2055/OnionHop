using System.Collections.Immutable;
using OnionHop.App.Home;
using OnionHop.App.Languages;
using OnionHop.Core.Bridges;
using OnionHop.Core.Bridges.Supply;

namespace OnionHop.App.Bridges;

/// <summary>What takes the place of the page while somebody asks Tor for bridges or loads the public lists.</summary>
/// <param name="Title">What it is about.</param>
/// <param name="Text">What will happen, or what has come.</param>
/// <param name="Bridges">That Tor has sent and that are not in the list yet.</param>
/// <param name="Warning">Something that has to be done first. Nothing: there is nothing.</param>
/// <param name="Buttons">The best one first.</param>
internal sealed record TorSheet(string Title, string Text, ImmutableArray<RowUi> Bridges, string Warning, ImmutableArray<BridgesButton> Buttons)
{
    /// <summary>Without a connection the provider sees the visit, so the user hears of it before anything is sent (3.9, 3.11).</summary>
    public static TorSheet Before(BridgesAction action, Texts texts) => action == BridgesAction.AskTor
        ? new TorSheet(texts["button.ask"], texts["bridges.ask"], [], "", [Ask(texts)])
        : new TorSheet(texts["bridge.load"], texts["bridges.load"], [], "", [Load(texts)]);

    /// <param name="news">Where it stands. The lists have no sheet, because their bridges stand on the page.</param>
    /// <param name="page">For the words of a reason, and for the list.</param>
    /// <param name="country">Where Tor thinks that the user is. Null: nobody knows.</param>
    /// <param name="texts">The words.</param>
    public static TorSheet Of(BridgeNews news, BridgesCase page, string? country, Texts texts)
    {
        return news switch
        {
            BridgeNews.Asking => Sheet(texts["bridges.asking"], Cancel(texts)),
            BridgeNews.Loading => Sheet(texts["bridges.loading"], Cancel(texts)) with { Title = texts["bridge.load"] },
            BridgeNews.FromTor { Answer: TorsAnswer.Bridges { Lines.IsEmpty: true } } => Sheet(texts["bridges.none"], Load(texts)),
            BridgeNews.FromTor { Answer: TorsAnswer.Bridges got } => WithBridges(got),
            BridgeNews.FromTor { Answer: TorsAnswer.NoAnswer { Why: { } why } } => Sheet(BridgesText.WhyNot(page, why.Code, texts), Ask(texts)),
            _ => Sheet(texts["bridges.noAnswer"], Ask(texts), Load(texts) with { IsNext = false }),
        };

        TorSheet Sheet(string text, params ImmutableArray<BridgesButton> buttons) => new(texts["button.ask"], text, [], "", buttons);

        TorSheet WithBridges(TorsAnswer.Bridges got)
        {
            var fresh = NewOf(got, page.Own);
            ImmutableArray<BridgesButton> clock = got.IsClockWrong ? [new BridgesButton(BridgesAction.SetClock, texts["button.clock"])] : [];
            var sheet = fresh.IsEmpty
                ? Sheet(texts["bridge.nothingNew"], [new BridgesButton(BridgesAction.CloseSheet, texts["common.close"], IsNext: true), .. clock])
                : Sheet(country is null ? "" : texts.Say("bridge.forCountry", texts.Language.CountryName(country)), [new BridgesButton(BridgesAction.AddFromTor, texts["bridge.add"], IsNext: true), .. clock]) with
                {
                    Title = texts["bridge.torHas"],
                    Bridges = [.. fresh.Select(bridge => RowText.Of(new RowCase(bridge, IsInUse: false, IsTesting: false, IsCopied: false, DaysSinceTest: 0), texts))],
                };
            return sheet with { Warning = got.IsClockWrong ? texts["bridges.clock"] : "" };
        }
    }

    public static ImmutableArray<OwnBridge> NewOf(TorsAnswer.Bridges got, OwnBridges own) =>
        [.. got.Lines.Select(line => new OwnBridge(line.Raw)).ExceptBy(own.All.Identities(), bridge => bridge.Identity)];

    private static BridgesButton Ask(Texts texts) => new(BridgesAction.AskTor, texts["button.ask"], IsNext: true);

    private static BridgesButton Load(Texts texts) => new(BridgesAction.LoadLists, texts["bridge.load"], IsNext: true);

    private static BridgesButton Cancel(Texts texts) => new(BridgesAction.CloseSheet, texts["common.cancel"]);
}
