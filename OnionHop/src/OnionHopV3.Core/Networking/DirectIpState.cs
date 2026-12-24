using System;

namespace OnionHopV3.Core.Networking;

/// <summary>
/// What is known about this computer's own public address, the one it has without Tor. Home shows it
/// while disconnected, and the tunnel check compares against it (#83). Immutable and without any
/// network access, so when to ask again can be tested. Never log it: it holds real addresses.
/// </summary>
internal sealed record DirectIpState
{
    public static readonly DirectIpState Unknown = new();

    /// <summary>Waits before asking again after the first, second and third failure. Then it stops.</summary>
    internal static readonly TimeSpan[] RetryDelays =
        [TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60)];

    /// <summary>How old an address may be to serve as the tunnel check's baseline.</summary>
    internal static readonly TimeSpan BaselineAge = TimeSpan.FromMinutes(5);

    /// <summary>From this age on, opening the window asks again: the provider can change the address unnoticed.</summary>
    internal static readonly TimeSpan OldAge = TimeSpan.FromMinutes(10);

    public string? Ip { get; private init; }

    /// <summary>The adapters the lookup was made on, see <see cref="LanAddressFinder.GetNetworkFingerprint"/>.</summary>
    public string? Network { get; private init; }

    public DateTime SeenUtc { get; private init; }
    public DateTime CheckedUtc { get; private init; }
    public int Failures { get; private init; }
    public bool Running { get; private init; }

    /// <summary>The address Home may show: none once the latest lookup failed.</summary>
    public string? Shown => Failures == 0 ? Ip : null;

    /// <summary>A lookup starts. An address from another network is dropped.</summary>
    public DirectIpState Starting(string network) =>
        IsOn(network)
            ? this with { Running = true }
            : new DirectIpState { Network = network, Running = true };

    /// <summary>A lookup ended; <paramref name="ip"/> is null when it failed. Ignored when the network changed since.</summary>
    public DirectIpState Finished(string network, string? ip, DateTime nowUtc)
    {
        if (!IsOn(network))
        {
            return this;
        }

        return string.IsNullOrWhiteSpace(ip)
            ? this with { Running = false, CheckedUtc = nowUtc, Failures = Failures + 1 }
            : this with { Running = false, CheckedUtc = nowUtc, SeenUtc = nowUtc, Ip = ip, Failures = 0 };
    }

    /// <summary>A lookup ended but its answer cannot be used, because a tunnel started meanwhile.</summary>
    public DirectIpState Abandoned(string network) =>
        IsOn(network) ? this with { Running = false } : this;

    public bool IsBaselineFor(string network, DateTime nowUtc) =>
        Ip != null && IsOn(network) && nowUtc - SeenUtc <= BaselineAge;

    /// <summary>Whether the regular check has to ask: nothing known, another network, or a retry is due.</summary>
    public bool LookupDue(string network, DateTime nowUtc)
    {
        if (!IsOn(network))
        {
            return true;
        }

        if (Running)
        {
            return false;
        }

        if (Failures == 0)
        {
            return Ip == null;
        }

        return Failures <= RetryDelays.Length && nowUtc - CheckedUtc >= RetryDelays[Failures - 1];
    }

    /// <summary>Whether the last answer is old enough to ask again when the window is opened.</summary>
    public bool IsOld(DateTime nowUtc) =>
        !Running
        && CheckedUtc != default
        && nowUtc - CheckedUtc >= (Failures > 0 ? RetryDelays[^1] : OldAge);

    private bool IsOn(string network) => string.Equals(network, Network, StringComparison.Ordinal);
}
