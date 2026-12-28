using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using OnionHop.Tunnel;

namespace OnionHop.Helper.Linux;

/// <summary>Puts the helper together on Linux.</summary>
[SupportedOSPlatform("linux")]
internal static class LinuxHelper
{
    private const int PeerOfSocket = 17, SocketLevel = 1;
    private static readonly TimeSpan ConnectLimit = TimeSpan.FromSeconds(10);

    /// <exception cref="IOException">There is no app, or the socket does not belong to it.</exception>
    /// <exception cref="UnauthorizedAccessException">This is not root.</exception>
    public static async Task RunAsync(HelperStart start)
    {
        if (!Environment.IsPrivilegedProcess) throw new UnauthorizedAccessException("The helper needs the rights of root.");
        LinuxNative.KeepFilesFromOthers();
        var self = Environment.ProcessPath!;
        var places = LinuxFolders.OfThisComputer;

        // Nothing is started from a folder that somebody else can change, not even this helper itself.
        if (LinuxInstall.IsNeeded(self, places)) LinuxInstall.CopyAndBecome(self, places, start);
        if (RootFolder.ProblemOf(self) is { } problem) throw new IOException(problem);

        // Ctrl+C in the terminal of the app is not meant for the helper, which has to clean up.
        LinuxNative.LeaveTerminal();
        using var app = new HelperConnection(await ConnectAsync(start).ConfigureAwait(false));
        using var watcher = LinuxWatcher.Start(self);

        var parts = new LinuxParts(self, places);
        using var folder = parts.Folder;
        using var block = parts.Block;
        using var session = new HelperSession(app, start.Code, folder, parts.Core, parts.System);
        var told = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var end = PosixSignalRegistration.Create(PosixSignal.SIGTERM, signal =>
        {
            signal.Cancel = true;
            told.TrySetResult();
        });

        // The kernel closes the socket together with the app, so nobody has to watch its process.
        await session.RunAsync(appGone: Task.Delay(Timeout.Infinite), told.Task).ConfigureAwait(false);
    }

    /// <summary>The name of the socket is not a file, so nobody can put a link in its place and nothing is left of it.</summary>
    private static async Task<NetworkStream> ConnectAsync(HelperStart start)
    {
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            using var late = new CancellationTokenSource(ConnectLimit);
            await socket.ConnectAsync(new UnixDomainSocketEndPoint($"\0{start.Pipe}"), late.Token).ConfigureAwait(false);

            // The kernel notes who listens: the number of the process, its user and its group.
            var peer = new int[3];
            socket.GetRawSocketOption(SocketLevel, PeerOfSocket, MemoryMarshal.AsBytes(peer.AsSpan()));
            if (peer[0] == start.App) return new NetworkStream(socket, ownsSocket: true);
        }
        catch (Exception error) when (error is SocketException or OperationCanceledException)
        {
            socket.Dispose();
            throw new IOException("Nobody has opened the socket.", error);
        }

        socket.Dispose();
        throw new IOException("The socket belongs to another program.");
    }
}
