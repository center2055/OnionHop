using OnionHop.Core.Connecting;
using OnionHop.Platform.Linux;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Platform;

/// <summary>Which helper is started and what the end of the question for the password means.</summary>
public sealed class LinuxHelperFilesTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("places-").FullName;
    private readonly LinuxFolders _folders;
    private readonly string _app;

    public LinuxHelperFilesTests()
    {
        _folders = new LinuxFolders(_root);
        _app = Path.Combine(_root, "app");
        Write(Path.Combine(_app, "OnionHopHelper"), "helper of this version");
        Write(Path.Combine(_app, "vpn", "sing-box"), "tunnel program of this version");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>Root can look into nobody's AppImage, so it could not even start the helper there.</summary>
    [Fact]
    public void Root_gets_a_copy_because_it_cannot_read_an_AppImage_issue_89()
    {
        var files = new LinuxHelperFiles(_folders, _app);

        var chosen = files.Choose(isRoot: false);
        var beside = Path.Combine(Path.GetDirectoryName(chosen)!, "vpn", "sing-box");
        Assert.NotEqual(_app, Path.GetDirectoryName(chosen));
        Assert.Equal(("helper of this version", "tunnel program of this version"), (File.ReadAllText(chosen), File.ReadAllText(beside)));
        if (!OperatingSystem.IsWindows()) Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(Path.GetDirectoryName(chosen)!));

        files.DeleteCopy();
        Assert.False(Directory.Exists(Path.GetDirectoryName(chosen)));
    }

    /// <summary>Another OnionHop can be asking right now, so a new one stays.</summary>
    [Fact]
    public void A_copy_that_a_killed_app_has_left_goes_after_a_day()
    {
        string old = Path.Combine(_root, "helper-1"), another = Path.Combine(_root, "helper-2");
        Write(Path.Combine(old, "OnionHopHelper"), "copy");
        Write(Path.Combine(another, "OnionHopHelper"), "copy");
        Directory.SetLastWriteTimeUtc(old, DateTime.UtcNow - TimeSpan.FromHours(25));

        LinuxHelperFiles.DeleteForgotten(_root);

        Assert.Equal((false, true), (Directory.Exists(old), Directory.Exists(another)));
        Assert.True(Directory.Exists(_app));
    }

    [Fact]
    public void Whoever_is_root_already_needs_no_copy() => Assert.Equal(Path.Combine(_app, "OnionHopHelper"), new LinuxHelperFiles(_folders, _app).Choose(isRoot: true));

    /// <summary>A package of the system belongs to root as a whole.</summary>
    [Fact]
    public void The_helper_of_a_package_is_used_where_it_lies()
    {
        var chosen = new LinuxHelperFiles(_folders, _folders.Package).Choose(isRoot: false);

        Assert.Equal(Path.Combine(_folders.Package, "OnionHopHelper"), chosen);
    }

    [Fact]
    public void The_copy_of_root_is_used_the_next_time_but_only_if_nothing_in_it_is_older()
    {
        var ready = Path.Combine(_folders.CoreOfThisVersion, "OnionHopHelper");
        Write(ready, "helper of this version");
        Write(Path.Combine(_folders.CoreOfThisVersion, "sing-box"), "tunnel program of this version");
        Assert.Equal(ready, new LinuxHelperFiles(_folders, _app).Choose(isRoot: false));

        Write(ready, "helper of last version");
        var files = new LinuxHelperFiles(_folders, _app);
        Assert.NotEqual(ready, files.Choose(isRoot: false));
        files.DeleteCopy();
    }

    [Fact]
    public void A_missing_file_is_named()
    {
        File.Delete(Path.Combine(_app, "vpn", "sing-box"));
        var files = new LinuxHelperFiles(_folders, _app);

        var error = Assert.Throws<ReasonException>(() => files.Choose(isRoot: false));

        Assert.Equal(ReasonCode.HelperDidNotStart, error.Reason.Code);
        Assert.Contains("sing-box", error.Reason.Detail);
    }

    /// <summary>In 3.x a closed window counted as an error of Tor, and the next way was tried.</summary>
    [Theory]
    [InlineData(126, "Error executing command as another user: Request dismissed", ReasonCode.AdminDeclined)]
    [InlineData(127, "Error executing command as another user: Not authorized", ReasonCode.AdminDeclined)]
    [InlineData(127, "Error executing command as another user: No authentication agent found.", ReasonCode.NoRightsHere)]
    [InlineData(1, "The helper needs the rights of root.", ReasonCode.HelperDidNotStart)]
    public void Closing_the_window_for_the_password_means_no_issue_90(int exitCode, string said, ReasonCode expected) =>
        Assert.Equal(expected, AskedHelper.ReasonOf(exitCode, said).Code);

    private static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }
}
