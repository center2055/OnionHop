using System;
using System.IO;
using System.Reflection;
using System.Threading;
using OnionHopV3.Core;
using OnionHopV3.Core.Services;
using Xunit;
using Strategy = OnionHopV3.Core.Services.SmartConnectAdvisor.Strategy;

namespace OnionHopV3.Tests.Services;

/// <summary>
/// Smart Connect remembers for two days which ways into Tor failed on a network. It used to count every
/// failure, so a declined permission prompt or a tunnel that did not start pushed the bridges that work
/// there to the end of the list and made it forget the one that had worked last.
/// </summary>
public sealed class SmartConnectSessionTests
{
    private const string Network = "IR/5.22";
    private static readonly Strategy Snowflake =
        new("bridge:snowflake", "plan", new OnionHopConnectOptions { UseTorBridges = true, SelectedBridgeType = "snowflake" });

    private readonly string _folder = Path.Combine(SandboxedUserFolders.Root, Guid.NewGuid().ToString("N"));
    private readonly SmartConnectMemory _memory;
    private readonly OnionHopClient _client;
    private readonly SmartConnectSession _session;

    public SmartConnectSessionTests()
    {
        Directory.CreateDirectory(_folder);
        _memory = new SmartConnectMemory(Path.Combine(_folder, "memory.json"));
        _memory.RecordSuccess(Network, "snowflake", useBridges: true);
        _client = new OnionHopClient(_folder);
        _session = new SmartConnectSession(_client, new SmartConnectAdvisor(), _memory);
        typeof(SmartConnectSession).GetField("_networkKey", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(_session, Network);
    }

    [Fact]
    public async Task A_failure_before_Tor_was_started_is_not_held_against_the_bridges()
    {
        // The canceled token ends the connect in the component check, before Tor and off the network.
        await _client.ConnectAsync(Snowflake.Options, new CancellationToken(canceled: true));

        Assert.False(_session.RecordAttempt(Snowflake, TimeSpan.FromSeconds(1)));
        _session.RecordAllFailed();

        Assert.Empty(_memory.GetRecentlyFailedTransports(Network));
        Assert.Equal("snowflake", _memory.TryGet(Network)?.Transport);
    }

    [Fact]
    public void A_bridge_that_does_not_get_through_is_still_remembered_as_failed()
    {
        Assert.False(_client.FailedOutsideTor);

        Assert.False(_session.RecordAttempt(Snowflake, TimeSpan.FromSeconds(45)));
        _session.RecordAllFailed();

        Assert.Contains("snowflake", _memory.GetRecentlyFailedTransports(Network));
        Assert.Null(_memory.TryGet(Network));
    }
}
