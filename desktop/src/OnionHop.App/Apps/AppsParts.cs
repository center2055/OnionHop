using OnionHop.App.Start;
using OnionHop.Core.Computer;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;
using OnionHop.Core.Sites;
using OnionHop.Core.Storage;

namespace OnionHop.App.Apps;

/// <summary>What the page Apps needs from the rest of the app.</summary>
/// <param name="System">Programs have other names on each of them.</param>
/// <param name="Settings">Where the rules are.</param>
/// <param name="Connection">Gives one program new relays.</param>
/// <param name="Computer">Knows the programs that are here.</param>
/// <param name="Lists">The public lists that rules for websites need.</param>
/// <param name="Files">Those that the user chooses. Asked for only when they are needed, because the window comes later.</param>
/// <param name="Post">Runs something on the thread of the window, later.</param>
/// <param name="Log">Gets what went wrong, and never the name of a program.</param>
internal sealed record AppsParts(
    SystemKind System,
    Store<AppSettings> Settings,
    IConnection Connection,
    IInstalledApps Computer,
    SiteLists Lists,
    Func<ITextFiles> Files,
    Action<Action> Post,
    Action<string> Log);
