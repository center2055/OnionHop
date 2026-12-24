using System.Net;
using FakeTor.Scripts;

namespace FakeTor.Configuration;

/// <summary>Lists of relays such as in ExitNodes: {country}, fingerprint, nickname or address.</summary>
internal static class RelayList
{
    /// <summary>The first entry that Tor could not read, or null.</summary>
    public static string? FirstBroken(string list) => Entries(list).FirstOrDefault(entry =>
        !IsFingerprint(entry) && !IsNickname(entry) && !IsCountry(entry) && !IsAddress(entry));

    public static bool Names(string list, TorRelay relay) => Entries(list).Any(entry =>
        entry.Equals("{" + relay.Country + "}", StringComparison.OrdinalIgnoreCase)
        || entry.TrimStart('$').Equals(relay.Fingerprint, StringComparison.OrdinalIgnoreCase)
        || entry.Equals(relay.Nickname, StringComparison.OrdinalIgnoreCase)
        || entry == relay.Address);

    public static bool IsFingerprint(string text) => text.TrimStart('$') is { Length: 40 } hex && hex.All(char.IsAsciiHexDigit);

    private static string[] Entries(string list) => list.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    private static bool IsNickname(string text) => text.Length <= 19 && text.All(char.IsAsciiLetterOrDigit);

    private static bool IsCountry(string text) => text.Length == 4 && text[0] == '{' && text[3] == '}';

    private static bool IsAddress(string text) => IPAddress.TryParse(text, out _) || IPNetwork.TryParse(text, out _);
}
