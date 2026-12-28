using System.Reflection;
using OnionHop.Core;
using OnionHop.Helper;
using OnionHop.Helper.Windows;
using OnionHop.Tunnel;

namespace OnionHop.Tests;

/// <summary>
/// The values are written out a second time on purpose. If this test is red, a name was changed that installed
/// versions, scripts or firewall rules of the users rely on: read who uses it before you change the list.
/// </summary>
public sealed class ContractsTests
{
    private static readonly IReadOnlyDictionary<string, object> Expected = new Dictionary<string, object>
    {
        ["ProductName"] = "OnionHop",

        ["Programs.App"] = "OnionHopV3",
        ["Programs.CommandLine"] = "OnionHopV3.Cli",
        ["Programs.LinuxFolder"] = "/opt/onionhop",
        ["Programs.ShortName"] = "onionhop",

        ["StartArguments.Minimized"] = "--minimized",
        ["StartArguments.ShutdownExisting"] = "--shutdown-existing",
        ["StartArguments.DisableTorOnlyMode"] = "--disable-tor-only-mode",
        ["StartArguments.RemoveLeftovers"] = "--remove-leftovers",

        ["SingleInstance.Mutex"] = "OnionHopV3.SingleInstance",
        ["SingleInstance.Pipe"] = "OnionHopV3.Ipc",
        ["SingleInstance.ShowMessage"] = "show",
        ["SingleInstance.ShutdownMessage"] = "shutdown",

        ["AutoStart.WindowsRunKey"] = @"Software\Microsoft\Windows\CurrentVersion\Run",
        ["AutoStart.WindowsValueName"] = "OnionHop",
        ["AutoStart.LinuxDesktopFile"] = ".config/autostart/onionhop.desktop",
        ["AutoStart.MacLaunchAgent"] = "com.onionhop.autostart",

        ["WindowsSetup.AppId"] = "{A7E27E1E-1598-41B3-B1C2-8A7F2F4F0D33}",
        ["WindowsSetup.CommandLineId"] = "{E8B6A29F-4B6E-45D8-A17E-5BB4679A49F4}",
        ["WindowsSetup.UninstallKey"] = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\",
        ["WindowsSetup.UninstallKeySuffix"] = "_is1",
        ["WindowsSetup.AppFolder"] = @"Programs\OnionHop V3",
        ["WindowsSetup.CommandLineFolder"] = @"Programs\OnionHop CLI",
        ["WindowsSetup.PreviewId"] = "{70F32110-E37B-4D89-AE05-815C6C28AB06}",
        ["WindowsSetup.PreviewName"] = "OnionHop Preview",

        ["MacApp.BundleId"] = "com.onionhop.v3",

        ["WindowsHelper.FirewallRule"] = "OnionHop tunnel",
        ["WindowsHelper.ProgramsFolder"] = @"OnionHop\core",
        ["WindowsHelper.DataFolder"] = @"OnionHop\helper",
        ["WindowsHelper.SetupMark"] = "of-the-setup.txt",

        ["TorOnlyMode.RuleGroup"] = "OnionHop Tor-only mode",
        ["TorOnlyMode.RuleNamePrefix"] = "OnionHop Tor-only mode: ",
        ["TorOnlyMode.TunnelRuleName"] = "OnionHop Tor-only mode: TUN adapter",
        ["TorOnlyMode.StateFile"] = @"OnionHop\tor-only-mode.json",
        ["TorOnlyMode.EnabledField"] = "EnabledUtc",
        ["TorOnlyMode.OutboundActionsField"] = "OutboundActions",
        ["TorOnlyMode.DisabledRulesField"] = "DisabledRules",
        ["TorOnlyMode.EnabledByField"] = "EnabledBy",
        ["TorOnlyMode.EnabledByUs"] = "OnionHop 4",

        ["Folders.Data"] = "OnionHop",
        ["Folders.PreviewData"] = "OnionHop-preview",
        ["Folders.Tor"] = "tor",
        ["Folders.Transports"] = "tor/pluggable_transports",
        ["Folders.TorData"] = "tor-data-4",

        ["SettingsFiles.Preferences"] = "preferences.json",
        ["SettingsFiles.Bridges"] = "bridges.json",
        ["SettingsFiles.Networks"] = "networks.json",
        ["SettingsFiles.PublicBridges"] = "public-bridges.json",
        ["SettingsFiles.OnionAddresses"] = "onion-addresses.json",
        ["SettingsFiles.Relays"] = "relays.txt",
        ["SettingsFiles.WindowState"] = "window-state.json",
        ["SettingsFiles.Secrets"] = "secrets.json",
        ["SettingsFiles.NewestVersion"] = "newest-version.txt",
        ["SettingsFiles.CrashReport"] = "crash-report.txt",

        ["LocalPorts.Socks"] = 9050,
        ["LocalPorts.Http"] = 9080,

        ["TunnelAdapter.Name"] = "OnionHop",
        ["TunnelAdapter.OldWindowsPrefix"] = "OnionHop",

        ["Releases.Repository"] = "https://github.com/center2055/OnionHop",
        ["Releases.TagPrefix"] = "v",
        ["Releases.AndroidTagPrefix"] = "android-",
        ["Releases.WindowsSetup"] = "OnionHop-Setup-v3.exe",
        ["Releases.WindowsCommandLineSetup"] = "OnionHop-CLI-Setup-{0}.exe",
        ["Releases.WindowsPortable"] = "OnionHopV3-Portable-{0}-win-x64.zip",
        ["Releases.WindowsCommandLinePortable"] = "OnionHopCLI-Portable-{0}-win-x64.zip",
        ["Releases.AppImageX64"] = "OnionHop-x86_64.AppImage",
        ["Releases.AppImageArm64"] = "OnionHop-aarch64.AppImage",
        ["Releases.LinuxCommandLineX64"] = "OnionHopCLI-{0}-linux-x64.tar.gz",
        ["Releases.LinuxCommandLineArm64"] = "OnionHopCLI-{0}-linux-arm64.tar.gz",
        ["Releases.LinuxCommandLineArm"] = "OnionHopCLI-{0}-linux-arm.tar.gz",
        ["Releases.MacAppArm64"] = "OnionHop-{0}-macOS-arm64.dmg",
        ["Releases.MacAppX64"] = "OnionHop-{0}-macOS-x64.dmg",
        ["Releases.MacCommandLineArm64"] = "OnionHopCLI-{0}-macos-arm64.tar.gz",
        ["Releases.MacCommandLineX64"] = "OnionHopCLI-{0}-macos-x64.tar.gz",
        ["Releases.ChecksumSuffix"] = ".sha256.txt",
        ["Releases.AppImageUpdateSuffix"] = ".zsync",

        ["ExitCodes.Success"] = 0,
        ["ExitCodes.Failure"] = 1,
        ["ExitCodes.WrongUsage"] = 2,
        ["ExitCodes.Stopped"] = 130,

        ["JsonFields.Connected"] = "connected",
        ["JsonFields.Status"] = "status",
        ["JsonFields.ExitAddress"] = "ip",
        ["JsonFields.SocksPort"] = "socks",
        ["JsonFields.SharedWithNetwork"] = "lan",
        ["JsonFields.Reason"] = "reason",
        ["JsonFields.BridgeType"] = "type",
        ["JsonFields.Scanned"] = "scanned",
        ["JsonFields.Reachable"] = "reachable",
        ["JsonFields.Country"] = "country",
        ["JsonFields.Risk"] = "risk",
        ["JsonFields.Score"] = "score",
        ["JsonFields.Strategies"] = "strategies",

        ["OldVersion.HelperArgument"] = "--helper",
        ["OldVersion.HelperDaemonArgument"] = "--helper-daemon",
        ["OldVersion.HelperPipeArgument"] = "--pipe",
        ["OldVersion.HelperTaskPrefix"] = "OnionHop Persistent Admin Helper ",
        ["OldVersion.HelperPipePrefix"] = "OnionHop.AdminHelper",
        ["OldVersion.BaseFolderArgument"] = "--basedir",
        ["OldVersion.KillSwitchRule"] = "OnionHop KillSwitch Emergency Block",
        ["OldVersion.KillSwitchTask"] = "OnionHop KillSwitch Cleanup",
        ["OldVersion.KillSwitchMacAnchor"] = "com.onionhop.killswitch",
        ["OldVersion.KillSwitchLinuxChain"] = "ONIONHOP_KILLSWITCH",
        ["OldVersion.DnsRuleComment"] = "OnionHopV3-OnionDnsProxy",
        ["OldVersion.DnsTask"] = "OnionHop DNS Cleanup",
        ["OldVersion.MacResolverFile"] = "/etc/resolver/onion",
        ["OldVersion.MacLaunchAgent"] = "com.onionhop.v2",
        ["OldVersion.MacTunnelInterface"] = "utun99",
        ["OldVersion.SettingsFile"] = "settings.json",
        ["OldVersion.SavedBridgesFile"] = "saved-bridges.json",
        ["OldVersion.OnionServicesFile"] = "onion-services.json",
        ["OldVersion.WindowFile"] = "window.json",
        ["OldVersion.NetworkMemoryFile"] = "smartconnect-memory.json",
        ["OldVersion.NetworkFailuresFile"] = "smartconnect-memory-failures.json",
        ["OldVersion.CountryFile"] = "smartconnect-country.json",
        ["OldVersion.SecretPrefix"] = "dpapi:v1:",
        ["OldVersion.SavedFrontNameKind"] = "sni",
        ["OldVersion.SystemProxyMark"] = "SystemProxyDefaultsVersion",
        ["OldVersion.BridgeTypeMark"] = "BridgeTypeDefaultsVersion",
        ["OldVersion.UpdateCheckMark"] = "UpdateCheckDefaultsVersion",
        ["OldVersion.TunnelStackMark"] = "TunStackDefaultsVersion",
        ["OldVersion.OwnBridgesMark"] = "CustomBridgeSourceMigrated",
        ["OldVersion.BundleStampFile"] = ".onionhop-bundle",
        ["OldVersion.TorDataFolder"] = "tor-data",
        ["OldVersion.TunnelFolder"] = "vpn",
        ["OldVersion.CacheFolder"] = "OnionHop V3",
    };

    [Fact]
    public void No_fixed_name_was_changed_by_accident()
    {
        var real = new Dictionary<string, object>(ConstantsOf(typeof(Contracts)));

        Assert.Equal(Expected.Keys.Order(), real.Keys.Order());
        Assert.All(Expected, expected => Assert.Equal(expected.Value, real[expected.Key]));
    }

    /// <summary>People can go back to 3.x, so V4 never writes into its files.</summary>
    [Fact]
    public void The_settings_files_have_names_that_the_old_version_does_not_use()
    {
        var old = ConstantsOf(typeof(Contracts.OldVersion)).Select(constant => constant.Value);

        Assert.Empty(ConstantsOf(typeof(Contracts.SettingsFiles)).Select(constant => constant.Value).Intersect(old));
    }

    /// <summary>The helper knows nothing of the app, so it has names of its own for the same things.</summary>
    [Fact]
    public void The_uninstaller_finds_what_the_helper_has_left()
    {
        var folders = new ProtectedFolders("programs");

        Assert.Equal(CleanUp.FirewallRule, Contracts.WindowsHelper.FirewallRule);
        Assert.Equal(Below(Contracts.WindowsHelper.ProgramsFolder), folders.Core);
        Assert.Equal(Below(Contracts.WindowsHelper.DataFolder), folders.HelperData);
        Assert.Equal(CoreFolder.SetupMark, Contracts.WindowsHelper.SetupMark);

        static string Below(string folder) => Path.Combine(["programs", .. folder.Split('\\')]);
    }

    /// <summary>The app, the helper and 3.13 mean the same rules and the same file.</summary>
    [Fact]
    public void The_helper_switches_the_Tor_only_mode_of_3_x() // (#94)
    {
        Assert.Equal(Contracts.TorOnlyMode.RuleGroup, TorOnlyMode.RuleGroup);
        Assert.Equal(Contracts.TorOnlyMode.RuleNamePrefix, TorOnlyMode.RuleNamePrefix);
        Assert.Equal(Contracts.TorOnlyMode.TunnelRuleName, FirewallScripts.TunnelRule);
        Assert.Equal(Contracts.TorOnlyMode.StateFile, TorOnlyMode.StateFile);
        Assert.Equal(Contracts.TorOnlyMode.EnabledByUs, TorOnlyRecord.Us);
    }

    private static IEnumerable<KeyValuePair<string, object>> ConstantsOf(Type type, string prefix = "") => type
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(field => KeyValuePair.Create(prefix + field.Name, field.GetRawConstantValue()!))
        .Concat(type.GetNestedTypes().SelectMany(nested => ConstantsOf(nested, $"{prefix}{nested.Name}.")));
}
