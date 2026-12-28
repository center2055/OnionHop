using OnionHop.Core.Computer;
using OnionHop.Core.Runtime;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Computer;

public class AppChoicesTests
{
    private const string TorBrowser = @"C:\Users\Jane Doe\Desktop\Tor Browser\Browser";

    private static readonly AppChoices Choices = new(
        new AppPlace(SystemKind.Windows, [@"C:\Program Files"], @"C:\Users\Jane Doe\AppData\Local"),
        path => path == $@"{TorBrowser}\TorBrowser\Tor\tor.exe",
        [@"C:\Windows", @"C:\Program Files\OnionHop"]);

    [Fact]
    public void The_list_has_every_program_once_by_name_and_without_the_helpers_of_others() => Assert.Equal(
        [@"Discord AppFolder C:\Users\Jane Doe\AppData\Local\Discord", @"Firefox AppFolder C:\Program Files\Mozilla Firefox", @"game ExactPath D:\Games\game.exe", "WhatsApp StorePackage Some.WhatsApp_cv1g1gvanyjgm"],
        Names(
            [new("Firefox", @"C:\Program Files\Mozilla Firefox\firefox.exe"), new("WhatsApp", null, "Some.WhatsApp_cv1g1gvanyjgm"), new("FIREFOX", @"C:\program files\Mozilla Firefox\firefox.exe")],
            [
                new("Firefox plugin container", @"C:\Program Files\Mozilla Firefox\plugin-container.exe"),
                new("WhatsApp helper", @"C:\Program Files\WindowsApps\Some.WhatsApp_2.2549.3.0_x64__cv1g1gvanyjgm\Helper.exe"),
                new("Discord crash reporter", @"C:\Users\Jane Doe\AppData\Local\Discord\app-1.0.9219\crash.exe"),
                new("Discord", @"C:\Users\Jane Doe\AppData\Local\Discord\app-1.0.9219\Discord.exe"),
                new(null, @"D:\Games\game.exe"),
            ]));

    /// <summary>Office lies in one folder with all its programs, and people look for each by its own name.</summary>
    [Fact]
    public void Programs_that_share_a_folder_can_all_be_found_by_their_names() => Assert.Equal(
        [@"Excel AppFolder C:\Program Files\Office\root\Office16", @"Outlook AppFolder C:\Program Files\Office\root\Office16"],
        Names([new("Outlook", @"C:\Program Files\Office\root\Office16\OUTLOOK.EXE"), new("Excel", @"C:\Program Files\Office\root\Office16\EXCEL.EXE")], []));

    [Fact]
    public void What_nobody_has_to_choose_is_not_there() => Assert.Empty(Names(
        [
            new("Notepad", @"C:\Windows\notepad.exe"),
            new("OnionHop", @"C:\Program Files\OnionHop\OnionHop.exe"),
            new("Uninstall Chat", @"C:\Program Files\Chat\unins000.exe"),
            new("Python", @"C:\Program Files\Python\python.exe"),
            new("A web page", null),
            new("Broken", "not a path"),
        ],
        []));

    [Fact]
    public void Tor_Browser_is_known_by_the_Tor_that_it_brings()
    {
        var entry = Assert.Single(Choices.From([], [new("Firefox", $@"{TorBrowser}\firefox.exe"), new(null, $@"{TorBrowser}\TorBrowser\Tor\tor.exe")]));
        Assert.True(entry.HasOwnTor);
        Assert.Equal(("Tor Browser", new AppMatcher(MatchKind.AppFolder, TorBrowser)), (entry.Name, entry.Matcher));
        Assert.False(Choices.EntryOf(new(null, @"C:\Program Files\Mozilla Firefox\firefox.exe")).HasOwnTor);
    }

    private static IEnumerable<string> Names(IEnumerable<SeenProgram> menu, IEnumerable<SeenProgram> running) =>
        Choices.From(menu, running).Select(entry => $"{entry.Name} {entry.Matcher.Kind} {entry.Matcher.Value}");
}
