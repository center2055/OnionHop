using System.Collections.Immutable;
using System.Globalization;
using System.Net;
using OnionHop.Core.Connecting;
using OnionHop.Core.Engines;
using OnionHop.Core.Runtime;

namespace OnionHop.Core.TorControl;

/// <summary>What the configuration needs besides the wishes of the user. The owner is the process that Tor must not outlive.</summary>
internal sealed record TorPlace(SystemKind System, EngineFolders Folders, int Owner, string PasswordHash);

/// <summary>
/// Writes the whole configuration of Tor. It goes through the standard input, because every user of a computer can read
/// the arguments of a program. The order was tried with a real Tor: if the text is cut anywhere, Tor refuses it or
/// keeps its network switched off, but never goes out without the bridges. What Tor would refuse is refused here.
/// </summary>
internal static class TorrcWriter
{
    /// <exception cref="ReasonException">Tor would not take this, or not do what the user has chosen.</exception>
    public static string Write(EngineStart start, TorPlace place)
    {
        var bridges = !start.Bridges.IsEmpty;
        // Tor refuses both together. To leave out the choice without a word would be worse.
        Refuse(bridges && start.Route.First is not null, ReasonCode.PinnedFirstRelayUnavailable, "With a bridge the bridge is the first relay");
        Refuse(start.UpstreamProxy?.Kind == UpstreamProxyKind.Https && TransportPrograms.HasSnowflake(start), ReasonCode.UpstreamProxyFailed, "Snowflake cannot go through an HTTPS proxy");
        Refuse(start.Share?.OnlyOn is { IsIPv6LinkLocal: true }, ReasonCode.ConfigRefused, "Tor cannot listen on an address that is only valid on one adapter");

        List<string> lines = ["DisableNetwork 1"];
        if (bridges) lines.Add("UseBridges 1");
        lines.AddRange(
        [
            $"__OwningControllerProcess {Text(place.Owner)}",
            "__ReloadTorrcOnSIGHUP 0",
            "ControlPort 127.0.0.1:auto",
            $"HashedControlPassword {place.PasswordHash}",
        ]);
        lines.AddRange(SocksListeners.Of(start).Select(listener => $"SocksPort {listener}"));
        lines.AddRange(["ClientOnly 1", "AvoidDiskWrites 1", "DormantCanceledByStartup 1", "Log notice stdout"]);
        lines.AddRange(PathLines(place));
        lines.AddRange(OptionLines(start.Options, bridges));
        if (start.UpstreamProxy is { } proxy) lines.AddRange(ProxyLines(proxy, TransportPrograms.AreNeeded(start.Bridges)));
        if (start.Route.First is { } first) lines.Add($"EntryNodes {Relays(first)}");
        // Conflux is quicker, but one connection then has two circuits, and one request in ten still leaves in the old country
        // after a change (measured). So it is off only for those who choose an exit.
        if (start.Route.Exit is { } exit) lines.AddRange(["ConfluxEnabled 0", $"ExitNodes {Relays(exit)}", "StrictNodes 1"]);
        if (bridges) lines.Add($"ClientTransportPlugin {TransportPrograms.PluginLine(start, place.System)}");
        lines.AddRange(start.Bridges.Select(bridge => $"Bridge {bridge.Raw}"));
        return string.Join('\n', lines) + "\n";
    }

    /// <summary>A country or a single relay, in the form of ExitNodes and EntryNodes.</summary>
    public static string Relays(RelayPin pin)
    {
        switch (pin)
        {
            case RelayPin.Country { Code: { Length: 2 } code } when code.All(char.IsAsciiLetter):
                return $"{{{code.ToLowerInvariant()}}}";
            case RelayPin.Relay { Fingerprint: var text } when text.TrimStart('$') is { Length: 40 } fingerprint && fingerprint.All(char.IsAsciiHexDigit):
                return $"${fingerprint.ToUpperInvariant()}";
            default:
                throw new ReasonException(new Reason(ReasonCode.ConfigRefused, "Neither a country nor the fingerprint of a relay"));
        }
    }

    /// <summary>
    /// On Windows Tor opens files with functions that know only the letters of the system's language, and a user can be
    /// called anything. So Tor runs in its data folder there and sees no full path at all. Elsewhere it runs in its own
    /// folder, because it looks for the bridge program only from the work folder.
    /// </summary>
    private static ImmutableArray<string> PathLines(TorPlace place) => place.System == SystemKind.Windows
        ?
        [
            "DataDirectory .",
            $"GeoIPFile {QuotedText.Write($@"..\{Contracts.Folders.Tor}\geoip")}",
            $"GeoIPv6File {QuotedText.Write($@"..\{Contracts.Folders.Tor}\geoip6")}",
        ]
        : [$"DataDirectory {QuotedText.Write(place.Folders.Data)}", "GeoIPFile geoip", "GeoIPv6File geoip6"];

    private static IEnumerable<string> OptionLines(TorOptions options, bool bridges)
    {
        if (options.Ipv6 is { } ipv6) yield return $"ClientUseIPv6 {OnOff(ipv6)}";
        if (options.Padding is { } padding) yield return $"ConnectionPadding {OnOff(padding)}";
        if (options.CircuitMinutes > 0) yield return $"MaxCircuitDirtiness {Text(options.CircuitMinutes * 60)}";

        // With bridges Tor goes only to their addresses, and those have to be allowed on any port. New ones can come while it runs.
        if (bridges || options.AllowedPorts.IsDefaultOrEmpty) yield break;
        Refuse(options.AllowedPorts.Any(port => port is < 1 or > 65535), ReasonCode.ConfigRefused, "A port has to be between 1 and 65535");
        yield return $"ReachableAddresses {string.Join(',', options.AllowedPorts.Distinct().Select(port => $"*:{Text(port)}"))}";
    }

    private static IEnumerable<string> ProxyLines(UpstreamProxy proxy, bool forProgram)
    {
        Refuse(Uri.CheckHostName(proxy.Host) == UriHostNameType.Unknown, ReasonCode.UpstreamProxyFailed, "The proxy has no valid name or address");
        Refuse(proxy.Port is < 1 or > 65535, ReasonCode.UpstreamProxyFailed, "The proxy has no valid port");
        var host = IPAddress.TryParse(proxy.Host, out var address) ? new IPEndPoint(address, proxy.Port).ToString() : $"{proxy.Host}:{Text(proxy.Port)}";
        var (user, password) = (proxy.User ?? "", proxy.Password ?? "");
        Refuse(user.Length == 0 && password.Length > 0, ReasonCode.UpstreamProxyFailed, "The proxy has a password without a user name");
        Refuse((user + password).Any(char.IsControl), ReasonCode.UpstreamProxyFailed, "The user name or password of the proxy has a sign that nobody can type");
        Refuse(proxy.Kind == UpstreamProxyKind.Https && user.Contains(':', StringComparison.Ordinal), ReasonCode.UpstreamProxyFailed, "The user name of an HTTPS proxy cannot have a colon");
        // Tor puts both as they are into the address that it gives the bridge program, and a sign such as / or % breaks that.
        if (forProgram) (user, password) = (Uri.EscapeDataString(user), Uri.EscapeDataString(password));

        if (proxy.Kind == UpstreamProxyKind.Https)
        {
            yield return $"HTTPSProxy {host}";
            if (user.Length == 0) yield break;
            Refuse(Bytes(user) + Bytes(password) > 510, ReasonCode.UpstreamProxyFailed, "The user name and password of the proxy are too long");
            yield return $"HTTPSProxyAuthenticator {QuotedText.Write($"{user}:{password}")}";
            yield break;
        }

        yield return $"Socks5Proxy {host}";
        if (user.Length == 0) yield break;
        Refuse(password.Length == 0, ReasonCode.UpstreamProxyFailed, "A SOCKS proxy with a user name also needs a password");
        Refuse(Bytes(user) > 255 || Bytes(password) > 255, ReasonCode.UpstreamProxyFailed, "The user name or password of the proxy is too long");
        yield return $"Socks5ProxyUsername {QuotedText.Write(user)}";
        yield return $"Socks5ProxyPassword {QuotedText.Write(password)}";
    }

    private static void Refuse(bool condition, ReasonCode code, string detail)
    {
        if (condition) throw new ReasonException(new Reason(code, detail));
    }

    private static int Bytes(string text) => System.Text.Encoding.UTF8.GetByteCount(text);

    private static string OnOff(bool value) => value ? "1" : "0";

    private static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);
}
