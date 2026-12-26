namespace OnionHop.Core.Storage;

/// <summary>
/// The app and the command line can run at the same time. Whoever writes into the folder holds this file open meanwhile, and
/// the system lets go of it when a program ends in whatever way.
/// </summary>
internal sealed class FolderLock(string folder, TimeProvider time)
{
    private const string Name = "write.lock";

    /// <summary>A save takes a few milliseconds, so whoever needs longer hangs.</summary>
    private static readonly TimeSpan TimeForOthers = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(20);

    /// <summary>A virus scanner or a backup can hold a file for a moment, mostly right after it was written or when the computer starts.</summary>
    private static readonly TimeSpan PauseForScanners = TimeSpan.FromMilliseconds(100);

    private const int Tries = 10;

    /// <summary>Dispose the result to let go.</summary>
    /// <exception cref="IOException">Another program holds it for too long, or the folder cannot be written to.</exception>
    /// <exception cref="UnauthorizedAccessException">The folder cannot be written to.</exception>
    public async Task<IDisposable> EnterAsync()
    {
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, Name);
        var start = time.GetTimestamp();
        while (true)
        {
            try
            {
                return new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (File.Exists(file) && time.GetElapsedTime(start) < TimeForOthers)
            {
                await Task.Delay(Pause, time).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Asks again for about a second until the answer is yes.</summary>
    public async Task PatientlyAsync(Func<bool> isDone)
    {
        for (var tries = 1; !isDone() && tries < Tries; tries++) await Task.Delay(PauseForScanners, time).ConfigureAwait(false);
    }
}
