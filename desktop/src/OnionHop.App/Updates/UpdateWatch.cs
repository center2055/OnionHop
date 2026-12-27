using OnionHop.App.Shell;
using OnionHop.Core.Connecting;
using OnionHop.Core.Net;
using OnionHop.Core.Settings;
using OnionHop.Core.Storage;

namespace OnionHop.App.Updates;

/// <summary>What came of a question for a new version.</summary>
internal enum UpdateAnswer
{
    UpToDate,
    Newer,

    /// <summary>Nobody has answered.</summary>
    None,

    /// <summary>Not asked: without Tor GitHub would see who asks.</summary>
    WouldBeSeen,

    /// <summary>The same with a proxy of the user, whose address GitHub would see then.</summary>
    ProxyWouldBeSeen,

    /// <summary>Not asked: the connection is just coming, going or away.</summary>
    NotNow,
}

/// <summary>Lets <see cref="UpdateNotice"/> ask while a connection stands and the user wants to hear of new versions.</summary>
internal sealed class UpdateWatch : IDisposable
{
    private readonly UpdateNotice _notice;
    private readonly Store<AppSettings> _settings;
    private readonly SnapshotSource _source;
    private readonly Action<Action> _post;
    private (int Port, UpdateChannel Channel)? _asks;
    private CancellationTokenSource? _stop;

    /// <param name="notice">Asks.</param>
    /// <param name="settings">Whether the user wants it, and of which versions.</param>
    /// <param name="source">Tells when Tor is there.</param>
    /// <param name="post">Runs something on the thread of the window, later.</param>
    public UpdateWatch(UpdateNotice notice, Store<AppSettings> settings, SnapshotSource source, Action<Action> post)
    {
        (_notice, _settings, _source, _post) = (notice, settings, source, post);
        source.Changed += _ => Follow();
        settings.Changed += () => post(OnSettingsChanged);
        Show();
    }

    /// <summary>On the thread of the window.</summary>
    public event Action? Changed;

    /// <summary>The tag of a newer version. Null: none that is known, or the user does not want to hear of it.</summary>
    public string? Tag { get; private set; }

    private bool IsWanted => _settings.Current.Get(SettingsRegistry.UpdateNotice);

    private UpdateChannel Channel => _settings.Current.Get(SettingsRegistry.UpdateChannel) ?? _notice.UsualChannel;

    /// <summary>The same for a user who has asked for it, whatever the setting says.</summary>
    public string? Newest => _notice.Known(Channel);

    /// <summary>For a click, whatever the setting says.</summary>
    /// <param name="mayBeSeen">The user knows that without Tor GitHub sees where the question comes from, and wants it nevertheless.</param>
    public async Task<UpdateAnswer> AskNowAsync(bool mayBeSeen)
    {
        var now = _source.Current;
        if (now is { State: ConnectionState.Connected, Ports.Socks: var port }) return await AskAsync(WebWay.ThroughTor.ForUpdates(port));
        if (now.State is not (ConnectionState.Off or ConnectionState.Failed)) return UpdateAnswer.NotNow;
        if (!mayBeSeen) return _settings.Current.Get(SettingsRegistry.UpstreamType) == UpstreamProxyType.None ? UpdateAnswer.WouldBeSeen : UpdateAnswer.ProxyWouldBeSeen;
        try
        {
            return await AskAsync(WebWay.WithoutTor(RequestFrom.ProxyOf(_settings.Current)));
        }
        catch (ReasonException)
        {
            // A proxy is chosen that has no address, and nothing may go past it.
            return UpdateAnswer.None;
        }
    }

    public void Dispose() => _stop?.Cancel();

    private async Task<UpdateAnswer> AskAsync(WebWay way)
    {
        var isAnswered = await _notice.AskAsync(way, Channel, CancellationToken.None);
        Show();
        return !isAnswered ? UpdateAnswer.None : Newest is null ? UpdateAnswer.UpToDate : UpdateAnswer.Newer;
    }

    private void OnSettingsChanged()
    {
        Follow();
        Show();
    }

    /// <summary>Only a certain connection. Without one the question would tell GitHub who asks.</summary>
    private void Follow()
    {
        var now = _source.Current;
        (int, UpdateChannel)? asks = IsWanted && now is { State: ConnectionState.Connected, Ports.Socks: var port } && StateWord.IsCertain(now) ? (port, Channel) : null;
        if (asks == _asks) return;
        _asks = asks;
        _stop?.Cancel();
        _stop = null;
        if (asks is not (var tor, var channel)) return;
        _stop = new CancellationTokenSource();
        _ = _notice.KeepAskingAsync(tor, channel, () => _post(Show), _stop.Token);
    }

    private void Show()
    {
        var tag = IsWanted ? _notice.Known(Channel) : null;
        if (tag == Tag) return;
        Tag = tag;
        Changed?.Invoke();
    }
}
