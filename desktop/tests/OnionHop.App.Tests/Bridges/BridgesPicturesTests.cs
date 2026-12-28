using Avalonia.Headless.XUnit;
using OnionHop.App.Bridges;
using OnionHop.App.Tests.Look;
using OnionHop.App.Tests.Start;
using OnionHop.Core.Bridges.Supply;
using OnionHop.Core.Settings;
using Colours = OnionHop.Core.Settings.Theme;

namespace OnionHop.App.Tests.Bridges;

/// <summary>The page Bridges as it looked when somebody has last put it beside the drawing. See <see cref="StoredPicturesTests"/>.</summary>
public sealed class BridgesPicturesTests
{
    public static TheoryData<string, string, Colours, int, int, int> All => new()
    {
        { "empty", "en", Colours.Dark, 100, 1000, 680 },
        { "five", "en", Colours.Dark, 100, 1000, 680 },
        { "five", "de", Colours.Light, 100, 1000, 680 },
        { "five", "fa", Colours.Dark, 100, 1000, 680 },
        { "five", "en", Colours.Dark, 100, 1500, 960 },
        { "five", "en", Colours.Light, 100, 760, 560 },
        { "in use", "en", Colours.Dark, 100, 1000, 680 },
        { "in use", "fa", Colours.Light, 100, 1000, 680 },
        { "in use", "de", Colours.Dark, 150, 760, 1300 },
        { "in use", "en", Colours.Light, 150, 1500, 1020 },
        { "scan", "en", Colours.Dark, 100, 1000, 680 },
        { "after scan", "en", Colours.Dark, 100, 1000, 680 },
        { "after scan", "de", Colours.Light, 150, 1000, 680 },
        { "scan in tunnel", "de", Colours.Dark, 150, 760, 1300 },
        { "public", "en", Colours.Dark, 100, 1000, 680 },
        { "public", "de", Colours.Dark, 100, 760, 560 },
        { "bad lines", "en", Colours.Dark, 100, 1000, 680 },
        { "bad lines", "de", Colours.Light, 150, 760, 1300 },
        { "bad lines", "fa", Colours.Dark, 100, 760, 560 },
        { "change", "en", Colours.Dark, 100, 1000, 680 },
        { "from Tor", "de", Colours.Dark, 100, 1000, 680 },
        { "deleted", "en", Colours.Dark, 100, 1000, 680 },
    };

    [AvaloniaTheory]
    [MemberData(nameof(All))]
    public async Task It_looks_as_it_did(string state, string language, Colours theme, int textSize, int width, int height)
    {
        await using var bench = await AppBench.OpenAsync(Stage.Settings(language, theme, textSize).With(SettingsRegistry.Bridges, state == "in use" ? BridgeUse.Own : BridgeUse.Automatic));
        if (state != "empty") bench.Data.Bridges.Update(_ => BridgeSamples.Five);
        bench.Connection.Public = [.. BridgeSamples.Many(30).Split('\n').Select(BridgeSamples.Line)];
        bench.Show(width, height);
        Prepare(bench, state);
        StoredPicture.Compare($"bridges-{state.Replace(' ', '-')}-{language}-{theme}-{textSize}-{width}".ToLowerInvariant(), bench.Picture());
    }

    private static void Prepare(AppBench bench, string state)
    {
        var page = bench.Bridges;
        switch (state)
        {
            case "in use":
                bench.Tell(BridgeSamples.Through(BridgeSamples.Five.All[0].Text));
                page.Chosen.Select(0);
                break;
            case "scan" or "after scan":
                page.ScanCommand.Execute(null);
                bench.Connection.Scan!.Works(0, 96);
                bench.Connection.Scan.IsSilent(1);
                if (state == "scan") break;
                bench.Connection.Scan.Works(2, 48);
                bench.Connection.Scan.Works(3, 80);
                bench.Connection.Scan.IsSilent(4);
                bench.Connection.Scan.End();
                break;
            case "scan in tunnel":
                page.ScanCommand.Execute(null);
                bench.Connection.Scan!.IsSilent(1);
                bench.Connection.Scan.End(inTunnel: true);
                break;
            case "public":
                page.LoadCommand.Execute(null);
                page.DoCommand.Execute(((TorSheet)page.Sheet!).Buttons[0]);
                bench.Settle();
                page.ScanCommand.Execute(null);
                for (var i = 0; i < 12; i++)
                {
                    if (i % 4 == 1) bench.Connection.Scan!.Works(i, 40 + (i * 7));
                    else bench.Connection.Scan!.IsSilent(i);
                }

                bench.Connection.Scan!.End();
                break;
            case "bad lines":
                page.AddCommand.Execute(null);
                ((PasteBox)page.Sheet!).Text = $"{BridgeSamples.Obfs4("198.51.100.61:443", 6)}\nHere is another one\n{BridgeSamples.Obfs4("192.0.2.77", 7)}";
                break;
            case "change":
                page.Chosen.Select(1);
                page.DoCommand.Execute(page.Ui.Foot.Buttons.Single(button => button.Action == BridgesAction.Change));
                break;
            case "from Tor":
                bench.Connection.OnAskTor = _ => Task.FromResult<TorsAnswer?>(new TorsAnswer.Bridges([BridgeSamples.Line(BridgeSamples.Obfs4("198.51.100.61:443", 6)), BridgeSamples.Line(BridgeSamples.Obfs4("192.0.2.77:8443", 7))], IsClockWrong: true));
                page.AskCommand.Execute(null);
                page.DoCommand.Execute(((TorSheet)page.Sheet!).Buttons[0]);
                break;
            case "deleted":
                page.Chosen.Select(1);
                page.DeleteChosenCommand.Execute(null);
                break;
        }
    }
}
