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
    /// The network adapter keeps its domains, so nothing has to be put back later. A name in one of them is asked on both ways
    /// then: the one past the tunnel is closed, and the answer comes from the other (E1).
    /// </summary>
    public void SetDomains(string adapter, IReadOnlyList<string> domains)
    {
        if (domains.Count > 0 && isResolvedRunning()) tools.Do(Tool, ["domain", adapter, "~.", .. domains]);
    }

    /// <summary>Addresses of the tunnel mean nothing after it, and those from before it lead past it.</summary>
    public void Forget()
    {
        if (isResolvedRunning()) tools.Run(Tool, ["flush-caches"]);
    }
}
