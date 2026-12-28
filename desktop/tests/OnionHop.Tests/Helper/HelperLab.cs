using System.IO.Pipes;
using OnionHop.Helper;
using OnionHop.Tests.FakeTorTests;
using OnionHop.Tests.Tunnel;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Helper;

/// <summary>A helper on a <see cref="FakeComputer"/>, and the test in the place of the app at the other end of a real pipe.</summary>
internal sealed class HelperLab : IAsyncDisposable
{
    public const string Code = "one-time";
    public const string SingBox = "the real sing-box";

    private readonly TaskCompletionSource _appGone = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _toldToEnd = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly string _ownRoot = Directory.CreateTempSubdirectory("helper-").FullName;
    private HelperFolder? _folder;

    public HelperLab() => Root = _ownRoot;

    /// <summary>Two helpers of one computer share it.</summary>
    public string Root { get; init; }

    public FakeComputer Computer { get; init; } = new();

    public FastClock Clock { get; } = new();

    /// <summary>The clock stands, or a slow test computer would run into the time limits. Only a test about time lets it run.</summary>
    public bool TimeRuns { get; set; }

    public Task Helper { get; private set; } = Task.CompletedTask;

    public HelperConnection App { get; private set; } = null!;

    public string Core => Path.Combine(Root, "core");

    public string Data => Path.Combine(Root, "data");

    public string Journal => Path.Combine(Data, "journal.txt");

    /// <summary>The folder of the app, with the programs beside the helper.</summary>
    public string Beside => Path.Combine(Root, "beside");

    /// <summary>Of every start of a tunnel that is not cleared away.</summary>
    public string[] TunnelFolders => Directory.GetDirectories(Data, "tunnel-*");

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    /// <summary>The smallest plan, with these site lists. Each stands for a country or a category.</summary>
    public static RoutingPlan Plan(params string[] lists) => TunnelCases.WholeComputer(new FakeComputer().System) with
    {
        Sites =
        [
            .. lists.Select(list => list.StartsWith("geoip-", StringComparison.Ordinal)
                ? new SiteRoute(SiteKind.Country, list["geoip-".Length..], TrafficPath.Direct, [new(list, new byte[] { 1 })])
                : new SiteRoute(SiteKind.Category, list["geosite-".Length..], TrafficPath.Direct, [new(list, new byte[] { 1 })])),
        ],
    };

    public async Task ConnectAsync() => App = new HelperConnection(await OpenAsync(Code));

    /// <summary>Starts the helper with this code and lets it connect.</summary>
    /// <returns>The end of the app.</returns>
    public async Task<Stream> OpenAsync(string code)
    {
        Directory.CreateDirectory(Beside);
        if (!File.Exists(Path.Combine(Beside, "box"))) await File.WriteAllTextAsync(Path.Combine(Beside, "box"), SingBox, Cancel);
        Computer.ReadJournal = () => File.Exists(Journal) ? File.ReadAllText(Journal).ReplaceLineEndings(" ") : "none";

        var name = $"OnionHop-test-{Guid.NewGuid():N}";
        var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await Task.WhenAll(server.WaitForConnectionAsync(Cancel), client.ConnectAsync(Cancel));
        Helper = RunAsync(new HelperConnection(client), code);
        return server;
    }

    /// <summary>With the words of both sides at the start.</summary>
    public async Task<HelperEvent.Welcome> WelcomeAsync()
    {
        await ConnectAsync();
        return Assert.IsType<HelperEvent.Welcome>((await AskAsync(new HelperCommand.Hello(HelperConnection.Protocol)))[^1]);
    }

    public Task SendAsync(HelperCommand command) => App.SendAsync(command, Cancel);

    public async Task<IReadOnlyList<HelperEvent>> AskAsync(HelperCommand command)
    {
        await SendAsync(command);
        return await AnswerAsync();
    }

    /// <summary>Everything up to the next answer, without the lines of the tunnel program.</summary>
    public Task<IReadOnlyList<HelperEvent>> AnswerAsync() => HearUntilAsync(happened => happened is HelperEvent.Done or HelperEvent.Failed or HelperEvent.Welcome);

    public async Task<IReadOnlyList<HelperEvent>> HearUntilAsync(Predicate<HelperEvent> isLast)
    {
        const int most = 200;
        var heard = new List<HelperEvent>();
        do heard.Add(await HearAsync());
        while (!isLast(heard[^1]) && heard.Count < most);
        return [.. heard.Where(happened => happened is not HelperEvent.LogLine)];
    }

    public async Task<HelperEvent> HearAsync() =>
        await WaitAsync(App.ReadEventAsync(Cancel)) ?? throw new EndOfStreamException("The helper is gone.");

    /// <summary>Starts a tunnel that works.</summary>
    public async Task StartAsync(params string[] lists) => Assert.IsType<HelperEvent.Done>((await AskAsync(new HelperCommand.StartTunnel(Plan(lists), Block: false)))[^1]);

    /// <summary>The same with the block.</summary>
    public async Task StartBlockedAsync(RoutingPlan? plan = null) => Assert.IsType<HelperEvent.Done>((await AskAsync(new HelperCommand.StartTunnel(plan ?? Plan(), Block: true)))[^1]);

    /// <summary>The time comes at which the helper looks at the block by itself.</summary>
    public void PassTheTimeBetweenLooks() => Clock.Advance(BlockKeeper.TimeBetweenLooks);

    /// <summary>The app was ended, and its pipe with it.</summary>
    public async Task CloseAsync()
    {
        App.Dispose();
        await WaitForEndAsync();
    }

    /// <summary>Only its process has ended. Something it has started still holds the pipe.</summary>
    public async Task EndAppAsync()
    {
        _appGone.SetResult();
        await WaitForEndAsync();
    }

    /// <summary>As systemd does with all programs of a service that is stopped.</summary>
    public void TellToEnd() => _toldToEnd.SetResult();

    public Task WaitForEndAsync() => TimeRuns ? Clock.RunUntilAsync(Helper, secondsPerStep: 1) : Helper.InTimeAsync();

    public void NothingIsLeft()
    {
        Assert.False(Computer.Adapter);
        Assert.False(Computer.Rules);
        Assert.False(File.Exists(Journal));
        Assert.Empty(TunnelFolders);
    }

    public async ValueTask DisposeAsync()
    {
        App?.Dispose();
        await Clock.RunUntilAsync(Helper, secondsPerStep: 1);
        _folder?.Dispose();
        Directory.Delete(_ownRoot, recursive: true);
    }

    private Task<T> WaitAsync<T>(Task<T> work) => TimeRuns ? Clock.RunUntilAsync(work, secondsPerStep: 1) : work.InTimeAsync();

    private async Task RunAsync(HelperConnection app, string code)
    {
        var programs = new Dictionary<string, string> { ["box"] = CoreFolderTests.Sha256(SingBox) };
        _folder = new HelperFolder(Data, Computer, Clock);
        using var session = new HelperSession(app, code, _folder, new CoreFolder(Core, new Version(3, 99, 0), Beside, programs, "box", Computer), new SystemParts(Computer, Computer.Block, Computer.Programs, Computer.Firewall, Clock));
        await session.RunAsync(_appGone.Task, _toldToEnd.Task);
        _folder.Dispose();
    }
}
