using System.Net;
using System.Net.NetworkInformation;
using Microsoft.Extensions.Time.Testing;
using OnionHop.Cli;
using OnionHop.Core.Connecting;
using OnionHop.Core.Log;
using OnionHop.Core.Net;
using OnionHop.Core.Runtime;
using OnionHop.Core.Storage;
using OnionHop.Tests.Fakes;

namespace OnionHop.Tests.Cli;

/// <summary>The command line with a fake Tor, a fake system and an empty folder for the settings.</summary>
internal sealed class CliBench : IDisposable
{
    /// <summary>Only so that a broken test ends.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private readonly CallLog _output = new();
    private readonly CallLog _errors = new();
    private readonly CancellationTokenSource _stop = new();

    public CliBench()
    {
        Engine = new FakeTorEngine(Calls);
        Proxy = new FakeSystemProxy(Calls);
    }

    public CallLog Calls { get; } = new();

    public FakeTorEngine Engine { get; }

    public FakeSystemProxy Proxy { get; }

    public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero));

    public string Folder { get; } = Directory.CreateTempSubdirectory("onionhop-cli-").FullName;

    /// <summary>What is typed at the prompt.</summary>
    public TextReader Input { get; set; } = TextReader.Null;

    public bool HasPerson { get; init; }

    public TextWriter? BrokenOutput { get; init; }

    public Func<Task> OnCleanUp { get; set; } = () => Task.CompletedTask;

    public Func<OpenConnection, OpenConnection> With { get; set; } = open => open;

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
            () => UserData.OpenAsync(Folder, SystemKind.Linux, new FakeSecretProtection(), Time, _ => { }),
            Open,
            async () =>
            {
                Calls.Add("clean up");
                await OnCleanUp();
            },
            () => [new NetworkCard("wlan0", "", NetworkInterfaceType.Wireless80211, true, false, [IPAddress.Parse("192.168.4.1")])],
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

    public void Dispose()
    {
        _stop.Dispose();
        Directory.Delete(Folder, recursive: true);
    }

    private Task<OpenConnection> Open(Action<string> log, CancellationToken cancel)
    {
        Log = log;
        var service = new ConnectionService(new ConnectionParts(Engine, Proxy, (_, _) => Task.FromResult<Reason?>(null), Time, log));
        return Task.FromResult(With(new OpenConnection(
            service,
            _ => Did("new route"),
            (country, _) => Did($"exit in {country ?? "any country"}"),
            (on, _) => Did($"proxy {(on ? "on" : "off")}"),
            () => Calls.Add("close"))));
    }

    private Task<Reason?> Did(string what)
    {
        Calls.Add(what);
        return Task.FromResult<Reason?>(null);
    }

    /// <summary>Can be read while others write.</summary>
    private sealed class Writer(CallLog texts) : StringWriter
    {
        public override void Write(string? value) => texts.Add(value ?? "");
    }
}
