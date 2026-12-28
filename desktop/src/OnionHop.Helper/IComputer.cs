using System.Net;
using OnionHop.Tunnel.SingBox;

namespace OnionHop.Helper;

/// <summary>
/// Everything that the helper asks of the system or changes in it, one for each system. What it decides stands above and
/// runs in the tests with a fake. A call that fails throws an <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/>.
/// </summary>
internal interface IComputer
{
    TunnelSystem System { get; }

    /// <summary>What this computer forbids although the helper has all rights, so that a tunnel would start and carry nothing. Null: nothing.</summary>
    string? WhyNoTunnel { get; }

    /// <summary>Makes the folder if it is missing. Only administrators can write there; others can read it if they may.</summary>
    void ProtectFolder(string path, bool othersMayRead);

    /// <summary>The short 8.3 form of a path. Null: it has none.</summary>
    string? ShortPath(string path);

    /// <summary>Without a shell and without a window. It ends together with the helper, whatever ends that.</summary>
    ICoreProcess Start(string program, IReadOnlyList<string> arguments, string folder, Action<string> line);

    /// <summary>Ends the programs with this name in the folders of all versions of OnionHop. Never one of another folder.</summary>
    void EndPrograms(string coreFolder, string name);

    bool HasAdapter(string name);

    /// <summary>Removes adapters that 3.x has left behind and that nothing uses any more.</summary>
    Task RemoveOldAdaptersAsync(CancellationToken cancel);

    /// <summary>
    /// Removes the block and the rules for names of a 3.x that ended in the middle of a connection, with the two tasks that
    /// would do it at the next start of the computer.
    /// </summary>
    Task RemoveOldRulesAsync(CancellationToken cancel);

    /// <summary>Asks the system anew and not its memory. Empty: there is no answer.</summary>
    Task<IReadOnlyList<IPAddress>> LookUpAsync(string name, CancellationToken cancel);

    /// <summary>
    /// Whether the rules have to stand before the tunnel program starts. They are put up anew at every start then, because they
    /// depend on the plan.
    /// </summary>
    bool HasRulesBeforeStart { get; }

    /// <summary>The rules of the firewall without which the tunnel is slow to refuse and names get out beside it.</summary>
    Task AddRulesAsync(bool onlySomeApps, CancellationToken cancel);

    /// <summary>Puts back what another program has taken away of the rules while the tunnel stands.</summary>
    /// <returns>False: the routes into the tunnel are gone, and only a new start of the tunnel program brings them back.</returns>
    bool KeepRules(bool onlySomeApps);

    /// <summary>Also when there are none.</summary>
    Task RemoveRulesAsync(CancellationToken cancel);

    /// <summary>The endings that the system puts behind a name without a dot. Windows takes only the first.</summary>
    void SetSearchDomains(string adapter, IReadOnlyList<string> domains);

    /// <summary>Sends a request to a program on this computer, past every proxy.</summary>
    Task<HttpStatusCode> SendAsync(HttpRequestMessage request, CancellationToken cancel);
}

internal interface ICoreProcess : IDisposable
{
    /// <summary>The exit code. By then every line was handed on.</summary>
    Task<int> Ended { get; }

    /// <summary>Does not wait for the end.</summary>
    void Kill();
}

internal static class CoreProcessEnd
{
    /// <summary>After the limit it can still be there. The clean-up then tries once more and says so.</summary>
    public static async Task KillAsync(this ICoreProcess process, TimeSpan limit, TimeProvider time)
    {
        process.Kill();
        await ((Task)process.Ended).WaitAsync(limit, time).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }
}
