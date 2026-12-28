using OnionHop.Helper;
using OnionHop.Tests.Fakes;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Helper;

/// <summary>The firewall of a computer that has other programs with rules of their own.</summary>
internal sealed class FakeFirewall(CallLog calls) : ITorOnlyFirewall
{
    private static readonly string[] Networks = ["Domain", "Private", "Public"];

    /// <summary>What 3.13 or V4 has written, exactly as it stands in the file.</summary>
    public string? Record { get; set; }

    public Dictionary<string, string> Outbound { get; } = new() { ["Domain"] = "NotConfigured", ["Private"] = "Allow", ["Public"] = "Block" };

    /// <summary>The rules of others that let something out, by their names, and whether they are on.</summary>
    public SortedDictionary<string, bool> Others { get; } = new(StringComparer.Ordinal) { ["Browser"] = true, ["Game's rule"] = true, ["Old"] = false };

    /// <summary>Whom the rules of the mode let out: programs, and adapters after a sign.</summary>
    public List<string> OfMode { get; } = [];

    public List<string> SwitchedOff { get; } = [];

    /// <summary>A company sets this firewall, so whatever is changed here does not count.</summary>
    public bool IsSetByCompany { get; set; }

    /// <summary>It says that it has closed everything, and nothing has changed.</summary>
    public bool OnlySaysSo { get; set; }

    /// <summary>The name of the call that fails.</summary>
    public string? Fails { get; set; }

    /// <summary>All that somebody could compare before and after, line by line.</summary>
    public IReadOnlyList<string> Lines =>
        [.. Networks.Select(network => $"{network}: {Outbound[network]}"), .. Others.Select(rule => $"{rule.Key}: {rule.Value}"), .. OfMode.Select(rule => $"mode: {rule}")];

    public TorOnlyState TorOnly => TorOnlyMode.StateOf(Record is not null, Networks.All(network => TorOnlyMode.LetsNobodyOut(SwitchedOff.Contains(network) ? 0 : 1, !IsSetByCompany && Outbound[network] == "Block" ? 1 : 0)));

    public string? ReadRecord() => Record;

    public void WriteRecord(string? text)
    {
        Add(text is null ? "forget" : "write down");
        Record = text;
    }

    public Task<FirewallRules> AskAsync(CancellationToken cancel)
    {
        Add("ask");
        return Task.FromResult(new FirewallRules(new Dictionary<string, string>(Outbound), [.. SwitchedOff], [.. Others.Where(rule => rule.Value).Select(rule => rule.Key)]));
    }

    public Task AllowAsync(IReadOnlyList<string> programs)
    {
        Add("allow");
        OfMode.Clear();
        OfMode.AddRange(programs);
        return Task.CompletedTask;
    }

    public Task AllowTunnelAsync(IReadOnlyList<string> programs, string adapter, CancellationToken cancel)
    {
        Add("allow tunnel");
        OfMode.AddRange(programs.Except(OfMode).ToList());
        OfMode.Add($"adapter {adapter}");
        return Task.CompletedTask;
    }

    public Task SwitchAsync(IReadOnlyList<string> rules, bool on)
    {
        Add(on ? "others on" : "others off");
        foreach (var rule in rules.Where(Others.ContainsKey)) Others[rule] = on;
        return Task.CompletedTask;
    }

    public Task CloseAsync()
    {
        Add("close");
        if (OnlySaysSo) return Task.CompletedTask;
        foreach (var network in Networks) Outbound[network] = "Block";
        return IsSetByCompany ? throw new IOException("Somebody else decides about this firewall.") : Task.CompletedTask;
    }

    public Task OpenAsync(IReadOnlyDictionary<string, string> outbound)
    {
        Add("open");
        foreach (var network in Networks) Outbound[network] = outbound.GetValueOrDefault(network, "Allow");
        OfMode.Clear();
        return Task.CompletedTask;
    }

    public Task<bool> HasRulesOfModeAsync() => Task.FromResult(OfMode.Count > 0);

    private void Add(string call)
    {
        calls.Add($"firewall: {call}");
        if (Fails == call) throw new IOException($"The firewall does not do it: {call}");
    }
}
