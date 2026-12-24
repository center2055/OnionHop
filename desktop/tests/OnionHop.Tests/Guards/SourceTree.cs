namespace OnionHop.Tests.Guards;

/// <summary>One text file. The path starts in desktop/ and always has forward slashes.</summary>
internal sealed record SourceFile(string Path, string Text)
{
    /// <summary>The guards hold the forbidden words themselves and small wrong examples.</summary>
    public bool IsGuard => Path.StartsWith("tests/OnionHop.Tests/Guards/", StringComparison.Ordinal);

    public bool EndsWith(params string[] endings) => endings.Any(e => Path.EndsWith(e, StringComparison.OrdinalIgnoreCase));
}

/// <summary>The real files the guards look at.</summary>
internal static class SourceTree
{
    private static readonly string[] BuildOutput = ["artifacts", "bin", "obj"];

    public static string Desktop { get; } = FindDesktop();
    public static string Repository { get; } = Path.GetDirectoryName(Desktop)!;

    /// <summary>Every text file of desktop/ without build output and the hidden folders of an editor.</summary>
    public static IReadOnlyList<SourceFile> ReadAll()
    {
        var files = Directory.EnumerateFiles(Desktop, "*", SearchOption.AllDirectories)
            .Select(path => (Full: path, Relative: Path.GetRelativePath(Desktop, path).Replace('\\', '/')))
            .Where(file => !file.Relative.Split('/').SkipLast(1).Any(folder => folder.StartsWith('.') || BuildOutput.Contains(folder)))
            .Select(file => new SourceFile(file.Relative, File.ReadAllText(file.Full)))
            .Where(file => !file.Text.Contains('\0'))
            .ToList();

        // A guard that looks at nothing is always green.
        Assert.True(files.Count > 20, $"Only {files.Count} files found in {Desktop}.");
        return files;
    }

    public static IReadOnlyList<SourceFile> ReadCSharp() => ReadAll().Where(file => file.EndsWith(".cs")).ToList();

    private static string FindDesktop()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "OnionHop.slnx")))
        {
            folder = folder.Parent ?? throw new DirectoryNotFoundException($"No OnionHop.slnx above {AppContext.BaseDirectory}.");
        }

        return folder.FullName;
    }
}
