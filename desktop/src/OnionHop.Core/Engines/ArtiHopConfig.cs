using System.Globalization;
using System.Text;

namespace OnionHop.Core.Engines;

/// <summary>
/// What ArtiHop is told at the start. Its arguments are visible to everybody on the computer, so everything that has a path
/// or a bridge in it stands in a file.
/// </summary>
internal static class ArtiHopConfig
{
    /// <summary>
    /// Two relays, which is what ArtiHop is there for. With a bridge three, because exits refuse connections that come
    /// straight from a bridge.
    /// </summary>
    public static IReadOnlyList<string> Arguments(EngineStart start, string file) =>
    [
        "--mode", start.Bridges.IsEmpty ? "short-2" : "normal",
        "--socks", $"{SocksListeners.Of(start)[0]}",
        "--control", "127.0.0.1:0",
        "--exit-country", start.Route.Exit is Connecting.RelayPin.Country { Code: var code } ? code.ToLowerInvariant() : "auto",
        "--log", "artihop=info,arti_client=info,tor_proto=warn,tor_circmgr=info",
        "--bridges-config", file,
    ];

    /// <summary>In the form of Arti. Only what the user has chosen, the rest is left to it.</summary>
    /// <param name="start">What was chosen.</param>
    /// <param name="data">The folder for what it remembers.</param>
    /// <param name="lyrebird">The full path of the bridge program.</param>
    public static string Write(EngineStart start, string data, string lyrebird)
    {
        List<string> lines = ["[storage]", $"state_dir = {Path("state")}", $"cache_dir = {Path("cache")}"];
        if (start.Options.CircuitMinutes is > 0 and var minutes)
        {
            lines.AddRange(["[circuit_timing]", string.Create(CultureInfo.InvariantCulture, $"max_dirtiness = \"{minutes} minutes\"")]);
        }

        if (start.Options.Padding is { } padding) lines.AddRange(["[channel]", $"padding = \"{(padding ? "normal" : "none")}\""]);
        if (!start.Options.AllowedPorts.IsDefaultOrEmpty && start.Bridges.IsEmpty)
        {
            lines.AddRange(["[path_rules]", $"reachable_addrs = [{string.Join(", ", start.Options.AllowedPorts.Select(port => string.Create(CultureInfo.InvariantCulture, $"\"*:{port}\"")))}]"]);
        }

        if (!start.Bridges.IsEmpty)
        {
            lines.AddRange(["[bridges]", "enabled = true", $"bridges = [{string.Join(", ", start.Bridges.Select(bridge => Text(bridge.Raw)))}]"]);
            lines.AddRange(["[[bridges.transports]]", $"protocols = [{string.Join(", ", TransportPrograms.Names.Select(Text))}]", $"path = {Literal(lyrebird)}"]);
        }

        return string.Join('\n', lines) + "\n";

        string Path(string name) => Literal(System.IO.Path.Combine(data, name));
    }

    /// <summary>It is needed only while ArtiHop runs, and has the bridges in it.</summary>
    public static void Delete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The next start writes over it.
        }
    }

    /// <summary>Otherwise Arti puts something else for a $ or a ~ in the name of a folder.</summary>
    private static string Literal(string path) => $"{{ literal = {Text(path)} }}";

    private static string Text(string value)
    {
        var text = new StringBuilder("\"");
        foreach (var c in value)
        {
            if (c is '"' or '\\') text.Append('\\').Append(c);
            else if (char.IsControl(c)) text.Append(CultureInfo.InvariantCulture, $"\\u{(int)c:X4}");
            else text.Append(c);
        }

        return text.Append('"').ToString();
    }
}
