using Avalonia;
using Avalonia.Headless;
using OnionHop.App.Tests;

[assembly: AvaloniaTestApplication(typeof(TestApp))]

namespace OnionHop.App.Tests;

/// <summary>The real look of the app, drawn into memory instead of on a screen.</summary>
public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .UseHarfBuzz()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
