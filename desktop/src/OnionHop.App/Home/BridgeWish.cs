using OnionHop.App.Start;
using OnionHop.Core.Bridges.Supply;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;
using OnionHop.Core.Storage;

namespace OnionHop.App.Home;

/// <summary>
/// Gets new bridges for somebody who does not get into Tor. It goes on only as long as somebody looks at the sheet about it.
/// </summary>
/// <param name="connection">Gets them.</param>
/// <param name="settings">The country and the proxy.</param>
/// <param name="tell">Gets where it stands. Null: a connection is being made meanwhile, so there is nothing to tell.</param>
internal sealed class BridgeWish(IConnection connection, Store<AppSettings> settings, Action<BridgeNews?> tell)
{
    private CancellationTokenSource? _running;

    public Task AskTorAsync() => GetAsync(new BridgeNews.Asking(), async (proxy, country, cancel) =>
        await connection.AskTorForBridgesAsync(proxy, country, cancel) is { } answer ? new BridgeNews.FromTor(answer) : null);

    public Task LoadListsAsync() => GetAsync(new BridgeNews.Loading(), async (proxy, country, cancel) =>
        await connection.LoadNewListsAsync(proxy, country, cancel) is { } result ? new BridgeNews.Lists(result) : null);

    public void Stop()
    {
        _running?.Cancel();
        _running = null;
    }

    private async Task GetAsync(BridgeNews begun, Func<UpstreamProxy?, string?, CancellationToken, Task<BridgeNews?>> get)
    {
        Stop();
        using var running = new CancellationTokenSource();
        _running = running;
        tell(begun);
        BridgeNews? news;
        try
        {
            var now = settings.Current;
            news = await get(RequestFrom.ProxyOf(now), connection.CountryOf(now.Get(SettingsRegistry.BridgeCountry)), running.Token);
        }
        catch (ReasonException error)
        {
            news = new BridgeNews.FromTor(new TorsAnswer.NoAnswer(error.Reason));
        }
        catch (OperationCanceledException)
        {
            // The user has closed the sheet, or the program ends. Then nobody has stopped it here.
            if (_running == running) _running = null;
            return;
        }

        if (_running != running) return;
        _running = null;
        tell(news);
    }
}
