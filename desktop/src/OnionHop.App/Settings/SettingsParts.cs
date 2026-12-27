using System.Collections.Immutable;
using OnionHop.App.Shell;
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
/// <param name="SaveFile">Gets a name to begin with and the text. Null: the user has changed their mind.</param>
/// <param name="OpenFile">Null: the user has changed their mind.</param>
/// <param name="DeleteStored">Ends everything and deletes what is stored. Gives the files that are still there.</param>
/// <param name="DataFolder">Where the files are.</param>
/// <param name="Leave">Ends the program after that.</param>
/// <param name="Open">Opens a page.</param>
/// <param name="Copy">Puts a text on the clipboard.</param>
/// <param name="Post">Runs something on the thread of the window, later.</param>
/// <param name="Log">Gets what went wrong.</param>
internal sealed record SettingsParts(
    UserData Data,
    SettingsFacts Facts,
    Func<IEnumerable<NetworkCard>> Cards,
    Func<Task<ImportReport?>> ImportAgain,
    Func<string, string, Task<bool?>> SaveFile,
    Func<Task<string?>> OpenFile,
    Func<Task<ImmutableArray<string>>> DeleteStored,
    string DataFolder,
    Action Leave,
    Action<PageKind> Open,
    Func<string, Task> Copy,
    Action<Action> Post,
    Action<string> Log)
{
    public AppSettings Settings => Data.Settings.Current;
}
