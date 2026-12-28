using System.Net;
using System.Net.NetworkInformation;
using System.Text.Json;
using OnionHop.Helper;
using OnionHop.Tests.Fakes;
using OnionHop.Tunnel.SingBox;

namespace OnionHop.Tests.Helper;

/// <summary>
/// A computer in memory, with a firewall, adapters and a stand-in for sing-box that reads its real configuration file and
/// says what the real one says. Only files are real, in the folder of the test.
/// </summary>
internal sealed class FakeComputer : IComputer
{
    public const string RealReason = "FATAL[0000] start service: open the driver: Access is denied.";

    private const string Fatal = "FATAL[0000] start service: start inbound/tun[tun-in]: configure tun interface: ";

    public FakeComputer() => (Block, Programs, Firewall) = (new FakeBlock(this), new FakePrograms(), new FakeFirewall(Calls));

    public CallLog Calls { get; } = new();

    public FakeBlock Block { get; }

    public FakePrograms Programs { get; }

    public FakeFirewall Firewall { get; }

    public TunnelSystem System => OperatingSystem.IsWindows() ? TunnelSystem.Windows : OperatingSystem.IsMacOS() ? TunnelSystem.MacOS : TunnelSystem.Linux;

    public string? WhyNoTunnel { get; init; }

    public bool RefusesIpv6 { get; set; }

    /// <summary>What the tunnel program says then.</summary>
    public string WordsAboutIpv6 { get; set; } = "set ipv6 address: Element not found.";

    /// <summary>How many starts still meet the adapter of the last session.</summary>
    public int StartsWithOldAdapter { get; set; }

    public bool RefusesEveryStart { get; set; }

    /// <summary>How long a start takes until it is refused.</summary>
    public Func<Task> BeforeRefusal { get; set; } = () => Task.CompletedTask;

    /// <summary>With which lists the configuration is refused.</summary>
    public Predicate<IReadOnlySet<string>> RefusesLists { get; set; } = _ => false;

    public bool SaysThatItRuns { get; set; } = true;

    /// <summary>Just before the tunnel program says that it runs.</summary>
    public Action WhenStarted { get; set; } = () => { };

    public bool NamesComeFromTunnel { get; set; } = true;

    public bool FirewallWorks { get; set; } = true;

    public bool TakesWordAboutTor { get; set; } = true;

    public bool Rules { get; set; }

    public bool Adapter { get; set; }

    public bool AdapterStays { get; set; }

    /// <summary>Windows can fail with this error while an adapter is just going away.</summary>
    public bool AdaptersCannotBeRead { get; set; }

    /// <summary>The look at the configuration never ends by itself, and after a kill it is not gone at once.</summary>
    public bool ChecksHang { get; set; }

    public string? SearchDomain { get; private set; }

    public Dictionary<string, string> ShortPaths { get; } = [];

    /// <summary>What the journal says at the moment of a change.</summary>
    public Func<string> ReadJournal { get; set; } = () => "";

    /// <summary>The running tunnel program.</summary>
    public FakeCore? Core { get; private set; }

    /// <summary>The configuration of every start.</summary>
    public List<JsonElement> Configs { get; } = [];

    /// <summary>What the tunnel program heard about Tor, in the order of the starts.</summary>
    public List<string> ToldAboutTor { get; } = [];

    public void ProtectFolder(string path, bool othersMayRead)
    {
        Calls.Add($"protect {Path.GetFileName(path)}{(othersMayRead ? ", others may read" : "")}");
        Directory.CreateDirectory(path);
    }

    public string? ShortPath(string path) => ShortPaths.GetValueOrDefault(path);

    public ICoreProcess Start(string program, IReadOnlyList<string> arguments, string folder, Action<string> line)
    {
        Assert.True(File.Exists(program), $"{program} does not exist.");
        var config = JsonDocument.Parse(File.ReadAllText(arguments[arguments.ToList().IndexOf("-c") + 1])).RootElement;
        if (arguments[0] != "check") return Run(config, line);
        if (!ChecksHang) return Check(config, line);
        line("INFO[0000] this takes long");
        return new SlowToEnd(Path.Combine(folder, "config.json"));
    }

    public void EndPrograms(string coreFolder, string name)
    {
        Calls.Add("end programs");
        Core?.Kill();
        if (!AdapterStays) Adapter = false;
    }

    public bool HasAdapter(string name) => AdaptersCannotBeRead ? throw new NetworkInformationException(1) : Adapter && name == "OnionHop";

    public Task RemoveOldAdaptersAsync(CancellationToken cancel)
    {
        Calls.Add("remove old adapters");
        return Task.CompletedTask;
    }

    /// <summary>What a 3.x that crashed has left, and nobody but the user has it removed.</summary>
    public bool RulesOf3x { get; set; }

    public Task RemoveOldRulesAsync(CancellationToken cancel)
    {
        if (!FirewallWorks) throw new IOException("The firewall is off.");
        RulesOf3x = false;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<IPAddress>> LookUpAsync(string name, CancellationToken cancel)
    {
        var range = Configs[^1].GetProperty("dns").GetProperty("servers")[0].GetProperty("inet4_range").GetString()!;
        return Task.FromResult<IReadOnlyList<IPAddress>>([NamesComeFromTunnel && Adapter ? IPNetwork.Parse(range).BaseAddress : IPAddress.Parse("192.0.2.1")]);
    }

    /// <summary>As on Linux.</summary>
    public bool HasRulesBeforeStart { get; init; }

    public Task AddRulesAsync(bool onlySomeApps, CancellationToken cancel)
    {
        Calls.Add($"add rules, journal: {ReadJournal()}");
        if (!FirewallWorks) throw new IOException("The firewall is off.");
        Rules = true;
        return Task.CompletedTask;
    }

    /// <summary>Another program has removed them.</summary>
    public bool RoutesAreGone { get; set; }

    public bool KeepRules(bool onlySomeApps)
    {
        if (!Rules && FirewallWorks)
        {
            Calls.Add("put the rules back");
            Rules = true;
        }

        return !RoutesAreGone;
    }

    public Task RemoveRulesAsync(CancellationToken cancel)
    {
        Calls.Add("remove rules");
        if (!FirewallWorks) throw new IOException("The firewall is off.");
        Rules = false;
        return Task.CompletedTask;
    }

    public void SetSearchDomains(string adapter, IReadOnlyList<string> domains) => SearchDomain = domains is [var first, ..] ? first : null;

    public async Task<HttpStatusCode> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        var api = Configs[^1].GetProperty("experimental").GetProperty("clash_api");
        Assert.Equal($"http://{api.GetProperty("external_controller").GetString()}/configs", request.RequestUri!.ToString());
        Assert.Equal($"Bearer {api.GetProperty("secret").GetString()}", request.Headers.Authorization!.ToString());
        ToldAboutTor.Add(JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancel)).RootElement.GetProperty("mode").GetString()!);
        return TakesWordAboutTor ? HttpStatusCode.NoContent : HttpStatusCode.Unauthorized;
    }

    private FakeCore Check(JsonElement config, Action<string> line)
    {
        var part = config.GetProperty("route");
        var lists = part.TryGetProperty("rule_set", out var sets) ? sets.EnumerateArray().Select(set => set.GetProperty("tag").GetString()!).ToHashSet() : [];
        Assert.All(sets.ValueKind == JsonValueKind.Array ? sets.EnumerateArray() : [], set => Assert.True(File.Exists(set.GetProperty("path").GetString())));
        Calls.Add(lists.Count == 0 ? "check" : $"check {string.Join(' ', lists)}");
        var core = new FakeCore(() => { });
        if (RefusesLists(lists)) line("FATAL[0000] initialize router: a rule of this configuration cannot be used");
        core.End(RefusesLists(lists) ? 1 : 0);
        return core;
    }

    private async Task RefuseAsync(FakeCore core, string problem, Action<string> line)
    {
        await BeforeRefusal();
        line(problem);
        core.End(1);
    }

    private FakeCore Run(JsonElement config, Action<string> line)
    {
        Calls.Add($"run, journal: {ReadJournal()}");
        Configs.Add(config);
        var core = new FakeCore(() => Adapter = AdapterStays);
        var problem = RefusesEveryStart ? RealReason
            : StartsWithOldAdapter-- > 0 ? Fatal + "Eine Datei kann nicht erstellt werden, wenn sie bereits vorhanden ist."
            : RefusesIpv6 && config.GetProperty("inbounds")[0].GetProperty("address").GetArrayLength() == 2 ? Fatal + WordsAboutIpv6
            : null;
        if (problem is not null)
        {
            _ = RefuseAsync(core, problem, line);
            return core;
        }

        (Core, Adapter, RoutesAreGone) = (core, true, false);
        line("INFO[0000] network: updated default interface");
        WhenStarted();
        if (SaysThatItRuns) line("INFO[0000] sing-box started (0.27s)");
        return core;
    }
}

internal sealed class FakeCore(Action whenEnded) : ICoreProcess
{
    private readonly TaskCompletionSource<int> _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task<int> Ended => _ended.Task;

    public bool WasKilled { get; private set; }

    /// <summary>By itself, or because somebody else has ended it.</summary>
    public void End(int code)
    {
        if (_ended.Task.IsCompleted) return;
        whenEnded();
        _ended.TrySetResult(code);
    }

    public void Kill()
    {
        WasKilled = true;
        End(-1);
    }

    public void Dispose()
    {
    }
}

/// <summary>Keeps a file of its folder open until it is really gone, as every program does with the folder it was started in.</summary>
internal sealed class SlowToEnd(string file) : ICoreProcess
{
    private readonly FileStream _open = File.OpenRead(file);
    private readonly TaskCompletionSource<int> _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task<int> Ended => _ended.Task;

    public void Kill() => ThreadPool.QueueUserWorkItem(_ =>
    {
        Thread.Sleep(100);
        _open.Dispose();
        _ended.TrySetResult(-1);
    });

    public void Dispose()
    {
    }
}
