using System.Globalization;
using System.Net;
using System.Text.Json;
using OnionHop.Tunnel;
using OnionHop.Tunnel.SingBox;

namespace OnionHop.Tests.Tunnel;

/// <summary>What the stored files show but do not explain. The rules themselves are in <see cref="RuleOrderTests"/>.</summary>
public sealed class SingBoxConfigTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public void A_made_up_address_never_means_another_site_after_the_next_starts()
    {
        var ranges = Enumerable.Range(0, PlanCheck.FakeAddressEpochs).Select(epoch =>
        {
            var fake = Built(plan => plan with { FakeAddressEpoch = (byte)epoch }).GetProperty("dns").GetProperty("servers")[0];
            return (Four: IPNetwork.Parse(fake.GetProperty("inet4_range").GetString()!), Six: IPNetwork.Parse(fake.GetProperty("inet6_range").GetString()!));
        }).ToList();

        // The tunnel's own address is none of them, and rule 2 knows them all.
        Assert.All(ranges, range => Assert.Single(ranges, other => other.Four.Contains(range.Four.BaseAddress)));
        Assert.All(ranges, range => Assert.Single(ranges, other => other.Six.Contains(range.Six.BaseAddress)));
        Assert.DoesNotContain(ranges, range => range.Four.Contains(IPAddress.Parse("198.19.255.1")));
        var refused = Built(plan => plan).GetProperty("route").GetProperty("rules")[1].GetProperty("ip_cidr");
        Assert.All(ranges, range => Assert.True(IPNetwork.Parse(refused[0].GetString()!).Contains(range.Four.BaseAddress) && IPNetwork.Parse(refused[1].GetString()!).Contains(range.Six.BaseAddress)));
    }

    [Fact]
    public void A_made_up_address_is_forgotten_seconds_after_the_stop()
    {
        var fakes = Built(plan => plan).GetProperty("dns").GetProperty("rules").EnumerateArray().Where(rule => rule.TryGetProperty("server", out var server) && server.GetString() == "fake").ToList();

        Assert.NotEmpty(fakes);
        Assert.All(fakes, rule => Assert.Equal(5, rule.GetProperty("rewrite_ttl").GetInt32()));
    }

    /// <summary>
    /// Some computers refuse the tunnel an IPv6 address (#81), and all of them if its packets are smaller than IPv6 allows.
    /// Then no program may hear of one.
    /// </summary>
    [Theory]
    [InlineData(false, null)]
    [InlineData(true, 1279)]
    public void Without_ipv6_there_is_none_anywhere(bool wanted, int? packetSize)
    {
        var config = Built(plan => plan with { Options = plan.Options with { Ipv6 = wanted, PacketSize = packetSize } });
        var tunnel = config.GetProperty("inbounds")[0];

        Assert.DoesNotContain(':', tunnel.GetProperty("address").GetRawText());
        Assert.False(config.GetProperty("dns").GetProperty("servers")[0].TryGetProperty("inet6_range", out _));
        var walk = new RuleWalk(config.GetRawText(), new Outside(new Dictionary<string, string>(), new Dictionary<string, string[]>()));
        Assert.Equal(["empty", "empty", "empty"], ((string[])["site.example", "printer.lan", "check.example"]).Select(name => walk.Ask(null, name, "AAAA")));
        Assert.Equal("fake", walk.Ask(null, "site.example"));
    }

    /// <summary>Other computers than Windows need the choice (#31), most of all where ufw drops what the system stack takes (#97).</summary>
    [Theory]
    [InlineData(TunnelSystem.Windows, null, "gvisor")]
    [InlineData(TunnelSystem.Windows, StackKind.Mixed, "gvisor")]
    [InlineData(TunnelSystem.Windows, StackKind.System, "gvisor")]
    [InlineData(TunnelSystem.Linux, null, "gvisor")]
    [InlineData(TunnelSystem.Linux, StackKind.System, "system")]
    [InlineData(TunnelSystem.Linux, StackKind.Mixed, "mixed")]
    [InlineData(TunnelSystem.MacOS, null, "system")]
    [InlineData(TunnelSystem.MacOS, StackKind.Gvisor, "gvisor")]
    public void The_stack_can_be_chosen_but_not_on_windows(TunnelSystem system, StackKind? chosen, string expected) =>
        Assert.Equal(expected, Built(plan => plan with { Options = plan.Options with { Stack = chosen } }, system).GetProperty("inbounds")[0].GetProperty("stack").GetString());

    [Theory]
    [InlineData(null)]
    [InlineData(1280)]
    public void The_packet_size_is_only_set_when_somebody_chose_one(int? size)
    {
        var tunnel = Built(plan => plan with { Options = plan.Options with { PacketSize = size } }).GetProperty("inbounds")[0];

        Assert.Equal(size, tunnel.TryGetProperty("mtu", out var written) ? written.GetInt32() : null);
        Assert.Equal(2, tunnel.GetProperty("address").GetArrayLength());
    }

    [Theory]
    [InlineData(TunnelSystem.Windows)]
    [InlineData(TunnelSystem.Linux)]
    [InlineData(TunnelSystem.MacOS)]
    public void Nobody_can_choose_that_programs_get_past_the_tunnel(TunnelSystem system) =>
        Assert.True(Built(plan => plan, system).GetProperty("inbounds")[0].GetProperty("strict_route").GetBoolean());

    /// <summary>What no route holds goes past the tunnel.</summary>
    [Fact]
    public void The_quarters_on_windows_leave_no_gap()
    {
        var quarters = Built(plan => plan, TunnelSystem.Windows).GetProperty("inbounds")[0].GetProperty("route_address").EnumerateArray().Select(range => IPNetwork.Parse(range.GetString()!)).ToList();
        string[] edges = ["0.0.0.1", "63.255.255.255", "64.0.0.0", "127.255.255.255", "128.0.0.0", "191.255.255.255", "192.0.0.0", "255.255.255.255", "::1", "3fff::", "4000::", "7fff::", "8000::", "bfff::", "c000::", "ffff::"];

        Assert.All(edges, edge => Assert.Single(quarters, quarter => quarter.Contains(IPAddress.Parse(edge))));
        Assert.All(quarters, quarter => Assert.Equal(2, quarter.PrefixLength));
    }

    /// <summary>Else this server would see the address of everybody who asks for a site.</summary>
    [Fact]
    public void The_server_behind_tor_is_asked_through_tor()
    {
        var config = Built(plan => plan);
        var server = config.GetProperty("dns").GetProperty("servers").EnumerateArray().Single(entry => entry.GetProperty("tag").GetString() == "through-tor");
        var way = config.GetProperty("outbounds").EnumerateArray().Single(entry => entry.GetProperty("tag").GetString() == server.GetProperty("detour").GetString());

        Assert.Equal(("https", "socks", 9050), (server.GetProperty("type").GetString(), way.GetProperty("type").GetString(), way.GetProperty("server_port").GetInt32()));
    }

    /// <summary>
    /// The tunnel program checks the certificate against "server" unless a field "tls" says something else. That it does so
    /// is tried with the real program (ci/tunnel-lab.py).
    /// </summary>
    [Theory]
    [InlineData("192.0.2.53:443", "192.0.2.53")]
    [InlineData("[2001:db8::53]:443", "2001:db8::53")]
    public void The_server_behind_tor_has_to_show_the_certificate_of_its_address(string address, string expected)
    {
        var config = Built(plan => plan with { Names = plan.Names with { DnsThroughTor = IPEndPoint.Parse(address) } });
        var server = config.GetProperty("dns").GetProperty("servers").EnumerateArray().Single(entry => entry.GetProperty("tag").GetString() == "through-tor");

        Assert.Equal((expected, 443), (server.GetProperty("server").GetString(), server.GetProperty("server_port").GetInt32()));
        Assert.Equal(["type", "tag", "server", "server_port", "detour"], server.EnumerateObject().Select(field => field.Name));
        Assert.Equal("mozilla", config.GetProperty("certificate").GetProperty("store").GetString());
    }

    /// <summary>Linux programs ask again after 5 seconds, and some give up. Three round trips through a slow Tor have to fit.</summary>
    [Fact]
    public void The_wait_for_a_real_address_ends_before_programs_ask_again()
    {
        var rules = Built(plan => plan with { Sites = [new(SiteKind.AddressRange, "203.0.113.0/24", TrafficPath.Direct, [])] }).GetProperty("dns").GetProperty("rules");
        var wait = Assert.Single(rules.EnumerateArray(), rule => rule.TryGetProperty("timeout", out _)).GetProperty("timeout").GetString()!;

        Assert.EndsWith("ms", wait, StringComparison.Ordinal);
        Assert.InRange(int.Parse(wait[..^2], CultureInfo.InvariantCulture), 3 * 1300, 4900);
    }

    [Fact]
    public void The_port_for_onion_names_exists_only_on_windows_and_only_on_this_computer()
    {
        static RoutingPlan WithPort(RoutingPlan plan) => plan with { OnionProxyPort = 9081 };

        var port = Built(WithPort, TunnelSystem.Windows).GetProperty("inbounds")[1];
        Assert.Equal(("127.0.0.1", 9081), (port.GetProperty("listen").GetString(), port.GetProperty("listen_port").GetInt32()));
        Assert.Equal(1, Built(WithPort).GetProperty("inbounds").GetArrayLength());
        Assert.Equal(1, Built(plan => plan, TunnelSystem.Windows).GetProperty("inbounds").GetArrayLength());
    }

    [Fact]
    public void Every_program_with_a_login_has_circuits_of_its_own()
    {
        AppRoute App(string name, string? token) => new(new(MatchKind.Name, name), TrafficPath.Tor, token);
        var config = Built(plan => plan with { Apps = [App("a", "t1"), App("b", null), App("c", "t2"), App("d", "t1")] });

        var logins = config.GetProperty("outbounds").EnumerateArray().Where(way => way.TryGetProperty("password", out _))
            .ToDictionary(way => way.GetProperty("tag").GetString()!, way => way.GetProperty("password").GetString());
        Assert.Equal(new Dictionary<string, string?> { ["tor-names"] = "tunnel-names", ["tor-check"] = "c4D5", ["tor-app1"] = "t1", ["tor-app2"] = "t2" }, logins);
        var walk = new RuleWalk(config.GetRawText(), new Outside(new Dictionary<string, string>(), new Dictionary<string, string[]>()));
        Assert.Equal(["Tor, login t1", "Tor", "Tor, login t2", "Tor, login t1"], ((string[])["a", "b", "c", "d"]).Select(name => walk.Connect($"/usr/bin/{name}", "192.0.2.1", "tcp", 443)));
    }

    [Fact]
    public void Each_of_200_programs_goes_its_own_way()
    {
        AppRoute[] apps = [.. Enumerable.Range(0, PlanCheck.MaxEntries).Select(number => new AppRoute(new(MatchKind.Name, $"app{number}"), TrafficPath.Tor, $"t{number}"))];
        var plan = TunnelCases.WholeComputer(TunnelSystem.Linux) with { Apps = [.. apps] };
        Assert.Null(PlanCheck.Check(plan));
        var walk = new RuleWalk(SingBoxConfig.Build(plan, TunnelCases.Environment(TunnelSystem.Linux)), new Outside(new Dictionary<string, string>(), new Dictionary<string, string[]>()));

        Assert.All(apps, app => Assert.Equal($"Tor, login {app.RouteToken}", walk.Connect($"/usr/bin/{app.Matcher.Value}", "192.0.2.1", "tcp", 443)));
    }

    /// <summary>The words that name a way out stand in the log, and whoever knows a login can join its circuits.</summary>
    [Fact]
    public void A_login_stands_only_in_the_field_for_the_password()
    {
        var (plan, environment) = TunnelCases.All["some-apps.linux"];
        var text = SingBoxConfig.Build(plan, environment);

        Assert.Equal(1, text.Split("a1B2").Length - 1);
        Assert.Contains("\"password\":\"a1B2\"", text, StringComparison.Ordinal);
    }

    /// <summary>The tunnel program makes a name small before it looks for a rule, but not the name in the rule.</summary>
    [Fact]
    public void Names_in_the_plan_count_in_any_case()
    {
        var config = Built(plan => plan with
        {
            Sites = [new(SiteKind.Domain, "Bank.Example", TrafficPath.Direct, [])],
            Names = plan.Names with { HomeSuffixes = ["Corp.Example"], EngineNames = ["Front.Example"] },
            Check = plan.Check with { Name = "Check.Example" },
        });
        var walk = new RuleWalk(config.GetRawText(), new Outside(new Dictionary<string, string>(), new Dictionary<string, string[]>()));

        Assert.Equal("direct", walk.Connect(null, "bank.example", "tcp", 443));
        Assert.Equal("Tor, login c4D5", walk.Connect(null, "check.example", "tcp", 443));
        Assert.Equal(["network", "network"], ((string[])["printer.corp.example", "front.example"]).Select(name => walk.Ask(null, name)));
    }

    /// <summary>Asked through Tor in the end, or by the network, but never by a server that is not in the file (3.8).</summary>
    [Fact]
    public void Every_rule_points_to_something_that_exists()
    {
        foreach (var (name, (plan, environment)) in TunnelCases.All)
        {
            var config = JsonDocument.Parse(SingBoxConfig.Build(plan, environment)).RootElement;
            string[] Tags(JsonElement list) => [.. list.EnumerateArray().Select(entry => entry.GetProperty("tag").GetString()!)];
            var servers = Tags(config.GetProperty("dns").GetProperty("servers"));
            var ways = Tags(config.GetProperty("outbounds"));
            var lists = config.GetProperty("route").TryGetProperty("rule_set", out var sets) ? Tags(sets) : [];
            var rules = config.GetProperty("route").GetProperty("rules").EnumerateArray().Concat(config.GetProperty("dns").GetProperty("rules").EnumerateArray()).ToList();

            string[] All(string field) => [.. rules.Where(rule => rule.TryGetProperty(field, out _)).SelectMany(rule => rule.GetProperty(field) is { ValueKind: JsonValueKind.Array } many ? many.EnumerateArray().Select(one => one.GetString()!) : [rule.GetProperty(field).GetString()!])];
            Assert.True(All("server").Append(config.GetProperty("dns").GetProperty("final").GetString()!).All(servers.Contains), name);
            Assert.True(All("outbound").Append(config.GetProperty("route").GetProperty("final").GetString()!).All(ways.Contains), name);
            Assert.Equal(lists.Order(), All("rule_set").Distinct().Order());
        }
    }

    /// <summary>A country works although names get made-up addresses, by an answer through Tor (#55, #68, #92). Nothing else needs it.</summary>
    [Fact]
    public void Only_a_country_or_a_range_needs_to_hear_that_tor_is_ready()
    {
        string[] with = [.. TunnelCases.All.Where(item => JsonDocument.Parse(SingBoxConfig.Build(item.Value.Plan, item.Value.Environment)).RootElement.TryGetProperty("experimental", out _)).Select(item => item.Key)];

        Assert.Equal(["country", "everything", "everything-some-apps", "home-closed", "range"], with.Select(name => name.Split('.')[0]).Distinct().Order());
        Assert.Equal(with, TunnelCases.All.Where(item => SingBoxConfig.NeedsTorReady(item.Value.Plan)).Select(item => item.Key));
    }

    [Theory]
    [InlineData(true, """{"mode":"ready"}""")]
    [InlineData(false, """{"mode":"waiting"}""")]
    public async Task The_running_tunnel_hears_that_tor_is_ready(bool ready, string body)
    {
        var tor = new TorReadySwitch(19090, "secret-of-this-start");
        using var request = tor.Request(ready);

        Assert.Equal(("PATCH", "http://127.0.0.1:19090/configs"), (request.Method.Method, request.RequestUri!.ToString()));
        Assert.Equal("Bearer secret-of-this-start", request.Headers.Authorization!.ToString());
        Assert.Equal(body, await request.Content!.ReadAsStringAsync(Cancel));
        Assert.DoesNotContain("secret", tor.ToString(), StringComparison.Ordinal);
    }

    private static JsonElement Built(Func<RoutingPlan, RoutingPlan> change, TunnelSystem system = TunnelSystem.Linux) =>
        JsonDocument.Parse(SingBoxConfig.Build(change(TunnelCases.WholeComputer(system)), TunnelCases.Environment(system))).RootElement;
}
