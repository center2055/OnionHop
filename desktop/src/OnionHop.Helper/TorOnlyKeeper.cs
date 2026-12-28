using System.Collections.Immutable;
using OnionHop.Tunnel;

namespace OnionHop.Helper;

/// <summary>
/// Tor-only mode (#94): the Windows firewall lets only Tor's programs out, connected or not, and also after a restart. The
/// rules of other programs that would let them out are switched off meanwhile. All that is changed is written down first, so
/// that exactly that is undone, also by 3.13 and by the uninstaller.
/// </summary>
/// <param name="firewall">Null: this system has none that could do it.</param>
/// <param name="core">Has the tunnel program, through which Tor's own connections leave.</param>
/// <param name="time">For the record.</param>
/// <param name="say">Gets what the app should hear.</param>
internal sealed class TorOnlyKeeper(ITorOnlyFirewall? firewall, CoreFolder core, TimeProvider time, Action<HelperEvent> say)
{
    public TorOnlyState State => firewall?.TorOnly ?? TorOnlyState.Off;

    /// <summary>Once begun it does not stop in the middle. Again while it is on: takes these programs instead.</summary>
    /// <exception cref="HelperException">It is off if it was off, and on if it was on.</exception>
    public async Task SwitchOnAsync(ImmutableArray<string> programs, CancellationToken cancel)
    {
        if (firewall is null) throw Refused("Only the firewall of Windows can do this.");
        if (PlanCheck.CheckEnginePaths(programs) is not null) throw Refused("The list of programs is refused.");
        try
        {
            var rules = await firewall.AskAsync(cancel).ConfigureAwait(false);
            if (rules.SwitchedOff.Count > 0) throw Refused($"The Windows firewall is off ({string.Join(", ", rules.SwitchedOff)}). This mode works through it, so it has to be switched on first.");
            await SwitchOnAsync(firewall, Allowed(programs), rules).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw Refused(error.Message);
        }
    }

    /// <summary>Does nothing if it was never on: somebody can have closed his firewall by himself.</summary>
    /// <exception cref="HelperException">Something could not be put back.</exception>
    public async Task SwitchOffAsync()
    {
        if (firewall is null) return;
        try
        {
            var record = TorOnlyRecord.Read(firewall.ReadRecord());
            if (record is null && firewall.TorOnly == TorOnlyState.Off && !await firewall.HasRulesOfModeAsync().ConfigureAwait(false)) return;
            if (record is null) say(new HelperEvent.LogLine("What the Tor-only mode has changed is not known, so only its own rules are undone."));

            // Before the rest, because nothing depends on that once everybody gets out again.
            try
            {
                await firewall.OpenAsync(record?.OutboundActions ?? ImmutableDictionary<string, string>.Empty).ConfigureAwait(false);
            }
            finally
            {
                await firewall.SwitchAsync(record?.DisabledRules ?? [], on: true).ConfigureAwait(false);
            }

            firewall.WriteRecord(null);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new HelperException(HelperProblem.NotUndone, $"Tor-only mode: {error.Message}");
        }
    }

    /// <summary>The adapter is a new one at each start, and without its rule no program gets to Tor. Does nothing without the mode.</summary>
    /// <exception cref="HelperException">The firewall does not take it.</exception>
    public async Task LetTunnelOutAsync(RoutingPlan plan, string adapter, CancellationToken cancel)
    {
        if (firewall is null || State == TorOnlyState.Off) return;
        try
        {
            await firewall.AllowTunnelAsync(Allowed(plan.EnginePaths), adapter, cancel).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw Refused(error.Message);
        }
    }

    private async Task SwitchOnAsync(ITorOnlyFirewall wall, IReadOnlyList<string> programs, FirewallRules rules)
    {
        var wasOn = wall.TorOnly == TorOnlyState.On;

        // Whoever switches it on twice still gets back what was there the first time.
        var before = TorOnlyRecord.Read(wall.ReadRecord()) ?? new TorOnlyRecord(time.GetUtcNow(), rules.Outbound, [], TorOnlyRecord.Us);
        wall.WriteRecord((before with { DisabledRules = [.. before.DisabledRules.Union(rules.LetOut)] }).ToText());
        try
        {
            await wall.AllowAsync(programs).ConfigureAwait(false);
            await wall.SwitchAsync(rules.LetOut, on: false).ConfigureAwait(false);
            await wall.CloseAsync().ConfigureAwait(false);
            if (wall.TorOnly != TorOnlyState.On) throw new IOException("The firewall still lets other programs out.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            if (!wasOn) await SwitchOffAsync().ConfigureAwait(false);
            throw Refused(error.Message);
        }
    }

    /// <summary>
    /// These and the tunnel program. By the long path only: the firewall finds a program by it however it was started, and it refuses a short one below the
    /// folder of a user (#96).
    /// </summary>
    private ImmutableArray<string> Allowed(IEnumerable<string> programs) => [.. programs.Where(path => !path.Split('\\').Any(IsShort)).Append(core.Program).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>Such as PROGRA~1 or SOME~2.EXE.</summary>
    private static bool IsShort(string part) => part.Length <= 12 && !part.Contains(' ') && part.IndexOf('~') is > 0 and <= 6 and var place && place + 1 < part.Length && char.IsAsciiDigit(part[place + 1]);

    private static HelperException Refused(string why) => new(HelperProblem.TorOnlyRefused, why);
}
