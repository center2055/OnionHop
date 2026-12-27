using OnionHop.Core.Connecting;

namespace OnionHop.Core.Bridges.Testing;

/// <summary>What a bridge test needs from outside.</summary>
internal sealed record TestParts(
    // Opens the connections.
    TestDoor Door,
    ServerCheck Servers,
    // Makes the handshake of obfs4.
    Func<CancellationToken, Task<BridgeProgram>> StartProgram,
    // Whether any of these STUN servers answers, see UdpCheck.
    Func<IReadOnlyList<string>, CancellationToken, Task<bool>> UdpGetsOut,
    TimeProvider Time)
{
    /// <summary>The real ones.</summary>
    /// <param name="proxy">The proxy of the user. Whether UDP gets out through it is not known, so it is not in the way.</param>
    /// <param name="startProgram">Starts the bridge program.</param>
    /// <param name="time">For the limits.</param>
    public static TestParts Of(UpstreamProxy? proxy, Func<CancellationToken, Task<BridgeProgram>> startProgram, TimeProvider time)
    {
        var door = TestDoor.ToInternet(proxy);
        var udp = new UdpCheck(PublicInternet.Holds, time);
        return new TestParts(door, new ServerCheck(door), startProgram, proxy is null ? udp.AnybodyAnswersAsync : (_, _) => Task.FromResult(true), time);
    }
}
