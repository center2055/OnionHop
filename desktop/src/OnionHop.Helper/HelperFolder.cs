namespace OnionHop.Helper;

/// <summary>
/// The folder that only administrators can read and write: the journal, and for every start of a tunnel its configuration
/// and site lists. Whoever holds it is the one helper of this computer that may change something.
/// </summary>
internal sealed class HelperFolder(string path, IComputer computer, TimeProvider time) : IDisposable
{
    private const string TunnelFolders = "tunnel-";

    /// <summary>A helper that has just lost its app is done within five seconds.</summary>
    private static readonly TimeSpan TimeForOthers = TimeSpan.FromSeconds(7);

    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(100);

    private FileStream? _lock;
    private Journal? _journal;

    public bool IsMine => _lock is not null;

    public Journal Journal => _journal ?? throw new InvalidOperationException("The folder belongs to another helper.");

    /// <summary>
    /// False: the helper of another user or another copy of OnionHop is at work. Its tunnel is none of our business, and what
    /// it has changed is not left behind.
    /// </summary>
    public async Task<bool> TakeAsync(CancellationToken cancel)
    {
        if (IsMine) return true;
        computer.ProtectFolder(path, othersMayRead: false);
        var file = Path.Combine(path, "helper.lock");
        var start = time.GetTimestamp();
        while (true)
        {
            try
            {
                _lock = new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                _journal = new Journal(Path.Combine(path, "journal.txt"));
                return true;
            }
            catch (IOException) when (File.Exists(file))
            {
                if (time.GetElapsedTime(start) >= TimeForOthers) return false;
            }

            await Task.Delay(Pause, time, cancel).ConfigureAwait(false);
        }
    }

    /// <summary>A new one each time, because a tunnel program that still runs watches the site lists in the old one.</summary>
    public string AddTunnelFolder()
    {
        Journal.Add(Change.Files);
        var folder = Path.Combine(path, TunnelFolders + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    public void DeleteTunnelFolders(string? except = null)
    {
        foreach (var folder in Directory.EnumerateDirectories(path, TunnelFolders + "*"))
        {
            if (folder != except) Directory.Delete(folder, recursive: true);
        }
    }

    public void Dispose() => _lock?.Dispose();
}
