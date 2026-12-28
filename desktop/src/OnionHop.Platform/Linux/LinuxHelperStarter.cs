using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Tunnel;

namespace OnionHop.Platform.Linux;

/// <summary>What was started to get a helper: the question of the system, which becomes the helper itself.</summary>
/// <param name="Answered">The user has said yes or no, or nobody had to be asked.</param>
/// <param name="Ended">With the exit code and what it said.</param>
/// <param name="DeleteCopy">For when it has connected or never will: the files that were copied for it are not needed any more.</param>
internal sealed record AskedHelper(Task Answered, Task<(int ExitCode, string Said)> Ended, Action DeleteCopy)
{
    /// <summary>The user has closed the window for the password.</summary>
    private const int Dismissed = 126;

    /// <summary>The question could not be asked, or it was answered with a wrong password.</summary>
    private const int NotRun = 127;

    /// <summary>
    /// Why no helper came. Closing the window means no (#90). Everything else that keeps pkexec from asking is no answer of
    /// the user.
    /// </summary>
    public static Reason ReasonOf(int exitCode, string said) => exitCode switch
    {
        Dismissed => new Reason(ReasonCode.AdminDeclined),
        NotRun when said.Contains("Not authorized", StringComparison.Ordinal) => new Reason(ReasonCode.AdminDeclined, said),
        NotRun => new Reason(ReasonCode.NoRightsHere, said),
        _ => new Reason(ReasonCode.HelperDidNotStart, $"The helper ended at once with code {exitCode}. {said}".TrimEnd()),
    };
}

/// <summary>
/// Opens the socket, lets the system ask the user through pkexec, and waits until the helper has connected. Only the helper
/// gets the rights, never the app (#90). Whoever is root already is not asked (#89).
/// </summary>
[SupportedOSPlatform("linux")]
internal sealed class LinuxHelperStarter(Func<HelperStart, AskedHelper> run, Func<HelperTraces> look, TimeProvider time) : IHelperStarter
{
    /// <summary>Counts from the answer of the user. On a slow computer the first copy of the programs takes its time.</summary>
    internal static readonly TimeSpan ConnectLimit = TimeSpan.FromSeconds(60);

    private const string Question = "pkexec";
    private const int SocketLevel = 1, PeerOfSocket = 17;

    /// <summary>Everybody on this computer can see the socket, but only root gets through.</summary>
    private const int Root = 0;

    /// <summary>The last one is where NixOS has it.</summary>
    private static readonly string[] Questions = ["/usr/bin/pkexec", "/bin/pkexec", "/run/wrappers/bin/pkexec"];

    private static readonly TimeSpan TimeBetweenLooks = TimeSpan.FromMilliseconds(100);

    public static LinuxHelperStarter OfThisComputer(TimeProvider time)
    {
        var folders = LinuxFolders.OfThisComputer;
        var app = AppContext.BaseDirectory.TrimEnd('/');
        return new LinuxHelperStarter(start => AskAndRun(new LinuxHelperFiles(folders, app), start, time), () => LinuxTraces.Look(folders), time);
    }

    public async Task<Stream> StartAsync(string code, CancellationToken cancel)
    {
        var start = new HelperStart($"OnionHop-{Guid.NewGuid():N}", code, Environment.ProcessId);
        using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);

        // Such a name is no file: nobody can put something in its place, and nothing is left of it.
        listener.Bind(new UnixDomainSocketEndPoint($"\0{start.Pipe}"));
        listener.Listen();
        using var over = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var connected = AcceptAsync(listener, over.Token);
        AskedHelper? asked = null;
        try
        {
            asked = run(start);

            // The user may take his time.
            await Task.WhenAny(asked.Answered, asked.Ended, connected).WaitAsync(cancel).ConfigureAwait(false);
            await Task.WhenAny(connected, asked.Ended).WaitAsync(ConnectLimit, time, cancel).ConfigureAwait(false);
            if (connected.IsCompleted) return new NetworkStream(await connected.ConfigureAwait(false), ownsSocket: true);
            var (exitCode, said) = await asked.Ended.ConfigureAwait(false);
            throw new ReasonException(AskedHelper.ReasonOf(exitCode, said));
        }
        catch (TimeoutException)
        {
            throw new ReasonException(new Reason(ReasonCode.HelperTooSlow, "The helper did not connect in time."));
        }
        finally
        {
            await over.CancelAsync().ConfigureAwait(false);
            asked?.DeleteCopy();
        }
    }

    public HelperTraces Look() => look();

    private static async Task<Socket> AcceptAsync(Socket listener, CancellationToken cancel)
    {
        while (true)
        {
            var other = await listener.AcceptAsync(cancel).ConfigureAwait(false);

            // The kernel says who it is: the number of the process, its user and its group.
            var peer = new int[3];
            other.GetRawSocketOption(SocketLevel, PeerOfSocket, MemoryMarshal.AsBytes(peer.AsSpan()));
            if (peer[1] == Root) return other;
            other.Dispose();
        }
    }

    /// <exception cref="ReasonException">There is nobody to ask, or a file is missing.</exception>
    private static AskedHelper AskAndRun(LinuxHelperFiles files, HelperStart start, TimeProvider time)
    {
        var isRoot = Environment.IsPrivilegedProcess;
        var question = isRoot ? null : Questions.FirstOrDefault(File.Exists) ?? throw new ReasonException(new Reason(ReasonCode.NoRightsHere, "pkexec is not installed."));
        var helper = files.Choose(isRoot);

        // Without its own question in the terminal, which nobody sees behind an app and which looks like one of OnionHop.
        var info = question is null ? new ProcessStartInfo(helper, start.Arguments) : new ProcessStartInfo(question, ["--disable-internal-agent", helper, .. start.Arguments]);
        info.UseShellExecute = false;
        info.RedirectStandardInput = info.RedirectStandardOutput = info.RedirectStandardError = true;

        // pkexec refuses to work if it does not like a variable of the user, and the helper needs none.
        info.Environment.Clear();
        info.Environment["LC_ALL"] = "C";
        var process = Process.Start(info)!;
        process.StandardInput.Close();
        return new AskedHelper(question is null ? Task.CompletedTask : AnswerAsync(process.Id, time), EndAsync(process), files.DeleteCopy);
    }

    /// <summary>pkexec becomes the program when the user has said yes, with the same number and another name.</summary>
    private static async Task AnswerAsync(int process, TimeProvider time)
    {
        while (LinuxProcesses.NameOf(process) == Question) await Task.Delay(TimeBetweenLooks, time).ConfigureAwait(false);
    }

    private static async Task<(int ExitCode, string Said)> EndAsync(Process process)
    {
        using (process)
        {
            var said = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync().ConfigureAwait(false);

            // It is short, or its watcher still has it open and there is nothing to read.
            await ((Task)said).WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            return (process.ExitCode, said.IsCompletedSuccessfully ? (await said.ConfigureAwait(false)).Trim().ReplaceLineEndings(" ") : "");
        }
    }
}
