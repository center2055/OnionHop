using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.Extensions.Time.Testing;
using OnionHop.Core.Connecting;
using OnionHop.Core.Net;
using OnionHop.Core.Sites;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Sites;

/// <summary>A site list that is unknown or missing never stops a connect. Lists are kept on the disk and loaded through Tor (#68).</summary>
public sealed class SiteListsTests : IDisposable
{
    private const string Germany = "geoip-de", Iran = "geosite-ir";

    private static readonly WebWay.ThroughTor Tor = WebWay.ThroughTor.ForSiteLists(9050);

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("onionhop-test-");
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero));
    private readonly ConcurrentQueue<string> _asked = new();
    private readonly ConcurrentQueue<string> _log = new();
    private readonly ConcurrentDictionary<string, byte[]> _public = new();
    private readonly SiteLists _lists;
    private bool _isReachable = true;

    public SiteListsTests() => _lists = Open();

    public void Dispose() => _root.Delete(recursive: true);

    [Fact]
    public async Task What_a_rule_needs_comes_through_Tor_and_is_kept_on_the_disk_68()
    {
        _public[Germany] = "SRS\u0003 Germany"u8.ToArray();
        var hasChanged = 0;
        _lists.Changed += () => hasChanged++;
        Assert.Equal((SiteListState.NotYet, null), (_lists.StateOf(Germany), _lists.ListOf(Country("de"))));

        await StayConnectedAsync(SiteLists.HeadStart, Country("de"), new SiteRule(SiteKind.Domain, "example.org", TrafficPath.Direct));

        Assert.Equal(["https://raw.githubusercontent.com/SagerNet/sing-geoip/rule-set/geoip-de.srs"], _asked);
        Assert.Equal(1, hasChanged);
        var next = Open();
        Assert.Equal(SiteListState.Here, next.StateOf(Germany));
        Assert.Equal(_public[Germany], next.ListOf(Country("de"))!.Content.ToArray());
    }

    /// <summary>The name of a list says what the user has chosen. So nobody is asked without a rule, and never before the first pages of the user.</summary>
    [Fact]
    public async Task Without_a_rule_that_needs_a_list_and_right_after_the_connect_nobody_is_asked()
    {
        await StayConnectedAsync(TimeSpan.FromDays(30), new SiteRule(SiteKind.Domain, "example.org", TrafficPath.Direct));
        await StayConnectedAsync(SiteLists.HeadStart - TimeSpan.FromSeconds(1), Country("de"));
        Assert.Empty(_asked);
    }

    [Fact]
    public async Task A_name_that_nobody_has_is_said_and_not_asked_for_again_68()
    {
        await StayConnectedAsync(TimeSpan.FromHours(2), Kind("nonsense"));

        Assert.Equal(SiteListState.DoesNotExist, _lists.StateOf("geosite-nonsense"));
        Assert.Equal(2, _asked.Count);
        Assert.Null(_lists.ListOf(Kind("nonsense")));
    }

    /// <summary>In the words of the collection it is "category-ir". 3.x took both.</summary>
    [Fact]
    public async Task The_short_name_of_a_country_finds_its_list_68()
    {
        _public["geosite-category-ir"] = "SRS\u0003 Iran"u8.ToArray();
        await StayConnectedAsync(SiteLists.HeadStart, Kind("ir"));
        Assert.Equal(new SiteList(Iran, _public["geosite-category-ir"]).Name, _lists.ListOf(Kind("ir"))!.Name);
        Assert.Equal(SiteListState.Here, _lists.StateOf(Iran));
    }

    [Theory]
    [InlineData("<html>Please sign in</html>")]
    [InlineData("SRS")]
    [InlineData("")]
    public async Task What_is_no_list_is_not_kept(string page)
    {
        _public[Germany] = System.Text.Encoding.UTF8.GetBytes(page);
        await StayConnectedAsync(SiteLists.HeadStart, Country("de"));
        Assert.Equal(SiteListState.NotYet, _lists.StateOf(Germany));
    }

    [Fact]
    public async Task A_list_that_did_not_come_is_asked_for_again_in_the_same_connection()
    {
        _isReachable = false;
        await StayConnectedAsync(SiteLists.HeadStart + SiteLists.UntilNextTry, Country("de"));
        Assert.Equal((2, SiteListState.NotYet), (_asked.Count, _lists.StateOf(Germany)));
    }

    [Fact]
    public async Task A_list_is_renewed_after_a_week_and_the_old_one_counts_until_then()
    {
        _public[Germany] = "SRS\u0003 old"u8.ToArray();
        await StayConnectedAsync(SiteLists.HeadStart, Country("de"));
        await StayConnectedAsync(TimeSpan.FromDays(6), Country("de"));
        Assert.Single(_asked);

        _isReachable = false;
        await StayConnectedAsync(TimeSpan.FromDays(1.1), Country("de"));
        Assert.True(_asked.Count > 1);
        Assert.Equal(_public[Germany], _lists.ListOf(Country("de"))!.Content.ToArray());
    }

    [Fact]
    public async Task A_list_that_the_tunnel_refuses_is_loaded_anew()
    {
        _public[Germany] = "SRS\u0003 broken"u8.ToArray();
        await StayConnectedAsync(SiteLists.HeadStart, Country("de"));
        _public[Germany] = "SRS\u0003 whole"u8.ToArray();
        _lists.Doubt(Germany);
        _lists.Doubt("geoip-xx");

        await StayConnectedAsync(SiteLists.HeadStart, Country("de"));
        Assert.Equal(_public[Germany], _lists.ListOf(Country("de"))!.Content.ToArray());
    }

    /// <summary>A disk can damage it, or somebody with an editor.</summary>
    [Fact]
    public async Task A_damaged_file_stops_nothing_and_is_loaded_anew_68()
    {
        _public[Germany] = "SRS\u0003 whole"u8.ToArray();
        Directory.CreateDirectory(Path.Combine(_root.FullName, "lists"));
        await File.WriteAllTextAsync(Path.Combine(_root.FullName, "lists", $"{Germany}.srs"), "nonsense", TestContext.Current.CancellationToken);

        Assert.Null(_lists.ListOf(Country("de")));
        await StayConnectedAsync(SiteLists.HeadStart, Country("de"));
        Assert.NotNull(_lists.ListOf(Country("de")));
    }

    private static SiteRule Country(string code) => new(SiteKind.Country, code, TrafficPath.Direct);

    private static SiteRule Kind(string name) => new(SiteKind.Category, name, TrafficPath.Blocked);

    private SiteLists Open() => new(Path.Combine(_root.FullName, "lists"), _time, _log.Enqueue);

    private async Task StayConnectedAsync(TimeSpan time, params ImmutableArray<SiteRule> rules)
    {
        using var connection = new CancellationTokenSource();
        var work = _lists.KeepFreshAsync(AskAsync, Tor, rules, connection.Token);

        // In steps, because each pause begins only after the one before.
        for (var passed = TimeSpan.Zero; passed < time; passed += SiteLists.HeadStart)
        {
            _time.Advance(time - passed < SiteLists.HeadStart ? time - passed : SiteLists.HeadStart);
            if (time > TimeSpan.FromHours(3)) _time.Advance(TimeSpan.FromMinutes(15));
            if (time > TimeSpan.FromHours(3)) passed += TimeSpan.FromMinutes(15);
        }

        await connection.CancelAsync();
        await work.InTimeAsync();
    }

    private Task<WebAnswer> AskAsync(WebWay way, WebQuestion question, CancellationToken cancel)
    {
        Assert.Equal(Tor, way);
        Assert.Equal(SiteList.MaxBytes, question.MostBytes);
        _asked.Enqueue(question.Address.AbsoluteUri);
        if (!_isReachable) return Task.FromException<WebAnswer>(new WebFailure("It took too long"));
        return _public.TryGetValue(Path.GetFileNameWithoutExtension(question.Address.AbsolutePath), out var list)
            ? Task.FromResult(new WebAnswer(list, null))
            : Task.FromException<WebAnswer>(new WebFailure("The answer has the status 404") { IsNotThere = true });
    }
}
