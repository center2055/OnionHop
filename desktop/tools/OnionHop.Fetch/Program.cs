namespace OnionHop.Fetch;

/// <summary>Gets the programs that a package of OnionHop carries, as listed in versions.json.</summary>
public static class Program
{
    private const string Usage = """
        fetch <system> <folder>   puts the bundled programs of a system into a new folder
        check <system> <folder>   compares an existing folder with the list
        """;

    public static async Task<int> Main(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            stop.Cancel();
        };
        try
        {
            var list = ProgramList.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "versions.json"), stop.Token));
            var userData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create);
            using var client = new HttpClient();
            var programs = new ProgramFolder(list, new DownloadCache(Path.Combine(userData, "onionhop-fetch"), client, TimeProvider.System));
            return args switch
            {
                ["fetch", var system, var folder] => await FetchAsync(list, programs, system, folder, stop.Token),
                ["check", var system, var folder] => await CheckAsync(programs, system, folder, stop.Token),
                _ => Fail(Usage),
            };
        }
        catch (Exception e) when (e is FetchException or IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            return Fail(e.Message);
        }
    }

    private static async Task<int> FetchAsync(ProgramList list, ProgramFolder programs, string system, string folder, CancellationToken cancel)
    {
        await programs.FetchAsync(system, folder, cancel);

        foreach (var file in list.DownloadsFor(system).SelectMany(d => d.Files))
        {
            var version = list.Programs.First(p => p.Name == file.Program).Version;
            var kilobytes = new FileInfo(Path.Combine(folder, file.To)).Length / 1000;
            Console.WriteLine($"{file.To,-42} {kilobytes,6} kB  {file.Program} {version}");
        }
        var quoted = $"\"{Path.GetFullPath(folder).Replace('\\', '/')}\"";
        foreach (var (build, target) in list.BuildsFor(system))
        {
            Console.WriteLine($"\n{build.Program} has to be built. {build.Reason}");
            foreach (var source in build.Sources) Console.WriteLine($"  {source.Address} {source.Commit ?? source.Sha256}");
            foreach (var command in target.Commands) Console.WriteLine($"    {command.Replace("{folder}", quoted, StringComparison.Ordinal)}");
        }
        return 0;
    }

    private static async Task<int> CheckAsync(ProgramFolder programs, string system, string folder, CancellationToken cancel)
    {
        var problems = await programs.CheckAsync(system, folder, cancel);
        if (problems.Count > 0) return Fail(string.Join('\n', problems));
        Console.WriteLine($"{folder} has exactly the programs of the list.");
        return 0;
    }

    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 1;
    }
}
