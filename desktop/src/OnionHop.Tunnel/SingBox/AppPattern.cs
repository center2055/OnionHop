using System.Text;

namespace OnionHop.Tunnel.SingBox;

/// <summary>
/// The pattern by which the tunnel program finds a chosen program. Never one of its own comparisons of paths and names: they
/// tell capital and small letters apart, also on Windows, and a program without a fitting rule goes past Tor without a word.
/// </summary>
internal static class AppPattern
{
    private const string AnyCase = "(?i)";

    /// <summary>Linux keeps only this many bytes of a program's name, and lists of 3.x hold such names.</summary>
    private const int LongestLinuxName = 15;

    public static string Of(AppMatcher app, TunnelEnvironment environment) => app.Kind switch
    {
        MatchKind.ExactPath => $"{Start(app.Value, environment)}$",
        MatchKind.AppFolder or MatchKind.MacBundle => $"{Start(app.Value, environment)}{(environment.System == TunnelSystem.Windows ? @"\\" : "/")}",
        MatchKind.StorePackage => StorePackage(app.Value),
        MatchKind.Snap => $"^(/var/lib/snapd)?/snap/{Escaped(app.Value)}/[^/]+/",
        MatchKind.Name => $@"{AnyCase}(^|[\\/]){Escaped(app.Value)}{EndOfName(app.Value, environment.System)}",
        _ => throw new ArgumentOutOfRangeException(nameof(app)),
    };

    /// <summary>All signs with a meaning in a pattern, and no others, so that a path stays readable.</summary>
    public static string Escaped(string text)
    {
        var escaped = new StringBuilder(text.Length);
        foreach (var letter in text)
        {
            if (@"\.+*?()|[]{}^$".Contains(letter, StringComparison.Ordinal)) escaped.Append('\\');
            escaped.Append(letter);
        }

        return escaped.ToString();
    }

    private static string Start(string path, TunnelEnvironment environment)
    {
        if (environment.System != TunnelSystem.Windows)
        {
            // Files on a Mac are found in any case, on Linux they are not.
            return $"{(environment.System == TunnelSystem.MacOS ? AnyCase : "")}^{Escaped(path.TrimEnd('/'))}";
        }

        var parts = WindowsParts(path);
        var shorts = environment.ShortPaths.TryGetValue(path, out var shortPath) ? WindowsParts(shortPath) : parts;
        if (shorts.Length != parts.Length) throw new ArgumentException("The short form of a path has another number of folders.", nameof(environment));
        return $"{AnyCase}^{string.Join(@"\\", parts.Zip(shorts, LongOrShort))}";
    }

    private static string[] WindowsParts(string path) => path.Replace('/', '\\').TrimEnd('\\').Split('\\');

    /// <summary>Each folder for itself, because a path can also be mixed from both forms.</summary>
    private static string LongOrShort(string part, string shortPart) =>
        part.Equals(shortPart, StringComparison.OrdinalIgnoreCase) ? Escaped(part) : $"({Escaped(part)}|{Escaped(shortPart)})";

    /// <summary>Between the name of the package and its publisher stand version and processor. People can move packages to another drive.</summary>
    private static string StorePackage(string familyName)
    {
        var parts = familyName.Split('_');
        return $@"{AnyCase}^[a-z]:\\(Program Files\\)?WindowsApps\\{Escaped(parts[0])}_[^\\]+_{Escaped(parts[1])}\\";
    }

    private static string EndOfName(string name, TunnelSystem system) => system switch
    {
        TunnelSystem.Windows when !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) => @"(\.exe)?$",
        // Browsers send their traffic from helper programs inside the .app folder.
        TunnelSystem.MacOS => @"($|\.app/)",
        TunnelSystem.Linux when Encoding.UTF8.GetByteCount(name) == LongestLinuxName => "[^/]*$",
        _ => "$",
    };
}
