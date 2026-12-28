using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace OnionHop.Tunnel;

/// <summary>
/// Everything the app can ask of the helper. It handles one command after the other and answers each with exactly one
/// <see cref="HelperEvent.Welcome"/>, <see cref="HelperEvent.Done"/> or <see cref="HelperEvent.Failed"/>, in the same order.
/// So a late answer is never taken for the answer to a newer command.
/// </summary>
[JsonPolymorphic]
[JsonDerivedType(typeof(Hello), nameof(Hello))]
[JsonDerivedType(typeof(StartTunnel), nameof(StartTunnel))]
[JsonDerivedType(typeof(StopTunnel), nameof(StopTunnel))]
[JsonDerivedType(typeof(ReleaseBlock), nameof(ReleaseBlock))]
[JsonDerivedType(typeof(TorReady), nameof(TorReady))]
[JsonDerivedType(typeof(SetTorOnly), nameof(SetTorOnly))]
[JsonDerivedType(typeof(Repair), nameof(Repair))]
[JsonDerivedType(typeof(Quit), nameof(Quit))]
public abstract record HelperCommand
{
    private HelperCommand() { }

    /// <summary>The first command. Carries no secret, because the app does not know yet who has connected to its pipe.</summary>
    public sealed record Hello(int Protocol) : HelperCommand;

    /// <summary>While a tunnel runs: take the new plan. With <paramref name="Block"/> nothing leaves past the tunnel, from before it starts.</summary>
    public sealed record StartTunnel(RoutingPlan Plan, bool Block) : HelperCommand;

    public sealed record StopTunnel(bool KeepBlock) : HelperCommand;

    public sealed record ReleaseBlock : HelperCommand;

    /// <summary>
    /// Whether Tor can answer. For a country or a range the address of a site has to be looked up through Tor first. While Tor
    /// is not ready nobody waits for that, or no program would find a name. Not ready until the app says so, kept when the
    /// tunnel program starts again, and forgotten when the tunnel is stopped or could not be started.
    /// </summary>
    public sealed record TorReady(bool Ready) : HelperCommand;

    /// <summary>
    /// Windows only: the firewall lets no program out but these, also without a connection and after a restart. Again while it
    /// is on: takes these programs instead of the ones before.
    /// </summary>
    public sealed record SetTorOnly(bool On, ImmutableArray<string> EnginePaths) : HelperCommand;

    /// <summary>Undo what an earlier session has left behind, and what an OnionHop 3 has left if the user knows of it.</summary>
    public sealed record Repair(bool OfOldVersion) : HelperCommand;

    public sealed record Quit : HelperCommand;
}
