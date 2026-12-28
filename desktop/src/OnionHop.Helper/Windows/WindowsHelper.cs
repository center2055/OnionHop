using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using OnionHop.Tunnel;

namespace OnionHop.Helper.Windows;

/// <summary>Puts the helper together on Windows.</summary>
[SupportedOSPlatform("windows")]
internal static class WindowsHelper
{
    private const string SystemInVersions = "win-x64";
    private static readonly TimeSpan ConnectLimit = TimeSpan.FromSeconds(10);

    /// <exception cref="IOException">There is no app, or the pipe does not belong to it.</exception>
    public static async Task RunAsync(HelperStart start)
    {
        EndEverythingWithThisProcess();
        using var app = new HelperConnection(await ConnectAsync(start).ConfigureAwait(false));

        var places = new ProtectedFolders(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
        var tools = new SystemTool(TimeProvider.System);
        var computer = new WindowsComputer(tools);
        using var folder = new HelperFolder(places.HelperData, computer, TimeProvider.System);
        var core = new CoreFolder(
            places.Core, ProtectedFolders.ThisVersion, Path.Combine(AppContext.BaseDirectory, TrustedPrograms.Folder), TrustedPrograms.Of(SystemInVersions), ProtectedFolders.TunnelProgramName, computer);
        using var session = new HelperSession(app, start.Code, folder, core, new SystemParts(computer, new WindowsBlock(tools), new WindowsPrograms(), new WindowsFirewall(tools), TimeProvider.System));

        // Windows has no word for the end that would reach a program without a window.
        await session.RunAsync(AppEndsAsync(start.App), toldToEnd: Task.Delay(Timeout.Infinite)).ConfigureAwait(false);
    }

    /// <summary>
    /// The helper puts itself into the job before it starts anything, so there is no moment in which a program of it runs
    /// outside. Windows ends all of them when the last handle is closed, and that is the end of the helper in whatever way.
    /// </summary>
    private static unsafe void EndEverythingWithThisProcess()
    {
        var job = Native.CreateJobObject(0, 0);
        var limits = new Native.JobLimits { Flags = Native.KillOnJobClose };
        if (job == 0
            || !Native.SetInformationJobObject(job, Native.ExtendedLimitInformation, &limits, sizeof(Native.JobLimits))
            || !Native.AssignProcessToJobObject(job, Native.GetCurrentProcess()))
        {
            throw new IOException($"Windows made no job: {new Win32Exception(Marshal.GetLastPInvokeError()).Message}");
        }
    }

    private static async Task<NamedPipeClientStream> ConnectAsync(HelperStart start)
    {
        // With "Identification" the other side can see who the helper is, but not act with its rights.
        var pipe = new NamedPipeClientStream(".", start.Pipe, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
        try
        {
            await pipe.ConnectAsync(ConnectLimit, CancellationToken.None).ConfigureAwait(false);
            if (Native.GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var owner) && owner == start.App) return pipe;
        }
        catch (TimeoutException error)
        {
            throw new IOException("Nobody has opened the pipe.", error);
        }

        await pipe.DisposeAsync().ConfigureAwait(false);
        throw new IOException("The pipe belongs to another program.");
    }

    /// <summary>
    /// Besides the pipe, which closes with the app as well. If it cannot be watched, the pipe alone has to do.
    /// </summary>
    private static async Task AppEndsAsync(int app)
    {
        try
        {
            using var process = Process.GetProcessById(app);
            await StartWatching(process).ConfigureAwait(false);
        }
        catch (ArgumentException)
        {
            // It is gone already.
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            await Task.Delay(Timeout.Infinite).ConfigureAwait(false);
        }

        // The helper may run under another account, and then it needs this right to watch a program of the user.
        static Task StartWatching(Process process)
        {
            Process.EnterDebugMode();
            try
            {
                return process.WaitForExitAsync();
            }
            finally
            {
                Process.LeaveDebugMode();
            }
        }
    }
}
