using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using FakeTor.Scripts;
using OnionHop.Core.Engines;
using OnionHop.Core.Runtime;
using OnionHop.Tests.FakeTorTests;

namespace OnionHop.Tests.Engines;

/// <summary>
/// The engine with FakeTor in the place of Tor and of lyrebird, as real programs in folders of its own. The folder has a
/// blank and letters outside of ASCII in every test, because a user can be called like that (#51).
/// </summary>
internal sealed class EngineBench : IAsyncDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("onionhop-").FullName;
    private readonly List<ITorSession> _sessions = [];

    public EngineBench(TimeProvider? time = null)
    {
        Folders = new EngineFolders(Path.Combine(_folder, "J\u00e4ne \u6d0b\u8471 Doe"));
        Directory.CreateDirectory(Folders.Data);
        CopyFakeTor(Folders.Tor, "tor");
        CopyFakeTor(Path.Combine(Folders.Tor, "pluggable_transports"), "lyrebird");
        File.WriteAllText(Path.Combine(Folders.Tor, "geoip"), "");
        File.WriteAllText(Path.Combine(Folders.Tor, "geoip6"), "");
        Engine = new ClassicTorEngine(new EngineParts(Folders, TieToUs: null, time ?? TimeProvider.System, Log.Enqueue), country => country is not ("aq" or "AQ"));
    }

    public EngineFolders Folders { get; }

    public string Transport => Path.Combine(Folders.Tor, "pluggable_transports", Systems.Current.ProgramFile("lyrebird"));

    public ClassicTorEngine Engine { get; }

    public ConcurrentQueue<string> Log { get; } = new();

    public int Port { get; } = FakeTorLab.FreePort();

    public async Task<ITorSession> StartAsync(TorScript script, EngineStart? start = null, CancellationToken? cancel = null)
    {
        await File.WriteAllTextAsync(Path.Combine(Folders.Data, "faketor.json"), script.ToJson(), TestContext.Current.CancellationToken);
        var session = await Engine.StartAsync(start ?? Starts.Direct(Port), cancel ?? TestContext.Current.CancellationToken);
        _sessions.Add(session);
        return session;
    }

    public async Task<ITorSession> ConnectedAsync(TorScript script, EngineStart? start = null)
    {
        var session = await StartAsync(script, start);
        await ReachesAsync(session, 100);
        return session;
    }

    /// <summary>Reads on until the engine is this far.</summary>
    public static async Task<BootstrapProgress> ReachesAsync(ITorSession session, int percent, bool withProblem = false)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await foreach (var progress in session.Progress.WithCancellation(limit.Token))
        {
            if (progress.Percent >= percent && (progress.Problem is not null || !withProblem)) return progress;
        }

        throw new InvalidOperationException($"The engine has ended: {await session.Exited}");
    }

    /// <summary>One request as the check makes it. Gives the first byte of the answer that counts, 0 is good.</summary>
    public async Task<byte> AskAsync(string host, string user = "onionhop-check", string password = "1")
    {
        using var app = await RawSocks.ConnectAsync(new IPEndPoint(IPAddress.Loopback, Port));
        return (await app.ConnectToAsync(host, 443, user, password))[1];
    }

    /// <summary>The programs that still run from the folders of this test.</summary>
    public int Running()
    {
        var count = 0;
        foreach (var name in new[] { "tor", "lyrebird" })
        {
            foreach (var process in Process.GetProcessesByName(name))
            {
                using (process)
                {
                    try
                    {
                        if (process.MainModule?.FileName.StartsWith(_folder, StringComparison.OrdinalIgnoreCase) == true) count++;
                    }
                    catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
                    {
                        // It has just ended, or it belongs to somebody else.
                    }
                }
            }
        }

        return count;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var session in _sessions) await session.DisposeAsync();
        for (var i = 0; ; i++)
        {
            try
            {
                Directory.Delete(_folder, recursive: true);
                return;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException && i < 20)
            {
                // Windows holds the file of a program for a moment after its end.
                await Task.Delay(50);
            }
        }
    }

    public static void CopyFakeTor(string folder, string name)
    {
        Directory.CreateDirectory(folder);
        foreach (var file in new[] { "FakeTor.dll", "FakeTor.runtimeconfig.json", "FakeTor.deps.json" }) File.Copy(Path.Combine(AppContext.BaseDirectory, file), Path.Combine(folder, file));
        File.Copy(Path.Combine(AppContext.BaseDirectory, Systems.Current.ProgramFile("FakeTor")), Path.Combine(folder, Systems.Current.ProgramFile(name)));
    }
}
