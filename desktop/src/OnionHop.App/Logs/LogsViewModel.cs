using System.Collections.Immutable;
using System.ComponentModel;
using System.Globalization;
using Avalonia.Collections;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OnionHop.App.Controls;
using OnionHop.App.Home;
using OnionHop.App.Languages;
using OnionHop.App.Look;
using OnionHop.App.Start;
using OnionHop.Core.Connecting;
using OnionHop.Core.Log;
using OnionHop.Core.Settings;
using OnionHop.Core.Storage;

namespace OnionHop.App.Logs;

/// <summary>What the page Logs gets from outside.</summary>
/// <param name="Book">All lines.</param>
/// <param name="Detail">Makes Tor say more.</param>
/// <param name="Settings">For the engine, because only Tor can say more.</param>
/// <param name="Report">For somebody who asks for help. Cleaned already.</param>
/// <param name="CopyAsync">Into the clipboard. False: another program holds it.</param>
/// <param name="Files">That the user chooses.</param>
/// <param name="Time">For pauses.</param>
/// <param name="Post">Runs something on the thread of the window, later.</param>
/// <param name="Log">Gets what went wrong.</param>
internal sealed record LogsParts(
    LogBook Book,
    LogDetail Detail,
    Store<AppSettings> Settings,
    Func<string> Report,
    Func<string, Task<bool>> CopyAsync,
    Func<ITextFiles> Files,
    TimeProvider Time,
    Action<Action> Post,
    Action<string> Log);

/// <summary>The page Logs and the report on top of it.</summary>
internal sealed partial class LogsViewModel : ObservableObject, IDisposable
{
    /// <summary>Tor can write hundreds of lines in a second. So they come in heaps, and nobody sees the difference.</summary>
    public static readonly TimeSpan Heap = TimeSpan.FromMilliseconds(200);

    private readonly AppLook _look;
    private readonly LogsParts _parts;
    private readonly ITimer _heap;
    private readonly ITimer _moment;
    private long _taken;
    private int _isHeapComing;
    private string? _said;

    public LogsViewModel(AppLook look, LogsParts parts)
    {
        (_look, _parts) = (look, parts);
        _heap = parts.Time.CreateTimer(_ => parts.Post(Take), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _moment = parts.Time.CreateTimer(_ => parts.Post(() => Say(null)), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        parts.Book.Changed += Await;
        parts.Detail.Changed += () => parts.Post(TellDetail);
        parts.Settings.Changed += () => parts.Post(TellDetail);
        look.PropertyChanged += OnLookChanged;
        Await();
    }

    public ImmutableArray<Choice> Levels => [new(LogLevel.Normal, Texts["logs.all"]), new(LogLevel.Warning, Texts["logs.warnings"]), new(LogLevel.Error, Texts["logs.errors"])];

    /// <summary>The least bad lines that are shown.</summary>
    public object? Level
    {
        get;
        set
        {
            if (value is LogLevel && SetProperty(ref field, value)) ShowAgain();
        }
    }

    = LogLevel.Normal;

    public string Search
    {
        get;
        set
        {
            if (SetProperty(ref field, value)) ShowAgain();
        }
    }

    = "";

    /// <summary>The lines that fit. New ones are added at the end, and a new list comes only with another filter.</summary>
    public AvaloniaList<LogLine> Lines { get; private set => SetProperty(ref field, value); } = [];

    /// <summary>Why no line is there. Null: there are some.</summary>
    public string? WhyNone => Lines.Count > 0 ? null : Texts[_parts.Book.IsEmpty ? "logs.empty" : "logs.none"];

    public bool HasAny => !_parts.Book.IsEmpty;

    /// <summary>New lines wait until the user goes on.</summary>
    public bool IsPaused { get; private set; }

    public string PauseText => Texts[IsPaused ? "logs.goOn" : "logs.pause"];

    public string ExportText => Texts[_said is "logs.saved" or "logs.notSaved" ? _said : "logs.export"];

    /// <summary>ArtiHop only hears at its start how much it shall say.</summary>
    public bool CanDetail => _parts.Settings.Current.Get(SettingsRegistry.Engine) != TorEngineKind.ArtiHop;

    public string? DetailTip => CanDetail ? null : Texts["logs.onlyTor"];

    public string DetailText => _parts.Detail.Until is { } until
        ? Texts.Say("logs.detailUntil", Texts.Language.TimeOfDay(TimeZoneInfo.ConvertTime(until, _parts.Time.LocalTimeZone)))
        : Texts["logs.detail"];

    /// <summary>Exactly what will be copied. Null: it is not open.</summary>
    public string? Report { get; set => SetProperty(ref field, value); }

    public string CopyText => Texts[_said == "button.copied" ? "button.copied" : "edit.copy"];

    private Texts Texts => _look.Texts;

    /// <summary>The user comes back to the page, and not to an old report.</summary>
    public void Open() => Report = null;

    /// <summary>Everything, also an open report and what came during a pause: the user wants no trace of a connection that is over.</summary>
    public void Forget()
    {
        Report = null;
        _parts.Book.Clear(long.MaxValue);
        ShowAgain();
    }

    [RelayCommand]
    public void OpenReport() => Report = _parts.Report();

    [RelayCommand]
    private void CloseReport() => Report = null;

    [RelayCommand]
    private async Task CopyAsync()
    {
        if (Report is not { } report) return;
        if (await _parts.CopyAsync(report)) Say("button.copied");
    }

    [RelayCommand]
    private void Pause()
    {
        IsPaused = !IsPaused;
        OnPropertyChanged(nameof(PauseText));
        if (!IsPaused) Take();
    }

    /// <summary>What came during a pause has not been seen yet, so it stays.</summary>
    [RelayCommand]
    private void Clear()
    {
        _parts.Book.Clear(_taken);
        ShowAgain();
    }

    /// <summary>All lines, also those that the page does not show right now (3.7.7).</summary>
    [RelayCommand]
    private async Task ExportAsync()
    {
        var now = _parts.Time.GetUtcNow();
        var text = string.Join('\n', [.. CrashReport.Head(now), "", .. _parts.Book.After(0).Select(line => $"{line}"), ""]);
        try
        {
            if (await _parts.Files().WriteAsync($"onionhop-log-{now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.txt", text)) Say("logs.saved");
        }
        catch (IOException error)
        {
            // Not the message, because it has the name of the file.
            _parts.Log($"The log could not be saved: {error.GetType().Name}");
            Say("logs.notSaved");
        }
    }

    [RelayCommand]
    private void Detail() => _parts.Detail.Set(_parts.Detail.Until is null);

    public void Dispose()
    {
        _parts.Book.Changed -= Await;
        _heap.Dispose();
        _moment.Dispose();
    }

    /// <summary>On any thread.</summary>
    private void Await()
    {
        if (Interlocked.Exchange(ref _isHeapComing, 1) == 0) _heap.Change(Heap, Timeout.InfiniteTimeSpan);
    }

    private void Take()
    {
        Interlocked.Exchange(ref _isHeapComing, 0);
        if (IsPaused) return;
        var all = _parts.Book.After(_taken);
        if (!all.IsEmpty)
        {
            _taken = all[^1].Number;
            Lines.AddRange(Fitting(all));
        }

        // The book forgets the oldest ones, and so does the page.
        var oldest = _parts.Book.Oldest;
        var gone = Lines.TakeWhile(line => line.Number < oldest).Count();
        if (gone > 0) Lines.RemoveRange(0, gone);
        TellLines();
    }

    private void ShowAgain()
    {
        Lines = [.. Fitting(_parts.Book.After(0).Where(line => line.Number <= _taken))];
        TellLines();
    }

    private IEnumerable<LogLine> Fitting(IEnumerable<LogLine> lines)
    {
        var (level, typed) = ((LogLevel)Level!, Search.Trim());
        return lines.Where(line => line.Level >= level && (typed.Length == 0 || $"{line.Clock} {line.Source} {line.LevelWord}{line.Message}".Contains(typed, StringComparison.OrdinalIgnoreCase)));
    }

    private void TellLines()
    {
        OnPropertyChanged(nameof(WhyNone));
        OnPropertyChanged(nameof(HasAny));
    }

    private void TellDetail()
    {
        OnPropertyChanged(nameof(CanDetail));
        OnPropertyChanged(nameof(DetailTip));
        OnPropertyChanged(nameof(DetailText));
    }

    /// <summary>At the button that was pressed, for a moment.</summary>
    private void Say(string? text)
    {
        _said = text;
        OnPropertyChanged(nameof(ExportText));
        OnPropertyChanged(nameof(CopyText));
        if (text is not null) _moment.Change(HomeViewModel.Moment, Timeout.InfiniteTimeSpan);
    }

    private void OnLookChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AppLook.Texts)) return;
        OnPropertyChanged(nameof(Levels));
        OnPropertyChanged(nameof(Level));
        OnPropertyChanged(nameof(PauseText));
        TellLines();
        TellDetail();
        Say(null);
    }
}
