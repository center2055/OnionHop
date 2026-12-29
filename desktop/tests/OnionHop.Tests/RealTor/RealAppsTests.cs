using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.Versioning;
using OnionHop.Core.Connecting;
using OnionHop.Core.Sites;
using OnionHop.Tunnel;

namespace OnionHop.Tests.RealTor;

/// <summary>Rules for single programs through the real Tor network, as the page Apps gives them.</summary>
[SupportedOSPlatform("windows")]
public sealed class RealAppsTests : RealTunnelBench
{
    /// <summary>At this speed it takes longer than a test needs it.</summary>
    private static readonly string[] SlowDownload = ["--limit-rate", "50k", "https://archive.torproject.org/tor-package-archive/tor-0.4.8.12.tar.gz"];

    [Fact]
    public async Task Two_apps_have_relays_of_their_own_and_a_new_route_ends_only_the_connections_of_one()
    {
        var other = Copy("OtherCurl.exe");
        await ConnectAsync(With(Rule(other, TrafficPath.Tor)));
        var (exit, exitOfOther) = (await OpenPageAsync(TorCurl, isTor: true), await OpenPageAsync(other, isTor: true));
        Say($"the two come out {(exit.Equals(exitOfOther) ? "at the same exit" : "at two exits")}");

        using var download = await Download.BeginAsync(TorCurl);
        using var downloadOfOther = await Download.BeginAsync(other);
        Assert.IsType<NewRouteResult.Taken>(await Service.NewRouteAsync(At(TorCurl)));

        await download.EndsAsync();
        await downloadOfOther.CompletesAsync();
        Say("the download of the one has ended, and that of the other one has come to its end");

        // Tor can choose the same exit for both by chance. With the same relays for both they would never come out at two.
        exit = await OpenPageAsync(TorCurl, isTor: true);
        exitOfOther = await OpenPageAsync(other, isTor: true);
        for (var tries = 0; tries < 5 && exit.Equals(exitOfOther); tries++)
        {
            Assert.IsType<NewRouteResult.Taken>(await Service.NewRouteAsync(At(TorCurl)));
            exit = await OpenPageAsync(TorCurl, isTor: true);
        }

        Assert.NotEqual(exitOfOther, exit);
        await DisconnectAsync();
    }

    [Fact]
    public async Task Every_app_goes_the_way_of_its_rule_also_one_that_comes_later_and_a_list_that_is_missing_stops_nothing_68()
    {
        var (blocked, later) = (Copy("BlockedCurl.exe"), Path.Combine(Path.GetDirectoryName(TorCurl)!, "LaterCurl.exe"));
        File.Delete(later);
        AppRule[] rules = [Rule(DirectCurl, TrafficPath.Direct), new(new AppMatcher(MatchKind.Name, "LaterCurl.exe"), TrafficPath.Tor)];
        var request = With([.. rules, Rule(blocked, TrafficPath.Blocked)]) with { Sites = [new SiteRule(SiteKind.Category, "no-such-list-anywhere", TrafficPath.Direct)] };
        await ConnectAsync(request);
        Assert.Equal(["geosite-no-such-list-anywhere"], Service.Current.ListsLeftOut);

        await OpenPageAsync(TorCurl, isTor: true);
        await OpenPageAsync(DirectCurl, isTor: false);
        await LeaveMarksAsync("a program with the rule Direct", DirectCurl, isSeen: true);
        await GetsNothingAsync(blocked);
        await LeaveMarksAsync("a program with the rule Blocked", blocked, isSeen: false);
        File.Copy(TorCurl, later);
        await OpenPageAsync(later, isTor: true);
        await LeaveMarksAsync("a program that was not there at the connect, with a rule for its name", later, isSeen: false);

        await Connection.UntilAsync(_ => Connection.Lists.StateOf("geosite-no-such-list-anywhere") == SiteListState.DoesNotExist, TimeToConnect);
        Say("Tor has asked for the list, and nobody has it");

        await ChangeAsync(request with { Coverage = With([.. rules, Rule(blocked, TrafficPath.Tor)]).Coverage }, "what was blocked goes through Tor");
        await OpenPageAsync(blocked, isTor: true);
        await ChangeAsync(request, "and is blocked again");
        await GetsNothingAsync(blocked);
        await OpenPageAsync(TorCurl, isTor: true);

        // Without a tunnel no rule counts any more.
        await DisconnectAsync();
        await OpenPageAsync(blocked, isTor: false);
    }

    private static AppMatcher At(string program) => new(MatchKind.ExactPath, program);

    private static AppRule Rule(string program, TrafficPath path) => new(At(program), path);

    /// <summary>TorCurl and the program that sends all the time have their rules already.</summary>
    private ConnectionRequest With(params ImmutableArray<AppRule> rules) => SomeApps with { Coverage = new Coverage.SomeApps([.. ((Coverage.SomeApps)SomeApps.Coverage).Apps, .. rules]) };

    private static string Copy(string name)
    {
        var copy = Path.Combine(Path.GetDirectoryName(TorCurl)!, name);
        File.Copy(TorCurl, copy, overwrite: true);
        return copy;
    }

    private static async Task GetsNothingAsync(string program)
    {
        var (code, text) = await CurlAsync(program, Page.ToString(), "--max-time", "20");
        Assert.NotEqual(0, code);
        Assert.Equal("", text);
    }

    /// <summary>An open connection of a program that knows no proxy.</summary>
    private sealed class Download : IDisposable
    {
        private readonly Process _program;
        private readonly Task _end;
        private long _bytes;

        private Download(string program)
        {
            _program = Process.Start(new ProcessStartInfo(program, ["--silent", "--noproxy", "*", .. SlowDownload]) { RedirectStandardOutput = true })!;
            _end = CountAsync(_program.StandardOutput.BaseStream);
        }

        /// <summary>One exit in many does not work, so it tries a few times.</summary>
        public static async Task<Download> BeginAsync(string program)
        {
            for (var tries = 1; ; tries++)
            {
                var download = new Download(program);
                if (await download.HasMoreAsync()) return download;
                download.Dispose();
                Assert.True(tries < 5, $"{Path.GetFileName(program)} got no file.");
            }
        }

        /// <summary>Long before all of it is here. What the tunnel has already got still comes.</summary>
        public Task EndsAsync() => _end.WaitAsync(TimeSpan.FromSeconds(90), Cancel);

        /// <summary>For the same reason one that only goes on for a while has perhaps lost its connection too.</summary>
        public async Task CompletesAsync()
        {
            await _program.WaitForExitAsync(Cancel).WaitAsync(TimeSpan.FromMinutes(6), Cancel);
            Assert.Equal(0, _program.ExitCode);
        }

        public void Dispose()
        {
            if (!_program.HasExited) _program.Kill();
            _program.Dispose();
        }

        /// <summary>False: it has ended, or nothing came for a minute.</summary>
        private async Task<bool> HasMoreAsync()
        {
            var (began, before) = (Stopwatch.GetTimestamp(), Interlocked.Read(ref _bytes));
            while (Interlocked.Read(ref _bytes) < before + 100_000)
            {
                if (_end.IsCompleted || Stopwatch.GetElapsedTime(began) > TimeSpan.FromMinutes(1)) return false;
                await Task.Delay(100, Cancel);
            }

            return true;
        }

        private async Task CountAsync(Stream output)
        {
            var buffer = new byte[16 * 1024];
            while (await output.ReadAsync(buffer, Cancel) is > 0 and var count) Interlocked.Add(ref _bytes, count);
        }
    }
}
