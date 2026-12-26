using System.Collections.Immutable;
using System.Text.Json;

namespace OnionHop.Tunnel.SingBox;

/// <summary>
/// Turns a plan into the configuration file of sing-box 1.14.9. Pure: the helper checks the plan before with
/// <see cref="PlanCheck"/>, writes the site lists and this file, and starts the program.
/// </summary>
public static class SingBoxConfig
{
    private const int SmallestPacketOfIpv6 = 1280;

    public static string Build(RoutingPlan plan, TunnelEnvironment environment)
    {
        plan = WithSmallNames(Possible(plan, environment.System));
        var apps = new AppRules(plan.Apps, environment);
        var sites = new SiteRules(plan.Sites);
        var file = new ConfigFile(
            // These lines can hold sites. The app cleans them before it shows or saves one.
            new LogPart("info", Timestamp: true),
            // The list inside the tunnel program, not the one of the computer. A state or a company can have added itself there,
            // and Windows loads what is missing from the internet while the question waits.
            new CertificatePart("mozilla"),
            NameRules.Build(plan, apps, sites, environment.System),
            Inbounds.Build(plan, environment),
            Outbounds.Build(plan),
            Route(plan, environment, apps, sites),
            NeedsTorReady(plan) ? new(new(environment.TorReady.Address, environment.TorReady.Secret, TorReadySwitch.Waiting)) : null);
        return JsonSerializer.Serialize(file, ConfigJson.Default.ConfigFile);
    }

    /// <summary>
    /// Only a rule for a country or a range needs the real address of a site, and so an answer through Tor. Without one the
    /// running program has no <see cref="TorReadySwitch"/>.
    /// </summary>
    public static bool NeedsTorReady(RoutingPlan plan) => new SiteRules(plan.Sites).ByAddress().Count > 0;

    /// <summary>
    /// Without what the system does not have. An adapter with packets below 1280 bytes gets no IPv6 address, and the tunnel
    /// program would end at once. Without that address the tunnel still closes IPv6 for all programs.
    /// </summary>
    private static RoutingPlan Possible(RoutingPlan plan, TunnelSystem system) => plan with
    {
        OnionProxyPort = system == TunnelSystem.Windows ? plan.OnionProxyPort : null,
        Options = plan.Options with { Ipv6 = plan.Options.Ipv6 && plan.Options.PacketSize is not < SmallestPacketOfIpv6 },
    };

    /// <summary>The tunnel program makes a name small before it looks for a rule, but not the name in the rule.</summary>
    private static RoutingPlan WithSmallNames(RoutingPlan plan) => plan with
    {
        Check = plan.Check with { Name = plan.Check.Name.ToLowerInvariant() },
        Names = plan.Names with { HomeSuffixes = Small(plan.Names.HomeSuffixes), EngineNames = Small(plan.Names.EngineNames) },
        Sites = [.. plan.Sites.Select(site => site.Kind == SiteKind.Domain ? site with { Value = site.Value.ToLowerInvariant() } : site)],
    };

    private static ImmutableArray<string> Small(ImmutableArray<string> names) => [.. names.Select(name => name.ToLowerInvariant())];

    private static RoutePart Route(RoutingPlan plan, TunnelEnvironment environment, AppRules apps, SiteRules sites) => new(
        // The program's own connections leave through the adapter with the way to the internet, never through the tunnel.
        AutoDetectInterface: true,
        FindProcess: true,
        // For sites that go out directly, so that they also load while Tor stalls (#92).
        new Resolver(NameRules.Network),
        environment.System == TunnelSystem.Linux ? environment.Mark : null,
        ConnectionRules.Build(plan, apps, sites, environment.System),
        plan.Default == TrafficPath.Tor ? Outbounds.Tor : Outbounds.Direct,
        sites.Lists.Count == 0 ? null : [.. sites.Lists.Select(name => new ListPart("local", name, "binary", environment.ListFile(name)))]);
}
