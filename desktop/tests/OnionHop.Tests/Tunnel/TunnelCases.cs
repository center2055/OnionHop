using System.Collections.Immutable;
using System.Net;
using OnionHop.Core.Covering;
using OnionHop.Tunnel;
using OnionHop.Tunnel.SingBox;

namespace OnionHop.Tests.Tunnel;

/// <summary>One plan per kind of rule. The configuration of each is stored in configs/, and GitHub shows it to the real sing-box.</summary>
internal static class TunnelCases
{
    private const string WindowsTor = @"C:\Users\Jane Doe\AppData\Local\OnionHop\tor";
    private const string LinuxTor = "/home/jane/.local/share/onionhop/tor";
    private const string MacTor = "/Users/jane/Library/Application Support/OnionHop/tor";

    public static IReadOnlyDictionary<string, (RoutingPlan Plan, TunnelEnvironment Environment)> All { get; } = Build();

    public static TunnelEnvironment Environment(TunnelSystem system) => new(
        system,
        system == TunnelSystem.MacOS ? "utun9" : "OnionHop",
        system switch
        {
            TunnelSystem.Windows => @"C:\ProgramData\OnionHop\lists",
            TunnelSystem.Linux => "/var/lib/onionhop/lists",
            _ => "/Library/Application Support/OnionHop/lists",
        },
        ImmutableDictionary<string, string>.Empty,
        Mark: system == TunnelSystem.Linux ? 9011 : null,
        new TorReadySwitch(19090, "secret-of-this-start"));

    /// <summary>Everything that has a meaning in a pattern or in the file, and letters outside ASCII.</summary>
    private const string StrangeLetters = """Größe ^a+b.c$ (x86) {2} 'q' "z" \w 測試""";

    /// <summary>The smallest plan: no program and no site has a rule.</summary>
    public static RoutingPlan WholeComputer(TunnelSystem system) => new(
        TrafficPath.Tor,
        IPEndPoint.Parse("127.0.0.1:9050"),
        OnionProxyPort: null,
        Apps: [],
        Sites: [],
        system switch
        {
            TunnelSystem.Windows => [$@"{WindowsTor}\tor.exe", $@"{WindowsTor}\lyrebird.exe", @"C:\Program Files\OnionHop\OnionHop.exe"],
            TunnelSystem.Linux => [$"{LinuxTor}/tor", $"{LinuxTor}/lyrebird", "/opt/onionhop/OnionHop"],
            _ => [$"{MacTor}/tor", $"{MacTor}/lyrebird", "/Applications/OnionHop.app/Contents/MacOS/OnionHop"],
        },
        EngineUdp: false,
        AlwaysDirect: [],
        new NamePlan(IPEndPoint.Parse("192.0.2.53:443"), HomeSuffixes: [], EngineNames: []),
        new TunnelCheck("check.example", 443, "c4D5"),
        AllowLocalNetwork: true,
        FakeAddressEpoch: 0,
        new TunnelOptions(Stack: null, PacketSize: null, Ipv6: true));

    public static RoutingPlan SomeApps(TunnelSystem system) => WholeComputer(system) with
    {
        Default = TrafficPath.Direct,
        Apps = system switch
        {
            TunnelSystem.Windows =>
            [
                Through(MatchKind.ExactPath, @"C:\Program Files\Mail\mail.exe", "a1B2"),
                Through(MatchKind.ExactPath, @"C:\Tools\notes.exe", null),
            ],
            TunnelSystem.Linux => [Through(MatchKind.ExactPath, "/usr/lib/mail/mail", "a1B2"), Through(MatchKind.ExactPath, "/usr/bin/notes", null)],
            _ => [Through(MatchKind.MacBundle, "/Applications/Some Browser.app", "a1B2")],
        },
    };

    /// <summary>One of every rule. Where its traffic goes is written in routes.txt.</summary>
    public static RoutingPlan Everything(TunnelSystem system) => WholeComputer(system) with
    {
        EngineUdp = true,
        Apps =
        [
            Through(MatchKind.ExactPath, Program(system, "mail"), "a1B2"),
            Through(MatchKind.ExactPath, Program(system, "notes"), null),
            App(MatchKind.ExactPath, Program(system, "chat"), TrafficPath.Direct),
            App(MatchKind.ExactPath, Program(system, "game"), TrafficPath.Blocked),
        ],
        Sites =
        [
            Site(SiteKind.Domain, "bank.example", TrafficPath.Direct),
            Site(SiteKind.Domain, "tracker.example", TrafficPath.Blocked),
            Listed(SiteKind.Category, "ads", TrafficPath.Blocked, "geosite-ads"),
            Site(SiteKind.AddressRange, "203.0.113.0/25", TrafficPath.Direct),
            Site(SiteKind.AddressRange, "203.0.113.128/25", TrafficPath.Blocked),
            Site(SiteKind.AddressRange, "192.168.1.66", TrafficPath.Blocked),
            Listed(SiteKind.Country, "xx", TrafficPath.Direct, "geoip-xx"),
            Listed(SiteKind.Country, "yy", TrafficPath.Blocked, "geoip-yy"),
        ],
        AlwaysDirect = [IPEndPoint.Parse("192.0.2.80:3128")],
        // With all but the first of its endings the network wants to hear the names of sites. The user has typed one as well.
        Names = new NamePlan(
            IPEndPoint.Parse("192.0.2.53:443"),
            HomeEndings.For(fromRouter: ["fritz.box", "site.example", "example", "abc.onion"], fromUser: ["corp.example"]),
            ["front.example"]),
    };

    public static string Program(TunnelSystem system, string name) => name switch
    {
        "tor" => WholeComputer(system).EnginePaths[0],
        "bridge" => WholeComputer(system).EnginePaths[1],
        _ => system == TunnelSystem.Windows ? $@"C:\Programs\{name}.exe" : $"/opt/programs/{name}",
    };

    private static Dictionary<string, (RoutingPlan, TunnelEnvironment)> Build()
    {
        const TunnelSystem windows = TunnelSystem.Windows, linux = TunnelSystem.Linux, mac = TunnelSystem.MacOS;
        var cases = new Dictionary<string, (RoutingPlan, TunnelEnvironment)>();

        void Add(string name, Func<RoutingPlan, RoutingPlan> change, params ReadOnlySpan<TunnelSystem> systems)
        {
            foreach (var system in systems) cases.Add($"{name}.{system.ToString().ToLowerInvariant()}", (change(WholeComputer(system)), Environment(system)));
        }

        Add("whole-computer", plan => plan, windows, linux, mac);
        foreach (var system in (TunnelSystem[])[windows, linux, mac]) Add("some-apps", _ => SomeApps(system), system);

        foreach (var system in (TunnelSystem[])[windows, linux])
        {
            Add("everything", _ => Everything(system), system);
            Add("everything-some-apps", _ => Everything(system) with { Default = TrafficPath.Direct }, system);
        }

        Add("country", plan => plan with { Sites = [Listed(SiteKind.Country, "xx", TrafficPath.Direct, "geoip-xx"), Listed(SiteKind.Country, "yy", TrafficPath.Blocked, "geoip-yy")] }, windows, linux);
        Add("range", plan => plan with { Sites = [Site(SiteKind.AddressRange, "203.0.113.9/25", TrafficPath.Direct), Site(SiteKind.AddressRange, "2001:DB8:BAD::/48", TrafficPath.Blocked)] }, linux);
        Add("category", plan => plan with { Sites = [Listed(SiteKind.Category, "category-ads-all", TrafficPath.Blocked, "geosite-category-ads-all"), Site(SiteKind.Domain, "Bank.example", TrafficPath.Direct)] }, windows);
        Add("missing-list", plan => plan with { Sites = [new(SiteKind.Country, "xx", TrafficPath.Direct, []), new(SiteKind.Category, "category-ads-all", TrafficPath.Blocked, [])] }, linux);

        Add("home-name", plan => plan with { Names = plan.Names with { HomeSuffixes = ["corp.example"] } }, windows, linux);
        Add("home-closed", plan => plan with { AllowLocalNetwork = false, Names = plan.Names with { HomeSuffixes = ["corp.example"] }, Sites = [Site(SiteKind.AddressRange, "192.168.1.77", TrafficPath.Direct)] }, windows, linux);
        Add("onion", plan => plan with { OnionProxyPort = 9081, Apps = SomeApps(windows).Apps }, windows);

        Add("program-blocked-and-direct", plan => plan with { Apps = [App(MatchKind.ExactPath, @"C:\Games\game.exe", TrafficPath.Blocked), App(MatchKind.ExactPath, @"D:\Chat\chat.exe", TrafficPath.Direct)] }, windows);
        Add("program-by-name", plan => plan with { Apps = [Through(MatchKind.Name, "Epic Games Launcher.exe", "a1B2"), App(MatchKind.Name, "Notepad++", TrafficPath.Direct)] }, windows);
        Add("program-by-name", plan => plan with { Apps = [Through(MatchKind.Name, "Firefox", "a1B2"), App(MatchKind.Name, "telegram-deskto", TrafficPath.Direct)] }, linux);
        Add("program-by-name", plan => plan with { Apps = [Through(MatchKind.Name, "Google Chrome", "a1B2")] }, mac);
        Add("program-folder", plan => plan with { Apps = [Through(MatchKind.AppFolder, "/opt/google/chrome/", "a1B2")] }, linux);
        Add("store-package", plan => plan with { Apps = [Through(MatchKind.StorePackage, "Some.Video-App_0123456789abc", "a1B2")] }, windows);
        Add("program-twice", plan => plan with
        {
            Apps =
            [
                App(MatchKind.AppFolder, "/opt/suite/", TrafficPath.Direct), Through(MatchKind.AppFolder, "/opt/suite", "a1B2"),
                App(MatchKind.AppFolder, "/opt/suite/tools", TrafficPath.Direct), Through(MatchKind.ExactPath, "/opt/suite/tools/mail", "e6F7"),
                App(MatchKind.AppFolder, "/opt/suite/games", TrafficPath.Blocked), App(MatchKind.ExactPath, "/opt/suite/games/chess", TrafficPath.Direct),
                App(MatchKind.Name, "NOTES", TrafficPath.Direct), Through(MatchKind.Name, "notes", null),
                App(MatchKind.AppFolder, "/snap", TrafficPath.Direct), Through(MatchKind.Snap, "firefox", "a1B2"),
            ],
        }, linux);
        Add("strange-letters", plan => plan with { Apps = [Through(MatchKind.ExactPath, "/opt/" + StrangeLetters, "a1B2"), Through(MatchKind.Name, "Ümlaut " + new string('a', 505), "e6F7")] }, linux);
        Add("strange-letters", plan => plan with { Apps = [Through(MatchKind.AppFolder, @"C:\Größe ^a+b.c$ (x86) [1] {2} 'q'\w\", "a1B2"), Through(MatchKind.Name, "Ümlaut " + new string('a', 505), "e6F7")] }, windows);
        Add("snap", plan => plan with { Apps = [Through(MatchKind.Snap, "firefox", "a1B2")] }, linux);
        cases.Add("program-folder.windows", (
            WholeComputer(windows) with { Apps = [Through(MatchKind.AppFolder, @"C:\Program Files\Some Browser", "a1B2")] },
            Environment(windows) with { ShortPaths = new Dictionary<string, string> { [@"C:\Program Files\Some Browser"] = @"C:\PROGRA~1\SOMEBR~1" } }));

        Add("small-packets", plan => plan with { Options = plan.Options with { PacketSize = 1000 } }, windows, linux);
        Add("no-ipv6", plan => plan with { Options = plan.Options with { Ipv6 = false } }, windows, linux);
        Add("snowflake", plan => plan with { EngineUdp = true, Names = plan.Names with { EngineNames = ["front.example", "Stun.example"] } }, windows, linux);
        Add("proxy-before-tor", plan => plan with { AlwaysDirect = [IPEndPoint.Parse("192.0.2.80:3128"), IPEndPoint.Parse("[2001:db8::80]:1080")] }, linux);
        for (byte epoch = 1; epoch < PlanCheck.FakeAddressEpochs; epoch++) Add($"epoch-{epoch}", plan => plan with { FakeAddressEpoch = epoch }, linux);
        return cases;
    }

    private static AppRoute Through(MatchKind kind, string value, string? token) => new(new(kind, value), TrafficPath.Tor, token);

    private static AppRoute App(MatchKind kind, string value, TrafficPath path) => new(new(kind, value), path, null);

    private static SiteRoute Site(SiteKind kind, string value, TrafficPath path) => new(kind, value, path, []);

    private static SiteRoute Listed(SiteKind kind, string value, TrafficPath path, string list) => new(kind, value, path, [new(list, new byte[] { 1 })]);
}
