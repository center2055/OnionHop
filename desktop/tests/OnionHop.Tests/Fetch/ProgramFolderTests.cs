using System.Formats.Tar;
using System.Text;
using OnionHop.Fetch;

namespace OnionHop.Tests.Fetch;

public sealed class ProgramFolderTests
{
    private static readonly ArchivedFile Tor = new("tor/tor", "tor/tor", "Tor", Executable: true);
    private static readonly ArchivedFile Geo = new("data/geoip", "tor/geoip", "Geo");
    private static readonly ArchivedFile Box = new("box/box.exe", "vpn/box.exe", "Box", Executable: true);

    private static readonly byte[] TorArchive = FetchLab.TarGz(("./tor/tor", "tor"), ("tor/tor-gencert", "unwanted"), ("data/geoip", "geo"));
    private static readonly byte[] BoxArchive = FetchLab.Zip((@"box\box.exe", "box"), ("box/README", "unwanted"));

    [Fact]
    public async Task Exactly_the_listed_files_are_put_into_the_folder()
    {
        await using var lab = new FetchLab();

        await lab.FetchAsync(lab.Offer("tor.tar.gz", TorArchive, Tor, Geo), lab.Offer("box.zip", BoxArchive, Box));

        Assert.Equal(["tor/geoip=geo", "tor/tor=tor", "vpn/box.exe=box"], FilesIn(lab.Folder));
    }

    [Fact]
    public async Task One_wrong_checksum_leaves_nothing_behind()
    {
        await using var lab = new FetchLab();
        var good = lab.Offer("tor.tar.gz", TorArchive, Tor);
        var planted = lab.Offer("box.zip", BoxArchive, Box);
        lab.Server.Add("box.zip", FetchLab.Zip(("box/box.exe", "planted")));

        await Assert.ThrowsAsync<FetchException>(() => lab.FetchAsync(good, planted));

        Assert.Empty(lab.Written);
    }

    /// <summary>The helper refuses a tunnel program that differs from the list. A mistake there has to show before a release.</summary>
    [Fact]
    public async Task A_program_with_a_checksum_of_its_own_is_compared_with_it()
    {
        await using var lab = new FetchLab();
        var right = FetchLab.Sha256("box"u8.ToArray());

        var error = await Assert.ThrowsAsync<FetchException>(() => lab.FetchAsync(lab.Offer("box.zip", BoxArchive, Box with { Sha256 = right[..^1] + "x" })));
        Assert.StartsWith($"Wrong checksum: vpn/box.exe has {right}", error.Message, StringComparison.Ordinal);
        Assert.Empty(lab.Written);

        await lab.FetchAsync(lab.Offer("box.zip", BoxArchive, Box with { Sha256 = right }));
        Assert.Equal(["vpn/box.exe=box"], FilesIn(lab.Folder));
    }

    [Fact]
    public async Task A_file_that_the_archive_does_not_have_leaves_nothing_behind()
    {
        await using var lab = new FetchLab();
        var renamed = lab.Offer("tor.tar.gz", TorArchive, Geo, new ArchivedFile("tor/tor2", "tor/tor", "Tor"));

        var error = await Assert.ThrowsAsync<FetchException>(() => lab.FetchAsync(renamed));

        Assert.EndsWith("does not have tor/tor2.", error.Message, StringComparison.Ordinal);
        Assert.Empty(lab.Written);
    }

    [Theory]
    [InlineData("../outside")]
    [InlineData("tor/../../outside")]
    [InlineData("/outside")]
    public async Task A_target_outside_of_the_folder_is_refused(string target)
    {
        await using var lab = new FetchLab();

        var error = await Assert.ThrowsAsync<FetchException>(() => lab.FetchAsync(lab.Offer("tor.tar.gz", TorArchive, Tor with { To = target })));

        Assert.StartsWith("The list has a target outside", error.Message, StringComparison.Ordinal);
        Assert.Empty(lab.Written);
    }

    [Theory]
    [InlineData("a.tar.gz")]
    [InlineData("a.zip")]
    public async Task A_name_with_dots_in_an_archive_has_no_effect(string name)
    {
        await using var lab = new FetchLab();
        (string, string)[] files = [("../outside", "planted"), ("tor/tor", "tor")];

        await lab.FetchAsync(lab.Offer(name, name == "a.zip" ? FetchLab.Zip(files) : FetchLab.TarGz(files), Tor));

        Assert.Equal(["tor/tor=tor"], FilesIn(Path.GetDirectoryName(lab.Folder)!).Select(f => f.Replace("programs/", "", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task A_link_instead_of_a_program_is_refused()
    {
        await using var lab = new FetchLab();
        var archive = FetchLab.TarGz(new PaxTarEntry(TarEntryType.SymbolicLink, "tor/tor") { LinkName = "/usr/bin/tor" });

        await Assert.ThrowsAsync<FetchException>(() => lab.FetchAsync(lab.Offer("tor.tar.gz", archive, Tor)));

        Assert.Empty(lab.Written);
    }

    [Theory]
    [InlineData("a.tar.gz")]
    [InlineData("a.zip")]
    public async Task A_file_that_is_no_archive_is_an_error_with_its_address(string name)
    {
        await using var lab = new FetchLab();

        var error = await Assert.ThrowsAsync<FetchException>(() => lab.FetchAsync(lab.Offer(name, "<html>"u8.ToArray(), Tor)));

        Assert.Contains(name, error.Message, StringComparison.Ordinal);
        Assert.Empty(lab.Written);
    }

    [Fact]
    public async Task A_folder_with_files_is_left_alone()
    {
        await using var lab = new FetchLab();
        Directory.CreateDirectory(lab.Folder);
        await File.WriteAllTextAsync(Path.Combine(lab.Folder, "mine.txt"), "mine", TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<FetchException>(() => lab.FetchAsync(lab.Offer("tor.tar.gz", TorArchive, Tor)));

        Assert.Equal(["mine.txt=mine"], FilesIn(lab.Folder));
    }

    [Fact]
    public async Task Programs_can_be_run_and_everybody_can_read_all_files()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Windows has no execute bit.");
            return;
        }
        await using var lab = new FetchLab();

        await lab.FetchAsync(lab.Offer("tor.tar.gz", TorArchive, Tor, Geo));

        Assert.Equal("755 644", $"{Mode("tor/tor")} {Mode("tor/geoip")}");
        Assert.Equal("755 755", $"{Mode("tor")} {Mode(".")}");

        string Mode(string name) => Convert.ToString((int)File.GetUnixFileMode(Path.Combine(lab.Folder, name)), 8);
    }

    [Fact]
    public async Task A_check_does_not_look_into_a_folder_with_a_similar_name()
    {
        await using var lab = new FetchLab();
        var download = lab.Offer("tor.tar.gz", TorArchive, Tor with { To = "../programs-of-another/tor" });

        await Assert.ThrowsAsync<FetchException>(() => lab.CheckAsync([download]));
    }

    [Fact]
    public async Task A_check_names_every_difference()
    {
        await using var lab = new FetchLab();
        Download[] downloads = [lab.Offer("tor.tar.gz", TorArchive, Tor, Geo), lab.Offer("box.zip", BoxArchive, Box)];
        var build = new Build("Hop", "", [], [new BuildTarget("test", [], ["hop/hop"], [])]);
        await lab.FetchAsync(downloads);

        Assert.Equal(["not built: hop/hop"], await lab.CheckAsync(downloads, build));

        Write("hop/hop", "any content");
        Assert.Empty(await lab.CheckAsync(downloads, build));

        File.Delete(Path.Combine(lab.Folder, "tor/tor"));
        Write("vpn/box.exe", "box of another system");
        Write("tor/xray", "from an old version");
        Assert.Equal(["missing: tor/tor", "different: vpn/box.exe", "not in the list: tor/xray"], await lab.CheckAsync(downloads, build));

        void Write(string name, string text)
        {
            var path = Path.Combine(lab.Folder, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text, Encoding.ASCII);
        }
    }

    [Theory]
    [InlineData("a.dll VCRUNTIME140.dll b.dll", new[] { "needs the Visual C++ runtime: hop/hop.exe" })]
    [InlineData("a.dll b.dll", new string[0])]
    public async Task A_check_finds_a_built_program_that_does_not_start_on_a_new_Windows(string content, string[] problems)
    {
        await using var lab = new FetchLab();
        Directory.CreateDirectory(Path.Combine(lab.Folder, "hop"));
        await File.WriteAllTextAsync(Path.Combine(lab.Folder, "hop", "hop.exe"), content, TestContext.Current.CancellationToken);
        var download = lab.Offer("empty.tar.gz", FetchLab.TarGz(("unwanted", "")));

        Assert.Equal(problems, await lab.CheckAsync([download], new Build("Hop", "", [], [new BuildTarget("test", [], ["hop/hop.exe"], [])])));
    }

    private static string[] FilesIn(string folder) =>
        [.. Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
            .Select(path => $"{Path.GetRelativePath(folder, path).Replace('\\', '/')}={File.ReadAllText(path)}")
            .Order(StringComparer.Ordinal)];
}
