using OnionHop.Tunnel;

namespace OnionHop.Helper;

/// <summary>What the tunnel program says about its start and its end. The texts are those of sing-box 1.14.9.</summary>
internal sealed class CoreLines(Action<HelperEvent> say)
{
    private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The adapter stands, and names are answered.</summary>
    public Task Started => _started.Task;

    public CoreProblem Problem { get; private set; }

    /// <summary>The last error, or the last line at all.</summary>
    public string Last { get; private set; } = "It said nothing.";

    private bool _lastIsError;

    public void Add(string line)
    {
        say(new HelperEvent.LogLine(HelperEvent.LogLine.OfTheProgram + line));
        if (line.Contains("sing-box started", StringComparison.Ordinal)) _started.TrySetResult();

        var isError = line.Contains("FATAL", StringComparison.Ordinal) || line.Contains("ERROR", StringComparison.Ordinal);
        if (isError || !_lastIsError) (Last, _lastIsError) = (line, isError);

        // A program that ends says why in its last line.
        if (line.Contains("FATAL", StringComparison.Ordinal)) Problem = ProblemOf(line);
    }

    /// <summary>Behind its own words the program puts those of Windows, and they are in the language of Windows.</summary>
    private static CoreProblem ProblemOf(string line)
    {
        const string adapter = "configure tun interface: ";
        var at = line.IndexOf(adapter, StringComparison.Ordinal);
        if (at < 0) return line.Contains("decode config", StringComparison.Ordinal) || line.Contains("initialize ", StringComparison.Ordinal) ? CoreProblem.ConfigRefused : CoreProblem.Unknown;

        var step = line[(at + adapter.Length)..];
        if (step.StartsWith("set ipv6 address", StringComparison.Ordinal)) return CoreProblem.Ipv6AddressRefused;

        // Linux names the address instead, such as "add address fdfe:dcba:9876::1/126: permission denied".
        const string add = "add address ";
        if (step.StartsWith(add, StringComparison.Ordinal)) return step[add.Length..].Split('/')[0].Contains(':') ? CoreProblem.Ipv6AddressRefused : CoreProblem.Unknown;

        // Without a step of its own the adapter itself could not be made: its name is still in use.
        return step.StartsWith("set ", StringComparison.Ordinal) ? CoreProblem.Unknown : CoreProblem.AdapterStillThere;
    }
}
