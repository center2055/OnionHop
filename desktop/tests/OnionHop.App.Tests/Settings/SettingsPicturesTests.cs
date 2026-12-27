using System.Collections.Immutable;
using System.Net;
using System.Net.NetworkInformation;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using OnionHop.App.Settings;
using OnionHop.App.Shell;
using OnionHop.App.Tests.Home;
using OnionHop.App.Tests.Look;
using OnionHop.App.Tests.Start;
using OnionHop.Core.Connecting;
using OnionHop.Core.Net;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;
using Colours = OnionHop.Core.Settings.Theme;

namespace OnionHop.App.Tests.Settings;

/// <summary>The page Settings as it looked when somebody has last put it beside the drawing. See <see cref="StoredPicturesTests"/>.</summary>
public sealed class SettingsPicturesTests
{
    /// <summary>High enough to see a whole part, or as high as the window of most people.</summary>
    public static TheoryData<string, string, Colours, int, int, int> All => new()
    {
        { "general", "en", Colours.Dark, 100, 1000, 680 },
        { "general", "en", Colours.Dark, 100, 1000, 1300 },
        { "general", "fa", Colours.Dark, 100, 1000, 1300 },
        { "general", "de", Colours.Light, 100, 760, 560 },
        { "network", "en", Colours.Dark, 100, 1000, 1500 },
        { "network", "de", Colours.Light, 150, 1000, 680 },
        { "network", "de", Colours.Light, 100, 760, 1700 },
        { "network", "fa", Colours.Light, 150, 1500, 2300 },
        { "advanced", "en", Colours.Dark, 100, 1000, 1100 },
        { "advanced", "de", Colours.Dark, 150, 760, 1900 },
        { "computer", "en", Colours.Light, 100, 1000, 1100 },
        { "changed", "en", Colours.Dark, 100, 1000, 1700 },
        { "find", "en", Colours.Dark, 100, 1000, 680 },
        { "find", "fa", Colours.Light, 100, 760, 560 },
        { "old name", "en", Colours.Dark, 100, 1000, 680 },
        { "nothing", "de", Colours.Light, 100, 1000, 680 },
        { "wrong", "en", Colours.Dark, 100, 1000, 1500 },
        { "wrong", "de", Colours.Light, 150, 1000, 680 },
        { "restored", "en", Colours.Dark, 100, 1000, 1300 },
        { "load", "en", Colours.Dark, 100, 1000, 680 },
        { "delete", "de", Colours.Light, 100, 1000, 680 },
    };

    [AvaloniaTheory]
    [MemberData(nameof(All))]
    public async Task It_looks_as_it_did(string what, string language, Colours theme, int textSize, int width, int height)
    {
        await using var bench = await AppBench.OpenAsync(SettingsFor(what, Stage.Settings(language, theme, textSize, system: SystemKind.Windows)));
        bench.Cards = [new NetworkCard("Ethernet", "", NetworkInterfaceType.Ethernet, IsUp: true, HasGateway: true, [IPAddress.Parse("192.0.2.7")])];

        // On every system the same: the real one has this bar only on Windows.
        bench.Window.HasOwnBar = true;
        (bench.Window.MinWidth, bench.Window.MinHeight, bench.Window.Width, bench.Window.Height) = (0, 0, width, height);
        bench.Window.Show();
        bench.Tell(what == "changed" ? Homes.Connected() with { Ports = new LocalPorts(9150, 9080, [new IPEndPoint(IPAddress.Parse("192.0.2.7"), 9150)]) } : Homes.Connected());
        await OpenAsync(bench);
        await ShowAsync(bench, what);

        StoredPicture.Compare($"settings-{what.Replace(' ', '-')}-{language}-{theme}-{textSize}-{width}x{height}".ToLowerInvariant(), bench.Picture());
    }

    /// <summary>The page looks for the adapters beside the window, so there is something to wait for.</summary>
    internal static async Task OpenAsync(AppBench bench)
    {
        bench.Window.Model.Page = PageKind.Settings;
        await bench.Settings.LookingAround;
        bench.Settle();
    }

    private static AppSettings SettingsFor(string what, AppSettings settings) => what switch
    {
        "computer" => settings.With(SettingsRegistry.Coverage, CoverageMode.Computer).With(SettingsRegistry.OwnEndings, ImmutableArray.Create("intra.example", "corp.example")),
        "changed" => settings
            .With(SettingsRegistry.SocksPort, 9150)
            .With(SettingsRegistry.Bridges, BridgeUse.Snowflake)
            .With(SettingsRegistry.ExitCountry, "AT")
            .With(SettingsRegistry.AllowedPorts, ImmutableArray.Create(80, 443))
            .With(SettingsRegistry.UpstreamType, UpstreamProxyType.Socks5)
            .With(SettingsRegistry.UpstreamAddress, new ProxyAddress("proxy.example", 1080))
            .With(SettingsRegistry.UpstreamLogin, new ProxyLogin("jane", "secret")),
        _ => settings,
    };

    private static async Task ShowAsync(AppBench bench, string what)
    {
        var settings = bench.Settings;
        settings.MarkedTab = what switch
        {
            "network" or "changed" or "wrong" => SettingsTab.Network,
            "advanced" or "computer" => SettingsTab.Advanced,
            _ => SettingsTab.General,
        };
        settings.Search = what switch { "find" => "kill", "old name" => "dns", "nothing" => "Kaffee", _ => "" };
        if (what == "wrong") Rows.Type(bench, RowId.SocksPort, "99999");

        // A line that blinks would be there in one picture and not in the next.
        if (what == "wrong") Stage.Press(bench.Window, PhysicalKey.Tab, RawInputModifiers.Shift);
        if (what == "restored")
        {
            settings.RestoreOrUndoCommand.Execute(null);

            // Without a choice the colours are those of the computer, and so is the bar.
            bench.Data.Settings.Update(now => now.With(SettingsRegistry.Theme, Colours.Dark));
            bench.Settle();
            bench.Window.HasOwnBar = true;
        }

        if (what == "load") bench.Files.Text = SettingsCopy.Write(bench.Data.Settings.Current.With(SettingsRegistry.SocksPort, 9150).With(SettingsRegistry.Bridges, BridgeUse.Snowflake).With(SettingsRegistry.CloseToTray, false), SystemKind.Windows);
        if (what is "load" or "delete") await settings.Files.OpenAsync(what == "load" ? RowId.LoadFile : RowId.DeleteAll);
    }
}
