namespace OnionHop.Tunnel.SingBox;

/// <summary>Where each connection goes. The first rule that fits decides, so the order is the meaning.</summary>
internal static class ConnectionRules
{
    private const string TakeOverQuestion = "hijack-dns";

    // They fit every program: turned around they fit what has no known one. sing-box says ":System Idle Process" for the process
    // 0, to which Windows gives a connection that its program has closed. ":System" is the kernel.
    private static IReadOnlyList<string> AnyProgram { get; } = ["^[^:]", "^:System$"];

    /// <summary>Tor carries neither of them.</summary>
    private static IReadOnlyList<string> UdpAndPing { get; } = ["udp", "icmp"];

    private static Rule AtHome { get; } = new() { IpIsPrivate = true };

    public static IReadOnlyList<Rule> Build(RoutingPlan plan, AppRules apps, SiteRules sites, TunnelSystem system) =>
    [
        // Only a safety net: the tunnel program takes these questions before it reads the rules.
        new Rule { IpCidr = MadeUpAddresses.TunnelRanges, Port = [53], Action = TakeOverQuestion },
        // A program can still hold an address of an earlier start, which may belong to another site by now.
        new Rule { IpCidr = MadeUpAddresses.AllRanges }.Refused(),
        // Before the rule for OnionHop itself, which sends the check.
        new Rule { Domain = [plan.Check.Name], Port = [plan.Check.Port], Network = ["tcp"] }.To(Outbounds.TorForCheck),
        .. Engine(plan),
        // After Tor and its programs: relays, bridges and Snowflake's helpers also stand on port 53.
        new Rule { Port = [53], Action = TakeOverQuestion },
        .. apps.Blocked.Select(rule => rule.Refused()),
        // The router must not see names on the encrypted way either. A program then asks on port 53, which the tunnel takes.
        (AtHome with { Port = [853] }).Refused(),
        .. Onion(apps),
        // Its port on Windows is for nothing else, and what is not .onion would take the way of the program that asks.
        .. plan.OnionProxyPort is null ? Array.Empty<Rule>() : [new Rule { Inbound = [Inbounds.OnionPort] }.Refused()],
        .. Sites(sites),
        // After the ranges of the user, such as one printer in a closed home network or one blocked camera (#55).
        plan.AllowLocalNetwork ? AtHome.To(Outbounds.Direct) : AtHome.Refused(),
        .. apps.Allowed.SelectMany(way => way.Outbound == Outbounds.Direct
            ? (Rule[])[way.App.To(Outbounds.Direct)]
            : [(way.App with { Network = UdpAndPing }).Refused(), way.App.To(way.Outbound)]),
        .. plan.Default == TrafficPath.Tor ? RestThroughTor(plan) : RestDirect(system),
    ];

    /// <summary>Tor and the bridge programs, or they would wait for themselves (#80).</summary>
    private static IEnumerable<Rule> Engine(RoutingPlan plan)
    {
        var engine = new Rule { ProcessPath = plan.EnginePaths };
        yield return (engine with { Network = ["tcp"] }).To(Outbounds.Direct);

        // Questions on port 53 stay out of this, because the sender of a single packet can be guessed wrong.
        if (plan.EngineUdp) yield return (engine with { Network = ["udp"], PortRange = ["1024:"] }).To(Outbounds.Direct);
    }

    private static IEnumerable<Rule> Onion(AppRules apps)
    {
        var onion = new Rule { DomainSuffix = [".onion"] };
        return
        [
            (onion with { Network = UdpAndPing }).Refused(),
            .. apps.ThroughTor.Select(way => (way.App with { DomainSuffix = onion.DomainSuffix }).To(way.Outbound)),
            onion.To(Outbounds.Tor),
        ];
    }

    private static IEnumerable<Rule> Sites(SiteRules sites)
    {
        // A program with its own encrypted name lookup comes with a bare address. Then the first packet says the name.
        if (sites.ByName().Count > 0)
            yield return new Rule { IpCidr = ["0.0.0.0/0", "::/0"], Network = ["tcp"], Port = [80, 443], Action = "sniff", Sniffer = ["tls", "http"], Timeout = "300ms" };

        // No rule looks up an address here: NameRules did that when the program asked for the name.
        foreach (var group in (Func<TrafficPath?, IReadOnlyList<Rule>>[])[sites.ByName, sites.ByAddress])
        {
            foreach (var rule in group(TrafficPath.Blocked)) yield return rule.Refused();
            foreach (var rule in group(TrafficPath.Direct)) yield return rule.To(Outbounds.Direct);
        }
    }

    private static IEnumerable<Rule> RestThroughTor(RoutingPlan plan) =>
    [
        // Tor itself was let out by its path above. This is for the moment when the sender cannot be told (#80). After the
        // chosen programs, so that one of them which uses the same proxy stays inside Tor.
        .. plan.AlwaysDirect.Select(server => new Rule { IpCidr = [server.Address.ToString()], Network = ["tcp"], Port = [server.Port] }.To(Outbounds.Direct)),
        new Rule { Network = UdpAndPing }.Refused(),
    ];

    private static IEnumerable<Rule> RestDirect(TunnelSystem system)
    {
        // Packets of the Linux kernel itself have no program, such as those of WireGuard, but they have an owner.
        if (system == TunnelSystem.Linux) yield return new Rule { Network = ["udp"], UserId = [0] }.To(Outbounds.Direct);

        // A program that hangs up at once is not found any more, and neither is its owner. It could be one that belongs into
        // Tor. Virtual machines and containers have no program either, so their connections are not refused.
        yield return WithoutProgram("udp").Refused();
        yield return WithoutProgram("tcp").To(Outbounds.Tor);
    }

    /// <summary>Made of two rules, because "invert" turns a whole one around.</summary>
    private static Rule WithoutProgram(string network) => new()
    {
        Type = "logical",
        Mode = "and",
        Rules = [new() { Network = [network] }, new() { ProcessPathRegex = AnyProgram, Invert = true }],
    };
}
