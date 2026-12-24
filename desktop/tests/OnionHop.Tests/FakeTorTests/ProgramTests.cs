using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using FakeTor.Scripts;

namespace OnionHop.Tests.FakeTorTests;

/// <summary>FakeTor as a program of its own, started as OnionHop starts Tor.</summary>
public sealed class ProgramTests : IAsyncDisposable
{
    private static readonly string Program = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "FakeTor.exe" : "FakeTor");

    /// <summary>What Tor understands in a path: on Windows the old code page of the system, elsewhere UTF-8.</summary>
    private static readonly Encoding TorText = FindTorText();

    private readonly FakeTorLab _lab = new();
    private readonly List<Process> _running = [];
    private string _workFolder = "";

    private string PortFile => Path.Combine(_lab.Folder, "port");

    private string Torrc => _lab.Torrc("ControlPortWriteToFile " + PortFile);

    [Fact]
    public async Task Takes_the_torrc_from_standard_input()
    {
        await using var server = new LocalServer();
        string requests = Path.Combine(_lab.Folder, "requests.txt");
        Directory.CreateDirectory(_lab.DataDirectory);
        await File.WriteAllTextAsync(
            Path.Combine(_lab.DataDirectory, "faketor.json"),
            (ReadyScripts.GoodDirectStart.Reaches("example.org", server.EndPoint) with { RequestFile = requests }).ToJson(),
            TestContext.Current.CancellationToken);
        var tor = Start(TorText.GetBytes(Torrc), "-f", "-");
        await LineAsync(tor, "Bootstrapped 100% (done): Done");

        using var control = await RawControl.ConnectAsync(await ControlPortAsync());
        await control.AskAsync("AUTHENTICATE");
        Assert.Equal($"{tor.Id}", await control.InfoAsync("process/pid"));
        string socks = (await control.InfoAsync("net/listeners/socks")).Trim('"');
        using var app = await RawSocks.ConnectAsync(IPEndPoint.Parse(socks));
        await app.ConnectToAsync("example.org", 443, "app", "x");
        Assert.Equal("hello", await app.EchoAsync("hello"));

        using (var soFar = new StreamReader(new FileStream(requests, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)))
        {
            var request = JsonSerializer.Deserialize<JsonElement>(await soFar.ReadToEndAsync(TestContext.Current.CancellationToken));
            Assert.Equal("Connect example.org 443 app", $"{request.GetProperty("Command")} {request.GetProperty("Host")} {request.GetProperty("Port")} {request.GetProperty("User")}");
        }
        await control.AskAsync("SIGNAL SHUTDOWN");
        Assert.Equal(0, await ExitCodeAsync(tor));
        Assert.False(File.Exists(PortFile));
    }

    /// <summary>
    /// The whole start as it was tried with a real Tor: the data folder is the work folder and every path is relative.
    /// So the torrc has only ASCII letters, whatever the folders are called.
    /// </summary>
    [Fact]
    public async Task Starts_in_the_order_that_was_tried_with_a_real_tor()
    {
        string data = Directory.CreateDirectory(Path.Combine(_lab.Folder, "Лук 洋葱 data")).FullName;
        await File.WriteAllTextAsync(Path.Combine(Directory.CreateDirectory(Path.Combine(_lab.Folder, "tor")).FullName, "geoip"), "", TestContext.Current.CancellationToken);
        string torrc = $"""
            DisableNetwork 1
            UseBridges 1
            __OwningControllerProcess {Environment.ProcessId}
            __ReloadTorrcOnSIGHUP 0
            ControlPort 127.0.0.1:auto
            HashedControlPassword {ControlLoginTests.HashOf("swordfish")}
            SocksPort 127.0.0.1:auto
            ClientOnly 1
            AvoidDiskWrites 1
            DormantCanceledByStartup 1
            Log notice stdout
            DataDirectory .
            GeoIPFile "../tor/geoip"
            ClientTransportPlugin meek_lite,obfs4,snowflake,webtunnel exec pluggable_transports/lyrebird
            Bridge obfs4 192.0.2.7:443 0123456789ABCDEF0123456789ABCDEF01234567 cert=abc iat-mode=0
            Bridge webtunnel [2001:db8::7]:443 0123456789ABCDEF0123456789ABCDEF01234567 url=https://example.org/path ver=0.0.1

            """;
        _workFolder = data;
        var tor = Start(Encoding.ASCII.GetBytes(torrc), "-f", "-", "--defaults-torrc", "none");
        string opened = await LineAsync(tor, "Opened Control listener connection (ready) on 127.0.0.1:");
        using var control = await RawControl.ConnectAsync(IPEndPoint.Parse(opened.Split(' ')[^1]));
        Assert.Equal("250 OK\r\n", await control.AskAsync("AUTHENTICATE \"swordfish\""));
        Assert.Equal("250 OK\r\n", await control.AskAsync("TAKEOWNERSHIP"));
        Assert.Equal("250 OK\r\n", await control.AskAsync("SETEVENTS STATUS_CLIENT TRANSPORT_LAUNCHED STREAM CIRC ORCONN"));
        Assert.Equal("", await control.InfoAsync("net/listeners/socks"));
        Assert.Equal("250 OK\r\n", await control.AskAsync("SETCONF DisableNetwork=0"));
        await control.EventWithAsync("BOOTSTRAP PROGRESS=100");
        Assert.StartsWith("\"127.0.0.1:", await control.InfoAsync("net/listeners/socks"), StringComparison.Ordinal);
        var relay = ReadyScripts.GoodDirectStart.Relays[0];
        Assert.Equal(relay.Country, await control.InfoAsync("ip-to-country/" + relay.Address));

        Assert.Equal("250 OK\r\n", await control.AskAsync("SETCONF ConfluxEnabled=0 ExitNodes={de} StrictNodes=1"));
        Assert.Equal("250 OK\r\n", await control.AskAsync("RESETCONF ConfluxEnabled"));
        Assert.Equal("250 OK\r\n", await control.AskAsync("RESETCONF ExitNodes StrictNodes"));
        Assert.Equal("250 OK\r\n", await control.AskAsync("SIGNAL HALT"));
        Assert.Equal(0, await ExitCodeAsync(tor));
    }

    /// <summary>The torrc that OnionHop writes must have the bytes that Tor needs, or users with such a name can not connect.</summary>
    [Theory]
    [InlineData("-")]
    [InlineData("torrc")]
    public async Task Finds_a_folder_with_a_letter_outside_of_ascii(string file)
    {
        Assert.SkipUnless(TorText.GetString(TorText.GetBytes("ä")) == "ä", "This Windows has another code page.");
        string folder = Directory.CreateDirectory(Path.Combine(_lab.Folder, "Jäne")).FullName;
        string torrc = $"DataDirectory {folder}{Path.DirectorySeparatorChar}data\nSocksPort auto\n";
        var tor = await StartWithAsync(TorText.GetBytes(torrc));
        await LineAsync(tor, "Bootstrapped 100% (done): Done");

        byte[] utf8 = new UTF8Encoding(false).GetBytes(torrc);
        if (!utf8.SequenceEqual(TorText.GetBytes(torrc)))
            Assert.Equal(1, await ExitCodeAsync(await StartWithAsync(utf8)));

        var withMark = await StartWithAsync([.. Encoding.UTF8.GetPreamble(), .. TorText.GetBytes(torrc)]);
        await LineAsync(withMark, "DataDirectory'.  Failing.");
        Assert.Equal(1, await ExitCodeAsync(withMark));

        async Task<Process> StartWithAsync(byte[] content)
        {
            if (file == "-")
                return Start(content, "-f", "-");
            string path = Path.Combine(_lab.Folder, file);
            await File.WriteAllBytesAsync(path, content, TestContext.Current.CancellationToken);
            return Start([], "-f", path);
        }
    }

    [Fact]
    public async Task Takes_the_torrc_from_a_file_and_a_ready_script_by_name()
    {
        string file = Path.Combine(_lab.Folder, "torrc");
        await File.WriteAllBytesAsync(file, TorText.GetBytes(Torrc), TestContext.Current.CancellationToken);
        var tor = Start([], "--script", nameof(ReadyScripts.DiesDuringStart), "-f", file);
        await LineAsync(tor, "Bootstrapped 10% (conn_done): Connected to a relay");
        Assert.Equal(1, await ExitCodeAsync(tor));
        Assert.True(File.Exists(PortFile));
    }

    [Theory]
    [InlineData("Tor version 0.4.9.18.", 0, "--version")]
    [InlineData("[err] Reading config failed--see warnings above.", 1, "-f", "missing.txt")]
    [InlineData("[err] FakeTor knows only -f, --defaults-torrc without a file, --version, --transport and --script.", 1, "--dance")]
    public async Task Knows_only_a_few_arguments(string line, int code, params string[] arguments)
    {
        var tor = Start([], arguments);
        await LineAsync(tor, line);
        Assert.Equal(code, await ExitCodeAsync(tor));
    }

    /// <summary>Tor looks every 15 seconds if the process that started it is still there.</summary>
    [Fact]
    public async Task Ends_when_its_owner_is_gone()
    {
        var owner = Start([], "--transport");
        await LineAsync(owner, "CMETHODS DONE");
        var clock = new FastClock();
        var tor = _lab.Start(_lab.Torrc($"__OwningControllerProcess {owner.Id}"), ReadyScripts.GoodDirectStart, clock);
        using var control = await FakeTorLab.ReadyAsync(tor);
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal("0.4.9.18", await control.InfoAsync("version"));
        owner.StandardInput.Close();
        await ExitCodeAsync(owner);
        Assert.Equal(0, await clock.RunUntilAsync(tor.Exited));
        Assert.EndsWith("Owning controller process has vanished -- exiting now.", tor.LogLines[^2], StringComparison.Ordinal);
        Assert.EndsWith("Catching signal TERM, exiting cleanly.", tor.LogLines[^1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Starts_a_transport_only_if_it_is_told_to()
    {
        string[] lines =
        [
            "UseBridges 1",
            $"ClientTransportPlugin obfs4,webtunnel exec {Program} --transport",
            "ClientTransportPlugin snowflake exec no-such-program --transport",
            "Bridge obfs4 192.0.2.1:443 0123456789ABCDEF0123456789ABCDEF01234567 cert=abc iat-mode=0",
        ];
        var without = _lab.Start(ReadyScripts.GoodBridgeStart, lines);
        using (var control = await FakeTorLab.ReadyAsync(without))
            Assert.Equal("$0123456789ABCDEF0123456789ABCDEF01234567~Unnamed CONNECTED", await control.InfoAsync("orconn-status"));
        await without.DisposeAsync();

        var with = _lab.Start(new TorScript { StartsTransports = true }, [.. lines, "DisableNetwork 1"]);
        using var second = await FakeTorLab.LoggedInAsync(with);
        await second.AskAsync("SETEVENTS TRANSPORT_LAUNCHED WARN");
        await second.AskAsync("SETCONF DisableNetwork=0");
        Assert.Equal("650 TRANSPORT_LAUNCHED client obfs4 127.0.0.1 1\r\n", await second.NextEventAsync());
    }

    [Fact]
    public async Task Says_that_a_transport_can_not_start()
    {
        var tor = _lab.Start(
            new TorScript { StartsTransports = true },
            "DisableNetwork 1",
            "UseBridges 1",
            $"ClientTransportPlugin obfs4 exec {_lab.Folder}/no such program",
            "Bridge obfs4 192.0.2.1:443 0123456789ABCDEF0123456789ABCDEF01234567 cert=abc iat-mode=0");
        using var control = await FakeTorLab.LoggedInAsync(tor);
        await control.AskAsync("SETEVENTS WARN");
        // Tor cuts the line at every space, so a path with one names another program.
        string line = $"Managed proxy at '{_lab.Folder}/no' failed at launch.";
        Assert.DoesNotContain(tor.LogLines, text => text.EndsWith(line, StringComparison.Ordinal));
        await control.AskAsync("SETCONF DisableNetwork=0");
        await control.EventWithAsync(line);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var process in _running)
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
            process.Dispose();
        }
        await _lab.DisposeAsync();
    }

    private static Encoding FindTorText()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return OperatingSystem.IsWindows() ? Encoding.GetEncoding(0) : new UTF8Encoding(false);
    }

    private Process Start(byte[] input, params string[] arguments)
    {
        var process = new Process
        {
            StartInfo = new(Program, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = _workFolder,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
            },
        };
        process.Start();
        _running.Add(process);
        if (input.Length > 0)
        {
            process.StandardInput.BaseStream.Write(input);
            process.StandardInput.Close();
        }
        return process;
    }

    private static async Task<string> LineAsync(Process process, string part)
    {
        while (true)
        {
            string? line = await process.StandardOutput.ReadLineAsync().WaitAsync(FakeTorLab.Patience);
            Assert.NotNull(line);
            if (line.Contains(part, StringComparison.Ordinal))
                return line;
        }
    }

    private static async Task<int> ExitCodeAsync(Process process)
    {
        await process.WaitForExitAsync().WaitAsync(FakeTorLab.Patience);
        return process.ExitCode;
    }

    private async Task<IPEndPoint> ControlPortAsync() =>
        IPEndPoint.Parse((await File.ReadAllTextAsync(PortFile)).Trim()["PORT=".Length..]);
}
