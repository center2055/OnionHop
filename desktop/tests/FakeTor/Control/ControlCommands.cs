using System.Collections.Frozen;
using FakeTor.Configuration;

namespace FakeTor.Control;

/// <summary>The commands after the login, each with Tor's own words for what is wrong.</summary>
internal sealed class ControlCommands(FakeTorProcess tor, ControlSession session)
{
    private static readonly FrozenSet<string> KnownEvents = new[]
    {
        "CIRC", "CIRC_MINOR", "STREAM", "ORCONN", "BW", "DEBUG", "INFO", "NOTICE", "WARN", "ERR", "NEWDESC", "ADDRMAP", "DESCCHANGED", "NS",
        "STATUS_GENERAL", "STATUS_CLIENT", "STATUS_SERVER", "GUARD", "STREAM_BW", "CLIENTS_SEEN", "NEWCONSENSUS", "BUILDTIMEOUT_SET", "SIGNAL",
        "CONF_CHANGED", "CONN_BW", "CELL_STATS", "CIRC_BW", "TRANSPORT_LAUNCHED", "HS_DESC", "HS_DESC_CONTENT", "NETWORK_LIVENESS",
        "EXTENDED", "AUTHDIR_NEWDESCS",
    }.ToFrozenSet();

    /// <summary>The reply. Events that the command causes follow it.</summary>
    public string Run(string verb, string arguments) => verb switch
    {
        "GETINFO" => GetInfo(Words(arguments)),
        "GETCONF" => GetConf(Words(arguments)),
        "SETCONF" => SetConf(ControlText.Pairs(arguments), "SETCONF"),
        // RESETCONF without a value sets the standard. FakeTor keeps no standards apart, so that is the same as SETCONF.
        "RESETCONF" => SetConf(ControlText.Pairs(arguments), "RESETCONF"),
        "SETEVENTS" => SetEvents(Words(arguments.ToUpperInvariant())),
        "SIGNAL" => Signal(arguments),
        "CLOSECIRCUIT" => CloseCircuit(Words(arguments)),
        "TAKEOWNERSHIP" => SetOwner(true),
        "DROPOWNERSHIP" => SetOwner(false),
        _ => ControlText.End(510, $"Unrecognized command \"{verb}\""),
    };

    private string GetInfo(string[] keys)
    {
        var values = new List<string>();
        var unknown = new List<string>();
        foreach (string key in keys)
        {
            var (value, problem) = tor.Info.Get(key);
            if (problem is not null)
                return ControlText.End(551, problem);
            if (value is null)
                unknown.Add($"Unrecognized key \"{key}\"");
            else
                values.Add(ControlText.Value(key, value));
        }
        return unknown.Count > 0 ? ControlText.Lines(552, unknown) : string.Concat(values) + ControlText.Ok;
    }

    private string GetConf(string[] words)
    {
        var lines = new List<string>();
        var unknown = new List<string>();
        foreach (string word in words)
        {
            if (OptionTable.Find(word, tor.Log.Warn) is not { } name)
                unknown.Add($"Unrecognized configuration key \"{word}\"");
            else
                lines.AddRange(tor.Options.All(name) is { Count: > 0 } values ? values.Select(value => $"{name}={Quoted(value)}") : [name]);
        }
        if (unknown.Count > 0)
            return ControlText.Lines(552, unknown);
        return lines.Count > 0 ? ControlText.Lines(250, lines) : ControlText.Ok;
    }

    private string SetConf(List<ConfigLine>? pairs, string command)
    {
        if (pairs is null)
            return ControlText.End(512, $"Bad arguments to {command}: Cannot parse keyword argument(s)");
        try
        {
            tor.Change(pairs);
            return ControlText.Ok;
        }
        catch (RefusedException e)
        {
            return e.Refusal switch
            {
                Refusal.UnknownOption => ControlText.End(552, $"Unrecognized option: {e.Message}"),
                Refusal.BadValue => ControlText.End(513, $"Unacceptable option value: {e.Message}"),
                Refusal.NotWhileRunning => ControlText.End(553, $"Transition not allowed: {e.Message}"),
                _ => ControlText.End(553, $"Unable to set option: {e.Message}"),
            };
        }
    }

    private string SetEvents(string[] types)
    {
        if (types.FirstOrDefault(type => !KnownEvents.Contains(type)) is { } unknown)
            return ControlText.End(552, $"Unrecognized event \"{unknown}\"");
        session.Events = types.ToHashSet();
        return ControlText.Ok;
    }

    private string Signal(string name)
    {
        switch (name.ToUpperInvariant())
        {
            case "SHUTDOWN" or "INT":
                tor.Log.Notice("Interrupt: exiting cleanly.");
                tor.End(0, tidy: true);
                break;
            case "HALT" or "TERM":
                tor.Terminate();
                break;
            case "NEWNYM":
                tor.Network.RequestNewNym();
                break;
            case "RELOAD" or "HUP" or "DUMP" or "USR1" or "DEBUG" or "USR2" or "CLEARDNSCACHE" or "HEARTBEAT" or "ACTIVE" or "DORMANT":
                break;
            default:
                return ControlText.End(552, $"Unrecognized signal code \"{name}\"");
        }
        return ControlText.Ok;
    }

    private string CloseCircuit(string[] words)
    {
        if (words.Length == 0)
            return ControlText.End(512, "Bad arguments to CLOSECIRCUIT: Need at least 1 argument(s)");
        return tor.Network.CloseCircuit(words[0]) ? ControlText.Ok : ControlText.End(552, $"Unknown circuit \"{words[0]}\"");
    }

    private string SetOwner(bool isOwner)
    {
        session.IsOwner = isOwner;
        return ControlText.Ok;
    }

    /// <summary>Tor puts a value in quotes only if a torrc could not have it without them.</summary>
    private static string Quoted(string value) => value.StartsWith('"') || value.Any(c => c is '#' or < ' ' or > '~') ? QuotedText.Write(value) : value;

    private static string[] Words(string arguments) => arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries);
}
