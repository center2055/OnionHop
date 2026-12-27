using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Platform.Proxy;

namespace OnionHop.Tests.Platform;

/// <summary>What happens to the proxy of the system, the same on all of them (3.7.5, 3.8.3, 3.13).</summary>
public sealed class SystemProxyTests : SystemProxyBench
{
    public static TheoryData<string, bool, string> SystemsWithSettings =>
    [
        .. from system in Systems
           from socksOnly in (bool[])[false, true]
           from before in (string[])["fresh", "nothing", "company", "script"]
           select new TheoryDataRow<string, bool, string>(system.Data, socksOnly, before),
    ];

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
            using (var crashed = new SystemProxy(PlacesOf(desktop), Folder, _ => false))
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

    /// <summary>On a Mac an address of ours can stay behind then, but it is switched off.</summary>
    [Theory]
    [MemberData(nameof(Systems))]
    public async Task A_crash_while_it_is_put_back_is_undone_at_the_next_start(string system)
    {
        foreach (var before in new[] { OfCompany, WithScript, None })
        {
            var crashed = true;
            for (var changes = 0; crashed; changes++)
            {
                var desktop = Create(system);
                desktop.SetByHand(before);
                var changesUntilCrash = changes;
                using (var proxy = new SystemProxy(PlacesOf(desktop), Folder, _ => false))
                {
                    await proxy.SetAsync(Ports, socksOnly: false, Cancel);
                    desktop.Changing = () =>
                    {
                        if (changesUntilCrash-- == 0) throw new InvalidOperationException("Crash.");
                    };
                    crashed = await Record.ExceptionAsync(proxy.RestoreAsync) is InvalidOperationException;
                }

                desktop.Changing = () => { };
                await Start(desktop).RestoreAsync();

                Assert.Equal(before, desktop.Shown);
            }
        }
    }

    /// <summary>The user disconnects while it is being set.</summary>
    [Theory]
    [InlineData("macOS")]
    [InlineData("GNOME")]
    [InlineData("KDE 6")]
    public async Task A_cancel_in_the_middle_can_be_undone(string system)
    {
        var desktop = Create(system);
        desktop.SetByHand(OfCompany);
        var settings = desktop.Settings;
        var proxy = Start(desktop);
        using var cancel = new CancellationTokenSource();
        desktop.Changing = cancel.Cancel;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => proxy.SetAsync(Ports, socksOnly: false, cancel.Token));
        Assert.NotEqual(settings, desktop.Settings);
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

    /// <summary>
    /// The crashed 3.x mostly had the same ports as we have now. At the end our Tor still listens there, because it stops
    /// after the proxy, and that must not make the old one look alive.
    /// </summary>
    [Theory]
    [MemberData(nameof(Systems))]
    public async Task An_old_proxy_at_our_own_ports_does_not_come_back_either(string system)
    {
        var desktop = Create(system);
        desktop.SetByHand(Ours);
        var proxy = Start(desktop, 9050, 9080);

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

    /// <summary>The first page says what to type in where nothing follows a system proxy. It only looks.</summary>
    [Theory]
    [MemberData(nameof(Systems))]
    public async Task It_knows_whether_there_is_a_system_proxy_at_all(string system)
    {
        var desktop = Create(system);
        var before = desktop.Settings;

        Assert.NotNull(await Start(desktop).ReadAsync(Cancel));
        Assert.Equal(before, desktop.Settings);
        Assert.Null(await Start(new FakeGnome { IsInstalled = false }).ReadAsync(Cancel));
    }

    [Fact]
    public async Task Without_a_desktop_the_answer_is_honest()
    {
        var reason = await Start(new FakeGnome { IsInstalled = false }).SetAsync(Ports, socksOnly: false, Cancel);

        Assert.Equal(new Reason(ReasonCode.SystemProxyNotSet, "There is no desktop here with a proxy setting."), reason);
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

    [Fact]
    public async Task A_note_that_was_cut_off_does_no_harm()
    {
        var gnome = new FakeGnome();
        gnome.SetByHand(OfCompany);
        var settings = gnome.Settings;
        using (var crashed = new SystemProxy(PlacesOf(gnome), Folder, _ => false))
        {
            await crashed.SetAsync(Ports, socksOnly: false, Cancel);
        }

        var note = Path.Combine(Folder, SystemProxy.NoteFile);
        await File.AppendAllTextAsync(note, "{\"Place\":\"GNOME\",\"Pa", Cancel);
        await Start(gnome).RestoreAsync();

        Assert.Equal(settings, gnome.Settings);
        Assert.Empty(await File.ReadAllTextAsync(note, Cancel));
    }

    /// <summary>For example because OnionHop once ran as root. Without the note nothing is changed.</summary>
    [Fact]
    public async Task A_note_that_cannot_be_written_is_said_and_nothing_is_changed()
    {
        // Nobody can open a folder as a file.
        Directory.CreateDirectory(Path.Combine(Folder, SystemProxy.NoteFile));
        var proxy = Start(new FakeGnome { Changing = () => Assert.Fail("Nothing may be changed.") });

        Assert.Equal(ReasonCode.SystemProxyNotSet, (await proxy.SetAsync(Ports, socksOnly: false, Cancel))?.Code);
    }

    /// <summary>A proxy setting can hold a password.</summary>
    [Fact]
    public async Task Only_the_user_can_read_the_note()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "There the folder of the user is closed to others.");
        await Start(new FakeGnome()).SetAsync(Ports, socksOnly: false, Cancel);

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(Folder, SystemProxy.NoteFile)));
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

        Assert.Empty(Directory.GetFiles(Folder));
    }

    /// <summary>Windows gets the SOCKS port only if there is nothing else.</summary>
    private static ProxyState OursOn(string system) => system == "Windows" ? Ours with { Socks = null } : Ours;
}
