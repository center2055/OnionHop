using System.Text.RegularExpressions;
using OnionHop.Tunnel;
using OnionHop.Tunnel.SingBox;

namespace OnionHop.Tests.Tunnel;

/// <summary>
/// A chosen program that no pattern fits goes past Tor without a word, so each kind has paths that fit and paths that do
/// not (3.13). The paths are the ones that sing-box has shown on real computers.
/// </summary>
public sealed class AppPatternTests
{
    [Theory]
    [InlineData("Discord.exe", @"C:\Users\Jane Doe\AppData\Local\Discord\discord.exe")]
    [InlineData("chrome.exe", @"C:\Program Files\Google\Chrome\Application\Chrome.EXE")]
    [InlineData("Epic Games Launcher.exe", @"D:\Epic Games\Epic Games Launcher.exe")]
    [InlineData("Notepad++ (x64) [2]{3}.exe", @"C:\Tools\notepad++ (x64) [2]{3}.exe")]
    [InlineData("Телеграм.exe", @"C:\Tools\телеграм.exe")]
    [InlineData("discord", @"C:\Tools\Discord.exe")]
    [InlineData("discord", @"C:\Tools\discord")]
    [InlineData("a^b$c", @"C:\Tools\a^b$c.exe")]
    public void A_name_finds_the_program_in_any_folder_and_case_and_without_exe(string name, string path) =>
        Assert.True(Fits(MatchKind.Name, name, TunnelSystem.Windows, path));

    [Theory]
    [InlineData("chrome.exe", @"C:\Tools\notchrome.exe")]
    [InlineData("chrome.exe", @"C:\chrome.exe\other.exe")]
    [InlineData("chrome.exe", @"C:\Tools\chromeXexe")]
    [InlineData("chrome", @"C:\Tools\chrome canary.exe")]
    public void A_name_leaves_other_programs_alone(string name, string path) =>
        Assert.False(Fits(MatchKind.Name, name, TunnelSystem.Windows, path));

    [Theory]
    [InlineData("Google Chrome", "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome", true)]
    [InlineData("Google Chrome", "/Applications/Google Chrome.app/Contents/Frameworks/Google Chrome Framework.framework/Versions/130.0.0.0/Helpers/Google Chrome Helper.app/Contents/MacOS/Google Chrome Helper", true)]
    [InlineData("firefox", "/Applications/Firefox.app/Contents/MacOS/plugin-container.app/Contents/MacOS/plugin-container", true)]
    [InlineData("Google Chrome", "/Applications/Google Chrome Canary.app/Contents/MacOS/Google Chrome Canary", false)]
    [InlineData("Chrome", "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome", false)]
    [InlineData("steam", "/Users/jane/steam.apps/other", false)]
    public void A_name_finds_the_helper_programs_inside_an_app_on_a_mac(string name, string path, bool fits) =>
        Assert.Equal(fits, Fits(MatchKind.Name, name, TunnelSystem.MacOS, path));

    [Theory]
    [InlineData("telegram-deskto", "/usr/bin/telegram-desktop", true)]
    [InlineData("telegram-deskto", "/usr/bin/telegram-deskto", true)]
    [InlineData("telegram-deskto", "/usr/bin/telegram-desktop/other", false)]
    [InlineData("telegram-deskt", "/usr/bin/telegram-desktop", false)]
    [InlineData("Телеграм", "/opt/телеграм", true)]
    [InlineData("firefox", "/usr/lib/firefox/firefox", true)]
    [InlineData("firefox", "/usr/lib/firefox/crashreporter", false)]
    public void The_15_letters_that_linux_keeps_of_a_name_are_enough(string name, string path, bool fits) =>
        Assert.Equal(fits, Fits(MatchKind.Name, name, TunnelSystem.Linux, path));

    [Theory]
    [InlineData(MatchKind.ExactPath, "/opt/a.b/mail", "/opt/a.b/mail", true)]
    [InlineData(MatchKind.ExactPath, "/opt/a.b/mail", "/opt/aXb/mail", false)]
    [InlineData(MatchKind.ExactPath, "/opt/mail", "/opt/Mail", false)]
    [InlineData(MatchKind.ExactPath, "/opt/mail", "/opt/mail2", false)]
    [InlineData(MatchKind.ExactPath, "/opt/mail", "/other/opt/mail", false)]
    [InlineData(MatchKind.AppFolder, "/opt/google/chrome", "/opt/google/chrome/chrome", true)]
    [InlineData(MatchKind.AppFolder, "/opt/google/chrome/", "/opt/google/chrome/chrome", true)]
    [InlineData(MatchKind.AppFolder, "/opt/google/chrome", "/opt/google/chrome-beta/chrome", false)]
    [InlineData(MatchKind.Snap, "firefox", "/snap/firefox/9387/usr/lib/firefox/firefox", true)]
    [InlineData(MatchKind.Snap, "firefox", "/var/lib/snapd/snap/firefox/9390/usr/lib/firefox/firefox", true)]
    [InlineData(MatchKind.Snap, "firefox", "/snap/firefox-esr/1/usr/lib/firefox/firefox", false)]
    [InlineData(MatchKind.Snap, "firefox", "/home/jane/snap/firefox/9387/firefox", false)]
    public void Files_folders_and_snaps_are_found_by_their_path_on_linux(MatchKind kind, string value, string path, bool fits) =>
        Assert.Equal(fits, Fits(kind, value, TunnelSystem.Linux, path));

    [Theory]
    [InlineData(MatchKind.ExactPath, @"C:\Program Files\Mail\mail.exe", @"c:\program files\mail\MAIL.EXE", true)]
    [InlineData(MatchKind.ExactPath, "C:/Program Files/Mail/mail.exe", @"C:\Program Files\Mail\mail.exe", true)]
    [InlineData(MatchKind.ExactPath, @"C:\Program Files\Mail\mail.exe", @"C:\Program Files\Mail\mail.exe.old", false)]
    [InlineData(MatchKind.AppFolder, @"C:\Program Files\Mail", @"C:\Program Files\Mail\4.0\mail.exe", true)]
    [InlineData(MatchKind.AppFolder, @"C:\Program Files\Mail", @"C:\Program Files\Mail2\mail.exe", false)]
    [InlineData(MatchKind.AppFolder, @"\\SERVER\Share\Tools", @"\\server\share\tools\a.exe", true)]
    [InlineData(MatchKind.StorePackage, "Some.App_0123456789abc", @"C:\Program Files\WindowsApps\Some.App_2.1.0.0_x64__0123456789abc\app\a.exe", true)]
    [InlineData(MatchKind.StorePackage, "Some.App_0123456789abc", @"D:\WindowsApps\some.app_2.1.0.0_x64__0123456789ABC\a.exe", true)]
    [InlineData(MatchKind.StorePackage, "Some.App_0123456789abc", @"C:\Program Files\WindowsApps\Some.App_2.1.0.0_x64__zzz3456789abc\a.exe", false)]
    [InlineData(MatchKind.StorePackage, "Some.App_0123456789abc", @"C:\Program Files\WindowsApps\Some.App_2.1.0.0_x64__zzz3456789abc\x_0123456789abc\a.exe", false)]
    [InlineData(MatchKind.StorePackage, "Some.App_0123456789abc", @"C:\Program Files\WindowsApps\Some.App.Beta_2.1.0.0_x64__0123456789abc\a.exe", false)]
    [InlineData(MatchKind.StorePackage, "Some.App_0123456789abc", @"C:\Users\Jane Doe\WindowsApps\Some.App_2.1.0.0_x64__0123456789abc\a.exe", false)]
    public void Files_folders_and_store_packages_are_found_by_their_path_on_windows(MatchKind kind, string value, string path, bool fits) =>
        Assert.Equal(fits, Fits(kind, value, TunnelSystem.Windows, path));

    [Theory]
    [InlineData("/Applications/Some Browser.app/Contents/MacOS/Some Browser", true)]
    [InlineData("/applications/some browser.app/Contents/Helper.app/Contents/MacOS/Helper", true)]
    [InlineData("/Applications/Some Browser.app.old/Contents/MacOS/Some Browser", false)]
    public void Everything_inside_an_app_belongs_to_it(string path, bool fits) =>
        Assert.Equal(fits, Fits(MatchKind.MacBundle, "/Applications/Some Browser.app", TunnelSystem.MacOS, path));

    [Theory]
    [InlineData(@"C:\Lab Programs\Short Name\mail.exe", true)]
    [InlineData(@"C:\LABPRO~1\SHORTN~1\mail.exe", true)]
    [InlineData(@"C:\Lab Programs\SHORTN~1\mail.exe", true)]
    [InlineData(@"C:\LABPRO~2\SHORTN~1\mail.exe", false)]
    public void A_program_that_was_started_by_its_short_path_is_found_too(string path, bool fits)
    {
        const string chosen = @"C:\Lab Programs\Short Name\mail.exe";
        var shortPaths = new Dictionary<string, string> { [chosen] = @"C:\LABPRO~1\SHORTN~1\mail.exe" };

        Assert.Equal(fits, Regex.IsMatch(path, AppPattern.Of(new(MatchKind.ExactPath, chosen), TunnelCases.Environment(TunnelSystem.Windows) with { ShortPaths = shortPaths })));
    }

    [Fact]
    public void A_short_path_that_cannot_belong_to_the_long_one_stops_the_start()
    {
        var wrong = TunnelCases.Environment(TunnelSystem.Windows) with { ShortPaths = new Dictionary<string, string> { [@"C:\a b\c"] = @"C:\AB~1" } };

        Assert.Throws<ArgumentException>(() => AppPattern.Of(new(MatchKind.AppFolder, @"C:\a b\c"), wrong));
    }

    private static bool Fits(MatchKind kind, string value, TunnelSystem system, string path) =>
        Regex.IsMatch(path, AppPattern.Of(new(kind, value), TunnelCases.Environment(system)), RegexOptions.CultureInvariant);
}
