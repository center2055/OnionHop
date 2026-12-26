using System.Collections.Immutable;
using System.Net;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Tunnel;

public sealed class PlanCheckTests
{
    private static readonly RoutingPlan Good = Plans.Full;

    [Fact]
    public void A_plan_with_one_of_everything_passes() => Assert.Null(PlanCheck.Check(Good));

    [Theory]
    [InlineData("192.0.2.1:9050")]
    [InlineData("127.0.0.1:80")]
    [InlineData("0.0.0.0:9050")]
    public void Tor_is_on_this_computer_and_on_a_port_for_programs(string address) =>
        Refused(PlanProblem.TorSocks, Good with { TorSocks = IPEndPoint.Parse(address) });

    [Theory]
    [InlineData(1023)]
    [InlineData(65536)]
    [InlineData(-9081)]
    [InlineData(9050)]
    public void The_port_for_onion_names_is_free_for_programs_and_not_the_one_of_tor(int port) =>
        Refused(PlanProblem.OnionProxyPort, Good with { OnionProxyPort = port });

    [Fact]
    public void A_plan_without_a_port_for_onion_names_is_fine() => Assert.Null(PlanCheck.Check(Good with { OnionProxyPort = null }));

    [Fact]
    public void Blocked_is_no_default() => Refused(PlanProblem.DefaultPath, Good with { Default = TrafficPath.Blocked });

    [Fact]
    public void Programs_and_sites_count_together()
    {
        var full = Good with { Apps = Copies(Good.Apps[0], 150), Sites = Copies(Good.Sites[0], 50) };

        Assert.Null(PlanCheck.Check(full));
        Refused(PlanProblem.TooManyEntries, full with { Sites = Copies(Good.Sites[0], 51) });
        Refused(PlanProblem.TooManyEntries, Good with { AlwaysDirect = Copies(Good.AlwaysDirect[0], 201) });
        Refused(PlanProblem.TooManyEntries, Good with { EnginePaths = Copies("/opt/tor", 201) });
        Refused(PlanProblem.TooManyEntries, Good with { Names = Good.Names with { EngineNames = Copies("a.example", 201) } });
        Refused(PlanProblem.TooManyEntries, Good with { Names = Good.Names with { HomeSuffixes = Copies("a.example", 201) } });
        Refused(PlanProblem.TooManyEntries, WithLists([.. Copies(new SiteList("geoip-xx", new byte[1]), 201)]));
    }

    [Theory]
    [InlineData("tor.exe")]
    [InlineData("")]
    [InlineData("C:tor.exe")]
    [InlineData("/opt/tor\n")]
    [InlineData("/opt/other/../tor")]
    [InlineData(@"C:\Tor\.\tor.exe")]
    [InlineData("/opt//tor")]
    [InlineData("/")]
    [InlineData(null)]
    public void Tor_and_the_bridge_programs_come_with_full_paths(string? path) =>
        Refused(PlanProblem.EnginePath, Good with { EnginePaths = [path!] });

    [Fact]
    public void Without_a_way_out_for_tor_there_is_no_plan() => Refused(PlanProblem.EnginePath, Good with { EnginePaths = [] });

    [Theory]
    [InlineData(MatchKind.ExactPath, "mail.exe")]
    [InlineData(MatchKind.AppFolder, "chat")]
    [InlineData(MatchKind.MacBundle, "/Applications/Mail")]
    [InlineData(MatchKind.StorePackage, "Some.App")]
    [InlineData(MatchKind.StorePackage, "Some.App_0123456789ab")]
    [InlineData(MatchKind.StorePackage, "Some.App_1.0_0123456789abc")]
    [InlineData(MatchKind.StorePackage, "Some.App_0123456789a*c")]
    [InlineData(MatchKind.StorePackage, "Some App_0123456789abc")]
    [InlineData(MatchKind.StorePackage, "_0123456789abc")]
    [InlineData(MatchKind.Snap, "Firefox")]
    [InlineData(MatchKind.Snap, "fire/fox")]
    [InlineData(MatchKind.Snap, "fire.*")]
    [InlineData(MatchKind.Snap, "firefox_")]
    [InlineData(MatchKind.Snap, "fire_fox_two")]
    [InlineData(MatchKind.Snap, "")]
    [InlineData(MatchKind.Name, "/opt/mail")]
    [InlineData(MatchKind.Name, @"..\mail.exe")]
    [InlineData(MatchKind.Name, "")]
    [InlineData((MatchKind)9, "mail")]
    public void A_program_is_named_as_its_kind_says(MatchKind kind, string value) =>
        Refused(PlanProblem.App, Good with { Apps = [new(new(kind, value), TrafficPath.Tor, null)] });

    [Fact]
    public void Text_has_at_most_512_characters()
    {
        RoutingPlan With(int length) => Good with { Apps = [new(new(MatchKind.Name, new string('a', length)), TrafficPath.Tor, null)] };

        Assert.Null(PlanCheck.Check(With(512)));
        Refused(PlanProblem.App, With(513));
    }

    [Fact]
    public void Names_of_packages_and_snaps_have_the_length_that_the_stores_allow()
    {
        RoutingPlan With(MatchKind kind, string value) => Good with { Apps = [new(new(kind, value), TrafficPath.Tor, null)] };

        Assert.Null(PlanCheck.Check(With(MatchKind.StorePackage, new string('a', 50) + "_0123456789abc")));
        Refused(PlanProblem.App, With(MatchKind.StorePackage, new string('a', 51) + "_0123456789abc"));
        Assert.Null(PlanCheck.Check(With(MatchKind.Snap, new string('a', 51))));
        Refused(PlanProblem.App, With(MatchKind.Snap, new string('a', 52)));
    }

    [Theory]
    [InlineData(TrafficPath.Tor, "")]
    [InlineData(TrafficPath.Tor, "a:b")]
    [InlineData(TrafficPath.Direct, "a1B2")]
    public void Only_tor_programs_have_a_login_of_letters_and_digits(TrafficPath path, string token) =>
        Refused(PlanProblem.RouteToken, Good with { Apps = [new(new(MatchKind.Name, "mail"), path, token)] });

    [Theory]
    [InlineData(SiteKind.Domain, "bücher.example")]
    [InlineData(SiteKind.Domain, "https://site.example")]
    [InlineData(SiteKind.Domain, ".example")]
    [InlineData(SiteKind.Domain, "")]
    [InlineData(SiteKind.AddressRange, "site.example")]
    [InlineData(SiteKind.AddressRange, "192.0.2.0/33")]
    [InlineData(SiteKind.AddressRange, "192.0.2.0/-1")]
    [InlineData(SiteKind.AddressRange, "192.0.2/24")]
    [InlineData(SiteKind.AddressRange, "192.0.02.1")]
    [InlineData(SiteKind.AddressRange, "2001:db8::/129")]
    [InlineData(SiteKind.AddressRange, "192.0.2.0/024")]
    [InlineData(SiteKind.AddressRange, "[2001:db8::]/32")]
    [InlineData(SiteKind.AddressRange, "[2001:db8::1]:80")]
    [InlineData(SiteKind.AddressRange, "fe80::1%3")]
    [InlineData(SiteKind.Country, "xxx")]
    [InlineData(SiteKind.Country, "x1")]
    [InlineData(SiteKind.Category, "../secret")]
    public void A_site_is_written_as_its_kind_says(SiteKind kind, string value) =>
        Refused(PlanProblem.Site, Good with { Sites = [new(kind, value, TrafficPath.Direct, [])] });

    [Fact]
    public void No_plan_can_promise_a_site_through_tor() =>
        Refused(PlanProblem.Site, Good with { Sites = [new(SiteKind.Domain, "site.example", TrafficPath.Tor, [])] });

    [Theory]
    [InlineData("192.0.2.7")]
    [InlineData("192.0.2.7/24")]
    [InlineData("2001:DB8::/32")]
    [InlineData("0.0.0.0/0")]
    public void Addresses_and_ranges_of_both_kinds_are_fine(string range) =>
        Assert.Null(PlanCheck.Check(Good with { Sites = [new(SiteKind.AddressRange, range, TrafficPath.Direct, [])] }));

    [Fact]
    public void Only_countries_and_categories_have_lists() =>
        Refused(PlanProblem.Site, Good with { Sites = [new(SiteKind.Domain, "site.example", TrafficPath.Direct, [new("geoip-xx", new byte[1])])] });

    [Theory]
    [InlineData("../../evil")]
    [InlineData("geoip.srs")]
    [InlineData("")]
    public void The_name_of_a_list_can_be_a_file_name(string name) => Refused(PlanProblem.SiteList, WithLists(new SiteList(name, new byte[1])));

    [Fact]
    public void A_list_has_content_of_at_most_one_megabyte()
    {
        Assert.Null(PlanCheck.Check(WithLists(new SiteList("geoip-xx", new byte[SiteList.MaxBytes]))));
        Refused(PlanProblem.SiteList, WithLists(new SiteList("geoip-xx", default)));
        Refused(PlanProblem.SiteListTooLarge, WithLists(new SiteList("geoip-xx", new byte[SiteList.MaxBytes + 1])));
    }

    [Fact]
    public void All_lists_together_have_a_limit_too()
    {
        var large = new SiteList("geoip-xx", new byte[SiteList.MaxBytes]);

        Assert.Null(PlanCheck.Check(WithLists([.. Copies(large, 8)])));
        Refused(PlanProblem.SiteListTooLarge, WithLists([.. Copies(large, 9)]));
    }

    [Theory]
    [InlineData("127.0.0.53:53")]
    [InlineData("0.0.0.0:53")]
    [InlineData("[::]:53")]
    [InlineData("192.0.2.53:0")]
    public void The_dns_server_behind_tor_can_be_reached_there(string server) =>
        Refused(PlanProblem.Dns, Good with { Names = Good.Names with { DnsThroughTor = IPEndPoint.Parse(server) } });

    [Fact]
    public void Names_are_written_as_they_go_over_the_wire()
    {
        Refused(PlanProblem.Name, Good with { Names = Good.Names with { HomeSuffixes = [".corp"] } });
        Refused(PlanProblem.Name, Good with { Names = Good.Names with { EngineNames = ["front example"] } });
    }

    [Theory]
    [InlineData("check example", 443, "c4D5")]
    [InlineData("check.example", 0, "c4D5")]
    [InlineData("check.example", 65536, "c4D5")]
    [InlineData("check.example", 443, "")]
    [InlineData("check.example", 443, "a1B2")]
    public void The_tunnel_check_has_a_site_and_a_login_that_no_program_has(string name, int port, string token) =>
        Refused(PlanProblem.TunnelCheck, Good with { Check = new(name, port, token) });

    [Fact]
    public void There_are_seven_ranges_of_made_up_addresses()
    {
        Assert.Null(PlanCheck.Check(Good with { FakeAddressEpoch = 6 }));
        Refused(PlanProblem.FakeAddressEpoch, Good with { FakeAddressEpoch = 7 });
    }

    [Theory]
    [InlineData(575)]
    [InlineData(9001)]
    public void The_packet_size_has_the_limits_of_3x(int size) =>
        Refused(PlanProblem.PacketSize, Good with { Options = Good.Options with { PacketSize = size } });

    [Fact]
    public void A_server_that_tor_needs_has_a_port() =>
        Refused(PlanProblem.DirectAddress, Good with { AlwaysDirect = [IPEndPoint.Parse("192.0.2.1:0")] });

    private static void Refused(PlanProblem problem, RoutingPlan plan) => Assert.Equal(problem, PlanCheck.Check(plan));

    private static RoutingPlan WithLists(params ImmutableArray<SiteList> lists) =>
        Good with { Sites = [new(SiteKind.Category, "ads", TrafficPath.Blocked, lists)] };

    private static ImmutableArray<T> Copies<T>(T item, int count) => [.. Enumerable.Repeat(item, count)];
}
