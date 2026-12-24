using OnionHop.Core;

namespace OnionHop.App;

/// <summary>
/// 3.x starts this file with administrator rights to get its helper. On some computers a task does it at every logon,
/// and that task points to V4 after an update.
/// </summary>
public static class OldHelperCall
{
    private static readonly string[] Arguments =
        [Contracts.OldVersion.HelperArgument, Contracts.OldVersion.HelperDaemonArgument, Contracts.OldVersion.HelperPipeArgument];

    /// <summary>3.x ignored upper and lower case and took the arguments in any order.</summary>
    public static bool IsOne(IEnumerable<string> args) => args.Any(arg => Arguments.Contains(arg, StringComparer.OrdinalIgnoreCase));
}
