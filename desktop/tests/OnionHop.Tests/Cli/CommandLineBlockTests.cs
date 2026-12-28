using OnionHop.Core.Connecting;
using static OnionHop.Core.Contracts;

namespace OnionHop.Tests.Cli;

/// <summary>The block with "connect --mode tun": it is there before Tor, and only the user lifts it (3.8.3).</summary>
public sealed class CommandLineBlockTests : IAsyncDisposable
{
    private readonly CliBench _bench = new();

    public ValueTask DisposeAsync() => _bench.DisposeAsync();

    [Fact]
    public async Task The_block_stands_before_Tor_starts_and_goes_with_the_end_that_the_user_wants()
    {
        var run = _bench.StartAsync("connect", "--mode", "tun");
        await _bench.SeesAsync("Connected. Press Ctrl+C");

        Assert.InRange(Array.IndexOf(_bench.Calls.All, "start tunnel with block"), 0, Array.IndexOf(_bench.Calls.All, "start Tor") - 1);
        Assert.Contains("The block stands: nothing reaches the internet past the tunnel.\n", _bench.Output, StringComparison.Ordinal);
        Assert.Contains("This block ends when you disconnect.\n", _bench.Output, StringComparison.Ordinal);

        _bench.Stop();
        Assert.Equal(ExitCodes.Success, await run.InTimeAsync());
        Assert.False(_bench.Connection.Helper.IsBlocking);
        Assert.Contains("The block is lifted.\n", _bench.Output, StringComparison.Ordinal);
        Assert.Empty(_bench.Errors);
    }

    /// <summary>Nobody sits in front of a service, so nobody has said that programs may go out past Tor now.</summary>
    [Fact]
    public async Task A_connect_that_fails_ends_with_1_and_leaves_the_block_and_says_how_to_lift_it()
    {
        _bench.Engine.OnStart = _ => throw new ReasonException(new Reason(ReasonCode.EngineMissing));

        Assert.Equal(ExitCodes.Failure, await _bench.RunAsync("connect", "--mode", "tun"));

        Assert.True(_bench.Connection.Helper.IsBlocking);
        Assert.Contains("stop tunnel, keep block", _bench.Calls.All);
        Assert.DoesNotContain("release block", _bench.Calls.All);
        Assert.EndsWith("This computer has no internet. The command disconnect lifts it.\n", _bench.Errors, StringComparison.Ordinal);
    }

    /// <summary>Whoever stops it is there and wants the internet back.</summary>
    [Fact]
    public async Task A_signal_while_it_connects_lifts_the_block()
    {
        _bench.Engine.Script = session => session.Report(10);
        var run = _bench.StartAsync("connect", "--mode", "tun");
        await _bench.SeesAsync("10 percent");
        Assert.True(_bench.Connection.Helper.IsBlocking);

        _bench.Stop();
        Assert.Equal(ExitCodes.Stopped, await run.InTimeAsync());
        Assert.False(_bench.Connection.Helper.IsBlocking);
    }

    /// <summary>He has pressed Ctrl+C in the same moment, so he is there, and nothing may be left behind.</summary>
    [Fact]
    public async Task A_signal_while_it_fails_lifts_the_block_too()
    {
        _bench.Engine.OnStart = _ => throw new ReasonException(new Reason(ReasonCode.EngineMissing));
        _bench.Connection.Service.Changed += shot =>
        {
            if (shot.State is ConnectionState.Failed) _bench.Stop();
        };

        await _bench.RunAsync("connect", "--mode", "tun");

        Assert.False(_bench.Connection.Helper.IsBlocking);
    }

    [Theory]
    [InlineData("disconnect")]
    [InlineData("quit")]
    public async Task After_a_failure_at_the_prompt_the_user_lifts_it(string word)
    {
        _bench.Engine.OnStart = _ => throw new ReasonException(new Reason(ReasonCode.EngineMissing));

        Assert.Equal(ExitCodes.Success, await _bench.TypeAsync("connect --mode tun", "status", word));

        Assert.Contains("  Block       : on\n", _bench.Output, StringComparison.Ordinal);
        Assert.False(_bench.Connection.Helper.IsBlocking);
        Assert.Contains("release block", _bench.Calls.All);
    }

    /// <summary>A block that nobody can lift is told as what it is, and a script hears it too.</summary>
    [Fact]
    public async Task A_block_that_cannot_be_lifted_ends_with_1()
    {
        _bench.Connection.Helper.AnswerToRelease = new Reason(ReasonCode.BlockNotReleased);
        _bench.Engine.OnStart = _ => throw new ReasonException(new Reason(ReasonCode.EngineMissing));

        Assert.Equal(ExitCodes.Failure, await _bench.TypeAsync("connect --mode tun", "quit"));

        Assert.Contains("The block could not be lifted. This computer has no internet. To try it again, start OnionHop once more and type disconnect.\n", _bench.Errors, StringComparison.Ordinal);
    }

    /// <summary>The words about --mode proxy would help nobody here.</summary>
    [Theory]
    [InlineData(ReasonCode.AdminDeclined)]
    [InlineData(ReasonCode.NoRightsHere)]
    public async Task Without_rights_the_block_of_an_earlier_session_stays_and_one_sentence_says_what_to_do(ReasonCode code)
    {
        _bench.OnCleanUp = () => Task.FromResult<Reason?>(new Reason(code));

        Assert.Equal(ExitCodes.Failure, await _bench.RunAsync("disconnect"));

        Assert.Equal("A block or a part of a tunnel is still on this computer. To take it away, start this in a terminal that runs as administrator, or say yes when the system asks.\n", _bench.Errors);
    }

    /// <summary>Nothing reaches Tor through an old block, so it is lifted, or the new one takes its place.</summary>
    [Theory]
    [InlineData("tun")]
    [InlineData("proxy")]
    public async Task A_block_that_was_left_does_not_keep_the_next_connect_away_from_Tor(string mode)
    {
        _bench.Connection.Helper.LeaveBlock();

        var run = _bench.StartAsync("connect", "--mode", mode);
        await _bench.SeesAsync("Connected. Press Ctrl+C");
        Assert.Equal(mode == "tun", _bench.Connection.Helper.IsBlocking);

        _bench.Stop();
        Assert.Equal(ExitCodes.Success, await run.InTimeAsync());
        Assert.False(_bench.Connection.Helper.IsBlocking);
    }
}
