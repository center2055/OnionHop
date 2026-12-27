using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OnionHop.App.Look;
using OnionHop.Core.Connecting;

namespace OnionHop.App.Shell;

/// <summary>The menu, the page that is open, and the state that stands below the menu.</summary>
internal sealed partial class ShellViewModel : ObservableObject
{
    private readonly AppLook _look;
    private readonly StartStop _startStop;
    private Snapshot _now;

    public ShellViewModel(AppLook look, SnapshotSource source, StartStop startStop)
    {
        (_look, _startStop, _now) = (look, startStop, source.Current);
        look.PropertyChanged += OnLookChanged;
        source.Changed += now =>
        {
            _now = now;
            OnStateChanged();
        };
    }

    public IReadOnlyList<PageChoice> Pages => [.. Enum.GetValues<PageKind>().Select(ChoiceOf)];

    public PageKind Page
    {
        get;
        set
        {
            if (!SetProperty(ref field, value)) return;
            OnPropertyChanged(nameof(PageTitle));
            OnPropertyChanged(nameof(IsHome));
        }
    }

    public string PageTitle => _look.Texts[NameKey(Page)];

    public bool IsHome => Page == PageKind.Home;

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

    public StartView Start => StartView.Of(_now);

    public string StartText => _look.Texts[Start.Key];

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

    /// <summary>Can be pressed again while it still disconnects, so that this never locks the button of the next connection.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task PressAsync() => _startStop.PressAsync(Start.Connects);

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
        OnStateChanged();
    }

    private void OnStateChanged()
    {
        OnPropertyChanged(nameof(Tone));
        OnPropertyChanged(nameof(StateText));
        OnPropertyChanged(nameof(Start));
        OnPropertyChanged(nameof(StartText));
    }
}
