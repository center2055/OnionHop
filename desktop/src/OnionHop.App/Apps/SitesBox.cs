using System.Collections.Immutable;
using Avalonia.Collections;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OnionHop.App.Controls;
using OnionHop.App.Look;
using OnionHop.App.Settings;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;
using OnionHop.Core.Sites;
using OnionHop.Core.Storage;
using OnionHop.Tunnel;

namespace OnionHop.App.Apps;

/// <summary>
/// The rules for websites. Each goes past Tor or nowhere: with Tor it would be for the program that opens it, and that one has
/// a way already.
/// </summary>
internal sealed partial class SitesBox : ObservableObject
{
    private readonly AppLook _look;
    private readonly Store<AppSettings> _settings;
    private readonly SiteLists _lists;

    /// <summary>Lists that the connection goes without.</summary>
    private readonly Func<ImmutableArray<string>> _leftOut;

    /// <summary>All rules as they were before the last one was removed, and as they are since then.</summary>
    private (ImmutableArray<SiteRule> Before, ImmutableArray<SiteRule> After, SiteRule Gone)? _removed;

    private string? _problem;

    public SitesBox(AppLook look, Store<AppSettings> settings, SiteLists lists, Func<ImmutableArray<string>> leftOut)
    {
        (_look, _settings, _lists, _leftOut) = (look, settings, lists, leftOut);
        Refresh();
    }

    public AvaloniaList<SiteRow> Rows { get; } = [];

    public ImmutableArray<Choice> Kinds =>
        [new(SiteKind.Domain, _look.Texts["apps.kindSite"]), new(SiteKind.Country, _look.Texts["apps.kindCountry"]), new(SiteKind.Category, _look.Texts["apps.kindCategory"])];

    public object? Kind
    {
        get;
        set
        {
            if (value is not null && SetProperty(ref field, value)) Tell(problem: null);
        }
    }

    = SiteKind.Domain;

    public bool IsCountry => Kind is SiteKind.Country;

    public ImmutableArray<Choice> CountryChoices => [.. RowChoices.AllCountries(_look.Texts)];

    public object? Country { get; set => SetProperty(ref field, value); }

    /// <summary>A website, an address or the name of a list.</summary>
    public string Typed
    {
        get;
        set
        {
            if (SetProperty(ref field, value ?? "")) Tell(problem: null);
        }
    }

    = "";

    public string Example => _look.Texts[Kind is SiteKind.Category ? "apps.categoryExample" : "apps.siteExample"];

    /// <summary>What a country or a category is made of. Empty: a website needs no explanation.</summary>
    public string KindHint => Kind switch
    {
        SiteKind.Country => _look.Texts["apps.kindCountryHint"],
        SiteKind.Category => _look.Texts["apps.kindCategoryHint"],
        _ => "",
    };

    public string Problem => HasRoom ? _problem is null ? "" : _look.Texts[_problem] : _look.Texts.Say("apps.full", PlanCheck.MaxEntries);

    public bool HasRoom => _settings.Current.HasRoomForRule();

    public string Removed => _removed is { } removed ? _look.Texts.Say("apps.removed", LookOf(removed.Gone).Name) : "";

    /// <summary>After another rule, another state of a list or another language.</summary>
    public void Refresh()
    {
        var rules = _settings.Current.Get(SettingsRegistry.Sites);
        if (_removed is { } removed && !removed.After.SequenceEqual(rules)) _removed = null;
        RuleRows.Show(Rows, rules, (row, rule) => RuleLists.IsSame(row.Site, rule), RowOf, LookOf);
        Tell(_problem);
    }

    [RelayCommand]
    private void Add(TrafficPath way)
    {
        var kind = (SiteKind)Kind!;
        var typed = IsCountry ? Country as string ?? "" : Typed;
        if (RuleLists.ReadSite(typed, kind, way) is not { } rule)
        {
            Tell(kind switch { SiteKind.Country => "apps.noCountryChosen", SiteKind.Category => "apps.badCategory", _ => "apps.badSite" });
            return;
        }

        _settings.Update(now => now.WithRule(rule));
        (Typed, Country) = ("", null);
    }

    [RelayCommand]
    private void Undo()
    {
        if (_removed is { } removed) _settings.Update(now => now.With(SettingsRegistry.Sites, removed.Before));
    }

    private SiteRow RowOf(SiteRule rule, RuleUi ui) => new(rule, ui, way => _settings.Update(now => now.WithRule(rule with { Path = way })), () => Remove(rule));

    private void Remove(SiteRule rule)
    {
        var before = _settings.Current.Get(SettingsRegistry.Sites);
        _settings.Update(now => now.WithoutRule(rule));
        _removed = (before, _settings.Current.Get(SettingsRegistry.Sites), rule);
        Refresh();
    }

    private RuleUi LookOf(SiteRule rule) => RuleNames.Of(rule, _lists.StateOf, _leftOut(), _look.Texts);

    private void Tell(string? problem)
    {
        _problem = problem;
        OnPropertyChanged(string.Empty);
    }
}
