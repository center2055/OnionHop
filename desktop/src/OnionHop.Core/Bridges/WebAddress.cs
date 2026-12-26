using System.Text.RegularExpressions;

namespace OnionHop.Core.Bridges;

/// <summary>
/// Reads the web addresses and host names inside of bridge lines. Uri is not used, because it repairs damaged addresses that
/// the bridge programs then refuse.
/// </summary>
internal static partial class WebAddress
{
    /// <summary>The host of an http or https address. Null if it is none.</summary>
    public static string? HostOf(string? address) => address is not null && Web().Match(address) is { Success: true } web ? web.Groups["host"].Value : null;

    public static bool IsHostName(string text) => HostName().IsMatch(text);

    [GeneratedRegex(@"^(?i:https?)://(?<host>[A-Za-z0-9](?:[A-Za-z0-9.-]*[A-Za-z0-9])?|\[[0-9A-Fa-f:.]+\])(?::[0-9]{1,5})?(?:[/?](?:[A-Za-z0-9._~:/?@!$&'()*+,;=-]|%[0-9A-Fa-f]{2})*)?\z")]
    private static partial Regex Web();

    [GeneratedRegex(@"^[A-Za-z0-9](?:[A-Za-z0-9.-]*[A-Za-z0-9])?\z")]
    private static partial Regex HostName();
}
