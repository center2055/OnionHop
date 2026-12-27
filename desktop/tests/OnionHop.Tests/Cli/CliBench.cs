using System.Net;
using System.Net.NetworkInformation;
using Microsoft.Extensions.Time.Testing;
using OnionHop.Cli;
using OnionHop.Core.Bridges.Supply;
using OnionHop.Core.Bridges.Testing;
using OnionHop.Core.Connecting;
using OnionHop.Core.Log;
using OnionHop.Core.Net;
using OnionHop.Core.Runtime;
using OnionHop.Core.Storage;
using OnionHop.Tests.Connecting;
using OnionHop.Tests.Fakes;

namespace OnionHop.Tests.Cli;

/// <summary>The command line with a connection among fakes and an empty folder for the settings.</summary>
internal sealed class CliBench : IAsyncDisposable
{
    /// <summary>Only so that a broken test ends.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private readonly CallLog _output = new();
    private readonly CallLog _errors = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly ConnectionBench _connection = new(noTunnel: new Reason(ReasonCode.NotInThisVersion, "The tunnel"));

    public CliBench() => Engine.Script = session =>
    {
        session.Route = Route;
        session.Report(100);
    };

    public CallLog Calls => _connection.Calls;

    public FakeTorEngine Engine => _connection.Engine;

    public FakeSystemProxy Proxy => _connection.Proxy;

    public FakeTimeProvider Time => _connection.Time;

    public ConnectionBench Connection => _connection;

    /// <summary>What every engine tells about its relays.</summary>
    public RouteInfo Route { get; set; } = new(RouteKnowledge.Known, null, false, null, new RelayHop("exit", "NL"));

    public string Folder { get; } = Directory.CreateTempSubdirectory("onionhop-cli-").FullName;

    /// <summary>What is typed at the prompt.</summary>
    public TextReader Input { get; set; } = TextReader.Null;

    public bool HasPerson { get; init; }

    public TextWriter? BrokenOutput { get; init; }

    public Func<Task> OnCleanUp { get; set; } = () => Task.CompletedTask;

    /// <summary>What websites answer the search for new lists.</summary>
    public Func<WebWay, WebQuestion, Task<WebAnswer>> OnAsk { get; set; } = (_, _) => throw new WebFailure("Nobody is there");

    /// <summary>Gives the tester of bridges, behind the proxy of the user.</summary>
    public Func<UpstreamProxy?, BridgeTester> OnTest { get; set; } = _ => throw new NotSupportedException();

    public bool HasNetwork { get; set; } = true;

    /// <summary>Gets the log as the parts of the connection write it.</summary>
    public Action<string> Log { get; private set; } = _ => { };

    public string Output => string.Concat(_output.All).ReplaceLineEndings("\n");

    public string Errors => string.Concat(_errors.All).ReplaceLineEndings("\n");

    public void Stop() => _stop.Cancel();

    public Task<int> RunAsync(params string[] arguments) => StartAsync(arguments).WaitAsync(Patience, CancellationToken.None);

    /// <summary>Types these lines at the prompt, then the input ends.</summary>
    public Task<int> TypeAsync(params string[] lines)
    {
        Input = new StringReader(string.Join('\n', lines));
        return RunAsync();
    }

    public Task<int> StartAsync(params string[] arguments)
    {
        var terminal = new Terminal(Input, BrokenOutput ?? new Writer(_output), BrokenOutput ?? new Writer(_errors), HasPerson);
        return new CommandLine(new CommandLineParts(
            terminal,
            () => UserData.OpenAsync(Folder, SystemKind.Linux, new FakeSecretProtection(), TimeProvider.System, _ => { }),
            Open,
            async () =>
            {
                Calls.Add("clean up");
                await OnCleanUp();
            },
            () => [new NetworkCard("wlan0", "", NetworkInterfaceType.Wireless80211, HasNetwork, false, [IPAddress.Parse("192.168.4.1")])],
            new Redactor("/home/jane"),
            Time,
            "3.99.0+0123456789abcdef")).RunAsync(arguments, _stop.Token);
    }

    /// <summary>Waits until this stands in the output or the errors.</summary>
    public Task SeesAsync(string text) => UntilAsync(() => (Output + Errors).Contains(text, StringComparison.Ordinal), text);

    public async Task UntilAsync(Func<bool> isSo, string what)
    {
        using var over = new CancellationTokenSource(Patience);
        while (!isSo())
        {
            Assert.False(over.IsCancellationRequested, $"Never seen: {what}\n{Output}\n{Errors}");
            await Task.Delay(5, CancellationToken.None);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Dispose();
        await _connection.DisposeAsync();
        Directory.Delete(Folder, recursive: true);
    }

    private OpenConnection Open(UserData data, Action<string> log)
    {
        Log = log;
        var supply = new BridgeSupply(data.PublicBridges, (way, question, _) => OnAsk(way, question), (_, _) => throw new NotSupportedException(), Time, new Random(1), log);
        return new OpenConnection(_connection.Service, supply, OnTest, () =>
        {
            Calls.Add("close");
            supply.Dispose();
            return ValueTask.CompletedTask;
        });
    }

    /// <summary>Can be read while others write.</summary>
    private sealed class Writer(CallLog texts) : StringWriter
    {
        public override void Write(string? value) => texts.Add(value ?? "");
    }
}
