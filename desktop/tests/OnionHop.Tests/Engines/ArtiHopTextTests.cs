using System.Net;
using OnionHop.Core.Connecting;
using OnionHop.Core.Engines;
using OnionHop.Core.Runtime;

namespace OnionHop.Tests.Engines;

/// <summary>What ArtiHop is told and what its lines mean.</summary>
public sealed class ArtiHopTextTests
{
    [Fact]
    public void The_file_has_the_paths_word_by_word_and_the_bridges()
    {
        var start = Starts.Direct().With(Starts.Obfs4) with { Options = new TorOptions(null, Padding: false, CircuitMinutes: 30, AllowedPorts: [443]) };
        Assert.Equal(
            $$"""
            [storage]
            state_dir = { literal = "{{Data("state")}}" }
            cache_dir = { literal = "{{Data("cache")}}" }
            [circuit_timing]
            max_dirtiness = "30 minutes"
            [channel]
            padding = "none"
            [bridges]
            enabled = true
            bridges = ["obfs4 192.0.2.7:443 {{Starts.Print}} cert=SECRETCERT/abc+def iat-mode=0"]
            [[bridges.transports]]
            protocols = ["meek_lite", "obfs4", "snowflake", "webtunnel"]
            path = { literal = "C:\\Users\\J\u00e4ne\\lyrebird.exe" }

            """.ReplaceLineEndings("\n").Replace("\\u00e4", "\u00e4", StringComparison.Ordinal),
            ArtiHopConfig.Write(start, "$HOME \"x\"", "C:\\Users\\J\u00e4ne\\lyrebird.exe"));

        static string Data(string name) => Path.Combine("$HOME \"x\"", name).Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
    }

    [Fact]
    public void Untouched_options_are_left_to_ArtiHop()
    {
        Assert.Equal(3, ArtiHopConfig.Write(Starts.Direct(), "data", "lyrebird").Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.Contains("[path_rules]\nreachable_addrs = [\"*:80\", \"*:443\"]\n",
            ArtiHopConfig.Write(Starts.Direct() with { Options = new TorOptions(null, null, 0, [80, 443]) }, "data", "lyrebird"), StringComparison.Ordinal);
    }

    /// <summary>Exits refuse connections that come straight from a bridge (3.12).</summary>
    [Fact]
    public void With_bridges_it_makes_three_hops()
    {
        Assert.Equal(["--mode", "normal"], ArtiHopConfig.Arguments(Starts.Direct().With(Starts.Obfs4), "file").Take(2));
        Assert.Equal(["--mode", "short-2"], ArtiHopConfig.Arguments(Starts.Direct(), "file").Take(2));
    }

    [Fact]
    public void Everybody_can_read_the_arguments_so_no_bridge_is_there_81()
    {
        var arguments = ArtiHopConfig.Arguments(Starts.Direct().With(Starts.Obfs4).Exit("DE") with { Share = new LanShare(null) }, "file");
        Assert.DoesNotContain(arguments, argument => argument.Contains("192.0.2.7", StringComparison.Ordinal));
        Assert.Equal("de", arguments[7]);
        Assert.Equal($"{new IPEndPoint(IPAddress.Any, 9050)}", arguments[3]);
    }

    /// <summary>RUST_LOG from the user's own settings would take away the lines that we read.</summary>
    [Theory]
    [InlineData(SystemKind.Windows)]
    [InlineData(SystemKind.Linux)]
    public void It_prints_the_same_for_everybody_and_ends_with_us(SystemKind system)
    {
        var start = ArtiHopEngine.Describe(new EngineFolders("root"), ["--mode"], system);
        Assert.Null(start.Environment["RUST_LOG"]);
        Assert.Equal("1", start.Environment["NO_COLOR"]);
        Assert.Equal("--mode", start.Arguments[^1]);
        Assert.Equal(system == SystemKind.Linux, start.EndsWithInput);
    }

    /// <summary>The number decides about the reason when it gets stuck, so it has to mean the same as with Tor (#89).</summary>
    [Theory]
    [InlineData("INFO artihop::tor_client: bootstrap progress: 0%: connecting to the internet percent=0", 5, BootstrapStage.Connecting)]
    [InlineData("INFO artihop::tor_client: bootstrap progress: Stuck at 8%: Can't reach the Tor network (x) percent=8", 10, BootstrapStage.Connected)]
    [InlineData("INFO artihop::tor_client: bootstrap progress: 15%: fetching a consensus percent=15", 15, BootstrapStage.HandshakeDone)]
    [InlineData("INFO artihop::tor_client: bootstrap progress: 36%: fetching certificates percent=36", 38, BootstrapStage.Directory)]
    [InlineData("INFO artihop::tor_client: bootstrap progress: 45%: fetching microdescriptors percent=45", 45, BootstrapStage.Relays)]
    [InlineData("INFO artihop::tor_client: bootstrap progress: 99%: fetching microdescriptors percent=99", 74, BootstrapStage.Relays)]
    [InlineData("INFO artihop::tor_client: bootstrap progress: 100%: usable percent=100", 95, BootstrapStage.Circuits)]
    [InlineData("INFO artihop::proxy: SOCKS5 listener ready actual_addr=127.0.0.1:9050", 100, BootstrapStage.Done)]
    public void Its_progress_is_counted_as_Tor_does_89(string line, int percent, BootstrapStage stage)
    {
        Assert.Equal(percent, ArtiHopMessages.Percent(line));
        Assert.Equal(stage, BootstrapStages.Of(percent));
    }

    [Fact]
    public void Its_progress_never_goes_back()
    {
        var all = Enumerable.Range(0, 101).Select(ArtiHopMessages.AsTorCounts).ToList();
        Assert.Equal(all.Order(), all);
        Assert.Null(ArtiHopMessages.Percent("INFO artihop: Tor client bootstrapped"));
    }

    [Theory]
    [InlineData("WARN artihop::tor_client: bootstrap is blocked blockage=\"Clock is skewed.\"", ReasonCode.ClockWrong)]
    [InlineData("WARN artihop::tor_client: bootstrap is blocked blockage=\"We seem to be offline\"", ReasonCode.NoNetwork)]
    [InlineData("WARN artihop::tor_client: bootstrap is blocked blockage=\"Can't reach the Tor network\"", null)]
    public void Its_complaints_have_a_meaning(string line, ReasonCode? code) => Assert.Equal(code, ArtiHopMessages.ProblemIn(line));

    [Fact]
    public void Its_last_error_says_why_it_ended()
    {
        Assert.Equal(ReasonCode.PortBusy, ArtiHopMessages.WhyEnded(["INFO x", "Error: failed to bind SOCKS listener on 127.0.0.1:9050", "Caused by: in use"], 1).Code);
        Assert.Equal("It ended with code 1. Error: something else", ArtiHopMessages.WhyEnded(["Error: something else", "INFO x"], 1).Detail);
        Assert.Equal("It ended with code 9", ArtiHopMessages.WhyEnded([], 9).Detail);
        Assert.Equal(new Reason(ReasonCode.EngineMissing, "sh: 2: artihop: Permission denied"), ArtiHopMessages.WhyEnded(["sh: 2: artihop: Permission denied"], 126));
    }
}
