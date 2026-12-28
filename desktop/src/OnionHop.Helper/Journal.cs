using System.Collections.Immutable;
using System.Text;

namespace OnionHop.Helper;

/// <summary>What the helper changes in the system, in the order in which it is undone.</summary>
internal enum Change
{
    /// <summary>With it go its adapter and its routes.</summary>
    TunnelProgram,

    FirewallRules,

    /// <summary>The configuration and the site lists of a tunnel. They name sites and hold passwords.</summary>
    Files,

    /// <summary>A rule that keeps virtual machines from devices at home. It belongs to the block, so it stays when a tunnel ends.</summary>
    HomeOfMachines,
}

/// <summary>
/// Which changes stand, written down before they are made. The file outlives a crash and a power cut, and the next helper
/// undoes what is in it. It says only what kind of change it is: all of them have fixed names and can be undone twice.
/// </summary>
internal sealed class Journal(string file)
{
    private const string End = "end";

    private static readonly ImmutableArray<Change> Everything = [.. Enum.GetValues<Change>()];

    private ImmutableArray<Change> _changes = Read(file);

    public ImmutableArray<Change> Changes => _changes;

    /// <summary>False: it stands there already.</summary>
    public bool Add(Change change)
    {
        if (_changes.Contains(change)) return false;
        Write([.. _changes, change]);
        return true;
    }

    public void Remove(Change change)
    {
        if (_changes.Contains(change)) Write(_changes.Remove(change));
    }

    private void Write(ImmutableArray<Change> changes)
    {
        if (changes.IsEmpty)
        {
            File.Delete(file);
        }
        else
        {
            // Not only into the memory of the system, because of a power cut.
            using var stream = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.Read, 1, FileOptions.WriteThrough);
            stream.Write(Encoding.ASCII.GetBytes(string.Join('\n', [.. changes.Select(change => change.ToString()), End])));
        }

        _changes = changes;
    }

    /// <summary>A file that is damaged or only half written says that something stands, but not what. So it means everything.</summary>
    private static ImmutableArray<Change> Read(string file)
    {
        if (!File.Exists(file)) return [];
        try
        {
            var lines = File.ReadAllLines(file);
            if (lines.Length == 0 || lines[^1] != End) return Everything;
            var changes = ImmutableArray.CreateBuilder<Change>();
            foreach (var line in lines[..^1])
            {
                if (!Enum.TryParse(line, out Change change) || Enum.GetName(change) != line) return Everything;
                changes.Add(change);
            }

            return changes.ToImmutable();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return Everything;
        }
    }
}
