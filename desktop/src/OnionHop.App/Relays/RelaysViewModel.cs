using System.Collections.Immutable;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OnionHop.App.Controls;
using OnionHop.App.Home;
using OnionHop.App.Look;
using OnionHop.App.Shell;
using OnionHop.Core.Connecting;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;
using OnionHop.Core.Storage;

namespace OnionHop.App.Relays;

/// <summary>
/// The page Relays. A choice is saved at once, and a connection that stands follows the settings. The lists come from
/// <see cref="RelayPicks"/>, the sentences from <see cref="RelayWords"/>.
/// </summary>
internal sealed partial class RelaysViewModel : ObservableObject, IDisposable
{
    private readonly AppLook _look;
    private readonly SystemKind _system;
    private readonly Store<AppSettings> _settings;
    private readonly SnapshotSource _source;
    private readonly RelayWatch _watch;
    private readonly TimeProvider _time;
    private readonly ITimer _moment;
    private RelayPicks _picks;
    private RelayEnd _end;
    private string? _clicked;
    private ReasonCode? _notTaken;
    private bool _isJustRefreshed;

    /// <param name="look">For the words.</param>
    /// <param name="system">Some sentences are not the same on every system.</param>
    /// <param name="settings">What the user has chosen.</param>
    /// <param name="source">The state of the connection.</param>
    /// <param name="watch">Has the list.</param>
    /// <param name="time">For the age of the list.</param>
    /// <param name="post">Runs something on the thread of the window, later.</param>
    public RelaysViewModel(AppLook look, SystemKind system, Store<AppSettings> settings, SnapshotSource source, RelayWatch watch, TimeProvider time, Action<Action> post)
    {
        (_look, _system, _settings, _source, _watch, _time) = (look, system, settings, source, watch, time);
        _moment = time.CreateTimer(_ => post(() => SayRefreshed(false)), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _picks = Compute();
        (Countries, Relays) = (_picks.Countries, _picks.Relays);
        watch.Changed += Refresh;
        settings.Changed += () => post(Refresh);
        source.Changed += _ => Speak();
        look.PropertyChanged += OnLookChanged;
    }

    public ImmutableArray<Choice> Ends => [new(RelayEnd.Exit, _look.Texts["relays.exit"]), new(RelayEnd.First, _look.Texts["route.first"])];

    public object? End
    {
        get => _end;
        set
        {
            if (value is not RelayEnd end || end == _end) return;
            (_end, _clicked) = (end, null);
            OnPropertyChanged();
            Refresh();
        }
    }

    public string Search
    {
        get;
        set
        {
            if (!SetProperty(ref field, value)) return;
            _clicked = null;
            Refresh();
        }
    }

    = "";

    public ImmutableArray<Choice> Countries { get; private set => SetProperty(ref field, value); }

    /// <summary>See <see cref="RelayPicks.Country"/>.</summary>
    public object? Country
    {
        get => _picks.Country;
        set
        {
            // A relay that is no longer in the list has a line of its own, and that one only says what is chosen.
            if (value is string code && code != Chosen.Relay) TakeCountry(code);
        }
    }

    public string? OpenCountry => _picks.Open;

    public ImmutableArray<Choice> Relays { get; private set => SetProperty(ref field, value); }

    public object? Relay
    {
        get => _picks.Relay;
        set
        {
            if (value is not string relay || OpenCountry is not { } country) return;
            if (relay.Length == 0) TakeCountry(country);
            else Save(relay, null);
        }
    }

    /// <summary>Why no relays stand on the right side. Null: they do.</summary>
    public string? WhyNoRelays => RelayWords.WhyNoRelays(Case, _picks, _look.Texts);

    public string Notice => RelayWords.Notice(Case, _look.Texts);

    public string Hint => RelayWords.Hint(Case, _look.Texts);

    public string RefreshText => _look.Texts[_isJustRefreshed ? "relays.upToDate" : "relays.refresh"];

    public bool CanRefresh => _source.Current.State is ConnectionState.Connected && !IsArtiHop && !_watch.IsAsking;

    private AppSettings Settings => _settings.Current;

    private bool IsArtiHop => Settings.Get(SettingsRegistry.Engine) == TorEngineKind.ArtiHop;

    private (Setting<string?> Relay, Setting<string?> Country) Keys => _end == RelayEnd.Exit
        ? (SettingsRegistry.ExitRelay, SettingsRegistry.ExitCountry)
        : (SettingsRegistry.EntryRelay, SettingsRegistry.EntryCountry);

    private (string? Relay, string? Country) Chosen => (Settings.Get(Keys.Relay), Settings.Get(Keys.Country));

    private RelayCase Case => new(new HomeCase(_source.Current, Settings, new HomeFacts { System = _system }), _end, _watch.List, _watch.IsFromNow, _watch.HasFailed, _time.GetUtcNow(), _notTaken);

    /// <summary>The user opens the page. After a first relay that did not work it shows the list that has to be changed.</summary>
    public void Open()
    {
        if (_source.Current.State is ConnectionState.Failed { Report.Main.Code: ReasonCode.PinnedFirstRelayUnavailable }) End = RelayEnd.First;
        Search = "";
        _ = _watch.FreshenAsync();
        Refresh();
    }

    /// <summary>What became of a changed setting while a connection stands. Null: it is taken.</summary>
    public void TellNotTaken(Reason? why)
    {
        _notTaken = why?.Code;
        Speak();
    }

    public void Dispose()
    {
        _moment.Dispose();
        _watch.Dispose();
    }

    /// <summary>The country is already marked while one of its relays is chosen. A click on it then gives up the relay.</summary>
    [RelayCommand]
    private void TakeAgain()
    {
        if (Chosen.Relay is not null && Country is string code && code != Chosen.Relay) TakeCountry(code);
    }

    /// <summary>Enter in the search.</summary>
    [RelayCommand]
    private void TakeFirst()
    {
        if (_picks.IsRelayHit) Relay = Relays.OfType<RelayChoice>().FirstOrDefault()?.Value;
        else if (!Countries.IsEmpty) Country = Countries[0].Value;
    }

    [RelayCommand]
    private async Task RenewAsync()
    {
        await _watch.AskAsync();
        if (_watch is { IsFromNow: true, HasFailed: false }) SayRefreshed(true);
    }

    private void TakeCountry(string code)
    {
        _clicked = code;
        Save(null, code.Length == 0 ? null : code);
    }

    /// <summary>Of the two only one is ever saved. The relay would count more, and Home would show both.</summary>
    private void Save(string? relay, string? country)
    {
        var keys = Keys;
        _settings.Update(now => now.With(keys.Relay, relay).With(keys.Country, country));
        Refresh();
    }

    private RelayPicks Compute() => RelayPicks.Of(new RelayQuery(_watch.List, _end, Chosen.Relay, Chosen.Country, _clicked, Search, IsArtiHop), _look.Texts);

    private void Refresh()
    {
        _picks = Compute();

        // A list that is filled again loses the line that has the focus, so only a changed one is.
        if (!Countries.SequenceEqual(_picks.Countries)) Countries = _picks.Countries;
        if (!Relays.SequenceEqual(_picks.Relays)) Relays = _picks.Relays;
        OnPropertyChanged(nameof(Country));
        OnPropertyChanged(nameof(OpenCountry));
        OnPropertyChanged(nameof(Relay));
        Speak();
    }

    private void Speak()
    {
        OnPropertyChanged(nameof(WhyNoRelays));
        OnPropertyChanged(nameof(Notice));
        OnPropertyChanged(nameof(Hint));
        OnPropertyChanged(nameof(CanRefresh));
    }

    private void SayRefreshed(bool isNew)
    {
        _isJustRefreshed = isNew;
        OnPropertyChanged(nameof(RefreshText));
        if (isNew) _moment.Change(HomeViewModel.Moment, Timeout.InfiniteTimeSpan);
    }

    private void OnLookChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AppLook.Texts)) return;
        OnPropertyChanged(nameof(Ends));
        OnPropertyChanged(nameof(End));
        OnPropertyChanged(nameof(RefreshText));
        Refresh();
    }
}
