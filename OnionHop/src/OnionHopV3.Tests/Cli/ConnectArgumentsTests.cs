using System.Text.RegularExpressions;
using OnionHopV3.Cli;
using Xunit;

namespace OnionHopV3.Tests.Cli;

/// <summary>
/// `connect --mode vpn` connected in Proxy Mode and `connect -mode tun` too, while the user believed the whole
/// computer went through Tor. A mistake now stops before anything is connected; what was accepted on purpose stays.
/// </summary>
public sealed class ConnectArgumentsTests
{
    [Theory]
    [InlineData("--mode vpn", "--mode cannot be 'vpn'. Use proxy or tun.")]
    [InlineData("--mode=tun/vpn", "--mode cannot be 'tun/vpn'. Use proxy or tun.")]
    [InlineData("--mode", "--mode needs a value: proxy or tun.")]
    [InlineData("--mode --smart off", "--mode needs a value: proxy or tun.")]
    [InlineData("--proxy-scope local-only", "--proxy-scope cannot be 'local-only'. Use system, socks or local.")]
    [InlineData("--proxy-scope off", "--proxy-scope cannot be 'off'. Use system, socks or local.")]
    [InlineData("--bridges snowflake", "--bridges cannot be 'snowflake'. Use on or off.")]
    [InlineData("--bridge-type obfs", "--bridge-type cannot be 'obfs'. Use automatic, obfs4,")]
    [InlineData("--bridge-source custm", "--bridge-source cannot be 'custm'. Use auto, online, collector, offline or custom.")]
    [InlineData("--tun-stack gvisr", "--tun-stack cannot be 'gvisr'. Use gvisor, mixed or system.")]
    [InlineData("--engine artyhop", "--engine cannot be 'artyhop'. Use auto, classic, arti or artihop.")]
    [InlineData("--mdoe tun", "Unknown option --mdoe.")]
    [InlineData("--smart off --tun", "Unknown option --tun.")]
    [InlineData("-mode tun", "'-mode' does not belong to any option.")]
    [InlineData("\u2014mode tun", "'\u2014mode' does not belong to any option.")]
    [InlineData("tun", "'tun' does not belong to any option.")]
    [InlineData("--smart off tun", "'tun' does not belong to any option.")]
    public void A_mistake_is_named(string args, string expected)
    {
        ConnectArguments.Parse(args.Split(' '), out var problem);
        Assert.StartsWith(expected, problem);
    }

    [Theory]
    [InlineData("mode", "proxy tun TUN")]
    [InlineData("proxy-scope", "system socks local Local")]
    [InlineData("bridges", "on off true false yes no y n 1 0 ON")]
    [InlineData("bridge-type", "automatic auto obfs4 snowflake webtunnel conjure dnstt meek-azure meek vanilla custom Snowflake")]
    [InlineData("bridge-source", "auto online moat service collector offline custom Custom")]
    [InlineData("tun-stack", "gvisor mixed system auto gVisor")]
    [InlineData("engine", "auto automatic classic tor arti artihop fast 2-hop ArtiHop")]
    // Not checked: a wrong value falls back as before.
    [InlineData("smart", "on off maybe")]
    [InlineData("exit", "us auto Germany")]
    public void What_was_accepted_on_purpose_still_is(string option, string values)
    {
        foreach (var value in values.Split(' '))
        {
            foreach (var args in new string[][] { [$"--{option}", value], [$"--{option}={value}"], [$"--{option.ToUpperInvariant()}", $" {value} "] })
            {
                var options = ConnectArguments.Parse(args, out var problem);
                Assert.Null(problem);
                Assert.Equal(value, options[option].Trim());
            }
        }
    }

    [Fact]
    public void Options_without_a_value_and_empty_values_work_as_before()
    {
        var options = ConnectArguments.Parse(["--bridges", "--mode=", "--bridge-type", "", "--hold", "--mode", "tun"], out var problem);

        Assert.Null(problem);
        Assert.Equal("true", options["bridges"]);
        Assert.Equal("true", options["hold"]);
        Assert.Equal("", options["bridge-type"]);
        Assert.Equal("tun", options["mode"]); // The last one counts.
        Assert.Empty(ConnectArguments.Parse([], out problem));
        Assert.Null(problem);
    }

    [Fact]
    public void Every_option_that_connect_reads_or_the_help_names_is_known()
    {
        var source = File.ReadAllText(FindProgramSource());
        var read = Regex.Matches(source, @"(?:GetOption|GetBool|GetNullableBool|GetAny)\(o, .*")
            .SelectMany(line => Regex.Matches(line.Value, @"""([a-z][a-z-]+)""").Select(name => name.Groups[1].Value))
            .Except(["proxy", "automatic", "sing-box", "socks", "auto"]) // Fallback values on the same lines.
            .ToHashSet();
        var help = Regex.Matches(source, @"WriteHint\(""  --([a-z-]+) <").Select(match => match.Groups[1].Value);

        Assert.Equal(ConnectArguments.KnownOptions.Order(), read.Order());
        Assert.Empty(help.Except(ConnectArguments.KnownOptions));
    }

    private static string FindProgramSource()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "OnionHopV3.Cli", "Program.cs");
            if (File.Exists(path))
            {
                return path;
            }
        }

        throw new InvalidOperationException("The CLI's source was not found above the test output folder.");
    }
}
