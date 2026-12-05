using System;
using System.IO;
using System.Linq;
using OnionHopV3.Core;
using OnionHopV3.Core.Services;
using Xunit;

namespace OnionHopV3.Tests.Services;

public sealed class SmartConnectMemoryTests : IDisposable
{
    private readonly string _tempFile = Path.Combine(Path.GetTempPath(), $"sc-memory-{Guid.NewGuid():N}.json");

    public void Dispose()
    {
        try { if (File.Exists(_tempFile)) File.Delete(_tempFile); } catch { }
        var failures = Path.Combine(Path.GetDirectoryName(_tempFile)!, Path.GetFileNameWithoutExtension(_tempFile) + "-failures.json");
        try { if (File.Exists(failures)) File.Delete(failures); } catch { }
    }

    [Fact]
    public void BuildNetworkKey_uses_country_and_ipv4_16_prefix()
    {
        Assert.Equal("AZ/31.171", SmartConnectMemory.BuildNetworkKey("az", "31.171.101.214"));
        // Same /16, different host -> same key (survives a dynamic-IP change within the ISP region).
        Assert.Equal("AZ/31.171", SmartConnectMemory.BuildNetworkKey("AZ", "31.171.100.182"));
    }

    [Fact]
    public void BuildNetworkKey_null_when_nothing_usable()
    {
        Assert.Null(SmartConnectMemory.BuildNetworkKey(null, null));
        Assert.Null(SmartConnectMemory.BuildNetworkKey(null, "not-an-ip"));
    }

    [Fact]
    public void BuildNetworkKey_tells_networks_apart_by_gateway_when_the_address_is_unknown()
    {
        // Where the address lookups are blocked, a home router and a phone's hotspot in the same
        // country used to share one memory (#89).
        Assert.Equal("IR/gw:192.168.8.1", SmartConnectMemory.BuildNetworkKey("IR", null, "192.168.8.1"));
        Assert.NotEqual(
            SmartConnectMemory.BuildNetworkKey("IR", null, "192.168.8.1"),
            SmartConnectMemory.BuildNetworkKey("IR", null, "192.168.43.1"));
    }

    [Fact]
    public void BuildNetworkKey_prefers_the_public_address_over_the_gateway()
    {
        Assert.Equal("IR/5.22", SmartConnectMemory.BuildNetworkKey("IR", "5.22.1.1", "192.168.8.1"));
        Assert.Equal("IR/?", SmartConnectMemory.BuildNetworkKey("IR", null, null));
    }

    [Fact]
    public void Records_and_recalls_a_success()
    {
        var memory = new SmartConnectMemory(_tempFile);
        var key = SmartConnectMemory.BuildNetworkKey("AZ", "31.171.101.214");

        Assert.Null(memory.TryGet(key));
        memory.RecordSuccess(key, "snowflake", useBridges: true);

        var entry = memory.TryGet(key);
        Assert.NotNull(entry);
        Assert.Equal("snowflake", entry!.Transport);
        Assert.True(entry.UseBridges);
    }

    [Fact]
    public void Persists_across_instances()
    {
        var key = SmartConnectMemory.BuildNetworkKey("IR", "5.22.1.1");
        new SmartConnectMemory(_tempFile).RecordSuccess(key, "webtunnel", true);

        var reloaded = new SmartConnectMemory(_tempFile).TryGet(key);
        Assert.Equal("webtunnel", reloaded!.Transport);
    }

    [Fact]
    public void Invalidate_forgets_an_entry()
    {
        var memory = new SmartConnectMemory(_tempFile);
        var key = SmartConnectMemory.BuildNetworkKey("RU", "95.1.2.3");
        memory.RecordSuccess(key, "obfs4", true);

        memory.Invalidate(key);

        Assert.Null(memory.TryGet(key));
    }

    [Fact]
    public void Failures_are_remembered_per_network_and_cleared_by_a_success()
    {
        var iran = SmartConnectMemory.BuildNetworkKey("IR", "5.22.1.1");
        var russia = SmartConnectMemory.BuildNetworkKey("RU", "95.1.2.3");
        var memory = new SmartConnectMemory(_tempFile);

        memory.RecordFailure(iran, "obfs4");
        memory.RecordFailure(iran, "direct");

        Assert.Equal(["direct", "obfs4"], new SmartConnectMemory(_tempFile).GetRecentlyFailedTransports(iran).Order());
        Assert.Empty(memory.GetRecentlyFailedTransports(russia));

        memory.RecordSuccess(iran, "obfs4", useBridges: true);

        Assert.Equal(["direct"], memory.GetRecentlyFailedTransports(iran));
    }

    [Fact]
    public void A_failure_of_the_remembered_winner_stops_leading_with_it()
    {
        // #98: "direct" had worked on this network before, then stopped carrying traffic, and every
        // connect kept trying it first because the failure did not touch the remembered winner.
        var key = SmartConnectMemory.BuildNetworkKey("IR", "151.238.1.1");
        var memory = new SmartConnectMemory(_tempFile);
        memory.RecordSuccess(key, "direct", useBridges: false);

        memory.RecordFailure(key, "direct");

        Assert.Null(memory.TryGet(key));
        Assert.Null(new SmartConnectMemory(_tempFile).TryGet(key));
    }

    [Fact]
    public void A_failure_of_another_transport_keeps_the_remembered_winner()
    {
        var key = SmartConnectMemory.BuildNetworkKey("IR", "151.238.1.1");
        var memory = new SmartConnectMemory(_tempFile);
        memory.RecordSuccess(key, "webtunnel", useBridges: true);

        memory.RecordFailure(key, "obfs4");

        Assert.Equal("webtunnel", memory.TryGet(key)!.Transport);
    }
}

public sealed class DemoteRecentlyFailedTests
{
    [Fact]
    public void Failed_transports_move_to_the_back_in_their_order()
    {
        var strategies = SmartConnectAdvisor.BuildStrategiesForRisk(
            new OnionHopConnectOptions(),
            SmartConnectAdvisor.RiskLevel.Restricted,
            ["webtunnel", "snowflake", "obfs4"]);
        var before = strategies.Select(s => s.Name).ToList();

        var demoted = SmartConnectAdvisor.DemoteRecentlyFailed(
            strategies,
            new System.Collections.Generic.HashSet<string> { "webtunnel", "obfs4" });

        var names = demoted.Select(s => s.Name).ToList();
        Assert.Equal(["bridge:webtunnel", "bridge:obfs4"], names.TakeLast(2));
        Assert.Equal(before.Where(n => n is not ("bridge:webtunnel" or "bridge:obfs4")), names.SkipLast(2));
    }
}

public sealed class PromoteRememberedStrategyTests
{
    private static System.Collections.Generic.IReadOnlyList<SmartConnectAdvisor.Strategy> Severe()
        => SmartConnectAdvisor.BuildStrategiesForRisk(
            new OnionHopConnectOptions(),
            SmartConnectAdvisor.RiskLevel.Severe,
            CensorshipProfiles.GetPreferredTransports("CN"));

    [Fact]
    public void Promotes_remembered_bridge_to_front()
    {
        var strategies = Severe();
        Assert.Contains(strategies, s => s.Name == "bridge:obfs4");
        Assert.NotEqual("bridge:obfs4", strategies[0].Name); // not already first

        var promoted = SmartConnectAdvisor.PromoteRememberedStrategy(strategies, "obfs4");

        Assert.Equal("bridge:obfs4", promoted[0].Name);
        // Same set, just reordered.
        Assert.Equal(strategies.Count, promoted.Count);
        Assert.Equal(
            strategies.Select(s => s.Name).OrderBy(n => n),
            promoted.Select(s => s.Name).OrderBy(n => n));
    }

    [Fact]
    public void Unknown_remembered_transport_is_a_noop()
    {
        var strategies = Severe();
        var promoted = SmartConnectAdvisor.PromoteRememberedStrategy(strategies, "nonexistent");
        Assert.Same(strategies, promoted);
    }

    [Fact]
    public void GetStrategyTransport_strips_bridge_prefix()
    {
        var strategies = Severe();
        var bridge = strategies.First(s => s.Name.StartsWith("bridge:"));
        Assert.Equal(bridge.Name["bridge:".Length..], SmartConnectAdvisor.GetStrategyTransport(bridge));
    }
}
