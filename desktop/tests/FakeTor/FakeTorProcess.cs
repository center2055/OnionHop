using System.Diagnostics;
using System.Net;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FakeTor.Configuration;
using FakeTor.Control;
using FakeTor.Network;
using FakeTor.Scripts;
using FakeTor.Socks;

namespace FakeTor;

/// <summary>
/// One run of the stand-in for Tor: it reads a torrc, opens the same ports, speaks the same protocols and plays a script.
/// It never connects to anything but the test servers of the script.
/// </summary>
public sealed class FakeTorProcess : IAsyncDisposable
{
    /// <summary>So long Tor waits for another one that still has the data directory.</summary>
    private static readonly TimeSpan LockWait = TimeSpan.FromSeconds(5);

    /// <summary>So often Tor looks if the process that owns it is still there.</summary>
    private static readonly TimeSpan OwnerCheck = TimeSpan.FromSeconds(15);

    private readonly TaskCompletionSource<(int Code, bool Tidy)> _end = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly List<SocksRequest> _requests = [];
    private readonly List<ControlSession> _controllers = [];
    private readonly ScriptPlayer _player;
    private readonly Listeners _listeners;
    private readonly List<string> _files = [];
    private readonly int[] _answersUsed;
    private readonly StreamWriter? _requestFile;
    private FileStream? _lock;

    private FakeTorProcess(TorScript script, TimeProvider time, TextWriter output)
    {
        script.Check();
        Script = script;
        _answersUsed = new int[script.Answers.Count];
        if (script.RequestFile is { } file)
            _requestFile = new(new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };
        Time = time;
        Log = new(output, time, Raise);
        Tasks = new(() => End(1, tidy: false));
        Network = new(this);
        _player = new(this);
        _listeners = new(this);
        Info = new(this, _player, _listeners);
        Exited = RunToEndAsync();
    }

    /// <summary>Ends with the exit code when this Tor is gone and all its ports are closed.</summary>
    public Task<int> Exited { get; }

    /// <summary>Everything that apps asked for, in order. A request is on the list before it gets an answer.</summary>
    public IReadOnlyList<SocksRequest> Requests
    {
        get
        {
            lock (Gate)
                return [.. _requests];
        }
    }

    /// <summary>What Tor printed so far.</summary>
    public IReadOnlyList<string> LogLines => Log.Lines;

    /// <summary>The open SOCKS port. The number is the real one if the torrc says "auto".</summary>
    public IPEndPoint SocksPort => (IPEndPoint)FirstPort("Socks");

    public EndPoint ControlPort => FirstPort("Control");

    /// <summary>One gate for everything that changes, because Tor itself has only one thread.</summary>
    internal Lock Gate { get; } = new();

    internal TorScript Script { get; }

    internal TimeProvider Time { get; }

    internal TorLog Log { get; }

    internal TaskGroup Tasks { get; }

    internal TorNetwork Network { get; }

    internal TorInfo Info { get; }

    internal TorOptions Options { get; private set; } = new();

    internal TorConfig Config { get; private set; } = new([], [], [], [], [], null, LogLevel.Notice);

    /// <summary>The secret of this run for controllers. Empty without CookieAuthentication.</summary>
    internal byte[] Cookie { get; private set; } = [];

    internal string CookieFile => Path.GetFullPath(Options["CookieAuthFile"] ?? Path.Combine(Options["DataDirectory"]!, "control_auth_cookie"));

    /// <summary>
    /// Starts with the text of a torrc. The ports are open when this returns, and everything else then goes on by itself.
    /// If Tor refuses the text, <see cref="Exited"/> gives 1 and the log says why.
    /// </summary>
    public static FakeTorProcess Start(string torrc, TorScript script, TimeProvider? time = null, TextWriter? output = null)
    {
        var tor = new FakeTorProcess(script, time ?? TimeProvider.System, output ?? TextWriter.Null);
        tor.Begin(torrc);
        return tor;
    }

    /// <summary>Plays more steps right now, for things that shall happen at a moment that the test chooses.</summary>
    public Task PlayAsync(params ScriptStep[] steps) => _player.PlayAsync(steps, CancellationToken.None);

    /// <summary>Ends as after Ctrl+C or a TERM signal: with code 0 and without leaving files.</summary>
    public void Terminate()
    {
        Log.Notice("Catching signal TERM, exiting cleanly.");
        End(0, tidy: true);
    }

    /// <summary>Kills it if it still runs.</summary>
    public async ValueTask DisposeAsync()
    {
        End(1, tidy: false);
        await Exited;
    }

    internal void End(int exitCode, bool tidy) => _end.TrySetResult((exitCode, tidy));

    /// <summary>Sends an event to every controller that asked for this type.</summary>
    internal void Raise(string type, string text)
    {
        lock (Gate)
            foreach (var controller in _controllers)
                controller.Notify(type, $"650 {type} {text}\r\n");
    }

    internal void Add(ControlSession controller)
    {
        lock (Gate)
            _controllers.Add(controller);
    }

    internal void Remove(ControlSession controller)
    {
        lock (Gate)
            _controllers.Remove(controller);
        if (!controller.IsOwner)
            return;
        Log.Notice("Owning controller connection has closed -- exiting now.");
        Terminate();
    }

    internal void Record(SocksRequest request)
    {
        lock (Gate)
        {
            _requests.Add(request);
            _requestFile?.Write(JsonSerializer.Serialize(request) + "\n");
        }
    }

    /// <summary>The raw answer of the script for this command, if it has one left.</summary>
    internal ScriptedAnswer? TakeScriptedAnswer(string command)
    {
        for (int i = 0; i < _answersUsed.Length; i++)
        {
            var answer = Script.Answers[i];
            if (!command.StartsWith(answer.Command, StringComparison.OrdinalIgnoreCase) || _answersUsed[i] == answer.Times)
                continue;
            _answersUsed[i]++;
            return answer;
        }
        return null;
    }

    /// <summary>SETCONF and RESETCONF. Throws if Tor refuses a value, and then nothing has changed.</summary>
    internal void Change(IReadOnlyList<ConfigLine> lines)
    {
        lock (Gate)
        {
            var (oldOptions, oldConfig) = (Options, Config);
            var options = Options.With(lines, Log.Warn);
            Config = TorConfig.Read(options, Log.Warn);
            Options = options;
            try
            {
                _listeners.Update();
            }
            catch (RefusedException)
            {
                (Options, Config) = (oldOptions, oldConfig);
                throw;
            }

            var changed = options.ChangedNames(oldOptions).ToList();
            foreach (var controller in _controllers.Where(_ => changed.Count > 0))
                controller.Notify("CONF_CHANGED", ControlText.ConfChanged(changed, options));
            if (options.IsOn("DisableNetwork"))
                Network.SwitchOff();
            else if (changed.Contains("DisableNetwork"))
                Network.SwitchOn();
            else if (changed.Exists(name => name is "EntryNodes" or "MiddleNodes" or "ExitNodes" or "StrictNodes" or "UseBridges" or "Bridge"))
                Network.AbandonCircuits();
            Network.Changed();
        }
    }

    private EndPoint FirstPort(string kind) => _listeners.Addresses(kind) is [var first, ..]
        ? first
        : throw new InvalidOperationException($"FakeTor has no open {kind}Port. Its last words:\n{string.Join('\n', LogLines.TakeLast(3))}");

    private void Begin(string torrc)
    {
        Log.Notice($"Tor {Script.Version} running on FakeTor.");
        try
        {
            if (ConfigText.Read(torrc, Log.Warn) is not { } lines)
                throw new InvalidDataException();
            Options = TorOptions.FromFile(lines, Log.Warn);
            Config = TorConfig.Read(Options, Log.Warn);
            PrepareDataDirectory();
            _listeners.Update();
            Log.Threshold = Config.LogLevel;
            WriteFiles();
            Tasks.Run(PlayScriptAsync);
        }
        catch (Exception e) when (e is RefusedException or InvalidDataException)
        {
            if (e is RefusedException)
                Log.Warn($"Failed to parse/validate config: {e.Message}");
            Log.Error("Reading config failed--see warnings above.");
            End(1, tidy: false);
        }
    }

    private void PrepareDataDirectory()
    {
        // A real Tor would take the folder of the user here, and that one may belong to a Tor that is in use.
        if (Options["DataDirectory"] is not { } folder)
            throw new RefusedException(Refusal.BadValue, "FakeTor needs a DataDirectory.");
        if (Directory.Exists(folder))
            return;
        if (!Directory.Exists(Path.GetDirectoryName(Path.GetFullPath(folder))))
        {
            Log.Warn($"Error creating directory {folder}: No such file or directory");
            throw new RefusedException(Refusal.BadValue, $"Couldn't create private data directory \"{folder}\"");
        }
        Directory.CreateDirectory(folder);
    }

    private void WriteFiles()
    {
        if (Options.IsOn("CookieAuthentication"))
        {
            Cookie = RandomNumberGenerator.GetBytes(32);
            if (!WriteFile(CookieFile, Cookie))
            {
                Log.Warn("Error creating control cookie authentication file.");
                throw new InvalidDataException();
            }
        }
        if (Options["ControlPortWriteToFile"] is { } portFile)
        {
            var lines = _listeners.Addresses("Control").Select(address => (address is IPEndPoint ? "PORT=" : "UNIX_PORT=") + address + "\n");
            // Tor goes on without this file, so an app may wait for it in vain.
            WriteFile(portFile, Encoding.UTF8.GetBytes(string.Concat(lines)));
        }
    }

    /// <summary>In one move, so nobody reads half a file. False if the place can not be written to.</summary>
    private bool WriteFile(string file, byte[] content)
    {
        try
        {
            File.WriteAllBytes(file + ".tmp", content);
            File.Move(file + ".tmp", file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            string reason = e is UnauthorizedAccessException ? "Permission denied" : "No such file or directory";
            Log.Warn($"Couldn't open \"{file}.tmp\" ({file}) for writing: {reason}");
            return false;
        }
        _files.Add(file);
        return true;
    }

    private async Task PlayScriptAsync(CancellationToken cancel)
    {
        if (!await LockDataDirectoryAsync(cancel))
        {
            Log.Error("No, it's still there.  Exiting.");
            End(1, tidy: false);
            return;
        }
        _listeners.StartAccepting();
        Tasks.Run(CountBytesAsync);
        if (Config.Owner is { } owner)
            Tasks.Run(stop => WatchOwnerAsync(owner, stop));
        if (Script.StartsTransports)
            Tasks.Run(stop => TransportProgram.RunAllAsync(this, stop));
        await _player.PlayAsync(Script.Steps, cancel);
    }

    private async Task<bool> LockDataDirectoryAsync(CancellationToken cancel)
    {
        if (TryLock())
            return true;
        Log.Warn("It looks like another Tor process is running with the same data directory.  Waiting 5 seconds to see if it goes away.");
        await Task.Delay(LockWait, Time, cancel);
        return TryLock();
    }

    private bool TryLock()
    {
        try
        {
            _lock = new(Path.Combine(Options["DataDirectory"]!, "lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>The BW event of every second.</summary>
    private async Task CountBytesAsync(CancellationToken cancel)
    {
        using var second = new PeriodicTimer(TimeSpan.FromSeconds(1), Time);
        var (read, written) = (0L, 0L);
        while (await second.WaitForNextTickAsync(cancel))
        {
            lock (Gate)
            {
                Raise("BW", $"{Network.BytesRead - read} {Network.BytesWritten - written}");
                (read, written) = (Network.BytesRead, Network.BytesWritten);
            }
        }
    }

    private async Task WatchOwnerAsync(int owner, CancellationToken cancel)
    {
        using var timer = new PeriodicTimer(OwnerCheck, Time);
        while (IsRunning(owner))
            await timer.WaitForNextTickAsync(cancel);
        Log.Notice($"Monitored process {owner} is dead.");
        Log.Notice("Owning controller process has vanished -- exiting now.");
        Terminate();
    }

    private static bool IsRunning(int id)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private async Task<int> RunToEndAsync()
    {
        var (code, tidy) = await _end.Task;

        // In this order. If a port closes while somebody still accepts there, .NET on Windows can forget the caller of just
        // this moment: his connection stays open, and he waits for good (measured, about one in a hundred).
        await Tasks.StopAsync();
        _listeners.CloseAll();
        Tasks.Dispose();
        if (_lock is not null)
            await _lock.DisposeAsync();
        if (_requestFile is not null)
            await _requestFile.DisposeAsync();
        // Tor removes these files only when it ends in peace, so a crash leaves an old port and an old cookie behind.
        foreach (string file in tidy ? _files : [])
            File.Delete(file);
        if (Tasks.Mistake is { } mistake)
            ExceptionDispatchInfo.Throw(mistake);
        return code;
    }
}
