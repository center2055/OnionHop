using System.Net;
using System.Net.Sockets;
using FakeTor;
using FakeTor.Scripts;
using OnionHop.Tests.Engines;

namespace OnionHop.Tests.FakeTorTests;

/// <summary>A folder of its own for one test, and the FakeTors that run in it.</summary>
public sealed class FakeTorLab : IAsyncDisposable
{
    /// <summary>Nothing here takes that long. It only turns a hanging test into a red one.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    private readonly List<FakeTorProcess> _running = [];

    public FakeTorLab() => Folder = Directory.CreateTempSubdirectory("faketor-").FullName;

    public string Folder { get; }

    public string DataDirectory => Path.Combine(Folder, "data");

    /// <summary>The shortest torrc that is good, plus the given lines.</summary>
    public string Torrc(params string[] more) =>
        string.Join('\n', [$"DataDirectory {DataDirectory}", "SocksPort auto", "ControlPort auto", .. more]) + "\n";

    public FakeTorProcess Start(TorScript script, params string[] more) => Start(Torrc(more), script);

    public FakeTorProcess Start(string torrc, TorScript script, TimeProvider? time = null)
    {
        var tor = FakeTorProcess.Start(torrc, script, time);
        _running.Add(tor);
        return tor;
    }

    /// <summary>Below those that the system hands out by itself, or a connection of another test takes it before Tor does.</summary>
    public static int FreePort()
    {
        while (true)
        {
            int port = Random.Shared.Next(20_000, 32_000);
            using var probe = new TcpListener(IPAddress.Loopback, port);
            try
            {
                probe.Start();
                return port;
            }
            catch (SocketException)
            {
                // Somebody has it. Windows also keeps some for itself.
            }
        }
    }

    /// <summary>A file with a list of countries. What is in it does not matter to FakeTor.</summary>
    public string GeoIpLine()
    {
        string file = Path.Combine(Folder, "geoip");
        File.WriteAllText(file, "");
        return $"GeoIPFile {file}";
    }

    public static async Task<RawControl> LoggedInAsync(FakeTorProcess tor)
    {
        var control = await RawControl.ConnectAsync(tor.ControlPort);
        Assert.Equal("250 OK\r\n", await control.AskAsync("AUTHENTICATE"));
        return control;
    }

    /// <summary>Logged in, and the start is done.</summary>
    public static async Task<RawControl> ReadyAsync(FakeTorProcess tor)
    {
        var control = await LoggedInAsync(tor);
        await control.AskAsync("SETEVENTS STATUS_CLIENT");
        if (await control.InfoAsync("status/circuit-established") == "0")
            await control.EventWithAsync("CIRCUIT_ESTABLISHED");
        await control.AskAsync("SETEVENTS");
        return control;
    }

    public static Task<RawSocks> AppAsync(FakeTorProcess tor) => RawSocks.ConnectAsync(tor.SocksPort);

    public static Task<int> ExitCodeAsync(FakeTorProcess tor) => tor.Exited.WaitAsync(Patience, TestContext.Current.CancellationToken);

    public async ValueTask DisposeAsync()
    {
        foreach (var tor in _running)
            await tor.DisposeAsync();
        await EngineBench.DeleteAsync(Folder);
    }
}
