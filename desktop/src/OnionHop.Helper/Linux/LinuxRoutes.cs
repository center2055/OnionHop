using System.Globalization;
using OnionHop.Tunnel;

namespace OnionHop.Helper.Linux;

/// <summary>
/// The rules that decide which routes count. The tunnel program makes its own, and when it is ended by force the kernel keeps
/// them: a computer without IPv6 in the tunnel had no IPv6 at all then (E1). The routes themselves go with the adapter.
/// </summary>
internal sealed class LinuxRoutes(ILinuxTools tools)
{
    private const string Tool = "ip";

    private static readonly string[] Versions = ["-4", "-6"];

    public bool CanBeChanged => HasRules(Versions[0]);

    /// <summary>
    /// Whether the rules are still there. systemd-networkd removes all that it does not know when it starts anew, and from then
    /// on everything would go out past the tunnel.
    /// </summary>
    /// <exception cref="IOException">Nobody can say.</exception>
    public bool LeadIntoTunnel(bool onlySomeApps)
    {
        var numbers = Numbers(tools.Do(Tool, [Versions[0], "rule", "show"]));
        return numbers.Contains(LinuxNumbers.FirstRule) && (!onlySomeApps || numbers.Contains(LinuxNumbers.RuleForMarked));
    }

    /// <summary>For packets with our mark, which would leave past the tunnel otherwise.</summary>
    public void LeadMarkedBack()
    {
        var number = LinuxNumbers.Ours.ToString(CultureInfo.InvariantCulture);
        foreach (var version in Versions.Where(HasRules))
        {
            tools.Do(Tool, [version, "rule", "add", "pref", LinuxNumbers.RuleForMarked.ToString(CultureInfo.InvariantCulture), "fwmark", number, "lookup", number]);
        }
    }

    /// <summary>Ours and those of the tunnel program. They have numbers that nobody else uses.</summary>
    public void Remove()
    {
        foreach (var version in Versions)
        {
            // By its number each call removes one rule, and several can have the same.
            foreach (var number in Left(version)) tools.Do(Tool, [version, "rule", "del", "pref", number.ToString(CultureInfo.InvariantCulture)]);
            if (Left(version).Any()) throw new IOException("Rules for the routes of the tunnel are still there.");
        }
    }

    /// <summary>False on a computer whose kernel has no IPv6.</summary>
    private bool HasRules(string version) => tools.Run(Tool, [version, "rule", "show"]) is { ExitCode: 0, Output.Length: > 0 };

    /// <summary>Without IPv6 in the kernel the tool says no, and there are none.</summary>
    private IReadOnlyList<int> Left(string version) => Numbers((tools.Run(Tool, [version, "rule", "show"]) ?? throw new IOException("There is no ip on this computer.")).Output);

    /// <summary>Each line begins with the number, such as "7711:	from all to 198.19.255.0/30 lookup 77110".</summary>
    private static IReadOnlyList<int> Numbers(string said) =>
    [
        .. said.Split('\n')
            .Select(line => int.TryParse(line.Split(':')[0], NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0)
            .Where(number => number is >= LinuxNumbers.RuleForMarked and <= LinuxNumbers.LastRule),
    ];
}
