using System.Collections.Immutable;
using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace OnionHop.Tunnel;

/// <summary>What is wrong with a plan. Without the value itself, because that can name a site or a program of the user.</summary>
public enum PlanProblem
{
    TorSocks,
    OnionProxyPort,
    DefaultPath,
    TooManyEntries,
    EnginePath,
    DirectAddress,
    App,
    RouteToken,
    Site,
    SiteList,
    SiteListTooLarge,
    Dns,
    Name,
    TunnelCheck,
    FakeAddressEpoch,
    PacketSize,
}

/// <summary>
/// The limits of a plan. The app checks before it sends, and the helper checks again: it runs as administrator, and any
/// program of the same user could try to talk to it.
/// </summary>
public static class PlanCheck
{
    /// <summary>For every list in the plan. Programs and sites count together.</summary>
    public const int MaxEntries = 200;
    public const int MaxTextLength = 512;
    public const int MaxBytesOfAllLists = 8 * 1024 * 1024;

    /// <summary>How many ranges of made-up addresses there are. The eighth part of the space belongs to the tunnel's own address.</summary>
    public const int FakeAddressEpochs = 7;

    private const int MaxNameLength = 253;
    private const int MaxTokenLength = 64;
    private const int FirstPortForPrograms = 1024;
    private const int SmallestPacket = 576;
    private const int LargestPacket = 9000;

    // The longest name of a snap has 40 characters, the key behind it 10.
    private const int MaxSnapLength = 51;
    private const int MaxPackageNameLength = 50;
    private const int PublisherLength = 13;

    /// <summary>Null: the plan can be used.</summary>
    public static PlanProblem? Check(RoutingPlan plan)
    {
        if (!IPAddress.IsLoopback(plan.TorSocks.Address) || plan.TorSocks.Port < FirstPortForPrograms) return PlanProblem.TorSocks;
        if (plan.OnionProxyPort is < FirstPortForPrograms or > IPEndPoint.MaxPort || plan.OnionProxyPort == plan.TorSocks.Port) return PlanProblem.OnionProxyPort;
        if (plan.Default == TrafficPath.Blocked) return PlanProblem.DefaultPath;
        if (plan.Apps.Length + plan.Sites.Length > MaxEntries || plan.AlwaysDirect.Length > MaxEntries) return PlanProblem.TooManyEntries;
        if (plan.AlwaysDirect.Any(address => address is null || address.Port == 0)) return PlanProblem.DirectAddress;
        if (plan.FakeAddressEpoch >= FakeAddressEpochs) return PlanProblem.FakeAddressEpoch;
        if (plan.Options.PacketSize is < SmallestPacket or > LargestPacket) return PlanProblem.PacketSize;

        if (!IsDomain(plan.Check.Name) || plan.Check.Port is < 1 or > IPEndPoint.MaxPort || !IsToken(plan.Check.RouteToken)) return PlanProblem.TunnelCheck;

        // With the same login a program's own request would pass for the check.
        if (plan.Apps.Any(app => app?.RouteToken == plan.Check.RouteToken)) return PlanProblem.TunnelCheck;

        return CheckEnginePaths(plan.EnginePaths) ?? CheckNames(plan.Names) ?? CheckApps(plan.Apps) ?? CheckSites(plan.Sites);
    }

    /// <summary>Also for the Tor-only mode, which lets out the same programs. Without one of them nothing could reach Tor.</summary>
    public static PlanProblem? CheckEnginePaths(ImmutableArray<string> paths)
    {
        if (paths.Length > MaxEntries) return PlanProblem.TooManyEntries;
        return paths.IsEmpty || !paths.All(IsFullPath) ? PlanProblem.EnginePath : null;
    }

    private static PlanProblem? CheckNames(NamePlan names)
    {
        if (names.HomeSuffixes.Length > MaxEntries || names.EngineNames.Length > MaxEntries) return PlanProblem.TooManyEntries;

        // A server on this computer or without an address cannot be reached through Tor.
        var server = names.DnsThroughTor;
        if (server.Port == 0 || IPAddress.IsLoopback(server.Address) || server.Address.Equals(IPAddress.Any) || server.Address.Equals(IPAddress.IPv6Any)) return PlanProblem.Dns;
        return names.HomeSuffixes.All(IsDomain) && names.EngineNames.All(IsDomain) ? null : PlanProblem.Name;
    }

    private static PlanProblem? CheckApps(ImmutableArray<AppRoute> apps)
    {
        foreach (var app in apps)
        {
            // The pipe can bring a null inside a list, whatever the type says.
            if (app is null || !IsMatcher(app.Matcher)) return PlanProblem.App;
            if (app.RouteToken is { } token && !(app.Path == TrafficPath.Tor && IsToken(token))) return PlanProblem.RouteToken;
        }

        return null;
    }

    private static PlanProblem? CheckSites(ImmutableArray<SiteRoute> sites)
    {
        var bytes = 0L;
        foreach (var site in sites)
        {
            // The tunnel has no rule for a site through Tor. Left out in silence, it would go out directly.
            if (site is null || !IsSite(site) || site.Path == TrafficPath.Tor) return PlanProblem.Site;
            if (site.Lists.Length > MaxEntries) return PlanProblem.TooManyEntries;
            foreach (var list in site.Lists)
            {
                if (list is null || !IsListName(list.Name) || list.Content.IsEmpty) return PlanProblem.SiteList;
                bytes += list.Content.Length;
                if (list.Content.Length > SiteList.MaxBytes || bytes > MaxBytesOfAllLists) return PlanProblem.SiteListTooLarge;
            }
        }

        return null;
    }

    private static bool IsMatcher(AppMatcher matcher) => matcher.Kind switch
    {
        MatchKind.ExactPath or MatchKind.AppFolder => IsFullPath(matcher.Value),
        MatchKind.MacBundle => IsFullPath(matcher.Value) && matcher.Value.EndsWith(".app", StringComparison.OrdinalIgnoreCase),
        MatchKind.StorePackage => IsStorePackage(matcher.Value),
        MatchKind.Snap => IsSnap(matcher.Value),
        MatchKind.Name => IsText(matcher.Value) && matcher.Value.AsSpan().IndexOfAny('/', '\\') < 0,
        _ => false,
    };

    private static bool IsSite(SiteRoute site) => site.Kind switch
    {
        SiteKind.Domain => IsDomain(site.Value) && site.Lists.IsEmpty,
        SiteKind.AddressRange => IsAddressRange(site.Value) && site.Lists.IsEmpty,
        SiteKind.Country => site.Value.Length == 2 && site.Value.All(char.IsAsciiLetter),
        SiteKind.Category => IsListName(site.Value),
        _ => false,
    };

    private static bool IsText(string text) => text is { Length: > 0 and <= MaxTextLength } && !text.Any(char.IsControl);

    /// <summary>
    /// Knows the paths of all systems on every system: plans are tested everywhere. A path with ".." never fits a running
    /// program, so its rule would do nothing without a word.
    /// </summary>
    private static bool IsFullPath(string path) =>
        IsText(path)
        && (path[0] == '/' || path.StartsWith(@"\\", StringComparison.Ordinal) || (path.Length > 2 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/'))
        && path.Trim('/', '\\').Split('/', '\\').All(part => part is not ("" or "." or ".."));

    /// <summary>The package family name: the name of the program, one underscore and the short form of the publisher.</summary>
    private static bool IsStorePackage(string name) =>
        IsText(name)
        && name.Split('_') is [{ Length: > 0 and <= MaxPackageNameLength } program, { Length: PublisherLength } publisher]
        && program.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-') && publisher.All(char.IsAsciiLetterOrDigit);

    /// <summary>A snap that is installed twice has a key behind an underscore.</summary>
    private static bool IsSnap(string name) =>
        name is { Length: > 0 and <= MaxSnapLength }
        && name.Split('_') is { Length: 1 or 2 } parts
        && parts.All(part => part.Length > 0 && part.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-'));

    /// <summary>As it goes over the wire, so names in other scripts have to be converted before.</summary>
    private static bool IsDomain(string name) =>
        name is { Length: > 0 and <= MaxNameLength }
        && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')
        && name.Split('.').All(label => label.Length > 0);

    private static bool IsListName(string name) =>
        name is { Length: > 0 and <= MaxNameLength } && name.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-');

    private static bool IsToken(string token) => token is { Length: > 0 and <= MaxTokenLength } && token.All(char.IsAsciiLetterOrDigit);

    private static bool IsAddressRange(string text)
    {
        if (!IsText(text)) return false;
        var slash = text.IndexOf('/', StringComparison.Ordinal);
        var address = slash < 0 ? text : text[..slash];

        // .NET also reads "10.1", "010.0.0.1", "[::1]:80" and "::1%3". The tunnel program does not, and would refuse the whole plan.
        if (!address.All(c => char.IsAsciiHexDigit(c) || c is '.' or ':') || !IPAddress.TryParse(address, out var parsed)) return false;
        var isIpv4 = parsed.AddressFamily == AddressFamily.InterNetwork;
        if (isIpv4 && parsed.ToString() != address) return false;
        if (slash < 0) return true;

        // It refuses "/08" as well.
        var bits = text[(slash + 1)..];
        return int.TryParse(bits, NumberStyles.None, CultureInfo.InvariantCulture, out var count)
            && count <= (isIpv4 ? 32 : 128) && count.ToString(CultureInfo.InvariantCulture) == bits;
    }
}
