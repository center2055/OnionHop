using System.Net;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input.Platform;
using Avalonia.VisualTree;
using OnionHop.App.Home;
using OnionHop.App.Shell;
using OnionHop.App.Tests.Home;
using OnionHop.App.Tests.Look;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;
using OnionHop.Tunnel;

namespace OnionHop.App.Tests.Logs;

/// <summary>What somebody sends who asks for help. People post it in public, and censors read it there (#81, #98).</summary>
public sealed class ReportPageTests
{
    private const string Print = "0123456789ABCDEF0123456789ABCDEF01234567";
    private const string Cert = "a+/0Za+/0Za+/0Za+/0Za+/0Za+/0Za+/0Za+/0Za+/0Za+/0Za+/0Za+/0Za+/0Za+/0Z";
    private const string Bridge = $"obfs4 192.0.2.77:443 {Print} cert={Cert} iat-mode=0";

    /// <summary>No part of them may be in the report, in no case and nowhere.</summary>
    private static readonly IReadOnlyList<string> Secrets =
    [
        "192.0.2", "203.0.113", "2001:db8", Print[..12], Cert[..12], "obfs4 1", "hunter2", "janeslogin", "jane", "Jane Doe", "visited.example", "front.example", "office.internal", "hidden.onion",
        "kestrel", "tulip", "secretapp", "homeadapter", "NL\n", "chosen.txt",
    ];

    [AvaloniaFact]
    public async Task Nothing_that_could_hurt_somebody_is_in_the_report_from_wherever_it_comes()
    {
        await using var bench = await LogsPageTests.ShowAsync(PoisonedSettings());
        bench.Data.Bridges.Update(_ => OwnBridges.Empty.Add(OwnBridges.Read(Bridge)));

        // A connection that breaks with everything in its reasons.
        var poison = new Reason(ReasonCode.ConfigRefused, $"Tor refused {Bridge} and [2001:db8::7]:443, front.example in {FoldersOfTheUser[0]}");
        bench.Connection.Refusal = poison;
        await bench.Home.DoCommand.ExecuteAsync(new HomeButton(HomeAction.Connect, ""));
        bench.Tell(Homes.Connected(isDirect: true) with { Ports = new LocalPorts(9050, 9080, [new IPEndPoint(IPAddress.Parse("192.0.2.12"), 9050)]) });
        bench.Tell(Homes.In(new ConnectionState.Reconnecting(poison, null, null)));
        var tries = new[] { Homes.Try(Way.Direct, AttemptResult.Failed, 5) with { Reason = poison }, Homes.Try(Homes.By(Transport.Obfs4), AttemptResult.Failed, 48) with { Number = 2, Reason = poison } };
        bench.Tell(Homes.In(new ConnectionState.Failed(FailureReport.Of(poison))) with { Attempts = [.. tries], Route = Homes.WithoutBridge });

        // And the programs that write whatever they like.
        foreach (var line in Lines) bench.Book.Add(line);
        foreach (var folder in FoldersOfTheUser) bench.Book.Add($"Tor: [warn] Could not open {folder}");
        LogsPageTests.Wait(bench);
        LogsPageTests.Page(bench).OpenReport();
        var report = LogsPageTests.Page(bench).Report!;

        foreach (var secret in Secrets) Assert.DoesNotContain(secret, report, StringComparison.OrdinalIgnoreCase);

        // It is still of use.
        foreach (var word in new[] { "OnionHop 3.99.0", "Failed: ConfigRefused", "obfs4: Failed at 48%, ConfigRefused", "way to Tor with own bridges", "chosen country for the exit", "upstreamProxy.login", "Could not open" }) Assert.Contains(word, report, StringComparison.Ordinal);

        // The same goes for the lines on the page and in the file.
        await LogsPageTests.Page(bench).ExportCommand.ExecuteAsync(null);
        foreach (var secret in Secrets)
        {
            Assert.DoesNotContain(secret, bench.Files.Written, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(LogsPageTests.Page(bench).Lines, line => line.Message.Contains(secret, StringComparison.OrdinalIgnoreCase));
        }
    }

    [AvaloniaFact]
    public async Task What_is_copied_is_exactly_what_is_shown()
    {
        await using var bench = await LogsPageTests.ShowAsync();
        bench.Tell(Homes.Failed(ReasonCode.NothingAnswered, Homes.Try(Way.Direct, AttemptResult.Failed, 5, ReasonCode.NothingAnswered)));
        var page = LogsPageTests.Page(bench);
        page.OpenReportCommand.Execute(null);
        bench.Settle();
        bench.IsClipboardHeld = true;
        await page.CopyCommand.ExecuteAsync(null);
        Assert.Equal("Copy", page.CopyText);
        bench.IsClipboardHeld = false;
        var shown = bench.Window.GetVisualDescendants().OfType<SelectableTextBlock>().Single(text => text.Name == "ReportText").Text;

        // What happens while somebody reads it is not in it.
        bench.Book.Add("Later");
        LogsPageTests.Wait(bench);
        await page.CopyCommand.ExecuteAsync(null);
        Assert.Equal(shown, await bench.Window.Clipboard!.TryGetTextAsync());
        Assert.Equal("Copied", page.CopyText);
        Assert.DoesNotContain("Later", shown, StringComparison.Ordinal);

        page.CloseReportCommand.Execute(null);
        bench.Settle();
        Assert.Null(page.Report);
    }

    /// <summary>The way that a user has who cannot connect.</summary>
    [AvaloniaFact]
    public async Task The_button_on_Home_opens_the_report_and_copies_nothing_yet()
    {
        await using var bench = await LogsPageTests.ShowAsync();
        bench.Window.Model.Page = PageKind.Home;
        bench.Tell(Homes.Failed(ReasonCode.EngineStopped));
        await bench.Home.DoCommand.ExecuteAsync(bench.Home.Ui.Buttons.Single(button => button.Action == HomeAction.CopyReport));
        bench.Settle();
        Assert.Equal(PageKind.Logs, bench.Window.Model.Page);
        Assert.Contains("Failed: EngineStopped", LogsPageTests.Page(bench).Report, StringComparison.Ordinal);
        Assert.Null(await bench.Window.Clipboard!.TryGetTextAsync());

        // Whoever comes back later wants the log.
        bench.Window.Model.Page = PageKind.Home;
        bench.Window.Model.Page = PageKind.Logs;
        Assert.Null(LogsPageTests.Page(bench).Report);
    }

    private static IReadOnlyList<string> FoldersOfTheUser { get; } = ["/home/jane/.config/onionhop/chosen", @"C:\Users\Jane Doe\AppData\Roaming\OnionHop\chosen", "/Users/jane/Library/chosen"];

    private static IReadOnlyList<string> Lines { get; } =
    [
        $"Tor: [notice] new bridge descriptor 'kestrelbridge' (fresh): ${Print}~kestrelbridge at 192.0.2.77",
        $"Bridge program: dial tcp [2001:db8::7]:443: connection refused, args cert={Cert}",
        "ArtiHop:  WARN artihop::tor: could not reach https://front.example/path?user=janeslogin",
        "The proxy http://janeslogin:hunter2@203.0.113.9:8080 gives no answer",
        "Tor: [info] connection_ap_handshake_rewrite: Client asked for visited.example:443",
        "Tor: [warn] Socks5ProxyPassword hunter2 is too long",
    ];

    private static AppSettings PoisonedSettings() => Stage.Settings()
        .With(SettingsRegistry.Bridges, BridgeUse.Own)
        .With(SettingsRegistry.UpstreamAddress, new ProxyAddress("office.internal", 8080))
        .With(SettingsRegistry.UpstreamType, UpstreamProxyType.Https)
        .With(SettingsRegistry.UpstreamLogin, new ProxyLogin("janeslogin", "hunter2"))
        .With(SettingsRegistry.Sites, [new SiteRule(SiteKind.Domain, "visited.example", TrafficPath.Direct)])
        .With(SettingsRegistry.Apps, [Homes.App("secretapp.exe", TrafficPath.Tor)])
        .With(SettingsRegistry.ShareInterface, "homeadapter")
        .With(SettingsRegistry.ExitCountry, "NL")
        .With(SettingsRegistry.EntryRelay, Print);
}
