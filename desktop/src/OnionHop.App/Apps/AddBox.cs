using System.Collections.Immutable;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OnionHop.App.Controls;
using OnionHop.App.Languages;
using OnionHop.App.Look;
using OnionHop.Core.Computer;
using OnionHop.Core.Runtime;
using OnionHop.Tunnel;

namespace OnionHop.App.Apps;

/// <summary>Chooses a program out of those on this computer, out of a file, or by its name alone.</summary>
/// <param name="look">For the words.</param>
/// <param name="parts">The files, and what is in them.</param>
/// <param name="add">Gets the chosen one, and gives it a rule.</param>
internal sealed partial class AddBox(AppLook look, AppsParts parts, Action<AppEntry> add) : ObservableObject
{
    private ImmutableArray<AppEntry> _apps = [];
    private string? _problem;

    public string Search
    {
        get;
        set
        {
            if (SetProperty(ref field, value ?? "")) Tell(problem: null);
        }
    }

    = "";

    /// <summary>The computer is still being searched.</summary>
    public bool IsLooking { get; private set; } = true;

    public ImmutableArray<Choice> Hits =>
        [.. _apps.Where(app => Countries.Fits(app.Name, Search) || Countries.Fits(FileOf(app), Search)).Select(app => new Choice(app, app.Name, Aside: FileOf(app)))];

    /// <summary>The line that the user takes. Nothing is ever marked.</summary>
    public object? Taken
    {
        get => null;
        set
        {
            if (value is AppEntry app) add(app);
        }
    }

    /// <summary>For a program that is not here yet. Empty: what was typed cannot be the name of one.</summary>
    public string ByName => NameTyped is { } name ? look.Texts.Say("apps.addByName", name.Value) : "";

    /// <summary>What to say instead of a list.</summary>
    public string Empty => IsLooking ? look.Texts["apps.looking"] : Hits.IsEmpty ? look.Texts["apps.noHit"] : "";

    public string Problem => _problem is null ? "" : look.Texts[_problem];

    private AppMatcher? NameTyped
    {
        get
        {
            var typed = Search.Trim();
            var name = parts.System == SystemKind.Windows && typed.Length > 0 && !typed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? $"{typed}.exe" : typed;
            return new AppMatcher(MatchKind.Name, name) is var app && PlanCheck.IsApp(app) ? app : null;
        }
    }

    /// <param name="apps">Those without a rule.</param>
    public void Show(ImmutableArray<AppEntry> apps)
    {
        (_apps, IsLooking) = (apps, false);
        Tell(_problem);
    }

    /// <summary>In another language.</summary>
    public void Speak() => Tell(_problem);

    [RelayCommand]
    private void TakeFirst()
    {
        if (Hits is [{ Value: AppEntry app }, ..]) add(app);
        else AddByName();
    }

    [RelayCommand]
    private void AddByName()
    {
        if (NameTyped is { } name) add(new AppEntry(AppPlace.NameOf(name), null, name));
    }

    [RelayCommand]
    private async Task ChooseFileAsync()
    {
        if (await parts.Files().ChooseProgramAsync() is not { } file) return;
        try
        {
            if (await parts.Computer.ReadAsync(file) is { } app) add(app);
            else Tell("apps.onlyStarts");
        }
        catch (IOException error)
        {
            // Not the message, because it has the name of the file.
            parts.Log($"The file of a program could not be read: {error.GetType().Name}");
            Tell("apps.fileProblem");
        }
    }

    private static string FileOf(AppEntry app) => app.Program is { } program ? AppPlace.LastOf(program) : "";

    private void Tell(string? problem)
    {
        _problem = problem;
        OnPropertyChanged(string.Empty);
    }
}
