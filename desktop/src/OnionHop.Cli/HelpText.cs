using OnionHop.Core;

namespace OnionHop.Cli;

/// <summary>Made from the tables of the commands and options, so it cannot forget one.</summary>
internal static class HelpText
{
    private const string Program = Contracts.Programs.ShortName;

    public static IEnumerable<string> Overview() =>
    [
        $"Use: {Program} <command>    or only {Program} for a prompt that takes the same commands",
        "",
        "Commands:",
        .. Command.All.Where(command => !command.ComesLater).Select(command => Row($"{command.Name} {command.Arguments}".Trim(), command.Help)),
        "",
        "Options of connect. What you leave out is taken from the settings of OnionHop:",
        .. ConnectOptions.All.Where(option => option.Help.Length > 0).SelectMany(Of),
        "",
        "Examples:",
        Row($"{Program} connect", "OnionHop finds a way by itself"),
        Row($"{Program} connect --mode tun", "the whole computer through a tunnel, only on Windows until now"),
        Row($"{Program} connect --bridge-type snowflake", "Snowflake first"),
        Row($"{Program} connect --proxy-scope local --lan-interface wlan0", "a router that shares Tor in its own Wi-Fi"),
        "",
        "It ends with 0 after a connection that you ended, 1 if something did not work, also if the proxy of the system could",
        "not be put back, 2 after a typing mistake and 130 if you stopped it before it was connected. A service should not",
        "start it again after 2. After 1 the block of a tunnel can still stand, so that nothing gets out past Tor by surprise:",
        $"`{Program} disconnect` lifts it.",
    ];

    /// <summary>Null: there is no such command.</summary>
    public static IEnumerable<string>? Of(string word) => Command.Find(word) switch
    {
        null => word.Equals("all", StringComparison.OrdinalIgnoreCase) ? Overview() : null,
        { ComesLater: true } later => [NotYet(later)],
        { Name: "connect" } connect => [$"connect [options]: {connect.Help}", "", .. ConnectOptions.All.Where(option => option.Help.Length > 0).SelectMany(Of)],
        var command => [$"{command.Name} {command.Arguments}".Trim() + $": {command.Help}"],
    };

    public static string NotYet(Command command) => $"`{command.Name}` is not in this preview of OnionHop 4 yet. In OnionHop 3 it still works.";

    private static IEnumerable<string> Of(Option option) => [$"  --{option.Name} <{option.Values}>", $"      {option.Help}"];

    private static string Row(string name, string help) => name.Length < 26 ? $"  {name,-26}{help}" : $"  {name}{Environment.NewLine}  {"",-26}{help}";
}
