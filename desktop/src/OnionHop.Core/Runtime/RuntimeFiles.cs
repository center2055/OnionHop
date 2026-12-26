using OnionHop.Core.Connecting;

namespace OnionHop.Core.Runtime;

/// <summary>The engines are ready in these folders. Nobody else uses the data folder until this is disposed.</summary>
public sealed class EnginePlace(EngineFolders folders, IDisposable lease) : IDisposable
{
    public EngineFolders Folders { get; } = folders;

    public void Dispose() => lease.Dispose();
}

/// <summary>
/// Puts the bundled programs where they can run: into one folder of the user that is the same at every start, because
/// firewalls know programs by their path (#74). The package itself can be read only, or be somewhere else at every start
/// as an AppImage is. The folder is shared with 3.x, so nothing there is ever deleted that V4 does not know.
/// </summary>
/// <param name="package">Holds the folders tor and artihop as they come with OnionHop.</param>
/// <param name="root">Where they are put, see <see cref="EngineFolders"/>.</param>
/// <param name="time">For the time limits.</param>
/// <param name="log">Gets no path, because the name of the user is in it.</param>
public sealed class RuntimeFiles(string package, string root, TimeProvider time, Action<string> log)
{
    /// <summary>So many copies of OnionHop can be connected at the same time.</summary>
    private const int MostDataFolders = 9;

    /// <summary>Copying can take long on a slow disk or with a thorough virus scanner.</summary>
    private static readonly TimeSpan TimeForOthers = TimeSpan.FromSeconds(60);

    private static readonly TimeSpan PauseBetweenLooks = TimeSpan.FromMilliseconds(100);

    private const UnixFileMode OnlyUser = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    /// <summary>Looks at every file each time, so one that is damaged or was taken away comes back with the next connect.</summary>
    /// <exception cref="ReasonException">A program is missing and could not be put there.</exception>
    public async Task<EnginePlace> PrepareAsync(CancellationToken cancel)
    {
        try
        {
            CreateFolder(root);
            using var turn = await WaitForTurnAsync(cancel).ConfigureAwait(false);
            var (place, othersRun) = TakeDataFolder();
            try
            {
                // Otherwise they hold files, the port, and the lock in the data folder.
                if (!othersRun) await Leftovers.StopAsync(root, time, log, cancel).ConfigureAwait(false);

                await PutAsync(Contracts.Folders.Tor, place.Folders.Tor, cancel).ConfigureAwait(false);
                await PutAsync("artihop", place.Folders.ArtiHop, cancel).ConfigureAwait(false);
                return place;
            }
            catch
            {
                place.Dispose();
                throw;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new ReasonException(new Reason(ReasonCode.EngineMissing, $"The folder for the programs cannot be used: {error.GetType().Name}"));
        }
    }

    /// <summary>Two copies of OnionHop must not write the same files at the same time.</summary>
    private async Task<FileStream> WaitForTurnAsync(CancellationToken cancel)
    {
        var started = time.GetTimestamp();
        while (true)
        {
            try
            {
                return Lock(Path.Combine(root, "engines.lock"));
            }
            catch (IOException) when (time.GetElapsedTime(started) < TimeForOthers)
            {
                await Task.Delay(PauseBetweenLooks, time, cancel).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Tor cannot share its data folder, so a second OnionHop takes the next one. The lock ends with the process, also when
    /// it is killed, so a folder that nobody uses is always free.
    /// </summary>
    private (EnginePlace Place, bool OthersRun) TakeDataFolder()
    {
        EnginePlace? place = null;
        var othersRun = false;
        for (var number = 1; number <= MostDataFolders; number++)
        {
            var folders = new EngineFolders(root, number == 1 ? Contracts.Folders.TorData : $"{Contracts.Folders.TorData}-{number}");
            if (place is not null && !Directory.Exists(folders.Data)) continue;
            try
            {
                CreateFolder(folders.Data);
                var lease = Lock(Path.Combine(folders.Data, "onionhop.lock"));
                if (place is null) place = new EnginePlace(folders, lease);
                else lease.Dispose();
            }
            catch (IOException)
            {
                othersRun = true;
            }
            catch (UnauthorizedAccessException)
            {
                // It belongs to another user, for example after a start with sudo.
                log($"The folder {folders.DataName} cannot be written");
            }
        }

        return (place ?? throw new IOException("All data folders are in use."), othersRun);
    }

    private async Task PutAsync(string name, string target, CancellationToken cancel)
    {
        var source = Path.Combine(package, name);
        if (!Directory.Exists(source)) return;

        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(target, Path.GetRelativePath(source, file));
            try
            {
                await PutFileAsync(file, copy, target, cancel).ConfigureAwait(false);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException && File.Exists(copy))
            {
                // Mostly it is running, so it works. The next start replaces it (#93).
                log($"{Path.GetFileName(copy)} is in use and stays as it is for now");
            }
        }
    }

    private static async Task PutFileAsync(string source, string target, string engineFolder, CancellationToken cancel)
    {
        var next = target + ".v4-new";
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Delete(next);
        if (await AreEqualAsync(source, target, cancel).ConfigureAwait(false))
        {
            AllowToRun(target);
            return;
        }

        // 3.x trusts this note and does not look at the files. Without it, whoever goes back gets the programs of 3.x again.
        File.Delete(Path.Combine(engineFolder, Contracts.OldVersion.BundleStampFile));
        var from = OpenRead(source);
        await using (from.ConfigureAwait(false))
        {
            var to = new FileStream(next, FileMode.CreateNew);
            await using (to.ConfigureAwait(false)) await from.CopyToAsync(to, cancel).ConfigureAwait(false);
        }

        AllowToRun(next);
        // In one move, so nobody ever starts half a program.
        File.Move(next, target, overwrite: true);
    }

    /// <summary>By content, because a damaged file has the right name and often the right length.</summary>
    private static async Task<bool> AreEqualAsync(string source, string target, CancellationToken cancel)
    {
        const int size = 128 * 1024;
        var copy = new FileInfo(target);
        if (!copy.Exists || copy.Length != new FileInfo(source).Length) return false;

        var (one, other) = (OpenRead(source), OpenRead(target));
        await using (one.ConfigureAwait(false))
        await using (other.ConfigureAwait(false))
        {
            var (first, second) = (new byte[size], new byte[size]);
            while (true)
            {
                var count = await one.ReadAtLeastAsync(first, size, throwOnEndOfStream: false, cancel).ConfigureAwait(false);
                var same = await other.ReadAtLeastAsync(second, size, throwOnEndOfStream: false, cancel).ConfigureAwait(false);
                if (!first.AsSpan(0, count).SequenceEqual(second.AsSpan(0, same))) return false;
                if (count < size) return true;
            }
        }
    }

    private static FileStream OpenRead(string file) => new(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);

    private static FileStream Lock(string file) => new(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

    /// <summary>Tor refuses a data folder that others can read.</summary>
    private static void CreateFolder(string folder)
    {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(folder);
        else Directory.CreateDirectory(folder, OnlyUser);
    }

    /// <summary>A package that came as an archive can have lost this right.</summary>
    private static void AllowToRun(string file)
    {
        const UnixFileMode forAll = OnlyUser | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute;
        if (!OperatingSystem.IsWindows() && File.GetUnixFileMode(file) != forAll) File.SetUnixFileMode(file, forAll);
    }
}
