using System.Collections.Immutable;
using OnionHop.Tunnel;

namespace OnionHop.Core.Computer;

/// <summary>The programs on this computer that can get a way of their own.</summary>
public interface IInstalledApps
{
    Task<ImmutableArray<AppEntry>> ListAsync(CancellationToken cancel);
}

public sealed record AppEntry(string Name, AppMatcher Matcher);
