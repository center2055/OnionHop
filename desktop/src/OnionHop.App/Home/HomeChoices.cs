using System.Collections.Immutable;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OnionHop.App.Controls;
using OnionHop.App.Look;
using OnionHop.App.Relays;
using OnionHop.Core.Relays;
using OnionHop.Core.Settings;
using OnionHop.Core.Storage;

namespace OnionHop.App.Home;

/// <summary>Which of the three lists is open.</summary>
internal enum HomeList
{
    None,
    Mode,
    Exit,
    Way,
}

/// <summary>What the three fields of Home open. A choice is saved at once, and a connection that stands follows the settings.</summary>
/// <param name="settings">What the user has chosen.</param>
/// <param name="look">For the words.</param>
internal sealed partial class HomeChoices(Store<AppSettings> settings, AppLook look) : ObservableObject
{
    /// <summary>What the line "Only one kind" stands for as long as no kind was chosen.</summary>
    private BridgeUse _kind = settings.Current.Get(SettingsRegistry.Bridges) is var use && BridgeKinds.KindOf(use) is null ? BridgeUse.Obfs4 : use;

    /// <summary>The user has said what should use Tor, maybe with the line that was marked all the time.</summary>
    public event Action? ModeTaken;

    public HomeList Open
    {
        get;
        set
        {
            if (!SetProperty(ref field, value)) return;
            if (value == HomeList.Exit)
            {
                Search = "";
                OnPropertyChanged(nameof(Exits));
            }

            OnPropertyChanged(nameof(IsModeOpen));
            OnPropertyChanged(nameof(IsExitOpen));
            OnPropertyChanged(nameof(IsWayOpen));
        }
    }

    public bool IsModeOpen
    {
        get => Open == HomeList.Mode;
        set => Set(HomeList.Mode, value);
    }

    public bool IsExitOpen
    {
        get => Open == HomeList.Exit;
        set => Set(HomeList.Exit, value);
    }

    public bool IsWayOpen
    {
        get => Open == HomeList.Way;
        set => Set(HomeList.Way, value);
    }

    /// <summary>Another way to Tor needs a new start of Tor, and whoever changes it should know that before.</summary>
    public bool IsWayUsed { get; set => SetProperty(ref field, value); }

    public ImmutableArray<Choice> Modes => HomePicks.Modes(look.Texts);

    public object? Mode
    {
        get => Settings.Get(SettingsRegistry.Coverage);
        set
        {
            if (value is CoverageMode mode) Save(now => now.With(SettingsRegistry.Coverage, mode));
        }
    }

    public ImmutableArray<Choice> Ways => HomePicks.Ways(Use, _kind, look.Texts);

    public object? Way
    {
        get => Use;
        set
        {
            if (value is BridgeUse use) Save(now => now.With(SettingsRegistry.Bridges, use));
        }
    }

    public bool HasKinds => BridgeKinds.KindOf(Use) is not null;

    public ImmutableArray<Choice> Kinds => HomePicks.Kinds(look.Texts);

    public string Search
    {
        get;
        set
        {
            if (!SetProperty(ref field, value)) return;
            OnPropertyChanged(nameof(Exits));
            OnPropertyChanged(nameof(HasNoHit));
        }
    }

    = "";

    /// <summary>What the network has. The page Bridges does not show it.</summary>
    public Func<RelayList> Relays { private get; init; } = () => RelayList.None;

    public ImmutableArray<Choice> Exits => HomePicks.Exits(RelayPicks.CountsOf(Relays(), RelayEnd.Exit), Search, look.Texts);

    public bool HasNoHit => Exits.IsEmpty;

    /// <summary>Nothing: the user has chosen one relay, on the page Relays.</summary>
    public object? Exit
    {
        get => Settings.Get(SettingsRegistry.ExitRelay) is null ? Settings.Get(SettingsRegistry.ExitCountry) ?? "" : null;
        set
        {
            if (value is string country) Save(now => now.With(SettingsRegistry.ExitCountry, country.Length == 0 ? null : country).With(SettingsRegistry.ExitRelay, null));
        }
    }

    private AppSettings Settings => settings.Current;

    private BridgeUse Use => Settings.Get(SettingsRegistry.Bridges);

    /// <summary>After another setting or another language.</summary>
    public void Refresh()
    {
        if (HasKinds) _kind = Use;
        OnPropertyChanged(string.Empty);
    }

    /// <summary>A line was taken. The kinds of bridges only appear when their line is chosen, so there the list stays.</summary>
    [RelayCommand]
    private void Close()
    {
        if (Open != HomeList.Way || !HasKinds) Open = HomeList.None;
    }

    [RelayCommand]
    private void TakeMode()
    {
        Close();
        ModeTaken?.Invoke();
    }

    [RelayCommand]
    private void TakeFirst()
    {
        if (Exits.IsEmpty) return;
        Exit = Exits[0].Value;
        Open = HomeList.None;
    }

    /// <summary>A list that closes must not close the one that opens in the same moment.</summary>
    private void Set(HomeList list, bool isOpen)
    {
        if (isOpen) Open = list;
        else if (Open == list) Open = HomeList.None;
    }

    /// <summary>The page hears of it from the settings, as of every other change.</summary>
    private void Save(Func<AppSettings, AppSettings> change) => settings.Update(change);
}
