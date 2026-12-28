using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using OnionHop.Core.Bridges;
using OnionHop.Core.Import;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;
using OnionHop.Tests.Bridges;
using OnionHop.Tests.Fakes;

namespace OnionHop.Tests.Import;

public sealed class V3ImportTests
{
    /// <summary>As 3.x writes it.</summary>
    private static readonly string SavedBridges = JsonSerializer.Serialize(new object[]
    {
        new { Id = "1", Line = Sample.Obfs4(1), Kind = "bridge", Transport = "obfs4", Label = "From Jane Doe", Source = "manual", AddedUtc = "2026-01-02T03:04:05Z", LastStatus = "ok", LastPingMs = 40 },
        new { Id = "2", Line = Sample.WebTunnel(5), Kind = "bridge", Transport = "webtunnel", Label = "Spare", Source = "scan", AddedUtc = "2026-01-02T03:04:05Z" },
        new { Id = "3", Line = "saved.example", Kind = "sni", Transport = "", Label = "", Source = "manual", AddedUtc = "2026-01-02T03:04:05Z" },
        new { Id = "4", Line = "front.example", Kind = "sni", Transport = "", Label = "", Source = "manual", AddedUtc = "2026-01-02T03:04:05Z" },
        new { Id = "5", Line = (string?)null, Kind = "bridge" },
    });

    private static readonly string OnionServices = JsonSerializer.Serialize(new object[]
    {
        new { Id = "a", Label = "Blog", OnionPort = 80, TargetHost = "127.0.0.1", TargetPort = 8080, PrivateKey = new FakeSecretProtection().Protect("ED25519-V3:key a"), Address = "abc", Enabled = true },
        new { Id = "b", Label = "Old", OnionPort = 22, TargetHost = "127.0.0.1", TargetPort = 22, PrivateKey = "ED25519-V3:key b", Address = "def", Enabled = false },
        new { Id = "c", Label = "Lost", OnionPort = 81, TargetHost = "127.0.0.1", TargetPort = 81, PrivateKey = "dpapi:v1:damaged", Address = "ghi", Enabled = true },
    });

    public static TheoryData<string> Versions => [.. ImportLab.Versions];

    [Fact]
    public Task Settings_of_3_0() => CheckAsync(SystemKind.Windows, "3.0", """
        coverage.mode: apps
        apps.rules: tor name:steam.exe, tor name:Mail Client.exe, tor name:Mail.exe, tor name:Client.exe, tor name:firefox.exe, tor name:msedge.exe, direct name:chrome.exe
        start.withComputer: tray
        window.closeToTray: off
        look.language: de
        look.theme: dark
        bridges.use: own
        route.exitCountry: US
        route.entryRelay: 89ABCDEF0123456789ABCDEF0123456789ABCDEF
        route.exitMayChange: on
        connect.timeout: 10
        tunnel.mtu: 1400
        """, """
        Changed apps.rules BrowsersHaveLines
        Changed bridges.use OwnBridgesWereInUse
        Changed updates.notify UpdateNoticeWasNoChoice
        Gone HardwareAccelerationMode GraphicsChooseThemselves
        Gone SelectedDnsProvider NamesGoToTor
        Gone DnsLeakProtectionEnabled WholeComputerDoesIt
        Gone EnableDiscordStatus TellsOthersAboutTor
        """);

    [Fact]
    public Task Settings_of_3_9() => CheckAsync(SystemKind.Windows, "3.9", """
        coverage.mode: computer
        apps.rules: tor name:mail.exe
        sites.rules: blocked domain:blocked.example, blocked domain:ads.example, blocked category:category-ads-all, direct domain:bank.example, direct range:198.51.100.0/24, direct country:de, direct country:at
        window.systemTitleBar: on
        look.language: en
        protection.block: off
        bridges.use: own
        bridges.fronts: on front.example, on second.example
        connect.allowedPorts: 80, 443
        proxy.socksPort: 9150
        sharing.lan: on
        upstreamProxy.type: https
        upstreamProxy.address: proxy.example:3128
        upstreamProxy.login: jane:pass:word 1
        tunnel.ipv6: off
        tor.ipv6: on
        tor.padding: off
        tor.circuitMinutes: 120
        updates.channel: preview
        """, """
        Gone HybridBypassApps DirectOnlyCountedForApps
        Unreadable sites.rules
        Changed proxy.scope SystemProxyWasNoChoice
        Gone BlockUdpTraffic UdpNeverLeaves
        """);

    /// <summary>Nobody ever changed anything in this one.</summary>
    [Fact]
    public Task Settings_of_3_12_2() => CheckAsync(SystemKind.Windows, "3.12.2", """
        window.closeToTray: off
        look.language: en
        protection.block: off
        """, """
        Changed proxy.scope SystemProxyWasNoChoice
        Changed updates.notify UpdateNoticeWasNoChoice
        """);

    [Fact]
    public Task Settings_of_3_13() => CheckAsync(SystemKind.Linux, "3.13", """
        start.connect: on
        window.closeToTray: off
        look.language: ckb
        look.textSize: 125
        protection.block: off
        privacy.clearOnDisconnect: on
        privacy.clearClipboard: on
        bridges.tryFirst: obfs4
        bridges.ampCache: on
        route.entryCountry: CH
        proxy.scope: local
        tunnel.stack: mixed
        updates.notify: off
        volunteer.autoStart: on
        volunteer.capacity: 5
        """, """
        Changed tor.engine ClassicTorInsteadOfArti
        Gone MiddleNodeFingerprint MiddleRelay
        Gone SnowflakeAmpCache AmpCacheIsFixed
        Gone TunCoreMode OnlyOneTunnelProgram
        """);

    [Theory]
    [MemberData(nameof(Versions))]
    public async Task The_old_files_are_byte_for_byte_the_same_afterwards(string version)
    {
        using var lab = FullLab(version, isPreview: false);
        var before = Snapshot(lab.OldFolder);

        await using var data = await lab.OpenAsync();
        await lab.Import().AtFirstStartAsync(data, lab.ListAsync);
        await lab.Import().AgainAsync(data, lab.ListAsync);
        await data.SavedAsync();

        Assert.Equal(7, before.Count);
        var after = Snapshot(lab.OldFolder);
        Assert.Equal(before, after.Where(file => before.ContainsKey(file.Key)).ToDictionary());
        Assert.True(after.Count > before.Count);
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public async Task A_second_import_adds_nothing_twice(string version)
    {
        using var lab = FullLab(version);
        await using var data = await lab.OpenAsync();
        Assert.NotNull(await lab.Import().AtFirstStartAsync(data, lab.ListAsync));
        var (settings, bridges, onions, networks) = (data.Settings.Current, data.Bridges.Current, data.Onions.Current, data.Networks.Load().ToJson());

        Assert.Null(await lab.Import().AtFirstStartAsync(data, lab.ListAsync));
        var report = await lab.Import().AgainAsync(data, lab.ListAsync);

        Assert.Equal((0, 0), (report!.NewBridges, report.NewOnionAddresses));
        Assert.DoesNotContain(report.Rows, row => row.Outcome is ImportOutcome.Taken or ImportOutcome.Kept);
        Assert.Equal(settings, data.Settings.Current);
        Assert.Equal(bridges, data.Bridges.Current);
        Assert.Equal(onions, data.Onions.Current);
        Assert.Equal(networks, data.Networks.Load().ToJson());
    }

    [Fact]
    public async Task What_the_user_has_set_here_stays()
    {
        using var lab = FullLab("3.9");
        lab.Write("window.json", """{"X":1,"Y":2,"Width":1000,"Height":700,"Maximized":false}""");
        await using var data = await lab.OpenAsync();
        var place = new WindowPlace(5, 6, 1200, 800, Maximized: true);
        data.Remember(place);
        data.Bridges.Update(bridges => bridges.Add(OwnBridges.Read(Sample.Plain(9))).Add(OwnBridges.Read(Sample.WebTunnel(5))));
        data.Settings.Update(settings => settings
            .With(SettingsRegistry.SocksPort, 9250)
            .With(SettingsRegistry.UpstreamAddress, new ProxyAddress("other.example", 1080))
            .WithText(SettingsRegistry.Sites, "direct domain:ads.example\ndirect domain:mine.example")!);

        var report = await lab.Import().AtFirstStartAsync(data, lab.ListAsync);

        var settings = data.Settings.Current;
        Assert.Equal(9250, settings.Get(SettingsRegistry.SocksPort));
        Assert.Contains(new ImportRow(ImportOutcome.Kept, "proxy.socksPort", Value: "9150"), report!.Rows);
        Assert.StartsWith("direct domain:ads.example\ndirect domain:mine.example\nblocked domain:blocked.example\n", settings.TextOf(SettingsRegistry.Sites), StringComparison.Ordinal);

        // The old login must not go to another proxy.
        Assert.Equal((UpstreamProxyType.None, null), (settings.Get(SettingsRegistry.UpstreamType), settings.Get(SettingsRegistry.UpstreamLogin)));
        Assert.Contains(new ImportRow(ImportOutcome.Kept, "upstreamProxy.login"), report.Rows);

        Assert.Equal([Sample.Plain(9), Sample.WebTunnel(5)], data.Bridges.Current.All.Take(2).Select(bridge => bridge.Text));
        Assert.True(data.Bridges.Current.All[1].IsOn);
        Assert.Equal(place, data.WindowPlace());
    }

    [Fact]
    public async Task Bridges_come_in_their_order_with_what_cannot_be_used_issue_70()
    {
        using var lab = FullLab("3.0");
        await using var data = await lab.OpenAsync();

        var report = await lab.Import().AtFirstStartAsync(data, lab.ListAsync);

        var bridges = data.Bridges.Current.All;
        Assert.Equal(
            [
                (Sample.Obfs4(1), true, "From Jane Doe"),
                (Sample.Obfs4(2), false, ""),
                ($"conjure 192.0.2.3:80 {Sample.Fingerprint} url=https://registration.example", true, ""),
                ("half a line", true, ""),
                (Sample.WebTunnel(5), false, "Spare"),
            ],
            bridges.Select(bridge => (bridge.Text, bridge.IsOn, bridge.Name)));
        Assert.Equal([null, null, BridgeProblem.NotSupportedAnyMore, BridgeProblem.NotABridge, null], bridges.Select(bridge => (bridge.Check as BridgeCheck.Invalid)?.Problem));
        Assert.Equal([Sample.Obfs4(1)], data.Bridges.Current.Usable.Select(line => line.Raw));
        Assert.All(bridges, bridge => Assert.Null(bridge.Test));
        Assert.Equal((5, 2), (report!.NewBridges, report.UnusableBridges));
    }

    [Fact]
    public async Task Names_that_were_only_saved_are_not_switched_on()
    {
        using var lab = FullLab("3.9");

        var (_, settings) = await lab.RunAsync();

        Assert.Equal("on front.example\non second.example\noff saved.example", settings.TextOf(SettingsRegistry.Fronts));
    }

    [Fact]
    public async Task Onion_addresses_keep_their_keys_and_a_lost_one_is_named_issue_77()
    {
        using var lab = FullLab("3.9");
        await using var data = await lab.OpenAsync();

        var report = await lab.Import().AtFirstStartAsync(data, lab.ListAsync);

        Assert.Equal(
            [("a", "Blog", 80, 8080, "abc", true, "ED25519-V3:key a"), ("b", "Old", 22, 22, "def", false, "ED25519-V3:key b"), ("c", "Lost", 81, 81, "ghi", true, null)],
            data.Onions.Current.All.Select(onion => (onion.Id, onion.Name, onion.Port, onion.TargetPort, onion.Address, onion.IsOn, onion.Key)));
        Assert.Equal(3, report!.NewOnionAddresses);
        Assert.Equal(new ImportRow(ImportOutcome.Unreadable, "PrivateKey", Value: "Lost"), Assert.Single(report.Rows, row => row.Name == "PrivateKey"));
    }

    [Fact]
    public async Task Window_and_network_memory_come_along()
    {
        using var lab = FullLab("3.9");
        await using var data = await lab.OpenAsync();

        await lab.Import().AtFirstStartAsync(data, lab.ListAsync);

        Assert.Equal(new WindowPlace(-8, 20, 1100.5, 760, Maximized: true), data.WindowPlace());
        Assert.Contains("DE/gw:192.0.2.1", data.Networks.Load().ToJson(), StringComparison.Ordinal);
    }

    /// <summary>One encrypted on Windows, one in plain text as on Linux, and a damaged one.</summary>
    [Theory]
    [InlineData("dpapi:v1:c2VhbGVkIHBhc3M6d29yZCAx", "pass:word 1", false)]
    [InlineData("pass:word 1", "pass:word 1", false)]
    [InlineData("dpapi:v1:AAAA", null, true)]
    [InlineData("", null, false)]
    [InlineData(null, null, false)]
    public async Task A_damaged_password_is_named_and_costs_nothing_else(string? stored, string? expected, bool isNamed)
    {
        using var lab = new ImportLab();
        lab.WithSettings("3.9", ("UpstreamProxyPassword", stored));

        var (report, settings) = await lab.RunAsync();

        Assert.Equal(new ProxyLogin("jane", expected), settings.Get(SettingsRegistry.UpstreamLogin));
        Assert.Equal(new ProxyAddress("proxy.example", 3128), settings.Get(SettingsRegistry.UpstreamAddress));
        Assert.Equal(isNamed, report.Rows.Contains(new ImportRow(ImportOutcome.Unreadable, "UpstreamProxyPassword")));
        Assert.All(report.Rows, row => Assert.DoesNotContain("pass", row.Value, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(100, 100)]
    [InlineData(115, 125)]
    [InlineData(130, 125)]
    [InlineData(150, 150)]
    public async Task Every_text_size_of_3_x_has_one_here(int old, int now)
    {
        using var lab = new ImportLab();
        lab.WithSettings("3.13", ("TextScalePercent", old));

        var (_, settings) = await lab.RunAsync();

        Assert.Equal(now, settings.Get(SettingsRegistry.TextSize));
    }

    [Fact]
    public async Task One_damaged_value_does_not_cost_the_others()
    {
        using var lab = new ImportLab();
        lab.WithSettings("3.13", ("AutoConnect", "maybe"), ("PreferredSocksPort", 80), ("SelectedEntryLocation", new JsonArray()));

        var (report, settings) = await lab.RunAsync();

        Assert.Equal(["AutoConnect", "SelectedEntryLocation", "proxy.socksPort"], report.Rows.Where(row => row.Outcome == ImportOutcome.Unreadable).Select(row => row.Name).Order(StringComparer.Ordinal));
        Assert.False(settings.Get(SettingsRegistry.ConnectAtStart));
        Assert.Equal(125, settings.Get(SettingsRegistry.TextSize));
    }

    /// <summary>3.x can still run and have the file open for writing.</summary>
    [Fact]
    public async Task An_open_3_x_does_not_stop_the_import()
    {
        using var lab = new ImportLab();
        lab.WithSettings("3.13");
        await using var held = new FileStream(Path.Combine(lab.OldFolder, "settings.json"), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);

        var (report, settings) = await lab.RunAsync();

        Assert.Empty(report.DamagedFiles);
        Assert.True(settings.Get(SettingsRegistry.ConnectAtStart));
    }

    /// <summary>JSON allows half of a sign, but no text can have it.</summary>
    [Fact]
    public async Task Half_a_sign_in_a_value_does_not_stop_the_import()
    {
        using var lab = new ImportLab();
        lab.Write("settings.json", """{ "HybridTorApps": "\ud800.exe", "MiddleNodeFingerprint": "\ud800", "AutoConnect": true }""");

        var (report, settings) = await lab.RunAsync();

        Assert.True(settings.Get(SettingsRegistry.ConnectAtStart));
        Assert.Contains(new ImportRow(ImportOutcome.Unreadable, "HybridTorApps"), report.Rows);
    }

    /// <summary>Up to 3.12 it was on for everybody, but it did nothing without the system proxy.</summary>
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public async Task Only_who_had_a_use_of_the_dns_leak_protection_reads_about_it(bool isOn, bool systemProxy, bool isNamed)
    {
        using var lab = new ImportLab();
        lab.WithSettings("3.13", ("DnsLeakProtectionEnabled", isOn), ("SystemProxyEnabledByDefault", systemProxy));

        var (report, _) = await lab.RunAsync();

        Assert.Equal(isNamed, report.Rows.Any(row => row is { Name: "DnsLeakProtectionEnabled", Reason: ImportReason.WholeComputerDoesIt }));
    }

    /// <summary>Otherwise it would bring back what the user has switched off here since the first import.</summary>
    [Fact]
    public async Task Nothing_is_imported_while_our_own_settings_cannot_be_read()
    {
        using var lab = new ImportLab { IsPreview = false };
        lab.WithSettings("3.13");
        await using (var data = await lab.OpenAsync())
        {
            await lab.Import().AtFirstStartAsync(data, lab.ListAsync);
            data.Settings.Update(settings => settings.With(SettingsRegistry.ConnectAtStart, false));
        }

        using (new FileStream(Path.Combine(lab.OldFolder, "preferences.json"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await using var data = await lab.OpenAsync();
            Assert.Null(await lab.Import().AtFirstStartAsync(data, lab.ListAsync));
        }

        await using var again = await lab.OpenAsync();
        Assert.False(again.Settings.Current.Get(SettingsRegistry.ConnectAtStart));
    }

    [Fact]
    public async Task One_damaged_file_does_not_cost_the_others()
    {
        using var lab = FullLab("3.13");
        lab.Write("settings.json", "{ \"AutoConnect\": tr");
        lab.Write("window.json", "");
        lab.Write("onion-services.json", "{}");

        var (report, settings) = await lab.RunAsync();

        Assert.Equal(["onion-services.json", "settings.json", "window.json"], report.DamagedFiles);
        Assert.Equal(2, report.NewBridges);
        Assert.False(settings.Get(SettingsRegistry.ConnectAtStart));
        Assert.Equal((true, true), (settings.HasV3Import, settings.HasAnswered));
    }

    [Fact]
    public async Task Without_3_x_nothing_happens_now_or_later()
    {
        using var lab = new ImportLab();
        await using var data = await lab.OpenAsync();
        Assert.Null(await lab.Import().AtFirstStartAsync(data, lab.ListAsync));
        Assert.Null(await lab.Import().AgainAsync(data, lab.ListAsync));
        Assert.Equal((true, false), (data.Settings.Current.HasV3Import, data.Settings.Current.HasAnswered));
        Assert.False(lab.WasAskedForPrograms);

        // Whoever tries 3.x later has to ask for its settings.
        lab.WithSettings("3.13");
        Assert.Null(await lab.Import().AtFirstStartAsync(data, lab.ListAsync));
        Assert.Empty(SettingsRegistry.All.Where(data.Settings.Current.IsChanged));
        Assert.NotNull(await lab.Import().AgainAsync(data, lab.ListAsync));
        Assert.True(data.Settings.Current.Get(SettingsRegistry.ConnectAtStart));
    }

    /// <summary>Older versions knew fewer names, and somebody may have edited the file by hand.</summary>
    [Fact]
    public async Task A_short_file_is_enough()
    {
        using var lab = new ImportLab();
        lab.Write("settings.json", """{ "useTorBridges": true, "SelectedBridgeType": "snowflake", "SmartConnectEnabled": false, "ThemeMode": null }""");

        var (report, settings) = await lab.RunAsync();

        Assert.Equal([SettingsRegistry.Bridges], SettingsRegistry.All.Where(settings.IsChanged));
        Assert.Equal(new ImportRow(ImportOutcome.Taken, "bridges.use", Value: "snowflake"), Assert.Single(report.Rows));
    }

    /// <summary>Turkish has another small I, and Persian other digits and signs.</summary>
    [Theory]
    [InlineData("tr-TR")]
    [InlineData("fa-IR")]
    public async Task The_language_of_the_computer_changes_nothing(string language)
    {
        Assert.Equal(await TextsAsync(), await InLanguageAsync());

        async Task<string> InLanguageAsync()
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(language);
            return await TextsAsync();
        }

        async Task<string> TextsAsync()
        {
            using var lab = new ImportLab { Installed = ["VIVALDI.EXE"] };
            lab.WithSettings("3.9", ("UseHybridRouting", true), ("HybridTorApps", "MAIL.EXE\nWIN.EXE\nwin.exe"), ("BypassCountries", "IT,LI"), ("BlockRoutingRules", "INFO.EXAMPLE"), ("SelectedLocation", "li"));
            var (report, settings) = await lab.RunAsync();
            return string.Join('\n', SettingsRegistry.All.Select(setting => $"{setting.Key} {settings.TextOf(setting)}").Concat(report.Rows.Select(row => $"{row} {row.Value}")));
        }
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public async Task No_value_ever_reaches_the_log(string version)
    {
        using var lab = FullLab(version);
        await using var data = await lab.OpenAsync();

        var report = await lab.Import().AtFirstStartAsync(data, lab.ListAsync);

        Assert.StartsWith("3.x: ", Assert.Single(lab.Log), StringComparison.Ordinal);

        // Words such as "system" are also parts of our own names.
        var values = report!.Rows.SelectMany(row => row.Value.Split('\n')).Where(value => value.Length > 3 && !value.All(char.IsAsciiLetter))
            .Concat(["jane", "Jane", "192.0.2", "example", "key a", "word 1"]).ToList();
        var texts = lab.Log.Concat(report.Rows.Select(row => row.ToString())).Append(report.ToString()).Append(data.Bridges.Current.All[0].ToString()).Append(data.Onions.Current.All[0].ToString());
        Assert.All(values, value => Assert.All(texts, text => Assert.DoesNotContain(value, text, StringComparison.Ordinal)));
    }

    private static ImportLab FullLab(string version, bool isPreview = true)
    {
        var lab = new ImportLab { IsPreview = isPreview };
        lab.Write("settings.json", ImportLab.Sample(version));
        lab.Write("saved-bridges.json", SavedBridges);
        lab.Write("onion-services.json", OnionServices);
        lab.Write("window.json", """{"X":-8,"Y":20,"Width":1100.5,"Height":760,"Maximized":true}""");
        lab.Write("smartconnect-memory.json", """{"DE/gw:192.0.2.1":{"Transport":"obfs4","SucceededUtc":"2026-06-01T10:00:00+00:00"}}""");
        lab.Write("smartconnect-memory-failures.json", """{"DE/gw:192.0.2.1|snowflake":"2026-06-01T09:00:00+00:00"}""");
        lab.Write("smartconnect-country.json", """{"Country":"DE","DetectedUtc":"2026-06-01T09:00:00+00:00"}""");
        return lab;
    }

    private static Dictionary<string, string> Snapshot(string folder) =>
        Directory.GetFiles(folder).ToDictionary(path => path, path => $"{File.GetLastWriteTimeUtc(path):O} {Convert.ToHexString(File.ReadAllBytes(path))}");

    /// <param name="system">The system that the file is read on.</param>
    /// <param name="version">The version that has written the sample.</param>
    /// <param name="settings">Everything that is not the default afterwards.</param>
    /// <param name="notes">What the report says besides "taken".</param>
    private static async Task CheckAsync(SystemKind system, string version, string settings, string notes)
    {
        using var lab = new ImportLab(system);
        lab.Write("settings.json", ImportLab.Sample(version));

        var (report, result) = await lab.RunAsync();

        var changed = SettingsRegistry.All.Where(result.IsChanged).Select(setting => $"{setting.Key}: {result.TextOf(setting).ReplaceLineEndings(", ")}");
        Assert.Equal(settings.ReplaceLineEndings("\n"), string.Join('\n', changed));
        Assert.Equal(notes.ReplaceLineEndings("\n"), string.Join('\n', report.Rows.Where(row => row.Outcome != ImportOutcome.Taken).Select(row => row.ToString().Trim())));
    }
}
