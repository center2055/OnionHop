using OnionHop.Core.Connecting;
using OnionHop.Core.Covering;
using OnionHop.Tests.Fakes;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Covering;

/// <summary>What the uninstaller and "onionhop disconnect" undo without a connection of their own.</summary>
public sealed class EarlierSessionTests
{
    private readonly CallLog _calls = new();
    private readonly FakeSystemProxy _proxy;
    private readonly FakeTunnelHost _helper;

    public EarlierSessionTests() => (_proxy, _helper) = (new(_calls), new(_calls));

    [Fact]
    public async Task Where_nothing_is_left_nobody_is_asked_for_rights()
    {
        Assert.Null(await UndoAsync());

        Assert.Equal(["restore proxy", "proxy is as before"], _calls.All);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task A_tunnel_or_a_block_that_is_left_is_taken_away(bool hasTunnel, bool hasBlock)
    {
        _helper.HasLeft = hasTunnel;
        if (hasBlock) _helper.LeaveBlock();

        Assert.Null(await UndoAsync());

        Assert.Equal("repair", _calls.All[^1]);
    }

    /// <summary>A block closes the whole internet, and a proxy that stands only stops some browsers.</summary>
    [Fact]
    public async Task A_proxy_that_stays_is_told_and_the_block_goes_all_the_same()
    {
        _helper.LeaveBlock();
        _proxy.OnRestore = () => throw new IOException("The registry is closed.");

        Assert.Equal(ReasonCode.NotUndone, (await UndoAsync())?.Code);
        Assert.Equal("repair", _calls.All[^1]);
    }

    [Fact]
    public async Task What_the_helper_could_not_undo_is_told()
    {
        _helper.LeaveBlock();
        _helper.AnswerToRepair = new Reason(ReasonCode.BlockNotReleased);

        Assert.Equal(ReasonCode.BlockNotReleased, (await UndoAsync())?.Code);
    }

    /// <summary>The uninstaller calls this. Afterwards nobody could switch it off (#94, 3.13).</summary>
    [Theory]
    [InlineData(TorOnlyState.On)]
    [InlineData(TorOnlyState.Damaged)]
    public async Task A_Tor_only_mode_ends_with_the_program_94(TorOnlyState mode)
    {
        _helper.Switch(mode);

        Assert.Null(await EarlierSession.EndTorOnlyAsync(_helper, TestContext.Current.CancellationToken));

        Assert.Equal(["ask for rights", "Tor-only off"], _calls.All);
        Assert.Equal(TorOnlyState.Off, _helper.Look().TorOnly);
    }

    [Fact]
    public async Task Without_a_Tor_only_mode_nobody_is_asked_for_rights()
    {
        Assert.Null(await EarlierSession.EndTorOnlyAsync(_helper, TestContext.Current.CancellationToken));

        Assert.Empty(_calls.All);
    }

    private Task<Reason?> UndoAsync() => EarlierSession.UndoAsync(_proxy, _helper, TestContext.Current.CancellationToken);
}
