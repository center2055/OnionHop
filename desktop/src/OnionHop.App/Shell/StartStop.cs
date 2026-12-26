using OnionHop.Core.Connecting;

namespace OnionHop.App.Shell;

/// <summary>
/// Connects and disconnects, for everything that can ask for it: the round button, the keyboard, the tray and the start of
/// the program.
/// </summary>
/// <param name="now">The state that the user sees.</param>
/// <param name="request">Makes the connection out of the settings.</param>
/// <param name="connect">Begins to connect.</param>
/// <param name="disconnect">Ends the connection, or the try.</param>
/// <param name="show">Shows a state that does not come from the connection.</param>
internal sealed class StartStop(Func<Snapshot> now, Func<ConnectionRequest> request, Func<ConnectionRequest, Task> connect, Func<Task> disconnect, Action<Snapshot> show)
{
    /// <summary>What the word on the button says. A press that comes too late, when it already says something else, does nothing.</summary>
    /// <param name="connects">Whether the word meant to connect.</param>
    public Task PressAsync(bool connects)
    {
        var view = StartView.Of(now());
        return !view.CanPress || view.Connects != connects ? Task.CompletedTask : connects ? ConnectAsync() : disconnect();
    }

    private async Task ConnectAsync()
    {
        try
        {
            await connect(request());
        }
        catch (ReasonException error)
        {
            // The connection has never heard of this wish, but the user has to see why nothing happens.
            show(now() with { State = new ConnectionState.Failed(FailureReport.Of(error.Reason)) });
        }
    }
}
