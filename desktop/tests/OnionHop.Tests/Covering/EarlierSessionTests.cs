using Microsoft.Extensions.Time.Testing;
using OnionHop.Core.Connecting;
using OnionHop.Core.Covering;
using OnionHop.Tests.Fakes;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Covering;

/// <summary>What the uninstaller and "onionhop disconnect" undo without a connection of their own.</summary>
public sealed class EarlierSessionTests
{
    private readonly CallLog _calls = new();
    private readonly FakeTimeProvider _time = new();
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

    /// <summary>A second helper may not touch that connection, so a question for a password would lead to nothing. The uninstaller has to know of it.</summary>
    [Theory]
    [InlineData(true, null)]
    [InlineData(false, ReasonCode.NotUndone)]
    public async Task The_block_of_a_connection_in_another_window_stays_and_nobody_is_asked_for_rights(bool sparesOthers, ReasonCode? answer)
    {
        _helper.LeaveBlock();
        _helper.HasOther = true;

        var undo = UndoAsync(sparesOthers);
        await PassAsync(undo, () => { });

        Assert.Equal(answer, (await undo)?.Code);
        Assert.DoesNotContain("ask for rights", _calls.All);
    }

    /// <summary>Its helper still puts back the tunnel then, and at its end the block is left.</summary>
    [Fact]
    public async Task The_block_of_an_app_that_was_killed_a_moment_ago_is_taken_away_when_its_helper_has_ended()
    {
        _helper.LeaveBlock();
        _helper.HasOther = true;
        var began = _time.GetUtcNow();

        var undo = UndoAsync();
        await PassAsync(undo, () => _helper.HasOther = _time.GetUtcNow() - began < TimeSpan.FromSeconds(6));

        Assert.Null(await undo);
        Assert.Equal("repair", _calls.All[^1]);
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

    /// <summary>A preview lives beside an OnionHop 3. The other one takes its place, so nobody is left who could remove it.</summary>
    [Theory]
    [InlineData(true, "proxy is as before")]
    [InlineData(false, "repair, also OnionHop 3")]
    public async Task Only_what_takes_the_place_of_3_x_removes_what_that_has_left(bool isPreview, string last)
    {
        _helper.HasOldVersionLeft = true;

        Assert.Null(await UndoAsync(sparesOldVersion: isPreview));

        Assert.Equal(last, _calls.All[^1]);
    }

    private Task<Reason?> UndoAsync(bool sparesOthers = false, bool sparesOldVersion = false) =>
        EarlierSession.UndoAsync(_proxy, _helper, _time, sparesOthers, sparesOldVersion, TestContext.Current.CancellationToken);

    private Task PassAsync(Task work, Action after) => Patience.UntilAsync(() =>
    {
        if (work.IsCompleted) return true;
        _time.Advance(TimeSpan.FromSeconds(0.5));
        after();
        return false;
    });
}
