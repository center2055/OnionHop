using System.Collections.Immutable;
using OnionHop.App.Shell;
using OnionHop.App.Start;
using OnionHop.Core.Connecting;
using OnionHop.Core.Import;
using OnionHop.Core.Net;
using OnionHop.Core.Settings;
using OnionHop.Core.Storage;

namespace OnionHop.App.Settings;

/// <summary>What the page needs from the rest of the app.</summary>
/// <param name="Data">The settings, and how many bridges somebody has.</param>
/// <param name="Facts">What is known from the start.</param>
/// <param name="Cards">The network adapters. Can take a moment.</param>
/// <param name="ImportAgain">Reads the files of OnionHop 3 once more. Null: there are none.</param>
/// <param name="Files">That the user chooses.</param>
/// <param name="DeleteStored">Ends everything and deletes what is stored. Gives the files that are still there.</param>
/// <param name="Leave">Ends the program after that.</param>
/// <param name="SetTorOnly">Tells the Windows firewall to let only Tor out, or everything again. Null: it is done.</param>
/// <param name="Open">Opens a page.</param>
/// <param name="OpenSites">Opens the rules for websites.</param>
/// <param name="Copy">Puts a text on the clipboard. False: another program holds it.</param>
/// <param name="Post">Runs something on the thread of the window, later.</param>
/// <param name="Log">Gets what went wrong.</param>
internal sealed record SettingsParts(
    UserData Data,
    SettingsFacts Facts,
    Func<IEnumerable<NetworkCard>> Cards,
    Func<Task<ImportReport?>> ImportAgain,
    Func<ITextFiles> Files,
    Func<Task<ImmutableArray<string>>> DeleteStored,
    Action Leave,
    Func<bool, Task<Reason?>> SetTorOnly,
    Action<PageKind> Open,
    Action OpenSites,
    Func<string, Task<bool>> Copy,
    Action<Action> Post,
    Action<string> Log)
{
    public AppSettings Settings => Data.Settings.Current;
}
