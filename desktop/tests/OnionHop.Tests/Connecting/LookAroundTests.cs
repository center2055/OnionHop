using System.Collections.Immutable;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Planning;
using OnionHop.Tests.Planning;

namespace OnionHop.Tests.Connecting;

/// <summary>
/// What happens after a first try that looks blocked. In a network that blocks Tor the other ways took up to four
/// minutes, one after the other, although only one of them could work there, and without internet none.
/// </summary>
public sealed class LookAroundTests
{
    private static readonly ConnectionRequest Automatic = ConnectionBench.Bridges(BridgePolicy.Automatic);

    private static BridgeTestResult AllSilent => BridgeTestResult.None with { Asked = 24 };

    /// <param name="percent">
    /// 5: no relay has answered. 10: one has, but the censor has cut the connection. 30: one has, because the censor has missed it, but the list of the others does not come. A
    /// second direct try would take as long and lead to the same end (seen in one of three starts on a censored network).
    /// </param>
    [Theory]
    [InlineData(5)]
    [InlineData(10)]
    [InlineData(30)]
    public async Task Then_the_bridges_are_asked_and_those_that_answer_come_next(int percent)
    {
        await using var bench = new ConnectionBench();
        var answered = PlanningSamples.Known.Where(line => line.Transport == Transport.WebTunnel).Skip(3).Take(2).ToImmutableArray();
        bench.OnTest = (_, _) => Task.FromResult(new BridgeTestResult(answered, new HashSet<Transport> { Transport.Obfs4, Transport.Snowflake }, new HashSet<string>()) { Asked = 24 });
        bench.Engine.Script = session => session.Report(bench.Engine.Starts.Count == 1 ? percent : 100);
        await bench.ConnectAsync(Automatic);

        var shot = await bench.RunUntilAsync(shot => shot.State is ConnectionState.Connected);

        Assert.Equal([Transport.Direct, Transport.WebTunnel], shot.Attempts.Select(attempt => attempt.Way.Transport));
        Assert.Equal(answered.ToHashSet(), bench.Engine.Starts[1].Bridges.Take(2).ToHashSet());
        Assert.Equal(["start Tor", "stop Tor", "Tor is gone", "test bridges", "start Tor"], bench.Calls.All[..5]);
        Assert.Contains(bench.Shown, shown => shown.State is ConnectionState.Preparing { Step: PrepareStep.Bridges });
    }

    /// <summary>
    /// Also where the bridges are asked first: in a country that blocks Tor, and for a chosen kind. A first try with Snowflake
    /// took a minute and a half there, for somebody whose cable was out.
    /// </summary>
    [Theory]
    [InlineData(BridgePolicy.Automatic, "DE", null, Transport.Direct)]
    [InlineData(BridgePolicy.Automatic, "RU", null, Transport.Snowflake)]
    [InlineData(BridgePolicy.Automatic, "CN", null, Transport.WebTunnel)]
    [InlineData(BridgePolicy.OnlyKind, "DE", Transport.Snowflake, Transport.Snowflake)]
    [InlineData(BridgePolicy.Never, "DE", null, Transport.Direct)]
    public async Task If_nobody_answers_at_all_it_is_said_within_a_minute(BridgePolicy policy, string country, Transport? kind, Transport first)
    {
        await using var bench = new ConnectionBench();

        // The program for Snowflake tells Tor of a connection before it has one (seen without any network).
        bench.Engine.Script = session => session.Report(first == Transport.Snowflake ? 10 : 5);
        bench.OnTest = async (_, cancel) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(12), bench.Time, cancel);
            return AllSilent;
        };
        bench.OnInternet = async cancel =>
        {
            await Task.Delay(TimeSpan.FromSeconds(3), bench.Time, cancel);
            return false;
        };
        var began = bench.Time.GetUtcNow();
        await bench.ConnectAsync(ConnectionBench.Bridges(policy, country, kind));

        // In half seconds, because on a busy computer the clock runs away from the work.
        await bench.RunUntilAsync(shot => shot.State is ConnectionState.Failed, step: 0.5);

        Assert.Equal(ReasonCode.NothingGetsOut, (await bench.FailureAsync()).Code);
        var attempt = Assert.Single(bench.Service.Current.Attempts);
        Assert.Equal((first, ReasonCode.NoConnectionToBridge), (attempt.Way.Transport, attempt.Reason?.Code));
        Assert.InRange(bench.Time.GetUtcNow() - began, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60));
    }

    /// <summary>Silent bridges alone are no reason: a network can block all that are known, and Snowflake still finds a way after a minute.</summary>
    [Theory]
    [InlineData(true, null, 90)]
    [InlineData(false, 80, 80)]
    public async Task The_first_try_keeps_its_time_if(bool internetAnswers, int? secondsOfUser, int expected)
    {
        await using var bench = new ConnectionBench { OnInternet = _ => Task.FromResult(internetAnswers) };
        bench.Engine.Script = session => session.Report(5);
        bench.OnTest = (_, _) => Task.FromResult(AllSilent);
        var request = ConnectionBench.Bridges(BridgePolicy.OnlyKind, "RU", Transport.Snowflake);
        await bench.ConnectAsync(request with { Expert = request.Expert with { TimePerTry = secondsOfUser is { } seconds ? TimeSpan.FromSeconds(seconds) : null } });

        await bench.RunUntilAsync(shot => shot.State is ConnectionState.Failed);

        Assert.InRange(Assert.Single(bench.Service.Current.Attempts).Elapsed, TimeSpan.FromSeconds(expected), TimeSpan.FromSeconds(expected + 30));
    }

    /// <summary>It can be back a moment later. Then the other ways get the time that they need.</summary>
    [Fact]
    public async Task Only_the_first_try_is_shorter()
    {
        await using var bench = new ConnectionBench();
        bench.Engine.Script = session => session.Report(5);
        bench.OnTest = (_, _) => Task.FromResult(AllSilent);
        var isBack = false;
        bench.OnInternet = _ => Task.FromResult(isBack);
        await bench.ConnectAsync(ConnectionBench.Bridges(BridgePolicy.Automatic, "RU"));
        await bench.UntilAsync(shot => shot.State is ConnectionState.Connecting);
        isBack = true;

        var shot = await bench.RunUntilAsync(shot => shot.Attempts is [_, { Result: AttemptResult.Failed }, ..]);

        Assert.InRange(shot.Attempts[0].Elapsed, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60));
        Assert.InRange(shot.Attempts[1].Elapsed, TimeSpan.FromSeconds(45), TimeSpan.FromSeconds(75));
    }

    /// <summary>Whoever is told that nothing gets out does not look any further. So one sign of the opposite is enough to go on.</summary>
    [Theory]
    [InlineData("the test could not ask anybody")]
    [InlineData("the internet answers")]
    [InlineData("a relay has accepted the connection")]
    [InlineData("one bridge has answered")]
    public async Task All_ways_get_their_turn_if(string sign)
    {
        await using var bench = new ConnectionBench();
        bench.Engine.Script = session => session.Report(sign == "a relay has accepted the connection" ? 10 : 5);
        bench.OnInternet = _ => Task.FromResult(sign == "the internet answers");
        var bridge = PlanningSamples.Known.First(line => line.Transport == Transport.WebTunnel);
        bench.OnTest = (_, _) => Task.FromResult(sign switch
        {
            "the test could not ask anybody" => BridgeTestResult.None,
            "one bridge has answered" => AllSilent with { Answered = [bridge] },
            _ => AllSilent,
        });
        await bench.ConnectAsync(Automatic);

        var shot = await bench.RunUntilAsync(shot => shot.State is ConnectionState.Failed, step: 5);

        // Some get a second try after that, see StandstillTests.
        Assert.Equal([Transport.Direct, Transport.Obfs4, Transport.Snowflake, Transport.WebTunnel], shot.Attempts.Take(4).Select(attempt => attempt.Way.Transport));
    }

    /// <summary>Where the plan has the test before the first try, a second one shows nothing new.</summary>
    [Fact]
    public async Task There_is_never_a_second_test_in_one_round()
    {
        await using var bench = new ConnectionBench { OnInternet = _ => Task.FromResult(false) };
        bench.Engine.Script = session => session.Report(2);
        bench.OnTest = (_, _) => Task.FromResult(AllSilent);
        await bench.ConnectAsync(ConnectionBench.Bridges(BridgePolicy.Always, "RU"));

        await bench.RunUntilAsync(shot => shot.State is ConnectionState.Failed, step: 5);

        Assert.Equal(ReasonCode.NothingGetsOut, (await bench.FailureAsync()).Code);
        Assert.Equal(["test bridges", "start Tor", "stop Tor", "Tor is gone"], bench.Calls.All);
    }

    /// <summary>A program that does not start and a hanging download say nothing about who answers here.</summary>
    [Theory]
    [InlineData(BridgePolicy.Always, 0, ReasonCode.TransportDidNotStart)]
    [InlineData(BridgePolicy.Automatic, 50, null)]
    [InlineData(BridgePolicy.Always, 72, null)]
    [InlineData(BridgePolicy.Never, 5, null)]
    public async Task The_bridges_are_not_asked_if_that_does_not_help(BridgePolicy policy, int percent, ReasonCode? problem)
    {
        await using var bench = new ConnectionBench();
        bench.Engine.Script = session =>
        {
            if (problem is { } reason) session.Exit(reason);
            else session.Report(percent);
        };
        await bench.ConnectAsync(ConnectionBench.Bridges(policy));
        await bench.RunUntilAsync(shot => shot.State is ConnectionState.Failed, step: 10);
        Assert.DoesNotContain("test bridges", bench.Calls.All);
    }
}
