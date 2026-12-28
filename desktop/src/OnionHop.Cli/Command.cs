using System.Collections.Immutable;

namespace OnionHop.Cli;

/// <summary>One command. All of 3.13 have a line here, with all their names.</summary>
/// <param name="Name">In the words of the help.</param>
/// <param name="OtherNames">What people and scripts type too.</param>
/// <param name="Arguments">For the help, such as "[seconds]".</param>
/// <param name="Help">One line.</param>
internal sealed record Command(string Name, ImmutableArray<string> OtherNames, string Arguments, string Help)
{
    /// <summary>3.x has it and this preview does not. Whoever asks for it is told so.</summary>
    public bool ComesLater { get; init; }

    /// <summary>In the order of the help.</summary>
    public static ImmutableArray<Command> All { get; } =
    [
        new("connect", ["c"], "[options]", "connect to Tor and keep the connection until you end it"),
        new("disconnect", ["stop", "d"], "", "disconnect, and clean up what a crashed OnionHop has left"),
        new("status", ["s"], "", "how the connection stands"),
        new("watch", ["w"], "[seconds]", "the same again and again, every 2 seconds if you do not say more"),
        new("newnym", ["identity", "n"], "", "a new route through Tor"),
        new("exit-country", ["exitcountry"], "<country|auto>", "another exit country, without a new connection"),
        new("proxy", [], "<on|off>", "set or clear the proxy of the system while you are connected"),
        new("update-bridges", ["refresh-bridges"], "", "load new lists of public bridges, through Tor if you are connected"),
        new("scan", [], "<kind|custom> [count] [--use] [--json]", "test which bridges answer in this network, for example scan obfs4 50. custom: your own. --use: connect with those that answer"),
        new("tor-only", ["toronly"], "<on|off|status>", "Windows: let only Tor reach the internet, also while disconnected (needs the rights of an administrator)"),
        new("json", [], "[on|off]", "one JSON object in each line instead of text"),
        new("logs", [], "[on|off]", "show what Tor and OnionHop say, without bridges and addresses"),
        new("version", ["-v", "--version"], "", "the version"),
        new("help", ["--help", "-h", "?"], "[command]", "this text"),
        new("quit", ["exit", "q"], "", "disconnect and leave"),
        Later("ip"),
        Later("bridges", "bridge-types"),
        Later("reachability", "race"),
        Later("countries", "country", "locations"),
        Later("snowflake", "sf"),
        Later("plan"),
        Later("config"),
        Later("deps", "dependencies"),
        Later("clear", "cls"),
    ];

    /// <summary>Null: there is no such command.</summary>
    public static Command? Find(string word) =>
        All.FirstOrDefault(command => command.OtherNames.Prepend(command.Name).Contains(word.Trim(), StringComparer.OrdinalIgnoreCase));

    /// <summary>As a shell does it: blanks separate, and what stands in quotes belongs together.</summary>
    public static ImmutableArray<string> Split(string line)
    {
        var words = ImmutableArray.CreateBuilder<string>();
        var (word, isQuoted) = ("", false);
        foreach (var sign in line)
        {
            if (sign == '"')
            {
                isQuoted = !isQuoted;
            }
            else if (!isQuoted && char.IsWhiteSpace(sign))
            {
                if (word.Length > 0) words.Add(word);
                word = "";
            }
            else
            {
                word += sign;
            }
        }

        if (word.Length > 0) words.Add(word);
        return words.ToImmutable();
    }

    private static Command Later(string name, params ImmutableArray<string> otherNames) => new(name, otherNames, "", "") { ComesLater = true };
}
