using OnionHop.Helper;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Helper;

/// <summary>The filters of a computer in memory. Like the real ones they know nothing of the helper, so they outlive it.</summary>
internal sealed class FakeBlock(FakeComputer computer) : IBlock
{
    public const ulong Adapter = 7;

    /// <summary>What stands. Null: nothing.</summary>
    public BlockRequest? Standing { get; set; }

    /// <summary>Which part somebody has taken away.</summary>
    public string? Missing { get; set; }

    /// <summary>The system takes no filters, for example because another program has stopped its service.</summary>
    public bool TakesNothing { get; set; }

    /// <summary>It says that it has put the block up, and there is nothing.</summary>
    public bool OnlySaysSo { get; set; }

    /// <summary>The filters stand, and then something else goes wrong.</summary>
    public bool FailsHalfway { get; set; }

    /// <summary>The filters are taken, and then Windows says nothing more about them.</summary>
    public bool FallsSilent { get; set; }

    /// <summary>By which an app without rights finds the block.</summary>
    public bool HasSign { get; private set; }

    public bool KeepsEverything { get; set; }

    public bool CannotBeRead { get; set; }

    /// <summary>Whether there are virtual machines, and whether their way to devices at home is closed.</summary>
    public bool HasMachines { get; set; }

    public bool IsHomeOfMachinesClosed { get; set; }

    /// <summary>Of every block that was put up, in order.</summary>
    public List<BlockRequest> Requests { get; } = [];

    public void Set(BlockRequest request)
    {
        computer.Calls.Add($"block with adapter {request.Adapter}");
        HasSign = true;
        if (TakesNothing) throw new IOException("The service of the filters does not run.");
        Requests.Add(request);
        if (OnlySaysSo) return;
        (Standing, Missing) = (request, FailsHalfway ? "A spare route is missing." : null);
        if (FailsHalfway) throw new IOException("Windows takes no route.");
        CannotBeRead |= FallsSilent;
    }

    public BlockReport Read()
    {
        computer.Calls.Add("read the block");
        return CannotBeRead ? throw new IOException("The service of the filters does not run.")
            : Missing is not null ? new(BlockState.Damaged, Standing, [Missing])
            : Standing is null ? BlockReport.None
            : new(BlockState.On, Standing, []);
    }

    public void Remove()
    {
        computer.Calls.Add("remove the block");
        if (KeepsEverything) throw new IOException("The filters are held by another program.");
        (Standing, Missing, HasSign) = (null, null, false);
    }

    public ulong FindAdapter(string name) => computer.HasAdapter(name) ? Adapter : 0;

    public Task<bool> CloseHomeOfMachinesAsync(CancellationToken cancel)
    {
        computer.Calls.Add($"close the home of machines, journal: {computer.ReadJournal()}");
        IsHomeOfMachinesClosed = HasMachines;
        return Task.FromResult(HasMachines);
    }

    public Task OpenHomeOfMachinesAsync()
    {
        computer.Calls.Add("open the home of machines");
        IsHomeOfMachinesClosed = false;
        return Task.CompletedTask;
    }
}

/// <summary>Knows every program that a test names. The name for the filters is the path in small letters.</summary>
internal sealed class FakePrograms : IPrograms
{
    public List<string> Runs { get; } = [];

    /// <summary>The programs of every folder.</summary>
    public Dictionary<string, string[]> Folders { get; } = [];

    /// <summary>What a program is also called.</summary>
    public Dictionary<string, string> OtherNames { get; } = [];

    public HashSet<string> Gone { get; } = [];

    public string NameService => "names";

    public IEnumerable<string> Running() => Runs;

    public IEnumerable<string> Inside(AppMatcher folder) => Folders.GetValueOrDefault(folder.Value) ?? [];

    public IReadOnlyList<string> FilterNames(string path) =>
        Gone.Contains(path) ? [] : OtherNames.TryGetValue(path, out var other) ? [path.ToLowerInvariant(), other] : [path.ToLowerInvariant()];
}
