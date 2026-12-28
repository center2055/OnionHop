using OnionHop.Core.Connecting;
using OnionHop.Tunnel;

namespace OnionHop.Platform.Linux;

/// <summary>
/// Which file is started as the helper. That of a package belongs to root. From everywhere else the helper copies itself to
/// a place of root, and the next time it is started from there.
/// </summary>
/// <param name="folders">Where root keeps the programs.</param>
/// <param name="app">The folder of the app, without a slash at its end.</param>
internal sealed class LinuxHelperFiles(LinuxFolders folders, string app)
{
    private const string TunnelProgram = "vpn/" + LinuxFolders.TunnelProgramName;
    private const string Copies = "helper-";

    /// <summary>Nobody leaves the window for the password open for so long.</summary>
    private static readonly TimeSpan CopyIsForgotten = TimeSpan.FromDays(1);

    private string? _copy;

    /// <param name="isRoot">Root can read everything that root has started.</param>
    /// <exception cref="ReasonException">A file of OnionHop is missing.</exception>
    public string Choose(bool isRoot)
    {
        var helper = Path.Combine(app, LinuxFolders.HelperName);
        if (app == folders.Package) return helper;
        var ready = Path.Combine(folders.CoreOfThisVersion, LinuxFolders.HelperName);
        try
        {
            if (IsSame(helper, ready) && IsSame(Path.Combine(app, TunnelProgram), Path.Combine(folders.CoreOfThisVersion, LinuxFolders.TunnelProgramName))) return ready;
            return isRoot ? helper : CopyForRoot();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            DeleteCopy();
            throw new ReasonException(new Reason(ReasonCode.HelperDidNotStart, $"The helper could not be copied: {error.Message}"));
        }
    }

    public void DeleteCopy()
    {
        if (_copy is not null) TryDelete(_copy);
    }

    /// <summary>
    /// An AppImage is a folder that only its user can look into, not even root (#89). So the programs are copied out of it
    /// first, into a folder of this user that is closed for all others.
    /// </summary>
    private string CopyForRoot()
    {
        var programs = ProgramsFolder.Of(preview: ProtectedFolders.ThisVersion.Major < 4);
        DeleteForgotten(programs);
        _copy = Path.Combine(programs, $"{Copies}{Guid.NewGuid():N}");
        Directory.CreateDirectory(_copy);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(_copy, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        foreach (var name in (string[])[LinuxFolders.HelperName, TunnelProgram])
        {
            var copy = Path.Combine(_copy, name);
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(Path.Combine(app, name), copy);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(copy, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return Path.Combine(_copy, LinuxFolders.HelperName);
    }

    /// <summary>An app that is killed during the question leaves its copy, and each has 80 MB.</summary>
    internal static void DeleteForgotten(string programs)
    {
        if (!Directory.Exists(programs)) return;
        foreach (var copy in new DirectoryInfo(programs).EnumerateDirectories($"{Copies}*").Where(copy => copy.LastWriteTimeUtc < DateTime.UtcNow - CopyIsForgotten)) TryDelete(copy.FullName);
    }

    private static void TryDelete(string copy)
    {
        try
        {
            Directory.Delete(copy, recursive: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // It lies in a folder of the user, and nothing uses it.
        }
    }

    /// <summary>A preview can change without a new number.</summary>
    private static bool IsSame(string own, string other)
    {
        if (!File.Exists(other) || new FileInfo(own).Length != new FileInfo(other).Length) return false;
        using Stream first = File.OpenRead(own), second = File.OpenRead(other);
        byte[] here = new byte[1 << 16], there = new byte[1 << 16];
        int length;
        do
        {
            length = first.ReadAtLeast(here, here.Length, throwOnEndOfStream: false);
            if (second.ReadAtLeast(there, there.Length, throwOnEndOfStream: false) != length || !here.AsSpan(0, length).SequenceEqual(there.AsSpan(0, length))) return false;
        }
        while (length > 0);
        return true;
    }
}
