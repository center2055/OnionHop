using System.Runtime.Versioning;
using OnionHop.Tunnel;

namespace OnionHop.Helper.Linux;

/// <summary>
/// Gives the tunnel program the group by which the firewall lets it out. A process can only change its own group, so the helper
/// starts itself once more, takes the group there and becomes the tunnel program. The helper stays without the sign, or its own
/// question for a name could get past the tunnel.
/// </summary>
internal static class SignedStart
{
    private const string Word = "with-sign";

    public static IReadOnlyList<string> Line(string program, IReadOnlyList<string> arguments) => [Word, program, .. arguments];

    public static bool IsMeant(IReadOnlyList<string> arguments) => arguments is [Word, _, ..];

    /// <exception cref="IOException">Somebody else than the helper has started this, or it does not work. Otherwise it does not return.</exception>
    [SupportedOSPlatform("linux")]
    public static void Become(IReadOnlyList<string> arguments)
    {
        // Whoever may start the helper as root may not start any program in this way.
        var parent = LinuxNative.Parent();
        if (Processes.FileOf(parent) is not { } file || file != Processes.FileOf(Environment.ProcessId) || LinuxNative.StatusOf($"/proc/{parent}").Owner != 0) throw new IOException("Only the helper gives this sign.");
        LinuxNative.EnterGroup(LinuxNumbers.Ours);
        LinuxNative.Become(arguments[1], [.. arguments.Skip(2)]);
    }
}
