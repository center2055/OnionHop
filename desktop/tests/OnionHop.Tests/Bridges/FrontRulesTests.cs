using OnionHop.Core.Bridges;

namespace OnionHop.Tests.Bridges;

public sealed class FrontRulesTests
{
    private static readonly SharedCases Cases = SharedCases.All;

    /// <summary>As many as the server of 3.x once gave for Iran.</summary>
    private static readonly string[] LongList = [.. Enumerable.Range(1, 56).Select(i => $"front{i:00}.example-cdn.com")];

    [Fact]
    public void Contacts_the_same_hosts_as_the_Android_app() =>
        Assert.All(Cases.ContactHosts, wanted => Assert.Equal(wanted.Hosts, Sample.Line(wanted.Line).ContactHosts()));

    [Fact]
    public void Tests_the_same_fronts_as_the_Android_app() =>
        Assert.All(Cases.FrontChecks, wanted => Assert.Equal(wanted.Checks, Sample.Line(wanted.Line).FrontChecks()));

    [Fact]
    public void Leaves_out_the_same_fronts_as_the_Android_app() =>
        Assert.All(Cases.WithoutFronts, wanted => Assert.Equal((wanted.Why, wanted.Raw), (wanted.Why, Sample.Line(wanted.Line).WithoutFronts(wanted.Dead.ToHashSet()).Raw)));

    [Fact]
    public void Goes_over_the_AMP_cache_as_the_Android_app_does() // (#45, #71, 3.9)
    {
        Assert.Contains(Cases.ViaAmpCache, wanted => wanted.Raw != wanted.Line);
        Assert.All(Cases.ViaAmpCache, wanted => Assert.Equal((wanted.Why, wanted.Raw), (wanted.Why, Sample.Line(wanted.Line).ViaAmpCache().Raw)));
    }

    [Fact]
    public void The_AMP_cache_replaces_the_fronts_with_one_of_Google() // (#71)
    {
        var line = Sample.Line(Sample.Snowflake()).ViaAmpCache();

        Assert.True(line.UsesAmpCache());
        Assert.Equal(["www.google.com"], line.ContactHosts());
        Assert.DoesNotContain(line.Args, argument => argument.Key == "fronts");
    }

    [Fact]
    public void A_short_list_of_own_fronts_is_used_in_full()
    {
        var line = Sample.Line(Sample.Snowflake()).WithOwnFronts(["x.example", "y.example"], new Random(1))!;

        Assert.Equal(["x.example", "y.example"], line.ContactHosts().Order());
        Assert.Contains(line.Args, argument => argument.Key == "ice");
    }

    [Fact]
    public void Of_a_long_list_each_line_gets_a_random_share_that_fits() // (#93)
    {
        var random = new Random(1);
        var shares = Enumerable.Range(0, 5).Select(_ => Sample.Line(Sample.Snowflake()).WithOwnFronts(LongList, random)!).ToList();

        Assert.All(shares, line =>
        {
            Assert.InRange(line.ContactHosts().Length, 10, LongList.Length - 1);
            Assert.Subset(LongList.ToHashSet(), line.ContactHosts().ToHashSet());
            Assert.Equal(line, Sample.Line(line.Raw));
        });
        Assert.Distinct(shares);
    }

    [Fact]
    public void A_line_that_has_no_room_for_a_front_is_left_out()
    {
        var servers = string.Join(',', Enumerable.Range(1, 21).Select(i => $"stun:s{i:00}.example:3478"));
        var line = Sample.Line($"snowflake 192.0.2.3:80 {Sample.Fingerprint} url=https://broker.example/ ice={servers}");

        Assert.Null(line.WithOwnFronts([new string('a', 60) + ".example"], new Random(1)));
        Assert.NotNull(line.WithOwnFronts([new string('a', 60) + ".example", "b.example"], new Random(1)));
    }

    [Fact]
    public void Meek_takes_one_own_front_for_each_target()
    {
        string[] names = ["x.example", "y.example"];
        var targets = Sample.Line("meek_lite 192.0.2.20:80 targets=https://m.example|a.example+b.example,https://n.example|c.example");

        Assert.Contains(Assert.Single(Sample.Line(Sample.Meek()).WithOwnFronts(names, new Random(1))!.ContactHosts()), names);
        Assert.Equal(names, targets.WithOwnFronts(names, new Random(1))!.ContactHosts().Order());
        Assert.Equal(["m.example", "n.example"], targets.WithOwnFronts(names, new Random(1))!.FrontChecks().Select(check => check.Host));
    }

    [Theory]
    [InlineData("snowflake 192.0.2.3:80 0123456789ABCDEF0123456789ABCDEF01234567 sqsqueue=https://sqs.us-east-2.amazonaws.com/1/queue sqscreds=x")]
    [InlineData("snowflake 192.0.2.3:80 0123456789ABCDEF0123456789ABCDEF01234567 url=https://b.example/ ampcache=https://cdn.example/ front=www.example")]
    [InlineData("webtunnel [2001:db8::1]:443 0123456789ABCDEF0123456789ABCDEF01234567 url=https://a.example/x ver=0.0.3")]
    public void Own_fronts_change_only_what_has_free_fronts(string text) =>
        Assert.Equal(text, Sample.Line(text).WithOwnFronts(["x.example"], new Random(1))?.Raw);

    [Fact]
    public void A_front_that_stands_in_the_old_setting_is_not_kept_beside_the_new_ones()
    {
        var line = Sample.Line($"snowflake 192.0.2.3:80 {Sample.Fingerprint} url=https://broker.example front=old.example").WithOwnFronts(["x.example"], new Random(1));

        Assert.Equal($"snowflake 192.0.2.3:80 {Sample.Fingerprint} url=https://broker.example front=x.example", line?.Raw);
    }

    [Fact]
    public void Reads_the_names_that_people_enter()
    {
        const string text = """
            # not old.example
            a.example, B.example;c.example
            https://d.example/path?x=1 e.example:443
            f.example. a.EXAMPLE
            hello 192.0.2.1 [2001:db8::1]:443 bad_name.example ,,
            """;

        Assert.Equal(["a.example", "B.example", "c.example", "d.example", "e.example", "f.example"], FrontRules.ReadNames(text));
        Assert.Empty(FrontRules.ReadNames(""));
    }

    [Fact]
    public void Knows_every_name_that_the_bridge_program_looks_up()
    {
        Assert.Equal(["a1.example", "b1.example", "stun1.example"], Sample.Line(Sample.Snowflake()).NamesToLookUp());
        Assert.Equal(["site1.example"], Sample.Line(Sample.WebTunnel()).NamesToLookUp());
        Assert.Equal(["dns.example"], Sample.Line(Sample.Dnstt()).NamesToLookUp());
        Assert.Equal(["dot.example"], Sample.Line($"dnstt 192.0.2.4:1 {Sample.Fingerprint} dot=dot.example:853 pubkey={new string('0', 64)} domain=t.example.org").NamesToLookUp());
        Assert.Empty(Sample.Line(Sample.Obfs4()).NamesToLookUp());
        Assert.Empty(Sample.Line($"webtunnel 192.0.2.1:443 {Sample.Fingerprint} url=https://192.0.2.1/x ver=0.0.3").NamesToLookUp());
    }
}
