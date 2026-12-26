using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.Versioning;
using OnionHop.Core.Connecting;
using OnionHop.Platform;
using OnionHop.Platform.Windows;
using OnionHop.Tests.Net;
using OnionHop.Tests.Tunnel;
using OnionHop.Tunnel;
using OnionHop.Tunnel.SingBox;

namespace OnionHop.Tests.Platform;

/// <summary>
/// The real helper with the real sing-box on a real Windows: this program is the app and runs as a normal user, the helper
/// runs under the account of the administrator. Only on machines of GitHub that are thrown away afterwards, see
/// .github/workflows/desktop-helper.yml.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class RealHelperTests : IAsyncDisposable
{
    private const string VictimFile = "ONIONHOP_VICTIM";
    private const string Clean = "programs=0 adapters=0 routes=0 rules=0 files=0 journal=none";

    /// <summary>What the plan promises after the end of the app and of the tunnel program.</summary>
    private static readonly TimeSpan Promised = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    private readonly List<HelperEvent> _heard = [];
    private readonly TaskCompletionSource<Reason> _lost = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TunnelHost _host;

    public RealHelperTests()
    {
        Assert.SkipWhen(AdminSide.Folder is null, "Starts a tunnel on the computer.");
        _host = Host();
        _host.Happened += happened =>
        {
            lock (_heard) _heard.Add(happened);
        };
        _host.Lost += reason => _lost.TrySetResult(reason);
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static string TorCurl => Path.Combine(AdminSide.Folder!, "curl", "TorCurl.exe");

    /// <summary>A test that fails in the middle must not leave its tunnel to the next one.</summary>
    public async ValueTask DisposeAsync()
    {
        if (TestContext.Current.TestState?.Result == TestResult.Failed)
        {
            foreach (var line in Heard<HelperEvent.LogLine>().Select(line => line.Text).Where(text => text.Contains("FATAL", StringComparison.Ordinal)).TakeLast(5)) Say(line);
            Say(await AdminSide.AskAsync("look"));
        }

        await _host.DisposeAsync();
        await AdminSide.AskAsync("restore core");
        Say($"Left at the end: {await AdminSide.AskAsync("clean up")}");
    }

    [Fact]
    public async Task Ten_times_up_and_down_without_a_leftover()
    {
        await using var lab = new ProxyLab();
        await TimeAsync("helper started and greeted", () => WorksAsync(_host.AskPermissionAsync(Cancel)));
        for (var round = 1; round <= 10; round++)
        {
            await TimeAsync($"up, round {round}", () => WorksAsync(_host.StartAsync(Plan(lab), block: false, Cancel)));
            Assert.Equal("programs=1 adapters=1 rules=3", await LookAsync("programs", "adapters", "rules"));
            Assert.Equal("home.example", Adapter()?.GetIPProperties().DnsSuffix);

            await TimeAsync($"down, round {round}", () => WorksAsync(_host.StopAsync(keepBlock: false)));
            Assert.Null(Adapter());
            Assert.Equal(Clean, await AdminSide.AskAsync("look"));
        }

        Assert.Empty(Heard<HelperEvent.CoreExited>());
        Assert.DoesNotContain(Heard<HelperEvent.LogLine>(), line => line.Text.StartsWith("The tunnel runs without", StringComparison.Ordinal));

        // Windows remembers an adapter after its end. It has to be the same one each time and not one more.
        Assert.Equal("OnionHop", await AdminSide.AskAsync("known adapters"));
    }

    /// <summary>The program runs as administrator, and the journal and the site lists are nobody's business.</summary>
    [Fact]
    public async Task A_normal_user_cannot_write_into_the_protected_folders()
    {
        await using var lab = new ProxyLab();
        await WorksAsync(_host.AskPermissionAsync(Cancel));
        await WorksAsync(_host.StartAsync(Plan(lab), block: false, Cancel));
        var folders = new ProtectedFolders(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));

        Assert.True(File.Exists(Path.Combine(folders.CoreOfThisVersion, ProtectedFolders.TunnelProgramName)));
        Assert.Throws<UnauthorizedAccessException>(() => File.WriteAllText(Path.Combine(folders.CoreOfThisVersion, "new.txt"), ""));
        Assert.Throws<UnauthorizedAccessException>(() => Directory.GetFiles(folders.HelperData));

        // The folder around them stays an ordinary one: a setup that comes later puts the app in there.
        Assert.Contains(folders.Core, Directory.GetDirectories(Path.GetDirectoryName(folders.Core)!));
    }

    /// <summary>During the check of the configuration, the start of the program or the wait for the first name.</summary>
    [Fact]
    public async Task A_start_that_is_canceled_leaves_nothing_at_any_moment()
    {
        await using var lab = new ProxyLab();
        await WorksAsync(_host.AskPermissionAsync(Cancel));
        var canceled = 0;
        for (var moment = 0; moment <= 1000; moment += 100)
        {
            using var cancel = new CancellationTokenSource(moment);
            var time = Stopwatch.StartNew();
            try
            {
                await WorksAsync(_host.StartAsync(Plan(lab), block: false, cancel.Token));
                Say($"up before {moment} ms");
                await WorksAsync(_host.StopAsync(keepBlock: false));
            }
            catch (OperationCanceledException)
            {
                canceled++;
                Say($"canceled after {moment} ms, undone after {Seconds(time)}");
            }

            Assert.Equal(Clean, await AdminSide.AskAsync("look"));
        }

        Assert.NotEqual(0, canceled);
        Assert.DoesNotContain(Heard<HelperEvent.LogLine>(), line => line.Text.StartsWith("Not undone", StringComparison.Ordinal));
    }

    /// <summary>Installed, portable or on the command line: the first one that has a tunnel keeps it.</summary>
    [Fact]
    public async Task A_second_OnionHop_leaves_the_tunnel_of_the_first_one_alone()
    {
        await using var lab = new ProxyLab();
        await WorksAsync(_host.AskPermissionAsync(Cancel));
        await WorksAsync(_host.StartAsync(Plan(lab), block: false, Cancel));

        await using (var second = Host())
        {
            await WorksAsync(second.AskPermissionAsync(Cancel));
            var refused = await second.StartAsync(Plan(lab), block: false, Cancel);
            Say(refused!.ToString());
            Assert.Equal(ReasonCode.TunnelStartFailed, refused.Code);
        }

        Assert.Equal("programs=1 adapters=1 rules=3", await LookAsync("programs", "adapters", "rules"));
        await CurlAsync();
        Assert.NotEqual(0, Pages(lab));
    }

    [Fact]
    public async Task What_3x_has_left_behind_is_removed()
    {
        Assert.Contains("OnionHopab12", (await AdminSide.AskAsync("add old adapter")).Split(' '));

        await WorksAsync(_host.AskPermissionAsync(Cancel));

        Assert.DoesNotContain("OnionHopab12", (await AdminSide.AskAsync("known adapters")).Split(' '));
    }

    [Fact]
    public async Task A_chosen_program_goes_through_Tor_and_a_new_plan_changes_that()
    {
        await using var lab = new ProxyLab();
        await WorksAsync(_host.AskPermissionAsync(Cancel));
        await WorksAsync(_host.StartAsync(Plan(lab), block: false, Cancel));

        await CurlAsync();
        var before = Pages(lab);
        Assert.NotEqual(0, before);

        await TimeAsync("new plan", () => WorksAsync(_host.StartAsync(Plan(lab) with { Apps = [new(new(MatchKind.ExactPath, TorCurl), TrafficPath.Blocked, null)] }, block: false, Cancel)));
        await CurlAsync();
        Assert.Equal(before, Pages(lab));
        Assert.Equal("programs=1 adapters=1 rules=3", await LookAsync("programs", "adapters", "rules"));
    }

    [Fact]
    public async Task The_word_about_Tor_arrives()
    {
        await using var lab = new ProxyLab();
        await WorksAsync(_host.AskPermissionAsync(Cancel));
        await WorksAsync(_host.StartAsync(Plan(lab, "geoip-good"), block: false, Cancel));

        await WorksAsync(_host.TellTorReadyAsync(true));
        await WorksAsync(_host.TellTorReadyAsync(false));
    }

    [Fact]
    public async Task A_broken_site_list_is_left_out_and_named_issue_68()
    {
        await using var lab = new ProxyLab();
        await WorksAsync(_host.AskPermissionAsync(Cancel));

        await TimeAsync("up with a broken list", () => WorksAsync(_host.StartAsync(Plan(lab, "geoip-good", "geoip-broken", "geosite-good"), block: false, Cancel)));

        Assert.Equal([new HelperEvent.ListLeftOut("geoip-broken")], Heard<HelperEvent.ListLeftOut>());
    }

    [Fact]
    public async Task A_changed_tunnel_program_is_refused()
    {
        await using var lab = new ProxyLab();
        await AdminSide.AskAsync("change core");
        await WorksAsync(_host.AskPermissionAsync(Cancel));

        var reason = await _host.StartAsync(Plan(lab), block: false, Cancel);

        Say(reason!.ToString());
        Assert.Equal(ReasonCode.EngineMissing, reason.Code);
        Assert.Equal("programs=0 adapters=0", await LookAsync("programs", "adapters"));
    }

    /// <summary>One of them is in use, as after an update while the app runs.</summary>
    [Fact]
    public async Task Older_versions_that_do_not_run_are_removed()
    {
        await using var lab = new ProxyLab();
        await AdminSide.AskAsync("add old versions");
        await WorksAsync(_host.AskPermissionAsync(Cancel));

        await WorksAsync(_host.StartAsync(Plan(lab), block: false, Cancel));

        Assert.Equal($"3.2.0 {ProtectedFolders.ThisVersion}", await AdminSide.AskAsync("versions"));
    }

    [Fact]
    public async Task A_tunnel_program_that_was_ended_once_comes_back()
    {
        await using var lab = new ProxyLab();
        await WorksAsync(_host.AskPermissionAsync(Cancel));
        await WorksAsync(_host.StartAsync(Plan(lab), block: false, Cancel));

        var time = Stopwatch.StartNew();
        await AdminSide.AskAsync("end tunnel");
        await UntilAsync(() => Heard<HelperEvent.StateChanged>().Count(change => change.State.Tunnel == TunnelState.Running) == 2);

        Say($"back after {Seconds(time)}");
        Assert.InRange(time.Elapsed, TimeSpan.Zero, Promised);
        Assert.Single(Heard<HelperEvent.CoreExited>());
        await CurlAsync();
        Assert.NotEqual(0, Pages(lab));
    }

    [Fact]
    public async Task After_the_fourth_end_in_a_minute_everything_is_undone()
    {
        await using var lab = new ProxyLab();
        await WorksAsync(_host.AskPermissionAsync(Cancel));
        await WorksAsync(_host.StartAsync(Plan(lab), block: false, Cancel));

        for (var end = 1; end <= 4; end++)
        {
            await AdminSide.AskAsync("end tunnel");
            var wanted = end + 1;
            await UntilAsync(() => Heard<HelperEvent.StateChanged>() is var changes
                && (changes[^1].State.Tunnel == TunnelState.Off || changes.Count(change => change.State.Tunnel == TunnelState.Running) == wanted));
        }

        Assert.Equal(TunnelState.Off, Heard<HelperEvent.StateChanged>()[^1].State.Tunnel);
        Assert.Equal(4, Heard<HelperEvent.CoreExited>().Count);
        Assert.Equal(Clean, await AdminSide.AskAsync("look"));
    }

    [Fact]
    public async Task What_a_killed_helper_has_left_is_undone_by_the_next_one()
    {
        await using var lab = new ProxyLab();
        await WorksAsync(_host.AskPermissionAsync(Cancel));
        await WorksAsync(_host.StartAsync(Plan(lab), block: false, Cancel));

        await AdminSide.AskAsync("end helper");

        Assert.Equal(ReasonCode.TunnelStopped, (await _lost.Task.WaitAsync(Patience, Cancel)).Code);
        await TimeAsync("tunnel gone with the helper", () => UntilAsync(() => Adapter() is null));
        var left = await AdminSide.AskAsync("look");
        Say(left);
        Assert.Contains("programs=0", left, StringComparison.Ordinal);
        Assert.Contains("rules=3", left, StringComparison.Ordinal);

        await AdminSide.AskAsync("start another sing-box");
        await TimeAsync("repaired by a new helper", () => WorksAsync(_host.RepairAsync(Cancel)));
        Assert.Equal(Clean, await AdminSide.AskAsync("look"));

        // It could belong to another VPN.
        Assert.Equal("runs", await AdminSide.AskAsync("other sing-box"));
    }

    [Fact]
    public async Task Without_its_app_the_helper_undoes_everything_within_five_seconds()
    {
        var file = Path.Combine(AdminSide.Folder!, "talk", "victim-is-up");
        File.Delete(file);
        var start = new ProcessStartInfo(Environment.ProcessPath!, ["-noLogo", "-method", $"*{nameof(RealHelperTests)}.{nameof(Victim)}"]) { RedirectStandardOutput = true };
        start.Environment[VictimFile] = file;
        using var victim = Process.Start(start)!;
        var output = victim.StandardOutput.ReadToEndAsync(Cancel);
        await UntilAsync(() => File.Exists(file) || victim.HasExited);
        Assert.True(File.Exists(file), victim.HasExited ? await output : "");

        victim.Kill();
        var time = Stopwatch.StartNew();
        string left;
        do left = await AdminSide.AskAsync("look");
        while (left != Clean && time.Elapsed < Patience);

        Say($"everything undone after {Seconds(time)}");
        Assert.Equal(Clean, left);
        Assert.InRange(time.Elapsed, TimeSpan.Zero, Promised);
        await UntilAsync(() => Process.GetProcessesByName("OnionHopHelper").Length == 0);
    }

    /// <summary>Only for the test above, which starts it in a process of its own.</summary>
    [Fact]
    public async Task Victim()
    {
        var file = Environment.GetEnvironmentVariable(VictimFile);
        Assert.SkipWhen(file is null, "Is ended by force.");
        await using var lab = new ProxyLab();
        await WorksAsync(_host.AskPermissionAsync(Cancel));
        await WorksAsync(_host.StartAsync(Plan(lab), block: false, Cancel));
        await File.WriteAllTextAsync(file!, "", Cancel);
        await Task.Delay(Patience, Cancel);
    }

    /// <summary>The second one is asked while the pipe waits, because later nobody could get in anyway.</summary>
    [Fact]
    public async Task Another_user_does_not_get_into_the_pipe()
    {
        var other = "";
        await using var host = new TunnelHost(
            new WindowsHelperStarter(
                async start =>
                {
                    other = await AdminSide.AskAsync($"other user {start.Pipe}");
                    return await AdminSide.StartHelperAsync(start.Arguments);
                },
                TimeProvider.System),
            TimeProvider.System);

        await WorksAsync(host.AskPermissionAsync(Cancel));

        Assert.Equal("UnauthorizedAccessException", other);
    }

    private static TunnelHost Host() => new(new WindowsHelperStarter(start => AdminSide.StartHelperAsync(start.Arguments), TimeProvider.System), TimeProvider.System);

    /// <summary>Only the copy of curl goes through Tor. The programs that keep this machine connected to GitHub go out directly.</summary>
    private static RoutingPlan Plan(ProxyLab lab, params string[] lists) => TunnelCases.WholeComputer(TunnelSystem.Windows) with
    {
        Default = TrafficPath.Direct,
        TorSocks = lab.Tor.SocksPort,
        EnginePaths = [Environment.ProcessPath!],
        Apps = [new(new(MatchKind.ExactPath, TorCurl), TrafficPath.Tor, "a1B2")],
        Names = new(IPEndPoint.Parse("192.0.2.53:53"), HomeSuffixes: ["home.example"], EngineNames: []),
        Sites =
        [
            .. lists.Select(list => new SiteRoute(
                list.StartsWith("geoip-", StringComparison.Ordinal) ? SiteKind.Country : SiteKind.Category,
                "xx",
                TrafficPath.Direct,
                [new(list, File.ReadAllBytes(Path.Combine(AdminSide.Folder!, "lists", list + ".srs")))])),
        ],
    };

    private static async Task CurlAsync()
    {
        using var curl = Process.Start(TorCurl, ["--silent", "--max-time", "10", "--output", "NUL", $"http://{ProxyLab.Page}/"]);
        await curl.WaitForExitAsync(Cancel);
    }

    /// <summary>How often Tor was asked for the page. The computer itself asks it for other things all the time.</summary>
    private static int Pages(ProxyLab lab) => lab.Tor.Requests.Count(request => request.Host == ProxyLab.Page);

    /// <summary>One that is gone stays in this list, but without IP.</summary>
    private static NetworkInterface? Adapter() =>
        NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(adapter => adapter.Name == "OnionHop" && adapter.Supports(NetworkInterfaceComponent.IPv4));

    private static async Task<string> LookAsync(params string[] parts) =>
        string.Join(' ', (await AdminSide.AskAsync("look")).Split(' ').Where(part => parts.Contains(part.Split('=')[0])));

    private static async Task WorksAsync(Task<Reason?> step) => Assert.Null(await step);

    private static async Task UntilAsync(Func<bool> isSo)
    {
        var time = Stopwatch.StartNew();
        while (!isSo())
        {
            Assert.InRange(time.Elapsed, TimeSpan.Zero, Patience);
            await Task.Delay(20, Cancel);
        }
    }

    private static async Task TimeAsync(string what, Func<Task> step)
    {
        var time = Stopwatch.StartNew();
        await step();
        Say($"{what}: {Seconds(time)}");
    }

    private static string Seconds(Stopwatch time) => string.Create(CultureInfo.InvariantCulture, $"{time.Elapsed.TotalSeconds:0.00} s");

    private static void Say(string text) => TestContext.Current.TestOutputHelper?.WriteLine(text);

    private List<T> Heard<T>() where T : HelperEvent
    {
        lock (_heard) return [.. _heard.OfType<T>()];
    }
}
