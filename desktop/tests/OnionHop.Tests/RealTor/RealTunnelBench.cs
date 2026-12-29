using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using OnionHop.Core.Connecting;
using OnionHop.Platform;
using OnionHop.Tests.Connecting;
using OnionHop.Tests.Guards;
using OnionHop.Tests.Platform;
using OnionHop.Tunnel;

namespace OnionHop.Tests.RealTor;

/// <summary>
/// The real helper, the real tunnel program and the parts that the app uses, for tests with the real Tor network. They run
/// only on machines of GitHub that are thrown away afterwards, see ci/tunnel-real.ps1, which also records what goes over the
/// network adapter and looks for the marks of these tests in it.
/// </summary>
[SupportedOSPlatform("windows")]
public abstract class RealTunnelBench : IAsyncLifetime
{
    private protected static readonly TimeSpan TimeToConnect = TimeSpan.FromMinutes(4);

    /// <summary>What ci/packets.py has to find on the network adapter.</summary>
    private protected const string Must = "must", Never = "never";

    private protected static readonly Uri Page = new("https://check.torproject.org/api/ip");

    /// <summary>The machine must not lose its contact to GitHub, and that is what a program set to direct is for.</summary>
    private static readonly AppRule[] OfTheMachine =
        [.. ((string[])["Runner.Worker.exe", "Runner.Listener.exe", "hosted-compute-agent.exe", "provjobd.exe", "WindowsAzureGuestAgent.exe", "WaAppAgent.exe", "Contact.exe"]).Select(name => new AppRule(new AppMatcher(MatchKind.Name, name), TrafficPath.Direct))];

    private readonly ConcurrentQueue<string> _log = new();
    private readonly long _began = Stopwatch.GetTimestamp();
    private ThisComputer _computer = null!;
    private TunnelHost _helper = null!;
    private Process _sender = null!;

    private static string? Lab => Environment.GetEnvironmentVariable("ONIONHOP_TUNNEL_LAB");

    /// <summary>Programs that know no proxy.</summary>
    private protected static string TorCurl => Path.Combine(Lab!, "tor", "TorCurl.exe");

    private protected static string DirectCurl => Path.Combine(Lab!, "direct", "DirectCurl.exe");

    /// <summary>Has no rule for the whole computer, so it goes through Tor.</summary>
    private static string PowerShell => Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");

    private static string EndOfSender => Path.Combine(Lab!, "no-more.txt");

    private protected static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static AppRule DirectRule => new(new AppMatcher(MatchKind.ExactPath, DirectCurl), TrafficPath.Direct);

    private protected WholeConnection Connection { get; private set; } = null!;

    /// <summary>The state of the machine before the test, one line for each thing.</summary>
    private protected string[] Before { get; private set; } = [];

    private protected ConnectionService Service => Connection.Service;

    /// <summary>With the block, as it is without any choice of the user.</summary>
    private protected ConnectionRequest Whole => Connection.Request with { Block = true, Coverage = new Coverage.WholeComputer([DirectRule, .. OfTheMachine]) };

    private protected ConnectionRequest SomeApps => Connection.Request with { Block = true, Coverage = new Coverage.SomeApps([.. ((string[])[TorCurl, PowerShell]).Select(program => new AppRule(new AppMatcher(MatchKind.ExactPath, program), TrafficPath.Tor))]) };

    public async ValueTask InitializeAsync()
    {
        Assert.SkipUnless(RealBench.Package is not null && Lab is not null && RealDesktop.IsDisposable, "Starts the real Tor and a tunnel on the computer.");
        Before = await StateAsync();
        _computer = new ThisComputer(RealBench.Package!, preview: true, TimeProvider.System, _log.Enqueue);
        _helper = TunnelHost.OfThisComputer(TimeProvider.System);
        Connection = await WholeConnection.OpenAsync(_computer.Parts, web: null, parts => parts, _helper);
        File.Delete(EndOfSender);
        FromNow(isInTor: false, TestContext.Current.TestMethod!.MethodName);
        _sender = Process.Start(PowerShell, [.. OfScript("tunnel-sender.ps1"), EndOfSender]);
    }

    public async ValueTask DisposeAsync()
    {
        if (Connection is null) return;
        FromNow(isInTor: false, "the end");
        await MachineAsync("let go");
        await File.WriteAllTextAsync(EndOfSender, "", CancellationToken.None);
        await _sender.WaitForExitAsync(CancellationToken.None);
        _sender.Dispose();
        await Connection.DisposeAsync();
        await _helper.DisposeAsync();
        _computer.Dispose();
        GC.SuppressFinalize(this);
        if (TestContext.Current.TestState?.Result != TestResult.Failed) return;

        // A block that stands after a mistake would cut off the machine, and the next test too.
        await MachineAsync("take the block away");
        foreach (var line in _log.TakeLast(80)) RealBench.Say(line);
    }

    private protected async Task ConnectAsync(ConnectionRequest request)
    {
        var began = Stopwatch.GetTimestamp();
        await Service.ConnectAsync(request);
        if (request.Block)
        {
            var onlySome = request.Coverage is Coverage.SomeApps;
            await Connection.UntilAsync(shot => shot.TrafficBlocked && shot.BlocksOnlyApps == onlySome, TimeToConnect);
            FromNow(isInTor: true, "the block stands, and Tor does not run yet");
            Assert.Empty(Process.GetProcessesByName("tor"));
            Say($"the block stands after {Stopwatch.GetElapsedTime(began).TotalSeconds:0.0} s");
        }

        await CarriesAsync("connected", began);
        Assert.Equal(request.Block, Service.Current.TrafficBlocked);
    }

    /// <summary>The user changes something while connected. With the block nothing of a program in Tor leaves meanwhile.</summary>
    private protected async Task ChangeAsync(ConnectionRequest request, string what)
    {
        FromNow(isInTor: request.Block, what);
        Assert.Null(await Service.ApplyAsync(request));
        var changed = Stopwatch.GetTimestamp();
        await Connection.UntilAsync(shot => shot.Tunnel != TunnelCarrying.Yes, TimeToConnect);
        await CarriesAsync(what, changed);
    }

    private protected async Task CarriesAsync(string what, long since)
    {
        var shot = await Connection.UntilAsync(shot => shot is { State: ConnectionState.Connected, Tunnel: TunnelCarrying.Yes }, TimeToConnect);
        FromNow(isInTor: true, what);
        Say($"{what}: a page through the tunnel after {Stopwatch.GetElapsedTime(since).TotalSeconds:0} s, {shot.Notices}");
    }

    private protected async Task DisconnectAsync()
    {
        var began = Stopwatch.GetTimestamp();
        FromNow(isInTor: false, "disconnected");
        await Service.DisconnectAsync();
        Say($"off after {Stopwatch.GetElapsedTime(began).TotalSeconds:0.0} s");
        Assert.Equal(Snapshot.Off with { Version = Service.Current.Version }, Service.Current);
        await AsBeforeAsync();
    }

    /// <summary>The helper itself still waits for the next tunnel, until OnionHop ends.</summary>
    private protected async Task AsBeforeAsync()
    {
        string[] now = [], before = [.. Before.Where(IsLasting)];
        for (var tries = 0; tries < 5; tries++)
        {
            now = [.. (await StateAsync()).Where(IsLasting)];
            if (now.SequenceEqual(before)) break;
            await Task.Delay(TimeSpan.FromSeconds(2), Cancel);
        }

        Assert.True(now.SequenceEqual(before), $"New: {string.Join(", ", now.Except(before).Select(Hidden))}. Gone: {string.Join(", ", before.Except(now).Select(Hidden))}");
        Say("routes, names, proxy and firewall are as before");

        static bool IsLasting(string line) => !line.StartsWith("program OnionHopHelper", StringComparison.Ordinal) && !line.StartsWith("file of the helper", StringComparison.Ordinal);
    }

    /// <summary>The page says from where it was asked. Some exits are broken, and a user would ask again too.</summary>
    private protected static async Task<IPAddress> OpenPageAsync(string program, bool isTor)
    {
        for (var tries = 1; ; tries++)
        {
            var (code, text) = await CurlAsync(program, Page.ToString(), "--show-error", "--max-time", "30");
            if (code == 0 && text.StartsWith('{'))
            {
                using var answer = JsonDocument.Parse(text);
                Assert.Equal(isTor, answer.RootElement.GetProperty("IsTor").GetBoolean());
                return IPAddress.Parse(answer.RootElement.GetProperty("IP").GetString()!);
            }

            Assert.True(tries < 5, $"{Path.GetFileName(program)} got no page, the last time with {code}. {Hidden(text)}");
            await Task.Delay(TimeSpan.FromSeconds(1), Cancel);
        }
    }

    /// <summary>
    /// A name, a site by its address, a packet without a connection and IPv6: the ways on which something could get past Tor.
    /// Nobody answers there. What counts is whether it was seen on the network adapter.
    /// </summary>
    private protected static async Task LeaveMarksAsync(string who, string program, bool isSeen)
    {
        await CurlAsync(program, $"https://{Mark(isSeen ? Must : Never, $"the name of a site, {who}")}.example.com/", "--max-time", "10");
        await CurlAsync(program, $"http://{Mark(isSeen ? Must : Never, $"an address, {who}", number => $"192.0.2.{number}")}/", "--max-time", "4");
        await CurlAsync(program, $"tftp://{Mark(isSeen ? Must : Never, $"UDP, {who}", number => $"198.51.100.{number}")}/file", "--max-time", "4");
        await CurlAsync(program, $"http://[{Mark(isSeen ? Must : Never, $"IPv6, {who}", number => $"2001:db8:77::{number:x}")}]/", "--max-time", "4");
    }

    /// <summary>As some torrent programs and calls in a browser do it. Only the block stops them (E2, E5).</summary>
    private protected static async Task TieToAdapterAsync(string who, bool isSeen)
    {
        var address = NetworkInterface.GetAllNetworkInterfaces()
            .Where(card => card.OperationalStatus == OperationalStatus.Up && card.Name != Core.Contracts.TunnelAdapter.Name)
            .Select(card => card.GetIPProperties()).Where(card => card.GatewayAddresses.Any(gateway => gateway.Address.AddressFamily == AddressFamily.InterNetwork))
            .SelectMany(card => card.UnicastAddresses).First(card => card.Address.AddressFamily == AddressFamily.InterNetwork).Address;
        await CurlAsync(TorCurl, $"http://{Mark(isSeen ? Must : Never, $"tied to the network adapter, {who}", number => $"192.0.2.{number}")}/", "--interface", address.ToString(), "--max-time", "4");
    }

    /// <summary>
    /// A connection of this program here from before the tunnel (#83). It keeps the address of the network adapter, so the
    /// tunnel does not lead it. Dispose it at the end of the test.
    /// </summary>
    private protected static async Task<UdpClient> OpenOldConnectionAsync()
    {
        var old = new UdpClient();
        old.Connect(IPAddress.Parse("198.51.100.251"), 9);
        await old.SendAsync("before the tunnel"u8.ToArray(), Cancel);
        return old;
    }

    private protected static async Task SendOnAsync(UdpClient old, string who, bool isSeen)
    {
        var word = Encoding.ASCII.GetBytes(Mark(isSeen ? Must : Never, $"a connection from before the tunnel, {who}"));
        for (var i = 0; i < 3; i++)
        {
            try
            {
                await old.SendAsync(word, Cancel);
            }
            catch (SocketException)
            {
                // The block says no at once.
            }

            await Task.Delay(TimeSpan.FromMilliseconds(300), Cancel);
        }
    }

    /// <summary>What the tunnel says to a program that asks for a name of this kind, and after how long. It waits for 15 s.</summary>
    private protected static async Task<string> AskForNameAsync(string type)
    {
        var began = Stopwatch.GetTimestamp();
        var name = Mark(Never, $"a question for {type} by a program in Tor");
        var (_, text) = await RunAsync(Path.Combine(Environment.SystemDirectory, "nslookup.exe"), $"-type={type}", "-timeout=15", "-retry=1", $"{name}.example.com");
        var took = Stopwatch.GetElapsedTime(began);

        // Before the first empty line stands which server was asked.
        var answer = text.ReplaceLineEndings("\n").Split("\n\n", 2)[^1].Replace('\n', ' ').Replace(name, "(name)", StringComparison.OrdinalIgnoreCase).Trim();
        return $"after {took.TotalSeconds:0.0} s: {Hidden(answer)}";
    }

    /// <summary>For ci/packets.py, which looks for it in all that went over the network adapter.</summary>
    /// <param name="rule">Whether it must be there or must not.</param>
    /// <param name="what">For the reader of the result.</param>
    /// <param name="address">Makes an address from a number that no other mark has. Null: a part of a name.</param>
    private protected static string Mark(string rule, string what, Func<int, string>? address = null)
    {
        var file = Path.Combine(Lab!, "marks.txt");
        var number = File.ReadAllLines(file).Length + 1;
        var word = address is null ? $"onionhop{number}x{Random.Shared.Next(100000, 1000000)}" : address(number);
        File.AppendAllLines(file, [$"{rule} {word} {what}"]);
        return word;
    }

    /// <summary>For ci/packets.py too: from now on nothing of ci/tunnel-sender.ps1 may be on the network adapter, or it may again.</summary>
    private protected static void FromNow(bool isInTor, string what) =>
        File.AppendAllLines(Path.Combine(Lab!, "times.txt"), [$"{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()} {(isInTor ? "in" : "out")} {what}"]);

    private static string[] OfScript(string name) => ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", Path.Combine(SourceTree.Desktop, "ci", name)];

    private protected static Task<(int Code, string Text)> CurlAsync(string program, string address, params string[] more) => RunAsync(program, ["--silent", "--noproxy", "*", .. more, address]);

    private protected static async Task<string[]> StateAsync() => (await MachineAsync("state")).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private protected static Task<string> MachineAsync(params string[] what) => ScriptAsync("tunnel-machine.ps1", what);

    /// <summary>Of the folder ci, in a program that belongs into Tor.</summary>
    private protected static async Task<string> ScriptAsync(string name, params string[] what)
    {
        var (code, text) = await RunAsync(PowerShell, [.. OfScript(name), .. what]);
        return code == 0 ? text : throw new IOException($"{name} {string.Join(' ', what)}: {Hidden(text)}");
    }

    private protected static async Task<(int Code, string Text)> RunAsync(string program, params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(program, arguments) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        var (output, errors) = (process.StandardOutput.ReadToEndAsync(Cancel), process.StandardError.ReadToEndAsync(Cancel));
        await process.WaitForExitAsync(Cancel);
        return (process.ExitCode, await output + await errors);
    }

    private protected static void Kill(string name)
    {
        foreach (var process in Process.GetProcessesByName(name))
        {
            using (process) process.Kill();
        }
    }

    /// <summary>These results are public.</summary>
    private protected static string Hidden(string text) => new Core.Log.Redactor(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)).Clean(text);

    private protected void Say(string text) => RealBench.Say($"{Stopwatch.GetElapsedTime(_began).TotalSeconds,4:0} s  {text}");
}
