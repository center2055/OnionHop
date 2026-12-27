using System.Collections.Immutable;
using System.ComponentModel;
using Avalonia.Collections;
using Avalonia.Controls.Selection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OnionHop.App.Controls;
using OnionHop.App.Home;
using OnionHop.App.Languages;
using OnionHop.App.Look;
using OnionHop.App.Shell;
using OnionHop.Core.Bridges;
using OnionHop.Core.Bridges.Supply;
using OnionHop.Core.Bridges.Testing;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;
using OnionHop.Platform;

namespace OnionHop.App.Bridges;

/// <summary>
/// The page Bridges: the list of the user, and in the same place the public bridges while somebody searches among them.
/// What it says comes from <see cref="BridgesText"/>.
/// </summary>
internal sealed partial class BridgesViewModel : ObservableObject, IDisposable
{
    /// <summary>How long the page says that something has been copied.</summary>
    public static readonly TimeSpan Moment = TimeSpan.FromSeconds(3);

    /// <summary>Stands for all kinds in the field above the list.</summary>
    private const string AllTypes = "";

    private readonly AppLook _look;
    private readonly BridgesParts _parts;
    private readonly BridgeWish _wish;
    private readonly BridgeScanner _scanner;
    private readonly BridgeRows _rows;
    private readonly ITimer _moment;
    private Snapshot _now;

    /// <summary>Only in memory. Nothing of it is saved without a click.</summary>
    private OwnBridges _public = OwnBridges.Empty;

    /// <summary>What has just happened to the list, so that it can be said again in another language.</summary>
    private Func<Texts, Foot>? _news;

    private Undo? _undo;

    /// <summary>How the sheet is made, so that it can be made again in another language.</summary>
    private Func<Texts, TorSheet>? _sheetOf;

    private ImmutableArray<OwnBridge> _fromTor = [];

    /// <summary>The identity of the line that was just copied, or that of the first one of several.</summary>
    private string? _copied;

    private bool _isPublic;
    private bool _isOrderDue;
    private bool _isFilling;

    public BridgesViewModel(AppLook look, SnapshotSource source, BridgesParts parts)
    {
        (_look, _parts, _now) = (look, parts, source.Current);
        _wish = new BridgeWish(parts.Connection, parts.Settings, Tell);
        _scanner = new BridgeScanner(parts.Connection, parts.Settings, parts.Time, parts.Post, OnTested);
        _rows = new BridgeRows(LookOf);
        _moment = parts.Time.CreateTimer(_ => parts.Post(() => SetCopied(null)), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        Choices = new HomeChoices(parts.Settings, look);
        Ui = Compute();
        ShowRows(mayMove: true);
        Chosen.SelectionChanged += (_, _) => OnReaderMoved();
        source.Changed += OnStateChanged;
        look.PropertyChanged += OnLookChanged;
        parts.Settings.Changed += () => parts.Post(OnSettingsChanged);
        parts.Own.Changed += () => parts.Post(() => ShowRows());
    }

    public BridgesUi Ui { get; private set => SetProperty(ref field, value); }

    /// <summary>The same choice as on Home.</summary>
    public HomeChoices Choices { get; }

    public AvaloniaList<BridgeRow> Rows => _rows.Shown;

    public SelectionModel<BridgeRow> Chosen => _rows.Chosen;

    public ImmutableArray<Choice> Types =>
        [new Choice(AllTypes, _look.Texts["bridge.allTypes"]), .. BridgeKinds.Uses.Select(use => BridgeKinds.KindOf(use)!.Value).Select(kind => new Choice(kind, BridgeKinds.NameOf(kind, _look.Texts)))];

    public object? Type
    {
        get;
        set
        {
            if (value is not null && SetProperty(ref field, value)) ShowRows(mayMove: true);
        }
    }

    = AllTypes;

    /// <summary>Set by the view: the list does not stand at its beginning.</summary>
    public bool IsScrolled
    {
        get;
        set
        {
            if (SetProperty(ref field, value)) OnReaderMoved();
        }
    }

    /// <summary>A <see cref="PasteBox"/>, a <see cref="ChangeBox"/> or a <see cref="TorSheet"/>. Null: the page is there.</summary>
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

    private OwnBridges List => _isPublic ? _public : _parts.Own.Current;

    private BridgesCase Case => new(_now, Settings, _parts.Own.Current, _isPublic, List.All.Length, _scanner.State, _news?.Invoke(_look.Texts), [.. _rows.ChosenBridges], _copied is not null);

    private string? Country => _parts.Connection.CountryOf(Settings.Get(SettingsRegistry.BridgeCountry));

    public void Dispose() => _moment.Dispose();

    /// <summary>Tests what the list shows. Without any bridge there it looks for public ones that work here.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task ScanAsync()
    {
        if (_scanner.IsRunning)
        {
            _scanner.Stop();
            return Task.CompletedTask;
        }

        if (!_isPublic && Testable(_rows.Shown).IsEmpty) EnterPublic();
        return TestAsync(Testable(_rows.Shown), _isPublic ? TestLimits.Search : TestLimits.EveryOne);
    }

    [RelayCommand]
    private Task AskAsync() => _now.State is ConnectionState.Off or ConnectionState.Failed ? ShowBefore(BridgesAction.AskTor) : _wish.AskTorAsync();

    [RelayCommand]
    private Task LoadAsync() => _now.State is ConnectionState.Off or ConnectionState.Failed ? ShowBefore(BridgesAction.LoadLists) : _wish.LoadListsAsync();

    [RelayCommand]
    private void Add() => Sheet = NewPasteBox();

    /// <summary>The good lines at once. The box opens only if something is left to mend.</summary>
    [RelayCommand]
    private async Task ImportAsync()
    {
        string? text;
        try
        {
            text = await _parts.Files().ReadAsync(".txt");
        }
        catch (IOException error)
        {
            // Not the message, because it has the name of the file.
            _parts.Log($"A file with bridges could not be read: {error.GetType().Name}");
            Say(texts => new Foot(texts["bridge.fileProblem"], []));
            return;
        }

        if (text is null) return;
        var box = NewPasteBox();
        box.Text = text;
        if (!box.HasGood)
        {
            Say(texts => new Foot(texts["bridge.emptyFile"], []));
            return;
        }

        Sheet = box;
        box.AddCommand.Execute(null);
    }

    /// <summary>What the list shows. After a search among public bridges only those that answer.</summary>
    [RelayCommand]
    private async Task ExportAsync()
    {
        var shown = _rows.Shown.Select(row => row.Bridge).ToList();
        if (_isPublic && shown.Any(HasAnswered)) shown.RemoveAll(bridge => !HasAnswered(bridge));
        try
        {
            await _parts.Files().WriteAsync("onionhop-bridges.txt", string.Concat(shown.Select(bridge => $"{(bridge.IsOn ? "" : "# ")}{bridge.Text}\n")));
        }
        catch (IOException error)
        {
            _parts.Log($"The bridges could not be written into a file: {error.GetType().Name}");
            Say(texts => new Foot(texts["bridge.saveProblem"], []));
        }
    }

    [RelayCommand]
    private void ShowOwn() => Enter(isPublic: false);

    [RelayCommand]
    private void OpenFronts() => _parts.Open(PageKind.Settings);

    [RelayCommand]
    private void CloseSheet()
    {
        _wish.Stop();
        _sheetOf = null;
        Sheet = null;
    }

    /// <summary>The button in each line (#56).</summary>
    [RelayCommand]
    private Task CopyRowAsync(BridgeRow row) => CopyAsync([row.Bridge]);

    [RelayCommand]
    private Task CopyChosenAsync() => CopyAsync([.. _rows.ChosenBridges]);

    [RelayCommand]
    private void DeleteChosen()
    {
        var chosen = _rows.ChosenBridges.Identities();
        if (_isPublic || chosen.Count == 0) return;
        Change(own => own.Without(chosen), texts => chosen.Count == 1 ? texts["bridge.gone"] : texts.Count("bridge.allGone", chosen.Count));
    }

    [RelayCommand]
    private void LetGo() => Chosen.Clear();

    /// <summary>The buttons below the list, and those of a sheet.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task DoAsync(BridgesButton button)
    {
        ImmutableArray<OwnBridge> chosen = [.. _rows.ChosenBridges];
        switch (button.Action)
        {
            case BridgesAction.Test: return TestAsync(Testable(Chosen.SelectedItems.OfType<BridgeRow>()), TestLimits.EveryOne);
            case BridgesAction.Copy: return CopyAsync(chosen);
            case BridgesAction.AskTor: return _wish.AskTorAsync();
            case BridgesAction.LoadLists: return _wish.LoadListsAsync();
            case BridgesAction.UseOnlyChosen: UseOnly(chosen); break;
            case BridgesAction.UseOnlyAnswering: UseOnly(Answering()); break;
            case BridgesAction.UseAll: Change(own => own.Switched(own.All.Identities(), isOn: true), texts => texts["bridge.allUsed"]); break;
            case BridgesAction.SwitchOn: _parts.Own.Update(own => own.Switched(chosen.Identities(), isOn: true)); break;
            case BridgesAction.SwitchOff: _parts.Own.Update(own => own.Switched(chosen.Identities(), isOn: false)); break;
            case BridgesAction.Change: Sheet = new ChangeBox(_look, chosen[0], () => _parts.Own.Current, next => Replace(chosen[0], next)); break;
            case BridgesAction.Delete: DeleteChosen(); break;
            case BridgesAction.AddChosen: AddToOwn(chosen); break;
            case BridgesAction.AddAnswering: AddToOwn(Answering()); break;
            case BridgesAction.Undo: TakeBack(); break;
            case BridgesAction.AddFromTor:
                CloseSheet();
                AddToOwn(_fromTor);
                break;
            case BridgesAction.SetClock: _parts.OpenSystemPage(SystemPage.Clock); break;
            default: CloseSheet(); break;
        }

        return Task.CompletedTask;
    }

    private static bool HasAnswered(OwnBridge bridge) => bridge.Test is { Worked: true };

    /// <summary>Those that were never tested first, then the oldest results, so that a second scan goes on where the first one has ended.</summary>
    private static ImmutableArray<OwnBridge> Testable(IEnumerable<BridgeRow> rows) =>
        [.. rows.Select(row => row.Bridge).Where(bridge => RowText.UsableLine(bridge) is not null).OrderBy(bridge => bridge.Test?.At ?? DateTimeOffset.MinValue)];

    private async Task TestAsync(ImmutableArray<OwnBridge> bridges, TestLimits limits)
    {
        if (bridges.IsEmpty || _scanner.IsRunning) return;
        if (_now is { Coverage: Coverage.WholeComputer, Tunnel: not TunnelCarrying.NotApplicable })
        {
            // Everything but obfs4 is asked by OnionHop itself, which the tunnel sends through Tor. There every bridge answers.
            Say(texts => new Foot(texts["bridge.scanInTunnel"], []));
            return;
        }

        var isPublic = _isPublic;
        _news = null;
        var scan = _scanner.RunAsync([.. bridges.Select(bridge => bridge.Line!)], limits, isPublic);
        _rows.Refresh();
        Refresh();
        var tests = await scan;
        if (isPublic) _public = _public.WithTests(tests);
        else if (tests.Count > 0) _parts.Own.Update(own => own.WithTests(tests));
        _isOrderDue = true;
        _rows.Refresh();
        ShowRows();
    }

    private ImmutableArray<OwnBridge> Answering() => [.. List.All.Where(bridge => _scanner.HasAnswered(bridge) && HasAnswered(bridge))];

    /// <summary>Own ones are only ever added to and never replaced (#70).</summary>
    private void AddToOwn(ImmutableArray<OwnBridge> bridges)
    {
        Type = AllTypes;
        Enter(isPublic: false);
        _parts.Own.Update(own => own.Add(bridges).WithTests(TestsOf(bridges)));
        ShowRows();
        _rows.Choose(bridges.Identities());
    }

    private void UseOnly(ImmutableArray<OwnBridge> bridges)
    {
        var which = bridges.Identities();
        if (_isPublic) Enter(isPublic: false);
        Change(own => own.Add(bridges).WithTests(TestsOf(bridges)).Only(which), texts => texts.Count("bridge.used", which.Count), isUsed: true);
    }

    private void Replace(OwnBridge bridge, OwnBridge next)
    {
        CloseSheet();
        if (next.Text == bridge.Text && next.Name == bridge.Name) return;
        Change(own => own.Replaced(bridge.Identity, next), texts => texts["bridge.changed"]);
    }

    private static Dictionary<string, LastTest> TestsOf(ImmutableArray<OwnBridge> bridges) =>
        bridges.Where(bridge => bridge.Test is not null).DistinctBy(bridge => bridge.Identity).ToDictionary(bridge => bridge.Identity, bridge => bridge.Test!);

    /// <summary>Everything that takes something away can be taken back.</summary>
    /// <param name="change">Of the list.</param>
    /// <param name="words">What was done.</param>
    /// <param name="isUsed">Home uses the list from now on.</param>
    private void Change(Func<OwnBridges, OwnBridges> change, Func<Texts, string> words, bool isUsed = false)
    {
        var (before, way) = (_parts.Own.Current, Settings.Get(SettingsRegistry.Bridges));
        _parts.Own.Update(change);
        if (isUsed) _parts.Settings.Update(now => now.With(SettingsRegistry.Bridges, BridgeUse.Own));
        _undo = new Undo(before, _parts.Own.Current, isUsed ? way : null);
        Say(texts => new Foot(words(texts), [new BridgesButton(BridgesAction.Undo, texts["bridge.undo"])]));
        ShowRows();
    }

    private void TakeBack()
    {
        if (_undo is not { } undo) return;
        (_undo, _news) = (null, null);
        _parts.Own.Update(undo.In);
        if (undo.Way is { } way) _parts.Settings.Update(now => now.Get(SettingsRegistry.Bridges) == BridgeUse.Own ? now.With(SettingsRegistry.Bridges, way) : now);
        ShowRows(mayMove: true);
    }

    private PasteBox NewPasteBox() => new(_look, () => _parts.Own.Current, AddToOwn, CloseSheet);

    private async Task CopyAsync(ImmutableArray<OwnBridge> bridges)
    {
        if (bridges.IsEmpty) return;
        await _parts.Copy(string.Join('\n', bridges.Select(bridge => bridge.Text)));
        SetCopied(bridges[0].Identity);
        _moment.Change(Moment, Timeout.InfiniteTimeSpan);
    }

    private void SetCopied(string? identity)
    {
        var before = _copied;
        _copied = identity;
        foreach (var changed in new[] { before, identity }.OfType<string>()) _rows.Refresh(changed);
        Refresh();
    }

    private Task ShowBefore(BridgesAction action)
    {
        Show(texts => TorSheet.Before(action, texts));
        return Task.CompletedTask;
    }

    private void Tell(BridgeNews? news)
    {
        if (news is null)
        {
            CloseSheet();
            Say(texts => new Foot(texts["bridge.refused"], []));
            return;
        }

        if (news is BridgeNews.Lists(var result))
        {
            CloseSheet();
            EnterPublic();
            Say(texts => new Foot(WordsOf(result, texts), []));
            return;
        }

        if (news is BridgeNews.FromTor { Answer: TorsAnswer.Bridges got }) _fromTor = TorSheet.NewOf(got, _parts.Own.Current);
        Show(texts => TorSheet.Of(news, Case, Country, texts));
    }

    private static string WordsOf(LoadResult result, Texts texts) => $"{texts[result switch
    {
        LoadResult.Loaded => "bridges.loaded",
        LoadResult.UpToDate => "bridges.upToDate",
        _ => "bridges.noList",
    }]} {texts["bridge.scanThem"]}";

    private void Show(Func<Texts, TorSheet> sheet)
    {
        _sheetOf = sheet;
        Sheet = sheet(_look.Texts);
    }

    /// <summary>What a search has found stays until OnionHop ends, also when there are other lists or another country now.</summary>
    private void EnterPublic()
    {
        var tests = TestsOf(_public.All);
        _public = _public.With(_public.All.Where(HasAnswered).Concat(_parts.Connection.BridgesToSearch(Country).Select(line => new OwnBridge(line.Raw)))).WithTests(tests);
        Enter(isPublic: true);
    }

    private void Enter(bool isPublic)
    {
        (_isPublic, _news) = (isPublic, null);
        Chosen.Clear();
        ShowRows(mayMove: true);
    }

    /// <summary>It stands where the buttons for the chosen lines would be, so these are let go.</summary>
    private void Say(Func<Texts, Foot> news)
    {
        _news = news;
        Chosen.Clear();
        Refresh();
    }

    /// <summary>Plain bridges show the provider that somebody uses Tor, so a search leaves them out until they are chosen.</summary>
    private bool Fits(OwnBridge bridge) => Type is Transport kind ? RowText.KindOf(bridge) == kind : !_isPublic || RowText.KindOf(bridge) != Transport.Plain;

    private bool IsInUse(OwnBridge bridge) => _now.State is ConnectionState.Connected && bridge.Line is { } line && _now.Route.IsThrough(line);

    private RowUi LookOf(OwnBridge bridge)
    {
        var known = _scanner.Known(bridge);
        var days = known.Test is { } test ? (DayOf(_parts.Time.GetUtcNow()) - DayOf(test.At)).Days : 0;
        return RowText.Of(new RowCase(known, IsInUse(bridge), _scanner.IsTesting(bridge), _copied == bridge.Identity, days), _look.Texts);
    }

    private DateTime DayOf(DateTimeOffset moment) => TimeZoneInfo.ConvertTime(moment, _parts.Time.LocalTimeZone).Date;

    /// <summary>The best ones go to the top after a scan and when a connection stands, but never while somebody reads the list.</summary>
    /// <param name="mayMove">The user has just asked for another list, so they do not read this one yet.</param>
    private void ShowRows(bool mayMove = false)
    {
        if (_isFilling) return;
        _isFilling = true;
        if (_isOrderDue && !_scanner.IsRunning && !IsScrolled && Chosen.Count == 0) mayMove = true;
        if (mayMove) _isOrderDue = false;
        _rows.Show(List.All.Where(Fits), IsInUse, mayMove);
        _isFilling = false;
        Refresh();
    }

    private void OnReaderMoved()
    {
        if (_isFilling) return;
        if (_isOrderDue) ShowRows();
        else Refresh();
    }

    private void OnTested(string identity)
    {
        _rows.Refresh(identity);
        Refresh();
    }

    private void OnStateChanged(Snapshot now)
    {
        var before = _now;
        _now = now;
        if (before.Route == now.Route && before.State is ConnectionState.Connected == now.State is ConnectionState.Connected)
        {
            Refresh();
            return;
        }

        _isOrderDue = true;
        _rows.Refresh();
        ShowRows();
    }

    private void OnSettingsChanged()
    {
        Choices.Refresh();
        Refresh();
    }

    private void OnLookChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AppLook.Texts)) return;
        Choices.Refresh();
        OnPropertyChanged(nameof(Types));
        if (Sheet is PasteBox paste) paste.Read();
        else if (Sheet is ChangeBox change) change.Read();
        else if (_sheetOf is { } sheet) Show(sheet);
        _rows.Refresh();
        Refresh();
    }

    private void Refresh()
    {
        Choices.IsWayUsed = Case.HasConnection;
        Ui = Compute();
    }

    /// <summary>Buttons that have not changed stay the same, so that the keyboard does not lose the one it is on.</summary>
    private BridgesUi Compute()
    {
        var next = BridgesText.From(Case, _look.Texts);
        return Ui is { } last && last.Foot.Buttons.SequenceEqual(next.Foot.Buttons) ? next with { Foot = next.Foot with { Buttons = last.Foot.Buttons } } : next;
    }
}
