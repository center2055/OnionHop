using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Text.Json;
using OnionHop.Core.Connecting;
using OnionHop.Platform;
using OnionHop.Tests.Connecting;
using OnionHop.Tests.Guards;
using OnionHop.Tests.Platform;
using OnionHop.Tunnel;

namespace OnionHop.Tests.RealTor;

/// <summary>
/// The whole computer and some apps through the real Tor network, with the real helper, the real tunnel program and the
/// parts that the app uses. They run only on machines of GitHub that are thrown away afterwards, see ci/tunnel-real.ps1,
/// which also records what goes over the network adapter and looks for the marks of these tests in it.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class RealTunnelTests : IAsyncLifetime
{
    private static readonly TimeSpan TimeToConnect = TimeSpan.FromMinutes(4);

    /// <summary>What ci/packets.py has to find on the network adapter.</summary>
    private const string Must = "must", Never = "never";

    private static readonly Uri Page = new("https://check.torproject.org/api/ip");

    /// <summary>The machine must not lose its contact to GitHub, and that is what a program set to direct is for.</summary>
    private static readonly AppRule[] OfTheMachine =
        [.. ((string[])["Runner.Worker.exe", "Runner.Listener.exe", "hosted-compute-agent.exe", "provjobd.exe", "WindowsAzureGuestAgent.exe", "WaAppAgent.exe"]).Select(name => new AppRule(new AppMatcher(MatchKind.Name, name), TrafficPath.Direct))];

    private readonly ConcurrentQueue<string> _log = new();
    private readonly long _began = Stopwatch.GetTimestamp();
    private ThisComputer _computer = null!;
    private TunnelHost _helper = null!;
    private WholeConnection _whole = null!;
    private Process _sender = null!;
    private string[] _before = [];

    private static string? Lab => Environment.GetEnvironmentVariable("ONIONHOP_TUNNEL_LAB");

    /// <summary>Programs that know no proxy.</summary>
    private static string TorCurl => Path.Combine(Lab!, "tor", "TorCurl.exe");

    private static string DirectCurl => Path.Combine(Lab!, "direct", "DirectCurl.exe");

    /// <summary>Has no rule for the whole computer, so it goes through Tor.</summary>
    private static string PowerShell => Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");

    private static string EndOfSender => Path.Combine(Lab!, "no-more.txt");

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static AppRule DirectRule => new(new AppMatcher(MatchKind.ExactPath, DirectCurl), TrafficPath.Direct);

    private ConnectionService Service => _whole.Service;

    private ConnectionRequest Whole => _whole.Request with { Coverage = new Coverage.WholeComputer([DirectRule, .. OfTheMachine]) };

    private ConnectionRequest SomeApps => _whole.Request with { Coverage = new Coverage.SomeApps([.. ((string[])[TorCurl, PowerShell]).Select(program => new AppRule(new AppMatcher(MatchKind.ExactPath, program), TrafficPath.Tor))]) };

    public async ValueTask InitializeAsync()
    {
        Assert.SkipUnless(RealBench.Package is not null && Lab is not null && RealDesktop.IsDisposable, "Starts the real Tor and a tunnel on the computer.");
        _before = await StateAsync();
        _computer = new ThisComputer(RealBench.Package!, preview: true, TimeProvider.System, _log.Enqueue);
        _helper = TunnelHost.OfThisComputer(TimeProvider.System);
        _whole = await WholeConnection.OpenAsync(_computer.Parts, web: null, parts => parts, _helper);
        File.Delete(EndOfSender);
        FromNow(isInTor: false, TestContext.Current.TestMethod!.MethodName);
        _sender = Process.Start(PowerShell, [.. OfScript("tunnel-sender.ps1"), EndOfSender]);
    }

    public async ValueTask DisposeAsync()
    {
        if (_whole is null) return;
        FromNow(isInTor: false, "the end");
        await MachineAsync("let go");
        await File.WriteAllTextAsync(EndOfSender, "", CancellationToken.None);
        await _sender.WaitForExitAsync(CancellationToken.None);
        _sender.Dispose();
        await _whole.DisposeAsync();
        await _helper.DisposeAsync();
        _computer.Dispose();
        if (TestContext.Current.TestState?.Result != TestResult.Failed) return;
        foreach (var line in _log.TakeLast(80)) RealBench.Say(line);
    }

    [Fact]
    public async Task The_whole_computer_goes_through_Tor_but_for_the_program_that_is_set_to_direct()
    {
        await ConnectAsync(Whole);
        Assert.True(Service.Current.Notices.HasFlag(ConnectionNotices.OldConnections));
        var first = await OpenPageAsync(TorCurl, isTor: true);
        await OpenPageAsync(DirectCurl, isTor: false);
        await LeaveMarksAsync("a program in Tor", TorCurl, isSeen: false);
        await LeaveMarksAsync("a program set to direct", DirectCurl, isSeen: true);
        await TieToAdapterAsync("whole computer");

        FromNow(isInTor: true, "New Identity");
        Assert.IsType<NewRouteResult.Taken>(await Service.NewRouteAsync());
        var second = await OpenPageAsync(TorCurl, isTor: true);
        Say($"after New Identity it comes out {(first.Equals(second) ? "at the same exit" : "elsewhere")}");

        // As after a change from Wi-Fi to a phone. The old server may be out of reach from here.
        FromNow(isInTor: true, "the network gets another server for names");
        await MachineAsync("other names");
        try
        {
            await OpenPageAsync(DirectCurl, isTor: false);
            await LeaveMarksAsync("a direct program after the change of the server for names", DirectCurl, isSeen: true);
            await LeaveMarksAsync("a program in Tor after that change", TorCurl, isSeen: false);
            await OpenPageAsync(TorCurl, isTor: true);
        }
        finally
        {
            await MachineAsync("old names");
        }

        await DisconnectAsync();
        await OpenPageAsync(TorCurl, isTor: false);
    }

    [Fact]
    public async Task Some_apps_and_then_the_whole_computer_and_a_site_that_goes_out_directly()
    {
        await ConnectAsync(SomeApps);
        await OpenPageAsync(TorCurl, isTor: true);
        await OpenPageAsync(DirectCurl, isTor: false);
        await LeaveMarksAsync("the chosen program", TorCurl, isSeen: false);
        await LeaveMarksAsync("a program that is not chosen", DirectCurl, isSeen: true);
        await TieToAdapterAsync("the chosen program");

        var tor = Assert.Single(Process.GetProcessesByName("tor")).Id;
        FromNow(isInTor: false, "a new plan");
        Assert.Null(await Service.ApplyAsync(Whole with { Sites = [new SiteRule(SiteKind.Domain, "example.org", TrafficPath.Direct)] }));
        var changed = Stopwatch.GetTimestamp();
        await _whole.UntilAsync(shot => shot.Tunnel != TunnelCarrying.Yes, TimeToConnect);
        await CarriesAsync("the new plan", changed);
        Assert.True(Service.Current.Notices.HasFlag(ConnectionNotices.WereOutside));
        Assert.Equal(tor, Assert.Single(Process.GetProcessesByName("tor")).Id);
        await OpenPageAsync(TorCurl, isTor: true);
        var site = Mark(Must, "a site set to direct, asked by a program in Tor");
        await CurlAsync(TorCurl, $"https://{site}.example.org/");
        await LeaveMarksAsync("the same program at other sites", TorCurl, isSeen: false);

        await DisconnectAsync();
    }

    [Fact]
    public async Task The_tunnel_program_is_killed_and_comes_back_with_the_same_Tor()
    {
        await ConnectAsync(Whole);
        var tor = Assert.Single(Process.GetProcessesByName("tor")).Id;
        for (var round = 1; round <= 3; round++)
        {
            var old = (await Dns.GetHostAddressesAsync(Page.Host, Cancel))[0];
            FromNow(isInTor: false, $"the tunnel program is killed, round {round}");
            Kill("sing-box");
            var killed = Stopwatch.GetTimestamp();
            await _whole.UntilAsync(shot => shot.Tunnel != TunnelCarrying.Yes, TimeToConnect);
            await CarriesAsync($"tunnel program killed, round {round}", killed);
            Assert.Equal(tor, Assert.Single(Process.GetProcessesByName("tor")).Id);
            Assert.True(Service.Current.Notices.HasFlag(ConnectionNotices.WereOutside));
            await OpenPageAsync(TorCurl, isTor: true);

            // A browser remembers it for longer than the system. The new program must not take it for another site.
            var (code, _) = await CurlAsync(TorCurl, $"https://{old}/", "--insecure", "--max-time", "10");
            Say($"an address from before leads nowhere now: {code}");
            Assert.NotEqual(0, code);

            // The helper starts it only three times a minute.
            await Task.Delay(TimeSpan.FromSeconds(25), Cancel);
        }

        await DisconnectAsync();
    }

    /// <summary>Tor gets nothing out for as long as it is pushed, so only the last step helps, a new one.</summary>
    [Fact]
    public async Task A_Tor_that_does_not_come_back_after_three_pushes_is_replaced_and_the_tunnel_stays()
    {
        await ConnectAsync(Whole);
        using var tor = Assert.Single(Process.GetProcessesByName("tor"));
        await MachineAsync("hold", tor.MainModule!.FileName);
        FromNow(isInTor: false, "the tunnel program is killed and Tor gets nothing out");
        Kill("sing-box");
        var killed = Stopwatch.GetTimestamp();
        await _whole.UntilAsync(shot => shot.State is ConnectionState.Reconnecting, TimeToConnect);
        Say($"given up after {Stopwatch.GetElapsedTime(killed).TotalSeconds:0} s");
        Assert.True(tor.WaitForExit(TimeSpan.FromSeconds(15)));
        Assert.Single(Process.GetProcessesByName("sing-box"));
        FromNow(isInTor: true, "the tunnel is back and Tor is replaced");
        await LeaveMarksAsync("a program in Tor while there is none", TorCurl, isSeen: false);

        await MachineAsync("let go");
        await CarriesAsync("a new Tor", killed);
        await OpenPageAsync(TorCurl, isTor: true);
        await DisconnectAsync();
    }

    [Fact]
    public async Task Tor_is_killed_and_nothing_goes_past_it_until_the_next_one_is_there()
    {
        // With such a rule the tunnel asks for the names of all sites through Tor.
        await ConnectAsync(Whole with { Sites = [new SiteRule(SiteKind.AddressRange, "203.0.113.0/24", TrafficPath.Blocked)] });
        using var tor = Assert.Single(Process.GetProcessesByName("tor"));
        await MachineAsync("hold", tor.MainModule!.FileName);
        FromNow(isInTor: true, "Tor is killed");
        tor.Kill();
        await _whole.UntilAsync(shot => shot.State is ConnectionState.Reconnecting, TimeToConnect);
        Assert.Single(Process.GetProcessesByName("sing-box"));
        await LeaveMarksAsync("a program in Tor after its end", TorCurl, isSeen: false);
        Say($"a question for A meanwhile: {await AskForNameAsync("A")}");
        var refused = await AskForNameAsync("TXT");
        Say($"a question for TXT meanwhile: {refused}");
        Assert.Contains("Server failed", refused, StringComparison.OrdinalIgnoreCase);
        await OpenPageAsync(DirectCurl, isTor: false);

        var held = Stopwatch.GetTimestamp();
        await MachineAsync("let go");
        await CarriesAsync("the next Tor", held);
        await OpenPageAsync(TorCurl, isTor: true);
        foreach (var type in (string[])["A", "TXT", "MX"]) Say($"the same question with Tor: {await AskForNameAsync(type)}");
        await DisconnectAsync();
    }

    [Fact]
    public async Task The_helper_is_killed_and_Repair_puts_everything_back()
    {
        await ConnectAsync(Whole);
        FromNow(isInTor: false, "the helper is killed");
        Kill("OnionHopHelper");
        await Assert.ThrowsAsync<InvalidOperationException>(() => _whole.UntilAsync(_ => false, TimeToConnect));
        var failure = Assert.IsType<ConnectionState.Failed>(Service.Current.State).Report.Main;
        Assert.Equal((ReasonCode.TunnelStopped, true, true), (failure.Code, Service.Current.CleanUpNeeded, Service.Current.RepairNeeded));
        Assert.Empty(Process.GetProcessesByName("tor"));
        await Task.Delay(TimeSpan.FromSeconds(2), Cancel);
        Say($"left: {string.Join(", ", (await StateAsync()).Except(_before).Select(Hidden))}");

        Assert.Null(await Service.RepairAsync());
        Assert.Equal((false, false), (Service.Current.CleanUpNeeded, Service.Current.RepairNeeded));
        await Service.DisconnectAsync();
        await AsBeforeAsync();
        await OpenPageAsync(TorCurl, isTor: false);
    }

    private async Task ConnectAsync(ConnectionRequest request)
    {
        var began = Stopwatch.GetTimestamp();
        await Service.ConnectAsync(request);
        await CarriesAsync("connected", began);
    }

    private async Task CarriesAsync(string what, long since)
    {
        var shot = await _whole.UntilAsync(shot => shot is { State: ConnectionState.Connected, Tunnel: TunnelCarrying.Yes }, TimeToConnect);
        FromNow(isInTor: true, what);
        Say($"{what}: a page through the tunnel after {Stopwatch.GetElapsedTime(since).TotalSeconds:0} s, {shot.Notices}");
    }

    private async Task DisconnectAsync()
    {
        var began = Stopwatch.GetTimestamp();
        FromNow(isInTor: false, "disconnected");
        await Service.DisconnectAsync();
        Say($"off after {Stopwatch.GetElapsedTime(began).TotalSeconds:0.0} s");
        Assert.Equal(Snapshot.Off with { Version = Service.Current.Version }, Service.Current);
        await AsBeforeAsync();
    }

    /// <summary>The helper itself still waits for the next tunnel, until OnionHop ends.</summary>
    private async Task AsBeforeAsync()
    {
        string[] now = [], before = [.. _before.Where(IsLasting)];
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
    private static async Task<IPAddress> OpenPageAsync(string program, bool isTor)
    {
        for (var tries = 1; ; tries++)
        {
            var (code, text) = await CurlAsync(program, Page.ToString(), "--max-time", "30");
            if (code == 0 && text.StartsWith('{'))
            {
                using var answer = JsonDocument.Parse(text);
                Assert.Equal(isTor, answer.RootElement.GetProperty("IsTor").GetBoolean());
                return IPAddress.Parse(answer.RootElement.GetProperty("IP").GetString()!);
            }

            Assert.True(tries < 5, $"{Path.GetFileName(program)} got no page, the last time with {code}.");
            await Task.Delay(TimeSpan.FromSeconds(1), Cancel);
        }
    }

    /// <summary>
    /// A name, a site by its address, a packet without a connection and IPv6: the ways on which something could get past Tor.
    /// Nobody answers there. What counts is whether it was seen on the network adapter.
    /// </summary>
    private static async Task LeaveMarksAsync(string who, string program, bool isSeen)
    {
        await CurlAsync(program, $"https://{Mark(isSeen ? Must : Never, $"the name of a site, {who}")}.example.com/", "--max-time", "10");
        await CurlAsync(program, $"http://{Mark(isSeen ? Must : Never, $"an address, {who}", number => $"192.0.2.{number}")}/", "--max-time", "4");
        await CurlAsync(program, $"tftp://{Mark(isSeen ? Must : Never, $"UDP, {who}", number => $"198.51.100.{number}")}/file", "--max-time", "4");
        await CurlAsync(program, $"http://[{Mark(isSeen ? Must : Never, $"IPv6, {who}", number => $"2001:db8:77::{number:x}")}]/", "--max-time", "4");
    }

    /// <summary>
    /// As some torrent programs and calls in a browser do it. It gets past the tunnel (E2, E5) until the block of step 19 is
    /// there. The packets are counted, and then the mark becomes a "never".
    /// </summary>
    private static async Task TieToAdapterAsync(string who)
    {
        var address = NetworkInterface.GetAllNetworkInterfaces()
            .Where(card => card.OperationalStatus == OperationalStatus.Up && card.Name != Core.Contracts.TunnelAdapter.Name)
            .Select(card => card.GetIPProperties()).Where(card => card.GatewayAddresses.Any(gateway => gateway.Address.AddressFamily == AddressFamily.InterNetwork))
            .SelectMany(card => card.UnicastAddresses).First(card => card.Address.AddressFamily == AddressFamily.InterNetwork).Address;
        await CurlAsync(TorCurl, $"http://{Mark("known", $"tied to the network adapter, {who}", number => $"192.0.2.{number}")}/", "--interface", address.ToString(), "--max-time", "4");
    }

    /// <summary>What the tunnel says to a program that asks for a name of this kind, and after how long. It waits for 15 s.</summary>
    private static async Task<string> AskForNameAsync(string type)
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
    private static string Mark(string rule, string what, Func<int, string>? address = null)
    {
        var file = Path.Combine(Lab!, "marks.txt");
        var number = File.ReadAllLines(file).Length + 1;
        var word = address is null ? $"onionhop{number}x{Random.Shared.Next(100000, 1000000)}" : address(number);
        File.AppendAllLines(file, [$"{rule} {word} {what}"]);
        return word;
    }

    /// <summary>For ci/packets.py too: from now on nothing of ci/tunnel-sender.ps1 may be on the network adapter, or it may again.</summary>
    private static void FromNow(bool isInTor, string what) =>
        File.AppendAllLines(Path.Combine(Lab!, "times.txt"), [$"{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()} {(isInTor ? "in" : "out")} {what}"]);

    private static string[] OfScript(string name) => ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", Path.Combine(SourceTree.Desktop, "ci", name)];

    private static Task<(int Code, string Text)> CurlAsync(string program, string address, params string[] more) => RunAsync(program, ["--silent", "--noproxy", "*", .. more, address]);

    private static async Task<string[]> StateAsync() => (await MachineAsync("state")).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static async Task<string> MachineAsync(params string[] what)
    {
        var (code, text) = await RunAsync(PowerShell, [.. OfScript("tunnel-machine.ps1"), .. what]);
        return code == 0 ? text : throw new IOException($"{string.Join(' ', what)}: {Hidden(text)}");
    }

    private static async Task<(int Code, string Text)> RunAsync(string program, params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(program, arguments) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        var (output, errors) = (process.StandardOutput.ReadToEndAsync(Cancel), process.StandardError.ReadToEndAsync(Cancel));
        await process.WaitForExitAsync(Cancel);
        return (process.ExitCode, await output + await errors);
    }

    private static void Kill(string name)
    {
        foreach (var process in Process.GetProcessesByName(name))
        {
            using (process) process.Kill();
        }
    }

    /// <summary>These results are public.</summary>
    private static string Hidden(string text) => new Core.Log.Redactor(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)).Clean(text);

    private void Say(string text) => RealBench.Say($"{Stopwatch.GetElapsedTime(_began).TotalSeconds,4:0} s  {text}");
}
