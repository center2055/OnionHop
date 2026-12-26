using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using OnionHop.App.Look;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;
using Colours = OnionHop.Core.Settings.Theme;

namespace OnionHop.App.Tests.Look;

/// <summary>A window in memory that looks like the one of the app, with something in it to look at or to press.</summary>
internal sealed class Stage : AppWindow
{
    private Stage(AppLook look) : base(look) => Look = look;

    public AppLook Look { get; }

    /// <param name="content">Made after the look, so that it finds all texts.</param>
    /// <param name="language">The code of the language.</param>
    /// <param name="theme">Never that of the computer, which nobody knows here.</param>
    /// <param name="textSize">In percent.</param>
    /// <param name="width">In points of the screen.</param>
    /// <param name="height">In points of the screen.</param>
    public static Stage Show(Func<Control> content, string language = "en", Colours theme = Colours.Dark, int textSize = 100, double width = 1000, double height = 680)
    {
        var look = new AppLook(Application.Current!, Settings(language, theme, textSize));
        var stage = new Stage(look) { Width = width, Height = height };
        stage.Page = content();
        stage.Show();
        Settle();
        return stage;
    }

    public static AppSettings Settings(string language = "en", Colours theme = Colours.Dark, int textSize = 100, bool isStill = true) => AppSettings.New(Systems.Current)
        .With(SettingsRegistry.Language, language)
        .With(SettingsRegistry.Theme, theme)
        .With(SettingsRegistry.TextSize, textSize)
        .With(SettingsRegistry.ReduceMotion, isStill);

    /// <summary>Lets everything happen that is waiting, for example the layout.</summary>
    public static void Settle()
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }

    public WriteableBitmap Picture()
    {
        Settle();
        return this.CaptureRenderedFrame()!;
    }
}
