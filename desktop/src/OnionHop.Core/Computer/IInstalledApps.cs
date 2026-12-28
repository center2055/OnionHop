using System.Collections.Immutable;
using OnionHop.Tunnel;

namespace OnionHop.Core.Computer;

/// <summary>The programs on this computer that can get a way of their own.</summary>
public interface IInstalledApps
{
    /// <summary>What the menu of the system shows and what the user has running, each once and by name. Without OnionHop itself.</summary>
    Task<ImmutableArray<AppEntry>> ListAsync(CancellationToken cancel);

    /// <summary>The program in a file that the user has chosen. Null: the file only starts another one, as a script or an AppImage does.</summary>
    /// <exception cref="IOException">It cannot be read.</exception>
    Task<AppEntry?> ReadAsync(string file);
}

/// <summary>One program.</summary>
/// <param name="Name">For people.</param>
/// <param name="Program">Its file, without links. Null: only the system knows, as with an app of the Microsoft Store that is closed.</param>
/// <param name="Matcher">How a rule finds it again.</param>
/// <param name="HasOwnTor">It goes through a Tor of its own, as Tor Browser does. In ours that would be Tor inside Tor.</param>
public sealed record AppEntry(string Name, string? Program, AppMatcher Matcher, bool HasOwnTor = false);
