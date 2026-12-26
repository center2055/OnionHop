using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.Versioning;
using OnionHop.Core;
using OnionHop.Core.Connecting;
using OnionHop.Core.Runtime;
using OnionHop.Platform;
using OnionHop.Tests.Engines;

namespace OnionHop.Tests.Runtime;

public sealed class RuntimeFilesTests : IAsyncDisposable
{
    private readonly string _folder = EngineBench.NewFolder();
    private readonly ConcurrentQueue<string> _log = new();

    public RuntimeFilesTests()
    {
        Pack("tor/tor", "tor 1");
        Pack("tor/pluggable_transports/lyrebird", "lyrebird 1");
        Pack("artihop/artihop", "artihop 1");
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private string Package => Path.Combine(_folder, "package");

    private string Root => Path.Combine(_folder, "data", "OnionHop");

    public async ValueTask DisposeAsync() => await EngineBench.DeleteAsync(_folder);

    [Fact]
    public async Task Programs_of_the_package_are_put_into_the_folder_of_the_user()
    {
        using var place = await PrepareAsync();
        Assert.Equal("tor 1", Read("tor/tor"));
        Assert.Equal("lyrebird 1", Read("tor/pluggable_transports/lyrebird"));
        Assert.Equal(Path.Combine(Root, "tor"), place.Folders.Tor);
        Assert.Equal(Path.Combine(Root, "tor-data-4"), place.Folders.Data);
        Assert.Equal("artihop 1", File.ReadAllText(Path.Combine(place.Folders.ArtiHop, "artihop")));
        Assert.DoesNotContain(Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories), file => file.EndsWith(".v4-new", StringComparison.Ordinal));
    }

    /// <summary>An AppImage is mounted somewhere else at every start, and a firewall would ask each time (#74).</summary>
    [Fact]
    public async Task The_path_is_the_same_wherever_the_package_is_74()
    {
        string first;
        using (var place = await PrepareAsync()) first = place.Folders.Tor;
        Directory.Move(Package, Package + " mounted elsewhere");
        using var again = await new RuntimeFiles(Package + " mounted elsewhere", Root, TimeProvider.System, _log.Enqueue).PrepareAsync(Cancel);
        Assert.Equal(first, again.Folders.Tor);
        Assert.DoesNotContain("package", again.Folders.Tor, StringComparison.Ordinal);
    }

    /// <summary>3.x looks only at its note, so without it the programs of 3.x come back. Its other files are not our business.</summary>
    [Fact]
    public async Task Whoever_goes_back_to_3_x_gets_its_programs_again()
    {
        Put("tor/" + Contracts.OldVersion.BundleStampFile, "3.13");
        Put("tor/tor", "tor of 3.13");
        Put("tor/pluggable_transports/snowflake-client", "of 3.13");
        Put("tor-data/state", "of 3.13");
        Put("vpn/" + Contracts.OldVersion.BundleStampFile, "3.13");
        Put("artihop/artihop", "of 3.13");

        (await PrepareAsync()).Dispose();
        Assert.Equal("tor 1", Read("tor/tor"));
        Assert.False(File.Exists(Path.Combine(Root, "tor", Contracts.OldVersion.BundleStampFile)));
        Assert.Equal("of 3.13", Read("tor/pluggable_transports/snowflake-client"));
        Assert.Equal("of 3.13", Read("tor-data/state"));
        Assert.Equal("3.13", Read("vpn/" + Contracts.OldVersion.BundleStampFile));
        Assert.Equal("of 3.13", Read("artihop/artihop"));
    }

    [Fact]
    public async Task What_is_right_already_is_not_written_again()
    {
        (await PrepareAsync()).Dispose();
        Put("tor/" + Contracts.OldVersion.BundleStampFile, "3.13");
        var written = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(Path.Combine(Root, "tor", "tor"), written);
        (await PrepareAsync()).Dispose();
        Assert.Equal(written, File.GetLastWriteTimeUtc(Path.Combine(Root, "tor", "tor")));
        Assert.Equal("3.13", Read("tor/" + Contracts.OldVersion.BundleStampFile));
    }

    [Fact]
    public async Task A_damaged_or_missing_file_is_put_back()
    {
        (await PrepareAsync()).Dispose();
        Put("tor/tor", "tor X");
        File.Delete(Path.Combine(Root, "tor", "pluggable_transports", "lyrebird"));
        (await PrepareAsync()).Dispose();
        Assert.Equal("tor 1", Read("tor/tor"));
        Assert.Equal("lyrebird 1", Read("tor/pluggable_transports/lyrebird"));
    }

    /// <summary>As after a power cut.</summary>
    [Fact]
    public async Task Half_a_copy_from_an_earlier_start_is_in_nobodys_way()
    {
        Put("tor/tor.v4-new", "to");
        (await PrepareAsync()).Dispose();
        Assert.Equal("tor 1", Read("tor/tor"));
        Assert.False(File.Exists(Path.Combine(Root, "tor", "tor.v4-new")));
    }

    /// <summary>After an update of the app the old Tor may still run (#93).</summary>
    [Fact]
    public async Task A_file_in_use_is_replaced_at_the_next_start_93()
    {
        (await PrepareAsync()).Dispose();
        Pack("tor/tor", "tor 2");
        Pack("tor/pluggable_transports/lyrebird", "lyrebird 2");
        using (new FileStream(Path.Combine(Root, "tor", "tor"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            (await PrepareAsync()).Dispose();
            Assert.Equal("lyrebird 2", Read("tor/pluggable_transports/lyrebird"));
        }

        Assert.Equal("tor 1", Read("tor/tor"));
        Assert.Contains("tor is in use and stays as it is for now", _log);
        (await PrepareAsync()).Dispose();
        Assert.Equal("tor 2", Read("tor/tor"));
    }

    [Fact]
    public async Task Programs_from_a_read_only_package_can_be_replaced_later()
    {
        foreach (var file in Directory.EnumerateFiles(Package, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.ReadOnly);
        (await PrepareAsync()).Dispose();
        foreach (var file in Directory.EnumerateFiles(Package, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
        Pack("tor/tor", "tor 2");
        (await PrepareAsync()).Dispose();
        Assert.Equal("tor 2", Read("tor/tor"));
    }

    [Fact]
    public async Task Copies_of_OnionHop_at_the_same_time_have_their_own_data()
    {
        var places = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => PrepareAsync()));
        Assert.Equal(
            ["tor-data-4", "tor-data-4-2", "tor-data-4-3", "tor-data-4-4"],
            places.Select(place => place.Folders.DataName).Order(StringComparer.Ordinal));
        Assert.Single(places.Select(place => place.Folders.Tor).Distinct());

        // The first that is free again is taken again, so Tor finds its list and its first relays.
        places.Single(place => place.Folders.DataName == "tor-data-4").Dispose();
        using (var next = await PrepareAsync()) Assert.Equal("tor-data-4", next.Folders.DataName);
        foreach (var place in places) place.Dispose();
    }

    [Fact]
    public async Task A_folder_that_cannot_be_used_is_a_reason_without_the_name_of_the_user()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Root)!);
        await File.WriteAllTextAsync(Root, "a file and no folder", Cancel);
        var error = await Assert.ThrowsAsync<ReasonException>(PrepareAsync);
        Assert.Equal(ReasonCode.EngineMissing, error.Reason.Code);
        Assert.DoesNotContain(Path.GetFileName(_folder), error.Reason.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task After_a_failure_the_data_folder_is_free_for_the_next_try()
    {
        Put("tor", "a file and no folder");
        Assert.Equal(ReasonCode.EngineMissing, (await Assert.ThrowsAsync<ReasonException>(PrepareAsync)).Reason.Code);
        File.Delete(Path.Combine(Root, "tor"));
        using var place = await PrepareAsync();
        Assert.Equal("tor-data-4", place.Folders.DataName);
    }

    /// <summary>Never by the name alone: the other one could be that of Tor Browser (#74).</summary>
    [Fact]
    public async Task Programs_left_from_an_old_session_are_stopped_by_their_full_path_74()
    {
        using var ours = Run(Path.Combine(Root, "tor"));
        using var foreign = Run(Path.Combine(_folder, "data", "OnionHop browser"));
        try
        {
            // While another OnionHop is connected, it could be its Tor.
            using var other = Run(Path.Combine(Root, "tor", "other"));
            using (await PrepareAsync()) Assert.True(other.HasExited && ours.HasExited);
            Assert.False(foreign.HasExited);
            Assert.Contains("A tor was left from an earlier start and is stopped", _log);

            using var connected = await PrepareAsync();
            using var running = Run(Path.Combine(Root, "tor", "running"));
            (await PrepareAsync()).Dispose();
            Assert.False(running.HasExited);
            running.Kill();
            await running.WaitForExitAsync(Cancel);
        }
        finally
        {
            foreign.Kill();
            await foreign.WaitForExitAsync(Cancel);
        }
    }

    [Fact]
    public async Task On_Linux_and_macOS_programs_can_run_and_only_the_user_reads_the_data()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Windows has no such rights.");
            return;
        }

        var tor = Path.Combine(Root, "tor", "tor");
        using (var place = await PrepareAsync()) Assert.Equal("rwx------", Mode(place.Folders.Data));
        Assert.Equal("rwxr-xr-x", Mode(tor));
        File.SetUnixFileMode(tor, UnixFileMode.UserRead);
        (await PrepareAsync()).Dispose();
        Assert.Equal("rwxr-xr-x", Mode(tor));
    }

    /// <summary>Where 3.x has them too, and never in a temporary folder (#74).</summary>
    [Fact]
    public void The_folder_is_the_one_that_firewalls_know_74()
    {
        var expected = Systems.Current switch
        {
            SystemKind.Windows => Path.Combine("AppData", "Local"),
            SystemKind.MacOS => Path.Combine("Library", "Application Support"),
            _ => Environment.GetEnvironmentVariable("XDG_DATA_HOME") ?? Path.Combine(".local", "share"),
        };
        Assert.EndsWith(Path.Combine(expected, "OnionHop"), ProgramsFolder.Of(preview: false), StringComparison.Ordinal);
        Assert.EndsWith(Path.Combine(expected, "OnionHop-preview"), ProgramsFolder.Of(preview: true), StringComparison.Ordinal);
    }

    private Task<EnginePlace> PrepareAsync() => new RuntimeFiles(Package, Root, TimeProvider.System, _log.Enqueue).PrepareAsync(Cancel);

    private void Pack(string name, string content) => Write(Package, name, content);

    private void Put(string name, string content) => Write(Root, name, content);

    private string Read(string name) => File.ReadAllText(Path.Combine(Root, name));

    private static void Write(string folder, string name, string content)
    {
        var file = Path.Combine(folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, content);
    }

    [UnsupportedOSPlatform("windows")]
    private static string Mode(string file) =>
        string.Concat(Enumerable.Range(0, 9).Select(bit => ((int)File.GetUnixFileMode(file) >> (8 - bit) & 1) == 1 ? "rwx"[bit % 3] : '-'));

    /// <summary>A program called tor that does nothing until it is killed.</summary>
    private static Process Run(string folder)
    {
        EngineBench.CopyFakeTor(folder, "tor");
        var start = new ProcessStartInfo(Path.Combine(folder, Systems.Current.ProgramFile("tor")), "--transport")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true,
        };
        return Process.Start(start)!;
    }
}
