namespace OnionHop.Tunnel;

/// <summary>
/// The way of one program. The token is its login at Tor's SOCKS port, which gives it circuits of its own. Without one it
/// shares them.
/// </summary>
public sealed record AppRoute(AppMatcher Matcher, TrafficPath Path, string? RouteToken)
{
    // Whoever knows the token can join the program's circuits.
    public override string ToString() => $"{Matcher.Value}: {Path}";
}

/// <summary>How a program is recognised.</summary>
public sealed record AppMatcher(MatchKind Kind, string Value);

public enum MatchKind
{
    /// <summary>One program file.</summary>
    ExactPath,

    /// <summary>Every program below a folder, for programs that move to a new folder with each version.</summary>
    AppFolder,

    /// <summary>Everything inside an .app folder: browsers on macOS send their traffic from helper programs in there.</summary>
    MacBundle,

    /// <summary>Windows: a program of the store by its package family name, such as "Some.App_0123456789abc". Its folder has another name after every update.</summary>
    StorePackage,

    /// <summary>Linux: everything of one snap by the name of the snap. Its folder has another number after every update.</summary>
    Snap,

    /// <summary>The file name alone, in any folder and in any case, as 3.x saved it.</summary>
    Name,
}
