namespace OnionHop.Helper.Linux;

/// <summary>
/// What systemd-resolved has to know. It asks for all programs, and each adapter has its own servers. The tunnel program tells
/// it to send all names into the tunnel. A computer with only a file for names needs nothing: its questions go into the tunnel
/// by the routes.
/// </summary>
/// <param name="tools">Start the small programs of the system.</param>
/// <param name="isResolvedRunning">Its tool would start it.</param>
internal sealed class LinuxNames(ILinuxTools tools, Func<bool> isResolvedRunning)
{
    /// <summary>As the system shows the name of its process, which has room for 15 letters.</summary>
    public const string Resolved = "systemd-resolve";

    private const string Tool = "resolvectl";

    /// <summary>
    /// All of it belongs to the adapter of the tunnel and goes with it, so nothing has to be put back later. The network adapter
    /// keeps its domains. A name in one of them is asked on both ways then: the one past the tunnel is closed, and the answer
    /// comes from the other (E1).
    /// </summary>
    public void AskTunnel(string adapter, IReadOnlyList<string> domains)
    {
        if (!isResolvedRunning()) return;

        // Nobody has signed the addresses that the tunnel makes up. Where the user wants signatures, no name would get one.
        tools.Do(Tool, ["dnssec", adapter, "no"]);
        if (domains.Count > 0) tools.Do(Tool, ["domain", adapter, "~.", .. domains]);
    }

    /// <summary>Addresses of the tunnel mean nothing after it, and those from before it lead past it.</summary>
    public void Forget()
    {
        if (isResolvedRunning()) tools.Run(Tool, ["flush-caches"]);
    }
}
