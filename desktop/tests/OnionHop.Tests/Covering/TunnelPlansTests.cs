using System.Collections.Immutable;
using OnionHop.Core.Connecting;
using OnionHop.Core.Covering;
using OnionHop.Core.Runtime;
using OnionHop.Tests.Connecting;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Covering;

/// <summary>What stays and what changes from one plan to the next.</summary>
public sealed class TunnelPlansTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("plans-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>A program can still have an address from before, also from before the last end of OnionHop (E1).</summary>
    [Fact]
    public void Every_plan_has_another_range_of_made_up_addresses_also_after_a_restart()
    {
        File.WriteAllText(Path.Combine(_root, TunnelPlans.EpochFile), "5");
        var first = Plans();
        Assert.Equal([6, 0, 1], Enumerable.Range(0, 3).Select(_ => first.Next(Needs()).FakeAddressEpoch));
        Assert.Equal(2, Plans().Next(Needs()).FakeAddressEpoch);
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("250")]
    [InlineData(null)]
    public void A_note_that_nobody_can_read_or_write_stops_no_connect(string? note)
    {
        var file = Path.Combine(_root, TunnelPlans.EpochFile);
        if (note is null) Directory.CreateDirectory(file);
        else File.WriteAllText(file, note);

        var plans = Plans();
        var (one, two) = (plans.Next(Needs()).FakeAddressEpoch, plans.Next(Needs()).FakeAddressEpoch);
        Assert.Equal((one + 1) % PlanCheck.FakeAddressEpochs, two);
    }

    /// <summary>A program that is open keeps its relays when another one gets a rule, and no two have the same.</summary>
    [Fact]
    public void A_program_keeps_its_login_for_as_long_as_OnionHop_runs()
    {
        var plans = Plans();
        var before = plans.Next(Needs("mail.exe", "chat.exe"));
        var after = plans.Next(Needs("new.exe", "chat.exe", "mail.exe"));

        var logins = after.Apps.ToDictionary(app => app.Matcher.Value, app => app.RouteToken!);
        Assert.Equal((before.Apps[0].RouteToken, before.Apps[1].RouteToken), (logins["mail.exe"], logins["chat.exe"]));
        Assert.Equal(4, logins.Values.Append(after.Check.RouteToken).Distinct().Count());
        Assert.Equal(before.Check, after.Check);
        Assert.NotEqual(before.Apps[0].RouteToken, Plans().Next(Needs("mail.exe")).Apps[0].RouteToken);
    }

    /// <summary>Not by their names: any program can be called tor.exe. An engine that is not there stops nothing.</summary>
    [Fact]
    public void All_programs_of_OnionHop_go_out_each_by_its_exact_path()
    {
        var folders = new EngineFolders(_root);
        var own = Path.Combine(_root, "OnionHop.exe");
        var plan = new TunnelPlans(own, path => path.Contains("artihop", StringComparison.Ordinal) ? throw new FileNotFoundException() : path.Replace("tor.exe", "TOR.exe", StringComparison.Ordinal), SystemKind.Windows, _ => null).Next(Needs());

        Assert.Equal(
            [
                Path.Combine(folders.Tor, "tor.exe"), Path.Combine(folders.Tor, "TOR.exe"), Path.Combine(folders.Tor, "pluggable_transports", "lyrebird.exe"),
                Path.Combine(folders.ArtiHop, "artihop.exe"), own,
            ],
            plan.EnginePaths);
    }

    private static TunnelPlans Plans() => new(Path.GetFullPath("OnionHop"), path => path, SystemKind.Windows, _ => null);

    private TunnelNeeds Needs(params ImmutableArray<string> apps) => new(
        ConnectionBench.Whole with { Coverage = new Coverage.WholeComputer([.. apps.Select(name => new AppRule(new AppMatcher(MatchKind.Name, name), TrafficPath.Tor))]) },
        new EngineFolders(_root), [], WithSnowflake: false, SearchDomains: []);
}
