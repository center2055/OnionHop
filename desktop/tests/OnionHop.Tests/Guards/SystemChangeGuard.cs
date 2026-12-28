using System.Text.RegularExpressions;

namespace OnionHop.Tests.Guards;

/// <summary>
/// Only the helper asks the system for changes that need an administrator. So there is one place to check for
/// security, and "Only my browser" can never ask for a password (#84). The proxy of the user is changed in one place
/// for each system.
/// </summary>
public sealed partial class SystemChangeGuard
{
    /// <summary>A line here is an exception from the rule above. Say why it cannot be done by the helper.</summary>
    private static readonly IReadOnlyDictionary<string, string> AllowedPlaces = new Dictionary<string, string>
    {
        ["src/OnionHop.Helper/"] = "The one program that runs as administrator or root.",
        ["ci/tunnel-machine.ps1"] = "Reads the rules of the firewall, changes the server for names and puts back what a run has left when its time is up, on a machine that is thrown away afterwards.",
        ["ci/tunnel-common.ps1"] = "Saves the rules of the firewall for the end, on a machine that is thrown away afterwards.",
        ["ci/app-tunnel.ps1"] = "Saves the rules of the firewall for the end, on a machine that is thrown away afterwards.",
        ["ci/tor-only-real.ps1"] = "Lets the service of the machine out while the Tor-only mode is tried, on a machine that is thrown away afterwards.",
        ["ci/setup-"] = "Compares tasks, services and rules before and after a setup, and plants some of its own, on a machine that is thrown away afterwards.",
        ["ci/helper-lab.ps1"] = "Looks at the rules that the helper has left, on a machine that is thrown away afterwards.",
        ["packaging/windows/"] = "The setup is started as administrator, puts the helper into its folder and removes the logon tasks of 3.x.",
        ["src/OnionHop.Platform/Windows/WindowsHelperStarter.cs"] = "Asks the user for the helper, the only place that does.",
        ["src/OnionHop.Platform/Windows/WinInet.cs"] = "The proxy belongs to the user, and Windows changes it without an administrator.",
        ["src/OnionHop.Platform/Linux/GnomeProxyStore.cs"] = "The proxy belongs to the user, and GNOME changes it without an administrator.",
        ["src/OnionHop.Platform/Linux/KdeProxyStore.cs"] = "The proxy belongs to the user, and KDE changes it without an administrator.",
        ["src/OnionHop.Platform/MacOS/MacProxyStore.cs"] = "macOS lets the administrator of the Mac change the proxy without a password, and the helper is only for the tunnel.",
        ["src/OnionHop.Platform/Linux/LinuxHelperStarter.cs"] = "Asks the user for the helper, the only place that does.",
        ["src/OnionHop.Tunnel/LinuxFolders.cs"] = "Only looks whether the firewall programs of Linux are there.",
        ["src/OnionHop.App/Start/AppStart.cs"] = "Holds the command that the user can copy into a terminal.",
        ["src/OnionHop.Cli/Sentences.cs"] = "Tells the user what to install or to type.",
        ["tests/OnionHop.Tests/Cli/CommandLineTunnelTests.cs"] = "Reads what the user is told to type.",
        ["tests/OnionHop.Tests/Helper/Linux/"] = "Stands in for the tools of Linux and never runs them.",
        ["tests/OnionHop.Tests/Platform/Fake"] = "Stands in for the tools of the desktops and never runs them.",
        ["tests/OnionHop.Tests/Platform/RealDesktop.cs"] = "Runs only on machines of GitHub that are thrown away afterwards.",
        ["tests/OnionHop.Tests/Platform/OnlyMyBrowserTests.cs"] = "Proves that these tools would be an error, and never runs them.",
        ["ci/app-window.sh"] = "Only reads the proxy of the desktop, and runs only on machines of GitHub that are thrown away afterwards.",
        ["ci/censored.sh"] = "Blocks Tor like a censor, only on machines of GitHub that are thrown away afterwards.",
        ["ci/try-testers-archive.sh"] = "Gives the unpacked archive to the user of a service, only on machines of GitHub that are thrown away afterwards.",
        ["ci/tunnel-linux"] = "Gives containers a firewall and a user who may ask for root, only on machines of GitHub that are thrown away afterwards.",
        ["ci/command-line.sh"] = "Installs the service of the README, only on machines of GitHub that are thrown away afterwards.",
        ["tests/OnionHop.Tests/Helper/FirewallScriptsTests.cs"] = "Puts functions of its own in the place of these commands, and the real ones cannot be found there.",
        ["tests/OnionHop.Tests/Guards/"] = "Holds the words themselves and never runs them.",
    };

    [Fact]
    public void Only_the_helper_changes_the_system() => Found.Nothing(SourceTree.ReadAll().SelectMany(Find));

    [Fact]
    public void Every_exception_has_a_reason_and_a_place()
    {
        var files = SourceTree.ReadAll();

        Assert.All(AllowedPlaces, place =>
        {
            Assert.EndsWith(".", place.Value);
            Assert.True(files.Any(file => file.Path.StartsWith(place.Key, StringComparison.Ordinal)), $"{place.Key} does not exist.");
        });
    }

    [Theory]
    [InlineData("""start.Verb = "runas";""")]
    [InlineData("""Run("pkexec", helper);""")]
    [InlineData("""Run("/usr/bin/sudo", "-n", helper);""")]
    [InlineData("""Run("osascript", $"do shell script \"{command}\" with administrator privileges");""")]
    [InlineData("""Run("netsh.exe", "advfirewall reset");""")]
    [InlineData("""Run("sc", "stop", "x");""")]
    [InlineData("""Run("cmd", "/c sc.exe delete x");""")]
    [InlineData("""Run("cmd", "/c sc delete x");""")]
    [InlineData("""Run("schtasks", "/create");""")]
    [InlineData("""var script = "New-NetFirewallRule -DisplayName x";""")]
    [InlineData("""var script = "Register-ScheduledTask -TaskName x";""")]
    [InlineData("""var script = "Add-DnsClientNrptRule -Namespace .";""")]
    [InlineData("""Run("nft", "-f", file);""")]
    [InlineData("""Run("ip6tables", "-F");""")]
    [InlineData("""Run("pfctl", "-d");""")]
    [InlineData("""Run("networksetup", "-setwebproxy");""")]
    [InlineData("""Run("gsettings", "set");""")]
    [InlineData("""Run("kwriteconfig6", "--file");""")]
    [InlineData("""var entry = "InternetSetOptionW";""")]
    public void A_wrong_call_is_found(string line)
    {
        Assert.Single(Find(new SourceFile("src/OnionHop.Core/A.cs", line)));
        Assert.Single(Find(new SourceFile("packaging/a.sh", line)));
        Assert.Single(Find(new SourceFile("packaging/linux/AppRun", line)));
        Assert.Empty(Find(new SourceFile("src/OnionHop.Helper/A.cs", line)));
    }

    [Theory]
    [InlineData("a.cs", "// sudo is never used here")]
    [InlineData("a.cs", "var sc = \"The way to use schoolboys\";")]
    [InlineData("a.cs", "var script = \"Get-NetFirewallProfile | Select-Object Name\";")]
    [InlineData("a.sh", "# sudo is never used here")]
    [InlineData("a.md", "sudo apt install onionhop")]
    public void A_mere_mention_is_left_alone(string path, string line) => Assert.Empty(Find(new SourceFile(path, line)));

    private static IEnumerable<string> Find(SourceFile file)
    {
        if (AllowedPlaces.Keys.Any(place => file.Path.StartsWith(place, StringComparison.Ordinal)))
        {
            return [];
        }

        // In C# a command always stands in a text. Scripts and build files can have any name, so only files that
        // nobody runs are left out.
        var commands = file.EndsWith(".cs") ? CSharpText.Read(file.Text).Strings
            : file.EndsWith(".md", ".json", ".txt") ? ""
            : ScriptComment().Replace(file.Text, "");
        return SystemChange().Matches(commands)
            .GroupBy(match => CSharpText.LineAt(commands, match.Index), match => match.Value)
            .Select(line => $"{file.Path}:{line.Key} uses {line.First()}");
    }

    // The commands of PowerShell that only read begin with Get.
    [GeneratedRegex(@"\b(runas|pkexec|sudo|administrator privileges|netsh|schtasks|nft|ip6?tables|pfctl|networksetup|gsettings|kwriteconfig\d?|InternetSetOption[AW]?|(?!Get-)\w+-(NetFirewall|ScheduledTask|DnsClient)\w*)\b|""sc""|\bsc(\.exe|\s+(create|config|start|stop|delete|sdset|failure))\b", RegexOptions.IgnoreCase)]
    private static partial Regex SystemChange();

    [GeneratedRegex(@"^[ \t]*[#;][^\r\n]*", RegexOptions.Multiline)]
    private static partial Regex ScriptComment();
}
