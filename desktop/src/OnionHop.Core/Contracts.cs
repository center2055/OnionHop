namespace OnionHop.Core;

/// <summary>
/// Every name that something outside this program relies on: installed older versions, the installer, the website,
/// firewall rules and scripts of the users. Each group says who that is. A test holds every value a second time.
/// Values that only 3.x uses are in <see cref="OldVersion"/>. Core knows no real folders, so paths are relative here.
/// </summary>
public static class Contracts
{
    /// <summary>Window title, name in the tray and folder names.</summary>
    public const string ProductName = "OnionHop";

    /// <summary>Firewall rules, automatic start, the Tor-only rules and services of the users name these programs.</summary>
    public static class Programs
    {
        public const string App = "OnionHopV3";
        public const string CommandLine = "OnionHopV3.Cli";

        /// <summary>The systemd unit in the README starts the command line from here.</summary>
        public const string LinuxFolder = "/opt/onionhop";

        /// <summary>What people type: onionhop.cmd on Windows, a link on Linux.</summary>
        public const string ShortName = "onionhop";
    }

    /// <summary>The installers and uninstallers, old and new, and the automatic start pass these to the app.</summary>
    public static class StartArguments
    {
        public const string Minimized = "--minimized";
        public const string ShutdownExisting = "--shutdown-existing";
        public const string DisableTorOnlyMode = "--disable-tor-only-mode";

        /// <summary>New in 3.13. Its entries stay in the list of the uninstaller when V4 is installed over it.</summary>
        public const string RemoveLeftovers = "--remove-leftovers";
    }

    /// <summary>The installer and a running 3.x use the same names, so 3.x and V4 always see each other.</summary>
    public static class SingleInstance
    {
        public const string Mutex = "OnionHopV3.SingleInstance";
        public const string Pipe = "OnionHopV3.Ipc";

        /// <summary>The two messages, each sent as one line of UTF-8.</summary>
        public const string ShowMessage = "show";
        public const string ShutdownMessage = "shutdown";
    }

    /// <summary>Windows, macOS and the Linux desktops start OnionHop through these entries, which 3.x may have written.</summary>
    public static class AutoStart
    {
        /// <summary>Below HKCU.</summary>
        public const string WindowsRunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public const string WindowsValueName = "OnionHop";

        /// <summary>In the user's home folder.</summary>
        public const string LinuxDesktopFile = ".config/autostart/onionhop.desktop";

        /// <summary>The name and, with .plist, the file in ~/Library/LaunchAgents. 3.x has another one.</summary>
        public const string MacLaunchAgent = "com.onionhop.autostart";
    }

    /// <summary>
    /// Windows finds the installed version by these ids, and the user's PATH holds the folder of the command line.
    /// With another id both versions would stand side by side in the list of programs.
    /// </summary>
    public static class WindowsSetup
    {
        public const string AppId = "{A7E27E1E-1598-41B3-B1C2-8A7F2F4F0D33}";
        public const string CommandLineId = "{E8B6A29F-4B6E-45D8-A17E-5BB4679A49F4}";

        /// <summary>Followed by the id and <see cref="UninstallKeySuffix"/>.</summary>
        public const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\";
        public const string UninstallKeySuffix = "_is1";

        /// <summary>Both below %LOCALAPPDATA%.</summary>
        public const string AppFolder = @"Programs\OnionHop V3";
        public const string CommandLineFolder = @"Programs\OnionHop CLI";

        /// <summary>
        /// The preview is a program of its own beside an OnionHop 3: another id, another name in the list of programs and in the
        /// start menu, and a folder below %ProgramFiles%, where only an administrator can change it.
        /// </summary>
        public const string PreviewId = "{70F32110-E37B-4D89-AE05-815C6C28AB06}";
        public const string PreviewName = "OnionHop Preview";
    }

    /// <summary>macOS keeps permissions under this id. The Mac repository writes it into the app.</summary>
    public static class MacApp
    {
        public const string BundleId = "com.onionhop.v3";
    }

    /// <summary>
    /// 3.13 and V4 undo each other's Tor-only mode with these names (#94). If 3.13 cannot read the file, it never
    /// switches the other programs' firewall rules on again. New fields may only be added.
    /// </summary>
    public static class TorOnlyMode
    {
        public const string RuleGroup = "OnionHop Tor-only mode";
        public const string RuleNamePrefix = "OnionHop Tor-only mode: ";
        public const string TunnelRuleName = "OnionHop Tor-only mode: TUN adapter";

        /// <summary>Below %ProgramData%.</summary>
        public const string StateFile = @"OnionHop\tor-only-mode.json";
        public const string EnabledField = "EnabledUtc";
        public const string OutboundActionsField = "OutboundActions";
        public const string DisabledRulesField = "DisabledRules";

        /// <summary>New in V4. 3.x never writes it, so the setup of the preview knows by it whose mode it is.</summary>
        public const string EnabledByField = "EnabledBy";
        public const string EnabledByUs = "OnionHop 4";
    }

    /// <summary>
    /// What the helper of the tunnel has on a Windows computer. The uninstaller removes it, also after a helper that was
    /// ended by force. The helper itself does not know this file, so a test compares both.
    /// </summary>
    public static class WindowsHelper
    {
        /// <summary>All rules of the tunnel in the firewall have this one name.</summary>
        public const string FirewallRule = "OnionHop tunnel";

        /// <summary>Both below %ProgramFiles%. The first one has the programs of each version, the other one a journal.</summary>
        public const string ProgramsFolder = @"OnionHop\core";
        public const string DataFolder = @"OnionHop\helper";

        /// <summary>Lies in the folder of a version that a setup has put there. Then no other OnionHop removes that folder.</summary>
        public const string SetupMark = "of-the-setup.txt";
    }

    /// <summary>
    /// Firewalls know Tor and the bridge programs by their full path (#74), so these folders stay. The data folder lies
    /// below %APPDATA% (settings) and %LOCALAPPDATA% (programs), on Linux below ~/.config and ~/.local/share, on macOS
    /// both times below ~/Library/Application Support.
    /// </summary>
    public static class Folders
    {
        public const string Data = "OnionHop";

        /// <summary>Settings, engines and Tor data of the previews, so that nothing mixes with an installed 3.x.</summary>
        public const string PreviewData = "OnionHop-preview";

        public const string Tor = "tor";
        public const string Transports = "tor/pluggable_transports";

        /// <summary>Tor data of V4. The folder of 3.x stays as it is, so that going back works.</summary>
        public const string TorData = "tor-data-4";
    }

    /// <summary>The files of V4 in the settings folder. 3.x uses none of these names, because people can go back to it.</summary>
    public static class SettingsFiles
    {
        public const string Preferences = "preferences.json";
        public const string Bridges = "bridges.json";
        public const string Networks = "networks.json";

        /// <summary>The newest public lists of bridges. Without it those in the program count.</summary>
        public const string PublicBridges = "public-bridges.json";
        public const string OnionAddresses = "onion-addresses.json";

        /// <summary>The relays as the last Tor has listed them, for the choice while there is no connection.</summary>
        public const string Relays = "relays.txt";
        public const string WindowState = "window-state.json";

        /// <summary>The password of the proxy in front of Tor and the keys of the onion addresses, never in one of the others.</summary>
        public const string Secrets = "secrets.json";

        /// <summary>When OnionHop last asked for a newer version, and the answer.</summary>
        public const string NewestVersion = "newest-version.txt";

        /// <summary>Cleaned like the log. Only the newest one is kept.</summary>
        public const string CrashReport = "crash-report.txt";
    }

    /// <summary>People typed these into their browsers and other programs.</summary>
    public static class LocalPorts
    {
        public const int Socks = 9050;
        public const int Http = 9080;
    }

    /// <summary>People wrote firewall rules for the interface on Linux.</summary>
    public static class TunnelAdapter
    {
        public const string Name = "OnionHop";

        /// <summary>3.x put four characters behind it that changed with every connect. By this its old adapters are found.</summary>
        public const string OldWindowsPrefix = "OnionHop";
    }

    /// <summary>
    /// The website, the updater of the AppImage, the Arch packages, the update notice of 3.x and links of other people
    /// look for these. {0} is the version, for example 3.13.
    /// </summary>
    public static class Releases
    {
        public const string Repository = "https://github.com/center2055/OnionHop";
        public const string TagPrefix = "v";

        /// <summary>The Android app is released in the same repository and is never an update for the desktop.</summary>
        public const string AndroidTagPrefix = "android-";

        public const string WindowsSetup = "OnionHop-Setup-v3.exe";
        public const string WindowsCommandLineSetup = "OnionHop-CLI-Setup-{0}.exe";
        public const string WindowsPortable = "OnionHopV3-Portable-{0}-win-x64.zip";
        public const string WindowsCommandLinePortable = "OnionHopCLI-Portable-{0}-win-x64.zip";
        public const string AppImageX64 = "OnionHop-x86_64.AppImage";
        public const string AppImageArm64 = "OnionHop-aarch64.AppImage";
        public const string LinuxCommandLineX64 = "OnionHopCLI-{0}-linux-x64.tar.gz";
        public const string LinuxCommandLineArm64 = "OnionHopCLI-{0}-linux-arm64.tar.gz";
        public const string LinuxCommandLineArm = "OnionHopCLI-{0}-linux-arm.tar.gz";
        public const string MacAppArm64 = "OnionHop-{0}-macOS-arm64.dmg";
        public const string MacAppX64 = "OnionHop-{0}-macOS-x64.dmg";
        public const string MacCommandLineArm64 = "OnionHopCLI-{0}-macos-arm64.tar.gz";
        public const string MacCommandLineX64 = "OnionHopCLI-{0}-macos-x64.tar.gz";

        /// <summary>Both are added to the name of the file they belong to.</summary>
        public const string ChecksumSuffix = ".sha256.txt";
        public const string AppImageUpdateSuffix = ".zsync";
    }

    /// <summary>Scripts and services read these. The service in the README does not start again after <see cref="WrongUsage"/>.</summary>
    public static class ExitCodes
    {
        public const int Success = 0;
        public const int Failure = 1;

        /// <summary>An unknown command, option or value. Trying again does not help.</summary>
        public const int WrongUsage = 2;

        /// <summary>Stopped by Ctrl+C or a signal.</summary>
        public const int Stopped = 130;
    }

    /// <summary>Scripts read these fields of the command line's JSON output. New ones may be added, none is renamed.</summary>
    public static class JsonFields
    {
        /// <summary>status and watch.</summary>
        public const string Connected = "connected";
        public const string Status = "status";
        public const string ExitAddress = "ip";
        public const string SocksPort = "socks";
        public const string SharedWithNetwork = "lan";

        /// <summary>New in V4: the name of a <see cref="Connecting.ReasonCode"/>, or null while nothing is wrong.</summary>
        public const string Reason = "reason";

        /// <summary>scan.</summary>
        public const string BridgeType = "type";
        public const string Scanned = "scanned";
        public const string Reachable = "reachable";

        /// <summary>plan.</summary>
        public const string Country = "country";
        public const string Risk = "risk";
        public const string Score = "score";
        public const string Strategies = "strategies";
    }

    /// <summary>
    /// Names that only 3.x writes. V4 imports its settings, recognizes what a crashed 3.x left behind and never uses
    /// one of these names itself.
    /// </summary>
    public static class OldVersion
    {
        /// <summary>3.x starts OnionHopV3.exe with these to get its administrator helper, also from a task at every logon.</summary>
        public const string HelperArgument = "--helper";
        public const string HelperDaemonArgument = "--helper-daemon";
        public const string HelperPipeArgument = "--pipe";

        /// <summary>Followed by 12 hex digits made from the user's id. The task starts the program with the highest rights.</summary>
        public const string HelperTaskPrefix = "OnionHop Persistent Admin Helper ";

        /// <summary>Followed by a dot and 16 hex digits.</summary>
        public const string HelperPipePrefix = "OnionHop.AdminHelper";

        /// <summary>3.x passes this to itself when it starts again as root on macOS.</summary>
        public const string BaseFolderArgument = "--basedir";

        /// <summary>Left by a crash while the kill switch was on: a rule that blocks everything, and the task that lifts it.</summary>
        public const string KillSwitchRule = "OnionHop KillSwitch Emergency Block";
        public const string KillSwitchTask = "OnionHop KillSwitch Cleanup";
        public const string KillSwitchMacAnchor = "com.onionhop.killswitch";
        public const string KillSwitchLinuxChain = "ONIONHOP_KILLSWITCH";

        /// <summary>Left by a crash with DNS through Tor: the comment of the DNS rules, and since 3.13 the task that removes them.</summary>
        public const string DnsRuleComment = "OnionHopV3-OnionDnsProxy";
        public const string DnsTask = "OnionHop DNS Cleanup";
        public const string MacResolverFile = "/etc/resolver/onion";

        /// <summary>The name and, with .plist, the file in ~/Library/LaunchAgents. V4 removes it when it writes its own.</summary>
        public const string MacLaunchAgent = "com.onionhop.v2";

        public const string MacTunnelInterface = "utun99";

        /// <summary>In the settings folder.</summary>
        public const string SettingsFile = "settings.json";
        public const string SavedBridgesFile = "saved-bridges.json";
        public const string OnionServicesFile = "onion-services.json";
        public const string WindowFile = "window.json";
        public const string NetworkMemoryFile = "smartconnect-memory.json";
        public const string NetworkFailuresFile = "smartconnect-memory-failures.json";
        public const string CountryFile = "smartconnect-country.json";

        /// <summary>Marks the two values that 3.x encrypts on Windows: the upstream proxy's password and the onion service keys.</summary>
        public const string SecretPrefix = "dpapi:v1:";

        /// <summary>The kind of a saved entry that is a front name and no bridge.</summary>
        public const string SavedFrontNameKind = "sni";

        /// <summary>Settings that tell whether another value was chosen or is only an old default.</summary>
        public const string SystemProxyMark = "SystemProxyDefaultsVersion";
        public const string BridgeTypeMark = "BridgeTypeDefaultsVersion";
        public const string UpdateCheckMark = "UpdateCheckDefaultsVersion";
        public const string TunnelStackMark = "TunStackDefaultsVersion";
        public const string OwnBridgesMark = "CustomBridgeSourceMigrated";

        /// <summary>
        /// In the folders tor and vpn. 3.x copies its own programs there only when this file does not fit, so V4 deletes
        /// it whenever it writes into the folder. Otherwise 3.x would go on with the programs of V4.
        /// </summary>
        public const string BundleStampFile = ".onionhop-bundle";

        public const string TorDataFolder = "tor-data";
        public const string TunnelFolder = "vpn";

        /// <summary>A second folder in %LOCALAPPDATA%. It holds nothing but caches.</summary>
        public const string CacheFolder = "OnionHop V3";
    }
}
