using OnionHop.Core.Computer;
using OnionHop.Platform.Linux;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Platform;

/// <summary>What the app sees at its start of a helper that is gone, without any rights.</summary>
public sealed class LinuxTracesTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("onionhop-test-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>Without the button for its block a computer stays offline, so nothing may hide that (3.8.3).</summary>
    [Theory]
    [InlineData(false, false, false, false, false)]
    [InlineData(true, false, false, true, false)]
    [InlineData(true, false, true, false, false)]
    [InlineData(false, true, false, false, true)]
    [InlineData(true, true, false, true, true)]
    [InlineData(true, true, true, false, true)]
    public void A_block_is_seen_always_and_the_rest_of_a_tunnel_only_without_a_helper(bool hasJournal, bool hasBlock, bool isAtWork, bool needsRepair, bool isBlocked)
    {
        var folders = new LinuxFolders(_root);
        Directory.CreateDirectory(folders.HelperData);
        if (hasJournal) File.WriteAllText(folders.Journal, "");
        if (hasBlock) File.WriteAllText(folders.BlockNote, "");

        Assert.Equal(new HelperTraces(needsRepair, isBlocked, BlocksOnlyApps: false, TorOnlyState.Off) { IsAtWork = isAtWork }, LinuxTraces.Look(folders, () => isAtWork));
    }
}
