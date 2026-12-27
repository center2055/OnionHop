using OnionHop.App.Shell;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;
using OnionHop.Core.Storage;

namespace OnionHop.App.Updates;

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

    /// <summary>For a click, whatever the setting says. False: no answer, or no connection that the question could go through.</summary>
    public async Task<bool> AskNowAsync()
    {
        if (_source.Current is not { State: ConnectionState.Connected, Ports.Socks: var port }) return false;
        var isAnswered = await _notice.AskAsync(port, Channel, CancellationToken.None);
        Show();
        return isAnswered;
    }

    public void Dispose() => _stop?.Cancel();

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
