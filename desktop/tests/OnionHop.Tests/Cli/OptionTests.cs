using System.Collections.Immutable;
using OnionHop.Cli;
using OnionHop.Core.Runtime;
using OnionHop.Tests.Bridges;

namespace OnionHop.Tests.Cli;

/// <summary>Services and scripts of 3.x go on working.</summary>
public sealed class OptionTests
{
    private const string Print = Sample.Fingerprint;

    /// <summary>What 3.13 takes. That nothing is missing here is checked by the guard for its command line.</summary>
    public static ImmutableArray<string> OldOptions { get; } =
    [
        "mode=proxy", "mode=tun",
        "proxy-scope=system", "proxy-scope=socks", "proxy-scope=local",
        "bridges=on", "bridges=off", "bridges=true", "bridges=false", "bridges=yes", "bridges=no", "bridges=y", "bridges=n", "bridges=1", "bridges=0",
        "bridge-type=automatic", "bridge-type=auto", "bridge-type=obfs4", "bridge-type=snowflake", "bridge-type=webtunnel", "bridge-type=conjure", "bridge-type=dnstt", "bridge-type=meek-azure", "bridge-type=meek", "bridge-type=vanilla", "bridge-type=custom",
        "bridge-source=auto", "bridge-source=online", "bridge-source=moat", "bridge-source=service", "bridge-source=collector", "bridge-source=offline", "bridge-source=custom", "bridge-source=custom list",
        "tun-stack=gvisor", "tun-stack=mixed", "tun-stack=system", "tun-stack=auto",
        "engine=auto", "engine=automatic", "engine=classic", "engine=tor", "engine=arti", "engine=artihop", "engine=fast", "engine=2-hop",
        "smart=on", "smart=off", "hold=yes", "hold=0", "censored=on", "censored=off", "onion-dns-proxy=on", "onion-dns-proxy=off", "snowflake-amp=true", "lan=on", "lan=off",
        "tun-core=sing-box", "tun-core=xray", "strict-exit-fingerprint=on", "strict-exit-fingerprint=n", "lan-interface=wlan0", "lan-interface=192.168.4.1",
        "dns=auto", "dns=cloudflare", "dns=quad9", "dns=adguard", "dns=mullvad", "dns=opendns", "dns=google", "dns=custom",
        "sni=a.example", "sni=a.example,b.example", "sni=a.example; b.example c.example", "sni=https://a.example/page", "sni=a.example:443", "exit=de", "exit=auto", "exit=automatic", "exit=any", "exit=*", "exit-country=US", "exit=Germany", "exit=United States", "exit=United States of America", "exit=united kingdom", "exit=Viet Nam", "location=no", "country=ch", "entry=nl", "entry-country=any",
        "exit-fingerprint=" + Print, "exit-fingerprint=$" + Print, "exit-fingerprint=" + string.Join(' ', Print.Chunk(4).Select(part => new string(part))), "exit-fingerprint=none", "fingerprint=off", "fingerprint=" + Print,
    ];

    public static ImmutableArray<string> OldCommands { get; } =
    [
        "help", "--help", "-h", "?", "connect", "c", "disconnect", "stop", "d", "status", "s", "watch", "w", "ip", "newnym", "identity", "n", "exit-country",
        "exitcountry", "proxy", "bridges", "bridge-types", "scan", "reachability", "race", "update-bridges", "refresh-bridges", "countries", "country", "locations",
        "snowflake", "sf", "plan", "config", "deps", "dependencies", "tor-only", "toronly", "logs", "json", "clear", "cls", "version", "-v", "--version", "quit", "exit",
        "q",
    ];

    [Fact]
    public void Every_option_and_value_of_3_13_is_taken_in_every_form() => Assert.All(OldOptions, option =>
    {
        var (name, value) = option.Split('=', 2) is var pair ? (pair[0], pair[1]) : default;
        string[][] forms = [[$"--{name}={value}"], [$"--{name}", value], [$"--{name}={value}".ToUpperInvariant()], [$"--{name}", $" {value} "]];
        foreach (var words in forms)
        {
            var read = ConnectOptions.Read(words, ConnectOptions.All);
            Assert.Null(read.Problem);
            Assert.Null(AskedSettings.Over(AskedSettingsTests.New, read.Given, Systems.Current).Problem);
        }
    });

    [Fact]
    public void Every_command_of_3_13_is_known_by_all_its_names() => Assert.All(OldCommands, name =>
    {
        Assert.NotNull(Command.Find(name));
        Assert.Equal(Command.Find(name), Command.Find(name.ToUpperInvariant()));
    });

    [Fact]
    public void No_name_is_given_twice()
    {
        var options = ConnectOptions.All.SelectMany(option => option.OtherNames.Prepend(option.Name)).ToList();
        var commands = Command.All.SelectMany(command => command.OtherNames.Prepend(command.Name)).ToList();
        Assert.Equal(options.Distinct(), options);
        Assert.Equal(commands.Distinct(), commands);
    }

    /// <summary>In 3.12 "--mode vpn" and "-mode tun" once connected without the tunnel, and nobody knew (3.13).</summary>
    [Theory]
    [InlineData("--mode vpn", "--mode cannot be 'vpn'. Use proxy or tun.")]
    [InlineData("-mode tun", "'-mode' does not belong to any option. Options start with two dashes, for example --mode tun.")]
    [InlineData("--mdoe tun", "Unknown option --mdoe. Type `help` for the list.")]
    [InlineData("--mode", "--mode needs a value: proxy or tun.")]
    [InlineData("--mode --lan", "--mode needs a value: proxy or tun.")]
    [InlineData("--mode tun extra", "'extra' does not belong to any option. Options start with two dashes, for example --mode tun.")]
    [InlineData("--lan maybe", "--lan cannot be 'maybe'. Use on or off.")]
    [InlineData("--mode vpn --mdoe tun", "--mode cannot be 'vpn'. Use proxy or tun.")]
    // 3.13 took these and connected in another way than it was asked to.
    [InlineData("--smart maybe", "--smart cannot be 'maybe'. Use on or off.")]
    [InlineData("--exit Atlantis", "--exit cannot be 'Atlantis'. Use auto or a country, for example de or Germany.")]
    [InlineData("--exit-fingerprint abc", "--exit-fingerprint cannot be 'abc'. Use none or the 40 letters and digits of a relay.")]
    [InlineData("--lan-interface auto", "--lan-interface cannot be 'auto'. Use the name or the address of a network adapter.")]
    public void A_mistake_is_said_and_nothing_else_counts(string words, string problem)
    {
        var read = ConnectOptions.Read(words.Split(' '), ConnectOptions.All);
        Assert.Equal(problem, read.Problem);
        Assert.Empty(read.Given);
    }

    [Theory]
    [InlineData("--mode=tun", "mode=tun")]
    [InlineData("--MODE TUN", "mode=tun")]
    [InlineData("--mode proxy --mode tun", "mode=tun")]
    [InlineData("--country de", "exit=DE")]
    [InlineData("--lan --mode tun", "lan=on;mode=tun")]
    [InlineData("--lan no", "lan=off")]
    [InlineData("--bridge-type vanilla", "bridge-type=plain")]
    [InlineData("--engine fast", "engine=artihop")]
    // A script writes --mode=$MODE, and MODE is empty.
    [InlineData("--mode= --lan", "lan=on")]
    // 3.13 takes the English names too.
    [InlineData("--exit Germany --entry switzerland", "entry=CH;exit=DE")]
    public void Options_can_be_written_in_many_ways(string words, string given)
    {
        var read = ConnectOptions.Read(words.Split(' '), ConnectOptions.All);
        Assert.Null(read.Problem);
        Assert.Equal(given, string.Join(';', read.Given.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => $"{pair.Key}={pair.Value}")));
    }

    /// <summary>A retired option still connects, and says once what happens instead (3.13).</summary>
    [Theory]
    [InlineData("--engine arti", "--engine arti is not in this version. The classic Tor is used.")]
    [InlineData("--tun-core xray", "--tun-core xray is not in this version. The tunnel uses sing-box.")]
    [InlineData("--tun-core sing-box", "")]
    [InlineData("--dns cloudflare", "--dns is not needed any more: in the tunnel all names are looked up through Tor.")]
    [InlineData("--censored", "--censored is not needed any more: OnionHop finds out itself what works in your network.")]
    [InlineData("--onion-dns-proxy off", "--onion-dns-proxy is not needed any more: programs reach .onion addresses through the ports or the tunnel, and the DNS of the system stays as it is.")]
    [InlineData("--bridge-source collector", "--bridge-source collector is not needed any more: OnionHop uses all its lists together.")]
    [InlineData("--bridge-source moat", "--bridge-source online is not needed any more: OnionHop uses all its lists together.")]
    [InlineData("--bridge-source custom", "")]
    [InlineData("--bridge-type conjure", "--bridge-type conjure is not in this version. OnionHop chooses the kind of bridge itself.")]
    [InlineData("--bridge-type dnstt", "--bridge-type dnstt is not in this version. OnionHop chooses the kind of bridge itself.")]
    [InlineData("--engine arti --engine arti", "--engine arti is not in this version. The classic Tor is used.")]
    [InlineData("--engine arti --engine classic", "")]
    public void What_is_gone_is_accepted_with_one_line_that_says_so(string words, string warning)
    {
        var read = ConnectOptions.Read(words.Split(' '), ConnectOptions.All);
        Assert.Null(read.Problem);
        Assert.Equal(warning, string.Join('\n', read.Warnings));
    }

    /// <summary>3.13 takes "help all" too.</summary>
    [Fact]
    public void The_whole_help_also_has_a_name() => Assert.Equal(HelpText.Overview(), HelpText.Of("All"));

    [Fact]
    public void The_help_has_every_command_and_every_option_that_is_not_gone()
    {
        var text = string.Join('\n', HelpText.Overview());
        Assert.All(Command.All.Where(command => !command.ComesLater), command => Assert.Contains($"  {command.Name}", text, StringComparison.Ordinal));
        Assert.All(ConnectOptions.All, option =>
        {
            Assert.Equal(option.Help.Length > 0, text.Contains($"--{option.Name} <", StringComparison.Ordinal));
            Assert.True(option.Help.Length > 0 || option.Warning(option.Name == "tun-core" ? "xray" : "") is not null);
        });
        Assert.All(Command.All, command => Assert.Equal(command.ComesLater, HelpText.Of(command.Name)!.First().Contains("is not in this preview", StringComparison.Ordinal)));
        Assert.Null(HelpText.Of("nonsense"));
        Assert.Contains("connect --mode tun", text, StringComparison.Ordinal);
        Assert.Contains("only on Windows until now", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("connect  --mode tun", "connect|--mode|tun")]
    [InlineData("connect --lan-interface \"Local Area Connection\"", "connect|--lan-interface|Local Area Connection")]
    [InlineData("connect \"--lan-interface=My Wi-Fi\"\t--lan", "connect|--lan-interface=My Wi-Fi|--lan")]
    [InlineData("  ", "")]
    [InlineData("say \"half", "say|half")]
    public void A_line_is_split_as_a_shell_does_it(string line, string words) => Assert.Equal(words, string.Join('|', Command.Split(line)));
}
