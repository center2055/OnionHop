using System.Collections.Immutable;
using System.ComponentModel;
using Avalonia.Collections;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OnionHop.App.Controls;
using OnionHop.App.Home;
using OnionHop.App.Languages;
using OnionHop.App.Look;
using OnionHop.App.Settings;
using OnionHop.App.Shell;
using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;
using OnionHop.Tunnel;

namespace OnionHop.App.Apps;

/// <summary>The page Apps: which programs and websites go through Tor, past it, or nowhere. What it says comes from <see cref="AppsText"/>.</summary>
internal sealed partial class AppsViewModel : ObservableObject, IDisposable
{
    private readonly AppLook _look;
    private readonly AppsParts _parts;
    private readonly CancellationTokenSource _end = new();
    private Snapshot _now;

    /// <summary>The programs of this computer, as far as they are known.</summary>
    private ImmutableArray<AppEntry> _seen = [];

    /// <summary>What has a rule and is not on this computer now.</summary>
    private ImmutableHashSet<AppMatcher> _missing = [];

    private bool _hasSystemProxy = true;
    private bool _isChanging;
    private ReasonCode? _notTaken;

    /// <summary>What has just happened, so that it can be said again in another language.</summary>
    private Func<Texts, string>? _news;

    /// <summary>The rules as they were before one was removed, and as they are since then.</summary>
    private (ImmutableArray<AppRule> Before, ImmutableArray<AppRule> After)? _undo;

    public AppsViewModel(AppLook look, SnapshotSource source, AppsParts parts)
    {
        (_look, _parts, _now) = (look, parts, source.Current);
        Choices = new HomeChoices(parts.Settings, look);
        Ui = AppsText.From(Case, look.Texts);
        ShowRows();
        source.Changed += now =>
        {
            var before = _now.ListsLeftOut;
            _now = now;

            // A new route ends with its tunnel, and nobody needs to hear of it any longer.
            if (_undo is null && now.Tunnel != TunnelCarrying.Yes) _news = null;
            if (Sheet is SitesBox sites && !before.SequenceEqual(now.ListsLeftOut)) sites.Refresh();
            Refresh();
        };
        look.PropertyChanged += OnLookChanged;
        parts.Settings.Changed += () => parts.Post(OnSettingsChanged);
        parts.Lists.Changed += () => parts.Post(OnListsChanged);
    }

    public AppsUi Ui { get; private set => SetProperty(ref field, value); }

    /// <summary>The same choice as on Home.</summary>
    public HomeChoices Choices { get; }

    public AvaloniaList<AppRow> Rows { get; } = [];

    public AppRow? Chosen
    {
        get;
        set
        {
            if (!SetProperty(ref field, value)) return;
            if (value is not null) (_news, _undo) = (null, null);
            Refresh();
        }
    }

    public bool IsMyCountryDirect
    {
        get => Settings.Get(SettingsRegistry.MyCountryDirect);
        set => _parts.Settings.Update(now => now.With(SettingsRegistry.MyCountryDirect, value));
    }

    public ImmutableArray<Choice> Countries => [.. RowChoices.AllCountries(_look.Texts)];

    public object? Country
    {
        get => Settings.Get(SettingsRegistry.BridgeCountry);
        set
        {
            if (value is string country) _parts.Settings.Update(now => now.With(SettingsRegistry.BridgeCountry, country));
        }
    }

    /// <summary>An <see cref="AddBox"/> or a <see cref="SitesBox"/>. Null: the page is there.</summary>
    public object? Sheet
    {
        get;
        private set
        {
            if (SetProperty(ref field, value)) OnPropertyChanged(nameof(IsUsual));
        }
    }

    public bool IsUsual => Sheet is null;

    private AppSettings Settings => _parts.Settings.Current;

    private ImmutableArray<AppRule> Rules => Settings.Get(SettingsRegistry.Apps);

    private AppsCase Case => new(
        new HomeCase(_now, Settings, new HomeFacts { System = _parts.System, HasSystemProxy = _hasSystemProxy, NotTaken = _notTaken }),
        _seen,
        _isChanging,
        Rules.FirstOrDefault(rule => Chosen is { } row && RuleLists.IsSame(rule.App, row.App)),
        _news?.Invoke(_look.Texts),
        _undo is not null,
        _parts.Lists.StateOf);

    /// <summary>The page was opened. What runs meanwhile can have changed.</summary>
    public void Open() => _ = LookForAppsAsync();

    public void TellSystemProxy(bool isThere)
    {
        _hasSystemProxy = isThere;
        Refresh();
    }

    /// <summary>The connection will hear of new rules in a moment, or is taking them over.</summary>
    public void TellChanging()
    {
        _isChanging = true;
        Refresh();
    }

    /// <summary>What became of a changed setting while a connection stands. Null: it is taken.</summary>
    public void TellNotTaken(Reason? why)
    {
        (_isChanging, _notTaken) = (false, why?.Code);
        Refresh();
    }

    [RelayCommand]
    public void OpenSites() => Sheet = new SitesBox(_look, _parts.Settings, _parts.Lists, () => _now.ListsLeftOut);

    public void Dispose() => _end.Cancel();

    [RelayCommand]
    private void CloseSheet() => Sheet = null;

    [RelayCommand]
    private void LetGo() => Chosen = null;

    [RelayCommand]
    private void RemoveChosen()
    {
        if (Chosen is not { } row) return;
        var (before, name) = (Rules, row.Ui.Name);
        _parts.Settings.Update(now => now.WithoutRule(row.App));
        ShowRows();
        Chosen = null;
        (_undo, _news) = ((before, Rules), texts => texts.Say("apps.removed", name));
        Refresh();
    }

    /// <summary>The buttons below the list and beside the notices.</summary>
    [RelayCommand]
    private Task DoAsync(AppsButton button)
    {
        switch (button.Action)
        {
            case AppsAction.Add: OpenAdd(); break;
            case AppsAction.NewRoute: return TakeNewRouteAsync();
            case AppsAction.Remove: RemoveChosen(); break;
            case AppsAction.UseItsPlace when Case is { Chosen: { } rule } page && page.OnlyOneFor(rule.App) is { } seen:
                _parts.Settings.Update(now => now.WithRuleFor(rule.App, seen.Matcher));
                ShowRows();
                Choose(seen.Matcher);
                break;
            case AppsAction.Undo when _undo is { } undo: _parts.Settings.Update(now => now.With(SettingsRegistry.Apps, undo.Before)); break;
            case AppsAction.SetRule when button.Rule is { } rule: _parts.Settings.Update(now => now.WithRule(rule)); break;
        }

        return Task.CompletedTask;
    }

    private void OpenAdd()
    {
        var box = new AddBox(_look, _parts, Add);
        Sheet = box;
        if (!_seen.IsEmpty) box.Show(WithoutRule());
        Open();
    }

    /// <summary>One that has a rule keeps it. Its line is only chosen.</summary>
    private void Add(AppEntry app)
    {
        CloseSheet();
        if (Case.OwnRuleOf(app) is { } known)
        {
            Choose(known.App);
            return;
        }

        _parts.Settings.Update(now => now.WithRule(new AppRule(app.Matcher, app.HasOwnTor ? TrafficPath.Direct : TrafficPath.Tor)));
        ShowRows();
        Choose(app.Matcher);
    }

    private void Choose(AppMatcher app) => Chosen = Rows.FirstOrDefault(row => RuleLists.IsSame(row.App, app));

    private ImmutableArray<AppEntry> WithoutRule() => Case is var page ? [.. _seen.Where(entry => page.OwnRuleOf(entry) is null)] : [];

    private async Task TakeNewRouteAsync()
    {
        if (Chosen is not { } row || Case.Chosen is not { } rule) return;
        var news = await _parts.Connection.TakeNewRouteAsync(rule.App);
        if (Chosen != row) return;
        var name = row.Ui.Name;
        _news = news == RouteNews.Taken ? texts => texts.Say("apps.routeTaken", name) : texts => texts["home.oldRoute"];
        Refresh();
    }

    private async Task LookForAppsAsync()
    {
        try
        {
            _seen = await _parts.Computer.ListAsync(_end.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (Sheet is AddBox box) box.Show(WithoutRule());
        ShowRows();
        Refresh();

        // Only now, because a drive that does not answer takes its time.
        _missing = await _parts.Computer.FindMissingAsync([.. Rules.Select(rule => rule.App)]);
        ShowRows();
    }

    private void ShowRows() => RuleRows.Show(Rows, Rules, (row, rule) => RuleLists.IsSame(row.App, rule.App), RowOf, rule => RuleNames.Of(rule, Rules, _seen, _missing, _look.Texts));

    private AppRow RowOf(AppRule rule, RuleUi ui) => new(rule.App, ui, way => _parts.Settings.Update(now => now.WithRule(rule with { Path = way })));

    private void OnSettingsChanged()
    {
        if (_undo is { } undo && !undo.After.SequenceEqual(Rules)) (_undo, _news) = (null, null);
        Choices.Refresh();
        ShowRows();
        OnPropertyChanged(nameof(IsMyCountryDirect));
        OnPropertyChanged(nameof(Country));
        if (Sheet is SitesBox sites) sites.Refresh();
        Refresh();
    }

    private void OnListsChanged()
    {
        if (Sheet is SitesBox sites) sites.Refresh();
        Refresh();
    }

    private void OnLookChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AppLook.Texts)) return;
        OnPropertyChanged(nameof(Countries));
        if (Sheet is AddBox box) box.Speak();
        OnSettingsChanged();
    }

    /// <summary>What has not changed stays the same, so that the keyboard does not lose the button that it is on.</summary>
    private void Refresh()
    {
        var (last, next) = (Ui, AppsText.From(Case, _look.Texts));
        Ui = next with
        {
            Notices = last.Notices.SequenceEqual(next.Notices) ? last.Notices : next.Notices,
            Others = last.Others.SequenceEqual(next.Others) ? last.Others : next.Others,
            Foot = last.Foot.Buttons.SequenceEqual(next.Foot.Buttons) ? next.Foot with { Buttons = last.Foot.Buttons } : next.Foot,
        };
    }
}
