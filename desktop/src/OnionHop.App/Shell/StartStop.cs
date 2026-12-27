using OnionHop.Core.Connecting;

namespace OnionHop.App.Shell;

/// <summary>
/// Connects and disconnects, for everything that can ask for it: the round button, the keyboard, the tray and the start of
/// the program.
/// </summary>
/// <param name="now">The state that the user sees.</param>
/// <param name="request">Makes the connection out of the settings. True: only for the browser this time, whatever they say.</param>
/// <param name="connect">Begins to connect.</param>
/// <param name="disconnect">Ends the connection, or the try.</param>
/// <param name="show">Shows a state that does not come from the connection.</param>
/// <param name="asksBefore">True: the user has to answer something first, and is being asked now.</param>
internal sealed class StartStop(
    Func<Snapshot> now, Func<bool, ConnectionRequest> request, Func<ConnectionRequest, Task> connect, Func<Task> disconnect, Action<Snapshot> show, Func<bool> asksBefore)
{
    /// <summary>What the word on the button says. A press that comes too late, when it already says something else, does nothing.</summary>
    /// <param name="connects">Whether the word meant to connect.</param>
    /// <param name="onlyBrowser">Only for the browser this time. The settings stay as they are.</param>
    public Task PressAsync(bool connects, bool onlyBrowser = false)
    {
        var view = StartView.Of(now());
        if (!view.CanPress || view.Connects != connects) return Task.CompletedTask;
        return !connects ? disconnect() : asksBefore() ? Task.CompletedTask : ConnectAsync(onlyBrowser);
    }

    private async Task ConnectAsync(bool onlyBrowser)
    {
        try
        {
            await connect(request(onlyBrowser));
        }
        catch (ReasonException error)
        {
            // The connection has never heard of this wish, but the user has to see why nothing happens.
            show(now() with { State = new ConnectionState.Failed(FailureReport.Of(error.Reason)) });
        }
        catch (ObjectDisposedException)
        {
            // The program is ending. That can begin before its start is over, and the window stays for a moment.
        }
    }
}
