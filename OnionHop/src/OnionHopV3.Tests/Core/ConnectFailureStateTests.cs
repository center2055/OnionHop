using System;
using System.IO;
using System.Threading;
using OnionHopV3.Core;
using OnionHopV3.Core.Platform;
using Xunit;

namespace OnionHopV3.Tests.Core;

/// <summary>
/// Whatever ends a connect, the client must be ready for the next one. An exception before Tor was
/// started used to leave it "connecting" for good: every later connect returned at once and only a
/// restart of the program helped.
/// </summary>
public sealed class ConnectFailureStateTests : IDisposable
{
    private readonly string _folder = Path.Combine(SandboxedUserFolders.Root, Guid.NewGuid().ToString("N"));

    public ConnectFailureStateTests()
    {
        Assert.StartsWith(SandboxedUserFolders.Root, AppDirectories.LocalData);
        Directory.CreateDirectory(_folder);
    }

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch { }
    }

    // A canceled token keeps these off the network: the connectivity check and the download both give up at once.
    private static async Task<List<OnionHopClient.StatusUpdate>> ConnectCanceledAsync(OnionHopClient client)
    {
        var updates = new List<OnionHopClient.StatusUpdate>();
        void Collect(object? sender, OnionHopClient.StatusUpdate update) => updates.Add(update);
        client.StatusUpdated += Collect;
        await client.ConnectAsync(new OnionHopConnectOptions(), new CancellationToken(canceled: true));
        client.StatusUpdated -= Collect;
        return updates;
    }

    [Fact]
    public async Task Canceling_during_the_component_check_leaves_the_client_ready_for_the_next_connect()
    {
        // Never disposed: that would look for a helper of a real session and stop its tunnel.
        var client = new OnionHopClient(_folder);

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var updates = await ConnectCanceledAsync(client);

            Assert.True(updates[0].IsConnecting);
            Assert.False(updates[^1].IsConnecting);
            Assert.False(updates[^1].IsConnected);
            Assert.Equal("Disconnected", updates[^1].ConnectionStatus);
            Assert.Equal("Connection canceled.", updates[^1].StatusMessage);
        }
    }
}
