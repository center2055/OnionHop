using OnionHop.Core.Computer;
using OnionHop.Core.Runtime;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Computer;

public class AppChoicesTests
{
    private const string TorBrowser = @"C:\Users\Jane Doe\Desktop\Tor Browser\Browser", Local = @"C:\Users\Jane Doe\AppData\Local";

    private static readonly AppChoices Choices = new(
        new AppPlace(SystemKind.Windows, [@"C:\Program Files"], Local),
        path => path == $@"{TorBrowser}\TorBrowser\Tor\tor.exe" || path == $@"{Local}\Chat\Update.exe",
        folder => folder == $@"{Local}\Tools" ? ["3.12.1"] : [],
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

    /// <summary>A rule for the one in the menu would leave the real program outside, and the page would show it in Tor.</summary>
    [Fact]
    public void A_program_whose_menu_only_starts_an_updater_is_the_one_that_runs()
    {
        SeenProgram menu = new("Chat", $@"{Local}\Chat\Update.exe");
        Assert.Equal($@"Chat AppFolder {Local}\Chat", Assert.Single(Names([menu], [])));

        var entry = Assert.Single(Choices.From([menu], [new("Chat crash reporter", $@"{Local}\Chat\next-2.0\crash.exe"), new("Chat", $@"{Local}\Chat\next-2.0\Chat.exe")]));
        Assert.Equal($@"{Local}\Chat\next-2.0\Chat.exe", entry.Program);
    }

    /// <summary>A rule for Python would count for all that runs with it, wherever it lies.</summary>
    [Fact]
    public void Python_beside_its_versions_is_still_offered_to_nobody() => Assert.Empty(Names([], [new("Python", $@"{Local}\Tools\python.exe")]));

    /// <summary>A rule of 3.x for "firefox.exe" catches Tor Browser too, and its Tor has the same name in the list.</summary>
    [Fact]
    public void Of_several_programs_with_one_name_the_first_in_the_folder_is_the_main_one() =>
        Assert.Equal($@"{TorBrowser}\firefox.exe", Assert.Single(Choices.From([], [new(null, $@"{TorBrowser}\TorBrowser\Tor\tor.exe"), new("Firefox", $@"{TorBrowser}\firefox.exe")])).Program);

    [Fact]
    public void An_app_says_which_other_program_loads_its_pages()
    {
        const string pages = @"C:\Program Files\Microsoft\EdgeWebView\Application\159.0.4402.78\msedgewebview2.exe", app = @"C:\Program Files\WindowsApps\Some.WhatsApp_2.2549.3.0_x64__cv1g1gvanyjgm";
        var apps = Choices.From([new("WhatsApp", null, "Some.WhatsApp_cv1g1gvanyjgm")], [new("Helper", $@"{app}\Helper.exe"), new("WhatsApp.Root", $@"{app}\WhatsApp.Root.exe", Pages: pages), new("Microsoft Edge WebView2", pages)]);

        Assert.Equal(["Microsoft Edge WebView2", "WhatsApp"], apps.Select(entry => entry.Name));
        Assert.Equal((null, apps[0].Matcher), (apps[0].PagesBy, apps[1].PagesBy));
        Assert.Equal(new AppMatcher(MatchKind.AppFolder, @"C:\Program Files\Microsoft\EdgeWebView"), apps[1].PagesBy);

        // One that brings its own has it in its folder, and the rule for that counts for both.
        Assert.Null(Choices.EntryOf(new("Chat", @"C:\Program Files\Chat\chat.exe", Pages: @"C:\Program Files\Chat\msedgewebview2.exe")).PagesBy);
    }

    [Fact]
    public void Whoever_has_started_a_WebView2_uses_it()
    {
        const string pages = @"C:\EdgeWebView\msedgewebview2.exe";
        var running = new Dictionary<int, string> { [1] = @"C:\Apps\WhatsApp.exe", [2] = pages, [3] = pages, [4] = @"C:\Apps\mail.exe", [5] = pages };
        var parents = new Dictionary<int, int> { [2] = 1, [3] = 2, [4] = 1, [5] = 77 };

        Assert.Equal([new(@"C:\Apps\WhatsApp.exe", pages)], WebView.FindUsers(running, id => parents.TryGetValue(id, out var parent) ? parent : null));
    }

    private static IEnumerable<string> Names(IEnumerable<SeenProgram> menu, IEnumerable<SeenProgram> running) =>
        Choices.From(menu, running).Select(entry => $"{entry.Name} {entry.Matcher.Kind} {entry.Matcher.Value}");
}
