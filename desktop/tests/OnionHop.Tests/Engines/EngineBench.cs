using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using FakeTor.Scripts;
using OnionHop.Core.Engines;
using OnionHop.Core.Log;
using OnionHop.Core.Runtime;
using OnionHop.Tests.FakeTorTests;

namespace OnionHop.Tests.Engines;

/// <summary>
/// The engine with FakeTor in the place of Tor and of lyrebird, as real programs in folders of its own. The folder has a
/// blank and letters outside of ASCII in every test, because a user can be called like that (#51).
/// </summary>
internal sealed class EngineBench : IAsyncDisposable
{
    private readonly string _folder = NewFolder();
    private readonly List<ITorSession> _sessions = [];

    public EngineBench(TimeProvider? time = null)
    {
        Folders = new EngineFolders(Path.Combine(_folder, "J\u00e4ne \u6d0b\u8471 Doe"));
        Directory.CreateDirectory(Folders.Data);
        CopyFakeTor(Folders.Tor, "tor");
        CopyFakeTor(Path.Combine(Folders.Tor, "pluggable_transports"), "lyrebird");
        File.WriteAllText(Path.Combine(Folders.Tor, "geoip"), "");
        File.WriteAllText(Path.Combine(Folders.Tor, "geoip6"), "");
        CopyFakeTor(Folders.ArtiHop, "artihop");
        var parts = new EngineParts(Folders, TieToUs: null, time ?? TimeProvider.System, Log.Enqueue) { Detail = Detail };
        Engine = new ClassicTorEngine(parts, HasExit);
        ArtiHop = new ArtiHopEngine(parts, HasExit);

        static bool HasExit(string country) => country is not ("aq" or "AQ");
    }

    public EngineFolders Folders { get; }

    public string Transport => Path.Combine(Folders.Tor, "pluggable_transports", Systems.Current.ProgramFile("lyrebird"));

    public ClassicTorEngine Engine { get; }

    public ArtiHopEngine ArtiHop { get; }

    public ConcurrentQueue<string> Log { get; } = new();

    public LogDetail Detail { get; } = new(TimeProvider.System);

    public int Port { get; } = FakeTorLab.FreePort();

    public async Task<ITorSession> StartAsync(TorScript script, EngineStart? start = null, CancellationToken? cancel = null)
    {
        await File.WriteAllTextAsync(Path.Combine(Folders.Data, "faketor.json"), script.ToJson(), TestContext.Current.CancellationToken);
        var session = await Engine.StartAsync(start ?? Starts.Direct(Port), cancel ?? TestContext.Current.CancellationToken);
        _sessions.Add(session);
        return session;
    }

    /// <param name="start">Null: the direct way.</param>
    /// <param name="lines">What it prints at the start. None: a good start.</param>
    public async Task<ITorSession> StartArtiHopAsync(EngineStart? start = null, params string[] lines)
    {
        var script = Path.Combine(Folders.Data, "artihop.script");
        if (lines.Length > 0) await File.WriteAllLinesAsync(script, lines);
        else File.Delete(script);
        var session = await ArtiHop.StartAsync(start ?? Starts.Direct(Port), TestContext.Current.CancellationToken);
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
        using var limit = new CancellationTokenSource(FakeTorLab.Patience);
        await foreach (var progress in session.Progress.WithCancellation(limit.Token))
        {
            if (progress.Percent >= percent && (progress.Problem is not null || !withProblem)) return progress;
        }

        throw new InvalidOperationException($"The engine has ended: {await session.Exited}");
    }

    /// <summary>One request as a browser makes it. Gives the byte of the answer that counts, 0 is good.</summary>
    public async Task<byte> AskAsync(string host)
    {
        using var browser = await RawSocks.ConnectAsync(new IPEndPoint(IPAddress.Loopback, Port));
        return (await browser.ConnectToAsync(host, 443))[1];
    }

    /// <summary>The same by a program that has relays of its own.</summary>
    public async Task<byte> AskAsync(string host, string password)
    {
        using var app = await RawSocks.ConnectAsync(new IPEndPoint(IPAddress.Loopback, Port));
        return (await app.ConnectToAsync(host, 443, "app", password))[1];
    }

    /// <summary>How many programs run from the folders of this test.</summary>
    public int Running() => Running(_folder);

    public static int Running(string folder)
    {
        var count = 0;
        LookAt(folder, ["tor", "lyrebird", "artihop"], _ => count++);
        return count;
    }

    /// <summary>As a virus scanner or a crash ends an engine. Never one that runs from another folder.</summary>
    public static void Kill(string folder) => LookAt(folder, ["tor", "artihop"], engine => engine.Kill());

    private static void LookAt(string folder, string[] names, Action<Process> look)
    {
        foreach (var process in names.SelectMany(Process.GetProcessesByName))
        {
            using (process)
            {
                try
                {
                    if (process.MainModule?.FileName.StartsWith(folder, StringComparison.OrdinalIgnoreCase) == true) look(process);
                }
                catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    // It has just started or ended, or it belongs to somebody else.
                }
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var session in _sessions) await session.DisposeAsync();
        await DeleteAsync(_folder);
    }

    /// <param name="condition">Looked at again and again.</param>
    /// <param name="limit">Null: as long as FakeTor may need.</param>
    public static async Task UntilAsync(Func<bool> condition, TimeSpan? limit = null)
    {
        var started = Stopwatch.GetTimestamp();
        while (!condition())
        {
            Assert.True(Stopwatch.GetElapsedTime(started) < (limit ?? FakeTorLab.Patience), "It never happened.");
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>On macOS the usual name of the temporary folder is a link, and programs are found by their real path.</summary>
    public static string NewFolder() => (OperatingSystem.IsMacOS() ? "/private" : "") + Directory.CreateTempSubdirectory("onionhop-").FullName;

    public static async Task DeleteAsync(string folder)
    {
        for (var i = 0; ; i++)
        {
            try
            {
                Directory.Delete(folder, recursive: true);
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
