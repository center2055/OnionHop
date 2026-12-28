using System.Text.Json;
using OnionHop.Helper;
using OnionHop.Helper.Windows;

namespace OnionHop.Tests.Helper;

/// <summary>What the filters let through, worked out as Windows does it. The machines of GitHub show the same with real packets.</summary>
public sealed class BlockPlanTests
{
    private const string Box = "sing-box", Browser = "browser", Mail = "mail", Names = "names";
    private const string OutThere = "203.0.113.9", OutThereV6 = "2001:db8::9";
    private const ulong Tunnel = 7;

    private static readonly BlockRequest Everything = new(Box, Tunnel, AllowLocalNetwork: true, Only: null);
    private static readonly BlockRequest OnlyMail = Everything with { Only = new([Mail], Names) };

    /// <summary>As many as were on the machines of the experiment.</summary>
    [Fact]
    public void The_filters_are_those_of_the_experiment()
    {
        Assert.Equal(25, BlockPlan.Build(Everything with { Adapter = 0, AllowLocalNetwork = false }).Count);
        Assert.Equal(33, BlockPlan.Build(Everything with { AllowLocalNetwork = false }).Count);
        Assert.Equal(44, BlockPlan.Build(Everything).Count);
    }

    /// <summary>By its key every later helper finds a filter, also one of another version.</summary>
    [Fact]
    public void Every_filter_has_a_key_of_its_own_that_never_changes()
    {
        foreach (var request in new[] { Everything, OnlyMail })
        {
            var filters = BlockPlan.Build(request);
            Assert.Equal(filters.Count, filters.Select(filter => filter.Key).Distinct().Count());
        }

        Assert.Equal(new Guid("4235e616-a9cb-aa3e-39d8-fdb7d3f0213a"), BlockPlan.Build(Everything)[0].Key);
    }

    [Theory]
    [InlineData(OutThere, 443)]
    [InlineData(OutThereV6, 443)]
    [InlineData(OutThere, 53)]
    [InlineData("198.18.0.7", 443)]
    public void With_the_whole_computer_nothing_leaves_but_the_tunnel(string address, ushort port)
    {
        foreach (var adapter in new[] { 0UL, Tunnel })
        {
            var filters = BlockPlan.Build(Everything with { Adapter = adapter });

            // Also a program that ties itself to the real adapter, and an answer to somebody outside.
            Assert.False(FilterWalk.LetsThrough(filters, new(Browser, Attempt.RealAdapter, address, port)));
            Assert.False(FilterWalk.LetsThrough(filters, new(Browser, Attempt.RealAdapter, address, port) { Protocol = 17 }));
            Assert.False(FilterWalk.LetsThrough(filters, new(Browser, Attempt.RealAdapter, address, port) { IsIncoming = true }));
            Assert.False(FilterWalk.LetsThrough(filters, new(Names, Attempt.RealAdapter, address, port)));
            Assert.Equal(adapter == Tunnel, FilterWalk.LetsThrough(filters, new(Browser, Tunnel, address, port)));
            Assert.True(FilterWalk.LetsThrough(filters, new(Box, Attempt.RealAdapter, address, port)));
        }
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    public void Programs_on_this_computer_always_reach_each_other(string address)
    {
        foreach (var request in new[] { Everything with { AllowLocalNetwork = false }, OnlyMail with { AllowLocalNetwork = false } })
        {
            Assert.True(FilterWalk.LetsThrough(BlockPlan.Build(request), new(Mail, 1, address, 9050)));
            Assert.True(FilterWalk.LetsThrough(BlockPlan.Build(request), new(Mail, 1, address, 53)));
        }
    }

    [Theory]
    [InlineData("192.168.1.20", 631, true)]
    [InlineData("fe80::20", 631, true)]
    [InlineData("239.255.255.250", 1900, true)]
    // The router and whoever listens there must not see names.
    [InlineData("192.168.1.1", 53, false)]
    [InlineData("fe80::1", 53, false)]
    [InlineData("192.168.1.1", 853, false)]
    // Looks like an address at home, and means a site.
    [InlineData("fd6f:6e69:6f6e::7", 443, false)]
    public void Devices_at_home_are_open_but_not_for_names(string address, ushort port, bool isOpen)
    {
        var attempt = new Attempt(Mail, Attempt.RealAdapter, address, port) { Protocol = 17 };

        Assert.Equal(isOpen, FilterWalk.LetsThrough(BlockPlan.Build(Everything), attempt));
        Assert.Equal(isOpen, FilterWalk.LetsThrough(BlockPlan.Build(OnlyMail), attempt));
        Assert.False(FilterWalk.LetsThrough(BlockPlan.Build(Everything with { AllowLocalNetwork = false }), attempt));
        Assert.False(FilterWalk.LetsThrough(BlockPlan.Build(OnlyMail with { AllowLocalNetwork = false }), attempt));
    }

    /// <summary>Without them the computer would lose its address some hours after the block came, and the tunnel with it.</summary>
    [Fact]
    public void The_computer_keeps_its_address()
    {
        var filters = BlockPlan.Build(Everything with { AllowLocalNetwork = false });

        Assert.True(FilterWalk.LetsThrough(filters, new(Names, Attempt.RealAdapter, "255.255.255.255", 67) { Protocol = 17, LocalPort = 68 }));
        Assert.True(FilterWalk.LetsThrough(filters, new(Names, Attempt.RealAdapter, "ff02::1:2", 547) { Protocol = 17, LocalPort = 546 }));
        Assert.True(FilterWalk.LetsThrough(filters, new("system", Attempt.RealAdapter, "ff02::1", 0) { Protocol = 58, LocalPort = 135 }));
        Assert.True(FilterWalk.LetsThrough(filters, new("system", Attempt.RealAdapter, "fe80::1", 0) { Protocol = 58, LocalPort = 134, IsIncoming = true }));

        // And no other question with ICMP.
        Assert.False(FilterWalk.LetsThrough(filters, new("ping", Attempt.RealAdapter, OutThereV6, 0) { Protocol = 58, LocalPort = 128 }));
    }

    [Fact]
    public void What_this_computer_passes_on_for_others_goes_through_the_tunnel_or_nowhere()
    {
        var filters = BlockPlan.Build(Everything);

        Assert.False(FilterWalk.LetsThrough(filters, new("phone", 5, OutThere, 443) { ForwardedTo = Attempt.RealAdapter }));
        Assert.False(FilterWalk.LetsThrough(filters, new("phone", 5, OutThereV6, 443) { ForwardedTo = Attempt.RealAdapter }));
        Assert.True(FilterWalk.LetsThrough(filters, new("phone", 5, OutThere, 443) { ForwardedTo = Tunnel }));
        Assert.True(FilterWalk.LetsThrough(filters, new("phone", 5, "192.168.1.20", 631) { ForwardedTo = Attempt.RealAdapter }));
        Assert.False(FilterWalk.LetsThrough(BlockPlan.Build(Everything with { AllowLocalNetwork = false }), new("phone", 5, "192.168.1.20", 631) { ForwardedTo = Attempt.RealAdapter }));
    }

    /// <summary>A program that ties itself to an adapter or an address gets past the tunnel, as some torrent programs do.</summary>
    [Fact]
    public void With_some_apps_only_the_chosen_ones_are_tied_to_the_tunnel()
    {
        var filters = BlockPlan.Build(OnlyMail);

        Assert.False(FilterWalk.LetsThrough(filters, new(Mail, Attempt.RealAdapter, OutThere, 443)));
        Assert.False(FilterWalk.LetsThrough(filters, new(Mail, Attempt.RealAdapter, OutThereV6, 443)));
        Assert.False(FilterWalk.LetsThrough(filters, new(Mail, Attempt.RealAdapter, OutThere, 443) { IsIncoming = true }));
        Assert.False(FilterWalk.LetsThrough(filters, new(Mail, Attempt.RealAdapter, "fd6f:6e69:6f6e::7", 443)));
        Assert.True(FilterWalk.LetsThrough(filters, new(Mail, Tunnel, OutThere, 443)));

        Assert.True(FilterWalk.LetsThrough(filters, new(Browser, Attempt.RealAdapter, OutThere, 443)));
        Assert.True(FilterWalk.LetsThrough(filters, new(Browser, Attempt.RealAdapter, OutThere, 53)));
        Assert.True(FilterWalk.LetsThrough(filters, new("phone", 5, OutThere, 443) { ForwardedTo = Attempt.RealAdapter }));
        Assert.True(FilterWalk.LetsThrough(filters, new(Box, Attempt.RealAdapter, OutThere, 443)));
    }

    /// <summary>Windows looks up names for all programs in one place, so nobody can tell those of a chosen program apart.</summary>
    [Fact]
    public void With_some_apps_Windows_asks_for_names_only_in_the_tunnel()
    {
        foreach (var request in new[] { OnlyMail, Everything with { Only = new([], Names) } })
        {
            var filters = BlockPlan.Build(request);

            Assert.False(FilterWalk.LetsThrough(filters, new(Names, Attempt.RealAdapter, "192.168.1.1", 53) { Protocol = 17 }));
            Assert.False(FilterWalk.LetsThrough(filters, new(Names, Attempt.RealAdapter, OutThere, 853)));
            Assert.True(FilterWalk.LetsThrough(filters, new(Names, Tunnel, "198.19.255.2", 53) { Protocol = 17 }));
            Assert.True(FilterWalk.LetsThrough(filters, new(Names, Attempt.RealAdapter, OutThere, 443)));
        }
    }

    /// <summary>Whoever has chosen a folder with all programs has chosen the tunnel program too, and everything would stand still.</summary>
    [Fact]
    public void The_tunnel_program_gets_out_even_if_it_is_among_the_chosen_ones() =>
        Assert.True(FilterWalk.LetsThrough(BlockPlan.Build(OnlyMail with { Only = new([Mail, Box], Names) }), new(Box, Attempt.RealAdapter, OutThere, 443)));

    [Fact]
    public void What_is_stored_beside_the_block_is_read_back_as_the_same()
    {
        foreach (var request in new[] { Everything, OnlyMail })
        {
            var stored = JsonSerializer.SerializeToUtf8Bytes(request, BlockJson.Default.BlockRequest);

            Assert.Equal(request, JsonSerializer.Deserialize(stored, BlockJson.Default.BlockRequest));
        }

        Assert.NotEqual(OnlyMail, OnlyMail with { Only = new([Browser], Names) });
        Assert.NotEqual(OnlyMail, Everything);
    }
}
