using OnionHop.App.Settings;
using OnionHop.App.Shell;
using OnionHop.App.Start;
using OnionHop.Core.Relays;
using OnionHop.Core.Settings;
using OnionHop.Core.Storage;

namespace OnionHop.App.Home;

/// <summary>What Home needs from the rest of the app.</summary>
/// <param name="Settings">What the user has chosen.</param>
/// <param name="Relays">The last list of the network.</param>
/// <param name="StartStop">The round button.</param>
/// <param name="Connection">For what the other buttons do.</param>
/// <param name="Outside">This computer and the internet.</param>
/// <param name="Open">Opens a page.</param>
/// <param name="OpenSetting">Opens the page with the settings at one of them.</param>
/// <param name="OpenReport">Shows what somebody can send who asks for help.</param>
/// <param name="Copy">Puts a text on the clipboard. False: another program holds it.</param>
/// <param name="Time">For the clock and for pauses.</param>
/// <param name="Post">Runs something on the thread of the window, later.</param>
/// <param name="Log">Gets what went wrong.</param>
internal sealed record HomeParts(
    Store<AppSettings> Settings,
    Store<RelayList> Relays,
    StartStop StartStop,
    IConnection Connection,
    Outside Outside,
    Action<PageKind> Open,
    Action<RowId> OpenSetting,
    Action OpenReport,
    Func<string, Task<bool>> Copy,
    TimeProvider Time,
    Action<Action> Post,
    Action<string> Log);
