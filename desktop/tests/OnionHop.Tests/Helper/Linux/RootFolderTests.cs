using System.Runtime.Versioning;
using OnionHop.Helper;
using OnionHop.Helper.Linux;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Helper.Linux;

/// <summary>What root starts must lie where nobody else can put something in its place.</summary>
[SupportedOSPlatform("linux")]
public sealed class RootFolderTests
{
    private const uint Root = 0, Somebody = 1000;
    private const string Program = "/usr/lib/onionhop/vpn/sing-box";
    private const UnixFileMode Ordinary = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.OtherRead;

    [Fact]
    public void A_file_of_root_in_folders_of_root_is_fine() => Assert.Null(Problem("/", new(Root, Root, Ordinary)));

    [Theory]
    [InlineData(Program)]
    [InlineData("/usr/lib/onionhop/vpn")]
    [InlineData("/usr/lib/onionhop")]
    [InlineData("/")]
    public void Neither_the_file_nor_any_folder_above_it_may_belong_to_somebody_else(string place) =>
        Assert.Equal($"{place} does not belong to root.", Problem(place, new(Somebody, Root, Ordinary)));

    [Theory]
    [InlineData(Root, UnixFileMode.OtherWrite, false)]
    [InlineData(Root, UnixFileMode.GroupWrite, true)]
    [InlineData(Somebody, UnixFileMode.GroupWrite, false)]
    public void Nobody_but_root_may_write_there(uint group, UnixFileMode right, bool isFine) =>
        Assert.Equal(isFine ? null : "Others than root can write into /usr/lib/onionhop.", Problem("/usr/lib/onionhop", new(Root, group, Ordinary | right)));

    [Fact]
    public void A_tunnel_program_in_a_folder_of_the_user_is_not_started()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux knows whom a folder belongs to.");
        var folder = Directory.CreateTempSubdirectory("onionhop-test-");
        try
        {
            var computer = new LinuxComputer("/usr/bin/true", new LinuxFolders("/"), new FakeTools(), []);
            var program = Path.Combine(folder.FullName, "sing-box");
            File.Copy("/usr/bin/true", program);

            Assert.Equal(HelperProblem.CoreNotTrusted, Assert.Throws<HelperException>(() => computer.Start(program, [], "/", _ => { })).Problem);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static string? Problem(string place, LinuxFileStatus status) =>
        RootFolder.ProblemOf(Program, path => path.Replace('\\', '/') == place ? status : new(Root, Root, Ordinary))?.Replace('\\', '/');
}
