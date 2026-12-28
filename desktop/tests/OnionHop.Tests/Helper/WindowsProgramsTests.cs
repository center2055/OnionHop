using System.Runtime.Versioning;
using OnionHop.Helper.Windows;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Helper;

/// <summary>These only ask Windows for names and need no rights.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsProgramsTests
{
    private readonly WindowsPrograms _programs;

    public WindowsProgramsTests()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has these names.");
        _programs = new WindowsPrograms();
    }

    [Fact]
    public void The_filters_know_a_program_by_Windows_own_name_of_the_drive()
    {
        var own = Environment.ProcessPath!;

        var names = _programs.FilterNames(own);

        Assert.All(names, name => Assert.Matches(@"^\\device\\[^\\]+\\", name));
        Assert.Contains(names, name => name.EndsWith(own[2..], StringComparison.OrdinalIgnoreCase));
        Assert.Contains(own, _programs.Running(), StringComparer.OrdinalIgnoreCase);
        Assert.Single(_programs.FilterNames(_programs.NameService));
    }

    [Fact]
    public void What_is_not_on_this_computer_has_no_name()
    {
        Assert.Empty(_programs.FilterNames(Environment.ProcessPath + ".gone"));
        Assert.Empty(_programs.FilterNames(@"\\server\share\mail.exe"));
    }

    [Fact]
    public void A_name_and_its_bytes_belong_together() => Assert.Equal(@"\device\größe", ProgramName.FromBytes(ProgramName.ToBytes(@"\device\größe")));

    [Fact]
    public void All_programs_of_a_folder_are_found()
    {
        var folder = Directory.CreateTempSubdirectory("programs-");
        try
        {
            var program = Path.Combine(folder.CreateSubdirectory("1.0").FullName, "chat.exe");
            File.WriteAllText(program, "");
            File.WriteAllText(Path.Combine(folder.FullName, "read me.txt"), "");

            Assert.Equal([program], _programs.Inside(new(MatchKind.AppFolder, folder.FullName)));
            Assert.Empty(_programs.Inside(new(MatchKind.AppFolder, program + ".gone")));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
