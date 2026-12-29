using OnionHop.Core.Computer;
using OnionHop.Core.Runtime;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Computer;

/// <summary>The paths are those that the tunnel program has seen on real computers (E5).</summary>
public class AppPlaceTests
{
    private static readonly AppPlace Windows = new(SystemKind.Windows, [@"C:\Program Files", @"C:\Program Files (x86)", @"C:\Users\Jane Doe\AppData\Local\Programs"], @"C:\Users\Jane Doe\AppData\Local");
    private static readonly AppPlace Linux = new(SystemKind.Linux, ["/opt", "/usr/lib", "/usr/share", "/app", "/app/lib"]);

    [Theory]
    [InlineData(@"C:\Program Files\Mozilla Firefox\firefox.exe", MatchKind.AppFolder, @"C:\Program Files\Mozilla Firefox", "Mozilla Firefox")]
    [InlineData(@"C:\Program Files\Google\Chrome\Application\chrome.exe", MatchKind.AppFolder, @"C:\Program Files\Google\Chrome", "Chrome")]
    [InlineData(@"c:\program files\Git\mingw64\bin\git.exe", MatchKind.AppFolder, @"c:\program files\Git\mingw64", "mingw64")]
    [InlineData(@"C:\Users\Jane Doe\AppData\Local\Discord\app-1.0.9219\Discord.exe", MatchKind.AppFolder, @"C:\Users\Jane Doe\AppData\Local\Discord", "Discord")]
    [InlineData(@"C:\Users\Jane Doe\AppData\Local\Programs\signal-desktop\Signal.exe", MatchKind.AppFolder, @"C:\Users\Jane Doe\AppData\Local\Programs\signal-desktop", "signal-desktop")]
    [InlineData(@"C:\Program Files\WindowsApps\Some.WhatsApp_2.2549.3.0_x64__cv1g1gvanyjgm\WhatsApp.exe", MatchKind.StorePackage, "Some.WhatsApp_cv1g1gvanyjgm", "WhatsApp")]
    // Roblox has another folder after every update.
    [InlineData(@"C:\Users\Jane Doe\AppData\Local\Roblox\Versions\version-0123456789abcdef\RobloxPlayerBeta.exe", MatchKind.AppFolder, @"C:\Users\Jane Doe\AppData\Local\Roblox", "Roblox")]
    // Nothing here belongs to one program alone, so only the file counts.
    [InlineData(@"C:\Users\Jane Doe\AppData\Local\OneDrive\OneDrive.exe", MatchKind.ExactPath, @"C:\Users\Jane Doe\AppData\Local\OneDrive\OneDrive.exe", "OneDrive")]
    [InlineData(@"C:\Users\Jane Doe\AppData\Local\Temp\1.2.3\setup.exe", MatchKind.ExactPath, @"C:\Users\Jane Doe\AppData\Local\Temp\1.2.3\setup.exe", "setup")]
    [InlineData(@"C:\Program Files\Common Files\Maker\sync.exe", MatchKind.ExactPath, @"C:\Program Files\Common Files\Maker\sync.exe", "sync")]
    [InlineData(@"C:\Program Files\alone.exe", MatchKind.ExactPath, @"C:\Program Files\alone.exe", "alone")]
    [InlineData(@"C:\Program Files\1.2\alone.exe", MatchKind.ExactPath, @"C:\Program Files\1.2\alone.exe", "alone")]
    [InlineData(@"D:\Games\game.exe", MatchKind.ExactPath, @"D:\Games\game.exe", "game")]
    [InlineData(@"\\server\tools\tool.exe", MatchKind.ExactPath, @"\\server\tools\tool.exe", "tool")]
    [InlineData(@"C:\Program Files\nodejs\node.exe", MatchKind.ExactPath, @"C:\Program Files\nodejs\node.exe", "node")]
    public void A_program_on_Windows_is_found_again_after_an_update(string program, MatchKind kind, string value, string name) => Check(Windows, program, kind, value, name);

    [Theory]
    [InlineData("/usr/lib/firefox/firefox", MatchKind.AppFolder, "/usr/lib/firefox", "firefox")]
    [InlineData("/opt/google/chrome/chrome", MatchKind.AppFolder, "/opt/google/chrome", "chrome")]
    [InlineData("/app/lib/firefox/firefox-bin", MatchKind.AppFolder, "/app/lib/firefox", "firefox")]
    [InlineData("/app/discord/Discord", MatchKind.AppFolder, "/app/discord", "discord")]
    [InlineData("/snap/firefox/9387/usr/lib/firefox/firefox", MatchKind.Snap, "firefox", "firefox")]
    [InlineData("/var/lib/snapd/snap/signal-desktop/77/signal-desktop", MatchKind.Snap, "signal-desktop", "signal-desktop")]
    [InlineData("/tmp/.mount_ElemenAbCdEf/usr/bin/element", MatchKind.Name, "element", "element")]
    [InlineData("/tmp/appimage_extracted_0af3/element", MatchKind.Name, "element", "element")]
    [InlineData("/usr/bin/transmission-gtk", MatchKind.ExactPath, "/usr/bin/transmission-gtk", "transmission-gtk")]
    // All of a Flatpak that lies here would be all Flatpaks.
    [InlineData("/app/bin/gajim", MatchKind.ExactPath, "/app/bin/gajim", "gajim")]
    [InlineData("/usr/lib/x86_64-linux-gnu/helper/tool", MatchKind.ExactPath, "/usr/lib/x86_64-linux-gnu/helper/tool", "tool")]
    [InlineData("/usr/lib/systemd/systemd-resolved", MatchKind.ExactPath, "/usr/lib/systemd/systemd-resolved", "systemd-resolved")]
    [InlineData("/usr/lib/python3/python3.12", MatchKind.ExactPath, "/usr/lib/python3/python3.12", "python3.12")]
    [InlineData("/home/jane/tools/tool", MatchKind.ExactPath, "/home/jane/tools/tool", "tool")]
    public void A_program_on_Linux_is_found_again_after_an_update(string program, MatchKind kind, string value, string name) => Check(Linux, program, kind, value, name);

    [Fact]
    public void On_macOS_the_whole_app_counts_because_its_helper_programs_send_the_traffic() =>
        Check(new AppPlace(SystemKind.MacOS, []), "/Applications/Brave Browser.app/Contents/Frameworks/Helper.app/Contents/MacOS/Helper", MatchKind.MacBundle, "/Applications/Brave Browser.app", "Brave Browser");

    /// <summary>Its Tor lies in the same folder, and both have to stay outside together.</summary>
    [Fact]
    public void A_program_with_a_Tor_of_its_own_is_known_from_either_file()
    {
        const string windows = @"C:\Users\Jane Doe\Desktop\Tor Browser\Browser", linux = "/home/jane/tor-browser/Browser";
        Assert.Equal(windows, Windows.FolderWithOwnTor($@"{windows}\firefox.exe", path => path == $@"{windows}\TorBrowser\Tor\tor.exe"));
        Assert.Equal(windows, Windows.FolderWithOwnTor($@"{windows}\TorBrowser\Tor\tor.exe", _ => false));
        Assert.Equal(linux, Linux.FolderWithOwnTor($"{linux}/firefox.real", path => path == $"{linux}/TorBrowser/Tor/tor"));
        Assert.Null(Windows.FolderWithOwnTor(@"C:\Program Files\Mozilla Firefox\firefox.exe", _ => false));

        var matcher = Windows.Of($@"{windows}\firefox.exe", windows);
        Assert.Equal(new AppMatcher(MatchKind.AppFolder, windows), matcher);
        Assert.Equal("Tor Browser", AppPlace.NameOf(matcher));
    }

    /// <summary>The menu shows "Discord.exe" or "Update.exe". What runs lies in a folder beside them that has another name after every update.</summary>
    [Theory]
    [InlineData(@"C:\Users\Jane Doe\AppData\Local\Discord\Update.exe", @"C:\Users\Jane Doe\AppData\Local\Discord")]
    [InlineData(@"C:\Users\Jane Doe\AppData\Local\Discord\Discord.exe", @"C:\Users\Jane Doe\AppData\Local\Discord")]
    [InlineData(@"C:\Users\Jane Doe\AppData\Local\Discord\phoenix-2.0.1\Discord.exe", @"C:\Users\Jane Doe\AppData\Local\Discord")]
    [InlineData(@"C:\Users\Jane Doe\AppData\Local\Microsoft\OneDrive\OneDrive.exe", @"C:\Users\Jane Doe\AppData\Local\Microsoft\OneDrive")]
    [InlineData(@"C:\Users\Jane Doe\AppData\Local\Microsoft\Other\other.exe", null)]
    [InlineData(@"C:\Users\Jane Doe\AppData\Local\Temp\setup.exe", null)]
    [InlineData(@"C:\Users\Jane Doe\AppData\Local\Discord.exe", null)]
    [InlineData(@"C:\Program Files\Discord\Discord.exe", null)]
    public void A_program_that_updates_itself_is_known_by_the_folder_with_its_versions(string program, string? folder) =>
        Assert.Equal(folder, Windows.FolderOfVersions(
            program,
            path => path.EndsWith(@"Discord\Update.exe", StringComparison.Ordinal),
            path => path.EndsWith("OneDrive", StringComparison.Ordinal) || path.EndsWith("Temp", StringComparison.Ordinal) || path.EndsWith("Local", StringComparison.Ordinal) ? ["logs", "26.218.1108.0006"] : ["logs"]));

    [Theory]
    [InlineData("python3.12", true)]
    [InlineData("Java.exe", true)]
    [InlineData("svchost.exe", true)]
    [InlineData("nodepad.exe", false)]
    [InlineData("shotcut", false)]
    public void Whoever_chooses_Python_or_Java_chooses_all_that_runs_with_it(string name, bool isShared) => Assert.Equal(isShared, AppPlace.IsShared(new AppMatcher(MatchKind.Name, name)));

    private static void Check(AppPlace place, string program, MatchKind kind, string value, string name)
    {
        var matcher = place.Of(program);
        Assert.Equal(new AppMatcher(kind, value), matcher);
        Assert.Equal(name, AppPlace.NameOf(matcher));
        Assert.True(PlanCheck.IsApp(matcher));
    }
}
