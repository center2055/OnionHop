using System.Diagnostics;

namespace OnionHop.Tests.Platform;

/// <summary>A browser as people have it, without a window and with a fresh profile. It follows the proxy of the system.</summary>
internal static class RealBrowser
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    /// <summary>Null: it is not installed here.</summary>
    public static string? Find(string name) => ((string[])(name switch
    {
        "edge" => [@"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"],
        "firefox" => [@"C:\Program Files\Mozilla Firefox\firefox.exe", "/usr/bin/firefox", "/Applications/Firefox.app/Contents/MacOS/firefox"],
        _ => [@"C:\Program Files\Google\Chrome\Application\chrome.exe", "/usr/bin/google-chrome", "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome"],
    })).FirstOrDefault(File.Exists);

    /// <summary>Opens the page and ends the browser. What came is seen at the other end.</summary>
    public static async Task OpenAsync(string name, string url)
    {
        var folder = Directory.CreateTempSubdirectory("browser-").FullName;
        string[] arguments = name == "firefox"
            ? ["-headless", "-no-remote", "-profile", folder, "-screenshot", Path.Combine(folder, "page.png"), url]
            : ["--headless=new", "--no-sandbox", "--no-first-run", "--use-mock-keychain", "--disable-background-networking", $"--user-data-dir={folder}", "--timeout=20000", "--dump-dom", url];
        using var browser = Process.Start(new ProcessStartInfo(Find(name)!, arguments) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        var output = browser.StandardOutput.ReadToEndAsync();
        var errors = browser.StandardError.ReadToEndAsync();
        try
        {
            await browser.WaitForExitAsync().WaitAsync(Patience);
        }
        catch (TimeoutException)
        {
            // Firefox stays if a page never ends. What it has asked for until then is enough.
        }
        finally
        {
            browser.Kill(entireProcessTree: true);
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"{name}: {(await output.WaitAsync(Patience)).Trim()} {(await errors.WaitAsync(Patience)).Length} letters of warnings");
    }
}
