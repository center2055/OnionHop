using OnionHop.Tunnel;
using OnionHop.Tunnel.SingBox;

namespace OnionHop.Helper;

/// <summary>
/// Finds the files of the programs that may only use the tunnel, by the same rules as the tunnel itself. A block needs files,
/// but a choice can also be a folder or a name: so whatever runs is looked at again and again, and what was found once stays.
/// </summary>
internal sealed class ProgramFinder(IPrograms programs, PreparedTunnel tunnel, TunnelSystem system)
{
    private readonly AppRules _rules = tunnel.AppRules(system);
    private readonly HashSet<string> _seen = new(StringComparer.OrdinalIgnoreCase);
    private readonly SortedSet<string> _found = new(StringComparer.Ordinal);

    /// <summary>With all files of the choices, also of programs that do not run.</summary>
    public ChosenPrograms FindAll()
    {
        foreach (var app in tunnel.Plan.Apps.Select(route => route.Matcher))
        {
            foreach (var path in app.Kind == MatchKind.ExactPath ? [app.Value] : programs.Inside(app)) Add(path);
        }

        return FindRunning();
    }

    public ChosenPrograms FindRunning()
    {
        foreach (var path in programs.Running()) Add(path);
        return programs.FilterNames(programs.NameService) is [var nameService, ..]
            ? new([.. _found], nameService)
            : throw new IOException("The program that looks up names is not where it should be.");
    }

    private void Add(string path)
    {
        // A choice can be written with either of the two, and the rules know only the one of Windows.
        var program = system == TunnelSystem.Windows ? path.Replace('/', '\\') : path;
        if (!_seen.Add(program) || _rules.WayOf(program) is null or TrafficPath.Direct) return;
        _found.UnionWith(programs.FilterNames(program));
    }
}
