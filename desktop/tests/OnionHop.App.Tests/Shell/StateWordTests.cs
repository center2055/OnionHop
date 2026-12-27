using OnionHop.App.Controls;
using OnionHop.App.Shell;
using OnionHop.Core.Connecting;

namespace OnionHop.App.Tests.Shell;

public sealed class StateWordTests
{
    public static TheoryData<string, Snapshot> All { get; } = new()
    {
        { "state.off Rest start.connect Ready 0 connects", Snapshots.Off },
        { "state.connecting Working start.cancel Working 0", Snapshots.NeedsPermission },
        { "state.connecting Working start.cancel Working 0", Snapshots.Preparing },
        { "state.connecting Working start.cancel Working 48", Snapshots.Connecting },
        { "state.checking Working start.cancel Working 100", Snapshots.Checking },
        { "state.connected Protected start.disconnect Protected 0", Snapshots.Connected },
        { "state.notCertain Trouble start.disconnect Working 100", Snapshots.NotCertain },
        { "state.reconnecting Trouble start.disconnect Working 100", Snapshots.NotCertain with { Tunnel = TunnelCarrying.No } },
        { "state.connected Working start.disconnect Working 100", Snapshots.Connected with { Coverage = new Coverage.SomeApps([]), Tunnel = TunnelCarrying.Yes } },
        { "state.reconnecting Trouble start.disconnect Trouble 0", Snapshots.Reconnecting },
        { "state.noInternet Trouble start.disconnect Working 0", Snapshots.NoInternet },
        { "state.failed Trouble start.connect Ready 0 connects", Snapshots.Failed },
        { "state.ended Trouble start.connect Ready 0 connects", Snapshots.Ended },
        { "state.disconnecting Rest start.disconnect Working 0 locked", Snapshots.Disconnecting },
    };

    [Theory]
    [MemberData(nameof(All))]
    public void Every_state_has_one_word_one_colour_and_one_button(string expected, Snapshot now)
    {
        var (word, start) = (StateWord.Of(now), StartView.Of(now));

        Assert.Equal(expected, $"{word.Key} {word.Tone} {start.Key} {start.Look} {start.Percent}{(start.Connects ? " connects" : "")}{(start.CanPress ? "" : " locked")}");
    }

    /// <summary>A new state that nobody has thought of here would be shown as "Disconnected".</summary>
    [Fact]
    public void No_state_is_forgotten()
    {
        var states = typeof(ConnectionState).GetNestedTypes().Where(type => type.IsSubclassOf(typeof(ConnectionState)));

        Assert.Empty(states.Except(All.Select(row => row.Data.Item2.State.GetType())));
    }

    /// <summary>#83: green although the tunnel carried nothing.</summary>
    [Theory]
    [InlineData(TunnelCarrying.NotApplicable, true)]
    [InlineData(TunnelCarrying.Yes, true)]
    [InlineData(TunnelCarrying.NotSure, false)]
    [InlineData(TunnelCarrying.No, false)]
    public void Green_is_only_for_what_is_certain(TunnelCarrying tunnel, bool isGreen)
    {
        var now = Snapshots.Connected with { Tunnel = tunnel };

        Assert.Equal((isGreen, isGreen), (StateWord.Of(now).Tone == StateTone.Protected, StartView.Of(now).Look == StartLook.Protected));
    }

    /// <summary>"There is no tunnel" is only good news for a connection that needs none (#83).</summary>
    [Fact]
    public void Apps_without_a_tunnel_are_not_called_protected() => Assert.Equal(
        [true, true, false, false],
        new Coverage[] { new Coverage.PortOnly(), new Coverage.Browser(), new Coverage.SomeApps([]), new Coverage.WholeComputer([]) }
            .Select(coverage => StateWord.IsCertain(Snapshots.Connected with { Coverage = coverage, Tunnel = TunnelCarrying.NotApplicable })));
}
