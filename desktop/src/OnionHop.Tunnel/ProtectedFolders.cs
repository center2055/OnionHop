namespace OnionHop.Tunnel;

/// <summary>
/// Where on Windows the programs lie that run as administrator. Nobody else can write there. App, helper and setup have to
/// agree about it.
/// </summary>
/// <param name="ProgramFiles">The folder of Windows for programs. The parameter is for tests.</param>
public sealed record ProtectedFolders(string ProgramFiles)
{
    public const string HelperName = "OnionHopHelper.exe";
    public const string TunnelProgramName = "sing-box.exe";

    private string Home => Path.Combine(ProgramFiles, "OnionHop");

    /// <summary>One folder for each version of OnionHop.</summary>
    public string Core => Path.Combine(Home, "core");

    public string CoreOfThisVersion => Path.Combine(Core, ThisVersion.ToString());

    /// <summary>The journal, and the configuration of the tunnel. Only administrators can read it.</summary>
    public string HelperData => Path.Combine(Home, "helper");

    /// <summary>With three numbers, as in the name of a package.</summary>
    public static Version ThisVersion { get; } = Version.Parse(typeof(ProtectedFolders).Assembly.GetName().Version!.ToString(3));
}
