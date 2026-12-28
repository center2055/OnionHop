using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Tunnel;

namespace OnionHop.Platform.Windows;

/// <summary>Opens the pipe, lets Windows ask the user, and waits until the helper has connected.</summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsHelperStarter(
    // The outer task ends when the user has answered, the inner one with the exit code of the helper.
    Func<HelperStart, Task<Task<int>>> run,
    TimeProvider time) : IHelperStarter
{
    /// <summary>Counts from the answer of the user. A virus scanner can hold a new program for long (3.13).</summary>
    internal static readonly TimeSpan ConnectLimit = TimeSpan.FromSeconds(60);

    private const int DeclinedByUser = 1223;

    public static WindowsHelperStarter OfThisComputer(TimeProvider time)
    {
        var folders = new ProtectedFolders(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
        var helper = HelperFile(folders, AppContext.BaseDirectory);
        return new WindowsHelperStarter(start => AskAndRunAsync(helper, start), time);
    }

    /// <summary>The one that only administrators can change, if there is one. A portable version brings its own.</summary>
    internal static string HelperFile(ProtectedFolders folders, string appFolder)
    {
        var protectedOne = Path.Combine(folders.CoreOfThisVersion, ProtectedFolders.HelperName);
        return File.Exists(protectedOne) ? protectedOne : Path.Combine(appFolder, ProtectedFolders.HelperName);
    }

    /// <summary>Windows reports a "no" of the user as an error of the start.</summary>
    internal static Reason ReasonOf(Win32Exception error) =>
        error.NativeErrorCode == DeclinedByUser ? new Reason(ReasonCode.AdminDeclined) : new Reason(ReasonCode.HelperDidNotStart, error.Message);

    public async Task<Stream> StartAsync(string code, CancellationToken cancel)
    {
        var start = new HelperStart($"OnionHop-{Guid.NewGuid():N}", code, Environment.ProcessId);
        var pipe = Open(start.Pipe);
        try
        {
            // The user may take his time.
            var ended = WhenKnownAsync(await run(start).WaitAsync(cancel).ConfigureAwait(false));
            var connected = pipe.WaitForConnectionAsync(cancel);
            await Task.WhenAny(connected, ended).WaitAsync(ConnectLimit, time, cancel).ConfigureAwait(false);
            if (!connected.IsCompleted) throw new ReasonException(new Reason(ReasonCode.HelperDidNotStart, $"The helper ended at once with code {await ended.ConfigureAwait(false)}."));
            await connected.ConfigureAwait(false);
            return pipe;
        }
        catch (Exception error)
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            if (error is TimeoutException) throw new ReasonException(new Reason(ReasonCode.HelperTooSlow, "The helper did not connect in time."));
            if (error is IOException) throw new ReasonException(new Reason(ReasonCode.HelperDidNotStart, $"The helper was gone as soon as it had connected: {error.Message}"));
            throw;
        }
    }

    public HelperTraces Look() => WindowsTraces.Look();

    /// <summary>
    /// Windows may not let the app watch a program of another account. The helper works all the same, and then only the time
    /// limit tells that it never comes.
    /// </summary>
    private static async Task<int> WhenKnownAsync(Task<int> ended)
    {
        try
        {
            return await ended.ConfigureAwait(false);
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            await Task.Delay(Timeout.Infinite).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// For this user and for administrators, because the helper can run under the account of another person. Nobody from the
    /// network, and nobody else can have opened a pipe with this name before.
    /// </summary>
    private static NamedPipeServerStream Open(string name)
    {
        using var user = WindowsIdentity.GetCurrent();
        var security = new PipeSecurity();
        security.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        security.AddAccessRule(new(user.User!, PipeAccessRights.ReadWrite, AccessControlType.Allow));
        security.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(
            name, PipeDirection.InOut, maxNumberOfServerInstances: 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, inBufferSize: 0, outBufferSize: 0, security);
    }

    /// <exception cref="ReasonException">The user said no, or the file cannot be started.</exception>
    private static async Task<Task<int>> AskAndRunAsync(string helper, HelperStart start)
    {
        // In a service or a remote shell nobody sees the question, and Windows would wait for an answer.
        if (!Environment.IsPrivilegedProcess && !Environment.UserInteractive) throw new ReasonException(new Reason(ReasonCode.NoRightsHere));
        var question = new ProcessStartInfo(helper, string.Join(' ', start.Arguments))
        {
            UseShellExecute = true,

            // Whoever has the rights already is not asked.
            Verb = Environment.IsPrivilegedProcess ? "" : "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = Path.GetDirectoryName(helper),
        };
        try
        {
            // Windows answers only when the user has.
            var process = await Task.Run(() => Process.Start(question)).ConfigureAwait(false);
            return process is null ? throw new ReasonException(new Reason(ReasonCode.HelperDidNotStart, "Windows started nothing.")) : EndAsync(process);
        }
        catch (Win32Exception error)
        {
            throw new ReasonException(ReasonOf(error));
        }

        static async Task<int> EndAsync(Process process)
        {
            using (process)
            {
                await process.WaitForExitAsync().ConfigureAwait(false);
                return process.ExitCode;
            }
        }
    }
}
