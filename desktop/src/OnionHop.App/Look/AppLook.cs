using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using CommunityToolkit.Mvvm.ComponentModel;
using OnionHop.App.Languages;
using OnionHop.Core.Settings;

namespace OnionHop.App.Look;

/// <summary>Colours, letters, language and movement, as the settings say. A change is seen at once, without a new start.</summary>
internal sealed class AppLook : ObservableObject
{
    private readonly Application _app;
    private ResourceDictionary _words = [];

    public AppLook(Application app, AppSettings settings)
    {
        _app = app;
        Apply(settings);
    }

    /// <summary>1 is a text size of 100 percent.</summary>
    public double Scale { get; private set => SetProperty(ref field, value); }

    /// <summary>Off: nothing on the screen moves by itself.</summary>
    public bool Moves { get; private set => SetProperty(ref field, value); }

    public Texts Texts
    {
        get;
        private set
        {
            if (!SetProperty(ref field, value)) return;
            OnPropertyChanged(nameof(Direction));
        }
    }

    = Texts.Of(Language.English);

    public FlowDirection Direction => Texts.Language.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

    /// <summary>One of the signs in Icons.axaml.</summary>
    public Geometry Sign(string key) => (Geometry)_app.FindResource(key)!;

    public void Apply(AppSettings settings)
    {
        _app.RequestedThemeVariant = settings.Get(SettingsRegistry.Theme) switch
        {
            Theme.Dark => ThemeVariant.Dark,
            Theme.Light => ThemeVariant.Light,
            _ => ThemeVariant.Default,
        };
        Scale = settings.Get(SettingsRegistry.TextSize) / 100.0;
        Moves = !settings.Get(SettingsRegistry.ReduceMotion);

        var language = Language.Of(settings.Get(SettingsRegistry.Language), CultureInfo.CurrentUICulture);
        if (_words.Count == 0 || language != Texts.Language) Speak(Texts.Of(language));
    }

    /// <summary>The files with the look take a text by its key, like a colour, so no part of a page can keep an old one.</summary>
    private void Speak(Texts texts)
    {
        var words = new ResourceDictionary();
        foreach (var key in texts.Keys) words[key] = texts[key];

        // Avalonia looks here for the letters of every window, and a menu is a window of its own.
        words["ContentControlThemeFontFamily"] = AppFonts.For(texts.Language.IsRightToLeft);
        _app.Resources.MergedDictionaries.Remove(_words);
        _app.Resources.MergedDictionaries.Add(words);
        _words = words;
        Texts = texts;
    }
}
