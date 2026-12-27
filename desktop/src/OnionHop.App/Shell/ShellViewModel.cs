using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OnionHop.App.About;
using OnionHop.App.Bridges;
using OnionHop.App.Home;
using OnionHop.App.Logs;
using OnionHop.App.Look;
using OnionHop.App.Relays;
using OnionHop.App.Settings;
using OnionHop.App.Updates;
using OnionHop.Core;
using OnionHop.Core.Connecting;

namespace OnionHop.App.Shell;

/// <summary>The menu, the page that is open, and the state that stands below the menu.</summary>
internal sealed partial class ShellViewModel : ObservableObject
{
    private readonly AppLook _look;
    private readonly UpdateWatch _updates;
    private readonly Action<Uri> _openWebsite;
    private Snapshot _now;

    /// <param name="look">For the words and the signs.</param>
    /// <param name="source">The state of the connection.</param>
    /// <param name="home">The first page.</param>
    /// <param name="updates">Knows of newer versions.</param>
    /// <param name="openWebsite">In the browser of the user.</param>
    public ShellViewModel(AppLook look, SnapshotSource source, HomeViewModel home, UpdateWatch updates, Action<Uri> openWebsite)
    {
        (_look, _updates, _openWebsite, _now, Home) = (look, updates, openWebsite, source.Current, home);
        updates.Changed += OnUpdateChanged;
        look.PropertyChanged += OnLookChanged;
        source.Changed += now =>
        {
            _now = now;
            OnStateChanged();
        };
    }

    public HomeViewModel Home { get; }

    public required BridgesViewModel Bridges { get; init; }

    public required RelaysViewModel Relays { get; init; }

    public required SettingsViewModel Settings { get; init; }

    public required LogsViewModel Logs { get; init; }

    public required AboutViewModel About { get; init; }

    public IReadOnlyList<PageChoice> Pages => [.. Enum.GetValues<PageKind>().Select(ChoiceOf)];

    public PageKind Page
    {
        get;
        set
        {
            if (!SetProperty(ref field, value)) return;
            OnPropertyChanged(nameof(PageTitle));
            OnPropertyChanged(nameof(IsHome));
            OnPropertyChanged(nameof(IsLater));
            Settings.IsOpen = value == PageKind.Settings;
            if (value == PageKind.Relays) Relays.Open();
            if (value == PageKind.Logs) Logs.Open();
            if (value == PageKind.About) About.Open();
        }
    }

    public string PageTitle => _look.Texts[NameKey(Page)];

    public bool IsHome => Page == PageKind.Home;

    /// <summary>The page is not built yet.</summary>
    public bool IsLater => Page == PageKind.Apps;

    /// <summary>Set by the window. In a narrow one the menu is always folded, and opened it lies over the page.</summary>
    public bool IsNarrow
    {
        get;
        set
        {
            if (!SetProperty(ref field, value)) return;
            IsMenuOver = false;
            OnPropertyChanged(nameof(IsMenuFolded));
        }
    }

    public bool IsMenuOver { get; private set => SetProperty(ref field, value); }

    /// <summary>What the user has chosen with the button above the menu. A narrow window changes nothing about it.</summary>
    public bool WantsMenuFolded
    {
        get;
        set
        {
            if (SetProperty(ref field, value)) OnPropertyChanged(nameof(IsMenuFolded));
        }
    }

    /// <summary>The page has the room beside a menu of signs only.</summary>
    public bool IsMenuFolded => IsNarrow || WantsMenuFolded;

    public StateTone Tone => StateWord.Of(_now).Tone;

    public string StateText => _look.Texts[StateWord.Of(_now).Key];

    /// <summary>Null: this is the newest version, as far as anybody knows.</summary>
    public string? UpdateText => _updates.Tag is { } tag ? _look.Texts.Say("update.out", tag[Contracts.Releases.TagPrefix.Length..]) : null;

    [RelayCommand]
    private void Fold()
    {
        if (IsNarrow) IsMenuOver = !IsMenuOver;
        else WantsMenuFolded = !WantsMenuFolded;
    }

    /// <summary>Also after the page that was already open has been chosen again.</summary>
    [RelayCommand]
    private void CloseMenu() => IsMenuOver = false;

    [RelayCommand]
    private void Open(PageKind page)
    {
        CloseMenu();
        Page = page;
    }

    /// <summary>OnionHop downloads nothing by itself. The page says what is new and has the files.</summary>
    [RelayCommand]
    private void OpenUpdate()
    {
        if (_updates.Tag is { } tag) _openWebsite(ReleaseList.PageOf(tag));
    }

    private static string NameKey(PageKind page) => page switch
    {
        PageKind.Home => "nav.home",
        PageKind.Settings => "nav.settings",
        PageKind.Relays => "nav.relays",
        PageKind.Bridges => "nav.bridges",
        PageKind.Apps => "nav.apps",
        PageKind.Logs => "nav.logs",
        _ => "nav.about",
    };

    private PageChoice ChoiceOf(PageKind page)
    {
        var name = _look.Texts[NameKey(page)];
        return new PageChoice(page, name, _look.Sign($"{page}Sign"), page == PageKind.Bridges ? _look.Texts["nav.bridgesTip"] : name);
    }

    private void OnLookChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AppLook.Texts)) return;
        OnPropertyChanged(nameof(Pages));
        OnPropertyChanged(nameof(PageTitle));
        OnUpdateChanged();
        OnStateChanged();
    }

    private void OnUpdateChanged() => OnPropertyChanged(nameof(UpdateText));

    private void OnStateChanged()
    {
        OnPropertyChanged(nameof(Tone));
        OnPropertyChanged(nameof(StateText));
    }
}
