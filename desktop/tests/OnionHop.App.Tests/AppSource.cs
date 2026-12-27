namespace OnionHop.App.Tests;

/// <summary>The files that the app is made of, for tests that look at how it is written.</summary>
internal static class AppSource
{
    public static string Desktop { get; } = FindDesktop();

    /// <param name="ending">For example ".axaml".</param>
    public static IReadOnlyList<(string Name, string Text)> Read(string ending)
    {
        var files = Directory.EnumerateFiles(Path.Combine(Desktop, "src", "OnionHop.App"), $"*{ending}", SearchOption.AllDirectories)
            .Select(path => (Path.GetFileName(path), File.ReadAllText(path)))
            .ToList();
        Assert.True(files.Count > 5, "A test that looks at nothing is always green.");
        return files;
    }

    private static string FindDesktop()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "OnionHop.slnx"))) folder = folder.Parent!;
        return folder.FullName;
    }
}
