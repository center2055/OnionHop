using System.Security.Cryptography;
using System.Text;
using OnionHop.Fetch;
using OnionHop.Helper;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Helper;

public sealed class CoreFolderTests : IDisposable
{
    private const string Good = "the real sing-box";

    private readonly string _root = Directory.CreateTempSubdirectory("core-").FullName;

    private string Core => Path.Combine(_root, "core");

    private string Beside => Path.Combine(_root, "beside");

    public static string Sha256(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void A_package_without_a_setup_gets_the_program_into_the_protected_folder()
    {
        Write(Beside, "box", Good);
        var folder = Folder();

        folder.Prepare();

        Assert.Equal(Path.Combine(Core, "3.99.0", "box"), folder.Program);
        Assert.Equal(Good, File.ReadAllText(folder.Program));
        Assert.Single(Directory.GetFiles(Path.Combine(Core, "3.99.0")));
    }

    [Fact]
    public void What_the_setup_has_put_there_needs_no_other_copy()
    {
        Write(Path.Combine(Core, "3.99.0"), "box", Good);

        Folder().Prepare();
    }

    [Fact]
    public void A_file_with_another_checksum_never_gets_into_the_protected_folder()
    {
        Write(Beside, "box", "another program");

        var error = Assert.Throws<HelperException>(Folder().Prepare);

        Assert.Equal(HelperProblem.CoreNotTrusted, error.Problem);
        Assert.Empty(Directory.GetFiles(Core, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public void A_changed_program_in_the_protected_folder_is_refused_or_replaced()
    {
        Write(Path.Combine(Core, "3.99.0"), "box", Good + " ");
        var folder = Folder();

        Assert.Equal(HelperProblem.CoreNotTrusted, Assert.Throws<HelperException>(folder.Prepare).Problem);

        Write(Beside, "box", Good);
        folder.Prepare();
        Assert.Equal(Good, File.ReadAllText(folder.Program));
    }

    /// <summary>Otherwise a hole in versions.json would switch the comparison off without a word.</summary>
    [Fact]
    public void Without_a_checksum_in_the_list_nothing_is_started()
    {
        Write(Path.Combine(Core, "3.99.0"), "box", Good);
        var folder = new CoreFolder(Core, new Version(3, 99, 0), Beside, new Dictionary<string, string>(), "box", new FakeComputer());

        Assert.Equal(HelperProblem.CoreNotTrusted, Assert.Throws<HelperException>(folder.Prepare).Problem);
    }

    [Fact]
    public void Older_versions_are_removed_and_nothing_else()
    {
        foreach (var name in (string[])["3.98.0", "3.9.12", "3.99.0", "3.100.0", "4.0.0", "notes"]) Write(Path.Combine(Core, name), "box", Good);

        Folder().RemoveOlderVersions();

        Assert.Equal(["3.100.0", "3.99.0", "4.0.0", "notes"], Directory.GetDirectories(Core).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    /// <summary>A portable version is newer than the one that is installed. Without its helper that one would have no tunnel.</summary>
    [Fact]
    public void What_a_setup_has_installed_is_only_removed_by_a_setup()
    {
        var installed = Path.Combine(Core, "3.98.0");
        foreach (var name in (string[])["box", CoreFolder.SetupMark]) Write(installed, name, Good);

        Folder().RemoveOlderVersions();
        Assert.Equal(2, Directory.GetFiles(installed).Length);

        File.Delete(Path.Combine(installed, CoreFolder.SetupMark));
        Folder().RemoveOlderVersions();
        Assert.False(Directory.Exists(installed));
    }

    /// <summary>Another copy of OnionHop, or the same one while it is updated. Windows even lets the folder be renamed then.</summary>
    [Fact]
    public void An_older_version_that_runs_keeps_all_its_files()
    {
        var old = Path.Combine(Core, "3.98.0");
        foreach (var name in (string[])["a.dll", "box", "z.dll"]) Write(old, name, Good);

        using (File.OpenRead(Path.Combine(old, "box")))
        {
            Folder().RemoveOlderVersions();
            Assert.Equal(3, Directory.GetFiles(old).Length);
        }

        Folder().RemoveOlderVersions();
        Assert.False(Directory.Exists(old));
    }

    /// <summary>The list in the helper is the one in versions.json, where every system has its own tunnel program.</summary>
    [Fact]
    public void The_helper_knows_the_checksum_of_every_program_it_starts()
    {
        var list = ProgramList.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "versions.json")));

        foreach (var system in list.Systems)
        {
            var expected = list.DownloadsFor(system).SelectMany(download => download.Files).Single(file => file.Executable && file.To.StartsWith("vpn/", StringComparison.Ordinal));

            var known = Assert.Single(TrustedPrograms.Of(system));

            Assert.Equal((expected.To["vpn/".Length..], expected.Sha256), (known.Key, known.Value));
            Assert.Matches("^[0-9a-f]{64}$", known.Value);
        }

        Assert.Equal(ProtectedFolders.TunnelProgramName, Assert.Single(TrustedPrograms.Of("win-x64")).Key);
    }

    private static void Write(string folder, string name, string text)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, name), text);
    }

    private CoreFolder Folder() => new(Core, new Version(3, 99, 0), Beside, new Dictionary<string, string> { ["box"] = Sha256(Good) }, "box", new FakeComputer());
}
