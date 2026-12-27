using System.Net;
using OnionHop.Core.Bridges;

namespace OnionHop.Tests.Bridges;

public sealed class BridgeValidatorTests
{
    private static readonly SharedCases Cases = SharedCases.All;

    public static TheoryData<int> LineNumbers => SharedCases.Numbers(Cases.Lines.Length, atLeast: 107);

    public static TheoryData<string, int> Lists => new() { { "builtin", 16 }, { "obfs4", 60 }, { "webtunnel", 60 }, { "vanilla", 60 } };

    [Theory]
    [MemberData(nameof(LineNumbers))]
    public void Reads_a_line_as_the_Android_app_does(int number)
    {
        var wanted = Cases.Lines[number];

        var check = BridgeValidator.Check(wanted.Line, lineNumber: 7);

        if (wanted.Problem is { } problem)
        {
            var refused = Assert.IsType<BridgeCheck.Invalid>(check);
            Assert.Equal((wanted.Why, problem, 7), (wanted.Why, refused.Problem, refused.LineNumber));
            return;
        }

        var line = Assert.IsType<BridgeCheck.Valid>(check).Line;
        Assert.Equal(
            (wanted.Raw, wanted.Transport, wanted.Host, wanted.Port, wanted.Fingerprint),
            (line.Raw, line.Transport.TorName() ?? "vanilla", line.Host, line.Port, line.Fingerprint));
        Assert.Equal(line, Sample.Line(line.Raw)); // What was written is read in the same way.
    }

    /// <summary>One bad line would stop Tor for everybody.</summary>
    [Theory]
    [MemberData(nameof(Lists))]
    public void Every_line_that_comes_with_the_program_is_valid(string name, int count)
    {
        var texts = Data.Read($"bridges/{name}.txt").Split('\n').Where(line => line.Length > 0 && line[0] != '#').ToList();

        Assert.Equal(count, texts.Count);
        Assert.All(texts, text => Assert.Equal(text, Sample.Line(text).Raw));
    }

    [Fact]
    public void Reads_the_same_addresses_as_the_Android_app()
    {
        Assert.All(Cases.Endpoints.Good, good => Assert.Equal(new Endpoint(good.Host, good.Port), Endpoint.Parse(good.Text)));
        Assert.All(Cases.Endpoints.Damaged, text => Assert.Null(Endpoint.Parse(text)));
    }

    [Fact]
    public void A_test_never_contacts_the_network_at_home()
    {
        Assert.All(Cases.Addresses.MayBeProbed, text => Assert.True(PublicInternet.Holds(IPAddress.Parse(text)), text));
        Assert.All(Cases.Addresses.MustNotBeProbed, text => Assert.False(PublicInternet.Holds(IPAddress.Parse(text)), text));
    }

    /// <summary>In a network with addresses of the newer kind only, the router takes the end of such an address as one of the older kind.</summary>
    [Theory]
    [InlineData("64:ff9b::192.168.1.1", false)]
    [InlineData("64:ff9b::10.0.0.1", false)]
    [InlineData("64:ff9b::127.0.0.1", false)]
    [InlineData("64:ff9b::198.18.0.1", false)]
    [InlineData("64:ff9b::8.8.8.8", true)]
    [InlineData("64:ff9b:1::8.8.8.8", false)]
    [InlineData("::192.168.1.1", false)]
    [InlineData("::ffff:192.168.1.1", false)]
    [InlineData("::ffff:8.8.8.8", true)]
    [InlineData("192.0.0.1", false)]
    [InlineData("fec0::1", false)]
    [InlineData("224.0.0.1", false)]
    [InlineData("255.255.255.255", false)]
    public void An_address_at_home_inside_of_another_one_is_found(string address, bool isPublic) =>
        Assert.Equal(isPublic, PublicInternet.Holds(IPAddress.Parse(address)));

    [Fact]
    public void Counts_the_settings_as_Tor_does() => // (#93)
        Assert.All(Cases.ArgumentBytes, wanted => Assert.Equal(wanted.Bytes, BridgeArguments.Bytes(wanted.Arguments)));

    [Fact]
    public void A_line_with_too_many_settings_is_refused_and_the_others_stay() // (#93)
    {
        var fronts = string.Join(',', Enumerable.Range(1, 60).Select(i => $"front{i}.example"));
        var tooLong = $"snowflake 192.0.2.3:80 {Sample.Fingerprint} url=https://broker.example/ fronts={fronts}";

        var checks = BridgeText.Read($"{Sample.Obfs4()}\n{tooLong}\n{Sample.WebTunnel()}");

        Assert.Equal(
            [new BridgeCheck.Valid(Sample.Line(Sample.Obfs4())), new BridgeCheck.Invalid(2, BridgeProblem.TooLong, Transport.Snowflake), new BridgeCheck.Valid(Sample.Line(Sample.WebTunnel()))],
            checks);
    }

    [Theory]
    [InlineData("doh=https://dns.example/dns-query", null)]
    [InlineData("dot=dns.example:853", null)]
    [InlineData("dot=dns.example", BridgeProblem.Argument)]
    [InlineData("doh=dns.example", BridgeProblem.Argument)]
    [InlineData("udp=192.0.2.9:53", BridgeProblem.Argument)]
    public void A_dnstt_line_needs_a_name_server_that_it_can_reach(string server, BridgeProblem? problem) =>
        Assert.Equal(problem, Sample.ProblemOf($"dnstt 192.0.2.4:1 {Sample.Fingerprint} {server} pubkey={new string('0', 64)} domain=t.example.org"));

    [Theory]
    [InlineData("pubkey=abc domain=t.example.org")]
    [InlineData("domain=t.example.org")]
    [InlineData("pubkey=0000000000000000000000000000000000000000000000000000000000000000")]
    public void A_dnstt_line_needs_its_key_and_its_name(string arguments) =>
        Assert.Equal(BridgeProblem.Argument, Sample.ProblemOf($"dnstt 192.0.2.4:1 {Sample.Fingerprint} doh=https://dns.example/q {arguments}"));

    /// <summary>The bridge programs refuse such an address.</summary>
    [Theory]
    [InlineData("https://a.example/%zz")]
    [InlineData("https://a.example/x%2")]
    [InlineData("ftp://a.example/x")]
    public void A_damaged_web_address_is_refused(string url) =>
        Assert.Equal(BridgeProblem.Url, Sample.ProblemOf($"webtunnel [2001:db8::1]:443 {Sample.Fingerprint} url={url} ver=0.0.3"));

    /// <summary>Else an obfs4 bridge that lost its name would become a plain one.</summary>
    [Fact]
    public void Only_a_name_without_settings_is_cut_off_behind_a_dash()
    {
        Assert.Equal(Sample.Line(Sample.Plain()), Sample.Line($"{Sample.Plain()} - My bridge"));
        Assert.NotNull(Sample.ProblemOf($"{Sample.Plain()} - cert={Sample.Cert} iat-mode=0"));
    }

    [Theory] // (3.9)
    [InlineData("meek")]
    [InlineData("meek_lite")]
    [InlineData("meek-azure")]
    [InlineData("MEEK")]
    public void All_names_of_meek_are_one_kind(string name) =>
        Assert.Equal(Sample.Line(Sample.Meek()), Sample.Line(name + Sample.Meek()["meek_lite".Length..]));

    [Fact]
    public void Says_that_Conjure_is_gone() // (#64)
    {
        var line = $"conjure 192.0.2.3:80 {Sample.Fingerprint} url=https://registration.example/api fronts=a.example";

        Assert.Equal(new BridgeCheck.Invalid(3, BridgeProblem.NotSupportedAnyMore), BridgeValidator.Check(line, 3));
        Assert.Equal(new BridgeCheck.Invalid(1, BridgeProblem.NotSupportedAnyMore), Assert.Single(BridgeText.Read($"1. Bridge {line}")));
    }

    [Fact]
    public void A_changed_line_is_checked_again()
    {
        var line = Sample.Line(Sample.Snowflake());

        Assert.Null(BridgeValidator.WithArguments(line, [KeyValuePair.Create("url", "no address")]));
        Assert.Null(BridgeValidator.WithArguments(line, [.. line.Args, KeyValuePair.Create("ice", "stun:x.example:1")]));
        Assert.Equal(line, BridgeValidator.WithArguments(line, line.Args));
    }
}
