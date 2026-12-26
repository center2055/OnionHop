using System.Collections.Immutable;
using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Core.Covering;
using OnionHop.Platform.Linux;
using OnionHop.Platform.Proxy;
using OnionHop.Platform.Windows;

namespace OnionHop.Tests.Platform;

/// <summary>What happens to the proxy of the system, the same on all of them (3.7.5, 3.8.3, 3.13).</summary>
public sealed class SystemProxyTests : IDisposable
{
    private static readonly ProxyState None = new(null, null, null);
    private static readonly ProxyState Ours = new("127.0.0.1:9080", "127.0.0.1:9050", null);
    private static readonly ProxyState OfCompany = new("proxy.example:3128", null, null);
    private static readonly ProxyState WithScript = new(null, null, "http://proxy.example/x.pac");
    private static readonly LocalPorts Ports = new(9050, 9080, []);

    private readonly string _folder = Directory.CreateTempSubdirectory("proxy-").FullName;
    private readonly List<SystemProxy> _programs = [];

    public static TheoryData<string> Systems => ["Windows", "macOS", "GNOME", "KDE 5", "KDE 6"];

    public static TheoryData<string, bool, string> SystemsWithSettings =>
    [
        .. from system in Systems
           from socksOnly in (bool[])[false, true]
           from before in (string[])["fresh", "nothing", "company", "script"]
           select new TheoryDataRow<string, bool, string>(system.Data, socksOnly, before),
    ];

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _programs.ForEach(program => program.Dispose());
        Directory.Delete(_folder, recursive: true);
    }

    [Theory]
    [MemberData(nameof(SystemsWithSettings))]
    public async Task It_is_set_while_connected_and_as_before_afterwards(string system, bool socksOnly, string before)
    {
        var desktop = Create(system);
        if (before != "fresh") desktop.SetByHand(before switch { "company" => OfCompany, "script" => WithScript, _ => None });
        var settings = desktop.Settings;
        var proxy = Start(desktop);

        Assert.Null(await proxy.SetAsync(Ports, socksOnly, Cancel));

        Assert.Equal(socksOnly ? Ours with { Http = null } : OursOn(system), desktop.Shown);
        Assert.Equal(socksOnly ? Ours with { Http = null } : Ours, await proxy.ReadAsync(Cancel));
        Assert.Equal(desktop.Settings, desktop.SeenByPrograms);
        Assert.DoesNotContain("company.example", desktop.Settings, StringComparison.Ordinal);

        await proxy.RestoreAsync();

        Assert.Equal(settings, desktop.Settings);

        // Old bug: programs of KDE that were running kept our proxy after disconnecting.
        Assert.Equal(settings, desktop.SeenByPrograms);
    }

    /// <summary>The program dies, or the power goes out, before the first change, after it, and so on.</summary>
    [Theory]
    [MemberData(nameof(Systems))]
    public async Task A_crash_at_any_moment_is_undone_at_the_next_start(string system)
    {
        var crashes = 0;
        for (var survived = false; !survived; crashes++)
        {
            var desktop = Create(system);
            desktop.SetByHand(OfCompany);
            var settings = desktop.Settings;
            var changesUntilCrash = crashes;
            desktop.Changing = () =>
            {
                if (changesUntilCrash-- == 0) throw new InvalidOperationException("Crash.");
            };
            using (var crashed = new SystemProxy(PlacesOf(desktop), _folder, _ => false))
            {
                try
                {
                    await crashed.SetAsync(Ports, socksOnly: false, Cancel);
                    survived = true;
                }
                catch (InvalidOperationException)
                {
                }
            }

            desktop.Changing = () => { };
            await Start(desktop).RestoreAsync();

            Assert.Equal(settings, desktop.Settings);
        }

        Assert.True(crashes > 2, "It has to crash between two changes.");
    }

    /// <summary>The same for a crash while everything is put back.</summary>
    [Theory]
    [MemberData(nameof(Systems))]
    public async Task What_could_not_be_put_back_is_said_and_tried_again(string system)
    {
        var desktop = Create(system);
        desktop.SetByHand(OfCompany);
        var settings = desktop.Settings;
        var proxy = Start(desktop);
        await proxy.SetAsync(Ports, socksOnly: false, Cancel);
        desktop.Changing = () => throw new IOException("Not now.");

        await Assert.ThrowsAsync<IOException>(proxy.RestoreAsync);
        desktop.Changing = () => { };
        await proxy.RestoreAsync();

        Assert.Equal(settings, desktop.Settings);
    }

    [Theory]
    [MemberData(nameof(Systems))]
    public async Task What_somebody_changes_meanwhile_stays(string system)
    {
        var desktop = Create(system);
        var proxy = Start(desktop);
        await proxy.SetAsync(Ports, socksOnly: false, Cancel);
        desktop.SetByHand(OfCompany);
        var shown = desktop.Shown;

        Assert.Equal(shown, await proxy.ReadAsync(Cancel));
        await proxy.RestoreAsync();

        Assert.Equal(OfCompany.Http, desktop.Shown.Http);
        Assert.Null(desktop.Shown.Socks);
    }

    [Theory]
    [MemberData(nameof(Systems))]
    public async Task When_somebody_switches_it_off_it_can_be_set_again(string system)
    {
        var desktop = Create(system);
        desktop.SetByHand(WithScript);
        var proxy = Start(desktop);
        await proxy.SetAsync(Ports, socksOnly: false, Cancel);

        desktop.SetByHand(None);
        Assert.Equal(None, await proxy.ReadAsync(Cancel));
        Assert.Null(await proxy.SetAsync(Ports, socksOnly: false, Cancel));
        Assert.Equal(Ours, await proxy.ReadAsync(Cancel));

        await proxy.RestoreAsync();
        Assert.Equal(WithScript, desktop.Shown);
    }

    /// <summary>3.x wrote no note. Its proxy is known by its ports, and only if nobody listens there.</summary>
    [Theory]
    [MemberData(nameof(Systems))]
    public async Task What_a_crashed_3x_has_left_is_removed_at_the_start(string system)
    {
        var desktop = Create(system);
        desktop.SetByHand(new ProxyState("127.0.0.1:9081", "127.0.0.1:9051", null));

        await Start(desktop, listening: 9051).RestoreAsync();
        Assert.Equal("127.0.0.1:9051", desktop.Shown.Socks);

        await Start(desktop).RestoreAsync();
        Assert.Equal(None, desktop.Shown);
    }

    [Theory]
    [MemberData(nameof(Systems))]
    public async Task A_proxy_of_somebody_else_is_not_touched_at_the_start(string system)
    {
        foreach (var foreign in new[] { OfCompany, WithScript, new ProxyState("127.0.0.1:8080", "127.0.0.1:1080", null) })
        {
            var desktop = Create(system);
            desktop.SetByHand(foreign);
            desktop.Changing = () => Assert.Fail("Nothing may be changed.");

            await Start(desktop).RestoreAsync();
        }
    }

    /// <summary>It would lead nowhere, and no website would open after disconnecting.</summary>
    [Theory]
    [MemberData(nameof(Systems))]
    public async Task An_old_proxy_of_OnionHop_does_not_come_back_after_disconnecting(string system)
    {
        var desktop = Create(system);
        desktop.SetByHand(new ProxyState("127.0.0.1:9081", "127.0.0.1:9051", null));
        var proxy = Start(desktop);

        await proxy.SetAsync(Ports, socksOnly: false, Cancel);
        await proxy.RestoreAsync();

        Assert.Equal(None, desktop.Shown);
    }

    [Theory]
    [MemberData(nameof(Systems))]
    public async Task A_second_OnionHop_leaves_the_proxy_of_the_first_alone(string system)
    {
        var desktop = Create(system);
        var settings = desktop.Settings;
        var first = Start(desktop);
        await first.SetAsync(Ports, socksOnly: false, Cancel);
        var second = Start(desktop);

        await second.RestoreAsync();
        var reason = await second.SetAsync(new LocalPorts(9052, 9082, []), socksOnly: false, Cancel);

        Assert.Equal(ReasonCode.SystemProxyNotSet, reason?.Code);
        Assert.Contains("Another OnionHop", reason?.Detail, StringComparison.Ordinal);
        Assert.Equal(OursOn(system), desktop.Shown);

        await first.RestoreAsync();
        Assert.Equal(settings, desktop.Settings);
        Assert.Null(await second.SetAsync(Ports, socksOnly: false, Cancel));
    }

    [Theory]
    [MemberData(nameof(Systems))]
    public async Task With_other_ports_the_setting_from_before_is_still_known(string system)
    {
        var desktop = Create(system);
        desktop.SetByHand(OfCompany);
        var settings = desktop.Settings;
        var proxy = Start(desktop);

        await proxy.SetAsync(Ports, socksOnly: false, Cancel);
        Assert.Null(await proxy.SetAsync(new LocalPorts(9052, null, []), socksOnly: false, Cancel));
        Assert.Equal(new ProxyState(null, "127.0.0.1:9052", null), desktop.Shown);

        await proxy.RestoreAsync();
        Assert.Equal(settings, desktop.Settings);
    }

    /// <summary>Old bug: a proxy that could not be set was shown as set, and the browser went out without Tor.</summary>
    [Fact]
    public async Task A_change_that_does_not_stay_is_no_success()
    {
        var reason = await Start(new FakeGnome { Forgets = true }).SetAsync(Ports, socksOnly: false, Cancel);

        Assert.Equal(new Reason(ReasonCode.SystemProxyNotSet, "GNOME did not keep the change."), reason);
    }

    [Fact]
    public async Task Without_a_desktop_the_answer_is_honest()
    {
        var reason = await Start(new FakeGnome { IsInstalled = false }).SetAsync(Ports, socksOnly: false, Cancel);

        Assert.Equal(new Reason(ReasonCode.SystemProxyNotSet, "There is no desktop here with a proxy setting."), reason);
    }

    [Fact]
    public async Task On_a_Mac_of_somebody_else_the_answer_says_what_is_needed()
    {
        var mac = new FakeMac { Refuses = true };
        var proxy = Start(mac);

        var reason = await proxy.SetAsync(Ports, socksOnly: false, Cancel);
        await proxy.RestoreAsync();

        Assert.Equal(new Reason(ReasonCode.SystemProxyNotSet, "macOS lets only an administrator of this Mac change the proxy."), reason);
    }

    /// <summary>macOS lets people switch a script on and leave its address empty, and then does not take that address back.</summary>
    [Fact]
    public async Task On_a_Mac_a_script_without_an_address_is_no_problem()
    {
        var mac = new FakeMac();
        mac.SetByHand(new ProxyState(null, null, ""));
        var settings = mac.Settings;
        var proxy = Start(mac);

        Assert.Null(await proxy.SetAsync(Ports, socksOnly: false, Cancel));
        Assert.Equal(Ours, mac.Shown);
        await proxy.RestoreAsync();

        Assert.Equal(settings, mac.Settings);
    }

    /// <summary>Whatever macOS does not take, a proxy that leads nowhere would mean no internet after disconnecting.</summary>
    [Fact]
    public async Task On_a_Mac_the_proxy_is_off_afterwards_even_if_its_address_stays()
    {
        var mac = new FakeMac { RefusesEmpty = true };
        var proxy = Start(mac);
        await proxy.SetAsync(Ports, socksOnly: false, Cancel);

        await Assert.ThrowsAsync<IOException>(proxy.RestoreAsync);

        Assert.Equal(None, mac.Shown);
    }

    /// <summary>Chrome and the programs of KDE read KDE's setting, Firefox reads GNOME's.</summary>
    [Fact]
    public async Task On_KDE_both_settings_are_changed_and_KDE_decides()
    {
        var kde = new FakeKde(6);
        var gnome = kde.Gnome.Settings;
        var proxy = Start(kde);

        Assert.Null(await proxy.SetAsync(Ports, socksOnly: false, Cancel));
        Assert.Equal((Ours, Ours), (kde.Shown, kde.Gnome.Shown));
        await proxy.RestoreAsync();
        Assert.Equal(("", gnome), (kde.Settings, kde.Gnome.Settings));

        kde.Gnome.IsInstalled = false;
        Assert.Null(await proxy.SetAsync(Ports, socksOnly: false, Cancel));
        await proxy.RestoreAsync();

        kde.IsReadOnly = true;
        Assert.Equal(ReasonCode.SystemProxyNotSet, (await proxy.SetAsync(Ports, socksOnly: false, Cancel))?.Code);
    }

    [Fact]
    public async Task A_problem_in_one_place_does_not_keep_the_others_from_being_put_back()
    {
        var kde = new FakeKde(6);
        var gnome = kde.Gnome.Settings;
        var proxy = Start(kde);
        await proxy.SetAsync(Ports, socksOnly: false, Cancel);
        kde.IsReadOnly = true;

        var error = await Assert.ThrowsAsync<IOException>(proxy.RestoreAsync);

        Assert.Equal("KDE did not take the proxy setting. The file cannot be written.", error.Message);
        Assert.Equal(gnome, kde.Gnome.Settings);
    }

    /// <summary>The user crashed in KDE and starts GNOME the next time. KDE would still have the dead proxy.</summary>
    [Fact]
    public async Task What_was_left_in_another_desktop_is_cleaned_up_too()
    {
        var kde = new FakeKde(5);
        using (var crashed = new SystemProxy(LinuxDesktops.Places(kde, "KDE"), _folder, _ => false))
        {
            await crashed.SetAsync(Ports, socksOnly: false, Cancel);
        }

        using var next = new SystemProxy(LinuxDesktops.Places(kde, "ubuntu:GNOME"), _folder, _ => false);
        await next.RestoreAsync();

        Assert.Equal((None, None), (kde.Shown, kde.Gnome.Shown));
    }

    /// <summary>Programs see every change at once, and half of a proxy leads them somewhere else.</summary>
    [Theory]
    [InlineData("GNOME")]
    [InlineData("KDE 6")]
    public async Task It_goes_on_last_and_off_first(string system)
    {
        var desktop = Create(system);
        desktop.SetByHand(None);
        var shown = new HashSet<ProxyState>();
        desktop.Changing = () => shown.Add(desktop.Shown);
        var proxy = Start(desktop);

        await proxy.SetAsync(Ports, socksOnly: false, Cancel);
        await proxy.RestoreAsync();

        Assert.Equal([None, Ours], shown);
    }

    /// <summary>
    /// While a VPN is on, Windows looks only at its own setting. With "socks" beside the others, Edge and Chrome look up the
    /// names of WebSockets outside Tor.
    /// </summary>
    [Fact]
    public async Task Windows_has_the_proxy_for_VPN_connections_too()
    {
        var windows = new FakeWindows();
        await Start(windows).SetAsync(Ports, socksOnly: false, Cancel);

        Assert.Equal("http=127.0.0.1:9080;https=127.0.0.1:9080", windows.ForVpn.Server);
        Assert.Equal(windows.ForOthers, windows.ForVpn);
    }

    /// <summary>3.x set the proxy only for all other networks, and the VPN has the one of the company.</summary>
    [Fact]
    public async Task What_3x_has_left_is_removed_only_where_it_stands()
    {
        var windows = new FakeWindows();
        windows.SetByHand(OfCompany);
        var vpn = windows.ForVpn;
        windows.Write(null, windows.ForOthers with { Server = "http=127.0.0.1:9081;https=127.0.0.1:9081;socks=127.0.0.1:9051" });

        await Start(windows).RestoreAsync();

        Assert.Equal(vpn, windows.ForVpn);
        Assert.Null(windows.ForOthers.Server);
    }

    /// <summary>A fresh Windows does, and in some companies nothing works without it. 3.x did not touch that (3.13).</summary>
    [Fact]
    public async Task Windows_still_searches_for_a_proxy_when_the_one_of_3x_is_removed()
    {
        var windows = new FakeWindows();
        var fresh = windows.ForOthers;
        windows.Write(null, fresh with { Flags = fresh.Flags | ProxyFlags.Server, Server = "http=127.0.0.1:9081;https=127.0.0.1:9081;socks=127.0.0.1:9051" });

        await Start(windows).RestoreAsync();

        Assert.Equal(fresh, windows.ForOthers);
    }

    [Fact]
    public async Task A_Mac_still_searches_for_a_proxy_when_the_one_of_3x_is_removed()
    {
        var mac = new FakeMac();
        mac.SetByHand(new ProxyState("127.0.0.1:9081", "127.0.0.1:9051", null));
        mac.SearchForProxies();

        await Start(mac).RestoreAsync();

        Assert.Equal(new ProxyState(null, null, SystemProxyGuard.Searched), mac.Shown);
    }

    /// <summary>A network adapter that was pulled out comes back with the settings that it had.</summary>
    [Fact]
    public async Task What_is_missing_at_the_end_is_put_back_when_it_returns()
    {
        var windows = new FakeWindows();
        var before = windows.Settings;
        using (var first = new SystemProxy(PlacesOf(windows), _folder, _ => false))
        {
            await first.SetAsync(Ports, socksOnly: false, Cancel);
            windows.HasVpn = false;
            await first.RestoreAsync();
        }

        windows.HasVpn = true;
        Assert.NotEqual(before, windows.Settings);
        await Start(windows).RestoreAsync();

        Assert.Equal(before, windows.Settings);
    }

    [Fact]
    public async Task A_note_that_was_cut_off_does_no_harm()
    {
        var gnome = new FakeGnome();
        gnome.SetByHand(OfCompany);
        var settings = gnome.Settings;
        using (var crashed = new SystemProxy(PlacesOf(gnome), _folder, _ => false))
        {
            await crashed.SetAsync(Ports, socksOnly: false, Cancel);
        }

        var note = Path.Combine(_folder, SystemProxy.NoteFile);
        await File.AppendAllTextAsync(note, "{\"Place\":\"GNOME\",\"Pa", Cancel);
        await Start(gnome).RestoreAsync();

        Assert.Equal(settings, gnome.Settings);
        Assert.Empty(await File.ReadAllTextAsync(note, Cancel));
    }

    /// <summary>A proxy setting can hold a password.</summary>
    [Fact]
    public async Task Only_the_user_can_read_the_note()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "There the folder of the user is closed to others.");
        await Start(new FakeGnome()).SetAsync(Ports, socksOnly: false, Cancel);

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(_folder, SystemProxy.NoteFile)));
        }
    }

    /// <summary>A later version has to find the note of one that has crashed.</summary>
    [Fact]
    public void The_note_keeps_its_name() => Assert.Equal("system-proxy-before.txt", SystemProxy.NoteFile);

    [Fact]
    public async Task Without_a_change_there_is_nothing_to_do_and_no_file()
    {
        var mac = new FakeMac { Changing = () => Assert.Fail("Nothing may be changed.") };

        await Start(mac).RestoreAsync();

        Assert.Empty(Directory.GetFiles(_folder));
    }

    internal static FakeDesktop Create(string system) => system switch
    {
        "Windows" => new FakeWindows(),
        "macOS" => new FakeMac(),
        "GNOME" => new FakeGnome(),
        _ => new FakeKde(system[^1] - '0'),
    };

    internal static ImmutableArray<ProxyPlace> PlacesOf(FakeDesktop desktop) => [new ProxyPlace(desktop.Store, PlaceRole.Decides)];

    /// <summary>Windows gets the SOCKS port only if there is nothing else.</summary>
    private static ProxyState OursOn(string system) => system == "Windows" ? Ours with { Socks = null } : Ours;

    private SystemProxy Start(FakeDesktop desktop, int? listening = null)
    {
        var places = desktop is FakeKde kde ? LinuxDesktops.Places(kde, "KDE") : PlacesOf(desktop);
        var proxy = new SystemProxy(places, _folder, port => port == listening);
        _programs.Add(proxy);
        return proxy;
    }
}
