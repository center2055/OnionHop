using System.Text;
using OnionHopV3.Core.Platform.Linux;
using Xunit;

namespace OnionHopV3.Tests.Platform;

/// <summary>
/// The autostart entry of an AppImage named the folder it was mounted in for that one run, and paths were not quoted,
/// so OnionHop did not start after the next login.
/// </summary>
public sealed class LinuxAutoStartServiceTests
{
    private const string Mounted = "/tmp/.mount_OnionHq3XyZa/usr/bin/OnionHopV3";
    private const string AppImage = "/home/jane/My Apps/OnionHop-x86_64.AppImage";

    [Theory]
    [InlineData(Mounted, AppImage, "/tmp/.mount_OnionHq3XyZa", AppImage)]
    [InlineData(Mounted, AppImage, "/tmp/.mount_OnionHq3XyZa/", AppImage)]
    // Not an AppImage, or started from one that is another program, such as a terminal.
    [InlineData("/opt/onionhop/OnionHopV3", null, null, "/opt/onionhop/OnionHopV3")]
    [InlineData("/opt/onionhop/OnionHopV3", "", "", "/opt/onionhop/OnionHopV3")]
    [InlineData("/opt/onionhop/OnionHopV3", "/home/jane/Terminal.AppImage", "/tmp/.mount_TermabcdEF", "/opt/onionhop/OnionHopV3")]
    [InlineData("/opt/onionhop-2/OnionHopV3", "/home/jane/Other.AppImage", "/opt/onionhop", "/opt/onionhop-2/OnionHopV3")]
    [InlineData(null, AppImage, "/tmp/.mount_OnionHq3XyZa", null)]
    public void An_AppImage_is_started_by_its_own_file(string? process, string? appImage, string? appDir, string? expected) =>
        Assert.Equal(expected, LinuxAutoStartService.ProgramPath(process, appImage, appDir));

    [Theory]
    [InlineData("/opt/onionhop/OnionHopV3")]
    [InlineData(AppImage)]
    [InlineData("/home/jane/100% \"Tor\" $HOME `id` a\\b\\\\c (1) 'x' ; & #/OnionHop %f.AppImage")]
    public void The_desktop_starts_exactly_this_program(string program)
    {
        Assert.Equal([program], Launch(LinuxAutoStartService.ExecValue(program, startMinimized: false)));
        Assert.Equal([program, "--minimized"], Launch(LinuxAutoStartService.ExecValue(program, startMinimized: true)));
    }

    [Fact]
    public void The_exec_value_is_written_as_the_specification_shows()
    {
        Assert.Equal("\"/opt/onionhop/OnionHopV3\" --minimized", LinuxAutoStartService.ExecValue("/opt/onionhop/OnionHopV3", true));
        Assert.Equal(@"""/a\\$b\\\\c%%d""", LinuxAutoStartService.ExecValue(@"/a$b\c%d", false));
    }

    [Theory]
    [InlineData(Mounted)]
    [InlineData(Mounted + " --minimized")]
    [InlineData(AppImage)] // Without quotes the desktop looks for "/home/jane/My".
    [InlineData("\"/home/jane/Downloads/OnionHop-x86_64.AppImage\" --minimized")] // The file has been moved.
    public void An_entry_that_starts_nothing_is_repaired(string exec)
    {
        // A desktop's own settings switched it off: that stays.
        var entry = $"[Desktop Entry]\nType=Application\nExec={exec}\nX-GNOME-Autostart-enabled=false\nHidden=true\n";
        var right = LinuxAutoStartService.ExecValue(AppImage, startMinimized: true);

        var repaired = LinuxAutoStartService.Repaired(entry, right, path => path == AppImage);

        Assert.Equal(entry.Replace(exec, right), repaired);
        Assert.Null(LinuxAutoStartService.Repaired(repaired!, right, path => path == AppImage));
    }

    [Theory]
    [InlineData("/opt/onionhop/OnionHopV3 --minimized")]
    [InlineData("\"/opt/onionhop/OnionHopV3\"")]
    [InlineData("env LANG=de /somewhere/OnionHopV3")]
    [InlineData("sh -c \"sleep 20; /somewhere/OnionHopV3\"")]
    [InlineData("")]
    public void An_entry_that_works_or_was_written_by_someone_else_is_left_alone(string exec) =>
        Assert.Null(LinuxAutoStartService.Repaired(
            $"[Desktop Entry]\nExec={exec}\n", LinuxAutoStartService.ExecValue(AppImage, false), path => path == "/opt/onionhop/OnionHopV3"));

    /// <summary>What a desktop makes of an Exec value: string escapes, then quotes, then field codes.</summary>
    private static List<string> Launch(string value)
    {
        var text = value.Replace(@"\\", @"\");
        var words = new List<string>();
        var word = new StringBuilder();
        var (quoted, started) = (false, false);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '"')
            {
                (quoted, started) = (!quoted, true);
            }
            else if (c == ' ' && !quoted)
            {
                if (started) words.Add(word.ToString());
                word.Clear();
                started = false;
            }
            else
            {
                if (quoted && c == '\\') c = text[++i];
                else Assert.False(quoted && c is '$' or '`', $"{c} has to be escaped");
                if (c == '%') Assert.Equal('%', text[++i]);
                word.Append(c);
                started = true;
            }
        }

        if (started) words.Add(word.ToString());
        return words;
    }
}
