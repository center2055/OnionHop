using System.Globalization;

namespace OnionHop.Helper.Linux;

/// <summary>What even root may not do in some containers.</summary>
internal static class LinuxRights
{
    /// <summary>The number that Linux has for the right to look at the programs of others (SYS_PTRACE).</summary>
    private const int LookAtOthers = 19;

    /// <summary>
    /// The tunnel program asks Linux which program a connection belongs to. Without an answer it cannot tell Tor from the rest
    /// and leads Tor into itself, and Tor never connects.
    /// </summary>
    /// <param name="status">What Linux says about this process. The rights are in it as one hexadecimal number.</param>
    /// <returns>Null: nothing is missing.</returns>
    public static string? WhyNoTunnel(string status)
    {
        const string line = "CapEff:";
        var number = status.Split('\n').First(text => text.StartsWith(line, StringComparison.Ordinal))[line.Length..].Trim();
        return (ulong.Parse(number, NumberStyles.HexNumber, CultureInfo.InvariantCulture) & (1UL << LookAtOthers)) != 0
            ? null
            : "Even root may not see here which program a connection belongs to, so Tor could not get past the tunnel. A container needs the right SYS_PTRACE for that, with Docker --cap-add SYS_PTRACE.";
    }
}
