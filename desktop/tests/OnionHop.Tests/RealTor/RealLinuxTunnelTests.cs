using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Text.Json;
using OnionHop.Core.Connecting;
using OnionHop.Platform;
using OnionHop.Tests.Connecting;
using OnionHop.Tests.Platform;
using OnionHop.Tunnel;

namespace OnionHop.Tests.RealTor;

/// <summary>
/// Some apps through the real Tor network on Linux, which the command line does not offer. Runs only in a container of
/// ci/tunnel-linux.sh, which also looks for the marks of this test in what went over the network.
/// </summary>
[SupportedOSPlatform("linux")]
public sealed class RealLinuxTunnelTests : IAsyncLifetime
{
    private static readonly TimeSpan TimeToConnect = TimeSpan.FromMinutes(4);

    private readonly ConcurrentQueue<string> _log = new();
    private ThisComputer _computer = null!;
    private TunnelHost _helper = null!;
    private WholeConnection _whole = null!;

    /// <summary>Two copies of curl, and a file for the marks.</summary>
    private static string? Lab => Environment.GetEnvironmentVariable("ONIONHOP_TUNNEL_LAB");

    private static string TorCurl => Path.Combine(Lab!, "TorCurl");

    private static string DirectCurl => Path.Combine(Lab!, "DirectCurl");

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        Assert.SkipUnless(RealBench.Package is not null && Lab is not null && RealDesktop.IsDisposable, "Starts the real Tor and a tunnel on the computer.");
        _computer = new ThisComputer(RealBench.Package!, preview: true, TimeProvider.System, _log.Enqueue);
        _helper = TunnelHost.OfThisComputer(TimeProvider.System);
        _whole = await WholeConnection.OpenAsync(_computer.Parts, web: null, parts => parts, _helper);
    }

    public async ValueTask DisposeAsync()
    {
        if (_whole is null) return;
        await _whole.DisposeAsync();
        await _helper.DisposeAsync();
        _computer.Dispose();
        if (TestContext.Current.TestState?.Result != TestResult.Failed) return;
        foreach (var line in _log.TakeLast(60)) RealBench.Say(line);
    }

    /// <summary>
    /// A browser ties the packets of a call to the address of the network adapter, and past the routes everybody could see the
    /// real address then (E5). Whoever ties himself to the adapter instead still gets past, and the texts say so.
    /// </summary>
    [Fact]
    public async Task A_chosen_program_stays_in_Tor_also_if_it_ties_itself_to_the_address_of_the_adapter()
    {
        await _whole.Service.ConnectAsync(_whole.Request with { Coverage = new Coverage.SomeApps([new AppRule(new AppMatcher(MatchKind.ExactPath, TorCurl), TrafficPath.Tor)]) });
        await _whole.UntilAsync(shot => shot is { State: ConnectionState.Connected, Tunnel: TunnelCarrying.Yes }, TimeToConnect);
        var card = NetworkInterface.GetAllNetworkInterfaces().First(card => card.Name.StartsWith("eth", StringComparison.Ordinal));
        var address = card.GetIPProperties().UnicastAddresses.First(own => own.Address.AddressFamily == AddressFamily.InterNetwork).Address.ToString();

        await SeesAsync(TorCurl, isTor: true);
        await SeesAsync(TorCurl, isTor: true, "--interface", address);
        await SeesAsync(DirectCurl, isTor: false);
        await SeesAsync(DirectCurl, isTor: false, "--interface", address);

        await CurlAsync(TorCurl, $"http://{await MarkAsync("never", "192.0.2.61", "a chosen program tied to the address of the adapter")}/", "--interface", address);
        await CurlAsync(TorCurl, $"tftp://{await MarkAsync("never", "198.51.100.61", "its UDP")}/file", "--interface", address);
        await CurlAsync(TorCurl, $"http://[{await MarkAsync("never", "2001:db8:77::61", "its IPv6")}]/");
        await CurlAsync(TorCurl, $"http://{await MarkAsync("never", "onionhopchosen", "a name that it asks for")}.example.com/");
        await CurlAsync(DirectCurl, $"http://{await MarkAsync("must", "192.0.2.62", "a program that is not chosen")}/");
        await CurlAsync(TorCurl, $"http://{await MarkAsync("known", "192.0.2.63", "a chosen program tied to the adapter itself")}/", "--interface", card.Name);

        await _whole.Service.DisconnectAsync();
        await SeesAsync(TorCurl, isTor: false);
    }

    /// <summary>The page says from where it was asked. Some exits are broken, and a user would ask again too.</summary>
    private static async Task SeesAsync(string program, bool isTor, params string[] more)
    {
        for (var tries = 1; ; tries++)
        {
            var text = await CurlAsync(program, "https://check.torproject.org/api/ip", [.. more, "--max-time", "30"]);
            if (text.StartsWith('{'))
            {
                using var answer = JsonDocument.Parse(text);
                Assert.True(isTor == answer.RootElement.GetProperty("IsTor").GetBoolean(), $"{Path.GetFileName(program)} {(more.Length > 0 ? "tied to the address" : "")}: in Tor is not {isTor}");
                return;
            }

            Assert.True(tries < 5, $"{Path.GetFileName(program)} got no page.");
            await Task.Delay(TimeSpan.FromSeconds(1), Cancel);
        }
    }

    /// <summary>For ci/packets.py, which looks for it in all that went over the network.</summary>
    private static async Task<string> MarkAsync(string rule, string word, string what)
    {
        await File.AppendAllTextAsync(Path.Combine(Lab!, "marks.txt"), $"{rule} {word} {what}\n", Cancel);
        return word;
    }

    private static async Task<string> CurlAsync(string program, string address, params string[] more)
    {
        using var process = Process.Start(new ProcessStartInfo(program, ["--silent", "--noproxy", "*", "--connect-timeout", "20", "--max-time", "5", .. more, address]) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        var output = process.StandardOutput.ReadToEndAsync(Cancel);
        await process.WaitForExitAsync(Cancel);
        return await output;
    }
}
