namespace OnionHop.Tunnel;

/// <summary>
/// Which rule comes first if several fit the same program, such as one for a folder and one for a file in it. Blocked always
/// wins. Of the others the more exact one comes first, and of two equal ones Tor.
/// </summary>
public static class AppOrder
{
    public static IEnumerable<T> Sort<T>(IEnumerable<T> rules, Func<T, AppMatcher> appOf, Func<T, TrafficPath> wayOf) => rules
        .OrderBy(rule => wayOf(rule) != TrafficPath.Blocked).ThenBy(rule => Breadth(appOf(rule).Kind))
        .ThenByDescending(rule => FolderLength(appOf(rule))).ThenBy(rule => wayOf(rule) != TrafficPath.Tor);

    private static int Breadth(MatchKind kind) => kind switch
    {
        MatchKind.ExactPath => 0,
        MatchKind.Name => 1,
        MatchKind.StorePackage or MatchKind.Snap => 2,
        _ => 3,
    };

    /// <summary>A folder inside another one has the longer path.</summary>
    private static int FolderLength(AppMatcher app) => app.Kind is MatchKind.AppFolder or MatchKind.MacBundle ? app.Value.TrimEnd('/', '\\').Length : 0;
}
