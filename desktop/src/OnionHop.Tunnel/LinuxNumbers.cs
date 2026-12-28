namespace OnionHop.Tunnel;

/// <summary>
/// The numbers by which a Linux computer knows what belongs to the tunnel. All of them are our own. Other programs bring the
/// same tunnel program and leave its usual numbers in place (table 2022, rules from 9000 on), so theirs are never touched.
/// </summary>
public static class LinuxNumbers
{
    /// <summary>
    /// The group of the running tunnel program, by which the firewall lets it out, the mark on packets that are led back into
    /// the tunnel, and the routing table. No system has a group with this number.
    /// </summary>
    public const int Ours = 77110;

    /// <summary>The routing rule for packets with the mark. It comes before those of the tunnel program.</summary>
    public const int RuleForMarked = 7710;

    /// <summary>The tunnel program takes about ten from here on.</summary>
    public const int FirstRule = 7711;

    public const int LastRule = 7730;
}
