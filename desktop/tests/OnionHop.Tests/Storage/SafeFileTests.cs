using OnionHop.Core.Storage;

namespace OnionHop.Tests.Storage;

public sealed class SafeFileTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("onionhop-test-");
    private readonly List<string> _log = [];

    private string FilePath => Path.Combine(_folder.FullName, "new", "list.json");

    private string[] Names => [.. Directory.GetFiles(Path.GetDirectoryName(FilePath)!).Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal)];

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public void Comes_back_from_the_disk()
    {
        var file = Open();

        Assert.Null(file.Read(Good));
        file.Write("good 1");
        file.Write("good 2");
        Assert.Equal("good 2", file.Read(Good));
        Assert.Equal(["list.json", "list.json.last-good"], Names);
        Assert.False(file.WasDamaged);
        Assert.Empty(_log);
    }

    /// <summary>What a power cut leaves behind: half a new file, or one that is full of zeros.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("\0\0\0\0\0")]
    [InlineData("goo")]
    public void A_damaged_file_costs_only_the_last_change_since_2_4_4(string damage)
    {
        Open().Write("good 1");
        Open().Write("good 2");
        File.WriteAllText(FilePath + ".new", "go");
        File.WriteAllText(FilePath, damage);
        var file = Open();

        Assert.Equal("good 1", file.Read(Good));
        Assert.True(file.WasDamaged);
        Assert.Equal(damage, File.ReadAllText(FilePath + ".broken"));
        Assert.Single(_log);

        // It is whole again on the disk too, so the next start finds nothing damaged.
        Assert.Equal("good 1", Open().Read(Good));
        Assert.Single(_log);
    }

    /// <summary>A full disk is what damages files in the first place, so the repair can fail for the same reason.</summary>
    [Fact]
    public void A_damaged_file_that_cannot_be_repaired_costs_no_more_than_one_that_can()
    {
        Open().Write("good 1");
        Open().Write("good 2");
        File.WriteAllText(FilePath, "bad");
        Directory.CreateDirectory(FilePath + ".new"); // Now nothing can be written.

        Assert.Equal("good 1", Open().Read(Good));
        Assert.Equal("good 1", Open().Read(Good));

        Directory.Delete(FilePath + ".new");
        Assert.Equal("good 1", Open().Read(Good));
        Assert.Equal("good 1", File.ReadAllText(FilePath));
        Assert.Equal("bad", File.ReadAllText(FilePath + ".broken"));
    }

    /// <summary>Somebody edits the file while OnionHop runs. What the program knows is newer than the copy.</summary>
    [Theory]
    [InlineData(false, null)]
    [InlineData(true, "good 2")]
    public void The_old_copy_does_not_count_for_a_program_that_knows_more(bool isSecret, string? expected)
    {
        var file = Open(isSecret);
        file.Write("good 1");
        file.Write("good 2");
        File.WriteAllText(FilePath, "bad");

        Assert.Equal(expected, file.Read(Good));
        file.Write("good 3");

        Assert.Equal("good 3", Open(isSecret).Read(Good));
        Assert.Equal(isSecret ? "good 3" : "good 1", File.ReadAllText(FilePath + ".last-good"));
        Assert.Equal("bad", File.ReadAllText(FilePath + ".broken"));
    }

    [Fact]
    public void Two_damaged_files_are_a_new_begin()
    {
        Open().Write("good 1");
        File.WriteAllText(FilePath, "bad");
        File.WriteAllText(FilePath + ".last-good", "bad");
        var file = Open();

        Assert.Null(file.Read(Good));
        Assert.True(file.WasDamaged);
        file.Write("good 3");
        Assert.Equal("good 3", file.Read(Good));
        Assert.Equal("bad", File.ReadAllText(FilePath + ".broken"));
    }

    /// <summary>People delete a file to start again. Its old content must not come back then.</summary>
    [Fact]
    public void A_deleted_file_stays_deleted()
    {
        Open().Write("good 1");
        Open().Write("good 2");
        File.Delete(FilePath);

        Assert.Null(Open().Read(Good));
    }

    [Fact]
    public void An_unchanged_text_is_not_written_again()
    {
        Open().Write("good 1");
        Open().Write("good 2");
        Open().Write("good 2");

        Assert.Equal("good 1", File.ReadAllText(FilePath + ".last-good"));
    }

    [Fact]
    public void A_removed_secret_stands_in_no_second_file()
    {
        var file = Open(isSecret: true);
        file.Write("good password");
        file.Write("good");

        Assert.All(Directory.GetFiles(Path.GetDirectoryName(FilePath)!), path => Assert.DoesNotContain("password", File.ReadAllText(path), StringComparison.Ordinal));
        File.WriteAllText(FilePath, "");
        Assert.Equal("good", Open(isSecret: true).Read(Good));
    }

    [Fact]
    public void Only_the_user_can_read_a_secret_file()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "On Windows the secrets are encrypted.");
        if (OperatingSystem.IsWindows()) return;

        Open(isSecret: true).Write("good password");
        Open(isSecret: true).Write("good password 2");

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(FilePath));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(FilePath + ".last-good"));
    }

    private static string? Good(string text) => text.StartsWith("good", StringComparison.Ordinal) ? text : null;

    private SafeFile Open(bool isSecret = false) => new(FilePath, _log.Add, isSecret);
}
