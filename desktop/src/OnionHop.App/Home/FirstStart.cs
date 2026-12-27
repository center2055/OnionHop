using System.Collections.Immutable;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using OnionHop.App.Controls;
using OnionHop.App.Languages;
using OnionHop.App.Look;
using OnionHop.Core.Settings;
using OnionHop.Core.Storage;

namespace OnionHop.App.Home;

/// <summary>
/// The only questions that a new user gets, all on one page and all with an answer already: the language, the country and
/// what should use Tor. Nothing is sent anywhere.
/// </summary>
/// <param name="settings">Every answer is saved at once.</param>
/// <param name="look">For the words.</param>
internal sealed class FirstStart(Store<AppSettings> settings, AppLook look) : ObservableObject
{
    /// <summary>Some desktops have no setting that browsers follow. Then the page says what to do instead.</summary>
    public bool HasSystemProxy
    {
        get;
        set
        {
            if (SetProperty(ref field, value)) OnPropertyChanged(nameof(Modes));
        }
    }

    = true;

    public static ImmutableArray<Choice> LanguageNames { get; } = [.. Language.All.Select(language => new Choice(language.Code, language.OwnName))];

    public object? Speaks
    {
        get => Language.Of(settings.Current.Get(SettingsRegistry.Language), CultureInfo.CurrentUICulture).Code;
        set
        {
            if (value is string code) settings.Update(now => now.With(SettingsRegistry.Language, code));
        }
    }

    /// <summary>First the line of somebody who does not want to say it. OnionHop then guesses it from the clock of the computer.</summary>
    public ImmutableArray<Choice> Places
    {
        get
        {
            var language = look.Texts.Language;
            var names = Countries.All.Select(code => new Choice(code, language.CountryName(code))).OrderBy(country => country.Text, language.Order);
            return [new Choice("", look.Texts["route.automatic"]), .. names];
        }
    }

    public object? Place
    {
        get => settings.Current.Get(SettingsRegistry.BridgeCountry) ?? "";
        set
        {
            if (value is string code) settings.Update(now => now.With(SettingsRegistry.BridgeCountry, code.Length == 0 ? null : code));
        }
    }

    public ImmutableArray<Choice> Modes =>
    [
        new(CoverageMode.Browser, look.Texts["first.browser"], look.Texts[HasSystemProxy ? "first.browserHint" : "first.noProxy"]),
        new(CoverageMode.Apps, look.Texts["first.apps"], look.Texts["first.appsHint"]),
        new(CoverageMode.Computer, look.Texts["first.computer"], look.Texts["first.computerHint"]),
    ];

    public object? Mode
    {
        get => settings.Current.Get(SettingsRegistry.Coverage);
        set
        {
            if (value is CoverageMode mode) settings.Update(now => now.With(SettingsRegistry.Coverage, mode));
        }
    }

    /// <summary>In the words of another language.</summary>
    public void Speak() => OnPropertyChanged(string.Empty);
}
