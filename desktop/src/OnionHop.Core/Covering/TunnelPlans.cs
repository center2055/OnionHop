using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using OnionHop.Core.Connecting;
using OnionHop.Core.Engines;
using OnionHop.Core.Runtime;
using OnionHop.Tunnel;

namespace OnionHop.Core.Covering;

/// <summary>Makes one plan after the other, and remembers what has to stay the same and what has to change between them.</summary>
/// <param name="ownProgram">OnionHop itself, as it was started.</param>
/// <param name="realPath">Without links and as the disk writes it.</param>
/// <param name="system">Decides about the names of the engines.</param>
/// <param name="listOf">See <see cref="PlanFacts"/>.</param>
internal sealed class TunnelPlans(string ownProgram, Func<string, string> realPath, SystemKind system, Func<SiteRule, SiteList?> listOf)
{
    /// <summary>
    /// A site that every Tor reaches and that shows nobody their address: every program that opens it goes through Tor, also
    /// one that is set to direct.
    /// </summary>
    internal const string CheckedSite = "www.torproject.org";

    /// <summary>In the folder of the engines, with the number of the last range.</summary>
    internal const string EpochFile = "tunnel-range.txt";

    private const int LoginLength = 20;
    private const string Letters = "abcdefghijklmnopqrstuvwxyz0123456789";

    private readonly Lock _lock = new();

    /// <summary>By program, so that an open program keeps its relays when another one gets a rule.</summary>
    private readonly Dictionary<AppMatcher, string> _logins = [];

    private readonly TunnelCheck _check = new(CheckedSite, 443, NewLogin());

    private int? _epoch;

    public RoutingPlan Next(TunnelNeeds needs)
    {
        lock (_lock)
        {
            _epoch = NextEpoch(Path.Combine(needs.Folders.Root, EpochFile));
            return TunnelPlanner.Plan(needs, new PlanFacts(ProgramsIn(needs.Folders), LoginOf, _check, (byte)_epoch.Value, listOf));
        }
    }

    /// <summary>
    /// Written down, because a program can still have an address from before the last end of OnionHop, and in the same range it
    /// would open another site (E1).
    /// </summary>
    private int NextEpoch(string file)
    {
        var next = ((ReadEpoch(file) ?? _epoch ?? RandomNumberGenerator.GetInt32(PlanCheck.FakeAddressEpochs)) + 1) % PlanCheck.FakeAddressEpochs;
        try
        {
            File.WriteAllText(file, next.ToString(CultureInfo.InvariantCulture));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // It still counts on until OnionHop ends.
        }

        return next;
    }

    private static int? ReadEpoch(string file)
    {
        try
        {
            return int.TryParse(File.ReadAllText(file), NumberStyles.None, CultureInfo.InvariantCulture, out var last) && last < PlanCheck.FakeAddressEpochs ? last : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// All engines, because another one can be chosen while the tunnel stands. Each by two paths: Windows names a program by
    /// its real one, but keeps a short name with which it was started.
    /// </summary>
    public ImmutableArray<string> ProgramsIn(EngineFolders folders)
    {
        string[] programs = [ClassicTorEngine.ProgramIn(folders, system), TransportPrograms.FullPath(folders, system), ArtiHopEngine.ProgramIn(folders, system), ownProgram];
        return [.. programs.Where(path => path.Length > 0).SelectMany(path => (string[])[path, Real(path)]).Distinct()];
    }

    private string Real(string path)
    {
        try
        {
            return realPath(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // An engine that is not there. Whoever starts it says so.
            return path;
        }
    }

    private string LoginOf(AppMatcher app)
    {
        if (!_logins.TryGetValue(app, out var login)) _logins[app] = login = NewLogin();
        return login;
    }

    private static string NewLogin() => RandomNumberGenerator.GetString(Letters, LoginLength);
}
