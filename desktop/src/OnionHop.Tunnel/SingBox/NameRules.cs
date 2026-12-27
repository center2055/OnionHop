namespace OnionHop.Tunnel.SingBox;

/// <summary>
/// What a program hears when it asks for a name. The first rule that fits decides. Almost every name gets a made-up address
/// at once, and the way is chosen when the program connects.
/// </summary>
internal static class NameRules
{
    public const string MadeUp = "fake";
    public const string ThroughTor = "through-tor";
    public const string Network = "network";

    /// <summary>In seconds. Programs forget a made-up address soon after the tunnel has gone.</summary>
    public const int Lifetime = 5;

    /// <summary>
    /// How long a program waits for the real address, before the site goes through Tor like all others. The first answer
    /// needs three round trips through Tor (connection, encryption, question), each later one only one. If the limit comes
    /// first, the tunnel program closes the connection and the next question begins anew. So a shorter limit would switch
    /// these rules off for good on a slow way. With a longer one every name waits longer behind a silent server, and after
    /// 5 seconds Linux asks a second time. Windows does so after 1 second, but still takes the first answer.
    /// </summary>
    private const string LongestWait = "4500ms";

    private static IReadOnlyList<string> Addresses { get; } = ["A", "AAAA"];

    private static Rule Empty { get; } = new() { Action = "predefined", Rcode = "NOERROR" };

    public static NamePart Build(RoutingPlan plan, AppRules apps, SiteRules sites, TunnelSystem system) =>
        new(Servers(plan, system), Rules(plan, apps, sites, system), ThroughTor);

    private static IReadOnlyList<NameServer> Servers(RoutingPlan plan, TunnelSystem system) =>
    [
        new("fakeip", MadeUp)
        {
            Inet4Range = MadeUpAddresses.Range4(plan.FakeAddressEpoch),
            Inet6Range = plan.Options.Ipv6 ? MadeUpAddresses.Range6(plan.FakeAddressEpoch) : null,
        },
        // Encrypted, and the certificate has to be the one of this address. An exit of Tor could else answer in place of the
        // server, with an address in a country that goes out directly, and the program would go there past Tor.
        new("https", ThroughTor)
        {
            Server = plan.Names.DnsThroughTor.Address.ToString(),
            ServerPort = plan.Names.DnsThroughTor.Port,
            Detour = Outbounds.TorForNames,
        },
        // Both follow a change of the network. On a Mac "local" would ask the system, and so the tunnel again.
        new(system == TunnelSystem.MacOS ? "dhcp" : "local", Network),
    ];

    private static IReadOnlyList<Rule> Rules(RoutingPlan plan, AppRules apps, SiteRules sites, TunnelSystem system)
    {
        // Windows also asks the servers of the other adapters after "does not exist", which takes 12 seconds. The others
        // need this answer to go on to the next ending.
        var unknown = system == TunnelSystem.Windows ? Empty : Empty with { Rcode = "NXDOMAIN" };
        return
        [
            // The strict route then closes IPv6 for every program, on Windows also to the printer next door.
            .. plan.Options.Ipv6 ? Array.Empty<Rule>() : [Answer(new Rule { QueryType = ["AAAA"] }, Empty)],
            Fake(new Rule { Domain = [plan.Check.Name] }),
            // Before everything that asks the network, whatever that calls its own ending: a name with .onion never leaves.
            Fake(new Rule { DomainSuffix = [".onion"] }),
            Answer(new Rule { DomainSuffix = [".onion"] }, unknown),
            // By this name browsers on Windows look for a proxy without being told to. Whoever answers in a strange network would
            // get all their traffic, past Tor.
            Answer(new Rule { DomainRegex = [@"^wpad(\.|$)"] }, unknown),
            // By name alone and never by program: the system asks for all programs.
            .. plan.Names.EngineNames.IsEmpty ? [] : Ask(new Rule { Domain = plan.Names.EngineNames }, Network, system),
            .. apps.Blocked.Select(rule => rule.Refused()),
            .. AtHome(new Rule { DomainRegex = HomeNames.Patterns(plan.Names.HomeSuffixes) }),
            // The system tries every name with the endings of the network behind it. The router must not see those.
            Answer(new Rule { DomainSuffix = HomeNames.Below(plan.Names.HomeSuffixes) }, unknown),
            .. AtHome(new Rule { DomainSuffix = HomeNames.Reverse }),
            // These answers can hold real addresses, and a browser would use them.
            Answer(new Rule { QueryType = ["HTTPS", "SVCB"] }, Empty),
            .. sites.ByAddress().Count > 0 ? ByAddress(sites) : [],
            Fake(new Rule()),
            // A leak on purpose.
            .. Ask(new Rule(), Network, system),
        ];

        // Nobody can reach a device in a closed home network, so nobody there has to hear its name.
        IEnumerable<Rule> AtHome(Rule names) => plan.AllowLocalNetwork ? Ask(names, Network, system) : [Answer(names, unknown)];
    }

    /// <summary>A country or a range can only be told by the real address of a site (#55, #68, #92).</summary>
    private static IEnumerable<Rule> ByAddress(SiteRules sites)
    {
        var ipv4 = new Rule { QueryType = ["A"] };
        return
        [
            // What is decided by its name keeps a made-up address, or the name is lost for its rule.
            .. sites.ByName().Select(Fake),
            // Only the IPv4 address decides, so that one site cannot go two ways.
            Answer(new Rule { QueryType = ["AAAA"] }, Empty),
            // Only while Tor can answer. Otherwise every program would wait for every name.
            ipv4 with { ClashMode = TorReadySwitch.Ready, Action = "evaluate", Server = ThroughTor, Timeout = LongestWait },
            .. sites.ByAddress().Select(rule => rule with { QueryType = ipv4.QueryType, MatchResponse = true, Action = "respond" }),
        ];
    }

    private static Rule Fake(Rule names) => names with { QueryType = Addresses, Action = "route", Server = MadeUp, RewriteTtl = Lifetime };

    private static Rule Answer(Rule names, Rule answer) => names with { Action = answer.Action, Rcode = answer.Rcode };

    /// <summary>
    /// A server that does not answer becomes a clear "failed". The tunnel program itself would say nothing at all then, and the
    /// program that has asked would wait. Windows: "does not exist" becomes an empty answer, for the reason above.
    /// </summary>
    private static IEnumerable<Rule> Ask(Rule names, string server, TunnelSystem system)
    {
        var unknown = names with { MatchResponse = true, ResponseRcode = "NXDOMAIN" };
        return
        [
            names with { Action = "evaluate", Server = server },
            names with { MatchResponse = true, ResponseRcode = "NOERROR", Action = "respond" },
            system == TunnelSystem.Windows ? Answer(unknown, Empty) : unknown with { Action = "respond" },
            Answer(names, Empty with { Rcode = "SERVFAIL" }),
        ];
    }
}
