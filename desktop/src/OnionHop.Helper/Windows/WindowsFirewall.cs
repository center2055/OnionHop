using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using OnionHop.Tunnel;

namespace OnionHop.Helper.Windows;

/// <summary>Has only the commands of PowerShell to change the outbound default and to switch the rules of others.</summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsFirewall(SystemTool tools) : ITorOnlyFirewall
{
    /// <summary>The names of the rules stand in the script, and Windows takes only 32767 letters in one start line.</summary>
    private const int RulesPerScript = 100;

    private static readonly string Record = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), TorOnlyMode.StateFile);

    public TorOnlyState TorOnly => TorOnlyMode.Read();

    public string? ReadRecord() => File.Exists(Record) && IsFromAdministrator(Record) ? File.ReadAllText(Record) : null;

    public void WriteRecord(string? text)
    {
        // Also before a new one, because a file that somebody else has put there stays his.
        if (text is null || (File.Exists(Record) && !IsFromAdministrator(Record))) File.Delete(Record);
        if (text is null) return;
        Directory.CreateDirectory(Path.GetDirectoryName(Record)!);
        File.WriteAllText(Record, text);
    }

    public async Task<FirewallRules> AskAsync(CancellationToken cancel)
    {
        var said = await RunAsync(FirewallScripts.Ask(), cancel).ConfigureAwait(false);
        var networks = After(said, FirewallScripts.Profile).Select(line => line.Split(' ')).Where(words => words.Length == 3).ToList();
        if (networks.Count == 0) throw new IOException($"The firewall says nothing: {string.Join(' ', said)}");
        return new FirewallRules(networks.ToDictionary(words => words[0], words => words[2]), [.. networks.Where(words => words[1] != "True").Select(words => words[0])], After(said, FirewallScripts.LetOut));
    }

    public Task AllowAsync(IReadOnlyList<string> programs) => RunAsync(FirewallScripts.AllowOnly(programs), CancellationToken.None);

    public Task AllowTunnelAsync(IReadOnlyList<string> programs, string adapter, CancellationToken cancel) => RunAsync(FirewallScripts.AllowTunnel(programs, adapter), cancel);

    public async Task SwitchAsync(IReadOnlyList<string> rules, bool on)
    {
        var stuck = new List<string>();
        foreach (var some in rules.Chunk(RulesPerScript)) stuck.AddRange(After(await RunAsync(FirewallScripts.Switch(some, on), CancellationToken.None).ConfigureAwait(false), FirewallScripts.Stuck));
        if (stuck.Count > 0) throw new IOException($"Rules of other programs do not follow: {string.Join(' ', stuck)}");
    }

    public async Task CloseAsync()
    {
        var open = After(await RunAsync(FirewallScripts.Close(), CancellationToken.None).ConfigureAwait(false), FirewallScripts.Open);
        if (open.Count > 0) throw new IOException($"Somebody else decides about this firewall, such as the policy of a company. It still lets programs out ({string.Join(", ", open)}).");
    }

    public async Task OpenAsync(IReadOnlyDictionary<string, string> outbound)
    {
        if (Rules(await RunAsync(FirewallScripts.Restore(outbound), CancellationToken.None).ConfigureAwait(false)) != 0) throw new IOException("Some rules of the mode are still there.");
    }

    public async Task<bool> HasRulesOfModeAsync() => Rules(await RunAsync(FirewallScripts.CountRules(), CancellationToken.None).ConfigureAwait(false)) > 0;

    private static int Rules(IReadOnlyList<string> said) =>
        After(said, FirewallScripts.Count) is [var count] && int.TryParse(count, out var rules) ? rules : throw new IOException($"The firewall did not say how many rules it has: {string.Join(' ', said)}");

    private static IReadOnlyList<string> After(IReadOnlyList<string> said, string word) => [.. said.Where(line => line.StartsWith(word, StringComparison.Ordinal)).Select(line => line[word.Length..])];

    /// <summary>
    /// Everybody can put files into the common folder. With one of his own a program without rights could have rules of the
    /// firewall switched on.
    /// </summary>
    private static bool IsFromAdministrator(string file)
    {
        var owner = (SecurityIdentifier?)new FileInfo(file).GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier));
        return owner is not null && (owner.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid) || owner.IsWellKnown(WellKnownSidType.LocalSystemSid));
    }

    private async Task<IReadOnlyList<string>> RunAsync(string script, CancellationToken cancel)
    {
        var (exitCode, said) = await tools.RunScriptAsync(script, cancel).ConfigureAwait(false);
        return exitCode == 0 ? said : throw new IOException($"The firewall does not do it: {string.Join(' ', said)}");
    }
}
