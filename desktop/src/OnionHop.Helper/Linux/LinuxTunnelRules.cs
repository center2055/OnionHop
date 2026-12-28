namespace OnionHop.Helper.Linux;

/// <summary>
/// What has to stand beside the tunnel program: the rules for the routes, those of the firewall, and what the service for
/// names knows. Each part is tried whatever becomes of the others.
/// </summary>
/// <param name="tools">Start the small programs of the system.</param>
/// <param name="names">Forget the addresses of the tunnel after it.</param>
/// <param name="firewalls">The better one first.</param>
internal sealed class LinuxTunnelRules(ILinuxTools tools, LinuxNames names, IReadOnlyList<IFirewall> firewalls)
{
    private readonly LinuxRoutes _routes = new(tools);

    /// <summary>Without it nobody could remove the rules of a tunnel program that was ended by force.</summary>
    public string? WhyNoTunnel => _routes.CanBeChanged ? null : "The program ip is missing here, so the routes could not be put back after the tunnel. Install the package iproute2, on Fedora iproute.";

    /// <exception cref="IOException">What of it does not stand.</exception>
    public void Add(bool onlySomeApps) => TryAll(() => PutToFirewall(onlySomeApps), _routes.Remove, () =>
    {
        if (onlySomeApps) _routes.LeadMarkedBack();
    });

    /// <inheritdoc cref="IComputer.KeepRules"/>
    /// <exception cref="IOException">They cannot be put back.</exception>
    public bool Keep(bool onlySomeApps)
    {
        if (!_routes.LeadIntoTunnel(onlySomeApps)) return false;
        if (firewalls.FirstOrDefault(firewall => firewall.Works()) is { } firewall && !firewall.HasTunnelRules(onlySomeApps)) PutToFirewall(onlySomeApps);
        return true;
    }

    /// <summary>Also when there are none.</summary>
    /// <exception cref="IOException">What of it is still there.</exception>
    public void Remove() => TryAll([.. firewalls.Select(firewall => (Action)(() => RemoveFrom(firewall))), _routes.Remove, names.Forget]);

    private void PutToFirewall(bool onlySomeApps)
    {
        var firewall = firewalls.FirstOrDefault(firewall => firewall.Works())
            ?? throw new IOException("Neither nftables nor iptables works here, so a program that asks a server for names past the tunnel is not stopped.");
        if (!firewall.PutTunnelRules(onlySomeApps)) throw new IOException($"{firewall.Name} cannot lead a program that is tied to an address of this computer back into the tunnel.");
    }

    private static void RemoveFrom(IFirewall firewall)
    {
        if (firewall.Works()) firewall.RemoveTunnelRules();
    }

    private static void TryAll(params IReadOnlyList<Action> parts)
    {
        var problems = new List<string>();
        foreach (var part in parts)
        {
            try
            {
                part();
            }
            catch (IOException error)
            {
                problems.Add(error.Message);
            }
        }

        if (problems.Count > 0) throw new IOException(string.Join(' ', problems));
    }
}
