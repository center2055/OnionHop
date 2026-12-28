using OnionHop.Helper;
using OnionHop.Helper.Linux;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Helper.Linux;

public sealed class LinuxBlockTests : IDisposable
{
    private static readonly BlockRequest Asked = new("/var/lib/onionhop/core/4.0.0/sing-box", 0, AllowLocalNetwork: true, Only: null);

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("onionhop-test-");
    private readonly FakeTools _tools = new();
    private bool _isOurs = true;

    private string Note => Path.Combine(_folder.FullName, "block.json");

    public void Dispose() => _folder.Delete(recursive: true);

    [Theory]
    [InlineData(null)]
    [InlineData("nft")]
    public void A_block_is_read_back_and_gone_after_its_release(string? missing)
    {
        if (missing is not null) _tools.Missing.Add(missing);
        using var block = Block();

        block.Set(Asked);
        Assert.Equal((BlockState.On, Asked), (block.Read().State, block.Read().Request));
        Assert.True(File.Exists(Note));

        block.Remove();
        Assert.Equal(BlockState.Off, block.Read().State);
        Assert.False(File.Exists(Note));
        Assert.Empty(_tools.Tables);
        Assert.All(_tools.Chains.Values, Assert.Empty);
        Assert.Equal(4, _tools.Chains.Count);
    }

    /// <summary>A helper can be ended by force right after the rules stand, and then only the note tells of them.</summary>
    [Fact]
    public void The_note_is_there_before_the_rules()
    {
        var wasThere = false;
        _tools.BeforeRules = () => wasThere = File.Exists(Note);
        using var block = Block();

        block.Set(Asked);

        Assert.True(wasThere);
    }

    [Fact]
    public void Without_a_tool_the_program_says_that_nothing_can_be_blocked()
    {
        _tools.Missing.Add("nft");
        _tools.Missing.Add("iptables");
        using var block = Block();

        Assert.Equal(HelperProblem.NoFirewallTool, Assert.Throws<HelperException>(() => block.Set(Asked)).Problem);
        Assert.False(File.Exists(Note));
    }

    [Fact]
    public void A_tool_that_this_computer_forbids_counts_as_missing()
    {
        _tools.Refusing.Add("nft");
        using var block = Block();

        block.Set(Asked);

        Assert.Empty(_tools.Tables);
        Assert.Equal("-A OUTPUT -j ONIONHOP_BLOCK", Assert.Single(_tools.Chains["ip6tables OUTPUT"]));
    }

    [Fact]
    public void The_next_helper_finds_the_block_and_what_was_asked_for()
    {
        using (var first = Block()) first.Set(Asked);
        using var second = Block();

        Assert.Equal((BlockState.On, Asked), (second.Read().State, second.Read().Request));
    }

    [Theory]
    [InlineData("policy drop", "policy accept")]
    [InlineData("jump refuse", "accept")]
    [InlineData("hook forward", "hook input")]
    public void A_block_with_other_rules_is_damaged(string old, string changed)
    {
        using var block = Block();
        block.Set(Asked);

        _tools.Tables[NftRules.BlockTable] = _tools.Tables[NftRules.BlockTable].Replace(old, changed);

        Assert.Equal((BlockState.Damaged, Asked), (block.Read().State, block.Read().Request));
    }

    [Theory]
    [InlineData("iptables OUTPUT", "ONIONHOP_BLOCK")]
    [InlineData("iptables FORWARD", "ONIONHOP_FWD")]
    [InlineData("ip6tables OUTPUT", "ONIONHOP_BLOCK")]
    [InlineData("ip6tables FORWARD", "ONIONHOP_FWD")]
    public void A_rule_in_front_of_the_block_is_found_with_iptables(string chain, string ours)
    {
        var name = chain.Split(' ')[1];
        _tools.Missing.Add("nft");
        using var block = Block();
        block.Set(Asked);

        _tools.Chains[chain].Insert(0, $"-A {name} -j ACCEPT");
        Assert.Equal(BlockState.Damaged, block.Read().State);

        block.Set(Asked);
        Assert.Equal(BlockState.On, block.Read().State);
        Assert.Equal([$"-A {name} -j {ours}", $"-A {name} -j ACCEPT"], _tools.Chains[chain]);
    }

    /// <summary>The service of nftables empties all of it when it starts.</summary>
    [Fact]
    public void A_block_that_another_program_has_taken_away_is_back_at_once_and_the_next_look_tells_of_it()
    {
        using var block = Block();
        block.Set(Asked);

        _tools.EmptyNftables();

        Assert.True(_tools.Tables.ContainsKey(NftRules.BlockTable));
        Assert.Equal(BlockState.Damaged, block.Read().State);
        Assert.Equal(BlockState.On, block.Read().State);
    }

    [Fact]
    public void Nobody_puts_a_block_back_after_its_release()
    {
        using var block = Block();
        block.Set(Asked);
        block.Remove();

        _tools.Tell($"delete table inet {NftRules.BlockTable}");

        Assert.Empty(_tools.Tables);
        Assert.Equal(0, _tools.Followed);
    }

    [Fact]
    public void A_block_from_before_is_watched_only_by_the_helper_that_may_change_something()
    {
        using (var first = Block()) first.Set(Asked);
        _isOurs = false;
        using var second = Block();
        second.Read();
        Assert.Equal(0, _tools.Followed);

        _isOurs = true;
        second.Read();
        Assert.Equal(1, _tools.Followed);
    }

    /// <summary>The user has installed nftables while a block of iptables stands.</summary>
    [Fact]
    public void Only_one_firewall_holds_a_block()
    {
        _tools.Missing.Add("nft");
        using var block = Block();
        block.Set(Asked);

        _tools.Missing.Clear();
        block.Set(Asked);

        Assert.True(_tools.Tables.ContainsKey(NftRules.BlockTable));
        Assert.All(_tools.Chains.Values, Assert.Empty);
    }

    [Fact]
    public void Rules_of_others_stay_as_they_are()
    {
        _tools.Tables["firewalld"] = "chain filter_OUTPUT { }";
        _tools.Chains["iptables OUTPUT"].Add("-A OUTPUT -j ufw-before-output");
        using var block = Block();

        block.Set(Asked);
        block.Remove();

        Assert.Equal(["firewalld"], _tools.Tables.Keys);
        Assert.Equal(["-A OUTPUT -j ufw-before-output"], _tools.Chains["iptables OUTPUT"]);
    }

    private LinuxBlock Block() => new([new NftFirewall(_tools), new IptablesFirewall(_tools, hasIpv6: true)], Note, () => _isOurs);
}
