using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Text.Json;
using OnionHop.Core;
using OnionHop.Core.Bridges;
using OnionHop.Core.Bridges.Supply;
using OnionHop.Core.Bridges.Testing;
using OnionHop.Core.Connecting;
using OnionHop.Core.Net;
using OnionHop.Core.Runtime;
using OnionHop.Core.Storage;
using OnionHop.Tests.FakeTorTests;
using OnionHop.Tests.Fakes;

namespace OnionHop.Tests.Bridges.Supply;

/// <summary>The supply with a folder of its own, a clock that a test moves, and websites that are only texts.</summary>
internal sealed class SupplyBench : IAsyncDisposable
{
    public const string Map = "https://bridges.torproject.org/moat/circumvention/map";
    public const string BuiltIn = "https://bridges.torproject.org/moat/circumvention/builtin";
    public const string Settings = "https://bridges.torproject.org/moat/circumvention/settings";
    public const string Defaults = "https://bridges.torproject.org/moat/circumvention/defaults";
    public const string GitHub = "https://raw.githubusercontent.com/center2055/OnionHop-Bridges-Collector/main/bridge/";
    public const string SecondPlace = "https://center2055.github.io/OnionHop-Bridges-Collector/bridge/";

    public static readonly WebWay.ThroughTor Tor = WebWay.ThroughTor.ForLists(9050);

    private readonly string _folder = Directory.CreateTempSubdirectory("onionhop-test-").FullName;

    private SupplyBench(FastClock time) => Time = time;

    public FastClock Time { get; }

    public UserData Data { get; private set; } = null!;

    public BridgeSupply Supply { get; private set; } = null!;

    /// <summary>What the websites say. A page that is not in here cannot be reached.</summary>
    public ConcurrentDictionary<string, Func<CancellationToken, Task<WebAnswer>>> Pages { get; } = new();

    public ConcurrentQueue<(WebWay Way, WebQuestion Question)> Asked { get; } = new();

    public ConcurrentQueue<string> Log { get; } = new();

    public IEnumerable<string> AskedPages => Asked.Select(asked => asked.Question.Address.AbsoluteUri);

    /// <summary>Null: the bridge program starts and has a way through a front.</summary>
    public Reason? WhyNoProgram { get; set; }

    public ConcurrentQueue<UpstreamProxy?> ProgramStarts { get; } = new();

    /// <summary>Null: it is there at once.</summary>
    public Func<CancellationToken, Task>? WhileProgramStarts { get; set; }

    public string File => Path.Combine(_folder, Contracts.SettingsFiles.PublicBridges);

    /// <summary>Three days after the lists in the program were made.</summary>
    public static async Task<SupplyBench> StartAsync()
    {
        var time = new FastClock();
        time.Advance(BundledData.AsOf.AddDays(3) - time.GetUtcNow());
        var bench = new SupplyBench(time);
        await bench.OpenAsync();
        return bench;
    }

    /// <summary>As after a new start of OnionHop.</summary>
    public async Task OpenAsync()
    {
        if (Data is not null) await Data.DisposeAsync();
        Data = await UserData.OpenAsync(_folder, SystemKind.Linux, new FakeSecretProtection(), TimeProvider.System, Log.Enqueue);
        Supply = new BridgeSupply(Data.PublicBridges, AskAsync, StartProgramAsync, Time, new Random(1), Log.Enqueue);
    }

    public void Says(string page, string text, DateTimeOffset? asOf = null) => Pages[page] = _ => Task.FromResult(new WebAnswer(text, asOf));

    /// <summary>All pages, with new bridges.</summary>
    public SupplyBench Everything()
    {
        Says(Map, OnionHop.Tests.Bridges.Data.Read("circumvention-map.json"));
        Says(BuiltIn, $$"""{"obfs4": ["{{Sample.Obfs4(77)}}"], "snowflake": ["{{Sample.Snowflake(77)}}", "damaged"], "meek": []}""");
        Says(Settings, Answer("obfs4", Sample.Obfs4(88)));
        foreach (var kind in PublicLists.Kinds) Says($"{GitHub}{PublicLists.NameOf(kind)}_tested.txt", ListText.Of(kind, 60));
        return this;
    }

    public static string Answer(string kind, params string[] lines) =>
        JsonSerializer.Serialize(new { settings = new[] { new { bridges = new { type = kind, source = "bridgedb", bridge_strings = lines } } }, country = "ir" });

    /// <summary>A page that says nothing until nobody waits for it any more.</summary>
    public static async Task<WebAnswer> NeverAsync(CancellationToken cancel)
    {
        await Task.Delay(Timeout.Infinite, cancel);
        throw new InvalidOperationException();
    }

    public ImmutableArray<BridgeLine> List(Transport kind) => Supply.Known.ListOf(kind);

    public async ValueTask DisposeAsync()
    {
        await Data.DisposeAsync();
        Directory.Delete(_folder, recursive: true);
    }

    private async Task<WebAnswer> AskAsync(WebWay way, WebQuestion question, CancellationToken cancel)
    {
        Asked.Enqueue((way, question));
        cancel.ThrowIfCancellationRequested();
        return Pages.TryGetValue(question.Address.AbsoluteUri, out var page) ? await page(cancel) : throw new WebFailure("There is no connection to the site");
    }

    private async Task<BridgeProgram> StartProgramAsync(UpstreamProxy? proxy, CancellationToken cancel)
    {
        ProgramStarts.Enqueue(proxy);
        if (WhileProgramStarts is not null) await WhileProgramStarts(cancel);
        return WhyNoProgram is null ? new BridgeProgram(new Dictionary<string, int>(), process: null) : throw new ReasonException(WhyNoProgram);
    }
}
