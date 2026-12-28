using System.Collections.Immutable;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OnionHop.App.Controls;
using OnionHop.App.Look;
using OnionHop.App.Shell;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;
using OnionHop.Tunnel;

namespace OnionHop.App.Settings;

/// <summary>
/// The page Settings. What a row says comes from <see cref="SettingsText"/>; this shows the right ones, writes what is
/// changed, and can take it back.
/// </summary>
internal sealed partial class SettingsViewModel : ObservableObject
{
    private readonly AppLook _look;
    private readonly SettingsParts _parts;
    private SettingsFacts _facts;

    /// <summary>In the order of the page. Empty until somebody opens it, so that the start of the app stays fast.</summary>
    private ImmutableArray<RowModel> _rows = [];

    /// <summary>What was chosen before the last thing that can be undone.</summary>
    private ImmutableArray<(Setting Setting, string Text)> _before = [];
    private string? _done;

    public SettingsViewModel(AppLook look, SnapshotSource source, SettingsParts parts)
    {
        (_look, _parts, _facts) = (look, parts, parts.Facts);
        Files = new SettingsFiles(look, parts, () => _facts, change => ChangeAll(change, "settings.loaded"));
        OnStateChanged(source.Current);
        source.Changed += OnStateChanged;
        look.PropertyChanged += OnLookChanged;
        parts.Data.Settings.Changed += () => parts.Post(Refresh);
        parts.Data.Bridges.Changed += () => parts.Post(Refresh);
    }

    /// <summary>Takes the place of the page while it asks something.</summary>
    public SettingsFiles Files { get; }

    /// <summary>Set by the menu. A page that nobody sees is not kept up to date.</summary>
    public bool IsOpen
    {
        get;
        set
        {
            if (!SetProperty(ref field, value)) return;
            Forget();
            Files.CloseSheet();
            if (!value)
            {
                _facts = _facts with { TorOnlyRefused = null };
                return;
            }

            Refresh();
            LookingAround = LookAroundAsync();
        }
    }

    /// <summary>Ends when the page knows the network adapters.</summary>
    public Task LookingAround { get; private set; } = Task.CompletedTask;

    /// <summary>Ends when Windows has done what the switch for Tor-only mode said, or has refused it.</summary>
    public Task SwitchingTorOnly { get; private set; } = Task.CompletedTask;

    public ImmutableArray<GroupModel> Groups { get; private set => SetProperty(ref field, value); } = [];

    public ImmutableArray<Choice> Tabs { get; private set => SetProperty(ref field, value); } = [];

    public SettingsTab Tab { get; private set; }

    /// <summary>A <see cref="SettingsTab"/>. While a search goes through all of them, none is marked.</summary>
    public object? MarkedTab
    {
        get => IsSearching ? null : Tab;
        set
        {
            if (value is not SettingsTab tab || (tab == Tab && !IsSearching)) return;
            Tab = tab;
            Search = "";
            Forget();
            ShowRows();
        }
    }

    public string Search
    {
        get;
        set
        {
            if (SetProperty(ref field, value ?? "")) ShowRows();
        }
    } = "";

    /// <summary>What the search has found of OnionHop 3 that is not on this page.</summary>
    public ImmutableArray<OtherSetting> Others { get; private set => SetProperty(ref field, value); } = [];

    public bool HasNoHit { get; private set => SetProperty(ref field, value); }

    /// <summary>Otherwise there is nothing whose change could count.</summary>
    public bool HasRows { get; private set => SetProperty(ref field, value); }

    /// <summary>Everything can be set back at the foot of the first part.</summary>
    public bool CanRestore => !IsSearching && Tab == SettingsTab.General;

    /// <summary>What was just done with all settings. Null: nothing that can still be undone.</summary>
    public string? DoneText => _done is null ? null : _look.Texts[_done];

    public string RestoreText => _look.Texts[_done is null ? "settings.restore" : "common.undo"];

    /// <summary>What to know before that.</summary>
    public string RestoreHint { get; private set => SetProperty(ref field, value); } = "";

    /// <summary>The row to which somebody was sent. The view shows it and gives it the keyboard.</summary>
    public RowModel? Wanted { get; private set => SetProperty(ref field, value); }

    private bool IsSearching => Search.Trim().Length > 0;

    /// <summary>Opens the part with this row. The page itself has to be open already.</summary>
    public void GoTo(RowId row)
    {
        MarkedTab = SettingsTable.TabOf(SettingsTable.Rows.First(line => line.Id == row).Group);
        Wanted = null;
        Wanted = _rows.First(line => line.Row.Id == row);
    }

    /// <summary>Some desktops have no setting for a proxy.</summary>
    public void TellSystemProxy(bool isThere)
    {
        _facts = _facts with { HasSystemProxy = isThere };
        Refresh();
    }

    /// <summary>One button for both, as in the rows.</summary>
    [RelayCommand]
    private void RestoreOrUndo()
    {
        if (_done is null) ChangeAll(Restored, "settings.restored");
        else TakeBack();
        Refresh();
    }

    /// <summary>
    /// Rules for apps and websites are no switches. Somebody has written them, as with bridges. And nobody can go on in a
    /// language that they cannot read.
    /// </summary>
    private static AppSettings Restored(AppSettings now) => SettingsTable.Rows.Where(row => row.Kind != RowKind.Link).Select(row => row.Setting).OfType<Setting>()
        .Where(setting => setting != SettingsRegistry.Language).Distinct()
        .Aggregate(now, (settings, setting) => settings.WithDefault(setting));

    private void Write(RowModel row, string typed)
    {
        if (row.Row.Id == RowId.TorOnly)
        {
            if (_facts.TorOnlyAsked is null) SwitchingTorOnly = SwitchTorOnlyAsync(typed == RowValues.On);
            else _parts.Post(() => PutBack(row, typed));
            return;
        }

        var answer = RowValues.Write(row.Row, typed, _parts.Settings);
        if (row is FieldRow field) field.Refused = answer.Problem;
        if (answer.Settings is { } changed && !changed.Equals(_parts.Settings))
        {
            Forget();
            _parts.Data.Settings.Update(now => RowValues.Write(row.Row, typed, now).Settings ?? now);
        }

        Refresh();
    }

    /// <summary>The control has already changed, and it only follows a value that is another one than before.</summary>
    private void PutBack(RowModel row, string typed)
    {
        row.Ui = row.Ui with { Value = typed };
        Refresh();
    }

    /// <summary>Windows asks for the rights first, and that takes as long as the user takes.</summary>
    private async Task SwitchTorOnlyAsync(bool isOn)
    {
        _facts = _facts with { TorOnlyAsked = isOn, TorOnlyRefused = null };
        Refresh();
        var refused = await _parts.SetTorOnly(isOn);
        if (refused is not null) _parts.Log($"Tor-only mode could not be switched {(isOn ? "on" : "off")}: {refused}");

        // The connection tells the new state a moment later. Until then the switch must not jump back.
        var now = refused is null ? isOn ? TorOnlyState.On : TorOnlyState.Off : _facts.Connection.TorOnly;
        _facts = _facts with { TorOnlyAsked = null, TorOnlyRefused = refused?.Code, Connection = _facts.Connection with { TorOnly = now } };
        Refresh();
    }

    private void Reset(RowModel row)
    {
        Forget();
        var setting = row.Row.Setting!;
        _before = [(setting, _parts.Settings.TextOf(setting))];
        _parts.Data.Settings.Update(now => now.WithDefault(setting));
        row.CanUndo = true;
        Refresh();
    }

    private void Undo(RowModel row)
    {
        TakeBack();
        Refresh();
    }

    private void ChangeAll(Func<AppSettings, AppSettings> change, string done)
    {
        Forget();
        foreach (var field in _rows.OfType<FieldRow>()) field.Refused = null;
        var before = _parts.Settings;
        _parts.Data.Settings.Update(change);
        var after = _parts.Settings;
        _before = [.. SettingsRegistry.All.Where(setting => before.TextOf(setting) != after.TextOf(setting)).Select(setting => (setting, before.TextOf(setting)))];
        Say(done);
        Refresh();
    }

    private void TakeBack()
    {
        var before = _before;
        _parts.Data.Settings.Update(now => before.Aggregate(now, (settings, old) => settings.WithText(old.Setting, old.Text) ?? settings));
        Forget();
    }

    /// <summary>After another change nobody knows any more what "Undo" would mean.</summary>
    private void Forget()
    {
        _before = [];
        foreach (var row in _rows) row.CanUndo = false;
        Say(null);
    }

    private void Say(string? done)
    {
        _done = done;
        OnPropertyChanged(nameof(DoneText));
        OnPropertyChanged(nameof(RestoreText));
    }

    /// <summary>The adapters and the file with the password take a moment, so the page is there first.</summary>
    private async Task LookAroundAsync()
    {
        var (cards, lost) = await Task.Run(() => (_parts.Cards().ToImmutableArray(), _parts.Data.LostSecrets()));
        _facts = _facts with { Cards = cards, HasLostLogin = lost.Contains(SettingsRegistry.UpstreamLogin.Key) };
        Refresh();
    }

    private void OnStateChanged(Snapshot now)
    {
        var next = ConnectionFacts.Of(now, _parts.Settings.Get(SettingsRegistry.SocksPort));

        // It is about the port of that try, also after the user has typed another one.
        if (_facts.Connection.TakenPort is { } port && next.TakenPort is not null) next = next with { TakenPort = port };
        if (_facts.Connection == next) return;
        _facts = _facts with { Connection = next };
        Refresh();
    }

    private void OnLookChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AppLook.Texts)) return;
        Files.Speak();
        Say(_done);
        Refresh();
    }

    private void Refresh()
    {
        if (!IsOpen) return;
        _facts = _facts with { OwnBridges = _parts.Data.Bridges.Current.All.Length, Relays = _parts.Data.Relays.Current };
        if (_rows.IsEmpty) Build();

        var (settings, texts) = (_parts.Settings, _look.Texts);
        foreach (var row in _rows)
        {
            var ui = SettingsText.Of(row.Row, settings, _facts, texts);
            if (row is FieldRow { Refused: { } refused } field)
            {
                // Changed somewhere else meanwhile, so the field shows that value and no longer what was typed.
                if (ui.Value != row.Ui.Value) field.Refused = null;
                else ui = ui with { Problem = texts.Say(refused.Key, refused.Values.AsSpan()) };
            }

            row.Ui = ui;
        }

        // A new list would take the keyboard away from the one that has it.
        ImmutableArray<Choice> tabs = [new(SettingsTab.General, texts["settings.general"]), new(SettingsTab.Network, texts["settings.network"]), new(SettingsTab.Advanced, texts["settings.advanced"])];
        if (!Tabs.SequenceEqual(tabs)) Tabs = tabs;
        foreach (var group in Groups) group.Title = texts[SettingsTable.TitleOf(group.Group)];
        RestoreHint = SettingsText.AboutRestoring(settings, Restored(settings), _facts, texts);
        ShowRows();
    }

    private void Build()
    {
        var work = new RowWork(Write, Reset, Undo, Files.OpenAsync, _parts.Copy);
        _rows = [.. SettingsTable.Rows.Select(row => RowModel.Of(row, SettingsText.Of(row, _parts.Settings, _facts, _look.Texts), work))];
        Groups = [.. _rows.GroupBy(row => row.Row.Group).Select(rows => new GroupModel(rows.Key, [.. rows]))];
    }

    private void ShowRows()
    {
        var hits = IsSearching ? SettingsSearch.Find(Search, _rows.ToDictionary(row => row.Row.Id, row => row.Ui), _look.Texts) : null;
        foreach (var row in _rows) row.IsShown = hits?.Rows.Contains(row.Row.Id) ?? (row.Ui.IsThere && SettingsTable.TabOf(row.Row.Group) == Tab);
        foreach (var group in Groups) group.IsShown = group.Rows.Any(row => row.IsShown);
        HasRows = Groups.Any(group => group.IsShown);
        Others = hits?.Others ?? [];
        HasNoHit = hits is { Rows.Count: 0, Others.IsEmpty: true };
        OnPropertyChanged(nameof(MarkedTab));
        OnPropertyChanged(nameof(CanRestore));
    }
}
